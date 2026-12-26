#nullable enable
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Read-only adapter bridging RailScheduleEvaluator to <see cref="LogisticsBridgeRegistry"/>.
/// Never mutates logistics state and carries zero compile-time dependency on VehicleLogistics.
/// </summary>
public sealed class LogisticsRailQueryAdapter : IRailLogisticsQueryProvider
{
  private readonly RailNetworkSimulationCore _simulation;
  private const float DefaultStationSearchRadius = 30f;

  public LogisticsRailQueryAdapter(RailNetworkSimulationCore simulation)
  {
    _simulation = simulation;
  }

  public bool IsLogisticsAvailable => LogisticsBridgeRegistry.IsLogisticsActive;

  public RailLogisticsItemSummary QueryStationSupply(string stationId, string channelId, string? itemPrefabName)
  {
    if (!IsLogisticsAvailable) return default;
    if (!_simulation.Graph.TryGetStation(stationId, out var station) || station == null) return default;
    return ToRailSummary(LogisticsBridgeRegistry.Current.QueryStationSupply(
      station.Position,
      channelId,
      itemPrefabName,
      DefaultStationSearchRadius));
  }

  public RailLogisticsItemSummary QueryStationDemand(string stationId, string channelId, string? itemPrefabName)
  {
    if (!IsLogisticsAvailable) return default;
    if (!_simulation.Graph.TryGetStation(stationId, out var station) || station == null) return default;
    return ToRailSummary(LogisticsBridgeRegistry.Current.QueryStationDemand(
      station.Position,
      channelId,
      itemPrefabName,
      DefaultStationSearchRadius));
  }

  public RailLogisticsItemSummary QueryCarCargo(string carId, string channelId, string? itemPrefabName)
  {
    if (!IsLogisticsAvailable) return default;
    if (!_simulation.TryGetCar(carId, out var car) || car == null) return default;

    var targetVehicleId = ResolveCarVehiclePersistentId(car);
    if (targetVehicleId == 0) return default;

    return ToRailSummary(LogisticsBridgeRegistry.Current.QueryVehicleCargo(
      targetVehicleId,
      channelId,
      itemPrefabName));
  }

  private static RailLogisticsItemSummary ToRailSummary(LogisticsRailQuerySummary summary)
  {
    return new RailLogisticsItemSummary
    {
      AvailableCount = summary.AvailableCount,
      UnmetDemandCount = summary.UnmetDemandCount,
      TotalCapacity = summary.TotalCapacity,
      FillRatio = summary.FillRatio,
      HasActiveTransfer = summary.HasActiveTransfer
    };
  }

  private static int ResolveCarVehiclePersistentId(RailCarState car)
  {
    if (car.ZdoId == 0 || ZDOMan.instance == null) return 0;
    var zdo = ZDOMan.instance.GetZDO(new ZDOID(car.ZdoUserId, car.ZdoId));
    if (zdo == null) return 0;
    return ZdoWatcher.ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo) ?? 0;
  }
}
