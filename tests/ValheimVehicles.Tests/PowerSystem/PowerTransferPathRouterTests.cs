using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;

namespace ValheimVehicles.Tests.PowerSystem
{
  [TestFixture]
  public class PowerTransferPathRouterTests
  {
    private static PowerPylonData MakePylon(Vector3 pos, float range = 15f, string channel = "")
    {
      return new PowerPylonData
      {
        Position = pos,
        ConnectionRange = range,
        Channel = channel
      };
    }

    private static PowerStorageData MakeStorage(Vector3 pos, float energy = 100f, float capacity = 200f, float range = 10f, string channel = "")
    {
      var s = new PowerStorageData
      {
        Position = pos,
        ConnectionRange = range,
        Channel = channel,
        EnergyCapacity = capacity
      };
      s.SetEnergy(energy);
      return s;
    }

    [Test]
    public void ComputeShortestPylonPath_NoPylons_FallsBackToDirectArc()
    {
      var start = Vector3.zero;
      var target = new Vector3(10f, 0f, 0f);

      var path = PowerTransferPathRouter.ComputeShortestPylonPath(start, 15f, target, 15f, string.Empty, null);

      Assert.That(path.Count, Is.EqualTo(2));
      Assert.That(path[0], Is.EqualTo(start));
      Assert.That(path[1], Is.EqualTo(target));
    }

    [Test]
    public void ComputeShortestPylonPath_SinglePylonInRange_RoutesThroughPylonFirst()
    {
      var start = Vector3.zero;
      var pylon = MakePylon(new Vector3(5f, 0f, 0f), range: 12f);
      var target = new Vector3(10f, 0f, 0f);

      var events = new List<PowerTransferVisualEvent>();
      var count = PowerTransferPathRouter.EmitRoutedTransferEvents(
        start, 10f, target, 10f, string.Empty, new[] { pylon }, isCharging: true, energyTransferred: 25f, events);

      Assert.That(count, Is.EqualTo(2));
      Assert.That(events.Count, Is.EqualTo(2));
      Assert.That(events[0].FromPosition, Is.EqualTo(start));
      Assert.That(events[0].ToPosition, Is.EqualTo(pylon.Position));
      Assert.That(events[1].FromPosition, Is.EqualTo(pylon.Position));
      Assert.That(events[1].ToPosition, Is.EqualTo(target));
      Assert.That(events[0].IsChargingVehicle, Is.True);
      Assert.That(events[1].EnergyTransferred, Is.EqualTo(25f));
    }

    [Test]
    public void ComputeShortestPylonPath_MultiHopChain_ShortestDistanceWins()
    {
      var start = Vector3.zero;
      var target = new Vector3(30f, 0f, 0f);

      // Short path: (0,0,0) -> (10,0,0) -> (20,0,0) -> (30,0,0) = 30m
      var shortPylon1 = MakePylon(new Vector3(10f, 0f, 0f), range: 12f);
      var shortPylon2 = MakePylon(new Vector3(20f, 0f, 0f), range: 12f);
      // Long detour: (0,0,0) -> (10,0,10) -> (20,0,10) -> (30,0,0) > 38m
      var longPylon1 = MakePylon(new Vector3(10f, 0f, 10f), range: 15f);
      var longPylon2 = MakePylon(new Vector3(20f, 0f, 10f), range: 15f);

      var path = PowerTransferPathRouter.ComputeShortestPylonPath(
        start, 12f, target, 12f, string.Empty,
        new[] { longPylon1, longPylon2, shortPylon1, shortPylon2 });

      Assert.That(path.Count, Is.EqualTo(4));
      Assert.That(path[0], Is.EqualTo(start));
      Assert.That(path[1], Is.EqualTo(shortPylon1.Position));
      Assert.That(path[2], Is.EqualTo(shortPylon2.Position));
      Assert.That(path[3], Is.EqualTo(target));
    }

    [Test]
    public void ComputeShortestPylonPath_IncompatibleChannelPylons_IgnoredAndFallsBackDirect()
    {
      var start = Vector3.zero;
      var target = new Vector3(10f, 0f, 0f);
      var wrongChannelPylon = MakePylon(new Vector3(5f, 0f, 0f), range: 20f, channel: "alpha");

      var path = PowerTransferPathRouter.ComputeShortestPylonPath(
        start, 15f, target, 15f, "beta", new[] { wrongChannelPylon });

      Assert.That(path.Count, Is.EqualTo(2));
      Assert.That(path[0], Is.EqualTo(start));
      Assert.That(path[1], Is.EqualTo(target));
    }

    [Test]
    public void FindNearestPylonOrStorage_PrefersClosestInRangePylon_OtherwiseNearestStorage()
    {
      var origin = Vector3.zero;
      var nearPylon = MakePylon(new Vector3(4f, 0f, 0f), range: 10f);
      var farPylon = MakePylon(new Vector3(8f, 0f, 0f), range: 10f);
      var nearStorage = MakeStorage(new Vector3(2f, 0f, 0f));
      var farStorage = MakeStorage(new Vector3(9f, 0f, 0f));

      var chosen = PowerTransferPathRouter.FindNearestPylonOrStorage(
        origin, 10f, string.Empty, new[] { farPylon, nearPylon }, new[] { farStorage, nearStorage });
      Assert.That(chosen, Is.SameAs(nearPylon));

      // When no pylon is in range, falls back to nearest storage
      var outOfRangePylon = MakePylon(new Vector3(50f, 0f, 0f), range: 5f);
      var fallback = PowerTransferPathRouter.FindNearestPylonOrStorage(
        origin, 5f, string.Empty, new[] { outOfRangePylon }, new[] { farStorage, nearStorage });
      Assert.That(fallback, Is.SameAs(nearStorage));
    }

    [Test]
    public void CrossNetworkTransfer_WithPylons_RoutesChainedBeamHopsToVehicle()
    {
      var baseNet = new PowerSimulationData { NetworkId = "base" };
      var baseStorage = MakeStorage(new Vector3(0f, 0f, 0f), energy: 100f, capacity: 200f, range: 12f);
      var basePylon = MakePylon(new Vector3(10f, 0f, 0f), range: 15f);
      baseNet.Storages.Add(baseStorage);
      baseNet.Pylons.Add(basePylon);

      var vehicleNet = new PowerSimulationData { NetworkId = "veh" };
      var vehicleStorage = MakeStorage(new Vector3(20f, 0f, 0f), energy: 0f, capacity: 100f, range: 12f);
      vehicleStorage.VehicleId = 42;
      vehicleNet.Storages.Add(vehicleStorage);

      var events = new List<PowerTransferVisualEvent>();
      var transfers = PowerCrossNetworkTransferSimulator.SimulateTransfers(
        new[] { baseNet, vehicleNet }, events);

      Assert.That(transfers, Is.EqualTo(1));
      Assert.That(events.Count, Is.EqualTo(2));
      Assert.That(events[0].FromPosition, Is.EqualTo(baseStorage.Position));
      Assert.That(events[0].ToPosition, Is.EqualTo(basePylon.Position));
      Assert.That(events[1].FromPosition, Is.EqualTo(basePylon.Position));
      Assert.That(events[1].ToPosition, Is.EqualTo(vehicleStorage.Position));
      Assert.That(events[0].IsChargingVehicle, Is.True);
    }

    [Test]
    public void PowerSystemSimulator_ConduitChargeAndDrain_EmitsRoutedVisuals()
    {
      var simData = new PowerSimulationData { NetworkId = "net1", DeltaTime = 1f };
      var storage = MakeStorage(new Vector3(0f, 0f, 0f), energy: 100f, capacity: 200f, range: 12f);
      var pylon = MakePylon(new Vector3(6f, 0f, 0f), range: 12f);
      var chargePlate = new PowerConduitData
      {
        Position = new Vector3(12f, 0f, 0f),
        ConnectionRange = 12f,
        Mode = PowerConduitMode.Charge
      };
      chargePlate.PlayerPeerToData[1L] = new PowerConduitData.PlayerEitrData(1L, 10f, 100f, chargePlate);

      simData.Storages.Add(storage);
      simData.Pylons.Add(pylon);
      simData.Conduits.Add(chargePlate);

      var visuals = new List<PowerTransferVisualEvent>();
      PowerSystemSimulator.Simulate(simData, visuals);

      Assert.That(visuals.Count, Is.EqualTo(2));
      Assert.That(visuals[0].FromPosition, Is.EqualTo(storage.Position));
      Assert.That(visuals[0].ToPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[1].FromPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[1].ToPosition, Is.EqualTo(chargePlate.Position));
      Assert.That(visuals[0].IsChargingVehicle, Is.True);

      // Now test Drain plate sending power back through pylon to storage
      var drainSim = new PowerSimulationData { NetworkId = "net2", DeltaTime = 1f };
      var drainStorage = MakeStorage(new Vector3(0f, 0f, 0f), energy: 10f, capacity: 200f, range: 12f);
      var drainPlate = new PowerConduitData
      {
        Position = new Vector3(12f, 0f, 0f),
        ConnectionRange = 12f,
        Mode = PowerConduitMode.Drain
      };
      drainPlate.PlayerPeerToData[2L] = new PowerConduitData.PlayerEitrData(2L, 80f, 100f, drainPlate);

      drainSim.Storages.Add(drainStorage);
      drainSim.Pylons.Add(pylon);
      drainSim.Conduits.Add(drainPlate);

      visuals.Clear();
      PowerSystemSimulator.Simulate(drainSim, visuals);

      Assert.That(visuals.Count, Is.EqualTo(2));
      Assert.That(visuals[0].FromPosition, Is.EqualTo(drainPlate.Position));
      Assert.That(visuals[0].ToPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[1].FromPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[1].ToPosition, Is.EqualTo(drainStorage.Position));
      Assert.That(visuals[0].IsChargingVehicle, Is.False);
    }

    [Test]
    public void PowerSystemSimulator_ActiveConsumerWithPylon_EmitsRoutedVisuals()
    {
      var simData = new PowerSimulationData { NetworkId = "net-consumer", DeltaTime = 1f };
      var storage = MakeStorage(new Vector3(0f, 0f, 0f), energy: 100f, capacity: 200f, range: 12f);
      var pylon = MakePylon(new Vector3(6f, 0f, 0f), range: 12f);
      var consumer = new PowerConsumerData
      {
        Position = new Vector3(12f, 0f, 0f),
        ConnectionRange = 12f,
        IsDemanding = true
      };

      simData.Storages.Add(storage);
      simData.Pylons.Add(pylon);
      simData.Consumers.Add(consumer);

      var visuals = new List<PowerTransferVisualEvent>();
      PowerSystemSimulator.Simulate(simData, visuals);

      Assert.That(visuals.Count, Is.EqualTo(2));
      Assert.That(visuals[0].FromPosition, Is.EqualTo(storage.Position));
      Assert.That(visuals[0].ToPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[1].FromPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[1].ToPosition, Is.EqualTo(consumer.Position));
    }

    [Test]
    public void PowerSystemSimulator_ConduitWithPylonOnly_NoStorage_EmitsDirectPylonVisual()
    {
      var simData = new PowerSimulationData { NetworkId = "net-pylon-only", DeltaTime = 1f };
      var pylon = MakePylon(new Vector3(5f, 0f, 0f), range: 12f);
      var drainPlate = new PowerConduitData
      {
        Position = new Vector3(0f, 0f, 0f),
        ConnectionRange = 12f,
        Mode = PowerConduitMode.Drain
      };
      drainPlate.PlayerPeerToData[3L] = new PowerConduitData.PlayerEitrData(3L, 80f, 100f, drainPlate);

      var consumer = new PowerConsumerData
      {
        Position = new Vector3(10f, 0f, 0f),
        ConnectionRange = 12f,
        IsDemanding = true
      };

      simData.Pylons.Add(pylon);
      simData.Conduits.Add(drainPlate);
      simData.Consumers.Add(consumer);

      var visuals = new List<PowerTransferVisualEvent>();
      PowerSystemSimulator.Simulate(simData, visuals);

      Assert.That(visuals.Count, Is.EqualTo(1));
      Assert.That(visuals[0].FromPosition, Is.EqualTo(drainPlate.Position));
      Assert.That(visuals[0].ToPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[0].IsChargingVehicle, Is.False);
    }

    [Test]
    public void PowerSystemSimulator_SourceBurningFuel_RoutesThroughPylonToStorage()
    {
      var simData = new PowerSimulationData { NetworkId = "net-source-pylon", DeltaTime = 1f };
      var source = new PowerSourceData
      {
        Position = new Vector3(0f, 0f, 0f),
        ConnectionRange = 12f,
        Fuel = 10f,
        FuelEnergyYield = 10f,
        FuelEfficiency = 1f,
        FuelConsumptionRate = 1f
      };
      var pylon = MakePylon(new Vector3(6f, 0f, 0f), range: 12f);
      var storage = MakeStorage(new Vector3(12f, 0f, 0f), energy: 0f, capacity: 200f, range: 12f);

      simData.Sources.Add(source);
      simData.Pylons.Add(pylon);
      simData.Storages.Add(storage);

      var visuals = new List<PowerTransferVisualEvent>();
      PowerSystemSimulator.Simulate(simData, visuals);

      Assert.That(storage.Energy, Is.GreaterThan(0f));
      Assert.That(visuals.Count, Is.EqualTo(2));
      Assert.That(visuals[0].FromPosition, Is.EqualTo(source.Position));
      Assert.That(visuals[0].ToPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[1].FromPosition, Is.EqualTo(pylon.Position));
      Assert.That(visuals[1].ToPosition, Is.EqualTo(storage.Position));
      Assert.That(visuals[0].IsChargingVehicle, Is.True);
    }

    [Test]
    public void PowerSystemSimulator_SourceBurningFuel_PrefersNearestChargeableStorage()
    {
      var simData = new PowerSimulationData { NetworkId = "net-source-chargeable", DeltaTime = 1f };
      var source = new PowerSourceData
      {
        Position = new Vector3(0f, 0f, 0f),
        ConnectionRange = 20f,
        Fuel = 10f,
        FuelEnergyYield = 10f,
        FuelEfficiency = 1f,
        FuelConsumptionRate = 1f
      };
      var fullStorage = MakeStorage(new Vector3(3f, 0f, 0f), energy: 100f, capacity: 100f, range: 12f);
      var chargeableStorage = MakeStorage(new Vector3(10f, 0f, 0f), energy: 0f, capacity: 100f, range: 12f);

      simData.Sources.Add(source);
      simData.Storages.Add(fullStorage);
      simData.Storages.Add(chargeableStorage);

      var visuals = new List<PowerTransferVisualEvent>();
      PowerSystemSimulator.Simulate(simData, visuals);

      Assert.That(visuals.Count, Is.EqualTo(1));
      Assert.That(visuals[0].FromPosition, Is.EqualTo(source.Position));
      Assert.That(visuals[0].ToPosition, Is.EqualTo(chargeableStorage.Position));
      Assert.That(visuals[0].IsChargingVehicle, Is.True);
    }

    [Test]
    public void PowerPylon_DisambiguateSharedPylonEndpoint_DrainPadNearPylon_KeepsPylonOnToEndpoint()
    {
      var pylonPos = new Vector3(1.0f, 0f, 0f);
      var padPos = new Vector3(0.0f, 0f, 0f);

      PowerPylon.DisambiguateSharedPylonEndpoint(
        pylonPos,
        fromWorldPosition: padPos,
        toWorldPosition: pylonPos,
        out var keepFromPylon,
        out var keepToPylon);

      Assert.That(keepFromPylon, Is.False);
      Assert.That(keepToPylon, Is.True);
    }

    [Test]
    public void PowerPylon_DisambiguateSharedPylonEndpoint_ChargePadNearPylon_KeepsPylonOnFromEndpoint()
    {
      var pylonPos = new Vector3(1.0f, 0f, 0f);
      var padPos = new Vector3(0.0f, 0f, 0f);

      PowerPylon.DisambiguateSharedPylonEndpoint(
        pylonPos,
        fromWorldPosition: pylonPos,
        toWorldPosition: padPos,
        out var keepFromPylon,
        out var keepToPylon);

      Assert.That(keepFromPylon, Is.True);
      Assert.That(keepToPylon, Is.False);
    }

    [Test]
    public void PowerTransferVisualPool_ShouldUseChargePreset_SelectsChargeOrDrain()
    {
      Assert.That(global::ValheimVehicles.Integrations.PowerSystem.PowerTransferVisualPool.ShouldUseChargePreset(true), Is.True);
      Assert.That(global::ValheimVehicles.Integrations.PowerSystem.PowerTransferVisualPool.ShouldUseChargePreset(false), Is.False);
    }
  }
}
