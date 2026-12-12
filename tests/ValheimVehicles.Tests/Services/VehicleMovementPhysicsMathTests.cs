using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleMovementPhysicsMathTests
{
  [TestCase(AnchorState.Anchored, true)]
  [TestCase(AnchorState.Idle, false)]
  [TestCase(AnchorState.Reeling, false)]
  [TestCase(AnchorState.Lowering, false)]
  public void IsAnchorDropped_MatchesAnchoredStateOnly(AnchorState state, bool expected)
  {
    Assert.That(VehicleMovementPhysicsMath.IsAnchorDropped(state), Is.EqualTo(expected));
  }

  [Test]
  public void ComputeMaxVerticalOffset_SelectsFlightOrBallastOffset()
  {
    // Flight disabled -> always ballast
    Assert.That(VehicleMovementPhysicsMath.ComputeMaxVerticalOffset(
      allowFlight: false, isFlying: true, onboardMaxY: 50f, waterLevel: 30f,
      targetHeight: 100f, surfaceOffset: 0f, flightClimbingOffset: 2f, ballastClimbingOffset: 0.5f),
      Is.EqualTo(0.5f));

    // Flight enabled + flying -> flight offset
    Assert.That(VehicleMovementPhysicsMath.ComputeMaxVerticalOffset(
      allowFlight: true, isFlying: true, onboardMaxY: 10f, waterLevel: 30f,
      targetHeight: 0f, surfaceOffset: 0f, flightClimbingOffset: 2f, ballastClimbingOffset: 0.5f),
      Is.EqualTo(2f));

    // Flight enabled + onboard above water -> flight offset
    Assert.That(VehicleMovementPhysicsMath.ComputeMaxVerticalOffset(
      allowFlight: true, isFlying: false, onboardMaxY: 35f, waterLevel: 30f,
      targetHeight: 0f, surfaceOffset: 0f, flightClimbingOffset: 2f, ballastClimbingOffset: 0.5f),
      Is.EqualTo(2f));

    // Flight enabled + targetHeight - 2 > surfaceOffset -> flight offset
    Assert.That(VehicleMovementPhysicsMath.ComputeMaxVerticalOffset(
      allowFlight: true, isFlying: false, onboardMaxY: 10f, waterLevel: 30f,
      targetHeight: 5f, surfaceOffset: 2f, flightClimbingOffset: 2f, ballastClimbingOffset: 0.5f),
      Is.EqualTo(2f));

    // Flight enabled + submerged/below threshold -> ballast offset
    Assert.That(VehicleMovementPhysicsMath.ComputeMaxVerticalOffset(
      allowFlight: true, isFlying: false, onboardMaxY: 10f, waterLevel: 30f,
      targetHeight: 2f, surfaceOffset: 2f, flightClimbingOffset: 2f, ballastClimbingOffset: 0.5f),
      Is.EqualTo(0.5f));
  }

  [Test]
  public void ComputeRudderForce_ClampsEachSpeedSettingToMaxVelocity()
  {
    Assert.That(VehicleMovementPhysicsMath.ComputeRudderForce(Ship.Speed.Stop, 2f, 3f, 6f, 12f, 10f), Is.EqualTo(0f));
    Assert.That(VehicleMovementPhysicsMath.ComputeRudderForce(Ship.Speed.Back, 2f, 3f, 6f, 12f, 10f), Is.EqualTo(2f));
    Assert.That(VehicleMovementPhysicsMath.ComputeRudderForce(Ship.Speed.Slow, 2f, 3f, 6f, 12f, 10f), Is.EqualTo(3f));
    Assert.That(VehicleMovementPhysicsMath.ComputeRudderForce(Ship.Speed.Half, 2f, 3f, 6f, 12f, 10f), Is.EqualTo(6f));
    Assert.That(VehicleMovementPhysicsMath.ComputeRudderForce(Ship.Speed.Full, 2f, 3f, 6f, 12f, 10f), Is.EqualTo(10f));
    Assert.That(VehicleMovementPhysicsMath.ComputeRudderForce((Ship.Speed)999, 2f, 3f, 6f, 12f, 10f), Is.EqualTo(1f));
  }

  [Test]
  public void ComputeCrossWindDirection_ProjectsWindOntoShipHorizontalPlane()
  {
    var up = Vector3.up;
    var forward = Vector3.forward;

    // Wind power active uses shipForward; Cross(Cross(forward, up), up) == -forward
    var active = VehicleMovementPhysicsMath.ComputeCrossWindDirection(Vector3.right, forward, up, isWindPowerActive: true);
    Assert.That(active, Is.EqualTo(-forward));

    // Wind power inactive uses windDir; Cross(Cross(right, up), up) == -right
    var inactive = VehicleMovementPhysicsMath.ComputeCrossWindDirection(Vector3.right, forward, up, isWindPowerActive: false);
    Assert.That(inactive, Is.EqualTo(-Vector3.right));
  }

  [Test]
  public void ComputeWindSailTurnTime_And_SailForceEnergy_ReturnExpectedValues()
  {
    Assert.That(VehicleMovementPhysicsMath.ComputeWindSailTurnTime(Vector3.forward, Vector3.forward), Is.EqualTo(1f).Within(0.0001f));
    Assert.That(VehicleMovementPhysicsMath.ComputeWindSailTurnTime(Vector3.forward, Vector3.back), Is.EqualTo(0f).Within(0.0001f));
    Assert.That(VehicleMovementPhysicsMath.ComputeWindSailTurnTime(Vector3.forward, Vector3.right), Is.EqualTo(0.5f).Within(0.0001f));

    Assert.That(VehicleMovementPhysicsMath.ComputeSailForceEnergy(4f, 0.75f, 2f), Is.EqualTo(6f).Within(0.0001f));
  }
}
