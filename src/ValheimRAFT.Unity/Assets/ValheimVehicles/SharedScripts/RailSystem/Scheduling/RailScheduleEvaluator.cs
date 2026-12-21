#nullable enable
using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# evaluation engine for automated Rail Platform schedules.
  /// Evaluates time, time-of-day, onboard cargo, station supply, and station demand
  /// conditions and returns the next target station to dispatch to (if any).
  /// </summary>
  public static class RailScheduleEvaluator
  {
    public struct EvaluationResult
    {
      public bool ShouldDispatch;
      public string TargetStationId;
      public int NextStopIndex;
      public string StatusReason;
    }

    public static EvaluationResult EvaluateCar(
      RailCarState car,
      long currentTicks,
      float dayFraction,
      in RailScheduleConfig config,
      IRailLogisticsQueryProvider? logisticsProvider)
    {
      var sanitizedConfig = config;
      sanitizedConfig.Sanitize();

      if (!sanitizedConfig.EnableRailScheduling)
      {
        return Hold("Scheduling disabled");
      }

      var schedule = car.Schedule;
      if (schedule == null || !schedule.Enabled)
      {
        return Hold("Schedule inactive");
      }

      if (schedule.ManualOverridePaused)
      {
        return Hold("Paused by manual override");
      }

      if (schedule.Stops == null || schedule.Stops.Count == 0)
      {
        return Hold("No schedule stops configured");
      }

      if (car.Status != RailCarStatus.Docked)
      {
        return Hold($"Car is {car.Status}");
      }

      if (string.IsNullOrWhiteSpace(car.CurrentStationId))
      {
        return Hold("Car is not docked at a station");
      }

      // Enforce dispatch cooldown
      if ((schedule.LastDispatchTicks > 0 || schedule.RestoredDispatchCooldownElapsedSeconds > 0f) &&
          sanitizedConfig.DispatchCooldownSeconds > 0f)
      {
        var liveSinceDispatch = schedule.LastDispatchTicks > 0
          ? Mathf.Max(0f, (float)(currentTicks - schedule.LastDispatchTicks) / TimeSpan.TicksPerSecond)
          : 0f;
        var restoredDispatchElapsed = !float.IsNaN(schedule.RestoredDispatchCooldownElapsedSeconds) &&
                                      !float.IsInfinity(schedule.RestoredDispatchCooldownElapsedSeconds)
          ? Mathf.Max(0f, schedule.RestoredDispatchCooldownElapsedSeconds)
          : 0f;
        var elapsedSinceDispatch = restoredDispatchElapsed + liveSinceDispatch;
        if (elapsedSinceDispatch < sanitizedConfig.DispatchCooldownSeconds)
        {
          var remaining = Mathf.CeilToInt(sanitizedConfig.DispatchCooldownSeconds - elapsedSinceDispatch);
          if (!string.IsNullOrEmpty(schedule.LastStatusReason) &&
              schedule.LastStatusReason.StartsWith("Dispatch failed:", StringComparison.Ordinal))
          {
            var baseErr = schedule.LastStatusReason;
            var retryIdx = baseErr.IndexOf(" (retry in ", StringComparison.Ordinal);
            if (retryIdx > 0)
            {
              baseErr = baseErr.Substring(0, retryIdx);
            }
            return Hold($"{baseErr} (retry in {remaining}s)");
          }
          return Hold($"Dispatch cooldown ({remaining}s)");
        }
      }

      if (schedule.DockedSinceTicks <= 0)
      {
        schedule.DockedSinceTicks = currentTicks;
      }

      var liveDockedSeconds = schedule.DockedSinceTicks > 0
        ? Mathf.Max(0f, (float)(currentTicks - schedule.DockedSinceTicks) / TimeSpan.TicksPerSecond)
        : 0f;
      var restoredDockedOffset = !float.IsNaN(schedule.RestoredDockedElapsedSeconds) &&
                                 !float.IsInfinity(schedule.RestoredDockedElapsedSeconds)
        ? Mathf.Max(0f, schedule.RestoredDockedElapsedSeconds)
        : 0f;
      var dockedSeconds = restoredDockedOffset + liveDockedSeconds;
      var logistics = logisticsProvider ?? new StubRailLogisticsQueryProvider(false);

      if (schedule.Mode == RailScheduleMode.TimetableLoop)
      {
        return EvaluateTimetableLoop(car, schedule, dockedSeconds, dayFraction, logistics);
      }

      return EvaluateDemandShuttle(car, schedule, dockedSeconds, dayFraction, logistics);
    }

    private static EvaluationResult EvaluateTimetableLoop(
      RailCarState car,
      RailPlatformSchedule schedule,
      float dockedSeconds,
      float dayFraction,
      IRailLogisticsQueryProvider logistics)
    {
      var stopCount = schedule.Stops.Count;
      var currentIdx = schedule.ActiveStopIndex;
      if (currentIdx < 0 || currentIdx >= stopCount)
      {
        currentIdx = 0;
      }

      // If car is docked at a stop in the list, align currentIdx to that stop
      if (!string.Equals(schedule.Stops[currentIdx].StationId, car.CurrentStationId, StringComparison.Ordinal))
      {
        for (var i = 0; i < stopCount; i++)
        {
          if (string.Equals(schedule.Stops[i].StationId, car.CurrentStationId, StringComparison.Ordinal))
          {
            currentIdx = i;
            break;
          }
        }
      }

      var currentStop = schedule.Stops[currentIdx];
      var nextIdx = (currentIdx + 1) % stopCount;
      var nextStop = schedule.Stops[nextIdx];

      if (string.Equals(nextStop.StationId, car.CurrentStationId, StringComparison.Ordinal))
      {
        return Hold("Next stop is current station");
      }

      if (!EvaluateStopDeparture(
            car,
            schedule,
            currentStop,
            nextStop.StationId,
            dockedSeconds,
            dayFraction,
            logistics,
            out var reason))
      {
        return Hold(reason);
      }

      return new EvaluationResult
      {
        ShouldDispatch = true,
        TargetStationId = nextStop.StationId,
        NextStopIndex = nextIdx,
        StatusReason = $"Dispatching to {nextStop.StationId}"
      };
    }

    private static EvaluationResult EvaluateDemandShuttle(
      RailCarState car,
      RailPlatformSchedule schedule,
      float dockedSeconds,
      float dayFraction,
      IRailLogisticsQueryProvider logistics)
    {
      var lastReason = "Waiting for demand";

      for (var i = 0; i < schedule.Stops.Count; i++)
      {
        var candidateStop = schedule.Stops[i];
        if (string.IsNullOrWhiteSpace(candidateStop.StationId) ||
            string.Equals(candidateStop.StationId, car.CurrentStationId, StringComparison.Ordinal))
        {
          continue;
        }

        if (EvaluateStopDeparture(
              car,
              schedule,
              candidateStop,
              candidateStop.StationId,
              dockedSeconds,
              dayFraction,
              logistics,
              out var reason))
        {
          return new EvaluationResult
          {
            ShouldDispatch = true,
            TargetStationId = candidateStop.StationId,
            NextStopIndex = i,
            StatusReason = $"Shuttle dispatching to {candidateStop.StationId}"
          };
        }

        lastReason = reason;
      }

      return Hold(lastReason);
    }

    private static bool EvaluateStopDeparture(
      RailCarState car,
      RailPlatformSchedule schedule,
      RailScheduleStop stop,
      string targetStationId,
      float dockedSeconds,
      float dayFraction,
      IRailLogisticsQueryProvider logistics,
      out string reason)
    {
      if (dockedSeconds < stop.MinDwellSeconds)
      {
        reason = $"Dwelling ({Mathf.FloorToInt(dockedSeconds)}s / {Mathf.CeilToInt(stop.MinDwellSeconds)}s)";
        return false;
      }

      var maxDwellReached = stop.MaxDwellSeconds > 0f && dockedSeconds >= stop.MaxDwellSeconds;

      // Wait for active logistics transfers to finish unless MaxDwellSeconds has expired
      if (stop.RequireLogisticsIdle && logistics.IsLogisticsAvailable && !maxDwellReached)
      {
        var carCargo = logistics.QueryCarCargo(car.CarId, schedule.ChannelId, null);
        if (carCargo.HasActiveTransfer)
        {
          reason = "Waiting for logistics transfer to finish";
          return false;
        }
      }

      if (maxDwellReached)
      {
        reason = "Max dwell timeout reached";
        return true;
      }

      if (stop.Conditions == null || stop.Conditions.Count == 0)
      {
        reason = "Ready to depart";
        return true;
      }

      if (stop.Combinator == RailConditionCombinator.All)
      {
        for (var i = 0; i < stop.Conditions.Count; i++)
        {
          var cond = stop.Conditions[i];
          if (!EvaluateCondition(car, schedule.ChannelId, targetStationId, cond, dockedSeconds, dayFraction, logistics, out var condReason))
          {
            reason = condReason;
            return false;
          }
        }

        reason = "All departure conditions met";
        return true;
      }

      // RailConditionCombinator.Any
      var firstFailReason = "Waiting for condition";
      for (var i = 0; i < stop.Conditions.Count; i++)
      {
        var cond = stop.Conditions[i];
        if (EvaluateCondition(car, schedule.ChannelId, targetStationId, cond, dockedSeconds, dayFraction, logistics, out var condReason))
        {
          reason = "Departure condition met";
          return true;
        }

        if (i == 0)
        {
          firstFailReason = condReason;
        }
      }

      reason = firstFailReason;
      return false;
    }

    public static bool EvaluateCondition(
      RailCarState car,
      string channelId,
      string targetStationId,
      RailScheduleCondition condition,
      float dockedSeconds,
      float dayFraction,
      IRailLogisticsQueryProvider logistics,
      out string reason)
    {
      if (condition.RequiresLogistics() && !logistics.IsLogisticsAvailable)
      {
        reason = "Logistics system not active";
        return false;
      }

      var itemLabel = string.IsNullOrEmpty(condition.ItemPrefabName) ? "any item" : condition.ItemPrefabName;

      switch (condition.Type)
      {
        case RailScheduleConditionType.TimeElapsed:
          if (dockedSeconds >= condition.DurationSeconds)
          {
            reason = "Time elapsed";
            return true;
          }
          reason = $"Waiting ({Mathf.FloorToInt(dockedSeconds)}s / {Mathf.CeilToInt(condition.DurationSeconds)}s)";
          return false;

        case RailScheduleConditionType.TimeOfDayWindow:
          if (IsWithinDayFractionWindow(dayFraction, condition.DayFractionStart, condition.DayFractionEnd))
          {
            reason = "Within time window";
            return true;
          }
          reason = $"Waiting for time window ({condition.DayFractionStart:F2}-{condition.DayFractionEnd:F2})";
          return false;

        case RailScheduleConditionType.OnboardCargoAtLeast:
        {
          var cargo = logistics.QueryCarCargo(car.CarId, channelId, condition.ItemPrefabName);
          if (cargo.AvailableCount >= condition.ThresholdCount)
          {
            reason = $"Cargo ready ({cargo.AvailableCount}/{condition.ThresholdCount} {itemLabel})";
            return true;
          }
          reason = $"Waiting for cargo ({cargo.AvailableCount}/{condition.ThresholdCount} {itemLabel})";
          return false;
        }

        case RailScheduleConditionType.OnboardCargoEmpty:
        {
          var cargo = logistics.QueryCarCargo(car.CarId, channelId, condition.ItemPrefabName);
          if (cargo.AvailableCount <= 0)
          {
            reason = $"Cargo empty ({itemLabel})";
            return true;
          }
          reason = $"Waiting for cargo unload ({cargo.AvailableCount} {itemLabel} left)";
          return false;
        }

        case RailScheduleConditionType.OnboardCargoFull:
        {
          var cargo = logistics.QueryCarCargo(car.CarId, channelId, condition.ItemPrefabName);
          if (cargo.TotalCapacity > 0 && cargo.FillRatio >= condition.FillRatioThreshold)
          {
            reason = $"Cargo full ({Mathf.RoundToInt(cargo.FillRatio * 100f)}%)";
            return true;
          }
          reason = $"Waiting for cargo fill ({Mathf.RoundToInt(cargo.FillRatio * 100f)}% / {Mathf.RoundToInt(condition.FillRatioThreshold * 100f)}%)";
          return false;
        }

        case RailScheduleConditionType.StationSupplyAvailable:
        {
          var supplyStationId = string.IsNullOrEmpty(condition.ReferenceStationId)
            ? car.CurrentStationId
            : condition.ReferenceStationId;
          var supply = logistics.QueryStationSupply(supplyStationId, channelId, condition.ItemPrefabName);
          if (supply.AvailableCount >= condition.ThresholdCount)
          {
            reason = $"Supply available ({supply.AvailableCount}/{condition.ThresholdCount} {itemLabel})";
            return true;
          }
          reason = $"Waiting for supply ({supply.AvailableCount}/{condition.ThresholdCount} {itemLabel})";
          return false;
        }

        case RailScheduleConditionType.StationDemandActive:
        {
          var demandStationId = string.IsNullOrEmpty(condition.ReferenceStationId)
            ? targetStationId
            : condition.ReferenceStationId;
          var demand = logistics.QueryStationDemand(demandStationId, channelId, condition.ItemPrefabName);
          if (demand.UnmetDemandCount >= condition.ThresholdCount)
          {
            reason = $"Demand active ({demand.UnmetDemandCount}/{condition.ThresholdCount} {itemLabel})";
            return true;
          }
          reason = $"Waiting for demand ({demand.UnmetDemandCount}/{condition.ThresholdCount} {itemLabel})";
          return false;
        }

        default:
          reason = "Unknown condition";
          return false;
      }
    }

    public static bool IsWithinDayFractionWindow(float dayFraction, float start, float end)
    {
      if (float.IsNaN(dayFraction) || float.IsInfinity(dayFraction))
      {
        return false;
      }

      var t = dayFraction - Mathf.Floor(dayFraction);
      var s = Mathf.Clamp01(start);
      var e = Mathf.Clamp01(end);

      if (s <= e)
      {
        return t >= s && t <= e;
      }

      // Wrap-around window across midnight (e.g., 0.85 -> 0.15)
      return t >= s || t <= e;
    }

    private static EvaluationResult Hold(string reason)
    {
      return new EvaluationResult
      {
        ShouldDispatch = false,
        TargetStationId = string.Empty,
        NextStopIndex = -1,
        StatusReason = reason
      };
    }
  }
}
