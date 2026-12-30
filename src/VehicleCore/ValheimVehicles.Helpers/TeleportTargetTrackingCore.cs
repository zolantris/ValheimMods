using UnityEngine;

namespace ValheimVehicles.Helpers;

/// <summary>
/// Pure C# helpers for keeping a teleporting player's position and ZNet reference position
/// synchronized with a moving portal (or its parent vehicle) while the destination zone loads.
/// </summary>
public static class TeleportTargetTrackingCore
{
  public const float DefaultExitDistance = 1f;
  public const float ReferenceUpdateThresholdSqr = 4f;

  public static bool ShouldTrackVehiclePortal(int parentVehicleId)
  {
    return parentVehicleId != 0;
  }

  /// <summary>
  /// Returns true only when a loaded portal instance is genuinely mounted on its live parent vehicle
  /// rather than left stranded/unparented in the scene after the vehicle unloaded.
  /// </summary>
  public static bool IsPortalMountedOnLoadedVehicle(
    bool hasPortalInstance,
    bool hasVehicleInstance,
    bool isPortalChildOfVehicle)
  {
    return hasPortalInstance && hasVehicleInstance && isPortalChildOfVehicle;
  }

  public static (Vector3 ExitPosition, Quaternion ExitRotation) ComputeVehiclePortalExitPose(
    Vector3 vehiclePosition,
    Quaternion vehicleRotation,
    Vector3 localPortalPosition,
    Quaternion localPortalRotation,
    float exitDistance)
  {
    var safeVehiclePos = IsFinite(vehiclePosition) ? vehiclePosition : Vector3.zero;
    var safeVehicleRot = IsFinite(vehicleRotation) ? vehicleRotation : Quaternion.identity;
    var safeLocalPos = IsFinite(localPortalPosition) ? localPortalPosition : Vector3.zero;
    var safeLocalRot = IsFinite(localPortalRotation) ? localPortalRotation : Quaternion.identity;

    var worldPortalPos = safeVehiclePos + safeVehicleRot * safeLocalPos;
    var worldPortalRot = safeVehicleRot * safeLocalRot;
    var exitPos = ComputePortalExitPosition(worldPortalPos, worldPortalRot, exitDistance);
    return (exitPos, worldPortalRot);
  }

  /// <summary>
  /// Computes an exact vehicle-relative world pose (such as a recall beacon's <c>teleport_point</c>)
  /// without adding vanilla portal exit distance or vertical clearance.
  /// </summary>
  public static (Vector3 Position, Quaternion Rotation) ComputeVehicleDirectPose(
    Vector3 vehiclePosition,
    Quaternion vehicleRotation,
    Vector3 localPosition,
    Quaternion localRotation)
  {
    var safeVehiclePos = IsFinite(vehiclePosition) ? vehiclePosition : Vector3.zero;
    var safeVehicleRot = IsFinite(vehicleRotation) ? vehicleRotation : Quaternion.identity;
    var safeLocalPos = IsFinite(localPosition) ? localPosition : Vector3.zero;
    var safeLocalRot = IsFinite(localRotation) ? localRotation : Quaternion.identity;

    return (safeVehiclePos + safeVehicleRot * safeLocalPos, safeVehicleRot * safeLocalRot);
  }

  public static Vector3 ComputePortalExitPosition(
    Vector3 position,
    Quaternion rotation,
    float exitDistance)
  {
    var safePos = IsFinite(position) ? position : Vector3.zero;
    var safeRot = IsFinite(rotation) ? rotation : Quaternion.identity;
    var safeExit = float.IsNaN(exitDistance) || float.IsInfinity(exitDistance) || exitDistance < 0f
      ? DefaultExitDistance
      : exitDistance;

    var forward = safeRot * Vector3.forward;
    if (!IsFinite(forward))
    {
      forward = Vector3.forward;
    }

    return safePos + forward * safeExit + Vector3.up;
  }

  public static (Vector3 ExitPosition, Quaternion Rotation) ResolveLiveTarget(
    Vector3? loadedPosition,
    Quaternion? loadedRotation,
    Vector3 zdoPosition,
    Quaternion zdoRotation,
    float exitDistance,
    bool isTeleportWorld = true)
  {
    var hasLoadedPos = loadedPosition.HasValue && IsFinite(loadedPosition.Value);
    var position = hasLoadedPos
      ? loadedPosition!.Value
      : (IsFinite(zdoPosition) ? zdoPosition : Vector3.zero);

    var hasLoadedRot = loadedRotation.HasValue && IsFinite(loadedRotation.Value);
    var rotation = hasLoadedRot
      ? loadedRotation!.Value
      : (IsFinite(zdoRotation) ? zdoRotation : Quaternion.identity);

    var exitPos = isTeleportWorld
      ? ComputePortalExitPosition(position, rotation, exitDistance)
      : position;

    return (exitPos, rotation);
  }

  public static bool ShouldAdvanceReferencePosition(
    Vector3 currentReferencePosition,
    Vector3 targetPosition,
    float thresholdSqr = ReferenceUpdateThresholdSqr)
  {
    if (!IsFinite(targetPosition)) return false;
    if (!IsFinite(currentReferencePosition)) return true;

    var safeThreshold = float.IsNaN(thresholdSqr) || float.IsInfinity(thresholdSqr) || thresholdSqr < 0f
      ? ReferenceUpdateThresholdSqr
      : thresholdSqr;

    return (targetPosition - currentReferencePosition).sqrMagnitude >= safeThreshold;
  }

  public static bool IsFinite(Vector3 v)
  {
    return !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
             float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
  }

  public static bool IsFinite(Quaternion q)
  {
    return !(float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w) ||
             float.IsInfinity(q.x) || float.IsInfinity(q.y) || float.IsInfinity(q.z) || float.IsInfinity(q.w));
  }

  /// <summary>
  /// Converts Unity ZXY Euler angles (in degrees) to a normalized <see cref="Quaternion"/>
  /// without relying on Unity native icalls.
  /// </summary>
  public static Quaternion FromEulerDegrees(Vector3 eulerDegrees)
  {
    if (!IsFinite(eulerDegrees)) return Quaternion.identity;

    const float halfDegToRad = Mathf.Deg2Rad * 0.5f;
    var hx = eulerDegrees.x * halfDegToRad;
    var hy = eulerDegrees.y * halfDegToRad;
    var hz = eulerDegrees.z * halfDegToRad;

    var qx = new Quaternion(Mathf.Sin(hx), 0f, 0f, Mathf.Cos(hx));
    var qy = new Quaternion(0f, Mathf.Sin(hy), 0f, Mathf.Cos(hy));
    var qz = new Quaternion(0f, 0f, Mathf.Sin(hz), Mathf.Cos(hz));

    var q = qy * qx * qz;
    return NormalizeSafe(q);
  }

  /// <summary>
  /// Returns the normalized inverse of a quaternion without calling native Unity icalls.
  /// </summary>
  public static Quaternion InverseSafe(Quaternion q)
  {
    var normalized = NormalizeSafe(q);
    return new Quaternion(-normalized.x, -normalized.y, -normalized.z, normalized.w);
  }

  /// <summary>
  /// Normalizes a quaternion safely, falling back to <see cref="Quaternion.identity"/>
  /// for non-finite or zero-length inputs.
  /// </summary>
  public static Quaternion NormalizeSafe(Quaternion q)
  {
    if (!IsFinite(q)) return Quaternion.identity;
    var sqrMag = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
    if (sqrMag < 1e-8f) return Quaternion.identity;
    var invMag = 1f / Mathf.Sqrt(sqrMag);
    return new Quaternion(q.x * invMag, q.y * invMag, q.z * invMag, q.w * invMag);
  }

  /// <summary>
  /// Extracts an upright yaw-only rotation from a 3D rotation so teleporting characters
  /// always stand upright even when arriving on a pitched or leaning vehicle.
  /// </summary>
  public static Quaternion ExtractUprightYawRotation(Quaternion rotation)
  {
    var safeRot = NormalizeSafe(rotation);
    var forward = safeRot * Vector3.forward;
    if (!IsFinite(forward)) return Quaternion.identity;

    var flatSqr = forward.x * forward.x + forward.z * forward.z;
    if (flatSqr < 1e-6f) return Quaternion.identity;

    var halfYaw = Mathf.Atan2(forward.x, forward.z) * 0.5f;
    return new Quaternion(0f, Mathf.Sin(halfYaw), 0f, Mathf.Cos(halfYaw));
  }
}
