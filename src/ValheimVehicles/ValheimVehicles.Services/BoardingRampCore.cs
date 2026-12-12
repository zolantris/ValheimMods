using UnityEngine;
using ValheimVehicles.Components;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure, headless state machine and geometry math for <see cref="BoardingRampComponent"/>.
/// Keeps all state transitions, progress clamping, winch/ramp pitch, and segment positioning
/// free of Unity native ICalls.
/// </summary>
public static class BoardingRampCore
{
  public const float ClosedPitchDegrees = -90f;
  public const float ClosedRotationSpeed = 90f;
  public const float MaxOpenRotationSpeed = 90f;
  public const float OpenRotationSpeedMultiplier = 5f;
  public const float WinchDegreesPerSegment = 1000f;
  public const float SegmentScaleStep = 0.0001f;

  public static BoardingRampComponent.BoardingRampState MapRemoteState(
    BoardingRampComponent.BoardingRampState currentState,
    BoardingRampComponent.BoardingRampState remoteState)
  {
    if (remoteState == currentState) return currentState;

    if (remoteState == BoardingRampComponent.BoardingRampState.Closed ||
        remoteState == BoardingRampComponent.BoardingRampState.Closing)
    {
      return BoardingRampComponent.BoardingRampState.Closing;
    }

    if (remoteState == BoardingRampComponent.BoardingRampState.Open ||
        remoteState == BoardingRampComponent.BoardingRampState.Opening)
    {
      return BoardingRampComponent.BoardingRampState.Opening;
    }

    return currentState;
  }

  public static BoardingRampComponent.BoardingRampState ToggleState(
    BoardingRampComponent.BoardingRampState currentState)
  {
    if (currentState == BoardingRampComponent.BoardingRampState.Open ||
        currentState == BoardingRampComponent.BoardingRampState.Opening)
    {
      return BoardingRampComponent.BoardingRampState.Closing;
    }

    if (currentState == BoardingRampComponent.BoardingRampState.Closing ||
        currentState == BoardingRampComponent.BoardingRampState.Closed)
    {
      return BoardingRampComponent.BoardingRampState.Opening;
    }

    return currentState;
  }

  public static string GetHoverActionLocalizationKey(
    BoardingRampComponent.BoardingRampState state)
  {
    return state == BoardingRampComponent.BoardingRampState.Open ||
           state == BoardingRampComponent.BoardingRampState.Opening
      ? "$mb_boarding_ramp_retract"
      : "$mb_boarding_ramp_extend";
  }

  public static void StepProgress(
    ref BoardingRampComponent.BoardingRampState state,
    ref float progress,
    float deltaTime,
    float stateChangeDuration,
    int segments)
  {
    var totalDuration = stateChangeDuration * segments;
    if (totalDuration <= 0f || deltaTime <= 0f) return;

    var step = deltaTime / totalDuration;
    if (state == BoardingRampComponent.BoardingRampState.Closing)
    {
      progress = Mathf.Clamp01(progress - step);
      if (progress <= 0f)
      {
        state = BoardingRampComponent.BoardingRampState.Closed;
      }
    }
    else if (state == BoardingRampComponent.BoardingRampState.Opening)
    {
      progress = Mathf.Clamp01(progress + step);
      if (progress >= 1f)
      {
        state = BoardingRampComponent.BoardingRampState.Open;
      }
    }
  }

  public static bool ShouldTiltUpForClose(float stateProgress, int segments)
  {
    if (segments <= 0) return true;
    return stateProgress < 1f / segments;
  }

  public static Vector3 ComputeOpenTargetDirection(
    Vector3 rampOriginPosition,
    Vector3 hitPosition,
    float hitDistance,
    float segmentHeight,
    int segments)
  {
    var offsetOrigin = rampOriginPosition - new Vector3(0f, hitDistance * segmentHeight * segments, 0f);
    return (hitPosition - offsetOrigin).normalized;
  }

  public static float ComputeOpenRotationSpeed(float angleDegrees)
  {
    return Mathf.Clamp(angleDegrees * OpenRotationSpeedMultiplier, 0f, MaxOpenRotationSpeed);
  }

  public static float ComputeWinchPitchDegrees(float stateProgress, int segments)
  {
    return stateProgress * WinchDegreesPerSegment * segments;
  }

  public static Vector3 ComputeSegmentLocalPosition(
    int segmentIndex,
    int totalSegments,
    float bridgeProgress,
    float segmentHeight,
    float segmentLength,
    float segmentOverlap)
  {
    if (segmentIndex <= 0) return Vector3.zero;
    var segmentProgress = Mathf.Clamp01(bridgeProgress * totalSegments / segmentIndex);
    return new Vector3(
      0f,
      -segmentHeight * segmentIndex,
      segmentProgress * (segmentLength - segmentOverlap) * segmentIndex);
  }

  public static Vector3 ComputeSegmentScale(int segmentIndex)
  {
    var scale = 1f + segmentIndex * SegmentScaleStep;
    return new Vector3(scale, scale, scale);
  }
}
