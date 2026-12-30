using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;
using ValheimVehicles.ValheimVehicles.Components;
using ValheimVehicles.ValheimVehicles.Structs;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehiclePiecesControllerCoverageTests
{
  [Test]
  public void ConvexHullZdoData_SaveRebuildTryRebuild_AndLandControllerInit_Work()
  {
    var rig = CreateVehicleRig(persistentId: 851, ownerId: 100L);
    var p = rig.Pieces;

    // GetHullRevision: null zdo -> 0, int.MaxValue -> 0, normal -> value
    p.m_zdo = null;
    Assert.That(p.GetHullRevision(), Is.EqualTo(0));
    p.m_zdo = rig.Zdo;
    rig.Zdo.Set(VehicleZdoVars.VehicleConvexHullDataVersionHash, int.MaxValue);
    Assert.That(p.GetHullRevision(), Is.EqualTo(0));
    rig.Zdo.Set(VehicleZdoVars.VehicleConvexHullDataVersionHash, 4);
    Assert.That(p.GetHullRevision(), Is.EqualTo(4));

    // SaveConvexHullColliderZdoData increments revision and sends sync bounds
    _stubSerializedHullBytes = new byte[] { 10, 20, 30 };
    _stubSendSyncBoundsCalls = 0;
    p.SaveConvexHullColliderZdoData();
    Assert.That(p.m_lastConvexHullDataVersionHash, Is.EqualTo(5));
    Assert.That(_stubSendSyncBoundsCalls, Is.EqualTo(1));
    Assert.That(p.GetHullData(), Is.EqualTo(_stubSerializedHullBytes));

    // SaveConvexHullColliderZdoData catches InvalidDataException
    _stubThrowSerializeHull = true;
    Assert.DoesNotThrow(() => p.SaveConvexHullColliderZdoData());
    _stubThrowSerializeHull = false;

    // RebuildHullFromData skips same hash, rebuilds new hash
    var data = new List<ConvexHullDataSerializer.ColliderData>
    {
      new(new[] { Vector3.zero, Vector3.right, Vector3.up }, new[] { 0, 1, 2 }, false)
    };
    _stubGenerateMeshCalls = 0;
    p.RebuildHullFromData(5, data); // same hash -> skipped
    Assert.That(_stubGenerateMeshCalls, Is.EqualTo(0));
    p.RebuildHullFromData(6, data);
    Assert.That(p.m_lastConvexHullDataVersionHash, Is.EqualTo(6));

    // TryRebuildHullFromZdoData restores from ZDO when hash differs
    _stubDeserializedHullData = data;
    rig.Zdo.Set(VehicleZdoVars.VehicleConvexHullDataVersionHash, 9);
    p.TryRebuildHullFromZdoData();
    Assert.That(p.m_lastConvexHullDataVersionHash, Is.EqualTo(9));

    // TryRebuildHullFromZdoData catches InvalidDataException
    _stubThrowDeserializeHull = true;
    rig.Zdo.Set(VehicleZdoVars.VehicleConvexHullDataVersionHash, 10);
    Assert.DoesNotThrow(() => p.TryRebuildHullFromZdoData());
    _stubThrowDeserializeHull = false;

    // OnConvexHullColliderZdoDataChange updates bounds and colliders
    p.OnConvexHullColliderZdoDataChange();
    Assert.That(_stubPostGenerateCalls, Is.GreaterThanOrEqualTo(1));

    // InitLandVehicleController: normal, exception catch, and rail chassis
    p.LandMovementController = AttachUninitialized<VehicleLandMovementController>(rig.RootGo);
    _stubLandInitCalls = 0;
    p.InitLandVehicleController();
    Assert.That(_stubLandInitCalls, Is.EqualTo(1));

    _stubThrowLandInit = true;
    Assert.DoesNotThrow(() => p.InitLandVehicleController());
    _stubThrowLandInit = false;
  }

  [Test]
  public void OriginRecenter_OnVehicleCenterShift_AndManualRecenter_Work()
  {
    var rig = CreateVehicleRig(persistentId: 852, ownerId: 100L);
    var p = rig.Pieces;

    var pieceGo = new GameObject("ShiftedPiece");
    pieceGo.transform.SetParent(p.transform, false);
    pieceGo.transform.localPosition = new Vector3(10f, 0f, 4f);
    var pieceZdo = CreateZdo(new ZDOID(100L, 970u), Vector3.zero, owner: 100L);
    pieceZdo.Set(VehicleZdoVars.MBParentId, 852);
    pieceZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(10f, 0f, 4f));
    var pieceNv = AttachZNetView(pieceGo, pieceZdo);
    p.m_pieces.Add(pieceNv);
    VehiclePiecesController.m_allPieces[852] = new HashSet<ZDOID> { pieceZdo.m_uid };

    // OnVehicleCenterShift subtracts offset from piece MBPositionHash
    p.OnVehicleCenterShift(new Vector3(2f, 0f, 1f));
    Assert.That(pieceZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero), Is.EqualTo(new Vector3(8f, 0f, 3f)));

    // ManualRecenterVehicleOrigin runs RecenterVehicleOriginCoroutine
    _stubHullBounds = new Bounds(new Vector3(6f, 1f, 0f), Vector3.one * 4f);
    rig.SyncBody.position = new Vector3(20f, 0f, 20f);
    p.ManualRecenterVehicleOrigin();

    // Also directly step RecenterVehicleOriginCoroutine to verify ZDO shift
    var routine = (IEnumerator)InvokePrivate(p, "RecenterVehicleOriginCoroutine")!;
    DrainCoroutine(routine);
    Assert.That(pieceZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero), Is.EqualTo(new Vector3(4f, 0f, 4f)));
    Assert.That(rig.Zdo.GetPosition(), Is.EqualTo(new Vector3(26f, 0f, 20f)));

    // Guard when not owner
    rig.Zdo.SetOwner(999L);
    p.ManualRecenterVehicleOrigin();
    rig.Zdo.SetOwner(100L);
  }

  [Test]
  public void RebuildBounds_OnConvexHullGenerated_FloatHeight_Wake_AndColliders_Work()
  {
    var rig = CreateVehicleRig(persistentId: 853, ownerId: 100L);
    var p = rig.Pieces;
    p.IsInitialPieceActivationComplete = true;
    SetConfig(typeof(RenderingConfig), nameof(RenderingConfig.EnableVehicleClusterMeshRendering), true);
    SetConfig(typeof(RenderingConfig), nameof(RenderingConfig.ClusterRenderingPieceThreshold), 1);

    // Add a valid piece + a stale piece + a ram
    var pieceGo = new GameObject("HullPiece");
    pieceGo.transform.SetParent(p.transform, false);
    pieceGo.transform.localPosition = new Vector3(0f, 2f, 0f);
    pieceGo.AddComponent<BoxCollider>();
    var pieceNv = AttachZNetView(pieceGo, CreateZdo(new ZDOID(100L, 980u)));
    p.m_pieces.Add(pieceNv);
    p.m_hullPieces.Add(pieceNv);
    p.m_prefabPieceDataItems[pieceGo] = new PrefabPieceData
    {
      Prefab = pieceGo,
      AllColliders = new List<Collider> { pieceGo.GetComponent<BoxCollider>() },
      HullColliders = new List<Collider>(),
      ColliderPointData = new PrefabColliderPointData(Vector3.zero, new[]
      {
        new Vector3(-1,-1,-1), new Vector3(1,-1,-1), new Vector3(-1,1,-1), new Vector3(1,1,-1),
        new Vector3(-1,-1,1), new Vector3(1,-1,1), new Vector3(-1,1,1), new Vector3(1,1,1)
      }, Allocator.Persistent)
    };

    var staleGo = new GameObject("StaleDetached");
    var staleNv = AttachZNetView(staleGo, CreateZdo(new ZDOID(100L, 981u)));
    p.m_pieces.Add(staleNv);

    var staleTempGo = new GameObject("StaleTempDetached");
    var staleTempNv = AttachZNetView(staleTempGo, CreateZdo(new ZDOID(100L, 982u)));
    p.m_tempPieces.Add(staleTempNv);

    // Attach ram to movement controller
    var ramAoe = AttachUninitialized<VehicleRamAoe>(rig.RootGo);
    rig.Movement.vehicleRam = ramAoe;

    // RebuildBounds (read-only ZDO path when convex hull initialized & not stable)
    _stubIsConvexHullInitialized = true;
    p.RebuildBounds(true);
    Assert.That(p.m_pieces, Does.Not.Contain(staleNv));
    Assert.That(p.m_tempPieces, Does.Not.Contain(staleTempNv));
    Assert.That(_stubOnBoundsRebuildStartCalls, Is.GreaterThanOrEqualTo(1));

    // ForceRebuildBounds (full rebuild path)
    _stubIsConvexHullInitialized = false;
    p.ForceRebuildBounds();

    // OnConvexHullGenerated(false) requests rebuild
    p.OnConvexHullGenerated(false);

    // OnConvexHullGenerated(true) runs full pipeline including cluster meshes, onboard, ram, colliders
    _stubOnBoundsRebuildCalls = 0;
    _stubRegisterRamCollidersCalls = 0;
    _stubUpdateRamCacheCalls = 0;
    _stubGenerateCombinedMeshesCalls = 0;
    p.OnConvexHullGenerated(true);
    Assert.That(_stubOnBoundsRebuildCalls, Is.EqualTo(1));
    Assert.That(_stubRegisterRamCollidersCalls, Is.EqualTo(1));
    Assert.That(_stubUpdateRamCacheCalls, Is.EqualTo(1));
    Assert.That(_stubGenerateCombinedMeshesCalls, Is.EqualTo(1));

    // Exception in GenerateCombinedMeshes is caught cleanly
    _stubThrowCombinedMeshes = true;
    Assert.DoesNotThrow(() => p.OnConvexHullGenerated(true));
    _stubThrowCombinedMeshes = false;

    // Exercise all VehicleFloatationMode modes via OnBoundsChangeUpdateShipColliders
    foreach (VehicleFloatationMode mode in Enum.GetValues(typeof(VehicleFloatationMode)))
    {
      _stubFloatationMode = mode;
      p.OnBoundsChangeUpdateShipColliders();
    }

    // Null FloatCollider guard
    p.FloatCollider = null;
    p.OnBoundsChangeUpdateShipColliders();
    p.FloatCollider = rig.FloatCollider;

    // RotateVehicleForwardPosition: water vehicle vs land vehicle
    var wheelGo = new GameObject("Wheel");
    wheelGo.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
    var wheel = AttachUninitialized<SteeringWheelComponent>(wheelGo);
    var wheelZdo = CreateZdo(new ZDOID(100L, 983u));
    AttachZNetView(wheelGo, wheelZdo);
    p._steeringWheelPiece = wheel;
    _stubUpdateShipDirectionCalls = 0;
    InvokePrivate(p, "RotateVehicleForwardPosition");
    Assert.That(_stubUpdateShipDirectionCalls, Is.EqualTo(1));

    typeof(VehicleManager).GetField("m_isLandVehicle", AnyMember)?.SetValue(rig.Manager, true);
    InvokePrivate(p, "RotateVehicleForwardPosition");
    Assert.That(wheelGo.transform.localRotation, Is.EqualTo(Quaternion.identity));
    typeof(VehicleManager).GetField("m_isLandVehicle", AnyMember)?.SetValue(rig.Manager, false);

    // SetShipWakeBounds with null firstRudder and valid rudder
    rig.Manager.ShipEffectsObj = new GameObject("ShipEffects");
    p.m_rudderPieces.Add(null!);
    InvokePrivate(p, "SetShipWakeBounds");
    p.m_rudderPieces.Clear();
    var rudderGo = new GameObject("Rudder");
    rudderGo.transform.localPosition = new Vector3(1f, 0f, -3f);
    p.m_rudderPieces.Add(AttachUninitialized<RudderComponent>(rudderGo));
    InvokePrivate(p, "SetShipWakeBounds");
    Assert.That(rig.Manager.ShipEffectsObj.transform.localPosition.z, Is.EqualTo(-3f).Within(0.01f));

    p.m_prefabPieceDataItems.Clear();
  }

  [Test]
  public void ChunkBoundsData_ClearWriteReadRemoveAdd_AndBoundaryConstraints_Work()
  {
    var rig = CreateVehicleRig(persistentId: 854, ownerId: 100L);
    var p = rig.Pieces;

    var playerGo = new GameObject("MsgPlayer");
    playerGo.SetActive(false);
    var player = playerGo.AddComponent<Player>();
    typeof(Player).GetField("m_localPlayer", AnyMember)!.SetValue(null, player);

    // ClearAllBoundaryChunkData when empty sends failure message
    _stubPlayerMessages.Clear();
    p.ClearAllBoundaryChunkData();
    Assert.That(_stubPlayerMessages, Does.Contain("$valheim_vehicles_shared_clear_failure"));

    // AddChunkBoundsData + ReadChunkBoundsData round-trip
    var chunk = new VehicleChunkSizeData
    {
      position = new SerializableVector3(new Vector3(1f, 2f, 3f)),
      chunkSize = 16
    };
    p.AddChunkBoundsData(chunk);
    var readBack = VehiclePiecesController.ReadChunkBoundsData(rig.Zdo);
    Assert.That(readBack.Count, Is.EqualTo(1));

    // UpdateChunkBoundsData populates HullBoundaryConstraint
    p.UpdateChunkBoundsData(canRebuildBounds: false);
    Assert.That(p.HullBoundaryConstraint.cachedChunkSizeDataItems.Count, Is.EqualTo(1));

    // ApplyBoundaryConstraints
    var pts = new List<Vector3> { new(100f, 100f, 100f) };
    var constrained = (List<Vector3>)InvokePrivate(p, "ApplyBoundaryConstraints", pts)!;
    Assert.That(constrained.Count, Is.EqualTo(1));

    // RemoveChunkBoundsData
    p.RemoveChunkBoundsData(chunk);
    Assert.That(VehiclePiecesController.ReadChunkBoundsData(rig.Zdo).Count, Is.EqualTo(0));

    // ClearAllBoundaryChunkData with existing data + hull data sends success message
    p.AddChunkBoundsData(chunk);
    rig.Zdo.Set(VehicleZdoVars.VehicleConvexHullData, new byte[] { 1, 2, 3 });
    _stubPlayerMessages.Clear();
    p.ClearAllBoundaryChunkData();
    Assert.That(_stubPlayerMessages.Exists(m => m.Contains("$valheim_vehicles_shared_clear_success")), Is.True);
  }

  [Test]
  public void Sails_Anchors_Colliders_BoundsHelpers_AndGeometryStable_Work()
  {
    var rig = CreateVehicleRig(persistentId: 855, ownerId: 100L);
    var p = rig.Pieces;

    // GetTotalSailArea across all 4 mast tiers + custom sail + destroyed mast pruning
    var m1 = new GameObject($"{PrefabNames.Tier1RaftMastName}(Clone)");
    var m2 = new GameObject($"{PrefabNames.Tier2RaftMastName}(Clone)");
    var m3 = new GameObject($"{PrefabNames.Tier3RaftMastName}(Clone)");
    var m4 = new GameObject($"{PrefabNames.Tier4RaftMastName}(Clone)");
    p.m_mastPieces.Add(AttachUninitialized<MastComponent>(m1));
    p.m_mastPieces.Add(AttachUninitialized<MastComponent>(m2));
    p.m_mastPieces.Add(AttachUninitialized<MastComponent>(m3));
    p.m_mastPieces.Add(AttachUninitialized<MastComponent>(m4));
    p.m_mastPieces.Add(null!);

    var customSailGo = new GameObject("CustomSail");
    customSailGo.transform.SetParent(p.transform, false);
    AttachUninitialized<SailComponent>(customSailGo);

    p.ResetSailCachedValues();
    var prevRaftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    float totalArea;
    try
    {
      totalArea = p.GetTotalSailArea(forceUpdate: true);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftService);
    }
    // 5 + 10 + 15 + 20 + 12.5 = 62.5
    Assert.That(totalArea, Is.EqualTo(62.5f).Within(0.01f));
    Assert.That(p.numberOfTier1Sails, Is.EqualTo(1));
    Assert.That(p.numberOfTier2Sails, Is.EqualTo(1));
    Assert.That(p.numberOfTier3Sails, Is.EqualTo(1));
    Assert.That(p.numberOfTier4Sails, Is.EqualTo(1));

    // Cached sail area returned on subsequent call
    Assert.That(p.GetTotalSailArea(forceUpdate: false), Is.EqualTo(62.5f).Within(0.01f));

    // GetSailingForce computes positive bounded force and respects cache
    var force = p.GetSailingForce();
    Assert.That(force, Is.GreaterThan(0f));
    p.cachedSailForce = 7.5f;
    Assert.That(p.GetSailingForce(), Is.EqualTo(7.5f));

    // UpdateAnchorState updates anchor components and steering wheel
    var prevRaftForAnchor = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    try
    {
      var anchorGo = new GameObject("AnchorComp");
      var anchorComp = AttachUninitialized<VehicleAnchorMechanismController>(anchorGo);
      anchorComp.currentState = AnchorState.Idle;
      p.m_anchorMechanismComponents.Add(anchorComp);
      p.InitAnchorComponent(anchorComp);
      Assert.That(anchorComp.MovementController, Is.SameAs(rig.Movement));

      var wheelGo = new GameObject("WheelForAnchor");
      p._steeringWheelPiece = AttachUninitialized<SteeringWheelComponent>(wheelGo);
      var hoverText = AttachUninitialized<HoverFadeText>(wheelGo);
      typeof(HoverFadeText)
        .GetField("UpdateTextCoroutine", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
        .SetValue(hoverText, new global::Zolantris.ModUtils.CoroutineHandle(hoverText));
      p._steeringWheelPiece.steeringWheelHoverText = hoverText;
      p.UpdateAnchorState(AnchorState.Anchored);
      p.UpdateAnchorState(AnchorState.Anchored); // same state is no-op
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftForAnchor);
    }

    // Ignore collider helpers & Camera collision
    p.DebouncedIgnoreAllVehicleColliders();
    p.IgnoreAllVehicleColliders();

    var charGo = new GameObject("CharWithTread");
    AttachUninitialized<Character>(charGo);
    var treadGo = new GameObject("tread_wheel");
    treadGo.transform.SetParent(charGo.transform, false);
    var treadCol = treadGo.AddComponent<BoxCollider>();
    p.IgnoreAllVehicleCollidersForGameObjectChildren(treadGo);

    var targetNv = AttachZNetView(treadGo, CreateZdo(new ZDOID(100L, 990u)));
    p.m_anchorPieces.Add(targetNv);
    p.m_anchorPieces.Add(null!);
    p.m_ramPieces.Add(targetNv);
    p.IgnoreCollidersForAnchorPieces(targetNv);
    p.IgnoreCollidersForRamPieces(targetNv);

    var camGo = new GameObject("MainCam");
    camGo.AddComponent<BoxCollider>();
    _stubMainCamera = AttachUninitialized<Camera>(camGo);
    p.IgnoreCameraCollision(new List<Collider> { treadCol, null! });
    _stubMainCamera = null;

    // Geometry / Bounds helpers
    Assert.Throws<ArgumentNullException>(() => VehiclePiecesController.TransformColliderGlobalBoundsToLocal(null!));
    var localBounds = VehiclePiecesController.TransformColliderGlobalBoundsToLocal(treadCol);
    Assert.That(localBounds.size.x, Is.GreaterThan(0f));
    Assert.That(VehiclePiecesController.Reciprocal(new Vector3(2f, 0f, 4f)), Is.EqualTo(new Vector3(0.5f, 0f, 0.25f)));

    var combinedBounds = p.GetCombinedColliderBoundsInPiece(treadGo);
    Assert.That(combinedBounds.size.x, Is.GreaterThan(0f));

    var encBounds = p.EncapsulateBounds(treadGo, new Bounds(Vector3.zero, Vector3.one));
    Assert.That(encBounds.size.x, Is.GreaterThanOrEqualTo(1f));

    var keelGo = new GameObject($"{PrefabNames.KeelColliderPrefix}_Test");
    var keelBounds = p.EncapsulateBounds(keelGo, new Bounds(Vector3.zero, Vector3.one));
    Assert.That(keelBounds.size, Is.EqualTo(Vector3.one));

    Assert.That(p.IsExcludedBoundsItem("wood_floor"), Is.EqualTo(global::ValheimVehicles.Services.VehiclePiecesCore.IsExcludedBoundsItem("wood_floor")));
    p.CalculateFurthestPointsOnMeshes();
    p.IsGeometryStable();
#if DEBUG
    p.RPC_GenerateMeshCollider();
#endif
  }
}
