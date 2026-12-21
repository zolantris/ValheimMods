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
}
