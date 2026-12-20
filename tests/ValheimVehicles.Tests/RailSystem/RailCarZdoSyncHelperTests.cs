using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailCarZdoSyncHelperTests
{
  private static RailNetworkSimulationCore CreateTwoStationNetwork(out string stationA, out string stationB)
  {
    var sim = new RailNetworkSimulationCore();
    stationA = "station_a";
    stationB = "station_b";

    sim.Graph.AddOrUpdateStation(new VehicleStationData(stationA, "Alpha", new Vector3(0f, 0f, 0f), 0f), out _);
    sim.Graph.AddOrUpdateStation(new VehicleStationData(stationB, "Beta", new Vector3(100f, 0f, 0f), 0f), out _);
    sim.Graph.AddOrUpdateLine(
      "line_ab",
      stationA,
      stationB,
      new List<Vector3> { new(33f, 0f, 0f), new(66f, 0f, 0f) },
      out _,
      out _);

    return sim;
  }

  [Test]
  public void ResolveCarId_ReturnsTrimmedOrFallback()
  {
    Assert.That(RailCarZdoSyncHelper.ResolveCarId("  custom_car  ", 12, 34), Is.EqualTo("custom_car"));
    Assert.That(RailCarZdoSyncHelper.ResolveCarId("", 12, 34), Is.EqualTo("railcar_12_34"));
    Assert.That(RailCarZdoSyncHelper.ResolveCarId(null, 99, 7), Is.EqualTo("railcar_99_7"));
  }

  [Test]
  public void FindNearestStationId_HandlesGuardsAndSelectsClosestWithinRange()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);

    Assert.That(RailCarZdoSyncHelper.FindNearestStationId(null, Vector3.zero, 50f), Is.Empty);
    Assert.That(RailCarZdoSyncHelper.FindNearestStationId(sim.Graph, Vector3.zero, 0f), Is.Empty);
    Assert.That(RailCarZdoSyncHelper.FindNearestStationId(sim.Graph, new Vector3(float.NaN, 0f, 0f), 50f), Is.Empty);

    Assert.That(RailCarZdoSyncHelper.FindNearestStationId(sim.Graph, new Vector3(10f, 0f, 0f), 50f), Is.EqualTo(stationA));
    Assert.That(RailCarZdoSyncHelper.FindNearestStationId(sim.Graph, new Vector3(95f, 0f, 0f), 50f), Is.EqualTo(stationB));
    Assert.That(RailCarZdoSyncHelper.FindNearestStationId(sim.Graph, new Vector3(500f, 0f, 0f), 50f), Is.Empty);
  }

  [Test]
  public void ResolveStationIdForUnloadedCar_PrefersPersistedStationThenFallsBackToNearest()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);

    Assert.That(RailCarZdoSyncHelper.ResolveStationIdForUnloadedCar(null, stationA, Vector3.zero, 50f), Is.Empty);

    // Persisted station exists -> use it even if car position is closer to another station
    var persisted = RailCarZdoSyncHelper.ResolveStationIdForUnloadedCar(sim.Graph, $" {stationB} ", new Vector3(1f, 0f, 0f), 50f);
    Assert.That(persisted, Is.EqualTo(stationB));

    // Persisted station no longer exists -> fall back to nearest within range
    var fallback = RailCarZdoSyncHelper.ResolveStationIdForUnloadedCar(sim.Graph, "deleted_station", new Vector3(5f, 0f, 0f), 50f);
    Assert.That(fallback, Is.EqualTo(stationA));
  }

  [Test]
  public void TrySyncCarFromZdo_RegistersUnloadedCar_ConnectsToRoutes_AndCanBeSummonedAndEdited()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);

    var snapshot = new RailCarZdoSnapshot
    {
      CarId = string.Empty,
      VehicleName = "Remote Express",
      PersistedStationId = string.Empty,
      Position = new Vector3(105f, 0f, 0f), // near Station B (unloaded zone)
      ZdoUserId = 12345L,
      ZdoId = 67u,
      PieceCount = 14,
      HeightOffset = 2.5f,
      StationDockOffset = new Vector3(1f, 2f, 3f),
      YawSmoothingSeconds = 0.75f,
      VerticalAlignMode = RailVerticalAlignMode.Center,
      UseMinHeight = true,
      MinHeight = 12f,
      DisableDamageColliders = false
    };

    var changed = RailCarZdoSyncHelper.TrySyncCarFromZdo(
      sim,
      in snapshot,
      defaultSpeed: 15f,
      localWoodCapacity: 250f,
      onboardEitrCapacity: 600f,
      maxDockingDistance: 50f);

    Assert.That(changed, Is.True);
    Assert.That(sim.TryGetCar("railcar_12345_67", out var car), Is.True);
    Assert.That(car, Is.Not.Null);
    Assert.That(car!.Name, Is.EqualTo("Remote Express"));
    Assert.That(car.CurrentStationId, Is.EqualTo(stationB));
    Assert.That(car.ZdoUserId, Is.EqualTo(12345L));
    Assert.That(car.ZdoId, Is.EqualTo(67u));
    Assert.That(car.HeightOffset, Is.EqualTo(2.5f));
    Assert.That(car.StationDockOffset, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(car.YawSmoothingSeconds, Is.EqualTo(0.75f));
    Assert.That(car.VerticalAlignMode, Is.EqualTo(RailVerticalAlignMode.Center));
    Assert.That(car.UseMinHeight, Is.True);
    Assert.That(car.MinHeight, Is.EqualTo(12f));
    Assert.That(car.DisableDamageColliders, Is.False);

    // Station A (remote from car at Station B) now sees the unloaded car as connected!
    var connectedAtA = sim.GetConnectedCarsForStation(stationA);
    Assert.That(connectedAtA, Has.Count.EqualTo(1));
    Assert.That(connectedAtA[0].CarId, Is.EqualTo("railcar_12345_67"));

    // Schedule / behavior can be edited on the remote car
    var schedule = new RailPlatformSchedule { Enabled = true };
    schedule.Stops.Add(new RailScheduleStop { StationId = stationA });
    schedule.Stops.Add(new RailScheduleStop { StationId = stationB });
    Assert.That(sim.UpdateCarSchedule(car.CarId, schedule, 1000L), Is.True);

    // Remote car can be summoned from Station B to Station A
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var dispatched = sim.DispatchCarToStation(
      car.CarId,
      stationA,
      2000L,
      false,
      15f,
      5f,
      in fuelConfig,
      out _,
      out var error);

    Assert.That(dispatched, Is.True, error);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
  }

  [Test]
  public void TrySyncCarFromZdo_RegistersZeroPieceCarsAndSkipsNullSimulation()
  {
    var sim = CreateTwoStationNetwork(out _, out _);

    var zeroPiece = new RailCarZdoSnapshot
    {
      CarId = "empty_car",
      PieceCount = 0,
      ZdoUserId = 1,
      ZdoId = 2
    };

    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(null, in zeroPiece, 12f, 200f, 500f, 50f), Is.False);
    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in zeroPiece, 12f, 200f, 500f, 50f), Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(sim.Cars.Count, Is.EqualTo(1));
      Assert.That(sim.Cars["empty_car"].ZdoUserId, Is.EqualTo(1));
      Assert.That(sim.Cars["empty_car"].ZdoId, Is.EqualTo(2));
    });
  }

  [Test]
  public void TrySyncCarFromZdo_UsesNamePickerAndDefaultsWhenBlankOrNonPositive()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out _);

    var snapshot = new RailCarZdoSnapshot
    {
      CarId = "car_picker",
      VehicleName = "",
      PersistedStationId = stationA,
      Position = Vector3.zero,
      PieceCount = -1
    };

    var ok = RailCarZdoSyncHelper.TrySyncCarFromZdo(
      sim,
      in snapshot,
      defaultSpeed: 0f,
      localWoodCapacity: 0f,
      onboardEitrCapacity: 0f,
      maxDockingDistance: 50f,
      pickUniqueName: id => $"Picked_{id}");

    Assert.That(ok, Is.True);
    Assert.That(sim.Cars["car_picker"].Name, Is.EqualTo("Picked_car_picker"));
    Assert.That(sim.Cars["car_picker"].Speed, Is.EqualTo(12f));
    Assert.That(sim.Cars["car_picker"].LocalWoodCapacity, Is.EqualTo(200f));
    Assert.That(sim.Cars["car_picker"].OnboardEitrCapacity, Is.EqualTo(RailCarState.DefaultOnboardEitrCapacity));

    // Fallback when no name picker is supplied
    var snapshot2 = new RailCarZdoSnapshot
    {
      CarId = "car_nopicker",
      VehicleName = "",
      Position = new Vector3(500f, 0f, 0f),
      PieceCount = 5
    };
    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot2, 12f, 200f, 500f, 50f), Is.True);
    Assert.That(sim.Cars["car_nopicker"].Name, Is.EqualTo(RailCarNaming.ResolveCarName(string.Empty, "car_nopicker")));
  }

  [Test]
  public void TrySyncCarFromZdo_UpdatesExistingCarZdoIdsAndStationLinkWhenMissing()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out _);
    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "existing_car",
      Name = "Existing",
      CurrentStationId = string.Empty,
      Status = RailCarStatus.Docked,
      ZdoUserId = 0L,
      ZdoId = 0u
    });

    var snapshot = new RailCarZdoSnapshot
    {
      CarId = "existing_car",
      Position = new Vector3(5f, 0f, 0f),
      ZdoUserId = 42L,
      ZdoId = 99u,
      PieceCount = 10
    };

    var changed = RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot, 12f, 200f, 500f, 50f);
    Assert.That(changed, Is.True);
    Assert.That(sim.Cars["existing_car"].ZdoUserId, Is.EqualTo(42L));
    Assert.That(sim.Cars["existing_car"].ZdoId, Is.EqualTo(99u));
    Assert.That(sim.Cars["existing_car"].CurrentStationId, Is.EqualTo(stationA));

    // Second sync with nothing new to update returns false
    var changedAgain = RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot, 12f, 200f, 500f, 50f);
    Assert.That(changedAgain, Is.False);

    // Updating configured OnboardEitrCapacity propagates to existing cars (e.g. migrating 500 -> 50)
    var updatedCap = RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot, 12f, 200f, 50f, 50f);
    Assert.That(updatedCap, Is.True);
    Assert.That(sim.Cars["existing_car"].OnboardEitrCapacity, Is.EqualTo(50f));
    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot, 12f, 200f, 50f, 50f), Is.False);
  }

  [Test]
  public void TryAttachUnconnectedCarsNearStation_LinksCarDiscoveredBeforeStation()
  {
    var sim = new RailNetworkSimulationCore();

    // Car discovered before any stations exist
    var snapshot = new RailCarZdoSnapshot
    {
      CarId = "early_car",
      VehicleName = "Early Car",
      Position = new Vector3(10f, 0f, 0f),
      ZdoUserId = 1L,
      ZdoId = 1u,
      PieceCount = 8
    };
    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot, 12f, 200f, 500f, 50f), Is.True);
    Assert.That(sim.Cars["early_car"].CurrentStationId, Is.Empty);

    // Guard cases
    Assert.That(RailCarZdoSyncHelper.TryAttachUnconnectedCarsNearStation(null, "st", _ => Vector3.zero, 50f), Is.False);
    Assert.That(RailCarZdoSyncHelper.TryAttachUnconnectedCarsNearStation(sim, "missing_station", _ => Vector3.zero, 50f), Is.False);

    // Now station ZDO arrives
    sim.Graph.AddOrUpdateStation(new VehicleStationData("station_late", "Late", new Vector3(0f, 0f, 0f), 0f), out _);
    var attached = RailCarZdoSyncHelper.TryAttachUnconnectedCarsNearStation(
      sim,
      "station_late",
      id => id == "early_car" ? new Vector3(10f, 0f, 0f) : null,
      maxDockingDistance: 50f);

    Assert.That(attached, Is.True);
    Assert.That(sim.Cars["early_car"].CurrentStationId, Is.EqualTo("station_late"));
    Assert.That(sim.GetConnectedCarsForStation("station_late"), Has.Count.EqualTo(1));

    // Re-running attaches nothing more
    Assert.That(RailCarZdoSyncHelper.TryAttachUnconnectedCarsNearStation(
      sim,
      "station_late",
      id => new Vector3(10f, 0f, 0f),
      maxDockingDistance: 50f), Is.False);
  }

  [Test]
  public void SaveAndReloadMidTrip_DoesNotDoubleChargeFuelOrCauseFalseOutOfFuel()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);
    var fuelConfig = new RailFuelConfig
    {
      RequireFuel = true,
      RequireEitrForAutoTravel = true,
      EitrCostPerMeter = 1f,
      WoodFuelPerMeter = 0f
    };

    // Car has just enough Eitr for the 100m trip (105 Eitr)
    var car = new RailCarState
    {
      CarId = "midtrip_car",
      Name = "Bronze Neck",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      OnboardEitr = 105f,
      OnboardEitrCapacity = 500f,
      Speed = 10f
    };
    sim.RegisterOrUpdateCar(car);

    var startTicks = 10_000_000L;
    Assert.That(sim.DispatchCarToStation(car.CarId, stationB, startTicks, true, 10f, 5f, in fuelConfig, out _, out var err), Is.True, err);

    // Advance 6 seconds (60m traveled, 60 Eitr consumed -> 45 Eitr remaining)
    var midTicks = startTicks + System.TimeSpan.FromSeconds(6).Ticks;
    sim.ServerStep(midTicks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(car.ConsumedDistance, Is.EqualTo(60f).Within(0.5f));
    Assert.That(car.OnboardEitr, Is.EqualTo(45f).Within(0.5f));

    // Simulate save & reload into a fresh RailNetworkSimulationCore
    var snapshot = sim.ExportSnapshot();
    var reloaded = new RailNetworkSimulationCore();
    reloaded.ImportSnapshot(snapshot);

    // Advance past arrival (12s total -> 100m total, only 40m remaining = 40 Eitr)
    var arrivalTicks = startTicks + System.TimeSpan.FromSeconds(12).Ticks;
    reloaded.ServerStep(arrivalTicks, 0.25f, 10f, 5f, in fuelConfig);

    var reloadedCar = reloaded.Cars["midtrip_car"];
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(reloadedCar.CurrentStationId, Is.EqualTo(stationB));
    Assert.That(reloadedCar.OnboardEitr, Is.GreaterThan(0f));
    Assert.That(reloadedCar.ConsumedDistance, Is.EqualTo(0f));
  }

  [Test]
  public void SaveAndReloadDuringMultiHopDwell_ResumesRemainingItineraryLegs()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);
    var stationC = "station_c";
    sim.Graph.AddOrUpdateStation(new VehicleStationData(stationC, "Gamma", new Vector3(200f, 0f, 0f), 0f), out _);
    sim.Graph.AddOrUpdateLine(
      "line_bc",
      stationB,
      stationC,
      new List<Vector3> { new(133f, 0f, 0f), new(166f, 0f, 0f) },
      out _,
      out _);

    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var car = new RailCarState
    {
      CarId = "multihop_car",
      Name = "MultiHop",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      Speed = 10f
    };
    sim.RegisterOrUpdateCar(car);

    var startTicks = 10_000_000L;
    Assert.That(sim.DispatchCarToStation(car.CarId, stationC, startTicks, false, 10f, 5f, in fuelConfig, out _, out var err), Is.True, err);

    // Arrive at intermediate station B -> enters dwell (Docked with remaining leg B -> C)
    var arriveBTicks = startTicks + System.TimeSpan.FromSeconds(11).Ticks;
    sim.ServerStep(arriveBTicks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo(stationB));
    Assert.That(car.ItineraryStationIds.Count, Is.GreaterThan(car.CurrentLegIndex + 1));

    // Save & reload during dwell
    var snapshot = sim.ExportSnapshot();
    var reloaded = new RailNetworkSimulationCore();
    reloaded.ImportSnapshot(snapshot);

    // First ServerStep after reload resumes the remaining leg B -> C
    reloaded.ServerStep(arriveBTicks + 1_000_000L, 0.25f, 10f, 5f, in fuelConfig);
    var reloadedCar = reloaded.Cars["multihop_car"];
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(reloadedCar.ActiveLineId, Is.EqualTo("line_bc"));
  }

  [Test]
  public void TrySyncCarFromZdo_AllowsZeroCapacityAndClampsStoredFuelAndEitr()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out _);
    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "clamp_car",
      Name = "Clamp Car",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      OnboardEitr = 500f,
      OnboardEitrCapacity = 500f,
      LocalWoodFuel = 200f,
      LocalWoodCapacity = 200f,
      ZdoUserId = 10L,
      ZdoId = 20u
    });

    var snapshot = new RailCarZdoSnapshot
    {
      CarId = "clamp_car",
      Position = new Vector3(0f, 0f, 0f),
      ZdoUserId = 10L,
      ZdoId = 20u,
      PieceCount = 5
    };

    // Lowering to 50 Eitr and 100 Wood clamps both stored values
    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot, 12f, 100f, 50f, 50f), Is.True);
    Assert.That(sim.Cars["clamp_car"].OnboardEitrCapacity, Is.EqualTo(50f));
    Assert.That(sim.Cars["clamp_car"].OnboardEitr, Is.EqualTo(50f));
    Assert.That(sim.Cars["clamp_car"].LocalWoodCapacity, Is.EqualTo(100f));
    Assert.That(sim.Cars["clamp_car"].LocalWoodFuel, Is.EqualTo(100f));

    // Zero capacity is honored (disables onboard capacitor / firebox)
    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot, 12f, 0f, 0f, 50f), Is.True);
    Assert.That(sim.Cars["clamp_car"].OnboardEitrCapacity, Is.EqualTo(0f));
    Assert.That(sim.Cars["clamp_car"].OnboardEitr, Is.EqualTo(0f));
    Assert.That(sim.Cars["clamp_car"].LocalWoodCapacity, Is.EqualTo(0f));
    Assert.That(sim.Cars["clamp_car"].LocalWoodFuel, Is.EqualTo(0f));
  }
}
