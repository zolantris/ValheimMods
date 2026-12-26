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
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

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
      catch (ArgumentNullException) { } // stubbed Shader.Find returns null headlessly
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
    LoggerProvider.TimeProvider = () => 10f;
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

#if DEBUG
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

      // Disabling IsLoggingEnabled suppresses both Log() and FlushLogs()
      BatchedLogger.IsLoggingEnabled = false;
      logger.Log("should-not-be-enqueued");
      updateMethod.Invoke(logger, null);
      updateMethod.Invoke(logger, null);
      Assert.That(logs, Has.Count.EqualTo(1));
#else
      Assert.That(target.MeasuredCalls, Is.EqualTo(0));
      Assert.That(target.UnmeasuredCalls, Is.EqualTo(1));

      var flushMethod = typeof(BatchedLogger).GetMethod("FlushLogs", BindingFlags.Instance | BindingFlags.NonPublic)!;
      logger.Log("[MeasuredMethod] ran in: 0 ms");
      flushMethod.Invoke(logger, null);
      Assert.That(logs, Has.Count.EqualTo(1));
      Assert.That(logs[0].Message, Does.Contain("[MeasuredMethod] ran in:"));

      // Disabling IsLoggingEnabled suppresses both Log() and FlushLogs()
      BatchedLogger.IsLoggingEnabled = false;
      logger.Log("should-not-be-enqueued");
      flushMethod.Invoke(logger, null);
      Assert.That(logs, Has.Count.EqualTo(1));
#endif
    }
    finally
    {
      BatchedLogger.IsLoggingEnabled = true;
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
    LoggerProvider.TimeProvider = () => 10f;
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

  // -------------------- LayerHelpers --------------------

  [Test]
  public void LayerHelpers_InitializesMasksAndEvaluatesLayerQueries()
  {
    var layerMap = new Dictionary<string, int>
    {
      ["Default"] = 0,
      ["Ignore Raycast"] = 2,
      ["UI"] = 5,
      ["piece"] = 10,
      ["terrain"] = 11,
      ["item"] = 12,
      ["character"] = 9,
      ["CustomRaft"] = 29,
      ["smoke"] = 31
    };
    var reverseMap = new Dictionary<int, string>();
    foreach (var kv in layerMap) reverseMap[kv.Value] = kv.Key;

    var origNameToLayer = LayerHelpers.NameToLayerProvider;
    var origLayerToName = LayerHelpers.LayerToNameProvider;
    var origGetMask = LayerHelpers.GetMaskProvider;
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.TimeProvider = () => 10f;
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));

    try
    {
      LayerHelpers.NameToLayerProvider = name => layerMap.TryGetValue(name, out var id) ? id : -1;
      LayerHelpers.LayerToNameProvider = id => reverseMap.TryGetValue(id, out var name) ? name : string.Empty;
      LayerHelpers.GetMaskProvider = names =>
      {
        int mask = 0;
        foreach (var n in names)
        {
          if (layerMap.TryGetValue(n, out var id)) mask |= 1 << id;
        }
        return mask;
      };

      LayerHelpers.InitializeLayerMasks();

      Assert.That(LayerHelpers.ItemLayer, Is.EqualTo(12));
      Assert.That(LayerHelpers.IsItemLayer(12), Is.True);
      Assert.That(LayerHelpers.IsItemLayer(10), Is.False);

      var mask = LayerHelpers.CombineLayerMask(LayerHelpers.PieceLayerMask, 12);
      Assert.That(LayerHelpers.IsContainedWithinLayerMask(10, mask), Is.True);
      Assert.That(LayerHelpers.IsContainedWithinLayerMask(12, mask), Is.True);
      Assert.That(LayerHelpers.IsContainedWithinLayerMask(11, mask), Is.False);

      var predicate = LayerHelpers.IsContainedWithinLayerMaskPredicate(mask);
      Assert.That(predicate(null!), Is.False);

      var active = LayerHelpers.GetActiveLayers(mask, "testMask");
      Assert.That(active, Is.EqualTo(new[] { 10, 12 }));

      LayerHelpers.PrintAllLayers();
      Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
        l => l.Message.Contains("Listing All Runtime game layers")));
    }
    finally
    {
      LayerHelpers.NameToLayerProvider = origNameToLayer;
      LayerHelpers.LayerToNameProvider = origLayerToName;
      LayerHelpers.GetMaskProvider = origGetMask;
      LoggerProvider.ResetForTesting();
    }
  }

  // -------------------- ParticleSystem_CollisionForwarder --------------------

  [Test]
  public void ParticleSystemCollisionForwarder_ForwardsCollisionWithAndWithoutEvents()
  {
    var forwarderComp = (ParticleSystem_CollisionForwarder)RuntimeHelpers.GetUninitializedObject(typeof(ParticleSystem_CollisionForwarder));
    typeof(ParticleSystem_CollisionForwarder)
      .GetField("_events", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(forwarderComp, new List<ParticleCollisionEvent>());

    var receiver = Substitute.For<IParticleSystemCollisionForwarder>();
    forwarderComp.SetForwarder(receiver);
    Assert.That(forwarderComp._forwarder, Is.SameAs(receiver));

    var awakeMethod = typeof(ParticleSystem_CollisionForwarder)
      .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onCollision = typeof(ParticleSystem_CollisionForwarder)
      .GetMethod("OnParticleCollision", BindingFlags.Instance | BindingFlags.NonPublic)!;

    var origCollect = ParticleSystem_CollisionForwarder.CollectCollisionEventsAction;
    var origName = ParticleSystem_CollisionForwarder.GetObjectNameAction;
    var origResolve = ParticleSystem_CollisionForwarder.ResolveComponentsAction;
    int collectCalls = 0;

    try
    {
      ParticleSystem_CollisionForwarder.ResolveComponentsAction = comp => comp.SetForwarder(receiver);
      awakeMethod.Invoke(forwarderComp, null);
      Assert.That(forwarderComp._forwarder, Is.SameAs(receiver));

      ParticleSystem_CollisionForwarder.CollectCollisionEventsAction = (_, _, _) => collectCalls++;
      ParticleSystem_CollisionForwarder.GetObjectNameAction = _ => "TestTarget";

      // ShouldCollectEvents = false -> passes null list
      forwarderComp.ShouldCollectEvents = false;
      onCollision.Invoke(forwarderComp, new object?[] { null });
      Assert.That(collectCalls, Is.EqualTo(0));
      receiver.Received(1).OnParticleCollisionEvent(null!, null);

      // ShouldCollectEvents = true -> collects and passes non-null list
      forwarderComp.ShouldCollectEvents = true;
      onCollision.Invoke(forwarderComp, new object?[] { null });
      Assert.That(collectCalls, Is.EqualTo(1));
      receiver.Received(1).OnParticleCollisionEvent(null!, Arg.Is<List<ParticleCollisionEvent>>(l => l != null));
    }
    finally
    {
      ParticleSystem_CollisionForwarder.ResolveComponentsAction = origResolve;
      ParticleSystem_CollisionForwarder.CollectCollisionEventsAction = origCollect;
      ParticleSystem_CollisionForwarder.GetObjectNameAction = origName;
    }
  }

  // -------------------- RuntimeDebugLineDrawer --------------------

  [Test]
  public void RuntimeDebugLineDrawer_DrawsExpiresReusesAndClearsPooledLines()
  {
    var instanceProp = typeof(SingletonBehaviour<RuntimeDebugLineDrawer>)
      .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!;
    var updateMethod = typeof(RuntimeDebugLineDrawer)
      .GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!;

    var drawer = (RuntimeDebugLineDrawer)RuntimeHelpers.GetUninitializedObject(typeof(RuntimeDebugLineDrawer));
    // Construct real private Queue<LineInstance> and List<LineInstance> via Activator
    var poolField = typeof(RuntimeDebugLineDrawer).GetField("_linePool", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var linesField = typeof(RuntimeDebugLineDrawer).GetField("_lines", BindingFlags.Instance | BindingFlags.NonPublic)!;
    poolField.SetValue(drawer, Activator.CreateInstance(poolField.FieldType));
    linesField.SetValue(drawer, Activator.CreateInstance(linesField.FieldType));

    var createdLines = new List<IRuntimeDebugLine>();
    float now = 10f;
    var origTime = RuntimeDebugLineDrawer.TimeProvider;
    var origCreate = RuntimeDebugLineDrawer.CreateLineOverride;
    var origActive = RuntimeDebugLineDrawer.IsInstanceActiveCheck;
    var origEnabled = RuntimeDebugLineDrawer.IsEnabled;

    try
    {
      RuntimeDebugLineDrawer.TimeProvider = () => now;
      RuntimeDebugLineDrawer.IsInstanceActiveCheck = _ => true;
      RuntimeDebugLineDrawer.CreateLineOverride = _ =>
      {
        var line = Substitute.For<IRuntimeDebugLine>();
        line.IsValid.Returns(true);
        createdLines.Add(line);
        return line;
      };

      // Disabled -> DrawLine & Update no-op
      RuntimeDebugLineDrawer.IsEnabled = false;
      RuntimeDebugLineDrawer.DrawLine(Vector3.zero, Vector3.one, RuntimeDebugLineDrawer.TRed);
      updateMethod.Invoke(drawer, null);
      Assert.That(createdLines, Is.Empty);

      // ClearAll with null Instance -> no-op
      instanceProp.SetValue(null, null);
      RuntimeDebugLineDrawer.ClearAll();

      // Enable & set Instance
      RuntimeDebugLineDrawer.IsEnabled = true;
      instanceProp.SetValue(null, drawer);

      // ClearAll with empty lines -> no-op
      RuntimeDebugLineDrawer.ClearAll();

      // Draw a line -> creates 1 pooled line
      RuntimeDebugLineDrawer.DrawLine(Vector3.zero, Vector3.up, RuntimeDebugLineDrawer.TGreen, duration: 1f, width: 0.05f);
      Assert.That(createdLines, Has.Count.EqualTo(1));
      createdLines[0].Received(1).Configure(Vector3.zero, Vector3.up, RuntimeDebugLineDrawer.TGreen, 0.05f, true);

      // Advance time past expiry -> Update disables and returns line to pool
      now = 12f;
      updateMethod.Invoke(drawer, null);
      Assert.That(createdLines[0].Enabled, Is.False);

      // Draw again -> reuses pooled line (no new line created)
      RuntimeDebugLineDrawer.DrawLine(Vector3.one, Vector3.forward, RuntimeDebugLineDrawer.TBlue, duration: 0.5f, width: 0.1f);
      Assert.That(createdLines, Has.Count.EqualTo(1));
      createdLines[0].Received(1).Configure(Vector3.one, Vector3.forward, RuntimeDebugLineDrawer.TBlue, 0.1f, true);

      // ClearAll disables and returns to pool
      RuntimeDebugLineDrawer.ClearAll();
      Assert.That(createdLines[0].Enabled, Is.False);
    }
    finally
    {
      RuntimeDebugLineDrawer.TimeProvider = origTime;
      RuntimeDebugLineDrawer.CreateLineOverride = origCreate;
      RuntimeDebugLineDrawer.IsInstanceActiveCheck = origActive;
      RuntimeDebugLineDrawer.IsEnabled = origEnabled;
      instanceProp.SetValue(null, null);
    }
  }

  // -------------------- LayerHelpers --------------------

  [Test]
  public void LayerHelpers_InitializeLayerMasks_ExcludesItemLayerFromBlockingCollider()
  {
    var origNameToLayer = LayerHelpers.NameToLayerProvider;
    var origLayerToName = LayerHelpers.LayerToNameProvider;
    var origGetMask = LayerHelpers.GetMaskProvider;

    var layerMap = new Dictionary<string, int>(StringComparer.Ordinal)
    {
      ["Default"] = 0,
      ["Ignore Raycast"] = 2,
      ["UI"] = 5,
      ["character"] = 9,
      ["piece"] = 10,
      ["terrain"] = 11,
      ["item"] = 12,
      ["character_net"] = 13,
      ["character_trigger"] = 14,
      ["static_solid"] = 15,
      ["Default_small"] = 16,
      ["hitbox"] = 17,
      ["piece_nonsolid"] = 18,
      ["character_nonenv"] = 19,
      ["character_noenv"] = 20,
      ["character_ghost"] = 21,
      ["viewbox"] = 22,
      ["effect"] = 23,
      ["ghost"] = 24,
      ["Water"] = 25,
      ["WaterVolume"] = 26,
      ["vehicle"] = 27,
      ["skybox"] = 28,
      ["custom_raft"] = 29,
      ["smoke"] = 31
    };

    var reverseMap = new Dictionary<int, string>();
    foreach (var kvp in layerMap) reverseMap[kvp.Value] = kvp.Key;

    try
    {
      LayerHelpers.NameToLayerProvider = name => layerMap.TryGetValue(name, out var l) ? l : -1;
      LayerHelpers.LayerToNameProvider = layer => reverseMap.TryGetValue(layer, out var n) ? n : string.Empty;
      LayerHelpers.GetMaskProvider = names =>
      {
        var mask = 0;
        foreach (var n in names)
        {
          if (!string.IsNullOrEmpty(n) && layerMap.TryGetValue(n, out var l) && l >= 0)
          {
            mask |= 1 << l;
          }
        }
        return mask;
      };

      LayerHelpers.InitializeLayerMasks();

      Assert.That(LayerHelpers.ItemLayer, Is.EqualTo(12));
      Assert.That(LayerHelpers.IsItemLayer(12), Is.True);
      Assert.That(LayerHelpers.IsItemLayer(0), Is.False);
      Assert.That(
        LayerHelpers.IsContainedWithinLayerMask(LayerHelpers.ItemLayer, LayerHelpers.BlockingColliderExcludeLayers),
        Is.True,
        "item layer must be excluded from BlockingColliderExcludeLayers so dropped items on deck never push the convex hull.");
      Assert.That(
        LayerHelpers.IsContainedWithinLayerMask(LayerHelpers.DefaultLayer, LayerHelpers.PhysicalLayerMask),
        Is.True);

      var combined = LayerHelpers.CombineLayerMask(LayerHelpers.PieceLayerMask, LayerHelpers.ItemLayer);
      Assert.That(LayerHelpers.IsContainedWithinLayerMask(LayerHelpers.ItemLayer, combined), Is.True);
      Assert.That(LayerHelpers.IsContainedWithinLayerMask(LayerHelpers.PieceLayer, combined), Is.True);

      var active = LayerHelpers.GetActiveLayers(combined, "combined");
      Assert.That(active, Is.EquivalentTo(new[] { 10, 12 }));

      Assert.DoesNotThrow(LayerHelpers.PrintAllLayers);

      // Predicate with null collider returns false
      var predicate = LayerHelpers.IsContainedWithinLayerMaskPredicate(combined);
      Assert.That(predicate(null!), Is.False);

      // SecurityException fallback paths
      LayerHelpers.NameToLayerProvider = _ => throw new System.Security.SecurityException("headless");
      LayerHelpers.LayerToNameProvider = _ => throw new System.Security.SecurityException("headless");
      LayerHelpers.GetMaskProvider = _ => throw new System.Security.SecurityException("headless");
      Assert.DoesNotThrow(LayerHelpers.InitializeLayerMasks);
      Assert.That(LayerHelpers.ItemLayer, Is.EqualTo(-1));
      Assert.That(LayerHelpers.BlockingColliderExcludeLayers.value, Is.EqualTo(0));
    }
    finally
    {
      LayerHelpers.NameToLayerProvider = origNameToLayer;
      LayerHelpers.LayerToNameProvider = origLayerToName;
      LayerHelpers.GetMaskProvider = origGetMask;
      LayerHelpers.InitializeLayerMasks();
    }
  }
}
