using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehiclePiecesControllerCoverageTests
{
  [Test]
  public void ServerSync_AndSyncAllPrefabs_MovePiecesAndPruneForeignZdos()
  {
    var rig = CreateVehicleRig(persistentId: 801, ownerId: 100L);
    rig.SyncBody.position = new Vector3(100f, 5f, 100f);
    rig.Zdo.SetPosition(new Vector3(100f, 5f, 100f));

    var validPieceZdo = CreateZdo(new ZDOID(100L, 901u), Vector3.zero, owner: 100L);
    validPieceZdo.Set(VehicleZdoVars.MBParentId, 801);
    validPieceZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(1f, 0f, 0f));

    var foreignZdo = CreateZdo(new ZDOID(100L, 902u), Vector3.zero, owner: 100L);
    foreignZdo.Set(VehicleZdoVars.MBParentId, 999);

    const int portalHash = 1234567;
    _stubPortalHashes.Add(portalHash);
    var portalZdo = CreateZdo(new ZDOID(100L, 903u), Vector3.zero, owner: 100L, prefabHash: portalHash);
    portalZdo.Set(VehicleZdoVars.MBParentId, 801);

    VehiclePiecesController.m_allPieces[801] = new HashSet<ZDOID>
    {
      validPieceZdo.m_uid,
      foreignZdo.m_uid,
      portalZdo.m_uid
    };

    // Run Server_SyncAllVehiclePiecesToVehiclePosition coroutine
    SetZNetIsServer(true);
    DrainCoroutine(VehiclePiecesController.Server_SyncAllVehiclePiecesToVehiclePosition());
    Assert.That(validPieceZdo.GetPosition(), Is.EqualTo(new Vector3(100f, 5f, 100f)));
    Assert.That(VehiclePiecesController.m_allPieces[801], Does.Not.Contain(foreignZdo.m_uid));
    // Portal was skipped by piece sync
    Assert.That(portalZdo.GetPosition(), Is.EqualTo(Vector3.zero));

    // Direct static SyncAllPrefabsToVehiclePosition(int)
    validPieceZdo.SetPosition(Vector3.zero);
    VehiclePiecesController.CanUseActualPiecePosition = true;
    VehiclePiecesController.SyncAllPrefabsToVehiclePosition(801);
    Assert.That(validPieceZdo.GetPosition(), Is.EqualTo(new Vector3(101f, 5f, 100f)));
    VehiclePiecesController.CanUseActualPiecePosition = false;

    // SetPrefabWorldPosition guards
    VehiclePiecesController.SetPrefabWorldPosition(null, Vector3.one);
    VehiclePiecesController.SetPrefabWorldPosition(CreateZdo(ZDOID.None, registerInZdoMan: false), Vector3.one);
  }

  [Test]
  public void ServerUpdaters_PendingResyncWatcher_AndStrandedPieceResync_Work()
  {
    var rig = CreateVehicleRig(persistentId: 802, ownerId: 100L);
    rig.Zdo.SetPosition(new Vector3(300f, 10f, 300f));

    // StartServerUpdaters & StartPendingPieceResyncWatcher
    SetZNetIsServer(true);
    VehiclePiecesController.StartServerUpdaters();
    VehiclePiecesController.StartPendingPieceResyncWatcher();

    // IsServerInstance / IsDedicatedServerInstance
    Assert.That(VehiclePiecesController.IsServerInstance(), Is.True);
    _stubIsDedicated = true;
    _stubIsSinglePlayer = false;
    Assert.That(VehiclePiecesController.IsDedicatedServerInstance(), Is.True);
    _stubIsSinglePlayer = true;
    Assert.That(VehiclePiecesController.IsDedicatedServerInstance(), Is.False);
    _stubIsDedicated = false;
    _stubIsSinglePlayer = false;

    // TryResyncStrandedLoadedPiece: parent NOT in ActiveInstances -> relocates piece
    var strandedGo = new GameObject("StrandedPiece");
    strandedGo.transform.position = Vector3.zero;
    var strandedZdo = CreateZdo(new ZDOID(100L, 910u), Vector3.zero, owner: 100L);
    strandedZdo.Set(VehicleZdoVars.MBParentId, 802);
    var strandedNv = AttachZNetView(strandedGo, strandedZdo);

    Assert.That(VehiclePiecesController.TryResyncStrandedLoadedPiece(802, strandedNv, strandedZdo), Is.True);
    Assert.That(strandedZdo.GetPosition(), Is.EqualTo(new Vector3(300f, 10f, 300f)));
    Assert.That(strandedGo.transform.position, Is.EqualTo(new Vector3(300f, 10f, 300f)));

    // Portal stranded piece migrates portal sector
    const int portalHash = 1234567;
    _stubPortalHashes.Add(portalHash);
    var strandedPortalGo = new GameObject("StrandedPortal");
    var strandedPortalZdo = CreateZdo(new ZDOID(100L, 911u), Vector3.zero, owner: 100L, prefabHash: portalHash);
    strandedPortalZdo.Set(VehicleZdoVars.MBParentId, 802);
    var strandedPortalNv = AttachZNetView(strandedPortalGo, strandedPortalZdo);
    Assert.That(VehiclePiecesController.TryResyncStrandedLoadedPiece(802, strandedPortalNv, strandedPortalZdo), Is.True);
    Assert.That(strandedPortalZdo.GetPosition(), Is.EqualTo(new Vector3(300f, 10f, 300f)));

    // When parent IS active -> returns false
    VehiclePiecesController.ActiveInstances[802] = rig.Pieces;
    strandedZdo.SetPosition(Vector3.zero);
    Assert.That(VehiclePiecesController.TryResyncStrandedLoadedPiece(802, strandedNv, strandedZdo), Is.False);
    VehiclePiecesController.ActiveInstances.Remove(802);

    // Step PendingPieceResyncWatcherWorker once
    VehiclePiecesController.m_pendingPieces[802] = new List<ZNetView> { strandedNv, null! };
    var watcher = (IEnumerator)InvokeStaticPrivate("PendingPieceResyncWatcherWorker")!;
    Assert.That(watcher.MoveNext(), Is.True);
    Assert.That(watcher.MoveNext(), Is.True);
    Assert.That(strandedZdo.GetPosition(), Is.EqualTo(new Vector3(300f, 10f, 300f)));

    // Step UpdatePiecesInEachSectorWorker and UpdatePortalsInEachSectorWorker
    var piecesWorker = VehiclePiecesController.UpdatePiecesInEachSectorWorker();
    Assert.That(piecesWorker.MoveNext(), Is.True);
    var portalsWorker = VehiclePiecesController.UpdatePortalsInEachSectorWorker();
    Assert.That(portalsWorker.MoveNext(), Is.True);
    SetZNetIsServer(false);
    DrainCoroutine(piecesWorker, 5);
    DrainCoroutine(portalsWorker, 5);
    SetZNetIsServer(true);
  }

  [Test]
  public void PieceManifest_SaveHydrateAndFlush_WorkRoundTrip()
  {
    var rig = CreateVehicleRig(persistentId: 803, ownerId: 100L);
    var pieceUid = new ZDOID(100L, 920u);
    var pieceZdo = CreateZdo(pieceUid, Vector3.zero, owner: 100L);
    pieceZdo.Set(VehicleZdoVars.MBParentId, 803);

    // InitZdo marks manifest dirty
    VehiclePiecesController.InitZdo(pieceZdo);
    VehiclePiecesController.FlushDirtyPieceManifests();

    // Clear m_allPieces and hydrate back from vehicle ZDO
    VehiclePiecesController.m_allPieces.Clear();
    var hydrated = VehiclePiecesController.HydratePieceManifestFromVehicleZdo(803, rig.Zdo);
    Assert.That(hydrated, Is.EqualTo(1));
    Assert.That(VehiclePiecesController.m_allPieces[803], Does.Contain(pieceUid));

    // SavePieceManifestToVehicleZdo when vehicle has no entry writes empty manifest
    VehiclePiecesController.m_allPieces.Clear();
    VehiclePiecesController.SavePieceManifestToVehicleZdo(803, rig.Zdo);
    Assert.That(VehiclePiecesController.HydratePieceManifestFromVehicleZdo(803, rig.Zdo), Is.EqualTo(0));
  }

  [Test]
  public void Portals_ServerSync_InstanceSync_Migrate_AndDeduplicate_Work()
  {
    var rig = CreateVehicleRig(persistentId: 804, ownerId: 100L);
    var p = rig.Pieces;
    VehiclePiecesController.ActiveInstances[804] = p;
    rig.SyncBody.position = new Vector3(200f, 5f, 200f);
    rig.Zdo.SetPosition(new Vector3(200f, 5f, 200f));

    const int portalHash = 1234567;
    _stubPortalHashes.Add(portalHash);

    // Portal 1 + duplicate Portal 2 at same local position & tag
    var portal1Go = new GameObject("Portal1");
    portal1Go.transform.position = new Vector3(201f, 5f, 200f);
    var portal1Zdo = CreateZdo(new ZDOID(100L, 930u), Vector3.zero, owner: 100L, prefabHash: portalHash);
    portal1Zdo.Set(VehicleZdoVars.MBParentId, 804);
    portal1Zdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(1f, 0f, 0f));
    portal1Zdo.Set(ZDOVars.s_tag, "Home");
    var portal1Nv = AttachZNetView(portal1Go, portal1Zdo);

    var portal2Go = new GameObject("Portal2");
    portal2Go.transform.position = new Vector3(201f, 5f, 200f);
    var portal2Zdo = CreateZdo(new ZDOID(100L, 931u), Vector3.zero, owner: 100L, prefabHash: portalHash);
    portal2Zdo.Set(VehicleZdoVars.MBParentId, 804);
    portal2Zdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(1f, 0f, 0f));
    portal2Zdo.Set(ZDOVars.s_tag, "Home");
    var portal2Nv = AttachZNetView(portal2Go, portal2Zdo);

    var oldSector = portal1Zdo.GetSectorIndex();
    _stubPortalObjects[oldSector] = new List<ZDO> { portal1Zdo, portal1Zdo, portal2Zdo };

    // Server_SyncAllPortalObjectsToVehicles moves both portals to target world pos
    var synced = VehiclePiecesController.Server_SyncAllPortalObjectsToVehicles();
    Assert.That(synced, Is.GreaterThanOrEqualTo(1));
    Assert.That(portal1Zdo.GetPosition(), Is.EqualTo(new Vector3(201f, 5f, 200f)));

    // SyncVehiclePortals on instance
    p.m_portals.Add(portal1Nv);
    p.m_portals.Add(portal2Nv);
    portal1Go.transform.position = new Vector3(250f, 5f, 250f);
    _stubForceSendZdoCalls = 0;
    p.SyncVehiclePortals(rig.SyncBody.position);
    Assert.That(portal1Zdo.GetPosition(), Is.EqualTo(new Vector3(250f, 5f, 250f)));
    Assert.That(_stubForceSendZdoCalls, Is.GreaterThanOrEqualTo(2));

    // DeduplicateVehiclePortals removes duplicate portal2
    var deduped = p.DeduplicateVehiclePortals();
    Assert.That(deduped, Is.EqualTo(1));
    Assert.That(p.m_portals.Count, Is.EqualTo(1));

    // DeduplicateAllPortalZdos removes duplicate ZDOs across m_allPieces and m_portalObjects
    var portal3Go = new GameObject("Portal3");
    var portal3Zdo = CreateZdo(new ZDOID(100L, 932u), Vector3.zero, owner: 100L, prefabHash: portalHash);
    portal3Zdo.Set(VehicleZdoVars.MBParentId, 804);
    portal3Zdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(1f, 0f, 0f));
    portal3Zdo.Set(ZDOVars.s_tag, "Home");
    AttachZNetView(portal3Go, portal3Zdo);

    VehiclePiecesController.m_allPieces[804] = new HashSet<ZDOID> { portal1Zdo.m_uid, portal3Zdo.m_uid };
    var sec = portal1Zdo.GetSectorIndex();
    _stubPortalObjects[sec] = new List<ZDO> { portal1Zdo, portal1Zdo };

    var (removedPortals, cleanedMap) = VehiclePiecesController.DeduplicateAllPortalZdos();
    Assert.That(removedPortals, Is.GreaterThanOrEqualTo(1));
    Assert.That(VehiclePiecesController.m_allPieces[804].Count, Is.EqualTo(1));
  }

  [Test]
  public void ForceUpdateAllPiecePositions_ClientUpdate_Beds_Swivel_AndTempPieces_Work()
  {
    var rig = CreateVehicleRig(persistentId: 805, ownerId: 100L, isRail: false);
    var p = rig.Pieces;
    rig.SyncBody.position = new Vector3(50f, 2f, 50f);

    // 1. Loaded bed piece
    var bedGo = new GameObject("BedPiece");
    bedGo.transform.SetParent(p.transform, false);
    bedGo.transform.position = new Vector3(51f, 2f, 50f);
    var bedComp = AttachUninitialized<Bed>(bedGo);
    var spawnPtGo = new GameObject("SpawnPt");
    bedComp.m_spawnPoint = spawnPtGo.transform;
    var bedZdo = CreateZdo(new ZDOID(100L, 940u), Vector3.zero, owner: 100L);
    bedZdo.Set(VehicleZdoVars.MBParentId, 805);
    bedZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(1f, 0f, 0f));
    var bedNv = AttachZNetView(bedGo, bedZdo);
    SetField(bedComp, "m_nview", bedNv);
    p.m_bedPieces.Add(bedComp);
    p.m_prefabPieceDataItems[bedGo] = new PrefabPieceData { Prefab = bedGo, IsBed = true, AllColliders = new(), HullColliders = new() };

    // 2. Loaded portal piece
    var portalGo = new GameObject("PortalPiece");
    portalGo.transform.SetParent(p.transform, false);
    portalGo.transform.position = new Vector3(52f, 2f, 50f);
    var portalZdo = CreateZdo(new ZDOID(100L, 941u), Vector3.zero, owner: 100L);
    portalZdo.Set(VehicleZdoVars.MBParentId, 805);
    var portalNv = AttachZNetView(portalGo, portalZdo);
    p.m_prefabPieceDataItems[portalGo] = new PrefabPieceData { Prefab = portalGo, IsPortal = true, AllColliders = new(), HullColliders = new() };

    // 3. Loaded swivel child piece
    var swivelRootGo = new GameObject("SwivelRoot");
    swivelRootGo.transform.SetParent(p.transform, false);
    swivelRootGo.transform.position = new Vector3(53f, 2f, 50f);
    var swivelBridge = AttachUninitialized<SwivelComponentBridge>(swivelRootGo);
    var swivelChildGo = new GameObject("SwivelChild");
    swivelChildGo.transform.SetParent(swivelRootGo.transform, false);
    var swivelChildZdo = CreateZdo(new ZDOID(100L, 942u), Vector3.zero, owner: 100L);
    swivelChildZdo.Set(VehicleZdoVars.MBParentId, 805);
    var swivelChildNv = AttachZNetView(swivelChildGo, swivelChildZdo);
    swivelBridge.m_pieces = new List<ZNetView> { swivelChildNv };
    p.m_swivelComponentBridgePieces.Add(swivelBridge);
    p.m_prefabPieceDataItems[swivelChildGo] = new PrefabPieceData { Prefab = swivelChildGo, IsSwivelChild = true, AllColliders = new(), HullColliders = new() };

    // 4. Unloaded bed ZDO (no ZNetScene instance)
    var unloadedBedZdo = CreateZdo(new ZDOID(100L, 943u), Vector3.zero, owner: 100L);
    unloadedBedZdo.Set(VehicleZdoVars.MBParentId, 805);
    unloadedBedZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(2f, 0f, 0f));
    unloadedBedZdo.Set(ZDOVars.s_owner, 555L);

    // 5. Foreign ZDO
    var foreignZdo = CreateZdo(new ZDOID(100L, 944u), Vector3.zero, owner: 100L);
    foreignZdo.Set(VehicleZdoVars.MBParentId, 999);

    // 6. Nested LandVehicle ZDO for UpdatePieceZdoPosition
    var nestedLandGo = new GameObject("NestedLand");
    nestedLandGo.transform.SetParent(p.transform, false);
    var nestedLandZdo = CreateZdo(new ZDOID(100L, 945u), new Vector3(45f, 2f, 50f), owner: 100L, prefabHash: PrefabNameHashes.LandVehicle);
    AttachZNetView(nestedLandGo, nestedLandZdo);

    VehiclePiecesController.m_allPieces[805] = new HashSet<ZDOID>
    {
      bedZdo.m_uid, portalZdo.m_uid, swivelChildZdo.m_uid, unloadedBedZdo.m_uid, foreignZdo.m_uid
    };

    var syncBefore = _rbModule.SyncTransformsCalls + _stubSyncTransformsCalls;
    p.ForceUpdateAllPiecePositions();
    Assert.That(_rbModule.SyncTransformsCalls + _stubSyncTransformsCalls, Is.GreaterThan(syncBefore)); // rail vehicle syncs transforms
    Assert.That(bedZdo.GetPosition(), Is.EqualTo(new Vector3(51f, 2f, 50f)));
    Assert.That(portalZdo.GetPosition(), Is.EqualTo(new Vector3(52f, 2f, 50f)));
    Assert.That(swivelChildZdo.GetPosition(), Is.EqualTo(new Vector3(53f, 2f, 50f)));
    Assert.That(unloadedBedZdo.GetPosition(), Is.EqualTo(new Vector3(52f, 2f, 50f)));
    Assert.That(VehiclePiecesController.m_allPieces[805], Does.Not.Contain(foreignZdo.m_uid));

    // UpdateBedSpawn and UpdateBedPieces
    p.UpdateBedSpawn();
    Assert.That(spawnPtGo.transform.position, Is.EqualTo(bedZdo.GetPosition()));
    bedGo.transform.position = new Vector3(60f, 2f, 50f);
    p.UpdateBedPieces();
    Assert.That(bedZdo.GetPosition(), Is.EqualTo(new Vector3(60f, 2f, 50f)));

    // UpdatePieceZdoPosition on LandVehicle sets relative offset
    InvokePrivate(p, "UpdatePieceZdoPosition", nestedLandZdo, new Vector3(50f, 2f, 50f), false);
    Assert.That(nestedLandZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero), Is.EqualTo(new Vector3(5f, 0f, 0f)));

    // Client_UpdateAllPieces
    SetConfig(typeof(VehicleGlobalConfig), nameof(VehicleGlobalConfig.ForceShipOwnerUpdatePerFrame), true);
    InvokePrivate(p, "Client_UpdateAllPieces");

    // SyncAllTempPiecePositions: inside non-player, outside non-player (evicted), local player
    _stubHullBounds = new Bounds(Vector3.zero, Vector3.one * 20f);
    var insideGo = new GameObject("InsideCart");
    insideGo.transform.position = new Vector3(1f, 0f, 0f);
    var insideCol = insideGo.AddComponent<BoxCollider>();
    _stubColliderBounds[insideCol] = new Bounds(new Vector3(1f, 0f, 0f), Vector3.one);
    var insideZdo = CreateZdo(new ZDOID(100L, 950u));
    var insideNv = AttachZNetView(insideGo, insideZdo);

    var outsideGo = new GameObject("OutsideCart");
    outsideGo.transform.position = new Vector3(500f, 0f, 0f);
    var outsideCol = outsideGo.AddComponent<BoxCollider>();
    _stubColliderBounds[outsideCol] = new Bounds(new Vector3(500f, 0f, 0f), Vector3.one);
    var outsideZdo = CreateZdo(new ZDOID(100L, 951u));
    var outsideNv = AttachZNetView(outsideGo, outsideZdo);

    var playerGo = new GameObject("TempPlayerOnDeck");
    var player = AttachUninitialized<Player>(playerGo);
    var playerZdo = CreateZdo(new ZDOID(100L, 952u), new Vector3(2f, 1f, 0f));
    var playerNv = AttachZNetView(playerGo, playerZdo);
    var playerBody = AttachUninitialized<Rigidbody>(playerGo);
    SetField(playerNv, "m_body", playerBody);
    AttachUninitialized<ZSyncTransform>(playerGo);
    SetField(player, "m_nview", playerNv);
    typeof(Player).GetField("m_localPlayer", AnyMember)!.SetValue(null, player);

    p.m_tempPieces.Add(insideNv);
    p.m_tempPieces.Add(outsideNv);
    p.m_tempPieces.Add(playerNv);
    p.m_tempPieces.Add(null!);

    _stubZSyncNowCalls = false;
    p.SyncAllTempPiecePositions(new Vector3(10f, 0f, 0f));
    Assert.That(p.m_tempPieces, Does.Contain(insideNv));
    Assert.That(p.m_tempPieces, Does.Not.Contain(outsideNv));
    Assert.That(p.m_tempPieces, Does.Contain(playerNv));
    Assert.That(_stubZSyncNowCalls, Is.True);
  }

  [Test]
  public void StampAllVehicleZdosToPosition_UpdatesPersistentDynamicAndLiveTempPieces()
  {
    var pieceZdo = CreateZdo(new ZDOID(100L, 960u), Vector3.zero, owner: 100L);
    pieceZdo.Set(VehicleZdoVars.MBParentId, 806);
    pieceZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(2f, 0f, 0f));

    var foreignZdo = CreateZdo(new ZDOID(100L, 961u), Vector3.zero, owner: 100L);
    foreignZdo.Set(VehicleZdoVars.MBParentId, 999);
    VehiclePiecesController.m_allPieces[806] = new HashSet<ZDOID> { pieceZdo.m_uid, foreignZdo.m_uid };

    // Dynamic character (boar) loaded in scene
    var boarGo = new GameObject("Boar");
    boarGo.transform.position = new Vector3(13f, 1f, 10f);
    var boarChar = AttachUninitialized<Character>(boarGo);
    var boarBody = AttachUninitialized<Rigidbody>(boarGo);
    boarBody.isKinematic = false;
    SetField(boarChar, "m_body", boarBody);
    var boarZdo = CreateZdo(new ZDOID(100L, 962u), boarGo.transform.position, owner: 100L);
    boarZdo.Set(VehicleZdoVars.TempPieceParentId, 806);
    var boarNv = AttachZNetView(boarGo, boarZdo);

    // Unloaded dynamic object
    var unloadedDynZdo = CreateZdo(new ZDOID(100L, 963u), Vector3.zero, owner: 100L);
    unloadedDynZdo.Set(VehicleZdoVars.TempPieceParentId, 806);
    unloadedDynZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(0f, 1f, 3f));

    // Stale dynamic object
    var staleDynZdo = CreateZdo(new ZDOID(100L, 964u), Vector3.zero, owner: 100L);
    staleDynZdo.Set(VehicleZdoVars.TempPieceParentId, 999);
    VehiclePiecesController.m_dynamicObjects[806] = new List<ZDOID> { boarZdo.m_uid, unloadedDynZdo.m_uid, staleDynZdo.m_uid };

    // Live local player in liveTempPieces
    var playerGo = new GameObject("LocalPlayer");
    var player = AttachUninitialized<Player>(playerGo);
    playerGo.transform.position = new Vector3(11f, 2f, 10f);
    var playerBody = AttachUninitialized<Rigidbody>(playerGo);
    playerBody.isKinematic = false;
    SetField(player, "m_body", playerBody);
    var playerZdo = CreateZdo(new ZDOID(100L, 965u), playerGo.transform.position, owner: 100L);
    var playerNv = AttachZNetView(playerGo, playerZdo);
    SetField(player, "m_nview", playerNv);
    typeof(Player).GetField("m_localPlayer", AnyMember)!.SetValue(null, player);

    var destinations = VehiclePiecesController.StampAllVehicleZdosToPosition(
      806,
      newVehiclePos: new Vector3(500f, 10f, 500f),
      vehicleCurrentPos: new Vector3(10f, 0f, 10f),
      liveTempPieces: new List<ZNetView> { boarNv, playerNv });

    Assert.That(pieceZdo.GetPosition(), Is.EqualTo(new Vector3(502f, 10f, 500f)));
    Assert.That(VehiclePiecesController.m_allPieces[806], Does.Not.Contain(foreignZdo.m_uid));
    Assert.That(boarZdo.GetPosition(), Is.EqualTo(new Vector3(503f, 11f, 500f)));
    Assert.That(boarBody.isKinematic, Is.True);
    Assert.That(unloadedDynZdo.GetPosition(), Is.EqualTo(new Vector3(500f, 11f, 503f)));
    Assert.That(playerZdo.GetPosition(), Is.EqualTo(new Vector3(501f, 12f, 500f)));
    Assert.That(playerBody.isKinematic, Is.True);
    Assert.That(_stubLastReferencePos, Is.EqualTo(new Vector3(501f, 12f, 500f)));
    Assert.That(destinations.ContainsKey(boarNv), Is.True);
    Assert.That(destinations.ContainsKey(playerNv), Is.True);
  }
}
