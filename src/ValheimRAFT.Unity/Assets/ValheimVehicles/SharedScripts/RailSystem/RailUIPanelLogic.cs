using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public readonly struct RailVehicleDestinationOption
  {
    public readonly string StationId;
    public readonly string StationName;
    public readonly bool IsCurrentDockedStation;
    public readonly bool IsReturnMidLine;
    public readonly bool CanDispatch;
    public readonly int HopCount;
    public readonly float DistanceMeters;
    public readonly float EstimatedSeconds;
    public readonly string SummaryLabel;

    public RailVehicleDestinationOption(
      string stationId,
      string stationName,
      bool isCurrentDockedStation,
      bool isReturnMidLine,
      bool canDispatch,
      int hopCount,
      float distanceMeters,
      float estimatedSeconds,
      string summaryLabel)
    {
      StationId = stationId;
      StationName = stationName;
      IsCurrentDockedStation = isCurrentDockedStation;
      IsReturnMidLine = isReturnMidLine;
      CanDispatch = canDispatch;
      HopCount = hopCount;
      DistanceMeters = distanceMeters;
      EstimatedSeconds = estimatedSeconds;
      SummaryLabel = summaryLabel;
    }
  }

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
    public const float ButtonHeight = 32f;
    public const int ButtonFontSize = 14;
    public const float LiveEitrRefreshIntervalSeconds = 0.25f;
    public const float LivePositionRefreshIntervalSeconds = 2.0f;
    public const float DefaultDockOffsetStep = 0.5f;
    public const float MaxAbsDockOffsetComponent = 1000f;

    public static string FormatDockOffsetComponent(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || Mathf.Abs(value) < 0.005f)
      {
        return "0";
      }

      return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public static string FormatDockOffsetLabel(string? prefix, Vector3 offset)
    {
      var labelPrefix = string.IsNullOrWhiteSpace(prefix) ? "Dock Offset" : prefix!.Trim();
      return $"{labelPrefix} (Local X:{FormatDockOffsetComponent(offset.x)}m, Y:{FormatDockOffsetComponent(offset.y)}m, Z:{FormatDockOffsetComponent(offset.z)}m):";
    }

    public static Vector3 StepDockOffset(Vector3 current, Vector3 axisDirection, float step = DefaultDockOffsetStep)
    {
      var safeStep = float.IsNaN(step) || float.IsInfinity(step) || step <= 0f
        ? DefaultDockOffsetStep
        : step;
      var next = current + axisDirection * safeStep;
      return new Vector3(
        ClampDockOffsetComponent(next.x),
        ClampDockOffsetComponent(next.y),
        ClampDockOffsetComponent(next.z));
    }

    public static bool TryParseDockOffset(
      string? xText,
      string? yText,
      string? zText,
      out Vector3 offset,
      out string error)
    {
      offset = Vector3.zero;
      error = string.Empty;

      if (!TryParseDockOffsetComponent(xText, "X", out var x, out error) ||
          !TryParseDockOffsetComponent(yText, "Y", out var y, out error) ||
          !TryParseDockOffsetComponent(zText, "Z", out var z, out error))
      {
        return false;
      }

      offset = new Vector3(x, y, z);
      return true;
    }

    private static bool TryParseDockOffsetComponent(
      string? text,
      string axisName,
      out float value,
      out string error)
    {
      value = 0f;
      error = string.Empty;

      if (string.IsNullOrWhiteSpace(text))
      {
        error = $"Enter a numeric {axisName} offset.";
        return false;
      }

      if (!float.TryParse(text!.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
          float.IsNaN(parsed) ||
          float.IsInfinity(parsed))
      {
        error = $"Invalid {axisName} offset '{text.Trim()}'.";
        return false;
      }

      if (Mathf.Abs(parsed) > MaxAbsDockOffsetComponent)
      {
        error = $"{axisName} offset must be between -{MaxAbsDockOffsetComponent:F0} and {MaxAbsDockOffsetComponent:F0}.";
        return false;
      }

      value = ClampDockOffsetComponent(parsed);
      return true;
    }

    private static float ClampDockOffsetComponent(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
      var rounded = Mathf.Round(value * 100f) / 100f;
      if (Mathf.Approximately(rounded, 0f)) return 0f;
      return Mathf.Clamp(rounded, -MaxAbsDockOffsetComponent, MaxAbsDockOffsetComponent);
    }

    public static float ComputeButtonWidth(string? label, float fixedWidth = 0f)
    {
      if (fixedWidth > 0f) return Mathf.Max(56f, fixedWidth);
      var textLength = string.IsNullOrWhiteSpace(label) ? 1 : label!.Trim().Length;
      return Mathf.Clamp(textLength * 8f + 28f, 72f, 280f);
    }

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

    public static bool ShouldRequestMissingStationSync(
      bool isClient,
      bool isStationRegistered,
      float currentTime,
      float nextRequestTime)
    {
      return isClient && !isStationRegistered && currentTime >= nextRequestTime;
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

    public static string FormatCarControllerFuelAndEitr(RailCarState? car)
    {
      if (car == null) return "Wood Fuel: 0.0/0  |  Eitr: 0.0/0";
      var eitrDisplay = car.OnboardStorageCapacity > 0f
        ? $"Eitr: {car.TotalAvailableEitr:F1}/{car.TotalEitrCapacity:F0} (Storage: {car.OnboardStorageEitr:F1}/{car.OnboardStorageCapacity:F0})"
        : $"Eitr: {car.OnboardEitr:F1}/{car.OnboardEitrCapacity:F0}";
      return $"Wood Fuel: {car.LocalWoodFuel:F1}/{car.LocalWoodCapacity:F0}  |  {eitrDisplay}";
    }

    public static string FormatRelativePosition(
      bool hasPosition,
      Vector3 referencePosition,
      Vector3 vehiclePosition,
      string? unitSuffix = "from station")
    {
      if (!hasPosition) return "Position unavailable";
      var suffix = string.IsNullOrWhiteSpace(unitSuffix) ? "from station" : unitSuffix!.Trim();
      return $"{Vector3.Distance(referencePosition, vehiclePosition):F0}m {suffix}";
    }

    public static bool ShouldRefreshLiveElement(float currentTime, float nextRefreshTime)
    {
      return currentTime >= nextRefreshTime;
    }

    public static bool TryComputeUpdatedText(string? currentText, string? nextText, out string updatedText)
    {
      var safeCurrent = currentText ?? string.Empty;
      var safeNext = nextText ?? string.Empty;
      if (string.Equals(safeCurrent, safeNext, StringComparison.Ordinal))
      {
        updatedText = safeCurrent;
        return false;
      }

      updatedText = safeNext;
      return true;
    }

    public static bool TryResolveVehicleWorldPosition(
      RailCarState? car,
      RailNetworkGraph? graph,
      long currentTicks,
      bool hasZdoPosition,
      Vector3 zdoPosition,
      RailCarMovementDriverCore? poseEvaluator,
      out Vector3 position)
    {
      position = Vector3.zero;
      if (car == null) return false;

      if ((car.Status == RailCarStatus.Moving ||
           car.Status == RailCarStatus.EnteringDock ||
           car.Status == RailCarStatus.ExitingDock ||
           car.Status == RailCarStatus.Transitioning) && graph != null)
      {
        var evaluator = poseEvaluator ?? new RailCarMovementDriverCore();
        if (evaluator.TryStep(car, graph, currentTicks, 0f, null, 0f, 0f, 0f, out var movingPose) &&
            movingPose.HasValidPose)
        {
          position = movingPose.Position;
          return true;
        }
      }

      if (hasZdoPosition)
      {
        position = zdoPosition;
        return true;
      }

      if (graph != null)
      {
        var evaluator = poseEvaluator ?? new RailCarMovementDriverCore();
        if (evaluator.TryStep(car, graph, currentTicks, 0f, null, 0f, 0f, 0f, out var fallbackPose) &&
            fallbackPose.HasValidPose)
        {
          position = fallbackPose.Position;
          return true;
        }

        if (!string.IsNullOrEmpty(car.CurrentStationId) &&
            graph.TryGetStation(car.CurrentStationId, out var st) &&
            st != null)
        {
          position = st.Position;
          return true;
        }
      }

      return false;
    }

    /// <summary>
    /// Structural fingerprint for the Station -> Vehicles table.
    /// Deliberately excludes Eitr amounts and vehicle world coordinates so live Eitr and
    /// relative-position updates mutate only their individual Text labels without destroying
    /// or regenerating table rows or buttons.
    /// </summary>
    public static string ComputeStationVehiclesTableFingerprint(
      string? stationId,
      IReadOnlyList<RailCarState>? allCars,
      ICollection<string>? connectedCarIds,
      bool networkOnly,
      int sortMode,
      bool sortAscending,
      Func<RailCarState, bool>? canDockHereResolver = null,
      IReadOnlyList<StationDockCandidate>? dockVehicles = null,
      bool requireDockClampOnVehicle = true,
      bool isAdmin = false)
    {
      var sb = new StringBuilder(160);
      sb.Append("vehicles|")
        .Append(stationId ?? string.Empty).Append('|')
        .Append(networkOnly ? '1' : '0').Append('|')
        .Append(sortMode).Append('|')
        .Append(sortAscending ? '1' : '0').Append('|');

      var hasRailCars = allCars != null && allCars.Count > 0;
      var hasDockVehicles = dockVehicles != null && dockVehicles.Count > 0;

      if (!hasRailCars && !hasDockVehicles)
      {
        sb.Append("empty");
        return sb.ToString();
      }

      if (hasRailCars)
      {
        var visible = new List<RailCarState>(allCars!.Count);
        for (var i = 0; i < allCars.Count; i++)
        {
          var car = allCars[i];
          if (car == null) continue;
          var isConnected = connectedCarIds != null && connectedCarIds.Contains(car.CarId);
          if (networkOnly && !isConnected) continue;
          visible.Add(car);
        }

        visible.Sort((a, b) => string.CompareOrdinal(a.CarId, b.CarId));

        sb.Append('V').Append(visible.Count).Append(':');
        for (var i = 0; i < visible.Count; i++)
        {
          var car = visible[i];
          var isConnected = connectedCarIds != null && connectedCarIds.Contains(car.CarId);
          var canDock = canDockHereResolver != null && canDockHereResolver(car);
          sb.Append(car.CarId).Append('|')
            .Append(car.Name).Append('|')
            .Append((int)car.Status).Append('|')
            .Append(car.CurrentStationId).Append('|')
            .Append(isConnected ? '1' : '0').Append('|')
            .Append(canDock ? '1' : '0').Append(';');
        }
      }
      else
      {
        sb.Append("V0:");
      }

      if (hasDockVehicles)
      {
        var visibleDock = new List<StationDockCandidate>(dockVehicles!.Count);
        for (var i = 0; i < dockVehicles.Count; i++)
        {
          var candidate = dockVehicles[i];
          if (!StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(candidate, networkOnly, isAdmin)) continue;
          visibleDock.Add(candidate);
        }

        visibleDock.Sort((a, b) => string.CompareOrdinal(a.TargetId ?? string.Empty, b.TargetId ?? string.Empty));

        sb.Append("D").Append(visibleDock.Count).Append(':');
        for (var i = 0; i < visibleDock.Count; i++)
        {
          var candidate = visibleDock[i];
          var canDock = StationDockQueryCore.CanStationDockCandidate(candidate, requireDockClampOnVehicle);
          sb.Append(candidate.TargetId ?? string.Empty).Append('|')
            .Append(candidate.DisplayName ?? string.Empty).Append('|')
            .Append(candidate.VariantLabel ?? string.Empty).Append('|')
            .Append(candidate.StatusBadge ?? string.Empty).Append('|')
            .Append(candidate.IsDockedHere ? '1' : '0').Append('|')
            .Append(canDock ? '1' : '0').Append(';');
        }
      }

      return sb.ToString();
    }

    public static string FormatStationDockVehicleStatus(
      StationDockCandidate? candidate,
      bool richText = false,
      bool isAdmin = false)
    {
      if (candidate == null) return string.Empty;
      var isAdminDifferentChannel = !candidate.IsChannelCompatible && !candidate.IsDockedHere && isAdmin;
      var badge = isAdminDifferentChannel
        ? StationDockQueryCore.FormatAdminChannelMismatchBadge(candidate.DockChannels)
        : string.IsNullOrWhiteSpace(candidate.StatusBadge)
          ? (candidate.IsDockedHere ? "Docked Here" : candidate.IsInRange ? "In Range" : "Out of Range")
          : candidate.StatusBadge;
      if (!richText) return badge;

      var colorHex = candidate.IsDockedHere
        ? "#88FF88"
        : isAdminDifferentChannel || badge == "Needs Dock Clamp" || badge == "Occupied" || badge == "Fabricating" || badge == "Channel Mismatch"
          ? "#FFCC66"
          : candidate.IsInRange
            ? "#88DDFF"
            : badge.StartsWith("Out of Range", StringComparison.Ordinal)
              ? "#FF9966"
              : "#AAAAAA";
      return $"<color={colorHex}>{badge}</color>";
    }

    /// <summary>
    /// Structural fingerprint for the Station -> Vehicles -> Send Destination sub-panel.
    /// Deliberately excludes Eitr amounts and live vehicle distances so Eitr updates in-place.
    /// </summary>
    public static string ComputeStationSendPanelFingerprint(
      string? stationId,
      RailCarState? car,
      string? pendingDestinationId,
      IReadOnlyList<string>? reachableDestinationIds)
    {
      var sb = new StringBuilder(128);
      sb.Append("send|")
        .Append(stationId ?? string.Empty).Append('|')
        .Append(pendingDestinationId ?? string.Empty).Append('|');

      if (car == null)
      {
        sb.Append("missing");
        return sb.ToString();
      }

      sb.Append(car.CarId).Append('|')
        .Append(car.Name).Append('|')
        .Append((int)car.Status).Append('|')
        .Append(car.CurrentStationId).Append('|')
        .Append(HasActiveScheduleForOverride(car) ? '1' : '0').Append('|');

      if (reachableDestinationIds != null && reachableDestinationIds.Count > 0)
      {
        var sorted = new List<string>(reachableDestinationIds.Count);
        for (var i = 0; i < reachableDestinationIds.Count; i++)
        {
          if (!string.IsNullOrEmpty(reachableDestinationIds[i]))
          {
            sorted.Add(reachableDestinationIds[i]);
          }
        }

        sorted.Sort(StringComparer.Ordinal);
        for (var i = 0; i < sorted.Count; i++)
        {
          sb.Append(sorted[i]).Append(',');
        }
      }

      return sb.ToString();
    }

    /// <summary>
    /// Structural fingerprint for the Rail Vehicle Controller panel.
    /// Deliberately excludes live fuel/Eitr amounts so they update in-place without rebuilding buttons.
    /// </summary>
    public static string ComputeCarControllerFingerprint(
      RailCarState? car,
      int activeTabIndex,
      string? currentStationName,
      string? destinationStationId)
    {
      if (car == null) return $"car|missing|{activeTabIndex}";
      return string.Concat(
        "car|",
        activeTabIndex, "|",
        car.CarId, "|",
        car.Name, "|",
        (int)car.Status, "|",
        car.CurrentStationId, "|",
        currentStationName ?? string.Empty, "|",
        destinationStationId ?? string.Empty, "|",
        car.DisableDamageColliders ? "1" : "0", "|",
        (int)car.VerticalAlignMode, "|",
        car.YawSmoothingSeconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), "|",
        car.HeightOffset.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), "|",
        car.UseMinHeight ? "1" : "0", "|",
        car.MinHeight.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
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
      var reachable = new HashSet<string>(StringComparer.Ordinal);
      if (!string.IsNullOrEmpty(anchorStationId))
      {
        reachable = graph.GetReachableStations(anchorStationId);
      }
      else if (car != null &&
               graph.TryGetNearestLine(vehiclePosition, 50f, out var nearestLine, out _, out _) &&
               nearestLine != null)
      {
        reachable.Add(nearestLine.StationAId);
        reachable.Add(nearestLine.StationBId);
        foreach (var id in graph.GetReachableStations(nearestLine.StationAId))
        {
          reachable.Add(id);
        }

        foreach (var id in graph.GetReachableStations(nearestLine.StationBId))
        {
          reachable.Add(id);
        }
      }

      if (reachable.Count == 0) return result;
      if (car != null &&
          car.Status != RailCarStatus.Docked &&
          car.Status != RailCarStatus.EnteringDock &&
          !string.IsNullOrEmpty(car.CurrentStationId) &&
          graph.TryGetStation(car.CurrentStationId, out _))
      {
        reachable.Add(car.CurrentStationId);
      }

      foreach (var stationId in reachable)
      {
        if (car != null &&
            (car.Status == RailCarStatus.Docked || car.Status == RailCarStatus.EnteringDock) &&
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

    /// <summary>
    /// Explains why a Vehicle Station tab is in a degraded/read-only state when the station
    /// has not yet finished syncing with the server's authoritative RailNetworkGraph.
    /// Guarantees the HUD always renders tabs with actionable diagnostics instead of a blank screen.
    /// </summary>
    public static string FormatUnregisteredStationTabNotice(string? tabName, string? stationId, bool isClient)
    {
      var safeId = string.IsNullOrWhiteSpace(stationId) ? "unknown" : stationId!.Trim();
      var syncContext = isClient
        ? $"Waiting for server registration for station '{safeId}'. Use 'Retry Sync / Register Station' above if sync does not complete automatically."
        : $"Station '{safeId}' is not yet registered in the local server rail graph. Use 'Register Station' above to register it now.";

      var normalizedTab = string.IsNullOrWhiteSpace(tabName) ? "Overview" : tabName!.Trim();
      return normalizedTab switch
      {
        "Overview" => $"Station settings, dock offsets, and vehicle spawning are disabled until this station is registered on the server. {syncContext}",
        "Vehicles" => $"Current-network filtering and docking to this station are unavailable until this station is registered on the server. Switch to 'Network: All' below to inspect vehicles already synced from the server. {syncContext}",
        "Schedules" => $"Vehicle schedules anchored to this station cannot be edited until this station is registered on the server. {syncContext}",
        "Routes" => $"Routes and track connections for this station are unavailable until this station is registered on the server. {syncContext}",
        "Rail IDs" => $"Showing any Rail IDs already synced from the server relative to this station's local position. Editing assignments requires this station to finish syncing. {syncContext}",
        "Builder" => $"Fabrication builder tools remain accessible locally, but server-side station rail/power checks require station registration. {syncContext}",
        "Map" => $"Map pin naming and station-specific map metadata require server station registration. {syncContext}",
        _ => syncContext
      };
    }

    private static string? ResolveDestinationStationName(
      RailCarState car,
      RailNetworkGraph? graph)
    {
      if (graph == null) return null;

      var destId = RailMotionTimeline.GetDestinationStationId(car);
      if (string.IsNullOrEmpty(destId) &&
          !string.IsNullOrEmpty(car.ActiveLineId) &&
          !string.IsNullOrEmpty(car.CurrentStationId) &&
          graph.TryGetLine(car.ActiveLineId, out var line) &&
          line != null)
      {
        destId = line.GetOtherStationId(car.CurrentStationId);
      }

      if (string.IsNullOrEmpty(destId)) return null;
      return graph.TryGetStation(destId, out var station) && station != null && !string.IsNullOrWhiteSpace(station.Name)
        ? station.Name
        : null;
    }

    public static string FormatVehicleStationLinkStatus(
      RailCarState? car,
      string? currentStationId,
      RailNetworkGraph? graph)
    {
      if (car == null) return "Unknown";
      if (car.Status == RailCarStatus.Moving) return "Moving";
      if (car.Status == RailCarStatus.EnteringDock) return "Entering Dock";
      if (car.Status == RailCarStatus.ExitingDock) return "Exiting Dock";
      if (car.Status == RailCarStatus.Transitioning) return "Transitioning";
      if (car.Status == RailCarStatus.Stopped) return "Stopped";
      if (car.Status == RailCarStatus.OutOfFuel) return "Out of Fuel";
      if (car.Status == RailCarStatus.WaitingForPower) return "Waiting Power";

      if (string.IsNullOrEmpty(car.CurrentStationId))
      {
        return "Unlinked";
      }

      if (!string.IsNullOrEmpty(currentStationId) &&
          string.Equals(car.CurrentStationId, currentStationId, StringComparison.Ordinal))
      {
        return "Docked (Here)";
      }

      if (graph != null && graph.TryGetStation(car.CurrentStationId, out var dockedStation) && dockedStation != null)
      {
        return $"Docked ({dockedStation.Name})";
      }

      return "Docked (Unknown Station)";
    }

    public static string FormatVehicleDestinationStatus(
      RailCarState? car,
      string? currentStationId,
      RailNetworkGraph? graph)
    {
      if (car == null) return "Unknown";

      var destName = ResolveDestinationStationName(car, graph);
      if (car.Status == RailCarStatus.Moving)
        return destName != null ? $"Moving To ({destName})" : "Moving";
      if (car.Status == RailCarStatus.EnteringDock)
        return destName != null ? $"Entering Dock ({destName})" : "Entering Dock";
      if (car.Status == RailCarStatus.ExitingDock)
        return destName != null ? $"Exiting Dock ({destName})" : "Exiting Dock";
      if (car.Status == RailCarStatus.Transitioning)
        return destName != null ? $"Transitioning ({destName})" : "Transitioning";
      if (car.Status == RailCarStatus.Stopped)
        return destName != null ? $"Stopped ({destName})" : "Stopped";
      if (car.Status == RailCarStatus.OutOfFuel)
        return destName != null ? $"Out of Fuel ({destName})" : "Out of Fuel";
      if (car.Status == RailCarStatus.WaitingForPower)
        return destName != null ? $"Waiting Power ({destName})" : "Waiting Power";

      return FormatVehicleStationLinkStatus(car, currentStationId, graph);
    }

    public static string FormatVehicleScheduleSummary(RailCarState? car, bool richText = false)
    {
      string label;
      string colorHex;
      if (car?.Schedule == null || !car.Schedule.Enabled)
      {
        label = "Sched: Off";
        colorHex = "#9AA3B2";
      }
      else if (car.Schedule.ManualOverridePaused)
      {
        label = "Sched: Paused";
        colorHex = "#F0B860";
      }
      else if (car.Schedule.Stops == null || car.Schedule.Stops.Count == 0)
      {
        label = "Sched: No Stops";
        colorHex = "#D8B36A";
      }
      else
      {
        label = "Sched: Active";
        colorHex = "#8CE08C";
      }

      return richText ? $"<color={colorHex}>{label}</color>" : label;
    }

    public static string FormatVehicleTableStatus(
      RailCarState? car,
      string? currentStationId,
      RailNetworkGraph? graph,
      bool richText = false)
    {
      var primary = FormatVehicleDestinationStatus(car, currentStationId, graph);
      var schedule = FormatVehicleScheduleSummary(car, richText);
      return $"{primary}\n{schedule}";
    }

    public static bool CanConnectVehicleToStation(
      RailCarState? car,
      VehicleStationData? station,
      bool hasCarPosition,
      Vector3 carPosition,
      float maxDockingDistance,
      out string reason)
    {
      if (car == null || station == null)
      {
        reason = "Station or vehicle data unavailable.";
        return false;
      }

      if (car.Status == RailCarStatus.Moving)
      {
        reason = "Vehicle is currently moving.";
        return false;
      }

      if (car.Status == RailCarStatus.EnteringDock)
      {
        reason = "Vehicle is currently entering dock.";
        return false;
      }

      if (car.Status == RailCarStatus.ExitingDock)
      {
        reason = "Vehicle is currently exiting dock.";
        return false;
      }

      if (car.Status == RailCarStatus.Transitioning)
      {
        reason = "Vehicle is currently transitioning.";
        return false;
      }

      if (string.Equals(car.CurrentStationId, station.StationId, StringComparison.Ordinal))
      {
        reason = "Already docked at this station.";
        return false;
      }

      if (!hasCarPosition)
      {
        reason = "Vehicle position unavailable.";
        return false;
      }

      if (!RailCarMovementDriverCore.IsWithinDockingRange(carPosition, station.Position, maxDockingDistance))
      {
        var dist = Vector3.Distance(carPosition, station.Position);
        reason = $"Out of docking range ({dist:F0}m / {maxDockingDistance:F0}m max).";
        return false;
      }

      reason = string.Empty;
      return true;
    }

    public static bool CanResumeStoppedRoute(RailCarState? car)
    {
      if (car == null) return false;
      if (car.Status != RailCarStatus.Stopped && car.Status != RailCarStatus.OutOfFuel) return false;
      return !string.IsNullOrEmpty(car.ActiveLineId);
    }

    public static string FormatResumeRouteLabel(RailCarState? car, RailNetworkGraph? graph)
    {
      if (car == null) return "Resume Route";
      var destId = RailMotionTimeline.GetDestinationStationId(car);
      if (!string.IsNullOrEmpty(destId) && graph != null && graph.TryGetStation(destId, out var dest) && dest != null)
      {
        return $"Resume Route ({dest.Name})";
      }

      return "Resume Route";
    }

    public static string FormatStationPowerOverview(
      string? dedicatedPowerNetworkId,
      float dedicatedAvailableEitr,
      float dedicatedCapacityEitr,
      int connectedNetworkCount,
      float networkAvailableEitr,
      float networkCapacityEitr)
    {
      static float SafeNonNeg(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : Mathf.Max(0f, v);

      var dedAvail = SafeNonNeg(dedicatedAvailableEitr);
      var dedCap = SafeNonNeg(dedicatedCapacityEitr);
      var netAvail = SafeNonNeg(networkAvailableEitr);
      var netCap = SafeNonNeg(networkCapacityEitr);

      var dedicatedLine = !string.IsNullOrEmpty(dedicatedPowerNetworkId)
        ? (dedCap > 0f
          ? $"Dedicated Station Power ({dedicatedPowerNetworkId}): {dedAvail:F0}/{dedCap:F0} Eitr"
          : $"Dedicated Station Power ({dedicatedPowerNetworkId}): {dedAvail:F0} Eitr")
        : "Dedicated Station Power: Not Connected (0 Eitr)";

      var networkLine = connectedNetworkCount > 0
        ? (netCap > 0f
          ? $"Rail Network Storage ({connectedNetworkCount} net(s)): {netAvail:F0}/{netCap:F0} Eitr"
          : $"Rail Network Storage ({connectedNetworkCount} net(s)): {netAvail:F0} Eitr")
        : "Rail Network Storage: Not Connected (0 Eitr)";

      return $"{dedicatedLine}\n{networkLine}";
    }

    /// <summary>
    /// Builds all accessible destination station options for a rail vehicle, including its current station
    /// (which acts as a return option when mid-line, or a status row when docked there).
    /// </summary>
    public static List<RailVehicleDestinationOption> BuildVehicleDestinationOptions(
      RailNetworkSimulationCore? simulation,
      RailCarState? car,
      long currentTicks,
      float speed,
      float dwellSeconds,
      Vector3 vehiclePosition = default,
      float maxRecoveryDistance = 50f)
    {
      var options = new List<RailVehicleDestinationOption>();
      if (simulation == null || car == null)
        return options;

      var graph = simulation.Graph;
      var isMidLine = RailMotionTimeline.IsMidLine(car, currentTicks, out _);
      var candidateIds = new List<string>();
      var seen = new HashSet<string>(StringComparer.Ordinal);

      if (!string.IsNullOrEmpty(car.CurrentStationId) && seen.Add(car.CurrentStationId))
      {
        candidateIds.Add(car.CurrentStationId);
      }

      if (!string.IsNullOrEmpty(car.CurrentStationId))
      {
        var reachable = graph.GetReachableStations(car.CurrentStationId);
        foreach (var id in reachable)
        {
          if (seen.Add(id))
          {
            candidateIds.Add(id);
          }
        }
      }

      // If mid-line on a one-way or multi-branch line, also include stations reachable from the leg's destination endpoint.
      if (isMidLine && graph.TryGetLine(car.ActiveLineId, out var activeLine) && activeLine != null)
      {
        var legToId = car.Direction == RailTravelDirection.Forward ? activeLine.StationBId : activeLine.StationAId;
        if (!string.IsNullOrEmpty(legToId) && seen.Add(legToId))
        {
          candidateIds.Add(legToId);
        }

        foreach (var id in graph.GetReachableStations(legToId))
        {
          if (seen.Add(id))
          {
            candidateIds.Add(id);
          }
        }
      }
      else if (string.IsNullOrEmpty(car.CurrentStationId) &&
               !string.IsNullOrEmpty(car.ActiveLineId) &&
               graph.TryGetLine(car.ActiveLineId, out var recoveredLine) &&
               recoveredLine != null)
      {
        if (seen.Add(recoveredLine.StationAId)) candidateIds.Add(recoveredLine.StationAId);
        if (seen.Add(recoveredLine.StationBId)) candidateIds.Add(recoveredLine.StationBId);
        foreach (var id in graph.GetReachableStations(recoveredLine.StationAId))
        {
          if (seen.Add(id)) candidateIds.Add(id);
        }
        foreach (var id in graph.GetReachableStations(recoveredLine.StationBId))
        {
          if (seen.Add(id)) candidateIds.Add(id);
        }
      }

      if (candidateIds.Count == 0)
      {
        return BuildNearbyRecoveryDestinationOptions(
          simulation,
          car,
          vehiclePosition,
          maxRecoveryDistance,
          speed,
          dwellSeconds);
      }

      for (var i = 0; i < candidateIds.Count; i++)
      {
        var targetId = candidateIds[i];
        var routeNetworkId = car.SubscribedNetworkId;
        if (!string.IsNullOrEmpty(car.CurrentStationId))
        {
          if (!simulation.CanCarAccessStation(car, targetId)) continue;
        }
        else if (!string.IsNullOrEmpty(car.ActiveLineId) &&
                 graph.TryGetLine(car.ActiveLineId, out var lineForNetwork) &&
                 lineForNetwork != null &&
                 graph.TryGetStation(lineForNetwork.StationAId, out var routeStation) &&
                 routeStation != null)
        {
          routeNetworkId = routeStation.RailNetworkId;
          if (graph.TryGetStation(targetId, out var networkTarget) &&
              networkTarget != null &&
              !string.Equals(
                string.IsNullOrWhiteSpace(networkTarget.RailNetworkId) ? "default" : networkTarget.RailNetworkId,
                string.IsNullOrWhiteSpace(routeNetworkId) ? "default" : routeNetworkId,
                StringComparison.Ordinal))
          {
            continue;
          }
        }
        if (!graph.TryGetStation(targetId, out var target) || target == null) continue;

        var isCurrentStation = string.Equals(car.CurrentStationId, targetId, StringComparison.Ordinal);

        if (isMidLine)
        {
          if (!simulation.TryBuildMidLineItinerary(car, targetId, currentTicks, speed, dwellSeconds, out var midItin, out _))
            continue;

          var isReturn = isCurrentStation;
          var label = isReturn
            ? $"{target.Name} (Return, {midItin.TotalDistance:F0}m, ~{midItin.TotalEstimatedSeconds:F0}s)"
            : $"{target.Name} ({midItin.Legs.Count} hop, {midItin.TotalDistance:F0}m, ~{midItin.TotalEstimatedSeconds:F0}s)";

          options.Add(new RailVehicleDestinationOption(
            targetId,
            target.Name,
            isCurrentDockedStation: false,
            isReturnMidLine: isReturn,
            canDispatch: true,
            hopCount: midItin.Legs.Count,
            distanceMeters: midItin.TotalDistance,
            estimatedSeconds: midItin.TotalEstimatedSeconds,
            summaryLabel: label));
          continue;
        }

        if (isCurrentStation)
        {
          options.Add(new RailVehicleDestinationOption(
            targetId,
            target.Name,
            isCurrentDockedStation: true,
            isReturnMidLine: false,
            canDispatch: false,
            hopCount: 0,
            distanceMeters: 0f,
            estimatedSeconds: 0f,
            summaryLabel: $"{target.Name} (Current Station)"));
          continue;
        }

        var originStationId = car.CurrentStationId;
        if (string.IsNullOrEmpty(originStationId) &&
            !string.IsNullOrEmpty(car.ActiveLineId) &&
            graph.TryGetLine(car.ActiveLineId, out var activeOriginLine) &&
            activeOriginLine != null)
        {
          originStationId = car.Direction == RailTravelDirection.Forward
            ? activeOriginLine.StationAId
            : activeOriginLine.StationBId;
        }

        if (string.IsNullOrEmpty(originStationId)) continue;
        var itinerary = graph.FindShortestTimeItinerary(originStationId, targetId, speed, dwellSeconds);
        if (!itinerary.IsValid) continue;

        options.Add(new RailVehicleDestinationOption(
          targetId,
          target.Name,
          isCurrentDockedStation: false,
          isReturnMidLine: false,
          canDispatch: true,
          hopCount: itinerary.Legs.Count,
          distanceMeters: itinerary.TotalDistance,
          estimatedSeconds: itinerary.TotalEstimatedSeconds,
          summaryLabel: $"{target.Name} ({itinerary.Legs.Count} hop, {itinerary.TotalDistance:F0}m, ~{itinerary.TotalEstimatedSeconds:F0}s)"));
      }

      return options;
    }

    /// <summary>
    /// Builds destination stations reachable from the nearest existing rail route.
    /// Used only for orphaned/unlinked vehicles that are not currently docked to a station.
    /// </summary>
    public static List<RailVehicleDestinationOption> BuildNearbyRecoveryDestinationOptions(
      RailNetworkSimulationCore? simulation,
      RailCarState? car,
      Vector3 vehiclePosition,
      float maxRecoveryDistance,
      float speed,
      float dwellSeconds)
    {
      var options = new List<RailVehicleDestinationOption>();
      if (simulation == null || car == null || maxRecoveryDistance <= 0f)
        return options;

      var graph = simulation.Graph;
      if (!graph.TryGetNearestLine(
            vehiclePosition,
            maxRecoveryDistance,
            out var nearestLine,
            out var progressDistance,
            out var nearestDistance))
      {
        return options;
      }

      if (nearestLine == null ||
          !graph.TryGetStation(nearestLine.StationAId, out var stationA) ||
          stationA == null ||
          !graph.TryGetStation(nearestLine.StationBId, out var stationB) ||
          stationB == null)
      {
        return options;
      }

      var lineLength = nearestLine.CachedArcLength > 0.0001f
        ? nearestLine.CachedArcLength
        : RailSplineEvaluator.ComputeTotalLength(
          RailSplineEvaluator.BuildControlPoints(
            stationA.GetDockWorldPosition(),
            stationB.GetDockWorldPosition(),
            nearestLine.PylonTowers,
            RailTravelDirection.Forward),
          graph.SplineSubdivisions);
      var stationADistanceSq = (stationA.GetDockWorldPosition() - vehiclePosition).sqrMagnitude;
      var stationBDistanceSq = (stationB.GetDockWorldPosition() - vehiclePosition).sqrMagnitude;
      var originStationId = stationADistanceSq <= stationBDistanceSq
        ? nearestLine.StationAId
        : nearestLine.StationBId;

      var candidateIds = new List<string>();
      var seen = new HashSet<string>(StringComparer.Ordinal);
      if (seen.Add(nearestLine.StationAId)) candidateIds.Add(nearestLine.StationAId);
      if (seen.Add(nearestLine.StationBId)) candidateIds.Add(nearestLine.StationBId);
      foreach (var id in graph.GetReachableStations(nearestLine.StationAId))
      {
        if (seen.Add(id)) candidateIds.Add(id);
      }
      foreach (var id in graph.GetReachableStations(nearestLine.StationBId))
      {
        if (seen.Add(id)) candidateIds.Add(id);
      }

      var lineNetworkId = string.IsNullOrWhiteSpace(stationA.RailNetworkId)
        ? "default"
        : stationA.RailNetworkId;

      for (var i = 0; i < candidateIds.Count; i++)
      {
        var targetId = candidateIds[i];
        if (!graph.TryGetStation(targetId, out var target) ||
            target == null)
        {
          continue;
        }

        var targetNetworkId = string.IsNullOrWhiteSpace(target.RailNetworkId)
          ? "default"
          : target.RailNetworkId;
        if (!string.Equals(targetNetworkId, lineNetworkId, StringComparison.Ordinal))
        {
          continue;
        }

        var itinerary = graph.FindShortestTimeItinerary(originStationId, targetId, speed, dwellSeconds);
        if (!itinerary.IsValid)
        {
          continue;
        }

        var routeDistance = itinerary.TotalDistance;
        var recoveryDistance = Vector3.Distance(vehiclePosition, target.Position);
        var distanceMeters = routeDistance > 0f ? routeDistance : recoveryDistance;
        var estimatedSeconds = speed > 0f
          ? (distanceMeters / speed) + (itinerary.Legs.Count > 1 ? dwellSeconds * (itinerary.Legs.Count - 1) : 0f)
          : itinerary.TotalEstimatedSeconds;
        options.Add(new RailVehicleDestinationOption(
          targetId,
          target.Name,
          isCurrentDockedStation: false,
          isReturnMidLine: false,
          canDispatch: true,
          hopCount: itinerary.Legs.Count,
          distanceMeters: distanceMeters,
          estimatedSeconds: estimatedSeconds,
          summaryLabel: $"{target.Name} (Reconnect + {itinerary.Legs.Count} hop, {distanceMeters:F0}m, ~{estimatedSeconds:F0}s)"));
      }

      return options;
    }

    /// <summary>
    /// Builds the dispatchable destination options for the Station UI "Send vehicle to station" panel.
    /// Uses <see cref="BuildVehicleDestinationOptions"/> so mid-line stopped/moving vehicles include
    /// a return-to-departure-station option with live route distance and ETA from the vehicle's current position.
    /// </summary>
    public static List<RailVehicleDestinationOption> BuildStationSendDestinationOptions(
      RailNetworkSimulationCore? simulation,
      RailCarState? car,
      long currentTicks,
      float speed,
      float dwellSeconds,
      Vector3 vehiclePosition = default,
      float maxRecoveryDistance = 50f)
    {
      var allOptions = BuildVehicleDestinationOptions(
        simulation,
        car,
        currentTicks,
        speed,
        dwellSeconds,
        vehiclePosition,
        maxRecoveryDistance);
      var dispatchable = new List<RailVehicleDestinationOption>(allOptions.Count);
      for (var i = 0; i < allOptions.Count; i++)
      {
        if (allOptions[i].CanDispatch)
        {
          dispatchable.Add(allOptions[i]);
        }
      }

      return dispatchable;
    }

    /// <summary>
    /// Computes the set of clickable station IDs and whether the active station itself is selectable
    /// for the "Pick on Map" overlay in the Station UI send-vehicle flow.
    /// </summary>
    public static HashSet<string> BuildSendMapPickerAllowedStationIds(
      IReadOnlyList<RailVehicleDestinationOption>? options,
      string? sourceStationId,
      out bool allowPickingSourceStation)
    {
      var allowed = new HashSet<string>(StringComparer.Ordinal);
      if (options != null)
      {
        for (var i = 0; i < options.Count; i++)
        {
          var opt = options[i];
          if (opt.CanDispatch && !string.IsNullOrEmpty(opt.StationId))
          {
            allowed.Add(opt.StationId);
          }
        }
      }

      allowPickingSourceStation = !string.IsNullOrEmpty(sourceStationId) && allowed.Contains(sourceStationId!);
      return allowed;
    }
  }

  /// <summary>
  /// Tracks the last broadcast Eitr and wood-fuel telemetry per rail car so the server
  /// can push periodic snapshots to clients whenever live Eitr or fuel values change
  /// (e.g., during station charging or travel) without spamming identical snapshots when idle.
  /// </summary>
  public sealed class RailCarTelemetryTracker
  {
    private readonly struct CarTelemetrySnapshot
    {
      public readonly float OnboardEitr;
      public readonly float OnboardEitrCapacity;
      public readonly float OnboardStorageEitr;
      public readonly float OnboardStorageCapacity;
      public readonly float LocalWoodFuel;
      public readonly float LocalWoodCapacity;

      public CarTelemetrySnapshot(RailCarState car)
      {
        OnboardEitr = car.OnboardEitr;
        OnboardEitrCapacity = car.OnboardEitrCapacity;
        OnboardStorageEitr = car.OnboardStorageEitr;
        OnboardStorageCapacity = car.OnboardStorageCapacity;
        LocalWoodFuel = car.LocalWoodFuel;
        LocalWoodCapacity = car.LocalWoodCapacity;
      }
    }

    private readonly Dictionary<string, CarTelemetrySnapshot> _lastSent = new(StringComparer.Ordinal);

    public void Clear()
    {
      _lastSent.Clear();
    }

    public void RecordBroadcast(IEnumerable<RailCarState>? cars)
    {
      _lastSent.Clear();
      if (cars == null) return;

      foreach (var car in cars)
      {
        if (car == null || string.IsNullOrEmpty(car.CarId)) continue;
        _lastSent[car.CarId] = new CarTelemetrySnapshot(car);
      }
    }

    public bool HasSignificantChange(IEnumerable<RailCarState>? cars, float epsilon = 0.5f)
    {
      if (cars == null) return false;
      var safeEpsilon = Mathf.Max(0.01f, epsilon);
      var liveCount = 0;

      foreach (var car in cars)
      {
        if (car == null || string.IsNullOrEmpty(car.CarId)) continue;
        liveCount++;

        if (!_lastSent.TryGetValue(car.CarId, out var prev))
        {
          return true;
        }

        if (HasValueChanged(car.OnboardEitr, prev.OnboardEitr, safeEpsilon) ||
            HasValueChanged(car.OnboardEitrCapacity, prev.OnboardEitrCapacity, safeEpsilon) ||
            HasValueChanged(car.OnboardStorageEitr, prev.OnboardStorageEitr, safeEpsilon) ||
            HasValueChanged(car.OnboardStorageCapacity, prev.OnboardStorageCapacity, safeEpsilon) ||
            HasValueChanged(car.LocalWoodFuel, prev.LocalWoodFuel, safeEpsilon) ||
            HasValueChanged(car.LocalWoodCapacity, prev.LocalWoodCapacity, safeEpsilon))
        {
          return true;
        }
      }

      return liveCount != _lastSent.Count;
    }

    private static bool HasValueChanged(float current, float previous, float epsilon)
    {
      var clampedCurrent = Mathf.Max(0f, current);
      var clampedPrevious = Mathf.Max(0f, previous);
      if (Mathf.Abs(clampedCurrent - clampedPrevious) >= epsilon) return true;
      return Mathf.RoundToInt(clampedCurrent) != Mathf.RoundToInt(clampedPrevious);
    }
  }
}
