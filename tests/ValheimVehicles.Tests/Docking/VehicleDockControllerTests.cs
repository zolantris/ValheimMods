using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnity;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class VehicleDockControllerTests
{
  private DockingTestScope _scope = null!;
  private UnityTestHarness _harness => _scope.Harness;

  private static readonly FieldInfo ZdoUidField =
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly FieldInfo ZdoRotationField =
    typeof(ZDO).GetField("m_rotation", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly FieldInfo NvZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VmPersistentIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VmIsLandField =
    typeof(VehicleManager).GetField("m_isLandVehicle", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VmIsRailField =
    typeof(VehicleManager).GetField("m_isRailVehicle", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationIdField =
    typeof(VehicleStationComponent).GetField("_stationId", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo StationNameField =
    typeof(VehicleStationComponent).GetField("_stationName", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo VpcDockClampsField =
    typeof(VehiclePiecesController).GetField("m_dockClamps", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo VpcAllCollidersField =
    typeof(VehiclePiecesController).GetField("allVehicleColliders", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  [SetUp]
  public void SetUp()
  {
    _scope = new DockingTestScope(enableRigidbody: true, seedGameGlobals: true);

    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    VehicleStationDockRegistry.Reset();
    LogisticsBridgeRegistry.Reset();
    VehicleDockRPC.ResetForTests();
    ClearFakeZdoStores();

    DockingTestScope.EnsureDockingConfigBoundAndReset();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    VehicleStationDockRegistry.Reset();
    LogisticsBridgeRegistry.Reset();
    VehicleDockRPC.ResetForTests();
    ClearFakeZdoStores();
    _scope.Dispose();
  }

  private static void ClearFakeZdoStores()
  {
    _fakeZdos.Clear();
    _zdoStrings.Clear();
    _zdoInts.Clear();
    _zdoIntHashes.Clear();
    _zdoFloats.Clear();
    _zdoBools.Clear();
    _zdoVec3s.Clear();
    _zdoVec3Hashes.Clear();
    _zdoPositions.Clear();
    _zdoRotations.Clear();
  }

  private (GameObject Go, VehicleManager Manager, VehicleMovementController Movement, Rigidbody Body, VehiclePiecesController Pieces, VehicleDockController Dock)
    CreateVehicleRig(
      string name,
      int persistentId,
      Vector3 position,
      Quaternion rotation,
      VehicleVariant variant = VehicleVariant.Water,
      bool isLand = false,
      bool isRail = false,
      bool withClamp = true,
      Vector3? clampLocalOffset = null)
  {
    var go = new GameObject(name);
    go.transform.position = position;
    go.transform.rotation = rotation;

    var body = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _harness.Registry.RegisterComponent(go, body);
    body.position = position;
    body.rotation = rotation;
    body.isKinematic = false;
    body.useGravity = true;

    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _harness.Registry.RegisterComponent(go, mv);
    mv.m_body = body;

    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    VpcDockClampsField.SetValue(vpc, new List<VehicleDockClampComponent>());
    VpcAllCollidersField.SetValue(vpc, new List<Collider>());
    _harness.Registry.RegisterComponent(go, vpc);

    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    VmPersistentIdField.SetValue(vm, persistentId);
    VmIsLandField.SetValue(vm, isLand);
    VmIsRailField.SetValue(vm, isRail);
    vm.vehicleVariant = variant;
    vm.MovementController = mv;
    vm.PiecesController = vpc;
    _harness.Registry.RegisterComponent(go, vm);

    mv.Manager = vm;
    vpc.Manager = vm;

    if (persistentId != 0)
    {
      VehicleManager.VehicleInstances[persistentId] = vm;
    }

    if (withClamp)
    {
      var clampGo = new GameObject($"{name}_Clamp");
      clampGo.transform.SetParent(go.transform, false);
      clampGo.transform.localPosition = clampLocalOffset ?? new Vector3(0f, 0f, 2f);
      clampGo.transform.localRotation = Quaternion.identity;
      var clamp = clampGo.AddComponent<VehicleDockClampComponent>();
      clamp.BindToVehicle(vpc);
    }

    var dock = vm.GetOrAddDockController();
    return (go, vm, mv, body, vpc, dock);
  }

  private VehicleStationComponent CreateStation(string id, string name, Vector3 position, Quaternion rotation, Vector3 dockOffset, float dockYawOffset = 0f)
  {
    var go = new GameObject(name);
    go.transform.position = position;
    go.transform.rotation = rotation;
    var station = go.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, id);
    StationNameField.SetValue(station, name);
    station.ApplyDockOffset(dockOffset, persistToZdo: false);
    station.ApplyDockYawOffset(dockYawOffset, persistToZdo: false);
    VehicleStationComponent.ActiveById[id] = station;
    return station;
  }

  [Test]
  public void StationDocking_FullTwoPhaseLifecycle_WorldAngleSnap_KinematicZeroDamage_AndLogisticsIntegration()
  {
    var station = CreateStation("st_harbor", "Harbor Station", new Vector3(12f, 2f, 0f), Quaternion.Euler(0f, 20f, 0f), new Vector3(0f, 0f, 0f));
    var rig = CreateVehicleRig("Raft1", persistentId: 101, position: new Vector3(0f, 2f, 0f), rotation: Quaternion.Euler(10f, 33f, -8f), variant: VehicleVariant.Air);

    // Initiate station dock with 90° world yaw snap
    Assert.That(rig.Dock.RequestStationDock("st_harbor", explicitClampIndex: -1, worldYawSnapDegrees: 90), Is.True);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Rotating));
    Assert.That(rig.Body.isKinematic, Is.True);
    Assert.That(rig.Dock.IsStationDockedNoDamageActive, Is.True);
    Assert.That(rig.Movement.IsStationDockedNoDamageActive, Is.True);

    // Phase 1 (Rotating): position remains at start while rotation turns
    rig.Dock.TickFixedUpdate(0.5f);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Rotating));
    Assert.That(Vector3.Distance(rig.Body.position, new Vector3(0f, 2f, 0f)), Is.LessThan(0.01f));

    // Advance until Translating, then Docked
    var sawTranslating = false;
    for (var i = 0; i < 60 && rig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      rig.Dock.TickFixedUpdate(0.25f);
      if (rig.Dock.CurrentPhase == StationDockPhase.Translating) sawTranslating = true;
    }

    Assert.That(sawTranslating, Is.True);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
    Assert.That(rig.Dock.IsDockedAtStation, Is.True);
    Assert.That(rig.Manager.IsDocked(), Is.True);
    Assert.That(rig.Dock.SnappedWorldYawDegrees % 90f, Is.EqualTo(0f).Within(0.01f));
    Assert.That(VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(101), Is.True);
    Assert.That(LogisticsBridgeRegistry.IsVehicleDocked(101), Is.True);

    // VehicleRamAoe respects zero-damage while station docked
    var ramGo = new GameObject("RamAoe");
    var ram = ramGo.AddComponent<VehicleRamAoe>();
    ram.m_vehicle = rig.Manager;
    Assert.That(ram.IsVehicleStationDockedNoDamage(), Is.True);

    // Re-align at explicit 135° while docked, then switch to 315° mid-rotation
    Assert.That(rig.Dock.RealignAtCurrentStation(135), Is.True);
    Assert.That(DockingConfig.WorldYawSnapDegrees, Is.EqualTo(135));
    Assert.That(rig.Dock.SnappedWorldYawDegrees, Is.EqualTo(135f).Within(0.01f));
    Assert.That(rig.Dock.RealignAtCurrentStation(315), Is.True);
    Assert.That(DockingConfig.WorldYawSnapDegrees, Is.EqualTo(315));
    Assert.That(rig.Dock.SnappedWorldYawDegrees, Is.EqualTo(315f).Within(0.01f));
    for (var i = 0; i < 60 && rig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      rig.Dock.TickFixedUpdate(0.25f);
    }
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));

    // Second vehicle rejected because station is occupied
    var secondRig = CreateVehicleRig("Raft2", persistentId: 102, position: new Vector3(2f, 2f, 0f), rotation: Quaternion.identity);
    Assert.That(secondRig.Dock.BeginStationDock(station, -1, 90, out var occReason), Is.False);
    Assert.That(occReason, Is.EqualTo(StationDockFailureReason.StationOccupied));

    // Default Undock releases in place (Undocking -> Undocked) and restores physics & clears registry
    Assert.That(rig.Dock.RequestUndock(), Is.True);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));
    Assert.That(VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(101), Is.False);
    Assert.That(LogisticsBridgeRegistry.IsVehicleDocked(101), Is.False);
    Assert.That(rig.Body.isKinematic, Is.False); // released in place immediately
    Assert.That(rig.Dock.IsStationDockedNoDamageActive, Is.True); // stays no-damage during release grace window

    for (var i = 0; i < 120 && rig.Dock.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      rig.Dock.TickFixedUpdate(0.25f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));
    Assert.That(rig.Body.isKinematic, Is.False);
    Assert.That(rig.Dock.IsStationDockedNoDamageActive, Is.False);
    Assert.That(ram.IsVehicleStationDockedNoDamage(), Is.False);
  }

  [Test]
  public void VehicleToVehicle_TwoWaterVehicles_AndRailTowing_EnforceParentNeverMovesInvariant()
  {
    // Case A: Two water vehicles — Parent stays put, Child rotates & moves to Parent
    var parentWater = CreateVehicleRig("WaterParent", 201, new Vector3(10f, 0f, 0f), Quaternion.Euler(0f, 180f, 0f), VehicleVariant.Water);
    var childWater = CreateVehicleRig("WaterChild", 202, new Vector3(0f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);

    Assert.That(parentWater.Dock.RequestPullChildVehicle(childWater.Manager), Is.True);

    // Parent NEVER moves and NEVER becomes kinematic
    Assert.That(parentWater.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));
    Assert.That(parentWater.Body.isKinematic, Is.False);
    Assert.That(parentWater.Body.position, Is.EqualTo(new Vector3(10f, 0f, 0f)));

    // Child enters two-phase docking toward Parent
    Assert.That(childWater.Dock.IsDockingOrDocked, Is.True);
    Assert.That(childWater.Body.isKinematic, Is.True);
    for (var i = 0; i < 80 && childWater.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      childWater.Dock.TickFixedUpdate(0.25f);
    }

    Assert.That(childWater.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
    Assert.That(childWater.Dock.IsTetheredToVehicle, Is.True);
    Assert.That(parentWater.Dock.HasDockedChildren, Is.True);
    Assert.That(parentWater.Dock.GetDockedChildCount(), Is.EqualTo(1));

    // Circular parenting rejected (Parent trying to dock to its own Child)
    Assert.That(parentWater.Dock.BeginVehicleTether(childWater.Manager, -1, out var cycleReason), Is.False);
    Assert.That(cycleReason, Is.EqualTo(StationDockFailureReason.CircularParenting));

    // Parent releases all docked children cleanly
    Assert.That(parentWater.Dock.RequestUndockOrReleaseAll(), Is.True);
    Assert.That(parentWater.Dock.HasDockedChildren, Is.False);
    Assert.That(childWater.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));

    // Case B: Rail vehicle is Parent-only: can tow Land vehicle, cannot dock as Child
    var railParent = CreateVehicleRig("RailTower", 301, new Vector3(8f, 0f, 0f), Quaternion.identity, VehicleVariant.Rail, isRail: true);
    var landChild = CreateVehicleRig("LandCargo", 302, new Vector3(0f, 0f, 0f), Quaternion.identity, VehicleVariant.Land, isLand: true);

    Assert.That(railParent.Dock.BeginVehicleTether(landChild.Manager, -1, out var railChildReason), Is.False);
    Assert.That(railChildReason, Is.EqualTo(StationDockFailureReason.RailCannotBeChild));

    Assert.That(railParent.Dock.RequestPullChildVehicle(landChild.Manager), Is.True);
    for (var i = 0; i < 80 && landChild.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      landChild.Dock.TickFixedUpdate(0.25f);
    }
    Assert.That(landChild.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
    Assert.That(railParent.Dock.GetDockedChildCount(), Is.EqualTo(1));
  }

  [Test]
  public void StationDestroyedAutoUndocks_TimeoutAbortsCleanly_AndSyncPackageRoundTrips()
  {
    var station = CreateStation("st_temp", "Temp Pier", new Vector3(10f, 0f, 0f), Quaternion.identity, Vector3.zero);
    var rig = CreateVehicleRig("Boat", 401, Vector3.zero, Quaternion.identity, VehicleVariant.Water);

    Assert.That(rig.Dock.BeginStationDock(station, -1, 90, out _), Is.True);
    for (var i = 0; i < 120 && rig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      rig.Dock.TickFixedUpdate(0.25f);
    }
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));

    // Serialize & apply sync state via VehicleDockRPC
    var pkg = VehicleDockRPC.SerializeSyncState(401, rig.Dock);
    Assert.That(VehicleDockRPC.ApplySyncStatePackage(pkg), Is.True);

    // Jump suppression check
    rig.Dock.MarkDockHotkeyPressedThisFrame();
    Assert.That(rig.Dock.ShouldSuppressJumpInputThisFrame, Is.True);

    // Destroy station -> next FixedUpdate auto-undocks so vehicle is never stranded
    UnityEngine.Object.DestroyImmediate(station.gameObject);
    rig.Dock.TickFixedUpdate(0.1f);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));

    // Timeout abort when target is still far away
    rig.Dock.TickFixedUpdate(2f);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));
    var station2 = CreateStation("st_far2", "Dock 2", new Vector3(18f, 0f, 0f), Quaternion.identity, Vector3.zero);
    Assert.That(rig.Dock.BeginStationDock(station2, -1, 90, out _), Is.True);
    // Advance past timeout in one big jump while body is still at start position
    rig.Dock.TickFixedUpdate(100f);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));
    Assert.That(rig.Dock.LastFailureReason, Is.EqualTo(StationDockFailureReason.BlockedOrTimedOut));
  }

  [Test]
  public void BuildDockCandidates_And_VehicleStationDockRegistry_TrackStationsAndVehicles()
  {
    CreateStation("st_1", "North Station", new Vector3(10f, 0f, 0f), Quaternion.identity, Vector3.zero);
    var rig1 = CreateVehicleRig("Ship1", 501, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
    CreateVehicleRig("Ship2", 502, new Vector3(14f, 0f, 0f), Quaternion.identity, VehicleVariant.Land, isLand: true);

    var candidates = rig1.Dock.BuildDockCandidates(20f);
    Assert.That(candidates, Has.Count.EqualTo(2));
    Assert.That(candidates.Exists(c => c.TargetKind == StationDockTargetKind.Station && c.TargetId == "st_1"), Is.True);
    Assert.That(candidates.Exists(c => c.TargetKind == StationDockTargetKind.Vehicle && c.VehiclePersistentId == 502), Is.True);

    // Registry direct coverage
    VehicleStationDockRegistry.RegisterStationDock("st_1", 501);
    Assert.That(VehicleStationDockRegistry.TryGetDockedVehicleAtStation("st_1", out var occ), Is.True);
    Assert.That(occ, Is.EqualTo(501));
    Assert.That(VehicleStationDockRegistry.TryGetDockedStationForVehicle(501, out var st), Is.True);
    Assert.That(st, Is.EqualTo("st_1"));
    Assert.That(VehicleStationDockRegistry.IsStationOccupiedByOther("st_1", 502), Is.True);
    Assert.That(VehicleStationDockRegistry.IsStationOccupiedByOther("st_1", 501), Is.False);
    Assert.That(VehicleStationDockRegistry.UnregisterAllAtStation("st_1"), Is.EqualTo(1));
    Assert.That(VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(501), Is.False);

    // Switching a vehicle directly from Station A to Station B updates both maps and fires events
    var undockedEvents = new List<(string st, int id)>();
    var dockedEvents = new List<(string st, int id)>();
    Action<string, int> onUndock = (s, id) => undockedEvents.Add((s, id));
    Action<string, int> onDock = (s, id) => dockedEvents.Add((s, id));
    VehicleStationDockRegistry.OnVehicleUndockedFromStation += onUndock;
    VehicleStationDockRegistry.OnVehicleDockedAtStation += onDock;
    try
    {
      VehicleStationDockRegistry.RegisterStationDock("st_a", 501);
      VehicleStationDockRegistry.RegisterStationDock("st_b", 501);
      Assert.That(VehicleStationDockRegistry.TryGetDockedVehicleAtStation("st_a", out _), Is.False);
      Assert.That(VehicleStationDockRegistry.TryGetDockedVehicleAtStation("st_b", out var occB), Is.True);
      Assert.That(occB, Is.EqualTo(501));
      Assert.That(undockedEvents, Has.Some.EqualTo(("st_a", 501)));
      Assert.That(dockedEvents, Has.Some.EqualTo(("st_b", 501)));
    }
    finally
    {
      VehicleStationDockRegistry.OnVehicleUndockedFromStation -= onUndock;
      VehicleStationDockRegistry.OnVehicleDockedAtStation -= onDock;
    }
  }

  [Test]
  public void VehicleDockController_CoversErrorGuards_Variants_Colliders_ZdoSync_AndRpcTransport()
  {
    var station = CreateStation("st_cov", "Coverage Pier", new Vector3(10f, 0f, 0f), Quaternion.identity, Vector3.zero);
    var stCol = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    _harness.Registry.RegisterComponent(station.gameObject, stCol);

    var airRig = CreateVehicleRig("AirShip", 601, Vector3.zero, Quaternion.identity, VehicleVariant.Air);
    var subRig = CreateVehicleRig("SubShip", 602, new Vector3(0f, -2f, 0f), Quaternion.identity, VehicleVariant.Sub);
    var bareRig = CreateVehicleRig("BareBoat", 603, Vector3.zero, Quaternion.identity, VehicleVariant.Water, withClamp: false);
    var vCol = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    _harness.Registry.RegisterComponent(airRig.Go, vCol);
    airRig.Pieces.allVehicleColliders.Add(vCol);

    // Display name & variant labels
    Assert.That(VehicleDockController.GetVehicleDisplayName(null), Is.EqualTo("Vehicle"));
    Assert.That(VehicleDockController.GetVariantLabel(null), Is.EqualTo("Water"));
    Assert.That(VehicleDockController.GetVariantLabel(airRig.Manager), Is.EqualTo("Air"));
    Assert.That(VehicleDockController.GetVariantLabel(subRig.Manager), Is.EqualTo("Sub"));
    Assert.That(airRig.Dock.ResolveVehicleKind(), Is.EqualTo(StationDockVehicleKind.Air));
    Assert.That(subRig.Dock.ResolveVehicleKind(), Is.EqualTo(StationDockVehicleKind.Submarine));

    // Error guards: disabled, missing clamp, out of range, self-dock, Realign when not docked
    DockingConfig.EnableStationDocking.Value = false;
    Assert.That(airRig.Dock.BeginStationDock(station, -1, 90, out var disabledReason), Is.False);
    Assert.That(disabledReason, Is.EqualTo(StationDockFailureReason.Disabled));
    Assert.That(airRig.Dock.BeginVehicleTether(subRig.Manager, -1, out var disabledTether), Is.False);
    Assert.That(disabledTether, Is.EqualTo(StationDockFailureReason.Disabled));
    DockingConfig.EnableStationDocking.Value = true;

    Assert.That(bareRig.Dock.BeginStationDock(station, -1, 90, out var noClampReason), Is.False);
    Assert.That(noClampReason, Is.EqualTo(StationDockFailureReason.MissingDockClamp));
    Assert.That(airRig.Dock.BeginVehicleTether(airRig.Manager, -1, out var selfReason), Is.False);
    Assert.That(selfReason, Is.EqualTo(StationDockFailureReason.SelfDocking));
    Assert.That(airRig.Dock.RealignAtCurrentStation(45), Is.False);

    var farStation = CreateStation("st_far_cov", "Far Pier", new Vector3(120f, 0f, 0f), Quaternion.identity, Vector3.zero);
    Assert.That(airRig.Dock.BeginStationDock(farStation, -1, 90, out var rangeReason), Is.False);
    Assert.That(rangeReason, Is.EqualTo(StationDockFailureReason.OutOfRange));

    // Dock airRig at station (with colliders) -> undock ignores/restores colliders via Physics.IgnoreCollision
    var harmony = new Harmony($"com.valheimvehicles.tests.dockrpc.{Guid.NewGuid():N}");
    try
    {
      var ignoredPairs = new List<(Collider a, Collider b, bool ignore)>();
      _capturedIgnoreCalls = ignoredPairs;
      harmony.Patch(
        AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(Physics_IgnoreCollision_Prefix)));

      Assert.That(airRig.Dock.BeginStationDock(station, -1, 90, out _), Is.True);
      // Already docked at another station check
      var otherStation = CreateStation("st_other_cov", "Other Pier", new Vector3(12f, 0f, 0f), Quaternion.identity, Vector3.zero);
      Assert.That(airRig.Dock.BeginStationDock(otherStation, -1, 90, out var alreadyReason), Is.False);
      Assert.That(alreadyReason, Is.EqualTo(StationDockFailureReason.AlreadyDocked));

      for (var i = 0; i < 120 && airRig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
      {
        airRig.Dock.TickFixedUpdate(0.25f);
      }
      Assert.That(airRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(airRig.Dock.BeginUndock(clearZdo: true), Is.True);
      Assert.That(ignoredPairs, Has.Some.Matches<(Collider a, Collider b, bool ignore)>(x => x.ignore));
      for (var i = 0; i < 120 && airRig.Dock.CurrentPhase != StationDockPhase.Undocked; i++)
      {
        airRig.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();
      }
      Assert.That(ignoredPairs, Has.Some.Matches<(Collider a, Collider b, bool ignore)>(x => !x.ignore));

      // ApplySyncedState for station, vehicle, and undocked transitions
      airRig.Dock.ApplySyncedState(StationDockPhase.Docked, StationDockTargetKind.Station, "st_cov", 0, 0, 90f, true);
      Assert.That(airRig.Dock.IsDockedAtStation, Is.True);
      Assert.That(airRig.Dock.IsStationDockedNoDamageActive, Is.True);
      airRig.Dock.ApplySyncedState(StationDockPhase.Docked, StationDockTargetKind.Vehicle, string.Empty, 602, 0, 0f, true);
      Assert.That(airRig.Dock.IsTetheredToVehicle, Is.True);
      airRig.Dock.ApplySyncedState(StationDockPhase.Undocked, StationDockTargetKind.Station, string.Empty, 0, -1, 0f, false);
      Assert.That(airRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));

      // VehicleDockRPC.RegisterAll + server handlers + remote client send + BroadcastDockState
      _sentRpcs.Clear();
      harmony.Patch(
        AccessTools.Method(typeof(RPCEntity), nameof(RPCEntity.Send),
          new[] { typeof(long), typeof(ZPackage), typeof(bool) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(RpcEntity_Send_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNet_IsServer_Prefix)));
      var getServerPeerMethod = AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID");
      if (getServerPeerMethod != null)
      {
        harmony.Patch(getServerPeerMethod,
          prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZRoutedRpc_GetServerPeerID_Prefix)));
      }

      var znetField = typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
      var zroutedField = typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                         ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
      var prevZNet = znetField?.GetValue(null);
      var prevZRouted = zroutedField?.GetValue(null);
      try
      {
        znetField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
        zroutedField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc)));

        VehicleDockRPC.RegisterAll();
        var stationRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestStationDock")];
        var tetherRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestVehicleTether")];
        var undockRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestUndock")];
        var syncRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_SyncState")];

        // Client path (IsServer = false) sends RPC packets to server
        _fakeIsServer = false;
        Assert.That(VehicleDockRPC.RequestStationDock(airRig.Manager, "st_cov", 0, 90), Is.True);
        Assert.That(VehicleDockRPC.RequestVehicleTether(subRig.Manager, airRig.Manager, 0), Is.True);
        Assert.That(VehicleDockRPC.RequestUndock(airRig.Manager), Is.True);
        Assert.That(_sentRpcs.Count, Is.EqualTo(3));

        // Server path (IsServer = true) executes authoritatively and broadcasts state
        _fakeIsServer = true;
        _sentRpcs.Clear();
        var stationPkg = new ZPackage();
        stationPkg.Write(601);
        stationPkg.Write("st_cov");
        stationPkg.Write(-1);
        stationPkg.Write(90);
        DrainEnumerator(stationRpc.Action(1L, stationPkg));
        Assert.That(airRig.Dock.IsDockingOrDocked, Is.True);
        Assert.That(_sentRpcs.Count, Is.GreaterThanOrEqualTo(1));

        var undockPkg = new ZPackage();
        undockPkg.Write(601);
        DrainEnumerator(undockRpc.Action(1L, undockPkg));
        Assert.That(airRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));
        airRig.Dock.TickFixedUpdate(2f);

        var tetherPkg = new ZPackage();
        tetherPkg.Write(602);
        tetherPkg.Write(601);
        tetherPkg.Write(-1);
        DrainEnumerator(tetherRpc.Action(1L, tetherPkg));
        Assert.That(airRig.Dock.DockedParentVehicleId, Is.EqualTo(602));

        // SyncState handler applies synced package cleanly
        var syncPkg = VehicleDockRPC.SerializeSyncState(601, airRig.Dock);
        DrainEnumerator(syncRpc.Action(1L, syncPkg));

        // Direct Request* while IsServer == true triggers BroadcastDockState
        airRig.Dock.BeginUndock(clearZdo: true);
        airRig.Dock.TickFixedUpdate(2f);
        _sentRpcs.Clear();
        Assert.That(VehicleDockRPC.RequestStationDock(airRig.Manager, "st_cov", 0, 90), Is.True);
        Assert.That(VehicleDockRPC.RequestUndock(airRig.Manager), Is.True);
        airRig.Dock.TickFixedUpdate(2f);
        Assert.That(VehicleDockRPC.RequestVehicleTether(subRig.Manager, airRig.Manager, 0), Is.True);
        Assert.That(_sentRpcs.Count, Is.GreaterThanOrEqualTo(3));

        // Client fallback when RPC entities are unregistered (ResetForTests) executes authoritatively
        VehicleDockRPC.ResetForTests();
        _fakeIsServer = false;
        Assert.That(VehicleDockRPC.RequestUndock(airRig.Manager), Is.True);
        airRig.Dock.TickFixedUpdate(2f);
        Assert.That(VehicleDockRPC.RequestStationDock(airRig.Manager, "st_cov", 0, 90), Is.True);
        Assert.That(VehicleDockRPC.RequestUndock(airRig.Manager), Is.True);
        airRig.Dock.TickFixedUpdate(2f);
        Assert.That(VehicleDockRPC.RequestVehicleTether(subRig.Manager, airRig.Manager, 0), Is.True);
        Assert.That(VehicleDockRPC.RequestUndock(airRig.Manager), Is.True);
        airRig.Dock.TickFixedUpdate(2f);

        Assert.That(VehicleDockRPC.ApplySyncStatePackage(null!), Is.False);
        Assert.That(VehicleDockRPC.RequestStationDock(null, "st_cov"), Is.False);
        Assert.That(VehicleDockRPC.RequestVehicleTether(null, airRig.Manager), Is.False);
        Assert.That(VehicleDockRPC.RequestUndock(null), Is.False);
      }
      finally
      {
        znetField?.SetValue(null, prevZNet);
        zroutedField?.SetValue(null, prevZRouted);
      }
    }
    finally
    {
      _capturedIgnoreCalls = null;
      harmony.UnpatchAll(harmony.Id);
    }
  }

  [Test]
  public void VehicleDockController_ZdoPersistRestore_FabricationLock_LandWaterProviders_AndDestroyCleanup()
  {
    var station = CreateStation("st_zdo", "ZDO Quay", new Vector3(10f, 3f, 0f), Quaternion.identity, Vector3.zero);
    var landRig = CreateVehicleRig("LandTruck", 701, Vector3.zero, Quaternion.identity, VehicleVariant.Land, isLand: true);
    var waterRig = CreateVehicleRig("WaterSkiff", 702, new Vector3(1f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
    var farRig = CreateVehicleRig("FarShip", 703, new Vector3(120f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
    var bareRig = CreateVehicleRig("BareSub", 704, Vector3.zero, Quaternion.identity, VehicleVariant.Sub, withClamp: false);

    // Fabrication lock blocks station dock and reports Fabricating in BuildDockCandidates
    landRig.Dock.StationFabricationLockProvider = id => id == "st_zdo";
    Assert.That(landRig.Dock.BeginStationDock(station, -1, 90, out var fabReason), Is.False);
    Assert.That(fabReason, Is.EqualTo(StationDockFailureReason.FabricationLocked));
    var fabCandidates = landRig.Dock.BuildDockCandidates(25f);
    Assert.That(fabCandidates.Exists(c => c.TargetId == "st_zdo" && c.StatusBadge == "Fabricating"), Is.True);
    landRig.Dock.StationFabricationLockProvider = null;

    // Land GroundHeightProvider & Water WaterLevelProvider
    landRig.Dock.GroundHeightProvider = _ => 4.5f;
    Assert.That(landRig.Dock.BeginStationDock(station, -1, 90, out _), Is.True);
    for (var i = 0; i < 120 && landRig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      landRig.Dock.TickFixedUpdate(0.25f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    Assert.That(landRig.Body.position.y, Is.EqualTo(4.5f).Within(0.05f));
    landRig.Dock.BeginUndock(clearZdo: true);
    landRig.Dock.TickFixedUpdate(2f);

    waterRig.Dock.WaterLevelProvider = _ => 2.2f;
    Assert.That(waterRig.Dock.BeginStationDock(station, -1, 90, out _), Is.True);
    waterRig.Dock.BeginUndock(clearZdo: true);
    waterRig.Dock.TickFixedUpdate(2f);

    // BeginVehicleTether guards: out of range, missing clamp, null parent
    Assert.That(waterRig.Dock.BeginVehicleTether(null, -1, out var nullParentReason), Is.False);
    Assert.That(nullParentReason, Is.EqualTo(StationDockFailureReason.TargetUnavailable));
    Assert.That(waterRig.Dock.BeginVehicleTether(farRig.Manager, -1, out var tetherRangeReason), Is.False);
    Assert.That(tetherRangeReason, Is.EqualTo(StationDockFailureReason.OutOfRange));
    Assert.That(bareRig.Dock.BeginVehicleTether(waterRig.Manager, -1, out var bareTetherReason), Is.False);
    Assert.That(bareTetherReason, Is.EqualTo(StationDockFailureReason.MissingDockClamp));

    // RequestUndockOrReleaseAll when not docked returns false (NotDocked)
    Assert.That(bareRig.Dock.RequestUndockOrReleaseAll(), Is.False);
    Assert.That(bareRig.Dock.LastFailureReason, Is.EqualTo(StationDockFailureReason.NotDocked));

    // ZDO Persist + Restore (Station & Vehicle parent) + ReadNoDamageFlagFromZdo
    var zdoHarmony = new Harmony($"com.valheimvehicles.tests.dockzdo.{Guid.NewGuid():N}");
    _zdoStrings.Clear();
    _zdoInts.Clear();
    _zdoFloats.Clear();
    _zdoBools.Clear();
    _zdoVec3s.Clear();
    _zdoVec3Hashes.Clear();
    _zdoPositions.Clear();
    _zdoRotations.Clear();
    try
    {
      PatchFakeZdoMethods(zdoHarmony);

      var (nv, zdo) = CreateFakeZNetViewAndZdo(101u);
      waterRig.Manager.m_nview = nv;

      // Dock -> does NOT prematurely write DockedStationId mid-approach; persists exact pose when Docked
      Assert.That(waterRig.Dock.BeginStationDock(station, 0, 90, out _), Is.True);
      Assert.That(_zdoStrings.ContainsKey((zdo, VehicleZdoVars.DockedStationId)), Is.False);
      Assert.That(_zdoBools[(zdo, VehicleZdoVars.StationDockedNoDamage)], Is.True);
      for (var i = 0; i < 120 && waterRig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
      {
        waterRig.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();
      }
      Assert.That(waterRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked),
        $"Expected Docked after loop, got {waterRig.Dock.CurrentPhase}, lastFailure={waterRig.Dock.LastFailureReason}");
      Assert.That(_zdoStrings[(zdo, VehicleZdoVars.DockedStationId)], Is.EqualTo("st_zdo"));
      Assert.That(_zdoBools[(zdo, VehicleZdoVars.StationDockedNoDamage)], Is.True);
      Assert.That(_zdoPositions[zdo], Is.EqualTo(waterRig.Dock.TargetPosition));
      Assert.That(Quaternion.Angle(_zdoRotations[zdo], waterRig.Dock.TargetRotation), Is.LessThan(0.01f));
      Assert.That(_zdoVec3s[(zdo, VehicleZdoVars.DockedPosition)], Is.EqualTo(waterRig.Dock.TargetPosition));
      Assert.That(_zdoVec3Hashes[(zdo, ZDOVars.s_velHash)], Is.EqualTo(Vector3.zero));

      // Fresh controller restores station-docked state from ZDO at exact saved dock pose!
      var restoredRig = CreateVehicleRig("RestoredBoat", 705, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      restoredRig.Manager.m_nview = nv;
      restoredRig.Dock.RestoreFromZdo();
      Assert.That(restoredRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(restoredRig.Dock.DockedStationId, Is.EqualTo("st_zdo"));
      Assert.That(restoredRig.Dock.IsStationDockedNoDamageActive, Is.True);
      Assert.That(restoredRig.Body.isKinematic, Is.True);
      Assert.That(restoredRig.Body.position, Is.EqualTo(waterRig.Dock.TargetPosition));
      Assert.That(Quaternion.Angle(restoredRig.Body.rotation, waterRig.Dock.TargetRotation), Is.LessThan(0.01f));

      // Clear ZDO via undock, then seed MBParentId and restore vehicle-parented state!
      waterRig.Dock.BeginUndock(clearZdo: true);
      waterRig.Dock.TickFixedUpdate(2f);
      Assert.That(_zdoStrings[(zdo, VehicleZdoVars.DockedStationId)], Is.Empty);

      _zdoIntHashes[(zdo, VehicleZdoVars.MBParentId)] = 701;
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.MBParentId, 701);
      _zdoBools[(zdo, VehicleZdoVars.StationDockedNoDamage)] = true;
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.StationDockedNoDamage.GetStableHashCode(), 1);
      var restoredChild = CreateVehicleRig("RestoredChild", 706, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      restoredChild.Manager.m_nview = nv;
      restoredChild.Dock.RestoreFromZdo();
      Assert.That(restoredChild.Dock.IsTetheredToVehicle, Is.True);
      Assert.That(restoredChild.Dock.DockedParentVehicleId, Is.EqualTo(701));

      // ReleaseAllDockedChildren handles missing vehicle entry cleanly
      VehicleManager.AddVehicleChildToParentMap(9999, 701);
      Assert.That(landRig.Dock.ReleaseAllDockedChildren(), Is.GreaterThanOrEqualTo(1));

      // OnDestroy unregisters station dock cleanly
      UnityEngine.Object.DestroyImmediate(restoredRig.Go);
      Assert.That(VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(705), Is.False);

      // Orphan controller (no Manager) guards + Rail BeginStationDock + null station + exact-pose instant dock + timeout-within-snapTolerance
      var orphanGo = new GameObject("OrphanDockCtrl");
      var orphanCtrl = orphanGo.AddComponent<VehicleDockController>();
      Assert.That(orphanCtrl.DockedStation, Is.Null);
      Assert.That(orphanCtrl.DockedParentVehicle, Is.Null);
      Assert.That(orphanCtrl.RequestStationDock("st_zdo"), Is.False);
      Assert.That(orphanCtrl.RequestVehicleTether(landRig.Manager), Is.False);
      Assert.That(orphanCtrl.RequestPullChildVehicle(landRig.Manager), Is.False);
      Assert.That(orphanCtrl.RequestUndock(), Is.False);
      Assert.That(orphanCtrl.BeginStationDock(station, -1, 90, out var orphanReason), Is.False);
      Assert.That(orphanReason, Is.EqualTo(StationDockFailureReason.InvalidVehicle));
      Assert.That(orphanCtrl.BeginVehicleTether(landRig.Manager, -1, out var orphanTetherReason), Is.False);
      Assert.That(orphanTetherReason, Is.EqualTo(StationDockFailureReason.InvalidVehicle));
      Assert.That(orphanCtrl.TickFixedUpdate(0.1f), Is.False);
      Assert.That(orphanCtrl.ReleaseAllDockedChildren(), Is.EqualTo(0));
      Assert.That(orphanCtrl.BuildDockCandidates(25f), Is.Empty);

      // Rail vehicle rejected by BeginStationDock; null station rejected
      var railRig = CreateVehicleRig("RailCar", 708, Vector3.zero, Quaternion.identity, VehicleVariant.Rail, isRail: true);
      Assert.That(railRig.Dock.BeginStationDock(station, -1, 90, out var railStationReason), Is.False);
      Assert.That(railStationReason, Is.EqualTo(StationDockFailureReason.RailCannotBeChild));
      Assert.That(landRig.Dock.BeginStationDock(null, -1, 90, out var nullStReason), Is.False);
      Assert.That(nullStReason, Is.EqualTo(StationDockFailureReason.TargetUnavailable));

      // Instant dock when already at exact target pose (TotalDurationSeconds <= 0.0001)
      var exactStation = CreateStation("st_exact", "Exact Pad", new Vector3(5f, 0f, 0f), Quaternion.identity, Vector3.zero);
      exactStation.ApplyMinDockClearance(0f, persistToZdo: false);
      exactStation.ApplyKeepOutBoxEnabled(false, persistToZdo: false);
      var exactRig = CreateVehicleRig("ExactBoat", 709, new Vector3(5f, 0f, 0f), Quaternion.identity, VehicleVariant.Air, clampLocalOffset: Vector3.zero);
      exactRig.Dock.ApplyMinDockClearance(0f, persistToZdo: false);
      Assert.That(exactRig.Dock.BeginStationDock(exactStation, -1, StationDockConstants.AutoWorldYawSnap90Degrees, out _), Is.True);
      Assert.That(exactRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(exactRig.Dock.DockedStation, Is.SameAs(exactStation));

      // Timeout within snapTolerance snaps cleanly to Docked instead of aborting
      var nearStation = CreateStation("st_near", "Near Pad", new Vector3(5.5f, 0f, 0f), Quaternion.identity, Vector3.zero);
      nearStation.ApplyMinDockClearance(0f, persistToZdo: false);
      nearStation.ApplyKeepOutBoxEnabled(false, persistToZdo: false);
      var nearRig = CreateVehicleRig("NearBoat", 710, new Vector3(5f, 0f, 0f), Quaternion.identity, VehicleVariant.Air, clampLocalOffset: Vector3.zero);
      nearRig.Dock.ApplyMinDockClearance(0f, persistToZdo: false);
      Assert.That(nearRig.Dock.BeginStationDock(nearStation, -1, StationDockConstants.AutoWorldYawSnap90Degrees, out _), Is.True);
      nearRig.Dock.TickFixedUpdate(100f);
      Assert.That(nearRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));

      // Switching directly from station dock into vehicle tether clears previous station registration
      Assert.That(exactRig.Dock.BeginVehicleTether(landRig.Manager, -1, out _), Is.True);
      Assert.That(VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(709), Is.False);
      Assert.That(exactRig.Dock.DockedParentVehicle, Is.SameAs(landRig.Manager));
      Assert.That(exactRig.Dock.ActiveTargetDisplayName, Is.Not.Empty);

      // ActiveTargetDisplayName fallback when parent vehicle ref is null
      exactRig.Dock.ApplySyncedState(StationDockPhase.Docked, StationDockTargetKind.Vehicle, string.Empty, 98765, -1, 0f, false);
      Assert.That(exactRig.Dock.ActiveTargetDisplayName, Is.EqualTo("Vehicle #98765"));
    }
    finally
    {
      ReleaseAllFakeZdos();
      _fakeZdos.Clear();
      zdoHarmony.UnpatchAll(zdoHarmony.Id);
    }
  }

  private static readonly Dictionary<ZNetView, ZDO> _fakeZdos = new();

  private static (ZNetView Nv, ZDO Zdo) CreateFakeZNetViewAndZdo(uint id)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var uid = new ZDOID(777001L, id);
    ZdoUidField.SetValue(zdo, uid);
    NvZdoField.SetValue(nv, zdo);
    ZDOExtraData.Release(zdo, uid);
    _fakeZdos[nv] = zdo;
    return (nv, zdo);
  }

  private static void ReleaseAllFakeZdos()
  {
    foreach (var zdo in _fakeZdos.Values)
    {
      if (zdo != null && zdo.m_uid != ZDOID.None)
      {
        ZDOExtraData.Release(zdo, zdo.m_uid);
      }
    }
  }
  private static readonly Dictionary<(ZDO, string), string> _zdoStrings = new();
  private static readonly Dictionary<(ZDO, string), int> _zdoInts = new();
  private static readonly Dictionary<(ZDO, int), int> _zdoIntHashes = new();
  private static readonly Dictionary<(ZDO, string), float> _zdoFloats = new();
  private static readonly Dictionary<(ZDO, string), bool> _zdoBools = new();
  private static readonly Dictionary<(ZDO, string), Vector3> _zdoVec3s = new();
  private static readonly Dictionary<(ZDO, int), Vector3> _zdoVec3Hashes = new();
  private static readonly Dictionary<ZDO, Vector3> _zdoPositions = new();
  private static readonly Dictionary<ZDO, Quaternion> _zdoRotations = new();
  private static readonly Dictionary<(ZDO, string), Quaternion> _zdoQuaternions = new();

  private static void PatchFakeZdoMethods(Harmony harmony)
  {
    harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ReturnTrue_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_GetZDO_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ReturnTrue_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetString_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetString_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetInt_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetIntHash_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetIntHashOk_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetInt_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetIntHash_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(float) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetFloat_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetFloat_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetBool_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetBool_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetVec3_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetVec3Hash_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(string), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetVec3_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(Quaternion) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetQuaternion_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetQuaternion), new[] { typeof(string), typeof(Quaternion) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetQuaternion_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetPosition), new[] { typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetPosition_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetPosition_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetRotation), new[] { typeof(Quaternion) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetRotation_Prefix)));
    harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetRotation)),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetRotation_Prefix)));
  }

  private static bool ReturnTrue_Prefix(ref bool __result) { __result = true; return false; }
  private static bool ZNetView_GetZDO_Prefix(ZNetView __instance, ref ZDO? __result)
  {
    _fakeZdos.TryGetValue(__instance, out __result);
    return false;
  }
  private static bool ZDO_SetString_Prefix(ZDO __instance, string __0, string __1)
  {
    _zdoStrings[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0.GetStableHashCode(), __1);
    return false;
  }
  private static bool ZDO_GetString_Prefix(ZDO __instance, string __0, string __1, ref string __result)
  {
    __result = _zdoStrings.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetInt_Prefix(ZDO __instance, string __0, int __1)
  {
    _zdoInts[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0.GetStableHashCode(), __1);
    return false;
  }
  private static bool ZDO_SetIntHash_Prefix(ZDO __instance, int __0, int __1)
  {
    _zdoIntHashes[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0, __1);
    return false;
  }
  private static bool ZDO_SetIntHashOk_Prefix(ZDO __instance, int __0, int __1, bool __2)
  {
    _zdoIntHashes[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0, __1);
    return false;
  }
  private static bool ZDO_GetInt_Prefix(ZDO __instance, string __0, int __1, ref int __result)
  {
    __result = _zdoInts.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_GetIntHash_Prefix(ZDO __instance, int __0, int __1, ref int __result)
  {
    __result = _zdoIntHashes.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetFloat_Prefix(ZDO __instance, string __0, float __1)
  {
    _zdoFloats[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0.GetStableHashCode(), __1);
    return false;
  }
  private static bool ZDO_GetFloat_Prefix(ZDO __instance, string __0, float __1, ref float __result)
  {
    __result = _zdoFloats.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetBool_Prefix(ZDO __instance, string __0, bool __1)
  {
    _zdoBools[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0.GetStableHashCode(), __1 ? 1 : 0);
    return false;
  }
  private static bool ZDO_GetBool_Prefix(ZDO __instance, string __0, bool __1, ref bool __result)
  {
    __result = _zdoBools.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetVec3_Prefix(ZDO __instance, string __0, Vector3 __1)
  {
    _zdoVec3s[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0.GetStableHashCode(), __1);
    return false;
  }
  private static bool ZDO_SetVec3Hash_Prefix(ZDO __instance, int __0, Vector3 __1)
  {
    _zdoVec3Hashes[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0, __1);
    return false;
  }
  private static bool ZDO_GetVec3_Prefix(ZDO __instance, string __0, Vector3 __1, ref Vector3 __result)
  {
    __result = _zdoVec3s.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetQuaternion_Prefix(ZDO __instance, string __0, Quaternion __1)
  {
    _zdoQuaternions[(__instance, __0)] = __1;
    if (__instance != null && __instance.m_uid != ZDOID.None) ZDOExtraData.Set(__instance.m_uid, __0.GetStableHashCode(), __1);
    return false;
  }
  private static bool ZDO_GetQuaternion_Prefix(ZDO __instance, string __0, Quaternion __1, ref Quaternion __result)
  {
    __result = _zdoQuaternions.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetPosition_Prefix(ZDO __instance, Vector3 __0)
  {
    _zdoPositions[__instance] = __0;
    if (__instance != null) ZdoPositionField.SetValue(__instance, __0);
    return false;
  }
  private static bool ZDO_GetPosition_Prefix(ZDO __instance, ref Vector3 __result)
  {
    __result = _zdoPositions.TryGetValue(__instance, out var v) ? v : Vector3.zero;
    return false;
  }
  private static bool ZDO_SetRotation_Prefix(ZDO __instance, Quaternion __0)
  {
    _zdoRotations[__instance] = __0;
    if (__instance != null) ZdoRotationField.SetValue(__instance, __0.eulerAngles);
    return false;
  }
  private static bool ZDO_GetRotation_Prefix(ZDO __instance, ref Quaternion __result)
  {
    __result = _zdoRotations.TryGetValue(__instance, out var v) ? v : Quaternion.identity;
    return false;
  }

  private static List<(Collider a, Collider b, bool ignore)>? _capturedIgnoreCalls;
  private static readonly List<(long target, ZPackage pkg)> _sentRpcs = new();
  private static bool _fakeIsServer = true;
  private static bool _fakeIsDedicated;
  private static bool _fakeNvIsValid = true;
  private static bool _fakeNvIsOwner = true;
  private static bool _fakeNvHasOwner = true;
  private static long _fakeZdoOwner = 777L;
  private static int _claimOwnershipCalls;

  private static bool Physics_IgnoreCollision_Prefix(Collider collider1, Collider collider2, bool ignore)
  {
    _capturedIgnoreCalls?.Add((collider1, collider2, ignore));
    return false;
  }

  private static bool RpcEntity_Send_Prefix(long peerId, ZPackage pkg)
  {
    _sentRpcs.Add((peerId, pkg));
    return false;
  }

  private static bool ZNet_IsServer_Prefix(ref bool __result)
  {
    __result = _fakeIsServer;
    return false;
  }

  private static bool ZNet_IsDedicated_Prefix(ref bool __result)
  {
    __result = _fakeIsDedicated;
    return false;
  }

  private static bool ZNetView_IsValid_Prefix(ref bool __result)
  {
    __result = _fakeNvIsValid;
    return false;
  }

  private static bool ZNetView_IsOwner_Prefix(ref bool __result)
  {
    __result = _fakeNvIsOwner;
    return false;
  }

  private static bool ZNetView_HasOwner_Prefix(ref bool __result)
  {
    __result = _fakeNvHasOwner;
    return false;
  }

  private static bool ZNetView_ClaimOwnership_Prefix()
  {
    _claimOwnershipCalls++;
    _fakeNvIsOwner = true;
    _fakeNvHasOwner = true;
    return false;
  }

  private static bool ZDO_GetOwner_Prefix(ref long __result)
  {
    __result = _fakeZdoOwner;
    return false;
  }

  private static bool ZRoutedRpc_GetServerPeerID_Prefix(ref long __result)
  {
    __result = 42L;
    return false;
  }

  private static void DrainEnumerator(System.Collections.IEnumerator enumerator)
  {
    while (enumerator.MoveNext()) { }
  }

  [Test]
  public void BuildStationVehicleCandidates_ListsWaterAndLandVehicles_SkipsRail_AndSupportsStationDockAndUndock()
  {
    var station = CreateStation("st_all_veh", "Harbor Station", Vector3.zero, Quaternion.identity, Vector3.zero);
    var waterRig = CreateVehicleRig("Longship", 801, new Vector3(8f, 0f, 0f), Quaternion.identity, VehicleVariant.Water, withClamp: true);
    var landRig = CreateVehicleRig("Rover", 802, new Vector3(12f, 0f, 0f), Quaternion.identity, VehicleVariant.Land, isLand: true, withClamp: false);
    var farAirRig = CreateVehicleRig("Airship", 803, new Vector3(90f, 5f, 0f), Quaternion.identity, VehicleVariant.Air, withClamp: true);
    _ = CreateVehicleRig("RailCar", 804, new Vector3(4f, 0f, 0f), Quaternion.identity, VehicleVariant.Rail, isRail: true, withClamp: true);

    Assert.That(VehicleDockController.BuildStationVehicleCandidates((VehicleStationComponent?)null, 20f), Is.Empty);
    Assert.That(VehicleDockController.BuildStationVehicleCandidates(" ", Vector3.zero, 20f), Is.Empty);

    var candidates = VehicleDockController.BuildStationVehicleCandidates(station, 20f);
    Assert.That(candidates.Count, Is.EqualTo(3));
    Assert.That(candidates.Exists(c => c.VehiclePersistentId == 804), Is.False);

    var waterCandidate = candidates.Find(c => c.VehiclePersistentId == 801)!;
    Assert.That(waterCandidate.VariantLabel, Is.EqualTo("Water"));
    Assert.That(waterCandidate.IsInRange, Is.True);
    Assert.That(waterCandidate.StatusBadge, Is.EqualTo("In Range"));
    Assert.That(StationDockQueryCore.CanStationDockCandidate(waterCandidate, true), Is.True);

    var landCandidate = candidates.Find(c => c.VehiclePersistentId == 802)!;
    Assert.That(landCandidate.VariantLabel, Is.EqualTo("Land"));
    Assert.That(landCandidate.IsInRange, Is.True);
    Assert.That(landCandidate.StatusBadge, Is.EqualTo("Needs Dock Clamp"));
    Assert.That(StationDockQueryCore.CanStationDockCandidate(landCandidate, true), Is.False);

    var airCandidate = candidates.Find(c => c.VehiclePersistentId == 803)!;
    Assert.That(airCandidate.VariantLabel, Is.EqualTo("Air"));
    Assert.That(airCandidate.IsInRange, Is.False);
    Assert.That(airCandidate.StatusBadge, Does.StartWith("Out of Range ("));
    Assert.That(airCandidate.StatusBadge, Does.Contain("closer)"));

    // Dock & undock via station helper methods
    Assert.That(VehicleDockController.TryDockVehicleAtStation(99999, station.StationId, out var missingErr), Is.False);
    Assert.That(missingErr, Does.Contain("no longer available"));
    Assert.That(VehicleDockController.TryUndockVehicleFromStation(99999, out var missingUndockErr), Is.False);
    Assert.That(missingUndockErr, Does.Contain("no longer available"));

    Assert.That(VehicleDockController.TryDockVehicleAtStation(landRig.Manager.PersistentZdoId, station.StationId, out var clampErr), Is.False);
    Assert.That(clampErr, Does.Contain("Dock Clamp"));

    Assert.That(VehicleDockController.TryDockVehicleAtStation(waterRig.Manager.PersistentZdoId, station.StationId, out var dockErr), Is.True);
    Assert.That(dockErr, Is.Empty);
    for (var i = 0; i < 80 && waterRig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      waterRig.Dock.TickFixedUpdate(0.25f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    Assert.That(waterRig.Dock.IsDockedAtStation, Is.True);

    var afterDock = VehicleDockController.BuildStationVehicleCandidates(station, 20f);
    Assert.That(afterDock.Find(c => c.VehiclePersistentId == 801)!.IsDockedHere, Is.True);
    Assert.That(afterDock.Find(c => c.VehiclePersistentId == 801)!.StatusBadge, Is.EqualTo("Docked Here"));
    Assert.That(afterDock.Find(c => c.VehiclePersistentId == 803)!.IsOccupied, Is.True);

    Assert.That(VehicleDockController.TryUndockVehicleFromStation(waterRig.Manager.PersistentZdoId, out var undockErr), Is.True);
    Assert.That(undockErr, Is.Empty);
    Assert.That(VehicleDockController.TryUndockVehicleFromStation(farAirRig.Manager.PersistentZdoId, out var notDockedErr), Is.False);
    Assert.That(notDockedErr, Does.Contain("not currently docked"));

    // FormatFailureReason coverage across remaining enum values
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.Disabled), Does.Contain("disabled"));
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.RailCannotBeChild), Does.Contain("Parent-only"));
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.SelfDocking), Does.Contain("itself"));
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.CircularParenting), Does.Contain("Circular"));
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.OutOfRange), Does.Contain("range"));
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.StationOccupied), Does.Contain("occupied"));
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.FabricationLocked), Does.Contain("fabricating"));
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.BlockedOrTimedOut), Does.Contain("timed out"));
    Assert.That(VehicleDockController.FormatFailureReason(StationDockFailureReason.None), Does.Contain("Unable"));
  }

  [Test]
  public void DedicatedServer_ClientOwnerExecutesLocally_NonOwnerRoutesToOwner_AndDedicatedForwardsToSender()
  {
    var station = CreateStation("st_dedi", "Dedicated Quay", new Vector3(10f, 0f, 0f), Quaternion.identity, Vector3.zero);
    var rig = CreateVehicleRig("ClientShip", 951, new Vector3(0f, 0f, 0f), Quaternion.identity, VehicleVariant.Water, withClamp: true);
    var parentRig = CreateVehicleRig("ParentShip", 952, new Vector3(12f, 0f, 0f), Quaternion.identity, VehicleVariant.Water, withClamp: true);

    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    ZdoUidField.SetValue(zdo, new ZDOID(12345L, 1u));
    NvZdoField.SetValue(nview, zdo);
    var functionsField = typeof(ZNetView).GetField("m_functions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    if (functionsField != null)
    {
      functionsField.SetValue(nview, Activator.CreateInstance(functionsField.FieldType));
    }
    _harness.Registry.RegisterComponent(rig.Go, nview);
    rig.Manager.m_nview = nview;

    var harmony = new Harmony($"valheimvehicles.tests.dock.dedicated.{Guid.NewGuid():N}");
    var znetField = typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var zroutedField = typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                       ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var prevZNet = znetField?.GetValue(null);
    var prevZRouted = zroutedField?.GetValue(null);

    try
    {
      _sentRpcs.Clear();
      _zdoStrings.Clear();
      _zdoInts.Clear();
      _zdoFloats.Clear();
      _zdoBools.Clear();
      _zdoVec3s.Clear();
      _zdoVec3Hashes.Clear();
      _zdoQuaternions.Clear();
      _zdoPositions.Clear();
      _zdoRotations.Clear();
      _claimOwnershipCalls = 0;

      harmony.Patch(
        AccessTools.Method(typeof(RPCEntity), nameof(RPCEntity.Send),
          new[] { typeof(long), typeof(ZPackage), typeof(bool) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(RpcEntity_Send_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNet_IsServer_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNet_IsDedicated_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_IsValid_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_IsOwner_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNetView), nameof(ZNetView.HasOwner)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_HasOwner_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_ClaimOwnership_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.GetOwner)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetOwner_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_IsOwner_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(string) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetString_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(int) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetInt_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(float) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetFloat_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(bool) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetBool_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(Vector3) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetVec3_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(Quaternion) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetQuaternion_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.GetQuaternion), new[] { typeof(string), typeof(Quaternion) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetQuaternion_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(Vector3) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetVec3Hash_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(string), typeof(Vector3) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetVec3_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.SetPosition), new[] { typeof(Vector3) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetPosition_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetPosition_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.SetRotation), new[] { typeof(Quaternion) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_SetRotation_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.GetRotation)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetRotation_Prefix)));

      var getServerPeerMethod = AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID");
      if (getServerPeerMethod != null)
      {
        harmony.Patch(getServerPeerMethod,
          prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZRoutedRpc_GetServerPeerID_Prefix)));
      }

      znetField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
      zroutedField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc)));

      VehicleDockRPC.RegisterAll();
      var stationRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestStationDock")];
      var tetherRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestVehicleTether")];
      var undockRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestUndock")];

      // 1. Client on dedicated server owning the vehicle executes locally & broadcasts sync to Everybody (0L)
      _fakeIsServer = false;
      _fakeIsDedicated = false;
      _fakeNvIsValid = true;
      _fakeNvIsOwner = true;
      _fakeNvHasOwner = true;
      _sentRpcs.Clear();

      Assert.That(VehicleDockRPC.RequestStationDock(rig.Manager, "st_dedi", -1, 90), Is.True);
      Assert.That(rig.Dock.IsDockingOrDocked, Is.True);
      Assert.That(_sentRpcs.Count, Is.EqualTo(1));
      Assert.That(_sentRpcs[0].target, Is.EqualTo(ZRoutedRpc.Everybody));

      // Advance to Docked -> broadcasts final Docked state
      for (var i = 0; i < 80 && rig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
      {
        rig.Dock.TickFixedUpdate(0.25f);
      }
      Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(_sentRpcs.Count, Is.GreaterThanOrEqualTo(2));

      // Undock & Exit executes locally on client owner (guided ExitingDock -> Undocking -> Undocked)
      Assert.That(VehicleDockRPC.RequestUndock(rig.Manager, useGuidedExit: true), Is.True);
      Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.ExitingDock));
      for (var i = 0; i < 120 && rig.Dock.CurrentPhase != StationDockPhase.Undocked; i++)
      {
        rig.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();
      }
      Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));

      // 2. Non-owner client routes dock/tether/undock requests to the vehicle ZDO owner peer (777L),
      //    and falls back to GetServerPeerID() when ZDO owner is 0L.
      _fakeNvIsOwner = false;
      _fakeNvHasOwner = true;
      _fakeZdoOwner = 777L;
      _sentRpcs.Clear();

      Assert.That(VehicleDockRPC.RequestStationDock(rig.Manager, "st_dedi", -1, 90), Is.True);
      Assert.That(VehicleDockRPC.RequestVehicleTether(parentRig.Manager, rig.Manager, -1), Is.True);
      Assert.That(VehicleDockRPC.RequestUndock(rig.Manager), Is.True);
      Assert.That(_sentRpcs.Count, Is.EqualTo(3));
      Assert.That(_sentRpcs[0].target, Is.EqualTo(777L));
      Assert.That(_sentRpcs[1].target, Is.EqualTo(777L));
      Assert.That(_sentRpcs[2].target, Is.EqualTo(777L));

      _fakeZdoOwner = 0L;
      _sentRpcs.Clear();
      Assert.That(VehicleDockRPC.RequestStationDock(rig.Manager, "st_dedi", -1, 90), Is.True);
      Assert.That(_sentRpcs.Count, Is.EqualTo(1));
      Assert.That(_sentRpcs[0].target, Is.EqualTo(42L));

      // Incoming dock RPC on a non-dedicated peer claims ownership when !IsOwner() and executes
      _fakeNvIsOwner = false;
      _fakeNvHasOwner = true;
      _claimOwnershipCalls = 0;
      var incomingStationPkg = new ZPackage();
      incomingStationPkg.Write(951);
      incomingStationPkg.Write("st_dedi");
      incomingStationPkg.Write(-1);
      incomingStationPkg.Write(90);
      DrainEnumerator(stationRpc.Action(888L, incomingStationPkg));
      Assert.That(_claimOwnershipCalls, Is.EqualTo(1));
      Assert.That(rig.Dock.IsDockingOrDocked, Is.True);
      Assert.That(VehicleDockRPC.RequestUndock(rig.Manager), Is.True);
      rig.Dock.TickFixedUpdate(2f);

      // Remote non-owner fallback when RPC entities are unregistered executes authoritatively
      VehicleDockRPC.ResetForTests();
      _fakeNvIsOwner = false;
      _fakeNvHasOwner = true;
      _fakeZdoOwner = 777L;
      Assert.That(VehicleDockRPC.RequestStationDock(rig.Manager, "st_dedi", -1, 90), Is.True);
      Assert.That(VehicleDockRPC.RequestUndock(rig.Manager), Is.True);
      for (var i = 0; i < 80 && rig.Dock.CurrentPhase != StationDockPhase.Undocked; i++)
      {
        rig.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();
      }
      Assert.That(VehicleDockRPC.RequestVehicleTether(parentRig.Manager, rig.Manager, -1), Is.True);
      var savedNview = rig.Manager.m_nview;
      rig.Manager.m_nview = null;
      Assert.That(VehicleDockRPC.RequestUndock(rig.Manager), Is.True);
      rig.Manager.m_nview = savedNview;
      rig.Dock.TickFixedUpdate(2f);
      VehicleDockRPC.RegisterAll();
      stationRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestStationDock")];
      tetherRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestVehicleTether")];
      undockRpc = RPCManager.rpcEntities[RPCEntity.GetRPCName("RPC_Dock_RequestUndock")];

      // 3. Non-owner remote observer TickFixedUpdate keeps body kinematic without moving to Vector3.zero
      rig.Body.position = new Vector3(5f, 2f, 3f);
      rig.Dock.ApplySyncedState(StationDockPhase.Rotating, StationDockTargetKind.Station, "st_dedi", 0, 0, 90f, true);
      Assert.That(rig.Dock.TickFixedUpdate(0.25f), Is.True);
      Assert.That(rig.Body.isKinematic, Is.True);
      Assert.That(rig.Body.position, Is.EqualTo(new Vector3(5f, 2f, 3f)));
      rig.Dock.ApplySyncedState(StationDockPhase.Undocked, StationDockTargetKind.Station, string.Empty, 0, -1, 0f, false);

      // 4. Unowned vehicle ZDO claims ownership and executes locally
      _fakeNvIsOwner = false;
      _fakeNvHasOwner = false;
      _claimOwnershipCalls = 0;
      Assert.That(VehicleDockRPC.RequestStationDock(rig.Manager, "st_dedi", -1, 90), Is.True);
      Assert.That(_claimOwnershipCalls, Is.EqualTo(1));
      Assert.That(rig.Dock.IsDockingOrDocked, Is.True);
      Assert.That(VehicleDockRPC.RequestUndock(rig.Manager), Is.True);
      rig.Dock.TickFixedUpdate(2f);

      // 5. Dedicated server receiving dock requests forwards them back to sender (555L)
      _fakeIsServer = true;
      _fakeIsDedicated = true;
      _sentRpcs.Clear();

      var reqStationPkg = new ZPackage();
      reqStationPkg.Write(951);
      reqStationPkg.Write("st_dedi");
      reqStationPkg.Write(-1);
      reqStationPkg.Write(90);
      DrainEnumerator(stationRpc.Action(555L, reqStationPkg));

      var reqTetherPkg = new ZPackage();
      reqTetherPkg.Write(952);
      reqTetherPkg.Write(951);
      reqTetherPkg.Write(-1);
      DrainEnumerator(tetherRpc.Action(555L, reqTetherPkg));

      var reqUndockPkg = new ZPackage();
      reqUndockPkg.Write(951);
      DrainEnumerator(undockRpc.Action(555L, reqUndockPkg));

      Assert.That(_sentRpcs.Count, Is.EqualTo(3));
      Assert.That(_sentRpcs[0].target, Is.EqualTo(555L));
      Assert.That(_sentRpcs[1].target, Is.EqualTo(555L));
      Assert.That(_sentRpcs[2].target, Is.EqualTo(555L));

      // 6. Dedicated server receiving SyncState for an unloaded vehicle updates VehicleStationDockRegistry
      var unloadedDockedPkg = new ZPackage();
      unloadedDockedPkg.Write(77777);
      unloadedDockedPkg.Write((int)StationDockPhase.Docked);
      unloadedDockedPkg.Write((int)StationDockTargetKind.Station);
      unloadedDockedPkg.Write("st_dedi");
      unloadedDockedPkg.Write(0);
      unloadedDockedPkg.Write(0);
      unloadedDockedPkg.Write(90f);
      unloadedDockedPkg.Write(true);
      Assert.That(VehicleDockRPC.ApplySyncStatePackage(unloadedDockedPkg), Is.False);
      Assert.That(VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(77777), Is.True);

      var unloadedUndockedPkg = new ZPackage();
      unloadedUndockedPkg.Write(77777);
      unloadedUndockedPkg.Write((int)StationDockPhase.Undocked);
      unloadedUndockedPkg.Write((int)StationDockTargetKind.Station);
      unloadedUndockedPkg.Write(string.Empty);
      unloadedUndockedPkg.Write(0);
      unloadedUndockedPkg.Write(-1);
      unloadedUndockedPkg.Write(0f);
      unloadedUndockedPkg.Write(false);
      Assert.That(VehicleDockRPC.ApplySyncStatePackage(unloadedUndockedPkg), Is.False);
      Assert.That(VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(77777), Is.False);
    }
    finally
    {
      _fakeIsDedicated = false;
      _fakeIsServer = true;
      _fakeNvIsValid = true;
      _fakeNvIsOwner = true;
      _fakeNvHasOwner = true;
      znetField?.SetValue(null, prevZNet);
      zroutedField?.SetValue(null, prevZRouted);
      harmony.UnpatchAll(harmony.Id);
    }
  }

  [Test]
  public void DockedVehicle_SpawnsInDockedStateAtExactZdoPose_SurvivesStationLoadOrder_AndSafeSnapsWithoutLaunchingPlayers()
  {
    var station = CreateStation("st_persist", "Safe Quay", new Vector3(24f, 4f, -12f), Quaternion.Euler(0f, 30f, 0f), new Vector3(0f, 0f, 6f));
    station.ApplyMinDockClearance(2f, persistToZdo: false);
    station.ApplyEntryExitOffset(new Vector3(0f, 0f, 5f), persistToZdo: false);

    var zdoHarmony = new Harmony($"com.valheimvehicles.tests.dockspawn.{Guid.NewGuid():N}");
    _fakeZdos.Clear();
    _zdoStrings.Clear();
    _zdoInts.Clear();
    _zdoIntHashes.Clear();
    _zdoFloats.Clear();
    _zdoBools.Clear();
    _zdoVec3s.Clear();
    _zdoVec3Hashes.Clear();
    _zdoPositions.Clear();
    _zdoRotations.Clear();

    try
    {
      PatchFakeZdoMethods(zdoHarmony);

      // 1. Original ship docks at station -> persists exact dock position, rotation, and exit pose to ZDO
      var origRig = CreateVehicleRig("OrigShip", 971, new Vector3(16f, 4f, -12f), Quaternion.Euler(0f, 15f, 0f), VehicleVariant.Air);
      var (nv, zdo) = CreateFakeZNetViewAndZdo(102u);
      origRig.Manager.m_nview = nv;

      Assert.That(origRig.Dock.BeginStationDock(station, 0, 90, out _), Is.True);
      for (var i = 0; i < 160 && origRig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
      {
        origRig.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();
      }
      Assert.That(origRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(origRig.Dock.TryGetAuthoritativeStationDockPose(out var exactDockPos, out var exactDockRot), Is.True);
      Assert.That(_zdoPositions[zdo], Is.EqualTo(exactDockPos));
      Assert.That(Quaternion.Angle(_zdoRotations[zdo], exactDockRot), Is.LessThan(0.01f));
      Assert.That(_zdoVec3s[(zdo, VehicleZdoVars.DockedPosition)], Is.EqualTo(exactDockPos));

      // 2. Simulate zone reload where vehicle spawns BEFORE VehicleStationComponent has registered in ActiveById!
      VehicleStationComponent.ActiveById.Clear();
      VehicleStationDockRegistry.Reset();

      var spawnedGo = new GameObject("RespawnedShip");
      // Intentionally start slightly off-pose to prove spawn restore places it directly at exact dock pose.
      spawnedGo.transform.position = exactDockPos + new Vector3(2f, 1f, -2f);
      spawnedGo.transform.rotation = Quaternion.Euler(12f, 180f, -9f);

      var spawnedBody = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
      _harness.Registry.RegisterComponent(spawnedGo, spawnedBody);
      spawnedBody.position = spawnedGo.transform.position;
      spawnedBody.rotation = spawnedGo.transform.rotation;
      spawnedBody.isKinematic = false;
      spawnedBody.useGravity = true;

      var spawnedMv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
      _harness.Registry.RegisterComponent(spawnedGo, spawnedMv);
      spawnedMv.m_body = spawnedBody;

      var spawnedPiecesGo = new GameObject("RespawnedPieces");
      var spawnedPiecesBody = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
      _harness.Registry.RegisterComponent(spawnedPiecesGo, spawnedPiecesBody);
      spawnedPiecesBody.position = spawnedGo.transform.position;
      spawnedPiecesBody.rotation = spawnedGo.transform.rotation;
      var spawnedPieces = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
      VpcDockClampsField.SetValue(spawnedPieces, new List<VehicleDockClampComponent>());
      VpcAllCollidersField.SetValue(spawnedPieces, new List<Collider>());
      spawnedPieces.m_localRigidbody = spawnedPiecesBody;
      _harness.Registry.RegisterComponent(spawnedPiecesGo, spawnedPieces);

      var spawnedVm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
      VmPersistentIdField.SetValue(spawnedVm, 972);
      spawnedVm.vehicleVariant = VehicleVariant.Air;
      spawnedVm.MovementController = spawnedMv;
      spawnedVm.PiecesController = spawnedPieces;
      spawnedVm.m_nview = nv;
      _harness.Registry.RegisterComponent(spawnedGo, spawnedVm);
      spawnedMv.Manager = spawnedVm;
      spawnedPieces.Manager = spawnedVm;
      VehicleManager.VehicleInstances[972] = spawnedVm;

      // VehicleManager.InitializeDockController() runs on spawn -> immediately docked at exact pose!
      spawnedVm.InitializeDockController();
      var spawnedDock = spawnedVm.DockController;
      Assert.That(spawnedDock, Is.Not.Null);
      Assert.That(spawnedDock!.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(spawnedVm.IsDocked(), Is.True);
      Assert.That(spawnedBody.isKinematic, Is.True);
      Assert.That(spawnedBody.useGravity, Is.False);
      Assert.That(spawnedDock.AreDamageCollidersDisabled, Is.True);
      Assert.That(Vector3.Distance(spawnedGo.transform.position, exactDockPos), Is.LessThan(0.001f));
      Assert.That(Quaternion.Angle(spawnedGo.transform.rotation, exactDockRot), Is.LessThan(0.01f));
      Assert.That(Vector3.Distance(spawnedBody.position, exactDockPos), Is.LessThan(0.001f));
      Assert.That(Vector3.Distance(spawnedPiecesBody.position, exactDockPos), Is.LessThan(0.001f));
      Assert.That(VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(972), Is.True);

      // TickFixedUpdate while station has NOT spawned yet stays safely docked during grace period!
      for (var i = 0; i < 10; i++)
      {
        Assert.That(spawnedDock.TickFixedUpdate(0.5f), Is.True);
      }
      Assert.That(spawnedDock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(_zdoStrings[(zdo, VehicleZdoVars.DockedStationId)], Is.EqualTo("st_persist"));

      // Station finishes spawning -> resolves seamlessly on next tick!
      VehicleStationComponent.ActiveById["st_persist"] = station;
      Assert.That(spawnedDock.TickFixedUpdate(0.25f), Is.True);
      Assert.That(spawnedDock.DockedStation, Is.SameAs(station));

      // 3. Large pose drift while docked snaps safely WITHOUT swept Rigidbody.Move impulse and carries unattached onboard player safely
      var onboard = (VehicleOnboardController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleOnboardController));
      typeof(VehicleOnboardController).GetField("m_localPlayers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(onboard, new HashSet<Player>());
      _harness.Registry.RegisterComponent(spawnedGo, onboard);
      spawnedVm.OnboardController = onboard;
      var playerGo = new GameObject("DeckPlayer");
      var playerBody = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
      _harness.Registry.RegisterComponent(playerGo, playerBody);
      playerBody.isKinematic = false;
      playerBody.linearVelocity = new Vector3(10f, 5f, 0f);
      var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
      _harness.Registry.RegisterComponent(playerGo, player);
      typeof(Character).GetField("m_body", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(player, playerBody);
      onboard.m_localPlayers.Add(player);

      var driftedPos = exactDockPos + new Vector3(5f, 0f, 0f);
      var driftedRot = exactDockRot * Quaternion.Euler(0f, 45f, 0f);
      spawnedBody.position = driftedPos;
      spawnedBody.rotation = driftedRot;
      playerGo.transform.position = driftedPos + driftedRot * new Vector3(0f, 1.5f, 1f);
      _zdoPositions[zdo] = driftedPos;
      _zdoRotations[zdo] = driftedRot;

      Assert.That(spawnedDock.TickFixedUpdate(0.02f), Is.True);
      Assert.That(Vector3.Distance(spawnedBody.position, exactDockPos), Is.LessThan(0.001f));
      Assert.That(Quaternion.Angle(spawnedBody.rotation, exactDockRot), Is.LessThan(0.01f));
      Assert.That(Vector3.Distance(_zdoPositions[zdo], exactDockPos), Is.LessThan(0.001f));
      Assert.That(Quaternion.Angle(_zdoRotations[zdo], exactDockRot), Is.LessThan(0.01f));
      Assert.That(playerBody.linearVelocity, Is.EqualTo(Vector3.zero));
      Assert.That(Vector3.Distance(playerGo.transform.position, exactDockPos + exactDockRot * new Vector3(0f, 1.5f, 1f)), Is.LessThan(0.01f));

      // Small sub-0.5m drift uses smooth micro-correction
      spawnedBody.position = exactDockPos + new Vector3(0.05f, 0f, 0f);
      Assert.That(spawnedDock.TickFixedUpdate(0.02f), Is.True);
      _scope.RigidbodyModule!.SimulateStep();
      Assert.That(Vector3.Distance(spawnedBody.position, exactDockPos), Is.LessThan(0.01f));

      // Undock & Exit after reload STILL has restored exit pose and enters guided ExitingDock!
      Assert.That(spawnedDock.BeginUndock(clearZdo: true, useGuidedExit: true), Is.True);
      Assert.That(spawnedDock.CurrentPhase, Is.EqualTo(StationDockPhase.ExitingDock));
      Assert.That(_zdoStrings[(zdo, VehicleZdoVars.DockedStationId)], Is.Empty);

      // 4. Restored vehicle whose station genuinely does NOT exist auto-undocks after grace window expires
      VehicleStationComponent.ActiveById.Clear();
      _zdoStrings[(zdo, VehicleZdoVars.DockedStationId)] = "st_missing_forever";
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.DockedStationId.GetStableHashCode(), "st_missing_forever");
      _zdoVec3s[(zdo, VehicleZdoVars.DockedPosition)] = exactDockPos;
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.DockedPosition.GetStableHashCode(), exactDockPos);
      var orphanSpawnRig = CreateVehicleRig("OrphanDockedShip", 973, exactDockPos, exactDockRot, VehicleVariant.Air);
      orphanSpawnRig.Manager.m_nview = nv;
      orphanSpawnRig.Dock.RestoreFromZdo();
      Assert.That(orphanSpawnRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(orphanSpawnRig.Dock.TickFixedUpdate(5f), Is.True);
      Assert.That(orphanSpawnRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(orphanSpawnRig.Dock.TickFixedUpdate(15f), Is.False);
      Assert.That(orphanSpawnRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));

      // 5. Restored vehicle-tethered child whose parent spawns late survives grace window and resolves once parent spawns,
      //    and another whose parent never spawns auto-undocks after grace expiry.
      _zdoStrings[(zdo, VehicleZdoVars.DockedStationId)] = string.Empty;
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.DockedStationId.GetStableHashCode(), string.Empty);
      _zdoIntHashes[(zdo, VehicleZdoVars.MBParentId)] = 979;
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.MBParentId, 979);
      var lateChildRig = CreateVehicleRig("LateChildShip", 974, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      lateChildRig.Manager.m_nview = nv;
      lateChildRig.Dock.RestoreFromZdo();
      Assert.That(lateChildRig.Dock.IsTetheredToVehicle, Is.True);
      Assert.That(lateChildRig.Dock.TickFixedUpdate(2f), Is.True);
      Assert.That(lateChildRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      var lateParentRig = CreateVehicleRig("LateParentShip", 979, new Vector3(10f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
      Assert.That(lateChildRig.Dock.TickFixedUpdate(0.1f), Is.True);
      Assert.That(lateChildRig.Dock.DockedParentVehicle, Is.SameAs(lateParentRig.Manager));

      _zdoIntHashes[(zdo, VehicleZdoVars.MBParentId)] = 988;
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.MBParentId, 988);
      var missingParentChild = CreateVehicleRig("MissingParentChild", 976, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      missingParentChild.Manager.m_nview = nv;
      missingParentChild.Dock.RestoreFromZdo();
      Assert.That(missingParentChild.Dock.TickFixedUpdate(20f), Is.False);
      Assert.That(missingParentChild.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));

      // 6. Legacy save without DockedPosition falls back to current position and syncs zsyncTransform cache
      _zdoIntHashes.Remove((zdo, VehicleZdoVars.MBParentId));
      _zdoStrings[(zdo, VehicleZdoVars.DockedStationId)] = "st_persist";
      _zdoVec3s.Remove((zdo, VehicleZdoVars.DockedPosition));
      _zdoVec3s.Remove((zdo, VehicleZdoVars.DockedExitPosition));
      ZDOExtraData.Release(zdo, zdo.m_uid);
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.DockedStationId.GetStableHashCode(), "st_persist");
      VehicleStationComponent.ActiveById["st_persist"] = station;
      var legacyRig = CreateVehicleRig("LegacyDockedShip", 977, new Vector3(12f, 3f, -4f), Quaternion.Euler(0f, 90f, 0f), VehicleVariant.Air);
      var zsync = (VehicleZSyncTransform)RuntimeHelpers.GetUninitializedObject(typeof(VehicleZSyncTransform));
      legacyRig.Movement.zsyncTransform = zsync;
      legacyRig.Manager.m_nview = nv;
      legacyRig.Dock.ApplyRestoredDockPoseAndSafety(); // no-op while Undocked
      legacyRig.Dock.RestoreFromZdo();
      Assert.That(legacyRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(legacyRig.Dock.TargetPosition, Is.EqualTo(new Vector3(12f, 3f, -4f)));
      Assert.That(zsync.m_positionCached, Is.EqualTo(new Vector3(12f, 3f, -4f)));
      Assert.That(zsync.m_velocityCached, Is.EqualTo(Vector3.zero));

      // 7. EnsureRestoredFromZdo retries until ZNetView becomes valid; TryGetAuthoritativeStationDockPose false when undocked
      var delayedRig = CreateVehicleRig("DelayedNvShip", 975, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      Assert.That(delayedRig.Dock.EnsureRestoredFromZdo(), Is.False);
      Assert.That(delayedRig.Dock.TryGetAuthoritativeStationDockPose(out _, out _), Is.False);
      delayedRig.Manager.m_nview = nv;
      Assert.That(delayedRig.Dock.EnsureRestoredFromZdo(), Is.True);
      Assert.That(delayedRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(delayedRig.Dock.TryGetAuthoritativeStationDockPose(out _, out _), Is.True);
    }
    finally
    {
      ReleaseAllFakeZdos();
      _fakeZdos.Clear();
      zdoHarmony.UnpatchAll(zdoHarmony.Id);
    }
  }

  [Test]
  public void SyncStatePackage_RoundTripsTargetPose_And_NonOwnerHoldsExactPoseWithoutDrift()
  {
    var station = CreateStation("st_sync_pose", "Sync Pose Pier", new Vector3(10f, 0f, 0f), Quaternion.identity, Vector3.zero);
    var rig = CreateVehicleRig("SyncPoseShip", 981, new Vector3(1f, 2f, 3f), Quaternion.identity, VehicleVariant.Water);
    var targetPos = new Vector3(14.5f, 3.25f, -6.75f);
    var targetRot = Quaternion.Euler(0f, 270f, 0f);

    var dockType = typeof(VehicleDockController);
    dockType.GetField("_currentPhase", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, StationDockPhase.Docked);
    dockType.GetField("_activeTargetKind", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, StationDockTargetKind.Station);
    dockType.GetField("_dockedStationId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, station.StationId);
    dockType.GetField("_dockedStation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, station);
    dockType.GetField("_targetPosition", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, targetPos);
    dockType.GetField("_targetRotation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, targetRot);
    dockType.GetField("_snappedWorldYawDegrees", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, 270f);

    // Full package includes targetPosition and targetRotation
    var pkg = VehicleDockRPC.SerializeSyncState(981, rig.Dock);

    // Reset target pose so ApplySyncStatePackage must restore it from the RPC payload
    dockType.GetField("_targetPosition", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, Vector3.zero);
    dockType.GetField("_targetRotation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Dock, Quaternion.identity);

    Assert.That(VehicleDockRPC.ApplySyncStatePackage(pkg), Is.True);
    Assert.That(Vector3.Distance(rig.Dock.TargetPosition, targetPos), Is.LessThan(0.001f));
    Assert.That(Quaternion.Angle(rig.Dock.TargetRotation, targetRot), Is.LessThan(0.05f));
    Assert.That(Vector3.Distance(rig.Body.position, targetPos), Is.LessThan(0.001f));
    Assert.That(Quaternion.Angle(rig.Body.rotation, targetRot), Is.LessThan(0.05f));

    // Legacy package without targetPos/targetRot still deserializes cleanly
    var legacyPkg = new ZPackage();
    legacyPkg.Write(981);
    legacyPkg.Write((int)StationDockPhase.Docked);
    legacyPkg.Write((int)StationDockTargetKind.Station);
    legacyPkg.Write(station.StationId);
    legacyPkg.Write(0);
    legacyPkg.Write(-1);
    legacyPkg.Write(90f);
    legacyPkg.Write(true);
    Assert.That(VehicleDockRPC.ApplySyncStatePackage(legacyPkg), Is.True);
    Assert.That(rig.Dock.IsDockedAtStation, Is.True);
    Assert.That(Quaternion.Angle(rig.Dock.TargetRotation, Quaternion.Euler(0f, 90f, 0f)), Is.LessThan(0.05f));

    // HoldNonOwnerStationDockPose is a no-op within tolerance and snaps when drifted beyond 1mm / 0.05deg
    var heldPos = rig.Dock.TargetPosition;
    var heldRot = rig.Dock.TargetRotation;
    Assert.That(rig.Dock.HoldNonOwnerStationDockPose(rig.Body, heldPos, heldRot), Is.False);
    rig.Body.position = heldPos + new Vector3(0f, 0.05f, 0f);
    Assert.That(rig.Dock.HoldNonOwnerStationDockPose(rig.Body, heldPos, heldRot), Is.True);
    Assert.That(Vector3.Distance(rig.Body.position, heldPos), Is.LessThan(0.001f));
  }

  [Test]
  public void NonOwnerClient_OutOfRangeOrUnavailableDockRequest_FailsLocallyWithoutSendingRpcOrFalseDockedMessage()
  {
    var station = CreateStation("st_far_peer", "Far Pier", new Vector3(500f, 0f, 0f), Quaternion.identity, Vector3.zero);
    var rig = CreateVehicleRig("RemotePeerShip", 985, Vector3.zero, Quaternion.identity, VehicleVariant.Water, withClamp: true);
    var farParent = CreateVehicleRig("FarParentShip", 986, new Vector3(500f, 0f, 0f), Quaternion.identity, VehicleVariant.Water, withClamp: true);

    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    ZdoUidField.SetValue(zdo, new ZDOID(54321L, 1u));
    NvZdoField.SetValue(nview, zdo);
    var functionsField = typeof(ZNetView).GetField("m_functions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    if (functionsField != null)
    {
      functionsField.SetValue(nview, Activator.CreateInstance(functionsField.FieldType));
    }
    _harness.Registry.RegisterComponent(rig.Go, nview);
    rig.Manager.m_nview = nview;

    var swGo = new GameObject("DockSwitch");
    swGo.transform.SetParent(rig.Pieces.transform, false);
    var sw = swGo.AddComponent<MechanismSwitch>();
    sw.SelectedAction = MechanismAction.VehicleDock;
    sw.TargetStationId = station.StationId;
    var messages = new List<string>();
    sw.PlayerMessageHandler = messages.Add;

    var harmony = new Harmony("vv.dock.nonowner.prevalidate.tests");
    var znetField = typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var zroutedField = typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                       ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var prevZNet = znetField?.GetValue(null);
    var prevZRouted = zroutedField?.GetValue(null);

    try
    {
      _sentRpcs.Clear();
      harmony.Patch(
        AccessTools.Method(typeof(RPCEntity), nameof(RPCEntity.Send),
          new[] { typeof(long), typeof(ZPackage), typeof(bool) }),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(RpcEntity_Send_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNet_IsDedicated_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_IsValid_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_IsOwner_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZNetView), nameof(ZNetView.HasOwner)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZNetView_HasOwner_Prefix)));
      harmony.Patch(
        AccessTools.Method(typeof(ZDO), nameof(ZDO.GetOwner)),
        prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZDO_GetOwner_Prefix)));
      var getServerPeerMethod = AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID");
      if (getServerPeerMethod != null)
      {
        harmony.Patch(getServerPeerMethod,
          prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(ZRoutedRpc_GetServerPeerID_Prefix)));
      }

      znetField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
      zroutedField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc)));
      VehicleDockRPC.RegisterAll();

      // Non-owner client: another peer (777L) owns the vehicle ZDO
      _fakeIsDedicated = false;
      _fakeNvIsValid = true;
      _fakeNvIsOwner = false;
      _fakeNvHasOwner = true;
      _fakeZdoOwner = 777L;

      // 1. Out-of-range bound station switch must fail locally with OutOfRange, send 0 RPCs, and NOT claim "Vehicle is docked"
      Assert.That(sw.TriggerDockSequence(), Is.False);
      Assert.That(_sentRpcs.Count, Is.EqualTo(0));
      Assert.That(rig.Dock.LastFailureReason, Is.EqualTo(StationDockFailureReason.OutOfRange));
      Assert.That(messages.Count, Is.EqualTo(1));
      Assert.That(messages[0], Does.Contain("out of docking range").IgnoreCase);

      // 2. Unloaded / missing station ID fails locally with TargetUnavailable and sends 0 RPCs
      Assert.That(VehicleDockRPC.RequestStationDock(rig.Manager, "st_missing_unloaded", -1, 90), Is.False);
      Assert.That(_sentRpcs.Count, Is.EqualTo(0));
      Assert.That(rig.Dock.LastFailureReason, Is.EqualTo(StationDockFailureReason.TargetUnavailable));

      // 3. Authoritative missing station also sets LastFailureReason to TargetUnavailable
      Assert.That(
        VehicleDockRPC.ExecuteStationDockAuthoritative(rig.Manager, "st_missing_unloaded", -1, 90, out var authReason),
        Is.False);
      Assert.That(authReason, Is.EqualTo(StationDockFailureReason.TargetUnavailable));
      Assert.That(rig.Dock.LastFailureReason, Is.EqualTo(StationDockFailureReason.TargetUnavailable));

      // 4. Out-of-range vehicle tether on non-owner client fails locally with OutOfRange and sends 0 RPCs
      Assert.That(VehicleDockRPC.RequestVehicleTether(farParent.Manager, rig.Manager, -1), Is.False);
      Assert.That(_sentRpcs.Count, Is.EqualTo(0));
      Assert.That(rig.Dock.LastFailureReason, Is.EqualTo(StationDockFailureReason.OutOfRange));
    }
    finally
    {
      ReleaseAllFakeZdos();
      znetField?.SetValue(null, prevZNet);
      zroutedField?.SetValue(null, prevZRouted);
      harmony.UnpatchAll(harmony.Id);
      VehicleDockRPC.ResetForTests();
    }
  }

  private static bool IgnoreCollision_NoOp_Prefix() => false;

  [Test]
  public void VehicleTether_DisablesCollisions_PersistsAndRestoresRelativePose_AndBlocksRamDamage()
  {
    var harmony = new Harmony($"com.valheimvehicles.tests.tetherpersist.{Guid.NewGuid():N}");
    harmony.Patch(
      AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(IgnoreCollision_NoOp_Prefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(IgnoreCollision_NoOp_Prefix)));
    _zdoStrings.Clear();
    _zdoInts.Clear();
    _zdoIntHashes.Clear();
    _zdoFloats.Clear();
    _zdoBools.Clear();
    _zdoVec3s.Clear();
    _zdoVec3Hashes.Clear();
    _zdoPositions.Clear();
    _zdoRotations.Clear();
    var prevPieceOverlap = Mod_PieceOverlapConfig.PieceOverlap_Enabled;
    var tempCfgPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vv-tether-{Guid.NewGuid():N}.cfg");
    var tempCfg = new BepInEx.Configuration.ConfigFile(tempCfgPath, false);
    Mod_PieceOverlapConfig.PieceOverlap_Enabled = tempCfg.Bind("Mod: PieceOverlap", "PieceOverlap_Enabled", false);
    PatchFakeZdoMethods(harmony);
    var (nv, zdo) = CreateFakeZNetViewAndZdo(1102u);

    try
    {
      _fakeNvIsValid = true;
      _fakeNvIsOwner = true;

      var parentRig = CreateVehicleRig("MotherShip", 1101, new Vector3(10f, 0f, 0f), Quaternion.Euler(0f, 30f, 0f), VehicleVariant.Water);
      var childRig = CreateVehicleRig("ShuttleBoat", 1102, new Vector3(0f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
      _scope.Harness.Registry.RegisterComponent(childRig.Go, nv);
      childRig.Manager.m_nview = nv;
      childRig.Dock.WaterLevelProvider = _ => 0f;
      parentRig.Dock.WaterLevelProvider = _ => 0f;

      // Add colliders so active tether collision ignore pairs are tracked.
      var parentCol = parentRig.Go.AddComponent<BoxCollider>();
      var childCol = childRig.Go.AddComponent<BoxCollider>();
      parentRig.Pieces.allVehicleColliders = new List<Collider> { parentCol };
      childRig.Pieces.allVehicleColliders = new List<Collider> { childCol };
      var itemsField = typeof(global::ValheimVehicles.SharedScripts.BasePiecesController).GetField(
        "m_prefabPieceDataItems",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
      itemsField.SetValue(parentRig.Pieces, Activator.CreateInstance(itemsField.FieldType));
      itemsField.SetValue(childRig.Pieces, Activator.CreateInstance(itemsField.FieldType));
      parentRig.Pieces.m_pieces = new List<ZNetView>();
      childRig.Pieces.m_pieces = new List<ZNetView>();
      var zdoField = typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
      zdoField?.SetValue(nv, zdo);
      nv.m_persistent = true;

      Assert.That(childRig.Dock.BeginVehicleTether(parentRig.Manager, -1, out var reason), Is.True, reason.ToString());
      for (var i = 0; i < 160 && childRig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
      {
        childRig.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();
      }

      Assert.That(childRig.Dock.IsTetheredToVehicle, Is.True,
        $"Phase={childRig.Dock.CurrentPhase}, TargetKind={childRig.Dock.ActiveTargetKind}, ParentId={childRig.Dock.DockedParentVehicleId}, LastFailure={childRig.Dock.LastFailureReason}");
      Assert.That(childRig.Body.isKinematic, Is.True);
      Assert.That(childRig.Body.detectCollisions, Is.False);
      Assert.That(childRig.Dock.AreTransitCollidersDisabled, Is.True);
      Assert.That(childRig.Dock.ActiveIgnoredTetherCollisionCount, Is.GreaterThan(0));
      Assert.That(childRig.Dock.HasDockedParentLocalPose, Is.True);
      Assert.That(childRig.Movement.m_frozenSync, Is.Not.Null);
      Assert.That(childRig.Movement.m_frozenSync!.isFrozen, Is.True);

      var savedLocalPos = childRig.Dock.DockedParentLocalPosition;
      var savedLocalRot = childRig.Dock.DockedParentLocalRotation;
      Assert.That(_zdoIntHashes[(zdo, VehicleZdoVars.MBParentId)], Is.EqualTo(1101));
      Assert.That(_zdoVec3s[(zdo, VehicleZdoVars.DockedParentLocalPosition)], Is.EqualTo(savedLocalPos));

      // Verify relative physics syncing when parent moves.
      var movedParentPos = new Vector3(50f, 2f, -20f);
      var movedParentRot = Quaternion.Euler(0f, 120f, 0f);
      parentRig.Body.position = movedParentPos;
      parentRig.Body.rotation = movedParentRot;
      parentRig.Go.transform.SetPositionAndRotation(movedParentPos, movedParentRot);
      childRig.Dock.TickFixedUpdate(0.05f);
      _scope.RigidbodyModule!.SimulateStep();
      var expectedChildPos = movedParentPos + movedParentRot * savedLocalPos;
      var expectedChildRot = movedParentRot * savedLocalRot;
      Assert.That(Vector3.Distance(childRig.Body.position, expectedChildPos), Is.LessThan(0.05f));
      Assert.That(Quaternion.Angle(childRig.Body.rotation, expectedChildRot), Is.LessThan(1f));

      // Verify FrozenRigidbodySync FixedUpdate syncs even without the old bogus worldPos+frozenLocalPos bug.
      Assert.That(childRig.Movement.m_frozenSync.FrozenLocalPos, Is.EqualTo(savedLocalPos));

      // Verify VehicleRamAoe blocks damage both parent -> child and child -> parent, including when only DockedParentVehicleId is set.
      var parentRam = parentRig.Go.AddComponent<VehicleRamAoe>();
      parentRam.m_vehicle = parentRig.Manager;
      var childRam = childRig.Go.AddComponent<VehicleRamAoe>();
      childRam.m_vehicle = childRig.Manager;
      VehiclePiecesController.m_prefabPieceColliderToIdMap[parentCol] = 1101;
      VehiclePiecesController.m_prefabPieceColliderToIdMap[childCol] = 1102;
      Assert.That(parentRam.TryIgnoreVehicleCollider(childCol), Is.True);
      Assert.That(childRam.TryIgnoreVehicleCollider(parentCol), Is.True);

      // Clear parent/child maps to simulate simultaneous spawn before maps are populated.
      VehicleManager.VehicleParentToChildrenMap.Clear();
      VehicleManager.VehicleChildToParentMap.Clear();
      Assert.That(parentRam.TryIgnoreVehicleCollider(childCol), Is.True);
      Assert.That(childRam.TryIgnoreVehicleCollider(parentCol), Is.True);

      // Simulate new session: child spawns BEFORE parent, then parent spawns at a new position.
      VehicleManager.VehicleInstances.Remove(1101);
      var restoredChildRig = CreateVehicleRig("RestoredShuttle", 1102, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      restoredChildRig.Manager.m_nview = nv;
      restoredChildRig.Go.AddComponent<BoxCollider>();
      restoredChildRig.Dock.RestoreFromZdo();
      Assert.That(restoredChildRig.Dock.IsTetheredToVehicle, Is.True);
      Assert.That(restoredChildRig.Body.isKinematic, Is.True);
      Assert.That(restoredChildRig.Body.detectCollisions, Is.False);
      Assert.That(restoredChildRig.Dock.IsStationDockedNoDamageActive, Is.True);

      // Parent spawns later at a completely new pose -> child snaps to parent's transformed local offset & re-enables frozen sync + collision ignore.
      var lateParentPos = new Vector3(100f, 5f, 40f);
      var lateParentRot = Quaternion.Euler(0f, -45f, 0f);
      var lateParentRig = CreateVehicleRig("LateMotherShip", 1101, lateParentPos, lateParentRot, VehicleVariant.Water);
      lateParentRig.Go.AddComponent<BoxCollider>();

      Assert.That(restoredChildRig.Dock.TickFixedUpdate(0.05f), Is.True);
      Assert.That(restoredChildRig.Dock.DockedParentVehicle, Is.SameAs(lateParentRig.Manager));
      Assert.That(restoredChildRig.Movement.m_frozenSync, Is.Not.Null);
      Assert.That(restoredChildRig.Movement.m_frozenSync!.isFrozen, Is.True);
      Assert.That(restoredChildRig.Body.detectCollisions, Is.False);
      Assert.That(restoredChildRig.Dock.ActiveIgnoredTetherCollisionCount, Is.GreaterThan(0));
      var restoredExpectedPos = lateParentPos + lateParentRot * savedLocalPos;
      var restoredExpectedRot = lateParentRot * savedLocalRot;
      Assert.That(Vector3.Distance(restoredChildRig.Body.position, restoredExpectedPos), Is.LessThan(0.05f));
      Assert.That(Quaternion.Angle(restoredChildRig.Body.rotation, restoredExpectedRot), Is.LessThan(1f));

      // Rebuilding colliders refreshes active tether collision ignore pairs without throwing.
      lateParentRig.Pieces.IgnoreAllVehicleColliders();
      Assert.That(restoredChildRig.Dock.ActiveIgnoredTetherCollisionCount, Is.GreaterThan(0));

      // Undocking clears active tether collision ignores and restores detectCollisions.
      Assert.That(restoredChildRig.Dock.BeginUndock(clearZdo: true, immediate: true), Is.True);
      Assert.That(restoredChildRig.Dock.ActiveIgnoredTetherCollisionCount, Is.EqualTo(0));
      Assert.That(restoredChildRig.Body.detectCollisions, Is.True);
      Assert.That(restoredChildRig.Dock.HasDockedParentLocalPose, Is.False);
    }
    finally
    {
      Mod_PieceOverlapConfig.PieceOverlap_Enabled = prevPieceOverlap;
      if (System.IO.File.Exists(tempCfgPath)) System.IO.File.Delete(tempCfgPath);
      VehiclePiecesController.m_prefabPieceColliderToIdMap.Clear();
      ReleaseAllFakeZdos();
      harmony.UnpatchAll(harmony.Id);
    }
  }

  [Test]
  public void DockingSafetyAndMultiplayerAudit_PiecesRigidbody_RpcLocalPose_OwnershipHandoff_MovingParent_AndTeleportSnap()
  {
    var harmony = new Harmony($"com.valheimvehicles.tests.dockaudit.{Guid.NewGuid():N}");
    harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(IgnoreCollision_NoOp_Prefix)));

    var prevNoDamage = DockingConfig.DisableDamageWhileStationDocked!.Value;
    try
    {
      // 1. Separate root PiecesController with its own m_localRigidbody, Collider, and ImpactEffect
      var parentRig = CreateVehicleRig("AuditParent", 1201, new Vector3(10f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
      var childRig = CreateVehicleRig("AuditChild", 1202, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      var thirdPartyRig = CreateVehicleRig("ThirdPartyShip", 1203, new Vector3(5f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);

      var childPiecesGo = new GameObject("AuditChildPiecesRoot");
      var childPiecesBody = childPiecesGo.AddComponent<Rigidbody>();
      var childPieceCol = childPiecesGo.AddComponent<BoxCollider>();
      var childImpact = childPiecesGo.AddComponent<ImpactEffect>();
      childRig.Pieces.m_localRigidbody = childPiecesBody;
      _harness.Registry.RegisterComponent(childPiecesGo, childRig.Pieces);

      var parentPiecesGo = new GameObject("AuditParentPiecesRoot");
      var parentPieceCol = parentPiecesGo.AddComponent<BoxCollider>();
      _harness.Registry.RegisterComponent(parentPiecesGo, parentRig.Pieces);

      // Even if DisableDamageWhileStationDocked is false, transit MUST force zero damage & disable PiecesController m_localRigidbody collisions
      DockingConfig.DisableDamageWhileStationDocked.Value = false;
      Assert.That(childRig.Dock.BeginVehicleTether(parentRig.Manager, -1, out var startReason), Is.True, startReason.ToString());
      Assert.That(childRig.Dock.IsEnteringDock, Is.True);
      Assert.That(childRig.Dock.IsStationDockedNoDamageActive, Is.True);
      Assert.That(childRig.Body.detectCollisions, Is.False);
      Assert.That(childPiecesBody.detectCollisions, Is.False);
      Assert.That(childImpact.enabled, Is.False);
      Assert.That(childRig.Dock.ActiveIgnoredTetherCollisionCount, Is.GreaterThan(0));

      // Third-party VehicleRamAoe ignores a ship currently in docking transit
      var thirdPartyRam = thirdPartyRig.Go.AddComponent<VehicleRamAoe>();
      thirdPartyRam.m_vehicle = thirdPartyRig.Manager;
      VehiclePiecesController.m_prefabPieceColliderToIdMap[childPieceCol] = 1202;
      Assert.That(thirdPartyRam.TryIgnoreVehicleCollider(childPieceCol), Is.True);

      // 2. Moving parent during approach: parent moves + rotates, child tracks live target pose and docks cleanly
      DockingConfig.DisableDamageWhileStationDocked.Value = true;
      var movedParentPos = new Vector3(14f, 0f, 3f);
      var movedParentRot = Quaternion.Euler(0f, 45f, 0f);
      parentRig.Body.position = movedParentPos;
      parentRig.Body.rotation = movedParentRot;
      parentRig.Go.transform.SetPositionAndRotation(movedParentPos, movedParentRot);

      for (var i = 0; i < 160 && childRig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
      {
        childRig.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();
      }
      Assert.That(childRig.Dock.IsTetheredToVehicle, Is.True);
      Assert.That(childPiecesBody.detectCollisions, Is.False);
      Assert.That(childRig.Dock.TryGetAuthoritativeDockedPose(out var authPos, out var authRot), Is.True);
      Assert.That(Vector3.Distance(authPos, childRig.Body.position), Is.LessThan(0.1f));
      Assert.That(Quaternion.Angle(authRot, childRig.Body.rotation), Is.LessThan(1f));

      // 3. Parent teleports > 150m -> FrozenRigidbodySync snaps child cleanly via OnLargeJumpSnap instead of stranding
      var teleportPos = new Vector3(400f, 10f, -300f);
      var teleportRot = Quaternion.Euler(0f, 135f, 0f);
      parentRig.Body.position = teleportPos;
      parentRig.Body.rotation = teleportRot;
      parentRig.Go.transform.SetPositionAndRotation(teleportPos, teleportRot);
      childRig.Dock.TickFixedUpdate(0.05f);
      var expectedTeleportPos = teleportPos + teleportRot * childRig.Dock.DockedParentLocalPosition;
      Assert.That(Vector3.Distance(childRig.Body.position, expectedTeleportPos), Is.LessThan(0.05f));

      // Also cover FrozenRigidbodySync fallback direct snap (when OnLargeJumpSnap is null) and FrozenLocalRot getter
      var prevSnapCb = childRig.Movement.m_frozenSync!.OnLargeJumpSnap;
      Assert.That(Quaternion.Angle(childRig.Movement.m_frozenSync.FrozenLocalRot, childRig.Dock.DockedParentLocalRotation), Is.LessThan(0.1f));
      childRig.Movement.m_frozenSync.OnLargeJumpSnap = null;
      var fallbackTeleportPos = new Vector3(800f, 10f, -300f);
      parentRig.Body.position = fallbackTeleportPos;
      childRig.Movement.m_frozenSync.FixedUpdate();
      Assert.That(Vector3.Distance(childRig.Body.position, fallbackTeleportPos + teleportRot * childRig.Dock.DockedParentLocalPosition), Is.LessThan(0.05f));
      childRig.Movement.m_frozenSync.OnLargeJumpSnap = prevSnapCb;
      parentRig.Body.position = teleportPos;
      childRig.Dock.TickFixedUpdate(0.05f);

      // 4. Multiplayer RPC sync preserves exact relative local pose on remote peer even from stale position
      var syncPkg = VehicleDockRPC.SerializeSyncState(1202, childRig.Dock);
      var remoteChild = CreateVehicleRig("RemoteChild", 1204, new Vector3(-999f, 0f, -999f), Quaternion.identity, VehicleVariant.Water);
      VehicleManager.VehicleInstances[1202] = remoteChild.Manager;
      Assert.That(VehicleDockRPC.ApplySyncStatePackage(syncPkg), Is.True);
      Assert.That(remoteChild.Dock.HasDockedParentLocalPose, Is.True);
      Assert.That(remoteChild.Dock.DockedParentLocalPosition, Is.EqualTo(childRig.Dock.DockedParentLocalPosition));
      Assert.That(Vector3.Distance(remoteChild.Body.position, expectedTeleportPos), Is.LessThan(0.05f));
      Assert.That(remoteChild.Dock.TryGetAuthoritativeDockedPose(out var remoteAuthPos, out _), Is.True);
      Assert.That(Vector3.Distance(remoteAuthPos, expectedTeleportPos), Is.LessThan(0.05f));

      // 5. Mid-approach ownership handoff: remote peer receives Translating with target pose & zero local durations,
      //    then becomes owner and smoothly completes docking instead of freezing.
      var handoffChild = CreateVehicleRig("HandoffChild", 1205, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      handoffChild.Dock.ApplySyncedState(
        StationDockPhase.Translating,
        StationDockTargetKind.Vehicle,
        string.Empty,
        1201,
        0,
        0f,
        true,
        targetPosition: new Vector3(4f, 0f, 0f),
        targetRotation: Quaternion.identity);
      for (var i = 0; i < 80 && handoffChild.Dock.CurrentPhase != StationDockPhase.Docked; i++)
      {
        handoffChild.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();
      }
      Assert.That(handoffChild.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
      Assert.That(Vector3.Distance(handoffChild.Body.position, new Vector3(4f, 0f, 0f)), Is.LessThan(0.1f));

      // 6. Parent sailing far out of range mid-approach safely aborts with OutOfRange
      var abortParent = CreateVehicleRig("AbortParent", 1206, new Vector3(8f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
      var abortChild = CreateVehicleRig("AbortChild", 1207, Vector3.zero, Quaternion.identity, VehicleVariant.Water);
      Assert.That(abortChild.Dock.BeginVehicleTether(abortParent.Manager, -1, out _), Is.True);
      abortParent.Body.position = new Vector3(200f, 0f, 0f);
      abortParent.Go.transform.position = new Vector3(200f, 0f, 0f);
      Assert.That(abortChild.Dock.TickFixedUpdate(0.05f), Is.False);
      Assert.That(abortChild.Dock.LastFailureReason, Is.EqualTo(StationDockFailureReason.OutOfRange));
      Assert.That(abortChild.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));

      // Silence unused local warning
      Assert.That(parentPieceCol, Is.Not.Null);
    }
    finally
    {
      DockingConfig.DisableDamageWhileStationDocked.Value = prevNoDamage;
      VehiclePiecesController.m_prefabPieceColliderToIdMap.Clear();
      VehicleRamAoe.ColliderVehicleIdMap.Clear();
      harmony.UnpatchAll(harmony.Id);
    }
  }

  [Test]
  public void VehicleTether_PullThroughBaseClusterAndBystanderVehicles_ChildBypass_MutualReleaseImmunity_AndReloadReset()
  {
    var harmony = new Harmony($"com.valheimvehicles.tests.clusterpull.{Guid.NewGuid():N}");
    harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleDockControllerTests), nameof(IgnoreCollision_NoOp_Prefix)));

    var prevNoDamage = DockingConfig.DisableDamageWhileStationDocked!.Value;
    var prevRange = DockingConfig.StationDockRangeMeters!.Value;
    try
    {
      // Disable config toggle to prove transit/child safety and mutual release immunity do NOT rely on it.
      DockingConfig.DisableDamageWhileStationDocked.Value = false;
      DockingConfig.StationDockRangeMeters.Value = 30f;

      var parentRig = CreateVehicleRig("ClusterParent", 1301, new Vector3(20f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
      var childRig = CreateVehicleRig("ClusterChild", 1302, Vector3.zero, Quaternion.identity, VehicleVariant.Water);

      // Separate root PiecesControllers (mirrors in-game scene hierarchy).
      var parentPiecesGo = new GameObject("ClusterParentPiecesRoot");
      var parentPieceCol = parentPiecesGo.AddComponent<BoxCollider>();
      var parentDmgGo = new GameObject("ClusterParentDamageColliders");
      parentDmgGo.transform.SetParent(parentRig.Go.transform, false);
      parentRig.Movement.DamageColliders = parentDmgGo.transform;
      var parentRam = parentDmgGo.AddComponent<VehicleRamAoe>();
      parentRam.m_vehicle = parentRig.Manager;
      parentRam.CanDamage = true;
      parentRam.isReadyForCollisions = true;
      parentRam.isRebuildingCollisions = false;
      parentRam.MinimumVelocityToTriggerHit = 0f;
      _harness.Registry.RegisterComponent(parentPiecesGo, parentRig.Pieces);

      var childPiecesGo = new GameObject("ClusterChildPiecesRoot");
      var childPiecesBody = childPiecesGo.AddComponent<Rigidbody>();
      var childPieceCol = childPiecesGo.AddComponent<BoxCollider>();
      var childImpact = childPiecesGo.AddComponent<ImpactEffect>();
      childImpact.enabled = true;
      var childStakeRamGo = new GameObject("ClusterChildStakeRam");
      childStakeRamGo.transform.SetParent(childPiecesGo.transform, false);
      var childStakeRam = childStakeRamGo.AddComponent<VehicleRamAoe>();
      childStakeRam.m_vehicle = childRig.Manager;
      childStakeRam.CanDamage = true;
      childStakeRam.isReadyForCollisions = true;
      childStakeRam.isRebuildingCollisions = false;
      childStakeRam.MinimumVelocityToTriggerHit = 0f;
      childRig.Pieces.m_localRigidbody = childPiecesBody;
      _harness.Registry.RegisterComponent(childPiecesGo, childRig.Pieces);

      var childDmgGo = new GameObject("ClusterChildDamageColliders");
      childDmgGo.transform.SetParent(childRig.Go.transform, false);
      childRig.Movement.DamageColliders = childDmgGo.transform;
      var childHullRam = childDmgGo.AddComponent<VehicleRamAoe>();
      childHullRam.m_vehicle = childRig.Manager;
      childHullRam.CanDamage = true;
      childHullRam.isReadyForCollisions = true;
      childHullRam.isRebuildingCollisions = false;
      childHullRam.MinimumVelocityToTriggerHit = 0f;

      // Base piece cluster directly along the pull path (x = 4..16).
      var clusterColliders = new List<Collider>();
      for (var x = 4; x <= 16; x += 3)
      {
        var pieceGo = new GameObject($"BaseClusterPiece_{x}");
        pieceGo.transform.position = new Vector3(x, 0f, 0f);
        var col = pieceGo.AddComponent<BoxCollider>();
        var piece = (Piece)RuntimeHelpers.GetUninitializedObject(typeof(Piece));
        _harness.Registry.RegisterComponent(pieceGo, piece);
        var wnt = (WearNTear)RuntimeHelpers.GetUninitializedObject(typeof(WearNTear));
        _harness.Registry.RegisterComponent(pieceGo, wnt);
        clusterColliders.Add(col);
      }

      // Two armed bystander vehicles parked directly in the middle of the pull path.
      var bystanderA = CreateVehicleRig("BystanderA", 1303, new Vector3(7f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
      var bystanderB = CreateVehicleRig("BystanderB", 1304, new Vector3(13f, 0f, 0f), Quaternion.identity, VehicleVariant.Water);
      var bystanderAPiecesGo = new GameObject("BystanderAPiecesRoot");
      var bystanderACol = bystanderAPiecesGo.AddComponent<BoxCollider>();
      _harness.Registry.RegisterComponent(bystanderAPiecesGo, bystanderA.Pieces);
      var bystanderBPiecesGo = new GameObject("BystanderBPiecesRoot");
      var bystanderBCol = bystanderBPiecesGo.AddComponent<BoxCollider>();
      _harness.Registry.RegisterComponent(bystanderBPiecesGo, bystanderB.Pieces);

      var bystanderARam = bystanderA.Go.AddComponent<VehicleRamAoe>();
      bystanderARam.m_vehicle = bystanderA.Manager;
      bystanderARam.CanDamage = true;
      bystanderARam.isReadyForCollisions = true;
      bystanderARam.isRebuildingCollisions = false;
      bystanderARam.MinimumVelocityToTriggerHit = 0f;

      var bystanderBRam = bystanderB.Go.AddComponent<VehicleRamAoe>();
      bystanderBRam.m_vehicle = bystanderB.Manager;
      bystanderBRam.CanDamage = true;
      bystanderBRam.isReadyForCollisions = true;
      bystanderBRam.isRebuildingCollisions = false;
      bystanderBRam.MinimumVelocityToTriggerHit = 0f;

      // Intentionally do NOT register childPieceCol / parentPieceCol / bystander cols in
      // m_prefabPieceColliderToIdMap or ColliderVehicleIdMap to prove GetComponentInParent fallback works.
      Assert.That(VehicleDockController.IsSessionNoDamageVehiclePair(1301, 1302), Is.False);
      Assert.That(VehicleDockController.IsSessionNoDamageVehiclePair(0, 1302), Is.False);
      Assert.That(VehicleDockController.IsSessionNoDamageVehiclePair(1301, 1301), Is.False);

      // Phase 1: Pull child directly through base piece cluster and both bystander ships.
      Assert.That(childRig.Dock.BeginVehicleTether(parentRig.Manager, -1, out var reason), Is.True, reason.ToString());
      var transitTicks = 0;
      for (var i = 0; i < 200 && childRig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
      {
        childRig.Dock.TickFixedUpdate(0.25f);
        _scope.RigidbodyModule!.SimulateStep();

        if (childRig.Dock.IsEnteringDock)
        {
          transitTicks++;
          Assert.That(childRig.Body.isKinematic, Is.True);
          Assert.That(childRig.Body.detectCollisions, Is.False);
          Assert.That(childPiecesBody.detectCollisions, Is.False);
          Assert.That(childDmgGo.activeSelf, Is.False);
          Assert.That(childHullRam.CanDamage, Is.False);
          Assert.That(childStakeRam.CanDamage, Is.False);
          Assert.That(childImpact.enabled, Is.False);
          Assert.That(childRig.Dock.IsStationDockedNoDamageActive, Is.True);

          for (var c = 0; c < clusterColliders.Count; c++)
          {
            Assert.That(childHullRam.ShouldHit(clusterColliders[c]), Is.False);
            Assert.That(childStakeRam.ShouldHit(clusterColliders[c]), Is.False);
          }

          // Armed bystanders ignore the unregistered collider on the transiting child ship.
          Assert.That(bystanderARam.TryIgnoreVehicleCollider(childPieceCol), Is.True);
          Assert.That(bystanderARam.ShouldHit(childPieceCol), Is.False);
          Assert.That(bystanderBRam.TryIgnoreVehicleCollider(childPieceCol), Is.True);
          Assert.That(bystanderBRam.ShouldHit(childPieceCol), Is.False);
        }
      }

      Assert.That(transitTicks, Is.GreaterThan(0));
      Assert.That(childRig.Dock.IsTetheredToVehicle, Is.True);

      // Phase 2: While docked, child damage stays completely bypassed; parent remains active for unrelated hits.
      Assert.That(childRig.Body.isKinematic, Is.True);
      Assert.That(childRig.Body.detectCollisions, Is.False);
      Assert.That(childPiecesBody.detectCollisions, Is.False);
      Assert.That(childDmgGo.activeSelf, Is.False);
      Assert.That(childHullRam.CanDamage, Is.False);
      Assert.That(childStakeRam.CanDamage, Is.False);
      Assert.That(childImpact.enabled, Is.False);
      Assert.That(childRig.Dock.IsStationDockedNoDamageActive, Is.True);
      Assert.That(childHullRam.IsVehicleStationDockedNoDamage(), Is.True);

      Assert.That(parentRig.Body.isKinematic, Is.False);
      Assert.That(parentRig.Body.detectCollisions, Is.True);
      Assert.That(parentDmgGo.activeSelf, Is.True);
      Assert.That(parentRam.CanDamage, Is.True);
      Assert.That(parentRam.TryIgnoreVehicleCollider(bystanderACol), Is.False);
      Assert.That(parentRam.TryIgnoreVehicleCollider(bystanderBCol), Is.False);
      Assert.That(parentRam.TryIgnoreVehicleCollider(childPieceCol), Is.True);
      Assert.That(parentRam.ShouldHit(childPieceCol), Is.False);

      // Phase 3: Release child -> child colliders/rams turn back ON, but parent & child stay mutually immune.
      Assert.That(childRig.Dock.BeginUndock(clearZdo: false, immediate: true), Is.True);
      childRig.Dock.TickFixedUpdate(2.5f);
      Assert.That(childRig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));

      Assert.That(childRig.Body.isKinematic, Is.False);
      Assert.That(childRig.Body.detectCollisions, Is.True);
      Assert.That(childPiecesBody.detectCollisions, Is.True);
      Assert.That(childDmgGo.activeSelf, Is.True);
      Assert.That(childHullRam.CanDamage, Is.True);
      Assert.That(childStakeRam.CanDamage, Is.True);
      Assert.That(childImpact.enabled, Is.True);

      // Unrelated bystanders are targetable again after release.
      Assert.That(childHullRam.TryIgnoreVehicleCollider(bystanderACol), Is.False);

      // Parent and released child remain mutually immune for the rest of the session.
      Assert.That(VehicleDockController.IsSessionNoDamageVehiclePair(1301, 1302), Is.True);
      Assert.That(VehicleDockController.IsSessionNoDamageVehiclePair(1302, 1301), Is.True);
      Assert.That(childHullRam.TryIgnoreVehicleCollider(parentPieceCol), Is.True);
      Assert.That(childHullRam.ShouldHit(parentPieceCol), Is.False);
      Assert.That(parentRam.TryIgnoreVehicleCollider(childPieceCol), Is.True);
      Assert.That(parentRam.ShouldHit(childPieceCol), Is.False);

      // Phase 4: World reload clears session mutual no-damage pairs.
      WorldSessionState.ResetZdoScopedRegistries();
      Assert.That(VehicleDockController.IsSessionNoDamageVehiclePair(1301, 1302), Is.False);
      Assert.That(childHullRam.TryIgnoreVehicleCollider(parentPieceCol), Is.False);
      Assert.That(parentRam.TryIgnoreVehicleCollider(childPieceCol), Is.False);

      // Cover null collider guard
      Assert.That(parentRam.TryIgnoreVehicleCollider(null!), Is.False);
    }
    finally
    {
      DockingConfig.DisableDamageWhileStationDocked.Value = prevNoDamage;
      DockingConfig.StationDockRangeMeters.Value = prevRange;
      VehiclePiecesController.m_prefabPieceColliderToIdMap.Clear();
      VehicleRamAoe.ColliderVehicleIdMap.Clear();
      harmony.UnpatchAll(harmony.Id);
    }
  }
}
