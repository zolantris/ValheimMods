using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DynamicLocations.Structs;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.ModSupport;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.ModSupport;

[TestFixture]
[NonParallelizable]
public class DynamicLocationsLoginIntegrationTests
{
  private UnityTestHarness? _unity;
  private string? _tempConfigPath;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (PhysicsConfig.removeCameraCollisionWithObjectsOnBoat == null ||
        CameraConfig.CameraZoomOverridesEnabled == null)
    {
      _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_dynloc_login_{Guid.NewGuid():N}.cfg");
      var configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
      if (PhysicsConfig.removeCameraCollisionWithObjectsOnBoat == null)
      {
        PhysicsConfig.removeCameraCollisionWithObjectsOnBoat =
          configFile.Bind("TestPhysics", "RemoveCameraCollision", false);
      }
      if (CameraConfig.CameraZoomOverridesEnabled == null)
      {
        CameraConfig.CameraZoomOverridesEnabled =
          configFile.Bind("TestCamera", "CameraZoomOverridesEnabled", false);
      }
    }
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      File.Delete(_tempConfigPath);
    }
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    ValheimBaseGameShip.s_currentShips.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    ValheimBaseGameShip.s_currentShips.Clear();
    _unity?.Dispose();
  }

  private static ZDO CreateZdo(long userId, uint id, int prefabHash = 0)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(userId, id);
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(zdo, prefabHash);
    return zdo;
  }

  private Player CreateTestPlayer(ZDOID zdoid)
  {
    var playerGo = new GameObject("TestPlayer");
    // Keep inactive so Transform.SetParent does not invoke Valheim's native Player.Awake() on an uninitialized stub.
    playerGo.SetActive(false);
    var zdo = CreateZdo(zdoid.UserID, zdoid.ID);

    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity!.Registry.RegisterComponent(playerGo, nview);
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(nview, zdo);

    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(playerGo, player);
    typeof(Character).GetField("m_nview", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(player, nview);
    typeof(Player).GetField("m_teleporting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(player, false);

    return player;
  }

  [Test]
  public void OnLoginMatchZdoPrefab_MatchesAllSupportedVehiclePrefabsAndRejectsNullOrOther()
  {
    var config = new IntegrationConfig("vv.test", "ValheimVehicles", "1.0.0", PrefabNames.WaterVehicleShip);
    var integration = new DynamicLocationsLoginIntegration(config);

    Assert.Multiple(() =>
    {
      Assert.That(integration.OnLoginMatchZdoPrefab(null!), Is.False);
      Assert.That(integration.OnLoginMatchZdoPrefab(CreateZdo(1L, 1u, 0)), Is.False);
      Assert.That(integration.OnLoginMatchZdoPrefab(CreateZdo(1L, 2u, IntegrationConfig.ComputePrefabHash(PrefabNames.WaterVehicleShip))), Is.True);
      Assert.That(integration.OnLoginMatchZdoPrefab(CreateZdo(1L, 3u, IntegrationConfig.ComputePrefabHash(PrefabNames.LandVehicle))), Is.True);
      Assert.That(integration.OnLoginMatchZdoPrefab(CreateZdo(1L, 4u, IntegrationConfig.ComputePrefabHash(PrefabNames.RailVehicle))), Is.True);
      Assert.That(integration.OnLoginMatchZdoPrefab(CreateZdo(1L, 5u, IntegrationConfig.ComputePrefabHash(PrefabNames.AirVehicle))), Is.True);
      Assert.That(integration.OnLoginMatchZdoPrefab(CreateZdo(1L, 6u, IntegrationConfig.ComputePrefabHash("wood_floor"))), Is.False);
    });
  }

  [Test]
  public void ApplyOnboardStateAndCamera_GuardsNullArguments()
  {
    var player = CreateTestPlayer(new ZDOID(10L, 1u));
    var onboardGo = new GameObject("OnboardHost");
    var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity!.Registry.RegisterComponent(onboardGo, onboard);

    Assert.DoesNotThrow(() => DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(null, player));
    Assert.DoesNotThrow(() => DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(onboard, null));
    Assert.DoesNotThrow(() => DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(null, null));
    Assert.That(VehicleOnboardController.CharacterOnboardDataItems, Is.Empty);
    Assert.That(ValheimBaseGameShip.s_currentShips, Is.Empty);
  }

  [Test]
  public void ApplyOnboardStateAndCamera_RegistersPlayerOnboardShipAndTargetController()
  {
    var playerId = new ZDOID(42L, 7u);
    var player = CreateTestPlayer(playerId);
    player.gameObject.AddComponent<DefenseAreaTrigger>();

    var vehicleGo = new GameObject("VehicleRoot");
    var piecesGo = new GameObject("PiecesRoot");
    piecesGo.transform.SetParent(vehicleGo.transform, false);

    var movement = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _unity!.Registry.RegisterComponent(vehicleGo, movement);

    var targetController = piecesGo.AddComponent<TargetController>();

    var piecesController = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, piecesController);
    piecesController.m_tempPieces = new List<ZNetView>();

    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(vehicleGo, manager);
    manager.MovementController = movement;
    manager.PiecesController = piecesController;

    var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(vehicleGo, onboard);
    onboard.Manager = manager;
    onboard.MovementController = movement;
    onboard.PiecesController = piecesController;
    onboard.m_localPlayers = new HashSet<Player>();

    var prevCannonService = global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(global::Cannons.Services.CannonVehicleService.Instance);
    try
    {
      DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(onboard, player);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(prevCannonService);
    }

    Assert.Multiple(() =>
    {
      Assert.That(onboard.m_localPlayers, Contains.Item(player));
      Assert.That(player.transform.parent, Is.SameAs(piecesGo.transform));
      Assert.That(VehicleOnboardController.CharacterOnboardDataItems.ContainsKey(playerId), Is.True);
      Assert.That(ValheimBaseGameShip.s_currentShips, Contains.Item(movement));
      Assert.That(targetController.defendPlayers, Contains.Item(player.transform));
    });
  }

  [Test]
  public void ApplyOnboardStateAndCamera_HandlesNullMovementAndPiecesControllersGracefully()
  {
    var playerId = new ZDOID(43L, 8u);
    var player = CreateTestPlayer(playerId);

    var vehicleGo = new GameObject("MinimalVehicle");
    var manager = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    _unity!.Registry.RegisterComponent(vehicleGo, manager);
    manager.MovementController = null;
    manager.PiecesController = null;

    var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(vehicleGo, onboard);
    onboard.Manager = manager;
    onboard.MovementController = null;
    onboard.PiecesController = null;
    onboard.m_localPlayers = new HashSet<Player>();

    var prevCannonService = global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(global::Cannons.Services.CannonVehicleService.Instance);
    try
    {
      DynamicLocationsLoginIntegration.ApplyOnboardStateAndCamera(onboard, player);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(prevCannonService);
    }

    Assert.Multiple(() =>
    {
      Assert.That(VehicleOnboardController.CharacterOnboardDataItems.ContainsKey(playerId), Is.True);
      Assert.That(ValheimBaseGameShip.s_currentShips, Is.Empty);
    });
  }
}
