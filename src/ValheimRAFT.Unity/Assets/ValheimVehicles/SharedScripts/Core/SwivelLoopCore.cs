// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Pure C# validation and round-trip state machine for looping swivels.
  /// 1 loop equals 1 complete round-trip cycle (2 legs: outward + return).
  /// </summary>
  public static class SwivelLoopCore
  {
    public const int MinMaxLoops = 1;
    public const int MaxMaxLoops = 100;
    public const int DefaultMaxLoops = 1;

    public const float MinDelaySeconds = 0.1f;
    public const float MaxDelaySeconds = 60f;
    public const float DefaultDelaySeconds = 1f;

    public static SwivelLoopMode NormalizeLoopMode(SwivelLoopMode mode)
    {
      return mode is SwivelLoopMode.Infinite or SwivelLoopMode.MaxLoops
        ? mode
        : SwivelLoopMode.None;
    }

    public static SwivelLoopDelayMode NormalizeDelayMode(SwivelLoopDelayMode mode)
    {
      return mode == SwivelLoopDelayMode.Delayed
        ? SwivelLoopDelayMode.Delayed
        : SwivelLoopDelayMode.Instant;
    }

    public static int NormalizeMaxLoops(int maxLoops)
    {
      if (maxLoops <= 0) return DefaultMaxLoops;
      return Mathf.Clamp(maxLoops, MinMaxLoops, MaxMaxLoops);
    }

    public static float NormalizeDelaySeconds(float seconds)
    {
      if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f)
      {
        return DefaultDelaySeconds;
      }

      return Mathf.Clamp(seconds, MinDelaySeconds, MaxDelaySeconds);
    }

    public static float ResolveEffectiveDelaySeconds(SwivelLoopDelayMode delayMode, float configuredDelaySeconds)
    {
      return NormalizeDelayMode(delayMode) == SwivelLoopDelayMode.Delayed
        ? NormalizeDelaySeconds(configuredDelaySeconds)
        : 0f;
    }
  }

  /// <summary>
  /// Tracks an active server-side swivel loop session across alternating legs.
  /// </summary>
  public sealed class SwivelLoopSession
  {
    public SwivelLoopMode Mode { get; }
    public int MaxLoops { get; }
    public int RemainingLegs { get; private set; }
    public bool IsActive => Mode == SwivelLoopMode.Infinite || (Mode == SwivelLoopMode.MaxLoops && RemainingLegs > 0);

    private SwivelLoopSession(SwivelLoopMode mode, int maxLoops, int remainingLegs)
    {
      Mode = mode;
      MaxLoops = maxLoops;
      RemainingLegs = remainingLegs;
    }

    /// <summary>
    /// Creates a new loop session for <paramref name="mode"/> and returns the first motion leg to run.
    /// Returns null when looping is disabled (<see cref="SwivelLoopMode.None"/>).
    /// </summary>
    public static SwivelLoopSession? TryCreate(
      SwivelLoopMode mode,
      int maxLoops,
      MotionState currentState,
      out MotionState firstTransitionState)
    {
      var normalizedMode = SwivelLoopCore.NormalizeLoopMode(mode);
      firstTransitionState = SwivelCustomConfig.GetNextMotionState(currentState);
      if (normalizedMode == SwivelLoopMode.None)
      {
        return null;
      }

      var normalizedMaxLoops = SwivelLoopCore.NormalizeMaxLoops(maxLoops);
      var remainingLegs = normalizedMode == SwivelLoopMode.Infinite
        ? -1
        : normalizedMaxLoops * 2;

      return new SwivelLoopSession(normalizedMode, normalizedMaxLoops, remainingLegs);
    }

    /// <summary>
    /// Called when the current motion leg finishes at <paramref name="completedRestState"/>.
    /// Returns true and outputs the reverse transition leg if the loop should continue.
    /// </summary>
    public bool TryAdvanceAfterLegCompleted(MotionState completedRestState, out MotionState nextTransitionState)
    {
      var restState = SwivelCustomConfig.GetCompleteMotionState(completedRestState);

      if (Mode == SwivelLoopMode.MaxLoops)
      {
        if (RemainingLegs <= 0)
        {
          nextTransitionState = restState;
          return false;
        }

        RemainingLegs--;
        if (RemainingLegs <= 0)
        {
          nextTransitionState = restState;
          return false;
        }
      }

      nextTransitionState = restState == MotionState.AtTarget
        ? MotionState.ToStart
        : MotionState.ToTarget;
      return true;
    }
  }
}
