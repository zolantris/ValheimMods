using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Components;
using VehicleTools.Config;
using VehicleTools.Controllers;
using VehicleTools.Integrations;
using VehicleTools.Patches;
using VehicleTools.Prefabs;
using VehicleTools.Services;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace VehicleTools.RPC;

/// <summary>
/// Registers and handles server-authoritative Vehicle Recall & Recall Beacon RPCs:
/// epoch revocation, discovered vehicle status queries, beacon Eitr fueling & tool transfers,
/// VFX fan-out, and teleport validation.
/// </summary>
public static class VehicleRecallRPC
{
  public const string RpcQueryDiscoveredStatus = "ValheimVehicles_Recall_QueryDiscoveredStatus";
  public const string RpcDiscoveredStatusReply = "ValheimVehicles_Recall_DiscoveredStatusReply";
  public const string RpcResetVehicleBindings = "ValheimVehicles_Recall_ResetVehicleBindings";
  public const string RpcVehicleEpochChanged = "ValheimVehicles_Recall_VehicleEpochChanged";
  public const string RpcRequestTeleport = "ValheimVehicles_Recall_RequestTeleport";
  public const string RpcTeleportReply = "ValheimVehicles_Recall_TeleportReply";
  public const string RpcBeaconBroadcastVfx = "ValheimVehicles_RecallBeacon_BroadcastVfx";
  public const string RpcBeaconSlotAnimation = "ValheimVehicles_RecallBeacon_SlotAnimation";
  public const string RpcChannelVfx = "ValheimVehicles_Recall_ChannelVfx";
  public const string RpcRenameAnchor = "ValheimVehicles_Recall_RenameAnchor";

  private static RPCEntity? _queryDiscoveredStatusRpc;
  private static RPCEntity? _discoveredStatusReplyRpc;
  private static RPCEntity? _resetVehicleBindingsRpc;
  private static RPCEntity? _vehicleEpochChangedRpc;
  private static RPCEntity? _requestTeleportRpc;
  private static RPCEntity? _teleportReplyRpc;
  private static RPCEntity? _beaconBroadcastVfxRpc;
  private static RPCEntity? _beaconSlotAnimationRpc;
  private static RPCEntity? _channelVfxRpc;
  private static RPCEntity? _renameAnchorRpc;
  private static readonly Dictionary<long, VehicleRecallChannelComponent> _remoteChannelHosts = new();
  private static readonly Dictionary<long, int> _remoteChannelSequences = new();

  public static event Action<int, int>? OnVehicleEpochChanged;
  public static event Action<List<RecallVehicleStatus>>? OnDiscoveredStatusReceived;

  public static void RegisterAll()
  {
    _queryDiscoveredStatusRpc = RPCManager.RegisterRPC(RpcQueryDiscoveredStatus, RPC_Recall_QueryDiscoveredStatus);
    _discoveredStatusReplyRpc = RPCManager.RegisterRPC(RpcDiscoveredStatusReply, RPC_Recall_DiscoveredStatusReply);
    _resetVehicleBindingsRpc = RPCManager.RegisterRPC(RpcResetVehicleBindings, RPC_Recall_ResetVehicleBindings);
    _vehicleEpochChangedRpc = RPCManager.RegisterRPC(RpcVehicleEpochChanged, RPC_Recall_VehicleEpochChanged);
    _requestTeleportRpc = RPCManager.RegisterRPC(RpcRequestTeleport, RPC_Recall_RequestTeleport);
    _teleportReplyRpc = RPCManager.RegisterRPC(RpcTeleportReply, RPC_Recall_TeleportReply);
    _beaconBroadcastVfxRpc = RPCManager.RegisterRPC(RpcBeaconBroadcastVfx, RPC_RecallBeacon_BroadcastVfx);
    _beaconSlotAnimationRpc = RPCManager.RegisterRPC(RpcBeaconSlotAnimation, RPC_RecallBeacon_SlotAnimation);
    _channelVfxRpc = RPCManager.RegisterRPC(RpcChannelVfx, RPC_Recall_ChannelVfx);
    _renameAnchorRpc = RPCManager.RegisterRPC(RpcRenameAnchor, RPC_Recall_RenameAnchor);
  }

  internal static void ResetRegisteredEntitiesForTests()
  {
    _queryDiscoveredStatusRpc = null;
    _discoveredStatusReplyRpc = null;
    _resetVehicleBindingsRpc = null;
    _vehicleEpochChangedRpc = null;
    _requestTeleportRpc = null;
    _teleportReplyRpc = null;
    _beaconBroadcastVfxRpc = null;
    _beaconSlotAnimationRpc = null;
    _channelVfxRpc = null;
    _renameAnchorRpc = null;
    ClearRemoteChannelHosts();
  }

  private static void EnsureRegistered()
  {
    if (_requestTeleportRpc == null || !RPCManager.rpcEntities.ContainsKey(RPCEntity.GetRPCName(RpcRequestTeleport)))
    {
      RegisterAll();
    }

    if (ZRoutedRpc.instance != null && !RPCManager.HasRegistered)
    {
      RPCManager.RegisterAllRPCs();
    }
  }

  public static int GetVehicleRecallEpoch(ZDO? zdo)
  {
    if (zdo == null || !zdo.IsValid()) return RecallConstants.DefaultRecallEpoch;
    var epoch = zdo.GetInt(VehicleZdoVars.VehicleRecallEpoch, RecallConstants.DefaultRecallEpoch);
    return epoch > 0 ? epoch : RecallConstants.DefaultRecallEpoch;
  }

  public static int BumpVehicleRecallEpoch(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return RecallConstants.DefaultRecallEpoch;
    var next = GetVehicleRecallEpoch(zdo) + 1;
    zdo.Set(VehicleZdoVars.VehicleRecallEpoch, next);
    return next;
  }

  public static bool HasActiveBeaconOnVehicle(int vehiclePersistentId, out Vector3 beaconLocalOffset)
  {
    return HasActiveBeaconOnVehicle(vehiclePersistentId, out beaconLocalOffset, out _, out _);
  }

  public static bool HasActiveBeaconOnVehicle(
    int vehiclePersistentId,
    out Vector3 beaconLocalOffset,
    out Quaternion beaconLocalRotation,
    out ZDOID beaconZdoId)
  {
    beaconLocalOffset = Vector3.zero;
    beaconLocalRotation = Quaternion.identity;
    beaconZdoId = ZDOID.None;
    if (vehiclePersistentId == 0 || ZDOMan.instance == null) return false;

    var beaconPrefabHash = PrefabNames.VehicleRecallBeacon.GetStableHashCode();
    if (ZdoWatchController.Instance != null)
    {
      var targetZdo = ZdoWatchController.Instance.GetZdo(vehiclePersistentId);
      if (targetZdo != null && targetZdo.IsValid() && targetZdo.GetPrefab() == beaconPrefabHash)
      {
        beaconLocalOffset = Vector3.zero;
        beaconLocalRotation = Quaternion.identity;
        beaconZdoId = targetZdo.m_uid;
        return true;
      }
    }

    var allZdos = ZDOMan.instance.m_objectsByID;
    if (allZdos == null) return false;
    foreach (var zdo in allZdos.Values)
    {
      if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() != beaconPrefabHash) continue;
      if (zdo.GetInt(VehicleZdoVars.MBParentId, 0) == vehiclePersistentId)
      {
        beaconLocalOffset = zdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
        beaconLocalRotation = Teleport_Patch.GetVehiclePieceLocalRotation(zdo);
        beaconZdoId = zdo.m_uid;
        return true;
      }
    }

    return false;
  }

  public static Transform? ResolveLiveAnchorTransform(int vehiclePersistentId)
  {
    if (vehiclePersistentId == 0) return null;

    var beaconTransform = VehicleRecallBeaconComponent.FindBeaconTransformByAnchorId(vehiclePersistentId);
    if (beaconTransform != null)
    {
      return beaconTransform;
    }

    if (ZdoWatchController.Instance != null && ZNetScene.instance != null)
    {
      var zdo = ZdoWatchController.Instance.GetZdo(vehiclePersistentId);
      if (zdo != null && zdo.IsValid())
      {
        var nv = ZNetScene.instance.FindInstance(zdo);
        if (nv != null && nv.transform != null)
        {
          return nv.transform;
        }
      }
    }

    return null;
  }

  public static RecallVehicleStatus BuildVehicleStatus(int vehiclePersistentId)
  {
    var status = new RecallVehicleStatus
    {
      VehiclePersistentId = vehiclePersistentId,
      Exists = false
    };

    if (vehiclePersistentId == 0 || ZdoWatchController.Instance == null)
    {
      return status;
    }

    var zdo = ZdoWatchController.Instance.GetZdo(vehiclePersistentId);
    if (zdo == null || !zdo.IsValid())
    {
      return status;
    }

    status.Exists = true;
    status.CurrentEpoch = GetVehicleRecallEpoch(zdo);
    var liveAnchorTransform = ResolveLiveAnchorTransform(vehiclePersistentId);
    status.WorldPosition = liveAnchorTransform != null ? liveAnchorTransform.position : zdo.GetPosition();
    status.HasActiveBeacon = HasActiveBeaconOnVehicle(vehiclePersistentId, out _);
    status.IsLockedByFabricationOrScrap = FabricationServiceRegistry.Current.IsVehicleFabricating(vehiclePersistentId);

    var prefabHash = zdo.GetPrefab();
    var isStandaloneBeacon = prefabHash == PrefabNames.VehicleRecallBeacon.GetStableHashCode();
    if (isStandaloneBeacon)
    {
      status.HasActiveBeacon = true;
      status.LiveVariant = "Beacon";
      status.LiveName = zdo.GetString(RecallConstants.ZdoVehicleNameKey, string.Empty);
      if (string.IsNullOrEmpty(status.LiveName))
      {
        status.LiveName = $"{ToolsTranslations.RecallBeacon_Name} #{vehiclePersistentId}";
      }

      return status;
    }

    status.LiveVariant = ResolveVariantFromPrefabHash(prefabHash);
    if (liveAnchorTransform == null &&
        status.LiveVariant == "Rail" &&
        RailServiceRegistry.IsRailSystemActive &&
        ZNet.instance != null)
    {
      var rawCarId = zdo.GetString(RailZdoVars.RailCarId, string.Empty);
      if (RailServiceRegistry.Current.TryResolveRailVehiclePose(
            rawCarId,
            zdo.m_uid.UserID,
            zdo.m_uid.ID,
            ZNet.instance.GetTime().Ticks,
            status.WorldPosition,
            out var livePos,
            out _))
      {
        status.WorldPosition = livePos;
      }
    }

    status.LiveName = zdo.GetString(RecallConstants.ZdoVehicleNameKey, string.Empty);
    if (string.IsNullOrEmpty(status.LiveName))
    {
      status.LiveName = $"{status.LiveVariant} #{vehiclePersistentId}";
    }

    return status;
  }

  private static string ResolveVariantFromPrefabHash(int prefabHash)
  {
    if (prefabHash == PrefabNames.LandVehicle.GetStableHashCode()) return "Land";
    if (prefabHash == PrefabNames.AirVehicle.GetStableHashCode()) return "Air";
    if (prefabHash == PrefabNames.RailVehicle.GetStableHashCode()) return "Rail";
    return "Water";
  }

  public static void RequestResetVehicleBindings(ZDOID vehicleZdoId, int vehiclePersistentId)
  {
    if (ZRoutedRpc.instance == null) return;
    EnsureRegistered();
    var pkg = new ZPackage();
    pkg.Write(vehicleZdoId);
    pkg.Write(vehiclePersistentId);
    _resetVehicleBindingsRpc!.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestDiscoveredStatus(IReadOnlyList<int> vehicleIds)
  {
    if (ZRoutedRpc.instance == null || vehicleIds == null || vehicleIds.Count == 0) return;
    EnsureRegistered();
    var pkg = new ZPackage();
    pkg.Write(vehicleIds.Count);
    for (var i = 0; i < vehicleIds.Count; i++)
    {
      pkg.Write(vehicleIds[i]);
    }

    _queryDiscoveredStatusRpc!.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestTeleportFromClient(Player player, ItemDrop.ItemData toolItem)
  {
    if (player == null || toolItem == null) return;
    if (ZRoutedRpc.instance == null || ZNet.instance == null)
    {
      LoggerProvider.LogWarning("[VehicleRecallRPC] Cannot request recall teleport: ZNet or ZRoutedRpc is unavailable.");
      VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.Recall_ErrorNetworkUnavailable);
      return;
    }

    EnsureRegistered();
    var state = RecallItemDataCodec.ReadForWorld(toolItem.m_customData, VehicleDiscoveryService.ResolveWorldKey());
    var beamConfig = RecallConfig.BuildTeleportBeamConfig();
    var pkg = new ZPackage();
    pkg.Write(state.VehiclePersistentId);
    pkg.Write(state.RecallEpoch);
    pkg.Write(state.StoredCharge);
    pkg.Write(toolItem.m_quality);
    pkg.Write(player.transform.position);
    pkg.Write(player.IsTeleportable(false));
    pkg.Write(true);
    pkg.Write((int)RecallConfig.GetTeleportAnimationSet());
    pkg.Write(beamConfig.Color.r);
    pkg.Write(beamConfig.Color.g);
    pkg.Write(beamConfig.Color.b);
    pkg.Write(beamConfig.Color.a);

    _requestTeleportRpc!.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRenameAnchor(int anchorPersistentId, string? newName)
  {
    if (anchorPersistentId == 0 || ZRoutedRpc.instance == null) return;
    EnsureRegistered();
    var pkg = new ZPackage();
    pkg.Write(anchorPersistentId);
    pkg.Write(RecallVehicleListCore.SanitizeAnchorName(newName));
    _renameAnchorRpc!.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  internal static ZDOID GetPlayerZdoId(Player? player)
  {
    if (player == null) return ZDOID.None;
    try
    {
      return player.GetZDOID();
    }
    catch
    {
      return ZDOID.None;
    }
  }

  public static void BroadcastVfxToNearbyPeers(
    RecallVfxKind kind,
    Vector3 beaconPos,
    Vector3 playerPos,
    ZDOID playerZdoId = default,
    Color? colorOverride = null,
    int vehiclePersistentId = 0)
  {
    if (ZRoutedRpc.instance == null) return;
    if (RecallConfig.EnableBeaconTransferVfx != null && !RecallConfig.EnableBeaconTransferVfx.Value) return;
    EnsureRegistered();
    var pkg = new ZPackage();
    pkg.Write((int)kind);
    pkg.Write(beaconPos);
    pkg.Write(playerPos);
    pkg.Write(playerZdoId);
    pkg.Write(colorOverride.HasValue);
    if (colorOverride.HasValue)
    {
      var c = colorOverride.Value;
      pkg.Write(c.r);
      pkg.Write(c.g);
      pkg.Write(c.b);
      pkg.Write(c.a);
    }
    pkg.Write(vehiclePersistentId);
    _beaconBroadcastVfxRpc!.Send(ZRoutedRpc.Everybody, pkg);
  }

  public static void BroadcastBeaconSlotAnimation(
    ZDOID beaconZdoId,
    Vector3 beaconPos,
    ZDOID playerZdoId,
    bool slotHandheldVisual,
    float chargingDuration)
  {
    if (ZRoutedRpc.instance == null) return;
    EnsureRegistered();
    var pkg = new ZPackage();
    pkg.Write(beaconZdoId);
    pkg.Write(beaconPos);
    pkg.Write(playerZdoId);
    pkg.Write(slotHandheldVisual);
    pkg.Write(chargingDuration);
    _beaconSlotAnimationRpc!.Send(ZRoutedRpc.Everybody, pkg, canRunOnClient: false);
  }

  public static void BroadcastChannelVfx(
    bool active,
    bool playBreakEffect,
    ZDOID playerZdoId,
    Vector3 playerPos,
    float durationSeconds,
    bool hasTargetPos,
    Vector3 targetPos,
    int channelSequence = 0,
    RecallTeleportAnimationSet? animationSetOverride = null,
    Color? colorOverride = null,
    float? widthScaleOverride = null,
    int vehiclePersistentId = 0)
  {
    if (ZRoutedRpc.instance == null) return;
    EnsureRegistered();
    var pkg = new ZPackage();
    pkg.Write(active);
    pkg.Write(playBreakEffect);
    pkg.Write(playerZdoId);
    pkg.Write(playerPos);
    pkg.Write(durationSeconds);
    pkg.Write(hasTargetPos);
    pkg.Write(targetPos);
    pkg.Write(channelSequence);
    var hasVfxStyle = animationSetOverride.HasValue || colorOverride.HasValue || widthScaleOverride.HasValue;
    pkg.Write(hasVfxStyle);
    if (hasVfxStyle)
    {
      var animSet = animationSetOverride ?? RecallConfig.GetTeleportAnimationSet();
      var color = colorOverride ?? RecallConfig.BuildTeleportBeamConfig().Color;
      var widthScale = widthScaleOverride ?? (RecallConfig.TeleportVfxWidthScale != null ? RecallConfig.TeleportVfxWidthScale.Value : 1.0f);
      pkg.Write((int)animSet);
      pkg.Write(color.r);
      pkg.Write(color.g);
      pkg.Write(color.b);
      pkg.Write(color.a);
      pkg.Write(widthScale);
    }
    pkg.Write(vehiclePersistentId);
    _channelVfxRpc!.Send(ZRoutedRpc.Everybody, pkg, canRunOnClient: false);
  }

  internal static void ClearRemoteChannelHosts()
  {
    foreach (var kvp in _remoteChannelHosts)
    {
      if (kvp.Value != null && kvp.Value.gameObject != null)
      {
        UnityEngine.Object.Destroy(kvp.Value.gameObject);
      }
    }

    _remoteChannelHosts.Clear();
    _remoteChannelSequences.Clear();
  }

  private static IEnumerator RPC_Recall_QueryDiscoveredStatus(long sender, ZPackage pkg)
  {
    Server_QueryDiscoveredStatus(sender, pkg);
    yield break;
  }

  private static IEnumerator RPC_Recall_DiscoveredStatusReply(long sender, ZPackage pkg)
  {
    Client_DiscoveredStatusReply(sender, pkg);
    yield break;
  }

  private static IEnumerator RPC_Recall_ResetVehicleBindings(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    var vehicleZdoId = pkg.ReadZDOID();
    var vehiclePersistentId = pkg.ReadInt();
    Server_ResetVehicleBindings(sender, vehicleZdoId, vehiclePersistentId);
    yield break;
  }

  private static IEnumerator RPC_Recall_VehicleEpochChanged(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    var vehiclePersistentId = pkg.ReadInt();
    var newEpoch = pkg.ReadInt();
    Client_VehicleEpochChanged(sender, vehiclePersistentId, newEpoch);
    yield break;
  }

  private static IEnumerator RPC_Recall_RequestTeleport(long sender, ZPackage pkg)
  {
    Server_RequestTeleport(sender, pkg);
    yield break;
  }

  private static IEnumerator RPC_Recall_TeleportReply(long sender, ZPackage pkg)
  {
    Client_TeleportReply(sender, pkg);
    yield break;
  }

  private static IEnumerator RPC_RecallBeacon_BroadcastVfx(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    var kindInt = pkg.ReadInt();
    var beaconPos = pkg.ReadVector3();
    var playerPos = pkg.ReadVector3();
    var playerZdoId = pkg.GetPos() < pkg.Size() ? pkg.ReadZDOID() : ZDOID.None;
    Color? colorOverride = null;
    if (pkg.GetPos() < pkg.Size() && pkg.ReadBool())
    {
      colorOverride = new Color(pkg.ReadSingle(), pkg.ReadSingle(), pkg.ReadSingle(), pkg.ReadSingle());
    }
    var vehiclePersistentId = pkg.GetPos() < pkg.Size() ? pkg.ReadInt() : 0;
    Client_BeaconBroadcastVfx(sender, kindInt, beaconPos, playerPos, playerZdoId, colorOverride, vehiclePersistentId);
    yield break;
  }

  private static IEnumerator RPC_RecallBeacon_SlotAnimation(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    var beaconZdoId = pkg.ReadZDOID();
    var beaconPos = pkg.ReadVector3();
    var playerZdoId = pkg.ReadZDOID();
    var slotHandheldVisual = pkg.ReadBool();
    var chargingDuration = pkg.ReadSingle();
    Client_BeaconSlotAnimation(sender, beaconZdoId, beaconPos, playerZdoId, slotHandheldVisual, chargingDuration);
    yield break;
  }

  private static IEnumerator RPC_Recall_ChannelVfx(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    var active = pkg.ReadBool();
    var playBreakEffect = pkg.ReadBool();
    var playerZdoId = pkg.ReadZDOID();
    var playerPos = pkg.ReadVector3();
    var durationSeconds = pkg.ReadSingle();
    var hasTargetPos = pkg.ReadBool();
    var targetPos = pkg.ReadVector3();
    var channelSequence = pkg.GetPos() < pkg.Size() ? pkg.ReadInt() : 0;
    RecallTeleportAnimationSet? animSetOverride = null;
    Color? colorOverride = null;
    float? widthScaleOverride = null;
    if (pkg.GetPos() < pkg.Size() && pkg.ReadBool())
    {
      animSetOverride = (RecallTeleportAnimationSet)pkg.ReadInt();
      colorOverride = new Color(pkg.ReadSingle(), pkg.ReadSingle(), pkg.ReadSingle(), pkg.ReadSingle());
      widthScaleOverride = pkg.ReadSingle();
    }
    var vehiclePersistentId = pkg.GetPos() < pkg.Size() ? pkg.ReadInt() : 0;
    Client_ChannelVfx(
      sender,
      active,
      playBreakEffect,
      playerZdoId,
      playerPos,
      durationSeconds,
      hasTargetPos,
      targetPos,
      channelSequence,
      animSetOverride,
      colorOverride,
      widthScaleOverride,
      vehiclePersistentId);
    yield break;
  }

  private static IEnumerator RPC_Recall_RenameAnchor(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    var anchorPersistentId = pkg.ReadInt();
    var newName = pkg.ReadString();
    Server_RenameAnchor(sender, anchorPersistentId, newName);
    yield break;
  }

  internal static bool Server_RenameAnchor(long sender, int anchorPersistentId, string? newName)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || anchorPersistentId == 0) return false;
    if (ZdoWatchController.Instance == null) return false;
    var zdo = ZdoWatchController.Instance.GetZdo(anchorPersistentId);
    if (zdo == null || !zdo.IsValid()) return false;

    var sanitized = RecallVehicleListCore.SanitizeAnchorName(newName);
    zdo.Set(RecallConstants.ZdoVehicleNameKey, sanitized);
    return true;
  }

  private static void Server_QueryDiscoveredStatus(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || pkg == null) return;
    var count = pkg.ReadInt();
    if (count < 0 || count > 256) return;

    var reply = new ZPackage();
    reply.Write(count);
    for (var i = 0; i < count; i++)
    {
      var id = pkg.ReadInt();
      var status = BuildVehicleStatus(id);
      reply.Write(status.VehiclePersistentId);
      reply.Write(status.Exists);
      reply.Write(status.HasActiveBeacon);
      reply.Write(status.CurrentEpoch);
      reply.Write(status.LiveName ?? string.Empty);
      reply.Write(status.LiveVariant ?? string.Empty);
      reply.Write(status.WorldPosition);
      reply.Write(status.IsLockedByFabricationOrScrap);
    }

    EnsureRegistered();
    _discoveredStatusReplyRpc!.Send(sender, reply);
  }

  private static void Client_DiscoveredStatusReply(long sender, ZPackage pkg)
  {
    if (pkg == null) return;
    var count = pkg.ReadInt();
    if (count < 0 || count > 256) return;

    var results = new List<RecallVehicleStatus>(count);
    for (var i = 0; i < count; i++)
    {
      results.Add(new RecallVehicleStatus
      {
        VehiclePersistentId = pkg.ReadInt(),
        Exists = pkg.ReadBool(),
        HasActiveBeacon = pkg.ReadBool(),
        CurrentEpoch = pkg.ReadInt(),
        LiveName = pkg.ReadString(),
        LiveVariant = pkg.ReadString(),
        WorldPosition = pkg.ReadVector3(),
        IsLockedByFabricationOrScrap = pkg.ReadBool()
      });
    }

    OnDiscoveredStatusReceived?.Invoke(results);
  }

  internal static void Server_ResetVehicleBindings(long sender, ZDOID vehicleZdoId, int vehiclePersistentId)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var zdo = ZDOMan.instance != null && !vehicleZdoId.IsNone()
      ? ZDOMan.instance.GetZDO(vehicleZdoId)
      : (ZdoWatchController.Instance != null ? ZdoWatchController.Instance.GetZdo(vehiclePersistentId) : null);

    if (zdo == null || !zdo.IsValid()) return;

    var requireAdminOrCreator = RecallConfig.ResetToolsRequireAdminOrCreator != null &&
                                RecallConfig.ResetToolsRequireAdminOrCreator.Value;
    if (requireAdminOrCreator)
    {
      var peer = ZNet.instance.GetPeer(sender);
      var isAdmin = peer != null && ZNet.instance.ListContainsId(ZNet.instance.m_adminList, peer.m_socket.GetHostName());
      var creatorId = zdo.GetLong("creator", 0L);
      if (!isAdmin && creatorId != 0L && sender != creatorId)
      {
        return;
      }
    }

    var newEpoch = BumpVehicleRecallEpoch(zdo);
    EnsureRegistered();
    var pkg = new ZPackage();
    pkg.Write(vehiclePersistentId);
    pkg.Write(newEpoch);
    _vehicleEpochChangedRpc!.Send(ZRoutedRpc.Everybody, pkg);
  }

  private static void Client_VehicleEpochChanged(long sender, int vehiclePersistentId, int newEpoch)
  {
    OnVehicleEpochChanged?.Invoke(vehiclePersistentId, newEpoch);
    var player = Player.m_localPlayer;
    if (player != null)
    {
      VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.Recall_StatusAllToolsRemoved);
    }
  }

  private static void Server_RequestTeleport(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || pkg == null) return;

    var vehicleId = pkg.ReadInt();
    var boundEpoch = pkg.ReadInt();
    var storedCharge = pkg.ReadSingle();
    var maxQ = RecallConfig.MaxToolQuality != null ? RecallConfig.MaxToolQuality.Value : 6;
    var quality = RecallValidationCore.ClampQuality(pkg.ReadInt(), maxQ);
    var playerPos = pkg.ReadVector3();
    var isTeleportable = pkg.ReadBool();
    Color? vfxColorOverride = null;
    if (pkg.GetPos() < pkg.Size() && pkg.ReadBool())
    {
      _ = pkg.ReadInt(); // animationSet (reserved for future arrival FX variants)
      vfxColorOverride = new Color(pkg.ReadSingle(), pkg.ReadSingle(), pkg.ReadSingle(), pkg.ReadSingle());
    }

    var status = BuildVehicleStatus(vehicleId);
    var distance = status.Exists ? Vector3.Distance(playerPos, status.WorldPosition) : 0f;
    var cooldownRemaining = VehicleRecallController.GetRemainingCooldown(sender, Time.time);

    var binding = new RecallBindingState
    {
      VehiclePersistentId = vehicleId,
      RecallEpoch = boundEpoch,
      StoredCharge = storedCharge
    };

    var reason = RecallValidationCore.ValidateTeleportRequest(
      binding,
      status,
      quality,
      distance,
      cooldownRemaining,
      isTeleportable,
      RecallConfig.RequireBeaconOnVehicleToRecall == null || RecallConfig.RequireBeaconOnVehicleToRecall.Value,
      RecallConfig.RespectVanillaPortalRestrictions == null || RecallConfig.RespectVanillaPortalRestrictions.Value,
      RecallConfig.AllowUpgradeToBypassPortalRestrictions == null || RecallConfig.AllowUpgradeToBypassPortalRestrictions.Value,
      RecallConfig.OreBypassRequiredQuality != null ? RecallConfig.OreBypassRequiredQuality.Value : 4,
      RecallConfig.BaseMaxRecallDistanceMeters != null ? RecallConfig.BaseMaxRecallDistanceMeters.Value : 1000f,
      RecallConfig.UpgradeDistanceBonusPerLevel != null ? RecallConfig.UpgradeDistanceBonusPerLevel.Value : 500f,
      RecallConfig.BaseEnergyCostPerRecall != null ? RecallConfig.BaseEnergyCostPerRecall.Value : 25f,
      RecallConfig.DistanceEnergyCostPer1000m != null ? RecallConfig.DistanceEnergyCostPer1000m.Value : 50f,
      RecallConfig.UpgradeEnergyDiscountPerLevel != null ? RecallConfig.UpgradeEnergyDiscountPerLevel.Value : 0f,
      out var energyCost,
      out var maxDistance,
      RecallConfig.UpgradeDistanceBonusPerLevelHighTier != null ? RecallConfig.UpgradeDistanceBonusPerLevelHighTier.Value : 1000f);

    var reply = new ZPackage();
    reply.Write(reason == RecallFailureReason.None);
    reply.Write((int)reason);
    reply.Write(vehicleId);
    reply.Write(energyCost);
    reply.Write(distance);
    reply.Write(maxDistance);
    reply.Write(storedCharge);
    reply.Write(cooldownRemaining);

    if (reason == RecallFailureReason.None)
    {
      var hasBeacon = HasActiveBeaconOnVehicle(
        vehicleId,
        out var beaconOffset,
        out var beaconLocalRot,
        out var beaconZdoId);
      var targetZdo = ZdoWatchController.Instance != null ? ZdoWatchController.Instance.GetZdo(vehicleId) : null;
      var isStandaloneBeacon = targetZdo != null &&
                               targetZdo.IsValid() &&
                               targetZdo.GetPrefab() == PrefabNames.VehicleRecallBeacon.GetStableHashCode() &&
                               targetZdo.GetInt(VehicleZdoVars.MBParentId, 0) == 0;

      var targetPos = status.WorldPosition;
      var targetRot = targetZdo != null && targetZdo.IsValid() ? targetZdo.GetRotation() : Quaternion.identity;
      var hasLiveTeleportPoint = false;
      var liveTeleportPos = Vector3.zero;
      var liveTeleportRot = Quaternion.identity;
      var hasTpLocal = VehicleRecallBeaconPrefab.HasTeleportPoint;
      var tpLocalPos = VehicleRecallBeaconPrefab.TeleportPointLocalPosition;
      var tpLocalRot = VehicleRecallBeaconPrefab.TeleportPointLocalRotation;

      if (targetZdo != null && targetZdo.IsValid())
      {
        var targetNv = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(targetZdo) : null;
        if (targetNv != null)
        {
          targetPos = targetNv.transform.position;
          targetRot = targetNv.transform.rotation;

          if (isStandaloneBeacon)
          {
            var liveTp = Teleport_Patch.FindTeleportPointChild(targetNv.transform);
            if (liveTp != null)
            {
              hasLiveTeleportPoint = true;
              liveTeleportPos = liveTp.position;
              liveTeleportRot = liveTp.rotation;
            }
          }
          else if (hasBeacon && !beaconZdoId.IsNone() && ZDOMan.instance != null && ZNetScene.instance != null)
          {
            var beaconZdo = ZDOMan.instance.GetZDO(beaconZdoId);
            var beaconNv = beaconZdo != null && beaconZdo.IsValid()
              ? ZNetScene.instance.FindInstance(beaconZdo)
              : null;
            var vehicleManager = targetNv.GetComponent<VehicleManager>();
            if (beaconNv != null &&
                Teleport_Patch.IsTransformMountedOnVehicle(beaconNv.transform, targetNv.transform, vehicleManager))
            {
              var liveTp = Teleport_Patch.FindTeleportPointChild(beaconNv.transform);
              if (liveTp != null)
              {
                hasLiveTeleportPoint = true;
                liveTeleportPos = liveTp.position;
                liveTeleportRot = liveTp.rotation;
                if (!hasTpLocal)
                {
                  hasTpLocal = true;
                  tpLocalPos = beaconNv.transform.InverseTransformPoint(liveTp.position);
                  tpLocalRot = TeleportTargetTrackingCore.InverseSafe(beaconNv.transform.rotation) * liveTp.rotation;
                }
              }
            }
          }
        }
        else if (!isStandaloneBeacon &&
                 status.LiveVariant == "Rail" &&
                 RailServiceRegistry.IsRailSystemActive &&
                 ZNet.instance != null)
        {
          var rawCarId = targetZdo.GetString(RailZdoVars.RailCarId, string.Empty);
          if (RailServiceRegistry.Current.TryResolveRailVehiclePose(
                rawCarId,
                targetZdo.m_uid.UserID,
                targetZdo.m_uid.ID,
                ZNet.instance.GetTime().Ticks,
                targetZdo.GetPosition(),
                out var railPos,
                out var railRot))
          {
            targetPos = railPos;
            targetRot = railRot;
          }
        }
      }

      var effectiveLocalPos = beaconOffset;
      var effectiveLocalRot = Quaternion.identity;
      var landingRot = targetRot;
      if (hasBeacon)
      {
        RecallLandingPositionCore.ComputeBeaconTeleportLocalPose(
          beaconOffset,
          beaconLocalRot,
          hasTpLocal,
          tpLocalPos,
          tpLocalRot,
          out effectiveLocalPos,
          out effectiveLocalRot);
        landingRot = targetRot * effectiveLocalRot;
      }

      var landingPos = hasLiveTeleportPoint
        ? liveTeleportPos
        : RecallLandingPositionCore.ResolveLandingPosition(
            targetPos,
            targetRot,
            hasBeacon,
            effectiveLocalPos,
            hasBeacon,
            false,
            Vector3.zero,
            false,
            Vector3.zero,
            RecallLandingPositionCore.DefaultSafeAboveRootOffset,
            out _);
      if (hasLiveTeleportPoint)
      {
        landingRot = liveTeleportRot;
      }
      var cd = RecallConfig.RecallCooldownSeconds != null ? RecallConfig.RecallCooldownSeconds.Value : 1f;
      VehicleRecallController.SetCooldown(sender, Time.time, cd);
      reply.Write(landingPos);
      reply.Write(landingRot);
      reply.Write(hasBeacon);
      reply.Write(effectiveLocalPos);
      reply.Write(effectiveLocalRot);
      reply.Write(beaconZdoId);
      reply.Write(isStandaloneBeacon);

      BroadcastVfxToNearbyPeers(RecallVfxKind.SkyTeleportBeam, landingPos, playerPos, default, vfxColorOverride, vehicleId);
    }

    EnsureRegistered();
    _teleportReplyRpc!.Send(sender, reply);
  }

  private static void Client_TeleportReply(long sender, ZPackage pkg)
  {
    if (pkg == null) return;
    var player = Player.m_localPlayer;
    if (player == null) return;

    var success = pkg.ReadBool();
    var reason = (RecallFailureReason)pkg.ReadInt();
    var vehicleId = pkg.ReadInt();
    var energyCost = pkg.ReadSingle();
    var distance = pkg.ReadSingle();
    var maxDistance = pkg.ReadSingle();
    var storedCharge = pkg.GetPos() < pkg.Size() ? pkg.ReadSingle() : 0f;
    var cooldownRemaining = pkg.GetPos() < pkg.Size() ? pkg.ReadSingle() : 0f;

    if (!success)
    {
      var message = VehicleRecallController.FormatFailureReason(
        reason,
        distance,
        maxDistance,
        storedCharge,
        energyCost,
        cooldownRemaining);
      LoggerProvider.LogInfo($"[VehicleRecallRPC] Recall denied for vehicle {vehicleId}: {reason} (dist={distance:0}m, max={maxDistance:0}m, charge={storedCharge:0}/{energyCost:0}, cooldown={cooldownRemaining:0.0}s).");
      VehicleRecallController.ShowRecallMessage(player, message);
      return;
    }

    var landingPos = pkg.ReadVector3();
    var targetRot = pkg.ReadQuaternion();
    var hasBeacon = pkg.ReadBool();
    var beaconOffset = pkg.ReadVector3();
    var beaconLocalRot = pkg.ReadQuaternion();
    var beaconZdoId = pkg.ReadZDOID();
    var isStandaloneBeacon = pkg.GetPos() < pkg.Size() && pkg.ReadBool();

    var departurePos = player.transform.position;
    bool teleported;
    if (VehicleRecallController.OnTeleportExecuteRequested != null)
    {
      VehicleRecallController.OnTeleportExecuteRequested.Invoke(player, landingPos, targetRot, vehicleId, hasBeacon ? beaconOffset : Vector3.zero);
      teleported = true;
    }
    else if (isStandaloneBeacon)
    {
      teleported = Teleport_Patch.TeleportToObject(
        player,
        landingPos,
        targetRot,
        beaconZdoId,
        parentVehicleId: 0);
    }
    else
    {
      teleported = Teleport_Patch.TeleportToVehicle(
        player,
        landingPos,
        targetRot,
        vehicleId,
        hasBeacon ? beaconOffset : Vector3.zero,
        hasBeacon ? beaconLocalRot : Quaternion.identity,
        hasBeacon ? beaconZdoId : ZDOID.None);
    }

    if (!teleported)
    {
      LoggerProvider.LogWarning($"[VehicleRecallRPC] TeleportToVehicle returned false for vehicle {vehicleId}. Charge was not consumed.");
      VehicleRecallController.ShowRecallMessage(player, ToolsTranslations.Recall_ErrorTeleportFailed);
      return;
    }

    var toolItem = VehicleRecallController.FindRecallToolInInventory(player);
    if (toolItem != null)
    {
      VehicleRecallController.TryConsumeToolCharge(toolItem, energyCost, out _);
    }

    var cd = RecallConfig.RecallCooldownSeconds != null ? RecallConfig.RecallCooldownSeconds.Value : 1f;
    VehicleRecallController.SetCooldown(player.GetPlayerID(), Time.time, cd);

    if (RecallConfig.EnableBeaconTransferVfx == null || RecallConfig.EnableBeaconTransferVfx.Value)
    {
      var beaconTarget = ResolveLiveAnchorTransform(vehicleId) ??
                         VehicleRecallBeaconComponent.FindNearestBeaconTransform(landingPos, 5.0f);
      var effectiveBeaconPos = beaconTarget != null ? beaconTarget.position : landingPos;
      RecallTransferVfxPool.PlayTransferVfx(
        RecallVfxKind.SkyTeleportBeam,
        effectiveBeaconPos,
        departurePos,
        player.transform,
        RecallConstants.DefaultSkyTeleportBeamDurationSeconds,
        beaconTransform: beaconTarget);
    }
  }

  private static void Client_BeaconBroadcastVfx(
    long sender,
    int kindInt,
    Vector3 beaconPos,
    Vector3 playerPos,
    ZDOID playerZdoId = default,
    Color? colorOverride = null,
    int vehiclePersistentId = 0)
  {
    if (RecallConfig.EnableBeaconTransferVfx != null && !RecallConfig.EnableBeaconTransferVfx.Value) return;
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null) return;

    var kind = (RecallVfxKind)kindInt;
    var beaconSearchRadius = kind == RecallVfxKind.SkyTeleportBeam ? 5.0f : 3.0f;
    var beaconTarget = ResolveLiveAnchorTransform(vehiclePersistentId) ??
                       VehicleRecallBeaconComponent.FindNearestBeaconTransform(beaconPos, beaconSearchRadius);
    var effectiveBeaconPos = beaconTarget != null ? beaconTarget.position : beaconPos;
    if (Vector3.Distance(localPlayer.transform.position, effectiveBeaconPos) > RecallConstants.DefaultVfxBroadcastRadius)
    {
      return;
    }

    var resolvedPlayer = ResolvePlayerByZdoId(playerZdoId);
    var playerTarget = resolvedPlayer != null ? resolvedPlayer.transform : null;
    var duration = kind == RecallVfxKind.SkyTeleportBeam
      ? RecallConstants.DefaultSkyTeleportBeamDurationSeconds
      : 1.1f;

    RecallTransferVfxPool.PlayTransferVfx(
      kind,
      effectiveBeaconPos,
      playerPos,
      playerTarget,
      durationSeconds: duration,
      beaconTransform: beaconTarget,
      colorOverride: colorOverride);
  }

  internal static void Client_BeaconSlotAnimation(
    long sender,
    ZDOID beaconZdoId,
    Vector3 beaconPos,
    ZDOID playerZdoId,
    bool slotHandheldVisual,
    float chargingDuration)
  {
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null) return;

    // Interacting client already started its own authoritative animation with energy transfer.
    if (sender == 0L || (ZNet.instance != null && sender == ZNet.GetUID()))
    {
      return;
    }

    if (Vector3.Distance(localPlayer.transform.position, beaconPos) > RecallConstants.DefaultVfxBroadcastRadius)
    {
      return;
    }

    VehicleRecallBeaconComponent? beacon = null;
    if (!beaconZdoId.IsNone() && ZDOMan.instance != null && ZNetScene.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(beaconZdoId);
      var nv = zdo != null && zdo.IsValid() ? ZNetScene.instance.FindInstance(zdo) : null;
      if (nv != null)
      {
        beacon = nv.GetComponent<VehicleRecallBeaconComponent>();
      }
    }

    if (beacon == null)
    {
      var nearest = VehicleRecallBeaconComponent.FindNearestBeaconTransform(beaconPos, 3.0f);
      if (nearest != null)
      {
        beacon = nearest.GetComponent<VehicleRecallBeaconComponent>();
      }
    }

    if (beacon == null) return;

    var user = ResolvePlayerByZdoId(playerZdoId);
    beacon.StartRemoteHandheldSlotAnimation(user, slotHandheldVisual, chargingDuration);
  }

  internal static VehicleRecallChannelComponent? Client_ChannelVfx(
    long sender,
    bool active,
    bool playBreakEffect,
    ZDOID playerZdoId,
    Vector3 playerPos,
    float durationSeconds,
    bool hasTargetPos,
    Vector3 targetPos,
    int channelSequence = 0,
    RecallTeleportAnimationSet? animationSetOverride = null,
    Color? colorOverride = null,
    float? widthScaleOverride = null,
    int vehiclePersistentId = 0)
  {
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null) return null;

    if (sender == 0L || (ZNet.instance != null && sender == ZNet.GetUID()))
    {
      return null;
    }

    if (!active)
    {
      if (channelSequence > 0 &&
          _remoteChannelSequences.TryGetValue(sender, out var currentStopSeq) &&
          channelSequence < currentStopSeq)
      {
        return null;
      }

      if (_remoteChannelHosts.TryGetValue(sender, out var existing) && existing != null)
      {
        existing.StopRemoteChannel(playBreakEffect);
        return existing;
      }

      return null;
    }

    if (channelSequence > 0)
    {
      if (_remoteChannelSequences.TryGetValue(sender, out var currentStartSeq) &&
          channelSequence < currentStartSeq)
      {
        return null;
      }

      _remoteChannelSequences[sender] = channelSequence;
    }

    var liveTargetTransform = ResolveLiveAnchorTransform(vehiclePersistentId);
    var effectiveHasTarget = liveTargetTransform != null || hasTargetPos;
    var effectiveTargetPos = liveTargetTransform != null ? liveTargetTransform.position : targetPos;

    var nearPlayer = Vector3.Distance(localPlayer.transform.position, playerPos) <= RecallConstants.DefaultVfxBroadcastRadius;
    var nearTarget = effectiveHasTarget &&
                     Vector3.Distance(localPlayer.transform.position, effectiveTargetPos) <= RecallConstants.DefaultVfxBroadcastRadius;
    if (!nearPlayer && !nearTarget)
    {
      return null;
    }

    if (!_remoteChannelHosts.TryGetValue(sender, out var host) || host == null)
    {
      var go = new GameObject($"ValheimVehicles_RemoteRecallChannelHost_{sender}");
      UnityEngine.Object.DontDestroyOnLoad(go);
      host = go.AddComponent<VehicleRecallChannelComponent>();
      _remoteChannelHosts[sender] = host;
    }
    else
    {
      if (host.gameObject != null && !host.gameObject.activeSelf)
      {
        host.gameObject.SetActive(true);
      }

      if (!host.enabled)
      {
        host.enabled = true;
      }
    }

    if (nearPlayer)
    {
      var remotePlayer = ResolvePlayerByZdoId(playerZdoId);
      if (remotePlayer == localPlayer)
      {
        remotePlayer = null;
      }

      host.BeginRemoteChannel(
        remotePlayer,
        playerPos,
        durationSeconds,
        effectiveHasTarget ? effectiveTargetPos : (Vector3?)null,
        animationSetOverride,
        colorOverride,
        widthScaleOverride,
        targetTransform: liveTargetTransform);
    }
    else
    {
      host.BeginRemoteDestinationBeam(
        effectiveTargetPos,
        playerPos,
        durationSeconds,
        animationSetOverride,
        colorOverride,
        widthScaleOverride,
        destinationTransform: liveTargetTransform);
    }

    return host;
  }

  internal static Player? ResolvePlayerByZdoId(ZDOID playerZdoId)
  {
    if (playerZdoId.IsNone()) return null;

    if (ZDOMan.instance != null && ZNetScene.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(playerZdoId);
      if (zdo != null && zdo.IsValid())
      {
        var nv = ZNetScene.instance.FindInstance(zdo);
        if (nv != null)
        {
          var player = nv.GetComponent<Player>();
          if (player != null) return player;
        }
      }
    }

    var allPlayers = Player.GetAllPlayers();
    if (allPlayers != null)
    {
      for (var i = 0; i < allPlayers.Count; i++)
      {
        var candidate = allPlayers[i];
        if (candidate != null && GetPlayerZdoId(candidate) == playerZdoId)
        {
          return candidate;
        }
      }
    }

    return null;
  }
}
