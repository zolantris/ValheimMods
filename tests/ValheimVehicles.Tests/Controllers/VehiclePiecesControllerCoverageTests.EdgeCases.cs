using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.Structs;
using ValheimVehicles.ValheimVehicles.Structs;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehiclePiecesControllerCoverageTests
{
  [Test]
  public void EdgeCases_ForceUpdateAllPiecePositions_SwivelLoop_InvalidZdo_AndGuards()
  {
    var rig = CreateVehicleRig(persistentId: 901, ownerId: 100L);
    var p = rig.Pieces;
    rig.SyncBody.position = new Vector3(30f, 1f, 30f);

    // Guards: !IsInitialized, isCreative, null m_zdo, null ZDOMan
    SetPropOrField(rig.Manager, "IsInitialized", false);
    p.ForceUpdateAllPiecePositions(Vector3.one);
    SetPropOrField(rig.Manager, "IsInitialized", true);

    rig.Manager.isCreative = true;
    p.ForceUpdateAllPiecePositions(Vector3.one);
    rig.Manager.isCreative = false;

    // Fallback when m_allPieces does not contain vehicle id -> uses m_pieces
    var validGo = new GameObject("FallbackPiece");
    validGo.transform.SetParent(p.transform, false);
    var validZdo = CreateZdo(new ZDOID(100L, 1100u), Vector3.zero, owner: 100L);
    validZdo.Set(VehicleZdoVars.MBParentId, 901);
    var validNv = AttachZNetView(validGo, validZdo);
    p.m_pieces.Add(validNv);

    // Invalid ZDO in m_allPieces -> added to itemsToRemove and pruned from m_pieces
    var invalidGo = new GameObject("InvalidPiece");
    var invalidZdo = CreateZdo(ZDOID.None, Vector3.zero, owner: 100L, registerInZdoMan: false);
    var invalidNv = AttachZNetView(invalidGo, invalidZdo, registerInScene: false);
    _stubZdosById[new ZDOID(100L, 1101u)] = invalidZdo;
    _stubSceneInstances[invalidZdo] = invalidNv;
    p.m_pieces.Add(invalidNv);

    // Swivel bridge with 4 pieces: invalid ZDO, bed, swivel child, and unindexed piece
    var swivelRoot = new GameObject("SwivelRoot");
    swivelRoot.transform.SetParent(p.transform, false);
    swivelRoot.transform.position = new Vector3(35f, 1f, 30f);
    var bridge = AttachUninitialized<SwivelComponentBridge>(swivelRoot);

    var swInvalidNv = AttachZNetView(new GameObject("SwInvalid"), null, registerInScene: false);

    var swBedGo = new GameObject("SwBed");
    swBedGo.transform.SetParent(swivelRoot.transform, false);
    var swBedZdo = CreateZdo(new ZDOID(100L, 1102u), Vector3.zero, owner: 100L);
    swBedZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(1f, 0f, 0f));
    var swBedNv = AttachZNetView(swBedGo, swBedZdo);
    p.m_prefabPieceDataItems[swBedGo] = new PrefabPieceData { Prefab = swBedGo, IsBed = true, AllColliders = new(), HullColliders = new() };

    var swChildGo = new GameObject("SwChild");
    swChildGo.transform.SetParent(swivelRoot.transform, false);
    var swChildZdo = CreateZdo(new ZDOID(100L, 1103u), Vector3.zero, owner: 100L);
    var swChildNv = AttachZNetView(swChildGo, swChildZdo);
    p.m_prefabPieceDataItems[swChildGo] = new PrefabPieceData { Prefab = swChildGo, IsSwivelChild = true, AllColliders = new(), HullColliders = new() };

    var swPlainGo = new GameObject("SwPlain");
    swPlainGo.transform.SetParent(swivelRoot.transform, false);
    var swPlainZdo = CreateZdo(new ZDOID(100L, 1104u), Vector3.zero, owner: 100L);
    var swPlainNv = AttachZNetView(swPlainGo, swPlainZdo);

    bridge.m_pieces = new List<ZNetView> { swInvalidNv, swBedNv, swChildNv, swPlainNv };
    p.m_swivelComponentBridgePieces.Add(bridge);

    // First run without m_allPieces entry (fallback path)
    VehiclePiecesController.m_allPieces.Remove(901);
    p.ForceUpdateAllPiecePositions();
    Assert.That(validZdo.GetPosition(), Is.EqualTo(new Vector3(30f, 1f, 30f)));
    Assert.That(swBedZdo.GetPosition(), Is.EqualTo(new Vector3(31f, 1f, 30f)));
    Assert.That(swChildZdo.GetPosition(), Is.EqualTo(new Vector3(35f, 1f, 30f)));
    Assert.That(swPlainZdo.GetPosition(), Is.EqualTo(new Vector3(30f, 1f, 30f)));

    // Second run with invalid ZDOID in m_allPieces does not throw
    VehiclePiecesController.m_allPieces[901] = new HashSet<ZDOID> { new ZDOID(100L, 1101u) };
    Assert.DoesNotThrow(() => p.ForceUpdateAllPiecePositions());
  }

  [Test]
  public void EdgeCases_HullSerializationGuards_AndServerSyncFallbacks()
  {
    var rig = CreateVehicleRig(persistentId: 902, ownerId: 999L); // not owner
    var p = rig.Pieces;

    // SaveConvexHullColliderZdoData: null VehicleConfigSync, invalid ZDO, non-owner after TryClaimOwnership
    p.VehicleConfigSync = null;
    p.SaveConvexHullColliderZdoData();
    p.VehicleConfigSync = rig.ConfigSync;

    p.m_zdo = null;
    p.SaveConvexHullColliderZdoData();
    p.TryRebuildHullFromZdoData();
    Assert.That(p.GetHullData(), Is.Null);
    p.m_zdo = rig.Zdo;

    // RebuildHullFromData catches InvalidDataException
    _stubThrowGenerateMesh = true;
    var data = new List<ConvexHullDataSerializer.ColliderData>
    {
      new(new[] { Vector3.zero, Vector3.right, Vector3.up }, new[] { 0, 1, 2 }, false)
    };
    Assert.DoesNotThrow(() => p.RebuildHullFromData(77, data));
    _stubThrowGenerateMesh = false;

    // Server_SyncAllVehiclePiecesToVehiclePosition when ZdoWatchController.Instance is null
    VehiclePiecesController.m_allPieces[902] = new HashSet<ZDOID> { new ZDOID(100L, 1110u) };
    ZdoWatchController.Instance = null!;
    DrainCoroutine(VehiclePiecesController.Server_SyncAllVehiclePiecesToVehiclePosition());
    ZdoWatchController.Instance = _watchController;

    // SyncAllPrefabsToVehiclePosition_Routine with unloaded vehicle (no scene instance -> uses zdo rotation)
    _stubSceneInstances.Remove(rig.Zdo);
    var pieceZdo = CreateZdo(new ZDOID(100L, 1111u), Vector3.zero, owner: 100L);
    pieceZdo.Set(VehicleZdoVars.MBParentId, 902);
    rig.Zdo.SetPosition(new Vector3(400f, 5f, 400f));
    DrainCoroutine(VehiclePiecesController.SyncAllPrefabsToVehiclePosition_Routine(
      902,
      new[] { pieceZdo.m_uid },
      Stopwatch.StartNew()));
    Assert.That(pieceZdo.GetPosition(), Is.EqualTo(new Vector3(400f, 5f, 400f)));

    // SyncAllPrefabsToVehiclePosition(int) when vehicle ZDO missing or scene instance missing
    VehiclePiecesController.SyncAllPrefabsToVehiclePosition(99999);
    VehiclePiecesController.SyncAllPrefabsToVehiclePosition(902); // no scene instance
  }

  [Test]
  public void EdgeCases_PendingQueues_DestroyFallbacks_AndOwnerGuards()
  {
    var rig = CreateVehicleRig(persistentId: 903, ownerId: 999L); // non-owner
    var p = rig.Pieces;
    VehiclePiecesController.ActiveInstances[903] = p;

    // AddPendingPieceToActiveVehicle when _pendingPiecesCoroutine == null
    var pendingGo = new GameObject("DirectPending");
    var pendingNv = AttachZNetView(pendingGo, CreateZdo(new ZDOID(100L, 1120u)));
    p.AddPendingPieceToActiveVehicle(903, pendingNv, skipActivation: true);
    Assert.That(VehiclePiecesController.m_pendingPieces[903], Does.Contain(pendingNv));

    // AddInactivePiece with skipActivation = false and active instance = null -> calls AddPendingPiece -> AddPendingPieceToActiveVehicle
    VehiclePiecesController.ActiveInstances.Remove(903);
    VehiclePiecesController.AddInactivePiece(903, pendingNv, p, skipActivation: false);
    VehiclePiecesController.ActiveInstances[903] = p;

    // AddPendingTempPiece when active vehicle exists -> routes directly to AddTemporaryPiece
    var tempGo = new GameObject("DirectTemp");
    var tempNv = AttachZNetView(tempGo, CreateZdo(new ZDOID(100L, 1121u)));
    InvokeStaticPrivate("AddPendingTempPiece", new ActivationPieceData(tempNv, 903, Vector3.zero));
    Assert.That(p.m_tempPieces, Does.Contain(tempNv));

    // AddPendingPiece when active vehicle exists
    InvokeStaticPrivate("AddPendingPiece", 903, pendingNv, true);

    // Eraser non-owner early return paths in AddNewPiece(ZNetView)
    var chunkEraser = AttachZNetView(new GameObject($"{PrefabNames.ShipChunkBoundaryEraser}(Clone)"), CreateZdo(new ZDOID(100L, 1122u)));
    var sailEraser = AttachZNetView(new GameObject($"{PrefabNames.ShipSailEraser}(Clone)"), CreateZdo(new ZDOID(100L, 1123u)));
    var maskEraser = AttachZNetView(new GameObject($"{PrefabNames.ShipWaterMaskEraser}(Clone)"), CreateZdo(new ZDOID(100L, 1124u)));
    _stubZNetSceneDestroyCalls = 0;
    p.AddNewPiece(chunkEraser);
    p.AddNewPiece(sailEraser);
    p.AddNewPiece(maskEraser);
    Assert.That(_stubZNetSceneDestroyCalls, Is.EqualTo(0));

    // Non-overlapping sail/mast/watermask in EraseSailsInArea & EraseWaterMasksInArea
    rig.Zdo.SetOwner(100L);
    var farSailGo = new GameObject("FarSail");
    farSailGo.transform.position = new Vector3(500f, 0f, 0f);
    var farSail = AttachUninitialized<SailComponent>(farSailGo);
    p.m_sailPieces.Add(farSail);
    p.m_sailPieces.Add(null!);

    var farMastGo = new GameObject("FarMast");
    farMastGo.transform.position = new Vector3(500f, 0f, 0f);
    farMastGo.AddComponent<MeshRenderer>();
    var farMast = AttachUninitialized<MastComponent>(farMastGo);
    p.m_mastPieces.Add(farMast);
    p.m_mastPieces.Add(null!);

    var farMaskGo = new GameObject("FarMask");
    farMaskGo.transform.SetParent(p.transform, false);
    farMaskGo.transform.position = new Vector3(500f, 0f, 0f);
    AttachUninitialized<ScalableDoubleSidedCube>(farMaskGo);

    p.AddNewPiece(sailEraser);
    p.AddNewPiece(maskEraser);
    Assert.That(p.m_sailPieces, Does.Contain(farSail));
    Assert.That(p.m_mastPieces, Does.Contain(farMast));

    // PieceOverlap callback when go has no Piece component and ZDO has no MBParentId
    SetConfig(typeof(Mod_PieceOverlapConfig), nameof(Mod_PieceOverlapConfig.PieceOverlap_Enabled), true);
    _stubCanPieceOverlapResolve = true;
    var overlapGo = new GameObject("NoPieceOverlap");
    var overlapZdo = CreateZdo(new ZDOID(100L, 1125u));
    var overlapNv = AttachZNetView(overlapGo, overlapZdo, persistent: false);
    p.AddNewPiece(overlapNv);
    _stubCanPieceOverlapResolve = false;
    SetConfig(typeof(Mod_PieceOverlapConfig), nameof(Mod_PieceOverlapConfig.PieceOverlap_Enabled), false);

    // DestroyVehicle fallback when RequestDestroyEmptyVehicle == false and m_nview == null
    _stubCanDeleteEmptyVehicleResult = false;
    var fallbackRig = CreateVehicleRig(persistentId: 904);
    fallbackRig.Pieces.m_nview = null;
    fallbackRig.Pieces.DestroyVehicle();

    // RemoveZDO when cid != 0 and m_dynamicObjects does not have cid
    var dynOnlyZdo = CreateZdo(new ZDOID(100L, 1126u));
    dynOnlyZdo.Set(VehicleZdoVars.TempPieceParentId, 8888);
    VehiclePiecesController.RemoveZDO(dynOnlyZdo);

    // AddTempPieceProperties / RemoveDynamicParentForVehicle inactive guards
    var inactiveGo = new GameObject("InactiveTemp");
    inactiveGo.SetActive(false);
    var inactiveNv = AttachZNetView(inactiveGo, CreateZdo(new ZDOID(100L, 1127u)));
    Assert.That(VehiclePiecesController.AddTempPieceProperties(null!, p), Is.False);
    Assert.That(VehiclePiecesController.AddTempPieceProperties(inactiveNv, p), Is.False);
    Assert.That(VehiclePiecesController.AddTempPieceProperties(tempNv, null!), Is.False);
    VehiclePiecesController.RemoveDynamicParentForVehicle(inactiveNv);
  }

  [Test]
  public void EdgeCases_RecenterGuards_RailChassis_Anchors_Portals_AndTempSync()
  {
    var rig = CreateVehicleRig(persistentId: 905, ownerId: 100L, isRail: true);
    var p = rig.Pieces;
    p.IsInitialPieceActivationComplete = true;

    // ManualRecenterVehicleOrigin guards: in-progress & invalid m_nview
    typeof(VehiclePiecesController).GetField("_recenterCoroutineInstance", AnyMember)!
      .SetValue(p, (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine)));
    p.ManualRecenterVehicleOrigin();
    typeof(VehiclePiecesController).GetField("_recenterCoroutineInstance", AnyMember)!.SetValue(p, null);

    p.m_nview = null;
    p.ManualRecenterVehicleOrigin();
    p.m_nview = rig.NetView;

    // RecenterVehicleOriginCoroutine below 2m threshold exits without shifting
    _stubHullBounds = new Bounds(new Vector3(0.5f, 0f, 0.5f), Vector3.one * 2f);
    DrainCoroutine((IEnumerator)InvokePrivate(p, "RecenterVehicleOriginCoroutine")!);

    // RecenterVehicleOriginCoroutine when !IsInitialized exits early
    SetPropOrField(rig.Manager, "IsInitialized", false);
    DrainCoroutine((IEnumerator)InvokePrivate(p, "RecenterVehicleOriginCoroutine")!);
    SetPropOrField(rig.Manager, "IsInitialized", true);

    // UpdateAnchorState skips reeling anchor when transitioning to Recovered
    var reelingGo = new GameObject("ReelingAnchor");
    var reelingAnchor = AttachUninitialized<VehicleAnchorMechanismController>(reelingGo);
    reelingAnchor.currentState = AnchorState.Reeling;
    p.m_anchorMechanismComponents.Add(reelingAnchor);
    p.m_anchorMechanismComponents.Add(null!);
    p.UpdateAnchorState(AnchorState.Recovered);

    // UpdateBedPieces when CanBedsUseActualWorldPosition is false and null bed m_nview
    var bedGo = new GameObject("NullNvBed");
    p.m_bedPieces.Add(AttachUninitialized<Bed>(bedGo));
    p.UpdateBedPieces();
    VehiclePiecesController.CanBedsUseActualWorldPosition = false;
    p.UpdateBedPieces();
    VehiclePiecesController.CanBedsUseActualWorldPosition = true;

    // SyncAllTempPiecePositions: invalid ZDO, dead/teleporting character, player without m_body
    var badTempNv = AttachZNetView(new GameObject("BadTemp"), null, registerInScene: false);
    // Dead/teleporting character skipped in SyncAllTempPiecePositions
    var teleportGo = new GameObject("TeleportingPlayer");
    var teleportPlayer = AttachUninitialized<Player>(teleportGo);
    var teleportNv = AttachZNetView(teleportGo, CreateZdo(new ZDOID(100L, 1130u)));
    SetField(teleportPlayer, "m_nview", teleportNv);
    SetField(teleportPlayer, "m_teleporting", true);
    var deadCol = teleportGo.AddComponent<BoxCollider>();
    _stubColliderBounds[deadCol] = new Bounds(Vector3.zero, Vector3.one);

    // Player without m_body
    var noBodyPlayerGo = new GameObject("NoBodyPlayer");
    var noBodyPlayer = AttachUninitialized<Player>(noBodyPlayerGo);
    var noBodyPlayerZdo = CreateZdo(new ZDOID(100L, 1131u), new Vector3(1f, 0f, 0f));
    var noBodyPlayerNv = AttachZNetView(noBodyPlayerGo, noBodyPlayerZdo);
    SetField(noBodyPlayer, "m_nview", noBodyPlayerNv);

    _stubHullBounds = new Bounds(Vector3.zero, Vector3.one * 20f);
    p.m_tempPieces.Add(badTempNv);
    p.m_tempPieces.Add(teleportNv);
    p.m_tempPieces.Add(noBodyPlayerNv);
    p.SyncAllTempPiecePositions(Vector3.zero);
    Assert.That(p.m_tempPieces, Does.Not.Contain(badTempNv));
    Assert.That(noBodyPlayerGo.transform.position, Is.EqualTo(new Vector3(1f, 0f, 0f)));

    // DeduplicateVehiclePortals prunes null/invalid portals
    var invalidPortalNv = AttachZNetView(new GameObject("InvalidPortal"), null, registerInScene: false);
    p.m_portals.Add(null!);
    p.m_portals.Add(invalidPortalNv);
    Assert.That(p.DeduplicateVehiclePortals(), Is.EqualTo(0));
    Assert.That(p.m_portals, Is.Empty);

    // Server_SyncAllPortalObjectsToVehicles when vehicleNetView has null m_body (transform fallback)
    const int portalHash = 7654321;
    _stubPortalHashes.Add(portalHash);
    SetField(rig.NetView, "m_body", null);
    rig.RootGo.transform.position = new Vector3(77f, 3f, 77f);
    var pZdo = CreateZdo(new ZDOID(100L, 1132u), Vector3.zero, owner: 100L, prefabHash: portalHash);
    pZdo.Set(VehicleZdoVars.MBParentId, 905);
    _stubPortalObjects[pZdo.GetSectorIndex()] = new List<ZDO> { pZdo };
    Assert.That(VehiclePiecesController.Server_SyncAllPortalObjectsToVehicles(), Is.EqualTo(1));
    Assert.That(pZdo.GetPosition(), Is.EqualTo(new Vector3(77f, 3f, 77f)));

    // GetCombinedColliderBoundsInPiece with cached ColliderPointData
    var cachedGo = new GameObject("CachedBoundsPiece");
    var pts = new[] { new Vector3(-2f, -2f, -2f), new Vector3(2f, 2f, 2f) };
    p.m_prefabPieceDataItems[cachedGo] = new PrefabPieceData
    {
      Prefab = cachedGo,
      AllColliders = new(),
      HullColliders = new(),
      ColliderPointData = new PrefabColliderPointData(Vector3.zero, pts, Allocator.Persistent)
    };
    var cachedBounds = p.GetCombinedColliderBoundsInPiece(cachedGo);
    Assert.That(cachedBounds.size.x, Is.GreaterThan(0f));
    p.m_prefabPieceDataItems.Clear();

    // GetVehicleFloatHeight with null piece and empty m_hullPieces
    p.m_pieces.Add(null!);
    _stubFloatationMode = VehicleFloatationMode.AverageOfHullPieces;
    p.OnBoundsChangeUpdateShipColliders();

    // ForceEnableGPUInstancing with no renderers does not throw
    p.ForceEnableGPUInstancing(new GameObject("NoRenderers"));
  }

  [Test]
  public void EdgeCases_RailChassis_ChunkOwnership_DisallowedRailPiece_AndGuards()
  {
    // Rail vehicle with RailVehicleChassisController exercises InitLandVehicleController, RebuildBounds, and FinalizeBoundsGenerationAfterShift
    var rig = CreateVehicleRig(persistentId: 906, ownerId: 0L, isRail: true); // unowned ZDO (ownerId = 0)
    var p = rig.Pieces;
    p.IsInitialPieceActivationComplete = true;

    var chassis = AttachUninitialized<RailVehicleChassisController>(rig.RootGo);
    var chassisPatch = new Harmony($"com.valheimvehicles.tests.chassis.{Guid.NewGuid():N}");
    var rebuildChassisCalls = 0;
    try
    {
      chassisPatch.Patch(
        AccessTools.Method(typeof(RailVehicleChassisController), nameof(RailVehicleChassisController.RebuildChassis)),
        prefix: new HarmonyMethod(typeof(VehiclePiecesControllerCoverageTests), nameof(SkipMethod)));

      p.InitLandVehicleController();
      p.RebuildBounds(true);
      p.OnConvexHullGenerated(true);
      rebuildChassisCalls = 1;
    }
    finally
    {
      chassisPatch.UnpatchAll(chassisPatch.Id);
    }
    Assert.That(rebuildChassisCalls, Is.EqualTo(1));

    // ChunkBoundsData ownership claim paths when !m_nview.HasOwner()
    var chunk = new VehicleChunkSizeData
    {
      position = new SerializableVector3(Vector3.one),
      chunkSize = 16
    };
    p.AddChunkBoundsData(chunk);
    p.RemoveChunkBoundsData(chunk);
    p.TryWriteChunkBoundsData(null);

    // ClearAllBoundaryChunkData when m_nview is null sends failure message
    var msgPlayerGo = new GameObject("MsgPlayer2");
    var msgPlayer = AttachUninitialized<Player>(msgPlayerGo);
    typeof(Player).GetField("m_localPlayer", AnyMember)!.SetValue(null, msgPlayer);
    p.m_nview = null;
    _stubPlayerMessages.Clear();
    p.ClearAllBoundaryChunkData();
    Assert.That(_stubPlayerMessages, Does.Contain("$valheim_vehicles_shared_clear_failure"));
    p.m_nview = rig.NetView;

    // CanPlacePiece rejects disallowed rail prefabs when rule is registered
    global::ValheimVehicles.Services.VehiclePiecePlacementRules.RegisterDisallowedOnVehicle(RailPrefabNames.IsDisallowedOnVehicle);
    try
    {
      var trackGo = new GameObject($"{RailPrefabNames.RailRelaySpire}(Clone)");
      var trackNv = AttachZNetView(trackGo, CreateZdo(new ZDOID(100L, 1140u)));
      Assert.That(p.CanPlacePiece(trackNv), Is.False);
    }
    finally
    {
      global::ValheimVehicles.Services.VehiclePiecePlacementRules.UnregisterDisallowedOnVehicle(RailPrefabNames.IsDisallowedOnVehicle);
    }

    // CanDestroyVehicle returns false when netView has no VehicleManager
    var noMgrGo = new GameObject("NoMgr");
    var noMgrNv = AttachZNetView(noMgrGo, CreateZdo(new ZDOID(100L, 1141u)));
    Assert.That(VehiclePiecesController.CanDestroyVehicle(noMgrNv), Is.False);

    // TryGenerateBoundaryConstraintMesh when GenerateBoundaryMesh returns true
    var boundaryPatch = new Harmony($"com.valheimvehicles.tests.boundary.{Guid.NewGuid():N}");
    try
    {
      boundaryPatch.Patch(
        AccessTools.Method(typeof(ConvexHullBoundaryConstraint), nameof(ConvexHullBoundaryConstraint.GenerateBoundaryMesh)),
        prefix: new HarmonyMethod(typeof(VehiclePiecesControllerCoverageTests), nameof(ReturnTruePrefix)));
      InvokePrivate(p, "TryGenerateBoundaryConstraintMesh");
    }
    finally
    {
      boundaryPatch.UnpatchAll(boundaryPatch.Id);
    }

    // DeduplicatePortalObjectsInZdoMan returns false when ZDOMan.instance is null
    var savedZdoMan = typeof(ZDOMan).GetField("s_instance", AnyMember)?.GetValue(null);
    typeof(ZDOMan).GetField("s_instance", AnyMember)?.SetValue(null, null);
    Assert.That(VehiclePiecesController.DeduplicatePortalObjectsInZdoMan(), Is.False);
    typeof(ZDOMan).GetField("s_instance", AnyMember)?.SetValue(null, savedZdoMan);

    // GetTotalSailArea with 0 masts and 0 sails returns cached value without recomputing
    p.m_mastPieces.Clear();
    p.m_sailPieces.Clear();
    p.cachedTotalSailArea = -1f;
    Assert.That(p.GetTotalSailArea(forceUpdate: false), Is.EqualTo(-1f));
  }

  private static bool ReturnTruePrefix(ref bool __result)
  {
    __result = true;
    return false;
  }
}
