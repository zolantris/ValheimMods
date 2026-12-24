using NUnit.Framework;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class SwivelLoopCoreTests
{
  [TestCase(SwivelLoopMode.None, SwivelLoopMode.None)]
  [TestCase(SwivelLoopMode.Infinite, SwivelLoopMode.Infinite)]
  [TestCase(SwivelLoopMode.MaxLoops, SwivelLoopMode.MaxLoops)]
  [TestCase((SwivelLoopMode)99, SwivelLoopMode.None)]
  public void NormalizeLoopMode_HandlesValidAndInvalidValues(SwivelLoopMode input, SwivelLoopMode expected)
  {
    Assert.That(SwivelLoopCore.NormalizeLoopMode(input), Is.EqualTo(expected));
  }

  [TestCase(SwivelLoopDelayMode.Instant, SwivelLoopDelayMode.Instant)]
  [TestCase(SwivelLoopDelayMode.Delayed, SwivelLoopDelayMode.Delayed)]
  [TestCase((SwivelLoopDelayMode)99, SwivelLoopDelayMode.Instant)]
  public void NormalizeDelayMode_HandlesValidAndInvalidValues(SwivelLoopDelayMode input, SwivelLoopDelayMode expected)
  {
    Assert.That(SwivelLoopCore.NormalizeDelayMode(input), Is.EqualTo(expected));
  }

  [TestCase(-5, SwivelLoopCore.DefaultMaxLoops)]
  [TestCase(0, SwivelLoopCore.DefaultMaxLoops)]
  [TestCase(1, 1)]
  [TestCase(12, 12)]
  [TestCase(500, SwivelLoopCore.MaxMaxLoops)]
  public void NormalizeMaxLoops_ClampsToValidBounds(int input, int expected)
  {
    Assert.That(SwivelLoopCore.NormalizeMaxLoops(input), Is.EqualTo(expected));
  }

  [TestCase(float.NaN, SwivelLoopCore.DefaultDelaySeconds)]
  [TestCase(float.PositiveInfinity, SwivelLoopCore.DefaultDelaySeconds)]
  [TestCase(0f, SwivelLoopCore.DefaultDelaySeconds)]
  [TestCase(-3f, SwivelLoopCore.DefaultDelaySeconds)]
  [TestCase(0.01f, SwivelLoopCore.MinDelaySeconds)]
  [TestCase(2.5f, 2.5f)]
  [TestCase(120f, SwivelLoopCore.MaxDelaySeconds)]
  public void NormalizeDelaySeconds_ClampsAndHandlesNonFiniteInputs(float input, float expected)
  {
    Assert.That(SwivelLoopCore.NormalizeDelaySeconds(input), Is.EqualTo(expected));
  }

  [Test]
  public void ResolveEffectiveDelaySeconds_ReturnsZeroForInstantAndClampedForDelayed()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelLoopCore.ResolveEffectiveDelaySeconds(SwivelLoopDelayMode.Instant, 5f), Is.EqualTo(0f));
      Assert.That(SwivelLoopCore.ResolveEffectiveDelaySeconds(SwivelLoopDelayMode.Delayed, 5f), Is.EqualTo(5f));
      Assert.That(SwivelLoopCore.ResolveEffectiveDelaySeconds(SwivelLoopDelayMode.Delayed, -1f), Is.EqualTo(SwivelLoopCore.DefaultDelaySeconds));
    });
  }

  [Test]
  public void LoopSession_NoneMode_ReturnsNull()
  {
    var session = SwivelLoopSession.TryCreate(SwivelLoopMode.None, 3, MotionState.AtStart, out var firstLeg);

    Assert.Multiple(() =>
    {
      Assert.That(session, Is.Null);
      Assert.That(firstLeg, Is.EqualTo(MotionState.ToTarget));
    });
  }

  [Test]
  public void LoopSession_MaxLoops_CompletesExactRoundTripsAndReversesEveryLeg()
  {
    // 2 loops = 4 legs: ToTarget -> ToStart -> ToTarget -> ToStart -> stop at AtStart.
    var session = SwivelLoopSession.TryCreate(SwivelLoopMode.MaxLoops, 2, MotionState.AtStart, out var firstLeg);
    Assert.That(session, Is.Not.Null);
    Assert.That(firstLeg, Is.EqualTo(MotionState.ToTarget));
    Assert.That(session!.IsActive, Is.True);
    Assert.That(session.MaxLoops, Is.EqualTo(2));
    Assert.That(session.RemainingLegs, Is.EqualTo(4));

    // Leg 1 finished at AtTarget -> reverse to ToStart
    Assert.That(session.TryAdvanceAfterLegCompleted(MotionState.AtTarget, out var leg2), Is.True);
    Assert.That(leg2, Is.EqualTo(MotionState.ToStart));
    Assert.That(session.RemainingLegs, Is.EqualTo(3));

    // Leg 2 finished at AtStart -> reverse to ToTarget
    Assert.That(session.TryAdvanceAfterLegCompleted(MotionState.AtStart, out var leg3), Is.True);
    Assert.That(leg3, Is.EqualTo(MotionState.ToTarget));
    Assert.That(session.RemainingLegs, Is.EqualTo(2));

    // Leg 3 finished at AtTarget -> reverse to ToStart
    Assert.That(session.TryAdvanceAfterLegCompleted(MotionState.AtTarget, out var leg4), Is.True);
    Assert.That(leg4, Is.EqualTo(MotionState.ToStart));
    Assert.That(session.RemainingLegs, Is.EqualTo(1));

    // Leg 4 finished at AtStart -> loop session complete
    Assert.That(session.TryAdvanceAfterLegCompleted(MotionState.AtStart, out var doneState), Is.False);
    Assert.That(doneState, Is.EqualTo(MotionState.AtStart));
    Assert.That(session.IsActive, Is.False);

    // Subsequent calls remain stopped cleanly.
    Assert.That(session.TryAdvanceAfterLegCompleted(MotionState.AtStart, out _), Is.False);
  }

  [Test]
  public void LoopSession_InfiniteMode_AlternatesIndefinitely()
  {
    var session = SwivelLoopSession.TryCreate(SwivelLoopMode.Infinite, 1, MotionState.AtStart, out var currentLeg);
    Assert.That(session, Is.Not.Null);
    Assert.That(currentLeg, Is.EqualTo(MotionState.ToTarget));

    for (var i = 0; i < 20; i++)
    {
      var expectedRest = currentLeg == MotionState.ToTarget ? MotionState.AtTarget : MotionState.AtStart;
      var expectedNext = expectedRest == MotionState.AtTarget ? MotionState.ToStart : MotionState.ToTarget;

      Assert.That(session!.IsActive, Is.True);
      Assert.That(session.TryAdvanceAfterLegCompleted(expectedRest, out var nextLeg), Is.True);
      Assert.That(nextLeg, Is.EqualTo(expectedNext));
      currentLeg = nextLeg;
    }
  }
}
