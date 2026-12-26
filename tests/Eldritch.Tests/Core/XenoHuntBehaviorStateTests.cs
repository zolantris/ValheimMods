using System.Collections.Generic;
using BepInEx.Logging;
using Eldritch.Core;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class XenoHuntBehaviorStateTests
{
  private sealed class DummyHost : MonoBehaviour
  {
  }

  private static float _nextRandomValue = 0.5f;
  private static float _nextRangeLerp = 0.5f;

  private EldritchCoreTestScope _scope = null!;
  private List<(LogLevel Level, string Message)> _logs = null!;

  [SetUp]
  public void SetUp()
  {
    _nextRandomValue = 0.5f;
    _nextRangeLerp = 0.5f;

    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.hunt_behavior_state");
    _logs = new List<(LogLevel, string)>();
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.FallbackLogSink = (level, msg) => _logs.Add((level, msg));

    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(UnityEngine.Random), nameof(UnityEngine.Random.value)),
      new HarmonyMethod(typeof(XenoHuntBehaviorStateTests), nameof(PatchRandomValue)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(float), typeof(float) }),
      new HarmonyMethod(typeof(XenoHuntBehaviorStateTests), nameof(PatchRandomRange)));

    var cfg = XenoDroneConfig.xenoHuntBehaviorConfig;
    cfg.FORCE_Circling = false;
    cfg.FORCE_Creeping = false;
    cfg.minHuntDistance = 2f;
    cfg.maxTargetDistance = 50f;
    cfg.minCreepDistance = 3f;
    cfg.attackStartChaseDistance = 5f;
    cfg.attackExitChaseDistance = 20f;
    cfg.probMovingAway = 0.10f;
    cfg.probPausing = 0.22f;
    cfg.probCreeping = 0.13f;
    cfg.probCircling = 0.55f;
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  private (XenoHuntBehaviorState State, DummyHost Host, Transform Self, Transform Target) CreateRig(float delta = 15f)
  {
    var hostGo = new GameObject("xeno_host");
    var host = hostGo.AddComponent<DummyHost>();
    var targetGo = new GameObject("target");
    targetGo.transform.position = new Vector3(0f, 0f, delta);
    targetGo.transform.forward = Vector3.back; // looking at xeno

    var state = new XenoHuntBehaviorState();
    state.Setup(host);
    state.SyncSharedData(new BehaviorStateSync
    {
      Self = hostGo.transform,
      PrimaryTarget = targetGo.transform,
      DeltaPrimaryTarget = delta
    });

    return (state, host, hostGo.transform, targetGo.transform);
  }

  [Test]
  public void TryUpdateBehavior_GuardsMissingTargetOutOfRangeAndMissingSetup()
  {
    var unsetup = new XenoHuntBehaviorState();
    var targetGo = new GameObject("target");
    unsetup.PrimaryTarget = targetGo.transform;
    unsetup.DeltaPrimaryTarget = 15f;

    Assert.That(unsetup.TryUpdateBehavior(), Is.False);
    Assert.That(_logs.Exists(l => l.Level == LogLevel.Error && l.Message.Contains("Setup")), Is.True);

    var (state, _, _, _) = CreateRig(delta: 15f);
    state.PrimaryTarget = null;
    Assert.That(state.TryUpdateBehavior(), Is.False);

    state.PrimaryTarget = targetGo.transform;
    state.DeltaPrimaryTarget = 1f; // below minHuntDistance
    Assert.That(state.TryUpdateBehavior(), Is.False);

    state.DeltaPrimaryTarget = 60f; // above maxTargetDistance
    Assert.That(state.TryUpdateBehavior(), Is.False);
  }

  [Test]
  public void TryUpdateBehavior_StartsTimerRoutineAndReturnsTrueWhileRunning()
  {
    var (state, _, _, _) = CreateRig(delta: 15f);
    XenoDroneConfig.xenoHuntBehaviorConfig.circlingTimeRange = new Vector2(0.06f, 0.06f);
    _nextRandomValue = 0.8f; // fallthrough to Circling

    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Circling));
    Assert.That(state.circleDirection, Is.EqualTo(1));
    Assert.That(state.DecisionTimer, Is.EqualTo(0.06f).Within(1e-5f));

    // Calling again while running preserves state and timer
    _nextRandomValue = 0.01f;
    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Circling));

    _scope.Unity.StepFixedUpdate(0.02f);
    _scope.Unity.StepFixedUpdate(0.02f);
    _scope.Unity.StepFixedUpdate(0.02f);
    _scope.Unity.StepFixedUpdate(0.02f);

    Assert.That(state.DecisionTimer, Is.EqualTo(-1f).Within(1e-5f));
  }

  [Test]
  public void GetNextBehavior_ForceOverridesTakePrecedence()
  {
    var (state, _, _, _) = CreateRig(delta: 15f);
    var cfg = XenoDroneConfig.xenoHuntBehaviorConfig;

    cfg.FORCE_Circling = true;
    _nextRandomValue = 0.05f;
    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Circling));
    Assert.That(state.circleDirection, Is.EqualTo(-1));

    // Expire timer and test FORCE_Creeping
    state.DecisionTimer = 0f;
    _scope.Unity.StepFixedUpdate(0.02f);
    cfg.FORCE_Circling = false;
    cfg.FORCE_Creeping = true;
    state.FORCE_CreepRetreat = true;
    _nextRandomValue = 0.1f;

    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Creeping));
    Assert.That(state.creepDirection, Is.EqualTo(-1));
    Assert.That(state.creepSpeedMultiplier, Is.EqualTo(0.5f));
  }

  [Test]
  public void GetNextBehavior_ChaseHysteresisEntersAndExitsCorrectly()
  {
    var (state, _, _, _) = CreateRig(delta: 4f); // < attackStartChaseDistance (5)

    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Chasing));

    // Expire timer; still < attackExitChaseDistance (20) so stays Chasing
    state.DecisionTimer = 0f;
    _scope.Unity.StepFixedUpdate(0.02f);
    state.DeltaPrimaryTarget = 18f;

    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Chasing));

    // Expire timer; now >= attackExitChaseDistance (20) so leaves Chasing
    state.DecisionTimer = 0f;
    _scope.Unity.StepFixedUpdate(0.02f);
    state.DeltaPrimaryTarget = 25f;
    _nextRandomValue = 0.05f; // MovingAway (< 0.10)

    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.MovingAway));
  }

  [Test]
  public void GetNextBehavior_SelectsPausingCreepingAndCirclingBranches()
  {
    var (state, _, _, target) = CreateRig(delta: 15f);

    // Pausing branch (0.10 <= rand < 0.32)
    _nextRandomValue = 0.2f;
    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Pausing));
    Assert.That(state.circleDirection, Is.EqualTo(-1));

    // Creeping branch (0.32 <= rand < 0.45), target looking away -> advance
    state.DecisionTimer = 0f;
    _scope.Unity.StepFixedUpdate(0.02f);
    target.forward = Vector3.forward;
    _nextRandomValue = 0.4f;
    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Creeping));
    Assert.That(state.creepDirection, Is.EqualTo(1));
    Assert.That(state.creepSpeedMultiplier, Is.EqualTo(1f));

    // Creeping while target looks at me with rand > 0.5 -> retreat
    state.DecisionTimer = 0f;
    _scope.Unity.StepFixedUpdate(0.02f);
    var cfg = XenoDroneConfig.xenoHuntBehaviorConfig;
    cfg.probMovingAway = 0f;
    cfg.probPausing = 0f;
    cfg.probCreeping = 0.9f;
    target.forward = Vector3.back;
    _nextRandomValue = 0.7f;
    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Creeping));
    Assert.That(state.creepDirection, Is.EqualTo(-1));

    // Fallthrough Circling when cursor >= 1f logs error debounce message
    state.DecisionTimer = 0f;
    _scope.Unity.StepFixedUpdate(0.02f);
    cfg.probMovingAway = 0.5f;
    cfg.probPausing = 0.3f;
    cfg.probCreeping = 0.2f; // sum == 1.0
    _nextRandomValue = 1.0f; // fails all < checks -> else Circling
    Assert.That(state.TryUpdateBehavior(), Is.True);
    Assert.That(state.State, Is.EqualTo(HuntBehaviorState.Circling));
    Assert.That(_logs.Exists(l => l.Message.Contains("above 100% probability")), Is.True);
  }

  [Test]
  public void Setup_WhenCalledTwice_ReusesExistingCoroutineHandle()
  {
    var (state, host, _, _) = CreateRig();
    var firstHandle = EldritchCoreTestScope.GetField<CoroutineHandle>(state, "timerHandler");
    state.Setup(host);
    var secondHandle = EldritchCoreTestScope.GetField<CoroutineHandle>(state, "timerHandler");
    Assert.That(secondHandle, Is.SameAs(firstHandle));
  }

  private static bool PatchRandomValue(ref float __result)
  {
    __result = _nextRandomValue;
    return false;
  }

  private static bool PatchRandomRange(float minInclusive, float maxInclusive, ref float __result)
  {
    __result = Mathf.Lerp(minInclusive, maxInclusive, _nextRangeLerp);
    return false;
  }
}
