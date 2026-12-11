using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using Zolantris.Shared;
using Zolantris.Shared.Interfaces;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class SharedUnityHelpersTests
{
  // -------------------- RuntimeEnv --------------------

  [Test]
  public void RuntimeEnv_IsHeadlessServer_ReflectsGraphicsDeviceType()
  {
    try
    {
      RuntimeEnv.GraphicsDeviceTypeProvider = () => GraphicsDeviceType.Null;
      Assert.That(RuntimeEnv.IsHeadlessServer(), Is.True);

      RuntimeEnv.GraphicsDeviceTypeProvider = () => GraphicsDeviceType.Direct3D11;
      Assert.That(RuntimeEnv.IsHeadlessServer(), Is.False);
    }
    finally
    {
      RuntimeEnv.GraphicsDeviceTypeProvider = null;
    }
  }

  // -------------------- AnimatorIKRelay --------------------

  [Test]
  public void AnimatorIKRelay_ForwardsLateUpdateAndOnAnimatorIK_ToReceiver()
  {
    var relay = (AnimatorIKRelay)RuntimeHelpers.GetUninitializedObject(typeof(AnimatorIKRelay));
    var receiver = Substitute.For<IAnimatorIKRelayReceiver>();

    var lateUpdate = typeof(AnimatorIKRelay).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onAnimatorIK = typeof(AnimatorIKRelay).GetMethod("OnAnimatorIK", BindingFlags.Instance | BindingFlags.NonPublic)!;

    // Null receiver should not throw
    Assert.DoesNotThrow(() => lateUpdate.Invoke(relay, null));
    Assert.DoesNotThrow(() => onAnimatorIK.Invoke(relay, new object[] { 1 }));

    relay.SetReceiver(receiver);
    lateUpdate.Invoke(relay, null);
    onAnimatorIK.Invoke(relay, new object[] { 2 });

    receiver.Received(1).OnAnimatorOverride();
    receiver.Received(1).OnAnimatorIKRelay(2);
  }

  // -------------------- SingletonBehaviour<T> --------------------

  [Test]
  public void SingletonBehaviour_EnforcesSingleInstance_AndClearsOnDestroy()
  {
    var instanceProp = typeof(SingletonBehaviour<RuntimeDebugLineDrawer>)
      .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!;
    var onDestroyMethod = typeof(SingletonBehaviour<RuntimeDebugLineDrawer>)
      .GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    instanceProp.SetValue(null, null);
    int postAwakeCount = 0;
    int destroyCalls = 0;
    int persistCalls = 0;
    void Handler() => postAwakeCount++;

    SingletonBehaviour<RuntimeDebugLineDrawer>.OnPostAwake += Handler;
    SingletonBehaviour<RuntimeDebugLineDrawer>.DestroyAction = _ => destroyCalls++;
    SingletonBehaviour<RuntimeDebugLineDrawer>.PersistAction = _ => persistCalls++;
    typeof(SingletonBehaviour<RuntimeDebugLineDrawer>)
      .GetField("UseReferenceEqualityForTesting", BindingFlags.NonPublic | BindingFlags.Static)!
      .SetValue(null, true);

    try
    {
      var first = (RuntimeDebugLineDrawer)RuntimeHelpers.GetUninitializedObject(typeof(RuntimeDebugLineDrawer));
      var second = (RuntimeDebugLineDrawer)RuntimeHelpers.GetUninitializedObject(typeof(RuntimeDebugLineDrawer));

      // First instance sets Instance; RuntimeDebugLineDrawer.OnAwake calls Shader.Find (Unity ICall)
      // so we verify Instance + PersistAction were set before OnAwake runs.
      try { first.Awake(); } catch (System.Security.SecurityException) { }
      Assert.That(SingletonBehaviour<RuntimeDebugLineDrawer>.Instance, Is.SameAs(first));
      Assert.That(persistCalls, Is.EqualTo(1));

      // Second instance should be destroyed and not replace Instance
      second.Awake();
      Assert.That(SingletonBehaviour<RuntimeDebugLineDrawer>.Instance, Is.SameAs(first));
      Assert.That(destroyCalls, Is.EqualTo(1));

      // Destroying non-active instance does not clear Instance
      onDestroyMethod.Invoke(second, null);
      Assert.That(SingletonBehaviour<RuntimeDebugLineDrawer>.Instance, Is.SameAs(first));

      // Destroying active instance clears Instance
      onDestroyMethod.Invoke(first, null);
      Assert.That(SingletonBehaviour<RuntimeDebugLineDrawer>.Instance, Is.Null);
    }
    finally
    {
      SingletonBehaviour<RuntimeDebugLineDrawer>.OnPostAwake -= Handler;
      SingletonBehaviour<RuntimeDebugLineDrawer>.DestroyAction = m => UnityEngine.Object.Destroy(m.gameObject);
      SingletonBehaviour<RuntimeDebugLineDrawer>.PersistAction = m => UnityEngine.Object.DontDestroyOnLoad(m.gameObject);
      typeof(SingletonBehaviour<RuntimeDebugLineDrawer>)
        .GetField("UseReferenceEqualityForTesting", BindingFlags.NonPublic | BindingFlags.Static)!
        .SetValue(null, false);
      instanceProp.SetValue(null, null);
    }
  }

  // -------------------- WithMethodDebugger (TimerUtility & BatchedLogger) --------------------

  private sealed class TimedTarget
  {
    public int MeasuredCalls;
    public int UnmeasuredCalls;

    [MeasureTime]
    public void MeasuredMethod() => MeasuredCalls++;

    public void UnmeasuredMethod() => UnmeasuredCalls++;
  }

  [Test]
  public void TimerUtility_And_BatchedLogger_MeasureAndFlushLogs()
  {
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));
    LoggerProvider.TimeProvider = () => 100f;

    var logger = (BatchedLogger)RuntimeHelpers.GetUninitializedObject(typeof(BatchedLogger));
    BatchedLogger.SetInstanceForTesting(logger);
    BatchedLogger.BatchIntervalFrequencyInSeconds = 2f;
    BatchedLogger.DeltaTimeProvider = () => 1f;

    try
    {
      var target = new TimedTarget();
      TimerUtility.MeasureTimeWithAttribute(target, nameof(TimedTarget.MeasuredMethod));
      TimerUtility.MeasureTimeWithAttribute(target, nameof(TimedTarget.UnmeasuredMethod));
      TimerUtility.MeasureTimeWithAttribute(target, "NonExistentMethod");

      Assert.That(target.MeasuredCalls, Is.EqualTo(1));
      Assert.That(target.UnmeasuredCalls, Is.EqualTo(1));

      var updateMethod = typeof(BatchedLogger).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!;
      // 1st tick: timer = 1s < 2s -> not flushed yet
      updateMethod.Invoke(logger, null);
      Assert.That(logs, Is.Empty);

      // 2nd tick: timer = 2s >= 2s -> flushes queued log
      updateMethod.Invoke(logger, null);
      Assert.That(logs, Has.Count.EqualTo(1));
      Assert.That(logs[0].Message, Does.Contain("[MeasuredMethod] ran in:"));
    }
    finally
    {
      BatchedLogger.SetInstanceForTesting(null);
      BatchedLogger.DeltaTimeProvider = () => Time.deltaTime;
      BatchedLogger.BatchIntervalFrequencyInSeconds = 3f;
      LoggerProvider.ResetForTesting();
    }
  }

  // -------------------- CoroutineHandle --------------------

  [Test]
  public void CoroutineHandle_ManagesLifecycleAndCatchesExceptionsInWrap()
  {
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));

    try
    {
      var owner = (MonoBehaviour)RuntimeHelpers.GetUninitializedObject(typeof(AnimatorIKRelay));
      var other = (MonoBehaviour)RuntimeHelpers.GetUninitializedObject(typeof(AnimatorIKRelay));
      var fakeCoroutine = (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine));
      GC.SuppressFinalize(fakeCoroutine);

      var handle = new CoroutineHandle(owner)
      {
        IsOwnerAliveOverride = o => !ReferenceEquals(o, null)
      };

      Assert.That(handle.GetOwner(), Is.SameAs(owner));
      Assert.That(handle.IsRunning, Is.False);
      Assert.That(handle.IsValid(null), Is.False);
      Assert.That(handle.IsValid(other), Is.False);
      Assert.That(handle.IsValid(owner), Is.True);

      IEnumerator? capturedWrapped = null;
      int stopCount = 0;
      handle.StartCoroutineOverride = wrapped =>
      {
        capturedWrapped = wrapped;
        return fakeCoroutine;
      };
      handle.StopCoroutineOverride = _ => stopCount++;

      static IEnumerator SimpleRoutine()
      {
        yield return "step1";
        yield return "step2";
      }

      handle.Start(SimpleRoutine());
      Assert.That(handle.IsRunning, Is.True);
      Assert.That(capturedWrapped, Is.Not.Null);

      // shouldStop = false while running -> does not restart
      var prevWrapped = capturedWrapped;
      handle.Start(SimpleRoutine(), shouldStop: false);
      Assert.That(capturedWrapped, Is.SameAs(prevWrapped));
      Assert.That(stopCount, Is.EqualTo(0));

      // Drain wrapped enumerator -> completes and clears Instance in finally
      var yielded = new List<object?>();
      while (capturedWrapped!.MoveNext())
      {
        yielded.Add(capturedWrapped.Current);
      }
      Assert.That(yielded, Is.EqualTo(new object[] { "step1", "step2" }));
      Assert.That(handle.IsRunning, Is.False);

      // Throwing coroutine is caught, logged, and clears Instance
      static IEnumerator FailingRoutine()
      {
        yield return "before-boom";
        throw new InvalidOperationException("coroutine boom");
      }

      handle.Start(FailingRoutine());
      Assert.That(capturedWrapped!.MoveNext(), Is.True);
      Assert.That(capturedWrapped.MoveNext(), Is.False);
      Assert.That(handle.IsRunning, Is.False);
      Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
        l => l.Level == LogLevel.Error && l.Message.Contains("Exception in coroutine")));

      // Start & Stop explicitly
      handle.Start(SimpleRoutine());
      Assert.That(handle.IsRunning, Is.True);
      handle.Stop();
      Assert.That(handle.IsRunning, Is.False);
      Assert.That(stopCount, Is.EqualTo(1));
    }
    finally
    {
      LoggerProvider.ResetForTesting();
    }
  }
}
