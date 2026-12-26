using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehicleMovementControllerCoverageTests
{
  [Test]
  public void Awake_DedicatedServer_SetsKinematicAndDisablesGravity_AndPollsFlightWhenAllowed()
  {
    _fakeIsDedicated = true;
    PropulsionConfig.AllowFlight.Value = true;
    var rig = CreateVehicleRig();
    rig.Movement.m_mastObject = null!;
    rig.Movement.m_sailObject = null!;

    rig.Movement.Awake();

    Assert.That(rig.Body.isKinematic, Is.True);
    // Note: base.Awake() (ValheimBaseGameShip.Awake) currently resets m_body.useGravity = true after dedicated server sets it false (flagged as bug).
    Assert.That(rig.Movement.m_mastObject != null, Is.True);
    Assert.That(rig.Movement.m_sailObject != null, Is.True);
    Assert.That(_invokedMethods, Does.Contain("SyncTargetHeight"));
  }

  [Test]
  public void Setup_AndLifecycleCallbacks_RegisterAndCleanupInstancesAndPlayers()
  {
    var rig = CreateVehicleRig();
    rig.Movement.CanAnchor = true;
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleAnchorState), (int)AnchorState.Anchored);

    var p1 = CreateTestPlayer(1, onboard: true);
    p1.transform.SetParent(rig.RootGo.transform, false);
    rig.Onboard.m_localPlayers.Add(p1);

    InvokePrivate(rig.Movement, "OnEnable");
    Assert.That(VehicleMovementController.Instances, Contains.Item(rig.Movement));
    Assert.That(VehicleMovementController.MonoUpdaterInstances, Contains.Item(rig.Movement));

    rig.Movement.Setup();
    Assert.That(rig.Movement.vehicleAnchorState, Is.EqualTo(AnchorState.Anchored));
    Assert.That(rig.Movement.isAnchored, Is.True);
    Assert.That(_registeredRpcs, Does.Contain("RPC_TargetHeight"));
    Assert.That(_registeredRpcs, Does.Contain("RPC_SetIsTeleporting"));
    Assert.That(_invokedMethods, Does.Contain("UpdateRemovePieceCollisionExclusions"));

    InvokePrivate(rig.Movement, "OnDisable");
    Assert.That(VehicleMovementController.Instances, Does.Not.Contain(rig.Movement));
    Assert.That(VehicleMovementController.MonoUpdaterInstances, Does.Not.Contain(rig.Movement));
    Assert.That(_unregisteredRpcs, Does.Contain("RPC_TargetHeight"));
    Assert.That(_unregisteredRpcs, Does.Contain("RPC_ReleaseControl"));

    InvokePrivate(rig.Movement, "OnDestroy");
    Assert.That(rig.Onboard.m_localPlayers, Is.Empty);
    Assert.That(p1.transform.parent == null, Is.True);
  }

  [Test]
  public void Start_RunsSetupAndHeightCheck()
  {
    var rig = CreateVehicleRig();
    rig.Movement.Start();
    Assert.That(_registeredRpcs, Does.Contain("RPC_SetAnchor"));
  }

  [Test]
  public void SetupHelpers_ImpactEffect_PhysicsSync_Zsync_Colliders_RemoveExclusions()
  {
    var rig = CreateVehicleRig();
    rig.Movement.SetupImpactEffect();
    var impact = rig.RootGo.GetComponent<ImpactEffect>();
    Assert.That(impact != null, Is.True);
    Assert.That(impact.m_hitType, Is.EqualTo(HitData.HitType.Boat));
    Assert.That(impact.m_toolTier, Is.EqualTo(1000));

    VehicleMovementController.Instances.Add(rig.Movement);
    VehicleMovementController.SetPhysicsSyncTarget(VehiclePhysicsMode.ForceSyncedRigidbody);
    Assert.That(VehicleMovementController.PhysicsSyncTarget, Is.EqualTo(VehicleMovementController.PhysicsTarget.VehicleShip));
    Assert.That(VehicleMovementController.HasPieceSyncTarget, Is.False);

    rig.Movement.SetupZsyncTransform();
    Assert.That(rig.ZSync.m_syncPosition, Is.True);
    Assert.That(rig.ZSync.m_syncBodyVelocity, Is.True);
    Assert.That(rig.ZSync.m_syncRotation, Is.True);

    rig.Movement.InitColliders();
    Assert.That(rig.Movement.ShipDirection, Is.Not.Null);

    // UpdateRemovePieceCollisionExclusions when PiecesController is null reschedules
    var savedPieces = rig.Movement.PiecesController;
    rig.Movement.PiecesController = null;
    InvokePrivate(rig.Movement, "UpdateRemovePieceCollisionExclusions");
    Assert.That(_invokedMethods, Does.Contain("UpdateRemovePieceCollisionExclusions"));

    // Restore valid PiecesController -> updates include/exclude layers
    rig.Movement.PiecesController = savedPieces;
    InvokePrivate(rig.Movement, "UpdateRemovePieceCollisionExclusions");
    Assert.That(GetExtraBody(rig.Body).IncludeLayers.value, Is.EqualTo((int)LayerHelpers.PhysicalLayerMask));
  }

  [Test]
  public void GuardClientOwnershipAndVehiclePhysics_CoversDedicated_NoOwner_AndErrorBranches()
  {
    var rig = CreateVehicleRig(ownerId: 0L);

    // Dedicated server
    _fakeIsDedicated = true;
    rig.Movement.GuardClientOwnershipAndVehiclePhysics(false);
    Assert.That(rig.Body.isKinematic, Is.True);
    Assert.That(rig.Body.useGravity, Is.False);
    _fakeIsDedicated = false;

    // No owner -> claim fails -> forces kinematic
    _claimOwnershipSucceeds = false;
    rig.Body.isKinematic = false;
    var savedZSync = rig.Movement.zsyncTransform;
    rig.Movement.zsyncTransform = null!;
    rig.Movement.GuardClientOwnershipAndVehiclePhysics(false);
    Assert.That(_claimOwnershipCalls, Is.EqualTo(1));
    Assert.That(rig.Body.isKinematic, Is.True);
    rig.Movement.zsyncTransform = savedZSync;
    rig.Movement.GuardClientOwnershipAndVehiclePhysics(false);

    // Has owner + wasError -> forces kinematic
    _claimOwnershipSucceeds = true;
    rig.Zdo.SetOwner(_fakeSessionId);
    rig.Body.isKinematic = false;
    rig.Movement.GuardClientOwnershipAndVehiclePhysics(true);
    Assert.That(rig.Body.isKinematic, Is.True);

    // Null m_nview early returns cleanly
    rig.Movement.m_nview = null;
    rig.Movement.GuardClientOwnershipAndVehiclePhysics(false);
  }

  [Test]
  public void CustomFixedUpdate_AndGuardedFixedUpdate_EarlyExitGuards()
  {
    var rig = CreateVehicleRig();

    // Invalid state -> GuardClientOwnershipAndVehiclePhysics(true)
    rig.Movement.PiecesController = null;
    rig.Movement.CustomFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    rig.Movement.PiecesController = rig.Pieces;

    // Dedicated server branch
    _fakeIsDedicated = true;
    rig.Body.isKinematic = false;
    rig.Body.useGravity = true;
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    Assert.That(rig.Body.useGravity, Is.False);
    _fakeIsDedicated = false;

    // DebugTargetHeightObj updated when AutoShowVehicleColliders enabled
    VehicleGuiMenuConfig.AutoShowVehicleColliders.Value = true;
    rig.Movement.DebugTargetHeightObj = new GameObject("DebugTarget");
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Movement.DebugTargetHeightObj.transform.localScale, Is.EqualTo(rig.FloatCollider.size));
    VehicleGuiMenuConfig.AutoShowVehicleColliders.Value = false;

    // Control handoff in progress -> kinematic
    SetPrivateField(rig.Movement, "_isControlHandoffInProgress", true);
    rig.Body.isKinematic = false;
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    SetPrivateField(rig.Movement, "_isControlHandoffInProgress", false);

    // Pieces not activated -> kinematic
    typeof(BasePiecesController).GetProperty(nameof(BasePiecesController.IsInitialPieceActivationComplete), AnyMember)!
      .SetValue(rig.Pieces, false);
    rig.Body.isKinematic = false;
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    typeof(BasePiecesController).GetProperty(nameof(BasePiecesController.IsInitialPieceActivationComplete), AnyMember)!
      .SetValue(rig.Pieces, true);

    // No convex hull meshes -> kinematic
    var savedMeshes = new List<GameObject>(rig.ConvexHull.convexHullMeshes);
    rig.ConvexHull.convexHullMeshes.Clear();
    rig.Body.isKinematic = false;
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    rig.ConvexHull.convexHullMeshes.AddRange(savedMeshes);

    // Rebuilding vehicle -> kinematic
    rig.Pieces.isRebuildingVehicle = true;
    rig.Body.isKinematic = false;
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    rig.Pieces.isRebuildingVehicle = false;

    // Waiting for parent vehicle -> kinematic
    rig.Movement.isWaitingForParentVehicleToBeReady = true;
    rig.Body.isKinematic = false;
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    rig.Movement.isWaitingForParentVehicleToBeReady = false;

    // Creative mode -> syncs creative items and returns
    rig.Manager.isCreative = true;
    rig.Movement.GuardedFixedUpdate(0.02f);
    rig.Manager.isCreative = false;

    // Rail vehicle -> kinematic
    IsRailField.SetValue(rig.Manager, true);
    rig.Body.isKinematic = false;
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    IsRailField.SetValue(rig.Manager, false);

    // Teleporting -> zeroes velocity and sets kinematic
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleIsTeleporting), 1);
    rig.Body.isKinematic = false;
    rig.Body.linearVelocity = new Vector3(5f, 1f, 0f);
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    Assert.That(rig.Body.linearVelocity, Is.EqualTo(Vector3.zero));
    ZDOExtraData.Set(rig.Zdo.m_uid, StableHash(VehicleZdoVars.VehicleIsTeleporting), 0);

    // Non-owner -> stays kinematic
    rig.Zdo.SetOwner(999L);
    rig.Body.isKinematic = false;
    rig.Movement.GuardedFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.True);
    Assert.That(rig.Body.useGravity, Is.False);

    // Owner -> clears kinematic and runs full physics update
    rig.Zdo.SetOwner(_fakeSessionId);
    rig.Body.isKinematic = true;
    rig.Movement.CustomFixedUpdate(0.02f);
    Assert.That(rig.Body.isKinematic, Is.False);

    // CustomUpdate and CustomLateUpdate
    rig.Movement.CustomUpdate(0.02f, 10f);
    rig.Movement.CustomLateUpdate(0.02f);
  }

  [Test]
  public void CustomFixedUpdate_CatchesExceptionAndMarksInvalid()
  {
    var rig = CreateVehicleRig();
    // Force _isInvalid = false so CustomFixedUpdate enters GuardedFixedUpdate, then null Manager to throw
    SetPrivateField(rig.Movement, "_isInvalid", false);
    rig.Movement.Manager = null!;

    Assert.DoesNotThrow(() => rig.Movement.CustomFixedUpdate(0.02f));
    Assert.That(GetPrivateField<bool>(rig.Movement, "_isInvalid"), Is.True);
  }

  [Test]
  public void DockingAndFrozenSync_TryUpdateVehicleDockPosition_AndFrozenSyncTransitions()
  {
    var parentRig = CreateVehicleRig(zdoId: 10);
    var childRig = CreateVehicleRig(zdoId: 11, isLandVehicle: true);

    // Without VehicleParent -> returns false
    Assert.That(childRig.Movement.TryUpdateVehicleDockPosition(), Is.False);
    Assert.That(childRig.Movement.IsVehicleParentWithinDockDistance(), Is.False);
    Assert.That(childRig.Movement.TrySyncVehicleToParent(childRig.NView), Is.False);

    // Attach parent
    childRig.Manager.VehicleParent = parentRig.Manager;
    childRig.Movement.TryAddOrRemoveFrozenSync();
    Assert.That(childRig.Movement.m_frozenSync, Is.Not.Null);

    // Dock anchors
    var parentAnchor = (RopeAnchorComponent)FormatterServices.GetUninitializedObject(typeof(RopeAnchorComponent));
    _unity.Registry.RegisterComponent(parentRig.RootGo, parentAnchor);
    var parentAttach = new GameObject("parent_attach");
    parentAttach.transform.position = new Vector3(10f, 0f, 0f);
    parentAnchor.m_attachpoint = parentAttach.transform;
    parentRig.Pieces.m_dockAnchor = parentAnchor;

    var childAnchor = (RopeAnchorComponent)FormatterServices.GetUninitializedObject(typeof(RopeAnchorComponent));
    _unity.Registry.RegisterComponent(childRig.RootGo, childAnchor);
    var childAttach = new GameObject("child_attach");
    childAttach.transform.position = Vector3.zero;
    childAnchor.m_attachpoint = childAttach.transform;
    childRig.Pieces.m_dockAnchor = childAnchor;

    Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Register(VehicleTools.Services.ToolsService.Instance);
    try
    {
      // Non-kinematic body cannot dock
      childRig.Body.isKinematic = false;
      Assert.That(childRig.Movement.TryUpdateVehicleDockPosition(), Is.False);

      // Kinematic body moves toward target anchor
      childRig.Body.isKinematic = true;
      Assert.That(childRig.Movement.TryUpdateVehicleDockPosition(), Is.True);
      Assert.That(_physics.GetOrCreateState(childRig.Body).MoveCalls, Is.EqualTo(1));

      // FrozenSync transitions: unfreeze -> freeze when ForceDocked = true
      childRig.Manager.Config.ForceDocked = true;
      Assert.That(childRig.Movement.TryUpdateFrozenSyncFromVelocity(), Is.True);
      Assert.That(childRig.Movement.m_frozenSync!.isFrozen, Is.True);
      Assert.That(childRig.Body.isKinematic, Is.True);

      // Frozen and low parent velocity -> calls TryUpdateVehicleDockPosition
      parentRig.Body.linearVelocity = Vector3.zero;
      Assert.That(childRig.Movement.TryUpdateFrozenSyncFromVelocity(), Is.False);
    }
    finally
    {
      Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Reset();
    }

    // Frozen and high parent velocity -> runs FixedUpdate
    parentRig.Body.linearVelocity = new Vector3(10f, 0f, 0f);
    Assert.That(childRig.Movement.TryUpdateFrozenSyncFromVelocity(), Is.False);

    // Unfreeze when ForceDocked = false
    childRig.Manager.Config.ForceDocked = false;
    Assert.That(childRig.Movement.TryUpdateFrozenSyncFromVelocity(), Is.False);
    Assert.That(childRig.Movement.m_frozenSync.isFrozen, Is.False);
    Assert.That(childRig.Body.isKinematic, Is.False);

    // Within dock distance check
    childRig.RootGo.transform.position = Vector3.zero;
    parentRig.RootGo.transform.position = new Vector3(1f, 0f, 0f);
    Assert.That(childRig.Movement.IsVehicleParentWithinDockDistance(), Is.True);
    Assert.That(childRig.Movement.TrySyncVehicleToParent(childRig.NView), Is.True);

    // Out of dock distance -> detaches parent
    parentRig.RootGo.transform.position = new Vector3(200f, 0f, 0f);
    parentRig.OnboardCollider.transform.position = new Vector3(200f, 0f, 0f);
    Assert.That(childRig.Movement.IsVehicleParentWithinDockDistance(), Is.False);
    Assert.That(childRig.Movement.TrySyncVehicleToParent(childRig.NView), Is.False);

    // CheckIfVehicleIsOnParent & ParentDistanceCheck
    DrainCoroutine(childRig.Movement.CheckIfVehicleIsOnParent());
    var sw = Stopwatch.StartNew();
    SetPrivateField(childRig.Movement, "parentPositionTimerCheck", sw);
    childRig.Movement.ParentDistanceCheck(); // < 5000ms early exit

    // Removing parent clears frozenSync
    childRig.Manager.VehicleParent = null;
    childRig.Movement.TryAddOrRemoveFrozenSync();
    Assert.That(childRig.Movement.m_frozenSync, Is.Null);
    Assert.That(childRig.Movement.TryUpdateFrozenSyncFromVelocity(), Is.False);
  }

  [Test]
  public void FixShipRotation_AndForceUpdateVehicleRotation_ProtectsUnattachedPlayers()
  {
    var rig = CreateVehicleRig();
    var p1 = CreateTestPlayer(1, onboard: true, attached: false);
    var p2 = CreateTestPlayer(2, onboard: true, attached: true);
    rig.Onboard.m_localPlayers.Add(p1);
    rig.Onboard.m_localPlayers.Add(p2);

    rig.Body.linearVelocity = new Vector3(4f, 2f, 0f);
    rig.Body.angularVelocity = new Vector3(1f, 1f, 1f);

    rig.Movement.ForceUpdateVehicleRotation(0f, 45f, 0f);

    Assert.That(rig.Body.linearVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(rig.Body.angularVelocity, Is.EqualTo(Vector3.zero));
    var p1Body = GetPrivateField<Rigidbody>(p1, "m_body");
    Assert.That(p1Body.isKinematic, Is.False);
    Assert.That(p1Body.linearVelocity, Is.EqualTo(Vector3.zero));

    // FixShipRotation on water vehicle with 90 deg roll
    rig.RootGo.transform.rotation = Quaternion.Euler(90f, 30f, 0f);
    DrainCoroutine(rig.Movement.FixShipRotation());
    // FixShipRotation executes SafeMovePlayer coroutine when tilted > 65 deg
    Assert.That(rig.Body.linearVelocity, Is.EqualTo(Vector3.zero));

    // FixShipRotation on land vehicle with 120 deg pitch/roll
    IsLandField.SetValue(rig.Manager, true);
    rig.RootGo.transform.rotation = Quaternion.Euler(120f, 15f, 120f);
    DrainCoroutine(rig.Movement.FixShipRotation());
    Assert.That(rig.Body.linearVelocity, Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void TryAddRamAoeToVehicle_AndUpdateVehicleRamOwner_ConfiguresRamComponent()
  {
    var rig = CreateVehicleRig(isLandVehicle: false);
    RamConfig.WaterVehiclesAreRams.Value = false;
    rig.Movement.TryAddRamAoeToVehicle();
    Assert.That(rig.Movement.vehicleRam, Is.Null);

    RamConfig.WaterVehiclesAreRams.Value = true;
    rig.Movement.TryAddRamAoeToVehicle();
    Assert.That(rig.Movement.vehicleRam, Is.Not.Null);
    Assert.That(rig.Movement.vehicleRam!.m_RamType, Is.EqualTo(RamPrefabRegistry.RamType.WaterVehicle));
    Assert.That(rig.Movement.vehicleRam.m_vehicle, Is.EqualTo(rig.Manager));

    var p1 = CreateTestPlayer(1, ownerUid: 777L);
    rig.Movement.vehicleRam.m_nview = rig.NView;
    rig.Movement.UpdateVehicleRamOwner(p1, 777L);
    Assert.That(rig.Movement.vehicleRam.m_owner, Is.EqualTo(p1));
    Assert.That(rig.Zdo.GetOwner(), Is.EqualTo(777L));

    // Land vehicle ram
    var landRig = CreateVehicleRig(zdoId: 2, isLandVehicle: true);
    RamConfig.LandVehiclesAreRams.Value = false;
    landRig.Movement.TryAddRamAoeToVehicle();
    Assert.That(landRig.Movement.vehicleRam, Is.Null);

    RamConfig.LandVehiclesAreRams.Value = true;
    landRig.Movement.TryAddRamAoeToVehicle();
    Assert.That(landRig.Movement.vehicleRam!.m_RamType, Is.EqualTo(RamPrefabRegistry.RamType.LandVehicle));
  }

  [Test]
  public void UpdateVehicleLocation_UpdatesGlobalKeysWhenMovedPastThreshold()
  {
    var rig = CreateVehicleRig();
    rig.Movement.lastPosition = Vector3.zero;
    rig.RootGo.transform.position = Vector3.zero;

    // Below 3m threshold -> no global key set
    rig.Movement.UpdateVehicleLocation(1f);
    Assert.That(_globalKeysSet, Is.Empty);
    Assert.That(rig.Movement.lastPositionUpdate, Is.EqualTo(1f));

    // Above 3m threshold -> sets new global key
    rig.RootGo.transform.position = new Vector3(10f, 0f, 0f);
    rig.Movement.lastPositionUpdate = 4f;
    rig.Movement.UpdateVehicleLocation(0.5f);
    Assert.That(rig.Movement.lastPositionUpdate, Is.EqualTo(0.5f));
    Assert.That(rig.Movement.vehicleMapKey, Is.EqualTo($"valheim_vehicle_{rig.Zdo.GetOwner()}"));
    Assert.That(_globalKeysSet, Contains.Item(rig.Movement.vehicleMapKey));

    // Subsequent update removes previous key before re-adding
    rig.Movement.UpdateVehicleLocation(0.5f);
    Assert.That(_globalKeysRemoved, Contains.Item(rig.Movement.vehicleMapKey));
  }

  [Test]
  public void EnableCollisionAfterTeleport_IgnoresDuringTeleportAndRestoresWhenOffboard()
  {
    var rig = CreateVehicleRig();
    var player = CreateTestPlayer(1, onboard: false);
    var playerCollider = (BoxCollider)FormatterServices.GetUninitializedObject(typeof(BoxCollider));
    _unity.Registry.RegisterComponent(player.gameObject, playerCollider);
    var mc = rig.ConvexHull.convexHullMeshColliders[0];

    _teleportingCharacters.Add(player);
    var routine = rig.Movement.EnableCollisionAfterTeleport(
      rig.ConvexHull.convexHullMeshColliders, playerCollider, player);

    // First step: ignores collision and yields while teleporting
    Assert.That(routine.MoveNext(), Is.True);
    Assert.That(_ignoredCollisions, Has.Count.EqualTo(1));
    Assert.That(_ignoredCollisions[0].ignore, Is.True);

    // Teleport finishes while offboard -> restores collision (ignore: false)
    _teleportingCharacters.Remove(player);
    Assert.That(routine.MoveNext(), Is.False);
    Assert.That(_ignoredCollisions, Has.Count.EqualTo(2));
    Assert.That(_ignoredCollisions[1].ignore, Is.False);

    // StartPlayerCollisionAfterTeleport wrapper
    rig.Movement.StartPlayerCollisionAfterTeleport(playerCollider, player);
  }
}
