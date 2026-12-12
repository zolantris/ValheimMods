using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class PiecesAndManagerServicesTests
{
  [Test]
  public void PiecesRebuildMath_OriginShift_RespectsXZAndMinDistance()
  {
    var bounds = new Bounds(new Vector3(3f, 5f, -4f), new Vector3(10f, 10f, 10f));

    Assert.That(PiecesRebuildMath.GetDesiredLocalOriginShift(bounds, recenterOnlyXZ: true),
      Is.EqualTo(new Vector3(3f, 0f, -4f)));
    Assert.That(PiecesRebuildMath.GetDesiredLocalOriginShift(bounds, recenterOnlyXZ: false),
      Is.EqualTo(new Vector3(3f, 5f, -4f)));

    Assert.That(PiecesRebuildMath.ShouldApplyLocalOriginShift(new Vector3(5f, 0f, 0f), false, 1f), Is.False);
    Assert.That(PiecesRebuildMath.ShouldApplyLocalOriginShift(new Vector3(0.5f, 0f, 0f), true, 1f), Is.False);
    Assert.That(PiecesRebuildMath.ShouldApplyLocalOriginShift(new Vector3(1f, 0f, 0f), true, 1f), Is.True);
  }

  [Test]
  public void PiecesRebuildMath_RebuildDelayAndRevisionChecks_ClampAndDetectChanges()
  {
    Assert.That(PiecesRebuildMath.ComputeRebuildDelay(0, 0.02f, 0.1f, 60f), Is.EqualTo(0.1f).Within(0.0001f));
    Assert.That(PiecesRebuildMath.ComputeRebuildDelay(100, 0.02f, 0.1f, 60f), Is.EqualTo(2f).Within(0.0001f));
    Assert.That(PiecesRebuildMath.ComputeRebuildDelay(5000, 0.02f, 0.1f, 60f), Is.EqualTo(60f).Within(0.0001f));

    Assert.That(PiecesRebuildMath.ShouldRebuildBounds(1, 1, 10, 10), Is.False);
    Assert.That(PiecesRebuildMath.ShouldRebuildBounds(2, 1, 10, 10), Is.True);
    Assert.That(PiecesRebuildMath.ShouldRebuildBounds(1, 1, 11, 10), Is.True);
  }

  [Test]
  public void VehicleManagerHierarchyService_LinksReparentsAndCleansUp()
  {
    var hierarchy = new VehicleManagerHierarchyService();

    // Reject invalid/self links
    Assert.That(hierarchy.TryLinkChildToParent(0, 1), Is.False);
    Assert.That(hierarchy.TryLinkChildToParent(1, 0), Is.False);
    Assert.That(hierarchy.TryLinkChildToParent(5, 5), Is.False);
    Assert.That(hierarchy.UnlinkChild(99), Is.False);
    Assert.That(hierarchy.GetChildren(99), Is.Empty);

    // Link children 10 and 11 to parent 1
    Assert.That(hierarchy.TryLinkChildToParent(10, 1), Is.True);
    Assert.That(hierarchy.TryLinkChildToParent(10, 1), Is.True); // idempotent
    Assert.That(hierarchy.TryLinkChildToParent(11, 1), Is.True);
    Assert.That(hierarchy.TryGetParent(10, out var p10), Is.True);
    Assert.That(p10, Is.EqualTo(1));
    Assert.That(hierarchy.GetChildren(1), Is.EquivalentTo(new[] { 10, 11 }));

    // Reparent child 10 from parent 1 to parent 2
    Assert.That(hierarchy.TryLinkChildToParent(10, 2), Is.True);
    Assert.That(hierarchy.GetChildren(1), Is.EquivalentTo(new[] { 11 }));
    Assert.That(hierarchy.GetChildren(2), Is.EquivalentTo(new[] { 10 }));

    // Unlink last child cleans up parent entry
    Assert.That(hierarchy.UnlinkChild(11), Is.True);
    Assert.That(hierarchy.GetChildren(1), Is.Empty);

    // RemoveParent unlinks all its children
    hierarchy.RemoveParent(999); // no-op
    hierarchy.RemoveParent(2);
    Assert.That(hierarchy.TryGetParent(10, out _), Is.False);
    Assert.That(hierarchy.GetChildren(2), Is.Empty);

    hierarchy.TryLinkChildToParent(20, 3);
    hierarchy.Clear();
    Assert.That(hierarchy.TryGetParent(20, out _), Is.False);
  }
}
