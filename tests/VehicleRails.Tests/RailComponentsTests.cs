using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;
using VehicleRails.Services;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
[NonParallelizable]
public class RailComponentsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempCfgPath = string.Empty;

  private static bool _fakeIsServer = true;
  private static bool _fakeNvValid = true;
  private static bool _fakeNvOwner = true;
  private static bool _fakeZdoValid = true;
  private static bool _fakeZdoOwner = true;
  private static long _fakeSessionId = 7L;
  private static readonly Dictionary<string, string> ZdoStrings = new();
  private static readonly Dictionary<string, float> ZdoFloats = new();
  private static readonly Dictionary<string, Vector3> ZdoVec3s = new();
  private static readonly Dictionary<string, GameObject?> FakePrefabs = new();
  private static int _reqRegStationCalls;
  private static int _reqRemoveStationCalls;
  private static int _reqRegCarCalls;
  private static int _reqRegPoleCalls;
  private static int _reqRemovePoleCalls;
  private static int _reqControlCalls;
  private static int _reqAddFuelCalls;
  private static int _reqFullSyncCalls;
  private static int _reqFabSyncCalls;
  private static int _reqAllPersistentCalls;
  private static int _removedItems;

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNet).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoWatchInstanceField =
    typeof(ZdoWatchController).GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly PropertyInfo RailCtrlInstanceProp =
    typeof(RailNetworkController).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ItemDataDropPrefabField =
    typeof(ItemDrop.ItemData).GetField("m_dropPrefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ItemDataStackField =
    typeof(ItemDrop.ItemData).GetField("m_stack", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private object? _prevZNet;
  private object? _prevZNetScene;
  private object? _prevZdoWatch;
  private RailNetworkController? _prevController;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _activeInstance = this;
    RailServiceRegistry.Register(RailNetworkService.Instance);
    _harmony = new Harmony($"test.railcomponents.{Guid.NewGuid():N}");

    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_railcomp_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    RailConfig.DefaultRailSpeed ??= cfg.Bind("Rail", "DefaultRailSpeed", 12f);
    RailConfig.LocalWoodCapacity ??= cfg.Bind("Rail", "LocalWoodCapacity", 200f);
    RailConfig.OnboardEitrCapacity ??= cfg.Bind("Rail", "OnboardEitrCapacity", 500f);
    RailConfig.DefaultHeightOffset ??= cfg.Bind("Rail", "DefaultHeightOffset", 0f);
    RailConfig.DisableDamageCollidersByDefault ??= cfg.Bind("Rail", "DisableDamageCollidersByDefault", true);
    RailConfig.YawSmoothingSeconds ??= cfg.Bind("Rail", "YawSmoothingSeconds", 0.5f);
    RailConfig.VerticalAlignMode ??= cfg.Bind("Rail", "VerticalAlignMode", RailVerticalAlignMode.Bottom);

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevZdoWatch = ZdoWatchInstanceField.GetValue(null);
    _prevController = RailNetworkController.Instance;

    _fakeIsServer = true;
    _fakeNvValid = true;
    _fakeNvOwner = true;
    _fakeZdoValid = true;
    _fakeZdoOwner = true;
    ZdoStrings.Clear();
    ZdoFloats.Clear();
    ZdoVec3s.Clear();
    FakePrefabs.Clear();
    _reqRegStationCalls = 0;
    _reqRemoveStationCalls = 0;
    _reqRegCarCalls = 0;
    _reqRegPoleCalls = 0;
    _reqRemovePoleCalls = 0;
    _reqControlCalls = 0;
    _reqAddFuelCalls = 0;
    _reqFullSyncCalls = 0;
    _reqFabSyncCalls = 0;
    _reqAllPersistentCalls = 0;
    _removedItems = 0;

    VehicleStationComponent.ActiveById.Clear();
    RailPylonTowerComponent.ActivePoles.Clear();
    PowerServiceRegistry.Reset();

    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    var scene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    var zw = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
    ZNetInstanceField.SetValue(null, znet);
    ZNetSceneInstanceField.SetValue(null, scene);
    ZdoWatchInstanceField.SetValue(null, zw);

    var ctrlGo = new GameObject("RailNetCtrl");
    ctrlGo.SetActive(false);
    var ctrl = ctrlGo.AddComponent<RailNetworkController>();
    RailCtrlInstanceProp.SetValue(null, ctrl);

    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(IsServer_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID)), nameof(SessionId_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.GetPrefab), new[] { typeof(string) }), nameof(GetPrefab_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(NvValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(NvOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)), nameof(ZdoValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)), nameof(ZdoOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }), nameof(ZdoGetString_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(string) }), nameof(ZdoSetString_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }), nameof(ZdoGetFloat_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(string), typeof(Vector3) }), nameof(ZdoGetVec3_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID)), nameof(ReturnZero));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.RequestAllPersistentZdosFromServer)), nameof(ReqAllPersistent_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailZdoMigration), nameof(RailZdoMigration.MigrateIfNeeded)), nameof(Skip));
    var fabService = NSubstitute.Substitute.For<Zolantris.ModUtils.Interfaces.IFabricationService>();
    fabService.When(f => f.OnVehicleStationStarted(NSubstitute.Arg.Any<Component>(), NSubstitute.Arg.Any<string>(), false))
      .Do(_ => _reqFabSyncCalls++);
    Zolantris.ModUtils.Interfaces.FabricationServiceRegistry.Register(fabService);
    PatchPrefix(AccessTools.Method(typeof(RailNetworkController), nameof(RailNetworkController.EnsureInstance)), nameof(EnsureCtrl_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailNetworkController), nameof(RailNetworkController.RegisterStationZdo)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(RailNetworkController), nameof(RailNetworkController.RegisterCarZdo)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestRegisterStation)), nameof(ReqRegStation_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestRemoveStation)), nameof(ReqRemoveStation_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestRegisterCar)), nameof(ReqRegCar_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestRegisterPylonTower)), nameof(ReqRegPole_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestRemovePylonTower)), nameof(ReqRemovePole_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestControl)), nameof(ReqControl_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestAddWoodFuel)), nameof(ReqAddFuel_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestFullSync)), nameof(ReqFullSync_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.BroadcastSnapshot)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(RailNameCatalog), nameof(RailNameCatalog.PickUniqueDockStationName)), nameof(PickStationName_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailNameCatalog), nameof(RailNameCatalog.PickUniqueVehicleName)), nameof(PickVehicleName_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Humanoid), nameof(Humanoid.GetInventory)), nameof(GetInventory_Prefix));
    PatchPrefix(AccessTools.Method(typeof(Inventory), nameof(Inventory.RemoveItem), new[] { typeof(ItemDrop.ItemData), typeof(int) }), nameof(RemoveItem_Prefix));
    PatchPrefix(AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Instantiate), new[] { typeof(UnityEngine.Object), typeof(Vector3), typeof(Quaternion) }), nameof(Instantiate_Prefix));
  }

  [TearDown]
  public void TearDown()
  {
    VehicleStationComponent.ActiveById.Clear();
    RailPylonTowerComponent.ActivePoles.Clear();
    PowerServiceRegistry.Reset();
    RailServiceRegistry.Reset();
    Zolantris.ModUtils.Interfaces.FabricationServiceRegistry.Reset();
    RailCtrlInstanceProp.SetValue(null, _prevController);
    ZNetInstanceField.SetValue(null, _prevZNet);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoWatchInstanceField.SetValue(null, _prevZdoWatch);
    _harmony.UnpatchAll(_harmony.Id);
    _activeInstance = null;
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      File.Delete(_tempCfgPath);
    }
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(RailComponentsTests), prefixName));
  }

  private static bool Skip() => false;
  private static bool ReturnZero(ref int __result) { __result = 0; return false; }
  private static bool IsServer_Prefix(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool SessionId_Prefix(ref long __result) { __result = _fakeSessionId; return false; }
  private static bool NvValid_Prefix(ref bool __result) { __result = _fakeNvValid; return false; }
  private static bool NvOwner_Prefix(ref bool __result) { __result = _fakeNvOwner; return false; }
  private static bool ZdoValid_Prefix(ref bool __result) { __result = _fakeZdoValid; return false; }
  private static bool ZdoOwner_Prefix(ref bool __result) { __result = _fakeZdoOwner; return false; }
  private static bool GetPrefab_Prefix(string __0, ref GameObject? __result) { FakePrefabs.TryGetValue(__0, out __result); return false; }
  private static bool ZdoGetString_Prefix(string __0, string __1, ref string __result) { __result = ZdoStrings.TryGetValue(__0, out var v) ? v : __1; return false; }
  private static bool ZdoSetString_Prefix(string __0, string __1) { ZdoStrings[__0] = __1; return false; }
  private static bool ZdoGetFloat_Prefix(string __0, float __1, ref float __result) { __result = ZdoFloats.TryGetValue(__0, out var v) ? v : __1; return false; }
  private static bool ZdoGetVec3_Prefix(string __0, Vector3 __1, ref Vector3 __result) { __result = ZdoVec3s.TryGetValue(__0, out var v) ? v : __1; return false; }
  private static bool EnsureCtrl_Prefix(ref RailNetworkController? __result) { __result = RailNetworkController.Instance; return false; }
  private static bool ReqAllPersistent_Prefix() { _reqAllPersistentCalls++; return false; }
  private static bool ReqFabSync_Prefix() { _reqFabSyncCalls++; return false; }
  private static bool ReqRegStation_Prefix() { _reqRegStationCalls++; return false; }
  private static bool ReqRemoveStation_Prefix() { _reqRemoveStationCalls++; return false; }
  private static bool ReqRegCar_Prefix() { _reqRegCarCalls++; return false; }
  private static bool ReqRegPole_Prefix() { _reqRegPoleCalls++; return false; }
  private static bool ReqRemovePole_Prefix() { _reqRemovePoleCalls++; return false; }
  private static bool ReqControl_Prefix() { _reqControlCalls++; return false; }
  private static bool ReqAddFuel_Prefix() { _reqAddFuelCalls++; return false; }
  private static bool ReqFullSync_Prefix() { _reqFullSyncCalls++; return false; }
  private static bool PickStationName_Prefix(ref string __result) { __result = "Auto Station"; return false; }
  private static bool PickVehicleName_Prefix(ref string __result) { __result = "Auto Car"; return false; }
  private static bool GetInventory_Prefix(ref Inventory __result)
  {
    __result = (Inventory)RuntimeHelpers.GetUninitializedObject(typeof(Inventory));
    return false;
  }
  private static bool RemoveItem_Prefix(int __1, ref bool __result) { _removedItems += __1; __result = true; return false; }
  private static RailComponentsTests? _activeInstance;
  private static bool Instantiate_Prefix(UnityEngine.Object __0, Vector3 __1, Quaternion __2, ref UnityEngine.Object? __result)
  {
    var clone = new GameObject("SpawnedRailCar");
    clone.transform.position = __1;
    clone.transform.rotation = __2;
    _activeInstance?.AttachNetView(clone, 33, 44);
    __result = clone;
    return false;
  }

  private (ZNetView nv, ZDO zdo) AttachNetView(GameObject go, ulong userId = 10, uint id = 20)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID((long)userId, id);
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(go, nv);
    return (nv, zdo);
  }

  [Test]
  public void RailUIEvents_InvokesSubscribersAndHandlesNull()
  {
    Assert.DoesNotThrow(() =>
    {
      RailUIEvents.RequestOpenStation("s1");
      RailUIEvents.RequestOpenCar("c1");
      RailUIEvents.RequestOpenPole("p1");
    });

    string? s = null, c = null, p = null;
    Action<string> sh = v => s = v;
    Action<string> ch = v => c = v;
    Action<string> ph = v => p = v;
    RailUIEvents.OpenStationRequested += sh;
    RailUIEvents.OpenCarRequested += ch;
    RailUIEvents.OpenPoleRequested += ph;
    try
    {
      RailUIEvents.RequestOpenStation("s2");
      RailUIEvents.RequestOpenCar("c2");
      RailUIEvents.RequestOpenPole("p2");
      Assert.That(s, Is.EqualTo("s2"));
      Assert.That(c, Is.EqualTo("c2"));
      Assert.That(p, Is.EqualTo("p2"));
    }
    finally
    {
      RailUIEvents.OpenStationRequested -= sh;
      RailUIEvents.OpenCarRequested -= ch;
      RailUIEvents.OpenPoleRequested -= ph;
    }
  }

  [Test]
  public void VehicleStationComponent_LifecycleNameSpawnInteractAndDestroy()
  {
    var go = new GameObject("Station");
    var switchGo = new GameObject("Switch");
    switchGo.transform.SetParent(go.transform, false);
    switchGo.AddComponent<EmbeddedMechanismSwitch>();
    var wnt = (WearNTear)RuntimeHelpers.GetUninitializedObject(typeof(WearNTear));
    _unity.Registry.RegisterComponent(go, wnt);
    AttachNetView(go, 11, 22);

    // Server start generates stationId and name
    _fakeIsServer = true;
    var station = go.AddComponent<VehicleStationComponent>();
    typeof(VehicleStationComponent).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(station, null);
    Assert.That(station.StationId, Is.Not.Empty);
    Assert.That(station.StationName, Is.Not.Empty);
    Assert.That(station.PylonForwarder, Is.Null);
    Assert.That(VehicleStationComponent.ActiveById.ContainsKey(station.StationId), Is.True);

    // ApplyStationName blank ignored, non-blank persists and sets owner
    station.ApplyStationName("   ");
    _fakeZdoOwner = false;
    station.ApplyStationName("  Central Hub  ");
    Assert.That(station.StationName, Is.EqualTo("Central Hub"));
    Assert.That(ZdoStrings[RailZdoVars.RailStationName], Is.EqualTo("Central Hub"));

    // PowerService lookup
    var mockPower = Substitute.For<IPowerService>();
    mockPower.TryFindNearestNetwork(Arg.Any<Vector3>(), 60f, out Arg.Any<string>())
      .Returns(call => { call[2] = "net_s"; return true; });
    PowerServiceRegistry.Register(mockPower);
    Assert.That(station.BuildStationDataFromScene().PowerNetworkId, Is.EqualTo("net_s"));

    // Interactions & hover text
    Assert.That(station.OnSwitchUseItem(null!, null!), Is.False);
    Assert.That(station.OnSwitchInteract(null!, hold: true, alt: false), Is.False);
    _fakeIsServer = false;
    string? openedStation = null;
    Action<string> onOpen = id => openedStation = id;
    RailUIEvents.OpenStationRequested += onOpen;
    try
    {
      Assert.That(station.OnSwitchInteract(null!, hold: false, alt: false), Is.True);
      Assert.That(openedStation, Is.EqualTo(station.StationId));
      Assert.That(_reqAllPersistentCalls, Is.EqualTo(1));
      Assert.That(_reqFullSyncCalls, Is.EqualTo(1));
    }
    finally
    {
      RailUIEvents.OpenStationRequested -= onOpen;
    }

    Assert.That(station.GetSwitchHoverName(), Is.EqualTo("Central Hub"));
    Assert.That(station.GetSwitchHoverText(), Does.Contain("Auto Station"));

    // SpawnRailPlatformAtDock: missing prefab -> null
    Assert.That(station.SpawnRailPlatformAtDock(), Is.Null);

    // Valid spawn on server + existing car triggers stack offset
    var railPrefab = new GameObject("RailCarPrefab");
    AttachNetView(railPrefab, 33, 44);
    FakePrefabs[PrefabNames.RailVehicle] = railPrefab;
    RailNetworkController.Instance!.Simulation.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "existing",
      Name = "CarOne",
      CurrentStationId = station.StationId,
      Status = RailCarStatus.Docked
    });
    _fakeIsServer = true;
    var spawned = station.SpawnRailPlatformAtDock();
    Assert.That(spawned, Is.Not.Null);

    // Client spawn with persisted vehicle name
    _fakeIsServer = false;
    ZdoStrings[VehicleCustomConfig.Key_VehicleName] = "Express";
    var spawned2 = station.SpawnRailPlatformAtDock();
    Assert.That(spawned2, Is.Not.Null);
    Assert.That(_reqRegCarCalls, Is.EqualTo(1));

    // Client destroy callback
    wnt.m_onDestroyed?.Invoke();
    Assert.That(_reqRemoveStationCalls, Is.EqualTo(1));
    // Server destroy callback
    _fakeIsServer = true;
    wnt.m_onDestroyed?.Invoke();

    // Client start branch with existing stationId + persisted name
    var go2 = new GameObject("Station2");
    ZdoStrings[RailZdoVars.RailStationId] = "st_custom";
    ZdoStrings[RailZdoVars.RailStationName] = "West Dock";
    AttachNetView(go2, 12, 23);
    _fakeIsServer = false;
    var st2 = go2.AddComponent<VehicleStationComponent>();
    typeof(VehicleStationComponent).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(st2, null);
    Assert.That(st2.StationId, Is.EqualTo("st_custom"));
    Assert.That(st2.StationName, Is.EqualTo("West Dock"));
    Assert.That(_reqFabSyncCalls, Is.EqualTo(1));
    Assert.That(_reqRegStationCalls, Is.EqualTo(1));

    // OnDestroy cleans ActiveById
    UnityEngine.Object.DestroyImmediate(go);
  }

  [Test]
  public void RailPylonTowerComponent_LifecyclePersistInteractAndHover()
  {
    var go = new GameObject("Pole");
    var wnt = (WearNTear)RuntimeHelpers.GetUninitializedObject(typeof(WearNTear));
    _unity.Registry.RegisterComponent(go, wnt);
    AttachNetView(go, 5, 6);

    _fakeIsServer = true;
    var pole = go.AddComponent<RailPylonTowerComponent>();
    typeof(RailPylonTowerComponent).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(pole, null);
    Assert.That(pole.PoleId, Is.Not.Empty);
    Assert.That(RailPylonTowerComponent.ActivePoles, Contains.Item(pole));

    // Re-running EnsureRegistered skips duplicate
    pole.EnsureRegistered();

    _fakeZdoOwner = false;
    pole.SaveAssignedLineIdToZdo("line_1");
    Assert.That(ZdoStrings[RailZdoVars.RailPoleLineId], Is.EqualTo("line_1"));

    Assert.That(pole.UseItem(null!, null!), Is.False);
    Assert.That(pole.GetHoverName(), Is.EqualTo("Rail Pylon Tower"));
    Assert.That(pole.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(pole.GetHoverText(), Does.Contain("Rail Pylon Tower"));
    Assert.That(pole.Interact(null!, hold: true, alt: false), Is.False);

    string? openedPole = null;
    Action<string> onOpen = id => openedPole = id;
    RailUIEvents.OpenPoleRequested += onOpen;
    try
    {
      Assert.That(pole.Interact(null!, hold: false, alt: false), Is.True);
      Assert.That(openedPole, Is.EqualTo(pole.PoleId));
    }
    finally
    {
      RailUIEvents.OpenPoleRequested -= onOpen;
    }

    // Client destroy & server destroy
    _fakeIsServer = false;
    wnt.m_onDestroyed?.Invoke();
    Assert.That(_reqRemovePoleCalls, Is.EqualTo(1));
    _fakeIsServer = true;
    wnt.m_onDestroyed?.Invoke();

    // Client registration path
    var go2 = new GameObject("Pole2");
    ZdoStrings[RailZdoVars.RailPoleId] = "pole_custom";
    AttachNetView(go2, 7, 8);
    _fakeIsServer = false;
    var pole2 = go2.AddComponent<RailPylonTowerComponent>();
    typeof(RailPylonTowerComponent).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(pole2, null);
    Assert.That(pole2.PoleId, Is.EqualTo("pole_custom"));
    Assert.That(_reqRegPoleCalls, Is.EqualTo(1));

    // Trigger OnDisable
    go.SetActive(false);
    Assert.That(RailPylonTowerComponent.ActivePoles, Does.Not.Contain(pole));
  }

  [Test]
  public void RailControllerComponent_InteractAltRefuelAndHover()
  {
    var carGo = new GameObject("CarRoot");
    var driver = carGo.AddComponent<RailCarMovementDriver>();
    var consoleGo = new GameObject("Console");
    var switchGo = new GameObject("Switch");
    switchGo.transform.SetParent(consoleGo.transform, false);
    switchGo.AddComponent<EmbeddedMechanismSwitch>();
    var ctrl = consoleGo.AddComponent<RailControllerComponent>();

    // Unlinked console
    Assert.That(ctrl.GetSwitchHoverName(), Is.EqualTo("Rail Controller"));
    Assert.That(ctrl.GetSwitchHoverText(), Does.Contain("Not linked"));
    Assert.That(ctrl.OnSwitchInteract(null!, hold: true, alt: false), Is.False);
    Assert.That(ctrl.OnSwitchInteract(null!, hold: false, alt: false), Is.False);
    Assert.That(ctrl.OnSwitchUseItem(null!, null!), Is.False);

    // Link via parent driver
    consoleGo.transform.SetParent(carGo.transform, false);
    driver.InitializeCarId("car_1");
    RailNetworkController.Instance!.Simulation.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car_1",
      Status = RailCarStatus.Moving,
      LocalWoodFuel = 10f,
      LocalWoodCapacity = 200f,
      OnboardEitr = 50f,
      OnboardEitrCapacity = 500f
    });

    Assert.That(ctrl.GetSwitchHoverText(), Does.Contain("Moving"));
    Assert.That(ctrl.OnSwitchInteract(null!, hold: false, alt: true), Is.True);
    Assert.That(_reqControlCalls, Is.EqualTo(1));

    string? openedCar = null;
    Action<string> onOpen = id => openedCar = id;
    RailUIEvents.OpenCarRequested += onOpen;
    try
    {
      Assert.That(ctrl.OnSwitchInteract(null!, hold: false, alt: false), Is.True);
      Assert.That(openedCar, Is.EqualTo("car_1"));
    }
    finally
    {
      RailUIEvents.OpenCarRequested -= onOpen;
    }

    // Refuel with invalid & valid wood item
    var user = (Humanoid)RuntimeHelpers.GetUninitializedObject(typeof(Humanoid));
    var badItem = (ItemDrop.ItemData)RuntimeHelpers.GetUninitializedObject(typeof(ItemDrop.ItemData));
    ItemDataDropPrefabField.SetValue(badItem, new GameObject("Stone"));
    ItemDataStackField.SetValue(badItem, 3);
    Assert.That(ctrl.OnSwitchUseItem(user, badItem), Is.False);

    var woodItem = (ItemDrop.ItemData)RuntimeHelpers.GetUninitializedObject(typeof(ItemDrop.ItemData));
    ItemDataDropPrefabField.SetValue(woodItem, new GameObject("Wood"));
    ItemDataStackField.SetValue(woodItem, 8);
    Assert.That(ctrl.OnSwitchUseItem(user, woodItem), Is.True);
    Assert.That(_removedItems, Is.EqualTo(5));
    Assert.That(_reqAddFuelCalls, Is.EqualTo(1));
  }
}
