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
  /// Serializable active-trip snapshot persisted in a RailPlatform ZDO so vehicles
  /// traveling between stations resume from their exact mid-route progress after a
  /// server/host save and restart, and remain stopped in place if their route was removed.
  /// </summary>
  [Serializable]
  public class RailCarTripPersistenceData
  {
    public RailCarStatus Status;
    public string ActiveLineId = string.Empty;
    public RailTravelDirection Direction = RailTravelDirection.Forward;
    public float Speed = 12f;
    public float LineLength;
    public float ProgressDistance;
    public float ProgressFraction;
    public float ConsumedDistance;
    public bool IsAutoDispatch;
    public List<string> ItineraryStationIds = new();
    public int CurrentLegIndex;
    public string CurrentStationId = string.Empty;

    // Relative-time lerp state so EnteringDock and ExitingDock resume seamlessly after save/restart.
    public float PhaseElapsedSeconds;
    public float PhaseDurationSeconds;
    public float ExitingTargetProgressDistance;
    public Vector3 PhaseStartPosition;
    public float PhaseStartYawDegrees;
    public float PhaseStartPitchDegrees;
    public bool HasDepartureYaw;
    public float DepartureYawDegrees;
    public float TravelYawOffsetDegrees;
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

        if (string.IsNullOrEmpty(existing.CurrentStationId) &&
            existing.Status != RailCarStatus.Moving &&
            existing.Status != RailCarStatus.EnteringDock &&
            existing.Status != RailCarStatus.ExitingDock)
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
        if (car == null || !string.IsNullOrEmpty(car.CurrentStationId) ||
            car.Status == RailCarStatus.Moving ||
            car.Status == RailCarStatus.EnteringDock ||
            car.Status == RailCarStatus.ExitingDock)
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

    /// <summary>
    /// Builds a serializable snapshot of a rail car's active route and live progress at
    /// <paramref name="currentTicks"/>. Returns <c>null</c> when the car is simply docked
    /// with no active line, pending itinerary, or dwell timer.
    /// </summary>
    public static RailCarTripPersistenceData? BuildTripPersistenceData(RailCarState? car, long currentTicks)
    {
      if (car == null) return null;

      var hasActiveLine = !string.IsNullOrEmpty(car.ActiveLineId);
      var hasItinerary = car.ItineraryStationIds != null && car.ItineraryStationIds.Count > 1;

      if (car.Status == RailCarStatus.Docked && !hasActiveLine && !hasItinerary)
      {
        return null;
      }

      var lineLength = float.IsNaN(car.LineLength) || float.IsInfinity(car.LineLength)
        ? 0f
        : Mathf.Max(0f, car.LineLength);
      var progressDist = hasActiveLine
        ? RailMotionTimeline.ComputeProgressDistance(car, currentTicks, out _)
        : 0f;
      if (float.IsNaN(progressDist) || float.IsInfinity(progressDist)) progressDist = 0f;
      var progressFrac = lineLength > 0.0001f ? Mathf.Clamp01(progressDist / lineLength) : 0f;
      var consumed = float.IsNaN(car.ConsumedDistance) || float.IsInfinity(car.ConsumedDistance)
        ? 0f
        : Mathf.Clamp(car.ConsumedDistance, 0f, progressDist);

      var itinerary = new List<string>();
      if (car.ItineraryStationIds != null)
      {
        for (var i = 0; i < car.ItineraryStationIds.Count; i++)
        {
          var stId = car.ItineraryStationIds[i];
          if (!string.IsNullOrEmpty(stId)) itinerary.Add(stId);
        }
      }

      var phaseElapsed = 0f;
      var phaseDuration = 0f;
      var exitingTargetProg = 0f;
      var phaseStartPos = Vector3.zero;
      var phaseStartYaw = 0f;
      var phaseStartPitch = 0f;

      if (car.Status == RailCarStatus.EnteringDock)
      {
        phaseDuration = float.IsNaN(car.DockingDurationSeconds) || float.IsInfinity(car.DockingDurationSeconds)
          ? 0f
          : Mathf.Max(0f, car.DockingDurationSeconds);
        var elapsedTicks = Math.Max(0L, currentTicks - car.DockingStartTicks);
        phaseElapsed = Mathf.Clamp((float)(elapsedTicks / (double)TimeSpan.TicksPerSecond), 0f, phaseDuration);
        phaseStartPos = RailSplineEvaluator.IsFinite(car.DockingStartPosition) ? car.DockingStartPosition : Vector3.zero;
        phaseStartYaw = float.IsNaN(car.DockingStartYawDegrees) || float.IsInfinity(car.DockingStartYawDegrees) ? 0f : car.DockingStartYawDegrees;
        phaseStartPitch = float.IsNaN(car.DockingStartPitchDegrees) || float.IsInfinity(car.DockingStartPitchDegrees) ? 0f : car.DockingStartPitchDegrees;
      }
      else if (car.Status == RailCarStatus.ExitingDock)
      {
        phaseDuration = float.IsNaN(car.ExitingDurationSeconds) || float.IsInfinity(car.ExitingDurationSeconds)
          ? 0f
          : Mathf.Max(0f, car.ExitingDurationSeconds);
        var elapsedTicks = Math.Max(0L, currentTicks - car.ExitingStartTicks);
        phaseElapsed = Mathf.Clamp((float)(elapsedTicks / (double)TimeSpan.TicksPerSecond), 0f, phaseDuration);
        exitingTargetProg = float.IsNaN(car.ExitingTargetProgressDistance) || float.IsInfinity(car.ExitingTargetProgressDistance)
          ? 0f
          : Mathf.Clamp(car.ExitingTargetProgressDistance, 0f, lineLength);
        phaseStartPos = RailSplineEvaluator.IsFinite(car.ExitingStartPosition) ? car.ExitingStartPosition : Vector3.zero;
        phaseStartYaw = float.IsNaN(car.ExitingStartYawDegrees) || float.IsInfinity(car.ExitingStartYawDegrees) ? 0f : car.ExitingStartYawDegrees;
        phaseStartPitch = float.IsNaN(car.ExitingStartPitchDegrees) || float.IsInfinity(car.ExitingStartPitchDegrees) ? 0f : car.ExitingStartPitchDegrees;
      }

      return new RailCarTripPersistenceData
      {
        Status = car.Status,
        ActiveLineId = car.ActiveLineId ?? string.Empty,
        Direction = car.Direction,
        Speed = car.Speed > 0.1f && !float.IsNaN(car.Speed) && !float.IsInfinity(car.Speed) ? car.Speed : 12f,
        LineLength = lineLength,
        ProgressDistance = progressDist,
        ProgressFraction = progressFrac,
        ConsumedDistance = consumed,
        IsAutoDispatch = car.IsAutoDispatch,
        ItineraryStationIds = itinerary,
        CurrentLegIndex = Math.Max(0, car.CurrentLegIndex),
        CurrentStationId = car.CurrentStationId ?? string.Empty,
        PhaseElapsedSeconds = phaseElapsed,
        PhaseDurationSeconds = phaseDuration,
        ExitingTargetProgressDistance = exitingTargetProg,
        PhaseStartPosition = phaseStartPos,
        PhaseStartYawDegrees = phaseStartYaw,
        PhaseStartPitchDegrees = phaseStartPitch,
        HasDepartureYaw = car.HasDepartureYaw,
        DepartureYawDegrees = float.IsNaN(car.DepartureYawDegrees) || float.IsInfinity(car.DepartureYawDegrees) ? 0f : car.DepartureYawDegrees,
        TravelYawOffsetDegrees = float.IsNaN(car.TravelYawOffsetDegrees) || float.IsInfinity(car.TravelYawOffsetDegrees) ? 0f : car.TravelYawOffsetDegrees
      };
    }

    /// <summary>
    /// Restores a previously persisted active-trip snapshot onto <paramref name="car"/>
    /// and re-anchors <see cref="RailCarState.DepartureTicks"/> to <paramref name="currentTicks"/>
    /// so the vehicle seamlessly resumes from its saved progress regardless of server restarts
    /// or world clock resets. If the active rail line no longer exists, the vehicle is left
    /// <see cref="RailCarStatus.Stopped"/> in place (orphaned) rather than snapping back to its
    /// departure station.
    /// </summary>
    public static bool TryRestoreTripState(
      RailNetworkSimulationCore? simulation,
      RailCarState? car,
      RailCarTripPersistenceData? trip,
      long currentTicks)
    {
      if (simulation == null || car == null || trip == null) return false;

      var hasActiveLine = !string.IsNullOrEmpty(trip.ActiveLineId);
      if (hasActiveLine)
      {
        if (!simulation.Graph.TryGetLine(trip.ActiveLineId, out var line) || line == null)
        {
          // Route was removed before reload: keep the vehicle stopped/orphaned at its saved ZDO position
          // instead of rushing back to its previous departure station.
          car.Status = RailCarStatus.Stopped;
          car.ActiveLineId = string.Empty;
          car.CurrentStationId = string.Empty;
          car.StopProgressDistance = 0f;
          car.ConsumedDistance = 0f;
          car.LineLength = 0f;
          car.ItineraryStationIds.Clear();
          car.CurrentLegIndex = 0;
          car.IsAutoDispatch = false;
          simulation.IsDirty = true;
          return true;
        }

        var lineLength = line.CachedArcLength > 0.0001f
          ? line.CachedArcLength
          : (float.IsNaN(trip.LineLength) || float.IsInfinity(trip.LineLength) ? 0f : Mathf.Max(0f, trip.LineLength));

        var rawProgress = float.IsNaN(trip.ProgressDistance) || float.IsInfinity(trip.ProgressDistance)
          ? 0f
          : Mathf.Max(0f, trip.ProgressDistance);
        if (rawProgress <= 0f && !float.IsNaN(trip.ProgressFraction) && !float.IsInfinity(trip.ProgressFraction) &&
            trip.ProgressFraction > 0f && lineLength > 0.0001f)
        {
          rawProgress = Mathf.Clamp01(trip.ProgressFraction) * lineLength;
        }

        var clampedProgress = Mathf.Clamp(rawProgress, 0f, lineLength);
        var clampedConsumed = float.IsNaN(trip.ConsumedDistance) || float.IsInfinity(trip.ConsumedDistance)
          ? clampedProgress
          : Mathf.Clamp(trip.ConsumedDistance, 0f, clampedProgress);

        car.ActiveLineId = trip.ActiveLineId;
        car.Direction = trip.Direction;
        car.LineLength = lineLength;
        if (trip.Speed > 0.1f && !float.IsNaN(trip.Speed) && !float.IsInfinity(trip.Speed))
        {
          car.Speed = trip.Speed;
        }

        car.StopProgressDistance = clampedProgress;
        car.ConsumedDistance = clampedConsumed;
        car.DepartureTicks = currentTicks;
        car.IsAutoDispatch = trip.IsAutoDispatch;
        car.HasDepartureYaw = trip.HasDepartureYaw;
        car.DepartureYawDegrees = float.IsNaN(trip.DepartureYawDegrees) || float.IsInfinity(trip.DepartureYawDegrees)
          ? 0f
          : trip.DepartureYawDegrees;
        car.TravelYawOffsetDegrees = float.IsNaN(trip.TravelYawOffsetDegrees) || float.IsInfinity(trip.TravelYawOffsetDegrees)
          ? 0f
          : trip.TravelYawOffsetDegrees;

        var safeExitDuration = float.IsNaN(trip.PhaseDurationSeconds) || float.IsInfinity(trip.PhaseDurationSeconds)
          ? 0f
          : Mathf.Max(0f, trip.PhaseDurationSeconds);
        var safeExitElapsed = float.IsNaN(trip.PhaseElapsedSeconds) || float.IsInfinity(trip.PhaseElapsedSeconds)
          ? 0f
          : Mathf.Clamp(trip.PhaseElapsedSeconds, 0f, safeExitDuration);
        var safeExitTargetProg = float.IsNaN(trip.ExitingTargetProgressDistance) || float.IsInfinity(trip.ExitingTargetProgressDistance)
          ? 0f
          : Mathf.Clamp(trip.ExitingTargetProgressDistance, 0f, lineLength);

        if (trip.Status == RailCarStatus.ExitingDock && safeExitDuration > 0.0001f && safeExitElapsed < safeExitDuration)
        {
          car.Status = RailCarStatus.ExitingDock;
          car.ExitingDurationSeconds = safeExitDuration;
          car.ExitingStartTicks = currentTicks - TimeSpan.FromSeconds(safeExitElapsed).Ticks;
          car.ExitingTargetProgressDistance = safeExitTargetProg;
          car.ExitingStartPosition = RailSplineEvaluator.IsFinite(trip.PhaseStartPosition) ? trip.PhaseStartPosition : Vector3.zero;
          car.ExitingStartYawDegrees = float.IsNaN(trip.PhaseStartYawDegrees) || float.IsInfinity(trip.PhaseStartYawDegrees) ? 0f : trip.PhaseStartYawDegrees;
          car.ExitingStartPitchDegrees = float.IsNaN(trip.PhaseStartPitchDegrees) || float.IsInfinity(trip.PhaseStartPitchDegrees) ? 0f : trip.PhaseStartPitchDegrees;
        }
        else
        {
          car.ExitingStartTicks = 0L;
          car.ExitingDurationSeconds = 0f;
          car.ExitingTargetProgressDistance = 0f;
          car.Status = trip.Status == RailCarStatus.Docked ||
                       trip.Status == RailCarStatus.ExitingDock ||
                       trip.Status == RailCarStatus.EnteringDock
            ? RailCarStatus.Moving
            : trip.Status;
        }

        car.ItineraryStationIds.Clear();
        if (trip.ItineraryStationIds != null)
        {
          for (var i = 0; i < trip.ItineraryStationIds.Count; i++)
          {
            var stId = trip.ItineraryStationIds[i];
            if (!string.IsNullOrEmpty(stId) && simulation.Graph.TryGetStation(stId, out _))
            {
              car.ItineraryStationIds.Add(stId);
            }
          }
        }

        car.CurrentLegIndex = car.ItineraryStationIds.Count > 0
          ? Mathf.Clamp(trip.CurrentLegIndex, 0, car.ItineraryStationIds.Count - 1)
          : 0;

        if (!string.IsNullOrEmpty(trip.CurrentStationId) &&
            simulation.Graph.TryGetStation(trip.CurrentStationId, out _))
        {
          car.CurrentStationId = trip.CurrentStationId;
        }

        simulation.IsDirty = true;
        return true;
      }

      if (trip.Status == RailCarStatus.Stopped || trip.Status == RailCarStatus.OutOfFuel ||
          trip.Status == RailCarStatus.WaitingForPower)
      {
        car.Status = trip.Status;
        car.ActiveLineId = string.Empty;
        if (string.IsNullOrEmpty(trip.CurrentStationId) ||
            !simulation.Graph.TryGetStation(trip.CurrentStationId, out _))
        {
          car.CurrentStationId = string.Empty;
        }
        else
        {
          car.CurrentStationId = trip.CurrentStationId;
        }

        simulation.IsDirty = true;
        return true;
      }

      if ((trip.Status == RailCarStatus.Docked || trip.Status == RailCarStatus.EnteringDock) &&
          !string.IsNullOrEmpty(trip.CurrentStationId) &&
          simulation.Graph.TryGetStation(trip.CurrentStationId, out _))
      {
        var hasRemainingItinerary = trip.ItineraryStationIds != null && trip.ItineraryStationIds.Count > 1;
        if (trip.Status == RailCarStatus.Docked && !hasRemainingItinerary)
        {
          return false;
        }

        var safeDockDuration = float.IsNaN(trip.PhaseDurationSeconds) || float.IsInfinity(trip.PhaseDurationSeconds)
          ? 0f
          : Mathf.Max(0f, trip.PhaseDurationSeconds);
        var safeDockElapsed = float.IsNaN(trip.PhaseElapsedSeconds) || float.IsInfinity(trip.PhaseElapsedSeconds)
          ? 0f
          : Mathf.Clamp(trip.PhaseElapsedSeconds, 0f, safeDockDuration);

        car.ExitingStartTicks = 0L;
        car.ExitingDurationSeconds = 0f;
        car.ExitingTargetProgressDistance = 0f;
        if (trip.Status == RailCarStatus.EnteringDock && safeDockDuration > 0.0001f && safeDockElapsed < safeDockDuration)
        {
          car.Status = RailCarStatus.EnteringDock;
          car.DockingDurationSeconds = safeDockDuration;
          car.DockingStartTicks = currentTicks - TimeSpan.FromSeconds(safeDockElapsed).Ticks;
          car.DockingStartPosition = RailSplineEvaluator.IsFinite(trip.PhaseStartPosition) ? trip.PhaseStartPosition : Vector3.zero;
          car.DockingStartYawDegrees = float.IsNaN(trip.PhaseStartYawDegrees) || float.IsInfinity(trip.PhaseStartYawDegrees) ? 0f : trip.PhaseStartYawDegrees;
          car.DockingStartPitchDegrees = float.IsNaN(trip.PhaseStartPitchDegrees) || float.IsInfinity(trip.PhaseStartPitchDegrees) ? 0f : trip.PhaseStartPitchDegrees;
        }
        else
        {
          car.Status = RailCarStatus.Docked;
          car.DockingStartTicks = 0L;
          car.DockingDurationSeconds = 0f;
        }
        car.CurrentStationId = trip.CurrentStationId;
        car.ItineraryStationIds.Clear();
        if (hasRemainingItinerary)
        {
          for (var i = 0; i < trip.ItineraryStationIds!.Count; i++)
          {
            var stId = trip.ItineraryStationIds[i];
            if (!string.IsNullOrEmpty(stId) && simulation.Graph.TryGetStation(stId, out _))
            {
              car.ItineraryStationIds.Add(stId);
            }
          }
        }

        car.CurrentLegIndex = car.ItineraryStationIds.Count > 0
          ? Mathf.Clamp(trip.CurrentLegIndex, 0, car.ItineraryStationIds.Count - 1)
          : 0;
        car.IsAutoDispatch = trip.IsAutoDispatch;
        simulation.IsDirty = true;
        return true;
      }

      return false;
    }
  }
}
