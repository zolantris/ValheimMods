using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Services;
using State = ValheimVehicles.Components.BoardingRampComponent.BoardingRampState;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class BoardingRampAndPierTests
{
  [TestCase(State.Closed, State.Closed, State.Closed)]
  [TestCase(State.Open, State.Closed, State.Closing)]
  [TestCase(State.Open, State.Closing, State.Closing)]
  [TestCase(State.Closed, State.Open, State.Opening)]
  [TestCase(State.Closed, State.Opening, State.Opening)]
  [TestCase(State.Closed, (State)99, State.Closed)]
  public void MapRemoteState_MapsTransitionsCorrectly(State current, State remote, State expected)
  {
    Assert.That(BoardingRampCore.MapRemoteState(current, remote), Is.EqualTo(expected));
  }

  [TestCase(State.Open, State.Closing)]
  [TestCase(State.Opening, State.Closing)]
  [TestCase(State.Closed, State.Opening)]
  [TestCase(State.Closing, State.Opening)]
  [TestCase((State)99, (State)99)]
  public void ToggleState_FlipsBetweenOpeningAndClosing(State current, State expected)
  {
    Assert.That(BoardingRampCore.ToggleState(current), Is.EqualTo(expected));
  }

  [TestCase(State.Open, "$mb_boarding_ramp_retract")]
  [TestCase(State.Opening, "$mb_boarding_ramp_retract")]
  [TestCase(State.Closed, "$mb_boarding_ramp_extend")]
  [TestCase(State.Closing, "$mb_boarding_ramp_extend")]
  public void GetHoverActionLocalizationKey_ReturnsExpectedKey(State state, string expected)
  {
    Assert.That(BoardingRampCore.GetHoverActionLocalizationKey(state), Is.EqualTo(expected));
  }

  [Test]
  public void StepProgress_OpeningAndClosing_ClampsAndTransitionsAtBounds()
  {
    var state = State.Opening;
    var progress = 0f;

    // 4 segments * 0.5s = 2.0s total duration
    BoardingRampCore.StepProgress(ref state, ref progress, 1.0f, 0.5f, 4);
    Assert.That(state, Is.EqualTo(State.Opening));
    Assert.That(progress, Is.EqualTo(0.5f).Within(1e-5f));

    BoardingRampCore.StepProgress(ref state, ref progress, 1.5f, 0.5f, 4);
    Assert.That(state, Is.EqualTo(State.Open));
    Assert.That(progress, Is.EqualTo(1f).Within(1e-5f));

    // Idle state (Open) does not change progress
    BoardingRampCore.StepProgress(ref state, ref progress, 1.0f, 0.5f, 4);
    Assert.That(state, Is.EqualTo(State.Open));
    Assert.That(progress, Is.EqualTo(1f));

    // Closing back down
    state = State.Closing;
    BoardingRampCore.StepProgress(ref state, ref progress, 1.0f, 0.5f, 4);
    Assert.That(state, Is.EqualTo(State.Closing));
    Assert.That(progress, Is.EqualTo(0.5f).Within(1e-5f));

    BoardingRampCore.StepProgress(ref state, ref progress, 2.0f, 0.5f, 4);
    Assert.That(state, Is.EqualTo(State.Closed));
    Assert.That(progress, Is.EqualTo(0f).Within(1e-5f));
  }

  [Test]
  public void StepProgress_NonPositiveDeltaOrDuration_IsNoOp()
  {
    var state = State.Opening;
    var progress = 0.25f;

    BoardingRampCore.StepProgress(ref state, ref progress, 0f, 0.5f, 4);
    BoardingRampCore.StepProgress(ref state, ref progress, 1f, 0f, 4);
    BoardingRampCore.StepProgress(ref state, ref progress, 1f, 0.5f, 0);

    Assert.That(state, Is.EqualTo(State.Opening));
    Assert.That(progress, Is.EqualTo(0.25f));
  }

  [Test]
  public void ShouldTiltUpForClose_TiltsUpOnlyNearFullyClosed()
  {
    Assert.That(BoardingRampCore.ShouldTiltUpForClose(0.5f, 4), Is.False);
    Assert.That(BoardingRampCore.ShouldTiltUpForClose(0.25f, 4), Is.False);
    Assert.That(BoardingRampCore.ShouldTiltUpForClose(0.1f, 4), Is.True);
    Assert.That(BoardingRampCore.ShouldTiltUpForClose(0.5f, 0), Is.True);
  }

  [Test]
  public void ComputeOpenTargetDirection_AndSpeed_ProduceFiniteClampedValues()
  {
    var dir = BoardingRampCore.ComputeOpenTargetDirection(
      Vector3.zero, new Vector3(0f, -1f, 10f), 1f, 0.05f, 4);

    Assert.That(dir.magnitude, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(dir.z, Is.GreaterThan(0.9f));
    Assert.That(dir.y, Is.LessThan(0f));

    Assert.That(BoardingRampCore.ComputeOpenRotationSpeed(0f), Is.EqualTo(0f));
    Assert.That(BoardingRampCore.ComputeOpenRotationSpeed(10f), Is.EqualTo(50f).Within(1e-4f));
    Assert.That(BoardingRampCore.ComputeOpenRotationSpeed(90f), Is.EqualTo(BoardingRampCore.MaxOpenRotationSpeed).Within(1e-4f));
  }

  [Test]
  public void ComputeWinchPitchDegrees_AndSegmentGeometry_ReturnExpectedValues()
  {
    Assert.That(BoardingRampCore.ComputeWinchPitchDegrees(0.5f, 4), Is.EqualTo(2000f).Within(1e-4f));

    Assert.That(BoardingRampCore.ComputeSegmentLocalPosition(0, 4, 0.5f, 0.05f, 2f, 0.2f), Is.EqualTo(Vector3.zero));
    var seg2 = BoardingRampCore.ComputeSegmentLocalPosition(2, 4, 0.5f, 0.05f, 2f, 0.2f);
    Assert.That(seg2.x, Is.EqualTo(0f));
    Assert.That(seg2.y, Is.EqualTo(-0.1f).Within(1e-5f));
    Assert.That(seg2.z, Is.EqualTo(3.6f).Within(1e-5f));

    var scale = BoardingRampCore.ComputeSegmentScale(3);
    Assert.That(scale, Is.EqualTo(new Vector3(1.0003f, 1.0003f, 1.0003f)));
  }

  [Test]
  public void PierSegmentMath_ComputesWorldYCountAndLocalPositions()
  {
    Assert.That(PierSegmentMath.ComputePierWorldY(30f, 1.5f), Is.EqualTo(31.5f).Within(1e-5f));
    Assert.That(PierSegmentMath.ComputeSegmentCount(0f, 2f), Is.EqualTo(0));
    Assert.That(PierSegmentMath.ComputeSegmentCount(10f, 0f), Is.EqualTo(0));
    Assert.That(PierSegmentMath.ComputeSegmentCount(-5f, 2f), Is.EqualTo(0));
    Assert.That(PierSegmentMath.ComputeSegmentCount(5.1f, 2f), Is.EqualTo(3));

    var pos0 = PierSegmentMath.ComputeSegmentLocalPosition(0, 2.5f);
    var pos2 = PierSegmentMath.ComputeSegmentLocalPosition(2, 2.5f);
    Assert.That(pos0, Is.EqualTo(new Vector3(0f, -2.5f, 0f)));
    Assert.That(pos2, Is.EqualTo(new Vector3(0f, -7.5f, 0f)));
  }
}
