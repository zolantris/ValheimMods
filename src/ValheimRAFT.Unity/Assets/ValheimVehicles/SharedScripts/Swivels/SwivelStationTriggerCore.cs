// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace ValheimVehicles.SharedScripts
{
  public enum SwivelStationActionKind
  {
    None = 0,
    TransitionSingle = 1,
    StartLoop = 2,
    CancelLoopAndReturn = 3
  }

  public readonly struct SwivelStationAction
  {
    public SwivelStationActionKind Kind { get; }
    public MotionState TargetTransitionState { get; }

    public SwivelStationAction(SwivelStationActionKind kind, MotionState targetTransitionState)
    {
      Kind = kind;
      TargetTransitionState = targetTransitionState;
    }

    public static SwivelStationAction NoOp => new(SwivelStationActionKind.None, MotionState.AtStart);
  }

  /// <summary>
  /// Pure C# evaluation core for Vehicle Station arrival/exit swivel activation triggers.
  /// </summary>
  public static class SwivelStationTriggerCore
  {
    public static SwivelActivationTrigger NormalizeTrigger(SwivelActivationTrigger trigger)
    {
      return trigger == SwivelActivationTrigger.VehicleStationDock
        ? SwivelActivationTrigger.VehicleStationDock
        : SwivelActivationTrigger.Manual;
    }

    public static SwivelStationDockedState NormalizeDockedState(SwivelStationDockedState state)
    {
      return state == SwivelStationDockedState.AtStart
        ? SwivelStationDockedState.AtStart
        : SwivelStationDockedState.AtTarget;
    }

    /// <summary>
    /// Resolves which swivel rest endpoint (<see cref="MotionState.AtStart"/> or <see cref="MotionState.AtTarget"/>)
    /// corresponds to the given <paramref name="isDocked"/> condition.
    /// </summary>
    public static MotionState ResolveDesiredEndState(bool isDocked, SwivelStationDockedState dockedState)
    {
      var normalized = NormalizeDockedState(dockedState);
      if (normalized == SwivelStationDockedState.AtStart)
      {
        return isDocked ? MotionState.AtStart : MotionState.AtTarget;
      }

      return isDocked ? MotionState.AtTarget : MotionState.AtStart;
    }

    /// <summary>
    /// Computes the motion transition (<see cref="MotionState.ToTarget"/> or <see cref="MotionState.ToStart"/>)
    /// required to reach <paramref name="desiredEndState"/>, or returns false if already at/moving toward it.
    /// </summary>
    public static bool TryResolveSingleTransition(
      MotionState currentState,
      MotionState desiredEndState,
      out MotionState nextTransitionState)
    {
      if (desiredEndState == MotionState.AtTarget)
      {
        if (currentState is MotionState.AtStart or MotionState.ToStart)
        {
          nextTransitionState = MotionState.ToTarget;
          return true;
        }
      }
      else
      {
        if (currentState is MotionState.AtTarget or MotionState.ToTarget)
        {
          nextTransitionState = MotionState.ToStart;
          return true;
        }
      }

      nextTransitionState = currentState;
      return false;
    }

    /// <summary>
    /// Determines the server action for a swivel given its config, current state, active loop state,
    /// and the vehicle/station <paramref name="isDocked"/> condition.
    /// </summary>
    public static bool TryResolveStationAction(
      SwivelCustomConfig? config,
      MotionState currentState,
      bool isLoopRunning,
      bool isDocked,
      out SwivelStationAction action)
    {
      action = SwivelStationAction.NoOp;
      if (config == null) return false;
      if (NormalizeTrigger(config.ActivationTrigger) != SwivelActivationTrigger.VehicleStationDock) return false;
      if (!SwivelPoseCore.SupportsMotion(config.Mode)) return false;

      var desiredEnd = ResolveDesiredEndState(isDocked, config.StationDockedState);
      return TryResolveDesiredEndAction(config, currentState, isLoopRunning, desiredEnd, out action);
    }

    /// <summary>
    /// Determines the server action for a mechanism switch endpoint command
    /// (<see cref="MechanismSwivelCommandKind.DriveToEnd"/> or <see cref="MechanismSwivelCommandKind.DriveToStart"/>)
    /// regardless of the swivel's <see cref="SwivelActivationTrigger"/> setting.
    /// </summary>
    public static bool TryResolveMechanismCommandAction(
      SwivelCustomConfig? config,
      MotionState currentState,
      bool isLoopRunning,
      MechanismSwivelCommandKind commandKind,
      out SwivelStationAction action)
    {
      action = SwivelStationAction.NoOp;
      if (config == null) return false;
      if (!SwivelPoseCore.SupportsMotion(config.Mode)) return false;

      if (commandKind != MechanismSwivelCommandKind.DriveToEnd &&
          commandKind != MechanismSwivelCommandKind.DriveToStart)
      {
        return false;
      }

      var desiredEnd = commandKind == MechanismSwivelCommandKind.DriveToEnd
        ? MotionState.AtTarget
        : MotionState.AtStart;
      return TryResolveDesiredEndAction(config, currentState, isLoopRunning, desiredEnd, out action);
    }

    private static bool TryResolveDesiredEndAction(
      SwivelCustomConfig config,
      MotionState currentState,
      bool isLoopRunning,
      MotionState desiredEnd,
      out SwivelStationAction action)
    {
      action = SwivelStationAction.NoOp;
      var loopMode = SwivelLoopCore.NormalizeLoopMode(config.LoopMode);

      if (loopMode == SwivelLoopMode.None)
      {
        if (!TryResolveSingleTransition(currentState, desiredEnd, out var nextTransition))
        {
          return false;
        }

        action = new SwivelStationAction(SwivelStationActionKind.TransitionSingle, nextTransition);
        return true;
      }

      // Looping swivel controlled by an endpoint command:
      // Active side (desiredEnd == AtTarget) runs the configured loop;
      // Rest side (desiredEnd == AtStart) cancels any active loop and settles at Start.
      if (desiredEnd == MotionState.AtTarget)
      {
        if (isLoopRunning) return false;
        var firstLeg = currentState is MotionState.AtTarget or MotionState.ToTarget
          ? MotionState.ToStart
          : MotionState.ToTarget;
        action = new SwivelStationAction(SwivelStationActionKind.StartLoop, firstLeg);
        return true;
      }

      var needsReturnToStart = TryResolveSingleTransition(currentState, MotionState.AtStart, out _);
      if (!isLoopRunning && !needsReturnToStart)
      {
        return false;
      }

      action = new SwivelStationAction(SwivelStationActionKind.CancelLoopAndReturn, MotionState.ToStart);
      return true;
    }
  }
}
