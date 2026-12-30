using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.EdgeClimb;

namespace ValheimVehicles.Tests.EdgeClimb;

[TestFixture]
public class EdgeClimbVaultCoreTests
{
  [Test]
  public void EvaluateTopEdge_TriggersOnNormalCrestAndHeightCrestOnlyWhenClimbingUpOrJumping()
  {
    var cfg = EdgeClimbConfigSnapshot.CreateDefault();
    var bounds = new Bounds(Vector3.zero, new Vector3(6f, 4f, 10f)); // min.y = -2, max.y = 2

    // Normal crest (top deck normal) while pressing Up
    var normalCrest = EdgeClimbVaultCore.EvaluateTopEdge(
      new Vector3(0f, 1.8f, 5f),
      Vector3.up,
      Vector3.forward,
      bounds,
      verticalInput: 0.8f,
      jumpPressed: false,
      verticalProgressRatio: 0.8f,
      in cfg);
    Assert.That(normalCrest.ShouldAttemptVault, Is.True);
    Assert.That(normalCrest.IsNormalCrest, Is.True);
    Assert.That(normalCrest.InwardLocalDir.z, Is.EqualTo(-1f).Within(1e-4f));

    // Height crest (chest >= max.y - 0.45 -> localY + 1.0 >= 1.55 -> localY >= 0.55) with stalled progress
    var heightCrest = EdgeClimbVaultCore.EvaluateTopEdge(
      new Vector3(0f, 0.7f, 5f),
      Vector3.forward,
      Vector3.forward,
      bounds,
      verticalInput: 1f,
      jumpPressed: false,
      verticalProgressRatio: 0.1f,
      in cfg);
    Assert.That(heightCrest.ShouldAttemptVault, Is.True);
    Assert.That(heightCrest.IsHeightCrest, Is.True);

    // Jump near top crest triggers even if not holding W
    var jumpCrest = EdgeClimbVaultCore.EvaluateTopEdge(
      new Vector3(0f, 0.7f, 5f),
      Vector3.forward,
      Vector3.forward,
      bounds,
      verticalInput: 0f,
      jumpPressed: true,
      verticalProgressRatio: 1f,
      in cfg);
    Assert.That(jumpCrest.ShouldAttemptVault, Is.True);

    // Mid-hull climbing up with healthy progress -> does NOT vault
    var midWall = EdgeClimbVaultCore.EvaluateTopEdge(
      new Vector3(0f, -0.5f, 5f),
      Vector3.forward,
      Vector3.forward,
      bounds,
      verticalInput: 1f,
      jumpPressed: false,
      verticalProgressRatio: 0.9f,
      in cfg);
    Assert.That(midWall.ShouldAttemptVault, Is.False);

    // Climbing down at crest -> does NOT vault
    var climbingDown = EdgeClimbVaultCore.EvaluateTopEdge(
      new Vector3(0f, 1.9f, 5f),
      Vector3.up,
      Vector3.forward,
      bounds,
      verticalInput: -0.5f,
      jumpPressed: false,
      verticalProgressRatio: 0f,
      in cfg);
    Assert.That(climbingDown.ShouldAttemptVault, Is.False);
  }

  [Test]
  public void ResolveInwardDirectionAndProbeOrigin_FallsBackGracefully()
  {
    var bounds = new Bounds(Vector3.zero, new Vector3(6f, 4f, 10f));

    // Both normals vertical -> falls back toward hull center
    var dirToCenter = EdgeClimbVaultCore.ResolveInwardHorizontalDirection(
      new Vector3(3f, 2f, 0f),
      Vector3.up,
      Vector3.up,
      bounds);
    Assert.That(dirToCenter.x, Is.EqualTo(-1f).Within(1e-4f));

    // Previous vertical, new horizontal -> uses -newLocalNormal
    var dirFromNew = EdgeClimbVaultCore.ResolveInwardHorizontalDirection(
      new Vector3(0f, 2f, 0f),
      Vector3.up,
      Vector3.right,
      bounds);
    Assert.That(dirFromNew.x, Is.EqualTo(-1f).Within(1e-4f));

    // Everything degenerate -> Vector3.forward
    Assert.That(
      EdgeClimbVaultCore.ResolveInwardHorizontalDirection(Vector3.zero, Vector3.up, Vector3.up, bounds),
      Is.EqualTo(Vector3.forward));

    var origin = EdgeClimbVaultCore.ComputeDeckProbeOriginLocal(new Vector3(0f, 2f, 5f), Vector3.back, 0.85f, 1.4f);
    Assert.That(origin, Is.EqualTo(new Vector3(0f, 3.4f, 4.15f)));
    Assert.That(EdgeClimbVaultCore.ComputeDeckProbeOriginLocal(new Vector3(float.NaN, 0f, 0f), Vector3.back, 0.85f, 1.4f), Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void EvaluateVaultArc_IsContinuousFromStartThroughLipToDeck()
  {
    var start = new Vector3(0f, 1.5f, 5.4f);
    var target = new Vector3(0f, 2.0f, 4.5f);

    var p0 = EdgeClimbVaultCore.EvaluateVaultArc(start, target, 0f);
    var pBeforeSplit = EdgeClimbVaultCore.EvaluateVaultArc(start, target, 0.449f);
    var pSplit = EdgeClimbVaultCore.EvaluateVaultArc(start, target, 0.45f);
    var pAfterSplit = EdgeClimbVaultCore.EvaluateVaultArc(start, target, 0.451f);
    var p1 = EdgeClimbVaultCore.EvaluateVaultArc(start, target, 1f);

    Assert.That(Vector3.Distance(p0, start), Is.LessThan(1e-4f));
    Assert.That(Vector3.Distance(p1, target), Is.LessThan(1e-4f));
    Assert.That(pSplit.y, Is.GreaterThan(target.y + 0.3f));
    Assert.That(Vector3.Distance(pBeforeSplit, pSplit), Is.LessThan(0.02f));
    Assert.That(Vector3.Distance(pAfterSplit, pSplit), Is.LessThan(0.02f));

    // NaN start falls back to target
    Assert.That(EdgeClimbVaultCore.EvaluateVaultArc(new Vector3(float.NaN, 0f, 0f), target, 0.5f), Is.EqualTo(target));
  }

  [Test]
  public void ShouldReleaseAtBottomOrWater_RespectsBottomMarginAndUnderwaterMode()
  {
    var cfg = EdgeClimbConfigSnapshot.CreateDefault();
    var bounds = new Bounds(Vector3.zero, new Vector3(6f, 4f, 10f)); // min.y = -2

    // Climbing down at bottom edge -> releases
    Assert.That(EdgeClimbVaultCore.ShouldReleaseAtBottomOrWater(-1.9f, bounds, 31f, 30f, false, -1f, in cfg), Is.True);
    // Climbing up at bottom edge -> stays attached
    Assert.That(EdgeClimbVaultCore.ShouldReleaseAtBottomOrWater(-1.9f, bounds, 31f, 30f, false, 1f, in cfg), Is.False);
    // Climbing down below water submerge depth without underwater access -> releases
    Assert.That(EdgeClimbVaultCore.ShouldReleaseAtBottomOrWater(0f, bounds, 29.2f, 30f, false, -1f, in cfg), Is.True);
    // Submarine underwater access enabled -> stays attached underwater
    Assert.That(EdgeClimbVaultCore.ShouldReleaseAtBottomOrWater(0f, bounds, 25.0f, 30f, true, -1f, in cfg), Is.False);
    // Mid-hull above water climbing down -> stays attached
    Assert.That(EdgeClimbVaultCore.ShouldReleaseAtBottomOrWater(0f, bounds, 31.0f, 30f, false, -1f, in cfg), Is.False);
  }

  [Test]
  public void DamageCancelAndHullRebuildRecovery_ValidateThresholdsAndNaN()
  {
    Assert.That(EdgeClimbVaultCore.ShouldCancelFromDamage(true, 10f, 5f), Is.True);
    Assert.That(EdgeClimbVaultCore.ShouldCancelFromDamage(true, 5f, 5f), Is.False);
    Assert.That(EdgeClimbVaultCore.ShouldCancelFromDamage(false, 50f, 5f), Is.False);
    Assert.That(EdgeClimbVaultCore.ShouldCancelFromDamage(true, float.NaN, 5f), Is.False);

    Assert.That(EdgeClimbVaultCore.IsHullRebuildRecoveryValid(Vector3.zero, new Vector3(1.5f, 0f, 0f), 3.0f), Is.True);
    Assert.That(EdgeClimbVaultCore.IsHullRebuildRecoveryValid(Vector3.zero, new Vector3(3.5f, 0f, 0f), 3.0f), Is.False);
    Assert.That(EdgeClimbVaultCore.IsHullRebuildRecoveryValid(Vector3.zero, new Vector3(float.NaN, 0f, 0f), 3.0f), Is.False);
  }

  [Test]
  public void PieceEntranceProbeHelpers_GateByPieceModeAndComputeInwardPoint()
  {
    Assert.That(EdgeClimbVaultCore.ShouldProbePieceEntrance(EdgeClimbSurfaceMode.ConvexHull, 1f, true), Is.False);
    Assert.That(EdgeClimbVaultCore.ShouldProbePieceEntrance(EdgeClimbSurfaceMode.PieceSurface, 0f, false), Is.False);
    Assert.That(EdgeClimbVaultCore.ShouldProbePieceEntrance(EdgeClimbSurfaceMode.PieceSurface, 0.5f, false), Is.True);
    Assert.That(EdgeClimbVaultCore.ShouldProbePieceEntrance(EdgeClimbSurfaceMode.PieceSurface, 0f, true), Is.True);

    var probe = EdgeClimbVaultCore.ComputeEntranceProbePointLocal(new Vector3(0f, 1f, 4f), Vector3.forward, 1.25f, 0.8f);
    Assert.That(probe, Is.EqualTo(new Vector3(0f, 1.8f, 2.75f)));

    // Degenerate / NaN fallbacks
    Assert.That(EdgeClimbVaultCore.ComputeEntranceProbePointLocal(new Vector3(float.NaN, 0f, 0f), Vector3.forward, 1f, 0f), Is.EqualTo(Vector3.zero));
    var verticalFallback = EdgeClimbVaultCore.ComputeEntranceProbePointLocal(Vector3.zero, Vector3.up, 1f, 0f);
    Assert.That(verticalFallback.y, Is.EqualTo(-1f).Within(1e-4f));
    var zeroNormalFallback = EdgeClimbVaultCore.ComputeEntranceProbePointLocal(Vector3.zero, Vector3.zero, 1f, 0f);
    Assert.That(zeroNormalFallback.z, Is.EqualTo(1f).Within(1e-4f));
  }
}
