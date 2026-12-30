using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;

namespace VehicleTools.Tests.Recall;

[TestFixture]
public class RecallBeaconChargeAnimationCoreTests
{
  [Test]
  public void EvaluateSlotAnimation_CoversSlotInChargingTwistSlotOutAndIdle()
  {
    var offset = RecallBeaconChargeAnimationCore.DefaultSlideOutLocalOffset;

    // Negative / NaN elapsed -> Idle hidden
    var neg = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(-0.1f, offset);
    Assert.That(neg.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.Idle));
    Assert.That(neg.IsVisible, Is.False);
    Assert.That(neg.HandIkWeight, Is.EqualTo(0f));

    var nan = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(float.NaN, offset);
    Assert.That(nan.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.Idle));

    // Start of SlottingIn: starts at slideOutOffset with zero twist, zero look-at/glow
    var slotStart = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(0f, offset);
    Assert.That(slotStart.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.SlottingIn));
    Assert.That(slotStart.IsVisible, Is.True);
    Assert.That(slotStart.LocalPositionOffset, Is.EqualTo(offset));
    Assert.That(slotStart.LocalZRotationDegrees, Is.EqualTo(0f));
    Assert.That(slotStart.HandIkWeight, Is.EqualTo(0f).Within(0.001f));
    Assert.That(slotStart.LookAtWeight, Is.EqualTo(0f).Within(0.001f));
    Assert.That(slotStart.GlowIntensity, Is.EqualTo(0f).Within(0.001f));

    // Mid SlottingIn: halfway into socket, hand IK halfway up, look-at & glow ramping up
    var slotMid = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(
      RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds * 0.5f,
      offset);
    Assert.That(slotMid.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.SlottingIn));
    Assert.That(slotMid.LocalPositionOffset, Is.EqualTo(offset * 0.5f));
    Assert.That(slotMid.HandIkWeight, Is.EqualTo(0.5f).Within(0.01f));
    Assert.That(slotMid.LookAtWeight, Is.EqualTo(0.5f * RecallBeaconChargeAnimationCore.MaxLookAtWeight).Within(0.01f));
    Assert.That(slotMid.GlowIntensity, Is.GreaterThan(0.1f));

    // Charging phase: 2 full cycles of 0 -> -25 -> 0 -> +25 -> 0 with bob & glow pulse
    var chargeStartT = RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds;
    var chargeDur = RecallBeaconChargeAnimationCore.DefaultChargingDurationSeconds;

    var c0 = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(chargeStartT, offset);
    Assert.That(c0.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.Charging));
    Assert.That(c0.LocalPositionOffset, Is.EqualTo(Vector3.zero));
    Assert.That(c0.LocalZRotationDegrees, Is.EqualTo(0f).Within(0.01f));
    Assert.That(c0.HandIkWeight, Is.EqualTo(1f).Within(0.01f));
    Assert.That(c0.LookAtWeight, Is.EqualTo(RecallBeaconChargeAnimationCore.MaxLookAtWeight).Within(0.01f));
    Assert.That(c0.GlowIntensity, Is.GreaterThanOrEqualTo(0.55f));

    // With 2 cycles, first negative peak is at u = 0.125 and first positive peak is at u = 0.375
    var cNegPeak = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(chargeStartT + chargeDur * 0.125f, offset);
    Assert.That(cNegPeak.LocalZRotationDegrees, Is.EqualTo(-25f).Within(0.01f));
    Assert.That(cNegPeak.GlowIntensity, Is.GreaterThanOrEqualTo(0.55f));

    var cQuarter = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(chargeStartT + chargeDur * 0.25f, offset);
    Assert.That(cQuarter.LocalZRotationDegrees, Is.EqualTo(0f).Within(0.01f));
    Assert.That(cQuarter.HandIkWeight, Is.EqualTo(0f).Within(0.01f));

    var cPosPeak = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(chargeStartT + chargeDur * 0.375f, offset);
    Assert.That(cPosPeak.LocalZRotationDegrees, Is.EqualTo(25f).Within(0.01f));

    var cMidBob = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(chargeStartT + chargeDur * 0.0625f, offset);
    Assert.That(cMidBob.LocalPositionOffset.y, Is.EqualTo(RecallBeaconChargeAnimationCore.DefaultChargingBobAmplitude).Within(0.001f));

    // SlottingOut phase: slides back out with zero twist, brief grab IK, fading look-at & glow
    var outMidT = chargeStartT + chargeDur + RecallBeaconChargeAnimationCore.DefaultSlotOutDurationSeconds * 0.5f;
    var outMid = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(outMidT, offset);
    Assert.That(outMid.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.SlottingOut));
    Assert.That(outMid.IsVisible, Is.True);
    Assert.That(outMid.LocalZRotationDegrees, Is.EqualTo(0f));
    Assert.That(outMid.HandIkWeight, Is.EqualTo(1f).Within(0.01f));
    Assert.That(outMid.LookAtWeight, Is.EqualTo(0.5f * RecallBeaconChargeAnimationCore.MaxLookAtWeight).Within(0.01f));
    Assert.That(outMid.GlowIntensity, Is.GreaterThan(0f).And.LessThan(0.55f));

    // After total duration: back to Idle hidden
    var done = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(
      RecallBeaconChargeAnimationCore.TotalSlotAnimationDuration + 0.01f,
      offset);
    Assert.That(done.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.Idle));
    Assert.That(done.IsVisible, Is.False);
    Assert.That(done.HandIkWeight, Is.EqualTo(0f));
    Assert.That(done.LookAtWeight, Is.EqualTo(0f));
    Assert.That(done.GlowIntensity, Is.EqualTo(0f));
  }

  [Test]
  public void EvaluateSlotAnimation_SanitizesNonFiniteOffsetAndTwist()
  {
    var chargeNegPeakT =
      RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds +
      RecallBeaconChargeAnimationCore.DefaultChargingDurationSeconds * 0.125f;

    var frame = RecallBeaconChargeAnimationCore.EvaluateSlotAnimation(
      chargeNegPeakT,
      new Vector3(float.NaN, 0f, 0f),
      float.PositiveInfinity);

    Assert.That(frame.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.Charging));
    Assert.That(frame.LocalZRotationDegrees, Is.EqualTo(-RecallBeaconChargeAnimationCore.DefaultMaxTwistDegrees).Within(0.01f));
  }

  [Test]
  public void ComputeChargingDurationAndRate_ScaleWithMissingAndBeaconEnergy()
  {
    // Small missing charge clamps to DefaultChargingDurationSeconds
    var smallDur = RecallBeaconChargeAnimationCore.ComputeChargingDuration(25f, 300f, 50f);
    Assert.That(smallDur, Is.EqualTo(RecallBeaconChargeAnimationCore.DefaultChargingDurationSeconds));

    // 150 missing at 50/s = 3.0s (between default 1.6s and max 4.0s)
    var midDur = RecallBeaconChargeAnimationCore.ComputeChargingDuration(150f, 300f, 50f);
    Assert.That(midDur, Is.EqualTo(3.0f).Within(0.001f));

    // Very large missing charge clamps to MaxChargingDurationSeconds and boosts rate so full charge finishes
    var largeDur = RecallBeaconChargeAnimationCore.ComputeChargingDuration(350f, 500f, 50f);
    Assert.That(largeDur, Is.EqualTo(RecallBeaconChargeAnimationCore.MaxChargingDurationSeconds));
    var boostedRate = RecallBeaconChargeAnimationCore.ComputeEffectiveTransferRate(350f, 500f, 50f, largeDur);
    Assert.That(boostedRate, Is.EqualTo(87.5f).Within(0.01f));

    // Beacon-limited transfer uses beacon available energy
    var limitedDur = RecallBeaconChargeAnimationCore.ComputeChargingDuration(350f, 125f, 50f);
    Assert.That(limitedDur, Is.EqualTo(2.5f).Within(0.001f));
    var normalRate = RecallBeaconChargeAnimationCore.ComputeEffectiveTransferRate(350f, 125f, 50f, limitedDur);
    Assert.That(normalRate, Is.EqualTo(50f).Within(0.001f));

    // Edge cases: zero/negative/NaN/Infinity
    Assert.That(RecallBeaconChargeAnimationCore.ComputeChargingDuration(0f, 100f, 50f),
      Is.EqualTo(RecallBeaconChargeAnimationCore.DefaultChargingDurationSeconds));
    Assert.That(RecallBeaconChargeAnimationCore.ComputeChargingDuration(float.NaN, 100f, 0f),
      Is.EqualTo(RecallBeaconChargeAnimationCore.DefaultChargingDurationSeconds));
    Assert.That(RecallBeaconChargeAnimationCore.ComputeEffectiveTransferRate(0f, 100f, 40f, float.NaN),
      Is.EqualTo(40f));

    // Custom charging duration overload honors 3.0s charging window and sanitizes invalid durations
    Assert.That(RecallBeaconChargeAnimationCore.ComputeTotalSlotAnimationDuration(3.0f),
      Is.EqualTo(RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds + 3.0f + RecallBeaconChargeAnimationCore.DefaultSlotOutDurationSeconds).Within(0.001f));
    Assert.That(RecallBeaconChargeAnimationCore.ComputeTotalSlotAnimationDuration(0f),
      Is.EqualTo(RecallBeaconChargeAnimationCore.TotalSlotAnimationDuration).Within(0.001f));

    var customMid = RecallBeaconChargeAnimationCore.EvaluateSlotAnimationWithDuration(
      RecallBeaconChargeAnimationCore.DefaultSlotInDurationSeconds + 2.5f,
      RecallBeaconChargeAnimationCore.DefaultSlideOutLocalOffset,
      3.0f);
    Assert.That(customMid.Phase, Is.EqualTo(RecallBeaconSlotAnimPhase.Charging));
  }

  [Test]
  public void EvaluateGrabOnlyIkWeight_PeaksAtMidpointAndZerosOutsideBounds()
  {
    Assert.That(RecallBeaconChargeAnimationCore.EvaluateGrabOnlyIkWeight(-0.1f), Is.EqualTo(0f));
    Assert.That(RecallBeaconChargeAnimationCore.EvaluateGrabOnlyIkWeight(float.NaN), Is.EqualTo(0f));
    Assert.That(RecallBeaconChargeAnimationCore.EvaluateGrabOnlyIkWeight(0f), Is.EqualTo(0f).Within(0.001f));
    Assert.That(
      RecallBeaconChargeAnimationCore.EvaluateGrabOnlyIkWeight(
        RecallBeaconChargeAnimationCore.DefaultGrabOnlyDurationSeconds * 0.5f),
      Is.EqualTo(1f).Within(0.001f));
    Assert.That(
      RecallBeaconChargeAnimationCore.EvaluateGrabOnlyIkWeight(
        RecallBeaconChargeAnimationCore.DefaultGrabOnlyDurationSeconds),
      Is.EqualTo(0f));
  }
}
