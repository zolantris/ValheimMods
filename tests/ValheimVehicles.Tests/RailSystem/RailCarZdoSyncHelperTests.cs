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
}
