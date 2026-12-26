// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Pure C# pose, parametric progress, and motion duration calculations for swivels.
  /// Evaluates rotations parametrically along scalar progress [0..1] so return sweeps
  /// always unwind in the exact opposite direction and never jump along the shortest
  /// quaternion arc (including 180°, 270°, and 360° rotations).
  /// </summary>
  public static class SwivelPoseCore
  {
    public const float MinDurationSeconds = 0.01f;
    public const float MinSpeedEpsilon = 0.001f;
    public const float MoveDurationMultiplier = 0.2f;
    public const float RotateDurationMultiplier = 3f;
    public const int MaxSwivelNameLength = 48;

    public static bool UsesMove(SwivelMode mode)
    {
      return mode is SwivelMode.Move or SwivelMode.RotateAndMove;
    }

    public static bool UsesRotate(SwivelMode mode)
    {
      return mode is SwivelMode.Rotate or SwivelMode.RotateAndMove;
    }

    public static bool SupportsMotion(SwivelMode mode)
    {
      return mode is SwivelMode.Rotate or SwivelMode.Move or SwivelMode.RotateAndMove;
    }

    public static string NormalizeSwivelName(string? name)
    {
      if (string.IsNullOrWhiteSpace(name)) return string.Empty;
      var trimmed = name!.Trim();
      return trimmed.Length > MaxSwivelNameLength
        ? trimmed.Substring(0, MaxSwivelNameLength)
        : trimmed;
    }

    public static float SanitizeFloat(float value, float fallback = 0f)
    {
      return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
    }

    public static Vector3 SanitizeVector(Vector3 value)
    {
      return new Vector3(
        SanitizeFloat(value.x),
        SanitizeFloat(value.y),
        SanitizeFloat(value.z));
    }

    public static Vector3 GetStartLocalPosition(Vector3 startPosition)
    {
      return SanitizeVector(startPosition);
    }

    public static Vector3 GetTargetLocalPosition(Vector3 startPosition, Vector3 movementOffset)
    {
      return SanitizeVector(startPosition) + SanitizeVector(movementOffset);
    }

    public static Vector3 EvaluatePosition(Vector3 startPosition, Vector3 movementOffset, float progress)
    {
      var start = SanitizeVector(startPosition);
      var offset = SanitizeVector(movementOffset);
      var clampedProgress = Mathf.Clamp01(SanitizeFloat(progress));
      return Vector3.Lerp(start, start + offset, clampedProgress);
    }

    public static Quaternion GetStartLocalRotation(Vector3 startEuler)
    {
      return Quaternion.Euler(SanitizeVector(startEuler));
    }

    public static Vector3 ComputeHingeDeltaEuler(
      HingeAxis hingeAxes,
      Vector3 maxEuler,
      SwivelComponent.HingeDirection xDir = SwivelComponent.HingeDirection.Forward,
      SwivelComponent.HingeDirection yDir = SwivelComponent.HingeDirection.Forward,
      SwivelComponent.HingeDirection zDir = SwivelComponent.HingeDirection.Forward)
    {
      var sanitizedMax = SanitizeVector(maxEuler);
      var delta = Vector3.zero;
      if ((hingeAxes & HingeAxis.X) != 0)
        delta.x = (xDir == SwivelComponent.HingeDirection.Forward ? 1f : -1f) * sanitizedMax.x;
      if ((hingeAxes & HingeAxis.Y) != 0)
        delta.y = (yDir == SwivelComponent.HingeDirection.Forward ? 1f : -1f) * sanitizedMax.y;
      if ((hingeAxes & HingeAxis.Z) != 0)
        delta.z = (zDir == SwivelComponent.HingeDirection.Forward ? 1f : -1f) * sanitizedMax.z;
      return delta;
    }

    /// <summary>
    /// Computes local rotation at parametric <paramref name="progress"/> in [0..1].
    /// At progress 0 returns <c>Quaternion.Euler(startEuler)</c>.
    /// At progress 1 returns <c>Quaternion.Euler(startEuler) * Quaternion.Euler(hingeDelta)</c>.
    /// Sweeping 1 -> 0 unwinds along the exact reverse path without shortest-arc shortcuts.
    /// </summary>
    public static Quaternion EvaluateRotation(
      Vector3 startEuler,
      HingeAxis hingeAxes,
      Vector3 maxEuler,
      float progress,
      SwivelComponent.HingeDirection xDir = SwivelComponent.HingeDirection.Forward,
      SwivelComponent.HingeDirection yDir = SwivelComponent.HingeDirection.Forward,
      SwivelComponent.HingeDirection zDir = SwivelComponent.HingeDirection.Forward)
    {
      var clampedProgress = Mathf.Clamp01(SanitizeFloat(progress));
      var startRot = GetStartLocalRotation(startEuler);
      var hingeDelta = ComputeHingeDeltaEuler(hingeAxes, maxEuler, xDir, yDir, zDir);
      return startRot * Quaternion.Euler(hingeDelta * clampedProgress);
    }

    public static float EvaluateProgress(float fromProgress, float toProgress, float t)
    {
      var from = Mathf.Clamp01(SanitizeFloat(fromProgress));
      var to = Mathf.Clamp01(SanitizeFloat(toProgress));
      var clampedT = Mathf.Clamp01(SanitizeFloat(t));
      return Mathf.Clamp01(Mathf.Lerp(from, to, clampedT));
    }

    public static float GetRestProgress(MotionState state)
    {
      return state is MotionState.AtTarget or MotionState.ToTarget ? 1f : 0f;
    }

    public static float ComputeMotionDuration(SwivelCustomConfig? config, MotionState direction)
    {
      if (config == null) return MinDurationSeconds;

      var normalizedSpeed = SwivelInterpolationCore.Normalize(config.InterpolationSpeed);
      var moveDuration = MinDurationSeconds;
      var rotateDuration = MinDurationSeconds;

      if (UsesMove(config.Mode))
      {
        var moveSpeed = Mathf.Max(normalizedSpeed * MoveDurationMultiplier, MinSpeedEpsilon);
        var startPos = GetStartLocalPosition(config.StartPosition);
        var targetPos = GetTargetLocalPosition(config.StartPosition, config.MovementOffset);
        var from = direction == MotionState.ToTarget ? startPos : targetPos;
        var to = direction == MotionState.ToTarget ? targetPos : startPos;
        var distance = Vector3.Distance(from, to);
        moveDuration = Mathf.Max(distance / moveSpeed, MinDurationSeconds);
      }

      if (UsesRotate(config.Mode))
      {
        var rotateSpeed = Mathf.Max(normalizedSpeed * RotateDurationMultiplier, MinSpeedEpsilon);
        var hingeDelta = ComputeHingeDeltaEuler(config.HingeAxes, config.MaxEuler);
        var angularTravelDegrees = hingeDelta.magnitude;
        rotateDuration = Mathf.Max(angularTravelDegrees / rotateSpeed, MinDurationSeconds);
      }

      if (UsesMove(config.Mode) || UsesRotate(config.Mode))
      {
        return Mathf.Max(moveDuration, rotateDuration);
      }

      return MinDurationSeconds;
    }
  }
}
