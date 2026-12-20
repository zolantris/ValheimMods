using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# deterministic timeline calculator converting server/client synchronized ticks
  /// into exact arc distance along the active rail line.
  /// </summary>
  public static class RailMotionTimeline
  {
    public static float ComputeProgressDistance(RailCarState car, long currentTicks, out bool hasArrived)
    {
      hasArrived = false;
      if (car == null) return 0f;

      var lineLength = Mathf.Max(0f, car.LineLength);

      if (car.Status != RailCarStatus.Moving)
      {
        var stopped = Mathf.Clamp(car.StopProgressDistance, 0f, lineLength);
        hasArrived = car.Status == RailCarStatus.Docked;
        return stopped;
      }

      if (car.Speed <= 0f || lineLength <= 0.0001f)
      {
        hasArrived = lineLength <= 0.0001f;
        return Mathf.Clamp(car.StopProgressDistance, 0f, lineLength);
      }

      var elapsedTicks = Math.Max(0L, currentTicks - car.DepartureTicks);
      var elapsedSeconds = (float)(elapsedTicks / (double)TimeSpan.TicksPerSecond);
      var rawDistance = car.StopProgressDistance + elapsedSeconds * car.Speed;

      if (rawDistance >= lineLength)
      {
        hasArrived = true;
        return lineLength;
      }

      return Mathf.Max(0f, rawDistance);
    }

    public static void PauseAtCurrentTime(RailCarState car, long currentTicks, RailCarStatus newStatus = RailCarStatus.Stopped)
    {
      if (car == null) return;
      var currentDist = ComputeProgressDistance(car, currentTicks, out _);
      car.StopProgressDistance = currentDist;
      car.Status = newStatus;
    }

    public static void ResumeAtCurrentTime(RailCarState car, long currentTicks)
    {
      if (car == null) return;
      car.DepartureTicks = currentTicks;
      car.Status = RailCarStatus.Moving;
    }

    public static void StartLeg(
      RailCarState car,
      string lineId,
      RailTravelDirection direction,
      float lineLength,
      float speed,
      long startTicks,
      bool isAutoDispatch)
    {
      StartLegAtProgress(car, lineId, direction, lineLength, 0f, speed, startTicks, isAutoDispatch);
    }

    public static void StartLegAtProgress(
      RailCarState car,
      string lineId,
      RailTravelDirection direction,
      float lineLength,
      float startProgressDistance,
      float speed,
      long startTicks,
      bool isAutoDispatch)
    {
      if (car == null) return;
      var clampedLength = Mathf.Max(0f, lineLength);
      car.ActiveLineId = lineId ?? string.Empty;
      car.Direction = direction;
      car.LineLength = clampedLength;
      car.Speed = Mathf.Max(0.1f, speed);
      car.StopProgressDistance = Mathf.Clamp(startProgressDistance, 0f, clampedLength);
      car.DepartureTicks = startTicks;
      car.IsAutoDispatch = isAutoDispatch;
      car.Status = RailCarStatus.Moving;
    }

    /// <summary>
    /// Returns true when the car is positioned mid-way along an active rail line (strictly between
    /// its departure and arrival endpoints) and outputs its current progress distance along the active line.
    /// </summary>
    public static bool IsMidLine(RailCarState? car, long currentTicks, out float progressDistance)
    {
      progressDistance = 0f;
      if (car == null || car.Status == RailCarStatus.Docked) return false;
      if (string.IsNullOrEmpty(car.ActiveLineId)) return false;

      var lineLength = Mathf.Max(0f, car.LineLength);
      if (lineLength <= 0.02f) return false;

      var dist = ComputeProgressDistance(car, currentTicks, out _);
      if (dist <= 0.01f || dist >= lineLength - 0.01f) return false;

      progressDistance = dist;
      return true;
    }

    /// <summary>
    /// Returns true if a Rail Station UI should offer the Eitr summon button to bring
    /// <paramref name="car"/> to <paramref name="stationId"/>.
    /// Returns false if the car is already at the station or currently moving.
    /// </summary>
    public static bool CanSummonCarToStation(RailCarState? car, string? stationId)
    {
      if (car == null || string.IsNullOrEmpty(stationId)) return false;
      if (car.Status == RailCarStatus.Moving) return false;
      if (string.IsNullOrEmpty(car.CurrentStationId)) return false;
      return !string.Equals(car.CurrentStationId, stationId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Returns the final destination station ID of the car's active itinerary, or empty if none.
    /// </summary>
    public static string GetDestinationStationId(RailCarState? car)
    {
      if (car == null || car.ItineraryStationIds == null || car.ItineraryStationIds.Count == 0)
      {
        return string.Empty;
      }

      return car.ItineraryStationIds[car.ItineraryStationIds.Count - 1] ?? string.Empty;
    }

    /// <summary>
    /// Computes the remaining travel time in seconds for the car's current active leg.
    /// Returns 0 if the car is not moving or has already arrived.
    /// </summary>
    public static float ComputeRemainingLegSeconds(RailCarState? car, long currentTicks)
    {
      if (car == null || car.Status != RailCarStatus.Moving) return 0f;
      if (car.Speed <= 0f) return 0f;

      var progress = ComputeProgressDistance(car, currentTicks, out var hasArrived);
      if (hasArrived) return 0f;

      var remainingDistance = Mathf.Max(0f, Mathf.Max(0f, car.LineLength) - progress);
      return remainingDistance / car.Speed;
    }

    /// <summary>
    /// Computes the total remaining travel time in seconds across the current leg and any
    /// remaining legs in <see cref="RailCarState.ItineraryStationIds"/>, including dwell time.
    /// </summary>
    public static float ComputeRemainingTripSeconds(
      RailCarState? car,
      RailNetworkGraph? graph,
      long currentTicks,
      float dwellSeconds = 0f)
    {
      if (car == null || car.Status != RailCarStatus.Moving) return 0f;

      var remaining = ComputeRemainingLegSeconds(car, currentTicks);
      if (graph == null || car.ItineraryStationIds == null || car.Speed <= 0f)
      {
        return remaining;
      }

      var clampedDwell = Mathf.Max(0f, dwellSeconds);
      var nextLegStart = Math.Max(0, car.CurrentLegIndex + 1);
      for (var i = nextLegStart; i < car.ItineraryStationIds.Count - 1; i++)
      {
        var fromId = car.ItineraryStationIds[i];
        var toId = car.ItineraryStationIds[i + 1];
        var legItinerary = graph.FindShortestTimeItinerary(fromId, toId, car.Speed, 0f);
        if (legItinerary.IsValid)
        {
          remaining += clampedDwell + legItinerary.TotalEstimatedSeconds;
        }
      }

      return remaining;
    }

    /// <summary>
    /// Computes the live ETA in seconds for <paramref name="car"/> to reach <paramref name="targetStationId"/>.
    /// When the car is already moving toward another station, this returns the live remaining time
    /// to finish its current trip plus dwell and the shortest route from that destination to
    /// <paramref name="targetStationId"/>.
    /// </summary>
    public static float ComputeEtaToStationSeconds(
      RailCarState? car,
      string? targetStationId,
      RailNetworkGraph? graph,
      long currentTicks,
      float speed,
      float dwellSeconds = 0f)
    {
      if (car == null || string.IsNullOrEmpty(targetStationId)) return 0f;

      var effectiveSpeed = speed > 0f ? speed : (car.Speed > 0f ? car.Speed : 12f);
      var clampedDwell = Mathf.Max(0f, dwellSeconds);

      if (car.Status == RailCarStatus.Moving)
      {
        var remainingToDest = ComputeRemainingTripSeconds(car, graph, currentTicks, clampedDwell);
        var destId = GetDestinationStationId(car);
        if (string.IsNullOrEmpty(destId) || string.Equals(destId, targetStationId, StringComparison.Ordinal))
        {
          return remainingToDest;
        }

        if (graph != null)
        {
          var returnItinerary = graph.FindShortestTimeItinerary(destId, targetStationId, effectiveSpeed, clampedDwell);
          if (returnItinerary.IsValid && returnItinerary.Legs.Count > 0)
          {
            return remainingToDest + clampedDwell + returnItinerary.TotalEstimatedSeconds;
          }
        }

        return remainingToDest;
      }

      if (string.Equals(car.CurrentStationId, targetStationId, StringComparison.Ordinal))
      {
        return 0f;
      }

      if (graph != null && !string.IsNullOrEmpty(car.CurrentStationId))
      {
        var itinerary = graph.FindShortestTimeItinerary(car.CurrentStationId, targetStationId, effectiveSpeed, clampedDwell);
        if (itinerary.IsValid)
        {
          return itinerary.TotalEstimatedSeconds;
        }
      }

      return 0f;
    }

    /// <summary>
    /// Formats a remaining ETA in seconds into a concise human-readable countdown string.
    /// </summary>
    public static string FormatEta(float remainingSeconds)
    {
      if (float.IsNaN(remainingSeconds) || float.IsInfinity(remainingSeconds) || remainingSeconds <= 0f)
      {
        return "Arriving";
      }

      var totalSeconds = Mathf.CeilToInt(remainingSeconds);
      if (totalSeconds < 60)
      {
        return $"{totalSeconds}s";
      }

      var minutes = totalSeconds / 60;
      var seconds = totalSeconds % 60;
      return seconds > 0 ? $"{minutes}m {seconds:00}s" : $"{minutes}m";
    }
  }
}
