using System;
using System.Collections.Generic;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Services;

/// <summary>
/// Deletion mode requested for a vehicle ZDO.
/// </summary>
public enum VehicleDeletionMode
{
  /// <summary>
  /// Auto-delete triggered when a vehicle has zero pieces left.
  /// Allowed for any peer, but strictly verified by the server against live world ZDOs.
  /// </summary>
  EmptyVehicle = 0,

  /// <summary>
  /// Privileged force-delete triggered via Vehicle GUI or <c>vehicle destroy</c> debug command.
  /// Destroys all onboard pieces, swivel children, and the vehicle root ZDO.
  /// </summary>
  ForceDestroy = 1,

  /// <summary>
  /// Rail vehicle self-destruct triggered via the GUI self-destruct flow.
  /// Verified against <see cref="RailSelfDestructPolicy"/> on the server.
  /// </summary>
  SelfDestruct = 2,

  /// <summary>
  /// Admin-only debug action that destroys all child pieces (<c>MBParentId</c> and swivel
  /// children) on a vehicle without destroying the vehicle root ZDO itself.
  /// </summary>
  DeleteAllItemsOnly = 3
}

/// <summary>
/// How a vehicle deletion request should be dispatched from the current process.
/// </summary>
public enum VehicleDeletionTransport
{
  Unavailable = 0,
  LocalAuthoritative = 1,
  RemoteServerRpc = 2
}

/// <summary>
/// Result of verifying whether a vehicle is truly empty of child pieces on the server.
/// </summary>
public enum EmptyVehicleCheckStatus
{
  InvalidTarget = 0,
  BlockedByFabrication = 1,
  HasRemainingPieces = 2,
  WaitForInFlightPiece = 3,
  ReadyToDestroy = 4
}

/// <summary>
/// Pure C# value key representing a Valheim <c>ZDOID</c> (UserID + ID) without Unity/Valheim runtime coupling.
/// </summary>
public readonly struct VehicleZdoKey : IEquatable<VehicleZdoKey>
{
  public static readonly VehicleZdoKey None = new(0L, 0U);

  public readonly long UserId;
  public readonly uint Id;

  public bool IsNone => UserId == 0L && Id == 0U;

  public VehicleZdoKey(long userId, uint id)
  {
    UserId = userId;
    Id = id;
  }

  public bool Equals(VehicleZdoKey other) => UserId == other.UserId && Id == other.Id;

  public override bool Equals(object? obj) => obj is VehicleZdoKey other && Equals(other);

  public override int GetHashCode() => HashCode.Combine(UserId, Id);

  public static bool operator ==(VehicleZdoKey left, VehicleZdoKey right) => left.Equals(right);

  public static bool operator !=(VehicleZdoKey left, VehicleZdoKey right) => !left.Equals(right);

  public override string ToString() => $"{UserId}:{Id}";
}

/// <summary>
/// Lightweight snapshot of a world ZDO used by <see cref="VehicleDeletionCore"/> to build
/// authoritative deletion plans offline and on dedicated servers.
/// </summary>
public readonly struct WorldZdoRecord
{
  public readonly VehicleZdoKey Key;
  public readonly int PrefabHash;
  public readonly int PersistentId;
  public readonly int ParentVehicleId;
  public readonly int SwivelParentId;

  public WorldZdoRecord(
    VehicleZdoKey key,
    int prefabHash,
    int persistentId,
    int parentVehicleId,
    int swivelParentId = 0)
  {
    Key = key;
    PrefabHash = prefabHash;
    PersistentId = persistentId;
    ParentVehicleId = parentVehicleId;
    SwivelParentId = swivelParentId;
  }
}

/// <summary>
/// Authoritative server deletion plan describing which child ZDOs to destroy,
/// which docked child vehicles to detach, and whether the vehicle root can be deleted.
/// </summary>
public sealed class VehicleDeletionPlan
{
  public bool CanProceed { get; }
  public EmptyVehicleCheckStatus EmptyStatus { get; }
  public VehicleZdoKey RootVehicleKey { get; }
  public IReadOnlyList<VehicleZdoKey> ChildPieceKeysToDestroy { get; }
  public IReadOnlyList<VehicleZdoKey> DockedChildVehicleKeysToUnparent { get; }
  public int TotalChildPieceCount { get; }
  public bool DestroyRootVehicle { get; }

  public VehicleDeletionPlan(
    bool canProceed,
    EmptyVehicleCheckStatus emptyStatus,
    VehicleZdoKey rootVehicleKey,
    IReadOnlyList<VehicleZdoKey> childPieceKeysToDestroy,
    IReadOnlyList<VehicleZdoKey> dockedChildVehicleKeysToUnparent,
    int totalChildPieceCount,
    bool destroyRootVehicle = true)
  {
    CanProceed = canProceed;
    EmptyStatus = emptyStatus;
    RootVehicleKey = rootVehicleKey;
    ChildPieceKeysToDestroy = childPieceKeysToDestroy;
    DockedChildVehicleKeysToUnparent = dockedChildVehicleKeysToUnparent;
    TotalChildPieceCount = totalChildPieceCount;
    DestroyRootVehicle = destroyRootVehicle;
  }
}

/// <summary>
/// Thin host seam for executing a <see cref="VehicleDeletionPlan"/> against Valheim's
/// <c>ZNetScene</c> / <c>ZDOMan</c> runtime.
/// </summary>
public interface IVehicleZdoDeletionHost
{
  /// <summary>
  /// Claims ZDO ownership and destroys both any instantiated <c>ZNetScene</c> object
  /// and the backing <c>ZDO</c> in <c>ZDOMan</c>.
  /// </summary>
  bool ClaimAndDestroyZdo(VehicleZdoKey key);

  /// <summary>
  /// Detaches a docked child vehicle ZDO from the vehicle being destroyed instead of deleting it.
  /// </summary>
  void UnparentDockedVehicle(VehicleZdoKey key);

  /// <summary>
  /// Clears cached pending/tracking registries for the deleted vehicle persistent ID.
  /// </summary>
  void CleanupVehicleRegistries(int persistentVehicleId);
}

/// <summary>
/// Pure C# rules for vehicle deletion across singleplayer, listen-server, and dedicated-server
/// environments: transport routing, authorization, server-authoritative empty-vehicle verification,
/// child-ZDO collection, and ownership-claiming execution order.
/// </summary>
public static class VehicleDeletionCore
{
  public static readonly int WaterVehiclePrefabHash = PrefabNames.WaterVehicleShip.GetStableHashCode();
  public static readonly int LandVehiclePrefabHash = PrefabNames.LandVehicle.GetStableHashCode();
  public static readonly int RailVehiclePrefabHash = PrefabNames.RailVehicle.GetStableHashCode();

  public const float DefaultInFlightPieceWaitTimeoutSeconds = 1.5f;
  public const float DefaultZeroPieceGraceSeconds = 5f;
  public const float DefaultZeroPieceRetryIntervalSeconds = 5f;

  public static bool IsVehiclePrefabHash(int prefabHash)
  {
    return prefabHash == WaterVehiclePrefabHash ||
           prefabHash == LandVehiclePrefabHash ||
           prefabHash == RailVehiclePrefabHash;
  }

  public static bool IsRailVehiclePrefabHash(int prefabHash)
  {
    return prefabHash == RailVehiclePrefabHash;
  }

  /// <summary>
  /// Determines whether a vehicle deletion should execute directly in the current process
  /// (singleplayer / host / dedicated server) or be sent to the server via RPC (remote client).
  /// </summary>
  public static VehicleDeletionTransport ResolveTransport(
    bool hasZNet,
    bool isServer,
    bool hasRoutedRpc)
  {
    if (!hasZNet || isServer)
    {
      return VehicleDeletionTransport.LocalAuthoritative;
    }

    return hasRoutedRpc
      ? VehicleDeletionTransport.RemoteServerRpc
      : VehicleDeletionTransport.Unavailable;
  }

  /// <summary>
  /// Evaluates server-side authorization for a vehicle deletion request.
  /// </summary>
  public static bool IsAuthorized(
    VehicleDeletionMode mode,
    bool isServerOrHost,
    bool isAdmin,
    bool allowDebugForNonAdmins,
    bool isRailVehicle,
    int childPieceCount,
    int maxSelfDestructPiecesForPlayers)
  {
    return mode switch
    {
      VehicleDeletionMode.EmptyVehicle => true,
      VehicleDeletionMode.ForceDestroy => isServerOrHost || isAdmin || allowDebugForNonAdmins,
      VehicleDeletionMode.SelfDestruct => RailSelfDestructPolicy.Evaluate(
        isRailVehicle,
        childPieceCount,
        isServerOrHost || isAdmin,
        maxSelfDestructPiecesForPlayers) == RailSelfDestructCheckResult.Allowed,
      VehicleDeletionMode.DeleteAllItemsOnly => isServerOrHost || isAdmin,
      _ => false
    };
  }

  /// <summary>
  /// Builds an authoritative deletion plan from the server's live ZDO snapshot.
  /// </summary>
  public static VehicleDeletionPlan BuildDeletionPlan(
    VehicleDeletionMode mode,
    WorldZdoRecord? targetVehicle,
    IReadOnlyList<WorldZdoRecord>? worldZdos,
    VehicleZdoKey excludingPieceKey = default,
    bool isFabricating = false)
  {
    if (!targetVehicle.HasValue ||
        targetVehicle.Value.Key.IsNone ||
        !IsVehiclePrefabHash(targetVehicle.Value.PrefabHash))
    {
      return new VehicleDeletionPlan(
        false,
        EmptyVehicleCheckStatus.InvalidTarget,
        VehicleZdoKey.None,
        Array.Empty<VehicleZdoKey>(),
        Array.Empty<VehicleZdoKey>(),
        0);
    }

    var target = targetVehicle.Value;
    var persistentId = target.PersistentId;

    var childPieces = new List<VehicleZdoKey>();
    var childPieceSet = new HashSet<VehicleZdoKey>();
    var childPersistentIds = new HashSet<int>();
    var dockedVehicles = new List<VehicleZdoKey>();

    if (worldZdos != null && persistentId != 0)
    {
      // Pass 1: collect all direct children with MBParentId == persistentId.
      for (var i = 0; i < worldZdos.Count; i++)
      {
        var rec = worldZdos[i];
        if (rec.Key.IsNone || rec.Key == target.Key) continue;
        if (rec.ParentVehicleId != persistentId) continue;

        if (IsVehiclePrefabHash(rec.PrefabHash))
        {
          dockedVehicles.Add(rec.Key);
          continue;
        }

        if (childPieceSet.Add(rec.Key))
        {
          childPieces.Add(rec.Key);
        }

        if (rec.PersistentId != 0)
        {
          childPersistentIds.Add(rec.PersistentId);
        }
      }

      // Pass 2: collect swivel child pieces parented to any swivel mounted on this vehicle.
      if (childPersistentIds.Count > 0)
      {
        for (var i = 0; i < worldZdos.Count; i++)
        {
          var rec = worldZdos[i];
          if (rec.Key.IsNone || rec.Key == target.Key) continue;
          if (rec.SwivelParentId == 0 || !childPersistentIds.Contains(rec.SwivelParentId)) continue;
          if (IsVehiclePrefabHash(rec.PrefabHash)) continue;

          if (childPieceSet.Add(rec.Key))
          {
            childPieces.Add(rec.Key);
          }
        }
      }
    }

    if (mode == VehicleDeletionMode.EmptyVehicle)
    {
      if (isFabricating)
      {
        return new VehicleDeletionPlan(
          false,
          EmptyVehicleCheckStatus.BlockedByFabrication,
          target.Key,
          Array.Empty<VehicleZdoKey>(),
          dockedVehicles,
          childPieces.Count);
      }

      if (dockedVehicles.Count > 0)
      {
        return new VehicleDeletionPlan(
          false,
          EmptyVehicleCheckStatus.HasRemainingPieces,
          target.Key,
          Array.Empty<VehicleZdoKey>(),
          dockedVehicles,
          childPieces.Count);
      }

      var foundExcluded = false;
      var remainingNonExcluded = 0;

      for (var i = 0; i < childPieces.Count; i++)
      {
        if (!excludingPieceKey.IsNone && childPieces[i] == excludingPieceKey)
        {
          foundExcluded = true;
          continue;
        }

        remainingNonExcluded++;
      }

      if (remainingNonExcluded > 0)
      {
        return new VehicleDeletionPlan(
          false,
          EmptyVehicleCheckStatus.HasRemainingPieces,
          target.Key,
          Array.Empty<VehicleZdoKey>(),
          Array.Empty<VehicleZdoKey>(),
          childPieces.Count);
      }

      if (foundExcluded)
      {
        return new VehicleDeletionPlan(
          false,
          EmptyVehicleCheckStatus.WaitForInFlightPiece,
          target.Key,
          Array.Empty<VehicleZdoKey>(),
          Array.Empty<VehicleZdoKey>(),
          childPieces.Count);
      }

      return new VehicleDeletionPlan(
        true,
        EmptyVehicleCheckStatus.ReadyToDestroy,
        target.Key,
        Array.Empty<VehicleZdoKey>(),
        Array.Empty<VehicleZdoKey>(),
        0);
    }

    var destroyRootVehicle = mode != VehicleDeletionMode.DeleteAllItemsOnly;
    return new VehicleDeletionPlan(
      true,
      EmptyVehicleCheckStatus.ReadyToDestroy,
      target.Key,
      childPieces,
      dockedVehicles,
      childPieces.Count,
      destroyRootVehicle);
  }

  /// <summary>
  /// Executes an approved deletion plan in deterministic order:
  /// 1. Unparent any docked child vehicles.
  /// 2. Claim ownership and destroy all child piece ZDOs.
  /// 3. Claim ownership and destroy the vehicle root ZDO.
  /// 4. Clean up pending/tracking registries.
  /// </summary>
  public static int ExecutePlan(
    VehicleDeletionPlan? plan,
    int persistentVehicleId,
    IVehicleZdoDeletionHost? host)
  {
    if (plan == null || !plan.CanProceed || host == null || plan.RootVehicleKey.IsNone)
    {
      return 0;
    }

    for (var i = 0; i < plan.DockedChildVehicleKeysToUnparent.Count; i++)
    {
      var dockedKey = plan.DockedChildVehicleKeysToUnparent[i];
      if (!dockedKey.IsNone)
      {
        host.UnparentDockedVehicle(dockedKey);
      }
    }

    var destroyedCount = 0;

    for (var i = 0; i < plan.ChildPieceKeysToDestroy.Count; i++)
    {
      var childKey = plan.ChildPieceKeysToDestroy[i];
      if (!childKey.IsNone && host.ClaimAndDestroyZdo(childKey))
      {
        destroyedCount++;
      }
    }

    if (plan.DestroyRootVehicle && host.ClaimAndDestroyZdo(plan.RootVehicleKey))
    {
      destroyedCount++;
    }

    if (persistentVehicleId != 0)
    {
      host.CleanupVehicleRegistries(persistentVehicleId);
    }

    return destroyedCount;
  }

  /// <summary>
  /// Evaluates whether <c>WearNTear</c> / vehicle cleanup should allow destroying a vehicle root.
  /// Uses actual loaded piece count once activation is complete so stale ZDO <c>MBPieceCount</c>
  /// values on non-owner clients never block empty-vehicle destruction.
  /// </summary>
  public static bool CanDestroyVehicle(
    bool hasValidController,
    int loadedPieceCount,
    int livePendingPieceCount,
    int reportedZdoPieceCount,
    bool isActivationComplete)
  {
    if (!hasValidController || loadedPieceCount > 0 || livePendingPieceCount > 0)
    {
      return false;
    }

    if (isActivationComplete)
    {
      return true;
    }

    return reportedZdoPieceCount <= 0;
  }

  /// <summary>
  /// Evaluates whether removing a piece should trigger an empty-vehicle deletion request.
  /// </summary>
  public static bool ShouldTriggerEmptyVehicleDeletion(
    bool wasTrackedPiece,
    int remainingLoadedPieces,
    int livePendingPieces,
    bool isVehicleDestroying,
    bool hasRunCleanup,
    bool isFabricating)
  {
    if (!wasTrackedPiece || isVehicleDestroying || hasRunCleanup || isFabricating)
    {
      return false;
    }

    return remainingLoadedPieces <= 0 && livePendingPieces <= 0;
  }

  /// <summary>
  /// Evaluates whether an already-initialized zero-piece vehicle should issue a throttled
  /// server-verified empty-vehicle cleanup request.
  /// </summary>
  public static bool ShouldAutoCleanupZeroPieceVehicle(
    bool isInitComplete,
    bool isActivationComplete,
    int loadedPieceCount,
    int livePendingPieceCount,
    bool isVehicleDestroying,
    bool hasRunCleanup,
    bool isFabricating,
    float elapsedSinceInitSeconds,
    float currentTimeSeconds,
    float lastAttemptTimeSeconds,
    float minGraceSeconds = DefaultZeroPieceGraceSeconds,
    float retryIntervalSeconds = DefaultZeroPieceRetryIntervalSeconds)
  {
    if (!isInitComplete ||
        !isActivationComplete ||
        loadedPieceCount > 0 ||
        livePendingPieceCount > 0 ||
        isVehicleDestroying ||
        hasRunCleanup ||
        isFabricating)
    {
      return false;
    }

    if (float.IsNaN(elapsedSinceInitSeconds) || float.IsInfinity(elapsedSinceInitSeconds) ||
        float.IsNaN(currentTimeSeconds) || float.IsInfinity(currentTimeSeconds))
    {
      return false;
    }

    var safeGrace = float.IsNaN(minGraceSeconds) || float.IsInfinity(minGraceSeconds) || minGraceSeconds < 0f
      ? DefaultZeroPieceGraceSeconds
      : minGraceSeconds;

    if (elapsedSinceInitSeconds < safeGrace)
    {
      return false;
    }

    if (lastAttemptTimeSeconds < 0f ||
        float.IsNaN(lastAttemptTimeSeconds) ||
        float.IsInfinity(lastAttemptTimeSeconds) ||
        currentTimeSeconds < lastAttemptTimeSeconds)
    {
      return true;
    }

    var safeRetry = float.IsNaN(retryIntervalSeconds) || float.IsInfinity(retryIntervalSeconds) || retryIntervalSeconds < 0f
      ? DefaultZeroPieceRetryIntervalSeconds
      : retryIntervalSeconds;

    return currentTimeSeconds - lastAttemptTimeSeconds >= safeRetry;
  }
}
