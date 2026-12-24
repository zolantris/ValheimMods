using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure physics and state computation helpers extracted from VehicleMovementController
/// so they can be unit-tested headlessly without Unity MonoBehaviour/Transform ICalls.
/// </summary>
public static class VehicleMovementPhysicsMath
{
  public static bool IsAnchorDropped(AnchorState state)
  {
    return state == AnchorState.Anchored;
  }

  public static float ComputeMaxVerticalOffset(
    bool allowFlight,
    bool isFlying,
    float onboardMaxY,
    float waterLevel,
    float targetHeight,
    float surfaceOffset,
    float flightClimbingOffset,
    float ballastClimbingOffset)
  {
    if (allowFlight &&
        (isFlying || onboardMaxY > waterLevel || targetHeight - 2f > surfaceOffset))
    {
      return flightClimbingOffset;
    }

    return ballastClimbingOffset;
  }

  public static float ComputeRudderForce(
    Ship.Speed speed,
    float backSpeed,
    float slowSpeed,
    float halfSpeed,
    float fullSpeed,
    float maxLinearVelocity)
  {
    var maxVel = Mathf.Max(0f, maxLinearVelocity);
    return speed switch
    {
      Ship.Speed.Stop => 0f,
      Ship.Speed.Back => Mathf.Clamp(backSpeed, 0f, maxVel),
      Ship.Speed.Slow => Mathf.Clamp(slowSpeed, 0f, maxVel),
      Ship.Speed.Half => Mathf.Clamp(halfSpeed, 0f, maxVel),
      Ship.Speed.Full => Mathf.Clamp(fullSpeed, 0f, maxVel),
      _ => 1f
    };
  }

  public static Vector3 ComputeCrossWindDirection(
    Vector3 windDir,
    Vector3 shipForward,
    Vector3 shipUp,
    bool isWindPowerActive)
  {
    var effectiveWind = isWindPowerActive ? shipForward : windDir;
    return Vector3.Cross(Vector3.Cross(effectiveWind, shipUp), shipUp);
  }

  public static float ComputeWindSailTurnTime(Vector3 shipForward, Vector3 windDir)
  {
    return 0.5f + Vector3.Dot(shipForward, windDir) * 0.5f;
  }

  public static float ComputeSailForceEnergy(
    float sailSize,
    float windAngleFactor,
    float sailForceFactor)
  {
    return windAngleFactor * sailForceFactor * sailSize;
  }

  public static Vector3 ClampLinearVelocity(
    Vector3 currentVelocity,
    float maxLinearVelocity,
    float maxYLinearVelocity,
    bool isFlying,
    bool isAnchored)
  {
    if (float.IsNaN(currentVelocity.x) || float.IsInfinity(currentVelocity.x) ||
        float.IsNaN(currentVelocity.y) || float.IsInfinity(currentVelocity.y) ||
        float.IsNaN(currentVelocity.z) || float.IsInfinity(currentVelocity.z))
    {
      return Vector3.zero;
    }

    var clamped = currentVelocity;
    var maxSpeed = Mathf.Max(0f, maxLinearVelocity);
    if (clamped.sqrMagnitude > maxSpeed * maxSpeed)
    {
      clamped = clamped.normalized * maxSpeed;
    }

    if (!isFlying)
    {
      var dynamicYLinearVelocity = Mathf.Max(0f,
        isAnchored ? maxYLinearVelocity * 0.1f : maxYLinearVelocity);
      if (Mathf.Abs(clamped.y) > dynamicYLinearVelocity)
      {
        clamped.y = Mathf.Sign(clamped.y) * dynamicYLinearVelocity;
      }
    }

    return clamped;
  }
}
