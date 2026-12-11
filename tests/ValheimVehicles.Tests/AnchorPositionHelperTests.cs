using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Helpers;

namespace ValheimVehicles.Tests;

[TestFixture]
public class AnchorPositionHelperTests
{
  [Test]
  public void ResolveHolderWorldPosition_WhenVehiclePoseAvailable_UsesVehiclePlusRotatedMbPosition()
  {
    var transformPos = new Vector3(1f, 2f, 3f);
    var vehiclePos = new Vector3(100f, 30f, 200f);
    var vehicleRot = new Quaternion(0f, Mathf.Sin(Mathf.PI * 0.25f), 0f, Mathf.Cos(Mathf.PI * 0.25f)); // 90 deg Y
    var mbLocalPos = new Vector3(2f, 1.5f, 0f);

    var resolved = AnchorPositionHelper.ResolveHolderWorldPosition(
      transformPos,
      true,
      vehiclePos,
      vehicleRot,
      mbLocalPos);

    Assert.That(resolved.x, Is.EqualTo(100f).Within(1e-4f));
    Assert.That(resolved.y, Is.EqualTo(31.5f).Within(1e-4f));
    Assert.That(resolved.z, Is.EqualTo(198f).Within(1e-4f));
  }

  [Test]
  public void ResolveHolderWorldPosition_WhenVehiclePoseUnavailable_ReturnsTransformPosition()
  {
    var transformPos = new Vector3(12f, 34f, 56f);

    var resolved = AnchorPositionHelper.ResolveHolderWorldPosition(
      transformPos,
      false,
      new Vector3(999f, 999f, 999f),
      Quaternion.identity,
      new Vector3(5f, 5f, 5f));

    Assert.That(resolved, Is.EqualTo(transformPos));
  }

  [Test]
  public void ComputeAnchorStartWorldPosition_AppliesHolderRotation()
  {
    var holderPos = new Vector3(10f, 20f, 30f);
    var holderRot = new Quaternion(0f, 1f, 0f, 0f); // 180 deg Y
    var startLocal = new Vector3(1f, -0.5f, 2f);

    var worldPos = AnchorPositionHelper.ComputeAnchorStartWorldPosition(
      holderPos,
      holderRot,
      startLocal);

    Assert.That(worldPos.x, Is.EqualTo(9f).Within(1e-4f));
    Assert.That(worldPos.y, Is.EqualTo(19.5f).Within(1e-4f));
    Assert.That(worldPos.z, Is.EqualTo(28f).Within(1e-4f));
  }

  [Test]
  public void ComputeLocalDownDirection_HandlesDegenerateQuaternionsSafely()
  {
    Assert.That(
      AnchorPositionHelper.ComputeLocalDownDirection(new Quaternion(0f, 0f, 0f, 0f)),
      Is.EqualTo(Vector3.down));
    Assert.That(
      AnchorPositionHelper.ComputeLocalDownDirection(new Quaternion(float.NaN, 0f, 0f, 1f)),
      Is.EqualTo(Vector3.down));
  }

  [Test]
  public void ComputeClampedDropDistance_ClampsWithinMinAndMax()
  {
    Assert.That(
      AnchorPositionHelper.ComputeClampedDropDistance(30f, 20f, 1f, 40f),
      Is.EqualTo(10f).Within(1e-4f));
    Assert.That(
      AnchorPositionHelper.ComputeClampedDropDistance(30f, 35f, 1f, 40f),
      Is.EqualTo(1f).Within(1e-4f));
    Assert.That(
      AnchorPositionHelper.ComputeClampedDropDistance(100f, 10f, 1f, 40f),
      Is.EqualTo(40f).Within(1e-4f));
  }

  [Test]
  public void ComputeClampedDropDistance_HandlesNonFiniteInputsSafely()
  {
    Assert.That(
      AnchorPositionHelper.ComputeClampedDropDistance(float.NaN, 10f, 1f, 40f),
      Is.EqualTo(1f).Within(1e-4f));
    Assert.That(
      AnchorPositionHelper.ComputeClampedDropDistance(20f, float.PositiveInfinity, 0f, 40f),
      Is.EqualTo(0f).Within(1e-4f));
    Assert.That(
      AnchorPositionHelper.ComputeClampedDropDistance(20f, 10f, float.NaN, float.PositiveInfinity),
      Is.EqualTo(0f).Within(1e-4f));
  }

  [Test]
  public void ComputeAnchoredLocalPosition_StaysDirectlyBelowHolderAtGroundDepth()
  {
    var startLocal = new Vector3(0.25f, -0.5f, -0.1f);

    var target = AnchorPositionHelper.ComputeAnchoredLocalPosition(
      startLocal,
      Quaternion.identity,
      anchorStartWorldY: 32f,
      groundHeight: 20f,
      maxDropDistance: 40f);

    Assert.That(target.x, Is.EqualTo(0.25f).Within(1e-4f));
    Assert.That(target.y, Is.EqualTo(-12.5f).Within(1e-4f));
    Assert.That(target.z, Is.EqualTo(-0.1f).Within(1e-4f));
  }

  [Test]
  public void ComputeAnchoredLocalPosition_WhenVehicleRolled90Degrees_HangsStraightDownInWorldSpace()
  {
    var holderPos = new Vector3(50f, 30f, 50f);
    var rolled90Z = new Quaternion(0f, 0f, Mathf.Sin(Mathf.PI * 0.25f), Mathf.Cos(Mathf.PI * 0.25f));
    var startLocal = new Vector3(0f, -0.5f, 0f);
    var startWorld = AnchorPositionHelper.ComputeAnchorStartWorldPosition(holderPos, rolled90Z, startLocal);

    var targetLocal = AnchorPositionHelper.ComputeAnchoredLocalPosition(
      startLocal,
      rolled90Z,
      anchorStartWorldY: startWorld.y,
      groundHeight: startWorld.y - 12f,
      maxDropDistance: 40f);

    var targetWorld = holderPos + rolled90Z * targetLocal;

    Assert.That(targetWorld.x, Is.EqualTo(startWorld.x).Within(1e-4f));
    Assert.That(targetWorld.y, Is.EqualTo(startWorld.y - 12f).Within(1e-4f));
    Assert.That(targetWorld.z, Is.EqualTo(startWorld.z).Within(1e-4f));
  }

  [Test]
  public void AlignLocalPositionBelowHolder_ResetsHorizontalDriftAndClampsVerticalRange()
  {
    var startLocal = new Vector3(0.5f, -1f, 0.25f);

    var drifted = AnchorPositionHelper.AlignLocalPositionBelowHolder(
      new Vector3(15f, -10f, -20f),
      startLocal,
      Quaternion.identity,
      40f);
    Assert.That(drifted, Is.EqualTo(new Vector3(0.5f, -10f, 0.25f)));

    var tooDeep = AnchorPositionHelper.AlignLocalPositionBelowHolder(
      new Vector3(2f, -100f, 2f),
      startLocal,
      Quaternion.identity,
      40f);
    Assert.That(tooDeep, Is.EqualTo(new Vector3(0.5f, -41f, 0.25f)));

    var aboveStart = AnchorPositionHelper.AlignLocalPositionBelowHolder(
      new Vector3(2f, 5f, 2f),
      startLocal,
      Quaternion.identity,
      40f);
    Assert.That(aboveStart, Is.EqualTo(new Vector3(0.5f, -1f, 0.25f)));

    var nonFinite = AnchorPositionHelper.AlignLocalPositionBelowHolder(
      new Vector3(0f, float.NaN, 0f),
      startLocal,
      Quaternion.identity,
      float.NaN);
    Assert.That(nonFinite, Is.EqualTo(new Vector3(0.5f, -1f, 0.25f)));
  }

  [Test]
  public void HasHolderShifted_DetectsInitialSyncPositionAndRotationChanges()
  {
    var pos = new Vector3(10f, 30f, 20f);
    var rot = Quaternion.identity;
    var tiltedRot = new Quaternion(0f, 0f, Mathf.Sin(0.1f), Mathf.Cos(0.1f));

    Assert.That(AnchorPositionHelper.HasHolderShifted(false, pos, pos, rot, rot), Is.True);
    Assert.That(AnchorPositionHelper.HasHolderShifted(true, pos, pos, rot, rot), Is.False);
    Assert.That(
      AnchorPositionHelper.HasHolderShifted(true, pos + new Vector3(0.05f, 0f, 0f), pos, rot, rot),
      Is.True);
    Assert.That(
      AnchorPositionHelper.HasHolderShifted(true, pos, pos, tiltedRot, rot),
      Is.True);
    Assert.That(
      AnchorPositionHelper.HasHolderShifted(true, pos + new Vector3(0.05f, 0f, 0f), pos, rot, rot, -1f),
      Is.True);
  }

  [Test]
  public void HasAnchorDrifted_DetectsDriftBeyondThreshold()
  {
    var target = new Vector3(0f, -10f, 0f);

    Assert.That(AnchorPositionHelper.HasAnchorDrifted(target, target), Is.False);
    Assert.That(
      AnchorPositionHelper.HasAnchorDrifted(new Vector3(0.2f, -10f, 0f), target),
      Is.True);
    Assert.That(
      AnchorPositionHelper.HasAnchorDrifted(new Vector3(0.2f, -10f, 0f), target, float.NaN),
      Is.True);
  }
}
