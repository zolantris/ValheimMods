using System.Collections.Generic;
using NUnit.Framework;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Debug;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class DebugSafeTimerTests
{
  private float _dt;

  [SetUp]
  public void SetUp()
  {
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (_, _) => {};
    _dt = 0.5f;
    DebugSafeTimer.DeltaTimeProvider = () => _dt;
  }

  [TearDown]
  public void TearDown()
  {
    DebugSafeTimer.DeltaTimeProvider = () => UnityEngine.Time.deltaTime;
    LoggerProvider.ResetForTesting();
  }

  [Test]
  public void StartNew_And_Lifecycle_TracksElapsedAndAutoExpires()
  {
    var list = new List<DebugSafeTimer>();
    // Empty list is a no-op
    DebugSafeTimer.UpdateTimersFromList(list);

    var timer = DebugSafeTimer.StartNew(list);
    Assert.That(list, Contains.Item(timer));

    // Also include a null entry to verify null cleanup
    list.Add(null!);
    DebugSafeTimer.UpdateTimersFromList(list);
    Assert.That(list, Has.Count.EqualTo(1));
    Assert.That(timer.ElapsedMilliseconds, Is.EqualTo(500f).Within(0.01f));

    // Stop pauses accumulation
    timer.Stop();
    DebugSafeTimer.UpdateTimersFromList(list);
    Assert.That(timer.ElapsedMilliseconds, Is.EqualTo(500f).Within(0.01f));

    // Restart resets elapsed to 0 and resumes
    timer.Restart();
    Assert.That(timer.ElapsedMilliseconds, Is.EqualTo(0f));

    // Advance past 20s auto-expire threshold
    _dt = 25f;
    DebugSafeTimer.UpdateTimersFromList(list);
    Assert.That(timer.ElapsedMilliseconds, Is.EqualTo(0f));
    Assert.That(list, Is.Empty);

    // Start re-adds to listRef
    timer.Start();
    Assert.That(list, Contains.Item(timer));
    timer.Clear();
    Assert.That(list, Is.Empty);
  }

  [Test]
  public void StartNew_WithoutList_ClearDoesNotThrow()
  {
    var timer = DebugSafeTimer.StartNew();
    Assert.That(timer.ElapsedMilliseconds, Is.EqualTo(0f));
    Assert.DoesNotThrow(() => timer.Clear());
  }
}
