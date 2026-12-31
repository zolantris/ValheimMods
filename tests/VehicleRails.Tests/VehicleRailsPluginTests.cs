using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Managers;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using ServerSync;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.UI;
using VehicleRails;
using VehicleRails.Services;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace VehicleRails.Tests;

[TestFixture]
[NonParallelizable]
public class VehicleRailsPluginTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = string.Empty;
  private static ConfigSync? _fakeConfigSync;
  private static readonly Harmony StaticInitHarmony = new("test.vehiclerails.staticinits");
  private static bool _staticInitsPatched;

  // Test hook state for Harmony prefixes
  private static bool _throwOnMigrate;
  private static int _railSystemRpcRegisterCalls;
  private static int _railTrackedZdoRpcRegisterCalls;
  private static int _requestFullSyncCalls;
  private static int _requestRegisterStationCalls;
  private static int _requestRemoveStationCalls;
  private static int _requestRegisterCarCalls;
  private static int _attachToMinimapCalls;
  private static bool _fakeIsServer = true;
  private static GameObject? _fakePrefabToReturn;
  private static readonly Dictionary<ZNetView, ZDO?> ZdoByNetView = new();
  private static readonly Dictionary<ZNetView, bool> ValidByNetView = new();
  private static readonly Dictionary<(ZDO, string), string> ZdoStrings = new();
  private static readonly Dictionary<(ZDO, string), float> ZdoFloats = new();
  private static readonly Dictionary<(ZDO, string), Vector3> ZdoVec3s = new();

  private static bool Skip() => false;
  private static bool GetFakeConfigSync(ref ConfigSync __result)
  {
    __result = _fakeConfigSync ??= ValheimMods.TestKit.ServerSyncTestHelper.CreateHeadlessConfigSync("VehicleRails");
    return false;
  }
  private static bool MigratePrefix(ref int __result)
  {
    if (_throwOnMigrate) throw new InvalidOperationException("Simulated migration failure");
    __result = 0;
    return false;
  }
  private static bool RailSystemRpcRegisterPrefix() { _railSystemRpcRegisterCalls++; return false; }
  private static bool RailTrackedZdoRpcRegisterPrefix() { _railTrackedZdoRpcRegisterCalls++; return false; }
  private static bool RequestFullSyncPrefix() { _requestFullSyncCalls++; return false; }
  private static bool RequestRegisterStationPrefix() { _requestRegisterStationCalls++; return false; }
  private static bool RequestRemoveStationPrefix() { _requestRemoveStationCalls++; return false; }
  private static bool RequestRegisterCarPrefix() { _requestRegisterCarCalls++; return false; }
  private static bool AttachToMinimapPrefix() { _attachToMinimapCalls++; return false; }
  private static bool IsServerPrefix(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool GetPrefabPrefix(string __0, ref GameObject? __result)
  {
    __result = __0 == PrefabNames.RailVehicle ? _fakePrefabToReturn : null;
    return false;
  }
  private static bool NetViewIsValidPrefix(ZNetView __instance, ref bool __result)
  {
    __result = ValidByNetView.TryGetValue(__instance, out var v) && v;
    return false;
  }
  private static bool NetViewGetZdoPrefix(ZNetView __instance, ref ZDO? __result)
  {
    ZdoByNetView.TryGetValue(__instance, out __result);
    return false;
  }
  private static bool ZdoIsValidPrefix(ZDO __instance, ref bool __result) { __result = true; return false; }
  private static bool ZdoGetStringPrefix(ZDO __instance, string __0, string __1, ref string __result)
  {
    __result = ZdoStrings.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZdoSetStringPrefix(ZDO __instance, string __0, string __1)
  {
    ZdoStrings[(__instance, __0)] = __1;
    return false;
  }
  private static bool ZdoGetFloatPrefix(ZDO __instance, string __0, float __1, ref float __result)
  {
    __result = ZdoFloats.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZdoSetFloatPrefix(ZDO __instance, string __0, float __1)
  {
    ZdoFloats[(__instance, __0)] = __1;
    return false;
  }
  private static bool ZdoGetVec3Prefix(ZDO __instance, string __0, Vector3 __1, ref Vector3 __result)
  {
    __result = ZdoVec3s.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZdoSetVec3Prefix(ZDO __instance, string __0, Vector3 __1)
  {
    ZdoVec3s[(__instance, __0)] = __1;
    return false;
  }
  private static bool RailPylonTowerControllerAwakeSkip() => false;
  private static bool RailCarDriverInitSkip() => false;
  private static ZDO? _pendingSpawnZdo;
  private static bool CloneWithParentPrefix(UnityEngine.Object __0, Transform __1, ref UnityEngine.Object __result)
  {
    if (__0 is GameObject src)
    {
      var clone = new GameObject(src.name);
      clone.SetActive(src.activeSelf);
      clone.transform.SetParent(__1, false);
      if (src.GetComponent<ZNetView>() != null) clone.AddComponent<ZNetView>();
      if (src.GetComponent<Piece>() != null) clone.AddComponent<Piece>();
      if (src.GetComponent<WearNTear>() != null) clone.AddComponent<WearNTear>();
      __result = clone;
      return false;
    }
    return true;
  }
  private static bool RailNameCatalogPickVehiclePrefix(IEnumerable<string>? __0, string __1, ref string __result)
  {
    __result = $"TestCar_{__1}";
    return false;
  }
  private static bool RailNameCatalogPickStationPrefix(IEnumerable<string>? __0, string __1, ref string __result)
  {
    __result = $"TestStation_{__1}";
    return false;
  }

  private static readonly FieldInfo? ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNet).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ControllerInstanceField =
    typeof(RailNetworkController).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? PluginInstanceField =
    typeof(VehicleRailsPlugin).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? PluginHarmonyField =
    typeof(VehicleRailsPlugin).GetField("<HarmonyInstance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? ModConfigSyncField =
    typeof(VehicleRailsPlugin).GetField("_modConfigSync", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? QuittingField =
    typeof(VehicleRailsPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic);

  private object? _prevZNet;
  private object? _prevZNetScene;
  private GameObject? _prevPylonTowerPrefab;
  private bool _prevQuitting;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(Skip));
    if (typeof(PieceManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PieceManager).TypeInitializer, prefix: skip);
    if (typeof(PrefabManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PrefabManager).TypeInitializer, prefix: skip);
    var vcType = typeof(ConfigSync).Assembly.GetType("ServerSync.VersionCheck");
    if (vcType?.TypeInitializer != null)
      StaticInitHarmony.Patch(vcType.TypeInitializer, prefix: skip);
    if (typeof(ConfigSync).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(ConfigSync).TypeInitializer, prefix: skip);
    var csCtor = typeof(ConfigSync).GetConstructor(new[] { typeof(string) });
    if (csCtor != null)
      StaticInitHarmony.Patch(csCtor, prefix: skip);
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.vehiclerails.{Guid.NewGuid():N}");
    _prevZNet = ZNetInstanceField?.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField?.GetValue(null);
    _prevPylonTowerPrefab = LoadValheimVehicleAssets.PylonTower;
    _prevQuitting = (bool)(QuittingField?.GetValue(null) ?? false);
    QuittingField?.SetValue(null, false);
    _throwOnMigrate = false;
    _railSystemRpcRegisterCalls = 0;
    _railTrackedZdoRpcRegisterCalls = 0;
    _requestFullSyncCalls = 0;
    _requestRegisterStationCalls = 0;
    _requestRemoveStationCalls = 0;
    _requestRegisterCarCalls = 0;
    _attachToMinimapCalls = 0;
    _fakeIsServer = true;
    _fakePrefabToReturn = null;
    ZdoByNetView.Clear();
    ValidByNetView.Clear();
    ZdoStrings.Clear();
    ZdoFloats.Clear();
    ZdoVec3s.Clear();
    RailServiceRegistry.Reset();
    PowerServiceRegistry.Reset();
    AssetBundleRegistry.Reset();
    VehiclePiecePlacementRules.Reset();
    VehiclePatchHooks.Reset();
    RailPrefabs.ResetListenerForTests();
    RailPowerDebugProvider.Unregister();
    HarmonyHelper.PatchAllOverride = null;
    ControllerInstanceField?.SetValue(null, null);
    RailNetworkService.Instance.ClearMapPoseCache();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    HarmonyHelper.PatchAllOverride = null;
    _throwOnMigrate = false;
    _fakePrefabToReturn = null;
    LoadValheimVehicleAssets.PylonTower = _prevPylonTowerPrefab;
    ZNetInstanceField?.SetValue(null, _prevZNet);
    ZNetSceneInstanceField?.SetValue(null, _prevZNetScene);
    ControllerInstanceField?.SetValue(null, null);
    PluginInstanceField?.SetValue(null, null);
    PluginHarmonyField?.SetValue(null, null);
    QuittingField?.SetValue(null, _prevQuitting);
    ZdoByNetView.Clear();
    ValidByNetView.Clear();
    ZdoStrings.Clear();
    ZdoFloats.Clear();
    ZdoVec3s.Clear();
    RailServiceRegistry.Reset();
    PowerServiceRegistry.Reset();
    AssetBundleRegistry.Reset();
    VehiclePiecePlacementRules.Reset();
    VehiclePatchHooks.Reset();
    RailPrefabs.ResetListenerForTests();
    RailPowerDebugProvider.Unregister();
    ClearRpcModuleRegistrars();
    RailNetworkService.Instance.ClearMapPoseCache();
    _harness.Dispose();
    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
      File.Delete(_tempConfigPath);
  }

  private static void ClearRpcModuleRegistrars()
  {
    var modField = typeof(RPCManager).GetField("_moduleRegistrars", BindingFlags.Static | BindingFlags.NonPublic);
    if (modField?.GetValue(null) is System.Collections.IList modList) modList.Clear();
    var execField = typeof(RPCManager).GetField("_executedRegistrars", BindingFlags.Static | BindingFlags.NonPublic);
    if (execField?.GetValue(null) is System.Collections.Generic.HashSet<Action> execSet) execSet.Clear();
  }

  private static Dictionary<string, ConfigEntryBase?> SnapshotAndClearRailConfigEntries()
  {
    var snapshot = new Dictionary<string, ConfigEntryBase?>();
    foreach (var field in typeof(RailConfig).GetFields(BindingFlags.Static | BindingFlags.Public))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
      {
        snapshot[field.Name] = (ConfigEntryBase?)field.GetValue(null);
      }
    }
    return snapshot;
  }

  private static void SetAllRailConfigEntriesNull()
  {
    foreach (var field in typeof(RailConfig).GetFields(BindingFlags.Static | BindingFlags.Public))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
      {
        field.SetValue(null, null);
      }
    }
  }

  private static void RestoreRailConfigEntries(Dictionary<string, ConfigEntryBase?> snapshot)
  {
    foreach (var kvp in snapshot)
    {
      typeof(RailConfig).GetField(kvp.Key, BindingFlags.Static | BindingFlags.Public)?.SetValue(null, kvp.Value);
    }
  }

  private static void BindTempRailConfig(out string cfgPath, out HashSet<string> boundKeys, out List<string> prevKeys)
  {
    cfgPath = Path.Combine(Path.GetTempPath(), $"vr_cfg_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(cfgPath, false) { SaveOnConfigSet = false };
    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    prevKeys = new List<string>(boundKeys);
    boundKeys.Clear();
    new RailConfig().OnBindConfig(cfg);
  }

  private static void RestoreBoundKeys(HashSet<string> boundKeys, List<string> prevKeys, string cfgPath)
  {
    boundKeys.Clear();
    foreach (var k in prevKeys) boundKeys.Add(k);
    if (!string.IsNullOrEmpty(cfgPath) && File.Exists(cfgPath)) File.Delete(cfgPath);
  }

  private RailNetworkController CreateActiveController()
  {
    var go = new GameObject("RailNetworkController_TestHost");
    return go.AddComponent<RailNetworkController>();
  }

  [Test]
  public void AssemblyMetadata_AndRegisterPowerParticipants_AreConfiguredCorrectly()
  {
    var asm = typeof(VehicleRailsPlugin).Assembly;
    Assert.Multiple(() =>
    {
      Assert.That(asm.GetName().Name, Is.EqualTo("VehicleRails"));
      Assert.That(asm.GetName().Version, Is.EqualTo(new System.Version(7, 0, 0, 0)));
      Assert.That(VehicleRailsPlugin.ModGuid, Is.EqualTo("zolantris.VehicleRails"));
      Assert.That(VehicleRailsPlugin.ModName, Is.EqualTo("VehicleRails"));
      Assert.That(VehicleRailsPlugin.Version, Is.EqualTo("7.0.0"));
      Assert.That(VehicleRailsPlugin.RequiredVehicleCoreMajorVersion, Is.EqualTo(7));
    });

    var registered = new List<PowerClusterParticipantDescriptor>();
    var mockPower = Substitute.For<IPowerService>();
    mockPower.IsPowerSystemActive.Returns(true);
    mockPower.When(s => s.RegisterClusterParticipant(Arg.Any<PowerClusterParticipantDescriptor>()))
      .Do(ci => registered.Add(ci.Arg<PowerClusterParticipantDescriptor>()));
    PowerServiceRegistry.Register(mockPower);

    Assert.That(VehicleRailsPlugin.RegisterPowerParticipants(), Is.EqualTo(1));
    Assert.That(registered, Has.Count.EqualTo(1));
    Assert.That(registered[0].Role, Is.EqualTo(PowerClusterRole.Pylon));
    Assert.That(registered[0].MinJoinRange, Is.EqualTo(VehicleRailsPlugin.RelaySpireMinJoinRange));
  }

  [Test]
  public void ModConfigSync_LazyGetter_CachesInitializedInstance()
  {
    var prevSync = ModConfigSyncField!.GetValue(null);
    _harmony.Patch(
      AccessTools.PropertySetter(typeof(ConfigSync), nameof(ConfigSync.IsLocked)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(Skip)));
    try
    {
      ModConfigSyncField.SetValue(null, null);
      var first = VehicleRailsPlugin.ModConfigSync;
      var second = VehicleRailsPlugin.ModConfigSync;
      Assert.Multiple(() =>
      {
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.SameAs(first));
        Assert.That(first.DisplayName, Is.EqualTo(VehicleRailsPlugin.ModName));
        Assert.That(first.CurrentVersion, Is.EqualTo(VehicleRailsPlugin.Version));
        Assert.That(first.ModRequired, Is.True);
      });
    }
    finally
    {
      ModConfigSyncField.SetValue(null, prevSync);
    }
  }

  [Test]
  public void PluginAwakeAndOnDestroy_WiresAndUnwiresRailServicesAndPatches()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vr_plugin_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var patchedTypes = new List<Type>();
    HarmonyHelper.PatchAllOverride = (_, type) => patchedTypes.Add(type);

    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(VehicleRailsPlugin), nameof(VehicleRailsPlugin.ModConfigSync)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(GetFakeConfigSync)));

    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    var boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    var prevKeys = new List<string>(boundKeys);

    var go = new GameObject("VehicleRailsPluginHost");
    go.SetActive(false);
    var plugin = (VehicleRailsPlugin)RuntimeHelpers.GetUninitializedObject(typeof(VehicleRailsPlugin));
    _harness.Registry.RegisterComponent(go, plugin);
    var logger = BepInEx.Logging.Logger.CreateLogSource("VehicleRails.Test");

    typeof(BepInEx.BaseUnityPlugin).GetField("<Logger>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, logger);
    typeof(BepInEx.BaseUnityPlugin).GetField("<Config>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, cfg);

    var awake = typeof(VehicleRailsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleRailsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    try
    {
      boundKeys.Clear();
      awake.Invoke(plugin, null);

      Assert.Multiple(() =>
      {
        Assert.That(VehicleRailsPlugin.Instance, Is.SameAs(plugin));
        Assert.That(RailServiceRegistry.IsRailSystemActive, Is.True);
        Assert.That(RailServiceRegistry.Current, Is.SameAs(RailNetworkService.Instance));
        Assert.That(VehiclePiecePlacementRules.IsDisallowedOnVehicle(RailPrefabNames.RailRelaySpire), Is.True);
        Assert.That(VehiclePiecePlacementRules.IsDisallowedOnVehicle("wood_wall"), Is.False);
        Assert.That(VehicleMovementRegistry.IsRegistered("rail"), Is.True);
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Has.Count.EqualTo(1));
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules()[0].ModuleId, Is.EqualTo("VehicleRails"));
        Assert.That(patchedTypes, Does.Contain(typeof(RailNetwork_Patches)));
      });

      var eventFired = 0;
      RailServiceRegistry.Current.OnShowRailCarsOnMapChanged += () => eventFired++;
      RailConfig.ShowRailCarsOnMap.Value = !RailConfig.ShowRailCarsOnMap.Value;
      Assert.That(eventFired, Is.EqualTo(1));

      onDestroy.Invoke(plugin, null);

      Assert.Multiple(() =>
      {
        Assert.That(VehicleRailsPlugin.Instance, Is.Null);
        Assert.That(RailServiceRegistry.IsRailSystemActive, Is.False);
        Assert.That(VehiclePiecePlacementRules.IsDisallowedOnVehicle(RailPrefabNames.RailRelaySpire), Is.False);
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Is.Empty);
      });
    }
    finally
    {
      boundKeys.Clear();
      foreach (var k in prevKeys) boundKeys.Add(k);
    }
  }

  [Test]
  public void PluginAwake_CatchesLegacyMigrationFailure_RegistersRpcs_AndGuardsOnDestroyWhenQuitting()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vr_plugin_err_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    HarmonyHelper.PatchAllOverride = (_, _) => { };

    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(VehicleRailsPlugin), nameof(VehicleRailsPlugin.ModConfigSync)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(GetFakeConfigSync)));
    _harmony.Patch(
      AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateFromValheimRaft)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(MigratePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RegisterAll)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RailSystemRpcRegisterPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailTrackedZdoRPC), nameof(RailTrackedZdoRPC.RegisterAll)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RailTrackedZdoRpcRegisterPrefix)));

    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    var boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    var prevKeys = new List<string>(boundKeys);

    var go = new GameObject("VehicleRailsPluginQuitHost");
    go.SetActive(false);
    var plugin = (VehicleRailsPlugin)RuntimeHelpers.GetUninitializedObject(typeof(VehicleRailsPlugin));
    _harness.Registry.RegisterComponent(go, plugin);
    var logger = BepInEx.Logging.Logger.CreateLogSource("VehicleRails.Test");

    typeof(BepInEx.BaseUnityPlugin).GetField("<Logger>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, logger);
    typeof(BepInEx.BaseUnityPlugin).GetField("<Config>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, cfg);

    var awake = typeof(VehicleRailsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleRailsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onQuit = typeof(VehicleRailsPlugin).GetMethod("OnApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;

    try
    {
      boundKeys.Clear();
      _throwOnMigrate = true;
      Assert.DoesNotThrow(() => awake.Invoke(plugin, null));
      Assert.That(VehicleRailsPlugin.Instance, Is.SameAs(plugin));

      // Invoke registered RPC module registrar
      RPCManager.RunModuleRegistrars();
      Assert.Multiple(() =>
      {
        Assert.That(_railSystemRpcRegisterCalls, Is.EqualTo(1));
        Assert.That(_railTrackedZdoRpcRegisterCalls, Is.EqualTo(1));
      });

      // OnApplicationQuitting sets guard so OnDestroy returns early
      onQuit.Invoke(null, null);
      onDestroy.Invoke(plugin, null);
      Assert.That(VehicleRailsPlugin.Instance, Is.SameAs(plugin));

      // Reset quitting guard and destroy cleanly
      QuittingField?.SetValue(null, false);
      onDestroy.Invoke(plugin, null);
      Assert.That(VehicleRailsPlugin.Instance, Is.Null);
    }
    finally
    {
      _throwOnMigrate = false;
      boundKeys.Clear();
      foreach (var k in prevKeys) boundKeys.Add(k);
    }
  }

  [Test]
  public void NoOpRailNetworkService_AndRegistry_BehaveSafelyWhenUninstalled()
  {
    var service = NoOpRailNetworkService.Instance;
    Assert.Multiple(() =>
    {
      Assert.That(service.IsRailSystemActive, Is.False);
      Assert.That(service.ShowRoutesOnMap, Is.False);
      Assert.That(service.ShowStationsOnMap, Is.True);
      Assert.That(service.ShowRailCarsOnMap, Is.True);
      Assert.That(service.MaxDockingDistance, Is.GreaterThan(0f));
      Assert.That(service.MaxSelfDestructPlayerPieces, Is.EqualTo(5));
      Assert.That(service.AreRailPrefabsEnabled, Is.False);
      Assert.That(service.TryGetStationPose("s1", out _, out _), Is.False);
      Assert.That(service.TryGetStationName("s1", out _), Is.False);
      Assert.That(service.GetStationConnectedLineCount("s1"), Is.EqualTo(0));
      Assert.That(service.GetStationConnectedPowerNetworkIds("s1"), Is.Empty);
      Assert.That(service.GetAllStationNames(), Is.Empty);
      Assert.That(service.PickUniqueDockStationName(Array.Empty<string>(), "station_123456"), Does.Contain("123456"));
      Assert.That(service.PickUniqueDockStationName(Array.Empty<string>(), ""), Is.EqualTo("Vehicle Station"));
      Assert.That(service.SpawnRailPlatformAtDock("s1", Vector3.zero, 0f, Vector3.zero), Is.Null);
      Assert.That(service.TryResolveRailVehiclePose("c1", 1, 2, 0, new Vector3(1, 2, 3), out var pos, out var rot), Is.False);
      Assert.That(pos, Is.EqualTo(new Vector3(1, 2, 3)));
      Assert.That(rot, Is.EqualTo(Quaternion.identity));
      Assert.That(service.TryReconcileSwivelDockState(new object()), Is.False);
    });

    service.RegisterStationZdo("s1", 1, 2);
    service.RegisterStationFromScene("s1", "S1", Vector3.zero, 0f, "", Vector3.zero, 0f, true);
    service.RemoveStation("s1", true);
    service.RequestFullSyncIfClient();
    service.RequestOpenStation("s1");
    service.ConfigureStationPylonChild(new GameObject("p"));
    service.AttachStationPylonChild(new GameObject("r").transform, "c", Vector3.zero);
    service.ClearMapPoseCache();
    service.SyncVehicleNameToRailNetwork(new GameObject("v"), "N");
    service.NotifyVehicleChassisBoundsChanged(new GameObject("v"), null);
    service.AttachRailVehicleComponents(new GameObject("v"));
    service.OnMinimapStart(new object());
    Action handler = () => { };
    service.OnShowRailCarsOnMapChanged += handler;
    service.OnShowRailCarsOnMapChanged -= handler;

    var mock = Substitute.For<IRailNetworkService>();
    mock.IsRailSystemActive.Returns(true);
    Assert.Throws<ArgumentNullException>(() => RailServiceRegistry.Register(null!));
    RailServiceRegistry.Register(mock);
    Assert.That(RailServiceRegistry.IsRailSystemActive, Is.True);
    RailServiceRegistry.Unregister(NoOpRailNetworkService.Instance);
    Assert.That(RailServiceRegistry.IsRailSystemActive, Is.True);
    RailServiceRegistry.Unregister(mock);
    Assert.That(RailServiceRegistry.IsRailSystemActive, Is.False);
  }

  [Test]
  public void RailNetworkService_ConfigProperties_WorkWhenNullAndWhenBound()
  {
    var service = RailNetworkService.Instance;
    var snapshot = SnapshotAndClearRailConfigEntries();
    try
    {
      SetAllRailConfigEntriesNull();
      Assert.Multiple(() =>
      {
        Assert.That(service.ShowRoutesOnMap, Is.False);
        Assert.That(service.ShowStationsOnMap, Is.True);
        Assert.That(service.ShowRailCarsOnMap, Is.True);
        Assert.That(service.MaxDockingDistance, Is.EqualTo(15f));
        Assert.That(service.DefaultStationDockOffset, Is.EqualTo(new Vector3(5.5f, 0f, 0f)));
        Assert.That(service.MaxSelfDestructPlayerPieces, Is.EqualTo(RailSelfDestructPolicy.DefaultMaxPlayerPieces));
        Assert.That(service.AreRailPrefabsEnabled, Is.True);
      });

      // Setters are safe no-ops when config entries are null
      service.ShowRoutesOnMap = true;
      service.ShowStationsOnMap = false;
      service.ShowRailCarsOnMap = false;

      var events = 0;
      Action handler = () => events++;
      service.OnShowRailCarsOnMapChanged += handler;
      service.NotifyShowRailCarsOnMapChanged();
      Assert.That(events, Is.EqualTo(1));
      service.OnShowRailCarsOnMapChanged -= handler;
      service.NotifyShowRailCarsOnMapChanged();
      Assert.That(events, Is.EqualTo(1));

      BindTempRailConfig(out var cfgPath, out var boundKeys, out var prevKeys);
      try
      {
        service.ShowRoutesOnMap = true;
        service.ShowStationsOnMap = false;
        service.ShowRailCarsOnMap = false;
        RailConfig.MaxDockingDistance.Value = 27.5f;
        RailConfig.RailSelfDestructMaxPiecesForPlayers.Value = 12;
        RailConfig.EnableRailPrefabs.Value = false;

        Assert.Multiple(() =>
        {
          Assert.That(service.ShowRoutesOnMap, Is.True);
          Assert.That(service.ShowStationsOnMap, Is.False);
          Assert.That(service.ShowRailCarsOnMap, Is.False);
          Assert.That(service.MaxDockingDistance, Is.EqualTo(27.5f));
          Assert.That(service.MaxSelfDestructPlayerPieces, Is.EqualTo(12));
          Assert.That(service.AreRailPrefabsEnabled, Is.False);
        });
      }
      finally
      {
        RestoreBoundKeys(boundKeys, prevKeys, cfgPath);
      }
    }
    finally
    {
      RestoreRailConfigEntries(snapshot);
    }
  }

  [Test]
  public void RailNetworkService_DefaultsAndSafeNullPaths_WorkWithoutActiveController()
  {
    var service = RailNetworkService.Instance;
    Assert.Multiple(() =>
    {
      Assert.That(service.IsRailSystemActive, Is.True);
      Assert.That(service.TryGetStationPose("missing", out _, out _), Is.False);
      Assert.That(service.TryGetStationName("missing", out _), Is.False);
      Assert.That(service.GetStationConnectedLineCount("missing"), Is.EqualTo(0));
      Assert.That(service.GetStationConnectedPowerNetworkIds("missing"), Is.Empty);
      Assert.That(service.GetAllStationNames(), Is.Empty);
      Assert.That(service.PickUniqueDockStationName(Array.Empty<string>(), "st_1"), Is.Not.Empty);
      Assert.That(service.TryResolveRailVehiclePose("c1", 0, 0, 0, Vector3.one, out var pos, out _), Is.False);
      Assert.That(pos, Is.EqualTo(Vector3.one));
      Assert.That(service.TryReconcileSwivelDockState(new object()), Is.False);
      Assert.That(service.SpawnRailPlatformAtDock("s1", Vector3.zero, 0f, Vector3.zero), Is.Null);
    });

    service.ClearMapPoseCache();
    service.RemoveStation("", true);
    service.RemoveStation("s1", true);
    service.SyncVehicleNameToRailNetwork(null!, "Name");
    service.NotifyVehicleChassisBoundsChanged(null!, null);
    service.AttachRailVehicleComponents(null!);
    service.OnMinimapStart(new object());

    var vehGo = new GameObject("RailVeh");
    vehGo.SetActive(false);
    service.AttachRailVehicleComponents(vehGo);
    // Second call is idempotent
    service.AttachRailVehicleComponents(vehGo);
    Assert.Multiple(() =>
    {
      Assert.That(vehGo.GetComponent<RailCarMovementDriver>(), Is.Not.Null);
      Assert.That(vehGo.GetComponent<RailVehicleChassisController>(), Is.Not.Null);
    });
    service.NotifyVehicleChassisBoundsChanged(vehGo, null);
    service.SyncVehicleNameToRailNetwork(vehGo, "Express");
  }

  [Test]
  public void RailNetworkService_ActiveControllerQueriesMutationsAndForwarders_WorkEndToEnd()
  {
    _harmony.Patch(
      AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestFullSync)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RequestFullSyncPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestRegisterStation)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RequestRegisterStationPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestRemoveStation)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RequestRemoveStationPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailMapToggleButton), nameof(RailMapToggleButton.AttachToMinimap)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(AttachToMinimapPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RailPylonTowerControllerAwakeSkip)));
    _harmony.Patch(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent",
        new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(CloneWithParentPrefix)));

    var service = RailNetworkService.Instance;
    var controller = CreateActiveController();

    // Register via server path
    service.RegisterStationFromScene("stA", "Alpha", new Vector3(10f, 2f, 5f), 90f, "net1", new Vector3(4f, 0f, 0f), 15f, isServer: true);
    // Duplicate stationId is ignored without overwriting
    service.RegisterStationFromScene("stA", "AlphaOverride", Vector3.zero, 0f, "net2", Vector3.zero, 0f, isServer: true);
    // Register second station with blank name to test blank filtering
    service.RegisterStationFromScene("stB", "   ", new Vector3(50f, 2f, 5f), 0f, "net1", new Vector3(5f, 0f, 0f), 0f, isServer: true);
    // Client path delegates to RPC
    service.RegisterStationFromScene("stC", "Gamma", Vector3.one, 0f, "", Vector3.zero, 0f, isServer: false);

    // Connect line between stA and stB
    controller.Simulation.Graph.AddOrUpdateLine(
      "line_ab",
      "stA",
      "stB",
      new List<Vector3> { new(25f, 2f, 5f), new(35f, 2f, 5f) },
      out _,
      out _);

    controller.Server_RegisterCar(new RailCarState
    {
      CarId = "car_docked",
      Name = "Iron Express",
      CurrentStationId = "stA",
      Status = RailCarStatus.Docked
    });

    Assert.Multiple(() =>
    {
      Assert.That(_requestRegisterStationCalls, Is.EqualTo(1));
      Assert.That(service.TryGetStationPose("stA", out var posePos, out var poseYaw), Is.True);
      Assert.That(posePos, Is.EqualTo(new Vector3(10f, 2f, 5f)));
      Assert.That(poseYaw, Is.EqualTo(90f));
      Assert.That(service.TryGetStationName("stA", out var nameA), Is.True);
      Assert.That(nameA, Is.EqualTo("Alpha"));
      Assert.That(service.TryGetStationName("stB", out _), Is.False);
      Assert.That(service.GetStationConnectedLineCount(""), Is.EqualTo(0));
      Assert.That(service.GetStationConnectedLineCount("stA"), Is.EqualTo(1));
      Assert.That(service.GetStationConnectedPowerNetworkIds(""), Is.Empty);
      Assert.That(service.GetStationConnectedPowerNetworkIds("missing"), Is.Empty);
      Assert.That(service.GetStationConnectedPowerNetworkIds("stA"), Is.Not.Null);
      Assert.That(service.GetAllStationNames(), Is.EqualTo(new[] { "Alpha" }));
      Assert.That(service.TryResolveRailVehiclePose("car_docked", 0, 0, 0, Vector3.zero, out var resolvedPos, out _), Is.True);
      Assert.That(resolvedPos, Is.Not.EqualTo(Vector3.zero));
    });

    service.RegisterStationZdo("stA", 123L, 456u);

    // Client RPC and UI event helpers
    service.RequestFullSyncIfClient();
    Assert.That(_requestFullSyncCalls, Is.EqualTo(1));

    string? openedStation = null;
    Action<string> openHandler = id => openedStation = id;
    RailUIEvents.OpenStationRequested += openHandler;
    try
    {
      service.RequestOpenStation("stA");
      Assert.That(openedStation, Is.EqualTo("stA"));
    }
    finally
    {
      RailUIEvents.OpenStationRequested -= openHandler;
    }

    // RemoveStation client and server paths
    service.RemoveStation("stA", isServer: false);
    Assert.That(_requestRemoveStationCalls, Is.EqualTo(1));
    service.RemoveStation("stB", isServer: true);
    Assert.That(service.TryGetStationPose("stB", out _, out _), Is.False);

    var directPylon = new GameObject("DirectPylon");
    directPylon.AddComponent<ZNetView>();
    service.ConfigureStationPylonChild(directPylon);
    Assert.Multiple(() =>
    {
      Assert.That(directPylon.GetComponent<RailPylonTowerController>(), Is.Not.Null);
      Assert.That(directPylon.GetComponent<ZNetView>(), Is.Null);
    });

    // Pylon child configuration & attachment
    var parent = new GameObject("StationParent");
    LoadValheimVehicleAssets.PylonTower = null;
    service.AttachStationPylonChild(parent.transform, "NoOpPylon", Vector3.up);
    Assert.That(parent.transform.childCount, Is.EqualTo(0));

    var pylonTemplate = new GameObject("PylonTemplate");
    pylonTemplate.SetActive(false);
    pylonTemplate.AddComponent<ZNetView>();
    pylonTemplate.AddComponent<Piece>();
    pylonTemplate.AddComponent<WearNTear>();
    LoadValheimVehicleAssets.PylonTower = pylonTemplate;
    service.AttachStationPylonChild(parent.transform, "AttachedPylon", new Vector3(1f, 2f, 3f));
    Assert.That(parent.transform.childCount, Is.EqualTo(1));
    var attachedChild = parent.transform.GetChild(0).gameObject;
    Assert.Multiple(() =>
    {
      Assert.That(attachedChild.name, Is.EqualTo("AttachedPylon"));
      Assert.That(attachedChild.GetComponent<RailPylonTowerController>(), Is.Not.Null);
      Assert.That(attachedChild.GetComponent<ZNetView>(), Is.Null);
      Assert.That(attachedChild.GetComponent<Piece>(), Is.Null);
      Assert.That(attachedChild.GetComponent<WearNTear>(), Is.Null);
    });

    // TryReconcileSwivelDockState delegates through SwivelRuntimeBridgeRegistry
    var swivelHost = new GameObject("SwivelHost");
    swivelHost.SetActive(false);
    var prevBridge = ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Current;
    try
    {
      var fakeBridge = NSubstitute.Substitute.For<ValheimVehicles.Interfaces.ISwivelRuntimeBridge>();
      fakeBridge.TryReconcileSwivelDockState(swivelHost, Arg.Any<Func<ZDO, int, Vector3, bool>>()).Returns(true);
      ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(fakeBridge);
      Assert.That(service.TryReconcileSwivelDockState(swivelHost), Is.True);
    }
    finally
    {
      ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(prevBridge);
    }

    // OnMinimapStart with a real Minimap instance
    var minimap = (Minimap)RuntimeHelpers.GetUninitializedObject(typeof(Minimap));
    service.OnMinimapStart(minimap);
    Assert.That(_attachToMinimapCalls, Is.EqualTo(1));
  }

  [Test]
  public void RailNetworkService_SpawnRailPlatformAtDock_CoversNullPrefabZdoAndNamingPaths()
  {
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(IsServerPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.GetPrefab), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(GetPrefabPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(NetViewIsValidPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(NetViewGetZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(ZdoIsValidPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(ZdoGetStringPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(ZdoSetStringPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestRegisterCar)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RequestRegisterCarPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.BroadcastSnapshot),
        new[] { typeof(RailNetworkSnapshot), typeof(long) }),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(Skip)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailNameCatalog), nameof(RailNameCatalog.PickUniqueVehicleName)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RailNameCatalogPickVehiclePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailNameCatalog), nameof(RailNameCatalog.PickUniqueDockStationName)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RailNameCatalogPickStationPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailCarMovementDriver), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(RailCarDriverInitSkip)));

    var service = RailNetworkService.Instance;
    var fakeScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField!.SetValue(null, fakeScene);
    var fakeZNet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField!.SetValue(null, fakeZNet);

    // Missing prefab returns null
    _fakePrefabToReturn = null;
    Assert.That(service.SpawnRailPlatformAtDock("stA", Vector3.zero, 0f, Vector3.right), Is.Null);

    var controller = CreateActiveController();
    controller.Server_RegisterStation(new VehicleStationData(
      "stA", "Alpha", new Vector3(10f, 0f, 20f), 90f, "", "default", new Vector3(5f, 0f, 0f), 0f), out _);
    controller.Server_RegisterCar(new RailCarState
    {
      CarId = "existing_car",
      Name = "Existing Runner",
      CurrentStationId = "stA",
      Status = RailCarStatus.Docked
    });

    // 1) Server spawn with no ZNetView -> generates GUID carId and registers on server
    var barePrefab = new GameObject("RailVehPrefabBare");
    barePrefab.SetActive(false);
    _fakePrefabToReturn = barePrefab;
    _fakeIsServer = true;
    _pendingSpawnZdo = null;
    _harmony.Patch(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingle",
        new[] { typeof(UnityEngine.Object), typeof(Vector3), typeof(Quaternion) }),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(InstantiateSinglePrefix)));
    var spawnedBare = service.SpawnRailPlatformAtDock("stA", Vector3.zero, 0f, new Vector3(2f, 0f, 0f));
    Assert.That(spawnedBare, Is.Not.Null);
    var bareDriver = spawnedBare!.GetComponent<RailCarMovementDriver>();
    Assert.That(bareDriver, Is.Not.Null);
    Assert.That(bareDriver.CarId, Does.StartWith("railcar_"));
    Assert.That(controller.Simulation.Cars.ContainsKey(bareDriver.CarId), Is.True);

    // 2) Client spawn with valid ZNetView + ZDO without existing vehicle name -> picks unique name and sends RPC
    var zdoPrefab = new GameObject("RailVehPrefabZdo");
    zdoPrefab.SetActive(false);
    var prefabNview = zdoPrefab.AddComponent<ZNetView>();
    _fakePrefabToReturn = zdoPrefab;
    _fakeIsServer = false;
    var fakeZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    fakeZdo.m_uid = new ZDOID(7L, 88u);

    // Instantiate clones the prefab via Internal_InstantiateSingle; wire spawned ZNetView to _pendingSpawnZdo.
    _pendingSpawnZdo = fakeZdo;
    var spawnedUnnamed = service.SpawnRailPlatformAtDock("stA", Vector3.zero, 0f, new Vector3(2f, 0f, 0f));
    Assert.That(spawnedUnnamed, Is.Not.Null);
    Assert.Multiple(() =>
    {
      Assert.That(_requestRegisterCarCalls, Is.EqualTo(1));
      Assert.That(ZdoStrings[(fakeZdo, RailZdoVars.RailCarStationId)], Is.EqualTo("stA"));
      Assert.That(ZdoStrings[(fakeZdo, VehicleCustomConfig.Key_VehicleName)], Does.StartWith("TestCar_"));
    });

    // 3) Spawn with existing vehicle name already set in ZDO -> resolves existing name
    var fakeZdoNamed = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    fakeZdoNamed.m_uid = new ZDOID(7L, 99u);
    ZdoStrings[(fakeZdoNamed, VehicleCustomConfig.Key_VehicleName)] = "Iron Falcon";
    _pendingSpawnZdo = fakeZdoNamed;
    _fakeIsServer = true;
    var spawnedNamed = service.SpawnRailPlatformAtDock("stA", Vector3.zero, 0f, new Vector3(2f, 0f, 0f));
    Assert.That(spawnedNamed, Is.Not.Null);
    var namedDriver = spawnedNamed!.GetComponent<RailCarMovementDriver>();
    Assert.That(controller.Simulation.TryGetCar(namedDriver.CarId, out var namedState), Is.True);
    Assert.That(namedState!.Name, Is.EqualTo("Iron Falcon"));
    _pendingSpawnZdo = null;
    _ = prefabNview;
  }

  private static bool InstantiateSinglePrefix(UnityEngine.Object __0, Vector3 __1, Quaternion __2, ref UnityEngine.Object __result)
  {
    if (__0 is GameObject src)
    {
      var clone = new GameObject(src.name);
      clone.SetActive(src.activeSelf);
      clone.transform.position = __1;
      clone.transform.rotation = __2;
      if (src.GetComponent<ZNetView>() != null)
      {
        var nview = clone.AddComponent<ZNetView>();
        if (_pendingSpawnZdo != null)
        {
          ValidByNetView[nview] = true;
          ZdoByNetView[nview] = _pendingSpawnZdo;
        }
      }
      if (src.GetComponent<Piece>() != null) clone.AddComponent<Piece>();
      if (src.GetComponent<WearNTear>() != null) clone.AddComponent<WearNTear>();
      __result = clone;
      return false;
    }
    return true;
  }

  [Test]
  public void VehicleStationComponentRailExtensions_BuildStationDataFromScene_ReadsZdoOrDefaults()
  {
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(NetViewIsValidPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(NetViewGetZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(string), typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(ZdoGetVec3Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }),
      prefix: new HarmonyMethod(typeof(VehicleRailsPluginTests), nameof(ZdoGetFloatPrefix)));

    var go = new GameObject("StationExtHost");
    go.SetActive(false);
    go.transform.position = new Vector3(12f, 3f, 45f);
    go.transform.eulerAngles = new Vector3(0f, 180f, 0f);
    var station = go.AddComponent<VehicleStationComponent>();
    typeof(VehicleStationComponent).GetField("_stationId", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(station, "st_ext");
    typeof(VehicleStationComponent).GetField("_stationName", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(station, "Harbor");

    // Without ZNetView -> defaults
    var defaultData = station.BuildStationDataFromScene();
    Assert.Multiple(() =>
    {
      Assert.That(defaultData.StationId, Is.EqualTo("st_ext"));
      Assert.That(defaultData.Name, Is.EqualTo("Harbor"));
      Assert.That(defaultData.Position, Is.EqualTo(new Vector3(12f, 3f, 45f)));
      Assert.That(defaultData.DockYawOffsetDegrees, Is.EqualTo(0f));
      Assert.That(defaultData.DockOffset, Is.EqualTo(RailConfig.GetDefaultStationDockOffset()));
    });

    // With valid ZNetView + ZDO -> reads persisted offsets
    var nview = go.AddComponent<ZNetView>();
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    ValidByNetView[nview] = true;
    ZdoByNetView[nview] = zdo;
    ZdoVec3s[(zdo, RailZdoVars.RailDockOffset)] = new Vector3(7f, 1f, -2f);
    ZdoFloats[(zdo, RailZdoVars.RailDockYawOffset)] = 42.5f;

    var zdoData = station.BuildStationDataFromScene();
    Assert.Multiple(() =>
    {
      Assert.That(zdoData.DockOffset, Is.EqualTo(new Vector3(7f, 1f, -2f)));
      Assert.That(zdoData.DockYawOffsetDegrees, Is.EqualTo(42.5f));
    });
  }

  [Test]
  public void VehicleGuiLayoutDefaults_PlacementRules_AndPatchHooks_WorkCorrectly()
  {
    Assert.Multiple(() =>
    {
      Assert.That(VehicleGuiLayoutDefaults.ComputeButtonWidth("Hi"), Is.EqualTo(72f));
      Assert.That(VehicleGuiLayoutDefaults.ComputeButtonWidth("Very long button label here for clamping"), Is.EqualTo(280f));
      Assert.That(VehicleGuiLayoutDefaults.ComputeButtonWidth("Ignored", 40f), Is.EqualTo(56f));
      Assert.That(VehicleGuiLayoutDefaults.ComputeButtonWidth("Ignored", 120f), Is.EqualTo(120f));
      Assert.That(VehicleGuiLayoutDefaults.ComputeDropdownTemplateHeight(1), Is.EqualTo(80f));
      Assert.That(VehicleGuiLayoutDefaults.ComputeDropdownTemplateHeight(20), Is.EqualTo(260f));
      Assert.That(VehicleGuiLayoutDefaults.ComputeDropdownTemplateHeight(4, 30f), Is.EqualTo(136f));
    });

    Func<string, bool> rule = name => name.StartsWith("Blocked_", StringComparison.Ordinal);
    VehiclePiecePlacementRules.RegisterDisallowedOnVehicle(null!);
    VehiclePiecePlacementRules.RegisterDisallowedOnVehicle(rule);
    VehiclePiecePlacementRules.RegisterDisallowedOnVehicle(rule);
    Assert.Multiple(() =>
    {
      Assert.That(VehiclePiecePlacementRules.IsDisallowedOnVehicle(null), Is.False);
      Assert.That(VehiclePiecePlacementRules.IsDisallowedOnVehicle(""), Is.False);
      Assert.That(VehiclePiecePlacementRules.IsDisallowedOnVehicle("Blocked_Tower"), Is.True);
      Assert.That(VehiclePiecePlacementRules.IsDisallowedOnVehicle("Allowed_Wall"), Is.False);
      Assert.That(VehiclePiecePlacementRules.UnregisterDisallowedOnVehicle(null!), Is.False);
      Assert.That(VehiclePiecePlacementRules.UnregisterDisallowedOnVehicle(rule), Is.True);
      Assert.That(VehiclePiecePlacementRules.IsDisallowedOnVehicle("Blocked_Tower"), Is.False);
    });

    object? received = null;
    VehiclePatchHooks.OnMinimapStart += mm => received = mm;
    VehiclePatchHooks.RaiseMinimapStart(null!);
    Assert.That(received, Is.Null);
    var sentinel = new object();
    VehiclePatchHooks.RaiseMinimapStart(sentinel);
    Assert.That(received, Is.SameAs(sentinel));
    VehiclePatchHooks.Reset();
  }
}
