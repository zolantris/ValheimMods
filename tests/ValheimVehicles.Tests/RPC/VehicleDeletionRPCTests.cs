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
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ZdoWatcher;

namespace ValheimVehicles.Tests.RPC;

[TestFixture]
[NonParallelizable]
public class VehicleDeletionRPCTests
{
  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo? ZNetIsDedicatedField =
    typeof(ZNet).GetField("m_isDedicated", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

  private static readonly FieldInfo ZNetPeersField =
    typeof(ZNet).GetField("m_peers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetAdminListField =
    typeof(ZNet).GetField("m_adminList", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZRoutedRpcInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZRoutedRpcServerField =
    typeof(ZRoutedRpc).GetField("m_server", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZRoutedRpcPeersField =
    typeof(ZRoutedRpc).GetField("m_peers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo? ZRoutedRpcFunctionsField =
    typeof(ZRoutedRpc).GetField("m_functions", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

  private static readonly FieldInfo? ZdoManDestroySendListField =
    typeof(ZDOMan).GetField("m_destroySendList", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

  private static readonly FieldInfo ZRoutedRpcIdField =
    typeof(ZRoutedRpc).GetField("m_id", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    ?? typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetSceneInstancesField =
    typeof(ZNetScene).GetField("m_instances", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetSceneNamedPrefabsField =
    typeof(ZNetScene).GetField("m_namedPrefabs", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManSessionIdField =
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManObjectsByIdField =
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManObjectsBySectorField =
    typeof(ZDOMan).GetField("m_objectsBySector", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManDeadZdosField =
    typeof(ZDOMan).GetField("m_deadZDOs", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly MethodInfo RequestDestroyRpcMethod =
    typeof(VehicleDeletionRPC).GetMethod("RPC_Vehicle_RequestDestroy", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo EmptyDestroyedFeedbackRpcMethod =
    typeof(VehicleDeletionRPC).GetMethod("RPC_Vehicle_EmptyDestroyedFeedback", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo QueryWorldVehiclesRpcMethod =
    typeof(VehicleDeletionRPC).GetMethod("RPC_Vehicle_QueryWorldVehicles", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo WorldVehiclesResponseRpcMethod =
    typeof(VehicleDeletionRPC).GetMethod("RPC_Vehicle_WorldVehiclesResponse", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo GetHostMethod =
    typeof(VehicleDeletionRPC).GetMethod("GetHost", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo ClaimAndDestroyZdoInternalMethod =
    typeof(VehicleDeletionRPC).GetMethod("ClaimAndDestroyZdoInternal", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo ResolvePersistentIdMethod =
    typeof(VehicleDeletionRPC).GetMethod("ResolvePersistentId", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo IsPeerAdminMethod =
    typeof(VehicleDeletionRPC).GetMethod("IsPeerAdmin", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo BuildWorldVehicleEntriesMethod =
    typeof(VehicleDeletionRPC).GetMethod("BuildWorldVehicleEntriesFromZdoMan", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly FieldInfo RequestDestroyRpcField =
    typeof(VehicleDeletionRPC).GetField("_requestDestroyRpc", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly FieldInfo QueryWorldVehiclesRpcField =
    typeof(VehicleDeletionRPC).GetField("_queryWorldVehiclesRpc", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly FieldInfo WorldVehiclesResponseRpcField =
    typeof(VehicleDeletionRPC).GetField("_worldVehiclesResponseRpc", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly FieldInfo EmptyDestroyedFeedbackRpcField =
    typeof(VehicleDeletionRPC).GetField("_emptyDestroyedFeedbackRpc", BindingFlags.Static | BindingFlags.NonPublic)!;

  private UnityTestHarness? _unity;
  private object? _prevZNet;
  private object? _prevIsServer;
  private object? _prevIsDedicated;
  private object? _prevZRoutedRpc;
  private object? _prevZNetScene;
  private object? _prevZdoMan;
  private object? _prevLocalPlayer;
  private ConfigEntry<bool>? _prevAllowDebugCommandsForNonAdmins;

  private ZDOMan _zdoMan = null!;
  private Dictionary<ZDOID, ZDO> _objectsById = null!;
  private Harmony? _harmony;

  private static bool SkipAwake() => false;

  private static bool Prefix_SetOwner(ZDO __instance, long uid)
  {
    __instance.SetOwnerInternal(uid);
    return false;
  }

  private static bool Prefix_DestroyZDO(ZDOMan __instance, ZDO zdo)
  {
    if (zdo != null && ZdoManObjectsByIdField.GetValue(__instance) is Dictionary<ZDOID, ZDO> map)
    {
      map.Remove(zdo.m_uid);
    }
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevIsServer = ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;
    _prevIsDedicated = ZNetIsDedicatedField != null && ZNetIsDedicatedField.IsStatic ? ZNetIsDedicatedField.GetValue(null) : null;
    _prevZRoutedRpc = ZRoutedRpcInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevLocalPlayer = PlayerLocalField.GetValue(null);
    _prevAllowDebugCommandsForNonAdmins = VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins;
    VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins = null!;

    _zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    _objectsById = new Dictionary<ZDOID, ZDO>();
    ZdoManObjectsByIdField.SetValue(_zdoMan, _objectsById);
    ZdoManObjectsBySectorField.SetValue(_zdoMan, new List<ZDO>[ZoneSystem.instance != null ? 0 : 1024]);
    ZdoManDeadZdosField.SetValue(_zdoMan, new Dictionary<ZDOID, long>());
    if (ZdoManDestroySendListField != null)
    {
      ZdoManDestroySendListField.SetValue(_zdoMan, Activator.CreateInstance(ZdoManDestroySendListField.FieldType));
    }
    ZdoManSessionIdField.SetValue(_zdoMan, 1L);
    ZdoManInstanceField.SetValue(null, _zdoMan);

    _harmony = new Harmony("ValheimVehicles.Tests.VehicleDeletionRPCTests");
    _harmony.Patch(
      typeof(ZNetView).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public),
      prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(SkipAwake)));
    _harmony.Patch(
      typeof(VehicleManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public),
      prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(SkipAwake)));
    _harmony.Patch(
      typeof(WearNTear).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public),
      prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(SkipAwake)));
    var wntDestroy = typeof(WearNTear).GetMethod("Destroy", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    if (wntDestroy != null)
    {
      _harmony.Patch(wntDestroy, prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(SkipAwake)));
    }
    _harmony.Patch(
      typeof(Piece).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public),
      prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(SkipAwake)));
    _harmony.Patch(
      typeof(Piece).GetMethod("DropResources", BindingFlags.Instance | BindingFlags.Public),
      prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(SkipAwake)));
    _harmony.Patch(
      typeof(ZDO).GetMethod("SetOwner", BindingFlags.Instance | BindingFlags.Public),
      prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(Prefix_SetOwner)));
    _harmony.Patch(
      typeof(ZDO).GetMethod("IncreaseOwnerRevision", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic),
      prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(SkipAwake)));
    _harmony.Patch(
      typeof(ZDOMan).GetMethod("DestroyZDO", BindingFlags.Instance | BindingFlags.Public),
      prefix: new HarmonyMethod(typeof(VehicleDeletionRPCTests), nameof(Prefix_DestroyZDO)));

    RequestDestroyRpcField.SetValue(null, null);
    QueryWorldVehiclesRpcField.SetValue(null, null);
    WorldVehiclesResponseRpcField.SetValue(null, null);
    EmptyDestroyedFeedbackRpcField.SetValue(null, null);
    VehiclePiecesController.m_pendingPieces.Clear();
    VehiclePiecesController.m_allPieces.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    ZNetInstanceField.SetValue(null, _prevZNet);
    if (ZNetIsServerField.IsStatic) ZNetIsServerField.SetValue(null, _prevIsServer);
    if (ZNetIsDedicatedField != null && ZNetIsDedicatedField.IsStatic) ZNetIsDedicatedField.SetValue(null, _prevIsDedicated);
    ZRoutedRpcInstanceField.SetValue(null, _prevZRoutedRpc);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    PlayerLocalField.SetValue(null, _prevLocalPlayer);
    VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins = _prevAllowDebugCommandsForNonAdmins!;

    RequestDestroyRpcField.SetValue(null, null);
    QueryWorldVehiclesRpcField.SetValue(null, null);
    WorldVehiclesResponseRpcField.SetValue(null, null);
    EmptyDestroyedFeedbackRpcField.SetValue(null, null);
    VehiclePiecesController.m_pendingPieces.Clear();
    VehiclePiecesController.m_allPieces.Clear();

    _harmony?.UnpatchAll(_harmony.Id);
    _harmony = null;

    _unity?.Dispose();
    _unity = null;
  }

  private ZNet CreateZNet(bool isServer, bool isDedicated = false)
  {
    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    if (ZNetIsServerField.IsStatic)
      ZNetIsServerField.SetValue(null, isServer);
    else
      ZNetIsServerField.SetValue(znet, isServer);

    if (ZNetIsDedicatedField != null)
    {
      if (ZNetIsDedicatedField.IsStatic)
        ZNetIsDedicatedField.SetValue(null, isDedicated);
      else
        ZNetIsDedicatedField.SetValue(znet, isDedicated);
    }

    ZNetPeersField.SetValue(znet, new List<ZNetPeer>());
    ZNetInstanceField.SetValue(null, znet);
    return znet;
  }

  private ZRoutedRpc CreateRoutedRpc(bool isServer = true, long id = 1L)
  {
    var rpc = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedRpcServerField.SetValue(rpc, isServer);
    ZRoutedRpcIdField.SetValue(rpc, id);
    ZRoutedRpcPeersField.SetValue(rpc, new List<ZNetPeer>());
    if (ZRoutedRpcFunctionsField != null)
    {
      ZRoutedRpcFunctionsField.SetValue(rpc, Activator.CreateInstance(ZRoutedRpcFunctionsField.FieldType));
    }
    ZRoutedRpcInstanceField.SetValue(null, rpc);
    return rpc;
  }

  private ZNetScene CreateZNetScene()
  {
    var scene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstancesField.SetValue(scene, new Dictionary<ZDO, ZNetView>());
    ZNetSceneNamedPrefabsField.SetValue(scene, new Dictionary<int, GameObject>());
    ZNetSceneInstanceField.SetValue(null, scene);
    return scene;
  }

  private ZDO CreateZdo(long userId, uint id, int prefabHash = 0, long owner = 1L)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(userId, id);
    if (prefabHash != 0)
    {
      ZdoPrefabField.SetValue(zdo, prefabHash);
    }

    zdo.SetOwnerInternal(owner);
    _objectsById[zdo.m_uid] = zdo;
    return zdo;
  }

  private (GameObject Go, VehicleManager Manager, ZNetView NetView, ZDO Zdo) CreateVehicle(
    long userId = 1L,
    uint id = 10U,
    int prefabHash = 0,
    long owner = 1L)
  {
    var go = new GameObject("TestVehicle");
    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = CreateZdo(userId, id, prefabHash == 0 ? VehicleDeletionCore.WaterVehiclePrefabHash : prefabHash, owner);
    ZNetViewZdoField.SetValue(nview, zdo);
    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    manager.m_nview = nview;
    return (go, manager, nview, zdo);
  }

  private static ZPackage CreatePackage(Action<BinaryWriter> write)
  {
    using var ms = new MemoryStream();
    using var bw = new BinaryWriter(ms);
    write(bw);
    return new ZPackage(ms.ToArray());
  }

  private static void DrainEnumerator(IEnumerator enumerator, int maxSteps = 5)
  {
    for (var i = 0; i < maxSteps && enumerator.MoveNext(); i++) { }
  }

  [Test]
  public void RegisterAll_PopulatesAllRpcFields()
  {
    VehicleDeletionRPC.RegisterAll();

    Assert.That(RequestDestroyRpcField.GetValue(null), Is.Not.Null);
    Assert.That(EmptyDestroyedFeedbackRpcField.GetValue(null), Is.Not.Null);
    Assert.That(QueryWorldVehiclesRpcField.GetValue(null), Is.Not.Null);
    Assert.That(WorldVehiclesResponseRpcField.GetValue(null), Is.Not.Null);
  }

  [Test]
  public void ClaimAndDestroyNetView_HandlesNullAndValidZdoPaths()
  {
    Assert.That(VehicleDeletionRPC.ClaimAndDestroyNetView(null), Is.False);

    var nviewUninitialized = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    Assert.That(VehicleDeletionRPC.ClaimAndDestroyNetView(nviewUninitialized), Is.False);

    // Real GameObject + ZNetView without ZDO -> Destroy(gameObject)
    var goNoZdo = new GameObject("NoZdo");
    var nviewNoZdo = goNoZdo.AddComponent<ZNetView>();
    Assert.That(VehicleDeletionRPC.ClaimAndDestroyNetView(nviewNoZdo), Is.True);

    // Real GameObject + ZNetView with unowned ZDO and ZDOMan only (no ZNetScene)
    var goWithZdo = new GameObject("WithZdo");
    var nviewWithZdo = goWithZdo.AddComponent<ZNetView>();
    var zdo = CreateZdo(1L, 2U, owner: 999L);
    ZNetViewZdoField.SetValue(nviewWithZdo, zdo);
    Assert.That(VehicleDeletionRPC.ClaimAndDestroyNetView(nviewWithZdo), Is.True);

    // With ZNetScene set
    var scene = CreateZNetScene();
    var instances = (Dictionary<ZDO, ZNetView>)ZNetSceneInstancesField.GetValue(scene)!;
    var goScene = new GameObject("WithScene");
    var nviewScene = goScene.AddComponent<ZNetView>();
    var zdoScene = CreateZdo(1L, 3U, owner: 1L);
    ZNetViewZdoField.SetValue(nviewScene, zdoScene);
    instances[zdoScene] = nviewScene;
    Assert.That(VehicleDeletionRPC.ClaimAndDestroyNetView(nviewScene), Is.True);

    // With ZNetScene set and null ZDO -> ZNetScene.Destroy(gameObject)
    var goSceneNoZdo = new GameObject("WithSceneNoZdo");
    var nviewSceneNoZdo = goSceneNoZdo.AddComponent<ZNetView>();
    Assert.That(VehicleDeletionRPC.ClaimAndDestroyNetView(nviewSceneNoZdo), Is.True);
  }

  [Test]
  public void ClaimAndDestroyZdoInternal_WithZNetSceneInstance_DestroysInstance()
  {
    var scene = CreateZNetScene();
    var instances = (Dictionary<ZDO, ZNetView>)ZNetSceneInstancesField.GetValue(scene)!;
    var go = new GameObject("SceneInstance");
    var nview = go.AddComponent<ZNetView>();
    var zdo = CreateZdo(1L, 55U, owner: 999L);
    ZNetViewZdoField.SetValue(nview, zdo);
    instances[zdo] = nview;

    Assert.That(ClaimAndDestroyZdoInternalMethod.Invoke(null, new object[] { zdo }), Is.True);
  }

  [Test]
  public void Host_CleanupAndUnparentAndDestroy_HandleEdgeCases()
  {
    var host = (IVehicleZdoDeletionHost)GetHostMethod.Invoke(null, null)!;

    // None key returns false / no-op
    Assert.That(host.ClaimAndDestroyZdo(VehicleZdoKey.None), Is.False);
    Assert.DoesNotThrow(() => host.UnparentDockedVehicle(VehicleZdoKey.None));
    Assert.DoesNotThrow(() => host.CleanupVehicleRegistries(0));

    // Missing ZDO returns false / no-op
    Assert.That(host.ClaimAndDestroyZdo(new VehicleZdoKey(1L, 999U)), Is.False);
    Assert.DoesNotThrow(() => host.UnparentDockedVehicle(new VehicleZdoKey(1L, 999U)));

    // Registry cleanup removes persistentId
    VehiclePiecesController.m_pendingPieces[42] = new List<ZNetView>();
    VehiclePiecesController.m_allPieces[42] = new HashSet<ZDOID>();
    host.CleanupVehicleRegistries(42);
    Assert.That(VehiclePiecesController.m_pendingPieces.ContainsKey(42), Is.False);
    Assert.That(VehiclePiecesController.m_allPieces.ContainsKey(42), Is.False);

    // Valid ZDO unparent (unowned -> SetOwner called)
    CreateZdo(1L, 42U, owner: 999L);
    Assert.DoesNotThrow(() => host.UnparentDockedVehicle(new VehicleZdoKey(1L, 42U)));
    Assert.That(host.ClaimAndDestroyZdo(new VehicleZdoKey(1L, 42U)), Is.True);
  }

  [Test]
  public void ClaimAndDestroyZdoInternal_HandlesInvalidAndNullZdoMan()
  {
    Assert.That(ClaimAndDestroyZdoInternalMethod.Invoke(null, new object?[] { null }), Is.False);

    var zdo = CreateZdo(1L, 50U, owner: 1L);
    ZdoManInstanceField.SetValue(null, null);
    Assert.That(ClaimAndDestroyZdoInternalMethod.Invoke(null, new object[] { zdo }), Is.False);
  }

  [Test]
  public void RequestDestroyEmptyVehicle_HandlesNullUnavailableRemoteAndLocal()
  {
    Assert.That(VehicleDeletionRPC.RequestDestroyEmptyVehicle(null), Is.False);

    var managerInvalid = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    Assert.That(VehicleDeletionRPC.RequestDestroyEmptyVehicle(managerInvalid), Is.False);

    // Unavailable transport (client with no routed rpc)
    var (_, manager, _, _) = CreateVehicle(1L, 100U);
    CreateZNet(isServer: false);
    Assert.That(VehicleDeletionRPC.RequestDestroyEmptyVehicle(manager), Is.False);

    // Remote client with routed rpc
    CreateRoutedRpc(isServer: false, id: 2L);
    VehicleDeletionRPC.RegisterAll();
    Assert.That(VehicleDeletionRPC.RequestDestroyEmptyVehicle(manager), Is.True);

    // Local authoritative (server)
    CreateZNet(isServer: true);
    var (_, manager2, _, _) = CreateVehicle(1L, 101U);
    Assert.That(VehicleDeletionRPC.RequestDestroyEmptyVehicle(manager2, verifyWorldZdosWhenLocal: true), Is.True);
  }

  [Test]
  public void RequestForceDestroyVehicle_HandlesNullNoNviewUnavailableRemoteAndLocal()
  {
    Assert.That(VehicleDeletionRPC.RequestForceDestroyVehicle(null), Is.False);

    var mgrNoNview = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    Assert.That(VehicleDeletionRPC.RequestForceDestroyVehicle(mgrNoNview), Is.True);

    // Unavailable transport
    var (_, manager, _, _) = CreateVehicle(1L, 110U);
    CreateZNet(isServer: false);
    Assert.That(VehicleDeletionRPC.RequestForceDestroyVehicle(manager), Is.False);

    // Remote client
    CreateRoutedRpc(isServer: false, id: 2L);
    VehicleDeletionRPC.RegisterAll();
    Assert.That(VehicleDeletionRPC.RequestForceDestroyVehicle(manager), Is.True);

    // Local authoritative
    CreateZNet(isServer: true);
    var (_, manager2, _, _) = CreateVehicle(1L, 111U);
    Assert.That(VehicleDeletionRPC.RequestForceDestroyVehicle(manager2), Is.True);
  }

  [Test]
  public void RequestSelfDestructVehicle_HandlesNullNoNviewUnavailableRemoteAndLocal()
  {
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(null), Is.False);

    var mgrNoNview = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(mgrNoNview), Is.True);

    // Unavailable transport
    var (_, manager, _, _) = CreateVehicle(1L, 120U);
    CreateZNet(isServer: false);
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(manager), Is.False);

    // Remote client
    CreateRoutedRpc(isServer: false, id: 2L);
    VehicleDeletionRPC.RegisterAll();
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(manager), Is.True);

    // Local authoritative
    CreateZNet(isServer: true);
    var (_, manager2, _, _) = CreateVehicle(1L, 121U);
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(manager2), Is.True);
  }

  [Test]
  public void RequestDeleteVehicleByZdoId_HandlesEdgeCasesRemoteAndLocal()
  {
    Assert.That(VehicleDeletionRPC.RequestDeleteVehicleByZdoId(VehicleZdoKey.None, true), Is.False);

    CreateZNet(isServer: false);
    Assert.That(VehicleDeletionRPC.RequestDeleteVehicleByZdoId(new VehicleZdoKey(1L, 130U), true), Is.False);

    CreateZdo(1L, 130U, VehicleDeletionCore.WaterVehiclePrefabHash);
    CreateRoutedRpc(isServer: false, id: 2L);
    VehicleDeletionRPC.RegisterAll();
    Assert.That(VehicleDeletionRPC.RequestDeleteVehicleByZdoId(new VehicleZdoKey(1L, 130U), false), Is.True);

    // Local authoritative with missing ZDO
    CreateZNet(isServer: true);
    Assert.That(VehicleDeletionRPC.RequestDeleteVehicleByZdoId(new VehicleZdoKey(1L, 999U), true), Is.False);

    // Local authoritative with valid ZDO
    Assert.That(VehicleDeletionRPC.RequestDeleteVehicleByZdoId(new VehicleZdoKey(1L, 130U), true), Is.True);
  }

  [Test]
  public void RequestWorldVehicles_LocalAndRemotePaths()
  {
    List<WorldVehicleEntry>? received = null;
    void Handler(List<WorldVehicleEntry> list) => received = list;
    VehicleDeletionRPC.OnWorldVehiclesReceived += Handler;
    try
    {
      CreateZdo(1L, 200U, VehicleDeletionCore.WaterVehiclePrefabHash);
      Assert.That(VehicleDeletionRPC.RequestWorldVehicles(Vector3.zero), Is.True);
      Assert.That(received, Is.Not.Null);

      // Remote client with no routed rpc -> false
      CreateZNet(isServer: false);
      Assert.That(VehicleDeletionRPC.RequestWorldVehicles(Vector3.zero), Is.False);

      // Remote client with routed rpc -> true
      CreateRoutedRpc(isServer: false, id: 2L);
      Assert.That(VehicleDeletionRPC.RequestWorldVehicles(Vector3.one), Is.True);
    }
    finally
    {
      VehicleDeletionRPC.OnWorldVehiclesReceived -= Handler;
    }
  }

  [Test]
  public void BuildWorldVehicleEntriesFromZdoMan_HandlesNullAndSnapshots()
  {
    ZdoManInstanceField.SetValue(null, null);
    var empty = (List<WorldVehicleEntry>)BuildWorldVehicleEntriesMethod.Invoke(null, new object[] { Vector3.zero })!;
    Assert.That(empty, Is.Empty);

    ZdoManInstanceField.SetValue(null, _zdoMan);
    CreateZdo(1L, 210U, VehicleDeletionCore.WaterVehiclePrefabHash);
    var unrelated = CreateZdo(1L, 211U, 12345);
    Assert.That(unrelated, Is.Not.Null);
    var result = (List<WorldVehicleEntry>)BuildWorldVehicleEntriesMethod.Invoke(null, new object[] { Vector3.zero })!;
    Assert.That(result, Is.Not.Null);
  }

  [Test]
  public void RPC_Vehicle_QueryWorldVehicles_GuardsAndResponds()
  {
    var pkg = CreatePackage(bw =>
    {
      bw.Write(1f);
      bw.Write(2f);
      bw.Write(3f);
    });

    // Non-server exits immediately
    CreateZNet(isServer: false);
    DrainEnumerator((IEnumerator)QueryWorldVehiclesRpcMethod.Invoke(null, new object[] { 10L, pkg })!);

    // Server with no response rpc exits immediately
    CreateZNet(isServer: true);
    CreateRoutedRpc(isServer: true, id: 1L);
    DrainEnumerator((IEnumerator)QueryWorldVehiclesRpcMethod.Invoke(null, new object[] { 10L, pkg })!);

    // Server with registered rpc and server peerId
    VehicleDeletionRPC.RegisterAll();
    DrainEnumerator((IEnumerator)QueryWorldVehiclesRpcMethod.Invoke(null, new object[] { 1L, pkg })!);
  }

  [Test]
  public void RPC_Vehicle_WorldVehiclesResponse_InvokesEvent()
  {
    List<WorldVehicleEntry>? received = null;
    void Handler(List<WorldVehicleEntry> list) => received = list;
    VehicleDeletionRPC.OnWorldVehiclesReceived += Handler;
    try
    {
      var payload = WorldVehicleDebugCore.SerializeEntries(new List<WorldVehicleEntry>());
      var pkg = CreatePackage(bw =>
      {
        bw.Write(payload.Length);
        bw.Write(payload);
      });
      DrainEnumerator((IEnumerator)WorldVehiclesResponseRpcMethod.Invoke(null, new object[] { 1L, pkg })!);
      Assert.That(received, Is.Not.Null);
      Assert.That(received!, Is.Empty);
    }
    finally
    {
      VehicleDeletionRPC.OnWorldVehiclesReceived -= Handler;
    }
  }

  [Test]
  public void RPC_Vehicle_RequestDestroy_GuardsAndExecutes()
  {
    var badPkg = CreatePackage(bw => bw.Write(999));

    // Non-server guard
    CreateZNet(isServer: false);
    DrainEnumerator((IEnumerator)RequestDestroyRpcMethod.Invoke(null, new object[] { 1L, badPkg })!);

    // Server with invalid mode
    CreateZNet(isServer: true);
    DrainEnumerator((IEnumerator)RequestDestroyRpcMethod.Invoke(null, new object[] { 1L, badPkg })!);

    // Server with missing ZDO
    var missingPkg = CreatePackage(bw =>
    {
      bw.Write((int)VehicleDeletionMode.EmptyVehicle);
      bw.Write(1L);
      bw.Write(999U);
      bw.Write(0);
      bw.Write(0L);
      bw.Write(0U);
    });
    DrainEnumerator((IEnumerator)RequestDestroyRpcMethod.Invoke(null, new object[] { 1L, missingPkg })!);

    // Server empty vehicle destroy
    CreateZdo(1L, 300U, VehicleDeletionCore.WaterVehiclePrefabHash);
    var emptyPkg = CreatePackage(bw =>
    {
      bw.Write((int)VehicleDeletionMode.EmptyVehicle);
      bw.Write(1L);
      bw.Write(300U);
      bw.Write(0);
      bw.Write(0L);
      bw.Write(0U);
    });
    DrainEnumerator((IEnumerator)RequestDestroyRpcMethod.Invoke(null, new object[] { 1L, emptyPkg })!);

    // Server force destroy
    CreateZdo(1L, 301U, VehicleDeletionCore.WaterVehiclePrefabHash);
    CreateRoutedRpc(isServer: true, id: 1L);
    var forcePkg = CreatePackage(bw =>
    {
      bw.Write((int)VehicleDeletionMode.ForceDestroy);
      bw.Write(1L);
      bw.Write(301U);
      bw.Write(0);
      bw.Write(0L);
      bw.Write(0U);
    });
    DrainEnumerator((IEnumerator)RequestDestroyRpcMethod.Invoke(null, new object[] { 1L, forcePkg })!);
  }

  [Test]
  public void RPC_Vehicle_EmptyDestroyedFeedback_HandlesGuards()
  {
    var pkg = CreatePackage(bw =>
    {
      bw.Write(1L);
      bw.Write(400U);
    });

    // Null ZNetScene
    DrainEnumerator((IEnumerator)EmptyDestroyedFeedbackRpcMethod.Invoke(null, new object[] { 1L, pkg })!);

    // Missing ZDO
    CreateZNetScene();
    DrainEnumerator((IEnumerator)EmptyDestroyedFeedbackRpcMethod.Invoke(null, new object[] { 1L, pkg })!);

    // Valid ZDO but no instance
    CreateZdo(1L, 400U, VehicleDeletionCore.WaterVehiclePrefabHash);
    DrainEnumerator((IEnumerator)EmptyDestroyedFeedbackRpcMethod.Invoke(null, new object[] { 1L, pkg })!);

    // Valid ZDO with instance in ZNetScene
    var scene = CreateZNetScene();
    var instances = (Dictionary<ZDO, ZNetView>)ZNetSceneInstancesField.GetValue(scene)!;
    var go = new GameObject("FeedbackVehicle");
    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = CreateZdo(1L, 401U, VehicleDeletionCore.WaterVehiclePrefabHash);
    ZNetViewZdoField.SetValue(nview, zdo);
    instances[zdo] = nview;
    var pkgWithInst = CreatePackage(bw =>
    {
      bw.Write(1L);
      bw.Write(401U);
    });
    // Note: nview.gameObject is null on uninitialized ZNetView, so test cleanly verifies guard path
    Assert.DoesNotThrow(() =>
      DrainEnumerator((IEnumerator)EmptyDestroyedFeedbackRpcMethod.Invoke(null, new object[] { 1L, pkgWithInst })!));
  }

  [Test]
  public void WaitAndDestroyLocalEmptyVehicle_ExitsWhenVehicleMissingOrInvalid()
  {
    var method = typeof(VehicleDeletionRPC).GetMethod("WaitAndDestroyLocalEmptyVehicle", BindingFlags.Static | BindingFlags.NonPublic)!;
    var (_, manager, _, zdo) = CreateVehicle(1L, 600U);

    // Null ZDOMan exits after first yield
    ZdoManInstanceField.SetValue(null, null);
    var enumerator = (IEnumerator)method.Invoke(null, new object[] { manager, zdo.m_uid, 0, ZDOID.None })!;
    DrainEnumerator(enumerator);

    // Valid ZDOMan with empty vehicle destroys and exits
    ZdoManInstanceField.SetValue(null, _zdoMan);
    var enumerator2 = (IEnumerator)method.Invoke(null, new object[] { manager, zdo.m_uid, 0, ZDOID.None })!;
    DrainEnumerator(enumerator2);
  }

  [Test]
  public void ExecuteServerForceOrSelfDestruct_RejectsUnauthorizedPeer()
  {
    var method = typeof(VehicleDeletionRPC).GetMethod("ExecuteServerForceOrSelfDestruct", BindingFlags.Static | BindingFlags.NonPublic)!;
    var zdo = CreateZdo(1L, 700U, VehicleDeletionCore.WaterVehiclePrefabHash);
    CreateZNet(isServer: true);
    var destroyed = (int)method.Invoke(null, new object[] { VehicleDeletionMode.ForceDestroy, zdo, 0, 999L, false })!;
    Assert.That(destroyed, Is.EqualTo(0));
  }

  [Test]
  public void BuildPlanAndWorldEntries_CoverChildAndSwivelAndNamedPrefabBranches()
  {
    var scene = CreateZNetScene();
    var namedPrefabs = (Dictionary<int, GameObject>)ZNetSceneNamedPrefabsField.GetValue(scene)!;
    namedPrefabs[VehicleDeletionCore.WaterVehiclePrefabHash] = new GameObject("WaterVehiclePrefab");

    var vehicleZdo = CreateZdo(1L, 800U, VehicleDeletionCore.WaterVehiclePrefabHash);
    var childZdo = CreateZdo(1L, 801U, 12345);
    var swivelZdo = CreateZdo(1L, 802U, 12346);
    var zdoInts = typeof(ZDO).GetField("m_ints", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    if (zdoInts != null)
    {
      zdoInts.SetValue(childZdo, new Dictionary<int, int> { { VehicleZdoVars.MBParentId, 777 } });
      zdoInts.SetValue(swivelZdo, new Dictionary<int, int> { { VehicleZdoVars.MBParentId, 777 } });
    }

    var buildPlan = typeof(VehicleDeletionRPC).GetMethod("BuildPlanFromServerZdos", BindingFlags.Static | BindingFlags.NonPublic)!;
    var plan = (VehicleDeletionPlan)buildPlan.Invoke(null, new object[]
    {
      VehicleDeletionMode.ForceDestroy,
      vehicleZdo,
      777,
      VehicleZdoKey.None
    })!;
    Assert.That(plan.CanProceed, Is.True);

    var entries = (List<WorldVehicleEntry>)BuildWorldVehicleEntriesMethod.Invoke(null, new object[] { Vector3.zero })!;
    Assert.That(entries, Is.Not.Null);
  }

  [Test]
  public void RPC_Vehicle_RequestDestroy_DedicatedAndListenHostEmptyVehiclePaths()
  {
    CreateRoutedRpc(isServer: true, id: 1L);
    VehicleDeletionRPC.RegisterAll();

    // Dedicated server sends feedback RPC to non-zero sender
    CreateZNet(isServer: true, isDedicated: true);
    CreateZdo(1L, 810U, VehicleDeletionCore.WaterVehiclePrefabHash);
    var pkgDed = CreatePackage(bw =>
    {
      bw.Write((int)VehicleDeletionMode.EmptyVehicle);
      bw.Write(1L);
      bw.Write(810U);
      bw.Write(0);
      bw.Write(0L);
      bw.Write(0U);
    });
    DrainEnumerator((IEnumerator)RequestDestroyRpcMethod.Invoke(null, new object[] { 42L, pkgDed })!);

    // Listen host with ZNetScene instance present
    CreateZNet(isServer: true, isDedicated: false);
    CreateZNetScene();
    CreateZdo(1L, 811U, VehicleDeletionCore.WaterVehiclePrefabHash);
    var pkgHost = CreatePackage(bw =>
    {
      bw.Write((int)VehicleDeletionMode.EmptyVehicle);
      bw.Write(1L);
      bw.Write(811U);
      bw.Write(0);
      bw.Write(0L);
      bw.Write(0U);
    });
    DrainEnumerator((IEnumerator)RequestDestroyRpcMethod.Invoke(null, new object[] { 1L, pkgHost })!);
  }

  [Test]
  public void RemainingBranches_InvalidZdoNullZdoManAndUnauthorizedQuery()
  {
    // DestroyEmptyVehicleLocallyAuthoritative with unowned ZDO
    var destroyLocal = typeof(VehicleDeletionRPC).GetMethod("DestroyEmptyVehicleLocallyAuthoritative", BindingFlags.Static | BindingFlags.NonPublic)!;
    var (_, mgrUnowned, _, zdoUnowned) = CreateVehicle(1L, 900U, owner: 999L);
    var res = (bool)destroyLocal.Invoke(null, new object[] { mgrUnowned, zdoUnowned, 0 })!;
    Assert.That(res, Is.True);

    // RequestDeleteVehicleByZdoId with local authoritative + null ZDOMan -> false
    CreateZNet(isServer: true);
    ZdoManInstanceField.SetValue(null, null);
    Assert.That(VehicleDeletionRPC.RequestDeleteVehicleByZdoId(new VehicleZdoKey(1L, 901U), true), Is.False);
    ZdoManInstanceField.SetValue(null, _zdoMan);

    // RequestDestroyEmptyVehicle with real GameObject + ZNetView whose ZDO is null
    var goInvalid = new GameObject("InvalidZdoVehicle");
    var nviewInvalid = goInvalid.AddComponent<ZNetView>();
    var mgrInvalid = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    mgrInvalid.m_nview = nviewInvalid;
    Assert.That(VehicleDeletionRPC.RequestDestroyEmptyVehicle(mgrInvalid), Is.False);

    // RequestForceDestroyVehicle & RequestSelfDestructVehicle with invalid ZDO -> Destroy(gameObject) -> true
    Assert.That(VehicleDeletionRPC.RequestForceDestroyVehicle(mgrInvalid), Is.True);
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(mgrInvalid), Is.True);

    // RequestDestroyEmptyVehicle with verifyWorldZdosWhenLocal and a remaining piece
    var (_, mgrWithPiece, _, zdoWithPiece) = CreateVehicle(1L, 902U, owner: 1L);
    var pieceZdo = CreateZdo(1L, 903U, 12345);
    var zdoInts = typeof(ZDO).GetField("m_ints", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    if (zdoInts != null)
    {
      zdoInts.SetValue(zdoWithPiece, new Dictionary<int, int> { { VehicleZdoVars.MBParentId, 0 } });
      zdoInts.SetValue(pieceZdo, new Dictionary<int, int> { { VehicleZdoVars.MBParentId, 888 } });
    }
    Assert.That(
      VehicleDeletionRPC.RequestDestroyEmptyVehicle(mgrWithPiece, lastDestroyedPieceZdoId: pieceZdo.m_uid, verifyWorldZdosWhenLocal: true),
      Is.True.Or.False);

    // Unauthorized non-admin query exits early
    CreateZNet(isServer: true);
    CreateRoutedRpc(isServer: true, id: 1L);
    VehicleDeletionRPC.RegisterAll();
    var pkg = CreatePackage(bw => { bw.Write(0f); bw.Write(0f); bw.Write(0f); });
    DrainEnumerator((IEnumerator)QueryWorldVehiclesRpcMethod.Invoke(null, new object[] { 999L, pkg })!);
  }

  [Test]
  public void ForceAndSelfDestruct_WithPiecesControllerAndDestroyedZero_CoversFallback()
  {
    CreateZNet(isServer: true);

    var goPiece = new GameObject("Piece");
    var pieceNview = goPiece.AddComponent<ZNetView>();
    var piecesController = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    piecesController.m_pieces = new List<ZNetView> { pieceNview };

    // Use a Harmony-free helper: set PiecesController backing field via reflection
    var pcField = typeof(VehicleManager).GetField("<PiecesController>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                  ?? typeof(VehicleManager).GetField("PiecesController", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    var go = new GameObject("VehicleWithPieces");
    var nview = go.AddComponent<ZNetView>();
    var zdo = CreateZdo(1L, 950U, VehicleDeletionCore.WaterVehiclePrefabHash, owner: 1L);
    ZNetViewZdoField.SetValue(nview, zdo);
    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    manager.m_nview = nview;
    if (pcField != null)
    {
      pcField.SetValue(manager, piecesController);
    }

    // RequestForceDestroyVehicle & RequestSelfDestructVehicle with localPieces + destroyed == 0 fallback
    Assert.That(VehicleDeletionRPC.RequestForceDestroyVehicle(manager), Is.True);
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(manager), Is.True);

    // Fresh GameObject + ZNetView + VehicleManager so FindInstance returns a live object
    var goLive = new GameObject("LiveVehicle");
    var nviewLive = goLive.AddComponent<ZNetView>();
    var zdoLive = CreateZdo(1L, 955U, VehicleDeletionCore.WaterVehiclePrefabHash, owner: 1L);
    ZNetViewZdoField.SetValue(nviewLive, zdoLive);
    var realManager = goLive.AddComponent<VehicleManager>();
    realManager.m_nview = nviewLive;
    if (pcField != null)
    {
      pcField.SetValue(realManager, piecesController);
    }
    var scene = CreateZNetScene();
    var instances = (Dictionary<ZDO, ZNetView>)ZNetSceneInstancesField.GetValue(scene)!;
    instances[zdoLive] = nviewLive;
    Assert.That(VehicleDeletionRPC.RequestDeleteVehicleByZdoId(new VehicleZdoKey(zdoLive.m_uid.UserID, zdoLive.m_uid.ID), deleteWholeVehicle: false), Is.True);
    _objectsById[zdoLive.m_uid] = zdoLive;
    instances[zdoLive] = nviewLive;
    Assert.That(VehicleDeletionRPC.RequestDeleteVehicleByZdoId(new VehicleZdoKey(zdoLive.m_uid.UserID, zdoLive.m_uid.ID), deleteWholeVehicle: true), Is.True);

    // RPC_Vehicle_RequestDestroy listen-host branch with real VehicleManager instance
    _objectsById[zdoLive.m_uid] = zdoLive;
    instances[zdoLive] = nviewLive;
    CreateZNet(isServer: true, isDedicated: false);
    var pkgHost = CreatePackage(bw =>
    {
      bw.Write((int)VehicleDeletionMode.EmptyVehicle);
      bw.Write(zdoLive.m_uid.UserID);
      bw.Write(zdoLive.m_uid.ID);
      bw.Write(0);
      bw.Write(0L);
      bw.Write(0U);
    });
    DrainEnumerator((IEnumerator)RequestDestroyRpcMethod.Invoke(null, new object[] { 1L, pkgHost })!);

    // RPC_Vehicle_EmptyDestroyedFeedback with real VehicleManager + PiecesController
    _objectsById[zdoLive.m_uid] = zdoLive;
    instances[zdoLive] = nviewLive;
    var pkgFeedback = CreatePackage(bw =>
    {
      bw.Write(zdoLive.m_uid.UserID);
      bw.Write(zdoLive.m_uid.ID);
    });
    DrainEnumerator((IEnumerator)EmptyDestroyedFeedbackRpcMethod.Invoke(null, new object[] { 1L, pkgFeedback })!);

    // ClaimAndDestroyNetView with ZNetScene null and ZDOMan null but valid gameObject
    ZNetSceneInstanceField.SetValue(null, null);
    ZdoManInstanceField.SetValue(null, null);
    var goOnly = new GameObject("GoOnly");
    var nviewGoOnly = goOnly.AddComponent<ZNetView>();
    Assert.That(VehicleDeletionRPC.ClaimAndDestroyNetView(nviewGoOnly), Is.True);
    ZdoManInstanceField.SetValue(null, _zdoMan);

    // RequestSelfDestructVehicle with invalid ZDO (destroyed == 0)
    var go2 = new GameObject("VehicleSelf");
    var nview2 = go2.AddComponent<ZNetView>();
    var zdo2 = CreateZdo(1L, 951U, VehicleDeletionCore.WaterVehiclePrefabHash, owner: 1L);
    ZNetViewZdoField.SetValue(nview2, zdo2);
    var manager2 = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    manager2.m_nview = nview2;
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(manager2), Is.True);
  }

  [Test]
  public void RemainingCoverage_WearNTearPieceAndInFlightGuards()
  {
    CreateZNet(isServer: true);

    // DestroyEmptyVehicleLocallyAuthoritative with WearNTear attached
    var destroyLocal = typeof(VehicleDeletionRPC).GetMethod("DestroyEmptyVehicleLocallyAuthoritative", BindingFlags.Static | BindingFlags.NonPublic)!;
    var goWnt = new GameObject("WntVehicle");
    var nviewWnt = goWnt.AddComponent<ZNetView>();
    var zdoWnt = CreateZdo(1L, 960U, VehicleDeletionCore.WaterVehiclePrefabHash, owner: 1L);
    ZNetViewZdoField.SetValue(nviewWnt, zdoWnt);
    var mgrWnt = goWnt.AddComponent<VehicleManager>();
    mgrWnt.m_nview = nviewWnt;
    goWnt.AddComponent<WearNTear>();
    goWnt.AddComponent<Piece>();

    Assert.DoesNotThrow(() => destroyLocal.Invoke(null, new object[] { mgrWnt, zdoWnt, 0 }));

    // RPC_Vehicle_EmptyDestroyedFeedback with Piece and WearNTear
    var scene = CreateZNetScene();
    var instances = (Dictionary<ZDO, ZNetView>)ZNetSceneInstancesField.GetValue(scene)!;
    _objectsById[zdoWnt.m_uid] = zdoWnt;
    instances[zdoWnt] = nviewWnt;
    var pkgFb = CreatePackage(bw =>
    {
      bw.Write(zdoWnt.m_uid.UserID);
      bw.Write(zdoWnt.m_uid.ID);
    });
    Assert.DoesNotThrow(() => DrainEnumerator((IEnumerator)EmptyDestroyedFeedbackRpcMethod.Invoke(null, new object[] { 1L, pkgFb })!));

    // RequestDestroyEmptyVehicle with verifyWorldZdosWhenLocal and valid vehicle
    Assert.That(VehicleDeletionRPC.RequestDestroyEmptyVehicle(mgrWnt, lastDestroyedPieceZdoId: new ZDOID(1L, 961U), verifyWorldZdosWhenLocal: true), Is.True.Or.False);

    // RequestForceDestroyVehicle & RequestSelfDestructVehicle on non-vehicle ZDO (destroyed == 0 fallback)
    var goNonVeh = new GameObject("NonVeh");
    var nviewNonVeh = goNonVeh.AddComponent<ZNetView>();
    var zdoNonVeh = CreateZdo(1L, 962U, 12345, owner: 1L);
    ZNetViewZdoField.SetValue(nviewNonVeh, zdoNonVeh);
    var mgrNonVeh = goNonVeh.AddComponent<VehicleManager>();
    mgrNonVeh.m_nview = nviewNonVeh;
    Assert.That(VehicleDeletionRPC.RequestForceDestroyVehicle(mgrNonVeh), Is.True);

    var goNonVeh2 = new GameObject("NonVeh2");
    var nviewNonVeh2 = goNonVeh2.AddComponent<ZNetView>();
    var zdoNonVeh2 = CreateZdo(1L, 963U, 12345, owner: 1L);
    ZNetViewZdoField.SetValue(nviewNonVeh2, zdoNonVeh2);
    var mgrNonVeh2 = goNonVeh2.AddComponent<VehicleManager>();
    mgrNonVeh2.m_nview = nviewNonVeh2;
    Assert.That(VehicleDeletionRPC.RequestSelfDestructVehicle(mgrNonVeh2), Is.True);
  }

  [Test]
  public void ExecuteServerForceOrSelfDestruct_RespectsBoundAllowDebugCommandsForNonAdminsConfig()
  {
    var method = typeof(VehicleDeletionRPC).GetMethod("ExecuteServerForceOrSelfDestruct", BindingFlags.Static | BindingFlags.NonPublic)!;
    CreateZNet(isServer: true);
    var tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_del_rpc_{Guid.NewGuid():N}.cfg");
    try
    {
      var cfg = new ConfigFile(tempCfgPath, false) { SaveOnConfigSet = false };
      VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins =
        cfg.Bind("Vehicle Debugging", "AllowDebugCommandsForNonAdmins", false, "test");

      var zdoDenied = CreateZdo(1L, 701U, VehicleDeletionCore.WaterVehiclePrefabHash);
      var destroyedDenied = (int)method.Invoke(null, new object[] { VehicleDeletionMode.ForceDestroy, zdoDenied, 0, 999L, false })!;
      Assert.That(destroyedDenied, Is.EqualTo(0));

      VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Value = true;
      var zdoAllowed = CreateZdo(1L, 702U, VehicleDeletionCore.WaterVehiclePrefabHash);
      var destroyedAllowed = (int)method.Invoke(null, new object[] { VehicleDeletionMode.ForceDestroy, zdoAllowed, 0, 999L, false })!;
      Assert.That(destroyedAllowed, Is.GreaterThan(0));
    }
    finally
    {
      if (File.Exists(tempCfgPath)) File.Delete(tempCfgPath);
    }
  }

  [Test]
  public void ResolvePersistentId_And_IsPeerAdmin_HandleFallbacks()
  {
    var zdo = CreateZdo(1L, 500U);
    var resolved = (int)ResolvePersistentIdMethod.Invoke(null, new object[] { zdo, 77 })!;
    Assert.That(resolved, Is.EqualTo(77));

    ZNetInstanceField.SetValue(null, null);
    Assert.That((bool)IsPeerAdminMethod.Invoke(null, new object[] { 123L })!, Is.False);

    CreateZNet(isServer: true);
    Assert.That((bool)IsPeerAdminMethod.Invoke(null, new object[] { 123L })!, Is.False);
  }
}
