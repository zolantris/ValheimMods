using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Components;
using VehicleTools.Config;
using VehicleTools.Integrations;
using VehicleTools.Patches;
using VehicleTools.Services;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Controllers;

/// <summary>
/// Orchestrates Vehicle Recall Tool binding, durability-bar charge mirroring,
/// direct PowerSystem charging with reservation rollback, channeling, and cooldowns.
/// </summary>
public static class VehicleRecallController
{
  private static readonly Dictionary<long, float> _cooldownExpiryByPlayerId = new();
  private static VehicleRecallChannelComponent? _channelComponent;
  private static int _channelSequence;

  public static Action<ItemDrop.ItemData>? OnOpenConfiguratorRequested;
  public static Action<Player, Vector3, Quaternion, int, Vector3>? OnTeleportExecuteRequested;

  public static bool IsChanneling => _channelComponent != null && _channelComponent.IsChanneling;

  public static float GetEffectiveMaxChargeCapacity(int quality)
  {
    var baseCap = RecallConfig.BaseMaxChargeCapacity != null ? RecallConfig.BaseMaxChargeCapacity.Value : 100f;
    var bonus = RecallConfig.UpgradeChargeCapacityBonusPerLevel != null
      ? RecallConfig.UpgradeChargeCapacityBonusPerLevel.Value
      : 50f;
    return RecallValidationCore.ComputeEffectiveMaxChargeCapacity(quality, baseCap, bonus);
  }

  public static float GetEffectiveMaxDistance(int quality)
  {
    var baseDist = RecallConfig.BaseMaxRecallDistanceMeters != null
      ? RecallConfig.BaseMaxRecallDistanceMeters.Value
      : 1000f;
    var bonus = RecallConfig.UpgradeDistanceBonusPerLevel != null
      ? RecallConfig.UpgradeDistanceBonusPerLevel.Value
      : 500f;
    var highTierBonus = RecallConfig.UpgradeDistanceBonusPerLevelHighTier != null
      ? RecallConfig.UpgradeDistanceBonusPerLevelHighTier.Value
      : 1000f;
    return RecallValidationCore.ComputeEffectiveMaxDistance(quality, baseDist, bonus, highTierBonus);
  }

  public static float ComputeRecallEnergyCost(float distanceMeters, int quality)
  {
    var baseCost = RecallConfig.BaseEnergyCostPerRecall != null ? RecallConfig.BaseEnergyCostPerRecall.Value : 25f;
    var per1000m = RecallConfig.DistanceEnergyCostPer1000m != null ? RecallConfig.DistanceEnergyCostPer1000m.Value : 50f;
    var discount = RecallConfig.UpgradeEnergyDiscountPerLevel != null
      ? RecallConfig.UpgradeEnergyDiscountPerLevel.Value
      : 0f;
    return RecallValidationCore.ComputeRecallEnergyCost(distanceMeters, quality, baseCost, per1000m, discount);
  }

  public static void SyncItemDurability(ItemDrop.ItemData? item)
  {
    if (item == null || item.m_customData == null) return;
    var state = RecallItemDataCodec.Read(item.m_customData);
    var maxCap = GetEffectiveMaxChargeCapacity(item.m_quality);
    var maxDurability = item.GetMaxDurability();
    item.m_durability = RecallItemDataCodec.ComputeDisplayedDurability(
      state.StoredCharge,
      maxCap,
      maxDurability,
      item.m_equipped);
  }

  public static bool BindToolToVehicle(
    ItemDrop.ItemData? item,
    int vehiclePersistentId,
    int vehicleEpoch,
    string? vehicleName,
    string? vehicleVariant,
    Player? player = null)
  {
    if (item == null || item.m_customData == null || vehiclePersistentId == 0) return false;
    var worldKey = VehicleDiscoveryService.ResolveWorldKey();
    if (player != null)
    {
      VehicleDiscoveryService.MigrateLegacyPlayerData(player, item, worldKey);
    }

    var safeEpoch = vehicleEpoch > 0 ? vehicleEpoch : RecallConstants.DefaultRecallEpoch;
    var state = RecallItemDataCodec.Read(item.m_customData);
    state.VehiclePersistentId = vehiclePersistentId;
    state.RecallEpoch = safeEpoch;
    state.VehicleName = vehicleName ?? string.Empty;
    state.VehicleVariant = vehicleVariant ?? string.Empty;
    state.WorldKey = worldKey;
    RecallItemDataCodec.Write(item.m_customData, state);
    SyncItemDurability(item);

    VehicleDiscoveryService.RecordDiscovery(item, vehiclePersistentId, safeEpoch, vehicleName, vehicleVariant, worldKey);
    return true;
  }

  public static float GetRemainingCooldown(long playerId, float nowTime)
  {
    if (_cooldownExpiryByPlayerId.TryGetValue(playerId, out var expiry))
    {
      var remaining = expiry - nowTime;
      return remaining > 0f ? remaining : 0f;
    }

    return 0f;
  }

  public static void SetCooldown(long playerId, float nowTime, float durationSeconds)
  {
    if (durationSeconds <= 0f)
    {
      _cooldownExpiryByPlayerId.Remove(playerId);
      return;
    }

    _cooldownExpiryByPlayerId[playerId] = nowTime + durationSeconds;
  }

  public static void ResetCooldowns()
  {
    _cooldownExpiryByPlayerId.Clear();
  }

  /// <summary>
  /// Attempts to charge a Recall Tool from the nearest Eitr PowerSystem network.
  /// Uses atomic reservation/refund when consuming energy.
  /// </summary>
  public static RecallChargeResult ChargeToolFromNearestNetwork(
    ItemDrop.ItemData? item,
    Vector3 worldPosition,
    float maxRangeOverride = -1f)
  {
    var result = new RecallChargeResult();
    if (item == null || item.m_customData == null)
    {
      result.Reason = RecallFailureReason.InvalidRequest;
      result.Message = ToolsTranslations.Recall_ErrorInvalidItem;
      return result;
    }

    var state = RecallItemDataCodec.Read(item.m_customData);
    var maxCap = GetEffectiveMaxChargeCapacity(item.m_quality);
    var missing = Mathf.Max(0f, maxCap - RecallItemDataCodec.ClampCharge(state.StoredCharge, maxCap));
    if (missing <= 0.001f)
    {
      result.Success = true;
      result.NewTotalCharge = maxCap;
      result.Message = ToolsTranslations.Recall_StatusAlreadyFull;
      return result;
    }

    var powerService = PowerServiceRegistry.Current;
    var allowFree = RecallConfig.AllowFreeChargeWhenPowerSystemMissing != null &&
                    RecallConfig.AllowFreeChargeWhenPowerSystemMissing.Value;

    if (!powerService.IsPowerSystemActive)
    {
      if (allowFree)
      {
        RecallItemDataCodec.WriteChargeOnly(item.m_customData, maxCap, maxCap);
        SyncItemDurability(item);
        result.Success = true;
        result.GrantedCharge = missing;
        result.NewTotalCharge = maxCap;
        result.Message = ToolsTranslations.Recall_StatusCharged;
        return result;
      }

      result.Reason = RecallFailureReason.PowerSystemMissing;
      result.Message = ToolsTranslations.Recall_ErrorRequiresPowerSystem;
      return result;
    }

    var range = maxRangeOverride > 0f
      ? maxRangeOverride
      : (RecallConfig.ChargeRangeMeters != null ? RecallConfig.ChargeRangeMeters.Value : 8f);

    if (!powerService.TryFindNearestNetwork(worldPosition, range, out var networkId) ||
        string.IsNullOrEmpty(networkId))
    {
      result.Reason = RecallFailureReason.NoNetworkInRange;
      result.Message = ToolsTranslations.Recall_ErrorNoNetworkInRange;
      return result;
    }

    var ratio = RecallConfig.EitrToChargeRatio != null ? RecallConfig.EitrToChargeRatio.Value : 1f;
    if (ratio <= 0.01f) ratio = 1f;
    var requestedNetworkEnergy = missing / ratio;

    var consumed = powerService.ConsumeNetworkEnergy(networkId, requestedNetworkEnergy);
    if (consumed <= 0.001f)
    {
      result.Reason = RecallFailureReason.InsufficientCharge;
      result.Message = ToolsTranslations.Recall_ErrorNetworkEmpty;
      return result;
    }

    var granted = Mathf.Min(missing, consumed * ratio);
    var newTotal = RecallItemDataCodec.ClampCharge(state.StoredCharge + granted, maxCap);
    RecallItemDataCodec.WriteChargeOnly(item.m_customData, newTotal, maxCap);
    SyncItemDurability(item);

    result.Success = true;
    result.GrantedCharge = granted;
    result.NewTotalCharge = newTotal;
    result.ConsumedNetworkEnergy = consumed;
    result.Message = ToolsTranslations.Recall_StatusCharged;
    return result;
  }

  public static bool TryConsumeToolCharge(ItemDrop.ItemData? item, float amount, out float remaining)
  {
    remaining = 0f;
    if (item == null || item.m_customData == null) return false;
    var state = RecallItemDataCodec.Read(item.m_customData);
    var maxCap = GetEffectiveMaxChargeCapacity(item.m_quality);
    var current = RecallItemDataCodec.ClampCharge(state.StoredCharge, maxCap);
    var safeAmount = RecallItemDataCodec.SanitizeCharge(amount);
    if (current < safeAmount)
    {
      remaining = current;
      return false;
    }

    remaining = RecallItemDataCodec.ClampCharge(current - safeAmount, maxCap);
    RecallItemDataCodec.WriteChargeOnly(item.m_customData, remaining, maxCap);
    SyncItemDurability(item);
    return true;
  }

  public static bool IsRecallToolChargeable(ItemDrop.ItemData? item)
  {
    if (!RecallRepairBlock_Patches.IsRecallToolItem(item)) return false;
    var state = RecallItemDataCodec.Read(item!.m_customData);
    var maxCap = GetEffectiveMaxChargeCapacity(item.m_quality);
    var current = RecallItemDataCodec.ClampCharge(state.StoredCharge, maxCap);
    return maxCap - current > 0.001f;
  }

  public static ItemDrop.ItemData? FindRecallToolInInventory(Player? player)
  {
    if (player == null) return null;
    var rightItem = player.GetRightItem();
    if (RecallRepairBlock_Patches.IsRecallToolItem(rightItem))
    {
      return rightItem;
    }

    var inv = player.GetInventory();
    if (inv == null) return null;

    var items = inv.GetAllItems();
    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (RecallRepairBlock_Patches.IsRecallToolItem(item))
      {
        return item;
      }
    }

    return null;
  }

  /// <summary>
  /// Searches the player's equipped right-hand item and inventory for a single chargeable Recall Tool
  /// (charge below its effective maximum). If none are chargeable, falls back to returning the first
  /// Recall Tool found with <paramref name="allToolsCharged"/> set to <c>true</c>.
  /// </summary>
  public static ItemDrop.ItemData? FindChargeableRecallToolInInventory(
    Player? player,
    out int totalRecallToolCount,
    out bool allToolsCharged)
  {
    totalRecallToolCount = 0;
    allToolsCharged = false;
    if (player == null) return null;

    ItemDrop.ItemData? firstTool = null;
    ItemDrop.ItemData? chargeableTool = null;

    var rightItem = player.GetRightItem();
    if (RecallRepairBlock_Patches.IsRecallToolItem(rightItem))
    {
      totalRecallToolCount++;
      firstTool = rightItem;
      if (IsRecallToolChargeable(rightItem))
      {
        chargeableTool = rightItem;
      }
    }

    var inv = player.GetInventory();
    if (inv != null)
    {
      var items = inv.GetAllItems();
      for (var i = 0; i < items.Count; i++)
      {
        var item = items[i];
        if (!RecallRepairBlock_Patches.IsRecallToolItem(item)) continue;
        if (ReferenceEquals(item, rightItem)) continue;

        totalRecallToolCount++;
        if (firstTool == null)
        {
          firstTool = item;
        }

        if (chargeableTool == null && IsRecallToolChargeable(item))
        {
          chargeableTool = item;
        }
      }
    }

    if (chargeableTool != null)
    {
      return chargeableTool;
    }

    if (firstTool != null)
    {
      allToolsCharged = true;
      return firstTool;
    }

    return null;
  }

  private static bool IsBeaconCheckAuthoritativeLocally(int vehiclePersistentId)
  {
    if (ZNet.instance == null || ZNet.instance.IsServer())
    {
      return true;
    }

    if (ZNetScene.instance != null && ZdoWatchController.Instance != null)
    {
      var zdo = ZdoWatchController.Instance.GetZdo(vehiclePersistentId);
      if (zdo != null && zdo.IsValid() && ZNetScene.instance.FindInstance(zdo) != null)
      {
        return true;
      }
    }

    return false;
  }

  public static bool TryValidateBeforeChannel(
    Player player,
    ItemDrop.ItemData item,
    out RecallFailureReason failureReason,
    out float distanceMeters,
    out float maxDistanceMeters)
  {
    return TryValidateBeforeChannel(
      player,
      item,
      out failureReason,
      out distanceMeters,
      out maxDistanceMeters,
      out _,
      out _,
      out _,
      out _);
  }

  public static bool TryValidateBeforeChannel(
    Player player,
    ItemDrop.ItemData item,
    out RecallFailureReason failureReason,
    out float distanceMeters,
    out float maxDistanceMeters,
    out float currentCharge,
    out float requiredCharge,
    out float cooldownRemainingSeconds,
    out string targetVehicleName)
  {
    failureReason = RecallFailureReason.None;
    distanceMeters = 0f;
    maxDistanceMeters = GetEffectiveMaxDistance(item != null ? item.m_quality : 1);
    currentCharge = 0f;
    requiredCharge = 0f;
    cooldownRemainingSeconds = 0f;
    targetVehicleName = string.Empty;

    if (player == null || item == null)
    {
      failureReason = RecallFailureReason.InvalidRequest;
      return false;
    }

    var state = RecallItemDataCodec.ReadForWorld(item.m_customData, VehicleDiscoveryService.ResolveWorldKey());
    var maxCap = GetEffectiveMaxChargeCapacity(item.m_quality);
    currentCharge = RecallItemDataCodec.ClampCharge(state.StoredCharge, maxCap);

    if (!state.IsBound)
    {
      failureReason = RecallFailureReason.Unbound;
      return false;
    }

    targetVehicleName = !string.IsNullOrEmpty(state.VehicleName)
      ? state.VehicleName
      : $"Vehicle #{state.VehiclePersistentId}";

    cooldownRemainingSeconds = GetRemainingCooldown(player.GetPlayerID(), Time.time);
    if (cooldownRemainingSeconds > 0f)
    {
      failureReason = RecallFailureReason.CooldownActive;
      return false;
    }

    var respectPortal = RecallConfig.RespectVanillaPortalRestrictions == null ||
                        RecallConfig.RespectVanillaPortalRestrictions.Value;
    var allowBypass = RecallConfig.AllowUpgradeToBypassPortalRestrictions == null ||
                      RecallConfig.AllowUpgradeToBypassPortalRestrictions.Value;
    var bypassQuality = RecallConfig.OreBypassRequiredQuality != null
      ? RecallConfig.OreBypassRequiredQuality.Value
      : 4;
    if (respectPortal && !player.IsTeleportable(false))
    {
      if (!allowBypass || item.m_quality < bypassQuality)
      {
        failureReason = RecallFailureReason.PortalRestricted;
        return false;
      }
    }

    var status = VehicleTools.RPC.VehicleRecallRPC.BuildVehicleStatus(state.VehiclePersistentId);
    if (status.Exists)
    {
      if (!string.IsNullOrEmpty(status.LiveName))
      {
        targetVehicleName = status.LiveName;
      }

      var liveEpoch = status.CurrentEpoch > 0 ? status.CurrentEpoch : RecallConstants.DefaultRecallEpoch;
      if (state.RecallEpoch != liveEpoch)
      {
        failureReason = RecallFailureReason.BindingReset;
        return false;
      }

      var requireBeacon = RecallConfig.RequireBeaconOnVehicleToRecall == null ||
                          RecallConfig.RequireBeaconOnVehicleToRecall.Value;
      if (requireBeacon && IsBeaconCheckAuthoritativeLocally(state.VehiclePersistentId) && !status.HasActiveBeacon)
      {
        failureReason = RecallFailureReason.NoBeaconOnVehicle;
        return false;
      }

      if (status.IsLockedByFabricationOrScrap)
      {
        failureReason = RecallFailureReason.VehicleFabricatingOrScrapping;
        return false;
      }

      distanceMeters = Vector3.Distance(player.transform.position, status.WorldPosition);
      if (!float.IsPositiveInfinity(maxDistanceMeters) && distanceMeters > maxDistanceMeters)
      {
        failureReason = RecallFailureReason.OutOfRange;
        return false;
      }

      requiredCharge = ComputeRecallEnergyCost(distanceMeters, item.m_quality);
      if (currentCharge < requiredCharge - 0.001f)
      {
        failureReason = RecallFailureReason.InsufficientCharge;
        return false;
      }
    }
    else
    {
      if (ZNet.instance != null && ZNet.instance.IsServer())
      {
        failureReason = RecallFailureReason.VehicleNotFound;
        return false;
      }

      requiredCharge = ComputeRecallEnergyCost(0f, item.m_quality);
      if (currentCharge < requiredCharge - 0.001f)
      {
        failureReason = RecallFailureReason.InsufficientCharge;
        return false;
      }
    }

    return true;
  }

  public static void HandleToolUse(Player player, ItemDrop.ItemData item, bool openUiInstead)
  {
    if (player == null || item == null) return;
    VehicleDiscoveryService.MigrateLegacyPlayerData(player, item);
    var state = RecallItemDataCodec.ReadForWorld(item.m_customData, VehicleDiscoveryService.ResolveWorldKey());
    if (openUiInstead || !state.IsBound)
    {
      OnOpenConfiguratorRequested?.Invoke(item);
      return;
    }

    if (!TryValidateBeforeChannel(
          player,
          item,
          out var failureReason,
          out var distance,
          out var maxDistance,
          out var currentCharge,
          out var requiredCharge,
          out var cooldownRemaining,
          out var vehicleName))
    {
      ShowRecallMessage(
        player,
        FormatFailureReason(failureReason, distance, maxDistance, currentCharge, requiredCharge, cooldownRemaining));
      return;
    }

    if (_channelComponent != null && (_channelComponent.IsChanneling || _channelComponent.IsBreakEffectActive))
    {
      // Always cancel any previous in-progress channel or break fade immediately
      // so casting recall always starts fresh with brand-new full-intensity VFX.
      _channelComponent.StopChannelImmediate();
    }

    var startMsg = requiredCharge > 0f && distance > 0f
      ? string.Format(ToolsTranslations.Recall_StatusChannelingWithDetailsFormat, vehicleName, distance, requiredCharge)
      : string.Format(ToolsTranslations.Recall_StatusChannelingFormat, vehicleName);
    ShowRecallMessage(player, startMsg);

    var status = VehicleTools.RPC.VehicleRecallRPC.BuildVehicleStatus(state.VehiclePersistentId);
    var liveTargetTransform = VehicleTools.RPC.VehicleRecallRPC.ResolveLiveAnchorTransform(state.VehiclePersistentId);
    Vector3? targetWorldPosition = liveTargetTransform != null
      ? liveTargetTransform.position
      : (status.Exists ? status.WorldPosition : (Vector3?)null);

    StartChannel(player, item, (p, toolItem) =>
    {
      VehicleTools.RPC.VehicleRecallRPC.RequestTeleportFromClient(p, toolItem);
    }, targetWorldPosition: targetWorldPosition, targetTransform: liveTargetTransform, vehiclePersistentId: state.VehiclePersistentId);
  }

  /// <summary>
  /// Displays a Vehicle Recall HUD message in the top-left corner unless disabled locally via config.
  /// Valheim's MessageHud only supports TopLeft and Center; TopLeft avoids the distracting center banner.
  /// </summary>
  public static void ShowRecallMessage(Player? player, string? message)
  {
    if (player == null || string.IsNullOrEmpty(message)) return;
    if (RecallConfig.EnableRecallMessages != null && !RecallConfig.EnableRecallMessages.Value) return;
    player.Message(MessageHud.MessageType.TopLeft, message);
  }

  public static void StartChannel(
    Player player,
    ItemDrop.ItemData item,
    Action<Player, ItemDrop.ItemData> onComplete,
    Action<RecallFailureReason>? onCancel = null,
    Vector3? targetWorldPosition = null,
    Transform? targetTransform = null,
    int vehiclePersistentId = 0)
  {
    if (player == null || item == null) return;
    if (_channelComponent == null)
    {
      var go = new GameObject("ValheimVehicles_RecallChannelHost");
      UnityEngine.Object.DontDestroyOnLoad(go);
      _channelComponent = go.AddComponent<VehicleRecallChannelComponent>();
    }
    else
    {
      if (_channelComponent.gameObject != null && !_channelComponent.gameObject.activeSelf)
      {
        _channelComponent.gameObject.SetActive(true);
      }

      if (!_channelComponent.enabled)
      {
        _channelComponent.enabled = true;
      }
    }

    var duration = RecallConfig.RecallChannelDurationSeconds != null
      ? RecallConfig.RecallChannelDurationSeconds.Value
      : 3f;
    var playerZdoId = VehicleTools.RPC.VehicleRecallRPC.GetPlayerZdoId(player);
    var channelSeq = ++_channelSequence;
    _channelComponent.BeginChannel(player, item, duration, (p, toolItem) =>
    {
      VehicleTools.RPC.VehicleRecallRPC.BroadcastChannelVfx(
        active: false,
        playBreakEffect: false,
        VehicleTools.RPC.VehicleRecallRPC.GetPlayerZdoId(p),
        p.transform.position,
        0f,
        false,
        Vector3.zero,
        channelSequence: channelSeq);
      onComplete(p, toolItem);
    }, reason =>
    {
      VehicleTools.RPC.VehicleRecallRPC.BroadcastChannelVfx(
        active: false,
        playBreakEffect: true,
        playerZdoId,
        player != null ? player.transform.position : Vector3.zero,
        0f,
        false,
        Vector3.zero,
        channelSequence: channelSeq);
      if (reason == RecallFailureReason.CancelledByDamage)
      {
        ShowRecallMessage(player, ToolsTranslations.Recall_ErrorCancelledDamage);
      }
      else if (reason == RecallFailureReason.CancelledByMovement)
      {
        ShowRecallMessage(player, ToolsTranslations.Recall_ErrorCancelledMoved);
      }
      else if (reason == RecallFailureReason.CancelledByPlayer)
      {
        ShowRecallMessage(player, ToolsTranslations.Recall_ErrorCancelledPlayer);
      }

      onCancel?.Invoke(reason);
    }, targetWorldPosition, targetTransform);

    if (_channelComponent.IsChanneling)
    {
      var beamCfg = RecallConfig.BuildTeleportBeamConfig();
      var widthScale = RecallConfig.TeleportVfxWidthScale != null ? RecallConfig.TeleportVfxWidthScale.Value : 1.0f;
      var effectiveTargetPos = targetTransform != null
        ? targetTransform.position
        : (targetWorldPosition ?? Vector3.zero);
      var effectiveHasTarget = targetTransform != null || targetWorldPosition.HasValue;
      VehicleTools.RPC.VehicleRecallRPC.BroadcastChannelVfx(
        active: true,
        playBreakEffect: false,
        playerZdoId,
        player.transform.position,
        duration,
        effectiveHasTarget,
        effectiveTargetPos,
        channelSequence: channelSeq,
        animationSetOverride: RecallConfig.GetTeleportAnimationSet(),
        colorOverride: beamCfg.Color,
        widthScaleOverride: widthScale,
        vehiclePersistentId: vehiclePersistentId);
    }
  }

  public static string FormatFailureReason(
    RecallFailureReason reason,
    float distance = 0f,
    float maxDistance = 0f,
    float currentCharge = 0f,
    float requiredCharge = 0f,
    float cooldownRemainingSeconds = 0f)
  {
    switch (reason)
    {
      case RecallFailureReason.Unbound:
        return ToolsTranslations.Recall_ErrorUnbound;
      case RecallFailureReason.VehicleNotFound:
        return ToolsTranslations.Recall_ErrorVehicleNotFound;
      case RecallFailureReason.BindingReset:
        return ToolsTranslations.Recall_ErrorBindingReset;
      case RecallFailureReason.NoBeaconOnVehicle:
        return ToolsTranslations.Recall_ErrorNoBeacon;
      case RecallFailureReason.OutOfRange:
        var bonusPerLevel = RecallConfig.UpgradeDistanceBonusPerLevel != null
          ? RecallConfig.UpgradeDistanceBonusPerLevel.Value
          : 500f;
        return bonusPerLevel > 0f
          ? string.Format(ToolsTranslations.Recall_ErrorOutOfRangeUpgradeFormat, distance, maxDistance, bonusPerLevel)
          : string.Format(ToolsTranslations.Recall_ErrorOutOfRangeFormat, distance, maxDistance);
      case RecallFailureReason.InsufficientCharge:
        if (requiredCharge > 0f && distance > 0f)
        {
          return string.Format(ToolsTranslations.Recall_ErrorInsufficientChargeDetailsFormat, currentCharge, requiredCharge, distance);
        }

        if (requiredCharge > 0f)
        {
          return string.Format(ToolsTranslations.Recall_ErrorInsufficientChargeAmountFormat, currentCharge, requiredCharge);
        }

        return ToolsTranslations.Recall_ErrorInsufficientCharge;
      case RecallFailureReason.CooldownActive:
        return cooldownRemainingSeconds > 0f
          ? string.Format(ToolsTranslations.Recall_ErrorCooldownRemainingFormat, Mathf.CeilToInt(cooldownRemainingSeconds))
          : ToolsTranslations.Recall_ErrorCooldown;
      case RecallFailureReason.PortalRestricted:
        var requiredQuality = RecallConfig.OreBypassRequiredQuality != null
          ? RecallConfig.OreBypassRequiredQuality.Value
          : 4;
        return string.Format(ToolsTranslations.Recall_ErrorPortalRestrictedTierFormat, requiredQuality);
      case RecallFailureReason.VehicleFabricatingOrScrapping:
        return ToolsTranslations.Recall_ErrorFabricating;
      case RecallFailureReason.PowerSystemMissing:
        return ToolsTranslations.Recall_ErrorRequiresPowerSystem;
      case RecallFailureReason.NoNetworkInRange:
        return ToolsTranslations.Recall_ErrorNoNetworkInRange;
      case RecallFailureReason.PermissionDenied:
        return ToolsTranslations.Recall_ErrorPermissionDenied;
      default:
        return ToolsTranslations.Recall_ErrorInvalidItem;
    }
  }
}
