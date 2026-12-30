using BepInEx.Configuration;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

public class HarnessCoreTests
{
  [Test]
  public void CalculateCorrection_WithinTetherRange_ReturnsNoForce()
  {
    var result = HarnessCore.CalculateCorrection(
      2f, 20f, 3f, 6f, 18f, 90f);

    Assert.That(result.CorrectionForce, Is.Zero);
  }

  [Test]
  public void CalculateCorrection_BeyondRange_IsCappedAtMaximum()
  {
    var result = HarnessCore.CalculateCorrection(
      10f, 100f, 3f, 6f, 18f, 90f);

    Assert.That(result.CorrectionForce, Is.EqualTo(90f));
  }

  [Test]
  public void CalculateCorrection_AtSnapDistance_Snaps()
  {
    var result = HarnessCore.CalculateCorrection(
      6f, 5f, 3f, 6f, 18f, 90f);

    Assert.That(result.ShouldSnap, Is.True);
  }

  [Test]
  public void CalculateCorrection_NonFiniteDistance_DoesNotProduceNonFiniteForce()
  {
    var result = HarnessCore.CalculateCorrection(
      float.NaN, float.PositiveInfinity, 3f, 6f, 18f, 90f);

    Assert.That(float.IsNaN(result.CorrectionForce), Is.False);
    Assert.That(float.IsInfinity(result.CorrectionForce), Is.False);
  }

  [TestCase(true, false, true)]
  [TestCase(false, true, true)]
  [TestCase(false, false, false)]
  public void ShouldSuppressFallDamage_UsesActiveSeatStates(
    bool beltActive,
    bool forcedSeatActive,
    bool expected)
  {
    Assert.That(
      HarnessCore.ShouldSuppressFallDamage(beltActive, forcedSeatActive),
      Is.EqualTo(expected));
  }

  [Test]
  public void ApplyRequest_BeltOn_SetsPlayerAndPreservesForcedSeat()
  {
    var initial = new HarnessNetworkState(false, true, 42L);

    var result = HarnessCore.ApplyRequest(
      initial, HarnessRequestAction.BeltOn, 99L);

    Assert.Multiple(() =>
    {
      Assert.That(result.BeltActive, Is.True);
      Assert.That(result.ForcedSeatActive, Is.True);
      Assert.That(result.PlayerId, Is.EqualTo(99L));
    });
  }

  [Test]
  public void ApplyRequest_ReleaseAll_ClearsSeatState()
  {
    var initial = new HarnessNetworkState(true, true, 99L);

    var result = HarnessCore.ApplyRequest(
      initial, HarnessRequestAction.ReleaseAll, 99L);

    Assert.Multiple(() =>
    {
      Assert.That(result.BeltActive, Is.False);
      Assert.That(result.ForcedSeatActive, Is.False);
      Assert.That(result.PlayerId, Is.Zero);
    });
  }

  [Test]
  public void ApplyRequest_ForcedOnAndOff_UpdatesForcedSeatAndPreservesBelt()
  {
    var initial = new HarnessNetworkState(true, false, 10L);

    var forcedOn = HarnessCore.ApplyRequest(initial, HarnessRequestAction.ForcedOn, 20L);
    var forcedOff = HarnessCore.ApplyRequest(forcedOn, HarnessRequestAction.ForcedOff, 99L);
    var unknown = HarnessCore.ApplyRequest(forcedOff, (HarnessRequestAction)999, 99L);

    Assert.Multiple(() =>
    {
      Assert.That(forcedOn.BeltActive, Is.True);
      Assert.That(forcedOn.ForcedSeatActive, Is.True);
      Assert.That(forcedOn.PlayerId, Is.EqualTo(20L));
      Assert.That(forcedOff.BeltActive, Is.True);
      Assert.That(forcedOff.ForcedSeatActive, Is.False);
      Assert.That(forcedOff.PlayerId, Is.EqualTo(20L));
      Assert.That(unknown, Is.EqualTo(forcedOff));
    });
  }

  [TestCase(true, false, true)]
  [TestCase(false, true, false)]
  [TestCase(true, true, true)]
  [TestCase(false, false, false)]
  public void ShouldShowHarnessOverlay_ReflectsAttachedStates(
    bool beltActive,
    bool forcedSeatActive,
    bool expected)
  {
    Assert.That(
      HarnessCore.ShouldShowHarnessOverlay(beltActive, forcedSeatActive),
      Is.EqualTo(expected));
  }

  [TestCase(true, false, true)]
  [TestCase(false, true, false)]
  [TestCase(true, true, true)]
  [TestCase(false, false, false)]
  public void ShouldShowHarnessRope_ReflectsAttachedStates(
    bool beltActive,
    bool forcedSeatActive,
    bool expected)
  {
    Assert.That(
      HarnessCore.ShouldShowHarnessRope(beltActive, forcedSeatActive),
      Is.EqualTo(expected));
  }

  [Test]
  public void ResolveHarnessAlignment_MaleModel_UsesMaleOffsets()
  {
    var malePos = new Vector3(0.1f, 0.2f, 0.3f);
    var maleRot = new Vector3(10f, 20f, 30f);
    var femalePos = new Vector3(-0.1f, -0.2f, -0.3f);
    var femaleRot = new Vector3(45f, 90f, 180f);

    var alignment = HarnessCore.ResolveHarnessAlignment(0, malePos, maleRot, femalePos, femaleRot);

    Assert.Multiple(() =>
    {
      Assert.That(alignment.PositionOffset, Is.EqualTo(malePos));
      Assert.That(alignment.RotationOffsetEuler, Is.EqualTo(maleRot));
    });
  }

  [Test]
  public void ResolveHarnessAlignment_FemaleModel_UsesFemaleOffsets()
  {
    var malePos = new Vector3(0.1f, 0.2f, 0.3f);
    var maleRot = new Vector3(10f, 20f, 30f);
    var femalePos = new Vector3(-0.1f, -0.2f, -0.3f);
    var femaleRot = new Vector3(45f, 90f, 180f);

    var alignment = HarnessCore.ResolveHarnessAlignment(1, malePos, maleRot, femalePos, femaleRot);

    Assert.Multiple(() =>
    {
      Assert.That(alignment.PositionOffset, Is.EqualTo(femalePos));
      Assert.That(alignment.RotationOffsetEuler, Is.EqualTo(femaleRot));
    });
  }

  [Test]
  public void ResolveHarnessAlignment_NonFiniteValues_SanitizedToZero()
  {
    var alignment = HarnessCore.ResolveHarnessAlignment(
      0,
      new Vector3(float.NaN, float.PositiveInfinity, 0.5f),
      new Vector3(float.NegativeInfinity, 15f, float.NaN),
      Vector3.zero,
      Vector3.zero);

    Assert.Multiple(() =>
    {
      Assert.That(alignment.PositionOffset, Is.EqualTo(new Vector3(0f, 0f, 0.5f)));
      Assert.That(alignment.RotationOffsetEuler, Is.EqualTo(new Vector3(0f, 15f, 0f)));
    });
  }

  [Test]
  public void ComputeCompensatedLocalScale_LargeSkeletonBoneScale_PreservesWorldScale()
  {
    var result = HarnessCore.ComputeCompensatedLocalScale(
      Vector3.one,
      new Vector3(100f, 100f, 100f));

    Assert.Multiple(() =>
    {
      Assert.That(result.x, Is.EqualTo(0.01f).Within(1e-6f));
      Assert.That(result.y, Is.EqualTo(0.01f).Within(1e-6f));
      Assert.That(result.z, Is.EqualTo(0.01f).Within(1e-6f));
    });
  }

  [Test]
  public void ComputeCompensatedLocalScale_ZeroOrNonFiniteParentScale_FallsBackToDesired()
  {
    var result = HarnessCore.ComputeCompensatedLocalScale(
      new Vector3(2f, 3f, 4f),
      new Vector3(0f, float.NaN, float.PositiveInfinity));

    Assert.That(result, Is.EqualTo(new Vector3(2f, 3f, 4f)));
  }

  [Test]
  public void ComputeCompensatedLocalPosition_LargeSkeletonBoneScale_PreservesWorldOffset()
  {
    var result = HarnessCore.ComputeCompensatedLocalPosition(
      new Vector3(0.5f, -0.25f, 1f),
      new Vector3(100f, 100f, 100f));

    Assert.Multiple(() =>
    {
      Assert.That(result.x, Is.EqualTo(0.005f).Within(1e-6f));
      Assert.That(result.y, Is.EqualTo(-0.0025f).Within(1e-6f));
      Assert.That(result.z, Is.EqualTo(0.01f).Within(1e-6f));
    });
  }

  [Test]
  public void ResolveSafeReturnPoint_AppliesRotationAndSanitizesOffset()
  {
    var harnessPos = new Vector3(10f, 2f, 5f);
    var harnessRot = new Quaternion(0f, Mathf.Sin(Mathf.PI * 0.25f), 0f, Mathf.Cos(Mathf.PI * 0.25f));
    var result = HarnessCore.ResolveSafeReturnPoint(
      harnessPos,
      harnessRot,
      new Vector3(0f, 1f, 2f));

    Assert.Multiple(() =>
    {
      Assert.That(result.x, Is.EqualTo(12f).Within(1e-4f));
      Assert.That(result.y, Is.EqualTo(3f).Within(1e-4f));
      Assert.That(result.z, Is.EqualTo(5f).Within(1e-4f));
    });
  }

  [Test]
  public void StepWindBack_MovesTowardTargetAndArrivesWithinThreshold()
  {
    var step1 = HarnessCore.StepWindBack(
      new Vector3(0f, 0f, 0f),
      new Vector3(0f, 10f, 0f),
      10f,
      0.5f);

    var step2 = HarnessCore.StepWindBack(
      step1.NextPosition,
      new Vector3(0f, 10f, 0f),
      10f,
      0.5f);

    Assert.Multiple(() =>
    {
      Assert.That(step1.Arrived, Is.False);
      Assert.That(step1.NextPosition.y, Is.EqualTo(5f).Within(1e-4f));
      Assert.That(step2.Arrived, Is.True);
      Assert.That(step2.NextPosition, Is.EqualTo(new Vector3(0f, 10f, 0f)));
    });
  }

  [Test]
  public void StepWindBack_NonFiniteInputs_DoNotProduceNaN()
  {
    var step = HarnessCore.StepWindBack(
      Vector3.zero,
      new Vector3(0f, 5f, 0f),
      float.NaN,
      float.PositiveInfinity,
      float.NaN);

    Assert.Multiple(() =>
    {
      Assert.That(step.Arrived, Is.False);
      Assert.That(step.NextPosition, Is.EqualTo(Vector3.zero));
    });
  }

  [TestCase(6f, 6f, 0f, 1.5f, true)]
  [TestCase(2f, 6f, -1.5f, 1.5f, false)]
  [TestCase(20f, 20f, -20f, 1.5f, true)]
  [TestCase(float.NaN, 6f, float.NaN, 1.5f, false)]
  public void ShouldTriggerWindBack_TriggersOnlyAtSnapDistance(
    float distance,
    float snapDistance,
    float verticalDelta,
    float fallThreshold,
    bool expected)
  {
    Assert.That(
      HarnessCore.ShouldTriggerWindBack(distance, snapDistance, verticalDelta, fallThreshold),
      Is.EqualTo(expected));
  }

  [Test]
  public void LerpWindBack_InterpolatesSmoothlyAndCompletesAtDuration()
  {
    var mid = HarnessCore.LerpWindBack(
      Vector3.zero,
      new Vector3(0f, 10f, 0f),
      0.3f,
      0.6f);
    var end = HarnessCore.LerpWindBack(
      Vector3.zero,
      new Vector3(0f, 10f, 0f),
      0.6f,
      0.6f);

    Assert.Multiple(() =>
    {
      Assert.That(mid.Arrived, Is.False);
      Assert.That(mid.NextPosition.y, Is.EqualTo(5f).Within(1e-4f));
      Assert.That(end.Arrived, Is.True);
      Assert.That(end.NextPosition, Is.EqualTo(new Vector3(0f, 10f, 0f)));
    });
  }

  [TestCase(0.2f, 1f)]
  [TestCase(12f, 12f)]
  [TestCase(400f, 300f)]
  [TestCase(float.NaN, 20f)]
  public void ClampMaxHarnessDistance_ClampsAndSanitizes(float input, float expected)
  {
    Assert.That(HarnessCore.ClampMaxHarnessDistance(input), Is.EqualTo(expected));
  }

  [Test]
  public void ComputeEffectiveMaxDistance_UsesVehicleRadiusByDefaultOnVehicle()
  {
    Assert.Multiple(() =>
    {
      Assert.That(HarnessCore.ComputeEffectiveMaxDistance(20f, 0f, false), Is.EqualTo(20f));
      Assert.That(HarnessCore.ComputeEffectiveMaxDistance(0f, 15f, true), Is.EqualTo(15f));
      Assert.That(HarnessCore.ComputeEffectiveMaxDistance(10f, 15f, true), Is.EqualTo(25f));
      Assert.That(HarnessCore.ComputeEffectiveMaxDistance(float.NaN, 15f, true), Is.EqualTo(15f));
      Assert.That(HarnessCore.ComputeEffectiveMaxDistance(0f, float.NaN, true), Is.EqualTo(0f));
      Assert.That(HarnessCore.ComputeEffectiveMaxDistance(0f, -5f, true), Is.EqualTo(0f));
      Assert.That(HarnessCore.TryParseMaxDistance("0", out var zeroVal, out var zeroErr, true), Is.True);
      Assert.That(zeroVal, Is.Zero);
      Assert.That(zeroErr, Is.Empty);
    });
  }

  [Test]
  public void ComputeTetherRangeFromMaxDistance_MatchesClampedMaxDistance()
  {
    Assert.Multiple(() =>
    {
      Assert.That(HarnessCore.ComputeTetherRangeFromMaxDistance(20f), Is.EqualTo(20f));
      Assert.That(HarnessCore.ComputeTetherRangeFromMaxDistance(1f), Is.EqualTo(1f));
    });
  }

  [TestCase(0L, false)]
  [TestCase(1L, true)]
  [TestCase(42L, true)]
  [TestCase(-1L, true)]
  [TestCase(-42L, true)]
  [TestCase(long.MinValue, true)]
  public void IsValidPlayerId_TreatsOnlyZeroAsNoPlayer(long playerId, bool expected)
  {
    Assert.That(HarnessCore.IsValidPlayerId(playerId), Is.EqualTo(expected));
  }

  [TestCase(true, 42L, 42L, true)]
  [TestCase(true, -42L, -42L, true)]
  [TestCase(true, long.MinValue, long.MinValue, true)]
  [TestCase(true, -42L, 42L, false)]
  [TestCase(true, 42L, 99L, false)]
  [TestCase(false, 42L, 42L, false)]
  [TestCase(false, -42L, -42L, false)]
  [TestCase(true, 0L, 0L, false)]
  public void CanTriggerSelfPull_OnlyAllowsTetheredPlayer(
    bool beltActive,
    long tetheredPlayerId,
    long requestingPlayerId,
    bool expected)
  {
    Assert.That(
      HarnessCore.CanTriggerSelfPull(beltActive, tetheredPlayerId, requestingPlayerId),
      Is.EqualTo(expected));
  }

  [Test]
  public void TryParseMaxDistance_ValidatesBoundsAndFormat()
  {
    Assert.Multiple(() =>
    {
      Assert.That(HarnessCore.TryParseMaxDistance("15.5", out var ok, out var okErr), Is.True);
      Assert.That(ok, Is.EqualTo(15.5f));
      Assert.That(okErr, Is.Empty);

      Assert.That(HarnessCore.TryParseMaxDistance("", out _, out var emptyErr), Is.False);
      Assert.That(emptyErr, Does.StartWith("Error:"));

      Assert.That(HarnessCore.TryParseMaxDistance("abc", out _, out var badErr), Is.False);
      Assert.That(badErr, Does.StartWith("Error:"));

      Assert.That(HarnessCore.TryParseMaxDistance("999", out _, out var rangeErr), Is.False);
      Assert.That(rangeErr, Does.StartWith("Error:"));
    });
  }

  [TestCase(true, true, true, false, true, false, true)]
  [TestCase(true, true, true, false, false, true, true)]
  [TestCase(false, true, true, false, true, true, false)]
  [TestCase(true, false, true, false, true, false, false)]
  [TestCase(true, true, false, false, true, false, false)]
  [TestCase(true, true, true, true, true, false, false)]
  [TestCase(true, true, true, false, false, false, false)]
  public void ShouldTriggerGlobalPullHotkey_RespectsToggleOwnershipAndInput(
    bool hotkeyEnabled,
    bool beltActive,
    bool isLocalTetheredPlayer,
    bool isWindingBack,
    bool shortcutTriggered,
    bool crouchJumpTriggered,
    bool expected)
  {
    Assert.That(
      HarnessCore.ShouldTriggerGlobalPullHotkey(
        hotkeyEnabled,
        beltActive,
        isLocalTetheredPlayer,
        isWindingBack,
        shortcutTriggered,
        crouchJumpTriggered),
      Is.EqualTo(expected));
  }

  [TestCase(true, 5L, false, 3f, true)]
  [TestCase(true, -42L, false, 3f, true)]
  [TestCase(true, -42L, true, 100f, false)]
  [TestCase(true, 5L, false, 2.9f, false)]
  [TestCase(true, 5L, true, 100f, false)]
  [TestCase(false, 5L, false, 100f, false)]
  [TestCase(true, 0L, false, 100f, false)]
  [TestCase(true, 5L, false, float.NaN, false)]
  public void IsOccupantStale_OnlyWhenClaimedOccupantMissingPastGrace(
    bool beltActive, long id, bool present, float missing, bool expected)
  {
    Assert.That(HarnessCore.IsOccupantStale(beltActive, id, present, missing), Is.EqualTo(expected));
  }

  [TestCase(false, false, true)]
  [TestCase(true, false, false)]
  [TestCase(false, true, false)]
  [TestCase(true, true, false)]
  public void CanAttachPlayerToHarness_PreventsMultipleHarnessesOrStealing(
    bool playerAlreadyAttachedToOtherHarness,
    bool harnessOccupiedByOtherPlayer,
    bool expected)
  {
    Assert.That(
      HarnessCore.CanAttachPlayerToHarness(
        playerAlreadyAttachedToOtherHarness,
        harnessOccupiedByOtherPlayer),
      Is.EqualTo(expected));
  }

  [Test]
  public void ComputeBounceVelocity_ReflectsOutwardComponentAndPreservesTangential()
  {
    var bounced = HarnessCore.ComputeBounceVelocity(
      new Vector3(10f, 4f, 0f),
      new Vector3(20f, 0f, 0f),
      0.25f);
    var alreadyInward = HarnessCore.ComputeBounceVelocity(
      new Vector3(-5f, 4f, 0f),
      new Vector3(20f, 0f, 0f),
      0.25f);
    var zeroOffset = HarnessCore.ComputeBounceVelocity(
      new Vector3(3f, 2f, 1f),
      Vector3.zero,
      float.NaN);

    Assert.Multiple(() =>
    {
      Assert.That(bounced.x, Is.EqualTo(-2.5f).Within(1e-4f));
      Assert.That(bounced.y, Is.EqualTo(4f).Within(1e-4f));
      Assert.That(alreadyInward, Is.EqualTo(new Vector3(-5f, 4f, 0f)));
      Assert.That(zeroOffset, Is.EqualTo(new Vector3(3f, 2f, 1f)));
    });
  }

  [Test]
  public void ComputeWindBackDuration_SupportsSpeedWithAbsoluteTimeCapAndFixedTimeMode()
  {
    Assert.Multiple(() =>
    {
      Assert.That(HarnessCore.ComputeWindBackDuration(50f, false, 25f, 3f), Is.EqualTo(2f).Within(1e-4f));
      Assert.That(HarnessCore.ComputeWindBackDuration(300f, false, 25f, 3f), Is.EqualTo(3f).Within(1e-4f));
      Assert.That(HarnessCore.ComputeWindBackDuration(50f, true, 25f, 0.6f), Is.EqualTo(0.6f).Within(1e-4f));
      Assert.That(HarnessCore.ComputeWindBackDuration(float.NaN, false, float.NaN, float.NaN), Is.EqualTo(0.05f).Within(1e-4f));
      Assert.That(HarnessCore.ComputeWindBackDuration(10f, true, 25f, float.NaN), Is.EqualTo(3f).Within(1e-4f));
    });
  }

  [TestCase(false, false, HarnessLineInteractAction.PullToHarness)]
  [TestCase(true, false, HarnessLineInteractAction.Disconnect)]
  [TestCase(false, true, HarnessLineInteractAction.Disconnect)]
  [TestCase(true, true, HarnessLineInteractAction.Disconnect)]
  public void ResolveLineInteractAction_MapsUseToPullAndAltOrShiftToDisconnect(
    bool alt,
    bool shiftHeld,
    HarnessLineInteractAction expected)
  {
    Assert.That(HarnessCore.ResolveLineInteractAction(alt, shiftHeld), Is.EqualTo(expected));
  }

  [TestCase(true, 42L, 42L, false, true)]
  [TestCase(true, -42L, -42L, false, true)]
  [TestCase(true, -42L, 42L, false, false)]
  [TestCase(true, 42L, 99L, false, false)]
  [TestCase(true, 0L, 99L, true, true)]
  [TestCase(false, 42L, 42L, true, false)]
  [TestCase(true, 0L, 0L, false, false)]
  public void CanPlayerReleaseHarness_AllowsMatchingPlayerOrSameInstanceWhenActive(
    bool beltActive,
    long beltPlayerId,
    long requestingPlayerId,
    bool isSamePlayerInstance,
    bool expected)
  {
    Assert.That(
      HarnessCore.CanPlayerReleaseHarness(beltActive, beltPlayerId, requestingPlayerId, isSamePlayerInstance),
      Is.EqualTo(expected));
  }

  [Test]
  public void FormatKeyAndShortcutLabel_FormatsReadableModifierAndKeyNames()
  {
    Assert.Multiple(() =>
    {
      Assert.That(HarnessCore.FormatKeyLabel(KeyCode.None), Is.EqualTo(string.Empty));
      Assert.That(HarnessCore.FormatKeyLabel(KeyCode.LeftShift), Is.EqualTo("Shift"));
      Assert.That(HarnessCore.FormatKeyLabel(KeyCode.RightShift), Is.EqualTo("Shift"));
      Assert.That(HarnessCore.FormatKeyLabel(KeyCode.LeftControl), Is.EqualTo("Ctrl"));
      Assert.That(HarnessCore.FormatKeyLabel(KeyCode.RightControl), Is.EqualTo("Ctrl"));
      Assert.That(HarnessCore.FormatKeyLabel(KeyCode.LeftAlt), Is.EqualTo("Alt"));
      Assert.That(HarnessCore.FormatKeyLabel(KeyCode.RightAlt), Is.EqualTo("Alt"));
      Assert.That(HarnessCore.FormatKeyLabel(KeyCode.E), Is.EqualTo("E"));

      Assert.That(HarnessCore.FormatShortcutLabel(KeyboardShortcut.Empty), Is.EqualTo(string.Empty));
      Assert.That(HarnessCore.FormatShortcutLabel(new KeyboardShortcut(KeyCode.E)), Is.EqualTo("E"));
      Assert.That(
        HarnessCore.FormatShortcutLabel(new KeyboardShortcut(KeyCode.E, KeyCode.LeftShift)),
        Is.EqualTo("Shift + E"));
      Assert.That(
        HarnessCore.FormatShortcutLabel(new KeyboardShortcut(KeyCode.W, KeyCode.LeftShift, KeyCode.LeftControl)),
        Is.EqualTo("Shift + Ctrl + W"));
    });
  }

  [TestCase(float.NaN, 2.5f)]
  [TestCase(float.PositiveInfinity, 2.5f)]
  [TestCase(-1f, 0f)]
  [TestCase(2.5f, 2.5f)]
  [TestCase(99f, 10f)]
  public void SanitizeHoverHoldDuration_ClampsAndHandlesNonFinite(float input, float expected)
  {
    Assert.That(HarnessCore.SanitizeHoverHoldDuration(input), Is.EqualTo(expected));
  }

  [Test]
  public void ShouldTriggerGlobalPullHotkey_SupersededWhenLookingAtLine()
  {
    Assert.That(
      HarnessCore.ShouldTriggerGlobalPullHotkey(
        hotkeyEnabled: true,
        beltActive: true,
        isLocalTetheredPlayer: true,
        isWindingBack: false,
        shortcutTriggered: true,
        crouchJumpTriggered: true,
        isLookingAtLine: true),
      Is.False);
  }

  [Test]
  public void StepLineControl_RequiresHoldToActivate_AscendsDescendsWhileHovering_AndDeactivatesInstantly()
  {
    var state = HarnessLineControlState.Default;

    // Ascend/Descend alone from Free do not activate Hover Mode.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, false, true, false, 0.5f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(state.HoverHoldElapsed, Is.Zero);

    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, false, false, true, 0.5f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Free));

    // Hold toggle for 1.5s (< 2.5s default) -> still Free, charging.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, true, false, false, 1.5f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(state.HoverHoldElapsed, Is.EqualTo(1.5f).Within(1e-4f));
    Assert.That(state.ToggleLatched, Is.False);

    // Hold another 1.0s (reaches 2.5s) -> activates Holding and latches.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, true, false, false, 1.0f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Holding));
    Assert.That(state.HoverHoldElapsed, Is.Zero);
    Assert.That(state.ToggleLatched, Is.True);

    // Continuing to hold toggle while latched does NOT deactivate.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, true, false, false, 0.5f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Holding));
    Assert.That(state.ToggleLatched, Is.True);

    // Release toggle -> clears latch, remains Holding.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, false, false, false, 0.05f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Holding));
    Assert.That(state.ToggleLatched, Is.False);

    // While Hover Mode is active, Shift+W ascends and Shift+S descends.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, false, true, false, 0.1f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Ascending));

    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, false, false, true, 0.1f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Descending));

    // Pressing toggle again deactivates Hover Mode INSTANTLY (even with tiny dt) and latches.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, true, false, false, 0.01f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(state.ToggleLatched, Is.True);
    Assert.That(state.HoverHoldElapsed, Is.Zero);

    // Keeping toggle held after deactivation does NOT start charging again until released.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, true, false, false, 3.0f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(state.HoverHoldElapsed, Is.Zero);
  }

  [Test]
  public void StepLineControl_ReleasingBeforeHoldDurationResetsCharge_AndZeroDurationActivatesInstantly()
  {
    var state = HarnessLineControlState.Default;

    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, true, false, false, 1.2f);
    Assert.That(state.HoverHoldElapsed, Is.EqualTo(1.2f).Within(1e-4f));

    // Releasing before 2.5s cancels charge.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, false, false, false, 0.1f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(state.HoverHoldElapsed, Is.Zero);

    // With 0s configured duration, activation is immediate.
    state = HarnessCore.StepLineControl(
      state, true, true, true, false, false, true, false, false, 0.01f, holdDurationSeconds: 0f);
    Assert.That(state.Mode, Is.EqualTo(HarnessSuspensionMode.Holding));
  }

  [Test]
  public void StepLineControl_LookingAtHarnessOrDisabledHotkeys_RespectsPrecedence()
  {
    var ascending = new HarnessLineControlState(HarnessSuspensionMode.Ascending, 0f, false);

    var whileLookingAtHarness = HarnessCore.StepLineControl(
      ascending, true, true, true, false, true, true, true, false, 0.5f);
    Assert.That(whileLookingAtHarness.Mode, Is.EqualTo(HarnessSuspensionMode.Holding));
    Assert.That(whileLookingAtHarness.ToggleLatched, Is.True);

    var freeLookingAtHarness = HarnessCore.StepLineControl(
      HarnessLineControlState.Default, true, true, true, false, true, true, false, false, 3.0f);
    Assert.That(freeLookingAtHarness.Mode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(freeLookingAtHarness.HoverHoldElapsed, Is.Zero);

    var disabled = HarnessCore.StepLineControl(
      ascending, false, true, true, false, false, true, false, false, 0.5f);
    Assert.That(disabled.Mode, Is.EqualTo(HarnessSuspensionMode.Free));

    var nonFinite = HarnessCore.StepLineControl(
      HarnessLineControlState.Default, true, true, true, false, false, true, false, false,
      float.NaN, float.PositiveInfinity);
    Assert.That(nonFinite.Mode, Is.EqualTo(HarnessSuspensionMode.Free));
    Assert.That(nonFinite.HoverHoldElapsed, Is.Zero);
  }

  [Test]
  public void ComputeSuspendedOffset_AscendsToNormalHeightAndDescendsToHarnessLimit()
  {
    var ascended = HarnessCore.ComputeSuspendedOffset(
      new Vector3(0f, -5f, 0f),
      HarnessSuspensionMode.Ascending,
      normalHeightOffsetY: 0.75f,
      maxDistance: 20f,
      climbSpeed: 3f,
      deltaTime: 1f);
    var clampedAscend = HarnessCore.ComputeSuspendedOffset(
      new Vector3(0f, 0.5f, 0f),
      HarnessSuspensionMode.Ascending,
      normalHeightOffsetY: 0.75f,
      maxDistance: 20f,
      climbSpeed: 3f,
      deltaTime: 1f);
    var alreadyAbove = HarnessCore.ComputeSuspendedOffset(
      new Vector3(0f, 2f, 0f),
      HarnessSuspensionMode.Ascending,
      normalHeightOffsetY: 0.75f,
      maxDistance: 20f,
      climbSpeed: 3f,
      deltaTime: 1f);

    var descended = HarnessCore.ComputeSuspendedOffset(
      new Vector3(0f, -2f, 0f),
      HarnessSuspensionMode.Descending,
      normalHeightOffsetY: 0.75f,
      maxDistance: 10f,
      climbSpeed: 3f,
      deltaTime: 1f);
    var clampedDescend = HarnessCore.ComputeSuspendedOffset(
      new Vector3(6f, -7f, 0f),
      HarnessSuspensionMode.Descending,
      normalHeightOffsetY: 0.75f,
      maxDistance: 10f,
      climbSpeed: 5f,
      deltaTime: 1f);
    var beyondHorizLimit = HarnessCore.ComputeSuspendedOffset(
      new Vector3(12f, -1f, 0f),
      HarnessSuspensionMode.Descending,
      normalHeightOffsetY: 0.75f,
      maxDistance: 10f,
      climbSpeed: 3f,
      deltaTime: 1f);
    var alreadyBelowLimit = HarnessCore.ComputeSuspendedOffset(
      new Vector3(0f, -12f, 0f),
      HarnessSuspensionMode.Descending,
      normalHeightOffsetY: 0.75f,
      maxDistance: 10f,
      climbSpeed: 3f,
      deltaTime: 1f);
    var held = HarnessCore.ComputeSuspendedOffset(
      new Vector3(1f, -4f, 2f),
      HarnessSuspensionMode.Holding,
      normalHeightOffsetY: 0.75f,
      maxDistance: 10f,
      climbSpeed: 3f,
      deltaTime: 1f);

    Assert.Multiple(() =>
    {
      Assert.That(ascended.y, Is.EqualTo(-2f).Within(1e-4f));
      Assert.That(clampedAscend.y, Is.EqualTo(0.75f).Within(1e-4f));
      Assert.That(alreadyAbove.y, Is.EqualTo(2f).Within(1e-4f));
      Assert.That(descended.y, Is.EqualTo(-5f).Within(1e-4f));
      Assert.That(clampedDescend.y, Is.EqualTo(-8f).Within(1e-4f));
      Assert.That(beyondHorizLimit.y, Is.EqualTo(-1f).Within(1e-4f));
      Assert.That(alreadyBelowLimit.y, Is.EqualTo(-12f).Within(1e-4f));
      Assert.That(held, Is.EqualTo(new Vector3(1f, -4f, 2f)));
    });
  }

  [Test]
  public void ResolveHarnessAlignment_ResolvesAndSanitizesMaleAndFemaleWorldScale()
  {
    var male = HarnessCore.ResolveHarnessAlignment(
      0,
      Vector3.zero,
      Vector3.zero,
      Vector3.zero,
      Vector3.zero,
      new Vector3(1.2f, 1.1f, 0.9f),
      new Vector3(0.8f, 0.85f, 0.8f));
    var female = HarnessCore.ResolveHarnessAlignment(
      1,
      Vector3.zero,
      Vector3.zero,
      Vector3.zero,
      Vector3.zero,
      new Vector3(1.2f, 1.1f, 0.9f),
      new Vector3(0.8f, 0.85f, 0.8f));
    var sanitized = HarnessCore.ResolveHarnessAlignment(
      1,
      Vector3.zero,
      Vector3.zero,
      Vector3.zero,
      Vector3.zero,
      Vector3.one,
      new Vector3(float.NaN, float.PositiveInfinity, -2f));

    Assert.Multiple(() =>
    {
      Assert.That(male.Scale, Is.EqualTo(new Vector3(1.2f, 1.1f, 0.9f)));
      Assert.That(female.Scale, Is.EqualTo(new Vector3(0.8f, 0.85f, 0.8f)));
      Assert.That(sanitized.Scale, Is.EqualTo(new Vector3(1f, 1f, 0.01f)));
    });
  }

  [TestCase(HarnessSuspensionMode.Free, false)]
  [TestCase(HarnessSuspensionMode.Holding, true)]
  [TestCase(HarnessSuspensionMode.Ascending, true)]
  [TestCase(HarnessSuspensionMode.Descending, true)]
  public void IsHoverModeActive_ReturnsTrueForAllSuspendedModes(
    HarnessSuspensionMode mode,
    bool expected)
  {
    Assert.That(HarnessCore.IsHoverModeActive(mode), Is.EqualTo(expected));
  }

  [Test]
  public void ResolveRopeColor_ReturnsWhiteWhenFreeAndDistinctIndicatorsWhenSuspended()
  {
    var free = HarnessCore.ResolveRopeColor(HarnessSuspensionMode.Free);
    var holding = HarnessCore.ResolveRopeColor(HarnessSuspensionMode.Holding);
    var ascending = HarnessCore.ResolveRopeColor(HarnessSuspensionMode.Ascending);
    var descending = HarnessCore.ResolveRopeColor(HarnessSuspensionMode.Descending);

    Assert.Multiple(() =>
    {
      Assert.That(free, Is.EqualTo(Color.white));
      Assert.That(holding, Is.Not.EqualTo(Color.white));
      Assert.That(ascending, Is.Not.EqualTo(Color.white));
      Assert.That(descending, Is.Not.EqualTo(Color.white));
      Assert.That(ascending, Is.Not.EqualTo(descending));
      Assert.That(holding, Is.Not.EqualTo(ascending));
    });
  }

  [Test]
  public void FormatLineHoverText_WhenFree_ReturnsBaseTextUnchanged()
  {
    const string baseText = "[E] Pull back to harness";

    Assert.Multiple(() =>
    {
      Assert.That(
        HarnessCore.FormatLineHoverText(baseText, HarnessSuspensionMode.Free, "Shift + E"),
        Is.EqualTo(baseText));
      Assert.That(
        HarnessCore.FormatLineHoverText(null, HarnessSuspensionMode.Free, "Shift + E"),
        Is.EqualTo(string.Empty));
    });
  }

  [Test]
  public void FormatLineHoverText_WhenSuspended_ShowsHoverStateAndToggleKey()
  {
    const string baseText = "[E] Pull back to harness";

    var holding = HarnessCore.FormatLineHoverText(
      baseText, HarnessSuspensionMode.Holding, "Shift + E");
    var ascending = HarnessCore.FormatLineHoverText(
      baseText, HarnessSuspensionMode.Ascending, "Shift + E");
    var descending = HarnessCore.FormatLineHoverText(
      baseText, HarnessSuspensionMode.Descending, "Shift + E");
    var noKeyEmptyBase = HarnessCore.FormatLineHoverText(
      string.Empty, HarnessSuspensionMode.Holding, string.Empty);

    Assert.Multiple(() =>
    {
      Assert.That(holding, Does.Contain("Hover Mode: Holding"));
      Assert.That(holding, Does.Contain("Shift + E"));
      Assert.That(holding, Does.EndWith(baseText));

      Assert.That(ascending, Does.Contain("Hover Mode: Ascending"));
      Assert.That(ascending, Does.Contain("Shift + E"));

      Assert.That(descending, Does.Contain("Hover Mode: Descending"));
      Assert.That(descending, Does.Contain("Shift + E"));

      Assert.That(noKeyEmptyBase, Does.Contain("Hover Mode: Holding"));
      Assert.That(noKeyEmptyBase, Does.Not.Contain("Press ["));
    });
  }

  [Test]
  public void ResolveHarnessPopupState_CoversChargingActiveDeactivatingCanceledAndDetached()
  {
    var free = HarnessLineControlState.Default;
    var charging = new HarnessLineControlState(HarnessSuspensionMode.Free, 1.2f, false);
    var holding = new HarnessLineControlState(HarnessSuspensionMode.Holding, 0f, true);
    var ascending = new HarnessLineControlState(HarnessSuspensionMode.Ascending, 0f, false);
    var descending = new HarnessLineControlState(HarnessSuspensionMode.Descending, 0f, false);

    var detached = HarnessCore.ResolveHarnessPopupState(
      false, false, holding, free, 2.5f, "Shift + E", "Shift + W", "Shift + S");
    var chargePopup = HarnessCore.ResolveHarnessPopupState(
      true, true, free, charging, 2.5f, "Shift + E", "Shift + W", "Shift + S");
    var canceledCharge = HarnessCore.ResolveHarnessPopupState(
      true, true, charging, free, 2.5f, "Shift + E", "Shift + W", "Shift + S");
    var holdPopup = HarnessCore.ResolveHarnessPopupState(
      true, true, charging, holding, 2.5f, "Shift + E", "Shift + W", "Shift + S");
    var ascendPopup = HarnessCore.ResolveHarnessPopupState(
      true, true, holding, ascending, 2.5f, "Shift + E", "Shift + W", "Shift + S");
    var descendPopup = HarnessCore.ResolveHarnessPopupState(
      true, true, holding, descending, 2.5f, "Shift + E", "Shift + W", "Shift + S");
    var deactivated = HarnessCore.ResolveHarnessPopupState(
      true, true, holding, free, 2.5f, "Shift + E", "Shift + W", "Shift + S");
    var steadyFree = HarnessCore.ResolveHarnessPopupState(
      true, true, free, free, 2.5f, "Shift + E", "Shift + W", "Shift + S");
    var fallbackDefaults = HarnessCore.ResolveHarnessPopupState(
      true, true, holding, free, float.NaN, "", "", "", deactivateFadeSeconds: float.NaN);

    Assert.Multiple(() =>
    {
      Assert.That(detached.Directive, Is.EqualTo(HarnessPopupDirective.Hide));

      Assert.That(chargePopup.Directive, Is.EqualTo(HarnessPopupDirective.ShowPersistent));
      Assert.That(chargePopup.Message, Is.EqualTo("Hover Mode (1.2s / 2.5s)"));
      Assert.That(chargePopup.FadeDurationSeconds, Is.Zero);

      Assert.That(canceledCharge.Directive, Is.EqualTo(HarnessPopupDirective.Hide));

      Assert.That(holdPopup.Directive, Is.EqualTo(HarnessPopupDirective.ShowPersistent));
      Assert.That(holdPopup.Message, Does.Contain("Hover Mode: Holding"));
      Assert.That(holdPopup.Message, Does.Contain("[Shift + W] Up | [Shift + S] Down | [Shift + E] Release"));

      Assert.That(ascendPopup.Directive, Is.EqualTo(HarnessPopupDirective.ShowPersistent));
      Assert.That(ascendPopup.Message, Does.Contain("Hover Mode: Ascending"));

      Assert.That(descendPopup.Directive, Is.EqualTo(HarnessPopupDirective.ShowPersistent));
      Assert.That(descendPopup.Message, Does.Contain("Hover Mode: Descending"));

      Assert.That(deactivated.Directive, Is.EqualTo(HarnessPopupDirective.ShowTransient));
      Assert.That(deactivated.Message, Is.EqualTo("Hover Mode: Off"));
      Assert.That(deactivated.FadeDurationSeconds, Is.EqualTo(HarnessCore.DefaultHoverDeactivateFadeSeconds));

      Assert.That(steadyFree.Directive, Is.EqualTo(HarnessPopupDirective.KeepTransient));
      Assert.That(fallbackDefaults.FadeDurationSeconds, Is.EqualTo(HarnessCore.DefaultHoverDeactivateFadeSeconds));
    });
  }

  [Test]
  public void ComputePopupWorldPosition_AppliesDefaultAndCustomOffsetAndSanitizesNaN()
  {
    var defaultPos = HarnessCore.ComputePopupWorldPosition(new Vector3(1f, 2f, 3f));
    var customPos = HarnessCore.ComputePopupWorldPosition(
      new Vector3(1f, 2f, 3f), new Vector3(0.5f, 1f, -0.5f));
    var sanitized = HarnessCore.ComputePopupWorldPosition(
      new Vector3(float.NaN, 2f, float.PositiveInfinity),
      new Vector3(0f, float.NaN, 1f));

    Assert.Multiple(() =>
    {
      Assert.That(defaultPos, Is.EqualTo(new Vector3(1f, 2f, 3f) + HarnessCore.DefaultHoverPopupOffset));
      Assert.That(customPos, Is.EqualTo(new Vector3(1.5f, 3f, 2.5f)));
      Assert.That(sanitized, Is.EqualTo(new Vector3(0f, 2f, 1f)));
    });
  }

  [Test]
  public void ComputeLineColliderSegment_TrimsAnchorClearanceAndDisablesWhenTooShort()
  {
    var segment = HarnessCore.ComputeLineColliderSegment(
      new Vector3(0f, 0f, 0f),
      new Vector3(0f, 0f, 2.35f),
      anchorClearance: 0.35f,
      minInteractiveLength: 0.25f);
    var tooShort = HarnessCore.ComputeLineColliderSegment(
      Vector3.zero,
      new Vector3(0f, 0f, 0.5f),
      anchorClearance: 0.35f,
      minInteractiveLength: 0.25f);
    var zeroLength = HarnessCore.ComputeLineColliderSegment(Vector3.zero, Vector3.zero);

    Assert.Multiple(() =>
    {
      Assert.That(segment.Enabled, Is.True);
      Assert.That(segment.Length, Is.EqualTo(2.0f).Within(1e-4f));
      Assert.That(segment.Center.z, Is.EqualTo(1.35f).Within(1e-4f));
      Assert.That(tooShort.Enabled, Is.False);
      Assert.That(zeroLength.Enabled, Is.False);
    });
  }

  [Test]
  public void HasValidVehicleBounds_RejectsEmptyAndNonFiniteBounds()
  {
    Assert.Multiple(() =>
    {
      Assert.That(HarnessCore.HasValidVehicleBounds(new Bounds(Vector3.zero, new Vector3(8f, 4f, 24f))), Is.True);
      Assert.That(HarnessCore.HasValidVehicleBounds(new Bounds(Vector3.zero, Vector3.zero)), Is.False);
      Assert.That(HarnessCore.HasValidVehicleBounds(new Bounds(new Vector3(float.NaN, 0f, 0f), new Vector3(6f, 6f, 6f))), Is.False);
      Assert.That(HarnessCore.HasValidVehicleBounds(new Bounds(new Vector3(0f, float.PositiveInfinity, 0f), new Vector3(6f, 6f, 6f))), Is.False);
      Assert.That(HarnessCore.HasValidVehicleBounds(new Bounds(Vector3.zero, new Vector3(float.NaN, 6f, 6f))), Is.False);
      Assert.That(HarnessCore.HasValidVehicleBounds(new Bounds(Vector3.zero, new Vector3(6f, float.PositiveInfinity, 6f))), Is.False);
    });
  }

  [Test]
  public void ComputeDistanceBeyondVehicleBounds_MeasuresDistanceFromBoxSurface()
  {
    var bounds = new Bounds(Vector3.zero, new Vector3(8f, 4f, 24f));

    var insideDist = HarnessCore.ComputeDistanceBeyondVehicleBounds(
      new Vector3(0f, 0f, -11f),
      bounds,
      out var insideClosest);
    var outsideDist = HarnessCore.ComputeDistanceBeyondVehicleBounds(
      new Vector3(0f, 0f, -15f),
      bounds,
      out var outsideClosest);
    var invalidDist = HarnessCore.ComputeDistanceBeyondVehicleBounds(
      new Vector3(3f, 4f, 5f),
      new Bounds(Vector3.zero, Vector3.zero),
      out var invalidClosest);

    Assert.Multiple(() =>
    {
      Assert.That(insideDist, Is.Zero);
      Assert.That(insideClosest, Is.EqualTo(new Vector3(0f, 0f, -11f)));
      Assert.That(outsideDist, Is.EqualTo(3f).Within(1e-4f));
      Assert.That(outsideClosest, Is.EqualTo(new Vector3(0f, 0f, -12f)));
      Assert.That(invalidDist, Is.Zero);
      Assert.That(invalidClosest, Is.EqualTo(new Vector3(3f, 4f, 5f)));
    });
  }
}
