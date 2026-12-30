using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
public class DockTieOffRopeCoreTests
{
  private static CleatWrapPoints CreateSampleCleat(Vector3 origin)
  {
    return new CleatWrapPoints(
      left: origin + new Vector3(-0.17f, 0.21f, 0f),
      right: origin + new Vector3(0.17f, 0.21f, 0f),
      front: origin + new Vector3(0f, 0.21f, 0.146f),
      back: origin + new Vector3(0f, 0.21f, -0.146f));
  }

  [Test]
  public void SelectExitAndOpposite_PicksFrontOrBackClosestToTarget_AndHandlesInvalidInputs()
  {
    var cleat = CreateSampleCleat(Vector3.zero);
    Assert.That(cleat.IsValid, Is.True);

    // Target in front (+Z) picks wrap_point_front
    Assert.That(DockTieOffRopeCore.SelectExitAndOpposite(cleat, new Vector3(0f, 0f, 5f), out var exitFront, out var oppFront), Is.True);
    Assert.That(exitFront, Is.EqualTo(cleat.Front));
    Assert.That(oppFront, Is.EqualTo(cleat.Back));

    // Target behind (-Z) picks wrap_point_back
    Assert.That(DockTieOffRopeCore.SelectExitAndOpposite(cleat, new Vector3(0f, 0f, -5f), out var exitBack, out var oppBack), Is.True);
    Assert.That(exitBack, Is.EqualTo(cleat.Back));
    Assert.That(oppBack, Is.EqualTo(cleat.Front));

    // Non-finite target falls back deterministically to front/back
    Assert.That(DockTieOffRopeCore.SelectExitAndOpposite(cleat, new Vector3(float.NaN, 0f, 0f), out var exitNan, out var oppNan), Is.True);
    Assert.That(exitNan, Is.EqualTo(cleat.Front));
    Assert.That(oppNan, Is.EqualTo(cleat.Back));

    // Invalid cleat returns false
    var invalidCleat = new CleatWrapPoints(new Vector3(float.NaN, 0f, 0f), Vector3.right, Vector3.forward, Vector3.back);
    Assert.That(invalidCleat.IsValid, Is.False);
    Assert.That(DockTieOffRopeCore.SelectExitAndOpposite(invalidCleat, Vector3.forward, out _, out _), Is.False);
  }

  [Test]
  public void BuildHaulRopePoints_WrapsAroundLeftOppositeRightAndExitsThroughFacingPoint()
  {
    var cleat = CreateSampleCleat(new Vector3(2f, 1f, 3f));
    var buffer = new Vector3[DockTieOffRopeCore.HaulWrapVertexCount];

    // Target on +Z side -> exits through Front
    var frontTarget = new Vector3(2f, 1.5f, 8f);
    var count = DockTieOffRopeCore.BuildHaulRopePoints(cleat, true, Vector3.zero, frontTarget, buffer);
    Assert.That(count, Is.EqualTo(6));
    Assert.That(buffer[0], Is.EqualTo(cleat.Front));
    Assert.That(buffer[1], Is.EqualTo(cleat.Left));
    Assert.That(buffer[2], Is.EqualTo(cleat.Back));
    Assert.That(buffer[3], Is.EqualTo(cleat.Right));
    Assert.That(buffer[4], Is.EqualTo(cleat.Front));
    Assert.That(buffer[5], Is.EqualTo(frontTarget));

    // Target on -Z side -> exits through Back
    var backTarget = new Vector3(2f, 1.5f, -4f);
    count = DockTieOffRopeCore.BuildHaulRopePoints(cleat, true, Vector3.zero, backTarget, buffer);
    Assert.That(count, Is.EqualTo(6));
    Assert.That(buffer[0], Is.EqualTo(cleat.Back));
    Assert.That(buffer[1], Is.EqualTo(cleat.Left));
    Assert.That(buffer[2], Is.EqualTo(cleat.Front));
    Assert.That(buffer[3], Is.EqualTo(cleat.Right));
    Assert.That(buffer[4], Is.EqualTo(cleat.Back));
    Assert.That(buffer[5], Is.EqualTo(backTarget));

    // Without wrap points -> falls back to 2-point direct line
    var fallbackAnchor = new Vector3(1f, 2f, 3f);
    count = DockTieOffRopeCore.BuildHaulRopePoints(default, false, fallbackAnchor, frontTarget, buffer);
    Assert.That(count, Is.EqualTo(2));
    Assert.That(buffer[0], Is.EqualTo(fallbackAnchor));
    Assert.That(buffer[1], Is.EqualTo(frontTarget));

    // Guard rails: null/undersized buffer or non-finite inputs
    Assert.That(DockTieOffRopeCore.BuildHaulRopePoints(cleat, true, fallbackAnchor, frontTarget, null!), Is.EqualTo(0));
    Assert.That(DockTieOffRopeCore.BuildHaulRopePoints(cleat, true, fallbackAnchor, frontTarget, new Vector3[1]), Is.EqualTo(0));
    Assert.That(DockTieOffRopeCore.BuildHaulRopePoints(default, false, new Vector3(float.NaN, 0f, 0f), frontTarget, buffer), Is.EqualTo(0));
    Assert.That(DockTieOffRopeCore.BuildHaulRopePoints(cleat, true, fallbackAnchor, new Vector3(float.PositiveInfinity, 0f, 0f), buffer), Is.EqualTo(0));
  }

  [Test]
  public void BuildDockTetherPoints_SupportsDualCleatSingleCleatAndFallbackSpans()
  {
    var startCleat = CreateSampleCleat(new Vector3(0f, 2f, 0f));
    var endCleat = CreateSampleCleat(new Vector3(0f, 2f, 10f));
    var buffer = new Vector3[24];

    // Dual-cleat: start exits Front (+Z), end exits Back (-Z), sagged midpoint dips below 2.21
    var dualCount = DockTieOffRopeCore.BuildDockTetherPoints(
      startCleat, true, Vector3.zero,
      endCleat, true, Vector3.zero,
      spanSegments: 4,
      buffer);
    Assert.That(dualCount, Is.EqualTo(4 + 5 + 4));
    Assert.That(buffer[0], Is.EqualTo(startCleat.Front));
    Assert.That(buffer[1], Is.EqualTo(startCleat.Left));
    Assert.That(buffer[2], Is.EqualTo(startCleat.Back));
    Assert.That(buffer[3], Is.EqualTo(startCleat.Right));
    Assert.That(buffer[4], Is.EqualTo(startCleat.Front));
    Assert.That(buffer[6].y, Is.LessThan(startCleat.Front.y));
    Assert.That(buffer[8], Is.EqualTo(endCleat.Back));
    Assert.That(buffer[9], Is.EqualTo(endCleat.Left));
    Assert.That(buffer[10], Is.EqualTo(endCleat.Front));
    Assert.That(buffer[11], Is.EqualTo(endCleat.Right));
    Assert.That(buffer[12], Is.EqualTo(endCleat.Back));

    // Single-cleat (vehicle cleat to station post)
    var stationPost = new Vector3(0f, 3f, -6f);
    var singleCount = DockTieOffRopeCore.BuildDockTetherPoints(
      startCleat, true, Vector3.zero,
      default, false, stationPost,
      spanSegments: 4,
      buffer);
    Assert.That(singleCount, Is.EqualTo(4 + 5));
    Assert.That(buffer[0], Is.EqualTo(startCleat.Back));
    Assert.That(buffer[4], Is.EqualTo(startCleat.Back));
    Assert.That(buffer[8], Is.EqualTo(stationPost));

    // Fallback (no cleats on either side)
    var plainCount = DockTieOffRopeCore.BuildDockTetherPoints(
      default, false, new Vector3(0f, 1f, 0f),
      default, false, new Vector3(0f, 1f, 5f),
      spanSegments: 4,
      buffer);
    Assert.That(plainCount, Is.EqualTo(5));

    // Guard rails
    Assert.That(DockTieOffRopeCore.BuildDockTetherPoints(startCleat, true, Vector3.zero, endCleat, true, Vector3.zero, 0, buffer), Is.EqualTo(0));
    Assert.That(DockTieOffRopeCore.BuildDockTetherPoints(startCleat, true, Vector3.zero, endCleat, true, Vector3.zero, 4, new Vector3[3]), Is.EqualTo(0));
    Assert.That(DockTieOffRopeCore.BuildDockTetherPoints(default, false, new Vector3(float.NaN, 0f, 0f), default, false, Vector3.zero, 4, buffer), Is.EqualTo(0));
  }

  [Test]
  public void IsRayNearSegment_DetectsAimAtHaulingRope_AndHandlesEdgeCases()
  {
    var segStart = new Vector3(0f, 1f, 0f);
    var segEnd = new Vector3(0f, 1f, 6f);

    // Ray crossing near midpoint of rope segment hits
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      new Vector3(2f, 1.1f, 3f), new Vector3(-1f, 0f, 0f), segStart, segEnd, 10f, 0.35f), Is.True);

    // Ray pointing away from rope misses
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      new Vector3(2f, 1.1f, 3f), new Vector3(1f, 0f, 0f), segStart, segEnd, 10f, 0.35f), Is.False);

    // Ray passing too far above rope misses
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      new Vector3(2f, 3f, 3f), new Vector3(-1f, 0f, 0f), segStart, segEnd, 10f, 0.35f), Is.False);

    // Ray parallel to rope segment within radius hits
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      new Vector3(0.1f, 1f, -1f), Vector3.forward, segStart, segEnd, 10f, 0.35f), Is.True);

    // Degenerate point segment within radius hits
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      new Vector3(0f, 1f, -2f), Vector3.forward, segStart, segStart, 10f, 0.35f), Is.True);

    // Invalid inputs return false
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      new Vector3(float.NaN, 0f, 0f), Vector3.forward, segStart, segEnd, 10f, 0.35f), Is.False);
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      Vector3.zero, Vector3.zero, segStart, segEnd, 10f, 0.35f), Is.False);
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      Vector3.zero, Vector3.forward, segStart, segEnd, 0f, 0.35f), Is.False);
    Assert.That(DockTieOffRopeCore.IsRayNearSegment(
      Vector3.zero, Vector3.forward, segStart, segEnd, 10f, 0f), Is.False);
  }
}
