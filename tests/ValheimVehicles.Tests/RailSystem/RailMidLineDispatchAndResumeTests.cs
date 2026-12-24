using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailMidLineDispatchAndResumeTests
{
  private static RailFuelConfig NoFuelConfig => new()
  {
    RequireFuel = false
  };

  private static RailNetworkSimulationCore CreateThreeStationNetwork(
    RailLineDirectionMode abMode = RailLineDirectionMode.BiDirectional,
    RailLineDirectionMode bcMode = RailLineDirectionMode.BiDirectional)
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 2;
    sim.Graph.MaxPoleSpacing = 400f;
    sim.Graph.SplineSubdivisions = 1;

    sim.Graph.AddOrUpdateStation(new VehicleStationData("A", "Station A", new Vector3(0f, 0f, 0f), 0f, "net_1", "default", Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("B", "Station B", new Vector3(1000f, 0f, 0f), 0f, "net_1", "default", Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("C", "Station C", new Vector3(2000f, 0f, 0f), 0f, "net_1", "default", Vector3.zero), out _);

    sim.Graph.AddOrUpdateLine(
      "AB",
      "A",
      "B",
      new[] { new Vector3(333f, 0f, 0f), new Vector3(666f, 0f, 0f) },
      out _,
      out _,
      directionMode: abMode);
    sim.Graph.AddOrUpdateLine(
      "BC",
      "B",
      "C",
      new[] { new Vector3(1333f, 0f, 0f), new Vector3(1666f, 0f, 0f) },
      out _,
      out _,
      directionMode: bcMode);

    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car1",
      Name = "Train 1",
      CurrentStationId = "A",
      Status = RailCarStatus.Docked,
      Speed = 10f,
      OnboardEitrCapacity = 500f,
      OnboardEitr = 500f
    });

    return sim;
  }

  [Test]
  public void DispatchCarToStation_WhenStoppedMidLine_ResendingToDestinationPreservesProgressWithoutTeleport_Regression()
  {
    var sim = CreateThreeStationNetwork();
    var fuel = NoFuelConfig;
    var t0 = 1000L * TimeSpan.TicksPerSecond;

    Assert.That(sim.DispatchCarToStation("car1", "B", t0, false, 10f, 2f, in fuel, out _, out _), Is.True);
    sim.TryGetCar("car1", out var car);

    // Travel past ExitingDock (12m) + 38.8s at 10 m/s -> 400m along the 1000m AB line, then Stop.
    var tStop = t0 + TimeSpan.FromSeconds(car!.ExitingDurationSeconds + 38.8f).Ticks;
    Assert.That(sim.StopCar("car1", tStop), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
    Assert.That(car.StopProgressDistance, Is.EqualTo(400f).Within(0.05f));

    // Re-send to B at tStop + 5s: must continue from 400m (NOT reset to 0m!).
    var tResend = tStop + 5L * TimeSpan.TicksPerSecond;
    Assert.That(sim.DispatchCarToStation("car1", "B", tResend, false, 10f, 2f, in fuel, out var itin, out var err), Is.True, err);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(car.Direction, Is.EqualTo(RailTravelDirection.Forward));
    Assert.That(car.StopProgressDistance, Is.EqualTo(400f).Within(0.01f));
    Assert.That(car.ConsumedDistance, Is.EqualTo(400f).Within(0.01f));
    Assert.That(itin.TotalDistance, Is.EqualTo(600f).Within(0.01f));

    // At tResend (0s elapsed), progress must still be 400m (zero jump!).
    var progressAtResend = RailMotionTimeline.ComputeProgressDistance(car, tResend, out var arrived);
    Assert.That(arrived, Is.False);
    Assert.That(progressAtResend, Is.EqualTo(400f).Within(0.01f));

    // 60 seconds later (remaining 600m / 10 m/s), it arrives at B -> Docking -> Docked.
    var tArriveB = tResend + 60L * TimeSpan.TicksPerSecond;
    sim.ServerStep(tArriveB, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo("B"));
    sim.ServerStep(tArriveB + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo("B"));
  }

  [Test]
  public void DispatchCarToStation_WhenStoppedMidLine_SendingToDepartureStationReversesSmoothlyFromExactSplinePoint()
  {
    var sim = CreateThreeStationNetwork();
    var fuel = NoFuelConfig;
    var t0 = 1000L * TimeSpan.TicksPerSecond;

    Assert.That(sim.DispatchCarToStation("car1", "B", t0, false, 10f, 2f, in fuel, out _, out _), Is.True);
    sim.TryGetCar("car1", out var car);

    // Stop at 400m from A (600m from B).
    var tStop = t0 + TimeSpan.FromSeconds(car!.ExitingDurationSeconds + 38.8f).Ticks;
    Assert.That(sim.StopCar("car1", tStop), Is.True);

    // Send back to A!
    var tReturn = tStop + 5L * TimeSpan.TicksPerSecond;
    Assert.That(sim.DispatchCarToStation("car1", "A", tReturn, false, 10f, 2f, in fuel, out var itin, out var err), Is.True, err);

    var transitionDur = car.Status == RailCarStatus.Transitioning ? car.TransitionDurationSeconds : 0f;
    if (car.Status == RailCarStatus.Transitioning)
    {
      tReturn += TimeSpan.FromSeconds(transitionDur + 0.05f).Ticks;
      sim.ServerStep(tReturn, 0.1f, 10f, 2f, in fuel);
    }

    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(car.Direction, Is.EqualTo(RailTravelDirection.Reverse));
    // Reversed progress is 1000 - 400 = 600m from B -> exact same 3D point on the spline!
    Assert.That(car.StopProgressDistance, Is.EqualTo(600f).Within(0.05f));
    Assert.That(itin.TotalDistance, Is.EqualTo(400f).Within(0.05f));
    Assert.That(car.ItineraryStationIds, Is.EqualTo(new List<string> { "B", "A" }));

    // 40 seconds later (400m / 10 m/s), it arrives at A -> Docking -> Docked.
    var tArriveA = tReturn + 40L * TimeSpan.TicksPerSecond;
    sim.ServerStep(tArriveA, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo("A"));
    sim.ServerStep(tArriveA + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo("A"));
  }

  [Test]
  public void DispatchCarToStation_WhenMidLineMultiHop_CanRerouteForwardAndResumeLongRoute()
  {
    var sim = CreateThreeStationNetwork();
    var fuel = NoFuelConfig;
    var t0 = 1000L * TimeSpan.TicksPerSecond;

    // Start long multi-hop route A -> B -> C.
    Assert.That(sim.DispatchCarToStation("car1", "C", t0, false, 10f, 2f, in fuel, out _, out _), Is.True);
    sim.TryGetCar("car1", out var car);

    // Stop at 300m on AB.
    var tStop = t0 + TimeSpan.FromSeconds(car!.ExitingDurationSeconds + 28.8f).Ticks;
    Assert.That(sim.StopCar("car1", tStop), Is.True);

    // Resume long route via ResumeCar: preserves StopProgressDistance and full A->B->C itinerary.
    var tResume = tStop + 10L * TimeSpan.TicksPerSecond;
    Assert.That(sim.ResumeCar("car1", tResume, in fuel, out var resumeErr), Is.True, resumeErr);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(car.StopProgressDistance, Is.EqualTo(300f).Within(0.05f));
    Assert.That(car.ItineraryStationIds, Is.EqualTo(new List<string> { "A", "B", "C" }));

    // Finish AB (70s remaining) -> EnteringDock at B -> Docked dwell (2s) -> ExitingDock for C -> finishes BC -> EnteringDock -> Docked.
    var tArriveB = tResume + 70L * TimeSpan.TicksPerSecond;
    sim.ServerStep(tArriveB, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.CurrentStationId, Is.EqualTo("B"));
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    var tDockedB = tArriveB + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks;
    sim.ServerStep(tDockedB, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    var tDepartB = tDockedB + 3L * TimeSpan.TicksPerSecond;
    sim.ServerStep(tDepartB, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.ActiveLineId, Is.EqualTo("BC"));
    var tArriveC = tDepartB + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 100f).Ticks;
    sim.ServerStep(tArriveC, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo("C"));
    sim.ServerStep(tArriveC + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks, 0.1f, 10f, 2f, in fuel);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo("C"));
  }

  [Test]
  public void DispatchCarToStation_OneWayLineMidLine_CannotReverseToDepartureStation()
  {
    var sim = CreateThreeStationNetwork(abMode: RailLineDirectionMode.OneWay);
    var fuel = NoFuelConfig;
    var t0 = 1000L * TimeSpan.TicksPerSecond;

    Assert.That(sim.DispatchCarToStation("car1", "B", t0, false, 10f, 2f, in fuel, out _, out _), Is.True);
    sim.TryGetCar("car1", out var car);
    var tStop = t0 + TimeSpan.FromSeconds(car!.ExitingDurationSeconds + 38.8f).Ticks;
    Assert.That(sim.StopCar("car1", tStop), Is.True);

    // Returning to A on a one-way A->B line with no loop back must fail cleanly without moving the car.
    Assert.That(sim.DispatchCarToStation("car1", "A", tStop + 1L * TimeSpan.TicksPerSecond, false, 10f, 2f, in fuel, out _, out _), Is.False);

    // Continuing to C via B succeeds smoothly from 400m.
    Assert.That(sim.DispatchCarToStation("car1", "C", tStop + 1L * TimeSpan.TicksPerSecond, false, 10f, 2f, in fuel, out var itin, out var err), Is.True, err);
    Assert.That(itin.TotalDistance, Is.EqualTo(1600f).Within(0.05f));
    Assert.That(car.StopProgressDistance, Is.EqualTo(400f).Within(0.05f));
  }

  [Test]
  public void RailMotionTimeline_IsMidLine_HandlesNullDockedEndpointsAndActiveProgress()
  {
    Assert.That(RailMotionTimeline.IsMidLine(null, 0L, out _), Is.False);

    var car = new RailCarState
    {
      Status = RailCarStatus.Docked,
      ActiveLineId = "AB",
      LineLength = 1000f,
      StopProgressDistance = 500f
    };
    Assert.That(RailMotionTimeline.IsMidLine(car, 0L, out _), Is.False);

    car.Status = RailCarStatus.Stopped;
    car.ActiveLineId = string.Empty;
    Assert.That(RailMotionTimeline.IsMidLine(car, 0L, out _), Is.False);

    car.ActiveLineId = "AB";
    car.LineLength = 0f;
    Assert.That(RailMotionTimeline.IsMidLine(car, 0L, out _), Is.False);

    car.LineLength = 1000f;
    car.StopProgressDistance = 0f;
    Assert.That(RailMotionTimeline.IsMidLine(car, 0L, out _), Is.False);

    car.StopProgressDistance = 1000f;
    Assert.That(RailMotionTimeline.IsMidLine(car, 0L, out _), Is.False);

    car.StopProgressDistance = 400f;
    Assert.That(RailMotionTimeline.IsMidLine(car, 0L, out var progress), Is.True);
    Assert.That(progress, Is.EqualTo(400f).Within(0.01f));
  }

  [Test]
  public void RailUIPanelLogic_BuildVehicleDestinationOptions_IncludesCurrentStationWhenDockedAndReturnWhenMidLine()
  {
    var sim = CreateThreeStationNetwork();
    var fuel = NoFuelConfig;
    var t0 = 1000L * TimeSpan.TicksPerSecond;
    sim.TryGetCar("car1", out var car);

    // Null guards
    Assert.That(RailUIPanelLogic.BuildVehicleDestinationOptions(null, car, t0, 10f, 2f), Is.Empty);
    Assert.That(RailUIPanelLogic.CanResumeStoppedRoute(null), Is.False);
    Assert.That(RailUIPanelLogic.FormatResumeRouteLabel(null, sim.Graph), Is.EqualTo("Resume Route"));

    // Docked at A: all 3 stations shown; A is marked Current Station (CanDispatch = false).
    var dockedOptions = RailUIPanelLogic.BuildVehicleDestinationOptions(sim, car, t0, 10f, 2f);
    Assert.That(dockedOptions.Count, Is.EqualTo(3));
    Assert.That(dockedOptions[0].StationId, Is.EqualTo("A"));
    Assert.That(dockedOptions[0].IsCurrentDockedStation, Is.True);
    Assert.That(dockedOptions[0].CanDispatch, Is.False);
    Assert.That(dockedOptions[0].SummaryLabel, Does.Contain("Current Station"));
    Assert.That(RailUIPanelLogic.CanResumeStoppedRoute(car), Is.False);

    // Dispatch A -> C and stop at 400m on AB.
    Assert.That(sim.DispatchCarToStation("car1", "C", t0, false, 10f, 2f, in fuel, out _, out _), Is.True);
    var tStop = t0 + TimeSpan.FromSeconds(car!.ExitingDurationSeconds + 38.8f).Ticks;
    Assert.That(sim.StopCar("car1", tStop), Is.True);

    Assert.That(RailUIPanelLogic.CanResumeStoppedRoute(car), Is.True);
    Assert.That(RailUIPanelLogic.FormatResumeRouteLabel(car, sim.Graph), Is.EqualTo("Resume Route (Station C)"));

    // Mid-line: A is now a dispatchable Return option with 400m distance!
    var midOptions = RailUIPanelLogic.BuildVehicleDestinationOptions(sim, car, tStop, 10f, 2f);
    Assert.That(midOptions.Count, Is.EqualTo(3));
    var optA = midOptions.Find(o => o.StationId == "A");
    Assert.That(optA.CanDispatch, Is.True);
    Assert.That(optA.IsReturnMidLine, Is.True);
    Assert.That(optA.DistanceMeters, Is.EqualTo(400f).Within(0.05f));
    Assert.That(optA.SummaryLabel, Does.Contain("Return"));

    var optB = midOptions.Find(o => o.StationId == "B");
    Assert.That(optB.CanDispatch, Is.True);
    Assert.That(optB.DistanceMeters, Is.EqualTo(600f).Within(0.05f));

    var optC = midOptions.Find(o => o.StationId == "C");
    Assert.That(optC.CanDispatch, Is.True);
    Assert.That(optC.DistanceMeters, Is.EqualTo(1600f).Within(0.05f));
  }
}
