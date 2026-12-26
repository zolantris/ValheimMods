using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailVisualPoleAndPrefabTests
{
  [Test]
  public void RailPrefabNames_MatchesAllRailPrefabsAndRejectsOthers()
  {
    Assert.That(RailPrefabNames.IsRailPrefab(PrefabNames.VehicleStation), Is.True);
    Assert.That(RailPrefabNames.IsRailPrefab(RailPrefabNames.RailRelaySpire + "(Clone)"), Is.True);
    Assert.That(RailPrefabNames.IsRailPrefab(RailPrefabNames.RailController), Is.True);
    Assert.That(RailPrefabNames.IsRailPrefab(PrefabNames.RailVehicle), Is.True);
    Assert.That(RailPrefabNames.IsRailPrefab("WoodFloor"), Is.False);
    Assert.That(RailPrefabNames.IsRailPrefab(null), Is.False);
    Assert.That(RailPrefabNames.IsRailPrefab(""), Is.False);
  }

  [Test]
  public void RailPrefabNames_IsDisallowedOnVehicle_BlocksStationAndPylonTowerOnly()
  {
    Assert.That(RailPrefabNames.IsDisallowedOnVehicle(PrefabNames.VehicleStation), Is.True);
    Assert.That(RailPrefabNames.IsDisallowedOnVehicle(PrefabNames.VehicleStation + "(Clone)"), Is.True);
    Assert.That(RailPrefabNames.IsDisallowedOnVehicle(RailPrefabNames.RailRelaySpire), Is.True);
    Assert.That(RailPrefabNames.IsDisallowedOnVehicle(RailPrefabNames.RailRelaySpire + "(Clone)"), Is.True);

    Assert.That(RailPrefabNames.IsDisallowedOnVehicle(RailPrefabNames.RailController), Is.False);
    Assert.That(RailPrefabNames.IsDisallowedOnVehicle(PrefabNames.RailVehicle), Is.False);
    Assert.That(RailPrefabNames.IsDisallowedOnVehicle("WoodFloor"), Is.False);
    Assert.That(RailPrefabNames.IsDisallowedOnVehicle(null), Is.False);
    Assert.That(RailPrefabNames.IsDisallowedOnVehicle(""), Is.False);
  }

  [Test]
  public void CollectVisiblePoles_SelectsOnlyPolesWithinFocusRadius()
  {
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 2, MaxPoleSpacing = 120f };
    var pA = new Vector3(0f, 0f, 0f);
    var pB = new Vector3(300f, 0f, 0f);
    var stationA = new VehicleStationData("a", "A", pA) { DockOffset = new Vector3(8f, 0f, 2f) };
    var stationB = new VehicleStationData("b", "B", pB, 90f, dockOffset: new Vector3(6f, 0f, -3f));
    graph.AddOrUpdateStation(stationA, out _);
    graph.AddOrUpdateStation(stationB, out _);
    graph.AddOrUpdateLine("l1", "a", "b", new[]
    {
      new Vector3(100f, 0f, 0f),
      new Vector3(200f, 0f, 0f)
    }, out _, out _);

    var results = new List<RailVisualPoleInstanceData>();

    // Focus near pole 0 (100,0,0) with radius 60m -> only pole 0 selected (includes Station A dock-offset wire back-link)
    RailVisualPoleSelector.CollectVisiblePoles(graph, new[] { new Vector3(90f, 0f, 0f) }, 60f, results);
    Assert.That(results.Count, Is.EqualTo(1));
    Assert.That(results[0].PoleIndex, Is.EqualTo(0));
    Assert.That(results[0].HasPrevPoint, Is.True);
    Assert.That(results[0].PrevPoint, Is.EqualTo(stationA.GetDockWorldPosition()));
    Assert.That(results[0].PrevPoint, Is.Not.EqualTo(pA));
    Assert.That(results[0].NextPoint, Is.EqualTo(new Vector3(200f, 0f, 0f)));
    Assert.That(results[0].HasNextPoint, Is.True);

    // Focus near pole 1 (200,0,0) -> next point is Station B dock world position (not raw station origin)
    RailVisualPoleSelector.CollectVisiblePoles(graph, new[] { new Vector3(210f, 0f, 0f) }, 60f, results);
    Assert.That(results.Count, Is.EqualTo(1));
    Assert.That(results[0].PoleIndex, Is.EqualTo(1));
    Assert.That(results[0].HasPrevPoint, Is.False);
    Assert.That(results[0].NextPoint, Is.EqualTo(stationB.GetDockWorldPosition()));
    Assert.That(results[0].NextPoint, Is.Not.EqualTo(pB));

    // Guard cases
    RailVisualPoleSelector.CollectVisiblePoles(null, new[] { Vector3.zero }, 60f, results);
    Assert.That(results, Is.Empty);
    RailVisualPoleSelector.CollectVisiblePoles(graph, null, 60f, results);
    Assert.That(results, Is.Empty);
    RailVisualPoleSelector.CollectVisiblePoles(graph, new[] { Vector3.zero }, 0f, results);
    Assert.That(results, Is.Empty);
    RailVisualPoleSelector.CollectVisiblePoles(graph, new[] { Vector3.zero }, 60f, null!);
  }
}