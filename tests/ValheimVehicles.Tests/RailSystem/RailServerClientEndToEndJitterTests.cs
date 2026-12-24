using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailServerClientEndToEndJitterTests
{
  private const float FixedDt = 0.02f;
  private const long FixedDtTicks = (long)(TimeSpan.TicksPerSecond * 0.02);
  private const float ServerTickInterval = 0.25f;

  private static readonly Vector3 StationAPos = new(0f, 0f, 0f);
  private static readonly Vector3 StationBPos = new(1500f, 500f, 51f);

  private static (RailNetworkSimulationCore serverSim, RailNetworkSimulationCore clientSim, string carId, string lineId, long startTicks)
    SetupServerAndClient(float speed, int intermediatePylons = 6)
  {
    var serverSim = new RailNetworkSimulationCore();
    serverSim.Graph.MinPylonTowersPerLine = 2;
    serverSim.Graph.MaxPoleSpacing = 400f;
    serverSim.Graph.SplineSubdivisions = 8;

    serverSim.Graph.AddOrUpdateStation(
      new VehicleStationData("st_a", "Station A", StationAPos, dockYawDegrees: 90f, dockOffset: Vector3.zero),
      out _);
    serverSim.Graph.AddOrUpdateStation(
      new VehicleStationData("st_b", "Station B", StationBPos, dockYawDegrees: 90f, dockOffset: Vector3.zero),
      out _);

    var towers = new List<Vector3>(intermediatePylons);
    for (var i = 1; i <= intermediatePylons; i++)
    {
      var t = i / (float)(intermediatePylons + 1);
      towers.Add(Vector3.Lerp(StationAPos, StationBPos, t));
    }

    Assert.That(serverSim.Graph.AddOrUpdateLine("line_ab", "st_a", "st_b", towers, out var line, out var error),
      Is.True, error);
    Assert.That(line, Is.Not.Null);

    var startTicks = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    var car = new RailCarState
    {
      CarId = "car_e2e",
      Name = "E2E Test Car",
      CurrentStationId = "st_a",
      Status = RailCarStatus.Docked,
      Speed = speed,
      CarBoundsWidth = 4f,
      CarBoundsHeight = 4f,
      CarBoundsLength = 8f,
      YawSmoothingSeconds = 0.5f,
      VerticalAlignMode = RailVerticalAlignMode.Bottom
    };
    serverSim.RegisterOrUpdateCar(car);

    RailMotionTimeline.StartLeg(
      car,
      line!.LineId,
      RailTravelDirection.Forward,
      line.CachedArcLength,
      speed,
      startTicks,
      isAutoDispatch: true);

    var clientSim = new RailNetworkSimulationCore();
    clientSim.Graph.MinPylonTowersPerLine = 2;
    clientSim.Graph.MaxPoleSpacing = 400f;
    clientSim.Graph.SplineSubdivisions = 8;
    clientSim.ImportSnapshot(serverSim.ExportSnapshot());

    return (serverSim, clientSim, car.CarId, line.LineId, startTicks);
  }

  private struct SimMetrics
  {
    public int TotalFrames;
    public int ReversalCount;
    public int HardSnapCount;
    public int SnapshotImportCount;
    public float MaxStepDistance;
    public float MinStepDistance;
    public float ExpectedStepDistance;
    public float MaxYawDeltaDeg;
    public float MaxPitchDeltaDeg;
    public float MaxServerClientDivergence;
    public float FirstReversalTimeSec;
    public float FirstReversalDeltaForward;
    public string FirstReversalDetail;
  }

  private static SimMetrics RunServerClientSimulation(
    float speed,
    bool useSmoothedClock,
    bool simulateUpdateFixedMismatch,
    bool simulatePeriodic2_5sClockJump,
    bool simulatePeriodicSnapshotImport,
    int maxSeconds = 60)
  {
    var (serverSim, clientSim, carId, _, startTicks) = SetupServerAndClient(speed);

    var serverEvaluator = new RailCarMovementDriverCore();
    var clientDriver = new RailCarMovementDriverCore();
    var clientClock = new RailSmoothedClock();
    var fuelConfig = new RailFuelConfig();
    var scheduleConfig = new RailScheduleConfig();

    var metrics = new SimMetrics
    {
      ExpectedStepDistance = speed * FixedDt,
      MinStepDistance = float.MaxValue,
      FirstReversalTimeSec = -1f,
      FirstReversalDetail = string.Empty
    };

    var totalFrames = (int)(maxSeconds / FixedDt);
    var serverTicks = startTicks;
    var clientRawTicks = startTicks;
    var nextServerTickSec = ServerTickInterval;
    var nextSnapshotImportSec = 2.5f;

    var clientBodyPos = Vector3.zero;
    var clientBodyRot = Quaternion.identity;
    var hasAppliedCanonical = false;
    var prevClientPos = Vector3.zero;
    var prevClientRot = Quaternion.identity;
    var prevMoveDir = Vector3.zero;
    var hasPrevStep = false;
    var hasPrevDir = false;

    for (var frame = 0; frame < totalFrames; frame++)
    {
      var simTimeSec = frame * FixedDt;
      if (frame > 0)
      {
        serverTicks += FixedDtTicks;

        if (simulateUpdateFixedMismatch)
        {
          // Simulate 30 FPS Update() vs 50 Hz FixedUpdate(): raw clock stalls 2 ticks, bursts +3 ticks.
          if (frame % 3 == 0)
          {
            clientRawTicks += FixedDtTicks * 3;
          }
        }
        else
        {
          clientRawTicks += FixedDtTicks;
        }

        if (simulatePeriodic2_5sClockJump && frame % 125 == 0)
        {
          var jumpIndex = frame / 125;
          var jumpSec = jumpIndex % 2 == 1 ? -0.20 : 0.20;
          clientRawTicks += (long)Math.Round(jumpSec * TimeSpan.TicksPerSecond);
        }
      }

      // Server tick every 0.25s (matches RailNetworkController.ServerTickInterval).
      if (simTimeSec >= nextServerTickSec)
      {
        nextServerTickSec += ServerTickInterval;
        serverSim.ServerStep(
          serverTicks,
          ServerTickInterval,
          speed,
          dwellSeconds: 5f,
          in fuelConfig,
          null,
          null,
          scheduleConfig,
          0.5f);
      }

      // Periodic snapshot broadcast/import (matches RailSystemRPC snapshot updates).
      if (simulatePeriodicSnapshotImport && frame > 0 && simTimeSec >= nextSnapshotImportSec)
      {
        nextSnapshotImportSec += 2.5f;
        clientSim.ImportSnapshot(serverSim.ExportSnapshot());
        metrics.SnapshotImportCount++;
      }

      if (!serverSim.TryGetCar(carId, out var serverCar) || serverCar == null ||
          !clientSim.TryGetCar(carId, out var clientCar) || clientCar == null)
      {
        break;
      }

      // Stop once the car reaches the end of the line / starts docking.
      if (serverCar.Status != RailCarStatus.Moving)
      {
        break;
      }

      // Server canonical ZDO pose evaluation (deltaTime = 0f, exact match to RailNetworkController).
      var serverPassing = serverSim.BuildActivePassingSnapshots(serverTicks);
      Assert.That(
        serverEvaluator.TryEvaluateAuthoritativePose(
          serverCar,
          serverSim.Graph,
          serverSim.Cars.Values,
          serverTicks,
          0f,
          serverPassing,
          40f,
          6f,
          0f,
          out var serverPose,
          RailCarMovementDriverCore.DefaultPylonClearanceHeight),
        Is.True);

      // Client pose evaluation (matches RailCarMovementDriver.FixedUpdate).
      var effectiveClientTicks = useSmoothedClock
        ? clientClock.Step(clientRawTicks, FixedDt)
        : clientRawTicks;
      var clientPassing = clientSim.BuildActivePassingSnapshots(effectiveClientTicks);
      Assert.That(
        clientDriver.TryEvaluateAuthoritativePose(
          clientCar,
          clientSim.Graph,
          clientSim.Cars.Values,
          effectiveClientTicks,
          FixedDt,
          clientPassing,
          40f,
          6f,
          90f,
          out var clientTargetPose,
          RailCarMovementDriverCore.DefaultPylonClearanceHeight),
        Is.True);

      var maxKinematicSpeed = Mathf.Max(clientCar.Speed * 1.5f, 6f);
      Vector3 nextBodyPos;
      Quaternion nextBodyRot;

      if (RailCarMovementDriverCore.ShouldSnapScheduledResync(
            allowSnapResync: true,
            hasAppliedCanonical,
            clientBodyPos,
            clientTargetPose.Position,
            maxKinematicSpeed,
            FixedDt))
      {
        nextBodyPos = clientTargetPose.Position;
        nextBodyRot = clientTargetPose.Rotation;
        if (hasAppliedCanonical)
        {
          metrics.HardSnapCount++;
        }
      }
      else
      {
        RailCarMovementDriverCore.ComputeSafeKinematicStep(
          clientBodyPos,
          clientBodyRot,
          clientTargetPose.Position,
          clientTargetPose.Rotation,
          maxKinematicSpeed,
          0f,
          FixedDt,
          out nextBodyPos,
          out nextBodyRot);
      }

      hasAppliedCanonical = true;
      clientBodyPos = nextBodyPos;
      clientBodyRot = nextBodyRot;
      metrics.TotalFrames++;

      if (hasPrevStep)
      {
        var stepVec = nextBodyPos - prevClientPos;
        var stepDist = stepVec.magnitude;
        if (stepDist > metrics.MaxStepDistance) metrics.MaxStepDistance = stepDist;
        if (stepDist < metrics.MinStepDistance) metrics.MinStepDistance = stepDist;

        var yawDelta = Mathf.Abs(Mathf.DeltaAngle(
          RailCarMovementDriverCore.ExtractYawDegrees(prevClientRot),
          RailCarMovementDriverCore.ExtractYawDegrees(nextBodyRot)));
        var pitchDelta = Mathf.Abs(Mathf.DeltaAngle(
          RailCarMovementDriverCore.ExtractPitchDegrees(prevClientRot),
          RailCarMovementDriverCore.ExtractPitchDegrees(nextBodyRot)));
        if (yawDelta > metrics.MaxYawDeltaDeg) metrics.MaxYawDeltaDeg = yawDelta;
        if (pitchDelta > metrics.MaxPitchDeltaDeg) metrics.MaxPitchDeltaDeg = pitchDelta;

        var divergence = Vector3.Distance(nextBodyPos, serverPose.Position);
        if (divergence > metrics.MaxServerClientDivergence) metrics.MaxServerClientDivergence = divergence;

        if (hasPrevDir && stepDist > 0.0001f)
        {
          var dot = Vector3.Dot(prevMoveDir.normalized, stepVec.normalized);
          if (dot < 0f)
          {
            metrics.ReversalCount++;
            if (metrics.FirstReversalTimeSec < 0f)
            {
              metrics.FirstReversalTimeSec = simTimeSec;
              metrics.FirstReversalDeltaForward = Vector3.Dot(stepVec, prevMoveDir.normalized);
              metrics.FirstReversalDetail =
                $"t={simTimeSec:F2}s frame={frame} step={stepVec:F4} dot={dot:F4} pos={nextBodyPos:F2} target={clientTargetPose.Position:F2} server={serverPose.Position:F2}";
            }
          }
        }

        if (stepDist > 0.0001f)
        {
          prevMoveDir = stepVec;
          hasPrevDir = true;
        }
      }

      prevClientPos = nextBodyPos;
      prevClientRot = nextBodyRot;
      hasPrevStep = true;
    }

    return metrics;
  }

  [TestCase(1f)]
  [TestCase(5f)]
  [TestCase(12f)]
  [TestCase(20f)]
  [TestCase(35f)]
  public void Spline1500X_51Z_500Y_CleanLockstepServerAndClient_HasZeroJitter(float speed)
  {
    var m = RunServerClientSimulation(
      speed,
      useSmoothedClock: false,
      simulateUpdateFixedMismatch: false,
      simulatePeriodic2_5sClockJump: false,
      simulatePeriodicSnapshotImport: true,
      maxSeconds: 60);

    TestContext.WriteLine(
      $"[Clean Lockstep speed={speed}] frames={m.TotalFrames} expectedStep={m.ExpectedStepDistance:F4} " +
      $"minStep={m.MinStepDistance:F4} maxStep={m.MaxStepDistance:F4} " +
      $"reversals={m.ReversalCount} hardSnaps={m.HardSnapCount} snapshots={m.SnapshotImportCount} " +
      $"maxYawDelta={m.MaxYawDeltaDeg:F3} maxPitchDelta={m.MaxPitchDeltaDeg:F3} " +
      $"maxDivergence={m.MaxServerClientDivergence:F4} {m.FirstReversalDetail}");

    Assert.That(m.ReversalCount, Is.EqualTo(0), m.FirstReversalDetail);
    Assert.That(m.HardSnapCount, Is.EqualTo(0));
    Assert.That(m.MaxYawDeltaDeg, Is.LessThan(2.0f));
    Assert.That(m.MaxPitchDeltaDeg, Is.LessThan(2.0f));
  }

  [TestCase(1f)]
  [TestCase(5f)]
  [TestCase(12f)]
  [TestCase(20f)]
  [TestCase(35f)]
  public void Spline1500X_51Z_500Y_WithRealWorldClockMismatchAnd2_5sJumps_SmoothedClockEliminatesReversalsAndSnaps(float speed)
  {
    var rawMetrics = RunServerClientSimulation(
      speed,
      useSmoothedClock: false,
      simulateUpdateFixedMismatch: true,
      simulatePeriodic2_5sClockJump: true,
      simulatePeriodicSnapshotImport: true,
      maxSeconds: 60);

    var smoothMetrics = RunServerClientSimulation(
      speed,
      useSmoothedClock: true,
      simulateUpdateFixedMismatch: true,
      simulatePeriodic2_5sClockJump: true,
      simulatePeriodicSnapshotImport: true,
      maxSeconds: 60);

    TestContext.WriteLine(
      $"[RAW    speed={speed}] frames={rawMetrics.TotalFrames} minStep={rawMetrics.MinStepDistance:F4} maxStep={rawMetrics.MaxStepDistance:F4} " +
      $"reversals={rawMetrics.ReversalCount} hardSnaps={rawMetrics.HardSnapCount} maxDiv={rawMetrics.MaxServerClientDivergence:F3} {rawMetrics.FirstReversalDetail}");
    TestContext.WriteLine(
      $"[SMOOTH speed={speed}] frames={smoothMetrics.TotalFrames} minStep={smoothMetrics.MinStepDistance:F4} maxStep={smoothMetrics.MaxStepDistance:F4} " +
      $"reversals={smoothMetrics.ReversalCount} hardSnaps={smoothMetrics.HardSnapCount} maxDiv={smoothMetrics.MaxServerClientDivergence:F3} {smoothMetrics.FirstReversalDetail}");

    // Prove raw unsmoothed path actually breaks on this exact 1500x/51z/500y route.
    Assert.That(rawMetrics.ReversalCount, Is.GreaterThan(0),
      $"Expected raw clock to reverse at speed={speed}");

    // Prove smoothed clock eliminates every reversal and every hard snap, lerping smoothly.
    Assert.That(smoothMetrics.ReversalCount, Is.EqualTo(0), smoothMetrics.FirstReversalDetail);
    Assert.That(smoothMetrics.HardSnapCount, Is.EqualTo(0));
    Assert.That(smoothMetrics.MaxStepDistance,
      Is.LessThanOrEqualTo(speed * FixedDt * 1.26f + 0.02f),
      $"Smooth clock exceeded 1.25x lerp catch-up rate at speed={speed}");
    Assert.That(smoothMetrics.MinStepDistance,
      Is.GreaterThanOrEqualTo(speed * FixedDt * 0.74f - 0.02f),
      $"Smooth clock stalled below 0.75x rate at speed={speed}");
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(40f)]
  [TestCase(60f)]
  public void AntiThrashEndToEnd_Server2sNetTimeJumpsAndTelemetrySnapshots_ZeroReversalsZeroTopologyRebuilds(float speed)
  {
    var (serverSim, clientSim, carId, _, startTicks) = SetupServerAndClient(speed);
    // Give plenty of fuel so RequireFuel = true drains fuel realistically across the full 30s run.
    serverSim.Cars[carId].OnboardEitrCapacity = 5000f;
    serverSim.Cars[carId].OnboardEitr = 5000f;
    clientSim.ImportSnapshot(RailJsonSerializer.Deserialize<RailNetworkSnapshot>(RailJsonSerializer.Serialize(serverSim.ExportSnapshot())), out _);
    var clientDriver = new RailCarMovementDriverCore();
    var clientClock = new RailSmoothedClock();
    var fuelConfig = new RailFuelConfig { RequireFuel = true, EitrCostPerMeter = 0.1f };
    var scheduleConfig = new RailScheduleConfig();

    var serverTicks = startTicks;
    var clientRawTicks = startTicks;
    var bodyPos = StationAPos;
    var bodyRot = Quaternion.identity;
    var prevPos = StationAPos;
    var prevDir = Vector3.zero;
    var hasPrev = false;
    var hasPrevDir = false;
    var reversals = 0;
    var telemetryTopologyChanges = 0;
    var snapshotImports = 0;
    var maxStep = 0f;

    var totalFrames = 1500; // 30s at 50Hz
    for (var frame = 0; frame < totalFrames; frame++)
    {
      if (frame > 0)
      {
        serverTicks += FixedDtTicks;
        clientRawTicks += FixedDtTicks;

        // Real Valheim ZNet.SendPeriodicData() fires every 2.0s (100 ticks at 50Hz) and hard-overwrites client m_netTime.
        if (frame % 100 == 0)
        {
          var jumpIndex = frame / 100;
          // Include a severe -6.0s backward spike at t=10s to verify allowBackwardHardResync:false + anti-thrash guard.
          var jumpSec = jumpIndex == 5 ? -6.0 : (jumpIndex % 2 == 1 ? -0.35 : 0.35);
          clientRawTicks += (long)Math.Round(jumpSec * TimeSpan.TicksPerSecond);
        }
      }

      if (frame > 0 && frame % 12 == 0) // ~0.24s server tick
      {
        serverSim.ServerStep(serverTicks, 0.25f, speed, 5f, in fuelConfig, null, null, scheduleConfig, 0.5f);
      }

      // 2.0s periodic telemetry snapshot broadcast (fuel drain while moving).
      if (frame > 0 && frame % 100 == 0)
      {
        var wireSnap = RailJsonSerializer.Deserialize<RailNetworkSnapshot>(RailJsonSerializer.Serialize(serverSim.ExportSnapshot()));
        clientSim.ImportSnapshot(wireSnap, out var topologyChanged);
        snapshotImports++;
        if (topologyChanged) telemetryTopologyChanges++;
      }

      if (!serverSim.TryGetCar(carId, out var serverCar) || serverCar == null || serverCar.Status != RailCarStatus.Moving)
        break;
      if (!clientSim.TryGetCar(carId, out var clientCar) || clientCar == null)
        break;

      var effectiveTicks = clientClock.Step(clientRawTicks, FixedDt, allowBackwardHardResync: false);
      var passing = clientSim.BuildActivePassingSnapshots(effectiveTicks);
      Assert.That(
        clientDriver.TryEvaluateAuthoritativePose(
          clientCar,
          clientSim.Graph,
          clientSim.Cars.Values,
          effectiveTicks,
          FixedDt,
          passing,
          40f,
          6f,
          90f,
          out var targetPose,
          RailCarMovementDriverCore.DefaultPylonClearanceHeight,
          enforceMonotonicProgress: true),
        Is.True);

      var baseSpeed = Mathf.Max(clientCar.Speed, 6f);
      var maxSpeed = Mathf.Max(clientCar.Speed * 1.5f, 6f);
      RailCarMovementDriverCore.ComputeAntiThrashKinematicStep(
        bodyPos,
        bodyRot,
        targetPose.Position,
        targetPose.Rotation,
        targetPose.TravelDirection,
        baseSpeed,
        maxSpeed,
        0f,
        FixedDt,
        out bodyPos,
        out bodyRot);

      if (hasPrev)
      {
        var stepVec = bodyPos - prevPos;
        var stepDist = stepVec.magnitude;
        if (stepDist > maxStep) maxStep = stepDist;

        if (hasPrevDir && stepDist > 0.0001f && Vector3.Dot(prevDir.normalized, stepVec.normalized) < 0f)
        {
          reversals++;
        }

        if (stepDist > 0.0001f)
        {
          prevDir = stepVec;
          hasPrevDir = true;
        }
      }

      prevPos = bodyPos;
      hasPrev = true;
    }

    Assert.That(snapshotImports, Is.GreaterThan(0));
    Assert.That(telemetryTopologyChanges, Is.EqualTo(0),
      "Telemetry-only 2s broadcasts must not trigger Graph.Clear() or minimap pin topology rebuilds.");
    Assert.That(reversals, Is.EqualTo(0),
      $"Expected zero backward reversals across 2s ZNet.RPC_NetTime jumps & -6s lag spike at speed={speed}");
    Assert.That(maxStep, Is.LessThanOrEqualTo(Mathf.Max(speed * 1.5f, 6f) * FixedDt + 0.005f));
  }
}
