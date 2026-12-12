using System;
using System.Collections.Generic;
using NUnit.Framework;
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

    // Charge onboard Eitr capacitor from powered station
    var drawn = RailPowerAndFuelModel.ChargeFromStation(car, availableStationEnergy: 100f, deltaSeconds: 2f, in config);
    Assert.That(drawn, Is.EqualTo(50f)); // 25/s * 2s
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
}
