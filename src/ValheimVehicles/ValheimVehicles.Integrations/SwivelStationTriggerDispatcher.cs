using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;

namespace ValheimVehicles.Integrations;

public readonly struct SwivelStationTriggerTarget
{
  public ZDO Zdo { get; }
  public int ParentVehiclePersistentId { get; }
  public Vector3 WorldPosition { get; }

  public SwivelStationTriggerTarget(ZDO zdo, int parentVehiclePersistentId, Vector3 worldPosition)
  {
    Zdo = zdo;
    ParentVehiclePersistentId = parentVehiclePersistentId;
    WorldPosition = worldPosition;
  }
}

public interface ISwivelStationTriggerHost
{
  float GetMaxDockingDistance();
  bool TryGetVehiclePersistentIdForCar(string carId, out int vehiclePersistentId);
  void CollectCandidateSwivels(List<SwivelStationTriggerTarget> results);
  bool TriggerSwivelDockState(ZDO swivelZdo, bool isDocked);
}

/// <summary>
/// Server-authoritative coordinator bridging Rail Network station dock/exit events
/// to swivels configured with <see cref="SwivelActivationTrigger.VehicleStationDock"/>.
/// Supports both on-vehicle swivels (mounted on a rail vehicle) and world-placed
/// station-side swivels within station docking range.
/// </summary>
public sealed class SwivelStationTriggerDispatcher
{
  private readonly RailSwivelDockTrackerCore _tracker = new();
  private readonly List<(string CarId, bool IsDocked)> _carTransitions = new();
  private readonly List<(string StationId, bool IsOccupied)> _stationTransitions = new();
  private readonly List<SwivelStationTriggerTarget> _swivelScratch = new();

  public void Clear()
  {
    _tracker.Clear();
  }

  public void SeedSnapshot(
    IEnumerable<RailCarState>? cars,
    IEnumerable<VehicleStationData>? stations)
  {
    _tracker.SeedSnapshot(cars, stations);
  }

  public int ProcessTransitions(
    IEnumerable<RailCarState>? cars,
    IReadOnlyDictionary<string, VehicleStationData>? stationsById,
    ISwivelStationTriggerHost host)
  {
    if (host == null) return 0;

    var stationValues = stationsById?.Values;
    _tracker.EvaluateTransitions(cars, stationValues, _carTransitions, _stationTransitions);

    if (_carTransitions.Count == 0 && _stationTransitions.Count == 0)
    {
      return 0;
    }

    _swivelScratch.Clear();
    host.CollectCandidateSwivels(_swivelScratch);
    if (_swivelScratch.Count == 0)
    {
      return 0;
    }

    var triggeredCount = 0;

    // 1. On-vehicle swivels react to their parent rail vehicle arriving/exiting a station.
    for (var i = 0; i < _carTransitions.Count; i++)
    {
      var (carId, isDocked) = _carTransitions[i];
      if (!host.TryGetVehiclePersistentIdForCar(carId, out var vehiclePersistentId) || vehiclePersistentId == 0)
      {
        continue;
      }

      for (var s = 0; s < _swivelScratch.Count; s++)
      {
        var target = _swivelScratch[s];
        if (target.ParentVehiclePersistentId != vehiclePersistentId) continue;
        if (host.TriggerSwivelDockState(target.Zdo, isDocked))
        {
          triggeredCount++;
        }
      }
    }

    // 2. Station-side (world-placed) swivels react to station occupancy transitions.
    if (_stationTransitions.Count > 0 && stationsById != null)
    {
      var maxDist = Mathf.Max(1f, host.GetMaxDockingDistance());
      var maxDistSq = maxDist * maxDist;

      for (var i = 0; i < _stationTransitions.Count; i++)
      {
        var (stationId, isOccupied) = _stationTransitions[i];
        if (!stationsById.TryGetValue(stationId, out var station) || station == null)
        {
          continue;
        }

        for (var s = 0; s < _swivelScratch.Count; s++)
        {
          var target = _swivelScratch[s];
          if (target.ParentVehiclePersistentId != 0) continue;
          if ((target.WorldPosition - station.Position).sqrMagnitude > maxDistSq) continue;
          if (host.TriggerSwivelDockState(target.Zdo, isOccupied))
          {
            triggeredCount++;
          }
        }
      }
    }

    return triggeredCount;
  }

  /// <summary>
  /// Reconciles a single swivel against its current vehicle or nearest station dock condition
  /// (for example immediately after saving config with Vehicle Station trigger enabled).
  /// </summary>
  public bool ReconcileSwivel(
    SwivelStationTriggerTarget target,
    IEnumerable<RailCarState>? cars,
    IEnumerable<VehicleStationData>? stations,
    ISwivelStationTriggerHost host)
  {
    if (host == null || target.Zdo == null) return false;

    if (target.ParentVehiclePersistentId != 0)
    {
      if (cars == null) return false;
      foreach (var car in cars)
      {
        if (car == null || string.IsNullOrEmpty(car.CarId)) continue;
        if (!host.TryGetVehiclePersistentIdForCar(car.CarId, out var carPersistentId) ||
            carPersistentId != target.ParentVehiclePersistentId)
        {
          continue;
        }

        var isDocked = SwivelStationTriggerCore.EvaluateRailCarDockCondition(
          car.Status,
          car.CurrentStationId,
          previousIsDocked: car.Status is RailCarStatus.Docked or RailCarStatus.EnteringDock);
        return host.TriggerSwivelDockState(target.Zdo, isDocked);
      }

      return false;
    }

    if (stations == null) return false;

    var maxDist = Mathf.Max(1f, host.GetMaxDockingDistance());
    var bestDistSq = maxDist * maxDist;
    VehicleStationData? nearestStation = null;

    foreach (var station in stations)
    {
      if (station == null || string.IsNullOrEmpty(station.StationId)) continue;
      var distSq = (target.WorldPosition - station.Position).sqrMagnitude;
      if (distSq <= bestDistSq)
      {
        bestDistSq = distSq;
        nearestStation = station;
      }
    }

    if (nearestStation == null) return false;

    var isOccupied = SwivelStationTriggerCore.IsStationOccupied(nearestStation.StationId, cars);
    return host.TriggerSwivelDockState(target.Zdo, isOccupied);
  }
}

/// <summary>
/// Runtime Valheim/ZDO host adapter for <see cref="SwivelStationTriggerDispatcher"/>.
/// </summary>
internal sealed class ValheimSwivelStationTriggerHost : ISwivelStationTriggerHost
{
  private readonly RailNetworkController _controller;
  private readonly HashSet<ZDOID> _seenZdos = new();

  public ValheimSwivelStationTriggerHost(RailNetworkController controller)
  {
    _controller = controller;
  }

  public float GetMaxDockingDistance()
  {
    return RailConfig.MaxDockingDistance?.Value ?? 50f;
  }

  public bool TryGetVehiclePersistentIdForCar(string carId, out int vehiclePersistentId)
  {
    vehiclePersistentId = 0;
    if (string.IsNullOrEmpty(carId) || ZDOMan.instance == null) return false;
    if (!_controller.TryGetCarZdoId(carId, out var zdoId) || zdoId.IsNone()) return false;

    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null || !zdo.IsValid()) return false;

    vehiclePersistentId = ZdoWatchController.Instance != null
      ? ZdoWatchController.Instance.GetOrCreatePersistentID(zdo)
      : zdo.GetInt(ZdoVarController.PersistentUidHash);
    return vehiclePersistentId != 0;
  }

  public void CollectCandidateSwivels(List<SwivelStationTriggerTarget> results)
  {
    _seenZdos.Clear();

    foreach (var kvp in SwivelComponentBridge.ZdoToComponent)
    {
      var zdo = kvp.Key;
      var bridge = kvp.Value;
      if (zdo == null || !zdo.IsValid() || !_seenZdos.Add(zdo.m_uid)) continue;

      var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
      var worldPos = bridge != null ? bridge.transform.position : zdo.GetPosition();
      results.Add(new SwivelStationTriggerTarget(zdo, parentId, worldPos));
    }

    foreach (var bridge in SwivelComponentBridge.ActiveInstances.Values)
    {
      if (bridge == null || !bridge.IsNetViewValid(out var netView)) continue;
      var zdo = netView.GetZDO();
      if (zdo == null || !zdo.IsValid() || !_seenZdos.Add(zdo.m_uid)) continue;

      var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
      results.Add(new SwivelStationTriggerTarget(zdo, parentId, bridge.transform.position));
    }

    // Dedicated servers and unloaded zones do not instantiate SwivelComponentBridge MonoBehaviours.
    // Scan ZDOMan's authoritative live world ZDO table so server-side dock triggers always find every swivel.
    if (ZDOMan.instance != null && ZDOMan.instance.m_objectsByID != null)
    {
      var swivelPrefabHash = PrefabNameHashes.Mechanism_Power_Consumer_Swivel;
      foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
      {
        if (zdo == null || !zdo.IsValid()) continue;
        if (zdo.GetPrefab() != swivelPrefabHash) continue;
        if (!_seenZdos.Add(zdo.m_uid)) continue;

        var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
        results.Add(new SwivelStationTriggerTarget(zdo, parentId, zdo.GetPosition()));
      }
    }
  }

  public bool TriggerSwivelDockState(ZDO swivelZdo, bool isDocked)
  {
    return SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(swivelZdo, isDocked);
  }
}
