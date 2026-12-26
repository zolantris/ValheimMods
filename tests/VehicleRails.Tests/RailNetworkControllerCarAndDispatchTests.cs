using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
[NonParallelizable]
public class RailNetworkControllerCarAndDispatchTests : RailNetworkControllerTestBase
{
  private void SetupTwoStationLine(out ZDO carZdo, out string carId)
  {
    Controller.Server_RegisterStation(new VehicleStationData("st_a", "Alpha", Vector3.zero, 0f, "", "default", Vector3.zero), out _);
    Controller.Server_RegisterStation(new VehicleStationData("st_b", "Beta", new Vector3(60f, 0f, 0f), 0f, "", "default", Vector3.zero), out _);
    Controller.Server_AddOrUpdateLine("line_ab", "st_a", "st_b",
      new[] { new Vector3(20f, 0f, 0f), new Vector3(40f, 0f, 0f) }, out _);

    carId = "car_1";
    var carUid = new ZDOID(40, 1);
    carZdo = CreateFakeZdo(carUid, StableHash(PrefabNames.RailVehicle), Vector3.zero, isOwner: false);
    ZdoStrings[(carZdo, RailZdoVars.RailCarId)] = carId;

    Controller.Server_RegisterCar(new RailCarState
    {
      CarId = carId,
      ZdoUserId = carUid.UserID,
      ZdoId = carUid.ID,
      CurrentStationId = "st_a",
      Status = RailCarStatus.Docked,
      OnboardEitr = 500f,
      LocalWoodFuel = 100f
    });
  }

  [Test]
  public void Server_RegisterRenameBoundsSubscribeAndRemoveCar()
  {
    SetupTwoStationLine(out var carZdo, out var carId);

    Assert.That(ZdoStrings[(carZdo, RailZdoVars.RailCarId)], Is.EqualTo(carId));
    Assert.That(ZdoStrings[(carZdo, RailZdoVars.RailCarStationId)], Is.EqualTo("st_a"));

    // Registering duplicate car returns early and broadcasts
    BroadcastedSnapshots.Clear();
    Controller.Server_RegisterCar(new RailCarState { CarId = carId });
    Assert.That(BroadcastedSnapshots, Has.Count.EqualTo(1));

    // Rename car persists to VehicleName ZDO key
    Controller.Server_RenameCar(carId, "Express One");
    Assert.That(Controller.Simulation.Cars[carId].Name, Is.EqualTo("Express One"));
    Assert.That(ZdoStrings[(carZdo, "vehicle_name")], Is.EqualTo("Express One"));

    // Update car bounds
    BroadcastedSnapshots.Clear();
    Controller.Server_UpdateCarBounds(carId, 4f, 3f, 8f, -1f, Vector3.zero, Vector3.forward * 4f, Vector3.back * 4f);
    Assert.That(BroadcastedSnapshots, Has.Count.EqualTo(1));

    // Subscribe car to network
    Controller.Server_SubscribeCarToNetwork(carId, "  freight  ");
    Assert.That(Controller.Simulation.Cars[carId].SubscribedNetworkId, Is.EqualTo("freight"));
    Assert.That(ZdoStrings[(carZdo, RailZdoVars.RailCarSubscribedNetworkId)], Is.EqualTo("freight"));

    // Add wood fuel
    var fuelBefore = Controller.Simulation.Cars[carId].LocalWoodFuel;
    Controller.Server_AddWoodFuel(carId, "Wood", 2);
    Assert.That(Controller.Simulation.Cars[carId].LocalWoodFuel, Is.GreaterThan(fuelBefore));

    // Remove car
    Controller.Server_RemoveCar(carId);
    Assert.That(Controller.Simulation.Cars.ContainsKey(carId), Is.False);
  }

  [Test]
  public void Server_UpdateCarSettingsDockOffsetAndAlignment_ClampsAndPersists()
  {
    SetupTwoStationLine(out var carZdo, out var carId);

    Controller.Server_UpdateCarSettings(carId, 999f, true, -999f, false);
    var car = Controller.Simulation.Cars[carId];
    Assert.That(car.HeightOffset, Is.EqualTo(200f));
    Assert.That(car.UseMinHeight, Is.True);
    Assert.That(car.MinHeight, Is.EqualTo(-500f));
    Assert.That(car.DisableDamageColliders, Is.False);
    Assert.That(ZdoFloats[(carZdo, RailZdoVars.RailHeightOffset)], Is.EqualTo(200f));
    Assert.That(ZdoBools[(carZdo, RailZdoVars.RailUseMinHeight)], Is.True);

    Controller.Server_UpdateCarDockOffset(carId, new Vector3(float.NaN, 0f, 0f));
    Controller.Server_UpdateCarDockOffset(carId, new Vector3(50f, -20f, 50f));
    Assert.That(car.StationDockOffset, Is.EqualTo(new Vector3(30f, -10f, 30f)));
    Assert.That(ZdoVec3s[(carZdo, RailZdoVars.RailCarDockOffset)], Is.EqualTo(new Vector3(30f, -10f, 30f)));

    Controller.Server_UpdateCarAlignment(carId, 99f, 999);
    Assert.That(car.YawSmoothingSeconds, Is.EqualTo(5f));
    Assert.That(car.VerticalAlignMode, Is.EqualTo(RailVerticalAlignMode.Bottom));
    Assert.That(ZdoFloats[(carZdo, RailZdoVars.RailYawSmoothing)], Is.EqualTo(5f));
    Assert.That(ZdoInts[(carZdo, RailZdoVars.RailAlignMode)], Is.EqualTo((int)RailVerticalAlignMode.Bottom));
  }

  [Test]
  public void Server_DispatchCarAndControlActions_CoversStopResumeContinueAndErrors()
  {
    SetupTwoStationLine(out _, out var carId);

    // ZNet null guard
    ClearZNetInstance();
    Assert.That(Controller.Server_DispatchCar(carId, "st_b", false, out var err), Is.False);
    Assert.That(err, Does.Contain("ZNet"));
    Assert.That(Controller.Server_HandleControlAction(carId, RailControlAction.Stop, out err), Is.False);
    Assert.That(err, Does.Contain("ZNet"));

    InstallFakeZNetAndZdoMan();

    // Stop when not moving returns error
    Assert.That(Controller.Server_HandleControlAction(carId, RailControlAction.Stop, out err), Is.False);
    Assert.That(err, Does.Contain("not currently moving"));

    // Unknown action returns false
    Assert.That(Controller.Server_HandleControlAction(carId, (RailControlAction)999, out _), Is.False);

    // Dispatch to st_b
    Assert.That(Controller.Server_DispatchCar(carId, "st_b", false, out err), Is.True, err);
    Assert.That(Controller.Simulation.Cars[carId].Status, Is.EqualTo(RailCarStatus.ExitingDock));

    // Stop moving car
    Assert.That(Controller.Server_HandleControlAction(carId, RailControlAction.Stop, out err), Is.True, err);
    Assert.That(Controller.Simulation.Cars[carId].Status, Is.EqualTo(RailCarStatus.Stopped));

    // Resume stopped car
    Assert.That(Controller.Server_HandleControlAction(carId, RailControlAction.Resume, out err), Is.True, err);

    // ContinueNext
    Controller.Server_HandleControlAction(carId, RailControlAction.ContinueNext, out _);
  }

  [Test]
  public void Server_DockCarToStation_DocksValidCarAndRejectsInvalid()
  {
    SetupTwoStationLine(out _, out var carId);

    Controller.Server_DockCarToStation("missing", "st_a");
    Controller.Server_DockCarToStation(carId, "missing");

    Controller.Server_DockCarToStation(carId, "st_a");
    Assert.That(Controller.Simulation.Cars[carId].CurrentStationId, Is.EqualTo("st_a"));
  }

  [Test]
  public void Server_UpdateCarScheduleAndEnabled_PersistsToZdo()
  {
    SetupTwoStationLine(out var carZdo, out var carId);

    var schedule = new RailPlatformSchedule { Enabled = false };
    schedule.Stops.Add(new RailScheduleStop { StationId = "st_a" });
    schedule.Stops.Add(new RailScheduleStop { StationId = "st_b" });

    Controller.Server_UpdateCarSchedule(carId, schedule);
    Assert.That(ZdoStrings[(carZdo, RailZdoVars.RailCarSchedule)], Is.Not.Empty);
    Assert.That(ZdoBools[(carZdo, RailZdoVars.RailCarScheduleEnabled)], Is.False);

    Controller.Server_SetCarScheduleEnabled(carId, true);
    Assert.That(Controller.Simulation.Cars[carId].Schedule.Enabled, Is.True);
    Assert.That(ZdoBools[(carZdo, RailZdoVars.RailCarScheduleEnabled)], Is.True);

    Controller.SetLogisticsQueryProvider(null);
    Assert.That(Controller.Simulation.LogisticsProvider, Is.TypeOf<StubRailLogisticsQueryProvider>());
  }

  [Test]
  public void Server_PruneDestroyedCars_PrunesOrphanedInvalidAndMismatchedCars()
  {
    // Car with no ZDOID and no active driver -> pruned
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = "car_orphan" });

    // Car with parseable ZDOID in CarId but missing from ZDOMan -> pruned
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = "car_50_1" });

    // Car with mismatched RailCarId on ZDO -> pruned
    var badUid = new ZDOID(50, 2);
    var badZdo = CreateFakeZdo(badUid, StableHash(PrefabNames.RailVehicle));
    ZdoStrings[(badZdo, RailZdoVars.RailCarId)] = "some_other_car";
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = "car_mismatch", ZdoUserId = 50, ZdoId = 2 });

    // Valid car -> kept
    var goodUid = new ZDOID(50, 3);
    var goodZdo = CreateFakeZdo(goodUid, StableHash(PrefabNames.RailVehicle));
    ZdoStrings[(goodZdo, RailZdoVars.RailCarId)] = "car_good";
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = "car_good", ZdoUserId = 50, ZdoId = 3 });

    var pruned = (bool)InvokePrivate(Controller, "Server_PruneDestroyedCars")!;
    Assert.That(pruned, Is.True);
    Assert.That(Controller.Simulation.Cars.ContainsKey("car_orphan"), Is.False);
    Assert.That(Controller.Simulation.Cars.ContainsKey("car_50_1"), Is.False);
    Assert.That(Controller.Simulation.Cars.ContainsKey("car_mismatch"), Is.False);
    Assert.That(Controller.Simulation.Cars.ContainsKey("car_good"), Is.True);
  }

  [Test]
  public void Server_PersistAllCarTripStatesAndAuthoritativePositions()
  {
    SetupTwoStationLine(out var carZdo, out var carId);
    Controller.Server_DispatchCar(carId, "st_b", false, out _);

    // Move car ZDO far away so sectorChanged triggers ForceSendZDO when not singleplayer
    SetStaticField(typeof(ZNet), "m_isServer", true);
    var isSinglePlayerField = typeof(ZNet).GetField("m_isSinglePlayer", AnyMember);
    isSinglePlayerField?.SetValue(null, false);
    ZdoPositions[carZdo] = new Vector3(500f, 0f, 500f);

    // Clear _carZdoIds to also exercise fallback ZdoUserId/ZdoId resolution
    GetPrivateDict<string, ZDOID>(Controller, "_carZdoIds").Remove(carId);
    Controller.Server_PersistAllCarTripStatesToZdo(ServerTime.Ticks);
    GetPrivateDict<string, ZDOID>(Controller, "_carZdoIds").Remove(carId);
    InvokePrivate(Controller, "Server_UpdateAuthoritativeCarZdoPositions", ServerTime.Ticks);

    Assert.That(ZdoStrings[(carZdo, RailZdoVars.RailCarTripState)], Is.Not.Empty);
    Assert.That(ZdoOwner[carZdo], Is.True);
  }

  [Test]
  public void Server_DispatchCar_UnconnectedCarRecovery_CoversMissingZdoOutOfRangeAndSuccess()
  {
    SetupTwoStationLine(out var carZdo, out var carId);
    var car = Controller.Simulation.Cars[carId];
    car.CurrentStationId = string.Empty;
    car.Status = RailCarStatus.Stopped;

    // 1. Missing ZDO -> returns error
    GetPrivateDict<string, ZDOID>(Controller, "_carZdoIds").Remove(carId);
    Assert.That(Controller.Server_DispatchCar(carId, "st_b", false, out var err), Is.False);
    Assert.That(err, Does.Contain("unavailable"));

    // 2. ZDO far from any line -> reconnect fails
    Controller.RegisterCarZdo(carId, carZdo.m_uid);
    ZdoPositions[carZdo] = new Vector3(5000f, 0f, 5000f);
    Assert.That(Controller.Server_DispatchCar(carId, "st_b", false, out err), Is.False);
    Assert.That(err, Is.Not.Empty);

    // 3. ZDO near line -> reconnects and dispatches
    ZdoPositions[carZdo] = new Vector3(20f, 0f, 0f);
    ZdoOwner[carZdo] = false;
    Assert.That(Controller.Server_DispatchCar(carId, "st_b", false, out err), Is.True, err);
    Assert.That(ZdoOwner[carZdo], Is.True);
    Assert.That(ZdoStrings[(carZdo, RailZdoVars.RailCarSubscribedNetworkId)], Is.Not.Empty);
  }

  [Test]
  public void Server_DockCarToStation_CoversOutOfRangeAndNetworkMismatchRecovery()
  {
    SetupTwoStationLine(out var carZdo, out var carId);
    var car = Controller.Simulation.Cars[carId];
    car.CurrentStationId = string.Empty;

    // Out of docking range and far from line -> early return
    ZdoPositions[carZdo] = new Vector3(5000f, 0f, 5000f);
    Controller.Server_DockCarToStation(carId, "st_a");
    Assert.That(car.CurrentStationId, Is.Empty);

    // Subscribed to a different network, ZDO missing -> early return
    car.SubscribedNetworkId = "other_net";
    GetPrivateDict<string, ZDOID>(Controller, "_carZdoIds").Remove(carId);
    Controller.Server_DockCarToStation(carId, "st_a");
    Assert.That(car.CurrentStationId, Is.Empty);

    // Subscribed to a different network, ZDO near line -> reconnects and docks
    Controller.RegisterCarZdo(carId, carZdo.m_uid);
    ZdoPositions[carZdo] = new Vector3(5f, 0f, 0f);
    ZdoOwner[carZdo] = false;
    Controller.Server_DockCarToStation(carId, "st_a");
    Assert.That(car.CurrentStationId, Is.EqualTo("st_a"));
    Assert.That(ZdoOwner[carZdo], Is.True);

    // Docking without ZDO falls back to evaluator / station dock pose
    GetPrivateDict<string, ZDOID>(Controller, "_carZdoIds").Remove(carId);
    car.SubscribedNetworkId = "default";
    Controller.Server_DockCarToStation(carId, "st_a");
    Assert.That(car.CurrentStationId, Is.EqualTo("st_a"));
  }

  [Test]
  public void Server_PruneDestroyedCars_AdoptsFromActiveDriverAndPrunesInvalidPrefab()
  {
    var adoptedUid = new ZDOID(51, 1);
    var adoptedZdo = CreateFakeZdo(adoptedUid, StableHash(PrefabNames.RailVehicle));
    ZdoStrings[(adoptedZdo, RailZdoVars.RailCarId)] = "car_adopted";
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = "car_adopted" });

    var driverGo = new GameObject("FakeDriver");
    var driver = driverGo.AddComponent<RailCarMovementDriver>();
    typeof(RailCarMovementDriver).GetField("_carId", AnyMember)?.SetValue(driver, "car_adopted");
    typeof(RailCarMovementDriver).GetField("_zdoId", AnyMember)?.SetValue(driver, adoptedUid);
    RailCarMovementDriver.ActiveDrivers.Add(driver);

    // Car with wrong prefab on its ZDO -> pruned
    var wrongPrefabUid = new ZDOID(51, 2);
    CreateFakeZdo(wrongPrefabUid, 999999);
    Controller.RegisterCarZdo("car_wrong_prefab", wrongPrefabUid);
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = "car_wrong_prefab" });

    var pruned = (bool)InvokePrivate(Controller, "Server_PruneDestroyedCars")!;
    Assert.That(pruned, Is.True);
    Assert.That(Controller.Simulation.Cars.ContainsKey("car_adopted"), Is.True);
    Assert.That(Controller.Simulation.Cars.ContainsKey("car_wrong_prefab"), Is.False);

    // Also exercise TryGetCurrentCarPose via ActiveDrivers and Server_RenameCar via loaded driver
    Controller.Server_RenameCar("car_adopted", "Adopted Express");
    Assert.That(Controller.Simulation.Cars["car_adopted"].Name, Is.EqualTo("Adopted Express"));

    Controller.Server_RegisterStation(new VehicleStationData("st_adopt", "Adopt", Vector3.zero, 0f, "", "default", Vector3.zero), out _);
    Controller.Server_DockCarToStation("car_adopted", "st_adopt");
    Assert.That(Controller.Simulation.Cars["car_adopted"].CurrentStationId, Is.EqualTo("st_adopt"));
  }
}
