using PowerSystem.Config;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehicleMovementControllerCoverageTests
{
  [Test]
  public void SpeedAndControls_ForwardBackwardStop_ApplyControls_AndUpdateControls()
  {
    var rig = CreateVehicleRig();
    var ram = rig.DamageCollidersGo.AddComponent<VehicleRamAoe>();
    rig.Movement.vehicleRam = ram;

    // Speed progression: Stop -> Slow -> Half -> Full -> Full
    rig.Movement.Forward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Slow));
    rig.Movement.Forward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Half));
    rig.Movement.Forward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Full));
    Assert.That(ram.CanDamage, Is.True);
    rig.Movement.Forward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Full));

    // Backward progression: Full -> Half -> Slow -> Stop -> Back -> Back
    rig.Movement.Backward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Half));
    rig.Movement.Backward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Slow));
    rig.Movement.Backward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));
    rig.Movement.Backward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Back));
    rig.Movement.Backward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Back));
    rig.Movement.Forward();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));

    // Stop
    rig.Movement.Forward();
    rig.Movement.Stop();
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));

    // ApplyControlls / ApplyControls with rudder & deadzone
    rig.Movement.m_sendRudderTime = -1f;
    rig.Movement.ApplyControlls(new Vector3(1f, 0f, 1f));
    Assert.That(rig.Movement.GetRudder(), Is.GreaterThan(0f));
    Assert.That(rig.Movement.m_forwardPressed, Is.True);
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(c => c.Item2 == "RPC_Rudder"));

    // Within wheel deadzone zeros rudder
    rig.Movement.m_rudderValue = 0.01f;
    Assert.That(rig.Movement.IsWithinWheelDeadZone(), Is.True);
    rig.Movement.m_sendRudderTime = -1f;
    rig.Movement.ApplyControls(new Vector3(0f, 0f, -1f));
    Assert.That(rig.Movement.GetRudderValue(), Is.EqualTo(0f));
    Assert.That(rig.Movement.m_backwardPressed, Is.True);

    // UpdateControlls / UpdateControls as owner writes ZDO
    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Half);
    rig.Movement.RPC_Rudder(0L, 0.4f);
    rig.Movement.UpdateControlls(0.02f);
    Assert.That(rig.Zdo.GetInt(ZDOVars.s_forward), Is.EqualTo((int)Ship.Speed.Half));
    Assert.That(rig.Zdo.GetFloat(ZDOVars.s_rudder), Is.EqualTo(0.4f).Within(0.001f));

    // UpdateControls as non-owner reads ZDO and updates ram owner
    var p1 = CreateTestPlayer(1, ownerUid: 200L, onboard: true);
    rig.Onboard.m_localPlayers.Add(p1);
    rig.Zdo.SetOwner(200L);
    ZDOExtraData.Set(rig.Zdo.m_uid, ZDOVars.s_forward, (int)Ship.Speed.Full);
    ZDOExtraData.Set(rig.Zdo.m_uid, ZDOVars.s_rudder, -0.3f);
    rig.Movement.m_sendRudderTime = -2f;
    rig.Movement.UpdateControls(0.02f);
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Full));
    Assert.That(rig.Movement.GetRudderValue(), Is.EqualTo(-0.3f).Within(0.001f));
    Assert.That(ram.m_owner, Is.EqualTo(p1));

    // UpdateShipWheelTurningSpeed for all speeds
    foreach (var s in new[] { Ship.Speed.Stop, Ship.Speed.Back, Ship.Speed.Slow, Ship.Speed.Half, Ship.Speed.Full })
    {
      rig.Movement.RPC_SpeedChange(0L, (int)s);
      rig.Movement.UpdateShipWheelTurningSpeed();
      Assert.That(rig.Movement.m_rudderSpeed, Is.GreaterThanOrEqualTo(1f));
    }

    // UpdateShipSpeed: uncontrolled rowing stops; anchored zeroes speed & rudder
    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Slow);
    rig.Movement.UpdateShipSpeed(hasControllingPlayer: false);
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));

    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Full);
    rig.Movement.m_rudderValue = 0.5f;
    rig.Movement.vehicleAnchorState = AnchorState.Anchored;
    rig.Movement.UpdateShipSpeed(hasControllingPlayer: true);
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));
    Assert.That(rig.Movement.GetRudderValue(), Is.EqualTo(0f));

    // RPC_SpeedChange lifts anchor when configured
    PropulsionConfig.ShouldLiftAnchorOnSpeedChange.Value = true;
    rig.Zdo.SetOwner(_fakeSessionId);
    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Slow);
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Reeling));
  }

  [Test]
  public void AnchorAndOceanSway_Capabilities_Toggle_DelayedAnchor_SyncAnchor_AndRpc()
  {
    var rig = CreateVehicleRig();

    // UpdateAnchorCapabilities: false without anchor pieces, true with anchor piece
    rig.Movement.UpdateAnchorCapabilities();
    Assert.That(rig.Movement.CanAnchor, Is.False);

    rig.Pieces.m_anchorPieces.Add(rig.NView);
    rig.Movement.UpdateAnchorCapabilities();
    Assert.That(rig.Movement.CanAnchor, Is.True);

    // ToggleAnchor on water ship -> Lowering -> Reeling
    rig.Movement.ToggleAnchor();
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Lowering));
    Assert.That(VehicleMovementController.GetIsAnchoredSafe(null), Is.False);

    rig.Movement.RPC_SetAnchor(0L, (int)AnchorState.Anchored);
    Assert.That(VehicleMovementController.GetIsAnchoredSafe(rig.Manager), Is.True);

    rig.Movement.ToggleAnchor();
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Reeling));

    // RPC_SetAnchor
    rig.Movement.RPC_SetAnchor(0L, (int)AnchorState.Anchored);
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Anchored));

    // SendDelayedAnchor immediate vs delayed
    VehicleGuiMenuConfig.HasAutoAnchorDelay.Value = false;
    rig.Movement.vehicleAnchorState = AnchorState.Recovered;
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleAnchorState), (int)AnchorState.Recovered);
    rig.Movement.SendDelayedAnchor();
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Anchored));

    VehicleGuiMenuConfig.HasAutoAnchorDelay.Value = true;
    rig.Movement.SendDelayedAnchor();
    Assert.That(_invokedMethods, Does.Contain("DelayedAnchor"));

    // DelayedAnchor anchors when no players onboard
    rig.Movement.vehicleAnchorState = AnchorState.Recovered;
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleAnchorState), (int)AnchorState.Recovered);
    rig.Movement.DelayedAnchor();
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Anchored));

    // SyncAnchor reads ZDO state when players are onboard
    var p1 = CreateTestPlayer(1, onboard: true);
    rig.Onboard.m_localPlayers.Add(p1);
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleAnchorState), (int)AnchorState.Recovered);
    InvokePrivate(rig.Movement, "SyncAnchor");
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Recovered));

    // OceanSway RPC & sync
    rig.Movement.SendToggleOceanSway();
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(c => c.Item2 == "RPC_SetOceanSway"));
    rig.Movement.RPC_SetOceanSway(0L, true);
    Assert.That(rig.Movement.HasOceanSwayDisabled, Is.True);
  }

  [Test]
  public void VerticalFlightAndBallast_AscendDescend_AutoClimb_Hotkeys_AndSurfaceOffsets()
  {
    var rig = CreateVehicleRig();
    var p = CreateTestPlayer(1, onboard: true, attached: true, attachedToShip: true);
    SetPrivateField(p, "m_attachPoint", rig.RootGo.transform);
    var wheelGo = new GameObject("Wheel");
    var wheel = (SteeringWheelComponent)FormatterServices.GetUninitializedObject(typeof(SteeringWheelComponent));
    _unity.Registry.RegisterComponent(wheelGo, wheel);
    rig.Pieces._steeringWheelPiece = wheel;
    SetPrivateField(p, "m_doodadController", wheel);
    Player.m_localPlayer = p;

    Assert.That(VehicleMovementController.ShouldHandleControls(), Is.True);

    // Ballast & Flight disabled -> Ascend/Descend target 0
    PropulsionConfig.AllowFlight.Value = false;
    WaterConfig.WaterBallastEnabled.Value = false;
    Assert.That(VehicleMovementController.IsBallastAndFlightDisabled, Is.True);
    Assert.That(rig.Movement.GetSurfaceOffsetWaterVehicleOnly(), Is.EqualTo(0f));
    rig.Movement.Ascend();
    rig.Movement.Descend();
    Assert.That(rig.Movement.TargetHeight, Is.EqualTo(0f));

    // Ballast enabled -> extents and weight surface offsets
    WaterConfig.WaterBallastEnabled.Value = true;
    Assert.That(rig.Movement.GetSurfaceOffsetWaterVehicleOnly(), Is.GreaterThan(0f));
    WaterConfig.EXPERIMENTAL_AboveSurfaceBallastUsesShipMass.Value = true;
    Assert.That(float.IsNaN(rig.Movement.GetSurfaceOffsetWaterVehicleOnly()), Is.False);
    WaterConfig.EXPERIMENTAL_AboveSurfaceBallastUsesShipMass.Value = false;

    // Flight enabled -> Ascend increases TargetHeight, Descend decreases TargetHeight
    PropulsionConfig.AllowFlight.Value = true;
    PropulsionConfig.FlightVerticalToggle.Value = true;
    rig.Movement.RPC_TargetHeight(0L, 50f);
    rig.Movement.lastFlyingDt = 0f;
    Assert.That(rig.Movement.IsFlying(), Is.True);
    Assert.That(rig.Movement.CanDescend, Is.True);

    var beforeAscend = rig.Movement.TargetHeight;
    _buttonsHeld.Add("Jump");
    rig.Movement.OnFlightControls();
    Assert.That(rig.Movement.TargetHeight, Is.GreaterThan(beforeAscend));
    _buttonsHeld.Clear();

    // AutoVerticalFlightUpdate runs AutoAscendUpdate when _isAscending and not toggled
    SetPrivateField(rig.Movement, "_isAscendToggled", false);
    SetPrivateField(rig.Movement, "_isAscending", true);
    rig.Movement.AutoVerticalFlightUpdate();

    // Descend key
    _buttonsHeld.Add("Crouch");
    rig.Movement.OnFlightControls();
    _buttonsHeld.Clear();

    // Both Jump + Crouch clears auto climb state
    _buttonsHeld.Add("Jump");
    _buttonsHeld.Add("Crouch");
    rig.Movement.OnFlightControls();
    _buttonsHeld.Clear();

    // Update() water vehicle path with anchor key press (while flying, ToggleAnchor sets Anchored directly)
    rig.Movement.CanAnchor = true;
    _buttonsDown.Add("Run");
    InvokePrivate(rig.Movement, "Update");
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Anchored));
    _buttonsDown.Clear();
    _buttonsUp.Add("Run");
    InvokePrivate(rig.Movement, "Update");
    _buttonsUp.Clear();

    // Anchor key helpers
    Assert.That(VehicleMovementController.GetAnchorKeyUp(), Is.False);
    Assert.That(VehicleMovementController.GetAnchorKeyDown(), Is.False);
#if DEBUG
    Assert.That(VehicleMovementController.GetCustomAnchorKeyDown(), Is.False);
#endif

    // OnFlightChangePolling when disabled resets TargetHeight
    PropulsionConfig.AllowFlight.Value = false;
    WaterConfig.WaterBallastEnabled.Value = false;
    rig.Movement.OnFlightChangePolling();
    Assert.That(rig.Movement.TargetHeight, Is.EqualTo(0f));
  }

  [Test]
  public void LandVehicle_SpeedInputs_PowerConsumption_DrivingHud_AndHeightCorrection()
  {
    var rig = CreateVehicleRig(isLandVehicle: true);
    var landCtrl = (VehicleLandMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleLandMovementController));
    _unity.Registry.RegisterComponent(rig.RootGo, landCtrl);
    rig.Movement.LandMovementController = landCtrl;

    // Speed input & acceleration type mapping
    foreach (var speed in new[] { Ship.Speed.Stop, Ship.Speed.Back, Ship.Speed.Slow, Ship.Speed.Half, Ship.Speed.Full })
    {
      rig.Movement.RPC_SpeedChange(0L, (int)speed);
      var input = rig.Movement.GetLandVehicleSpeedInput();
      var accel = rig.Movement.GetLandVehicleSpeed();
      if (speed == Ship.Speed.Back) Assert.That(input, Is.LessThan(0f));
      else if (speed == Ship.Speed.Stop) Assert.That(input, Is.EqualTo(0f));
      else Assert.That(input, Is.GreaterThan(0f));
      Assert.That(Enum.IsDefined(typeof(VehicleLandMovementController.AccelerationType), accel), Is.True);
    }

    // Anchored returns 0
    rig.Movement.vehicleAnchorState = AnchorState.Anchored;
    Assert.That(rig.Movement.GetLandVehicleSpeedInput(), Is.EqualTo(0f));
    Assert.That(rig.Movement.GetLandVehicleSpeed(), Is.EqualTo((int)VehicleLandMovementController.AccelerationType.Stop));
    rig.Movement.vehicleAnchorState = AnchorState.Idle;

    // UpdateLandVehicleHeightIfBelowGround lifts vehicle when below ground
    _fakeGroundHeight = 20f;
    rig.OnboardCollider.transform.position = new Vector3(0f, 5f, 0f);
    rig.Movement.UpdateLandVehicleHeightIfBelowGround();
    Assert.That(_physics.GetOrCreateState(rig.Body).MovePositionCalls, Is.GreaterThanOrEqualTo(1));

    var prevPowerConfigProvider = PowerSystemConfig.GetLandVehiclePowerConfig;
    var savedProvider = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider;
    global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider = prevPowerConfigProvider;
    try
    {
      // UpdateVehicleLandSpeed with power disabled (DoNotRequirePower = true)
      PowerSystemConfig.LandVehicle_DoNotRequirePower.Value = true;
      rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Full);
      rig.RootGo.transform.position = Vector3.zero;
      rig.Movement.UpdateVehicleLandSpeed();
      rig.RootGo.transform.position = new Vector3(5f, 0f, 0f);
      rig.Movement.UpdateVehicleLandSpeed();
      Assert.That(landCtrl.inputMovement, Is.EqualTo(PropulsionConfig.VehicleLandSpeedFull.Value));

      // With power required and 0 Eitr -> zeroes inputMovement and inputTurnForce
      PowerSystemConfig.LandVehicle_DoNotRequirePower.Value = false;
      rig.Movement.UpdateVehicleLandSpeed();
      Assert.That(landCtrl.inputMovement, Is.EqualTo(0f));
      Assert.That(landCtrl.inputTurnForce, Is.EqualTo(0f));

      // Land vehicle Update() branch
      rig.Movement.CanAnchor = true;
      InvokePrivate(rig.Movement, "Update");
    }
    finally
    {
      global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.ConfigProvider = savedProvider;
    }
  }

  [Test]
  public void Hauling_SetHauling_Encumbered_StaminaAndDamage_MaxDistance_AndForceStop()
  {
    var rig = CreateVehicleRig();
    var p = CreateTestPlayer(1, onboard: false);
    var ropeGo = new GameObject("RopeAnchor");
    var rope = (RopeAnchorComponent)FormatterServices.GetUninitializedObject(typeof(RopeAnchorComponent));
    _unity.Registry.RegisterComponent(ropeGo, rope);

    rig.Movement.SetHaulingVehicle(p, rope, true);
    Assert.That(rig.Movement.isPlayerHaulingVehicle, Is.True);
    Assert.That(rig.Movement.HaulingPlayer, Is.EqualTo(p));

    // Encumbered player stops hauling
    _encumberedPlayers.Add(p);
    rig.Movement.UpdateVehicleFromHaulPosition();
    Assert.That(rig.Movement.isPlayerHaulingVehicle, Is.False);
    _encumberedPlayers.Remove(p);

    // Normal haul moves body and drains stamina when distanceMovedSinceHaulTick > 1
    rig.Movement.SetHaulingVehicle(p, rope, true);
    p.transform.position = new Vector3(15f, 0f, 0f);
    ropeGo.transform.position = new Vector3(0f, 0f, 0f);
    rig.Movement.distanceMovedSinceHaulTick = 2f;
    SetPrivateField(p, "m_stamina", 50f);
    rig.Movement.UpdateVehicleFromHaulPosition();
    Assert.That(_playerStaminaUsed, Has.Count.EqualTo(1));
    Assert.That(_physics.GetOrCreateState(rig.Body).MovePositionCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_physics.GetOrCreateState(rig.Body).MoveRotationCalls, Is.GreaterThanOrEqualTo(1));

    // Low stamina deals damage instead of snapping if health sufficient
    SetPrivateField(p, "m_stamina", 0f);
    _playerHealth[p] = 100f;
    rig.Movement.distanceMovedSinceHaulTick = 2f;
    rig.Movement.UpdateVehicleFromHaulPosition();
    Assert.That(_playerDamages, Has.Count.EqualTo(1));

    // Low health snaps hauling line
    _playerHealth[p] = 2f;
    rig.Movement.distanceMovedSinceHaulTick = 2f;
    rig.Movement.UpdateVehicleFromHaulPosition();
    Assert.That(rig.Movement.isPlayerHaulingVehicle, Is.False);

    // Exceeding maxHaulFollowDistance stops hauling
    _playerHealth[p] = 100f;
    SetPrivateField(p, "m_stamina", 100f);
    rig.Movement.SetHaulingVehicle(p, rope, true);
    p.transform.position = new Vector3(200f, 0f, 0f);
    rig.Movement.UpdateVehicleFromHaulPosition();
    Assert.That(rig.Movement.isPlayerHaulingVehicle, Is.False);

    // Null player stops hauling cleanly
    rig.Movement.isPlayerHaulingVehicle = true;
    rig.Movement.HaulingPlayer = null;
    rig.Movement.UpdateVehicleFromHaulPosition();
    Assert.That(rig.Movement.isPlayerHaulingVehicle, Is.False);
  }
}
