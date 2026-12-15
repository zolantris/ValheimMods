using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailSplineEvaluatorTests
{
  [Test]
  public void ValidateGuidePoles_RejectsFewerThanMinPoles()
  {
    var a = new Vector3(0f, 0f, 0f);
    var b = new Vector3(100f, 0f, 0f);
    var poles = new List<Vector3> { new(50f, 0f, 0f) };

    var valid = RailSplineEvaluator.ValidateGuidePoles(a, b, poles, 2, 120f, out var reason);

    Assert.That(valid, Is.False);
    Assert.That(reason, Does.Contain("At least 2"));
  }

  [Test]
  public void ValidateGuidePoles_AcceptsValidPolesWithinSpacing()
  {
    var a = new Vector3(0f, 0f, 0f);
    var b = new Vector3(150f, 0f, 0f);
    var poles = new List<Vector3> { new(50f, 5f, 0f), new(100f, 10f, 0f) };

    var valid = RailSplineEvaluator.ValidateGuidePoles(a, b, poles, 2, 120f, out var reason);

    Assert.That(valid, Is.True);
    Assert.That(reason, Is.Empty);
  }

  [Test]
  public void ValidateGuidePoles_RejectsExcessivePoleSpacingAndFinalSpan()
  {
    var a = Vector3.zero;
    var b = new Vector3(300f, 0f, 0f);

    var badFirstSpan = new List<Vector3> { new(150f, 0f, 0f), new(200f, 0f, 0f) };
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, badFirstSpan, 2, 100f, out var r1), Is.False);
    Assert.That(r1, Does.Contain("exceeds max spacing"));

    var badFinalSpan = new List<Vector3> { new(50f, 0f, 0f), new(100f, 0f, 0f) };
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, badFinalSpan, 2, 100f, out var r2), Is.False);
    Assert.That(r2, Does.Contain("Final span"));
  }

  [Test]
  public void ValidateGuidePoles_RejectsInvalidCoordinatesAndOverlaps()
  {
    var a = Vector3.zero;
    var b = new Vector3(100f, 0f, 0f);

    Assert.That(RailSplineEvaluator.ValidateGuidePoles(new Vector3(float.NaN, 0f, 0f), b, new List<Vector3>(), 0, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, new List<Vector3>(), -1, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, new List<Vector3>(), 0, 0f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, new List<Vector3> { new(float.PositiveInfinity, 0f, 0f) }, 1, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, new List<Vector3> { Vector3.zero, new(50f, 0f, 0f) }, 2, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, new List<Vector3> { new(50f, 0f, 0f), b }, 2, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, null, 1, 100f, out _), Is.False);
  }

  [Test]
  public void BuildControlPoints_ReversesOrderForReverseDirection()
  {
    var a = new Vector3(0f, 0f, 0f);
    var p1 = new Vector3(10f, 0f, 0f);
    var p2 = new Vector3(20f, 0f, 0f);
    var b = new Vector3(30f, 0f, 0f);

    var fwd = RailSplineEvaluator.BuildControlPoints(a, b, new[] { p1, p2 }, RailTravelDirection.Forward);
    var rev = RailSplineEvaluator.BuildControlPoints(a, b, new[] { p1, p2 }, RailTravelDirection.Reverse);

    Assert.That(fwd, Is.EqualTo(new[] { a, p1, p2, b }));
    Assert.That(rev, Is.EqualTo(new[] { b, p2, p1, a }));

    var noPoles = RailSplineEvaluator.BuildControlPoints(a, b, null, RailTravelDirection.Forward);
    Assert.That(noPoles, Is.EqualTo(new[] { a, b }));
  }

  [Test]
  public void EvaluateAtDistance_KeepsLevelOrientationOnSteepSlopeAndAppliesVerticalOffset()
  {
    var evaluator = new RailSplineEvaluator();
    evaluator.Build(new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(0f, 20f, 20f),
      new Vector3(0f, 40f, 40f)
    }, subdivisionsPerSegment: 1);

    Assert.That(evaluator.TotalLength, Is.EqualTo(Mathf.Sqrt(40f * 40f + 40f * 40f)).Within(0.01f));
    Assert.That(evaluator.Samples.Count, Is.EqualTo(3));

    var mid = evaluator.EvaluateAtDistance(evaluator.TotalLength * 0.5f, verticalOffset: 6f);
    Assert.That(mid.Position.x, Is.EqualTo(0f).Within(0.01f));
    Assert.That(mid.Position.y, Is.EqualTo(26f).Within(0.01f));
    Assert.That(mid.Position.z, Is.EqualTo(20f).Within(0.01f));
    Assert.That(mid.VerticalOffset, Is.EqualTo(6f));
    Assert.That(mid.IsComplete, Is.False);

    // Pitch and Roll must remain 0 (level gondola/monorail orientation: q.x == 0, q.z == 0)
    Assert.That(mid.Rotation.x, Is.EqualTo(0f).Within(0.0001f));
    Assert.That(mid.Rotation.z, Is.EqualTo(0f).Within(0.0001f));
    Assert.That(mid.YawDegrees, Is.EqualTo(0f).Within(0.1f)); // heading +Z
  }

  [Test]
  public void EvaluateAtDistance_HandlesCatmullRomSmoothingAndDegenerateCases()
  {
    var evaluator = new RailSplineEvaluator();

    // Empty
    evaluator.Build(Array.Empty<Vector3>());
    var emptyPose = evaluator.EvaluateAtDistance(10f, verticalOffset: 2f, fallbackYawDegrees: 90f);
    Assert.That(emptyPose.Position.y, Is.EqualTo(2f));
    Assert.That(emptyPose.IsComplete, Is.True);

    // Single point
    evaluator.Build(new[] { new Vector3(5f, 1f, 3f) });
    var singlePose = evaluator.EvaluateAtDistance(0f, verticalOffset: 1f, fallbackYawDegrees: 45f);
    Assert.That(singlePose.Position, Is.EqualTo(new Vector3(5f, 2f, 3f)));
    Assert.That(singlePose.IsComplete, Is.True);

    // Purely vertical segment falls back to fallbackYawDegrees without NaN
    evaluator.Build(new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 10f, 0f) }, subdivisionsPerSegment: 1);
    var verticalPose = evaluator.EvaluateAtDistance(5f, verticalOffset: 0f, fallbackYawDegrees: 135f);
    Assert.That(verticalPose.YawDegrees, Is.EqualTo(135f).Within(0.1f));
    Assert.That(verticalPose.Rotation.x, Is.EqualTo(0f).Within(0.0001f));
    Assert.That(verticalPose.Rotation.z, Is.EqualTo(0f).Within(0.0001f));

    // Curved Catmull-Rom path + NaN distance clamp + end completion
    var curved = new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(20f, 0f, 0f),
      new Vector3(40f, 0f, 20f),
      new Vector3(40f, 0f, 40f)
    };
    var totalLen = RailSplineEvaluator.ComputeTotalLength(curved, 4);
    Assert.That(totalLen, Is.GreaterThan(50f));

    evaluator.Build(curved, 4);
    var nanPose = evaluator.EvaluateAtDistance(float.NaN);
    Assert.That(nanPose.ProgressDistance, Is.EqualTo(0f));

    var endPose = evaluator.EvaluateAtDistance(totalLen + 50f);
    Assert.That(endPose.IsComplete, Is.True);
    Assert.That(endPose.NormalizedProgress, Is.EqualTo(1f).Within(0.001f));
  }

  [Test]
  public void GenerateAutoGuidePoles_ProducesValidSpansWithin100mMaxSpacing()
  {
    var a = new Vector3(0f, 0f, 0f);
    var b = new Vector3(240f, 0f, 0f);

    var poles240 = RailSplineEvaluator.GenerateAutoGuidePoles(a, b, minPoles: 2, maxPoleSpacing: 100f);
    Assert.That(poles240.Count, Is.EqualTo(2)); // 3 spans of 80m each
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, poles240, 2, 100f, out _), Is.True);

    var poles500 = RailSplineEvaluator.GenerateAutoGuidePoles(a, new Vector3(500f, 0f, 0f), minPoles: 2, maxPoleSpacing: 100f);
    Assert.That(poles500.Count, Is.EqualTo(4)); // 5 spans of 100m each
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, new Vector3(500f, 0f, 0f), poles500, 2, 100f, out _), Is.True);

    // Invalid inputs return empty
    Assert.That(RailSplineEvaluator.GenerateAutoGuidePoles(new Vector3(float.NaN, 0f, 0f), b, 2, 100f), Is.Empty);
    Assert.That(RailSplineEvaluator.GenerateAutoGuidePoles(a, b, 2, 0f), Is.Empty);
    Assert.That(RailSplineEvaluator.GenerateAutoGuidePoles(a, b, 2, float.NaN), Is.Empty);
    Assert.That(RailSplineEvaluator.GenerateAutoGuidePoles(a, b, 2, float.PositiveInfinity), Is.Empty);
  }

  [Test]
  public void GenerateAutoGuidePoles_TerrainSampler_PlacesLandPolesOnGroundAndOceanAboveWater()
  {
    var a = new Vector3(0f, 35f, 0f);
    var b = new Vector3(240f, 35f, 0f);
    const float waterLevel = 30f;
    const float clearance = 0.5f;

    // Land from x=0..110 (y=42), ocean from x=110..200 (seabed y=10), land from x=200..240 (y=38)
    float SampleTerrain(float x, float z)
    {
      if (x < 110f) return 42f;
      if (x <= 200f) return 10f;
      return 38f;
    }

    var poles = RailSplineEvaluator.GenerateAutoGuidePoles(
      a, b, minPoles: 2, maxPoleSpacing: 100f, SampleTerrain, waterLevel, clearance);

    Assert.That(poles.Count, Is.EqualTo(2));
    // Pole 0 at x=80 (land) -> y=42
    Assert.That(poles[0].x, Is.EqualTo(80f).Within(0.01f));
    Assert.That(poles[0].y, Is.EqualTo(42f).Within(0.01f));
    // Pole 1 at x=160 (ocean, ground=10 < water=30) -> y=30.5
    Assert.That(poles[1].x, Is.EqualTo(160f).Within(0.01f));
    Assert.That(poles[1].y, Is.EqualTo(waterLevel + clearance).Within(0.01f));
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, poles, 2, 100f, out _), Is.True);
  }

  [Test]
  public void GenerateAutoGuidePoles_SteepSlope_SubdividesToStayWithinMaxSpacing()
  {
    var a = new Vector3(0f, 30f, 0f);
    var b = new Vector3(180f, 30f, 0f);

    // Steep hill peaking at y=110 in the middle stretches 3D span beyond 100m
    float SampleSteepHill(float x, float z) => x >= 50f && x <= 130f ? 110f : 30f;

    var poles = RailSplineEvaluator.GenerateAutoGuidePoles(
      a, b, minPoles: 1, maxPoleSpacing: 100f, SampleSteepHill, waterLevel: 20f);

    Assert.That(poles.Count, Is.GreaterThan(1));
    Assert.That(RailSplineEvaluator.ValidateGuidePoles(a, b, poles, 1, 100f, out var reason), Is.True, reason);
  }

  [Test]
  public void GenerateAutoGuidePoles_TerrainSampler_HandlesNonFiniteSampleAndWaterInputs()
  {
    var a = new Vector3(0f, 10f, 0f);
    var b = new Vector3(120f, 20f, 0f);

    var nanSamplePoles = RailSplineEvaluator.GenerateAutoGuidePoles(
      a, b, minPoles: 1, maxPoleSpacing: 100f, (_, _) => float.NaN, waterLevel: 30f);
    Assert.That(nanSamplePoles.Count, Is.EqualTo(1));
    Assert.That(nanSamplePoles[0].y, Is.EqualTo(15f).Within(0.01f));

    var noWaterPoles = RailSplineEvaluator.GenerateAutoGuidePoles(
      a, b, minPoles: 1, maxPoleSpacing: 100f, (_, _) => 5f, waterLevel: float.NaN, oceanClearance: float.NaN);
    Assert.That(noWaterPoles.Count, Is.EqualTo(1));
    Assert.That(noWaterPoles[0].y, Is.EqualTo(5f).Within(0.01f));
  }
}
