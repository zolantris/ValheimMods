using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.Tests.RailSystem;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class DockClampAndAutoDockSyncTests
{
  private static readonly FieldInfo StationIdField =
    typeof(VehicleStationComponent).GetField("_stationId", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo StationNameField =
    typeof(VehicleStationComponent).GetField("_stationName", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo StationNviewField =
    typeof(VehicleStationComponent).GetField("_nview", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo VmPersistentIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo VpcDockClampsField =
    typeof(VehiclePiecesController).GetField("m_dockClamps", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo VpcAllCollidersField =
    typeof(VehiclePiecesController).GetField("allVehicleColliders", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private static readonly Dictionary<ZNetView, ZDO> _nviewZdos = new();
  private static readonly Dictionary<ZDO, Dictionary<string, bool>> _zdoBools = new();
  private static readonly Dictionary<ZDO, Dictionary<string, float>> _zdoFloats = new();
  private static readonly Dictionary<ZDO, Dictionary<string, string>> _zdoStrings = new();
  private static readonly Dictionary<ZDO, Dictionary<string, int>> _zdoInts = new();
  private static readonly Dictionary<ZDO, Dictionary<string, Vector3>> _zdoVec3s = new();

  private DockingTestScope _scope = null!;
  private Harmony _harmony = null!;
  private GameObject? _previousRaftMast;

  [SetUp]
  public void SetUp()
  {
    _scope = new DockingTestScope(enableRigidbody: true);
    DockingTestScope.EnsureDockingConfigBoundAndReset();
    _harmony = new Harmony($"com.valheimvehicles.tests.dockclamp.{Guid.NewGuid():N}");
    InstallZdoPatches();

    _previousRaftMast = LoadValheimAssets.raftMast;
    LoadValheimAssets.raftMast = null!;
    VehicleDockController.ClearCachedTetherMaterialsForTests();

    VehicleStationComponent.ActiveById.Clear();
    VehicleStationDockRegistry.Reset();
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    ClearZdoMaps();
  }

  [TearDown]
  public void TearDown()
  {
    LoadValheimAssets.raftMast = _previousRaftMast!;
    VehicleDockController.ClearCachedTetherMaterialsForTests();

    VehicleStationComponent.ActiveById.Clear();
    VehicleStationDockRegistry.Reset();
    VehicleDockClampComponent.ClearActiveStationClampsForTests();
    VehicleManager.VehicleInstances.Clear();
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    ClearZdoMaps();
    _harmony.UnpatchAll(_harmony.Id);
    _scope.Dispose();
  }

  private static void ClearZdoMaps()
  {
    _nviewZdos.Clear();
    _zdoBools.Clear();
    _zdoFloats.Clear();
    _zdoStrings.Clear();
    _zdoInts.Clear();
    _zdoVec3s.Clear();
  }

  private void InstallZdoPatches()
  {
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleManager), "GetPersistentID"),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchGetPersistentId)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchTrue)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchGetZdo)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchTrue)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchTrue)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchGetBool)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchSetBool)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchGetFloat)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(float) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchSetFloat)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchGetString)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchSetString)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchGetInt)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchSetInt)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(string), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchGetVec3)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(DockClampAndAutoDockSyncTests), nameof(PatchSetVec3)));
  }

  private static bool PatchTrue(ref bool __result) { __result = true; return false; }

  private static bool PatchGetPersistentId(VehicleManager __instance, ref int __result)
  {
    __result = (int)VmPersistentIdField.GetValue(__instance)!;
    return false;
  }

  private static bool PatchGetZdo(ZNetView __instance, ref ZDO? __result)
  {
    __result = _nviewZdos.TryGetValue(__instance, out var zdo) ? zdo : null;
    return false;
  }

  private static bool PatchGetBool(ZDO __instance, string name, bool defaultValue, ref bool __result)
  {
    __result = _zdoBools.TryGetValue(__instance, out var d) && d.TryGetValue(name, out var v) ? v : defaultValue;
    return false;
  }

  private static bool PatchSetBool(ZDO __instance, string name, bool value)
  {
    if (!_zdoBools.TryGetValue(__instance, out var d)) _zdoBools[__instance] = d = new();
    d[name] = value;
    return false;
  }

  private static bool PatchGetFloat(ZDO __instance, string name, float defaultValue, ref float __result)
  {
    __result = _zdoFloats.TryGetValue(__instance, out var d) && d.TryGetValue(name, out var v) ? v : defaultValue;
    return false;
  }

  private static bool PatchSetFloat(ZDO __instance, string name, float value)
  {
    if (!_zdoFloats.TryGetValue(__instance, out var d)) _zdoFloats[__instance] = d = new();
    d[name] = value;
    return false;
  }

  private static bool PatchGetString(ZDO __instance, string name, string defaultValue, ref string __result)
  {
    __result = _zdoStrings.TryGetValue(__instance, out var d) && d.TryGetValue(name, out var v) ? v : defaultValue;
    return false;
  }

  private static bool PatchSetString(ZDO __instance, string name, string value)
  {
    if (!_zdoStrings.TryGetValue(__instance, out var d)) _zdoStrings[__instance] = d = new();
    d[name] = value;
    return false;
  }

  private static bool PatchGetInt(ZDO __instance, string name, int defaultValue, ref int __result)
  {
    __result = _zdoInts.TryGetValue(__instance, out var d) && d.TryGetValue(name, out var v) ? v : defaultValue;
    return false;
  }

  private static bool PatchSetInt(ZDO __instance, string name, int value)
  {
    if (!_zdoInts.TryGetValue(__instance, out var d)) _zdoInts[__instance] = d = new();
    d[name] = value;
    return false;
  }

  private static bool PatchGetVec3(ZDO __instance, string name, Vector3 defaultValue, ref Vector3 __result)
  {
    __result = _zdoVec3s.TryGetValue(__instance, out var d) && d.TryGetValue(name, out var v) ? v : defaultValue;
    return false;
  }

  private static bool PatchSetVec3(ZDO __instance, string name, Vector3 value)
  {
    if (!_zdoVec3s.TryGetValue(__instance, out var d)) _zdoVec3s[__instance] = d = new();
    d[name] = value;
    return false;
  }

  private (GameObject Go, VehicleManager Manager, Rigidbody Body, VehiclePiecesController Pieces, VehicleDockController Dock, VehicleDockClampComponent Clamp)
    CreateVehicleRig(string name, int persistentId, Vector3 position, Quaternion rotation)
  {
    var go = new GameObject(name);
    go.transform.position = position;
    go.transform.rotation = rotation;

    var body = (Rigidbody)RuntimeHelpers.GetUninitializedObject(typeof(Rigidbody));
    _scope.Harness.Registry.RegisterComponent(go, body);
    body.position = position;
    body.rotation = rotation;

    var mv = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _scope.Harness.Registry.RegisterComponent(go, mv);
    mv.m_body = body;

    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    VpcDockClampsField.SetValue(vpc, new List<VehicleDockClampComponent>());
    VpcAllCollidersField.SetValue(vpc, new List<Collider>());
    _scope.Harness.Registry.RegisterComponent(go, vpc);

    var vm = (VehicleManager)RuntimeHelpers.GetUninitializedObject(typeof(VehicleManager));
    VmPersistentIdField.SetValue(vm, persistentId);
    vm.vehicleVariant = VehicleVariant.Water;
    vm.MovementController = mv;
    vm.PiecesController = vpc;
    _scope.Harness.Registry.RegisterComponent(go, vm);

    mv.Manager = vm;
    vpc.Manager = vm;
    if (persistentId != 0) VehicleManager.VehicleInstances[persistentId] = vm;

    var clampGo = new GameObject($"{name}_Clamp");
    clampGo.transform.SetParent(go.transform, false);
    clampGo.transform.localPosition = new Vector3(0f, 0f, 2f);
    var clamp = clampGo.AddComponent<VehicleDockClampComponent>();
    clamp.BindToVehicle(vpc);

    var dock = vm.GetOrAddDockController();
    return (go, vm, body, vpc, dock, clamp);
  }

  private static uint _nextStationZdoUid = 1;

  private (VehicleStationComponent Station, ZDO Zdo) CreateStationWithZdo(string id, Vector3 position, Vector3 dockOffset)
  {
    var go = new GameObject(id);
    go.transform.position = position;
    go.transform.rotation = Quaternion.identity;

    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, _nextStationZdoUid++);
    _nviewZdos[nview] = zdo;
    _scope.Harness.Registry.RegisterComponent(go, nview);

    var station = go.AddComponent<VehicleStationComponent>();
    StationIdField.SetValue(station, id);
    StationNameField.SetValue(station, id);
    StationNviewField.SetValue(station, nview);
    station.ApplyDockOffset(dockOffset, persistToZdo: false);
    VehicleStationComponent.ActiveById[id] = station;
    return (station, zdo);
  }

  [Test]
  public void AutoDockEnabledAndRadius_ReadLiveFromZdo_AndTriggerRemoteVehicleOwner()
  {
    var (station, zdo) = CreateStationWithZdo("station_sync", Vector3.zero, new Vector3(0f, 0f, 6f));
    Assert.That(station.AutoDockEnabled, Is.False);
    Assert.That(station.AutoDockRadius, Is.EqualTo(StationDockConstants.DefaultAutoDockRadiusMeters));

    // Simulate another peer enabling auto-dock and updating radius directly in ZDO.
    zdo.Set(RailZdoVars.StationAutoDockEnabled, true);
    zdo.Set(RailZdoVars.StationAutoDockRadius, 12f);

    Assert.That(station.AutoDockEnabled, Is.True);
    Assert.That(station.AutoDockRadius, Is.EqualTo(12f));

    var rig = CreateVehicleRig("RemoteBoat", 501, new Vector3(0f, 0f, 10f), Quaternion.identity);
    var triggered = rig.Dock.TickFixedUpdate(0.02f);

    Assert.That(triggered, Is.True);
    Assert.That(rig.Dock.IsDockingOrDockedAtStation, Is.True);
    Assert.That(rig.Dock.DockedStationId, Is.EqualTo("station_sync"));
    Assert.That(rig.Dock.IsDockTetherRopeVisible, Is.True);
  }

  [Test]
  public void DockTetherRope_ShowsForStationAndVehicleDock_AndCleansUpOnUndockAndDestroy()
  {
    var (station, _) = CreateStationWithZdo("station_rope", Vector3.zero, new Vector3(0f, 0f, 8f));
    var child = CreateVehicleRig("ChildBoat", 601, new Vector3(0f, 0f, 14f), Quaternion.identity);

    // 1. Station dock without a station-side clamp connects the rope to the actual Vehicle Station
    //    (not the empty-water DockOffset).
    var docked = child.Dock.BeginStationDock(station, -1, 0, out var reason);
    Assert.That(docked, Is.True, reason.ToString());
    Assert.That(child.Dock.IsDockTetherRopeVisible, Is.True);
    Assert.That(child.Dock.DockTetherLine, Is.Not.Null);
    Assert.That(child.Dock.DockTetherLine!.textureMode, Is.EqualTo(LineTextureMode.Tile));
    Assert.That(child.Dock.TryResolveDockTetherEndpoints(out var vStart, out var sEnd), Is.True);
    Assert.That(vStart, Is.EqualTo(child.Clamp.WorldAttachPosition));
    Assert.That(sEnd, Is.EqualTo(station.transform.TransformPoint(VehicleDockController.StationTetherLocalOffset)));
    Assert.That(sEnd, Is.Not.EqualTo(station.transform.TransformPoint(station.DockOffset)));

    // 2. Undocking hides the tether rope.
    child.Dock.BeginUndock(clearZdo: false, immediate: true);
    child.Dock.UpdateDockTetherRope();
    Assert.That(child.Dock.IsDockTetherRopeVisible, Is.False);

    // 3. Vehicle-to-vehicle tether draws rope between child clamp and parent clamp.
    var parent = CreateVehicleRig("ParentBoat", 602, new Vector3(0f, 0f, 20f), Quaternion.identity);
    var tethered = child.Dock.BeginVehicleTether(parent.Manager, -1, out var tetherReason);
    Assert.That(tethered, Is.True, tetherReason.ToString());
    Assert.That(child.Dock.IsDockTetherRopeVisible, Is.True);
    Assert.That(child.Dock.TryResolveDockTetherEndpoints(out var cStart, out var pEnd), Is.True);
    Assert.That(cStart, Is.EqualTo(child.Clamp.WorldAttachPosition));
    Assert.That(pEnd, Is.EqualTo(parent.Clamp.WorldAttachPosition));

    // 4. Destroying the vehicle cleans up the tether rope object.
    UnityEngine.Object.DestroyImmediate(child.Go);
    Assert.That(child.Dock.DockTetherLine, Is.Null);
  }

  [Test]
  public void ResolveStationTetherWorldPosition_PrefersLinkedClampThenAttachPointThenStationPost()
  {
    Assert.That(VehicleDockController.ResolveStationTetherWorldPosition(null!), Is.EqualTo(Vector3.zero));

    var (station, _) = CreateStationWithZdo("station_tether_anchor", new Vector3(10f, 2f, -5f), new Vector3(0f, 0.5f, 8f));
    Assert.That(
      VehicleDockController.ResolveStationTetherWorldPosition(station),
      Is.EqualTo(station.transform.TransformPoint(VehicleDockController.StationTetherLocalOffset)));

    // Optional explicit attachpoint child on the Vehicle Station prefab.
    var attachGo = new GameObject("attachpoint");
    attachGo.transform.SetParent(station.transform, false);
    attachGo.transform.localPosition = new Vector3(0f, 1.75f, 0.5f);
    Assert.That(
      VehicleDockController.ResolveStationTetherWorldPosition(station),
      Is.EqualTo(attachGo.transform.position));

    // A linked station-side Dock Clamp takes highest priority over the station post/attachpoint.
    var stationClampGo = new GameObject("LinkedStationClamp");
    stationClampGo.transform.position = new Vector3(12f, 2.5f, -3f);
    var stationClamp = stationClampGo.AddComponent<VehicleDockClampComponent>();
    Assert.That(
      VehicleDockController.ResolveStationTetherWorldPosition(station),
      Is.EqualTo(stationClamp.WorldAttachPosition));
  }

  [Test]
  public void StationTieOffClamp_ConnectsVisualRope_WithoutOverridingStationDockOffset()
  {
    var stationPos = Vector3.zero;
    var dockOffset = new Vector3(0f, 0f, 8f);
    var (station, _) = CreateStationWithZdo("station_tieoff_no_override", stationPos, dockOffset);
    station.ApplyDockYawOffset(0f, persistToZdo: false);
    station.ApplyEntryExitOffset(new Vector3(0f, 0f, 6f), persistToZdo: false);

    // Place a station-side vehicle tie-off within link radius at a very different location/rotation.
    var tieOffGo = new GameObject("StationTieOff");
    tieOffGo.transform.position = new Vector3(5f, 1.5f, 2f);
    tieOffGo.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
    var tieOff = tieOffGo.AddComponent<VehicleDockClampComponent>();

    var expectedDockPos = station.transform.TransformPoint(dockOffset);
    var expectedExitPos = expectedDockPos + new Vector3(0f, 0f, 6f);

    // Dock and exit resolvers must keep using the station's configured DockOffset / DockYawOffset.
    Assert.That(VehicleDockController.ResolveStationDockWorldPosition(station), Is.EqualTo(expectedDockPos));
    Assert.That(VehicleDockController.ResolveStationExitWorldPosition(station).x, Is.EqualTo(expectedExitPos.x).Within(0.01f));
    Assert.That(VehicleDockController.ResolveStationExitWorldPosition(station).z, Is.EqualTo(expectedExitPos.z).Within(0.01f));

    // Visual tether resolver must still connect to the placed tie-off.
    Assert.That(VehicleDockController.ResolveStationTetherWorldPosition(station), Is.EqualTo(tieOff.WorldAttachPosition));

    // Visualizer must render the station's configured DockOffset / DockYawOffset, not the tie-off.
    var visualizer = VehicleDockPointVisualizer.EnsureForStation(station);
    Assert.That(
      visualizer.TryResolveVisualizationGeometry(out var vizDockPos, out var vizDockFwd, out var vizExitPos, out _, out _),
      Is.True);
    Assert.That(vizDockPos, Is.EqualTo(expectedDockPos));
    Assert.That(Vector3.Dot(vizDockFwd, Vector3.forward), Is.EqualTo(1f).Within(0.001f));
    Assert.That(vizExitPos.x, Is.EqualTo(expectedExitPos.x).Within(0.01f));
    Assert.That(vizExitPos.z, Is.EqualTo(expectedExitPos.z).Within(0.01f));

    // Vehicle docking aligns the boat's clamp to the station's configured DockOffset while the tether rope connects to the tie-off.
    var boat = CreateVehicleRig("TieOffBoat", 620, new Vector3(0f, 0f, 12f), Quaternion.identity);
    Assert.That(boat.Dock.BeginStationDock(station, -1, 0, out _), Is.True);
    var expectedBoatTargetPos = expectedDockPos - (Quaternion.Euler(0f, boat.Dock.SnappedWorldYawDegrees, 0f) * boat.Clamp.transform.localPosition);
    Assert.That(boat.Dock.TargetPosition.x, Is.EqualTo(expectedBoatTargetPos.x).Within(0.01f));
    Assert.That(boat.Dock.TargetPosition.z, Is.EqualTo(expectedBoatTargetPos.z).Within(0.01f));
    Assert.That(boat.Dock.SnappedWorldYawDegrees, Is.EqualTo(0f).Within(0.1f));
    Assert.That(boat.Dock.TryResolveDockTetherEndpoints(out _, out var tetherTarget), Is.True);
    Assert.That(tetherTarget, Is.EqualTo(tieOff.WorldAttachPosition));

    // Candidate query reports the station's DockOffset position (not the tie-off position).
    var candidates = boat.Dock.BuildDockCandidates(30f);
    var stationCandidate = candidates.Find(c => c.TargetKind == StationDockTargetKind.Station && c.TargetId == station.StationId);
    Assert.That(stationCandidate, Is.Not.Null);
    Assert.That(stationCandidate!.WorldPosition, Is.EqualTo(expectedDockPos));
    Assert.That(stationCandidate.HasDockClamp, Is.True);
    Assert.That(stationCandidate.ClampCount, Is.EqualTo(1));
  }

  [Test]
  public void DockTetherRope_UsesValheimRopeMaterialWhenAvailable_AndFallsBackGracefully()
  {
    var (station, _) = CreateStationWithZdo("station_mat", Vector3.zero, new Vector3(0f, 0f, 8f));

    // Without raftMast loaded, fallback material is used without poisoning the rope material cache.
    var fallbackBoat = CreateVehicleRig("FallbackBoat", 611, new Vector3(0f, 0f, 12f), Quaternion.identity);
    Assert.That(fallbackBoat.Dock.BeginStationDock(station, -1, 0, out _), Is.True);
    Assert.That(fallbackBoat.Dock.DockTetherLine, Is.Not.Null);
    Assert.That(fallbackBoat.Dock.DockTetherLine!.textureMode, Is.EqualTo(LineTextureMode.Tile));
    Assert.That(fallbackBoat.Dock.DockTetherLine!.startColor, Is.Not.EqualTo(Color.white));
    fallbackBoat.Dock.BeginUndock(clearZdo: false, immediate: true);

    // Once LoadValheimAssets.raftMast provides a LineRenderer rope material, new tether ropes use it.
    var mastGo = new GameObject("VanillaRaftMast");
    var mastRopeChild = new GameObject("RopeVisual");
    mastRopeChild.transform.SetParent(mastGo.transform, false);
    var mastLine = mastRopeChild.AddComponent<LineRenderer>();
    var ropeMaterial = new Material(Shader.Find("Sprites/Default")) { name = "ValheimRopeMat" };
    mastLine.sharedMaterial = ropeMaterial;
    LoadValheimAssets.raftMast = mastGo;

    var ropeBoat = CreateVehicleRig("RopeBoat", 612, new Vector3(0f, 0f, 12f), Quaternion.identity);
    Assert.That(ropeBoat.Dock.BeginStationDock(station, -1, 0, out _), Is.True);
    Assert.That(ropeBoat.Dock.DockTetherLine, Is.Not.Null);
    Assert.That(ropeBoat.Dock.DockTetherLine!.sharedMaterial, Is.SameAs(ropeMaterial));
    Assert.That(ropeBoat.Dock.DockTetherLine!.textureMode, Is.EqualTo(LineTextureMode.Tile));
    Assert.That(ropeBoat.Dock.DockTetherLine!.startColor, Is.EqualTo(Color.white));
    Assert.That(ropeBoat.Dock.DockTetherLine!.endColor, Is.EqualTo(Color.white));

    // Subsequent resolution hits the cached rope material directly.
    var cachedMat = VehicleDockController.ResolveDockTetherMaterial(out var usesRopeMaterial);
    Assert.That(usesRopeMaterial, Is.True);
    Assert.That(cachedMat, Is.SameAs(ropeMaterial));
  }

  [Test]
  public void VehicleDockClampComponent_HoverAndInteract_DocksNearestAndReleases()
  {
    var messages = new List<string>();
    var (station, _) = CreateStationWithZdo("station_clamp_interact", Vector3.zero, new Vector3(0f, 0f, 6f));
    var rig = CreateVehicleRig("InteractBoat", 701, new Vector3(0f, 0f, 12f), Quaternion.identity);
    rig.Clamp.PlayerMessageHandler = messages.Add;

    // Station clamp keeps non-interactive station hover text.
    var stationClampGo = new GameObject("StationClamp");
    stationClampGo.transform.position = new Vector3(50f, 0f, 0f);
    var stationClamp = stationClampGo.AddComponent<VehicleDockClampComponent>();
    Assert.That(stationClamp.GetHoverText(), Does.Contain("Station"));
    Assert.That(stationClamp.GetHoverText(), Does.Not.Contain("[<color=yellow><b>E</b></color>]"));
    Assert.That(stationClamp.Interact(null!, hold: false, alt: false), Is.False);
    Assert.That(stationClamp.UseItem(null!, null!), Is.False);

    // Undocked vehicle clamp shows Dock to Nearest and ignores hold=true.
    Assert.That(rig.Clamp.GetHoverText(), Does.Contain("Dock to Nearest"));
    Assert.That(rig.Clamp.Interact(null!, hold: true, alt: false), Is.False);

    // Interacting when undocked docks to nearest station.
    Assert.That(rig.Clamp.Interact(null!, hold: false, alt: false), Is.True);
    Assert.That(rig.Dock.IsDockingOrDockedAtStation, Is.True);
    Assert.That(rig.Dock.DockedStationId, Is.EqualTo(station.StationId));
    Assert.That(rig.Clamp.GetHoverText(), Does.Contain("Release Dock Clamp"));
    Assert.That(messages, Has.Count.EqualTo(1));

    // Interacting while docking/docked releases the dock clamp.
    Assert.That(rig.Clamp.Interact(null!, hold: false, alt: false), Is.True);
    Assert.That(rig.Dock.IsDockingOrDocked, Is.False);
    Assert.That(messages, Has.Count.EqualTo(2));
  }

  [Test]
  public void TryDockOrUndockNearest_ReturnsFalseWhenOutOfRange_AndTethersNearestParentVehicle()
  {
    var rig = CreateVehicleRig("SoloBoat", 801, Vector3.zero, Quaternion.identity);
    Assert.That(rig.Dock.TryDockOrUndockNearest(out var noTargetMsg), Is.False);
    Assert.That(noTargetMsg, Is.Not.Empty);

    var parent = CreateVehicleRig("NearbyParent", 802, new Vector3(0f, 0f, 10f), Quaternion.identity);
    Assert.That(rig.Dock.TryDockOrUndockNearest(out _), Is.True);
    Assert.That(rig.Dock.IsDockingOrDocked, Is.True);
    Assert.That(rig.Dock.DockedParentVehicle, Is.SameAs(parent.Manager));

    Assert.That(rig.Dock.TryDockOrUndockNearest(out _), Is.True);
    Assert.That(rig.Dock.IsDockingOrDocked, Is.False);
  }

  [Test]
  public void DockClamp_Interact_IgnoresNearbyVehicle_AndDocksOnlyToNearestStation()
  {
    var rig = CreateVehicleRig("ClampBoat", 811, Vector3.zero, Quaternion.identity);
    var nearbyParent = CreateVehicleRig("CloserParentVehicle", 812, new Vector3(0f, 0f, 5f), Quaternion.identity);
    var messages = new List<string>();
    rig.Clamp.PlayerMessageHandler = messages.Add;

    // Only a nearby vehicle is in range -> dock clamp must NOT dock to it.
    Assert.That(rig.Clamp.Interact(null!, hold: false, alt: false), Is.False);
    Assert.That(rig.Dock.IsDockingOrDocked, Is.False);
    Assert.That(rig.Dock.DockedParentVehicle, Is.Null);
    Assert.That(messages, Has.Count.EqualTo(1));
    Assert.That(messages[0], Does.Contain("station").IgnoreCase);

    // Direct call with stationsOnly: true behaves identically.
    Assert.That(rig.Dock.TryDockOrUndockNearest(out var stationOnlyMsg, stationsOnly: true), Is.False);
    Assert.That(stationOnlyMsg, Does.Contain("station").IgnoreCase);
    Assert.That(nearbyParent.Dock.HasDockedChildren, Is.False);

    // Now place a farther land station inside docking range -> dock clamp docks to the station, not the closer vehicle.
    var (station, _) = CreateStationWithZdo("st_land_only", new Vector3(0f, 0f, 12f), Vector3.zero);
    Assert.That(rig.Clamp.Interact(null!, hold: false, alt: false), Is.True);
    Assert.That(rig.Dock.IsDockingOrDockedAtStation, Is.True);
    Assert.That(rig.Dock.DockedStationId, Is.EqualTo(station.StationId));
    Assert.That(rig.Dock.DockedParentVehicle, Is.Null);
  }

  [Test]
  public void SafeDockRadius_CoreMath_ClampStepParseAndEffectiveRanges()
  {
    Assert.That(DockingConfiguratorCore.ClampSafeDockRadiusMeters(float.NaN), Is.EqualTo(StationDockConstants.DefaultSafeDockRadiusMeters));
    Assert.That(DockingConfiguratorCore.ClampSafeDockRadiusMeters(1f), Is.EqualTo(StationDockConstants.MinSafeDockRadiusMeters));
    Assert.That(DockingConfiguratorCore.ClampSafeDockRadiusMeters(999f), Is.EqualTo(StationDockConstants.MaxSafeDockRadiusMeters));
    Assert.That(DockingConfiguratorCore.StepSafeDockRadius(18f, 4f), Is.EqualTo(22f));
    Assert.That(DockingConfiguratorCore.StepSafeDockRadius(18f, -50f), Is.EqualTo(StationDockConstants.MinSafeDockRadiusMeters));

    Assert.That(DockingConfiguratorCore.TryParseSafeDockRadius("28", out var parsed, out var err), Is.True);
    Assert.That(parsed, Is.EqualTo(28f));
    Assert.That(err, Is.Empty);

    Assert.That(DockingConfiguratorCore.TryParseSafeDockRadius("abc", out _, out err), Is.False);
    Assert.That(err, Is.Not.Empty);
    Assert.That(DockingConfiguratorCore.TryParseSafeDockRadius("2", out _, out err), Is.False);
    Assert.That(err, Is.Not.Empty);

    // Safe radius is always >= capture radius, and manual range is >= max(config, safe).
    Assert.That(DockingConfiguratorCore.ResolveEffectiveSafeDockRadiusMeters(14f, 10f), Is.EqualTo(14f));
    Assert.That(DockingConfiguratorCore.ResolveEffectiveSafeDockRadiusMeters(8f, 30f), Is.EqualTo(30f));
    Assert.That(DockingConfiguratorCore.ResolveEffectiveManualDockRangeMeters(20f, 30f), Is.EqualTo(30f));
    Assert.That(DockingConfiguratorCore.ResolveEffectiveManualDockRangeMeters(40f, 20f), Is.EqualTo(40f));

    // EvaluateAutoDockZoneWithSafeRadius respects explicit safe radius for rearm lockout.
    StationDockAlignmentCore.EvaluateAutoDockZoneWithSafeRadius(
      new Vector3(0f, 0f, 20f), Vector3.zero, true, 8f, 25f, true, out var trig1, out var clear1);
    Assert.That(trig1, Is.False);
    Assert.That(clear1, Is.False);

    StationDockAlignmentCore.EvaluateAutoDockZoneWithSafeRadius(
      new Vector3(0f, 0f, 26f), Vector3.zero, true, 8f, 25f, true, out var trig2, out var clear2);
    Assert.That(trig2, Is.False);
    Assert.That(clear2, Is.True);
  }

  [Test]
  public void AutoDockUndock_ForcesGuidedExitPastSafeRadius_RearmChecksClamp_AndManualDockWorksInsideSafeRadius()
  {
    var (station, zdo) = CreateStationWithZdo("station_safe", Vector3.zero, new Vector3(0f, 0f, 4f));
    zdo.Set(RailZdoVars.StationAutoDockEnabled, true);
    zdo.Set(RailZdoVars.StationAutoDockRadius, 8f);
    zdo.Set(RailZdoVars.StationSafeDockRadius, 30f);

    Assert.That(station.SafeDockRadius, Is.EqualTo(30f));
    Assert.That(station.GetDockingProfile().SafeDockRadiusMeters, Is.EqualTo(30f));

    // Manual dock range expands to SafeDockRadius (30m) even when DockingConfig.DockRangeMeters is 20m.
    DockingConfig.StationDockRangeMeters!.Value = 20f;
    var rig = CreateVehicleRig("SafeBoat", 901, new Vector3(0f, 0f, 29f), Quaternion.identity);
    var candidates = rig.Dock.BuildDockCandidates(DockingConfig.DockRangeMeters);
    var stCandidate = candidates.Find(c => c.TargetId == "station_safe");
    Assert.That(stCandidate, Is.Not.Null);
    Assert.That(stCandidate!.IsInRange, Is.True);

    Assert.That(rig.Dock.BeginStationDock(station, -1, 0, out var reason), Is.True, reason.ToString());

    // Undocking from an auto-dock station engages ExitingDock automatically and pushes exit past SafeDockRadius.
    Assert.That(rig.Dock.BeginUndock(clearZdo: false, immediate: false, useGuidedExit: false), Is.True);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.ExitingDock));
    Assert.That(rig.Dock.IsAutoDockLockedOutForStation(station.StationId), Is.True);

    // Move body outside SafeDockRadius (35m) while clamp is still inside SafeDockRadius (29m).
    rig.Dock.BeginUndock(clearZdo: false, immediate: true);
    var exitPosField = typeof(VehicleDockController).GetField("_currentPhase", BindingFlags.Instance | BindingFlags.NonPublic)!;
    exitPosField.SetValue(rig.Dock, StationDockPhase.Undocked);
    rig.Body.position = new Vector3(0f, 0f, 35f);
    rig.Go.transform.position = new Vector3(0f, 0f, 35f);
    rig.Clamp.transform.position = new Vector3(0f, 0f, 29f);
    rig.Dock.TickFixedUpdate(0.02f);
    Assert.That(rig.Dock.IsAutoDockLockedOutForStation(station.StationId), Is.True);

    // Now move clamp beyond exitPos (z=8) + SafeDockRadius (30) = 38m -> lockout clears.
    rig.Clamp.transform.position = new Vector3(0f, 0f, 40f);
    rig.Dock.TickFixedUpdate(0.02f);
    Assert.That(rig.Dock.IsAutoDockLockedOutForStation(station.StationId), Is.False);
  }

  [Test]
  public void StationKeepOutBox_PersistsToZdoAndSyncsBack()
  {
    var (station, zdo) = CreateStationWithZdo("station_keepout", new Vector3(10f, 0f, 20f), new Vector3(0f, 0f, 8f));
    Assert.That(station.KeepOutBoxEnabled, Is.True);
    Assert.That(station.KeepOutBoxOffset, Is.EqualTo(Vector3.zero));
    Assert.That(station.KeepOutBoxSize, Is.EqualTo(new Vector3(6f, 4f, 6f)));
    Assert.That(station.KeepOutBoxYawOffset, Is.EqualTo(0f));

    station.ApplyKeepOutBoxEnabled(false, persistToZdo: true);
    station.ApplyKeepOutBoxOffset(new Vector3(2f, 1f, -3f), persistToZdo: true);
    station.ApplyKeepOutBoxSize(new Vector3(12f, 5f, 9f), persistToZdo: true);
    station.ApplyKeepOutBoxYawOffset(45f, persistToZdo: true);
    station.ApplySafeDockRadius(28f, persistToZdo: true);

    Assert.That(zdo.GetBool(RailZdoVars.StationKeepOutBoxEnabled, true), Is.False);
    Assert.That(zdo.GetVec3(RailZdoVars.StationKeepOutBoxOffset, Vector3.zero), Is.EqualTo(new Vector3(2f, 1f, -3f)));
    Assert.That(zdo.GetVec3(RailZdoVars.StationKeepOutBoxSize, Vector3.zero), Is.EqualTo(new Vector3(12f, 5f, 9f)));
    Assert.That(zdo.GetFloat(RailZdoVars.StationKeepOutBoxYawOffset, 0f), Is.EqualTo(45f));
    Assert.That(zdo.GetFloat(RailZdoVars.StationSafeDockRadius, 0f), Is.EqualTo(28f));

    // Mutate ZDO externally (simulating another peer) and verify SyncDockingProfileFromZdo pulls it in
    zdo.Set(RailZdoVars.StationKeepOutBoxEnabled, true);
    zdo.Set(RailZdoVars.StationKeepOutBoxOffset, new Vector3(-4f, 0f, 2f));
    zdo.Set(RailZdoVars.StationKeepOutBoxSize, new Vector3(14f, 6f, 10f));
    zdo.Set(RailZdoVars.StationKeepOutBoxYawOffset, -30f);

    var profile = station.GetDockingProfile();
    Assert.That(profile.KeepOutBoxEnabled, Is.True);
    Assert.That(profile.KeepOutBoxOffset, Is.EqualTo(new Vector3(-4f, 0f, 2f)));
    Assert.That(profile.KeepOutBoxSize, Is.EqualTo(new Vector3(14f, 6f, 10f)));
    Assert.That(profile.KeepOutBoxYawOffset, Is.EqualTo(-30f));

    var worldPose = station.GetWorldKeepOutBoxPose();
    Assert.That(worldPose.Enabled, Is.True);
    Assert.That(worldPose.WorldCenter, Is.EqualTo(new Vector3(6f, 0f, 22f)));
    Assert.That(worldPose.Size, Is.EqualTo(new Vector3(14f, 6f, 10f)));
  }

  [Test]
  public void AutoDockUndock_MovesDirectlyToConfiguredExitPointAndYaw_EvenInsideSafeRadiusOrEditedWhileDocked()
  {
    var (station, zdo) = CreateStationWithZdo("station_exact_exit", Vector3.zero, new Vector3(0f, 0f, 8f));
    zdo.Set(RailZdoVars.StationAutoDockEnabled, true);
    zdo.Set(RailZdoVars.StationAutoDockRadius, 14f);
    zdo.Set(RailZdoVars.StationSafeDockRadius, 24f);
    station.ApplyEntryExitOffset(new Vector3(0f, 0f, 4f), persistToZdo: true);
    station.ApplyExitYawOffset(0f, persistToZdo: true);

    var rig = CreateVehicleRig("ExitBoat", 915, new Vector3(0f, 0f, 10f), Quaternion.identity);
    rig.Dock.WaterLevelProvider = _ => 0f;

    Assert.That(rig.Dock.BeginStationDock(station, -1, 0, out var reason), Is.True, reason.ToString());
    for (var i = 0; i < 120 && rig.Dock.CurrentPhase != StationDockPhase.Docked; i++)
    {
      rig.Dock.TickFixedUpdate(0.2f);
      _scope.RigidbodyModule!.SimulateStep();
    }
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.Docked));

    // Edit Exit Point AFTER docking to a lateral offset inside SafeDockRadius (distance ~14.1m < 24m)
    station.ApplyEntryExitOffset(new Vector3(-13.5f, 0f, 4f), persistToZdo: true);
    station.ApplyExitYawOffset(90f, persistToZdo: true);

    Assert.That(rig.Dock.BeginUndock(clearZdo: false, immediate: false, useGuidedExit: false), Is.True);
    Assert.That(rig.Dock.CurrentPhase, Is.EqualTo(StationDockPhase.ExitingDock));

    for (var i = 0; i < 200 && rig.Dock.CurrentPhase == StationDockPhase.ExitingDock; i++)
    {
      rig.Dock.TickFixedUpdate(0.2f);
      _scope.RigidbodyModule!.SimulateStep();
    }

    // Dock Point is (0, 0, 8) facing +Z (0° N); EntryExitOffset (-13.5, 0, 4) => exact world Exit Point (-13.5, 0, 12)
    Assert.That(rig.Body.position.x, Is.EqualTo(-13.5f).Within(0.15f));
    Assert.That(rig.Body.position.z, Is.EqualTo(12f).Within(0.15f));
    Assert.That(Quaternion.Angle(rig.Body.rotation, Quaternion.Euler(0f, 90f, 0f)), Is.LessThan(1f));
  }

  [Test]
  public void ManualDockDiscovery_Uses100mDefaultRange_ClampToDockDistance_ExitSafeZone_AndDetailedOutOfRangeStatus()
  {
    Assert.That(StationDockConstants.DefaultDockRangeMeters, Is.EqualTo(100f));
    Assert.That(StationDockConstants.MinDockRangeMeters, Is.EqualTo(5f));
    Assert.That(StationDockConstants.MaxDockRangeMeters, Is.EqualTo(200f));

    // Pure math: IsWithinStationManualDockRange
    var dockPos = new Vector3(0f, 0f, 8f);
    var exitPos = new Vector3(-26f, 0f, 8f);
    // Within 30m configured range of Dock Point
    Assert.That(
      DockingConfiguratorCore.IsWithinStationManualDockRange(
        new Vector3(0f, 0f, 36f), dockPos, exitPos, 30f, 14f, 10f, out var dist1, out var max1),
      Is.True);
    Assert.That(dist1, Is.EqualTo(28f).Within(0.01f));
    Assert.That(max1, Is.EqualTo(30f));

    // Beyond 30m of Dock Point (32m away) BUT inside Exit / Safe Radius (10m around exitPos at x=-26 => x=-32 is 6m from exitPos)
    Assert.That(
      DockingConfiguratorCore.IsWithinStationManualDockRange(
        new Vector3(-32f, 0f, 8f), dockPos, exitPos, 30f, 14f, 10f, out var dist2, out _),
      Is.True);
    Assert.That(dist2, Is.EqualTo(32f).Within(0.01f));

    // Beyond both Dock range and Exit Safe Radius
    Assert.That(
      DockingConfiguratorCore.IsWithinStationManualDockRange(
        new Vector3(0f, 0f, 44f), dockPos, exitPos, 30f, 14f, 10f, out var dist3, out var max3),
      Is.False);
    Assert.That(dist3, Is.EqualTo(36f).Within(0.01f));
    Assert.That(max3, Is.EqualTo(30f));

    // Large boat whose center is 36m from Dock Point, but whose Dock Clamp is 24m from Dock Point -> In Range everywhere!
    var (station, _) = CreateStationWithZdo("station_clamp_range", Vector3.zero, new Vector3(0f, 0f, 8f));
    station.ApplyAutoDockRadius(14f, persistToZdo: true);
    station.ApplySafeDockRadius(12f, persistToZdo: true);
    station.ApplyMaxDockDistance(30f, persistToZdo: true);
    station.ApplyEntryExitOffset(new Vector3(-14f, 0f, 0f), persistToZdo: true);

    var rig = CreateVehicleRig("LargeShip", 920, new Vector3(0f, 0f, 44f), Quaternion.identity);
    rig.Clamp.transform.position = new Vector3(0f, 0f, 32f); // 24m from Dock Point (0,0,8)

    var stationCandidates = VehicleDockController.BuildStationVehicleCandidates(station, DockingConfig.DockRangeMeters);
    var shipCand = stationCandidates.Find(c => c.VehiclePersistentId == 920);
    Assert.That(shipCand, Is.Not.Null);
    Assert.That(shipCand!.DistanceMeters, Is.EqualTo(24f).Within(0.1f));
    Assert.That(shipCand.IsInRange, Is.True);
    Assert.That(shipCand.StatusBadge, Is.EqualTo("In Range"));

    var dockCandidates = rig.Dock.BuildDockCandidates(DockingConfig.DockRangeMeters);
    var stCand = dockCandidates.Find(c => c.TargetId == "station_clamp_range");
    Assert.That(stCand, Is.Not.Null);
    Assert.That(stCand!.DistanceMeters, Is.EqualTo(24f).Within(0.1f));
    Assert.That(stCand.IsInRange, Is.True);

    Assert.That(rig.Dock.BeginStationDock(station, -1, 0, out var reason), Is.True, reason.ToString());
    rig.Dock.BeginUndock(clearZdo: false, immediate: true);

    // Move clamp to 36m from Dock Point (44 - 8 = 36 > station's 30m max) -> Out of Range with detailed distance & still visible in Network: Current (<100m)
    rig.Clamp.transform.position = new Vector3(0f, 0f, 44f);
    var outStationCands = VehicleDockController.BuildStationVehicleCandidates(station, DockingConfig.DockRangeMeters);
    var outShip = outStationCands.Find(c => c.VehiclePersistentId == 920);
    Assert.That(outShip, Is.Not.Null);
    Assert.That(outShip!.IsInRange, Is.False);
    Assert.That(outShip.StatusBadge, Is.EqualTo("Out of Range (36m / 30m — 6m closer)"));
    Assert.That(StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(outShip, currentScopeOnly: true), Is.True);

    var outDockCands = rig.Dock.BuildDockCandidates(DockingConfig.DockRangeMeters);
    var outSt = outDockCands.Find(c => c.TargetId == "station_clamp_range");
    Assert.That(outSt, Is.Not.Null);
    Assert.That(outSt!.IsInRange, Is.False);
    Assert.That(outSt.StatusBadge, Is.EqualTo("Out of Range (36m / 30m — 6m closer)"));
  }

  [Test]
  public void PerStationMaxDockDistance_OverridesGlobalConfigUpTo200m_AndPersistsInZdo()
  {
    // Core clamp, step, and parse validation
    Assert.That(DockingConfiguratorCore.ClampMaxDockDistanceMeters(float.NaN), Is.EqualTo(100f));
    Assert.That(DockingConfiguratorCore.ClampMaxDockDistanceMeters(float.PositiveInfinity), Is.EqualTo(100f));
    Assert.That(DockingConfiguratorCore.ClampMaxDockDistanceMeters(0f), Is.EqualTo(5f));
    Assert.That(DockingConfiguratorCore.ClampMaxDockDistanceMeters(-10f), Is.EqualTo(5f));
    Assert.That(DockingConfiguratorCore.ClampMaxDockDistanceMeters(2f), Is.EqualTo(5f));
    Assert.That(DockingConfiguratorCore.ClampMaxDockDistanceMeters(250f), Is.EqualTo(200f));
    Assert.That(DockingConfiguratorCore.StepMaxDockDistance(195f, 10f), Is.EqualTo(200f));
    Assert.That(DockingConfiguratorCore.StepMaxDockDistance(10f, -10f), Is.EqualTo(5f));
    Assert.That(DockingConfiguratorCore.StepMaxDockDistance(100f, float.NaN), Is.EqualTo(100f));

    Assert.That(DockingConfiguratorCore.TryParseMaxDockDistance("bad", out _, out var err), Is.False);
    Assert.That(err, Does.Contain("valid number"));
    Assert.That(DockingConfiguratorCore.TryParseMaxDockDistance("4", out _, out err), Is.False);
    Assert.That(err, Does.Contain("5m and 200m"));
    Assert.That(DockingConfiguratorCore.TryParseMaxDockDistance("201", out _, out err), Is.False);
    Assert.That(err, Does.Contain("5m and 200m"));
    Assert.That(DockingConfiguratorCore.TryParseMaxDockDistance("200", out var parsed, out err), Is.True);
    Assert.That(parsed, Is.EqualTo(200f));
    Assert.That(err, Is.Empty);

    // Lower global config to 20m to verify per-station override works independently
    DockingConfig.StationDockRangeMeters!.Value = 20f;

    var (longRangeStation, longZdo) = CreateStationWithZdo("station_long_range", Vector3.zero, new Vector3(0f, 0f, 8f));
    var (shortRangeStation, _) = CreateStationWithZdo("station_short_range", Vector3.zero, new Vector3(0f, 0f, 8f));

    // Before customization, station falls back to global config (20m)
    Assert.That(longRangeStation.MaxDockDistance, Is.EqualTo(20f));

    // Customize Station A to 180m (persisted to ZDO) and Station B to 40m
    longRangeStation.ApplyMaxDockDistance(180f, persistToZdo: true);
    shortRangeStation.ApplyMaxDockDistance(40f, persistToZdo: true);

    Assert.That(longZdo.GetFloat(RailZdoVars.StationMaxDockDistance, 0f), Is.EqualTo(180f));
    longRangeStation.SyncDockingProfileFromZdo();
    Assert.That(longRangeStation.MaxDockDistance, Is.EqualTo(180f));
    Assert.That(longRangeStation.GetDockingProfile().MaxDockDistanceMeters, Is.EqualTo(180f));

    // Place a ship 150m from the Dock Point (z = 158, dock at z = 8)
    var rig = CreateVehicleRig("FarShip", 925, new Vector3(0f, 0f, 158f), Quaternion.identity);
    rig.Clamp.transform.position = new Vector3(0f, 0f, 158f);

    var longCands = VehicleDockController.BuildStationVehicleCandidates(longRangeStation, DockingConfig.DockRangeMeters);
    var longShip = longCands.Find(c => c.VehiclePersistentId == 925);
    Assert.That(longShip, Is.Not.Null);
    Assert.That(longShip!.IsInRange, Is.True);
    Assert.That(longShip.EffectiveMaxRangeMeters, Is.EqualTo(180f));
    Assert.That(longShip.StatusBadge, Is.EqualTo("In Range"));

    var shortCands = VehicleDockController.BuildStationVehicleCandidates(shortRangeStation, DockingConfig.DockRangeMeters);
    var shortShip = shortCands.Find(c => c.VehiclePersistentId == 925);
    Assert.That(shortShip, Is.Not.Null);
    Assert.That(shortShip!.IsInRange, Is.False);
    Assert.That(shortShip.EffectiveMaxRangeMeters, Is.EqualTo(40f));
    Assert.That(shortShip.StatusBadge, Is.EqualTo("Out of Range (150m / 40m — 110m closer)"));

    // Vehicle-side candidate list also reflects each station's custom MaxDockDistance
    var dockCands = rig.Dock.BuildDockCandidates(DockingConfig.DockRangeMeters);
    var longStCand = dockCands.Find(c => c.TargetId == "station_long_range");
    var shortStCand = dockCands.Find(c => c.TargetId == "station_short_range");
    Assert.That(longStCand!.IsInRange, Is.True);
    Assert.That(shortStCand!.IsInRange, Is.False);

    // Docking succeeds at 180m station and is rejected at 40m station
    Assert.That(rig.Dock.BeginStationDock(shortRangeStation, -1, 0, out var shortFail), Is.False);
    Assert.That(shortFail, Is.EqualTo(StationDockFailureReason.OutOfRange));
    Assert.That(rig.Dock.BeginStationDock(longRangeStation, -1, 0, out var longReason), Is.True, longReason.ToString());
    rig.Dock.BeginUndock(clearZdo: false, immediate: true);

    // Clamping at 200m upper bound
    longRangeStation.ApplyMaxDockDistance(300f, persistToZdo: true);
    Assert.That(longRangeStation.MaxDockDistance, Is.EqualTo(200f));
    Assert.That(longZdo.GetFloat(RailZdoVars.StationMaxDockDistance, 0f), Is.EqualTo(200f));
  }
}
