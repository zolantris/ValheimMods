using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailSplineEvaluatorTests
{
  [Test]
  public void ValidatePylonTowers_RejectsFewerThanMinPoles()
  {
    var a = new Vector3(0f, 0f, 0f);
    var b = new Vector3(100f, 0f, 0f);
    var poles = new List<Vector3> { new(50f, 0f, 0f) };

    var valid = RailSplineEvaluator.ValidatePylonTowers(a, b, poles, 2, 120f, out var reason);

    Assert.That(valid, Is.False);
    Assert.That(reason, Does.Contain("At least 2"));
  }

  [Test]
  public void ValidatePylonTowers_AcceptsValidPolesWithinSpacing()
  {
    var a = new Vector3(0f, 0f, 0f);
    var b = new Vector3(150f, 0f, 0f);
    var poles = new List<Vector3> { new(50f, 5f, 0f), new(100f, 10f, 0f) };

    var valid = RailSplineEvaluator.ValidatePylonTowers(a, b, poles, 2, 120f, out var reason);

    Assert.That(valid, Is.True);
    Assert.That(reason, Is.Empty);
  }

  [Test]
  public void ValidatePylonTowers_RejectsExcessivePoleSpacingAndFinalSpan()
  {
    var a = Vector3.zero;
    var b = new Vector3(300f, 0f, 0f);

    var badFirstSpan = new List<Vector3> { new(150f, 0f, 0f), new(200f, 0f, 0f) };
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, badFirstSpan, 2, 100f, out var r1), Is.False);
    Assert.That(r1, Does.Contain("exceeds max spacing"));

    var badFinalSpan = new List<Vector3> { new(50f, 0f, 0f), new(100f, 0f, 0f) };
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, badFinalSpan, 2, 100f, out var r2), Is.False);
    Assert.That(r2, Does.Contain("Final span"));
  }

  [Test]
  public void ValidatePylonTowers_RejectsInvalidCoordinatesAndOverlaps()
  {
    var a = Vector3.zero;
    var b = new Vector3(100f, 0f, 0f);

    Assert.That(RailSplineEvaluator.ValidatePylonTowers(new Vector3(float.NaN, 0f, 0f), b, new List<Vector3>(), 0, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, new List<Vector3>(), -1, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, new List<Vector3>(), 0, 0f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, new List<Vector3> { new(float.PositiveInfinity, 0f, 0f) }, 1, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, new List<Vector3> { Vector3.zero, new(50f, 0f, 0f) }, 2, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, new List<Vector3> { new(50f, 0f, 0f), b }, 2, 100f, out _), Is.False);
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, null, 1, 100f, out _), Is.False);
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
  public void EvaluateAtDistance_ClampsPitchOnSteepSlopeAndAppliesVerticalOffset()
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

    Assert.That(mid.PitchDegrees, Is.EqualTo(-15f).Within(0.0001f));
    var up = mid.Rotation * Vector3.up;
    Assert.That(up.y, Is.EqualTo(Mathf.Cos(15f * Mathf.Deg2Rad)).Within(0.0001f));
    Assert.That(up.z, Is.EqualTo(-Mathf.Sin(15f * Mathf.Deg2Rad)).Within(0.0001f));
    Assert.That(mid.Rotation.z, Is.EqualTo(0f).Within(0.0001f));
    Assert.That(mid.YawDegrees, Is.EqualTo(0f).Within(0.1f)); // heading +Z
  }

  [Test]
  public void EvaluateAtDistance_RisingSplineFacesUpward()
  {
    var evaluator = new RailSplineEvaluator();
    evaluator.Build(new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(0f, 10f, 100f)
    }, subdivisionsPerSegment: 1);

    var pose = evaluator.EvaluateAtDistance(evaluator.TotalLength * 0.5f);
    var forward = pose.Rotation * Vector3.forward;

    Assert.That(pose.PitchDegrees, Is.LessThan(0f));
    Assert.That(forward.y, Is.GreaterThan(0f));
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
  public void GenerateAutoPylonTowers_ProducesValidSpansWithin100mMaxSpacing()
  {
    var a = new Vector3(0f, 0f, 0f);
    var b = new Vector3(240f, 0f, 0f);

    var poles240 = RailSplineEvaluator.GenerateAutoPylonTowers(a, b, minPoles: 2, maxPoleSpacing: 100f);
    Assert.That(poles240.Count, Is.EqualTo(2)); // 3 spans of 80m each
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, poles240, 2, 100f, out _), Is.True);

    var poles500 = RailSplineEvaluator.GenerateAutoPylonTowers(a, new Vector3(500f, 0f, 0f), minPoles: 2, maxPoleSpacing: 100f);
    Assert.That(poles500.Count, Is.EqualTo(4)); // 5 spans of 100m each
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, new Vector3(500f, 0f, 0f), poles500, 2, 100f, out _), Is.True);

    // Invalid inputs return empty
    Assert.That(RailSplineEvaluator.GenerateAutoPylonTowers(new Vector3(float.NaN, 0f, 0f), b, 2, 100f), Is.Empty);
    Assert.That(RailSplineEvaluator.GenerateAutoPylonTowers(a, b, 2, 0f), Is.Empty);
    Assert.That(RailSplineEvaluator.GenerateAutoPylonTowers(a, b, 2, float.NaN), Is.Empty);
    Assert.That(RailSplineEvaluator.GenerateAutoPylonTowers(a, b, 2, float.PositiveInfinity), Is.Empty);
  }

  [Test]
  public void GenerateAutoPylonTowers_TerrainSampler_RaisesSupportsToBridgeLandAndOcean()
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

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      a, b, minPoles: 2, maxPoleSpacing: 100f, SampleTerrain, waterLevel, clearance);

    Assert.That(poles.Count, Is.GreaterThanOrEqualTo(2));
    Assert.That(poles.All(p => p.y >= SampleTerrain(p.x, p.z)), Is.True);
    Assert.That(poles.All(p => p.y >= waterLevel + clearance), Is.True);
    var route = new RailSplineEvaluator();
    route.Build(RailSplineEvaluator.BuildControlPoints(a, b, poles, RailTravelDirection.Forward), 16);
    foreach (var sample in route.Samples)
    {
      if (sample.x >= 1f && sample.x < 110f) Assert.That(sample.y, Is.GreaterThanOrEqualTo(41.999f));
      if (sample.x >= 200f && sample.x <= 239f) Assert.That(sample.y, Is.GreaterThanOrEqualTo(37.999f));
      Assert.That(sample.y, Is.GreaterThanOrEqualTo(waterLevel + clearance));
    }
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, poles, 2, 100f, out _), Is.True);
  }

  [Test]
  public void GenerateAutoPylonTowers_SteepSlope_SubdividesToStayWithinMaxSpacing()
  {
    var a = new Vector3(0f, 30f, 0f);
    var b = new Vector3(180f, 30f, 0f);

    // Steep hill peaking at y=110 in the middle stretches 3D span beyond 100m
    float SampleSteepHill(float x, float z) => x >= 50f && x <= 130f ? 110f : 30f;

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      a, b, minPoles: 1, maxPoleSpacing: 100f, SampleSteepHill, waterLevel: 20f);

    Assert.That(poles.Count, Is.GreaterThan(1));
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, poles, 1, 100f, out var reason), Is.True, reason);
  }

  [Test]
  public void GenerateAutoPylonTowers_WithObstacle_AddsElevatedCrest()
  {
    var a = new Vector3(0f, 10f, 0f);
    var b = new Vector3(100f, 10f, 0f);
    var obstacles = new[]
    {
      new RailObstacleSnapshot
      {
        Bounds = new Bounds(new Vector3(50f, 15f, 0f), new Vector3(10f, 10f, 1000f))
      }
    };

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      a,
      b,
      minPoles: 1,
      maxPoleSpacing: 40f,
      (_, _) => 10f,
      waterLevel: float.NaN,
      oceanClearance: 0.5f,
      obstacles,
      obstacleClearance: 2f);

    AssertRouteClears(a, b, poles, obstacles[0].Bounds, new Vector3(4f, 2f, 4f));
    Assert.That(poles.Max(p => p.y), Is.GreaterThanOrEqualTo(22f));
  }

  [Test]
  public void GenerateAutoPylonTowers_ObstacleRampDoesNotExtendPastStations()
  {
    var a = new Vector3(0f, 10f, 0f);
    var b = new Vector3(100f, 10f, 0f);
    var obstacles = new[]
    {
      new RailObstacleSnapshot
      {
        Bounds = new Bounds(new Vector3(10f, 25f, 0f), new Vector3(10f, 30f, 10f))
      }
    };

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      a,
      b,
      minPoles: 1,
      maxPoleSpacing: 40f,
      (_, _) => 10f,
      waterLevel: float.NaN,
      oceanClearance: 0.5f,
      obstacles,
      obstacleClearance: 2f,
      maxSlope: 0.25f);

    Assert.That(poles.Count, Is.GreaterThan(0));
    Assert.That(poles.TrueForAll(p => p.x >= -0.01f && p.x <= 100.01f), Is.True);
  }

  [Test]
  public void GenerateAutoPylonTowers_RaisedSupportsDoNotStackAtObstacleCenter()
  {
    var a = new Vector3(0f, 10f, 0f);
    var b = new Vector3(100f, 10f, 0f);
    var obstacles = new[]
    {
      new RailObstacleSnapshot
      {
        Bounds = new Bounds(new Vector3(50f, 25f, 0f), new Vector3(10f, 30f, 10f))
      }
    };

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      a,
      b,
      minPoles: 1,
      maxPoleSpacing: 40f,
      (_, _) => 10f,
      waterLevel: float.NaN,
      oceanClearance: 0.5f,
      obstacles,
      obstacleClearance: 2f,
      maxSlope: 0.267949192f);

    AssertRouteClears(a, b, poles, obstacles[0].Bounds, new Vector3(4f, 2f, 4f));
    var previousX = a.x;
    foreach (var pole in poles)
    {
      Assert.That(pole.x, Is.GreaterThan(previousX + 0.01f));
      previousX = pole.x;
    }
    Assert.That(poles.Count, Is.LessThanOrEqualTo(5), "The obstacle must not stamp a cluster of ramp supports.");
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(a, b, poles, 1, 40f, out var error), Is.True, error);
  }

  [Test]
  public void GeneratedRailRoute_WithOneMinimumPylon_DoesNotIntersectSceneTerrain(
    [NUnit.Framework.Range(15, 120)] int pylonSpacing)
  {
    var stationA = new Vector3(-69f, 0f, 0f);
    var stationB = new Vector3(0f, 17.4f, 0f);
    var vehiclePosition = new Vector3(-69f, 2f, -3f);
    var vehicleSize = new Vector3(4f, 2f, 8f);
    var spire = new Bounds(new Vector3(-28f, 10f, 0f), new Vector3(8f, 20f, 10f));
    var ridge = new Bounds(new Vector3(0f, 7f, 0f), new Vector3(42f, 14f, 45f));

    float SampleTerrain(float x, float z)
    {
      if (x >= -21f && x <= 21f) return ridge.max.y;
      return x >= -85f && x <= -35f ? 2f : -10f;
    }

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      stationA,
      stationB,
      minPoles: 1,
      maxPoleSpacing: pylonSpacing,
      SampleTerrain,
      waterLevel: 0f,
      oceanClearance: 0.5f,
      obstacles: new[]
      {
        new RailObstacleSnapshot { Bounds = spire },
        new RailObstacleSnapshot { Bounds = ridge }
      },
      obstacleClearance: 2f,
      maxSlope: Mathf.Tan(15f * Mathf.Deg2Rad));

    Assert.That(poles.Count, Is.GreaterThanOrEqualTo(1));
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(
      stationA, stationB, poles, 1, pylonSpacing, out var error), Is.True, error);
    foreach (var obstacle in new[] { spire, ridge })
    {
      var expanded = new Bounds(obstacle.center, obstacle.size + vehicleSize);
      Assert.That(
        SegmentIntersectsBounds(vehiclePosition, vehiclePosition, expanded),
        Is.False,
        $"The initial vehicle box intersects obstacle {obstacle.center}.");
    }

    foreach (var obstacle in new[] { spire, ridge })
    {
      AssertRouteClears(stationA, stationB, poles, obstacle, vehicleSize);
    }
  }

  private static bool SegmentIntersectsBounds(Vector3 start, Vector3 end, Bounds bounds)
  {
    var minTime = 0f;
    var maxTime = 1f;
    for (var axis = 0; axis < 3; axis++)
    {
      var delta = end[axis] - start[axis];
      if (Mathf.Abs(delta) < 0.000001f)
      {
        if (start[axis] < bounds.min[axis] || start[axis] > bounds.max[axis]) return false;
        continue;
      }

      var first = (bounds.min[axis] - start[axis]) / delta;
      var last = (bounds.max[axis] - start[axis]) / delta;
      if (first > last) (first, last) = (last, first);
      minTime = Mathf.Max(minTime, first);
      maxTime = Mathf.Min(maxTime, last);
      if (minTime > maxTime) return false;
    }

    return true;
  }

  [Test]
  public void GenerateAutoPylonTowers_TerrainSampler_HandlesNonFiniteSampleAndWaterInputs()
  {
    var a = new Vector3(0f, 10f, 0f);
    var b = new Vector3(120f, 20f, 0f);

    var nanSamplePoles = RailSplineEvaluator.GenerateAutoPylonTowers(
      a, b, minPoles: 1, maxPoleSpacing: 100f, (_, _) => float.NaN, waterLevel: 30f);
    Assert.That(nanSamplePoles.Count, Is.EqualTo(1));
    Assert.That(nanSamplePoles[0].y, Is.EqualTo(15f).Within(0.01f));

    var noWaterPoles = RailSplineEvaluator.GenerateAutoPylonTowers(
      a, b, minPoles: 1, maxPoleSpacing: 100f, (_, _) => 5f, waterLevel: float.NaN, oceanClearance: float.NaN);
    Assert.That(noWaterPoles.Count, Is.EqualTo(1));
    Assert.That(noWaterPoles[0].y, Is.EqualTo(15f).Within(0.01f),
      "A low terrain sample must not pull the guideway below the station-to-station height envelope.");
  }

  [Test]
  public void GenerateAutoPylonTowers_SheerCliffNearStation_RefinesUntilValidatePylonTowersPasses()
  {
    // Reproduces 10km auto-build where steep terrain / sheer cliff near stationA stretched
    // the span to pylon tower 0 past maxPoleSpacing (120m) after a single subdivision pass.
    var stationA = new Vector3(0f, 30f, 0f);
    var stationB = new Vector3(10054f, 30f, 0f);

    float SteepCliffSampler(float x, float z)
    {
      // Sheer 220m vertical cliff right outside stationA
      return x > 1f && x < 400f ? 250f : 30f;
    }

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      stationA,
      stationB,
      minPoles: 1,
      maxPoleSpacing: 120f,
      SteepCliffSampler,
      waterLevel: 30f);

    Assert.That(poles.Count, Is.GreaterThan(80));
    var valid = RailSplineEvaluator.ValidatePylonTowers(stationA, stationB, poles, minPoles: 1, maxPoleSpacing: 120f, out var reason);
    Assert.That(valid, Is.True,
      $"Auto-built poles failed validation: {reason}; poles={string.Join(" | ", poles)}");
  }

  [Test]
  public void GenerateAutoPylonTowers_UnderwaterStations_AllowPolesUnderwater()
  {
    const float waterLevel = 30f;
    var stationA = new Vector3(0f, 10f, 0f);
    var stationB = new Vector3(240f, 12f, 0f);
    float SeabedSampler(float x, float z) => 5f;

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      stationA,
      stationB,
      minPoles: 2,
      maxPoleSpacing: 100f,
      SeabedSampler,
      waterLevel,
      oceanClearance: 0.5f);

    Assert.That(poles.Count, Is.GreaterThanOrEqualTo(2));
    Assert.That(poles.All(p => p.y < waterLevel), Is.True,
      "Underwater stations must allow intermediate poles to remain underwater instead of snapping to waterLevel.");
    Assert.That(poles.All(p => p.y >= 9.99f && p.y <= 12.01f), Is.True);
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(stationA, stationB, poles, 2, 100f, out var reason), Is.True, reason);
  }

  [Test]
  public void GenerateAutoPylonTowers_UnderwaterToSurfaceStation_RampsSmoothlyWithoutSnappingAboveWater()
  {
    const float waterLevel = 30f;
    var stationA = new Vector3(0f, 10f, 0f);
    var stationB = new Vector3(250f, 35f, 0f);
    float TerrainSampler(float x, float z) => x < 200f ? 5f : 35f;

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      stationA,
      stationB,
      minPoles: 2,
      maxPoleSpacing: 100f,
      TerrainSampler,
      waterLevel,
      oceanClearance: 0.5f);

    Assert.That(poles.Count, Is.GreaterThanOrEqualTo(2));
    Assert.That(poles[0].y, Is.LessThan(waterLevel),
      "First pole leaving an underwater station should ramp smoothly underwater rather than jumping above waterLevel.");
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(stationA, stationB, poles, 2, 100f, out var reason), Is.True, reason);
  }

  [Test]
  public void GenerateAutoPylonTowers_UnderwaterStationsWithObstacle_DetourPolesRemainUnderwater()
  {
    const float waterLevel = 30f;
    var stationA = new Vector3(0f, 10f, 0f);
    var stationB = new Vector3(120f, 10f, 0f);
    var obstacle = new Bounds(new Vector3(60f, 20f, 0f), new Vector3(10f, 40f, 10f));

    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      stationA,
      stationB,
      minPoles: 4,
      maxPoleSpacing: 150f,
      (_, _) => 5f,
      waterLevel,
      oceanClearance: 0.5f,
      new[] { new RailObstacleSnapshot { Bounds = obstacle } },
      obstacleClearance: 4f);

    Assert.That(poles.Count, Is.GreaterThanOrEqualTo(4));
    Assert.That(poles.Any(p => Mathf.Abs(p.z) > 5f), Is.True);
    Assert.That(poles.All(p => p.y < waterLevel), Is.True,
      "Lateral detour poles between underwater stations must also remain underwater.");
    Assert.That(RailSplineEvaluator.ValidatePylonTowers(stationA, stationB, poles, 4, 150f, out var reason), Is.True, reason);
  }

  [Test]
  public void Build_ShortSteepApproachBeforeLongSegment_DoesNotOvershootIntoSky()
  {
    var controlPoints = new[]
    {
      new Vector3(0f, 10f, 0f),
      new Vector3(0.5f, 30.5f, 0f),
      new Vector3(100.5f, 30.5f, 0f),
      new Vector3(200f, 30.5f, 0f)
    };

    var evaluator = new RailSplineEvaluator();
    evaluator.Build(controlPoints, subdivisionsPerSegment: 16);

    var maxSampleY = evaluator.Samples.Max(s => s.y);
    Assert.That(maxSampleY, Is.LessThan(40f),
      $"Spline overshot into the sky (maxY={maxSampleY}) due to unguarded Hermite slope scaling.");
  }

  private static void AssertRouteClears(
    Vector3 a, Vector3 b, IReadOnlyList<Vector3> poles, Bounds obstacle, Vector3 vehicleSize)
  {
    var controls = RailSplineEvaluator.BuildControlPoints(a, b, poles, RailTravelDirection.Forward);
    var evaluator = new RailSplineEvaluator();
    evaluator.Build(controls, 32);
    var expanded = new Bounds(obstacle.center, obstacle.size + vehicleSize);
    foreach (var route in new IReadOnlyList<Vector3>[] { controls, evaluator.Samples })
    {
      Assert.That(route[0], Is.EqualTo(a));
      Assert.That(route[route.Count - 1], Is.EqualTo(b));
      for (var i = 0; i < route.Count - 1; i++)
      {
        Assert.That(SegmentIntersectsBounds(route[i], route[i + 1], expanded), Is.False,
          $"Segment {i} ({route[i]} -> {route[i + 1]}) intersects obstacle {obstacle.center}.");
      }
    }
  }
}
