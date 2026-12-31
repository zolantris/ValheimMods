using System;
using BepInEx;
using Jotunn.Utils;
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

namespace SwivelMechanisms;

[BepInPlugin(ModGuid, ModName, Version)]
[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(Jotunn.Main.ModGuid)]
[BepInDependency("zolantris.PowerSystem", BepInDependency.DependencyFlags.SoftDependency)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class SwivelMechanismsPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "SwivelMechanisms";
  public const string ModGuid = $"{Author}.{ModName}";
  public const string Version = "7.0.0";
  public const int RequiredVehicleCoreMajorVersion = 7;

  public static SwivelMechanismsPlugin? Instance { get; private set; }

  private static ConfigSync? _modConfigSync;
  public static ConfigSync ModConfigSync => _modConfigSync ??= new(ModName)
  {
    DisplayName = ModName,
    CurrentVersion = Version,
    ModRequired = true,
    IsLocked = true
  };

  private static bool _isApplicationQuitting;
  private bool _zdoHooksRegistered;
  private SwivelUIPanelComponentIntegration? _swivelUIPanel;

  public static int RegisterPowerParticipants()
  {
    PowerServiceRegistry.RegisterClusterParticipant(new PowerClusterParticipantDescriptor(
      PrefabNames.SwivelPrefabName.GetStableHashCode(),
      PrefabNames.SwivelPrefabName,
      PowerClusterRole.Consumer));
    return 1;
  }

  private void Awake()
  {
    Instance = this;
    Application.quitting += OnApplicationQuitting;

    LoggerProvider.Setup(Logger, typeof(SwivelMechanismsPlugin).Assembly);
    if (!VehicleCoreApi.ValidateCompatibility(ModName, RequiredVehicleCoreMajorVersion, out _))
    {
      return;
    }

    var swivelsBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-swivels",
      typeof(SwivelMechanismsPlugin).Assembly);
    if (swivelsBundle != null)
    {
      LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-swivels", swivelsBundle);
    }

    RegisterPowerParticipants();
    SwivelPowerConfigSync.EnsureSubscribed();
    SwivelPowerConfigSync.SyncFromCurrentConfig();

    SwivelPrefabConfigRPC.CoroutineHostProvider = () => Instance;
    RPCManager.RegisterModuleRegistrar(SwivelPrefabConfigRPC.RegisterAll);
    PrefabRegistryController.RegisterModule(SwivelMechanismsPrefabs.Instance);

    SwivelServiceRegistry.Register(SwivelService.Instance);
    SwivelRuntimeBridgeRegistry.Register(SwivelRuntimeBridge.Instance);

    RegisterZdoHooks();
    SwivelTranslations.Initialize(LocalizationHelper.ResolveTranslationsDirectory(Info?.Location));
    _swivelUIPanel = gameObject.AddComponent<SwivelUIPanelComponentIntegration>();

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized.");
  }

  internal void RegisterZdoHooks()
  {
    if (_zdoHooksRegistered) return;
    ZdoWatchController.OnLoad += OnZdoLoaded;
    ZdoWatchController.OnDeserialize += OnZdoLoaded;
    ZdoWatchController.OnReset += OnZdoReset;
    _zdoHooksRegistered = true;
  }

  internal void UnregisterZdoHooks()
  {
    if (!_zdoHooksRegistered) return;
    ZdoWatchController.OnLoad -= OnZdoLoaded;
    ZdoWatchController.OnDeserialize -= OnZdoLoaded;
    ZdoWatchController.OnReset -= OnZdoReset;
    _zdoHooksRegistered = false;
  }

  private static void OnZdoLoaded(ZDO zdo)
  {
    SwivelComponentBridge.InitZdo(zdo);
  }

  private static void OnZdoReset(ZDO zdo)
  {
    SwivelComponentBridge.RemoveZdo(zdo);
  }

  private void OnDestroy()
  {
    if (_isApplicationQuitting) return;

    UnregisterZdoHooks();
    SwivelTranslations.Reset();
    SwivelPowerConfigSync.Unsubscribe();
    SwivelMechanismsPrefabs.ResetListenerForTests();
    SwivelServiceRegistry.Unregister(SwivelService.Instance);
    SwivelRuntimeBridgeRegistry.Unregister(SwivelRuntimeBridge.Instance);
    SwivelPrefabConfigRPC.CoroutineHostProvider = null;
    AssetBundleRegistry.UnregisterPrefabModule(SwivelMechanismsPrefabs.Instance.ModuleId);

    if (_swivelUIPanel != null)
    {
      Destroy(_swivelUIPanel);
      _swivelUIPanel = null;
    }

    if (Instance == this)
    {
      Instance = null;
    }
  }

  private static void OnApplicationQuitting()
  {
    _isApplicationQuitting = true;
  }
}
