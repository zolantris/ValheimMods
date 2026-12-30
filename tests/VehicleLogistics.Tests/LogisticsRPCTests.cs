using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
[NonParallelizable]
public class LogisticsRPCTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private readonly struct SpawnPullBeamCall
  {
    public readonly Vector3 CrateConnectionPos;
    public readonly Vector3 ItemStartPos;
    public readonly string ItemLabel;
    public readonly float Duration;

    public SpawnPullBeamCall(Vector3 crateConnectionPos, Vector3 itemStartPos, string itemLabel, float duration)
    {
      CrateConnectionPos = crateConnectionPos;
      ItemStartPos = itemStartPos;
      ItemLabel = itemLabel;
      Duration = duration;
    }
  }

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", AnyMember) ?? typeof(ZRoutedRpc).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcServerField =
    typeof(ZRoutedRpc).GetField("m_server", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcIdField =
    typeof(ZRoutedRpc).GetField("m_id", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcPeersField =
    typeof(ZRoutedRpc).GetField("m_peers", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcFunctionsField =
    typeof(ZRoutedRpc).GetField("m_functions", AnyMember)!;
  private static readonly FieldInfo RpcLastInstanceField =
    typeof(RPCManager).GetField("_lastRoutedRpcInstance", AnyMember)!;
  private static readonly FieldInfo PoolInstanceField =
    typeof(LogisticsTransferVisualPool).GetField("<Instance>k__BackingField", AnyMember)!;
  private static readonly FieldInfo ManagerInstanceField =
    typeof(LogisticsManager).GetField("<Instance>k__BackingField", AnyMember)!;
  private static readonly FieldInfo BroadcastTransferRpcField =
    typeof(LogisticsRPC).GetField("_broadcastTransferVisualsRpc", AnyMember)!;
  private static readonly FieldInfo BroadcastCollectorPullRpcField =
    typeof(LogisticsRPC).GetField("_broadcastCollectorPullVisualsRpc", AnyMember)!;

  private static readonly List<(long Target, string Method, object[] Args)> RpcCalls = new();
  private static readonly List<SpawnPullBeamCall> SpawnPullCalls = new();
  private static readonly List<List<LogisticsTransferVisualEvent>> EnqueueVisualCalls = new();
  private static readonly List<string> ManagerCalls = new();

  private static bool _isServer;
  private static bool _isDedicated;
  private static long _localUid = 10L;
  private static long _serverPeerId = 1L;
  private static int _startCoroutineCalls;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private object? _prevZNet;
  private object? _prevRoutedRpc;
  private object? _prevPool;
  private object? _prevManager;
  private object? _prevBroadcastTransferRpc;
  private object? _prevBroadcastCollectorPullRpc;
  private Dictionary<string, RPCEntity>? _origRpcEntities;
  private Dictionary<int, string>? _origRpcHashMap;
  private HashSet<string>? _origRpcNames;
  private bool _origHasRegistered;
  private object? _origLastRoutedRpc;

  private ZNet _znet = null!;
  private ZRoutedRpc _routedRpc = null!;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.logisticsrpc.{Guid.NewGuid():N}");

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevRoutedRpc = ZRoutedRpcInstanceField.GetValue(null);
    _prevPool = PoolInstanceField.GetValue(null);
    _prevManager = ManagerInstanceField.GetValue(null);
    _prevBroadcastTransferRpc = BroadcastTransferRpcField.GetValue(null);
    _prevBroadcastCollectorPullRpc = BroadcastCollectorPullRpcField.GetValue(null);

    _origRpcEntities = new Dictionary<string, RPCEntity>(RPCManager.rpcEntities);
    _origRpcHashMap = new Dictionary<int, string>(RPCManager.RPCHashIdsToHashNames);
    _origRpcNames = new HashSet<string>(RPCManager.registeredRpcNames);
    _origHasRegistered = RPCManager.HasRegistered;
    _origLastRoutedRpc = RpcLastInstanceField.GetValue(null);

    RpcCalls.Clear();
    SpawnPullCalls.Clear();
    EnqueueVisualCalls.Clear();
    ManagerCalls.Clear();
    _isServer = true;
    _isDedicated = false;
    _localUid = 10L;
    _serverPeerId = 1L;
    _startCoroutineCalls = 0;

    _znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    _routedRpc = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedRpcServerField.SetValue(_routedRpc, false);
    ZRoutedRpcIdField.SetValue(_routedRpc, _localUid);
    ZRoutedRpcPeersField?.SetValue(_routedRpc, new List<ZNetPeer>());
    if (ZRoutedRpcFunctionsField != null)
    {
      ZRoutedRpcFunctionsField.SetValue(_routedRpc, Activator.CreateInstance(ZRoutedRpcFunctionsField.FieldType));
    }

    ZNetInstanceField.SetValue(null, _znet);
    ZRoutedRpcInstanceField.SetValue(null, _routedRpc);
    PoolInstanceField.SetValue(null, null);
    ManagerInstanceField.SetValue(null, null);
    RPCManager.HasRegistered = true;

    PatchBoundaries();
  }

  [TearDown]
  public void TearDown()
  {
    var createdManager = ManagerInstanceField.GetValue(null) as LogisticsManager;
    if (createdManager != null && createdManager != _prevManager && createdManager.gameObject != null)
    {
      UnityEngine.Object.Destroy(createdManager.gameObject);
    }
    var createdPool = PoolInstanceField.GetValue(null) as LogisticsTransferVisualPool;
    if (createdPool != null && createdPool != _prevPool && createdPool.gameObject != null)
    {
      UnityEngine.Object.Destroy(createdPool.gameObject);
    }

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZRoutedRpcInstanceField.SetValue(null, _prevRoutedRpc);
    PoolInstanceField.SetValue(null, _prevPool);
    ManagerInstanceField.SetValue(null, _prevManager);
    BroadcastTransferRpcField.SetValue(null, _prevBroadcastTransferRpc);
    BroadcastCollectorPullRpcField.SetValue(null, _prevBroadcastCollectorPullRpc);

    RPCManager.rpcEntities.Clear();
    foreach (var kvp in _origRpcEntities!) RPCManager.rpcEntities[kvp.Key] = kvp.Value;
    RPCManager.RPCHashIdsToHashNames.Clear();
    foreach (var kvp in _origRpcHashMap!) RPCManager.RPCHashIdsToHashNames[kvp.Key] = kvp.Value;
    RPCManager.registeredRpcNames.Clear();
    foreach (var name in _origRpcNames!) RPCManager.registeredRpcNames.Add(name);
    RPCManager.HasRegistered = _origHasRegistered;
    RpcLastInstanceField.SetValue(null, _origLastRoutedRpc);

    RpcCalls.Clear();
    SpawnPullCalls.Clear();
    EnqueueVisualCalls.Clear();
    ManagerCalls.Clear();

    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  private void PatchBoundaries()
  {
    TryPatch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(ZNet_IsServer)));
    TryPatch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(ZNet_IsDedicated)));
    TryPatch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.GetUID)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(ZNet_GetUID)));
    TryPatch(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) }),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(MonoBehaviour_StartCoroutine)));
    TryPatch(
      AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(ZRoutedRpc_GetServerPeerID)));
    TryPatch(
      AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.InvokeRoutedRPC),
        new[] { typeof(long), typeof(string), typeof(object[]) }),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(ZRoutedRpc_InvokeRoutedRPC)));
    TryPatch(
      AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.Register),
        new[] { typeof(string), typeof(Action<long, ZPackage>) }),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(SkipPrefix)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsTransferVisualPool), nameof(LogisticsTransferVisualPool.SpawnCollectorPullBeam)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(VisualPool_SpawnCollectorPullBeam)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsTransferVisualPool), nameof(LogisticsTransferVisualPool.EnqueueVisualEvents)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(VisualPool_EnqueueVisualEvents)));

    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Server_ApplyCrateSettings)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Server_ApplyCrateSettings)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Server_ClearLoopFlag)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Server_ClearLoopFlag)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Client_ApplyServerPresets)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Client_ApplyServerPresets)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Server_SyncPresetsToPeer)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Server_SyncPresetsToPeer)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Server_UpsertPreset)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Server_UpsertPreset)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Server_DeletePreset)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Server_DeletePreset)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Peer_HandleTryTakeItems)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Peer_HandleTryTakeItems)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Server_HandleTakeItemsAck)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Server_HandleTakeItemsAck)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Peer_HandleTryAddItems)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Peer_HandleTryAddItems)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Server_HandleAddItemsAck)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Server_HandleAddItemsAck)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.Peer_HandleSyncCrateState)),
      new HarmonyMethod(typeof(LogisticsRPCTests), nameof(Manager_Peer_HandleSyncCrateState)));
  }

  private static bool Manager_Server_ApplyCrateSettings(ZDOID zdoId, LogisticsCrateSettings settings)
  {
    ManagerCalls.Add($"ApplyCrateSettings:{zdoId}:{settings.NormalizedChannelId}");
    return false;
  }

  private static bool Manager_Server_ClearLoopFlag(ZDOID zdoId)
  {
    ManagerCalls.Add($"ClearLoopFlag:{zdoId}");
    return false;
  }

  private static bool Manager_Client_ApplyServerPresets(List<LogisticsPreset> presets)
  {
    ManagerCalls.Add($"ApplyServerPresets:{presets.Count}");
    return false;
  }

  private static bool Manager_Server_SyncPresetsToPeer(long peerId)
  {
    ManagerCalls.Add($"SyncPresetsToPeer:{peerId}");
    return false;
  }

  private static bool Manager_Server_UpsertPreset(LogisticsPreset preset)
  {
    ManagerCalls.Add($"UpsertPreset:{preset.Id}:{preset.Name}");
    return false;
  }

  private static bool Manager_Server_DeletePreset(string presetId)
  {
    ManagerCalls.Add($"DeletePreset:{presetId}");
    return false;
  }

  private static bool Manager_Peer_HandleTryTakeItems(
    string transferId,
    ZDOID sourceZdoId,
    string itemPrefabName,
    int count,
    bool matchExactQuality,
    int quality)
  {
    ManagerCalls.Add($"TryTakeItems:{transferId}:{sourceZdoId}:{itemPrefabName}:{count}:{matchExactQuality}:{quality}");
    return false;
  }

  private static bool Manager_Server_HandleTakeItemsAck(
    string transferId,
    bool success,
    int takenCount,
    string serializedItemsBase64)
  {
    ManagerCalls.Add($"TakeItemsAck:{transferId}:{success}:{takenCount}:{serializedItemsBase64}");
    return false;
  }

  private static bool Manager_Peer_HandleTryAddItems(
    string transferId,
    ZDOID destZdoId,
    string serializedItemsBase64)
  {
    ManagerCalls.Add($"TryAddItems:{transferId}:{destZdoId}:{serializedItemsBase64}");
    return false;
  }

  private static bool Manager_Server_HandleAddItemsAck(
    string transferId,
    int addedCount,
    string remainderItemsBase64)
  {
    ManagerCalls.Add($"AddItemsAck:{transferId}:{addedCount}:{remainderItemsBase64}");
    return false;
  }

  private static bool Manager_Peer_HandleSyncCrateState(
    ZDOID zdoId,
    LogisticsCrateRole role,
    string settingsJson,
    bool loopFlagged,
    string loopReason,
    string loopItem,
    bool insufficientPower)
  {
    ManagerCalls.Add($"SyncCrateState:{zdoId}:{role}:{settingsJson}:{loopFlagged}:{loopReason}:{loopItem}:{insufficientPower}");
    return false;
  }

  private void TryPatch(MethodBase? target, HarmonyMethod prefix)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: prefix);
    }
  }

  private static bool SkipPrefix() => false;

  private static bool ReturnNullManager(ref LogisticsManager? __result)
  {
    __result = null;
    return false;
  }

  private static bool ZNet_IsServer(ref bool __result)
  {
    __result = _isServer;
    return false;
  }

  private static bool ZNet_IsDedicated(ref bool __result)
  {
    __result = _isDedicated;
    return false;
  }

  private static bool ZNet_GetUID(ref long __result)
  {
    __result = _localUid;
    return false;
  }

  private static bool MonoBehaviour_StartCoroutine(IEnumerator routine, ref Coroutine? __result)
  {
    _startCoroutineCalls++;
    __result = null;
    return false;
  }

  private static bool ZRoutedRpc_GetServerPeerID(ref long __result)
  {
    __result = _serverPeerId;
    return false;
  }

  private static bool ZRoutedRpc_InvokeRoutedRPC(long targetPeerID, string methodName, object[] parameters)
  {
    RpcCalls.Add((targetPeerID, methodName, parameters));
    return false;
  }

  private static bool VisualPool_SpawnCollectorPullBeam(
    Vector3 crateConnectionPos,
    Vector3 itemStartPos,
    string itemLabel,
    float duration)
  {
    SpawnPullCalls.Add(new SpawnPullBeamCall(crateConnectionPos, itemStartPos, itemLabel, duration));
    return false;
  }

  private static bool VisualPool_EnqueueVisualEvents(IReadOnlyList<LogisticsTransferVisualEvent> events)
  {
    EnqueueVisualCalls.Add(new List<LogisticsTransferVisualEvent>(events));
    return false;
  }

  private LogisticsTransferVisualPool AttachVisualPoolInstance()
  {
    var poolGo = new GameObject("VisualPoolStub");
    var pool = poolGo.AddComponent<LogisticsTransferVisualPool>();
    PoolInstanceField.SetValue(null, pool);
    return pool;
  }

  private static void DrainRpcEnumerator(string methodName, long sender, ZPackage? pkg)
  {
    var method = typeof(LogisticsRPC).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic)!;
    var enumerator = (IEnumerator)method.Invoke(null, new object?[] { sender, pkg })!;
    while (enumerator.MoveNext())
    {
    }
  }

  [Test]
  public void LogisticsTransferVisualEvent_AssignsFieldsAndCoalescesNullPrefabName()
  {
    var evt = new LogisticsTransferVisualEvent(
      new Vector3(1f, 2f, 3f),
      new Vector3(4f, 5f, 6f),
      "Wood",
      25,
      LogisticsCrateRole.Supply,
      LogisticsCrateRole.Demand);

    Assert.That(evt.FromPos, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(evt.ToPos, Is.EqualTo(new Vector3(4f, 5f, 6f)));
    Assert.That(evt.ItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(evt.Count, Is.EqualTo(25));
    Assert.That(evt.SourceRole, Is.EqualTo(LogisticsCrateRole.Supply));
    Assert.That(evt.DestRole, Is.EqualTo(LogisticsCrateRole.Demand));

    var nullNameEvt = new LogisticsTransferVisualEvent(
      Vector3.zero,
      Vector3.one,
      null!,
      1,
      LogisticsCrateRole.Buffer,
      LogisticsCrateRole.Demand);
    Assert.That(nullNameEvt.ItemPrefabName, Is.EqualTo(string.Empty));
  }

  [Test]
  public void LogisticsCollectorPullVisualEvent_AssignsFieldsAndCoalescesNullPrefabName()
  {
    var evt = new LogisticsCollectorPullVisualEvent(
      new Vector3(1f, 2f, 3f),
      new Vector3(4f, 5f, 6f),
      "Iron",
      12,
      0.75f);

    Assert.Multiple(() =>
    {
      Assert.That(evt.CrateConnectionPos, Is.EqualTo(new Vector3(1f, 2f, 3f)));
      Assert.That(evt.ItemStartPos, Is.EqualTo(new Vector3(4f, 5f, 6f)));
      Assert.That(evt.ItemPrefabName, Is.EqualTo("Iron"));
      Assert.That(evt.PullCount, Is.EqualTo(12));
      Assert.That(evt.Duration, Is.EqualTo(0.75f).Within(1e-5f));
    });

    var nullNameEvt = new LogisticsCollectorPullVisualEvent(
      Vector3.zero,
      Vector3.one,
      null!,
      1,
      0.5f);
    Assert.That(nullNameEvt.ItemPrefabName, Is.EqualTo(string.Empty));
  }

  [Test]
  public void RegisterAll_RegistersAllLogisticsRpcsIncludingSyncCrateState()
  {
    LogisticsRPC.RegisterAll();

    var expectedNames = new[]
    {
      "RPC_Logistics_RequestUpdateCrateConfig",
      "RPC_Logistics_RequestClearLoopFlag",
      "RPC_Logistics_SyncServerPresets",
      "RPC_Logistics_RequestFullPresetSync",
      "RPC_Logistics_RequestUpsertPreset",
      "RPC_Logistics_RequestDeletePreset",
      "RPC_Logistics_TryTakeItems",
      "RPC_Logistics_TakeItemsAck",
      "RPC_Logistics_TryAddItems",
      "RPC_Logistics_AddItemsAck",
      "RPC_Logistics_BroadcastTransferVisuals",
      "RPC_Logistics_BroadcastCollectorPullVisuals",
      "RPC_Logistics_SyncCrateState"
    };

    foreach (var rpcName in expectedNames)
    {
      var fullName = RPCEntity.GetRPCName(rpcName);
      Assert.That(RPCManager.rpcEntities.ContainsKey(fullName), Is.True, $"Expected RPC '{rpcName}' to be registered.");
    }
  }

  [Test]
  public void BroadcastCollectorPullVisuals_GuardsInvalidStateAndSendsFromClientAndServerWithoutLocalEcho()
  {
    var sample = new[]
    {
      new LogisticsCollectorPullVisualEvent(new Vector3(0f, 1.5f, 0f), new Vector3(3f, 0f, 0f), "Wood", 6, 0.55f)
    };

    // Null / empty guards
    LogisticsRPC.BroadcastCollectorPullVisuals(null!);
    LogisticsRPC.BroadcastCollectorPullVisuals(Array.Empty<LogisticsCollectorPullVisualEvent>());
    Assert.That(RpcCalls, Is.Empty);

    // Null ZNet / ZRoutedRpc guards
    ZNetInstanceField.SetValue(null, null);
    LogisticsRPC.BroadcastCollectorPullVisuals(sample);
    Assert.That(RpcCalls, Is.Empty);

    ZNetInstanceField.SetValue(null, _znet);
    ZRoutedRpcInstanceField.SetValue(null, null);
    LogisticsRPC.BroadcastCollectorPullVisuals(sample);
    Assert.That(RpcCalls, Is.Empty);

    // Restore ZRoutedRpc, clear cached RPC fields and HasRegistered to exercise EnsureRegistered()
    ZRoutedRpcInstanceField.SetValue(null, _routedRpc);
    BroadcastCollectorPullRpcField.SetValue(null, null);
    BroadcastTransferRpcField.SetValue(null, null);
    RPCManager.HasRegistered = false;

    // Non-server client MUST be able to broadcast collector pulls to Everybody without local echo
    _isServer = false;
    LogisticsRPC.BroadcastCollectorPullVisuals(sample);
    Assert.Multiple(() =>
    {
      Assert.That(RPCManager.HasRegistered, Is.True);
      Assert.That(RpcCalls, Has.Count.EqualTo(1));
      Assert.That(RpcCalls[0].Target, Is.EqualTo(ZRoutedRpc.Everybody));
      Assert.That(RpcCalls[0].Method, Is.EqualTo(RPCEntity.GetRPCName("RPC_Logistics_BroadcastCollectorPullVisuals")));
      Assert.That(_startCoroutineCalls, Is.EqualTo(0));
    });

    // Server/host also broadcasts to Everybody without local echo
    RpcCalls.Clear();
    _isServer = true;
    LogisticsRPC.BroadcastCollectorPullVisuals(sample);
    Assert.Multiple(() =>
    {
      Assert.That(RpcCalls, Has.Count.EqualTo(1));
      Assert.That(RpcCalls[0].Target, Is.EqualTo(ZRoutedRpc.Everybody));
      Assert.That(_startCoroutineCalls, Is.EqualTo(0));
    });
  }

  [Test]
  public void BroadcastAndReceiveCollectorPullVisuals_RoundTripsCapsAndGuardsSelfEchoAndDedicated()
  {
    AttachVisualPoolInstance();
    LogisticsRPC.RegisterAll();

    var events = new[]
    {
      new LogisticsCollectorPullVisualEvent(new Vector3(0f, 1.5f, 0f), new Vector3(2f, 0f, 1f), "Wood", 6, 0.6f),
      new LogisticsCollectorPullVisualEvent(new Vector3(1f, 2f, 0f), new Vector3(4f, 0f, 0f), "Stone", 0, 0.8f)
    };
    LogisticsRPC.BroadcastCollectorPullVisuals(events);
    Assert.That(RpcCalls, Has.Count.EqualTo(1));
    var sentPkg = (ZPackage)RpcCalls[0].Args[0];

    // Ignored: null pkg, dedicated server, sender 0L, local UID self-echo
    DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", 999L, null);
    _isDedicated = true;
    DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", 999L, new ZPackage(sentPkg.GetArray()));
    _isDedicated = false;
    DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", 0L, new ZPackage(sentPkg.GetArray()));
    DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", _localUid, new ZPackage(sentPkg.GetArray()));
    Assert.That(SpawnPullCalls, Is.Empty);

    // Ignored: count <= 0
    var zeroPkg = new ZPackage();
    zeroPkg.Write(0);
    zeroPkg.SetPos(0);
    DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", 999L, zeroPkg);
    Assert.That(SpawnPullCalls, Is.Empty);

    // Valid remote peer receives both events with expected labels and positions
    DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", 999L, new ZPackage(sentPkg.GetArray()));
    Assert.That(SpawnPullCalls, Has.Count.EqualTo(2));
    Assert.Multiple(() =>
    {
      Assert.That(SpawnPullCalls[0].CrateConnectionPos, Is.EqualTo(new Vector3(0f, 1.5f, 0f)));
      Assert.That(SpawnPullCalls[0].ItemStartPos, Is.EqualTo(new Vector3(2f, 0f, 1f)));
      Assert.That(SpawnPullCalls[0].ItemLabel, Is.EqualTo("+6 Wood"));
      Assert.That(SpawnPullCalls[0].Duration, Is.EqualTo(0.6f).Within(1e-5f));
      Assert.That(SpawnPullCalls[1].ItemLabel, Is.EqualTo("Stone"));
      Assert.That(SpawnPullCalls[1].Duration, Is.EqualTo(0.8f).Within(1e-5f));
    });

    // Packet cap at 64 on both send and receive
    RpcCalls.Clear();
    SpawnPullCalls.Clear();
    var largeBatch = new List<LogisticsCollectorPullVisualEvent>(80);
    for (var i = 0; i < 80; i++)
    {
      largeBatch.Add(new LogisticsCollectorPullVisualEvent(Vector3.zero, Vector3.right, "Wood", 1, 0.5f));
    }
    LogisticsRPC.BroadcastCollectorPullVisuals(largeBatch);
    var cappedPkg = (ZPackage)RpcCalls[0].Args[0];
    var inspectPkg = new ZPackage(cappedPkg.GetArray());
    Assert.That(inspectPkg.ReadInt(), Is.EqualTo(64));

    DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", 999L, new ZPackage(cappedPkg.GetArray()));
    Assert.That(SpawnPullCalls, Has.Count.EqualTo(64));

    // When pool is null, ResolveVisualPoolForClient calls EnsureInstance() which creates & wakes the pool and delivers events
    PoolInstanceField.SetValue(null, null);
    ManagerInstanceField.SetValue(null, null);
    SpawnPullCalls.Clear();
    Assert.DoesNotThrow(() =>
      DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", 999L, new ZPackage(sentPkg.GetArray())));
    Assert.That(LogisticsTransferVisualPool.Instance, Is.Not.Null);
    Assert.That(SpawnPullCalls, Has.Count.EqualTo(2));

    // When EnsureInstance() cannot provide a pool (returns null), exits gracefully without throwing
    PoolInstanceField.SetValue(null, null);
    ManagerInstanceField.SetValue(null, null);
    SpawnPullCalls.Clear();
    var ensureMethod = AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.EnsureInstance));
    var ensurePrefix = new HarmonyMethod(typeof(LogisticsRPCTests), nameof(ReturnNullManager));
    _harmony.Patch(ensureMethod, prefix: ensurePrefix);
    try
    {
      Assert.DoesNotThrow(() =>
        DrainRpcEnumerator("RPC_Logistics_BroadcastCollectorPullVisuals", 999L, new ZPackage(sentPkg.GetArray())));
      Assert.That(SpawnPullCalls, Is.Empty);
    }
    finally
    {
      _harmony.Unpatch(ensureMethod, HarmonyPatchType.Prefix, _harmony.Id);
    }
  }

  [Test]
  public void BroadcastAndReceiveTransferVisuals_GuardsRoundTripsAndCapsAt64()
  {
    AttachVisualPoolInstance();
    LogisticsRPC.RegisterAll();

    var events = new[]
    {
      new LogisticsTransferVisualEvent(
        new Vector3(1f, 2f, 3f),
        new Vector3(4f, 5f, 6f),
        "Iron",
        10,
        LogisticsCrateRole.Supply,
        LogisticsCrateRole.Demand)
    };

    // Guards: null/empty, non-server, null ZNet, null ZRoutedRpc
    LogisticsRPC.BroadcastTransferVisuals(null!);
    LogisticsRPC.BroadcastTransferVisuals(Array.Empty<LogisticsTransferVisualEvent>());
    _isServer = false;
    LogisticsRPC.BroadcastTransferVisuals(events);
    _isServer = true;
    ZNetInstanceField.SetValue(null, null);
    LogisticsRPC.BroadcastTransferVisuals(events);
    ZNetInstanceField.SetValue(null, _znet);
    ZRoutedRpcInstanceField.SetValue(null, null);
    LogisticsRPC.BroadcastTransferVisuals(events);
    Assert.That(RpcCalls, Is.Empty);

    // Valid server send (also runs local coroutine via RPCEntity.Send when Everybody)
    ZRoutedRpcInstanceField.SetValue(null, _routedRpc);
    LogisticsRPC.BroadcastTransferVisuals(events);
    Assert.Multiple(() =>
    {
      Assert.That(RpcCalls, Has.Count.EqualTo(1));
      Assert.That(RpcCalls[0].Target, Is.EqualTo(ZRoutedRpc.Everybody));
      Assert.That(RpcCalls[0].Method, Is.EqualTo(RPCEntity.GetRPCName("RPC_Logistics_BroadcastTransferVisuals")));
    });

    var sentPkg = (ZPackage)RpcCalls[0].Args[0];

    // Receive guards: null pkg, dedicated server, count <= 0
    DrainRpcEnumerator("RPC_Logistics_BroadcastTransferVisuals", 1L, null);
    _isDedicated = true;
    DrainRpcEnumerator("RPC_Logistics_BroadcastTransferVisuals", 1L, new ZPackage(sentPkg.GetArray()));
    _isDedicated = false;
    var zeroPkg = new ZPackage();
    zeroPkg.Write(0);
    zeroPkg.SetPos(0);
    DrainRpcEnumerator("RPC_Logistics_BroadcastTransferVisuals", 1L, zeroPkg);
    Assert.That(EnqueueVisualCalls, Is.Empty);

    // Valid receive
    DrainRpcEnumerator("RPC_Logistics_BroadcastTransferVisuals", 1L, new ZPackage(sentPkg.GetArray()));
    Assert.That(EnqueueVisualCalls, Has.Count.EqualTo(1));
    Assert.Multiple(() =>
    {
      Assert.That(EnqueueVisualCalls[0], Has.Count.EqualTo(1));
      Assert.That(EnqueueVisualCalls[0][0].FromPos, Is.EqualTo(new Vector3(1f, 2f, 3f)));
      Assert.That(EnqueueVisualCalls[0][0].ToPos, Is.EqualTo(new Vector3(4f, 5f, 6f)));
      Assert.That(EnqueueVisualCalls[0][0].ItemPrefabName, Is.EqualTo("Iron"));
      Assert.That(EnqueueVisualCalls[0][0].Count, Is.EqualTo(10));
      Assert.That(EnqueueVisualCalls[0][0].SourceRole, Is.EqualTo(LogisticsCrateRole.Supply));
      Assert.That(EnqueueVisualCalls[0][0].DestRole, Is.EqualTo(LogisticsCrateRole.Demand));
    });

    // Cap at 64
    RpcCalls.Clear();
    EnqueueVisualCalls.Clear();
    var largeBatch = new List<LogisticsTransferVisualEvent>(75);
    for (var i = 0; i < 75; i++)
    {
      largeBatch.Add(events[0]);
    }
    LogisticsRPC.BroadcastTransferVisuals(largeBatch);
    var cappedPkg = (ZPackage)RpcCalls[0].Args[0];
    DrainRpcEnumerator("RPC_Logistics_BroadcastTransferVisuals", 1L, new ZPackage(cappedPkg.GetArray()));
    Assert.That(EnqueueVisualCalls, Has.Count.EqualTo(1));
    Assert.That(EnqueueVisualCalls[0], Has.Count.EqualTo(64));

    // Null pool auto-initializes via EnsureInstance() and delivers transfer visuals
    PoolInstanceField.SetValue(null, null);
    ManagerInstanceField.SetValue(null, null);
    EnqueueVisualCalls.Clear();
    Assert.DoesNotThrow(() =>
      DrainRpcEnumerator("RPC_Logistics_BroadcastTransferVisuals", 1L, new ZPackage(sentPkg.GetArray())));
    Assert.That(LogisticsTransferVisualPool.Instance, Is.Not.Null);
    Assert.That(EnqueueVisualCalls, Has.Count.EqualTo(1));
  }

  [Test]
  public void AllLogisticsRpcCallbacks_DeserializeAndDispatchToLogisticsManager()
  {
    var managerGo = new GameObject("LogisticsManagerStub");
    var manager = (LogisticsManager)RuntimeHelpers.GetUninitializedObject(typeof(LogisticsManager));
    _harness.Registry.RegisterComponent(managerGo, manager);
    ManagerInstanceField.SetValue(null, manager);

    var sampleZdoId = new ZDOID(42L, 7u);

    // 1. RPC_Logistics_RequestUpdateCrateConfig (non-server guard + server dispatch)
    var updatePkg = new ZPackage();
    updatePkg.Write(sampleZdoId);
    updatePkg.Write(LogisticsJsonSerializer.Serialize(new LogisticsCrateSettings { ChannelId = "alpha" }));
    updatePkg.SetPos(0);
    _isServer = false;
    DrainRpcEnumerator("RPC_Logistics_RequestUpdateCrateConfig", 99L, new ZPackage(updatePkg.GetArray()));
    Assert.That(ManagerCalls, Is.Empty);
    _isServer = true;
    DrainRpcEnumerator("RPC_Logistics_RequestUpdateCrateConfig", 99L, updatePkg);

    // 2. RPC_Logistics_RequestClearLoopFlag (non-server guard + server dispatch)
    var clearLoopPkg = new ZPackage();
    clearLoopPkg.Write(sampleZdoId);
    clearLoopPkg.SetPos(0);
    _isServer = false;
    DrainRpcEnumerator("RPC_Logistics_RequestClearLoopFlag", 99L, new ZPackage(clearLoopPkg.GetArray()));
    Assert.That(ManagerCalls, Has.Count.EqualTo(1));
    _isServer = true;
    DrainRpcEnumerator("RPC_Logistics_RequestClearLoopFlag", 99L, clearLoopPkg);

    // 3. RPC_Logistics_SyncServerPresets
    var syncPresetsPkg = new ZPackage();
    syncPresetsPkg.Write(LogisticsJsonSerializer.Serialize(new List<LogisticsPreset>
    {
      new() { Id = "p0", Name = "Default" }
    }));
    syncPresetsPkg.SetPos(0);
    DrainRpcEnumerator("RPC_Logistics_SyncServerPresets", 1L, syncPresetsPkg);

    // 4. RPC_Logistics_RequestFullPresetSync (non-server guard + server dispatch)
    _isServer = false;
    DrainRpcEnumerator("RPC_Logistics_RequestFullPresetSync", 77L, new ZPackage());
    Assert.That(ManagerCalls, Has.Count.EqualTo(3));
    _isServer = true;
    DrainRpcEnumerator("RPC_Logistics_RequestFullPresetSync", 77L, new ZPackage());

    // 5. RPC_Logistics_RequestUpsertPreset (non-server guard + server dispatch)
    var upsertPkg = new ZPackage();
    upsertPkg.Write(LogisticsJsonSerializer.Serialize(new LogisticsPreset { Id = "p1", Name = "Test" }));
    upsertPkg.SetPos(0);
    _isServer = false;
    DrainRpcEnumerator("RPC_Logistics_RequestUpsertPreset", 99L, new ZPackage(upsertPkg.GetArray()));
    Assert.That(ManagerCalls, Has.Count.EqualTo(4));
    _isServer = true;
    DrainRpcEnumerator("RPC_Logistics_RequestUpsertPreset", 99L, upsertPkg);

    // 6. RPC_Logistics_RequestDeletePreset (non-server guard + server dispatch)
    var deletePkg = new ZPackage();
    deletePkg.Write("p1");
    deletePkg.SetPos(0);
    _isServer = false;
    DrainRpcEnumerator("RPC_Logistics_RequestDeletePreset", 99L, new ZPackage(deletePkg.GetArray()));
    Assert.That(ManagerCalls, Has.Count.EqualTo(5));
    _isServer = true;
    DrainRpcEnumerator("RPC_Logistics_RequestDeletePreset", 99L, deletePkg);

    // 7. RPC_Logistics_TryTakeItems
    var tryTakePkg = new ZPackage();
    tryTakePkg.Write("tx1");
    tryTakePkg.Write(sampleZdoId);
    tryTakePkg.Write("Wood");
    tryTakePkg.Write(5);
    tryTakePkg.Write(true);
    tryTakePkg.Write(2);
    tryTakePkg.SetPos(0);
    DrainRpcEnumerator("RPC_Logistics_TryTakeItems", 1L, tryTakePkg);

    // 8. RPC_Logistics_TakeItemsAck (non-server guard + server dispatch)
    var takeAckPkg = new ZPackage();
    takeAckPkg.Write("tx1");
    takeAckPkg.Write(true);
    takeAckPkg.Write(5);
    takeAckPkg.Write("b64");
    takeAckPkg.SetPos(0);
    _isServer = false;
    DrainRpcEnumerator("RPC_Logistics_TakeItemsAck", 99L, new ZPackage(takeAckPkg.GetArray()));
    Assert.That(ManagerCalls, Has.Count.EqualTo(7));
    _isServer = true;
    DrainRpcEnumerator("RPC_Logistics_TakeItemsAck", 99L, takeAckPkg);

    // 9. RPC_Logistics_TryAddItems
    var tryAddPkg = new ZPackage();
    tryAddPkg.Write("tx1");
    tryAddPkg.Write(sampleZdoId);
    tryAddPkg.Write("b64");
    tryAddPkg.SetPos(0);
    DrainRpcEnumerator("RPC_Logistics_TryAddItems", 1L, tryAddPkg);

    // 10. RPC_Logistics_AddItemsAck (non-server guard + server dispatch)
    var addAckPkg = new ZPackage();
    addAckPkg.Write("tx1");
    addAckPkg.Write(5);
    addAckPkg.Write("rem");
    addAckPkg.SetPos(0);
    _isServer = false;
    DrainRpcEnumerator("RPC_Logistics_AddItemsAck", 99L, new ZPackage(addAckPkg.GetArray()));
    Assert.That(ManagerCalls, Has.Count.EqualTo(9));
    _isServer = true;
    DrainRpcEnumerator("RPC_Logistics_AddItemsAck", 99L, addAckPkg);

    // 11. RPC_Logistics_SyncCrateState
    var syncStatePkg = new ZPackage();
    syncStatePkg.Write(sampleZdoId);
    syncStatePkg.Write((int)LogisticsCrateRole.Collector);
    syncStatePkg.Write("{}");
    syncStatePkg.Write(true);
    syncStatePkg.Write("loop");
    syncStatePkg.Write("Wood");
    syncStatePkg.Write(false);
    syncStatePkg.SetPos(0);
    DrainRpcEnumerator("RPC_Logistics_SyncCrateState", 1L, syncStatePkg);

    Assert.That(ManagerCalls, Is.EqualTo(new[]
    {
      $"ApplyCrateSettings:{sampleZdoId}:alpha",
      $"ClearLoopFlag:{sampleZdoId}",
      "ApplyServerPresets:1",
      "SyncPresetsToPeer:77",
      "UpsertPreset:p1:Test",
      "DeletePreset:p1",
      $"TryTakeItems:tx1:{sampleZdoId}:Wood:5:True:2",
      "TakeItemsAck:tx1:True:5:b64",
      $"TryAddItems:tx1:{sampleZdoId}:b64",
      "AddItemsAck:tx1:5:rem",
      $"SyncCrateState:{sampleZdoId}:Collector:{{}}:True:loop:Wood:False"
    }));
  }
}
