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
  }
}
