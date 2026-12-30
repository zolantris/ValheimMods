using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.ModUtils;

namespace ValheimVehicles.RPC;

public readonly struct LogisticsTransferVisualEvent
{
  public readonly Vector3 FromPos;
  public readonly Vector3 ToPos;
  public readonly string ItemPrefabName;
  public readonly int Count;
  public readonly LogisticsCrateRole SourceRole;
  public readonly LogisticsCrateRole DestRole;

  public LogisticsTransferVisualEvent(
    Vector3 fromPos,
    Vector3 toPos,
    string itemPrefabName,
    int count,
    LogisticsCrateRole sourceRole,
    LogisticsCrateRole destRole)
  {
    FromPos = fromPos;
    ToPos = toPos;
    ItemPrefabName = itemPrefabName ?? string.Empty;
    Count = count;
    SourceRole = sourceRole;
    DestRole = destRole;
  }
}

public readonly struct LogisticsCollectorPullVisualEvent
{
  public readonly Vector3 CrateConnectionPos;
  public readonly Vector3 ItemStartPos;
  public readonly string ItemPrefabName;
  public readonly int PullCount;
  public readonly float Duration;

  public LogisticsCollectorPullVisualEvent(
    Vector3 crateConnectionPos,
    Vector3 itemStartPos,
    string itemPrefabName,
    int pullCount,
    float duration)
  {
    CrateConnectionPos = crateConnectionPos;
    ItemStartPos = itemStartPos;
    ItemPrefabName = itemPrefabName ?? string.Empty;
    PullCount = pullCount;
    Duration = duration;
  }
}

public static class LogisticsRPC
{
  private const int MaxVisualEventsPerPacket = 64;

  private static RPCEntity _requestUpdateCrateConfigRpc = null!;
  private static RPCEntity _requestClearLoopFlagRpc = null!;
  private static RPCEntity _syncServerPresetsRpc = null!;
  private static RPCEntity _requestFullPresetSyncRpc = null!;
  private static RPCEntity _requestUpsertPresetRpc = null!;
  private static RPCEntity _requestDeletePresetRpc = null!;
  private static RPCEntity _tryTakeItemsRpc = null!;
  private static RPCEntity _takeItemsAckRpc = null!;
  private static RPCEntity _tryAddItemsRpc = null!;
  private static RPCEntity _addItemsAckRpc = null!;
  private static RPCEntity? _broadcastTransferVisualsRpc;
  private static RPCEntity? _broadcastCollectorPullVisualsRpc;
  private static RPCEntity _syncCrateStateRpc = null!;

  public static void RegisterAll()
  {
    _requestUpdateCrateConfigRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_RequestUpdateCrateConfig), RPC_Logistics_RequestUpdateCrateConfig);
    _requestClearLoopFlagRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_RequestClearLoopFlag), RPC_Logistics_RequestClearLoopFlag);
    _syncServerPresetsRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_SyncServerPresets), RPC_Logistics_SyncServerPresets);
    _requestFullPresetSyncRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_RequestFullPresetSync), RPC_Logistics_RequestFullPresetSync);
    _requestUpsertPresetRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_RequestUpsertPreset), RPC_Logistics_RequestUpsertPreset);
    _requestDeletePresetRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_RequestDeletePreset), RPC_Logistics_RequestDeletePreset);
    _tryTakeItemsRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_TryTakeItems), RPC_Logistics_TryTakeItems);
    _takeItemsAckRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_TakeItemsAck), RPC_Logistics_TakeItemsAck);
    _tryAddItemsRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_TryAddItems), RPC_Logistics_TryAddItems);
    _addItemsAckRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_AddItemsAck), RPC_Logistics_AddItemsAck);
    _broadcastTransferVisualsRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_BroadcastTransferVisuals), RPC_Logistics_BroadcastTransferVisuals);
    _broadcastCollectorPullVisualsRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_BroadcastCollectorPullVisuals), RPC_Logistics_BroadcastCollectorPullVisuals);
    _syncCrateStateRpc = RPCManager.RegisterRPC(nameof(RPC_Logistics_SyncCrateState), RPC_Logistics_SyncCrateState);
  }

  private static void EnsureRegistered()
  {
    if (_broadcastCollectorPullVisualsRpc == null || _broadcastTransferVisualsRpc == null)
    {
      RegisterAll();
    }

    if (ZRoutedRpc.instance != null && !RPCManager.HasRegistered)
    {
      RPCManager.RegisterAllRPCs();
    }
  }

  private static LogisticsTransferVisualPool? ResolveVisualPoolForClient()
  {
    if (LogisticsTransferVisualPool.Instance != null)
    {
      return LogisticsTransferVisualPool.Instance;
    }

    LogisticsManager.EnsureInstance();
    return LogisticsTransferVisualPool.Instance;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void RequestUpdateCrateConfig(ZDOID zdoId, LogisticsCrateSettings settings)
  {
    if (zdoId.IsNone() || settings == null || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(zdoId);
    pkg.Write(LogisticsJsonSerializer.Serialize(settings));
    _requestUpdateCrateConfigRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void RequestClearLoopFlag(ZDOID zdoId)
  {
    if (zdoId.IsNone() || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(zdoId);
    _requestClearLoopFlagRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void BroadcastServerPresets(List<LogisticsPreset> presets, long targetPeer = ZRoutedRpc.Everybody)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var pkg = new ZPackage();
    pkg.Write(LogisticsJsonSerializer.Serialize(presets ?? new List<LogisticsPreset>()));
    _syncServerPresetsRpc.Send(targetPeer, pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void RequestFullPresetSync()
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    _requestFullPresetSyncRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), new ZPackage());
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void RequestUpsertPreset(LogisticsPreset preset)
  {
    if (preset == null || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(LogisticsJsonSerializer.Serialize(preset));
    _requestUpsertPresetRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void RequestDeletePreset(string presetId)
  {
    if (string.IsNullOrWhiteSpace(presetId) || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(presetId.Trim());
    _requestDeletePresetRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void SendTryTakeItems(
    long ownerPeerId,
    string transferId,
    ZDOID sourceZdoId,
    string itemPrefabName,
    int count,
    bool matchExactQuality,
    int quality)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var pkg = new ZPackage();
    pkg.Write(transferId);
    pkg.Write(sourceZdoId);
    pkg.Write(itemPrefabName);
    pkg.Write(count);
    pkg.Write(matchExactQuality);
    pkg.Write(quality);
    _tryTakeItemsRpc.Send(ownerPeerId, pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void SendTakeItemsAck(string transferId, bool success, int takenCount, string serializedItemsBase64)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(transferId);
    pkg.Write(success);
    pkg.Write(takenCount);
    pkg.Write(serializedItemsBase64 ?? string.Empty);
    _takeItemsAckRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void SendTryAddItems(long ownerPeerId, string transferId, ZDOID destZdoId, string serializedItemsBase64)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var pkg = new ZPackage();
    pkg.Write(transferId);
    pkg.Write(destZdoId);
    pkg.Write(serializedItemsBase64 ?? string.Empty);
    _tryAddItemsRpc.Send(ownerPeerId, pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
  public static void SendAddItemsAck(string transferId, int addedCount, string remainderItemsBase64)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(transferId);
    pkg.Write(addedCount);
    pkg.Write(remainderItemsBase64 ?? string.Empty);
    _addItemsAckRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void BroadcastTransferVisuals(IReadOnlyList<LogisticsTransferVisualEvent> events)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || ZRoutedRpc.instance == null || events == null || events.Count == 0) return;
    EnsureRegistered();

    var count = Mathf.Min(events.Count, MaxVisualEventsPerPacket);
    var pkg = new ZPackage();
    pkg.Write(count);
    for (var i = 0; i < count; i++)
    {
      var e = events[i];
      pkg.Write(e.FromPos);
      pkg.Write(e.ToPos);
      pkg.Write(e.ItemPrefabName);
      pkg.Write(e.Count);
      pkg.Write((int)e.SourceRole);
      pkg.Write((int)e.DestRole);
    }
    _broadcastTransferVisualsRpc!.Send(ZRoutedRpc.Everybody, pkg);
  }

  public static void BroadcastCollectorPullVisuals(IReadOnlyList<LogisticsCollectorPullVisualEvent> events)
  {
    if (events == null || events.Count == 0 || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    EnsureRegistered();

    var count = Mathf.Min(events.Count, MaxVisualEventsPerPacket);
    var pkg = new ZPackage();
    pkg.Write(count);
    for (var i = 0; i < count; i++)
    {
      var e = events[i];
      pkg.Write(e.CrateConnectionPos);
      pkg.Write(e.ItemStartPos);
      pkg.Write(e.ItemPrefabName);
      pkg.Write(e.PullCount);
      pkg.Write(e.Duration);
    }

    // Do not echo locally: the owning peer already spawned its beam directly in LogisticsItemVacuumController.
    _broadcastCollectorPullVisualsRpc!.Send(ZRoutedRpc.Everybody, pkg, canRunOnClient: false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper; routing rules are tested in LogisticsMultiplayerSyncHelper.")]
  public static void SendSyncCrateState(
    long targetPeerId,
    ZDOID zdoId,
    LogisticsCrateRole role,
    string settingsJson,
    bool loopFlagged,
    string loopReason,
    string loopItem,
    bool insufficientPower)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || zdoId.IsNone() || _syncCrateStateRpc == null) return;
    var pkg = new ZPackage();
    pkg.Write(zdoId);
    pkg.Write((int)role);
    pkg.Write(settingsJson ?? string.Empty);
    pkg.Write(loopFlagged);
    pkg.Write(loopReason ?? string.Empty);
    pkg.Write(loopItem ?? string.Empty);
    pkg.Write(insufficientPower);
    _syncCrateStateRpc.Send(targetPeerId, pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_RequestUpdateCrateConfig(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    var zdoId = pkg.ReadZDOID();
    var json = pkg.ReadString();
    var settings = LogisticsJsonSerializer.Deserialize<LogisticsCrateSettings>(json);
    if (settings != null)
    {
      LogisticsManager.EnsureInstance()?.Server_ApplyCrateSettings(zdoId, settings);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_RequestClearLoopFlag(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    var zdoId = pkg.ReadZDOID();
    LogisticsManager.EnsureInstance()?.Server_ClearLoopFlag(zdoId);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_SyncServerPresets(long sender, ZPackage pkg)
  {
    var json = pkg.ReadString();
    var list = LogisticsJsonSerializer.Deserialize<List<LogisticsPreset>>(json) ?? new List<LogisticsPreset>();
    LogisticsManager.EnsureInstance()?.Client_ApplyServerPresets(list);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_RequestFullPresetSync(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    LogisticsManager.EnsureInstance()?.Server_SyncPresetsToPeer(sender);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_RequestUpsertPreset(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    if (!CanPeerEditServerPresets(sender)) yield break;
    var json = pkg.ReadString();
    var preset = LogisticsJsonSerializer.Deserialize<LogisticsPreset>(json);
    if (preset != null)
    {
      LogisticsManager.EnsureInstance()?.Server_UpsertPreset(preset);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_RequestDeletePreset(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    if (!CanPeerEditServerPresets(sender)) yield break;
    var presetId = pkg.ReadString();
    LogisticsManager.EnsureInstance()?.Server_DeletePreset(presetId);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_TryTakeItems(long sender, ZPackage pkg)
  {
    var transferId = pkg.ReadString();
    var sourceZdoId = pkg.ReadZDOID();
    var itemPrefabName = pkg.ReadString();
    var count = pkg.ReadInt();
    var matchExactQuality = pkg.ReadBool();
    var quality = pkg.ReadInt();
    LogisticsManager.EnsureInstance()?.Peer_HandleTryTakeItems(transferId, sourceZdoId, itemPrefabName, count, matchExactQuality, quality);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_TakeItemsAck(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    var transferId = pkg.ReadString();
    var success = pkg.ReadBool();
    var takenCount = pkg.ReadInt();
    var serializedBase64 = pkg.ReadString();
    LogisticsManager.EnsureInstance()?.Server_HandleTakeItemsAck(transferId, success, takenCount, serializedBase64);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_TryAddItems(long sender, ZPackage pkg)
  {
    var transferId = pkg.ReadString();
    var destZdoId = pkg.ReadZDOID();
    var serializedBase64 = pkg.ReadString();
    LogisticsManager.EnsureInstance()?.Peer_HandleTryAddItems(transferId, destZdoId, serializedBase64);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
  private static IEnumerator RPC_Logistics_AddItemsAck(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    var transferId = pkg.ReadString();
    var addedCount = pkg.ReadInt();
    var remainderBase64 = pkg.ReadString();
    LogisticsManager.EnsureInstance()?.Server_HandleAddItemsAck(transferId, addedCount, remainderBase64);
    yield break;
  }

  private static IEnumerator RPC_Logistics_BroadcastTransferVisuals(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    if (ZNet.instance != null && ZNet.instance.IsDedicated()) yield break;

    var count = pkg.ReadInt();
    if (count <= 0) yield break;

    var safeCount = Mathf.Min(count, MaxVisualEventsPerPacket);
    var events = new List<LogisticsTransferVisualEvent>(safeCount);
    for (var i = 0; i < safeCount; i++)
    {
      var from = pkg.ReadVector3();
      var to = pkg.ReadVector3();
      var item = pkg.ReadString();
      var qty = pkg.ReadInt();
      var srcRole = (LogisticsCrateRole)pkg.ReadInt();
      var dstRole = (LogisticsCrateRole)pkg.ReadInt();
      events.Add(new LogisticsTransferVisualEvent(from, to, item, qty, srcRole, dstRole));
    }

    ResolveVisualPoolForClient()?.EnqueueVisualEvents(events);
  }

  private static IEnumerator RPC_Logistics_BroadcastCollectorPullVisuals(long sender, ZPackage pkg)
  {
    if (pkg == null) yield break;
    if (ZNet.instance != null && ZNet.instance.IsDedicated()) yield break;
    if (sender == 0L || (ZNet.instance != null && sender == ZNet.GetUID())) yield break;

    var count = pkg.ReadInt();
    if (count <= 0) yield break;

    var pool = ResolveVisualPoolForClient();
    if (pool == null) yield break;

    var safeCount = Mathf.Min(count, MaxVisualEventsPerPacket);
    for (var i = 0; i < safeCount; i++)
    {
      var crateConnPos = pkg.ReadVector3();
      var itemStartPos = pkg.ReadVector3();
      var itemPrefabName = pkg.ReadString();
      var pullCount = pkg.ReadInt();
      var duration = pkg.ReadSingle();
      var label = pullCount > 0 && !string.IsNullOrEmpty(itemPrefabName)
        ? $"+{pullCount} {itemPrefabName}"
        : itemPrefabName;
      pool.SpawnCollectorPullBeam(crateConnPos, itemStartPos, label, duration);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper; routing rules are tested in LogisticsMultiplayerSyncHelper.")]
  private static IEnumerator RPC_Logistics_SyncCrateState(long sender, ZPackage pkg)
  {
    var zdoId = pkg.ReadZDOID();
    var role = (LogisticsCrateRole)pkg.ReadInt();
    var settingsJson = pkg.ReadString();
    var loopFlagged = pkg.ReadBool();
    var loopReason = pkg.ReadString();
    var loopItem = pkg.ReadString();
    var insufficientPower = pkg.ReadBool();
    LogisticsManager.EnsureInstance()?.Peer_HandleSyncCrateState(
      zdoId,
      role,
      settingsJson,
      loopFlagged,
      loopReason,
      loopItem,
      insufficientPower);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNet peer/admin-list lookup wrapper.")]
  private static bool CanPeerEditServerPresets(long senderPeerId)
  {
    if (LogisticsConfig.AllowNonAdminServerPresetEdits?.Value ?? true) return true;
    if (ZNet.instance == null) return false;
    if (ZRoutedRpc.instance != null && senderPeerId == ZRoutedRpc.instance.GetServerPeerID()) return true;
    var peer = ZNet.instance.GetPeer(senderPeerId);
    if (peer == null) return false;
    return ZNet.instance.ListContainsId(ZNet.instance.m_adminList, peer.m_socket.GetHostName());
  }
}
