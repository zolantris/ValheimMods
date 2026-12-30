using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.ValheimVehicles.Components;
using Cannons;
using Cannons.Patches;
using Cannons.Providers;
using Cannons.Services;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Cannons.Integrations;

namespace Cannons.Tests;

[TestFixture]
[NonParallelizable]
public class CannonsPluginAndServiceTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.cannons.stage_e";
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private static Harmony? _staticCtorGuard;
  private Action<LogLevel, string>? _previousLogSink;
  private LogLevel _previousActiveLogLevel;
  private LogLevel _previousGlobalLogLevel;
  private Action<Harmony, Type>? _previousPatchAllOverride;
  private string _tempDir = null!;

  // Saved global state
  private CannonsPlugin? _origPluginInstance;
  private Harmony? _origHarmonyInstance;
  private bool _origIsQuitting;
  private object? _origImpactSoundOverride;
  private object? _origSharedBundle;
  private string _origForwardLabel = null!;
  private string _origRightLabel = null!;
  private string _origLeftLabel = null!;
  private string _origBackwardLabel = null!;
  private Dictionary<string, RPCEntity>? _origRpcEntities;
  private Dictionary<int, string>? _origRpcHashMap;
  private RPCEntity? _origFireHandHeldRpc;
  private RPCEntity? _origFireCannonGroupRpc;
  private RPCEntity? _origAutoFireCannonGroupRpc;
  private RPCEntity? _origSyncCannonGroupRpc;
  private ConfigEntry<bool>? _origEnableCannons;
  private ConfigEntry<float>? _origHandheldReload;
  private ConfigEntry<float>? _origHandheldAttackStamina;
  private ConfigEntry<float>? _origHandheldReloadStamina;
  private ConfigEntry<ValheimVehicles.Enums.VehiclePhysicsMode>? _origDefaultPhysicsMode;
  private int _origCharTriggerLayer;
  private LayerMask _origCharLayerMask;
  private LayerMask _origPieceLayerMask;
  private List<string> _loggedMessages = new();
  private List<LogLevel> _loggedLevels = new();
  private CaptureLogListener? _logListener;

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

  // Per-test Harmony callback state
  private static readonly List<Type> PatchedTypes = new();
  private static readonly List<(CannonHandHeldController Controller, string Token)> AmmoTokenCalls = new();
  private static readonly List<CannonHandHeldController> FireHandHeldCalls = new();
  private static readonly Dictionary<Humanoid, bool> IsDeadMap = new();
  private static readonly Dictionary<Humanoid, ItemDrop.ItemData?> CurrentWeaponMap = new();
  private static readonly Dictionary<Humanoid, ItemDrop.ItemData?> AmmoItemMap = new();
  private static readonly Dictionary<Collider, LayerMask> ColliderIncludeMap = new();
  private static readonly Dictionary<SphereCollider, float> SphereRadiusMap = new();
  private static readonly Dictionary<Collider, bool> ColliderTriggerMap = new();
  private static readonly Dictionary<object, object?> LoadedBundleAssets = new();
  private static readonly List<(object Bundle, string AssetName)> BundleLoadCalls = new();
  private static bool _throwOnLegacyMigrate;
  private static bool _throwOnSyncHandheldItemData;
  private static bool _configSyncIsLockedAssigned;
  private static bool _overrideRequestFire;
  private static bool _overrideEquipSetAmmo;
  private static bool _overrideDetectionModeChange;
  private static int _detectionModeChangeCalls;
  private static bool _overrideManualFireAll;
  private static List<CannonDirectionGroup[]> _manualFireAllCalls = new();
  private static bool _overrideHandleManualControls;
  private static bool _handleManualControlsReturnValue;
  private static int _handleManualControlsCalls;
  private static bool _overrideRecalculateGroups;
  private static int _recalculateGroupsCalls;
  private static bool _overrideAddPlayer;
  private static List<Transform> _addPlayerCalls = new();

  private static readonly Type AssetBundleType = typeof(AssetBundle);
  private static readonly Type AudioClipType = typeof(AudioClip);

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticCtorGuard != null) return;
    _staticCtorGuard = new Harmony($"{HarmonyId}.static_guard");
    var skip = new HarmonyMethod(typeof(CannonsPluginAndServiceTests), nameof(SkipMethod));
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
      _staticCtorGuard.Patch(
        csCtor,
        prefix: new HarmonyMethod(typeof(CannonsPluginAndServiceTests), nameof(ConfigSync_Ctor_Prefix)));
    }
    var isLockedSetter = AccessTools.PropertySetter(csType, nameof(ServerSync.ConfigSync.IsLocked));
    if (isLockedSetter != null)
    {
      _staticCtorGuard.Patch(
        isLockedSetter,
        prefix: new HarmonyMethod(typeof(CannonsPluginAndServiceTests), nameof(ConfigSync_SetIsLocked_Prefix)));
    }
  }

  private static bool ConfigSync_Ctor_Prefix(ServerSync.ConfigSync __instance, string __0)
  {
    ValheimMods.TestKit.ServerSyncTestHelper.InitializeHeadlessFields(__instance, __0);
    return false;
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

    _tempDir = Path.Combine(Path.GetTempPath(), $"vv_cannons_stagee_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);

    _loggedMessages.Clear();
    _loggedLevels.Clear();
    _previousLogSink = LoggerProvider.FallbackLogSink;
    _previousActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _previousGlobalLogLevel = (LogLevel)(typeof(LoggerProvider).GetField("GlobalLogLevel", AnyStatic)?.GetValue(null) ?? LogLevel.All);
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    SetStaticField(typeof(LoggerProvider), "GlobalLogLevel", LogLevel.All);
    LoggerProvider.FallbackLogSink = (level, msg) =>
    {
      _loggedLevels.Add(level);
      _loggedMessages.Add(msg);
    };
    _logListener = new CaptureLogListener(_loggedLevels, _loggedMessages);
    BepInEx.Logging.Logger.Listeners.Add(_logListener);

    _previousPatchAllOverride = HarmonyHelper.PatchAllOverride;
    PatchedTypes.Clear();
    HarmonyHelper.PatchAllOverride = (_, type) => PatchedTypes.Add(type);

    SaveStaticState();
    ResetTestCallbacks();

    var propCfg = new ConfigFile(Path.Combine(_tempDir, $"prop_{Guid.NewGuid():N}.cfg"), false) { SaveOnConfigSet = false };
    PropulsionConfig.DefaultPhysicsMode = propCfg.Bind("Propulsion", "DefaultPhysicsMode", ValheimVehicles.Enums.VehiclePhysicsMode.ForceSyncedRigidbody);

    LayerHelpers.CharacterTriggerLayer = 14;
    LayerHelpers.CharacterLayerMask = 1 << 9;
    LayerHelpers.PieceLayerMask = 1 << 10;

    CannonServiceRegistry.Reset();
    VehiclePieceModuleRegistry.Reset();
    AssetBundleRegistry.Reset();
    ClearModuleRegistrars();
    Humanoid_CannonEquipPatch.ResetForTests();
    SetStaticField(typeof(CannonsPlugin), "_isApplicationQuitting", false);
    SetStaticField(typeof(CannonsPlugin), "Instance", null);
    SetStaticField(typeof(CannonsPlugin), "HarmonyInstance", null);
    Cannonball.ImpactSoundOverride = null!;
    SetStaticField(typeof(LoadValheimVehicleAssets), "_bundle", null);

    CannonTranslations.CannonGroup_Forward = "Forward";
    CannonTranslations.CannonGroup_Right = "Right";
    CannonTranslations.CannonGroup_Left = "Left";
    CannonTranslations.CannonGroup_Backward = "Backward";

    _harmony = new Harmony(HarmonyId);
    PatchIntegrationBoundaries();
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      // Ensure any Harmony instance created by CannonsPlugin.Awake() is unpatched
      var pluginHarmony = CannonsPlugin.HarmonyInstance;
      if (pluginHarmony != null)
      {
        pluginHarmony.UnpatchAll(pluginHarmony.Id);
      }

      _harmony?.UnpatchAll(HarmonyId);
    }
    finally
    {
      // Detach Application.quitting handler if attached by Awake()
      UnsubscribeApplicationQuitting();

      CannonServiceRegistry.Reset();
      VehiclePieceModuleRegistry.Reset();
      AssetBundleRegistry.Reset();
      ClearModuleRegistrars();
      Humanoid_CannonEquipPatch.ResetForTests();
      ClearCannonBoundKeys();

      RestoreStaticState();
      ResetTestCallbacks();
      HarmonyHelper.PatchAllOverride = _previousPatchAllOverride;
      LoggerProvider.ActiveLogLevel = _previousActiveLogLevel;
      SetStaticField(typeof(LoggerProvider), "GlobalLogLevel", _previousGlobalLogLevel);
      LoggerProvider.FallbackLogSink = _previousLogSink;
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
    _origPluginInstance = CannonsPlugin.Instance;
    _origHarmonyInstance = CannonsPlugin.HarmonyInstance;
    _origIsQuitting = (bool)(typeof(CannonsPlugin).GetField("_isApplicationQuitting", AnyStatic)?.GetValue(null) ?? false);
    _origImpactSoundOverride = typeof(Cannonball).GetField("ImpactSoundOverride", AnyStatic)?.GetValue(null);
    _origSharedBundle = typeof(LoadValheimVehicleAssets).GetField("_bundle", AnyStatic)?.GetValue(null);
    _origForwardLabel = CannonTranslations.CannonGroup_Forward;
    _origRightLabel = CannonTranslations.CannonGroup_Right;
    _origLeftLabel = CannonTranslations.CannonGroup_Left;
    _origBackwardLabel = CannonTranslations.CannonGroup_Backward;
    _origRpcEntities = new Dictionary<string, RPCEntity>(RPCManager.rpcEntities);
    _origRpcHashMap = new Dictionary<int, string>(RPCManager.RPCHashIdsToHashNames);
    _origFireHandHeldRpc = CannonHandHeldController.FireHandHeldCannon_RPC;
    _origFireCannonGroupRpc = TargetController.FireCannonGroup_RPC;
    _origAutoFireCannonGroupRpc = TargetController.AutoFireCannonGroup_RPC;
    _origSyncCannonGroupRpc = TargetController.SyncCannonGroup_RPC;
    _origEnableCannons = CannonPrefabConfig.EnableCannons;
    _origHandheldReload = CannonPrefabConfig.CannonHandHeld_ReloadTime;
    _origHandheldAttackStamina = CannonPrefabConfig.CannonHandHeld_AttackStamina;
    _origHandheldReloadStamina = CannonPrefabConfig.CannonHandHeld_ReloadStamina;
    _origDefaultPhysicsMode = PropulsionConfig.DefaultPhysicsMode;
    _origCharTriggerLayer = LayerHelpers.CharacterTriggerLayer;
    _origCharLayerMask = LayerHelpers.CharacterLayerMask;
    _origPieceLayerMask = LayerHelpers.PieceLayerMask;
  }

  private void RestoreStaticState()
  {
    SetStaticField(typeof(CannonsPlugin), "Instance", _origPluginInstance);
    SetStaticField(typeof(CannonsPlugin), "HarmonyInstance", _origHarmonyInstance);
    SetStaticField(typeof(CannonsPlugin), "_isApplicationQuitting", _origIsQuitting);
    SetStaticField(typeof(Cannonball), "ImpactSoundOverride", _origImpactSoundOverride);
    SetStaticField(typeof(LoadValheimVehicleAssets), "_bundle", _origSharedBundle);
    CannonTranslations.CannonGroup_Forward = _origForwardLabel;
    CannonTranslations.CannonGroup_Right = _origRightLabel;
    CannonTranslations.CannonGroup_Left = _origLeftLabel;
    CannonTranslations.CannonGroup_Backward = _origBackwardLabel;

    RPCManager.rpcEntities.Clear();
    if (_origRpcEntities != null)
    {
      foreach (var kv in _origRpcEntities) RPCManager.rpcEntities[kv.Key] = kv.Value;
    }

    RPCManager.RPCHashIdsToHashNames.Clear();
    if (_origRpcHashMap != null)
    {
      foreach (var kv in _origRpcHashMap) RPCManager.RPCHashIdsToHashNames[kv.Key] = kv.Value;
    }

    CannonHandHeldController.FireHandHeldCannon_RPC = _origFireHandHeldRpc!;
    TargetController.FireCannonGroup_RPC = _origFireCannonGroupRpc!;
    TargetController.AutoFireCannonGroup_RPC = _origAutoFireCannonGroupRpc!;
    TargetController.SyncCannonGroup_RPC = _origSyncCannonGroupRpc!;

    CannonPrefabConfig.EnableCannons = _origEnableCannons!;
    CannonPrefabConfig.CannonHandHeld_ReloadTime = _origHandheldReload!;
    CannonPrefabConfig.CannonHandHeld_AttackStamina = _origHandheldAttackStamina!;
    CannonPrefabConfig.CannonHandHeld_ReloadStamina = _origHandheldReloadStamina!;
    PropulsionConfig.DefaultPhysicsMode = _origDefaultPhysicsMode!;

    LayerHelpers.CharacterTriggerLayer = _origCharTriggerLayer;
    LayerHelpers.CharacterLayerMask = _origCharLayerMask;
    LayerHelpers.PieceLayerMask = _origPieceLayerMask;
  }

  private static void ResetTestCallbacks()
  {
    PatchedTypes.Clear();
    AmmoTokenCalls.Clear();
    FireHandHeldCalls.Clear();
    IsDeadMap.Clear();
    CurrentWeaponMap.Clear();
    AmmoItemMap.Clear();
    ColliderIncludeMap.Clear();
    SphereRadiusMap.Clear();
    ColliderTriggerMap.Clear();
    LoadedBundleAssets.Clear();
    BundleLoadCalls.Clear();
    _throwOnLegacyMigrate = false;
    _throwOnSyncHandheldItemData = false;
    _configSyncIsLockedAssigned = false;
    _overrideRequestFire = false;
    _overrideEquipSetAmmo = false;
    _overrideDetectionModeChange = false;
    _detectionModeChangeCalls = 0;
    _overrideManualFireAll = false;
    _manualFireAllCalls.Clear();
    _overrideHandleManualControls = false;
    _handleManualControlsReturnValue = false;
    _handleManualControlsCalls = 0;
    _overrideRecalculateGroups = false;
    _recalculateGroupsCalls = 0;
    _overrideAddPlayer = false;
    _addPlayerCalls.Clear();
  }

  private static void ClearModuleRegistrars()
  {
    typeof(RPCManager).GetMethod("ClearModuleRegistrarsForTests", AnyStatic)?.Invoke(null, null);
  }

  private static void ClearCannonBoundKeys()
  {
    var field = typeof(BepInExConfigUtils).GetField("BoundKeys", AnyStatic);
    if (field?.GetValue(null) is HashSet<string> boundKeys)
    {
      boundKeys.RemoveWhere(k =>
        k.StartsWith("PrefabConfig: VehicleCannons.", StringComparison.Ordinal) ||
        k.StartsWith("PrefabConfig: Cannonballs.", StringComparison.Ordinal) ||
        k.StartsWith("PrefabConfig: CannonHandheld.", StringComparison.Ordinal) ||
        k.StartsWith("PrefabConfig: CannonControlCenter.", StringComparison.Ordinal) ||
        k.StartsWith("PrefabConfig: PowderBarrel.", StringComparison.Ordinal) ||
        k == $"{PrefabConfig.PrefabConfigKey}.CannonPrefabs_Enabled");
    }
  }

  private static void UnsubscribeApplicationQuitting()
  {
    var quittingMethod = typeof(CannonsPlugin).GetMethod("OnApplicationQuitting", AnyStatic);
    if (quittingMethod == null) return;
    var handler = (Action)Delegate.CreateDelegate(typeof(Action), quittingMethod);
    Application.quitting -= handler;
  }

  private static void SetStaticField(Type type, string fieldName, object? value)
  {
    var field = type.GetField(fieldName, AnyStatic);
    if (field != null)
    {
      field.SetValue(null, value);
      return;
    }

    var backing = type.GetField($"<{fieldName}>k__BackingField", AnyStatic);
    backing?.SetValue(null, value);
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

  private void PatchIntegrationBoundaries()
  {
    // Strip Unity native ECalls for physics/colliders/AssetBundle
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Col_SetInclude));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Col_SetTrigger));
    PatchStrip(AccessTools.PropertySetter(typeof(SphereCollider), nameof(SphereCollider.radius)), nameof(Sphere_SetRadius));
    PatchStrip(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      nameof(SkipMethod));

    PatchStrip(
      AccessTools.Method(AssetBundleType, "LoadAsset", new[] { typeof(string), typeof(Type) }),
      nameof(AssetBundle_LoadAsset));

    // Skip MonoBehaviour Awakes that require full game scene/prefab hierarchies
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(AmmoController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonController), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonHandHeldController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonHandHeldController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(CannonHandHeldController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(TargetControlsInteractive), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(TargetControlsInteractive), "Start"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(TargetControlsInteractive), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(TargetControlsInteractive), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(DefenseAreaTrigger), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Player), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Character), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Humanoid), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(Humanoid), "OnDestroy"), nameof(SkipMethod));

    // Valheim Humanoid / Character query boundaries for Humanoid_CannonEquipPatch
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsDead)), nameof(Player_IsDead));
    PatchPrefix(AccessTools.Method(typeof(Humanoid), nameof(Humanoid.GetCurrentWeapon)), nameof(Humanoid_GetCurrentWeapon));
    PatchPrefix(AccessTools.Method(typeof(Humanoid), nameof(Humanoid.GetAmmoItem)), nameof(Humanoid_GetAmmoItem));

    // Optional fault-injection / call-observation boundaries
    PatchPrefix(
      AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateSectionsFromValheimRaft)),
      nameof(LegacyConfigMigrator_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(CannonPrefabConfig), nameof(CannonPrefabConfig.SyncHandheldItemData)),
      nameof(SyncHandheldItemData_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(CannonController), nameof(CannonController.SetAmmoVariantFromToken)),
      nameof(CannonController_SetAmmoVariantFromToken_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(CannonHandHeldController), nameof(CannonHandHeldController.Request_FireHandHeld)),
      nameof(CannonHandHeld_RequestFire_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(TargetController), nameof(TargetController.OnDetectionModeChange)),
      nameof(TargetController_OnDetectionModeChange_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(TargetController), nameof(TargetController.Request_ManualFireAllCannonGroups)),
      nameof(TargetController_RequestManualFireAll_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(TargetController), nameof(TargetController.HandleManualCannonControls)),
      nameof(TargetController_HandleManualControls_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(TargetController), nameof(TargetController.RecalculateCannonGroups)),
      nameof(TargetController_RecalculateGroups_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(TargetController), nameof(TargetController.AddPlayer)),
      nameof(TargetController_AddPlayer_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(BepInEx.BaseUnityPlugin), "Awake"),
      nameof(SkipMethod));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    if (target.DeclaringType != target.ReflectedType && target.DeclaringType != null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonsPluginAndServiceTests), prefixName));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    if (target.DeclaringType != target.ReflectedType && target.DeclaringType != null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonsPluginAndServiceTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(CannonsPluginAndServiceTests), prefixName),
      transpiler: new HarmonyMethod(typeof(CannonsPluginAndServiceTests), nameof(StripOriginalBody)));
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

  private static bool SkipMethod() => false;
  private static bool Col_SetInclude(Collider __instance, LayerMask value) { ColliderIncludeMap[__instance] = value; return false; }
  private static bool Col_SetTrigger(Collider __instance, bool value) { ColliderTriggerMap[__instance] = value; return false; }
  private static bool Sphere_SetRadius(SphereCollider __instance, float value) { SphereRadiusMap[__instance] = value; return false; }

  private static bool AssetBundle_LoadAsset(object __instance, string name, Type type, ref UnityEngine.Object? __result)
  {
    BundleLoadCalls.Add((__instance, name));
    if (LoadedBundleAssets.TryGetValue(__instance, out var asset))
    {
      __result = asset as UnityEngine.Object;
      return false;
    }

    __result = null;
    return false;
  }

  private static bool Player_IsDead(Player __instance, ref bool __result)
  {
    __result = IsDeadMap.TryGetValue(__instance, out var dead) && dead;
    return false;
  }

  private static bool Humanoid_GetCurrentWeapon(Humanoid __instance, ref ItemDrop.ItemData? __result)
  {
    CurrentWeaponMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool Humanoid_GetAmmoItem(Humanoid __instance, ref ItemDrop.ItemData? __result)
  {
    AmmoItemMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool LegacyConfigMigrator_Prefix()
  {
    if (_throwOnLegacyMigrate)
    {
      throw new IOException("Simulated migration failure");
    }

    return true;
  }

  private static bool SyncHandheldItemData_Prefix()
  {
    if (_throwOnSyncHandheldItemData)
    {
      throw new InvalidOperationException("Simulated sync failure");
    }

    return true;
  }

  private static bool CannonController_SetAmmoVariantFromToken_Prefix(CannonController __instance, string tokenId)
  {
    if (_overrideEquipSetAmmo && __instance is CannonHandHeldController hh)
    {
      AmmoTokenCalls.Add((hh, tokenId));
      return false;
    }

    return true;
  }

  private static bool CannonHandHeld_RequestFire_Prefix(CannonHandHeldController __instance)
  {
    if (_overrideRequestFire)
    {
      FireHandHeldCalls.Add(__instance);
      return false;
    }

    return true;
  }

  private static bool TargetController_OnDetectionModeChange_Prefix()
  {
    if (_overrideDetectionModeChange)
    {
      _detectionModeChangeCalls++;
      return false;
    }

    return true;
  }

  private static bool TargetController_RequestManualFireAll_Prefix(CannonDirectionGroup[] cannonGroups)
  {
    if (_overrideManualFireAll)
    {
      _manualFireAllCalls.Add(cannonGroups);
      return false;
    }

    return true;
  }

  private static bool TargetController_HandleManualControls_Prefix(ref bool __result)
  {
    if (_overrideHandleManualControls)
    {
      _handleManualControlsCalls++;
      __result = _handleManualControlsReturnValue;
      return false;
    }

    return true;
  }

  private static bool TargetController_RecalculateGroups_Prefix()
  {
    if (_overrideRecalculateGroups)
    {
      _recalculateGroupsCalls++;
      return false;
    }

    return true;
  }

  private static bool TargetController_AddPlayer_Prefix(Transform player)
  {
    if (_overrideAddPlayer)
    {
      _addPlayerCalls.Add(player);
      return false;
    }

    return true;
  }

  private static ItemDrop.ItemData CreateItem(string sharedName)
  {
    return new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = sharedName,
        m_attack = new Attack(),
        m_secondaryAttack = new Attack()
      }
    };
  }

  private static void BindHandheldConfig(string tempDir)
  {
    var cfg = new ConfigFile(Path.Combine(tempDir, $"hh_{Guid.NewGuid():N}.cfg"), false) { SaveOnConfigSet = false };
    CannonPrefabConfig.CannonHandHeld_ReloadTime = cfg.Bind("CannonHandheld", "ReloadTime", 4.2f);
    CannonPrefabConfig.CannonHandHeld_AttackStamina = cfg.Bind("CannonHandheld", "AttackStamina", 7.5f);
    CannonPrefabConfig.CannonHandHeld_ReloadStamina = cfg.Bind("CannonHandheld", "ReloadStamina", 6.0f);
  }

  private static CannonsPlugin CreatePluginComponent(ConfigFile? configFile)
  {
    var go = new GameObject("CannonsPluginHost");
    // BaseUnityPlugin constructor fails when Chainloader metadata is absent, so attach via GameObject.AddComponent
    // when available or initialize via FormatterServices? First try standard AddComponent via NUnity.
    var plugin = (CannonsPlugin)RuntimeHelpers.GetUninitializedObject(typeof(CannonsPlugin));
    var logger = BepInEx.Logging.Logger.CreateLogSource(CannonsPlugin.ModName);
    SetInstanceMember(plugin, "Logger", logger);
    SetInstanceMember(plugin, "Config", configFile);
    return plugin;
  }

  private static MethodInfo GetMethod(Type type, string name, bool isStatic)
  {
    var flags = (isStatic ? BindingFlags.Static : BindingFlags.Instance) | BindingFlags.Public | BindingFlags.NonPublic;
    var method = type.GetMethod(name, flags);
    Assert.That(method, Is.Not.Null, $"Method '{name}' not found on {type.FullName}.");
    return method!;
  }

  // =========================================================================
  // ICannonVehicleService / NoOpCannonVehicleService / CannonServiceRegistry
  // =========================================================================

  [Test]
  public void NoOpCannonVehicleService_ReturnsDefaultsAndDoesNotThrow()
  {
    var service = NoOpCannonVehicleService.Instance;
    var go = new GameObject("Vehicle");
    var playerGo = new GameObject("Player");
    var comp = go.AddComponent<TargetController>();

    Assert.That(service, Is.SameAs(NoOpCannonVehicleService.Instance));
    Assert.That(service.IsCannonsModuleActive, Is.False);
    Assert.DoesNotThrow(() => service.OnVehicleAwake(go));
    Assert.DoesNotThrow(() => service.OnDetectionModeChanged(go));
    Assert.DoesNotThrow(() => service.AddPlayerToVehicle(go, playerGo.transform));
    Assert.That(service.TryFireAllCannonGroups(comp), Is.False);
    Assert.That(service.SubscribeSteeringWheelCannonGroup(go, _ => { }), Is.Null);
    Assert.That(service.HandleManualCannonControls(go, Vector3.forward, Vector3.forward, false, false, true), Is.False);
    Assert.DoesNotThrow(() => service.RecalculateCannonGroups(go));
  }

  [Test]
  public void CannonServiceRegistry_RegisterUnregisterAndResetBehaveSafely()
  {
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(NoOpCannonVehicleService.Instance));
    Assert.That(CannonServiceRegistry.IsCannonsModuleActive, Is.False);

    var service = CannonVehicleService.Instance;
    CannonServiceRegistry.Register(service);
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(service));
    Assert.That(CannonServiceRegistry.IsCannonsModuleActive, Is.True);

    // Unregistering a different instance must leave the active service registered
    CannonServiceRegistry.Unregister(NoOpCannonVehicleService.Instance);
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(service));

    // Unregistering the active instance reverts to NoOp
    CannonServiceRegistry.Unregister(service);
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(NoOpCannonVehicleService.Instance));
    Assert.That(CannonServiceRegistry.IsCannonsModuleActive, Is.False);

    // Register(null) falls back to NoOp
    CannonServiceRegistry.Register(service);
    CannonServiceRegistry.Register(null!);
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(NoOpCannonVehicleService.Instance));

    // Reset reverts active service to NoOp
    CannonServiceRegistry.Register(service);
    CannonServiceRegistry.Reset();
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(NoOpCannonVehicleService.Instance));
    Assert.That(CannonServiceRegistry.IsCannonsModuleActive, Is.False);
  }

  // =========================================================================
  // CannonVehicleService
  // =========================================================================

  [Test]
  public void CannonVehicleService_OnVehicleAwake_GuardsNullAndConfiguresSingleTargetController()
  {
    var service = CannonVehicleService.Instance;
    Assert.That(service.IsCannonsModuleActive, Is.True);
    Assert.DoesNotThrow(() => service.OnVehicleAwake(null!));

    var vehicleGo = new GameObject("VehiclePieces");
    service.OnVehicleAwake(vehicleGo);
    var first = vehicleGo.GetComponent<TargetController>();
    Assert.That(first, Is.Not.Null);
    Assert.That(first.targetingMode, Is.EqualTo(TargetController.TargetingMode.DefendPlayer));
    Assert.That(first.autoFire, Is.True);

    // Mutate and call again: must reuse existing component and restore defaults
    first.targetingMode = TargetController.TargetingMode.None;
    first.autoFire = false;
    service.OnVehicleAwake(vehicleGo);

    var all = vehicleGo.GetComponents<TargetController>();
    Assert.That(all.Length, Is.EqualTo(1));
    Assert.That(all[0], Is.SameAs(first));
    Assert.That(first.targetingMode, Is.EqualTo(TargetController.TargetingMode.DefendPlayer));
    Assert.That(first.autoFire, Is.True);
  }

  [Test]
  public void CannonVehicleService_DetectionModeChanged_GuardsNullAndMissingAndDelegates()
  {
    var service = CannonVehicleService.Instance;
    _overrideDetectionModeChange = true;

    service.OnDetectionModeChanged(null!);
    Assert.That(_detectionModeChangeCalls, Is.EqualTo(0));

    var emptyGo = new GameObject("NoController");
    service.OnDetectionModeChanged(emptyGo);
    Assert.That(_detectionModeChangeCalls, Is.EqualTo(0));

    emptyGo.AddComponent<TargetController>();
    _detectionModeChangeCalls = 0; // ignore call triggered by TargetController.Awake()
    service.OnDetectionModeChanged(emptyGo);
    Assert.That(_detectionModeChangeCalls, Is.EqualTo(1));
  }

  [Test]
  public void CannonVehicleService_AddPlayerToVehicle_GuardsNullAndAddsPlayer()
  {
    var service = CannonVehicleService.Instance;
    var playerGo = new GameObject("Player");
    var vehicleGo = new GameObject("VehiclePieces");

    Assert.DoesNotThrow(() => service.AddPlayerToVehicle(null!, playerGo.transform));
    Assert.DoesNotThrow(() => service.AddPlayerToVehicle(vehicleGo, null!));
    Assert.DoesNotThrow(() => service.AddPlayerToVehicle(vehicleGo, playerGo.transform));

    var tc = vehicleGo.AddComponent<TargetController>();
    service.AddPlayerToVehicle(vehicleGo, playerGo.transform);
    Assert.That(tc.defendPlayers, Does.Contain(playerGo.transform));

    // Calling again does not duplicate
    service.AddPlayerToVehicle(vehicleGo, playerGo.transform);
    Assert.That(tc.defendPlayers.Count(p => p == playerGo.transform), Is.EqualTo(1));
  }

  [Test]
  public void CannonVehicleService_TryFireAllCannonGroups_GuardsNullAndFiresAllFourGroups()
  {
    var service = CannonVehicleService.Instance;
    _overrideManualFireAll = true;

    Assert.That(service.TryFireAllCannonGroups(null!), Is.False);
    Assert.That(_manualFireAllCalls, Is.Empty);

    var orphanGo = new GameObject("Orphan");
    var orphanPiece = orphanGo.AddComponent<Piece>();
    Assert.That(service.TryFireAllCannonGroups(orphanPiece), Is.False);
    Assert.That(_manualFireAllCalls, Is.Empty);

    var vehicleGo = new GameObject("Vehicle");
    vehicleGo.AddComponent<TargetController>();
    var childGo = new GameObject("Mechanism");
    childGo.transform.SetParent(vehicleGo.transform, false);
    var childPiece = childGo.AddComponent<Piece>();

    Assert.That(service.TryFireAllCannonGroups(childPiece), Is.True);
    Assert.That(_manualFireAllCalls.Count, Is.EqualTo(1));
    Assert.That(_manualFireAllCalls[0], Is.EqualTo(new[]
    {
      CannonDirectionGroup.Forward,
      CannonDirectionGroup.Back,
      CannonDirectionGroup.Left,
      CannonDirectionGroup.Right
    }));
  }

  [Test]
  public void CannonVehicleService_SubscribeSteeringWheelCannonGroup_FormatsAllGroupsAndUnsubscribes()
  {
    var service = CannonVehicleService.Instance;
    var vehicleGo = new GameObject("Vehicle");

    Assert.That(service.SubscribeSteeringWheelCannonGroup(null!, _ => { }), Is.Null);
    Assert.That(service.SubscribeSteeringWheelCannonGroup(vehicleGo, null!), Is.Null);
    Assert.That(service.SubscribeSteeringWheelCannonGroup(vehicleGo, _ => { }), Is.Null);

    var tc = vehicleGo.AddComponent<TargetController>();
    var updates = new List<string>();
    var unsubscribe = service.SubscribeSteeringWheelCannonGroup(vehicleGo, text => updates.Add(text));
    Assert.That(unsubscribe, Is.Not.Null);

    tc.OnCannonGroupChange?.Invoke(CannonDirectionGroup.Forward);
    tc.OnCannonGroupChange?.Invoke(CannonDirectionGroup.Right);
    tc.OnCannonGroupChange?.Invoke(CannonDirectionGroup.Left);
    tc.OnCannonGroupChange?.Invoke(CannonDirectionGroup.Back);

    Assert.That(updates, Is.EqualTo(new[]
    {
      "Forward (0)",
      "Right (0)",
      "Left (0)",
      "Backward (0)"
    }));

    // Unsubscribe stops further callbacks
    unsubscribe!.Invoke();
    updates.Clear();
    tc.OnCannonGroupChange?.Invoke(CannonDirectionGroup.Forward);
    Assert.That(updates, Is.Empty);

    // Unsubscribing after TargetController destruction does not throw
    var unsubscribe2 = service.SubscribeSteeringWheelCannonGroup(vehicleGo, _ => { });
    Assert.That(unsubscribe2, Is.Not.Null);
    UnityEngine.Object.Destroy(tc);
    Assert.DoesNotThrow(() => unsubscribe2!.Invoke());
  }

  [Test]
  public void CannonVehicleService_HandleManualCannonControls_GuardsNullAndDelegates()
  {
    var service = CannonVehicleService.Instance;
    _overrideHandleManualControls = true;

    Assert.That(service.HandleManualCannonControls(null!, Vector3.forward, Vector3.forward, false, false, false), Is.False);
    Assert.That(_handleManualControlsCalls, Is.EqualTo(0));

    var vehicleGo = new GameObject("Vehicle");
    Assert.That(service.HandleManualCannonControls(vehicleGo, Vector3.forward, Vector3.forward, false, false, true), Is.False);
    Assert.That(_handleManualControlsCalls, Is.EqualTo(0));

    vehicleGo.AddComponent<TargetController>();
    _recalculateGroupsCalls = 0; // ignore calls triggered by TargetController.Awake()
    _handleManualControlsReturnValue = true;
    Assert.That(service.HandleManualCannonControls(vehicleGo, Vector3.forward, Vector3.forward, false, false, true), Is.True);
    Assert.That(_handleManualControlsCalls, Is.EqualTo(1));

    _handleManualControlsReturnValue = false;
    Assert.That(service.HandleManualCannonControls(vehicleGo, Vector3.zero, Vector3.forward, false, false, false), Is.False);
    Assert.That(_handleManualControlsCalls, Is.EqualTo(2));
  }

  [Test]
  public void CannonVehicleService_RecalculateCannonGroups_GuardsNullAndDelegates()
  {
    var service = CannonVehicleService.Instance;
    _overrideRecalculateGroups = true;

    service.RecalculateCannonGroups(null!);
    Assert.That(_recalculateGroupsCalls, Is.EqualTo(0));

    var vehicleGo = new GameObject("Vehicle");
    service.RecalculateCannonGroups(vehicleGo);
    Assert.That(_recalculateGroupsCalls, Is.EqualTo(0));

    vehicleGo.AddComponent<TargetController>();
    _recalculateGroupsCalls = 0; // ignore calls triggered by TargetController.Awake()
    service.RecalculateCannonGroups(vehicleGo);
    Assert.That(_recalculateGroupsCalls, Is.EqualTo(1));
  }

  // =========================================================================
  // CannonPieceModule
  // =========================================================================

  [Test]
  public void CannonPieceModule_MetadataAndNoOpLifecycleHooks()
  {
    var module = new CannonPieceModule();
    Assert.That(CannonPieceModule.Id, Is.EqualTo("cannons"));
    Assert.That(module.ModuleId, Is.EqualTo("cannons"));
    Assert.DoesNotThrow(() => module.OnVehicleBoundsRecalculated(new Bounds(Vector3.zero, Vector3.one * 5f)));
    Assert.DoesNotThrow(() => module.OnVehicleDestroyed());
  }

  [Test]
  public void CannonPieceModule_OnPieceAdded_GuardsNullAndMissingParentController()
  {
    var module = new CannonPieceModule();
    var orphanGo = new GameObject("OrphanPiece");
    var orphanPiece = orphanGo.AddComponent<Piece>();
    var orphanNv = orphanGo.AddComponent<ZNetView>();

    Assert.DoesNotThrow(() => module.OnPieceAdded(orphanPiece, null));
    Assert.DoesNotThrow(() => module.OnPieceAdded(orphanPiece, orphanNv));
    Assert.That(orphanGo.GetComponent<TargetController>(), Is.Null);
  }

  [Test]
  public void CannonPieceModule_OnPieceAdded_WiresControlsDestroysDuplicateTargetControllerAndAddsCannon()
  {
    var module = new CannonPieceModule();

    var managerGo = new GameObject("VehicleManager");
    var manager = managerGo.AddComponent<VehicleManager>();
    var piecesGo = new GameObject("VehiclePieces");
    piecesGo.transform.SetParent(managerGo.transform, false);
    var piecesController = piecesGo.AddComponent<VehiclePiecesController>();
    SetInstanceMember(piecesController, "Manager", manager);

    // 1. Piece with TargetControlsInteractive + duplicate TargetController + CannonController (Manager != null)
    var pieceGo = new GameObject("CannonPiece");
    pieceGo.transform.SetParent(piecesGo.transform, false);
    var piece = pieceGo.AddComponent<Piece>();
    var nv = pieceGo.AddComponent<ZNetView>();
    var controls = pieceGo.AddComponent<TargetControlsInteractive>();
    var duplicateTc = pieceGo.AddComponent<TargetController>();
    var cannon = pieceGo.AddComponent<CannonController>();
    cannon.cannonFiringMode = CannonFiringMode.Manual;

    module.OnPieceAdded(piece, nv);

    var vehicleTc = piecesGo.GetComponent<TargetController>();
    Assert.That(vehicleTc, Is.Not.Null);
    Assert.That(vehicleTc.targetingMode, Is.EqualTo(TargetController.TargetingMode.DefendPlayer));
    Assert.That(vehicleTc.autoFire, Is.True);
    Assert.That(controls.targetController, Is.SameAs(vehicleTc));
    Assert.That(duplicateTc == null, Is.True, "Duplicate TargetController on child piece should be destroyed.");
    Assert.That(vehicleTc.allCannonControllers, Does.Contain(cannon));
    Assert.That(cannon.IgnoredTransformRoots, Does.Contain(piecesGo.transform));
    Assert.That(cannon.IgnoredTransformRoots, Does.Contain(managerGo.transform));

    // 2. Piece on VehiclePiecesController with Manager == null ignores only piecesController.transform
    SetInstanceMember(piecesController, "Manager", null);
    var pieceGo2 = new GameObject("CannonPieceNoManager");
    pieceGo2.transform.SetParent(piecesGo.transform, false);
    var piece2 = pieceGo2.AddComponent<Piece>();
    var nv2 = pieceGo2.AddComponent<ZNetView>();
    var cannon2 = pieceGo2.AddComponent<CannonController>();
    cannon2.cannonFiringMode = CannonFiringMode.Auto;

    module.OnPieceAdded(piece2, nv2);

    Assert.That(vehicleTc.allCannonControllers, Does.Contain(cannon2));
    Assert.That(cannon2.IgnoredTransformRoots, Does.Contain(piecesGo.transform));
    Assert.That(cannon2.IgnoredTransformRoots, Does.Not.Contain(managerGo.transform));

    // 3. When netView lives directly on piecesGo itself, its own TargetController must NOT be destroyed
    var selfNv = piecesGo.AddComponent<ZNetView>();
    var selfPiece = piecesGo.AddComponent<Piece>();
    module.OnPieceAdded(selfPiece, selfNv);
    Assert.That(vehicleTc != null, Is.True, "Vehicle's primary TargetController must not be destroyed.");
  }

  [Test]
  public void CannonPieceModule_OnPieceRemoved_GuardsMissingAndRemovesCannons()
  {
    var module = new CannonPieceModule();

    var orphanGo = new GameObject("OrphanPiece");
    var orphanPiece = orphanGo.AddComponent<Piece>();
    var orphanNv = orphanGo.AddComponent<ZNetView>();
    Assert.DoesNotThrow(() => module.OnPieceRemoved(orphanPiece, null));
    Assert.DoesNotThrow(() => module.OnPieceRemoved(orphanPiece, orphanNv));

    var piecesGo = new GameObject("VehiclePieces");
    var piecesController = piecesGo.AddComponent<VehiclePiecesController>();
    var pieceGo = new GameObject("CannonPiece");
    pieceGo.transform.SetParent(piecesGo.transform, false);
    var piece = pieceGo.AddComponent<Piece>();
    var nv = pieceGo.AddComponent<ZNetView>();
    var cannon = pieceGo.AddComponent<CannonController>();
    cannon.cannonFiringMode = CannonFiringMode.Manual;

    // Missing TargetController on vehicle returns cleanly
    Assert.DoesNotThrow(() => module.OnPieceRemoved(piece, nv));

    // Add via module then remove via module
    module.OnPieceAdded(piece, nv);
    var tc = piecesGo.GetComponent<TargetController>();
    Assert.That(tc.allCannonControllers, Does.Contain(cannon));

    module.OnPieceRemoved(piece, nv);
    Assert.That(tc.allCannonControllers, Does.Not.Contain(cannon));
  }

  // =========================================================================
  // Humanoid_CannonEquipPatch
  // =========================================================================

  [Test]
  public void Humanoid_CannonEquipPatch_EquipItemPatch_GuardsAndSyncsAndCatchesExceptions()
  {
    BindHandheldConfig(_tempDir);
    var equipMethod = GetMethod(typeof(Humanoid_CannonEquipPatch), "EquipItemPatch", isStatic: true);
    var playerGo = new GameObject("Player");
    var player = playerGo.AddComponent<Player>();

    // Null & mismatch guards
    Assert.DoesNotThrow(() => equipMethod.Invoke(null, new object?[] { null, CreateItem(PrefabItemNameToken.CannonHandHeldName), true }));
    Assert.DoesNotThrow(() => equipMethod.Invoke(null, new object?[] { player, null, true }));
    Assert.DoesNotThrow(() => equipMethod.Invoke(null, new object?[] { player, new ItemDrop.ItemData { m_shared = null }, true }));

    var otherItem = CreateItem("$item_sword");
    equipMethod.Invoke(null, new object?[] { player, otherItem, false });
    Assert.That(otherItem.m_shared.m_attack.m_reloadTime, Is.Not.EqualTo(4.2f));

    // Matching handheld cannon syncs attack data
    var handCannonItem = CreateItem(PrefabItemNameToken.CannonHandHeldName);
    equipMethod.Invoke(null, new object?[] { player, handCannonItem, true });
    Assert.That(handCannonItem.m_shared.m_attack.m_reloadTime, Is.EqualTo(4.2f));
    Assert.That(handCannonItem.m_shared.m_attack.m_attackStamina, Is.EqualTo(7.5f));
    Assert.That(handCannonItem.m_shared.m_attack.m_reloadStaminaDrain, Is.EqualTo(6.0f));

    // Exception thrown inside SyncHandheldItemData is caught and logged cleanly
    _throwOnSyncHandheldItemData = true;
    Assert.DoesNotThrow(() => equipMethod.Invoke(null, new object?[] { player, handCannonItem, true }));
    Assert.That(_loggedMessages.Any(m => m.Contains("EquipItemPatch (Cannons)")), Is.True);
  }

  [Test]
  public void Humanoid_CannonEquipPatch_UnequipItemPatch_GuardsAndRemovesEntryAndNullKeys()
  {
    var unequipMethod = GetMethod(typeof(Humanoid_CannonEquipPatch), "UnequipItemPatch", isStatic: true);
    var playerGo = new GameObject("Player");
    var player = playerGo.AddComponent<Player>();
    var staleGo = new GameObject("StalePlayer");
    var stalePlayer = staleGo.AddComponent<Player>();
    var handCannon = new GameObject("HH").AddComponent<CannonHandHeldController>();
    var staleCannon = new GameObject("HH2").AddComponent<CannonHandHeldController>();

    Humanoid_CannonEquipPatch.PlayerCannonController[player] = handCannon;
    Humanoid_CannonEquipPatch.PlayerCannonController[stalePlayer] = staleCannon;

    var matchingItem = CreateItem(PrefabItemNameToken.CannonHandHeldName);

    // Guards leave dictionary untouched
    unequipMethod.Invoke(null, new object?[] { null, matchingItem, true });
    unequipMethod.Invoke(null, new object?[] { player, null, true });
    unequipMethod.Invoke(null, new object?[] { player, new ItemDrop.ItemData { m_shared = null }, true });
    unequipMethod.Invoke(null, new object?[] { player, CreateItem("$item_bow"), true });
    Assert.That(Humanoid_CannonEquipPatch.PlayerCannonController.ContainsKey(player), Is.True);

    // Destroy stalePlayer so RemoveNullKeys prunes it
    UnityEngine.Object.Destroy(stalePlayer);

    unequipMethod.Invoke(null, new object?[] { player, matchingItem, true });
    Assert.That(Humanoid_CannonEquipPatch.PlayerCannonController, Is.Empty);
  }

  [Test]
  public void Humanoid_CannonEquipPatch_OnAttackTriggerAndShouldBail_CoverAllBranches()
  {
    BindHandheldConfig(_tempDir);
    _overrideEquipSetAmmo = true;
    _overrideRequestFire = true;

    var triggerMethod = GetMethod(typeof(Humanoid_CannonEquipPatch), "HandCannon_OnAttackTrigger", isStatic: true);
    var bailMethod = GetMethod(typeof(Humanoid_CannonEquipPatch), "HandCannon_OnAttackTriggerShouldBail", isStatic: true);

    var playerGo = new GameObject("Player");
    var player = playerGo.AddComponent<Player>();

    // Null player
    Humanoid_CannonEquipPatch._HandCannonWasHandled = true;
    Assert.That(triggerMethod.Invoke(null, new object?[] { null }), Is.EqualTo(true));
    Assert.That(Humanoid_CannonEquipPatch._HandCannonWasHandled, Is.False);

    // Dead player
    IsDeadMap[player] = true;
    Assert.That(triggerMethod.Invoke(null, new object?[] { player }), Is.EqualTo(true));
    IsDeadMap[player] = false;

    // Null weapon
    CurrentWeaponMap[player] = null;
    Assert.That(triggerMethod.Invoke(null, new object?[] { player }), Is.EqualTo(true));

    // Non-handheld weapon
    CurrentWeaponMap[player] = CreateItem("$item_bow");
    Assert.That(triggerMethod.Invoke(null, new object?[] { player }), Is.EqualTo(true));

    // Handheld weapon without controller removes stale cache entry and returns true
    var cannonWeapon = CreateItem(PrefabItemNameToken.CannonHandHeldName);
    CurrentWeaponMap[player] = cannonWeapon;
    var destroyedController = new GameObject("DestroyedHH").AddComponent<CannonHandHeldController>();
    UnityEngine.Object.Destroy(destroyedController);
    Humanoid_CannonEquipPatch.PlayerCannonController[player] = destroyedController;

    Assert.That(triggerMethod.Invoke(null, new object?[] { player }), Is.EqualTo(true));
    Assert.That(Humanoid_CannonEquipPatch.PlayerCannonController.ContainsKey(player), Is.False);

    // Attach real child CannonHandHeldController -> discovered & cached; null ammo still handles
    var childGo = new GameObject("HandCannonChild");
    childGo.transform.SetParent(playerGo.transform, false);
    var hh = childGo.AddComponent<CannonHandHeldController>();
    AmmoItemMap[player] = null;
    Humanoid_CannonEquipPatch.AllowOtherPrefixesToApplyToHandheldCannon = false;

    Assert.That(triggerMethod.Invoke(null, new object?[] { player }), Is.EqualTo(false));
    Assert.That(Humanoid_CannonEquipPatch.PlayerCannonController[player], Is.SameAs(hh));
    Assert.That(Humanoid_CannonEquipPatch._HandCannonWasHandled, Is.True);
    Assert.That(AmmoTokenCalls, Is.Empty);
    Assert.That(FireHandHeldCalls, Is.Empty);

    // ShouldBail returns false once and resets flag; next call returns true
    Assert.That(bailMethod.Invoke(null, new object?[] { player }), Is.EqualTo(false));
    Assert.That(Humanoid_CannonEquipPatch._HandCannonWasHandled, Is.False);
    Assert.That(bailMethod.Invoke(null, new object?[] { player }), Is.EqualTo(true));

    // Valid ammo triggers SetAmmoVariantFromToken + Request_FireHandHeld and honors AllowOtherPrefixesToApplyToHandheldCannon
    var ammo = CreateItem(PrefabItemNameToken.CannonSolidAmmo);
    AmmoItemMap[player] = ammo;
    Humanoid_CannonEquipPatch.AllowOtherPrefixesToApplyToHandheldCannon = true;

    Assert.That(triggerMethod.Invoke(null, new object?[] { player }), Is.EqualTo(true));
    Assert.That(Humanoid_CannonEquipPatch._HandCannonWasHandled, Is.True);
    Assert.That(AmmoTokenCalls, Has.Count.EqualTo(1));
    Assert.That(AmmoTokenCalls[0].Controller, Is.SameAs(hh));
    Assert.That(AmmoTokenCalls[0].Token, Is.EqualTo(PrefabItemNameToken.CannonSolidAmmo));
    Assert.That(FireHandHeldCalls, Is.EqualTo(new[] { hh }));

    // ResetForTests clears dictionary and both flags
    Humanoid_CannonEquipPatch.ResetForTests();
    Assert.That(Humanoid_CannonEquipPatch.PlayerCannonController, Is.Empty);
    Assert.That(Humanoid_CannonEquipPatch._HandCannonWasHandled, Is.False);
    Assert.That(Humanoid_CannonEquipPatch.AllowOtherPrefixesToApplyToHandheldCannon, Is.False);
  }

  // =========================================================================
  // CannonsPlugin & CannonPrefabs Metadata
  // =========================================================================

  [Test]
  public void CannonsPlugin_MetadataAndModConfigSync_AreConfigured()
  {
    Assert.That(CannonsPlugin.Author, Is.EqualTo("zolantris"));
    Assert.That(CannonsPlugin.ModName, Is.EqualTo("Cannons"));
    Assert.That(CannonsPlugin.ModGuid, Is.EqualTo("zolantris.Cannons"));
    Assert.That(CannonsPlugin.Version, Is.EqualTo("7.0.0"));
    Assert.That(CannonsPlugin.RequiredVehicleCoreMajorVersion, Is.EqualTo(7));

    SetStaticField(typeof(CannonsPlugin), "_modConfigSync", null);
    var sync = CannonsPlugin.ModConfigSync;
    Assert.That(sync, Is.Not.Null);
    Assert.That(sync, Is.SameAs(CannonsPlugin.ModConfigSync));
    Assert.That(sync.DisplayName, Is.EqualTo(CannonsPlugin.ModName));
    Assert.That(sync.CurrentVersion, Is.EqualTo(CannonsPlugin.Version));
    Assert.That(sync.ModRequired, Is.True);
    Assert.That(_configSyncIsLockedAssigned, Is.True);
  }

  [Test]
  public void CannonPrefabs_MetadataAndDisabledRegisterPrefabs()
  {
    var instance = CannonPrefabs.Instance;
    Assert.That(instance, Is.Not.Null);
    Assert.That(instance.ModuleId, Is.EqualTo(CannonPrefabs.Id));
    Assert.That(instance.ModuleId, Is.EqualTo("Cannons"));
    Assert.That(instance.ModGuid, Is.EqualTo(CannonsPlugin.ModGuid));
    Assert.That(instance.LoadOrder, Is.EqualTo(106));

    var cfg = new ConfigFile(Path.Combine(_tempDir, "prefabs_disabled.cfg"), false) { SaveOnConfigSet = false };
    CannonPrefabConfig.EnableCannons = cfg.Bind("Cannon", "EnableCannons", false);
    Assert.DoesNotThrow(() => instance.RegisterPrefabs());
  }

  [Test]
  public void CannonsPlugin_RegisterCannonRPCs_RegistersHandheldAndTargetRPCs()
  {
    RPCManager.rpcEntities.Clear();
    RPCManager.RPCHashIdsToHashNames.Clear();

    CannonsPlugin.RegisterCannonRPCs();

    Assert.That(CannonHandHeldController.FireHandHeldCannon_RPC, Is.Not.Null);
    Assert.That(TargetController.FireCannonGroup_RPC, Is.Not.Null);
    Assert.That(TargetController.AutoFireCannonGroup_RPC, Is.Not.Null);
    Assert.That(TargetController.SyncCannonGroup_RPC, Is.Not.Null);
    Assert.That(RPCManager.rpcEntities.Count, Is.EqualTo(4));
  }

  [Test]
  public void CannonsPlugin_LoadImpactSoundOverride_ResolvesModuleBundleOrFallback()
  {
    var moduleBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(AssetBundleType);
    var fallbackBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(AssetBundleType);
    var moduleClip = RuntimeHelpers.GetUninitializedObject(AudioClipType);
    var fallbackClip = RuntimeHelpers.GetUninitializedObject(AudioClipType);
    LoadedBundleAssets[moduleBundle] = moduleClip;
    LoadedBundleAssets[fallbackBundle] = fallbackClip;

    // 1. Neither registered -> leaves override null
    Cannonball.ImpactSoundOverride = null!;
    CannonsPlugin.LoadImpactSoundOverride();
    Assert.That(Cannonball.ImpactSoundOverride, Is.Null);

    // 2. Fallback bundle on LoadValheimVehicleAssets._bundle
    SetStaticField(typeof(LoadValheimVehicleAssets), "_bundle", fallbackBundle);
    CannonsPlugin.LoadImpactSoundOverride();
    Assert.That(Cannonball.ImpactSoundOverride, Is.SameAs(fallbackClip));
    Assert.That(BundleLoadCalls.Last().AssetName, Is.EqualTo("impact-hit-sound-fx.mp3"));

    // 3. Dedicated module bundle takes precedence over fallback
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-cannons", moduleBundle);
    CannonsPlugin.LoadImpactSoundOverride();
    Assert.That(Cannonball.ImpactSoundOverride, Is.SameAs(moduleClip));
    Assert.That(BundleLoadCalls.Last().Bundle, Is.SameAs(moduleBundle));
  }

  [Test]
  public void CannonsPlugin_AwakeAndOnDestroy_WiresAndUnwiresCleanly()
  {
    var configPath = Path.Combine(_tempDir, "zolantris.Cannons.cfg");
    var cfg = new ConfigFile(configPath, false) { SaveOnConfigSet = false };
    var plugin = CreatePluginComponent(cfg);
    var awake = GetMethod(typeof(CannonsPlugin), "Awake", isStatic: false);
    var onDestroy = GetMethod(typeof(CannonsPlugin), "OnDestroy", isStatic: false);
    var onQuitting = GetMethod(typeof(CannonsPlugin), "OnApplicationQuitting", isStatic: true);

    awake.Invoke(plugin, null);

    Assert.That(CannonsPlugin.Instance, Is.SameAs(plugin));
    Assert.That(CannonsPlugin.HarmonyInstance, Is.Not.Null);
    Assert.That(CannonsPlugin.HarmonyInstance!.Id, Is.EqualTo(CannonsPlugin.ModGuid));
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(CannonVehicleService.Instance));
    Assert.That(VehiclePieceModuleRegistry.IsRegistered(CannonPieceModule.Id), Is.True);
    var createdModules = VehiclePieceModuleRegistry.CreateModulesForVehicle();
    Assert.That(createdModules.Any(m => m is CannonPieceModule), Is.True);
    Assert.That(
      AssetBundleRegistry.GetOrderedPrefabModules().Any(m => m.ModuleId == CannonPrefabs.Instance.ModuleId),
      Is.True);
    Assert.That(PatchedTypes, Is.EqualTo(new[] { typeof(Humanoid_CannonEquipPatch) }));

    // Verify RPC registrar was registered and runs both controllers' RPC registrations
    RPCManager.rpcEntities.Clear();
    RPCManager.RunModuleRegistrars();
    Assert.That(RPCManager.rpcEntities.Count, Is.EqualTo(4));

    // When _isApplicationQuitting == true, OnDestroy leaves everything wired
    onQuitting.Invoke(null, null);
    onDestroy.Invoke(plugin, null);
    Assert.That(CannonsPlugin.Instance, Is.SameAs(plugin));
    Assert.That(CannonsPlugin.HarmonyInstance, Is.Not.Null);
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(CannonVehicleService.Instance));
    Assert.That(VehiclePieceModuleRegistry.IsRegistered(CannonPieceModule.Id), Is.True);

    // Normal OnDestroy unwires registries, unpatches Harmony, and clears Instance
    SetStaticField(typeof(CannonsPlugin), "_isApplicationQuitting", false);
    onDestroy.Invoke(plugin, null);
    Assert.That(CannonsPlugin.Instance, Is.Null);
    Assert.That(CannonsPlugin.HarmonyInstance, Is.Null);
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(NoOpCannonVehicleService.Instance));
    Assert.That(VehiclePieceModuleRegistry.IsRegistered(CannonPieceModule.Id), Is.False);
    Assert.That(
      AssetBundleRegistry.GetOrderedPrefabModules().Any(m => m.ModuleId == CannonPrefabs.Instance.ModuleId),
      Is.False);

    // Second OnDestroy with null HarmonyInstance and different Instance does not throw or overwrite
    var otherPlugin = CreatePluginComponent(null);
    SetStaticField(typeof(CannonsPlugin), "Instance", otherPlugin);
    Assert.DoesNotThrow(() => onDestroy.Invoke(plugin, null));
    Assert.That(CannonsPlugin.Instance, Is.SameAs(otherPlugin));
  }

  [Test]
  public void CannonsPlugin_Awake_HandlesNullConfigAndMigrationException()
  {
    var awake = GetMethod(typeof(CannonsPlugin), "Awake", isStatic: false);
    var onDestroy = GetMethod(typeof(CannonsPlugin), "OnDestroy", isStatic: false);

    // 1. Null Config skips migration and config binding safely
    var nullCfgPlugin = CreatePluginComponent(null);
    Assert.DoesNotThrow(() => awake.Invoke(nullCfgPlugin, null));
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(CannonVehicleService.Instance));
    onDestroy.Invoke(nullCfgPlugin, null);

    // 2. Migration exception is caught and logged as warning, initialization still succeeds
    ClearCannonBoundKeys();
    var configPath = Path.Combine(_tempDir, "migration_fail.cfg");
    var cfg = new ConfigFile(configPath, false) { SaveOnConfigSet = false };
    var failingMigratePlugin = CreatePluginComponent(cfg);
    _throwOnLegacyMigrate = true;

    Assert.DoesNotThrow(() => awake.Invoke(failingMigratePlugin, null));
    Assert.That(_loggedMessages.Any(m => m.Contains("legacy config migration skipped")), Is.True);
    Assert.That(CannonServiceRegistry.Current, Is.SameAs(CannonVehicleService.Instance));
    Assert.That(VehiclePieceModuleRegistry.IsRegistered(CannonPieceModule.Id), Is.True);
    onDestroy.Invoke(failingMigratePlugin, null);
  }
}
