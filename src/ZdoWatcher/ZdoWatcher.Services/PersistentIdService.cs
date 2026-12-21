using System;
using System.Collections.Generic;

namespace ZdoWatcher.ZdoWatcher.Services;

/// <summary>
/// Thin seam over ZDOMan so persistent id logic can run offline.
/// </summary>
public interface IZdoStore
{
  /// <summary>True when ZDOMan exists.</summary>
  bool IsAvailable { get; }

  /// <summary>True when a ZDO exists for the id and its m_uid matches the id.</summary>
  bool IsLive(ZDOID zdoId);
}

public enum WaitStepResult
{
  Waiting,
  Found,
  /// <summary>Registered, but the ZDO is not live (completes with null).</summary>
  FoundInvalid,
  TimedOut
}

public enum ServerRequestDecision
{
  /// <summary>Dedicated server: respond with local lookup only.</summary>
  DedicatedServer,
  /// <summary>Already known locally.</summary>
  AlreadyLocal,
  /// <summary>A query is already pending.</summary>
  AlreadyPending,
  /// <summary>Send request then wait.</summary>
  Request
}

/// <summary>
/// Pure logic extracted from ZdoWatchController.
/// </summary>
public class PersistentIdService
{
  public const int DefaultTimeoutMs = 2000;

  private readonly PersistentIdRegistry _registry;
  private readonly IZdoStore _store;

  public PersistentIdService(PersistentIdRegistry registry, IZdoStore store)
  {
    _registry = registry;
    _store = store;
  }

  public PersistentIdRegistry Registry => _registry;

  public static bool TryReadPersistentId(int raw, out int id)
  {
    id = raw;
    return id != 0;
  }

  /// <summary>
  /// Returns the existing id if non-zero, 0 for ZDOID.None, otherwise allocates, registers and persists a new id.
  /// </summary>
  public int GetOrCreate(ZDOID zdoId, int existingId, Action<int> persist)
  {
    if (zdoId == ZDOID.None) return 0;
    if (existingId != 0) return existingId;
    var id = _registry.Allocate(zdoId);
    persist(id);
    return id;
  }

  /// <summary>Resolves the ZDOID for a persistent id. Null when the store is unavailable or id unknown.</summary>
  public ZDOID? ResolveZdoId(int id)
  {
    if (!_store.IsAvailable) return null;
    return _registry.TryGet(id, out var zdoId) ? zdoId : null;
  }

  /// <summary>Returns the live ZDOIDs to force send to a peer. Empty when not server, no peer, or store unavailable.</summary>
  public List<ZDOID> GetSyncTargets(bool isServer, bool hasPeer)
  {
    var result = new List<ZDOID>();
    if (!_store.IsAvailable) return result;
    if (!isServer || !hasPeer) return result;
    foreach (var zdoId in _registry.Values)
    {
      if (_store.IsLive(zdoId)) result.Add(zdoId);
    }

    return result;
  }

  public static bool TryGetNewestPeerIndex(int peerCount, out int index)
  {
    if (peerCount <= 0)
    {
      index = -1;
      return false;
    }

    index = peerCount - 1;
    return true;
  }

  public bool RegisterFromZdo(int rawId, ZDOID zdoId)
  {
    if (!TryReadPersistentId(rawId, out var id)) return false;
    return _registry.Register(id, zdoId);
  }

  public bool DeregisterFromZdo(int rawId, ZDOID zdoId)
  {
    if (!TryReadPersistentId(rawId, out var id)) return false;
    return _registry.Deregister(id, zdoId);
  }

  /// <summary>Save clones must not be treated as removals.</summary>
  public static bool ShouldHandleReset(bool saveClone)
  {
    return !saveClone;
  }

  public ServerRequestDecision DecideServerRequest(bool isServer, bool isDedicated,
    bool hasLocalZdo, bool hasPending)
  {
    if (isServer && isDedicated) return ServerRequestDecision.DedicatedServer;
    if (hasLocalZdo) return ServerRequestDecision.AlreadyLocal;
    if (hasPending) return ServerRequestDecision.AlreadyPending;
    return ServerRequestDecision.Request;
  }

  /// <summary>Returns true when a pending ZDO request should be retried once partway through a wait window.</summary>
  public static bool ShouldRetryRequest(long elapsedMs, int timeoutMs, bool hasRetried)
  {
    if (hasRetried || timeoutMs <= 0) return false;
    return elapsedMs >= timeoutMs / 2;
  }

  /// <summary>Returns true when a pending query entry has passed its expiry timestamp.</summary>
  public static bool IsPendingQueryExpired(long expiresAtUtcTicks, long nowUtcTicks)
  {
    return expiresAtUtcTicks <= 0 || nowUtcTicks >= expiresAtUtcTicks;
  }

  /// <summary>One poll iteration of the wait loop.</summary>
  public WaitStepResult WaitStep(int persistentId, long elapsedMs,
    int timeoutMs = DefaultTimeoutMs)
  {
    if (elapsedMs >= timeoutMs) return WaitStepResult.TimedOut;
    if (!_registry.TryGet(persistentId, out var zdoId)) return WaitStepResult.Waiting;
    return _store.IsLive(zdoId) ? WaitStepResult.Found : WaitStepResult.FoundInvalid;
  }
}
