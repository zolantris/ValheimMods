using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure, headless state machine and math for <see cref="CannonFiringHotkeys"/>:
/// per-group tilt clamping, tap-vs-hold firing detection, input delta calculation,
/// and direction-group cycling.
/// </summary>
public sealed class CannonFiringHotkeysCore
{
  public const float DefaultTiltDegrees = 15f;
  public const float DefaultScrollDeadzone = 0.01f;
  public const float DefaultStickDeadzone = 0.2f;

  private readonly Dictionary<CannonDirectionGroup, float> _manualGroupTilt = new()
  {
    { CannonDirectionGroup.Forward, DefaultTiltDegrees },
    { CannonDirectionGroup.Left, DefaultTiltDegrees },
    { CannonDirectionGroup.Right, DefaultTiltDegrees },
    { CannonDirectionGroup.Back, DefaultTiltDegrees }
  };

  private readonly Dictionary<CannonDirectionGroup, float> _groupHoldStartTime = new()
  {
    { CannonDirectionGroup.Forward, -1f },
    { CannonDirectionGroup.Left, -1f },
    { CannonDirectionGroup.Right, -1f },
    { CannonDirectionGroup.Back, -1f }
  };

  public CannonDirectionGroup LastManualGroup { get; private set; } = CannonDirectionGroup.Forward;

  public float GetGroupTilt(CannonDirectionGroup group)
  {
    return _manualGroupTilt.TryGetValue(group, out var tilt) ? tilt : DefaultTiltDegrees;
  }

  public float GetHoldStartTime(CannonDirectionGroup group)
  {
    return _groupHoldStartTime.TryGetValue(group, out var startTime) ? startTime : -1f;
  }

  public bool SetGroup(CannonDirectionGroup group)
  {
    if (LastManualGroup == group) return false;
    LastManualGroup = group;
    return true;
  }

  public bool OnGroupPressed(CannonDirectionGroup group, float unscaledTime)
  {
    _groupHoldStartTime[group] = unscaledTime;
    return SetGroup(group);
  }

  public bool OnGroupReleased(CannonDirectionGroup group, float unscaledTime, float holdToAdjustThreshold)
  {
    var startTime = GetHoldStartTime(group);
    _groupHoldStartTime[group] = -1f;

    if (startTime < 0f)
    {
      return false;
    }

    var held = unscaledTime - startTime;
    return held >= 0f && held <= holdToAdjustThreshold;
  }

  public float AdjustManualGroupTilt(CannonDirectionGroup group, float tiltDelta, float minPitch, float maxPitch)
  {
    var current = GetGroupTilt(group);
    var clamped = Mathf.Clamp(current + tiltDelta, minPitch, maxPitch);
    _manualGroupTilt[group] = clamped;
    return clamped;
  }

  public static float ComputeScrollTiltDelta(float scrollDeltaY, float tiltStep, float deadzone = DefaultScrollDeadzone)
  {
    if (Mathf.Abs(scrollDeltaY) <= deadzone)
    {
      return 0f;
    }

    return scrollDeltaY > 0f ? tiltStep : -tiltStep;
  }

  public static float ComputeStickTiltDelta(
    float stickY,
    float tiltSpeed,
    float deltaTime,
    float deadzone = DefaultStickDeadzone)
  {
    if (Mathf.Abs(stickY) <= deadzone)
    {
      return 0f;
    }

    return stickY * tiltSpeed * deltaTime;
  }

  public static float ComputeDpadHoldTiltDelta(
    bool upHeldNotJustPressed,
    bool downHeldNotJustPressed,
    float tiltStep,
    float deltaTime)
  {
    var delta = 0f;
    if (upHeldNotJustPressed)
    {
      delta += tiltStep * deltaTime;
    }
    if (downHeldNotJustPressed)
    {
      delta -= tiltStep * deltaTime;
    }
    return delta;
  }

  public static CannonDirectionGroup GetNextGroup(CannonDirectionGroup currentGroup, int dir)
  {
    return dir switch
    {
      -1 => currentGroup switch
      {
        CannonDirectionGroup.Forward => CannonDirectionGroup.Right,
        CannonDirectionGroup.Back => CannonDirectionGroup.Forward,
        CannonDirectionGroup.Left => CannonDirectionGroup.Back,
        CannonDirectionGroup.Right => CannonDirectionGroup.Left,
        _ => throw new ArgumentOutOfRangeException(nameof(currentGroup), currentGroup, null)
      },
      1 => currentGroup switch
      {
        CannonDirectionGroup.Forward => CannonDirectionGroup.Back,
        CannonDirectionGroup.Back => CannonDirectionGroup.Left,
        CannonDirectionGroup.Left => CannonDirectionGroup.Right,
        CannonDirectionGroup.Right => CannonDirectionGroup.Forward,
        _ => throw new ArgumentOutOfRangeException(nameof(currentGroup), currentGroup, null)
      },
      _ => throw new ArgumentException("Invalid dir. Must be -1 or 1", nameof(dir))
    };
  }
}
