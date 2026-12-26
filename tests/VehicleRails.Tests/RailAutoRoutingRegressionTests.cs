using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailAutoRoutingRegressionTests
{
  [TestCase(15)]
  [TestCase(22)]
  [TestCase(60)]
  [TestCase(120)]
  public void Vehicle_PreservesDockHeightAndClearsMountainBeforeAndAfterStation(int spacing)
  {
    var size = new Vector3(4f, 2f, 8f);
    var dockOffset = new Vector3(0f, 2f, -3f);
    var spire = new Bounds(new Vector3(-28f, 10f, 0f), new Vector3(8f, 20f, 10f));
    var ridge = new Bounds(new Vector3(0f, 7f, 0f), new Vector3(42f, 14f, 45f));
    var obstacles = new[]
    {
      new RailObstacleSnapshot { Bounds = spire },
      new RailObstacleSnapshot { Bounds = ridge }
    };
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 1, MaxPoleSpacing = spacing };
    var stations = new[] { new Vector3(-69f, 0f, 0f), new Vector3(0f, 17.4f, 0f), new Vector3(85f, 2f, 0f) };
    for (var i = 0; i < stations.Length; i++)
    {
      Assert.That(graph.AddOrUpdateStation(
        new VehicleStationData(i.ToString(), i.ToString(), stations[i], dockOffset: dockOffset), out var error),
        Is.True, error);
    }

    float Terrain(float x, float z)
    {
      if (Mathf.Abs(x) <= 21f && Mathf.Abs(z) <= 22.5f) return 14f + 3.8f;
      return 2f + 3.8f;
    }

    var driver = new RailCarMovementDriverCore();
    var car = new RailCarState
    {
      CarId = "vehicle", CurrentStationId = "0", Status = RailCarStatus.Docked,
      CarBoundsHeight = 2f, CarBoundsMinY = -1f, VerticalAlignMode = RailVerticalAlignMode.Center
    };
    Assert.That(driver.TryStep(car, graph, 0L, 0f, null, 0f, 0f, 0f, out var initial,
      alignMode: car.VerticalAlignMode), Is.True);
    Assert.That(initial.Position, Is.EqualTo(new Vector3(-69f, 2f, -3f)),
      "The simulation must start at the first dock, not at the middle station or an inferred scene offset.");

    for (var segment = 0; segment < stations.Length - 1; segment++)
    {
      var a = graph.Stations[segment.ToString()].GetDockWorldPosition();
      var b = graph.Stations[(segment + 1).ToString()].GetDockWorldPosition();
      var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
        a, b, 1, spacing, Terrain, float.NaN, 0f, obstacles, size.magnitude * 0.5f);
      var lineId = $"line_{segment}";
      Assert.That(graph.AddOrUpdateLine(lineId, segment.ToString(), (segment + 1).ToString(),
        poles, out var line, out var error), Is.True, error);
      foreach (var direction in new[] { RailTravelDirection.Forward, RailTravelDirection.Reverse })
      {
        driver.ResetCache();
        RailMotionTimeline.StartLeg(car, lineId, direction, line!.CachedArcLength, 10f, 0L, true);
        var steps = Mathf.CeilToInt(line.CachedArcLength * 10f);
        for (var s = 0; s <= steps; s++)
        {
          var ticks = (long)(line.CachedArcLength * s / steps / car.Speed * TimeSpan.TicksPerSecond);
          Assert.That(driver.TryStep(car, graph, ticks, 0f, null, 0f, 0f, 0f, out var pose,
            alignMode: car.VerticalAlignMode), Is.True);
          var right = pose.Rotation * Vector3.right;
          var up = pose.Rotation * Vector3.up;
          var forward = pose.Rotation * Vector3.forward;
          var extents = new Vector3(
            Mathf.Abs(right.x) * 2f + Mathf.Abs(up.x) + Mathf.Abs(forward.x) * 4f,
            Mathf.Abs(right.y) * 2f + Mathf.Abs(up.y) + Mathf.Abs(forward.y) * 4f,
            Mathf.Abs(right.z) * 2f + Mathf.Abs(up.z) + Mathf.Abs(forward.z) * 4f);
          var box = new Bounds(pose.Position, extents * 2f);
          Assert.That(box.Intersects(spire) || box.Intersects(ridge), Is.False,
            $"Spacing={spacing}, segment={segment}, direction={direction}, pose={pose.Position}");
          Assert.That(Mathf.Abs(forward.y), Is.LessThanOrEqualTo(Mathf.Sin(15f * Mathf.Deg2Rad) + 0.0001f));
        }
      }
    }
  }

  [Test]
  public void TallNarrowWall_ChoosesShorterDetourInsteadOfClimbingToItsTop()
  {
    var a = Vector3.zero;
    var b = new Vector3(100f, 0f, 0f);
    var wall = new Bounds(new Vector3(50f, 50f, 0f), new Vector3(10f, 100f, 10f));
    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(
      a, b, 1, 40f, (_, _) => 0f, float.NaN, 0f,
      new[] { new RailObstacleSnapshot { Bounds = wall } }, 5f);
    Assert.That(poles.Any(p => Mathf.Abs(p.z) > 10f), Is.True);
    Assert.That(poles.Max(p => p.y), Is.LessThan(10f));
    var evaluator = new RailSplineEvaluator();
    evaluator.Build(RailSplineEvaluator.BuildControlPoints(a, b, poles, RailTravelDirection.Forward));
    Assert.That(evaluator.TotalLength, Is.LessThan(130f));
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(evaluator.Samples,
      new Vector3(4f, 2f, 8f), new[] { wall }), Is.False);
  }

  [Test]
  public void VerticalClimb_CountsHeightInTimelineAndKeepsVehicleUpright()
  {
    var a = Vector3.zero;
    var b = new Vector3(0f, 100f, 0f);
    var poles = RailSplineEvaluator.GenerateAutoPylonTowers(a, b, 1, 30f);
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 1, MaxPoleSpacing = 30f };
    graph.AddOrUpdateStation(new VehicleStationData("a", "A", a, dockOffset: Vector3.zero), out _);
    graph.AddOrUpdateStation(new VehicleStationData("b", "B", b, dockOffset: Vector3.zero), out _);
    Assert.That(graph.AddOrUpdateLine("up", "a", "b", poles, out var line, out var error), Is.True, error);
    Assert.That(line!.CachedArcLength, Is.EqualTo(100f).Within(0.001f));
    Assert.That(graph.FindShortestTimeItinerary("a", "b", 10f).TotalEstimatedSeconds,
      Is.EqualTo(10f).Within(0.001f));
    var car = new RailCarState();
    RailMotionTimeline.StartLeg(car, "up", RailTravelDirection.Forward, line.CachedArcLength, 10f, 0L, true);
    var driver = new RailCarMovementDriverCore();
    Assert.That(driver.TryStep(car, graph, TimeSpan.FromSeconds(5).Ticks, 0f, null, 0f, 0f, 0f, out var pose), Is.True);
    Assert.That(pose.Position.y, Is.EqualTo(50f).Within(0.001f));
    Assert.That((pose.Rotation * Vector3.up).y, Is.EqualTo(1f).Within(0.001f));
    Assert.That(RailMotionTimeline.ComputeRemainingLegSeconds(car, TimeSpan.FromSeconds(5).Ticks),
      Is.EqualTo(5f).Within(0.001f));
  }
}
