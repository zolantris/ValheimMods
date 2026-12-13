using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# formatting, sizing, and schedule-override helpers for RailUIPanel.
  /// Kept engine-independent so UI logic is covered by offline NUnit tests.
  /// </summary>
  public static class RailUIPanelLogic
  {
    public const float DropdownButtonHeight = 44f;
    public const float DropdownItemHeight = 38f;
    public const int DropdownFontSize = 18;
    public const int DropdownMinFontSize = 14;

    public static string FormatErrorToast(string? message)
    {
      var trimmed = string.IsNullOrWhiteSpace(message) ? "Unknown error." : message!.Trim();
      return $"Error: {trimmed}";
    }

    public static string FormatSavedToast(string? debugFields, bool isDebugBuild)
    {
      if (!isDebugBuild || string.IsNullOrWhiteSpace(debugFields))
      {
        return "Saved";
      }

      return $"Saved ({debugFields!.Trim()})";
    }

    public static string FormatSendToOptionLabel(
      string stationName,
      float distFromVehicle,
      float distFromCurrentStation,
      string etaLabel)
    {
      var name = string.IsNullOrWhiteSpace(stationName) ? "Station" : stationName.Trim();
      var eta = string.IsNullOrWhiteSpace(etaLabel) ? "--" : etaLabel.Trim();
      return $"{name} ({Mathf.Max(0f, distFromVehicle):F0}m car / {Mathf.Max(0f, distFromCurrentStation):F0}m here, ~{eta})";
    }

    public static string FormatPoleOrderRowLabel(
      int oneBasedIndex,
      string poleId,
      string prevLabel,
      float prevDist,
      string nextLabel,
      float nextDist)
    {
      return $"{oneBasedIndex}. {poleId} | Prev ({prevLabel}): {Mathf.Max(0f, prevDist):F0}m | Next ({nextLabel}): {Mathf.Max(0f, nextDist):F0}m";
    }

    public static bool HasActiveScheduleForOverride(RailCarState? car)
    {
      return car != null &&
             car.Schedule != null &&
             car.Schedule.Enabled &&
             !car.Schedule.ManualOverridePaused;
    }

    public static bool ApplyScheduleManualOverride(RailCarState? car)
    {
      if (car == null || car.Schedule == null) return false;
      car.Schedule.Enabled = false;
      car.Schedule.ManualOverridePaused = true;
      return true;
    }

    public static float ComputeDropdownTemplateHeight(int optionCount, float itemHeight = DropdownItemHeight)
    {
      var safeItemHeight = Mathf.Max(16f, itemHeight);
      return Mathf.Clamp(Mathf.Max(1, optionCount) * safeItemHeight + 16f, 80f, 260f);
    }

    public static float ComputeAutoBuildNetworkEitrCost(int autoPoleCount, int eitrCostPerPole)
    {
      if (autoPoleCount <= 0 || eitrCostPerPole <= 0) return 0f;
      return autoPoleCount * (float)eitrCostPerPole;
    }

    public static bool ValidateNetworkEitrForAutoBuild(
      bool requireEitr,
      string? powerNetworkId,
      float availableNetworkEitr,
      float requiredNetworkEitr,
      out string error)
    {
      if (!requireEitr || requiredNetworkEitr <= 0f)
      {
        error = string.Empty;
        return true;
      }

      if (string.IsNullOrEmpty(powerNetworkId))
      {
        error = $"Station is not connected to an Eitr Power Network (need {requiredNetworkEitr:F0} Eitr to auto-build).";
        return false;
      }

      var clampedAvailable = Mathf.Max(0f, availableNetworkEitr);
      if (clampedAvailable + 0.0001f < requiredNetworkEitr)
      {
        error = $"Not enough Eitr on power network ({clampedAvailable:F0}/{requiredNetworkEitr:F0} Eitr required to auto-build).";
        return false;
      }

      error = string.Empty;
      return true;
    }

    public static string FormatConnectionBuildModeOption(
      bool isAutomatic,
      int poleCount,
      float requiredNetworkEitr,
      string resourceCostSummary)
    {
      if (!isAutomatic)
      {
        return $"Manual Connection ({poleCount} Placed Poles — Free)";
      }

      if (requiredNetworkEitr > 0f)
      {
        return $"Automatic Connection ({poleCount} Poles — {requiredNetworkEitr:F0} Network Eitr, {resourceCostSummary})";
      }

      return $"Automatic Connection ({poleCount} Poles — {resourceCostSummary})";
    }

    public static string FormatConditionTypeLabel(RailScheduleConditionType type)
    {
      return type switch
      {
        RailScheduleConditionType.TimeElapsed => "Time Elapsed",
        RailScheduleConditionType.TimeOfDayWindow => "Time of Day",
        RailScheduleConditionType.StationSupplyAvailable => "Station Supply",
        RailScheduleConditionType.StationDemandActive => "Station Demand",
        RailScheduleConditionType.OnboardCargoAtLeast => "Cargo >=",
        RailScheduleConditionType.OnboardCargoEmpty => "Cargo Empty",
        RailScheduleConditionType.OnboardCargoFull => "Cargo Full",
        _ => type.ToString()
      };
    }

    public static bool ConditionUsesItemPicker(RailScheduleConditionType type)
    {
      return type == RailScheduleConditionType.StationSupplyAvailable ||
             type == RailScheduleConditionType.StationDemandActive ||
             type == RailScheduleConditionType.OnboardCargoAtLeast ||
             type == RailScheduleConditionType.OnboardCargoEmpty;
    }

    public static bool ConditionUsesThreshold(RailScheduleConditionType type)
    {
      return type == RailScheduleConditionType.StationSupplyAvailable ||
             type == RailScheduleConditionType.StationDemandActive ||
             type == RailScheduleConditionType.OnboardCargoAtLeast;
    }

    public static bool ConditionUsesReferenceStation(RailScheduleConditionType type)
    {
      return type == RailScheduleConditionType.StationSupplyAvailable ||
             type == RailScheduleConditionType.StationDemandActive;
    }

    public static string FormatConditionSummary(
      RailScheduleCondition? cond,
      Func<string, string>? resolveStationName = null)
    {
      if (cond == null) return "  • (Invalid condition)";

      var itemLabel = string.IsNullOrWhiteSpace(cond.ItemPrefabName) ? "Any" : cond.ItemPrefabName.Trim();
      var stationSuffix = string.Empty;
      if (!string.IsNullOrWhiteSpace(cond.ReferenceStationId))
      {
        var stName = resolveStationName != null
          ? resolveStationName(cond.ReferenceStationId)
          : cond.ReferenceStationId;
        stationSuffix = $" @ {stName}";
      }

      return cond.Type switch
      {
        RailScheduleConditionType.TimeElapsed => $"  • Time >= {Mathf.Max(0f, cond.DurationSeconds):F0}s",
        RailScheduleConditionType.TimeOfDayWindow => $"  • Day Window {Mathf.Clamp01(cond.DayFractionStart):F2}-{Mathf.Clamp01(cond.DayFractionEnd):F2}",
        RailScheduleConditionType.StationSupplyAvailable => $"  • Supply{stationSuffix}: {itemLabel} >= {Math.Max(1, cond.ThresholdCount)}",
        RailScheduleConditionType.StationDemandActive => $"  • Demand{stationSuffix}: {itemLabel} >= {Math.Max(1, cond.ThresholdCount)}",
        RailScheduleConditionType.OnboardCargoAtLeast => $"  • Cargo >= {itemLabel} ({Math.Max(1, cond.ThresholdCount)})",
        RailScheduleConditionType.OnboardCargoEmpty => $"  • Cargo Empty ({itemLabel})",
        RailScheduleConditionType.OnboardCargoFull => $"  • Cargo Full >= {Mathf.RoundToInt(Mathf.Clamp01(cond.FillRatioThreshold) * 100f)}%",
        _ => $"  • {cond.Type}"
      };
    }

    public static (float MinDwell, float MaxDwell) SanitizeDwellRange(float minDwell, float maxDwell)
    {
      var min = float.IsNaN(minDwell) || float.IsInfinity(minDwell) || minDwell < 0f ? 0f : minDwell;
      var max = float.IsNaN(maxDwell) || float.IsInfinity(maxDwell) || maxDwell < 0f ? 0f : maxDwell;
      if (max > 0f && max < min)
      {
        max = min;
      }

      return (min, max);
    }

    public static int CountUnreachableStops(RailPlatformSchedule? schedule, Func<string, bool>? canReachStation)
    {
      if (schedule == null || schedule.Stops == null || canReachStation == null) return 0;
      var count = 0;
      for (var i = 0; i < schedule.Stops.Count; i++)
      {
        var stop = schedule.Stops[i];
        if (stop == null || string.IsNullOrWhiteSpace(stop.StationId)) continue;
        if (!canReachStation(stop.StationId))
        {
          count++;
        }
      }

      return count;
    }
  }
}
