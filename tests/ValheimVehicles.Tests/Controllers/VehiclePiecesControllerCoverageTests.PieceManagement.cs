using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Propulsion.Rudder;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.ValheimVehicles.Components;
using ValheimVehicles.ValheimVehicles.Structs;

namespace ValheimVehicles.Tests.Controllers;

public partial class VehiclePiecesControllerCoverageTests
{
  [Test]
  public void TryInitPieceFromNetView_HandlesInvalidAndValidPaths()
  {
    Assert.That(VehiclePiecesController.TryInitPieceFromNetView(null!), Is.False);

    var goNoZdo = new GameObject("NoZdo");
    var nvNoZdo = AttachZNetView(goNoZdo, null);
    Assert.That(VehiclePiecesController.TryInitPieceFromNetView(nvNoZdo), Is.False);

    var goNoParent = new GameObject("NoParent");
    var zdoNoParent = CreateZdo(new ZDOID(1L, 200u));
    var nvNoParent = AttachZNetView(goNoParent, zdoNoParent);
    Assert.That(VehiclePiecesController.TryInitPieceFromNetView(nvNoParent), Is.False);

    // Missing manager returns false
    var goMissingMgr = new GameObject("MissingMgr");
    var zdoMissingMgr = CreateZdo(new ZDOID(1L, 201u));
    zdoMissingMgr.Set(VehicleZdoVars.MBParentId, 9999);
    var nvMissingMgr = AttachZNetView(goMissingMgr, zdoMissingMgr);
    Assert.That(VehiclePiecesController.TryInitPieceFromNetView(nvMissingMgr), Is.False);

    // Valid manager activates piece
    var rig = CreateVehicleRig(persistentId: 601);
    var pieceGo = new GameObject("wood_floor");
    var pieceZdo = CreateZdo(new ZDOID(1L, 202u));
    pieceZdo.Set(VehicleZdoVars.MBParentId, 601);
    pieceZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(1f, 2f, 3f));
    var pieceNv = AttachZNetView(pieceGo, pieceZdo);

    Assert.That(VehiclePiecesController.TryInitPieceFromNetView(pieceNv), Is.True);
    Assert.That(rig.Pieces.m_pieces, Does.Contain(pieceNv));
  }

  [Test]
  public void AddPiece_RemovePiece_OnPieceNetViewDestroyed_AndDestroyPiece_Work()
  {
    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.HasDebugPieces), true);
    var rig = CreateVehicleRig(persistentId: 602);
    var p = rig.Pieces;
    p.IsInitialPieceActivationComplete = true;

    // Null netView guard
    p.AddPiece(null!);
    Assert.That(p.m_pieces, Is.Empty);

    // Add normal hull piece + dynamic rigidbody warning
    var hullGo = new GameObject(PrefabNames.ShipHullCenterWoodPrefabName);
    hullGo.AddComponent<BoxCollider>();
    var dynRb = AttachUninitialized<Rigidbody>(hullGo);
    dynRb.isKinematic = false;
    var hullPiece = AttachUninitialized<Piece>(hullGo);
    var hullZdo = CreateZdo(new ZDOID(100L, 301u));
    var hullNv = AttachZNetView(hullGo, hullZdo);
    SetField(hullPiece, "m_nview", hullNv);

    p.AddPiece(hullNv);
    Assert.That(p.m_pieces, Does.Contain(hullNv));
    Assert.That(p.ShipMass, Is.GreaterThan(0f));

    // Duplicate AddPiece is a no-op
    var revBefore = p._lastPieceRevision;
    p.AddPiece(hullNv);
    Assert.That(p._lastPieceRevision, Is.EqualTo(revBefore));

    // Add ram piece
    var ramGo = new GameObject($"{PrefabNames.RamBladePrefix}_Top");
    var ramAoe = AttachUninitialized<VehicleRamAoe>(ramGo);
    var ramZdo = CreateZdo(new ZDOID(100L, 302u));
    var ramNv = AttachZNetView(ramGo, ramZdo);
    p.AddPiece(ramNv);
    Assert.That(p.m_ramPieces, Does.Contain(ramNv));
    Assert.That(ramAoe.m_vehicle, Is.SameAs(rig.Manager));

    // RemovePiece ignores vehicle prefabs
    var vehGo = new GameObject(PrefabNames.WaterVehicleShip);
    var vehNv = AttachZNetView(vehGo, CreateZdo(new ZDOID(100L, 303u)));
    p.RemovePiece(vehNv);

    // RemovePiece removes ram piece and hull piece
    p.RemovePiece(ramNv);
    Assert.That(p.m_ramPieces, Does.Not.Contain(ramNv));

    // DestroyPiece with WearNTear triggers empty vehicle deletion when last piece removed
    var wnt = AttachUninitialized<WearNTear>(hullGo);
    SetField(wnt, "m_nview", hullNv);
    _stubRequestDestroyEmptyVehicleCalls = 0;
    p.DestroyPiece(wnt);
    Assert.That(p.m_pieces, Is.Empty);
    Assert.That(_stubRequestDestroyEmptyVehicleCalls, Is.EqualTo(1));

    // DestroyPiece ignores vehicle WearNTear
    var vehWnt = AttachUninitialized<WearNTear>(vehGo);
    p.DestroyPiece(vehWnt);

    // OnPieceNetViewDestroyed triggers empty vehicle deletion on last tracked piece
    var lastGo = new GameObject("wood_floor");
    var lastZdo = CreateZdo(new ZDOID(100L, 304u));
    var lastNv = AttachZNetView(lastGo, lastZdo);
    p.AddPiece(lastNv);
    _stubRequestDestroyEmptyVehicleCalls = 0;
    p.OnPieceNetViewDestroyed(lastNv);
    Assert.That(p.m_pieces, Is.Empty);
    Assert.That(_stubRequestDestroyEmptyVehicleCalls, Is.EqualTo(1));

    // OnPieceNetViewDestroyed with untracked or null piece is a no-op
    _stubRequestDestroyEmptyVehicleCalls = 0;
    p.OnPieceNetViewDestroyed(null!);
    p.OnPieceNetViewDestroyed(lastNv);
    Assert.That(_stubRequestDestroyEmptyVehicleCalls, Is.EqualTo(0));

    // CanRemoveRigidbodyFromChild delegates to core
    Assert.That(VehiclePiecesController.CanRemoveRigidbodyFromChild("wood_floor"), Is.EqualTo(global::ValheimVehicles.Services.VehiclePiecesCore.CanRemoveRigidbodyFromChild("wood_floor")));
  }

  [Test]
  public void AddAndRemovePieceDataForComponents_CoversAllComponentSwitchArms()
  {
    var rig = CreateVehicleRig(persistentId: 603);
    var p = rig.Pieces;
    rig.Manager.ShipEffectsObj = new GameObject("ShipEffects");
    p.SetInitComplete();

    // 1. ShieldGenerator
    var shieldGo = new GameObject("ShieldGen");
    var shield = AttachUninitialized<ShieldGenerator>(shieldGo);
    var shieldNv = AttachZNetView(shieldGo, CreateZdo(new ZDOID(1L, 401u)));
    p.AddPieceDataForComponents(shieldNv);
    Assert.That(p.m_shieldGenerators, Does.Contain(shield));
    Assert.That(_stubShieldInitCalls, Is.EqualTo(1));
    p.RemovePieceDataForComponents(shieldNv);
    Assert.That(p.m_shieldGenerators, Does.Not.Contain(shield));

    // 2. TargetControlsInteractive & TargetController & CannonController (via CannonPieceModule)
    var cannonGo = new GameObject("CannonPiece");
    cannonGo.transform.SetParent(p.transform, false);
    var targetCtrlInteractive = AttachUninitialized<TargetControlsInteractive>(cannonGo);
    var extraTargetCtrl = AttachUninitialized<TargetController>(cannonGo);
    var cannonCtrl = AttachUninitialized<CannonController>(cannonGo);
    var cannonNv = AttachZNetView(cannonGo, CreateZdo(new ZDOID(1L, 402u)));
    var cannonModule = new global::Cannons.Providers.CannonPieceModule();
    var cannonPiece = cannonGo.AddComponent<Piece>();
    cannonModule.OnPieceAdded(cannonPiece, cannonNv);
    Assert.That(targetCtrlInteractive.targetController, Is.SameAs(p.GetComponent<TargetController>()));
    Assert.That(extraTargetCtrl == null, Is.True); // destroyed
    cannonModule.OnPieceRemoved(cannonPiece, cannonNv);

    // 3. SwivelComponentBridge
    var swivelGo = new GameObject("SwivelPiece");
    var swivel = AttachUninitialized<SwivelComponentBridge>(swivelGo);
    var swivelNv = AttachZNetView(swivelGo, CreateZdo(new ZDOID(1L, 403u)));
    p.AddPieceDataForComponents(swivelNv);
    Assert.That(p.m_swivelControllers, Does.Contain(swivel));
    Assert.That(swivel.m_vehiclePiecesController, Is.SameAs(p));
    p.RemovePieceDataForComponents(swivelNv);
    Assert.That(p.m_swivelControllers, Does.Not.Contain(swivel));

    // 4. WearNTear waterproof + Fireplace + EffectArea + CultivatableComponent
    var fireGo = new GameObject("FireplacePiece");
    var wnt = AttachUninitialized<WearNTear>(fireGo);
    wnt.m_noRoofWear = true;
    AttachUninitialized<Fireplace>(fireGo);
    var effectArea = AttachUninitialized<EffectArea>(fireGo);
    effectArea.m_type = EffectArea.Type.PlayerBase;
    AttachUninitialized<CultivatableComponent>(fireGo);
    var fireZdo = CreateZdo(new ZDOID(1L, 404u));
    var fireNv = AttachZNetView(fireGo, fireZdo);
    p.AddPieceDataForComponents(fireNv);
    Assert.That(wnt.m_noRoofWear, Is.False);
    Assert.That(p.m_vehicleBurningEffectAreas.ContainsKey(fireZdo.m_uid), Is.True);
    p.RemovePieceDataForComponents(fireNv);
    Assert.That(p.m_vehicleBurningEffectAreas.ContainsKey(fireZdo.m_uid), Is.False);

    // 5. MastComponent, SailComponent, Bed, BoardingRampComponent
    var prevRaftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    var prevToolsService = global::Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    global::Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Register(global::VehicleTools.Services.ToolsService.Instance);
    try
    {
      var multiGo = new GameObject("MultiPiece");
      var mast = AttachUninitialized<MastComponent>(multiGo);
      var sail = AttachUninitialized<SailComponent>(multiGo);
      var bed = AttachUninitialized<Bed>(multiGo);
      var ramp = AttachUninitialized<BoardingRampComponent>(multiGo);
      var multiNv = AttachZNetView(multiGo, CreateZdo(new ZDOID(1L, 405u)));
      p.AddPieceDataForComponents(multiNv);
      Assert.That(p.m_mastPieces, Does.Contain(mast));
      Assert.That(p.m_sailPieces, Does.Contain(sail));
      Assert.That(p.m_bedPieces, Does.Contain(bed));
      Assert.That(p.m_boardingRamps, Does.Contain(ramp));
      p.RemovePieceDataForComponents(multiNv);
      Assert.That(p.m_mastPieces, Is.Empty);
      Assert.That(p.m_sailPieces, Is.Empty);
      Assert.That(p.m_bedPieces, Is.Empty);
      Assert.That(p.m_boardingRamps, Is.Empty);

      // 6. VehicleAnchorMechanismController (add + remove releasing anchor)
      var anchorGo = new GameObject("AnchorPiece");
      var anchor = AttachUninitialized<VehicleAnchorMechanismController>(anchorGo);
      var anchorZdo = CreateZdo(new ZDOID(1L, 406u));
      var anchorNv = AttachZNetView(anchorGo, anchorZdo);
      rig.Movement.vehicleAnchorState = AnchorState.Anchored;
      p.AddPieceDataForComponents(anchorNv);
      Assert.That(p.m_anchorMechanismComponents, Does.Contain(anchor));
      Assert.That(p.m_anchorPieces, Does.Contain(anchorNv));

      // Remove anchor when its ZDO is destroyed -> triggers SendSetAnchor(Recovered)
      _stubZdosById.Remove(anchorZdo.m_uid);
      _stubSendSetAnchorCalls = 0;
      p.RemovePieceDataForComponents(anchorNv);
      Assert.That(p.m_anchorMechanismComponents, Is.Empty);
      Assert.That(_stubSendSetAnchorCalls, Is.EqualTo(1));

      // 7. RudderComponent (add 2, remove 1 -> calls SetShipWakeBounds)
      var rudderGo1 = new GameObject("Rudder1");
      var rudder1 = AttachUninitialized<RudderComponent>(rudderGo1);
      var rudderNv1 = AttachZNetView(rudderGo1, CreateZdo(new ZDOID(1L, 407u)));
      var rudderGo2 = new GameObject("Rudder2");
      var rudder2 = AttachUninitialized<RudderComponent>(rudderGo2);
      var rudderNv2 = AttachZNetView(rudderGo2, CreateZdo(new ZDOID(1L, 408u)));
      p.AddPieceDataForComponents(rudderNv1);
      p.AddPieceDataForComponents(rudderNv2);
      Assert.That(p.m_rudderPieces.Count, Is.EqualTo(2));
      p.RemovePieceDataForComponents(rudderNv1);
      Assert.That(p.m_rudderPieces.Count, Is.EqualTo(1));
      p.RemovePieceDataForComponents(rudderNv2);
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftService);
      global::Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Register(prevToolsService);
    }

    // 8. RopeAnchorComponent (dock anchor unique replacement + remove) via ToolsService seam
    Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Register(VehicleTools.Services.ToolsService.Instance);
    try
    {
      // 8. VehicleDockClampComponent (multi-clamp registration + removal natively in VehicleCore)
      var dockGo1 = new GameObject($"{PrefabNames.DockAttachpoint}_1");
      var dock1 = dockGo1.AddComponent<VehicleDockClampComponent>();
      var dockNv1 = AttachZNetView(dockGo1, CreateZdo(new ZDOID(100L, 409u), owner: 100L));
      var dockWnt1 = AttachUninitialized<WearNTear>(dockGo1);
      SetField(dockWnt1, "m_nview", dockNv1);
      p.AddPieceDataForComponents(dockNv1);
      Assert.That(p.m_dockClamps, Has.Count.EqualTo(1));
      Assert.That(p.PrimaryDockClamp, Is.SameAs(dock1));

      var dockGo2 = new GameObject($"{PrefabNames.DockAttachpoint}_2");
      var dock2 = dockGo2.AddComponent<VehicleDockClampComponent>();
      var dockNv2 = AttachZNetView(dockGo2, CreateZdo(new ZDOID(100L, 410u), owner: 100L));
      p.AddPieceDataForComponents(dockNv2);
      Assert.That(p.m_dockClamps, Has.Count.EqualTo(2));
      p.RemovePieceDataForComponents(dockNv2);
      Assert.That(p.m_dockClamps, Has.Count.EqualTo(1));
      p.RemovePieceDataForComponents(dockNv1);
      Assert.That(p.PrimaryDockClamp, Is.Null);

      // 9. SteeringWheelComponent (add, replace, remove)
      var wheelGo1 = new GameObject("Wheel1");
      var wheel1 = AttachUninitialized<SteeringWheelComponent>(wheelGo1);
      var wheelNv1 = AttachZNetView(wheelGo1, CreateZdo(new ZDOID(100L, 411u), owner: 100L));
      p.AddPieceDataForComponents(wheelNv1);
      Assert.That(p._steeringWheelPiece, Is.SameAs(wheel1));
      p.RemovePieceDataForComponents(wheelNv1);
      Assert.That(p._steeringWheelPiece, Is.Null);
      Assert.That(_stubRemoveAllShipControlsCalls, Is.EqualTo(1));

      // 10. TeleportWorld & RopeLadderComponent & nested VehicleManager
      var portalGo = new GameObject("PortalPiece");
      AttachUninitialized<TeleportWorld>(portalGo);
      var ladder = AttachUninitialized<RopeLadderComponent>(portalGo);
      var nestedMgr = AttachUninitialized<VehicleManager>(portalGo);
      nestedMgr.MovementController = rig.Movement;
      var portalNv = AttachZNetView(portalGo, CreateZdo(new ZDOID(1L, 412u)));
      p.AddPieceDataForComponents(portalNv);
      Assert.That(p.m_portals, Does.Contain(portalNv));
      Assert.That(p.m_ladders, Does.Contain(ladder));
      Assert.That(ladder.vehiclePiecesController, Is.SameAs(p));
      p.RemovePieceDataForComponents(portalNv);
      Assert.That(p.m_portals, Does.Not.Contain(portalNv));
      Assert.That(p.m_ladders, Does.Not.Contain(ladder));
      Assert.That(ladder.vehiclePiecesController, Is.Null);

      // Inactive GameObject guard on RemovePieceDataForComponents
      portalGo.SetActive(false);
      p.RemovePieceDataForComponents(portalNv);
    }
    finally
    {
      Zolantris.ModUtils.Interfaces.ToolsServiceRegistry.Reset();
    }
  }

  [Test]
  public void UpdateMass_AndComputePieceWeight_CoversAllMaterialBranches()
  {
    SetConfig(typeof(VehicleGuiMenuConfig), nameof(VehicleGuiMenuConfig.HasDebugPieces), true);
    var rig = CreateVehicleRig(persistentId: 604);
    var p = rig.Pieces;

    // Null netView and missing Piece component
    p.UpdateMass(null!);
    var noPieceGo = new GameObject("NoPiece");
    p.UpdateMass(AttachZNetView(noPieceGo, CreateZdo(new ZDOID(1L, 500u))));
    Assert.That(p.ShipMass, Is.EqualTo(0f));

    void CheckPieceWeight(string name, Vector3 scale, float expected)
    {
      p.ShipMass = 0f;
      var go = new GameObject(name);
      go.transform.localScale = scale;
      AttachUninitialized<Piece>(go);
      var nv = AttachZNetView(go, CreateZdo(new ZDOID(1L, (uint)(501 + Math.Abs(name.GetHashCode() % 1000)))));
      p.UpdateMass(nv, isRemoving: false);
      Assert.That(p.ShipMass, Is.EqualTo(expected).Within(0.01f), $"Weight mismatch for {name}");
      p.UpdateMass(nv, isRemoving: true);
      Assert.That(p.ShipMass, Is.EqualTo(0f).Within(0.01f), $"Removal mismatch for {name}");
    }

    CheckPieceWeight(PrefabRegistryHelpers.GetPieceNameFromPrefab(PrefabNames.ShipHullCenterWoodPrefabName), Vector3.one, 20f);
    CheckPieceWeight(PrefabRegistryHelpers.GetPieceNameFromPrefab(PrefabNames.ShipHullCenterIronPrefabName), Vector3.one, 80f);
    CheckPieceWeight($"{PrefabNames.HullRib_BaseName}_{HullMaterial.Iron}", Vector3.one, 720f);
    CheckPieceWeight($"{PrefabNames.HullRib_BaseName}_{HullMaterial.Wood}", Vector3.one, 180f);
    CheckPieceWeight("wood_floor_1x1", new Vector3(2f, 1f, 1f), 2f);
    CheckPieceWeight("wood_wall", Vector3.one, MaterialWeight.Wood);
    CheckPieceWeight("stone_wall_2x1", Vector3.one, MaterialWeight.Stone);
    CheckPieceWeight("blackmarble_block", Vector3.one, MaterialWeight.BlackMarble);
    CheckPieceWeight("blastfurnace_custom", Vector3.one, 20f);
    CheckPieceWeight("misc_decor", new Vector3(2f, 2f, 1f), 8f);
  }

  [Test]
  public void AddNewPiece_CoversOverloads_Erasers_ChunkBoundary_NestedVehicle_AndOverlap()
  {
    var rig = CreateVehicleRig(persistentId: 605, ownerId: 100L);
    var p = rig.Pieces;
    p.IsInitialPieceActivationComplete = true;

    // Overloads: Piece and GameObject guards
    p.AddNewPiece((Piece)null!);
    p.AddNewPiece(rig.RootGo); // same object bail
    var noNvGo = new GameObject("NoNv");
    p.AddNewPiece(noNvGo);
    var pieceNoNvGo = new GameObject("PieceNoNv");
    var pieceNoNv = AttachUninitialized<Piece>(pieceNoNvGo);
    p.AddNewPiece(pieceNoNv);

    // Null netView and null ZDO guards
    p.AddNewPiece((ZNetView)null!);
    var nullZdoGo = new GameObject("NullZdo");
    p.AddNewPiece(AttachZNetView(nullZdoGo, null));

    // Normal piece via Piece overload -> piece count goes 0 -> 1 -> SetInitComplete()
    var normalGo = new GameObject("wood_floor");
    var normalPiece = AttachUninitialized<Piece>(normalGo);
    var normalZdo = CreateZdo(new ZDOID(100L, 601u));
    var normalNv = AttachZNetView(normalGo, normalZdo);
    SetField(normalPiece, "m_nview", normalNv);

    SetConfig(typeof(Mod_PieceOverlapConfig), nameof(Mod_PieceOverlapConfig.PieceOverlap_Enabled), true);
    _stubCanPieceOverlapResolve = true;
    p.AddNewPiece(normalPiece);
    Assert.That(p.m_pieces, Does.Contain(normalNv));
    Assert.That(p.BaseVehicleInitState, Is.EqualTo(InitializationState.Complete));
    Assert.That(normalZdo.GetInt(VehicleZdoVars.MBParentId), Is.EqualTo(605));

    // Re-adding same piece hits "already added" branch
    p.AddNewPiece(normalNv);
    _stubCanPieceOverlapResolve = false;
    SetConfig(typeof(Mod_PieceOverlapConfig), nameof(Mod_PieceOverlapConfig.PieceOverlap_Enabled), false);

    // WaterVehicleShip prefab is rejected
    var waterVehGo = new GameObject("NestedWaterVeh");
    var waterVehNv = AttachZNetView(waterVehGo, CreateZdo(new ZDOID(100L, 602u), prefabHash: PrefabNameHashes.WaterVehicleShip));
    p.AddNewPiece(waterVehNv);
    Assert.That(p.m_pieces, Does.Not.Contain(waterVehNv));

    // LandVehicle nested inside LandVehicle is rejected
    typeof(VehicleManager).GetField("m_isLandVehicle", AnyMember)?.SetValue(rig.Manager, true);
    var landVehGo = new GameObject("NestedLandVeh");
    var landVehNv = AttachZNetView(landVehGo, CreateZdo(new ZDOID(100L, 603u), prefabHash: PrefabNameHashes.LandVehicle));
    p.AddNewPiece(landVehNv);
    Assert.That(p.m_pieces, Does.Not.Contain(landVehNv));
    typeof(VehicleManager).GetField("m_isLandVehicle", AnyMember)?.SetValue(rig.Manager, false);

    // Ship chunk boundary piece adds chunk data and destroys temporary piece
    var chunkGo = new GameObject($"{PrefabNames.ShipChunkBoundary16x16x16}(Clone)");
    chunkGo.transform.position = Vector3.zero;
    var chunkNv = AttachZNetView(chunkGo, CreateZdo(new ZDOID(100L, 604u)));
    _stubZNetSceneDestroyCalls = 0;
    p.AddNewPiece(chunkNv);
    Assert.That(_stubZNetSceneDestroyCalls, Is.EqualTo(1));
    Assert.That(p.HullBoundaryConstraint.cachedChunkSizeDataItems.Count, Is.EqualTo(1));

    // Ship chunk boundary eraser removes overlapping chunk
    var eraserGo = new GameObject($"{PrefabNames.ShipChunkBoundaryEraser}(Clone)");
    eraserGo.transform.position = Vector3.zero;
    var eraserNv = AttachZNetView(eraserGo, CreateZdo(new ZDOID(100L, 605u)));
    p.AddNewPiece(eraserNv);
    Assert.That(p.HullBoundaryConstraint.cachedChunkSizeDataItems.Count, Is.EqualTo(0));

    // Sail eraser removes overlapping sail and mast
    var sailGo = new GameObject("SailToErase");
    sailGo.transform.position = Vector3.zero;
    var sailComp = AttachUninitialized<SailComponent>(sailGo);
    AttachZNetView(sailGo, CreateZdo(new ZDOID(100L, 606u)));
    p.m_sailPieces.Add(sailComp);

    var mastGo = new GameObject("MastToErase");
    mastGo.transform.position = Vector3.zero;
    var mastComp = AttachUninitialized<MastComponent>(mastGo);
    AttachZNetView(mastGo, CreateZdo(new ZDOID(100L, 607u)));
    p.m_mastPieces.Add(mastComp);

    var sailEraserGo = new GameObject($"{PrefabNames.ShipSailEraser}(Clone)");
    sailEraserGo.transform.position = Vector3.zero;
    sailEraserGo.transform.localScale = Vector3.one * 4f;
    p.AddNewPiece(AttachZNetView(sailEraserGo, CreateZdo(new ZDOID(100L, 608u))));
    Assert.That(p.m_sailPieces, Is.Empty);
    Assert.That(p.m_mastPieces, Is.Empty);

    // Water mask eraser removes overlapping ScalableDoubleSidedCube
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
    try
    {
      var maskGo = new GameObject("WaterMaskCube");
      maskGo.transform.SetParent(p.transform, false);
      maskGo.transform.position = Vector3.zero;
      AttachUninitialized<ScalableDoubleSidedCube>(maskGo);
      AttachZNetView(maskGo, CreateZdo(new ZDOID(100L, 609u)));

      var maskEraserGo = new GameObject($"{PrefabNames.ShipWaterMaskEraser}(Clone)");
      maskEraserGo.transform.position = Vector3.zero;
      maskEraserGo.transform.localScale = Vector3.one * 4f;
      p.AddNewPiece(AttachZNetView(maskEraserGo, CreateZdo(new ZDOID(100L, 610u))));
      Assert.That(maskGo == null, Is.True);
    }
    finally
    {
      Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Reset();
    }
  }

  [Test]
  public void AddTempUtilityPiece_CanPlacePiece_CanDestroyVehicle_AndDestroyVehicle_Work()
  {
    var rig = CreateVehicleRig(persistentId: 606);
    var p = rig.Pieces;

    // CustomWaterFloatation utility piece toggles floatation mode and destroys itself
    var floatUtilGo = new GameObject($"{PrefabNames.CustomWaterFloatation}(Clone)");
    floatUtilGo.transform.position = new Vector3(0f, 2f, 0f);
    var floatUtilNv = AttachZNetView(floatUtilGo, CreateZdo(new ZDOID(100L, 701u)));
    _stubFloatationMode = VehicleFloatationMode.Center;
    _stubRequestSyncFloatationCalls = 0;
    p.AddTempUtilityPiece(floatUtilNv);
    Assert.That(_stubRequestSyncFloatationCalls, Is.EqualTo(1));
    Assert.That(floatUtilGo == null, Is.True);

    // BuildModeToggle utility piece cycles build mode and destroys itself
    var buildToggleGo = new GameObject($"{PrefabNames.BuildModeToggle}(Clone)");
    _stubRequestSyncBuildModeCalls = 0;
    p.AddTempUtilityPiece(buildToggleGo);
    Assert.That(_stubRequestSyncBuildModeCalls, Is.EqualTo(1));
    Assert.That(buildToggleGo == null, Is.True);

    // CanPlacePiece: allowed vs disallowed rail prefab vs Disabled build mode
    var okGo = new GameObject("wood_floor");
    var okNv = AttachZNetView(okGo, CreateZdo(new ZDOID(100L, 702u)));
    rig.ConfigSync.Config.BuildMode = VehicleBuildMode.Expandable;
    Assert.That(p.CanPlacePiece(okNv), Is.True);

    rig.ConfigSync.Config.BuildMode = VehicleBuildMode.Disabled;
    Assert.That(p.CanPlacePiece(okNv), Is.False);
    rig.ConfigSync.Config.BuildMode = VehicleBuildMode.Expandable;

    // CountLivePendingPieces prunes nulls
    VehiclePiecesController.m_pendingPieces[606] = new List<ZNetView> { okNv, null! };
    Assert.That(VehiclePiecesController.CountLivePendingPieces(606), Is.EqualTo(1));
    Assert.That(VehiclePiecesController.CountLivePendingPieces(0), Is.EqualTo(0));
    VehiclePiecesController.m_pendingPieces.Clear();

    // CanDestroyVehicle
    Assert.That(VehiclePiecesController.CanDestroyVehicle(null), Is.False);
    Assert.That(VehiclePiecesController.CanDestroyVehicle(rig.NetView), Is.True);

    // DestroyVehicle calls RemovePlayersFromBoat and RequestDestroyEmptyVehicle
    var playerGo = new GameObject("PlayerOnBoat");
    playerGo.SetActive(false);
    var player = playerGo.AddComponent<Player>();
    playerGo.transform.SetParent(p.transform, false);
    if (Player.GetAllPlayers() is List<Player> allPlayers) allPlayers.Add(player);

    _stubCanDeleteEmptyVehicleResult = true;
    _stubRequestDestroyEmptyVehicleCalls = 0;
    p.DestroyVehicle();
    Assert.That(playerGo.transform.parent, Is.Null);
    Assert.That(_stubRequestDestroyEmptyVehicleCalls, Is.EqualTo(1));

    // Fallback path when RequestDestroyEmptyVehicle returns false
    _stubCanDeleteEmptyVehicleResult = false;
    _stubClaimAndDestroyNetViewCalls = 0;
    p.DestroyVehicle();
    Assert.That(_stubClaimAndDestroyNetViewCalls, Is.EqualTo(1));
  }
}
