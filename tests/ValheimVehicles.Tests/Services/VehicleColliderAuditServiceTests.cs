using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleColliderAuditServiceTests
{
  [Test]
  public void Audit_HandlesNullEmptyDisabledAndTriggerColliders()
  {
    var nullReport = VehicleColliderAuditService.Audit(null, null, null);
    Assert.That(nullReport.TotalCollidersScanned, Is.EqualTo(0));
    Assert.That(nullReport.Conflicts, Is.Empty);

    var entries = new List<ColliderAuditEntry>
    {
      new(1, "", "", 0, enabled: false, isTrigger: false, new Bounds(Vector3.zero, Vector3.one)),
      new(2, "TriggerBox", "Vehicle", 0, enabled: true, isTrigger: true, new Bounds(Vector3.zero, Vector3.one))
    };

    var report = VehicleColliderAuditService.Audit(entries, null, null);
    Assert.That(report.TotalCollidersScanned, Is.EqualTo(2));
    Assert.That(report.ActivePhysicalColliders, Is.EqualTo(0));
    Assert.That(report.TotalPairsChecked, Is.EqualTo(0));
    Assert.That(report.Conflicts, Is.Empty);
    Assert.That(entries[0].Name, Is.EqualTo("<unnamed>"));
    Assert.That(entries[0].Category, Is.EqualTo("Unknown"));
  }

  [Test]
  public void Audit_DetectsNonIgnoredConflictsAndPrioritizesOverlappingAndCrossCategory()
  {
    var entries = new List<ColliderAuditEntry>
    {
      new(1, "VehicleHull", "Vehicle", 10, true, false, new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f))),
      new(2, "WoodFloor", "Piece", 10, true, false, new Bounds(new Vector3(1f, 0f, 0f), new Vector3(2f, 1f, 2f))),
      new(3, "WoodWall", "Piece", 10, true, false, new Bounds(new Vector3(20f, 0f, 0f), new Vector3(2f, 2f, 2f))),
      new(4, "IgnoredPiece", "Piece", 10, true, false, new Bounds(Vector3.zero, Vector3.one)),
      new(5, "LayerIgnored", "Vehicle", 29, true, false, new Bounds(Vector3.zero, Vector3.one))
    };

    var report = VehicleColliderAuditService.Audit(
      entries,
      (a, b) => a == 4 || b == 4,
      (layerA, layerB) => layerA == 29 || layerB == 29);

    Assert.That(report.TotalCollidersScanned, Is.EqualTo(5));
    Assert.That(report.ActivePhysicalColliders, Is.EqualTo(5));
    Assert.That(report.TotalPairsChecked, Is.EqualTo(10));
    Assert.That(report.OverlappingConflictCount, Is.EqualTo(1));
    Assert.That(report.Conflicts.Count, Is.EqualTo(3));

    // First conflict must be the overlapping Piece <-> Vehicle pair
    Assert.That(report.Conflicts[0].IsOverlapping, Is.True);
    Assert.That(report.Conflicts[0].First.Name, Is.EqualTo("VehicleHull"));
    Assert.That(report.Conflicts[0].Second.Name, Is.EqualTo("WoodFloor"));

    // Second conflict must be non-overlapping cross-category (VehicleHull <-> WoodWall)
    Assert.That(report.Conflicts[1].IsOverlapping, Is.False);
    Assert.That(report.Conflicts[1].First.Name, Is.EqualTo("VehicleHull"));
    Assert.That(report.Conflicts[1].Second.Name, Is.EqualTo("WoodWall"));

    // Third conflict is same-category non-overlapping (WoodFloor <-> WoodWall)
    Assert.That(report.Conflicts[2].First.Name, Is.EqualTo("WoodFloor"));
    Assert.That(report.Conflicts[2].Second.Name, Is.EqualTo("WoodWall"));
  }

  [Test]
  public void Audit_SortsSamePriorityConflictsByNameDeterministically()
  {
    var entries = new List<ColliderAuditEntry>
    {
      new(1, "B_Piece", "Piece", 0, true, false, new Bounds(new Vector3(0f, 0f, 0f), Vector3.one)),
      new(2, "A_Piece", "Piece", 0, true, false, new Bounds(new Vector3(10f, 0f, 0f), Vector3.one)),
      new(3, "C_Piece", "Piece", 0, true, false, new Bounds(new Vector3(20f, 0f, 0f), Vector3.one))
    };

    var report = VehicleColliderAuditService.Audit(entries, (_, _) => false, (_, _) => false);
    Assert.That(report.Conflicts.Count, Is.EqualTo(3));
    Assert.That(report.Conflicts[0].First.Name, Is.EqualTo("A_Piece"));
    Assert.That(report.Conflicts[0].Second.Name, Is.EqualTo("C_Piece"));
    Assert.That(report.Conflicts[1].First.Name, Is.EqualTo("B_Piece"));
    Assert.That(report.Conflicts[1].Second.Name, Is.EqualTo("A_Piece"));
    Assert.That(report.Conflicts[2].First.Name, Is.EqualTo("B_Piece"));
    Assert.That(report.Conflicts[2].Second.Name, Is.EqualTo("C_Piece"));
  }

  [Test]
  public void FormatSummary_FormatsNullEmptyCleanAndTruncatedConflictReports()
  {
    Assert.That(VehicleColliderAuditService.FormatSummary(null), Is.EqualTo("No collider audit run yet."));

    var emptyReport = new ColliderAuditReport(3, 0, 0, new List<ColliderConflict>(), 0);
    Assert.That(
      VehicleColliderAuditService.FormatSummary(emptyReport),
      Does.Contain("0 active physical colliders"));

    var cleanReport = new ColliderAuditReport(4, 4, 6, new List<ColliderConflict>(), 0);
    Assert.That(
      VehicleColliderAuditService.FormatSummary(cleanReport),
      Does.Contain("All active vehicle/piece colliders are properly ignoring each other."));

    var entries = new List<ColliderAuditEntry>
    {
      new(1, "Hull", "Vehicle", 10, true, false, new Bounds(Vector3.zero, Vector3.one * 2f)),
      new(2, "Floor", "Piece", 10, true, false, new Bounds(Vector3.zero, Vector3.one)),
      new(3, "Wall", "Piece", 10, true, false, new Bounds(new Vector3(10f, 0f, 0f), Vector3.one))
    };

    var report = VehicleColliderAuditService.Audit(entries, (_, _) => false, (_, _) => false);
    var truncated = VehicleColliderAuditService.FormatSummary(report, maxEntries: 1);
    Assert.That(truncated, Does.Contain("[OVERLAP]"));
    Assert.That(truncated, Does.Contain("...and 2 more"));

    var full = VehicleColliderAuditService.FormatSummary(report, maxEntries: 10);
    Assert.That(full, Does.Contain("[NOT IGNORED]"));
    Assert.That(full, Does.Not.Contain("...and"));
  }
}
