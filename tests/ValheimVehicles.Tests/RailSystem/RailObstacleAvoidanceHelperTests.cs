using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailObstacleAvoidanceHelperTests
{
  [Test]
  public void RailObstacleClearanceProfile_BuildsUpThenForwardThenDownProfile()
  {
    var route = new List<Vector3>
    {
      new(0f, 10f, 0f),
      new(50f, 10f, 0f)
    };
    var obstacle = new RailObstacleSnapshot
    {
      Bounds = new Bounds(new Vector3(25f, 15f, 0f), new Vector3(4f, 10f, 4f))
    };

    var profile = new RailObstacleClearanceProfile();
    profile.Build(route, new[] { obstacle }, railHeight: 10f, clearance: 2f, rampDistance: 10f);

    Assert.That(profile.Evaluate(0f), Is.EqualTo(0f).Within(1e-4f));
    Assert.That(profile.Evaluate(15f), Is.GreaterThan(0f));
    Assert.That(profile.Evaluate(25f), Is.GreaterThan(5f));
  }

  [Test]
  public void ComputeTerrainFloorY_ClampsBelowTerrainAndWaterWithBoundsMinY()
  {
    // Terrain at 40m, water at 30m, vehicle bottom is 2m below root (minY = -2), clearance = 1.5m
    // Required root Y = 40 + 1.5 - (-2) = 43.5m
    var y = RailObstacleAvoidanceHelper.ComputeTerrainFloorY(
      desiredY: 35f,
      terrainY: 40f,
      waterLevel: 30f,
      carBoundsMinY: -2f,
      terrainClearance: 1.5f);
    Assert.That(y, Is.EqualTo(43.5f).Within(1e-4f));

    // When desiredY is already above floor, keep desiredY
    var highY = RailObstacleAvoidanceHelper.ComputeTerrainFloorY(
      desiredY: 60f,
      terrainY: 40f,
      waterLevel: 30f,
      carBoundsMinY: -2f,
      terrainClearance: 1.5f);
    Assert.That(highY, Is.EqualTo(60f).Within(1e-4f));

    // Over ocean (terrain below water), clamp to waterLevel
    var oceanY = RailObstacleAvoidanceHelper.ComputeTerrainFloorY(
      desiredY: 20f,
      terrainY: 5f,
      waterLevel: 30f,
      carBoundsMinY: 0f,
      terrainClearance: 1.0f);
    Assert.That(oceanY, Is.EqualTo(31f).Within(1e-4f));

    // Handles NaN/no terrain safely
    Assert.That(
      RailObstacleAvoidanceHelper.ComputeTerrainFloorY(12f, float.NaN, float.NaN, 0f),
      Is.EqualTo(12f).Within(1e-4f));
    Assert.That(
      RailObstacleAvoidanceHelper.ComputeTerrainFloorY(float.NaN, 10f, float.NaN, float.NaN, -1f),
      Is.EqualTo(10f).Within(1e-4f));
  }

  [Test]
  public void ComputeClearanceOffset_WhenUnobstructedOrNullCallback_ReturnsZero()
  {
    var halfExtents = new Vector3(2f, 2f, 3f);
    Assert.That(
      RailObstacleAvoidanceHelper.ComputeClearanceOffset(Vector3.zero, Vector3.forward, halfExtents, null!),
      Is.EqualTo(Vector3.zero));
    Assert.That(
      RailObstacleAvoidanceHelper.ComputeClearanceOffset(Vector3.zero, Vector3.forward, halfExtents, (_, _) => false),
      Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void ComputeClearanceOffset_WallInFront_LiftsAboveWall()
  {
    var target = new Vector3(0f, 10f, 0f);
    var halfExtents = new Vector3(2f, 2f, 3f);

    // Wide wall blocking all X at Y < 16m
    bool IsBlocked(Vector3 pos, Vector3 _) => pos.y < 16f;

    var offset = RailObstacleAvoidanceHelper.ComputeClearanceOffset(
      target,
      Vector3.forward,
      halfExtents,
      IsBlocked,
      maxLiftHeight: 20f,
      maxLateralOffset: 10f,
      verticalStep: 2f,
      lateralStep: 2.5f);

    Assert.That(offset.y, Is.EqualTo(6f).Within(1e-4f));
    Assert.That(offset.x, Is.EqualTo(0f).Within(1e-4f));
  }

  [Test]
  public void ComputeClearanceOffset_TallNarrowPillar_SteersAroundToClosestFreeArea()
  {
    var target = new Vector3(0f, 10f, 0f);
    var halfExtents = new Vector3(2f, 2f, 3f);

    // Tall narrow pillar blocking |x| < 2.2m up to Y = 30m (so lateral 2.5m is much closer than lifting 20m)
    bool IsBlocked(Vector3 pos, Vector3 _) => Mathf.Abs(pos.x) < 2.2f && pos.y < 30f;

    var offset = RailObstacleAvoidanceHelper.ComputeClearanceOffset(
      target,
      Vector3.forward,
      halfExtents,
      IsBlocked,
      maxLiftHeight: 24f,
      maxLateralOffset: 10f,
      verticalStep: 2f,
      lateralStep: 2.5f);

    Assert.That(offset.y, Is.EqualTo(0f).Within(1e-4f));
    Assert.That(Mathf.Abs(offset.x), Is.EqualTo(2.5f).Within(1e-4f));
  }

  [Test]
  public void ComputeClearanceOffset_DiagonalOnlyAndFullyEnclosedFallback()
  {
    var target = new Vector3(0f, 10f, 0f);
    var halfExtents = new Vector3(2f, 2f, 3f);

    // Blocked directly above (x==0) and directly to the side (y==10), clear at diagonal (|x|>=2.5 && y>=12)
    bool DiagonalOnly(Vector3 pos, Vector3 _) => Mathf.Abs(pos.x) < 2f || pos.y < 12f;

    var diagOffset = RailObstacleAvoidanceHelper.ComputeClearanceOffset(
      target,
      Vector3.zero, // tests fallback forwardDir
      halfExtents,
      DiagonalOnly,
      maxLiftHeight: 10f,
      maxLateralOffset: 8f,
      verticalStep: 2f,
      lateralStep: 2.5f);

    Assert.That(diagOffset.y, Is.GreaterThanOrEqualTo(2f));
    Assert.That(Mathf.Abs(diagOffset.x), Is.GreaterThanOrEqualTo(2.5f));

    // Completely enclosed -> falls back to maxLiftHeight
    var fallback = RailObstacleAvoidanceHelper.ComputeClearanceOffset(
      target,
      Vector3.forward,
      halfExtents,
      (_, _) => true,
      maxLiftHeight: 18f);

    Assert.That(fallback, Is.EqualTo(new Vector3(0f, 18f, 0f)));
  }

  [Test]
  public void SmoothAvoidanceOffset_RisesFastAndReturnsGently()
  {
    // Rising toward obstacle avoidance offset (12 m/s * 0.25s = 3m)
    var rising = RailObstacleAvoidanceHelper.SmoothAvoidanceOffset(
      Vector3.zero,
      new Vector3(0f, 10f, 0f),
      deltaTime: 0.25f,
      riseSpeed: 12f,
      returnSpeed: 4f);
    Assert.That(rising.y, Is.EqualTo(3f).Within(1e-4f));

    // Returning toward spline (4 m/s * 0.25s = 1m)
    var returning = RailObstacleAvoidanceHelper.SmoothAvoidanceOffset(
      new Vector3(0f, 5f, 0f),
      Vector3.zero,
      deltaTime: 0.25f,
      riseSpeed: 12f,
      returnSpeed: 4f);
    Assert.That(returning.y, Is.EqualTo(4f).Within(1e-4f));

    // Zero/invalid dt returns current; <=0 speed snaps
    Assert.That(
      RailObstacleAvoidanceHelper.SmoothAvoidanceOffset(new Vector3(1f, 2f, 3f), Vector3.zero, 0f),
      Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(
      RailObstacleAvoidanceHelper.SmoothAvoidanceOffset(Vector3.zero, new Vector3(0f, 5f, 0f), 0.1f, riseSpeed: 0f),
      Is.EqualTo(new Vector3(0f, 5f, 0f)));
  }
}
