using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehicleMovementControllerCoverageTests
{
  [Test]
  public void GetShipForcePoints_AndClosestOnBounds_ReturnsSymmetricPointsAroundFloatCollider()
  {
    var rig = CreateVehicleRig();
    rig.FloatCollider.transform.position = new Vector3(10f, 2f, 20f);
    _boxSizes[rig.FloatCollider] = new Vector3(6f, 2f, 10f);

    var (fwd, back, right, left) = rig.Movement.GetShipForcePoints();
    Assert.That(fwd.z, Is.EqualTo(25f).Within(0.01f));
    Assert.That(back.z, Is.EqualTo(15f).Within(0.01f));
    Assert.That(right.x, Is.EqualTo(13f).Within(0.01f));
    Assert.That(left.x, Is.EqualTo(7f).Within(0.01f));

    var (cf, cb, cr, cl) = rig.Movement.GetShipForcePointsFromClosestOnBounds();
    Assert.That(cf.z, Is.GreaterThanOrEqualTo(cb.z));
    Assert.That(cr.x, Is.GreaterThanOrEqualTo(cl.x));

    // Null FloatCollider returns all zeros
    rig.Manager.FloatCollider = null;
    Assert.That(rig.Movement.GetShipForcePoints(), Is.EqualTo((Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero)));
    Assert.That(rig.Movement.GetShipForcePointsFromClosestOnBounds(), Is.EqualTo((Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero)));
  }

  [Test]
  public void GetShipFloatationObj_ComputesDepthBuoyancyAndInvalidWaterLevel()
  {
    var rig = CreateVehicleRig();
    _fakeWaterLevel = 30f;
    _fakeGroundHeight = 10f;
    rig.FloatCollider.transform.position = new Vector3(0f, 29f, 0f);
    _boxSizes[rig.FloatCollider] = new Vector3(6f, 2f, 10f); // min.y = 28

    var sf = rig.Movement.GetShipFloatationObj();
    Assert.That(sf.IsInvalid, Is.False);
    Assert.That(sf.IsAboveBuoyantLevel, Is.False);
    Assert.That(sf.CurrentDepth, Is.EqualTo(2f).Within(0.01f));
    Assert.That(sf.AverageWaterHeight, Is.EqualTo(30f).Within(0.01f));
    Assert.That(sf.AverageGroundLevel, Is.EqualTo(10f).Within(0.01f));
    Assert.That(sf.BuoyancySpeedMultiplier, Is.GreaterThan(0f));

    // ShipFloatationObj property caches result
    Assert.That(rig.Movement.GetShipFloatation(), Is.Null);
    var cached = rig.Movement.ShipFloatationObj;
    Assert.That(cached.AverageWaterHeight, Is.EqualTo(30f).Within(0.01f));
    Assert.That(rig.Movement.GetShipFloatation(), Is.Not.Null);

    // Invalid water level (< -10000) sets IsInvalid and BuoyancySpeedMultiplier = 0
    _fakeWaterLevel = -20000f;
    var invalidSf = rig.Movement.GetShipFloatationObj();
    Assert.That(invalidSf.IsInvalid, Is.True);
    Assert.That(invalidSf.IsAboveBuoyantLevel, Is.True);
    Assert.That(invalidSf.BuoyancySpeedMultiplier, Is.EqualTo(0f));

    // Missing FloatCollider returns default struct
    rig.Manager.FloatCollider = null;
    Assert.That(rig.Movement.GetShipFloatationObj().AverageWaterHeight, Is.EqualTo(0f));
  }

  [Test]
  public void UpdateWaterForce_AndApplyRightingForce_AppliesBuoyancySidewaysAndRightingTorque()
  {
    var rig = CreateVehicleRig();
    var p = CreateTestPlayer(1, onboard: true);
    rig.Onboard.m_localPlayers.Add(p);

    var sf = new ShipFloatation
    {
      IsAboveBuoyantLevel = false,
      CurrentDepth = 3f,
      ShipForward = new Vector3(0f, 28f, 5f),
      ShipBack = new Vector3(0f, 28f, -5f),
      ShipLeft = new Vector3(-3f, 28f, 0f),
      ShipRight = new Vector3(3f, 28f, 0f),
      WaterLevelForward = 30f,
      WaterLevelBack = 29f,
      WaterLevelLeft = 31f,
      WaterLevelRight = 28f,
      BuoyancySpeedMultiplier = 1f
    };

    // Tilted body > 15 degrees so righting strength doubles
    rig.Body.rotation = Quaternion.Euler(25f, 0f, 0f);
    _appliedForces.Clear();
    _appliedTorques.Clear();

    rig.Movement.UpdateWaterForce(sf);

    // 1 central buoyancy + 4 directional forces
    Assert.That(_appliedForces.Count, Is.EqualTo(5));
    Assert.That(_appliedForces[0].force.y, Is.GreaterThan(0f));
    Assert.That(_appliedTorques.Count, Is.EqualTo(1));
    Assert.That(_appliedTorques[0].torque.y, Is.EqualTo(0f));

    // Above buoyant level early exits
    _appliedForces.Clear();
    sf.IsAboveBuoyantLevel = true;
    rig.Movement.UpdateWaterForce(sf);
    Assert.That(_appliedForces, Is.Empty);

    // CanRunSidewaysWaterForceUpdate = false skips 4 corner forces
    sf.IsAboveBuoyantLevel = false;
    VehicleMovementController.CanRunSidewaysWaterForceUpdate = false;
    rig.Movement.UpdateWaterForce(sf);
    Assert.That(_appliedForces.Count, Is.EqualTo(1));
    VehicleMovementController.CanRunSidewaysWaterForceUpdate = true;
  }

  [Test]
  public void UpdateShipFloatation_HandlesSwayToggle_Submerged_Anchored_AndSailForce()
  {
    var rig = CreateVehicleRig();
    var p = CreateTestPlayer(1, onboard: true);
    rig.Onboard.m_localPlayers.Add(p);
    var sf = new ShipFloatation
    {
      IsAboveBuoyantLevel = false,
      CurrentDepth = 2f,
      BuoyancySpeedMultiplier = 1f
    };

    // Normal sea mode with sway disabled freezes XZ
    rig.Movement.HasOceanSwayDisabled = true;
    rig.Body.rotation = Quaternion.Euler(10f, 45f, 5f);
    rig.Movement.UpdateShipFloatation(sf);
    Assert.That(GetExtraBody(rig.Body).Constraints, Is.EqualTo(VehicleMovementController.FreezeBothXZ));
    Assert.That(rig.Movement.GetCachedVehiclePhysicsState(), Is.EqualTo(VehicleMovementController.VehiclePhysicsState.Sea));

    // Re-enabling sway releases FreezeBothXZ
    rig.Movement.HasOceanSwayDisabled = false;
    rig.Movement.UpdateShipFloatation(sf);
    Assert.That(GetExtraBody(rig.Body).Constraints, Is.EqualTo(RigidbodyConstraints.None));

    // Submerged state when ballast enabled and onboard collider below water level
    WaterConfig.WaterBallastEnabled.Value = true;
    rig.OnboardCollider.transform.position = new Vector3(0f, 10f, 0f);
    _boxSizes[rig.OnboardCollider] = new Vector3(6f, 4f, 10f); // max.y = 14 < waterLevel 30
    Assert.That(rig.Movement.IsSubmerged(), Is.True);
    rig.Movement.UpdateShipFloatation(sf);
    Assert.That(rig.Movement.GetCachedVehiclePhysicsState(), Is.EqualTo(VehicleMovementController.VehiclePhysicsState.Submerged));

    // Anchored stops sail force and damps velocity
    rig.Movement.vehicleAnchorState = AnchorState.Anchored;
    rig.Body.linearVelocity = new Vector3(10f, 0f, 0f);
    rig.Movement.UpdateShipFloatation(sf);
    Assert.That(rig.Body.linearVelocity.magnitude, Is.LessThan(10f));
  }

  [Test]
  public void FlyingMechanics_IsFlying_UpdateFlyingVehicle_BalancingForce_AndFreezeRotation()
  {
    var rig = CreateVehicleRig();
    var p = CreateTestPlayer(1, onboard: true);
    rig.Onboard.m_localPlayers.Add(p);

    // Flight disabled -> IsFlying is false
    PropulsionConfig.AllowFlight.Value = false;
    Assert.That(rig.Movement.IsFlying(), Is.False);

    // Flight enabled + TargetHeight above waterLevel -> IsFlying true
    PropulsionConfig.AllowFlight.Value = true;
    rig.Movement.RPC_TargetHeight(0L, 100f);
    rig.Movement.lastFlyingDt = 0f;
    Assert.That(rig.Movement.IsFlying(), Is.True);
    Assert.That(rig.Movement.GetFlyingTargetHeight(), Is.EqualTo(100f));

    // Cached flying value returned while lastFlyingDt in (0, 2)
    Assert.That(rig.Movement.IsFlying(), Is.True);

    // UpdateFlyingVehicle wakes body, applies balancing force and sail force
    rig.ShipDirection.position = new Vector3(0f, 90f, 0f);
    rig.Body.linearVelocity = Vector3.zero;
    rig.Body.rotation = Quaternion.Euler(15f, 90f, 10f);
    _appliedForces.Clear();

    rig.Movement.UpdateFlyingVehicle();

    Assert.That(GetExtraBody(rig.Body).WakeUpCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(GetExtraBody(rig.Body).Constraints, Is.EqualTo(VehicleMovementController.FreezeBothXZ));
    Assert.That(rig.Body.linearVelocity.y, Is.GreaterThan(0f));
    Assert.That(_appliedForces.Count, Is.GreaterThanOrEqualTo(1));
    Assert.That(rig.Movement.GetCachedVehiclePhysicsState(), Is.EqualTo(VehicleMovementController.VehiclePhysicsState.Air));

    // Anchored while flying returns early before WakeUp
    var prevWake = GetExtraBody(rig.Body).WakeUpCalls;
    rig.Movement.vehicleAnchorState = AnchorState.Anchored;
    rig.Movement.UpdateFlyingVehicle();
    Assert.That(GetExtraBody(rig.Body).WakeUpCalls, Is.EqualTo(prevWake));
  }

  [Test]
  public void UpdateVehicleStats_AllStates_CenterOfMass_Throttle_AndVelocityClamp()
  {
    var rig = CreateVehicleRig();

    // UpdateCenterOfMass with non-zero offset and small bounds (< 4f -> uses 4f)
    PhysicsConfig.VehicleCenterOfMassOffset.Value = 0.5f;
    rig.Movement.UpdateVehicleStats(VehicleMovementController.VehiclePhysicsState.Land, forceUpdate: true);
    Assert.That(rig.Body.drag, Is.EqualTo(PhysicsConfig.landDrag.Value));
    Assert.That(rig.Body.angularDrag, Is.EqualTo(PhysicsConfig.landAngularDrag.Value));
    Assert.That(GetExtraBody(rig.Body).AutomaticCenterOfMass, Is.False);
    Assert.That(GetExtraBody(rig.Body).CenterOfMass.y, Is.LessThan(0f));

    // Debounce: calling without forceUpdate initializes timer, next call within 30s early returns
    rig.Movement.UpdateVehicleStats(VehicleMovementController.VehiclePhysicsState.Land, forceUpdate: false);
    var prevResetCalls = GetExtraBody(rig.Body).ResetCenterOfMassCalls;
    rig.Movement.UpdateVehicleStats(VehicleMovementController.VehiclePhysicsState.Land, forceUpdate: false);
    Assert.That(GetExtraBody(rig.Body).ResetCenterOfMassCalls, Is.EqualTo(prevResetCalls));

    // Other physics states
    rig.Movement.UpdateVehicleStats(VehicleMovementController.VehiclePhysicsState.Air, forceUpdate: true);
    Assert.That(rig.Movement.m_damping, Is.EqualTo(PhysicsConfig.flightDamping.Value));

    rig.Movement.UpdateVehicleStats(VehicleMovementController.VehiclePhysicsState.Sea, forceUpdate: true);
    Assert.That(rig.Movement.m_damping, Is.EqualTo(PhysicsConfig.waterDamping.Value));

    rig.Movement.UpdateVehicleStats(VehicleMovementController.VehiclePhysicsState.Submerged, forceUpdate: true);
    Assert.That(rig.Movement.m_damping, Is.EqualTo(PhysicsConfig.submersibleDamping.Value));

    // Invalid enum throws
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      rig.Movement.UpdateVehicleStats((VehicleMovementController.VehiclePhysicsState)99, forceUpdate: true));

    // UpdateVehicleSpeedThrottle & ClampVehicleAcceleration
    PhysicsConfig.MaxLinearVelocity.Value = 20f;
    PhysicsConfig.MaxLinearYVelocity.Value = 5f;
    rig.Movement.UpdateVehicleSpeedThrottle();
    Assert.That(rig.Body.maxLinearVelocity, Is.EqualTo(20f));
    Assert.That(rig.Body.maxDepenetrationVelocity, Is.EqualTo(2f));

    rig.Body.linearVelocity = new Vector3(100f, 50f, 0f);
    rig.Movement.ClampVehicleAcceleration();
    Assert.That(rig.Body.linearVelocity.magnitude, Is.LessThanOrEqualTo(20.01f));
    Assert.That(rig.Body.linearVelocity.y, Is.LessThanOrEqualTo(5.01f));
  }

  [Test]
  public void DirectionalForce_ForwardVelocity_Gravity_AndCreativeModeRotation()
  {
    var rig = CreateVehicleRig();

    // GetDirectionalForce across states
    rig.Movement.isBeached = true;
    Assert.That(rig.Movement.GetDirectionalForce(), Is.EqualTo(0f));
    rig.Movement.isBeached = false;

    rig.Movement.vehicleAnchorState = AnchorState.Idle;
    Assert.That(rig.Movement.GetDirectionalForce(), Is.EqualTo(rig.Movement.directionalForceUnanchored));

    rig.Movement.vehicleAnchorState = AnchorState.Anchored;
    Assert.That(rig.Movement.GetDirectionalForce(), Is.EqualTo(rig.Movement.directionalForceAnchored));

    WaterConfig.WaterBallastEnabled.Value = true;
    rig.OnboardCollider.transform.position = new Vector3(0f, 5f, 0f);
    Assert.That(rig.Movement.GetDirectionalForce(), Is.EqualTo(rig.Movement.directionalForceSubmarine));
    WaterConfig.WaterBallastEnabled.Value = false;

    // GetForwardVelocity
    rig.Body.linearVelocity = rig.ShipDirection.forward * 7.5f;
    Assert.That(rig.Movement.GetForwardVelocity(), Is.EqualTo(7.5f).Within(0.01f));

    // UpdateGravity: dedicated server
    _fakeIsDedicated = true;
    rig.Movement.UpdateGravity();
    Assert.That(rig.Body.useGravity, Is.False);
    Assert.That(rig.ZSync.m_useGravity, Is.False);
    _fakeIsDedicated = false;

    // UpdateGravity: client owner not flying -> gravity true
    rig.Movement.UpdateGravity();
    Assert.That(rig.Body.useGravity, Is.True);
    Assert.That(rig.ZSync.m_useGravity, Is.True);

    // UpdateShipCreativeModeRotation
    rig.Manager.isCreative = true;
    rig.Body.rotation = Quaternion.Euler(20f, 45f, 15f);
    rig.Movement.UpdateShipCreativeModeRotation();
    Assert.That(rig.Body.rotation.eulerAngles.x, Is.EqualTo(0f).Within(0.1f));
    Assert.That(rig.Body.rotation.eulerAngles.z, Is.EqualTo(0f).Within(0.1f));

    PatchConfig.HasGizmoModEnabled = true;
    PatchConfig.ComfyGizmoPatchCreativeHasNoRotation.Value = true;
    rig.Movement.UpdateShipCreativeModeRotation();
    Assert.That(rig.Body.rotation.eulerAngles.y, Is.EqualTo(0f).Within(0.1f));
    PatchConfig.HasGizmoModEnabled = false;
  }

  [Test]
  public void SteeringAndSailingForces_RudderRotation_TurnStability_RudderLinear_SailAndWind()
  {
    var rig = CreateVehicleRig();
    var p = CreateTestPlayer(1, onboard: true);
    rig.Onboard.m_localPlayers.Add(p);

    // Speed Full + rudder right + forward velocity
    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Full);
    rig.Movement.m_rudderValue = 0.8f;
    rig.Body.linearVelocity = new Vector3(3f, 0f, 6f);
    rig.Body.angularVelocity = Vector3.zero;
    _appliedForces.Clear();
    _appliedTorques.Clear();

    // ApplyRudderRotationForce applies yaw torque
    InvokePrivate(rig.Movement, "ApplyRudderRotationForce");
    Assert.That(_appliedTorques.Count, Is.EqualTo(1));
    Assert.That(_appliedTorques[0].torque.y, Is.GreaterThan(0f));

    // ApplyTurnStability bleeds lateral velocity and aligns heading
    var velBefore = rig.Body.linearVelocity;
    InvokePrivate(rig.Movement, "ApplyTurnStability");
    Assert.That(Mathf.Abs(rig.Body.linearVelocity.x), Is.LessThan(Mathf.Abs(velBefore.x)));

    // ApplyRudderLinearForce for Full, Half, Slow, Back, Stop
    SetPrivateField(rig.Movement, "_currentShipFloatation", new ShipFloatation
    {
      IsAboveBuoyantLevel = false,
      BuoyancySpeedMultiplier = 1f
    });

    foreach (var speed in new[] { Ship.Speed.Full, Ship.Speed.Half, Ship.Speed.Slow, Ship.Speed.Back })
    {
      rig.Movement.RPC_SpeedChange(0L, (int)speed);
      _appliedForces.Clear();
      InvokePrivate(rig.Movement, "ApplyRudderLinearForce");
      Assert.That(_appliedForces.Count, Is.EqualTo(1));
    }

    // Add a rudder piece so GetRudderPosition & TurnPowerWithRudder branches execute
    var rudderGo = new GameObject("RudderPiece");
    rudderGo.transform.position = new Vector3(0f, 1f, -4f);
    var rudderComp = (RudderComponent)FormatterServices.GetUninitializedObject(typeof(RudderComponent));
    _unity.Registry.RegisterComponent(rudderGo, rudderComp);
    rig.Pieces.m_rudderPieces.Add(rudderComp);
    Assert.That(rig.Movement.GetRudderPosition(), Is.EqualTo(rudderGo.transform.position));
    InvokePrivate(rig.Movement, "ApplyRudderLinearForce");

    // ApplyAnchorAngularBrake reduces angular velocity
    rig.Body.angularVelocity = new Vector3(5f, 5f, 5f);
    InvokePrivate(rig.Movement, "ApplyAnchorAngularBrake");
    Assert.That(rig.Body.angularVelocity.x, Is.LessThan(5f));
    Assert.That(rig.Body.angularVelocity.y, Is.LessThan(5f));

    // Wind & Sail helpers
    _fakeWindDir = Vector3.right;
    _fakeWindIntensity = 0.8f;
    var crossWind = VehicleMovementController.GetCrossWindDirForShip(rig.Movement);
    Assert.That(crossWind.sqrMagnitude, Is.GreaterThan(0f));
    var turnTime = VehicleMovementController.GetWindSailTurnTime(crossWind, rig.Movement);
    Assert.That(turnTime, Is.GreaterThanOrEqualTo(0f));
    var windAngle = rig.Movement.GetWindAngle();
    Assert.That(float.IsNaN(windAngle), Is.False);
    var windFactor = ((IValheimShip)rig.Movement).GetWindAngleFactor();
    Assert.That(windFactor, Is.GreaterThan(0f));

    // Moder wind power active
    _sailingPowerPlayers.Add(p);
    SetPrivateField(rig.Movement, "lastUpdateWindControlStatus", 5f);
    Assert.That(rig.Movement.IsWindControllActive(), Is.True);
    Assert.That(((IValheimShip)rig.Movement).GetWindAngleFactor(), Is.EqualTo(1f));
    _sailingPowerPlayers.Remove(p);
    SetPrivateField(rig.Movement, "lastUpdateWindControlStatus", 5f);
    Assert.That(rig.Movement.IsWindControllActive(), Is.False);

    // GetSailForceEnergy
    var energy = (float)InvokePrivate(rig.Movement, "GetSailForceEnergy", 10f, 0.8f)!;
    Assert.That(energy, Is.GreaterThan(0f));
  }

  [Test]
  public void UpdateSail_UpdateSailSize_UpdateRudder_SyncRotationItems_AndShipDirection()
  {
    var rig = CreateVehicleRig();

    // UpdateSailSize & UpdateSail for all speeds
    foreach (var speed in new[] { Ship.Speed.Full, Ship.Speed.Half, Ship.Speed.Slow, Ship.Speed.Back, Ship.Speed.Stop })
    {
      rig.Movement.RPC_SpeedChange(0L, (int)speed);
      rig.Movement.UpdateSail(0.2f);
      Assert.That(rig.Movement.IsSailUp(), Is.EqualTo(speed is Ship.Speed.Half or Ship.Speed.Full));
    }

    // UpdateRudder for Slow and Back with controlling player
    rig.Movement.m_rudderValue = 0.5f;
    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Slow);
    rig.Movement.UpdateRudder(0.1f, true);
    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Back);
    rig.Movement.UpdateRudder(0.1f, true);

    // SyncVehicleRotationDependentItems with mast, rudder, steering wheel
    var mastGo = new GameObject("Mast");
    var mast = (MastComponent)FormatterServices.GetUninitializedObject(typeof(MastComponent));
    _unity.Registry.RegisterComponent(mastGo, mast);
    mast.m_allowSailRotation = true;
    mast.m_rotationTransform = mastGo.transform;
    rig.Pieces.m_mastPieces.Add(mast);

    var rudderGo = new GameObject("RudderComp");
    var rudderComp = (RudderComponent)FormatterServices.GetUninitializedObject(typeof(RudderComponent));
    _unity.Registry.RegisterComponent(rudderGo, rudderComp);
    rudderComp.PivotPoint = rudderGo.transform;
    rig.Pieces.m_rudderPieces.Add(rudderComp);

    var wheelGo = new GameObject("Wheel");
    var wheel = (SteeringWheelComponent)FormatterServices.GetUninitializedObject(typeof(SteeringWheelComponent));
    _unity.Registry.RegisterComponent(wheelGo, wheel);
    wheel.wheelTransform = wheelGo.transform;
    wheel.m_wheelRotationFactor = 2f;
    rig.Pieces._steeringWheelPiece = wheel;

    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Full);
    InvokePrivate(rig.Movement, "SyncVehicleRotationDependentItems");

    // UpdateShipDirection & GetShipYawAngle
    rig.Movement.UpdateShipDirection(Quaternion.Euler(0f, 90f, 0f));
    Assert.That(rig.ShipDirection.localRotation.eulerAngles.y, Is.EqualTo(90f).Within(0.1f));

    Assert.That(rig.Movement.GetShipYawAngle(), Is.EqualTo(0f));
    var camGo = new GameObject("MainCam");
    _fakeMainCamera = (Camera)FormatterServices.GetUninitializedObject(typeof(Camera));
    _unity.Registry.RegisterComponent(camGo, _fakeMainCamera);
    Assert.That(float.IsNaN(rig.Movement.GetShipYawAngle()), Is.False);
  }

  [Test]
  public void GeometryHelpers_GetFloatSize_UpdateYPosition_UpdateColliderPositions_AndExtremePoints()
  {
    var rig = CreateVehicleRig();

    // UpdateYPosition
    var t = new GameObject("YTest").transform;
    t.localPosition = new Vector3(1f, 2f, 3f);
    VehicleMovementController.UpdateYPosition(t, 9f);
    Assert.That(t.localPosition, Is.EqualTo(new Vector3(1f, 9f, 3f)));

    // GetFloatSizeFromDirection
#if DEBUG
    rig.Movement.floatSizeOverride = 12f;
    Assert.That(rig.Movement.GetFloatSizeFromDirection(Vector3.right), Is.EqualTo(12f));
    rig.Movement.floatSizeOverride = 0f;
#endif
    Assert.That(rig.Movement.GetFloatSizeFromDirection(Vector3.right), Is.GreaterThanOrEqualTo(0f));
    Assert.That(rig.Movement.GetFloatSizeFromDirection(Vector3.forward), Is.GreaterThanOrEqualTo(0f));

    // UpdateColliderPositions pushes vehicle up when ground is above hull center
    WaterConfig.WaterBallastEnabled.Value = true;
    _fakeGroundHeight = 50f;
    SetPrivateField(rig.Movement, "_lastHighestGroundPoint", 50f);
    rig.Pieces.transform.position = new Vector3(0f, 10f, 0f);
    InvokePrivate(rig.Movement, "UpdateColliderPositions");
    Assert.That(rig.RootGo.transform.position.y, Is.GreaterThan(0f));

    // GetExtremePointsRelativeToDirection classifies all 4 quadrants
    var mesh = (Mesh)FormatterServices.GetUninitializedObject(typeof(Mesh));
    _fakeMeshVertices = new[]
    {
      new Vector3(-5f, 0f, 5f),
      new Vector3(5f, 0f, 5f),
      new Vector3(-5f, 0f, -5f),
      new Vector3(5f, 0f, -5f)
    };
    var pts = VehicleMovementController.GetExtremePointsRelativeToDirection(mesh, Vector3.forward, rig.RootGo.transform);
    Assert.That(pts["ForwardLeft"].x, Is.LessThan(0f));
    Assert.That(pts["ForwardRight"].x, Is.GreaterThan(0f));
    Assert.That(pts["BackwardLeft"].z, Is.LessThan(0f));
    Assert.That(pts["BackwardRight"].z, Is.LessThan(0f));
  }
}
