using System;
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
using ValheimVehicles.ModSupport;
using ValheimVehicles.Patches;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class LoginCameraOverridesTests
{
  private UnityTestHarness _unity = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private ConfigEntry<bool>? _prevRemoveCameraCollision;
  private ConfigEntry<bool>? _prevCameraZoomEnabled;
  private ConfigEntry<float>? _prevCameraZoomMaxDistance;
  private ConfigEntry<bool>? _prevCameraOcclusionEnabled;
  private Player? _prevLocalPlayer;
  private GameCamera? _prevGameCamera;
  private float _prevOriginalMaxDistance;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_cam_tests_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false);

    _prevRemoveCameraCollision = PhysicsConfig.removeCameraCollisionWithObjectsOnBoat;
    _prevCameraZoomEnabled = CameraConfig.CameraZoomOverridesEnabled;
    _prevCameraZoomMaxDistance = CameraConfig.VehicleCameraZoomMaxDistance;
    _prevCameraOcclusionEnabled = CameraConfig.CameraOcclusionEnabled;
    _prevLocalPlayer = Player.m_localPlayer;
    _prevGameCamera = GetCameraInstance();
    _prevOriginalMaxDistance = GameCamera_CullingPatches.originalMaxDistance;

    PhysicsConfig.removeCameraCollisionWithObjectsOnBoat = _configFile.Bind(
      "Physics", "removeCameraCollisionWithObjectsOnBoat", true);
    CameraConfig.CameraZoomOverridesEnabled = _configFile.Bind(
      "Camera", "CameraZoomOverridesEnabled", true);
    CameraConfig.VehicleCameraZoomMaxDistance = _configFile.Bind(
      "Camera", "VehicleCameraZoomMaxDistance", 0.5f);
    CameraConfig.CameraOcclusionEnabled = _configFile.Bind(
      "Camera", "CameraOcclusionEnabled", false);

    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    ValheimBaseGameShip.s_currentShips.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    ValheimBaseGameShip.s_currentShips.Clear();

    Player.m_localPlayer = _prevLocalPlayer;
    SetCameraInstance(_prevGameCamera);
    GameCamera_CullingPatches.originalMaxDistance = _prevOriginalMaxDistance;

    PhysicsConfig.removeCameraCollisionWithObjectsOnBoat = _prevRemoveCameraCollision!;
    CameraConfig.CameraZoomOverridesEnabled = _prevCameraZoomEnabled!;
    CameraConfig.VehicleCameraZoomMaxDistance = _prevCameraZoomMaxDistance!;
    CameraConfig.CameraOcclusionEnabled = _prevCameraOcclusionEnabled!;

    _unity.Dispose();

    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* ignore cleanup failure */ }
    }
  }

  private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static GameCamera? GetCameraInstance() =>
    typeof(GameCamera).GetField("m_instance", AnyMember)!.GetValue(null) as GameCamera;

  private static void SetCameraInstance(GameCamera? cam) =>
    typeof(GameCamera).GetField("m_instance", AnyMember)!.SetValue(null, cam);

  private static Vector3 GetCamVec(GameCamera cam, string name) =>
    (Vector3)typeof(GameCamera).GetField(name, AnyMember)!.GetValue(cam)!;

  private static void SetCamVec(GameCamera cam, string name, Vector3 v) =>
    typeof(GameCamera).GetField(name, AnyMember)!.SetValue(cam, v);

  private static Player CreateTestPlayer(GameObject go)
  {
    go.SetActive(false);
    var player = go.AddComponent<Player>();
    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(42L, 7u);
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(nview, zdo);
    typeof(Character).GetField("m_nview", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(player, nview);
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nview);
    typeof(Character).GetField("m_currentVel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(player, Vector3.zero);
    return player;
  }

  private static GameCamera CreateTestGameCamera(GameObject go, int blockMask = 123, float maxDistance = 6f)
  {
    go.SetActive(false);
    var cam = go.AddComponent<GameCamera>();
    cam.m_blockCameraMask = blockMask;
    cam.m_maxDistance = maxDistance;
    cam.m_smoothness = 0.2f;
    SetCameraInstance(cam);
    return cam;
  }

  private static VehiclePiecesController CreateUninitializedPiecesController(GameObject go)
  {
    var pieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    pieces.m_pieces = new System.Collections.Generic.List<ZNetView>();
    pieces.m_tempPieces = new System.Collections.Generic.List<ZNetView>();
    UnityTestHarness.Current!.Registry.RegisterComponent(go, pieces);
    return pieces;
  }

  private static VehicleMovementController CreateUninitializedMovementController(GameObject go)
  {
    var movement = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, movement);
    return movement;
  }

  private static float ExpectedZoomDistance(float zoomValue)
  {
    return Mathf.Lerp(
      CameraConfig.cameraZoomMultiplier,
      Mathf.Pow(CameraConfig.cameraZoomMultiplier, 2),
      zoomValue);
  }

  [Test]
  public void ApplyOnboardStateAndCamera_GuardsNullInputs()
  {
    var playerGo = new GameObject("Player_NullGuard");
    var player = CreateTestPlayer(playerGo);
    var vehicleGo = new GameObject("ValheimVehicles_Ship");
    var onboard = vehicleGo.AddComponent<VehicleOnboardController>();

    Assert.DoesNotThrow(() => DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(null, player));
    Assert.DoesNotThrow(() => DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(onboard, null));
    Assert.DoesNotThrow(() => DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(null, null));
  }

  [Test]
  public void ApplyOnboardStateAndCamera_AppliesCameraOverridesParentsAndTracksShip()
  {
    var vehicleGo = new GameObject("ValheimVehicles_Ship");
    var piecesGo = new GameObject("ValheimVehicles_PiecesContainer");
    piecesGo.transform.SetParent(vehicleGo.transform, worldPositionStays: false);

    var onboard = vehicleGo.AddComponent<VehicleOnboardController>();
    var pieces = CreateUninitializedPiecesController(piecesGo);
    var movement = CreateUninitializedMovementController(vehicleGo);
    onboard.PiecesController = pieces;
    onboard.MovementController = movement;

    var playerGo = new GameObject("Player_Login");
    var player = CreateTestPlayer(playerGo);
    Player.m_localPlayer = player;

    var camGo = new GameObject("GameCamera");
    var cam = CreateTestGameCamera(camGo, blockMask: 0b10101, maxDistance: 6f);

    DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(onboard, player);

    Assert.That(cam.m_blockCameraMask.value, Is.EqualTo(0));
    Assert.That(cam.m_maxDistance, Is.EqualTo(ExpectedZoomDistance(0.5f)).Within(0.001f));
    Assert.That(player.transform.parent == piecesGo.transform, Is.True);
    Assert.That(onboard.m_localPlayers, Does.Contain(player));
    Assert.That(VehicleOnboardController.GetOnboardCharacterData(player), Is.Not.Null);
    Assert.That(ValheimBaseGameShip.s_currentShips, Does.Contain(movement));
  }

  [Test]
  public void ReapplyOnboardCameraOverrides_GuardsMissingOrNonOnboardPlayer()
  {
    var camGo = new GameObject("GameCamera");
    var cam = CreateTestGameCamera(camGo, blockMask: 99, maxDistance: 6f);

    // No local player
    Player.m_localPlayer = null;
    GameCamera_CullingPatches.ReapplyOnboardCameraOverrides();
    Assert.That(cam.m_blockCameraMask.value, Is.EqualTo(99));
    Assert.That(cam.m_maxDistance, Is.EqualTo(6f));

    // Local player exists, not onboard
    var playerGo = new GameObject("Player_Shore");
    var player = CreateTestPlayer(playerGo);
    Player.m_localPlayer = player;
    GameCamera_CullingPatches.ReapplyOnboardCameraOverrides();
    Assert.That(cam.m_blockCameraMask.value, Is.EqualTo(99));
    Assert.That(cam.m_maxDistance, Is.EqualTo(6f));
  }

  [Test]
  public void InjectOcclusionComponent_SavesOriginalDistanceAndReappliesOnboardCameraOverrides()
  {
    var vehicleGo = new GameObject("ValheimVehicles_Ship");
    var piecesGo = new GameObject("ValheimVehicles_PiecesContainer");
    piecesGo.transform.SetParent(vehicleGo.transform, worldPositionStays: false);

    var onboard = vehicleGo.AddComponent<VehicleOnboardController>();
    onboard.PiecesController = CreateUninitializedPiecesController(piecesGo);

    var playerGo = new GameObject("Player_OnboardBeforeCameraAwake");
    var player = CreateTestPlayer(playerGo);
    Player.m_localPlayer = player;
    onboard.AddCharacter(player);

    var camGo = new GameObject("GameCamera");
    var cam = CreateTestGameCamera(camGo, blockMask: 0b1111, maxDistance: 8f);

    GameCamera_CullingPatches.InjectOcclusionComponent(cam);

    Assert.That(GameCamera_CullingPatches.originalMaxDistance, Is.EqualTo(8f));
    Assert.That(cam.m_blockCameraMask.value, Is.EqualTo(0));
    Assert.That(cam.m_maxDistance, Is.EqualTo(ExpectedZoomDistance(0.5f)).Within(0.001f));
  }

  [Test]
  public void UpdateBaseOffset_HighSpeedFollow_GuardsNullsAndTracksFastPlayer()
  {
    Assert.DoesNotThrow(() => GameCamera_CullingPatches.UpdateBaseOffset_HighSpeedFollow(null!, null!, 0.016f));

    var camGo = new GameObject("GameCamera");
    var cam = CreateTestGameCamera(camGo);
    SetCamVec(cam, "m_playerPos", Vector3.zero);
    SetCamVec(cam, "m_playerVel", Vector3.zero);

    var playerGo = new GameObject("Player_Fast");
    var player = CreateTestPlayer(playerGo);
    player.transform.position = new Vector3(120f, 0f, 0f);
    typeof(Character).GetField("m_currentVel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(player, new Vector3(60f, 0f, 0f));

    var harmony = new Harmony("com.valheimvehicles.tests.charactervelocity");
    harmony.Patch(
      AccessTools.Method(typeof(Character), "GetVelocity"),
      prefix: new HarmonyMethod(typeof(LoginCameraOverridesTests), nameof(GetVelocitySpyPrefix)));
    try
    {
      GameCamera_CullingPatches.FollowSpeedCore.Reset();
      GameCamera_CullingPatches.UpdateBaseOffset_CapturePreState(null!);
      GameCamera_CullingPatches.UpdateBaseOffset_CapturePreState(cam);
      GameCamera_CullingPatches.UpdateBaseOffset_HighSpeedFollow(cam, player, 1f / 60f);

      Assert.That(GetCamVec(cam, "m_playerPos"), Is.EqualTo(new Vector3(120f, 0f, 0f)));
      Assert.That(GetCamVec(cam, "m_playerVel").x, Is.GreaterThan(0f));
    }
    finally
    {
      harmony.UnpatchAll("com.valheimvehicles.tests.charactervelocity");
    }
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(40f)]
  public void UpdateBaseOffset_OnboardRailVehicle_TracksDirectlyWithoutDoubleSmoothDampJitter(float speed)
  {
    var vehicleGo = new GameObject("ValheimVehicles_RailVehicle");
    var piecesGo = new GameObject("ValheimVehicles_PiecesContainer");
    piecesGo.transform.SetParent(vehicleGo.transform, worldPositionStays: false);

    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(vehicleGo, manager);
    typeof(VehicleManager).GetField("m_isRailVehicle", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(manager, true);

    var onboard = vehicleGo.AddComponent<VehicleOnboardController>();
    onboard.Manager = manager;
    onboard.PiecesController = CreateUninitializedPiecesController(piecesGo);

    var playerGo = new GameObject("Player_RailRider");
    var player = CreateTestPlayer(playerGo);
    Player.m_localPlayer = player;
    onboard.AddCharacter(player);

    var camGo = new GameObject("GameCamera_Rail");
    var cam = CreateTestGameCamera(camGo);
    typeof(GameCamera).GetField("m_smoothness", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(cam, 0.2f);
    SetCamVec(cam, "m_playerPos", Vector3.zero);
    SetCamVec(cam, "m_playerVel", Vector3.zero);

    var harmony = new Harmony("com.valheimvehicles.tests.railcamera");
    harmony.Patch(
      AccessTools.Method(typeof(Character), "GetVelocity"),
      prefix: new HarmonyMethod(typeof(LoginCameraOverridesTests), nameof(GetVelocitySpyPrefix)));
    try
    {
      GameCamera_CullingPatches.FollowSpeedCore.Reset();
      const float dt = 1f / 60f;
      Assert.That(GameCamera_CullingPatches.IsPlayerOnboardRailVehicle(player), Is.True);
      Assert.That(GameCamera_CullingPatches.IsPlayerOnboardKinematicVehicle(player), Is.True);

      for (var frame = 1; frame <= 30; frame++)
      {
        var targetPos = new Vector3(speed * frame * dt, 0f, 0f);
        player.transform.position = targetPos;

        // Prefix captures pre-vanilla state, vanilla runs SmoothDamp, Postfix resolves clean pose without double-damping.
        GameCamera_CullingPatches.UpdateBaseOffset_CapturePreState(cam);
        var vanillaPos = GetCamVec(cam, "m_playerPos");
        var vanillaVel = GetCamVec(cam, "m_playerVel");
        vanillaPos = Vector3.SmoothDamp(vanillaPos, targetPos, ref vanillaVel, 0.2f, Mathf.Infinity, dt);
        SetCamVec(cam, "m_playerPos", vanillaPos);
        SetCamVec(cam, "m_playerVel", vanillaVel);

        GameCamera_CullingPatches.UpdateBaseOffset_HighSpeedFollow(cam, player, dt);

        Assert.That(Vector3.Distance(GetCamVec(cam, "m_playerPos"), targetPos), Is.LessThan(0.0001f),
          $"Expected direct rail camera follow with zero lag/jitter at speed={speed} frame={frame}");
      }

      // Non-rail vehicle whose sync Rigidbody is kinematic (non-owner Water/Land passenger) also enables direct follow.
      typeof(VehicleManager).GetField("m_isRailVehicle", BindingFlags.Instance | BindingFlags.NonPublic)!
        .SetValue(manager, false);
      Assert.That(GameCamera_CullingPatches.IsPlayerOnboardKinematicVehicle(player), Is.False);
      var syncBody = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
      var physics = new global::ValheimVehicles.Tests.RailSystem.RigidbodyHarnessModule();
      _unity.UseModule(physics);
      _unity.Registry.RegisterComponent(vehicleGo, syncBody);
      syncBody.isKinematic = true;
      onboard.PiecesController!.m_syncRigidbody = syncBody;
      Assert.That(GameCamera_CullingPatches.IsPlayerOnboardKinematicVehicle(player), Is.True);
      syncBody.isKinematic = false;
      Assert.That(GameCamera_CullingPatches.IsPlayerOnboardKinematicVehicle(player), Is.False);
    }
    finally
    {
      harmony.UnpatchAll("com.valheimvehicles.tests.railcamera");
    }
  }

  private static bool GetVelocitySpyPrefix(Character __instance, ref Vector3 __result)
  {
    __result = (Vector3)typeof(Character).GetField(
      "m_currentVel",
      BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .GetValue(__instance)!;
    return false;
  }
}
