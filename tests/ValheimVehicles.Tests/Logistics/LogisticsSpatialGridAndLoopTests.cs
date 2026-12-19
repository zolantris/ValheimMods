using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsSpatialGridAndLoopTests
{
  [Test]
  public void SpatialGrid_UpsertMoveRemoveAndQueryNeighbors()
  {
    var grid = new LogisticsSpatialGrid(10f);
    Assert.That(grid.CellSize, Is.EqualTo(10f));

    grid.Upsert("c1", new Vector3(0f, 0f, 0f));
    grid.Upsert("c2", new Vector3(5f, 0f, 0f));
    grid.Upsert("c3", new Vector3(25f, 0f, 0f));
    grid.Upsert("", Vector3.zero);
    grid.Upsert("bad", new Vector3(float.NaN, 0f, 0f));
    Assert.That(grid.Count, Is.EqualTo(3));

    var results = new List<string>();
    grid.QueryNeighbors(Vector3.zero, 10f, results, excludeCrateId: "c1");
    Assert.That(results, Is.EquivalentTo(new[] { "c2" }));

    // Move c3 into range (changes cell) and update c2 within same cell
    grid.Upsert("c3", new Vector3(0f, 0f, 8f));
    grid.Upsert("c2", new Vector3(4f, 0f, 0f));
    grid.QueryNeighbors(Vector3.zero, 10f, results, excludeCrateId: "c1");
    Assert.That(results, Is.EquivalentTo(new[] { "c2", "c3" }));

    // Invalid query parameters return empty
    grid.QueryNeighbors(Vector3.zero, 0f, results);
    Assert.That(results, Is.Empty);
    grid.QueryNeighbors(new Vector3(float.PositiveInfinity, 0f, 0f), 10f, results);
    Assert.That(results, Is.Empty);

    // Remove and Clear
    Assert.That(grid.Remove("c2"), Is.True);
    Assert.That(grid.Remove("c2"), Is.False);
    Assert.That(grid.Remove(""), Is.False);
    Assert.That(grid.Count, Is.EqualTo(2));

    grid.Clear();
    Assert.That(grid.Count, Is.EqualTo(0));

    // Invalid cell size falls back to default 16
    var fallback = new LogisticsSpatialGrid(-5f);
    Assert.That(fallback.CellSize, Is.EqualTo(16f));
    Assert.Throws<ArgumentNullException>(() => grid.QueryNeighbors(Vector3.zero, 10f, null!));
  }

  [Test]
  public void LoopDetector_EnforcesStrictAcyclicRoleGraph_ForbidsBufferToBuffer()
  {
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Supply, LogisticsCrateRole.Demand), Is.True);
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Supply, LogisticsCrateRole.Buffer), Is.True);
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Buffer, LogisticsCrateRole.Demand), Is.True);

    // Strictly forbidden edges
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Buffer, LogisticsCrateRole.Buffer), Is.False);
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Supply, LogisticsCrateRole.Supply), Is.False);
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Demand, LogisticsCrateRole.Demand), Is.False);
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Demand, LogisticsCrateRole.Supply), Is.False);
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Demand, LogisticsCrateRole.Buffer), Is.False);
    Assert.That(LogisticsLoopDetector.CanTransferRoles(LogisticsCrateRole.Buffer, LogisticsCrateRole.Supply), Is.False);
  }

  [Test]
  public void LoopDetector_DetectsChurnAlternationsAndSupportsClearAndRemove()
  {
    var detector = new LogisticsLoopDetector();

    // Alternating inbound/outbound for "Wood" within 30s window triggers flag at threshold 3
    Assert.That(detector.RecordTransferAndCheckChurn("b1", "Wood", true, 10.0, churnThreshold: 3, windowSeconds: 30f), Is.False);
    Assert.That(detector.RecordTransferAndCheckChurn("b1", "Wood", false, 12.0, churnThreshold: 3, windowSeconds: 30f), Is.False);
    Assert.That(detector.RecordTransferAndCheckChurn("b1", "Wood", true, 14.0, churnThreshold: 3, windowSeconds: 30f), Is.False);
    Assert.That(detector.RecordTransferAndCheckChurn("b1", "Wood", false, 16.0, churnThreshold: 3, windowSeconds: 30f), Is.True);

    Assert.That(detector.IsFlagged("b1"), Is.True);
    Assert.That(detector.IsItemFlagged("b1", "Wood"), Is.True);
    Assert.That(detector.IsItemFlagged("b1", "Iron"), Is.False);
    Assert.That(detector.TryGetFlag("b1", out var status), Is.True);
    Assert.That(status.IsLoopFlagged, Is.True);
    Assert.That(status.FlaggedItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(status.Reason, Does.Contain("Churn loop"));

    // Clearing flag resets status and history
    Assert.That(detector.ClearFlag("b1"), Is.True);
    Assert.That(detector.IsFlagged("b1"), Is.False);
    Assert.That(detector.TryGetFlag("b1", out _), Is.False);

    // Events outside the sliding window are pruned and do not trigger a false flag
    Assert.That(detector.RecordTransferAndCheckChurn("b1", "Wood", true, 100.0, churnThreshold: 2, windowSeconds: 10f), Is.False);
    Assert.That(detector.RecordTransferAndCheckChurn("b1", "Wood", false, 120.0, churnThreshold: 2, windowSeconds: 10f), Is.False);
    Assert.That(detector.IsFlagged("b1"), Is.False);

    // Manual flag, RemoveCrate, ClearAll, empty input guards
    detector.FlagLoop("b2", "Iron", "", 200.0);
    Assert.That(detector.IsFlagged("b2"), Is.True);
    detector.RemoveCrate("b2");
    Assert.That(detector.IsFlagged("b2"), Is.False);
    detector.FlagLoop("b3", "", "Global loop", 205.0);
    Assert.That(detector.IsItemFlagged("b3", "AnyItem"), Is.True);
    detector.ClearAll();
    Assert.That(detector.IsFlagged("b3"), Is.False);
    Assert.That(detector.RecordTransferAndCheckChurn("", "Wood", true, 1.0), Is.False);
    Assert.That(detector.ClearFlag(""), Is.False);
  }
}

