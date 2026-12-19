using System;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

/// <summary>
/// Controls how a placed water mask behaves when not in collider edit mode.
/// </summary>
public enum WaterZoneMode
{
  /// <summary>
  /// Hides the water surface visually with the depth mask shader and creates a dry underwater zone.
  /// </summary>
  HideWater = 0,

  /// <summary>
  /// Keeps the water surface visually rendered while still creating a dry underwater zone.
  /// </summary>
  WaterZoneOnly = 1
}

/// <summary>
/// Pure state, visual, and UX formatting logic for water mask edit mode and the WaterZone editor GUI.
/// </summary>
public static class WaterZoneEditModeCore
{
  public const string HideWaterLabel = "Hide Water + Water Zone";
  public const string WaterZoneOnlyLabel = "Water Zone Only";

  public const string HideWaterDescription =
    "Hides the water surface visually using the depth mask shader and creates a dry zone where characters can walk underwater without swimming.";

  public const string WaterZoneOnlyDescription =
    "Keeps the water surface visually rendered, while still creating a dry zone where characters can walk underwater without swimming.";

  public static WaterZoneMode NormalizeMode(int rawValue)
  {
    return rawValue == (int)WaterZoneMode.WaterZoneOnly
      ? WaterZoneMode.WaterZoneOnly
      : WaterZoneMode.HideWater;
  }

  public static WaterZoneMode ToggleMode(WaterZoneMode current)
  {
    return current == WaterZoneMode.HideWater
      ? WaterZoneMode.WaterZoneOnly
      : WaterZoneMode.HideWater;
  }

  public static string GetModeLabel(WaterZoneMode mode)
  {
    return mode switch
    {
      WaterZoneMode.WaterZoneOnly => WaterZoneOnlyLabel,
      _ => HideWaterLabel
    };
  }

  public static string GetModeDescription(WaterZoneMode mode)
  {
    return mode switch
    {
      WaterZoneMode.WaterZoneOnly => WaterZoneOnlyDescription,
      _ => HideWaterDescription
    };
  }

  /// <summary>
  /// Determines whether the water mask's MeshRenderer should be enabled.
  /// In edit mode it is always shown with the debug material so players can see and interact with it.
  /// Outside edit mode it is only rendered in <see cref="WaterZoneMode.HideWater"/> mode.
  /// </summary>
  public static bool ShouldRenderWaterMaskMesh(WaterZoneMode mode, bool isEditMode)
  {
    if (isEditMode)
    {
      return true;
    }

    return mode == WaterZoneMode.HideWater;
  }

  /// <summary>
  /// Combines manual edit-mode toggle state with automatic hammer-tool visibility.
  /// </summary>
  public static bool ResolveEffectiveEditMode(bool isManualEditMode, bool isHammerAutoEditMode)
  {
    return isManualEditMode || isHammerAutoEditMode;
  }

  /// <summary>
  /// Utility toggle prefabs that must remain placeable/removable even when a vehicle's build mode is Disabled.
  /// </summary>
  public static bool ShouldBypassBuildModeRestriction(string? prefabName)
  {
    if (string.IsNullOrEmpty(prefabName))
    {
      return false;
    }

    return prefabName!.StartsWith(PrefabNames.CustomWaterFloatation, StringComparison.Ordinal) ||
           prefabName.StartsWith(PrefabNames.BuildModeToggle, StringComparison.Ordinal) ||
           prefabName.StartsWith(PrefabNames.WaterMaskEditModeToggle, StringComparison.Ordinal);
  }

  public const string VehicleHammerSharedName = "$valheim_vehicles_hammer_name";

  /// <summary>
  /// Matches the Vehicle Hammer regardless of whether Jotunn localized <c>m_shared.m_name</c>
  /// or the prefab name is inspected.
  /// </summary>
  public static bool IsVehicleHammerItem(string? sharedName, string? dropPrefabName)
  {
    if (!string.IsNullOrEmpty(sharedName))
    {
      if (string.Equals(sharedName, VehicleHammerSharedName, StringComparison.Ordinal) ||
          sharedName!.StartsWith(PrefabNames.VehicleHammer, StringComparison.Ordinal))
      {
        return true;
      }
    }

    if (!string.IsNullOrEmpty(dropPrefabName) &&
        dropPrefabName!.StartsWith(PrefabNames.VehicleHammer, StringComparison.Ordinal))
    {
      return true;
    }

    return false;
  }

  /// <summary>
  /// Formats persistent Hoverable-style reticle text for water mask creation while holding the Vehicle Hammer.
  /// </summary>
  public static string FormatWaterMeshHoverPrompt(
    int activePointCount,
    int requiredPointCount,
    string useKeyDisplay,
    bool isTargetingExistingMask)
  {
    var safeKey = string.IsNullOrWhiteSpace(useKeyDisplay) ? "[E]" : useKeyDisplay;
    var safeCount = Math.Max(0, activePointCount);
    var safeRequired = Math.Max(1, requiredPointCount);

    if (safeCount >= safeRequired)
    {
      var actionText = isTargetingExistingMask
        ? $"{safeKey} Replace looked-at water mask"
        : $"{safeKey} Create water mask";
      return $"Water Mask Creator ({safeCount}/{safeRequired}) - Ready\n{actionText}\n[<color=yellow><b>Shift</b></color>]+{safeKey} Delete all points";
    }

    var remaining = safeRequired - safeCount;
    var pointWord = remaining == 1 ? "point" : "points";
    if (safeCount == 0)
    {
      return $"Water Mask Creator (0/{safeRequired})\nPlace {remaining} {pointWord} to create a water mask";
    }

    return $"Water Mask Creator ({safeCount}/{safeRequired})\nPlace {remaining} more {pointWord} to create a water mask\n[<color=yellow><b>Shift</b></color>]+{safeKey} Delete all points";
  }

  public static string FormatSavedToast(WaterZoneMode mode, bool isDebugBuild)
  {
    return isDebugBuild ? $"Saved (mode={mode})" : "Saved";
  }

  public static string FormatErrorToast(string reason)
  {
    var cleanReason = string.IsNullOrWhiteSpace(reason) ? "Unknown error" : reason.Trim();
    return $"Error: {cleanReason}";
  }

  /// <summary>
  /// Returns true when <paramref name="closestPoint"/> (from <c>Collider.ClosestPoint</c>)
  /// is within <paramref name="tolerance"/> of <paramref name="samplePoint"/>, indicating the
  /// character is still inside or touching the convex/box trigger volume.
  /// </summary>
  public static bool IsPointWithinZoneTolerance(
    UnityEngine.Vector3 samplePoint,
    UnityEngine.Vector3 closestPoint,
    float tolerance = 0.6f)
  {
    var clampedTolerance = tolerance < 0f ? 0f : tolerance;
    return (closestPoint - samplePoint).sqrMagnitude <= clampedTolerance * clampedTolerance;
  }
}
