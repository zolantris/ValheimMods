using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using ServerSync;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.U2D;
using ValheimVehicles;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations;
using ValheimVehicles.ModSupport;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Providers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Integrations;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
[NonParallelizable]
public class VehicleCorePluginBootstrapTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempCfgPath = string.Empty;

  // Test-controlled Harmony stub state (reset in SetUp/TearDown)
  private static ConfigFile? _stubPluginConfig;
  private static ManualLogSource? _stubPluginLogger;
  private static bool _throwOnLegacyMigrate;
  private static int _initProvidersCalls;
  private static int _initBundleCalls;
  private static int _patchApplyCalls;
  private static string? _lastPatchApplyGuid;
  private static int _patchUnpatchCalls;
  private static int _zdoRegisterCalls;
  private static int _dynamicLoginAddCalls;
  private static int _prefabInitCalls;
  private static int _prefabInitAfterVanillaCalls;
  private static string? _lastPrefabInitPackageId;
  private static Action? _capturedOnVanillaPrefabs;
  private static RenderPipelineAsset? _stubRenderPipeline;
  private static CommandManager? _stubCmdManager;
  private static readonly List<ConsoleCommand> AddedConsoleCommands = new();
  private static readonly List<(int LayerA, int LayerB, bool Ignore)> LayerCollisionWrites = new();
  private static readonly Dictionary<string, int> FakeLayerIndices = new(StringComparer.Ordinal);
  private static int _canRunLocalizationCalls;
  private static bool _isLocalizationHealthy;
  private static PrefabManager? _stubPrefabManager;
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly Dictionary<string, GameObject> LoadedBundleAssets = new(StringComparer.Ordinal);
  private static Sprite? _stubDirtSprite;
  private static int _fixCollisionCalls;
  private static int _fixSnapPointsCalls;
  private static readonly List<Vector3> UpdateSnapPointScales = new();
  private static int _addNetViewCalls;
  private static readonly List<int> SetWearNTearMaterialTypes = new();
  private static bool _addPieceReturnValue = true;

  // Saved global state
  private IRaftVehicleService _prevRaftService = null!;
  private bool _prevHasRunSetup;
  private bool _prevHasCreatedConfig;
  private bool _prevIsQuitting;
  private bool _prevHasBootstrapped;
  private ConfigSync? _prevModConfigSync;
  private ValheimVehiclesPlugin? _prevPluginInstance;
  private AssetBundle? _prevVehicleBundle;
  private SpriteAtlas? _prevVehicleSprites;
  private Piece? _prevStoneFloorPiece;
  private List<string> _prevBoundKeys = new();

  // Saved config entries
  private ConfigEntry<bool>? _prevHudAnchorText;
  private ConfigEntry<int>? _prevHudAnchorTimer;
  private ConfigEntry<int>? _prevHudAnchorSize;
  private ConfigFile? _prevPropulsionConfigFile;
  private ConfigEntry<bool>? _prevAllowSailCollisions;
  private ConfigEntry<int>? _prevCustomSailRenderQueue;
  private ConfigEntry<VehiclePhysicsMode>? _prevDefaultPhysicsMode;
  private ConfigEntry<bool>? _prevAllowFlight;
  private ConfigEntry<float>? _prevVehicleLandTurnSpeed;

  private static readonly FieldInfo HasCreatedConfigField =
    typeof(ValheimVehiclesPlugin).GetField("HasCreatedConfig", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo IsQuittingField =
    typeof(ValheimVehiclesPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo HasBootstrappedField =
    typeof(ValheimVehiclesPlugin).GetField("_hasBootstrappedCore", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo InstanceBackingField =
    typeof(ValheimVehiclesPlugin).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo BoundKeysField =
    typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PropulsionConfigPropBacking =
    typeof(PropulsionConfig).GetField("<Config>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo AwakeMethod =
    typeof(ValheimVehiclesPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo OnEnableMethod =
    typeof(ValheimVehiclesPlugin).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo OnDisableMethod =
    typeof(ValheimVehiclesPlugin).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo OnDestroyMethod =
    typeof(ValheimVehiclesPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo OnQuittingMethod =
    typeof(ValheimVehiclesPlugin).GetMethod("OnApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly MethodInfo UpdateTranslationsMethod =
    typeof(ValheimVehiclesPlugin).GetMethod("UpdateTranslationsRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo OnLanguageChangedMethod =
    typeof(ValheimVehiclesPlugin).GetMethod("OnLanguageChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo AddPhysicsSettingsMethod =
    typeof(ValheimVehiclesPlugin).GetMethod("AddPhysicsSettings", BindingFlags.Static | BindingFlags.NonPublic)!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.vehiclecore.bootstrap.{Guid.NewGuid():N}");
    _tempCfgPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vv_core_bs_{Guid.NewGuid():N}.cfg");

    // Snapshot static state
    _prevRaftService = RaftServiceRegistry.Current;
    _prevHasRunSetup = ValheimVehiclesPlugin.HasRunSetup;
    _prevHasCreatedConfig = (bool)HasCreatedConfigField.GetValue(null)!;
    _prevIsQuitting = (bool)IsQuittingField.GetValue(null)!;
    _prevHasBootstrapped = (bool)HasBootstrappedField.GetValue(null)!;
    _prevModConfigSync = ValheimVehiclesPlugin.ModConfigSync;
    _prevPluginInstance = ValheimVehiclesPlugin.Instance;
    _prevVehicleBundle = LoadValheimVehicleAssets._bundle;
    _prevVehicleSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevStoneFloorPiece = LoadValheimAssets.stoneFloorPiece;
    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    _prevBoundKeys = new List<string>(boundKeys);

    _prevHudAnchorText = HudConfig.HudAnchorTextAboveAnchors;
    _prevHudAnchorTimer = HudConfig.HudAnchorMessageTimer;
    _prevHudAnchorSize = HudConfig.HudAnchorTextSize;
    _prevPropulsionConfigFile = PropulsionConfig.Config;
    _prevAllowSailCollisions = PropulsionConfig.AllowSailCollisions;
    _prevCustomSailRenderQueue = PropulsionConfig.CustomSailRenderQueue;
    _prevDefaultPhysicsMode = PropulsionConfig.DefaultPhysicsMode;
    _prevAllowFlight = PropulsionConfig.AllowFlight;
    _prevVehicleLandTurnSpeed = PropulsionConfig.VehicleLandTurnSpeed;

    ResetStubCounters();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (_, _) => { };

    // Guard singleton static constructors that touch native Unity/BepInEx state
    var vcType = typeof(ConfigSync).Assembly.GetType("ServerSync.VersionCheck");
    PatchPrefix(vcType?.TypeInitializer, nameof(Skip));
    PatchPrefix(typeof(ConfigSync).TypeInitializer, nameof(Skip));
    PatchPrefix(typeof(ConfigSync).GetConstructor([typeof(string)]), nameof(StubConfigSyncCtor));
    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(Skip));
    PatchPrefix(typeof(CommandManager).TypeInitializer, nameof(Skip));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(Skip));

    _stubCmdManager = (CommandManager)RuntimeHelpers.GetUninitializedObject(typeof(CommandManager));
    _stubPrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));

    InitDefaultFakeLayers();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    // Restore static state
    RaftServiceRegistry.Register(_prevRaftService);
    ValheimVehiclesPlugin.HasRunSetup = _prevHasRunSetup;
    HasCreatedConfigField.SetValue(null, _prevHasCreatedConfig);
    IsQuittingField.SetValue(null, _prevIsQuitting);
    HasBootstrappedField.SetValue(null, _prevHasBootstrapped);
    ValheimVehiclesPlugin.ModConfigSync = _prevModConfigSync!;
    InstanceBackingField.SetValue(null, _prevPluginInstance);
    LoadValheimVehicleAssets._bundle = _prevVehicleBundle!;
    LoadValheimVehicleAssets.VehicleSprites = _prevVehicleSprites!;
    LoadValheimAssets.stoneFloorPiece = _prevStoneFloorPiece!;

    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    boundKeys.Clear();
    foreach (var key in _prevBoundKeys)
    {
      boundKeys.Add(key);
    }

    HudConfig.HudAnchorTextAboveAnchors = _prevHudAnchorText!;
    HudConfig.HudAnchorMessageTimer = _prevHudAnchorTimer!;
    HudConfig.HudAnchorTextSize = _prevHudAnchorSize!;
    PropulsionConfigPropBacking.SetValue(null, _prevPropulsionConfigFile);
    PropulsionConfig.AllowSailCollisions = _prevAllowSailCollisions!;
    PropulsionConfig.CustomSailRenderQueue = _prevCustomSailRenderQueue!;
    PropulsionConfig.DefaultPhysicsMode = _prevDefaultPhysicsMode!;
    PropulsionConfig.AllowFlight = _prevAllowFlight!;
    PropulsionConfig.VehicleLandTurnSpeed = _prevVehicleLandTurnSpeed!;

    LoggerProvider.ResetForTesting();
    ResetStubCounters();

    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && System.IO.File.Exists(_tempCfgPath))
    {
      System.IO.File.Delete(_tempCfgPath);
    }
  }

  private static void ResetStubCounters()
  {
    _stubPluginConfig = null;
    _stubPluginLogger = null;
    _throwOnLegacyMigrate = false;
    _initProvidersCalls = 0;
    _initBundleCalls = 0;
    _patchApplyCalls = 0;
    _lastPatchApplyGuid = null;
    _patchUnpatchCalls = 0;
    _zdoRegisterCalls = 0;
    _dynamicLoginAddCalls = 0;
    _prefabInitCalls = 0;
    _prefabInitAfterVanillaCalls = 0;
    _lastPrefabInitPackageId = null;
    _capturedOnVanillaPrefabs = null;
    _stubRenderPipeline = null;
    _stubCmdManager = null;
    AddedConsoleCommands.Clear();
    LayerCollisionWrites.Clear();
    FakeLayerIndices.Clear();
    _canRunLocalizationCalls = 0;
    _isLocalizationHealthy = false;
    _stubPrefabManager = null;
    AddedPieces.Clear();
    LoadedBundleAssets.Clear();
    _stubDirtSprite = null;
    _fixCollisionCalls = 0;
    _fixSnapPointsCalls = 0;
    UpdateSnapPointScales.Clear();
    _addNetViewCalls = 0;
    SetWearNTearMaterialTypes.Clear();
    _addPieceReturnValue = true;
  }

  private static void InitDefaultFakeLayers()
  {
    FakeLayerIndices["Default"] = 0;
    FakeLayerIndices["Default_small"] = 8;
    FakeLayerIndices["character"] = 9;
    FakeLayerIndices["piece"] = 10;
    FakeLayerIndices["character_net"] = 11;
    FakeLayerIndices["character_ghost"] = 12;
    FakeLayerIndices["character_noenv"] = 13;
    FakeLayerIndices["weapon"] = 14;
    FakeLayerIndices["blocker"] = 15;
    FakeLayerIndices["pathblocker"] = 16;
    FakeLayerIndices["viewblock"] = 17;
    FakeLayerIndices["smoke"] = 18;
    FakeLayerIndices["vehicle"] = 28;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleCorePluginBootstrapTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleCorePluginBootstrapTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleCorePluginBootstrapTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }

    yield return new CodeInstruction(OpCodes.Ret);
  }

  private sealed class FakeRenderPipelineAsset : RenderPipelineAsset
  {
    protected override RenderPipeline CreatePipeline() => null!;
  }

  private void PatchPluginBootstrapBoundaries()
  {
    PatchPrefix(AccessTools.PropertyGetter(typeof(BepInEx.BaseUnityPlugin), "Config"), nameof(GetStubConfig));
    PatchPrefix(AccessTools.PropertyGetter(typeof(BepInEx.BaseUnityPlugin), "Logger"), nameof(GetStubLogger));
    PatchPrefix(AccessTools.Method(typeof(ProviderInitializers), nameof(ProviderInitializers.InitProviders)), nameof(TrackInitProviders));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.InitValheimVehiclesAssetBundle)), nameof(TrackInitBundle));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.Initialize)), nameof(TrackPrefabInit));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.InitAfterVanillaItemsAndPrefabsAreAvailable)), nameof(TrackPrefabInitAfterVanilla));
    PatchPrefix(AccessTools.Method(typeof(PatchController), nameof(PatchController.Apply)), nameof(TrackPatchApply));
    PatchPrefix(AccessTools.Method(typeof(PatchController), nameof(PatchController.UnpatchSelf)), nameof(TrackPatchUnpatch));
    PatchPrefix(AccessTools.Method(typeof(LayerHelpers), nameof(LayerHelpers.PrintAllLayers)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer)), nameof(GetFakeLayerIndex));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreLayerCollision), [typeof(int), typeof(int), typeof(bool)]), nameof(RecordIgnoreLayerCollision));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.GetIgnoreLayerCollision)), nameof(ReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(VehicleZDOWatcherDelegate), nameof(VehicleZDOWatcherDelegate.RegisterToZdoManager)), nameof(TrackZdoRegister));
    PatchPrefix(AccessTools.Method(typeof(TMPProHelpers), nameof(TMPProHelpers.Init)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateSectionsFromValheimRaft)), nameof(MaybeThrowLegacyMigrate));
    PatchPrefix(AccessTools.Method(typeof(PatchConfig), "CheckForGizmoMod"), nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(CommandManager), nameof(CommandManager.Instance)), nameof(GetStubCommandManager));
    PatchPrefix(AccessTools.Method(typeof(CommandManager), nameof(CommandManager.AddConsoleCommand)), nameof(RecordConsoleCommand));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), "add_OnVanillaPrefabsAvailable"), nameof(CaptureOnVanillaPrefabs));
    PatchPrefix(AccessTools.Method(typeof(global::DynamicLocations.API.DynamicLoginIntegration), nameof(global::DynamicLocations.API.DynamicLoginIntegration.CreateConfig)), nameof(ReturnDefaultIntegrationConfig));
    PatchPrefix(AccessTools.Method(typeof(global::DynamicLocations.Controllers.LoginAPIController), nameof(global::DynamicLocations.Controllers.LoginAPIController.AddLoginApiIntegration)), nameof(TrackDynamicLoginAdd));
    PatchPrefix(AccessTools.PropertyGetter(typeof(GraphicsSettings), nameof(GraphicsSettings.defaultRenderPipeline)), nameof(GetStubRenderPipeline));
    PatchPrefix(AccessTools.Method(typeof(Jotunn.Utils.BepInExUtils), nameof(Jotunn.Utils.BepInExUtils.GetSourceModMetadata)), nameof(ReturnNull));
    PatchPrefix(AccessTools.Method(typeof(Application), "add_quitting"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Application), "remove_quitting"), nameof(Skip));
  }

  private static void SetFakeCachedPtr(UnityEngine.Object obj, int ptrValue = 1)
  {
    typeof(UnityEngine.Object)
      .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(obj, new IntPtr(ptrValue));
  }

  // ---- Harmony prefixes ----

  private static bool Skip() => false;
  private static bool StubConfigSyncCtor(ConfigSync __instance, string __0)
  {
    var t = typeof(ConfigSync);
    t.GetField("Name", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(__instance, __0);
    t.GetField("allConfigs", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(__instance, Activator.CreateInstance(t.GetField("allConfigs", BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType));
    t.GetField("allCustomValues", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(__instance, Activator.CreateInstance(t.GetField("allCustomValues", BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType));
    t.GetField("configValueCache", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(__instance, Activator.CreateInstance(t.GetField("configValueCache", BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType));
    t.GetField("cacheExpirations", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(__instance, Activator.CreateInstance(t.GetField("cacheExpirations", BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType));
    return false;
  }
  private static bool ReturnNull(ref object? __result) { __result = null; return false; }
  private static bool ReturnFalse(ref bool __result) { __result = false; return false; }
  private static bool GetStubConfig(ref ConfigFile? __result) { __result = _stubPluginConfig; return false; }
  private static bool GetStubLogger(ref ManualLogSource? __result) { __result = _stubPluginLogger; return false; }
  private static bool TrackInitProviders() { _initProvidersCalls++; return false; }
  private static bool TrackInitBundle() { _initBundleCalls++; return false; }
  private static bool TrackPrefabInit(ConfigFile __0, string __1, string __2)
  {
    _prefabInitCalls++;
    _lastPrefabInitPackageId = __1;
    return false;
  }
  private static bool TrackPrefabInitAfterVanilla() { _prefabInitAfterVanillaCalls++; return false; }
  private static bool TrackPatchApply(string __0) { _patchApplyCalls++; _lastPatchApplyGuid = __0; return false; }
  private static bool TrackPatchUnpatch() { _patchUnpatchCalls++; return false; }
  private static bool TrackZdoRegister() { _zdoRegisterCalls++; return false; }
  private static bool TrackDynamicLoginAdd() { _dynamicLoginAddCalls++; return false; }
  private static bool GetStubCommandManager(ref CommandManager __result) { __result = _stubCmdManager!; return false; }
  private static bool RecordConsoleCommand(ConsoleCommand __0) { AddedConsoleCommands.Add(__0); return false; }
  private static bool CaptureOnVanillaPrefabs(Action __0) { _capturedOnVanillaPrefabs = __0; return false; }
  private static bool ReturnDefaultIntegrationConfig(ref global::DynamicLocations.Structs.IntegrationConfig __result) { __result = default; return false; }
  private static bool GetStubRenderPipeline(ref RenderPipelineAsset? __result) { __result = _stubRenderPipeline; return false; }
  private static bool GetFakeLayerIndex(string __0, ref int __result)
  {
    __result = FakeLayerIndices.TryGetValue(__0, out var idx) ? idx : -1;
    return false;
  }
  private static bool RecordIgnoreLayerCollision(int __0, int __1, bool __2)
  {
    LayerCollisionWrites.Add((__0, __1, __2));
    return false;
  }
  private static bool MaybeThrowLegacyMigrate(ref int __result)
  {
    if (_throwOnLegacyMigrate)
    {
      throw new InvalidOperationException("Simulated legacy config migration error");
    }

    __result = 0;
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
  private static bool GetStubPrefabManager(ref PrefabManager __result) { __result = _stubPrefabManager!; return false; }
  private static bool StubCreateClonedPrefab(string __0, GameObject __1, ref GameObject __result)
  {
    var clone = new GameObject(__0);
    __result = clone;
    return false;
  }
  private static bool StubAssetBundleLoadAsset(string __0, Type __1, ref UnityEngine.Object? __result)
  {
    __result = LoadedBundleAssets.TryGetValue(__0, out var go) ? go : null;
    return false;
  }
  private static bool StubSpriteAtlasGetSprite(string __0, ref Sprite? __result)
  {
    __result = _stubDirtSprite;
    return false;
  }
  private static bool StubAddNetViewWithPersistence(GameObject __0, ref ZNetView __result)
  {
    _addNetViewCalls++;
    __result = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    return false;
  }
  private static readonly FieldInfo WearNTearHaveRoofField =
    AccessTools.Field(typeof(WearNTear), "m_haveRoof")!;

  private static bool StubSetWearNTear(GameObject __0, int __1, ref WearNTear __result)
  {
    SetWearNTearMaterialTypes.Add(__1);
    var wnt = __0.AddComponent<WearNTear>();
    WearNTearHaveRoofField.SetValue(wnt, true);
    __result = wnt;
    return false;
  }
  private static bool TrackFixCollisionLayers() { _fixCollisionCalls++; return false; }
  private static bool TrackFixSnapPoints() { _fixSnapPointsCalls++; return false; }
  private static bool TrackUpdateSnapPoints(GameObject __0, Vector3 __1)
  {
    UpdateSnapPointScales.Add(__1);
    return false;
  }
  private static bool StubAddPiece(CustomPiece __0, ref bool __result)
  {
    AddedPieces.Add(__0);
    __result = _addPieceReturnValue;
    return false;
  }
  private static bool StubGetPieceTableName(ref string __result) { __result = "VehicleHammerTable"; return false; }
  private static bool StubSetCategoryName(string __0, ref string __result) { __result = __0; return false; }
  private static bool StubGetPluginInfo(ref BepInEx.PluginInfo __result)
  {
    var info = (BepInEx.PluginInfo)RuntimeHelpers.GetUninitializedObject(typeof(BepInEx.PluginInfo));
    typeof(BepInEx.PluginInfo)
      .GetField("<Metadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(info, new BepInEx.BepInPlugin("valheimvehicles.tests", "ValheimVehiclesTests", "1.0.0"));
    __result = info;
    return false;
  }

  private ValheimVehiclesPlugin CreateInactivePlugin(out GameObject go)
  {
    go = new GameObject("ValheimVehiclesPluginTestGo");
    go.SetActive(false);
    var plugin = (ValheimVehiclesPlugin)RuntimeHelpers.GetUninitializedObject(typeof(ValheimVehiclesPlugin));
    _unity.Registry.RegisterComponent(go, plugin);
    return plugin;
  }

  // -------------------- ValheimVehiclesPlugin --------------------

  [Test]
  public void ValheimVehiclesPlugin_Awake_FullBootstrapWiresRuntimeAndVanillaPrefabsCallback()
  {
    PatchPluginBootstrapBoundaries();

    var boundKeys = (HashSet<string>)BoundKeysField.GetValue(null)!;
    boundKeys.Clear();
    HasCreatedConfigField.SetValue(null, false);
    HasBootstrappedField.SetValue(null, false);
    IsQuittingField.SetValue(null, false);
    ValheimVehiclesPlugin.ModConfigSync = null!;
    LoadValheimVehicleAssets._bundle = null!;

    _stubPluginConfig = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    _stubPluginLogger = new ManualLogSource("VehicleCoreTest");
    _stubRenderPipeline = (RenderPipelineAsset)RuntimeHelpers.GetUninitializedObject(typeof(FakeRenderPipelineAsset));
    SetFakeCachedPtr(_stubRenderPipeline, 1);

    var plugin = CreateInactivePlugin(out _);
    AwakeMethod.Invoke(plugin, null);

    Assert.That(ValheimVehiclesPlugin.Instance, Is.SameAs(plugin));
    Assert.That(_initProvidersCalls, Is.EqualTo(1));
    Assert.That(_initBundleCalls, Is.EqualTo(1));
    Assert.That((bool)HasBootstrappedField.GetValue(null)!, Is.True);
    Assert.That((bool)HasCreatedConfigField.GetValue(null)!, Is.True);
    Assert.That(ValheimVehiclesPlugin.ModConfigSync, Is.Not.Null);
    Assert.That(_patchApplyCalls, Is.EqualTo(1));
    Assert.That(_lastPatchApplyGuid, Is.EqualTo(ValheimVehiclesPlugin.HarmonyGuid));
    Assert.That(_zdoRegisterCalls, Is.EqualTo(1));
    Assert.That(_dynamicLoginAddCalls, Is.EqualTo(1));

    // Console commands registered (debug + release commands)
#if DEBUG
    Assert.That(AddedConsoleCommands, Has.Count.EqualTo(2));
#else
    Assert.That(AddedConsoleCommands, Has.Count.EqualTo(1));
#endif

    // Verify key collision rules configured by AddPhysicsSettings
    Assert.That(LayerCollisionWrites.Count, Is.EqualTo(32 + 13));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["vehicle"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["piece"], false)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["character"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["Default"], false)));

    // Invoke captured OnVanillaPrefabsAvailable callback
    Assert.That(_capturedOnVanillaPrefabs, Is.Not.Null);
    _capturedOnVanillaPrefabs!();
    Assert.That(_prefabInitCalls, Is.EqualTo(1));
    Assert.That(_lastPrefabInitPackageId, Is.EqualTo(VehicleCoreApi.PackageId));
    Assert.That(_prefabInitAfterVanillaCalls, Is.EqualTo(1));

    // OnDestroy while not quitting unpatches and resets _hasBootstrappedCore
    OnDestroyMethod.Invoke(plugin, null);
    Assert.That(_patchUnpatchCalls, Is.EqualTo(1));
    Assert.That((bool)HasBootstrappedField.GetValue(null)!, Is.False);

    // Calling OnDestroy again with _hasBootstrappedCore == false does not unpatch again
    OnDestroyMethod.Invoke(plugin, null);
    Assert.That(_patchUnpatchCalls, Is.EqualTo(1));
  }

  [Test]
  public void ValheimVehiclesPlugin_Awake_LegacyMigrationExceptionLogsWarningAndContinues()
  {
    PatchPluginBootstrapBoundaries();

    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));

    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    SetFakeCachedPtr(fakeBundle, 1);
    LoadValheimVehicleAssets._bundle = fakeBundle;

    HasBootstrappedField.SetValue(null, true); // skips BootstrapCoreRuntime branch
    _stubPluginConfig = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    _stubPluginLogger = null; // exercises Logger == null branch
    _throwOnLegacyMigrate = true;

    var plugin = CreateInactivePlugin(out _);
    Assert.DoesNotThrow(() => AwakeMethod.Invoke(plugin, null));

    Assert.That(_initProvidersCalls, Is.EqualTo(0));
    Assert.That(_initBundleCalls, Is.EqualTo(0));
    Assert.That(_patchApplyCalls, Is.EqualTo(0));
    Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
      l => l.Level == LogLevel.Warning && l.Message.Contains("legacy config migration skipped")));
  }

  [Test]
  public void ValheimVehiclesPlugin_Awake_WithNullConfigAndPreExistingModConfigSync_CoversGuardBranches()
  {
    PatchPluginBootstrapBoundaries();

    // Null config branch
    _stubPluginConfig = null;
    _stubPluginLogger = null;
    HasBootstrappedField.SetValue(null, false);
    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    SetFakeCachedPtr(fakeBundle, 1);
    LoadValheimVehicleAssets._bundle = fakeBundle;

    var plugin = CreateInactivePlugin(out _);
    AwakeMethod.Invoke(plugin, null);
    Assert.That((bool)HasBootstrappedField.GetValue(null)!, Is.False);
    Assert.That(_patchApplyCalls, Is.EqualTo(0));

    // Pre-existing ModConfigSync and null renderPipeline branch inside BootstrapCoreRuntime
    var preExistingSync = ValheimMods.TestKit.ServerSyncTestHelper.CreateHeadlessConfigSync("VehicleCore");
    ValheimVehiclesPlugin.ModConfigSync = preExistingSync;
    HasCreatedConfigField.SetValue(null, true);
    _stubRenderPipeline = null;
    _stubPluginConfig = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };

    AwakeMethod.Invoke(plugin, null);
    Assert.That(ValheimVehiclesPlugin.ModConfigSync, Is.SameAs(preExistingSync));
    Assert.That((bool)HasBootstrappedField.GetValue(null)!, Is.True);
  }

  [Test]
  public void ValheimVehiclesPlugin_OnApplicationQuitting_SkipsUnpatchInOnDestroy()
  {
    PatchPluginBootstrapBoundaries();

    HasBootstrappedField.SetValue(null, true);
    IsQuittingField.SetValue(null, false);

    OnQuittingMethod.Invoke(null, null);
    Assert.That((bool)IsQuittingField.GetValue(null)!, Is.True);

    var plugin = CreateInactivePlugin(out _);
    OnDestroyMethod.Invoke(plugin, null);

    Assert.That(_patchUnpatchCalls, Is.EqualTo(0));
    Assert.That((bool)HasBootstrappedField.GetValue(null)!, Is.True);
  }

  [Test]
  public void ValheimVehiclesPlugin_AddPhysicsSettings_ConfiguresExpectedLayerMatrix()
  {
    PatchPrefix(AccessTools.Method(typeof(LayerHelpers), nameof(LayerHelpers.PrintAllLayers)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer)), nameof(GetFakeLayerIndex));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreLayerCollision), [typeof(int), typeof(int), typeof(bool)]), nameof(RecordIgnoreLayerCollision));
    PatchPrefix(AccessTools.Method(typeof(Physics), nameof(Physics.GetIgnoreLayerCollision)), nameof(ReturnFalse));

    AddPhysicsSettingsMethod.Invoke(null, null);

    Assert.That(LayerCollisionWrites.Count, Is.EqualTo(32 + 13));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["smoke"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["character_ghost"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["weapon"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["blocker"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["pathblocker"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["viewblock"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["character_net"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["character_noenv"], true)));
    Assert.That(LayerCollisionWrites, Does.Contain((LayerHelpers.CustomRaftLayer, FakeLayerIndices["Default_small"], false)));
  }

  [Test]
  public void ValheimVehiclesPlugin_OnEnableOnDisableAndTranslationRoutine_CoverLifecycle()
  {
    PatchPluginBootstrapBoundaries();
    PatchPrefix(AccessTools.Method(typeof(ModTranslations), nameof(ModTranslations.ForceUpdateTranslations)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ModTranslations), nameof(ModTranslations.IsHealthy)), nameof(GetIsLocalizationHealthy));
    PatchPrefix(AccessTools.Method(typeof(ModTranslations), nameof(ModTranslations.CanRunLocalization)), nameof(CanRunLocalizationSeq));
    PatchPrefix(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StopCoroutine), [typeof(Coroutine)]), nameof(Skip));

    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    SetFakeCachedPtr(fakeBundle, 1);
    LoadValheimVehicleAssets._bundle = fakeBundle;
    HasBootstrappedField.SetValue(null, true);
    _stubPluginConfig = null;

    var plugin = CreateInactivePlugin(out _);
    var mapPinField = typeof(ValheimVehiclesPlugin).GetField("_mapPinSync", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var routineField = typeof(ValheimVehiclesPlugin).GetField("translationRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var locType = AccessTools.TypeByName("Localization");
    var locInstField = locType != null
      ? (AccessTools.Field(locType, "m_instance") ?? AccessTools.Field(locType, "<instance>k__BackingField"))
      : null;
    var prevLoc = locInstField?.GetValue(null);

    try
    {
      ValheimVehiclesPlugin.HasRunSetup = false;
      AwakeMethod.Invoke(plugin, null);
      OnEnableMethod.Invoke(plugin, null);

      Assert.That(ValheimVehiclesPlugin.HasRunSetup, Is.True);
      Assert.That(mapPinField.GetValue(plugin), Is.Not.Null);
      plugin.Setup(); // idempotent short-circuit

      _canRunLocalizationCalls = 0;
      var routine = (IEnumerator)UpdateTranslationsMethod.Invoke(plugin, null)!;
      var steps = 0;
      while (steps++ < 10 && routine.MoveNext()) { }
      Assert.That(_canRunLocalizationCalls, Is.GreaterThanOrEqualTo(2));
      Assert.That(routineField.GetValue(plugin), Is.Null);

      _isLocalizationHealthy = false;
      OnLanguageChangedMethod.Invoke(plugin, null);
      _isLocalizationHealthy = true;
      OnLanguageChangedMethod.Invoke(plugin, null);

      routineField.SetValue(plugin, RuntimeHelpers.GetUninitializedObject(typeof(Coroutine)));
      if (locType != null && locInstField != null)
      {
        locInstField.SetValue(null, RuntimeHelpers.GetUninitializedObject(locType));
      }

      OnDisableMethod.Invoke(plugin, null);
      Assert.That(routineField.GetValue(plugin), Is.Null);
      Assert.That(ValheimVehiclesPlugin.HasRunSetup, Is.False);

      // Second OnDisable covers null translationRoutine / destroyed _mapPinSync branches
      mapPinField.SetValue(plugin, null);
      OnDisableMethod.Invoke(plugin, null);
      Assert.That(ValheimVehiclesPlugin.HasRunSetup, Is.False);
    }
    finally
    {
      locInstField?.SetValue(null, prevLoc);
    }
  }

  // -------------------- HudConfig --------------------

  [Test]
  public void HudConfig_BindConfig_BindsEntriesAndSyncsHudAnchorOnSettingChanged()
  {
    var raftService = Substitute.For<IRaftVehicleService>();
    RaftServiceRegistry.Register(raftService);

    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    HudConfig.BindConfig(cfg, null!);

    Assert.That(HudConfig.HudAnchorTextAboveAnchors.Value, Is.True);
    Assert.That(HudConfig.HudAnchorMessageTimer.Value, Is.EqualTo(3));
    Assert.That(HudConfig.HudAnchorTextSize.Value, Is.EqualTo(4));

    HudConfig.HudAnchorTextAboveAnchors.Value = false;
    raftService.Received(1).SyncHudAnchorValues();

    HudConfig.HudAnchorMessageTimer.Value = 10;
    raftService.Received(2).SyncHudAnchorValues();

    // Text size change does not require SyncHudAnchorValues
    HudConfig.HudAnchorTextSize.Value = 8;
    raftService.Received(2).SyncHudAnchorValues();
  }

  // -------------------- PropulsionConfig --------------------

  [Test]
  public void PropulsionConfig_BindConfig_BindsAllEntriesAndFiresSettingChangedCallbacks()
  {
    var raftService = Substitute.For<IRaftVehicleService>();
    RaftServiceRegistry.Register(raftService);

    var setPhysicsSyncCalls = new List<VehiclePhysicsMode>();
    var onAllowFlightCalls = 0;
    var updateLandCalls = 0;
    PatchPrefix(
      AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SetPhysicsSyncTarget)),
      nameof(Skip));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SetPhysicsSyncTarget)),
      postfix: new HarmonyMethod(typeof(VehicleCorePluginBootstrapTests), nameof(TrackPhysicsSyncTarget)));
    PatchPrefix(
      AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.OnAllowFlight)),
      nameof(TrackOnAllowFlight));
    PatchPrefix(
      AccessTools.Method(typeof(VehicleManager), nameof(VehicleManager.UpdateAllLandMovementControllers)),
      nameof(TrackUpdateLandControllers));

    _physicsSyncCalls = setPhysicsSyncCalls;
    _onAllowFlightCallback = () => onAllowFlightCalls++;
    _updateLandCallback = () => updateLandCalls++;

    var boundKeysField = AccessTools.Field(typeof(BepInExConfigUtils), "BoundKeys");
    var boundKeys = boundKeysField?.GetValue(null) as HashSet<string>;
    var savedBoundKeys = boundKeys != null ? new HashSet<string>(boundKeys) : null;
    boundKeys?.Clear();

    try
    {
      var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
      PropulsionConfig.BindConfig(cfg, null!);

      Assert.That(PropulsionConfig.Config, Is.SameAs(cfg));
      Assert.That(PropulsionConfig.AllowFlight.Value, Is.False);
      Assert.That(PropulsionConfig.AllowSailCollisions.Value, Is.False);
      Assert.That(PropulsionConfig.CustomSailRenderQueue.Value, Is.EqualTo(2450));
      Assert.That(PropulsionConfig.SailingMassPercentageFactor.Value, Is.EqualTo(0.5f));
      Assert.That(PropulsionConfig.DefaultPhysicsMode.Value, Is.EqualTo(VehiclePhysicsMode.ForceSyncedRigidbody));
      Assert.That(PropulsionConfig.VerticalSmoothingSpeed.Value, Is.EqualTo(0.5f));
      Assert.That(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection.Value, Is.False);
      Assert.That(PropulsionConfig.SlowAndReverseWithoutControls.Value, Is.False);
      Assert.That(PropulsionConfig.ShouldLiftAnchorOnSpeedChange.Value, Is.False);
      Assert.That(PropulsionConfig.AllowBaseGameSailRotation.Value, Is.True);
      Assert.That(PropulsionConfig.VehicleRudderSpeedBack.Value, Is.EqualTo(5f));
      Assert.That(PropulsionConfig.VehicleLandTurnSpeed.Value, Is.EqualTo(0.5f));

      // Init calls
      raftService.Received(1).SyncSailSettings(false, 2450, false);
      Assert.That(setPhysicsSyncCalls, Has.Count.EqualTo(1));

      // SettingChanged on CustomSailRenderQueue
      PropulsionConfig.CustomSailRenderQueue.Value = 2500;
      raftService.Received(1).SyncSailSettings(false, 2500, true);

      // SettingChanged on AllowSailCollisions with non-null CustomSailRenderQueue
      PropulsionConfig.AllowSailCollisions.Value = true;
      raftService.Received(1).SyncSailSettings(true, 2500, true);

      // SettingChanged on AllowSailCollisions with null CustomSailRenderQueue hits ?? 2450 fallback
      var savedQueueEntry = PropulsionConfig.CustomSailRenderQueue;
      PropulsionConfig.CustomSailRenderQueue = null!;
      try
      {
        PropulsionConfig.AllowSailCollisions.Value = false;
        raftService.Received(1).SyncSailSettings(false, 2450, true);
      }
      finally
      {
        PropulsionConfig.CustomSailRenderQueue = savedQueueEntry;
      }

      // DefaultPhysicsMode.SettingChanged fires SetPhysicsSyncTarget
      PropulsionConfig.DefaultPhysicsMode.Value = (VehiclePhysicsMode)1;
      Assert.That(setPhysicsSyncCalls, Has.Count.EqualTo(2));
      Assert.That(setPhysicsSyncCalls[1], Is.EqualTo((VehiclePhysicsMode)1));

      // AllowFlight.SettingChanged fires VehicleManager.OnAllowFlight
      PropulsionConfig.AllowFlight.Value = true;
      Assert.That(onAllowFlightCalls, Is.EqualTo(1));

      // VehicleLandTurnSpeed.SettingChanged fires VehicleManager.UpdateAllLandMovementControllers
      PropulsionConfig.VehicleLandTurnSpeed.Value = 0.75f;
      Assert.That(updateLandCalls, Is.EqualTo(1));
    }
    finally
    {
      _physicsSyncCalls = null;
      _onAllowFlightCallback = null;
      _updateLandCallback = null;
      if (boundKeys != null && savedBoundKeys != null)
      {
        boundKeys.Clear();
        foreach (var k in savedBoundKeys) boundKeys.Add(k);
      }
    }
  }

  private static List<VehiclePhysicsMode>? _physicsSyncCalls;
  private static Action? _onAllowFlightCallback;
  private static Action? _updateLandCallback;
  private static void TrackPhysicsSyncTarget(VehiclePhysicsMode __0) => _physicsSyncCalls?.Add(__0);
  private static bool TrackOnAllowFlight() { _onAllowFlightCallback?.Invoke(); return false; }
  private static bool TrackUpdateLandControllers() { _updateLandCallback?.Invoke(); return false; }

  // -------------------- DirtFloorPrefabRegistry --------------------

  [Test]
  public void DirtFloorPrefabRegistry_OnRegister_Creates1x1And2x2DirtFloorsWithExpectedConfig()
  {
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetStubPrefabManager));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), [typeof(string), typeof(GameObject)]),
      nameof(StubCreateClonedPrefab));

    var assetBundleType = AccessTools.TypeByName("UnityEngine.AssetBundle");
    if (assetBundleType != null)
    {
      PatchStrip(
        AccessTools.Method(assetBundleType, "LoadAsset", [typeof(string), typeof(Type)]),
        nameof(StubAssetBundleLoadAsset));
    }

    PatchStrip(
      AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), [typeof(string)]),
      nameof(StubSpriteAtlasGetSprite));

    var bepUtilsType = AccessTools.TypeByName("Jotunn.Utils.BepInExUtils");
    if (bepUtilsType != null)
    {
      foreach (var m in bepUtilsType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
      {
        if (m.Name == "GetPluginInfoFromAssembly" && !m.IsGenericMethod)
        {
          PatchPrefix(m, nameof(StubGetPluginInfo));
        }
      }
    }

    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }

    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
    {
      if (m.Name == "ApplyPieceConfig" && !m.IsGenericMethod) PatchPrefix(m, nameof(Skip));
    }

    foreach (var m in typeof(PieceConfig).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
    {
      if (m.Name == "Apply" && !m.IsGenericMethod) PatchPrefix(m, nameof(Skip));
    }

    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(CultivatableComponent), nameof(CultivatableComponent.Awake)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)), nameof(StubAddNetViewWithPersistence));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.SetWearNTear)), nameof(StubSetWearNTear));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixCollisionLayers)), nameof(TrackFixCollisionLayers));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixSnapPoints)), nameof(TrackFixSnapPoints));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.UpdateSnappointsPosition)), nameof(TrackUpdateSnapPoints));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), [typeof(CustomPiece), typeof(bool)]),
      nameof(StubAddPiece));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)), nameof(StubGetPieceTableName));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)), nameof(StubSetCategoryName));

    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    SetFakeCachedPtr(fakeBundle, 1);
    LoadValheimVehicleAssets._bundle = fakeBundle;

    var fakeAtlas = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    SetFakeCachedPtr(fakeAtlas, 1);
    LoadValheimVehicleAssets.VehicleSprites = fakeAtlas;

    var sourceFloorGo = new GameObject("dirt_floor_source");
    LoadedBundleAssets["dirt_floor.prefab"] = sourceFloorGo;

    var stoneFloorGo = new GameObject("stone_floor_source");
    var stonePiece = stoneFloorGo.AddComponent<Piece>();
    LoadValheimAssets.stoneFloorPiece = stonePiece;

    _stubDirtSprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    SetFakeCachedPtr(_stubDirtSprite, 1);

    var registry = new DirtFloorPrefabRegistry();
    registry.OnRegister();

    Assert.That(AddedPieces, Has.Count.EqualTo(2));
    Assert.That(_addNetViewCalls, Is.EqualTo(2));
    Assert.That(SetWearNTearMaterialTypes, Is.EqualTo(new[] { 2, 2 }));
    Assert.That(_fixCollisionCalls, Is.EqualTo(2));
    Assert.That(_fixSnapPointsCalls, Is.EqualTo(2));
    Assert.That(UpdateSnapPointScales, Is.EqualTo(new[] { new Vector3(1f, 1f, 1f), new Vector3(2f, 1f, 2f) }));

    var floor1 = AddedPieces[0].PiecePrefab;
    var floor2 = AddedPieces[1].PiecePrefab;
    Assert.That(floor1 != null, Is.True);
    Assert.That(floor2 != null, Is.True);
    Assert.That(floor1.name, Is.EqualTo("MBDirtFloor_1x1"));
    Assert.That(floor2.name, Is.EqualTo("MBDirtFloor_2x2"));
    Assert.That(floor1.transform.localScale, Is.EqualTo(new Vector3(1f, 1f, 1f)));
    Assert.That(floor2.transform.localScale, Is.EqualTo(new Vector3(2f, 1f, 2f)));
    Assert.That(floor1.GetComponent<Piece>().m_allowedInDungeons, Is.True);
    Assert.That(floor2.GetComponent<Piece>().m_allowedInDungeons, Is.True);
    Assert.That((bool)WearNTearHaveRoofField.GetValue(floor1.GetComponent<WearNTear>())!, Is.False);
    Assert.That((bool)WearNTearHaveRoofField.GetValue(floor2.GetComponent<WearNTear>())!, Is.False);
    Assert.That(floor1.GetComponent<CultivatableComponent>() != null, Is.True);
    Assert.That(floor2.GetComponent<CultivatableComponent>() != null, Is.True);
  }

  // -------------------- VehicleMovementProviderBootstrap --------------------

  [Test]
  public void VehicleMovementProviderBootstrap_RegisterAndResolveModeId_CoversAllBranches()
  {
    Assert.That(VehicleMovementProviderBootstrap.RegisterBuiltInProviders(), Is.EqualTo(0));

    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Water), Is.EqualTo("raft"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Air), Is.EqualTo("raft"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.All), Is.EqualTo("raft"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Sub), Is.EqualTo("raft"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Water, isSubmerged: true), Is.EqualTo("submarine"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Sub, isSubmerged: true), Is.EqualTo("submarine"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Land), Is.EqualTo("land"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Land, isSubmerged: true), Is.EqualTo("land"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Rail), Is.EqualTo("rail"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Water, isRailLocked: true), Is.EqualTo("rail"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Land, isRailLocked: true), Is.EqualTo("rail"));
    Assert.That(VehicleMovementProviderBootstrap.ResolveModeId(VehicleVariant.Water, isRailLocked: true, isSubmerged: true), Is.EqualTo("rail"));
  }

  // -------------------- VehiclePieceModuleBootstrap --------------------

  [Test]
  public void VehiclePieceModuleBootstrap_RegisterBuiltInModules_ReturnsZero()
  {
    Assert.That(VehiclePieceModuleBootstrap.RegisterBuiltInModules(), Is.EqualTo(0));
  }
}
