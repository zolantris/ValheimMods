// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.SharedScripts.PowerSystem.Enums;

namespace ValheimVehicles.Tests.PowerSystem
{
  [TestFixture]
  public class PowerCrossNetworkTransferSimulatorTests
  {
    private sealed class TestNode
    {
      public Vector3 Pos;
      public int VehicleId;
      public float Range = 10f;
      public string Channel = string.Empty;
      public PowerSharingMode Sharing = PowerSharingMode.VehicleInternalOnly;
    }

    private static PowerStorageData MakeStorage(
      float energy,
      float capacity,
      int vehicleId,
      Vector3 position,
      string channel = "",
      PowerSharingMode sharingMode = PowerSharingMode.VehicleInternalOnly,
      float range = 10f)
    {
      return new PowerStorageData
      {
        Energy = energy,
        EnergyCapacity = capacity,
        VehicleId = vehicleId,
        Position = position,
        Channel = PowerSystemComputeData.NormalizeChannel(channel),
        SharingMode = sharingMode,
        ConnectionRange = range
      };
    }

    [Test]
    public void ComputeData_ChannelAndSharingMode_NormalizeAndMarkDirty()
    {
      var storage = new PowerStorageData();
      Assert.That(storage.SharingMode, Is.EqualTo(PowerSharingMode.VehicleInternalOnly));
      Assert.That(storage.Channel, Is.EqualTo(string.Empty));

      storage.SetChannel("  Alpha  ");
      Assert.That(storage.Channel, Is.EqualTo("Alpha"));
      Assert.That(PowerSystemComputeData.AreChannelsCompatible("alpha", " ALPHA "), Is.True);
      Assert.That(PowerSystemComputeData.AreChannelsCompatible("alpha", "beta"), Is.False);
      Assert.That(PowerSystemComputeData.AreChannelsCompatible(null, "  "), Is.True);

      storage.SetSharingMode(PowerSharingMode.Shared);
      Assert.That(storage.SharingMode, Is.EqualTo(PowerSharingMode.Shared));
      // Setting same value again is a no-op
      storage.SetSharingMode(PowerSharingMode.Shared);
      storage.SetChannel("Alpha");
      Assert.That(storage.Channel, Is.EqualTo("Alpha"));
    }

    [Test]
    public void ClusterBuilder_DifferentChannels_NeverMerge()
    {
      var nodes = new List<TestNode>
      {
        new() { Pos = Vector3.zero, VehicleId = 0, Channel = "Home", Sharing = PowerSharingMode.Shared },
        new() { Pos = new Vector3(2f, 0f, 0f), VehicleId = 0, Channel = "Enemy", Sharing = PowerSharingMode.Shared }
      };

      var clusters = PowerClusterBuilder.BuildClusters(
        nodes, n => n.Pos, n => n.VehicleId, n => n.Range, n => n.Channel, n => n.Sharing);

      Assert.That(clusters.Count, Is.EqualTo(2));
    }

    [Test]
    public void ClusterBuilder_VehicleInternalOnly_DoesNotMergeWithBase()
    {
      var nodes = new List<TestNode>
      {
        new() { Pos = Vector3.zero, VehicleId = 0, Channel = "Home", Sharing = PowerSharingMode.VehicleInternalOnly },
        new() { Pos = new Vector3(2f, 0f, 0f), VehicleId = 42, Channel = "Home", Sharing = PowerSharingMode.VehicleInternalOnly },
        new() { Pos = new Vector3(50f, 0f, 0f), VehicleId = 42, Channel = "Home", Sharing = PowerSharingMode.VehicleInternalOnly }
      };

      var clusters = PowerClusterBuilder.BuildClusters(
        nodes, n => n.Pos, n => n.VehicleId, n => n.Range, n => n.Channel, n => n.Sharing);

      Assert.That(clusters.Count, Is.EqualTo(2));
      Assert.That(clusters[0].Count, Is.EqualTo(1));
      Assert.That(clusters[1].Count, Is.EqualTo(2));
    }

    [Test]
    public void ClusterBuilder_BothSharedSameChannel_MergesVehicleAndBase()
    {
      var nodes = new List<TestNode>
      {
        new() { Pos = Vector3.zero, VehicleId = 0, Channel = "Fleet", Sharing = PowerSharingMode.Shared },
        new() { Pos = new Vector3(3f, 0f, 0f), VehicleId = 7, Channel = "fleet", Sharing = PowerSharingMode.Shared }
      };

      var clusters = PowerClusterBuilder.BuildClusters(
        nodes, n => n.Pos, n => n.VehicleId, n => n.Range, n => n.Channel, n => n.Sharing);

      Assert.That(clusters.Count, Is.EqualTo(1));
      Assert.That(clusters[0].Count, Is.EqualTo(2));
    }

    [Test]
    public void CrossNetworkTransfer_SameChannelBaseRechargesVehicle_AndEmitsBlueChargeEvent()
    {
      var baseNet = new PowerSimulationData { NetworkId = "base-1" };
      var baseStorage = MakeStorage(500f, 800f, vehicleId: 0, Vector3.zero, channel: "Home");
      baseNet.Storages.Add(baseStorage);

      var vehicleNet = new PowerSimulationData { NetworkId = "veh-1" };
      var vehicleStorage = MakeStorage(100f, 400f, vehicleId: 10, new Vector3(4f, 0f, 0f), channel: "home");
      var vehicleSource = new PowerSourceData
      {
        VehicleId = 10,
        Position = new Vector3(5f, 1f, 0f),
        Channel = "home"
      };
      vehicleNet.Storages.Add(vehicleStorage);
      vehicleNet.Sources.Add(vehicleSource);

      var events = new List<PowerTransferVisualEvent>();
      var count = PowerCrossNetworkTransferSimulator.SimulateTransfers(
        new List<PowerSimulationData> { baseNet, vehicleNet },
        events);

      Assert.That(count, Is.EqualTo(1));
      Assert.That(vehicleStorage.Energy, Is.EqualTo(100f + PowerCrossNetworkTransferSimulator.DefaultTransferRatePerSecond).Within(0.01f));
      Assert.That(baseStorage.Energy, Is.EqualTo(500f - PowerCrossNetworkTransferSimulator.DefaultTransferRatePerSecond).Within(0.01f));
      Assert.That(events.Count, Is.EqualTo(1));
      Assert.That(events[0].IsChargingVehicle, Is.True);
      Assert.That(events[0].EnergyTransferred, Is.EqualTo(PowerCrossNetworkTransferSimulator.DefaultTransferRatePerSecond).Within(0.01f));
      Assert.That(events[0].FromPosition, Is.EqualTo(baseStorage.Position));
      Assert.That(events[0].ToPosition, Is.EqualTo(vehicleSource.Position));
    }

    [Test]
    public void CrossNetworkTransfer_VehicleInternalOnly_NeverDrainsToBase()
    {
      var baseNet = new PowerSimulationData { NetworkId = "base-1" };
      var baseStorage = MakeStorage(0f, 800f, vehicleId: 0, Vector3.zero, channel: "Home");
      baseNet.Storages.Add(baseStorage);

      var vehicleNet = new PowerSimulationData { NetworkId = "veh-1" };
      var vehicleStorage = MakeStorage(400f, 400f, vehicleId: 10, new Vector3(3f, 0f, 0f), channel: "Home", sharingMode: PowerSharingMode.VehicleInternalOnly);
      vehicleNet.Storages.Add(vehicleStorage);

      var events = new List<PowerTransferVisualEvent>();
      var count = PowerCrossNetworkTransferSimulator.SimulateTransfers(
        new List<PowerSimulationData> { baseNet, vehicleNet },
        events);

      Assert.That(count, Is.EqualTo(0));
      Assert.That(vehicleStorage.Energy, Is.EqualTo(400f).Within(0.01f));
      Assert.That(baseStorage.Energy, Is.EqualTo(0f).Within(0.01f));
      Assert.That(events.Count, Is.EqualTo(0));
    }

    [Test]
    public void CrossNetworkTransfer_VehicleSharedOptIn_ExportsToBaseWithGreenEvent()
    {
      var baseNet = new PowerSimulationData { NetworkId = "base-1" };
      var baseStorage = MakeStorage(0f, 200f, vehicleId: 0, Vector3.zero, channel: "Home");
      baseNet.Storages.Add(baseStorage);

      var vehicleNet = new PowerSimulationData { NetworkId = "veh-1" };
      var vehicleStorage = MakeStorage(400f, 400f, vehicleId: 10, new Vector3(3f, 0f, 0f), channel: "Home", sharingMode: PowerSharingMode.Shared);
      vehicleNet.Storages.Add(vehicleStorage);

      var events = new List<PowerTransferVisualEvent>();
      var count = PowerCrossNetworkTransferSimulator.SimulateTransfers(
        new List<PowerSimulationData> { baseNet, vehicleNet },
        events);

      Assert.That(count, Is.EqualTo(1));
      Assert.That(baseStorage.Energy, Is.EqualTo(PowerCrossNetworkTransferSimulator.DefaultTransferRatePerSecond).Within(0.01f));
      Assert.That(vehicleStorage.Energy, Is.EqualTo(400f - PowerCrossNetworkTransferSimulator.DefaultTransferRatePerSecond).Within(0.01f));
      Assert.That(events.Count, Is.EqualTo(1));
      Assert.That(events[0].IsChargingVehicle, Is.False);
      Assert.That(events[0].EnergyTransferred, Is.EqualTo(PowerCrossNetworkTransferSimulator.DefaultTransferRatePerSecond).Within(0.01f));
    }

    [Test]
    public void CrossNetworkTransfer_RateLimitPreventsInstantDrainAcrossMultipleVehicleStoragesAndTicks()
    {
      var baseNet = new PowerSimulationData { NetworkId = "base-1" };
      var baseStorage = MakeStorage(800f, 800f, vehicleId: 0, Vector3.zero, channel: "Home");
      baseNet.Storages.Add(baseStorage);

      var vehicleNet = new PowerSimulationData { NetworkId = "veh-1" };
      var vehStorageA = MakeStorage(0f, 50f, vehicleId: 10, new Vector3(3f, 0f, 0f), channel: "Home");
      var vehStorageB = MakeStorage(0f, 50f, vehicleId: 10, new Vector3(4f, 0f, 0f), channel: "Home");
      vehicleNet.Storages.Add(vehStorageA);
      vehicleNet.Storages.Add(vehStorageB);

      var events = new List<PowerTransferVisualEvent>();

      // Single 1s tick at 5 Eitr/sec transfers at most 5 Eitr total into the vehicle (not 100 instantly).
      var firstTickCount = PowerCrossNetworkTransferSimulator.SimulateTransfers(
        new List<PowerSimulationData> { baseNet, vehicleNet },
        events,
        deltaTime: 1f,
        maxTransferRatePerSecond: 5f);

      Assert.That(firstTickCount, Is.EqualTo(1));
      Assert.That(vehStorageA.Energy + vehStorageB.Energy, Is.EqualTo(5f).Within(0.01f));
      Assert.That(baseStorage.Energy, Is.EqualTo(795f).Within(0.01f));

      // Over 19 more 1s ticks, both 50-Eitr storages reach full capacity without ever exceeding 5/s.
      for (var tick = 0; tick < 19; tick++)
      {
        PowerCrossNetworkTransferSimulator.SimulateTransfers(
          new List<PowerSimulationData> { baseNet, vehicleNet },
          events,
          deltaTime: 1f,
          maxTransferRatePerSecond: 5f);
      }

      Assert.That(vehStorageA.Energy, Is.EqualTo(50f).Within(0.01f));
      Assert.That(vehStorageB.Energy, Is.EqualTo(50f).Within(0.01f));
      Assert.That(baseStorage.Energy, Is.EqualTo(700f).Within(0.01f));
    }

    [Test]
    public void CrossNetworkTransfer_InvalidDeltaTimeOrRate_TransfersNothing()
    {
      var baseNet = new PowerSimulationData { NetworkId = "base-1" };
      baseNet.Storages.Add(MakeStorage(500f, 800f, vehicleId: 0, Vector3.zero, channel: "Home"));

      var vehicleNet = new PowerSimulationData { NetworkId = "veh-1" };
      vehicleNet.Storages.Add(MakeStorage(0f, 50f, vehicleId: 10, new Vector3(2f, 0f, 0f), channel: "Home"));

      var networks = new List<PowerSimulationData> { baseNet, vehicleNet };
      var events = new List<PowerTransferVisualEvent>();

      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(networks, events, deltaTime: 0f), Is.EqualTo(0));
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(networks, events, deltaTime: -1f), Is.EqualTo(0));
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(networks, events, deltaTime: float.NaN), Is.EqualTo(0));
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(networks, events, deltaTime: float.PositiveInfinity), Is.EqualTo(0));
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(networks, events, deltaTime: 1f, maxTransferRatePerSecond: 0f), Is.EqualTo(0));
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(networks, events, deltaTime: 1f, maxTransferRatePerSecond: -5f), Is.EqualTo(0));
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(networks, events, deltaTime: 1f, maxTransferRatePerSecond: float.NaN), Is.EqualTo(0));
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(networks, events, deltaTime: 0.0001f, maxTransferRatePerSecond: 5f), Is.EqualTo(0));
      Assert.That(vehicleNet.Storages[0].Energy, Is.EqualTo(0f));
    }

    [Test]
    public void CrossNetworkTransfer_DifferentChannelPvpBase_DoesNotTransfer()
    {
      var enemyBase = new PowerSimulationData { NetworkId = "enemy-base" };
      var enemyStorage = MakeStorage(800f, 800f, vehicleId: 0, Vector3.zero, channel: "EnemyBase");
      enemyBase.Storages.Add(enemyStorage);

      var vehicleNet = new PowerSimulationData { NetworkId = "my-veh" };
      var vehicleStorage = MakeStorage(0f, 400f, vehicleId: 10, new Vector3(2f, 0f, 0f), channel: "MyClan");
      vehicleNet.Storages.Add(vehicleStorage);

      var events = new List<PowerTransferVisualEvent>();
      var count = PowerCrossNetworkTransferSimulator.SimulateTransfers(
        new List<PowerSimulationData> { enemyBase, vehicleNet },
        events);

      Assert.That(count, Is.EqualTo(0));
      Assert.That(enemyStorage.Energy, Is.EqualTo(800f).Within(0.01f));
      Assert.That(vehicleStorage.Energy, Is.EqualTo(0f).Within(0.01f));
    }

    [Test]
    public void CrossNetworkTransfer_OutOfRange_DoesNotTransfer()
    {
      var baseNet = new PowerSimulationData { NetworkId = "base" };
      baseNet.Storages.Add(MakeStorage(500f, 800f, vehicleId: 0, Vector3.zero, range: 5f));

      var vehicleNet = new PowerSimulationData { NetworkId = "veh" };
      vehicleNet.Storages.Add(MakeStorage(0f, 400f, vehicleId: 10, new Vector3(50f, 0f, 0f), range: 5f));

      var events = new List<PowerTransferVisualEvent>();
      var count = PowerCrossNetworkTransferSimulator.SimulateTransfers(
        new List<PowerSimulationData> { baseNet, vehicleNet },
        events);

      Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public void DebuggerPanelFormatter_IncludesPieceScopeChannelAndNetworkData()
    {
      var node = MakeStorage(120f, 400f, vehicleId: 5, Vector3.zero, channel: "Fleet-1", sharingMode: PowerSharingMode.VehicleInternalOnly);
      node.NetworkId = "net-abc";
      var sim = new PowerSimulationData { NetworkId = "net-abc", DeltaTime = 1f };
      sim.Storages.Add(node);

      var formatted = PowerFlowDebugFormatter.FormatDebuggerPanel("Eitr Storage", node, sim);
      Assert.That(formatted, Does.Contain("Piece: Eitr Storage"));
      Assert.That(formatted, Does.Contain("Vehicle #5"));
      Assert.That(formatted, Does.Contain("Channel: Fleet-1"));
      Assert.That(formatted, Does.Contain("Sharing: VehicleInternalOnly"));
      Assert.That(formatted, Does.Contain("Pylons: 0"));

      // Also cover consumers + charge/drain conduits in formatter
      var simFull = new PowerSimulationData { NetworkId = "net-full", DeltaTime = 1f };
      simFull.Storages.Add(node);
      simFull.Consumers.Add(new PowerConsumerData { IsDemanding = true });
      simFull.Conduits.Add(new PowerConduitData { Mode = PowerConduitMode.Charge });
      simFull.Conduits.Add(new PowerConduitData { Mode = PowerConduitMode.Drain });
      var fullFormatted = PowerFlowDebugFormatter.FormatDebuggerPanel("Generator", node, simFull);
      Assert.That(fullFormatted, Does.Contain("Conduits: 1 Drain / 1 Charge"));
      Assert.That(fullFormatted, Does.Contain("Consumers: 1"));

      var nullSimFormatted = PowerFlowDebugFormatter.FormatDebuggerPanel("", null, null);
      Assert.That(nullSimFormatted, Does.Contain("Piece: Power Piece"));
      Assert.That(nullSimFormatted, Does.Contain("Network simulation data unavailable."));
    }

    [Test]
    public void CrossNetworkTransfer_EdgeCases_EmptySingleAndNodeTypes()
    {
      var events = new List<PowerTransferVisualEvent>();
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(new List<PowerSimulationData>(), events), Is.EqualTo(0));

      var emptyBase = new PowerSimulationData();
      Assert.That(PowerCrossNetworkTransferSimulator.GetNetworkVehicleId(emptyBase), Is.EqualTo(0));

      var sourceOnlyVeh = new PowerSimulationData();
      sourceOnlyVeh.Sources.Add(new PowerSourceData { VehicleId = 11 });
      Assert.That(PowerCrossNetworkTransferSimulator.GetNetworkVehicleId(sourceOnlyVeh), Is.EqualTo(11));

      var consumerOnlyVeh = new PowerSimulationData();
      consumerOnlyVeh.Consumers.Add(new PowerConsumerData { VehicleId = 12 });
      Assert.That(PowerCrossNetworkTransferSimulator.GetNetworkVehicleId(consumerOnlyVeh), Is.EqualTo(12));

      var conduitOnlyVeh = new PowerSimulationData();
      conduitOnlyVeh.Conduits.Add(new PowerConduitData { VehicleId = 13 });
      Assert.That(PowerCrossNetworkTransferSimulator.GetNetworkVehicleId(conduitOnlyVeh), Is.EqualTo(13));

      var pylonOnlyVeh = new PowerSimulationData();
      pylonOnlyVeh.Pylons.Add(new PowerPylonData { VehicleId = 14 });
      Assert.That(PowerCrossNetworkTransferSimulator.GetNetworkVehicleId(pylonOnlyVeh), Is.EqualTo(14));

      Assert.That(PowerCrossNetworkTransferSimulator.AreNetworksInRangeAndSameChannel(emptyBase, sourceOnlyVeh), Is.False);
      Assert.That(PowerCrossNetworkTransferSimulator.SimulateTransfers(new List<PowerSimulationData> { emptyBase, new PowerSimulationData() }, events), Is.EqualTo(0));
    }

    [Test]
    public void EitrTransferBeamConfig_PowerPresets_HaveBlueAndGreenTints()
    {
      var charge = EitrTransferBeamConfig.CreatePowerChargePreset();
      var drain = EitrTransferBeamConfig.CreatePowerDrainPreset();

      Assert.That(charge.Color.b, Is.GreaterThan(charge.Color.g));
      Assert.That(charge.Color.b, Is.GreaterThan(charge.Color.r));
      Assert.That(drain.Color.g, Is.GreaterThan(drain.Color.b));
      Assert.That(drain.Color.g, Is.GreaterThan(drain.Color.r));
    }
  }
}
