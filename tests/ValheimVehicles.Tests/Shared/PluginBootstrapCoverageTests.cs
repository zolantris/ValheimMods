using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using ServerSync;
using UnityEngine;
using ValheimRAFT;
using ValheimVehicles;
using ValheimVehicles.SharedScripts.RailSystem.Demo;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
[NonParallelizable]
public class PluginBootstrapCoverageTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempCfgPath = string.Empty;

  private static bool _throwOnCustomTextureLoad;
  private static int _canRunLocalizationCalls;
  private static bool _isLocalizationHealthy;
  private static Action? _capturedOnVanillaPrefabs;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.pluginbootstrap.{Guid.NewGuid():N}");
    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_pb_{Guid.NewGuid():N}.cfg");
    _throwOnCustomTextureLoad = false;
    _canRunLocalizationCalls = 0;
    _isLocalizationHealthy = false;
    _capturedOnVanillaPrefabs = null;
    PowerRuntimeHost.Reset();
    var vcType = typeof(ConfigSync).Assembly.GetType("ServerSync.VersionCheck");
    if (vcType?.TypeInitializer != null)
    {
      _harmony.Patch(vcType.TypeInitializer, prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
    }
    if (typeof(ConfigSync).TypeInitializer != null)
    {
      _harmony.Patch(typeof(ConfigSync).TypeInitializer, prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
    }
    if (typeof(ValheimRaftPlugin).TypeInitializer != null)
    {
      _harmony.Patch(typeof(ValheimRaftPlugin).TypeInitializer, prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
    }
    if (typeof(Jotunn.Managers.PrefabManager).TypeInitializer != null)
    {
      _harmony.Patch(typeof(Jotunn.Managers.PrefabManager).TypeInitializer, prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
    }
  }

  private static bool Skip() => false;
  private static bool ReturnFalse(ref bool __result) { __result = false; return false; }
  private static bool CustomTextureGroupLoadPrefix(ref global::ValheimVehicles.Injections.CustomTextureGroup? __result)
  {
    if (_throwOnCustomTextureLoad) throw new InvalidOperationException("Simulated texture load failure");
    __result = null;
    return false;
  }
  private static bool CanRunLocalizationSeq(ref bool __result)
  {
    _canRunLocalizationCalls++;
    __result = _canRunLocalizationCalls >= 2;
    return false;
  }
  private static bool GetIsLocalizationHealthy(ref bool __result)
  {
    __result = _isLocalizationHealthy;
    return false;
  }
  private static bool ReturnCmdManagerInstance(ref Jotunn.Managers.CommandManager __result)
  {
    __result = _cmdMgrInst!;
    return false;
  }
  private static bool ReturnDefaultIntegrationConfig(ref global::DynamicLocations.Structs.IntegrationConfig __result)
  {
    __result = default;
    return false;
  }
  private static bool CaptureOnVanillaPrefabs(Action __0)
  {
    _capturedOnVanillaPrefabs = __0;
    return false;
  }
  private static Jotunn.Managers.CommandManager? _cmdMgrInst;

  [TearDown]
  public void TearDown()
  {
    PowerRuntimeHost.Reset();
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath)) File.Delete(_tempCfgPath);
  }

  [Test]
  public void RailTestPowerHarness_CoversNullFactoryOutageAndSimulatedFlow()
  {
    var go = new GameObject("Harness");
    var harness = go.AddComponent<RailTestPowerHarness>();

    // Without factory registered, gracefully reports no active power
    var start = typeof(RailTestPowerHarness).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var update = typeof(RailTestPowerHarness).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!;
    start.Invoke(harness, null);
    Assert.That(harness.HasActivePower, Is.False);
    Assert.That(harness.AvailableEnergy, Is.EqualTo(0f));
    Assert.That(harness.GetAvailable("net"), Is.EqualTo(0f));
    Assert.That(harness.Consume("net", 10f), Is.EqualTo(0f));
    update.Invoke(harness, null);

    // With fake simulation registered
    var fakeSim = new FakeRailPowerSim(100f);
    PowerRuntimeHost.RailPowerHarnessFactory = () => fakeSim;
    start.Invoke(harness, null);
    Assert.That(harness.HasActivePower, Is.True);
    Assert.That(harness.AvailableEnergy, Is.EqualTo(100f));
    update.Invoke(harness, null);
    Assert.That(harness.Consume("net", 25f), Is.EqualTo(25f));
    Assert.That(harness.AvailableEnergy, Is.EqualTo(75f));

    harness.SimulatePowerOutage = true;
    Assert.That(harness.HasActivePower, Is.False);
    Assert.That(harness.Consume("net", 10f), Is.EqualTo(0f));
    update.Invoke(harness, null);
  }

  [Test]
  public void ValheimVehiclesPlugin_CreateConfig_DoesNotRequirePowerSystemConfig()
  {
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    var sync = ValheimMods.TestKit.ServerSyncTestHelper.CreateHeadlessConfigSync("VehicleCore");
    _harmony.Patch(
      AccessTools.Method(typeof(global::ValheimVehicles.BepInExConfig.PatchConfig), "CheckForGizmoMod"),
      prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
    var hasCreatedField = typeof(ValheimVehiclesPlugin).GetField("HasCreatedConfig", BindingFlags.Static | BindingFlags.NonPublic)!;
    var boundKeysField = typeof(global::Zolantris.ModUtils.BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    var boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    var prevKeys = new List<string>(boundKeys);
    var prev = (bool)hasCreatedField.GetValue(null)!;
    try
    {
      boundKeys.Clear();
      hasCreatedField.SetValue(null, false);
      ValheimVehiclesPlugin.CreateConfigFromValheimRAFTPluginConfig(sync, cfg);
      Assert.That((bool)hasCreatedField.GetValue(null)!, Is.True);
      Assert.That(cfg.Keys, Is.Not.Empty);
      // Verify PowerSystem section is NOT bound by VehicleCore anymore
      foreach (var key in cfg.Keys)
      {
        Assert.That(key.Section, Is.Not.EqualTo("PowerSystem"));
      }
      // Second call short-circuits cleanly
      ValheimVehiclesPlugin.CreateConfigFromValheimRAFTPluginConfig(sync, cfg);
    }
    finally
    {
      hasCreatedField.SetValue(null, prev);
      boundKeys.Clear();
      foreach (var k in prevKeys) boundKeys.Add(k);
    }
  }

  [Test]
  public void ValheimRaftPlugin_MetadataAndQuitGuardedOnDestroy()
  {
    Assert.That(ValheimRaftPlugin.ModGuid, Is.EqualTo("zolantris.ValheimRAFT"));
    Assert.That(ValheimRaftPlugin.GetPluginName(), Is.EqualTo("ValheimRAFT"));
    Assert.That(ValheimRaftPlugin.GetPluginVersion(), Is.Not.Empty);

    var go = new GameObject("RaftPlugin");
    go.SetActive(false);
    var plugin = (ValheimRaftPlugin)RuntimeHelpers.GetUninitializedObject(typeof(ValheimRaftPlugin));
    _unity.Registry.RegisterComponent(go, plugin);
    var quittingField = typeof(ValheimRaftPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;
    var onDestroy = typeof(ValheimRaftPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var prevQuitting = (bool)quittingField.GetValue(null)!;
    try
    {
      quittingField.SetValue(null, true);
      Assert.DoesNotThrow(() => onDestroy.Invoke(plugin, null));

      // Also cover Awake/Start/OnDestroy/AddModSupport/RegisterVehicleConsoleCommands/AddPhysicsSettings/LoadCustomTextures/AddCustomItemsAndPieces
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Providers.ProviderInitializers), nameof(global::ValheimVehicles.Providers.ProviderInitializers.InitProviders)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Compat.ValheimRAFT_API), nameof(global::ValheimVehicles.Compat.ValheimRAFT_API.RegisterHost)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Prefabs.PrefabRegistryController), nameof(global::ValheimVehicles.Prefabs.PrefabRegistryController.InitValheimVehiclesAssetBundle)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Prefabs.PrefabRegistryController), nameof(global::ValheimVehicles.Prefabs.PrefabRegistryController.Initialize)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Prefabs.PrefabRegistryController), nameof(global::ValheimVehicles.Prefabs.PrefabRegistryController.InitAfterVanillaItemsAndPrefabsAreAvailable)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(ValheimVehiclesPlugin), nameof(ValheimVehiclesPlugin.CreateConfigFromValheimRAFTPluginConfig)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Controllers.PatchController), nameof(global::ValheimVehicles.Controllers.PatchController.Apply)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Controllers.PatchController), nameof(global::ValheimVehicles.Controllers.PatchController.UnpatchSelf)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::Zolantris.ModUtils.LayerHelpers), nameof(global::Zolantris.ModUtils.LayerHelpers.PrintAllLayers)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnOneInt)));
      _harmony.Patch(AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreLayerCollision), [typeof(int), typeof(int), typeof(bool)]), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(Physics), nameof(Physics.GetIgnoreLayerCollision)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnFalse)));
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.ModSupport.VehicleZDOWatcherDelegate), nameof(global::ValheimVehicles.ModSupport.VehicleZDOWatcherDelegate.RegisterToZdoManager)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(ValheimVehiclesPlugin), "Awake"), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(ValheimVehiclesPlugin), "OnEnable"), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.PropertyGetter(typeof(BepInEx.BaseUnityPlugin), "Logger"), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnNull)));
      _harmony.Patch(AccessTools.PropertyGetter(typeof(BepInEx.BaseUnityPlugin), "Config"), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnNull)));
      _harmony.Patch(AccessTools.Method(typeof(Jotunn.Managers.CommandManager), nameof(Jotunn.Managers.CommandManager.AddConsoleCommand)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(Jotunn.Utils.BepInExUtils), nameof(Jotunn.Utils.BepInExUtils.GetSourceModMetadata)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnNull)));
      _harmony.Patch(AccessTools.Method(typeof(Jotunn.Managers.PrefabManager), "add_OnVanillaPrefabsAvailable"), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(CaptureOnVanillaPrefabs)));
      var cmdMgrType = typeof(Jotunn.Managers.CommandManager);
      if (cmdMgrType.TypeInitializer != null) _harmony.Patch(cmdMgrType.TypeInitializer, prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _cmdMgrInst = (Jotunn.Managers.CommandManager)RuntimeHelpers.GetUninitializedObject(cmdMgrType);
      _harmony.Patch(AccessTools.PropertyGetter(cmdMgrType, nameof(Jotunn.Managers.CommandManager.Instance)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnCmdManagerInstance)));
      _harmony.Patch(AccessTools.Method(typeof(global::DynamicLocations.API.DynamicLoginIntegration), nameof(global::DynamicLocations.API.DynamicLoginIntegration.CreateConfig)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnDefaultIntegrationConfig)));
      _harmony.Patch(AccessTools.Method(typeof(global::DynamicLocations.Controllers.LoginAPIController), nameof(global::DynamicLocations.Controllers.LoginAPIController.AddLoginApiIntegration)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::Zolantris.ModUtils.BepInExAutoDoc.BepInExConfigAutoDoc), nameof(global::Zolantris.ModUtils.BepInExAutoDoc.BepInExConfigAutoDoc.Generate)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Injections.CustomTextureGroup), nameof(global::ValheimVehicles.Injections.CustomTextureGroup.Load)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(CustomTextureGroupLoadPrefix)));
      _harmony.Patch(AccessTools.PropertySetter(typeof(Texture), nameof(Texture.wrapMode)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.PropertySetter(typeof(Texture), nameof(Texture.filterMode)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
      _harmony.Patch(AccessTools.PropertyGetter(typeof(UnityEngine.Rendering.GraphicsSettings), nameof(UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnNull)));

      var assetsType = typeof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets);
      string[] texFields =
      [
        nameof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets.sailTexture),
        nameof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets.sailTextureNormal),
        nameof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets.patternChecker),
        nameof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets.patternDot),
        nameof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets.patternDot2),
        nameof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets.patternStripe),
        nameof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets.logoPirateSkull),
        nameof(global::ValheimVehicles.Prefabs.LoadValheimRaftAssets.logoStag)
      ];
      var savedTex = new object?[texFields.Length];
      for (var i = 0; i < texFields.Length; i++)
      {
        var f = assetsType.GetField(texFields[i], BindingFlags.Static | BindingFlags.Public)!;
        savedTex[i] = f.GetValue(null);
        f.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(Texture2D)));
      }
      try
      {
        typeof(ValheimRaftPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.Public)!.Invoke(plugin, null);
        Assert.That(_capturedOnVanillaPrefabs, Is.Not.Null);
        _capturedOnVanillaPrefabs!(); // executes LoadCustomTextures()
        Assert.That(global::ValheimVehicles.Injections.CustomTextureGroup.Get("Sails")!.Textures, Has.Count.EqualTo(1));
        Assert.That(global::ValheimVehicles.Injections.CustomTextureGroup.Get("Patterns")!.Textures, Has.Count.EqualTo(4));
        Assert.That(global::ValheimVehicles.Injections.CustomTextureGroup.Get("Logos")!.Textures, Has.Count.EqualTo(2));

        // Cover LoadCustomTextures catch block
        _throwOnCustomTextureLoad = true;
        Assert.DoesNotThrow(() => typeof(ValheimRaftPlugin).GetMethod("LoadCustomTextures", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, null));
        _throwOnCustomTextureLoad = false;

        typeof(ValheimRaftPlugin).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, null);
        quittingField.SetValue(null, false);
        onDestroy.Invoke(plugin, null);
      }
      finally
      {
        global::ValheimVehicles.Injections.CustomTextureGroup.ClearGroups();
        for (var i = 0; i < texFields.Length; i++)
        {
          assetsType.GetField(texFields[i], BindingFlags.Static | BindingFlags.Public)!.SetValue(null, savedTex[i]);
        }
        _cmdMgrInst = null;
      }
    }
    finally
    {
      quittingField.SetValue(null, prevQuitting);
    }
  }

  [Test]
  public void ValheimVehiclesPlugin_Lifecycle_CoversAwakeOnEnableOnDisableAndLanguage()
  {
    _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.Prefabs.PrefabRegistryController), nameof(global::ValheimVehicles.Prefabs.PrefabRegistryController.InitValheimVehiclesAssetBundle)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
    _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.ValheimVehicles.Integrations.TMPProHelpers), nameof(global::ValheimVehicles.ValheimVehicles.Integrations.TMPProHelpers.Init)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
    _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.SharedScripts.ModTranslations), nameof(global::ValheimVehicles.SharedScripts.ModTranslations.ForceUpdateTranslations)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));
    _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.SharedScripts.ModTranslations), nameof(global::ValheimVehicles.SharedScripts.ModTranslations.IsHealthy)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(GetIsLocalizationHealthy)));
    _harmony.Patch(AccessTools.Method(typeof(global::ValheimVehicles.SharedScripts.ModTranslations), nameof(global::ValheimVehicles.SharedScripts.ModTranslations.CanRunLocalization)), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(CanRunLocalizationSeq)));
    _harmony.Patch(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StopCoroutine), [typeof(Coroutine)]), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(Skip)));

    _harmony.Patch(AccessTools.PropertyGetter(typeof(BepInEx.BaseUnityPlugin), "Logger"), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnNull)));
    _harmony.Patch(AccessTools.PropertyGetter(typeof(BepInEx.BaseUnityPlugin), "Config"), prefix: new HarmonyMethod(typeof(PluginBootstrapCoverageTests), nameof(ReturnNull)));

    var go = new GameObject("VVPluginGo");
    go.SetActive(false);
    var plugin = (ValheimVehiclesPlugin)RuntimeHelpers.GetUninitializedObject(typeof(ValheimVehiclesPlugin));
    _unity.Registry.RegisterComponent(go, plugin);
    typeof(ValheimVehiclesPlugin).GetField("_languageRetry", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(plugin, null);
    var hasRunField = typeof(ValheimVehiclesPlugin).GetField("HasRunSetup", BindingFlags.Static | BindingFlags.Public)!;
    var mapPinField = typeof(ValheimVehiclesPlugin).GetField("_mapPinSync", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var prevRun = (bool)hasRunField.GetValue(null)!;
    var locType = AccessTools.TypeByName("Localization");
    var locInstField = locType != null
      ? (AccessTools.Field(locType, "m_instance") ?? AccessTools.Field(locType, "<instance>k__BackingField"))
      : null;
    var prevLoc = locInstField?.GetValue(null);
    try
    {
      hasRunField.SetValue(null, false);
      typeof(ValheimVehiclesPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, null);
      Assert.That(ValheimVehiclesPlugin.Instance, Is.SameAs(plugin));
      typeof(ValheimVehiclesPlugin).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, null);
      Assert.That((bool)hasRunField.GetValue(null)!, Is.True);
      plugin.Setup(); // second call short-circuits
      var routine = (System.Collections.IEnumerator)typeof(ValheimVehiclesPlugin).GetMethod("UpdateTranslationsRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, null)!;
      var steps = 0;
      while (steps++ < 10 && routine.MoveNext()) { }
      Assert.That(_canRunLocalizationCalls, Is.GreaterThanOrEqualTo(2));

      // Cover both unhealthy (Retry) and healthy (Reset) branches of OnLanguageChanged
      var onLangChanged = typeof(ValheimVehiclesPlugin).GetMethod("OnLanguageChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
      _isLocalizationHealthy = false;
      onLangChanged.Invoke(plugin, null);
      _isLocalizationHealthy = true;
      onLangChanged.Invoke(plugin, null);

      // Cover OnDisable cleanup branches (translationRoutine StopCoroutine + _mapPinSync Destroy + Localization unsubscribe)
      var routineField = typeof(ValheimVehiclesPlugin).GetField("translationRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!;
      routineField.SetValue(plugin, RuntimeHelpers.GetUninitializedObject(typeof(Coroutine)));
      Assert.That(mapPinField.GetValue(plugin), Is.Not.Null);
      if (locType != null && locInstField != null)
      {
        locInstField.SetValue(null, RuntimeHelpers.GetUninitializedObject(locType));
      }
      typeof(ValheimVehiclesPlugin).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, null);
      Assert.That(routineField.GetValue(plugin), Is.Null);
      Assert.That((bool)hasRunField.GetValue(null)!, Is.False);
    }
    finally
    {
      locInstField?.SetValue(null, prevLoc);
      hasRunField.SetValue(null, prevRun);
    }
  }

  private static bool ReturnNull(ref object? __result) { __result = null; return false; }
  private static bool ReturnOneInt(ref int __result) { __result = 1; return false; }
  private static bool ReturnTrue(ref bool __result) { __result = true; return false; }

  private sealed class FakeRailPowerSim : IRailPowerHarnessSimulation
  {
    private float _energy;
    public FakeRailPowerSim(float energy) { _energy = energy; }
    public bool HasStorage => true;
    public float AvailableEnergy => _energy;
    public void BindSceneObjects(string networkId, float sourceOutputPerSecond, float storageCapacity, float storageEnergy) { }
    public float Step(float deltaTime, float sourceOutputPerSecond, float storageCapacity) => _energy;
    public float Consume(float amount)
    {
      var taken = Mathf.Min(_energy, amount);
      _energy -= taken;
      return taken;
    }
  }
}
