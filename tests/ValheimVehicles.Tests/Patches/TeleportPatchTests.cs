using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Services;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class TeleportPatchTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private Harmony _harmony = null!;

  private object? _prevZNet;
  private object? _prevZNetScene;
  private object? _prevZdoMan;
  private object? _prevZoneSystem;
  private ZdoWatchController? _prevZdoWatch;
  private Player? _prevLocalPlayer;

  private ZNet _znet = null!;
  private ZNetScene _netScene = null!;
  private ZDOMan _zdoMan = null!;
  private ZoneSystem _zoneSystem = null!;
  private ZdoWatchController _zdoWatch = null!;
  private PersistentIdRegistry _registry = null!;

  private readonly List<ZDO> _createdZdos = new();
  private static readonly Dictionary<ZDOID, ZDO> ZdoById = new();
  private static readonly Dictionary<ZDO, ZNetView> ViewByZdo = new();
  private static readonly Dictionary<ZDOID, GameObject> GoById = new();
  private static readonly Queue<ZDO?> GetZdoOverrides = new();

  private static bool _teleportToReturnValue = true;
  private static int _teleportToCalls;
  private static Vector3 _lastTeleportPos;
  private static Quaternion _lastTeleportRot;
  private static bool _sawNullParentDuringTeleportTo;
  private static DateTime _fakeZNetTime = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
  private static bool _zoneLoaded = true;
  private static int _pokeLocalZoneCalls;
  private static int _addPlayerToLocalShipCalls;
  private static Player? _lastAddedPlayerToShip;
  private static readonly List<IEnumerator> CapturedCoroutines = new();
  private static readonly List<Coroutine> StoppedCoroutines = new();
  private static bool _returnFakeCoroutine;

  private static readonly FieldInfo ZNetInstanceField = typeof(ZNet).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZNetSceneInstanceField = typeof(ZNetScene).GetField("s_instance", AnyMember) ?? typeof(ZNetScene).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZdoManInstanceField = typeof(ZDOMan).GetField("s_instance", AnyMember) ?? typeof(ZDOMan).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZoneSystemInstanceField = typeof(ZoneSystem).GetField("s_instance", AnyMember) ?? typeof(ZoneSystem).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZNetViewZdoField = typeof(ZNetView).GetField("m_zdo", AnyMember)!;
  private static readonly FieldInfo CharacterNViewField = typeof(Character).GetField("m_nview", AnyMember)!;
  private static readonly FieldInfo CharacterBodyField = typeof(Character).GetField("m_body", AnyMember)!;
  private static readonly FieldInfo PlayerTeleportTargetPosField = typeof(Player).GetField("m_teleportTargetPos", AnyMember)!;
  private static readonly FieldInfo PlayerTeleportingField = typeof(Player).GetField("m_teleporting", AnyMember)!;
  private static readonly FieldInfo ZdoWatchRegistryField = typeof(ZdoWatchController).GetField("_registry", AnyMember)!;
  private static readonly PropertyInfo PendingPiecesStateProp = typeof(VehiclePiecesController).GetProperty(nameof(VehiclePiecesController.PendingPiecesState), AnyMember)!;

  private static readonly FieldInfo TeleportStateDictField = typeof(Teleport_Patch).GetField("m_teleportState", AnyMember)!;
  private static readonly FieldInfo ActiveCoroutinesDictField = typeof(Teleport_Patch).GetField("m_activeCoroutines", AnyMember)!;
  private static readonly Type TeleportTargetStateType = typeof(Teleport_Patch).GetNestedType("TeleportTargetState", BindingFlags.NonPublic)!;

  private static bool SkipPrefix() => false;

  private static bool GetZdoStub(ZDOID id, ref ZDO? __result)
  {
    if (GetZdoOverrides.Count > 0)
    {
      __result = GetZdoOverrides.Dequeue();
      return false;
    }
    ZdoById.TryGetValue(id, out __result);
    return false;
  }

  private static bool FindViewByZdoStub(ZDO zdo, ref ZNetView? __result)
  {
    if (zdo == null)
    {
      __result = null;
      return false;
    }
    ViewByZdo.TryGetValue(zdo, out __result);
    return false;
  }

  private static bool FindGoByIdStub(ZDOID id, ref GameObject? __result)
  {
    GoById.TryGetValue(id, out __result);
    return false;
  }

  private static bool TeleportToStub(Player __instance, Vector3 pos, Quaternion rot, ref bool __result)
  {
    _teleportToCalls++;
    _lastTeleportPos = pos;
    _lastTeleportRot = rot;
    _sawNullParentDuringTeleportTo = __instance.transform.parent == null;
    __result = _teleportToReturnValue;
    return false;
  }

  private static bool GetTimeStub(ref DateTime __result)
  {
    __result = _fakeZNetTime;
    return false;
  }

  private static bool PokeLocalZoneStub(ref bool __result)
  {
    _pokeLocalZoneCalls++;
    __result = true;
    return false;
  }

  private static bool IsZoneLoadedStub(ref bool __result)
  {
    __result = _zoneLoaded;
    return false;
  }

  private static bool AddPlayerToLocalShipStub(Player player)
  {
    _addPlayerToLocalShipCalls++;
    _lastAddedPlayerToShip = player;
    return false;
  }

  private static bool StartCoroutineStub(IEnumerator routine, ref Coroutine? __result)
  {
    CapturedCoroutines.Add(routine);
    __result = _returnFakeCoroutine
      ? (Coroutine)FormatterServices.GetUninitializedObject(typeof(Coroutine))
      : null;
    return false;
  }

  private static bool StopCoroutineStub(Coroutine routine)
  {
    StoppedCoroutines.Add(routine);
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_physics);
    _harmony = new Harmony($"test.teleportpatch.{Guid.NewGuid():N}");

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevZoneSystem = ZoneSystemInstanceField.GetValue(null);
    _prevZdoWatch = ZdoWatchController.Instance;
    _prevLocalPlayer = Player.m_localPlayer;

    ClearStaticPatchState();
    RailServiceRegistry.Reset();
    ZdoById.Clear();
    ViewByZdo.Clear();
    GoById.Clear();
    GetZdoOverrides.Clear();
    CapturedCoroutines.Clear();
    StoppedCoroutines.Clear();
    _createdZdos.Clear();

    _teleportToReturnValue = true;
    _teleportToCalls = 0;
    _lastTeleportPos = Vector3.zero;
    _lastTeleportRot = Quaternion.identity;
    _sawNullParentDuringTeleportTo = false;
    _zoneLoaded = true;
    _pokeLocalZoneCalls = 0;
    _addPlayerToLocalShipCalls = 0;
    _lastAddedPlayerToShip = null;
    _returnFakeCoroutine = true;

    _znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    _znet.SetReferencePosition(Vector3.zero);
    ZNetInstanceField.SetValue(null, _znet);

    _netScene = (ZNetScene)FormatterServices.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, _netScene);

    _zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(_zdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(_zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(_zdoMan, ZdoById);
    ZdoManInstanceField.SetValue(null, _zdoMan);

    _zoneSystem = (ZoneSystem)FormatterServices.GetUninitializedObject(typeof(ZoneSystem));
    ZoneSystemInstanceField.SetValue(null, _zoneSystem);

    var watchGo = new GameObject("ZdoWatchController");
    watchGo.SetActive(false);
    _zdoWatch = (ZdoWatchController)FormatterServices.GetUninitializedObject(typeof(ZdoWatchController));
    _unity.Registry.RegisterComponent(watchGo, _zdoWatch);
    _registry = new PersistentIdRegistry();
    ZdoWatchRegistryField.SetValue(_zdoWatch, _registry);
    ZdoWatchController.Instance = _zdoWatch;

    Player.m_localPlayer = null;

    var skip = new HarmonyMethod(typeof(TeleportPatchTests), nameof(SkipPrefix));
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: skip);
    var setDirtyPortals = AccessTools.Method(typeof(ZDOMan), "SetDirtyPortals");
    if (setDirtyPortals != null) _harmony.Patch(setDirtyPortals, prefix: skip);
    var setDirtyPortal = AccessTools.PropertySetter(typeof(ZDOMan), "DirtyPortalObjects");
    if (setDirtyPortal != null) _harmony.Patch(setDirtyPortal, prefix: skip);
    var setSector = AccessTools.GetDeclaredMethods(typeof(ZDO)).FirstOrDefault(m => m.Name == "SetSector");
    if (setSector != null) _harmony.Patch(setSector, prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }), prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(GetZdoStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }), prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(FindViewByZdoStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDOID) }), prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(FindGoByIdStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetTime)), prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(GetTimeStub)));
    var pokeLocalZone = AccessTools.Method(typeof(ZoneSystem), "PokeLocalZone");
    if (pokeLocalZone != null) _harmony.Patch(pokeLocalZone, prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(PokeLocalZoneStub)));
    var isZoneLoaded = AccessTools.GetDeclaredMethods(typeof(ZoneSystem)).FirstOrDefault(m => m.Name == "IsZoneLoaded" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType != typeof(Vector3));
    if (isZoneLoaded != null) _harmony.Patch(isZoneLoaded, prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(IsZoneLoadedStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.TeleportTo)), prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(TeleportToStub)));
    _harmony.Patch(AccessTools.Method(typeof(Player), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(TeleportWorld), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Components.VehicleManager), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), "OnEnable"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), nameof(VehicleOnboardController.AddPlayerToLocalShip)), prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(AddPlayerToLocalShipStub)));
    _harmony.Patch(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) }), prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(StartCoroutineStub)));
    _harmony.Patch(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StopCoroutine), new[] { typeof(Coroutine) }), prefix: new HarmonyMethod(typeof(TeleportPatchTests), nameof(StopCoroutineStub)));
  }

  [TearDown]
  public void TearDown()
  {
    ClearStaticPatchState();
    RailServiceRegistry.Reset();
    ZdoById.Clear();
    ViewByZdo.Clear();
    GoById.Clear();
    GetZdoOverrides.Clear();
    CapturedCoroutines.Clear();
    StoppedCoroutines.Clear();

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore cleanup errors */ }
    }
    _createdZdos.Clear();

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZoneSystemInstanceField.SetValue(null, _prevZoneSystem);
    ZdoWatchController.Instance = _prevZdoWatch!;
    Player.m_localPlayer = _prevLocalPlayer;

    _harmony.UnpatchAll(_harmony.Id);
    _physics.Reset();
    _unity.Dispose();
  }

  private static void ClearStaticPatchState()
  {
    Teleport_Patch.m_teleportTarget.Clear();
    ((IDictionary)TeleportStateDictField.GetValue(null)!).Clear();
    ((IDictionary)ActiveCoroutinesDictField.GetValue(null)!).Clear();
  }

  private static readonly FieldInfo ZdoPositionField =
    AccessTools.Field(typeof(ZDO), "m_position")!;

  private ZDO CreateZdo(uint id, long ownerId = 100L, Vector3 pos = default, Quaternion? rot = null)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(10L, id);
    if (ownerId != 0L) zdo.SetOwner(ownerId);
    ZdoPositionField.SetValue(zdo, pos);
    zdo.SetRotation(rot ?? Quaternion.identity);
    ZdoById[zdo.m_uid] = zdo;
    _createdZdos.Add(zdo);
    return zdo;
  }

  private ZNetView AttachZNetView(GameObject go, ZDO? zdo, bool registerInScene = true)
  {
    var nv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    ZNetViewZdoField.SetValue(nv, zdo);
    if (registerInScene && zdo != null)
    {
      ViewByZdo[zdo] = nv;
    }
    return nv;
  }

  private (GameObject go, Player player, ZNetView nview, ZDO zdo, Rigidbody body) CreatePlayer(
    uint zdoId = 500u,
    bool isLocal = true,
    long ownerId = 100L,
    bool withBody = true)
  {
    var go = new GameObject($"Player_{zdoId}");
    go.SetActive(false);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    var zdo = CreateZdo(zdoId, ownerId);
    var nv = AttachZNetView(go, zdo, registerInScene: false);
    CharacterNViewField.SetValue(player, nv);
    GoById[zdo.m_uid] = go;

    Rigidbody? body = null;
    if (withBody)
    {
      body = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
      _unity.Registry.RegisterComponent(go, body);
      body.isKinematic = false;
      CharacterBodyField.SetValue(player, body);
    }

    if (isLocal) Player.m_localPlayer = player;
    return (go, player, nv, zdo, body!);
  }

  private (GameObject go, TeleportWorld tp, ZNetView nview, ZDO zdo) CreatePortal(
    uint zdoId,
    float exitDistance = 2f,
    Vector3 pos = default,
    Quaternion? rot = null)
  {
    var go = new GameObject($"Portal_{zdoId}");
    go.transform.position = pos;
    go.transform.rotation = rot ?? Quaternion.identity;
    var zdo = CreateZdo(zdoId, 100L, pos, rot ?? Quaternion.identity);
    var nv = AttachZNetView(go, zdo);
    var tp = (TeleportWorld)FormatterServices.GetUninitializedObject(typeof(TeleportWorld));
    _unity.Registry.RegisterComponent(go, tp);
    AccessTools.Field(typeof(TeleportWorld), "m_nview")!.SetValue(tp, nv);
    tp.m_exitDistance = exitDistance;
    return (go, tp, nv, zdo);
  }

  private (GameObject rootGo, global::ValheimVehicles.Components.VehicleManager manager, ZNetView nview, ZDO zdo, VehiclePiecesController pieces, VehicleOnboardController onboard)
    CreateVehicle(int persistentId, uint zdoId, Vector3 pos, Quaternion? rot = null, bool registerView = true, bool ready = true)
  {
    var rootGo = new GameObject($"ValheimVehicles_Vehicle_{persistentId}");
    rootGo.transform.position = pos;
    rootGo.transform.rotation = rot ?? Quaternion.identity;

    var zdo = CreateZdo(zdoId, 100L, pos, rot ?? Quaternion.identity);
    _registry.Register(persistentId, zdo.m_uid);
    var nv = AttachZNetView(rootGo, zdo, registerInScene: registerView);

    var manager = (global::ValheimVehicles.Components.VehicleManager)FormatterServices.GetUninitializedObject(typeof(global::ValheimVehicles.Components.VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    manager.m_nview = nv;
    manager.m_zdo = zdo;

    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(new GameObject($"Pieces_{persistentId}"), pieces);
    pieces.IsInitialPieceActivationComplete = ready;
    PendingPiecesStateProp.SetValue(pieces, ready ? PendingPieceStateEnum.Complete : PendingPieceStateEnum.Running);

    var onboard = (VehicleOnboardController)FormatterServices.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(new GameObject($"Onboard_{persistentId}"), onboard);

    manager.PiecesController = pieces;
    manager.OnboardController = onboard;
    return (rootGo, manager, nv, zdo, pieces, onboard);
  }

  private static object CreateTeleportTargetState(
    ZDOID portalId,
    int parentVehicleId,
    Vector3 localPos = default,
    Quaternion? localRot = null,
    float exitDistance = 1f,
    bool useDirectOffset = false)
  {
    return Activator.CreateInstance(
      TeleportTargetStateType,
      portalId,
      parentVehicleId,
      localPos,
      localRot ?? Quaternion.identity,
      exitDistance,
      useDirectOffset)!;
  }

  private static Vector3 InvokeGetTeleportTargetPos(Player? player)
  {
    var mi = typeof(Teleport_Patch).GetMethod("GetTeleportTargetPos", BindingFlags.Static | BindingFlags.NonPublic)!;
    return (Vector3)mi.Invoke(null, new object?[] { player })!;
  }

  private static void InvokeSetIsTeleporting(Player player, bool isTeleporting)
  {
    var mi = typeof(Teleport_Patch).GetMethod("SetIsTeleporting", BindingFlags.Static | BindingFlags.NonPublic)!;
    mi.Invoke(null, new object?[] { player, isTeleporting });
  }

  private static void InvokeSyncPlayerAndReference(Player? player, Vector3 livePos, Quaternion? liveRot = null)
  {
    var mi = typeof(Teleport_Patch).GetMethod("SyncPlayerAndReference", BindingFlags.Static | BindingFlags.NonPublic)!;
    mi.Invoke(null, new object?[] { player, livePos, liveRot });
  }

  private static void InvokeClearTeleportTracking(Player? player)
  {
    var mi = typeof(Teleport_Patch).GetMethod("ClearTeleportTracking", BindingFlags.Static | BindingFlags.NonPublic)!;
    mi.Invoke(null, new object?[] { player });
  }

  private static bool InvokeTryResolveVehiclePortalExit(
    object state,
    out global::ValheimVehicles.Components.VehicleManager? vehicleManager,
    out Vector3 liveExitPos,
    out Quaternion liveExitRot)
  {
    var mi = typeof(Teleport_Patch).GetMethod("TryResolveVehiclePortalExit", BindingFlags.Static | BindingFlags.NonPublic)!;
    var args = new object?[] { state, null, Vector3.zero, Quaternion.identity };
    var result = (bool)mi.Invoke(null, args)!;
    vehicleManager = (global::ValheimVehicles.Components.VehicleManager?)args[1];
    liveExitPos = (Vector3)args[2]!;
    liveExitRot = (Quaternion)args[3]!;
    return result;
  }

  private static IEnumerator InvokeTrackVehiclePortalArrival(Player? player, object state)
  {
    var mi = typeof(Teleport_Patch).GetMethod("TrackVehiclePortalArrival", BindingFlags.Static | BindingFlags.NonPublic)!;
    return (IEnumerator)mi.Invoke(null, new object?[] { player, state })!;
  }

  [Test]
  public void TeleportToObject_CoversNullFailedVanillaAndVehicleTrackingPaths()
  {
    // Null player -> no-op returns false
    Assert.That(Teleport_Patch.TeleportToObject(null!, Vector3.one, Quaternion.identity, new ZDOID(1, 2), 10), Is.False);
    Assert.That(_teleportToCalls, Is.EqualTo(0));

    var parentGo = new GameObject("SourceVehicle");
    var (_, player, _, _, _) = CreatePlayer(501u, isLocal: true);
    player.transform.SetParent(parentGo.transform, false);

    // Failed TeleportTo does not track and returns false
    _teleportToReturnValue = false;
    var portalId = new ZDOID(10, 99);
    Assert.That(Teleport_Patch.TeleportToObject(player, new Vector3(100f, 0f, 0f), Quaternion.identity, portalId, parentVehicleId: 42), Is.False);
    Assert.That(_sawNullParentDuringTeleportTo, Is.True);
    Assert.That(Teleport_Patch.m_teleportTarget, Is.Empty);

    // Non-vehicle portal clears any prior tracking and returns true
    _teleportToReturnValue = true;
    Teleport_Patch.m_teleportTarget[player] = portalId;
    Assert.That(Teleport_Patch.TeleportToObject(player, new Vector3(20f, 0f, 0f), Quaternion.identity, portalId, parentVehicleId: 0), Is.True);
    Assert.That(Teleport_Patch.m_teleportTarget.ContainsKey(player), Is.False);

    // Vehicle portal tracks state with default localPortalRot -> Quaternion.identity and does NOT jump ZNet ref pos prematurely (#393)
    _znet.SetReferencePosition(Vector3.zero);
    Assert.That(Teleport_Patch.TeleportToObject(player, new Vector3(50f, 5f, 0f), Quaternion.identity, portalId, parentVehicleId: 42, localPortalPos: Vector3.forward, localPortalRot: default, exitDistance: 2.5f), Is.True);
    Assert.That(Teleport_Patch.m_teleportTarget[player], Is.EqualTo(portalId));
    Assert.That(_znet.GetReferencePosition(), Is.EqualTo(Vector3.zero));

    // Explicit non-default localPortalRot also leaves ZNet ref pos unchanged until UpdateTeleport syncs both together
    var customRot = Quaternion.Euler(0f, 90f, 0f);
    Teleport_Patch.TeleportToObject(player, new Vector3(50.5f, 5f, 0f), customRot, portalId, parentVehicleId: 42, localPortalPos: Vector3.right, localPortalRot: customRot, exitDistance: 3f);
    Assert.That(_znet.GetReferencePosition(), Is.EqualTo(Vector3.zero));

    // Non-local player does not modify ZNet reference position
    var (_, remotePlayer, _, _, _) = CreatePlayer(502u, isLocal: false);
    Teleport_Patch.TeleportToObject(remotePlayer, new Vector3(500f, 0f, 0f), Quaternion.identity, portalId, parentVehicleId: 42);
    Assert.That(_znet.GetReferencePosition(), Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void TeleportToActivePosition_GuardsInvalidReferencesAndRoutesVanillaVsVehiclePortals()
  {
    var (_, sourceTp, sourceNv, sourceZdo) = CreatePortal(100u, exitDistance: 2f);
    var (_, player, _, playerZdo, _) = CreatePlayer(101u, isLocal: true);

    // Null / invalid guards
    Teleport_Patch.TeleportToActivePosition(null!, playerZdo.m_uid);
    var tpNviewField = AccessTools.Field(typeof(TeleportWorld), "m_nview")!;
    tpNviewField.SetValue(sourceTp, null);
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);
    tpNviewField.SetValue(sourceTp, sourceNv);
    ZNetViewZdoField.SetValue(sourceNv, null);
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);
    ZNetViewZdoField.SetValue(sourceNv, sourceZdo);

    // Missing ZDOMan / ZNetScene
    ZdoManInstanceField.SetValue(null, null);
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);
    ZdoManInstanceField.SetValue(null, _zdoMan);
    ZNetSceneInstanceField.SetValue(null, null);
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);
    ZNetSceneInstanceField.SetValue(null, _netScene);

    // No portal connection -> returns
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);

    // Connect source to target portal (vanilla, parentVehicleId = 0)
    var (targetGo, targetTp, targetNv, targetZdo) = CreatePortal(102u, exitDistance: 2f, pos: new Vector3(30f, 4f, 40f));
    sourceZdo.SetConnection(ZDOExtraData.ConnectionType.Portal, targetZdo.m_uid);

    // Missing playerGo and GameObject without Player component
    Teleport_Patch.TeleportToActivePosition(sourceTp, new ZDOID(99, 99));
    var rockGo = new GameObject("NotAPlayer");
    var rockId = new ZDOID(99, 100);
    GoById[rockId] = rockGo;
    Teleport_Patch.TeleportToActivePosition(sourceTp, rockId);
    Assert.That(_teleportToCalls, Is.EqualTo(0));

    // Vanilla portal with loaded view
    var shipParent = new GameObject("OldParent");
    player.transform.SetParent(shipParent.transform, false);
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);
    Assert.That(_teleportToCalls, Is.EqualTo(1));
    Assert.That(_sawNullParentDuringTeleportTo, Is.True);
    Assert.That(_lastTeleportPos, Is.EqualTo(new Vector3(30f, 5f, 42f)));

    // Vanilla portal with unloaded view (ZDO fallback)
    ViewByZdo.Remove(targetZdo);
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);
    Assert.That(_teleportToCalls, Is.EqualTo(2));

    // Vehicle portal resolving via TryResolveVehiclePortalExit
    var (vehicleGo, _, _, _, _, _) = CreateVehicle(77, 103u, new Vector3(200f, 10f, 0f));
    targetZdo.Set(VehicleZdoVars.MBParentId, 77);
    targetZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(0f, 2f, 5f));
    targetZdo.Set(VehicleZdoVars.MBRotationHash, Quaternion.identity);
    ViewByZdo[targetZdo] = targetNv;
    targetGo.transform.SetParent(vehicleGo.transform, false);
    targetGo.transform.localPosition = new Vector3(0f, 2f, 5f);
    targetGo.transform.position = new Vector3(200f, 12f, 5f);
    targetGo.transform.rotation = Quaternion.identity;
    targetTp.m_exitDistance = 2f;

    player.transform.SetParent(shipParent.transform, false);
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);
    Assert.That(_teleportToCalls, Is.EqualTo(3));
    Assert.That(_lastTeleportPos, Is.EqualTo(new Vector3(200f, 13f, 7f)));
    Assert.That(Teleport_Patch.m_teleportTarget[player], Is.EqualTo(targetZdo.m_uid));

    // Vehicle portal fallback when TryResolveVehiclePortalExit returns false (second GetZDO returns null and no vehicle)
    targetZdo.Set(VehicleZdoVars.MBParentId, 999);
    GetZdoOverrides.Enqueue(targetZdo);
    GetZdoOverrides.Enqueue(null);
    Teleport_Patch.TeleportToActivePosition(sourceTp, playerZdo.m_uid);
    Assert.That(_teleportToCalls, Is.EqualTo(4));
    Assert.That(_lastTeleportPos, Is.EqualTo(new Vector3(30f, 5f, 42f)));

    // Player_TeleportTo delegates to TeleportToActivePosition and returns true
    var res = Teleport_Patch.Player_TeleportTo(player, Vector3.zero, Quaternion.identity, true, sourceTp);
    Assert.That(res, Is.True);
    Assert.That(_teleportToCalls, Is.EqualTo(5));
  }

  [Test]
  public void Transpilers_RewriteExpectedInstructionsAndHandleMissingTargets()
  {
    var teleportToMethod = AccessTools.Method(typeof(Character), "TeleportTo");
    var instructionsWithCall = new[]
    {
      new CodeInstruction(OpCodes.Ldloc_0),
      new CodeInstruction(OpCodes.Callvirt, teleportToMethod),
      new CodeInstruction(OpCodes.Ret)
    };

    var patchedTeleport = Teleport_Patch.TeleportWorld_Teleport(instructionsWithCall).ToList();
    Assert.That(patchedTeleport.Count, Is.EqualTo(4));
    Assert.That(patchedTeleport[1].opcode, Is.EqualTo(OpCodes.Ldarg_0));
    Assert.That(patchedTeleport[2].Calls(AccessTools.Method(typeof(Teleport_Patch), nameof(Teleport_Patch.Player_TeleportTo))), Is.True);

    // No matching call logs warning and leaves instructions intact
    var instructionsWithoutCall = new[] { new CodeInstruction(OpCodes.Nop), new CodeInstruction(OpCodes.Ret) };
    var unchanged = Teleport_Patch.TeleportWorld_Teleport(instructionsWithoutCall).ToList();
    Assert.That(unchanged.Count, Is.EqualTo(2));

    // Player_UpdateTeleport transpiler replaces both field load and store
    var updateInstructions = new[]
    {
      new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(Player), "m_teleportTargetPos")),
      new CodeInstruction(OpCodes.Stfld, AccessTools.Field(typeof(Player), "m_teleporting")),
      new CodeInstruction(OpCodes.Ret)
    };
    var patchedUpdate = Teleport_Patch.Player_UpdateTeleport(updateInstructions).ToList();
    Assert.That(patchedUpdate[0].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(((MethodInfo)patchedUpdate[0].operand).Name, Is.EqualTo("GetTeleportTargetPos"));
    Assert.That(patchedUpdate[1].opcode, Is.EqualTo(OpCodes.Call));
    Assert.That(((MethodInfo)patchedUpdate[1].operand).Name, Is.EqualTo("SetIsTeleporting"));
  }

  [Test]
  public void TryResolveVehiclePortalExit_CoversAllPriorityTiersAndRailServiceRegistry()
  {
    var stateNoWorld = CreateTeleportTargetState(new ZDOID(10, 1), 10);
    ZdoManInstanceField.SetValue(null, null);
    Assert.That(InvokeTryResolveVehiclePortalExit(stateNoWorld, out _, out _, out _), Is.False);
    ZdoManInstanceField.SetValue(null, _zdoMan);

    // Tier 1a: portal mounted on loaded vehicle WITH TeleportWorld component
    var (vehGo, vehMgr, _, vehZdo, _, _) = CreateVehicle(10, 200u, new Vector3(10f, 0f, 0f), registerView: true);
    var (portalGo, portalTp, portalNv, portalZdo) = CreatePortal(201u, exitDistance: 4f, pos: new Vector3(10f, 1f, 2f));
    portalGo.transform.SetParent(vehGo.transform, true);
    var state = CreateTeleportTargetState(portalZdo.m_uid, 10, new Vector3(0f, 1f, 2f), Quaternion.identity, exitDistance: 1.5f);

    Assert.That(InvokeTryResolveVehiclePortalExit(state, out var vm1, out var pos1, out var rot1), Is.True);
    Assert.That(vm1, Is.SameAs(vehMgr));
    Assert.That(pos1, Is.EqualTo(new Vector3(10f, 2f, 6f)));
    Assert.That(rot1, Is.EqualTo(Quaternion.identity));

    // Tier 1b: portal mounted on loaded vehicle WITHOUT TeleportWorld component
    var barePortalGo = new GameObject("BarePortal");
    barePortalGo.transform.SetParent(vehGo.transform, false);
    barePortalGo.transform.position = new Vector3(15f, 3f, 4f);
    var barePortalZdo = CreateZdo(202u, 100L, new Vector3(15f, 3f, 4f));
    AttachZNetView(barePortalGo, barePortalZdo, registerInScene: true);
    var bareState = CreateTeleportTargetState(barePortalZdo.m_uid, 10, Vector3.zero, Quaternion.identity, 2f);
    Assert.That(InvokeTryResolveVehiclePortalExit(bareState, out _, out var pos1b, out _), Is.True);
    Assert.That(pos1b, Is.EqualTo(new Vector3(15f, 3f, 4f)));

    // Tier 2: loaded vehicle ZNetView, portal NOT mounted as child
    portalGo.transform.SetParent(null, true);
    Assert.That(InvokeTryResolveVehiclePortalExit(state, out _, out var pos2, out _), Is.True);
    Assert.That(pos2, Is.EqualTo(new Vector3(10f, 2f, 3.5f)));

    // Tier 3a: unloaded vehicle ZDO + RailServiceRegistry.TryResolveRailVehiclePose returns true
    ViewByZdo.Remove(vehZdo);
    vehZdo.Set(RailZdoVars.RailCarId, "rail-car-42");
    var railService = Substitute.For<IRailNetworkService>();
    var expectedRailPos = new Vector3(500f, 20f, 300f);
    var expectedRailRot = Quaternion.identity;
    railService.TryResolveRailVehiclePose(
        "rail-car-42",
        vehZdo.m_uid.UserID,
        vehZdo.m_uid.ID,
        _fakeZNetTime.Ticks,
        vehZdo.GetPosition(),
        out Arg.Any<Vector3>(),
        out Arg.Any<Quaternion>())
      .Returns(call =>
      {
        call[5] = expectedRailPos;
        call[6] = expectedRailRot;
        return true;
      });
    RailServiceRegistry.Register(railService);

    Assert.That(InvokeTryResolveVehiclePortalExit(state, out _, out var pos3a, out _), Is.True);
    Assert.That(pos3a, Is.EqualTo(new Vector3(500f, 22f, 303.5f)));

    // Tier 3b: unloaded vehicle ZDO + RailServiceRegistry returns false -> falls back to vehicle ZDO pose
    RailServiceRegistry.Reset();
    Assert.That(InvokeTryResolveVehiclePortalExit(state, out _, out var pos3b, out _), Is.True);
    Assert.That(pos3b, Is.EqualTo(new Vector3(10f, 2f, 3.5f)));

    // Tier 4: no vehicle ZDO, falls back to portal ZDO pose
    var orphanState = CreateTeleportTargetState(portalZdo.m_uid, 888, Vector3.zero, Quaternion.identity, 2f);
    Assert.That(InvokeTryResolveVehiclePortalExit(orphanState, out _, out var pos4, out _), Is.True);
    Assert.That(pos4, Is.EqualTo(new Vector3(10f, 2f, 4f)));

    // Tier 5: nothing valid -> returns false
    var deadState = CreateTeleportTargetState(new ZDOID(777, 777), 888);
    Assert.That(InvokeTryResolveVehiclePortalExit(deadState, out _, out _, out _), Is.False);
  }

  [Test]
  public void GetTeleportTargetPos_And_SyncPlayerAndReference_HandleOwnedUnownedAndInvalidStates()
  {
    Assert.That(InvokeGetTeleportTargetPos(null), Is.EqualTo(Vector3.zero));

    var (_, player, _, playerZdo, _) = CreatePlayer(300u, isLocal: true, ownerId: 100L);
    var fallbackPos = new Vector3(5f, 6f, 7f);
    PlayerTeleportTargetPosField.SetValue(player, fallbackPos);

    // Untracked player returns existing target pos
    Assert.That(InvokeGetTeleportTargetPos(player), Is.EqualTo(fallbackPos));

    // Tracked player with unresolved exit returns existing target pos
    var stateDict = (IDictionary)TeleportStateDictField.GetValue(null)!;
    stateDict[player] = CreateTeleportTargetState(new ZDOID(99, 99), 999);
    Assert.That(InvokeGetTeleportTargetPos(player), Is.EqualTo(fallbackPos));

    // Tracked player with resolved exit updates target pos, reference pos, and owned ZDO pos
    CreateVehicle(55, 301u, new Vector3(100f, 10f, 50f));
    stateDict[player] = CreateTeleportTargetState(new ZDOID(99, 99), 55, Vector3.zero, Quaternion.identity, 2f);
    var live = InvokeGetTeleportTargetPos(player);
    Assert.That(live, Is.EqualTo(new Vector3(100f, 11f, 52f)));
    Assert.That((Vector3)PlayerTeleportTargetPosField.GetValue(player)!, Is.EqualTo(live));
    Assert.That(_znet.GetReferencePosition(), Is.EqualTo(live));
    Assert.That(playerZdo.GetPosition(), Is.EqualTo(live));

    // Non-finite livePos is ignored cleanly
    InvokeSyncPlayerAndReference(player, new Vector3(float.NaN, 0f, 0f));
    Assert.That((Vector3)PlayerTeleportTargetPosField.GetValue(player)!, Is.EqualTo(live));

    // Non-owner player ZDO is not mutated; reference position threshold skips small move
    playerZdo.SetOwner(99999L);
    var closePos = live + new Vector3(0.5f, 0f, 0f);
    InvokeSyncPlayerAndReference(player, closePos);
    Assert.That(_znet.GetReferencePosition(), Is.EqualTo(live));
    var nextPos = new Vector3(150f, 10f, 50f);
    InvokeSyncPlayerAndReference(player, nextPos);
    Assert.That(_znet.GetReferencePosition(), Is.EqualTo(nextPos));
    Assert.That(playerZdo.GetPosition(), Is.EqualTo(live));

    // Non-local player does not move ZNet reference position
    Player.m_localPlayer = null;
    InvokeSyncPlayerAndReference(player, new Vector3(999f, 0f, 0f));
    Assert.That(_znet.GetReferencePosition(), Is.EqualTo(nextPos));
    Player.m_localPlayer = player;

    // ClearTeleportTracking(null) is a safe no-op
    Assert.DoesNotThrow(() => InvokeClearTeleportTracking(null));
  }

  [Test]
  public void SetIsTeleporting_StopsPriorCoroutineAndStartsArrivalTracking()
  {
    var (_, player, _, _, _) = CreatePlayer(400u, isLocal: true);
    var stateDict = (IDictionary)TeleportStateDictField.GetValue(null)!;
    var activeDict = (IDictionary)ActiveCoroutinesDictField.GetValue(null)!;

    // isTeleporting = true does not start coroutine
    stateDict[player] = CreateTeleportTargetState(new ZDOID(1, 1), 10);
    InvokeSetIsTeleporting(player, true);
    Assert.That((bool)PlayerTeleportingField.GetValue(player)!, Is.True);
    Assert.That(CapturedCoroutines, Is.Empty);

    // isTeleporting = false with existing coroutine stops previous and starts new
    var priorCoroutine = (Coroutine)FormatterServices.GetUninitializedObject(typeof(Coroutine));
    activeDict[player] = priorCoroutine;
    InvokeSetIsTeleporting(player, false);
    Assert.That((bool)PlayerTeleportingField.GetValue(player)!, Is.False);
    Assert.That(StoppedCoroutines, Does.Contain(priorCoroutine));
    Assert.That(CapturedCoroutines.Count, Is.EqualTo(1));

    // isTeleporting = false without tracked state does nothing
    ClearStaticPatchState();
    InvokeSetIsTeleporting(player, false);
    Assert.That(CapturedCoroutines.Count, Is.EqualTo(1));
  }

  [Test]
  public void TrackVehiclePortalArrival_HandlesReadyDelayedMissingAndDestroyedCases()
  {
    // Case 1: missing ZoneSystem yields immediately and restores body.isKinematic
    var (_, player1, _, _, body1) = CreatePlayer(600u, isLocal: true, withBody: true);
    body1.isKinematic = false;
    var stateMissing = CreateTeleportTargetState(new ZDOID(1, 1), 999);
    ZoneSystemInstanceField.SetValue(null, null);
    var e1 = InvokeTrackVehiclePortalArrival(player1, stateMissing);
    while (e1.MoveNext()) { }
    Assert.That(body1.isKinematic, Is.False);
    ZoneSystemInstanceField.SetValue(null, _zoneSystem);

    // Case 2: unresolved vehicle breaks cleanly without calling AddPlayerToLocalShip
    var (_, player2, _, _, body2) = CreatePlayer(601u, isLocal: true, withBody: true);
    var e2 = InvokeTrackVehiclePortalArrival(player2, stateMissing);
    while (e2.MoveNext()) { }
    Assert.That(_addPlayerToLocalShipCalls, Is.EqualTo(0));
    Assert.That(body2.isKinematic, Is.False);

    // Case 3: vehicle not ready on tick 1 -> yields WaitForFixedUpdate -> ready on tick 2 -> boards ship
    var (_, _, _, _, pieces3, _) = CreateVehicle(33, 602u, new Vector3(80f, 5f, 20f), ready: false);
    var (_, player3, _, _, body3) = CreatePlayer(603u, isLocal: true, withBody: true);
    body3.isKinematic = false;
    _zoneLoaded = false;
    var state3 = CreateTeleportTargetState(new ZDOID(99, 99), 33, Vector3.zero, Quaternion.identity, 2f);
    var e3 = InvokeTrackVehiclePortalArrival(player3, state3);

    Assert.That(e3.MoveNext(), Is.True);
    Assert.That(e3.Current, Is.InstanceOf<WaitForFixedUpdate>());
    Assert.That(body3.isKinematic, Is.True);
    Assert.That(_pokeLocalZoneCalls, Is.EqualTo(1));

    // Mark vehicle ready via IsActivationComplete and load zone
    pieces3.IsInitialPieceActivationComplete = false;
    PendingPiecesStateProp.SetValue(pieces3, PendingPieceStateEnum.Complete);
    _zoneLoaded = true;
    Assert.That(e3.MoveNext(), Is.False);
    Assert.That(player3.transform.position, Is.EqualTo(new Vector3(80f, 6f, 22f)));
    Assert.That(_addPlayerToLocalShipCalls, Is.EqualTo(1));
    Assert.That(_lastAddedPlayerToShip, Is.SameAs(player3));
    Assert.That(body3.isKinematic, Is.False);

    // Case 4: player destroyed mid-coroutine exits cleanly (with null body as well)
    var (player4Go, player4, _, _, _) = CreatePlayer(604u, isLocal: true, withBody: false);
    var e4 = InvokeTrackVehiclePortalArrival(player4, state3);
    _zoneLoaded = false;
    PendingPiecesStateProp.SetValue(pieces3, PendingPieceStateEnum.Running);
    Assert.That(e4.MoveNext(), Is.True);
    UnityEngine.Object.Destroy(player4Go);
    Assert.That(e4.MoveNext(), Is.False);

    // Case 5: standalone beacon (vehicleManager == null) finishes immediately once zone is loaded and skips AddPlayerToLocalShip
    _addPlayerToLocalShipCalls = 0;
    _zoneLoaded = true;
    var beaconOnlyZdo = CreateZdo(605u, 100L, new Vector3(120f, 8f, -40f));
    _registry.Register(-905, beaconOnlyZdo.m_uid);
    var beaconState = CreateTeleportTargetState(beaconOnlyZdo.m_uid, -905, Vector3.zero, Quaternion.identity, 0f, useDirectOffset: true);
    var (_, player5, _, _, body5) = CreatePlayer(606u, isLocal: true, withBody: true);
    body5.isKinematic = false;
    var e5 = InvokeTrackVehiclePortalArrival(player5, beaconState);
    Assert.That(e5.MoveNext(), Is.False);
    Assert.That(_addPlayerToLocalShipCalls, Is.EqualTo(0));
    Assert.That(player5.transform.position, Is.EqualTo(new Vector3(120f, 8f, -40f)));
    Assert.That(body5.isKinematic, Is.False);
  }

  [Test]
  public void TeleportToVehicle_UsesLiveTeleportPointAndDirectVehicleOffsetsWithoutExtraVerticalClearance()
  {
    // Null player or invalid vehicle id (0) -> returns false
    var (_, player, _, _, _) = CreatePlayer(700u, isLocal: true);
    Assert.That(Teleport_Patch.TeleportToVehicle(null!, Vector3.zero, Quaternion.identity, 10, Vector3.zero), Is.False);
    Assert.That(Teleport_Patch.TeleportToVehicle(player, Vector3.zero, Quaternion.identity, 0, Vector3.zero), Is.False);
    Assert.That(_teleportToCalls, Is.EqualTo(0));

    // Negative persistent vehicle ID (produced ~50% of the time by ZdoUtils.ZdoIdToId) MUST be accepted
    var (_, negVehMgr, _, _, _, _) = CreateVehicle(-205432, 709u, new Vector3(-50f, 5f, -50f), registerView: true);
    _teleportToReturnValue = false;
    Assert.That(Teleport_Patch.TeleportToVehicle(player, new Vector3(-50f, 5f, -50f), Quaternion.identity, -205432, Vector3.zero), Is.False);
    Assert.That(_teleportToCalls, Is.EqualTo(1));
    _teleportToReturnValue = true;
    Assert.That(Teleport_Patch.TeleportToVehicle(player, new Vector3(-50f, 5f, -50f), Quaternion.identity, -205432, Vector3.zero), Is.True);
    Assert.That(_teleportToCalls, Is.EqualTo(2));
    var negState = ((IDictionary)TeleportStateDictField.GetValue(null)!)[player]!;
    Assert.That(InvokeTryResolveVehiclePortalExit(negState, out var resolvedNegVm, out _, out _), Is.True);
    Assert.That(resolvedNegVm, Is.SameAs(negVehMgr));
    ClearStaticPatchState();
    _teleportToCalls = 0;

    var (vehGo, vehMgr, _, vehZdo, _, _) = CreateVehicle(88, 701u, new Vector3(100f, 10f, 200f), registerView: true);
    var beaconGo = new GameObject("vehicle_recall_beacon");
    beaconGo.transform.SetParent(vehGo.transform, false);
    beaconGo.transform.position = new Vector3(102f, 10f, 205f);
    var teleportPointGo = new GameObject("teleport_point");
    teleportPointGo.transform.SetParent(beaconGo.transform, false);
    teleportPointGo.transform.position = new Vector3(102f, 11.029f, 204f);
    teleportPointGo.transform.rotation = new Quaternion(0f, 1f, 0f, 0f);

    var beaconZdo = CreateZdo(702u, 100L, beaconGo.transform.position);
    AttachZNetView(beaconGo, beaconZdo, registerInScene: true);

    var sourceParent = new GameObject("OldShip");
    player.transform.SetParent(sourceParent.transform, false);

    _znet.SetReferencePosition(Vector3.zero);
    var teleported = Teleport_Patch.TeleportToVehicle(
      player,
      new Vector3(102f, 11.029f, 204f),
      Quaternion.identity,
      88,
      new Vector3(2f, 1.029f, 4f),
      Quaternion.identity,
      beaconZdo.m_uid);

    Assert.That(teleported, Is.True);

    Assert.That(_teleportToCalls, Is.EqualTo(1));
    Assert.That(_sawNullParentDuringTeleportTo, Is.True);
    Assert.That(Teleport_Patch.m_teleportTarget[player], Is.EqualTo(beaconZdo.m_uid));
    Assert.That(_znet.GetReferencePosition(), Is.EqualTo(Vector3.zero));

    // Mounted beacon resolves directly to its teleport_point child world pose
    var stateDict = (IDictionary)TeleportStateDictField.GetValue(null)!;
    var state = stateDict[player]!;
    Assert.That(InvokeTryResolveVehiclePortalExit(state, out var vm1, out var pos1, out var rot1), Is.True);
    Assert.That(vm1, Is.SameAs(vehMgr));
    Assert.That(pos1.x, Is.EqualTo(102f).Within(1e-4f));
    Assert.That(pos1.y, Is.EqualTo(11.029f).Within(1e-4f));
    Assert.That(pos1.z, Is.EqualTo(204f).Within(1e-4f));
    Assert.That(Mathf.Abs(Quaternion.Dot(rot1, teleportPointGo.transform.rotation)), Is.EqualTo(1f).Within(1e-4f));

    // Loaded vehicle before beacon mounts uses direct offset (no extra +1m Y)
    beaconGo.transform.SetParent(null, true);
    Assert.That(InvokeTryResolveVehiclePortalExit(state, out _, out var pos2, out _), Is.True);
    Assert.That(pos2.x, Is.EqualTo(102f).Within(1e-4f));
    Assert.That(pos2.y, Is.EqualTo(11.029f).Within(1e-4f));
    Assert.That(pos2.z, Is.EqualTo(204f).Within(1e-4f));

    // Unloaded vehicle ZDO + rail pose uses direct offset (no extra +1m Y)
    ViewByZdo.Remove(vehZdo);
    vehZdo.Set(RailZdoVars.RailCarId, "rail-beacon-car");
    var railService = Substitute.For<IRailNetworkService>();
    railService.TryResolveRailVehiclePose(
        "rail-beacon-car",
        vehZdo.m_uid.UserID,
        vehZdo.m_uid.ID,
        _fakeZNetTime.Ticks,
        vehZdo.GetPosition(),
        out Arg.Any<Vector3>(),
        out Arg.Any<Quaternion>())
      .Returns(call =>
      {
        call[5] = new Vector3(300f, 20f, 400f);
        call[6] = Quaternion.identity;
        return true;
      });
    RailServiceRegistry.Register(railService);
    Assert.That(InvokeTryResolveVehiclePortalExit(state, out _, out var pos3, out _), Is.True);
    Assert.That(pos3.x, Is.EqualTo(302f).Within(1e-4f));
    Assert.That(pos3.y, Is.EqualTo(21.029f).Within(1e-4f));
    Assert.That(pos3.z, Is.EqualTo(404f).Within(1e-4f));

    // Unloaded vehicle ZDO fallback without rail service also uses direct offset
    RailServiceRegistry.Reset();
    Assert.That(InvokeTryResolveVehiclePortalExit(state, out _, out var pos4, out _), Is.True);
    Assert.That(pos4.x, Is.EqualTo(102f).Within(1e-4f));
    Assert.That(pos4.y, Is.EqualTo(11.029f).Within(1e-4f));
    Assert.That(pos4.z, Is.EqualTo(204f).Within(1e-4f));
  }

  [Test]
  public void TeleportToVehicle_FullyDetachesPlayerFromSourceVehicleOnboardState()
  {
    var (_, _, _, _, srcPieces, srcOnboard) = CreateVehicle(21, 801u, new Vector3(10f, 5f, 10f), registerView: true);
    var srcMovement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(srcPieces.gameObject, srcMovement);
    srcPieces.m_tempPieces = new List<ZNetView>();
    typeof(VehiclePiecesController).GetField("m_prefabPieceDataItems", AnyMember)!.SetValue(
      srcPieces,
      new Dictionary<GameObject, global::ValheimVehicles.SharedScripts.PrefabPieceData>());
    srcPieces.OnboardController = srcOnboard;
    srcOnboard.PiecesController = srcPieces;
    srcOnboard.MovementController = srcMovement;
    srcOnboard.m_localPlayers = new HashSet<Player>();

    var lastGroundBodyField = typeof(Character).GetField("m_lastGroundBody", AnyMember)!;
    var (_, player, playerNv, _, playerBody) = CreatePlayer(802u, isLocal: true, ownerId: 100L, withBody: true);
    player.transform.SetParent(srcPieces.transform, false);
    lastGroundBodyField.SetValue(player, playerBody);
    player.InNumShipVolumes = 1;
    srcOnboard.m_localPlayers.Add(player);
    srcPieces.m_tempPieces.Add(playerNv);
    ValheimBaseGameShip.s_currentShips.Add(srcMovement);
    VehicleOnboardController.CharacterOnboardDataItems[player.GetZDOID()] = new WaterZoneCharacterData(player, srcOnboard);

    try
    {
      var teleported = Teleport_Patch.TeleportToVehicle(
        player,
        new Vector3(200f, 15f, 300f),
        Quaternion.identity,
        99,
        new Vector3(1f, 0f, 2f));

      Assert.That(teleported, Is.True);
      Assert.That(player.transform.parent == null, Is.True);
      Assert.That((Rigidbody?)lastGroundBodyField.GetValue(player) == null, Is.True);
      Assert.That(player.InNumShipVolumes, Is.EqualTo(0));
      Assert.That(srcOnboard.m_localPlayers, Does.Not.Contain(player));
      Assert.That(srcPieces.m_tempPieces, Does.Not.Contain(playerNv));
      Assert.That(ValheimBaseGameShip.s_currentShips, Does.Not.Contain(srcMovement));
      Assert.That(VehicleOnboardController.CharacterOnboardDataItems.ContainsKey(player.GetZDOID()), Is.False);
    }
    finally
    {
      ValheimBaseGameShip.s_currentShips.Remove(srcMovement);
      VehicleOnboardController.CharacterOnboardDataItems.Remove(player.GetZDOID());
    }
  }

  [Test]
  public void TeleportToObject_And_ArrivalCoroutine_SyncRigidbodyPositionVelocityAndTransforms()
  {
    var (_, player, _, _, body) = CreatePlayer(810u, isLocal: true, ownerId: 100L, withBody: true);
    var originPos = new Vector3(1f, 2f, 3f);
    var destPos = new Vector3(100f, 10f, 50f);
    player.transform.position = originPos;
    body.position = originPos;
    body.isKinematic = false;
    body.linearVelocity = new Vector3(5f, 2f, -3f);
    body.angularVelocity = new Vector3(0f, 1f, 0f);
    _physics.ResetCounters();

    // GetTeleportTargetPos moves both transform.position and m_body.position, zeroes dynamic velocity, and calls Physics.SyncTransforms
    CreateVehicle(66, 811u, destPos, ready: false);
    var stateDict = (IDictionary)TeleportStateDictField.GetValue(null)!;
    var state = CreateTeleportTargetState(new ZDOID(99, 99), 66, Vector3.zero, Quaternion.identity, 2f);
    stateDict[player] = state;

    var live = InvokeGetTeleportTargetPos(player);
    var expected = new Vector3(100f, 11f, 52f);
    Assert.That(live, Is.EqualTo(expected));
    Assert.That(player.transform.position, Is.EqualTo(expected));
    Assert.That(body.position, Is.EqualTo(expected));
    Assert.That(body.linearVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(body.angularVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(_physics.SyncTransformsCalls, Is.GreaterThanOrEqualTo(1));

    // Arrival coroutine zeroes velocity before kinematic hold, keeps m_body.position synced, and re-syncs before restoring isKinematic = false
    player.transform.position = originPos;
    body.position = originPos;
    body.isKinematic = false;
    body.linearVelocity = new Vector3(4f, 0f, 4f);
    body.angularVelocity = new Vector3(1f, 0f, 0f);
    _zoneLoaded = true;
    _physics.ResetCounters();

    var e = InvokeTrackVehiclePortalArrival(player, state);
    while (e.MoveNext()) { }

    Assert.That(player.transform.position, Is.EqualTo(expected));
    Assert.That(body.position, Is.EqualTo(expected));
    Assert.That(body.isKinematic, Is.False);
    Assert.That(body.linearVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(body.angularVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(_physics.SyncTransformsCalls, Is.GreaterThanOrEqualTo(2));
  }

  [Test]
  public void VehiclePieceLocalRotation_And_PiecesContainerMountedBeacon_AlignToTeleportPointPose()
  {
    // Null / invalid / empty ZDO returns identity
    Assert.That(Teleport_Patch.GetVehiclePieceLocalRotation(null), Is.EqualTo(Quaternion.identity));
    var emptyZdo = CreateZdo(900u);
    Assert.That(Teleport_Patch.GetVehiclePieceLocalRotation(emptyZdo), Is.EqualTo(Quaternion.identity));

    // MBRotationVecHash (standard VehiclePiecesController storage) takes precedence over MBRotationHash
    var vecRotZdo = CreateZdo(901u);
    vecRotZdo.Set(VehicleZdoVars.MBRotationVecHash, new Vector3(0f, 90f, 0f));
    vecRotZdo.Set(VehicleZdoVars.MBRotationHash, Quaternion.identity);
    var resolvedFromVec = Teleport_Patch.GetVehiclePieceLocalRotation(vecRotZdo);
    var expectedYaw90 = TeleportTargetTrackingCore.FromEulerDegrees(new Vector3(0f, 90f, 0f));
    Assert.That(Mathf.Abs(Quaternion.Dot(resolvedFromVec, expectedYaw90)), Is.EqualTo(1f).Within(1e-4f));

    // Legacy / fabricated ZDO with only MBRotationHash falls back to quaternion value
    var quatOnlyZdo = CreateZdo(902u);
    var expectedYaw180 = TeleportTargetTrackingCore.FromEulerDegrees(new Vector3(0f, 180f, 0f));
    quatOnlyZdo.Set(VehicleZdoVars.MBRotationHash, expectedYaw180);
    var resolvedFromQuat = Teleport_Patch.GetVehiclePieceLocalRotation(quatOnlyZdo);
    Assert.That(Mathf.Abs(Quaternion.Dot(resolvedFromQuat, expectedYaw180)), Is.EqualTo(1f).Within(1e-4f));

    // FindTeleportPointChild handles null, missing, direct, and nested children
    Assert.That(Teleport_Patch.FindTeleportPointChild(null), Is.Null);
    var nestedRoot = new GameObject("NestedBeacon");
    Assert.That(Teleport_Patch.FindTeleportPointChild(nestedRoot.transform), Is.Null);
    var wrapper = new GameObject("Wrapper");
    wrapper.transform.SetParent(nestedRoot.transform, false);
    var nestedTp = new GameObject("teleport_point");
    nestedTp.transform.SetParent(wrapper.transform, false);
    Assert.That(Teleport_Patch.FindTeleportPointChild(nestedRoot.transform), Is.SameAs(nestedTp.transform));

    // Regression: in real ValheimVehicles, VehiclePiecesController is a separate root GameObject
    // (NOT a child of vehicleNv.transform). A recall beacon mounted on PiecesController with a
    // rotated vehicle + rotated beacon must resolve directly to teleport_point's live world pose.
    var vehicleRot = TeleportTargetTrackingCore.FromEulerDegrees(new Vector3(0f, 90f, 0f));
    var (_, vehMgr, _, _, pieces, _) = CreateVehicle(91, 903u, new Vector3(100f, 10f, 200f), vehicleRot, registerView: true);
    pieces.transform.position = new Vector3(100f, 10f, 200f);
    pieces.transform.rotation = vehicleRot;

    var beaconGo = new GameObject("ValheimVehicles_VehicleRecallBeacon");
    beaconGo.transform.SetParent(pieces.transform, false);
    beaconGo.transform.localPosition = new Vector3(2f, 0.5f, 3f);
    beaconGo.transform.localRotation = TeleportTargetTrackingCore.FromEulerDegrees(new Vector3(0f, 90f, 0f));
    var tpGo = new GameObject("teleport_point");
    tpGo.transform.SetParent(beaconGo.transform, false);
    tpGo.transform.localPosition = new Vector3(0f, 2.5f, -2f);
    tpGo.transform.localRotation = Quaternion.identity;

    // Verify beacon is NOT a child of vehicle root, yet IS recognized as mounted via PiecesController
    Assert.That(beaconGo.transform.IsChildOf(vehMgr.transform), Is.False);
    Assert.That(Teleport_Patch.IsTransformMountedOnVehicle(beaconGo.transform, vehMgr.transform, vehMgr), Is.True);
    Assert.That(Teleport_Patch.IsTransformMountedOnVehicle(null, vehMgr.transform, vehMgr), Is.False);

    var beaconZdo = CreateZdo(904u, 100L, beaconGo.transform.position, beaconGo.transform.rotation);
    AttachZNetView(beaconGo, beaconZdo, registerInScene: true);

    // Even if state carries an intentionally stale offset, mounted live teleport_point wins!
    var state = CreateTeleportTargetState(
      beaconZdo.m_uid,
      91,
      new Vector3(99f, 99f, 99f),
      Quaternion.identity,
      0f,
      useDirectOffset: true);

    Assert.That(InvokeTryResolveVehiclePortalExit(state, out var resolvedVm, out var exitPos, out var exitRot), Is.True);
    Assert.That(resolvedVm, Is.SameAs(vehMgr));
    // Vehicle (100,10,200) rot +90Y, beacon local (2,0.5,3) rot +90Y => world beacon (103,10.5,198) rot +180Y
    // teleport_point local (0,2.5,-2) rotated +180Y => (0,2.5,+2) => world (103, 13.0, 200)
    Assert.That(exitPos.x, Is.EqualTo(103f).Within(1e-3f));
    Assert.That(exitPos.y, Is.EqualTo(13f).Within(1e-3f));
    Assert.That(exitPos.z, Is.EqualTo(200f).Within(1e-3f));
    Assert.That(Mathf.Abs(Quaternion.Dot(exitRot, expectedYaw180)), Is.EqualTo(1f).Within(1e-3f));

    // Verify GetTeleportTargetPos and TrackVehiclePortalArrival apply BOTH position and upright yaw rotation
    var (_, player, _, _, body) = CreatePlayer(905u, isLocal: true, ownerId: 100L, withBody: true);
    var stateDict = (IDictionary)TeleportStateDictField.GetValue(null)!;
    stateDict[player] = state;
    var livePos = InvokeGetTeleportTargetPos(player);
    Assert.That(livePos.x, Is.EqualTo(103f).Within(1e-3f));
    Assert.That(livePos.z, Is.EqualTo(200f).Within(1e-3f));
    Assert.That(Mathf.Abs(Quaternion.Dot(player.transform.rotation, expectedYaw180)), Is.EqualTo(1f).Within(1e-3f));
    Assert.That(Mathf.Abs(Quaternion.Dot(body.rotation, expectedYaw180)), Is.EqualTo(1f).Within(1e-3f));
    var teleportTargetRotField = typeof(Player).GetField("m_teleportTargetRot", AnyMember)!;
    Assert.That(Mathf.Abs(Quaternion.Dot((Quaternion)teleportTargetRotField.GetValue(player)!, expectedYaw180)), Is.EqualTo(1f).Within(1e-3f));

    // Tier 4 with UseDirectOffset = true does not add portal exit distance or +1m Y
    var orphanDirectState = CreateTeleportTargetState(beaconZdo.m_uid, 7777, Vector3.zero, Quaternion.identity, 2f, useDirectOffset: true);
    Assert.That(InvokeTryResolveVehiclePortalExit(orphanDirectState, out _, out var orphanPos, out _), Is.True);
    Assert.That(orphanPos, Is.EqualTo(beaconZdo.GetPosition()));
  }
}
