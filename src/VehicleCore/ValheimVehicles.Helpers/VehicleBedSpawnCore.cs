using UnityEngine;

namespace ValheimVehicles.Helpers;

/// <summary>
/// Pure C# helpers for keeping a moving vehicle or swivel bed recognized as the
/// player's active spawn point and throttling lookups while hovering non-current beds.
/// </summary>
public static class VehicleBedSpawnCore
{
  public const float DefaultLookupCacheTtlSeconds = 1f;
  public const float DefaultRefreshMinSqrDistance = 0.25f;

  public static bool IsMountedVehicleBed(int vehicleParentId, int swivelParentId)
  {
    return vehicleParentId != 0 || swivelParentId != 0;
  }

  public static bool ShouldRefreshCustomSpawnPoint(
    bool hasCustomSpawnPoint,
    Vector3 currentCustomSpawnPoint,
    Vector3 liveBedSpawnPoint,
    float minSqrDistance = DefaultRefreshMinSqrDistance)
  {
    if (!TeleportTargetTrackingCore.IsFinite(liveBedSpawnPoint))
    {
      return false;
    }

    if (!hasCustomSpawnPoint || !TeleportTargetTrackingCore.IsFinite(currentCustomSpawnPoint))
    {
      return true;
    }

    var safeMinSqr = float.IsNaN(minSqrDistance) || float.IsInfinity(minSqrDistance) || minSqrDistance < 0f
      ? DefaultRefreshMinSqrDistance
      : minSqrDistance;

    return (liveBedSpawnPoint - currentCustomSpawnPoint).sqrMagnitude >= safeMinSqr;
  }

  public static bool IsCacheEntryValid(
    bool hasCachedEntry,
    ZDOID cachedBedId,
    ZDOID bedId,
    ZDOID cachedPlayerId,
    ZDOID playerId,
    float cachedAt,
    float now,
    float ttlSeconds = DefaultLookupCacheTtlSeconds)
  {
    if (!hasCachedEntry || cachedBedId != bedId || cachedPlayerId != playerId)
    {
      return false;
    }

    if (float.IsNaN(cachedAt) || float.IsInfinity(cachedAt) ||
        float.IsNaN(now) || float.IsInfinity(now))
    {
      return false;
    }

    var safeTtl = float.IsNaN(ttlSeconds) || float.IsInfinity(ttlSeconds) || ttlSeconds <= 0f
      ? DefaultLookupCacheTtlSeconds
      : ttlSeconds;

    var age = now - cachedAt;
    return age >= 0f && age < safeTtl;
  }
}
