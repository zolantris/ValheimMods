using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using ServerSync;
using UnityEngine;
using UnityEngine.U2D;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Providers;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.UI;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using VehicleTools.Prefabs;
using VehicleTools.Services;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace VehicleTools.Tests;

[TestFixture]
[NonParallelizable]
public class VehicleToolsPluginTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = string.Empty;
  private static ConfigSync? _fakeConfigSync;
  private static readonly Harmony StaticInitHarmony = new("test.vehicletools.staticinits");
  private static bool _staticInitsPatched;

  // Test hook state
  private static bool _throwOnMigrate;
  private static int _fabricationRpcRegisterCalls;
  private static int _fabricationRpcRequestSyncCalls;
  private static string? _lastRequestedSyncStationId;
  private static int _harnessRegisterCalls;
  private static int _ropeAnchorRegisterCalls;
  private static int _ropeLadderRegisterCalls;
  private static int _addDockPointCalls;
  private static RopeAnchorComponent? _lastDockChild;
  private static RopeAnchorComponent? _lastDockParent;
  private static int _removeAllRopesCalls;
  private static RopeAnchorComponent? _lastRemovedAnchor;
  private static int _stepOffLadderCalls;
  private static Player? _lastStepOffPlayer;
  private static int _moveOnLadderCalls;
  private static Player? _lastMoveOnLadderPlayer;
  private static float _lastMoveOnLadderZ;
  private static List<RopeAttachmentTarget>? _fakeSerializedTargets;
  private static List<RopeAttachmentTarget>? _lastAppliedRopes;
  private static int _buildTabCalls;
  private static Transform? _lastBuildTabRoot;
  private static string? _lastBuildTabStationId;
  private static Action? _lastBuildTabOnChanged;
  private static Action<string>? _lastBuildTabSetStatus;
  private static GameObject? _fakeBundleAsset;
  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static readonly List<CustomPiece> AddedPieces = new();
  private static Material? _fakeMaterial;
  private static readonly Dictionary<Renderer, Material?> RendererMaterials = new();
  private static readonly Dictionary<LineRenderer, float> LineWidths = new();
  private static readonly Dictionary<Renderer, bool> RendererEnabled = new();
  private static readonly Dictionary<long, bool> FakePlayerIds = new();

  private static readonly FieldInfo? PluginInstanceField =
    typeof(VehicleToolsPlugin).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? PluginHarmonyField =
    typeof(VehicleToolsPlugin).GetField("<HarmonyInstance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? ModConfigSyncField =
    typeof(VehicleToolsPlugin).GetField("_modConfigSync", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? QuittingField =
    typeof(VehicleToolsPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? SuppressedPlayersField =
    typeof(HarnessMechanismComponent).GetField("SuppressedPlayers", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? FabricatingVehicleIdsField =
    typeof(VehicleFabricationController).GetField("_fabricatingVehicleIds", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? OnStationStateChangedField =
    typeof(VehicleFabricationController).GetField("OnStationStateChanged", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? BundleField =
    typeof(LoadValheimVehicleAssets).GetField(nameof(LoadValheimVehicleAssets._bundle), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ScrapRootField =
    typeof(VehicleScrapHighlightController).GetField("_scrapHighlightRoot", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? ScrapLineField =
    typeof(VehicleScrapHighlightController).GetField("_scrapHighlightLine", BindingFlags.Static | BindingFlags.NonPublic);

  private bool _prevQuitting;
  private object? _prevBundle;
  private SpriteAtlas? _prevSprites;
  private GameObject? _prevRaftMast;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;

  private static bool Skip() => false;
  private static bool ReturnNull(ref object? __result) { __result = null; return false; }
  private static bool GetFakeConfigSync(ref ConfigSync __result)
  {
    __result = _fakeConfigSync ??= (ConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(ConfigSync));
    return false;
  }
  private static bool MigratePrefix(ref int __result)
  {
    if (_throwOnMigrate) throw new InvalidOperationException("Simulated migration failure");
    __result = 0;
    return false;
  }
  private static bool FabricationRpcRegisterPrefix() { _fabricationRpcRegisterCalls++; return false; }
  private static bool FabricationRpcRequestSyncPrefix(string __0)
  {
    _fabricationRpcRequestSyncCalls++;
    _lastRequestedSyncStationId = __0;
    return false;
  }
  private static bool HarnessOnRegisterPrefix() { _harnessRegisterCalls++; return false; }
  private static bool RopeAnchorOnRegisterPrefix() { _ropeAnchorRegisterCalls++; return false; }
  private static bool RopeLadderOnRegisterPrefix() { _ropeLadderRegisterCalls++; return false; }
  private static bool AddDockPointPrefix(RopeAnchorComponent __instance, RopeAnchorComponent __0)
  {
    _addDockPointCalls++;
    _lastDockChild = __instance;
    _lastDockParent = __0;
    return false;
  }
  private static bool RemoveAllRopesPrefix(RopeAnchorComponent __instance)
  {
    _removeAllRopesCalls++;
    _lastRemovedAnchor = __instance;
    return false;
  }
  private static bool OnStepOffLadderPrefix(Player __0)
  {
    _stepOffLadderCalls++;
    _lastStepOffPlayer = __0;
    return false;
  }
  private static bool MoveOnLadderPrefix(Player __0, float __1)
  {
    _moveOnLadderCalls++;
    _lastMoveOnLadderPlayer = __0;
    _lastMoveOnLadderZ = __1;
    return false;
  }
  private static bool GetSerializedRopeTargetsPrefix(ref List<RopeAttachmentTarget>? __result)
  {
    __result = _fakeSerializedTargets;
    return false;
  }
  private static bool ApplySerializedRopesPrefix(IReadOnlyList<RopeAttachmentTarget>? __0)
  {
    _lastAppliedRopes = __0 != null ? new List<RopeAttachmentTarget>(__0) : null;
    return false;
  }
  private static bool BuildTabViewPrefix(Transform __0, string __1, Action __2, Action<string> __3)
  {
    _buildTabCalls++;
    _lastBuildTabRoot = __0;
    _lastBuildTabStationId = __1;
    _lastBuildTabOnChanged = __2;
    _lastBuildTabSetStatus = __3;
    return false;
  }
  private static bool GetPlayerIdPrefix(ref long __result)
  {
    __result = FakePlayerIds.Count > 0 ? 77L : 0L;
    return false;
  }
  private static bool AssetBundleLoadAssetPrefix(string __0, Type __1, ref UnityEngine.Object? __result)
  {
    __result = __0 == "anchor_dock.prefab" ? _fakeBundleAsset : null;
    return false;
  }
  private static bool GetPrefabManagerPrefix(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }
  private static bool GetPieceManagerPrefix(ref PieceManager? __result) { __result = _fakePieceManager; return false; }
  private static bool CreateClonedPrefabPrefix(string __0, GameObject __1, ref GameObject __result)
  {
    var go = new GameObject(__0);
    go.SetActive(false);
    __result = go;
    return false;
  }
  private static bool HelpersAddNetViewPrefix(GameObject __0, ref ZNetView __result)
  {
    __result = __0.AddComponent<ZNetView>();
    return false;
  }
  private static bool HelpersSetWearNTearPrefix(GameObject __0, ref WearNTear __result)
  {
    __result = __0.AddComponent<WearNTear>();
    return false;
  }
  private static bool RegistryAddPiecePrefix(CustomPiece __0)
  {
    if (__0 != null) AddedPieces.Add(__0);
    return false;
  }
  private static bool GetPieceTableNamePrefix(ref string __result) { __result = "_ValheimVehiclesPieceTable"; return false; }
  private static bool SetCategoryNamePrefix(string __0, ref string __result) { __result = __0; return false; }
  private static bool CreateWithMaterialPrefix(Material __0) => false;
  private static bool RendererGetMaterialPrefix(Renderer __instance, ref Material? __result)
  {
    __result = RendererMaterials.TryGetValue(__instance, out var m) ? m : _fakeMaterial;
    return false;
  }
  private static bool RendererSetMaterialPrefix(Renderer __instance, Material? __0)
  {
    RendererMaterials[__instance] = __0;
    return false;
  }
  private static bool LineRendererSetWidthPrefix(LineRenderer __instance, float __0)
  {
    LineWidths[__instance] = __0;
    return false;
  }
  private static bool LineRendererGetWidthPrefix(LineRenderer __instance, ref float __result)
  {
    __result = LineWidths.TryGetValue(__instance, out var w) ? w : 1f;
    return false;
  }
  private static bool RendererSetEnabledPrefix(Renderer __instance, bool __0)
  {
    RendererEnabled[__instance] = __0;
    return false;
  }
  private static bool RendererGetEnabledPrefix(Renderer __instance, ref bool __result)
  {
    __result = RendererEnabled.TryGetValue(__instance, out var e) && e;
    return false;
  }

  private static IEnumerable<CodeInstruction> StripBody(
    IEnumerable<CodeInstruction> _,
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

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleToolsPluginTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleToolsPluginTests), nameof(StripBody)));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleToolsPluginTests), prefixName));
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(VehicleToolsPluginTests), nameof(Skip));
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
    _harmony = new Harmony($"test.vehicletools.{Guid.NewGuid():N}");
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _prevQuitting = (bool)(QuittingField?.GetValue(null) ?? false);
    QuittingField?.SetValue(null, false);
    _prevBundle = BundleField?.GetValue(null);
    _prevSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevRaftMast = LoadValheimAssets.raftMast;

    _throwOnMigrate = false;
    _fabricationRpcRegisterCalls = 0;
    _fabricationRpcRequestSyncCalls = 0;
    _lastRequestedSyncStationId = null;
    _harnessRegisterCalls = 0;
    _ropeAnchorRegisterCalls = 0;
    _ropeLadderRegisterCalls = 0;
    _addDockPointCalls = 0;
    _lastDockChild = null;
    _lastDockParent = null;
    _removeAllRopesCalls = 0;
    _lastRemovedAnchor = null;
    _stepOffLadderCalls = 0;
    _lastStepOffPlayer = null;
    _moveOnLadderCalls = 0;
    _lastMoveOnLadderPlayer = null;
    _lastMoveOnLadderZ = 0f;
    _fakeSerializedTargets = null;
    _lastAppliedRopes = null;
    _buildTabCalls = 0;
    _lastBuildTabRoot = null;
    _lastBuildTabStationId = null;
    _lastBuildTabOnChanged = null;
    _lastBuildTabSetStatus = null;
    _fakeBundleAsset = null;
    AddedPieces.Clear();
    RendererMaterials.Clear();
    LineWidths.Clear();
    RendererEnabled.Clear();
    FakePlayerIds.Clear();
    RopeAnchorComponent.m_draggingRopeFrom = null;
    RopeAnchorComponent.m_draggingRopeTo = null;

    ToolsServiceRegistry.Reset();
    FabricationServiceRegistry.Reset();
    AssetBundleRegistry.Reset();
    VehiclePieceModuleRegistry.Unregister(ToolsPieceModule.Id);
    FabricationService.Instance.Unsubscribe();
    FabricationService.Instance.ResetBuilderSnapshotTracker();
    ((HashSet<long>)SuppressedPlayersField!.GetValue(null)!).Clear();
    ((HashSet<int>)FabricatingVehicleIdsField!.GetValue(null)!).Clear();
    ClearRpcModuleRegistrars();
    HarmonyHelper.PatchAllOverride = null;
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    HarmonyHelper.PatchAllOverride = null;
    _throwOnMigrate = false;
    _fakeBundleAsset = null;
    _fakeMaterial = null;
    _fakeSerializedTargets = null;
    _lastAppliedRopes = null;
    AddedPieces.Clear();
    RendererMaterials.Clear();
    LineWidths.Clear();
    RendererEnabled.Clear();
    FakePlayerIds.Clear();
    RopeAnchorComponent.m_draggingRopeFrom = null;
    RopeAnchorComponent.m_draggingRopeTo = null;

    BundleField?.SetValue(null, _prevBundle);
    LoadValheimVehicleAssets.VehicleSprites = _prevSprites!;
    LoadValheimAssets.raftMast = _prevRaftMast!;
    PluginInstanceField?.SetValue(null, null);
    PluginHarmonyField?.SetValue(null, null);
    QuittingField?.SetValue(null, _prevQuitting);
    ScrapRootField?.SetValue(null, null);
    ScrapLineField?.SetValue(null, null);

    FabricationService.Instance.Unsubscribe();
    FabricationService.Instance.ResetBuilderSnapshotTracker();
    ToolsServiceRegistry.Reset();
    FabricationServiceRegistry.Reset();
    AssetBundleRegistry.Reset();
    VehiclePieceModuleRegistry.Unregister(ToolsPieceModule.Id);
    ((HashSet<long>)SuppressedPlayersField!.GetValue(null)!).Clear();
    ((HashSet<int>)FabricatingVehicleIdsField!.GetValue(null)!).Clear();
    ClearRpcModuleRegistrars();

    LoggerProvider.FallbackLogSink = _prevLogSink;
    _harness.Dispose();
    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
      File.Delete(_tempConfigPath);
  }

  private static void ClearRpcModuleRegistrars()
  {
    var modField = typeof(RPCManager).GetField("_moduleRegistrars", BindingFlags.Static | BindingFlags.NonPublic);
    if (modField?.GetValue(null) is System.Collections.IList modList) modList.Clear();
    var execField = typeof(RPCManager).GetField("_executedRegistrars", BindingFlags.Static | BindingFlags.NonPublic);
    if (execField?.GetValue(null) is HashSet<Action> execSet) execSet.Clear();
  }

  private static void RaiseStationStateChanged(string stationId, StationFabricationSnapshot snapshot)
  {
    var del = (Action<string, StationFabricationSnapshot>?)OnStationStateChangedField?.GetValue(null);
    del?.Invoke(stationId, snapshot);
  }

  private VehicleToolsPlugin CreatePlugin(ConfigFile? cfg)
  {
    var go = new GameObject("VehicleToolsPluginHost");
    go.SetActive(false);
    var plugin = (VehicleToolsPlugin)RuntimeHelpers.GetUninitializedObject(typeof(VehicleToolsPlugin));
    _harness.Registry.RegisterComponent(go, plugin);
    var logger = BepInEx.Logging.Logger.CreateLogSource("VehicleTools.Test");
    typeof(BepInEx.BaseUnityPlugin).GetField("<Logger>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, logger);
    typeof(BepInEx.BaseUnityPlugin).GetField("<Config>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, cfg);
    return plugin;
  }

  [Test]
  public void VehicleToolsPlugin_MetadataAndModConfigSync_AreConfiguredCorrectly()
  {
    var asm = typeof(VehicleToolsPlugin).Assembly;
    Assert.Multiple(() =>
    {
      Assert.That(asm.GetName().Name, Is.EqualTo("VehicleTools"));
      Assert.That(VehicleToolsPlugin.Author, Is.EqualTo("zolantris"));
      Assert.That(VehicleToolsPlugin.ModName, Is.EqualTo("VehicleTools"));
      Assert.That(VehicleToolsPlugin.ModGuid, Is.EqualTo("zolantris.VehicleTools"));
      Assert.That(VehicleToolsPlugin.Version, Is.EqualTo("7.0.0"));
      Assert.That(VehicleToolsPlugin.RequiredVehicleCoreMajorVersion, Is.EqualTo(7));
    });

    var prevSync = ModConfigSyncField!.GetValue(null);
    PatchPrefix(AccessTools.PropertySetter(typeof(ConfigSync), nameof(ConfigSync.IsLocked)), nameof(Skip));
    try
    {
      ModConfigSyncField.SetValue(null, null);
      var first = VehicleToolsPlugin.ModConfigSync;
      var second = VehicleToolsPlugin.ModConfigSync;
      Assert.Multiple(() =>
      {
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.SameAs(first));
        Assert.That(first.DisplayName, Is.EqualTo(VehicleToolsPlugin.ModName));
        Assert.That(first.CurrentVersion, Is.EqualTo(VehicleToolsPlugin.Version));
        Assert.That(first.ModRequired, Is.True);
      });
    }
    finally
    {
      ModConfigSyncField.SetValue(null, prevSync);
    }
  }

  [Test]
  public void PluginAwakeAndOnDestroy_WiresAndUnwiresAllServicesModulesAndPatches()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vt_plugin_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var patchedTypes = new List<Type>();
    HarmonyHelper.PatchAllOverride = (_, type) => patchedTypes.Add(type);

    PatchPrefix(
      AccessTools.PropertyGetter(typeof(VehicleToolsPlugin), nameof(VehicleToolsPlugin.ModConfigSync)),
      nameof(GetFakeConfigSync));
    PatchPrefix(
      AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateSectionsFromValheimRaft)),
      nameof(MigratePrefix));
    PatchPrefix(
      AccessTools.Method(typeof(FabricationRPC), nameof(FabricationRPC.RegisterAll)),
      nameof(FabricationRpcRegisterPrefix));

    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    var boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    var prevKeys = new List<string>(boundKeys);

    var plugin = CreatePlugin(cfg);
    var awake = typeof(VehicleToolsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleToolsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    try
    {
      boundKeys.Clear();
      awake.Invoke(plugin, null);

      Assert.Multiple(() =>
      {
        Assert.That(VehicleToolsPlugin.Instance, Is.SameAs(plugin));
        Assert.That(VehicleToolsPlugin.HarmonyInstance, Is.Not.Null);
        Assert.That(ToolsServiceRegistry.IsToolsModuleActive, Is.True);
        Assert.That(ToolsServiceRegistry.Current, Is.SameAs(ToolsService.Instance));
        Assert.That(FabricationServiceRegistry.IsFabricationActive, Is.True);
        Assert.That(FabricationServiceRegistry.Current, Is.SameAs(FabricationService.Instance));
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Has.Count.EqualTo(1));
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules()[0].ModuleId, Is.EqualTo(ToolsPrefabs.Id));
        Assert.That(patchedTypes, Does.Contain(typeof(HarnessFallDamagePatch)));
        Assert.That(patchedTypes, Does.Contain(typeof(FabricationWearNTear_Patches)));
      });

      RPCManager.RunModuleRegistrars();
      Assert.That(_fabricationRpcRegisterCalls, Is.EqualTo(1));

      onDestroy.Invoke(plugin, null);

      Assert.Multiple(() =>
      {
        Assert.That(VehicleToolsPlugin.Instance, Is.Null);
        Assert.That(VehicleToolsPlugin.HarmonyInstance, Is.Null);
        Assert.That(ToolsServiceRegistry.IsToolsModuleActive, Is.False);
        Assert.That(FabricationServiceRegistry.IsFabricationActive, Is.False);
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Is.Empty);
      });

      // Second OnDestroy with null HarmonyInstance and Instance already cleared is safe
      Assert.DoesNotThrow(() => onDestroy.Invoke(plugin, null));
    }
    finally
    {
      boundKeys.Clear();
      foreach (var k in prevKeys) boundKeys.Add(k);
    }
  }

  [Test]
  public void PluginAwake_CatchesMigrationFailure_HandlesNullConfig_AndGuardsOnDestroyWhenQuitting()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vt_plugin_err_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    HarmonyHelper.PatchAllOverride = (_, _) => { };

    PatchPrefix(
      AccessTools.PropertyGetter(typeof(VehicleToolsPlugin), nameof(VehicleToolsPlugin.ModConfigSync)),
      nameof(GetFakeConfigSync));
    PatchPrefix(
      AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateSectionsFromValheimRaft)),
      nameof(MigratePrefix));

    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    var boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    var prevKeys = new List<string>(boundKeys);

    var awake = typeof(VehicleToolsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleToolsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onQuit = typeof(VehicleToolsPlugin).GetMethod("OnApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;

    try
    {
      boundKeys.Clear();
      _throwOnMigrate = true;
      var plugin = CreatePlugin(cfg);
      Assert.DoesNotThrow(() => awake.Invoke(plugin, null));
      Assert.That(VehicleToolsPlugin.Instance, Is.SameAs(plugin));

      // OnApplicationQuitting sets guard so OnDestroy returns early
      onQuit.Invoke(null, null);
      onDestroy.Invoke(plugin, null);
      Assert.That(VehicleToolsPlugin.Instance, Is.SameAs(plugin));

      // Clear quitting flag and destroy cleanly
      QuittingField?.SetValue(null, false);
      onDestroy.Invoke(plugin, null);
      Assert.That(VehicleToolsPlugin.Instance, Is.Null);

      // Awake with null Config skips migration and BindConfig cleanly
      var nullCfgPlugin = CreatePlugin(null);
      Assert.DoesNotThrow(() => awake.Invoke(nullCfgPlugin, null));
      Assert.That(VehicleToolsPlugin.Instance, Is.SameAs(nullCfgPlugin));
      onDestroy.Invoke(nullCfgPlugin, null);
      Assert.That(VehicleToolsPlugin.Instance, Is.Null);

      // OnDestroy when Instance belongs to a different plugin leaves Instance untouched
      var otherPlugin = CreatePlugin(null);
      PluginInstanceField?.SetValue(null, otherPlugin);
      onDestroy.Invoke(nullCfgPlugin, null);
      Assert.That(VehicleToolsPlugin.Instance, Is.SameAs(otherPlugin));
    }
    finally
    {
      _throwOnMigrate = false;
      boundKeys.Clear();
      foreach (var k in prevKeys) boundKeys.Add(k);
    }
  }

  [Test]
  public void ToolsService_CoversAllMethodsAndEdgeCases()
  {
    var service = ToolsService.Instance;
    Assert.That(service.IsToolsModuleActive, Is.True);

    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)), nameof(GetPlayerIdPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.AddDockPoint)), nameof(AddDockPointPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.RemoveAllRopes)), nameof(RemoveAllRopesPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.GetSerializedRopeTargets)), nameof(GetSerializedRopeTargetsPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.ApplySerializedRopes)), nameof(ApplySerializedRopesPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeLadderComponent), nameof(RopeLadderComponent.OnStepOffLadder)), nameof(OnStepOffLadderPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeLadderComponent), nameof(RopeLadderComponent.MoveOnLadder)), nameof(MoveOnLadderPrefix));

    // Skip RopeAnchorComponent.Awake and RopeLadderComponent.Awake so we can attach cleanly in headless tests
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.Awake)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(RopeLadderComponent), "Awake"), nameof(Skip));

    // ShouldSuppressFallDamage
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    var playerGo = new GameObject("Player");
    _harness.Registry.RegisterComponent(playerGo, player);
    FakePlayerIds[77L] = true;
    var suppressed = (HashSet<long>)SuppressedPlayersField!.GetValue(null)!;
    Assert.Multiple(() =>
    {
      Assert.That(service.ShouldSuppressFallDamage(null), Is.False);
      Assert.That(service.ShouldSuppressFallDamage("not a player"), Is.False);
      Assert.That(service.ShouldSuppressFallDamage(player), Is.False);
    });
    suppressed.Add(77L);
    Assert.That(service.ShouldSuppressFallDamage(player), Is.True);

    // RopeAnchorComponent helpers
    var dockGo = new GameObject(PrefabNames.DockAttachpoint);
    var dockAnchor = dockGo.AddComponent<RopeAnchorComponent>();
    var parentDockGo = new GameObject(PrefabNames.DockAttachpoint);
    var parentDockAnchor = parentDockGo.AddComponent<RopeAnchorComponent>();
    var plainAnchorGo = new GameObject("plain_rope_anchor");
    var plainAnchor = plainAnchorGo.AddComponent<RopeAnchorComponent>();
    var otherGo = new GameObject("other");
    var otherComp = otherGo.AddComponent<Transform>();

    // AddDockPoint
    service.AddDockPoint(null, parentDockAnchor);
    service.AddDockPoint(dockAnchor, null);
    service.AddDockPoint(otherComp, parentDockAnchor);
    service.AddDockPoint(dockAnchor, otherComp);
    Assert.That(_addDockPointCalls, Is.EqualTo(0));
    service.AddDockPoint(dockAnchor, parentDockAnchor);
    Assert.Multiple(() =>
    {
      Assert.That(_addDockPointCalls, Is.EqualTo(1));
      Assert.That(_lastDockChild, Is.SameAs(dockAnchor));
      Assert.That(_lastDockParent, Is.SameAs(parentDockAnchor));
    });

    // RemoveAllRopes
    service.RemoveAllRopes(null);
    service.RemoveAllRopes(otherComp);
    Assert.That(_removeAllRopesCalls, Is.EqualTo(0));
    service.RemoveAllRopes(dockAnchor);
    Assert.Multiple(() =>
    {
      Assert.That(_removeAllRopesCalls, Is.EqualTo(1));
      Assert.That(_lastRemovedAnchor, Is.SameAs(dockAnchor));
    });

    // IsDockAnchor
    Assert.Multiple(() =>
    {
      Assert.That(service.IsDockAnchor(null, out var d1), Is.False);
      Assert.That(d1, Is.Null);
      Assert.That(service.IsDockAnchor(otherComp, out var d2), Is.False);
      Assert.That(d2, Is.Null);
      Assert.That(service.IsDockAnchor(plainAnchor, out var d3), Is.False);
      Assert.That(d3, Is.Null);
      Assert.That(service.IsDockAnchor(dockAnchor, out var d4), Is.True);
      Assert.That(d4, Is.SameAs(dockAnchor));
    });

    // Ladder registration / unregistration / detection
    var ladderGo = new GameObject("LadderObj");
    var ladder = ladderGo.AddComponent<RopeLadderComponent>();
    var vpcGo = new GameObject("VPC");
    var vpc = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    _harness.Registry.RegisterComponent(vpcGo, vpc);

    Assert.Multiple(() =>
    {
      Assert.That(service.TryRegisterLadder(null, vpc), Is.False);
      Assert.That(service.TryRegisterLadder(otherComp, vpc), Is.False);
      Assert.That(service.TryRegisterLadder(ladder, "not a vpc"), Is.False);
      Assert.That(service.TryRegisterLadder(ladder, vpc), Is.True);
      Assert.That(ladder.vehiclePiecesController, Is.SameAs(vpc));
      Assert.That(service.TryUnregisterLadder(null, vpc), Is.False);
      Assert.That(service.TryUnregisterLadder(otherComp, vpc), Is.False);
      Assert.That(service.TryUnregisterLadder(ladder, vpc), Is.True);
      Assert.That(ladder.vehiclePiecesController, Is.Null);
      Assert.That(service.IsLadderGameObject(null), Is.False);
      Assert.That(service.IsLadderGameObject(otherGo), Is.False);
      Assert.That(service.IsLadderGameObject(ladderGo), Is.True);
    });

    // TryRedirectDraggedRopeHover
    GameObject? hover = null;
    RopeAnchorComponent.m_draggingRopeTo = otherGo;
    Assert.That(service.TryRedirectDraggedRopeHover(ref hover), Is.False);
    Assert.That(RopeAnchorComponent.m_draggingRopeTo, Is.Null);

    hover = otherGo;
    Assert.That(service.TryRedirectDraggedRopeHover(ref hover), Is.False);
    Assert.That(hover, Is.SameAs(otherGo));

    RopeAnchorComponent.m_draggingRopeFrom = dockAnchor;
    hover = null;
    Assert.That(service.TryRedirectDraggedRopeHover(ref hover), Is.False);
    Assert.That(RopeAnchorComponent.m_draggingRopeTo, Is.Null);

    hover = otherGo;
    Assert.That(service.TryRedirectDraggedRopeHover(ref hover), Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(RopeAnchorComponent.m_draggingRopeTo, Is.SameAs(otherGo));
      Assert.That(hover, Is.SameAs(dockGo));
    });

    // TryStepOffLadder / TryMoveOnLadder
    Assert.Multiple(() =>
    {
      Assert.That(service.TryStepOffLadder(null, player), Is.False);
      Assert.That(service.TryStepOffLadder(ladderGo.transform, "not player"), Is.False);
      Assert.That(service.TryStepOffLadder(otherGo.transform, player), Is.False);
      Assert.That(service.TryStepOffLadder(ladderGo.transform, player), Is.True);
      Assert.That(_stepOffLadderCalls, Is.EqualTo(1));
      Assert.That(_lastStepOffPlayer, Is.SameAs(player));

      Assert.That(service.TryMoveOnLadder(null, player, 1f), Is.False);
      Assert.That(service.TryMoveOnLadder(ladderGo.transform, "not player", 1f), Is.False);
      Assert.That(service.TryMoveOnLadder(otherGo.transform, player, 1f), Is.False);
      Assert.That(service.TryMoveOnLadder(ladderGo.transform, player, -0.75f), Is.True);
      Assert.That(_moveOnLadderCalls, Is.EqualTo(1));
      Assert.That(_lastMoveOnLadderPlayer, Is.SameAs(player));
      Assert.That(_lastMoveOnLadderZ, Is.EqualTo(-0.75f));
    });

    // TryCapturePieceRopeTargets
    Assert.Multiple(() =>
    {
      Assert.That(service.TryCapturePieceRopeTargets(null, out var t0), Is.False);
      Assert.That(t0, Is.Null);
      Assert.That(service.TryCapturePieceRopeTargets(otherGo, out var t1), Is.False);
      Assert.That(t1, Is.Null);
    });
    _fakeSerializedTargets = null;
    Assert.That(service.TryCapturePieceRopeTargets(dockGo, out var tNull), Is.False);
    Assert.That(tNull, Is.Null);
    _fakeSerializedTargets = new List<RopeAttachmentTarget>();
    Assert.That(service.TryCapturePieceRopeTargets(dockGo, out var tEmpty), Is.False);
    Assert.That(tEmpty, Is.Null);
    _fakeSerializedTargets = new List<RopeAttachmentTarget> { new(101, 2), new(202, 5) };
    Assert.That(service.TryCapturePieceRopeTargets(dockGo, out var tValid), Is.True);
    Assert.That(tValid, Is.EqualTo(new List<(int, byte)> { (101, 2), (202, 5) }));

    // TryCaptureRopeAnchor
    Assert.Multiple(() =>
    {
      Assert.That(service.TryCaptureRopeAnchor(null, out var a0), Is.False);
      Assert.That(a0, Is.Null);
      Assert.That(service.TryCaptureRopeAnchor(otherGo, out var a1), Is.False);
      Assert.That(a1, Is.Null);
      Assert.That(service.TryCaptureRopeAnchor(dockGo, out var a2), Is.True);
      Assert.That(a2, Is.SameAs(dockAnchor));
    });

    // ApplySerializedRopes
    service.ApplySerializedRopes(null, new List<(int, byte)> { (1, 0) });
    service.ApplySerializedRopes(otherComp, new List<(int, byte)> { (1, 0) });
    service.ApplySerializedRopes(dockAnchor, null!);
    service.ApplySerializedRopes(dockAnchor, new List<(int, byte)>());
    Assert.That(_lastAppliedRopes, Is.Null);
    service.ApplySerializedRopes(dockAnchor, new List<(int, byte)> { (42, 3), (99, 1) });
    Assert.That(_lastAppliedRopes, Has.Count.EqualTo(2));
    Assert.Multiple(() =>
    {
      Assert.That(_lastAppliedRopes![0].Id, Is.EqualTo(42));
      Assert.That(_lastAppliedRopes[0].Index, Is.EqualTo(3));
      Assert.That(_lastAppliedRopes[1].Id, Is.EqualTo(99));
      Assert.That(_lastAppliedRopes[1].Index, Is.EqualTo(1));
    });

    // TryGetDockAttachPoint
    var customAttach = new GameObject("attachpoint").transform;
    dockAnchor.m_attachpoint = null!;
    Assert.Multiple(() =>
    {
      Assert.That(service.TryGetDockAttachPoint(null, out var p0), Is.False);
      Assert.That(p0, Is.Null);
      Assert.That(service.TryGetDockAttachPoint(otherComp, out var p1), Is.True);
      Assert.That(p1, Is.SameAs(otherComp.transform));
      Assert.That(service.TryGetDockAttachPoint(dockAnchor, out var p2), Is.True);
      Assert.That(p2, Is.SameAs(dockAnchor.transform));
    });
    dockAnchor.m_attachpoint = customAttach;
    Assert.Multiple(() =>
    {
      Assert.That(service.TryGetDockAttachPoint(dockAnchor, out var p3), Is.True);
      Assert.That(p3, Is.SameAs(customAttach));
    });
  }

  [Test]
  public void FabricationService_CoversLifecycleDedupStationStartHighlightAndBuilderTab()
  {
    var service = FabricationService.Instance;
    Assert.That(service.IsFabricationActive, Is.True);

    PatchPrefix(
      AccessTools.Method(typeof(FabricationRPC), nameof(FabricationRPC.RequestSync)),
      nameof(FabricationRpcRequestSyncPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(VehicleStationBuilderTabView), nameof(VehicleStationBuilderTabView.Build)),
      nameof(BuildTabViewPrefix));

    // Subscribe / Unsubscribe idempotence + snapshot change dedup + reset
    var received = new List<string>();
    Action<string> handler = id => received.Add(id);
    service.OnStationStateChanged += handler;
    try
    {
      service.Unsubscribe();
      service.Unsubscribe();
      service.Subscribe();
      service.Subscribe();

      var snap1 = new StationFabricationSnapshot
      {
        StationId = "st1",
        State = FabricationState.Pinned,
        StatusMessage = "Pinned",
        BuiltPieceCount = 0
      };
      RaiseStationStateChanged("st1", snap1);
      RaiseStationStateChanged("st1", snap1);
      Assert.That(received, Is.EqualTo(new[] { "st1" }));

      var snap2 = new StationFabricationSnapshot
      {
        StationId = "st1",
        State = FabricationState.Fabricating,
        StatusMessage = "Building",
        BuiltPieceCount = 1
      };
      RaiseStationStateChanged("st1", snap2);
      Assert.That(received, Is.EqualTo(new[] { "st1", "st1" }));

      service.ResetBuilderSnapshotTracker();
      RaiseStationStateChanged("st1", snap2);
      Assert.That(received, Has.Count.EqualTo(3));

      service.Unsubscribe();
      RaiseStationStateChanged("st1", snap1);
      Assert.That(received, Has.Count.EqualTo(3));
    }
    finally
    {
      service.OnStationStateChanged -= handler;
      service.Unsubscribe();
    }

    // IsVehicleFabricating
    var fabricatingIds = (HashSet<int>)FabricatingVehicleIdsField!.GetValue(null)!;
    fabricatingIds.Add(55);
    Assert.Multiple(() =>
    {
      Assert.That(service.IsVehicleFabricating(0), Is.False);
      Assert.That(service.IsVehicleFabricating(99), Is.False);
      Assert.That(service.IsVehicleFabricating(55), Is.True);
    });

    // OnVehicleStationStarted guards, server reuse, client RequestSync
    var stationGo = new GameObject("Station");
    service.OnVehicleStationStarted(null!, "st1", isServer: true);
    service.OnVehicleStationStarted(stationGo.transform, "", isServer: false);
    Assert.That(_fabricationRpcRequestSyncCalls, Is.EqualTo(0));
    Assert.That(stationGo.GetComponent<FabricationHologramProjector>(), Is.Null);

    service.OnVehicleStationStarted(stationGo.transform, "st_srv", isServer: true);
    var firstProjector = stationGo.GetComponent<FabricationHologramProjector>();
    Assert.Multiple(() =>
    {
      Assert.That(firstProjector, Is.Not.Null);
      Assert.That(firstProjector.StationId, Is.EqualTo("st_srv"));
      Assert.That(_fabricationRpcRequestSyncCalls, Is.EqualTo(0));
    });

    // Calling again on client reuses existing projector and calls RequestSync
    service.OnVehicleStationStarted(stationGo.transform, "st_cli", isServer: false);
    var secondProjector = stationGo.GetComponent<FabricationHologramProjector>();
    Assert.Multiple(() =>
    {
      Assert.That(secondProjector, Is.SameAs(firstProjector));
      Assert.That(secondProjector.StationId, Is.EqualTo("st_cli"));
      Assert.That(_fabricationRpcRequestSyncCalls, Is.EqualTo(1));
      Assert.That(_lastRequestedSyncStationId, Is.EqualTo("st_cli"));
    });

    // ClearScrapHighlight clears active root
    var highlightGo = new GameObject("Highlight");
    ScrapRootField!.SetValue(null, highlightGo);
    service.ClearScrapHighlight();
    Assert.That(VehicleScrapHighlightController.ActiveHighlightRoot, Is.Null);

    // BuildStationBuilderTab forwards all args
    var root = new GameObject("ContentRoot").transform;
    Action onChanged = () => { };
    Action<string> setStatus = _ => { };
    service.BuildStationBuilderTab(root, "st_tab", onChanged, setStatus);
    Assert.Multiple(() =>
    {
      Assert.That(_buildTabCalls, Is.EqualTo(1));
      Assert.That(_lastBuildTabRoot, Is.SameAs(root));
      Assert.That(_lastBuildTabStationId, Is.EqualTo("st_tab"));
      Assert.That(_lastBuildTabOnChanged, Is.SameAs(onChanged));
      Assert.That(_lastBuildTabSetStatus, Is.SameAs(setStatus));
    });

    // ShouldRefreshBuilderTab
    Assert.Multiple(() =>
    {
      Assert.That(service.ShouldRefreshBuilderTab("st1", false, 1f), Is.False);
      Assert.That(service.ShouldRefreshBuilderTab("", true, 1f), Is.False);
      Assert.That(service.ShouldRefreshBuilderTab(null!, true, 1f), Is.False);
      Assert.That(service.ShouldRefreshBuilderTab("st1", true, 1f), Is.True);
    });
  }

  [Test]
  public void ToolsPrefabs_CoversMetadataMissingAssetAndHappyPath()
  {
    var module = ToolsPrefabs.Instance;
    Assert.Multiple(() =>
    {
      Assert.That(ToolsPrefabs.Id, Is.EqualTo("VehicleTools"));
      Assert.That(module.ModuleId, Is.EqualTo("VehicleTools"));
      Assert.That(module.ModGuid, Is.EqualTo(VehicleToolsPlugin.ModGuid));
      Assert.That(module.LoadOrder, Is.EqualTo(104));
    });

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));
    _fakeMaterial = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));

    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManagerPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManagerPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefabPrefix));
    PatchPrefix(AccessTools.Method(typeof(HarnessMechanismPrefab), nameof(HarnessMechanismPrefab.OnRegister)), nameof(HarnessOnRegisterPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorPrefabRegistry), nameof(RopeAnchorPrefabRegistry.OnRegister)), nameof(RopeAnchorOnRegisterPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeLadderPrefabRegistry), nameof(RopeLadderPrefabRegistry.OnRegister)), nameof(RopeLadderOnRegisterPrefix));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.Awake)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)), nameof(HelpersAddNetViewPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.SetWearNTear)), nameof(HelpersSetWearNTearPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixCollisionLayers), new[] { typeof(GameObject) }), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.HoistSnapPointsToPrefab), new[] { typeof(GameObject) }), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }), nameof(RegistryAddPiecePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)), nameof(GetPieceTableNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)), nameof(SetCategoryNamePrefix));

    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }
    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "ApplyPieceConfig") PatchPrefix(m, nameof(Skip));
    }
    foreach (var m in typeof(PieceConfig).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "Apply") PatchPrefix(m, nameof(Skip));
    }
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));

    var assetBundleType = AccessTools.TypeByName("UnityEngine.AssetBundle");
    if (assetBundleType != null)
    {
      PatchStrip(AccessTools.Method(assetBundleType, "LoadAsset", new[] { typeof(string), typeof(Type) }), nameof(AssetBundleLoadAssetPrefix));
    }
    PatchStrip(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(ReturnNull));
    PatchStrip(AccessTools.Method(typeof(Material), "CreateWithMaterial", new[] { typeof(Material), typeof(Material) }), nameof(CreateWithMaterialPrefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)), nameof(RendererGetMaterialPrefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)), nameof(RendererSetMaterialPrefix));
    PatchStrip(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LineRendererSetWidthPrefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), nameof(LineRendererGetWidthPrefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(RendererSetEnabledPrefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), nameof(RendererGetEnabledPrefix));

    // Missing asset path: _bundle == null
    BundleField!.SetValue(null, null);
    ToolsPrefabs.RegisterAnchorDockingAttachment();
    Assert.That(AddedPieces, Is.Empty);

    // Missing asset path: _bundle != null, asset == null
    BundleField.SetValue(null, RuntimeHelpers.GetUninitializedObject(BundleField.FieldType));
    _fakeBundleAsset = null;
    ToolsPrefabs.RegisterAnchorDockingAttachment();
    Assert.That(AddedPieces, Is.Empty);

    // Happy path via RegisterPrefabs()
    _fakeBundleAsset = new GameObject("anchor_dock");
    var mastGo = new GameObject("raft_mast");
    var mastLine = mastGo.AddComponent<LineRenderer>();
    RendererMaterials[mastLine] = _fakeMaterial;
    LoadValheimAssets.raftMast = mastGo;
    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));

    module.RegisterPrefabs();

    Assert.Multiple(() =>
    {
      Assert.That(_harnessRegisterCalls, Is.EqualTo(1));
      Assert.That(_ropeAnchorRegisterCalls, Is.EqualTo(1));
      Assert.That(_ropeLadderRegisterCalls, Is.EqualTo(1));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
    });

    var customPiece = AddedPieces[0];
    var prefab = customPiece.PiecePrefab;
    var ropeComp = prefab.GetComponent<RopeAnchorComponent>();
    var pieceComp = prefab.GetComponent<Piece>();
    var wntComp = prefab.GetComponent<WearNTear>();
    Assert.Multiple(() =>
    {
      Assert.That(prefab.name, Is.EqualTo(PrefabNames.DockAttachpoint));
      Assert.That(pieceComp.m_name, Is.EqualTo("$valheim_vehicles_dock_anchor_point"));
      Assert.That(pieceComp.m_description, Is.EqualTo("$valheim_vehicles_dock_anchor_point_desc"));
      Assert.That(ropeComp, Is.Not.Null);
      Assert.That(ropeComp.m_rope, Is.Not.Null);
      Assert.That(ropeComp.m_rope.widthMultiplier, Is.EqualTo(0.2f));
      Assert.That(ropeComp.m_rope.enabled, Is.False);
      Assert.That(wntComp.m_supports, Is.False);
    });
  }

  [Test]
  public void FabricationAndToolsServiceInterfaces_NoOpAndRegistries_BehaveSafely()
  {
    // NoOpFabricationService
    var noOpFab = NoOpFabricationService.Instance;
    Action<string> fabStationHandler = _ => { };
    noOpFab.OnStationStateChanged += fabStationHandler;
    noOpFab.OnStationStateChanged -= fabStationHandler;
    var dummyRoot = new GameObject("Root").transform;
    Assert.Multiple(() =>
    {
      Assert.That(noOpFab.IsFabricationActive, Is.False);
      Assert.That(noOpFab.IsVehicleFabricating(42), Is.False);
      Assert.That(noOpFab.ShouldRefreshBuilderTab("st", true, 1f), Is.False);
    });
    Assert.DoesNotThrow(() =>
    {
      noOpFab.OnVehicleStationStarted(dummyRoot, "st", false);
      noOpFab.ClearScrapHighlight();
      noOpFab.BuildStationBuilderTab(dummyRoot, "st", () => { }, _ => { });
      noOpFab.ResetBuilderSnapshotTracker();
    });

    // FabricationServiceRegistry
    var fabEvents = new List<IFabricationService>();
    Action<IFabricationService> fabRegHandler = s => fabEvents.Add(s);
    FabricationServiceRegistry.OnServiceChanged += fabRegHandler;
    try
    {
      Assert.Throws<ArgumentNullException>(() => FabricationServiceRegistry.Register(null!));
      var mockFab = Substitute.For<IFabricationService>();
      mockFab.IsFabricationActive.Returns(true);
      FabricationServiceRegistry.Register(mockFab);
      Assert.Multiple(() =>
      {
        Assert.That(FabricationServiceRegistry.IsFabricationActive, Is.True);
        Assert.That(FabricationServiceRegistry.Current, Is.SameAs(mockFab));
        Assert.That(fabEvents, Has.Count.EqualTo(1));
      });
      FabricationServiceRegistry.Unregister(null!);
      FabricationServiceRegistry.Unregister(NoOpFabricationService.Instance);
      Assert.That(FabricationServiceRegistry.Current, Is.SameAs(mockFab));
      FabricationServiceRegistry.Unregister(mockFab);
      Assert.Multiple(() =>
      {
        Assert.That(FabricationServiceRegistry.IsFabricationActive, Is.False);
        Assert.That(FabricationServiceRegistry.Current, Is.SameAs(NoOpFabricationService.Instance));
        Assert.That(fabEvents, Has.Count.EqualTo(2));
      });
      FabricationServiceRegistry.Register(mockFab);
      FabricationServiceRegistry.Reset();
      Assert.Multiple(() =>
      {
        Assert.That(FabricationServiceRegistry.Current, Is.SameAs(NoOpFabricationService.Instance));
        Assert.That(fabEvents, Has.Count.EqualTo(4));
      });
    }
    finally
    {
      FabricationServiceRegistry.OnServiceChanged -= fabRegHandler;
    }

    // NoOpToolsService
    var noOpTools = NoOpToolsService.Instance;
    GameObject? hover = dummyRoot.gameObject;
    Assert.Multiple(() =>
    {
      Assert.That(noOpTools.IsToolsModuleActive, Is.False);
      Assert.That(noOpTools.ShouldSuppressFallDamage(new object()), Is.False);
      Assert.That(noOpTools.IsDockAnchor(dummyRoot, out var da), Is.False);
      Assert.That(da, Is.Null);
      Assert.That(noOpTools.TryRegisterLadder(dummyRoot, new object()), Is.False);
      Assert.That(noOpTools.TryUnregisterLadder(dummyRoot, new object()), Is.False);
      Assert.That(noOpTools.IsLadderGameObject(dummyRoot.gameObject), Is.False);
      Assert.That(noOpTools.TryRedirectDraggedRopeHover(ref hover), Is.False);
      Assert.That(noOpTools.TryStepOffLadder(dummyRoot, new object()), Is.False);
      Assert.That(noOpTools.TryMoveOnLadder(dummyRoot, new object(), 1f), Is.False);
      Assert.That(noOpTools.TryCapturePieceRopeTargets(dummyRoot.gameObject, out var tgts), Is.False);
      Assert.That(tgts, Is.Null);
      Assert.That(noOpTools.TryCaptureRopeAnchor(dummyRoot.gameObject, out var ra), Is.False);
      Assert.That(ra, Is.Null);
      Assert.That(noOpTools.TryGetDockAttachPoint(null, out var apNull), Is.False);
      Assert.That(apNull, Is.Null);
      Assert.That(noOpTools.TryGetDockAttachPoint(dummyRoot, out var ap), Is.True);
      Assert.That(ap, Is.SameAs(dummyRoot));
    });
    Assert.DoesNotThrow(() =>
    {
      noOpTools.AddDockPoint(dummyRoot, dummyRoot);
      noOpTools.RemoveAllRopes(dummyRoot);
      noOpTools.ApplySerializedRopes(dummyRoot, Array.Empty<(int, byte)>());
    });

    // ToolsServiceRegistry
    var toolsEvents = new List<IToolsService>();
    Action<IToolsService> toolsRegHandler = s => toolsEvents.Add(s);
    ToolsServiceRegistry.OnServiceChanged += toolsRegHandler;
    try
    {
      Assert.Throws<ArgumentNullException>(() => ToolsServiceRegistry.Register(null!));
      var mockTools = Substitute.For<IToolsService>();
      mockTools.IsToolsModuleActive.Returns(true);
      ToolsServiceRegistry.Register(mockTools);
      Assert.Multiple(() =>
      {
        Assert.That(ToolsServiceRegistry.IsToolsModuleActive, Is.True);
        Assert.That(ToolsServiceRegistry.Current, Is.SameAs(mockTools));
        Assert.That(toolsEvents, Has.Count.EqualTo(1));
      });
      ToolsServiceRegistry.Unregister(null!);
      ToolsServiceRegistry.Unregister(NoOpToolsService.Instance);
      Assert.That(ToolsServiceRegistry.Current, Is.SameAs(mockTools));
      ToolsServiceRegistry.Unregister(mockTools);
      Assert.Multiple(() =>
      {
        Assert.That(ToolsServiceRegistry.IsToolsModuleActive, Is.False);
        Assert.That(ToolsServiceRegistry.Current, Is.SameAs(NoOpToolsService.Instance));
        Assert.That(toolsEvents, Has.Count.EqualTo(2));
      });
      ToolsServiceRegistry.Register(mockTools);
      ToolsServiceRegistry.Reset();
      Assert.Multiple(() =>
      {
        Assert.That(ToolsServiceRegistry.Current, Is.SameAs(NoOpToolsService.Instance));
        Assert.That(toolsEvents, Has.Count.EqualTo(4));
      });
    }
    finally
    {
      ToolsServiceRegistry.OnServiceChanged -= toolsRegHandler;
    }
  }

  private static string? _recordedToolsBundleName;
  private static AssetBundle? _recordedToolsBundle;
  private static int _fakeToolsUnpatchSelfCalls;

  private static bool ValidateCompatibilityFailPrefix(string addonName, int expectedMajorVersion, out string? errorMessage, ref bool __result)
  {
    errorMessage = "ABI mismatch";
    __result = false;
    return false;
  }

  private static bool InitModuleBundleRecordPrefix(string bundleName, AssetBundle? moduleBundle)
  {
    _recordedToolsBundleName = bundleName;
    _recordedToolsBundle = moduleBundle;
    return false;
  }

  private static bool GetMethodProvideUnpatchSelfPrefix(Type __instance, string __0, Type[] __1, ref MethodInfo? __result)
  {
    if (__instance == typeof(Harmony) && __0 == "UnpatchSelf")
    {
      __result = typeof(VehicleToolsPluginTests).GetMethod(nameof(FakeToolsUnpatchSelf), BindingFlags.Static | BindingFlags.NonPublic);
      return false;
    }
    return true;
  }

  private static void FakeToolsUnpatchSelf()
  {
    _fakeToolsUnpatchSelfCalls++;
  }

  [Test]
  public void PluginAwake_ReturnsEarlyWhenCoreIncompatible()
  {
    HarmonyHelper.PatchAllOverride = (_, _) => { };
    PatchPrefix(
      AccessTools.Method(typeof(ValheimVehicles.VehicleCoreApi), nameof(ValheimVehicles.VehicleCoreApi.ValidateCompatibility)),
      nameof(ValidateCompatibilityFailPrefix));

    var plugin = CreatePlugin(null);
    var awake = typeof(VehicleToolsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    awake.Invoke(plugin, null);

    Assert.Multiple(() =>
    {
      Assert.That(VehicleToolsPlugin.Instance, Is.SameAs(plugin));
      Assert.That(ToolsServiceRegistry.IsToolsModuleActive, Is.False);
      Assert.That(FabricationServiceRegistry.IsFabricationActive, Is.False);
      Assert.That(VehicleToolsPlugin.HarmonyInstance, Is.Null);
    });
  }

  [Test]
  public void PluginAwake_InitializesModuleBundleWhenEmbeddedBundlePresent()
  {
    _recordedToolsBundleName = null;
    _recordedToolsBundle = null;
    HarmonyHelper.PatchAllOverride = (_, _) => { };

    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr")?.SetValue(fakeBundle, new IntPtr(0x32001));
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", fakeBundle);

    PatchPrefix(
      AccessTools.Method(typeof(LoadValheimVehicleAssets), nameof(LoadValheimVehicleAssets.InitModuleBundle)),
      nameof(InitModuleBundleRecordPrefix));

    var plugin = CreatePlugin(null);
    var awake = typeof(VehicleToolsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleToolsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    try
    {
      awake.Invoke(plugin, null);
      Assert.Multiple(() =>
      {
        Assert.That(_recordedToolsBundleName, Is.EqualTo("valheim-vehicles-tools"));
        Assert.That(_recordedToolsBundle, Is.SameAs(fakeBundle));
      });
      onDestroy.Invoke(plugin, null);
    }
    finally
    {
      AssetBundleRegistry.UnregisterBundle("valheim-vehicles-tools");
      _recordedToolsBundleName = null;
      _recordedToolsBundle = null;
    }
  }

  [Test]
  public void PluginOnDestroy_InvokesUnpatchSelfWhenAvailable()
  {
    _fakeToolsUnpatchSelfCalls = 0;
    var plugin = CreatePlugin(null);
    var onDestroy = typeof(VehicleToolsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    PluginInstanceField?.SetValue(null, plugin);
    PluginHarmonyField?.SetValue(null, new Harmony($"test.vehicletools.unpatchself.{Guid.NewGuid():N}"));

    var getMethodTarget = typeof(Type).GetMethod("GetMethod", new[] { typeof(string), typeof(Type[]) });
    var patchHarmony = new Harmony($"test.vehicletools.getmethod.{Guid.NewGuid():N}");
    try
    {
      patchHarmony.Patch(
        getMethodTarget,
        prefix: new HarmonyMethod(typeof(VehicleToolsPluginTests), nameof(GetMethodProvideUnpatchSelfPrefix)));
      onDestroy.Invoke(plugin, null);
    }
    finally
    {
      patchHarmony.UnpatchAll(patchHarmony.Id);
    }

    Assert.Multiple(() =>
    {
      Assert.That(_fakeToolsUnpatchSelfCalls, Is.EqualTo(1));
      Assert.That(VehicleToolsPlugin.HarmonyInstance, Is.Null);
      Assert.That(VehicleToolsPlugin.Instance, Is.Null);
    });
  }
}
