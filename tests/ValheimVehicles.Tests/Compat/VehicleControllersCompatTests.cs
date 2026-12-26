using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Compat;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Compat;

[TestFixture]
[NonParallelizable]
public class VehicleControllersCompatTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo VehicleSpeedField =
    typeof(VehicleMovementController).GetField("vehicleSpeed", AnyMember)!;
  private static readonly FieldInfo MovementRudderField =
    typeof(VehicleMovementController).GetField("m_rudder", AnyMember)!;
  private static readonly FieldInfo MovementRudderValueField =
    typeof(VehicleMovementController).GetField("m_rudderValue", AnyMember)!;
  private static readonly FieldInfo MovementForwardPressedField =
    typeof(VehicleMovementController).GetField("m_forwardPressed", AnyMember)!;
  private static readonly FieldInfo MovementBackwardPressedField =
    typeof(VehicleMovementController).GetField("m_backwardPressed", AnyMember)!;

  private UnityTestHarness _unity = null!;
  private UnityMathAndHierarchyModule _mathModule = null!;
  private RigidbodyHarnessModule _physicsModule = null!;
  private Harmony _harmony = null!;

  private object? _prevZNet;
  private static EnvMan? _fakeEnvMan;
  private float _prevFixedDeltaTime;

  // ZNetView / ZDO boundary state
  private static bool _fakeIsDedicated;
  private static bool _fakeNvValid = true;
  private static bool _fakeNvOwner = true;
  private static bool _fakeNvHasOwner = true;
  private static readonly Dictionary<ZNetView, ZDO> _zdosByView = new();
  private static readonly Dictionary<int, int> _zdoInts = new();
  private static readonly Dictionary<int, float> _zdoFloats = new();
  private static readonly List<(long target, string method, object[] args)> _rpcCalls = new();

  // EnvMan / Camera / Logger / Player boundary state
  private static Vector3 _fakeWindDir = Vector3.forward;
  private static Camera? _fakeMainCamera;
  private static readonly List<(LogLevel level, string message)> _loggedMessages = new();
  private static readonly Dictionary<long, Player> _playersById = new();
  private static readonly Dictionary<Player, ZDOID> _playerZdoids = new();
  private static bool _fakeIsOnboard;
  private static bool _fakeIsWindControlActive;

  // Ship boundary state
  private static bool _shipIsOwner;
  private static Vector3 _shipLastApplyControls;
  private static int _shipApplyControlsCalls;
  private static int _shipForwardCalls;
  private static int _shipBackwardCalls;
  private static int _shipStopCalls;
  private static float _shipLastUpdateControlsDt;
  private static int _shipUpdateControlsCalls;
  private static ZDOID _shipLastPlayerZdoid;
  private static Player? _shipLastPlayer;
  private static long _shipLastPlayerId;
  private static bool _shipIsPlayerInBoatZdoidResult;
  private static bool _shipIsPlayerInBoatPlayerResult;
  private static bool _shipIsPlayerInBoatIdResult;
  private static float _shipWindAngle;
  private static float _shipWindAngleFactor;
  private static Ship.Speed _shipSpeedSetting;
  private static float _shipRudder;
  private static float _shipRudderValue;
  private static float _shipYawAngle;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _mathModule = new UnityMathAndHierarchyModule();
    _physicsModule = new RigidbodyHarnessModule();
    _unity.UseModule(_mathModule);
    _unity.UseModule(_physicsModule);

    _prevZNet = ZNetInstanceField.GetValue(null);
    _fakeEnvMan = null;
    _prevFixedDeltaTime = Time.fixedDeltaTime;

    _fakeIsDedicated = false;
    _fakeNvValid = true;
    _fakeNvOwner = true;
    _fakeNvHasOwner = true;
    _zdosByView.Clear();
    _zdoInts.Clear();
    _zdoFloats.Clear();
    _rpcCalls.Clear();

    _fakeWindDir = Vector3.forward;
    _fakeMainCamera = null;
    _loggedMessages.Clear();
    _playersById.Clear();
    _playerZdoids.Clear();
    _fakeIsOnboard = false;
    _fakeIsWindControlActive = false;

    _shipIsOwner = false;
    _shipLastApplyControls = Vector3.zero;
    _shipApplyControlsCalls = 0;
    _shipForwardCalls = 0;
    _shipBackwardCalls = 0;
    _shipStopCalls = 0;
    _shipLastUpdateControlsDt = 0f;
    _shipUpdateControlsCalls = 0;
    _shipLastPlayerZdoid = ZDOID.None;
    _shipLastPlayer = null;
    _shipLastPlayerId = 0L;
    _shipIsPlayerInBoatZdoidResult = false;
    _shipIsPlayerInBoatPlayerResult = false;
    _shipIsPlayerInBoatIdResult = false;
    _shipWindAngle = 0f;
    _shipWindAngleFactor = 0f;
    _shipSpeedSetting = Ship.Speed.Stop;
    _shipRudder = 0f;
    _shipRudderValue = 0f;
    _shipYawAngle = 0f;

    _harmony = new Harmony($"test.vehiclecontrollerscompat.{Guid.NewGuid():N}");
    InstallBoundaryPatches();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(_harmony.Id);
    ZNetInstanceField.SetValue(null, _prevZNet);
    _fakeEnvMan = null;
    _unity.Registry.FixedDeltaTime = _prevFixedDeltaTime;
    _fakeMainCamera = null;
    _zdosByView.Clear();
    _playersById.Clear();
    _playerZdoids.Clear();
    _loggedMessages.Clear();
    _rpcCalls.Clear();
    _unity.Dispose();
  }

  private void InstallBoundaryPatches()
  {
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnEnable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnDisable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnDisable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "OnEnable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), "OnDisable"), nameof(SkipPrefix));

    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.HasOwner)), nameof(ZNetView_HasOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC),
        new[] { typeof(long), typeof(string), typeof(object[]) }),
      nameof(ZNetView_InvokeRPC_Prefix));

    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int), typeof(bool) }), nameof(ZDO_SetInt_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(float) }), nameof(ZDO_SetFloat_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }), nameof(ZDO_GetInt_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(int), typeof(float) }), nameof(ZDO_GetFloat_Prefix));

    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)), nameof(ZNet_IsDedicated_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(EnvMan), nameof(EnvMan.instance)), nameof(EnvMan_Instance_Prefix));
    PatchPrefix(AccessTools.Method(typeof(EnvMan), nameof(EnvMan.GetWindDir)), nameof(EnvMan_GetWindDir_Prefix));
    var utilsType = AccessTools.TypeByName("Utils");
    if (utilsType != null)
    {
      PatchPrefix(AccessTools.Method(utilsType, "GetMainCamera"), nameof(Utils_GetMainCamera_Prefix));
    }
    PatchPrefix(AccessTools.Method(typeof(WaterZoneUtils), nameof(WaterZoneUtils.IsOnboard), new[] { typeof(Character) }), nameof(WaterZoneUtils_IsOnboard_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "IsWindControllActive"), nameof(IsWindControlActive_Prefix));

    PatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Player), "OnDestroy"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetPlayer)), nameof(Player_GetPlayer_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)), nameof(Character_GetZDOID_Prefix));

    PatchPrefix(
      AccessTools.Method(typeof(Jotunn.Logger), "Log",
        new[] { typeof(LogLevel), typeof(BepInPlugin), typeof(object) }),
      nameof(JotunnLogger_Log_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(Jotunn.Logger), nameof(Jotunn.Logger.LogError),
        new[] { typeof(object) }),
      nameof(JotunnLogger_LogError_Prefix));

    // Ship integration boundary
    PatchPrefix(AccessTools.Method(typeof(Ship), "Awake"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), "OnEnable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), "OnDisable"), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.IsOwner)), nameof(Ship_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.ApplyControlls), new[] { typeof(Vector3) }), nameof(Ship_ApplyControlls_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.Forward)), nameof(Ship_Forward_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.Backward)), nameof(Ship_Backward_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.Stop)), nameof(Ship_Stop_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), "UpdateControlls", new[] { typeof(float) }), nameof(Ship_UpdateControlls_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.IsPlayerInBoat), new[] { typeof(ZDOID) }), nameof(Ship_IsPlayerInBoat_ZDOID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.IsPlayerInBoat), new[] { typeof(Player) }), nameof(Ship_IsPlayerInBoat_Player_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.IsPlayerInBoat), new[] { typeof(long) }), nameof(Ship_IsPlayerInBoat_Long_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.GetWindAngle)), nameof(Ship_GetWindAngle_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.GetWindAngleFactor)), nameof(Ship_GetWindAngleFactor_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.GetSpeedSetting)), nameof(Ship_GetSpeedSetting_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.GetRudder)), nameof(Ship_GetRudder_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.GetRudderValue)), nameof(Ship_GetRudderValue_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Ship), nameof(Ship.GetShipYawAngle)), nameof(Ship_GetShipYawAngle_Prefix));
  }

  private void PatchPrefix(MethodBase? target, string prefixMethodName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleControllersCompatTests), prefixMethodName));
  }

  private (VehicleManager manager, VehicleMovementController movement, VehicleOnboardController onboard, ZNetView nview, Transform controlGuiPos)
    CreateVehicleManager(string name = "TestVehicle")
  {
    var go = new GameObject(name);
    var nview = go.AddComponent<ZNetView>();
    _zdosByView[nview] = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));

    var controlGuiGo = new GameObject($"{name}_ControlGuiPos");
    var controlGuiPos = controlGuiGo.transform;

    var onboard = go.AddComponent<VehicleOnboardController>();
    onboard.m_localPlayers.Clear();

    var movement = go.AddComponent<VehicleMovementController>();
    movement.m_nview = nview;
    // VehicleMovementController.m_nview hides ValheimBaseGameShip.m_nview (two separate backing fields);
    // ValheimBaseGameShip.IsOwner() reads the base field.
    ((ValheimBaseGameShip)movement).m_nview = nview;
    movement.OnboardController = onboard;
    movement.ShipDirection = go.transform;
    movement.isAnchored = false;
    movement.m_rudderSpeed = 0.5f;

    var manager = go.AddComponent<VehicleManager>();
    manager.m_nview = nview;
    manager.m_controlGuiPos = controlGuiPos;
    manager.MovementController = movement;
    manager.OnboardController = onboard;

    _fakeEnvMan = (EnvMan)RuntimeHelpers.GetUninitializedObject(typeof(EnvMan));

    return (manager, movement, onboard, nview, controlGuiPos);
  }

  private (Ship ship, ZNetView nview, Transform controlGuiPos) CreateShip(string name = "VikingShip")
  {
    var go = new GameObject(name);
    var nview = go.AddComponent<ZNetView>();
    var controlGuiGo = new GameObject($"{name}_ControlGuiPos");
    var ship = go.AddComponent<Ship>();
    AccessTools.Field(typeof(Ship), "m_nview")!.SetValue(ship, nview);
    ship.m_controlGuiPos = controlGuiGo.transform;
    return (ship, nview, controlGuiGo.transform);
  }

  private Player CreatePlayer(string name, long playerId, ZDOID zdoid)
  {
    var go = new GameObject(name);
    var player = go.AddComponent<Player>();
    _playersById[playerId] = player;
    _playerZdoids[player] = zdoid;
    return player;
  }

  [Test]
  public void UninitializedCompat_ReturnsDefaultValuesAndNoOps()
  {
    var compat = new VehicleControllersCompat();

    Assert.That(compat.IsValheimShip, Is.False);
    Assert.That(compat.IsVehicleShip, Is.False);
    Assert.That(compat.IsMbRaft, Is.False);
    Assert.That(compat.m_nview, Is.Null);
    Assert.That(compat.GetNetView(), Is.Null);
    Assert.That(compat.NetView, Is.Null);
    Assert.That(compat.IsOwner(), Is.False);
    Assert.That(compat.IsPlayerInBoat(new ZDOID(1, 2)), Is.False);
    Assert.That(compat.IsPlayerInBoat((Player)null!), Is.False);
    Assert.That(compat.IsPlayerInBoat(123L), Is.False);
    Assert.That(compat.GetWindAngle(), Is.EqualTo(0f));
    Assert.That(compat.GetWindAngleFactor(), Is.EqualTo(0f));
    Assert.That(compat.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));
    Assert.That(compat.GetRudder(), Is.EqualTo(0f));
    Assert.That(compat.GetRudderValue(), Is.EqualTo(0f));
    Assert.That(compat.GetShipYawAngle(), Is.EqualTo(0f));
    Assert.That(compat.PersistentZdoId, Is.EqualTo(0));
    Assert.That(compat.MovementControllerRigidbody, Is.Null);
    Assert.That(compat.IsLandVehicle, Is.False);
    Assert.That(compat.ShipDirection, Is.Null);

    Assert.DoesNotThrow(() =>
    {
      compat.ApplyControls(Vector3.forward);
      compat.ApplyControlls(Vector3.back);
      compat.Forward();
      compat.Backward();
      compat.Stop();
      compat.UpdateControls(0.02f);
      compat.UpdateControlls(0.02f);
    });
  }

  [Test]
  public void InitFromUnknown_HandlesNullUnknownExistingManagerAndShip()
  {
    Assert.That(VehicleControllersCompat.InitFromUnknown(null), Is.Null);
    Assert.That(VehicleControllersCompat.InitFromUnknown("not-a-ship"), Is.Null);
    Assert.That(VehicleControllersCompat.InitFromUnknown(new object()), Is.Null);

    var (manager, _, _, _, managerGuiPos) = CreateVehicleManager();
    var managerCompat = VehicleControllersCompat.InitFromUnknown(manager);
    Assert.That(managerCompat, Is.Not.Null);
    Assert.That(managerCompat!.IsVehicleShip, Is.True);
    Assert.That(managerCompat.IsValheimShip, Is.False);
    Assert.That(managerCompat.VehicleShipInstance == manager, Is.True);
    Assert.That(managerCompat.ShipInstance == null, Is.True);
    Assert.That(managerCompat.m_controlGuiPos == managerGuiPos, Is.True);
    Assert.That(VehicleControllersCompat.InitFromUnknown(managerCompat), Is.SameAs(managerCompat));

    var (ship, _, shipGuiPos) = CreateShip();
    var shipCompat = VehicleControllersCompat.InitFromUnknown(ship);
    Assert.That(shipCompat, Is.Not.Null);
    Assert.That(shipCompat!.IsValheimShip, Is.True);
    Assert.That(shipCompat.IsVehicleShip, Is.False);
    Assert.That(shipCompat.ShipInstance == ship, Is.True);
    Assert.That(shipCompat.VehicleShipInstance == null, Is.True);
    Assert.That(shipCompat.m_controlGuiPos == shipGuiPos, Is.True);
  }

  [Test]
  public void DestroyedInstances_ReportFalseAndReturnDefaults()
  {
    var (manager, _, _, _, _) = CreateVehicleManager();
    var managerCompat = VehicleControllersCompat.InitFromUnknown(manager)!;
    UnityEngine.Object.DestroyImmediate(manager);

    Assert.That(managerCompat.IsVehicleShip, Is.False);
    Assert.That(managerCompat.GetNetView(), Is.Null);
    Assert.That(managerCompat.NetView, Is.Null);
    Assert.That(managerCompat.IsOwner(), Is.False);

    var (ship, _, _) = CreateShip(PrefabNames.MBRaft);
    var shipCompat = VehicleControllersCompat.InitFromUnknown(ship)!;
    UnityEngine.Object.DestroyImmediate(ship);

    Assert.That(shipCompat.IsValheimShip, Is.False);
    Assert.That(shipCompat.IsMbRaft, Is.False);
    Assert.That(shipCompat.GetNetView(), Is.Null);
    Assert.That(shipCompat.NetView, Is.Null);
    Assert.That(shipCompat.IsOwner(), Is.False);
  }

  [Test]
  public void IsMbRaft_ChecksShipGameObjectName()
  {
    var (raft, _, _) = CreateShip($"{PrefabNames.MBRaft}(Clone)");
    var raftCompat = VehicleControllersCompat.InitFromUnknown(raft)!;
    Assert.That(raftCompat.IsMbRaft, Is.True);

    var (karve, _, _) = CreateShip("Karve(Clone)");
    var karveCompat = VehicleControllersCompat.InitFromUnknown(karve)!;
    Assert.That(karveCompat.IsMbRaft, Is.False);

    var (manager, _, _, _, _) = CreateVehicleManager(PrefabNames.MBRaft);
    var managerCompat = VehicleControllersCompat.InitFromUnknown(manager)!;
    Assert.That(managerCompat.IsMbRaft, Is.False);
  }

  [Test]
  public void VehicleShip_DelegatesAllControlsQueriesAndNetViews()
  {
    var (manager, movement, onboard, nview, _) = CreateVehicleManager();
    var compat = VehicleControllersCompat.InitFromUnknown(manager)!;

    Assert.That(compat.m_nview == nview, Is.True);
    Assert.That(compat.GetNetView() == nview, Is.True);
    Assert.That(compat.NetView == nview, Is.True);

    _fakeNvValid = true;
    _fakeNvOwner = true;
    Assert.That(compat.IsOwner(), Is.True);
    _fakeNvOwner = false;
    Assert.That(compat.IsOwner(), Is.False);

    // Speed transitions via Forward / Backward / Stop
    VehicleSpeedField.SetValue(movement, Ship.Speed.Stop);
    compat.Forward();
    Assert.That(compat.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Slow));
    Assert.That(_rpcCalls, Has.Count.EqualTo(1));
    Assert.That(_rpcCalls[0].method, Is.EqualTo(nameof(VehicleMovementController.RPC_SpeedChange)));

    compat.Backward();
    Assert.That(compat.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));

    VehicleSpeedField.SetValue(movement, Ship.Speed.Full);
    compat.Stop();
    Assert.That(compat.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));

    // ApplyControls / ApplyControlls updates rudder and sends forward change
    _unity.Registry.FixedDeltaTime = 0.2f;
    MovementRudderValueField.SetValue(movement, 0f);
    MovementForwardPressedField.SetValue(movement, false);
    MovementBackwardPressedField.SetValue(movement, false);
    _rpcCalls.Clear();
    compat.ApplyControls(new Vector3(1f, 0f, 1f));
    Assert.That(compat.GetRudder(), Is.EqualTo(0.5f).Within(0.0001f));
    Assert.That(compat.GetRudderValue(), Is.EqualTo(0.05f).Within(0.0001f));
    Assert.That(_rpcCalls, Has.Count.EqualTo(1));

    // UpdateControls / UpdateControlls writes ZDO when owner
    _fakeNvOwner = true;
    _fakeNvHasOwner = true;
    _zdoInts.Clear();
    _zdoFloats.Clear();
    compat.UpdateControls(0.02f);
    Assert.That(_zdoInts[ZDOVars.s_forward], Is.EqualTo((int)compat.GetSpeedSetting()));
    Assert.That(_zdoFloats[ZDOVars.s_rudder], Is.EqualTo(compat.GetRudderValue()).Within(0.0001f));

    // Player onboard checks across all overloads
    var onboardZdoid = new ZDOID(10, 1);
    var absentZdoid = new ZDOID(20, 1);
    var onboardPlayer = CreatePlayer("OnboardPlayer", 101L, onboardZdoid);
    var absentPlayer = CreatePlayer("AbsentPlayer", 202L, absentZdoid);
    onboard.m_localPlayers.Add(onboardPlayer);

    Assert.That(compat.IsPlayerInBoat(onboardZdoid), Is.True);
    Assert.That(compat.IsPlayerInBoat(absentZdoid), Is.False);
    Assert.That(compat.IsPlayerInBoat(onboardPlayer), Is.True);
    Assert.That(compat.IsPlayerInBoat(absentPlayer), Is.False);
    Assert.That(compat.IsPlayerInBoat(101L), Is.True);
    Assert.That(compat.IsPlayerInBoat(202L), Is.False);
    Assert.That(compat.IsPlayerInBoat(999L), Is.False);

    // Wind & yaw queries
    _fakeWindDir = Vector3.right;
    _fakeIsWindControlActive = false;
    Assert.That(compat.GetWindAngle(), Is.EqualTo(-90f).Within(0.01f));

    // NOTE: VehicleControllersCompat.GetWindAngleFactor() calls ValheimBaseGameShip.GetWindAngleFactor()
    // because VehicleMovementController hides it with `private new float GetWindAngleFactor()`.
    _fakeWindDir = Vector3.back;
    var expectedFactor = movement.GetWindAngleFactor();
    Assert.That(compat.GetWindAngleFactor(), Is.EqualTo(expectedFactor).Within(0.0001f));

    _fakeMainCamera = null;
    Assert.That(compat.GetShipYawAngle(), Is.EqualTo(0f));

    var camGo = new GameObject("MainCamera");
    camGo.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
    _fakeMainCamera = camGo.AddComponent<Camera>();
    Assert.That(Mathf.DeltaAngle(compat.GetShipYawAngle(), 90f), Is.EqualTo(0f).Within(0.01f));
  }

  [Test]
  public void ValheimShip_DelegatesAllControlsQueriesAndNetViews()
  {
    var (ship, nview, _) = CreateShip();
    var compat = VehicleControllersCompat.InitFromUnknown(ship)!;

    Assert.That(compat.m_nview == nview, Is.True);
    Assert.That(compat.GetNetView() == nview, Is.True);
    Assert.That(compat.NetView == nview, Is.True);

    _shipIsOwner = true;
    Assert.That(compat.IsOwner(), Is.True);
    _shipIsOwner = false;
    Assert.That(compat.IsOwner(), Is.False);

    var inputDir = new Vector3(-0.75f, 0f, 1f);
    compat.ApplyControls(inputDir);
    Assert.That(_shipApplyControlsCalls, Is.EqualTo(1));
    Assert.That(_shipLastApplyControls, Is.EqualTo(inputDir));

    compat.Forward();
    compat.Backward();
    compat.Stop();
    Assert.That(_shipForwardCalls, Is.EqualTo(1));
    Assert.That(_shipBackwardCalls, Is.EqualTo(1));
    Assert.That(_shipStopCalls, Is.EqualTo(1));

    compat.UpdateControls(0.125f);
    Assert.That(_shipUpdateControlsCalls, Is.EqualTo(1));
    Assert.That(_shipLastUpdateControlsDt, Is.EqualTo(0.125f).Within(0.0001f));

    var zdoid = new ZDOID(77, 3);
    var player = CreatePlayer("ShipPlayer", 555L, zdoid);
    _shipIsPlayerInBoatZdoidResult = true;
    _shipIsPlayerInBoatPlayerResult = true;
    _shipIsPlayerInBoatIdResult = true;

    Assert.That(compat.IsPlayerInBoat(zdoid), Is.True);
    Assert.That(_shipLastPlayerZdoid, Is.EqualTo(zdoid));
    Assert.That(compat.IsPlayerInBoat(player), Is.True);
    Assert.That(_shipLastPlayer == player, Is.True);
    Assert.That(compat.IsPlayerInBoat(555L), Is.True);
    Assert.That(_shipLastPlayerId, Is.EqualTo(555L));

    _shipWindAngle = 33.5f;
    _shipWindAngleFactor = 0.85f;
    _shipSpeedSetting = Ship.Speed.Half;
    _shipRudder = -0.4f;
    _shipRudderValue = 0.65f;
    _shipYawAngle = -120f;

    Assert.That(compat.GetWindAngle(), Is.EqualTo(33.5f));
    Assert.That(compat.GetWindAngleFactor(), Is.EqualTo(0.85f));
    Assert.That(compat.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Half));
    Assert.That(compat.GetRudder(), Is.EqualTo(-0.4f));
    Assert.That(compat.GetRudderValue(), Is.EqualTo(0.65f));
    Assert.That(compat.GetShipYawAngle(), Is.EqualTo(-120f));
  }

  [Test]
  public void UpdateRudder_LogsError()
  {
    var compat = new VehicleControllersCompat();

    compat.UpdateRudder(0.02f, true);

    Assert.That(_loggedMessages, Has.Count.EqualTo(1));
    Assert.That(_loggedMessages[0].level, Is.EqualTo(LogLevel.Error));
    Assert.That(_loggedMessages[0].message, Does.Contain("Called UpdateRudder but not implemented in vehicle compat"));
  }

  [Test]
  public void AutoProperties_RoundTripAssignedValues()
  {
    var (manager, movement, onboard, _, _) = CreateVehicleManager();
    var rudderGo = new GameObject("Rudder");
    var floatCollider = new GameObject("FloatCollider").AddComponent<BoxCollider>();
    var controlGuiGo = new GameObject("ControlGui");
    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    var configSync = (VehicleConfigSyncComponent)RuntimeHelpers.GetUninitializedObject(typeof(VehicleConfigSyncComponent));
    var landController = Substitute.For<ILandVehicleController>();

    var compat = new VehicleControllersCompat
    {
      RudderObject = rudderGo,
      FloatCollider = floatCollider,
      ControlGuiPosition = controlGuiGo.transform,
      m_controlGuiPos = controlGuiGo.transform,
      PiecesController = pieces,
      MovementController = movement,
      VehicleConfigSync = configSync,
      OnboardController = onboard,
      LandMovementController = landController,
      Manager = manager
    };

    Assert.That(compat.RudderObject == rudderGo, Is.True);
    Assert.That(compat.FloatCollider == floatCollider, Is.True);
    Assert.That(compat.ControlGuiPosition == controlGuiGo.transform, Is.True);
    Assert.That(compat.m_controlGuiPos == controlGuiGo.transform, Is.True);
    Assert.That(ReferenceEquals(compat.PiecesController, pieces), Is.True);
    Assert.That(compat.MovementController == movement, Is.True);
    Assert.That(ReferenceEquals(compat.VehicleConfigSync, configSync), Is.True);
    Assert.That(compat.OnboardController == onboard, Is.True);
    Assert.That(compat.LandMovementController, Is.SameAs(landController));
    Assert.That(compat.Manager == manager, Is.True);
  }

  // Harmony boundary prefixes
  private static bool SkipPrefix() => false;

  private static bool ZNetView_IsValid_Prefix(ref bool __result)
  {
    __result = _fakeNvValid;
    return false;
  }

  private static bool ZNetView_IsOwner_Prefix(ref bool __result)
  {
    __result = _fakeNvOwner;
    return false;
  }

  private static bool ZNetView_HasOwner_Prefix(ref bool __result)
  {
    __result = _fakeNvHasOwner;
    return false;
  }

  private static bool ZNetView_GetZDO_Prefix(ZNetView __instance, ref ZDO? __result)
  {
    _zdosByView.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool ZNetView_InvokeRPC_Prefix(long targetID, string method, object[] parameters)
  {
    _rpcCalls.Add((targetID, method, parameters));
    return false;
  }

  private static bool ZDO_SetInt_Prefix(int hash, int value)
  {
    _zdoInts[hash] = value;
    return false;
  }

  private static bool ZDO_SetFloat_Prefix(int hash, float value)
  {
    _zdoFloats[hash] = value;
    return false;
  }

  private static bool ZDO_GetInt_Prefix(int hash, int defaultValue, ref int __result)
  {
    __result = _zdoInts.TryGetValue(hash, out var value) ? value : defaultValue;
    return false;
  }

  private static bool ZDO_GetFloat_Prefix(int hash, float defaultValue, ref float __result)
  {
    __result = _zdoFloats.TryGetValue(hash, out var value) ? value : defaultValue;
    return false;
  }

  private static bool ZNet_IsDedicated_Prefix(ref bool __result)
  {
    __result = _fakeIsDedicated;
    return false;
  }

  private static bool EnvMan_Instance_Prefix(ref EnvMan? __result)
  {
    __result = _fakeEnvMan;
    return false;
  }

  private static bool EnvMan_GetWindDir_Prefix(ref Vector3 __result)
  {
    __result = _fakeWindDir;
    return false;
  }

  private static bool Utils_GetMainCamera_Prefix(ref Camera? __result)
  {
    __result = _fakeMainCamera;
    return false;
  }

  private static bool WaterZoneUtils_IsOnboard_Prefix(ref bool __result)
  {
    __result = _fakeIsOnboard;
    return false;
  }

  private static bool IsWindControlActive_Prefix(ref bool __result)
  {
    __result = _fakeIsWindControlActive;
    return false;
  }

  private static bool Player_GetPlayer_Prefix(long playerID, ref Player? __result)
  {
    _playersById.TryGetValue(playerID, out __result);
    return false;
  }

  private static bool Character_GetZDOID_Prefix(Character __instance, ref ZDOID __result)
  {
    if (__instance is Player player && _playerZdoids.TryGetValue(player, out var zdoid))
    {
      __result = zdoid;
      return false;
    }

    __result = ZDOID.None;
    return false;
  }

  private static bool JotunnLogger_Log_Prefix(LogLevel level, object data)
  {
    _loggedMessages.Add((level, data?.ToString() ?? string.Empty));
    return false;
  }

  private static bool JotunnLogger_LogError_Prefix(object data)
  {
    _loggedMessages.Add((LogLevel.Error, data?.ToString() ?? string.Empty));
    return false;
  }

  private static bool Ship_IsOwner_Prefix(ref bool __result)
  {
    __result = _shipIsOwner;
    return false;
  }

  private static bool Ship_ApplyControlls_Prefix(Vector3 dir)
  {
    _shipApplyControlsCalls++;
    _shipLastApplyControls = dir;
    return false;
  }

  private static bool Ship_Forward_Prefix()
  {
    _shipForwardCalls++;
    return false;
  }

  private static bool Ship_Backward_Prefix()
  {
    _shipBackwardCalls++;
    return false;
  }

  private static bool Ship_Stop_Prefix()
  {
    _shipStopCalls++;
    return false;
  }

  private static bool Ship_UpdateControlls_Prefix(float dt)
  {
    _shipUpdateControlsCalls++;
    _shipLastUpdateControlsDt = dt;
    return false;
  }

  private static bool Ship_IsPlayerInBoat_ZDOID_Prefix(ZDOID zdoid, ref bool __result)
  {
    _shipLastPlayerZdoid = zdoid;
    __result = _shipIsPlayerInBoatZdoidResult;
    return false;
  }

  private static bool Ship_IsPlayerInBoat_Player_Prefix(Player player, ref bool __result)
  {
    _shipLastPlayer = player;
    __result = _shipIsPlayerInBoatPlayerResult;
    return false;
  }

  private static bool Ship_IsPlayerInBoat_Long_Prefix(long playerID, ref bool __result)
  {
    _shipLastPlayerId = playerID;
    __result = _shipIsPlayerInBoatIdResult;
    return false;
  }

  private static bool Ship_GetWindAngle_Prefix(ref float __result)
  {
    __result = _shipWindAngle;
    return false;
  }

  private static bool Ship_GetWindAngleFactor_Prefix(ref float __result)
  {
    __result = _shipWindAngleFactor;
    return false;
  }

  private static bool Ship_GetSpeedSetting_Prefix(ref Ship.Speed __result)
  {
    __result = _shipSpeedSetting;
    return false;
  }

  private static bool Ship_GetRudder_Prefix(ref float __result)
  {
    __result = _shipRudder;
    return false;
  }

  private static bool Ship_GetRudderValue_Prefix(ref float __result)
  {
    __result = _shipRudderValue;
    return false;
  }

  private static bool Ship_GetShipYawAngle_Prefix(ref float __result)
  {
    __result = _shipYawAngle;
    return false;
  }
}
