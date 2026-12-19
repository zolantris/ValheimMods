using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailRouteSafetyMathTests
{
  [Test]
  public void SweptBox_DetectsThinWallBetweenSamplingPositionsInEitherDirection()
  {
    var wall = new Bounds(new Vector3(4.321f, 0f, 0f), new Vector3(0.001f, 10f, 10f));
    var a = Vector3.zero;
    var b = new Vector3(100f, 0f, 0f);
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(new[] { a, b }, Vector3.zero, new[] { wall }), Is.True);
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(new[] { b, a }, Vector3.zero, new[] { wall }), Is.True);
  }

  [Test]
  public void SweptBox_UsesVehicleSizeAndHandlesParallelAndDisjointSegments()
  {
    var wall = new Bounds(new Vector3(5f, 0f, 3f), Vector3.one);
    var points = new[] { Vector3.zero, new Vector3(10f, 0f, 0f) };
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(points, Vector3.zero, new[] { wall }), Is.False);
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(points, new Vector3(4f, 2f, 8f), new[] { wall }), Is.True);
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(
      new[] { new Vector3(10f, 0f, 3f), new Vector3(20f, 0f, 3f) }, Vector3.zero, new[] { wall }), Is.False);
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(
      new[] { new Vector3(5f, 0f, 3f), new Vector3(5f, 0f, 3f) }, Vector3.zero, new[] { wall }), Is.True);
  }

  [Test]
  public void EmptyRouteOrObstacleSet_HasNoIntersection()
  {
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(null!, Vector3.one, new Bounds[0]), Is.False);
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(new[] { Vector3.zero }, Vector3.one, null!), Is.False);
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(
      new[] { Vector3.zero, Vector3.one }, Vector3.one, null!), Is.False);
    Assert.That(RailRouteSafetyMath.RouteBoxIntersectsBounds(
      new[] { Vector3.zero, Vector3.one }, Vector3.one, new Bounds[0]), Is.False);
  }
}
