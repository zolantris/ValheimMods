using System;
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
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.ValheimVehicles.Components;

namespace ValheimVehicles.Tests.Propulsion;

[TestFixture]
[NonParallelizable]
public class SteeringWheelComponentTests
{
  private sealed class FakeControllers : IVehicleControllers
  {
    public VehicleManager? Manager { get; set; }
    public VehicleMovementController? MovementController { get; set; }
    public VehiclePiecesController? PiecesController { get; set; }
    public VehicleOnboardController? OnboardController { get; set; }
    public global::Zolantris.ModUtils.Interfaces.ILandVehicleController? LandMovementController { get; set; }
    public VehicleConfigSyncComponent? VehicleConfigSync { get; set; }
  }

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private string _tempCfgPath = string.Empty;

  private static readonly FieldInfo CharacterAnimatorField =
    typeof(Character).GetField("m_animator", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly Type AnimatorType = CharacterAnimatorField.FieldType;
  private static readonly Type AvatarIkGoalType = AnimatorType.GetMethod("SetIKPositionWeight", new[] { AnimatorType.Assembly.GetType("UnityEngine.AvatarIKGoal")!, typeof(float) })!.GetParameters()[0].ParameterType;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly Type? LocalizationType =
    Type.GetType("Localization, assembly_guiutils") ?? AccessTools.TypeByName("Localization");
  private static readonly Type? ZInputType =
    Type.GetType("ZInput, assembly_guiutils") ?? AccessTools.TypeByName("ZInput");
  private static readonly FieldInfo? LocalizationInstanceField =
    LocalizationType?.GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZInputInstanceField =
    ZInputType?.GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

  private static bool _fakeNvValid = true;
  private static bool _fakeBoolValue;
  private static long _fakeOwnerId = 100L;
  private static bool _fakeAttached;
  private static bool _fakeAttachedToShip;
  private static bool _fakeOnboard;
  private static bool _fakeManualCannon;
  private static int _attachStopCalls;
  private static int _sendReqControlCalls;
  private static int _sendReleaseControlCalls;
  private static int _applyControlsCalls;
  private static int _ikWeightCalls;
  private static int _ikPosCalls;

  private Func<LandVehiclePowerConfig>? _prevPowerConfigProvider;
  private object? _prevLoc;
  private object? _prevZInput;
  private ConfigEntry<bool>? _prevShowStats;
  private ConfigEntry<bool>? _prevAllowFlight;
  private ConfigEntry<bool>? _prevWaterBallast;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.steeringwheel.{Guid.NewGuid():N}");

    _prevPowerConfigProvider = VehiclePowerConfigBridge.ConfigProvider;
    _prevLoc = LocalizationInstanceField?.GetValue(null);
    _prevZInput = ZInputInstanceField?.GetValue(null);
    _prevShowStats = PropulsionConfig.ShowShipStats;
    _prevAllowFlight = PropulsionConfig.AllowFlight;
    _prevWaterBallast = WaterConfig.WaterBallastEnabled;

    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_wheel_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    PropulsionConfig.ShowShipStats = cfg.Bind("Propulsion", "ShowShipStats", false);
    PropulsionConfig.AllowFlight = cfg.Bind("Propulsion", "AllowFlight", true);
    WaterConfig.WaterBallastEnabled = cfg.Bind("Water", "WaterBallastEnabled", true);

    if (LocalizationType != null) LocalizationInstanceField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(LocalizationType));
    if (ZInputType != null) ZInputInstanceField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(ZInputType));

    _fakeNvValid = true;
    _fakeBoolValue = false;
    _fakeOwnerId = 100L;
    _fakeAttached = false;
    _fakeAttachedToShip = false;
    _fakeOnboard = true;
    _fakeManualCannon = false;
    _attachStopCalls = 0;
    _sendReqControlCalls = 0;
    _sendReleaseControlCalls = 0;
    _applyControlsCalls = 0;
    _ikWeightCalls = 0;
    _ikPosCalls = 0;

    if (LocalizationType != null)
      PatchPrefix(AccessTools.Method(LocalizationType, "Localize", new[] { typeof(string) }), nameof(Localize_Prefix));
    if (ZInputType != null)
      PatchPrefix(AccessTools.Method(ZInputType, "GetBoundKeyString", new[] { typeof(string), typeof(bool) })
        ?? AccessTools.Method(ZInputType, "GetBoundKeyString", new[] { typeof(string) }), nameof(GetBoundKey_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ReturnBool_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }), nameof(ZdoGetBool_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(bool) }), nameof(ZdoSetBool_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetOwner)), nameof(ZdoGetOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.IgnoreCameraCollisions)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), nameof(HoverFadeText.Show)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(HoverFadeText), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.GetIsAnchoredSafe)), nameof(ReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.InitializeWheelWithShip)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdatePlayerOnShip)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SendRequestControl)), nameof(SendReqControl_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SendReleaseControl)), nameof(SendReleaseControl_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.ApplyControls)), nameof(ApplyControls_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.IsDocked)), nameof(ReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.GetLandVehiclePowerHoverStatus)), nameof(PowerStatus_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.GetSailingForce)), nameof(SailingForce_Prefix));
    PatchPrefix(AccessTools.Method(typeof(TargetController), nameof(TargetController.HandleManualCannonControls)), nameof(ManualCannon_Prefix));
    PatchPrefix(AccessTools.Method(typeof(WaterZoneUtils), nameof(WaterZoneUtils.IsOnboard), new[] { typeof(Character) }), nameof(IsOnboard_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsAttached)), nameof(IsAttached_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.IsAttachedToShip)), nameof(IsAttachedToShip_Prefix));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.AttachStop)), nameof(AttachStop_Prefix));
    PatchPrefix(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.AttachStop)), nameof(AttachStop_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetStandingOnShip)), nameof(ReturnNull));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)), nameof(PlayerId_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetOwner)), nameof(ZdoGetOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)), nameof(PlayerName_Prefix));
    PatchPrefix(AccessTools.Method(AnimatorType, "SetIKPositionWeight", new[] { AvatarIkGoalType, typeof(float) }), nameof(IkWeight_Prefix));
    PatchPrefix(AccessTools.Method(AnimatorType, "SetIKPosition", new[] { AvatarIkGoalType, typeof(Vector3) }), nameof(IkPos_Prefix));
  }

  [TearDown]
  public void TearDown()
  {
    VehiclePowerConfigBridge.ConfigProvider = _prevPowerConfigProvider;
    LocalizationInstanceField?.SetValue(null, _prevLoc);
    ZInputInstanceField?.SetValue(null, _prevZInput);
    PropulsionConfig.ShowShipStats = _prevShowStats!;
    PropulsionConfig.AllowFlight = _prevAllowFlight!;
    WaterConfig.WaterBallastEnabled = _prevWaterBallast!;
    _harmony.UnpatchAll(_harmony.Id);
    _rbModule.Reset();
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      File.Delete(_tempCfgPath);
    }
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(SteeringWheelComponentTests), prefixName));
  }

  private static bool Skip() => false;
  private static bool ReturnFalse(ref bool __result) { __result = false; return false; }
  private static bool ReturnNull(ref object? __result) { __result = null; return false; }
  private static bool ReturnBool_Prefix(ref bool __result) { __result = _fakeNvValid; return false; }
  private static bool Localize_Prefix(string __0, ref string __result) { __result = __0; return false; }
  private static bool GetBoundKey_Prefix(ref string __result) { __result = "LeftShift"; return false; }
  private static bool ZdoGetBool_Prefix(ref bool __result) { __result = _fakeBoolValue; return false; }
  private static bool ZdoSetBool_Prefix(bool __1) { _fakeBoolValue = __1; return false; }
  private static bool ZdoGetOwner_Prefix(ref long __result) { __result = _fakeOwnerId; return false; }
  private static bool PowerStatus_Prefix(ref string __result) { __result = "Power: 100/100"; return false; }
  private static bool SailingForce_Prefix(ref float __result) { __result = 42f; return false; }
  private static bool ManualCannon_Prefix(ref bool __result) { __result = _fakeManualCannon; return false; }
  private static bool IsOnboard_Prefix(ref bool __result) { __result = _fakeOnboard; return false; }
  private static bool IsAttached_Prefix(ref bool __result) { __result = _fakeAttached; return false; }
  private static bool IsAttachedToShip_Prefix(ref bool __result) { __result = _fakeAttachedToShip; return false; }
  private static bool AttachStop_Prefix() { _attachStopCalls++; return false; }
  private static bool SendReqControl_Prefix() { _sendReqControlCalls++; return false; }
  private static bool SendReleaseControl_Prefix() { _sendReleaseControlCalls++; return false; }
  private static bool ApplyControls_Prefix() { _applyControlsCalls++; return false; }
  private static bool PlayerId_Prefix(ref long __result) { __result = 55L; return false; }
  private static bool PlayerName_Prefix(ref string __result) { __result = "Viking"; return false; }
  private static bool IkWeight_Prefix() { _ikWeightCalls++; return false; }
  private static bool IkPos_Prefix() { _ikPosCalls++; return false; }

  private (GameObject root, SteeringWheelComponent wheel, FakeControllers controllers) CreateWheelRig(bool isLandVehicle = false)
  {
    var root = new GameObject("SteeringWheel");
    var attach = new GameObject("attachpoint");
    attach.transform.SetParent(root.transform, false);
    var controlsGo = new GameObject("controls");
    controlsGo.transform.SetParent(root.transform, false);
    var wheelTr = new GameObject("wheel");
    wheelTr.transform.SetParent(controlsGo.transform, false);
    var spokeL = new GameObject("grabpoint_left");
    spokeL.transform.SetParent(wheelTr.transform, false);
    spokeL.transform.localPosition = new Vector3(0.5f, 0.2f, 0f);
    var spokeR = new GameObject("grabpoint_right");
    spokeR.transform.SetParent(wheelTr.transform, false);
    spokeR.transform.localPosition = new Vector3(-0.5f, -0.2f, 0f);
    var hoverGo = new GameObject("wheel_state_hover_message");
    hoverGo.transform.SetParent(root.transform, false);

    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(root, nv);

    var wheel = root.AddComponent<SteeringWheelComponent>();
    wheel.m_nview = nv;
    wheel.m_zdo = zdo;

    var vehicleGo = new GameObject("Vehicle");
    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    manager.m_nview = nv;
    manager.vehicleVariant = VehicleVariant.All;
    typeof(VehicleManager).GetField("m_isLandVehicle", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, isLandVehicle);
    _unity.Registry.RegisterComponent(vehicleGo, manager);

    var movement = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    movement.Manager = manager;
    _unity.Registry.RegisterComponent(vehicleGo, movement);

    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    pieces.Manager = manager;
    pieces.cachedTotalSailArea = 15f;
    pieces.m_anchorPieces = new List<ZNetView>();
    var tc = vehicleGo.AddComponent<TargetController>();
    _unity.Registry.RegisterComponent(vehicleGo, pieces);

    var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    onboard.m_localPlayers = new HashSet<Player>();
    _unity.Registry.RegisterComponent(vehicleGo, onboard);

    manager.MovementController = movement;
    manager.PiecesController = pieces;
    manager.OnboardController = onboard;

    var controllers = new FakeControllers
    {
      Manager = manager,
      MovementController = movement,
      PiecesController = pieces,
      OnboardController = onboard
    };

    wheel.InitializeControls(nv, null);
    wheel.InitializeControls(nv, controllers);
    return (root, wheel, controllers);
  }

  [Test]
  public void HoverText_Stats_LandVehiclePower_And_BasicProperties()
  {
    Assert.That(SteeringWheelComponent.GetAnchorHotkeyString(), Is.EqualTo("LeftShift"));
    Assert.That(SteeringWheelComponent.GetAnchorActionMessage(true, "Shift"), Does.Contain("Shift"));
    Assert.That(SteeringWheelComponent.GetAnchorActionMessage(false, "Shift"), Does.Contain("Shift"));

    var (_, wheel, controllers) = CreateWheelRig(isLandVehicle: false);
    Assert.That(wheel.GetHoverOffset(), Is.EqualTo(0f));
    _ = wheel.GetHoverName();
    Assert.That(wheel.IsValid(), Is.True);
    Assert.That(wheel.GetPosition(), Is.EqualTo(wheel.transform.position));
    Assert.That(wheel.GetControlledComponent(), Is.SameAs(controllers.Manager));
    Assert.That(wheel.UseItem(null!, null!), Is.False);
    Assert.That(wheel.m_zdo, Is.Not.Null);

    // TryGetShipStats off & on
    Assert.That(wheel.TryGetShipStats(out _), Is.False);
    PropulsionConfig.ShowShipStats.Value = true;
    Assert.That(wheel.TryGetShipStats(out var stats), Is.True);
    Assert.That(stats, Does.Contain("15"));
    Assert.That(stats, Does.Contain("42"));

    // HoverText for sea/air/all vehicle with owner + beached + anchor piece + tutorial
    controllers.MovementController!.PiecesController = controllers.PiecesController;
    controllers.MovementController!.MovementController = controllers.MovementController;
    controllers.PiecesController!.m_anchorPieces.Add((ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView)));
    var fakePlayer = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    controllers.OnboardController!.m_localPlayers.Add(fakePlayer);
    controllers.MovementController!.isBeached = true;
    _fakeBoolValue = true;
    var hover = wheel.GetHoverText();
    Assert.That(hover, Does.Contain("Viking"));
    _fakeBoolValue = false;

    // Awake without ZNetView hits WaitForZNetView path
    var bareGo = new GameObject("BareWheel");
    new GameObject("attachpoint").transform.SetParent(bareGo.transform, false);
    var bareControls = new GameObject("controls");
    bareControls.transform.SetParent(bareGo.transform, false);
    new GameObject("wheel").transform.SetParent(bareControls.transform, false);
    new GameObject("wheel_state_hover_message").transform.SetParent(bareGo.transform, false);
    Assert.That(bareGo.AddComponent<SteeringWheelComponent>(), Is.Not.Null);

    // Land vehicle with RequirePower true & false (exercises VehiclePowerConfigBridge.RequirePower)
    var (_, landWheel, _) = CreateWheelRig(isLandVehicle: true);
    VehiclePowerConfigBridge.ConfigProvider = () => new LandVehiclePowerConfig { RequirePower = true };
    Assert.That(landWheel.GetHoverText(), Does.Contain("Power: 100/100"));
    VehiclePowerConfigBridge.ConfigProvider = () => new LandVehiclePowerConfig { RequirePower = false };
    Assert.That(landWheel.GetHoverText(), Does.Not.Contain("Power: 100/100"));

    // Missing controllers guards
    landWheel.ControllersInstance = new FakeControllers();
    Assert.That(landWheel.GetHoverText(), Is.Not.Empty);
    landWheel.ControllersInstance = null;
    Assert.That(landWheel.GetHoverText(), Is.Not.Empty);
  }

  [Test]
  public void Interact_Controls_HoverMessages_Spokes_And_IK()
  {
    var (_, wheel, controllers) = CreateWheelRig();
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    var playerGo = new GameObject("Player");
    _unity.Registry.RegisterComponent(playerGo, player);

    // Hold ignored
    Assert.That(wheel.Interact(player, hold: true, alt: false), Is.False);
    // Alt toggles tutorial
    wheel.lastToggleTime = -10f;
    Assert.That(wheel.Interact(player, hold: false, alt: true), Is.True);
    Assert.That(wheel.showTutorial, Is.False);
    wheel.ToggleTutorial(); // cooldown ignored
    _fakeNvValid = false;
    wheel.lastToggleTime = -20f;
    wheel.ToggleTutorial(); // invalid ZNetView early return
    _fakeNvValid = true;

    // Already attached -> AttachStop
    _fakeAttached = true;
    Assert.That(wheel.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(_attachStopCalls, Is.EqualTo(1));
    _fakeAttached = false;

    // Normal onboard interact requests control
    Assert.That(wheel.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(_sendReqControlCalls, Is.EqualTo(1));

    // Not onboard -> returns false
    _fakeOnboard = false;
    Assert.That(wheel.Interact(player, hold: false, alt: false), Is.False);
    _fakeOnboard = true;

    // Cooldown prevents instant re-attach
    wheel.OnUseStop(player);
    Assert.That(_sendReleaseControlCalls, Is.EqualTo(1));
    Assert.That(wheel.Interact(player, hold: false, alt: false), Is.False);

    // Player in onboard list matches ID
    controllers.OnboardController!.m_localPlayers.Add(player);
    Assert.That(wheel.Interact(player, hold: false, alt: false), Is.True);
    Assert.That(_sendReqControlCalls, Is.EqualTo(2));

    // ApplyControlls: manual cannon intercepts vs normal movement
    var prevCannonService = global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(global::Cannons.Services.CannonVehicleService.Instance);
    try
    {
      _fakeManualCannon = true;
      wheel.ApplyControlls(Vector3.forward, Vector3.forward, false, false, false);
      Assert.That(_applyControlsCalls, Is.EqualTo(0));
      _fakeManualCannon = false;
      wheel.ApplyControlls(Vector3.forward, Vector3.forward, false, false, false);
      Assert.That(_applyControlsCalls, Is.EqualTo(1));
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(prevCannonService);
    }
    var savedPieces = controllers.PiecesController;
    controllers.PiecesController = null;
    wheel.ApplyControlls(Vector3.forward, Vector3.forward, false, false, false);
    controllers.PiecesController = savedPieces;

    // Hover messages
    wheel.UpdateSteeringHoverMessage("Hello");
    wheel.UpdateSteeringHoverMessage(AnchorState.Lowering, "Lowering");
    wheel.UpdateSteeringHoverMessage(AnchorState.Lowering, "Ignored");
    Assert.That(wheel.steeringWheelHoverText.currentText, Is.EqualTo("Lowering"));

    // Spokes & IK (including left.x > 0 / right.x < 0 target spoke transition branches)
    wheel.UpdateSpokes();
    Assert.That(wheel.m_spokes.Count, Is.EqualTo(2));
    var animator = RuntimeHelpers.GetUninitializedObject(AnimatorType);
    var updateIk = typeof(SteeringWheelComponent).GetMethod("UpdateIK")!;
    updateIk.Invoke(wheel, new[] { animator });
    Assert.That(_ikWeightCalls, Is.EqualTo(2));
    Assert.That(_ikPosCalls, Is.EqualTo(2));

    // Force left spoke onto +X side and right spoke onto -X side to hit GetWheelHandOffset
    var leftHandField = typeof(SteeringWheelComponent).GetField("m_currentLeftHand", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var rightHandField = typeof(SteeringWheelComponent).GetField("m_currentRightHand", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var targetLeftField = typeof(SteeringWheelComponent).GetField("m_targetLeftHand", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var targetRightField = typeof(SteeringWheelComponent).GetField("m_targetRightHand", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var posSpoke = wheel.m_spokes[0];
    var negSpoke = wheel.m_spokes[1];
    posSpoke.localPosition = new Vector3(1f, 0.5f, 0f);
    negSpoke.localPosition = new Vector3(-1f, -0.5f, 0f);
    targetLeftField.SetValue(wheel, null);
    targetRightField.SetValue(wheel, null);
    leftHandField.SetValue(wheel, posSpoke);
    rightHandField.SetValue(wheel, posSpoke);
    updateIk.Invoke(wheel, new[] { animator });
    targetLeftField.SetValue(wheel, null);
    targetRightField.SetValue(wheel, null);
    leftHandField.SetValue(wheel, negSpoke);
    rightHandField.SetValue(wheel, negSpoke);
    updateIk.Invoke(wheel, new[] { animator });

    // Trigger OnDestroy cleanup
    UnityEngine.Object.DestroyImmediate(wheel.gameObject);
  }
}
