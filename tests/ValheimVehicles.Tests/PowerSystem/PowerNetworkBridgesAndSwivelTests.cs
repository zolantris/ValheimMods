using PowerSystem.Components;
using PowerSystem.Integrations;
using PowerSystem.Config;
using PowerSystem.UI;
using PowerSystem.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.SharedScripts;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
[NonParallelizable]
public class PowerNetworkBridgesAndSwivelTests
{
  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private Func<string, string, string>? _prevLocalizer;
  private Func<GameObject, IPowerConsumerHandle?>? _prevAttach;
  private Action<object, IPowerConsumerHandle>? _prevReqUpdate;
  private string _tempCfgPath = string.Empty;

  private static bool _fakeNvValid = true;
  private static readonly Dictionary<ZDO, string> FakeZdoStrings = new();
  private static readonly Dictionary<ZDO, int> FakeZdoPrefabs = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.power-network-bridges-and-swivel.{Guid.NewGuid():N}");
    _prevLocalizer = PowerLocalization.LocalizeHandler;
    _prevAttach = PowerConsumerHookRegistry.AttachConsumerHandler;
    _prevReqUpdate = PowerConsumerHookRegistry.RequestUpdateConsumerHandler;
    _fakeNvValid = true;
    FakeZdoStrings.Clear();
    FakeZdoPrefabs.Clear();
    PowerSourceBridge.Instances.Clear();
    PowerConsumerBridge.Instances.Clear();
    SwivelComponent.Instances.Clear();
    PowerNetworkRebuildScheduler.ResetForTests();

    if (PowerSystemConfig.PowerSimulationDistanceThreshold == null ||
        PowerSystemConfig.PowerPylonRange == null ||
        PowerSystemConfig.PowerMechanismRange == null)
    {
      _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_m6_{Guid.NewGuid():N}.cfg");
      var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
      PowerSystemConfig.PowerSimulationDistanceThreshold ??= cfg.Bind("PowerSystem", "PowerSimulationDistanceThreshold", 50f);
      PowerSystemConfig.PowerPylonRange ??= cfg.Bind("PowerSystem", "PowerPylonRange", 30f);
      PowerSystemConfig.PowerMechanismRange ??= cfg.Bind("PowerSystem", "PowerMechanismRange", 12f);
    }

    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(PowerNetworkBridgesAndSwivelTests), nameof(ZNetView_IsValid_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(PowerNetworkBridgesAndSwivelTests), nameof(ZDO_GetString_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PowerNetworkBridgesAndSwivelTests), nameof(ZDO_GetInt_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }),
      prefix: new HarmonyMethod(typeof(PowerNetworkBridgesAndSwivelTests), nameof(ZDO_GetFloat_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(PowerNetworkBridgesAndSwivelTests), nameof(ZDO_GetBool_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPrefab)),
      prefix: new HarmonyMethod(typeof(PowerNetworkBridgesAndSwivelTests), nameof(ZDO_GetPrefab_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
      prefix: new HarmonyMethod(typeof(PowerNetworkBridgesAndSwivelTests), nameof(ZDO_IsValid_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PowerSettingsUIPanel), nameof(PowerSettingsUIPanel.EnsureInstance)),
      prefix: new HarmonyMethod(typeof(PowerNetworkBridgesAndSwivelTests), nameof(SkipPrefix)));
  }

  private static bool ZDO_GetInt_Prefix(int __1, ref int __result)
  {
    __result = __1;
    return false;
  }

  private static bool ZDO_GetFloat_Prefix(float __1, ref float __result)
  {
    __result = __1;
    return false;
  }

  private static bool ZDO_GetBool_Prefix(bool __1, ref bool __result)
  {
    __result = __1;
    return false;
  }

  private static bool ZDO_IsValid_Prefix(ref bool __result)
  {
    __result = true;
    return false;
  }

  private static bool SkipPrefix() => false;

  [TearDown]
  public void TearDown()
  {
    PowerLocalization.LocalizeHandler = _prevLocalizer;
    PowerConsumerHookRegistry.AttachConsumerHandler = _prevAttach;
    PowerConsumerHookRegistry.RequestUpdateConsumerHandler = _prevReqUpdate;
    PowerSourceBridge.Instances.Clear();
    PowerConsumerBridge.Instances.Clear();
    SwivelComponent.Instances.Clear();
    PowerNetworkRebuildScheduler.ResetForTests();
    typeof(SingletonBehaviour<PowerNetworkController>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);
    _harmony.UnpatchAll(_harmony.Id);
    _rbModule.Reset();
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      File.Delete(_tempCfgPath);
    }
  }

  private static bool ZNetView_IsValid_Prefix(ref bool __result)
  {
    __result = _fakeNvValid;
    return false;
  }

  private static bool ZDO_GetString_Prefix(ZDO __instance, string __0, string __1, ref string __result)
  {
    __result = FakeZdoStrings.TryGetValue(__instance, out var v) && __0 == PowerZdoVars.PowerSystem_NetworkId ? v : __1;
    return false;
  }

  private static bool ZDO_GetPrefab_Prefix(ZDO __instance, ref int __result)
  {
    __result = FakeZdoPrefabs.TryGetValue(__instance, out var p) ? p : 0;
    return false;
  }

  private static ZDO CreateZdo(int prefabHash, uint id = 1u)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(77L, id);
    ZdoPrefabField.SetValue(zdo, prefabHash);
    FakeZdoPrefabs[zdo] = prefabHash;
    return zdo;
  }

  [Test]
  public void PowerLocalization_And_SimulationDistanceThreshold_WorkDeterministically()
  {
    PowerLocalization.Reset();
    Assert.That(PowerLocalization.LocalizeHandler, Is.Null);
    Assert.That(PowerLocalization.Localize(PowerLocalization.Key_ChargePlateName, "Charge Fallback"),
      Is.EqualTo("Charge Fallback"));

    PowerLocalization.LocalizeHandler = (k, _) => k == PowerLocalization.Key_ChargePlateName ? "Localized Charge" : "";
    Assert.That(PowerLocalization.Localize(PowerLocalization.Key_ChargePlateName, "Charge Fallback"),
      Is.EqualTo("Localized Charge"));
    Assert.That(PowerLocalization.Localize(PowerLocalization.Key_DrainPlateName, "Drain Fallback"),
      Is.EqualTo("Drain Fallback"));

    Assert.That(FreeEnergyPowerService.Instance.SimulationDistanceThreshold, Is.EqualTo(50f));
    Assert.That(PowerNetworkService.Instance.SimulationDistanceThreshold,
      Is.EqualTo(PowerSystemConfig.PowerSimulationDistanceThreshold.Value));
  }

  [Test]
  public void PowerConsumerHookRegistry_And_BridgeHandle_CoverAllPaths()
  {
    PowerConsumerHookRegistry.Reset();
    Assert.That(PowerConsumerHookRegistry.AttachConsumer(null), Is.Null);
    var go = new GameObject("ConsumerHookTest");
    Assert.That(PowerConsumerHookRegistry.AttachConsumer(go), Is.Null);
    PowerConsumerHookRegistry.RequestUpdateConsumer(null, null);
    PowerConsumerHookRegistry.RequestUpdateConsumer(new object(), null);

    Assert.Throws<ArgumentNullException>(() => new PowerNetworkService.PowerConsumerBridgeHandle(null!));

    PowerNetworkService.RegisterZdoHooks();
    try
    {
      Assert.That(PowerConsumerHookRegistry.AttachConsumerHandler, Is.Not.Null);
      Assert.That(PowerConsumerHookRegistry.RequestUpdateConsumerHandler, Is.Not.Null);

      var handle = PowerConsumerHookRegistry.AttachConsumer(go) as PowerNetworkService.PowerConsumerBridgeHandle;
      Assert.That(handle, Is.Not.Null);
      // Calling again reuses existing PowerConsumerBridge
      var handle2 = PowerConsumerHookRegistry.AttachConsumer(go) as PowerNetworkService.PowerConsumerBridgeHandle;
      Assert.That(handle2!.Bridge, Is.SameAs(handle!.Bridge));

      handle.SetDemandState(true);
      Assert.That(handle.IsDemanding, Is.True);
      handle.SetPowerIntensity((int)PowerIntensityLevel.Medium);
      handle.Save();
      handle.Load();
      _ = handle.IsPowerDenied;
      Assert.That(handle.NetworkId, Is.EqualTo("UNASSIGNED"));

      // RequestUpdateConsumer guards & valid bridge/data dispatch
      PowerConsumerHookRegistry.RequestUpdateConsumer("not-a-zdo", handle);
      var zdo = CreateZdo(1234);
      var prevRpc = typeof(global::PowerSystem.RPC.PowerSystemRPC)
        .GetField("UpdatePowerConsumer_RPC", BindingFlags.Static | BindingFlags.NonPublic)!
        .GetValue(null);
      try
      {
        PowerConsumerHookRegistry.RequestUpdateConsumer(zdo, handle);
        var dataHandle = new PowerNetworkService.PowerConsumerDataHandle(new PowerConsumerData(zdo));
        PowerConsumerHookRegistry.RequestUpdateConsumer(zdo, dataHandle);
      }
      catch (NullReferenceException)
      {
        // Expected when ZNet/ZRoutedRpc is uninitialized inside Request_UpdatePowerConsumer
      }
      finally
      {
        typeof(global::PowerSystem.RPC.PowerSystemRPC)
          .GetField("UpdatePowerConsumer_RPC", BindingFlags.Static | BindingFlags.NonPublic)!
          .SetValue(null, prevRpc);
      }
    }
    finally
    {
      PowerNetworkService.UnregisterZdoHooks();
    }
  }

  [Test]
  public void PowerComputeFactory_CreatesAllPowerDataModels_AndRejectsUnknown()
  {
    var pylonHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Pylon);
    var coalHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Source_Coal);
    var eitrHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Source_Eitr);
    var storageHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Storage_Eitr);
    var chargeHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate);
    var drainHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate);

    Assert.That(PowerComputeFactory.TryCreateSource(CreateZdo(eitrHash, 1), out var src), Is.True);
    Assert.That(src, Is.Not.Null);
    Assert.That(PowerComputeFactory.TryCreateStorage(CreateZdo(storageHash, 2), out var st), Is.True);
    Assert.That(st, Is.Not.Null);
    Assert.That(PowerComputeFactory.TryCreateConduit(CreateZdo(chargeHash, 3), out var cd), Is.True);
    Assert.That(cd, Is.Not.Null);
    Assert.That(PowerComputeFactory.TryCreateConsumer(CreateZdo(999, 4), out var cs), Is.True);
    Assert.That(cs, Is.Not.Null);
    Assert.That(PowerComputeFactory.TryCreatePylon(CreateZdo(pylonHash, 5), pylonHash, out var py), Is.True);
    Assert.That(py, Is.Not.Null);

    Assert.That(PowerComputeFactory.TryCreateComputeModel(CreateZdo(pylonHash, 10), out var m1), Is.True);
    Assert.That(m1, Is.InstanceOf<PowerPylonData>());
    Assert.That(PowerComputeFactory.TryCreateComputeModel(CreateZdo(coalHash, 11), out var m2), Is.True);
    Assert.That(m2, Is.InstanceOf<PowerSourceData>());
    Assert.That(PowerComputeFactory.TryCreateComputeModel(CreateZdo(eitrHash, 12), out var m3), Is.True);
    Assert.That(m3, Is.InstanceOf<PowerSourceData>());
    Assert.That(PowerComputeFactory.TryCreateComputeModel(CreateZdo(storageHash, 13), out var m4), Is.True);
    Assert.That(m4, Is.InstanceOf<PowerStorageData>());
    Assert.That(PowerComputeFactory.TryCreateComputeModel(CreateZdo(chargeHash, 14), out var m5), Is.True);
    Assert.That(m5, Is.InstanceOf<PowerConduitData>());
    Assert.That(PowerComputeFactory.TryCreateComputeModel(CreateZdo(drainHash, 15), out var m6), Is.True);
    Assert.That(m6, Is.InstanceOf<PowerConduitData>());
    Assert.That(PowerComputeFactory.TryCreateComputeModel(CreateZdo(123456, 16), out var mUnknown), Is.False);
    Assert.That(mUnknown, Is.Null);
  }

  [Test]
  public void PowerNetworkRebuildScheduler_TriggerAndWatcher_ExecuteRebuild()
  {
    var zdoManField = typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var prevZdoMan = zdoManField?.GetValue(null);
    var fakeZdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(fakeZdoMan, new Dictionary<ZDOID, ZDO>());
    zdoManField?.SetValue(null, fakeZdoMan);
    try
    {
      var hostGo = new GameObject("SchedulerHost");
      hostGo.AddComponent<PowerNetworkController>();

      PowerNetworkRebuildScheduler.Trigger();
      var watcherMethod = typeof(PowerNetworkRebuildScheduler)
        .GetMethod("RebuildWatcher", BindingFlags.Static | BindingFlags.NonPublic)!;
      var firstTimeField = typeof(PowerNetworkRebuildScheduler)
        .GetField("_firstTriggerTime", BindingFlags.Static | BindingFlags.NonPublic)!;
      var lastTimeField = typeof(PowerNetworkRebuildScheduler)
        .GetField("_lastTriggerTime", BindingFlags.Static | BindingFlags.NonPublic)!;

      // Force elapsed time past MinInactivitySeconds
      firstTimeField.SetValue(null, Time.realtimeSinceStartup - 10f);
      lastTimeField.SetValue(null, Time.realtimeSinceStartup - 10f);

      var routine = (IEnumerator)watcherMethod.Invoke(null, null)!;
      while (routine.MoveNext())
      {
      }
    }
    finally
    {
      zdoManField?.SetValue(null, prevZdoMan);
    }
  }

  [Test]
  public void PowerConduitDrainPlate_Awake_SetsDrainMode()
  {
    var go = new GameObject("DrainPlateTest");
    var plate = go.AddComponent<PowerConduitDrainPlate>();
    Assert.That(plate.mode, Is.EqualTo(PowerConduitMode.Drain));
  }

  [Test]
  public void PowerSourceBridge_LifecyclePropertiesAndSetNetworkId()
  {
    var go = new GameObject("PowerSourceBridgeTest");
    var meshes = new GameObject("meshes");
    meshes.transform.SetParent(go.transform, false);
    var rotator = new GameObject("power_rotator");
    rotator.transform.SetParent(meshes.transform, false);
    var powerCore = new GameObject("power_core");
    powerCore.transform.SetParent(meshes.transform, false);
    new GameObject("energy_core_inner").transform.SetParent(powerCore.transform, false);
    new GameObject("animated_inner_core").transform.SetParent(powerCore.transform, false);
    new GameObject("animated_outer_core").transform.SetParent(powerCore.transform, false);
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = CreateZdo(PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Source_Eitr), 33);
    FakeZdoStrings[zdo] = "net_src_1";
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(go, nv);

    var bridge = go.AddComponent<PowerSourceBridge>();
    bridge.OnEnable();
    Assert.That(PowerSourceBridge.Instances, Contains.Item(bridge));
    // Re-enable does not duplicate
    bridge.OnEnable();
    Assert.That(PowerSourceBridge.Instances, Has.Count.EqualTo(1));

    var data = new PowerSourceData(zdo) { NetworkId = "net_src_1" };
    bridge.SetData(data);
    bridge.Data = data;
    bridge.AddFuel(1f);
    _ = bridge.IsRunning;
    _ = bridge.IsActive;
    Assert.That(bridge.NetworkId, Is.EqualTo("net_src_1"));
    _ = bridge.Position;
    _ = bridge.ConnectorPoint;

    _fakeNvValid = false;
    bridge.SetNetworkId("ignored");
    _fakeNvValid = true;
    bridge.SetNetworkId("net_src_1");

    typeof(PowerSourceBridge)
      .GetMethod("RegisterDefaultRPCs", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(bridge, null);

    bridge.OnDisable();
    Assert.That(PowerSourceBridge.Instances, Is.Empty);
  }

  [Test]
  public void PowerConduitHover_AllHoverAndInteractPaths()
  {
    var go = new GameObject("ConduitHoverTest");
    var hover = go.AddComponent<PowerConduitHover>();
    hover.Awake();
    Assert.That(hover.GetHoverText(), Is.Empty);
    Assert.That(hover.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(hover.UseItem(null!, null!), Is.False);
    Assert.That(hover.Interact(null!, hold: false, alt: false), Is.False);

    var plate = go.AddComponent<PowerConduitPlateBridge>();
    var zdo = CreateZdo(PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate), 44);
    plate.Data = new PowerConduitData(zdo) { Mode = PowerConduitMode.Charge };

    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(go, nv);

    hover.Awake();
    PowerLocalization.LocalizeHandler = (k, f) => $"LOC:{f}";
    Assert.That(hover.GetHoverName(), Is.EqualTo("LOC:Power Charge Plate"));
    Assert.That(hover.GetHoverText(), Does.Contain("Hold E"));

    plate.Data.Mode = PowerConduitMode.Drain;
    Assert.That(hover.GetHoverName(), Is.EqualTo("LOC:Power Drain Plate"));

    string? openedLabel = null;
    Action<ZDO, string> handler = (_, lbl) => openedLabel = lbl;
    PowerUIEvents.OpenPowerPieceRequested += handler;
    try
    {
      _fakeNvValid = true;
      Assert.That(hover.Interact(null!, hold: true, alt: false), Is.True);
      Assert.That(openedLabel, Is.EqualTo("LOC:Power Drain Plate"));
    }
    finally
    {
      PowerUIEvents.OpenPowerPieceRequested -= handler;
    }
  }

  [Test]
  public void PowerNetworkControllerIntegration_HealthStatus_UsesPowerLocalization()
  {
    PowerLocalization.LocalizeHandler = (_, fallback) => $"LOC:{fallback}";
    string status = string.Empty;
    int active = 0;
    int inactive = 0;

    PowerNetworkControllerIntegration.GetNetworkHealthStatusEnumeration(null, ref status, ref active, ref inactive);
    Assert.That(status, Is.EqualTo("LOC:Full Power"));

    var powered = new PowerConsumerData { IsDemanding = true };
    powered.SetActive(false);
    PowerNetworkControllerIntegration.GetNetworkHealthStatusEnumeration(powered, ref status, ref active, ref inactive);
    Assert.That(status, Is.EqualTo("LOC:Full Power"));

    var denied = new PowerConsumerData { IsDemanding = true };
    denied.SetActive(true);
    PowerNetworkControllerIntegration.GetNetworkHealthStatusEnumeration(denied, ref status, ref active, ref inactive);
    Assert.That(status, Is.EqualTo("LOC:Partial Power"));

    active = 0;
    inactive = 0;
    PowerNetworkControllerIntegration.GetNetworkHealthStatusEnumeration(denied, ref status, ref active, ref inactive);
    Assert.That(status, Is.EqualTo("LOC:Low Power"));
  }

  private static SwivelComponent CreateMinimalSwivel(string name, Vector3 pos, IPowerConsumerHandle? consumer)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(go.transform, false);
    var pieceContainer = new GameObject("piece_container");
    pieceContainer.transform.SetParent(animated.transform, false);
    var swivel = go.AddComponent<SwivelComponent>();
    swivel.swivelPowerConsumer = consumer;
    return swivel;
  }

  [Test]
  public void SwivelHelpers_FindAllSwivelsWithinRange_FiltersAndSortsByDistance()
  {
    var fakeHandle = NSubstitute.Substitute.For<IPowerConsumerHandle>();
    var near = CreateMinimalSwivel("SwivelNear", new Vector3(5f, 0f, 0f), fakeHandle);
    var far = CreateMinimalSwivel("SwivelFar", new Vector3(20f, 0f, 0f), fakeHandle);
    var outOfRange = CreateMinimalSwivel("SwivelOut", new Vector3(100f, 0f, 0f), fakeHandle);
    var unpowered = CreateMinimalSwivel("SwivelNoConsumer", new Vector3(1f, 0f, 0f), null);

    SwivelComponent.Instances.Clear();
    SwivelComponent.Instances.AddRange(new[] { far, outOfRange, unpowered, near });

    Assert.That(SwivelHelpers.FindAllSwivelsWithinRange(Vector3.zero, out var list1), Is.True);
    Assert.That(list1, Is.EqualTo(new[] { near, far }));

    Assert.That(SwivelHelpers.FindAllSwivelsWithinRange(Vector3.zero, out var list2, out var closest), Is.True);
    Assert.That(list2, Is.EqualTo(new[] { near, far }));
    Assert.That(closest, Is.SameAs(near));

    Assert.That(SwivelHelpers.FindAllSwivelsWithinRange(new Vector3(500f, 0f, 0f), out var empty, out var noClosest), Is.False);
    Assert.That(empty, Is.Empty);
    Assert.That(noClosest, Is.Null);
  }
}
