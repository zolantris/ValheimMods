using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailVisualPoleAndPrefabTests
{
  [Test]
  public void RailPrefabNames_MatchesAllRailPrefabsAndRejectsOthers()
  {
    Assert.That(RailPrefabNames.IsRailPrefab(RailPrefabNames.RailStation), Is.True);
    Assert.That(RailPrefabNames.IsRailPrefab(RailPrefabNames.RailGuidePole + "(Clone)"), Is.True);
    Assert.That(RailPrefabNames.IsRailPrefab(RailPrefabNames.RailController), Is.True);
    Assert.That(RailPrefabNames.IsRailPrefab(RailPrefabNames.RailPlatform), Is.True);
    Assert.That(RailPrefabNames.IsRailPrefab("WoodFloor"), Is.False);
    Assert.That(RailPrefabNames.IsRailPrefab(null), Is.False);
    Assert.That(RailPrefabNames.IsRailPrefab(""), Is.False);
  }

  [Test]
  public void CollectVisiblePoles_SelectsOnlyPolesWithinFocusRadius()
  {
    var graph = new RailNetworkGraph { MinGuidePolesPerLine = 2, MaxPoleSpacing = 120f };
    var pA = new Vector3(0f, 0f, 0f);
    var pB = new Vector3(300f, 0f, 0f);
    graph.AddOrUpdateStation(new RailStationData("a", "A", pA), out _);
    graph.AddOrUpdateStation(new RailStationData("b", "B", pB), out _);
    graph.AddOrUpdateLine("l1", "a", "b", new[]
    {
      new Vector3(100f, 0f, 0f),
      new Vector3(200f, 0f, 0f)
    }, out _, out _);

    var results = new List<RailVisualPoleInstanceData>();

    // Focus near pole 0 (100,0,0) with radius 60m -> only pole 0 selected (includes Station A wire back-link)
    RailVisualPoleSelector.CollectVisiblePoles(graph, new[] { new Vector3(90f, 0f, 0f) }, 60f, results);
    Assert.That(results.Count, Is.EqualTo(1));
    Assert.That(results[0].PoleIndex, Is.EqualTo(0));
    Assert.That(results[0].HasPrevPoint, Is.True);
    Assert.That(results[0].PrevPoint, Is.EqualTo(pA));
    Assert.That(results[0].NextPoint, Is.EqualTo(new Vector3(200f, 0f, 0f)));
    Assert.That(results[0].HasNextPoint, Is.True);

    // Focus near pole 1 (200,0,0) -> next point is Station B (300,0,0)
    RailVisualPoleSelector.CollectVisiblePoles(graph, new[] { new Vector3(210f, 0f, 0f) }, 60f, results);
    Assert.That(results.Count, Is.EqualTo(1));
    Assert.That(results[0].PoleIndex, Is.EqualTo(1));
    Assert.That(results[0].HasPrevPoint, Is.False);
    Assert.That(results[0].NextPoint, Is.EqualTo(pB));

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
