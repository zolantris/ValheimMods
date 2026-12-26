using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using PowerSystem.Integrations;
using PowerSystem.Components;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Prefabs;
using PowerSystem.Interfaces;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
public class PowerClusterBuilderTests
{
  private const float MaxJoinDistance = 8f;
  private const float MaxJoinSqr = MaxJoinDistance * MaxJoinDistance;

  private sealed record TestPowerNode(string Name, Vector3 Position, int VehicleId);

  [Test]
  public void ShouldJoinCluster_SameNonZeroVehicleId_ReturnsTrueRegardlessOfDistance()
  {
    var result = PowerClusterBuilder.ShouldJoinCluster(
      new Vector3(0f, 0f, 0f),
      vehicleIdA: 42,
      new Vector3(500f, 100f, -300f),
      vehicleIdB: 42,
      MaxJoinSqr);

    Assert.That(result, Is.True);
  }

  [Test]
  public void ShouldJoinCluster_DifferentVehicleIds_FarApart_ReturnsFalse()
  {
    var result = PowerClusterBuilder.ShouldJoinCluster(
      new Vector3(0f, 0f, 0f),
      vehicleIdA: 42,
      new Vector3(20f, 0f, 0f),
      vehicleIdB: 99,
      MaxJoinSqr);

    Assert.That(result, Is.False);
  }

  [Test]
  public void ShouldJoinCluster_DifferentVehicleIds_WithinDistance_ReturnsTrue()
  {
    var result = PowerClusterBuilder.ShouldJoinCluster(
      new Vector3(0f, 0f, 0f),
      vehicleIdA: 42,
      new Vector3(8f, 0f, 0f),
      vehicleIdB: 99,
      MaxJoinSqr);

    Assert.That(result, Is.True);
  }

  [Test]
  public void ShouldJoinCluster_WorldNodesZeroVehicleId_RespectsDistance()
  {
    Assert.That(
      PowerClusterBuilder.ShouldJoinCluster(Vector3.zero, 0, new Vector3(8f, 0f, 0f), 0, MaxJoinSqr),
      Is.True,
      "World nodes at exact MaxJoinDistance should join.");

    Assert.That(
      PowerClusterBuilder.ShouldJoinCluster(Vector3.zero, 0, new Vector3(8.01f, 0f, 0f), 0, MaxJoinSqr),
      Is.False,
      "World nodes beyond MaxJoinDistance should not join even though both have vehicleId 0.");
  }

  [Test]
  public void BuildClusters_NullOrEmpty_ReturnsEmptyList()
  {
    Assert.That(
      PowerClusterBuilder.BuildClusters<TestPowerNode>(null!, n => n.Position, n => n.VehicleId, MaxJoinSqr),
      Is.Empty);

    Assert.That(
      PowerClusterBuilder.BuildClusters(new List<TestPowerNode>(), n => n.Position, n => n.VehicleId, MaxJoinSqr),
      Is.Empty);
  }

  [Test]
  public void BuildClusters_VehicleNodesFarApart_AllJoinSingleCluster()
  {
    var nodes = new List<TestPowerNode>
    {
      new("Generator", new Vector3(0f, 0f, 0f), VehicleId: 101),
      new("Storage", new Vector3(45f, 5f, 0f), VehicleId: 101),
      new("SwivelMechanism", new Vector3(-60f, 12f, 30f), VehicleId: 101)
    };

    var clusters = PowerClusterBuilder.BuildClusters(nodes, n => n.Position, n => n.VehicleId, MaxJoinSqr);

    Assert.That(clusters, Has.Count.EqualTo(1));
    Assert.That(clusters[0].Select(n => n.Name), Is.EquivalentTo(new[] { "Generator", "Storage", "SwivelMechanism" }));
  }

  [Test]
  public void BuildClusters_TwoSeparateVehiclesFarApart_FormSeparateClusters()
  {
    var nodes = new List<TestPowerNode>
    {
      new("V1_Gen", new Vector3(0f, 0f, 0f), VehicleId: 101),
      new("V1_Mech", new Vector3(50f, 0f, 0f), VehicleId: 101),
      new("V2_Gen", new Vector3(100f, 0f, 0f), VehicleId: 202),
      new("V2_Mech", new Vector3(160f, 0f, 0f), VehicleId: 202)
    };

    var clusters = PowerClusterBuilder.BuildClusters(nodes, n => n.Position, n => n.VehicleId, MaxJoinSqr);

    Assert.That(clusters, Has.Count.EqualTo(2));
    Assert.That(clusters[0].Select(n => n.Name), Is.EquivalentTo(new[] { "V1_Gen", "V1_Mech" }));
    Assert.That(clusters[1].Select(n => n.Name), Is.EquivalentTo(new[] { "V2_Gen", "V2_Mech" }));
  }

  [Test]
  public void BuildClusters_GroundNodeNearVehicleNode_BridgesEntireVehicle()
  {
    var nodes = new List<TestPowerNode>
    {
      new("GroundPylon", new Vector3(0f, 0f, 0f), VehicleId: 0),
      new("VehicleStorage", new Vector3(5f, 0f, 0f), VehicleId: 303),
      new("VehicleFarMechanism", new Vector3(100f, 0f, 0f), VehicleId: 303),
      new("UnrelatedGroundMechanism", new Vector3(100f, 0f, 50f), VehicleId: 0)
    };

    var clusters = PowerClusterBuilder.BuildClusters(nodes, n => n.Position, n => n.VehicleId, MaxJoinSqr);

    Assert.That(clusters, Has.Count.EqualTo(2));
    var bridgedCluster = clusters.Single(c => c.Any(n => n.Name == "GroundPylon"));
    Assert.That(
      bridgedCluster.Select(n => n.Name),
      Is.EquivalentTo(new[] { "GroundPylon", "VehicleStorage", "VehicleFarMechanism" }));
  }

  [Test]
  public void GetVehicleId_NullZdo_ReturnsZero()
  {
    Assert.That(PowerSystemClusterManager.GetVehicleId(null), Is.EqualTo(0));
  }
}
