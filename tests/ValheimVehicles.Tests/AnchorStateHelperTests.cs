using NUnit.Framework;
using ValheimVehicles.Helpers;

namespace ValheimVehicles.Tests;

[TestFixture]
public class AnchorStateHelperTests
{
  [Test]
  public void ShouldSuppressAnchorWriteDuringInit_SuppressesUntilActivationCompletes()
  {
    Assert.That(AnchorStateHelper.ShouldSuppressAnchorWriteDuringInit(false), Is.True);
    Assert.That(AnchorStateHelper.ShouldSuppressAnchorWriteDuringInit(true), Is.False);
  }

  [Test]
  public void ShouldReleaseAnchorOnLastAnchorRemoved_ReleasesOnlyOnRealLastAnchorDeletion()
  {
    Assert.That(
      AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(
        isInitialActivationComplete: true,
        isForceDisableInit: false,
        isRemovedPieceZdoDestroyed: true,
        isVehicleAnchored: true,
        remainingAnchorCount: 0,
        pendingPieceCount: 0),
      Is.True);

    // Zone streaming unload (ZDO still alive in ZDOMan)
    Assert.That(
      AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(true, false, false, true, 0, 0),
      Is.False);

    // Incomplete initial load
    Assert.That(
      AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(false, false, true, true, 0, 0),
      Is.False);

    // Scene teardown
    Assert.That(
      AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(true, true, true, true, 0, 0),
      Is.False);

    // Not anchored
    Assert.That(
      AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(true, false, true, false, 0, 0),
      Is.False);

    // Another anchor still present
    Assert.That(
      AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(true, false, true, true, 1, 0),
      Is.False);

    // Pending pieces still activating
    Assert.That(
      AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(true, false, true, true, 0, 2),
      Is.False);
  }

  [Test]
  public void ShouldLiftAnchorOnSpeedChange_OnlyWhenAnchoredConfiguredAndNonStopSpeed()
  {
    const int stopSpeed = 0;
    const int slowSpeed = 1;

    Assert.That(AnchorStateHelper.ShouldLiftAnchorOnSpeedChange(true, true, slowSpeed, stopSpeed), Is.True);
    Assert.That(AnchorStateHelper.ShouldLiftAnchorOnSpeedChange(true, true, stopSpeed, stopSpeed), Is.False);
    Assert.That(AnchorStateHelper.ShouldLiftAnchorOnSpeedChange(true, false, slowSpeed, stopSpeed), Is.False);
    Assert.That(AnchorStateHelper.ShouldLiftAnchorOnSpeedChange(false, true, slowSpeed, stopSpeed), Is.False);
  }

  [Test]
  public void MultiAnchorReeling_PreservesIndependentReelingUntilAllAnchorsRecover()
  {
    Assert.That(AnchorStateHelper.ShouldBroadcastRecoveredToVehicle(anyOtherAnchorStillReeling: true), Is.False);
    Assert.That(AnchorStateHelper.ShouldBroadcastRecoveredToVehicle(anyOtherAnchorStillReeling: false), Is.True);

    Assert.That(
      AnchorStateHelper.ShouldApplyVehicleAnchorStateToComponent(
        isVehicleStateRecovered: true,
        isComponentCurrentlyReeling: true),
      Is.False);
    Assert.That(
      AnchorStateHelper.ShouldApplyVehicleAnchorStateToComponent(
        isVehicleStateRecovered: true,
        isComponentCurrentlyReeling: false),
      Is.True);
    Assert.That(
      AnchorStateHelper.ShouldApplyVehicleAnchorStateToComponent(
        isVehicleStateRecovered: false,
        isComponentCurrentlyReeling: true),
      Is.True);
  }

  [Test]
  public void AnchorHelmInputQueue_ConsumesOnceWithinWindowWhenControlArrives()
  {
    var queue = new AnchorHelmInputQueue(5f);
    Assert.That(queue.HasPending, Is.False);
    Assert.That(queue.TryConsume(10f, true, true, true), Is.False);

    queue.Queue(10f);
    Assert.That(queue.HasPending, Is.True);

    // Still waiting for handoff
    Assert.That(queue.TryConsume(11f, true, true, false), Is.False);
    Assert.That(queue.HasPending, Is.True);

    // Control arrives within 5s window -> consumes once
    Assert.That(queue.TryConsume(12.5f, true, true, true), Is.True);
    Assert.That(queue.HasPending, Is.False);
    Assert.That(queue.TryConsume(12.6f, true, true, true), Is.False);
  }

  [Test]
  public void AnchorHelmInputQueue_ExpiresAfterWindowOrContextChange()
  {
    var queue = new AnchorHelmInputQueue(5f);
    queue.Queue(10f);
    Assert.That(queue.TryConsume(15.1f, true, true, true), Is.False);
    Assert.That(queue.HasPending, Is.False);

    queue.Queue(20f);
    Assert.That(queue.TryConsume(21f, canAnchor: false, isPlayerAttachedToHelm: true, hasControllingPlayer: true), Is.False);
    Assert.That(queue.HasPending, Is.False);

    queue.Queue(20f);
    Assert.That(queue.TryConsume(21f, canAnchor: true, isPlayerAttachedToHelm: false, hasControllingPlayer: true), Is.False);
    Assert.That(queue.HasPending, Is.False);

    queue.Queue(20f);
    Assert.That(queue.TryConsume(19f, true, true, true), Is.False);
    Assert.That(queue.HasPending, Is.False);
  }

  [Test]
  public void AnchorHelmInputQueue_HandlesInvalidWindowAndNonFiniteTimesSafely()
  {
    var queue = new AnchorHelmInputQueue(-1f);
    queue.Queue(float.NaN);
    Assert.That(queue.HasPending, Is.False);

    queue.Queue(10f);
    Assert.That(queue.TryConsume(float.PositiveInfinity, true, true, true), Is.False);
    Assert.That(queue.HasPending, Is.False);

    queue.Queue(10f);
    Assert.That(queue.TryConsume(14.9f, true, true, true), Is.True);
  }
}
