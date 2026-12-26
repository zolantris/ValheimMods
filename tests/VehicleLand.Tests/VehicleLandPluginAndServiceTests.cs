using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx;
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
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Enums;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Providers;
using ValheimVehicles.SharedScripts;
using VehicleLand.Prefabs;
using VehicleLand.Services;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace VehicleLand.Tests;

[TestFixture]
[NonParallelizable]
public class VehicleLandPluginAndServiceTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.vehicleland.stage_f1";
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private static Harmony? _staticCtorGuard;
  private string _tempDir = null!;

  // Saved global state
  private VehicleLandPlugin? _origPluginInstance;
  private bool _origIsQuitting;
  private object? _origModConfigSync;
  private GameObject? _origFallbackTreadPrefab;
  private GameObject? _origFallbackWheelPrefab;
  private GameObject? _origTankTreadsAsset;
  private GameObject? _origWheelSingleAsset;
  private GameObject? _origVehicleLandAsset;
  private ConfigEntry<bool>? _origEnableLandVehicles;
  private Action<LogLevel, string>? _origLogSink;
  private LogLevel _origActiveLogLevel;
  private LogLevel _origGlobalLogLevel;
  private CaptureLogListener? _logListener;
  private readonly List<LogLevel> _loggedLevels = new();
  private readonly List<string> _loggedMessages = new();

  // Per-test Harmony hook state
  private static PrefabManager? _fakePrefabManager;
  private static bool _configSyncIsLockedAssigned;
  private static bool _throwOnMigrate;
  private static int _migrateCalls;
  private static string? _lastMigratePath;
  private static string? _lastMigrateSection;
  private static int _createClonedPrefabCalls;
  private static string? _lastClonedPrefabName;
  private static GameObject? _lastClonedSourcePrefab;
  private static GameObject? _nextClonedPrefab;
  private static int _createBaseVehiclePrefabCalls;
  private static GameObject? _lastBaseVehiclePrefab;
  private static VehicleVariant _lastBaseVehicleVariant;
  private static int _addPieceForPrefabCalls;
  private static string? _lastAddPieceForPrefabName;
  private static GameObject? _lastAddPieceForPrefabObj;
  private static Piece? _lastConfiguredPiece;
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly List<PieceConfig?> CapturedPieceConfigs = new();
  private static RequirementConfig[]? _fakeLandRequirements;
  private static bool _useFakeLandRequirements;
  private static readonly List<string> CategoryCalls = new();
  private static bool _useFakeConfigSyncGetter;
  private static ConfigSync? _fakeConfigSync;
  private static bool _returnEmptyConfigFilePath;

  private sealed class CaptureLogListener : ILogListener
  {
    private readonly List<LogLevel> _levels;
    private readonly List<string> _messages;

    public CaptureLogListener(List<LogLevel> levels, List<string> messages)
    {
      _levels = levels;
      _messages = messages;
    }

    public void LogEvent(object sender, LogEventArgs eventArgs)
    {
      _levels.Add(eventArgs.Level);
      _messages.Add(eventArgs.Data?.ToString() ?? string.Empty);
    }

    public void Dispose() { }
  }

  private sealed class DummyBasePiecesController : BasePiecesController { }

  private sealed class UnrelatedMonoBehaviour : MonoBehaviour { }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticCtorGuard != null) return;
    _staticCtorGuard = new Harmony($"{HarmonyId}.static_guard");
    var skip = new HarmonyMethod(typeof(VehicleLandPluginAndServiceTests), nameof(SkipMethod));

    var csType = typeof(ConfigSync);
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

    var isLockedSetter = AccessTools.PropertySetter(csType, nameof(ConfigSync.IsLocked));
    if (isLockedSetter != null)
    {
      _staticCtorGuard.Patch(
        isLockedSetter,
        prefix: new HarmonyMethod(typeof(VehicleLandPluginAndServiceTests), nameof(ConfigSync_SetIsLocked_Prefix)));
    }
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
    _unity.UseModule(new ValheimVehicles.Tests.RailSystem.RigidbodyHarnessModule());

    _tempDir = Path.Combine(Path.GetTempPath(), $"vv_vehicleland_f1_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);

    _loggedLevels.Clear();
    _loggedMessages.Clear();
    _origLogSink = LoggerProvider.FallbackLogSink;
    _origActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _origGlobalLogLevel = (LogLevel)(typeof(LoggerProvider).GetField("GlobalLogLevel", AnyStatic)?.GetValue(null) ?? LogLevel.All);
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    SetStaticField(typeof(LoggerProvider), "GlobalLogLevel", LogLevel.All);
    LoggerProvider.FallbackLogSink = (level, msg) =>
    {
      _loggedLevels.Add(level);
      _loggedMessages.Add(msg);
    };
    _logListener = new CaptureLogListener(_loggedLevels, _loggedMessages);
    BepInEx.Logging.Logger.Listeners.Add(_logListener);

    SaveStaticState();
    ResetStaticRegistries();
    ResetHookState();

    _harmony = new Harmony(HarmonyId);
    PatchIntegrationBoundaries();
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      _harmony?.UnpatchAll(HarmonyId);
    }
    finally
    {
      UnsubscribeApplicationQuitting();
      ResetStaticRegistries();
      RestoreStaticState();
      ResetHookState();

      LoggerProvider.ActiveLogLevel = _origActiveLogLevel;
      SetStaticField(typeof(LoggerProvider), "GlobalLogLevel", _origGlobalLogLevel);
      LoggerProvider.FallbackLogSink = _origLogSink;
      if (_logListener != null)
      {
        BepInEx.Logging.Logger.Listeners.Remove(_logListener);
        _logListener = null;
      }

      if (Directory.Exists(_tempDir))
      {
        try { Directory.Delete(_tempDir, true); } catch { /* best-effort cleanup */ }
      }

      _unity.Dispose();
    }
  }

  private void SaveStaticState()
  {
    _origPluginInstance = VehicleLandPlugin.Instance;
    _origIsQuitting = (bool)(typeof(VehicleLandPlugin).GetField("_isApplicationQuitting", AnyStatic)?.GetValue(null) ?? false);
    _origModConfigSync = typeof(VehicleLandPlugin).GetField("_modConfigSync", AnyStatic)?.GetValue(null);
    _origFallbackTreadPrefab = MovingTreadComponent.fallbackTreadPrefab;
    _origFallbackWheelPrefab = MovingTreadComponent.fallbackWheelPrefab;
    _origTankTreadsAsset = LoadValheimVehicleAssets.TankTreadsSingle;
    _origWheelSingleAsset = LoadValheimVehicleAssets.WheelSingle;
    _origVehicleLandAsset = LoadValheimVehicleAssets.VehicleLand;
    _origEnableLandVehicles = PrefabConfig.EnableLandVehicles;
  }

  private void RestoreStaticState()
  {
    SetStaticField(typeof(VehicleLandPlugin), "Instance", _origPluginInstance);
    SetStaticField(typeof(VehicleLandPlugin), "_isApplicationQuitting", _origIsQuitting);
    SetStaticField(typeof(VehicleLandPlugin), "_modConfigSync", _origModConfigSync);
    MovingTreadComponent.fallbackTreadPrefab = _origFallbackTreadPrefab!;
    MovingTreadComponent.fallbackWheelPrefab = _origFallbackWheelPrefab!;
    LoadValheimVehicleAssets.TankTreadsSingle = _origTankTreadsAsset!;
    LoadValheimVehicleAssets.WheelSingle = _origWheelSingleAsset!;
    LoadValheimVehicleAssets.VehicleLand = _origVehicleLandAsset!;
    SetStaticField(typeof(PrefabConfig), nameof(PrefabConfig.EnableLandVehicles), _origEnableLandVehicles);
  }

  private static void ResetStaticRegistries()
  {
    LandVehicleServiceRegistry.Reset();
    VehicleMovementRegistry.Reset();
    AssetBundleRegistry.Reset();
    PowerServiceRegistry.Reset();
    MovingTreadComponent.fallbackTreadPrefab = null!;
    MovingTreadComponent.fallbackWheelPrefab = null!;
    SetStaticField(typeof(VehicleLandPlugin), "Instance", null);
    SetStaticField(typeof(VehicleLandPlugin), "_isApplicationQuitting", false);
  }

  private static void ResetHookState()
  {
    _fakePrefabManager = null;
    _configSyncIsLockedAssigned = false;
    _throwOnMigrate = false;
    _migrateCalls = 0;
    _lastMigratePath = null;
    _lastMigrateSection = null;
    _createClonedPrefabCalls = 0;
    _lastClonedPrefabName = null;
    _lastClonedSourcePrefab = null;
    _nextClonedPrefab = null;
    _createBaseVehiclePrefabCalls = 0;
    _lastBaseVehiclePrefab = null;
    _lastBaseVehicleVariant = default;
    _addPieceForPrefabCalls = 0;
    _lastAddPieceForPrefabName = null;
    _lastAddPieceForPrefabObj = null;
    _lastConfiguredPiece = null;
    AddedPieces.Clear();
    CapturedPieceConfigs.Clear();
    _fakeLandRequirements = null;
    _useFakeLandRequirements = false;
    CategoryCalls.Clear();
    _useFakeConfigSyncGetter = false;
    _fakeConfigSync = null;
    _returnEmptyConfigFilePath = false;
  }

  private static void UnsubscribeApplicationQuitting()
  {
    var quittingMethod = typeof(VehicleLandPlugin).GetMethod("OnApplicationQuitting", AnyStatic);
    if (quittingMethod == null) return;
    var handler = (Action)Delegate.CreateDelegate(typeof(Action), quittingMethod);
    Application.quitting -= handler;
  }

  private void PatchIntegrationBoundaries()
  {
    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));

    // Skip component Awakes/OnEnables that require full Unity scenes/assets
    PatchPrefix(AccessTools.Method(typeof(BaseUnityPlugin), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "OnEnable"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "OnDisable"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(MovingTreadComponent), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(MovingTreadComponent), "Start"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(MovingTreadComponent), nameof(MovingTreadComponent.GenerateTreads)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ConvexHullAPI), "Awake"), nameof(SkipMethod));

    // BepInEx ConfigFile.ConfigFilePath hook for testing empty path branch
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(ConfigFile), nameof(ConfigFile.ConfigFilePath)),
      nameof(ConfigFile_GetConfigFilePath_Prefix));

    // Config migration seam
    PatchPrefix(
      AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateFromValheimRaft)),
      nameof(LegacyConfigMigrator_Prefix));

    // Jotunn / prefab registration integration boundaries
    var bepUtilsType = AccessTools.TypeByName("Jotunn.Utils.BepInExUtils");
    if (bepUtilsType != null)
    {
      PatchAllOverloads(bepUtilsType, "GetPluginInfoFromAssembly", nameof(BepInExUtils_GetPluginInfo_Prefix));
    }

    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(AnyInstance))
      {
        PatchPrefix(ctor, nameof(SkipMethod));
      }
    }

    PatchAllOverloads(typeof(CustomPiece), "ApplyPieceConfig", nameof(SkipMethod));
    PatchPrefix(
      AccessTools.Constructor(typeof(CustomPiece), new[] { typeof(GameObject), typeof(bool), typeof(PieceConfig) }),
      nameof(CustomPiece_Ctor_Prefix));
    PatchAllOverloads(typeof(PieceConfig), "Apply", nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(SkipMethod));

    PatchPrefix(
      AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)),
      nameof(PrefabManager_GetInstance_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(PrefabManager_CreateClonedPrefab_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePrefabs), nameof(VehiclePrefabs.CreateBaseVehiclePrefab)),
      nameof(VehiclePrefabs_CreateBaseVehiclePrefab_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(VehiclePrefabs), nameof(VehiclePrefabs.GetLandVehicleRequirements)),
      nameof(VehiclePrefabs_GetLandVehicleRequirements_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(Helpers_AddPieceForPrefab_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }),
      nameof(Registry_AddPiece_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)),
      nameof(Registry_GetPieceTableName_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)),
      nameof(Registry_SetCategoryName_Prefix));
    PatchPrefix(
      AccessTools.PropertyGetter(typeof(VehicleLandPlugin), nameof(VehicleLandPlugin.ModConfigSync)),
      nameof(VehicleLandPlugin_GetModConfigSync_Prefix));

    // MeshCollider is a Physics component; ensure AddComponent works without native ECall errors
    var getIsTrigger = AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger));
    if (getIsTrigger != null)
    {
      PatchStrip(getIsTrigger, nameof(SkipMethod));
    }
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    if (target.DeclaringType != null && target.DeclaringType != target.ReflectedType) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleLandPluginAndServiceTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string methodName, string prefixName)
  {
    foreach (var m in type.GetMethods(AnyStatic | AnyInstance))
    {
      if (m.Name != methodName) continue;
      if (m.DeclaringType != type) continue;
      _harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleLandPluginAndServiceTests), prefixName));
    }
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleLandPluginAndServiceTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleLandPluginAndServiceTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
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

  private static bool SkipMethod() => false;

  private static bool CustomPiece_Ctor_Prefix(PieceConfig __2)
  {
    CapturedPieceConfigs.Add(__2);
    return true;
  }

  private static bool ConfigFile_GetConfigFilePath_Prefix(ref string __result)
  {
    if (_returnEmptyConfigFilePath)
    {
      __result = string.Empty;
      return false;
    }

    return true;
  }

  private static bool LegacyConfigMigrator_Prefix(string targetConfigPath, string sectionName, ref int __result)
  {
    _migrateCalls++;
    _lastMigratePath = targetConfigPath;
    _lastMigrateSection = sectionName;
    if (_throwOnMigrate)
    {
      throw new IOException("Simulated land config migration failure");
    }

    __result = 0;
    return false;
  }

  private static bool BepInExUtils_GetPluginInfo_Prefix(ref BepInEx.PluginInfo? __result)
  {
    __result = null;
    return false;
  }

  private static bool PrefabManager_GetInstance_Prefix(ref PrefabManager? __result)
  {
    __result = _fakePrefabManager;
    return false;
  }

  private static bool PrefabManager_CreateClonedPrefab_Prefix(string name, GameObject prefab, ref GameObject __result)
  {
    _createClonedPrefabCalls++;
    _lastClonedPrefabName = name;
    _lastClonedSourcePrefab = prefab;
    __result = _nextClonedPrefab != null ? _nextClonedPrefab : new GameObject(name);
    return false;
  }

  private static bool VehiclePrefabs_CreateBaseVehiclePrefab_Prefix(GameObject prefab, VehicleVariant variant, ref GameObject __result)
  {
    _createBaseVehiclePrefabCalls++;
    _lastBaseVehiclePrefab = prefab;
    _lastBaseVehicleVariant = variant;
    __result = prefab;
    return false;
  }

  private static bool VehiclePrefabs_GetLandVehicleRequirements_Prefix(ref RequirementConfig[] __result)
  {
    if (_useFakeLandRequirements)
    {
      __result = _fakeLandRequirements ?? Array.Empty<RequirementConfig>();
      return false;
    }

    return true;
  }

  private static bool Helpers_AddPieceForPrefab_Prefix(string prefabName, GameObject prefab, ref Piece __result)
  {
    _addPieceForPrefabCalls++;
    _lastAddPieceForPrefabName = prefabName;
    _lastAddPieceForPrefabObj = prefab;
    var piece = prefab.GetComponent<Piece>();
    if (piece == null)
    {
      piece = prefab.AddComponent<Piece>();
    }

    _lastConfiguredPiece = piece;
    __result = piece;
    return false;
  }

  private static bool Registry_AddPiece_Prefix(CustomPiece customPiece, bool defaultEnabled, ref bool __result)
  {
    AddedPieces.Add(customPiece);
    __result = true;
    return false;
  }

  private static bool Registry_GetPieceTableName_Prefix(ref string __result)
  {
    __result = "_ValheimVehiclesPieceTable";
    return false;
  }

  private static bool Registry_SetCategoryName_Prefix(string val, ref string __result)
  {
    CategoryCalls.Add(val);
    __result = val;
    return false;
  }

  private static bool VehicleLandPlugin_GetModConfigSync_Prefix(ref ConfigSync __result)
  {
    if (_useFakeConfigSyncGetter)
    {
      __result = _fakeConfigSync ??= (ConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(ConfigSync));
      return false;
    }

    return true;
  }

  private static void SetStaticField(Type type, string fieldName, object? value)
  {
    var field = type.GetField(fieldName, AnyStatic) ?? type.GetField($"<{fieldName}>k__BackingField", AnyStatic);
    field?.SetValue(null, value);
  }

  private static void SetInstanceMember(object target, string name, object? value)
  {
    for (var t = target.GetType(); t != null; t = t.BaseType)
    {
      var field = t.GetField(name, AnyInstance) ?? t.GetField($"<{name}>k__BackingField", AnyInstance);
      if (field != null)
      {
        field.SetValue(target, value);
        return;
      }

      var prop = t.GetProperty(name, AnyInstance);
      if (prop != null && prop.CanWrite)
      {
        prop.SetValue(target, value);
        return;
      }
    }

    Assert.Fail($"Member '{name}' not found on {target.GetType().FullName}.");
  }

  private VehicleLandPlugin CreatePlugin(ConfigFile? configFile)
  {
    var go = new GameObject("VehicleLandPluginHost");
    go.SetActive(false);
    var plugin = (VehicleLandPlugin)RuntimeHelpers.GetUninitializedObject(typeof(VehicleLandPlugin));
    _unity.Registry.RegisterComponent(go, plugin);
    var logger = BepInEx.Logging.Logger.CreateLogSource(VehicleLandPlugin.ModName);
    SetInstanceMember(plugin, "Logger", logger);
    SetInstanceMember(plugin, "Config", configFile);
    return plugin;
  }

  private ConfigFile CreateTempConfigFile(string fileName)
  {
    var path = Path.Combine(_tempDir, fileName);
    return new ConfigFile(path, false) { SaveOnConfigSet = false };
  }

  private static MethodInfo GetMethod(Type type, string name, bool isStatic)
  {
    var flags = (isStatic ? BindingFlags.Static : BindingFlags.Instance) | BindingFlags.Public | BindingFlags.NonPublic;
    var method = type.GetMethod(name, flags);
    Assert.That(method, Is.Not.Null, $"Method '{name}' not found on {type.FullName}.");
    return method!;
  }

  // =========================================================================
  // ILandVehicleService / NoOpLandVehicleService / LandVehicleServiceRegistry
  // =========================================================================

  [Test]
  public void NoOpLandVehicleService_ReturnsDefaultsAndDoesNotMutateFallbacks()
  {
    var service = NoOpLandVehicleService.Instance;
    var vehicleGo = new GameObject("Vehicle");
    var treadPrefab = new GameObject("Tread");
    var wheelPrefab = new GameObject("Wheel");

    Assert.Multiple(() =>
    {
      Assert.That(service, Is.SameAs(NoOpLandVehicleService.Instance));
      Assert.That(service.IsLandModuleActive, Is.False);
      Assert.That(service.AttachOrGetController(vehicleGo, null), Is.Null);
      Assert.That(service.AttachOrGetController(null!, null), Is.Null);
    });

    Assert.DoesNotThrow(() => service.EnsureFallbackPrefabs(treadPrefab, wheelPrefab));
    Assert.Multiple(() =>
    {
      Assert.That(MovingTreadComponent.fallbackTreadPrefab == null, Is.True);
      Assert.That(MovingTreadComponent.fallbackWheelPrefab == null, Is.True);
    });
  }

  [Test]
  public void LandVehicleServiceRegistry_RegisterUnregisterAndResetBehaveSafely()
  {
    Assert.Multiple(() =>
    {
      Assert.That(LandVehicleServiceRegistry.Current, Is.SameAs(NoOpLandVehicleService.Instance));
      Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.False);
    });

    var service = LandVehicleService.Instance;
    LandVehicleServiceRegistry.Register(service);
    Assert.Multiple(() =>
    {
      Assert.That(LandVehicleServiceRegistry.Current, Is.SameAs(service));
      Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.True);
    });

    // Unregistering a different instance must leave the active service intact
    LandVehicleServiceRegistry.Unregister(NoOpLandVehicleService.Instance);
    Assert.That(LandVehicleServiceRegistry.Current, Is.SameAs(service));

    // Unregistering the active instance reverts to NoOp
    LandVehicleServiceRegistry.Unregister(service);
    Assert.Multiple(() =>
    {
      Assert.That(LandVehicleServiceRegistry.Current, Is.SameAs(NoOpLandVehicleService.Instance));
      Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.False);
    });

    // Register(null) falls back to NoOp
    LandVehicleServiceRegistry.Register(service);
    LandVehicleServiceRegistry.Register(null!);
    Assert.That(LandVehicleServiceRegistry.Current, Is.SameAs(NoOpLandVehicleService.Instance));

    // Reset reverts active service to NoOp
    LandVehicleServiceRegistry.Register(service);
    LandVehicleServiceRegistry.Reset();
    Assert.Multiple(() =>
    {
      Assert.That(LandVehicleServiceRegistry.Current, Is.SameAs(NoOpLandVehicleService.Instance));
      Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.False);
    });
  }

  // =========================================================================
  // LandVehicleService
  // =========================================================================

  [Test]
  public void LandVehicleService_AttachOrGetController_GuardsNullAttachesAndReusesController()
  {
    var service = LandVehicleService.Instance;
    Assert.That(service.IsLandModuleActive, Is.True);
    Assert.That(service.AttachOrGetController(null!, null), Is.Null);

    var vehicleGo = new GameObject("LandVehicle");
    var piecesGo = new GameObject("Pieces");
    var pieces = piecesGo.AddComponent<DummyBasePiecesController>();
    var unrelated = piecesGo.AddComponent<UnrelatedMonoBehaviour>();

    // First attach creates component and assigns BasePiecesController
    var attached = service.AttachOrGetController(vehicleGo, pieces);
    Assert.That(attached, Is.Not.Null);
    var concrete = attached as VehicleLandMovementController;
    Assert.That(concrete != null, Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(concrete!.pieceController, Is.SameAs(pieces));
      Assert.That(concrete.inputTurnForce, Is.EqualTo(0f));
      Assert.That(concrete.inputMovement, Is.EqualTo(0f));
    });

    // Dirty runtime inputs and re-attach with non-BasePiecesController MonoBehaviour:
    // must reuse existing controller, clear inputs, and set pieceController to null
    concrete!.inputTurnForce = 0.85f;
    concrete.inputMovement = -0.6f;

    var reused = service.AttachOrGetController(vehicleGo, unrelated);
    Assert.Multiple(() =>
    {
      Assert.That(reused, Is.SameAs(attached));
      Assert.That(vehicleGo.GetComponents<VehicleLandMovementController>().Length, Is.EqualTo(1));
      Assert.That(concrete.pieceController, Is.Null);
      Assert.That(concrete.inputTurnForce, Is.EqualTo(0f));
      Assert.That(concrete.inputMovement, Is.EqualTo(0f));
    });

    // Re-attach with null piecesController also clears pieceController cleanly
    concrete.pieceController = pieces;
    concrete.inputTurnForce = -0.3f;
    concrete.inputMovement = 0.4f;
    var reusedNull = service.AttachOrGetController(vehicleGo, null);
    Assert.Multiple(() =>
    {
      Assert.That(reusedNull, Is.SameAs(attached));
      Assert.That(concrete.pieceController, Is.Null);
      Assert.That(concrete.inputTurnForce, Is.EqualTo(0f));
      Assert.That(concrete.inputMovement, Is.EqualTo(0f));
    });
  }

  [Test]
  public void LandVehicleService_EnsureFallbackPrefabs_SetsOnlyWhenMissing()
  {
    var service = LandVehicleService.Instance;
    var tread1 = new GameObject("Tread1");
    var tread2 = new GameObject("Tread2");
    var wheel1 = new GameObject("Wheel1");
    var wheel2 = new GameObject("Wheel2");

    // Null inputs leave null fields unchanged
    service.EnsureFallbackPrefabs(null, null);
    Assert.Multiple(() =>
    {
      Assert.That(MovingTreadComponent.fallbackTreadPrefab == null, Is.True);
      Assert.That(MovingTreadComponent.fallbackWheelPrefab == null, Is.True);
    });

    // Setting tread only leaves wheel null
    service.EnsureFallbackPrefabs(tread1, null);
    Assert.Multiple(() =>
    {
      Assert.That(MovingTreadComponent.fallbackTreadPrefab, Is.SameAs(tread1));
      Assert.That(MovingTreadComponent.fallbackWheelPrefab == null, Is.True);
    });

    // Setting wheel fills wheel while preserving existing tread
    service.EnsureFallbackPrefabs(tread2, wheel1);
    Assert.Multiple(() =>
    {
      Assert.That(MovingTreadComponent.fallbackTreadPrefab, Is.SameAs(tread1));
      Assert.That(MovingTreadComponent.fallbackWheelPrefab, Is.SameAs(wheel1));
    });

    // Subsequent calls with new prefabs or nulls do not overwrite existing fallbacks
    service.EnsureFallbackPrefabs(tread2, wheel2);
    service.EnsureFallbackPrefabs(null, null);
    Assert.Multiple(() =>
    {
      Assert.That(MovingTreadComponent.fallbackTreadPrefab, Is.SameAs(tread1));
      Assert.That(MovingTreadComponent.fallbackWheelPrefab, Is.SameAs(wheel1));
    });
  }

  // =========================================================================
  // LandMovementProvider
  // =========================================================================

  [Test]
  public void LandMovementProvider_CanMove_RespectsPowerServiceRegistryAndPredicate()
  {
    var provider = new LandMovementProvider();
    var ctx = new VehicleMovementContext(null, null, LandMovementProvider.ModeId, 0.02f, true);

    Assert.That(LandMovementProvider.ModeId, Is.EqualTo("land"));
    Assert.That(provider.MovementModeId, Is.EqualTo("land"));

    // PowerSystem inactive -> always returns true without invoking predicate
    var predicateInvoked = false;
    provider.CanMovePredicate = c =>
    {
      predicateInvoked = true;
      return false;
    };
    Assert.That(PowerServiceRegistry.IsPowerSystemActive, Is.False);
    Assert.Multiple(() =>
    {
      Assert.That(provider.CanMove(in ctx), Is.True);
      Assert.That(predicateInvoked, Is.False);
    });

    // PowerSystem active with null predicate -> returns true
    var activePower = Substitute.For<IPowerService>();
    activePower.IsPowerSystemActive.Returns(true);
    PowerServiceRegistry.Register(activePower);

    provider.CanMovePredicate = null;
    Assert.That(provider.CanMove(in ctx), Is.True);

    // PowerSystem active with false predicate -> returns false and forwards context
    VehicleMovementContext capturedCtx = default;
    provider.CanMovePredicate = c =>
    {
      predicateInvoked = true;
      capturedCtx = c;
      return false;
    };
    Assert.Multiple(() =>
    {
      Assert.That(provider.CanMove(in ctx), Is.False);
      Assert.That(predicateInvoked, Is.True);
      Assert.That(capturedCtx.MovementModeId, Is.EqualTo("land"));
      Assert.That(capturedCtx.DeltaTime, Is.EqualTo(0.02f));
      Assert.That(capturedCtx.IsOwner, Is.True);
    });

    // PowerSystem active with true predicate -> returns true
    provider.CanMovePredicate = _ => true;
    Assert.That(provider.CanMove(in ctx), Is.True);
  }

  [Test]
  public void LandMovementProvider_LifecycleCallbacks_IncrementCountsAndInvokeWhenAssigned()
  {
    var provider = new LandMovementProvider();
    var ctx = new VehicleMovementContext(null, null, LandMovementProvider.ModeId, 0.016f, false);

    // Calling without delegates increments counts and does not throw
    provider.FixedUpdatePhysics(in ctx);
    provider.UpdateControls(in ctx);
    provider.UpdateHud(in ctx);
    provider.OnVariantChanged(in ctx);

    Assert.Multiple(() =>
    {
      Assert.That(provider.FixedUpdateCount, Is.EqualTo(1));
      Assert.That(provider.ControlUpdateCount, Is.EqualTo(1));
      Assert.That(provider.HudUpdateCount, Is.EqualTo(1));
      Assert.That(provider.VariantChangeCount, Is.EqualTo(1));
    });

    var fixedCalls = 0;
    var controlCalls = 0;
    var hudCalls = 0;
    var variantCalls = 0;
    float lastFixedDt = 0f;
    float lastControlDt = 0f;
    float lastHudDt = 0f;
    string? lastVariantMode = null;

    provider.OnFixedUpdatePhysics = c => { fixedCalls++; lastFixedDt = c.DeltaTime; };
    provider.OnUpdateControls = c => { controlCalls++; lastControlDt = c.DeltaTime; };
    provider.OnUpdateHud = c => { hudCalls++; lastHudDt = c.DeltaTime; };
    provider.OnVariantChangedCallback = c => { variantCalls++; lastVariantMode = c.MovementModeId; };

    provider.FixedUpdatePhysics(in ctx);
    provider.UpdateControls(in ctx);
    provider.UpdateHud(in ctx);
    provider.OnVariantChanged(in ctx);

    Assert.Multiple(() =>
    {
      Assert.That(provider.FixedUpdateCount, Is.EqualTo(2));
      Assert.That(provider.ControlUpdateCount, Is.EqualTo(2));
      Assert.That(provider.HudUpdateCount, Is.EqualTo(2));
      Assert.That(provider.VariantChangeCount, Is.EqualTo(2));
      Assert.That(fixedCalls, Is.EqualTo(1));
      Assert.That(controlCalls, Is.EqualTo(1));
      Assert.That(hudCalls, Is.EqualTo(1));
      Assert.That(variantCalls, Is.EqualTo(1));
      Assert.That(lastFixedDt, Is.EqualTo(0.016f));
      Assert.That(lastControlDt, Is.EqualTo(0.016f));
      Assert.That(lastHudDt, Is.EqualTo(0.016f));
      Assert.That(lastVariantMode, Is.EqualTo("land"));
    });
  }

  // =========================================================================
  // LandPrefabs
  // =========================================================================

  [Test]
  public void LandPrefabs_MetadataProperties_AreConfiguredCorrectly()
  {
    var module = LandPrefabs.Instance;
    Assert.Multiple(() =>
    {
      Assert.That(module, Is.SameAs(LandPrefabs.Instance));
      Assert.That(LandPrefabs.Id, Is.EqualTo("VehicleLand"));
      Assert.That(module.ModuleId, Is.EqualTo("VehicleLand"));
      Assert.That(module.ModGuid, Is.EqualTo(VehicleLandPlugin.ModGuid));
      Assert.That(module.LoadOrder, Is.EqualTo(107));
    });
  }

  [TestCase(true)]
  [TestCase(false)]
  public void LandPrefabs_RegisterPrefabs_WiresFallbacksBasePrefabPieceFlagsAndCustomPiece(bool enableLandVehicles)
  {
    var cfg = CreateTempConfigFile($"land_prefabs_{enableLandVehicles}.cfg");
    SetStaticField(typeof(PrefabConfig), nameof(PrefabConfig.EnableLandVehicles), cfg.Bind("Prefabs", "EnableLandVehicles", enableLandVehicles));

    var treadAsset = new GameObject("TankTreadsSingle");
    var wheelAsset = new GameObject("WheelSingle");
    var landAsset = new GameObject("VehicleLandSource");
    LoadValheimVehicleAssets.TankTreadsSingle = treadAsset;
    LoadValheimVehicleAssets.WheelSingle = wheelAsset;
    LoadValheimVehicleAssets.VehicleLand = landAsset;

    var clonedPrefab = new GameObject(PrefabNames.LandVehicle);
    _nextClonedPrefab = clonedPrefab;

    var expectedRequirements = new[]
    {
      new RequirementConfig { Item = "Wood", Amount = 10, Recover = true },
      new RequirementConfig { Item = "Iron", Amount = 4, Recover = true }
    };
    _useFakeLandRequirements = true;
    _fakeLandRequirements = expectedRequirements;

    LandPrefabs.Instance.RegisterPrefabs();

    Assert.Multiple(() =>
    {
      Assert.That(MovingTreadComponent.fallbackTreadPrefab, Is.SameAs(treadAsset));
      Assert.That(MovingTreadComponent.fallbackWheelPrefab, Is.SameAs(wheelAsset));

      Assert.That(_createClonedPrefabCalls, Is.EqualTo(1));
      Assert.That(_lastClonedPrefabName, Is.EqualTo(PrefabNames.LandVehicle));
      Assert.That(_lastClonedSourcePrefab, Is.SameAs(landAsset));

      Assert.That(_createBaseVehiclePrefabCalls, Is.EqualTo(1));
      Assert.That(_lastBaseVehiclePrefab, Is.SameAs(clonedPrefab));
      Assert.That(_lastBaseVehicleVariant, Is.EqualTo(VehicleVariant.Land));

      Assert.That(_addPieceForPrefabCalls, Is.EqualTo(1));
      Assert.That(_lastAddPieceForPrefabName, Is.EqualTo(PrefabNames.LandVehicle));
      Assert.That(_lastAddPieceForPrefabObj, Is.SameAs(clonedPrefab));

      Assert.That(_lastConfiguredPiece != null, Is.True);
      Assert.That(_lastConfiguredPiece!.m_primaryTarget, Is.False);
      Assert.That(_lastConfiguredPiece.m_randomTarget, Is.True);
      Assert.That(_lastConfiguredPiece.m_targetNonPlayerBuilt, Is.True);
      Assert.That(_lastConfiguredPiece.m_waterPiece, Is.False);
      Assert.That(_lastConfiguredPiece.m_noClipping, Is.True);
      Assert.That(_lastConfiguredPiece.m_canRotate, Is.True);

      Assert.That(CategoryCalls, Is.EqualTo(new[] { VehicleHammerTableCategories.Vehicles }));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(AddedPieces[0].PiecePrefab, Is.SameAs(clonedPrefab));
      Assert.That(CapturedPieceConfigs, Has.Count.EqualTo(1));
      Assert.That(CapturedPieceConfigs[0]!.PieceTable, Is.EqualTo("_ValheimVehiclesPieceTable"));
      Assert.That(CapturedPieceConfigs[0]!.Category, Is.EqualTo(VehicleHammerTableCategories.Vehicles));
      Assert.That(CapturedPieceConfigs[0]!.Enabled, Is.EqualTo(enableLandVehicles));
      Assert.That(CapturedPieceConfigs[0]!.Requirements, Is.SameAs(expectedRequirements));
    });
  }

  // =========================================================================
  // VehicleLandPlugin
  // =========================================================================

  [Test]
  public void VehicleLandPlugin_MetadataAndModConfigSync_AreConfiguredCorrectly()
  {
    Assert.Multiple(() =>
    {
      Assert.That(VehicleLandPlugin.Author, Is.EqualTo("zolantris"));
      Assert.That(VehicleLandPlugin.ModName, Is.EqualTo("VehicleLand"));
      Assert.That(VehicleLandPlugin.ModGuid, Is.EqualTo("zolantris.VehicleLand"));
      Assert.That(VehicleLandPlugin.Version, Is.EqualTo("7.0.0"));
      Assert.That(VehicleLandPlugin.RequiredVehicleCoreMajorVersion, Is.EqualTo(7));
    });

    SetStaticField(typeof(VehicleLandPlugin), "_modConfigSync", null);
    _useFakeConfigSyncGetter = false;
    _configSyncIsLockedAssigned = false;

    var first = VehicleLandPlugin.ModConfigSync;
    var second = VehicleLandPlugin.ModConfigSync;

    Assert.Multiple(() =>
    {
      Assert.That(first, Is.Not.Null);
      Assert.That(second, Is.SameAs(first));
      Assert.That(first.DisplayName, Is.EqualTo(VehicleLandPlugin.ModName));
      Assert.That(first.CurrentVersion, Is.EqualTo(VehicleLandPlugin.Version));
      Assert.That(first.ModRequired, Is.True);
      Assert.That(_configSyncIsLockedAssigned, Is.True);
    });
  }

  [Test]
  public void VehicleLandPlugin_AwakeAndOnDestroy_WiresAndUnwiresAllRegistries()
  {
    _useFakeConfigSyncGetter = true;
    var cfg = CreateTempConfigFile("vehicleland_awake.cfg");
    var treadAsset = new GameObject("AwakeTread");
    var wheelAsset = new GameObject("AwakeWheel");
    LoadValheimVehicleAssets.TankTreadsSingle = treadAsset;
    LoadValheimVehicleAssets.WheelSingle = wheelAsset;

    var plugin = CreatePlugin(cfg);
    var awake = GetMethod(typeof(VehicleLandPlugin), "Awake", isStatic: false);
    var onDestroy = GetMethod(typeof(VehicleLandPlugin), "OnDestroy", isStatic: false);

    awake.Invoke(plugin, null);

    var created1 = VehicleMovementRegistry.TryCreate(LandMovementProvider.ModeId, out var provider1);
    var created2 = VehicleMovementRegistry.TryCreate(LandMovementProvider.ModeId, out var provider2);
    var modules = AssetBundleRegistry.GetOrderedPrefabModules();

    Assert.Multiple(() =>
    {
      Assert.That(VehicleLandPlugin.Instance, Is.SameAs(plugin));
      Assert.That(_migrateCalls, Is.EqualTo(0));
      Assert.That(_lastMigratePath, Is.Null);
      Assert.That(_lastMigrateSection, Is.Null);
      Assert.That(LandVehicleServiceRegistry.Current, Is.SameAs(LandVehicleService.Instance));
      Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.True);
      Assert.That(VehicleMovementRegistry.IsRegistered(LandMovementProvider.ModeId), Is.True);
      Assert.That(created1, Is.True);
      Assert.That(created2, Is.True);
      Assert.That(provider1, Is.InstanceOf<LandMovementProvider>());
      Assert.That(provider2, Is.InstanceOf<LandMovementProvider>());
      Assert.That(provider2, Is.Not.SameAs(provider1));
      Assert.That(modules, Has.Count.EqualTo(1));
      Assert.That(modules[0], Is.SameAs(LandPrefabs.Instance));
      Assert.That(MovingTreadComponent.fallbackTreadPrefab, Is.SameAs(treadAsset));
      Assert.That(MovingTreadComponent.fallbackWheelPrefab, Is.SameAs(wheelAsset));
      Assert.That(_loggedMessages.Exists(m => m.Contains("Plugin VehicleLand 7.0.0 initialized.")), Is.True);
    });

    onDestroy.Invoke(plugin, null);

    Assert.Multiple(() =>
    {
      Assert.That(VehicleLandPlugin.Instance, Is.Null);
      Assert.That(LandVehicleServiceRegistry.Current, Is.SameAs(NoOpLandVehicleService.Instance));
      Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.False);
      Assert.That(VehicleMovementRegistry.IsRegistered(LandMovementProvider.ModeId), Is.False);
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Is.Empty);
    });
  }

  [Test]
  public void VehicleLandPlugin_Awake_HandlesMigrationErrorNullConfigEmptyPathAndQuittingGuard()
  {
    _useFakeConfigSyncGetter = true;
    var awake = GetMethod(typeof(VehicleLandPlugin), "Awake", isStatic: false);
    var onDestroy = GetMethod(typeof(VehicleLandPlugin), "OnDestroy", isStatic: false);
    var onQuitting = GetMethod(typeof(VehicleLandPlugin), "OnApplicationQuitting", isStatic: true);

    // 1. VehicleLand binds no config sections so legacy migration is intentionally skipped.
    var cfg = CreateTempConfigFile("vehicleland_mig_err.cfg");
    var plugin = CreatePlugin(cfg);
    Assert.DoesNotThrow(() => awake.Invoke(plugin, null));
    Assert.Multiple(() =>
    {
      Assert.That(VehicleLandPlugin.Instance, Is.SameAs(plugin));
      Assert.That(_migrateCalls, Is.EqualTo(0));
      Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.True);
    });

    // 2. OnApplicationQuitting prevents OnDestroy from tearing down state
    onQuitting.Invoke(null, null);
    onDestroy.Invoke(plugin, null);
    Assert.Multiple(() =>
    {
      Assert.That(VehicleLandPlugin.Instance, Is.SameAs(plugin));
      Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.True);
      Assert.That(VehicleMovementRegistry.IsRegistered(LandMovementProvider.ModeId), Is.True);
      Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Has.Count.EqualTo(1));
    });

    // 3. After resetting quitting flag, OnDestroy clears matching Instance
    SetStaticField(typeof(VehicleLandPlugin), "_isApplicationQuitting", false);
    onDestroy.Invoke(plugin, null);
    Assert.That(VehicleLandPlugin.Instance, Is.Null);

    // 4. Null Config skips migration cleanly
    _throwOnMigrate = false;
    _migrateCalls = 0;
    var nullCfgPlugin = CreatePlugin(null);
    Assert.DoesNotThrow(() => awake.Invoke(nullCfgPlugin, null));
    Assert.Multiple(() =>
    {
      Assert.That(_migrateCalls, Is.EqualTo(0));
      Assert.That(VehicleLandPlugin.Instance, Is.SameAs(nullCfgPlugin));
    });

    // 5. OnDestroy when Instance belongs to a different plugin does NOT clear Instance
    var otherPlugin = CreatePlugin(null);
    SetStaticField(typeof(VehicleLandPlugin), "Instance", otherPlugin);
    onDestroy.Invoke(nullCfgPlugin, null);
    Assert.That(VehicleLandPlugin.Instance, Is.SameAs(otherPlugin));

    // 6. Empty ConfigFilePath skips migration cleanly
    _migrateCalls = 0;
    _returnEmptyConfigFilePath = true;
    var emptyPathCfg = CreateTempConfigFile("vehicleland_empty.cfg");
    var emptyPathPlugin = CreatePlugin(emptyPathCfg);
    Assert.DoesNotThrow(() => awake.Invoke(emptyPathPlugin, null));
    Assert.Multiple(() =>
    {
      Assert.That(_migrateCalls, Is.EqualTo(0));
      Assert.That(VehicleLandPlugin.Instance, Is.SameAs(emptyPathPlugin));
    });
    onDestroy.Invoke(emptyPathPlugin, null);
    Assert.That(VehicleLandPlugin.Instance, Is.Null);
  }

  // =========================================================================
  // VehicleLandMovementController explicit ILandVehicleController members
  // =========================================================================

  [Test]
  public void VehicleLandMovementController_ExplicitInterfacePropertiesAndForwarding_WorkDirectly()
  {
    var go = new GameObject("LandControllerHost");
    go.AddComponent<Rigidbody>();
    var concrete = go.AddComponent<VehicleLandMovementController>();
    ILandVehicleController iface = concrete;

    var forwardGo = new GameObject("ForwardDir");
    var leftTreadGo = new GameObject("LeftTread");
    var rightTreadGo = new GameObject("RightTread");

    // HasMovingTreads covers both null, left only, right only, both non-null
    concrete.treadsLeftMovingComponent = null!;
    concrete.treadsRightMovingComponent = null!;
    Assert.That(iface.HasMovingTreads, Is.False);

    var leftTread = leftTreadGo.AddComponent<MovingTreadComponent>();
    var rightTread = rightTreadGo.AddComponent<MovingTreadComponent>();

    concrete.treadsLeftMovingComponent = leftTread;
    Assert.That(iface.HasMovingTreads, Is.False);

    concrete.treadsLeftMovingComponent = null!;
    concrete.treadsRightMovingComponent = rightTread;
    Assert.That(iface.HasMovingTreads, Is.False);

    concrete.treadsLeftMovingComponent = leftTread;
    Assert.That(iface.HasMovingTreads, Is.True);

    // Explicit get/set forwarding properties
    iface.InputMovement = 0.75f;
    iface.InputTurnForce = -0.4f;
    iface.MaxNeutralTurnRate = 95f;
    iface.MaxMovingTurnRate = 55f;
    iface.WheelBottomOffset = -1.25f;
    iface.TreadWidthXScale = 1.6f;
    iface.MaxTreadLength = 24f;
    iface.MaxTreadWidth = 10f;
    iface.ForwardDirection = forwardGo.transform;

    Assert.Multiple(() =>
    {
      Assert.That(concrete.inputMovement, Is.EqualTo(0.75f));
      Assert.That(iface.InputMovement, Is.EqualTo(0.75f));
      Assert.That(concrete.inputTurnForce, Is.EqualTo(-0.4f));
      Assert.That(iface.InputTurnForce, Is.EqualTo(-0.4f));
      Assert.That(concrete.maxNeutralTurnRate, Is.EqualTo(95f));
      Assert.That(iface.MaxNeutralTurnRate, Is.EqualTo(95f));
      Assert.That(concrete.maxMovingTurnRate, Is.EqualTo(55f));
      Assert.That(iface.MaxMovingTurnRate, Is.EqualTo(55f));
      Assert.That(concrete.wheelBottomOffset, Is.EqualTo(-1.25f));
      Assert.That(iface.WheelBottomOffset, Is.EqualTo(-1.25f));
      Assert.That(concrete.treadWidthXScale, Is.EqualTo(1.6f));
      Assert.That(iface.TreadWidthXScale, Is.EqualTo(1.6f));
      Assert.That(concrete.maxTreadLength, Is.EqualTo(24f));
      Assert.That(iface.MaxTreadLength, Is.EqualTo(24f));
      Assert.That(concrete.maxTreadWidth, Is.EqualTo(10f));
      Assert.That(iface.MaxTreadWidth, Is.EqualTo(10f));
      Assert.That(concrete.forwardDirection, Is.SameAs(forwardGo.transform));
      Assert.That(iface.ForwardDirection, Is.SameAs(forwardGo.transform));
    });

    iface.ForwardDirection = null;
    Assert.That(concrete.forwardDirection == null, Is.True);
    Assert.That(iface.ForwardDirection == null, Is.True);

    // AccelerationTier and UpdateAccelerationValues forwarding
    iface.UpdateAccelerationValues((int)VehicleLandMovementController.AccelerationType.High, true);
    Assert.Multiple(() =>
    {
      Assert.That(concrete.accelerationType, Is.EqualTo(VehicleLandMovementController.AccelerationType.High));
      Assert.That(iface.AccelerationTier, Is.EqualTo((int)VehicleLandMovementController.AccelerationType.High));
    });

    iface.UpdateAccelerationValues((int)VehicleLandMovementController.AccelerationType.Low, false);
    Assert.Multiple(() =>
    {
      Assert.That(concrete.accelerationType, Is.EqualTo(VehicleLandMovementController.AccelerationType.Low));
      Assert.That(iface.AccelerationTier, Is.EqualTo((int)VehicleLandMovementController.AccelerationType.Low));
    });

    // SetBrake / IsBraking / SetTurnInput / Initialize forwarding
    iface.SetBrake(true);
    Assert.That(iface.IsBraking, Is.True);
    iface.SetBrake(false);
    Assert.That(iface.IsBraking, Is.False);

    iface.SetTurnInput(0.01f);
    Assert.That(iface.InputTurnForce, Is.EqualTo(0f));
    iface.SetTurnInput(2f);
    Assert.That(iface.InputTurnForce, Is.EqualTo(1f));

    var initCallbackCount = 0;
    concrete.OnWheelsInitialized = () => initCallbackCount++;
    var bounds = new Bounds(Vector3.zero, new Vector3(6f, 2f, 8f));
    iface.Initialize(bounds);
    Assert.Multiple(() =>
    {
      Assert.That(initCallbackCount, Is.EqualTo(1));
      Assert.That(concrete.currentVehicleFrameBounds.size, Is.EqualTo(new Vector3(6f, 2f, 8f)));
      // Vehicle is not ready until vehicleRootBody, treadsLeftTransform, treadsRightTransform, and _isTreadsInitialized are set
      Assert.That(iface.IsVehicleReady, Is.False);
    });

    // Safe no-op calls on unready controller
    Assert.DoesNotThrow(() => iface.VehicleMovementFixedUpdateOwnerClient());
    Assert.DoesNotThrow(() => iface.VehicleMovementFixedUpdateAllClients());
  }

  [Test]
  public void VehicleLandMovementController_CollectTreadConvexHullColliders_FiltersNullsAndCollectsBothSides()
  {
    var go = new GameObject("LandControllerCollidersHost");
    go.AddComponent<Rigidbody>();
    var concrete = go.AddComponent<VehicleLandMovementController>();
    ILandVehicleController iface = concrete;

    // Null results list guard
    Assert.DoesNotThrow(() => iface.CollectTreadConvexHullColliders(null!));

    var results = new List<MeshCollider>();

    // Both tread components null -> nothing added
    iface.CollectTreadConvexHullColliders(results);
    Assert.That(results, Is.Empty);

    var leftGo = new GameObject("LeftTread");
    var rightGo = new GameObject("RightTread");
    var leftTread = leftGo.AddComponent<MovingTreadComponent>();
    var rightTread = rightGo.AddComponent<MovingTreadComponent>();
    concrete.treadsLeftMovingComponent = leftTread;
    concrete.treadsRightMovingComponent = rightTread;

    // Non-null tread components with null convexHullComponent -> nothing added
    iface.CollectTreadConvexHullColliders(results);
    Assert.That(results, Is.Empty);

    var leftHull = leftGo.AddComponent<ConvexHullAPI>();
    var rightHull = rightGo.AddComponent<ConvexHullAPI>();
    leftTread.convexHullComponent = leftHull;
    rightTread.convexHullComponent = rightHull;

    // Null collider lists -> nothing added
    leftHull.convexHullMeshColliders = null!;
    rightHull.convexHullMeshColliders = null!;
    iface.CollectTreadConvexHullColliders(results);
    Assert.That(results, Is.Empty);

    // Populated collider lists with null entries -> adds only non-null entries in left-then-right order
    var colLeft1 = leftGo.AddComponent<MeshCollider>();
    var colLeft2 = leftGo.AddComponent<MeshCollider>();
    var colRight1 = rightGo.AddComponent<MeshCollider>();

    leftHull.convexHullMeshColliders = new List<MeshCollider> { colLeft1, null!, colLeft2 };
    rightHull.convexHullMeshColliders = new List<MeshCollider> { null!, colRight1 };

    iface.CollectTreadConvexHullColliders(results);
    Assert.That(results, Is.EqualTo(new[] { colLeft1, colLeft2, colRight1 }));
  }

  private static string? _recordedLandBundleName;
  private static AssetBundle? _recordedLandBundle;

  private static bool ValidateCompatibilityFailPrefix(string addonName, int expectedMajorVersion, out string? errorMessage, ref bool __result)
  {
    errorMessage = "ABI mismatch";
    __result = false;
    return false;
  }

  private static bool InitModuleBundleRecordPrefix(string bundleName, AssetBundle? moduleBundle)
  {
    _recordedLandBundleName = bundleName;
    _recordedLandBundle = moduleBundle;
    return false;
  }

  [Test]
  public void VehicleLandPlugin_Awake_ReturnsEarlyWhenCoreIncompatible()
  {
    _useFakeConfigSyncGetter = true;
    var compatHarmony = new Harmony($"{HarmonyId}.compat_fail.{Guid.NewGuid():N}");
    compatHarmony.Patch(
      AccessTools.Method(typeof(ValheimVehicles.VehicleCoreApi), nameof(ValheimVehicles.VehicleCoreApi.ValidateCompatibility)),
      prefix: new HarmonyMethod(typeof(VehicleLandPluginAndServiceTests), nameof(ValidateCompatibilityFailPrefix)));

    try
    {
      var plugin = CreatePlugin(null);
      var awake = GetMethod(typeof(VehicleLandPlugin), "Awake", isStatic: false);
      awake.Invoke(plugin, null);

      Assert.Multiple(() =>
      {
        Assert.That(VehicleLandPlugin.Instance, Is.SameAs(plugin));
        Assert.That(LandVehicleServiceRegistry.IsLandModuleActive, Is.False);
        Assert.That(VehicleMovementRegistry.IsRegistered(LandMovementProvider.ModeId), Is.False);
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Is.Empty);
      });
    }
    finally
    {
      compatHarmony.UnpatchAll(compatHarmony.Id);
    }
  }

  [Test]
  public void VehicleLandPlugin_Awake_InitializesModuleBundleWhenEmbeddedBundlePresent()
  {
    _useFakeConfigSyncGetter = true;
    _recordedLandBundleName = null;
    _recordedLandBundle = null;

    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr")?.SetValue(fakeBundle, new IntPtr(0x31001));
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-land", fakeBundle);

    var bundleHarmony = new Harmony($"{HarmonyId}.init_bundle.{Guid.NewGuid():N}");
    bundleHarmony.Patch(
      AccessTools.Method(typeof(LoadValheimVehicleAssets), nameof(LoadValheimVehicleAssets.InitModuleBundle)),
      prefix: new HarmonyMethod(typeof(VehicleLandPluginAndServiceTests), nameof(InitModuleBundleRecordPrefix)));

    try
    {
      var plugin = CreatePlugin(null);
      var awake = GetMethod(typeof(VehicleLandPlugin), "Awake", isStatic: false);
      var onDestroy = GetMethod(typeof(VehicleLandPlugin), "OnDestroy", isStatic: false);
      awake.Invoke(plugin, null);

      Assert.Multiple(() =>
      {
        Assert.That(_recordedLandBundleName, Is.EqualTo("valheim-vehicles-land"));
        Assert.That(_recordedLandBundle, Is.SameAs(fakeBundle));
      });

      onDestroy.Invoke(plugin, null);
    }
    finally
    {
      bundleHarmony.UnpatchAll(bundleHarmony.Id);
      AssetBundleRegistry.UnregisterBundle("valheim-vehicles-land");
      _recordedLandBundleName = null;
      _recordedLandBundle = null;
    }
  }
}
