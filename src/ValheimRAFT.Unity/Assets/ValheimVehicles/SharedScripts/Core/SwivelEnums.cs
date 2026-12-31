// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts
{
  [Flags]
  public enum HingeAxis
  {
    None = 0,
    X = 1,
    Y = 2,
    Z = 4
  }

  /// <summary>
  /// Lightweight marker interface implemented by <c>SwivelComponent</c> so core
  /// SharedScripts (e.g. <see cref="PrefabPieceData"/>) can detect swivel parents
  /// without referencing <c>SwivelMechanisms</c>.
  /// </summary>
  public interface ISwivelParentMarker
  {
  }

  /// <summary>
  /// Shared blueprint defaults and normalization helpers used by both <c>VehicleCore</c>
  /// (<c>StoredSwivelCustomConfig</c>) and <c>SwivelMechanisms</c> without introducing
  /// a compile-time dependency from <c>VehicleCore</c> to <c>SwivelMechanisms</c>.
  /// </summary>
  public static class SwivelBlueprintNormalization
  {
    public const SwivelMode DefaultMode = SwivelMode.Rotate;
    public const HingeAxis DefaultHingeAxes = HingeAxis.X;
    public const float DefaultMinTrackingRange = 5f;
    public const float DefaultMaxTrackingRange = 50f;
    public static readonly Vector3 DefaultMaxEuler = new Vector3(45f, 90f, 45f);
    public static readonly Vector3 DefaultMovementOffset = Vector3.zero;
    public static readonly Vector3 DefaultStartPosition = Vector3.zero;
    public static readonly Vector3 DefaultStartEuler = Vector3.zero;

    public const int MaxSwivelNameLength = 48;

    public const float MinInterpolationSpeed = 1f;
    public const float MaxInterpolationSpeed = 100f;
    public const float DefaultInterpolationSpeed = 10f;

    public const int MinMaxLoops = 1;
    public const int MaxMaxLoops = 100;
    public const int DefaultMaxLoops = 1;

    public const float MinLoopDelaySeconds = 0.1f;
    public const float MaxLoopDelaySeconds = 60f;
    public const float DefaultLoopDelaySeconds = 1f;

    public static string NormalizeSwivelName(string? name)
    {
      if (string.IsNullOrWhiteSpace(name)) return string.Empty;
      var trimmed = name!.Trim();
      return trimmed.Length > MaxSwivelNameLength
        ? trimmed.Substring(0, MaxSwivelNameLength)
        : trimmed;
    }

    public static float NormalizeInterpolationSpeed(float speed)
    {
      if (float.IsNaN(speed) || float.IsInfinity(speed) || speed <= 0f)
      {
        return DefaultInterpolationSpeed;
      }

      return Mathf.Clamp(speed, MinInterpolationSpeed, MaxInterpolationSpeed);
    }

    public static SwivelActivationTrigger NormalizeActivationTrigger(SwivelActivationTrigger trigger)
    {
      return trigger == SwivelActivationTrigger.VehicleStationDock
        ? SwivelActivationTrigger.VehicleStationDock
        : SwivelActivationTrigger.Manual;
    }

    public static SwivelStationDockedState NormalizeStationDockedState(SwivelStationDockedState state)
    {
      return state == SwivelStationDockedState.AtStart
        ? SwivelStationDockedState.AtStart
        : SwivelStationDockedState.AtTarget;
    }

    public static SwivelLoopMode NormalizeLoopMode(SwivelLoopMode mode)
    {
      return mode is SwivelLoopMode.Infinite or SwivelLoopMode.MaxLoops
        ? mode
        : SwivelLoopMode.None;
    }

    public static int NormalizeMaxLoops(int maxLoops)
    {
      if (maxLoops <= 0) return DefaultMaxLoops;
      return Mathf.Clamp(maxLoops, MinMaxLoops, MaxMaxLoops);
    }

    public static SwivelLoopDelayMode NormalizeLoopDelayMode(SwivelLoopDelayMode mode)
    {
      return mode == SwivelLoopDelayMode.Delayed
        ? SwivelLoopDelayMode.Delayed
        : SwivelLoopDelayMode.Instant;
    }

    public static float NormalizeLoopDelaySeconds(float seconds)
    {
      if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f)
      {
        return DefaultLoopDelaySeconds;
      }

      return Mathf.Clamp(seconds, MinLoopDelaySeconds, MaxLoopDelaySeconds);
    }
  }
}
