using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class EitrTransferBeamPathBuilderTests
{
  [Test]
  public void BuildPath_NullOutput_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() =>
      EitrTransferBeamPathBuilder.BuildPath(Vector3.zero, Vector3.right * 4f, null!));
  }

  [Test]
  public void BuildPath_Unobstructed_StartsAndEndsWithVerticalStems()
  {
    var start = new Vector3(0f, 1f, 0f);
    var end = new Vector3(4f, 1f, 0f);
    var points = new List<Vector3>();

    var count = EitrTransferBeamPathBuilder.BuildPath(start, end, points);

    // 1 start + (DefaultCurveSegments + 1) bezier points + 1 end
    Assert.That(count, Is.EqualTo(EitrTransferBeamPathBuilder.DefaultCurveSegments + 3));
    Assert.That(points.Count, Is.EqualTo(count));
    Assert.That(points[0], Is.EqualTo(start));
    Assert.That(points[1].x, Is.EqualTo(start.x).Within(0.001f));
    Assert.That(points[1].y, Is.EqualTo(start.y + EitrTransferBeamPathBuilder.DefaultVerticalOffset).Within(0.001f));
    Assert.That(points[1].z, Is.EqualTo(start.z).Within(0.001f));

    Assert.That(points[count - 1], Is.EqualTo(end));
    Assert.That(points[count - 2].x, Is.EqualTo(end.x).Within(0.001f));
    Assert.That(points[count - 2].y, Is.EqualTo(end.y + EitrTransferBeamPathBuilder.DefaultVerticalOffset).Within(0.001f));
    Assert.That(points[count - 2].z, Is.EqualTo(end.z).Within(0.001f));
  }

  [Test]
  public void BuildPath_CustomVerticalOffset_AndZeroOffset_RespectBounds()
  {
    var start = new Vector3(0f, 0f, 0f);
    var end = new Vector3(5f, 0f, 0f);
    var points = new List<Vector3>();

    EitrTransferBeamPathBuilder.BuildPath(start, end, points, verticalOffset: 0.75f, curveSegments: 8);
    Assert.That(points[1].y, Is.EqualTo(0.75f).Within(0.001f));
    Assert.That(points[points.Count - 2].y, Is.EqualTo(0.75f).Within(0.001f));

    // Zero offset omits vertical stems
    EitrTransferBeamPathBuilder.BuildPath(start, end, points, verticalOffset: 0f, curveSegments: 8);
    Assert.That(points.Count, Is.EqualTo(9));
    Assert.That(points[0], Is.EqualTo(start));
    Assert.That(points[points.Count - 1], Is.EqualTo(end));

    // NaN and Infinity sanitize to DefaultVerticalOffset
    EitrTransferBeamPathBuilder.BuildPath(start, end, points, verticalOffset: float.NaN);
    Assert.That(points[1].y, Is.EqualTo(EitrTransferBeamPathBuilder.DefaultVerticalOffset).Within(0.001f));

    EitrTransferBeamPathBuilder.BuildPath(start, end, points, verticalOffset: float.PositiveInfinity);
    Assert.That(points[1].y, Is.EqualTo(EitrTransferBeamPathBuilder.DefaultVerticalOffset).Within(0.001f));
  }

  [Test]
  public void BuildPath_WhenDirectArcBlockedByLowWall_SelectsElevatedDetour()
  {
    var start = new Vector3(0f, 0f, 0f);
    var end = new Vector3(6f, 0f, 0f);
    var points = new List<Vector3>();

    // Simulate a wall at x=3 blocking anything below y=1.8
    bool IsBlocked(Vector3 a, Vector3 b)
    {
      if ((a.x <= 3f && b.x >= 3f) || (b.x <= 3f && a.x >= 3f))
      {
        var midY = (a.y + b.y) * 0.5f;
        return midY < 1.8f;
      }
      return false;
    }

    EitrTransferBeamPathBuilder.BuildPath(start, end, points, IsBlocked, verticalOffset: 0.25f);

    // Midpoint of the selected detour must clear the y=1.8 wall
    var midPoint = points[points.Count / 2];
    Assert.That(midPoint.y, Is.GreaterThanOrEqualTo(1.8f));
  }

  [Test]
  public void BuildPath_WhenAllDetoursBlocked_FallsBackToDirectCurveThroughColliders()
  {
    var start = new Vector3(0f, 0f, 0f);
    var end = new Vector3(4f, 0f, 0f);
    var directPoints = new List<Vector3>();
    var fallbackPoints = new List<Vector3>();

    EitrTransferBeamPathBuilder.BuildPath(start, end, directPoints, isSegmentBlocked: null);
    EitrTransferBeamPathBuilder.BuildPath(start, end, fallbackPoints, isSegmentBlocked: (_, _) => true);

    Assert.That(fallbackPoints.Count, Is.EqualTo(directPoints.Count));
    for (var i = 0; i < directPoints.Count; i++)
    {
      Assert.That(fallbackPoints[i].x, Is.EqualTo(directPoints[i].x).Within(0.001f));
      Assert.That(fallbackPoints[i].y, Is.EqualTo(directPoints[i].y).Within(0.001f));
      Assert.That(fallbackPoints[i].z, Is.EqualTo(directPoints[i].z).Within(0.001f));
    }
  }

  [Test]
  public void BuildPath_CoincidentEndpoints_DoesNotThrowAndUsesFallbackLateralAxis()
  {
    var p = new Vector3(2f, 3f, 4f);
    var points = new List<Vector3>();

    var count = EitrTransferBeamPathBuilder.BuildPath(p, p, points, isSegmentBlocked: (_, _) => true);

    Assert.That(count, Is.GreaterThan(2));
    Assert.That(points[0], Is.EqualTo(p));
    Assert.That(points[count - 1], Is.EqualTo(p));
  }

  [Test]
  public void ApplyLightningJitter_KeepsEndpointsAndVerticalStemsAnchored()
  {
    var start = new Vector3(0f, 0f, 0f);
    var end = new Vector3(0f, 5f, 0f); // Vertical chord exercises ComputePerpendicular fallback axis
    var points = new List<Vector3>();
    EitrTransferBeamPathBuilder.BuildPath(start, end, points);

    var origStart = points[0];
    var origLaunch = points[1];
    var origArrival = points[points.Count - 2];
    var origEnd = points[points.Count - 1];
    var origMid = points[points.Count / 2];

    EitrTransferBeamPathBuilder.ApplyLightningJitter(points, 0.2f, new System.Random(42));

    Assert.That(points[0], Is.EqualTo(origStart));
    Assert.That(points[1], Is.EqualTo(origLaunch));
    Assert.That(points[points.Count - 2], Is.EqualTo(origArrival));
    Assert.That(points[points.Count - 1], Is.EqualTo(origEnd));
    Assert.That(Vector3.Distance(points[points.Count / 2], origMid), Is.GreaterThan(0f));
  }

  [Test]
  public void ApplyLightningJitter_HandlesNullAndInvalidInputsSafely()
  {
    var points = new List<Vector3> { Vector3.zero, Vector3.up, Vector3.right };
    var rng = new System.Random(1);

    Assert.DoesNotThrow(() => EitrTransferBeamPathBuilder.ApplyLightningJitter(null!, 0.1f, rng));
    Assert.DoesNotThrow(() => EitrTransferBeamPathBuilder.ApplyLightningJitter(points, 0.1f, null!));
    Assert.DoesNotThrow(() => EitrTransferBeamPathBuilder.ApplyLightningJitter(points, 0f, rng));
    Assert.DoesNotThrow(() => EitrTransferBeamPathBuilder.ApplyLightningJitter(points, float.NaN, rng));
    Assert.DoesNotThrow(() => EitrTransferBeamPathBuilder.ApplyLightningJitter(points, float.PositiveInfinity, rng));
  }
}
