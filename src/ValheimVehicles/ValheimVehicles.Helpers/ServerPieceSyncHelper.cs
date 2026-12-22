using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Helpers;

public readonly struct PieceSyncDecision
{
  public static readonly PieceSyncDecision None = new(false, false, false);

  public readonly bool ShouldUpdatePosition;
  public readonly bool ShouldClaimOwner;
  public readonly bool ShouldForceSend;

  public PieceSyncDecision(bool shouldUpdatePosition, bool shouldClaimOwner, bool shouldForceSend)
  {
    ShouldUpdatePosition = shouldUpdatePosition;
    ShouldClaimOwner = shouldClaimOwner;
    ShouldForceSend = shouldForceSend;
  }
}

/// <summary>
/// Pure helpers for the server-side vehicle piece sync sweep (testable offline).
/// </summary>
public static class ServerPieceSyncHelper
{
  public const float MinSweepDelaySeconds = 0.1f;

  /// <summary>
  /// Minimum squared distance (2m^2) before a piece ZDO in the same sector is considered stale.
  /// </summary>
  public const float PositionSyncThresholdSqr = 4f;

  /// <summary>
  /// Squared distance (16m^2) at which the server takes ownership of a client-owned piece ZDO
  /// even when the vehicle itself is client-owned and in the same sector.
  /// </summary>
  public const float OwnershipTakeoverDistanceSqr = 256f;

  /// <summary>
  /// Squared distance (32m^2) at which an unparented loaded piece ZNetView whose parent vehicle
  /// is not loaded in this area is considered stranded and relocated to its parent vehicle's ZDO position.
  /// </summary>
  public const float StrandedPieceResyncDistanceSqr = 1024f;

  /// <summary>
  /// Server piece sync must run whenever this process is authoritative for the world,
  /// including singleplayer (e.g. autonomous RailVehicles moving while unloaded).
  /// </summary>
  public static bool ShouldRunServerPieceSync(bool hasZNet, bool isServer)
  {
    return hasZNet && isServer;
  }

  /// <summary>
  /// Vehicle prefab may be unloaded on the server (no ZNetView/rigidbody). Fall back to the vehicle ZDO position
  /// so pieces still follow it instead of hanging back until a player loads the area.
  /// </summary>
  public static Vector3 ResolveVehiclePosition(Vector3? livePhysicsPosition, Vector3 zdoPosition)
  {
    if (livePhysicsPosition.HasValue && IsFinite(livePhysicsPosition.Value))
      return livePhysicsPosition.Value;
    return zdoPosition;
  }

  /// <summary>
  /// Computes the target world position for a vehicle piece ZDO without rotation.
  /// </summary>
  public static Vector3 ResolvePieceTargetPosition(Vector3 vehiclePosition, Vector3 mbLocalPosition, bool useActualPiecePosition)
  {
    return ResolvePieceTargetPosition(vehiclePosition, Quaternion.identity, mbLocalPosition, useActualPiecePosition);
  }

  /// <summary>
  /// Computes the target world position for a vehicle piece ZDO, rotating <paramref name="mbLocalPosition"/>
  /// by <paramref name="vehicleRotation"/> when finite.
  /// </summary>
  public static Vector3 ResolvePieceTargetPosition(
    Vector3 vehiclePosition,
    Quaternion vehicleRotation,
    Vector3 mbLocalPosition,
    bool useActualPiecePosition)
  {
    if (useActualPiecePosition && IsFinite(mbLocalPosition))
      return vehiclePosition + vehicleRotation * mbLocalPosition;
    return vehiclePosition;
  }

  /// <summary>
  /// Decides whether the server should claim ownership, update position, and ForceSendZDO for a vehicle piece ZDO.
  /// </summary>
  public static PieceSyncDecision EvaluatePieceSync(
    Vector3 currentPiecePosition,
    Vector3 targetPosition,
    bool sectorChanged,
    bool isPieceOwnedByServer,
    bool hasPieceOwner,
    bool isVehicleOwnedByServer,
    bool isSinglePlayer,
    bool isRailVehicle = false)
  {
    if (!IsFinite(targetPosition))
      return PieceSyncDecision.None;

    var distanceSqr = (currentPiecePosition - targetPosition).sqrMagnitude;
    var isDisplaced = isRailVehicle
      ? sectorChanged
      : sectorChanged || distanceSqr > PositionSyncThresholdSqr;
    if (!isDisplaced)
      return PieceSyncDecision.None;

    var shouldForceSend = !isSinglePlayer;

    if (isPieceOwnedByServer)
      return new PieceSyncDecision(true, false, shouldForceSend);

    if (!hasPieceOwner)
      return new PieceSyncDecision(true, true, shouldForceSend);

    // Piece is currently owned by a remote client.
    // Claim ownership whenever the server owns the vehicle (e.g. RailVehicles), the piece is in a different sector,
    // or it has drifted far enough that the owning client is clearly not syncing it.
    if (isVehicleOwnedByServer || sectorChanged || distanceSqr > OwnershipTakeoverDistanceSqr)
      return new PieceSyncDecision(true, true, shouldForceSend);

    // Client owns both the vehicle and the piece in the same sector within normal movement range; avoid ownership thrash.
    return PieceSyncDecision.None;
  }

  /// <summary>
  /// Decides whether a loaded, unparented vehicle piece ZNetView (on client or server) is stranded far from
  /// its parent vehicle ZDO and should immediately relocate its ZDO to the parent vehicle's position.
  /// Only triggers on a big delta (different sector or &gt; 32m) while the parent vehicle is not loaded here,
  /// preventing SetPosition spam when a vehicle is actively spawning in the same area.
  /// </summary>
  public static PieceSyncDecision EvaluateLoadedPieceResync(
    Vector3 currentPiecePosition,
    Vector3 targetPosition,
    bool sectorChanged,
    bool isParentLoaded,
    bool isPieceOwnedByLocal,
    bool isAuthoritativeMultiplayerServer)
  {
    if (isParentLoaded || !IsFinite(targetPosition))
      return PieceSyncDecision.None;

    var distanceSqr = (currentPiecePosition - targetPosition).sqrMagnitude;
    if (!sectorChanged && distanceSqr <= StrandedPieceResyncDistanceSqr)
      return PieceSyncDecision.None;

    return new PieceSyncDecision(
      shouldUpdatePosition: true,
      shouldClaimOwner: !isPieceOwnedByLocal,
      shouldForceSend: isAuthoritativeMultiplayerServer);
  }


  /// <summary>
  /// Seconds to wait between sweeps. Previously used 1000 - elapsedMs as seconds (~16 min stall).
  /// </summary>
  public static float GetSweepDelaySeconds(long elapsedMs, float configuredIntervalSeconds)
  {
    var interval = float.IsNaN(configuredIntervalSeconds) ? MinSweepDelaySeconds : Mathf.Max(MinSweepDelaySeconds, configuredIntervalSeconds);
    var remaining = interval - elapsedMs / 1000f;
    return Mathf.Max(0f, remaining);
  }

  /// <summary>
  /// Removes <paramref name="portal"/> from all stale sector lists (pruning empty buckets),
  /// deduplicates within <paramref name="newSector"/>, and ensures it is registered once in
  /// <paramref name="newSector"/>. Returns true if the portal index changed.
  /// </summary>
  public static bool MigratePortalSectorEntry<TSector, TPortal>(
    IDictionary<TSector, List<TPortal>> portalObjects,
    TPortal portal,
    TSector newSector)
    where TSector : notnull
  {
    if (portalObjects == null || portal == null) return false;

    var changed = false;
    List<TSector>? emptyKeys = null;
    var sectorComparer = EqualityComparer<TSector>.Default;
    var portalComparer = EqualityComparer<TPortal>.Default;

    foreach (var kvp in portalObjects)
    {
      var list = kvp.Value;
      if (list == null) continue;

      if (sectorComparer.Equals(kvp.Key, newSector))
      {
        var foundFirst = false;
        for (var i = list.Count - 1; i >= 0; i--)
        {
          if (!portalComparer.Equals(list[i], portal)) continue;
          if (!foundFirst)
          {
            foundFirst = true;
          }
          else
          {
            list.RemoveAt(i);
            changed = true;
          }
        }
        continue;
      }

      var removed = false;
      for (var i = list.Count - 1; i >= 0; i--)
      {
        if (portalComparer.Equals(list[i], portal))
        {
          list.RemoveAt(i);
          removed = true;
        }
      }

      if (removed)
      {
        changed = true;
        if (list.Count == 0)
        {
          (emptyKeys ??= new List<TSector>()).Add(kvp.Key);
        }
      }
    }

    if (emptyKeys != null)
    {
      foreach (var key in emptyKeys)
      {
        portalObjects.Remove(key);
      }
    }

    if (!portalObjects.TryGetValue(newSector, out var targetList))
    {
      targetList = new List<TPortal>();
      portalObjects[newSector] = targetList;
      changed = true;
    }

    if (!targetList.Contains(portal))
    {
      targetList.Add(portal);
      changed = true;
    }

    return changed;
  }

  private static bool IsFinite(Vector3 v)
  {
    return !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
             float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
  }
}
