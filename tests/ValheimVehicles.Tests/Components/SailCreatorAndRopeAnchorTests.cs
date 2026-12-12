using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class SailCreatorGeometryTests
{
  [TestCase(3, true)]
  [TestCase(4, true)]
  [TestCase(0, false)]
  [TestCase(2, false)]
  [TestCase(5, false)]
  public void IsValidSailCornerCount_ValidatesOnlyThreeOrFour(int sailSize, bool expected)
  {
    Assert.That(SailCreatorGeometry.IsValidSailCornerCount(sailSize), Is.EqualTo(expected));
  }

  [Test]
  public void IsCornerDistanceExceeded_ChecksSquaredDistanceThreshold()
  {
    var a = new Vector3(0f, 0f, 0f);
    var within = new Vector3(3f, 4f, 0f); // sqrMagnitude = 25
    var beyond = new Vector3(3f, 4.1f, 0f); // sqrMagnitude = 25.81

    Assert.That(SailCreatorGeometry.IsCornerDistanceExceeded(a, within, 25f), Is.False);
    Assert.That(SailCreatorGeometry.IsCornerDistanceExceeded(a, beyond, 25f), Is.True);
  }

  [Test]
  public void CalculateCentroid_HandlesNullEmptyAndValidPoints()
  {
    Assert.That(SailCreatorGeometry.CalculateCentroid(null), Is.EqualTo(Vector3.zero));
    Assert.That(SailCreatorGeometry.CalculateCentroid([]), Is.EqualTo(Vector3.zero));

    var centroid = SailCreatorGeometry.CalculateCentroid(
    [
      new Vector3(0f, 0f, 0f),
      new Vector3(4f, 0f, 0f),
      new Vector3(4f, 6f, 0f),
      new Vector3(0f, 6f, 0f)
    ]);

    Assert.That(centroid.x, Is.EqualTo(2f).Within(1e-5f));
    Assert.That(centroid.y, Is.EqualTo(3f).Within(1e-5f));
    Assert.That(centroid.z, Is.EqualTo(0f).Within(1e-5f));
  }

  [Test]
  public void OrderCorners_ReturnsEmpty_ForInvalidCountsOrDegenerateGeometry()
  {
    Assert.That(SailCreatorGeometry.OrderCorners(null, Vector3.zero), Is.Empty);
    Assert.That(SailCreatorGeometry.OrderCorners([Vector3.zero, Vector3.right], Vector3.zero), Is.Empty);
    Assert.That(
      SailCreatorGeometry.OrderCorners(
        [Vector3.zero, Vector3.right, Vector3.up, Vector3.forward, Vector3.one],
        Vector3.zero),
      Is.Empty);

    // Collinear 3 points
    var collinear = new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(2f, 0f, 0f)
    };
    Assert.That(SailCreatorGeometry.OrderCorners(collinear, new Vector3(1f, 0f, 0f)), Is.Empty);
  }

  [Test]
  public void OrderCorners_Triangle_IsClickOrderInvariant()
  {
    var bl = new Vector3(-2f, 0f, 0f);
    var br = new Vector3(2f, 0f, 0f);
    var top = new Vector3(0f, 4f, 0f);

    var permutations = new[]
    {
      new[] { bl, br, top },
      new[] { bl, top, br },
      new[] { br, bl, top },
      new[] { br, top, bl },
      new[] { top, bl, br },
      new[] { top, br, bl }
    };

    foreach (var perm in permutations)
    {
      var center = SailCreatorGeometry.CalculateCentroid(perm);
      var ordered = SailCreatorGeometry.OrderCorners(perm, center);

      Assert.That(ordered.Count, Is.EqualTo(3));
      Assert.That(ordered[0], Is.EqualTo(bl));
      Assert.That(ordered[1], Is.EqualTo(br));
      Assert.That(ordered[2], Is.EqualTo(top));
    }
  }

  [Test]
  public void OrderCorners_Quad_ReturnsCanonicalTrBrBlTl_AcrossPermutations()
  {
    var tr = new Vector3(2f, 4f, 0f);
    var br = new Vector3(2f, 0f, 0f);
    var bl = new Vector3(-2f, 0f, 0f);
    var tl = new Vector3(-2f, 4f, 0f);

    var permutations = new[]
    {
      new[] { tr, br, bl, tl },
      new[] { tl, bl, br, tr },
      new[] { bl, tr, tl, br },
      new[] { br, tl, tr, bl }
    };

    foreach (var perm in permutations)
    {
      var center = SailCreatorGeometry.CalculateCentroid(perm);
      var ordered = SailCreatorGeometry.OrderCorners(perm, center);

      Assert.That(ordered.Count, Is.EqualTo(4));
      Assert.That(ordered[0], Is.EqualTo(tr));
      Assert.That(ordered[1], Is.EqualTo(br));
      Assert.That(ordered[2], Is.EqualTo(bl));
      Assert.That(ordered[3], Is.EqualTo(tl));
    }
  }

  [Test]
  public void TryBuildStablePlaneBasis_HandlesHorizontalPlaneFallbackToForward()
  {
    // Points lie in the XZ plane, so normal is parallel to Vector3.up
    var horizontalPoints = new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(4f, 0f, 0f),
      new Vector3(0f, 0f, 4f)
    };

    var ok = SailCreatorGeometry.TryBuildStablePlaneBasis(
      horizontalPoints,
      Vector3.forward,
      Vector3.right,
      Vector3.up,
      out var right,
      out var up);

    Assert.That(ok, Is.True);
    Assert.That(up.magnitude, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(right.magnitude, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(Vector3.Dot(up, right), Is.EqualTo(0f).Within(1e-5f));
  }

  [Test]
  public void TryBuildStablePlaneBasis_ReturnsFalse_WhenLessThanThreePointsOrZeroReferenceAxes()
  {
    Assert.That(
      SailCreatorGeometry.TryBuildStablePlaneBasis(
        null, Vector3.forward, Vector3.right, Vector3.up, out _, out _),
      Is.False);

    Assert.That(
      SailCreatorGeometry.TryBuildStablePlaneBasis(
        [Vector3.zero, Vector3.right], Vector3.forward, Vector3.right, Vector3.up, out _, out _),
      Is.False);

    // Reference up and forward both parallel to plane normal (0, 0, 1) -> projection collapses
    var xyPoints = new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(2f, 0f, 0f),
      new Vector3(0f, 2f, 0f)
    };

    Assert.That(
      SailCreatorGeometry.TryBuildStablePlaneBasis(
        xyPoints,
        Vector3.forward,
        Vector3.right,
        Vector3.forward,
        out _,
        out _),
      Is.False);
  }

  [Test]
  public void OrientNormalDeterministically_FlipsNegativeDominantAxis()
  {
    var negativeForward = SailCreatorGeometry.OrientNormalDeterministically(
      new Vector3(0f, 0f, -1f),
      Vector3.forward,
      Vector3.right,
      Vector3.up);
    Assert.That(negativeForward, Is.EqualTo(Vector3.forward));

    var positiveRight = SailCreatorGeometry.OrientNormalDeterministically(
      new Vector3(1f, 0f, 0f),
      Vector3.forward,
      Vector3.right,
      Vector3.up);
    Assert.That(positiveRight, Is.EqualTo(Vector3.right));
  }
}

[TestFixture]
public class RopeAnchorCoreTests
{
  [Test]
  public void RopeAttachmentTarget_EqualityAndHashCode_RegressionForZeroIndexCollisions()
  {
    var a1 = new RopeAttachmentTarget(100, 0);
    var a2 = new RopeAttachmentTarget(100, 0);
    var b = new RopeAttachmentTarget(200, 0);
    var c = new RopeAttachmentTarget(100, 1);

    Assert.That(a1 == a2, Is.True);
    Assert.That(a1 != a2, Is.False);
    Assert.That(a1 != b, Is.True);
    Assert.That(a1 != c, Is.True);
    Assert.That(a1.Equals(a2), Is.True);
    Assert.That(a1.Equals((object)a2), Is.True);
    Assert.That(a1.Equals("not a target"), Is.False);
    Assert.That(a1.Equals(null), Is.False);

    Assert.That(a1.GetHashCode(), Is.EqualTo(a2.GetHashCode()));
    // Regression: old `Id << 1 & Index` returned 0 for every target with Index == 0.
    Assert.That(a1.GetHashCode(), Is.Not.EqualTo(b.GetHashCode()));
    Assert.That(a1.GetHashCode(), Is.Not.EqualTo(c.GetHashCode()));
  }

  [Test]
  public void IsDockAnchorName_MatchesDockAttachpointPrefix()
  {
    Assert.That(RopeAnchorCore.IsDockAnchorName(null), Is.False);
    Assert.That(RopeAnchorCore.IsDockAnchorName(""), Is.False);
    Assert.That(RopeAnchorCore.IsDockAnchorName("Karve(Clone)"), Is.False);
    Assert.That(RopeAnchorCore.IsDockAnchorName($"{PrefabNames.DockAttachpoint}(Clone)"), Is.True);
  }

  [Test]
  public void ComputeMaxRopeDistance_RespectsDockVerticalHeight()
  {
    Assert.That(RopeAnchorCore.ComputeMaxRopeDistance(false, 120f), Is.EqualTo(64f));
    Assert.That(RopeAnchorCore.ComputeMaxRopeDistance(true, 32f), Is.EqualTo(64f));
    Assert.That(RopeAnchorCore.ComputeMaxRopeDistance(true, 120f), Is.EqualTo(120f));
  }

  [Test]
  public void ShouldBreakRope_ChecksMaxDistanceAndSlackAllowance()
  {
    Assert.That(RopeAnchorCore.ShouldBreakRope(10f, 64f, 10f), Is.False);
    Assert.That(RopeAnchorCore.ShouldBreakRope(18f, 64f, 10f), Is.False);
    Assert.That(RopeAnchorCore.ShouldBreakRope(18.1f, 64f, 10f), Is.True);
    Assert.That(RopeAnchorCore.ShouldBreakRope(64.1f, 64f, 60f), Is.True);
  }

  [Test]
  public void ComputeSpringMaxDistance_ColliderSize_AndRopeObjectName()
  {
    Assert.That(RopeAnchorCore.ComputeSpringMaxDistance(12f), Is.EqualTo(14f));
    Assert.That(RopeAnchorCore.GetRopeColliderSize(true), Is.EqualTo(0.1f));
    Assert.That(RopeAnchorCore.GetRopeColliderSize(false), Is.EqualTo(0.3f));
    Assert.That(RopeAnchorCore.GetRopeObjectName(true), Is.EqualTo("valheim_vehicles_dock_rope"));
    Assert.That(RopeAnchorCore.GetRopeObjectName(false), Is.EqualTo("valheim_vehicles_rope"));
  }

  [Test]
  public void AttachmentPointLookups_ResolveKnownAndRejectUnknownOrOutOfRange()
  {
    Assert.That(RopeAnchorCore.TryGetAttachmentPointPath(null, 0, out _), Is.False);
    Assert.That(RopeAnchorCore.TryGetAttachmentPointPath("", 0, out _), Is.False);
    Assert.That(RopeAnchorCore.TryGetAttachmentPointPath("UnknownPrefab", 0, out _), Is.False);
    Assert.That(RopeAnchorCore.TryGetAttachmentPointPath("Karve(Clone)", 99, out _), Is.False);

    Assert.That(RopeAnchorCore.TryGetAttachmentPointPath("Karve(Clone)", 0, out var karvePath), Is.True);
    Assert.That(karvePath, Is.EqualTo("ship/ropes/mastrope"));

    Assert.That(RopeAnchorCore.TryGetAttachmentPointPaths(null, out _), Is.False);
    Assert.That(RopeAnchorCore.TryGetAttachmentPointPaths("VikingShip(Clone)", out var paths), Is.True);
    Assert.That(paths, Is.Not.Null);
    Assert.That(paths!.Length, Is.EqualTo(8));
  }

  [Test]
  public void FindClosestAttachmentIndex_SelectsClosestWithinLinearMaxDistance_Regression()
  {
    Assert.That(RopeAnchorCore.FindClosestAttachmentIndex(Vector3.zero, null, 64f), Is.EqualTo(0));
    Assert.That(RopeAnchorCore.FindClosestAttachmentIndex(Vector3.zero, [], 64f), Is.EqualTo(0));
    Assert.That(RopeAnchorCore.FindClosestAttachmentIndex(Vector3.zero, [Vector3.one], 0f), Is.EqualTo(0));

    // Regression: point at index 2 is 15m away (sqrMagnitude = 225 > 64).
    // Previously `d < m_maxRopeDistance` compared sqrMagnitude against linear 64f and rejected it.
    var positions = new Vector3?[]
    {
      new Vector3(40f, 0f, 0f),
      null,
      new Vector3(15f, 0f, 0f),
      new Vector3(30f, 0f, 0f)
    };

    var closest = RopeAnchorCore.FindClosestAttachmentIndex(Vector3.zero, positions, 64f);
    Assert.That(closest, Is.EqualTo(2));

    // All points beyond maxRopeDistance -> falls back to 0
    var tooFar = new Vector3?[]
    {
      new Vector3(100f, 0f, 0f),
      new Vector3(80f, 0f, 0f)
    };
    Assert.That(RopeAnchorCore.FindClosestAttachmentIndex(Vector3.zero, tooFar, 64f), Is.EqualTo(0));
  }

  [Test]
  public void ValidateDockConnection_EnforcesVehicleToLandDockRules()
  {
    // Non-dock ropes always allowed
    Assert.That(RopeAnchorCore.ValidateDockConnection(false, false, true, true, out var err), Is.True);
    Assert.That(err, Is.Null);

    // Dock: two vehicles rejected
    Assert.That(RopeAnchorCore.ValidateDockConnection(true, true, true, true, out err), Is.False);
    Assert.That(err, Is.EqualTo(RopeAnchorCore.DockRequiresVehicleAndLandMessage));

    // Dock: two land anchors rejected
    Assert.That(RopeAnchorCore.ValidateDockConnection(true, true, false, false, out err), Is.False);
    Assert.That(err, Is.EqualTo(RopeAnchorCore.DockRequiresVehicleAndLandMessage));

    // Dock: local on vehicle, target on land is NOT a dock -> rejected
    Assert.That(RopeAnchorCore.ValidateDockConnection(true, false, true, false, out err), Is.False);
    Assert.That(err, Is.EqualTo(RopeAnchorCore.DockRequiresOtherDockMessage));

    // Dock: local on land is NOT a dock, target on vehicle IS a dock -> rejected
    Assert.That(RopeAnchorCore.ValidateDockConnection(false, true, false, true, out err), Is.False);
    Assert.That(err, Is.EqualTo(RopeAnchorCore.DockRequiresOtherDockMessage));

    // Dock: valid vehicle-to-land dock connection (both directions)
    Assert.That(RopeAnchorCore.ValidateDockConnection(true, true, true, false, out err), Is.True);
    Assert.That(err, Is.Null);
    Assert.That(RopeAnchorCore.ValidateDockConnection(true, true, false, true, out err), Is.True);
    Assert.That(err, Is.Null);
  }

  [Test]
  public void ShouldUseLocalSpaceRope_MatchesParentAndRigidbodyRules()
  {
    Assert.That(RopeAnchorCore.ShouldUseLocalSpaceRope(false, true, false), Is.True);
    Assert.That(RopeAnchorCore.ShouldUseLocalSpaceRope(false, false, false), Is.False);
    Assert.That(RopeAnchorCore.ShouldUseLocalSpaceRope(true, true, false), Is.False);
    Assert.That(RopeAnchorCore.ShouldUseLocalSpaceRope(true, false, true), Is.True);
  }

  [Test]
  public void ReconcileRopeTargets_ComputesRemovalsAndAdditions()
  {
    var t1 = new RopeAttachmentTarget(1, 0);
    var t2 = new RopeAttachmentTarget(2, 0);
    var t3 = new RopeAttachmentTarget(3, 1);

    var existing = new List<RopeAttachmentTarget> { t1, t2 };
    var desired = new List<RopeAttachmentTarget> { t2, t3 };

    RopeAnchorCore.ReconcileRopeTargets(existing, desired, out var toRemove, out var toAdd);

    Assert.That(toRemove, Is.EqualTo(new[] { 0 }));
    Assert.That(toAdd, Is.EqualTo(new[] { t3 }));

    // Also test passing a HashSet directly
    var desiredSet = new HashSet<RopeAttachmentTarget> { t1, t2 };
    RopeAnchorCore.ReconcileRopeTargets(existing, desiredSet, out toRemove, out toAdd);
    Assert.That(toRemove, Is.Empty);
    Assert.That(toAdd, Is.Empty);
  }
}
