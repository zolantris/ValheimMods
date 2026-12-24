using System;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailSmoothedClockAndJitterTests
{
  private const float FixedDt = 0.02f;
  private const long FixedDtTicks = (long)(TimeSpan.TicksPerSecond * 0.02);

  private static (RailNetworkGraph graph, RailCarState car, long startTicks) BuildStraightLineScenario(float speed)
  {
    var graph = new RailNetworkGraph { MinPylonTowersPerLine = 2, MaxPoleSpacing = 1000f, SplineSubdivisions = 4 };
    graph.AddOrUpdateStation(new VehicleStationData("a", "Station A", new Vector3(0f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    graph.AddOrUpdateStation(new VehicleStationData("b", "Station B", new Vector3(2000f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
    graph.AddOrUpdateLine(
      "line_ab",
      "a",
      "b",
      new[] { new Vector3(666f, 0f, 0f), new Vector3(1333f, 0f, 0f) },
      out var line,
      out _);

    var startTicks = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    var car = new RailCarState
    {
      CarId = "car_jitter_test",
      CurrentStationId = "a",
      Status = RailCarStatus.Docked,
      CarBoundsHeight = 4f
    };
    RailMotionTimeline.StartLeg(
      car,
      "line_ab",
      RailTravelDirection.Forward,
      line!.CachedArcLength,
      speed,
      startTicks,
      isAutoDispatch: true);

    return (graph, car, startTicks);
  }

  [Test]
  public void Step_InitializesOnFirstCallAndResetsCleanly()
  {
    var clock = new RailSmoothedClock();
    Assert.That(clock.IsInitialized, Is.False);

    var t0 = 1_000_000_000L;
    Assert.That(clock.Step(t0, FixedDt), Is.EqualTo(t0));
    Assert.That(clock.IsInitialized, Is.True);
    Assert.That(clock.CurrentTicks, Is.EqualTo(t0));
    Assert.That(clock.LastErrorSeconds, Is.EqualTo(0.0));
    Assert.That(clock.HardResyncCount, Is.EqualTo(0));

    clock.Reset();
    Assert.That(clock.IsInitialized, Is.False);
    Assert.That(clock.CurrentTicks, Is.EqualTo(0L));
    Assert.That(clock.HardResyncCount, Is.EqualTo(0));
  }

  [Test]
  public void Step_InvalidDeltaTimeAndNonFiniteParameters_UseSafeDefaults()
  {
    var clock = new RailSmoothedClock();
    var t0 = 10_000_000_000L;
    clock.Step(t0, FixedDt);

    // Non-positive / non-finite dt holds current smoothed time without throwing.
    Assert.That(clock.Step(t0 + FixedDtTicks, 0f), Is.EqualTo(t0));
    Assert.That(clock.Step(t0 + FixedDtTicks, -0.02f), Is.EqualTo(t0));
    Assert.That(clock.Step(t0 + FixedDtTicks, float.NaN), Is.EqualTo(t0));
    Assert.That(clock.Step(t0 + FixedDtTicks, float.PositiveInfinity), Is.EqualTo(t0));

    // Non-finite or negative tuning arguments fall back to safe defaults.
    var next = clock.Step(
      t0 + FixedDtTicks * 2,
      FixedDt,
      catchUpGain: double.NaN,
      maxCatchUpFraction: -1.0,
      maxSlowDownFraction: double.PositiveInfinity,
      hardResyncThresholdSeconds: 0.0);
    Assert.That(next, Is.GreaterThan(t0));
    Assert.That(clock.HardResyncCount, Is.EqualTo(0));
  }

  [Test]
  public void Step_LargePauseOrTeleportJump_PerformsHardResync()
  {
    var clock = new RailSmoothedClock();
    var t0 = 10_000_000_000L;
    clock.Step(t0, FixedDt);

    // Jump forward by 10s (exceeds default 5s hard resync threshold).
    var t10 = t0 + TimeSpan.FromSeconds(10.0).Ticks;
    Assert.That(clock.Step(t10, FixedDt), Is.EqualTo(t10));
    Assert.That(clock.HardResyncCount, Is.EqualTo(1));

    // Jump backward by 8s (also exceeds default 5s hard resync threshold when allowed).
    var tBack = t10 - TimeSpan.FromSeconds(8.0).Ticks;
    Assert.That(clock.Step(tBack, FixedDt), Is.EqualTo(tBack));
    Assert.That(clock.HardResyncCount, Is.EqualTo(2));

    // When allowBackwardHardResync is false (active moving rail car), a -8s lag never rewinds the clock.
    var beforeLag = clock.CurrentTicks;
    var tHugeLag = beforeLag - TimeSpan.FromSeconds(8.0).Ticks;
    var smoothedAfterLag = clock.Step(tHugeLag, FixedDt, allowBackwardHardResync: false);
    Assert.That(smoothedAfterLag, Is.GreaterThan(beforeLag));
    Assert.That(clock.HardResyncCount, Is.EqualTo(2));
  }

  [TestCase(1f)]
  [TestCase(5f)]
  [TestCase(12f)]
  [TestCase(20f)]
  [TestCase(35f)]
  public void Periodic2_5SecondGameTimeJumps_RawClockReversesButSmoothedClockNeverSnapsOrReverses(float speed)
  {
    var (graph, car, startTicks) = BuildStraightLineScenario(speed);
    var rawDriver = new RailCarMovementDriverCore();
    var smoothedDriver = new RailCarMovementDriverCore();
    var clock = new RailSmoothedClock();
    var rawRecorder = new RailJitterRecorderCore(1000);
    var smoothedRecorder = new RailJitterRecorderCore(1000);
    rawRecorder.Start();
    smoothedRecorder.Start();

    var rawReversals = 0;
    var smoothedReversals = 0;
    var rawMinDeltaX = float.MaxValue;
    var prevRawPos = Vector3.zero;
    var prevSmoothPos = Vector3.zero;
    var hasPrev = false;

    var maxAllowedStep = speed * FixedDt * (1f + (float)RailSmoothedClock.DefaultMaxCatchUpFraction) + 0.01f;
    var minAllowedStep = speed * FixedDt * (1f - (float)RailSmoothedClock.DefaultMaxSlowDownFraction) - 0.01f;

    var rawTimeTicks = startTicks;
    const int totalFrames = 750; // 15 seconds at 50 Hz (6 cycles of 2.5s sync jumps)

    for (var frame = 0; frame < totalFrames; frame++)
    {
      if (frame > 0)
      {
        rawTimeTicks += FixedDtTicks;
        // Replicate periodic 2.5s game-time sync jump: alternating backward and forward 200ms offsets.
        if (frame % 125 == 0)
        {
          var jumpIndex = frame / 125;
          var jumpSeconds = jumpIndex % 2 == 1 ? -0.20 : 0.20;
          rawTimeTicks += (long)Math.Round(jumpSeconds * TimeSpan.TicksPerSecond);
        }
      }

      // Raw unsmoothed clock path (demonstrates the original bug).
      Assert.That(rawDriver.TryStep(car, graph, rawTimeTicks, FixedDt, null, 40f, 6f, 90f, out var rawPose), Is.True);
      var rawDetection = rawRecorder.Record(new RailJitterSnapshot(
        frame, frame * FixedDt, rawPose.Position, rawPose.Position, rawPose.Position, rawPose.Position,
        rawPose.Rotation, rawPose.Rotation, rawPose.Rotation));
      if (rawDetection.IsDetected && rawDetection.Reason == "position reversed between fixed frames")
      {
        rawReversals++;
      }

      // Smoothed monotonic clock path (the fix).
      var smoothTicks = clock.Step(rawTimeTicks, FixedDt);
      Assert.That(smoothedDriver.TryStep(car, graph, smoothTicks, FixedDt, null, 40f, 6f, 90f, out var smoothPose), Is.True);

      var smoothDetection = smoothedRecorder.Record(new RailJitterSnapshot(
        frame, frame * FixedDt, smoothPose.Position, smoothPose.Position, smoothPose.Position, smoothPose.Position,
        smoothPose.Rotation, smoothPose.Rotation, smoothPose.Rotation));
      if (smoothDetection.IsDetected && smoothDetection.Reason == "position reversed between fixed frames")
      {
        smoothedReversals++;
      }

      if (hasPrev)
      {
        var rawDeltaX = rawPose.Position.x - prevRawPos.x;
        if (rawDeltaX < rawMinDeltaX)
        {
          rawMinDeltaX = rawDeltaX;
        }

        var deltaX = smoothPose.Position.x - prevSmoothPos.x;
        Assert.That(deltaX, Is.GreaterThanOrEqualTo(minAllowedStep),
          $"Speed {speed} m/s frame {frame}: vehicle reversed or stalled (deltaX={deltaX:F4})");
        Assert.That(deltaX, Is.LessThanOrEqualTo(maxAllowedStep),
          $"Speed {speed} m/s frame {frame}: vehicle snapped forward (deltaX={deltaX:F4})");
      }

      prevRawPos = rawPose.Position;
      prevSmoothPos = smoothPose.Position;
      hasPrev = true;
    }

    // Raw clock visibly reverses backward at every tested speed (1..35 m/s).
    Assert.That(rawMinDeltaX, Is.LessThan(0f),
      $"Expected raw unsmoothed clock to jump backward at speed {speed} m/s.");

    // RailJitterRecorderCore requires min(prevDelta, currDelta) >= 0.15m (speed >= 7.5 m/s at 50 Hz).
    if (speed >= 12f)
    {
      Assert.That(rawReversals, Is.GreaterThan(0),
        "Expected RailJitterRecorderCore to flag raw clock backward reversal jitter.");
    }

    Assert.That(smoothedReversals, Is.EqualTo(0),
      $"Expected smoothed clock to eliminate all backward reversals at speed {speed} m/s.");
    Assert.That(clock.HardResyncCount, Is.EqualTo(0));
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(35f)]
  public void FramePacingStallsAndBursts_AreSmoothedIntoMonotonicSteps(float speed)
  {
    var (graph, car, startTicks) = BuildStraightLineScenario(speed);
    var driver = new RailCarMovementDriverCore();
    var clock = new RailSmoothedClock();

    var rawTimeTicks = startTicks;
    var prevX = 0f;
    var hasPrev = false;
    var maxAllowedStep = speed * FixedDt * (1f + (float)RailSmoothedClock.DefaultMaxCatchUpFraction) + 0.01f;
    var minAllowedStep = speed * FixedDt * (1f - (float)RailSmoothedClock.DefaultMaxSlowDownFraction) - 0.01f;

    // Simulate Update() running slower than FixedUpdate(): stall for 2 ticks, then burst +3 ticks.
    for (var frame = 0; frame < 300; frame++)
    {
      if (frame > 0)
      {
        var mod = frame % 3;
        if (mod == 0)
        {
          rawTimeTicks += FixedDtTicks * 3;
        }
        // mod 1 and mod 2: ZNet.GetTime() did not advance yet in this rendered frame.
      }

      var smoothTicks = clock.Step(rawTimeTicks, FixedDt);
      Assert.That(driver.TryStep(car, graph, smoothTicks, FixedDt, null, 40f, 6f, 90f, out var pose), Is.True);

      if (hasPrev)
      {
        var deltaX = pose.Position.x - prevX;
        Assert.That(deltaX, Is.GreaterThanOrEqualTo(minAllowedStep),
          $"Frame {frame} stalled/reversed: deltaX={deltaX:F4}");
        Assert.That(deltaX, Is.LessThanOrEqualTo(maxAllowedStep),
          $"Frame {frame} burst-jumped: deltaX={deltaX:F4}");
      }

      prevX = pose.Position.x;
      hasPrev = true;
    }

    Assert.That(clock.HardResyncCount, Is.EqualTo(0));
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(35f)]
  public void DedicatedClientTortureTest_RandomJitterPlusPeriodicSyncJumps_ConvergesSmoothly(float speed)
  {
    var rng = new System.Random(42);
    var (graph, car, startTicks) = BuildStraightLineScenario(speed);
    var driver = new RailCarMovementDriverCore();
    var clock = new RailSmoothedClock();
    var recorder = new RailJitterRecorderCore(1600);
    recorder.Start();

    var rawTimeTicks = startTicks;
    var reversals = 0;
    var prevX = 0f;
    var hasPrev = false;
    var maxAllowedStep = speed * FixedDt * (1f + (float)RailSmoothedClock.DefaultMaxCatchUpFraction) + 0.01f;

    const int totalFrames = 1500; // 30 seconds at 50 Hz
    for (var frame = 0; frame < totalFrames; frame++)
    {
      if (frame > 0)
      {
        // Random frame-pacing jitter between -5ms and +5ms on top of fixed 20ms step.
        var jitterMs = (rng.NextDouble() - 0.5) * 10.0;
        rawTimeTicks += FixedDtTicks + (long)Math.Round(jitterMs * TimeSpan.TicksPerMillisecond);

        // Periodic 2.5s server RPC_NetTime adjustment between -400ms and +400ms.
        if (frame % 125 == 0)
        {
          var syncJumpMs = (rng.NextDouble() * 2.0 - 1.0) * 400.0;
          rawTimeTicks += (long)Math.Round(syncJumpMs * TimeSpan.TicksPerMillisecond);
        }
      }

      var smoothTicks = clock.Step(rawTimeTicks, FixedDt);
      Assert.That(driver.TryStep(car, graph, smoothTicks, FixedDt, null, 40f, 6f, 90f, out var pose), Is.True);

      var detection = recorder.Record(new RailJitterSnapshot(
        frame, frame * FixedDt, pose.Position, pose.Position, pose.Position, pose.Position,
        pose.Rotation, pose.Rotation, pose.Rotation));
      if (detection.IsDetected && detection.Reason == "position reversed between fixed frames")
      {
        reversals++;
      }

      if (hasPrev)
      {
        var deltaX = pose.Position.x - prevX;
        Assert.That(deltaX, Is.GreaterThan(0f), $"Vehicle moved backward at frame {frame}");
        Assert.That(deltaX, Is.LessThanOrEqualTo(maxAllowedStep), $"Vehicle snapped forward at frame {frame}");
      }

      prevX = pose.Position.x;
      hasPrev = true;
    }

    Assert.That(reversals, Is.EqualTo(0));
    Assert.That(clock.HardResyncCount, Is.EqualTo(0));

    // After the jitter stops, verify the clock lerps smoothly to match rawTimeTicks within 20ms.
    for (var i = 0; i < 150; i++)
    {
      rawTimeTicks += FixedDtTicks;
      clock.Step(rawTimeTicks, FixedDt);
    }

    var finalErrorSec = Math.Abs((rawTimeTicks - clock.CurrentTicks) / (double)TimeSpan.TicksPerSecond);
    Assert.That(finalErrorSec, Is.LessThan(0.02));
  }
}
