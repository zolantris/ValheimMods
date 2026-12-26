using System;
using System.Collections.Generic;
using Eldritch.Core;
using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

[TestFixture]
[NonParallelizable]
public class XenoAIMovementControllerTests
{
  private XenoCoreRigScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    _scope = new XenoCoreRigScope("zolantris.eldritch.tests.movement");
    XenoCoreRigScope.ResetHuntConfigDefaults();
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }

  private (GameObject go, XenoAIMovementController move, Rigidbody rb, XenoDroneAI ai, XenoAnimationController animCtrl, Animator animator) CreateRig(bool withVisualRb = true)
  {
    var go = new GameObject("xeno_move_rig");
    go.SetActive(false);

    var visual = XenoCoreRigScope.BuildXenoSkeleton(go);
    if (withVisualRb)
    {
      visual.gameObject.AddComponent<Rigidbody>();
    }

    var rb = go.AddComponent<Rigidbody>();
    var ai = go.AddComponent<XenoDroneAI>();
    var abilityMgr = go.AddComponent<AbilityManager>();
    var animCtrl = go.AddComponent<XenoAnimationController>();
    var animator = go.AddComponent<Animator>();
    animCtrl.animator = animator;
    animCtrl.OwnerAI = ai;

    var leftToeGo = new GameObject("left_toe");
    leftToeGo.transform.SetParent(go.transform, false);
    leftToeGo.transform.position = new Vector3(0f, 0f, 0.5f);
    animCtrl.leftToeTransform = leftToeGo.transform;

    var rightToeGo = new GameObject("right_toe");
    rightToeGo.transform.SetParent(go.transform, false);
    rightToeGo.transform.position = new Vector3(0f, 0f, 1.0f);
    animCtrl.rightToeTransform = rightToeGo.transform;

    var move = go.AddComponent<XenoAIMovementController>();
    move.OwnerAI = ai;
    move.abilityManager = abilityMgr;
    XenoCoreRigScope.SetField(move, "_rb", rb);
    XenoCoreRigScope.SetField(move, "animationController", animCtrl);

    ai.movementController = move;
    ai.animationController = animCtrl;
    ai.abilityManager = abilityMgr;
    ai.lastTouchedLand = 0f;

    // Make sure xenoRoot is non-null for UpdateGroundPoint.
    animCtrl.xenoRoot = go.transform;

    go.transform.position = Vector3.zero;
    go.transform.rotation = Quaternion.identity;

    return (go, move, rb, ai, animCtrl, animator);
  }

  private void GroundAtY(float y, Vector3? normal = null)
  {
    var n = normal ?? Vector3.up;
    _scope.OnRaycast = (Vector3 origin, Vector3 dir, float maxDist, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(new Vector3(origin.x, y, origin.z), n, Mathf.Max(0f, origin.y - y));
      return origin.y >= y && (origin.y - y) <= maxDist;
    };
  }

  [Test]
  public void Awake_AssignsMissingPortalScannerAnimationControllerAndAbilityManager()
  {
    var go = new GameObject("awake_rig");
    go.SetActive(false);
    XenoCoreRigScope.BuildXenoSkeleton(go);
    var rb = go.AddComponent<Rigidbody>();
    go.AddComponent<XenoDroneAI>();
    var col = go.AddComponent<BoxCollider>();
    _scope.Col(col).Enabled = true;
    _scope.Col(col).Bounds = new Bounds(Vector3.zero, new Vector3(1f, 2f, 1f));
    var anim = go.AddComponent<XenoAnimationController>();
    var abil = go.AddComponent<AbilityManager>();
    var move = go.AddComponent<XenoAIMovementController>();
    XenoCoreRigScope.SetField(move, "_rb", rb);

    go.SetActive(true);

    Assert.That(move.portalScanner != null, Is.True);
    Assert.That(XenoCoreRigScope.GetField<XenoAnimationController>(move, "animationController"), Is.SameAs(anim));
    Assert.That(move.abilityManager, Is.SameAs(abil));
    Assert.That(move.Rb, Is.SameAs(rb));
  }

  [Test]
  public void Start_ResolvesRigidbodiesAndConfiguresPhysicsOptions()
  {
    var go = new GameObject("start_rig");
    go.SetActive(false);
    var rb = go.AddComponent<Rigidbody>();
    var visualGo = new GameObject("Visual");
    visualGo.transform.SetParent(go.transform, false);
    var animRb = visualGo.AddComponent<Rigidbody>();
    var move = go.AddComponent<XenoAIMovementController>();

    move.Start();

    Assert.That(move.Rb, Is.SameAs(rb));
    Assert.That(XenoCoreRigScope.GetField<Rigidbody>(move, "_animationRb"), Is.SameAs(animRb));
    Assert.That(_scope.Rb(rb).Interpolation, Is.EqualTo(RigidbodyInterpolation.Interpolate));
    Assert.That(_scope.Rb(rb).CollisionDetectionMode, Is.EqualTo(CollisionDetectionMode.Continuous));
    Assert.That(_scope.Rb(rb).Constraints,
      Is.EqualTo(RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ));
  }

  [Test]
  public void FixedUpdate_HandlesMissingRefsManualGravityAndRotation()
  {
    var (go, move, rb, ai, _, _) = CreateRig();

    // Missing OwnerAI -> early return
    move.OwnerAI = null!;
    move.FixedUpdate();
    Assert.That(_scope.Rb(rb).MoveRotations, Is.Empty);

    // Missing Rb -> early return
    move.OwnerAI = ai;
    XenoCoreRigScope.SetField(move, "_rb", null);
    move.FixedUpdate();
    XenoCoreRigScope.SetField(move, "_rb", rb);

    // Grounded under manual control -> gravity disabled, MoveRotation called with yaw only
    var terrainGo = new GameObject("terrain");
    terrainGo.layer = LayerHelpers.TerrainLayer;
    var terrainCol = terrainGo.AddComponent<BoxCollider>();
    move.OnTriggerEnter(terrainCol);
    Assert.That(move.IsGrounded, Is.True);

    ai.IsManualControlling = true;
    go.transform.rotation = Quaternion.Euler(25f, 90f, 15f);
    GroundAtY(-1f);

    move.FixedUpdate();

    Assert.That(_scope.Rb(rb).UseGravity, Is.False);
    Assert.That(_scope.Rb(rb).MoveRotations, Has.Count.EqualTo(1));
    Assert.That(_scope.Rb(rb).MoveRotations[0].eulerAngles.y, Is.EqualTo(90f).Within(0.5f));
    Assert.That(move.GroundPoint, Is.EqualTo(new Vector3(0f, -1f, 0f)));

    // Exit terrain -> airborne gravity enabled; kinematic skips MoveRotation
    move.OnTriggerExit(terrainCol);
    Assert.That(move.IsGrounded, Is.False);
    _scope.Rb(rb).IsKinematic = true;
    _scope.OnRaycast = null;

    move.FixedUpdate();

    Assert.That(_scope.Rb(rb).UseGravity, Is.True);
    Assert.That(_scope.Rb(rb).MoveRotations, Has.Count.EqualTo(1));
    Assert.That(move.GroundPoint, Is.EqualTo(Vector3.negativeInfinity));
  }

  [Test]
  public void OnTriggerEnterAndExit_IgnoreNonTerrainLayers()
  {
    var (_, move, _, _, _, _) = CreateRig();
    var otherGo = new GameObject("piece");
    otherGo.layer = LayerHelpers.TerrainLayer + 1;
    var otherCol = otherGo.AddComponent<BoxCollider>();

    move.OnTriggerEnter(otherCol);
    Assert.That(move.IsGrounded, Is.False);

    move.OnTriggerExit(otherCol);
    Assert.That(move.IsGrounded, Is.False);
  }

  [Test]
  public void SyncVelocityWithMovementSpeed_CoversDeadzoneBackwardForwardClampAndKinematic()
  {
    var (go, move, rb, _, _, animator) = CreateRig();
    go.transform.rotation = Quaternion.identity;
    _scope.Unity.StepFixedUpdate(0.02f);

    // Kinematic skips animator update
    _scope.Rb(rb).IsKinematic = true;
    move.HasMovedInFrame = true;
    move.SyncVelocityWithMovementSpeed(new Vector3(0f, 0f, 5f));
    Assert.That(move.HasMovedInFrame, Is.True);

    _scope.Rb(rb).IsKinematic = false;

    // Deadzone near zero
    move.SyncVelocityWithMovementSpeed(new Vector3(0f, 0f, 0.1f));
    Assert.That(_scope.Anim(animator).Floats[XenoAnimationController.MoveSpeed], Is.EqualTo(0f).Within(1e-4f));
    Assert.That(move.HasMovedInFrame, Is.False);

    // Backward velocity
    XenoCoreRigScope.SetField(move, "_smoothedAnimSpeed", -1.2f);
    move.SyncVelocityWithMovementSpeed(new Vector3(0f, 0f, -1.2f));
    Assert.That(_scope.Anim(animator).Floats[XenoAnimationController.MoveSpeed], Is.LessThan(0f));

    // Forward velocity clamped to 2f
    XenoCoreRigScope.SetField(move, "_smoothedAnimSpeed", 5f);
    move.SyncVelocityWithMovementSpeed(new Vector3(0f, 0f, 5f));
    Assert.That(_scope.Anim(animator).Floats[XenoAnimationController.MoveSpeed], Is.EqualTo(2f).Within(1e-4f));

    // Exact -0.1f branch falls through to clamp
    XenoCoreRigScope.SetField(move, "_smoothedAnimSpeed", -0.1f);
    _scope.Unity.StepFixedUpdate(0.02f);
    move.SyncVelocityWithMovementSpeed(new Vector3(0f, 0f, 0.0f));
    // With deadzone signedSpeed=0, smoothedSpeed moves toward 0 -> within (-0.1, 0)
    Assert.That(_scope.Anim(animator).Floats[XenoAnimationController.MoveSpeed], Is.InRange(-0.1f, 0f));
  }

  [Test]
  public void UpdateGroundPoint_WithoutOwnerAI_DoesNothing()
  {
    var (_, move, _, _, _, _) = CreateRig();
    move.GroundPoint = new Vector3(1f, 2f, 3f);
    move.OwnerAI = null!;

    move.UpdateGroundPoint();

    Assert.That(move.GroundPoint, Is.EqualTo(new Vector3(1f, 2f, 3f)));
  }

  [Test]
  public void CoreSpeedTurnAccelHelpers_SwitchAtCloseRange()
  {
    var (_, move, _, ai, _, _) = CreateRig();
    move.closeRange = 2f;
    move.distanceMoveSpeed = 10f;
    move.closeMoveSpeed = 3f;
    move.distantAccelForce = 80f;
    move.closeAccelForce = 40f;
    move.distantTurnSpeed = 300f;
    move.closeTurnSpeed = 600f;

    ai.DeltaPrimaryTarget = 1.5f;
    Assert.That(move.GetMoveSpeed(), Is.EqualTo(3f));
    Assert.That(move.GetAccelForce(), Is.EqualTo(40f));
    Assert.That(move.GetTurnSpeed(), Is.EqualTo(600f));

    ai.DeltaPrimaryTarget = 5f;
    Assert.That(move.GetMoveSpeed(), Is.EqualTo(10f));
    Assert.That(move.GetAccelForce(), Is.EqualTo(80f));
    Assert.That(move.GetTurnSpeed(), Is.EqualTo(300f));
  }

  [Test]
  public void MoveTowardsInDirectionAndAwayFromTarget_ApplyExpectedForces()
  {
    var (go, move, rb, ai, _, _) = CreateRig();
    ai.DeltaPrimaryTarget = 10f;
    _scope.Unity.StepFixedUpdate(0.02f);

    move.MoveTowardsTarget(new Vector3(0f, 0f, 10f), 8f, 100f, null);
    Assert.That(move.HasMovedInFrame, Is.True);
    Assert.That(move.moveLerpVel, Is.EqualTo(2f).Within(1e-4f));
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(1));
    Assert.That(_scope.Rb(rb).Forces[0].Mode, Is.EqualTo(ForceMode.Acceleration));

    // Zero direction no-op
    _scope.Rb(rb).Forces.Clear();
    move.MoveInDirection(new Vector3(0f, 5f, 0f), 5f, 50f, 360f);
    Assert.That(_scope.Rb(rb).Forces, Is.Empty);

    // Non-zero direction applies VelocityChange
    move.MoveInDirection(new Vector3(1f, 0f, 0f), 6f, 100f, 720f);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(1));
    Assert.That(_scope.Rb(rb).Forces[0].Mode, Is.EqualTo(ForceMode.VelocityChange));

    // MoveAwayFromTarget: too close is no-op
    _scope.Rb(rb).Forces.Clear();
    move.MoveAwayFromTarget(go.transform.position, 5f, 50f, null);
    Assert.That(_scope.Rb(rb).Forces, Is.Empty);

    // MoveAwayFromTarget: retreats while facing enemy
    move.MoveAwayFromTarget(new Vector3(0f, 0f, 10f), 5f, 50f, null);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(1));
    Assert.That(_scope.Rb(rb).Forces[0].Force.z, Is.LessThan(0f));

    // MoveAlongDirectionWhileFacing with tiny face dir and tiny move dir
    _scope.Rb(rb).Forces.Clear();
    move.MoveAlongDirectionWhileFacing(Vector3.zero, go.transform.position, 5f, 50f, 360f);
    Assert.That(_scope.Rb(rb).Forces, Is.Empty);
  }

  [Test]
  public void MoveChaseTarget_CoversCreepBandNormalChaseAndBackFacingDecel()
  {
    var (go, move, rb, _, _, _) = CreateRig();
    go.transform.position = Vector3.zero;
    go.transform.rotation = Quaternion.identity;
    _scope.Unity.StepFixedUpdate(0.02f);

    // 1. Creep band (default closeMoveSpeed = 5, distanceMoveSpeed = 1) with stationary planar velocity
    move.MoveChaseTarget(new Vector3(0f, 0f, 3f), new Vector3(0f, 0f, 2f), 360f);
    Assert.That(move.HasMovedInFrame, Is.True);
    Assert.That(_scope.Rb(rb).Forces[^1].Mode, Is.EqualTo(ForceMode.VelocityChange));

    // Creep band with moving planar velocity
    _scope.Rb(rb).LinearVelocity = new Vector3(1f, 0f, 1f);
    move.MoveChaseTarget(new Vector3(0f, 0f, 3f), null, 360f);
    Assert.That(_scope.Rb(rb).Forces[^1].Mode, Is.EqualTo(ForceMode.VelocityChange));

    // 2. Normal chase band (distanceMoveSpeed > closeMoveSpeed * 1.15f)
    move.closeMoveSpeed = 2f;
    move.distanceMoveSpeed = 10f;
    _scope.Rb(rb).Forces.Clear();
    XenoCoreRigScope.SetField(move, "<moveLerpVel>k__BackingField", 0f);
    move.MoveChaseTarget(new Vector3(0f, 0f, 20f), null, 360f);
    Assert.That(move.moveLerpVel, Is.GreaterThan(0f));
    Assert.That(_scope.Rb(rb).Forces[^1].Mode, Is.EqualTo(ForceMode.Acceleration));

    // 3. Target behind (125 deg, between 120 deg bail and 140 deg hard-snap) -> decelerates moveLerpVel
    XenoCoreRigScope.SetField(move, "<moveLerpVel>k__BackingField", 4f);
    _scope.Rb(rb).Forces.Clear();
    go.transform.rotation = Quaternion.identity;
    var target125 = Quaternion.Euler(0f, 125f, 0f) * Vector3.forward * 20f;
    move.MoveChaseTarget(target125, null, 0f);
    Assert.That(move.moveLerpVel, Is.LessThan(4f));
    Assert.That(_scope.Rb(rb).Forces, Is.Empty);
  }

  [Test]
  public void MoveAwayFromEnemies_AndMoveFleeWithAllyBias_PickSafeBestDirection()
  {
    var (go, move, rb, _, _, _) = CreateRig();
    _scope.Unity.StepFixedUpdate(0.02f);

    var enemy = new GameObject("enemy");
    enemy.transform.position = new Vector3(0f, 0f, 5f);
    var farEnemy = new GameObject("far_enemy");
    farEnemy.transform.position = new Vector3(0f, 0f, 200f);
    var enemies = new HashSet<GameObject> { null!, go, enemy, farEnemy };

    // No ground -> returns early
    _scope.OnRaycast = null;
    move.MoveAwayFromEnemies(enemies, 20f);
    Assert.That(_scope.Rb(rb).Forces, Is.Empty);

    // Only far enemy / self / null -> returns early
    move.MoveAwayFromEnemies(new HashSet<GameObject> { null!, go, farEnemy }, 20f);
    Assert.That(_scope.Rb(rb).Forces, Is.Empty);

    // With ground and tight maxRunRange -> still chooses a direction (penalized)
    GroundAtY(0f);
    move.maxRunRange = new Vector3(2f, 0f, 2f);
    move.MoveAwayFromEnemies(enemies, 20f);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(1));

    // Ally bias flee with ground and friendly ally
    var allyGo = new GameObject("ally");
    allyGo.transform.position = new Vector3(10f, 0f, -10f);
    var ally = allyGo.AddComponent<XenoDroneAI>();
    _scope.Rb(rb).Forces.Clear();
    move.MoveFleeWithAllyBias(ally, new HashSet<GameObject> { null!, go, enemy });
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(1));

    // Ally bias flee with NO ground falls back to MoveAwayFromEnemies
    _scope.Rb(rb).Forces.Clear();
    _scope.OnRaycast = null;
    move.MoveFleeWithAllyBias(null!, new HashSet<GameObject> { enemy });
    Assert.That(_scope.Rb(rb).Forces, Is.Empty);
  }

  [Test]
  public void MoveWander_CoversCooldownArrivalPickingGapJumpAndBrake()
  {
    var (go, move, rb, ai, _, animator) = CreateRig();
    var terrainGo = new GameObject("terrain");
    terrainGo.layer = LayerHelpers.TerrainLayer;
    move.OnTriggerEnter(terrainGo.AddComponent<BoxCollider>());
    move.arrivalThreshold = 2f;
    move.wanderCooldown = 5f;
    _scope.Unity.StepUpdate(1f);

    // 1. No target & no ground -> brakes hard, retries in +2s
    _scope.OnRaycast = null;
    move.MoveWander();
    Assert.That(move.HasRoamTarget, Is.False);
    Assert.That(XenoCoreRigScope.GetField<float>(move, "nextWanderTime"), Is.EqualTo(Time.time + 2f).Within(1e-3f));

    // 2. Before nextWanderTime -> returns early
    GroundAtY(0f);
    move.MoveWander();
    Assert.That(move.HasRoamTarget, Is.False);

    // 3. After cooldown with flat ground -> picks wander target
    _scope.Unity.StepUpdate(3f);
    _scope.RandomValue = 0.25f;
    move.MoveWander();
    Assert.That(move.HasRoamTarget, Is.True);
    Assert.That(move.TryUpdateCurrentWanderTarget(), Is.True);

    // 4. Advance past cooldown, far from target, no gap -> accelerates
    _scope.Unity.StepUpdate(10f);
    move.currentWanderTarget = new Vector3(0f, 0f, 20f);
    _scope.Rb(rb).Forces.Clear();
    move.MoveWander();
    Assert.That(move.HasMovedInFrame, Is.True);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(1));

    // 5. Gap ahead with NO landing -> BrakeHard
    _scope.Rb(rb).LinearVelocity = new Vector3(3f, -1f, 3f);
    _scope.OnRaycast = null;
    move.MoveWander();
    Assert.That(_scope.Rb(rb).LinearVelocity.x, Is.EqualTo(0f));
    Assert.That(_scope.Rb(rb).LinearVelocity.z, Is.EqualTo(0f));
    Assert.That(_scope.Rb(rb).LinearVelocity.y, Is.EqualTo(-1f));
    Assert.That(move.HasMovedInFrame, Is.False);

    // 6. Gap ahead WITH jumpable landing -> JumpTo
    _scope.OnRaycast = (Vector3 origin, Vector3 dir, float maxDist, int mask, out RaycastHit hit) =>
    {
      // Gap ray ahead of origin (z <= 1.2) returns miss; further landing rays return valid ground
      if (origin.z > 1.5f)
      {
        hit = XenoCoreRigScope.MakeHit(new Vector3(origin.x, -0.5f, origin.z), Vector3.up, 1f);
        return true;
      }
      hit = default;
      return false;
    };
    move.MoveWander();
    Assert.That(_scope.Rb(rb).LinearVelocity.y, Is.GreaterThan(0f));
    Assert.That(_scope.Anim(animator).Bools[XenoAnimationController.JumpTrigger], Is.True);

    // 7. Arrive close to target -> BrakeHard and pick next
    move.currentWanderTarget = new Vector3(0.5f, 0f, 0.5f);
    GroundAtY(0f);
    move.MoveWander();
    Assert.That(move.moveLerpVel, Is.EqualTo(0f));
  }

  [Test]
  public void IsGapAhead_IsGroundBelow_JumpTo_AndTryPickRandomWanderTarget_CoverEdgeCases()
  {
    var (go, move, rb, ai, _, _) = CreateRig();

    // IsGapAhead early-outs
    ai.CanJump = false;
    Assert.That(move.IsGapAhead(), Is.False);
    ai.CanJump = true;
    ai.lastTouchedLand = 10f;
    Assert.That(move.IsGapAhead(), Is.False);
    ai.lastTouchedLand = 0f;
    move.OwnerAI = null!;
    Assert.That(move.IsGapAhead(), Is.False);
    move.OwnerAI = ai;

    // Ground within step height -> false
    GroundAtY(0f);
    Assert.That(move.IsGapAhead(1f, 2f, 3f), Is.False);
    Assert.That(move.IsGroundBelow(Vector3.zero, 2f), Is.True);

    // Steep slope rejected in TryPickRandomWanderTarget
    GroundAtY(0f, new Vector3(1f, 0.1f, 0f).normalized);
    Assert.That(move.TryPickRandomWanderTarget(out var target), Is.False);
    Assert.That(target, Is.EqualTo(Vector3.zero));

    // JumpTo clamps landing distance to maxJumpDistance and sets finite upward velocity
    move.maxJumpDistance = 4f;
    move.maxJumpHeightArc = 2f;
    _scope.Gravity = new Vector3(0f, -10f, 0f);
    move.JumpTo(new Vector3(0f, 1f, 20f));
    var v = _scope.Rb(rb).LinearVelocity;
    Assert.That(v.y, Is.EqualTo(Mathf.Sqrt(2f * 10f * 2f)).Within(1e-4f));
    Assert.That(v.z, Is.GreaterThan(0f));
    Assert.That(float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z), Is.True);
  }

  [Test]
  public void RotateTowardsDirection_HandlesTinyNormalAndLargeSnapAngles()
  {
    var (go, move, _, _, _, _) = CreateRig();
    go.transform.rotation = Quaternion.identity;
    _scope.Unity.StepFixedUpdate(0.02f);

    // Tiny dir is no-op
    move.RotateTowardsDirection(new Vector3(0f, 10f, 0f), 360f);
    Assert.That(go.transform.rotation.eulerAngles.y, Is.EqualTo(0f).Within(0.5f));

    // Normal rotation advances by turnSpeed * fixedDeltaTime (360 * 0.02 = 7.2 deg)
    move.RotateTowardsDirection(new Vector3(1f, 0f, 0f), 360f);
    Assert.That(go.transform.rotation.eulerAngles.y, Is.InRange(5f, 10f));

    // > 140 deg hard-snaps immediately
    go.transform.rotation = Quaternion.identity;
    move.RotateTowardsDirection(new Vector3(0f, 0f, -1f), 10f);
    Assert.That(go.transform.rotation.eulerAngles.y, Is.EqualTo(180f).Within(1f));
  }

  [Test]
  public void CircleAroundTarget_CoversOrbitDetourRejoinAndTimeout()
  {
    var (go, move, rb, _, _, _) = CreateRig();
    var targetGo = new GameObject("target");
    targetGo.transform.position = new Vector3(0f, 0f, 10f);
    _scope.Unity.StepFixedUpdate(0.02f);

    // Null target and too close return early
    move.CircleAroundTarget(null!, 1, 5f);
    move.CircleAroundTarget(go.transform, 1, 5f);
    Assert.That(_scope.Rb(rb).Forces, Is.Empty);

    // Unblocked Orbit applies force
    _scope.OnSphereCast = null;
    move.CircleAroundTarget(targetGo.transform, 1, 6f);
    Assert.That(move.HasMovedInFrame, Is.True);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(1));

    // Blocked Orbit -> transitions to Detour and slides along obstacle normal
    _scope.OnSphereCast = (Vector3 o, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(o + d, new Vector3(0f, 0f, -1f), 1f);
      return true;
    };
    _scope.OnLinecast = (_, _, _) => true;
    move.CircleAroundTarget(targetGo.transform, 1, 6f);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(2));

    // Still in Detour, test opposite slide dot sign
    _scope.OnSphereCast = (Vector3 o, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(o + d, new Vector3(0f, 0f, 1f), 1f);
      return true;
    };
    move.CircleAroundTarget(targetGo.transform, 1, 6f);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(3));

    // Rejoin Orbit when close to ring, LoS clear, and rejoin path not blocked
    go.transform.position = new Vector3(0f, 0f, 5f); // dist 5, desiredRadius = clamp(5*0.5, 5, 15) = 5 -> radiusError = 0
    _scope.OnSphereCast = null;
    _scope.OnLinecast = (_, _, _) => false;
    move.CircleAroundTarget(targetGo.transform, 1, 6f);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(4));

    // Re-enter Detour and trigger timeout fallback when unblocked
    _scope.OnSphereCast = (Vector3 o, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(o + d, Vector3.right, 1f);
      return true;
    };
    _scope.OnLinecast = (_, _, _) => true;
    move.CircleAroundTarget(targetGo.transform, 1, 6f);
    XenoCoreRigScope.SetField(move, "_detourTimer", 10f);
    _scope.OnSphereCast = null;
    move.CircleAroundTarget(targetGo.transform, 1, 6f);
    Assert.That(_scope.Rb(rb).Forces, Has.Count.EqualTo(6));
  }

  [Test]
  public void TryFindIngressToTargetFloor_IsForwardBlocked_AndTryExecuteIngressJump()
  {
    var (go, move, rb, ai, _, _) = CreateRig();

    // Not grounded -> false
    Assert.That(move.TryFindIngressToTargetFloor(new Vector3(0f, -3f, 5f), out _, out _), Is.False);

    var terrainGo = new GameObject("terrain");
    terrainGo.layer = LayerHelpers.TerrainLayer;
    move.OnTriggerEnter(terrainGo.AddComponent<BoxCollider>());

    // Setup ground at probe points with a valid 3m drop to flat floor
    var rayCount = 0;
    _scope.OnRaycast = (Vector3 origin, Vector3 dir, float maxDist, int mask, out RaycastHit hit) =>
    {
      rayCount++;
      // IsGroundBelow uses maxDist = 2.0f; drop ray uses maxDist = maxDrop + 0.6f (6.6f)
      if (maxDist <= 2.5f)
      {
        hit = XenoCoreRigScope.MakeHit(new Vector3(origin.x, 0f, origin.z), Vector3.up, 0.5f);
        return true;
      }
      hit = XenoCoreRigScope.MakeHit(new Vector3(origin.x, -3f, origin.z), Vector3.up, 3.5f);
      return true;
    };
    _scope.OnSphereCast = null;

    var found = move.TryFindIngressToTargetFloor(
      new Vector3(0f, -3f, 4f),
      out var ingress,
      out var landing,
      searchRadius: 4f,
      minDrop: 1.25f,
      maxDrop: 6f,
      directionSamples: 8,
      step: 1f);

    Assert.That(found, Is.True);
    Assert.That(landing.y, Is.EqualTo(-3f).Within(1e-4f));
    Assert.That(ingress, Is.Not.EqualTo(Vector3.zero));

    // Walk blocked rejects all ingress candidates
    _scope.OnSphereCast = (Vector3 o, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(o + d * 0.5f, -d, 0.5f);
      return true;
    };
    Assert.That(move.TryFindIngressToTargetFloor(
      new Vector3(0f, -3f, 4f), out _, out _, 4f, 1.25f, 6f, 8, 1f), Is.False);

    // IsForwardBlocked with and without OwnerAI
    _scope.OnCapsuleCast = (Vector3 p1, Vector3 p2, float r, Vector3 d, float maxD, int mask, out RaycastHit hit) =>
    {
      hit = XenoCoreRigScope.MakeHit(p1 + d * 0.5f, -d, 0.5f);
      return true;
    };
    Assert.That(move.IsForwardBlocked(), Is.True);
    move.OwnerAI = null!;
    _scope.OnCapsuleCast = null;
    Assert.That(move.IsForwardBlocked(), Is.False);
    move.OwnerAI = ai;

    // TryExecuteIngressJump: far returns false, near executes JumpTo
    Assert.That(move.TryExecuteIngressJump(new Vector3(10f, 0f, 0f), new Vector3(10f, -2f, 0f), 0.75f), Is.False);
    Assert.That(move.TryExecuteIngressJump(new Vector3(0.2f, 0f, 0.2f), new Vector3(0.2f, -2f, 2f), 0.75f), Is.True);
    Assert.That(_scope.Rb(rb).LinearVelocity.y, Is.GreaterThan(0f));
  }
}
