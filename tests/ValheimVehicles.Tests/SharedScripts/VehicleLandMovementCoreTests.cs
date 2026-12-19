using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
public class VehicleLandMovementCoreTests
{
  [Test]
  public void DefaultSlopeGravityCompensation_IsExactUnity()
  {
    Assert.That(VehicleLandMovementCore.DefaultSlopeGravityCompensation, Is.EqualTo(1.0f));
  }

  [Test]
  public void ShouldApplyIdleStop_ReturnsTrueWhenIdleOrAnchoredBraking()
  {
    Assert.That(VehicleLandMovementCore.ShouldApplyIdleStop(true, false), Is.True);
    Assert.That(VehicleLandMovementCore.ShouldApplyIdleStop(false, true), Is.True);
    Assert.That(VehicleLandMovementCore.ShouldApplyIdleStop(true, true), Is.True);
    Assert.That(VehicleLandMovementCore.ShouldApplyIdleStop(false, false), Is.False);
  }

  [Test]
  public void ComputeIdleSlopeGravityCounterForce_CancelsTangentialGravityOnSlopes()
  {
    var gravity = new Vector3(0f, -9.81f, 0f);

    // Flat ground: no tangential gravity
    var flatCounter = VehicleLandMovementCore.ComputeIdleSlopeGravityCounterForce(gravity, Vector3.up);
    Assert.That(flatCounter, Is.EqualTo(Vector3.zero));

    // Degenerate zero normal falls back to Vector3.up (flat)
    var degenerateCounter = VehicleLandMovementCore.ComputeIdleSlopeGravityCounterForce(gravity, Vector3.zero);
    Assert.That(degenerateCounter, Is.EqualTo(Vector3.zero));

    // 45-degree side slope: counter-force cancels tangential gravity exactly
    var slopeNormal = new Vector3(1f, 1f, 0f).normalized;
    var slopeCounter = VehicleLandMovementCore.ComputeIdleSlopeGravityCounterForce(gravity, slopeNormal);
    var netTangential = Vector3.ProjectOnPlane(gravity + slopeCounter, slopeNormal);

    Assert.That(slopeCounter.sqrMagnitude, Is.GreaterThan(0f));
    Assert.That(netTangential.magnitude, Is.LessThan(0.0001f));
  }

  [Test]
  public void ComputeIdleStopPlanarVelocity_InterpolatesToZeroAndHandlesZeroDuration()
  {
    var start = new Vector3(10f, 0f, -4f);

    var atStart = VehicleLandMovementCore.ComputeIdleStopPlanarVelocity(start, 0f, 0.2f);
    Assert.That(atStart, Is.EqualTo(start));

    var atHalf = VehicleLandMovementCore.ComputeIdleStopPlanarVelocity(start, 0.1f, 0.2f);
    Assert.That(atHalf.x, Is.EqualTo(5f).Within(0.001f));
    Assert.That(atHalf.z, Is.EqualTo(-2f).Within(0.001f));

    var atEnd = VehicleLandMovementCore.ComputeIdleStopPlanarVelocity(start, 0.2f, 0.2f);
    Assert.That(atEnd, Is.EqualTo(Vector3.zero));

    var zeroDuration = VehicleLandMovementCore.ComputeIdleStopPlanarVelocity(start, 0f, 0f);
    Assert.That(zeroDuration, Is.EqualTo(Vector3.zero));
  }
}
