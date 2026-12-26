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
  public void FullLifecycle_ExitingDock_Moving_EnteringDock_Docked_ArrivesOnTimeAndRotatesGently()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 2;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 2;

    // Station A faces East (90 deg), Station B faces North (0 deg) so arrival requires a 90 deg rotation.
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", new Vector3(0f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(100f, 10f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stC", "Gamma", new Vector3(200f, 10f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(33f, 3f, 0f), new Vector3(66f, 7f, 0f) }, out _, out _);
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
    Assert.That(sim.DispatchCarToStation("car_dock", "stB", t0, false, 10f, 2f, in fuel, out _, out var err), Is.True, err);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.ExitingDurationSeconds, Is.GreaterThan(0f));
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(car, t0), Is.GreaterThan(car.ExitingDurationSeconds));
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "stB", sim.Graph, t0, 10f, 2f), Is.GreaterThan(car.ExitingDurationSeconds));

    // Complete ExitingDock -> transitions seamlessly into Moving
    var tMoving = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 0.05f).Ticks;
    Assert.That(sim.ServerStep(tMoving, 0.1f, 10f, 2f, in fuel, dockingLinearSpeed: 3f, dockingYawTurnSpeed: 20f), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

    // Arrive right at ETA -> enters EnteringDock state on time with 0s ETA to stB!
    var remainingMoveSec = RailMotionTimeline.ComputeRemainingLegSeconds(car, tMoving);
    var tArrive = tMoving + TimeSpan.FromSeconds(remainingMoveSec + 0.05f).Ticks;
    Assert.That(sim.ServerStep(tArrive, 0.1f, 10f, 2f, in fuel, dockingLinearSpeed: 3f, dockingYawTurnSpeed: 20f), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo("stB"));
    Assert.That(car.DockingDurationSeconds, Is.GreaterThan(4f));
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(car, tArrive), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "stB", sim.Graph, tArrive, 10f, 2f), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "stC", sim.Graph, tArrive, 10f, 2f), Is.GreaterThan(car.DockingDurationSeconds));
    Assert.That(RailMotionTimeline.IsMidLine(car, tArrive, out _), Is.False);
    Assert.That(RailMotionTimeline.CanSummonCarToStation(car, "stA"), Is.False);

    // Same-station dispatch is rejected while EnteringDock
    Assert.That(sim.DispatchCarToStation("car_dock", "stB", tArrive, false, 10f, 2f, in fuel, out _, out var sameErr), Is.False);
    Assert.That(sameErr, Does.Contain("entering dock").IgnoreCase);

    // Sample poses across EnteringDock duration: verify smoothstep rotation never exceeds 20 deg/s + tolerance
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

    // At end of EnteringDock, yaw is aligned with stB (0 deg) and pitch is level (0 deg)
    var tDone = tArrive + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.05f).Ticks;
    Assert.That(driver.TryStep(car, sim.Graph, tDone, 0.02f, null, 40f, 6f, 90f, out var finalDockingPose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(finalDockingPose.YawDegrees, 0f)), Is.LessThan(0.1f));
    Assert.That(Mathf.Abs(RailCarMovementDriverCore.ExtractPitchDegrees(finalDockingPose.Rotation)), Is.LessThan(0.1f));
    Assert.That(finalDockingPose.HasArrivedAtLegEnd, Is.True);

    // ServerStep completes EnteringDock -> Docked
    Assert.That(sim.ServerStep(tDone, 0.1f, 10f, 2f, in fuel), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.DockingDurationSeconds, Is.EqualTo(0f));
    Assert.That(car.ItineraryStationIds, Is.Empty);
  }

  [Test]
  public void MidEnteringDock_RerouteToAnotherStation_FlipsImmediatelyToExitingDockWithoutSnapping()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 1;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 1;

    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", new Vector3(0f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(100f, 0f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stC", "Gamma", new Vector3(200f, 0f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(50f, 0f, 0f) }, out _, out _);
    sim.Graph.AddOrUpdateLine("line_bc", "stB", "stC", new[] { new Vector3(150f, 0f, 0f) }, out _, out _);

    var car = new RailCarState { CarId = "redirect_car", CurrentStationId = "stA", Status = RailCarStatus.Docked, Speed = 10f };
    sim.RegisterOrUpdateCar(car);

    var t0 = 1000L * TimeSpan.TicksPerSecond;
    var fuel = NoFuel;
    Assert.That(sim.DispatchCarToStation("redirect_car", "stB", t0, false, 10f, 2f, in fuel, out _, out _), Is.True);
    var tMoving = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 0.05f).Ticks;
    sim.ServerStep(tMoving, 0.1f, 10f, 2f, in fuel);
    var tArrive = tMoving + TimeSpan.FromSeconds(RailMotionTimeline.ComputeRemainingLegSeconds(car, tMoving) + 0.05f).Ticks;
    sim.ServerStep(tArrive, 0.1f, 10f, 2f, in fuel, dockingLinearSpeed: 3f, dockingYawTurnSpeed: 20f);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));

    // Halfway through EnteringDock, sample exact mid-dock yaw & position, then redirect to stC!
    var tMidDock = tArrive + TimeSpan.FromSeconds(car.DockingDurationSeconds * 0.5f).Ticks;
    var driver = new RailCarMovementDriverCore();
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tMidDock, 0f, null, 40f, 6f, 90f, out var midDockPose), Is.True);

    Assert.That(sim.DispatchCarToStation("redirect_car", "stC", tMidDock, false, 10f, 2f, in fuel, out _, out var err), Is.True, err);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.ActiveLineId, Is.EqualTo("line_bc"));
    Assert.That(Vector3.Distance(car.ExitingStartPosition, midDockPose.Position), Is.LessThan(0.05f));
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(car.ExitingStartYawDegrees, midDockPose.YawDegrees)), Is.LessThan(0.5f));

    // While ExitingDock, yaw holds the mid-dock yaw steady (no spin in place!)
    Assert.That(driver.TryStep(car, sim.Graph, tMidDock + TimeSpan.FromSeconds(0.5f).Ticks, 0.02f, null, 40f, 6f, 90f, out var exitPose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(exitPose.YawDegrees, midDockPose.YawDegrees)), Is.LessThan(0.5f));

    // Mid-exit redirect back to stB smoothly flips ExitingDock -> EnteringDock!
    var tMidExit = tMidDock + TimeSpan.FromSeconds(car.ExitingDurationSeconds * 0.5f).Ticks;
    Assert.That(sim.DispatchCarToStation("redirect_car", "stB", tMidExit, false, 10f, 2f, in fuel, out _, out var backErr), Is.True, backErr);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo("stB"));
  }

  [Test]
  public void DepartureOppositeToStationDockYaw_ExitsWithoutSpinningAndTravelsReverseOriented()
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
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.HasDepartureYaw, Is.True);
    Assert.That(car.DepartureYawDegrees, Is.EqualTo(0f).Within(0.01f));
    Assert.That(car.TravelYawOffsetDegrees, Is.EqualTo(180f).Within(0.01f));

    var driver = new RailCarMovementDriverCore();
    // During ExitingDock: vehicle stays facing 0 deg and NEVER spins!
    Assert.That(driver.TryStep(car, sim.Graph, t0 + TimeSpan.FromSeconds(1f).Ticks, 0.02f, null, 40f, 6f, 90f, out var exitPose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(exitPose.YawDegrees, 0f)), Is.LessThan(0.5f));

    // Transition to Moving and cruise mid-line: still facing 0 deg (reverse-oriented, zero 180 spin!)
    var tMoving = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 0.05f).Ticks;
    Assert.That(sim.ServerStep(tMoving, 0.1f, 10f, 2f, in fuel), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

    Assert.That(driver.TryStep(car, sim.Graph, tMoving + TimeSpan.FromSeconds(3f).Ticks, 0.02f, null, 40f, 6f, 90f, out var cruisePose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(cruisePose.YawDegrees, 0f)), Is.LessThan(0.5f));
  }

  [Test]
  public void DeparturePerpendicularToStationDockYaw_HoldsDockYawDuringExitingDockThenBlendsInMoving()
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
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.HasDepartureYaw, Is.True);
    Assert.That(car.TravelYawOffsetDegrees, Is.EqualTo(0f).Within(0.01f));

    var driver = new RailCarMovementDriverCore();
    // During ExitingDock: strictly holds 0 deg without spinning at the dock!
    Assert.That(driver.TryStep(car, sim.Graph, t0 + TimeSpan.FromSeconds(1f).Ticks, 0.02f, null, 40f, 6f, 90f, out var exitingPose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(exitingPose.YawDegrees, 0f)), Is.LessThan(0.1f));

    // Hand off to Moving and travel past blend distance -> aligned with track (+X, 90 deg)
    var tMoving = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 0.05f).Ticks;
    sim.ServerStep(tMoving, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

    var freshDriver = new RailCarMovementDriverCore();
    Assert.That(freshDriver.TryStep(car, sim.Graph, tMoving + TimeSpan.FromSeconds(4f).Ticks, 0f, null, 40f, 6f, 0f, out var cruisePose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(cruisePose.YawDegrees, 90f)), Is.LessThan(0.5f));
  }

  [Test]
  public void EnteringDockStackOffset_BlendsSmoothlyAboveExistingDockedCar()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData("st1", "Hub", Vector3.zero, dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);

    var carA = new RailCarState { CarId = "car_a", CurrentStationId = "st1", Status = RailCarStatus.Docked, CarBoundsHeight = 4f };
    var carB = new RailCarState
    {
      CarId = "car_b",
      CurrentStationId = "st1",
      Status = RailCarStatus.EnteringDock,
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
  public void EnteringAndExitingHelpers_UI_AndZdoRestore_HandleEdgeCasesAndNaN()
  {
    // Timeline edge cases
    Assert.That(RailMotionTimeline.ComputeDockingNormalizedProgress(null, 0L, out var nullDone), Is.EqualTo(1f));
    Assert.That(nullDone, Is.True);
    Assert.That(RailMotionTimeline.ComputeDockingRemainingSeconds(null, 0L), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeExitingNormalizedProgress(null, 0L, out var nullExitDone), Is.EqualTo(1f));
    Assert.That(nullExitDone, Is.True);
    Assert.That(RailMotionTimeline.ComputeExitingRemainingSeconds(null, 0L), Is.EqualTo(0f));

    var zeroDurCar = new RailCarState { Status = RailCarStatus.EnteringDock, DockingDurationSeconds = 0f };
    Assert.That(RailMotionTimeline.ComputeDockingNormalizedProgress(zeroDurCar, 100L, out var zeroDone), Is.EqualTo(1f));
    Assert.That(zeroDone, Is.True);
    Assert.That(RailMotionTimeline.ComputeDockingRemainingSeconds(zeroDurCar, 100L), Is.EqualTo(0f));

    var zeroExitCar = new RailCarState { Status = RailCarStatus.ExitingDock, ExitingDurationSeconds = 0f };
    Assert.That(RailMotionTimeline.ComputeExitingNormalizedProgress(zeroExitCar, 100L, out var zeroExitDone), Is.EqualTo(1f));
    Assert.That(zeroExitDone, Is.True);
    Assert.That(RailMotionTimeline.ComputeExitingRemainingSeconds(zeroExitCar, 100L), Is.EqualTo(0f));

    var activeEnterCar = new RailCarState
    {
      CarId = "c1",
      CurrentStationId = "st1",
      Status = RailCarStatus.EnteringDock,
      DockingStartTicks = 100L * TimeSpan.TicksPerSecond,
      DockingDurationSeconds = 4f
    };
    Assert.That(RailMotionTimeline.ComputeDockingRemainingSeconds(activeEnterCar, 101L * TimeSpan.TicksPerSecond), Is.EqualTo(3f).Within(0.01f));
    Assert.That(RailMotionTimeline.ComputeProgressDistance(activeEnterCar, 101L * TimeSpan.TicksPerSecond, out var hasArrived), Is.EqualTo(0f));
    Assert.That(hasArrived, Is.True);

    var activeExitCar = new RailCarState
    {
      CarId = "c2",
      CurrentStationId = "st1",
      ActiveLineId = "l1",
      LineLength = 100f,
      Speed = 10f,
      Status = RailCarStatus.ExitingDock,
      ExitingStartTicks = 100L * TimeSpan.TicksPerSecond,
      ExitingDurationSeconds = 4f,
      ExitingTargetProgressDistance = 12f
    };
    Assert.That(RailMotionTimeline.ComputeExitingRemainingSeconds(activeExitCar, 101L * TimeSpan.TicksPerSecond), Is.EqualTo(3f).Within(0.01f));
    Assert.That(RailMotionTimeline.ComputeProgressDistance(activeExitCar, 102L * TimeSpan.TicksPerSecond, out var exitArrived), Is.EqualTo(6f).Within(0.05f));
    Assert.That(exitArrived, Is.False);
    Assert.That(RailMotionTimeline.ComputeExitingDurationSeconds(Vector3.zero, Vector3.zero, 3f), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeExitingDurationSeconds(Vector3.zero, new Vector3(12f, 0f, 0f), float.NaN), Is.GreaterThan(0f));

    // NaN guards on duration and departure helpers
    Assert.That(RailMotionTimeline.ComputeDockingDurationSeconds(
      new Vector3(float.NaN, 0f, 0f), float.NaN, float.PositiveInfinity,
      Vector3.zero, float.NaN, float.NaN, float.NaN), Is.EqualTo(0f));
    Assert.That(RailCarMovementDriverCore.ComputeDepartureTravelYawOffset(float.NaN, 180f), Is.EqualTo(180f));
    Assert.That(RailCarMovementDriverCore.IsReverseOriented(float.NaN), Is.False);
    Assert.That(RailCarMovementDriverCore.IsReverseOriented(180f), Is.True);
    Assert.That(RailCarMovementDriverCore.ComputeDepartureClearanceDistance(float.NaN, float.NaN, 0f), Is.EqualTo(0f));

    // UI helpers during EnteringDock and ExitingDock
    var graph = new RailNetworkGraph();
    var st1 = new VehicleStationData("st1", "Alpha", Vector3.zero, 0f);
    var st2 = new VehicleStationData("st2", "Beta", new Vector3(100f, 0f, 0f), 0f);
    graph.AddOrUpdateStation(st1, out _);
    graph.AddOrUpdateStation(st2, out _);
    graph.MinPylonTowersPerLine = 0;
    graph.AddOrUpdateLine("l1", "st1", "st2", Array.Empty<Vector3>(), out _, out _);

    Assert.That(RailUIPanelLogic.FormatVehicleStationLinkStatus(activeEnterCar, "st1", graph), Is.EqualTo("Entering Dock"));
    Assert.That(RailUIPanelLogic.FormatVehicleStationLinkStatus(activeExitCar, "st1", graph), Is.EqualTo("Exiting Dock"));
    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(activeEnterCar, st2, true, Vector3.zero, 50f, out var enterReason), Is.False);
    Assert.That(enterReason, Does.Contain("entering dock").IgnoreCase);
    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(activeExitCar, st2, true, Vector3.zero, 50f, out var exitReason), Is.False);
    Assert.That(exitReason, Does.Contain("exiting dock").IgnoreCase);
    Assert.That(RailUIPanelLogic.TryResolveVehicleWorldPosition(activeEnterCar, graph, 101L * TimeSpan.TicksPerSecond, false, Vector3.zero, null, out _), Is.True);
    Assert.That(RailUIPanelLogic.TryResolveVehicleWorldPosition(activeExitCar, graph, 101L * TimeSpan.TicksPerSecond, false, Vector3.zero, null, out _), Is.True);
    var dests = RailUIPanelLogic.BuildReachableSendDestinations(graph, activeEnterCar, "st1", Vector3.zero);
    Assert.That(dests.Exists(d => d.Id == "st1"), Is.False);
    Assert.That(dests.Exists(d => d.Id == "st2"), Is.True);

    // ZDO trip restore while EnteringDock restores safely to Docked (and preserves remaining itinerary)
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(st1, out _);
    sim.Graph.AddOrUpdateStation(st2, out _);
    var restoredCar = new RailCarState { CarId = "c1", CurrentStationId = "st1", Status = RailCarStatus.Docked };
    sim.RegisterOrUpdateCar(restoredCar);
    var dockingTrip = new RailCarTripPersistenceData
    {
      Status = RailCarStatus.EnteringDock,
      CurrentStationId = "st1",
      ItineraryStationIds = new List<string> { "st1", "st2" },
      CurrentLegIndex = 0
    };
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, restoredCar, dockingTrip, 500L), Is.True);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(restoredCar.ItineraryStationIds.Count, Is.EqualTo(2));
  }

  [Test]
  public void SaveAndReloadMidExitingDock_ResumesExactLerpProgressEvenAfterClockReset_ThenTransitionsToMoving()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 1;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 1;
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", new Vector3(0f, 0f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(0f, 0f, -100f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(0f, 0f, -50f) }, out _, out _);

    var car = new RailCarState { CarId = "save_exit", CurrentStationId = "stA", Status = RailCarStatus.Docked, Speed = 10f };
    sim.RegisterOrUpdateCar(car);

    var t0 = 50_000L * TimeSpan.TicksPerSecond;
    var fuel = NoFuel;
    Assert.That(sim.DispatchCarToStation("save_exit", "stB", t0, false, 10f, 2f, in fuel, out _, out var err), Is.True, err);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));

    // Save halfway through ExitingDock
    var halfSec = car.ExitingDurationSeconds * 0.5f;
    var tSave = t0 + TimeSpan.FromSeconds(halfSec).Ticks;
    var driverBefore = new RailCarMovementDriverCore();
    Assert.That(driverBefore.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tSave, 0f, null, 40f, 6f, 90f, out var poseBeforeSave), Is.True);

    var tripData = RailCarZdoSyncHelper.BuildTripPersistenceData(car, tSave);
    Assert.That(tripData, Is.Not.Null);
    Assert.That(tripData!.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(tripData.PhaseElapsedSeconds, Is.EqualTo(halfSec).Within(0.05f));
    Assert.That(tripData.TravelYawOffsetDegrees, Is.EqualTo(180f).Within(0.01f));

    // Restart server with reset world clock (1000s instead of 50000s)
    var restarted = new RailNetworkSimulationCore();
    restarted.Graph.MinPylonTowersPerLine = 1;
    restarted.Graph.MaxPoleSpacing = 120f;
    restarted.Graph.SplineSubdivisions = 1;
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", new Vector3(0f, 0f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(0f, 0f, -100f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    restarted.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(0f, 0f, -50f) }, out _, out _);

    var restoredCar = new RailCarState { CarId = "save_exit", CurrentStationId = "stA", Status = RailCarStatus.Docked, Speed = 10f };
    restarted.RegisterOrUpdateCar(restoredCar);

    var tRestart = 1_000L * TimeSpan.TicksPerSecond;
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(restarted, restoredCar, tripData, tRestart), Is.True);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(restoredCar.TravelYawOffsetDegrees, Is.EqualTo(180f).Within(0.01f));

    // Pose immediately after reload matches pose right before save (zero jump!)
    var driverAfter = new RailCarMovementDriverCore();
    Assert.That(driverAfter.TryEvaluateAuthoritativePose(restoredCar, restarted.Graph, restarted.Cars.Values, tRestart, 0f, null, 40f, 6f, 90f, out var poseAfterReload), Is.True);
    Assert.That(Vector3.Distance(poseBeforeSave.Position, poseAfterReload.Position), Is.LessThan(0.05f));
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseBeforeSave.YawDegrees, poseAfterReload.YawDegrees)), Is.LessThan(0.5f));

    // Advancing the remaining half of ExitingDock transitions smoothly to Moving
    var tFinishExit = tRestart + TimeSpan.FromSeconds(halfSec + 0.1f).Ticks;
    Assert.That(restarted.ServerStep(tFinishExit, 0.1f, 10f, 2f, in fuel), Is.True);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.Moving));
  }

  [Test]
  public void SaveAndReloadMidEnteringDock_ResumesExactLerpProgressEvenAfterClockReset_ThenTransitionsToDocked()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 1;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 1;
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", new Vector3(0f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(100f, 0f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(50f, 0f, 0f) }, out _, out _);

    var car = new RailCarState { CarId = "save_enter", CurrentStationId = "stA", Status = RailCarStatus.Docked, Speed = 10f };
    sim.RegisterOrUpdateCar(car);

    var t0 = 50_000L * TimeSpan.TicksPerSecond;
    var fuel = NoFuel;
    Assert.That(sim.DispatchCarToStation("save_enter", "stB", t0, false, 10f, 2f, in fuel, out _, out _), Is.True);
    var tArrive = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 12f).Ticks;
    Assert.That(sim.ServerStep(tArrive, 0.1f, 10f, 2f, in fuel, dockingLinearSpeed: 3f, dockingYawTurnSpeed: 20f), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));

    // Save halfway through EnteringDock
    var halfDockSec = car.DockingDurationSeconds * 0.5f;
    var tSave = tArrive + TimeSpan.FromSeconds(halfDockSec).Ticks;
    var driverBefore = new RailCarMovementDriverCore();
    Assert.That(driverBefore.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tSave, 0f, null, 40f, 6f, 90f, out var poseBeforeSave), Is.True);

    var tripData = RailCarZdoSyncHelper.BuildTripPersistenceData(car, tSave);
    Assert.That(tripData, Is.Not.Null);
    Assert.That(tripData!.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(tripData.PhaseElapsedSeconds, Is.EqualTo(halfDockSec).Within(0.05f));

    // Restart server with reset world clock
    var restarted = new RailNetworkSimulationCore();
    restarted.Graph.MinPylonTowersPerLine = 1;
    restarted.Graph.MaxPoleSpacing = 120f;
    restarted.Graph.SplineSubdivisions = 1;
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", new Vector3(0f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(100f, 0f, 0f), dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    restarted.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(50f, 0f, 0f) }, out _, out _);

    var restoredCar = new RailCarState { CarId = "save_enter", CurrentStationId = "stB", Status = RailCarStatus.Docked, Speed = 10f };
    restarted.RegisterOrUpdateCar(restoredCar);

    var tRestart = 1_000L * TimeSpan.TicksPerSecond;
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(restarted, restoredCar, tripData, tRestart), Is.True);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.EnteringDock));

    // Pose immediately after reload matches pose right before save (zero jump!)
    var driverAfter = new RailCarMovementDriverCore();
    Assert.That(driverAfter.TryEvaluateAuthoritativePose(restoredCar, restarted.Graph, restarted.Cars.Values, tRestart, 0f, null, 40f, 6f, 90f, out var poseAfterReload), Is.True);
    Assert.That(Vector3.Distance(poseBeforeSave.Position, poseAfterReload.Position), Is.LessThan(0.05f));
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseBeforeSave.YawDegrees, poseAfterReload.YawDegrees)), Is.LessThan(0.5f));

    // Advancing the remaining half of EnteringDock transitions smoothly to Docked
    var tFinishDock = tRestart + TimeSpan.FromSeconds(halfDockSec + 0.1f).Ticks;
    Assert.That(restarted.ServerStep(tFinishDock, 0.1f, 10f, 2f, in fuel), Is.True);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.Docked));
  }

  [Test]
  public void DockCarToStation_LerpsSmoothlyFromCurrentPoseInsteadOfTeleporting()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(
      new VehicleStationData("stA", "Alpha", Vector3.zero, dockYawDegrees: 0f, dockOffset: Vector3.zero, railNetworkId: "net1"),
      out _);
    sim.Graph.AddOrUpdateStation(
      new VehicleStationData("stOtherNet", "Other", Vector3.zero, dockYawDegrees: 0f, dockOffset: Vector3.zero, railNetworkId: "net2"),
      out _);

    var car = new RailCarState
    {
      CarId = "car1",
      SubscribedNetworkId = "net1",
      Status = RailCarStatus.Stopped,
      Speed = 12f
    };
    sim.RegisterOrUpdateCar(car);

    var t0 = 10_000L * TimeSpan.TicksPerSecond;
    var startPos = new Vector3(20f, 0f, 0f);
    var startRot = RailSplineEvaluator.CreateYawPitchQuaternion(90f, 0f);

    // Guard cases
    Assert.That(sim.DockCarToStation("missing", "stA", startPos, startRot, t0), Is.False);
    Assert.That(sim.DockCarToStation("car1", "missing_st", startPos, startRot, t0), Is.False);
    Assert.That(sim.DockCarToStation("car1", "stOtherNet", startPos, startRot, t0), Is.False);

    // Connect car to station stA from 20m away
    Assert.That(sim.DockCarToStation("car1", "stA", startPos, startRot, t0, dockingLinearSpeed: 4f, dockingYawTurnSpeed: 20f), Is.True);
    Assert.That(car.CurrentStationId, Is.EqualTo("stA"));
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.DockingDurationSeconds, Is.GreaterThan(1f));

    var driver = new RailCarMovementDriverCore();
    // At t0, car stays at startPos (never teleports on connect)
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, t0, 0f, null, 40f, 6f, 90f, out var poseStart), Is.True);
    Assert.That(Vector3.Distance(poseStart.Position, startPos), Is.LessThan(0.01f));
    Assert.That(RailCarMovementDriverCore.ShouldSnapResyncPose(startPos, poseStart.Position, 4f, 0.02f), Is.False);

    // Halfway through turn phase: yaw is halfway rotated, position is STILL at startPos (turn before move!)
    var turnDur = car.DockingDurationSeconds * car.DockingTurnFraction;
    var moveDur = car.DockingDurationSeconds - turnDur;
    var tMidTurn = t0 + TimeSpan.FromSeconds(turnDur * 0.5f).Ticks;
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tMidTurn, 0f, null, 40f, 6f, 90f, out var poseMidTurn), Is.True);
    Assert.That(Vector3.Distance(poseMidTurn.Position, startPos), Is.LessThan(0.01f));
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseMidTurn.YawDegrees, 45f)), Is.LessThan(1f));

    // Halfway through move phase: yaw is ALREADY at target (0 deg), position is halfway to dock!
    var tMidMove = t0 + TimeSpan.FromSeconds(turnDur + moveDur * 0.5f).Ticks;
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tMidMove, 0f, null, 40f, 6f, 90f, out var poseMidMove), Is.True);
    Assert.That(poseMidMove.Position.x, Is.EqualTo(10f).Within(0.1f));
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseMidMove.YawDegrees, 0f)), Is.LessThan(0.1f));

    // Completing EnteringDock transitions to Docked at station dock pose
    var tEnd = t0 + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks;
    var fuel = NoFuel;
    Assert.That(sim.ServerStep(tEnd, 0.1f, 12f, 2f, in fuel), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tEnd, 0f, null, 40f, 6f, 90f, out var poseEnd), Is.True);
    Assert.That(Vector3.Distance(poseEnd.Position, Vector3.zero), Is.LessThan(0.01f));
  }

  [Test]
  public void DockCarToStation_WhenAlreadyAtDockPose_CompletesImmediately()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(
      new VehicleStationData("stA", "Alpha", Vector3.zero, dockYawDegrees: 0f, dockOffset: Vector3.zero),
      out _);

    var car = new RailCarState { CarId = "car_at_dock", Status = RailCarStatus.Stopped };
    sim.RegisterOrUpdateCar(car);

    var t0 = 10_000L * TimeSpan.TicksPerSecond;
    Assert.That(sim.DockCarToStation("car_at_dock", "stA", Vector3.zero, Quaternion.identity, t0), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo("stA"));
  }

  [Test]
  public void StationDockYawChange_WithNonCentralizedOffset_LerpsPositionAndYawWithoutTeleporting()
  {
    var sim = new RailNetworkSimulationCore();
    var station = new VehicleStationData("stA", "Alpha", Vector3.zero, dockYawDegrees: 0f, dockOffset: new Vector3(0f, 0f, 15f));
    sim.Graph.AddOrUpdateStation(station, out _);

    var car = new RailCarState
    {
      CarId = "car_rot",
      CurrentStationId = "stA",
      Status = RailCarStatus.Docked,
      HullLocalReferenceOffset = Vector3.zero,
      HullLocalFrontPoint = new Vector3(0f, 0f, 4f),
      HullLocalRearPoint = new Vector3(0f, 0f, -4f)
    };
    sim.RegisterOrUpdateCar(car);

    var t0 = 10_000L * TimeSpan.TicksPerSecond;
    var driver = new RailCarMovementDriverCore();
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, t0, 0f, null, 40f, 6f, 90f, out var poseBefore), Is.True);
    Assert.That(Vector3.Distance(poseBefore.Position, new Vector3(0f, 0f, 11f)), Is.LessThan(0.01f));

    // Rotating station dock yaw by 90 deg swings the non-centralized dock position by ~15.5m
    station.DockYawOffsetDegrees = 90f;
    sim.Graph.AddOrUpdateStation(station, out _);
    Assert.That(
      sim.DockCarToStation("car_rot", "stA", poseBefore.Position, poseBefore.Rotation, t0, dockingLinearSpeed: 4f, dockingYawTurnSpeed: 20f),
      Is.True);

    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.DockingDurationSeconds, Is.GreaterThan(4f));

    // At t0, vehicle remains at its pre-rotation pose (never teleports)
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, t0, 0f, null, 40f, 6f, 90f, out var poseAtStart), Is.True);
    Assert.That(Vector3.Distance(poseAtStart.Position, poseBefore.Position), Is.LessThan(0.01f));

    // Halfway through turn phase: yaw is halfway rotated, position stays at poseBefore.Position (turn before move!)
    var turnDur = car.DockingDurationSeconds * car.DockingTurnFraction;
    var moveDur = car.DockingDurationSeconds - turnDur;
    var tMidTurn = t0 + TimeSpan.FromSeconds(turnDur * 0.5f).Ticks;
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tMidTurn, 0f, null, 40f, 6f, 90f, out var poseMidTurn), Is.True);
    Assert.That(Vector3.Distance(poseMidTurn.Position, poseBefore.Position), Is.LessThan(0.01f));
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseMidTurn.YawDegrees, 45f)), Is.LessThan(1f));

    // Halfway through move phase: yaw is already at 90 deg, position is halfway to rotated dock (-4, 0, 15)
    var tMidMove = t0 + TimeSpan.FromSeconds(turnDur + moveDur * 0.5f).Ticks;
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tMidMove, 0f, null, 40f, 6f, 90f, out var poseMidMove), Is.True);
    Assert.That(poseMidMove.Position.x, Is.EqualTo(-2f).Within(0.2f));
    Assert.That(poseMidMove.Position.z, Is.EqualTo(13f).Within(0.2f));
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseMidMove.YawDegrees, 90f)), Is.LessThan(0.1f));

    // Completing EnteringDock arrives at the rotated dock pose (-4, 0, 15) at 90 deg
    var tEnd = t0 + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks;
    var fuel = NoFuel;
    Assert.That(sim.ServerStep(tEnd, 0.1f, 12f, 2f, in fuel), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tEnd, 0f, null, 40f, 6f, 90f, out var poseEnd), Is.True);
    Assert.That(Vector3.Distance(poseEnd.Position, new Vector3(-4f, 0f, 15f)), Is.LessThan(0.01f));
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseEnd.YawDegrees, 90f)), Is.LessThan(0.5f));
  }

  [Test]
  public void ArrivalDocking_TurnsOutsideBaseBeforeMovingIntoDock_AndExitingMovesBeforeTurning()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 2;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 2;

    // Station A faces East (90 deg), Station B faces North (0 deg) so arrival requires a 90 deg turn.
    var stAPos = new Vector3(0f, 0f, 0f);
    var stBPos = new Vector3(100f, 0f, 0f);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", stAPos, dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", stBPos, dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "stA", "stB", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _);

    var car = new RailCarState
    {
      CarId = "car_turn_then_move",
      CurrentStationId = "stA",
      Status = RailCarStatus.Docked,
      Speed = 10f,
      CarBoundsLength = 10f
    };
    sim.RegisterOrUpdateCar(car);

    var t0 = 1000L * TimeSpan.TicksPerSecond;
    var fuel = NoFuel;
    Assert.That(sim.DispatchCarToStation("car_turn_then_move", "stB", t0, false, 10f, 2f, in fuel, out _, out var err), Is.True, err);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));

    // Step through Moving until EnteringDock triggers outside Station B
    var tMoving = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 0.05f).Ticks;
    Assert.That(sim.ServerStep(tMoving, 0.1f, 10f, 2f, in fuel, dockingLinearSpeed: 3f, dockingYawTurnSpeed: 20f), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

    var tArrive = tMoving + TimeSpan.FromSeconds(RailMotionTimeline.ComputeRemainingLegSeconds(car, tMoving) + 0.05f).Ticks;
    Assert.That(sim.ServerStep(tArrive, 0.1f, 10f, 2f, in fuel, dockingLinearSpeed: 3f, dockingYawTurnSpeed: 20f), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));

    // EnteringDock MUST start outside Station B (at arrival clearance distance), NOT inside the base!
    var startDistFromDock = Vector3.Distance(car.DockingStartPosition, stBPos);
    Assert.That(startDistFromDock, Is.GreaterThanOrEqualTo(10f), "Vehicle must stop outside the base before turning to dock.");
    Assert.That(car.DockingTurnFraction, Is.GreaterThan(0.1f).And.LessThan(0.9f));

    var driver = new RailCarMovementDriverCore();
    var turnDur = car.DockingDurationSeconds * car.DockingTurnFraction;
    var moveDur = car.DockingDurationSeconds - turnDur;

    // During turn phase: position remains stationary outside the base while yaw rotates toward 0 deg.
    var tTurnMid = tArrive + TimeSpan.FromSeconds(turnDur * 0.5f).Ticks;
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tTurnMid, 0f, null, 40f, 6f, 90f, out var turnMidPose), Is.True);
    Assert.That(Vector3.Distance(turnMidPose.Position, car.DockingStartPosition), Is.LessThan(0.05f), "Vehicle must not move into the base while turning.");
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(turnMidPose.YawDegrees, 45f)), Is.LessThan(2f));

    // During move phase: yaw is strictly locked to 0 deg (station dock yaw) while gliding straight into the base.
    var tMoveMid = tArrive + TimeSpan.FromSeconds(turnDur + moveDur * 0.5f).Ticks;
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tMoveMid, 0f, null, 40f, 6f, 90f, out var moveMidPose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(moveMidPose.YawDegrees, 0f)), Is.LessThan(0.1f), "Vehicle must not rotate while moving into the base.");
    Assert.That(Vector3.Distance(moveMidPose.Position, stBPos), Is.LessThan(startDistFromDock * 0.7f));

    // Finish docking at stB
    var tDocked = tArrive + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.05f).Ticks;
    Assert.That(sim.ServerStep(tDocked, 0.1f, 10f, 2f, in fuel), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));

    // Now exit stB back to stA: must move straight out holding 0 deg yaw first, then turn after clearing!
    Assert.That(sim.DispatchCarToStation("car_turn_then_move", "stA", tDocked, false, 10f, 2f, in fuel, out _, out var exitErr), Is.True, exitErr);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    var tExitMid = tDocked + TimeSpan.FromSeconds(car.ExitingDurationSeconds * 0.5f).Ticks;
    Assert.That(driver.TryEvaluateAuthoritativePose(car, sim.Graph, sim.Cars.Values, tExitMid, 0f, null, 40f, 6f, 90f, out var exitMidPose), Is.True);
    Assert.That(Mathf.Abs(Mathf.DeltaAngle(exitMidPose.YawDegrees, 0f)), Is.LessThan(0.1f), "Vehicle must hold dock yaw while exiting the base.");
    Assert.That(Vector3.Distance(exitMidPose.Position, stBPos), Is.GreaterThan(2f), "Vehicle must move out of the base during ExitingDock.");
  }
}
