using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.VehicleGui;
using ValheimVehicles.UI;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class DockingSafetyAndConfiguratorTests
{
  private DockingTestScope _scope = null!;

  private static readonly FieldInfo VmPersistentIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!;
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
    _scope = new DockingTestScope(enableRigidbody: true, enableUi: true, seedGameGlobals: true);
    VehicleStationComponent.ActiveById.Clear();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    VehicleStationDockRegistry.Reset();
    LogisticsBridgeRegistry.Reset();
    VehicleDockRPC.ResetForTests();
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
    _scope.Dispose();
  }

  [Test]
  public void DockingConfiguratorCore_ClampsStepsParsesAndFormats()
  {
    Assert.That(DockingConfiguratorCore.ClampClearanceMeters(float.NaN), Is.EqualTo(3f));
    Assert.That(DockingConfiguratorCore.ClampClearanceMeters(-5f), Is.EqualTo(0f));
    Assert.That(DockingConfiguratorCore.ClampClearanceMeters(99f), Is.EqualTo(30f));
    Assert.That(DockingConfiguratorCore.ResolveEffectiveClearanceMeters(2f, 4.5f), Is.EqualTo(4.5f));
    Assert.That(DockingConfiguratorCore.ResolveEffectiveClearanceMeters(5f, 3f), Is.EqualTo(5f));

    var clamped = DockingConfiguratorCore.ClampOffset(new Vector3(500f, float.NaN, -500f));
    Assert.That(clamped, Is.EqualTo(new Vector3(100f, 0f, -100f)));
    Assert.That(DockingConfiguratorCore.StepOffset(new Vector3(1f, 0f, 4f), new Vector3(0.5f, 0f, -0.5f)),
      Is.EqualTo(new Vector3(1.5f, 0f, 3.5f)));
    Assert.That(DockingConfiguratorCore.StepClearance(3f, 0.5f), Is.EqualTo(3.5f));
    Assert.That(DockingConfiguratorCore.StepClearance(3f, float.NaN), Is.EqualTo(3f));

    Assert.That(DockingConfiguratorCore.NormalizeYawDegrees(float.NaN), Is.EqualTo(0f));
    Assert.That(DockingConfiguratorCore.NormalizeYawDegrees(270f), Is.EqualTo(-90f));
    Assert.That(DockingConfiguratorCore.NormalizeYawDegrees(-270f), Is.EqualTo(90f));
    Assert.That(DockingConfiguratorCore.NormalizeYawDegrees(-0.00001f), Is.EqualTo(0f));

    Assert.That(DockingConfiguratorCore.TryParseOffset("1.5", "-2", "4", out var parsedOffset, out var offsetErr), Is.True);
    Assert.That(offsetErr, Is.Empty);
    Assert.That(parsedOffset, Is.EqualTo(new Vector3(1.5f, -2f, 4f)));
    Assert.That(DockingConfiguratorCore.TryParseOffset("bad", "0", "0", out _, out offsetErr), Is.False);
    Assert.That(offsetErr, Does.Contain("X"));
    Assert.That(DockingConfiguratorCore.TryParseOffset("0", "", "0", out _, out offsetErr), Is.False);
    Assert.That(offsetErr, Does.Contain("Y"));
    Assert.That(DockingConfiguratorCore.TryParseOffset("0", "0", "NaN", out _, out offsetErr), Is.False);
    Assert.That(offsetErr, Does.Contain("Z"));

    Assert.That(DockingConfiguratorCore.TryParseClearance("3.5", out var parsedClearance, out var clearErr), Is.True);
    Assert.That(parsedClearance, Is.EqualTo(3.5f));
    Assert.That(clearErr, Is.Empty);
    Assert.That(DockingConfiguratorCore.TryParseClearance("abc", out _, out clearErr), Is.False);
    Assert.That(clearErr, Does.Contain("valid number"));
    Assert.That(DockingConfiguratorCore.TryParseClearance("-1", out _, out clearErr), Is.False);
    Assert.That(clearErr, Does.Contain("between"));
    Assert.That(DockingConfiguratorCore.TryParseClearance("50", out _, out clearErr), Is.False);

    Assert.That(DockingConfiguratorCore.FormatNumber(float.NaN), Is.EqualTo("0"));
    Assert.That(DockingConfiguratorCore.FormatNumber(-0.000001f), Is.EqualTo("0"));
    Assert.That(DockingConfiguratorCore.FormatNumber(3.25f), Is.EqualTo("3.25"));

    // Auto-Dock radius helpers
    Assert.That(DockingConfiguratorCore.ClampAutoDockRadiusMeters(float.NaN), Is.EqualTo(8f));
    Assert.That(DockingConfiguratorCore.ClampAutoDockRadiusMeters(0.5f), Is.EqualTo(2f));
    Assert.That(DockingConfiguratorCore.ClampAutoDockRadiusMeters(99f), Is.EqualTo(30f));
    Assert.That(DockingConfiguratorCore.StepAutoDockRadius(8f, 2f), Is.EqualTo(10f));
    Assert.That(DockingConfiguratorCore.StepAutoDockRadius(8f, float.NaN), Is.EqualTo(8f));
    Assert.That(DockingConfiguratorCore.ComputeAutoDockRearmRadiusMeters(8f), Is.EqualTo(16f));
    Assert.That(DockingConfiguratorCore.ComputeAutoDockRearmRadiusMeters(8f, -5f), Is.EqualTo(16f));
    Assert.That(DockingConfiguratorCore.TryParseAutoDockRadius("12.5", out var parsedAutoDock, out var autoDockErr), Is.True);
    Assert.That(parsedAutoDock, Is.EqualTo(12.5f));
    Assert.That(autoDockErr, Is.Empty);
    Assert.That(DockingConfiguratorCore.TryParseAutoDockRadius("abc", out _, out autoDockErr), Is.False);
    Assert.That(autoDockErr, Does.Contain("valid number"));
    Assert.That(DockingConfiguratorCore.TryParseAutoDockRadius("1", out _, out autoDockErr), Is.False);
    Assert.That(autoDockErr, Does.Contain("between"));
    Assert.That(DockingConfiguratorCore.TryParseAutoDockRadius("50", out _, out autoDockErr), Is.False);

    // DockingProfileConfig factory defaults & canonical RailZdoVars keys
    var stDef = DockingProfileConfig.CreateStationDefault(new Vector3(0f, 0.5f, 8f));
    Assert.That(stDef.AutoDockEnabled, Is.False);
    Assert.That(stDef.AutoDockRadiusMeters, Is.EqualTo(8f));
    Assert.That(stDef.KeepOutBoxEnabled, Is.True);
    Assert.That(stDef.KeepOutBoxOffset, Is.EqualTo(Vector3.zero));
    Assert.That(stDef.KeepOutBoxSize, Is.EqualTo(new Vector3(6f, 4f, 6f)));
    Assert.That(stDef.KeepOutBoxYawOffset, Is.EqualTo(0f));
    var vehDef = DockingProfileConfig.CreateVehicleDefault();
    Assert.That(vehDef.AutoDockEnabled, Is.False);
    Assert.That(vehDef.MinClearanceMeters, Is.EqualTo(3f));
    Assert.That(vehDef.KeepOutBoxEnabled, Is.False);
    Assert.That(global::ValheimVehicles.Shared.Constants.RailZdoVars.HasCanonicalPrefix(
      global::ValheimVehicles.Shared.Constants.RailZdoVars.StationAutoDockEnabled), Is.True);
    Assert.That(global::ValheimVehicles.Shared.Constants.RailZdoVars.HasCanonicalPrefix(
      global::ValheimVehicles.Shared.Constants.RailZdoVars.StationAutoDockRadius), Is.True);
    Assert.That(global::ValheimVehicles.Shared.Constants.RailZdoVars.HasCanonicalPrefix(
      global::ValheimVehicles.Shared.Constants.RailZdoVars.StationKeepOutBoxEnabled), Is.True);
    Assert.That(global::ValheimVehicles.Shared.Constants.RailZdoVars.HasCanonicalPrefix(
      global::ValheimVehicles.Shared.Constants.RailZdoVars.StationKeepOutBoxOffset), Is.True);
    Assert.That(global::ValheimVehicles.Shared.Constants.RailZdoVars.HasCanonicalPrefix(
      global::ValheimVehicles.Shared.Constants.RailZdoVars.StationKeepOutBoxSize), Is.True);
    Assert.That(global::ValheimVehicles.Shared.Constants.RailZdoVars.HasCanonicalPrefix(
      global::ValheimVehicles.Shared.Constants.RailZdoVars.StationKeepOutBoxYawOffset), Is.True);

    // Keep-Out Box size clamping, stepping, and parsing
    Assert.That(DockingConfiguratorCore.ClampKeepOutBoxSize(new Vector3(float.NaN, 0.1f, 500f)),
      Is.EqualTo(new Vector3(6f, 0.5f, 100f)));
    Assert.That(DockingConfiguratorCore.StepKeepOutBoxSize(new Vector3(6f, 4f, 6f), new Vector3(1f, -1f, 2f)),
      Is.EqualTo(new Vector3(7f, 3f, 8f)));
    Assert.That(DockingConfiguratorCore.StepKeepOutBoxSize(new Vector3(6f, 4f, 6f), new Vector3(float.NaN, 0f, 0f)),
      Is.EqualTo(new Vector3(6f, 4f, 6f)));
    Assert.That(DockingConfiguratorCore.TryParseKeepOutBoxSize("10", "5", "12.5", out var parsedBox, out var boxErr), Is.True);
    Assert.That(parsedBox, Is.EqualTo(new Vector3(10f, 5f, 12.5f)));
    Assert.That(boxErr, Is.Empty);
    Assert.That(DockingConfiguratorCore.TryParseKeepOutBoxSize("bad", "4", "6", out _, out boxErr), Is.False);
    Assert.That(boxErr, Does.Contain("X"));
    Assert.That(DockingConfiguratorCore.TryParseKeepOutBoxSize("6", "bad", "6", out _, out boxErr), Is.False);
    Assert.That(boxErr, Does.Contain("Y"));
    Assert.That(DockingConfiguratorCore.TryParseKeepOutBoxSize("6", "4", "bad", out _, out boxErr), Is.False);
    Assert.That(boxErr, Does.Contain("Z"));
    Assert.That(DockingConfiguratorCore.TryParseKeepOutBoxSize("0.1", "4", "6", out _, out boxErr), Is.False);
    Assert.That(boxErr, Does.Contain("between"));
    Assert.That(DockingConfiguratorCore.TryParseKeepOutBoxSize("6", "200", "6", out _, out boxErr), Is.False);
    Assert.That(boxErr, Does.Contain("between"));
  }

  [Test]
  public void StationDockAlignmentCore_EnforcesHullClosestPointClearance_EntryStaging_AndGuidedExit()
  {
    var dockPose = new StationDockPose(
      worldPosition: Vector3.zero,
      worldRotation: Quaternion.identity,
      worldForward: Vector3.forward,
      worldUp: Vector3.up,
      isStationClamp: true,
      targetYawDegrees: 0f);

    // Wide boat hull (10m x 4m x 12m => half extents 5, 2, 6)
    var hullBounds = new Bounds(Vector3.zero, new Vector3(10f, 4f, 12f));
    var spinRadius = StationDockAlignmentCore.ComputeHullSpinRadius(hullBounds.extents);
    Assert.That(spinRadius, Is.GreaterThan(7.5f));
    Assert.That(StationDockAlignmentCore.ComputeHullProjectedHalfExtent(hullBounds.extents, Quaternion.identity, Vector3.forward),
      Is.EqualTo(6f).Within(0.01f));
    Assert.That(StationDockAlignmentCore.ComputeHullProjectedHalfExtent(Vector3.one, Quaternion.identity, Vector3.zero),
      Is.EqualTo(0f));
    Assert.That(StationDockAlignmentCore.ComputeHullSpinRadius(new Vector3(float.NaN, 0f, 0f)), Is.EqualTo(0f));

    // Boat starts close to the station (z=4m) and rotated 90 deg — must stage to Entry/Exit first and never clip < 3m
    var clampPose = new DockClampPose(0, new Vector3(0f, 0f, 4f), Quaternion.Euler(0f, 90f, 0f), Vector3.right, Vector3.up);
    var alignment = StationDockAlignmentCore.ComputeStationDockAlignment(
      vehicleBodyPosition: new Vector3(0f, 0f, 4f),
      vehicleBodyRotation: Quaternion.Euler(0f, 90f, 0f),
      vehicleKind: StationDockVehicleKind.Water,
      vehicleClamps: new[] { clampPose },
      stationTargetPose: dockPose,
      requireDockClamp: true,
      explicitClampIndex: 0,
      worldYawSnapDegrees: 0,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 30f,
      approachSpeedMetersPerSec: 4f,
      waterEquilibriumY: 0f,
      maxWaterDockVerticalDelta: 3.5f,
      groundClearanceY: float.NaN,
      vehicleHullBounds: hullBounds,
      minClearanceMeters: 3.0f,
      entryExitLocalOffset: new Vector3(0f, 0f, 4f),
      exitYawOffsetDegrees: 15f);

    Assert.That(alignment.IsValid, Is.True);
    Assert.That(alignment.EffectiveClearanceMeters, Is.EqualTo(3.0f));
    // Docking proceeds directly to the Dock Point without detouring through the optional Exit Point
    Assert.That(alignment.RequiresEntryStaging, Is.False);
    Assert.That(alignment.StageDurationSeconds, Is.EqualTo(0f));

    // Closest point on the hull (center.z - halfExtentZ) MUST be >= 3.0m in front of dock point (z=0)
    var closestHullZ = alignment.DesiredWorldPosition.z - alignment.HullHalfExtentAlongNormal;
    Assert.That(closestHullZ, Is.GreaterThanOrEqualTo(3.0f - 0.01f));

    // Optional Exit point MUST be at least spinRadius + 3.0m in front of dock point
    Assert.That(alignment.EntryExitWorldPosition.z, Is.GreaterThanOrEqualTo(spinRadius + 3.0f - 0.01f));

    // Auto-Dock Zone hysteresis evaluation
    StationDockAlignmentCore.EvaluateAutoDockZone(
      new Vector3(0f, 0f, 5f), Vector3.zero, autoDockEnabled: false, 8f, 8f, isLockedOutForRearm: false,
      out var disabledTrigger, out _);
    Assert.That(disabledTrigger, Is.False);

    StationDockAlignmentCore.EvaluateAutoDockZone(
      new Vector3(0f, 0f, 5f), Vector3.zero, autoDockEnabled: true, 8f, 8f, isLockedOutForRearm: false,
      out var insideTrigger, out _);
    Assert.That(insideTrigger, Is.True);

    StationDockAlignmentCore.EvaluateAutoDockZone(
      new Vector3(0f, 0f, 10f), Vector3.zero, autoDockEnabled: true, 8f, 8f, isLockedOutForRearm: false,
      out var outsideTrigger, out _);
    Assert.That(outsideTrigger, Is.False);

    // While locked out after undock, staying within capture+rearm (16m) neither triggers nor clears lockout
    StationDockAlignmentCore.EvaluateAutoDockZone(
      new Vector3(0f, 0f, 12f), Vector3.zero, autoDockEnabled: true, 8f, 8f, isLockedOutForRearm: true,
      out var lockedTrigger, out var lockedClear);
    Assert.That(lockedTrigger, Is.False);
    Assert.That(lockedClear, Is.False);

    // Moving past capture+rearm (16m) clears the rearm lockout
    StationDockAlignmentCore.EvaluateAutoDockZone(
      new Vector3(0f, 0f, 17f), Vector3.zero, autoDockEnabled: true, 8f, 8f, isLockedOutForRearm: true,
      out var farTrigger, out var farClear);
    Assert.That(farTrigger, Is.False);
    Assert.That(farClear, Is.True);

    // Three-phase evaluation still supports explicit staging duration when supplied
    StationDockAlignmentCore.EvaluateThreePhasePose(
      new Vector3(0f, 0f, 4f),
      Quaternion.Euler(0f, 90f, 0f),
      alignment.EntryExitWorldPosition,
      alignment.DesiredWorldPosition,
      alignment.DesiredWorldRotation,
      elapsedSeconds: 0.5f,
      stageDurationSeconds: 1.0f,
      alignment.TurnDurationSeconds,
      alignment.MoveDurationSeconds,
      out var phase0,
      out _,
      out _);
    Assert.That(phase0, Is.EqualTo(StationDockPhase.StagingToEntry));

    StationDockAlignmentCore.EvaluateThreePhasePose(
      new Vector3(0f, 0f, 4f),
      Quaternion.Euler(0f, 90f, 0f),
      alignment.EntryExitWorldPosition,
      alignment.DesiredWorldPosition,
      alignment.DesiredWorldRotation,
      elapsedSeconds: 1.0f + alignment.TurnDurationSeconds * 0.5f,
      stageDurationSeconds: 1.0f,
      alignment.TurnDurationSeconds,
      alignment.MoveDurationSeconds,
      out var phase1,
      out _,
      out _);
    Assert.That(phase1, Is.EqualTo(StationDockPhase.Rotating));

    // Guided exit evaluation moves first, then rotates, then completes
    StationDockAlignmentCore.EvaluateGuidedExitPose(
      alignment.DesiredWorldPosition,
      alignment.DesiredWorldRotation,
      alignment.EntryExitWorldPosition,
      alignment.EntryExitWorldRotation,
      elapsedSeconds: 0.5f,
      moveDurationSeconds: 2f,
      turnDurationSeconds: 1f,
      out var exitDoneMidMove,
      out _,
      out var midMoveRot);
    Assert.That(exitDoneMidMove, Is.False);
    Assert.That(Quaternion.Angle(midMoveRot, alignment.DesiredWorldRotation), Is.LessThan(0.1f));

    StationDockAlignmentCore.EvaluateGuidedExitPose(
      alignment.DesiredWorldPosition,
      alignment.DesiredWorldRotation,
      alignment.EntryExitWorldPosition,
      alignment.EntryExitWorldRotation,
      elapsedSeconds: 2.5f,
      moveDurationSeconds: 2f,
      turnDurationSeconds: 1f,
      out var exitDoneMidTurn,
      out var midTurnPos,
      out _);
    Assert.That(exitDoneMidTurn, Is.False);
    Assert.That(Vector3.Distance(midTurnPos, alignment.EntryExitWorldPosition), Is.LessThan(0.01f));

    StationDockAlignmentCore.EvaluateGuidedExitPose(
      alignment.DesiredWorldPosition,
      alignment.DesiredWorldRotation,
      alignment.EntryExitWorldPosition,
      alignment.EntryExitWorldRotation,
      elapsedSeconds: 4f,
      moveDurationSeconds: 2f,
      turnDurationSeconds: 1f,
      out var exitDoneFinal,
      out var finalPos,
      out var finalRot);
    Assert.That(exitDoneFinal, Is.True);
    Assert.That(Vector3.Distance(finalPos, alignment.EntryExitWorldPosition), Is.LessThan(0.01f));
    Assert.That(Quaternion.Angle(finalRot, alignment.EntryExitWorldRotation), Is.LessThan(0.1f));
  }

  [Test]
  public void VehicleDockController_GuidedExit_DisablesCollidersDuringTransit_AndVisualizerRenders()
  {
    var stationGo = new GameObject("HarborStation");
    stationGo.transform.position = Vector3.zero;
    stationGo.transform.rotation = Quaternion.identity;
    var station = stationGo.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, "st_guided_exit");
    StationNameField.SetValue(station, "Harbor Station");
    station.ApplyDockOffset(new Vector3(0f, 0f, 4f), persistToZdo: false);
    station.ApplyMinDockClearance(3.0f, persistToZdo: false);
    station.ApplyEntryExitOffset(new Vector3(0f, 0f, 6f), persistToZdo: false);
    station.ApplyExitYawOffset(30f, persistToZdo: false);
    VehicleStationComponent.ActiveById["st_guided_exit"] = station;

    // Build a boat rig with hull bounds + dock clamp (starts at z=16, yaw=45 so it enters EnteringDock)
    var boatGo = new GameObject("BoatRig");
    boatGo.transform.position = new Vector3(0f, 0f, 16f);
    boatGo.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
    var body = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _scope.Harness.Registry.RegisterComponent(boatGo, body);
    body.position = new Vector3(0f, 0f, 16f);
    body.rotation = Quaternion.Euler(0f, 45f, 0f);
    body.isKinematic = false;
    body.useGravity = true;

    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _scope.Harness.Registry.RegisterComponent(boatGo, mv);
    mv.m_body = body;

    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    VpcDockClampsField.SetValue(vpc, new List<VehicleDockClampComponent>());
    VpcAllCollidersField.SetValue(vpc, new List<Collider>());
    _scope.Harness.Registry.RegisterComponent(boatGo, vpc);

    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    VmPersistentIdField.SetValue(vm, 950);
    vm.vehicleVariant = VehicleVariant.Water;
    vm.MovementController = mv;
    vm.PiecesController = vpc;
    _scope.Harness.Registry.RegisterComponent(boatGo, vm);
    mv.Manager = vm;
    vpc.Manager = vm;
    VehicleManager.VehicleInstances[950] = vm;

    var clampGo = new GameObject("BoatClamp");
    clampGo.transform.SetParent(boatGo.transform, false);
    var clamp = clampGo.AddComponent<VehicleDockClampComponent>();
    clamp.BindToVehicle(vpc);

    var dock = vm.GetOrAddDockController();
    dock.HullBoundsProvider = () => new Bounds(Vector3.zero, new Vector3(4f, 2f, 6f));
    dock.WaterLevelProvider = _ => 0f;
    dock.ApplyMinDockClearance(3.0f, persistToZdo: false);
    dock.ApplyEntryExitOffset(new Vector3(0f, 0f, 4f), persistToZdo: false);
    dock.ApplyExitYawOffset(15f, persistToZdo: false);
    Assert.That(dock.GetDockingProfile().MinClearanceMeters, Is.EqualTo(3.0f));

    // Begin docking: kinematic + colliders disabled + zero damage
    Assert.That(dock.BeginStationDock(station, 0, 0, out var reason), Is.True);
    Assert.That(reason, Is.EqualTo(StationDockFailureReason.None));
    Assert.That(dock.IsEnteringDock, Is.True);
    Assert.That(dock.AreTransitCollidersDisabled, Is.True);
    Assert.That(dock.AreDamageCollidersDisabled, Is.True);
    Assert.That(dock.IsStationDockedNoDamageActive, Is.True);

    // Step until Docked
    for (var i = 0; i < 120 && dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      dock.TickFixedUpdate(0.2f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));
    Assert.That(dock.AreTransitCollidersDisabled, Is.False);
    Assert.That(dock.AreDamageCollidersDisabled, Is.True);

    // Default Undock releases in place (Undocking -> Undocked, NOT ExitingDock) and sets Auto-Dock rearm lockout
    Assert.That(dock.BeginUndock(clearZdo: true), Is.True);
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocking));
    Assert.That(dock.IsExitingDock, Is.False);
    Assert.That(body.isKinematic, Is.False);
    Assert.That(dock.IsAutoDockLockedOutForStation("st_guided_exit"), Is.True);
    for (var i = 0; i < 20 && dock.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      dock.TickFixedUpdate(0.2f);
    }
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));

    // Re-dock and invoke explicit Undock & Exit (useGuidedExit: true) -> enters ExitingDock
    Assert.That(dock.BeginStationDock(station, 0, 0, out _), Is.True);
    for (var i = 0; i < 120 && dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      dock.TickFixedUpdate(0.2f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));

    Assert.That(dock.BeginUndock(clearZdo: true, useGuidedExit: true), Is.True);
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.ExitingDock));
    Assert.That(dock.IsExitingDock, Is.True);
    Assert.That(dock.AreTransitCollidersDisabled, Is.True);
    Assert.That(dock.AreDamageCollidersDisabled, Is.True);
    Assert.That(body.isKinematic, Is.True);

    // Step through ExitingDock -> Undocking -> Undocked
    for (var i = 0; i < 120 && dock.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      dock.TickFixedUpdate(0.2f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));
    Assert.That(dock.AreTransitCollidersDisabled, Is.False);
    Assert.That(dock.AreDamageCollidersDisabled, Is.False);
    Assert.That(body.isKinematic, Is.False);

    // Opt-in Auto-Dock Zone + Hysteresis:
    // 1. Station has AutoDockEnabled = false by default -> being inside capture radius does NOT auto-dock
    body.position = new Vector3(0f, 0f, 6f);
    Assert.That(station.AutoDockEnabled, Is.False);
    Assert.That(dock.TickFixedUpdate(0.1f), Is.False);
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));

    // 2. Enable Auto-Dock (capture=8m, rearm=16m) -> vehicle inside capture zone auto-docks!
    station.ApplyAutoDockEnabled(true, persistToZdo: false);
    station.ApplyAutoDockRadius(8f, persistToZdo: false);
    Assert.That(dock.TickFixedUpdate(0.1f), Is.True);
    Assert.That(dock.IsDockingOrDockedAtStation, Is.True);
    Assert.That(dock.DockedStationId, Is.EqualTo("st_guided_exit"));

    // 3. Undock from an auto-dock station -> automatically performs guided exit past SafeDockRadius & sets rearm lockout
    Assert.That(dock.BeginUndock(clearZdo: true), Is.True);
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.ExitingDock));
    Assert.That(dock.IsAutoDockLockedOutForStation("st_guided_exit"), Is.True);
    for (var i = 0; i < 80 && dock.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      dock.TickFixedUpdate(0.2f);
    }
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));

    // Rocking within capture+rearm (dockPos=(0,0,4), z=12 is 8m away < 16m rearm) does NOT re-dock or clear lockout
    body.position = new Vector3(0f, 0f, 12f);
    Assert.That(dock.TickFixedUpdate(0.1f), Is.False);
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.Undocked));
    Assert.That(dock.IsAutoDockLockedOutForStation("st_guided_exit"), Is.True);

    // Move beyond both Dock capture (4 + 8 = 12) and Exit Safe Radius (exitPos=10 + 18 = 28 -> z=30 clears lockout)
    body.position = new Vector3(0f, 0f, 30f);
    Assert.That(dock.TickFixedUpdate(0.1f), Is.False);
    Assert.That(dock.IsAutoDockLockedOutForStation("st_guided_exit"), Is.False);

    // 4. Re-enter capture radius (z=8 is 4m from dockPos.z=4 <= 8m) -> Auto-Dock re-engages!
    body.position = new Vector3(0f, 0f, 8f);
    Assert.That(dock.TickFixedUpdate(0.1f), Is.True);
    Assert.That(dock.IsDockingOrDockedAtStation, Is.True);
    Assert.That(dock.DockedStationId, Is.EqualTo("st_guided_exit"));

    // Verify station UI helper TryUndockAndExitVehicleFromStation (valid + invalid vehicle ID)
    Assert.That(VehicleDockController.TryUndockAndExitVehicleFromStation(0, out var badExitErr), Is.False);
    Assert.That(badExitErr, Is.Not.Empty);
    Assert.That(VehicleDockController.TryUndockAndExitVehicleFromStation(950, out var exitErr), Is.True);
    Assert.That(exitErr, Is.Empty);
    Assert.That(dock.CurrentPhase, Is.EqualTo(StationDockPhase.ExitingDock));
    for (var i = 0; i < 120 && dock.CurrentPhase != StationDockPhase.Undocked; i++)
    {
      dock.TickFixedUpdate(0.2f);
      _scope.RigidbodyModule!.SimulateStep();
    }

    // Verify remote peer ApplySyncedState mirrors kinematic + collider safety across all phases (SP/LAN/Dedicated)
    dock.ApplySyncedState(StationDockPhase.StagingToEntry, StationDockTargetKind.Station, "st_guided_exit", 0, 0, 0f, true);
    Assert.That(body.isKinematic, Is.True);
    Assert.That(dock.AreTransitCollidersDisabled, Is.True);
    Assert.That(dock.AreDamageCollidersDisabled, Is.True);

    dock.ApplySyncedState(StationDockPhase.Docked, StationDockTargetKind.Station, "st_guided_exit", 0, 0, 0f, true);
    Assert.That(body.isKinematic, Is.True);
    Assert.That(dock.AreTransitCollidersDisabled, Is.False);
    Assert.That(dock.AreDamageCollidersDisabled, Is.True);

    dock.ApplySyncedState(StationDockPhase.ExitingDock, StationDockTargetKind.Station, "st_guided_exit", 0, 0, 0f, true);
    Assert.That(body.isKinematic, Is.True);
    Assert.That(dock.AreTransitCollidersDisabled, Is.True);
    Assert.That(dock.AreDamageCollidersDisabled, Is.True);

    dock.ApplySyncedState(StationDockPhase.Undocking, StationDockTargetKind.Station, string.Empty, 0, -1, 0f, true);
    Assert.That(body.isKinematic, Is.False);
    Assert.That(dock.AreTransitCollidersDisabled, Is.False);
    Assert.That(dock.AreDamageCollidersDisabled, Is.True);

    dock.ApplySyncedState(StationDockPhase.Undocked, StationDockTargetKind.Station, string.Empty, 0, -1, 0f, false);
    Assert.That(body.isKinematic, Is.False);
    Assert.That(dock.AreTransitCollidersDisabled, Is.False);
    Assert.That(dock.AreDamageCollidersDisabled, Is.False);

    // Universal 3D Dock Point Visualizer on both Station and Vehicle (including reuse, LateUpdate, unbound & OnDestroy)
    var orphanVisGo = new GameObject("OrphanVis");
    var orphanVis = orphanVisGo.AddComponent<VehicleDockPointVisualizer>();
    Assert.That(orphanVis.TryResolveVisualizationGeometry(out _, out _, out _, out _, out _), Is.False);
    orphanVis.SetVisible(true);
    orphanVis.RefreshVisuals();
    // Binding an already-hidden visualizer re-activates its visual root on RefreshVisuals
    var reboundStation = orphanVisGo.AddComponent<VehicleStationComponent>();
    VehicleDockPointVisualizer.EnsureForStation(reboundStation);
    orphanVis.RefreshVisuals();
    Assert.That(orphanVis.DockPointLabel, Is.Not.Null);
    UnityEngine.Object.Destroy(orphanVisGo);

    station.SetVisualizeDockPoints(true);
    Assert.That(station.VisualizeDockPoints, Is.True);
    var stationVis = VehicleDockPointVisualizer.EnsureForStation(station);
    Assert.That(stationVis, Is.Not.Null);
    Assert.That(stationVis.IsVisible, Is.True);
    Assert.That(stationVis.IsClearanceRingVisible, Is.False);
    Assert.That(stationVis.IsKeepOutBoxVisible, Is.True);
    Assert.That(stationVis.KeepOutBoxLabel, Is.Not.Null);
    Assert.That(stationVis.KeepOutBoxLabel!.text, Does.Contain("Keep-Out Box"));
    Assert.That(stationVis.KeepOutBoxLabel.text, Does.Contain("6x4x6m"));
    Assert.That(stationVis.TryResolveVisualizationGeometry(out var stDockPos, out _, out var stEntry, out _, out var stClear), Is.True);
    Assert.That(stClear, Is.EqualTo(0f));
    Assert.That(stEntry.z, Is.GreaterThan(4f));

    // Verify floating 3D labels distinguish Dock Point vs Exit Point + Auto-Dock Zone and billboard toward camera
    Assert.That(stationVis.DockPointLabel, Is.Not.Null);
    Assert.That(stationVis.EntryExitPointLabel, Is.Not.Null);
    Assert.That(stationVis.DockPointLabel!.text, Does.Contain("Dock Point"));
    Assert.That(stationVis.DockPointLabel.text, Does.Contain("0° (N)"));
    Assert.That(stationVis.EntryExitPointLabel!.text, Does.Contain("Exit Point"));
    Assert.That(stationVis.EntryExitPointLabel.text, Does.Contain("30° (NE)"));
    Assert.That(stationVis.IsAutoDockRingVisible, Is.True);
    Assert.That(stationVis.IsSafeDockRingVisible, Is.True);
    Assert.That(stationVis.AutoDockZoneLabel, Is.Not.Null);
    Assert.That(stationVis.SafeDockZoneLabel, Is.Not.Null);
    Assert.That(stationVis.AutoDockZoneLabel!.text, Does.Contain("Auto-Dock Zone"));
    Assert.That(stationVis.AutoDockZoneLabel.text, Does.Contain("8m"));
    Assert.That(stationVis.SafeDockZoneLabel!.text, Does.Contain("Exit / Safe Radius"));
    Assert.That(stationVis.SafeDockZoneLabel.text, Does.Contain("18m"));
    Assert.That(stationVis.DockPointLabel.transform.position.y, Is.GreaterThan(stDockPos.y));
    Assert.That(stationVis.EntryExitPointLabel.transform.position.y, Is.GreaterThan(stEntry.y));

    var camGo = new GameObject("TestCam");
    camGo.transform.position = new Vector3(0f, 5f, -10f);
    var mockCam = (Camera)RuntimeHelpers.GetUninitializedObject(typeof(Camera));
    _scope.Harness.Registry.RegisterComponent(camGo, mockCam);
    stationVis.CameraProvider = () => mockCam;
    _scope.Harness.StepFrame();
    Assert.That(Vector3.Dot(stationVis.DockPointLabel.transform.forward, (stationVis.DockPointLabel.transform.position - camGo.transform.position).normalized),
      Is.GreaterThan(0.99f));
    // Auto-Dock label faces toward the camera's side of the dock ring (-Z); Exit/Safe full circle also faces camera (-Z: 10 - 18 = -8)
    Assert.That(stationVis.AutoDockZoneLabel.transform.position.z, Is.LessThan(stDockPos.z));
    Assert.That(stationVis.SafeDockZoneLabel.transform.position.z, Is.LessThan(stEntry.z));

    // Disabling Keep-Out Box hides wireframe and label
    station.ApplyKeepOutBoxEnabled(false, persistToZdo: false);
    stationVis.RefreshVisuals();
    Assert.That(stationVis.IsKeepOutBoxVisible, Is.False);
    station.ApplyKeepOutBoxEnabled(true, persistToZdo: false);
    station.ApplyKeepOutBoxSize(new Vector3(10f, 5f, 8f), persistToZdo: false);
    stationVis.RefreshVisuals();
    Assert.That(stationVis.IsKeepOutBoxVisible, Is.True);
    Assert.That(stationVis.KeepOutBoxLabel.text, Does.Contain("10x5x8m"));

    // Verify clipped Exit/Safe arc when Exit circle intersects Auto-Dock circle, and hidden when fully inside
    station.ApplyEntryExitOffset(new Vector3(-12f, 0f, 0f), persistToZdo: false);
    station.ApplyAutoDockRadius(14f, persistToZdo: false);
    station.ApplySafeDockRadius(8f, persistToZdo: false);
    stationVis.RefreshVisuals();
    Assert.That(stationVis.IsSafeDockRingVisible, Is.True);
    Assert.That(stationVis.SafeDockZoneLabel.text, Does.Contain("8m"));
    // Midpoint of clipped arc is directly away from Dock Point (-X)
    Assert.That(stationVis.SafeDockZoneLabel.transform.position.x, Is.LessThan(-12f));

    // Move Exit Point to Dock Point with safeRadius (4m) < captureRadius (14m) -> clipped away completely
    station.ApplyEntryExitOffset(Vector3.zero, persistToZdo: false);
    station.ApplySafeDockRadius(4f, persistToZdo: false);
    stationVis.RefreshVisuals();
    Assert.That(stationVis.IsSafeDockRingVisible, Is.False);

    // Turning Auto-Dock OFF reveals the full Exit / Safe circle around Exit Point again
    station.ApplyAutoDockEnabled(false, persistToZdo: false);
    stationVis.RefreshVisuals();
    Assert.That(stationVis.IsSafeDockRingVisible, Is.True);

    station.SetVisualizeDockPoints(false);
    Assert.That(stationVis.IsVisible, Is.False);
    UnityEngine.Object.Destroy(stationVis);

    dock.SetVisualizeDockPoints(true);
    var vehVis = VehicleDockPointVisualizer.EnsureForVehicle(dock);
    Assert.That(vehVis, Is.Not.Null);
    Assert.That(vehVis.IsVisible, Is.True);
    Assert.That(vehVis.IsClearanceRingVisible, Is.True);
    Assert.That(vehVis.IsKeepOutBoxVisible, Is.False);
    Assert.That(vehVis.TryResolveVisualizationGeometry(out _, out _, out _, out _, out var vehClear), Is.True);
    Assert.That(vehClear, Is.EqualTo(3.0f));
    Assert.That(vehVis.DockPointLabel, Is.Not.Null);
    Assert.That(vehVis.EntryExitPointLabel, Is.Not.Null);
    Assert.That(vehVis.EntryExitPointLabel!.text, Does.Contain("Exit Point"));
    Assert.That(vehVis.EntryExitPointLabel.text, Does.Contain("15° (N)"));
    Assert.That(vehVis.IsAutoDockRingVisible, Is.False);
    _scope.Harness.StepFrame();
    dock.SetVisualizeDockPoints(false);
    UnityEngine.Object.Destroy(vehVis);
  }

  [Test]
  public void VehicleDockConfiguratorWidgets_RendersAndInvokesAllCallbacks()
  {
    var root = new GameObject("ConfiguratorRoot", typeof(RectTransform));
    var widgets = new VehicleGuiWidgets(() => null);

    var dockOffset = new Vector3(0f, 0.5f, 8f);
    var dockYaw = 0f;
    var minClearance = 3f;
    var entryExit = new Vector3(0f, 0f, 4f);
    var exitYaw = 0f;
    var autoDockEnabled = false;
    var autoDockRadius = 8f;
    var visualize = false;
    var savedEvents = new List<string>();
    var errors = new List<string>();
    var rebuilds = 0;

    var card = VehicleDockConfiguratorWidgets.Render(
      root.transform,
      widgets,
      new VehicleDockConfiguratorWidgets.ConfiguratorCallbacks
      {
        HeaderTitle = "Station Docking Defaults & Safety",
        ShowDockPointOffset = true,
        ShowDockYaw = true,
        ShowAutoDockZone = true,
        Profile = new DockingProfileConfig
        {
          DockOffset = dockOffset,
          DockYawOffset = dockYaw,
          EntryExitOffset = entryExit,
          ExitYawOffset = exitYaw,
          MinClearanceMeters = minClearance,
          AutoDockEnabled = autoDockEnabled,
          AutoDockRadiusMeters = autoDockRadius,
          VisualizeDockPoints = visualize
        },
        OnApplyDockOffset = v => dockOffset = v,
        OnApplyDockYaw = y => dockYaw = y,
        OnApplyMinClearance = c => minClearance = c,
        OnApplyEntryExitOffset = v => entryExit = v,
        OnApplyExitYaw = y => exitYaw = y,
        OnToggleAutoDock = e => autoDockEnabled = e,
        OnApplyAutoDockRadius = r => autoDockRadius = r,
        OnToggleVisualize = v => visualize = v,
        OnSaved = s => savedEvents.Add(s),
        OnError = e => errors.Add(e),
        OnRequestRebuild = () => rebuilds++
      });

    var buttons = card.GetComponentsInChildren<Button>(true).ToList();
    var inputs = card.GetComponentsInChildren<InputField>(true).ToList();
    var texts = card.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();

    Assert.That(texts.Any(t => t.Contains("Dock Rotation (World Y: 0° (N))")), Is.True);
    Assert.That(texts.Any(t => t.Contains("Exit Rotation (World Y: 0° (N))")), Is.True);
    Assert.That(texts.Any(t => t.Contains("Auto-Dock Zone")), Is.True);

    // Toggle Auto-Dock Zone & step/apply/reset Auto-Dock radius
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Auto-Dock: [OFF]").onClick.Invoke();
    Assert.That(autoDockEnabled, Is.True);
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "+1m").onClick.Invoke();
    Assert.That(autoDockRadius, Is.EqualTo(9f));
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "-1m").onClick.Invoke();
    Assert.That(autoDockRadius, Is.EqualTo(7f));
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Reset (8m)").onClick.Invoke();
    Assert.That(autoDockRadius, Is.EqualTo(8f));
    var autoDockInput = inputs.First(i => i.gameObject.name == "AutoDockRadiusInput");
    var applyButtons = buttons.Where(b => b.GetComponentInChildren<Text>()?.text == "Apply").ToList();
    autoDockInput.text = "bad_radius";
    applyButtons[2].onClick.Invoke();
    Assert.That(errors.Count, Is.EqualTo(1));
    autoDockInput.text = "14";
    applyButtons[2].onClick.Invoke();
    Assert.That(autoDockRadius, Is.EqualTo(14f));

    // Toggle visualizer
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Visualize Dock Points").onClick.Invoke();
    Assert.That(visualize, Is.True);

    // Step clearance +0.5m, -0.5m, Reset (3m), invalid input error, valid Apply
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "+0.5m").onClick.Invoke();
    Assert.That(minClearance, Is.EqualTo(3.5f));
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "-0.5m").onClick.Invoke();
    Assert.That(minClearance, Is.EqualTo(2.5f));
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Reset (3m)").onClick.Invoke();
    Assert.That(minClearance, Is.EqualTo(3f));

    var clearanceInput = inputs.First(i => i.gameObject.name == "MinClearanceInput");
    clearanceInput.text = "not_a_number";
    applyButtons[1].onClick.Invoke();
    Assert.That(errors.Count, Is.EqualTo(2));
    clearanceInput.text = "5.5";
    applyButtons[1].onClick.Invoke();
    Assert.That(minClearance, Is.EqualTo(5.5f));

    // Dock offset steppers and Apply (invalid + valid)
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Z+0.5").onClick.Invoke();
    Assert.That(dockOffset.z, Is.EqualTo(8.5f));
    inputs.First(i => i.gameObject.name == "DockOffsetXInput").text = "NaN";
    applyButtons[0].onClick.Invoke();
    Assert.That(errors.Count, Is.EqualTo(3));
    inputs.First(i => i.gameObject.name == "DockOffsetXInput").text = "2";
    applyButtons[0].onClick.Invoke();
    Assert.That(dockOffset.x, Is.EqualTo(2f));

    // Yaw steppers
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "+90°").onClick.Invoke();
    Assert.That(dockYaw, Is.EqualTo(90f));
    Assert.That(savedEvents.Count, Is.GreaterThan(0));
    Assert.That(rebuilds, Is.GreaterThan(0));
  }

  [Test]
  public void StationDockAlignmentCore_KeepOutBox_PushesOverlappingHullOutAndAllowsClearDock()
  {
    var boxPose = StationDockAlignmentCore.ComputeStationKeepOutBoxPose(
      stationPosition: Vector3.zero,
      stationRotation: Quaternion.identity,
      enabled: true,
      localOffset: new Vector3(0f, 0f, 0f),
      size: new Vector3(10f, 4f, 6f),
      localYawOffsetDegrees: 0f);
    Assert.That(boxPose.Enabled, Is.True);
    Assert.That(boxPose.WorldCenter, Is.EqualTo(Vector3.zero));
    Assert.That(boxPose.Size, Is.EqualTo(new Vector3(10f, 4f, 6f)));

    // Hull 4x2x4 (half-extents 2,1,2) docked at z=4 overlaps box (box Z half=3, hull Z half=2 => min clear Z=5)
    var pushed = StationDockAlignmentCore.EnforceKeepOutBoxClearance(
      candidatePosition: new Vector3(0f, 0f, 4f),
      desiredRotation: Quaternion.identity,
      hullLocalCenter: Vector3.zero,
      hullLocalHalfExtents: new Vector3(2f, 1f, 2f),
      keepOutBox: boxPose,
      preferredOutwardNormal: Vector3.forward);
    Assert.That(pushed.z, Is.EqualTo(5f).Within(0.01f));
    Assert.That(pushed.x, Is.EqualTo(0f).Within(0.01f));

    // Hull already outside box (z=7) stays untouched
    var untouched = StationDockAlignmentCore.EnforceKeepOutBoxClearance(
      candidatePosition: new Vector3(0f, 0f, 7f),
      desiredRotation: Quaternion.identity,
      hullLocalCenter: Vector3.zero,
      hullLocalHalfExtents: new Vector3(2f, 1f, 2f),
      keepOutBox: boxPose,
      preferredOutwardNormal: Vector3.forward);
    Assert.That(untouched, Is.EqualTo(new Vector3(0f, 0f, 7f)));

    // Overlap closer to +X edge pushes along +X (box X half=5, hull X half=2 => min clear X=7)
    var pushedX = StationDockAlignmentCore.EnforceKeepOutBoxClearance(
      candidatePosition: new Vector3(6f, 0f, 0f),
      desiredRotation: Quaternion.identity,
      hullLocalCenter: Vector3.zero,
      hullLocalHalfExtents: new Vector3(2f, 1f, 2f),
      keepOutBox: boxPose,
      preferredOutwardNormal: Vector3.right);
    Assert.That(pushedX.x, Is.EqualTo(7f).Within(0.01f));

    // Disabled keep-out box does not push
    var disabledBox = boxPose;
    disabledBox.Enabled = false;
    Assert.That(StationDockAlignmentCore.EnforceKeepOutBoxClearance(
      new Vector3(0f, 0f, 1f), Quaternion.identity, Vector3.zero, new Vector3(2f, 1f, 2f), disabledBox, Vector3.forward),
      Is.EqualTo(new Vector3(0f, 0f, 1f)));

    // Full ComputeStationDockAlignment with Keep-Out Box (with and without hull bounds)
    var dockPose = new StationDockPose(new Vector3(0f, 0f, 4f), Quaternion.identity, Vector3.forward, Vector3.up, false, 0f);
    var alignmentWithHull = StationDockAlignmentCore.ComputeStationDockAlignment(
      vehicleBodyPosition: new Vector3(0f, 0f, 12f),
      vehicleBodyRotation: Quaternion.identity,
      vehicleKind: StationDockVehicleKind.Water,
      vehicleClamps: null,
      stationTargetPose: dockPose,
      requireDockClamp: false,
      explicitClampIndex: -1,
      worldYawSnapDegrees: 0,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 30f,
      approachSpeedMetersPerSec: 4f,
      waterEquilibriumY: 0f,
      vehicleHullBounds: new Bounds(Vector3.zero, new Vector3(4f, 2f, 4f)),
      minClearanceMeters: 0f,
      keepOutBox: boxPose);
    Assert.That(alignmentWithHull.IsValid, Is.True);
    Assert.That(alignmentWithHull.DesiredWorldPosition.z, Is.EqualTo(5f).Within(0.01f));

    var alignmentNoHull = StationDockAlignmentCore.ComputeStationDockAlignment(
      vehicleBodyPosition: new Vector3(0f, 0f, 12f),
      vehicleBodyRotation: Quaternion.identity,
      vehicleKind: StationDockVehicleKind.Water,
      vehicleClamps: null,
      stationTargetPose: new StationDockPose(new Vector3(0f, 0f, 2f), Quaternion.identity, Vector3.forward, Vector3.up, false, 0f),
      requireDockClamp: false,
      explicitClampIndex: -1,
      worldYawSnapDegrees: 0,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 30f,
      approachSpeedMetersPerSec: 4f,
      waterEquilibriumY: 0f,
      vehicleHullBounds: null,
      minClearanceMeters: 0f,
      keepOutBox: boxPose);
    Assert.That(alignmentNoHull.IsValid, Is.True);
    Assert.That(alignmentNoHull.DesiredWorldPosition.z, Is.EqualTo(3f).Within(0.01f));
  }

  [Test]
  public void StationDockAlignmentCore_ClippedExitSafeArc_AndExitCenteredRearmLockout()
  {
    var dockPos = Vector3.zero;
    var exitPos = new Vector3(-12f, 0f, 0f);

    // Partial intersection: exitPos=(-12,0,0) R=8, dockPos=(0,0,0) R=14 => d=12 in (6, 22)
    Assert.That(
      StationDockAlignmentCore.ComputeClippedExitSafeArc(exitPos, 8f, dockPos, 14f, true, out var startA, out var endA, out var full),
      Is.True);
    Assert.That(full, Is.False);
    Assert.That(endA, Is.GreaterThan(startA));
    // Both endpoints of the clipped arc must sit right on the dock capture circle (radius 14m)
    var pStart = exitPos + new Vector3(Mathf.Cos(startA) * 8f, 0f, Mathf.Sin(startA) * 8f);
    var pEnd = exitPos + new Vector3(Mathf.Cos(endA) * 8f, 0f, Mathf.Sin(endA) * 8f);
    Assert.That(Vector3.Distance(pStart, dockPos), Is.EqualTo(14f).Within(0.02f));
    Assert.That(Vector3.Distance(pEnd, dockPos), Is.EqualTo(14f).Within(0.02f));
    // Arc midpoint is directly opposite dockPos (-X => x = -20)
    var midA = (startA + endA) * 0.5f;
    var pMid = exitPos + new Vector3(Mathf.Cos(midA) * 8f, 0f, Mathf.Sin(midA) * 8f);
    Assert.That(pMid.x, Is.EqualTo(-20f).Within(0.02f));

    // Completely inside dock circle => hidden (false)
    Assert.That(
      StationDockAlignmentCore.ComputeClippedExitSafeArc(new Vector3(-2f, 0f, 0f), 4f, dockPos, 14f, true, out _, out _, out var insideFull),
      Is.False);
    Assert.That(insideFull, Is.False);

    // Disjoint circles => full circle
    Assert.That(
      StationDockAlignmentCore.ComputeClippedExitSafeArc(new Vector3(-30f, 0f, 0f), 8f, dockPos, 14f, true, out _, out _, out var disjointFull),
      Is.True);
    Assert.That(disjointFull, Is.True);

    // Dock circle completely inside Exit circle => full Exit circle
    Assert.That(
      StationDockAlignmentCore.ComputeClippedExitSafeArc(new Vector3(-2f, 0f, 0f), 20f, dockPos, 10f, true, out _, out _, out var enclosingFull),
      Is.True);
    Assert.That(enclosingFull, Is.True);

    // Clip disabled => full circle; invalid radius => false
    Assert.That(
      StationDockAlignmentCore.ComputeClippedExitSafeArc(Vector3.zero, 5f, dockPos, 14f, false, out _, out _, out var unclippedFull),
      Is.True);
    Assert.That(unclippedFull, Is.True);
    Assert.That(
      StationDockAlignmentCore.ComputeClippedExitSafeArc(Vector3.zero, 0f, dockPos, 14f, true, out _, out _, out _),
      Is.False);

    // Exit-centered rearm lockout: stays locked inside Exit Safe circle, clears outside BOTH Dock & Exit circles
    StationDockAlignmentCore.EvaluateAutoDockZoneWithExitSafeRadius(
      new Vector3(-18f, 0f, 0f), dockPos, exitPos, true, 14f, 8f, true, out var t1, out var c1);
    Assert.That(t1, Is.False);
    Assert.That(c1, Is.False); // dist to exitPos is 6 < 8

    StationDockAlignmentCore.EvaluateAutoDockZoneWithExitSafeRadius(
      new Vector3(-21f, 0f, 0f), dockPos, exitPos, true, 14f, 8f, true, out var t2, out var c2);
    Assert.That(t2, Is.False);
    Assert.That(c2, Is.True); // dist to exitPos is 9 >= 8 and dist to dockPos is 21 >= 14

    // Disabled clears lockout
    StationDockAlignmentCore.EvaluateAutoDockZoneWithExitSafeRadius(
      Vector3.zero, dockPos, exitPos, false, 14f, 8f, true, out var t3, out var c3);
    Assert.That(t3, Is.False);
    Assert.That(c3, Is.True);
  }

  [Test]
  public void VehicleDockConfiguratorWidgets_StationKeepOutBoxAndSafeDockRadius_InvokeCallbacks()
  {
    var root = new GameObject("StationConfiguratorRoot", typeof(RectTransform));
    var widgets = new VehicleGuiWidgets(() => null);

    var keepOutEnabled = true;
    var keepOutOffset = Vector3.zero;
    var keepOutSize = new Vector3(6f, 4f, 6f);
    var keepOutYaw = 0f;
    var safeDockRadius = 18f;
    var errors = new List<string>();
    var saved = new List<string>();

    var card = VehicleDockConfiguratorWidgets.Render(
      root.transform,
      widgets,
      new VehicleDockConfiguratorWidgets.ConfiguratorCallbacks
      {
        HeaderTitle = "Station Docking Defaults & Safety",
        ShowDockPointOffset = false,
        ShowDockYaw = false,
        ShowMinClearance = false,
        ShowKeepOutBox = true,
        ShowAutoDockZone = true,
        Profile = DockingProfileConfig.CreateStationDefault(new Vector3(0f, 0.5f, 8f)),
        OnToggleKeepOutBox = v => keepOutEnabled = v,
        OnApplyKeepOutBoxOffset = v => keepOutOffset = v,
        OnApplyKeepOutBoxSize = v => keepOutSize = v,
        OnApplyKeepOutBoxYaw = v => keepOutYaw = v,
        OnApplySafeDockRadius = v => safeDockRadius = v,
        OnSaved = s => saved.Add(s),
        OnError = e => errors.Add(e)
      });

    var buttons = card.GetComponentsInChildren<Button>(true).ToList();
    var inputs = card.GetComponentsInChildren<InputField>(true).ToList();
    var texts = card.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();

    Assert.That(texts.Any(t => t.Contains("Min Hull Clearance")), Is.False);
    Assert.That(texts.Any(t => t.Contains("Dock Keep-Out Box")), Is.True);

    // Toggle Keep-Out Box
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Keep-Out: [ON]").onClick.Invoke();
    Assert.That(keepOutEnabled, Is.False);

    // Step Keep-Out Box size & reset
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "X+1").onClick.Invoke();
    Assert.That(keepOutSize.x, Is.EqualTo(7f));
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Y-1").onClick.Invoke();
    Assert.That(keepOutSize.y, Is.EqualTo(3f));
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Z+1").onClick.Invoke();
    Assert.That(keepOutSize.z, Is.EqualTo(7f));
    buttons.Where(b => b.GetComponentInChildren<Text>()?.text == "Reset").ElementAt(1).onClick.Invoke();
    Assert.That(keepOutSize, Is.EqualTo(new Vector3(6f, 4f, 6f)));

    // Keep-Out Box Offset & Size Apply (invalid + valid)
    var applyButtons = buttons.Where(b => b.GetComponentInChildren<Text>()?.text == "Apply").ToList();
    // Apply button order: [0] KeepOutBoxOffset, [1] KeepOutBoxSize, [2] AutoDockRadius, [3] SafeDockRadius, [4] EntryExitOffset
    inputs.First(i => i.gameObject.name == "KeepOutBoxOffsetXInput").text = "2.5";
    applyButtons[0].onClick.Invoke();
    Assert.That(keepOutOffset.x, Is.EqualTo(2.5f));

    inputs.First(i => i.gameObject.name == "KeepOutBoxSizeXInput").text = "bad";
    applyButtons[1].onClick.Invoke();
    Assert.That(errors.Count, Is.EqualTo(1));
    inputs.First(i => i.gameObject.name == "KeepOutBoxSizeXInput").text = "12";
    inputs.First(i => i.gameObject.name == "KeepOutBoxSizeYInput").text = "5";
    inputs.First(i => i.gameObject.name == "KeepOutBoxSizeZInput").text = "8";
    applyButtons[1].onClick.Invoke();
    Assert.That(keepOutSize, Is.EqualTo(new Vector3(12f, 5f, 8f)));

    // Keep-Out Box Yaw stepper
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "+15°").onClick.Invoke();
    Assert.That(keepOutYaw, Is.EqualTo(15f));

    // Safe Dock Radius Apply (invalid + valid) + Reset
    inputs.First(i => i.gameObject.name == "SafeDockRadiusInput").text = "bad";
    applyButtons[3].onClick.Invoke();
    Assert.That(errors.Count, Is.EqualTo(2));
    inputs.First(i => i.gameObject.name == "SafeDockRadiusInput").text = "30";
    applyButtons[3].onClick.Invoke();
    Assert.That(safeDockRadius, Is.EqualTo(30f));
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Reset (18m)").onClick.Invoke();
    Assert.That(safeDockRadius, Is.EqualTo(18f));
    Assert.That(saved.Any(s => s.Contains("safeDockRadius=30")), Is.True);
  }

  [Test]
  public void VehicleDockConfiguratorWidgets_StationMaxDockDistance_InvokeCallbacks()
  {
    var root = new GameObject("StationMaxDockDistRoot", typeof(RectTransform));
    var widgets = new VehicleGuiWidgets(() => null);

    var maxDockDistance = 100f;
    var errors = new List<string>();
    var saved = new List<string>();
    var rebuilds = 0;

    var card = VehicleDockConfiguratorWidgets.Render(
      root.transform,
      widgets,
      new VehicleDockConfiguratorWidgets.ConfiguratorCallbacks
      {
        HeaderTitle = "Station Docking Defaults & Safety",
        ShowDockPointOffset = false,
        ShowDockYaw = false,
        ShowMinClearance = false,
        ShowKeepOutBox = false,
        ShowAutoDockZone = false,
        ShowMaxDockDistance = true,
        Profile = DockingProfileConfig.CreateStationDefault(new Vector3(0f, 0.5f, 8f)),
        OnApplyMaxDockDistance = v => maxDockDistance = v,
        OnSaved = s => saved.Add(s),
        OnError = e => errors.Add(e),
        OnRequestRebuild = () => rebuilds++
      });

    var buttons = card.GetComponentsInChildren<Button>(true).ToList();
    var inputs = card.GetComponentsInChildren<InputField>(true).ToList();
    var texts = card.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();

    Assert.That(texts.Any(t => t.Contains("Max Dock Distance (100m")), Is.True);

    // Step -10m / +10m
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "-10m").onClick.Invoke();
    Assert.That(maxDockDistance, Is.EqualTo(90f));
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "+10m").onClick.Invoke();
    Assert.That(maxDockDistance, Is.EqualTo(110f));

    // Invalid input -> error
    var applyButtons = buttons.Where(b => b.GetComponentInChildren<Text>()?.text == "Apply").ToList();
    var distInput = inputs.First(i => i.gameObject.name == "MaxDockDistanceInput");
    distInput.text = "250";
    applyButtons[0].onClick.Invoke();
    Assert.That(errors.Count, Is.EqualTo(1));

    // Valid input -> 200m
    distInput.text = "200";
    applyButtons[0].onClick.Invoke();
    Assert.That(maxDockDistance, Is.EqualTo(200f));
    Assert.That(saved.Any(s => s.Contains("maxDockDistance=200")), Is.True);

    // Reset (100m)
    buttons.First(b => b.GetComponentInChildren<Text>()?.text == "Reset (100m)").onClick.Invoke();
    Assert.That(maxDockDistance, Is.EqualTo(100f));
    Assert.That(rebuilds, Is.GreaterThanOrEqualTo(4));
  }
}
