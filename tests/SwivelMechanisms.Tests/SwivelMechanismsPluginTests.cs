using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using ServerSync;
using SwivelMechanisms.Integrations;
using SwivelMechanisms.Prefabs;
using SwivelMechanisms.Services;
using UnityEngine;
using ValheimVehicles;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace SwivelMechanisms.Tests;

[TestFixture]
[NonParallelizable]
public class SwivelMechanismsPluginTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private static readonly Harmony StaticInitHarmony = new("test.swivelmechanisms.plugin.staticinits");
  private static bool _staticInitsPatched;

  private static bool _compatResult = true;
  private static AssetBundle? _fakeEmbeddedBundle;
  private static int _initModuleBundleCalls;
  private static string? _lastInitBundleName;
  private static AssetBundle? _lastInitBundle;
  private static int _rpcRegisterCalls;

  private static readonly FieldInfo? PluginInstanceField =
    typeof(SwivelMechanismsPlugin).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? ModConfigSyncField =
    typeof(SwivelMechanismsPlugin).GetField("_modConfigSync", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? QuittingField =
    typeof(SwivelMechanismsPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? PanelField =
    typeof(SwivelMechanismsPlugin).GetField("_swivelUIPanel", BindingFlags.Instance | BindingFlags.NonPublic);

  private bool _prevQuitting;
  private Action<LogLevel, string>? _prevLogSink;
  private Func<MonoBehaviour?>? _prevCoroutineHost;

  private static bool Skip() => false;

  private static bool ValidateCompatibilityPrefix(
    string addonName,
    int expectedMajorVersion,
    out string? errorMessage,
    ref bool __result)
  {
    errorMessage = _compatResult ? null : "incompatible";
    __result = _compatResult;
    return false;
  }

  private static bool TryLoadEmbeddedBundlePrefix(string bundleName, Assembly resourceAssembly, ref AssetBundle? __result)
  {
    __result = _fakeEmbeddedBundle;
    return false;
  }

  private static bool InitModuleBundlePrefix(string bundleName, AssetBundle? moduleBundle)
  {
    _initModuleBundleCalls++;
    _lastInitBundleName = bundleName;
    _lastInitBundle = moduleBundle;
    return false;
  }

  private static bool SwivelRpcRegisterAllPrefix()
  {
    _rpcRegisterCalls++;
    return false;
  }

  private static void ClearRpcModuleRegistrars()
  {
    var modField = typeof(RPCManager).GetField("_moduleRegistrars", BindingFlags.Static | BindingFlags.NonPublic);
    if (modField?.GetValue(null) is System.Collections.IList modList) modList.Clear();
    var execField = typeof(RPCManager).GetField("_executedRegistrars", BindingFlags.Static | BindingFlags.NonPublic);
    if (execField?.GetValue(null) is HashSet<Action> execSet) execSet.Clear();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(SwivelMechanismsPluginTests), prefixName));
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(SwivelMechanismsPluginTests), nameof(Skip));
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
    _harmony = new Harmony($"test.swivelmechanisms.plugin.{Guid.NewGuid():N}");

    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _prevQuitting = (bool)(QuittingField?.GetValue(null) ?? false);
    _prevCoroutineHost = SwivelPrefabConfigRPC.CoroutineHostProvider;

    _compatResult = true;
    _fakeEmbeddedBundle = null;
    _initModuleBundleCalls = 0;
    _lastInitBundleName = null;
    _lastInitBundle = null;
    _rpcRegisterCalls = 0;

    QuittingField?.SetValue(null, false);
    PluginInstanceField?.SetValue(null, null);
    PowerServiceRegistry.Reset();
    SwivelServiceRegistry.Reset();
    SwivelRuntimeBridgeRegistry.Reset();
    SwivelPowerConfigSync.Unsubscribe();
    SwivelTranslations.Reset();
    SwivelMechanismsPrefabs.ResetListenerForTests();
    AssetBundleRegistry.Reset();
    LocalizationHelper.Reset();
    ClearRpcModuleRegistrars();
    SwivelPrefabConfigRPC.CoroutineHostProvider = null;

    PatchPrefix(
      AccessTools.Method(typeof(VehicleCoreApi), nameof(VehicleCoreApi.ValidateCompatibility)),
      nameof(ValidateCompatibilityPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(AssetBundleRegistry), nameof(AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle)),
      nameof(TryLoadEmbeddedBundlePrefix));
    PatchPrefix(
      AccessTools.Method(typeof(LoadValheimVehicleAssets), nameof(LoadValheimVehicleAssets.InitModuleBundle)),
      nameof(InitModuleBundlePrefix));
    PatchPrefix(
      AccessTools.Method(typeof(SwivelPrefabConfigRPC), nameof(SwivelPrefabConfigRPC.RegisterAll)),
      nameof(SwivelRpcRegisterAllPrefix));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _compatResult = true;
    _fakeEmbeddedBundle = null;

    PluginInstanceField?.SetValue(null, null);
    QuittingField?.SetValue(null, _prevQuitting);
    SwivelPrefabConfigRPC.CoroutineHostProvider = _prevCoroutineHost;
    PowerServiceRegistry.Reset();
    SwivelServiceRegistry.Reset();
    SwivelRuntimeBridgeRegistry.Reset();
    SwivelPowerConfigSync.Unsubscribe();
    SwivelTranslations.Reset();
    SwivelMechanismsPrefabs.ResetListenerForTests();
    AssetBundleRegistry.Reset();
    LocalizationHelper.Reset();
    ClearRpcModuleRegistrars();

    LoggerProvider.FallbackLogSink = _prevLogSink;
    _harness.Dispose();
  }

  private SwivelMechanismsPlugin CreatePlugin()
  {
    var go = new GameObject("SwivelMechanismsPluginHost");
    go.SetActive(false);
    var plugin = (SwivelMechanismsPlugin)RuntimeHelpers.GetUninitializedObject(typeof(SwivelMechanismsPlugin));
    _harness.Registry.RegisterComponent(go, plugin);
    var logger = BepInEx.Logging.Logger.CreateLogSource("SwivelMechanisms.Test");
    typeof(BepInEx.BaseUnityPlugin).GetField("<Logger>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, logger);
    return plugin;
  }

  [Test]
  public void MetadataAndModConfigSync_AreConfiguredCorrectly()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelMechanismsPlugin.Author, Is.EqualTo("zolantris"));
      Assert.That(SwivelMechanismsPlugin.ModName, Is.EqualTo("SwivelMechanisms"));
      Assert.That(SwivelMechanismsPlugin.ModGuid, Is.EqualTo("zolantris.SwivelMechanisms"));
      Assert.That(SwivelMechanismsPlugin.Version, Is.EqualTo("7.0.0"));
      Assert.That(SwivelMechanismsPlugin.RequiredVehicleCoreMajorVersion, Is.EqualTo(7));
    });

    var prevSync = ModConfigSyncField!.GetValue(null);
    PatchPrefix(AccessTools.PropertySetter(typeof(ConfigSync), nameof(ConfigSync.IsLocked)), nameof(Skip));
    try
    {
      ModConfigSyncField.SetValue(null, null);
      var first = SwivelMechanismsPlugin.ModConfigSync;
      var second = SwivelMechanismsPlugin.ModConfigSync;
      Assert.Multiple(() =>
      {
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.SameAs(first));
        Assert.That(first.DisplayName, Is.EqualTo(SwivelMechanismsPlugin.ModName));
        Assert.That(first.CurrentVersion, Is.EqualTo(SwivelMechanismsPlugin.Version));
        Assert.That(first.ModRequired, Is.True);
      });
    }
    finally
    {
      ModConfigSyncField.SetValue(null, prevSync);
    }
  }

  [Test]
  public void Awake_WhenVehicleCoreIncompatible_ReturnsEarlyWithoutRegisteringServices()
  {
    _compatResult = false;
    var plugin = CreatePlugin();
    var awake = typeof(SwivelMechanismsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(SwivelMechanismsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    awake.Invoke(plugin, null);

    Assert.Multiple(() =>
    {
      Assert.That(SwivelMechanismsPlugin.Instance, Is.SameAs(plugin));
      Assert.That(SwivelServiceRegistry.IsSwivelModuleActive, Is.False);
      Assert.That(SwivelRuntimeBridgeRegistry.Current, Is.Not.SameAs(SwivelRuntimeBridge.Instance));
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Is.Empty);
      Assert.That(SwivelPrefabConfigRPC.CoroutineHostProvider, Is.Null);
      Assert.That(PanelField!.GetValue(plugin), Is.Null);
    });

    // OnDestroy with nothing registered is safe and clears Instance
    onDestroy.Invoke(plugin, null);
    Assert.That(SwivelMechanismsPlugin.Instance, Is.Null);
  }

  [Test]
  public void AwakeAndOnDestroy_WiresEmbeddedBundleServicesHooksPanel_AndUnwiresCleanly()
  {
    _fakeEmbeddedBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    var plugin = CreatePlugin();
    var awake = typeof(SwivelMechanismsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(SwivelMechanismsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    awake.Invoke(plugin, null);

    Assert.Multiple(() =>
    {
      Assert.That(SwivelMechanismsPlugin.Instance, Is.SameAs(plugin));
      Assert.That(_initModuleBundleCalls, Is.EqualTo(1));
      Assert.That(_lastInitBundleName, Is.EqualTo("valheim-vehicles-swivels"));
      Assert.That(_lastInitBundle, Is.SameAs(_fakeEmbeddedBundle));
      Assert.That(SwivelServiceRegistry.IsSwivelModuleActive, Is.True);
      Assert.That(SwivelServiceRegistry.Current, Is.SameAs(SwivelService.Instance));
      Assert.That(SwivelRuntimeBridgeRegistry.Current, Is.SameAs(SwivelRuntimeBridge.Instance));
      Assert.That(SwivelPrefabConfigRPC.CoroutineHostProvider, Is.Not.Null);
      Assert.That(SwivelPrefabConfigRPC.CoroutineHostProvider!(), Is.SameAs(plugin));
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Has.Count.EqualTo(1));
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules()[0].ModuleId, Is.EqualTo(SwivelMechanismsPrefabs.Instance.ModuleId));
      Assert.That(SwivelTranslations.SwivelName, Is.EqualTo("Swivel"));
      Assert.That(PanelField!.GetValue(plugin) as SwivelUIPanelComponentIntegration, Is.Not.Null);
    });

    RPCManager.RunModuleRegistrars();
    Assert.That(_rpcRegisterCalls, Is.EqualTo(1));

    // Fire ZDO hooks registered by Awake
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(12L, 34u);
    Assert.DoesNotThrow(() => ZdoWatchController.OnLoad?.Invoke(zdo));
    Assert.DoesNotThrow(() => ZdoWatchController.OnReset?.Invoke(zdo));

    onDestroy.Invoke(plugin, null);

    Assert.Multiple(() =>
    {
      Assert.That(SwivelMechanismsPlugin.Instance, Is.Null);
      Assert.That(SwivelServiceRegistry.IsSwivelModuleActive, Is.False);
      Assert.That(SwivelRuntimeBridgeRegistry.Current, Is.Not.SameAs(SwivelRuntimeBridge.Instance));
      Assert.That(SwivelPrefabConfigRPC.CoroutineHostProvider, Is.Null);
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Is.Empty);
      Assert.That(LocalizationHelper.GetModuleTranslationSources().ContainsKey(SwivelTranslations.ModId), Is.False);
      Assert.That(PanelField!.GetValue(plugin), Is.Null);
    });

    // Second OnDestroy when already torn down and Instance belongs to another plugin leaves other Instance untouched
    var otherPlugin = CreatePlugin();
    PluginInstanceField?.SetValue(null, otherPlugin);
    Assert.DoesNotThrow(() => onDestroy.Invoke(plugin, null));
    Assert.That(SwivelMechanismsPlugin.Instance, Is.SameAs(otherPlugin));
  }

  [Test]
  public void Awake_WithNoEmbeddedBundle_SkipsInitModuleBundle_AndOnDestroyGuardsQuitting()
  {
    _fakeEmbeddedBundle = null;
    var plugin = CreatePlugin();
    var awake = typeof(SwivelMechanismsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(SwivelMechanismsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onQuit = typeof(SwivelMechanismsPlugin).GetMethod("OnApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;

    awake.Invoke(plugin, null);
    Assert.Multiple(() =>
    {
      Assert.That(_initModuleBundleCalls, Is.EqualTo(0));
      Assert.That(SwivelMechanismsPlugin.Instance, Is.SameAs(plugin));
      Assert.That(SwivelServiceRegistry.IsSwivelModuleActive, Is.True);
    });

    // Application quitting prevents OnDestroy teardown
    onQuit.Invoke(null, null);
    onDestroy.Invoke(plugin, null);
    Assert.Multiple(() =>
    {
      Assert.That(SwivelMechanismsPlugin.Instance, Is.SameAs(plugin));
      Assert.That(SwivelServiceRegistry.IsSwivelModuleActive, Is.True);
    });

    // Reset quitting flag so teardown proceeds cleanly
    QuittingField?.SetValue(null, false);
    onDestroy.Invoke(plugin, null);
    Assert.That(SwivelMechanismsPlugin.Instance, Is.Null);
  }
}
