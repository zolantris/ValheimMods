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
      if (car == null) return;
      car.ActiveLineId = lineId ?? string.Empty;
      car.Direction = direction;
      car.LineLength = Mathf.Max(0f, lineLength);
      car.Speed = Mathf.Max(0.1f, speed);
      car.StopProgressDistance = 0f;
      car.DepartureTicks = startTicks;
      car.IsAutoDispatch = isAutoDispatch;
      car.Status = RailCarStatus.Moving;
    }
  }
}
