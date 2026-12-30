using UnityEngine;

namespace DynamicLocations.Controllers;

public enum BedSpawnSyncAction
{
  Wait = 0,
  RequestOwnerMark = 1,
  ClaimOwnershipAndMark = 2,
  SaveNow = 3,
  TimedOut = 4
}

public struct BedSpawnSyncState
{
  public float Elapsed;
  public float SinceLastRequest;
  public float ReadyHoldElapsed;
}

/// <summary>
/// Pure C# guards and state machine for waiting until a bed is owned by the local player
/// and marked by its ZDO owner before persisting the player's DynamicLocations spawn point.
/// </summary>
public static class BedSpawnSyncCore
{
  public const float DefaultTimeoutSeconds = 15f;
  public const float DefaultClaimAfterSeconds = 6f;
  public const float DefaultRetryIntervalSeconds = 2f;
  public const float DefaultNonOwnerHoldSeconds = 1f;
  public const float DefaultMaxSpawnPointDistance = 0.5f;

  public static bool ShouldTrackBedInteraction(
    bool repeat,
    bool alt,
    bool inInterior,
    bool hasCustomSpawnPoint,
    Vector3 customSpawnPoint,
    Vector3 bedSpawnPoint,
    float maxDistance = DefaultMaxSpawnPointDistance)
  {
    if (repeat || alt || inInterior || !hasCustomSpawnPoint)
    {
      return false;
    }

    if (!PlayerSpawnPositionCore.IsFinite(customSpawnPoint) ||
        !PlayerSpawnPositionCore.IsFinite(bedSpawnPoint))
    {
      return false;
    }

    var safeMaxDist = float.IsNaN(maxDistance) || float.IsInfinity(maxDistance) || maxDistance < 0f
      ? DefaultMaxSpawnPointDistance
      : maxDistance;

    return (customSpawnPoint - bedSpawnPoint).sqrMagnitude <= safeMaxDist * safeMaxDist;
  }

  public static bool IsBedSpawnReady(
    bool isBedMine,
    int dynamicPointFlag,
    bool hasPersistentId)
  {
    return isBedMine && dynamicPointFlag == 1 && hasPersistentId;
  }

  public static BedSpawnSyncAction Step(
    ref BedSpawnSyncState state,
    float deltaTime,
    bool isZdoOwner,
    bool isReady,
    float timeoutSeconds = DefaultTimeoutSeconds,
    float claimAfterSeconds = DefaultClaimAfterSeconds,
    float retryIntervalSeconds = DefaultRetryIntervalSeconds,
    float nonOwnerHoldSeconds = DefaultNonOwnerHoldSeconds)
  {
    var safeDt = float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime < 0f
      ? 0f
      : deltaTime;
    var safeTimeout = float.IsNaN(timeoutSeconds) || float.IsInfinity(timeoutSeconds) || timeoutSeconds <= 0f
      ? DefaultTimeoutSeconds
      : timeoutSeconds;
    var safeClaimAfter = float.IsNaN(claimAfterSeconds) || float.IsInfinity(claimAfterSeconds) || claimAfterSeconds < 0f
      ? DefaultClaimAfterSeconds
      : claimAfterSeconds;
    var safeRetryEvery = float.IsNaN(retryIntervalSeconds) || float.IsInfinity(retryIntervalSeconds) || retryIntervalSeconds <= 0f
      ? DefaultRetryIntervalSeconds
      : retryIntervalSeconds;
    var requiredHold = isZdoOwner
      ? 0f
      : (float.IsNaN(nonOwnerHoldSeconds) || float.IsInfinity(nonOwnerHoldSeconds) || nonOwnerHoldSeconds < 0f
          ? DefaultNonOwnerHoldSeconds
          : nonOwnerHoldSeconds);

    if (state.Elapsed >= safeTimeout)
    {
      return BedSpawnSyncAction.TimedOut;
    }

    if (isReady)
    {
      if (requiredHold <= 0f)
      {
        return BedSpawnSyncAction.SaveNow;
      }

      state.ReadyHoldElapsed += safeDt;
      if (state.ReadyHoldElapsed >= requiredHold)
      {
        return BedSpawnSyncAction.SaveNow;
      }

      state.Elapsed += safeDt;
      return BedSpawnSyncAction.Wait;
    }

    state.ReadyHoldElapsed = 0f;
    state.SinceLastRequest += safeDt;

    var action = BedSpawnSyncAction.Wait;
    if (state.SinceLastRequest >= safeRetryEvery)
    {
      state.SinceLastRequest = 0f;
      action = !isZdoOwner && state.Elapsed >= safeClaimAfter
        ? BedSpawnSyncAction.ClaimOwnershipAndMark
        : BedSpawnSyncAction.RequestOwnerMark;
    }

    state.Elapsed += safeDt;
    return action;
  }
}
