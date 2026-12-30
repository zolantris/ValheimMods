using PowerSystem.Components;
using PowerSystem.Integrations;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using PowerSystem;
using PowerSystem.RPC;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.RPC;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using PowerSystem.Enums;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
[NonParallelizable]
public class PowerConduitAndRpcTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNet).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetPeersField =
    typeof(ZNet).GetField("m_peers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManSessionIdField =
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static bool _fakeIsServer = true;
  private static bool _fakeIsDedicated;
  private static bool _fakeNvValid = true;
  private static bool _fakeZdoValid = true;
  private static bool _fakeZdoOwner = true;
  private static bool _fakePeerReady = true;
  private static bool _fakePlayerDead;
  private static long _fakeOwner = 111L;
  private static float _fakeEitr = 50f;
  private static float _fakeMaxEitr = 100f;
  private static int _rpcSendCalls;
  private static readonly Dictionary<ZDOID, ZDO?> ZdoLookup = new();
  private static readonly Dictionary<string, string> ZdoStrings = new();
  private static readonly Dictionary<string, int> ZdoInts = new();

  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevRouted;
  private object? _prevPlayer;
  private Dictionary<string, PowerRpcEntity> _prevRpcEntities = null!;
  private HashSet<string> _prevRpcNames = null!;
  private Dictionary<int, string> _prevRpcHashes = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.powerconduitrpc.{Guid.NewGuid():N}");

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevRouted = ZRoutedInstanceField.GetValue(null);
    _prevPlayer = PlayerLocalField.GetValue(null);
    _prevRpcEntities = new Dictionary<string, PowerRpcEntity>(PowerRpcManager.rpcEntities);
    _prevRpcNames = new HashSet<string>(PowerRpcManager.registeredRpcNames);
    _prevRpcHashes = new Dictionary<int, string>(PowerRpcManager.RPCHashIdsToHashNames);

    _fakeIsServer = true;
    _fakeIsDedicated = false;
    _fakeNvValid = true;
    _fakeZdoValid = true;
    _fakeZdoOwner = true;
    _fakePeerReady = true;
    _fakePlayerDead = false;
    _fakeOwner = 111L;
    _fakeEitr = 50f;
    _fakeMaxEitr = 100f;
    _rpcSendCalls = 0;
    ZdoLookup.Clear();
    ZdoStrings.Clear();
    ZdoInts.Clear();
    PowerConduitPlateBridge.Instances.Clear();
    PowerSystemRegistry._byZdoId.Clear();
    PowerSystemRegistry._byData.Clear();
    PowerSystemRegistry._conduits.Clear();
    PowerSystemRegistry._consumers.Clear();
    PowerSystemRegistry._sources.Clear();
    PowerSystemRegistry._storages.Clear();
    PowerSystemRegistry._pylons.Clear();
    PowerHoverComponent.PendingFuelPromisesResolutions.Clear();

    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetPeersField.SetValue(znet, new List<ZNetPeer>());
    ZNetInstanceField.SetValue(null, znet);
    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    ZdoManSessionIdField.SetValue(zdoMan, 77L);
    ZdoManInstanceField.SetValue(null, zdoMan);
    var routed = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedInstanceField.SetValue(null, routed);

    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(GetIsServer));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)), nameof(GetIsDedicated));
    PatchPrefix(AccessTools.Method(typeof(ZNetPeer), nameof(ZNetPeer.IsReady)), nameof(GetPeerReady));
    PatchPrefix(AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"), nameof(ReturnServerPeer));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }), nameof(GetZdoById));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(GetNvValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)), nameof(GetZdoValid));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)), nameof(GetZdoOwner));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)), nameof(GetZeroPos));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }), nameof(GetZdoString));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(string) }), nameof(SetZdoString));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }), nameof(GetZdoInt));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(int) }), nameof(SetZdoInt));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(bool) }), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(float) }), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }), nameof(ReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }), nameof(ReturnZeroFloat));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPrefab)), nameof(ReturnZeroInt));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsDead)), nameof(GetPlayerDead));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetOwner)), nameof(GetFakeOwner));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetEitr)), nameof(GetFakeEitr));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetMaxEitr)), nameof(GetFakeMaxEitr));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)), nameof(GetBounds));
    PatchPrefix(AccessTools.Method(typeof(Bounds), nameof(Bounds.Contains), new[] { typeof(Vector3) }), nameof(Bounds_Contains));
    PatchPrefix(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(GetZeroPos));
    PatchPrefix(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(GetBoxSize));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(ReturnTrue));
    PatchPrefix(AccessTools.Method(typeof(PowerNetworkRebuildScheduler), nameof(PowerNetworkRebuildScheduler.Trigger)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PowerTransferVisualPool), nameof(PowerTransferVisualPool.EnqueueTransferEvents)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PowerTransferVisualPool), nameof(PowerTransferVisualPool.EnqueueDirectTransferBeam)), nameof(OnDirectTransferBeam));
    PatchPrefix(AccessTools.Method(typeof(global::Zolantris.ModUtils.EitrTransferBeamController), nameof(global::Zolantris.ModUtils.EitrTransferBeamController.Initialize)), nameof(Skip));
    PatchAllOverloads(typeof(PowerRpcEntity), nameof(PowerRpcEntity.Send), nameof(RpcSend));
    _directBeamEnqueueCalls = 0;
  }

  private static int _directBeamEnqueueCalls;
  private static bool OnDirectTransferBeam() { _directBeamEnqueueCalls++; return false; }

  [TearDown]
  public void TearDown()
  {
    PowerConduitPlateBridge.Instances.Clear();
    PowerHoverComponent.PendingFuelPromisesResolutions.Clear();
    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZRoutedInstanceField.SetValue(null, _prevRouted);
    PlayerLocalField.SetValue(null, _prevPlayer);
    PowerRpcManager.rpcEntities.Clear();
    foreach (var kvp in _prevRpcEntities) PowerRpcManager.rpcEntities[kvp.Key] = kvp.Value;
    PowerRpcManager.registeredRpcNames.Clear();
    foreach (var n in _prevRpcNames) PowerRpcManager.registeredRpcNames.Add(n);
    PowerRpcManager.RPCHashIdsToHashNames.Clear();
    foreach (var kvp in _prevRpcHashes) PowerRpcManager.RPCHashIdsToHashNames[kvp.Key] = kvp.Value;
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PowerConduitAndRpcTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string name, string prefixName)
  {
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == name) PatchPrefix(m, prefixName);
    }
  }

  private static bool Skip() => false;
  private static bool ReturnTrue(ref bool __result) { __result = true; return false; }
  private static bool ReturnFalse(ref bool __result) { __result = false; return false; }
  private static bool ReturnZeroInt(ref int __result) { __result = 0; return false; }
  private static bool ReturnZeroFloat(ref float __result) { __result = 0f; return false; }
  private static bool ReturnServerPeer(ref long __result) { __result = 1L; return false; }
  private static bool GetIsServer(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool GetIsDedicated(ref bool __result) { __result = _fakeIsDedicated; return false; }
  private static bool GetPeerReady(ref bool __result) { __result = _fakePeerReady; return false; }
  private static bool GetNvValid(ref bool __result) { __result = _fakeNvValid; return false; }
  private static bool GetZdoValid(ref bool __result) { __result = _fakeZdoValid; return false; }
  private static bool GetZdoOwner(ref bool __result) { __result = _fakeZdoOwner; return false; }
  private static bool GetPlayerDead(ref bool __result) { __result = _fakePlayerDead; return false; }
  private static bool GetFakeOwner(ref long __result) { __result = _fakeOwner; return false; }
  private static bool GetFakeEitr(ref float __result) { __result = _fakeEitr; return false; }
  private static bool GetFakeMaxEitr(ref float __result) { __result = _fakeMaxEitr; return false; }
  private static bool GetZeroPos(ref Vector3 __result) { __result = Vector3.zero; return false; }
  private static bool GetBoxSize(ref Vector3 __result) { __result = Vector3.one * 4f; return false; }
  private static bool GetBounds(ref Bounds __result) { __result = new Bounds(Vector3.zero, Vector3.one * 4f); return false; }
  private static bool Bounds_Contains(ref Bounds __instance, Vector3 __0, ref bool __result)
  {
    var min = __instance.min;
    var max = __instance.max;
    __result = __0.x >= min.x && __0.x <= max.x &&
               __0.y >= min.y && __0.y <= max.y &&
               __0.z >= min.z && __0.z <= max.z;
    return false;
  }
  private static bool GetZdoById(ZDOID __0, ref ZDO? __result) { ZdoLookup.TryGetValue(__0, out __result); return false; }
  private static bool GetZdoString(string __0, string __1, ref string __result) { __result = ZdoStrings.TryGetValue(__0, out var v) ? v : __1; return false; }
  private static bool SetZdoString(string __0, string __1) { ZdoStrings[__0] = __1; return false; }
  private static bool GetZdoInt(string __0, int __1, ref int __result) { __result = ZdoInts.TryGetValue(__0, out var v) ? v : __1; return false; }
  private static bool SetZdoInt(string __0, int __1) { ZdoInts[__0] = __1; return false; }
  private static bool RpcSend() { _rpcSendCalls++; return false; }

  private static ZDO MakeZdo(long userId, uint id)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(userId, id);
    ZdoLookup[zdo.m_uid] = zdo;
    return zdo;
  }

  private static ZPackage BuildPkg(Action<BinaryWriter> write)
  {
    using var ms = new MemoryStream();
    using var bw = new BinaryWriter(ms);
    write(bw);
    return new ZPackage(ms.ToArray());
  }

  private static void WriteZdoid(BinaryWriter bw, ZDOID id)
  {
    bw.Write(id.UserID);
    bw.Write(id.ID);
  }

  private static void Drain(IEnumerator routine, int maxSteps = 5)
  {
    var steps = 0;
    while (steps++ < maxSteps && routine.MoveNext()) { }
  }

  [Test]
  public void PowerConduitPlateBridge_CoversPropertiesLifecycleZonePollingAndNetworkId()
  {
    PowerSystemRPC.RegisterAll();
    var go = new GameObject("ConduitPlate");
    go.SetActive(false);
    var box = go.AddComponent<BoxCollider>();
    var zdo = MakeZdo(10L, 20u);
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(go, nv);

    var logic = go.AddComponent<PowerConduitPlateComponent>();
    var bridge = go.AddComponent<PowerConduitPlateBridge>();
    bridge.m_nview = nv;
    typeof(PowerNetworkDataEntity<PowerConduitPlateBridge, PowerConduitPlateComponent, PowerConduitData>)
      .GetField("_logic", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(bridge, logic);
    bridge.Data = new PowerConduitData(zdo);
    bridge.Logic.m_triggerCollider = box;

    Assert.That(bridge.RequestPower(1f), Is.EqualTo(0f));
    Assert.That(bridge.SupplyPower(1f), Is.EqualTo(0f));
    Assert.That(bridge.Position, Is.EqualTo(Vector3.zero));
    Assert.That(bridge.ConnectorPoint, Is.EqualTo(Vector3.zero));
    _ = bridge.IsActive;
    _ = bridge.IsDemanding;
    _ = bridge.NetworkId;

    ZdoStrings[PowerZdoVars.PowerSystem_NetworkId] = "net_plate";
    bridge.SetNetworkId("ignored");
    Assert.That(bridge.NetworkId, Is.EqualTo("net_plate"));

    // OnEnable / OnDisable + shared poll coroutine
    go.SetActive(true);
    Assert.That(PowerConduitPlateBridge.Instances, Contains.Item(bridge));

    var playerGo = new GameObject("LocalPlayer");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(playerGo, player);
    PlayerLocalField.SetValue(null, player);

    var updateMethod = typeof(PowerConduitPlateBridge).GetMethod("UpdateLocalPlayerInZone", BindingFlags.Instance | BindingFlags.NonPublic)!;
    updateMethod.Invoke(bridge, new object?[] { player });
    Assert.That(bridge.m_localPlayers, Contains.Item(player));

    // Player leaves zone
    playerGo.transform.position = new Vector3(100f, 0f, 0f);
    updateMethod.Invoke(bridge, new object?[] { player });
    Assert.That(bridge.m_localPlayers, Is.Empty);

    // HandleTriggerRoutine exits cleanly when no tracked player
    var triggerMethod = typeof(PowerConduitPlateBridge).GetMethod("HandleTriggerRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Drain((IEnumerator)triggerMethod.Invoke(bridge, null)!);

    // FindTriggerCollider + OnDisable cleanup
    var findMethod = typeof(PowerConduitPlateBridge).GetMethod("FindTriggerCollider", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Assert.That(findMethod.Invoke(bridge, null), Is.SameAs(box));

    // Cover IsPlayerInsideTriggerZone null/dead/no-trigger guards and Start/OnDestroy/RegisterDefaultRPCs
    var insideMethod = typeof(PowerConduitPlateBridge).GetMethod("IsPlayerInsideTriggerZone", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Assert.That(insideMethod.Invoke(bridge, new object?[] { null }), Is.False);
    _fakePlayerDead = true;
    Assert.That(insideMethod.Invoke(bridge, new object[] { player }), Is.False);
    _fakePlayerDead = false;
    playerGo.transform.position = Vector3.zero;
    logic.m_triggerCollider = null;
    Assert.That(insideMethod.Invoke(bridge, new object[] { player }), Is.True);

    // Non-box collider fallback branch
    var sphere = go.AddComponent<SphereCollider>();
    logic.m_triggerCollider = sphere;
    Assert.That(insideMethod.Invoke(bridge, new object[] { player }), Is.True);

    // Start, RegisterDefaultRPCs, OnDisable with null entries in Instances
    PowerConduitPlateBridge.Instances.Add(null!);
    typeof(PowerConduitPlateBridge).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(bridge, null);
    typeof(PowerConduitPlateBridge).GetMethod("RegisterDefaultRPCs", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(bridge, null);
    var sharedPoll = typeof(PowerConduitPlateBridge).GetMethod("SharedPollPlayersInZoneRoutine", BindingFlags.Static | BindingFlags.NonPublic)!;
    Drain((IEnumerator)sharedPoll.Invoke(null, null)!, maxSteps: 2);

    // Second plate OnEnable hits already-running poll branch
    var go2 = new GameObject("ConduitPlate2");
    go2.SetActive(false);
    var b2 = go2.AddComponent<PowerConduitPlateBridge>();
    b2.m_nview = nv;
    go2.SetActive(true);
    go2.SetActive(false);

    go.SetActive(false);
    Assert.That(PowerConduitPlateBridge.Instances, Does.Not.Contain(bridge));
    UnityEngine.Object.DestroyImmediate(go2);
    UnityEngine.Object.DestroyImmediate(go);
  }

  [Test]
  public void PowerSystemRPC_CoversAllSendersAndCallbacks()
  {
    PowerSystemRPC.RegisterAll();
    var zdo = MakeZdo(20L, 30u);

    // Request_UpdatePowerNodeSettings server & client (with registered PowerPylonData)
    var pylonData = new PowerPylonData(zdo);
    PowerSystemRegistry.Register(zdo, pylonData);
    _fakeIsServer = true;
    _fakeZdoOwner = false;
    PowerSystemRPC.Request_UpdatePowerNodeSettings(zdo.m_uid, PowerSharingMode.Shared, " Alpha ");
    Assert.That(ZdoInts[PowerZdoVars.PowerSystem_SharingMode], Is.EqualTo((int)PowerSharingMode.Shared));
    Assert.That(ZdoStrings[PowerZdoVars.PowerSystem_Channel], Is.EqualTo("Alpha"));

    _fakeIsServer = false;
    PowerSystemRPC.Request_UpdatePowerNodeSettings(zdo.m_uid, PowerSharingMode.VehicleInternalOnly, "beta");
    Assert.That(_rpcSendCalls, Is.EqualTo(1));
    PowerSystemRegistry._byZdoId.Remove(zdo.m_uid);

    var updateNodeRpc = typeof(PowerSystemRPC).GetMethod("RPC_PowerSystem_UpdateNodeSettings", BindingFlags.Static | BindingFlags.NonPublic)!;
    _fakeIsServer = false;
    Drain((IEnumerator)updateNodeRpc.Invoke(null, new object[] { 1L, BuildPkg(w => { WriteZdoid(w, zdo.m_uid); w.Write(1); w.Write("gamma"); }) })!);
    _fakeIsServer = true;
    Drain((IEnumerator)updateNodeRpc.Invoke(null, new object[] { 1L, BuildPkg(w => { WriteZdoid(w, zdo.m_uid); w.Write(99); w.Write("gamma"); }) })!);

    // Broadcast_PowerTransferVisuals + RPC callback
    _fakeIsDedicated = true;
    var peer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    peer.m_uid = 555L;
    peer.m_refPos = Vector3.zero;
    ZNetPeersField.SetValue(ZNet.instance, new List<ZNetPeer> { peer });
    PowerSystemRPC.Broadcast_PowerTransferVisuals(new[] { new PowerTransferVisualEvent(Vector3.zero, Vector3.right, true, 5f) }, 50f);
    Assert.That(_rpcSendCalls, Is.EqualTo(2));

    var broadcastRpc = typeof(PowerSystemRPC).GetMethod("RPC_PowerSystem_BroadcastTransferVisuals", BindingFlags.Static | BindingFlags.NonPublic)!;
    Drain((IEnumerator)broadcastRpc.Invoke(null, new object[] { 1L, BuildPkg(w => w.Write(0)) })!);
    _fakeIsDedicated = false;
    Drain((IEnumerator)broadcastRpc.Invoke(null, new object[] { 1L, BuildPkg(w =>
    {
      w.Write(1);
      w.Write(0f); w.Write(0f); w.Write(0f);
      w.Write(1f); w.Write(0f); w.Write(0f);
      w.Write(true);
      w.Write(3.5f);
    }) })!);

    // Request_PowerZDOsChangedToNearbyPlayers: exercise Sources, Storages, Conduits, Pylons fallback checks
    var farPeer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    farPeer.m_uid = 556L;
    farPeer.m_refPos = new Vector3(500f, 0f, 0f);
    ZNetPeersField.SetValue(ZNet.instance, new List<ZNetPeer> { farPeer });

    var simData = new PowerSimulationData();
    simData.Sources.Add(new PowerSourceData(zdo));
    simData.Storages.Add(new PowerStorageData(zdo));
    simData.Conduits.Add(new PowerConduitData(zdo));
    simData.Pylons.Add(new PowerPylonData(zdo));
    PowerSystemRPC.Request_PowerZDOsChangedToNearbyPlayers("net_1", new List<ZDOID> { zdo.m_uid }, simData, 40f);
    Assert.That(_rpcSendCalls, Is.EqualTo(2));

    ZNetPeersField.SetValue(ZNet.instance, new List<ZNetPeer> { peer });
    PowerSystemRPC.Request_PowerZDOsChangedToNearbyPlayers("net_1", new List<ZDOID> { zdo.m_uid }, simData, 40f);
    Assert.That(_rpcSendCalls, Is.EqualTo(3));

    // Also cover far peer in Broadcast_PowerTransferVisuals
    PowerSystemRPC.Broadcast_PowerTransferVisuals(new[] { new PowerTransferVisualEvent(new Vector3(500f, 0f, 0f), new Vector3(501f, 0f, 0f), false, 1f) }, 10f);
    Assert.That(_rpcSendCalls, Is.EqualTo(3));

    // Fuel RPCs
    PowerSystemRPC.Request_AddFuelToSource(zdo.m_uid, 2, "c1");
    PowerSystemRPC.Request_CommitFuelUsed(555L, "c1");
    PowerHoverComponent.PendingFuelPromisesResolutions["c1"] = true;
    var commitRpc = typeof(PowerSystemRPC).GetMethod("RPC_PowerSystem_CommitFuel", BindingFlags.Static | BindingFlags.NonPublic)!;
    Drain((IEnumerator)commitRpc.Invoke(null, new object[] { 1L, BuildPkg(w => w.Write("c1")) })!);
    Assert.That(PowerHoverComponent.PendingFuelPromisesResolutions.ContainsKey("c1"), Is.False);

    var addFuelRpc = typeof(PowerSystemRPC).GetMethod("RPC_PowerSystem_AddFuel", BindingFlags.Static | BindingFlags.NonPublic)!;
    Drain((IEnumerator)addFuelRpc.Invoke(null, new object[] { 1L, BuildPkg(w => { WriteZdoid(w, zdo.m_uid); w.Write(2); w.Write("c2"); }) })!);
    var srcData = new PowerSourceData(zdo);
    PowerSystemRegistry.Register(zdo, srcData);
    Drain((IEnumerator)addFuelRpc.Invoke(null, new object[] { 1L, BuildPkg(w => { WriteZdoid(w, zdo.m_uid); w.Write(2); w.Write("c2"); }) })!);

    // Conduit RPCs
    var conduitData = new PowerConduitData(zdo);
    PowerSystemRegistry._byZdoId.Remove(zdo.m_uid);
    PowerSystemRegistry.Register(zdo, conduitData);
    var p = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    PowerSystemRPC.Request_OfferAllPlayerEitr(zdo, new List<Player> { null!, p });
    Drain(PowerSystemRPC.RPC_Conduit_OfferAllEitr(111L, BuildPkg(w =>
    {
      WriteZdoid(w, zdo.m_uid);
      w.Write(1);
      w.Write(111L);
      w.Write(20f);
      w.Write(100f);
    })));
    var exitRpc = typeof(PowerSystemRPC).GetMethod("RPC_Conduit_PlayerExitedConduit", BindingFlags.Static | BindingFlags.NonPublic)!;
    Drain((IEnumerator)exitRpc.Invoke(null, new object[] { 111L, BuildPkg(w => { WriteZdoid(w, zdo.m_uid); w.Write(111L); }) })!);
    PowerSystemRPC.Request_PlayerExitedConduit(zdo.m_uid, 111L);

    // Consumer RPCs
    var consumerData = new PowerConsumerData(zdo);
    PowerSystemRegistry._byZdoId.Remove(zdo.m_uid);
    PowerSystemRegistry.Register(zdo, consumerData);
    PowerSystemRPC.Server_UpdatePowerConsumer(zdo, true);
    PowerSystemRPC.Request_UpdatePowerConsumer(zdo.m_uid, consumerData);
    _fakeZdoOwner = false;
    _fakeIsServer = true;
    Drain(PowerSystemRPC.RPC_UpdatePowerConsumer(1L, BuildPkg(w => { WriteZdoid(w, zdo.m_uid); w.Write(true); w.Write(1); })));

    // Client notify
    var notifyRpc = typeof(PowerSystemRPC).GetMethod("RPC_Client_NotifyZDOsChanged", BindingFlags.Static | BindingFlags.NonPublic)!;
    Drain((IEnumerator)notifyRpc.Invoke(null, new object[] { 1L, BuildPkg(w => { w.Write("net_1"); w.Write(1); WriteZdoid(w, zdo.m_uid); }) })!);

    // Request_PowerZDOsChangedToNearbyPlayers: individual fallback branches for Storages, Conduits, and Pylons
    ZNetPeersField.SetValue(ZNet.instance, new List<ZNetPeer> { peer });
    var sendBefore = _rpcSendCalls;
    var storageOnly = new PowerSimulationData();
    storageOnly.Storages.Add(new PowerStorageData(zdo));
    PowerSystemRPC.Request_PowerZDOsChangedToNearbyPlayers("net_s", new List<ZDOID> { zdo.m_uid }, storageOnly, 40f);
    Assert.That(_rpcSendCalls, Is.EqualTo(sendBefore + 1));

    var conduitOnly = new PowerSimulationData();
    conduitOnly.Conduits.Add(new PowerConduitData(zdo));
    PowerSystemRPC.Request_PowerZDOsChangedToNearbyPlayers("net_c", new List<ZDOID> { zdo.m_uid }, conduitOnly, 40f);
    Assert.That(_rpcSendCalls, Is.EqualTo(sendBefore + 2));

    var pylonOnly = new PowerSimulationData();
    pylonOnly.Pylons.Add(new PowerPylonData(zdo));
    PowerSystemRPC.Request_PowerZDOsChangedToNearbyPlayers("net_p", new List<ZDOID> { zdo.m_uid }, pylonOnly, 40f);
    Assert.That(_rpcSendCalls, Is.EqualTo(sendBefore + 3));

    // Broadcast_DirectTransferBeam: zero-distance early exit
    _directBeamEnqueueCalls = 0;
    sendBefore = _rpcSendCalls;
    PowerSystemRPC.Broadcast_DirectTransferBeam(Vector3.zero, Vector3.zero, true, Vector3.forward, Vector3.back);
    Assert.That(_directBeamEnqueueCalls, Is.EqualTo(0));
    Assert.That(_rpcSendCalls, Is.EqualTo(sendBefore));

    // Broadcast_DirectTransferBeam: ZNet.instance == null enqueues locally only
    var savedZNet = ZNetInstanceField.GetValue(null);
    try
    {
      ZNetInstanceField.SetValue(null, null);
      PowerSystemRPC.Broadcast_DirectTransferBeam(Vector3.zero, new Vector3(5f, 0f, 0f), true, Vector3.right, Vector3.left);
      Assert.That(_directBeamEnqueueCalls, Is.EqualTo(1));
      Assert.That(_rpcSendCalls, Is.EqualTo(sendBefore));
    }
    finally
    {
      ZNetInstanceField.SetValue(null, savedZNet);
    }

    // Broadcast_DirectTransferBeam: non-dedicated with empty peers enqueues locally and stops
    _fakeIsDedicated = false;
    ZNetPeersField.SetValue(ZNet.instance, new List<ZNetPeer>());
    PowerSystemRPC.Broadcast_DirectTransferBeam(Vector3.zero, new Vector3(5f, 0f, 0f), false, Vector3.right, Vector3.left);
    Assert.That(_directBeamEnqueueCalls, Is.EqualTo(2));
    Assert.That(_rpcSendCalls, Is.EqualTo(sendBefore));

    // Broadcast_DirectTransferBeam: filters null/unready/far peers and sends only to in-range peer (both non-dedicated & dedicated)
    var unreadyPeer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    unreadyPeer.m_uid = 700L;
    unreadyPeer.m_refPos = Vector3.zero;
    var farBeamPeer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    farBeamPeer.m_uid = 701L;
    farBeamPeer.m_refPos = new Vector3(500f, 0f, 0f);
    var nearToPeer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    nearToPeer.m_uid = 702L;
    nearToPeer.m_refPos = new Vector3(10f, 0f, 0f);
    ZNetPeersField.SetValue(ZNet.instance, new List<ZNetPeer> { null!, farBeamPeer, nearToPeer });
    _fakePeerReady = true;
    PowerSystemRPC.Broadcast_DirectTransferBeam(new Vector3(200f, 0f, 0f), new Vector3(12f, 0f, 0f), true, Vector3.up, Vector3.down, 20f);
    Assert.That(_directBeamEnqueueCalls, Is.EqualTo(3));
    Assert.That(_rpcSendCalls, Is.EqualTo(sendBefore + 1));

    _fakeIsDedicated = true;
    _fakePeerReady = false;
    ZNetPeersField.SetValue(ZNet.instance, new List<ZNetPeer> { unreadyPeer });
    PowerSystemRPC.Broadcast_DirectTransferBeam(Vector3.zero, new Vector3(5f, 0f, 0f), true, Vector3.up, Vector3.down, 20f);
    Assert.That(_directBeamEnqueueCalls, Is.EqualTo(3));
    Assert.That(_rpcSendCalls, Is.EqualTo(sendBefore + 1));

    // RPC_PowerSystem_BroadcastDirectTransferBeam: dedicated/null guard & non-dedicated enqueue
    var directBeamRpc = typeof(PowerSystemRPC).GetMethod("RPC_PowerSystem_BroadcastDirectTransferBeam", BindingFlags.Static | BindingFlags.NonPublic)!;
    var beamPkg = BuildPkg(w =>
    {
      w.Write(0f); w.Write(0f); w.Write(0f);
      w.Write(5f); w.Write(0f); w.Write(0f);
      w.Write(true);
      w.Write(1f); w.Write(0f); w.Write(0f);
      w.Write(-1f); w.Write(0f); w.Write(0f);
    });
    _fakeIsDedicated = true;
    Drain((IEnumerator)directBeamRpc.Invoke(null, new object[] { 1L, beamPkg })!);
    Assert.That(_directBeamEnqueueCalls, Is.EqualTo(3));

    _fakeIsDedicated = false;
    beamPkg.SetPos(0);
    Drain((IEnumerator)directBeamRpc.Invoke(null, new object[] { 1L, beamPkg })!);
    Assert.That(_directBeamEnqueueCalls, Is.EqualTo(4));

    if (PowerTransferVisualPool.Instance != null)
    {
      UnityEngine.Object.DestroyImmediate(PowerTransferVisualPool.Instance.gameObject);
    }
  }
}
