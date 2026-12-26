using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Lightweight snapshot of a connected client peer used for dedicated-server
/// vehicle ownership handoff decisions.
/// </summary>
public readonly struct ClientPeerSnapshot
{
  public readonly long PeerUid;
  public readonly Vector3 ReferencePosition;
  public readonly bool IsReady;

  public ClientPeerSnapshot(long peerUid, Vector3 referencePosition, bool isReady)
  {
    PeerUid = peerUid;
    ReferencePosition = referencePosition;
    IsReady = isReady;
  }
}

/// <summary>
/// Local-player HUD notification to display in response to an
/// <c>RPC_RequestResponse</c> message.
/// </summary>
public enum ControlRequestNotification
{
  None = 0,
  EjectedFromWheel = 1,
  WheelInUse = 2
}

/// <summary>
/// Pure C# rules for keeping vehicles safe on dedicated servers (including
/// server-side simulation mods that assign ZDO ownership to the server) and
/// for resolving control handoff notifications and ZDO owner peer UIDs.
/// </summary>
public static class VehicleServerOwnershipCore
{
  /// <summary>
  /// Horizontal XZ range (2 Valheim zones = 128m) within which a connected
  /// client peer is eligible to receive vehicle ZDO ownership from a dedicated
  /// server.
  /// </summary>
  public const float DefaultClientHandoffRange = 128f;

  /// <summary>
  /// Minimum interval between dedicated-server ownership handoff attempts for
  /// a single vehicle, preventing per-frame ZDO ownership churn if another mod
  /// periodically reclaims ownership.
  /// </summary>
  public const float DefaultHandoffCooldownSeconds = 0.5f;

  /// <summary>
  /// Returns true when the current process is a dedicated server that does not
  /// activate vehicle pieces or simulate client buoyancy physics.
  /// </summary>
  public static bool IsDedicatedServer(bool hasZNet, bool isDedicated)
  {
    return hasZNet && isDedicated;
  }

  /// <summary>
  /// Returns true when the dedicated server should run client-only control
  /// handoff steps (wheel attach, camera/doodad control, physics release).
  /// Dedicated servers must skip these steps.
  /// </summary>
  public static bool ShouldRunClientControlHandoff(bool hasZNet, bool isDedicated)
  {
    return !IsDedicatedServer(hasZNet, isDedicated);
  }

  /// <summary>
  /// Rail vehicles are kinematically server-driven from RailNetworkController data.
  /// VehicleZSyncTransform must never hand off RailVehicle ownership to clients, write
  /// client transforms back to the ZDO, or fight RailCarMovementDriver during ClientSync.
  /// </summary>
  public static bool ShouldAllowZSyncTransformSync(bool isRailVehicle)
  {
    return !isRailVehicle;
  }

  /// <summary>
  /// RailCarMovementDriver is the sole kinematic pose authority for rail vehicles and
  /// atomically moves both root and pieces Rigidbodies via <c>Rigidbody.Move</c>.
  /// Running VehiclePiecesController.KinematicSync afterwards would read the deferred
  /// previous-tick root pose and overwrite pieces back by one fixed step every frame.
  /// </summary>
  public static bool ShouldRunPiecesKinematicSync(bool isRailVehicle)
  {
    return !isRailVehicle;
  }

  /// <summary>
  /// Returns true when <c>VehiclePiecesController.KinematicSync</c> should copy the root
  /// Rigidbody pose to <c>m_localRigidbody</c>. Skips when either a RailVehicle driver OR
  /// non-owner <c>VehicleZSyncTransform</c> already committed both Rigidbodies atomically.
  /// </summary>
  public static bool ShouldRunPiecesKinematicSync(bool isRailVehicle, bool isNonOwnerManagedByZSync)
  {
    return !isRailVehicle && !isNonOwnerManagedByZSync;
  }

  /// <summary>
  /// Returns true when a WaterVehicle or LandVehicle should stay kinematic on the current peer:
  /// always true on dedicated servers, rail vehicles, and non-owner clients (unless the
  /// experimental <c>SyncShipPhysicsOnAllClients</c> override is enabled).
  /// </summary>
  public static bool ShouldNonOwnerVehicleBeKinematic(
    bool isDedicatedServer,
    bool isRailVehicle,
    bool hasOwner,
    bool isOwner,
    bool syncPhysicsOnAllClients)
  {
    return isDedicatedServer || isRailVehicle || (!syncPhysicsOnAllClients && hasOwner && !isOwner);
  }

  /// <summary>
  /// Rail vehicle ZDOs and piece sectors are owned and updated by the server
  /// (RailNetworkController + Server_SyncAllVehiclePiecesToVehiclePosition).
  /// Running Client_UpdateAllPieces on clients causes Physics.SyncTransforms() mid-Update
  /// interpolation yanks and non-owner ZDO sector thrashing across 64m zone boundaries.
  /// </summary>
  public static bool ShouldAllowClientUpdateAllPieces(bool isRailVehicle)
  {
    return !isRailVehicle;
  }

  /// <summary>
  /// Only the authoritative vehicle owner should run <c>Client_UpdateAllPieces</c> on Water
  /// and Land vehicles. Non-owners must never call <c>Physics.SyncTransforms()</c> mid-Update
  /// or overwrite the owner's ZDO position across 64m sector boundaries.
  /// </summary>
  public static bool ShouldAllowClientUpdateAllPieces(bool isRailVehicle, bool isZdoOwner)
  {
    return !isRailVehicle && isZdoOwner;
  }

  /// <summary>
  /// Calling Physics.SyncTransforms() during an Update() render frame flushes interpolated
  /// kinematic Transform poses back into PhysX, snapping moving RailVehicle Rigidbodies backwards.
  /// </summary>
  public static bool ShouldSyncPhysicsBeforePieceUpdate(bool isRailVehicle)
  {
    return !isRailVehicle;
  }

  /// <summary>
  /// Only the authoritative server (or ZDO owner) may stamp RailVehicle ZDO positions during
  /// forced piece updates; non-owner clients must never overwrite server-owned rail ZDOs.
  /// </summary>
  public static bool ShouldAllowForceUpdateVehicleZdo(bool isRailVehicle, bool isServer, bool isZdoOwner)
  {
    return !isRailVehicle || isServer || isZdoOwner;
  }

  /// <summary>
  /// Returns true when a client is allowed to execute <c>ForceUpdateAllPiecePositions</c> on a vehicle.
  /// Non-owner clients must never overwrite the driver's authoritative ZDO or flush PhysX mid-frame.
  /// </summary>
  public static bool ShouldAllowForceUpdateVehicleZdoForPeer(
    bool isRailVehicle,
    bool isServer,
    bool isZdoOwner,
    bool hasZdoOwner)
  {
    if (isRailVehicle)
    {
      return isServer || isZdoOwner;
    }

    return isServer || isZdoOwner || !hasZdoOwner;
  }

  public static bool IsRailVehiclePrefabHash(int prefabHash, int railVehiclePrefabHash)
  {
    return prefabHash != 0 && railVehiclePrefabHash != 0 && prefabHash == railVehiclePrefabHash;
  }

  public static bool ShouldSyncRailPieceZdoPositions(
    float currentTime,
    float lastSyncTime,
    float intervalSeconds)
  {
    if (float.IsNaN(currentTime) || float.IsInfinity(currentTime) ||
        float.IsNaN(lastSyncTime) || float.IsInfinity(lastSyncTime))
    {
      return false;
    }

    var interval = float.IsNaN(intervalSeconds) || float.IsInfinity(intervalSeconds)
      ? 0.25f
      : Mathf.Clamp(intervalSeconds, 0.05f, 5f);
    return currentTime >= lastSyncTime + interval;
  }

  /// <summary>
  /// Returns true when a dedicated server that currently owns a vehicle ZDO
  /// should attempt to hand ownership off to a nearby client peer.
  /// Rail vehicles must remain exclusively server/host-owned with no exceptions.
  /// </summary>
  public static bool ShouldHandOffDedicatedOwnershipForVehicle(
    bool isRailVehicle,
    bool isDedicated,
    bool isZdoOwner,
    float currentTime,
    float lastAttemptTime,
    float cooldownSeconds = DefaultHandoffCooldownSeconds)
  {
    if (isRailVehicle)
    {
      return false;
    }

    return ShouldAttemptDedicatedOwnershipHandoff(
      isDedicated,
      isZdoOwner,
      currentTime,
      lastAttemptTime,
      cooldownSeconds);
  }

  /// <summary>
  /// Returns true when a dedicated server that currently owns a vehicle ZDO
  /// should attempt to hand ownership off to a nearby client peer.
  /// </summary>
  public static bool ShouldAttemptDedicatedOwnershipHandoff(
    bool isDedicated,
    bool isZdoOwner,
    float currentTime,
    float lastAttemptTime,
    float cooldownSeconds = DefaultHandoffCooldownSeconds)
  {
    if (!isDedicated || !isZdoOwner)
    {
      return false;
    }

    if (float.IsNaN(currentTime) || float.IsInfinity(currentTime))
    {
      return false;
    }

    if (lastAttemptTime < 0f || float.IsNaN(lastAttemptTime) || float.IsInfinity(lastAttemptTime))
    {
      return true;
    }

    if (currentTime < lastAttemptTime)
    {
      return true;
    }

    var effectiveCooldown = float.IsNaN(cooldownSeconds) || cooldownSeconds < 0f
      ? DefaultHandoffCooldownSeconds
      : cooldownSeconds;

    return currentTime - lastAttemptTime >= effectiveCooldown;
  }

  /// <summary>
  /// Evaluates whether a single peer is eligible to take ownership of a
  /// vehicle from a dedicated server, returning its horizontal XZ squared
  /// distance. Zero heap allocations for hot-path loops.
  /// </summary>
  public static bool IsEligibleClientPeer(
    long peerUid,
    long serverSessionUid,
    bool isReady,
    Vector3 vehiclePosition,
    Vector3 peerReferencePosition,
    float maxRangeSqr,
    out float distSqr)
  {
    distSqr = float.PositiveInfinity;

    if (!isReady || peerUid == 0L || peerUid == serverSessionUid)
    {
      return false;
    }

    if (float.IsNaN(maxRangeSqr) || maxRangeSqr < 0f)
    {
      return false;
    }

    var dx = vehiclePosition.x - peerReferencePosition.x;
    var dz = vehiclePosition.z - peerReferencePosition.z;
    var sqr = dx * dx + dz * dz;
    if (float.IsNaN(sqr) || float.IsInfinity(sqr) || sqr > maxRangeSqr)
    {
      return false;
    }

    distSqr = sqr;
    return true;
  }

  /// <summary>
  /// Selects the best client peer UID to receive vehicle ZDO ownership from a
  /// dedicated server. Prefers <paramref name="preferredPeerUid"/> (e.g., the
  /// currently steering player's peer) when ready and connected; otherwise
  /// selects the nearest ready client peer within <paramref name="maxRange"/>.
  /// </summary>
  public static bool TrySelectClientOwner(
    Vector3 vehiclePosition,
    long serverSessionUid,
    long preferredPeerUid,
    IReadOnlyList<ClientPeerSnapshot>? peers,
    float maxRange,
    out long selectedPeerUid)
  {
    selectedPeerUid = 0L;
    if (peers == null || peers.Count == 0)
    {
      return false;
    }

    if (float.IsNaN(maxRange) || float.IsInfinity(maxRange) || maxRange < 0f)
    {
      return false;
    }

    var maxRangeSqr = maxRange * maxRange;
    var bestDistSqr = float.PositiveInfinity;

    for (var i = 0; i < peers.Count; i++)
    {
      var peer = peers[i];
      if (preferredPeerUid != 0L &&
          peer.PeerUid == preferredPeerUid &&
          peer.IsReady &&
          peer.PeerUid != serverSessionUid)
      {
        selectedPeerUid = peer.PeerUid;
        return true;
      }

      if (IsEligibleClientPeer(
            peer.PeerUid,
            serverSessionUid,
            peer.IsReady,
            vehiclePosition,
            peer.ReferencePosition,
            maxRangeSqr,
            out var distSqr) &&
          distSqr < bestDistSqr)
      {
        bestDistSqr = distSqr;
        selectedPeerUid = peer.PeerUid;
      }
    }

    return selectedPeerUid != 0L;
  }

  /// <summary>
  /// Resolves the ZDO peer/session UID to assign ownership to during control
  /// handoff. Never returns 0 or the dedicated server's own session UID.
  /// </summary>
  public static long ResolveTargetZdoOwnerUid(
    long targetPlayerOwnerUid,
    long rpcSenderUid,
    long serverSessionUid,
    bool isDedicated)
  {
    if (targetPlayerOwnerUid != 0L && (!isDedicated || targetPlayerOwnerUid != serverSessionUid))
    {
      return targetPlayerOwnerUid;
    }

    if (rpcSenderUid != 0L && (!isDedicated || rpcSenderUid != serverSessionUid))
    {
      return rpcSenderUid;
    }

    return 0L;
  }

  /// <summary>
  /// Determines which local-player HUD message (if any) should be shown for an
  /// <c>RPC_RequestResponse</c>. Always returns <see cref="ControlRequestNotification.None"/>
  /// when there is no local player (such as on a dedicated server), avoiding
  /// <c>null == null</c> false positives against <c>Player.GetPlayer(0L)</c>.
  /// </summary>
  public static ControlRequestNotification ResolveControlRequestResponseNotification(
    bool granted,
    bool hasLocalPlayer,
    long localPlayerId,
    long targetPlayerId,
    long previousPlayerId)
  {
    if (!hasLocalPlayer || localPlayerId == 0L)
    {
      return ControlRequestNotification.None;
    }

    if (granted)
    {
      if (previousPlayerId != 0L &&
          localPlayerId == previousPlayerId &&
          targetPlayerId != previousPlayerId)
      {
        return ControlRequestNotification.EjectedFromWheel;
      }

      return ControlRequestNotification.None;
    }

    if (targetPlayerId != 0L && localPlayerId == targetPlayerId)
    {
      return ControlRequestNotification.WheelInUse;
    }

    return ControlRequestNotification.None;
  }
}
