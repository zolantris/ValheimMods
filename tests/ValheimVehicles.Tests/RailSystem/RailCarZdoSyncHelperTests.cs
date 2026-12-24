using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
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
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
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

    // Advance past ExitingDock + 4.8s moving (60m total traveled, 60 Eitr consumed -> 45 Eitr remaining)
    var midTicks = startTicks + System.TimeSpan.FromSeconds(car.ExitingDurationSeconds + 4.8f).Ticks;
    sim.ServerStep(midTicks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(car.ConsumedDistance, Is.EqualTo(60f).Within(0.5f));
    Assert.That(car.OnboardEitr, Is.EqualTo(45f).Within(0.5f));

    // Simulate save & reload into a fresh RailNetworkSimulationCore
    var snapshot = sim.ExportSnapshot();
    var reloaded = new RailNetworkSimulationCore();
    reloaded.ImportSnapshot(snapshot);

    // Advance past arrival -> enters EnteringDock then Docked
    var arrivalTicks = midTicks + System.TimeSpan.FromSeconds(6).Ticks;
    reloaded.ServerStep(arrivalTicks, 0.25f, 10f, 5f, in fuelConfig);

    var reloadedCar = reloaded.Cars["midtrip_car"];
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(reloadedCar.CurrentStationId, Is.EqualTo(stationB));
    reloaded.ServerStep(arrivalTicks + System.TimeSpan.FromSeconds(reloadedCar.DockingDurationSeconds + 0.1f).Ticks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));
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

    // Arrive at intermediate station B -> enters EnteringDock, then Docked dwell (with remaining leg B -> C)
    var arriveBTicks = startTicks + System.TimeSpan.FromSeconds(car.ExitingDurationSeconds + 11).Ticks;
    sim.ServerStep(arriveBTicks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo(stationB));
    var dockedBTicks = arriveBTicks + System.TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks;
    sim.ServerStep(dockedBTicks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.ItineraryStationIds.Count, Is.GreaterThan(car.CurrentLegIndex + 1));

    // Save & reload during dwell
    var snapshot = sim.ExportSnapshot();
    var reloaded = new RailNetworkSimulationCore();
    reloaded.ImportSnapshot(snapshot);

    // First ServerStep after reload resumes the remaining leg B -> C (starts with ExitingDock)
    reloaded.ServerStep(dockedBTicks + 1_000_000L, 0.25f, 10f, 5f, in fuelConfig);
    var reloadedCar = reloaded.Cars["multihop_car"];
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.ExitingDock));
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

  [Test]
  public void BuildAndRestoreTripState_MidRouteCarResumesAcrossServerRestartEvenIfClockResets()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);
    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "express_1",
      Name = "Express 1",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      Speed = 10f
    });

    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var tDepart = 10_000_000_000L;
    Assert.That(
      sim.DispatchCarToStation("express_1", stationB, tDepart, false, 10f, 5f, in fuelConfig, out _, out _),
      Is.True);

    // Save halfway into a ~100m trip (~50m progress, ~50% complete).
    var expressCar = sim.Cars["express_1"];
    var tSave = tDepart + System.TimeSpan.FromSeconds(expressCar.ExitingDurationSeconds + 3.8f).Ticks;
    sim.ServerStep(tSave, 0.25f, 10f, 5f, in fuelConfig);
    var tripData = RailCarZdoSyncHelper.BuildTripPersistenceData(expressCar, tSave);
    Assert.That(tripData, Is.Not.Null);
    Assert.That(tripData!.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(tripData.ActiveLineId, Is.EqualTo("line_ab"));
    Assert.That(tripData.ProgressDistance, Is.EqualTo(50f).Within(0.1f));
    Assert.That(tripData.ProgressFraction, Is.GreaterThan(0.4f).And.LessThan(0.6f));

    // Simulate server restart where the world clock starts at a lower tick value (e.g. 500L).
    var restarted = CreateTwoStationNetwork(out _, out _);
    var snapshot = new RailCarZdoSnapshot
    {
      CarId = "express_1",
      PersistedStationId = stationA,
      Position = new Vector3(50f, 0f, 0f),
      ZdoUserId = 7L,
      ZdoId = 8u
    };
    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(restarted, in snapshot, 10f, 200f, 0f, 50f), Is.True);

    var tRestart = 500L;
    var restoredCar = restarted.Cars["express_1"];
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(restarted, restoredCar, tripData, tRestart), Is.True);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(restoredCar.ActiveLineId, Is.EqualTo("line_ab"));
    Assert.That(restoredCar.StopProgressDistance, Is.EqualTo(50f).Within(0.1f));
    Assert.That(restoredCar.DepartureTicks, Is.EqualTo(tRestart));

    // Advancing 6 more seconds finishes the remaining ~50m and enters Docking -> Docked at Station B (not reverting to Station A!).
    var tArrive = tRestart + System.TimeSpan.FromSeconds(6).Ticks;
    restarted.ServerStep(tArrive, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(restoredCar.CurrentStationId, Is.EqualTo(stationB));
    restarted.ServerStep(tArrive + System.TimeSpan.FromSeconds(restoredCar.DockingDurationSeconds + 0.1f).Ticks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(restoredCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(restoredCar.CurrentStationId, Is.EqualTo(stationB));
  }

  [Test]
  public void TryRestoreTripState_WhenActiveLineMissing_LeavesCarStoppedAndOrphanedInsteadOfRushingToStationA()
  {
    var restarted = new RailNetworkSimulationCore();
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("station_a", "Alpha", new Vector3(0f, 0f, 0f)), out _);
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("station_b", "Beta", new Vector3(100f, 0f, 0f)), out _);
    // Note: line_ab does NOT exist on reload.

    var snapshot = new RailCarZdoSnapshot
    {
      CarId = "orphaned_1",
      PersistedStationId = "station_a",
      Position = new Vector3(50f, 0f, 0f),
      ZdoUserId = 1L,
      ZdoId = 2u
    };
    Assert.That(RailCarZdoSyncHelper.TrySyncCarFromZdo(restarted, in snapshot, 10f, 200f, 0f, 50f), Is.True);

    var savedTrip = new RailCarTripPersistenceData
    {
      Status = RailCarStatus.Moving,
      ActiveLineId = "line_ab",
      CurrentStationId = "station_a",
      ProgressDistance = 50f,
      LineLength = 100f
    };

    var car = restarted.Cars["orphaned_1"];
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(restarted, car, savedTrip, 1000L), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
    Assert.That(car.ActiveLineId, Is.Empty);
    Assert.That(car.CurrentStationId, Is.Empty);
    Assert.That(car.ItineraryStationIds, Is.Empty);
  }

  [Test]
  public void TryRestoreTripState_WhenActiveLineMissing_ReattachesToNearbyExistingRoute()
  {
    var restarted = new RailNetworkSimulationCore();
    restarted.Graph.MinPylonTowersPerLine = 1;
    restarted.Graph.AddOrUpdateStation(
      new VehicleStationData("station_a", "Alpha", Vector3.zero, dockOffset: Vector3.zero),
      out _);
    restarted.Graph.AddOrUpdateStation(
      new VehicleStationData("station_b", "Beta", new Vector3(100f, 0f, 0f), dockOffset: Vector3.zero),
      out _);
    restarted.Graph.AddOrUpdateLine(
      "line_replacement",
      "station_a",
      "station_b",
      new[] { new Vector3(50f, 0f, 0f) },
      out _,
      out _);

    var car = new RailCarState
    {
      CarId = "reconnected_1",
      Status = RailCarStatus.Stopped,
      CurrentStationId = string.Empty,
      ZdoUserId = 1L,
      ZdoId = 2u
    };
    restarted.RegisterOrUpdateCar(car);

    var savedTrip = new RailCarTripPersistenceData
    {
      Status = RailCarStatus.Moving,
      ActiveLineId = "removed_line",
      CurrentStationId = "station_a",
      ProgressDistance = 50f,
      LineLength = 100f,
      ItineraryStationIds = new List<string> { "station_a", "station_b" },
      CurrentLegIndex = 0
    };

    Assert.That(
      RailCarZdoSyncHelper.TryRestoreTripState(
        restarted,
        car,
        savedTrip,
        1000L,
        new Vector3(50f, 0f, 0f),
        50f),
      Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
      Assert.That(car.ActiveLineId, Is.EqualTo("line_replacement"));
      Assert.That(car.StopProgressDistance, Is.EqualTo(50f).Within(1f));
      Assert.That(car.ItineraryStationIds, Has.Count.EqualTo(2));
    });
  }

  [Test]
  public void TryReconnectCarToNearbyLine_AllowsDirectDispatchToRouteEndpoint()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 1;
    sim.Graph.AddOrUpdateStation(
      new VehicleStationData("A", "Alpha", Vector3.zero, dockOffset: Vector3.zero),
      out _);
    sim.Graph.AddOrUpdateStation(
      new VehicleStationData("B", "Beta", new Vector3(100f, 0f, 0f), dockOffset: Vector3.zero),
      out _);
    sim.Graph.AddOrUpdateLine(
      "L1",
      "A",
      "B",
      new[] { new Vector3(50f, 0f, 0f) },
      out _,
      out _);

    var car = new RailCarState
    {
      CarId = "orphan",
      Status = RailCarStatus.Stopped,
      CurrentStationId = string.Empty,
      Speed = 10f
    };
    sim.RegisterOrUpdateCar(car);

    Assert.That(
      sim.TryReconnectCarToNearbyLine(
        "orphan",
        new Vector3(50f, 0f, 0f),
        50f,
        out var line,
        out var progress,
        out var error),
      Is.True,
      error);
    Assert.Multiple(() =>
    {
      Assert.That(line?.LineId, Is.EqualTo("L1"));
      Assert.That(progress, Is.EqualTo(50f).Within(1f));
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
      Assert.That(car.ActiveLineId, Is.EqualTo("L1"));
    });

    var fuel = new RailFuelConfig { RequireFuel = false };
    Assert.That(
      sim.DispatchCarToStation(
        "orphan",
        "B",
        1000L,
        false,
        10f,
        2f,
        in fuel,
        out _,
        out var dispatchError),
      Is.True,
      dispatchError);
    Assert.That(car.ActiveLineId, Is.EqualTo("L1"));
  }

  [Test]
  public void BuildAndRestoreTripState_HandlesNullDockedFractionFallbackAndSpecialStatuses()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);

    // Null / plain docked car produces null persistence payload
    Assert.That(RailCarZdoSyncHelper.BuildTripPersistenceData(null, 0L), Is.Null);
    var dockedCar = new RailCarState { CarId = "d1", CurrentStationId = stationA, Status = RailCarStatus.Docked };
    Assert.That(RailCarZdoSyncHelper.BuildTripPersistenceData(dockedCar, 0L), Is.Null);

    // Null guards on TryRestoreTripState
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(null, dockedCar, new RailCarTripPersistenceData(), 0L), Is.False);
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, null, new RailCarTripPersistenceData(), 0L), Is.False);
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, dockedCar, null, 0L), Is.False);
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, dockedCar, new RailCarTripPersistenceData { Status = RailCarStatus.Docked }, 0L), Is.False);

    // ProgressFraction fallback when ProgressDistance == 0
    var fracTrip = new RailCarTripPersistenceData
    {
      Status = RailCarStatus.Docked, // coerces to Moving when ActiveLineId is set
      ActiveLineId = "line_ab",
      Direction = RailTravelDirection.Forward,
      Speed = float.NaN,
      LineLength = float.NaN,
      ProgressDistance = 0f,
      ProgressFraction = 0.25f,
      ConsumedDistance = float.NaN,
      CurrentStationId = stationA,
      ItineraryStationIds = new List<string> { stationA, stationB }
    };
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, dockedCar, fracTrip, 5000L), Is.True);
    Assert.That(dockedCar.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(dockedCar.StopProgressDistance, Is.EqualTo(sim.Graph.Lines["line_ab"].CachedArcLength * 0.25f).Within(0.1f));

    // Stopped / OutOfFuel without active line
    var stoppedTrip = new RailCarTripPersistenceData
    {
      Status = RailCarStatus.OutOfFuel,
      CurrentStationId = "deleted_station"
    };
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, dockedCar, stoppedTrip, 5000L), Is.True);
    Assert.That(dockedCar.Status, Is.EqualTo(RailCarStatus.OutOfFuel));
    Assert.That(dockedCar.CurrentStationId, Is.Empty);

    var waitingTrip = new RailCarTripPersistenceData
    {
      Status = RailCarStatus.WaitingForPower,
      CurrentStationId = stationA
    };
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, dockedCar, waitingTrip, 5000L), Is.True);
    Assert.That(dockedCar.Status, Is.EqualTo(RailCarStatus.WaitingForPower));
    Assert.That(dockedCar.CurrentStationId, Is.EqualTo(stationA));

    // Docked with pending multi-hop itinerary
    var itineraryCar = new RailCarState
    {
      CarId = "itinerary_car",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      ItineraryStationIds = new List<string> { stationA, stationB },
      CurrentLegIndex = 0,
      IsAutoDispatch = true,
      Speed = float.NaN,
      LineLength = float.NaN,
      ConsumedDistance = float.NaN
    };
    var itineraryData = RailCarZdoSyncHelper.BuildTripPersistenceData(itineraryCar, 100L);
    Assert.That(itineraryData, Is.Not.Null);
    Assert.That(itineraryData!.Speed, Is.EqualTo(12f));

    var restoredItineraryCar = new RailCarState { CarId = "itinerary_car" };
    Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(sim, restoredItineraryCar, itineraryData, 200L), Is.True);
    Assert.That(restoredItineraryCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(restoredItineraryCar.ItineraryStationIds, Has.Count.EqualTo(2));
  }

  private static RailNetworkSimulationCore CreateThreeStationLoopNetwork(
    out string stationA,
    out string stationB,
    out string stationC)
  {
    var sim = CreateTwoStationNetwork(out stationA, out stationB);
    stationC = "station_c";
    sim.Graph.AddOrUpdateStation(new VehicleStationData(stationC, "Gamma", new Vector3(200f, 0f, 0f), 0f), out _);
    sim.Graph.AddOrUpdateLine(
      "line_bc",
      stationB,
      stationC,
      new List<Vector3> { new(133f, 0f, 0f), new(166f, 0f, 0f) },
      out _,
      out _);
    return sim;
  }

  private static RailPlatformSchedule CreateRepeatedHubSchedule(
    string stationA,
    string stationB,
    string stationC,
    float minDwellSeconds = 2f)
  {
    return new RailPlatformSchedule
    {
      Enabled = true,
      Mode = RailScheduleMode.TimetableLoop,
      Stops = new List<RailScheduleStop>
      {
        new() { StationId = stationA, MinDwellSeconds = minDwellSeconds, MaxDwellSeconds = 60f, RequireLogisticsIdle = false },
        new() { StationId = stationB, MinDwellSeconds = minDwellSeconds, MaxDwellSeconds = 60f, RequireLogisticsIdle = false },
        new() { StationId = stationA, MinDwellSeconds = minDwellSeconds, MaxDwellSeconds = 60f, RequireLogisticsIdle = false },
        new() { StationId = stationC, MinDwellSeconds = minDwellSeconds, MaxDwellSeconds = 60f, RequireLogisticsIdle = false }
      }
    };
  }

  private static RailCarState ReloadCarViaZdoJson(
    RailNetworkSimulationCore sourceSim,
    RailNetworkSimulationCore targetSim,
    RailCarState sourceCar,
    long saveTicks,
    long reloadTicks)
  {
    var scheduleJson = RailScheduleSerializer.SerializeSchedule(sourceCar.Schedule, null, false);
    var scheduleEnabled = sourceCar.Schedule.Enabled;
    var tripData = RailCarZdoSyncHelper.BuildTripPersistenceData(sourceSim, sourceCar, saveTicks);
    var tripJson = tripData != null ? RailJsonSerializer.Serialize(tripData, false) : string.Empty;

    var snapshot = new RailCarZdoSnapshot
    {
      CarId = sourceCar.CarId,
      VehicleName = sourceCar.Name,
      PersistedStationId = sourceCar.CurrentStationId,
      Position = Vector3.zero,
      ZdoUserId = 100L,
      ZdoId = 1u,
      PieceCount = 10,
      HeightOffset = sourceCar.HeightOffset,
      StationDockOffset = sourceCar.StationDockOffset,
      YawSmoothingSeconds = sourceCar.YawSmoothingSeconds,
      VerticalAlignMode = sourceCar.VerticalAlignMode,
      UseMinHeight = sourceCar.UseMinHeight,
      MinHeight = sourceCar.MinHeight,
      DisableDamageColliders = sourceCar.DisableDamageColliders
    };

    RailCarZdoSyncHelper.TrySyncCarFromZdo(targetSim, in snapshot, 12f, 200f, 500f, 50f);
    var reloadedCar = targetSim.Cars[sourceCar.CarId];

    Assert.That(RailScheduleSerializer.TryDeserializeSchedule(scheduleJson, out var restoredSchedule, out _, out _), Is.True);
    restoredSchedule.Enabled = scheduleEnabled;
    reloadedCar.Schedule = restoredSchedule;

    if (!string.IsNullOrEmpty(tripJson))
    {
      var restoredTrip = RailJsonSerializer.Deserialize<RailCarTripPersistenceData>(tripJson);
      Assert.That(RailCarZdoSyncHelper.TryRestoreTripState(targetSim, reloadedCar, restoredTrip, reloadTicks), Is.True);
    }

    return reloadedCar;
  }

  [Test]
  public void Schedule_SaveAndReloadMidExitingDock_PreservesPositionAndResumesSchedule()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var car = new RailCarState
    {
      CarId = "sched_exit",
      Name = "SchedExit",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      Speed = 10f,
      CarBoundsWidth = 6f,
      CarBoundsHeight = 5f,
      CarBoundsLength = 10f,
      CarBoundsMinY = -1f,
      HullLocalReferenceOffset = new Vector3(1.5f, 0.5f, -2f),
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 1f)
    };
    car.Schedule.ActiveStopIndex = 2; // At second A stop -> next scheduled stop is C (index 3)
    car.Schedule.DockedSinceTicks = 1_000_000L;
    sim.RegisterOrUpdateCar(car);

    var t0 = 1_000_000L + TimeSpan.FromSeconds(2f).Ticks;
    sim.ServerStep(t0, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.Schedule.ActiveStopIndex, Is.EqualTo(3));

    // Save mid-ExitingDock
    var saveTicks = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds * 0.5f).Ticks;
    var poseEvaluatorBefore = new RailCarMovementDriverCore();
    Assert.That(poseEvaluatorBefore.TryEvaluateAuthoritativePose(
      car, sim.Graph, sim.Cars.Values, saveTicks, 0f, null, 0f, 0f, 0f, out var poseBefore), Is.True);

    var reloadedSim = CreateThreeStationLoopNetwork(out _, out _, out _);
    var reloadTicks = 500_000L; // Clock reset on server restart
    var reloadedCar = ReloadCarViaZdoJson(sim, reloadedSim, car, saveTicks, reloadTicks);

    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(reloadedCar.Schedule.ActiveStopIndex, Is.EqualTo(3));

    var poseEvaluatorAfter = new RailCarMovementDriverCore();
    Assert.That(poseEvaluatorAfter.TryEvaluateAuthoritativePose(
      reloadedCar, reloadedSim.Graph, reloadedSim.Cars.Values, reloadTicks, 0f, null, 0f, 0f, 0f, out var poseAfter), Is.True);
    Assert.That(Vector3.Distance(poseBefore.Position, poseAfter.Position), Is.LessThan(0.01f));
    Assert.That(Quaternion.Angle(poseBefore.Rotation, poseAfter.Rotation), Is.LessThan(0.1f));

    // Continue simulation through ExitingDock -> Moving -> EnteringDock -> Docked at C
    var t = reloadTicks;
    for (var i = 0; i < 240 && !(reloadedCar.Status == RailCarStatus.Docked && reloadedCar.CurrentStationId == stationC); i++)
    {
      t += TimeSpan.FromSeconds(0.25f).Ticks;
      reloadedSim.ServerStep(t, 0.25f, 10f, 0.5f, in fuelConfig, scheduleConfig: schedConfig);
    }

    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(reloadedCar.CurrentStationId, Is.EqualTo(stationC));
    Assert.That(reloadedCar.Schedule.ActiveStopIndex, Is.EqualTo(3));
  }

  [Test]
  public void Schedule_SaveAndReloadMidRoute_PreservesPositionAndActiveStopIndex()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var car = new RailCarState
    {
      CarId = "sched_move",
      Name = "SchedMove",
      CurrentStationId = stationB,
      Status = RailCarStatus.Docked,
      Speed = 10f,
      HullLocalReferenceOffset = new Vector3(0.75f, 0f, 1.25f),
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 1f)
    };
    car.Schedule.ActiveStopIndex = 1; // At B -> next stop is index 2 (second A)
    car.Schedule.DockedSinceTicks = 1_000_000L;
    sim.RegisterOrUpdateCar(car);

    var t = 1_000_000L + TimeSpan.FromSeconds(2f).Ticks;
    sim.ServerStep(t, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(car.Schedule.ActiveStopIndex, Is.EqualTo(2));

    // Advance into Moving
    t += TimeSpan.FromSeconds(car.ExitingDurationSeconds + 4f).Ticks;
    sim.ServerStep(t, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));

    var poseEvaluatorBefore = new RailCarMovementDriverCore();
    Assert.That(poseEvaluatorBefore.TryEvaluateAuthoritativePose(
      car, sim.Graph, sim.Cars.Values, t, 0f, null, 0f, 0f, 0f, out var poseBefore), Is.True);

    var reloadedSim = CreateThreeStationLoopNetwork(out _, out _, out _);
    var reloadTicks = 100L;
    var reloadedCar = ReloadCarViaZdoJson(sim, reloadedSim, car, t, reloadTicks);

    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(reloadedCar.Schedule.ActiveStopIndex, Is.EqualTo(2));

    var poseEvaluatorAfter = new RailCarMovementDriverCore();
    Assert.That(poseEvaluatorAfter.TryEvaluateAuthoritativePose(
      reloadedCar, reloadedSim.Graph, reloadedSim.Cars.Values, reloadTicks, 0f, null, 0f, 0f, 0f, out var poseAfter), Is.True);
    Assert.That(Vector3.Distance(poseBefore.Position, poseAfter.Position), Is.LessThan(0.01f));

    // Arrive at A (stop index 2), dwell, and verify schedule dispatches to C (index 3), NOT back to B (index 1)
    var rt = reloadTicks;
    for (var i = 0; i < 120 && reloadedCar.Schedule.ActiveStopIndex == 2; i++)
    {
      rt += TimeSpan.FromSeconds(0.25f).Ticks;
      reloadedSim.ServerStep(rt, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    }

    Assert.That(reloadedCar.Schedule.ActiveStopIndex, Is.EqualTo(3));
    Assert.That(RailMotionTimeline.GetDestinationStationId(reloadedCar), Is.EqualTo(stationC));
  }

  [Test]
  public void Schedule_SaveAndReloadMidEnteringDock_PreservesPositionAndResumesSchedule()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var car = new RailCarState
    {
      CarId = "sched_enter",
      Name = "SchedEnter",
      CurrentStationId = stationB,
      Status = RailCarStatus.Docked,
      Speed = 10f,
      HullLocalReferenceOffset = new Vector3(-1f, 0.2f, 0.5f),
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 1f)
    };
    car.Schedule.ActiveStopIndex = 1; // At B -> dispatches to A (index 2)
    car.Schedule.DockedSinceTicks = 1_000_000L;
    sim.RegisterOrUpdateCar(car);

    var t = 1_000_000L + TimeSpan.FromSeconds(2f).Ticks;
    sim.ServerStep(t, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    t += TimeSpan.FromSeconds(car.ExitingDurationSeconds + 11f).Ticks;
    sim.ServerStep(t, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(car.CurrentStationId, Is.EqualTo(stationA));

    // Save mid-EnteringDock
    var saveTicks = t + TimeSpan.FromSeconds(car.DockingDurationSeconds * 0.5f).Ticks;
    var poseEvaluatorBefore = new RailCarMovementDriverCore();
    Assert.That(poseEvaluatorBefore.TryEvaluateAuthoritativePose(
      car, sim.Graph, sim.Cars.Values, saveTicks, 0f, null, 0f, 0f, 0f, out var poseBefore), Is.True);

    var reloadedSim = CreateThreeStationLoopNetwork(out _, out _, out _);
    var reloadTicks = 200L;
    var reloadedCar = ReloadCarViaZdoJson(sim, reloadedSim, car, saveTicks, reloadTicks);

    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.EnteringDock));
    Assert.That(reloadedCar.Schedule.ActiveStopIndex, Is.EqualTo(2));

    var poseEvaluatorAfter = new RailCarMovementDriverCore();
    Assert.That(poseEvaluatorAfter.TryEvaluateAuthoritativePose(
      reloadedCar, reloadedSim.Graph, reloadedSim.Cars.Values, reloadTicks, 0f, null, 0f, 0f, 0f, out var poseAfter), Is.True);
    Assert.That(Vector3.Distance(poseBefore.Position, poseAfter.Position), Is.LessThan(0.01f));

    // Finish EnteringDock, dwell at A (stop 2), and dispatch to C (stop 3)
    var rt = reloadTicks;
    for (var i = 0; i < 40 && reloadedCar.Schedule.ActiveStopIndex == 2; i++)
    {
      rt += TimeSpan.FromSeconds(0.25f).Ticks;
      reloadedSim.ServerStep(rt, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    }

    Assert.That(reloadedCar.Schedule.ActiveStopIndex, Is.EqualTo(3));
    Assert.That(RailMotionTimeline.GetDestinationStationId(reloadedCar), Is.EqualTo(stationC));
  }

  [Test]
  public void Schedule_SaveAndReloadDockedMidDwell_PreservesElapsedDwellAndCooldownAcrossClockReset()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 10f
    };

    var car = new RailCarState
    {
      CarId = "sched_dwell",
      Name = "SchedDwell",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      Speed = 10f,
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 30f)
    };
    car.Schedule.ActiveStopIndex = 2; // Second A stop
    car.Schedule.DockedSinceTicks = 10_000_000L;
    car.Schedule.LastDispatchTicks = 10_000_000L;
    sim.RegisterOrUpdateCar(car);

    // Save at 25s elapsed of 30s dwell
    var saveTicks = 10_000_000L + TimeSpan.FromSeconds(25f).Ticks;
    var reloadedSim = CreateThreeStationLoopNetwork(out _, out _, out _);
    var reloadTicks = 1_000_000L; // Clock reset to 0.1s
    var reloadedCar = ReloadCarViaZdoJson(sim, reloadedSim, car, saveTicks, reloadTicks);

    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(reloadedCar.Schedule.ActiveStopIndex, Is.EqualTo(2));

    // At +2s (total 27s < 30s), should still be dwelling
    reloadedSim.ServerStep(reloadTicks + TimeSpan.FromSeconds(2f).Ticks, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));

    // At +6s (total 31s >= 30s), should dispatch to C (index 3) without waiting another 30s
    reloadedSim.ServerStep(reloadTicks + TimeSpan.FromSeconds(6f).Ticks, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(reloadedCar.Schedule.ActiveStopIndex, Is.EqualTo(3));
    Assert.That(RailMotionTimeline.GetDestinationStationId(reloadedCar), Is.EqualTo(stationC));
  }

  [Test]
  public void Schedule_SaveAndReloadDuringMultiHopDwell_ViaZdoTripState_ResumesRemainingLegs()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var car = new RailCarState
    {
      CarId = "multihop_zdo",
      Name = "MultiHopZdo",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      Speed = 10f,
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 1f)
    };
    car.Schedule.ActiveStopIndex = 3; // Dispatched to C via B
    sim.RegisterOrUpdateCar(car);

    var startTicks = 10_000_000L;
    Assert.That(sim.DispatchCarToStation(car.CarId, stationC, startTicks, true, 10f, 5f, in fuelConfig, out _, out var err), Is.True, err);

    var arriveBTicks = startTicks + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 11f).Ticks;
    sim.ServerStep(arriveBTicks, 0.25f, 10f, 5f, in fuelConfig);
    var dockedBTicks = arriveBTicks + TimeSpan.FromSeconds(car.DockingDurationSeconds + 0.1f).Ticks;
    sim.ServerStep(dockedBTicks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(car.CurrentStationId, Is.EqualTo(stationB));

    // Save 2s into the 5s multi-hop dwell
    var saveTicks = dockedBTicks + TimeSpan.FromSeconds(2f).Ticks;
    var reloadedSim = CreateThreeStationLoopNetwork(out _, out _, out _);
    var reloadTicks = 500_000L;
    var reloadedCar = ReloadCarViaZdoJson(sim, reloadedSim, car, saveTicks, reloadTicks);

    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(reloadedCar.ItineraryStationIds, Has.Count.EqualTo(3));
    Assert.That(reloadedCar.CurrentLegIndex, Is.EqualTo(1));

    // At +1s (2s remaining), still dwelling
    reloadedSim.ServerStep(reloadTicks + TimeSpan.FromSeconds(1f).Ticks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));

    // At +3.5s (dwell complete), resumes leg B -> C
    reloadedSim.ServerStep(reloadTicks + TimeSpan.FromSeconds(3.5f).Ticks, 0.25f, 10f, 5f, in fuelConfig);
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(reloadedCar.ActiveLineId, Is.EqualTo("line_bc"));
  }

  [Test]
  public void Schedule_SaveAndReloadManualOverridePaused_PreservesPausedState()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var car = new RailCarState
    {
      CarId = "sched_paused",
      Name = "SchedPaused",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      Speed = 10f,
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 1f)
    };
    sim.RegisterOrUpdateCar(car);

    var t = 1_000_000L;
    Assert.That(sim.DispatchCarToStation(car.CarId, stationB, t, false, 10f, 1f, in fuelConfig, out _, out _), Is.True);
    Assert.That(sim.StopCar(car.CarId, t + 1000L), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
    Assert.That(car.Schedule.ManualOverridePaused, Is.True);

    var reloadedSim = CreateThreeStationLoopNetwork(out _, out _, out _);
    var reloadedCar = ReloadCarViaZdoJson(sim, reloadedSim, car, t + 1000L, 500L);
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Stopped));
    Assert.That(reloadedCar.Schedule.ManualOverridePaused, Is.True);

    // Resume manually -> arrives at B, stays paused because ManualOverridePaused was preserved
    Assert.That(reloadedSim.ResumeCar(reloadedCar.CarId, 500L, in fuelConfig, out _), Is.True);
    var rt = 500L;
    for (var i = 0; i < 160 && reloadedCar.Status != RailCarStatus.Docked; i++)
    {
      rt += TimeSpan.FromSeconds(0.25f).Ticks;
      reloadedSim.ServerStep(rt, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    }
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));
    reloadedSim.ServerStep(rt + TimeSpan.FromSeconds(5f).Ticks, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Docked));
    Assert.That(reloadedCar.Schedule.ManualOverridePaused, Is.True);
  }

  [Test]
  public void RegisterOrUpdateCar_DoesNotClobberActiveTrip_WhenClientSendsBlankDockedRegistration()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var car = new RailCarState
    {
      CarId = "client_clobber_test",
      Name = "Singing Lox-Pie",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      Speed = 10f,
      ZdoUserId = 42L,
      ZdoId = 99u,
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 1f)
    };
    car.Schedule.DockedSinceTicks = 1_000_000L;
    sim.RegisterOrUpdateCar(car);

    var t = 1_000_000L + TimeSpan.FromSeconds(2f).Ticks;
    sim.ServerStep(t, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    t += TimeSpan.FromSeconds(car.ExitingDurationSeconds + 4f).Ticks;
    sim.ServerStep(t, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    var expectedLine = car.ActiveLineId;
    var expectedStopIndex = car.Schedule.ActiveStopIndex;

    // Simulate late-joining client sending blank Docked RailCarState via RequestRegisterCar
    var clientBlank = new RailCarState
    {
      CarId = "client_clobber_test",
      Name = "Singing Lox-Pie",
      CurrentStationId = string.Empty,
      Status = RailCarStatus.Docked,
      Speed = 12f,
      ZdoUserId = 42L,
      ZdoId = 99u
    };
    sim.RegisterOrUpdateCar(clientBlank);

    var updatedCar = sim.Cars["client_clobber_test"];
    Assert.That(updatedCar.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(updatedCar.ActiveLineId, Is.EqualTo(expectedLine));
    Assert.That(updatedCar.Schedule.ActiveStopIndex, Is.EqualTo(expectedStopIndex));
    Assert.That(updatedCar.ItineraryStationIds, Has.Count.GreaterThanOrEqualTo(2));
  }

  [Test]
  public void EvaluateSchedules_ResumesStoppedMidRouteCar_WhenScheduleActiveAndNotManuallyPaused()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);
    var fuelConfig = new RailFuelConfig { RequireFuel = false };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var car = new RailCarState
    {
      CarId = "stopped_mid_route",
      Name = "StoppedMidRoute",
      CurrentStationId = stationA,
      ActiveLineId = "line_ab",
      Direction = RailTravelDirection.Forward,
      Status = RailCarStatus.Stopped,
      Speed = 10f,
      LineLength = sim.Graph.Lines["line_ab"].CachedArcLength,
      StopProgressDistance = 40f,
      ConsumedDistance = 40f,
      IsAutoDispatch = true,
      ItineraryStationIds = new List<string> { stationA, stationB },
      CurrentLegIndex = 0,
      Schedule = new RailPlatformSchedule
      {
        Enabled = true,
        ManualOverridePaused = false,
        Mode = RailScheduleMode.TimetableLoop,
        ActiveStopIndex = 1,
        Stops = new List<RailScheduleStop>
        {
          new() { StationId = stationA, MinDwellSeconds = 1f, MaxDwellSeconds = 30f, RequireLogisticsIdle = false },
          new() { StationId = stationB, MinDwellSeconds = 1f, MaxDwellSeconds = 30f, RequireLogisticsIdle = false }
        }
      }
    };
    sim.RegisterOrUpdateCar(car);

    sim.ServerStep(1_000_000L, 0.25f, 10f, 1f, in fuelConfig, scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(car.Schedule.LastStatusReason, Is.EqualTo("Resumed mid-route"));
  }

  [Test]
  public void Schedule_SaveAndReloadMidRouteWithFuelRequired_PreservesOnboardEitrAndDoesNotFalseTriggerOutOfFuel()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    sim.Graph.Stations[stationA].PowerNetworkId = "net_a";
    var fuelConfig = new RailFuelConfig
    {
      RequireFuel = true,
      RequireEitrForAutoTravel = true,
      EitrCostPerMeter = 0.5f,
      WoodFuelPerMeter = 0f
    };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var stationEnergy = 800f;
    var car = new RailCarState
    {
      CarId = "fuel_reload_car",
      Name = "FuelReloadCar",
      CurrentStationId = stationA,
      Status = RailCarStatus.Docked,
      Speed = 10f,
      OnboardEitrCapacity = 500f,
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 1f)
    };
    car.Schedule.DockedSinceTicks = 1_000_000L;
    sim.RegisterOrUpdateCar(car);

    var t = 1_000_000L + TimeSpan.FromSeconds(2f).Ticks;
    sim.ServerStep(
      t,
      0.25f,
      10f,
      1f,
      in fuelConfig,
      getAvailableStationEnergy: _ => stationEnergy,
      consumeStationEnergy: (_, amt) => stationEnergy -= amt,
      scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.OnboardEitr, Is.GreaterThan(0f));

    // Advance into Moving
    t += TimeSpan.FromSeconds(car.ExitingDurationSeconds + 3f).Ticks;
    sim.ServerStep(
      t,
      0.25f,
      10f,
      1f,
      in fuelConfig,
      getAvailableStationEnergy: _ => stationEnergy,
      consumeStationEnergy: (_, amt) => stationEnergy -= amt,
      scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    var expectedEitr = car.OnboardEitr;

    // Reload via ZDO JSON
    var reloadedSim = CreateThreeStationLoopNetwork(out _, out _, out _);
    reloadedSim.Graph.Stations[stationA].PowerNetworkId = "net_a";
    var reloadedCar = ReloadCarViaZdoJson(sim, reloadedSim, car, t, 500L);
    Assert.That(reloadedCar.OnboardEitr, Is.EqualTo(expectedEitr).Within(0.01f));

    // Step after reload with RequireFuel = true -> must NOT trigger OutOfFuel
    reloadedSim.ServerStep(
      500L + TimeSpan.FromSeconds(1f).Ticks,
      0.25f,
      10f,
      1f,
      in fuelConfig,
      getAvailableStationEnergy: _ => stationEnergy,
      consumeStationEnergy: (_, amt) => stationEnergy -= amt,
      scheduleConfig: schedConfig);
    Assert.That(reloadedCar.Status, Is.EqualTo(RailCarStatus.Moving));
  }

  [Test]
  public void EvaluateSchedules_PollsAndResumesOutOfFuelCar_WhenStationPowerBecomesAvailable()
  {
    var sim = CreateTwoStationNetwork(out var stationA, out var stationB);
    sim.Graph.Stations[stationA].PowerNetworkId = "net_a";
    var fuelConfig = new RailFuelConfig
    {
      RequireFuel = true,
      RequireEitrForAutoTravel = true,
      EitrCostPerMeter = 0.5f,
      WoodFuelPerMeter = 0f
    };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var car = new RailCarState
    {
      CarId = "out_of_fuel_mid_route",
      Name = "Singing Lox-Pie",
      CurrentStationId = stationA,
      ActiveLineId = "line_ab",
      Direction = RailTravelDirection.Forward,
      Status = RailCarStatus.OutOfFuel,
      Speed = 10f,
      LineLength = sim.Graph.Lines["line_ab"].CachedArcLength,
      StopProgressDistance = 40f,
      ConsumedDistance = 40f,
      OnboardEitr = 0f,
      OnboardEitrCapacity = 500f,
      IsAutoDispatch = true,
      ItineraryStationIds = new List<string> { stationA, stationB },
      CurrentLegIndex = 0,
      Schedule = new RailPlatformSchedule
      {
        Enabled = true,
        ManualOverridePaused = false,
        Mode = RailScheduleMode.TimetableLoop,
        ActiveStopIndex = 1,
        Stops = new List<RailScheduleStop>
        {
          new() { StationId = stationA, MinDwellSeconds = 1f, MaxDwellSeconds = 30f, RequireLogisticsIdle = false },
          new() { StationId = stationB, MinDwellSeconds = 1f, MaxDwellSeconds = 30f, RequireLogisticsIdle = false }
        }
      }
    };
    sim.RegisterOrUpdateCar(car);

    // Initially station has 0 energy -> stays OutOfFuel with informative reason
    var stationEnergy = 0f;
    sim.ServerStep(
      1_000_000L,
      0.25f,
      10f,
      1f,
      in fuelConfig,
      getAvailableStationEnergy: _ => stationEnergy,
      consumeStationEnergy: (_, amt) => stationEnergy -= amt,
      scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.OutOfFuel));
    Assert.That(car.Schedule.LastStatusReason, Does.Contain("Eitr"));

    // Station power becomes available (e.g. 800 Eitr storage) -> schedule polls & resumes
    stationEnergy = 800f;
    sim.ServerStep(
      1_000_000L + TimeSpan.FromSeconds(1f).Ticks,
      0.25f,
      10f,
      1f,
      in fuelConfig,
      getAvailableStationEnergy: _ => stationEnergy,
      consumeStationEnergy: (_, amt) => stationEnergy -= amt,
      scheduleConfig: schedConfig);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Moving));
    Assert.That(car.Schedule.LastStatusReason, Is.EqualTo("Resumed mid-route"));
    Assert.That(stationEnergy, Is.LessThan(800f));
  }

  [Test]
  public void EvaluateSchedules_PollsAndResumesWaitingForPowerMultiHopCar_WhenStationPowerBecomesAvailable()
  {
    var sim = CreateThreeStationLoopNetwork(out var stationA, out var stationB, out var stationC);
    sim.Graph.Stations[stationB].PowerNetworkId = "net_b";
    var fuelConfig = new RailFuelConfig
    {
      RequireFuel = true,
      RequireEitrForAutoTravel = true,
      EitrCostPerMeter = 0.5f,
      WoodFuelPerMeter = 0f
    };
    var schedConfig = new RailScheduleConfig
    {
      EnableRailScheduling = true,
      ScheduleEvaluationIntervalSeconds = 0.25f,
      DispatchCooldownSeconds = 1f
    };

    var car = new RailCarState
    {
      CarId = "waiting_power_car",
      Name = "WaitingPowerCar",
      CurrentStationId = stationB,
      Status = RailCarStatus.WaitingForPower,
      Speed = 10f,
      OnboardEitr = 0f,
      OnboardEitrCapacity = 500f,
      IsAutoDispatch = true,
      ItineraryStationIds = new List<string> { stationA, stationB, stationC },
      CurrentLegIndex = 1,
      Schedule = CreateRepeatedHubSchedule(stationA, stationB, stationC, minDwellSeconds: 1f)
    };
    car.Schedule.ActiveStopIndex = 3;
    sim.RegisterOrUpdateCar(car);

    var stationEnergy = 800f;
    sim.ServerStep(
      1_000_000L,
      0.25f,
      10f,
      1f,
      in fuelConfig,
      getAvailableStationEnergy: _ => stationEnergy,
      consumeStationEnergy: (_, amt) => stationEnergy -= amt,
      scheduleConfig: schedConfig);

    Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
    Assert.That(car.ActiveLineId, Is.EqualTo("line_bc"));
    Assert.That(car.Schedule.LastStatusReason, Is.EqualTo("Resumed itinerary leg"));
  }

  [Test]
  public void DestroyStationThenAddNewStationNearby_DoesNotReattachStoppedCar()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st_old", "Old Station", Vector3.zero, 0f), out _);

    var car = new RailCarState
    {
      CarId = "car_detached",
      CurrentStationId = "st_old",
      Status = RailCarStatus.Docked,
      ZdoUserId = 1L,
      ZdoId = 99u
    };
    sim.RegisterOrUpdateCar(car);

    // Destroy old station -> car becomes Stopped and unlinked
    Assert.That(sim.RemoveStationAndResetAffectedCars("st_old", 1000L), Is.True);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
    Assert.That(car.CurrentStationId, Is.Empty);

    // Build a new station nearby (within 50m)
    sim.Graph.AddOrUpdateStation(new VehicleStationData("st_new", "New Station", new Vector3(12f, 0f, 0f), 0f), out _);

    // ZDO hydration near the new station must NOT force the stopped/unlinked car onto the new station
    Assert.That(RailCarZdoSyncHelper.TryAttachUnconnectedCarsNearStation(
      sim,
      "st_new",
      _ => Vector3.zero,
      maxDockingDistance: 50f), Is.False);
    Assert.That(car.CurrentStationId, Is.Empty);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));

    var snapshot = new RailCarZdoSnapshot
    {
      CarId = "car_detached",
      PersistedStationId = string.Empty,
      Position = Vector3.zero,
      ZdoUserId = 1L,
      ZdoId = 99u,
      PieceCount = 5
    };
    RailCarZdoSyncHelper.TrySyncCarFromZdo(sim, in snapshot, 12f, 200f, 500f, 50f);
    Assert.That(car.CurrentStationId, Is.Empty);
    Assert.That(car.Status, Is.EqualTo(RailCarStatus.Stopped));
  }
}
