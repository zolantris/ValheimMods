// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Integrations.Logistics
{
  /// <summary>
  /// Production <see cref="ILogisticsBridge"/> implementation backed by <see cref="LogisticsManager"/>.
  /// Allows RailSystem and VehicleTools to query nearby logistics networks and request transfers
  /// without taking a hard DLL reference to the Logistics package.
  /// </summary>
  public sealed class LogisticsBridgeService : ILogisticsBridge
  {
    private const double ActiveTransferWindowSeconds = 6.0;

    public static LogisticsBridgeService Instance { get; } = new LogisticsBridgeService();

    private readonly Func<bool>? _isActiveOverride;
    private readonly Func<IReadOnlyDictionary<string, LogisticsContainerSnapshot>?>? _snapshotsOverride;
    private readonly Func<double>? _nowSecondsOverride;

    public LogisticsBridgeService() { }

    internal LogisticsBridgeService(
      Func<bool>? isActiveOverride,
      Func<IReadOnlyDictionary<string, LogisticsContainerSnapshot>?>? snapshotsOverride,
      Func<double>? nowSecondsOverride = null)
    {
      _isActiveOverride = isActiveOverride;
      _snapshotsOverride = snapshotsOverride;
      _nowSecondsOverride = nowSecondsOverride;
    }

    public bool IsLogisticsActive
    {
      get
      {
        if (_isActiveOverride != null)
        {
          return _isActiveOverride();
        }

        return LogisticsManager.Instance != null &&
               (LogisticsConfig.EnableLogisticsSystem == null || LogisticsConfig.EnableLogisticsSystem.Value);
      }
    }

    public float DefaultTransferRadiusMeters => LogisticsConfig.DefaultTransferRadius?.Value ?? 12f;

    public float EitrTransferBeamWidthScale => LogisticsConfig.EitrTransferBeamWidthScale?.Value ?? 1.0f;

    public bool IsLogisticsCrate(GameObject? go)
    {
      if (go == null) return false;
      if (LogisticsPrefabNames.IsLogisticsPrefab(go.name)) return true;
      return go.GetComponent<LogisticsCrateComponent>() != null ||
             go.GetComponentInParent<LogisticsCrateComponent>(true) != null;
    }

    public bool HasNearbyLogisticsNetwork(Vector3 worldPosition, float rangeMeters)
    {
      if (!IsLogisticsActive || !IsFinite(worldPosition) || !IsValidPositiveRange(rangeMeters))
      {
        return false;
      }

      var snapshots = GetSnapshots();
      if (snapshots == null || snapshots.Count == 0)
      {
        return false;
      }

      var rangeSqr = rangeMeters * rangeMeters;
      foreach (var kv in snapshots)
      {
        var snap = kv.Value;
        if (snap == null) continue;
        if ((snap.Position - worldPosition).sqrMagnitude <= rangeSqr)
        {
          return true;
        }
      }

      return false;
    }

    public int CountAvailableItems(Vector3 worldPosition, float rangeMeters, string itemPrefabName)
    {
      if (!IsLogisticsActive ||
          !IsFinite(worldPosition) ||
          !IsValidPositiveRange(rangeMeters) ||
          string.IsNullOrWhiteSpace(itemPrefabName))
      {
        return 0;
      }

      var snapshots = GetSnapshots();
      if (snapshots == null || snapshots.Count == 0)
      {
        return 0;
      }

      var rangeSqr = rangeMeters * rangeMeters;
      var total = 0;
      foreach (var kv in snapshots)
      {
        var snap = kv.Value;
        if (snap == null || snap.Slots == null) continue;
        var role = snap.Settings != null ? snap.Settings.Role : LogisticsCrateRole.Supply;
        if (role != LogisticsCrateRole.Supply && role != LogisticsCrateRole.Buffer) continue;
        if ((snap.Position - worldPosition).sqrMagnitude > rangeSqr) continue;

        for (var i = 0; i < snap.Slots.Count; i++)
        {
          var slot = snap.Slots[i];
          if (string.Equals(slot.ItemPrefabName, itemPrefabName, StringComparison.OrdinalIgnoreCase))
          {
            total += slot.Stack;
          }
        }
      }

      return total;
    }

    public bool TryRequestItemTransfer(
      Vector3 sourcePosition,
      Vector3 destinationPosition,
      string itemPrefabName,
      int count)
    {
      if (!IsLogisticsActive ||
          !IsFinite(sourcePosition) ||
          !IsFinite(destinationPosition) ||
          string.IsNullOrWhiteSpace(itemPrefabName) ||
          count <= 0)
      {
        return false;
      }

      var available = CountAvailableItems(sourcePosition, 16f, itemPrefabName);
      if (available < count)
      {
        return false;
      }

      return HasNearbyLogisticsNetwork(destinationPosition, 16f);
    }

    public LogisticsRailQuerySummary QueryStationSupply(
      Vector3 stationPosition,
      string channelId,
      string? itemPrefabName,
      float minSearchRadiusMeters)
    {
      return QueryStationCrates(
        stationPosition,
        channelId,
        itemPrefabName,
        minSearchRadiusMeters,
        LogisticsCrateRole.Supply);
    }

    public LogisticsRailQuerySummary QueryStationDemand(
      Vector3 stationPosition,
      string channelId,
      string? itemPrefabName,
      float minSearchRadiusMeters)
    {
      return QueryStationCrates(
        stationPosition,
        channelId,
        itemPrefabName,
        minSearchRadiusMeters,
        LogisticsCrateRole.Demand);
    }

    public LogisticsRailQuerySummary QueryVehicleCargo(
      int persistentVehicleId,
      string channelId,
      string? itemPrefabName)
    {
      var summary = default(LogisticsRailQuerySummary);
      if (!IsLogisticsActive || persistentVehicleId == 0) return summary;

      var snapshots = GetSnapshots();
      if (snapshots == null || snapshots.Count == 0) return summary;

      var normalizedChannel = NormalizeChannel(channelId);
      var filterItem = (itemPrefabName ?? string.Empty).Trim();
      var now = _nowSecondsOverride != null ? _nowSecondsOverride() : Time.realtimeSinceStartup;
      var occupiedSlots = 0;

      foreach (var kv in snapshots)
      {
        var snap = kv.Value;
        if (snap == null || snap.Settings == null || !snap.Settings.Enabled) continue;
        if (snap.ParentVehicleId != persistentVehicleId) continue;
        if (!string.Equals(NormalizeChannel(snap.Settings.ChannelId), normalizedChannel, StringComparison.Ordinal)) continue;

        summary.TotalCapacity += snap.TotalSlots;
        if (snap.Slots == null) continue;
        occupiedSlots += snap.Slots.Count;

        if (now - snap.LastTransferTimeSeconds <= ActiveTransferWindowSeconds)
        {
          summary.HasActiveTransfer = true;
        }

        for (var i = 0; i < snap.Slots.Count; i++)
        {
          var slot = snap.Slots[i];
          if (string.IsNullOrEmpty(filterItem) ||
              string.Equals(slot.ItemPrefabName, filterItem, StringComparison.Ordinal))
          {
            summary.AvailableCount += Math.Max(0, slot.Stack);
          }
        }
      }

      if (summary.TotalCapacity > 0)
      {
        summary.FillRatio = Mathf.Clamp01((float)occupiedSlots / summary.TotalCapacity);
      }

      return summary;
    }

    private LogisticsRailQuerySummary QueryStationCrates(
      Vector3 stationPosition,
      string channelId,
      string? itemPrefabName,
      float minSearchRadiusMeters,
      LogisticsCrateRole role)
    {
      var summary = default(LogisticsRailQuerySummary);
      if (!IsLogisticsActive || !IsFinite(stationPosition)) return summary;

      var snapshots = GetSnapshots();
      if (snapshots == null || snapshots.Count == 0) return summary;

      var normalizedChannel = NormalizeChannel(channelId);
      var filterItem = (itemPrefabName ?? string.Empty).Trim();
      var maxRadius = Mathf.Max(Math.Max(0f, minSearchRadiusMeters), DefaultTransferRadiusMeters);
      var maxRadiusSq = maxRadius * maxRadius;

      foreach (var kv in snapshots)
      {
        var snap = kv.Value;
        if (snap == null || snap.Settings == null || !snap.Settings.Enabled) continue;
        if (snap.IsOnVehicle) continue;
        if (snap.Settings.Role != role) continue;
        if (!string.Equals(NormalizeChannel(snap.Settings.ChannelId), normalizedChannel, StringComparison.Ordinal)) continue;

        var delta = snap.Position - stationPosition;
        if (delta.sqrMagnitude > maxRadiusSq) continue;

        if (role == LogisticsCrateRole.Supply)
        {
          AccumulateSupply(snap, filterItem, ref summary);
        }
        else if (role == LogisticsCrateRole.Demand)
        {
          AccumulateDemand(snap, filterItem, ref summary);
        }
      }

      return summary;
    }

    private static void AccumulateSupply(
      LogisticsContainerSnapshot snap,
      string filterItem,
      ref LogisticsRailQuerySummary summary)
    {
      if (snap.Slots == null) return;

      if (snap.Settings.ItemRules != null && snap.Settings.ItemRules.Count > 0)
      {
        for (var r = 0; r < snap.Settings.ItemRules.Count; r++)
        {
          var rule = snap.Settings.ItemRules[r];
          if (rule == null || string.IsNullOrEmpty(rule.ItemPrefabName)) continue;
          if (!string.IsNullOrEmpty(filterItem) &&
              !string.Equals(rule.ItemPrefabName, filterItem, StringComparison.Ordinal))
          {
            continue;
          }

          var count = CountMatchingSlots(snap, rule);
          var exportable = Math.Max(0, count - Math.Max(0, rule.MinReserve));
          if (rule.TargetQuantity > 0 && exportable > rule.TargetQuantity)
          {
            exportable = rule.TargetQuantity;
          }

          summary.AvailableCount += exportable;
        }

        return;
      }

      for (var i = 0; i < snap.Slots.Count; i++)
      {
        var slot = snap.Slots[i];
        if (string.IsNullOrEmpty(filterItem) ||
            string.Equals(slot.ItemPrefabName, filterItem, StringComparison.Ordinal))
        {
          summary.AvailableCount += Math.Max(0, slot.Stack);
        }
      }
    }

    private static void AccumulateDemand(
      LogisticsContainerSnapshot snap,
      string filterItem,
      ref LogisticsRailQuerySummary summary)
    {
      if (snap.Settings.ItemRules == null || snap.Slots == null) return;

      for (var r = 0; r < snap.Settings.ItemRules.Count; r++)
      {
        var rule = snap.Settings.ItemRules[r];
        if (rule == null || string.IsNullOrEmpty(rule.ItemPrefabName)) continue;
        if (!string.IsNullOrEmpty(filterItem) &&
            !string.Equals(rule.ItemPrefabName, filterItem, StringComparison.Ordinal))
        {
          continue;
        }

        var current = CountMatchingSlots(snap, rule);
        var deficit = Math.Max(0, rule.TargetQuantity - current);
        summary.UnmetDemandCount += deficit;
      }
    }

    private static int CountMatchingSlots(LogisticsContainerSnapshot snap, LogisticsItemRule rule)
    {
      var total = 0;
      for (var i = 0; i < snap.Slots.Count; i++)
      {
        if (rule.MatchesSlot(snap.Slots[i]))
        {
          total += Math.Max(0, snap.Slots[i].Stack);
        }
      }

      return total;
    }

    private static string NormalizeChannel(string? channelId)
    {
      return string.IsNullOrWhiteSpace(channelId) ? "default" : channelId!.Trim();
    }

    private IReadOnlyDictionary<string, LogisticsContainerSnapshot>? GetSnapshots()
    {
      if (_snapshotsOverride != null)
      {
        return _snapshotsOverride();
      }

      return LogisticsManager.Instance?.LatestSnapshots;
    }

    private static bool IsValidPositiveRange(float rangeMeters)
    {
      return !float.IsNaN(rangeMeters) && !float.IsInfinity(rangeMeters) && rangeMeters > 0f;
    }

    private static bool IsFinite(Vector3 v)
    {
      return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
             !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
             !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
  }
}
