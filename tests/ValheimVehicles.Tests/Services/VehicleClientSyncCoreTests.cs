using System;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleClientSyncCoreTests
{
  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(60f)]
  public void Jittery10To20HzOwnerPackets_OverWavesAndHills_ZeroBackwardLurchingZeroHardTeleports(float speed)
  {
    var core = new VehicleClientSyncCore();
    const float fixedDt = 0.02f;

    // Realistic jittery Valheim ZDO arrival spacing (in ticks): alternating fast bursts & slow stalls
    // (40ms, 140ms, 60ms, 160ms, 80ms, 100ms).
    int[] packetGaps = { 2, 7, 3, 8, 4, 5 };
    var gapIdx = 0;
    var nextPacketTick = 1;

    var bodyPos = Vector3.zero;
    var bodyRot = Quaternion.identity;
    var prevPos = Vector3.zero;
    var reversals = 0;
    var maxStep = 0f;

    for (var tick = 1; tick <= 200; tick++) // 4 seconds at 50 Hz
    {
      var ownerTime = tick * fixedDt;
      // Smooth forward motion along +X with wave/hill Y oscillation and gradual yawing.
      var ownerPos = new Vector3(
        speed * ownerTime,
        Mathf.Sin(ownerTime * 2.5f) * 1.2f,
        Mathf.Sin(ownerTime * 0.7f) * 2.0f);
      var ownerVel = new Vector3(
        speed,
        Mathf.Cos(ownerTime * 2.5f) * 3.0f,
        Mathf.Cos(ownerTime * 0.7f) * 1.4f);
      var ownerYaw = Mathf.Sin(ownerTime * 0.7f) * 15f;
      var ownerRot = RailSplineEvaluator.CreateYawPitchQuaternion(ownerYaw, Mathf.Cos(ownerTime * 2.5f) * 6f);
      var ownerAngVel = new Vector3(0f, Mathf.Cos(ownerTime * 0.7f) * 0.2f, 0f);

      if (tick == nextPacketTick)
      {
        var ownerTicks = (long)Math.Round((1000.0 + ownerTime) * TimeSpan.TicksPerSecond);
        Assert.That(core.IngestSnapshot(ownerTicks, ownerPos, ownerRot, ownerVel, ownerAngVel), Is.True);
        nextPacketTick += packetGaps[gapIdx % packetGaps.Length];
        gapIdx++;
      }

      var stepped = core.Step(fixedDt, bodyPos, bodyRot, out var nextPos, out var nextRot, out var isTeleport);
      Assert.That(stepped, Is.True);
      Assert.That(isTeleport, Is.False);

      if (tick > 2)
      {
        var dx = nextPos.x - prevPos.x;
        if (dx < -0.0005f)
        {
          reversals++;
        }

        var stepDist = Vector3.Distance(prevPos, nextPos);
        if (stepDist > maxStep) maxStep = stepDist;
      }

      prevPos = nextPos;
      bodyPos = nextPos;
      bodyRot = nextRot;
    }

    Assert.That(reversals, Is.EqualTo(0), $"Expected zero forward-then-backward lurching at speed={speed}");
    Assert.That(core.HardTeleportCount, Is.EqualTo(0));
    Assert.That(bodyPos.x, Is.GreaterThan(speed * 3.5f), "Non-owner must stay close behind owner without stalling.");
    Assert.That(core.CurrentLinearVelocity.x, Is.GreaterThan(speed * 0.5f));
  }

  [Test]
  public void OwnershipSwitchWithDifferentClockEpochs_RebasesForwardAndBackwardSmoothlyWithoutPop()
  {
    var core = new VehicleClientSyncCore();
    var bodyPos = Vector3.zero;
    var bodyRot = Quaternion.identity;

    // Owner A (Stopwatch at 100s)
    for (var i = 0; i < 6; i++)
    {
      var t = 100.0 + i * 0.1;
      core.IngestSnapshotSeconds(t, new Vector3((float)(i * 1.2), 0f, 0f), Quaternion.identity, new Vector3(12f, 0f, 0f), Vector3.zero);
      core.Step(0.02f, bodyPos, bodyRot, out bodyPos, out bodyRot, out var tele);
      Assert.That(tele, Is.False);
    }

    var posBeforeSwitch = bodyPos;

    // Owner B takes wheel (Stopwatch epoch jumps forward +4900s to 5000s!)
    core.IngestSnapshotSeconds(5000.0, posBeforeSwitch + new Vector3(0.24f, 0f, 0f), Quaternion.identity, new Vector3(12f, 0f, 0f), Vector3.zero);
    core.Step(0.02f, bodyPos, bodyRot, out var posAfterForwardSwitch, out bodyRot, out var teleForward);
    Assert.That(teleForward, Is.False);
    Assert.That(Vector3.Distance(posAfterForwardSwitch, posBeforeSwitch), Is.LessThan(1.0f));

    // Owner C takes wheel (Stopwatch epoch jumps backward to 10s!)
    core.IngestSnapshotSeconds(10.0, posAfterForwardSwitch + new Vector3(0.24f, 0f, 0f), Quaternion.identity, new Vector3(12f, 0f, 0f), Vector3.zero);
    core.Step(0.02f, posAfterForwardSwitch, bodyRot, out var posAfterBackSwitch, out bodyRot, out var teleBack);
    Assert.That(teleBack, Is.False);
    Assert.That(Vector3.Distance(posAfterBackSwitch, posAfterForwardSwitch), Is.LessThan(1.0f));
  }

  [Test]
  public void RingBufferWrapAround_PacketStallBoundedExtrapolation_TeleportSnap_AndEdgeGuards()
  {
    var core = new VehicleClientSyncCore();

    // Empty state returns false / zero safely.
    Assert.That(core.Step(0.02f, Vector3.one, Quaternion.identity, out var emptyPos, out var emptyRot, out _), Is.False);
    Assert.That(emptyPos, Is.EqualTo(Vector3.one));
    Assert.That(emptyRot, Is.EqualTo(Quaternion.identity));
    core.EvaluateAtTime(0.0, out var evalEmptyPos, out var evalEmptyRot, out var evalEmptyVel, out var evalEmptyAng);
    Assert.That(evalEmptyPos, Is.EqualTo(Vector3.zero));
    Assert.That(evalEmptyRot, Is.EqualTo(Quaternion.identity));
    Assert.That(evalEmptyVel, Is.EqualTo(Vector3.zero));
    Assert.That(evalEmptyAng, Is.EqualTo(Vector3.zero));

    // Non-finite snapshot rejected safely.
    Assert.That(core.IngestSnapshotSeconds(double.NaN, Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero), Is.False);
    Assert.That(core.IngestSnapshotSeconds(1.0, new Vector3(float.NaN, 0f, 0f), Quaternion.identity, Vector3.zero, Vector3.zero), Is.False);
    Assert.That(core.IngestSnapshotSeconds(1.0, Vector3.zero, new Quaternion(0f, 0f, 0f, 0f), Vector3.zero, Vector3.zero), Is.False);

    // Legacy owner (ownerTicks <= 0) uses fallback monotonic local clock and sanitizes NaN velocity.
    Assert.That(core.IngestSnapshot(0L, Vector3.zero, Quaternion.identity, new Vector3(float.NaN, 0f, 0f), new Vector3(float.PositiveInfinity, 0f, 0f)), Is.True);
    Assert.That(core.HasInitializedClock, Is.True);
    Assert.That(core.SnapshotCount, Is.EqualTo(1));

    // Duplicate / slightly backward timestamp replaces latest snapshot in-place without incrementing count.
    Assert.That(core.IngestSnapshotSeconds(0.0, new Vector3(0.5f, 0f, 0f), Quaternion.identity, new Vector3(10f, 0f, 0f), new Vector3(0f, 1f, 0f)), Is.True);
    Assert.That(core.SnapshotCount, Is.EqualTo(1));

    // Invalid dt preserves state safely.
    Assert.That(core.Step(0f, new Vector3(float.NaN, 0f, 0f), new Quaternion(0f, 0f, 0f, 0f), out var zeroDtPos, out var zeroDtRot, out _), Is.True);
    Assert.That(zeroDtPos, Is.EqualTo(Vector3.zero));
    Assert.That(zeroDtRot, Is.EqualTo(Quaternion.identity));

    // Evaluate before oldest, after single snapshot, and with zero MaxExtrapolationSeconds.
    core.EvaluateAtTime(-5.0, out var beforePos, out _, out _, out _);
    Assert.That(beforePos, Is.EqualTo(new Vector3(0.5f, 0f, 0f)));
    core.EvaluateAtTime(0.5, out var singleExtrapPos, out _, out _, out _);
    Assert.That(singleExtrapPos.x, Is.GreaterThan(0.5f));
    Assert.That(singleExtrapPos.x, Is.LessThan(2.5f), "Extrapolation must be strictly bounded and decayed.");

    core.MaxExtrapolationSeconds = 0.0;
    core.EvaluateAtTime(0.5, out var noExtrapPos, out _, out _, out _);
    Assert.That(noExtrapPos, Is.EqualTo(new Vector3(0.5f, 0f, 0f)));
    core.MaxExtrapolationSeconds = VehicleClientSyncCore.DefaultMaxExtrapolationSeconds;

    // Fill past BufferCapacity (16) to exercise ring wrap-around + monotone Hermite tangent clamping.
    core.Reset();
    for (var i = 0; i < 24; i++)
    {
      var t = 10.0 + i * 0.1;
      // Inject an extreme velocity spike (500 m/s) on sample 10 to verify tangent clamp prevents overshoot.
      var vel = i == 10 ? new Vector3(500f, 0f, 0f) : new Vector3(10f, 0f, 0f);
      Assert.That(core.IngestSnapshotSeconds(t, new Vector3(i * 1.0f, 0f, 0f), Quaternion.identity, vel, Vector3.zero), Is.True);
    }
    Assert.That(core.SnapshotCount, Is.EqualTo(VehicleClientSyncCore.BufferCapacity));

    // Evaluate right across the clamped spike segment AND past latest snapshot (multi-snapshot extrapolation).
    core.EvaluateAtTime(11.05, out var clampedMidPos, out _, out _, out _);
    Assert.That(clampedMidPos.x, Is.InRange(9.5f, 12.0f));
    core.EvaluateAtTime(20.0, out var multiExtrapPos, out _, out _, out _);
    Assert.That(multiExtrapPos.x, Is.GreaterThan(23.0f));

    // Clock hard resync when latest snapshot is > 1.5s ahead of playback clock, AND initial far teleport snap.
    core.TeleportSnapDistance = float.NaN; // falls back to default 25m
    Assert.That(core.Step(0.02f, new Vector3(200f, 0f, 0f), Quaternion.identity, out var snapInitPos, out _, out var initTele), Is.True);
    Assert.That(initTele, Is.True);
    Assert.That(core.ClockResyncCount, Is.GreaterThan(0));
    Assert.That(core.HardTeleportCount, Is.EqualTo(1));

    // Mid-run bodyGapSq >= safeTeleportDist^2 inside _hasEvalPose == true branch (defense-in-depth snap).
    core.TeleportSnapDistance = 50f;
    var gapTime = 12.45;
    core.IngestSnapshotSeconds(gapTime, snapInitPos + new Vector3(10f, 0f, 0f), Quaternion.identity, Vector3.zero, Vector3.zero);
    core.TeleportSnapDistance = 0.5f;
    core.Step(0.20f, snapInitPos, Quaternion.identity, out snapInitPos, out _, out var midGapTele);
    Assert.That(midGapTele, Is.True);
    Assert.That(core.HardTeleportCount, Is.EqualTo(2));
    core.TeleportSnapDistance = VehicleClientSyncCore.DefaultTeleportSnapDistance;

    // Mid-run zone teleport (>= 25m jump) rebases buffer cleanly and triggers instant snap.
    var latestTime = gapTime + 0.25;
    core.IngestSnapshotSeconds(latestTime, snapInitPos + new Vector3(100f, 0f, 0f), Quaternion.identity, Vector3.zero, Vector3.zero);
    core.Step(0.02f, snapInitPos, Quaternion.identity, out snapInitPos, out _, out var zoneTele);
    Assert.That(zoneTele, Is.True);
    Assert.That(core.HardTeleportCount, Is.EqualTo(3));
  }

  [Test]
  public void IntegrateAngularVelocity_HandlesValidZeroAndNonFiniteInputs()
  {
    var start = Quaternion.identity;
    Assert.That(VehicleClientSyncCore.IntegrateAngularVelocity(start, new Vector3(0f, 1f, 0f), 0f), Is.EqualTo(start));
    Assert.That(VehicleClientSyncCore.IntegrateAngularVelocity(start, new Vector3(float.NaN, 0f, 0f), 0.1f), Is.EqualTo(start));
    Assert.That(VehicleClientSyncCore.IntegrateAngularVelocity(start, new Vector3(0f, 1e-6f, 0f), 0.1f), Is.EqualTo(start));

    var rotated = VehicleClientSyncCore.IntegrateAngularVelocity(start, new Vector3(0f, Mathf.PI * 0.5f, 0f), 1.0f);
    Assert.That(Quaternion.Angle(rotated, RailSplineEvaluator.CreateYawPitchQuaternion(90f, 0f)), Is.LessThan(0.1f));
  }
}
