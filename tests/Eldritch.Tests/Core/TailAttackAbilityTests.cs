using System;
using System.Collections.Generic;
using Eldritch.Core;
using Eldritch.Core.Abilities;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class TailAttackAbilityTests
{
  private sealed class DummyHost : MonoBehaviour
  {
  }

  private static readonly Dictionary<int, float> FloatParams = new();
  private static readonly Dictionary<int, int> IntParams = new();
  private static readonly List<int> TriggeredParams = new();
  private static string _currentAnimatorState = "nothing";
  private static int _animatorStateQueries;

  private EldritchCoreTestScope _scope = null!;
  private Type _animatorType = null!;
  private Type _stateInfoType = null!;

  [SetUp]
  public void SetUp()
  {
    FloatParams.Clear();
    IntParams.Clear();
    TriggeredParams.Clear();
    _currentAnimatorState = "nothing";
    _animatorStateQueries = 0;

    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.tail_attack");
    _animatorType = EldritchCoreTestScope.AnimatorType;
    _stateInfoType = EldritchCoreTestScope.AnimatorStateInfoType;

    // Prevent Awake/Start side effects on XenoDroneAI / XenoAnimationController / XenoAIMovementController
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "Awake"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "OnEnable"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "OnDisable"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "Start"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "Update"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "FixedUpdate"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "Awake"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "OnEnable"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "LateUpdate"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAIMovementController), "Awake"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAIMovementController), "Start"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAIMovementController), "FixedUpdate"), prefix: new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(Skip)));

    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "SetFloat", new[] { typeof(int), typeof(float) }),
      new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(PatchSetFloat)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "GetFloat", new[] { typeof(int) }),
      new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(PatchGetFloat)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "SetInteger", new[] { typeof(int), typeof(int) }),
      new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(PatchSetInt)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "GetInteger", new[] { typeof(int) }),
      new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(PatchGetInt)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "SetTrigger", new[] { typeof(int) }),
      new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(PatchSetTrigger)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "GetCurrentAnimatorStateInfo", new[] { typeof(int) }),
      new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(PatchGetStateInfo)));
    _scope.PatchStrip(
      AccessTools.Method(_stateInfoType, "IsName", new[] { typeof(string) }),
      new HarmonyMethod(typeof(TailAttackAbilityTests), nameof(PatchIsName)));
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  private (TailAttackAbility Ability, XenoDroneAI AI, XenoAnimationController Anim, GameObject Target) CreateRig()
  {
    var go = new GameObject("xeno");
    var host = go.AddComponent<DummyHost>();
    var move = go.AddComponent<XenoAIMovementController>();
    var anim = go.AddComponent<XenoAnimationController>();
    var ai = go.AddComponent<XenoDroneAI>();
    var animator = (Animator)go.AddComponent(_animatorType);

    anim.animator = animator;
    anim.OwnerAI = ai;
    ai.movementController = move;
    ai.animationController = anim;
    move.OwnerAI = ai;
    ai.CurrentState = XenoDroneAI.XenoAIState.Attack;

    var target = new GameObject("target");
    target.transform.position = new Vector3(10f, 0f, 0f);
    ai.PrimaryTarget = target.transform;

    // Ensure _cachedAttackMode differs so SetAttackMode(1) fires SetInteger cleanly
    EldritchCoreTestScope.SetField(anim, "_cachedAttackMode", 0);

    var ability = new TailAttackAbility(host, ai, anim);
    return (ability, ai, anim, target);
  }

  [Test]
  public void StartAttack_RespectsCooldownAndRunningState()
  {
    var (ability, _, _, _) = CreateRig();

    // Advance past initial cooldown check (_lastAttackTime + 0.2f < Time.time when _lastAttackTime=0)
    _scope.Unity.StepUpdate(0.5f);
    Assert.That(ability.CanAttack, Is.True);
    Assert.That(ability.IsAttacking, Is.False);

    ability.StartAttack(attackType: 1, isSingle: true, attackSpeed: 1.5f, delay: 0f);

    Assert.That(ability.IsAttacking, Is.True);
    Assert.That(ability.CanAttack, Is.False);
    Assert.That(FloatParams[XenoAnimationController.AttackSpeed], Is.EqualTo(1.5f).Within(1e-5f));
    Assert.That(IntParams[XenoAnimationController.AttackMode], Is.EqualTo(1));
    Assert.That(TriggeredParams, Does.Contain(XenoAnimationController.AttackSingle));

    var triggerCountAfterFirst = TriggeredParams.Count;
    ability.StartAttack(attackType: 1, isSingle: true, attackSpeed: 2f, delay: 0f);
    Assert.That(TriggeredParams.Count, Is.EqualTo(triggerCountAfterFirst));
  }

  [Test]
  public void StartAttack_WithDelayAndTransitions_WaitsRotatesAndCompletes()
  {
    var (ability, ai, _, target) = CreateRig();
    _scope.Unity.StepUpdate(0.5f);

    ability.StartAttack(attackType: 1, isSingle: true, attackSpeed: 1f, delay: 0.2f);
    Assert.That(ability.IsAttacking, Is.True);
    // AttackSpeed should NOT be modified when attackSpeed is approximately 1f
    Assert.That(FloatParams.ContainsKey(XenoAnimationController.AttackSpeed), Is.False);
    // PlayAttack hasn't run yet during delay
    Assert.That(TriggeredParams, Is.Empty);

    // Advance past delay (0.2s)
    _scope.Unity.StepUpdate(0.25f);
    Assert.That(TriggeredParams, Does.Contain(XenoAnimationController.AttackSingle));
    Assert.That(_animatorStateQueries, Is.GreaterThanOrEqualTo(1));

    // Saw "nothing" state above; now transition to "attack_tail"
    _currentAnimatorState = "attack_tail";
    _scope.Unity.StepUpdate(0.05f);
    // One more step exits the while loop after the trailing yield return null
    _scope.Unity.StepUpdate(0.02f);

    // Loop should exit after seeing both "nothing" and "attack_tail", then wait 0.5s + WaitForFixedUpdate
    var forward = ai.transform.forward;
    Assert.That(Vector3.Dot(forward.normalized, (target.transform.position - ai.transform.position).normalized), Is.GreaterThan(0.01f));

    // Wait out trailing 0.5s
    _scope.Unity.StepUpdate(0.6f);
    // Still waiting for WaitForFixedUpdate
    Assert.That(ability.IsAttacking, Is.True);

    _scope.Unity.StepFixedUpdate(0.02f);
    Assert.That(ability.IsAttacking, Is.False);
  }

  [Test]
  public void StartAttack_WhenAttackTailNeverPlays_ExitsAfterThreeSecondTimeout()
  {
    var (ability, _, _, _) = CreateRig();
    _scope.Unity.StepUpdate(0.5f);
    _currentAnimatorState = "idle_other";

    ability.StartAttack(attackType: 1, isSingle: true, attackSpeed: 1f, delay: 0f);
    Assert.That(ability.IsAttacking, Is.True);

    for (var i = 0; i < 10; i++)
    {
      _scope.Unity.StepUpdate(0.4f);
    }

    // Complete trailing WaitForSeconds(0.5f) + WaitForFixedUpdate
    _scope.Unity.StepUpdate(0.6f);
    _scope.Unity.StepFixedUpdate(0.02f);

    Assert.That(ability.IsAttacking, Is.False);
  }

  [Test]
  public void CanAttack_AtTimeZero_IsFalseBecauseLastAttackTimeStartsAtZero()
  {
    var (ability, _, _, _) = CreateRig();
    Assert.That(ability.CanAttack, Is.False);

    ability.StartAttack(attackType: 1);
    Assert.That(ability.IsAttacking, Is.False);
    Assert.That(TriggeredParams, Is.Empty);
  }

  private static bool Skip() => false;

  private static bool PatchSetFloat(int id, float value)
  {
    FloatParams[id] = value;
    return false;
  }

  private static bool PatchGetFloat(int id, ref float __result)
  {
    __result = FloatParams.TryGetValue(id, out var v) ? v : 0f;
    return false;
  }

  private static bool PatchSetInt(int id, int value)
  {
    IntParams[id] = value;
    return false;
  }

  private static bool PatchGetInt(int id, ref int __result)
  {
    __result = IntParams.TryGetValue(id, out var v) ? v : 0;
    return false;
  }

  private static bool PatchSetTrigger(int id)
  {
    TriggeredParams.Add(id);
    return false;
  }

  private static bool PatchGetStateInfo(int layerIndex)
  {
    _animatorStateQueries++;
    return false;
  }

  private static bool PatchIsName(string name, ref bool __result)
  {
    __result = string.Equals(name, _currentAnimatorState, StringComparison.Ordinal);
    return false;
  }
}
