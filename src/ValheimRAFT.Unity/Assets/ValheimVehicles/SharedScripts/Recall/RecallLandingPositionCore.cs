// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;

namespace ValheimVehicles.SharedScripts.Recall
{
  public enum RecallLandingSource
  {
    BeaconPad = 0,
    HelmOffset = 1,
    DeckRaycast = 2,
    SafeAboveRoot = 3
  }

  /// <summary>
  /// Pure C# 9.0 landing position priority resolver:
  /// 1. Recall Beacon pad offset
  /// 2. Steering wheel / helm deck offset
  /// 3. Downward raycast hit onto vehicle deck
  /// 4. Safe fallback above vehicle root
  /// </summary>
  public static class RecallLandingPositionCore
  {
    public const float DefaultBeaconVerticalOffset = 0.35f;
    public const float DefaultHelmVerticalOffset = 0.25f;
    public const float DefaultDeckRaycastClearance = 0.2f;
    public const float DefaultSafeAboveRootOffset = 2.5f;

    /// <summary>
    /// Computes the vehicle-local landing pose for a recall beacon.
    /// When the beacon prefab defines a <c>teleport_point</c> child, transforms that local pose
    /// by the beacon's vehicle-local position and rotation; otherwise falls back to the beacon
    /// origin plus <see cref="DefaultBeaconVerticalOffset"/>.
    /// </summary>
    public static void ComputeBeaconTeleportLocalPose(
      Vector3 beaconLocalPosition,
      Quaternion beaconLocalRotation,
      bool hasTeleportPoint,
      Vector3 teleportPointLocalPosition,
      Quaternion teleportPointLocalRotation,
      out Vector3 effectiveLocalPosition,
      out Quaternion effectiveLocalRotation)
    {
      var safeBeaconPos = SanitizeVector(beaconLocalPosition, Vector3.zero);
      var safeBeaconRot = SanitizeRotation(beaconLocalRotation);

      if (hasTeleportPoint && IsFinite(teleportPointLocalPosition))
      {
        var safeTpRot = SanitizeRotation(teleportPointLocalRotation);
        effectiveLocalPosition = safeBeaconPos + safeBeaconRot * teleportPointLocalPosition;
        effectiveLocalRotation = safeBeaconRot * safeTpRot;
        return;
      }

      effectiveLocalPosition = safeBeaconPos + Vector3.up * DefaultBeaconVerticalOffset;
      effectiveLocalRotation = safeBeaconRot;
    }

    public static Vector3 ResolveLandingPosition(
      Vector3 vehicleRootPosition,
      Quaternion vehicleRootRotation,
      bool hasBeaconLocalOffset,
      Vector3 beaconLocalOffset,
      bool hasHelmLocalOffset,
      Vector3 helmLocalOffset,
      bool hasDeckRaycastHit,
      Vector3 deckRaycastWorldPoint,
      float safeAboveRootOffset,
      out RecallLandingSource source)
    {
      return ResolveLandingPosition(
        vehicleRootPosition,
        vehicleRootRotation,
        hasBeaconLocalOffset,
        beaconLocalOffset,
        false,
        hasHelmLocalOffset,
        helmLocalOffset,
        hasDeckRaycastHit,
        deckRaycastWorldPoint,
        safeAboveRootOffset,
        out source);
    }

    public static Vector3 ResolveLandingPosition(
      Vector3 vehicleRootPosition,
      Quaternion vehicleRootRotation,
      bool hasBeaconLocalOffset,
      Vector3 beaconLocalOffset,
      bool beaconOffsetIncludesTeleportPoint,
      bool hasHelmLocalOffset,
      Vector3 helmLocalOffset,
      bool hasDeckRaycastHit,
      Vector3 deckRaycastWorldPoint,
      float safeAboveRootOffset,
      out RecallLandingSource source)
    {
      var safeRoot = SanitizeVector(vehicleRootPosition, Vector3.zero);
      var safeRot = SanitizeRotation(vehicleRootRotation);
      var safeFallbackHeight = float.IsNaN(safeAboveRootOffset) || float.IsInfinity(safeAboveRootOffset) || safeAboveRootOffset < 0.5f
        ? DefaultSafeAboveRootOffset
        : safeAboveRootOffset;

      if (hasBeaconLocalOffset && IsFinite(beaconLocalOffset))
      {
        source = RecallLandingSource.BeaconPad;
        var worldPos = safeRoot + safeRot * beaconLocalOffset;
        return beaconOffsetIncludesTeleportPoint
          ? worldPos
          : worldPos + Vector3.up * DefaultBeaconVerticalOffset;
      }

      if (hasHelmLocalOffset && IsFinite(helmLocalOffset))
      {
        source = RecallLandingSource.HelmOffset;
        return safeRoot + safeRot * helmLocalOffset + Vector3.up * DefaultHelmVerticalOffset;
      }

      if (hasDeckRaycastHit && IsFinite(deckRaycastWorldPoint))
      {
        source = RecallLandingSource.DeckRaycast;
        return deckRaycastWorldPoint + Vector3.up * DefaultDeckRaycastClearance;
      }

      source = RecallLandingSource.SafeAboveRoot;
      return safeRoot + Vector3.up * safeFallbackHeight;
    }

    public static bool IsFinite(Vector3 v)
    {
      return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
             !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
             !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }

    private static Vector3 SanitizeVector(Vector3 v, Vector3 fallback)
    {
      return IsFinite(v) ? v : fallback;
    }

    private static Quaternion SanitizeRotation(Quaternion q)
    {
      var sqrMag = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
      if (float.IsNaN(sqrMag) || float.IsInfinity(sqrMag) || sqrMag < 0.0001f)
      {
        return Quaternion.identity;
      }

      return q;
    }
  }
}
