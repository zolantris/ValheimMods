using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  [Serializable]
  public class RailNetworkSnapshot
  {
    public List<RailStationData> Stations = new();
    public List<RailLineData> Lines = new();
    public List<RailCarState> Cars = new();
  }

  /// <summary>
  /// Pure C# server-authoritative orchestration core for the Rail Network.
  /// Manages dispatching, multi-hop leg transitions, dwell pauses, fuel/Eitr
  /// consumption, station Eitr charging, and snapshot import/export.
  /// </summary>
  public class RailNetworkSimulationCore
  {
    private readonly Dictionary<string, RailCarState> _cars = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _lastConsumedDistance = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _dwellUntilTicks = new(StringComparer.Ordinal);
    private readonly List<RailCarPassingSnapshot> _passingBuffer = new();

    public RailNetworkGraph Graph { get; } = new();
    public IReadOnlyDictionary<string, RailCarState> Cars => _cars;
    public bool IsDirty { get; set; }

    public void Clear()
    {
      Graph.Clear();
      _cars.Clear();
      _lastConsumedDistance.Clear();
      _dwellUntilTicks.Clear();
      _passingBuffer.Clear();
      IsDirty = true;
    }

    public bool RegisterOrUpdateCar(RailCarState car)
    {
      if (car == null || string.IsNullOrWhiteSpace(car.CarId)) return false;
      _cars[car.CarId] = car;
      IsDirty = true;
      return true;
    }

    public bool RemoveCar(string carId)
    {
      if (string.IsNullOrEmpty(carId) || !_cars.Remove(carId)) return false;
      _lastConsumedDistance.Remove(carId);
      _dwellUntilTicks.Remove(carId);
      IsDirty = true;
      return true;
    }

    public bool TryGetCar(string carId, out RailCarState? car)
    {
      if (string.IsNullOrEmpty(carId))
      {
        car = null;
        return false;
      }

      return _cars.TryGetValue(carId, out car);
    }

    public bool DispatchCarToStation(
      string carId,
      string targetStationId,
      long currentTicks,
      bool isAutoDispatch,
      float speed,
      float dwellSeconds,
      in RailFuelConfig fuelConfig,
      out RailItinerary itinerary,
      out string error)
    {
      itinerary = RailItinerary.Invalid("Dispatch failed.");

      if (!TryGetCar(carId, out var car) || car == null)
      {
        error = $"Rail car '{carId}' not found.";
        return false;
      }

      var originStationId = car.CurrentStationId;
      if (string.IsNullOrEmpty(originStationId))
      {
        error = "Rail car must be at a known station to start a new itinerary.";
        return false;
      }

      itinerary = Graph.FindShortestTimeItinerary(originStationId, targetStationId, speed, dwellSeconds);
      if (!itinerary.IsValid)
      {
        error = itinerary.FailureReason;
        return false;
      }

      if (itinerary.Legs.Count == 0)
      {
        error = "Rail car is already at the destination station.";
        return false;
      }

      if (!RailPowerAndFuelModel.CanStartTrip(car, itinerary.TotalDistance, isAutoDispatch, in fuelConfig, out error))
      {
        return false;
      }

      car.ItineraryStationIds.Clear();
      car.ItineraryStationIds.Add(originStationId);
      for (var i = 0; i < itinerary.Legs.Count; i++)
      {
        car.ItineraryStationIds.Add(itinerary.Legs[i].ToStationId);
      }

      car.CurrentLegIndex = 0;
      _dwellUntilTicks.Remove(carId);

      var firstLeg = itinerary.Legs[0];
      RailMotionTimeline.StartLeg(car, firstLeg.LineId, firstLeg.Direction, firstLeg.ArcLength, speed, currentTicks, isAutoDispatch);
      _lastConsumedDistance[carId] = 0f;
      IsDirty = true;
      error = string.Empty;
      return true;
    }

    public bool StopCar(string carId, long currentTicks)
    {
      if (!TryGetCar(carId, out var car) || car == null) return false;
      if (car.Status != RailCarStatus.Moving) return false;

      RailMotionTimeline.PauseAtCurrentTime(car, currentTicks, RailCarStatus.Stopped);
      IsDirty = true;
      return true;
    }

    public bool ResumeCar(string carId, long currentTicks, in RailFuelConfig fuelConfig, out string error)
    {
      if (!TryGetCar(carId, out var car) || car == null)
      {
        error = $"Rail car '{carId}' not found.";
        return false;
      }

      if (car.Status != RailCarStatus.Stopped && car.Status != RailCarStatus.OutOfFuel)
      {
        error = "Rail car is not stopped.";
        return false;
      }

      var remainingDist = Mathf.Max(0f, car.LineLength - car.StopProgressDistance);
      if (!RailPowerAndFuelModel.CanStartTrip(car, remainingDist, car.IsAutoDispatch, in fuelConfig, out error))
      {
        return false;
      }

      RailMotionTimeline.ResumeAtCurrentTime(car, currentTicks);
      IsDirty = true;
      error = string.Empty;
      return true;
    }

    /// <summary>
    /// Continues a docked rail car to the next connected station (or resumes if stopped mid-line).
    /// </summary>
    public bool ContinueToNextStation(
      string carId,
      long currentTicks,
      float speed,
      float dwellSeconds,
      in RailFuelConfig fuelConfig,
      out string error)
    {
      if (!TryGetCar(carId, out var car) || car == null)
      {
        error = $"Rail car '{carId}' not found.";
        return false;
      }

      if (car.Status == RailCarStatus.Stopped || car.Status == RailCarStatus.OutOfFuel)
      {
        return ResumeCar(carId, currentTicks, in fuelConfig, out error);
      }

      if (car.Status == RailCarStatus.Moving)
      {
        error = "Rail car is already moving.";
        return false;
      }

      var connectedLines = Graph.GetLinesForStation(car.CurrentStationId);
      if (connectedLines.Count == 0)
      {
        error = "Current station has no connected rail lines.";
        return false;
      }

      var nextStationId = connectedLines[0].GetOtherStationId(car.CurrentStationId);
      return DispatchCarToStation(carId, nextStationId, currentTicks, isAutoDispatch: false, speed, dwellSeconds, in fuelConfig, out _, out error);
    }

    /// <summary>
    /// Advances all server-authoritative rail cars: fuel burn, multi-hop leg transitions,
    /// station dwell pauses, and docked Eitr capacitor charging.
    /// Returns true if any state changed that should be synced to clients.
    /// </summary>
    public bool ServerStep(
      long currentTicks,
      float deltaSeconds,
      float defaultSpeed,
      float dwellSeconds,
      in RailFuelConfig fuelConfig,
      Func<string, float>? getAvailableStationEnergy = null,
      Action<string, float>? consumeStationEnergy = null)
    {
      var stateChanged = false;

      foreach (var car in _cars.Values)
      {
        if (car.Status == RailCarStatus.Moving)
        {
          var progress = RailMotionTimeline.ComputeProgressDistance(car, currentTicks, out var hasArrived);
          var prevConsumed = _lastConsumedDistance.TryGetValue(car.CarId, out var prev) ? prev : 0f;
          var deltaDist = Mathf.Max(0f, progress - prevConsumed);

          if (deltaDist > 0f)
          {
            var hasFuel = RailPowerAndFuelModel.ConsumeForDistance(car, deltaDist, car.IsAutoDispatch, in fuelConfig);
            _lastConsumedDistance[car.CarId] = progress;
            if (!hasFuel)
            {
              RailMotionTimeline.PauseAtCurrentTime(car, currentTicks, RailCarStatus.OutOfFuel);
              stateChanged = true;
              continue;
            }
          }

          if (hasArrived)
          {
            stateChanged |= HandleLegArrival(car, currentTicks, dwellSeconds);
          }
        }
        else if (car.Status == RailCarStatus.Docked)
        {
          // Check if waiting in dwell between multi-hop legs
          if (_dwellUntilTicks.TryGetValue(car.CarId, out var resumeTicks))
          {
            if (currentTicks >= resumeTicks)
            {
              _dwellUntilTicks.Remove(car.CarId);
              stateChanged |= TryStartNextItineraryLeg(car, currentTicks, defaultSpeed, in fuelConfig);
            }
          }

          // Top up onboard Eitr capacitor if docked at a station with a powered Eitr network
          if (deltaSeconds > 0f &&
              getAvailableStationEnergy != null &&
              Graph.TryGetStation(car.CurrentStationId, out var station) &&
              station != null &&
              !string.IsNullOrEmpty(station.PowerNetworkId))
          {
            var available = getAvailableStationEnergy(station.PowerNetworkId);
            if (available > 0f)
            {
              var drawn = RailPowerAndFuelModel.ChargeFromStation(car, available, deltaSeconds, in fuelConfig);
              if (drawn > 0f)
              {
                consumeStationEnergy?.Invoke(station.PowerNetworkId, drawn);
              }
            }
          }
        }
      }

      if (stateChanged)
      {
        IsDirty = true;
      }

      return stateChanged;
    }

    public IReadOnlyList<RailCarPassingSnapshot> BuildActivePassingSnapshots(long currentTicks)
    {
      _passingBuffer.Clear();
      foreach (var car in _cars.Values)
      {
        if (car.Status != RailCarStatus.Moving && car.Status != RailCarStatus.Stopped) continue;
        if (string.IsNullOrEmpty(car.ActiveLineId)) continue;

        var progress = RailMotionTimeline.ComputeProgressDistance(car, currentTicks, out _);
        _passingBuffer.Add(new RailCarPassingSnapshot
        {
          CarId = car.CarId,
          LineId = car.ActiveLineId,
          Direction = car.Direction,
          ProgressDistance = progress,
          LineLength = car.LineLength,
          CarBoundsHeight = car.CarBoundsHeight,
          IsActiveOnLine = true
        });
      }

      return _passingBuffer;
    }

    public RailNetworkSnapshot ExportSnapshot()
    {
      var snapshot = new RailNetworkSnapshot();
      foreach (var station in Graph.Stations.Values)
      {
        snapshot.Stations.Add(station);
      }

      foreach (var line in Graph.Lines.Values)
      {
        snapshot.Lines.Add(line);
      }

      foreach (var car in _cars.Values)
      {
        snapshot.Cars.Add(car);
      }

      return snapshot;
    }

    public void ImportSnapshot(RailNetworkSnapshot? snapshot)
    {
      if (snapshot == null) return;

      Graph.Clear();
      _cars.Clear();
      _lastConsumedDistance.Clear();
      _dwellUntilTicks.Clear();

      if (snapshot.Stations != null)
      {
        for (var i = 0; i < snapshot.Stations.Count; i++)
        {
          Graph.AddOrUpdateStation(snapshot.Stations[i], out _);
        }
      }

      if (snapshot.Lines != null)
      {
        for (var i = 0; i < snapshot.Lines.Count; i++)
        {
          var line = snapshot.Lines[i];
          Graph.AddOrUpdateLine(line.LineId, line.StationAId, line.StationBId, line.GuidePoles, out _, out _, line.ColorHex);
        }
      }

      if (snapshot.Cars != null)
      {
        for (var i = 0; i < snapshot.Cars.Count; i++)
        {
          var car = snapshot.Cars[i];
          if (car != null && !string.IsNullOrWhiteSpace(car.CarId))
          {
            _cars[car.CarId] = car;
            _lastConsumedDistance[car.CarId] = car.StopProgressDistance;
          }
        }
      }

      IsDirty = false;
    }

    private bool HandleLegArrival(RailCarState car, long currentTicks, float dwellSeconds)
    {
      var arrivedStationId = string.Empty;
      if (car.ItineraryStationIds.Count > car.CurrentLegIndex + 1)
      {
        arrivedStationId = car.ItineraryStationIds[car.CurrentLegIndex + 1];
      }
      else if (Graph.TryGetLine(car.ActiveLineId, out var line) && line != null)
      {
        arrivedStationId = car.Direction == RailTravelDirection.Forward ? line.StationBId : line.StationAId;
      }

      car.CurrentStationId = arrivedStationId;
      car.ActiveLineId = string.Empty;
      car.StopProgressDistance = 0f;
      car.Status = RailCarStatus.Docked;
      car.CurrentLegIndex++;
      _lastConsumedDistance[car.CarId] = 0f;

      // More legs in itinerary? Schedule dwell before next leg.
      if (car.ItineraryStationIds.Count > car.CurrentLegIndex + 1)
      {
        var dwellTicks = TimeSpan.FromSeconds(Mathf.Max(0f, dwellSeconds)).Ticks;
        _dwellUntilTicks[car.CarId] = currentTicks + dwellTicks;
      }
      else
      {
        car.ItineraryStationIds.Clear();
        car.CurrentLegIndex = 0;
      }

      return true;
    }

    private bool TryStartNextItineraryLeg(RailCarState car, long currentTicks, float defaultSpeed, in RailFuelConfig fuelConfig)
    {
      if (car.ItineraryStationIds.Count <= car.CurrentLegIndex + 1) return false;

      var fromId = car.ItineraryStationIds[car.CurrentLegIndex];
      var toId = car.ItineraryStationIds[car.CurrentLegIndex + 1];

      if (!Graph.TryGetLineBetween(fromId, toId, out var line) || line == null)
      {
        car.ItineraryStationIds.Clear();
        car.CurrentLegIndex = 0;
        return true;
      }

      if (!RailPowerAndFuelModel.CanStartTrip(car, line.CachedArcLength, car.IsAutoDispatch, in fuelConfig, out _))
      {
        car.Status = RailCarStatus.WaitingForPower;
        return true;
      }

      var speed = car.Speed > 0.1f ? car.Speed : defaultSpeed;
      var direction = line.GetDirection(fromId, toId);
      RailMotionTimeline.StartLeg(car, line.LineId, direction, line.CachedArcLength, speed, currentTicks, car.IsAutoDispatch);
      _lastConsumedDistance[car.CarId] = 0f;
      return true;
    }
  }
}
