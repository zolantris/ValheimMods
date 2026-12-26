using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimRAFT;
using ValheimRAFT.Prefabs;
using ValheimRAFT.Services;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Compat;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Injections;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Providers;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using Zolantris.ModUtils;
using Zolantris.ModUtils.BepInExAutoDoc;
using Zolantris.ModUtils.Interfaces;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class ValheimRaftPluginAndServiceTests
{
  private static readonly FieldInfo PluginQuittingField =
    typeof(ValheimRaftPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly FieldInfo PluginInstanceField =
    typeof(ValheimRaftPlugin).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly FieldInfo PluginLoggerField =
    typeof(BaseUnityPlugin).GetField("<Logger>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo PluginInfoField =
    typeof(BaseUnityPlugin).GetField("<Info>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo PluginConfigField =
    typeof(BaseUnityPlugin).GetField("<Config>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo PluginStartMethod =
    typeof(ValheimRaftPlugin).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo PluginOnDestroyMethod =
    typeof(ValheimRaftPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo PluginOnQuittingMethod =
    typeof(ValheimRaftPlugin).GetMethod("OnApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly MethodInfo PluginLoadCustomTexturesMethod =
    typeof(ValheimRaftPlugin).GetMethod("LoadCustomTextures", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ValheimRaftApiHostField =
    typeof(ValheimRAFT_API).GetField("_hostContext", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly FieldInfo OnVanillaPrefabsAvailableField =
    typeof(PrefabManager).GetField("OnVanillaPrefabsAvailable", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly FieldInfo SailAreaField =
    typeof(SailComponent).GetField("m_sailArea", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo MastSailClothField =
    typeof(MastComponent).GetField("m_sailCloth", BindingFlags.Instance | BindingFlags.Public)!;

  private static readonly FieldInfo MastVanillaSailClothField =
    typeof(MastComponent).GetField("m_vanillaSailCloth", BindingFlags.Instance | BindingFlags.Public)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempDir = string.Empty;
  private ConfigFile _tempConfig = null!;

  // Saved global state
  private object? _prevPluginInstance;
  private bool _prevQuitting;
  private AssetBundle? _prevVehicleBundle;
  private Texture? _prevSailTex;
  private Texture? _prevSailNormal;
  private Texture? _prevPatternChecker;
  private Texture? _prevPatternDot;
  private Texture? _prevPatternDot2;
  private Texture? _prevPatternStripe;
  private Texture? _prevLogoPirate;
  private Texture? _prevLogoStag;
  private object? _prevZNetInstance;
  private object? _prevZNetSceneInstance;
  private object? _prevApiHost;
  private Delegate? _prevOnVanillaPrefabsAvailable;
  private bool _prevAllowMeshCollision;
  private int _prevRenderQueueLevel;
  private float _prevHideAnchorTimer;
  private bool _prevHasAnchorTextHud;
  private List<SailComponent> _prevSailComponents = new();
  private List<AnchorMechanismController> _prevAnchorInstances = new();
  private ConfigEntry<string>? _prevPluginFolderName;
  private ConfigEntry<bool>? _prevHudAnchorTextAbove;
  private ConfigEntry<int>? _prevHudAnchorTimerCfg;
  private ConfigEntry<int>? _prevHudAnchorSizeCfg;
  private ConfigEntry<float>? _prevSailTier1Area;
  private ConfigEntry<float>? _prevSailTier2Area;
  private ConfigEntry<float>? _prevSailTier3Area;
  private ConfigEntry<float>? _prevSailTier4Area;

  // Harmony hook state
  private static readonly List<string> RegisteredPrefabCalls = new();
  private static readonly List<AssetBundle> InitRaftAssetBundles = new();
  private static bool _throwInInitRaftAssets;
  private static string? _recoveredCommandName;
  private static int _autoDocGenerateCalls;
  private static int _sailUpdateParentCalls;
  private static int _sailApplyLoadedCalls;
  private static int _sailSaveZdoCalls;
  private static int _sailRefreshMeshCollidersCalls;
  private static int _sailRefreshMaterialRenderQueuesCalls;
  private static readonly Dictionary<int, TextureWrapMode> TextureWrapModes = new();
  private static readonly Dictionary<int, FilterMode> TextureFilterModes = new();
  private static readonly HashSet<int> ValidZNetViewIds = new();
  private static Action? _capturedVanillaPrefabsCallback;
  private static uint _nextZdoId = 1000;
  private static object? _emptyNameObject;
  private static PrefabManager? _stubPrefabManager;
  private static PieceManager? _stubPieceManager;
  private static ZNetScene? _fakeZNetScene;
  private static string _staticTempDir = string.Empty;
  private static readonly Dictionary<(ZDOID, int), int> FakeZdoInts = new();
  private static readonly Dictionary<(ZDOID, int), Vector3> FakeZdoVec3s = new();

  private static Harmony? _staticCtorGuard;
  private static bool _configSyncIsLockedAssigned;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticCtorGuard != null) return;
    _staticCtorGuard = new Harmony("com.valheimraft.tests.stagef3.static_guard");
    var skip = new HarmonyMethod(typeof(ValheimRaftPluginAndServiceTests), nameof(SkipNoOp));
    var csType = typeof(ServerSync.ConfigSync);
    var vcType = csType.Assembly.GetType("ServerSync.VersionCheck");
    if (vcType?.TypeInitializer != null)
    {
      _staticCtorGuard.Patch(vcType.TypeInitializer, prefix: skip);
    }
    if (csType.TypeInitializer != null)
    {
      _staticCtorGuard.Patch(csType.TypeInitializer, prefix: skip);
    }
    var csCtor = AccessTools.Constructor(csType, new[] { typeof(string) });
    if (csCtor != null)
    {
      _staticCtorGuard.Patch(csCtor, prefix: skip);
    }
    var isLockedSetter = AccessTools.PropertySetter(csType, nameof(ServerSync.ConfigSync.IsLocked));
    if (isLockedSetter != null)
    {
      _staticCtorGuard.Patch(
        isLockedSetter,
        prefix: new HarmonyMethod(typeof(ValheimRaftPluginAndServiceTests), nameof(ConfigSync_SetIsLocked_Prefix)));
    }
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    _staticCtorGuard?.UnpatchAll(_staticCtorGuard.Id);
    _staticCtorGuard = null;
  }

  private static bool ConfigSync_SetIsLocked_Prefix(bool value)
  {
    _configSyncIsLockedAssigned = value;
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new RigidbodyHarnessModule());
    _harmony = new Harmony($"com.valheimraft.tests.stagef3.{Guid.NewGuid():N}");

    _tempDir = Path.Combine(Path.GetTempPath(), $"ValheimRaftF3Tests_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _staticTempDir = _tempDir;
    _tempConfig = new ConfigFile(Path.Combine(_tempDir, "test.cfg"), saveOnInit: false);

    // Save static state
    _prevPluginInstance = PluginInstanceField.GetValue(null);
    _prevQuitting = (bool)(PluginQuittingField.GetValue(null) ?? false);
    _prevVehicleBundle = LoadValheimVehicleAssets._bundle;
    _prevSailTex = LoadValheimRaftAssets.sailTexture;
    _prevSailNormal = LoadValheimRaftAssets.sailTextureNormal;
    _prevPatternChecker = LoadValheimRaftAssets.patternChecker;
    _prevPatternDot = LoadValheimRaftAssets.patternDot;
    _prevPatternDot2 = LoadValheimRaftAssets.patternDot2;
    _prevPatternStripe = LoadValheimRaftAssets.patternStripe;
    _prevLogoPirate = LoadValheimRaftAssets.logoPirateSkull;
    _prevLogoStag = LoadValheimRaftAssets.logoStag;
    _prevZNetInstance = ZNetInstanceField?.GetValue(null);
    _prevZNetSceneInstance = ZNetSceneInstanceField?.GetValue(null);
    _prevApiHost = ValheimRaftApiHostField?.GetValue(null);
    _prevOnVanillaPrefabsAvailable = OnVanillaPrefabsAvailableField?.GetValue(null) as Delegate;
    _prevAllowMeshCollision = SailComponent.Config_AllowMeshCollision;
    _prevRenderQueueLevel = SailComponent.RenderQueueLevel;
    _prevHideAnchorTimer = AnchorMechanismController.HideAnchorTimer;
    _prevHasAnchorTextHud = AnchorMechanismController.HasAnchorTextHud;
    _prevSailComponents = new List<SailComponent>(SailComponent.m_sailComponents);
    _prevAnchorInstances = new List<AnchorMechanismController>(AnchorMechanismController.Instances);
    _prevPluginFolderName = ModSupportConfig.PluginFolderName;
    _prevHudAnchorTextAbove = HudConfig.HudAnchorTextAboveAnchors;
    _prevHudAnchorTimerCfg = HudConfig.HudAnchorMessageTimer;
    _prevHudAnchorSizeCfg = HudConfig.HudAnchorTextSize;
    _prevSailTier1Area = PropulsionConfig.SailTier1Area;
    _prevSailTier2Area = PropulsionConfig.SailTier2Area;
    _prevSailTier3Area = PropulsionConfig.SailTier3Area;
    _prevSailTier4Area = PropulsionConfig.SailTier4Area;

    // Reset registries and hook counters
    RaftServiceRegistry.Reset();
    VehicleMovementRegistry.Reset();
    VehiclePieceModuleRegistry.Reset();
    AssetBundleRegistry.Reset();
    CustomTextureGroup.ClearGroups();

    RegisteredPrefabCalls.Clear();
    InitRaftAssetBundles.Clear();
    _throwInInitRaftAssets = false;
    _recoveredCommandName = null;
    _autoDocGenerateCalls = 0;
    _sailUpdateParentCalls = 0;
    _sailApplyLoadedCalls = 0;
    _sailSaveZdoCalls = 0;
    _sailRefreshMeshCollidersCalls = 0;
    _sailRefreshMaterialRenderQueuesCalls = 0;
    TextureWrapModes.Clear();
    TextureFilterModes.Clear();
    ValidZNetViewIds.Clear();
    _capturedVanillaPrefabsCallback = null;
    _fakeZNetScene = null;
    FakeZdoInts.Clear();
    FakeZdoVec3s.Clear();

    PluginQuittingField.SetValue(null, false);
    if (ZNetInstanceField != null) ZNetInstanceField.SetValue(null, null);
    if (ZNetSceneInstanceField != null) ZNetSceneInstanceField.SetValue(null, null);

    // Bind minimal configs needed by production paths
    ModSupportConfig.PluginFolderName = _tempConfig.Bind("ModSupport:Assets", "pluginFolderName", "");
    HudConfig.HudAnchorTextAboveAnchors = _tempConfig.Bind("Hud", "HudAnchorTextAboveAnchors", true);
    HudConfig.HudAnchorMessageTimer = _tempConfig.Bind("Hud", "HideAnchorStateMessageTimer", 7);
    HudConfig.HudAnchorTextSize = _tempConfig.Bind("Hud", "HudAnchorTextSize", 9);
    PropulsionConfig.SailTier1Area = _tempConfig.Bind("Propulsion", "SailTier1Area", 11f);
    PropulsionConfig.SailTier2Area = _tempConfig.Bind("Propulsion", "SailTier2Area", 22f);
    PropulsionConfig.SailTier3Area = _tempConfig.Bind("Propulsion", "SailTier3Area", 33f);
    PropulsionConfig.SailTier4Area = _tempConfig.Bind("Propulsion", "SailTier4Area", 44f);

    // Patch Texture wrapMode/filterMode native ICalls
    PatchPrefix(AccessTools.PropertySetter(typeof(Texture), nameof(Texture.wrapMode)), nameof(Texture_SetWrapMode));
    PatchPrefix(AccessTools.PropertySetter(typeof(Texture), nameof(Texture.filterMode)), nameof(Texture_SetFilterMode));

    // Patch Application.quitting add/remove so native event wiring doesn't throw
    var addQuitting = AccessTools.Method(typeof(Application), "add_quitting");
    var removeQuitting = AccessTools.Method(typeof(Application), "remove_quitting");
    if (addQuitting != null) PatchPrefix(addQuitting, nameof(SkipNoOp));
    if (removeQuitting != null) PatchPrefix(removeQuitting, nameof(SkipNoOp));

    // Patch PrefabManager.add_OnVanillaPrefabsAvailable to capture callback
    var addVanilla = AccessTools.Method(typeof(PrefabManager), "add_OnVanillaPrefabsAvailable");
    if (addVanilla != null) PatchPrefix(addVanilla, nameof(CaptureVanillaPrefabsCallback));

    // Patch ZNetView.IsValid for fake-ZDO tests
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid));
    // Patch LoadValheimRaftAssets.Init so we don't call AssetBundle.LoadAsset
    PatchPrefix(AccessTools.Method(typeof(LoadValheimRaftAssets), nameof(LoadValheimRaftAssets.Init)), nameof(InterceptInitRaftAssets));
    // Patch BepInExConfigAutoDoc.Generate so Start() doesn't write markdown files into repo
    PatchPrefix(AccessTools.Method(typeof(BepInExConfigAutoDoc), nameof(BepInExConfigAutoDoc.Generate)), nameof(InterceptAutoDoc));
    // Patch RecoverRaftConsoleCommand.RecoverRaftWithoutDryRun
    PatchPrefix(
      AccessTools.Method(typeof(RecoverRaftConsoleCommand), nameof(RecoverRaftConsoleCommand.RecoverRaftWithoutDryRun)),
      nameof(InterceptRecoverRaft));

    // Patch unrelated component lifecycle / native Unity math stubs
    PatchPrefix(AccessTools.Method(typeof(BoardingRampComponent), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehicleAnchorMechanismController), nameof(VehicleAnchorMechanismController.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.IsFlying)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(ZNetScene), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.UnregisterRPC)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.PropertyGetter(typeof(BepInEx.Paths), nameof(BepInEx.Paths.PluginPath)), nameof(Paths_GetPluginPath));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ZNetScene), nameof(ZNetScene.instance)), nameof(ZNetScene_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int), typeof(bool) }), nameof(Zdo_SetInt));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }), nameof(Zdo_GetInt));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(Vector3) }), nameof(Zdo_SetVec3));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(int), typeof(Vector3) }), nameof(Zdo_GetVec3));
    var increaseRev = AccessTools.Method(typeof(ZDO), "IncreaseDataRevision");
    if (increaseRev != null) PatchPrefix(increaseRev, nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Lerp), new[] { typeof(Quaternion), typeof(Quaternion), typeof(float) }), nameof(Quaternion_Lerp));
    PatchPrefix(AccessTools.Method(typeof(Quaternion), nameof(Quaternion.Slerp), new[] { typeof(Quaternion), typeof(Quaternion), typeof(float) }), nameof(Quaternion_Slerp));
    PatchPrefix(AccessTools.PropertyGetter(typeof(UnityEngine.Object), nameof(UnityEngine.Object.name)), nameof(Object_GetName));
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      RaftServiceRegistry.Reset();
      VehicleMovementRegistry.Reset();
      VehiclePieceModuleRegistry.Reset();
      AssetBundleRegistry.Reset();
      CustomTextureGroup.ClearGroups();

      PluginInstanceField.SetValue(null, _prevPluginInstance);
      PluginQuittingField.SetValue(null, _prevQuitting);
      LoadValheimVehicleAssets._bundle = _prevVehicleBundle!;
      LoadValheimRaftAssets.sailTexture = _prevSailTex!;
      LoadValheimRaftAssets.sailTextureNormal = _prevSailNormal!;
      LoadValheimRaftAssets.patternChecker = _prevPatternChecker;
      LoadValheimRaftAssets.patternDot = _prevPatternDot;
      LoadValheimRaftAssets.patternDot2 = _prevPatternDot2;
      LoadValheimRaftAssets.patternStripe = _prevPatternStripe;
      LoadValheimRaftAssets.logoPirateSkull = _prevLogoPirate;
      LoadValheimRaftAssets.logoStag = _prevLogoStag;
      if (ZNetInstanceField != null) ZNetInstanceField.SetValue(null, _prevZNetInstance);
      if (ZNetSceneInstanceField != null) ZNetSceneInstanceField.SetValue(null, _prevZNetSceneInstance);
      ValheimRaftApiHostField?.SetValue(null, _prevApiHost);
      OnVanillaPrefabsAvailableField?.SetValue(null, _prevOnVanillaPrefabsAvailable);
      SailComponent.Config_AllowMeshCollision = _prevAllowMeshCollision;
      SailComponent.RenderQueueLevel = _prevRenderQueueLevel;
      AnchorMechanismController.HideAnchorTimer = _prevHideAnchorTimer;
      AnchorMechanismController.HasAnchorTextHud = _prevHasAnchorTextHud;
      SailComponent.m_sailComponents.Clear();
      SailComponent.m_sailComponents.AddRange(_prevSailComponents);
      AnchorMechanismController.Instances.Clear();
      AnchorMechanismController.Instances.AddRange(_prevAnchorInstances);
      ModSupportConfig.PluginFolderName = _prevPluginFolderName!;
      HudConfig.HudAnchorTextAboveAnchors = _prevHudAnchorTextAbove!;
      HudConfig.HudAnchorMessageTimer = _prevHudAnchorTimerCfg!;
      HudConfig.HudAnchorTextSize = _prevHudAnchorSizeCfg!;
      PropulsionConfig.SailTier1Area = _prevSailTier1Area!;
      PropulsionConfig.SailTier2Area = _prevSailTier2Area!;
      PropulsionConfig.SailTier3Area = _prevSailTier3Area!;
      PropulsionConfig.SailTier4Area = _prevSailTier4Area!;

      ValidZNetViewIds.Clear();
      RegisteredPrefabCalls.Clear();
      InitRaftAssetBundles.Clear();
      TextureWrapModes.Clear();
      TextureFilterModes.Clear();
      _capturedVanillaPrefabsCallback = null;
      _emptyNameObject = null;
      _fakeZNetScene = null;
      FakeZdoInts.Clear();
      FakeZdoVec3s.Clear();
    }
    finally
    {
      _harmony.UnpatchAll(_harmony.Id);
      _unity.Dispose();
      if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
      {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best-effort cleanup */ }
      }
    }
  }

  #region Harmony Helpers

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Harmony target missing for prefix '{prefixName}'");
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(ValheimRaftPluginAndServiceTests), prefixName));
  }

  private static bool SkipNoOp() => false;

  private static bool Texture_SetWrapMode(Texture __instance, TextureWrapMode value)
  {
    TextureWrapModes[RuntimeHelpers.GetHashCode(__instance)] = value;
    return false;
  }

  private static bool Texture_SetFilterMode(Texture __instance, FilterMode value)
  {
    TextureFilterModes[RuntimeHelpers.GetHashCode(__instance)] = value;
    return false;
  }

  private static bool CaptureVanillaPrefabsCallback(Action value)
  {
    _capturedVanillaPrefabsCallback = value;
    return false;
  }

  private static bool ZNetView_IsValid(ZNetView __instance, ref bool __result)
  {
    if (ValidZNetViewIds.Contains(RuntimeHelpers.GetHashCode(__instance)))
    {
      __result = true;
      return false;
    }

    __result = ZNetViewZdoField.GetValue(__instance) != null;
    return false;
  }

  private static bool InterceptInitRaftAssets(AssetBundle assetBundle)
  {
    if (_throwInInitRaftAssets)
    {
      throw new InvalidOperationException("Simulated asset bundle init failure.");
    }

    InitRaftAssetBundles.Add(assetBundle);
    return false;
  }

  private static bool InterceptAutoDoc()
  {
    _autoDocGenerateCalls++;
    return false;
  }

  private static bool InterceptRecoverRaft(string commandName, float radius)
  {
    _recoveredCommandName = commandName;
    return false;
  }

  private static bool InterceptSailUpdateParent()
  {
    _sailUpdateParentCalls++;
    return false;
  }

  private static bool InterceptSailApplyLoadedData(StoredSailData data)
  {
    _sailApplyLoadedCalls++;
    return false;
  }

  private static bool InterceptSailSaveZdo()
  {
    _sailSaveZdoCalls++;
    return false;
  }

  private static bool InterceptRefreshAllMeshColliders()
  {
    _sailRefreshMeshCollidersCalls++;
    return false;
  }

  private static bool InterceptRefreshAllMaterialRenderQueues()
  {
    _sailRefreshMaterialRenderQueuesCalls++;
    return false;
  }

  private static bool InterceptRudderRegister() { RegisteredPrefabCalls.Add(nameof(ShipRudderPrefabs)); return false; }
  private static bool InterceptHullRegister() { RegisteredPrefabCalls.Add(nameof(ShipHullPrefabRegistry)); return false; }
  private static bool InterceptMastRegister() { RegisteredPrefabCalls.Add(nameof(CustomVehicleMastRegistry)); return false; }
  private static bool InterceptSailRegister() { RegisteredPrefabCalls.Add(nameof(SailPrefabs)); return false; }
  private static bool InterceptAnchorRegister() { RegisteredPrefabCalls.Add(nameof(AnchorPrefabs)); return false; }
  private static bool InterceptRampRegister() { RegisteredPrefabCalls.Add(nameof(RampPrefabRegistry)); return false; }

  private static bool Paths_GetPluginPath(ref string __result)
  {
    __result = _staticTempDir;
    return false;
  }

  private static bool ZNetScene_GetInstance(ref ZNetScene? __result)
  {
    __result = _fakeZNetScene;
    return false;
  }

  private static bool Zdo_SetInt(ZDO __instance, int hash, int value)
  {
    FakeZdoInts[(__instance.m_uid, hash)] = value;
    return false;
  }

  private static bool Zdo_GetInt(ZDO __instance, int hash, int defaultValue, ref int __result)
  {
    __result = FakeZdoInts.TryGetValue((__instance.m_uid, hash), out var value) ? value : defaultValue;
    return false;
  }

  private static bool Zdo_SetVec3(ZDO __instance, int hash, Vector3 value)
  {
    FakeZdoVec3s[(__instance.m_uid, hash)] = value;
    return false;
  }

  private static bool Zdo_GetVec3(ZDO __instance, int hash, Vector3 defaultValue, ref Vector3 __result)
  {
    __result = FakeZdoVec3s.TryGetValue((__instance.m_uid, hash), out var value) ? value : defaultValue;
    return false;
  }

  private static bool GetStubPrefabManager(ref PrefabManager __result)
  {
    __result = _stubPrefabManager ??= (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    return false;
  }

  private static bool GetStubPieceManager(ref PieceManager __result)
  {
    __result = _stubPieceManager ??= (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));
    return false;
  }

  private static bool Object_GetName(UnityEngine.Object __instance, ref string __result)
  {
    if (_emptyNameObject != null && ReferenceEquals(__instance, _emptyNameObject))
    {
      __result = string.Empty;
      return false;
    }
    return true;
  }

  private static bool Quaternion_Lerp(Quaternion a, Quaternion b, float t, ref Quaternion __result)
  {
    t = Mathf.Clamp01(t);
    var dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
    var bx = dot < 0f ? -b.x : b.x;
    var by = dot < 0f ? -b.y : b.y;
    var bz = dot < 0f ? -b.z : b.z;
    var bw = dot < 0f ? -b.w : b.w;
    var rx = a.x + (bx - a.x) * t;
    var ry = a.y + (by - a.y) * t;
    var rz = a.z + (bz - a.z) * t;
    var rw = a.w + (bw - a.w) * t;
    var mag = Mathf.Sqrt(rx * rx + ry * ry + rz * rz + rw * rw);
    __result = mag > 1e-6f ? new Quaternion(rx / mag, ry / mag, rz / mag, rw / mag) : Quaternion.identity;
    return false;
  }

  private static bool Quaternion_Slerp(Quaternion a, Quaternion b, float t, ref Quaternion __result)
  {
    t = Mathf.Clamp01(t);
    var dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
    var sign = dot < 0f ? -1f : 1f;
    dot = Mathf.Clamp(dot * sign, -1f, 1f);
    if (dot > 0.9995f)
    {
      return Quaternion_Lerp(a, b, t, ref __result);
    }

    var theta0 = Mathf.Acos(dot);
    var theta = theta0 * t;
    var sinTheta0 = Mathf.Sin(theta0);
    var s0 = Mathf.Cos(theta) - dot * Mathf.Sin(theta) / sinTheta0;
    var s1 = Mathf.Sin(theta) / sinTheta0 * sign;
    __result = new Quaternion(
      s0 * a.x + s1 * b.x,
      s0 * a.y + s1 * b.y,
      s0 * a.z + s1 * b.z,
      s0 * a.w + s1 * b.w);
    return false;
  }

  private static Texture CreateStubTexture()
  {
    return (Texture)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
  }

  private static AssetBundle CreateStubAssetBundle()
  {
    return (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
  }

  private static ZDO CreateStubZdo()
  {
    var zdo = new ZDO();
    zdo.m_uid = new ZDOID(1, ++_nextZdoId);
    return zdo;
  }

  private static void SetZdo(ZNetView nview, ZDO? zdo)
  {
    ZNetViewZdoField.SetValue(nview, zdo);
    if (zdo != null)
    {
      ValidZNetViewIds.Add(RuntimeHelpers.GetHashCode(nview));
    }
  }

  private ValheimRaftPlugin CreatePluginInstance(bool withLogger, bool withInfoAndConfig)
  {
    var plugin = (ValheimRaftPlugin)RuntimeHelpers.GetUninitializedObject(typeof(ValheimRaftPlugin));
    if (withLogger)
    {
      PluginLoggerField.SetValue(plugin, new ManualLogSource("ValheimRAFT.Test"));
    }
    else
    {
      PluginLoggerField.SetValue(plugin, null);
    }

    if (withInfoAndConfig)
    {
      var info = (BepInEx.PluginInfo)RuntimeHelpers.GetUninitializedObject(typeof(BepInEx.PluginInfo));
      PluginInfoField.SetValue(plugin, info);
      PluginConfigField.SetValue(plugin, _tempConfig);
    }
    else
    {
      PluginInfoField.SetValue(plugin, null);
      PluginConfigField.SetValue(plugin, null);
    }

    return plugin;
  }

  #endregion

  #region IRaftVehicleService / NoOpRaftVehicleService / RaftServiceRegistry

  [Test]
  public void NoOpRaftVehicleService_ReturnsSafeDefaultsAndNoOps()
  {
    var svc = NoOpRaftVehicleService.Instance;
    var go = new GameObject("Dummy");
    var comp = go.AddComponent<RudderComponent>();
    var mb = go.AddComponent<MastComponent>();

    Assert.That(svc.IsRaftModuleActive, Is.False);
    Assert.That(svc.IsMastComponent(comp), Is.False);
    Assert.That(svc.IsSailComponent(comp), Is.False);
    Assert.That(svc.IsRudderComponent(comp), Is.False);
    Assert.That(svc.IsBoardingRampComponent(comp), Is.False);
    Assert.That(svc.IsAnchorMechanismComponent(comp), Is.False);
    Assert.That(svc.IsSailPrefabName(PrefabNames.Tier2RaftMastName), Is.False);
    Assert.That(svc.IsSailPrefabName(null), Is.False);

    Assert.DoesNotThrow(() => svc.OnBoardingRampAdded(comp));
    Assert.DoesNotThrow(() => svc.InitializeAnchorComponent(comp, mb));
    Assert.That(svc.GetAnchorComponentState(comp), Is.EqualTo(0));
    Assert.DoesNotThrow(() => svc.ApplyVehicleAnchorState(comp, 2, "Anchored"));
    Assert.That(svc.GetAnchorStateText(2, false), Is.EqualTo(string.Empty));
    Assert.That(svc.GetSafeAnchorState(42), Is.EqualTo(42));
    Assert.That(svc.GetCustomSailsArea(go), Is.EqualTo(0f));
    Assert.That(svc.TryUpdateSailParent(comp), Is.False);
    Assert.That(svc.GetMastRotationTransform(go), Is.Null);
    Assert.That(svc.CountSails(go), Is.EqualTo(0));
    Assert.That(svc.DeleteAllSails(go, null), Is.EqualTo(0));
    Assert.That(svc.GetTieredSailAreaText(1), Is.EqualTo(string.Empty));
    Assert.DoesNotThrow(() => svc.SyncHudAnchorValues());
    Assert.DoesNotThrow(() => svc.SyncSailSettings(true, 3000, true));

    Assert.That(svc.TryCaptureSailZdoData(go, out var sailData), Is.False);
    Assert.That(sailData, Is.Null);
    Assert.That(svc.TryApplySailZdoData(go, new object()), Is.False);

    Assert.DoesNotThrow(() => svc.RecoverRaftWithoutDryRun("test"));
    Assert.DoesNotThrow(() => svc.UpdateMastVisual(mb, true, true, Quaternion.identity, 0.02f, 1f, Vector3.one));
    Assert.DoesNotThrow(() => svc.UpdateRudderPivot(comp, 15f));
  }

  [Test]
  public void RaftServiceRegistry_RegisterUnregisterReset_BehavesCorrectly()
  {
    RaftServiceRegistry.Reset();
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(NoOpRaftVehicleService.Instance));
    Assert.That(RaftServiceRegistry.IsRaftModuleActive, Is.False);

    RaftServiceRegistry.Register(RaftVehicleService.Instance);
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(RaftVehicleService.Instance));
    Assert.That(RaftServiceRegistry.IsRaftModuleActive, Is.True);

    // Unregistering a different instance must leave current intact.
    RaftServiceRegistry.Unregister(NoOpRaftVehicleService.Instance);
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(RaftVehicleService.Instance));

    // Unregistering matching instance reverts to NoOp.
    RaftServiceRegistry.Unregister(RaftVehicleService.Instance);
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(NoOpRaftVehicleService.Instance));

    // Registering null falls back to NoOp.
    RaftServiceRegistry.Register(RaftVehicleService.Instance);
    RaftServiceRegistry.Register(null!);
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(NoOpRaftVehicleService.Instance));

    RaftServiceRegistry.Register(RaftVehicleService.Instance);
    RaftServiceRegistry.Reset();
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(NoOpRaftVehicleService.Instance));
  }

  #endregion

  #region RaftMovementProvider

  [Test]
  public void RaftMovementProvider_DefaultBehaviorAndCallbacks()
  {
    var provider = new RaftMovementProvider();
    var ctx = new VehicleMovementContext(null, null, RaftMovementProvider.ModeId, 0.02f, true);

    Assert.That(provider.MovementModeId, Is.EqualTo("raft"));
    Assert.That(provider.CanMove(in ctx), Is.True);

    provider.FixedUpdatePhysics(in ctx);
    provider.UpdateControls(in ctx);
    provider.UpdateHud(in ctx);
    provider.OnVariantChanged(in ctx);

    Assert.That(provider.FixedUpdateCount, Is.EqualTo(1));
    Assert.That(provider.ControlUpdateCount, Is.EqualTo(1));
    Assert.That(provider.HudUpdateCount, Is.EqualTo(1));
    Assert.That(provider.VariantChangeCount, Is.EqualTo(1));

    var fixedDt = -1f;
    var controlDt = -1f;
    var hudDt = -1f;
    var variantDt = -1f;
    provider.CanMovePredicate = c => c.IsOwner;
    provider.OnFixedUpdatePhysics = c => fixedDt = c.DeltaTime;
    provider.OnUpdateControls = c => controlDt = c.DeltaTime;
    provider.OnUpdateHud = c => hudDt = c.DeltaTime;
    provider.OnVariantChangedCallback = c => variantDt = c.DeltaTime;

    Assert.That(provider.CanMove(in ctx), Is.True);
    var nonOwnerCtx = new VehicleMovementContext(null, null, RaftMovementProvider.ModeId, 0.05f, false);
    Assert.That(provider.CanMove(in nonOwnerCtx), Is.False);

    provider.FixedUpdatePhysics(in nonOwnerCtx);
    provider.UpdateControls(in nonOwnerCtx);
    provider.UpdateHud(in nonOwnerCtx);
    provider.OnVariantChanged(in nonOwnerCtx);

    Assert.That(provider.FixedUpdateCount, Is.EqualTo(2));
    Assert.That(provider.ControlUpdateCount, Is.EqualTo(2));
    Assert.That(provider.HudUpdateCount, Is.EqualTo(2));
    Assert.That(provider.VariantChangeCount, Is.EqualTo(2));
    Assert.That(fixedDt, Is.EqualTo(0.05f));
    Assert.That(controlDt, Is.EqualTo(0.05f));
    Assert.That(hudDt, Is.EqualTo(0.05f));
    Assert.That(variantDt, Is.EqualTo(0.05f));
  }

  #endregion

  #region RaftPieceModule

  [Test]
  public void RaftPieceModule_IsRaftPieceName_MatchesExpectedKeywords()
  {
    Assert.That(RaftPieceModule.IsRaftPieceName(null), Is.False);
    Assert.That(RaftPieceModule.IsRaftPieceName(""), Is.False);
    Assert.That(RaftPieceModule.IsRaftPieceName("wood_floor"), Is.False);
    Assert.That(RaftPieceModule.IsRaftPieceName("MySAILPrefab"), Is.True);
    Assert.That(RaftPieceModule.IsRaftPieceName("oak_mast"), Is.True);
    Assert.That(RaftPieceModule.IsRaftPieceName("iron_Rudder"), Is.True);
    Assert.That(RaftPieceModule.IsRaftPieceName("ShipAnchor"), Is.True);
    Assert.That(RaftPieceModule.IsRaftPieceName("SteeringWheel"), Is.True);
    Assert.That(RaftPieceModule.IsRaftPieceName(PrefabNames.ShipSteeringWheel), Is.True);
  }

  [Test]
  public void RaftPieceModule_TracksRemovesBoundsAndDestroys()
  {
    var module = new RaftPieceModule();
    Assert.That(module.ModuleId, Is.EqualTo("raft"));

    // Null piece ignored
    module.OnPieceAdded(null!, null);
    module.OnPieceRemoved(null!, null);
    Assert.That(module.TrackedPieces.Count, Is.EqualTo(0));

    // Piece with matching piece.name
    var sailGo = new GameObject("CustomSailGo");
    var sailPiece = sailGo.AddComponent<Piece>();
    sailPiece.name = "MBSail_1";
    module.OnPieceAdded(sailPiece, null);
    Assert.That(module.TrackedPieces.Contains(sailPiece), Is.True);

    // Piece with empty piece.name falls back to netView.gameObject.name
    var rudderGo = new GameObject("ValheimVehicles_Rudder");
    var rudderPiece = rudderGo.AddComponent<Piece>();
    _emptyNameObject = rudderPiece;
    var rudderNv = rudderGo.AddComponent<ZNetView>();
    module.OnPieceAdded(rudderPiece, rudderNv);
    _emptyNameObject = null;
    Assert.That(module.TrackedPieces.Contains(rudderPiece), Is.True);

    // Piece with empty name and null netView is ignored
    var orphanGo = new GameObject("sail_ignored_without_nv");
    var orphanPiece = orphanGo.AddComponent<Piece>();
    _emptyNameObject = orphanPiece;
    module.OnPieceAdded(orphanPiece, null);
    _emptyNameObject = null;
    Assert.That(module.TrackedPieces.Contains(orphanPiece), Is.False);

    // Non-raft piece ignored
    var floorGo = new GameObject("wood_floor");
    var floorPiece = floorGo.AddComponent<Piece>();
    floorPiece.name = "wood_floor";
    module.OnPieceAdded(floorPiece, null);
    Assert.That(module.TrackedPieces.Contains(floorPiece), Is.False);

    // Remove tracked piece
    module.OnPieceRemoved(sailPiece, null);
    Assert.That(module.TrackedPieces.Contains(sailPiece), Is.False);
    Assert.That(module.TrackedPieces.Count, Is.EqualTo(1));

    // Bounds recalculated
    var bounds = new Bounds(new Vector3(1f, 2f, 3f), new Vector3(4f, 5f, 6f));
    module.OnVehicleBoundsRecalculated(bounds);
    Assert.That(module.LastLocalBounds, Is.EqualTo(bounds));

    // Destroy clears tracked pieces and sets flag
    module.OnVehicleDestroyed();
    Assert.That(module.TrackedPieces.Count, Is.EqualTo(0));
    Assert.That(module.WasDestroyed, Is.True);
  }

  #endregion

  #region RaftPrefabs

  [Test]
  public void RaftPrefabs_MetadataAndRegisterPrefabs_HandlesAllBundleSources()
  {
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetStubPrefabManager));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetStubPieceManager));
    PatchPrefix(AccessTools.Method(typeof(ShipRudderPrefabs), nameof(ShipRudderPrefabs.OnRegister)), nameof(InterceptRudderRegister));
    PatchPrefix(AccessTools.Method(typeof(ShipHullPrefabRegistry), nameof(ShipHullPrefabRegistry.OnRegister)), nameof(InterceptHullRegister));
    PatchPrefix(AccessTools.Method(typeof(CustomVehicleMastRegistry), nameof(CustomVehicleMastRegistry.OnRegister)), nameof(InterceptMastRegister));
    PatchPrefix(AccessTools.Method(typeof(SailPrefabs), nameof(SailPrefabs.OnRegister)), nameof(InterceptSailRegister));
    PatchPrefix(AccessTools.Method(typeof(AnchorPrefabs), nameof(AnchorPrefabs.OnRegister)), nameof(InterceptAnchorRegister));
    PatchPrefix(AccessTools.Method(typeof(RampPrefabRegistry), nameof(RampPrefabRegistry.OnRegister)), nameof(InterceptRampRegister));

    var prefabs = RaftPrefabs.Instance;
    Assert.That(prefabs.ModuleId, Is.EqualTo("ValheimRAFT"));
    Assert.That(prefabs.ModGuid, Is.EqualTo(ValheimRaftPlugin.ModGuid));
    Assert.That(prefabs.LoadOrder, Is.EqualTo(101));

    // 1. No bundle anywhere -> skips Init, still registers all 6 registries
    LoadValheimVehicleAssets._bundle = null!;
    prefabs.RegisterPrefabs();
    Assert.That(InitRaftAssetBundles.Count, Is.EqualTo(0));
    Assert.That(RegisteredPrefabCalls, Is.EqualTo(new[]
    {
      nameof(ShipRudderPrefabs),
      nameof(ShipHullPrefabRegistry),
      nameof(CustomVehicleMastRegistry),
      nameof(SailPrefabs),
      nameof(AnchorPrefabs),
      nameof(RampPrefabRegistry)
    }));

    // 2. Fallback to LoadValheimVehicleAssets._bundle
    RegisteredPrefabCalls.Clear();
    var fallbackBundle = CreateStubAssetBundle();
    LoadValheimVehicleAssets._bundle = fallbackBundle;
    prefabs.RegisterPrefabs();
    Assert.That(InitRaftAssetBundles, Is.EqualTo(new[] { fallbackBundle }));
    Assert.That(RegisteredPrefabCalls.Count, Is.EqualTo(6));

    // 3. Dedicated bundle in AssetBundleRegistry takes precedence
    RegisteredPrefabCalls.Clear();
    InitRaftAssetBundles.Clear();
    var dedicatedBundle = CreateStubAssetBundle();
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-raft", dedicatedBundle);
    prefabs.RegisterPrefabs();
    Assert.That(InitRaftAssetBundles, Is.EqualTo(new[] { dedicatedBundle }));
    Assert.That(RegisteredPrefabCalls.Count, Is.EqualTo(6));
  }

  #endregion

  #region RaftVehicleService

  [Test]
  public void RaftVehicleService_ComponentTypeChecksAndSailPrefabNames()
  {
    var svc = RaftVehicleService.Instance;
    var go = new GameObject("Components");
    var mast = go.AddComponent<MastComponent>();
    var sail = go.AddComponent<SailComponent>();
    var rudder = go.AddComponent<RudderComponent>();
    var ramp = go.AddComponent<BoardingRampComponent>();
    var anchor = go.AddComponent<VehicleAnchorMechanismController>();
    var piece = go.AddComponent<Piece>();

    Assert.That(svc.IsRaftModuleActive, Is.True);

    Assert.That(svc.IsMastComponent(mast), Is.True);
    Assert.That(svc.IsMastComponent(piece), Is.False);
    Assert.That(svc.IsSailComponent(sail), Is.True);
    Assert.That(svc.IsSailComponent(piece), Is.False);
    Assert.That(svc.IsRudderComponent(rudder), Is.True);
    Assert.That(svc.IsRudderComponent(piece), Is.False);
    Assert.That(svc.IsBoardingRampComponent(ramp), Is.True);
    Assert.That(svc.IsBoardingRampComponent(piece), Is.False);
    Assert.That(svc.IsAnchorMechanismComponent(anchor), Is.True);
    Assert.That(svc.IsAnchorMechanismComponent(piece), Is.False);

    Assert.That(svc.IsSailPrefabName(null), Is.False);
    Assert.That(svc.IsSailPrefabName(""), Is.False);
    Assert.That(svc.IsSailPrefabName("wood_floor"), Is.False);
    Assert.That(svc.IsSailPrefabName(PrefabNames.Tier2RaftMastName), Is.True);
    Assert.That(svc.IsSailPrefabName(PrefabNames.Tier3RaftMastName), Is.True);
    Assert.That(svc.IsSailPrefabName(PrefabNames.Tier4RaftMastName), Is.True);
    // NOTE: Pre-existing bug in SailPrefabs.IsSail: uses `&&` instead of `||` between
    // Tier1RaftMastName ("MBRaftMast") and Tier1CustomSailName ("MBSail"), so neither
    // matches. Intentionally not asserting the buggy `false` return here.
  }

  [Test]
  public void RaftVehicleService_BoardingRampAndAnchorMethods()
  {
    var svc = RaftVehicleService.Instance;
    var go = new GameObject("AnchorAndRamp");
    var ramp = go.AddComponent<BoardingRampComponent>();
    var piece = go.AddComponent<Piece>();
    var anchor = go.AddComponent<VehicleAnchorMechanismController>();
    var vmGo = new GameObject("VehicleMovement");
    var vm = vmGo.AddComponent<VehicleMovementController>();
    var otherMb = go.AddComponent<RudderComponent>();

    // OnBoardingRampAdded ignores non-ramp and updates real ramp
    Assert.DoesNotThrow(() => svc.OnBoardingRampAdded(piece));
    Assert.DoesNotThrow(() => svc.OnBoardingRampAdded(ramp));
    var updateRampField = typeof(BoardingRampComponent).GetField("m_updateRamp", BindingFlags.Instance | BindingFlags.NonPublic)!;
    Assert.That((bool)updateRampField.GetValue(ramp)!, Is.True);

    // InitializeAnchorComponent: non-anchor is no-op
    Assert.DoesNotThrow(() => svc.InitializeAnchorComponent(piece, vm));

    // InitializeAnchorComponent: non-VehicleMovementController leaves MovementController null
    anchor.MovementController = null;
    svc.InitializeAnchorComponent(anchor, otherMb);
    Assert.That(anchor.MovementController, Is.Null);

    // InitializeAnchorComponent: assigns VehicleMovementController when null
    svc.InitializeAnchorComponent(anchor, vm);
    Assert.That(anchor.MovementController, Is.SameAs(vm));

    // InitializeAnchorComponent: preserves existing MovementController
    var vm2 = new GameObject("VehicleMovement2").AddComponent<VehicleMovementController>();
    svc.InitializeAnchorComponent(anchor, vm2);
    Assert.That(anchor.MovementController, Is.SameAs(vm));

    // GetAnchorComponentState / ApplyVehicleAnchorState
    Assert.That(svc.GetAnchorComponentState(piece), Is.EqualTo(0));
    Assert.DoesNotThrow(() => svc.ApplyVehicleAnchorState(piece, (int)AnchorState.Lowering, "Lowering"));

    anchor.currentState = AnchorState.Idle;
    Assert.That(svc.GetAnchorComponentState(anchor), Is.EqualTo((int)AnchorState.Idle));
    svc.ApplyVehicleAnchorState(anchor, (int)AnchorState.Lowering, "Lowering...");
    Assert.That(svc.GetAnchorComponentState(anchor), Is.EqualTo((int)AnchorState.Lowering));

    // GetAnchorStateText
    Assert.That(svc.GetAnchorStateText((int)AnchorState.Idle, false), Is.EqualTo("Idle"));
    Assert.That(svc.GetAnchorStateText((int)AnchorState.Anchored, true), Is.Not.Empty);
    Assert.That(svc.GetAnchorStateText((int)AnchorState.Idle, true), Is.Not.Empty);

    // GetSafeAnchorState
    Assert.That(svc.GetSafeAnchorState((int)AnchorState.Anchored), Is.EqualTo((int)AnchorState.Anchored));
    Assert.That(svc.GetSafeAnchorState(-99), Is.EqualTo((int)AnchorMechanismController.GetSafeAnchorState(-99)));

    // SyncHudAnchorValues updates static fields and existing instances
    AnchorMechanismController.Instances.Add(anchor);
    svc.SyncHudAnchorValues();
    Assert.That(AnchorMechanismController.HideAnchorTimer, Is.EqualTo(7));
    Assert.That(AnchorMechanismController.HasAnchorTextHud, Is.True);
    Assert.That(anchor.anchorTextSize, Is.EqualTo(9));
  }

  [Test]
  public void RaftVehicleService_SailAreaCountAndDelete()
  {
    var svc = RaftVehicleService.Instance;

    Assert.That(svc.GetCustomSailsArea(null!), Is.EqualTo(0f));
    Assert.That(svc.CountSails(null!), Is.EqualTo(0));
    Assert.That(svc.DeleteAllSails(null!, null), Is.EqualTo(0));

    var root = new GameObject("VehiclePieces");
    var childActive = new GameObject("ActiveSail");
    childActive.transform.SetParent(root.transform);
    var sail1 = childActive.AddComponent<SailComponent>();
    SailAreaField.SetValue(sail1, 12.5f);

    var childInactive = new GameObject("InactiveSail");
    childInactive.transform.SetParent(root.transform);
    var sail2 = childInactive.AddComponent<SailComponent>();
    SailAreaField.SetValue(sail2, 7.5f);
    childInactive.SetActive(false);

    // GetCustomSailsArea only scans active children (GetComponentsInChildren default)
    Assert.That(svc.GetCustomSailsArea(root), Is.EqualTo(12.5f).Within(0.001f));
    // CountSails includes inactive children
    Assert.That(svc.CountSails(root), Is.EqualTo(2));

    // DeleteAllSails with ZNetView + claimAndDestroy + ZNetScene.instance != null
    var nv1 = childActive.AddComponent<ZNetView>();
    _fakeZNetScene = new GameObject("FakeZNetScene").AddComponent<ZNetScene>();
    var claimed = new List<Component>();

    var deletedCount = svc.DeleteAllSails(root, c => claimed.Add(c));
    Assert.That(deletedCount, Is.EqualTo(2));
    Assert.That(claimed, Is.EqualTo(new Component[] { nv1 }));
    // childInactive had no ZNetView, so it was destroyed via UnityEngine.Object.Destroy
    Assert.That(childInactive == null, Is.True);
  }

  [Test]
  public void RaftVehicleService_TryUpdateSailParent_CoversAllBranches()
  {
    PatchPrefix(
      AccessTools.Method(typeof(SailComponent), nameof(SailComponent.UpdateSailParent), Type.EmptyTypes),
      nameof(InterceptSailUpdateParent));

    var svc = RaftVehicleService.Instance;

    // Null component
    Assert.That(svc.TryUpdateSailParent(null!), Is.False);

    // Non-ZNetView component with no ZNetView on GameObject
    var plainGo = new GameObject("Plain");
    var plainComp = plainGo.AddComponent<Piece>();
    Assert.That(svc.TryUpdateSailParent(plainComp), Is.False);

    // ZNetView with null ZDO
    var go = new GameObject(PrefabNames.Tier1CustomSailName + "(Clone)");
    var nv = go.AddComponent<ZNetView>();
    SetZdo(nv, null);
    Assert.That(svc.TryUpdateSailParent(nv), Is.False);

    // ZNetView with valid ZDO but wrong name prefix
    var wrongGo = new GameObject("NotASail");
    var wrongNv = wrongGo.AddComponent<ZNetView>();
    var wrongZdo = CreateStubZdo();
    wrongZdo.Set(SailComponent.SailParentIdHash, 123);
    SetZdo(wrongNv, wrongZdo);
    Assert.That(svc.TryUpdateSailParent(wrongNv), Is.False);

    // ZNetView with matching name but SailParentIdHash == 0
    var zeroZdo = CreateStubZdo();
    SetZdo(nv, zeroZdo);
    Assert.That(svc.TryUpdateSailParent(nv), Is.False);

    // Valid name and SailParentIdHash != 0, WITH parent -> returns true, does not call UpdateSailParent
    var parentGo = new GameObject("Parent");
    go.transform.SetParent(parentGo.transform);
    zeroZdo.Set(SailComponent.SailParentIdHash, 456);
    Assert.That(svc.TryUpdateSailParent(nv), Is.True);
    Assert.That(_sailUpdateParentCalls, Is.EqualTo(0));

    // Valid name and SailParentIdHash != 0, WITHOUT parent, with SailComponent -> calls UpdateSailParent
    go.transform.SetParent(null);
    go.AddComponent<SailComponent>();
    Assert.That(svc.TryUpdateSailParent(nv), Is.True);
    Assert.That(_sailUpdateParentCalls, Is.EqualTo(1));
  }

  [Test]
  public void RaftVehicleService_GetMastRotationTransform_And_TieredSailAreaText()
  {
    var svc = RaftVehicleService.Instance;

    Assert.That(svc.GetMastRotationTransform(null!), Is.Null);

    var noMast = new GameObject("NoMast");
    Assert.That(svc.GetMastRotationTransform(noMast), Is.Null);

    var mastGo = new GameObject("Mast");
    var mast = mastGo.AddComponent<MastComponent>();
    mast.m_rotationTransform = null;
    Assert.That(svc.GetMastRotationTransform(mastGo), Is.Null);

    var rotChild = new GameObject("Rotation").transform;
    rotChild.SetParent(mastGo.transform);
    mast.m_rotationTransform = rotChild;
    Assert.That(svc.GetMastRotationTransform(mastGo), Is.SameAs(rotChild));

    Assert.That(svc.GetTieredSailAreaText(1), Does.Contain("11"));
    Assert.That(svc.GetTieredSailAreaText(2), Does.Contain("22"));
    Assert.That(svc.GetTieredSailAreaText(3), Does.Contain("33"));
    Assert.That(svc.GetTieredSailAreaText(4), Does.Contain("44"));
    Assert.That(svc.GetTieredSailAreaText(99), Is.EqualTo(string.Empty));
  }

  [Test]
  public void RaftVehicleService_SyncSailSettings_And_RecoverRaft()
  {
    PatchPrefix(
      AccessTools.Method(typeof(SailComponent), nameof(SailComponent.RefreshAllMeshColliders)),
      nameof(InterceptRefreshAllMeshColliders));
    PatchPrefix(
      AccessTools.Method(typeof(SailComponent), nameof(SailComponent.RefreshAllMaterialRenderQueues)),
      nameof(InterceptRefreshAllMaterialRenderQueues));

    var svc = RaftVehicleService.Instance;

    svc.SyncSailSettings(true, 3100, refreshExisting: false);
    Assert.That(SailComponent.Config_AllowMeshCollision, Is.True);
    Assert.That(SailComponent.RenderQueueLevel, Is.EqualTo(3100));
    Assert.That(_sailRefreshMeshCollidersCalls, Is.EqualTo(0));
    Assert.That(_sailRefreshMaterialRenderQueuesCalls, Is.EqualTo(0));

    svc.SyncSailSettings(false, 2450, refreshExisting: true);
    Assert.That(SailComponent.Config_AllowMeshCollision, Is.False);
    Assert.That(SailComponent.RenderQueueLevel, Is.EqualTo(2450));
    Assert.That(_sailRefreshMeshCollidersCalls, Is.EqualTo(1));
    Assert.That(_sailRefreshMaterialRenderQueuesCalls, Is.EqualTo(1));

    svc.RecoverRaftWithoutDryRun("customrecover");
    Assert.That(_recoveredCommandName, Is.EqualTo("customrecover"));
  }

  [Test]
  public void RaftVehicleService_TryCaptureAndApplySailZdoData()
  {
    PatchPrefix(
      AccessTools.Method(typeof(SailComponent), nameof(SailComponent.ApplyLoadedSailData)),
      nameof(InterceptSailApplyLoadedData));
    PatchPrefix(
      AccessTools.Method(typeof(SailComponent), nameof(SailComponent.SaveZdo)),
      nameof(InterceptSailSaveZdo));

    var svc = RaftVehicleService.Instance;

    // Null GameObject
    Assert.That(svc.TryCaptureSailZdoData(null!, out var data), Is.False);
    Assert.That(data, Is.Null);
    Assert.That(svc.TryApplySailZdoData(null!, new StoredSailData()), Is.False);

    // Wrong payload type
    var noSailGo = new GameObject("NoSail");
    Assert.That(svc.TryCaptureSailZdoData(noSailGo, out data), Is.False);
    Assert.That(svc.TryApplySailZdoData(noSailGo, "wrong-type"), Is.False);
    Assert.That(svc.TryApplySailZdoData(noSailGo, new StoredSailData()), Is.False);

    // SailComponent with null m_nview
    var sailGo = new GameObject("Sail");
    var sail = sailGo.AddComponent<SailComponent>();
    sail.m_nview = null!;
    Assert.That(svc.TryCaptureSailZdoData(sailGo, out data), Is.False);
    Assert.That(svc.TryApplySailZdoData(sailGo, new StoredSailData()), Is.False);

    // SailComponent with m_nview having null ZDO
    var nv = sailGo.AddComponent<ZNetView>();
    sail.m_nview = nv;
    SetZdo(nv, null);
    Assert.That(svc.TryCaptureSailZdoData(sailGo, out data), Is.False);
    Assert.That(svc.TryApplySailZdoData(sailGo, new StoredSailData()), Is.False);

    // Valid sail + ZDO
    var zdo = CreateStubZdo();
    zdo.Set(SailComponent.m_sailCornersCountHash, 3);
    zdo.Set(SailComponent.m_sailCorner1Hash, new Vector3(0f, 0f, 0f));
    zdo.Set(SailComponent.m_sailCorner2Hash, new Vector3(1f, 0f, 0f));
    zdo.Set(SailComponent.m_sailCorner3Hash, new Vector3(0f, 2f, 0f));
    zdo.Set(SailComponent.m_mainHashRefHash, 77);
    SetZdo(nv, zdo);

    Assert.That(svc.TryCaptureSailZdoData(sailGo, out data), Is.True);
    Assert.That(data, Is.InstanceOf<StoredSailData>());
    var captured = (StoredSailData)data!;
    Assert.That(captured.MainHash, Is.EqualTo(77));
    Assert.That(captured.SailCorners.Count, Is.EqualTo(3));

    Assert.That(svc.TryApplySailZdoData(sailGo, captured), Is.True);
    Assert.That(_sailApplyLoadedCalls, Is.EqualTo(1));
    Assert.That(_sailSaveZdoCalls, Is.EqualTo(1));
  }

  [Test]
  public void RaftVehicleService_UpdateMastVisual_And_UpdateRudderPivot()
  {
    var svc = RaftVehicleService.Instance;
    var nonMatch = new GameObject("NonMatch").AddComponent<Piece>();
    Assert.DoesNotThrow(() => svc.UpdateMastVisual(nonMatch, true, true, Quaternion.Euler(0f, 30f, 0f), 0.1f, 0.5f, Vector3.one));
    Assert.DoesNotThrow(() => svc.UpdateRudderPivot(nonMatch, 25f));

    var mastGo = new GameObject("Mast");
    var mast = mastGo.AddComponent<MastComponent>();
    MastSailClothField.SetValue(mast, null);
    MastVanillaSailClothField.SetValue(mast, null);

    var windRot = Quaternion.Euler(0f, 45f, 0f);
    mast.m_allowSailRotation = true;
    mast.m_rotationTransform = null;

    // Without m_rotationTransform, wind sync sets mast.transform.localRotation
    svc.UpdateMastVisual(mast, true, isWindSync: true, windRot, 0.5f, 1f, Vector3.one);
    Assert.That(Quaternion.Angle(mast.transform.localRotation, windRot), Is.LessThan(0.01f));

    // Without m_rotationTransform, non-wind sync lerps toward identity
    svc.UpdateMastVisual(mast, true, isWindSync: false, windRot, 0.5f, 1f, Vector3.one);
    Assert.That(Quaternion.Angle(mast.transform.localRotation, Quaternion.identity), Is.LessThan(Quaternion.Angle(windRot, Quaternion.identity)));

    // With m_rotationTransform
    var rotChild = new GameObject("Yard").transform;
    rotChild.SetParent(mastGo.transform);
    mast.m_rotationTransform = rotChild;
    svc.UpdateMastVisual(mast, true, isWindSync: true, windRot, 0.5f, 1f, Vector3.one);
    Assert.That(Quaternion.Angle(rotChild.localRotation, windRot), Is.LessThan(0.01f));

    svc.UpdateMastVisual(mast, true, isWindSync: false, windRot, 0.5f, 1f, Vector3.one);
    Assert.That(Quaternion.Angle(rotChild.localRotation, Quaternion.identity), Is.LessThan(Quaternion.Angle(windRot, Quaternion.identity)));

    // When allowBaseGameSailRotation is false, rotation is unchanged
    var frozenRot = rotChild.localRotation;
    svc.UpdateMastVisual(mast, allowBaseGameSailRotation: false, isWindSync: true, windRot, 0.5f, 1f, Vector3.one);
    Assert.That(Quaternion.Angle(rotChild.localRotation, frozenRot), Is.LessThan(0.001f));

    // Rudder pivot null vs assigned
    var rudderGo = new GameObject("Rudder");
    var rudder = rudderGo.AddComponent<RudderComponent>();
    rudder.PivotPoint = null!;
    Assert.DoesNotThrow(() => svc.UpdateRudderPivot(rudder, 30f));

    var pivot = new GameObject("Pivot").transform;
    pivot.SetParent(rudderGo.transform);
    pivot.localRotation = Quaternion.identity;
    rudder.PivotPoint = pivot;
    svc.UpdateRudderPivot(rudder, 60f);
    Assert.That(Quaternion.Angle(pivot.localRotation, Quaternion.Euler(0f, 30f, 0f)), Is.LessThan(0.1f));
  }

  #endregion

  #region ValheimRaftPlugin

  [Test]
  public void ValheimRaftPlugin_StaticMetadata_MatchesConstants()
  {
    Assert.That(ValheimRaftPlugin.Author, Is.EqualTo("zolantris"));
    Assert.That(ValheimRaftPlugin.ModName, Is.EqualTo("ValheimRAFT"));
    Assert.That(ValheimRaftPlugin.ModGuid, Is.EqualTo("zolantris.ValheimRAFT"));
    Assert.That(ValheimRaftPlugin.HarmonyGuid, Is.EqualTo(ValheimRaftPlugin.ModGuid));
    Assert.That(ValheimRaftPlugin.GetPluginName(), Is.EqualTo("ValheimRAFT"));
    Assert.That(ValheimRaftPlugin.GetPluginVersion(), Is.EqualTo(ValheimRaftPlugin.Version));
    Assert.That(ValheimRaftPlugin.ModConfigSync, Is.Not.Null);
    Assert.That(ValheimRaftPlugin.ModConfigSync.ModRequired, Is.True);
    Assert.That(_configSyncIsLockedAssigned, Is.True);
  }

  [Test]
  public void ValheimRaftPlugin_AwakeStartOnDestroy_RegistersAndUnregistersCleanly()
  {
    var plugin = CreatePluginInstance(withLogger: true, withInfoAndConfig: true);

    plugin.Awake();
    Assert.That(ValheimRaftPlugin.Instance, Is.SameAs(plugin));
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(RaftVehicleService.Instance));
    Assert.That(VehicleMovementRegistry.IsRegistered(RaftMovementProvider.ModeId), Is.True);
    Assert.That(VehiclePieceModuleRegistry.IsRegistered(RaftPieceModule.Id), Is.True);
    Assert.That(AssetBundleRegistry.GetOrderedPrefabModules().Count, Is.EqualTo(1));
    Assert.That(VehicleMovementRegistry.TryCreate(RaftMovementProvider.ModeId, out var createdProvider), Is.True);
    Assert.That(createdProvider, Is.InstanceOf<RaftMovementProvider>());
    Assert.That(VehiclePieceModuleRegistry.CreateModulesForVehicle().Count, Is.EqualTo(1));

    // Trigger captured OnVanillaPrefabsAvailable callback while ZNet.instance == null
    LoadValheimVehicleAssets._bundle = null!;
    Assert.That(_capturedVanillaPrefabsCallback, Is.Not.Null);
    Assert.DoesNotThrow(() => _capturedVanillaPrefabsCallback!.Invoke());
    Assert.That(CustomTextureGroup.Get("Sails"), Is.Not.Null);
    Assert.That(CustomTextureGroup.Get("Patterns"), Is.Not.Null);
    Assert.That(CustomTextureGroup.Get("Logos"), Is.Not.Null);

    // Start calls GenerateAutoDocs only in Debug builds when Info != null && Config != null
    PluginStartMethod.Invoke(plugin, null);
    Assert.That(_autoDocGenerateCalls, Is.EqualTo(ModEnvironment.IsDebug ? 1 : 0));

    // OnDestroy when NOT quitting unregisters all services/modules
    PluginOnDestroyMethod.Invoke(plugin, null);
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(NoOpRaftVehicleService.Instance));
    Assert.That(VehicleMovementRegistry.IsRegistered(RaftMovementProvider.ModeId), Is.False);
    Assert.That(VehiclePieceModuleRegistry.IsRegistered(RaftPieceModule.Id), Is.False);
    Assert.That(AssetBundleRegistry.GetOrderedPrefabModules().Count, Is.EqualTo(0));
  }

  [Test]
  public void ValheimRaftPlugin_AwakeWithoutLogger_AndOnDestroyWhileQuitting_KeepRegistrations()
  {
    var plugin = CreatePluginInstance(withLogger: false, withInfoAndConfig: false);
    plugin.Awake();

    PluginStartMethod.Invoke(plugin, null);
    Assert.That(_autoDocGenerateCalls, Is.EqualTo(0));

    PluginOnQuittingMethod.Invoke(null, null);
    PluginOnDestroyMethod.Invoke(plugin, null);

    // Early return on quitting preserves registrations
    Assert.That(RaftServiceRegistry.Current, Is.SameAs(RaftVehicleService.Instance));
    Assert.That(VehicleMovementRegistry.IsRegistered(RaftMovementProvider.ModeId), Is.True);
    Assert.That(VehiclePieceModuleRegistry.IsRegistered(RaftPieceModule.Id), Is.True);
  }

  [Test]
  public void ValheimRaftPlugin_LoadCustomTextures_ConfiguresWrapFilterAndNormals_AndCatchesExceptions()
  {
    var plugin = CreatePluginInstance(withLogger: true, withInfoAndConfig: false);

    // Arrange fallback bundle + sailTexture == null to trigger Init
    var fallbackBundle = CreateStubAssetBundle();
    LoadValheimVehicleAssets._bundle = fallbackBundle;
    LoadValheimRaftAssets.sailTexture = null!;

    // Seed each texture group with textures having BOTH normal != null and normal == null
    var sailTex = CreateStubTexture();
    var sailNormal = CreateStubTexture();
    var patTex = CreateStubTexture();
    var patNormal = CreateStubTexture();
    var logoTex = CreateStubTexture();
    var logoNormal = CreateStubTexture();

    CustomTextureGroup.GetOrCreate("Sails").AddTexture("seeded_sail", new CustomTexture { Texture = sailTex, Normal = sailNormal });
    CustomTextureGroup.GetOrCreate("Patterns").AddTexture("seeded_pat", new CustomTexture { Texture = patTex, Normal = patNormal });
    CustomTextureGroup.GetOrCreate("Logos").AddTexture("seeded_logo", new CustomTexture { Texture = logoTex, Normal = logoNormal });

    PluginLoadCustomTexturesMethod.Invoke(plugin, null);

    Assert.That(InitRaftAssetBundles, Is.EqualTo(new[] { fallbackBundle }));
    Assert.That(TextureWrapModes[RuntimeHelpers.GetHashCode(sailTex)], Is.EqualTo(TextureWrapMode.Clamp));
    Assert.That(TextureWrapModes[RuntimeHelpers.GetHashCode(sailNormal)], Is.EqualTo(TextureWrapMode.Clamp));
    Assert.That(TextureFilterModes[RuntimeHelpers.GetHashCode(patTex)], Is.EqualTo(FilterMode.Point));
    Assert.That(TextureWrapModes[RuntimeHelpers.GetHashCode(patTex)], Is.EqualTo(TextureWrapMode.Repeat));
    Assert.That(TextureWrapModes[RuntimeHelpers.GetHashCode(patNormal)], Is.EqualTo(TextureWrapMode.Repeat));
    Assert.That(TextureWrapModes[RuntimeHelpers.GetHashCode(logoTex)], Is.EqualTo(TextureWrapMode.Clamp));
    Assert.That(TextureWrapModes[RuntimeHelpers.GetHashCode(logoNormal)], Is.EqualTo(TextureWrapMode.Clamp));

    // Exception path is caught and logged without propagating
    _throwInInitRaftAssets = true;
    Assert.DoesNotThrow(() => PluginLoadCustomTexturesMethod.Invoke(plugin, null));
  }

  [Test]
  public void ValheimRaftAssembly_ForwardsCoreTypesToVehicleCore_AndRaftTranslationsWork()
  {
    var forwarded = typeof(ValheimRaftPlugin).Assembly.GetForwardedTypes();
    Assert.That(forwarded, Does.Contain(typeof(ValheimVehicles.Components.VehicleManager)));
    Assert.That(forwarded, Does.Contain(typeof(ValheimVehicles.VehicleCoreApi)));
    Assert.That(typeof(ValheimVehicles.Components.VehicleManager).Assembly.GetName().Name, Is.EqualTo("VehicleCore"));

    Zolantris.ModUtils.LocalizationHelper.Reset();
    ValheimRAFT.Integrations.RaftTranslations.Initialize("src/ValheimRAFT/Assets/Translations");
    Assert.That(ValheimRAFT.Integrations.RaftTranslations.AnchorStateAnchored, Is.EqualTo("Anchored"));
    Assert.That(ValheimRAFT.Integrations.RaftTranslations.WaterVehicleName, Is.EqualTo("Water Vehicle"));
    Zolantris.ModUtils.LocalizationHelper.Reset();
  }

  [Test]
  public void RaftPieceModule_CategorizesAndClearsAllRaftPieceSets()
  {
    var module = new RaftPieceModule();
    var names = new[]
    {
      "MBSail", "MBRaftMast", "ValheimVehicles_ShipRudderBasic",
      "ValheimVehicles_ShipAnchor_Wood", "MBBoardingRamp",
      "ValheimVehicles_hull_floor_2x2_wood", "RamBlade", "ShipSteeringWheel"
    };

    var pieces = new List<Piece>();
    foreach (var name in names)
    {
      var go = new GameObject(name);
      var piece = go.AddComponent<Piece>();
      piece.name = name;
      pieces.Add(piece);
      module.OnPieceAdded(piece, null);
    }

    Assert.That(module.TrackedPieces, Has.Count.EqualTo(names.Length));
    Assert.That(module.HasActiveAnchor, Is.True);
    Assert.That(module.Sails, Has.Count.EqualTo(1));
    Assert.That(module.Masts, Has.Count.EqualTo(1));
    Assert.That(module.Rudders, Has.Count.EqualTo(1));
    Assert.That(module.Anchors, Has.Count.EqualTo(1));
    Assert.That(module.BoardingRamps, Has.Count.EqualTo(1));
    Assert.That(module.Hulls, Has.Count.EqualTo(1));
    Assert.That(module.Rams, Has.Count.EqualTo(1));
    Assert.That(module.SteeringWheels, Has.Count.EqualTo(1));

    module.OnPieceRemoved(pieces[3], null);
    Assert.That(module.HasActiveAnchor, Is.False);

    module.OnVehicleDestroyed();
    Assert.That(module.WasDestroyed, Is.True);
    Assert.That(module.TrackedPieces, Is.Empty);
  }

  [Test]
  public void ValheimRaftPlugin_DeclaresHardDependencyOnVehicleCoreAndVehicleTools()
  {
    var deps = typeof(ValheimRaftPlugin).GetCustomAttributes<BepInDependency>(inherit: false);
    var depMap = new Dictionary<string, BepInDependency>(StringComparer.Ordinal);
    foreach (var dep in deps)
    {
      depMap[dep.DependencyGUID] = dep;
    }

    Assert.That(depMap.ContainsKey(ValheimVehicles.VehicleCoreApi.PluginGuid), Is.True);
    Assert.That(depMap[ValheimVehicles.VehicleCoreApi.PluginGuid].Flags, Is.EqualTo(BepInDependency.DependencyFlags.HardDependency));
    Assert.That(depMap.ContainsKey("zolantris.VehicleTools"), Is.True);
    Assert.That(depMap["zolantris.VehicleTools"].Flags, Is.EqualTo(BepInDependency.DependencyFlags.HardDependency));
    Assert.That(depMap["zolantris.VehicleTools"].MinimumVersion, Is.EqualTo(new System.Version(7, 0, 0)));
  }

  #endregion
}
