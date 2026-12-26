using System;
using System.Collections;
using System.Collections.Generic;
using Eldritch.Core;
using Eldritch.Core.Nav;
using Eldritch.Valheim;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class XenoDroneAITests
{
  private sealed class FakePathfindingShim : IPathfindingShim
  {
    public bool GetPathResult;
    public List<Vector3> NextCorners = new();
    public bool FindValidPointResult;
    public Vector3 NextValidPoint;
    public bool HavePathResult;

    public bool GetPath(Vector3 from, Vector3 to, List<Vector3> path, int agentType, bool requireFullPath = false, bool cleanup = true, bool havePath = false)
    {
      path?.Clear();
      if (GetPathResult && path != null)
      {
        path.AddRange(NextCorners);
      }
      return GetPathResult;
    }

    public bool TrySnapToNav(Vector3 center, int agentType, out Vector3 snapped)
    {
      snapped = center;
      return FindValidPointResult;
    }

    public bool FindValidPoint(out Vector3 point, Vector3 center, float range, int agentType)
    {
      point = FindValidPointResult ? NextValidPoint : center;
      return FindValidPointResult;
    }

    public bool HavePath(Vector3 from, Vector3 to, int agentType) => HavePathResult;
  }

  private XenoCoreRigScope _scope = null!;
  private FakePathfindingShim _navShim = null!;

  [SetUp]
  public void SetUp()
  {
    _scope = new XenoCoreRigScope("zolantris.eldritch.tests.droneai");
    XenoCoreRigScope.ResetHuntConfigDefaults();
    _navShim = new FakePathfindingShim();
    Eldritch.Core.Nav.Pathfinding.Register(_navShim);
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  private (GameObject go, XenoDroneAI ai, XenoAIMovementController move, Rigidbody rb, XenoAnimationController animCtrl, Animator animator, AbilityManager abilityMgr, XenoAudioController audioCtrl, ParticleSystem bodyBlood, ParticleSystem tailBlood) CreateRig(bool activate = false)
  {
    var go = new GameObject("XenoDrone");
    go.SetActive(false);

    var rb = go.AddComponent<Rigidbody>();
    var move = go.AddComponent<XenoAIMovementController>();
    XenoCoreRigScope.SetField(move, "_rb", rb);

    var visualGo = new GameObject("Visual");
    visualGo.transform.SetParent(go.transform, false);
    var animator = visualGo.gameObject.AddComponent<Animator>();

    var offsetGo = new GameObject("drone_parent_offset");
    offsetGo.transform.SetParent(visualGo.transform, false);
    var meshSkinGo = new GameObject("alien_xenos_drone_SK_Xenos_Drone");
    meshSkinGo.transform.SetParent(offsetGo.transform, false);
    meshSkinGo.AddComponent<SkinnedMeshRenderer>();

    var skelGo = new GameObject("alien_xenos_drone_SK_Xenos_Drone_skeleton");
    skelGo.transform.SetParent(offsetGo.transform, false);
    var trajGo = new GameObject("XenosBiped_TrajectorySHJnt");
    trajGo.transform.SetParent(skelGo.transform, false);
    var xenoRootGo = new GameObject("XenosBiped_ROOTSHJnt");
    xenoRootGo.transform.SetParent(trajGo.transform, false);

    var spine01Go = new GameObject("XenosBiped_Spine_01SHJnt");
    spine01Go.transform.SetParent(xenoRootGo.transform, false);
    var spine02Go = new GameObject("XenosBiped_Spine_02SHJnt");
    spine02Go.transform.SetParent(spine01Go.transform, false);
    var spine03Go = new GameObject("XenosBiped_Spine_03SHJnt");
    spine03Go.transform.SetParent(spine02Go.transform, false);
    var spineTopGo = new GameObject("XenosBiped_Spine_TopSHJnt");
    spineTopGo.transform.SetParent(spine03Go.transform, false);
    var neckUpDownGo = new GameObject("XenosBiped_Neck_01SHJnt");
    neckUpDownGo.transform.SetParent(spineTopGo.transform, false);
    var neckGo = new GameObject("XenosBiped_Neck_TopSHJnt");
    neckGo.transform.SetParent(neckUpDownGo.transform, false);

    var lHipGo = new GameObject("XenosBiped_l_Leg_HipSHJnt");
    lHipGo.transform.SetParent(xenoRootGo.transform, false);
    var lKnee1Go = new GameObject("XenosBiped_l_Leg_Knee1SHJnt");
    lKnee1Go.transform.SetParent(lHipGo.transform, false);
    var lKnee2Go = new GameObject("XenosBiped_l_Leg_Knee2_CurveSHJnt");
    lKnee2Go.transform.SetParent(lKnee1Go.transform, false);
    var lAnkleGo = new GameObject("XenosBiped_l_Leg_AnkleSHJnt");
    lAnkleGo.transform.SetParent(lKnee2Go.transform, false);
    new GameObject("XenosBiped_l_Toe02_Base_SHJnt").transform.SetParent(lAnkleGo.transform, false);

    var rHipGo = new GameObject("XenosBiped_r_Leg_HipSHJnt");
    rHipGo.transform.SetParent(xenoRootGo.transform, false);
    var rKnee1Go = new GameObject("XenosBiped_r_Leg_Knee1SHJnt");
    rKnee1Go.transform.SetParent(rHipGo.transform, false);
    var rKnee2Go = new GameObject("XenosBiped_r_Leg_Knee2_CurveSHJnt");
    rKnee2Go.transform.SetParent(rKnee1Go.transform, false);
    var rAnkleGo = new GameObject("XenosBiped_r_Leg_AnkleSHJnt");
    rAnkleGo.transform.SetParent(rKnee2Go.transform, false);
    new GameObject("XenosBiped_r_Toe02_Base_SHJnt").transform.SetParent(rAnkleGo.transform, false);

    new GameObject("XenosBiped_TailRoot_SHJnt").transform.SetParent(xenoRootGo.transform, false);

    var lClavGo = new GameObject("XenosBiped_l_Arm_ClavicleSHJnt");
    lClavGo.transform.SetParent(spine03Go.transform, false);
    new GameObject("XenosBiped_l_Arm_ShoulderSHJnt").transform.SetParent(lClavGo.transform, false);
    var rClavGo = new GameObject("XenosBiped_r_Arm_ClavicleSHJnt");
    rClavGo.transform.SetParent(spine03Go.transform, false);
    new GameObject("XenosBiped_r_Arm_ShoulderSHJnt").transform.SetParent(rClavGo.transform, false);

    var effectsGo = new GameObject("Effects");
    effectsGo.transform.SetParent(go.transform, false);
    var tailBloodGo = new GameObject("TailBloodSprayEffect");
    tailBloodGo.transform.SetParent(effectsGo.transform, false);
    var tailBlood = tailBloodGo.AddComponent<ParticleSystem>();

    var bodyBloodGo = new GameObject("BloodSprayEffect");
    bodyBloodGo.transform.SetParent(xenoRootGo.transform, false);
    var bodyBlood = bodyBloodGo.AddComponent<ParticleSystem>();

    var animCtrl = go.AddComponent<XenoAnimationController>();
    animCtrl.animator = animator;
    animCtrl.neckUpDown = neckUpDownGo.transform;
    animCtrl.neckPivot = neckGo.transform;
    animCtrl.xenoRoot = xenoRootGo.transform;
    XenoCoreRigScope.SetField(animCtrl, "_bodyBloodEffects", bodyBlood);
    XenoCoreRigScope.SetField(animCtrl, "_tailBloodEffects", tailBlood);
    XenoCoreRigScope.InvokeMethod(animCtrl, "InitCoroutineHandlers");
    XenoCoreRigScope.InvokeMethod(animCtrl, "InitAnimators");

    var abilityMgr = go.AddComponent<AbilityManager>();
    abilityMgr.animationController = animCtrl;
    XenoCoreRigScope.SetField(abilityMgr, "_rb", rb);
    XenoCoreRigScope.InvokeMethod(abilityMgr, "InitAbilities");

    var audioCtrl = go.AddComponent<XenoAudioController>();

    var ai = go.AddComponent<XenoDroneAI>();
    ai.movementController = move;
    ai.animationController = animCtrl;
    ai.abilityManager = abilityMgr;
    ai.audioController = audioCtrl;
    move.OwnerAI = ai;
    XenoCoreRigScope.SetField(move, "animationController", animCtrl);
    animCtrl.OwnerAI = ai;
    abilityMgr.AI = ai;
    ai.lastTouchedLand = 0f;

    XenoCoreRigScope.InvokeMethod(ai, "InitCoroutineHandlers");
    XenoCoreRigScope.InvokeMethod(ai, "BindBehaviors");

    if (activate)
    {
      go.SetActive(true);
    }

    return (go, ai, move, rb, animCtrl, animator, abilityMgr, audioCtrl, bodyBlood, tailBlood);
  }

  private static GameObject CreateTarget(string name, Vector3 pos, Vector3? forward = null, bool withRb = true)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    if (forward.HasValue)
    {
      go.transform.rotation = Quaternion.LookRotation(forward.Value, Vector3.up);
    }
    if (withRb)
    {
      go.AddComponent<Rigidbody>();
    }
    return go;
  }

  [Test]
  public void LifecycleInitUpdateOnEnableOnDisableAndGetters_WireAllReferences()
  {
    var (go, ai, move, _, animCtrl, _, _, _, bodyBlood, _) = CreateRig();
    animCtrl.xenoAnimatorRoot = go.transform;
    animCtrl.spine01 = go.transform;
    animCtrl.spine02 = go.transform;
    animCtrl.spine03 = go.transform;
    animCtrl.spineTop = go.transform;
    animCtrl.leftHip = go.transform;
    animCtrl.rightHip = go.transform;
    animCtrl.tailRoot = go.transform;
    animCtrl.leftArm = go.transform;
    animCtrl.rightArm = go.transform;
    animCtrl.leftToeTransform = go.transform;
    animCtrl.rightToeTransform = go.transform;

    XenoCoreRigScope.InvokeMethod(ai, "Awake");
    XenoCoreRigScope.InvokeMethod(ai, "Start");
    XenoCoreRigScope.InvokeMethod(ai, "OnEnable");

    Assert.That(XenoDroneAI.Instances, Does.Contain(ai));
    Assert.That(move.OwnerAI, Is.SameAs(ai));
    Assert.That(animCtrl.OwnerAI, Is.SameAs(ai));

    // Animation getter passthroughs
    Assert.That(ai.xenoAnimatorRoot, Is.SameAs(go.transform));
    Assert.That(ai.xenoRoot, Is.SameAs(animCtrl.xenoRoot));
    Assert.That(ai.spine01, Is.SameAs(go.transform));
    Assert.That(ai.spine02, Is.SameAs(go.transform));
    Assert.That(ai.spine03, Is.SameAs(go.transform));
    Assert.That(ai.spineTop, Is.SameAs(go.transform));
    Assert.That(ai.neckUpDown, Is.SameAs(animCtrl.neckUpDown));
    Assert.That(ai.neckPivot, Is.SameAs(animCtrl.neckPivot));
    Assert.That(ai.leftHip, Is.SameAs(go.transform));
    Assert.That(ai.rightHip, Is.SameAs(go.transform));
    Assert.That(ai.tailRoot, Is.SameAs(go.transform));
    Assert.That(ai.leftArm, Is.SameAs(go.transform));
    Assert.That(ai.rightArm, Is.SameAs(go.transform));
    Assert.That(ai.leftToeTransform, Is.SameAs(go.transform));
    Assert.That(ai.rightToeTransform, Is.SameAs(go.transform));
    Assert.That(ai.leftArmJoints, Is.SameAs(animCtrl.leftArmJoints));
    Assert.That(ai.rightArmJoints, Is.SameAs(animCtrl.rightArmJoints));
    Assert.That(ai.tailJoints, Is.SameAs(animCtrl.tailJoints));
    Assert.That(ai.allColliders, Is.SameAs(animCtrl.allColliders));
    Assert.That(ai.ARMAttackObjName, Is.EqualTo(animCtrl.armAttackObjName));
    Assert.That(ai.tailAttackObjName, Is.EqualTo(animCtrl.tailAttackObjName));

    // Update resets blood cooldown
    _scope.Ps(bodyBlood).IsPlaying = false;
    XenoCoreRigScope.InvokeMethod(ai, "Update");

    XenoCoreRigScope.InvokeMethod(ai, "OnDisable");
    Assert.That(XenoDroneAI.Instances, Does.Not.Contain(ai));
  }

  [Test]
  public void FixedUpdate_UpdatesDeltaTargetAndRespectsDeadAirborneAndManualGuards()
  {
    var (go, ai, move, rb, _, _, _, _, _, _) = CreateRig(activate: true);
    var target = CreateTarget("target", new Vector3(0f, 0f, 10f));
    ai.SetPrimaryTarget(target.transform);

    // Normal grounded tick updates DeltaPrimaryTarget
    ai.lastTouchedLand = 0f;
    ai.CurrentState = XenoDroneAI.XenoAIState.Idle;
    XenoCoreRigScope.InvokeMethod(ai, "FixedUpdate");
    Assert.That(ai.DeltaPrimaryTarget, Is.GreaterThan(0f));

    // Target without RB path
    ai.SetPrimaryTarget(target.transform, null!);
    ai.lastTouchedLand = 0f;
    XenoCoreRigScope.InvokeMethod(ai, "FixedUpdate");
    Assert.That(ai.DeltaPrimaryTarget, Is.GreaterThan(0f));

    // Manual control early return
    ai.SetManualControls(true);
    var prevDelta = ai.DeltaPrimaryTarget;
    target.transform.position = new Vector3(0f, 0f, 30f);
    XenoCoreRigScope.InvokeMethod(ai, "FixedUpdate");
    Assert.That(ai.DeltaPrimaryTarget, Is.EqualTo(prevDelta));
    ai.SetManualControls(false);

    // Dead early return
    ai.CurrentState = XenoDroneAI.XenoAIState.Dead;
    XenoCoreRigScope.InvokeMethod(ai, "FixedUpdate");
    Assert.That(ai.DeltaPrimaryTarget, Is.EqualTo(prevDelta));

    // Airborne early return
    ai.CurrentState = XenoDroneAI.XenoAIState.Idle;
    ai.lastTouchedLand = 5f;
    XenoCoreRigScope.InvokeMethod(ai, "FixedUpdate");
    Assert.That(ai.IsGrounded(), Is.False);

    // Ground layer check resets lastTouchedLand
    var groundGo = new GameObject("ground");
    groundGo.layer = LayerHelpers.TerrainLayer;
    var groundCol = groundGo.AddComponent<BoxCollider>();
    ai.UpdateLastTouchGround(null!);
    Assert.That(ai.IsGrounded(), Is.False);
    ai.UpdateLastTouchGround(groundCol);
    Assert.That(ai.IsGrounded(), Is.True);
    Assert.That(ai.lastTouchedLand, Is.EqualTo(0f));

    // Missing movementController / Rb returns cleanly
    ai.movementController = null!;
    Assert.DoesNotThrow(() => XenoCoreRigScope.InvokeMethod(ai, "FixedUpdate"));
    ai.movementController = move;
    _ = rb;
  }

  [Test]
  public void StateTransitions_DeadSleepAttackHealthAndBleed_EnforceInvariants()
  {
    var (_, ai, _, rb, _, animator, _, _, bodyBlood, _) = CreateRig();

    // Damage clamps to 0 and triggers death at <= 0.1
    ai.UpdateHealth(80f);
    Assert.That(ai.Health, Is.EqualTo(80f));
    ai.ApplyDamage(40f);
    Assert.That(ai.Health, Is.EqualTo(40f));
    Assert.That(ai.IsDead(), Is.False);
    Assert.That(_scope.Ps(bodyBlood).PlayCount, Is.EqualTo(1));

    ai.ApplyDamage(-10f);
    Assert.That(ai.Health, Is.EqualTo(0f));
    Assert.That(ai.IsDead(), Is.True);
    Assert.That(_scope.Rb(rb).IsKinematic, Is.True);

    // SetDead is idempotent
    var trigCount = _scope.Anim(animator).Triggers.Count;
    ai.SetDead();
    Assert.That(_scope.Anim(animator).Triggers.Count, Is.EqualTo(trigCount));

    // StartAttackBehavior blocked when dead
    ai.StartAttackBehavior();
    Assert.That(ai.IsDead(), Is.True);

    // Sleep & StopSleeping
    ai.CurrentState = XenoDroneAI.XenoAIState.Idle;
    ai.StopSleeping(); // no-op when not sleeping
    ai.StartSleeping();
    Assert.That(ai.IsSleeping(), Is.True);
    Assert.That(_scope.Rb(rb).Constraints, Is.EqualTo(RigidbodyConstraints.FreezeRotation));

    ai.StopSleeping();
    Assert.That(ai.CurrentState, Is.EqualTo(XenoDroneAI.XenoAIState.Idle));
    Assert.That(_scope.Rb(rb).Constraints, Is.EqualTo(XenoDroneAI.FreezeXZ));
    Assert.That(_scope.Rb(rb).IsKinematic, Is.False);
    Assert.That(_scope.Anim(animator).Enabled, Is.True);

    // Attack start/stop
    ai.StartAttackBehavior();
    Assert.That(ai.IsAttacking(), Is.True);
    ai.StopAttackBehavior();

    // Bleed with null animationController is safe
    var savedAnim = ai.animationController;
    ai.animationController = null!;
    Assert.DoesNotThrow(() => ai.Bleed());
    ai.animationController = savedAnim;
  }

  [Test]
  public void TargetingAndPackHelpers_SelectClosestEnemyAndAllyAndClearDeadTarget()
  {
    var (_, ai, _, _, _, _, _, _, _, _) = CreateRig();
    ai.PackId = 1;
    ai.transform.position = Vector3.zero;

    var (_, ally, _, _, _, _, _, _, _, _) = CreateRig();
    ally.PackId = 1;
    ally.Health = 100f;
    ally.transform.position = new Vector3(4f, 0f, 0f);

    var (_, otherPack, _, _, _, _, _, _, _, _) = CreateRig();
    otherPack.PackId = 2;
    otherPack.transform.position = new Vector3(8f, 0f, 0f);

    var (_, deadOther, _, _, _, _, _, _, _, _) = CreateRig();
    deadOther.PackId = 2;
    deadOther.CurrentState = XenoDroneAI.XenoAIState.Dead;
    deadOther.transform.position = new Vector3(1f, 0f, 0f);

    XenoDroneAI.Instances.Add(ai);
    XenoDroneAI.Instances.Add(ally);
    XenoDroneAI.Instances.Add(otherPack);
    XenoDroneAI.Instances.Add(deadOther);

    Assert.That(ai.FindNearestAlly(), Is.SameAs(ally));
    Assert.That(ai.GetClosestTargetDifferentPack(), Is.SameAs(otherPack));

    var enemies = ai.GetAllEnemies();
    Assert.That(enemies, Does.Contain(ally.gameObject));
    Assert.That(enemies, Does.Contain(otherPack.gameObject));
    Assert.That(enemies, Does.Not.Contain(ai.gameObject));
    Assert.That(enemies, Does.Not.Contain(deadOther.gameObject));

    // Dead cached target gets cleared; active enemy in registry is acquired
    ai.PrimaryTarget = deadOther.transform;
    ai.CachedPrimaryTargetXeno = deadOther;
    EnemyRegistry.ActiveEnemies.Add(otherPack.gameObject);
    ai.UpdatePrimaryTarget();
    Assert.That(ai.PrimaryTarget, Is.SameAs(otherPack.transform));
    Assert.That(ai.CurrentState, Is.EqualTo(XenoDroneAI.XenoAIState.Hunt));

    // No enemy in registry clears dead target and returns
    EnemyRegistry.ActiveEnemies.Clear();
    ai.PrimaryTarget = null!;
    ai.UpdatePrimaryTarget();
    Assert.That(ai.PrimaryTarget, Is.Null);
  }

  [Test]
  public void BehaviorUpdatesAndStateBooleans_CoverDeathFleeRoamHuntAttackAndSleep()
  {
    var (go, ai, move, _, animCtrl, animator, _, _, _, _) = CreateRig();
    var cfg = XenoDroneConfig.xenoHuntBehaviorConfig;
    var target = CreateTarget("target", new Vector3(0f, 0f, 10f), Vector3.forward);

    // State booleans
    ai.PrimaryTarget = null!;
    Assert.That(ai.IsInHuntingRange(), Is.False);
    Assert.That(ai.IsInAttackReachRange(), Is.False);

    ai.PrimaryTarget = target.transform;
    ai.DeltaPrimaryTarget = 10f;
    cfg.minHuntDistance = 2f;
    cfg.maxTargetDistance = 50f;
    Assert.That(ai.IsOutOfHuntRange(), Is.False);
    Assert.That(ai.IsInHuntingRange(), Is.True);
    ai.DeltaPrimaryTarget = 60f;
    Assert.That(ai.IsOutOfHuntRange(), Is.True);

    ai.DeltaPrimaryTarget = 4f;
    Assert.That(ai.IsInLeapRange(), Is.True);

    ai.attackHitRange = 5f;
    ai.DeltaPrimaryTarget = 2f;
    XenoDroneAI.AttackRangeCanSkipLOS = true;
    Assert.That(ai.IsInAttackReachRange(), Is.True);

    XenoDroneAI.AttackRangeCanSkipLOS = false;
    _scope.OnSphereCast = (Vector3 o, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(o + d, -d, 1f);
      return true;
    };
    _scope.Unity.StepUpdate(1f);
    Assert.That(ai.IsInAttackReachRange(), Is.False);
    XenoDroneAI.AttackRangeCanSkipLOS = true;

    ai.CurrentState = XenoDroneAI.XenoAIState.Attack;
    Assert.That(ai.IsInAttackChaseRange(), Is.True);

    // Update_Death
    ai.Health = 0.05f;
    Assert.That(ai.Update_Death(), Is.True);
    Assert.That(ai.IsDead(), Is.True);

    // Update_Flee
    ai.CurrentState = XenoDroneAI.XenoAIState.Idle;
    ai.Health = 20f;
    Assert.That(ai.Update_Flee(), Is.True);
    Assert.That(ai.IsFleeing(), Is.True);
    ai.Health = 100f;
    Assert.That(ai.Update_Flee(), Is.False);

    // Update_Roam
    ai.DeltaPrimaryTarget = 100f;
    move.currentWanderTarget = new Vector3(10f, 0f, 0f);
    Assert.That(ai.Update_Roam(), Is.True);
    Assert.That(ai.CurrentState, Is.EqualTo(XenoDroneAI.XenoAIState.Roam));
    move.currentWanderTarget = Vector3.zero;
    _scope.OnRaycast = null;
    Assert.That(ai.Update_Roam(), Is.False);

    // Update_HuntBehavior: returns false if can attack; stops running attack otherwise
    ai.DeltaPrimaryTarget = 1f;
    cfg.enableAttack = true;
    Assert.That(ai.Update_HuntBehavior(), Is.False);

    ai.DeltaPrimaryTarget = 10f;
    _scope.Anim(animator).Bools[XenoAnimationController.AutoAttack] = true;
    ai.huntBehaviorState.DecisionTimer = -1f;
    ai.CurrentState = XenoDroneAI.XenoAIState.Attack;
    cfg.FORCE_Circling = true;
    Assert.That(ai.Update_HuntBehavior(), Is.True);
    Assert.That(ai.CurrentState, Is.EqualTo(XenoDroneAI.XenoAIState.Hunt));
    cfg.FORCE_Circling = false;

    // TryBailOnAttack
    cfg.probAttackInRange = 0.2f;
    _scope.RandomValue = 0.9f;
    Assert.That(ai.TryBailOnAttack(false), Is.False);
    Assert.That(ai.TryBailOnAttack(true), Is.True);
    _scope.RandomValue = 0.1f;
    Assert.That(ai.TryBailOnAttack(true), Is.False);

    // TryTriggerCamouflage (not watched vs watched)
    ai.CanCamouflage = true;
    cfg.enableRandomCamouflage = true;
    cfg.probCamouflage = 0.5f;
    _scope.RandomValue = 0.1f;
    target.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up); // looking away from self at 0,0,0
    ai.TryTriggerCamouflage();
    target.transform.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up); // looking directly at self
    ai.TryTriggerCamouflage();

    // Update_AttackTargetBehavior
    ai.PrimaryTarget = null!;
    Assert.That(ai.Update_AttackTargetBehavior(), Is.False);
    ai.PrimaryTarget = target.transform;
    cfg.enableAttack = false;
    Assert.That(ai.Update_AttackTargetBehavior(), Is.False);
    cfg.enableAttack = true;
    ai.DeltaPrimaryTarget = 1f;
    Assert.That(ai.Update_AttackTargetBehavior(), Is.True);
    Assert.That(ai.IsAttacking(), Is.True);
    ai.DeltaPrimaryTarget = 10f;
    Assert.That(ai.Update_AttackTargetBehavior(), Is.True);

    // Update_SleepBehavior
    Assert.That(ai.Update_SleepBehavior(), Is.False);
    ai.PrimaryTarget = null!;
    move.currentWanderTarget = Vector3.zero;
    Assert.That(ai.Update_SleepBehavior(), Is.True);
    Assert.That(ai.IsSleeping(), Is.True);

    // UpdateAllBehaviors early exits when sleeping / dead
    ai.UpdateAllBehaviors();
    ai.CurrentState = XenoDroneAI.XenoAIState.Idle;
    ai.Health = 0.05f;
    ai.UpdateAllBehaviors();
    Assert.That(ai.IsDead(), Is.True);

    // SyncAttackAnimState stops attack if not attacking
    ai.CurrentState = XenoDroneAI.XenoAIState.Idle;
    _scope.Anim(animator).Bools[XenoAnimationController.AutoAttack] = true;
    ai.SyncAttackAnimState();
    Assert.That(_scope.Anim(animator).Bools[XenoAnimationController.AutoAttack], Is.False);

    _ = animCtrl;
    _ = go;
  }

  [Test]
  public void UpdateAIMovement_AndUpdateHuntMovement_CoverAllSubStatesAndFallbacks()
  {
    var (go, ai, move, rb, _, _, _, _, _, _) = CreateRig(activate: true);
    var cfg = XenoDroneConfig.xenoHuntBehaviorConfig;
    var target = CreateTarget("target", new Vector3(0f, 0f, 10f), Vector3.forward);
    ai.SetPrimaryTarget(target.transform);
    ai.DeltaPrimaryTarget = 10f;
    _scope.Unity.StepFixedUpdate(0.02f);

    // UpdateAIMovement branches
    ai.CurrentState = XenoDroneAI.XenoAIState.Dead;
    ai.UpdateAIMovement();
    ai.CurrentState = XenoDroneAI.XenoAIState.Flee;
    ai.UpdateAIMovement();
    ai.CurrentState = XenoDroneAI.XenoAIState.Roam;
    ai.UpdateAIMovement();
    ai.CurrentState = XenoDroneAI.XenoAIState.Attack;
    ai.UpdateAIMovement();
    ai.CurrentState = XenoDroneAI.XenoAIState.Sleeping;
    ai.UpdateAIMovement();
    ai.CurrentState = (XenoDroneAI.XenoAIState)999;
    ai.UpdateAIMovement();

    // Update_HuntMovement: MovingAway
    ai.CurrentState = XenoDroneAI.XenoAIState.Hunt;
    ai.huntBehaviorState.State = HuntBehaviorState.MovingAway;
    cfg.enableRetreating = true;
    ai.UpdateAIMovement();
    Assert.That(_scope.Rb(rb).Forces, Is.Not.Empty);

    // Pausing brakes hard
    ai.huntBehaviorState.State = HuntBehaviorState.Pausing;
    _scope.Rb(rb).LinearVelocity = new Vector3(5f, 0f, 5f);
    ai.UpdateAIMovement();
    Assert.That(_scope.Rb(rb).LinearVelocity.x, Is.EqualTo(0f));
    Assert.That(_scope.Rb(rb).LinearVelocity.z, Is.EqualTo(0f));

    // Creeping forward with clear LOS -> MoveChaseTarget
    ai.huntBehaviorState.State = HuntBehaviorState.Creeping;
    ai.huntBehaviorState.creepDirection = 1;
    _scope.OnSphereCast = null;
    _scope.Rb(rb).Forces.Clear();
    ai.Update_HuntMovement();
    Assert.That(_scope.Rb(rb).Forces, Is.Not.Empty);

    // Creeping forward with blocked LOS + path corners -> FollowPathOrChase nav branch
    _scope.Unity.StepUpdate(1f);
    _scope.OnSphereCast = (Vector3 o, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(o + d, -d, 1f);
      return true;
    };
    _navShim.GetPathResult = true;
    _navShim.NextCorners = new List<Vector3> { new(2f, 0f, 5f), new(0f, 0f, 10f) };
    _scope.Rb(rb).Forces.Clear();
    ai.Update_HuntMovement();
    Assert.That(_scope.Rb(rb).Forces, Is.Not.Empty);

    // Creeping forward with blocked LOS + NO path -> BrakeHard
    _navShim.GetPathResult = false;
    _scope.Unity.StepUpdate(1f);
    _scope.Rb(rb).LinearVelocity = new Vector3(3f, 0f, 3f);
    ai.Update_HuntMovement();
    Assert.That(_scope.Rb(rb).LinearVelocity.x, Is.EqualTo(0f));

    // Creeping backward (minCreepDistance trigger) -> TryBackpedalToRing with path
    ai.DeltaPrimaryTarget = 1f;
    cfg.minCreepDistance = 2f;
    _navShim.FindValidPointResult = true;
    _navShim.NextValidPoint = new Vector3(0f, 0f, -5f);
    _navShim.GetPathResult = true;
    _navShim.NextCorners = new List<Vector3> { new(0f, 0f, -4f) };
    _scope.Unity.StepUpdate(1f);
    _scope.Rb(rb).Forces.Clear();
    ai.Update_HuntMovement();
    Assert.That(_scope.Rb(rb).Forces, Is.Not.Empty);

    // Creeping backward with ring already satisfied -> BrakeHard
    ai.DeltaPrimaryTarget = 20f;
    cfg.minCreepDistance = 25f;
    cfg.maxCircleRadius = 15f;
    _scope.Rb(rb).LinearVelocity = new Vector3(2f, 0f, 2f);
    ai.Update_HuntMovement();
    Assert.That(_scope.Rb(rb).LinearVelocity.x, Is.EqualTo(0f));

    // Circling via OrbitRunner: valid anchor + path + step
    ai.DeltaPrimaryTarget = 10f;
    cfg.minCreepDistance = 2f;
    ai.huntBehaviorState.State = HuntBehaviorState.Circling;
    _navShim.FindValidPointResult = true;
    _navShim.NextValidPoint = new Vector3(5f, 0f, 5f);
    _navShim.HavePathResult = true;
    _navShim.GetPathResult = true;
    _navShim.NextCorners = new List<Vector3> { new(4f, 0f, 4f), new(5f, 0f, 5f) };
    _scope.Unity.StepUpdate(1f);
    _scope.Rb(rb).Forces.Clear();
    ai.Update_HuntMovement();
    Assert.That(_scope.Rb(rb).Forces, Is.Not.Empty);

    // OrbitRunner fallback when FindValidPoint returns false
    _navShim.FindValidPointResult = false;
    XenoCoreRigScope.InvokeMethod(XenoCoreRigScope.GetField<object>(ai, "_orbit")!, "Reset");
    _scope.OnSphereCast = null;
    ai.Update_HuntMovement();

    // RotateTowardPrimaryTarget
    ai.RotateTowardPrimaryTarget();
    ai.PrimaryTarget = null!;
    Assert.DoesNotThrow(() => ai.RotateTowardPrimaryTarget());

    // Being watched + close -> retreats when !CanJump and Random.value > 0.75
    ai.PrimaryTarget = target.transform;
    target.transform.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
    ai.DeltaPrimaryTarget = 1.5f;
    cfg.minCreepDistance = 3f;
    ai.CanJump = false;
    _scope.RandomValue = 0.9f;
    _scope.Rb(rb).Forces.Clear();
    ai.Update_HuntMovement();
    Assert.That(_scope.Rb(rb).Forces, Is.Not.Empty);

    // Being watched + close + CanJump -> triggers forward dodge
    ai.CanJump = true;
    go.transform.rotation = Quaternion.identity;
    ai.Update_HuntMovement();

    // In leap range + NOT being watched -> triggers leap
    target.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
    ai.DeltaPrimaryTarget = 4f;
    cfg.minCreepDistance = 1f;
    cfg.enableLeaping = true;
    go.transform.rotation = Quaternion.identity;
    ai.Update_HuntMovement();

    // Out of hunt range calls UpdateAllBehaviors
    ai.DeltaPrimaryTarget = 100f;
    ai.Update_HuntMovement();

    // Manual control early return in UpdateAIMovement
    ai.SetManualControls(true);
    ai.UpdateAIMovement();
    _ = move;
  }

  [Test]
  public void PlayAudioForCurrentBehavior_AndHitHandling_InvokeCallbacksAndDebouncing()
  {
    var (go, ai, _, _, _, animator, _, _, _, tailBlood) = CreateRig(activate: true);

    // PlayAudioForCurrentBehavior across rate limit, random skip, and behavior names
    _scope.Unity.StepUpdate(10f);
    _scope.RandomValue = 0.9f;
    ai.PlayAudioForCurrentBehavior(nameof(XenoDroneAI.Update_Death));
    _scope.Unity.StepUpdate(10f);
    ai.PlayAudioForCurrentBehavior(nameof(XenoDroneAI.Update_Flee));
    _scope.Unity.StepUpdate(10f);
    ai.huntBehaviorState.State = HuntBehaviorState.Creeping;
    ai.PlayAudioForCurrentBehavior(nameof(XenoDroneAI.Update_HuntBehavior));
    _scope.Unity.StepUpdate(10f);
    ai.huntBehaviorState.State = HuntBehaviorState.Circling;
    ai.PlayAudioForCurrentBehavior(nameof(XenoDroneAI.Update_HuntBehavior));
    _scope.Unity.StepUpdate(10f);
    ai.huntBehaviorState.State = HuntBehaviorState.Pausing;
    ai.PlayAudioForCurrentBehavior(nameof(XenoDroneAI.Update_HuntBehavior));
    _scope.Unity.StepUpdate(10f);
    ai.PlayAudioForCurrentBehavior(nameof(XenoDroneAI.Update_AttackTargetBehavior));
    // Rate limited call returns early
    ai.PlayAudioForCurrentBehavior(nameof(XenoDroneAI.Update_AttackTargetBehavior));

    // IsAttackWindowOpen for Tail, Arm, Blood
    _scope.Anim(animator).CurrentStates[1] = XenoCoreRigScope.MakeStateInfo("attack_tail");
    Assert.That(ai.IsAttackWindowOpen(XenoHitboxType.Tail), Is.True);
    _scope.Anim(animator).CurrentStates[1] = XenoCoreRigScope.MakeStateInfo("attack_arms");
    Assert.That(ai.IsAttackWindowOpen(XenoHitboxType.Arm), Is.True);
    Assert.That(ai.IsAttackWindowOpen(XenoHitboxType.Blood), Is.False);

    // HandleHit invokes OnHitTarget and infuses blood when damaged
    var enemyGo = new GameObject("enemy");
    var enemyCol = enemyGo.AddComponent<BoxCollider>();
    var enemyRb = enemyGo.AddComponent<Rigidbody>();
    _scope.Col(enemyCol).AttachedRigidbody = enemyRb;

    var receivedHits = new List<GameObject>();
    ai.OnHitTarget = data => receivedHits.Add(data.targetRoot);
    XenoDroneAI.CanInfuseBloodIntoTailAttack = true;
    ai.Health = 50f;
    ai.MaxHealth = 100f;

    ai.HandleHit(XenoHitboxType.Tail, null!, enemyCol);
    Assert.That(receivedHits, Is.EqualTo(new[] { enemyGo }));
    Assert.That(_scope.Ps(tailBlood).PlayCount, Is.EqualTo(1));

    // Without attachedRigidbody uses collider's gameObject
    _scope.Col(enemyCol).AttachedRigidbody = null;
    ai.HandleHit(XenoHitboxType.Arm, null!, enemyCol);
    Assert.That(receivedHits, Has.Count.EqualTo(2));

    // HandleHitBlood / OnParticleCollisionEvent ignores null, self, and entries in HitList
    var bloodHits = new List<GameObject>();
    ai.OnHitBlood = obj => bloodHits.Add(obj);
    ai.HandleHitBlood(null!);
    ai.HandleHitBlood(go);
    Assert.That(bloodHits, Is.Empty);

    ai.HitList.Add(enemyGo);
    ai.HandleHitBlood(enemyGo);
    Assert.That(bloodHits, Is.Empty);

    ai.HitList.Clear();
    XenoDroneAI.repeatHitDelayTime = 0.05f;
    ai.OnParticleCollisionEvent(enemyGo, new List<ParticleCollisionEvent>());
    Assert.That(bloodHits, Is.EqualTo(new[] { enemyGo }));

    // DebounceRemoveHit removes the entry after repeatHitDelayTime
    ai.HitList.Add(enemyGo);
    var e = ai.DebounceRemoveHit(enemyGo);
    Assert.That(e.MoveNext(), Is.True);
    Assert.That(e.MoveNext(), Is.False);
    Assert.That(ai.HitList, Does.Not.Contain(enemyGo));
  }

  [Test]
  public void FollowPathOrChase_AndOrbitRunner_HandleLosIngressNavFallbackAndCornerStepping()
  {
    var (go, ai, _, rb, _, _, _, _, _, _) = CreateRig(activate: true);
    var target = CreateTarget("elevated", new Vector3(0f, 3f, 8f));
    ai.SetPrimaryTarget(target.transform);
    ai.DeltaPrimaryTarget = 8f;

    // Force LOS blocked so FollowPathOrChase enters vertical ingress & nav branches
    XenoCoreRigScope.SetField(ai, "_losCached", false);
    XenoCoreRigScope.SetField(ai, "_losStableUntil", 999f);
    _scope.OnSphereCast = (Vector3 o, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(o + d, -d, 1f);
      return true;
    };

    // Vertical separation with NO ingress falls through to nav path step
    _navShim.GetPathResult = true;
    _navShim.NextCorners = new List<Vector3> { new(0f, 0f, 0.2f), new(0f, 0f, 4f) };
    _scope.Rb(rb).Forces.Clear();
    XenoCoreRigScope.InvokeMethod(ai, "FollowPathOrChase", target.transform.position);
    Assert.That(_scope.Rb(rb).Forces, Is.Not.Empty);

    // Clear LOS resets nav runner and chases directly
    XenoCoreRigScope.SetField(ai, "_losCached", true);
    XenoCoreRigScope.SetField(ai, "_losStableUntil", 999f);
    _scope.OnSphereCast = null;
    _scope.Rb(rb).Forces.Clear();
    XenoCoreRigScope.InvokeMethod(ai, "FollowPathOrChase", target.transform.position);
    Assert.That(_scope.Rb(rb).Forces, Is.Not.Empty);

    // Blocked LOS with vertical ingress available drives toward ingress
    XenoCoreRigScope.SetField(ai, "_losCached", false);
    XenoCoreRigScope.SetField(ai, "_losStableUntil", 999f);
    _scope.OnSphereCast = (Vector3 o, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(o + d, -d, 1f);
      return true;
    };
    _scope.OnRaycast = (Vector3 o, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      if (d.y < -0.5f && Mathf.Abs(o.x) < 1f && o.z > 0.5f && o.z < 5f)
      {
        hit = XenoCoreRigScope.MakeHit(new Vector3(o.x, 3f, o.z), Vector3.up, 1f);
        return true;
      }
      hit = default;
      return false;
    };
    _scope.Rb(rb).Forces.Clear();
    XenoCoreRigScope.InvokeMethod(ai, "FollowPathOrChase", target.transform.position);
    _scope.OnRaycast = null;

    // OrbitRunner: null guard, anchor pick, path failure fallback, corner stepping & end reset
    var orbit = XenoCoreRigScope.GetField<object>(ai, "_orbit")!;
    var moved = new List<Vector3>();
    var fallbacks = 0;
    Action<Vector3> moveCb = c => moved.Add(c);
    Action fallbackCb = () => fallbacks++;

    XenoCoreRigScope.InvokeMethod(orbit, "Tick", null!, target.transform, 1, 3f, 2f, 10f, 1f, moveCb, fallbackCb);
    Assert.That(moved, Is.Empty);
    Assert.That(fallbacks, Is.EqualTo(0));

    // Anchor picked, GetPath fails -> fallback invoked
    _navShim.FindValidPointResult = true;
    _navShim.NextValidPoint = new Vector3(4f, 0f, 4f);
    _navShim.HavePathResult = false;
    _navShim.GetPathResult = false;
    _scope.Unity.StepUpdate(1f);
    XenoCoreRigScope.InvokeMethod(orbit, "Tick", go.transform, target.transform, 1, 3f, 2f, 10f, 1f, moveCb, fallbackCb);
    Assert.That(fallbacks, Is.EqualTo(1));

    // Anchor picked, GetPath succeeds with 2 corners: first reached advances to second; second reached clears anchor
    _navShim.HavePathResult = true;
    _navShim.GetPathResult = true;
    _navShim.NextCorners = new List<Vector3> { go.transform.position, new(10f, 0f, 10f) };
    _scope.Unity.StepUpdate(1f);
    XenoCoreRigScope.InvokeMethod(orbit, "Tick", go.transform, target.transform, 1, 3f, 2f, 10f, 1f, moveCb, fallbackCb);
    Assert.That(moved, Has.Count.EqualTo(1));
    Assert.That(moved[0], Is.EqualTo(new Vector3(10f, 0f, 10f)));

    // Move self to final corner -> finishes path and resets anchor
    go.transform.position = new Vector3(10f, 0f, 10f);
    XenoCoreRigScope.InvokeMethod(orbit, "Tick", go.transform, target.transform, 1, 3f, 2f, 10f, 1f, moveCb, fallbackCb);
    Assert.That(XenoCoreRigScope.GetField<bool>(orbit, "_haveAnchor"), Is.False);

    // Rate-limited empty path falls back
    go.transform.position = Vector3.zero;
    _navShim.GetPathResult = false;
    XenoCoreRigScope.InvokeMethod(orbit, "Tick", go.transform, target.transform, 1, 3f, 2f, 10f, 1f, moveCb, fallbackCb);
    Assert.That(fallbacks, Is.GreaterThanOrEqualTo(2));
  }
}
