using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.EdgeClimb;

namespace ValheimVehicles.Tests.EdgeClimb;

[TestFixture]
public class EdgeClimbMovementCoreTests
{
  [Test]
  public void NormalizeInput_ClampsDiagonalAndFiltersDeadzoneAndNaN()
  {
    Assert.That(EdgeClimbMovementCore.NormalizeInput(new Vector2(0.001f, -0.002f)), Is.EqualTo(Vector2.zero));
    Assert.That(EdgeClimbMovementCore.NormalizeInput(new Vector2(float.NaN, 1f)), Is.EqualTo(Vector2.zero));

    var subUnit = EdgeClimbMovementCore.NormalizeInput(new Vector2(0.3f, 0.4f));
    Assert.That(subUnit.x, Is.EqualTo(0.3f).Within(1e-4f));
    Assert.That(subUnit.y, Is.EqualTo(0.4f).Within(1e-4f));

    var diagonal = EdgeClimbMovementCore.NormalizeInput(new Vector2(1f, 1f));
    Assert.That(diagonal.magnitude, Is.EqualTo(1f).Within(1e-4f));
  }

  [Test]
  public void ResolveHorizontalInput_AlignsWithCameraAcrossFrontRearAndSideAngles()
  {
    var rightTangent = Vector3.left; // Facing -Z into +Z hull

    // Camera behind player looking into hull: camera.right == -X == rightTangent -> +1 alignment
    Assert.That(
      EdgeClimbMovementCore.ResolveHorizontalInput(1f, rightTangent, Vector3.left, true, true),
      Is.EqualTo(1f).Within(1e-4f));

    // Camera orbited around front looking back at player: camera.right == +X == -rightTangent -> flips to -1
    Assert.That(
      EdgeClimbMovementCore.ResolveHorizontalInput(1f, rightTangent, Vector3.right, true, true),
      Is.EqualTo(-1f).Within(1e-4f));

    // Camera perpendicular (dot == 0 < 0.15): keeps hull-relative sign
    Assert.That(
      EdgeClimbMovementCore.ResolveHorizontalInput(1f, rightTangent, Vector3.forward, true, true),
      Is.EqualTo(1f).Within(1e-4f));

    // Camera alignment disabled -> unchanged
    Assert.That(
      EdgeClimbMovementCore.ResolveHorizontalInput(1f, rightTangent, Vector3.right, true, false),
      Is.EqualTo(1f).Within(1e-4f));

    // Zero / degenerate inputs
    Assert.That(EdgeClimbMovementCore.ResolveHorizontalInput(0f, rightTangent, Vector3.right, true, true), Is.EqualTo(0f));
    Assert.That(EdgeClimbMovementCore.ResolveHorizontalInput(1f, Vector3.zero, Vector3.right, true, true), Is.EqualTo(1f));
  }

  [Test]
  public void ComputeStepPlan_HandlesVerticalHorizontalDiagonalSprintAndCornerInset()
  {
    var cfg = EdgeClimbConfigSnapshot.CreateDefault();
    var req = new EdgeClimbStepRequest
    {
      CurrentLocalPoint = new Vector3(0f, 1f, 2f),
      CurrentLocalNormal = Vector3.forward,
      MoveInput = new Vector2(0f, 1f),
      IsSprinting = false,
      DeltaTime = 0.5f
    };

    var upPlan = EdgeClimbMovementCore.ComputeStepPlan(in req, in cfg);
    Assert.That(upPlan.HasMovement, Is.True);
    Assert.That(upPlan.CandidateLocalPoint.y, Is.EqualTo(1f + cfg.VerticalSpeed * 0.5f).Within(1e-4f));
    Assert.That(upPlan.CornerWrapProbeLocalPoint.z, Is.EqualTo(2f - cfg.CornerWrapInset).Within(1e-4f));

    // Sprint diagonal clamped to max speed * dt
    req.MoveInput = new Vector2(1f, 1f);
    req.IsSprinting = true;
    var sprintDiag = EdgeClimbMovementCore.ComputeStepPlan(in req, in cfg);
    var maxExpectedStep = Mathf.Max(cfg.HorizontalSpeed, cfg.VerticalSpeed) * cfg.RunSpeedMultiplier * 0.5f;
    Assert.That(sprintDiag.RequestedTravelDistance, Is.LessThanOrEqualTo(maxExpectedStep + 1e-4f));
    Assert.That(sprintDiag.CandidateLocalPoint.x, Is.LessThan(0f)); // rightTangent is -X
    Assert.That(sprintDiag.CandidateLocalPoint.y, Is.GreaterThan(1f));

    // Stationary input -> HasMovement == false
    req.MoveInput = Vector2.zero;
    Assert.That(EdgeClimbMovementCore.ComputeStepPlan(in req, in cfg).HasMovement, Is.False);

    // Invalid normal or non-positive dt -> HasMovement == false
    req.MoveInput = Vector2.up;
    req.DeltaTime = 0f;
    Assert.That(EdgeClimbMovementCore.ComputeStepPlan(in req, in cfg).HasMovement, Is.False);
    req.DeltaTime = 0.1f;
    req.CurrentLocalNormal = Vector3.zero;
    Assert.That(EdgeClimbMovementCore.ComputeStepPlan(in req, in cfg).HasMovement, Is.False);
  }

  [Test]
  public void ShouldTriggerCornerWrap_TriggersOnlyWhenHorizontalTravelStalls()
  {
    Assert.That(EdgeClimbMovementCore.ShouldTriggerCornerWrap(0.2f, 0.02f, 1f, 0.35f), Is.True);
    Assert.That(EdgeClimbMovementCore.ShouldTriggerCornerWrap(0.2f, 0.18f, 1f, 0.35f), Is.False);
    Assert.That(EdgeClimbMovementCore.ShouldTriggerCornerWrap(0.2f, 0.01f, 0f, 0.35f), Is.False);
    Assert.That(EdgeClimbMovementCore.ShouldTriggerCornerWrap(0f, 0f, 1f, 0.35f), Is.False);
    Assert.That(EdgeClimbMovementCore.ShouldTriggerCornerWrap(float.NaN, 0f, 1f, 0.35f), Is.False);
  }

  [Test]
  public void ComputeJumpOffVelocity_PushesOutwardAndUpward()
  {
    var vel = EdgeClimbMovementCore.ComputeJumpOffVelocity(new Vector3(1f, 0.3f, 0f), 2.5f, 3.0f);
    Assert.That(vel.x, Is.EqualTo(2.5f).Within(1e-4f));
    Assert.That(vel.y, Is.EqualTo(3.0f).Within(1e-4f));
    Assert.That(vel.z, Is.EqualTo(0f).Within(1e-4f));

    var fallback = EdgeClimbMovementCore.ComputeJumpOffVelocity(Vector3.zero, 2.5f, 3.0f);
    Assert.That(fallback, Is.EqualTo(new Vector3(0f, 3.0f, 0f)));
  }

  [Test]
  public void ResolveSurfaceModeAndJumpExitVelocity_SupportsPieceModeAndForwardJump()
  {
    var cfg = EdgeClimbConfigSnapshot.CreateDefault();

    Assert.That(EdgeClimbMovementCore.ResolveSurfaceMode(true, true), Is.EqualTo(EdgeClimbSurfaceMode.PieceSurface));
    Assert.That(EdgeClimbMovementCore.ResolveSurfaceMode(true, false), Is.EqualTo(EdgeClimbSurfaceMode.ConvexHull));
    Assert.That(EdgeClimbMovementCore.ResolveSurfaceMode(false, true), Is.EqualTo(EdgeClimbSurfaceMode.ConvexHull));

    // Pressing Forward + Jump launches inward (-worldNormal = -Z) and upward
    var fwdVel = EdgeClimbMovementCore.ResolveJumpExitVelocity(
      verticalInput: 1f,
      worldNormal: Vector3.forward,
      cameraForwardWorld: Vector3.forward,
      hasCameraForward: true,
      in cfg,
      out var fwdDir);
    Assert.That(fwdDir, Is.EqualTo(EdgeClimbJumpExitDirection.ForwardInward));
    Assert.That(fwdVel.z, Is.EqualTo(-cfg.JumpForwardHorizontalSpeed).Within(1e-4f));
    Assert.That(fwdVel.y, Is.EqualTo(cfg.JumpForwardVerticalSpeed).Within(1e-4f));

    // Pressing Back + Jump kicks outward (+Z) into the sea
    var backVel = EdgeClimbMovementCore.ResolveJumpExitVelocity(
      verticalInput: -1f,
      worldNormal: Vector3.forward,
      cameraForwardWorld: Vector3.back,
      hasCameraForward: true,
      in cfg,
      out var backDir);
    Assert.That(backDir, Is.EqualTo(EdgeClimbJumpExitDirection.BackwardOutward));
    Assert.That(backVel.z, Is.EqualTo(cfg.JumpOffHorizontalSpeed).Within(1e-4f));
    Assert.That(backVel.y, Is.EqualTo(cfg.JumpOffVerticalSpeed).Within(1e-4f));

    // Neutral input + camera looking inward (-Z into +Z normal) -> jumps forward/inward
    var camInwardVel = EdgeClimbMovementCore.ResolveJumpExitVelocity(
      verticalInput: 0f,
      worldNormal: Vector3.forward,
      cameraForwardWorld: Vector3.back,
      hasCameraForward: true,
      in cfg,
      out var camInwardDir);
    Assert.That(camInwardDir, Is.EqualTo(EdgeClimbJumpExitDirection.ForwardInward));
    Assert.That(camInwardVel.z, Is.LessThan(0f));

    // Neutral input + camera looking outward (+Z) -> kicks outward
    EdgeClimbMovementCore.ResolveJumpExitVelocity(
      verticalInput: 0f,
      worldNormal: Vector3.forward,
      cameraForwardWorld: Vector3.forward,
      hasCameraForward: true,
      in cfg,
      out var camOutwardDir);
    Assert.That(camOutwardDir, Is.EqualTo(EdgeClimbJumpExitDirection.BackwardOutward));
  }
}
