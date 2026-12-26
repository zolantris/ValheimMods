using System;
using System.Collections;
using System.Collections.Generic;
using Eldritch.Core;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class XenoAnimationControllerTests
{
  private XenoCoreRigScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    _scope = new XenoCoreRigScope("zolantris.eldritch.tests.anim");
    XenoCoreRigScope.ResetHuntConfigDefaults();
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  private (GameObject root, XenoDroneAI ai, XenoAnimationController ctrl, Animator animator, ParticleSystem bodyBlood, ParticleSystem tailBlood, Collider armCol, Collider tailCol, Transform neckUpDown, Transform neckPivot) CreateFullSkeletonRig()
  {
    var root = new GameObject("XenoRoot");
    root.SetActive(false);

    var ai = root.AddComponent<XenoDroneAI>();
    var effects = AddChild(root.transform, "Effects");
    var tailBloodGo = AddChild(effects, "TailBloodSprayEffect");
    var tailBlood = tailBloodGo.gameObject.AddComponent<ParticleSystem>();

    var visual = AddChild(root.transform, "Visual");
    var animator = visual.gameObject.AddComponent<Animator>();
    var offset = AddChild(visual, "drone_parent_offset");
    var meshSkin = AddChild(offset, "alien_xenos_drone_SK_Xenos_Drone");
    meshSkin.gameObject.AddComponent<SkinnedMeshRenderer>();

    var skel = AddChild(offset, "alien_xenos_drone_SK_Xenos_Drone_skeleton");
    var traj = AddChild(skel, "XenosBiped_TrajectorySHJnt");
    var xenoRoot = AddChild(traj, "XenosBiped_ROOTSHJnt");
    var bodyBloodGo = AddChild(xenoRoot, "BloodSprayEffect");
    var bodyBlood = bodyBloodGo.gameObject.AddComponent<ParticleSystem>();

    var spine01 = AddChild(xenoRoot, "XenosBiped_Spine_01SHJnt");
    var spine02 = AddChild(spine01, "XenosBiped_Spine_02SHJnt");
    var spine03 = AddChild(spine02, "XenosBiped_Spine_03SHJnt");
    var spineTop = AddChild(spine03, "XenosBiped_Spine_TopSHJnt");
    var neckUpDown = AddChild(spineTop, "XenosBiped_Neck_01SHJnt");
    var neckPivot = AddChild(neckUpDown, "XenosBiped_Neck_TopSHJnt");
    AddChild(neckPivot, "XenosBiped_Head_JawSHJnt");

    var leftHip = AddChild(xenoRoot, "XenosBiped_l_Leg_HipSHJnt");
    var lKnee1 = AddChild(leftHip, "XenosBiped_l_Leg_Knee1SHJnt");
    var lKnee2 = AddChild(lKnee1, "XenosBiped_l_Leg_Knee2_CurveSHJnt");
    var lAnkle = AddChild(lKnee2, "XenosBiped_l_Leg_AnkleSHJnt");
    var lToe = AddChild(lAnkle, "XenosBiped_l_Toe02_Base_SHJnt");
    var footPad = AddChild(lToe, "foot_pad_collider");
    footPad.gameObject.AddComponent<BoxCollider>();

    var rightHip = AddChild(xenoRoot, "XenosBiped_r_Leg_HipSHJnt");
    var rKnee1 = AddChild(rightHip, "XenosBiped_r_Leg_Knee1SHJnt");
    var rKnee2 = AddChild(rKnee1, "XenosBiped_r_Leg_Knee2_CurveSHJnt");
    var rAnkle = AddChild(rKnee2, "XenosBiped_r_Leg_AnkleSHJnt");
    AddChild(rAnkle, "XenosBiped_r_Toe02_Base_SHJnt");

    var tailRoot = AddChild(xenoRoot, "XenosBiped_TailRoot_SHJnt");
    var tailBlade = AddChild(tailRoot, "XenosBiped_TailBlade_SHJnt");
    var tailColGo = AddChild(tailBlade, "xeno_tail_attack_collider");
    var tailCol = tailColGo.gameObject.AddComponent<BoxCollider>();

    var lClav = AddChild(spine03, "XenosBiped_l_Arm_ClavicleSHJnt");
    var lShoulder = AddChild(lClav, "XenosBiped_l_Arm_ShoulderSHJnt");
    var armColGo = AddChild(lShoulder, "xeno_arm_attack_collider");
    var armCol = armColGo.gameObject.AddComponent<BoxCollider>();

    var rClav = AddChild(spine03, "XenosBiped_r_Arm_ClavicleSHJnt");
    AddChild(rClav, "XenosBiped_r_Arm_ShoulderSHJnt");

    // Activate before adding XenoAnimationController so GetComponentInParent<XenoDroneAI>()
    // finds `ai` (includeInactive defaults to false in Unity/NUnity).
    root.SetActive(true);

    var ctrl = root.AddComponent<XenoAnimationController>();
    ctrl.OwnerAI = ai;
    ctrl.animator = animator;
    ai.animationController = ctrl;

    return (root, ai, ctrl, animator, bodyBlood, tailBlood, armCol, tailCol, neckUpDown, neckPivot);
  }

  private static Transform AddChild(Transform parent, string name)
  {
    var go = new GameObject(name);
    go.transform.SetParent(parent, false);
    return go.transform;
  }

  [Test]
  public void AwakeAndOnEnable_BindHierarchyCollidersJointsAndBloodEffects()
  {
    var (_, ai, ctrl, _, bodyBlood, tailBlood, armCol, tailCol, neckUpDown, neckPivot) = CreateFullSkeletonRig();

    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");
    XenoCoreRigScope.InvokeMethod(ctrl, "OnEnable");
    XenoCoreRigScope.InvokeMethod(ctrl, "OnDisable");

    Assert.That(ctrl.OwnerAI, Is.SameAs(ai));
    Assert.That(ctrl.xenoSkinnedMeshRenderer != null, Is.True);
    Assert.That(ctrl.neckUpDown, Is.SameAs(neckUpDown));
    Assert.That(ctrl.neckPivot, Is.SameAs(neckPivot));
    Assert.That(ctrl.attackArmColliders, Does.Contain(armCol));
    Assert.That(ctrl.attackTailColliders, Does.Contain(tailCol));
    Assert.That(ctrl.footColliders, Has.Count.EqualTo(1));
    Assert.That(ctrl.leftArmJoints.Count, Is.GreaterThanOrEqualTo(1));
    Assert.That(ctrl.rightArmJoints.Count, Is.GreaterThanOrEqualTo(1));
    Assert.That(ctrl.tailJoints.Count, Is.GreaterThanOrEqualTo(2));
    Assert.That(ctrl.allAnimationJoints.ContainsKey("XenosBiped_ROOTSHJnt"), Is.True);
    Assert.That(XenoCoreRigScope.GetField<ParticleSystem>(ctrl, "_bodyBloodEffects"), Is.SameAs(bodyBlood));
    Assert.That(XenoCoreRigScope.GetField<ParticleSystem>(ctrl, "_tailBloodEffects"), Is.SameAs(tailBlood));
  }

  [Test]
  public void AnimatorEnableDisableMoveSpeedAndBasicTriggers_UpdateAnimatorState()
  {
    var (_, _, ctrl, animator, _, _, _, _, _, _) = CreateFullSkeletonRig();
    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");

    ctrl.DisableAnimator();
    Assert.That(animator.enabled, Is.False);
    ctrl.EnableAnimator();
    Assert.That(animator.enabled, Is.True);

    ctrl.SetMoveSpeed(9f);
    Assert.That(ctrl.GetAnimationMoveSpeed(), Is.EqualTo(4f));
    ctrl.SetMoveSpeed(-5f);
    Assert.That(ctrl.GetAnimationMoveSpeed(), Is.EqualTo(-1f));

    // Null animator guards
    ctrl.animator = null!;
    ctrl.DisableAnimator();
    ctrl.EnableAnimator();
    ctrl.SetMoveSpeed(1f);
    ctrl.PlayDead();
    ctrl.animator = animator;

    ctrl.PlayAwake();
    Assert.That(_scope.Anim(animator).Triggers, Does.Contain(XenoAnimationController.AwakeTrigger));

    ctrl.PlaySleep();
    Assert.That(_scope.Anim(animator).Triggers, Does.Contain(XenoAnimationController.Sleep));
    Assert.That(_scope.Anim(animator).Bools[XenoAnimationController.Move], Is.False);

    ctrl.PlayDead();
    Assert.That(_scope.Anim(animator).Triggers, Does.Contain(XenoAnimationController.Die));
    Assert.That(_scope.Anim(animator).Bools[XenoAnimationController.Move], Is.False);

    ctrl.SetAttackSpeed(5f, skipValidation: true);
    Assert.That(ctrl.GetAttackSpeed(), Is.EqualTo(2f));
    ctrl.SetAttackSpeed(0.1f, skipValidation: false);
    Assert.That(ctrl.GetAttackSpeed(), Is.EqualTo(0.5f));
    // Same value with skipValidation: false is skipped
    ctrl.SetAttackSpeed(0.5f, skipValidation: false);
    Assert.That(ctrl.GetAttackSpeed(), Is.EqualTo(0.5f));
  }

  [Test]
  public void ApplyPoseSnapshotAndRestorePose_RoundTripJointLocalTransforms()
  {
    var (_, _, ctrl, _, _, _, _, _, _, _) = CreateFullSkeletonRig();
    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");

    ctrl.poseVariant = XenoAnimationPoses.Variants.Crouch;
    ctrl.ApplySelectedVariantPose();

    var rootPos = ctrl.xenoRoot.localPosition;
    Assert.That(rootPos, Is.EqualTo(XenoAnimationPoses.Crouch["XenosBiped_ROOTSHJnt"].Position));

    ctrl.SnapshotCurrentPose();
    Assert.That(ctrl.poseSnapshot.ContainsKey("XenosBiped_ROOTSHJnt"), Is.True);

    ctrl.ApplyPose(XenoAnimationPoses.Variants.Idle);
    Assert.That(ctrl.xenoRoot.localPosition, Is.EqualTo(XenoAnimationPoses.Idle["XenosBiped_ROOTSHJnt"].Position));

    ctrl.RestorePoseFrom(ctrl.poseSnapshot);
    Assert.That(ctrl.xenoRoot.localPosition, Is.EqualTo(rootPos));
  }

  [Test]
  public void PlayAttackStopAttackAttackModeAndRandomization_ControlCollidersAndAnimator()
  {
    var (_, ai, ctrl, animator, _, _, armCol, tailCol, _, _) = CreateFullSkeletonRig();
    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");

    // Not attacking -> early return
    ai.CurrentState = XenoDroneAI.XenoAIState.Idle;
    ctrl.PlayAttack(0, canRandomize: false);
    Assert.That(_scope.Anim(animator).Triggers, Is.Empty);

    // Attacking with arm mode triggers AttackSingle and schedules delayed arm collider enable
    ai.CurrentState = XenoDroneAI.XenoAIState.Attack;
    ctrl.SetAttackMode(0);
    ctrl.PlayAttack(0, canRandomize: false);
    Assert.That(_scope.Anim(animator).Triggers, Does.Contain(XenoAnimationController.AttackSingle));
    Assert.That(_scope.InvokedCalls, Has.Count.EqualTo(1));
    Assert.That(_scope.InvokedCalls[0].MethodName, Is.EqualTo(nameof(XenoAnimationController.EnableArmCollider)));

    // Calling EnableAttackCollidersDelayed while already pending is a no-op
    ctrl.EnableAttackCollidersDelayed(true, false, 0.2f);
    Assert.That(_scope.InvokedCalls, Has.Count.EqualTo(1));
    ctrl.EnableArmCollider();
    Assert.That(_scope.Col(armCol).Enabled, Is.True);

    // Toggle colliders directly
    ctrl.EnableAttackColliders(false, true);
    Assert.That(_scope.Col(armCol).Enabled, Is.False);
    Assert.That(_scope.Col(tailCol).Enabled, Is.True);

    ctrl.DisableAttackColliders();
    Assert.That(_scope.Col(armCol).Enabled, Is.False);
    Assert.That(_scope.Col(tailCol).Enabled, Is.False);

    // StopAttack when AutoAttack is true clears AutoAttack and triggers ManualAttackCompleteTrigger
    _scope.Anim(animator).Bools[XenoAnimationController.AutoAttack] = true;
    Assert.That(ctrl.IsRunningAttack(), Is.True);
    ctrl.StopAttack();
    Assert.That(_scope.Anim(animator).Bools[XenoAnimationController.AutoAttack], Is.False);
    Assert.That(_scope.Anim(animator).Triggers, Does.Contain(XenoAnimationController.ManualAttackCompleteTrigger));

    // StopAttack when AutoAttack is false returns early
    var trigCount = _scope.Anim(animator).Triggers.Count;
    ctrl.StopAttack();
    Assert.That(_scope.Anim(animator).Triggers.Count, Is.EqualTo(trigCount));

    // TryRandomizeAttackMode: tail branch then cooldown skip then arm branch
    XenoAnimationController.ChanceToArmAttack = 0.5f;
    XenoAnimationController.ChanceToTailAttack = 0.5f;
    _scope.Unity.StepFixedUpdate(0.1f);
    _scope.RandomValue = 0.9f;
    ctrl.PlayAttack(canRandomize: true);
    Assert.That(_scope.Anim(animator).Ints[XenoAnimationController.AttackMode], Is.EqualTo(1));

    // Cooldown prevents re-randomizing immediately
    _scope.RandomValue = 0.1f;
    ctrl.TryRandomizeAttackMode();
    Assert.That(_scope.Anim(animator).Ints[XenoAnimationController.AttackMode], Is.EqualTo(1));

    // After interval -> switches to arm (0)
    _scope.Unity.StepFixedUpdate(ctrl.nextUpdateInterval + 0.5f);
    _scope.RandomValue = 0.1f;
    ctrl.TryRandomizeAttackMode();
    Assert.That(_scope.Anim(animator).Ints[XenoAnimationController.AttackMode], Is.EqualTo(0));
  }

  [Test]
  public void BloodEffectsAndCooldown_PlayStopAndResetState()
  {
    var (_, _, ctrl, _, bodyBlood, tailBlood, _, tailCol, _, _) = CreateFullSkeletonRig();
    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");
    tailCol.transform.position = new Vector3(1f, 2f, 3f);

    Assert.That(ctrl.IsBleeding(), Is.False);
    ctrl.PlayBloodEffect();
    Assert.That(_scope.Ps(bodyBlood).PlayCount, Is.EqualTo(1));
    Assert.That(ctrl.IsBleeding(), Is.True);

    // Blocked while cooldown flag false
    ctrl.PlayBloodEffect();
    Assert.That(_scope.Ps(bodyBlood).PlayCount, Is.EqualTo(1));

    // Reset while still playing stays blocked
    ctrl.ResetBloodCooldown();
    ctrl.PlayTailBloodEffect();
    Assert.That(_scope.Ps(tailBlood).PlayCount, Is.EqualTo(0));

    // Stop body blood -> reset allows tail blood effect
    bodyBlood.Stop();
    ctrl.ResetBloodCooldown();
    ctrl.PlayTailBloodEffect();
    Assert.That(_scope.Ps(tailBlood).PlayCount, Is.EqualTo(1));
    Assert.That(_scope.Ps(tailBlood).LastStopBehavior, Is.EqualTo(ParticleSystemStopBehavior.StopEmittingAndClear));
    Assert.That(tailBlood.transform.position, Is.EqualTo(tailCol.transform.position));

    ctrl.StopTailBloodEffect();
    Assert.That(_scope.Ps(tailBlood).IsPlaying, Is.False);
    Assert.That(tailBlood.transform.position, Is.EqualTo(tailCol.transform.position));
  }

  [Test]
  public void GetSkipKeysAndGetCommonKeys_FilterByRegexAndCaseInsensitivity()
  {
    var a = new Dictionary<string, JointPose>
    {
      ["XenosBiped_ROOTSHJnt"] = default,
      ["XenosBiped_TailRoot_SHJnt"] = default,
      ["XenosBiped_Neck_TopSHJnt"] = default,
      ["OnlyInA"] = default
    };
    var b = new Dictionary<string, JointPose>
    {
      ["XenosBiped_ROOTSHJnt"] = default,
      ["XenosBiped_TailRoot_SHJnt"] = default,
      ["XenosBiped_Neck_TopSHJnt"] = default,
      ["OnlyInB"] = default
    };

    var allSkip = XenoAnimationController.GetSkipKeys(a);
    Assert.That(allSkip, Has.Count.EqualTo(4));

    var filteredSkip = XenoAnimationController.GetSkipKeys(a, new List<string> { "tail", "neck" });
    Assert.That(filteredSkip, Is.EquivalentTo(new[] { "XenosBiped_TailRoot_SHJnt", "XenosBiped_Neck_TopSHJnt" }));

    var commonAll = XenoAnimationController.GetCommonKeys(a, b);
    Assert.That(commonAll, Has.Count.EqualTo(3));

    var commonFiltered = XenoAnimationController.GetCommonKeys(a, b, new List<string> { "neck" });
    Assert.That(commonFiltered, Is.EquivalentTo(new[] { "XenosBiped_ROOTSHJnt", "XenosBiped_TailRoot_SHJnt" }));
  }

  [Test]
  public void GetFurthestToe_HandlesNullSingleAndForwardProjection()
  {
    var (root, _, ctrl, _, _, _, _, _, _, _) = CreateFullSkeletonRig();
    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");
    root.transform.rotation = Quaternion.identity;

    var l = ctrl.leftToeTransform;
    var r = ctrl.rightToeTransform;

    ctrl.leftToeTransform = null!;
    ctrl.rightToeTransform = null!;
    Assert.That(ctrl.GetFurthestToe(), Is.Null);

    ctrl.leftToeTransform = l;
    Assert.That(ctrl.GetFurthestToe(), Is.SameAs(l));

    ctrl.leftToeTransform = null!;
    ctrl.rightToeTransform = r;
    Assert.That(ctrl.GetFurthestToe(), Is.SameAs(r));

    ctrl.leftToeTransform = l;
    l.position = new Vector3(0f, 0f, 3f);
    r.position = new Vector3(0f, 0f, 1f);
    Assert.That(ctrl.GetFurthestToe(), Is.SameAs(l));

    r.position = new Vector3(0f, 0f, 5f);
    Assert.That(ctrl.GetFurthestToe(), Is.SameAs(r));
  }

  [Test]
  public void LateUpdate_AppliesHeadAnglesCollidersOffsetAndBufferedPoses()
  {
    var (root, ai, ctrl, animator, _, _, armCol, tailCol, neckUpDown, neckPivot) = CreateFullSkeletonRig();
    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");

    // Target below and to the right within hunting range triggers PointHeadTowardTarget
    var targetGo = new GameObject("target");
    targetGo.transform.position = new Vector3(5f, -3f, 5f);
    ai.PrimaryTarget = targetGo.transform;
    ai.DeltaPrimaryTarget = 10f;
    ai.CurrentState = XenoDroneAI.XenoAIState.Hunt;
    neckUpDown.position = new Vector3(0f, 2f, 0f);
    root.transform.rotation = Quaternion.identity;

    _scope.Col(armCol).Enabled = true;
    _scope.Col(tailCol).Enabled = true;
    _scope.Unity.StepUpdate(0.1f);

    // Enqueue a late pose via LerpToPose.
    // Note: transform is supplied explicitly on endPose because LerpToPose's final snap
    // currently assigns `b` directly without attaching `tr` (flagged as a bug in report).
    var startPose = new Dictionary<string, JointPose>
    {
      ["XenosBiped_ROOTSHJnt"] = new(Vector3.zero, Quaternion.identity, ctrl.xenoRoot)
    };
    var endPose = new Dictionary<string, JointPose>
    {
      ["XenosBiped_ROOTSHJnt"] = new(new Vector3(1f, 2f, 3f), Quaternion.Euler(0f, 90f, 0f), ctrl.xenoRoot)
    };
    var e = ctrl.LerpToPose(ctrl.allAnimationJoints, startPose, endPose, null!, null!, 0f, XenoAnimationController.curveEaseInOut);
    while (e.MoveNext()) { }

    XenoCoreRigScope.InvokeMethod(ctrl, "LateUpdate");

    Assert.That(_scope.Col(armCol).Enabled, Is.False);
    Assert.That(_scope.Col(tailCol).Enabled, Is.False);
    Assert.That(ctrl.xenoRoot.localPosition, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(neckPivot.localRotation, Is.Not.EqualTo(Quaternion.identity));

    // Arm attack state shifts animationOffset toward armAttackOffsetPosition
    ctrl.animationOffset.localPosition = new Vector3(0f, -0.7f, -0.48f);
    _scope.Anim(animator).CurrentStates[1] = XenoCoreRigScope.MakeStateInfo("attack_arms");
    Assert.That(ctrl.IsAnimatingArmAttack(), Is.True);
    XenoCoreRigScope.InvokeMethod(ctrl, "LateUpdate");
    Assert.That(ctrl.animationOffset.localPosition.z, Is.GreaterThan(-0.48f));
  }

  [Test]
  public void Coroutines_LerpBetweenPosesTailAttackJumpAndSleep_ExecuteCleanly()
  {
    var (root, ai, ctrl, animator, _, tailBlood, _, tailCol, _, _) = CreateFullSkeletonRig();
    root.SetActive(true);
    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");
    XenoCoreRigScope.InvokeMethod(ctrl, "OnEnable");

    // LerpBetweenPoses with Start, End, Pause, and OnComplete callbacks
    var events = new List<string>();
    var transitions = new List<PoseTransition>
    {
      new() { PoseData = XenoAnimationPoses.Idle, Speed = 0f },
      new()
      {
        PoseData = XenoAnimationPoses.Crouch,
        Speed = 0.02f,
        Pause = 0.02f,
        SpeedCurve = XenoAnimationController.curveEaseOut,
        OnStart = () => events.Add("start"),
        OnEnd = () => events.Add("end")
      }
    };

    var e = ctrl.LerpBetweenPoses(transitions, null!, () => events.Add("done"));
    var guard = 0;
    while (e.MoveNext() && guard++ < 50)
    {
      if (e.Current is IEnumerator inner)
      {
        while (inner.MoveNext() && guard++ < 50)
        {
          _scope.Unity.StepUpdate(0.02f);
        }
      }
    }
    Assert.That(events, Is.EqualTo(new[] { "start", "end", "done" }));

    // Tail attack start + blood effect + stop when empty latePoseTargets
    XenoAnimationController.CanPlayBloodAttackOnTailHit = true;
    ai.Health = 50f;
    ai.MaxHealth = 100f;
    _scope.Ps(tailBlood).IsPlaying = false;
    ctrl.TailAttackManualAnimation_Start();
    for (var i = 0; i < 40; i++)
    {
      _scope.Unity.StepFrame(0.05f, 1);
    }
    // Manual tail attack stop when idle is a no-op
    ctrl.TailAttackManualAnimation_Stop();

    // Start tail attack and stop it cleanly when _latePoseTargets has no skipped keys
    ctrl.TailAttackManualAnimation_Start(new List<string> { "NonMatchingKey" });
    ctrl.TailAttackManualAnimation_Stop();

    // LerpToSelectedVariantPose triggers setup + snapshot + transition routine
    ctrl.LerpToSelectedVariantPose();
    ctrl.TailAttackManualAnimation_Stop();

    // PlayDodgeAnimation / PlayJump / StopDodgeAnimation
    ai.lastTouchedLand = 0f;
    ctrl.PlayDodgeAnimation(Vector3.forward);
    Assert.That(_scope.Anim(animator).Bools[XenoAnimationController.JumpTrigger], Is.True);
    ctrl.PlayJump(); // already running -> no-op
    for (var i = 0; i < 20; i++)
    {
      _scope.Unity.StepFrame(0.05f, 1);
    }
    ctrl.StopDodgeAnimation();

    // PlaySleepingAnimation false is no-op; true starts coroutine and exits when !IsSleeping
    ai.CurrentState = XenoDroneAI.XenoAIState.Sleeping;
    ctrl.PlaySleepingAnimation(false);
    ctrl.PlaySleepingAnimation(true);
    ctrl.PlaySleepingAnimation(true); // already running -> no-op
    ctrl.StartSleepAnimation();
    ai.CurrentState = XenoDroneAI.XenoAIState.Idle;
    for (var i = 0; i < 50; i++)
    {
      _scope.Unity.StepFrame(0.1f, 1);
    }

    // AddCapsuleCollidersToAllJoints adds SphereCollider to joints missing colliders
    ctrl.AddCapsuleCollidersToAllJoints();
    Assert.That(ctrl.allColliders.Count, Is.GreaterThanOrEqualTo(1));

    // ToggleColliderList safely skips null entries
    Assert.DoesNotThrow(() => XenoAnimationController.ToggleColliderList(new Collider[] { null!, tailCol }, true));
  }

  [Test]
  public void LateUpdate_InTailAttackState_AutoStartsManualTailAttackRoutine()
  {
    var (root, ai, ctrl, animator, _, _, _, _, _, _) = CreateFullSkeletonRig();
    root.SetActive(true);
    XenoCoreRigScope.InvokeMethod(ctrl, "Awake");
    XenoCoreRigScope.InvokeMethod(ctrl, "OnEnable");

    _scope.Anim(animator).CurrentStates[1] = XenoCoreRigScope.MakeStateInfo("attack_tail");
    Assert.That(ctrl.IsAnimatingTailAttack(), Is.True);

    XenoCoreRigScope.InvokeMethod(ctrl, "LateUpdate");
    var handle = XenoCoreRigScope.GetField<CoroutineHandle>(ctrl, "_tailAttackTransitionRoutine");
    Assert.That(handle!.IsRunning, Is.True);

    ctrl.TailAttackManualAnimation_Stop();
  }
}
