using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailNetworkSimulationCoreTests
{
  private RailNetworkSimulationCore _sim = null!;

  [SetUp]
  public void SetUp()
  {
    _sim = new RailNetworkSimulationCore();
    _sim.Graph.MinGuidePolesPerLine = 2;
    _sim.Graph.MaxPoleSpacing = 120f;
    _sim.Graph.SplineSubdivisions = 1;

    var p1 = new Vector3(0f, 0f, 0f);
    var p2 = new Vector3(100f, 0f, 0f);
    var p3 = new Vector3(200f, 0f, 0f);

    _sim.Graph.AddOrUpdateStation(new RailStationData("s1", "Base 1", p1, 0f, "net_1"), out _);
    _sim.Graph.AddOrUpdateStation(new RailStationData("s2", "Base 2", p2, 0f, "net_2"), out _);
    _sim.Graph.AddOrUpdateStation(new RailStationData("s3", "Base 3", p3, 0f, ""), out _);

    _sim.Graph.AddOrUpdateLine("l12", "s1", "s2", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _);
    _sim.Graph.AddOrUpdateLine("l23", "s2", "s3", new[] { new Vector3(133f, 0f, 0f), new Vector3(166f, 0f, 0f) }, out _, out _);
  }

  [Test]
  public void MultiHopAutoDispatch_CompletesAllLegsWithDwellAndStationCharging()
  {
    var fuelCfg = RailFuelConfig.Default;
    var car = new RailCarState
    {
      CarId = "car1",
      CurrentStationId = "s1",
      OnboardEitr = 0f,
      OnboardEitrCapacity = 200f,
      LocalWoodCapacity = 100f,
      Status = RailCarStatus.Docked
    };

    Assert.That(_sim.RegisterOrUpdateCar(car), Is.True);
    Assert.That(_sim.RegisterOrUpdateCar(null!), Is.False);

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    // Auto dispatch fails before Eitr charging
    Assert.That(_sim.DispatchCarToStation("car1", "s3", t0, isAutoDispatch: true, 10f, 5f, in fuelCfg, out _, out var err), Is.False);
    Assert.That(err, Does.Contain("Eitr"));

    // Charge docked car from Base 1's Eitr power network
    var networkEnergy = 100f;
    _sim.ServerStep(
      t0,
      deltaSeconds: 2f,
      defaultSpeed: 10f,
      dwellSeconds: 5f,
      in fuelCfg,
      getAvailableStationEnergy: netId => netId == "net_1" ? networkEnergy : 0f,
      consumeStationEnergy: (_, drawn) => networkEnergy -= drawn);

    Assert.That(car.OnboardEitr, Is.EqualTo(50f).Within(0.01f));
    Assert.That(networkEnergy, Is.EqualTo(50f).Within(0.01f));

    // Now auto-dispatch Base 1 -> Base 3 (200m needs 20 Eitr)
    Assert.That(_sim.DispatchCarToStation("car1", "s3", t0, isAutoDispatch: true, 10f, 5f, in fuelCfg, out var itinerary, out _), Is.True);
    Assert.That(itinerary.Legs.Count, Is.EqualTo(2));
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

    // Passing snapshot includes active car
    var snapshots = _sim.BuildActivePassingSnapshots(t0 + TimeSpan.FromSeconds(5).Ticks);
    Assert.That(snapshots.Count, Is.EqualTo(1));
    Assert.That(snapshots[0].ProgressDistance, Is.EqualTo(50f).Within(0.1f));

    // Arrive at Base 2 at t0 + 10s -> enters Docked dwell
    var t10 = t0 + TimeSpan.FromSeconds(10).Ticks;
    Assert.That(_sim.ServerStep(t10, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo("s2"));
    Assert.That(car.OnboardEitr, Is.EqualTo(40f).Within(0.1f));

    // After 5s dwell (t15) -> automatically departs Base 2 -> Base 3
    var t15 = t0 + TimeSpan.FromSeconds(15).Ticks;
    Assert.That(_sim.ServerStep(t15, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(car.ActiveLineId, Is.EqualTo("l23"));

    // Arrive at Base 3 at t25 -> docked and itinerary cleared
    var t25 = t0 + TimeSpan.FromSeconds(25).Ticks;
    Assert.That(_sim.ServerStep(t25, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo("s3"));
    Assert.That(car.ItineraryStationIds, Is.Empty);
    Assert.That(car.OnboardEitr, Is.EqualTo(30f).Within(0.1f));
  }

  [Test]
  public void StopResumeContinueAndOutOfFuel_HandleAllTransitions()
  {
    var fuelCfg = RailFuelConfig.Default;
    var car = new RailCarState
    {
      CarId = "car_local",
      CurrentStationId = "s1",
      LocalWoodFuel = 20f,
      LocalWoodCapacity = 100f,
      Status = RailCarStatus.Docked
    };
    _sim.RegisterOrUpdateCar(car);

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    // Continue from docked starts local trip to next connected station
    Assert.That(_sim.ContinueToNextStation("car_local", t0, 10f, 5f, in fuelCfg, out _), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(_sim.ContinueToNextStation("car_local", t0, 10f, 5f, in fuelCfg, out _), Is.False); // already moving

    // Stop mid-line at t4
    var t4 = t0 + TimeSpan.FromSeconds(4).Ticks;
    Assert.That(_sim.StopCar("car_local", t4), Is.True);
    Assert.That(_sim.StopCar("car_local", t4), Is.False); // already stopped
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));

    // Continue resumes from stopped
    var t6 = t0 + TimeSpan.FromSeconds(6).Ticks;
    Assert.That(_sim.ContinueToNextStation("car_local", t6, 10f, 5f, in fuelCfg, out _), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

    // Simulate fuel exhaustion mid-trip
    car.LocalWoodFuel = 0f;
    var t8 = t6 + TimeSpan.FromSeconds(2).Ticks;
    Assert.That(_sim.ServerStep(t8, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.OutOfFuel));

    // Resume fails while out of fuel, succeeds after refueling
    Assert.That(_sim.ResumeCar("car_local", t8, in fuelCfg, out _), Is.False);
    car.LocalWoodFuel = 50f;
    Assert.That(_sim.ResumeCar("car_local", t8, in fuelCfg, out _), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
  }

  [Test]
  public void SnapshotExportImportAndErrorPaths_WorkCleanly()
  {
    var fuelCfg = RailFuelConfig.Default;
    var car = new RailCarState { CarId = "c1", CurrentStationId = "s1", OnboardEitr = 100f };
    _sim.RegisterOrUpdateCar(car);

    var snap = _sim.ExportSnapshot();
    Assert.That(snap.Stations.Count, Is.EqualTo(3));
    Assert.That(snap.Lines.Count, Is.EqualTo(2));
    Assert.That(snap.Cars.Count, Is.EqualTo(1));

    var copy = new RailNetworkSimulationCore();
    copy.Graph.MinGuidePolesPerLine = 2;
    copy.Graph.MaxPoleSpacing = 120f;
    copy.ImportSnapshot(snap);
    copy.ImportSnapshot(null);

    Assert.That(copy.Graph.Stations.Count, Is.EqualTo(3));
    Assert.That(copy.Graph.Lines.Count, Is.EqualTo(2));
    Assert.That(copy.TryGetCar("c1", out var restored), Is.True);
    Assert.That(restored!.OnboardEitr, Is.EqualTo(100f));

    // Error / guard checks
    Assert.That(copy.TryGetCar("", out _), Is.False);
    Assert.That(copy.RemoveCar("c1"), Is.True);
    Assert.That(copy.RemoveCar("c1"), Is.False);
    Assert.That(copy.StopCar("missing", 0), Is.False);
    Assert.That(copy.ResumeCar("missing", 0, in fuelCfg, out _), Is.False);
    Assert.That(copy.ContinueToNextStation("missing", 0, 10f, 5f, in fuelCfg, out _), Is.False);
    Assert.That(copy.DispatchCarToStation("missing", "s2", 0, false, 10f, 5f, in fuelCfg, out _, out _), Is.False);

    var isolated = new RailStationData("iso", "Isolated", new Vector3(500f, 0f, 0f));
    copy.Graph.AddOrUpdateStation(isolated, out _);
    var isoCar = new RailCarState { CarId = "c_iso", CurrentStationId = "iso" };
    copy.RegisterOrUpdateCar(isoCar);
    Assert.That(copy.ContinueToNextStation("c_iso", 0, 10f, 5f, in fuelCfg, out _), Is.False);
    Assert.That(copy.DispatchCarToStation("c_iso", "iso", 0, false, 10f, 5f, in fuelCfg, out _, out _), Is.False);
    Assert.That(copy.ResumeCar("c_iso", 0, in fuelCfg, out _), Is.False);

    isoCar.CurrentStationId = "";
    Assert.That(copy.DispatchCarToStation("c_iso", "s1", 0, false, 10f, 5f, in fuelCfg, out _, out _), Is.False);

    copy.Clear();
    Assert.That(copy.Cars, Is.Empty);
  }
}
