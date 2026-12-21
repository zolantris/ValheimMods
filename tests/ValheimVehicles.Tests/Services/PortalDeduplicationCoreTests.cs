using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class PortalDeduplicationCoreTests
{
  [Test]
  public void SelectDuplicateVehiclePortals_EmptyOrSingle_ReturnsEmpty()
  {
    Assert.That(PortalDeduplicationCore.SelectDuplicateVehiclePortals<int>(null), Is.Empty);
    Assert.That(PortalDeduplicationCore.SelectDuplicateVehiclePortals(new List<VehiclePortalCandidate<int>>()), Is.Empty);
    Assert.That(
      PortalDeduplicationCore.SelectDuplicateVehiclePortals(new List<VehiclePortalCandidate<int>>
      {
        new(1, 100, Vector3.zero, "home", 1)
      }),
      Is.Empty);
  }

  [Test]
  public void SelectDuplicateVehiclePortals_ThousandsOfOverlappingPortals_KeepsOneTaggedCanonicalPortal()
  {
    var candidates = new List<VehiclePortalCandidate<int>>();
    for (var i = 0; i < 2000; i++)
    {
      var tag = i == 777 ? "Submarine" : string.Empty;
      var jitter = new Vector3(0.01f * (i % 3), 0f, -0.01f * (i % 2));
      candidates.Add(new VehiclePortalCandidate<int>(i, 42, new Vector3(2f, 1f, -3f) + jitter, tag, i));
    }

    var duplicates = PortalDeduplicationCore.SelectDuplicateVehiclePortals(candidates);

    Assert.That(duplicates.Count, Is.EqualTo(1999));
    Assert.That(duplicates, Does.Not.Contain(777));
  }

  [Test]
  public void SelectDuplicateVehiclePortals_SameStableIdRepeatedEntries_DoesNotMarkCanonicalPortalAsDuplicate_Regression()
  {
    var candidates = new List<VehiclePortalCandidate<int>>
    {
      new(42, 100, new Vector3(1f, 2f, 3f), "Home", 999),
      new(42, 100, new Vector3(1f, 2f, 3f), "Home", 999),
      new(43, 100, new Vector3(1f, 2f, 3f), "", 1000)
    };

    var duplicates = PortalDeduplicationCore.SelectDuplicateVehiclePortals(candidates);

    Assert.That(duplicates, Is.EqualTo(new[] { 43 }));
  }

  [Test]
  public void SelectDuplicateVehiclePortals_UntaggedDuplicates_KeepsLowestStableId()
  {
    var candidates = new List<VehiclePortalCandidate<int>>
    {
      new(10, 42, new Vector3(1f, 0f, 1f), null, 50),
      new(20, 42, new Vector3(1.02f, 0f, 0.99f), "", 10),
      new(30, 42, new Vector3(1f, 0f, 1f), "", 30)
    };

    var duplicates = PortalDeduplicationCore.SelectDuplicateVehiclePortals(candidates);

    Assert.That(duplicates, Is.EquivalentTo(new[] { 10, 30 }));
  }

  [Test]
  public void SelectDuplicateVehiclePortals_DistinctPositionsOrPrefabs_KeepsAll()
  {
    var candidates = new List<VehiclePortalCandidate<int>>
    {
      new(1, 42, new Vector3(0f, 0f, 0f), "A", 1),
      new(2, 42, new Vector3(3f, 0f, 0f), "B", 2),
      new(3, 99, new Vector3(0f, 0f, 0f), "C", 3),
      new(4, 42, new Vector3(float.NaN, 0f, 0f), "Bad", 4)
    };

    var duplicates = PortalDeduplicationCore.SelectDuplicateVehiclePortals(candidates, -1f);

    Assert.That(duplicates, Is.Empty);
  }

  [Test]
  public void DeduplicatePortalObjectsMap_RemovesInvalidDuplicatesAndMisplacedPortals()
  {
    var map = new Dictionary<Vector2Int, List<string>>
    {
      [new Vector2Int(0, 0)] = new() { "p1", "p1", "invalid", "p2" },
      [new Vector2Int(1, 0)] = new() { "p1", "p3" },
      [new Vector2Int(2, 0)] = null!
    };

    var expectedSectors = new Dictionary<string, Vector2Int>
    {
      ["p1"] = new(0, 0),
      ["p2"] = new(5, 5),
      ["p3"] = new(1, 0)
    };

    var changed = PortalDeduplicationCore.DeduplicatePortalObjectsMap(
      map,
      p => p != "invalid",
      p => expectedSectors[p]);

    Assert.That(changed, Is.True);
    Assert.That(map.ContainsKey(new Vector2Int(2, 0)), Is.False);
    Assert.That(map[new Vector2Int(0, 0)], Is.EqualTo(new[] { "p1" }));
    Assert.That(map[new Vector2Int(1, 0)], Is.EqualTo(new[] { "p3" }));
    Assert.That(map[new Vector2Int(5, 5)], Is.EqualTo(new[] { "p2" }));
  }

  [Test]
  public void DeduplicatePortalObjectsMap_AlreadyCleanOrNull_ReturnsFalse()
  {
    Assert.That(
      PortalDeduplicationCore.DeduplicatePortalObjectsMap<int, string>(null, _ => true, _ => 0),
      Is.False);

    var clean = new Dictionary<int, List<string>>
    {
      [1] = new() { "p1" }
    };

    Assert.That(
      PortalDeduplicationCore.DeduplicatePortalObjectsMap(clean, _ => true, _ => 1),
      Is.False);
  }
}
