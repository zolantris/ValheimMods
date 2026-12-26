using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using PowerSystem.Compute;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
[NonParallelizable]
public class RailNetworkControllerPowerTests : RailNetworkControllerTestBase
{
  [Test]
  public void Server_RefreshStationPowerLinks_LinksNearestNetworkWithinRange()
  {
    Controller.Server_RegisterStation(new VehicleStationData("st_pwr", "PowerStation", Vector3.zero, 0f, "", "default", Vector3.zero), out _);

    var farZdo = CreateFakeZdo(new ZDOID(60, 1), 1, new Vector3(50f, 0f, 0f));
    var nearZdo = CreateFakeZdo(new ZDOID(60, 2), 1, new Vector3(10f, 0f, 0f));
    FakeClusterNetworks["net_far"] = new List<ZDO> { farZdo };
    FakeClusterNetworks["net_near"] = new List<ZDO> { nearZdo };

    var changed = (bool)InvokePrivate(Controller, "Server_RefreshStationPowerLinks")!;
    Assert.That(changed, Is.True);
    Assert.That(Controller.Simulation.Graph.Stations["st_pwr"].PowerNetworkId, Is.EqualTo("net_near"));

    // Second call with no change returns false
    Assert.That((bool)InvokePrivate(Controller, "Server_RefreshStationPowerLinks")!, Is.False);

    // Clearing networks unlinks station
    FakeClusterNetworks.Clear();
    Assert.That((bool)InvokePrivate(Controller, "Server_RefreshStationPowerLinks")!, Is.True);
    Assert.That(Controller.Simulation.Graph.Stations["st_pwr"].PowerNetworkId, Is.Empty);
  }

  [Test]
  public void FreeEnergyFallback_SucceedsWithoutActivePowerSystem()
  {
    PowerServiceRegistry.Reset();
    Assert.That(PowerServiceRegistry.IsPowerSystemActive, Is.False);

    Assert.That(Controller.GetAvailablePowerNetworkEnergy("any"), Is.EqualTo(float.PositiveInfinity));
    Assert.That(Controller.TryConsumePowerNetworkEnergy("any", 500f, out var err1), Is.True);
    Assert.That(err1, Is.Empty);
    Assert.That(Controller.TryConsumeStationNetworkEnergy("st_any", 500f, out var err2), Is.True);
    Assert.That(err2, Is.Empty);
    InvokePrivate(Controller, "ConsumePowerNetworkEnergy", "any", 500f);
  }

  [Test]
  public void CarOnboardPower_RefreshQueryAndConsumeAcrossStorages()
  {
    var carUid = new ZDOID(61, 1);
    var carZdo = CreateFakeZdo(carUid, StableHash(PrefabNames.RailVehicle), Vector3.zero);
    PersistentIds[carZdo] = 9001;
    Controller.RegisterCarZdo("car_pwr", carUid);
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = "car_pwr", ZdoUserId = 61, ZdoId = 1 });

    var s1Zdo = CreateFakeZdo(new ZDOID(61, 2), 1, isOwner: false);
    ZdoHashInts[(s1Zdo, VehicleZdoVars.MBParentId)] = 9001;
    ZdoFloats[(s1Zdo, VehicleZdoVars.PowerSystem_Energy)] = 30f;
    ZdoFloats[(s1Zdo, VehicleZdoVars.PowerSystem_EnergyCapacity)] = 100f;

    var s2Zdo = CreateFakeZdo(new ZDOID(61, 3), 1, isOwner: false);
    ZdoHashInts[(s2Zdo, VehicleZdoVars.MBParentId)] = 9001;
    ZdoFloats[(s2Zdo, VehicleZdoVars.PowerSystem_Energy)] = 50f;
    ZdoFloats[(s2Zdo, VehicleZdoVars.PowerSystem_EnergyCapacity)] = 100f;

    var otherZdo = CreateFakeZdo(new ZDOID(61, 4), 1);
    ZdoHashInts[(otherZdo, VehicleZdoVars.MBParentId)] = 9999;
    ZdoFloats[(otherZdo, VehicleZdoVars.PowerSystem_Energy)] = 999f;

    var s1 = CreateFakeStorage(s1Zdo, 30f, 100f);
    var s2 = CreateFakeStorage(s2Zdo, 50f, 100f);
    var other = CreateFakeStorage(otherZdo, 999f, 1000f);
    FakeStorages.AddRange(new[] { s1, s2, other });

    var changed = (bool)InvokePrivate(Controller, "Server_RefreshCarOnboardPower")!;
    Assert.That(changed, Is.True);
    Assert.That(Controller.Simulation.Cars["car_pwr"].OnboardStorageEitr, Is.EqualTo(80f).Within(0.01f));
    Assert.That(Controller.Simulation.Cars["car_pwr"].OnboardStorageCapacity, Is.EqualTo(200f).Within(0.01f));

    var available = (float)InvokePrivate(Controller, "GetAvailableOnboardCarEnergy", "car_pwr")!;
    Assert.That(available, Is.EqualTo(80f).Within(0.01f));

    // Consume 45 -> drains s1 (30) and 15 from s2 (leaving 35)
    // Remove from _carZdoIds first to also exercise ZdoUserId/ZdoId fallback in TryGetCarPersistentId
    GetPrivateDict<string, ZDOID>(Controller, "_carZdoIds").Remove("car_pwr");
    InvokePrivate(Controller, "ConsumeOnboardCarEnergy", "car_pwr", 45f);
    Assert.That(s1.Energy, Is.EqualTo(0f).Within(0.01f));
    Assert.That(s2.Energy, Is.EqualTo(35f).Within(0.01f));
    Assert.That(ZdoFloats[(s1Zdo, VehicleZdoVars.PowerSystem_Energy)], Is.EqualTo(0f).Within(0.01f));
    Assert.That(ZdoFloats[(s2Zdo, VehicleZdoVars.PowerSystem_Energy)], Is.EqualTo(35f).Within(0.01f));
    Assert.That(ZdoOwner[s1Zdo], Is.True);
  }

  [Test]
  public void StationAndPowerNetworkEnergy_SummaryQueryAndConsume()
  {
    Controller.Server_RegisterStation(new VehicleStationData("st_e1", "E1", Vector3.zero, 0f, "pnet_1", "default", Vector3.zero), out _);

    var sZdo = CreateFakeZdo(new ZDOID(62, 1), 1, isOwner: false);
    ZdoFloats[(sZdo, VehicleZdoVars.PowerSystem_Energy)] = 120f;
    ZdoFloats[(sZdo, VehicleZdoVars.PowerSystem_EnergyCapacity)] = 200f;
    var storage = CreateFakeStorage(sZdo, 120f, 200f);

    var simData = new PowerSimulationData();
    simData.Storages.Add(storage);
    FakePowerNetworks["pnet_1"] = simData;

    Assert.That(Controller.GetStationConnectedPowerNetworkIds("st_e1"), Does.Contain("pnet_1"));
    Assert.That(Controller.GetAvailablePowerNetworkEnergy("pnet_1"), Is.EqualTo(120f).Within(0.01f));
    Assert.That(Controller.GetAvailablePowerNetworkEnergy(string.Empty), Is.EqualTo(0f));
    Assert.That(Controller.GetAvailableStationNetworkEnergy("st_e1"), Is.EqualTo(120f).Within(0.01f));

    Controller.GetStationNetworkEnergySummary("st_e1", out var avail, out var cap, out var count);
    Assert.That(avail, Is.EqualTo(120f).Within(0.01f));
    Assert.That(cap, Is.EqualTo(200f).Within(0.01f));
    Assert.That(count, Is.EqualTo(1));

    // TryConsumePowerNetworkEnergy fails when insufficient
    Assert.That(Controller.TryConsumePowerNetworkEnergy("pnet_1", 500f, out var err), Is.False);
    Assert.That(err, Is.Not.Empty);

    // TryConsumePowerNetworkEnergy succeeds when sufficient
    Assert.That(Controller.TryConsumePowerNetworkEnergy("pnet_1", 20f, out err), Is.True);
    Assert.That(storage.Energy, Is.EqualTo(100f).Within(0.01f));

    // TryConsumeStationNetworkEnergy succeeds and drains storage
    Assert.That(Controller.TryConsumeStationNetworkEnergy("st_e1", 40f, out err), Is.True);
    Assert.That(storage.Energy, Is.EqualTo(60f).Within(0.01f));
    Assert.That(ZdoFloats[(sZdo, VehicleZdoVars.PowerSystem_Energy)], Is.EqualTo(60f).Within(0.01f));
    Assert.That(ZdoOwner[sZdo], Is.True);

    // TryConsumeStationNetworkEnergy fails when insufficient
    Assert.That(Controller.TryConsumeStationNetworkEnergy("st_e1", 1000f, out err), Is.False);
    Assert.That(err, Is.Not.Empty);
  }
}
