using System;
using System.Collections;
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
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using Zolantris.Shared;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehicleMovementControllerCoverageTests
{
  [Test]
  public void Collisions_TryAddVehicleWithinBoat_TryBail_IsSwivel_OnCollisionStay_AndOnTriggerEnter()
  {
    var waterRig = CreateVehicleRig(zdoId: 1, isLandVehicle: false);
    var landRig = CreateVehicleRig(zdoId: 2, isLandVehicle: true);

    var ram = waterRig.DamageCollidersGo.AddComponent<VehicleRamAoe>();
    ram.enabled = true;
    waterRig.Movement.vehicleRam = ram;

    // Animated object returns false from TryAddVehicleWithinBoat
    var animGo = new GameObject("animated_part");
    var animParent = new GameObject(PrefabNames.SwivelPrefabName + "_1");
    animGo.transform.SetParent(animParent.transform, false);
    var animCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(animGo, animCol);
    var animRb = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(animGo, animRb);

    var swivelCollision = CreateTestCollision(animGo.transform, animCol, animRb);
    Assert.That(waterRig.Movement.TryAddVehicleWithinBoat(swivelCollision), Is.False);
    Assert.That(waterRig.Movement.IsSwivelCollision(swivelCollision), Is.True);

    // OnCollisionEnter bails on terrain layer
    var terrainGo = new GameObject("Terrain");
    terrainGo.layer = LayerHelpers.TerrainLayer;
    var terrainCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(terrainGo, terrainCol);
    InvokePrivate(waterRig.Movement, "OnCollisionEnter", CreateTestCollision(terrainGo.transform, terrainCol));
    InvokePrivate(waterRig.Movement, "OnTriggerEnter", terrainCol);

    // TryBailOnCollisionOfDifferentVehicleType: same manager -> true; different vehicle type -> true; non-pieces -> false
    var ownPiecesCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(waterRig.Pieces.gameObject, ownPiecesCol);
    Assert.That(waterRig.Movement.TryBailOnCollisionOfDifferentVehicleType(
      CreateTestCollision(waterRig.Pieces.transform, ownPiecesCol)), Is.True);

    var landPiecesCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(landRig.Pieces.gameObject, landPiecesCol);
    Assert.That(waterRig.Movement.TryBailOnCollisionOfDifferentVehicleType(
      CreateTestCollision(landRig.Pieces.transform, landPiecesCol)), Is.True);

    Assert.That(waterRig.Movement.TryBailOnCollisionOfDifferentVehicleType(swivelCollision), Is.False);

    // TryAddVehicleWithinBoat with vehicle collider ignores collision
    var hullColGo = new GameObject("ValheimVehicles_ConvexHull");
    hullColGo.transform.SetParent(waterRig.RootGo.transform, false);
    var hullCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(hullColGo, hullCol);

    var landRootCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(landRig.RootGo, landRootCol);

    var piecesCollision = CreateTestCollision(
      waterRig.Pieces.transform, landRootCol, landRig.Body, (hullCol, landRootCol));
    Assert.That(waterRig.Movement.TryAddVehicleWithinBoat(piecesCollision), Is.True);
    Assert.That(_ignoredCollisions, Is.Not.Empty);

    var nestCollision = CreateTestCollision(
      landRig.RootGo.transform, landRootCol, landRig.Body, (hullCol, landRootCol));
    Assert.That(waterRig.Movement.TryAddVehicleWithinBoat(nestCollision), Is.True);

    // OnCollisionStay clamps velocity on non-kinematic body
    waterRig.Body.isKinematic = false;
    waterRig.Body.linearVelocity = new Vector3(100f, 0f, 0f);
    InvokePrivate(waterRig.Movement, "OnCollisionStay", nestCollision);
    Assert.That(waterRig.Body.linearVelocity.magnitude, Is.LessThanOrEqualTo(PhysicsConfig.MaxLinearVelocity.Value + 0.1f));
  }

  [Test]
  public void SyncToParentPosition_CoversNullLandController_NullParent_NotActivated_AndSuccess()
  {
    var parentRig = CreateVehicleRig(zdoId: 20);
    var childRig = CreateVehicleRig(zdoId: 21, isLandVehicle: true);

    // Null LandMovementController exits immediately
    DrainCoroutine(childRig.Movement.SyncToParentPosition(parentRig.Manager));

    // Attach LandMovementController
    var landCtrl = (VehicleLandMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleLandMovementController));
    _unity.Registry.RegisterComponent(childRig.RootGo, landCtrl);
    childRig.Movement.LandMovementController = landCtrl;

    // Null parent logs and exits
    DrainCoroutine(childRig.Movement.SyncToParentPosition(null!));

    // Parent ready with short delay and activated pieces -> succeeds and clears waiting flag
    VehicleMovementController.ParentSyncMinimumDelayInMs = -1f;
    childRig.RootGo.transform.position = Vector3.zero;
    parentRig.RootGo.transform.position = Vector3.zero;
    childRig.Movement.OnParentReady(parentRig.Manager);
    DrainCoroutine(childRig.Movement.SyncToParentPosition(parentRig.Manager), maxSteps: 20);
    Assert.That(childRig.Movement.isWaitingForParentVehicleToBeReady, Is.False);
    Assert.That(childRig.Movement.HasInitializedParentVehicle, Is.True);

    // Not activated -> clears VehicleParent
    typeof(BasePiecesController).GetProperty(nameof(BasePiecesController.IsInitialPieceActivationComplete), AnyMember)!
      .SetValue(childRig.Pieces, false);
    DrainCoroutine(childRig.Movement.SyncToParentPosition(parentRig.Manager), maxSteps: 20);
    Assert.That(childRig.Manager.VehicleParent, Is.Null);
    Assert.That(childRig.Movement.isWaitingForParentVehicleToBeReady, Is.False);
  }

  [Test]
  public void FlightAndHotkeys_AutoClimbEdgeCases_QueuedAnchorInput_AndTargetHeightSync()
  {
    var rig = CreateVehicleRig();
    var p = CreateTestPlayer(1, onboard: true, attached: true, attachedToShip: true);
    SetPrivateField(p, "m_attachPoint", rig.RootGo.transform);
    var wheelGo = new GameObject("Wheel");
    var wheel = (SteeringWheelComponent)FormatterServices.GetUninitializedObject(typeof(SteeringWheelComponent));
    _unity.Registry.RegisterComponent(wheelGo, wheel);
    SetPrivateField(p, "m_doodadController", wheel);
    Player.m_localPlayer = p;

    // OnControllingWithHotKeyPress without steering wheel queues anchor input, then consumes when wheel appears
    rig.Movement.CanAnchor = true;
    rig.Pieces._steeringWheelPiece = null;
    _buttonsDown.Add("Run");
    InvokePrivate(rig.Movement, "OnControllingWithHotKeyPress");
    _buttonsDown.Clear();

    rig.Pieces._steeringWheelPiece = wheel;
    InvokePrivate(rig.Movement, "OnControllingWithHotKeyPress");
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Lowering));

    // Reset anchor so flight controls run
    rig.Movement.vehicleAnchorState = AnchorState.Recovered;
    PropulsionConfig.AllowFlight.Value = true;
    PropulsionConfig.FlightVerticalToggle.Value = true;
    WaterConfig.WaterBallastEnabled.Value = false;

    // Not flying: !CanDescend && Crouch && TargetHeight != 0 -> updates TargetHeight toward 0
    rig.Movement.RPC_TargetHeight(0L, 5f);
    rig.Movement.lastFlyingDt = 0f;
    Assert.That(rig.Movement.IsFlying(), Is.False);
    _buttonsHeld.Add("Crouch");
    rig.Movement.OnFlightControls();
    _buttonsHeld.Clear();

    // AutoVerticalFlightUpdate clears auto-climb when TargetHeight == 200f or waterLevel
    rig.Movement.RPC_TargetHeight(0L, 200f);
    SetPrivateField(rig.Movement, "_isAscending", true);
    rig.Movement.AutoVerticalFlightUpdate();
    Assert.That(GetPrivateField<bool>(rig.Movement, "_isAscending"), Is.False);

    // AutoDescendUpdate runs when _isDescending and not toggled
    rig.Movement.RPC_TargetHeight(0L, 80f);
    rig.Movement.lastFlyingDt = 0f;
    SetPrivateField(rig.Movement, "_isDescending", true);
    SetPrivateField(rig.Movement, "_isDescendToggled", false);
    SetPrivateField(rig.Movement, "_isAscendToggled", false);
    rig.Movement.AutoVerticalFlightUpdate();

    // ToggleAutoAscend / ToggleAutoDescend when toggling off while already climbing
    InvokePrivate(rig.Movement, "ToggleAutoDescend");
    Assert.That(GetPrivateField<bool>(rig.Movement, "_isDescending"), Is.False);

    SetPrivateField(rig.Movement, "_isAscending", true);
    InvokePrivate(rig.Movement, "ToggleAutoAscend");
    Assert.That(GetPrivateField<bool>(rig.Movement, "_isAscending"), Is.False);

    // UpdateTargetHeight with forceUpdate and lastSyncTargetHeight > 2f broadcasts RPC_TargetHeight
    SetPrivateField(rig.Movement, "lastSyncTargetHeight", 5f);
    SetPrivateField(rig.Movement, "lastForceUpdateTimer", 0f);
    _rpcCalls.Clear();
    rig.Movement.UpdateTargetHeight(120f, forceUpdate: true);
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(c => c.Item2 == "RPC_TargetHeight"));
    Assert.That(GetPrivateField<float>(rig.Movement, "lastSyncTargetHeight"), Is.EqualTo(0f));

    // Second UpdateTargetHeight resets lastForceUpdateTimer
    rig.Movement.UpdateTargetHeight(130f, forceUpdate: false);
    Assert.That(GetPrivateField<float>(rig.Movement, "lastForceUpdateTimer"), Is.EqualTo(0f));

    // SyncTargetHeight reads ZDO value
    ZDOExtraData.Set(rig.Zdo.m_uid, VehicleZdoVars.VehicleTargetHeight, 77f);
    InvokePrivate(rig.Movement, "SyncTargetHeight");
    Assert.That(rig.Movement.TargetHeight, Is.EqualTo(77f).Within(0.01f));

#if DEBUG
    // GetCustomAnchorKeyDown with configured shortcut
    InputsConfig.AnchorKeyboardShortcut.Value = KeyboardShortcut.Deserialize("K");
    _buttonsDown.Add("K");
    Assert.That(VehicleMovementController.GetCustomAnchorKeyDown(), Is.True);
    _buttonsDown.Clear();
    InputsConfig.AnchorKeyboardShortcut.Value = KeyboardShortcut.Empty;
#endif
  }

  [Test]
  public void RpcAndControlHandoff_EdgeCases_NullNView_DelayCount_AndReleaseRoutineGuards()
  {
    var rig = CreateVehicleRig();

    // RegisterRPCListeners when m_nview == null retries up to MAX_DELAYS
    var savedNView = rig.Movement.m_nview;
    rig.Movement.m_nview = null;
    InvokePrivate(rig.Movement, "RegisterRPCListeners");
    Assert.That(_invokedMethods, Does.Contain("RegisterRPCListeners"));
    SetPrivateField(rig.Movement, "rpcRegisterDelayCount", 51);
    InvokePrivate(rig.Movement, "RegisterRPCListeners");
    rig.Movement.m_nview = savedNView;

    // UnregisterRPCListeners when not registered
    SetPrivateField(rig.Movement, "_hasRegister", false);
    InvokePrivate(rig.Movement, "UnregisterRPCListeners");

    // RPC_RequestControl as non-owner skips
    rig.Zdo.SetOwner(999L);
    _rpcCalls.Clear();
    InvokePrivate(rig.Movement, "RPC_RequestControl", 200L, 1L);
    Assert.That(_rpcCalls, Is.Empty);

    // RPC_RequestControl as owner when target player is NOT onboard still responds
    rig.Zdo.SetOwner(_fakeSessionId);
    var offboardPlayer = CreateTestPlayer(5, onboard: false);
    InvokePrivate(rig.Movement, "RPC_RequestControl", 200L, 5L);
    Assert.That(_rpcCalls, Has.Some.Matches<(long, string, object[])>(c => c.Item2 == "RPC_RequestResponse"));

    // ControlHandoffPhysicsReleaseRoutine guards:
    // 1) _controlHandoffWasKinematic == true -> stays kinematic
    SetPrivateField(rig.Movement, "_controlHandoffWasKinematic", true);
    rig.Body.isKinematic = false;
    DrainCoroutine((IEnumerator)InvokePrivate(rig.Movement, "ControlHandoffPhysicsReleaseRoutine")!);
    Assert.That(rig.Body.isKinematic, Is.True);
    SetPrivateField(rig.Movement, "_controlHandoffWasKinematic", false);

    // 2) IsDedicatedServer -> stays kinematic
    _fakeIsDedicated = true;
    rig.Body.isKinematic = false;
    DrainCoroutine((IEnumerator)InvokePrivate(rig.Movement, "ControlHandoffPhysicsReleaseRoutine")!);
    Assert.That(rig.Body.isKinematic, Is.True);
    _fakeIsDedicated = false;

    // 3) isWaitingForParentVehicleToBeReady -> stays kinematic
    rig.Movement.isWaitingForParentVehicleToBeReady = true;
    rig.Body.isKinematic = false;
    DrainCoroutine((IEnumerator)InvokePrivate(rig.Movement, "ControlHandoffPhysicsReleaseRoutine")!);
    Assert.That(rig.Body.isKinematic, Is.True);
    rig.Movement.isWaitingForParentVehicleToBeReady = false;

    // 4) non-owner -> stays kinematic
    rig.Zdo.SetOwner(999L);
    rig.Body.isKinematic = false;
    DrainCoroutine((IEnumerator)InvokePrivate(rig.Movement, "ControlHandoffPhysicsReleaseRoutine")!);
    Assert.That(rig.Body.isKinematic, Is.True);
    rig.Zdo.SetOwner(_fakeSessionId);

    // 5) null m_body exits early
    var savedBody = rig.Movement.m_body;
    rig.Movement.m_body = null!;
    DrainCoroutine((IEnumerator)InvokePrivate(rig.Movement, "ControlHandoffPhysicsReleaseRoutine")!);
    rig.Movement.m_body = savedBody;
  }

  [Test]
  public void SyncAnchor_SyncRotationItems_AndOwnerOnlyBranches()
  {
    var rig = CreateVehicleRig();

    // SyncAnchor when !CanAnchor sets Idle when init complete
    rig.Movement.CanAnchor = false;
    rig.Movement.vehicleAnchorState = AnchorState.Anchored;
    InvokePrivate(rig.Movement, "SyncAnchor");
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Idle));

    // SyncAnchor when CanAnchor && no players onboard && !HasAutoAnchorDelay -> anchors
    rig.Movement.CanAnchor = true;
    VehicleGuiMenuConfig.HasAutoAnchorDelay.Value = false;
    rig.Onboard.m_localPlayers.Clear();
    rig.Movement.vehicleAnchorState = AnchorState.Recovered;
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleAnchorState), (int)AnchorState.Recovered);
    InvokePrivate(rig.Movement, "SyncAnchor");
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Anchored));

    // SyncVehicleRotationDependentItems removes destroyed mast/rudder and handles null PivotPoint & Stop speed
    var mastGo = new GameObject("MastNoRot");
    var mast = (MastComponent)FormatterServices.GetUninitializedObject(typeof(MastComponent));
    _unity.Registry.RegisterComponent(mastGo, mast);
    mast.m_allowSailRotation = true;
    mast.m_rotationTransform = null!;
    rig.Pieces.m_mastPieces.Add(mast);

    var destroyedMastGo = new GameObject("DestroyedMast");
    var destroyedMast = (MastComponent)FormatterServices.GetUninitializedObject(typeof(MastComponent));
    _unity.Registry.RegisterComponent(destroyedMastGo, destroyedMast);
    rig.Pieces.m_mastPieces.Add(destroyedMast);
    UnityEngine.Object.Destroy(destroyedMastGo);

    var rudderNoPivotGo = new GameObject("RudderNoPivot");
    var rudderNoPivot = (RudderComponent)FormatterServices.GetUninitializedObject(typeof(RudderComponent));
    _unity.Registry.RegisterComponent(rudderNoPivotGo, rudderNoPivot);
    rig.Pieces.m_rudderPieces.Add(rudderNoPivot);

    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Stop);
    InvokePrivate(rig.Movement, "SyncVehicleRotationDependentItems");
    Assert.That(rig.Pieces.m_mastPieces, Does.Not.Contain(destroyedMast));

    // VehicleMovementUpdatesOwnerOnly flying branch + anchored brake
    PropulsionConfig.AllowFlight.Value = true;
    rig.Movement.RPC_TargetHeight(0L, 120f);
    rig.Movement.lastFlyingDt = 0f;
    rig.Movement.vehicleAnchorState = AnchorState.Anchored;
    rig.Body.angularVelocity = new Vector3(2f, 2f, 2f);
    rig.Movement.VehicleMovementUpdatesOwnerOnly();
    Assert.That(rig.Body.angularVelocity.magnitude, Is.LessThan(new Vector3(2f, 2f, 2f).magnitude));

    // Invalid speed enum default branches in GetRudderForcePerSpeed, UpdateShipWheelTurningSpeed, SetForward
    SetPrivateField(rig.Movement, "vehicleSpeed", (Ship.Speed)99);
    Assert.That((float)InvokePrivate(rig.Movement, "GetRudderForcePerSpeed")!, Is.EqualTo(1f));
    rig.Movement.UpdateShipWheelTurningSpeed();
    Assert.That(rig.Movement.m_rudderSpeed, Is.EqualTo(1f));
    rig.Movement.vehicleAnchorState = AnchorState.Recovered;
    InvokePrivate(rig.Movement, "SetForward");
  }

  [Test]
  public void RemainingBranches_Collisions_RamHandlers_Docking_AndLandPower()
  {
    var waterRig = CreateVehicleRig(zdoId: 40, isLandVehicle: false);
    var landRig = CreateVehicleRig(zdoId: 41, isLandVehicle: true);

    // 1. OnCollisionEnter & OnTriggerEnter dispatch to VehicleRamAoe on physical layer
    var ram = waterRig.DamageCollidersGo.AddComponent<VehicleRamAoe>();
    ram.enabled = true;
    waterRig.Movement.vehicleRam = ram;

    var rockGo = new GameObject("Rock");
    var physicalLayer = 0;
    while (physicalLayer < 31 && (((int)LayerHelpers.PhysicalLayerMask & (1 << physicalLayer)) == 0 || physicalLayer == LayerHelpers.TerrainLayer))
      physicalLayer++;
    rockGo.layer = physicalLayer;
    var rockCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(rockGo, rockCol);
    InvokePrivate(waterRig.Movement, "OnCollisionEnter", CreateTestCollision(rockGo.transform, rockCol));
    InvokePrivate(waterRig.Movement, "OnTriggerEnter", rockCol);
    Assert.That(_ramCollisionEnterCalls, Is.EqualTo(1));
    Assert.That(_ramTriggerEnterCalls, Is.EqualTo(1));

    // 2. TryAddVehicleWithinBoat piece-collider ignore loop with populated m_prefabPieceDataItems
    var waterPieceCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(waterRig.Pieces.gameObject, waterPieceCol);
    var landPieceCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(landRig.Pieces.gameObject, landPieceCol);

    var waterPieceData = (PrefabPieceData)FormatterServices.GetUninitializedObject(typeof(PrefabPieceData));
    waterPieceData.AllColliders = new List<Collider> { waterPieceCol };
    var landPieceData = (PrefabPieceData)FormatterServices.GetUninitializedObject(typeof(PrefabPieceData));
    landPieceData.AllColliders = new List<Collider> { landPieceCol };
    waterRig.Pieces.m_prefabPieceDataItems[waterRig.Pieces.gameObject] = waterPieceData;
    landRig.Pieces.m_prefabPieceDataItems[landRig.Pieces.gameObject] = landPieceData;

    var landRootCol = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(landRig.RootGo, landRootCol);
    _ignoredCollisions.Clear();
    Assert.That(waterRig.Movement.TryAddVehicleWithinBoat(
      CreateTestCollision(landRig.RootGo.transform, landRootCol, landRig.Body)), Is.True);
    Assert.That(_ignoredCollisions, Has.Some.Matches<(Collider a, Collider b, bool ignore)>(
      x => x.a == waterPieceCol && x.b == landPieceCol && x.ignore));

    // 3. TryUpdateFrozenSyncFromVelocity with destroyed targetBody clears m_frozenSync
    waterRig.Movement.m_frozenSync = new FrozenRigidbodySync();
    waterRig.Movement.m_frozenSync.m_targetBody = null!;
    Assert.That(waterRig.Movement.TryUpdateFrozenSyncFromVelocity(), Is.False);
    Assert.That(waterRig.Movement.m_frozenSync, Is.Null);

    // 4. GuardedFixedUpdate when Manager.IsDocked() == true forces kinematic
    waterRig.Manager.Config.ForceDocked = true;
    waterRig.Manager.VehicleParent = landRig.Manager;
    waterRig.Movement.m_frozenSync = new FrozenRigidbodySync();
    waterRig.Movement.m_frozenSync.Init(waterRig.Body, landRig.Body);
    waterRig.Body.isKinematic = false;
    waterRig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(waterRig.Body.isKinematic, Is.True);
    waterRig.Manager.Config.ForceDocked = false;
    waterRig.Manager.VehicleParent = null;
    waterRig.Movement.m_frozenSync = null;

    // 5. GuardedFixedUpdate with unready LandMovementController calls InitLandVehicleWheels
    var landCtrl = (VehicleLandMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleLandMovementController));
    _unity.Registry.RegisterComponent(landRig.RootGo, landCtrl);
    landRig.Movement.LandMovementController = landCtrl;
    landRig.Body.isKinematic = false;
    landRig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(landRig.Body.isKinematic, Is.True);
    Assert.That(_landInitCalls, Is.EqualTo(1));

    // 6. UpdateControls as non-owner with LandMovementController updates turn input & stats
    landRig.Zdo.SetOwner(999L);
    landRig.Movement.m_sendRudderTime = -2f;
    landRig.Movement.UpdateControls(0.02f);

    // 7. UpdateLandVehiclePowerDrivingHud & TrackAndConsumeLandVehiclePower with Eitr consumption
    landRig.Zdo.SetOwner(_fakeSessionId);
    PowerSystemConfig.LandVehicle_DoNotRequirePower.Value = false;
    landRig.Manager.SetLandVehicleInternalEitr(50f);
    var wheelGo = new GameObject("LandWheel");
    var wheel = (SteeringWheelComponent)FormatterServices.GetUninitializedObject(typeof(SteeringWheelComponent));
    _unity.Registry.RegisterComponent(wheelGo, wheel);
    landRig.Pieces._steeringWheelPiece = wheel;
    var p = CreateTestPlayer(10, onboard: true);
    wheel.m_lastAttachedHumanoid = p;

    landRig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Full);
    landRig.RootGo.transform.position = Vector3.zero;
    landRig.Movement.UpdateVehicleLandSpeed();
    landRig.RootGo.transform.position = new Vector3(10f, 0f, 0f);
    landRig.Movement.UpdateVehicleLandSpeed();
    Assert.That(landRig.Manager.GetLandVehicleInternalEitr(), Is.LessThan(50f));
    Assert.That(_steeringHoverMessages, Is.Not.Empty);

    // 8. VehicleMovementUpdatesOwnerOnly branches: land vehicle, hauling, non-flying constraint reset
    landRig.Movement.VehicleMovementUpdatesOwnerOnly();

    var ropeGo = new GameObject("HaulRope");
    var rope = (RopeAnchorComponent)FormatterServices.GetUninitializedObject(typeof(RopeAnchorComponent));
    _unity.Registry.RegisterComponent(ropeGo, rope);
    waterRig.Movement.SetHaulingVehicle(p, rope, true);
    waterRig.Movement.VehicleMovementUpdatesOwnerOnly();
    waterRig.Movement.ForceStopHauling(false);

    GetExtraBody(waterRig.Body).Constraints = VehicleMovementController.FreezeBothXZ;
    waterRig.Movement.VehicleMovementUpdatesOwnerOnly();
    Assert.That(GetExtraBody(waterRig.Body).Constraints, Is.EqualTo(RigidbodyConstraints.None));
  }

  [Test]
  public void RemainingBranches_AnchorGuards_TargetHeight_AndHandoffEdgeCases()
  {
    var rig = CreateVehicleRig(zdoId: 50);

    // 1. SendSetAnchor when _isHoldingAnchor == true skips; when HasPendingAnchor == true cancels DelayedAnchor
    SetPrivateField(rig.Movement, "_isHoldingAnchor", true);
    rig.Movement.SendSetAnchor(AnchorState.Anchored);
    Assert.That(rig.Movement.vehicleAnchorState, Is.Not.EqualTo(AnchorState.Anchored));
    SetPrivateField(rig.Movement, "_isHoldingAnchor", false);

    SetPrivateField(rig.Movement, "HasPendingAnchor", true);
    rig.Movement.SendSetAnchor(AnchorState.Anchored);
    Assert.That(_cancelledInvokes, Does.Contain("DelayedAnchor"));
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Anchored));

    // 2. SetForward and SetBackward when anchored & ShouldLiftAnchorOnSpeedChange == false force Stop
    PropulsionConfig.ShouldLiftAnchorOnSpeedChange.Value = false;
    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Full);
    InvokePrivate(rig.Movement, "SetForward");
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));
    rig.Movement.RPC_SpeedChange(0L, (int)Ship.Speed.Full);
    InvokePrivate(rig.Movement, "SetBackward");
    Assert.That(rig.Movement.GetSpeedSetting(), Is.EqualTo(Ship.Speed.Stop));

    // 3. OnAnchorKeyPress when _isHoldingAnchor == true and when player not controlling
    rig.Movement.CanAnchor = true;
    _buttonsDown.Add("Run");
    SetPrivateField(rig.Movement, "_isHoldingAnchor", true);
    InvokePrivate(rig.Movement, "OnAnchorKeyPress");
    SetPrivateField(rig.Movement, "_isHoldingAnchor", false);
    Player.m_localPlayer = null;
    InvokePrivate(rig.Movement, "OnAnchorKeyPress");
    _buttonsDown.Clear();

    // 4. SetTargetHeight for AllowFlight false and true
    PropulsionConfig.AllowFlight.Value = false;
    InvokePrivate(rig.Movement, "SetTargetHeight", 42f);
    Assert.That(rig.Zdo.GetFloat(VehicleZdoVars.VehicleTargetHeight), Is.EqualTo(0f));

    PropulsionConfig.AllowFlight.Value = true;
    InvokePrivate(rig.Movement, "SetTargetHeight", 42f);
    Assert.That(rig.Zdo.GetFloat(VehicleZdoVars.VehicleTargetHeight), Is.EqualTo(42f).Within(0.01f));

    // 5. IsFloatColliderAboveWater when _currentShipFloatation is null vs populated
    SetPrivateField(rig.Movement, "_currentShipFloatation", null);
    Assert.That((bool)InvokePrivate(rig.Movement, "IsFloatColliderAboveWater")!, Is.False);
    SetPrivateField(rig.Movement, "_currentShipFloatation", new ShipFloatation { AverageWaterHeight = -100f });
    Assert.That((bool)InvokePrivate(rig.Movement, "IsFloatColliderAboveWater")!, Is.True);

    // 6. SyncVehicleRotationDependentItems removes destroyed rudder
    var destroyedRudderGo = new GameObject("DestroyedRudder");
    var destroyedRudder = (RudderComponent)FormatterServices.GetUninitializedObject(typeof(RudderComponent));
    _unity.Registry.RegisterComponent(destroyedRudderGo, destroyedRudder);
    rig.Pieces.m_rudderPieces.Add(destroyedRudder);
    UnityEngine.Object.Destroy(destroyedRudderGo);
    InvokePrivate(rig.Movement, "SyncVehicleRotationDependentItems");
    Assert.That(rig.Pieces.m_rudderPieces, Does.Not.Contain(destroyedRudder));

    // 7. UpdateShipCreativeModeRotation with Gizmo snap rotation enabled
    rig.Manager.isCreative = true;
    PatchConfig.HasGizmoModEnabled = true;
    PatchConfig.ComfyGizmoPatchCreativeHasNoRotation.Value = false;
    rig.Body.rotation = Quaternion.Euler(0f, 33f, 0f);
    rig.Movement.UpdateShipCreativeModeRotation();
    PatchConfig.HasGizmoModEnabled = false;
    rig.Manager.isCreative = false;

    // 8. StartControlHandoffPhysicsRelease when inactive clears _isControlHandoffInProgress
    rig.Movement.enabled = false;
    SetPrivateField(rig.Movement, "_isControlHandoffInProgress", true);
    InvokePrivate(rig.Movement, "StartControlHandoffPhysicsRelease");
    Assert.That(GetPrivateField<bool>(rig.Movement, "_isControlHandoffInProgress"), Is.False);
    rig.Movement.enabled = true;

    // 9. OnControlsHandOff when lastUsedWheelComponent and _steeringWheelPiece are both null exits safely
    var p = CreateTestPlayer(12, onboard: true);
    rig.Pieces._steeringWheelPiece = null;
    rig.Movement.lastUsedWheelComponent = null!;
    rig.Pieces.targetController = rig.Pieces.gameObject.AddComponent<TargetController>();
    Assert.DoesNotThrow(() => rig.Movement.OnControlsHandOff(p, null));

    // 10. VehiclePhysicsFixedUpdateAllClients catches exceptions and marks invalid
    SetPrivateField(rig.Movement, "_isInvalid", false);
    rig.Movement.m_mastObject = null!;
    Assert.DoesNotThrow(() => rig.Movement.VehiclePhysicsFixedUpdateAllClients());
    Assert.That(GetPrivateField<bool>(rig.Movement, "_isInvalid"), Is.True);
  }
}
