using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ZdoWatcher.ZdoWatcher.Services;
using ZdoWatcher.ZdoWatcher.Utils;
using Zolantris.ModUtils.Debug;
using Logger = Jotunn.Logger;

namespace ZdoWatcher;

public class ZdoWatchController : MonoBehaviour
{
  public static Action<ZDO>? OnDeserialize = null;
  public static Action<ZDO>? OnLoad = null;
  public static Action<ZDO>? OnReset = null;

  public static ZdoWatchController Instance;
  private readonly PersistentIdRegistry _registry = new();
  private PersistentIdService? _service;
  private PersistentIdService Service => _service ??= new PersistentIdService(_registry, new ZdoManStore());

  private class ZdoManStore : IZdoStore
  {
    public bool IsAvailable => ZDOMan.instance != null;

    public bool IsLive(ZDOID zdoId)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      return zdo != null && zdo.m_uid == zdoId;
    }
  }

  // todo implement this so we can clean the pool if a zdoid no longer exists eg it was deleted by a player
  private readonly Dictionary<ZDOID, int> zdoIdToIdLookup = new();
  private readonly List<DebugSafeTimer> _timers = new();

  private CustomRPC RPC_RequestPersistentIdInstance;
  private CustomRPC RPC_RequestAllPersistentIdInstance;

  public static string RPC_RequestPersistentId_Name = "ZdoWatcherController_RPC_RequestSync";
  public static string RPC_RequestAllPersistentIds_Name = "ZdoWatcherController_RPC_RequestAllSync";

  // In theory, we only need to hit the server then iterate and force send the zdos directly to the peer instead of the other way around.
  // We call SyncToPeer when which does this.
  public void Awake()
  {
    RPC_RequestPersistentIdInstance = NetworkManager.Instance.AddRPC(
      RPC_RequestPersistentId_Name,
      RequestPersistentIdRPCServerReceive, null);

    RPC_RequestAllPersistentIdInstance = NetworkManager.Instance.AddRPC(
      RPC_RequestAllPersistentIds_Name,
      RequestAllPersistentIdsRPCServerReceive, null);
  }

  /// <summary>
  /// This will not allow mutation. This should be locked down if there is risk of the original source being destroyed.
  /// </summary>
  public Dictionary<int, ZDOID> GetAllZdoIdGuids()
  {
    return _registry.Snapshot();
  }

  public void Update()
  {
    DebugSafeTimer.UpdateTimersFromList(_timers);
  }

  public void SyncToPeer(ZDOMan.ZDOPeer? zdoPeer)
  {
    if (ZDOMan.instance == null) return;
    // Non-servers will not send data to players.
    foreach (var zdoId in Service.GetSyncTargets(ZNet.instance.IsServer(), zdoPeer != null))
    {
      zdoPeer!.ForceSendZDO(zdoId);
    }
  }

  // React to the RPC call on a server
  private IEnumerator RequestPersistentIdRPCServerReceive(long sender,
    ZPackage package)
  {
    if (ZDOMan.instance == null || package == null) yield break;
    var persistentId = package.ReadInt();
    var zdoPeer = ZDOMan.instance.GetPeer(sender);
    Logger.LogDebug($"Sending first id across to peer {persistentId}");
    var zdoId = GetZdo(persistentId);
    if (zdoId != null && zdoPeer != null)
    {
      zdoPeer.ForceSendZDO(zdoId.m_uid);
    }

    yield return null;
  }

  private IEnumerator RequestAllPersistentIdsRPCServerReceive(long sender,
    ZPackage package)
  {
    var zdoPeer = ZDOMan.instance.GetPeer(sender);
    SyncToPeer(zdoPeer);

    yield return null;
  }

  public Dictionary<int, ZDO?> PendingPersistentIdQueries = new();
  private readonly Dictionary<int, long> _pendingQueryExpiryUtcTicks = new();

  // sends all the persisted zdoid to the client
  // likely better approach then individual sending which is more likely to desync.
  public ZPackage GetAllServerZdoIds()
  {
    var zPackage = new ZPackage();

    Logger.LogMessage(
      $"Writing {_registry.Count} zdos to a ZPackage");
    foreach (var zdoId in _registry.Values)
    {
      zPackage.Write(zdoId);
    }

    return zPackage;
  }

  /// <summary>
  /// For requesting ZDO that matches the persistentId from server. This will do nothing besides start the request. Use WaitForZDO to wait for the request or GetZdoFromServerAsync which will combine both.
  /// </summary>
  /// <param name="persistentId">The persistent ZDOID int which is the int return of ZdoWatchManager.ZdoIdToId()</param>
  /// <returns>bool</returns>
  public bool RequestZdoFromServer(int persistentId)
  {
    // bail on dedicated only.
    if (ZNet.instance == null || ZRoutedRpc.instance == null || RPC_RequestPersistentIdInstance == null)
    {
      return false;
    }

    if (ZNet.instance.IsServer() && ZNet.instance.IsDedicated())
    {
      return false;
    }

    // request only the single persistentZDO key needed. This is for efficiency especially for large servers that could have many persistent zdos.
    var package = new ZPackage();
    package.Write(persistentId);

    var serverPeer = ZRoutedRpc.instance.GetServerPeerID();
    RPC_RequestPersistentIdInstance.SendPackage(serverPeer, package);
    return true;
  }

  public bool RequestAllPersistentZdosFromServer()
  {
    // bail on dedicated only.
    if (ZNet.instance.IsServer() && ZNet.instance.IsDedicated())
    {
      return false;
    }

    var package = new ZPackage();

    var serverPeer = ZRoutedRpc.instance.GetServerPeerID();
    RPC_RequestAllPersistentIdInstance.SendPackage(serverPeer, package);
    return true;
  }


  /// <summary>
  /// Combines the WaitForZdo and RequestZdoFromServer
  /// </summary>
  /// <param name="persistentId"></param>
  /// <param name="onComplete"></param>
  /// <param name="timeoutInMs"></param>
  /// <returns></returns>
  public IEnumerator GetZdoFromServerAsync(int persistentId,
    Action<ZDO?> onComplete, int timeoutInMs = PersistentIdService.DefaultTimeoutMs)
  {
    if (ZNet.instance == null)
    {
      onComplete(GetZdo(persistentId));
      yield break;
    }

    if (ZNet.instance.IsServer() && ZNet.instance.IsDedicated())
    {
      var zdo = GetZdo(persistentId);
      Logger.LogWarning(
        $"Called GetZdoFromServer for {persistentId} on the server. This should not happen");
      onComplete(zdo);
      yield break;
    }

    var localZdo = GetZdo(persistentId);
    if (localZdo != null)
    {
      onComplete(localZdo);
      yield break;
    }

    var effectiveTimeoutMs = timeoutInMs > 0 ? timeoutInMs : PersistentIdService.DefaultTimeoutMs;
    var nowTicks = DateTime.UtcNow.Ticks;
    var hasActivePending = false;
    if (PendingPersistentIdQueries.ContainsKey(persistentId))
    {
      if (_pendingQueryExpiryUtcTicks.TryGetValue(persistentId, out var expiresAtTicks) &&
          !PersistentIdService.IsPendingQueryExpired(expiresAtTicks, nowTicks))
      {
        hasActivePending = true;
      }
      else
      {
        // Clear stale entry left behind by a cancelled/interrupted coroutine.
        PendingPersistentIdQueries.Remove(persistentId);
        _pendingQueryExpiryUtcTicks.Remove(persistentId);
      }
    }

    if (Service.DecideServerRequest(false, false, false, hasActivePending) == ServerRequestDecision.AlreadyPending)
    {
      // Another caller (e.g. MapPinSync vs PlayerSpawnController) is already waiting on this id.
      // Wait for the local ZDO to arrive instead of immediately failing with null.
      yield return WaitForZdo(persistentId, onComplete, effectiveTimeoutMs, sendRetries: false, ownsPendingEntry: false);
      yield break;
    }

    PendingPersistentIdQueries[persistentId] = null;
    _pendingQueryExpiryUtcTicks[persistentId] =
      nowTicks + TimeSpan.FromMilliseconds(effectiveTimeoutMs).Ticks;
    if (!RequestZdoFromServer(persistentId))
    {
      PendingPersistentIdQueries.Remove(persistentId);
      _pendingQueryExpiryUtcTicks.Remove(persistentId);
      onComplete(null);
      yield break;
    }

    yield return WaitForZdo(persistentId, onComplete, effectiveTimeoutMs, sendRetries: true, ownsPendingEntry: true);
  }

  private IEnumerator WaitForZdo(int persistentId, Action<ZDO?> onComplete,
    int timeoutInMs = PersistentIdService.DefaultTimeoutMs,
    bool sendRetries = true,
    bool ownsPendingEntry = true)
  {
    var effectiveTimeoutMs = timeoutInMs > 0 ? timeoutInMs : PersistentIdService.DefaultTimeoutMs;
    var timer = DebugSafeTimer.StartNew(_timers);
    ZDO? targetZdo = null;
    var hasRetried = false;

    try
    {
      // A bit more efficient than the WaitUntil predicate
      while (targetZdo == null)
      {
        var elapsedMs = (long)timer.ElapsedMilliseconds;
        var step = Service.WaitStep(persistentId, elapsedMs, effectiveTimeoutMs);
        if (step == WaitStepResult.TimedOut || step == WaitStepResult.FoundInvalid) break;
        if (step == WaitStepResult.Found)
        {
          targetZdo = GetZdo(persistentId);
          break;
        }

        if (sendRetries && PersistentIdService.ShouldRetryRequest(elapsedMs, effectiveTimeoutMs, hasRetried))
        {
          hasRetried = true;
          RequestZdoFromServer(persistentId);
        }

        yield return new WaitForFixedUpdate();
      }
    }
    finally
    {
      timer.Clear();
      if (ownsPendingEntry)
      {
        PendingPersistentIdQueries.Remove(persistentId);
        _pendingQueryExpiryUtcTicks.Remove(persistentId);
      }
    }

    if (targetZdo == null)
    {
      Logger.LogWarning(
        $"Timeout for WaitForZdo reached for persistent id {persistentId}, exiting with a failure.");
    }
    else
    {
      Logger.LogDebug(
        $"Completed timer in: {timer.ElapsedMilliseconds} milliseconds");
    }

    onComplete(targetZdo);
  }


  public void Reset()
  {
    _registry.Clear();
    PendingPersistentIdQueries.Clear();
    _pendingQueryExpiryUtcTicks.Clear();
  }

  public static bool GetPersistentID(ZDO zdo, out int id)
  {
    return PersistentIdService.TryReadPersistentId(zdo.GetInt(ZdoVarController.PersistentUidHash, 0), out id);
  }

  public int GetOrCreatePersistentID(ZDO? zdo)
  {
    if (zdo == null)
    {
      Logger.LogWarning(
        "GetOrCreatePersistentID called with a null ZDO, this will be disabled in the future.");
      return 0;
    }
    var existing = zdo.GetInt(ZdoVarController.PersistentUidHash, 0);
    return Service.GetOrCreate(zdo.m_uid, existing,
      newId => zdo.Set(ZdoVarController.PersistentUidHash, newId, false));
  }

  public void HandleRegisterPersistentId(ZDO zdo)
  {
    if (!GetPersistentID(zdo, out var id))
    {
      return;
    }

    _registry.Register(id, zdo.m_uid);
  }

  private void HandleDeregisterPersistentId(ZDO zdo)
  {
    if (!GetPersistentID(zdo, out var id))
      return;

    // only remove the mapping if it still points at this ZDO. Another ZDO may have registered the same id since.
    _registry.Deregister(id, zdo.m_uid);
  }

  public void Deserialize(ZDO zdo)
  {
    HandleRegisterPersistentId(zdo);

    ZdoCallbackInvoker.TryInvoke(OnDeserialize, zdo, e => Logger.LogError($"OnDeserialize had an error: {e}"));
  }

  public void Load(ZDO zdo)
  {
    HandleRegisterPersistentId(zdo);
    ZdoCallbackInvoker.TryInvoke(OnLoad, zdo, e => Logger.LogError($"OnLoad had an error: {e}"));
  }

  public void Reset(ZDO zdo)
  {
    // ZDOMan.SaveCleanup calls Reset on every save clone after a world save. Clones share m_uid and ZDO data with the live ZDO (ZDO.Equals/GetHashCode use m_uid),
    // so treating them as removals would deregister every persistent id and notify subscribers (vehicles, power) for each saved chunk.
    if (!PersistentIdService.ShouldHandleReset(zdo.SaveClone)) return;

    HandleDeregisterPersistentId(zdo);
    ZdoCallbackInvoker.TryInvoke(OnReset, zdo, e => Logger.LogError($"OnReset had an error: {e}"));
  }

  /// <summary>
  /// Gets the ZDO from the persistent ZDOID int
  /// </summary>
  /// <param name="id"></param>
  /// <returns>ZDO|null</returns>
  public ZDO? GetZdo(int id)
  {
    if (ZDOMan.instance == null) return null;
    return _registry.TryGet(id, out var zdo) ? ZDOMan.instance.GetZDO(zdo) : null;
  }

  public GameObject? GetGameObject(int id)
  {
    var instance = GetInstance(id);
    return instance
      ? instance?.gameObject
      : null;
  }

  public ZNetView? GetInstance(int id)
  {
    var zdo = GetZdo(id);
    if (zdo == null) return null;
    var output = ZNetScene.instance.FindInstance(zdo);
    return output;
  }
}