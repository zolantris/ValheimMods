using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.Tests.RailSystem;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class ZNetScenePatchTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private UnityUiHarnessModule _ui = null!;
  private Harmony _harmony = null!;

  private object? _prevZNet;
  private object? _prevZNetScene;
  private object? _prevZdoMan;
  private Player? _prevLocalPlayer;
  private bool _prevDisableCreateDestroy;

  private ZNet _znet = null!;
  private ZNetScene _netScene = null!;
  private ZDOMan _zdoMan = null!;
  private Dictionary<ZDO, ZNetView> _sceneInstances = null!;

  private readonly List<ZDO> _createdZdos = new();
  private static int _destroyedZdoCount;
  private static int _sendServerSyncCount;
  private static ZNetPeer? _mockServerPeer;

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyMember)!;

  private static readonly FieldInfo ZNetPeriodicSendTimerField =
    typeof(ZNet).GetField("m_periodicSendTimer", AnyMember)!;

  private static readonly FieldInfo ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", AnyMember)!;

  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", AnyMember)
    ?? typeof(ZNetScene).GetField("m_instance", AnyMember)!;

  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", AnyMember)
    ?? typeof(ZDOMan).GetField("m_instance", AnyMember)!;

  private static readonly FieldInfo CharacterNViewField =
    typeof(Character).GetField("m_nview", AnyMember)!;

  private static readonly FieldInfo PlayerDoodadControllerField =
    typeof(Player).GetField("m_doodadController", AnyMember)!;

  private static readonly FieldInfo PlayerAttachedField =
    typeof(Player).GetField("m_attached", AnyMember)!;

  private static readonly FieldInfo PlayerAttachPointField =
    typeof(Player).GetField("m_attachPoint", AnyMember)!;

  private static readonly FieldInfo PlayerTeleportingField =
    typeof(Player).GetField("m_teleporting", AnyMember)!;

  private static readonly FieldInfo PlayerTeleportTargetPosField =
    typeof(Player).GetField("m_teleportTargetPos", AnyMember)!;

  private static readonly FieldInfo PersistentIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", AnyMember)!;

  private static readonly FieldInfo SwivelIdField =
    typeof(SwivelComponentBridge).GetField("swivelId", AnyMember)!;

  private static readonly FieldInfo SwivelPersistentIdField =
    typeof(SwivelComponentBridge).GetField("_persistentZdoId", AnyMember)!;

  private static readonly FieldInfo IsDestroyingBackingField =
    typeof(VehicleManager).GetField("<IsDestroying>k__BackingField", AnyMember)!;

  private static bool SkipPrefix() => false;

  private static bool DestroyZdoStub(ZDO zdo)
  {
    _destroyedZdoCount++;
    return false;
  }

  private static bool SendServerSyncStub(ZNetPeer peer)
  {
    _sendServerSyncCount++;
    return false;
  }

  private static bool GetServerPeerStub(ref ZNetPeer? __result)
  {
    __result = _mockServerPeer;
    return false;
  }

  private static bool PeerIsReadyStub(ZNetPeer __instance, ref bool __result)
  {
    __result = __instance != null && __instance.m_uid != 0L;
    return false;
  }

  private sealed class TestDoodadController : IDoodadController
  {
    private readonly Component? _component;
    public TestDoodadController(Component? component) => _component = component;
    public void ApplyControlls(Vector3 moveDir, Vector3 lookDir, bool run, bool autoRun, bool block) { }
    public void ApplyLookDir(Vector3 lookDir) { }
    public Component? GetControlledComponent() => _component;
    public Vector3 GetPosition() => _component != null ? _component.transform.position : Vector3.zero;
    public bool IsValid() => _component != null;
    public void OnUseStop(Player player) { }
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _physics = new RigidbodyHarnessModule();
    _ui = new UnityUiHarnessModule();
    _unity.UseModule(_physics);
    _unity.UseModule(_ui);
    _unity.Registry.FrameCount = 10;
    _unity.Registry.RealtimeSinceStartup = 1.0f;

    ZNetScene_Patch.ResetState();
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    SwivelComponentBridge.ZdoToComponent.Clear();
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    ValheimBaseGameShip.s_currentShips.Clear();
    _createdZdos.Clear();
    _destroyedZdoCount = 0;
    _sendServerSyncCount = 0;
    _mockServerPeer = null;

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevLocalPlayer = Player.m_localPlayer;
    _prevDisableCreateDestroy = PatchSharedData.m_disableCreateDestroy;
    PatchSharedData.m_disableCreateDestroy = false;

    _znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetIsServerField.SetValue(_znet, false);
    ZNetPeriodicSendTimerField.SetValue(_znet, 0.5f);
    ZNetInstanceField.SetValue(null, _znet);

    _netScene = (ZNetScene)FormatterServices.GetUninitializedObject(typeof(ZNetScene));
    _sceneInstances = new Dictionary<ZDO, ZNetView>();
    typeof(ZNetScene).GetField("m_tempRemoved", AnyMember)!.SetValue(_netScene, new List<ZNetView>());
    typeof(ZNetScene).GetField("m_instances", AnyMember)!.SetValue(_netScene, _sceneInstances);
    ZNetSceneInstanceField.SetValue(null, _netScene);

    _zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(_zdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(_zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(_zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, _zdoMan);

    Player.m_localPlayer = null;

    _harmony = new Harmony($"com.valheimvehicles.tests.znetscene.{Guid.NewGuid():N}");
    var skip = new HarmonyMethod(typeof(ZNetScenePatchTests), nameof(SkipPrefix));
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: skip);
    var incRev = AccessTools.Method(typeof(ZDO), "IncreaseDataRevision");
    if (incRev != null) _harmony.Patch(incRev, prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.DestroyZDO), new[] { typeof(ZDO) }),
      prefix: new HarmonyMethod(typeof(ZNetScenePatchTests), nameof(DestroyZdoStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), "SendServerSyncPlayerData"),
      prefix: new HarmonyMethod(typeof(ZNetScenePatchTests), nameof(SendServerSyncStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetServerPeer)),
      prefix: new HarmonyMethod(typeof(ZNetScenePatchTests), nameof(GetServerPeerStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetPeer), nameof(ZNetPeer.IsReady)),
      prefix: new HarmonyMethod(typeof(ZNetScenePatchTests), nameof(PeerIsReadyStub)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), "ResetZDO"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), "OnDestroy"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleManager), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), "OnEnable"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(SwivelComponentBridge), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(SwivelComponentBridge), "OnEnable"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(global::ZdoWatcher.ZdoWatcher.Config.InvalidZNetScenePatch),
      nameof(global::ZdoWatcher.ZdoWatcher.Config.InvalidZNetScenePatch.PurgeDestroyedInstances)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.StartServerUpdaters)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.StartPendingPieceResyncWatcher)), prefix: skip);
  }

  [TearDown]
  public void TearDown()
  {
    ZNetScene_Patch.ResetState();
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    SwivelComponentBridge.ZdoToComponent.Clear();
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    ValheimBaseGameShip.s_currentShips.Clear();
    PatchSharedData.m_disableCreateDestroy = _prevDisableCreateDestroy;
    Player.m_localPlayer = _prevLocalPlayer;

    _harmony.UnpatchAll(_harmony.Id);

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore cleanup errors */ }
    }
    _createdZdos.Clear();

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);

    _physics.Reset();
    _unity.Dispose();
  }

  private ZDO CreateZdo(uint id, bool persistent = true, long ownerId = 100L)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, id);
    zdo.Persistent = persistent;
    if (ownerId != 0L)
    {
      zdo.SetOwner(ownerId);
    }
    _createdZdos.Add(zdo);
    return zdo;
  }

  private ZNetView AttachZNetView(GameObject go, ZDO? zdo, bool registerInScene = true)
  {
    var nv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nv, zdo);
    if (registerInScene && zdo != null)
    {
      _sceneInstances[zdo] = nv;
    }
    return nv;
  }

  private (GameObject rootGo, VehicleManager manager, ZNetView nview, ZDO zdo, VehiclePiecesController pieces, VehicleOnboardController onboard, VehicleMovementController movement)
    CreateVehicle(int persistentId, uint zdoId, Vector3 worldPos)
  {
    var rootGo = new GameObject($"ValheimVehicles_Vehicle_{persistentId}");
    rootGo.transform.position = worldPos;

    var zdo = CreateZdo(zdoId, persistent: true, ownerId: 100L);
    var nview = AttachZNetView(rootGo, zdo);

    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    PersistentIdField.SetValue(manager, persistentId);
    manager.m_nview = nview;
    manager.m_zdo = zdo;

    var piecesGo = new GameObject($"ValheimVehicles_Pieces_{persistentId}");
    piecesGo.transform.position = worldPos;
    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    pieces.BaseControllerPieceBounds = new Bounds(Vector3.zero, new Vector3(20f, 10f, 30f));

    var onboardGo = new GameObject($"ValheimVehicles_Onboard_{persistentId}");
    onboardGo.transform.SetParent(piecesGo.transform, worldPositionStays: false);
    var onboard = (VehicleOnboardController)FormatterServices.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(onboardGo, onboard);
    onboard.m_localPlayers = new HashSet<Player>();
    onboard.Manager = manager;
    onboard.PiecesController = pieces;

    var moveGo = new GameObject($"ValheimVehicles_Move_{persistentId}");
    moveGo.transform.position = worldPos;
    var moveBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(moveGo, moveBody);
    moveBody.position = worldPos;
    var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(moveGo, movement);
    movement.m_body = moveBody;
    movement.Manager = manager;

    manager.PiecesController = pieces;
    manager.OnboardController = onboard;
    manager.MovementController = movement;

    VehicleManager.VehicleInstances[persistentId] = manager;
    return (rootGo, manager, nview, zdo, pieces, onboard, movement);
  }

  private (GameObject swivelGo, SwivelComponentBridge swivel, ZNetView nview, ZDO zdo)
    CreateSwivel(int persistentId, uint zdoId, Vector3 worldPos, VehiclePiecesController? vehiclePieces = null, bool leaveMZdoNullLikeProduction = true)
  {
    var go = new GameObject($"ValheimVehicles_Swivel_{persistentId}");
    go.transform.position = worldPos;
    var zdo = CreateZdo(zdoId, persistent: true, ownerId: 100L);
    if (vehiclePieces != null && vehiclePieces.Manager != null)
    {
      zdo.Set(VehicleZdoVars.MBParentId, vehiclePieces.Manager.PersistentZdoId);
      go.transform.SetParent(vehiclePieces.transform, worldPositionStays: true);
    }

    var nview = AttachZNetView(go, zdo);

    var swivel = (SwivelComponentBridge)FormatterServices.GetUninitializedObject(typeof(SwivelComponentBridge));
    _unity.Registry.RegisterComponent(go, swivel);
    SwivelIdField.SetValue(swivel, persistentId);
    SwivelPersistentIdField.SetValue(swivel, persistentId);
    swivel.m_nview = nview;
    swivel._currentZdo = zdo;
    swivel.m_zdo = leaveMZdoNullLikeProduction ? null : zdo;
    swivel.m_vehiclePiecesController = vehiclePieces;

    SwivelComponentBridge.ActiveInstances[persistentId] = swivel;
    SwivelComponentBridge.ZdoToComponent[zdo] = swivel;
    return (go, swivel, nview, zdo);
  }

  private (GameObject playerGo, Player player, ZNetView nview, ZDO zdo)
    CreateLocalPlayer(Vector3 worldPos, long playerId = 777L, uint zdoId = 500u)
  {
    var go = new GameObject("LocalPlayer");
    go.transform.position = worldPos;
    var zdo = CreateZdo(zdoId, persistent: false, ownerId: 100L);
    zdo.Set(ZDOVars.s_playerID, playerId);
    var nview = AttachZNetView(go, zdo, registerInScene: false);

    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    CharacterNViewField.SetValue(player, nview);
    Player.m_localPlayer = player;
    return (go, player, nview, zdo);
  }

  [Test]
  public void CreateDestroyObjects_AndAwakeAndOnDestroyHooks_ExecuteCleanly()
  {
    PatchSharedData.m_disableCreateDestroy = false;
    Assert.That(ZNetScene_Patch.CreateDestroyObjects(), Is.True);

    PatchSharedData.m_disableCreateDestroy = true;
    Assert.That(ZNetScene_Patch.CreateDestroyObjects(), Is.False);

    Assert.DoesNotThrow(ZNetScene_Patch.InjectGlobalVehicleSyncRoutine);
#if DEBUG
    Assert.DoesNotThrow(ZNetScene_Patch.ZNetScene_OnDestroy_Subscribe);
#endif
  }

  [Test]
  public void RemoveObjects_RetainsFlyingVehicleAndAllChildrenWhenLocalPlayerIsOnboard()
  {
    var pos = new Vector3(1200f, 150f, 1200f);
    var (_, _, vehicleNv, vehicleZdo, _, onboard, _) = CreateVehicle(persistentId: 1001, zdoId: 10u, pos);
    var (_, player, _, _) = CreateLocalPlayer(pos + new Vector3(2f, 2f, 0f));
    onboard.m_localPlayers.Add(player);

    // Vehicle child piece
    var hullGo = new GameObject("HullPiece");
    var hullZdo = CreateZdo(11u);
    hullZdo.Set(VehicleZdoVars.MBParentId, 1001);
    var hullNv = AttachZNetView(hullGo, hullZdo);

    // Temp piece (e.g. cart / creature onboard)
    var cartGo = new GameObject("CartTempPiece");
    var cartZdo = CreateZdo(12u);
    cartZdo.Set(VehicleZdoVars.TempPieceParentId, 1001);
    var cartNv = AttachZNetView(cartGo, cartZdo);

    // Unrelated distant rock that SHOULD be unloaded
    var rockGo = new GameObject("DistantRock");
    var rockZdo = CreateZdo(13u, persistent: false, ownerId: 100L);
    var rockNv = AttachZNetView(rockGo, rockZdo);

    // None of them are in near/distant lists (simulating server sector lag / invalidation at speed 100)
    var runOriginal = ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO> { null! }, new List<ZDO> { null! });

    Assert.That(runOriginal, Is.False);
    Assert.That(_sceneInstances.ContainsKey(vehicleZdo), Is.True, "Occupied vehicle root must NOT be unloaded.");
    Assert.That(vehicleNv != null, Is.True);
    Assert.That(_sceneInstances.ContainsKey(hullZdo), Is.True, "Vehicle child piece must remain retained.");
    Assert.That(hullNv != null, Is.True);
    Assert.That(_sceneInstances.ContainsKey(cartZdo), Is.True, "Temp piece on active vehicle must remain retained.");
    Assert.That(cartNv != null, Is.True);

    Assert.That(_sceneInstances.ContainsKey(rockZdo), Is.False, "Unrelated distant object should unload normally.");
    Assert.That(rockNv == null, Is.True);
    Assert.That(_destroyedZdoCount, Is.EqualTo(1), "Non-persistent owned distant ZDO should call DestroyZDO.");
  }

  [Test]
  public void RemoveObjects_RetainsSwivelAndSwivelChildrenAcrossMultipleFrames_EvenWhenSwivelMZdoIsNull()
  {
    var pos = new Vector3(800f, 120f, 800f);
    var (_, _, _, vehicleZdo, pieces, onboard, _) = CreateVehicle(persistentId: 2001, zdoId: 20u, pos);
    var (_, player, _, _) = CreateLocalPlayer(pos + Vector3.up);
    onboard.m_localPlayers.Add(player);

    // Production SwivelComponentBridge sets _currentZdo and leaves m_zdo == null!
    var (_, _, swivelNv, swivelZdo) = CreateSwivel(persistentId: 3001, zdoId: 21u, pos, pieces, leaveMZdoNullLikeProduction: true);

    var cannonGo = new GameObject("SwivelChildCannon");
    var cannonZdo = CreateZdo(22u);
    cannonZdo.Set(VehicleZdoVars.SwivelParentId, 3001);
    var cannonNv = AttachZNetView(cannonGo, cannonZdo);

    // Run RemoveObjects across 3 consecutive frames to regress the old Frame-2 cache bug!
    for (var frame = 1; frame <= 3; frame++)
    {
      _unity.Registry.FrameCount = frame;
      ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());
    }

    Assert.That(_sceneInstances.ContainsKey(vehicleZdo), Is.True);
    Assert.That(_sceneInstances.ContainsKey(swivelZdo), Is.True);
    Assert.That(swivelNv != null, Is.True);
    Assert.That(_sceneInstances.ContainsKey(cannonZdo), Is.True,
      "Swivel child must remain retained across multiple out-of-sector frames.");
    Assert.That(cannonNv != null, Is.True);
  }

  [Test]
  public void RemoveObjects_RetainsVehicleViaEveryPlayerAssociationSignal()
  {
    // 1. Controlling via m_doodadController
    var pos1 = new Vector3(100f, 50f, 100f);
    var (_, _, _, zdo1, pieces1, _, _) = CreateVehicle(101, 30u, pos1);
    var (_, player1, _, _) = CreateLocalPlayer(pos1 + new Vector3(200f, 0f, 0f));
    PlayerDoodadControllerField.SetValue(player1, new TestDoodadController(pieces1));
    Assert.That(ZNetScene_Patch.HasLocalPlayerOnAnyActiveVehicle(), Is.True);
    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());
    Assert.That(_sceneInstances.ContainsKey(zdo1), Is.True);

    // 2. Attached to a wheel/seat m_attachPoint under VehicleManager
    PlayerDoodadControllerField.SetValue(player1, null);
    var wheelGo = new GameObject("WheelAttachPoint");
    wheelGo.transform.SetParent(pieces1.transform, worldPositionStays: false);
    PlayerAttachedField.SetValue(player1, true);
    PlayerAttachPointField.SetValue(player1, wheelGo.transform);
    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());
    Assert.That(_sceneInstances.ContainsKey(zdo1), Is.True);

    // 3. Parented under PiecesController transform (within proximity)
    PlayerAttachedField.SetValue(player1, false);
    PlayerAttachPointField.SetValue(player1, null);
    player1.transform.position = pos1 + Vector3.up * 3f;
    player1.transform.SetParent(pieces1.transform, worldPositionStays: true);
    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());
    Assert.That(_sceneInstances.ContainsKey(zdo1), Is.True);

    // 4. Tracked via CharacterOnboardDataItems
    player1.transform.SetParent(null, worldPositionStays: true);
    VehicleOnboardController.CharacterOnboardDataItems[player1.GetZDOID()] =
      new WaterZoneCharacterData(player1, pieces1.Manager!.OnboardController!);
    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());
    Assert.That(_sceneInstances.ContainsKey(zdo1), Is.True);

    // 5. Tracked via ValheimBaseGameShip.s_currentShips
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    ValheimBaseGameShip.s_currentShips.Add(pieces1.Manager!.MovementController!);
    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());
    Assert.That(_sceneInstances.ContainsKey(zdo1), Is.True);

    // 6. Tracked via playerControllingVehicle ID
    ValheimBaseGameShip.s_currentShips.Clear();
    pieces1.Manager!.OnboardController!.playerControllingVehicle = 777L;
    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());
    Assert.That(_sceneInstances.ContainsKey(zdo1), Is.True);
  }

  [Test]
  public void RemoveObjects_RetainsDockedParentVehicleAndStandaloneSwivelAndLiveParentedObjects()
  {
    var pos = new Vector3(300f, 80f, 300f);
    var (_, _, _, parentVehicleZdo, parentPieces, _, _) = CreateVehicle(400, 40u, pos);
    var (_, _, _, childVehicleZdo, _, childOnboard, _) = CreateVehicle(401, 41u, pos + Vector3.up * 2f);
    VehicleManager.VehicleChildToParentMap[401] = 400;

    var (_, player, _, _) = CreateLocalPlayer(pos + Vector3.up * 3f);
    childOnboard.m_localPlayers.Add(player);

    // Standalone swivel with player attached to it
    var (standaloneGo, _, _, standaloneSwivelZdo) = CreateSwivel(500, 42u, pos + Vector3.right * 4f, vehiclePieces: null);
    var attachOnSwivel = new GameObject("SwivelSeat");
    attachOnSwivel.transform.SetParent(standaloneGo.transform, worldPositionStays: false);
    PlayerAttachedField.SetValue(player, true);
    PlayerAttachPointField.SetValue(player, attachOnSwivel.transform);

    // Live-parented object under active VehiclePiecesController (no MBParentId set on ZDO)
    var liveChildGo = new GameObject("LiveParentedPiece");
    liveChildGo.transform.SetParent(parentPieces.transform, worldPositionStays: false);
    var liveChildZdo = CreateZdo(43u);
    AttachZNetView(liveChildGo, liveChildZdo);

    // Live-parented object under active SwivelComponentBridge (no SwivelParentId set on ZDO)
    var liveSwivelChildGo = new GameObject("LiveSwivelChild");
    liveSwivelChildGo.transform.SetParent(standaloneGo.transform, worldPositionStays: false);
    var liveSwivelChildZdo = CreateZdo(44u);
    AttachZNetView(liveSwivelChildGo, liveSwivelChildZdo);

    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());

    Assert.That(_sceneInstances.ContainsKey(childVehicleZdo), Is.True);
    Assert.That(_sceneInstances.ContainsKey(parentVehicleZdo), Is.True,
      "Parent vehicle of a docked occupied child vehicle must also be retained.");
    Assert.That(_sceneInstances.ContainsKey(standaloneSwivelZdo), Is.True,
      "Standalone swivel actively used by player must be retained.");
    Assert.That(_sceneInstances.ContainsKey(liveChildZdo), Is.True);
    Assert.That(_sceneInstances.ContainsKey(liveSwivelChildZdo), Is.True);
  }

  [Test]
  public void RemoveObjects_UnloadsUnoccupiedOrTeleportedAwayVehicleNormally()
  {
    var pos = new Vector3(100f, 20f, 100f);
    var (_, manager, _, vehicleZdo, _, onboard, _) = CreateVehicle(600, 60u, pos);
    var (_, player, _, _) = CreateLocalPlayer(pos);
    onboard.m_localPlayers.Add(player);

    // Simulate player teleporting 5000m away through a shipboard portal
    PlayerTeleportingField.SetValue(player, true);
    PlayerTeleportTargetPosField.SetValue(player, new Vector3(5100f, 20f, 100f));

    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());

    Assert.That(_sceneInstances.ContainsKey(vehicleZdo), Is.False,
      "Vehicle must unload cleanly when local player teleports far away.");
    Assert.That(manager == null, Is.True);
  }

  [Test]
  public void RemoveObjects_HandlesEarmarkedNearDistantAndNullEntriesCleanly()
  {
    var nearGo = new GameObject("NearObj");
    var nearZdo = CreateZdo(70u);
    AttachZNetView(nearGo, nearZdo);

    var distantGo = new GameObject("DistantObj");
    var distantZdo = CreateZdo(71u);
    AttachZNetView(distantGo, distantZdo);

    var nullZdoGo = new GameObject("NullZdoObj");
    var nullZdoKey = CreateZdo(72u);
    var nullZdoNv = AttachZNetView(nullZdoGo, null, registerInScene: false);
    _sceneInstances[nullZdoKey] = nullZdoNv;

    // All valid objects are earmarked -> tempRemoved is empty -> early return
    var runOriginal = ZNetScene_Patch.RemoveObjects_Prefix(
      _netScene,
      new List<ZDO> { nearZdo },
      new List<ZDO> { distantZdo });

    Assert.That(runOriginal, Is.False);
    Assert.That(_sceneInstances.ContainsKey(nearZdo), Is.True);
    Assert.That(_sceneInstances.ContainsKey(distantZdo), Is.True);
  }

  [Test]
  public void ZDO_InvalidateSector_BlocksForRetainedVehicleSwivelAndChildren_AllowsUnrelatedAndServer()
  {
    var pos = new Vector3(400f, 90f, 400f);
    var (_, manager, _, vehicleZdo, pieces, onboard, _) = CreateVehicle(700, 80u, pos);
    var (_, player, _, _) = CreateLocalPlayer(pos + Vector3.up);
    onboard.m_localPlayers.Add(player);

    var (swivelGo, _, _, swivelZdo) = CreateSwivel(701, 81u, pos, pieces);
    player.transform.SetParent(swivelGo.transform, worldPositionStays: true);

    var childZdo = CreateZdo(82u);
    childZdo.Set(VehicleZdoVars.MBParentId, 700);

    var swivelChildZdo = CreateZdo(83u);
    swivelChildZdo.Set(VehicleZdoVars.SwivelParentId, 701);

    var unrelatedZdo = CreateZdo(84u);

    // Client mode: block invalidation for vehicle root, swivel root, vehicle child, and swivel child
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(vehicleZdo), Is.False);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(swivelZdo), Is.False);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(childZdo), Is.False);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(swivelChildZdo), Is.False);

    // Unrelated ZDO or null ZDO -> allow vanilla invalidation
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(unrelatedZdo), Is.True);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(null!), Is.True);

    // Destroying vehicle -> allow invalidation
    IsDestroyingBackingField.SetValue(manager, true);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(vehicleZdo), Is.True);
    IsDestroyingBackingField.SetValue(manager, false);

    // Server mode -> always allow
    ZNetIsServerField.SetValue(_znet, true);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(vehicleZdo), Is.True);
  }

  [Test]
  public void ZNet_SendPeriodicData_Postfix_FlushesReferencePositionEarlyDuringFastVehicleFlight()
  {
    var startPos = new Vector3(0f, 100f, 0f);
    var (_, _, _, _, _, onboard, _) = CreateVehicle(800, 90u, startPos);
    var (_, player, _, _) = CreateLocalPlayer(startPos);
    onboard.m_localPlayers.Add(player);

    _mockServerPeer = (ZNetPeer)FormatterServices.GetUninitializedObject(typeof(ZNetPeer));
    _mockServerPeer.m_uid = 42L;

    _znet.SetReferencePosition(startPos);
    ZNetPeriodicSendTimerField.SetValue(_znet, 0.5f);
    _unity.Registry.RealtimeSinceStartup = 10.0f;

    // 1. First call seeds baseline, does not flush
    ZNetScene_Patch.ZNet_SendPeriodicData_Postfix(_znet);
    Assert.That(_sendServerSyncCount, Is.EqualTo(0));

    // 2. Moved 25m after only 0.1s (throttled) -> does not flush
    _unity.Registry.RealtimeSinceStartup = 10.1f;
    _znet.SetReferencePosition(new Vector3(25f, 100f, 0f));
    ZNetScene_Patch.ZNet_SendPeriodicData_Postfix(_znet);
    Assert.That(_sendServerSyncCount, Is.EqualTo(0));

    // 3. Moved 25m after 0.25s while flying on vehicle -> flushes early and resets periodic timer!
    _unity.Registry.RealtimeSinceStartup = 10.25f;
    ZNetScene_Patch.ZNet_SendPeriodicData_Postfix(_znet);
    Assert.That(_sendServerSyncCount, Is.EqualTo(1));
    Assert.That((float)ZNetPeriodicSendTimerField.GetValue(_znet)!, Is.EqualTo(0f));

    // 4. Vanilla just ran (m_periodicSendTimer == 0f) -> refreshes baseline without extra flush
    _unity.Registry.RealtimeSinceStartup = 11.0f;
    _znet.SetReferencePosition(new Vector3(125f, 100f, 0f));
    ZNetScene_Patch.ZNet_SendPeriodicData_Postfix(_znet);
    Assert.That(_sendServerSyncCount, Is.EqualTo(1));

    // 5. Server mode or null ZNet -> no-op
    ZNetIsServerField.SetValue(_znet, true);
    ZNetPeriodicSendTimerField.SetValue(_znet, 1.0f);
    _unity.Registry.RealtimeSinceStartup = 12.0f;
    _znet.SetReferencePosition(new Vector3(225f, 100f, 0f));
    ZNetScene_Patch.ZNet_SendPeriodicData_Postfix(_znet);
    ZNetScene_Patch.ZNet_SendPeriodicData_Postfix(null!);
    Assert.That(_sendServerSyncCount, Is.EqualTo(1));
  }

  [Test]
  public void ParentActivityHelpers_HandleZeroMissingInactiveAndFallbackZdoBranches()
  {
    Assert.That(ZNetScene_Patch.ShouldRetainVehicleChildZdo(null), Is.False);
    Assert.That(ZNetScene_Patch.ShouldRetainZdoForSectorInvalidation(null), Is.False);
    Assert.That(ZNetScene_Patch.IsVehicleParentActive(0), Is.False);
    Assert.That(ZNetScene_Patch.IsVehicleParentActive(9999), Is.False);
    Assert.That(ZNetScene_Patch.IsSwivelParentActive(0), Is.False);
    Assert.That(ZNetScene_Patch.IsSwivelParentActive(9999), Is.False);

    // No instances at all -> false fast path
    Assert.That(ZNetScene_Patch.ShouldRetainZdoForSectorInvalidation(CreateZdo(95u)), Is.False);

    // Inactive vehicle (missing m_nview)
    var (_, vm, _, vmZdo, _, _, _) = CreateVehicle(901, 96u, Vector3.zero);
    vm.m_nview = null!;
    Assert.That(ZNetScene_Patch.IsVehicleParentActive(901), Is.False);

    // Swivel with null nview -> false
    var (_, swivel, _, _) = CreateSwivel(902, 97u, Vector3.zero);
    swivel.m_nview = null;
    Assert.That(ZNetScene_Patch.IsSwivelParentActive(902), Is.False);
    Assert.That(vmZdo, Is.Not.Null);
  }

  [Test]
  public void EdgeCases_FallbackPositionsMultiVehicleUnoccupiedAndSwivelMountedOnVehicle()
  {
    var pos = new Vector3(50f, 30f, 50f);

    // Vehicle 1: occupied via vehicle-mounted swivel only (NOT in m_localPlayers) -> retains both swivel and owner vehicle
    var (_, vm1, _, zdo1, pieces1, _, _) = CreateVehicle(1101, 110u, pos);
    vm1.MovementController = null; // exercises PiecesController.transform.position fallback
    vm1.m_zdo = null; // exercises DoesVehicleMatchZdo fallback to m_nview.GetZDO()

    var (swivelGo1, swivel1, _, swivelZdo1) = CreateSwivel(1102, 111u, pos, pieces1, leaveMZdoNullLikeProduction: true);
    swivel1._currentZdo = null; // exercises DoesSwivelMatchZdo fallback to m_nview.GetZDO()

    // Vehicle 2: unoccupied, no MovementController or PiecesController -> exercises transform.position & hullRadius=0 and IsVehicleInRetainedSet == false
    var (_, vm2, _, zdo2, _, _, _) = CreateVehicle(1103, 112u, new Vector3(500f, 30f, 500f));
    vm2.MovementController = null;
    vm2.PiecesController = null;

    // Swivel 2: unoccupied -> exercises IsSwivelInRetainedSet == false
    var (_, _, _, swivelZdo2) = CreateSwivel(1104, 113u, new Vector3(500f, 30f, 500f), vehiclePieces: null);

    // Inactive/zero-key entries in registries
    SwivelComponentBridge.ActiveInstances[0] = swivel1;

    var (_, player, _, _) = CreateLocalPlayer(pos);
    // Player with null m_nview and null controlled component
    CharacterNViewField.SetValue(player, null);
    PlayerDoodadControllerField.SetValue(player, new TestDoodadController(null));
    player.transform.SetParent(swivelGo1.transform, worldPositionStays: true);

    // ZDO.InvalidateSector should block for both vehicle1 and swivel1 via m_nview.GetZDO() fallback, and allow for unoccupied vehicle2/swivel2
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(zdo1), Is.False);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(swivelZdo1), Is.False);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(zdo2), Is.True);
    Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(swivelZdo2), Is.True);

    // Also include a destroyed ZNetView in m_instances to verify null-guard in RemoveObjects
    var deadGo = new GameObject("DeadObj");
    var deadZdo = CreateZdo(114u);
    var deadNv = AttachZNetView(deadGo, deadZdo);
    UnityEngine.Object.Destroy(deadGo);

    // RemoveObjects: retains vehicle1 & swivel1, unloads unoccupied vehicle2 & swivel2
    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());

    Assert.That(_sceneInstances.ContainsKey(zdo1), Is.True, "Owner vehicle of an occupied swivel must be retained.");
    Assert.That(_sceneInstances.ContainsKey(swivelZdo1), Is.True, "Occupied swivel must be retained.");
    Assert.That(_sceneInstances.ContainsKey(zdo2), Is.False, "Unoccupied second vehicle should unload normally.");
    Assert.That(_sceneInstances.ContainsKey(swivelZdo2), Is.False, "Unoccupied second swivel should unload normally.");
    Assert.That(deadNv == null, Is.True);

    // Also verify vehicle2's transform.position & hullRadius=0 fallback when player IS onboard vm2
    var (_, vm3, _, zdo3, _, onboard3, _) = CreateVehicle(1105, 115u, new Vector3(900f, 30f, 900f));
    vm3.MovementController = null;
    vm3.PiecesController = null;
    player.transform.SetParent(null, worldPositionStays: true);
    player.transform.position = new Vector3(902f, 30f, 900f);
    onboard3.m_localPlayers.Add(player);
    ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());
    Assert.That(_sceneInstances.ContainsKey(zdo3), Is.True);
  }

  [Test]
  public void RemoveObjects_UnloadsRemotePlayerParentedUnderActiveVehicle_AndRetainsLocalPlayer()
  {
    var pos = new Vector3(120f, 30f, -180f);
    var (_, _, _, _, pieces, onboard, _) = CreateVehicle(1201, 120u, pos);
    var (localGo, localPlayer, localNv, localZdo) = CreateLocalPlayer(pos + Vector3.up, playerId: 777L, zdoId: 121u);
    onboard.m_localPlayers.Add(localPlayer);
    localGo.transform.SetParent(pieces.transform, worldPositionStays: true);
    _sceneInstances[localZdo] = localNv;

    // Remote player parented under active VehiclePiecesController, tracked by ZSyncTransform_VehiclePatches,
    // and stamped with TempPieceParentId (e.g. from SaveLastKnownPlaceOnVehicle).
    var remoteGo = new GameObject("RemotePlayer");
    remoteGo.transform.position = pos + new Vector3(2f, 1f, 0f);
    var remoteZdo = CreateZdo(122u, persistent: false, ownerId: 99999L);
    remoteZdo.Set(ZDOVars.s_playerID, 888L);
    remoteZdo.Set(VehicleZdoVars.TempPieceParentId, 1201);
    remoteZdo.SetPrefab("Player".GetStableHashCode());
    var remoteNv = AttachZNetView(remoteGo, remoteZdo, registerInScene: true);
    var remotePlayer = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(remoteGo, remotePlayer);
    CharacterNViewField.SetValue(remotePlayer, remoteNv);

    var remoteSync = (ZSyncTransform)FormatterServices.GetUninitializedObject(typeof(ZSyncTransform));
    _unity.Registry.RegisterComponent(remoteGo, remoteSync);
    remoteSync.m_syncPosition = true;
    remoteSync.m_syncRotation = true;
    remoteSync.m_characterParentSync = true;
    typeof(ZSyncTransform).GetField("m_nview", AnyMember)!.SetValue(remoteSync, remoteNv);
    typeof(ZSyncTransform).GetField("m_character", AnyMember)!.SetValue(remoteSync, remotePlayer);
    typeof(ZSyncTransform).GetField("m_lastUpdateFrame", AnyMember)!.SetValue(remoteSync, -1);

    remoteGo.transform.SetParent(pieces.transform, worldPositionStays: true);

    var retainedVehicles = new HashSet<int> { 1201 };
    var retainedSwivels = new HashSet<int>();

    try
    {
      Assert.That(ZNetScene_Patch.ShouldRetainVehicleChildZdo(remoteZdo), Is.False);
      Assert.That(ZNetScene_Patch.ZDO_InvalidateSector_Prefix(remoteZdo), Is.True);
      Assert.That(ZNetScene_Patch.ShouldRetainZNetView(remoteNv, remoteZdo, retainedVehicles, retainedSwivels), Is.False);
      Assert.That(ZNetScene_Patch.ShouldRetainZNetView(localNv, localZdo, retainedVehicles, retainedSwivels), Is.True);

      // Register remoteSync in TrackedBySync/TrackedEntries so RemoveObjects must detach it cleanly.
      var trackedBySync = (System.Collections.IDictionary)typeof(ZSyncTransform_VehiclePatches)
        .GetField("TrackedBySync", AnyMember)!.GetValue(null)!;
      var trackedEntries = (System.Collections.IList)typeof(ZSyncTransform_VehiclePatches)
        .GetField("TrackedEntries", AnyMember)!.GetValue(null)!;
      var entryType = typeof(ZSyncTransform_VehiclePatches).GetNestedType("TrackedRemoteEntry", BindingFlags.NonPublic)!;
      var entry = Activator.CreateInstance(entryType)!;
      entryType.GetField("Sync", AnyMember)!.SetValue(entry, remoteSync);
      entryType.GetField("Character", AnyMember)!.SetValue(entry, remotePlayer);
      entryType.GetField("PiecesController", AnyMember)!.SetValue(entry, pieces);
      entryType.GetField("AnchorTransform", AnyMember)!.SetValue(entry, pieces.transform);
      trackedBySync[remoteSync] = entry;
      trackedEntries.Add(entry);

      ZNetScene_Patch.RemoveObjects_Prefix(_netScene, new List<ZDO>(), new List<ZDO>());

      Assert.That(ZSyncTransform_VehiclePatches.IsRemoteCharacterTracked(remoteSync), Is.False);
      Assert.That(_sceneInstances.ContainsKey(remoteZdo), Is.False, "Out-of-sector remote player must unload even while parented under active vehicle.");
      Assert.That(remoteGo == null, Is.True);
      Assert.That(_sceneInstances.ContainsKey(localZdo), Is.True, "Local player must never be removed by RemoveObjects.");
    }
    finally
    {
      ZSyncTransform_VehiclePatches.ResetAll();
    }
  }
}
