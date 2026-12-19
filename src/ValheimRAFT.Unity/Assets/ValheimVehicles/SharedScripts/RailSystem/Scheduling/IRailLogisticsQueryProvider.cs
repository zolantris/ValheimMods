#nullable enable
using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Snapshot summary of logistics supply, demand, or onboard cargo for a station or rail platform.
  /// </summary>
  public struct RailLogisticsItemSummary
  {
    public int AvailableCount;
    public int UnmetDemandCount;
    public int TotalCapacity;
    public float FillRatio;
    public bool HasActiveTransfer;
  }

  /// <summary>
  /// Pure C# read-only seam for querying Logistics Storage Crates without coupling
  /// SharedScripts.RailSystem to Unity/Valheim runtime components.
  /// </summary>
  public interface IRailLogisticsQueryProvider
  {
    bool IsLogisticsAvailable { get; }

    /// <summary>
    /// Queries exportable Supply crates associated with a station on the given channel.
    /// When itemPrefabName is null or empty, aggregates across all configured items on the channel.
    /// </summary>
    RailLogisticsItemSummary QueryStationSupply(string stationId, string channelId, string? itemPrefabName);

    /// <summary>
    /// Queries unmet Demand from Demand crates attached to or near a station on the given channel.
    /// When itemPrefabName is null or empty, aggregates across all configured items on the channel.
    /// </summary>
    RailLogisticsItemSummary QueryStationDemand(string stationId, string channelId, string? itemPrefabName);

    /// <summary>
    /// Queries Buffer / cargo crates mounted on a specific Rail Platform (carId) on the given channel.
    /// </summary>
    RailLogisticsItemSummary QueryCarCargo(string carId, string channelId, string? itemPrefabName);
  }

  /// <summary>
  /// Default stub implementation used when the Logistics system is disabled or in offline unit tests.
  /// Supports optional in-memory overrides so all supply/demand/cargo scheduling paths can be tested cleanly.
  /// </summary>
  public sealed class StubRailLogisticsQueryProvider : IRailLogisticsQueryProvider
  {
    private readonly Dictionary<string, RailLogisticsItemSummary> _stationSupply = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RailLogisticsItemSummary> _stationDemand = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RailLogisticsItemSummary> _carCargo = new(StringComparer.Ordinal);

    public bool IsLogisticsAvailable { get; set; }

    public StubRailLogisticsQueryProvider(bool isLogisticsAvailable = false)
    {
      IsLogisticsAvailable = isLogisticsAvailable;
    }

    public void Clear()
    {
      _stationSupply.Clear();
      _stationDemand.Clear();
      _carCargo.Clear();
    }

    public void SetStationSupply(string stationId, string channelId, string? itemPrefabName, RailLogisticsItemSummary summary)
    {
      _stationSupply[BuildKey(stationId, channelId, itemPrefabName)] = summary;
    }

    public void SetStationDemand(string stationId, string channelId, string? itemPrefabName, RailLogisticsItemSummary summary)
    {
      _stationDemand[BuildKey(stationId, channelId, itemPrefabName)] = summary;
    }

    public void SetCarCargo(string carId, string channelId, string? itemPrefabName, RailLogisticsItemSummary summary)
    {
      _carCargo[BuildKey(carId, channelId, itemPrefabName)] = summary;
    }

    public RailLogisticsItemSummary QueryStationSupply(string stationId, string channelId, string? itemPrefabName)
    {
      if (!IsLogisticsAvailable) return default;
      return _stationSupply.TryGetValue(BuildKey(stationId, channelId, itemPrefabName), out var s) ? s : default;
    }

    public RailLogisticsItemSummary QueryStationDemand(string stationId, string channelId, string? itemPrefabName)
    {
      if (!IsLogisticsAvailable) return default;
      return _stationDemand.TryGetValue(BuildKey(stationId, channelId, itemPrefabName), out var s) ? s : default;
    }

    public RailLogisticsItemSummary QueryCarCargo(string carId, string channelId, string? itemPrefabName)
    {
      if (!IsLogisticsAvailable) return default;
      return _carCargo.TryGetValue(BuildKey(carId, channelId, itemPrefabName), out var s) ? s : default;
    }

    private static string BuildKey(string entityId, string channelId, string? itemPrefabName)
    {
      var e = (entityId ?? string.Empty).Trim();
      var c = string.IsNullOrWhiteSpace(channelId) ? "default" : channelId.Trim();
      var i = (itemPrefabName ?? string.Empty).Trim();
      return $"{e}|{c}|{i}";
    }
  }
}
