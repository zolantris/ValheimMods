using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Enums;

namespace ValheimVehicles.Tests;

[TestFixture]
public class PowerDemoSimulationPlannerTests
{
  private PowerDemoSimulationPlanner _planner = null!;
  private List<PowerDemoLink> _activeLinks = null!;
  private List<PowerDemoLink> _blockedLinks = null!;

  [SetUp]
  public void SetUp()
  {
    _planner = new PowerDemoSimulationPlanner();
    _activeLinks = new List<PowerDemoLink>();
    _blockedLinks = new List<PowerDemoLink>();
  }

  [Test]
  public void CanConnect_NullOrSelfOrZeroRange_ReturnsFalse()
  {
    var node = new PowerDemoNodeState { Id = "a", ConnectionRange = 10f };
    var zeroRange = new PowerDemoNodeState { Id = "b", ConnectionRange = 0f };
    var zeroRange2 = new PowerDemoNodeState { Id = "c", ConnectionRange = 0f };

    Assert.That(PowerDemoSimulationPlanner.CanConnect(null, node, out _, out _), Is.False);
    Assert.That(PowerDemoSimulationPlanner.CanConnect(node, null, out _, out _), Is.False);
    Assert.That(PowerDemoSimulationPlanner.CanConnect(node, node, out _, out _), Is.False);
    Assert.That(PowerDemoSimulationPlanner.CanConnect(zeroRange, zeroRange2, out _, out _), Is.False);
  }

  [Test]
  public void CanConnect_OutOfRange_ReturnsFalseWithNoneKind()
  {
    var a = new PowerDemoNodeState { Id = "a", Position = Vector3.zero, ConnectionRange = 5f };
    var b = new PowerDemoNodeState { Id = "b", Position = new Vector3(12f, 0f, 0f), ConnectionRange = 5f };

    var connected = PowerDemoSimulationPlanner.CanConnect(a, b, out var kind, out var dist);

    Assert.That(connected, Is.False);
    Assert.That(kind, Is.EqualTo(PowerDemoLinkKind.None));
    Assert.That(dist, Is.EqualTo(12f).Within(0.001f));
  }

  [Test]
  public void IsolatedNetworks_DifferentIdTagsWithinRange_DoNotTransferPower()
  {
    var alphaSource = new PowerDemoNodeState
    {
      Id = "a_src",
      Role = PowerDemoNodeRole.Source,
      Position = new Vector3(-4f, 0f, 0f),
      Channel = "ALPHA",
      ConnectionRange = 6f,
      GenerationRate = 15f
    };
    var alphaPylon = new PowerDemoNodeState
    {
      Id = "a_pylon",
      Role = PowerDemoNodeRole.Pylon,
      Position = new Vector3(-2f, 0f, 0f),
      Channel = "ALPHA",
      ConnectionRange = 10f
    };
    var betaPylon = new PowerDemoNodeState
    {
      Id = "b_pylon",
      Role = PowerDemoNodeRole.Pylon,
      Position = new Vector3(2f, 0f, 0f),
      Channel = "BETA",
      ConnectionRange = 10f
    };
    var betaStorage = new PowerDemoNodeState
    {
      Id = "b_store",
      Role = PowerDemoNodeRole.Storage,
      Position = new Vector3(4f, 0f, 0f),
      Channel = "BETA",
      ConnectionRange = 6f,
      Energy = 0f,
      MaxEnergy = 100f
    };

    var nodes = new List<PowerDemoNodeState> { alphaSource, alphaPylon, betaPylon, betaStorage };
    _planner.Step(nodes, 1f, _activeLinks, _blockedLinks);

    Assert.That(betaStorage.Energy, Is.EqualTo(0f));
    Assert.That(_blockedLinks.Exists(l => l.Kind == PowerDemoLinkKind.BlockedDifferentChannel), Is.True);

    // Matching the tag immediately allows power transfer across the pylons.
    betaPylon.Channel = "ALPHA";
    betaStorage.Channel = "ALPHA";
    _planner.Step(nodes, 1f, _activeLinks, _blockedLinks);

    Assert.That(betaStorage.Energy, Is.GreaterThan(0f));
    Assert.That(_blockedLinks, Is.Empty);
  }

  [Test]
  public void LandVehicle_SharedMode_RechargesFromPylonAndStorage()
  {
    var storage = new PowerDemoNodeState
    {
      Id = "base_storage",
      Role = PowerDemoNodeRole.Storage,
      Position = new Vector3(-4f, 0f, 0f),
      Channel = "BASE",
      SharingMode = PowerSharingMode.Shared,
      ConnectionRange = 6f,
      Energy = 100f,
      MaxEnergy = 200f
    };
    var pylon = new PowerDemoNodeState
    {
      Id = "base_pylon",
      Role = PowerDemoNodeRole.Pylon,
      Position = Vector3.zero,
      Channel = "BASE",
      SharingMode = PowerSharingMode.Shared,
      ConnectionRange = 10f
    };
    var landVehicle = new PowerDemoNodeState
    {
      Id = "land_vehicle",
      Role = PowerDemoNodeRole.LandVehicle,
      Position = new Vector3(5f, 0f, 0f),
      Channel = "BASE",
      SharingMode = PowerSharingMode.Shared,
      VehicleId = 42,
      ConnectionRange = 8f,
      Energy = 20f,
      MaxEnergy = 100f,
      ConsumptionRate = 5f
    };

    var nodes = new List<PowerDemoNodeState> { storage, pylon, landVehicle };
    _planner.Step(nodes, 1f, _activeLinks, _blockedLinks, maxTransferRatePerSecond: 20f);

    Assert.That(_activeLinks.Exists(l => l.Kind == PowerDemoLinkKind.VehicleTransfer && l.IsActiveTransfer), Is.True);
    Assert.That(landVehicle.Energy, Is.GreaterThan(20f));
    Assert.That(storage.Energy, Is.LessThan(100f));
  }

  [Test]
  public void LandVehicle_VehicleInternalOnly_IsBlockedFromBasePylonAndBurnsOwnEnergy()
  {
    var pylon = new PowerDemoNodeState
    {
      Id = "base_pylon",
      Role = PowerDemoNodeRole.Pylon,
      Position = Vector3.zero,
      Channel = "BASE",
      SharingMode = PowerSharingMode.Shared,
      ConnectionRange = 10f
    };
    var landVehicle = new PowerDemoNodeState
    {
      Id = "land_vehicle",
      Role = PowerDemoNodeRole.LandVehicle,
      Position = new Vector3(4f, 0f, 0f),
      Channel = "BASE",
      SharingMode = PowerSharingMode.VehicleInternalOnly,
      VehicleId = 42,
      ConnectionRange = 8f,
      Energy = 20f,
      MaxEnergy = 100f,
      ConsumptionRate = 5f
    };

    var nodes = new List<PowerDemoNodeState> { pylon, landVehicle };
    _planner.Step(nodes, 1f, _activeLinks, _blockedLinks);

    Assert.That(_activeLinks, Is.Empty);
    Assert.That(_blockedLinks.Exists(l => l.Kind == PowerDemoLinkKind.BlockedSharingMode), Is.True);
    Assert.That(landVehicle.Energy, Is.EqualTo(15f).Within(0.001f));
  }

  [Test]
  public void StationToStationRelay_ActsAsLocalPowerNodeForSmallerPylons()
  {
    var hubSource = new PowerDemoNodeState
    {
      Id = "hub_source",
      Role = PowerDemoNodeRole.Source,
      Position = new Vector3(-14f, 0f, 0f),
      Channel = "RAIL",
      ConnectionRange = 6f,
      GenerationRate = 20f
    };
    var hubStorage = new PowerDemoNodeState
    {
      Id = "hub_storage",
      Role = PowerDemoNodeRole.Storage,
      Position = new Vector3(-13f, 0f, 2f),
      Channel = "RAIL",
      ConnectionRange = 6f,
      Energy = 150f,
      MaxEnergy = 200f
    };
    var stationA = new PowerDemoNodeState
    {
      Id = "station_a",
      Role = PowerDemoNodeRole.Station,
      Position = new Vector3(-10f, 0f, 0f),
      Channel = "RAIL",
      ConnectionRange = 8f,
      StationRelayRange = 30f
    };
    var stationB = new PowerDemoNodeState
    {
      Id = "station_b",
      Role = PowerDemoNodeRole.Station,
      Position = new Vector3(10f, 0f, 0f),
      Channel = "RAIL",
      ConnectionRange = 10f,
      StationRelayRange = 30f
    };
    var localPylon = new PowerDemoNodeState
    {
      Id = "local_pylon",
      Role = PowerDemoNodeRole.Pylon,
      Position = new Vector3(16f, 0f, 0f),
      Channel = "RAIL",
      ConnectionRange = 8f
    };
    var outpostStorage = new PowerDemoNodeState
    {
      Id = "outpost_storage",
      Role = PowerDemoNodeRole.Storage,
      Position = new Vector3(20f, 0f, 2f),
      Channel = "RAIL",
      ConnectionRange = 6f,
      Energy = 10f,
      MaxEnergy = 200f
    };
    var outpostConsumer = new PowerDemoNodeState
    {
      Id = "outpost_consumer",
      Role = PowerDemoNodeRole.Consumer,
      Position = new Vector3(20f, 0f, -2f),
      Channel = "RAIL",
      ConnectionRange = 6f,
      ConsumptionRate = 6f
    };

    var nodes = new List<PowerDemoNodeState>
    {
      hubSource, hubStorage, stationA, stationB, localPylon, outpostStorage, outpostConsumer
    };

    _planner.Step(nodes, 1f, _activeLinks, _blockedLinks, maxTransferRatePerSecond: 25f);

    Assert.That(_activeLinks.Exists(l => l.Kind == PowerDemoLinkKind.StationRelay && l.IsActiveTransfer), Is.True);
    Assert.That(outpostStorage.Energy, Is.GreaterThan(10f));
    Assert.That(outpostConsumer.LastNetFlowRate, Is.GreaterThan(0f));
  }

  [Test]
  public void Step_InvalidDeltaTimeOrEmptyNodes_DoesNotThrow()
  {
    var nodes = new List<PowerDemoNodeState>();
    _planner.Step(nodes, 1f, _activeLinks, _blockedLinks);
    Assert.That(_activeLinks, Is.Empty);

    nodes.Add(new PowerDemoNodeState { Id = "only_one", Energy = 10f, MaxEnergy = 100f });
    _planner.Step(nodes, 0f, _activeLinks, _blockedLinks);
    _planner.Step(nodes, float.NaN, _activeLinks, _blockedLinks);
    _planner.Step(nodes, float.PositiveInfinity, _activeLinks, _blockedLinks);
    Assert.That(nodes[0].Energy, Is.EqualTo(10f));
  }
}
