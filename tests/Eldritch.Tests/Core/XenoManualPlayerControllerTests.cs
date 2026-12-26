using System;
using System.Collections.Generic;
using Eldritch.Core;
using Eldritch.Core.Abilities;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class XenoManualPlayerControllerTests
{
  private static readonly HashSet<KeyCode> HeldKeys = new();
  private static readonly HashSet<KeyCode> DownKeys = new();
  private static readonly Dictionary<string, float> Axes = new();
  private static readonly List<string> DebugLogs = new();
  private static readonly Dictionary<int, float> FloatParams = new();
  private static readonly List<int> TriggerParams = new();
  private static readonly Dictionary<Rigidbody, Vector3> RbVelocities = new();
  private static readonly Dictionary<Rigidbody, Vector3> RbPositions = new();
  private static readonly Dictionary<Rigidbody, bool> RbKinematic = new();
  private static readonly Dictionary<Rigidbody, RigidbodyConstraints> RbConstraints = new();
  private static readonly Dictionary<Rigidbody, Quaternion> RbRotations = new();
  private static readonly List<(Vector3 Force, ForceMode Mode)> AppliedForces = new();

  private EldritchCoreTestScope _scope = null!;
  private Type _animatorType = null!;

  [SetUp]
  public void SetUp()
  {
    HeldKeys.Clear();
    DownKeys.Clear();
    Axes.Clear();
    DebugLogs.Clear();
    FloatParams.Clear();
    TriggerParams.Clear();
    RbVelocities.Clear();
    RbPositions.Clear();
    RbKinematic.Clear();
    RbConstraints.Clear();
    RbRotations.Clear();
    AppliedForces.Clear();

    _scope = new EldritchCoreTestScope("zolantris.eldritch.tests.core.manual_controller");
    _animatorType = EldritchCoreTestScope.AnimatorType;

    // Skip unrelated MonoBehaviour lifecycle hooks while running XenoManualPlayerController's real lifecycle
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "Awake"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "OnDisable"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "Start"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "Update"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoDroneAI), "FixedUpdate"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "Awake"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAnimationController), "LateUpdate"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAIMovementController), "Awake"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAIMovementController), "Start"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(XenoAIMovementController), "FixedUpdate"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(AbilityManager), "Awake"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));
    _scope.Harmony.Patch(AccessTools.Method(typeof(AbilityManager), "OnEnable"), prefix: new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));

    _scope.PatchStrip(
      AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchGetKeyDown)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchGetKey)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Input), nameof(Input.GetAxis), new[] { typeof(string) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchGetAxis)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Debug), nameof(Debug.Log), new[] { typeof(object) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchDebugLog)));

    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "SetFloat", new[] { typeof(int), typeof(float) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchSetFloat)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "GetFloat", new[] { typeof(int) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchGetFloat)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "SetTrigger", new[] { typeof(int) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchSetTrigger)));
    _scope.PatchStrip(
      AccessTools.Method(_animatorType, "SetBool", new[] { typeof(int), typeof(bool) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(Skip)));

    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(GetRbVel)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearVelocity)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(SetRbVel)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.position)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(GetRbPos)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.position)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(SetRbPos)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(GetRbKinematic)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.isKinematic)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(SetRbKinematic)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.constraints)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(GetRbConstraints)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.constraints)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(SetRbConstraints)));
    _scope.PatchStrip(
      AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.rotation)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(GetRbRotation)));
    _scope.PatchStrip(
      AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.rotation)),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(SetRbRotation)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3), typeof(ForceMode) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchAddForce)));
    _scope.PatchStrip(
      AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.MovePosition), new[] { typeof(Vector3) }),
      new HarmonyMethod(typeof(XenoManualPlayerControllerTests), nameof(PatchMovePosition)));
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  private (XenoManualPlayerController Controller, XenoDroneAI AI, XenoAnimationController Anim, AbilityManager Manager, Rigidbody Rb) CreateRig()
  {
    var go = new GameObject("xeno_manual");
    var rb = go.AddComponent<Rigidbody>();
    var move = go.AddComponent<XenoAIMovementController>();
    var anim = go.AddComponent<XenoAnimationController>();
    var animator = (Animator)go.AddComponent(_animatorType);
    var ai = go.AddComponent<XenoDroneAI>();
    var manager = go.AddComponent<AbilityManager>();

    EldritchCoreTestScope.SetField(move, "_rb", rb);
    move.OwnerAI = ai;
    anim.animator = animator;
    anim.OwnerAI = ai;
    EldritchCoreTestScope.SetField(anim, "_sleepAnimationRoutine", new CoroutineHandle(anim));
    EldritchCoreTestScope.SetField(anim, "_headTurnRoutine", new CoroutineHandle(anim));
    EldritchCoreTestScope.SetField(anim, "_tailAttackTransitionRoutine", new CoroutineHandle(anim));
    EldritchCoreTestScope.SetField(anim, "_jumpAnimationRoutine", new CoroutineHandle(anim));
    ai.movementController = move;
    ai.animationController = anim;
    ai.abilityManager = manager;
    ai.lastTouchedLand = 0f; // grounded
    EldritchCoreTestScope.SetField(ai, "_sleepRoutine", new CoroutineHandle(ai));

    manager.AI = ai;
    manager.animationController = anim;
    manager._rb = rb;
    EldritchCoreTestScope.SetField(manager, "<dodgeAbility>k__BackingField",
      new DodgeAbility(manager, manager.dodgeAbilityConfig, go.transform, rb));
    EldritchCoreTestScope.SetField(manager, "<tailAttackAbility>k__BackingField",
      new TailAttackAbility(manager, ai, anim));
    EldritchCoreTestScope.SetField(manager, "<camouflageAbility>k__BackingField",
      new CamouflageAbility(manager, manager.camouflageAbilityConfig, null!, anim));

    var controller = go.AddComponent<XenoManualPlayerController>();
    // Advance once so Start() executes and enables manual control
    _scope.Unity.StepUpdate(0.016f);

    return (controller, ai, anim, manager, rb);
  }

  [Test]
  public void Start_EnablesManualControlsOnAI()
  {
    var (_, ai, _, _, _) = CreateRig();
    Assert.That(ai.IsManualControlling, Is.True);
  }

  [Test]
  public void UpdateAndFixedUpdate_WhenManualControlsDisabled_DoNothing()
  {
    var (controller, ai, _, _, rb) = CreateRig();
    ai.SetManualControls(false);
    Axes["Horizontal"] = 1f;
    Axes["Vertical"] = 1f;
    DownKeys.Add(KeyCode.Alpha1);
    RbVelocities[rb] = Vector3.zero;

    _scope.Unity.StepFrame(0.02f);

    Assert.That(DebugLogs, Is.Empty);
    Assert.That(RbVelocities[rb], Is.EqualTo(Vector3.zero));
    Assert.That(controller.IsDodging, Is.False);
  }

  [Test]
  public void Update_MovementAndFixedUpdate_UpdatesAnimatorVelocityAndRotation()
  {
    var (controller, _, _, _, rb) = CreateRig();
    controller.moveSpeed = 8f;
    Axes["Horizontal"] = 1f;
    Axes["Vertical"] = 1f;
    RbVelocities[rb] = new Vector3(0f, -2.5f, 0f);

    _scope.Unity.StepUpdate(0.5f);
    Assert.That(FloatParams[XenoAnimationController.MoveSpeed], Is.GreaterThan(0f).And.LessThanOrEqualTo(1f));

    _scope.Unity.StepFixedUpdate(0.02f);
    var expectedDir = new Vector3(1f, 0f, 1f).normalized * 8f;
    Assert.That(RbVelocities[rb].x, Is.EqualTo(expectedDir.x).Within(1e-4f));
    Assert.That(RbVelocities[rb].z, Is.EqualTo(expectedDir.z).Within(1e-4f));
    Assert.That(RbVelocities[rb].y, Is.EqualTo(-2.5f).Within(1e-4f));
    Assert.That(Quaternion.Angle(controller.transform.rotation, Quaternion.identity), Is.GreaterThan(0.1f));

    // Zero input clears moveSpeed to 0
    Axes["Horizontal"] = 0f;
    Axes["Vertical"] = 0f;
    _scope.Unity.StepUpdate(0.1f);
    Assert.That(FloatParams[XenoAnimationController.MoveSpeed], Is.EqualTo(0f));
  }

  [Test]
  public void Update_SpaceWhenGrounded_QueuesJumpAndFixedUpdateAppliesForce()
  {
    var (controller, ai, _, _, rb) = CreateRig();
    controller.jumpForce = 9f;
    RbVelocities[rb] = new Vector3(3f, -4f, 1f);
    ai.lastTouchedLand = 0f;
    DownKeys.Add(KeyCode.Space);

    _scope.Unity.StepUpdate(0.016f);
    DownKeys.Clear();

    _scope.Unity.StepFixedUpdate(0.02f);

    // FixedUpdate zeroes horizontal velocity when input axes are 0, then clears Y before jump impulse.
    Assert.That(RbVelocities[rb], Is.EqualTo(Vector3.zero));
    Assert.That(AppliedForces.Count, Is.EqualTo(1));
    Assert.That(AppliedForces[0].Force, Is.EqualTo(Vector3.up * 9f));
    Assert.That(AppliedForces[0].Mode, Is.EqualTo(ForceMode.VelocityChange));
  }

  [Test]
  public void Update_ShiftModifier_TriggersDodgeWhenMovingAndSkipsWhenIdle()
  {
    var (controller, _, _, _, rb) = CreateRig();
    HeldKeys.Add(KeyCode.LeftShift);
    Axes["Horizontal"] = 0f;
    Axes["Vertical"] = 0f;
    RbVelocities[rb] = new Vector3(2f, 0f, 2f);

    _scope.Unity.StepFrame(0.02f);
    Assert.That(controller.IsShiftModifierHeld(), Is.True);
    Assert.That(controller.IsDodging, Is.False);
    // FixedUpdate returned early while shift held so velocity is preserved
    Assert.That(RbVelocities[rb], Is.EqualTo(new Vector3(2f, 0f, 2f)));

    Axes["Vertical"] = 1f;
    _scope.Unity.StepUpdate(0.02f);
    Assert.That(controller.IsDodging, Is.True);

    // Also verify RightShift works
    HeldKeys.Clear();
    HeldKeys.Add(KeyCode.RightShift);
    Assert.That(controller.IsShiftModifierHeld(), Is.True);
  }

  [Test]
  public void Update_AlphaKeys1Through0_TriggerAllBehaviorsAndToggleSleep()
  {
    var (_, ai, _, _, _) = CreateRig();

    // Press Alpha1 through Alpha0
    DownKeys.Add(KeyCode.Alpha1);
    DownKeys.Add(KeyCode.Alpha2);
    DownKeys.Add(KeyCode.Alpha3);
    DownKeys.Add(KeyCode.Alpha4);
    DownKeys.Add(KeyCode.Alpha5);
    DownKeys.Add(KeyCode.Alpha6);
    DownKeys.Add(KeyCode.Alpha7);
    DownKeys.Add(KeyCode.Alpha8);
    DownKeys.Add(KeyCode.Alpha9);
    DownKeys.Add(KeyCode.Alpha0);

    _scope.Unity.StepUpdate(0.016f);

    Assert.That(ai.IsSleeping(), Is.True);
    Assert.That(DebugLogs, Does.Contain("Behavior 1 jump triggered!"));
    Assert.That(DebugLogs, Does.Contain("Behavior 2 sleep triggered!"));
    for (var i = 3; i <= 10; i++)
    {
      Assert.That(DebugLogs, Does.Contain($"Behavior {i} triggered!"));
    }

    // Pressing Alpha2 again stops sleeping
    DownKeys.Clear();
    DownKeys.Add(KeyCode.Alpha2);
    _scope.Unity.StepUpdate(0.016f);

    Assert.That(ai.IsSleeping(), Is.False);
  }

  private static bool Skip() => false;

  private static bool PatchGetKeyDown(KeyCode key, ref bool __result)
  {
    __result = DownKeys.Contains(key);
    return false;
  }

  private static bool PatchGetKey(KeyCode key, ref bool __result)
  {
    __result = HeldKeys.Contains(key);
    return false;
  }

  private static bool PatchGetAxis(string axisName, ref float __result)
  {
    __result = Axes.TryGetValue(axisName, out var v) ? v : 0f;
    return false;
  }

  private static bool PatchDebugLog(object message)
  {
    DebugLogs.Add(message?.ToString() ?? string.Empty);
    return false;
  }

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

  private static bool PatchSetTrigger(int id)
  {
    TriggerParams.Add(id);
    return false;
  }

  private static bool GetRbVel(Rigidbody __instance, ref Vector3 __result)
  {
    __result = RbVelocities.TryGetValue(__instance, out var v) ? v : Vector3.zero;
    return false;
  }

  private static bool SetRbVel(Rigidbody __instance, Vector3 value)
  {
    RbVelocities[__instance] = value;
    return false;
  }

  private static bool GetRbPos(Rigidbody __instance, ref Vector3 __result)
  {
    __result = RbPositions.TryGetValue(__instance, out var v) ? v : Vector3.zero;
    return false;
  }

  private static bool SetRbPos(Rigidbody __instance, Vector3 value)
  {
    RbPositions[__instance] = value;
    return false;
  }

  private static bool GetRbKinematic(Rigidbody __instance, ref bool __result)
  {
    __result = RbKinematic.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool SetRbKinematic(Rigidbody __instance, bool value)
  {
    RbKinematic[__instance] = value;
    return false;
  }

  private static bool GetRbConstraints(Rigidbody __instance, ref RigidbodyConstraints __result)
  {
    __result = RbConstraints.TryGetValue(__instance, out var v) ? v : RigidbodyConstraints.None;
    return false;
  }

  private static bool SetRbConstraints(Rigidbody __instance, RigidbodyConstraints value)
  {
    RbConstraints[__instance] = value;
    return false;
  }

  private static bool GetRbRotation(Rigidbody __instance, ref Quaternion __result)
  {
    __result = RbRotations.TryGetValue(__instance, out var v) ? v : Quaternion.identity;
    return false;
  }

  private static bool SetRbRotation(Rigidbody __instance, Quaternion value)
  {
    RbRotations[__instance] = value;
    return false;
  }

  private static bool PatchAddForce(Vector3 force, ForceMode mode)
  {
    AppliedForces.Add((force, mode));
    return false;
  }

  private static bool PatchMovePosition(Rigidbody __instance, Vector3 position)
  {
    RbPositions[__instance] = position;
    return false;
  }
}
