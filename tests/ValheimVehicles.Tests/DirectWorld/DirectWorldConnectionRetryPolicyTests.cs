using System;
using DirectWorld;
using NUnit.Framework;

namespace ValheimVehicles.Tests.DirectWorld;

[TestFixture]
public class DirectWorldConnectionRetryPolicyTests
{
  [Test]
  public void DefaultSchedule_StartsImmediatelyThenEscalatesBackoffAndBails()
  {
    var policy = new DirectWorldConnectionRetryPolicy();

    Assert.That(policy.BackoffSeconds, Is.EqualTo(new[] { 5f, 10f, 15f, 30f, 60f, 120f }));
    Assert.That(policy.MaxAttempts, Is.EqualTo(7));
    Assert.That(policy.AttemptCount, Is.EqualTo(0));
    Assert.That(policy.IsExhausted, Is.False);

    var expectedDelays = new[] { 0f, 5f, 10f, 15f, 30f, 60f, 120f };
    for (var i = 0; i < expectedDelays.Length; i++)
    {
      var allowed = policy.TryConsumeNextDelay(out var delaySeconds);
      Assert.That(allowed, Is.True, $"Attempt {i + 1} should be allowed.");
      Assert.That(delaySeconds, Is.EqualTo(expectedDelays[i]));
      Assert.That(policy.AttemptCount, Is.EqualTo(i + 1));
    }

    Assert.That(policy.IsExhausted, Is.True);
    Assert.That(policy.TryConsumeNextDelay(out var exhaustedDelay), Is.False);
    Assert.That(exhaustedDelay, Is.EqualTo(0f));
    Assert.That(policy.AttemptCount, Is.EqualTo(7));
  }

  [Test]
  public void Reset_RestartsAttemptsFromImmediateConnect()
  {
    var policy = new DirectWorldConnectionRetryPolicy(new[] { 5f, 10f });

    Assert.That(policy.TryConsumeNextDelay(out var firstDelay), Is.True);
    Assert.That(firstDelay, Is.EqualTo(0f));
    Assert.That(policy.TryConsumeNextDelay(out var secondDelay), Is.True);
    Assert.That(secondDelay, Is.EqualTo(5f));

    policy.Reset();

    Assert.That(policy.AttemptCount, Is.EqualTo(0));
    Assert.That(policy.IsExhausted, Is.False);
    Assert.That(policy.TryConsumeNextDelay(out var afterResetDelay), Is.True);
    Assert.That(afterResetDelay, Is.EqualTo(0f));
  }

  [TestCase(-1f)]
  [TestCase(float.NaN)]
  [TestCase(float.PositiveInfinity)]
  [TestCase(float.NegativeInfinity)]
  public void Constructor_RejectsInvalidBackoffValues(float invalidDelay)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      new DirectWorldConnectionRetryPolicy(new[] { 5f, invalidDelay }));
  }
}
