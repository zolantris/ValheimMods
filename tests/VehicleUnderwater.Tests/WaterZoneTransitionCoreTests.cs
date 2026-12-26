using System;
using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests;

[TestFixture]
public class WaterZoneTransitionCoreTests
{
  [Test]
  public void ScheduleAndCancelPendingExit_ManagesGracePeriod()
  {
    var core = new WaterZoneTransitionCore<int>();

    core.SchedulePendingExit(42, now: 10f, graceSeconds: 0.15f);
    Assert.That(core.PendingCount, Is.EqualTo(1));
    Assert.That(core.HasPendingExit(42), Is.True);
    Assert.That(core.IsInGracePeriod(42, now: 10.10f), Is.True);
    Assert.That(core.IsInGracePeriod(42, now: 10.15f), Is.False);

    Assert.That(core.CancelPendingExit(42), Is.True);
    Assert.That(core.CancelPendingExit(42), Is.False);
    Assert.That(core.PendingCount, Is.EqualTo(0));
    Assert.That(core.IsInGracePeriod(42, now: 10.05f), Is.False);
  }

  [Test]
  public void CollectExpired_RemovesOnlyExpiredEntriesAndReusesBuffer()
  {
    var core = new WaterZoneTransitionCore<int>();
    var buffer = new List<int> { 999 };

    // Empty collection clears caller buffer and returns 0.
    Assert.That(core.CollectExpired(10f, buffer), Is.EqualTo(0));
    Assert.That(buffer, Is.Empty);

    core.SchedulePendingExit(1, now: 10f, graceSeconds: 0.10f);
    core.SchedulePendingExit(2, now: 10f, graceSeconds: 0.30f);

    var expiredCount = core.CollectExpired(10.15f, buffer);
    Assert.That(expiredCount, Is.EqualTo(1));
    Assert.That(buffer, Is.EqualTo(new[] { 1 }));
    Assert.That(core.HasPendingExit(1), Is.False);
    Assert.That(core.HasPendingExit(2), Is.True);

    core.Clear();
    Assert.That(core.PendingCount, Is.EqualTo(0));
  }

  [Test]
  public void SchedulePendingExit_SanitizesNegativeAndNonFiniteGraceSeconds()
  {
    var core = new WaterZoneTransitionCore<int>();
    var buffer = new List<int>();

    core.SchedulePendingExit(1, now: 5f, graceSeconds: -1f);
    core.SchedulePendingExit(2, now: 5f, graceSeconds: float.NaN);
    core.SchedulePendingExit(3, now: 5f, graceSeconds: float.PositiveInfinity);

    Assert.That(core.CollectExpired(5f, buffer), Is.EqualTo(3));
    Assert.That(core.PendingCount, Is.EqualTo(0));
  }

  [Test]
  public void CollectExpired_ThrowsOnNullBuffer()
  {
    var core = new WaterZoneTransitionCore<int>();
    Assert.Throws<ArgumentNullException>(() => core.CollectExpired(0f, null!));
  }
}
