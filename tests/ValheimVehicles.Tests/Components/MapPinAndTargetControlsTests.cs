using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class MapPinAndTargetControlsTests
{
  [TestCase(false, false, false, false, MapPinSyncPrecondition.Wait)]
  [TestCase(true, true, true, false, MapPinSyncPrecondition.Stop)]
  [TestCase(true, true, false, false, MapPinSyncPrecondition.Wait)]
  [TestCase(true, false, false, false, MapPinSyncPrecondition.Wait)]
  [TestCase(true, false, false, true, MapPinSyncPrecondition.Ready)]
  [TestCase(true, true, false, true, MapPinSyncPrecondition.Ready)]
  public void MapPinSyncCore_EvaluateSyncPreconditions_CoversAllStates(
    bool hasZNet, bool isServer, bool isDedicated, bool hasLocalPlayer, MapPinSyncPrecondition expected)
  {
    Assert.That(
      MapPinSyncCore.EvaluateSyncPreconditions(hasZNet, isServer, isDedicated, hasLocalPlayer),
      Is.EqualTo(expected));
  }

  [Test]
  public void MapPinSyncCore_IsWithinVisibleRadius_ChecksXZDistanceAndFlags()
  {
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(true, false, Vector3.zero, new Vector3(999f, 0f, 999f), 10f), Is.True);
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(false, false, Vector3.zero, Vector3.zero, 10f), Is.False);
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(false, true, Vector3.zero, Vector3.zero, -1f), Is.False);

    // Y difference is ignored; XZ distance = 5 <= 5
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(false, true, new Vector3(0f, 100f, 0f), new Vector3(3f, -50f, 4f), 5f), Is.True);
    Assert.That(MapPinSyncCore.IsWithinVisibleRadius(false, true, Vector3.zero, new Vector3(3f, 0f, 4.1f), 5f), Is.False);
  }

  [Test]
  public void MapPinSyncCore_ComputeBedSyncInterval_ClampsToMinimumOneSecond()
  {
    Assert.That(MapPinSyncCore.ComputeBedSyncInterval(0f), Is.EqualTo(1f));
    Assert.That(MapPinSyncCore.ComputeBedSyncInterval(-5f), Is.EqualTo(1f));
    Assert.That(MapPinSyncCore.ComputeBedSyncInterval(7.5f), Is.EqualTo(7.5f));
  }

  [Test]
  public void MapPinSyncCore_ComputeVehicleSyncInterval_ClampsToMinimumOneSecond()
  {
    Assert.That(MapPinSyncCore.ComputeVehicleSyncInterval(0f), Is.EqualTo(1f));
    Assert.That(MapPinSyncCore.ComputeVehicleSyncInterval(-2f), Is.EqualTo(1f));
    Assert.That(MapPinSyncCore.ComputeVehicleSyncInterval(3f), Is.EqualTo(3f));
  }

  [Test]
  public void MapPinSyncCore_IsRailVehiclePrefab_MatchesRailVehiclePrefixOnly()
  {
    Assert.That(MapPinSyncCore.IsRailVehiclePrefab(PrefabNames.RailVehicle), Is.True);
    Assert.That(MapPinSyncCore.IsRailVehiclePrefab(PrefabNames.RailVehicle + "(Clone)"), Is.True);
    Assert.That(MapPinSyncCore.IsRailVehiclePrefab(PrefabNames.WaterVehicleShip), Is.False);
    Assert.That(MapPinSyncCore.IsRailVehiclePrefab(PrefabNames.LandVehicle), Is.False);
    Assert.That(MapPinSyncCore.IsRailVehiclePrefab(string.Empty), Is.False);
    Assert.That(MapPinSyncCore.IsRailVehiclePrefab(null), Is.False);
  }

  [Test]
  public void MapPinSyncCore_ShouldShowVehiclePin_HonorsRailToggleAndVehicleRadius()
  {
    // Rail vehicles follow ShowRailCarsOnMap regardless of VisibleVehicleRadius or ShowAllVehiclesOnMap
    Assert.That(
      MapPinSyncCore.ShouldShowVehiclePin(
        isRailVehicle: true,
        showRailCarsOnMap: true,
        showAllVehicles: false,
        hasLocalPlayer: true,
        playerPosition: Vector3.zero,
        point: new Vector3(5000f, 0f, 5000f),
        visibleRadius: 150f),
      Is.True);

    Assert.That(
      MapPinSyncCore.ShouldShowVehiclePin(
        isRailVehicle: true,
        showRailCarsOnMap: false,
        showAllVehicles: true,
        hasLocalPlayer: true,
        playerPosition: Vector3.zero,
        point: Vector3.zero,
        visibleRadius: 150f),
      Is.False);

    // Non-rail vehicles delegate to IsWithinVisibleRadius and ignore showRailCarsOnMap
    Assert.That(
      MapPinSyncCore.ShouldShowVehiclePin(
        isRailVehicle: false,
        showRailCarsOnMap: false,
        showAllVehicles: false,
        hasLocalPlayer: true,
        playerPosition: Vector3.zero,
        point: new Vector3(10f, 0f, 0f),
        visibleRadius: 150f),
      Is.True);

    Assert.That(
      MapPinSyncCore.ShouldShowVehiclePin(
        isRailVehicle: false,
        showRailCarsOnMap: true,
        showAllVehicles: false,
        hasLocalPlayer: true,
        playerPosition: Vector3.zero,
        point: new Vector3(500f, 0f, 0f),
        visibleRadius: 150f),
      Is.False);
  }

  [Test]
  public void MapPinSyncCore_ShouldUpdateRailPinPositions_RequiresTrackedPinsAndElapsedTimer()
  {
    Assert.That(MapPinSyncCore.ShouldUpdateRailPinPositions(10f, 5f, 0), Is.False);
    Assert.That(MapPinSyncCore.ShouldUpdateRailPinPositions(4.9f, 5f, 1), Is.False);
    Assert.That(MapPinSyncCore.ShouldUpdateRailPinPositions(5f, 5f, 1), Is.True);
    Assert.That(MapPinSyncCore.ShouldUpdateRailPinPositions(5.5f, 5f, 2), Is.True);
  }

  [Test]
  public void MapPinSyncCore_FindRailCar_MatchesByCarIdOrZdoIdFallback()
  {
    Assert.That(RailMapPoseResolver.FindRailCar(null, "car-1", 10L, 20u), Is.Null);

    var sim = new RailNetworkSimulationCore();
    var car = new RailCarState
    {
      CarId = "car-custom",
      Name = "Singing Lox-Pie",
      ZdoUserId = 123L,
      ZdoId = 456u
    };
    sim.RegisterOrUpdateCar(car);

    // Direct match by rawCarId
    Assert.That(RailMapPoseResolver.FindRailCar(sim, "car-custom", 0L, 0u), Is.SameAs(car));

    // Fallback match by ZDOID when client ZDO has empty rawCarId
    Assert.That(RailMapPoseResolver.FindRailCar(sim, string.Empty, 123L, 456u), Is.SameAs(car));

    // Unknown car with zero ZDOID returns null
    Assert.That(RailMapPoseResolver.FindRailCar(sim, "unknown", 0L, 0u), Is.Null);

    // Unknown car with non-matching ZDOID returns null
    Assert.That(RailMapPoseResolver.FindRailCar(sim, "unknown", 999L, 888u), Is.Null);
  }

  [Test]
  public void MapPinSyncCore_ResolveRailVehiclePinPosition_InterpolatesMovingRouteAheadOfStaleZdo()
  {
    var sim = new RailNetworkSimulationCore();
    Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData("st-a", "Alpha", Vector3.zero, 0f), out _), Is.True);
    Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData("st-b", "Beta", new Vector3(100f, 0f, 0f), 0f), out _), Is.True);
    Assert.That(
      sim.Graph.AddOrUpdateLine("line-ab", "st-a", "st-b", new List<Vector3> { new(33f, 0f, 0f), new(66f, 0f, 0f) }, out _, out _),
      Is.True);

    var car = new RailCarState
    {
      CarId = "car-1",
      Name = "Singing Lox-Pie",
      CurrentStationId = "st-a",
      Status = RailCarStatus.Docked,
      ZdoUserId = 42L,
      ZdoId = 7u
    };
    sim.RegisterOrUpdateCar(car);

    var fuel = new RailFuelConfig { RequireFuel = false };
    var t0 = 1_000_000_000L;
    Assert.That(sim.DispatchCarToStation("car-1", "st-b", t0, false, 10f, 2f, in fuel, out _, out var err), Is.True, err);

    var staleZdoPos = Vector3.zero;
    var cache = new Dictionary<string, RailCarMovementDriverCore>(StringComparer.Ordinal);

    // After ExitingDock completes, interpolated pin position smoothly advances along the route even though staleZdoPos stays at (0,0,0)
    var tMoving = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds).Ticks;
    var posAt2s = RailMapPoseResolver.ResolveRailVehiclePinPosition(
      sim, "car-1", 42L, 7u, tMoving + 2L * TimeSpan.TicksPerSecond, staleZdoPos, cache);
    var posAt5s = RailMapPoseResolver.ResolveRailVehiclePinPosition(
      sim, "car-1", 42L, 7u, tMoving + 5L * TimeSpan.TicksPerSecond, staleZdoPos, cache);

    Assert.That(posAt2s.x, Is.GreaterThan(5f));
    Assert.That(posAt5s.x, Is.GreaterThan(posAt2s.x + 20f));
    Assert.That(cache.ContainsKey("car-1"), Is.True);

    // Without evaluator cache also works identically
    var posAt5sUncached = RailMapPoseResolver.ResolveRailVehiclePinPosition(
      sim, "car-1", 42L, 7u, tMoving + 5L * TimeSpan.TicksPerSecond, staleZdoPos, evaluatorCache: null);
    Assert.That(posAt5sUncached.x, Is.EqualTo(posAt5s.x).Within(1e-3f));

    // Unlinked car with no valid station/line falls back to ZDO position
    var unlinkedCar = new RailCarState { CarId = "car-unlinked", Status = RailCarStatus.Docked };
    sim.RegisterOrUpdateCar(unlinkedCar);
    var fallback = new Vector3(12f, 3f, 45f);
    Assert.That(
      RailMapPoseResolver.ResolveRailVehiclePinPosition(sim, "car-unlinked", 0L, 0u, t0, fallback, cache),
      Is.EqualTo(fallback));

    // Null simulation falls back to ZDO position
    Assert.That(
      RailMapPoseResolver.ResolveRailVehiclePinPosition(null, "car-1", 42L, 7u, t0, fallback, cache),
      Is.EqualTo(fallback));

    // TryResolveRailVehiclePose returns live position and rotation for portal exit targeting
    Assert.That(
      RailMapPoseResolver.TryResolveRailVehiclePose(
        sim, "car-1", 42L, 7u, tMoving + 5L * TimeSpan.TicksPerSecond,
        out var livePos, out var liveRot, cache),
      Is.True);
    Assert.That(livePos.x, Is.EqualTo(posAt5s.x).Within(1e-3f));
    Assert.That(float.IsNaN(liveRot.w), Is.False);

    Assert.That(
      RailMapPoseResolver.TryResolveRailVehiclePose(
        null, "car-1", 42L, 7u, t0, out var missingPos, out var missingRot),
      Is.False);
    Assert.That(missingPos, Is.EqualTo(Vector3.zero));
    Assert.That(missingRot, Is.EqualTo(Quaternion.identity));
  }

  [TestCase(CannonDirectionGroup.Forward, "Fwd")]
  [TestCase(CannonDirectionGroup.Right, "Right")]
  [TestCase(CannonDirectionGroup.Left, "Left")]
  [TestCase(CannonDirectionGroup.Back, "Back")]
  public void TargetControlsFormatting_ResolveCannonGroupLabel_MapsAllGroups(CannonDirectionGroup group, string expected)
  {
    Assert.That(
      TargetControlsFormatting.ResolveCannonGroupLabel(group, "Fwd", "Right", "Left", "Back"),
      Is.EqualTo(expected));
  }

  [Test]
  public void TargetControlsFormatting_ResolveCannonGroupLabel_InvalidGroup_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      TargetControlsFormatting.ResolveCannonGroupLabel((CannonDirectionGroup)99, "Fwd", "Right", "Left", "Back"));
  }

  [Test]
  public void TargetControlsFormatting_FormatAndShouldUpdate_PreventsDuplicateRedraw()
  {
    var formatted = TargetControlsFormatting.FormatCannonGroupHoverText("Forward", 4);
    Assert.That(formatted, Is.EqualTo("Forward (4)"));

    Assert.That(TargetControlsFormatting.ShouldUpdateHoverText(null, formatted), Is.True);
    Assert.That(TargetControlsFormatting.ShouldUpdateHoverText("Forward (3)", formatted), Is.True);
    Assert.That(TargetControlsFormatting.ShouldUpdateHoverText("Forward (4)", formatted), Is.False);
  }
}
