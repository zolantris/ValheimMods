using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DynamicLocations.Controllers;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class VehicleOnboardControllerCoverageTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;

  private Player? _origLocalPlayer;
  private GameCamera? _origGameCamera;
  private ZNet? _origZNet;
  private bool _origHasConfigPanelOpened;
  private float _origMaxDist;
  private int _origBlockingWaterMask;

  private static readonly FieldInfo LocalPlayerField = AccessTools.Field(typeof(Player), "m_localPlayer")!;
  private static readonly FieldInfo GameCameraInstanceField = AccessTools.Field(typeof(GameCamera), "m_instance")!;
  private static readonly FieldInfo ZNetInstanceField = AccessTools.Field(typeof(ZNet), "m_instance")!;
  private static readonly FieldInfo CharacterBodyField = AccessTools.Field(typeof(Character), "m_body")!;
  private static readonly FieldInfo CharacterNViewField = AccessTools.Field(typeof(Character), "m_nview")!;
  private static readonly FieldInfo PlayerDoodadField = AccessTools.Field(typeof(Player), "m_doodadController")!;
  private static readonly FieldInfo ZNetViewZdoField = AccessTools.Field(typeof(ZNetView), "m_zdo")!;

  private static readonly Dictionary<Character, ZDOID> CharacterZdoidMap = new();
  private static readonly HashSet<Character> TeleportingCharacters = new();
  private static readonly Dictionary<long, Player?> PlayersById = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeLayers = new();
  private static readonly Dictionary<Rigidbody, bool> RbKinematicMap = new();
  private static readonly List<(Collider A, Collider B, bool Ignore)> IgnoreCollisionCalls = new();
  private static readonly List<ZNetView> AddedTempPieces = new();
  private static readonly List<ZNetView> RemovedTempPieces = new();
  private static int _delayedAnchorCalls;
  private static int _configPanelCloseCalls;
  private static bool _fakeIsDedicated;
  private static bool _fakeIsServer;
  private static bool _fakeIsOnboard;
  private static bool _fakeIsActivationComplete = true;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_onboard_test_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    if (WaterConfig.UnderwaterAccessMode == null)
    {
      WaterConfig.AllowList.Clear();
      new WaterConfig().OnBindConfig(_configFile);
    }
    if (PhysicsConfig.removeCameraCollisionWithObjectsOnBoat == null)
    {
      new PhysicsConfig().OnBindConfig(_configFile);
    }
    if (CameraConfig.CameraZoomOverridesEnabled == null)
    {
      new CameraConfig().OnBindConfig(_configFile);
    }
    if (PrefabConfig.VehicleLandMaxTreadWidth == null)
    {
      new PrefabConfig().OnBindConfig(_configFile);
    }
    if (PropulsionConfig.DefaultPhysicsMode == null)
    {
      new PropulsionConfig().OnBindConfig(_configFile);
    }
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    PhysicsConfig.removeCameraCollisionWithObjectsOnBoat.Value = true;
    CameraConfig.CameraZoomOverridesEnabled.Value = false;

    _origLocalPlayer = (Player?)LocalPlayerField.GetValue(null);
    _origGameCamera = (GameCamera?)GameCameraInstanceField.GetValue(null);
    _origZNet = (ZNet?)ZNetInstanceField.GetValue(null);
    _origHasConfigPanelOpened = VehicleGui.hasConfigPanelOpened;
    _origMaxDist = GameCamera_CullingPatches.originalMaxDistance;
    _origBlockingWaterMask = GameCamera_WaterPatches.BlockingWaterMask;

    LocalPlayerField.SetValue(null, null);
    GameCameraInstanceField.SetValue(null, null);
    ZNetInstanceField.SetValue(null, null);
    VehicleGui.hasConfigPanelOpened = false;
    GameCamera_CullingPatches.originalMaxDistance = 8f;
    GameCamera_WaterPatches.BlockingWaterMask = 0x100;

    ResetState();

    _harmony = new Harmony($"com.valheimvehicles.tests.onboardcov.{Guid.NewGuid():N}");
    InstallPatches(_harmony);
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
  }

  [TearDown]
  public void TearDown()
  {
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Reset();
    ResetState();
    LocalPlayerField.SetValue(null, _origLocalPlayer);
    GameCameraInstanceField.SetValue(null, _origGameCamera);
    ZNetInstanceField.SetValue(null, _origZNet);
    VehicleGui.hasConfigPanelOpened = _origHasConfigPanelOpened;
    GameCamera_CullingPatches.originalMaxDistance = _origMaxDist;
    GameCamera_WaterPatches.BlockingWaterMask = _origBlockingWaterMask;

    _harmony?.UnpatchAll(_harmony.Id);
    WaterConfig.AllowList.Clear();
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity?.Dispose();
  }

  private static void ResetState()
  {
    CharacterZdoidMap.Clear();
    TeleportingCharacters.Clear();
    PlayersById.Clear();
    ColliderIncludeLayers.Clear();
    RbKinematicMap.Clear();
    IgnoreCollisionCalls.Clear();
    AddedTempPieces.Clear();
    RemovedTempPieces.Clear();
    _delayedAnchorCalls = 0;
    _configPanelCloseCalls = 0;
    _fakeIsDedicated = false;
    _fakeIsServer = false;
    _fakeIsOnboard = false;
    _fakeIsActivationComplete = true;

    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    VehicleOnboardController.DelayedExitSubscriptions.Clear();
    typeof(VehicleOnboardController)
      .GetField("_hasExitSubscriptionDelay", BindingFlags.Static | BindingFlags.NonPublic)!
      .SetValue(null, false);
    ValheimBaseGameShip.s_currentShips.Clear();
  }

  private static void InstallPatches(Harmony harmony)
  {
    harmony.Patch(
      AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(ColliderIncludeLayersSetterPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.includeLayers)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(ColliderIncludeLayersGetterPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(RbIsKinematicGetterPrefix)));
    harmony.Patch(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(RbIsKinematicSetterPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(IgnoreCollisionPrefix)));

    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(GetZdoidPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(IsTeleportingPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(IsTeleportingPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayer), new[] { typeof(long) }),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(GetPlayerPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(GetPlayerNamePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNet), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(GameCamera), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNetView), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Player), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ItemDrop), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Pickable), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehiclePiecesController), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleMovementController), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleMovementController), "OnEnable"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleManager), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleManager), "OnEnable"),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    var landAwake = AccessTools.Method(typeof(VehicleLandMovementController), "Awake");
    if (landAwake != null) harmony.Patch(landAwake, prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    var treadAwake = AccessTools.Method(typeof(MovingTreadComponent), "Awake");
    if (treadAwake != null) harmony.Patch(treadAwake, prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(IsDedicatedPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(IsServerPrefix)));

    harmony.Patch(
      AccessTools.Method(typeof(VehicleUnderwater.Helpers.UnderwaterZoneUtils), nameof(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthValues), new[] { typeof(Character), typeof(LiquidType) }),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SkipUpdateDepthValuesPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(WaterZoneUtils), nameof(WaterZoneUtils.IsOnboard), new[] { typeof(Character) }),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(IsOnboardPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddTemporaryPiece), new[] { typeof(ZNetView), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(AddTempPiecePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.RemoveTempPiece), new[] { typeof(ZNetView), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(RemoveTempPiecePrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(VehiclePiecesController), nameof(VehiclePiecesController.IsActivationComplete)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(IsActivationCompletePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SendDelayedAnchor)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SendDelayedAnchorPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(VehicleGui), nameof(VehicleGui.SetConfigPanelState)),
      prefix: new HarmonyMethod(typeof(VehicleOnboardControllerCoverageTests), nameof(SetConfigPanelStatePrefix)));
  }

  private static bool SkipPrefix() => false;

  private static bool ColliderIncludeLayersSetterPrefix(Collider __instance, LayerMask value)
  {
    ColliderIncludeLayers[__instance] = value;
    return false;
  }

  private static bool ColliderIncludeLayersGetterPrefix(Collider __instance, ref LayerMask __result)
  {
    ColliderIncludeLayers.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool RbIsKinematicGetterPrefix(Rigidbody __instance, ref bool __result)
  {
    RbKinematicMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool RbIsKinematicSetterPrefix(Rigidbody __instance, bool value)
  {
    RbKinematicMap[__instance] = value;
    return false;
  }

  private static bool IgnoreCollisionPrefix(Collider collider1, Collider collider2, bool ignore)
  {
    IgnoreCollisionCalls.Add((collider1, collider2, ignore));
    return false;
  }

  private static bool IsActivationCompletePrefix(ref bool __result)
  {
    __result = _fakeIsActivationComplete;
    return false;
  }

  private static bool GetZdoidPrefix(Character __instance, ref ZDOID __result)
  {
    __result = CharacterZdoidMap.TryGetValue(__instance, out var id) ? id : ZDOID.None;
    return false;
  }

  private static bool IsTeleportingPrefix(Character __instance, ref bool __result)
  {
    __result = TeleportingCharacters.Contains(__instance);
    return false;
  }

  private static bool GetPlayerPrefix(long playerID, ref Player? __result)
  {
    PlayersById.TryGetValue(playerID, out __result);
    return false;
  }

  private static bool GetPlayerNamePrefix(Player __instance, ref string __result)
  {
    __result = __instance.gameObject.name;
    return false;
  }

  private static bool IsDedicatedPrefix(ref bool __result)
  {
    __result = _fakeIsDedicated;
    return false;
  }

  private static bool IsServerPrefix(ref bool __result)
  {
    __result = _fakeIsServer;
    return false;
  }

  private static bool SkipUpdateDepthValuesPrefix(ref bool __result)
  {
    __result = false;
    return false;
  }

  private static bool IsOnboardPrefix(ref bool __result)
  {
    __result = _fakeIsOnboard;
    return false;
  }

  private static bool AddTempPiecePrefix(VehiclePiecesController __instance, ZNetView? __0)
  {
    if (__0 != null)
    {
      AddedTempPieces.Add(__0);
      __instance.m_tempPieces.Add(__0);
    }
    return false;
  }

  private static bool RemoveTempPiecePrefix(VehiclePiecesController __instance, ZNetView? __0)
  {
    if (__0 != null)
    {
      RemovedTempPieces.Add(__0);
      __instance.m_tempPieces.Remove(__0);
    }
    return false;
  }

  private static bool SendDelayedAnchorPrefix()
  {
    _delayedAnchorCalls++;
    return false;
  }

  private static bool SetConfigPanelStatePrefix(bool __0)
  {
    VehicleGui.hasConfigPanelOpened = __0;
    if (!__0) _configPanelCloseCalls++;
    return false;
  }

  private sealed class FakeDoodadController : IDoodadController
  {
    private readonly Component? _controlled;
    public FakeDoodadController(Component? controlled) => _controlled = controlled;
    public void ApplyControlls(Vector3 moveDir, Vector3 lookDir, bool run, bool autoRun, bool block) { }
    public Component? GetControlledComponent() => _controlled;
    public Vector3 GetPosition() => Vector3.zero;
    public bool IsValid() => true;
    public void OnUseStop(Player player) { }
  }

  private (GameObject Root, VehicleManager Manager, VehiclePiecesController Pieces, VehicleMovementController Movement, VehicleOnboardController Onboard) CreateVehicleRig()
  {
    var root = new GameObject("VehicleRoot");
    var manager = root.AddComponent<VehicleManager>();
    var piecesGo = new GameObject($"{PrefabNames.VehiclePiecesContainer}_Rig");
    piecesGo.transform.SetParent(root.transform);
    var pieces = piecesGo.AddComponent<VehiclePiecesController>();
    var movementGo = new GameObject("Movement");
    movementGo.transform.SetParent(root.transform);
    var movement = movementGo.AddComponent<VehicleMovementController>();
    var onboardGo = new GameObject("OnboardCollider");
    onboardGo.transform.SetParent(root.transform);
    var box = onboardGo.AddComponent<BoxCollider>();
    var onboard = onboardGo.AddComponent<VehicleOnboardController>();

    onboard.Manager = manager;
    onboard.PiecesController = pieces;
    onboard.MovementController = movement;
    onboard.OnboardCollider = box;
    pieces.OnboardController = onboard;
    pieces.Manager = manager;
    movement.Manager = manager;

    return (root, manager, pieces, movement, onboard);
  }

  private Player CreatePlayer(string name, ZDOID zdoid, long playerId = 0)
  {
    var go = new GameObject(name);
    var player = go.AddComponent<Player>();
    var nv = go.AddComponent<ZNetView>();
    var rb = go.AddComponent<Rigidbody>();
    go.AddComponent<BoxCollider>();
    CharacterNViewField.SetValue(player, nv);
    CharacterBodyField.SetValue(player, rb);
    CharacterZdoidMap[player] = zdoid;
    if (playerId != 0) PlayersById[playerId] = player;
    return player;
  }

  private Character CreateNpc(string name, ZDOID zdoid)
  {
    var go = new GameObject(name);
    var c = go.AddComponent<Character>();
    var nv = go.AddComponent<ZNetView>();
    var rb = go.AddComponent<Rigidbody>();
    go.AddComponent<BoxCollider>();
    CharacterNViewField.SetValue(c, nv);
    CharacterBodyField.SetValue(c, rb);
    CharacterZdoidMap[c] = zdoid;
    return c;
  }

  [Test]
  public void Lifecycle_AwakeStartReadyAndSharedProperties_WorkAsExpected()
  {
    var (_, manager, pieces, movement, onboard) = CreateVehicleRig();
    var nv = onboard.gameObject.AddComponent<ZNetView>();
    var zdo = new ZDO();
    onboard.m_nview = nv;
    onboard.m_zdo = zdo;
    onboard.VehicleConfigSync = null;
    onboard.LandMovementController = null;

    Assert.That(onboard.m_nview, Is.SameAs(nv));
    Assert.That(onboard.m_zdo, Is.SameAs(zdo));
    Assert.That(onboard.VehicleConfigSync, Is.Null);
    Assert.That(onboard.LandMovementController, Is.Null);
    Assert.That(onboard.IsControllerValid, Is.EqualTo(manager.IsControllerValid));
    Assert.That(onboard.IsInitialized, Is.EqualTo(manager.IsInitialized));
    Assert.That(onboard.IsDestroying, Is.EqualTo(manager.IsDestroying));

    // Awake sets OnboardController, OnboardCollider, and includeLayers
    typeof(VehicleOnboardController).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(onboard, null);
    Assert.That(onboard.OnboardController, Is.SameAs(onboard));
    Assert.That(onboard.OnboardCollider, Is.Not.Null);
    Assert.That(ColliderIncludeLayers[onboard.OnboardCollider], Is.EqualTo(LayerHelpers.OnboardLayers));

    // Start + UpdateReadyForCollisions
    typeof(VehicleOnboardController).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(onboard, null);
    Assert.That(onboard.isReadyForCollisions, Is.True);

    onboard.PiecesController = null;
    onboard.UpdateReadyForCollisions();
    Assert.That(onboard.isReadyForCollisions, Is.False);

    onboard.PiecesController = pieces;
    onboard.UpdateReadyForCollisions();
    Assert.That(onboard.isReadyForCollisions, Is.True);

    // OnBoundsRebuild, UpdateReloadingTime, IsReady
    onboard.OnBoundsRebuild();
    Assert.That(onboard._disableTime, Is.EqualTo(Time.fixedTime + 2f).Within(1e-4f));
    Assert.That(onboard.IsReady(), Is.True);

    onboard.isRebuildingCollisions = true;
    onboard._disableTime = Time.fixedTime + 5f;
    Assert.That(onboard.IsReady(), Is.False);
    Assert.That(onboard.isRebuildingCollisions, Is.True);

    onboard._disableTime = Time.fixedTime - 1f;
    Assert.That(onboard.IsReady(), Is.True);
    Assert.That(onboard.isRebuildingCollisions, Is.False);
    Assert.That(onboard._disableTime, Is.EqualTo(0f));

    onboard.isReadyForCollisions = false;
    Assert.That(onboard.IsReady(), Is.False);
  }

  [Test]
  public void CharacterAndPlayerRegistration_QueriesAndCleanup_WorkCorrectly()
  {
    var (_, _, pieces, _, onboard) = CreateVehicleRig();
    var p1 = CreatePlayer("Viking1", new ZDOID(10, 1), 1001L);
    var p2 = CreatePlayer("Viking2", new ZDOID(10, 2), 1002L);
    var npc = CreateNpc("Boar", new ZDOID(10, 3));

    Assert.That(onboard.HasPlayersOnboard, Is.False);
    onboard.TryAddPlayerIfMissing(p1);
    onboard.AddCharacter(npc);
    Assert.That(onboard.HasPlayersOnboard, Is.True);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(p1), Is.True);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(npc), Is.True);

    // Re-adding with different onboard controller updates controller reference
    var (_, _, _, _, otherOnboard) = CreateVehicleRig();
    otherOnboard.AddCharacter(npc);
    Assert.That(VehicleOnboardController.GetOnboardCharacterData(npc)!.OnboardController, Is.SameAs(otherOnboard));
    onboard.AddCharacter(npc);
    Assert.That(VehicleOnboardController.GetOnboardCharacterData(npc)!.OnboardController, Is.SameAs(onboard));

    // UpdateUnderwaterState
    VehicleOnboardController.UpdateUnderwaterState(p1, true);
    Assert.That(VehicleOnboardController.GetOnboardCharacterData(p1)!.IsUnderwater, Is.True);

    // GetLocalPlayersSafe purges null entries
    onboard.m_localPlayers.Add(null!);
    var safePlayers = onboard.GetLocalPlayersSafe();
    Assert.That(safePlayers, Has.Count.EqualTo(1));
    Assert.That(safePlayers[0], Is.SameAs(p1));

    // GetCharactersOnShip & GetPlayersOnShip + stale entry cleanup
    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(99, 1)] = null!;
    var staleData = new WaterZoneCharacterData(p2, (VehicleOnboardController?)null) { zdoId = new ZDOID(99, 2) };
    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(99, 2)] = staleData;

    var charsOnShip = onboard.GetCharactersOnShip();
    Assert.That(charsOnShip, Has.Count.EqualTo(2));
    Assert.That(VehicleOnboardController.CharacterOnboardDataItems.ContainsKey(new ZDOID(99, 2)), Is.False);

    var noPiecesOnboard = new GameObject("NoPieces").AddComponent<VehicleOnboardController>();
    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(99, 3)] = new WaterZoneCharacterData(p2, noPiecesOnboard) { zdoId = new ZDOID(99, 3) };
    var charsOnShipWithNoPieces = onboard.GetCharactersOnShip();
    Assert.That(charsOnShipWithNoPieces, Has.Count.EqualTo(2));
    Assert.That(VehicleOnboardController.CharacterOnboardDataItems.ContainsKey(new ZDOID(99, 3)), Is.False);

    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(99, 3)] = new WaterZoneCharacterData(p2, noPiecesOnboard) { zdoId = new ZDOID(99, 3) };
    var playersOnShip = onboard.GetPlayersOnShip();
    Assert.That(playersOnShip, Has.Count.EqualTo(1));
    Assert.That(playersOnShip[0], Is.SameAs(p1));
    Assert.That(VehicleOnboardController.CharacterOnboardDataItems.ContainsKey(new ZDOID(99, 3)), Is.False);

    // GetOnboardCharacterData when OnboardController is null removes entry
    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(99, 4)] = new WaterZoneCharacterData(p2, (VehicleOnboardController?)null);
    Assert.That(VehicleOnboardController.GetOnboardCharacterData(new ZDOID(99, 4)), Is.Null);
    Assert.That(VehicleOnboardController.CharacterOnboardDataItems.ContainsKey(new ZDOID(99, 4)), Is.False);
    Assert.That(VehicleOnboardController.GetOnboardCharacterData(new ZDOID(99, 99)), Is.Null);

    // GetCharacterVehicleMovementController: valid, null character, missing controller, missing zdoid
    Assert.That(VehicleOnboardController.GetCharacterVehicleMovementController(new ZDOID(10, 1), out var foundCtrl), Is.True);
    Assert.That(foundCtrl, Is.SameAs(onboard));

    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(99, 5)] = new WaterZoneCharacterData(null!, onboard);
    Assert.That(VehicleOnboardController.GetCharacterVehicleMovementController(new ZDOID(99, 5), out _), Is.False);

    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(99, 6)] = new WaterZoneCharacterData(p2, (VehicleOnboardController?)null);
    Assert.That(VehicleOnboardController.GetCharacterVehicleMovementController(new ZDOID(99, 6), out _), Is.False);
    Assert.That(VehicleOnboardController.GetCharacterVehicleMovementController(new ZDOID(99, 7), out _), Is.False);

    // Recover OnboardController via VehiclePiecesController when data.OnboardController is null
    p2.transform.SetParent(pieces.transform);
    VehicleOnboardController.CharacterOnboardDataItems[new ZDOID(99, 8)] = new WaterZoneCharacterData(p2, (VehicleOnboardController?)null);
    Assert.That(VehicleOnboardController.GetCharacterVehicleMovementController(new ZDOID(99, 8), out var recoveredCtrl), Is.True);
    Assert.That(recoveredCtrl, Is.SameAs(onboard));
    p2.transform.SetParent(null);

    // Controlling player
    onboard.SetControlling(1001L, true);
    Assert.That(onboard.GetControllingPlayer(), Is.SameAs(p1));
    onboard.SetControlling(9999L, false);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(1001L));
    onboard.SetControlling(1001L, false);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(0L));
    onboard.SetControlling(1002L, true);
    onboard.SetControlling(0L, false);
    Assert.That(onboard.playerControllingVehicle, Is.EqualTo(0L));
  }

  [Test]
  public void ValidateCharactersAreOnShip_RemovesDisabledAndOffShipCharacters()
  {
    var (_, _, pieces, _, onboard) = CreateVehicleRig();
    var onShip = CreateNpc("OnShip", new ZDOID(20, 1));
    var offShip = CreateNpc("OffShip", new ZDOID(20, 2));
    var disabled = CreateNpc("Disabled", new ZDOID(20, 3));
    disabled.enabled = false;

    onShip.transform.SetParent(pieces.transform);
    pieces.transform.SetParent(null);
    onboard.AddCharacter(onShip);
    onboard.AddCharacter(offShip);
    onboard.AddCharacter(disabled);

    typeof(VehicleOnboardController)
      .GetMethod("ValidateCharactersAreOnShip", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(onboard, null);

    Assert.That(VehicleOnboardController.IsCharacterOnboard(onShip), Is.True);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(offShip), Is.False);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(disabled), Is.False);
  }

  [Test]
  public void TriggerHandlers_ItemsPlayersAndCharacters_HandleEnterStayAndExit()
  {
    var (_, manager, pieces, movement, onboard) = CreateVehicleRig();
    onboard.isReadyForCollisions = true;

    // 1) Item layer: valid ItemDrop with non-kinematic Rigidbody attaches & detaches
    var itemGo = new GameObject("WoodDrop");
    itemGo.layer = LayerHelpers.ItemLayer;
    var itemNv = itemGo.AddComponent<ZNetView>();
    itemGo.AddComponent<ItemDrop>();
    var itemRb = itemGo.AddComponent<Rigidbody>();
    RbKinematicMap[itemRb] = false;
    var itemCol = itemGo.AddComponent<BoxCollider>();

    onboard.OnTriggerEnter(itemCol);
    Assert.That(AddedTempPieces, Contains.Item(itemNv));

    // Static world component (Pickable) is rejected
    var pickGo = new GameObject("BerryBush");
    pickGo.layer = LayerHelpers.ItemLayer;
    var pickNv = pickGo.AddComponent<ZNetView>();
    pickGo.AddComponent<ItemDrop>();
    pickGo.AddComponent<Pickable>();
    var pickRb = pickGo.AddComponent<Rigidbody>();
    RbKinematicMap[pickRb] = false;
    var pickCol = pickGo.AddComponent<BoxCollider>();

    onboard.HandleItemHitVehicle(pickCol);
    Assert.That(AddedTempPieces, Does.Not.Contain(pickNv));
    onboard.HandleItemHitVehicle(null!);
    onboard.HandleItemLeaveVehicle(null!);

    // Item leave
    onboard.OnTriggerExit(itemCol);
    Assert.That(RemovedTempPieces, Contains.Item(itemNv));

    // 2) Player enter & exit (ensure player layer != ItemLayer)
    var player = CreatePlayer("LocalHero", new ZDOID(30, 1), 3001L);
    player.gameObject.layer = LayerHelpers.ItemLayer == 9 ? 10 : 9;
    LocalPlayerField.SetValue(null, player);
    var playerCol = player.GetComponent<BoxCollider>();
    var camGo = new GameObject("Cam");
    var cam = camGo.AddComponent<GameCamera>();
    cam.m_blockCameraMask = 0x100;
    GameCameraInstanceField.SetValue(null, cam);
    CameraConfig.CameraZoomOverridesEnabled.Value = true;
    CameraConfig.VehicleCameraZoomMaxDistance.Value = 0.5f;
    PhysicsConfig.removeCameraCollisionWithObjectsOnBoat.Value = true;

    // Setup convex hull colliders + land treads for RestoreCollisionDetection
    var hullCol = new GameObject("HullCol").AddComponent<MeshCollider>();
    pieces.m_convexHullAPI = new ConvexHullComponent();
    pieces.m_convexHullAPI.convexHullMeshColliders.Add(hullCol);

    var landCtrl = new GameObject("LandCtrl").AddComponent<VehicleLandMovementController>();
    var leftTread = new GameObject("LeftTread").AddComponent<MovingTreadComponent>();
    leftTread.convexHullComponent = new ConvexHullComponent();
    leftTread.convexHullComponent.convexHullMeshColliders.Add(new GameObject("LeftCol").AddComponent<MeshCollider>());
    leftTread.convexHullComponent.convexHullMeshColliders.Add(null!);
    var rightTread = new GameObject("RightTread").AddComponent<MovingTreadComponent>();
    rightTread.convexHullComponent = new ConvexHullComponent();
    rightTread.convexHullComponent.convexHullMeshColliders.Add(new GameObject("RightCol").AddComponent<MeshCollider>());
    rightTread.convexHullComponent.convexHullMeshColliders.Add(null!);
    landCtrl.treadsLeftMovingComponent = leftTread;
    landCtrl.treadsRightMovingComponent = rightTread;
    movement.LandMovementController = landCtrl;

    // Setup vehicle ZDO + TargetController for logout point and targeting paths
    var moveNv = movement.gameObject.AddComponent<ZNetView>();
    var moveZdo = new ZDO { m_uid = new ZDOID(77, 1) };
    ZNetViewZdoField.SetValue(moveNv, moveZdo);
    movement.m_nview = moveNv;

    onboard.OnTriggerEnter(playerCol);
    Assert.That(onboard.m_localPlayers.Contains(player), Is.True);
    Assert.That(ValheimBaseGameShip.s_currentShips.Contains(movement), Is.True);
    Assert.That((int)cam.m_blockCameraMask, Is.EqualTo(0));
    Assert.That(IgnoreCollisionCalls, Has.Count.GreaterThanOrEqualTo(3));

    // Direct HandleCharacterHitVehicleBounds(exiting: true) while player is in m_localPlayers
    onboard.HandleCharacterHitVehicleBounds(playerCol, true);
    Assert.That(onboard.m_localPlayers.Contains(player), Is.False);
    onboard.OnTriggerEnter(playerCol);
    Assert.That(onboard.m_localPlayers.Contains(player), Is.True);

    // OnTriggerStay while rebuilding
    onboard.isRebuildingCollisions = true;
    onboard.OnTriggerStay(itemCol);
    onboard.OnTriggerStay(playerCol);
    Assert.That(VehicleOnboardController.DelayedExitSubscriptions.ContainsKey(new ZDOID(30, 1)), Is.True);

    // DebounceExitVehicleBounds removes player, clears doodad, closes VehicleGui, restores camera
    VehicleGui.hasConfigPanelOpened = true;
    PlayerDoodadField.SetValue(player, new FakeDoodadController(manager));
    onboard.DebounceExitVehicleBounds();
    Assert.That(onboard.m_localPlayers.Contains(player), Is.False);
    Assert.That(PlayerDoodadField.GetValue(player), Is.Null);
    Assert.That(VehicleGui.hasConfigPanelOpened, Is.False);
    Assert.That(_configPanelCloseCalls, Is.EqualTo(1));
    Assert.That((int)cam.m_blockCameraMask, Is.EqualTo((int)GameCamera_WaterPatches.BlockingWaterMask));
    Assert.That(cam.m_maxDistance, Is.EqualTo(8f));

    // Exit when player is NOT in m_localPlayers and has null controlled component
    PlayerDoodadField.SetValue(player, new FakeDoodadController(null));
    onboard.isRebuildingCollisions = false;
    onboard.OnTriggerExit(playerCol);
    onboard.DebounceExitVehicleBounds();
    Assert.That(PlayerDoodadField.GetValue(player), Is.Null);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(player), Is.False);
  }

  [Test]
  public void CameraBlockingHelpers_VolatileVehicleAndDisableCleanup_WorkCorrectly()
  {
    var (_, _, pieces, _, onboard) = CreateVehicleRig();
    var player = CreatePlayer("Hero", new ZDOID(40, 1));
    LocalPlayerField.SetValue(null, player);
    var cam = new GameObject("Cam").AddComponent<GameCamera>();
    cam.m_blockCameraMask = 0x100;
    GameCameraInstanceField.SetValue(null, cam);
    PhysicsConfig.removeCameraCollisionWithObjectsOnBoat.Value = true;

    _fakeIsOnboard = true;
    VehicleOnboardController.AddOrRemovePlayerBlockingCamera(player);
    Assert.That((int)cam.m_blockCameraMask, Is.EqualTo(0));

    _fakeIsOnboard = false;
    VehicleOnboardController.AddOrRemovePlayerBlockingCamera(player);
    Assert.That((int)cam.m_blockCameraMask, Is.EqualTo((int)GameCamera_WaterPatches.BlockingWaterMask));

    VehicleOnboardController.AddOrRemovePlayerBlockingCameraWhileControlling(player, true);
    Assert.That((int)cam.m_blockCameraMask, Is.EqualTo(0));
    VehicleOnboardController.AddOrRemovePlayerBlockingCameraWhileControlling(player, false);
    Assert.That((int)cam.m_blockCameraMask, Is.EqualTo((int)GameCamera_WaterPatches.BlockingWaterMask));

    // Volatile vehicle kinematic guard & OnVehicleReady
    _fakeIsActivationComplete = false;
    var npc = CreateNpc("Crew", new ZDOID(40, 2));
    var npcRb = npc.GetComponent<Rigidbody>();
    RbKinematicMap[npcRb] = false;
    onboard.AddCharacter(npc);
    onboard.OnEnterVolatileVehicle(npc);
    Assert.That(RbKinematicMap[npcRb], Is.True);

    VehicleOnboardController.OnVehicleReady();
    Assert.That(RbKinematicMap[npcRb], Is.False);
    VehicleOnboardController.RPC_PlayerOnboardSync();

    // OnEnable & OnDisable unparents local players and removes onboard data
    var znet = new GameObject("ZNet").AddComponent<ZNet>();
    ZNetInstanceField.SetValue(null, znet);
    _fakeIsDedicated = true;
    typeof(VehicleOnboardController).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(onboard, null);

    onboard.TryAddPlayerIfMissing(player);
    Assert.That(player.transform.parent, Is.SameAs(pieces.transform));

    typeof(VehicleOnboardController).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(onboard, null);
    Assert.That(player.transform.parent, Is.Null);
    Assert.That(onboard.m_localPlayers, Is.Empty);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(player), Is.False);

    // Also cover client-only StartRemovePlayerCoroutine branch
    _fakeIsDedicated = false;
    _fakeIsServer = false;
    typeof(VehicleOnboardController).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(onboard, null);
    typeof(VehicleOnboardController).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(onboard, null);
  }

  [Test]
  public void RemovePlayersRoutine_UpdatesLocalPlayersAndSendsDelayedAnchorWhenEmpty()
  {
    var (_, _, pieces, _, onboard) = CreateVehicleRig();
    var routine = (IEnumerator<WaitForSeconds?>)typeof(VehicleOnboardController)
      .GetMethod("RemovePlayersRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(onboard, null)!;

    // First MoveNext yields WaitForSeconds(15)
    Assert.That(routine.MoveNext(), Is.True);
    // Second MoveNext runs scan: 0 players -> SendDelayedAnchor called
    Assert.That(routine.MoveNext(), Is.True);
    Assert.That(_delayedAnchorCalls, Is.EqualTo(1));

    // Add an active player child under PiecesController and step again
    var p = CreatePlayer("ActivePassenger", new ZDOID(50, 1));
    p.transform.SetParent(pieces.transform);
    Assert.That(routine.MoveNext(), Is.True); // yields WaitForSeconds(15)
    Assert.That(routine.MoveNext(), Is.True); // scans and finds active player
    Assert.That(onboard.m_localPlayers.Contains(p), Is.True);
    Assert.That(_delayedAnchorCalls, Is.EqualTo(1));
  }
}
