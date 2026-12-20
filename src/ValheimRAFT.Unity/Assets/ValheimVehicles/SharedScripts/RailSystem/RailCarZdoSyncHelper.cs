using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Immutable snapshot of RailPlatform ZDO values used to register or update
  /// an unloaded rail vehicle in <see cref="RailNetworkSimulationCore"/>.
  /// </summary>
  public struct RailCarZdoSnapshot
  {
    public string CarId;
    public string VehicleName;
    public string PersistedStationId;
    public Vector3 Position;
    public long ZdoUserId;
    public uint ZdoId;
    public int PieceCount;
    public float HeightOffset;
    public Vector3 StationDockOffset;
    public float YawSmoothingSeconds;
    public RailVerticalAlignMode VerticalAlignMode;
    public bool UseMinHeight;
    public float MinHeight;
    public bool DisableDamageColliders;
  }

  /// <summary>
  /// Pure C# helper for discovering and syncing unloaded RailPlatform ZDOs
  /// into <see cref="RailNetworkSimulationCore"/> without requiring a loaded MonoBehaviour.
  /// </summary>
  public static class RailCarZdoSyncHelper
  {
    public static string ResolveCarId(string? zdoCarId, long zdoUserId, uint zdoId)
    {
      if (!string.IsNullOrWhiteSpace(zdoCarId))
      {
        return zdoCarId!.Trim();
      }

      return $"railcar_{zdoUserId}_{zdoId}";
    }

    public static string FindNearestStationId(RailNetworkGraph? graph, Vector3 position, float maxDistance)
    {
      if (graph == null || maxDistance <= 0f || !RailSplineEvaluator.IsFinite(position))
      {
        return string.Empty;
      }

      var bestDistSq = maxDistance * maxDistance;
      var bestStationId = string.Empty;

      foreach (var station in graph.Stations.Values)
      {
        if (station == null) continue;
        var distSq = (station.Position - position).sqrMagnitude;
        if (distSq <= bestDistSq)
        {
          bestDistSq = distSq;
          bestStationId = station.StationId;
        }
      }

      return bestStationId;
    }

    public static string ResolveStationIdForUnloadedCar(
      RailNetworkGraph? graph,
      string? persistedStationId,
      Vector3 carPosition,
      float maxDockingDistance)
    {
      if (graph == null) return string.Empty;

      if (!string.IsNullOrWhiteSpace(persistedStationId))
      {
        var trimmed = persistedStationId!.Trim();
        if (graph.TryGetStation(trimmed, out _))
        {
          return trimmed;
        }
      }

      return FindNearestStationId(graph, carPosition, maxDockingDistance);
    }

    /// <summary>
    /// Registers a newly discovered unloaded rail vehicle ZDO or updates an existing
    /// <see cref="RailCarState"/>'s ZDO linkage and station docking state.
    /// Returns true if simulation state was modified.
    /// </summary>
    public static bool TrySyncCarFromZdo(
      RailNetworkSimulationCore? simulation,
      in RailCarZdoSnapshot snapshot,
      float defaultSpeed,
      float localWoodCapacity,
      float onboardEitrCapacity,
      float maxDockingDistance,
      Func<string, string>? pickUniqueName = null)
    {
      if (simulation == null) return false;

      // A rail chassis is a valid persistent vehicle before player pieces are attached.
      var carId = ResolveCarId(snapshot.CarId, snapshot.ZdoUserId, snapshot.ZdoId);

      var foundExisting = simulation.TryGetCar(carId, out var existing) && existing != null;
      if (!foundExisting && (snapshot.ZdoUserId != 0L || snapshot.ZdoId != 0u))
      {
        foundExisting = simulation.TryFindCarByZdo(snapshot.ZdoUserId, snapshot.ZdoId, out existing) && existing != null;
      }

      if (foundExisting && existing != null)
      {
        var changed = false;

        if ((existing.ZdoUserId == 0L && existing.ZdoId == 0u) &&
            (snapshot.ZdoUserId != 0L || snapshot.ZdoId != 0u))
        {
          existing.ZdoUserId = snapshot.ZdoUserId;
          existing.ZdoId = snapshot.ZdoId;
          changed = true;
        }

        if (string.IsNullOrEmpty(existing.CurrentStationId) && existing.Status != RailCarStatus.Moving)
        {
          var resolvedStation = ResolveStationIdForUnloadedCar(
            simulation.Graph,
            snapshot.PersistedStationId,
            snapshot.Position,
            maxDockingDistance);

          if (!string.IsNullOrEmpty(resolvedStation))
          {
            existing.CurrentStationId = resolvedStation;
            existing.Status = RailCarStatus.Docked;
            changed = true;
          }
        }

        if (onboardEitrCapacity >= 0f && !float.IsNaN(onboardEitrCapacity) && !float.IsInfinity(onboardEitrCapacity))
        {
          if (!Mathf.Approximately(existing.OnboardEitrCapacity, onboardEitrCapacity))
          {
            existing.OnboardEitrCapacity = onboardEitrCapacity;
            changed = true;
          }

          if (existing.OnboardEitr > existing.OnboardEitrCapacity)
          {
            existing.OnboardEitr = existing.OnboardEitrCapacity;
            changed = true;
          }
        }

        if (localWoodCapacity >= 0f && !float.IsNaN(localWoodCapacity) && !float.IsInfinity(localWoodCapacity))
        {
          if (!Mathf.Approximately(existing.LocalWoodCapacity, localWoodCapacity))
          {
            existing.LocalWoodCapacity = localWoodCapacity;
            changed = true;
          }

          if (existing.LocalWoodFuel > existing.LocalWoodCapacity)
          {
            existing.LocalWoodFuel = existing.LocalWoodCapacity;
            changed = true;
          }
        }

        if (changed)
        {
          simulation.IsDirty = true;
        }

        return changed;
      }

      var resolvedName = !string.IsNullOrWhiteSpace(snapshot.VehicleName)
        ? RailCarNaming.ResolveCarName(snapshot.VehicleName, carId)
        : (pickUniqueName != null
          ? RailCarNaming.ResolveCarName(pickUniqueName(carId), carId)
          : RailCarNaming.ResolveCarName(string.Empty, carId));

      var stationId = ResolveStationIdForUnloadedCar(
        simulation.Graph,
        snapshot.PersistedStationId,
        snapshot.Position,
        maxDockingDistance);

      var carState = new RailCarState
      {
        CarId = carId,
        Name = resolvedName,
        CurrentStationId = stationId,
        Status = RailCarStatus.Docked,
        Speed = defaultSpeed > 0f ? defaultSpeed : 12f,
        LocalWoodCapacity = localWoodCapacity > 0f ? localWoodCapacity : 200f,
        OnboardEitrCapacity = onboardEitrCapacity > 0f ? onboardEitrCapacity : RailCarState.DefaultOnboardEitrCapacity,
        HeightOffset = snapshot.HeightOffset,
        StationDockOffset = snapshot.StationDockOffset,
        YawSmoothingSeconds = snapshot.YawSmoothingSeconds,
        VerticalAlignMode = snapshot.VerticalAlignMode,
        UseMinHeight = snapshot.UseMinHeight,
        MinHeight = snapshot.MinHeight,
        DisableDamageColliders = snapshot.DisableDamageColliders,
        ZdoUserId = snapshot.ZdoUserId,
        ZdoId = snapshot.ZdoId
      };

      return simulation.RegisterOrUpdateCar(carState);
    }

    /// <summary>
    /// When a station ZDO is discovered after a car ZDO was already registered without a station,
    /// links any unconnected non-moving cars within <paramref name="maxDockingDistance"/> to it.
    /// </summary>
    public static bool TryAttachUnconnectedCarsNearStation(
      RailNetworkSimulationCore? simulation,
      string? stationId,
      Func<string, Vector3?>? getCarPosition,
      float maxDockingDistance)
    {
      if (simulation == null || string.IsNullOrEmpty(stationId) || getCarPosition == null || maxDockingDistance <= 0f)
      {
        return false;
      }

      if (!simulation.Graph.TryGetStation(stationId!, out var station) || station == null)
      {
        return false;
      }

      var maxDistSq = maxDockingDistance * maxDockingDistance;
      var anyChanged = false;

      foreach (var car in simulation.Cars.Values)
      {
        if (car == null || !string.IsNullOrEmpty(car.CurrentStationId) || car.Status == RailCarStatus.Moving)
        {
          continue;
        }

        var pos = getCarPosition(car.CarId);
        if (!pos.HasValue || !RailSplineEvaluator.IsFinite(pos.Value)) continue;

        if ((station.Position - pos.Value).sqrMagnitude <= maxDistSq)
        {
          car.CurrentStationId = station.StationId;
          car.Status = RailCarStatus.Docked;
          anyChanged = true;
        }
      }

      if (anyChanged)
      {
        simulation.IsDirty = true;
      }

      return anyChanged;
    }
  }
}
