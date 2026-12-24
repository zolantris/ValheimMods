// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.SharedScripts
{
  public enum SwivelStationActionKind
  {
    None = 0,
    TransitionSingle = 1,
    StartLoop = 2,
    CancelLoopAndReturn = 3
  }

  public readonly struct SwivelStationAction
  {
    public SwivelStationActionKind Kind { get; }
    public MotionState TargetTransitionState { get; }

    public SwivelStationAction(SwivelStationActionKind kind, MotionState targetTransitionState)
    {
      Kind = kind;
      TargetTransitionState = targetTransitionState;
    }

    public static SwivelStationAction NoOp => new(SwivelStationActionKind.None, MotionState.AtStart);
  }

  /// <summary>
  /// Pure C# evaluation core for Vehicle Station arrival/exit swivel activation triggers.
  /// </summary>
  public static class SwivelStationTriggerCore
  {
    public static SwivelActivationTrigger NormalizeTrigger(SwivelActivationTrigger trigger)
    {
      return trigger == SwivelActivationTrigger.VehicleStationDock
        ? SwivelActivationTrigger.VehicleStationDock
        : SwivelActivationTrigger.Manual;
    }

    public static SwivelStationDockedState NormalizeDockedState(SwivelStationDockedState state)
    {
      return state == SwivelStationDockedState.AtStart
        ? SwivelStationDockedState.AtStart
        : SwivelStationDockedState.AtTarget;
    }

    /// <summary>
    /// Evaluates whether a rail vehicle is currently in the docked condition at a Vehicle Station.
    /// </summary>
    public static bool EvaluateRailCarDockCondition(
      RailCarStatus status,
      string? currentStationId,
      bool previousIsDocked)
    {
      var hasStation = !string.IsNullOrEmpty(currentStationId);
      return status switch
      {
        RailCarStatus.Docked => hasStation,
        RailCarStatus.EnteringDock => hasStation,
        RailCarStatus.ExitingDock => false,
        RailCarStatus.Moving => false,
        RailCarStatus.Stopped => hasStation && previousIsDocked,
        RailCarStatus.OutOfFuel => hasStation && previousIsDocked,
        RailCarStatus.WaitingForPower => hasStation && previousIsDocked,
        _ => false
      };
    }

    /// <summary>
    /// Resolves which swivel rest endpoint (<see cref="MotionState.AtStart"/> or <see cref="MotionState.AtTarget"/>)
    /// corresponds to the given <paramref name="isDocked"/> condition.
    /// </summary>
    public static MotionState ResolveDesiredEndState(bool isDocked, SwivelStationDockedState dockedState)
    {
      var normalized = NormalizeDockedState(dockedState);
      if (normalized == SwivelStationDockedState.AtStart)
      {
        return isDocked ? MotionState.AtStart : MotionState.AtTarget;
      }

      return isDocked ? MotionState.AtTarget : MotionState.AtStart;
    }

    /// <summary>
    /// Computes the motion transition (<see cref="MotionState.ToTarget"/> or <see cref="MotionState.ToStart"/>)
    /// required to reach <paramref name="desiredEndState"/>, or returns false if already at/moving toward it.
    /// </summary>
    public static bool TryResolveSingleTransition(
      MotionState currentState,
      MotionState desiredEndState,
      out MotionState nextTransitionState)
    {
      if (desiredEndState == MotionState.AtTarget)
      {
        if (currentState is MotionState.AtStart or MotionState.ToStart)
        {
          nextTransitionState = MotionState.ToTarget;
          return true;
        }
      }
      else
      {
        if (currentState is MotionState.AtTarget or MotionState.ToTarget)
        {
          nextTransitionState = MotionState.ToStart;
          return true;
        }
      }

      nextTransitionState = currentState;
      return false;
    }

    /// <summary>
    /// Determines the server action for a swivel given its config, current state, active loop state,
    /// and the vehicle/station <paramref name="isDocked"/> condition.
    /// </summary>
    public static bool TryResolveStationAction(
      SwivelCustomConfig? config,
      MotionState currentState,
      bool isLoopRunning,
      bool isDocked,
      out SwivelStationAction action)
    {
      action = SwivelStationAction.NoOp;
      if (config == null) return false;
      if (NormalizeTrigger(config.ActivationTrigger) != SwivelActivationTrigger.VehicleStationDock) return false;
      if (!SwivelPoseCore.SupportsMotion(config.Mode)) return false;

      var desiredEnd = ResolveDesiredEndState(isDocked, config.StationDockedState);
      var loopMode = SwivelLoopCore.NormalizeLoopMode(config.LoopMode);

      if (loopMode == SwivelLoopMode.None)
      {
        if (!TryResolveSingleTransition(currentState, desiredEnd, out var nextTransition))
        {
          return false;
        }

        action = new SwivelStationAction(SwivelStationActionKind.TransitionSingle, nextTransition);
        return true;
      }

      // Looping swivel controlled by station dock condition:
      // Active side (desiredEnd == AtTarget) runs the configured loop;
      // Rest side (desiredEnd == AtStart) cancels any active loop and settles at Start.
      if (desiredEnd == MotionState.AtTarget)
      {
        if (isLoopRunning) return false;
        var firstLeg = currentState is MotionState.AtTarget or MotionState.ToTarget
          ? MotionState.ToStart
          : MotionState.ToTarget;
        action = new SwivelStationAction(SwivelStationActionKind.StartLoop, firstLeg);
        return true;
      }

      var needsReturnToStart = TryResolveSingleTransition(currentState, MotionState.AtStart, out _);
      if (!isLoopRunning && !needsReturnToStart)
      {
        return false;
      }

      action = new SwivelStationAction(SwivelStationActionKind.CancelLoopAndReturn, MotionState.ToStart);
      return true;
    }

    /// <summary>
    /// Returns true if at least one rail vehicle is currently <see cref="RailCarStatus.Docked"/>
    /// at <paramref name="stationId"/>.
    /// </summary>
    public static bool IsStationOccupied(string? stationId, IEnumerable<RailCarState>? cars)
    {
      if (string.IsNullOrEmpty(stationId) || cars == null) return false;

      foreach (var car in cars)
      {
        if (car == null) continue;
        if ((car.Status == RailCarStatus.Docked || car.Status == RailCarStatus.EnteringDock) &&
            string.Equals(car.CurrentStationId, stationId, StringComparison.Ordinal))
        {
          return true;
        }
      }

      return false;
    }
  }

  /// <summary>
  /// Stateful server-side tracker that detects rail car dock/undock and station
  /// occupancy transitions without firing spurious events on initial world load.
  /// </summary>
  public sealed class RailSwivelDockTrackerCore
  {
    private readonly Dictionary<string, bool> _carDockedStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _stationOccupiedStates = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenCars = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenStations = new(StringComparer.Ordinal);
    private readonly List<string> _pruneBuffer = new();

    public void Clear()
    {
      _carDockedStates.Clear();
      _stationOccupiedStates.Clear();
    }

    public void SeedSnapshot(
      IEnumerable<RailCarState>? cars,
      IEnumerable<VehicleStationData>? stations)
    {
      Clear();
      if (cars != null)
      {
        foreach (var car in cars)
        {
          if (car == null || string.IsNullOrEmpty(car.CarId)) continue;
          _carDockedStates[car.CarId] = SwivelStationTriggerCore.EvaluateRailCarDockCondition(
            car.Status,
            car.CurrentStationId,
            previousIsDocked: car.Status is RailCarStatus.Docked or RailCarStatus.EnteringDock);
        }
      }

      if (stations != null)
      {
        foreach (var station in stations)
        {
          if (station == null || string.IsNullOrEmpty(station.StationId)) continue;
          _stationOccupiedStates[station.StationId] = SwivelStationTriggerCore.IsStationOccupied(
            station.StationId,
            cars);
        }
      }
    }

    public void EvaluateTransitions(
      IEnumerable<RailCarState>? cars,
      IEnumerable<VehicleStationData>? stations,
      List<(string CarId, bool IsDocked)> carTransitions,
      List<(string StationId, bool IsOccupied)> stationTransitions)
    {
      carTransitions.Clear();
      stationTransitions.Clear();
      _seenCars.Clear();
      _seenStations.Clear();

      if (cars != null)
      {
        foreach (var car in cars)
        {
          if (car == null || string.IsNullOrEmpty(car.CarId)) continue;
          _seenCars.Add(car.CarId);

          var hadPrevious = _carDockedStates.TryGetValue(car.CarId, out var prevDocked);
          var isDocked = SwivelStationTriggerCore.EvaluateRailCarDockCondition(
            car.Status,
            car.CurrentStationId,
            prevDocked);

          _carDockedStates[car.CarId] = isDocked;
          if (hadPrevious && prevDocked != isDocked)
          {
            carTransitions.Add((car.CarId, isDocked));
          }
        }
      }

      _pruneBuffer.Clear();
      foreach (var kvp in _carDockedStates)
      {
        if (!_seenCars.Contains(kvp.Key))
        {
          _pruneBuffer.Add(kvp.Key);
        }
      }
      for (var i = 0; i < _pruneBuffer.Count; i++)
      {
        _carDockedStates.Remove(_pruneBuffer[i]);
      }

      if (stations != null)
      {
        foreach (var station in stations)
        {
          if (station == null || string.IsNullOrEmpty(station.StationId)) continue;
          _seenStations.Add(station.StationId);

          var hadPrevious = _stationOccupiedStates.TryGetValue(station.StationId, out var prevOccupied);
          var isOccupied = SwivelStationTriggerCore.IsStationOccupied(station.StationId, cars);
          _stationOccupiedStates[station.StationId] = isOccupied;

          if (hadPrevious && prevOccupied != isOccupied)
          {
            stationTransitions.Add((station.StationId, isOccupied));
          }
        }
      }

      _pruneBuffer.Clear();
      foreach (var kvp in _stationOccupiedStates)
      {
        if (!_seenStations.Contains(kvp.Key))
        {
          _pruneBuffer.Add(kvp.Key);
        }
      }
      for (var i = 0; i < _pruneBuffer.Count; i++)
      {
        _stationOccupiedStates.Remove(_pruneBuffer[i]);
      }
    }
  }
}
