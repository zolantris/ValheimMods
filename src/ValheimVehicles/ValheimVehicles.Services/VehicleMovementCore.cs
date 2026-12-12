using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

/// <summary>
/// Stack-allocated input snapshot for VehicleMovementCore.StepPhysics (zero heap allocations).
/// </summary>
public struct VehiclePhysicsSnapshot
{
  public AnchorState AnchorState;
  public Ship.Speed Speed;
  public bool AllowFlight;
  public bool IsFlying;
  public bool IsWindPowerActive;
  public float OnboardMaxY;
  public float WaterLevel;
  public float TargetHeight;
  public float SurfaceOffset;
  public float FlightClimbingOffset;
  public float BallastClimbingOffset;
  public float BackSpeed;
  public float SlowSpeed;
  public float HalfSpeed;
  public float FullSpeed;
  public float MaxLinearVelocity;
  public Vector3 WindDirection;
  public Vector3 ShipForward;
  public Vector3 ShipUp;
  public float SailSize;
  public float WindAngleFactor;
  public float SailForceFactor;
}

/// <summary>
/// Stack-allocated output command from VehicleMovementCore.StepPhysics (zero heap allocations).
/// </summary>
public struct VehiclePhysicsOutput
{
  public bool IsAnchored;
  public float MaxVerticalOffset;
  public float RudderForce;
  public Vector3 CrossWindDirection;
  public float WindSailTurnTime;
  public float SailForceEnergy;
}

/// <summary>
/// Pure C# physics step core for VehicleMovementController using stack-allocated structs.
/// </summary>
public static class VehicleMovementCore
{
  public static void StepPhysics(in VehiclePhysicsSnapshot snapshot, out VehiclePhysicsOutput output)
  {
    var isAnchored = VehicleMovementPhysicsMath.IsAnchorDropped(snapshot.AnchorState);
    var maxVerticalOffset = VehicleMovementPhysicsMath.ComputeMaxVerticalOffset(
      snapshot.AllowFlight,
      snapshot.IsFlying,
      snapshot.OnboardMaxY,
      snapshot.WaterLevel,
      snapshot.TargetHeight,
      snapshot.SurfaceOffset,
      snapshot.FlightClimbingOffset,
      snapshot.BallastClimbingOffset);

    var rudderForce = isAnchored
      ? 0f
      : VehicleMovementPhysicsMath.ComputeRudderForce(
        snapshot.Speed,
        snapshot.BackSpeed,
        snapshot.SlowSpeed,
        snapshot.HalfSpeed,
        snapshot.FullSpeed,
        snapshot.MaxLinearVelocity);

    var crossWind = VehicleMovementPhysicsMath.ComputeCrossWindDirection(
      snapshot.WindDirection,
      snapshot.ShipForward,
      snapshot.ShipUp,
      snapshot.IsWindPowerActive);

    var turnTime = VehicleMovementPhysicsMath.ComputeWindSailTurnTime(
      snapshot.ShipForward,
      crossWind);

    var sailEnergy = isAnchored
      ? 0f
      : VehicleMovementPhysicsMath.ComputeSailForceEnergy(
        snapshot.SailSize,
        snapshot.WindAngleFactor,
        snapshot.SailForceFactor);

    output = new VehiclePhysicsOutput
    {
      IsAnchored = isAnchored,
      MaxVerticalOffset = maxVerticalOffset,
      RudderForce = rudderForce,
      CrossWindDirection = crossWind,
      WindSailTurnTime = turnTime,
      SailForceEnergy = sailEnergy
    };
  }

  public static float ComputeFlyingVerticalVelocity(
    float currentY,
    float targetHeight,
    float currentVy,
    float fixedDeltaTime,
    float maxClimbSpeed = 6f,
    float accel = 20f,
    float deadzone = 0.03f)
  {
    var err = targetHeight - currentY;
    var desiredVy = Mathf.Abs(err) < deadzone
      ? 0f
      : Mathf.Clamp(err, -maxClimbSpeed, maxClimbSpeed);

    return Mathf.MoveTowards(currentVy, desiredVy, accel * Mathf.Max(0f, fixedDeltaTime));
  }
}
