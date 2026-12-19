using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public enum RailUIRefreshAction
  {
    None,
    Defer,
    SyncVersionOnly,
    Rebuild
  }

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

    public static string ResolveScheduleNetworkAnchorStationId(
      RailNetworkGraph? graph,
      RailCarState? car,
      string? activeStationId)
    {
      if (graph == null) return string.Empty;

      if (car != null &&
          !string.IsNullOrEmpty(car.CurrentStationId) &&
          graph.TryGetStation(car.CurrentStationId, out _))
      {
        return car.CurrentStationId;
      }

      if (car != null &&
          !string.IsNullOrEmpty(car.ActiveLineId) &&
          graph.TryGetLine(car.ActiveLineId, out var activeLine) &&
          activeLine != null)
      {
        if (!string.IsNullOrEmpty(activeLine.StationAId) && graph.TryGetStation(activeLine.StationAId, out _))
        {
          return activeLine.StationAId;
        }

        if (!string.IsNullOrEmpty(activeLine.StationBId) && graph.TryGetStation(activeLine.StationBId, out _))
        {
          return activeLine.StationBId;
        }
      }

      if (!string.IsNullOrEmpty(activeStationId) && graph.TryGetStation(activeStationId, out _))
      {
        return activeStationId;
      }

      return string.Empty;
    }

    public static HashSet<string> GetConnectedStopCandidateStationIds(
      RailNetworkGraph? graph,
      RailCarState? car,
      string? activeStationId,
      Func<string, bool>? canCarAccessStation = null)
    {
      var result = new HashSet<string>(StringComparer.Ordinal);
      if (graph == null) return result;

      var anchorStationId = ResolveScheduleNetworkAnchorStationId(graph, car, activeStationId);
      if (string.IsNullOrEmpty(anchorStationId)) return result;

      var connected = graph.GetConnectedNetworkStations(anchorStationId);
      foreach (var stationId in connected)
      {
        if (canCarAccessStation != null && !canCarAccessStation(stationId)) continue;
        result.Add(stationId);
      }

      return result;
    }

    public static bool TryAddScheduleStop(
      RailPlatformSchedule? schedule,
      string? stationId,
      float defaultMinDwell,
      float defaultMaxDwell,
      out RailPlatformSchedule? updatedSchedule,
      out string error)
    {
      updatedSchedule = null;
      if (string.IsNullOrWhiteSpace(stationId))
      {
        error = "Invalid station stop.";
        return false;
      }

      var (minDwell, maxDwell) = SanitizeDwellRange(defaultMinDwell, defaultMaxDwell);
      var next = schedule != null ? schedule.Clone() : new RailPlatformSchedule();
      next.Stops.Add(new RailScheduleStop
      {
        StationId = stationId!.Trim(),
        MinDwellSeconds = minDwell,
        MaxDwellSeconds = maxDwell
      });

      updatedSchedule = next;
      error = string.Empty;
      return true;
    }

    public static bool TrySwitchScheduleStop(
      RailPlatformSchedule? schedule,
      int stopIndex,
      string? newStationId,
      out RailPlatformSchedule? updatedSchedule,
      out string error)
    {
      updatedSchedule = null;
      if (schedule == null || schedule.Stops == null || stopIndex < 0 || stopIndex >= schedule.Stops.Count)
      {
        error = "Selected schedule stop no longer exists.";
        return false;
      }

      if (string.IsNullOrWhiteSpace(newStationId))
      {
        error = "Invalid replacement station stop.";
        return false;
      }

      var next = schedule.Clone();
      next.Stops[stopIndex].StationId = newStationId!.Trim();
      updatedSchedule = next;
      error = string.Empty;
      return true;
    }

    public static bool CanClickInteractiveMapStation(
      bool stationsInteractive,
      bool isSource,
      bool allowPickingSourceStation,
      string? stationId,
      ICollection<string>? allowedStationIds)
    {
      if (!stationsInteractive) return false;
      if (isSource && !allowPickingSourceStation) return false;
      if (allowedStationIds != null)
      {
        if (string.IsNullOrEmpty(stationId) || !allowedStationIds.Contains(stationId!))
        {
          return false;
        }
      }

      return true;
    }

    public static RailUIRefreshAction EvaluateLateUpdateRefresh(
      bool isOpen,
      bool explicitRebuildRequested,
      bool networkDataChanged,
      bool isUserInteracting,
      string? lastRenderedFingerprint,
      string? currentFingerprint)
    {
      if (!isOpen) return RailUIRefreshAction.None;
      if (explicitRebuildRequested) return RailUIRefreshAction.Rebuild;
      if (!networkDataChanged) return RailUIRefreshAction.None;
      if (isUserInteracting) return RailUIRefreshAction.Defer;

      if (!string.IsNullOrEmpty(lastRenderedFingerprint) &&
          string.Equals(lastRenderedFingerprint, currentFingerprint, StringComparison.Ordinal))
      {
        return RailUIRefreshAction.SyncVersionOnly;
      }

      return RailUIRefreshAction.Rebuild;
    }

    public static string ComputeCarScheduleFingerprint(RailCarState? car)
    {
      if (car == null) return "null";
      var schedule = car.Schedule;
      var stopCount = schedule?.Stops?.Count ?? 0;
      var enabled = schedule != null && schedule.Enabled;
      var paused = schedule != null && schedule.ManualOverridePaused;
      var mode = schedule != null ? (int)schedule.Mode : -1;
      return $"{car.CarId}|{car.Name}|{(int)car.Status}|{car.CurrentStationId}|{stopCount}|{enabled}|{paused}|{mode}";
    }

    public static string ComputeStationSchedulesFingerprint(
      string? stationId,
      IReadOnlyList<RailCarState>? connectedCars,
      IReadOnlyList<RailCarState>? otherCars,
      bool networkOnly,
      string? editingCarId)
    {
      var sb = new StringBuilder(128);
      sb.Append(stationId ?? string.Empty).Append('|')
        .Append(networkOnly ? '1' : '0').Append('|')
        .Append(editingCarId ?? string.Empty).Append('|');

      if (connectedCars != null)
      {
        sb.Append('C').Append(connectedCars.Count).Append(':');
        for (var i = 0; i < connectedCars.Count; i++)
        {
          sb.Append(ComputeCarScheduleFingerprint(connectedCars[i])).Append(';');
        }
      }

      if (!networkOnly && otherCars != null)
      {
        sb.Append('O').Append(otherCars.Count).Append(':');
        for (var i = 0; i < otherCars.Count; i++)
        {
          sb.Append(ComputeCarScheduleFingerprint(otherCars[i])).Append(';');
        }
      }

      return sb.ToString();
    }

    public static string FormatVehicleEitrStatus(RailCarState? car)
    {
      if (car == null) return "Eitr: --";
      var available = Mathf.Max(0f, car.TotalAvailableEitr);
      var capacity = Mathf.Max(0f, car.TotalEitrCapacity);
      if (capacity <= 0.01f) return "0/0 (No Capacity)";
      if (available <= 0.01f) return $"0/{capacity:F0} (Empty)";
      if (available / capacity < 0.2f) return $"{available:F0}/{capacity:F0} (Low)";
      return $"{available:F0}/{capacity:F0} (Ready)";
    }

    public static List<(string Id, string Name, float DistanceToVehicle)> BuildReachableSendDestinations(
      RailNetworkGraph? graph,
      RailCarState? car,
      string? fallbackStationId,
      Vector3 vehiclePosition)
    {
      var result = new List<(string Id, string Name, float DistanceToVehicle)>();
      if (graph == null) return result;

      var anchorStationId = car != null && !string.IsNullOrEmpty(car.CurrentStationId)
        ? car.CurrentStationId
        : fallbackStationId ?? string.Empty;
      if (string.IsNullOrEmpty(anchorStationId)) return result;

      var reachable = graph.GetReachableStations(anchorStationId);
      foreach (var stationId in reachable)
      {
        if (car != null &&
            car.Status == RailCarStatus.Docked &&
            string.Equals(stationId, car.CurrentStationId, StringComparison.Ordinal))
        {
          continue;
        }

        if (!graph.TryGetStation(stationId, out var st) || st == null) continue;
        var distance = Vector3.Distance(vehiclePosition, st.Position);
        result.Add((stationId, st.Name, distance));
      }

      return result;
    }
  }
}
