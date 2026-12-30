using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Helpers;

namespace ValheimVehicles.Tests;

[TestFixture]
public class TeleportTargetTrackingCoreTests
{
  private static Quaternion YawQuaternion(float degrees)
  {
    var halfAngle = degrees * 0.5f * Mathf.Deg2Rad;
    return new Quaternion(0f, Mathf.Sin(halfAngle), 0f, Mathf.Cos(halfAngle));
  }

  [Test]
  public void ComputePortalExitPosition_AppliesRotationExitDistanceAndHeight()
  {
    var exit = TeleportTargetTrackingCore.ComputePortalExitPosition(
      new Vector3(10f, 2f, 20f),
      YawQuaternion(90f),
      3f);

    Assert.That(exit.x, Is.EqualTo(13f).Within(1e-4f));
    Assert.That(exit.y, Is.EqualTo(3f).Within(1e-4f));
    Assert.That(exit.z, Is.EqualTo(20f).Within(1e-4f));
  }

  [Test]
  public void ComputePortalExitPosition_HandlesNonFiniteAndNegativeInputs()
  {
    var exit = TeleportTargetTrackingCore.ComputePortalExitPosition(
      new Vector3(float.NaN, 0f, 0f),
      new Quaternion(float.NaN, 0f, 0f, 1f),
      -5f);

    Assert.That(exit, Is.EqualTo(new Vector3(0f, 1f, TeleportTargetTrackingCore.DefaultExitDistance)));

    var nanExit = TeleportTargetTrackingCore.ComputePortalExitPosition(
      Vector3.zero,
      Quaternion.identity,
      float.PositiveInfinity);
    Assert.That(nanExit, Is.EqualTo(new Vector3(0f, 1f, TeleportTargetTrackingCore.DefaultExitDistance)));

    var overflowRot = TeleportTargetTrackingCore.ComputePortalExitPosition(
      Vector3.zero,
      new Quaternion(1e30f, 0f, 0f, 1e30f),
      2f);
    Assert.That(overflowRot, Is.EqualTo(new Vector3(0f, 1f, 2f)));
  }

  [Test]
  public void ResolveLiveTarget_PrefersLoadedTransformOverStaleZdo()
  {
    var (exitPos, rot) = TeleportTargetTrackingCore.ResolveLiveTarget(
      new Vector3(100f, 5f, 200f),
      YawQuaternion(90f),
      new Vector3(10f, 0f, 10f),
      Quaternion.identity,
      2f,
      isTeleportWorld: true);

    Assert.That(exitPos.x, Is.EqualTo(102f).Within(1e-4f));
    Assert.That(exitPos.y, Is.EqualTo(6f).Within(1e-4f));
    Assert.That(exitPos.z, Is.EqualTo(200f).Within(1e-4f));
    Assert.That(rot.w, Is.EqualTo(YawQuaternion(90f).w).Within(1e-4f));
  }

  [Test]
  public void ResolveLiveTarget_FallsBackToZdoWhenUnloadedOrNonFinite()
  {
    var (exitPos, rot) = TeleportTargetTrackingCore.ResolveLiveTarget(
      new Vector3(float.NaN, 0f, 0f),
      null,
      new Vector3(50f, 1f, 60f),
      Quaternion.identity,
      2f,
      isTeleportWorld: true);

    Assert.That(exitPos, Is.EqualTo(new Vector3(50f, 2f, 62f)));
    Assert.That(rot, Is.EqualTo(Quaternion.identity));

    var (nonPortalPos, _) = TeleportTargetTrackingCore.ResolveLiveTarget(
      null,
      null,
      new Vector3(5f, 6f, 7f),
      Quaternion.identity,
      2f,
      isTeleportWorld: false);

    Assert.That(nonPortalPos, Is.EqualTo(new Vector3(5f, 6f, 7f)));

    var (badZdoPos, badZdoRot) = TeleportTargetTrackingCore.ResolveLiveTarget(
      null,
      null,
      new Vector3(float.PositiveInfinity, 0f, 0f),
      new Quaternion(0f, float.NaN, 0f, 1f),
      2f,
      isTeleportWorld: false);

    Assert.That(badZdoPos, Is.EqualTo(Vector3.zero));
    Assert.That(badZdoRot, Is.EqualTo(Quaternion.identity));
  }

  [Test]
  public void ShouldAdvanceReferencePosition_HandlesThresholdsAndNonFiniteValues()
  {
    Assert.That(
      TeleportTargetTrackingCore.ShouldAdvanceReferencePosition(Vector3.zero, new Vector3(1f, 0f, 0f)),
      Is.False);
    Assert.That(
      TeleportTargetTrackingCore.ShouldAdvanceReferencePosition(Vector3.zero, new Vector3(2f, 0f, 0f)),
      Is.True);
    Assert.That(
      TeleportTargetTrackingCore.ShouldAdvanceReferencePosition(new Vector3(float.NaN, 0f, 0f), Vector3.one),
      Is.True);
    Assert.That(
      TeleportTargetTrackingCore.ShouldAdvanceReferencePosition(Vector3.zero, new Vector3(float.NaN, 0f, 0f)),
      Is.False);
    Assert.That(
      TeleportTargetTrackingCore.ShouldAdvanceReferencePosition(Vector3.zero, new Vector3(3f, 0f, 0f), -1f),
      Is.True);
  }

  [Test]
  public void ShouldTrackVehiclePortal_ReturnsFalseForGroundPortalAndTrueForVehicleChild()
  {
    Assert.That(TeleportTargetTrackingCore.ShouldTrackVehiclePortal(0), Is.False);
    Assert.That(TeleportTargetTrackingCore.ShouldTrackVehiclePortal(12345), Is.True);
  }

  [Test]
  public void IsPortalMountedOnLoadedVehicle_RejectsOrphanedOrUnloadedVehiclePortal()
  {
    Assert.That(TeleportTargetTrackingCore.IsPortalMountedOnLoadedVehicle(true, true, true), Is.True);
    Assert.That(TeleportTargetTrackingCore.IsPortalMountedOnLoadedVehicle(true, false, false), Is.False);
    Assert.That(TeleportTargetTrackingCore.IsPortalMountedOnLoadedVehicle(true, true, false), Is.False);
    Assert.That(TeleportTargetTrackingCore.IsPortalMountedOnLoadedVehicle(false, true, false), Is.False);
  }

  [Test]
  public void ComputeVehiclePortalExitPose_AppliesVehicleAndLocalTransform()
  {
    var (exitPos, exitRot) = TeleportTargetTrackingCore.ComputeVehiclePortalExitPose(
      new Vector3(100f, 10f, 200f),
      YawQuaternion(90f),
      new Vector3(0f, 1f, 5f),
      YawQuaternion(90f),
      2f);

    // Local (0,1,5) rotated +90Y => (5,1,0) => portal world (105,11,200)
    // Combined yaw +180Y => forward (0,0,-1) => exit (105,12,198)
    Assert.That(exitPos.x, Is.EqualTo(105f).Within(1e-4f));
    Assert.That(exitPos.y, Is.EqualTo(12f).Within(1e-4f));
    Assert.That(exitPos.z, Is.EqualTo(198f).Within(1e-4f));
    Assert.That(Mathf.Abs(exitRot.y), Is.EqualTo(1f).Within(1e-4f));
  }

  [Test]
  public void ComputeVehiclePortalExitPose_HandlesNonFiniteInputs()
  {
    var (exitPos, exitRot) = TeleportTargetTrackingCore.ComputeVehiclePortalExitPose(
      new Vector3(float.NaN, 0f, 0f),
      new Quaternion(float.NaN, 0f, 0f, 1f),
      new Vector3(0f, float.PositiveInfinity, 0f),
      new Quaternion(0f, float.NaN, 0f, 1f),
      2f);

    Assert.That(exitPos, Is.EqualTo(new Vector3(0f, 1f, 2f)));
    Assert.That(exitRot, Is.EqualTo(Quaternion.identity));
  }

  [Test]
  public void ComputeVehicleDirectPose_AppliesVehicleAndLocalPoseWithoutPortalClearance()
  {
    var (pos, rot) = TeleportTargetTrackingCore.ComputeVehicleDirectPose(
      new Vector3(100f, 10f, 200f),
      YawQuaternion(90f),
      new Vector3(0f, 1.029f, -1f),
      YawQuaternion(90f));

    // Local (0, 1.029, -1) rotated +90Y => (-1, 1.029, 0) => world (99, 11.029, 200) (no +1m Y added)
    Assert.That(pos.x, Is.EqualTo(99f).Within(1e-4f));
    Assert.That(pos.y, Is.EqualTo(11.029f).Within(1e-4f));
    Assert.That(pos.z, Is.EqualTo(200f).Within(1e-4f));
    Assert.That(Mathf.Abs(rot.y), Is.EqualTo(1f).Within(1e-4f));

    var (badPos, badRot) = TeleportTargetTrackingCore.ComputeVehicleDirectPose(
      new Vector3(float.NaN, 0f, 0f),
      new Quaternion(float.NaN, 0f, 0f, 1f),
      new Vector3(0f, float.PositiveInfinity, 0f),
      new Quaternion(0f, float.NaN, 0f, 1f));
    Assert.That(badPos, Is.EqualTo(Vector3.zero));
    Assert.That(badRot, Is.EqualTo(Quaternion.identity));
  }

  [Test]
  public void FromEulerDegrees_InverseSafe_NormalizeSafe_AndExtractUprightYawRotation_HandleValidAndDegenerateInputs()
  {
    var yaw90 = TeleportTargetTrackingCore.FromEulerDegrees(new Vector3(0f, 90f, 0f));
    var rotatedBack = yaw90 * new Vector3(0f, 0f, -2f);
    Assert.That(rotatedBack.x, Is.EqualTo(-2f).Within(1e-4f));
    Assert.That(rotatedBack.y, Is.EqualTo(0f).Within(1e-4f));
    Assert.That(rotatedBack.z, Is.EqualTo(0f).Within(1e-4f));

    var invYaw90 = TeleportTargetTrackingCore.InverseSafe(yaw90);
    var roundTrip = yaw90 * invYaw90;
    Assert.That(Mathf.Abs(Quaternion.Dot(roundTrip, Quaternion.identity)), Is.EqualTo(1f).Within(1e-4f));

    Assert.That(TeleportTargetTrackingCore.FromEulerDegrees(new Vector3(float.NaN, 0f, 0f)), Is.EqualTo(Quaternion.identity));
    Assert.That(TeleportTargetTrackingCore.NormalizeSafe(new Quaternion(0f, 0f, 0f, 0f)), Is.EqualTo(Quaternion.identity));
    Assert.That(TeleportTargetTrackingCore.NormalizeSafe(new Quaternion(float.NaN, 0f, 0f, 1f)), Is.EqualTo(Quaternion.identity));

    // Pitched + rolled + yawed vehicle rotation extracts pure upright yaw
    var tiltedYaw90 = TeleportTargetTrackingCore.FromEulerDegrees(new Vector3(15f, 90f, -12f));
    var upright = TeleportTargetTrackingCore.ExtractUprightYawRotation(tiltedYaw90);
    Assert.That(upright.x, Is.EqualTo(0f).Within(1e-5f));
    Assert.That(upright.z, Is.EqualTo(0f).Within(1e-5f));
    var uprightForward = upright * Vector3.forward;
    Assert.That(uprightForward.x, Is.EqualTo(1f).Within(1e-3f));
    Assert.That(uprightForward.z, Is.EqualTo(0f).Within(1e-3f));

    // Straight-up / straight-down forward vector falls back cleanly to identity
    var pitch90 = TeleportTargetTrackingCore.FromEulerDegrees(new Vector3(90f, 0f, 0f));
    Assert.That(TeleportTargetTrackingCore.ExtractUprightYawRotation(pitch90), Is.EqualTo(Quaternion.identity));
  }
}
