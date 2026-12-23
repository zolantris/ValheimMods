using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailCarMovementDriverCoreTests
{
  [Test]
  public void ComputeStraightLineFixedStep_UsesFlatConstantDistanceAndClampsAtEnd()
  {
    var end = new Vector3(40f, 80f, 20f);

    var first = RailCarMovementDriverCore.ComputeStraightLineFixedStep(
      new Vector3(10f, 25f, 20f), end, 12f, out var firstArrived);
    var second = RailCarMovementDriverCore.ComputeStraightLineFixedStep(
      first, end, 12f, out var secondArrived);
    var final = RailCarMovementDriverCore.ComputeStraightLineFixedStep(
      second, end, 100f, out var finalArrived);

    Assert.Multiple(() =>
    {
      Assert.That(first, Is.EqualTo(new Vector3(22f, 25f, 20f)));
      Assert.That(firstArrived, Is.False);
      Assert.That(second, Is.EqualTo(new Vector3(34f, 25f, 20f)));
      Assert.That(secondArrived, Is.False);
      Assert.That(final, Is.EqualTo(new Vector3(40f, 25f, 20f)));
      Assert.That(finalArrived, Is.True);
    });
  }

  [Test]
  public void ComputeStraightLineFixedStep_HandlesZeroLengthAndInvalidStep()
  {
    var point = new Vector3(4f, 8f, 12f);

    var zero = RailCarMovementDriverCore.ComputeStraightLineFixedStep(
      point, point + Vector3.up * 10f, 2f, out var zeroArrived);
    var invalid = RailCarMovementDriverCore.ComputeStraightLineFixedStep(
      Vector3.zero, Vector3.right * 10f, float.PositiveInfinity, out var invalidArrived);

    Assert.Multiple(() =>
    {
      Assert.That(zero, Is.EqualTo(point));
      Assert.That(zeroArrived, Is.True);
      Assert.That(invalid, Is.EqualTo(Vector3.zero));
      Assert.That(invalidArrived, Is.False);
    });
  }

  [Test]
  public void TryStep_ForwardHullFrontPointIsSplineTarget()
  {
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 1, MaxPoleSpacing = 100f, SplineSubdivisions = 1 };
    graph.AddOrUpdateStation(new VehicleStationData("a", "A", new Vector3(0f, 0f, 0f), dockOffset: Vector3.zero), out _);
    graph.AddOrUpdateStation(new VehicleStationData("b", "B", new Vector3(100f, 0f, 0f), dockOffset: Vector3.zero), out _);
    graph.AddOrUpdateLine("l", "a", "b", new[] { new Vector3(50f, 0f, 0f) }, out _, out _);

    var car = new RailCarState
    {
      CarId = "front",
      CurrentStationId = "a",
      ActiveLineId = "l",
      Direction = RailTravelDirection.Forward,
      Status = RailCarStatus.Moving,
      DepartureTicks = 0,
      StopProgressDistance = 0f,
      Speed = 10f,
      LineLength = graph.Lines["l"].CachedArcLength,
      HullLocalReferenceOffset = Vector3.zero,
      HullLocalFrontPoint = new Vector3(0f, 0f, 5f),
      HullLocalRearPoint = new Vector3(0f, 0f, -5f)
    };

    var driver = new RailCarMovementDriverCore();
    Assert.That(driver.TryStep(car, graph, 0L, 0.02f, null, 40f, 6f, 90f, out var pose), Is.True);
    Assert.That(pose.Position.x, Is.EqualTo(-5f).Within(0.01f));
    Assert.That(pose.Position.z, Is.EqualTo(0f).Within(0.01f));
  }

  [Test]
  public void TryStep_EvaluatesDockedMovingPassingAndYawSmoothing()
  {
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 2, MaxPoleSpacing = 120f, SplineSubdivisions = 1 };
    var pA = new Vector3(0f, 0f, 0f);
    var pB = new Vector3(100f, 0f, 100f);
    graph.AddOrUpdateStation(new VehicleStationData("a", "Station A", pA, dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    graph.AddOrUpdateStation(new VehicleStationData("b", "Station B", pB, dockYawDegrees: 0f, dockOffset: Vector3.zero), out _);
    graph.AddOrUpdateLine("l_ab", "a", "b", new[] { new Vector3(50f, 0f, 0f), new Vector3(100f, 0f, 50f) }, out var line, out _);

    var driver = new RailCarMovementDriverCore();
    var car = new RailCarState
    {
      CarId = "car1",
      CurrentStationId = "a",
      Status = RailCarStatus.Docked,
      CarBoundsHeight = 4f
    };

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    // Docked pose uses station dock world position (offset alongside boarding edge, rotated by station yaw)
    Assert.That(driver.TryStep(car, graph, t0, 0.02f, null, 40f, 6f, 90f, out var docked), Is.True);
    var expectedDockPos = graph.Stations["a"].GetDockWorldPosition();
    Assert.That(docked.Position.x, Is.EqualTo(expectedDockPos.x).Within(0.01f));
    Assert.That(docked.Position.y, Is.EqualTo(expectedDockPos.y).Within(0.01f));
    Assert.That(docked.Position.z, Is.EqualTo(expectedDockPos.z).Within(0.01f));
    Assert.That(docked.YawDegrees, Is.EqualTo(90f).Within(0.01f));
    Assert.That(driver.CurrentYawDegrees, Is.EqualTo(90f).Within(0.01f));

    // Start moving along line
    RailMotionTimeline.StartLeg(car, "l_ab", RailTravelDirection.Forward, line!.CachedArcLength, speed: 10f, startTicks: t0, isAutoDispatch: true);
    var t5 = t0 + TimeSpan.FromSeconds(5).Ticks; // 50m along first segment (+X, yaw=90)

    // Add oncoming car right at 50m canonical to trigger passing clearance
    var oncoming = new RailCarPassingSnapshot
    {
      CarId = "car2",
      LineId = "l_ab",
      Direction = RailTravelDirection.Reverse,
      ProgressDistance = line.CachedArcLength - 50f,
      LineLength = line.CachedArcLength,
      CarBoundsHeight = 5f,
      IsActiveOnLine = true
    };

    Assert.That(driver.TryStep(car, graph, t5, 0.1f, new[] { oncoming }, 40f, 6f, 90f, out var mid), Is.True);
    Assert.That(mid.Position.x, Is.EqualTo(50f).Within(0.5f));
    Assert.That(mid.VerticalOffset, Is.EqualTo(11f).Within(0.2f)); // max(4,5) + 6
    Assert.That(mid.Position.y, Is.EqualTo(11f).Within(0.2f));
    Assert.That(mid.HasArrivedAtLegEnd, Is.False);

    // Step again on cached spline after turning corner -> smooth yaw transition
    var t15 = t0 + TimeSpan.FromSeconds(15).Ticks; // well into +Z segment (yaw=0)
    Assert.That(driver.TryStep(car, graph, t15, 0.1f, null, 40f, 6f, 90f, out var turning), Is.True);
    // Max 9 degrees per 0.1s step from 90 -> 81
    Assert.That(turning.YawDegrees, Is.LessThan(90f));
    Assert.That(turning.YawDegrees, Is.GreaterThan(0f));

    // Reset cache + instant-snap yaw when not initialized + invalid cases
    driver.ResetCache();
    Assert.That(driver.TryStep(car, graph, t15, 0f, null, 40f, 6f, 0f, out var snapped), Is.True);
    Assert.That(snapped.YawDegrees, Is.EqualTo(0f).Within(0.5f));
    Assert.That(driver.TryStep(null!, graph, t0, 0.1f, null, 40f, 6f, 90f, out _), Is.False);
    car.Status = RailCarStatus.Docked;
    car.ActiveLineId = "";
    car.CurrentStationId = "missing";
    Assert.That(driver.TryStep(car, graph, t0, 0.1f, null, 40f, 6f, 90f, out _), Is.False);
    car.Status = RailCarStatus.Moving;
    car.ActiveLineId = "missing_line";
    Assert.That(driver.TryStep(car, graph, t0, 0.1f, null, 40f, 6f, 90f, out _), Is.False);
  }

  [Test]
  public void HeightOffsetAndMinHeight_ClampDockedAndMovingPosesAndStackPassingClearance()
  {
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 2, MaxPoleSpacing = 120f, SplineSubdivisions = 1 };
    graph.AddOrUpdateStation(new VehicleStationData("a", "A", new Vector3(0f, 10f, 0f)), out _);
    graph.AddOrUpdateStation(new VehicleStationData("b", "B", new Vector3(100f, 10f, 0f)), out _);
    graph.AddOrUpdateLine("l", "a", "b", new[] { new Vector3(33f, 5f, 0f), new Vector3(66f, 5f, 0f) }, out var line, out _);

    var driver = new RailCarMovementDriverCore();
    var car = new RailCarState
    {
      CarId = "c1",
      CurrentStationId = "a",
      Status = RailCarStatus.Docked,
      HeightOffset = 4f,
      UseMinHeight = true,
      MinHeight = 25f,
      CarBoundsHeight = 4f
    };

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    // Docked at y=10 + offset 4 = 14 -> clamped up to MinHeight 25
    Assert.That(driver.TryStep(car, graph, t0, 0.1f, null, 40f, 6f, 90f, out var docked), Is.True);
    Assert.That(docked.Position.y, Is.EqualTo(25f).Within(0.01f));

    // Moving with oncoming car -> MinHeight 25 + passing clearance (4 + 6 = 10) = 35
    RailMotionTimeline.StartLeg(car, "l", RailTravelDirection.Forward, line!.CachedArcLength, 10f, t0, true);
    var t5 = t0 + TimeSpan.FromSeconds(5).Ticks;
    var oncoming = new RailCarPassingSnapshot
    {
      CarId = "c2",
      LineId = "l",
      Direction = RailTravelDirection.Reverse,
      ProgressDistance = line.CachedArcLength - 50f,
      LineLength = line.CachedArcLength,
      CarBoundsHeight = 4f,
      IsActiveOnLine = true
    };
    Assert.That(driver.TryStep(car, graph, t5, 0.1f, new[] { oncoming }, 40f, 6f, 90f, out var moving), Is.True);
    Assert.That(moving.Position.y, Is.EqualTo(35f).Within(0.2f));

    // NaN/Infinity guards on ApplyHeightConstraints
    Assert.That(RailCarMovementDriverCore.ApplyHeightConstraints(10f, float.NaN, true, float.PositiveInfinity), Is.EqualTo(10f));
    Assert.That(car.DisableDamageColliders, Is.True);
  }

  [Test]
  public void SafeKinematicStepAndDockingRange_PreventInstantTeleportFlingAndFarDocking()
  {
    var startPos = new Vector3(0f, 0f, 0f);
    var targetPos = new Vector3(40f, 0f, 0f);
    var startRot = RailSplineEvaluator.CreateYawQuaternion(0f);
    var targetRot = RailSplineEvaluator.CreateYawQuaternion(90f);

    // At 6 m/s over 0.02s FixedUpdate, max step is 0.12m (never teleports 40m in 1 frame!)
    RailCarMovementDriverCore.ComputeSafeKinematicStep(
      startPos, startRot, targetPos, targetRot,
      maxMoveSpeed: 6f, maxTurnDegreesPerSec: 90f, deltaTime: 0.02f,
      out var nextPos, out var nextRot);

    Assert.That(nextPos.x, Is.EqualTo(0.12f).Within(0.001f));
    Assert.That(Vector3.Distance(startPos, nextPos), Is.LessThanOrEqualTo(0.121f));
    Assert.That(nextRot.y, Is.GreaterThan(0f));

    // Zero dt or zero speed holds position; zero turn speed snaps rotation
    RailCarMovementDriverCore.ComputeSafeKinematicStep(startPos, startRot, targetPos, targetRot, 0f, 90f, 0.02f, out var heldPos, out var heldRot);
    Assert.That(heldPos, Is.EqualTo(startPos));
    Assert.That(heldRot, Is.EqualTo(startRot));

    RailCarMovementDriverCore.ComputeSafeKinematicStep(startPos, startRot, targetPos, targetRot, 6f, 0f, 0.1f, out _, out var snappedRot);
    Assert.That(snappedRot, Is.EqualTo(targetRot));

    // Docking range checks
    Assert.That(RailCarMovementDriverCore.IsWithinDockingRange(startPos, new Vector3(49f, 0f, 0f), 50f), Is.True);
    Assert.That(RailCarMovementDriverCore.IsWithinDockingRange(startPos, new Vector3(51f, 0f, 0f), 50f), Is.False);
    Assert.That(RailCarMovementDriverCore.IsWithinDockingRange(startPos, targetPos, 0f), Is.False);
    Assert.That(RailCarMovementDriverCore.IsWithinDockingRange(new Vector3(float.NaN, 0f, 0f), targetPos, 50f), Is.False);

    // Station default dock offset aligns vehicle midpoint alongside the +X boarding edge rotated by station yaw
    var station0 = new VehicleStationData("st0", "North", new Vector3(10f, 2f, 20f), dockYawDegrees: 0f);
    var dock0 = station0.GetDockWorldPosition();
    Assert.That(dock0.x, Is.EqualTo(15.5f).Within(0.01f));
    Assert.That(dock0.y, Is.EqualTo(2.0f).Within(0.01f));
    Assert.That(dock0.z, Is.EqualTo(20f).Within(0.01f));

    var station90 = new VehicleStationData("st90", "East", new Vector3(10f, 2f, 20f), dockYawDegrees: 90f);
    var dock90 = station90.GetDockWorldPosition();
    Assert.That(dock90.x, Is.EqualTo(10f).Within(0.01f));
    Assert.That(dock90.y, Is.EqualTo(2.0f).Within(0.01f));
    Assert.That(dock90.z, Is.EqualTo(14.5f).Within(0.01f));
  }

  [TestCase(RailVerticalAlignMode.Bottom, 4f, 0f)]
  [TestCase(RailVerticalAlignMode.Center, 4f, -2f)]
  [TestCase(RailVerticalAlignMode.Top, 4f, -4f)]
  [TestCase(RailVerticalAlignMode.Top, float.NaN, 0f)]
  [TestCase(RailVerticalAlignMode.Center, 0f, 0f)]
  public void ComputeAlignOffset_ReturnsExpected(RailVerticalAlignMode mode, float height, float expected)
  {
    Assert.That(RailCarMovementDriverCore.ComputeAlignOffset(mode, height), Is.EqualTo(expected).Within(0.001f));
  }

  [TestCase(RailVerticalAlignMode.Bottom, 6f, -2.5f, 2.5f)]
  [TestCase(RailVerticalAlignMode.Center, 6f, -2.5f, -0.5f)]
  [TestCase(RailVerticalAlignMode.Top, 6f, -2.5f, -3.5f)]
  [TestCase(RailVerticalAlignMode.Bottom, 4f, 1.0f, -1.0f)]
  [TestCase(RailVerticalAlignMode.Bottom, 4f, float.NaN, 0f)]
  [TestCase(RailVerticalAlignMode.Bottom, 4f, float.PositiveInfinity, 0f)]
  public void ComputeAlignOffset_WithBoundsMinY_LiftsHullToPreventCollision(
    RailVerticalAlignMode mode, float height, float minY, float expected)
  {
    Assert.That(RailCarMovementDriverCore.ComputeAlignOffset(mode, height, minY), Is.EqualTo(expected).Within(0.001f));
  }

  [Test]
  public void TryStep_DockedCar_LiftsWhenHullExpandsBelowPivot()
  {
    var graph = new RailNetworkGraph();
    var station = new VehicleStationData("stA", "Dock A", new Vector3(0f, 10f, 0f), dockYawDegrees: 0f);
    graph.AddOrUpdateStation(station, out _);

    var car = new RailCarState
    {
      CarId = "car-docked",
      Status = RailCarStatus.Docked,
      CurrentStationId = "stA",
      CarBoundsHeight = 4f,
      CarBoundsMinY = 0f
    };

    var driver = new RailCarMovementDriverCore();
    Assert.That(driver.TryStep(car, graph, 0L, 0.02f, null, 40f, 6f, 90f, out var initialPose, alignMode: RailVerticalAlignMode.Bottom), Is.True);

    // Hull expands 2.5m below the platform pivot
    car.CarBoundsHeight = 6.5f;
    car.CarBoundsMinY = -2.5f;
    Assert.That(driver.TryStep(car, graph, 0L, 0.02f, null, 40f, 6f, 90f, out var liftedPose, alignMode: RailVerticalAlignMode.Bottom), Is.True);

    Assert.That(liftedPose.Position.y - initialPose.Position.y, Is.EqualTo(2.5f).Within(0.001f));
  }

  [Test]
  public void TryParseCarIdZdo_ValidAndInvalidFormats_ParsesCorrectly()
  {
    Assert.That(RailCarMovementDriverCore.TryParseCarIdZdo("railcar_12345_67", out var userId, out var id), Is.True);
    Assert.That(userId, Is.EqualTo(12345L));
    Assert.That(id, Is.EqualTo(67u));

    Assert.That(RailCarMovementDriverCore.TryParseCarIdZdo("railcar_-987654321_42", out userId, out id), Is.True);
    Assert.That(userId, Is.EqualTo(-987654321L));
    Assert.That(id, Is.EqualTo(42u));

    Assert.That(RailCarMovementDriverCore.TryParseCarIdZdo("railcar_0_0", out _, out _), Is.False);
    Assert.That(RailCarMovementDriverCore.TryParseCarIdZdo("railcar_abcdef12", out _, out _), Is.False);
    Assert.That(RailCarMovementDriverCore.TryParseCarIdZdo("railcar_123_", out _, out _), Is.False);
    Assert.That(RailCarMovementDriverCore.TryParseCarIdZdo("other_123_45", out _, out _), Is.False);
    Assert.That(RailCarMovementDriverCore.TryParseCarIdZdo(string.Empty, out _, out _), Is.False);
  }

  [Test]
  public void DefaultStationDockOffset_AlignsVerticallyWithPlatform()
  {
    Assert.That(VehicleStationData.DefaultDockOffset.y, Is.EqualTo(0f));
  }

  [Test]
  public void DockYawOffset_RotatesDockedVehicleWithoutShiftingDockPosition()
  {
    Assert.That(VehicleStationData.NormalizeYawDegrees(45f), Is.EqualTo(45f).Within(0.01f));
    Assert.That(VehicleStationData.NormalizeYawDegrees(-90f), Is.EqualTo(270f).Within(0.01f));
    Assert.That(VehicleStationData.NormalizeYawDegrees(450f), Is.EqualTo(90f).Within(0.01f));
    Assert.That(VehicleStationData.NormalizeYawDegrees(float.NaN), Is.EqualTo(0f));
    Assert.That(VehicleStationData.NormalizeYawDegrees(float.PositiveInfinity), Is.EqualTo(0f));

    var graph = new RailNetworkGraph();
    var station = new VehicleStationData("st1", "Dock", new Vector3(10f, 0f, 20f), dockYawDegrees: 30f, dockYawOffsetDegrees: 90f);
    graph.AddOrUpdateStation(station, out _);

    Assert.That(station.GetEffectiveDockYawDegrees(), Is.EqualTo(120f).Within(0.01f));

    var basePos = station.GetDockWorldPosition();
    var car = new RailCarState
    {
      CarId = "c1",
      CurrentStationId = "st1",
      Status = RailCarStatus.Docked,
      ActiveLineId = string.Empty
    };

    var driver = new RailCarMovementDriverCore();
    Assert.That(driver.TryStep(car, graph, 0L, 0.02f, Array.Empty<RailCarPassingSnapshot>(), 20f, 2f, 180f, out var pose), Is.True);
    Assert.That(pose.HasValidPose, Is.True);
    Assert.That(pose.YawDegrees, Is.EqualTo(120f).Within(0.01f));
    Assert.That(pose.Position.x, Is.EqualTo(basePos.x).Within(0.01f));
    Assert.That(pose.Position.z, Is.EqualTo(basePos.z).Within(0.01f));

    // Guard non-finite yaw fields
    station.DockYawDegrees = float.NaN;
    station.DockYawOffsetDegrees = float.NegativeInfinity;
    Assert.That(station.GetEffectiveDockYawDegrees(), Is.EqualTo(0f));
  }

  [Test]
  public void TryEvaluateAuthoritativePose_AppliesDockStackOffsetAndRejectsNullCar()
  {
    var graph = new RailNetworkGraph();
    var station = new VehicleStationData("st1", "Dock", new Vector3(0f, 0f, 0f), 0f);
    graph.AddOrUpdateStation(station, out _);

    var car1 = new RailCarState
    {
      CarId = "car_a",
      CurrentStationId = "st1",
      Status = RailCarStatus.Docked,
      CarBoundsHeight = 4f
    };
    var car2 = new RailCarState
    {
      CarId = "car_b",
      CurrentStationId = "st1",
      Status = RailCarStatus.Docked,
      CarBoundsHeight = 4f
    };
    var allCars = new[] { car1, car2 };

    var driver = new RailCarMovementDriverCore();
    Assert.That(
      driver.TryEvaluateAuthoritativePose(null, graph, allCars, 0L, 0.02f, null, 20f, 2f, 180f, out _),
      Is.False);

    Assert.That(
      driver.TryEvaluateAuthoritativePose(car1, graph, allCars, 0L, 0.02f, null, 20f, 2f, 180f, out var pose1),
      Is.True);
    Assert.That(
      driver.TryEvaluateAuthoritativePose(car2, graph, allCars, 0L, 0.02f, null, 20f, 2f, 180f, out var pose2),
      Is.True);

    Assert.That(pose2.Position.y, Is.GreaterThan(pose1.Position.y));
  }

  [Test]
  public void ShouldSyncAuthoritativeZdoPose_RespectsThresholdsAndNonFiniteGuards()
  {
    var origin = Vector3.zero;
    var identity = Quaternion.identity;

    Assert.That(
      RailCarMovementDriverCore.ShouldSyncAuthoritativeZdoPose(origin, identity, new Vector3(float.NaN, 0f, 0f), identity),
      Is.False);
    Assert.That(
      RailCarMovementDriverCore.ShouldSyncAuthoritativeZdoPose(new Vector3(float.NaN, 0f, 0f), identity, origin, identity),
      Is.True);
    Assert.That(
      RailCarMovementDriverCore.ShouldSyncAuthoritativeZdoPose(origin, identity, new Vector3(0.01f, 0f, 0f), identity),
      Is.False);
    Assert.That(
      RailCarMovementDriverCore.ShouldSyncAuthoritativeZdoPose(origin, identity, new Vector3(1f, 0f, 0f), identity),
      Is.True);
    var halfRad = 5f * Mathf.Deg2Rad * 0.5f;
    var rotated5Deg = new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
    Assert.That(
      RailCarMovementDriverCore.ShouldSyncAuthoritativeZdoPose(origin, identity, origin, rotated5Deg),
      Is.True);
  }

  [Test]
  public void SanitizeHullBounds_ClampsValidValuesAndRejectsNonFinite()
  {
    Assert.That(
      RailCarMovementDriverCore.SanitizeHullBounds(
        float.NaN, 4f, 8f, 0f, Vector3.zero, Vector3.zero, Vector3.zero,
        out _, out _, out _, out _, out _, out _, out _),
      Is.False);

    Assert.That(
      RailCarMovementDriverCore.SanitizeHullBounds(
        200f, 0.1f, 500f, -100f,
        new Vector3(200f, -200f, 10f),
        new Vector3(0f, 0f, 5f),
        new Vector3(0f, 0f, -5f),
        out var w, out var h, out var l, out var minY, out var href, out var hfront, out var hrear),
      Is.True);

    Assert.That(w, Is.EqualTo(128f));
    Assert.That(h, Is.EqualTo(0.5f));
    Assert.That(l, Is.EqualTo(256f));
    Assert.That(minY, Is.EqualTo(-64f));
    Assert.That(href, Is.EqualTo(new Vector3(128f, -128f, 10f)));
    Assert.That(hfront, Is.EqualTo(new Vector3(0f, 0f, 5f)));
    Assert.That(hrear, Is.EqualTo(new Vector3(0f, 0f, -5f)));
  }

  [Test]
  public void RailJitterRecorder_DetectsReverseAndRigidBodyDivergence()
  {
    var recorder = new RailJitterRecorderCore(20);
    recorder.Start();

    var forward = new RailJitterSnapshot(
      1, 0f, Vector3.zero, Vector3.zero,
      Vector3.zero, Vector3.zero,
      Quaternion.identity, Quaternion.identity, Quaternion.identity);
    Assert.That(recorder.Record(forward).IsDetected, Is.False);

    var continuedForward = new RailJitterSnapshot(
      2, 0.02f, new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f),
      new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f),
      Quaternion.identity, Quaternion.identity, Quaternion.identity);
    Assert.That(recorder.Record(continuedForward).IsDetected, Is.False);

    var reverse = new RailJitterSnapshot(
      3, 0.04f, new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f),
      new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f),
      Quaternion.identity, Quaternion.identity, Quaternion.identity);
    var reversedDetection = recorder.Record(reverse);
    Assert.That(reversedDetection.IsDetected, Is.True);
    Assert.That(reversedDetection.Reason, Is.EqualTo("position reversed between fixed frames"));

    var divergent = new RailJitterSnapshot(
      4, 0.06f, new Vector3(2f, 0f, 0f), new Vector3(0f, 0f, 0f),
      new Vector3(2f, 0f, 0f), new Vector3(2f, 0f, 0f),
      Quaternion.identity, Quaternion.identity, Quaternion.identity);
    var divergenceDetection = recorder.Record(divergent);
    Assert.That(divergenceDetection.IsDetected, Is.True);
    Assert.That(divergenceDetection.RigidbodyDivergence, Is.EqualTo(2f).Within(0.001f));

    var oneFrameLag = new RailJitterSnapshot(
      5, 0.08f,
      new Vector3(1f, 0f, 0f),
      new Vector3(0.76f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      Quaternion.identity, Quaternion.identity, Quaternion.identity);
    var lagDetection = recorder.Record(oneFrameLag);
    Assert.That(lagDetection.IsDetected, Is.True);
    Assert.That(lagDetection.RigidbodyDivergence, Is.EqualTo(0.24f).Within(0.001f));

    recorder.Stop();
    var report = recorder.BuildReport();
    Assert.That(report, Does.Contain("[RailJitterRecorder]"));
    Assert.That(report, Does.Contain("movement=").And.Contain("pieces=").And.Contain("target=").And.Contain("zdo="));

    Assert.That(recorder.Record(forward).IsDetected, Is.False);

    recorder.Start();
    var targetBaseline = new RailJitterSnapshot(
      5, 0.07f, Vector3.zero, Vector3.zero,
      Vector3.zero, Vector3.zero,
      Quaternion.identity, Quaternion.identity, Quaternion.identity);
    Assert.That(recorder.Record(targetBaseline).IsDetected, Is.False);
    var targetDivergence = new RailJitterSnapshot(
      6, 0.08f, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f),
      new Vector3(2f, 0f, 0f), new Vector3(0f, 0f, 0f),
      Quaternion.identity, Quaternion.identity, Quaternion.identity);
    Assert.That(recorder.Record(targetDivergence).IsDetected, Is.True);

    var tinyRecorder = new RailJitterRecorderCore(60);
    tinyRecorder.Start();
    Assert.That(tinyRecorder.Record(forward).IsDetected, Is.False);
    var zeroCurrent = new RailJitterSnapshot(
      6, 0.1f, Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero,
      Quaternion.identity, Quaternion.identity, Quaternion.identity);
    Assert.That(tinyRecorder.Record(zeroCurrent).IsDetected, Is.False);
    Assert.That(tinyRecorder.BuildReport(new RailJitterDetection(
      true, "test", 0.2f, 0.1f, 0.6f, 2f, 1f)),
      Does.Contain("Latest=test"));
  }

  [Test]
  public void RailJitterRecorder_SequentialAxisMotionStaysSynchronizedWithoutDiagonalJump()
  {
    var recorder = new RailJitterRecorderCore(60);
    recorder.Start();
    var positions = new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(0.24f, 0f, 0f),
      new Vector3(12f, 0f, 0f),
      new Vector3(12f, 0f, 0.24f),
      new Vector3(12f, 0f, 9f),
      new Vector3(12f, 0.24f, 9f),
      new Vector3(12f, 6f, 9f)
    };

    for (var i = 0; i < positions.Length; i++)
    {
      var position = positions[i];
      var detection = recorder.Record(new RailJitterSnapshot(
        i,
        i * 0.02f,
        position,
        position,
        position,
        position,
        Quaternion.identity,
        Quaternion.identity,
        Quaternion.identity));

      Assert.That(detection.IsDetected, Is.False, $"Axis-synchronized frame {i} was reported as jitter");
    }

    var piecesOffset = new Vector3(0f, 0.5f, 0f);
    var divergent = positions[^1] + piecesOffset;
    var axisMismatch = recorder.Record(new RailJitterSnapshot(
      positions.Length,
      positions.Length * 0.02f,
      positions[^1],
      divergent,
      positions[^1],
      positions[^1],
      Quaternion.identity,
      Quaternion.identity,
      Quaternion.identity));

    Assert.Multiple(() =>
    {
      Assert.That(axisMismatch.IsDetected, Is.True);
      Assert.That(axisMismatch.RigidbodyDivergence, Is.EqualTo(0.5f).Within(0.001f));
      Assert.That((divergent - positions[^1]).x, Is.Zero.Within(0.0001f));
      Assert.That((divergent - positions[^1]).z, Is.Zero.Within(0.0001f));
      Assert.That((divergent - positions[^1]).y, Is.EqualTo(0.5f).Within(0.001f));
    });
  }

  [Test]
  public void CanonicalRailRotation_ShouldUseExactCoreOutput()
  {
    var current = RailSplineEvaluator.CreateYawPitchQuaternion(299f, 9f);
    var target = RailSplineEvaluator.CreateYawPitchQuaternion(275f, 6f);

    RailCarMovementDriverCore.ComputeSafeKinematicStep(
      Vector3.zero,
      current,
      new Vector3(1f, 0f, 0f),
      target,
      12f,
      0f,
      0.02f,
      out var nextPos,
      out var nextRot);

    Assert.That(nextPos, Is.EqualTo(new Vector3(0.24f, 0f, 0f)).Within(0.001f));
    Assert.That(
      Quaternion.Angle(nextRot, target),
      Is.LessThan(0.001f));
  }

  [Test]
  public void SafeKinematicStep_AxisIsolatedStationTargetsDoNotDiagonalize()
  {
    var current = Vector3.zero;
    var rotation = Quaternion.identity;
    var maxStep = 0.24f;

    current = StepToAxisTarget(current, new Vector3(12f, 0f, 0f));
    AssertAxisAligned(current, 12f, 0f, 0f);

    current = StepToAxisTarget(current, new Vector3(12f, 0f, 9f));
    AssertAxisAligned(current, 12f, 0f, 9f);

    current = StepToAxisTarget(current, new Vector3(12f, 6f, 9f));
    AssertAxisAligned(current, 12f, 6f, 9f);

    Vector3 StepToAxisTarget(Vector3 position, Vector3 target)
    {
      while ((target - position).sqrMagnitude > 0.000001f)
      {
        var previous = position;
        RailCarMovementDriverCore.ComputeSafeKinematicStep(
          position,
          rotation,
          target,
          rotation,
          12f,
          0f,
          0.02f,
          out position,
          out _);

        Assert.That((position - previous).magnitude, Is.LessThanOrEqualTo(maxStep + 0.001f));
      }

      return position;
    }

    void AssertAxisAligned(Vector3 position, float x, float y, float z)
    {
      Assert.That(position.x, Is.EqualTo(x).Within(0.001f));
      Assert.That(position.y, Is.EqualTo(y).Within(0.001f));
      Assert.That(position.z, Is.EqualTo(z).Within(0.001f));
    }
  }

  [Test]
  public void ForcedPieceUpdate_RailVehiclesDoNotFlushPhysicsInterpolation()
  {
    Assert.That(
      RailCarMovementDriverCore.ShouldSyncPhysicsBeforeForcedPieceUpdate(true),
      Is.False);
    Assert.That(
      RailCarMovementDriverCore.ShouldSyncPhysicsBeforeForcedPieceUpdate(false),
      Is.True);
  }

  [Test]
  public void SafeKinematicStep_OrthogonalLagProducesNoUnexpectedAxisDrift()
  {
    var current = new Vector3(100f, 20f, 50f);
    var targets = new[]
    {
      new Vector3(112f, 20f, 50f),
      new Vector3(112f, 20f, 59f),
      new Vector3(112f, 26f, 59f)
    };

    var previous = current;
    for (var axis = 0; axis < targets.Length; axis++)
    {
      RailCarMovementDriverCore.ComputeSafeKinematicStep(
        previous,
        Quaternion.identity,
        targets[axis],
        Quaternion.identity,
        12f,
        0f,
        0.02f,
        out var next,
        out _);
      var delta = next - previous;

      switch (axis)
      {
        case 0:
          Assert.That(delta.x, Is.GreaterThan(0f));
          Assert.That(delta.y, Is.Zero.Within(0.0001f));
          Assert.That(delta.z, Is.Zero.Within(0.0001f));
          break;
        case 1:
          Assert.That(delta.x, Is.Zero.Within(0.0001f));
          Assert.That(delta.y, Is.Zero.Within(0.0001f));
          Assert.That(delta.z, Is.GreaterThan(0f));
          break;
        case 2:
          Assert.That(delta.x, Is.Zero.Within(0.0001f));
          Assert.That(delta.y, Is.GreaterThan(0f));
          Assert.That(delta.z, Is.Zero.Within(0.0001f));
          break;
      }

      previous = targets[axis];
    }
  }

  [Test]
  public void ShouldSnapResyncPose_ReturnsTrueOnlyWhenDriftExceedsThreshold()
  {
    var origin = Vector3.zero;

    // ZDO/network fallback and normal rail animation must interpolate, never atomically snap.
    Assert.That(RailCarMovementDriverCore.ShouldSnapKinematicResync(
      false, origin, new Vector3(25f, 0f, 0f), 12f, 0.02f), Is.False);
    Assert.That(RailCarMovementDriverCore.ShouldSnapKinematicResync(
      true, origin, new Vector3(25f, 0f, 0f), 12f, 0.02f), Is.True);

    // Normal single-frame displacement (~0.24m at 12 m/s, 0.02s dt) -> smooth kinematic step, no snap
    Assert.That(RailCarMovementDriverCore.ShouldSnapResyncPose(origin, new Vector3(0.5f, 0f, 0f), 12f, 0.02f), Is.False);

    // Large post-pause ETA jump (25m) -> snap atomically to stay true to route ETA
    Assert.That(RailCarMovementDriverCore.ShouldSnapResyncPose(origin, new Vector3(25f, 0f, 0f), 12f, 0.02f), Is.True);

    // Non-finite positions return false; NaN parameters fall back safely
    Assert.That(RailCarMovementDriverCore.ShouldSnapResyncPose(new Vector3(float.NaN, 0f, 0f), new Vector3(50f, 0f, 0f), 12f, 0.02f), Is.False);
    Assert.That(RailCarMovementDriverCore.ShouldSnapResyncPose(origin, new Vector3(float.PositiveInfinity, 0f, 0f), 12f, 0.02f), Is.False);
    Assert.That(RailCarMovementDriverCore.ShouldSnapResyncPose(origin, new Vector3(10f, 0f, 0f), float.NaN, float.NaN, float.NaN), Is.True);

    Assert.That(RailCarMovementDriverCore.ShouldSnapScheduledResync(
      true, false, origin, new Vector3(25f, 0f, 0f), 12f, 0.02f), Is.True);
    Assert.That(RailCarMovementDriverCore.ShouldSnapScheduledResync(
      true, true, origin, new Vector3(25f, 0f, 0f), 12f, 0.02f), Is.False);
    Assert.That(RailCarMovementDriverCore.ShouldSnapScheduledResync(
      false, false, origin, new Vector3(25f, 0f, 0f), 12f, 0.02f), Is.False);
  }


  [Test]
  public void ComputePassengerResyncTransform_PreservesLocalOffsetUnderTranslationAndRotation()
  {
    var oldVehiclePos = new Vector3(10f, 5f, 20f);
    var oldVehicleRot = RailSplineEvaluator.CreateYawQuaternion(0f);
    var newVehiclePos = new Vector3(110f, 15f, 20f);
    var newVehicleRot = RailSplineEvaluator.CreateYawQuaternion(90f);

    // Passenger standing 2m forward (+Z) and 1m above vehicle origin
    var passengerPos = oldVehiclePos + new Vector3(0f, 1f, 2f);
    RailCarMovementDriverCore.ComputePassengerResyncTransform(
      oldVehiclePos, oldVehicleRot, newVehiclePos, newVehicleRot, passengerPos, out var newPassengerPos);

    // After 90 deg yaw around +Y, local +Z maps to +X
    Assert.That(newPassengerPos.x, Is.EqualTo(112f).Within(0.01f));
    Assert.That(newPassengerPos.y, Is.EqualTo(16f).Within(0.01f));
    Assert.That(newPassengerPos.z, Is.EqualTo(20f).Within(0.01f));

    // Non-finite input preserves passenger position unchanged
    var nanVec = new Vector3(float.NaN, 0f, 0f);
    RailCarMovementDriverCore.ComputePassengerResyncTransform(
      nanVec, oldVehicleRot, newVehiclePos, newVehicleRot, passengerPos, out var unchanged);
    Assert.That(unchanged, Is.EqualTo(passengerPos));
  }
}
