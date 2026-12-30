// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace ValheimVehicles.SharedScripts.EdgeClimb
{
  /// <summary>
  /// Pure C# 9.0 surface-normal validation, grab eligibility, tangent-frame construction,
  /// and hull-facing orientation math for convex-hull vehicle edge climbing.
  /// </summary>
  public static class EdgeClimbSurfaceCore
  {
    private const float EpsilonSqr = 1e-6f;

    public static bool IsFinite(float value)
    {
      return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public static bool IsFinite(Vector3 value)
    {
      return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }

    public static bool IsFinite(Vector2 value)
    {
      return IsFinite(value.x) && IsFinite(value.y);
    }

    public static bool TryNormalize(Vector3 vector, out Vector3 normalized)
    {
      if (!IsFinite(vector))
      {
        normalized = Vector3.zero;
        return false;
      }

      var sqrMag = vector.sqrMagnitude;
      if (sqrMag <= EpsilonSqr)
      {
        normalized = Vector3.zero;
        return false;
      }

      normalized = vector / Mathf.Sqrt(sqrMag);
      return true;
    }

    public static bool IsClimbableNormal(Vector3 localNormal, float minUpDot, float maxUpDot)
    {
      if (!TryNormalize(localNormal, out var normalized))
      {
        return false;
      }

      var upDot = Vector3.Dot(normalized, Vector3.up);
      return upDot >= minUpDot && upDot <= maxUpDot;
    }

    public static bool IsTopDeckNormal(Vector3 localNormal, float maxUpDot)
    {
      if (!TryNormalize(localNormal, out var normalized))
      {
        return false;
      }

      return Vector3.Dot(normalized, Vector3.up) > maxUpDot;
    }

    public static bool IsUndersideNormal(Vector3 localNormal, float minUpDot)
    {
      if (!TryNormalize(localNormal, out var normalized))
      {
        return false;
      }

      return Vector3.Dot(normalized, Vector3.up) < minUpDot;
    }

    public static bool CanInitiateGrab(
      bool isEnabled,
      bool isSwimming,
      bool hasCompetingInteractionHandler,
      bool isDead,
      bool isAttached,
      bool isSitting,
      bool isDodging,
      bool isUiBlocking,
      float timeSinceLastDetach,
      float regrabCooldownSeconds,
      float surfaceDistance,
      float maxDetectDistance,
      Vector3 localNormal,
      float minUpDot,
      float maxUpDot,
      float relativeSpeed,
      float maxRelativeGrabSpeed)
    {
      if (!isEnabled || !isSwimming || hasCompetingInteractionHandler)
      {
        return false;
      }

      if (isDead || isAttached || isSitting || isDodging || isUiBlocking)
      {
        return false;
      }

      if (!IsFinite(timeSinceLastDetach) || !IsFinite(regrabCooldownSeconds) ||
          timeSinceLastDetach < regrabCooldownSeconds)
      {
        return false;
      }

      if (!IsFinite(surfaceDistance) || !IsFinite(maxDetectDistance) ||
          surfaceDistance < 0f || maxDetectDistance <= 0f || surfaceDistance > maxDetectDistance)
      {
        return false;
      }

      if (!IsFinite(relativeSpeed))
      {
        return false;
      }

      if (IsFinite(maxRelativeGrabSpeed) && maxRelativeGrabSpeed > 0f &&
          relativeSpeed > maxRelativeGrabSpeed)
      {
        return false;
      }

      return IsClimbableNormal(localNormal, minUpDot, maxUpDot);
    }

    public static EdgeClimbTangentFrame BuildTangentFrame(Vector3 localNormal)
    {
      if (!TryNormalize(localNormal, out var normal))
      {
        return default;
      }

      var upProj = Vector3.ProjectOnPlane(Vector3.up, normal);
      if (!TryNormalize(upProj, out var upTangent))
      {
        upTangent = Vector3.ProjectOnPlane(Vector3.forward, normal).normalized;
      }

      // In Unity's left-handed coordinate system, Cross(outwardNormal, upTangent) points
      // to the climbing player's right when facing into the hull (-outwardNormal).
      var rightTangent = Vector3.Cross(normal, upTangent).normalized;

      // Re-orthogonalize upTangent so floating-point drift never accumulates.
      upTangent = Vector3.Cross(rightTangent, normal).normalized;

      return new EdgeClimbTangentFrame
      {
        IsValid = true,
        Normal = normal,
        UpTangent = upTangent,
        RightTangent = rightTangent
      };
    }

    public static Quaternion ComputeFacingRotation(Vector3 localNormal)
    {
      if (!TryNormalize(localNormal, out var normal))
      {
        return Quaternion.identity;
      }

      var horizontalFacing = Vector3.ProjectOnPlane(-normal, Vector3.up);
      if (!TryNormalize(horizontalFacing, out var forward))
      {
        forward = -normal;
      }

      return Quaternion.LookRotation(forward, Vector3.up);
    }

    public static Quaternion SmoothFacingRotation(
      Quaternion currentLocalRotation,
      Vector3 targetLocalNormal,
      float turnSpeedDegPerSec,
      float deltaTime)
    {
      var target = ComputeFacingRotation(targetLocalNormal);
      if (!IsFinite(turnSpeedDegPerSec) || !IsFinite(deltaTime) ||
          turnSpeedDegPerSec <= 0f || deltaTime <= 0f)
      {
        return currentLocalRotation;
      }

      var angle = Quaternion.Angle(currentLocalRotation, target);
      if (angle <= 0.01f)
      {
        return target;
      }

      var step = Mathf.Clamp01((turnSpeedDegPerSec * deltaTime) / angle);
      return Quaternion.Slerp(currentLocalRotation, target, step);
    }

    public static Vector3 ComputeStandOffPosition(Vector3 localPoint, Vector3 localNormal, float standOff)
    {
      if (!IsFinite(localPoint))
      {
        return Vector3.zero;
      }

      if (!TryNormalize(localNormal, out var normal) || !IsFinite(standOff) || standOff <= 0f)
      {
        return localPoint;
      }

      return localPoint + normal * standOff;
    }
  }
}
