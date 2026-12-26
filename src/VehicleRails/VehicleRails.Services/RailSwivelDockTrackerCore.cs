// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Rail-specific dock occupancy evaluation and transition tracking for Vehicle Station swivel triggers.
  /// </summary>
  public static class RailSwivelDockEvaluator
  {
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
          _carDockedStates[car.CarId] = RailSwivelDockEvaluator.EvaluateRailCarDockCondition(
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
          _stationOccupiedStates[station.StationId] = RailSwivelDockEvaluator.IsStationOccupied(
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
          var isDocked = RailSwivelDockEvaluator.EvaluateRailCarDockCondition(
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
          var isOccupied = RailSwivelDockEvaluator.IsStationOccupied(station.StationId, cars);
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
