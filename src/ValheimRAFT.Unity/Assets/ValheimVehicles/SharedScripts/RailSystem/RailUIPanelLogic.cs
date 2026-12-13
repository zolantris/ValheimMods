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
  }
}
