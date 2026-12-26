using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Structs;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehiclePiecesControllerCoverageTests
{
  [Test]
  public void PendingPieces_AddInactive_StartActivate_AndCoroutine_WorkEndToEnd()
  {
    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.HasDebugPieces), true);
    var rig = CreateVehicleRig(persistentId: 701);
    var p = rig.Pieces;
    VehiclePiecesController.ActiveInstances[701] = p;

    // GetShipActiveInstances
    Assert.That(VehiclePiecesController.GetShipActiveInstances(null), Is.Null);
    Assert.That(VehiclePiecesController.GetShipActiveInstances(701), Is.Null);

    // AddInactivePiece when game unhealthy returns immediately
    _stubIsGameHealthy = false;
    var p1Go = new GameObject("Pending1");
    var p1Zdo = CreateZdo(new ZDOID(100L, 801u));
    var p1Nv = AttachZNetView(p1Go, p1Zdo);
    VehiclePiecesController.AddInactivePiece(701, p1Nv, p);
    Assert.That(p.m_pieces, Is.Empty);
    _stubIsGameHealthy = true;

    // AddInactivePiece with active instance activates directly
    VehiclePiecesController.AddInactivePiece(701, p1Nv, p);
    Assert.That(p.m_pieces, Does.Contain(p1Nv));

    // AddInactivePiece when vehicle not in ActiveInstances queues into m_pendingPieces and disables WearNTear
    VehiclePiecesController.ActiveInstances.Remove(701);
    var p2Go = new GameObject("Pending2");
    var p2Wnt = AttachUninitialized<WearNTear>(p2Go);
    p2Wnt.enabled = true;
    var p2Zdo = CreateZdo(new ZDOID(100L, 802u));
    var p2Nv = AttachZNetView(p2Go, p2Zdo);
    VehiclePiecesController.AddInactivePiece(701, p2Nv, null);
    Assert.That(p2Wnt.enabled, Is.False);
    Assert.That(VehiclePiecesController.m_pendingPieces[701], Does.Contain(p2Nv));

    // ActivatePendingPiecesCoroutine when init state != Complete exits early
    DrainCoroutine(p.ActivatePendingPiecesCoroutine());

    // Now set Complete and run coroutine -> activates p2Nv and completes
    p.SetInitComplete();
    VehiclePiecesController.ActiveInstances[701] = p;
    DrainCoroutine(p.ActivatePendingPiecesCoroutine());
    Assert.That(p.m_pieces, Does.Contain(p2Nv));
    Assert.That(p.PendingPiecesState, Is.EqualTo(PendingPieceStateEnum.Complete));
    Assert.That(p.IsInitialPieceActivationComplete, Is.True);
    Assert.That(p2Wnt.enabled, Is.True);

    // Second run with empty pending list still completes and requests bounds rebuild
    DrainCoroutine(p.ActivatePendingPiecesCoroutine());
    Assert.That(p.PendingPiecesState, Is.EqualTo(PendingPieceStateEnum.Complete));

    // Run with persistentId == 0 -> Failure
    SetField(rig.Manager, "_persistentZdoId", 0);
    rig.Manager.m_nview = null;
    DrainCoroutine(p.ActivatePendingPiecesCoroutine());
    Assert.That(p.PendingPiecesState, Is.EqualTo(PendingPieceStateEnum.Failure));
    rig.Manager.m_nview = rig.NetView;
    SetField(rig.Manager, "_persistentZdoId", 701);

    // Run with queued piece while coroutine active (_newPendingPiecesQueue re-run)
    var p3Go = new GameObject("Pending3");
    var p3Nv = AttachZNetView(p3Go, CreateZdo(new ZDOID(100L, 803u)));
    var p4Go = new GameObject("Pending4");
    var p4Nv = AttachZNetView(p4Go, CreateZdo(new ZDOID(100L, 804u)));
    VehiclePiecesController.m_pendingPieces[701] = new List<ZNetView> { p3Nv };

    var routine = p.ActivatePendingPiecesCoroutine();
    Assert.That(routine.MoveNext(), Is.True);
    // Simulate active coroutine so AddPendingPieceToActiveVehicle appends to _newPendingPiecesQueue
    typeof(VehiclePiecesController).GetField("_pendingPiecesCoroutine", AnyMember)!
      .SetValue(p, (Coroutine)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Coroutine)));
    p.AddPendingPieceToActiveVehicle(701, p4Nv);
    DrainCoroutine(routine);
    Assert.That(p.m_pieces, Does.Contain(p3Nv));
    Assert.That(p.m_pieces, Does.Contain(p4Nv));

    // ForceReset when Manager.m_nview becomes null mid-coroutine
    var p5Go = new GameObject("Pending5");
    var p5Nv = AttachZNetView(p5Go, CreateZdo(new ZDOID(100L, 805u)));
    VehiclePiecesController.m_pendingPieces[701] = new List<ZNetView> { p5Nv };
    var resetRoutine = p.ActivatePendingPiecesCoroutine();
    Assert.That(resetRoutine.MoveNext(), Is.True);
    rig.Manager.m_nview = null;
    DrainCoroutine(resetRoutine);
    Assert.That(p.PendingPiecesState, Is.EqualTo(PendingPieceStateEnum.ForceReset));
    rig.Manager.m_nview = rig.NetView;
  }

  [Test]
  public void TempPieces_AddInactive_Activate_Add_Remove_AndProperties_Work()
  {
    var rig = CreateVehicleRig(persistentId: 702);
    var p = rig.Pieces;
    VehiclePiecesController.ActiveInstances[702] = p;

    // TryInitTempPiece guards and valid path
    Assert.That(VehiclePiecesController.TryInitTempPiece(null!), Is.False);
    var noZdoNv = AttachZNetView(new GameObject("NoZdoTemp"), null);
    Assert.That(VehiclePiecesController.TryInitTempPiece(noZdoNv), Is.False);

    var tempGo = new GameObject("Cart");
    tempGo.transform.position = new Vector3(3f, 1f, 2f);
    var tempZdo = CreateZdo(new ZDOID(100L, 810u));
    var tempNv = AttachZNetView(tempGo, tempZdo);
    Assert.That(VehiclePiecesController.TryInitTempPiece(tempNv), Is.False); // no TempPieceParentId

    // AddTempParent & AddTempPieceProperties
    Assert.That(VehiclePiecesController.AddTempParent(tempNv, p.gameObject), Is.True);
    Assert.That(VehiclePiecesController.GetParentVehicleId(tempNv), Is.EqualTo(702));
    Assert.That(VehiclePiecesController.GetDynamicParentOffset(tempNv), Is.Not.EqualTo(Vector3.zero));
    Assert.That(VehiclePiecesController.GetParentVehicleId(null!), Is.EqualTo(0));
    Assert.That(VehiclePiecesController.GetDynamicParentOffset(null!), Is.EqualTo(Vector3.zero));

    // TryInitTempPiece now activates onto active vehicle
    Assert.That(VehiclePiecesController.TryInitTempPiece(tempNv), Is.True);
    Assert.That(p.m_tempPieces, Does.Contain(tempNv));

    // Queue pending temp piece when not in ActiveInstances, then ActivateTempPieces
    VehiclePiecesController.ActiveInstances.Remove(702);
    var temp2Go = new GameObject("Boar");
    var temp2Zdo = CreateZdo(new ZDOID(100L, 811u));
    temp2Zdo.Set(VehicleZdoVars.TempPieceParentId, 702);
    var temp2Nv = AttachZNetView(temp2Go, temp2Zdo);
    VehiclePiecesController.AddInactiveTempPiece(new ActivationPieceData(temp2Nv, 702, Vector3.zero));
    Assert.That(VehiclePiecesController.m_pendingTempPieces[702].Count, Is.EqualTo(1));

    // Also test mismatched vehicleId in ActivateTempPieces
    VehiclePiecesController.m_pendingTempPieces[702].Add(new ActivationPieceData(temp2Nv, 999, Vector3.zero));
    p.ActivateTempPieces();
    Assert.That(p.m_tempPieces, Does.Contain(temp2Nv));
    Assert.That(VehiclePiecesController.m_pendingTempPieces[702], Is.Empty);

    // AddTemporaryPiece skips properties for Player (non-swivel)
    var playerGo = new GameObject("TempPlayer");
    AttachUninitialized<Player>(playerGo);
    var playerNv = AttachZNetView(playerGo, CreateZdo(new ZDOID(100L, 812u)));
    p.AddTemporaryPiece(playerNv);
    Assert.That(p.m_tempPieces, Does.Contain(playerNv));

    // RemoveTempPiece cleans up parent, m_tempPieces, and m_dynamicObjects
    VehiclePiecesController.m_dynamicObjects[702] = new List<ZDOID> { tempZdo.m_uid };
    p.RemoveTempPiece(tempNv);
    Assert.That(p.m_tempPieces, Does.Not.Contain(tempNv));
    Assert.That(VehiclePiecesController.m_dynamicObjects[702], Does.Not.Contain(tempZdo.m_uid));
    Assert.That(tempGo.transform.parent, Is.Null);

    // RemoveTempPiece with bug condition (temp piece in m_prefabPieceDataItems) throws in DEBUG
    p.m_prefabPieceDataItems[temp2Go] = new PrefabPieceData { Prefab = temp2Go, AllColliders = new(), HullColliders = new() };
#if DEBUG
    Assert.Throws<Exception>(() => p.RemoveTempPiece(temp2Nv));
#else
    p.RemoveTempPiece(temp2Nv);
#endif
    Assert.That(p.m_prefabPieceDataItems.ContainsKey(temp2Go), Is.False);
  }

  [Test]
  public void TrySetPieceToParent_AndSpatialQueries_AndZdoRegistries_Work()
  {
    var rig = CreateVehicleRig(persistentId: 703);
    var p = rig.Pieces;
    VehiclePiecesController.ActiveInstances[703] = p;

    // TrySetPieceToParent(GameObject) branches
    var vvGo = new GameObject($"{PrefabNames.ValheimVehiclesPrefix}_Floor");
    p.TrySetPieceToParent(vvGo);
    Assert.That(vvGo.transform.parent, Is.SameAs(p.transform));

    var ramGo = new GameObject($"{PrefabNames.RamBladePrefix}_Top");
    p.TrySetPieceToParent(ramGo);
    Assert.That(ramGo.transform.parent, Is.SameAs(rig.RootGo.transform));

    var mastGo = new GameObject($"{PrefabNames.CustomMast}(Clone)");
    var mast = AttachUninitialized<MastComponent>(mastGo);
    var rotGo = new GameObject("MastRot");
    mast.m_rotationTransform = rotGo.transform;
    PatchSharedData.PlayerLastRayPiece = AttachUninitialized<Piece>(mastGo);
    var sailCreatorGo = new GameObject($"{PrefabNames.SailCreator}(Clone)");
    var prevRaftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    try
    {
      p.TrySetPieceToParent(sailCreatorGo);
      Assert.That(sailCreatorGo.transform.parent, Is.SameAs(rotGo.transform));
      PatchSharedData.PlayerLastRayPiece = null;

      // TrySetPieceToParent(ZNetView) for Tier1CustomSailName with SailParentIdHash
      var customSailGo = new GameObject($"{PrefabNames.Tier1CustomSailName}(Clone)");
      AttachUninitialized<SailComponent>(customSailGo);
      var customSailZdo = CreateZdo(new ZDOID(100L, 820u));
      customSailZdo.Set(SailComponent.SailParentIdHash, 42);
      var customSailNv = AttachZNetView(customSailGo, customSailZdo);
      p.TrySetPieceToParent(customSailNv);
      Assert.That(customSailGo.transform.parent, Is.Null);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftService);
    }

    // ActivatePiece bails on same object and removes vehicle data from ZDO
    rig.Zdo.Set(VehicleZdoVars.MBParentId, 703);
    p.ActivatePiece(rig.NetView);
    Assert.That(rig.Zdo.GetInt(VehicleZdoVars.MBParentId, 0), Is.EqualTo(0));

    // IsPointWithin, IsPointWithinEffectsArea, IsWithin
    _stubColliderBounds[rig.OnboardCollider] = new Bounds(Vector3.zero, Vector3.one * 10f);
    Assert.That(VehiclePiecesController.IsPointWithin(Vector3.zero, out var foundCtrl), Is.True);
    Assert.That(foundCtrl, Is.SameAs(p));
    Assert.That(VehiclePiecesController.IsPointWithin(new Vector3(50f, 0f, 0f), out _), Is.False);

    var fireGo = new GameObject("FireArea");
    var fireCol = fireGo.AddComponent<BoxCollider>();
    _stubColliderBounds[fireCol] = new Bounds(Vector3.zero, Vector3.one * 4f);
    var effectArea = AttachUninitialized<EffectArea>(fireGo);
    SetField(effectArea, "m_collider", fireCol);
    p.m_vehicleBurningEffectAreas[new ZDOID(1L, 821u)] = effectArea;
    Assert.That(VehiclePiecesController.IsPointWithinEffectsArea(Vector3.zero, out var foundArea), Is.True);
    Assert.That(foundArea, Is.SameAs(effectArea));
    Assert.That(VehiclePiecesController.IsPointWithinEffectsArea(new Vector3(4f, 0f, 0f), out _), Is.False);

    var rootPiecesGo = new GameObject("RootPieces");
    var rootPiecesCtrl = AttachUninitialized<VehiclePiecesController>(rootPiecesGo);
    var childGo = new GameObject("ChildOfRoot");
    childGo.transform.SetParent(rootPiecesGo.transform, false);
    Assert.That(VehiclePiecesController.IsWithin(childGo.transform, out var withinCtrl), Is.True);
    Assert.That(withinCtrl, Is.SameAs(rootPiecesCtrl));

    // InitZdo, RemoveZDO, GetParentID (including legacy MBParentHash), IsPieceOfVehicle, IsTempPieceOfVehicle
    var pieceZdo = CreateZdo(new ZDOID(100L, 830u));
    pieceZdo.Set(VehicleZdoVars.MBParentId, 703);
    pieceZdo.Set(VehicleZdoVars.TempPieceParentId, 703);
    VehiclePiecesController.InitZdo(pieceZdo);
    Assert.That(VehiclePiecesController.m_allPieces[703], Does.Contain(pieceZdo.m_uid));
    Assert.That(VehiclePiecesController.m_dynamicObjects[703], Does.Contain(pieceZdo.m_uid));
    Assert.That(VehiclePiecesController.IsPieceOfVehicle(pieceZdo, 703), Is.True);
    Assert.That(VehiclePiecesController.IsTempPieceOfVehicle(pieceZdo, 703), Is.True);

    VehiclePiecesController.RemoveZDO(pieceZdo);
    Assert.That(VehiclePiecesController.m_allPieces[703], Does.Not.Contain(pieceZdo.m_uid));
    Assert.That(VehiclePiecesController.m_dynamicObjects[703], Does.Not.Contain(pieceZdo.m_uid));

    // Ship prefab ignored by InitZdo / RemoveZDO
    var shipZdo = CreateZdo(new ZDOID(100L, 831u), prefabHash: PrefabNameHashes.WaterVehicleShip);
    VehiclePiecesController.InitZdo(shipZdo);
    VehiclePiecesController.RemoveZDO(shipZdo);

    // Legacy MBParentHash migration in GetParentID
    var legacyZdo = CreateZdo(new ZDOID(100L, 832u));
    legacyZdo.Set(VehicleZdoVars.MBParentHash, rig.Zdo.m_uid);
    var migratedId = VehiclePiecesController.GetParentID(legacyZdo);
    Assert.That(migratedId, Is.GreaterThan(0));
    Assert.That(legacyZdo.GetInt(VehicleZdoVars.MBParentId), Is.EqualTo(migratedId));
  }
}
