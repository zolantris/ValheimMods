using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.UI;

public enum SwivelPanelTab
{
  Connection,
  Config
}

public enum SwivelConfigUnavailableReason
{
  None,
  NoMechanismContext,
  NoSwivelSelected,
  SwivelUnavailable
}

public readonly struct SwivelConnectionOption
{
  public int PersistentId { get; }
  public float DistanceMeters { get; }
  public string DisplayLabel { get; }
  public bool IsSelected { get; }

  public SwivelConnectionOption(
    int persistentId,
    float distanceMeters,
    string displayLabel,
    bool isSelected)
  {
    PersistentId = persistentId;
    DistanceMeters = distanceMeters;
    DisplayLabel = displayLabel;
    IsSelected = isSelected;
  }
}

public sealed class SwivelPanelState
{
  public const float DefaultPanelWidth = 980f;
  public const float DefaultPanelHeight = 760f;
  public const float ReferenceCanvasWidth = 1920f;
  public const float ReferenceCanvasHeight = 1080f;

  public SwivelPanelTab ActiveTab { get; private set; } = SwivelPanelTab.Connection;
  public bool HasUnsavedConnectionChanges { get; private set; }
  public bool HasUnsavedConfigChanges { get; private set; }
  public string StatusMessage { get; private set; } = string.Empty;
  public bool StatusIsError { get; private set; }

  public void Open(SwivelPanelTab tab)
  {
    ActiveTab = tab;
    HasUnsavedConnectionChanges = false;
    HasUnsavedConfigChanges = false;
    StatusMessage = string.Empty;
    StatusIsError = false;
  }

  public void SelectTab(SwivelPanelTab tab)
  {
    ActiveTab = tab;
  }

  public void MarkConnectionEdited()
  {
    HasUnsavedConnectionChanges = true;
  }

  public void MarkConnectionSaved()
  {
    HasUnsavedConnectionChanges = false;
  }

  public void MarkConfigEdited()
  {
    HasUnsavedConfigChanges = true;
  }

  public void MarkConfigSaved()
  {
    HasUnsavedConfigChanges = false;
  }

  public void SetStatus(string? message, bool isError)
  {
    StatusMessage = message ?? string.Empty;
    StatusIsError = isError && !string.IsNullOrEmpty(StatusMessage);
  }

  public static SwivelConfigUnavailableReason GetConfigUnavailableReason(
    bool hasMechanismContext,
    int selectedSwivelId,
    bool hasResolvedSwivel)
  {
    if (!hasResolvedSwivel && selectedSwivelId != 0)
    {
      return SwivelConfigUnavailableReason.SwivelUnavailable;
    }

    if (!hasResolvedSwivel)
    {
      return hasMechanismContext
        ? SwivelConfigUnavailableReason.NoSwivelSelected
        : SwivelConfigUnavailableReason.NoMechanismContext;
    }

    return SwivelConfigUnavailableReason.None;
  }

  public static bool UsesSwivelConnection(MechanismAction action)
  {
    return action == MechanismAction.SwivelActivateMode ||
           action == MechanismAction.SwivelEditMode;
  }

  public static float GetAxisValue(Vector3 value, int axis)
  {
    return axis switch
    {
      0 => value.x,
      1 => value.y,
      _ => value.z
    };
  }

  public static Vector3 SetAxisValue(Vector3 value, int axis, float component)
  {
    if (axis == 0) value.x = component;
    else if (axis == 1) value.y = component;
    else value.z = component;
    return value;
  }

  public static HingeAxis ToggleHingeAxis(HingeAxis current, HingeAxis axis)
  {
    return current ^ axis;
  }

  public static float NormalizeSliderValue(float value, float min, float max, float step = 0.5f)
  {
    var safeMin = IsFinite(min) ? min : 0f;
    var safeMax = IsFinite(max) && max >= safeMin ? max : safeMin;
    if (!IsFinite(value))
    {
      return safeMin;
    }

    var clamped = Mathf.Clamp(value, safeMin, safeMax);
    if (IsFinite(step) && step > 0f)
    {
      clamped = Mathf.Round(clamped / step) * step;
      clamped = Mathf.Clamp(clamped, safeMin, safeMax);
    }

    return clamped;
  }

  public static Vector2 ClampPanelAnchoredPosition(
    Vector2 anchoredPosition,
    Vector2 rectSize,
    Vector2 sizeDelta,
    Vector2 parentRectSize,
    float fallbackParentWidth = ReferenceCanvasWidth,
    float fallbackParentHeight = ReferenceCanvasHeight,
    float margin = 8f)
  {
    var effectivePanelSize = new Vector2(
      IsPositiveFinite(rectSize.x) ? rectSize.x : (IsPositiveFinite(sizeDelta.x) ? sizeDelta.x : DefaultPanelWidth),
      IsPositiveFinite(rectSize.y) ? rectSize.y : (IsPositiveFinite(sizeDelta.y) ? sizeDelta.y : DefaultPanelHeight));

    var effectiveParentSize = new Vector2(
      IsPositiveFinite(parentRectSize.x) ? parentRectSize.x : fallbackParentWidth,
      IsPositiveFinite(parentRectSize.y) ? parentRectSize.y : fallbackParentHeight);

    return PanelResizeMath.ClampAnchoredPositionToParent(
      anchoredPosition,
      effectivePanelSize,
      effectiveParentSize,
      margin);
  }

  public static bool CanCloseOnEscape(int currentFrame, int openedFrame, bool consoleVisible)
  {
    return currentFrame != openedFrame && !consoleVisible;
  }

  public static string FormatSwivelRowLabel(int persistentId, float distanceMeters, bool isSelected)
  {
    var safeDistance = IsFinite(distanceMeters) && distanceMeters >= 0f ? distanceMeters : 0f;
    var baseLabel = $"{safeDistance.ToString("0.0", CultureInfo.InvariantCulture)}m · Swivel #{persistentId}";
    return isSelected ? $"[SELECTED] {baseLabel}" : baseLabel;
  }

  public static List<SwivelConnectionOption> FilterAndSortSwivelOptions(
    IReadOnlyList<SwivelConnectionOption>? options,
    GuiListState? listState)
  {
    if (options == null || options.Count == 0)
    {
      return new List<SwivelConnectionOption>();
    }

    var query = listState?.SearchQuery ?? string.Empty;
    var ascending = listState?.SortAscending ?? true;

    var filtered = GuiListFilterCore.FilterAndSort(
      options,
      query,
      option => new[]
      {
        option.PersistentId.ToString(CultureInfo.InvariantCulture),
        option.DisplayLabel,
        $"{option.DistanceMeters.ToString("0.0", CultureInfo.InvariantCulture)}m"
      },
      option => IsFinite(option.DistanceMeters) ? option.DistanceMeters : float.MaxValue,
      sortByDistance: true,
      ascending: ascending);

    filtered.Sort((left, right) =>
    {
      var leftDist = IsFinite(left.DistanceMeters) ? left.DistanceMeters : float.MaxValue;
      var rightDist = IsFinite(right.DistanceMeters) ? right.DistanceMeters : float.MaxValue;
      var distCompare = leftDist.CompareTo(rightDist);
      if (distCompare != 0)
      {
        return ascending ? distCompare : -distCompare;
      }

      return left.PersistentId.CompareTo(right.PersistentId);
    });

    return filtered;
  }

  public static string FormatConnectionSavedStatus(
    MechanismAction action,
    int targetSwivelId,
    bool isDebugBuild,
    string? savedLabel = null)
  {
    var prefix = string.IsNullOrWhiteSpace(savedLabel) ? "Saved" : savedLabel!.Trim();
    return isDebugBuild
      ? $"{prefix} (action={action}, swivelId={targetSwivelId})"
      : prefix;
  }

  public static string FormatConfigSavedStatus(
    SwivelMode mode,
    float interpolationSpeed,
    HingeAxis hingeAxes,
    Vector3 maxEuler,
    Vector3 movementOffset,
    bool isDebugBuild,
    string? savedLabel = null)
  {
    var prefix = string.IsNullOrWhiteSpace(savedLabel) ? "Saved" : savedLabel!.Trim();
    if (!isDebugBuild)
    {
      return prefix;
    }

    var inv = CultureInfo.InvariantCulture;
    return string.Format(
      inv,
      "{0} (mode={1}, speed={2:0.#}, axes={3}, euler={4:0.#}/{5:0.#}/{6:0.#}, offset={7:0.#}/{8:0.#}/{9:0.#})",
      prefix,
      mode,
      interpolationSpeed,
      hingeAxes,
      maxEuler.x,
      maxEuler.y,
      maxEuler.z,
      movementOffset.x,
      movementOffset.y,
      movementOffset.z);
  }

  public static string FormatErrorStatus(string? errorPrefix, string? reason)
  {
    var prefix = string.IsNullOrWhiteSpace(errorPrefix) ? "Error" : errorPrefix!.Trim();
    var detail = string.IsNullOrWhiteSpace(reason) ? "Unknown error" : reason!.Trim();
    return $"{prefix}: {detail}";
  }

  private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
  private static bool IsPositiveFinite(float v) => IsFinite(v) && v > 0f;
}
