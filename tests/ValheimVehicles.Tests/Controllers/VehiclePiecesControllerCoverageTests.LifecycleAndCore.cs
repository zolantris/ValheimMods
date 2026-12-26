using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehiclePiecesControllerCoverageTests
{
  [Test]
  public void PropertiesAndSimpleGetters_ReturnExpectedValues()
  {
    var rig = CreateVehicleRig(persistentId: 501);
    var p = rig.Pieces;

    Assert.That(p.ComponentName, Is.EqualTo(PrefabNames.VehiclePiecesContainer));
    Assert.That(p.IsActivationComplete, Is.True);
    Assert.That(p.TotalMass, Is.EqualTo(p.ShipMass));
    Assert.That(p.PersistentZdoId, Is.EqualTo(501));
    Assert.That(p.GetPersistentId(), Is.EqualTo(501));
    Assert.That(p.CanActivatePendingPieces, Is.True);
    Assert.That(p.GetNetView(), Is.SameAs(rig.NetView));
    Assert.That(p.GetPieceContainer(), Is.SameAs(p.transform));
    Assert.That(p.GetPiecesContainer(), Is.SameAs(p.transform));
    Assert.That(VehiclePiecesController.GetVehiclePiecesController(p.gameObject), Is.SameAs(p));
    Assert.That(VehiclePiecesController.GetIsActivationComplete(p), Is.True);
    Assert.That(VehiclePiecesController.GetIsActivationComplete(null), Is.False);
    Assert.That(p.GetBedPieces(), Is.SameAs(p.m_bedPieces));
    Assert.That(p.GetVehicleBounds(), Is.EqualTo(p.BaseControllerPieceBounds));
    Assert.That(p.GetCurrentPendingPieces(), Is.Null);
    Assert.That(p.CanRaycastHitPiece(), Is.True);
    Assert.That(p.CanDestroy(), Is.True);
    Assert.That(p.PiecesController, Is.SameAs(p));
    p.PiecesController = null; // setter is intentional no-op
    Assert.That(p.PiecesController, Is.SameAs(p));
    Assert.That(p.IsInitialized, Is.EqualTo(rig.Manager.IsInitialized));
    Assert.That(p.IsDestroying, Is.EqualTo(rig.Manager.IsDestroying));
    Assert.That(p.IsControllerValid, Is.EqualTo(rig.Manager.IsControllerValid));

    // GetPieceCount with and without m_zdo
    rig.Zdo.Set(VehicleZdoVars.MBPieceCount, 7);
    Assert.That(p.GetPieceCount(), Is.EqualTo(7));
    Assert.That(p.CanDestroy(), Is.False);

    p.m_zdo = null;
    Assert.That(p.GetPieceCount(), Is.EqualTo(0));
    p.m_zdo = rig.Zdo;

    // GetColliderBottom
    _stubColliderBounds[rig.OnboardCollider] = new Bounds(new Vector3(0f, 3f, 0f), new Vector3(2f, 4f, 2f));
    Assert.That(p.GetColliderBottom(), Is.EqualTo(1f).Within(0.001f));

    // DEBUGAllowActivatePendingPieces toggles and invokes ActivateAllPendingPieces when true
    VehiclePiecesController.ActiveInstances[501] = p;
    VehiclePiecesController.DEBUGAllowActivatePendingPieces = false;
    Assert.That(VehiclePiecesController.DEBUGAllowActivatePendingPieces, Is.False);
    VehiclePiecesController.DEBUGAllowActivatePendingPieces = true;
    Assert.That(VehiclePiecesController.DEBUGAllowActivatePendingPieces, Is.True);
  }

  [Test]
  public void Awake_ForceDisableInit_ExitsEarly_AndNormalAwakeInitializesHierarchy()
  {
    ZNetView.m_forceDisableInit = true;
    var goEarly = new GameObject("EarlyExitPieces");
    var earlyCtrl = goEarly.AddComponent<VehiclePiecesController>();
    Assert.That(earlyCtrl.FloatCollider, Is.Null);
    Assert.That(VehiclePiecesController.HasSetupMeshClusterController, Is.True);

    ZNetView.m_forceDisableInit = false;
    ConvexHullAPI.HasInitialized = false;
    BasePiecesController.m_convexHullJobHandlerObj = null!;

    var prevCannonService = global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(global::Cannons.Services.CannonVehicleService.Instance);
    try
    {
      var rig = CreateVehicleRig(persistentId: 502, runAwake: true);
      Assert.That(rig.Pieces.vehicleCenter, Is.Not.Null);
      var targetController = rig.Pieces.GetComponent<TargetController>();
      Assert.That(targetController, Is.Not.Null);
      Assert.That(targetController!.autoFire, Is.True);
      Assert.That(rig.Pieces.m_hoverFadeText, Is.Not.Null);
      Assert.That(rig.Pieces.FloatCollider, Is.Not.Null);
      Assert.That(rig.Pieces.OnboardCollider, Is.Not.Null);
      Assert.That(ConvexHullAPI.HasInitialized, Is.True);
      Assert.That(BasePiecesController.m_convexHullJobHandlerObj, Is.Not.Null);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.CannonServiceRegistry.Register(prevCannonService);
    }
  }

  [Test]
  public void Start_OnEnable_OnDisable_AndCleanUp_ManageStaticRegistriesAndChildren()
  {
    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.HasDebugPieces), true);
    var rig = CreateVehicleRig(persistentId: 503);
    var p = rig.Pieces;

    // Start registers in ActiveInstances and initializes overrides
    p.Start();
    Assert.That(VehiclePiecesController.ActiveInstances.ContainsKey(503), Is.True);

    // Start when ZNet.instance is null exits early
    typeof(ZNet).GetField("m_instance", AnyMember)!.SetValue(null, null);
    p.Start();
    typeof(ZNet).GetField("m_instance", AnyMember)!.SetValue(null, _znet);

    // OnEnable adds to MonoUpdaterInstances and recreates vehicleCenter if null
    VehiclePiecesController.MonoUpdaterInstances.Clear();
    p.vehicleCenter = null!;
    p.OnEnable();
    Assert.That(VehiclePiecesController.MonoUpdaterInstances, Does.Contain(p));
    Assert.That(p.vehicleCenter, Is.Not.Null);

    // Add a regular piece and a temp piece so CleanUp unparents both
    var pieceGo = new GameObject("WoodFloor");
    pieceGo.transform.SetParent(p.transform, false);
    var pieceZdo = CreateZdo(new ZDOID(100L, 10u));
    var pieceNv = AttachZNetView(pieceGo, pieceZdo);
    p.m_pieces.Add(pieceNv);

    var tempGo = new GameObject("CartTemp");
    tempGo.transform.SetParent(p.transform, false);
    var tempZdo = CreateZdo(new ZDOID(100L, 11u));
    var tempNv = AttachZNetView(tempGo, tempZdo);
    p.m_tempPieces.Add(tempNv);

    VehiclePiecesController.VehicleParentIdCache[rig.Zdo] = 503;

    p.OnDisable();
    Assert.That(p.HasRunCleanup, Is.True);
    Assert.That(p._isInvalid, Is.True);
    Assert.That(VehiclePiecesController.MonoUpdaterInstances, Does.Not.Contain(p));
    Assert.That(VehiclePiecesController.ActiveInstances.ContainsKey(503), Is.False);
    Assert.That(VehiclePiecesController.VehicleParentIdCache.ContainsKey(rig.Zdo), Is.False);

    // Second CleanUp call is a no-op
    p.CleanUp();

    // CleanUp with null Manager logs and exits cleanly
    p.HasRunCleanup = false;
    p.Manager = null!;
    p.CleanUp();
    Assert.That(p.HasRunCleanup, Is.True);
  }

  [Test]
  public void InitFromShip_LoadInitState_SetInitComplete_AndValidation_Work()
  {
    var rig = CreateVehicleRig(persistentId: 504);
    var p = rig.Pieces;

    // ValidateInitialization with null colliders logs errors without throwing
    p.FloatCollider = null;
    p.OnboardCollider = null;
    p.ValidateInitialization();
    p.FloatCollider = rig.FloatCollider;
    p.OnboardCollider = rig.OnboardCollider;

    // InitFromShip with null Manager logs and returns
    p.Manager = null!;
    p.InitFromShip();
    p.Manager = rig.Manager;

    // InitializeBaseVehicleValuesWhenReady with forceDisableInit = true
    ZNetView.m_forceDisableInit = true;
    p.InitFromShip();
    ZNetView.m_forceDisableInit = false;

    // InitializeBaseVehicleValuesWhenReady with null m_nview on Manager -> starts InitVehicle coroutine
    rig.Manager.m_nview = null;
    p.InitFromShip();
    rig.Manager.m_nview = rig.NetView;

    // Step ZdoReadyStart & InitVehicle directly
    var zdoReadyRoutine = (IEnumerator)InvokePrivate(p, "ZdoReadyStart")!;
    DrainCoroutine(zdoReadyRoutine);
    p.Manager = null!;
    DrainCoroutine((IEnumerator)InvokePrivate(p, "ZdoReadyStart")!);
    p.Manager = rig.Manager;

    // InitVehicle loop when m_nview is null and MovementController is non-null
    p.m_nview = null;
    p.InitializationTimer.Restart();
    var initVeh = (IEnumerator)InvokePrivate(p, "InitVehicle", rig.Manager)!;
    initVeh.MoveNext();
    p.m_nview = rig.NetView;
    DrainCoroutine(initVeh);

    // LoadInitState when m_zdo is null -> Pending
    p.m_zdo = null;
    p.LoadInitState();
    Assert.That(p.BaseVehicleInitState, Is.EqualTo(InitializationState.Pending));

    // LoadInitState when uninitialized -> Created
    p.m_zdo = rig.Zdo;
    VehiclePiecesController.m_allPieces[504] = new HashSet<ZDOID>();
    rig.Manager.vehicleMovementCollidersTransform = new GameObject("MoveCols").transform;
    p.InitFromShip();
    Assert.That(p.BaseVehicleInitState, Is.EqualTo(InitializationState.Created));

    // SetInitComplete sets ZDO flag and transitions to Complete
    p.SetInitComplete();
    Assert.That(p.BaseVehicleInitState, Is.EqualTo(InitializationState.Complete));
    Assert.That(rig.Zdo.GetBool(VehicleZdoVars.ZdoKeyBaseVehicleInitState), Is.True);

    // Reloading now yields Complete
    p.LoadInitState();
    Assert.That(p.BaseVehicleInitState, Is.EqualTo(InitializationState.Complete));
  }

  [Test]
  public void FixedUpdate_CustomUpdate_CanSync_Ownership_AndPhysicsStats()
  {
    var rig = CreateVehicleRig(persistentId: 505);
    var p = rig.Pieces;

    // CustomFixedUpdate and CustomLateUpdate are intentional no-ops
    p.CustomFixedUpdate(0.02f);
    p.CustomLateUpdate(0.02f);

    // UpdateOwnerSwitchTime records fixedTime
    p.UpdateOwnerSwitchTime();
    Assert.That(p.m_lastOwnerSwitch, Is.EqualTo(Time.fixedTime));

    // FixedUpdate runs Sync + AllClientsSync
    p.m_lastOwnerSwitch = 0f;
    p.FixedUpdate();
    Assert.That(p.m_lastOwnerSwitch, Is.EqualTo(Time.fixedTime));
    Assert.That(_rbModule.GetOrCreateState(rig.LocalBody).MoveCalls, Is.GreaterThanOrEqualTo(1));

    // CustomUpdate runs AllClientsSync
    p.CustomUpdate(0.016f, 100f);

    // CanSync returns false on dedicated server
    typeof(VehiclePiecesController).GetField("_canSyncCached", AnyMember)!.SetValue(p, false);
    _stubIsDedicated = true;
    p.CustomUpdate(0.016f, 100f);
    p.FixedUpdate();
    _stubIsDedicated = false;

    // CanSync returns false when m_zdo is null
    p.m_zdo = null;
    p.FixedUpdate();
    p.m_zdo = rig.Zdo;

    // SyncRigidbodyStats updates damping and switches physics mode
    p.SetVehiclePhysicsType((VehiclePhysicsMode)99);
    p.SyncRigidbodyStats(2.5f, 3.5f, false);
    Assert.That(p.localVehiclePhysicsMode, Is.EqualTo(VehiclePhysicsMode.ForceSyncedRigidbody));
    Assert.That(rig.LocalBody.linearDamping, Is.EqualTo(2.5f));
    Assert.That(rig.SyncBody.angularDamping, Is.EqualTo(3.5f));

    // m_statsOverride skips damping updates
    p.m_statsOverride = true;
    p.SyncRigidbodyStats(9f, 9f, true);
    Assert.That(rig.LocalBody.linearDamping, Is.EqualTo(2.5f));
    p.m_statsOverride = false;

    // ClaimOwnershipAllPieces claims root + valid child pieces
    var pieceGo = new GameObject("OwnedPiece");
    var pieceZdo = CreateZdo(new ZDOID(1L, 50u), owner: 1L);
    var pieceNv = AttachZNetView(pieceGo, pieceZdo);
    p.m_pieces.Add(pieceNv);
    p.m_pieces.Add(null!);
    p.ClaimOwnershipAllPieces(777L);
    Assert.That(rig.Zdo.GetOwner(), Is.EqualTo(777L));
    Assert.That(pieceZdo.GetOwner(), Is.EqualTo(777L));

    // Guard: playerOwnerId == 0L is a no-op
    p.ClaimOwnershipAllPieces(0L);
    Assert.That(rig.Zdo.GetOwner(), Is.EqualTo(777L));
  }

  [Test]
  public void GetRotationWithLean_CoversDisabled_ZeroSails_Starboard_Port_LowSpeed_AndClamp()
  {
    var rig = CreateVehicleRig(persistentId: 506);
    var p = rig.Pieces;
    rig.SyncBody.rotation = Quaternion.Euler(0f, 30f, 0f);

    // Null MovementController returns identity
    p.MovementController = null;
    Assert.That(p.GetRotationWithLean(), Is.EqualTo(Quaternion.identity));
    p.MovementController = rig.Movement;

    // Config disabled returns base rotation
    var leanEntry = SetConfig(typeof(PropulsionConfig), nameof(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection), false);
    Assert.That(p.GetRotationWithLean(), Is.EqualTo(rig.SyncBody.rotation));

    // Enabled but 0 sails returns base rotation
    leanEntry.Value = true;
    Assert.That(p.GetRotationWithLean(), Is.EqualTo(rig.SyncBody.rotation));

    // Add a sail so lean computes
    var sailGo = new GameObject("Sail1");
    p.m_sailPieces.Add(AttachUninitialized<SailComponent>(sailGo));

    // Starboard wind (90 deg), high velocity -> positive lean
    _stubWindAngle = 90f;
    _stubForwardVelocity = 10f;
    p.sailLeanAngle = 0f;
    p.sailDirectionDamping = 50f;
    var rotStarboard = p.GetRotationWithLean();
    Assert.That(p.sailLeanAngle, Is.GreaterThan(0f));
    Assert.That(rotStarboard, Is.Not.EqualTo(rig.SyncBody.rotation));

    // Port wind (270 deg), high velocity -> negative lean
    _stubWindAngle = 270f;
    _stubForwardVelocity = 10f;
    p.sailLeanAngle = 0f;
    p.GetRotationWithLean();
    Assert.That(p.sailLeanAngle, Is.LessThan(0f));

    // Low forward velocity (< 0.5f) lerps toward 0
    _stubForwardVelocity = 0.2f;
    var prevAngle = p.sailLeanAngle;
    p.GetRotationWithLean();
    Assert.That(Mathf.Abs(p.sailLeanAngle), Is.LessThanOrEqualTo(Mathf.Abs(prevAngle)));

    // Wind out of lean range (0 deg) lerps toward 0
    _stubWindAngle = 0f;
    _stubForwardVelocity = 10f;
    p.sailLeanAngle = 10f;
    p.GetRotationWithLean();
    Assert.That(p.sailLeanAngle, Is.LessThan(10f));
  }

  [Test]
  public void NonOwnerSync_AllClientsSync_TryAutoCleanup_AndForceEnableGPUInstancing()
  {
    var rig = CreateVehicleRig(persistentId: 507, ownerId: 999L); // not local session 100L
    var p = rig.Pieces;

    // Create local player onboard
    var playerGo = new GameObject("LocalPlayer");
    playerGo.SetActive(false);
    var player = playerGo.AddComponent<Player>();
    var playerZdo = CreateZdo(new ZDOID(100L, 77u), new Vector3(5f, 2f, 5f), owner: 100L);
    var playerNv = AttachZNetView(playerGo, playerZdo);
    var playerBody = AttachUninitialized<Rigidbody>(playerGo);
    playerBody.position = new Vector3(12f, 3f, 8f);
    SetField(playerNv, "m_body", playerBody);
    SetField(player, "m_nview", playerNv);
    typeof(Player).GetField("m_localPlayer", AnyMember)!.SetValue(null, player);
    rig.Onboard.m_localPlayers.Add(player);
    rig.Zdo.SetPosition(new Vector3(10f, 1f, 5f));

    // NonOwnerSync updates player ZDO offset, world pos, and ZNet reference position
    p.NonOwnerSync();
    Assert.That(playerZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero), Is.EqualTo(new Vector3(2f, 2f, 3f)));
    Assert.That(_stubLastReferencePos, Is.EqualTo(new Vector3(12f, 3f, 8f)));

    // Teleporting player is skipped
    typeof(Player).GetField("m_teleporting", AnyMember)!.SetValue(player, true);
    _stubLastReferencePos = Vector3.zero;
    p.NonOwnerSync();
    Assert.That(_stubLastReferencePos, Is.EqualTo(Vector3.zero));

    // TryAutoCleanupEmptyVehicle triggers when init complete, 0 pieces, elapsed >= grace period
    p.SetInitComplete();
    typeof(VehiclePiecesController).GetField("_initializedAtTime", AnyMember)!.SetValue(p, 0f);
    _unity.Registry.TimeSeconds = 500f;
    _unity.Registry.RealtimeSinceStartup = 500f;
    _stubRequestDestroyEmptyVehicleCalls = 0;
    p.AllClientsSync();
    Assert.That(_stubRequestDestroyEmptyVehicleCalls, Is.EqualTo(1));

    // Dedicated server skips AllClientsSync
    _stubIsDedicated = true;
    p.AllClientsSync();
    _stubIsDedicated = false;

    // KinematicSync skipped when rail vehicle non-owner managed by ZSyncTransform
    var railRig = CreateVehicleRig(persistentId: 508, isRail: true);
    var zsync = AttachUninitialized<VehicleZSyncTransform>(railRig.RootGo);
    typeof(VehicleZSyncTransform).GetProperty("IsManagingNonOwnerPiecesSync", AnyMember)
      ?.SetValue(zsync, true);
    typeof(VehicleZSyncTransform).GetField("<IsManagingNonOwnerPiecesSync>k__BackingField", AnyMember)
      ?.SetValue(zsync, true);
    railRig.Movement.zsyncTransform = zsync;
    railRig.Pieces.KinematicSync();
    Assert.That(_rbModule.GetOrCreateState(railRig.LocalBody).MoveCalls, Is.EqualTo(0));
  }
}
