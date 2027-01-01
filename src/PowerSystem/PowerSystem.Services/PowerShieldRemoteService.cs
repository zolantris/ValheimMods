using System;
using System.Collections.Generic;
using PowerSystem.Compute;
using PowerSystem.Config;
using PowerSystem.RPC;
using UnityEngine;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Services;

/// <summary>
/// Result of activating the handheld Shield Remote.
/// </summary>
public struct ShieldRemoteToggleResult
{
  public int AffectedCount;
  public bool NewEnabledState;
  public string Channel;
  public string Message;
}

/// <summary>
/// Pure &amp; runtime service for the handheld <c>ValheimVehicles_Power_Shield_Remote</c> item.
/// Allows players who exited a physical shield to remotely disable/re-enable shields on
/// their bound power channel so they can re-enter safely.
/// </summary>
public static class PowerShieldRemoteService
{
  public const string RemoteChannelCustomDataKey = "ValheimVehicles_ShieldRemoteChannel";
  public const float DefaultMaxRange = 120f;

  public static bool IsShieldRemoteItem(ItemDrop.ItemData? item)
  {
    if (item == null) return false;
    if (item.m_dropPrefab != null &&
        string.Equals(item.m_dropPrefab.name, PowerPrefabNames.Item_Power_Shield_Remote, StringComparison.Ordinal))
    {
      return true;
    }

    return item.m_shared != null &&
           string.Equals(item.m_shared.m_name, PowerLocalization.Key_ShieldRemoteName, StringComparison.Ordinal);
  }

  public static string GetBoundChannel(ItemDrop.ItemData? item)
  {
    if (item == null || item.m_customData == null) return string.Empty;
    return item.m_customData.TryGetValue(RemoteChannelCustomDataKey, out var raw)
      ? PowerSystemComputeData.NormalizeChannel(raw)
      : string.Empty;
  }

  public static bool SetBoundChannel(ItemDrop.ItemData? item, string? channel)
  {
    if (item == null) return false;
    item.m_customData ??= new Dictionary<string, string>();
    var normalized = PowerSystemComputeData.NormalizeChannel(channel);
    item.m_customData[RemoteChannelCustomDataKey] = normalized;
    return true;
  }

  public static float GetEffectiveMaxRange()
  {
    var cfg = PowerSystemConfig.Shield_RemoteMaxRange != null
      ? PowerSystemConfig.Shield_RemoteMaxRange.Value
      : DefaultMaxRange;
    return float.IsNaN(cfg) || float.IsInfinity(cfg) || cfg <= 0f ? DefaultMaxRange : cfg;
  }

  /// <summary>
  /// Computes whether activating the remote should turn shields OFF or ON:
  /// if any eligible shield on the bound channel within range is currently enabled, turn them OFF (so player can re-enter);
  /// otherwise turn them ON.
  /// </summary>
  public static bool ComputeTargetToggleState(
    IReadOnlyList<PowerShieldEmitterData>? emitters,
    Vector3 origin,
    float maxRange,
    string? channel,
    out int eligibleCount)
  {
    eligibleCount = 0;
    if (emitters == null || emitters.Count == 0) return false;

    var normalized = PowerSystemComputeData.NormalizeChannel(channel);
    var rangeSqr = maxRange > 0f ? maxRange * maxRange : float.PositiveInfinity;
    var anyEnabled = false;

    for (var i = 0; i < emitters.Count; i++)
    {
      var emitter = emitters[i];
      if (emitter == null || emitter.IsOverloaded) continue;
      if (!PowerSystemComputeData.AreChannelsCompatible(emitter.Channel, normalized)) continue;

      var pos = emitter.zdo != null && emitter.zdo.IsValid() ? emitter.zdo.GetPosition() : emitter.Position;
      if ((pos - origin).sqrMagnitude > rangeSqr) continue;

      eligibleCount++;
      if (emitter.IsUserEnabled)
      {
        anyEnabled = true;
      }
    }

    return !anyEnabled;
  }

  public static ShieldRemoteToggleResult ActivateToggle(ItemDrop.ItemData? remoteItem, Vector3 origin)
  {
    var channel = GetBoundChannel(remoteItem);
    var maxRange = GetEffectiveMaxRange();
    var emitters = PowerSystemRegistry.GetAllShieldEmitters();
    var targetEnabled = ComputeTargetToggleState(emitters, origin, maxRange, channel, out var eligibleCount);

    if (eligibleCount == 0)
    {
      return new ShieldRemoteToggleResult
      {
        AffectedCount = 0,
        NewEnabledState = false,
        Channel = channel,
        Message = PowerLocalization.Localize(
          PowerLocalization.Key_ShieldRemoteNoShields,
          "No active Power Shields found in range.")
      };
    }

    var affected = PowerShieldRPC.Request_RemoteToggleChannel(origin, maxRange, channel, targetEnabled);
    var stateWord = targetEnabled
      ? PowerLocalization.Localize(PowerLocalization.Key_ShieldStateActive, "Active")
      : PowerLocalization.Localize(PowerLocalization.Key_ShieldStateDisabled, "Disabled");
    var displayChannel = string.IsNullOrEmpty(channel)
      ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ChannelPlaceholder, "default")
      : channel;
    var format = PowerLocalization.Localize(
      PowerLocalization.Key_ShieldRemoteToggledFormat,
      "Shield Remote [{0}]: {1} shield(s) set to {2}");

    return new ShieldRemoteToggleResult
    {
      AffectedCount = affected,
      NewEnabledState = targetEnabled,
      Channel = channel,
      Message = string.Format(format, displayChannel, affected, stateWord)
    };
  }

  public static string FormatBoundChannelMessage(string? channel)
  {
    var normalized = PowerSystemComputeData.NormalizeChannel(channel);
    var displayChannel = string.IsNullOrEmpty(normalized)
      ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ChannelPlaceholder, "default")
      : normalized;
    var format = PowerLocalization.Localize(
      PowerLocalization.Key_ShieldRemoteBoundChannelFormat,
      "Shield Remote bound to channel: {0}");
    return string.Format(format, displayChannel);
  }
}
