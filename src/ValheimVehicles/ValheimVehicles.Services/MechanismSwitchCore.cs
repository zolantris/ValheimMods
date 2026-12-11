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
          MechanismAction.CommandsHud);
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

  public static bool IsCurrentlyDocked(bool hasVehicleParent, int parentId, bool forceDocked)
  {
    return hasVehicleParent || parentId != 0 || forceDocked;
  }

  public static Vector3 ComputeDockBoxCastStartPoint(Vector3 colliderPosition, Bounds colliderBounds)
  {
    return colliderPosition + new Vector3(0f, colliderBounds.extents.y, 0f);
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
    var message = $"{input.CurrentActionPrefix} {input.ActionLabel}\n{input.AltActionLabel}";

    if (input.SelectedAction == MechanismAction.SwivelActivateMode)
    {
      message += $"\n{input.AltHoldActionLabel}";
    }

    if (input.HasTargetSwivel && input.HasPowerConsumer)
    {
      message += $"\n[{input.RequiredPowerStatus}]";
    }

    if (IsSwivelAction(input.SelectedAction) && !input.HasTargetSwivel)
    {
      message += $"\n{input.NoMechanismNearbyLabel}";
    }

    if (input.SelectedAction == MechanismAction.SwivelActivateMode &&
        input.HasTargetSwivel &&
        input.HasPowerConsumer)
    {
      message += input.NetworkPowerStatus;
    }

    return message;
  }
}
