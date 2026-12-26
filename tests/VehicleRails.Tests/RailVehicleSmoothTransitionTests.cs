using System;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem
{
  [TestFixture]
  public class RailVehicleSmoothTransitionTests
  {
    private static readonly RailFuelConfig FreeFuel = new() { RequireFuel = false };

    private static RailNetworkSimulationCore CreateTwoStationSimulation(
      out RailCarState car,
      Vector3? stationBPos = null,
      float stationAYaw = 0f,
      bool asymmetricHull = false)
    {
      var sim = new RailNetworkSimulationCore();
      sim.Graph.MinPylonTowersPerLine = 2;
      sim.Graph.MaxPoleSpacing = 120f;
      var posA = new Vector3(0f, 10f, 0f);
      var posB = stationBPos ?? new Vector3(0f, 10f, 200f);
      sim.Graph.AddOrUpdateStation(new VehicleStationData("stationA", "Station A", posA, dockYawDegrees: stationAYaw), out _);
      sim.Graph.AddOrUpdateStation(new VehicleStationData("stationB", "Station B", posB, dockYawDegrees: 0f), out _);
      var poles = new[]
      {
        Vector3.Lerp(posA, posB, 0.33f),
        Vector3.Lerp(posA, posB, 0.66f)
      };
      Assert.That(sim.Graph.AddOrUpdateLine("line_ab", "stationA", "stationB", poles, out _, out _), Is.True);

      car = new RailCarState
      {
        CarId = "car_transition_test",
        Name = "Transition Test Car",
        CurrentStationId = "stationA",
        Status = RailCarStatus.Docked,
        Speed = 12f,
        CarBoundsLength = 10f,
        CarBoundsWidth = 4f,
        CarBoundsHeight = 4f
      };
      if (asymmetricHull)
      {
        car.HullLocalReferenceOffset = Vector3.zero;
        car.HullLocalFrontPoint = new Vector3(0f, 0f, 4f);
        car.HullLocalRearPoint = new Vector3(0f, 0f, -4f);
      }

      sim.RegisterOrUpdateCar(car);
      return sim;
    }

    private static RailDriverStepOutput EvalPose(
      RailCarMovementDriverCore driver,
      RailNetworkSimulationCore sim,
      RailCarState car,
      long ticks)
    {
      driver.ResetCache();
      var ok = driver.TryEvaluateAuthoritativePose(
        car,
        sim.Graph,
        sim.Cars.Values,
        ticks,
        0f,
        null,
        0f,
        0f,
        0f,
        out var pose);
      Assert.That(ok, Is.True);
      Assert.That(pose.HasValidPose, Is.True);
      return pose;
    }

    [Test]
    public void StopMidExitingDock_ThenReturnToCurrentStation_NeverJumpsOrFlings()
    {
      var sim = CreateTwoStationSimulation(out var car, stationAYaw: 90f);
      var driver = new RailCarMovementDriverCore();
      var t0 = TimeSpan.FromSeconds(100).Ticks;

      Assert.That(sim.DispatchCarToStation(car.CarId, "stationB", t0, false, 12f, 0f, in FreeFuel, out _, out _), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
      Assert.That(car.ExitingDurationSeconds, Is.GreaterThan(0.5f));

      // Advance halfway through ExitingDock
      var tMidExit = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds * 0.5f).Ticks;
      var poseBeforeStop = EvalPose(driver, sim, car, tMidExit);

      // Stop mid-exit
      Assert.That(sim.StopCar(car.CarId, tMidExit), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
      Assert.That(car.HasStoppedPose, Is.True);

      var poseAfterStop = EvalPose(driver, sim, car, tMidExit);
      Assert.That(Vector3.Distance(poseBeforeStop.Position, poseAfterStop.Position), Is.LessThan(0.01f));
      Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseBeforeStop.YawDegrees, poseAfterStop.YawDegrees)), Is.LessThan(0.1f));

      // Now dispatch back to the current station (stationA)
      var tRedirect = tMidExit + TimeSpan.FromSeconds(1).Ticks;
      Assert.That(sim.DispatchCarToStation(car.CarId, "stationA", tRedirect, false, 12f, 0f, in FreeFuel, out _, out _), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));

      // Pose at the moment of redirect must match the stopped pose with zero jump
      var poseAfterRedirect = EvalPose(driver, sim, car, tRedirect);
      Assert.That(Vector3.Distance(poseAfterStop.Position, poseAfterRedirect.Position), Is.LessThan(0.01f));
      Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseAfterStop.YawDegrees, poseAfterRedirect.YawDegrees)), Is.LessThan(0.1f));

      // Step through EnteringDock to completion and verify smooth bounded motion
      var prevPose = poseAfterRedirect;
      var dt = 0.1f;
      var currentTicks = tRedirect;
      for (var i = 0; i < 200 && car.Status == RailCarStatus.EnteringDock; i++)
      {
        currentTicks += TimeSpan.FromSeconds(dt).Ticks;
        sim.ServerStep(currentTicks, dt, 12f, 0f, in FreeFuel);
        var nextPose = EvalPose(driver, sim, car, currentTicks);
        var stepDist = Vector3.Distance(prevPose.Position, nextPose.Position);
        var stepYaw = Mathf.Abs(Mathf.DeltaAngle(prevPose.YawDegrees, nextPose.YawDegrees));
        Assert.That(stepDist, Is.LessThan(0.6f), "Linear step during return-to-dock should remain gentle.");
        Assert.That(stepYaw, Is.LessThan(5f), "Yaw step during return-to-dock should remain gentle.");
        prevPose = nextPose;
      }

      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
      Assert.That(car.CurrentStationId, Is.EqualTo("stationA"));
    }

    [Test]
    public void MidTravelRouteReversal_WithAsymmetricHull_UsesSmoothTransitionWithoutJump()
    {
      var sim = CreateTwoStationSimulation(out var car, stationBPos: new Vector3(0f, 30f, 200f), asymmetricHull: true);
      var driver = new RailCarMovementDriverCore();
      var t0 = TimeSpan.FromSeconds(100).Ticks;

      Assert.That(sim.DispatchCarToStation(car.CarId, "stationB", t0, false, 12f, 0f, in FreeFuel, out _, out _), Is.True);

      // Advance past ExitingDock into mid-line Moving
      var tMidTravel = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 6f).Ticks;
      sim.ServerStep(tMidTravel, 0.1f, 12f, 0f, in FreeFuel);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

      var poseBeforeReroute = EvalPose(driver, sim, car, tMidTravel);

      // Reverse route mid-travel back to stationA
      Assert.That(sim.DispatchCarToStation(car.CarId, "stationA", tMidTravel, false, 12f, 0f, in FreeFuel, out _, out _), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Transitioning));
      Assert.That(car.TransitionTargetStatus, Is.EqualTo(RailCarStatus.Moving));
      Assert.That(car.TransitionDurationSeconds, Is.GreaterThan(0.1f));

      var poseAfterReroute = EvalPose(driver, sim, car, tMidTravel);
      Assert.That(Vector3.Distance(poseBeforeReroute.Position, poseAfterReroute.Position), Is.LessThan(0.01f));
      Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseBeforeReroute.YawDegrees, poseAfterReroute.YawDegrees)), Is.LessThan(0.1f));

      // Step smoothly through Transitioning until handoff to Moving
      var prevPose = poseAfterReroute;
      var dt = 0.1f;
      var currentTicks = tMidTravel;
      for (var i = 0; i < 200 && car.Status == RailCarStatus.Transitioning; i++)
      {
        currentTicks += TimeSpan.FromSeconds(dt).Ticks;
        sim.ServerStep(currentTicks, dt, 12f, 0f, in FreeFuel);
        var nextPose = EvalPose(driver, sim, car, currentTicks);
        var stepDist = Vector3.Distance(prevPose.Position, nextPose.Position);
        var stepYaw = Mathf.Abs(Mathf.DeltaAngle(prevPose.YawDegrees, nextPose.YawDegrees));
        Assert.That(stepDist, Is.LessThan(1.5f), "Linear step during mid-travel transition should remain smooth.");
        Assert.That(stepYaw, Is.LessThan(5f), "Yaw step during mid-travel transition should remain gentle.");
        prevPose = nextPose;
      }

      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    }

    [Test]
    public void StopMidTransition_AndResume_PreservesPoseAndTransitionsBackToMoving()
    {
      var sim = CreateTwoStationSimulation(out var car, stationBPos: new Vector3(0f, 30f, 200f), asymmetricHull: true);
      var driver = new RailCarMovementDriverCore();
      var t0 = TimeSpan.FromSeconds(100).Ticks;

      Assert.That(sim.DispatchCarToStation(car.CarId, "stationB", t0, false, 12f, 0f, in FreeFuel, out _, out _), Is.True);
      var tMidTravel = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 6f).Ticks;
      sim.ServerStep(tMidTravel, 0.1f, 12f, 0f, in FreeFuel);

      // Start a mid-travel transition
      Assert.That(sim.DispatchCarToStation(car.CarId, "stationA", tMidTravel, false, 12f, 0f, in FreeFuel, out _, out _), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Transitioning));

      // Stop halfway through Transitioning
      var tHalfTransition = tMidTravel + TimeSpan.FromSeconds(car.TransitionDurationSeconds * 0.5f).Ticks;
      var poseBeforeStop = EvalPose(driver, sim, car, tHalfTransition);

      Assert.That(sim.StopCar(car.CarId, tHalfTransition), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
      Assert.That(car.HasStoppedPose, Is.True);

      var poseAfterStop = EvalPose(driver, sim, car, tHalfTransition);
      Assert.That(Vector3.Distance(poseBeforeStop.Position, poseAfterStop.Position), Is.LessThan(0.01f));

      // Resume -> should smoothly transition back onto the route instead of snapping
      var tResume = tHalfTransition + TimeSpan.FromSeconds(1).Ticks;
      Assert.That(sim.ResumeCar(car.CarId, tResume, in FreeFuel, out _), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Transitioning));
      Assert.That(car.TransitionTargetStatus, Is.EqualTo(RailCarStatus.Moving));

      var poseAfterResume = EvalPose(driver, sim, car, tResume);
      Assert.That(Vector3.Distance(poseAfterStop.Position, poseAfterResume.Position), Is.LessThan(0.01f));
    }

    [Test]
    public void StopMidEnteringDock_PreservesPose()
    {
      var sim = CreateTwoStationSimulation(out var car, stationAYaw: 90f);
      var driver = new RailCarMovementDriverCore();
      var t0 = TimeSpan.FromSeconds(100).Ticks;

      Assert.That(sim.DispatchCarToStation(car.CarId, "stationB", t0, false, 12f, 0f, in FreeFuel, out _, out _), Is.True);
      var tMidExit = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds * 0.5f).Ticks;
      Assert.That(sim.DispatchCarToStation(car.CarId, "stationA", tMidExit, false, 12f, 0f, in FreeFuel, out _, out _), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));

      var tMidDock = tMidExit + TimeSpan.FromSeconds(car.DockingDurationSeconds * 0.5f).Ticks;
      var poseBeforeStop = EvalPose(driver, sim, car, tMidDock);

      Assert.That(sim.StopCar(car.CarId, tMidDock), Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
      Assert.That(car.HasStoppedPose, Is.True);

      var poseAfterStop = EvalPose(driver, sim, car, tMidDock);
      Assert.That(Vector3.Distance(poseBeforeStop.Position, poseAfterStop.Position), Is.LessThan(0.01f));
      Assert.That(Mathf.Abs(Mathf.DeltaAngle(poseBeforeStop.YawDegrees, poseAfterStop.YawDegrees)), Is.LessThan(0.1f));
    }
  }
}
