using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;

namespace VehicleTools.Tests.Recall;

[TestFixture]
public class RecallLandingPositionCoreTests
{
  [Test]
  public void ResolveLandingPosition_FollowsPriorityOrder()
  {
    var root = new Vector3(10f, 5f, 20f);
    var beaconOffset = new Vector3(1f, 0f, 2f);
    var helmOffset = new Vector3(0f, 1f, -3f);
    var rayHit = new Vector3(11f, 7f, 22f);

    var p1 = RecallLandingPositionCore.ResolveLandingPosition(root, Quaternion.identity, true, beaconOffset, true, helmOffset, true, rayHit, 2.5f, out var s1);
    Assert.That(s1, Is.EqualTo(RecallLandingSource.BeaconPad));
    Assert.That(p1.x, Is.EqualTo(11f).Within(0.001f));

    var p2 = RecallLandingPositionCore.ResolveLandingPosition(root, Quaternion.identity, false, Vector3.zero, true, helmOffset, true, rayHit, 2.5f, out var s2);
    Assert.That(s2, Is.EqualTo(RecallLandingSource.HelmOffset));
    Assert.That(p2.z, Is.EqualTo(17f).Within(0.001f));

    var p3 = RecallLandingPositionCore.ResolveLandingPosition(root, Quaternion.identity, false, Vector3.zero, false, Vector3.zero, true, rayHit, 2.5f, out var s3);
    Assert.That(s3, Is.EqualTo(RecallLandingSource.DeckRaycast));
    Assert.That(p3.y, Is.EqualTo(7.2f).Within(0.001f));

    var p4 = RecallLandingPositionCore.ResolveLandingPosition(root, Quaternion.identity, false, Vector3.zero, false, Vector3.zero, false, Vector3.zero, 2.5f, out var s4);
    Assert.That(s4, Is.EqualTo(RecallLandingSource.SafeAboveRoot));
    Assert.That(p4.y, Is.EqualTo(7.5f).Within(0.001f));
  }

  private static Quaternion YawQuaternion(float degrees)
  {
    var halfRad = degrees * 0.5f * Mathf.Deg2Rad;
    return new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
  }

  [Test]
  public void ComputeBeaconTeleportLocalPose_TransformsTeleportPointByBeaconPose()
  {
    var beaconPos = new Vector3(2f, 0.5f, 3f);
    var beaconRot = YawQuaternion(90f);
    var tpLocalPos = new Vector3(0f, 1.029f, -1f);
    var tpLocalRot = YawQuaternion(180f);

    RecallLandingPositionCore.ComputeBeaconTeleportLocalPose(
      beaconPos,
      beaconRot,
      hasTeleportPoint: true,
      tpLocalPos,
      tpLocalRot,
      out var effectivePos,
      out var effectiveRot);

    // (0, 1.029, -1) rotated +90Y => (-1, 1.029, 0) + (2, 0.5, 3) => (1, 1.529, 3)
    Assert.That(effectivePos.x, Is.EqualTo(1f).Within(0.001f));
    Assert.That(effectivePos.y, Is.EqualTo(1.529f).Within(0.001f));
    Assert.That(effectivePos.z, Is.EqualTo(3f).Within(0.001f));
    Assert.That(Mathf.Abs(Quaternion.Dot(effectiveRot, beaconRot * tpLocalRot)), Is.EqualTo(1f).Within(0.001f));

    // When beaconOffsetIncludesTeleportPoint is true, ResolveLandingPosition does not add +0.35m Y
    var worldPos = RecallLandingPositionCore.ResolveLandingPosition(
      new Vector3(10f, 5f, 20f),
      Quaternion.identity,
      hasBeaconLocalOffset: true,
      effectivePos,
      beaconOffsetIncludesTeleportPoint: true,
      false,
      Vector3.zero,
      false,
      Vector3.zero,
      2.5f,
      out var source);
    Assert.That(source, Is.EqualTo(RecallLandingSource.BeaconPad));
    Assert.That(worldPos.x, Is.EqualTo(11f).Within(0.001f));
    Assert.That(worldPos.y, Is.EqualTo(6.529f).Within(0.001f));
    Assert.That(worldPos.z, Is.EqualTo(23f).Within(0.001f));
  }

  [Test]
  public void ComputeBeaconTeleportLocalPose_FallsBackToDefaultOffsetWhenMissingOrNonFinite()
  {
    RecallLandingPositionCore.ComputeBeaconTeleportLocalPose(
      new Vector3(1f, 2f, 3f),
      Quaternion.identity,
      hasTeleportPoint: false,
      new Vector3(0f, 1f, -1f),
      Quaternion.identity,
      out var fallbackPos,
      out var fallbackRot);

    Assert.That(fallbackPos.x, Is.EqualTo(1f).Within(0.001f));
    Assert.That(fallbackPos.y, Is.EqualTo(2f + RecallLandingPositionCore.DefaultBeaconVerticalOffset).Within(0.001f));
    Assert.That(fallbackPos.z, Is.EqualTo(3f).Within(0.001f));
    Assert.That(fallbackRot, Is.EqualTo(Quaternion.identity));

    RecallLandingPositionCore.ComputeBeaconTeleportLocalPose(
      new Vector3(float.NaN, 0f, 0f),
      new Quaternion(0f, 0f, 0f, 0f),
      hasTeleportPoint: true,
      new Vector3(0f, float.PositiveInfinity, 0f),
      Quaternion.identity,
      out var sanitizedPos,
      out var sanitizedRot);

    Assert.That(sanitizedPos.y, Is.EqualTo(RecallLandingPositionCore.DefaultBeaconVerticalOffset).Within(0.001f));
    Assert.That(sanitizedRot, Is.EqualTo(Quaternion.identity));
  }
}
