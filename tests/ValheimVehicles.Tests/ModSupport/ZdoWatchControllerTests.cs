using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Services;
using Zolantris.ModUtils.Debug;

namespace ValheimVehicles.Tests.ModSupport;

[TestFixture]
[NonParallelizable]
public class ZdoWatchControllerTests
{
  private static Harmony? _cctorGuard;
  private static readonly FieldInfo? NetworkManagerInstanceField =
    typeof(NetworkManager).GetField("_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly FieldInfo RpcSingleField =
    typeof(ZdoWatchController).GetField("RPC_RequestPersistentIdInstance", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RpcAllField =
    typeof(ZdoWatchController).GetField("RPC_RequestAllPersistentIdInstance", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PendingExpiryField =
    typeof(ZdoWatchController).GetField("_pendingQueryExpiryUtcTicks", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo TimersField =
    typeof(ZdoWatchController).GetField("_timers", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo RequestSingleServerReceiveMethod =
    typeof(ZdoWatchController).GetMethod("RequestPersistentIdRPCServerReceive", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo RequestAllServerReceiveMethod =
    typeof(ZdoWatchController).GetMethod("RequestAllPersistentIdsRPCServerReceive", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly PropertyInfo ZdoSaveCloneProp =
    typeof(ZDO).GetProperty("SaveClone", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly MethodInfo ZPackageWriteIntMethod =
    AccessTools.Method(typeof(ZPackage), "Write", new[] { typeof(int) })!;
  private static readonly MethodInfo SyncToPeerMethod =
    typeof(ZdoWatchController).GetMethod(nameof(ZdoWatchController.SyncToPeer), BindingFlags.Instance | BindingFlags.Public)!;
  private static readonly Type ZdoPeerType =
    AccessTools.Inner(typeof(ZDOMan), "ZDOPeer")!;
  private static readonly MethodInfo DeregisterMethod =
    typeof(ZdoWatchController).GetMethod("HandleDeregisterPersistentId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static bool _fakeIsServer;
  private static bool _fakeIsDedicated;
  private static long _fakeServerPeerId = 999L;
  private static NetworkManager? _fakeNetworkManager;
  private static readonly Dictionary<string, NetworkManager.CoroutineHandler?> RegisteredServerHandlers = new();
  private static readonly Dictionary<string, CustomRPC> RegisteredRpcs = new();
  private static readonly List<(CustomRPC Rpc, long TargetPeer, byte[] Payload)> SentPackages = new();
  private static readonly Dictionary<ZDOID, ZDO> FakeZdos = new();
  private static readonly Dictionary<long, object> FakePeers = new();
  private static readonly Dictionary<object, List<ZDOID>> PeerForceSentZdos = new();
  private static readonly Dictionary<ZDO, ZNetView> FakeSceneInstances = new();
  private static readonly Dictionary<(ZDO Zdo, int Hash), int> FakeZdoInts = new();
  private static readonly List<ZDO> CreatedFakeZdos = new();

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private GameObject _hostGo = null!;
  private ZdoWatchController _controller = null!;

  private object? _prevNetworkManager;
  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevZRouted;
  private object? _prevZNetScene;
  private ZdoWatchController? _prevControllerInstance;
  private Action<ZDO>? _prevOnDeserialize;
  private Action<ZDO>? _prevOnLoad;
  private Action<ZDO>? _prevOnReset;
  private Func<float> _prevDeltaTimeProvider = null!;

  private static bool Skip() => false;

  private static bool GetNullSourceModMetadata(ref object? __result)
  {
    __result = null;
    return false;
  }

  private static bool GetNetworkManager(ref NetworkManager? __result)
  {
    __result = _fakeNetworkManager;
    return false;
  }

  private static bool AddRpcPrefix(string __0, NetworkManager.CoroutineHandler __1, NetworkManager.CoroutineHandler __2, ref CustomRPC __result)
  {
    var rpc = (CustomRPC)RuntimeHelpers.GetUninitializedObject(typeof(CustomRPC));
    RegisteredServerHandlers[__0] = __1;
    RegisteredRpcs[__0] = rpc;
    __result = rpc;
    return false;
  }

  private static bool AddRpc4Prefix(string __1, NetworkManager.CoroutineHandler __2, NetworkManager.CoroutineHandler __3, ref CustomRPC __result)
  {
    var rpc = (CustomRPC)RuntimeHelpers.GetUninitializedObject(typeof(CustomRPC));
    RegisteredServerHandlers[__1] = __2;
    RegisteredRpcs[__1] = rpc;
    __result = rpc;
    return false;
  }

  private static bool SendPackagePrefix(CustomRPC __instance, long __0, ZPackage __1)
  {
    SentPackages.Add((__instance, __0, __1 != null ? __1.GetArray() : Array.Empty<byte>()));
    return false;
  }

  private static bool IsServerPrefix(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool IsDedicatedPrefix(ref bool __result) { __result = _fakeIsDedicated; return false; }
  private static bool GetServerPeerIdPrefix(ref long __result) { __result = _fakeServerPeerId; return false; }

  private static bool GetZdoPrefix(ZDOID __0, ref ZDO? __result)
  {
    FakeZdos.TryGetValue(__0, out __result);
    return false;
  }

  private static bool GetPeerPrefix(long __0, ref object? __result)
  {
    FakePeers.TryGetValue(__0, out __result);
    return false;
  }

  private static bool ForceSendZdoPrefix(object __instance, ZDOID __0)
  {
    if (!PeerForceSentZdos.TryGetValue(__instance, out var list))
    {
      list = new List<ZDOID>();
      PeerForceSentZdos[__instance] = list;
    }
    list.Add(__0);
    return false;
  }

  private static bool FindInstancePrefix(ZDO __0, ref ZNetView? __result)
  {
    if (__0 != null && FakeSceneInstances.TryGetValue(__0, out var view))
    {
      __result = view;
    }
    else
    {
      __result = null;
    }
    return false;
  }

  private static bool ZdoGetIntPrefix(ZDO __instance, int __0, int __1, ref int __result)
  {
    if (FakeZdoInts.TryGetValue((__instance, __0), out var value))
    {
      __result = value;
      return false;
    }

    __result = __instance != null && __instance.m_uid != ZDOID.None
      ? ZDOExtraData.GetInt(__instance.m_uid, __0, __1)
      : __1;
    return false;
  }

  private static bool ZdoSetIntPrefix(ZDO __instance, int __0, int __1, bool __2)
  {
    FakeZdoInts[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None)
    {
      ZDOExtraData.Set(__instance.m_uid, __0, __1);
    }
    return false;
  }

  private static void ReleaseCreatedFakeZdos()
  {
    foreach (var zdo in CreatedFakeZdos)
    {
      if (zdo != null && zdo.m_uid != ZDOID.None)
      {
        ZDOExtraData.Release(zdo, zdo.m_uid);
      }
    }
    CreatedFakeZdos.Clear();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(ZdoWatchControllerTests), prefixName) { priority = Priority.First });
  }

  private static ZDO CreateFakeZdo(ZDOID uid, int persistentId = 0, bool saveClone = false)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdoSaveCloneProp.SetValue(zdo, saveClone);
    CreatedFakeZdos.Add(zdo);
    if (uid != ZDOID.None)
    {
      if (persistentId != 0)
      {
        ZDOExtraData.Set(uid, ZdoVarController.PersistentUidHash, persistentId);
      }
      else
      {
        ZDOExtraData.Release(zdo, uid);
      }
    }
    if (persistentId != 0)
    {
      FakeZdoInts[(zdo, ZdoVarController.PersistentUidHash)] = persistentId;
    }
    return zdo;
  }

  private static object CreateFakePeer()
  {
    return RuntimeHelpers.GetUninitializedObject(ZdoPeerType);
  }

  private static void DrainCoroutine(IEnumerator routine, Action<int>? onStep = null, int maxSteps = 20)
  {
    var stack = new Stack<IEnumerator>();
    stack.Push(routine);
    var step = 0;
    while (stack.Count > 0 && step < maxSteps)
    {
      var current = stack.Peek();
      if (!current.MoveNext())
      {
        stack.Pop();
        continue;
      }
      onStep?.Invoke(step);
      step++;
      if (current.Current is IEnumerator nested)
      {
        stack.Push(nested);
      }
    }
  }

  [OneTimeSetUp]
  public void GuardJotunnNetworkStaticCtors()
  {
    if (_cctorGuard != null) return;
    _cctorGuard = new Harmony("com.valheimvehicles.tests.networkmanager.cctor.guard");
    var skip = new HarmonyMethod(typeof(ZdoWatchControllerTests), nameof(Skip));
    TryGuardPatch(typeof(NetworkManager).TypeInitializer, skip);
    TryGuardPatch(typeof(CustomRPC).TypeInitializer, skip);
  }

  private static void TryGuardPatch(MethodBase? target, HarmonyMethod prefix)
  {
    if (target == null) return;
    try { _cctorGuard!.Patch(target, prefix: prefix); }
    catch { /* already initialized or patched */ }
  }

  [SetUp]
  public void SetUp()
  {
    GuardJotunnNetworkStaticCtors();
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.zdowatchcontroller.{Guid.NewGuid():N}");

    _prevNetworkManager = NetworkManagerInstanceField?.GetValue(null);
    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevZRouted = ZRoutedInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevControllerInstance = ZdoWatchController.Instance;
    _prevOnDeserialize = ZdoWatchController.OnDeserialize;
    _prevOnLoad = ZdoWatchController.OnLoad;
    _prevOnReset = ZdoWatchController.OnReset;
    _prevDeltaTimeProvider = DebugSafeTimer.DeltaTimeProvider;

    _fakeIsServer = true;
    _fakeIsDedicated = false;
    _fakeServerPeerId = 999L;
    RegisteredServerHandlers.Clear();
    RegisteredRpcs.Clear();
    SentPackages.Clear();
    FakeZdos.Clear();
    FakePeers.Clear();
    PeerForceSentZdos.Clear();
    FakeSceneInstances.Clear();
    FakeZdoInts.Clear();
    ReleaseCreatedFakeZdos();

    _fakeNetworkManager = (NetworkManager)RuntimeHelpers.GetUninitializedObject(typeof(NetworkManager));
    NetworkManagerInstanceField?.SetValue(null, _fakeNetworkManager);

    ZNetInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
    ZdoManInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan)));
    ZRoutedInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc)));
    ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));

    PatchPrefix(AccessTools.PropertyGetter(typeof(NetworkManager), nameof(NetworkManager.Instance)), nameof(GetNetworkManager));
    var getSourceMeta = AccessTools.Method(typeof(Jotunn.Utils.BepInExUtils), "GetSourceModMetadata");
    if (getSourceMeta != null)
    {
      _harmony.Patch(getSourceMeta, prefix: new HarmonyMethod(typeof(ZdoWatchControllerTests), nameof(GetNullSourceModMetadata)) { priority = Priority.First });
    }
    var addRpc3 = typeof(NetworkManager).GetMethods(BindingFlags.Instance | BindingFlags.Public)
      .First(m => m.Name == nameof(NetworkManager.AddRPC) && m.GetParameters().Length == 3 &&
                  m.GetParameters()[0].ParameterType == typeof(string) &&
                  m.GetParameters()[1].ParameterType == typeof(NetworkManager.CoroutineHandler));
    _harmony.Patch(addRpc3, prefix: new HarmonyMethod(typeof(ZdoWatchControllerTests), nameof(AddRpcPrefix)) { priority = Priority.First });
    var addRpc4 = typeof(NetworkManager).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      .FirstOrDefault(m => m.Name == nameof(NetworkManager.AddRPC) && m.GetParameters().Length == 4 &&
                           m.GetParameters()[1].ParameterType == typeof(string) &&
                           m.GetParameters()[2].ParameterType == typeof(NetworkManager.CoroutineHandler));
    if (addRpc4 != null)
    {
      _harmony.Patch(addRpc4, prefix: new HarmonyMethod(typeof(ZdoWatchControllerTests), nameof(AddRpc4Prefix)) { priority = Priority.First });
    }
    PatchPrefix(
      AccessTools.Method(typeof(CustomRPC), nameof(CustomRPC.SendPackage), new[] { typeof(long), typeof(ZPackage) }),
      nameof(SendPackagePrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(IsServerPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)), nameof(IsDedicatedPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"), nameof(GetServerPeerIdPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }), nameof(GetZdoPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), "GetPeer", new[] { typeof(long) }), nameof(GetPeerPrefix));
    PatchPrefix(AccessTools.Method(ZdoPeerType, "ForceSendZDO", new[] { typeof(ZDOID) }), nameof(ForceSendZdoPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }), nameof(FindInstancePrefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }), nameof(ZdoGetIntPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int), typeof(bool) }), nameof(ZdoSetIntPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));

    ZdoWatchController.OnDeserialize = null;
    ZdoWatchController.OnLoad = null;
    ZdoWatchController.OnReset = null;

    _hostGo = new GameObject("ZdoWatchControllerHost");
    _controller = _hostGo.AddComponent<ZdoWatchController>();
    ZdoWatchController.Instance = _controller;
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    NetworkManagerInstanceField?.SetValue(null, _prevNetworkManager);
    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZRoutedInstanceField.SetValue(null, _prevZRouted);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoWatchController.Instance = _prevControllerInstance!;
    ZdoWatchController.OnDeserialize = _prevOnDeserialize;
    ZdoWatchController.OnLoad = _prevOnLoad;
    ZdoWatchController.OnReset = _prevOnReset;
    DebugSafeTimer.DeltaTimeProvider = _prevDeltaTimeProvider;

    RegisteredServerHandlers.Clear();
    RegisteredRpcs.Clear();
    SentPackages.Clear();
    FakeZdos.Clear();
    FakePeers.Clear();
    PeerForceSentZdos.Clear();
    FakeSceneInstances.Clear();
    FakeZdoInts.Clear();
    ReleaseCreatedFakeZdos();
    _fakeNetworkManager = null;

    _unity.Dispose();
  }

  [Test]
  public void Awake_RegistersBothServerRpcs()
  {
    _controller.Awake();

    Assert.Multiple(() =>
    {
      Assert.That(RegisteredRpcs.ContainsKey(ZdoWatchController.RPC_RequestPersistentId_Name), Is.True);
      Assert.That(RegisteredRpcs.ContainsKey(ZdoWatchController.RPC_RequestAllPersistentIds_Name), Is.True);
      Assert.That(RpcSingleField.GetValue(_controller), Is.SameAs(RegisteredRpcs[ZdoWatchController.RPC_RequestPersistentId_Name]));
      Assert.That(RpcAllField.GetValue(_controller), Is.SameAs(RegisteredRpcs[ZdoWatchController.RPC_RequestAllPersistentIds_Name]));
    });
  }

  [Test]
  public void GetAllZdoIdGuids_ReturnsIsolatedSnapshot_AndGetAllServerZdoIds_SerializesAll()
  {
    var id1 = new ZDOID(1, 10);
    var id2 = new ZDOID(2, 20);
    _controller.HandleRegisterPersistentId(CreateFakeZdo(id1, 101));
    _controller.HandleRegisterPersistentId(CreateFakeZdo(id2, 202));

    var snapshot = _controller.GetAllZdoIdGuids();
    snapshot.Clear();

    Assert.That(_controller.GetAllZdoIdGuids(), Has.Count.EqualTo(2));

    var pkg = _controller.GetAllServerZdoIds();
    pkg.SetPos(0);
    var read = new List<ZDOID> { pkg.ReadZDOID(), pkg.ReadZDOID() };
    Assert.That(read, Is.EquivalentTo(new[] { id1, id2 }));
  }

  [Test]
  public void Update_AdvancesActiveTimers()
  {
    var timers = (List<DebugSafeTimer>)TimersField.GetValue(_controller)!;
    var timer = DebugSafeTimer.StartNew(timers);
    DebugSafeTimer.DeltaTimeProvider = () => 0.125f;

    _controller.Update();

    Assert.That(timer.ElapsedMilliseconds, Is.EqualTo(125f).Within(0.01f));
  }

  [Test]
  public void SyncToPeer_RespectsZdoManServerPeerAndLiveness()
  {
    var liveId = new ZDOID(1, 1);
    var deadId = new ZDOID(1, 2);
    var mismatchedId = new ZDOID(1, 3);
    FakeZdos[liveId] = CreateFakeZdo(liveId, 11);
    FakeZdos[mismatchedId] = CreateFakeZdo(new ZDOID(9, 9), 13);

    _controller.HandleRegisterPersistentId(CreateFakeZdo(liveId, 11));
    _controller.HandleRegisterPersistentId(CreateFakeZdo(deadId, 12));
    _controller.HandleRegisterPersistentId(CreateFakeZdo(mismatchedId, 13));

    var peer = CreateFakePeer();

    // ZDOMan null -> no-op
    var savedMan = ZdoManInstanceField.GetValue(null);
    ZdoManInstanceField.SetValue(null, null);
    SyncToPeerMethod.Invoke(_controller, new[] { peer });
    Assert.That(PeerForceSentZdos, Is.Empty);
    ZdoManInstanceField.SetValue(null, savedMan);

    // Non-server -> no-op
    _fakeIsServer = false;
    SyncToPeerMethod.Invoke(_controller, new[] { peer });
    Assert.That(PeerForceSentZdos, Is.Empty);

    // Null peer -> no-op
    _fakeIsServer = true;
    SyncToPeerMethod.Invoke(_controller, new object?[] { null });
    Assert.That(PeerForceSentZdos, Is.Empty);

    // Server + valid peer -> sends only live matching ZDOID
    SyncToPeerMethod.Invoke(_controller, new[] { peer });
    Assert.That(PeerForceSentZdos[peer], Is.EquivalentTo(new[] { liveId }));
  }

  [Test]
  public void RpcServerReceiveCoroutines_HandleMissingAndValidRequests()
  {
    var liveId = new ZDOID(5, 50);
    FakeZdos[liveId] = CreateFakeZdo(liveId, 505);
    _controller.HandleRegisterPersistentId(CreateFakeZdo(liveId, 505));
    var peer = CreateFakePeer();
    FakePeers[42L] = peer;

    // Null ZDOMan -> early exit
    var savedMan = ZdoManInstanceField.GetValue(null);
    ZdoManInstanceField.SetValue(null, null);
    DrainCoroutine((IEnumerator)RequestSingleServerReceiveMethod.Invoke(_controller, new object?[] { 42L, new ZPackage() })!);
    Assert.That(PeerForceSentZdos, Is.Empty);
    ZdoManInstanceField.SetValue(null, savedMan);

    // Null package -> early exit
    DrainCoroutine((IEnumerator)RequestSingleServerReceiveMethod.Invoke(_controller, new object?[] { 42L, null })!);
    Assert.That(PeerForceSentZdos, Is.Empty);

    // Valid single request
    var singlePkg = new ZPackage();
    ZPackageWriteIntMethod.Invoke(singlePkg, new object[] { 505 });
    singlePkg.SetPos(0);
    DrainCoroutine((IEnumerator)RequestSingleServerReceiveMethod.Invoke(_controller, new object?[] { 42L, singlePkg })!);
    Assert.That(PeerForceSentZdos[peer], Is.EqualTo(new[] { liveId }));

    // Unknown id -> nothing extra sent
    var missingPkg = new ZPackage();
    ZPackageWriteIntMethod.Invoke(missingPkg, new object[] { 999 });
    missingPkg.SetPos(0);
    DrainCoroutine((IEnumerator)RequestSingleServerReceiveMethod.Invoke(_controller, new object?[] { 42L, missingPkg })!);
    Assert.That(PeerForceSentZdos[peer], Has.Count.EqualTo(1));

    // All-persistent-ids RPC receive delegates to SyncToPeer
    DrainCoroutine((IEnumerator)RequestAllServerReceiveMethod.Invoke(_controller, new object?[] { 42L, new ZPackage() })!);
    Assert.That(PeerForceSentZdos[peer], Has.Count.EqualTo(2));
  }

  [Test]
  public void RequestZdoFromServer_And_RequestAllPersistentZdosFromServer_CoverGuardsAndSends()
  {
    // Without Awake RPCs -> RPC instances null -> false
    var savedReqSingle = RpcSingleField.GetValue(_controller);
    RpcSingleField.SetValue(_controller, null);
    Assert.That(_controller.RequestZdoFromServer(12), Is.False);
    RpcSingleField.SetValue(_controller, savedReqSingle);

    _controller.Awake();

    // Null ZNet -> false
    var savedZNet = ZNetInstanceField.GetValue(null);
    ZNetInstanceField.SetValue(null, null);
    Assert.That(_controller.RequestZdoFromServer(12), Is.False);
    ZNetInstanceField.SetValue(null, savedZNet);

    // Null ZRoutedRpc -> false
    var savedRouted = ZRoutedInstanceField.GetValue(null);
    ZRoutedInstanceField.SetValue(null, null);
    Assert.That(_controller.RequestZdoFromServer(12), Is.False);
    ZRoutedInstanceField.SetValue(null, savedRouted);

    // Dedicated server -> both return false
    _fakeIsServer = true;
    _fakeIsDedicated = true;
    Assert.Multiple(() =>
    {
      Assert.That(_controller.RequestZdoFromServer(12), Is.False);
      Assert.That(_controller.RequestAllPersistentZdosFromServer(), Is.False);
      Assert.That(SentPackages, Is.Empty);
    });

    // Client -> both send packages to server peer id
    _fakeIsServer = false;
    _fakeIsDedicated = false;
    _fakeServerPeerId = 777L;

    Assert.Multiple(() =>
    {
      Assert.That(_controller.RequestZdoFromServer(55), Is.True);
      Assert.That(_controller.RequestAllPersistentZdosFromServer(), Is.True);
      Assert.That(SentPackages, Has.Count.EqualTo(2));
    });

    var singlePkg = new ZPackage(SentPackages[0].Payload);
    Assert.Multiple(() =>
    {
      Assert.That(SentPackages[0].Rpc, Is.SameAs(RegisteredRpcs[ZdoWatchController.RPC_RequestPersistentId_Name]));
      Assert.That(SentPackages[0].TargetPeer, Is.EqualTo(777L));
      Assert.That(singlePkg.ReadInt(), Is.EqualTo(55));
      Assert.That(SentPackages[1].Rpc, Is.SameAs(RegisteredRpcs[ZdoWatchController.RPC_RequestAllPersistentIds_Name]));
      Assert.That(SentPackages[1].TargetPeer, Is.EqualTo(777L));
    });
  }

  [Test]
  public void GetZdoFromServerAsync_HandlesNullZNet_Dedicated_AndAlreadyLocal()
  {
    var zdoId = new ZDOID(3, 30);
    var localZdo = CreateFakeZdo(zdoId, 303);
    FakeZdos[zdoId] = localZdo;
    _controller.HandleRegisterPersistentId(localZdo);

    ZDO? result = null;

    // Null ZNet -> returns local lookup directly
    var savedZNet = ZNetInstanceField.GetValue(null);
    ZNetInstanceField.SetValue(null, null);
    DrainCoroutine(_controller.GetZdoFromServerAsync(303, z => result = z));
    Assert.That(result, Is.SameAs(localZdo));
    ZNetInstanceField.SetValue(null, savedZNet);

    // Dedicated server -> returns local lookup without RPC
    _fakeIsServer = true;
    _fakeIsDedicated = true;
    result = null;
    DrainCoroutine(_controller.GetZdoFromServerAsync(303, z => result = z));
    Assert.That(result, Is.SameAs(localZdo));

    // Non-dedicated already local -> returns local ZDO without RPC
    _fakeIsServer = false;
    _fakeIsDedicated = false;
    result = null;
    DrainCoroutine(_controller.GetZdoFromServerAsync(303, z => result = z));
    Assert.Multiple(() =>
    {
      Assert.That(result, Is.SameAs(localZdo));
      Assert.That(SentPackages, Is.Empty);
    });
  }

  [Test]
  public void GetZdoFromServerAsync_PendingDedupe_ExpiredEntry_AndFailedRequest()
  {
    _fakeIsServer = false;
    _fakeIsDedicated = false;

    var expiryDict = (Dictionary<int, long>)PendingExpiryField.GetValue(_controller)!;
    var zdoId = new ZDOID(4, 40);
    var arrivedZdo = CreateFakeZdo(zdoId, 404);

    // Active pending entry -> does not send another request and does not remove owner's entry
    _controller.PendingPersistentIdQueries[404] = null;
    expiryDict[404] = DateTime.UtcNow.Ticks + TimeSpan.FromSeconds(10).Ticks;

    ZDO? dedupeResult = null;
    DrainCoroutine(_controller.GetZdoFromServerAsync(404, z => dedupeResult = z, timeoutInMs: 100), onStep: step =>
    {
      if (step == 0)
      {
        FakeZdos[zdoId] = arrivedZdo;
        _controller.HandleRegisterPersistentId(arrivedZdo);
      }
    });

    Assert.Multiple(() =>
    {
      Assert.That(dedupeResult, Is.SameAs(arrivedZdo));
      Assert.That(SentPackages, Is.Empty);
      Assert.That(_controller.PendingPersistentIdQueries.ContainsKey(404), Is.True);
    });

    // Expired pending entry + RPC unavailable -> clears stale entry, fails request, removes pending, completes null
    _controller.Reset();
    RpcSingleField.SetValue(_controller, null);
    _controller.PendingPersistentIdQueries[505] = null;
    expiryDict[505] = DateTime.UtcNow.Ticks - TimeSpan.FromSeconds(1).Ticks;

    ZDO? failResult = CreateFakeZdo(new ZDOID(1, 1));
    DrainCoroutine(_controller.GetZdoFromServerAsync(505, z => failResult = z, timeoutInMs: 0));

    Assert.Multiple(() =>
    {
      Assert.That(failResult, Is.Null);
      Assert.That(_controller.PendingPersistentIdQueries, Is.Empty);
      Assert.That(expiryDict, Is.Empty);
    });
  }

  [Test]
  public void GetZdoFromServerAsync_RetriesOnceAndTimesOut_AndHandlesFoundInvalid()
  {
    _controller.Awake();
    _fakeIsServer = false;
    _fakeIsDedicated = false;

    DebugSafeTimer.DeltaTimeProvider = () => 0.06f; // 60ms per Update
    ZDO? timedOut = CreateFakeZdo(new ZDOID(1, 1));
    DrainCoroutine(_controller.GetZdoFromServerAsync(606, z => timedOut = z, timeoutInMs: 100), onStep: _ =>
    {
      _controller.Update();
    });

    Assert.Multiple(() =>
    {
      Assert.That(timedOut, Is.Null);
      // Initial request + 1 retry at >= 50% of 100ms
      Assert.That(SentPackages, Has.Count.EqualTo(2));
      Assert.That(_controller.PendingPersistentIdQueries, Is.Empty);
    });

    // FoundInvalid: registered in _registry but not live in ZDOMan -> exits with null
    SentPackages.Clear();
    var ghostId = new ZDOID(7, 70);
    ZDO? invalidResult = CreateFakeZdo(new ZDOID(1, 1));
    DrainCoroutine(_controller.GetZdoFromServerAsync(707, z => invalidResult = z, timeoutInMs: 200), onStep: step =>
    {
      if (step == 0)
      {
        _controller.HandleRegisterPersistentId(CreateFakeZdo(ghostId, 707));
      }
    });

    Assert.Multiple(() =>
    {
      Assert.That(invalidResult, Is.Null);
      Assert.That(SentPackages, Has.Count.EqualTo(1));
      Assert.That(_controller.PendingPersistentIdQueries, Is.Empty);
    });
  }

  [Test]
  public void GetOrCreatePersistentID_And_Reset_ManageRegistryAndZdo()
  {
    Assert.That(_controller.GetOrCreatePersistentID(null), Is.EqualTo(0));
    Assert.That(_controller.GetOrCreatePersistentID(CreateFakeZdo(ZDOID.None)), Is.EqualTo(0));

    var existingZdo = CreateFakeZdo(new ZDOID(1, 2), persistentId: 42);
    Assert.That(_controller.GetOrCreatePersistentID(existingZdo), Is.EqualTo(42));

    var newZdo = CreateFakeZdo(new ZDOID(2, 3));
    var allocated = _controller.GetOrCreatePersistentID(newZdo);
    Assert.Multiple(() =>
    {
      Assert.That(allocated, Is.Not.EqualTo(0));
      Assert.That(ZdoWatchController.GetPersistentID(newZdo, out var stored), Is.True);
      Assert.That(stored, Is.EqualTo(allocated));
    });

    _controller.PendingPersistentIdQueries[allocated] = newZdo;
    ((Dictionary<int, long>)PendingExpiryField.GetValue(_controller)!)[allocated] = 12345L;

    _controller.Reset();

    Assert.Multiple(() =>
    {
      Assert.That(_controller.GetAllZdoIdGuids(), Is.Empty);
      Assert.That(_controller.PendingPersistentIdQueries, Is.Empty);
      Assert.That((Dictionary<int, long>)PendingExpiryField.GetValue(_controller)!, Is.Empty);
    });
  }

  [Test]
  public void Deserialize_Load_Reset_And_Deregister_RespectSaveCloneAndCallbackErrors()
  {
    var zdoA = CreateFakeZdo(new ZDOID(10, 1), persistentId: 1001);
    var zdoB = CreateFakeZdo(new ZDOID(10, 2), persistentId: 1002);
    var zdoZero = CreateFakeZdo(new ZDOID(10, 3), persistentId: 0);
    var zdoClone = CreateFakeZdo(new ZDOID(10, 1), persistentId: 1001, saveClone: true);

    var events = new List<string>();
    ZdoWatchController.OnDeserialize = _ => { events.Add("deser"); throw new InvalidOperationException("boom deser"); };
    ZdoWatchController.OnLoad = _ => { events.Add("load"); throw new InvalidOperationException("boom load"); };
    ZdoWatchController.OnReset = _ => { events.Add("reset"); throw new InvalidOperationException("boom reset"); };

    Assert.DoesNotThrow(() => _controller.Deserialize(zdoA));
    Assert.DoesNotThrow(() => _controller.Load(zdoB));
    Assert.That(_controller.GetAllZdoIdGuids(), Has.Count.EqualTo(2));

    // Zero id register/deregister are ignored safely
    _controller.HandleRegisterPersistentId(zdoZero);
    DeregisterMethod.Invoke(_controller, new object[] { zdoZero });
    Assert.That(_controller.GetAllZdoIdGuids(), Has.Count.EqualTo(2));

    // SaveClone reset must NOT deregister or invoke OnReset
    _controller.Reset(zdoClone);
    Assert.Multiple(() =>
    {
      Assert.That(_controller.GetAllZdoIdGuids().ContainsKey(1001), Is.True);
      Assert.That(events, Is.EqualTo(new[] { "deser", "load" }));
    });

    // Deregistering with wrong m_uid keeps original entry
    var imposter = CreateFakeZdo(new ZDOID(99, 99), persistentId: 1001);
    DeregisterMethod.Invoke(_controller, new object[] { imposter });
    Assert.That(_controller.GetAllZdoIdGuids().ContainsKey(1001), Is.True);

    // Non-clone reset deregisters and invokes OnReset (swallowing exception)
    Assert.DoesNotThrow(() => _controller.Reset(zdoA));
    Assert.Multiple(() =>
    {
      Assert.That(_controller.GetAllZdoIdGuids().ContainsKey(1001), Is.False);
      Assert.That(events, Is.EqualTo(new[] { "deser", "load", "reset" }));
    });
  }

  [Test]
  public void GetZdo_GetInstance_And_GetGameObject_ResolveLiveSceneObjects()
  {
    var zdoId = new ZDOID(8, 80);
    var zdo = CreateFakeZdo(zdoId, 808);
    FakeZdos[zdoId] = zdo;
    _controller.HandleRegisterPersistentId(zdo);

    // Null ZDOMan -> null
    var savedMan = ZdoManInstanceField.GetValue(null);
    ZdoManInstanceField.SetValue(null, null);
    Assert.That(_controller.GetZdo(808), Is.Null);
    ZdoManInstanceField.SetValue(null, savedMan);

    // Unknown id -> null across all three accessors
    Assert.Multiple(() =>
    {
      Assert.That(_controller.GetZdo(9999), Is.Null);
      Assert.That(_controller.GetInstance(9999), Is.Null);
      Assert.That(_controller.GetGameObject(9999), Is.Null);
    });

    // Known ZDO with no scene instance -> null
    Assert.Multiple(() =>
    {
      Assert.That(_controller.GetZdo(808), Is.SameAs(zdo));
      Assert.That(_controller.GetInstance(808), Is.Null);
      Assert.That(_controller.GetGameObject(808), Is.Null);
    });

    // Known ZDO with scene ZNetView -> returns instance and GameObject
    var go = new GameObject("TrackedPrefab");
    var nview = go.AddComponent<ZNetView>();
    FakeSceneInstances[zdo] = nview;

    Assert.Multiple(() =>
    {
      Assert.That(_controller.GetInstance(808), Is.SameAs(nview));
      Assert.That(_controller.GetGameObject(808), Is.SameAs(go));
    });
  }
}
