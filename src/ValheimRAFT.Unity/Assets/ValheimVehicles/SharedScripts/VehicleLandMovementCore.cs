using UnityEngine;

namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Pure C# physics helpers for land vehicle idle/anchored slope holding.
  /// </summary>
  public static class VehicleLandMovementCore
  {
    public const float DefaultSlopeGravityCompensation = 1.0f;

    public static bool ShouldApplyIdleStop(bool isIdleInput, bool isBraking)
    {
      return isIdleInput || isBraking;
    }

    public static Vector3 ComputeIdleSlopeGravityCounterForce(Vector3 gravity, Vector3 groundNormal)
    {
      var normal = groundNormal.sqrMagnitude > 0.000001f
        ? groundNormal.normalized
        : Vector3.up;

      var slopeGravity = Vector3.ProjectOnPlane(gravity, normal);
      return slopeGravity.sqrMagnitude > 0.000001f ? -slopeGravity : Vector3.zero;
    }

    public static Vector3 ComputeIdleStopPlanarVelocity(
      Vector3 idleStartPlanarVelocity,
      float elapsedSeconds,
      float durationSeconds)
    {
      var t = durationSeconds <= 0f
        ? 1f
        : Mathf.Clamp01(elapsedSeconds / durationSeconds);

      return Vector3.Lerp(idleStartPlanarVelocity, Vector3.zero, t);
    }
  }
}
