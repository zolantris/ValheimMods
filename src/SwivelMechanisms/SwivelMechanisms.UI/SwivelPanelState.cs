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
  public bool IsConnected => IsSelected;
  public string SwivelName { get; }
  public MechanismSwivelTargetMode TargetMode { get; }

  public SwivelConnectionOption(
    int persistentId,
    float distanceMeters,
    string displayLabel,
    bool isSelected,
    string? swivelName = null,
    MechanismSwivelTargetMode targetMode = MechanismSwivelTargetMode.StartToEnd)
  {
    PersistentId = persistentId;
    DistanceMeters = distanceMeters;
    DisplayLabel = displayLabel;
    IsSelected = isSelected;
    SwivelName = SwivelPoseCore.NormalizeSwivelName(swivelName);
    TargetMode = MechanismSwivelTriggerCore.NormalizeTargetMode(targetMode);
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
  public bool IsPositionSettingsExpanded { get; private set; }
  public bool IsRotationSettingsExpanded { get; private set; }
  public string StatusMessage { get; private set; } = string.Empty;
  public bool StatusIsError { get; private set; }

  public void Open(SwivelPanelTab tab)
  {
    ActiveTab = tab;
    HasUnsavedConnectionChanges = false;
    HasUnsavedConfigChanges = false;
    IsPositionSettingsExpanded = false;
    IsRotationSettingsExpanded = false;
    StatusMessage = string.Empty;
    StatusIsError = false;
  }

  public void TogglePositionSettingsExpanded()
  {
    IsPositionSettingsExpanded = !IsPositionSettingsExpanded;
  }

  public void ToggleRotationSettingsExpanded()
  {
    IsRotationSettingsExpanded = !IsRotationSettingsExpanded;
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

  public static bool ShowsSwivelConfigTab(bool hasMechanismContext, MechanismAction selectedAction)
  {
    return !hasMechanismContext || UsesSwivelConnection(selectedAction);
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

  public static MechanismSwivelTargetMode CycleTargetMode(MechanismSwivelTargetMode current)
  {
    return MechanismSwivelTriggerCore.NormalizeTargetMode(current) switch
    {
      MechanismSwivelTargetMode.StartToEnd => MechanismSwivelTargetMode.EndToStart,
      MechanismSwivelTargetMode.EndToStart => MechanismSwivelTargetMode.ToggleCurrent,
      MechanismSwivelTargetMode.ToggleCurrent => MechanismSwivelTargetMode.ForceToEnd,
      MechanismSwivelTargetMode.ForceToEnd => MechanismSwivelTargetMode.ForceToStart,
      _ => MechanismSwivelTargetMode.StartToEnd
    };
  }

  public static string FormatTriggerModeLabel(MechanismSwivelTriggerMode mode)
  {
    return MechanismSwivelTriggerCore.NormalizeTriggerMode(mode) switch
    {
      MechanismSwivelTriggerMode.ToggleCurrent =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TriggerModeToggleCurrent) ? "Toggle Each" : ModTranslations.Swivel_TriggerModeToggleCurrent,
      MechanismSwivelTriggerMode.CustomPerSwivel =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TriggerModeCustomPerSwivel) ? "Custom States" : ModTranslations.Swivel_TriggerModeCustomPerSwivel,
      _ =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TriggerModeSyncAll) ? "Sync All" : ModTranslations.Swivel_TriggerModeSyncAll
    };
  }

  public static string FormatTriggerModeDescription(MechanismSwivelTriggerMode mode)
  {
    return MechanismSwivelTriggerCore.NormalizeTriggerMode(mode) switch
    {
      MechanismSwivelTriggerMode.ToggleCurrent =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TriggerModeToggleCurrentDesc)
          ? "Each connected swivel toggles independently from its current state."
          : ModTranslations.Swivel_TriggerModeToggleCurrentDesc,
      MechanismSwivelTriggerMode.CustomPerSwivel =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TriggerModeCustomPerSwivelDesc)
          ? "Each connected swivel follows its own configured behavior on every pull."
          : ModTranslations.Swivel_TriggerModeCustomPerSwivelDesc,
      _ =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TriggerModeSyncAllDesc)
          ? "All connected swivels move in lockstep to the same endpoint."
          : ModTranslations.Swivel_TriggerModeSyncAllDesc
    };
  }

  public static string FormatTargetModeLabel(MechanismSwivelTargetMode mode)
  {
    return MechanismSwivelTriggerCore.NormalizeTargetMode(mode) switch
    {
      MechanismSwivelTargetMode.EndToStart =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TargetModeEndToStart) ? "End -> Start" : ModTranslations.Swivel_TargetModeEndToStart,
      MechanismSwivelTargetMode.ToggleCurrent =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TargetModeToggle) ? "Toggle" : ModTranslations.Swivel_TargetModeToggle,
      MechanismSwivelTargetMode.ForceToEnd =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TargetModeForceEnd) ? "Force End" : ModTranslations.Swivel_TargetModeForceEnd,
      MechanismSwivelTargetMode.ForceToStart =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TargetModeForceStart) ? "Force Start" : ModTranslations.Swivel_TargetModeForceStart,
      _ =>
        string.IsNullOrWhiteSpace(ModTranslations.Swivel_TargetModeStartToEnd) ? "Start -> End" : ModTranslations.Swivel_TargetModeStartToEnd
    };
  }

  public static string FormatMultiSwivelSelectionSummary(
    IReadOnlyList<MechanismSwivelTargetEntry>? targets,
    MechanismSwivelTriggerMode triggerMode,
    Func<int, string?>? nameResolver = null,
    string? noConnectionLabel = null)
  {
    var normalized = MechanismSwivelTargetsCodec.NormalizeList(targets);
    if (normalized.Count == 0)
    {
      return string.IsNullOrWhiteSpace(noConnectionLabel) ? "No Connection" : noConnectionLabel!.Trim();
    }

    if (normalized.Count == 1)
    {
      var singleId = normalized[0].SwivelId;
      var singleName = nameResolver != null ? nameResolver(singleId) : null;
      return FormatSwivelSelectionSummary(singleId, singleName, noConnectionLabel);
    }

    var format = string.IsNullOrWhiteSpace(ModTranslations.Swivel_MultiConnectionSummaryFormat)
      ? "{0} Swivels Connected ({1})"
      : ModTranslations.Swivel_MultiConnectionSummaryFormat;
    return string.Format(CultureInfo.InvariantCulture, format, normalized.Count, FormatTriggerModeLabel(triggerMode));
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
    return PanelResizeMath.ClampPanelAnchoredPosition(
      anchoredPosition,
      rectSize,
      sizeDelta,
      parentRectSize,
      DefaultPanelWidth,
      DefaultPanelHeight,
      fallbackParentWidth,
      fallbackParentHeight,
      margin);
  }

  public static bool CanCloseOnEscape(int currentFrame, int openedFrame, bool consoleVisible)
  {
    return currentFrame != openedFrame && !consoleVisible;
  }

  public static string FormatSwivelRowLabel(
    int persistentId,
    float distanceMeters,
    bool isSelected,
    string? swivelName = null)
  {
    var safeDistance = IsFinite(distanceMeters) && distanceMeters >= 0f ? distanceMeters : 0f;
    var normalizedName = SwivelPoseCore.NormalizeSwivelName(swivelName);
    var namePart = string.IsNullOrEmpty(normalizedName)
      ? $"Swivel #{persistentId}"
      : $"{normalizedName} (#{persistentId})";
    var baseLabel = $"{safeDistance.ToString("0.0", CultureInfo.InvariantCulture)}m · {namePart}";
    return isSelected ? $"[SELECTED] {baseLabel}" : baseLabel;
  }

  public static string FormatSwivelSelectionSummary(
    int targetSwivelId,
    string? swivelName,
    string? noConnectionLabel = null)
  {
    if (targetSwivelId == 0)
    {
      return string.IsNullOrWhiteSpace(noConnectionLabel) ? "No Connection" : noConnectionLabel!.Trim();
    }

    var normalizedName = SwivelPoseCore.NormalizeSwivelName(swivelName);
    return string.IsNullOrEmpty(normalizedName)
      ? $"Selected: Swivel #{targetSwivelId}"
      : $"Selected: {normalizedName} (#{targetSwivelId})";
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
        option.SwivelName,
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

  public static string FormatConnectionSavedStatus(
    MechanismAction action,
    int connectedCount,
    MechanismSwivelTriggerMode triggerMode,
    int primarySwivelId,
    bool isDebugBuild,
    string? savedLabel = null)
  {
    var prefix = string.IsNullOrWhiteSpace(savedLabel) ? "Saved" : savedLabel!.Trim();
    if (!isDebugBuild)
    {
      return prefix;
    }

    return $"{prefix} (action={action}, count={connectedCount}, mode={MechanismSwivelTriggerCore.NormalizeTriggerMode(triggerMode)}, primarySwivelId={primarySwivelId})";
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

  public static string FormatConfigSavedStatus(
    SwivelCustomConfig config,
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
      "{0} (name={1}, mode={2}, speed={3:0.#}, axes={4}, startPos={5:0.#}/{6:0.#}/{7:0.#}, startRot={8:0.#}/{9:0.#}/{10:0.#}, euler={11:0.#}/{12:0.#}/{13:0.#}, offset={14:0.#}/{15:0.#}/{16:0.#}, trigger={17}/{18}, loop={19}/{20}/{21}/{22:0.#}s)",
      prefix,
      config.SwivelName,
      config.Mode,
      config.InterpolationSpeed,
      config.HingeAxes,
      config.StartPosition.x,
      config.StartPosition.y,
      config.StartPosition.z,
      config.StartEuler.x,
      config.StartEuler.y,
      config.StartEuler.z,
      config.MaxEuler.x,
      config.MaxEuler.y,
      config.MaxEuler.z,
      config.MovementOffset.x,
      config.MovementOffset.y,
      config.MovementOffset.z,
      config.ActivationTrigger,
      config.StationDockedState,
      config.LoopMode,
      config.MaxLoops,
      config.LoopDelayMode,
      config.LoopDelaySeconds);
  }

  public static string FormatStationTriggerDescription(
    SwivelStationDockedState dockedState,
    SwivelLoopMode loopMode)
  {
    var normalizedDocked = SwivelStationTriggerCore.NormalizeDockedState(dockedState);
    var normalizedLoop = SwivelLoopCore.NormalizeLoopMode(loopMode);

    if (normalizedLoop != SwivelLoopMode.None)
    {
      return normalizedDocked == SwivelStationDockedState.AtTarget
        ? "Arriving at a Vehicle Station starts looping. Exiting stops looping and returns to Start."
        : "Exiting a Vehicle Station starts looping. Arriving stops looping and returns to Start.";
    }

    return normalizedDocked == SwivelStationDockedState.AtTarget
      ? "Arriving at a Vehicle Station moves to Target. Exiting returns to Start."
      : "Arriving at a Vehicle Station moves to Start. Exiting moves to Target.";
  }

  public static bool ShowsActivationAndLoopSettings(SwivelMode mode)
  {
    return SwivelPoseCore.SupportsMotion(mode);
  }

  public static bool ShowsStartPoseSettings(SwivelMode mode)
  {
    return mode != SwivelMode.None;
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
