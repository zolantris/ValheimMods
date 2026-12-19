#nullable enable
using System;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Read-only adapter bridging RailScheduleEvaluator to LogisticsManager.Instance.
/// Never mutates logistics state; safely returns empty summaries when logistics is disabled.
/// </summary>
public sealed class LogisticsRailQueryAdapter : IRailLogisticsQueryProvider
{
  private readonly RailNetworkSimulationCore _simulation;
  private const float DefaultStationSearchRadius = 30f;
  private const double ActiveTransferWindowSeconds = 6.0;

  public LogisticsRailQueryAdapter(RailNetworkSimulationCore simulation)
  {
    _simulation = simulation;
  }

  public bool IsLogisticsAvailable =>
    LogisticsManager.Instance != null &&
    (LogisticsConfig.EnableLogisticsSystem?.Value ?? true);

  public RailLogisticsItemSummary QueryStationSupply(string stationId, string channelId, string? itemPrefabName)
  {
    return QueryStationCrates(stationId, channelId, itemPrefabName, LogisticsCrateRole.Supply);
  }

  public RailLogisticsItemSummary QueryStationDemand(string stationId, string channelId, string? itemPrefabName)
  {
    return QueryStationCrates(stationId, channelId, itemPrefabName, LogisticsCrateRole.Demand);
  }

  public RailLogisticsItemSummary QueryCarCargo(string carId, string channelId, string? itemPrefabName)
  {
    var summary = default(RailLogisticsItemSummary);
    if (!IsLogisticsAvailable || LogisticsManager.Instance == null) return summary;
    if (!_simulation.TryGetCar(carId, out var car) || car == null) return summary;

    var normalizedChannel = NormalizeChannel(channelId);
    var filterItem = (itemPrefabName ?? string.Empty).Trim();
    var targetVehicleId = ResolveCarVehiclePersistentId(car);
    if (targetVehicleId == 0) return summary;

    var now = Time.realtimeSinceStartup;
    var occupiedSlots = 0;

    foreach (var kv in LogisticsManager.Instance.LatestSnapshots)
    {
      var snap = kv.Value;
      if (snap == null || !snap.Settings.Enabled) continue;
      if (snap.ParentVehicleId != targetVehicleId) continue;
      if (!string.Equals(NormalizeChannel(snap.Settings.ChannelId), normalizedChannel, StringComparison.Ordinal)) continue;

      summary.TotalCapacity += snap.TotalSlots;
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

  private RailLogisticsItemSummary QueryStationCrates(
    string stationId,
    string channelId,
    string? itemPrefabName,
    LogisticsCrateRole role)
  {
    var summary = default(RailLogisticsItemSummary);
    if (!IsLogisticsAvailable || LogisticsManager.Instance == null) return summary;
    if (!_simulation.Graph.TryGetStation(stationId, out var station) || station == null) return summary;

    var normalizedChannel = NormalizeChannel(channelId);
    var filterItem = (itemPrefabName ?? string.Empty).Trim();
    var stationPos = station.Position;
    var maxRadius = Mathf.Max(DefaultStationSearchRadius, LogisticsConfig.DefaultTransferRadius?.Value ?? 12f);
    var maxRadiusSq = maxRadius * maxRadius;

    foreach (var kv in LogisticsManager.Instance.LatestSnapshots)
    {
      var snap = kv.Value;
      if (snap == null || !snap.Settings.Enabled) continue;
      if (snap.IsOnVehicle) continue;
      if (snap.Settings.Role != role) continue;
      if (!string.Equals(NormalizeChannel(snap.Settings.ChannelId), normalizedChannel, StringComparison.Ordinal)) continue;

      var delta = snap.Position - stationPos;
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
    ref RailLogisticsItemSummary summary)
  {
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
    ref RailLogisticsItemSummary summary)
  {
    if (snap.Settings.ItemRules == null) return;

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

  private static int ResolveCarVehiclePersistentId(RailCarState car)
  {
    if (car.ZdoId == 0 || ZDOMan.instance == null) return 0;
    var zdo = ZDOMan.instance.GetZDO(new ZDOID(car.ZdoUserId, car.ZdoId));
    if (zdo == null) return 0;
    return ZdoWatcher.ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo) ?? 0;
  }

  private static string NormalizeChannel(string? channelId)
  {
    return string.IsNullOrWhiteSpace(channelId) ? "default" : channelId.Trim();
  }
}
