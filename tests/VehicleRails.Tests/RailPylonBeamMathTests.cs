using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailPylonBeamMathTests
{
  [Test]
  public void NormalizeHorizontal_HandlesValidVerticalAndNonFinite()
  {
    var norm = RailPylonBeamMath.NormalizeHorizontal(new Vector3(3f, 99f, 4f));
    Assert.That(norm.x, Is.EqualTo(0.6f).Within(1e-4f));
    Assert.That(norm.y, Is.EqualTo(0f));
    Assert.That(norm.z, Is.EqualTo(0.8f).Within(1e-4f));

    Assert.That(RailPylonBeamMath.NormalizeHorizontal(new Vector3(0f, 10f, 0f)), Is.EqualTo(Vector3.zero));
    Assert.That(RailPylonBeamMath.NormalizeHorizontal(new Vector3(float.NaN, 0f, 1f)), Is.EqualTo(Vector3.zero));
    Assert.That(RailPylonBeamMath.NormalizeHorizontal(new Vector3(float.PositiveInfinity, 0f, 1f)), Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void ComputeBisectedTurretRotation_Bisects90DegreeCorner()
  {
    // Incoming along +Z from (0,0,-10) to (0,0,0), outgoing along +X to (10,0,0)
    var rot = RailPylonBeamMath.ComputeBisectedTurretRotation(
      Vector3.zero,
      new Vector3(0f, 0f, -10f),
      new Vector3(10f, 0f, 0f));

    var fwd = rot * Vector3.forward;
    var expected = new Vector3(1f, 0f, 1f).normalized;
    Assert.That(Vector3.Distance(fwd, expected), Is.LessThan(1e-3f));
  }

  [Test]
  public void ComputeBisectedTurretRotation_HandlesEndpointsHairpinAndDegenerate()
  {
    // Start station (no prev)
    var startRot = RailPylonBeamMath.ComputeBisectedTurretRotation(
      Vector3.zero, null, new Vector3(0f, 5f, 10f));
    Assert.That(Vector3.Distance(startRot * Vector3.forward, Vector3.forward), Is.LessThan(1e-3f));

    // End station (no next)
    var endRot = RailPylonBeamMath.ComputeBisectedTurretRotation(
      new Vector3(10f, 0f, 0f), Vector3.zero, null);
    Assert.That(Vector3.Distance(endRot * Vector3.forward, Vector3.right), Is.LessThan(1e-3f));

    // 180-degree hairpin falls back to outDir
    var hairpinRot = RailPylonBeamMath.ComputeBisectedTurretRotation(
      new Vector3(0f, 0f, 10f), Vector3.zero, Vector3.zero);
    Assert.That(Vector3.Distance(hairpinRot * Vector3.forward, Vector3.back), Is.LessThan(1e-3f));

    // Neither prev nor next -> identity
    var noneRot = RailPylonBeamMath.ComputeBisectedTurretRotation(Vector3.zero, null, null);
    Assert.That(noneRot, Is.EqualTo(Quaternion.identity));
  }

  [Test]
  public void ResolveStaticSpanPairs_NeverCrossesEvenWhenAnchorOrderIsFlipped()
  {
    // Span along +Z from z=0 to z=20; right is +X, left is -X
    var pairs = RailPylonBeamMath.ResolveStaticSpanPairs(
      new Vector3(1f, 4f, 0f),   // right on A
      new Vector3(-1f, 4f, 0f),  // left on A
      new Vector3(-1f, 4f, 20f), // left on B
      new Vector3(1f, 4f, 20f)); // right on B

    Assert.That(pairs.LeftStart.x, Is.EqualTo(-1f));
    Assert.That(pairs.LeftEnd.x, Is.EqualTo(-1f));
    Assert.That(pairs.RightStart.x, Is.EqualTo(1f));
    Assert.That(pairs.RightEnd.x, Is.EqualTo(1f));

    // Degenerate zero-length span still resolves deterministically
    var deg = RailPylonBeamMath.ResolveStaticSpanPairs(
      new Vector3(-1f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(-1f, 0f, 0f),
      new Vector3(1f, 0f, 0f));
    Assert.That(deg.LeftStart.x, Is.EqualTo(-1f));
    Assert.That(deg.RightEnd.x, Is.EqualTo(1f));
  }

  [Test]
  public void ResolveVehicleSpanPairs_NeverCrossesInForwardOrReverseHeading()
  {
    // Span along +Z from z=0 to z=40
    // Vehicle is traveling in REVERSE (facing -Z), so its local "left" is at +X
    // and its "front" is at smaller Z than its "rear".
    var pairs = RailPylonBeamMath.ResolveVehicleSpanPairs(
      new Vector3(-0.5f, 4f, 0f),
      new Vector3(0.5f, 4f, 0f),
      vehSide0End0: new Vector3(3f, 2f, 24f),  // vehicle local left, rear (further along +Z)
      vehSide0End1: new Vector3(3f, 2f, 16f),  // vehicle local left, front (closer to Pylon A)
      vehSide1End0: new Vector3(-3f, 2f, 24f), // vehicle local right, rear
      vehSide1End1: new Vector3(-3f, 2f, 16f), // vehicle local right, front
      new Vector3(-0.5f, 4f, 40f),
      new Vector3(0.5f, 4f, 40f));

    // Left stream stays on -X and enters at z=16, exits at z=24
    Assert.That(pairs.LeftStart.x, Is.LessThan(0f));
    Assert.That(pairs.LeftVehEntry.x, Is.EqualTo(-3f));
    Assert.That(pairs.LeftVehExit.x, Is.EqualTo(-3f));
    Assert.That(pairs.LeftVehEntry.z, Is.EqualTo(16f));
    Assert.That(pairs.LeftVehExit.z, Is.EqualTo(24f));
    Assert.That(pairs.LeftEnd.x, Is.LessThan(0f));

    // Right stream stays on +X and enters at z=16, exits at z=24
    Assert.That(pairs.RightStart.x, Is.GreaterThan(0f));
    Assert.That(pairs.RightVehEntry.x, Is.EqualTo(3f));
    Assert.That(pairs.RightVehExit.x, Is.EqualTo(3f));
    Assert.That(pairs.RightVehEntry.z, Is.EqualTo(16f));
    Assert.That(pairs.RightVehExit.z, Is.EqualTo(24f));
    Assert.That(pairs.RightEnd.x, Is.GreaterThan(0f));

    // Forward-facing vehicle (side0 on -X, side1 on +X, rear < front) + degenerate span
    var fwdPairs = RailPylonBeamMath.ResolveVehicleSpanPairs(
      new Vector3(-0.5f, 4f, 0f),
      new Vector3(0.5f, 4f, 0f),
      vehSide0End0: new Vector3(-3f, 2f, 16f),
      vehSide0End1: new Vector3(-3f, 2f, 24f),
      vehSide1End0: new Vector3(3f, 2f, 16f),
      vehSide1End1: new Vector3(3f, 2f, 24f),
      new Vector3(-0.5f, 4f, 0f),
      new Vector3(0.5f, 4f, 0f));
    Assert.That(fwdPairs.LeftVehEntry.x, Is.EqualTo(-3f));
    Assert.That(fwdPairs.LeftVehEntry.z, Is.EqualTo(16f));
    Assert.That(fwdPairs.RightVehExit.x, Is.EqualTo(3f));
    Assert.That(fwdPairs.RightVehExit.z, Is.EqualTo(24f));
  }

  [Test]
  public void IsVehicleOnSpan_ChecksProjectionAndLateralTolerance()
  {
    var a = new Vector3(0f, 0f, 0f);
    var b = new Vector3(0f, 0f, 30f);

    Assert.That(RailPylonBeamMath.IsVehicleOnSpan(a, b, new Vector3(2f, 5f, 15f), 5f), Is.True);
    Assert.That(RailPylonBeamMath.IsVehicleOnSpan(a, b, new Vector3(8f, 0f, 15f), 5f), Is.False);
    Assert.That(RailPylonBeamMath.IsVehicleOnSpan(a, b, new Vector3(0f, 0f, -5f), 5f, endPadding: 2f), Is.False);
    Assert.That(RailPylonBeamMath.IsVehicleOnSpan(a, b, new Vector3(0f, 0f, -2f), 5f, endPadding: 3f), Is.True);
    Assert.That(RailPylonBeamMath.IsVehicleOnSpan(a, b, new Vector3(0f, 0f, 15f), -1f), Is.False);
    Assert.That(RailPylonBeamMath.IsVehicleOnSpan(a, a, new Vector3(0f, 0f, 0f), 5f), Is.False);
  }

  [Test]
  public void FillStaticBeam_PinsEndpointsAndHandlesEdgeCases()
  {
    var buf = new Vector3[8];
    var start = new Vector3(0f, 4f, 0f);
    var end = new Vector3(0f, 4f, 20f);

    var count = RailPylonBeamMath.FillStaticBeam(buf, 8, start, end, 1.25f, 0.1f, 0.5f);
    Assert.That(count, Is.EqualTo(8));
    Assert.That(buf[0], Is.EqualTo(start));
    Assert.That(buf[7], Is.EqualTo(end));

    // 2-point LOD
    Assert.That(RailPylonBeamMath.FillStaticBeam(buf, 2, start, end, 1.25f, 0.1f, 0.5f), Is.EqualTo(2));
    Assert.That(buf[0], Is.EqualTo(start));
    Assert.That(buf[1], Is.EqualTo(end));

    // Invalid buffer / count
    Assert.That(RailPylonBeamMath.FillStaticBeam(null!, 8, start, end, 0f, 0f, 0f), Is.EqualTo(0));
    Assert.That(RailPylonBeamMath.FillStaticBeam(buf, 1, start, end, 0f, 0f, 0f), Is.EqualTo(0));
  }

  [Test]
  public void FillVehicleExpandedBeam_PinsAllFourAnchorsAndFlaresThroughThruster()
  {
    var buf = new Vector3[18];
    var pA = new Vector3(-0.5f, 4f, 0f);
    var vIn = new Vector3(-4f, 2f, 12f);
    var vOut = new Vector3(-4f, 2f, 20f);
    var pB = new Vector3(-0.5f, 4f, 32f);

    var count = RailPylonBeamMath.FillVehicleExpandedBeam(buf, 18, pA, vIn, vOut, pB, 2.5f, 0.12f, 1.1f);
    Assert.That(count, Is.EqualTo(18));
    Assert.That(buf[0], Is.EqualTo(pA));
    Assert.That(buf[17], Is.EqualTo(pB));

    // Mid-thruster vertices should be near x = -4 (expanded outward from -0.5)
    Assert.That(buf[8].x, Is.EqualTo(-4f).Within(0.25f));

    // Invalid buffer / count
    Assert.That(RailPylonBeamMath.FillVehicleExpandedBeam(null!, 18, pA, vIn, vOut, pB, 0f, 0f, 0f), Is.EqualTo(0));
    Assert.That(RailPylonBeamMath.FillVehicleExpandedBeam(buf, 3, pA, vIn, vOut, pB, 0f, 0f, 0f), Is.EqualTo(0));
  }

  [Test]
  public void RailSplineEvaluator_SmoothlyInterpolatesYawAcrossCorner()
  {
    var eval = new RailSplineEvaluator();
    eval.Build(new List<Vector3>
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(0f, 0f, 20f),
      new Vector3(20f, 0f, 20f)
    }, subdivisionsPerSegment: 4);

    // Sample yaw at small steps around the midpoint corner and verify no sudden > 20 deg jump
    var prevYaw = eval.EvaluateAtDistance(0f).YawDegrees;
    for (var d = 1f; d <= eval.TotalLength; d += 1f)
    {
      var yaw = eval.EvaluateAtDistance(d).YawDegrees;
      var delta = Mathf.Abs(Mathf.DeltaAngle(prevYaw, yaw));
      Assert.That(delta, Is.LessThan(20f), $"Yaw jumped by {delta:F1} deg at distance {d}");
      prevYaw = yaw;
    }
  }

  [Test]
  public void RailCarMovementDriverCore_LiftsVehicleAboveIntermediatePylonsWhileDockingAtStationHeight()
  {
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 1, MaxPoleSpacing = 120f, SplineSubdivisions = 4 };
    graph.AddOrUpdateStation(new VehicleStationData("a", "A", new Vector3(0f, 0f, 0f)), out _);
    graph.AddOrUpdateStation(new VehicleStationData("b", "B", new Vector3(0f, 0f, 100f)), out _);
    graph.AddOrUpdateLine("l_ab", "a", "b", new List<Vector3> { new Vector3(0f, 0f, 50f) }, out var line, out _);

    var t0 = 1_000_000_000L;
    var car = new RailCarState { CarId = "c1", CurrentStationId = "a" };
    RailMotionTimeline.StartLeg(car, "l_ab", RailTravelDirection.Forward, line!.CachedArcLength, speed: 10f, startTicks: t0, isAutoDispatch: true);

    var driver = new RailCarMovementDriverCore();
    // At t0 (departing Station A), height is at station dock level (~0)
    Assert.That(driver.TryStep(car, graph, t0, 0.1f, null, 40f, 6f, 90f, out var atStart, 0f, RailVerticalAlignMode.Bottom, pylonClearanceHeight: 7.5f), Is.True);
    Assert.That(atStart.Position.y, Is.EqualTo(0f).Within(0.5f));

    // At midpoint over the pylon (t = 5s -> 50m), vehicle is lifted above the pylon (~7.5m)
    var tMid = t0 + System.TimeSpan.FromSeconds(5).Ticks;
    Assert.That(driver.TryStep(car, graph, tMid, 0.1f, null, 40f, 6f, 90f, out var overPylon, 0f, RailVerticalAlignMode.Bottom, pylonClearanceHeight: 7.5f), Is.True);
    Assert.That(overPylon.Position.y, Is.GreaterThan(6.5f));
  }

  [TestCase(-5, 0)]
  [TestCase(0, 0)]
  [TestCase(1, 1)]
  [TestCase(2, 2)]
  [TestCase(5, 2)]
  public void ClampBeamEffectCount_ClampsToValidRange(int input, int expected)
  {
    Assert.That(RailPylonBeamMath.ClampBeamEffectCount(input), Is.EqualTo(expected));
  }

  [Test]
  public void ResolveBeamColors_DefaultsToConfiguredBlueAndGreenRegardlessOfRouteColor()
  {
    var redRoute = new Color(0.9f, 0.2f, 0.2f, 1f);
    RailPylonBeamMath.ResolveBeamColors(
      useRouteColors: false,
      hasParsedRouteColor: true,
      parsedRouteColor: redRoute,
      configuredPrimary: RailPylonBeamMath.DefaultPrimaryBeamColor,
      configuredSecondary: RailPylonBeamMath.DefaultSecondaryBeamColor,
      out var primary,
      out var secondary);

    Assert.That(primary, Is.EqualTo(RailPylonBeamMath.DefaultPrimaryBeamColor));
    Assert.That(secondary, Is.EqualTo(RailPylonBeamMath.DefaultSecondaryBeamColor));
  }

  [Test]
  public void ResolveBeamColors_UsesRouteColorWhenEnabledAndParsed()
  {
    var redRoute = new Color(0.9f, 0.2f, 0.2f, 1f);
    RailPylonBeamMath.ResolveBeamColors(
      useRouteColors: true,
      hasParsedRouteColor: true,
      parsedRouteColor: redRoute,
      configuredPrimary: RailPylonBeamMath.DefaultPrimaryBeamColor,
      configuredSecondary: RailPylonBeamMath.DefaultSecondaryBeamColor,
      out var primary,
      out var secondary);

    Assert.That(primary.r, Is.EqualTo(redRoute.r).Within(0.001f));
    Assert.That(primary.g, Is.EqualTo(redRoute.g).Within(0.001f));
    Assert.That(primary.b, Is.EqualTo(redRoute.b).Within(0.001f));
    Assert.That(primary.a, Is.EqualTo(RailPylonBeamMath.DefaultPrimaryBeamColor.a).Within(0.001f));
    Assert.That(secondary, Is.EqualTo(RailPylonBeamMath.DefaultSecondaryBeamColor));
  }

  [Test]
  public void ResolveBeamColors_FallsBackToConfiguredPrimaryWhenRouteColorUnparsed()
  {
    var redRoute = new Color(0.9f, 0.2f, 0.2f, 1f);
    RailPylonBeamMath.ResolveBeamColors(
      useRouteColors: true,
      hasParsedRouteColor: false,
      parsedRouteColor: redRoute,
      configuredPrimary: RailPylonBeamMath.DefaultPrimaryBeamColor,
      configuredSecondary: RailPylonBeamMath.DefaultSecondaryBeamColor,
      out var primary,
      out var secondary);

    Assert.That(primary, Is.EqualTo(RailPylonBeamMath.DefaultPrimaryBeamColor));
    Assert.That(secondary, Is.EqualTo(RailPylonBeamMath.DefaultSecondaryBeamColor));
  }
}
