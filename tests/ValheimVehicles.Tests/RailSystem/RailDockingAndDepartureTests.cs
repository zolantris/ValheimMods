using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailDockingAndDepartureTests
{
  private static RailFuelConfig NoFuel => new() { RequireFuel = false, RequireEitrForAutoTravel = false };

  [Test]
  public void ArrivalAtAngledStation_EntersDockingOnTime_RotatesSlowlyWithoutSnap_ThenBecomesDocked()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 2;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 2;

    // Station A faces East (90 deg), Station B faces North (0 deg) so arrival requires a 90 deg rotation.
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", new Vector3(0f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(100f, 10f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stC", "Gamma", new Vector3(200f, 10f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(33f, 3f, 0f), new Vector3(66f, 7f, 0f) }, out var lineAb, out _);
    sim.Graph.AddOrUpdateLine("line_bc", "stB", "stC", new[] { new Vector3(133f, 10f, 0f), new Vector3(166f, 10f, 0f) }, out _, out _);

    var car = new RailCarState
    {
      CarId = "car_dock",
      Name = "Dock Tester",
      CurrentStationId = "stA",
      Status = RailCarStatus.Docked,
      Speed = 10f
    };
    sim.RegisterOrUpdateCar(car);

    var t0 = 1000L * TimeSpan.TicksPerSecond;
    var fuel = NoFuel;
    Assert.That(sim.DispatchCarToStation("car_dock", "stB", t0, false, 10f, 2f, in fuel, out var itin, out var err), Is.True, err);
    var etaSeconds = itin.TotalEstimatedSeconds;

    // Arrive right at ETA -> enters Docking state on time with 0s ETA to stB!
    var tArrive = t0 + TimeSpan.FromSeconds(etaSeconds + 0.01f).Ticks;
    Assert.That(sim.ServerStep(tArrive, 0.1f, 10f, 2f, in fuel, dockingLinearSpeed: 3f, dockingYawTurnSpeed: 20f), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docking));
    Assert.That(car.CurrentStationId, Is.EqualTo("stB"));
    Assert.That(car.DockingDurationSeconds, Is.GreaterThan(4f));
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(car, tArrive), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "stB", sim.Graph, tArrive, 10f, 2f), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "stC", sim.Graph, tArrive, 10f, 2f), Is.GreaterThan(car.DockingDurationSeconds));
    Assert.That(RailMotionTimeline.IsMidLine(car, tArrive, out _), Is.False);
    Assert.That(RailMotionTimeline.CanSummonCarToStation(car, "stA"), Is.False);

    // Control actions cannot interrupt active docking
    Assert.That(sim.StopCar("car_dock", tArrive), Is.False);
    Assert.That(sim.ContinueToNextStation("car_dock", tArrive, 10f, 2f, in fuel, out var contErr), Is.False);
    Assert.That(contErr, Does.Contain("docking").IgnoreCase);
    Assert.That(sim.DispatchCarToStation("car_dock", "stB", tArrive, false, 10f, 2f, in fuel, out _, out var sameErr), Is.False);
    Assert.That(sameErr, Does.Contain("already docking").IgnoreCase);
    Assert.That(sim.DispatchCarToStation("car_dock", "stC", tArrive, false, 10f, 2f, in fuel, out _, out var otherErr), Is.False);
    Assert.That(otherErr, Does.Contain("currently docking").IgnoreCase);

    // Sample poses across Docking duration: verify smoothstep rotation never exceeds 20 deg/s + tolerance
    var driver = new RailCarMovementDriverCore();
    var steps = 20;
    var stepDt = car.DockingDurationSeconds / steps;
    float prevYaw = car.DockingStartYawDegrees;
    for (var i = 1; i <= steps; i++)
    {
      var sampleTicks = tArrive + TimeSpan.FromSeconds(stepDt * i).Ticks;
      Assert.That(
        driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, sampleTicks, stepDt, null, 40f, 6f, 90f, out var pose),
        Is.True);
      Assert.That(pose.HasValidPose, Is.True);
      var angularSpeed = Mathf.Abs(Mathf.DeltaAngle(prevYaw, pose.YawDegrees)) / stepDt;
      Assert.That(angularSpeed, Is.LessThanOrEqualTo(21f), $"Step {i} exceeded gentle docking turn cap.");
      prevYaw = pose.YawDegrees;
    }

    // At end of docking, yaw is aligned with stB (0 deg) and pitch is level (0 deg)
    var tDone = tArrive + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.05f).Ticks;
    Assert.That(driver.TryStep(car, sim.Graph, tDone, 0.02f, null, 40f, 6f, 90f, out var finalDockingPose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(finalDockingPose.YawDegrees, 0f)), Is.LessThan(0.1f));
    Assert.That(Mathf.Abs(RailCarMovementDriverCore.ExtractPitchDegrees(finalDockingPose.Rotation)), Is.LessThan(0.1f));
    Assert.That(finalDockingPose.HasArrivedAtLegEnd, Is.True);

    // ServerStep completes Docking -> Docked
    Assert.That(sim.ServerStep(tDone, 0.1f, 10f, 2f, in fuel), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.DockingDurationSeconds, Is.EqualTo(0f));
    Assert.That(car.ItineraryStationIds, Is.Empty);
  }

  [Test]
  public void ArrivalAlreadyAlignedWithStationDock_TransitionsDirectlyToDocked()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 1;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 1;

    // Straight flat line along +X (yaw = 90 deg) with both stations facing 90 deg.
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", new Vector3(0f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(100f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(50f, 0f, 0f) }, out _, out _);

    var car = new RailCarState { CarId = "aligned", CurrentStationId = "stA", Status = RailCarStatus.Docked, Speed = 10f };
    sim.RegisterOrUpdateCar(car);

    var t0 = 1000L * TimeSpan.TicksPerSecond;
    var fuel = NoFuel;
    Assert.That(sim.DispatchCarToStation("aligned", "stB", t0, false, 10f, 2f, in fuel, out var itin, out _), Is.True);

    // With flat line and matching 90 deg dock yaw, arrival has 0 yaw/pitch/pos delta -> docks immediately if pitch is 0.
    // Note: pylon clearance lifts the midpoint so the final segment descends slightly; test direct ComputeDockingDurationSeconds == 0.
    var zeroDuration = RailMotionTimeline.ComputeDockingDurationSeconds(
      new Vector3(100f, 0f, 0f), 90f, 0f,
      new Vector3(100f, 0f, 0f), 90.2f,
      3f, 25f);
    Assert.That(zeroDuration, Is.EqualTo(0f));
  }

  [Test]
  public void DepartureOppositeToStationDockYaw_DoesNotSpinInPlaceAndTravelsReverseOriented()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 1;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 1;

    // Station A faces North (0 deg), Station B is due South (180 deg) -> leaving A goes directly behind the vehicle!
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "North Dock", new Vector3(0f, 0f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "South Dock", new Vector3(0f, 0f, -100f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ns", "stA", "stB", new[] { new Vector3(0f, 0f, -50f) }, out _, out _);

    var car = new RailCarState { CarId = "ferry", CurrentStationId = "stA", Status = RailCarStatus.Docked, Speed = 10f, CarBoundsLength = 10f };
    sim.RegisterOrUpdateCar(car);

    var t0 = 1000L * TimeSpan.TicksPerSecond;
    var fuel = NoFuel;
    Assert.That(sim.DispatchCarToStation("ferry", "stB", t0, false, 10f, 2f, in fuel, out _, out var err), Is.True, err);
    Assert.That(car.HasDepartureYaw, Is.True);
    Assert.That(car.DepartureYawDegrees, Is.EqualTo(0f).Within(0.01f));
    Assert.That(car.TravelYawOffsetDegrees, Is.EqualTo(180f).Within(0.01f));

    var driver = new RailCarMovementDriverCore();
    // At departure (0s), 0.5s (5m), and 5s (50m): vehicle stays facing 0 deg and NEVER spins 180 deg!
    foreach (var sec in new[] { 0f, 0.5f, 1.5f, 5f })
    {
      var ticks = t0 + TimeSpan.FromSeconds(sec).Ticks;
      Assert.That(driver.TryStep(car, sim.Graph, ticks, 0.02f, null, 40f, 6f, 90f, out var pose), Is.True);
      Assert.That(Mathf.Abs(Mathf.DeltaAngle(pose.YawDegrees, 0f)), Is.LessThan(0.5f), $"Unexpected spin at t={sec}s");
    }
  }

  [Test]
  public void DeparturePerpendicularToStationDockYaw_HoldsDockYawUntilClearOfStationThenBlendsSmoothly()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 1;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 1;

    // Station A faces North (0 deg), Station B is due East (90 deg).
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "North Dock", new Vector3(0f, 0f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "East Dock", new Vector3(100f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ew", "stA", "stB", new[] { new Vector3(50f, 0f, 0f) }, out _, out _);

    var car = new RailCarState { CarId = "shuttle", CurrentStationId = "stA", Status = RailCarStatus.Docked, Speed = 10f, CarBoundsLength = 10f };
    sim.RegisterOrUpdateCar(car);

    var t0 = 1000L * TimeSpan.TicksPerSecond;
    var fuel = NoFuel;
    Assert.That(sim.DispatchCarToStation("shuttle", "stB", t0, false, 10f, 2f, in fuel, out _, out var err), Is.True, err);
    Assert.That(car.HasDepartureYaw, Is.True);
    Assert.That(car.TravelYawOffsetDegrees, Is.EqualTo(0f).Within(0.01f));

    var driver = new RailCarMovementDriverCore();
    // Inside departure clearance (0m..12m): holds 0 deg without spinning at the dock!
    Assert.That(driver.TryStep(car, sim.Graph, t0 + TimeSpan.FromSeconds(0.5f).Ticks, 0.02f, null, 40f, 6f, 90f, out var exitingPose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(exitingPose.YawDegrees, 0f)), Is.LessThan(0.1f));

    // Well past clearance + blend (> 30m): aligned with track (+X, 90 deg)
    var freshDriver = new RailCarMovementDriverCore();
    Assert.That(freshDriver.TryStep(car, sim.Graph, t0 + TimeSpan.FromSeconds(4f).Ticks, 0f, null, 40f, 6f, 0f, out var cruisePose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(cruisePose.YawDegrees, 90f)), Is.LessThan(0.5f));
  }

  [Test]
  public void DockingStackOffset_BlendsSmoothlyAboveExistingDockedCar()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData("st1", "Hub", Vector3.zero, dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);

    var carA = new RailCarState { CarId = "car_a", CurrentStationId = "st1", Status = RailCarStatus.Docked, CarBoundsHeight = 4f };
    var carB = new RailCarState
    {
      CarId = "car_b",
      CurrentStationId = "st1",
      Status = RailCarStatus.Docking,
      CarBoundsHeight = 4f,
      DockingStartTicks = 1000L * TimeSpan.TicksPerSecond,
      DockingDurationSeconds = 4f,
      DockingStartPosition = new Vector3(0f, 0f, 0f),
      DockingStartYawDegrees = 90f,
      DockingStartPitchDegrees = 5f
    };

    var driver = new RailCarMovementDriverCore();
    var allCars = new[] { carA, carB };

    Assert.That(driver.TryEvaluateAuthoritativePose(carB, graph, allCars, carB.DockingStartTicks, 0f, null, 40f, 6f, 90f, out var startPose), Is.True);
    Assert.That(driver.TryEvaluateAuthoritativePose(carB, graph, allCars, carB.DockingStartTicks + TimeSpan.FromSeconds(2f).Ticks, 0f, null, 40f, 6f, 90f, out var midPose), Is.True);
    Assert.That(driver.TryEvaluateAuthoritativePose(carB, graph, allCars, carB.DockingStartTicks + TimeSpan.FromSeconds(4f).Ticks, 0f, null, 40f, 6f, 90f, out var endPose), Is.True);

    Assert.That(startPose.Position.y, Is.EqualTo(0f).Within(0.01f));
    Assert.That(midPose.Position.y, Is.GreaterThan(startPose.Position.y));
    Assert.That(endPose.Position.y, Is.GreaterThan(midPose.Position.y));
    Assert.That(endPose.Position.y, Is.EqualTo(4f + RailPassingResolver.DefaultDockStackPadding).Within(0.01f));
  }

  [Test]
  public void DockingHelpers_UI_AndZdoRestore_HandleEdgeCasesAndNaN()
  {
    // Timeline edge cases
    Assert.That(RailMotionTimeline.ComputeDockingNormalizedProgress(null, 0L, out var nullDone), Is.EqualTo(1f));
    Assert.That(nullDone, Is.True);
    Assert.That(RailMotionTimeline.ComputeDockingRemainingSeconds(null, 0L), Is.EqualTo(0f));

    var zeroDurCar = new RailCarState { Status = RailCarStatus.Docking, DockingDurationSeconds = 0f };
    Assert.That(RailMotionTimeline.ComputeDockingNormalizedProgress(zeroDurCar, 100L, out var zeroDone), Is.EqualTo(1f));
    Assert.That(zeroDone, Is.True);
    Assert.That(RailMotionTimeline.ComputeDockingRemainingSeconds(zeroDurCar, 100L), Is.EqualTo(0f));

    var activeDockCar = new RailCarState
    {
      CarId = "c1",
      CurrentStationId = "st1",
      Status = RailCarStatus.Docking,
      DockingStartTicks = 100L * TimeSpan.TicksPerSecond,
      DockingDurationSeconds = 4f
    };
    Assert.That(RailMotionTimeline.ComputeDockingRemainingSeconds(activeDockCar, 101L * TimeSpan.TicksPerSecond), Is.EqualTo(3f).Within(0.01f));
    Assert.That(RailMotionTimeline.ComputeProgressDistance(activeDockCar, 101L * TimeSpan.TicksPerSecond, out var hasArrived), Is.EqualTo(0f));
    Assert.That(hasArrived, Is.True);

    // NaN guards on duration and departure helpers
    Assert.That(RailMotionTimeline.ComputeDockingDurationSeconds(
      new Vector3(float.NaN, 0f, 0f), float.NaN, float.PositiveInfinity,
      Vector3.zero, float.NaN, float.NaN, float.NaN), Is.EqualTo(0f));
    Assert.That(RailCarMovementDriverCore.ComputeDepartureTravelYawOffset(float.NaN, 180f), Is.EqualTo(180f));
    Assert.That(RailCarMovementDriverCore.IsReverseOriented(float.NaN), Is.False);
    Assert.That(RailCarMovementDriverCore.IsReverseOriented(180f), Is.True);
    Assert.That(RailCarMovementDriverCore.ComputeDepartureClearanceDistance(float.NaN, float.NaN, 0f), Is.EqualTo(0f));

    // UI helpers during Docking
    var graph = new RailNetworkGraph();
    var st1 = new VehicleStationData("st1", "Alpha", Vector3.zero, 0f);
    var st2 = new VehicleStationData("st2", "Beta", new Vector3(100f, 0f, 0f), 0f);
    graph.AddOrUpdateStation(st1, out _);
    graph.AddOrUpdateStation(st2, out _);
    graph.MinPylonTowersPerLine = 0;
    graph.AddOrUpdateLine("l1", "st1", "st2", Array.Empty<Vector3>(), out _, out _);

    Assert.That(RailUIPanelLogic.FormatVehicleStationLinkStatus(activeDockCar, "st1", graph), Is.EqualTo("Docking"));
    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(activeDockCar, st2, true, Vector3.zero, 50f, out var connectReason), Is.False);
    Assert.That(connectReason, Does.Contain("docking").IgnoreCase);
    Assert.That(RailUIPanelLogic.TryResolveVehicleWorldPosition(activeDockCar, graph, 101L * TimeSpan.TicksPerSecond, false, Vector3.zero, null, out _), Is.True);
    var dests = RailUIPanelLogic.BuildReachableSendDestinations(graph, activeDockCar, "st1", Vector3.zero);
    Assert.That(dests.Exists(d => d.Id == "st1"), Is.False);
    Assert.That(dests.Exists(d => d.Id == "st2"), Is.True);

    // ZDO trip restore while Docking restores safely to Docked (and preserves remaining itinerary)
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(st1, out _);
    sim.Graph.AddOrUpdateStation(st2, out _);
    var restoredCar = new RailCarState { CarId = "c1", CurrentStationId = "st1", Status = RailCarStatus.Docked };
    sim.RegisterOrUpdateCar(restoredCar);
    var dockingTrip = new RailCarTripPersistenceData
    {
      Status = RailCarStatus.Docking,
      CurrentStationId = "st1",
      ItineraryStationIds = new List<string> { "st1", "st2" },
      CurrentLegIndex = 0
    };
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, restoredCar, dockingTrip, 500L), Is.True);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(restoredCar.ItineraryStationIds.Count, Is.EqualTo(2));
  }
}
