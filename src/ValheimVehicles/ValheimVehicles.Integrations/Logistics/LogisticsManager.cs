using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using BepInEx;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.Shared;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Server-authoritative ZDO-level Logistics Manager.
/// - Tracks all Supply / Demand / Buffer crate ZDOs across loaded AND unloaded zones.
/// - Resolves unloaded vehicle-mounted crate positions from parent vehicle ZDO poses.
/// - Executes transfers directly on ZDOVars.s_items for unloaded/server-owned crates, and uses
///   a 2-step atomic RPC commit (with automatic rollback) when a remote peer owns a loaded Container.
/// - Manages Local (BepInEx config folder) and ServerSynced (world-scoped) JSON presets.
/// </summary>
public class LogisticsManager : MonoBehaviour
{
  private sealed class PendingRemoteTransfer
  {
    [ExcludeFromCodeCoverage(Justification = "Internal pending RPC transfer state record.")]
    public PendingRemoteTransfer() { }

    public string TransferId = string.Empty;
    public LogisticsTransferOrder Order;
    public ZDOID SourceZdoId;
    public ZDOID DestZdoId;
    public Vector3 SourcePos;
    public Vector3 DestPos;
    public double CreatedAtSeconds;
    public string TakenItemsBase64 = string.Empty;
    public int TakenCount;
    public List<(PowerStorageData Storage, float Amount)>? ReservedPowerDeductions;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour constructor and runtime scratch-buffer initialization.")]
  protected LogisticsManager() { }

  public static LogisticsManager? Instance { get; private set; }

  public LogisticsPresetRepository Presets { get; } = new();
  [ExcludeFromCodeCoverage(Justification = "Runtime MonoBehaviour snapshot scratch dictionary accessor.")]
  public IReadOnlyDictionary<string, LogisticsContainerSnapshot> LatestSnapshots => _snapshotScratch;
  public event Action? OnPresetsChanged;

  private readonly LogisticsSpatialGrid _spatialGrid = new(16f);
  private readonly LogisticsTransferPlanner _planner = new();
  private readonly Dictionary<ZDOID, LogisticsCrateComponent> _loadedCrates = new();
  private readonly Dictionary<string, ZDOID> _crateIdToZdoId = new(StringComparer.Ordinal);
  private readonly Dictionary<string, double> _lastTransferTimes = new(StringComparer.Ordinal);
  private readonly Dictionary<int, bool> _vehicleDockedStates = new();
  private readonly Dictionary<string, PendingRemoteTransfer> _pendingTransfers = new(StringComparer.Ordinal);
  private readonly HashSet<long> _syncedPresetPeers = new();

  private readonly Dictionary<string, LogisticsContainerSnapshot> _snapshotScratch = new(StringComparer.Ordinal);
  private readonly List<LogisticsTransferOrder> _orderScratch = new(32);
  private readonly List<LogisticsTransferVisualEvent> _visualBatchScratch = new(32);
  private readonly List<ZDO> _crateZdoCache = new(64);
  private readonly List<float> _srcEnergyScratch = new(8);
  private readonly List<float> _dstEnergyScratch = new(8);
  private readonly List<LogisticsStorageDeduction> _deductionScratch = new(8);

  public static readonly int SupplyHash = LogisticsPrefabNames.SupplyCrate.GetStableHashCode();
  public static readonly int DemandHash = LogisticsPrefabNames.DemandCrate.GetStableHashCode();
  public static readonly int BufferHash = LogisticsPrefabNames.BufferCrate.GetStableHashCode();
  public static readonly int CollectorHash = LogisticsPrefabNames.CollectorCrate.GetStableHashCode();

  private float _nextServerTick;
  private float _nextZdoScanTime;
  private float _nextDiagnosticLogTime;
  private string _loadedWorldKey = string.Empty;
  private const float ServerTickInterval = 0.5f;
  private const float ZdoScanInterval = 2.0f;
  private const float DiagnosticLogInterval = 10.0f;
  private const double PendingTransferTimeoutSeconds = 8.0;

  [ExcludeFromCodeCoverage(Justification = "Unity GameObject/MonoBehaviour singleton factory.")]
  public static LogisticsManager? EnsureInstance()
  {
    if (Instance != null) return Instance;
    var go = new GameObject("ValheimVehicles_LogisticsManager");
    DontDestroyOnLoad(go);
    Instance = go.AddComponent<LogisticsManager>();
    go.AddComponent<LogisticsTransferVisualPool>();
    go.AddComponent<LogisticsUIPanel>();
    return Instance;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle.")]
  private void Awake()
  {
    if (Instance != null && Instance != this)
    {
      Destroy(gameObject);
      return;
    }
    Instance = this;
    LoadLocalPresetsFromDisk();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour lifecycle.")]
  private void OnDestroy()
  {
    if (Instance == this)
    {
      Instance = null;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNet world-start lifecycle adapter.")]
  public void OnWorldStarted()
  {
    _loadedWorldKey = string.Empty;
    _syncedPresetPeers.Clear();
    _pendingTransfers.Clear();
    _lastTransferTimes.Clear();
    _crateZdoCache.Clear();
    _snapshotScratch.Clear();
    _crateIdToZdoId.Clear();
    _nextServerTick = 0f;
    _nextZdoScanTime = 0f;
    _nextDiagnosticLogTime = 0f;
    _planner.LoopDetector.ClearAll();
    LoadLocalPresetsFromDisk();

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      Server_LoadPresetsFromDisk();
      LoggerProvider.LogInfo("[LogisticsManager] Initialized on server.");
    }
    else
    {
      LogisticsRPC.RequestFullPresetSync();
      LoggerProvider.LogInfo("[LogisticsManager] Initialized on client.");
    }
  }

  /// <summary>
  /// Resolves the nearest loaded LogisticsCrateComponent within <paramref name="maxDistance"/>
  /// and returns its <c>eitr-pylon-connection-point</c> world position and root transform.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity Transform lookup over loaded LogisticsCrateComponent instances.")]
  public bool TryResolveConnectionPoint(
    Vector3 approxWorldPos,
    out Vector3 connectionPointPos,
    out Transform? crateRoot,
    float maxDistance = 2.5f)
  {
    var bestDistSqr = maxDistance * maxDistance;
    LogisticsCrateComponent? best = null;

    foreach (var kvp in _loadedCrates)
    {
      var crate = kvp.Value;
      if (crate == null) continue;
      var distSqr = (crate.transform.position - approxWorldPos).sqrMagnitude;
      if (distSqr <= bestDistSqr)
      {
        bestDistSqr = distSqr;
        best = crate;
      }
    }

    if (best != null)
    {
      connectionPointPos = best.GetConnectionPointWorldPosition();
      crateRoot = best.transform;
      return true;
    }

    connectionPointPos = approxWorldPos + Vector3.up * 0.9f;
    crateRoot = null;
    return false;
  }

  /// <summary>
  /// Lightweight client/host query of nearby loaded logistics crates on the same channel
  /// within effective transfer range, used for live hover status indicators.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity Transform proximity query over loaded LogisticsCrateComponent instances.")]
  public void QueryNearbyLinks(
    LogisticsCrateComponent self,
    LogisticsCrateSettings selfSettings,
    LogisticsGlobalDefaults defaults,
    out bool hasSupplyInRange,
    out bool hasDemandInRange)
  {
    hasSupplyInRange = false;
    hasDemandInRange = false;
    if (self == null || selfSettings == null || !selfSettings.Enabled) return;

    var selfPos = self.transform.position;
    var selfRadius = selfSettings.ResolveTransferRadius(defaults);
    var selfChannel = selfSettings.NormalizedChannelId;

    foreach (var kvp in _loadedCrates)
    {
      var other = kvp.Value;
      if (other == null || other == self) continue;

      var otherSettings = other.GetCurrentSettings();
      if (!otherSettings.Enabled) continue;
      if (!string.Equals(selfChannel, otherSettings.NormalizedChannelId, StringComparison.Ordinal)) continue;

      var effectiveRadius = Mathf.Min(selfRadius, otherSettings.ResolveTransferRadius(defaults));
      if ((other.transform.position - selfPos).sqrMagnitude > effectiveRadius * effectiveRadius) continue;

      switch (self.DefaultRole)
      {
        case LogisticsCrateRole.Demand:
          if (other.DefaultRole == LogisticsCrateRole.Supply ||
              other.DefaultRole == LogisticsCrateRole.Buffer ||
              (other.DefaultRole == LogisticsCrateRole.Collector && otherSettings.ActAsSupplyCrate))
          {
            hasSupplyInRange = true;
          }
          break;
        case LogisticsCrateRole.Supply:
          if (other.DefaultRole == LogisticsCrateRole.Demand || other.DefaultRole == LogisticsCrateRole.Buffer)
          {
            hasDemandInRange = true;
          }
          break;
        case LogisticsCrateRole.Collector:
          if (selfSettings.ActAsSupplyCrate &&
              (other.DefaultRole == LogisticsCrateRole.Demand || other.DefaultRole == LogisticsCrateRole.Buffer))
          {
            hasDemandInRange = true;
          }
          break;
        case LogisticsCrateRole.Buffer:
          if (other.DefaultRole == LogisticsCrateRole.Supply ||
              (other.DefaultRole == LogisticsCrateRole.Collector && otherSettings.ActAsSupplyCrate))
          {
            hasSupplyInRange = true;
          }
          else if (other.DefaultRole == LogisticsCrateRole.Demand)
          {
            hasDemandInRange = true;
          }
          break;
      }

      if (hasSupplyInRange && hasDemandInRange) return;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Loaded MonoBehaviour crate registry mutator.")]
  public void RegisterLoadedCrate(LogisticsCrateComponent crate)
  {
    if (crate == null) return;
    var id = crate.ZdoId;
    if (!id.IsNone())
    {
      _loadedCrates[id] = crate;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Loaded MonoBehaviour crate registry mutator.")]
  public void UnregisterLoadedCrate(LogisticsCrateComponent crate)
  {
    if (crate == null) return;
    var id = crate.ZdoId;
    if (!id.IsNone())
    {
      _loadedCrates.Remove(id);
    }
  }

  /// <summary>
  /// Vehicle/station callback hook for non-rail vehicles or custom docking pads.
  /// Rail cars are also automatically queried via RailNetworkController.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "MonoBehaviour runtime vehicle-docked state cache.")]
  public void SetVehicleDockedState(int persistentVehicleId, bool isDocked)
  {
    if (persistentVehicleId == 0) return;
    _vehicleDockedStates[persistentVehicleId] = isDocked;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Update tick wrapper.")]
  private void Update()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    if (!(LogisticsConfig.EnableLogisticsSystem?.Value ?? true)) return;

    if (string.IsNullOrEmpty(_loadedWorldKey))
    {
      Server_LoadPresetsFromDisk();
    }

    Server_SyncPresetsToNewPeers();

    var now = Time.time;
    if (now < _nextServerTick) return;
    var tickInterval = Mathf.Clamp(LogisticsConfig.ServerTickIntervalSeconds?.Value ?? ServerTickInterval, 0.25f, 10f);
    _nextServerTick = now + tickInterval;

    CleanupTimedOutTransfers(now);

    if (now >= _nextZdoScanTime)
    {
      _nextZdoScanTime = now + ZdoScanInterval;
      Server_RefreshCrateZdoCache();
    }

    Server_StepLogistics(now);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan.m_objectsByID scan adapter.")]
  private void Server_RefreshCrateZdoCache()
  {
    _crateZdoCache.Clear();
    if (ZDOMan.instance == null) return;

    foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
    {
      if (zdo == null || !zdo.IsValid()) continue;
      var hash = zdo.GetPrefab();
      if (hash == SupplyHash || hash == DemandHash || hash == BufferHash || hash == CollectorHash)
      {
        _crateZdoCache.Add(zdo);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan/ZDO server logistics tick wrapper; planning is tested in LogisticsTransferPlanner.")]
  private void Server_StepLogistics(double nowSeconds)
  {
    if (_crateZdoCache.Count < 2) return;

    var defaults = LogisticsConfig.BuildGlobalDefaults();
    var maxTransfers = Mathf.Clamp(LogisticsConfig.MaxTransfersPerTick?.Value ?? 32, 1, 256);

    _snapshotScratch.Clear();
    _crateIdToZdoId.Clear();
    _spatialGrid.Clear();

    for (var i = 0; i < _crateZdoCache.Count; i++)
    {
      var zdo = _crateZdoCache[i];
      if (zdo == null || !zdo.IsValid()) continue;
      if (!TryGetRoleFromHash(zdo.GetPrefab(), out var role)) continue;

      var crateId = LogisticsCrateZdoCodec.GetOrCreateCrateId(zdo, writeIfMissing: false);
      if (string.IsNullOrEmpty(crateId)) continue;

      var settings = LogisticsCrateZdoCodec.ReadSettings(zdo, role);
      var parentVehicleId = zdo.GetInt(VehicleZdoVars.MBParentId, 0);
      var worldPos = ResolveCrateWorldPosition(zdo, parentVehicleId);
      var isDocked = parentVehicleId != 0 && IsVehicleDocked(parentVehicleId);
      var (w, h) = LogisticsConfig.GetContainerDimensions(role);

      var isInUse = zdo.GetBool(ZDOVars.s_inUse, false);
      Inventory inv;
      if (_loadedCrates.TryGetValue(zdo.m_uid, out var loaded) &&
          loaded != null &&
          loaded.NativeContainer != null)
      {
        isInUse = isInUse || loaded.NativeContainer.IsInUse();
        inv = loaded.NativeContainer.GetInventory();
        w = loaded.NativeContainer.m_width;
        h = loaded.NativeContainer.m_height;
      }
      else
      {
        inv = LogisticsZdoInventoryHelper.DecodeFromZdo(zdo, w, h);
      }

      var snap = new LogisticsContainerSnapshot
      {
        CrateId = crateId,
        Position = worldPos,
        ParentVehicleId = parentVehicleId,
        IsVehicleDocked = isDocked,
        IsInUse = isInUse,
        Width = w,
        Height = h,
        Settings = settings,
        LastTransferTimeSeconds = _lastTransferTimes.TryGetValue(crateId, out var lastT)
          ? lastT
          : double.NegativeInfinity
      };
      LogisticsZdoInventoryHelper.PopulateSlotSnapshots(inv, snap.Slots);

      _snapshotScratch[crateId] = snap;
      _crateIdToZdoId[crateId] = zdo.m_uid;
      _spatialGrid.Upsert(crateId, worldPos);
    }

    _orderScratch.Clear();
    _planner.PlanTransfers(_snapshotScratch, _spatialGrid, defaults, nowSeconds, maxTransfers, _orderScratch);

    if (nowSeconds >= _nextDiagnosticLogTime)
    {
      _nextDiagnosticLogTime = (float)nowSeconds + DiagnosticLogInterval;
      LogServerTickDiagnostics();
    }

    // Sync loop warnings back to crate ZDOs (and clear stale persisted flags when no longer flagged)
    foreach (var kvp in _crateIdToZdoId)
    {
      var zdo = ZDOMan.instance?.GetZDO(kvp.Value);
      if (zdo == null) continue;

      if (_planner.LoopDetector.TryGetFlag(kvp.Key, out var loopStatus))
      {
        if (!zdo.GetBool(LogisticsCrateZdoCodec.ZdoKeyLoopFlagged, false))
        {
          LogisticsCrateZdoCodec.WriteLoopStatus(zdo, loopStatus);
          Server_SyncCrateMetadata(zdo);
          if (_loadedCrates.TryGetValue(kvp.Value, out var comp) && comp != null)
          {
            comp.RefreshStatusIndicator();
          }
        }
      }
      else if (zdo.GetBool(LogisticsCrateZdoCodec.ZdoKeyLoopFlagged, false))
      {
        LogisticsCrateZdoCodec.WriteLoopStatus(zdo, default);
        Server_SyncCrateMetadata(zdo);
        if (_loadedCrates.TryGetValue(kvp.Value, out var comp) && comp != null)
        {
          comp.RefreshStatusIndicator();
        }
      }

      if (!defaults.RequireEitrPower && LogisticsCrateZdoCodec.ReadInsufficientPower(zdo))
      {
        SetCrateInsufficientPower(zdo, false);
      }
    }

    _visualBatchScratch.Clear();
    for (var i = 0; i < _orderScratch.Count; i++)
    {
      ExecutePlannedOrder(_orderScratch[i], defaults, nowSeconds);
    }

    if (_visualBatchScratch.Count > 0)
    {
      LogisticsRPC.BroadcastTransferVisuals(_visualBatchScratch);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan/LogisticsRPC transfer dispatch adapter; routing rules are tested in LogisticsMultiplayerSyncHelper.")]
  private void ExecutePlannedOrder(LogisticsTransferOrder order, LogisticsGlobalDefaults defaults, double nowSeconds)
  {
    if (HasPendingTransfer(order)) return;
    if (!_crateIdToZdoId.TryGetValue(order.SourceCrateId, out var srcZdoId)) return;
    if (!_crateIdToZdoId.TryGetValue(order.DestCrateId, out var dstZdoId)) return;
    if (ZDOMan.instance == null) return;

    var srcZdo = ZDOMan.instance.GetZDO(srcZdoId);
    var dstZdo = ZDOMan.instance.GetZDO(dstZdoId);
    if (srcZdo == null || dstZdo == null) return;

    var srcPos = _snapshotScratch.TryGetValue(order.SourceCrateId, out var srcSnap) ? srcSnap.Position : srcZdo.GetPosition();
    var dstPos = _snapshotScratch.TryGetValue(order.DestCrateId, out var dstSnap) ? dstSnap.Position : dstZdo.GetPosition();

    if (!TryReserveEitrForTransfer(srcZdo, dstZdo, defaults, out var reservedDeductions))
    {
      SetCrateInsufficientPower(srcZdo, true);
      SetCrateInsufficientPower(dstZdo, true);
      LoggerProvider.LogInfo($"[LogisticsManager] Insufficient Eitr power for {order.ItemPrefabName} x{order.Count} ({order.SourceCrateId} -> {order.DestCrateId}).");
      return;
    }

    SetCrateInsufficientPower(srcZdo, false);
    SetCrateInsufficientPower(dstZdo, false);

    var mySessionId = ZDOMan.GetSessionID();
    var srcOwner = srcZdo.GetOwner();
    var dstOwner = dstZdo.GetOwner();

    var executionMode = LogisticsMultiplayerSyncHelper.ResolveTransferExecutionMode(
      srcOwner,
      IsPeerConnected(srcOwner),
      dstOwner,
      IsPeerConnected(dstOwner),
      mySessionId);

    // Fast path: neither side is owned by a connected remote peer -> execute atomically on server right now
    if (executionMode == LogisticsTransferExecutionMode.DirectZdo)
    {
      if (ExecuteLocalOrZdoTransfer(srcZdo, dstZdo, order, out var movedCount) && movedCount > 0)
      {
        LoggerProvider.LogInfo($"[LogisticsManager] DirectZdo transfer: {order.ItemPrefabName} x{movedCount} ({order.SourceCrateId} -> {order.DestCrateId}).");
        RecordCompletedTransfer(order, srcPos, dstPos, movedCount, defaults, nowSeconds, emitVisualDirectly: false);
      }
      else
      {
        LoggerProvider.LogInfo($"[LogisticsManager] DirectZdo transfer failed/0-moved: {order.ItemPrefabName} x{order.Count} ({order.SourceCrateId} -> {order.DestCrateId}), srcInUse={srcZdo.GetBool(ZDOVars.s_inUse, false)}, dstInUse={dstZdo.GetBool(ZDOVars.s_inUse, false)}.");
        RefundReservedEitr(reservedDeductions);
      }
      return;
    }

    // Remote peer path: 2-step atomic commit via LogisticsRPC
    var transferId = $"tx_{Guid.NewGuid():N}".Substring(0, 16);
    var pending = new PendingRemoteTransfer
    {
      TransferId = transferId,
      Order = order,
      SourceZdoId = srcZdoId,
      DestZdoId = dstZdoId,
      SourcePos = srcPos,
      DestPos = dstPos,
      CreatedAtSeconds = nowSeconds,
      ReservedPowerDeductions = reservedDeductions
    };
    _pendingTransfers[transferId] = pending;

    if (executionMode == LogisticsTransferExecutionMode.RemoteSourceFirst)
    {
      LoggerProvider.LogInfo($"[LogisticsManager] RemoteSourceFirst tx={transferId}: SendTryTakeItems to peer={srcOwner} for {order.ItemPrefabName} x{order.Count} ({order.SourceCrateId} -> {order.DestCrateId}).");
      LogisticsRPC.SendTryTakeItems(
        srcOwner,
        transferId,
        srcZdoId,
        order.ItemPrefabName,
        order.Count,
        order.MatchExactQuality,
        order.Quality);
    }
    else
    {
      // Source is server/unloaded, destination is remote peer-owned
      if (!TryTakeFromLocalOrZdo(srcZdo, order.SourceRole, order.ItemPrefabName, order.Count, order.MatchExactQuality, order.Quality, out var takenItems) ||
          takenItems.Count == 0)
      {
        LoggerProvider.LogInfo($"[LogisticsManager] LocalSourceRemoteDest tx={transferId}: local take failed for {order.ItemPrefabName} x{order.Count} from {order.SourceCrateId}.");
        RefundReservedEitr(pending.ReservedPowerDeductions);
        _pendingTransfers.Remove(transferId);
        return;
      }

      pending.TakenCount = CountTotalStack(takenItems);
      pending.TakenItemsBase64 = LogisticsZdoInventoryHelper.SerializeItemsToBase64(takenItems);
      LoggerProvider.LogInfo($"[LogisticsManager] LocalSourceRemoteDest tx={transferId}: SendTryAddItems to peer={dstOwner} for {order.ItemPrefabName} x{pending.TakenCount} ({order.SourceCrateId} -> {order.DestCrateId}).");
      LogisticsRPC.SendTryAddItems(dstOwner, transferId, dstZdoId, pending.TakenItemsBase64);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Pending remote-transfer dictionary lookup.")]
  private bool HasPendingTransfer(LogisticsTransferOrder order)
  {
    foreach (var pending in _pendingTransfers.Values)
    {
      if (string.Equals(pending.Order.SourceCrateId, order.SourceCrateId, StringComparison.Ordinal) &&
          string.Equals(pending.Order.DestCrateId, order.DestCrateId, StringComparison.Ordinal) &&
          string.Equals(pending.Order.ItemPrefabName, order.ItemPrefabName, StringComparison.Ordinal))
      {
        return true;
      }
    }

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO inventory transfer adapter.")]
  private bool ExecuteLocalOrZdoTransfer(ZDO srcZdo, ZDO dstZdo, LogisticsTransferOrder order, out int movedCount)
  {
    movedCount = 0;
    if (srcZdo.GetBool(ZDOVars.s_inUse, false) || dstZdo.GetBool(ZDOVars.s_inUse, false)) return false;

    if (!TryTakeFromLocalOrZdo(srcZdo, order.SourceRole, order.ItemPrefabName, order.Count, order.MatchExactQuality, order.Quality, out var takenItems) ||
        takenItems.Count == 0)
    {
      return false;
    }

    var added = TryAddToLocalOrZdo(dstZdo, order.DestRole, takenItems, out var remainder);
    if (remainder.Count > 0)
    {
      // Refund any unplaced remainder back to source -> zero item loss
      TryAddToLocalOrZdo(srcZdo, order.SourceRole, remainder, out _);
    }

    movedCount = added;
    return added > 0;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container/ZDO item-take adapter.")]
  private bool TryTakeFromLocalOrZdo(
    ZDO zdo,
    LogisticsCrateRole role,
    string itemPrefabName,
    int count,
    bool matchExactQuality,
    int quality,
    out List<ItemDrop.ItemData> taken)
  {
    taken = new List<ItemDrop.ItemData>();
    if (_loadedCrates.TryGetValue(zdo.m_uid, out var loaded) &&
        loaded != null &&
        loaded.NativeContainer != null)
    {
      if (loaded.NativeContainer.IsInUse()) return false;
      var removed = LogisticsZdoInventoryHelper.TryTakeMatchingItems(
        loaded.NativeContainer.GetInventory(),
        itemPrefabName,
        count,
        matchExactQuality,
        quality,
        out taken);
      if (removed > 0)
      {
        loaded.NativeContainer.Save();
      }
      return removed > 0;
    }

    var (w, h) = LogisticsConfig.GetContainerDimensions(role);
    var inv = LogisticsZdoInventoryHelper.DecodeFromZdo(zdo, w, h);
    var took = LogisticsZdoInventoryHelper.TryTakeMatchingItems(inv, itemPrefabName, count, matchExactQuality, quality, out taken);
    if (took > 0)
    {
      LogisticsZdoInventoryHelper.SaveToZdo(zdo, inv);
      ZDOMan.instance?.ForceSendZDO(zdo.m_uid);
    }
    return took > 0;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Container/ZDO item-add adapter.")]
  private int TryAddToLocalOrZdo(
    ZDO zdo,
    LogisticsCrateRole role,
    List<ItemDrop.ItemData> items,
    out List<ItemDrop.ItemData> remainder)
  {
    if (_loadedCrates.TryGetValue(zdo.m_uid, out var loaded) &&
        loaded != null &&
        loaded.NativeContainer != null)
    {
      if (loaded.NativeContainer.IsInUse())
      {
        remainder = new List<ItemDrop.ItemData>(items);
        return 0;
      }

      var addedLive = LogisticsZdoInventoryHelper.TryAddItems(loaded.NativeContainer.GetInventory(), items, out remainder);
      if (addedLive > 0)
      {
        loaded.NativeContainer.Save();
      }
      return addedLive;
    }

    var (w, h) = LogisticsConfig.GetContainerDimensions(role);
    var inv = LogisticsZdoInventoryHelper.DecodeFromZdo(zdo, w, h);
    var added = LogisticsZdoInventoryHelper.TryAddItems(inv, items, out remainder);
    if (added > 0)
    {
      LogisticsZdoInventoryHelper.SaveToZdo(zdo, inv);
      ZDOMan.instance?.ForceSendZDO(zdo.m_uid);
    }
    return added;
  }

  // --- Remote Peer 2-Step Atomic Commit Handlers ---

  [ExcludeFromCodeCoverage(Justification = "Valheim peer Container/LogisticsRPC take handler.")]
  public void Peer_HandleTryTakeItems(
    string transferId,
    ZDOID sourceZdoId,
    string itemPrefabName,
    int count,
    bool matchExactQuality,
    int quality)
  {
    if (!_loadedCrates.TryGetValue(sourceZdoId, out var crate) ||
        crate == null ||
        crate.NetView == null ||
        !crate.NetView.IsValid() ||
        !crate.NetView.IsOwner() ||
        crate.NativeContainer == null ||
        crate.NativeContainer.IsInUse())
    {
      LoggerProvider.LogDebug($"[LogisticsManager] Peer_HandleTryTakeItems rejected for {sourceZdoId} ({itemPrefabName} x{count}).");
      LogisticsRPC.SendTakeItemsAck(transferId, false, 0, string.Empty);
      return;
    }

    var takenCount = LogisticsZdoInventoryHelper.TryTakeMatchingItems(
      crate.NativeContainer.GetInventory(),
      itemPrefabName,
      count,
      matchExactQuality,
      quality,
      out var taken);

    if (takenCount > 0)
    {
      crate.NativeContainer.Save();
      var payload = LogisticsZdoInventoryHelper.SerializeItemsToBase64(taken);
      LogisticsRPC.SendTakeItemsAck(transferId, true, takenCount, payload);
    }
    else
    {
      LogisticsRPC.SendTakeItemsAck(transferId, false, 0, string.Empty);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server LogisticsRPC take-ack handler; routing rules are tested in LogisticsMultiplayerSyncHelper.")]
  public void Server_HandleTakeItemsAck(string transferId, bool success, int takenCount, string serializedItemsBase64)
  {
    if (!_pendingTransfers.TryGetValue(transferId, out var pending)) return;
    if (!success || takenCount <= 0 || string.IsNullOrEmpty(serializedItemsBase64))
    {
      LoggerProvider.LogInfo($"[LogisticsManager] TakeItemsAck failed tx={transferId}: success={success}, takenCount={takenCount}.");
      RefundReservedEitr(pending.ReservedPowerDeductions);
      _pendingTransfers.Remove(transferId);
      return;
    }

    pending.TakenCount = takenCount;
    pending.TakenItemsBase64 = serializedItemsBase64;

    var dstZdo = ZDOMan.instance?.GetZDO(pending.DestZdoId);
    if (dstZdo == null)
    {
      RefundReservedEitr(pending.ReservedPowerDeductions);
      RefundToSource(pending, serializedItemsBase64);
      _pendingTransfers.Remove(transferId);
      return;
    }

    var mySessionId = ZDOMan.GetSessionID();
    var dstOwner = dstZdo.GetOwner();
    if (LogisticsMultiplayerSyncHelper.IsConnectedRemotePeerOwner(dstOwner, mySessionId, IsPeerConnected(dstOwner)))
    {
      LogisticsRPC.SendTryAddItems(dstOwner, transferId, pending.DestZdoId, serializedItemsBase64);
      return;
    }

    // Destination is server/unloaded
    var items = LogisticsZdoInventoryHelper.DeserializeItemsFromBase64(serializedItemsBase64);
    var added = TryAddToLocalOrZdo(dstZdo, pending.Order.DestRole, items, out var remainder);
    if (remainder.Count > 0)
    {
      RefundToSource(pending, LogisticsZdoInventoryHelper.SerializeItemsToBase64(remainder));
    }

    if (added > 0)
    {
      RecordCompletedTransfer(
        pending.Order,
        pending.SourcePos,
        pending.DestPos,
        added,
        LogisticsConfig.BuildGlobalDefaults(),
        Time.time,
        emitVisualDirectly: true);
    }
    else
    {
      RefundReservedEitr(pending.ReservedPowerDeductions);
    }

    _pendingTransfers.Remove(transferId);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim peer Container/LogisticsRPC add handler.")]
  public void Peer_HandleTryAddItems(string transferId, ZDOID destZdoId, string serializedItemsBase64)
  {
    if (string.IsNullOrEmpty(serializedItemsBase64))
    {
      LogisticsRPC.SendAddItemsAck(transferId, 0, string.Empty);
      return;
    }

    if (!_loadedCrates.TryGetValue(destZdoId, out var crate) ||
        crate == null ||
        crate.NetView == null ||
        !crate.NetView.IsValid() ||
        !crate.NetView.IsOwner() ||
        crate.NativeContainer == null ||
        crate.NativeContainer.IsInUse())
    {
      LogisticsRPC.SendAddItemsAck(transferId, 0, serializedItemsBase64);
      return;
    }

    var items = LogisticsZdoInventoryHelper.DeserializeItemsFromBase64(serializedItemsBase64);
    var added = LogisticsZdoInventoryHelper.TryAddItems(crate.NativeContainer.GetInventory(), items, out var remainder);
    if (added > 0)
    {
      crate.NativeContainer.Save();
    }

    var remBase64 = LogisticsZdoInventoryHelper.SerializeItemsToBase64(remainder);
    LogisticsRPC.SendAddItemsAck(transferId, added, remBase64);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server LogisticsRPC add-ack handler.")]
  public void Server_HandleAddItemsAck(string transferId, int addedCount, string remainderItemsBase64)
  {
    if (!_pendingTransfers.TryGetValue(transferId, out var pending)) return;
    _pendingTransfers.Remove(transferId);

    if (!string.IsNullOrEmpty(remainderItemsBase64))
    {
      RefundToSource(pending, remainderItemsBase64);
    }

    if (addedCount > 0)
    {
      LoggerProvider.LogInfo($"[LogisticsManager] AddItemsAck completed tx={transferId}: added={addedCount} ({pending.Order.ItemPrefabName}, {pending.Order.SourceCrateId} -> {pending.Order.DestCrateId}).");
      RecordCompletedTransfer(
        pending.Order,
        pending.SourcePos,
        pending.DestPos,
        addedCount,
        LogisticsConfig.BuildGlobalDefaults(),
        Time.time,
        emitVisualDirectly: true);
    }
    else
    {
      RefundReservedEitr(pending.ReservedPowerDeductions);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO/LogisticsRPC rollback refund adapter.")]
  private void RefundToSource(PendingRemoteTransfer pending, string remainderBase64)
  {
    if (string.IsNullOrEmpty(remainderBase64) || ZDOMan.instance == null) return;
    var srcZdo = ZDOMan.instance.GetZDO(pending.SourceZdoId);
    if (srcZdo == null) return;

    var mySessionId = ZDOMan.GetSessionID();
    var srcOwner = srcZdo.GetOwner();
    if (LogisticsMultiplayerSyncHelper.IsConnectedRemotePeerOwner(srcOwner, mySessionId, IsPeerConnected(srcOwner)))
    {
      LogisticsRPC.SendTryAddItems(srcOwner, $"refund_{pending.TransferId}", pending.SourceZdoId, remainderBase64);
      return;
    }

    var items = LogisticsZdoInventoryHelper.DeserializeItemsFromBase64(remainderBase64);
    TryAddToLocalOrZdo(srcZdo, pending.Order.SourceRole, items, out _);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim transfer recording and LogisticsRPC visual broadcast adapter.")]
  private void RecordCompletedTransfer(
    LogisticsTransferOrder order,
    Vector3 srcPos,
    Vector3 dstPos,
    int movedCount,
    LogisticsGlobalDefaults defaults,
    double nowSeconds,
    bool emitVisualDirectly)
  {
    _lastTransferTimes[order.SourceCrateId] = nowSeconds;
    _lastTransferTimes[order.DestCrateId] = nowSeconds;

    // Buffer crates legitimately act as intermediaries (Supply -> Buffer -> Demand) in the strict DAG,
    // so receiving from Supply and delivering to Demand is normal flow, not a churn loop.
    if (order.SourceRole != LogisticsCrateRole.Buffer)
    {
      _planner.LoopDetector.RecordTransferAndCheckChurn(
        order.SourceCrateId,
        order.ItemPrefabName,
        isInbound: false,
        nowSeconds,
        defaults.LoopChurnThreshold,
        defaults.LoopChurnWindowSeconds,
        counterpartCrateId: order.DestCrateId);
    }

    if (order.DestRole != LogisticsCrateRole.Buffer)
    {
      _planner.LoopDetector.RecordTransferAndCheckChurn(
        order.DestCrateId,
        order.ItemPrefabName,
        isInbound: true,
        nowSeconds,
        defaults.LoopChurnThreshold,
        defaults.LoopChurnWindowSeconds,
        counterpartCrateId: order.SourceCrateId);
    }

    var evt = new LogisticsTransferVisualEvent(
      srcPos,
      dstPos,
      order.ItemPrefabName,
      movedCount,
      order.SourceRole,
      order.DestRole);

    if (emitVisualDirectly)
    {
      LogisticsRPC.BroadcastTransferVisuals(new[] { evt });
    }
    else
    {
      _visualBatchScratch.Add(evt);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Pending transfer timeout cleanup adapter.")]
  private void CleanupTimedOutTransfers(double nowSeconds)
  {
    if (_pendingTransfers.Count == 0) return;
    List<string>? expired = null;
    foreach (var kvp in _pendingTransfers)
    {
      if (nowSeconds - kvp.Value.CreatedAtSeconds > PendingTransferTimeoutSeconds)
      {
        expired ??= new List<string>();
        expired.Add(kvp.Key);
      }
    }

    if (expired != null)
    {
      for (var i = 0; i < expired.Count; i++)
      {
        if (_pendingTransfers.TryGetValue(expired[i], out var timedOut))
        {
          LoggerProvider.LogInfo($"[LogisticsManager] Pending transfer timed out tx={expired[i]}: {timedOut.Order.ItemPrefabName} x{timedOut.Order.Count} ({timedOut.Order.SourceCrateId} -> {timedOut.Order.DestCrateId}), takenCount={timedOut.TakenCount}.");
          if (!string.IsNullOrEmpty(timedOut.TakenItemsBase64))
          {
            RefundToSource(timedOut, timedOut.TakenItemsBase64);
          }
          RefundReservedEitr(timedOut.ReservedPowerDeductions);
        }
        _pendingTransfers.Remove(expired[i]);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO insufficient-power flag writer.")]
  private void SetCrateInsufficientPower(ZDO zdo, bool insufficient)
  {
    if (zdo == null) return;
    if (LogisticsCrateZdoCodec.ReadInsufficientPower(zdo) == insufficient) return;

    LogisticsCrateZdoCodec.WriteInsufficientPower(zdo, insufficient);
    Server_SyncCrateMetadata(zdo);
    if (_loadedCrates.TryGetValue(zdo.m_uid, out var comp) && comp != null)
    {
      comp.RefreshStatusIndicator();
    }
  }

  /// <summary>
  /// Attempts to consume a discrete amount of Eitr energy from the power network connected
  /// to a single logistics crate ZDO (used by Logistics Collector Crate per-stack vacuum pulls).
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Valheim PowerSystemRegistry Eitr drain adapter; drain math is tested in LogisticsPowerCostHelper.")]
  public static bool TryConsumeEitrFromCrateNetwork(ZDO? crateZdo, float requiredCost)
  {
    if (float.IsNaN(requiredCost) || float.IsInfinity(requiredCost) || requiredCost <= 0f)
    {
      return true;
    }

    if (crateZdo == null || !crateZdo.IsValid())
    {
      return false;
    }

    var energies = new List<float>(8);
    var storages = TryGetNetworkStorages(crateZdo, energies, out var isConnected);
    if (!isConnected || storages == null || storages.Count == 0)
    {
      return false;
    }

    var deductions = new List<LogisticsStorageDeduction>(4);
    if (!LogisticsPowerCostHelper.TryPlanNetworkDrain(energies, requiredCost, deductions))
    {
      return false;
    }

    for (var i = 0; i < deductions.Count; i++)
    {
      var deduction = deductions[i];
      if (deduction.StorageIndex < 0 || deduction.StorageIndex >= storages.Count) continue;
      var storage = storages[deduction.StorageIndex];
      if (storage == null) continue;

      var newEnergy = Mathf.Max(0f, storage.Energy - deduction.Amount);
      storage.SetEnergy(newEnergy);
      storage.Save();
    }

    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim PowerSystemRegistry Eitr reservation adapter; drain math is tested in LogisticsPowerCostHelper.")]
  private bool TryReserveEitrForTransfer(
    ZDO srcZdo,
    ZDO dstZdo,
    LogisticsGlobalDefaults defaults,
    out List<(PowerStorageData Storage, float Amount)>? reservedDeductions)
  {
    reservedDeductions = null;
    var requiredCost = LogisticsPowerCostHelper.GetEffectiveTransferCost(defaults);
    if (requiredCost <= 0f)
    {
      return true;
    }

    var srcStorages = TryGetNetworkStorages(srcZdo, _srcEnergyScratch, out var srcConnected);
    var dstStorages = TryGetNetworkStorages(dstZdo, _dstEnergyScratch, out var dstConnected);

    if (!LogisticsPowerCostHelper.TrySelectAndPlanTransferDrain(
          _srcEnergyScratch,
          _dstEnergyScratch,
          srcConnected,
          dstConnected,
          defaults,
          out var paidByDest,
          _deductionScratch))
    {
      return false;
    }

    var chosenStorages = paidByDest ? dstStorages : srcStorages;
    if (chosenStorages == null || _deductionScratch.Count == 0)
    {
      return true;
    }

    reservedDeductions = new List<(PowerStorageData Storage, float Amount)>(_deductionScratch.Count);
    for (var i = 0; i < _deductionScratch.Count; i++)
    {
      var deduction = _deductionScratch[i];
      if (deduction.StorageIndex < 0 || deduction.StorageIndex >= chosenStorages.Count) continue;
      var storage = chosenStorages[deduction.StorageIndex];
      if (storage == null) continue;

      var newEnergy = Mathf.Max(0f, storage.Energy - deduction.Amount);
      storage.SetEnergy(newEnergy);
      storage.Save();
      reservedDeductions.Add((storage, deduction.Amount));
    }

    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim PowerSystemRegistry/PowerSystemClusterManager ZDO lookup adapter.")]
  private static List<PowerStorageData>? TryGetNetworkStorages(ZDO zdo, List<float> energyScratch, out bool isConnected)
  {
    energyScratch.Clear();
    isConnected = false;
    if (zdo == null || !zdo.IsValid()) return null;

    if (!PowerSystemRegistry.TryGetData<PowerSystemComputeData>(zdo, out var powerData) || powerData == null)
    {
      PowerSystemClusterManager.RegisterPowerData(zdo);
      if (!PowerSystemRegistry.TryGetData<PowerSystemComputeData>(zdo, out powerData) || powerData == null)
      {
        return null;
      }
    }

    var networkId = !string.IsNullOrEmpty(powerData.NetworkId)
      ? powerData.NetworkId
      : zdo.GetString(VehicleZdoVars.PowerSystem_NetworkId, string.Empty);
    if (string.IsNullOrEmpty(networkId))
    {
      PowerSystemClusterManager.RebuildClusters();
      networkId = !string.IsNullOrEmpty(powerData.NetworkId)
        ? powerData.NetworkId
        : zdo.GetString(VehicleZdoVars.PowerSystem_NetworkId, string.Empty);
      if (string.IsNullOrEmpty(networkId))
      {
        return null;
      }
    }

    if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData) || simData == null)
    {
      return null;
    }

    isConnected = true;
    var storages = simData.Storages;
    for (var i = 0; i < storages.Count; i++)
    {
      var storage = storages[i];
      if (storage == null)
      {
        energyScratch.Add(0f);
        continue;
      }

      storage.Load();
      energyScratch.Add(storage.Energy);
    }

    return storages;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim PowerStorageData Eitr refund adapter; refund math is tested in LogisticsPowerCostHelper.")]
  private static void RefundReservedEitr(List<(PowerStorageData Storage, float Amount)>? reservedDeductions)
  {
    if (reservedDeductions == null || reservedDeductions.Count == 0) return;
    for (var i = 0; i < reservedDeductions.Count; i++)
    {
      var (storage, amount) = reservedDeductions[i];
      if (storage == null || amount <= 0f) continue;

      storage.Load();
      var refunded = LogisticsPowerCostHelper.ComputeRefundedEnergy(storage.Energy, storage.EnergyCapacity, amount);
      storage.SetEnergy(refunded);
      storage.Save();
    }
    reservedDeductions.Clear();
  }

  // --- Crate Config & Loop Flag Server Handlers ---

  [ExcludeFromCodeCoverage(Justification = "Valheim server ZDO crate-settings writer and sync dispatcher.")]
  public void Server_ApplyCrateSettings(ZDOID zdoId, LogisticsCrateSettings settings)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null) return;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null) return;

    if (TryGetRoleFromHash(zdo.GetPrefab(), out var prefabRole))
    {
      settings.Role = prefabRole;
    }

    LogisticsCrateZdoCodec.WriteSettings(zdo, settings);
    Server_SyncCrateMetadata(zdo);
    if (_loadedCrates.TryGetValue(zdoId, out var loaded) && loaded != null)
    {
      loaded.RefreshStatusIndicator();
    }
    _nextZdoScanTime = 0f; // Ensure newly configured crate is indexed immediately
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server ZDO loop-flag clearer and sync dispatcher.")]
  public void Server_ClearLoopFlag(ZDOID zdoId)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null) return;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null) return;

    var crateId = LogisticsCrateZdoCodec.GetOrCreateCrateId(zdo, writeIfMissing: false);
    if (!string.IsNullOrEmpty(crateId))
    {
      _planner.LoopDetector.ClearFlag(crateId);
    }
    LogisticsCrateZdoCodec.WriteLoopStatus(zdo, default);
    Server_SyncCrateMetadata(zdo);

    if (_loadedCrates.TryGetValue(zdoId, out var loaded) && loaded != null)
    {
      loaded.RefreshStatusIndicator();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNet peer connectivity lookup.")]
  private static bool IsPeerConnected(long peerId)
  {
    return peerId != 0L && ZNet.instance != null && ZNet.instance.GetPeer(peerId) != null;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO/LogisticsRPC crate metadata sync dispatcher; routing is tested in LogisticsMultiplayerSyncHelper.")]
  private void Server_SyncCrateMetadata(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid() || ZNet.instance == null || !ZNet.instance.IsServer()) return;

    var owner = zdo.GetOwner();
    var mySessionId = ZDOMan.GetSessionID();
    var action = LogisticsMultiplayerSyncHelper.ResolveCrateMetadataSyncAction(
      owner,
      IsPeerConnected(owner),
      mySessionId);

    if (action == LogisticsCrateMetadataSyncAction.SendToOwnerPeer)
    {
      var role = TryGetRoleFromHash(zdo.GetPrefab(), out var prefabRole)
        ? prefabRole
        : (LogisticsCrateRole)zdo.GetInt(LogisticsCrateZdoCodec.ZdoKeyRole, (int)LogisticsCrateRole.Supply);
      var settingsJson = zdo.GetString(LogisticsCrateZdoCodec.ZdoKeySettingsJson, string.Empty);
      var loopFlagged = zdo.GetBool(LogisticsCrateZdoCodec.ZdoKeyLoopFlagged, false);
      var loopReason = zdo.GetString(LogisticsCrateZdoCodec.ZdoKeyLoopReason, string.Empty);
      var loopItem = zdo.GetString(LogisticsCrateZdoCodec.ZdoKeyLoopItem, string.Empty);
      var insufficientPower = zdo.GetBool(LogisticsCrateZdoCodec.ZdoKeyInsufficientPower, false);

      LogisticsRPC.SendSyncCrateState(
        owner,
        zdo.m_uid,
        role,
        settingsJson,
        loopFlagged,
        loopReason,
        loopItem,
        insufficientPower);
    }
    else
    {
      ZDOMan.instance?.ForceSendZDO(zdo.m_uid);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim owner-peer ZDO metadata apply handler.")]
  public void Peer_HandleSyncCrateState(
    ZDOID zdoId,
    LogisticsCrateRole role,
    string settingsJson,
    bool loopFlagged,
    string loopReason,
    string loopItem,
    bool insufficientPower)
  {
    if (zdoId.IsNone() || ZDOMan.instance == null) return;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo != null && zdo.IsValid() && zdo.IsOwner())
    {
      LogisticsCrateZdoCodec.GetOrCreateCrateId(zdo, writeIfMissing: true);
      zdo.Set(LogisticsCrateZdoCodec.ZdoKeyRole, (int)role);
      zdo.Set(LogisticsCrateZdoCodec.ZdoKeySettingsJson, settingsJson ?? string.Empty);
      zdo.Set(LogisticsCrateZdoCodec.ZdoKeyLoopFlagged, loopFlagged);
      zdo.Set(LogisticsCrateZdoCodec.ZdoKeyLoopReason, loopReason ?? string.Empty);
      zdo.Set(LogisticsCrateZdoCodec.ZdoKeyLoopItem, loopItem ?? string.Empty);
      zdo.Set(LogisticsCrateZdoCodec.ZdoKeyInsufficientPower, insufficientPower);
    }

    if (_loadedCrates.TryGetValue(zdoId, out var loaded) && loaded != null)
    {
      loaded.RefreshStatusIndicator();
    }
  }

  // --- Preset Persistence (Local JSON + Server-Synced World JSON) ---

  [ExcludeFromCodeCoverage(Justification = "BepInEx Paths.ConfigPath local preset path helper.")]
  private static string GetLocalPresetsDirectory()
  {
    return Path.Combine(Paths.ConfigPath, "ValheimVehicles", "LogisticsPresets");
  }

  [ExcludeFromCodeCoverage(Justification = "BepInEx Paths.ConfigPath and ZNet world-name preset path helper.")]
  private static string GetWorldPresetsFilePath()
  {
    var worldName = ZNet.instance != null ? ZNet.instance.GetWorldName() : "default";
    if (string.IsNullOrWhiteSpace(worldName)) worldName = "default";
    foreach (var c in Path.GetInvalidFileNameChars())
    {
      worldName = worldName.Replace(c, '_');
    }
    return Path.Combine(Paths.ConfigPath, "ValheimVehicles", "WorldLogisticsPresets", $"{worldName}_presets.json");
  }

  [ExcludeFromCodeCoverage(Justification = "Local filesystem JSON preset loader.")]
  public void LoadLocalPresetsFromDisk()
  {
    try
    {
      var dir = GetLocalPresetsDirectory();
      if (!Directory.Exists(dir)) return;

      var loaded = new List<LogisticsPreset>();
      foreach (var file in Directory.GetFiles(dir, "*.json"))
      {
        var json = File.ReadAllText(file);
        var preset = LogisticsJsonSerializer.Deserialize<LogisticsPreset>(json);
        if (preset != null)
        {
          preset.Scope = LogisticsPresetScope.Local;
          loaded.Add(preset);
        }
      }

      Presets.ReplaceScope(LogisticsPresetScope.Local, loaded);
      OnPresetsChanged?.Invoke();
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Failed to load local logistics presets: {e.Message}");
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Local filesystem JSON preset writer.")]
  public void SaveLocalPresetToDisk(LogisticsPreset preset)
  {
    if (preset == null) return;
    try
    {
      var saved = Presets.CreateOrUpdate(preset);
      saved.Scope = LogisticsPresetScope.Local;
      var dir = GetLocalPresetsDirectory();
      Directory.CreateDirectory(dir);
      var path = Path.Combine(dir, $"{saved.Id}.json");
      File.WriteAllText(path, LogisticsJsonSerializer.Serialize(saved, pretty: true));
      OnPresetsChanged?.Invoke();
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Failed to save local logistics preset '{preset.Name}': {e.Message}");
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Local filesystem JSON preset deleter.")]
  public void DeleteLocalPreset(string presetId)
  {
    if (string.IsNullOrWhiteSpace(presetId)) return;
    Presets.Delete(presetId);
    try
    {
      var path = Path.Combine(GetLocalPresetsDirectory(), $"{presetId.Trim()}.json");
      if (File.Exists(path)) File.Delete(path);
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Failed to delete local preset file '{presetId}': {e.Message}");
    }
    OnPresetsChanged?.Invoke();
  }

  [ExcludeFromCodeCoverage(Justification = "Server filesystem world-preset loader.")]
  public void Server_LoadPresetsFromDisk()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var worldName = ZNet.instance.GetWorldName();
    if (string.IsNullOrWhiteSpace(worldName)) return;
    _loadedWorldKey = worldName;

    try
    {
      var path = GetWorldPresetsFilePath();
      if (!File.Exists(path)) return;
      var json = File.ReadAllText(path);
      var list = LogisticsJsonSerializer.Deserialize<List<LogisticsPreset>>(json) ?? new List<LogisticsPreset>();
      Presets.ReplaceScope(LogisticsPresetScope.ServerSynced, list);
      OnPresetsChanged?.Invoke();
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Failed to load world logistics presets: {e.Message}");
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Server filesystem world-preset writer.")]
  public void Server_SavePresetsToDisk()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    try
    {
      var path = GetWorldPresetsFilePath();
      var dir = Path.GetDirectoryName(path);
      if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
      var serverPresets = Presets.GetAll(LogisticsPresetScope.ServerSynced);
      File.WriteAllText(path, LogisticsJsonSerializer.Serialize(serverPresets, pretty: true));
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Failed to save world logistics presets: {e.Message}");
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Server preset upsert and LogisticsRPC broadcast wrapper.")]
  public void Server_UpsertPreset(LogisticsPreset preset)
  {
    if (preset == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;
    preset.Scope = LogisticsPresetScope.ServerSynced;
    Presets.CreateOrUpdate(preset);
    Server_SavePresetsToDisk();
    LogisticsRPC.BroadcastServerPresets(Presets.GetAll(LogisticsPresetScope.ServerSynced));
    OnPresetsChanged?.Invoke();
  }

  [ExcludeFromCodeCoverage(Justification = "Server preset delete and LogisticsRPC broadcast wrapper.")]
  public void Server_DeletePreset(string presetId)
  {
    if (string.IsNullOrWhiteSpace(presetId) || ZNet.instance == null || !ZNet.instance.IsServer()) return;
    if (Presets.Delete(presetId))
    {
      Server_SavePresetsToDisk();
      LogisticsRPC.BroadcastServerPresets(Presets.GetAll(LogisticsPresetScope.ServerSynced));
      OnPresetsChanged?.Invoke();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Server preset sync LogisticsRPC wrapper.")]
  public void Server_SyncPresetsToPeer(long peerId)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    LogisticsRPC.BroadcastServerPresets(Presets.GetAll(LogisticsPresetScope.ServerSynced), peerId);
  }

  [ExcludeFromCodeCoverage(Justification = "Client preset repository replacement callback.")]
  public void Client_ApplyServerPresets(List<LogisticsPreset> presets)
  {
    Presets.ReplaceScope(LogisticsPresetScope.ServerSynced, presets);
    OnPresetsChanged?.Invoke();
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNet connected-peers preset sync scanner.")]
  private void Server_SyncPresetsToNewPeers()
  {
    if (ZNet.instance == null) return;
    var peers = ZNet.instance.GetPeers();
    if (peers == null) return;
    for (var i = 0; i < peers.Count; i++)
    {
      var peer = peers[i];
      if (peer == null || !peer.IsReady()) continue;
      if (_syncedPresetPeers.Add(peer.m_uid))
      {
        Server_SyncPresetsToPeer(peer.m_uid);
      }
    }
  }

  // --- Helpers ---

  [ExcludeFromCodeCoverage(Justification = "Valheim ZdoWatchController parent-vehicle ZDO pose resolver.")]
  private Vector3 ResolveCrateWorldPosition(ZDO crateZdo, int parentVehicleId)
  {
    if (parentVehicleId != 0 && ZdoWatchController.Instance != null)
    {
      var parentZdo = ZdoWatchController.Instance.GetZdo(parentVehicleId);
      if (parentZdo != null && parentZdo.IsValid())
      {
        var localOffset = crateZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero);
        return parentZdo.GetPosition() + parentZdo.GetRotation() * localOffset;
      }
    }
    return crateZdo.GetPosition();
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim RailNetworkController/ZdoWatchController docked-state resolver.")]
  private bool IsVehicleDocked(int persistentVehicleId)
  {
    if (_vehicleDockedStates.TryGetValue(persistentVehicleId, out var manualDocked) && manualDocked)
    {
      return true;
    }

    var rail = RailNetworkController.Instance;
    if (rail != null)
    {
      foreach (var car in rail.Simulation.Cars.Values)
      {
        if (car == null || car.Status != RailCarStatus.Docked) continue;
        if (ZdoWatchController.Instance != null)
        {
          var zdo = ZdoWatchController.Instance.GetZdo(persistentVehicleId);
          if (zdo != null && zdo.IsValid() &&
              string.Equals(zdo.GetString(RailZdoVars.RailCarId, string.Empty), car.CarId, StringComparison.Ordinal))
          {
            return true;
          }
        }
      }
    }

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Throttled server-side diagnostic logger for inspecting ZDO crate snapshots and planner output.")]
  private void LogServerTickDiagnostics()
  {
    var mySessionId = ZDOMan.GetSessionID();
    LoggerProvider.LogDebug(
      $"[LogisticsManager] ServerTick: cachedCrates={_crateZdoCache.Count}, snapshots={_snapshotScratch.Count}, plannedOrders={_orderScratch.Count}, pendingTx={_pendingTransfers.Count}, sessionId={mySessionId}");

    var logged = 0;
    foreach (var kvp in _snapshotScratch)
    {
      if (logged >= 12) break;
      var s = kvp.Value;
      var zdoId = _crateIdToZdoId.TryGetValue(s.CrateId, out var id) ? id : ZDOID.None;
      var zdo = !zdoId.IsNone() ? ZDOMan.instance?.GetZDO(zdoId) : null;
      var owner = zdo != null ? zdo.GetOwner() : 0L;
      var rulesSummary = s.Settings.ItemRules.Count == 0
        ? "none"
        : string.Join(",", s.Settings.ItemRules.ConvertAll(r => $"{r.ItemPrefabName}:{r.TargetQuantity}(res={r.MinReserve})"));
      var slotsSummary = s.Slots.Count == 0
        ? "empty"
        : string.Join(",", s.Slots.ConvertAll(sl => $"{sl.ItemPrefabName}x{sl.Stack}"));

      LoggerProvider.LogDebug(
        $"[LogisticsManager]   Crate {s.CrateId} role={s.Settings.Role} enabled={s.Settings.Enabled} ch={s.Settings.NormalizedChannelId} inUse={s.IsInUse} pos={s.Position} parentVeh={s.ParentVehicleId} docked={s.IsVehicleDocked} owner={owner}(conn={IsPeerConnected(owner)}) rules=[{rulesSummary}] slots=[{slotsSummary}]");
      logged++;
    }
  }

  public static bool TryGetRoleFromHash(int prefabHash, out LogisticsCrateRole role)
  {
    if (prefabHash == SupplyHash)
    {
      role = LogisticsCrateRole.Supply;
      return true;
    }
    if (prefabHash == DemandHash)
    {
      role = LogisticsCrateRole.Demand;
      return true;
    }
    if (prefabHash == BufferHash)
    {
      role = LogisticsCrateRole.Buffer;
      return true;
    }
    if (prefabHash == CollectorHash)
    {
      role = LogisticsCrateRole.Collector;
      return true;
    }
    role = LogisticsCrateRole.Supply;
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ItemDrop.ItemData stack accumulator.")]
  private static int CountTotalStack(List<ItemDrop.ItemData> items)
  {
    var sum = 0;
    for (var i = 0; i < items.Count; i++)
    {
      if (items[i] != null) sum += items[i].m_stack;
    }
    return sum;
  }
}
