using PowerSystem.Components;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using PowerSystem.SharedScripts;
using ZdoWatcher;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
[NonParallelizable]
public class PowerHookAndRailSyncIntegrationTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private static bool _fakeZdoValid = true;
  private static int _fakeZdoPrefab;
  private static int _registeredPowerCalls;
  private static long _fakeSessionId = 42L;
  private static readonly Dictionary<ZDOID, GameObject?> FakeInstances = new();
  private static readonly Dictionary<int, GameObject?> FakePrefabs = new();
  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneNamedPrefabsField =
    typeof(ZNetScene).GetField("m_namedPrefabs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoWatchInstanceField =
    typeof(ZdoWatchController).GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

  private object? _prevZNet;
  private object? _prevZNetScene;
  private object? _prevZdoWatch;
  private Material? _prevWireMaterial;
  private Func<Material?>? _prevWireMaterialProvider;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.power-hook-and-rail-sync.{Guid.NewGuid():N}");
    _fakeZdoValid = true;
    _fakeZdoPrefab = 0;
    _registeredPowerCalls = 0;
    FakeInstances.Clear();
    FakePrefabs.Clear();
    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevZdoWatch = ZdoWatchInstanceField.GetValue(null);
    _prevWireMaterial = PowerNetworkController.WireMaterial;
    _prevWireMaterialProvider = PowerNetworkController.WireMaterialProvider;
    PowerServiceRegistry.Reset();
    PowerConsumerHookRegistry.Reset();

    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)), nameof(Zdo_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPrefab)), nameof(Zdo_GetPrefab_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)), nameof(Zdo_GetPosition_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetOwner)), nameof(Zdo_GetOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID)), nameof(GetSessionId_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.SetReferencePosition)), nameof(SkipPrefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(ReturnFalse_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDOID) }), nameof(FindInstance_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.GetPrefab), new[] { typeof(int) }), nameof(GetPrefab_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), "CreateObject"), nameof(CreateObject_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID)), nameof(ReturnZero_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.HandleRegisterPersistentId)), nameof(SkipPrefix));
  }

  [TearDown]
  public void TearDown()
  {
    PowerServiceRegistry.Reset();
    PowerConsumerHookRegistry.Reset();
    PowerNetworkController.WireMaterialProvider = _prevWireMaterialProvider;
    PowerNetworkController.WireMaterial = _prevWireMaterial!;
    ZNetInstanceField.SetValue(null, _prevZNet);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoWatchInstanceField.SetValue(null, _prevZdoWatch);
    FakeInstances.Clear();
    FakePrefabs.Clear();
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PowerHookAndRailSyncIntegrationTests), prefixName));
  }

  private static bool SkipPrefix() => false;
  private static bool ReturnFalse_Prefix(ref bool __result) { __result = false; return false; }
  private static bool ReturnZero_Prefix(ref int __result) { __result = 0; return false; }
  private static bool Zdo_IsValid_Prefix(ref bool __result) { __result = _fakeZdoValid; return false; }
  private static bool Zdo_GetPrefab_Prefix(ref int __result) { __result = _fakeZdoPrefab; return false; }
  private static bool Zdo_GetPosition_Prefix(ref Vector3 __result) { __result = Vector3.zero; return false; }
  private static bool Zdo_GetOwner_Prefix(ref long __result) { __result = 0L; return false; }
  private static bool GetSessionId_Prefix(ref long __result) { __result = _fakeSessionId; return false; }
  private static bool FindInstance_Prefix(ZDOID __0, ref GameObject? __result)
  {
    FakeInstances.TryGetValue(__0, out __result);
    return false;
  }
  private static bool GetPrefab_Prefix(int __0, ref GameObject? __result)
  {
    FakePrefabs.TryGetValue(__0, out __result);
    return false;
  }
  private static bool CreateObject_Prefix(ZDO __0, ref GameObject? __result)
  {
    FakePrefabs.TryGetValue(_fakeZdoPrefab, out var prefab);
    FakeInstances[__0.m_uid] = prefab;
    __result = prefab;
    return false;
  }

  [Test]
  public void PowerNetworkService_RegisterZdoHooks_WiresRegisterPowerData()
  {
    PowerNetworkService.RegisterZdoHooks();
    Assert.That(PowerConsumerHookRegistry.RegisterPowerDataHandler, Is.Not.Null);

    // Non-ZDO input is ignored safely
    Assert.DoesNotThrow(() => PowerConsumerHookRegistry.RegisterPowerData("not-a-zdo"));

    // Valid ZDO with unregistered prefab is processed cleanly
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    _fakeZdoPrefab = 987654;
    Assert.DoesNotThrow(() => PowerConsumerHookRegistry.RegisterPowerData(zdo));

    PowerNetworkService.UnregisterZdoHooks();
    Assert.That(PowerConsumerHookRegistry.RegisterPowerDataHandler, Is.Null);
  }

  [Test]
  public void PowerNetworkController_WireMaterial_UsesProviderWhenNull()
  {
    var providerCalls = 0;
    var mat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    PowerNetworkController.WireMaterial = null!;
    PowerNetworkController.WireMaterialProvider = () =>
    {
      providerCalls++;
      return mat;
    };

    Assert.That(PowerNetworkController.WireMaterial, Is.SameAs(mat));
    Assert.That(PowerNetworkController.WireMaterial, Is.SameAs(mat));
    Assert.That(providerCalls, Is.EqualTo(1));

    PowerNetworkController.WireMaterial = null!;
    PowerNetworkController.WireMaterialProvider = null;
    Assert.That(PowerNetworkController.WireMaterial, Is.Null);
  }

  [Test]
  public void VehicleStationComponent_FindNearbyPowerNetworkId_UsesPowerServiceRegistry()
  {
    var go = new GameObject("Station");
    var station = go.AddComponent<VehicleStationComponent>();

    Assert.That(station.FindNearbyPowerNetworkId(), Is.Empty);

    var mockPower = Substitute.For<IPowerService>();
    mockPower.TryFindNearestNetwork(Arg.Any<Vector3>(), 60f, out Arg.Any<string>())
      .Returns(call =>
      {
        call[2] = "net_rail_1";
        return true;
      });
    PowerServiceRegistry.Register(mockPower);

    Assert.That(station.FindNearbyPowerNetworkId(), Is.EqualTo("net_rail_1"));
  }

  [Test]
  public void RailTrackedZdoSyncController_ServerTrackZdo_DelegatesPowerRegistrationToHookRegistry()
  {
    var go = new GameObject("RailSync");
    var ctrl = go.AddComponent<RailTrackedZdoSyncController>();
    ZdoWatchInstanceField.SetValue(null, (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController)));
    PowerConsumerHookRegistry.RegisterPowerDataHandler = _ => _registeredPowerCalls++;

    // Null / invalid / unrelated prefabs ignored
    ctrl.ServerTrackZdo(null);
    _fakeZdoValid = false;
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(10L, 1u);
    ctrl.ServerTrackZdo(zdo);

    _fakeZdoValid = true;
    _fakeZdoPrefab = 12345;
    ctrl.ServerTrackZdo(zdo);
    Assert.That(_registeredPowerCalls, Is.EqualTo(0));

    // PowerStorage prefab triggers RegisterPowerData hook
    _fakeZdoPrefab = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Storage_Eitr);
    ctrl.ServerTrackZdo(zdo);
    Assert.That(_registeredPowerCalls, Is.EqualTo(1));

    // Duplicate ZDO returns early without re-broadcast
    ctrl.ServerTrackZdo(zdo);
    Assert.That(_registeredPowerCalls, Is.EqualTo(2));
  }

#if DEBUG
  [Test]
  public void DEBUG_ServerForceSpawn_CoversMissingNullAndSpawnedPaths()
  {
    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    var scene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    var namedPrefabs = new Dictionary<int, GameObject>();
    ZNetSceneNamedPrefabsField.SetValue(scene, namedPrefabs);
    ZNetInstanceField.SetValue(null, znet);
    ZNetSceneInstanceField.SetValue(null, scene);

    var helper = new DEBUG_ServerForceSpawn();

    // 1. Missing prefab hash
    var z1 = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    z1.m_uid = new ZDOID(1L, 1u);
    _fakeZdoPrefab = 111;
    Drain(helper.ForceSpawnOnServerIfItDoesNotExist(new List<ZDO> { z1 }));

    // 2. Hash exists, GetPrefab returns null
    namedPrefabs[111] = new GameObject("Placeholder");
    FakePrefabs[111] = null;
    Drain(helper.ForceSpawnOnServerIfItDoesNotExist(new List<ZDO> { z1 }));

    // 3. Hash exists, valid prefab spawns and inspects components
    var spawnedGo = new GameObject("SpawnedPower");
    spawnedGo.SetActive(false);
    spawnedGo.AddComponent<PowerConduitPlateComponent>();
    spawnedGo.AddComponent<PowerStorageBridge>();
    FakePrefabs[111] = spawnedGo;
    Drain(helper.ForceSpawnOnServerIfItDoesNotExist(new List<ZDO> { z1 }));
    Assert.That(FakeInstances[z1.m_uid], Is.SameAs(spawnedGo));
  }

  private static void Drain(IEnumerator routine)
  {
    var steps = 0;
    while (steps++ < 20 && routine.MoveNext()) { }
  }
#endif
}
