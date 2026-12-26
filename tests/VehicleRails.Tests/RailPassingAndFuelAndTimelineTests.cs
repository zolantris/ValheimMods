using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailPassingAndFuelAndTimelineTests
{
  [Test]
  public void PassingResolver_RaisesOnlyForwardCarDeterministicallyWhenOncoming()
  {
    var forwardCar = new RailCarPassingSnapshot
    {
      CarId = "car_fwd",
      LineId = "line_1",
      Direction = RailTravelDirection.Forward,
      ProgressDistance = 50f,
      LineLength = 100f,
      CarBoundsHeight = 4f,
      IsActiveOnLine = true
    };

    var reverseCar = new RailCarPassingSnapshot
    {
      CarId = "car_rev",
      LineId = "line_1",
      Direction = RailTravelDirection.Reverse,
      ProgressDistance = 50f, // canonical progress = 100 - 50 = 50 (exact crossing point)
      LineLength = 100f,
      CarBoundsHeight = 6f,
      IsActiveOnLine = true
    };

    var allCars = new List<RailCarPassingSnapshot> { forwardCar, reverseCar };

    var fwdOffset = RailPassingResolver.ComputeVerticalOffset(in forwardCar, allCars, encounterDistance: 40f, clearancePadding: 2f);
    var revOffset = RailPassingResolver.ComputeVerticalOffset(in reverseCar, allCars, encounterDistance: 40f, clearancePadding: 2f);

    // At exact crossing point, Forward car elevates by max(4, 6) + 2 = 8m; Reverse stays at 0m.
    Assert.That(fwdOffset, Is.EqualTo(8f).Within(0.001f));
    Assert.That(revOffset, Is.EqualTo(0f));

    // Halfway into encounter window (separation = 20m of 40m -> t = 0.5 -> smoothstep = 0.5 -> 4m)
    reverseCar.ProgressDistance = 30f; // canonical = 70, separation = 20
    allCars[1] = reverseCar;
    var midOffset = RailPassingResolver.ComputeVerticalOffset(in forwardCar, allCars, encounterDistance: 40f, clearancePadding: 2f);
    Assert.That(midOffset, Is.EqualTo(4f).Within(0.001f));

    // Outside encounter window -> 0m
    reverseCar.ProgressDistance = 5f; // canonical = 95, separation = 45 >= 40
    allCars[1] = reverseCar;
    Assert.That(RailPassingResolver.ComputeVerticalOffset(in forwardCar, allCars, 40f, 2f), Is.EqualTo(0f));

    // Same direction, different line, inactive, or empty -> 0m
    var sameDir = forwardCar;
    sameDir.CarId = "car_fwd2";
    var otherLine = reverseCar;
    otherLine.CarId = "car_other";
    otherLine.LineId = "line_2";
    otherLine.ProgressDistance = 50f;
    var inactive = reverseCar;
    inactive.CarId = "car_inactive";
    inactive.IsActiveOnLine = false;
    Assert.That(RailPassingResolver.ComputeVerticalOffset(in forwardCar, new[] { sameDir, otherLine, inactive }, 40f, 2f), Is.EqualTo(0f));
    Assert.That(RailPassingResolver.ComputeVerticalOffset(in inactive, allCars, 40f, 2f), Is.EqualTo(0f));
    Assert.That(RailPassingResolver.ComputeVerticalOffset(in forwardCar, null, 40f, 2f), Is.EqualTo(0f));
  }

  [Test]
  public void PowerAndFuelModel_EnforcesEitrForAutoAndAllowsWoodForLocal()
  {
    var config = RailFuelConfig.Default;
    var car = new RailCarState
    {
      LocalWoodCapacity = 100f,
      OnboardEitrCapacity = 200f
    };

    // Add wood fuel (all Valheim wood types + unknown non-wood rejected)
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier("Wood"), Is.EqualTo(1.0f));
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier("RoundLog"), Is.EqualTo(1.25f));
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier("FineWood"), Is.EqualTo(1.5f));
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier("Coal"), Is.EqualTo(2.0f));
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier("YggdrasilWood"), Is.EqualTo(2.5f));
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier("Blackwood"), Is.EqualTo(3.0f));
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier("ModdedOakWood"), Is.EqualTo(1.0f));
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier("Stone"), Is.EqualTo(0f));
    Assert.That(RailPowerAndFuelModel.GetWoodItemFuelMultiplier(""), Is.EqualTo(0f));

    var added = RailPowerAndFuelModel.AddWoodFuel(car, "Wood", 5, config.BaseWoodItemFuelValue);
    Assert.That(added, Is.EqualTo(50f));
    Assert.That(RailPowerAndFuelModel.AddWoodFuel(car, "Stone", 5, 10f), Is.EqualTo(0f));
    Assert.That(RailPowerAndFuelModel.AddWoodFuel(null!, "Wood", 1, 10f), Is.EqualTo(0f));

    // Local travel (100m needs 5 wood fuel) succeeds with wood alone
    Assert.That(RailPowerAndFuelModel.CanStartTrip(car, 100f, isAutoDispatch: false, in config, out _), Is.True);

    // Automated dispatch requires Eitr (100m needs 10 Eitr) -> fails when Eitr is 0
    Assert.That(RailPowerAndFuelModel.CanStartTrip(car, 100f, isAutoDispatch: true, in config, out var failMsg), Is.False);
    Assert.That(failMsg, Does.Contain("Eitr"));

    // Rail cars default to 0 built-in Eitr capacity (station-powered); explicit capacity still supports ChargeFromStation
    Assert.That(new RailCarState().OnboardEitrCapacity, Is.EqualTo(0f));
    car.OnboardEitrCapacity = 50f;
    Assert.That(config.StationChargeRatePerSecond, Is.EqualTo(5f));
    var drawn = RailPowerAndFuelModel.ChargeFromStation(car, availableStationEnergy: 100f, deltaSeconds: 10f, in config);
    Assert.That(drawn, Is.EqualTo(50f)); // 5/s * 10s
    Assert.That(car.OnboardEitr, Is.EqualTo(50f));

    // Now automated dispatch succeeds and consumes Eitr
    Assert.That(RailPowerAndFuelModel.CanStartTrip(car, 100f, isAutoDispatch: true, in config, out _), Is.True);
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(car, 100f, isAutoDispatch: true, in config), Is.True);
    Assert.That(car.OnboardEitr, Is.EqualTo(40f).Within(0.01f));

    // Local travel consumes wood first, then falls back to Eitr
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(car, 100f, isAutoDispatch: false, in config), Is.True);
    Assert.That(car.LocalWoodFuel, Is.EqualTo(45f).Within(0.01f));

    car.LocalWoodFuel = 0f;
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(car, 100f, isAutoDispatch: false, in config), Is.True);
    Assert.That(car.OnboardEitr, Is.EqualTo(30f).Within(0.01f));

    // Exhausting both returns false
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(car, 1000f, isAutoDispatch: false, in config), Is.False);
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(car, 1000f, isAutoDispatch: true, in config), Is.False);

    // Config override bypasses fuel & Eitr requirements
    var noFuelConfig = config;
    noFuelConfig.RequireFuel = false;
    Assert.That(RailPowerAndFuelModel.CanStartTrip(car, 5000f, isAutoDispatch: true, in noFuelConfig, out _), Is.True);
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(car, 5000f, isAutoDispatch: true, in noFuelConfig), Is.True);

    // Edge cases
    Assert.That(RailPowerAndFuelModel.CanStartTrip(null!, 100f, false, in config, out _), Is.False);
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(null!, 10f, false, in config), Is.False);
    Assert.That(RailPowerAndFuelModel.ChargeFromStation(car, 0f, 1f, in config), Is.EqualTo(0f));
    Assert.That(RailPowerAndFuelModel.ChargeFromStation(car, 100f, 0f, in config), Is.EqualTo(0f));
    Assert.That(RailPowerAndFuelModel.ChargeFromStation(car, 100f, float.NaN, in config), Is.EqualTo(0f));
    var zeroRateConfig = config;
    zeroRateConfig.StationChargeRatePerSecond = 0f;
    Assert.That(RailPowerAndFuelModel.ChargeFromStation(car, 100f, 1f, in zeroRateConfig), Is.EqualTo(0f));
    var budget = 5f;
    Assert.That(RailPowerAndFuelModel.ChargeFromStationWithBudget(null!, 100f, ref budget), Is.EqualTo(0f));
    car.OnboardEitr = car.OnboardEitrCapacity;
    Assert.That(RailPowerAndFuelModel.ChargeFromStation(car, 100f, 1f, in config), Is.EqualTo(0f));
    car.LocalWoodFuel = car.LocalWoodCapacity;
    Assert.That(RailPowerAndFuelModel.AddWoodFuel(car, "Wood", 1, 10f), Is.EqualTo(0f));
    car.LocalWoodFuel = 0f;
    car.OnboardEitr = 0f;
    Assert.That(RailPowerAndFuelModel.CanStartTrip(car, 100f, false, in config, out var lowFuelMsg), Is.False);
    Assert.That(lowFuelMsg, Does.Contain("Insufficient fuel"));
  }

  [Test]
  public void ConsumeForDistance_DoesNotStallOnFinalTicksWhenTripPassedStartTolerance()
  {
    var config = RailFuelConfig.Default;
    var distance = 100f;
    var exactEitr = RailPowerAndFuelModel.CalculateRequiredEitr(distance, in config);

    var car = new RailCarState
    {
      OnboardEitrCapacity = 50f,
      OnboardEitr = exactEitr - 0.00005f
    };

    Assert.That(RailPowerAndFuelModel.CanStartTrip(car, distance, isAutoDispatch: true, in config, out _), Is.True);

    // Simulate 1000 incremental ticks across the full leg; float rounding must not trigger OutOfFuel on arrival.
    const int steps = 1000;
    var stepDistance = distance / steps;
    for (var i = 0; i < steps; i++)
    {
      Assert.That(
        RailPowerAndFuelModel.ConsumeForDistance(car, stepDistance, isAutoDispatch: true, in config),
        Is.True,
        $"Expected trip to have enough fuel at step {i}/{steps}.");
    }

    Assert.That(car.OnboardEitr, Is.EqualTo(0f));
    // Once empty, further travel must fail.
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(car, 0.001f, isAutoDispatch: true, in config), Is.False);

    // Same guarantee for manual wood fuel mode.
    var exactWood = RailPowerAndFuelModel.CalculateRequiredWood(distance, in config);
    car.LocalWoodFuel = exactWood - 0.00005f;
    car.OnboardEitr = 0f;
    Assert.That(RailPowerAndFuelModel.CanStartTrip(car, distance, isAutoDispatch: false, in config, out _), Is.True);
    for (var i = 0; i < steps; i++)
    {
      Assert.That(
        RailPowerAndFuelModel.ConsumeForDistance(car, stepDistance, isAutoDispatch: false, in config),
        Is.True,
        $"Expected manual wood trip to have enough fuel at step {i}/{steps}.");
    }

    Assert.That(car.LocalWoodFuel, Is.EqualTo(0f));
    Assert.That(RailPowerAndFuelModel.ConsumeForDistance(car, 0.001f, isAutoDispatch: false, in config), Is.False);
  }

  [Test]
  public void MotionTimeline_ComputesProgressPauseResumeAndArrivalDeterministically()
  {
    var car = new RailCarState();
    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    RailMotionTimeline.StartLeg(car, "line_1", RailTravelDirection.Forward, lineLength: 100f, speed: 10f, startTicks: t0, isAutoDispatch: true);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

    // After 4 seconds at 10 m/s -> 40m
    var t4 = t0 + TimeSpan.FromSeconds(4).Ticks;
    var dist4 = RailMotionTimeline.ComputeProgressDistance(car, t4, out var arrived4);
    Assert.That(dist4, Is.EqualTo(40f).Within(0.01f));
    Assert.That(arrived4, Is.False);

    // Pause at t4, wait 10 seconds -> still at 40m
    RailMotionTimeline.PauseAtCurrentTime(car, t4);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
    var t14 = t0 + TimeSpan.FromSeconds(14).Ticks;
    var distPaused = RailMotionTimeline.ComputeProgressDistance(car, t14, out var arrivedPaused);
    Assert.That(distPaused, Is.EqualTo(40f).Within(0.01f));
    Assert.That(arrivedPaused, Is.False);

    // Resume at t14, advance 6 seconds -> arrives at 100m
    RailMotionTimeline.ResumeAtCurrentTime(car, t14);
    var t20 = t14 + TimeSpan.FromSeconds(6).Ticks;
    var distArrived = RailMotionTimeline.ComputeProgressDistance(car, t20, out var arrived);
    Assert.That(distArrived, Is.EqualTo(100f).Within(0.01f));
    Assert.That(arrived, Is.True);

    // Null & zero-speed / zero-length guards
    Assert.That(RailMotionTimeline.ComputeProgressDistance(null!, t0, out _), Is.EqualTo(0f));
    car.Speed = 0f;
    Assert.That(RailMotionTimeline.ComputeProgressDistance(car, t20, out _), Is.EqualTo(40f).Within(0.01f));
    RailMotionTimeline.PauseAtCurrentTime(null!, t0);
    RailMotionTimeline.ResumeAtCurrentTime(null!, t0);
    RailMotionTimeline.StartLeg(null!, "l", RailTravelDirection.Forward, 10f, 5f, t0, false);
  }

  [Test]
  public void CanSummonCarToStation_OnlyAllowsNonMovingCarAtDifferentStation()
  {
    var car = new RailCarState
    {
      CarId = "car_1",
      CurrentStationId = "st_a",
      Status = RailCarStatus.Docked
    };

    // Already at station -> false (no Eitr summon option)
    Assert.That(RailMotionTimeline.CanSummonCarToStation(car, "st_a"), Is.False);
    // At a different station and docked -> true
    Assert.That(RailMotionTimeline.CanSummonCarToStation(car, "st_b"), Is.True);

    // Moving -> false (show ETA instead of summon)
    car.Status = RailCarStatus.Moving;
    Assert.That(RailMotionTimeline.CanSummonCarToStation(car, "st_b"), Is.False);

    // Stopped at another station -> true
    car.Status = RailCarStatus.Stopped;
    Assert.That(RailMotionTimeline.CanSummonCarToStation(car, "st_b"), Is.True);

    // Null / empty guards
    Assert.That(RailMotionTimeline.CanSummonCarToStation(null, "st_b"), Is.False);
    Assert.That(RailMotionTimeline.CanSummonCarToStation(car, ""), Is.False);
    car.CurrentStationId = string.Empty;
    Assert.That(RailMotionTimeline.CanSummonCarToStation(car, "st_b"), Is.False);
  }

  [Test]
  public void ComputeRemainingEta_CalculatesSingleAndMultiLegTripWithDwell()
  {
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 2, MaxPoleSpacing = 120f };
    graph.AddOrUpdateStation(new VehicleStationData("st_a", "Station A", Vector3.zero), out _);
    graph.AddOrUpdateStation(new VehicleStationData("st_b", "Station B", new Vector3(100f, 0f, 0f)), out _);
    graph.AddOrUpdateStation(new VehicleStationData("st_c", "Station C", new Vector3(200f, 0f, 0f)), out _);
    graph.AddOrUpdateLine("line_ab", "st_a", "st_b", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _);
    graph.AddOrUpdateLine("line_bc", "st_b", "st_c", new[] { new Vector3(133f, 0f, 0f), new Vector3(166f, 0f, 0f) }, out _, out _);

    var car = new RailCarState
    {
      CarId = "car_eta",
      CurrentStationId = "st_a",
      ItineraryStationIds = new List<string> { "st_a", "st_b", "st_c" },
      CurrentLegIndex = 0
    };

    Assert.That(RailMotionTimeline.GetDestinationStationId(car), Is.EqualTo("st_c"));
    Assert.That(RailMotionTimeline.GetDestinationStationId(null), Is.EqualTo(string.Empty));
    Assert.That(RailMotionTimeline.GetDestinationStationId(new RailCarState()), Is.EqualTo(string.Empty));

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    // Not moving -> 0s
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(car, t0), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeRemainingTripSeconds(car, graph, t0, 5f), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(null, t0), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeRemainingTripSeconds(null, graph, t0, 5f), Is.EqualTo(0f));

    // Start 100m leg at 10 m/s -> 10s total for leg 1
    RailMotionTimeline.StartLeg(car, "line_ab", RailTravelDirection.Forward, 100f, 10f, t0, isAutoDispatch: true);
    var t4 = t0 + TimeSpan.FromSeconds(4).Ticks;

    // 6s left on leg 1
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(car, t4), Is.EqualTo(6f).Within(0.05f));
    // With null graph -> returns current leg remaining only
    Assert.That(RailMotionTimeline.ComputeRemainingTripSeconds(car, null, t4, 5f), Is.EqualTo(6f).Within(0.05f));
    // With graph + 5s dwell + ~10s for leg 2 (100m at 10 m/s) -> ~21s
    var totalEta = RailMotionTimeline.ComputeRemainingTripSeconds(car, graph, t4, dwellSeconds: 5f);
    Assert.That(totalEta, Is.EqualTo(21f).Within(0.5f));

    // Past arrival -> 0s for current leg
    var t12 = t0 + TimeSpan.FromSeconds(12).Ticks;
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(car, t12), Is.EqualTo(0f));

    // Zero speed guard
    car.Speed = 0f;
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(car, t4), Is.EqualTo(0f));
  }

  [Test]
  public void FormatEta_FormatsSecondsMinutesAndEdgeCases()
  {
    Assert.That(RailMotionTimeline.FormatEta(0f), Is.EqualTo("Arriving"));
    Assert.That(RailMotionTimeline.FormatEta(-5f), Is.EqualTo("Arriving"));
    Assert.That(RailMotionTimeline.FormatEta(float.NaN), Is.EqualTo("Arriving"));
    Assert.That(RailMotionTimeline.FormatEta(float.PositiveInfinity), Is.EqualTo("Arriving"));
    Assert.That(RailMotionTimeline.FormatEta(0.2f), Is.EqualTo("1s"));
    Assert.That(RailMotionTimeline.FormatEta(12.3f), Is.EqualTo("13s"));
    Assert.That(RailMotionTimeline.FormatEta(60f), Is.EqualTo("1m"));
    Assert.That(RailMotionTimeline.FormatEta(75f), Is.EqualTo("1m 15s"));
    Assert.That(RailMotionTimeline.FormatEta(125f), Is.EqualTo("2m 05s"));
  }

  [Test]
  public void ComputeEtaToStationSeconds_IncludesLiveRemainingTimePlusReturnRoute()
  {
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 2, MaxPoleSpacing = 120f };
    graph.AddOrUpdateStation(new VehicleStationData("st_a", "Station A", Vector3.zero), out _);
    graph.AddOrUpdateStation(new VehicleStationData("st_b", "Station B", new Vector3(100f, 0f, 0f)), out _);
    graph.AddOrUpdateStation(new VehicleStationData("st_c", "Station C", new Vector3(200f, 0f, 0f)), out _);
    graph.AddOrUpdateLine("line_ab", "st_a", "st_b", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _);
    graph.AddOrUpdateLine("line_bc", "st_b", "st_c", new[] { new Vector3(133f, 0f, 0f), new Vector3(166f, 0f, 0f) }, out _, out _);

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    var car = new RailCarState
    {
      CarId = "car_return",
      CurrentStationId = "st_a",
      ItineraryStationIds = new List<string> { "st_a", "st_b" },
      CurrentLegIndex = 0
    };

    // Null / empty guards
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(null, "st_a", graph, t0, 10f, 5f), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "", graph, t0, 10f, 5f), Is.EqualTo(0f));

    // Docked at st_a: ETA to st_a is 0, ETA to st_b is ~10s, null graph -> 0
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "st_a", graph, t0, 10f, 5f), Is.EqualTo(0f));
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "st_b", graph, t0, 10f, 5f), Is.EqualTo(10f).Within(0.5f));
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "st_b", null, t0, 10f, 5f), Is.EqualTo(0f));

    // Start moving A -> B (100m at 10 m/s = 10s). After 4s, 6s left to reach B.
    RailMotionTimeline.StartLeg(car, "line_ab", RailTravelDirection.Forward, 100f, 10f, t0, isAutoDispatch: true);
    var t4 = t0 + TimeSpan.FromSeconds(4).Ticks;

    // ETA to B (its destination) = 6s
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "st_b", graph, t4, 10f, 5f), Is.EqualTo(6f).Within(0.1f));

    // ETA to A (return from B -> A) = 6s remaining + 5s dwell + 10s (B -> A) = 21s
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "st_a", graph, t4, 10f, 5f), Is.EqualTo(21f).Within(0.5f));

    // ETA to C (continue from B -> C) = 6s remaining + 5s dwell + 10s (B -> C) = 21s
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "st_c", graph, t4, 10f, 5f), Is.EqualTo(21f).Within(0.5f));

    // After another 2s (t6), ETA to A decreases live by 2s (to 19s)
    var t6 = t0 + TimeSpan.FromSeconds(6).Ticks;
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "st_a", graph, t6, 10f, 5f), Is.EqualTo(19f).Within(0.5f));

    // Null graph while moving -> falls back to remainingToDest
    Assert.That(RailMotionTimeline.ComputeEtaToStationSeconds(car, "st_a", null, t4, 0f, 5f), Is.EqualTo(6f).Within(0.1f));
  }

  [Test]
  public void DispatchCarToStation_RefusesSameStationAndDuplicateInFlightDispatchWithoutBillingEitr()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 2;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st_a", "Station A", Vector3.zero, powerNetworkId: "pwr_1"), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st_b", "Station B", new Vector3(100f, 0f, 0f)), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "st_a", "st_b", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _);

    var car = sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car_1",
      Name = "Car 1",
      CurrentStationId = "st_a",
      Status = RailCarStatus.Docked,
      OnboardEitr = 0f,
      OnboardEitrCapacity = 500f
    });

    var fuelCfg = RailFuelConfig.Default;

    var stationEitr = 500f;
    var consumeCalls = 0;
    float GetEnergy(string _) => stationEitr;
    void ConsumeEnergy(string _, float amt)
    {
      consumeCalls++;
      stationEitr -= amt;
    }

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    // 1. Sending to same station while already docked there -> refused, 0 Eitr billed
    var sameOk = sim.DispatchCarToStation("car_1", "st_a", t0, true, 10f, 5f, in fuelCfg, out _, out var sameErr, GetEnergy, ConsumeEnergy);
    Assert.That(sameOk, Is.False);
    Assert.That(sameErr, Does.Contain("already at the destination"));
    Assert.That(consumeCalls, Is.EqualTo(0));
    Assert.That(stationEitr, Is.EqualTo(500f));

    // 2. Valid dispatch A -> B bills Eitr once
    var firstOk = sim.DispatchCarToStation("car_1", "st_b", t0, true, 10f, 5f, in fuelCfg, out _, out _, GetEnergy, ConsumeEnergy);
    Assert.That(firstOk, Is.True);
    Assert.That(consumeCalls, Is.EqualTo(1));
    var eitrAfterFirst = stationEitr;

    // 3. Duplicate dispatch to B while already en route to B -> refused, no additional Eitr billed
    var dupOk = sim.DispatchCarToStation("car_1", "st_b", t0 + TimeSpan.FromSeconds(2).Ticks, true, 10f, 5f, in fuelCfg, out _, out var dupErr, GetEnergy, ConsumeEnergy);
    Assert.That(dupOk, Is.False);
    Assert.That(dupErr, Does.Contain("already en route"));
    Assert.That(consumeCalls, Is.EqualTo(1));
    Assert.That(stationEitr, Is.EqualTo(eitrAfterFirst));
  }
}
