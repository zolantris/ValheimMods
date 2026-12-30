// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

#nullable enable
namespace ValheimVehicles.SharedScripts.Docking
{
  /// <summary>
  /// Pure C# 9.0 proximity query, eligibility evaluator, and HUD prompt formatter
  /// for unified vehicle docking.
  /// </summary>
  public static class StationDockQueryCore
  {
    /// <summary>
    /// Evaluates current vehicle docking state against nearby candidates to determine
    /// what the HUD prompt should display and whether the dock hotkey can trigger.
    /// </summary>
    public static StationDockHudQueryResult EvaluateHudAvailability(
      bool isDockingEnabled,
      bool isOnValidVehicle,
      bool isRailVehicle,
      StationDockPhase currentPhase,
      string? dockedTargetName,
      bool hasParentDockedChildren,
      int dockedChildCount,
      bool requireDockClampOnVehicle,
      bool vehicleHasDockClamp,
      IReadOnlyList<StationDockCandidate>? candidates)
    {
      var result = new StationDockHudQueryResult
      {
        Availability = StationDockAvailability.OutOfRange
      };

      if (!isDockingEnabled || !isOnValidVehicle)
      {
        return result;
      }

      var safeDockedName = string.IsNullOrWhiteSpace(dockedTargetName) ? "Dock" : dockedTargetName!.Trim();

      if (currentPhase == StationDockPhase.StagingToEntry || currentPhase == StationDockPhase.Rotating)
      {
        result.Availability = StationDockAvailability.Rotating;
        result.TargetName = safeDockedName;
        result.CanTriggerHotkey = true;
        result.IsUndockAction = true;
        return result;
      }

      if (currentPhase == StationDockPhase.Translating)
      {
        result.Availability = StationDockAvailability.Translating;
        result.TargetName = safeDockedName;
        result.CanTriggerHotkey = true;
        result.IsUndockAction = true;
        return result;
      }

      if (currentPhase == StationDockPhase.ExitingDock)
      {
        result.Availability = StationDockAvailability.Translating;
        result.TargetName = safeDockedName;
        result.CanTriggerHotkey = false;
        result.IsUndockAction = false;
        return result;
      }

      if (currentPhase == StationDockPhase.Docked)
      {
        result.Availability = StationDockAvailability.Docked;
        result.TargetName = safeDockedName;
        result.CanTriggerHotkey = true;
        result.IsUndockAction = true;
        return result;
      }

      // Rail vehicles are Parent-only: they never dock as a Child, but if they are towing
      // docked Children, allow releasing docked vehicles via the hotkey.
      if (isRailVehicle)
      {
        if (hasParentDockedChildren && dockedChildCount > 0)
        {
          result.Availability = StationDockAvailability.Docked;
          result.TargetName = dockedChildCount == 1
            ? "1 towed vehicle"
            : $"{dockedChildCount} towed vehicles";
          result.CanTriggerHotkey = true;
          result.IsUndockAction = true;
        }
        else
        {
          result.Availability = StationDockAvailability.Incompatible;
        }

        return result;
      }

      if (candidates == null || candidates.Count == 0)
      {
        return result;
      }

      // Pick nearest in-range candidate, preferring stations over vehicles if distances tie,
      // and preferring available targets over occupied/fabricating ones.
      StationDockCandidate? bestAvailable = null;
      StationDockCandidate? bestBlocked = null;

      for (var i = 0; i < candidates.Count; i++)
      {
        var candidate = candidates[i];
        if (candidate == null || !candidate.IsInRange) continue;
        if (!StationDockAlignmentCore.IsFinite(candidate.DistanceMeters)) continue;

        var isBlocked = candidate.IsOccupied || candidate.IsFabricating || !candidate.IsChannelCompatible;
        if (!isBlocked)
        {
          if (IsBetterCandidate(candidate, bestAvailable))
          {
            bestAvailable = candidate;
          }
        }
        else if (IsBetterCandidate(candidate, bestBlocked))
        {
          bestBlocked = candidate;
        }
      }

      if (bestAvailable != null)
      {
        result.NearestCandidate = bestAvailable;
        result.TargetName = string.IsNullOrWhiteSpace(bestAvailable.DisplayName)
          ? bestAvailable.TargetId
          : bestAvailable.DisplayName;
        result.DistanceMeters = Mathf.Max(0f, bestAvailable.DistanceMeters);

        if (requireDockClampOnVehicle && !vehicleHasDockClamp)
        {
          result.Availability = StationDockAvailability.MissingClamp;
          result.CanTriggerHotkey = false;
          return result;
        }

        if (bestAvailable.TargetKind == StationDockTargetKind.Vehicle &&
            requireDockClampOnVehicle &&
            !bestAvailable.HasDockClamp)
        {
          result.Availability = StationDockAvailability.MissingClamp;
          result.CanTriggerHotkey = false;
          return result;
        }

        result.Availability = StationDockAvailability.Available;
        result.CanTriggerHotkey = true;
        result.IsUndockAction = false;
        return result;
      }

      if (bestBlocked != null)
      {
        result.NearestCandidate = bestBlocked;
        result.TargetName = string.IsNullOrWhiteSpace(bestBlocked.DisplayName)
          ? bestBlocked.TargetId
          : bestBlocked.DisplayName;
        result.DistanceMeters = Mathf.Max(0f, bestBlocked.DistanceMeters);
        result.Availability = !bestBlocked.IsChannelCompatible
          ? StationDockAvailability.ChannelMismatch
          : bestBlocked.IsFabricating
            ? StationDockAvailability.Fabricating
            : StationDockAvailability.Occupied;
        result.CanTriggerHotkey = false;
      }

      return result;
    }

    /// <summary>
    /// Formats a localized user-facing HUD prompt line for the evaluated docking availability.
    /// Returns an empty string when the prompt should be hidden.
    /// </summary>
    public static string FormatHudPromptText(
      StationDockHudQueryResult? query,
      string keyBadge,
      string? dockAtFormat = null,
      string? aligningFormat = null,
      string? dockingFormat = null,
      string? dockedUndockFormat = null,
      string? missingClampFormat = null,
      string? occupiedFormat = null,
      string? fabricatingFormat = null,
      string? channelMismatchFormat = null)
    {
      if (query == null)
      {
        return string.Empty;
      }

      var badge = string.IsNullOrWhiteSpace(keyBadge) ? "Space" : keyBadge.Trim();
      var name = string.IsNullOrWhiteSpace(query.TargetName) ? "Station" : query.TargetName.Trim();
      var distText = Mathf.RoundToInt(Mathf.Max(0f, query.DistanceMeters)).ToString(CultureInfo.InvariantCulture);

      switch (query.Availability)
      {
        case StationDockAvailability.Available:
          return SafeFormat(
            string.IsNullOrWhiteSpace(dockAtFormat) ? "[{0}] Dock at {1} ({2}m)" : dockAtFormat!,
            badge,
            name,
            distText);

        case StationDockAvailability.Rotating:
          return SafeFormat(
            string.IsNullOrWhiteSpace(aligningFormat) ? "Aligning to {0}... ([{1}] Cancel)" : aligningFormat!,
            name,
            badge);

        case StationDockAvailability.Translating:
          return SafeFormat(
            string.IsNullOrWhiteSpace(dockingFormat) ? "Docking at {0}... ([{1}] Cancel)" : dockingFormat!,
            name,
            badge);

        case StationDockAvailability.Docked:
          return SafeFormat(
            string.IsNullOrWhiteSpace(dockedUndockFormat) ? "Docked at {0} — [{1}] Undock" : dockedUndockFormat!,
            name,
            badge);

        case StationDockAvailability.MissingClamp:
          return SafeFormat(
            string.IsNullOrWhiteSpace(missingClampFormat) ? "{0} ({1}m) — Place a Dock Clamp to dock" : missingClampFormat!,
            name,
            distText);

        case StationDockAvailability.Occupied:
          return SafeFormat(
            string.IsNullOrWhiteSpace(occupiedFormat) ? "{0} — Dock Occupied" : occupiedFormat!,
            name);

        case StationDockAvailability.Fabricating:
          return SafeFormat(
            string.IsNullOrWhiteSpace(fabricatingFormat) ? "{0} — Fabrication In Progress" : fabricatingFormat!,
            name);

        case StationDockAvailability.ChannelMismatch:
          return SafeFormat(
            string.IsNullOrWhiteSpace(channelMismatchFormat) ? "{0} — Docking Channel Mismatch" : channelMismatchFormat!,
            name);

        default:
          return string.Empty;
      }
    }

    /// <summary>
    /// Formats the station-facing status badge for a non-rail vehicle relative to a Vehicle Station.
    /// </summary>
    public static string FormatStationVehicleStatusBadge(
      bool isDockedHere,
      StationDockPhase currentPhase,
      bool isDockedElsewhere,
      bool requireDockClampOnVehicle,
      bool hasDockClamp,
      bool isFabricating,
      bool isOccupied,
      bool isInRange,
      bool isChannelCompatible = true,
      float distanceMeters = float.NaN,
      float maxRangeMeters = float.NaN)
    {
      if (isDockedHere) return "Docked Here";
      if (currentPhase == StationDockPhase.StagingToEntry || currentPhase == StationDockPhase.Rotating) return "Aligning";
      if (currentPhase == StationDockPhase.Translating) return "Docking";
      if (currentPhase == StationDockPhase.ExitingDock) return "Exiting Dock";
      if (isDockedElsewhere) return "Docked Elsewhere";
      if (!isChannelCompatible) return "Channel Mismatch";
      if (requireDockClampOnVehicle && !hasDockClamp) return "Needs Dock Clamp";
      if (isFabricating) return "Fabricating";
      if (isOccupied) return "Occupied";
      if (isInRange) return "In Range";
      return FormatOutOfRangeBadge(distanceMeters, maxRangeMeters);
    }

    public static string FormatOutOfRangeBadge(float distanceMeters, float maxRangeMeters)
    {
      if (StationDockAlignmentCore.IsFinite(distanceMeters) &&
          StationDockAlignmentCore.IsFinite(maxRangeMeters) &&
          maxRangeMeters > 0f)
      {
        var roundedDist = Mathf.RoundToInt(Mathf.Max(0f, distanceMeters));
        var roundedMax = Mathf.RoundToInt(maxRangeMeters);
        var moveCloser = Mathf.Max(1, Mathf.CeilToInt(distanceMeters - maxRangeMeters));
        return string.Format(
          CultureInfo.InvariantCulture,
          "Out of Range ({0}m / {1}m — {2}m closer)",
          roundedDist,
          roundedMax,
          moveCloser);
      }

      return "Out of Range";
    }

    public static string FormatAdminChannelMismatchBadge(string? dockChannels)
    {
      return string.IsNullOrWhiteSpace(dockChannels)
        ? "[Admin Only] Different Dock Channel"
        : "[Admin Only] Different Dock Channel (" + dockChannels!.Trim() + ")";
    }

    /// <summary>
    /// Returns true when a non-rail vehicle candidate is eligible to dock at a Vehicle Station right now.
    /// </summary>
    public static bool CanStationDockCandidate(
      StationDockCandidate? candidate,
      bool requireDockClampOnVehicle)
    {
      if (candidate == null) return false;
      if (candidate.TargetKind != StationDockTargetKind.Vehicle) return false;
      if (candidate.IsRailVehicle) return false;
      if (candidate.IsDockedHere) return false;
      if (!candidate.IsInRange) return false;
      if (candidate.IsOccupied || candidate.IsFabricating) return false;
      if (!candidate.IsChannelCompatible) return false;
      if (requireDockClampOnVehicle && !candidate.HasDockClamp) return false;
      return true;
    }

    /// <summary>
    /// Determines whether a non-rail vehicle should be visible in the Vehicle Station table:
    /// - Vehicles on a different dock channel (not docked here) are hidden for non-admins in both
    ///   "Current" and "All" modes (PvP privacy), and visible only to admins in "All" mode.
    /// - Channel-compatible vehicles are shown in "Current" mode when docked, in range, or within
    ///   <see cref="StationDockConstants.DefaultStationVehicleDiscoveryRangeMeters"/>.
    /// </summary>
    public static bool IsStationVehicleVisibleInCurrentScope(
      StationDockCandidate? candidate,
      bool currentScopeOnly,
      bool isAdmin = false)
    {
      if (candidate == null) return false;
      if (!candidate.IsChannelCompatible && !candidate.IsDockedHere)
      {
        return !currentScopeOnly && isAdmin;
      }

      if (!currentScopeOnly || candidate.IsInRange || candidate.IsDockedHere) return true;
      return StationDockAlignmentCore.IsFinite(candidate.DistanceMeters) &&
             candidate.DistanceMeters <= StationDockConstants.DefaultStationVehicleDiscoveryRangeMeters;
    }

    private static bool IsBetterCandidate(StationDockCandidate candidate, StationDockCandidate? currentBest)
    {
      if (currentBest == null) return true;

      var diff = candidate.DistanceMeters - currentBest.DistanceMeters;
      if (Mathf.Abs(diff) > 0.05f)
      {
        return diff < 0f;
      }

      // Tie-break: prefer Vehicle Stations over Vehicles, then lexicographic ID for determinism.
      if (candidate.TargetKind != currentBest.TargetKind)
      {
        return candidate.TargetKind == StationDockTargetKind.Station;
      }

      return string.Compare(candidate.TargetId, currentBest.TargetId, StringComparison.Ordinal) < 0;
    }

    private static string SafeFormat(string format, params object[] args)
    {
      try
      {
        return string.Format(CultureInfo.InvariantCulture, format, args);
      }
      catch (FormatException)
      {
        return format;
      }
    }
  }
}
