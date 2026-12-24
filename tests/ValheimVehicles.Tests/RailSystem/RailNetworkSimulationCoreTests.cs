using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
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
    _sim.Graph.MinPylonTowersPerLine = 2;
    _sim.Graph.MaxPoleSpacing = 120f;
    _sim.Graph.SplineSubdivisions = 1;

    var p1 = new Vector3(0f, 0f, 0f);
    var p2 = new Vector3(100f, 0f, 0f);
    var p3 = new Vector3(200f, 0f, 0f);

    _sim.Graph.AddOrUpdateStation(new VehicleStationData("s1", "Base 1", p1, 0f, "net_1", "default", Vector3.zero), out _);
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("s2", "Base 2", p2, 0f, "net_2", "default", Vector3.zero), out _);
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("s3", "Base 3", p3, 0f, "", "default", Vector3.zero), out _);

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

    // Auto dispatch fails before Eitr charging when no network energy provider is available
    Assert.That(_sim.DispatchCarToStation("car1", "s3", t0, isAutoDispatch: true, 10f, 5f, in fuelCfg, out _, out var err), Is.False);
    Assert.That(err, Does.Contain("Eitr"));

    // Summoning an unpowered car at unpowered s3 directly to powered base s1 draws Eitr from s1's network!
    var remoteCar = new RailCarState { CarId = "remote_car", CurrentStationId = "s3", OnboardEitr = 0f, OnboardEitrCapacity = 200f };
    _sim.RegisterOrUpdateCar(remoteCar);
    var baseEnergy = 100f;
    Assert.That(_sim.DispatchCarToStation(
      "remote_car", "s1", t0, isAutoDispatch: true, 10f, 5f, in fuelCfg, out _, out _,
      getAvailableStationEnergy: netId => netId == "net_1" ? baseEnergy : 0f,
      consumeStationEnergy: (_, drawn) => baseEnergy -= drawn), Is.True);
    Assert.That(baseEnergy, Is.LessThan(100f));
    _sim.RemoveCar("remote_car");

    // Docked rail cars do NOT drain station Eitr while idle; Eitr stays in the station for building/trips
    var networkEnergy = 100f;
    _sim.ServerStep(
      t0,
      deltaSeconds: 10f,
      defaultSpeed: 10f,
      dwellSeconds: 5f,
      in fuelCfg,
      getAvailableStationEnergy: netId => netId == "net_1" ? networkEnergy : 0f,
      consumeStationEnergy: (_, drawn) => networkEnergy -= drawn);

    Assert.That(car.OnboardEitr, Is.EqualTo(0f).Within(0.01f));
    Assert.That(networkEnergy, Is.EqualTo(100f).Within(0.01f));

    // Auto-dispatch Base 1 -> Base 3 (200m needs 20 Eitr) draws directly from Base 1's station storage
    Assert.That(_sim.DispatchCarToStation(
      "car1", "s3", t0, isAutoDispatch: true, 10f, 5f, in fuelCfg, out var itinerary, out _,
      getAvailableStationEnergy: netId => netId == "net_1" ? networkEnergy : 0f,
      consumeStationEnergy: (_, drawn) => networkEnergy -= drawn), Is.True);
    Assert.That(networkEnergy, Is.EqualTo(80f).Within(0.01f));
    Assert.That(itinerary.Legs.Count, Is.EqualTo(2));
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));

    // Passing snapshot includes active car (50m along leg after ExitingDock + 3.8s moving)
    var tMid = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 3.8f).Ticks;
    var snapshots = _sim.BuildActivePassingSnapshots(tMid);
    Assert.That(snapshots.Count, Is.EqualTo(1));
    Assert.That(snapshots[0].ProgressDistance, Is.EqualTo(50f).Within(0.2f));

    // Arrive at Base 2 -> enters EnteringDock (ETA = 0s on time), then Docked dwell (10 Eitr left for second leg)
    var t10 = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 10f).Ticks;
    Assert.That(_sim.ServerStep(t10, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo("s2"));
    Assert.That(car.OnboardEitr, Is.EqualTo(10f).Within(0.1f));
    var tDocked2 = t10 + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks;
    Assert.That(_sim.ServerStep(tDocked2, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));

    // After 5s dwell -> automatically departs Base 2 -> Base 3 (starts in ExitingDock)
    var tDepart2 = tDocked2 + TimeSpan.FromSeconds(5).Ticks;
    Assert.That(_sim.ServerStep(tDepart2, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.ActiveLineId, Is.EqualTo("l23"));

    // Arrive at Base 3 -> EnteringDock -> Docked and itinerary cleared
    var tArrive3 = tDepart2 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 10f).Ticks;
    Assert.That(_sim.ServerStep(tArrive3, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo("s3"));
    var tDocked3 = tArrive3 + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks;
    Assert.That(_sim.ServerStep(tDocked3, 1f, 10f, 5f, in fuelCfg), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo("s3"));
    Assert.That(car.ItineraryStationIds, Is.Empty);
    Assert.That(car.OnboardEitr, Is.EqualTo(0f).Within(0.1f));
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

    // Continue from docked starts local trip to next connected station (starts in ExitingDock)
    Assert.That(_sim.ContinueToNextStation("car_local", t0, 10f, 5f, in fuelCfg, out _), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(_sim.ContinueToNextStation("car_local", t0, 10f, 5f, in fuelCfg, out _), Is.False); // already exiting/moving

    // Stop mid-line at t4
    var t4 = t0 + TimeSpan.FromSeconds(4).Ticks;
    Assert.That(_sim.StopCar("car_local", t4), Is.True);
    Assert.That(_sim.StopCar("car_local", t4), Is.False); // already stopped
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));

    // Continue resumes from stopped (smoothly transitions onto spline if stopped mid-exit)
    var t6 = t0 + TimeSpan.FromSeconds(6).Ticks;
    Assert.That(_sim.ContinueToNextStation("car_local", t6, 10f, 5f, in fuelCfg, out _), Is.True);
    if (car.Status == RailCarStatus.Transitioning)
    {
      t6 += TimeSpan.FromSeconds(car.TransitionDurationSeconds + 0.05f).Ticks;
      _sim.ServerStep(t6, 0.1f, 10f, 5f, in fuelCfg);
    }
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
    copy.Graph.MinPylonTowersPerLine = 2;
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

    var isolated = new VehicleStationData("iso", "Isolated", new Vector3(500f, 0f, 0f));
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

  [Test]
  public void StationLineAndPoleRemoval_UnbindsAndResetsAffectedCarsCleanly()
  {
    var fuelCfg = RailFuelConfig.Default;
    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    var carMoving = new RailCarState { CarId = "c_move", CurrentStationId = "s1", OnboardEitr = 100f };
    var carDocked = new RailCarState { CarId = "c_dock", CurrentStationId = "s3", OnboardEitr = 100f };
    _sim.RegisterOrUpdateCar(carMoving);
    _sim.RegisterOrUpdateCar(carDocked);

    // Dispatch c_move on multi-hop s1 -> s2 -> s3
    Assert.That(_sim.DispatchCarToStation("c_move", "s3", t0, true, 10f, 5f, in fuelCfg, out _, out _), Is.True);

    // Removing a pylon tower on l23 drops it below MinPylonTowersPerLine (2) -> deletes l23 and resets c_move (whose itinerary uses l23)
    Assert.That(_sim.RemovePylonTowerAtPosition(new Vector3(133f, 0f, 0f), matchRadius: 2f, t0 + TimeSpan.FromSeconds(2).Ticks), Is.True);
    Assert.That(_sim.Graph.TryGetLine("l23", out _), Is.False);
    Assert.That(carMoving.Status, Is.EqualTo(RailCarStatus.Stopped));
    Assert.That(carMoving.ActiveLineId, Is.Empty);
    Assert.That(carMoving.ItineraryStationIds, Is.Empty);

    // Re-add l23 with 3 poles, remove 1 pole -> still >= 2 poles so line stays and recalculates length
    _sim.Graph.AddOrUpdateLine("l23", "s2", "s3", new[]
    {
      new Vector3(125f, 0f, 0f),
      new Vector3(150f, 0f, 0f),
      new Vector3(175f, 0f, 0f)
    }, out var l23Rebuilt, out _);
    Assert.That(_sim.RemovePylonTowerAtPosition(new Vector3(150f, 0f, 0f), 2f, t0), Is.True);
    Assert.That(l23Rebuilt!.PylonTowers.Count, Is.EqualTo(2));

    // Destroying station s3 removes s3 + l23 and unbinds c_dock
    Assert.That(_sim.RemoveStationAndResetAffectedCars("s3", t0), Is.True);
    Assert.That(_sim.Graph.TryGetStation("s3", out _), Is.False);
    Assert.That(carDocked.Status, Is.EqualTo(RailCarStatus.Stopped));
    Assert.That(carDocked.CurrentStationId, Is.Empty);

    // Guard checks
    Assert.That(_sim.RemoveStationAndResetAffectedCars("", t0), Is.False);
    Assert.That(_sim.RemoveStationAndResetAffectedCars("missing", t0), Is.False);
    Assert.That(_sim.RemoveLineAndResetAffectedCars("", t0), Is.False);
    Assert.That(_sim.RemoveLineAndResetAffectedCars("missing", t0), Is.False);
    Assert.That(_sim.RemovePylonTowerAtPosition(Vector3.zero, 0f, t0), Is.False);
  }

  [Test]
  public void NetworkSubscription_PreventsCrossNetworkHijackingAndUnbindsOnSwitch()
  {
    var fuelCfg = RailFuelConfig.Default;
    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    // Move s2 to a private network "base_alpha"
    Assert.That(_sim.Graph.TryGetStation("s2", out var s2), Is.True);
    s2!.RailNetworkId = "base_alpha";

    var car = new RailCarState { CarId = "c_sec", CurrentStationId = "s1", OnboardEitr = 100f, SubscribedNetworkId = "default" };
    _sim.RegisterOrUpdateCar(car);

    // Cannot dispatch to s2 while subscribed to "default"
    Assert.That(_sim.CanCarAccessStation(car, "s2"), Is.False);
    Assert.That(_sim.DispatchCarToStation("c_sec", "s2", t0, true, 10f, 5f, in fuelCfg, out _, out var err), Is.False);
    Assert.That(err, Does.Contain("different Rail Network"));

    // Subscribing the car controller to "base_alpha" unbinds it from s1 ("default") and allows access to s2
    Assert.That(_sim.SubscribeCarToNetwork("c_sec", "base_alpha", t0), Is.True);
    Assert.That(car.SubscribedNetworkId, Is.EqualTo("base_alpha"));
    Assert.That(car.CurrentStationId, Is.Empty);
    Assert.That(_sim.CanCarAccessStation(car, "s2"), Is.True);

    // Same-network subscribe is a no-op; missing car returns false
    Assert.That(_sim.SubscribeCarToNetwork("c_sec", "base_alpha", t0), Is.True);
    Assert.That(_sim.SubscribeCarToNetwork("missing", "base_alpha", t0), Is.False);
    Assert.That(_sim.CanCarAccessStation(null!, "s2"), Is.False);
    Assert.That(_sim.CanCarAccessStation(car, "missing"), Is.False);
  }

  [Test]
  public void ServerRegisteredPylonTowers_ConnectAcrossLongDistanceAndPreventCrossLineStealing()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 2;
    sim.Graph.MaxPoleSpacing = 100f;

    // 240m water crossing between Base A and Base B, plus a nearby Station C
    sim.Graph.AddOrUpdateStation(new VehicleStationData("a", "Base A", new Vector3(0f, 0f, 0f)), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("b", "Base B", new Vector3(240f, 0f, 0f)), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("c", "Base C", new Vector3(240f, 0f, 10f)), out _);

    Assert.That(sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p1", new Vector3(80f, 0f, 0f))), Is.True);
    Assert.That(sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p2", new Vector3(160f, 0f, 0f))), Is.True);
    Assert.That(sim.RegisterOrUpdatePylonTower(null!), Is.False);

    // Connect A -> B using server-registered poles (works even if poles are unloaded on client!)
    Assert.That(sim.ConnectStationsUsingRegisteredPoles("line_ab", "a", "b", 60f, out var lineAB, out _), Is.True);
    Assert.That(lineAB!.PylonTowers.Count, Is.EqualTo(2));
    Assert.That(sim.PylonTowers["p1"].AssignedLineId, Is.EqualTo("line_ab"));
    Assert.That(sim.PylonTowers["p2"].AssignedLineId, Is.EqualTo("line_ab"));

    // Nearby line A -> C cannot steal poles already designated for line_ab
    Assert.That(sim.ConnectStationsUsingRegisteredPoles("line_ac", "a", "c", 60f, out _, out var stealErr), Is.False);
    Assert.That(stealErr, Does.Contain("At least 2"));

    // Snapshot export/import preserves server-registered pylon towers
    var snap = sim.ExportSnapshot();
    Assert.That(snap.PylonTowers.Count, Is.EqualTo(2));
    var restored = new RailNetworkSimulationCore();
    restored.ImportSnapshot(snap);
    Assert.That(restored.PylonTowers.Count, Is.EqualTo(2));

    // Removing line_ab frees p1 & p2 so another line can claim them
    Assert.That(sim.RemoveLineAndResetAffectedCars("line_ab", 0), Is.True);
    Assert.That(sim.PylonTowers["p1"].AssignedLineId, Is.Empty);
    Assert.That(sim.ConnectStationsUsingRegisteredPoles("line_ac", "a", "c", 60f, out _, out _), Is.True);

    // Friendly route display names, available dropdown options (including unconnected station pairs), and explicit pole route assignment
    Assert.That(RailNetworkGraph.BuildCanonicalLineId("b", "a"), Is.EqualTo("rail_a_b"));
    Assert.That(RailNetworkGraph.BuildCanonicalLineId("a", "b"), Is.EqualTo("rail_a_b"));
    Assert.That(RailNetworkGraph.BuildCanonicalLineId("", "b"), Is.Empty);

    Assert.That(sim.GetLineDisplayName("line_ac"), Is.EqualTo("line_ac (Base A <-> Base C)"));
    Assert.That(sim.GetLineDisplayName(""), Is.EqualTo("Unassigned"));
    Assert.That(sim.GetLineDisplayName("OceanExpress"), Is.EqualTo("OceanExpress"));
    var options = sim.GetAvailableRouteOptions();
    Assert.That(options.Count, Is.EqualTo(1)); // ONLY real Rail IDs (line_ac) — never fake station-pair IDs!

    Assert.That(sim.AssignPylonTowerToLine("p1", ""), Is.True);
    Assert.That(sim.PylonTowers["p1"].AssignedLineId, Is.Empty);
    Assert.That(sim.AssignPylonTowerToLine("p1", "ZolRailB1"), Is.True); // custom Rail ID works even before connecting!
    Assert.That(sim.CountCandidatePolesBetween("ZolRailB1", "a", "b", 60f), Is.EqualTo(1));
    Assert.That(sim.CountCandidatePolesBetween("ZolRailB1", "a", "missing", 60f), Is.EqualTo(0));
    Assert.That(sim.AssignPylonTowerToLine("p1", "OceanExpress"), Is.True);
    Assert.That(sim.GetAvailableRouteOptions().Exists(o => o.LineId == "OceanExpress"), Is.True);
    Assert.That(sim.AssignPylonTowerToLine("p1", "line_ac"), Is.True);
    Assert.That(sim.AssignPylonTowerToLine("missing_pole", "line_ac"), Is.False);

    // Updating an already-registered pole updates its position
    Assert.That(sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p1", new Vector3(82f, 0f, 0f), "line_ac")), Is.True);
    Assert.That(sim.PylonTowers["p1"].Position.x, Is.EqualTo(82f).Within(0.01f));

    // Missing station guard
    Assert.That(sim.ConnectStationsUsingRegisteredPoles("bad", "a", "missing", 60f, out _, out _), Is.False);

    // GetConnectedCarsForStation returns cars docked at this station or any reachable connected station
    sim.RegisterOrUpdateCar(new RailCarState { CarId = "car_at_a", Name = "Express A", CurrentStationId = "a" });
    sim.RegisterOrUpdateCar(new RailCarState { CarId = "car_at_c", Name = "Express C", CurrentStationId = "c" });
    sim.RegisterOrUpdateCar(new RailCarState { CarId = "car_at_b", Name = "Isolated B", CurrentStationId = "b" });

    var connectedToA = sim.GetConnectedCarsForStation("a");
    Assert.That(connectedToA.Count, Is.EqualTo(2)); // car_at_a + car_at_c (connected via line_ac); excludes isolated b
    Assert.That(sim.GetConnectedCarsForStation("missing"), Is.Empty);

    // Distance validation on binding a 2nd pole to a Rail ID + Rail ID Table filtering
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p_near", new Vector3(130f, 0f, 0f)));
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p_far", new Vector3(900f, 0f, 0f)));
    Assert.That(sim.AssignPylonTowerToLine("p_near", "OceanLine", out _), Is.True); // 1st pole always allowed
    Assert.That(sim.AssignPylonTowerToLine("p_far", "OceanLine", out var farErr), Is.False); // 770m > 100m rejected!
    Assert.That(farErr, Does.Contain("max 100m"));

    var nearbyOnly = sim.BuildRailIdTable(new Vector3(900f, 0f, 0f), includeOutOfRange: false, ignorePoleId: "p_far");
    Assert.That(nearbyOnly.Exists(e => e.RailId == "OceanLine"), Is.False);

    var allEntries = sim.BuildRailIdTable(new Vector3(900f, 0f, 0f), includeOutOfRange: true, ignorePoleId: "p_far");
    var oceanEntry = allEntries.Find(e => e.RailId == "OceanLine");
    Assert.That(oceanEntry.RailId, Is.EqualTo("OceanLine"));
    Assert.That(oceanEntry.IsWithinRange, Is.False);
    Assert.That(oceanEntry.PoleCount, Is.EqualTo(1));

    // Regression test: RailJsonSerializer must cleanly serialize/deserialize snapshots with UnityEngine.Vector3 without self-referencing loop exceptions!
    var json = RailJsonSerializer.Serialize(sim.ExportSnapshot(), pretty: true);
    Assert.That(json, Does.Contain("OceanLine"));
    var roundTripped = RailJsonSerializer.Deserialize<RailNetworkSnapshot>(json);
    Assert.That(roundTripped, Is.Not.Null);
    Assert.That(roundTripped!.PylonTowers.Exists(p => p.PoleId == "p_near" && p.AssignedLineId == "OceanLine"), Is.True);
    Assert.That(RailJsonSerializer.Deserialize<RailNetworkSnapshot>(""), Is.Null);

    // BuildStationRoutesTable mirrors Inbound/Outbound perspective cleanly on both connected stations
    sim.Graph.AddOrUpdateLine("BCA", "a", "b", new[] { new Vector3(80f, 0f, 0f), new Vector3(160f, 0f, 0f) }, out _, out _, null, false, RailLineDirectionMode.OneWay);
    sim.Graph.AddOrUpdateLine("ABC", "b", "a", new[] { new Vector3(160f, 0f, 0f), new Vector3(80f, 0f, 0f) }, out _, out _, null, false, RailLineDirectionMode.OneWay);

    var routesAtA = sim.BuildStationRoutesTable("a");
    var routesAtB = sim.BuildStationRoutesTable("b");
    Assert.That(routesAtA.Find(r => r.RailId == "BCA").DirectionType, Is.EqualTo("Outbound"));
    Assert.That(routesAtA.Find(r => r.RailId == "ABC").DirectionType, Is.EqualTo("Inbound"));
    Assert.That(routesAtB.Find(r => r.RailId == "BCA").DirectionType, Is.EqualTo("Inbound"));
    Assert.That(routesAtB.Find(r => r.RailId == "ABC").DirectionType, Is.EqualTo("Outbound"));
    Assert.That(routesAtA.Find(r => r.RailId == "line_ac").DirectionType, Is.EqualTo("Bi-Dir"));
    Assert.That(sim.BuildStationRoutesTable("missing"), Is.Empty);
  }

  [Test]
  public void DispatchAndResume_DrawFromOnboardVehiclePowerStorage_WhenControllerEitrIsZero()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(new VehicleStationData("a", "Base A", new Vector3(0f, 0f, 0f)), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("b", "Base B", new Vector3(120f, 0f, 0f)), out _);
    sim.Graph.AddOrUpdateLine("line_ab", "a", "b", new[]
    {
      new Vector3(40f, 0f, 0f),
      new Vector3(80f, 0f, 0f)
    }, out _, out _);

    var car = new RailCarState
    {
      CarId = "car_storage",
      CurrentStationId = "a",
      OnboardEitr = 0f,
      OnboardEitrCapacity = 500f,
      OnboardStorageEitr = 108.29f,
      OnboardStorageCapacity = 800f
    };
    Assert.That(car.TotalAvailableEitr, Is.EqualTo(108.29f).Within(0.01f));
    Assert.That(car.TotalEitrCapacity, Is.EqualTo(1300f).Within(0.01f));
    sim.RegisterOrUpdateCar(car);

    var storageEnergy = 108.29f;
    var fuelConfig = RailFuelConfig.Default;

    var ok = sim.DispatchCarToStation(
      "car_storage",
      "b",
      currentTicks: 1000,
      isAutoDispatch: true,
      speed: 12f,
      dwellSeconds: 2f,
      in fuelConfig,
      out var itinerary,
      out var err,
      getAvailableStationEnergy: null,
      consumeStationEnergy: null,
      getOnboardCarEnergy: _ => storageEnergy,
      consumeOnboardCarEnergy: (_, amt) => storageEnergy = Mathf.Max(0f, storageEnergy - amt));

    Assert.That(ok, Is.True, err);
    Assert.That(itinerary.IsValid, Is.True);
    Assert.That(storageEnergy, Is.LessThan(108.29f));
    Assert.That(car.OnboardEitr, Is.GreaterThan(0f));

    // Pause mid-trip, zero controller Eitr, and verify ResumeCar draws remaining needed Eitr from onboard storage
    Assert.That(sim.StopCar("car_storage", currentTicks: 1000 + TimeSpan.TicksPerSecond * 2), Is.True);
    car.OnboardEitr = 0f;
    var beforeResume = storageEnergy;
    var resumed = sim.ResumeCar(
      "car_storage",
      currentTicks: 1000 + TimeSpan.TicksPerSecond * 3,
      in fuelConfig,
      out var resumeErr,
      getOnboardCarEnergy: _ => storageEnergy,
      consumeOnboardCarEnergy: (_, amt) => storageEnergy = Mathf.Max(0f, storageEnergy - amt));

    Assert.That(resumed, Is.True, resumeErr);
    Assert.That(storageEnergy, Is.LessThan(beforeResume));
  }

  [Test]
  public void SyncPoleAssignmentsForLine_AssignsMatchingPolesAndMarksDirty()
  {
    var sim = new RailNetworkSimulationCore();
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p1", new Vector3(10f, 0f, 0f), string.Empty));
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p2", new Vector3(20f, 0f, 0f), "Rail-1"));
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p3", new Vector3(100f, 0f, 0f), string.Empty));
    sim.IsDirty = false;

    // Empty / null guards
    Assert.That(sim.SyncPoleAssignmentsForLine("", new[] { new Vector3(10f, 0f, 0f) }), Is.Empty);
    Assert.That(sim.SyncPoleAssignmentsForLine("Rail-1", null), Is.Empty);
    Assert.That(sim.SyncPoleAssignmentsForLine("Rail-1", Array.Empty<Vector3>()), Is.Empty);
    Assert.That(sim.IsDirty, Is.False);

    var updated = sim.SyncPoleAssignmentsForLine("Rail-1", new[] { new Vector3(10.5f, 0f, 0f), new Vector3(20f, 0f, 0f) });
    Assert.That(updated.Count, Is.EqualTo(2));
    Assert.That(sim.PylonTowers["p1"].AssignedLineId, Is.EqualTo("Rail-1"));
    Assert.That(sim.PylonTowers["p2"].AssignedLineId, Is.EqualTo("Rail-1"));
    Assert.That(sim.PylonTowers["p3"].AssignedLineId, Is.Empty);
    Assert.That(sim.IsDirty, Is.True);
  }

  [Test]
  public void BuildRailIdTable_IncludeOutOfRange_ShowsDistantRouteIds()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MaxPoleSpacing = 120f;
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p1", new Vector3(0f, 0f, 0f), "Rail-1"));
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p2", new Vector3(30f, 0f, 0f), "Rail-1"));

    var distantStationPos = new Vector3(339f, 0f, 0f);
    var inRangeOnly = sim.BuildRailIdTable(distantStationPos, includeOutOfRange: false);
    Assert.That(inRangeOnly, Is.Empty);

    var allRoutes = sim.BuildRailIdTable(distantStationPos, includeOutOfRange: true);
    Assert.That(allRoutes.Count, Is.EqualTo(1));
    Assert.That(allRoutes[0].RailId, Is.EqualTo("Rail-1"));
    Assert.That(allRoutes[0].PoleCount, Is.EqualTo(2));
    Assert.That(allRoutes[0].IsWithinRange, Is.False);
  }

  [Test]
  public void OrderPolesByNearestChain_OrdersScrambledCurvedRouteByShortestStep()
  {
    Assert.That(RailNetworkSimulationCore.OrderPolesByNearestChain(Vector3.zero, null), Is.Empty);
    Assert.That(RailNetworkSimulationCore.OrderPolesByNearestChain(Vector3.zero, Array.Empty<RailPylonTowerData>()), Is.Empty);

    var p1 = new RailPylonTowerData("p1", new Vector3(10f, 0f, 0f), "Rail-1");
    var p2 = new RailPylonTowerData("p2", new Vector3(25f, 0f, 10f), "Rail-1");
    var p3 = new RailPylonTowerData("p3", new Vector3(25f, 0f, 30f), "Rail-1");
    var p4 = new RailPylonTowerData("p4", new Vector3(45f, 0f, 35f), "Rail-1");

    // Pass scrambled order
    var ordered = RailNetworkSimulationCore.OrderPolesByNearestChain(Vector3.zero, new[] { p3, p1, p4, p2 });
    Assert.That(ordered.Count, Is.EqualTo(4));
    Assert.That(ordered[0].PoleId, Is.EqualTo("p1"));
    Assert.That(ordered[1].PoleId, Is.EqualTo("p2"));
    Assert.That(ordered[2].PoleId, Is.EqualTo("p3"));
    Assert.That(ordered[3].PoleId, Is.EqualTo("p4"));
  }

  [Test]
  public void UnpoweredStationConnectedByOneWayLine_SharesEitrForChargingAndDispatch()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 2;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.SplineSubdivisions = 1;

    var p1 = new Vector3(0f, 0f, 0f);
    var p2 = new Vector3(100f, 0f, 0f);
    var p3 = new Vector3(200f, 0f, 0f);

    sim.Graph.AddOrUpdateStation(new VehicleStationData("s1", "Power Hub", p1, 0f, "net_hub", "default", Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s2", "Unpowered Mid", p2, 0f, "", "default", Vector3.zero), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s3", "Unpowered End", p3, 0f, "", "default", Vector3.zero), out _);

    // One-Way s1 -> s2 and One-Way s2 -> s3
    Assert.That(sim.Graph.AddOrUpdateLine("l12", "s1", "s2", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _, null, false, RailLineDirectionMode.OneWay), Is.True);
    Assert.That(sim.Graph.AddOrUpdateLine("l23", "s2", "s3", new[] { new Vector3(133f, 0f, 0f), new Vector3(166f, 0f, 0f) }, out _, out _, null, false, RailLineDirectionMode.OneWay), Is.True);

    var fuelCfg = RailFuelConfig.Default;
    var car = new RailCarState
    {
      CarId = "car_unpowered",
      CurrentStationId = "s2",
      OnboardEitr = 0f,
      OnboardEitrCapacity = 200f,
      Status = RailCarStatus.Docked
    };
    sim.RegisterOrUpdateCar(car);

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    var hubEnergy = 100f;

    // Docked at unpowered s2, car does NOT drain s1's net_hub while idle
    sim.ServerStep(
      t0,
      deltaSeconds: 1f,
      defaultSpeed: 10f,
      dwellSeconds: 5f,
      in fuelCfg,
      getAvailableStationEnergy: netId => netId == "net_hub" ? hubEnergy : 0f,
      consumeStationEnergy: (_, drawn) => hubEnergy -= drawn);

    Assert.That(car.OnboardEitr, Is.EqualTo(0f).Within(0.01f));
    Assert.That(hubEnergy, Is.EqualTo(100f).Within(0.01f));

    // Auto-dispatch from unpowered s2 -> unpowered s3 draws trip Eitr from s1's net_hub despite l12 being One-Way s1 -> s2.
    Assert.That(sim.DispatchCarToStation(
      "car_unpowered", "s3", t0, isAutoDispatch: true, 10f, 5f, in fuelCfg, out _, out var err,
      getAvailableStationEnergy: netId => netId == "net_hub" ? hubEnergy : 0f,
      consumeStationEnergy: (_, drawn) => hubEnergy -= drawn), Is.True, err);
    Assert.That(hubEnergy, Is.LessThan(100f));
  }

  [Test]
  public void DockedRailCar_DoesNotDrainStationPowerNetworksWhileIdle()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st_a", "Station A", Vector3.zero, 0f, "net_a"), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st_b", "Station B", new Vector3(100f, 0f, 0f), 0f, "net_b"), out _);
    sim.Graph.AddOrUpdateLine("l_ab", "st_a", "st_b", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _);

    var car = new RailCarState
    {
      CarId = "car_rate",
      CurrentStationId = "st_a",
      OnboardEitr = 0f,
      Status = RailCarStatus.Docked
    };
    Assert.That(car.OnboardEitrCapacity, Is.EqualTo(0f));
    sim.RegisterOrUpdateCar(car);

    var netAEnergy = 2f;
    var netBEnergy = 100f;
    var fuelCfg = RailFuelConfig.Default;
    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    sim.ServerStep(
      t0,
      deltaSeconds: 1f,
      defaultSpeed: 10f,
      dwellSeconds: 5f,
      in fuelCfg,
      getAvailableStationEnergy: netId => netId == "net_a" ? netAEnergy : netId == "net_b" ? netBEnergy : 0f,
      consumeStationEnergy: (netId, drawn) =>
      {
        if (netId == "net_a") netAEnergy -= drawn;
        else if (netId == "net_b") netBEnergy -= drawn;
      });

    Assert.That(car.OnboardEitr, Is.EqualTo(0f).Within(0.01f));
    Assert.That(netAEnergy, Is.EqualTo(2f).Within(0.01f));
    Assert.That(netBEnergy, Is.EqualTo(100f).Within(0.01f));
  }

  [Test]
  public void DispatchCarToStation_DrawsExactTripEitrFromStationNetworkWithoutBuiltinCapacityLimit()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st_0", "Origin", Vector3.zero, 0f, "net_origin"), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st_far", "Far Outpost", new Vector3(800f, 0f, 0f), 0f, string.Empty), out _);
    var poles = new List<Vector3>();
    for (var x = 80f; x < 800f; x += 80f) poles.Add(new Vector3(x, 0f, 0f));
    Assert.That(sim.Graph.AddOrUpdateLine("l_long", "st_0", "st_far", poles, out _, out var lineErr), Is.True, lineErr);

    // 800m trip requires 80 Eitr, drawn directly from the station power network
    var car = new RailCarState
    {
      CarId = "car_small_cap",
      CurrentStationId = "st_0",
      OnboardEitr = 0f,
      Status = RailCarStatus.Docked
    };
    sim.RegisterOrUpdateCar(car);

    var stationEnergy = 500f;
    var fuelCfg = RailFuelConfig.Default;
    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    var dispatched = sim.DispatchCarToStation(
      "car_small_cap",
      "st_far",
      t0,
      isAutoDispatch: true,
      speed: 12f,
      dwellSeconds: 5f,
      in fuelCfg,
      out _,
      out var error,
      getAvailableStationEnergy: _ => stationEnergy,
      consumeStationEnergy: (_, drawn) => stationEnergy -= drawn);

    Assert.That(dispatched, Is.True, error);
    Assert.That(stationEnergy, Is.EqualTo(420f).Within(0.5f));

    // When station network has insufficient Eitr, dispatch fails cleanly without draining station
    car.Status = RailCarStatus.Docked;
    car.CurrentStationId = "st_0";
    car.OnboardEitr = 0f;
    var lowStationEnergy = 10f;
    var dispatchedLow = sim.DispatchCarToStation(
      "car_small_cap",
      "st_far",
      t0,
      isAutoDispatch: true,
      speed: 12f,
      dwellSeconds: 5f,
      in fuelCfg,
      out _,
      out var lowErr,
      getAvailableStationEnergy: _ => lowStationEnergy,
      consumeStationEnergy: (_, drawn) => lowStationEnergy -= drawn);

    Assert.That(dispatchedLow, Is.False);
    Assert.That(lowErr, Does.Contain("Eitr"));
    Assert.That(lowStationEnergy, Is.EqualTo(10f).Within(0.01f));
  }

  [Test]
  public void RegisterOrUpdateCar_DeduplicatesByZdoIdAndPreservesStationLink()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st-1", "Dock 1", Vector3.zero, 0f), out _);

    Assert.That(sim.TryFindCarByZdo(0L, 0u, out _), Is.False);
    Assert.That(sim.TryFindCarByZdo(100L, 5u, out _), Is.False);

    var first = new RailCarState
    {
      CarId = "railcar_guid_1",
      Name = "Car One",
      CurrentStationId = "st-1",
      ZdoUserId = 100L,
      ZdoId = 5u,
      Status = RailCarStatus.Docked
    };
    Assert.That(sim.RegisterOrUpdateCar(first), Is.True);
    Assert.That(sim.TryFindCarByZdo(100L, 5u, out var found), Is.True);
    Assert.That(found!.CarId, Is.EqualTo("railcar_guid_1"));

    // Re-registering the same physical ZDO under deterministic CarId with empty CurrentStationId
    // should deduplicate the old entry and preserve the station binding.
    var replacement = new RailCarState
    {
      CarId = "railcar_100_5",
      Name = "Car One",
      CurrentStationId = string.Empty,
      ZdoUserId = 100L,
      ZdoId = 5u,
      Status = RailCarStatus.Docked
    };
    Assert.That(sim.RegisterOrUpdateCar(replacement), Is.True);
    Assert.That(sim.Cars.Count, Is.EqualTo(1));
    Assert.That(sim.TryGetCar("railcar_guid_1", out _), Is.False);
    Assert.That(sim.TryGetCar("railcar_100_5", out var merged), Is.True);
    Assert.That(merged!.CurrentStationId, Is.EqualTo("st-1"));

    // Re-registering same CarId with zero ZDO IDs preserves existing ZDO IDs and station
    var partial = new RailCarState
    {
      CarId = "railcar_100_5",
      Name = "Car One",
      CurrentStationId = string.Empty,
      ZdoUserId = 0L,
      ZdoId = 0u,
      Status = RailCarStatus.Docked
    };
    Assert.That(sim.RegisterOrUpdateCar(partial), Is.True);
    Assert.That(sim.Cars["railcar_100_5"].ZdoUserId, Is.EqualTo(100L));
    Assert.That(sim.Cars["railcar_100_5"].ZdoId, Is.EqualTo(5u));
    Assert.That(sim.Cars["railcar_100_5"].CurrentStationId, Is.EqualTo("st-1"));
  }

  [Test]
  public void UpdateCarBounds_UpdatesSanitizedHullBoundsAndRejectsInvalidInputs()
  {
    var sim = new RailNetworkSimulationCore();
    sim.RegisterOrUpdateCar(new RailCarState { CarId = "c1", Name = "Car 1" });

    Assert.That(sim.UpdateCarBounds("missing", 4f, 4f, 8f, 0f, Vector3.zero, Vector3.forward, Vector3.back), Is.False);
    Assert.That(sim.UpdateCarBounds("c1", float.NaN, 4f, 8f, 0f, Vector3.zero, Vector3.forward, Vector3.back), Is.False);

    var updated = sim.UpdateCarBounds(
      "c1",
      width: 6f,
      height: 5.5f,
      length: 12f,
      minY: -1.5f,
      hullReference: new Vector3(0f, 1f, 0f),
      hullFront: new Vector3(0f, 1f, 6f),
      hullRear: new Vector3(0f, 1f, -6f));
    Assert.That(updated, Is.True);

    var car = sim.Cars["c1"];
    Assert.That(car.CarBoundsWidth, Is.EqualTo(6f));
    Assert.That(car.CarBoundsHeight, Is.EqualTo(5.5f));
    Assert.That(car.CarBoundsLength, Is.EqualTo(12f));
    Assert.That(car.CarBoundsMinY, Is.EqualTo(-1.5f));
    Assert.That(car.HullLocalFrontPoint, Is.EqualTo(new Vector3(0f, 1f, 6f)));
  }

  [Test]
  public void GetConnectedCarsForStation_IncludesUndirectedOneWayNetworkAndExcludesUnlinked()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s1", "S1", Vector3.zero, 0f), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s2", "S2", new Vector3(100f, 0f, 0f), 0f), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s_other", "Other", new Vector3(500f, 0f, 0f), 0f), out _);

    // One-way line s1 -> s2
    Assert.That(sim.Graph.AddOrUpdateLine(
      "l12", "s1", "s2",
      new List<Vector3> { new(33f, 0f, 0f), new(66f, 0f, 0f) },
      out _, out _,
      directionMode: RailLineDirectionMode.OneWay), Is.True);

    sim.RegisterOrUpdateCar(new RailCarState { CarId = "c_s1", CurrentStationId = "s1", Status = RailCarStatus.Docked });
    sim.RegisterOrUpdateCar(new RailCarState { CarId = "c_s2", CurrentStationId = "s2", Status = RailCarStatus.Docked });
    sim.RegisterOrUpdateCar(new RailCarState { CarId = "c_unlinked", CurrentStationId = string.Empty, Status = RailCarStatus.Docked });
    sim.RegisterOrUpdateCar(new RailCarState { CarId = "c_other", CurrentStationId = "s_other", Status = RailCarStatus.Docked });

    // Even from downstream s2, undirected connected network includes c_s1 and c_s2, but excludes c_unlinked and c_other.
    var connectedAtS2 = sim.GetConnectedCarsForStation("s2");
    Assert.That(connectedAtS2.Count, Is.EqualTo(2));
    Assert.That(connectedAtS2.Exists(c => c.CarId == "c_s1"), Is.True);
    Assert.That(connectedAtS2.Exists(c => c.CarId == "c_s2"), Is.True);
    Assert.That(connectedAtS2.Exists(c => c.CarId == "c_unlinked"), Is.False);
    Assert.That(connectedAtS2.Exists(c => c.CarId == "c_other"), Is.False);
  }

  [Test]
  public void ApplyCarCapacities_UpdatesExistingCarsClampsStoredValuesAndMarksDirty()
  {
    var sim = new RailNetworkSimulationCore();
    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car_1",
      OnboardEitr = 500f,
      OnboardEitrCapacity = 500f,
      LocalWoodFuel = 200f,
      LocalWoodCapacity = 200f
    });
    sim.IsDirty = false;

    // Lowering capacity updates car and clamps stored Eitr & Wood
    Assert.That(sim.ApplyCarCapacities(50f, 100f), Is.True);
    Assert.That(sim.IsDirty, Is.True);
    Assert.That(sim.Cars["car_1"].OnboardEitrCapacity, Is.EqualTo(50f));
    Assert.That(sim.Cars["car_1"].OnboardEitr, Is.EqualTo(50f));
    Assert.That(sim.Cars["car_1"].LocalWoodCapacity, Is.EqualTo(100f));
    Assert.That(sim.Cars["car_1"].LocalWoodFuel, Is.EqualTo(100f));

    // Calling again with identical values is a no-op
    sim.IsDirty = false;
    Assert.That(sim.ApplyCarCapacities(50f, 100f), Is.False);
    Assert.That(sim.IsDirty, Is.False);

    // Zero capacity is allowed and clamps to 0
    Assert.That(sim.ApplyCarCapacities(0f, 0f), Is.True);
    Assert.That(sim.Cars["car_1"].OnboardEitrCapacity, Is.EqualTo(0f));
    Assert.That(sim.Cars["car_1"].OnboardEitr, Is.EqualTo(0f));
    Assert.That(sim.Cars["car_1"].LocalWoodCapacity, Is.EqualTo(0f));
    Assert.That(sim.Cars["car_1"].LocalWoodFuel, Is.EqualTo(0f));

    // NaN / Infinity fall back to defaults safely
    Assert.That(sim.ApplyCarCapacities(float.NaN, float.PositiveInfinity), Is.True);
    Assert.That(sim.Cars["car_1"].OnboardEitrCapacity, Is.EqualTo(RailCarState.DefaultOnboardEitrCapacity));
    Assert.That(sim.Cars["car_1"].LocalWoodCapacity, Is.EqualTo(200f));
  }

  [Test]
  public void ImportSnapshot_TelemetryOnlySkipsTopologyRebuild_TopologyMutationsTriggerRebuild()
  {
    var server = new RailNetworkSimulationCore();
    server.Graph.MinPylonTowersPerLine = 2;
    server.Graph.MaxPoleSpacing = 120f;
    server.Graph.AddOrUpdateStation(new VehicleStationData("s1", "Alpha", Vector3.zero, 0f, "p1", "net1"), out _);
    server.Graph.AddOrUpdateStation(new VehicleStationData("s2", "Beta", new Vector3(100f, 0f, 0f), 90f, "p2", "net1"), out _);
    server.Graph.AddOrUpdateLine("l1", "s1", "s2", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _, "#112233");
    server.RegisterOrUpdatePylonTower(new RailPylonTowerData("pole_1", new Vector3(33f, 0f, 0f), "l1"));
    server.RegisterOrUpdateCar(new RailCarState { CarId = "c1", CurrentStationId = "s1", OnboardEitr = 100f });

    var client = new RailNetworkSimulationCore();
    client.Graph.MinPylonTowersPerLine = 2;
    client.Graph.MaxPoleSpacing = 120f;

    static RailNetworkSnapshot WireRoundTrip(RailNetworkSimulationCore src)
    {
      var json = RailJsonSerializer.Serialize(src.ExportSnapshot());
      return RailJsonSerializer.Deserialize<RailNetworkSnapshot>(json)!;
    }

    // Null snapshot returns false
    Assert.That(client.ImportSnapshot(null, out var nullTopo), Is.False);
    Assert.That(nullTopo, Is.False);

    // Initial import changes topology
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var firstTopo), Is.True);
    Assert.That(firstTopo, Is.True);
    var originalLineRef = client.Graph.Lines["l1"];

    // Pure car telemetry change (fuel drain) -> topologyChanged == false, Graph line instance preserved!
    server.Cars["c1"].OnboardEitr = 75f;
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var telemetryTopo), Is.True);
    Assert.That(telemetryTopo, Is.False);
    Assert.That(client.Cars["c1"].OnboardEitr, Is.EqualTo(75f));
    Assert.That(client.Graph.Lines["l1"], Is.SameAs(originalLineRef));

    // Station rename -> topologyChanged == true
    server.Graph.Stations["s1"].Name = "Alpha Prime";
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var stationRenameTopo), Is.True);
    Assert.That(stationRenameTopo, Is.True);

    // Station count change -> topologyChanged == true
    server.Graph.AddOrUpdateStation(new VehicleStationData("s3", "Gamma", new Vector3(200f, 0f, 0f), 0f), out _);
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var stationAddTopo), Is.True);
    Assert.That(stationAddTopo, Is.True);

    // Line color change -> topologyChanged == true
    server.Graph.Lines["l1"].ColorHex = "#445566";
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var lineColorTopo), Is.True);
    Assert.That(lineColorTopo, Is.True);

    // Line pole position change -> topologyChanged == true
    server.Graph.Lines["l1"].PylonTowers[0] = new Vector3(34f, 0f, 0f);
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var linePolePosTopo), Is.True);
    Assert.That(linePolePosTopo, Is.True);

    // Line pole count change -> topologyChanged == true
    server.Graph.Lines["l1"].PylonTowers.Add(new Vector3(80f, 0f, 0f));
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var linePoleCountTopo), Is.True);
    Assert.That(linePoleCountTopo, Is.True);

    // Pylon assignment change -> topologyChanged == true
    server.PylonTowers["pole_1"].AssignedLineId = string.Empty;
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var poleAssignTopo), Is.True);
    Assert.That(poleAssignTopo, Is.True);

    // Pylon added -> topologyChanged == true
    server.RegisterOrUpdatePylonTower(new RailPylonTowerData("pole_2", new Vector3(66f, 0f, 0f), "l1"));
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var poleAddTopo), Is.True);
    Assert.That(poleAddTopo, Is.True);

    // Line count change -> topologyChanged == true
    server.Graph.RemoveLine("l1");
    Assert.That(client.ImportSnapshot(WireRoundTrip(server), out var lineRemoveTopo), Is.True);
    Assert.That(lineRemoveTopo, Is.True);

    // Missing/null station entry in snapshot triggers topology change safely
    var snapWithMissingStation = WireRoundTrip(server);
    snapWithMissingStation.Stations[0] = new VehicleStationData("s_new", "New", Vector3.one);
    Assert.That(client.ImportSnapshot(snapWithMissingStation, out var missingStationTopo), Is.True);
    Assert.That(missingStationTopo, Is.True);

    // Missing line/pole ids trigger topology change safely
    var snapWithNewPoleId = WireRoundTrip(server);
    snapWithNewPoleId.PylonTowers[0] = new RailPylonTowerData("pole_other", Vector3.zero, string.Empty);
    Assert.That(client.ImportSnapshot(snapWithNewPoleId, out var missingPoleTopo), Is.True);
    Assert.That(missingPoleTopo, Is.True);

    // Identical follow-up snapshot -> topologyChanged == false
    Assert.That(client.ImportSnapshot(snapWithNewPoleId, out var sameAgainTopo), Is.True);
    Assert.That(sameAgainTopo, Is.False);
  }

  [Test]
  public void BuildRailIdTable_AndBuildStationRoutesTable_ReportDirectionsActiveCarsAndRange()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 2;
    sim.Graph.MaxPoleSpacing = 120f;
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s1", "Alpha", Vector3.zero, 0f), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s2", "Beta", new Vector3(100f, 0f, 0f), 0f), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s3", "Gamma", new Vector3(0f, 0f, 100f), 0f), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData("s4", "Delta", new Vector3(500f, 0f, 0f), 0f), out _);
    sim.Graph.AddOrUpdateLine("l_bi", "s1", "s2", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _, directionMode: RailLineDirectionMode.BiDirectional);
    sim.Graph.AddOrUpdateLine("l_one", "s1", "s3", new[] { new Vector3(0f, 0f, 33f), new Vector3(0f, 0f, 66f) }, out _, out _, directionMode: RailLineDirectionMode.OneWay);
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p1", new Vector3(33f, 0f, 0f), "l_bi"));
    sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("p_far", new Vector3(500f, 0f, 0f), "custom_far"));
    sim.RegisterOrUpdateCar(new RailCarState { CarId = "c1", CurrentStationId = "s1", ActiveLineId = "l_bi", Status = RailCarStatus.Moving });

    var nearTable = sim.BuildRailIdTable(new Vector3(30f, 0f, 0f), includeOutOfRange: false);
    Assert.That(nearTable.Exists(e => e.RailId == "l_bi" && e.ActiveVehicleCount == 1 && e.PoleCount == 1), Is.True);
    Assert.That(nearTable.Exists(e => e.RailId == "custom_far"), Is.False);

    var fullTable = sim.BuildRailIdTable(new Vector3(30f, 0f, 0f), includeOutOfRange: true);
    Assert.That(fullTable.Exists(e => e.RailId == "custom_far" && !e.IsWithinRange), Is.True);

    Assert.That(sim.BuildStationRoutesTable(string.Empty), Is.Empty);
    var s1Routes = sim.BuildStationRoutesTable("s1");
    Assert.That(s1Routes.Exists(r => r.RailId == "l_bi" && r.DirectionType == "Bi-Dir" && r.StatusLabel == "In Use (1)"), Is.True);
    Assert.That(s1Routes.Exists(r => r.RailId == "l_one" && r.DirectionType == "Outbound" && r.StatusLabel == "Connected"), Is.True);

    var s3Routes = sim.BuildStationRoutesTable("s3");
    Assert.That(s3Routes.Exists(r => r.RailId == "l_one" && r.DirectionType == "Inbound"), Is.True);
  }
}
