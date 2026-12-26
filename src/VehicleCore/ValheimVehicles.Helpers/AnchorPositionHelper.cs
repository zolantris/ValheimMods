using UnityEngine;

namespace ValheimVehicles.Helpers;

/// <summary>
/// Pure math helpers for keeping an anchor rigidbody/transform synced directly
/// below its anchor prefab (holder) along world-down at ground depth, even if
/// the vehicle tilts or rotates.
/// </summary>
public static class AnchorPositionHelper
{
  public const float DefaultShiftThresholdSqr = 0.0001f;
  public const float DefaultRotationDotThreshold = 0.9999f;

  /// <summary>
  /// Computes the world position of the anchor holder, preferring the live
  /// transform position when available and falling back to vehicle position +
  /// local MBPosition offset for immediate lookup before parenting completes.
  /// </summary>
  public static Vector3 ResolveHolderWorldPosition(
    Vector3 holderTransformPosition,
    bool hasVehiclePose,
    Vector3 vehiclePosition,
    Quaternion vehicleRotation,
    Vector3 mbLocalPosition)
  {
    if (hasVehiclePose)
    {
      return vehiclePosition + vehicleRotation * mbLocalPosition;
    }

    return holderTransformPosition;
  }

  /// <summary>
  /// Computes the world position of the anchor's start point below the holder.
  /// </summary>
  public static Vector3 ComputeAnchorStartWorldPosition(
    Vector3 holderWorldPosition,
    Quaternion holderWorldRotation,
    Vector3 anchorStartLocalPosition)
  {
    return holderWorldPosition + holderWorldRotation * anchorStartLocalPosition;
  }

  /// <summary>
  /// Computes the world-down unit vector expressed in the holder's local space.
  /// </summary>
  public static Vector3 ComputeLocalDownDirection(Quaternion holderWorldRotation)
  {
    var inv = new Quaternion(
      -holderWorldRotation.x,
      -holderWorldRotation.y,
      -holderWorldRotation.z,
      holderWorldRotation.w);
    var sqrLen = inv.x * inv.x + inv.y * inv.y + inv.z * inv.z + inv.w * inv.w;
    if (sqrLen <= 1e-8f || float.IsNaN(sqrLen) || float.IsInfinity(sqrLen))
    {
      return Vector3.down;
    }

    var invLen = 1f / Mathf.Sqrt(sqrLen);
    inv.x *= invLen;
    inv.y *= invLen;
    inv.z *= invLen;
    inv.w *= invLen;
    return inv * Vector3.down;
  }

  /// <summary>
  /// Computes the vertical drop distance from the anchor start point to ground,
  /// clamped to [minDropDistance, maxDropDistance]. Non-finite inputs return
  /// minDropDistance.
  /// </summary>
  public static float ComputeClampedDropDistance(
    float anchorStartWorldY,
    float groundHeight,
    float minDropDistance,
    float maxDropDistance)
  {
    var safeMin = float.IsNaN(minDropDistance) || float.IsInfinity(minDropDistance)
      ? 0f
      : Mathf.Max(0f, minDropDistance);
    var safeMax = float.IsNaN(maxDropDistance) || float.IsInfinity(maxDropDistance)
      ? safeMin
      : Mathf.Max(safeMin, maxDropDistance);

    if (float.IsNaN(anchorStartWorldY) || float.IsInfinity(anchorStartWorldY) ||
        float.IsNaN(groundHeight) || float.IsInfinity(groundHeight))
    {
      return safeMin;
    }

    var rawDistance = anchorStartWorldY - groundHeight;
    return Mathf.Clamp(rawDistance, safeMin, safeMax);
  }

  /// <summary>
  /// Computes the target local position of the anchor directly below the holder
  /// along world-down at the given clamped drop distance. Even if the vehicle
  /// pitches or rolls, the anchor hangs straight down instead of swinging
  /// horizontally.
  /// </summary>
  public static Vector3 ComputeAnchoredLocalPosition(
    Vector3 anchorStartLocalPosition,
    Quaternion holderWorldRotation,
    float anchorStartWorldY,
    float groundHeight,
    float maxDropDistance)
  {
    var dropDistance = ComputeClampedDropDistance(
      anchorStartWorldY,
      groundHeight,
      0f,
      maxDropDistance);

    var localDown = ComputeLocalDownDirection(holderWorldRotation);
    return anchorStartLocalPosition + localDown * dropDistance;
  }

  /// <summary>
  /// Projects the anchor's current local offset onto the world-down axis below
  /// the holder and clamps its depth to [0, maxDropDistance], preventing
  /// horizontal drift or flying out when the vehicle rotates.
  /// </summary>
  public static Vector3 AlignLocalPositionBelowHolder(
    Vector3 currentLocalPosition,
    Vector3 anchorStartLocalPosition,
    Quaternion holderWorldRotation,
    float maxDropDistance)
  {
    var safeMax = float.IsNaN(maxDropDistance) || float.IsInfinity(maxDropDistance)
      ? 0f
      : Mathf.Max(0f, maxDropDistance);

    var localDown = ComputeLocalDownDirection(holderWorldRotation);
    var offset = currentLocalPosition - anchorStartLocalPosition;
    var depth = Vector3.Dot(offset, localDown);
    var clampedDepth = float.IsNaN(depth) || float.IsInfinity(depth)
      ? 0f
      : Mathf.Clamp(depth, 0f, safeMax);

    return anchorStartLocalPosition + localDown * clampedDepth;
  }

  /// <summary>
  /// Returns true when the anchor has not yet synced or the holder position or
  /// rotation has shifted beyond threshold.
  /// </summary>
  public static bool HasHolderShifted(
    bool hasSyncedOnce,
    Vector3 currentHolderPosition,
    Vector3 lastSyncedHolderPosition,
    Quaternion currentHolderRotation,
    Quaternion lastSyncedHolderRotation,
    float shiftThresholdSqr = DefaultShiftThresholdSqr)
  {
    if (!hasSyncedOnce)
    {
      return true;
    }

    var safeThreshold = float.IsNaN(shiftThresholdSqr) || shiftThresholdSqr < 0f
      ? DefaultShiftThresholdSqr
      : shiftThresholdSqr;

    if ((currentHolderPosition - lastSyncedHolderPosition).sqrMagnitude > safeThreshold)
    {
      return true;
    }

    var dot = Mathf.Abs(
      currentHolderRotation.x * lastSyncedHolderRotation.x +
      currentHolderRotation.y * lastSyncedHolderRotation.y +
      currentHolderRotation.z * lastSyncedHolderRotation.z +
      currentHolderRotation.w * lastSyncedHolderRotation.w);
    return dot < DefaultRotationDotThreshold;
  }

  /// <summary>
  /// Returns true when the anchor's current local position has drifted from the
  /// expected target local position beyond the squared threshold.
  /// </summary>
  public static bool HasAnchorDrifted(
    Vector3 currentAnchorLocalPosition,
    Vector3 targetAnchorLocalPosition,
    float shiftThresholdSqr = DefaultShiftThresholdSqr)
  {
    var safeThreshold = float.IsNaN(shiftThresholdSqr) || shiftThresholdSqr < 0f
      ? DefaultShiftThresholdSqr
      : shiftThresholdSqr;

    return (currentAnchorLocalPosition - targetAnchorLocalPosition).sqrMagnitude > safeThreshold;
  }
}
