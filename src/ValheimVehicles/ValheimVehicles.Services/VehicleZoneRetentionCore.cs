using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure policy helpers for preventing active vehicles, vehicle pieces, and swivel pieces
/// from being prematurely unloaded by <see cref="ZNetScene.RemoveObjects"/> or sector-invalidated
/// by <see cref="ZDO.InvalidateSector"/> during high-speed travel on dedicated servers.
/// </summary>
public static class VehicleZoneRetentionCore
{
  /// <summary>
  /// Minimum world-space radius (meters) around a live vehicle transform within which an
  /// associated local player keeps the vehicle retained even if its ZDO sector lags behind.
  /// </summary>
  public const float MinOccupiedRetentionRadius = 128f;

  /// <summary>
  /// Extra safety margin (meters) added to a vehicle's hull radius for very large vessels.
  /// </summary>
  public const float HullExtentRetentionPadding = 64f;

  /// <summary>
  /// Minimum distance (meters) the client's reference position must move while onboard a
  /// vehicle before triggering an early <c>ServerSyncedPlayerData</c> sync to the server.
  /// </summary>
  public const float RefPosSyncDistanceThreshold = 16f;

  public const float RefPosSyncDistanceThresholdSqr =
    RefPosSyncDistanceThreshold * RefPosSyncDistanceThreshold;

  /// <summary>
  /// Distance threshold (meters) for flushing <c>ServerSyncedPlayerData</c> during rapid
  /// movement even if the player momentarily left onboard bounds (e.g. jumping mid-flight).
  /// </summary>
  public const float FastTravelRefPosSyncDistanceThreshold = 32f;

  public const float FastTravelRefPosSyncDistanceThresholdSqr =
    FastTravelRefPosSyncDistanceThreshold * FastTravelRefPosSyncDistanceThreshold;

  /// <summary>
  /// Minimum elapsed seconds between early client reference-position syncs (max 5 Hz).
  /// </summary>
  public const float RefPosSyncMinIntervalSeconds = 0.2f;

  /// <summary>
  /// Upper bound on walking docked vehicle-on-vehicle parent chains to guard against cycles.
  /// </summary>
  public const int MaxParentChainDepth = 8;

  public static bool IsFinite(Vector3 value)
  {
    return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
           !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
           !float.IsNaN(value.z) && !float.IsInfinity(value.z);
  }

  public static float ComputeMaxRetentionRadius(float hullRadius)
  {
    if (float.IsNaN(hullRadius) || float.IsInfinity(hullRadius) || hullRadius <= 0f)
    {
      return MinOccupiedRetentionRadius;
    }

    return Mathf.Max(MinOccupiedRetentionRadius, hullRadius + HullExtentRetentionPadding);
  }

  /// <summary>
  /// Determines whether an active vehicle root should be retained in <see cref="ZNetScene"/>
  /// because the local player is actively onboard, controlling, or attached to it.
  /// </summary>
  /// <remarks>
  /// While the player is teleporting, distance is evaluated against
  /// <paramref name="teleportTargetPosition"/> so teleporting away via a shipboard portal
  /// lets the departure vehicle unload cleanly, whereas teleporting onto a moving vehicle
  /// retains it during arrival.
  /// </remarks>
  public static bool ShouldRetainOccupiedVehicle(
    bool isVehicleActive,
    bool hasLocalPlayer,
    bool isLocalPlayerDead,
    bool isLocalPlayerTeleporting,
    bool isPlayerAssociatedWithVehicle,
    bool isPlayerAttachedOrControlling,
    Vector3 playerPosition,
    Vector3 teleportTargetPosition,
    Vector3 vehiclePosition,
    float hullRadius = 0f)
  {
    if (!isVehicleActive || !hasLocalPlayer || isLocalPlayerDead || !isPlayerAssociatedWithVehicle)
    {
      return false;
    }

    if (!IsFinite(vehiclePosition))
    {
      return false;
    }

    var maxRadius = ComputeMaxRetentionRadius(hullRadius);
    var maxRadiusSqr = maxRadius * maxRadius;

    if (isLocalPlayerTeleporting)
    {
      if (!IsFinite(teleportTargetPosition))
      {
        return false;
      }

      return (teleportTargetPosition - vehiclePosition).sqrMagnitude <= maxRadiusSqr;
    }

    if (isPlayerAttachedOrControlling)
    {
      return true;
    }

    if (!IsFinite(playerPosition))
    {
      return false;
    }

    return (playerPosition - vehiclePosition).sqrMagnitude <= maxRadiusSqr;
  }

  /// <summary>
  /// Determines whether an active standalone swivel should be retained because the local player
  /// is currently standing on or attached to it.
  /// </summary>
  public static bool ShouldRetainOccupiedSwivel(
    bool isSwivelActive,
    bool hasLocalPlayer,
    bool isLocalPlayerDead,
    bool isLocalPlayerTeleporting,
    bool isPlayerAssociatedWithSwivel,
    bool isPlayerAttachedToSwivel,
    Vector3 playerPosition,
    Vector3 teleportTargetPosition,
    Vector3 swivelPosition)
  {
    return ShouldRetainOccupiedVehicle(
      isVehicleActive: isSwivelActive,
      hasLocalPlayer: hasLocalPlayer,
      isLocalPlayerDead: isLocalPlayerDead,
      isLocalPlayerTeleporting: isLocalPlayerTeleporting,
      isPlayerAssociatedWithVehicle: isPlayerAssociatedWithSwivel,
      isPlayerAttachedOrControlling: isPlayerAttachedToSwivel,
      playerPosition: playerPosition,
      teleportTargetPosition: teleportTargetPosition,
      vehiclePosition: swivelPosition,
      hullRadius: 0f);
  }

  /// <summary>
  /// Walks docked vehicle-on-vehicle parent links upward from <paramref name="startVehicleId"/>
  /// and adds each active ancestor persistent ID to <paramref name="destination"/>.
  /// </summary>
  public static void AddAncestorVehicleIds(
    int startVehicleId,
    IReadOnlyDictionary<int, int>? childToParentMap,
    ISet<int>? destination,
    Func<int, bool>? isVehicleActive)
  {
    if (startVehicleId == 0 || childToParentMap == null || destination == null || isVehicleActive == null)
    {
      return;
    }

    var currentId = startVehicleId;
    for (var depth = 0; depth < MaxParentChainDepth; depth++)
    {
      if (!childToParentMap.TryGetValue(currentId, out var parentId) || parentId == 0 || parentId == currentId)
      {
        break;
      }

      if (!isVehicleActive(parentId))
      {
        break;
      }

      if (!destination.Add(parentId))
      {
        break;
      }

      currentId = parentId;
    }
  }

  /// <summary>
  /// Evaluates whether a child ZDO should be retained based on its vehicle, swivel, or
  /// temporary-piece parent persistent IDs. Distinct predicates prevent swivel IDs from ever
  /// being checked against the vehicle instance registry.
  /// </summary>
  public static bool ShouldRetainByParentIds(
    int vehicleParentId,
    int swivelParentId,
    int tempParentId,
    Func<int, bool>? isVehicleParentActive,
    Func<int, bool>? isSwivelParentActive)
  {
    if (vehicleParentId != 0 && isVehicleParentActive != null && isVehicleParentActive(vehicleParentId))
    {
      return true;
    }

    if (swivelParentId != 0 && isSwivelParentActive != null && isSwivelParentActive(swivelParentId))
    {
      return true;
    }

    if (tempParentId != 0 && isVehicleParentActive != null && isVehicleParentActive(tempParentId))
    {
      return true;
    }

    return false;
  }

  /// <summary>
  /// Decides whether a multiplayer client should immediately send <c>ServerSyncedPlayerData</c>
  /// to refresh its <c>m_refPos</c> on the dedicated server instead of waiting for Valheim's
  /// 2-second periodic timer.
  /// </summary>
  public static bool ShouldFlushReferencePosition(
    bool isServer,
    bool hasReadyServerPeer,
    bool isPlayerOnActiveVehicle,
    Vector3 currentRefPos,
    Vector3 lastSyncedRefPos,
    bool hasLastSyncedRefPos,
    float nowSeconds,
    float lastSyncSeconds,
    bool zoneChanged)
  {
    if (isServer || !hasReadyServerPeer)
    {
      return false;
    }

    if (!IsFinite(currentRefPos) || float.IsNaN(nowSeconds) || float.IsInfinity(nowSeconds))
    {
      return false;
    }

    if (!hasLastSyncedRefPos || !IsFinite(lastSyncedRefPos))
    {
      return false;
    }

    var elapsed = nowSeconds - lastSyncSeconds;
    if (elapsed >= 0f && elapsed < RefPosSyncMinIntervalSeconds)
    {
      return false;
    }

    var distSqr = (currentRefPos - lastSyncedRefPos).sqrMagnitude;
    if (isPlayerOnActiveVehicle)
    {
      return zoneChanged || distSqr >= RefPosSyncDistanceThresholdSqr;
    }

    return distSqr >= FastTravelRefPosSyncDistanceThresholdSqr;
  }
}
