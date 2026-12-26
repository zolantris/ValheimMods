using PowerSystem.Config;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using PowerSystem.Integrations;
using PowerSystem.Services;
using ValheimVehicles.Interfaces;
using ValheimVehicles.RPC;
using PowerSystem.Compute;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
[NonParallelizable]
public class PowerRpcAndRegistryTests
{
  private sealed class DummyLogicComponent : MonoBehaviour
  {
  }

  private sealed class TestPowerEntity : PowerNetworkDataEntity<TestPowerEntity, DummyLogicComponent, PowerStorageData>
  {
    public bool RegisterDefaultCalled;
    public TestPowerEntity Self => Component;
    public PowerSafeRpcHandler Handler => RpcHandler;

    protected override void RegisterDefaultRPCs()
    {
      RegisterDefaultCalled = true;
    }

    public void RunStart() => Start();
    public void RunOnDestroy() => OnDestroy();
  }

  private sealed class FakeConfigSubscriber : IPrefabSyncRPCSubscribeActions
  {
    public ZDO? LastZdo;
    public string[]? LastKeys;

    public void Load(ZDO zdo, string[]? filterKeys = null)
    {
      LastZdo = zdo;
      LastKeys = filterKeys;
    }

    public void Save(ZDO zdo, string[]? filterKeys = null)
    {
    }
  }

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetPeersField =
    typeof(ZNet).GetField("m_peers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManObjectsByIdField =
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewFunctionsField =
    typeof(ZNetView).GetField("m_functions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RpcLastRoutedField =
    typeof(RPCManager).GetField("_lastRoutedRpcInstance", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RegistryTypeBatchesField =
    typeof(PowerSystemRegistry).GetField("_typeBatches", BindingFlags.Static | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevRouted;
  private object? _prevPlayer;
  private bool _prevRpcHasReg;
  private object? _prevRpcLastRouted;
  private Dictionary<string, RPCEntity> _prevRpcEntities = null!;
  private HashSet<string> _prevRpcNames = null!;
  private Dictionary<int, string> _prevRpcHashes = null!;
  private Dictionary<ZDO, IPrefabSyncRPCSubscribeActions> _prevPrefabSubs = null!;
  private float _prevMaxWait;
  private string _tempCfgPath = string.Empty;

  private static bool _fakeIsServer = true;
  private static bool _fakeIsLocal = true;
  private static bool _fakeNvValid = true;
  private static bool _fakeZdoValid = true;
  private static readonly Dictionary<ZDOID, ZDO> FakeZdosById = new();
  private static readonly Dictionary<ZDO, Vector3> FakeZdoPositions = new();
  private static readonly Dictionary<ZDO, int> FakeZdoPrefabs = new();
  private static readonly List<string> RegisteredPeerRpcs = new();
  private static int InvokedRpcCount;
  private static int UnregisteredRpcCount;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _harmony = new Harmony($"test.power-rpc-and-registry.{Guid.NewGuid():N}");

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevRouted = ZRoutedInstanceField.GetValue(null);
    _prevPlayer = PlayerLocalField.GetValue(null);
    _prevRpcHasReg = RPCManager.HasRegistered;
    _prevRpcLastRouted = RpcLastRoutedField.GetValue(null);
    _prevRpcEntities = new Dictionary<string, RPCEntity>(RPCManager.rpcEntities);
    _prevRpcNames = new HashSet<string>(RPCManager.registeredRpcNames);
    _prevRpcHashes = new Dictionary<int, string>(RPCManager.RPCHashIdsToHashNames);
    _prevPrefabSubs = new Dictionary<ZDO, IPrefabSyncRPCSubscribeActions>(PrefabConfigRPC.ZdoToPrefabConfigListeners);
    _prevMaxWait = PowerSystemRegistry.MaxPowerSystemCoroutineWaitTime;

    _fakeIsServer = true;
    _fakeIsLocal = true;
    _fakeNvValid = true;
    _fakeZdoValid = true;
    FakeZdosById.Clear();
    FakeZdoPositions.Clear();
    FakeZdoPrefabs.Clear();
    RegisteredPeerRpcs.Clear();
    InvokedRpcCount = 0;
    UnregisteredRpcCount = 0;
    ClearPowerRegistry();
    PrefabConfigRPC.ZdoToPrefabConfigListeners.Clear();
    RPCManager.ClearModuleRegistrarsForTests();
    PowerServiceRegistry.Reset();

    if (PowerSystemConfig.PowerPylonRange == null || PowerSystemConfig.PowerMechanismRange == null)
    {
      _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_m7_{Guid.NewGuid():N}.cfg");
      var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
      PowerSystemConfig.PowerPylonRange ??= cfg.Bind("PowerSystem", "PowerPylonRange", 30f);
      PowerSystemConfig.PowerMechanismRange ??= cfg.Bind("PowerSystem", "PowerMechanismRange", 12f);
    }

    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetPeersField.SetValue(znet, new List<ZNetPeer>());
    ZNetInstanceField.SetValue(null, znet);
    if (ZNetIsServerField.IsStatic) ZNetIsServerField.SetValue(null, true);
    else ZNetIsServerField.SetValue(znet, true);

    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    ZdoManObjectsByIdField.SetValue(zdoMan, FakeZdosById);
    ZdoManInstanceField.SetValue(null, zdoMan);

    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZNet_IsServer_Prefix)));
    var znetLocalMethod = AccessTools.Method(typeof(ZNet), "IsLocalInstance");
    if (znetLocalMethod != null)
    {
      _harmony.Patch(znetLocalMethod,
        prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZNet_IsLocal_Prefix)));
    }
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZDOMan_GetZDO_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZNetView_IsValid_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Register), new[] { typeof(string), typeof(Action<long>) }),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZNetView_Register_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Unregister), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZNetView_Unregister_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZNetView_InvokeRPC_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZDO_IsValid_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZDO_GetPosition_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPrefab)),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZDO_GetPrefab_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZDO_GetInt_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZDO_GetFloat_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZDO_GetBool_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(ZDO_GetString_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.GetOwner)),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(Character_GetOwner_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZRoutedRpc), "RouteRPC"),
      prefix: new HarmonyMethod(typeof(PowerRpcAndRegistryTests), nameof(SkipPrefix)));
  }

  private static bool SkipPrefix() => false;

  private static bool Character_GetOwner_Prefix(ref long __result) { __result = 55L; return false; }

  private static void DrainRecursive(IEnumerator routine, int maxSteps = 20)
  {
    var steps = 0;
    while (steps++ < maxSteps && routine.MoveNext())
    {
      if (routine.Current is IEnumerator nested)
      {
        DrainRecursive(nested, maxSteps);
      }
    }
  }

  [TearDown]
  public void TearDown()
  {
    ClearPowerRegistry();
    PowerSystemRegistry.MaxPowerSystemCoroutineWaitTime = _prevMaxWait;
    PowerServiceRegistry.Reset();
    RPCManager.ClearModuleRegistrarsForTests();
    RPCManager.rpcEntities.Clear();
    foreach (var kv in _prevRpcEntities) RPCManager.rpcEntities[kv.Key] = kv.Value;
    RPCManager.registeredRpcNames.Clear();
    foreach (var n in _prevRpcNames) RPCManager.registeredRpcNames.Add(n);
    RPCManager.RPCHashIdsToHashNames.Clear();
    foreach (var kv in _prevRpcHashes) RPCManager.RPCHashIdsToHashNames[kv.Key] = kv.Value;
    RPCManager.HasRegistered = _prevRpcHasReg;
    RpcLastRoutedField.SetValue(null, _prevRpcLastRouted);

    PrefabConfigRPC.ZdoToPrefabConfigListeners.Clear();
    foreach (var kv in _prevPrefabSubs) PrefabConfigRPC.ZdoToPrefabConfigListeners[kv.Key] = kv.Value;

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZRoutedInstanceField.SetValue(null, _prevRouted);
    PlayerLocalField.SetValue(null, _prevPlayer);

    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      File.Delete(_tempCfgPath);
    }
  }

  private static bool ZNet_IsServer_Prefix(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool ZNet_IsLocal_Prefix(ref bool __result) { __result = _fakeIsLocal; return false; }
  private static bool ZDOMan_GetZDO_Prefix(ZDOID __0, ref ZDO? __result) { FakeZdosById.TryGetValue(__0, out __result); return false; }
  private static bool ZNetView_IsValid_Prefix(ref bool __result) { __result = _fakeNvValid; return false; }
  private static bool ZNetView_Register_Prefix(ZNetView __instance, string __0)
  {
    var dict = (IDictionary)ZNetViewFunctionsField.GetValue(__instance)!;
    dict[PowerPrefabNames.GetStableHashCode(__0)] = null!;
    RegisteredPeerRpcs.Add(__0);
    return false;
  }
  private static bool ZNetView_Unregister_Prefix(ZNetView __instance, string __0)
  {
    var dict = (IDictionary)ZNetViewFunctionsField.GetValue(__instance)!;
    dict.Remove(PowerPrefabNames.GetStableHashCode(__0));
    UnregisteredRpcCount++;
    return false;
  }
  private static bool ZNetView_InvokeRPC_Prefix() { InvokedRpcCount++; return false; }
  private static bool ZDO_IsValid_Prefix(ref bool __result) { __result = _fakeZdoValid; return false; }
  private static bool ZDO_GetPosition_Prefix(ZDO __instance, ref Vector3 __result)
  {
    __result = FakeZdoPositions.TryGetValue(__instance, out var p) ? p : Vector3.zero;
    return false;
  }
  private static bool ZDO_GetPrefab_Prefix(ZDO __instance, ref int __result)
  {
    __result = FakeZdoPrefabs.TryGetValue(__instance, out var p) ? p : 0;
    return false;
  }
  private static bool ZDO_GetInt_Prefix(int __1, ref int __result) { __result = __1; return false; }
  private static bool ZDO_GetFloat_Prefix(float __1, ref float __result) { __result = __1; return false; }
  private static bool ZDO_GetBool_Prefix(bool __1, ref bool __result) { __result = __1; return false; }
  private static bool ZDO_GetString_Prefix(string __1, ref string __result) { __result = __1; return false; }

  private static void ClearPowerRegistry()
  {
    PowerSystemRegistry._byZdoId.Clear();
    PowerSystemRegistry._byData.Clear();
    PowerSystemRegistry._storages.Clear();
    PowerSystemRegistry._sources.Clear();
    PowerSystemRegistry._conduits.Clear();
    PowerSystemRegistry._consumers.Clear();
    PowerSystemRegistry._pylons.Clear();
    ((IDictionary)RegistryTypeBatchesField.GetValue(null)!).Clear();
  }

  private static ZDO CreateZdo(uint id, int prefabHash = 0, Vector3? pos = null)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(99L, id);
    ZdoPrefabField.SetValue(zdo, prefabHash);
    FakeZdosById[zdo.m_uid] = zdo;
    FakeZdoPositions[zdo] = pos ?? Vector3.zero;
    FakeZdoPrefabs[zdo] = prefabHash;
    return zdo;
  }

  private static object CreateFunctionsDict(FieldInfo field) => Activator.CreateInstance(field.FieldType)!;

  private static readonly FieldInfo ZRoutedFunctionsField =
    typeof(ZRoutedRpc).GetField("m_functions", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private ZNetView AttachFakeNetView(GameObject go, ZDO? zdo)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    ZNetViewFunctionsField.SetValue(nv, CreateFunctionsDict(ZNetViewFunctionsField));
    _unity.Registry.RegisterComponent(go, nv);
    return nv;
  }

  [Test]
  public void RPCManager_ModuleRegistrars_And_RegisterAllRPCs_HandleLifecycle()
  {
    RPCManager.rpcEntities.Clear();
    RPCManager.registeredRpcNames.Clear();
    RPCManager.RPCHashIdsToHashNames.Clear();
    RPCManager.HasRegistered = false;
    RpcLastRoutedField.SetValue(null, null);

    var runs = 0;
    Action reg = () => runs++;
    RPCManager.RegisterModuleRegistrar(null!);
    RPCManager.RegisterModuleRegistrar(reg);
    RPCManager.RegisterModuleRegistrar(reg);
    RPCManager.RunModuleRegistrars();
    Assert.That(runs, Is.EqualTo(1));

    static IEnumerator DummyAction(long s, ZPackage p) { yield break; }
    var e1 = RPCManager.RegisterRPC("Test_M7_Rpc", DummyAction);
    var e2 = RPCManager.RegisterRPC("Test_M7_Rpc", DummyAction);
    Assert.That(e2, Is.SameAs(e1));
    Assert.That(RPCManager.RPCHashIdsToHashNames.Values, Contains.Item("Test_M7_Rpc"));

    // Deferred when ZRoutedRpc.instance is null
    ZRoutedInstanceField.SetValue(null, null);
    RPCManager.RegisterAllRPCs();
    Assert.That(RPCManager.HasRegistered, Is.False);

    // Registers cleanly with valid ZRoutedRpc
    var routed1 = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedFunctionsField.SetValue(routed1, CreateFunctionsDict(ZRoutedFunctionsField));
    ZRoutedInstanceField.SetValue(null, routed1);
    RPCManager.RegisterAllRPCs();
    Assert.That(RPCManager.HasRegistered, Is.True);
    Assert.That(RPCManager.registeredRpcNames, Contains.Item(e1.Name));

    // Re-running skips already-registered RPCs
    RPCManager.RegisterAllRPCs();
    Assert.That(RPCManager.HasRegistered, Is.True);

    // Changing ZRoutedRpc.instance clears and re-registers
    var routed2 = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedFunctionsField.SetValue(routed2, CreateFunctionsDict(ZRoutedFunctionsField));
    ZRoutedInstanceField.SetValue(null, routed2);
    RPCManager.RegisterAllRPCs();
    Assert.That(RPCManager.HasRegistered, Is.True);
    Assert.That(RPCManager.registeredRpcNames, Contains.Item(e1.Name));
  }

  [Test]
  public void PrefabConfigRPC_Subscriptions_Request_And_Receive_CoverAllBranches()
  {
    PrefabConfigRPC.RegisterAll();
    var zdo = CreateZdo(10);
    var sub = new FakeConfigSubscriber();

    PrefabConfigRPC.AddSubscription(zdo, sub);
    PrefabConfigRPC.AddSubscription(zdo, sub);
    PrefabConfigRPC.RemoveSubscription(null, sub);
    PrefabConfigRPC.ConfigLoadByKeys(zdo, new[] { "k1" });
    Assert.That(sub.LastZdo, Is.SameAs(zdo));
    Assert.That(sub.LastKeys, Is.EqualTo(new[] { "k1" }));

    PrefabConfigRPC.RemoveSubscription(zdo, sub);
    PrefabConfigRPC.ConfigLoadByKeys(zdo, new[] { "k2" });

    // Empty keys guard
    PrefabConfigRPC.Request_SyncConfigKeys(zdo, Array.Empty<string>());

    // Re-add subscriber and exercise Request_SyncConfigKeys with nearby peers
    PrefabConfigRPC.AddSubscription(zdo, sub);
    var peer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    peer.m_uid = 55L;
    peer.m_refPos = Vector3.zero;
    var znetGo = new GameObject("ZNetHost");
    _unity.Registry.RegisterComponent(znetGo, ZNet.instance);
    ZNetPeersField.SetValue(ZNet.instance, new List<ZNetPeer> { peer });

    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    var playerNv = AttachFakeNetView(new GameObject("FakePlayer"), CreateZdo(11));
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(playerNv, CreateZdo(11));
    _unity.Registry.RegisterComponent(playerNv.gameObject, player);
    PlayerLocalField.SetValue(null, player);
    _fakeIsLocal = false;

    var routed = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    typeof(ZRoutedRpc).GetField("m_server", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
      .SetValue(routed, true);
    typeof(ZRoutedRpc).GetField("m_id", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
      .SetValue(routed, 1L);
    ZRoutedFunctionsField.SetValue(routed, CreateFunctionsDict(ZRoutedFunctionsField));
    typeof(ZRoutedRpc).GetField("m_peers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
      .SetValue(routed, new List<ZNetPeer> { peer });
    ZRoutedInstanceField.SetValue(null, routed);

    // Explicit sender sends directly
    PrefabConfigRPC.Request_SyncConfigKeys(zdo, new[] { "k3" }, sender: 55L);
    // Null sender scans nearby peers using PowerServiceRegistry.Current.SimulationDistanceThreshold
    PrefabConfigRPC.Request_SyncConfigKeys(zdo, new[] { "k4" }, sender: null);

    static ZPackage MakePkg(ZDOID id, int count, params string[] keys)
    {
      using var ms = new MemoryStream();
      using (var bw = new BinaryWriter(ms))
      {
        bw.Write(id.UserID);
        bw.Write(id.ID);
        bw.Write(count);
        for (var i = 0; i < keys.Length; i++) bw.Write(keys[i]);
      }
      return new ZPackage(ms.ToArray());
    }

    // RPC_SyncConfigKeys: missing ZDO
    var missingPkg = MakePkg(new ZDOID(99L, 9999u), 1, "x");
    var r1 = PrefabConfigRPC.RPC_SyncConfigKeys(1L, missingPkg);
    while (r1.MoveNext()) { }

    // RPC_SyncConfigKeys: valid ZDO
    var validPkg = MakePkg(zdo.m_uid, 2, "a", "b");
    var r2 = PrefabConfigRPC.RPC_SyncConfigKeys(1L, validPkg);
    while (r2.MoveNext()) { }
    Assert.That(sub.LastKeys, Is.EqualTo(new[] { "a", "b" }));

    // RPC_SyncConfigKeys: truncated package hits catch block
    var badPkg = MakePkg(zdo.m_uid, 5);
    var r3 = PrefabConfigRPC.RPC_SyncConfigKeys(1L, badPkg);
    while (r3.MoveNext()) { }
  }

  [Test]
  public void PowerNetViewHelpers_SafeRpcHandler_And_PowerNetworkDataEntity_CoverAllPaths()
  {
    IPowerNetView? nullObj = null;
    Assert.That(nullObj.IsNetViewValid(out _), Is.False);
    nullObj.RunIfPowerServerOrSinglePlayer(null!);
    nullObj.RunIfPowerServerOrSinglePlayer(_ => Assert.Fail("Should not invoke"));

    var nullHandler = new PowerSafeRpcHandler(null);
    Assert.That(nullHandler.IsRegistered("x"), Is.False);
    nullHandler.Register("x", _ => { });
    nullHandler.UnregisterAll();

    // WaitForPowerZNetView null guards & timeout
    var wNull = PowerNetViewHelpers.WaitForPowerZNetView(null!, _ => { });
    while (wNull.MoveNext()) { }

    var emptyGo = new GameObject("NoNvEntity");
    var emptyEntity = emptyGo.AddComponent<TestPowerEntity>();
    var timedOut = PowerNetViewHelpers.WaitForPowerZNetView(emptyEntity, _ => Assert.Fail("Should timeout"), timeoutSeconds: 0f);
    while (timedOut.MoveNext()) { }

    // Valid entity lifecycle
    var go = new GameObject("ValidEntity");
    var zdo = CreateZdo(20);
    var nv = AttachFakeNetView(go, zdo);
    var entity = go.AddComponent<TestPowerEntity>();
    entity.EnsureInitialized();
    Assert.That(entity.Logic, Is.Not.Null);
    Assert.That(entity.Self, Is.SameAs(entity));
    Assert.That(entity.Handler.IsRegistered("missing"), Is.False);

    // Duplicate Register & UnregisterAll
    entity.Handler.Register("TestRpc", _ => { });
    entity.Handler.Register("TestRpc", _ => { });
    Assert.That(entity.Handler.IsRegistered("TestRpc"), Is.True);
    Assert.That(RegisteredPeerRpcs, Has.Count.EqualTo(1));

    // UpdateNetworkedData (server) + RPC_NotifyStateUpdated + SyncNetworkedData
    entity.Data = new PowerStorageData(zdo);
    _fakeIsServer = false;
    entity.UpdateNetworkedData();
    Assert.That(InvokedRpcCount, Is.EqualTo(0));
    _fakeIsServer = true;
    entity.UpdateNetworkedData();
    Assert.That(InvokedRpcCount, Is.EqualTo(1));

    entity.RPC_NotifyStateUpdated(1L);
    entity.SyncNetworkedData();
    _fakeNvValid = false;
    entity.RPC_NotifyStateUpdated(1L);
    entity.SyncNetworkedData();
    _fakeNvValid = true;

    // Register in PowerSystemRegistry so Start() coroutine finishes cleanly
    PowerSystemRegistry.Register(zdo, entity.Data);
    entity.RunStart();
    _unity.StepUpdate(0.1f);
    entity.RunOnDestroy();
    Assert.That(UnregisteredRpcCount, Is.GreaterThanOrEqualTo(1));
  }

  [Test]
  public void PowerSystemRegistry_AllTypesLookupsAndWaitCoroutines()
  {
    var zStorage = CreateZdo(101);
    var zSource = CreateZdo(102);
    var zConduit = CreateZdo(103);
    var zConsumer = CreateZdo(104);
    var zPylon = CreateZdo(105);

    var dStorage = new PowerStorageData(zStorage);
    var dSource = new PowerSourceData(zSource);
    var dConduit = new PowerConduitData(zConduit);
    var dConsumer = new PowerConsumerData(zConsumer);
    var dPylon = new PowerPylonData(zPylon);

    PowerSystemRegistry.Register(zStorage, dStorage);
    PowerSystemRegistry.Register(zSource, dSource);
    PowerSystemRegistry.Register(zConduit, dConduit);
    PowerSystemRegistry.Register(zConsumer, dConsumer);
    PowerSystemRegistry.Register(zPylon, dPylon);

    Assert.That(PowerSystemRegistry.GetAllStorages(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllSources(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllConduits(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllConsumers(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAll(), Has.Count.EqualTo(5));
    Assert.That(PowerSystemRegistry.GetAllZDOs(), Has.Count.EqualTo(5));
    Assert.That(PowerSystemRegistry.GetAllData(), Has.Count.EqualTo(5));

    Assert.That(PowerSystemRegistry.GetAllOfType<PowerStorageData>(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllOfType<PowerSourceData>(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllOfType<PowerConduitData>(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllOfType<PowerConsumerData>(), Has.Count.EqualTo(1));
    // Fallback batch + cache hit
    Assert.That(PowerSystemRegistry.GetAllOfType<PowerPylonData>(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllOfType<PowerPylonData>(), Has.Count.EqualTo(1));

    Assert.That(PowerSystemRegistry.ContainsZDO(null), Is.False);
    Assert.That(PowerSystemRegistry.ContainsZDO(zStorage), Is.True);
    Assert.That(PowerSystemRegistry.TryGetByZdo(null, out _), Is.False);
    Assert.That(PowerSystemRegistry.TryGetByZdo(zStorage, out var byZdo), Is.True);
    Assert.That(byZdo!.Data, Is.SameAs(dStorage));
    Assert.That(PowerSystemRegistry.TryGetByZdoid(null, out _), Is.False);
    Assert.That(PowerSystemRegistry.TryGetByZdoid(zStorage.m_uid, out _), Is.True);
    Assert.That(PowerSystemRegistry.TryGetByData(null, out _), Is.False);
    Assert.That(PowerSystemRegistry.TryGetByData(dStorage, out _), Is.True);
    Assert.That(PowerSystemRegistry.TryGetData<PowerStorageData>(null, out _), Is.False);
    Assert.That(PowerSystemRegistry.TryGetData<PowerStorageData>(zStorage, out var typed), Is.True);
    Assert.That(typed, Is.SameAs(dStorage));
    Assert.That(PowerSystemRegistry.TryGetData<PowerSourceData>(zStorage, out _), Is.False);

    // WaitForNodeData: matched + mismatched type
    var waitGo = new GameObject("WaitNodeHost");
    AttachFakeNetView(waitGo, zStorage);
    var host = waitGo.AddComponent<TestPowerEntity>();
    PowerStorageData? seen = null;
    ZNetView? seenNv = null;
    var okRoutine = PowerSystemRegistry.WaitForNodeData<PowerStorageData>(host, (d, nv) => { seen = d; seenNv = nv; });
    DrainRecursive(okRoutine);
    Assert.That(seen, Is.SameAs(dStorage));
    Assert.That(seenNv, Is.Not.Null);

    PowerSystemRegistry.MaxPowerSystemCoroutineWaitTime = 0f;
    var mismatchRoutine = PowerSystemRegistry.WaitForNodeData<PowerSourceData>(host, _ => Assert.Fail("Type mismatch"));
    DrainRecursive(mismatchRoutine);

    // Unregister guards + all 5 types
    PowerSystemRegistry.Unregister(null!);
    PowerSystemRegistry.Unregister(CreateZdo(999));
    PowerSystemRegistry.Unregister(zStorage);
    PowerSystemRegistry.Unregister(zSource);
    PowerSystemRegistry.Unregister(zConduit);
    PowerSystemRegistry.Unregister(zConsumer);
    PowerSystemRegistry.Unregister(zPylon);
    Assert.That(PowerSystemRegistry.GetAll(), Is.Empty);
  }
}
