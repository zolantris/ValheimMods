using System;
using UnityEngine;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

public enum MechanismIntendedActionKind
{
  KeepExisting,
  VerifyExistingSwivel,
  BindClosestSwivel,
  BindParentSwivel,
  SelectAction
}

public readonly struct MechanismIntendedActionDecision
{
  public MechanismIntendedActionKind Kind { get; }
  public MechanismAction Action { get; }
  public bool ShouldBindParentSwivel { get; }

  public MechanismIntendedActionDecision(
    MechanismIntendedActionKind kind,
    MechanismAction action,
    bool shouldBindParentSwivel = false)
  {
    Kind = kind;
    Action = action;
    ShouldBindParentSwivel = shouldBindParentSwivel;
  }
}

public enum MechanismInteractionOutcome
{
  Ignore,
  FireCannonGroup,
  StartSwivelHoldTimer,
  Press,
  AltPress
}

public enum MechanismIkMode
{
  ClearAndZeroWeight,
  WeightOnly,
  AttachAndWeight
}

public struct MechanismHoverTextInput
{
  public MechanismAction SelectedAction { get; set; }
  public string CurrentActionPrefix { get; set; }
  public string ActionLabel { get; set; }
  public string AltActionLabel { get; set; }
  public string AltHoldActionLabel { get; set; }
  public string NoMechanismNearbyLabel { get; set; }
  public bool HasTargetSwivel { get; set; }
  public bool HasPowerConsumer { get; set; }
  public string? RequiredPowerStatus { get; set; }
  public string? NetworkPowerStatus { get; set; }
  public int ConnectedSwivelCount { get; set; }
  public string? SwivelTriggerModeLabel { get; set; }
  public int PoweredSwivelCount { get; set; }
  public int PowerDeniedSwivelCount { get; set; }
}

/// <summary>
/// Pure, headless state-machine, action-selection, docking, IK, and hover-text
/// logic for <see cref="ValheimVehicles.Components.MechanismSwitch"/>.
/// </summary>
public static class MechanismSwitchCore
{
  public const float NearbySwivelMaxDistance = 1f;
  public const double HoldTimerTimeoutMs = 1000d;

  public static bool IsSwivelAction(MechanismAction action)
  {
    return action == MechanismAction.SwivelActivateMode ||
           action == MechanismAction.SwivelEditMode;
  }

  public static MechanismIntendedActionDecision ResolveIntendedAction(
    int targetSwivelId,
    MechanismAction selectedAction,
    bool hasClosestSwivel,
    float closestSwivelDistance,
    string? parentComponentName,
    MechanismAction defaultAction)
  {
    if (targetSwivelId != 0 || selectedAction != MechanismAction.None)
    {
      if (IsSwivelAction(selectedAction))
      {
        return new MechanismIntendedActionDecision(
          MechanismIntendedActionKind.VerifyExistingSwivel,
          selectedAction);
      }

      return new MechanismIntendedActionDecision(
        MechanismIntendedActionKind.KeepExisting,
        selectedAction);
    }

    if (hasClosestSwivel && closestSwivelDistance < NearbySwivelMaxDistance)
    {
      return new MechanismIntendedActionDecision(
        MechanismIntendedActionKind.BindClosestSwivel,
        MechanismAction.SwivelActivateMode);
    }

    if (!string.IsNullOrEmpty(parentComponentName))
    {
      if (parentComponentName == PrefabNames.SwivelPrefabName)
      {
        return new MechanismIntendedActionDecision(
          MechanismIntendedActionKind.BindParentSwivel,
          MechanismAction.SwivelActivateMode,
          shouldBindParentSwivel: targetSwivelId == 0);
      }

      if (PrefabNames.IsVehicle(parentComponentName))
      {
        return new MechanismIntendedActionDecision(
          MechanismIntendedActionKind.SelectAction,
          defaultAction);
      }
    }

    return new MechanismIntendedActionDecision(
      MechanismIntendedActionKind.SelectAction,
      defaultAction);
  }

  public static bool ShouldResetHoldTimer(double elapsedMs, double timeoutMs = HoldTimerTimeoutMs)
  {
    return elapsedMs > timeoutMs;
  }

  public static bool CanTriggerHoldAction(MechanismAction selectedAction, bool hasTargetSwivel)
  {
    return hasTargetSwivel && selectedAction == MechanismAction.SwivelActivateMode;
  }

  public static MechanismInteractionOutcome ResolveInteraction(
    MechanismAction selectedAction,
    bool hold,
    bool alt,
    bool isHoldTimerRunning)
  {
    if (hold && !alt)
    {
      return selectedAction == MechanismAction.FireCannonGroup
        ? MechanismInteractionOutcome.FireCannonGroup
        : MechanismInteractionOutcome.Ignore;
    }

    if (selectedAction == MechanismAction.SwivelActivateMode && hold && alt)
    {
      return isHoldTimerRunning
        ? MechanismInteractionOutcome.Ignore
        : MechanismInteractionOutcome.StartSwivelHoldTimer;
    }

    return !alt
      ? MechanismInteractionOutcome.Press
      : MechanismInteractionOutcome.AltPress;
  }

  public static bool IsCurrentlyDocked(bool isDockingOrDocked, bool hasVehicleParent, int parentId)
  {
    return isDockingOrDocked || hasVehicleParent || parentId != 0;
  }

  public static MechanismIkMode EvaluateIkMode(bool isToggleInProgress, float lerpedHandDistance)
  {
    if (!isToggleInProgress && Mathf.Approximately(lerpedHandDistance, 0f))
    {
      return MechanismIkMode.ClearAndZeroWeight;
    }

    return isToggleInProgress
      ? MechanismIkMode.AttachAndWeight
      : MechanismIkMode.WeightOnly;
  }

  public static string BuildHoverText(MechanismHoverTextInput input)
  {
    if (input.SelectedAction == MechanismAction.None)
    {
      var disabledFormat = string.IsNullOrWhiteSpace(ModTranslations.Switch_DisabledHoverFormat)
        ? "Disabled — {0}"
        : ModTranslations.Switch_DisabledHoverFormat;
      return string.Format(disabledFormat, input.AltActionLabel);
    }

    var message = $"{input.CurrentActionPrefix} {input.ActionLabel}\n{input.AltActionLabel}";

    if (input.SelectedAction == MechanismAction.SwivelActivateMode)
    {
      message += $"\n{input.AltHoldActionLabel}";
    }

    if (IsSwivelAction(input.SelectedAction) && input.ConnectedSwivelCount > 1)
    {
      var multiFormat = string.IsNullOrWhiteSpace(ModTranslations.Switch_MultiSwivelHoverFormat)
        ? "{0} Swivels Connected — {1}"
        : ModTranslations.Switch_MultiSwivelHoverFormat;
      var modeLabel = string.IsNullOrWhiteSpace(input.SwivelTriggerModeLabel)
        ? ModTranslations.Swivel_TriggerModeSyncAll
        : input.SwivelTriggerModeLabel!;
      message += $"\n{string.Format(multiFormat, input.ConnectedSwivelCount, modeLabel)}";
    }

    if (input.HasTargetSwivel && input.HasPowerConsumer)
    {
      if (input.ConnectedSwivelCount > 1 && input.PoweredSwivelCount > 0 && input.PowerDeniedSwivelCount > 0)
      {
        var partialFormat = string.IsNullOrWhiteSpace(ModTranslations.Switch_PartialPowerStatusFormat)
          ? "{0}/{1} Powered"
          : ModTranslations.Switch_PartialPowerStatusFormat;
        var total = input.PoweredSwivelCount + input.PowerDeniedSwivelCount;
        message += $"\n[{string.Format(partialFormat, input.PoweredSwivelCount, total)}]";
      }
      else
      {
        message += $"\n[{input.RequiredPowerStatus}]";
      }
    }

    if (IsSwivelAction(input.SelectedAction) && !input.HasTargetSwivel && input.ConnectedSwivelCount <= 0)
    {
      message += $"\n{input.NoMechanismNearbyLabel}";
    }

    if (input.SelectedAction == MechanismAction.SwivelActivateMode &&
        input.HasTargetSwivel &&
        input.HasPowerConsumer &&
        input.ConnectedSwivelCount <= 1)
    {
      message += input.NetworkPowerStatus;
    }

    return message;
  }
}
