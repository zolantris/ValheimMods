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

  [Test]
  public void CanLayersCollide_RespectsExcludeOverIncludeOverMatrix()
  {
    // Matrix says layer 29 and layer 0 are ignored, but collider A forces includeLayers = (1 << 0)
    var hullWithInclude = new ColliderAuditEntry(
      1, "ValheimVehicles_ConvexHull_0", "Vehicle", 29, true, false,
      new Bounds(Vector3.zero, Vector3.one * 4f),
      includeLayers: 1 << 0,
      excludeLayers: 1 << 12);
    var defaultItem = new ColliderAuditEntry(
      2, "cannonball_collider", "External", 0, true, false,
      new Bounds(Vector3.zero, Vector3.one));
    var itemLayerDrop = new ColliderAuditEntry(
      3, "cannonball_item_fixed", "External", 12, true, false,
      new Bounds(Vector3.zero, Vector3.one),
      includeLayers: 1 << 29);

    Assert.That(
      VehicleColliderAuditService.CanLayersCollide(hullWithInclude, defaultItem, (_, _) => true),
      Is.True,
      "includeLayers must override Physics.GetIgnoreLayerCollision.");

    Assert.That(
      VehicleColliderAuditService.CanLayersCollide(hullWithInclude, itemLayerDrop, (_, _) => false),
      Is.False,
      "excludeLayers must override both includeLayers and the layer matrix.");

    // Symmetric exclude on B also blocks collision
    var hullNoExclude = new ColliderAuditEntry(
      4, "Hull", "Vehicle", 29, true, false, new Bounds(Vector3.zero, Vector3.one),
      includeLayers: 1 << 10);
    var excludedPiece = new ColliderAuditEntry(
      5, "Piece", "Piece", 10, true, false, new Bounds(Vector3.zero, Vector3.one),
      excludeLayers: 1 << 29);
    Assert.That(
      VehicleColliderAuditService.CanLayersCollide(hullNoExclude, excludedPiece, (_, _) => false),
      Is.False);

    // Out-of-range layer falls back to matrix cleanly
    var invalidLayer = new ColliderAuditEntry(
      6, "BadLayer", "Vehicle", -1, true, false, new Bounds(Vector3.zero, Vector3.one));
    Assert.That(
      VehicleColliderAuditService.CanLayersCollide(invalidLayer, defaultItem, (_, _) => true),
      Is.False);
  }

  [Test]
  public void Audit_DetectsOverlappingExternalVsVehicle_SkipsSameRigidbodyAndExternalNonVehiclePairs()
  {
    var entries = new List<ColliderAuditEntry>
    {
      // Two colliders on the same Rigidbody (id=10) must not be flagged against each other
      new(1, "ValheimVehicles_ConvexHull_0", "Vehicle", 29, true, false,
        new Bounds(Vector3.zero, Vector3.one * 6f), includeLayers: 1 << 0, excludeLayers: 1 << 12, attachedRigidbodyId: 10),
      new(2, "FloatCollider", "Vehicle", 27, true, false,
        new Bounds(Vector3.zero, Vector3.one * 4f), attachedRigidbodyId: 10),
      // Piece on sibling PiecesController (ignored against Vehicle)
      new(3, "DeckFloor", "Piece", 10, true, false,
        new Bounds(Vector3.zero, Vector3.one * 4f), attachedRigidbodyId: 20),
      // Overlapping dropped cannonball on Default layer (0) — MUST be caught!
      new(4, "cannonball_collider", "External", 0, true, false,
        new Bounds(Vector3.zero, Vector3.one * 0.2f), includeLayers: 1 << 29, attachedRigidbodyId: 30),
      // Non-overlapping external collider — must NOT be flagged
      new(5, "FarRock", "External", 0, true, false,
        new Bounds(new Vector3(50f, 0f, 0f), Vector3.one), attachedRigidbodyId: 40),
      // Second overlapping external collider — External<->External must NOT be flagged
      new(6, "DroppedItemProperLayer", "External", 12, true, false,
        new Bounds(Vector3.zero, Vector3.one * 0.2f), attachedRigidbodyId: 50)
    };

    var report = VehicleColliderAuditService.Audit(
      entries,
      (a, b) => (a == 3 && (b == 1 || b == 2)) || (b == 3 && (a == 1 || a == 2)),
      (lA, lB) => lA == 12 || lB == 12 || (lA == 29 && lB == 0) || (lA == 0 && lB == 29));

    Assert.That(report.OverlappingConflictCount, Is.EqualTo(2));
    Assert.That(report.Conflicts.Count, Is.EqualTo(2));
    // Both conflicts must involve cannonball_collider against Vehicle colliders (Hull & FloatCollider)
    Assert.That(report.Conflicts[0].First.Name, Is.EqualTo("FloatCollider").Or.EqualTo("ValheimVehicles_ConvexHull_0"));
    Assert.That(report.Conflicts[0].Second.Name, Is.EqualTo("cannonball_collider"));
    Assert.That(report.Conflicts[1].Second.Name, Is.EqualTo("cannonball_collider"));
  }
}
