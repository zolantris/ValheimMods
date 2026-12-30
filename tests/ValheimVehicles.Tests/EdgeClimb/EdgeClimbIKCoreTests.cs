using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.EdgeClimb;

namespace ValheimVehicles.Tests.EdgeClimb;

[TestFixture]
public class EdgeClimbIKCoreTests
{
  [Test]
  public void AdvanceAndComputePose_AlternatesLimbsForVerticalClimbAndHorizontalShimmy()
  {
    var state = default(EdgeClimbIKState);
    var point = new Vector3(0f, 1f, 3f);
    var normal = Vector3.forward;

    // Idle -> inactive
    var idlePose = EdgeClimbIKCore.AdvanceAndComputePose(
      ref state, EdgeClimbState.Idle, point, normal, Vector2.up, 0.1f, 0f);
    Assert.That(idlePose.IsActive, Is.False);
    Assert.That(idlePose.HandWeight, Is.EqualTo(0f));

    // Phase 0.25 of stride: left hand swinging forward (+Y) and outward (+Z), right hand planted lower
    var poseA = EdgeClimbIKCore.AdvanceAndComputePose(
      ref state, EdgeClimbState.Climbing, point, normal, Vector2.up, 0.225f, 0f, 0.45f);
    Assert.That(poseA.IsActive, Is.True);
    Assert.That(poseA.HandWeight, Is.EqualTo(1f));
    Assert.That(poseA.FootWeight, Is.EqualTo(1f));

    // Half-cycle later (+0.45m): roles swap between left and right limbs
    var poseB = EdgeClimbIKCore.AdvanceAndComputePose(
      ref state, EdgeClimbState.Climbing, point, normal, Vector2.up, 0.45f, 0f, 0.45f);
    Assert.That(poseA.LeftHandLocal.z, Is.GreaterThan(poseA.RightHandLocal.z));
    Assert.That(poseB.RightHandLocal.z, Is.GreaterThan(poseB.LeftHandLocal.z));

    // Horizontal shimmy progresses limbs along rightTangent (-X for +Z normal)
    EdgeClimbIKCore.Reset(ref state);
    var shimmy1 = EdgeClimbIKCore.AdvanceAndComputePose(
      ref state, EdgeClimbState.Climbing, point, normal, Vector2.right, 0.15f, 0f, 0.45f);
    var shimmy2 = EdgeClimbIKCore.AdvanceAndComputePose(
      ref state, EdgeClimbState.Climbing, point, normal, Vector2.right, 0.30f, 0f, 0.45f);
    Assert.That(shimmy1.LeftHandLocal.x, Is.Not.EqualTo(shimmy2.LeftHandLocal.x).Within(1e-3f));
  }

  [Test]
  public void AdvanceAndComputePose_VaultBlendsHandsOntoLipAndFadesFootWeightToZero()
  {
    var state = default(EdgeClimbIKState);
    var point = new Vector3(0f, 2f, 3f);
    var normal = Vector3.forward;

    var vaultStart = EdgeClimbIKCore.AdvanceAndComputePose(
      ref state, EdgeClimbState.Vaulting, point, normal, Vector2.up, 0f, 0f);
    var vaultEnd = EdgeClimbIKCore.AdvanceAndComputePose(
      ref state, EdgeClimbState.Vaulting, point, normal, Vector2.up, 0f, 1f);

    Assert.That(vaultStart.IsActive, Is.True);
    Assert.That(vaultStart.HandWeight, Is.EqualTo(1f).Within(1e-4f));
    Assert.That(vaultStart.FootWeight, Is.EqualTo(1f).Within(1e-4f));

    Assert.That(vaultEnd.HandWeight, Is.EqualTo(0.25f).Within(1e-4f));
    Assert.That(vaultEnd.FootWeight, Is.EqualTo(0f).Within(1e-4f));
    // Hands shift inward along -normal as player pulls onto deck
    Assert.That(vaultEnd.LeftHandLocal.z, Is.LessThan(vaultStart.LeftHandLocal.z));

    // Invalid normal -> inactive
    var badNormal = EdgeClimbIKCore.AdvanceAndComputePose(
      ref state, EdgeClimbState.Climbing, point, Vector3.zero, Vector2.up, 0.1f, 0f);
    Assert.That(badNormal.IsActive, Is.False);
  }
}
