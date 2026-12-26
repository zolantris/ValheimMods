using System;
using BepInEx;
using HarmonyLib;
using Jotunn.Utils;
using ServerSync;
using UnityEngine;
using ValheimVehicles;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Providers;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using Cannons.Integrations;
using Cannons.Patches;
using Cannons.Providers;
using Cannons.Services;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace Cannons;

[BepInPlugin(ModGuid, ModName, Version)]
[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(Jotunn.Main.ModGuid)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class CannonsPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "Cannons";
  public const string ModGuid = $"{Author}.{ModName}";
  public const string Version = "7.0.0";
  public const int RequiredVehicleCoreMajorVersion = 7;
  internal static readonly string[] LegacyConfigSections =
  [
    "PrefabConfig: VehicleCannons",
    "PrefabConfig: Cannonballs",
    "PrefabConfig: CannonHandheld",
    "PrefabConfig: CannonControlCenter",
    "PrefabConfig: PowderBarrel"
  ];

  public static CannonsPlugin? Instance { get; private set; }
  internal static Harmony? HarmonyInstance { get; private set; }

  private static ConfigSync? _modConfigSync;
  public static ConfigSync ModConfigSync => _modConfigSync ??= new(ModName)
  {
    DisplayName = ModName,
    CurrentVersion = Version,
    ModRequired = true,
    IsLocked = true
  };

  private static bool _isApplicationQuitting;

  private void Awake()
  {
    Instance = this;
    Application.quitting += OnApplicationQuitting;

    LoggerProvider.Setup(Logger, typeof(CannonsPlugin).Assembly);
    if (!VehicleCoreApi.ValidateCompatibility(ModName, RequiredVehicleCoreMajorVersion, out _))
    {
      return;
    }

    if (Config != null && !string.IsNullOrEmpty(Config.ConfigFilePath))
    {
      try
      {
        LegacyConfigMigrator.MigrateSectionsFromValheimRaft(Config.ConfigFilePath, LegacyConfigSections);
      }
      catch (Exception e)
      {
        LoggerProvider.LogWarning($"Cannons legacy config migration skipped: {e.Message}");
      }
    }

    if (Config != null)
    {
      CannonPrefabConfig.BindConfig(Config, ModConfigSync);
    }

    var cannonsBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-cannons",
      typeof(CannonsPlugin).Assembly);
    if (cannonsBundle != null)
    {
      LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-cannons", cannonsBundle);
    }

    CannonServiceRegistry.Register(CannonVehicleService.Instance);
    CannonTranslations.Initialize(LocalizationHelper.ResolveTranslationsDirectory(Info?.Location));
    VehiclePieceModuleRegistry.Register(CannonPieceModule.Id, () => new CannonPieceModule());
    PrefabRegistryController.RegisterModule(CannonPrefabs.Instance);
    RPCManager.RegisterModuleRegistrar(RegisterCannonRPCs);
    LoadImpactSoundOverride();

    HarmonyInstance = new Harmony(ModGuid);
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(Humanoid_CannonEquipPatch));

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized.");
  }

  internal static void RegisterCannonRPCs()
  {
    CannonHandHeldController.RegisterCannonControllerRPCs();
    TargetController.RegisterCannonControllerRPCs();
  }

  internal static void LoadImpactSoundOverride()
  {
    var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-cannons");
    if (bundle == null)
    {
      bundle = LoadValheimVehicleAssets._bundle;
    }

    if (bundle != null)
    {
      Cannonball.ImpactSoundOverride = bundle.LoadAsset<AudioClip>("impact-hit-sound-fx.mp3");
    }
  }

  private void OnDestroy()
  {
    if (_isApplicationQuitting) return;

    CannonServiceRegistry.Unregister(CannonVehicleService.Instance);
    VehiclePieceModuleRegistry.Unregister(CannonPieceModule.Id);
    AssetBundleRegistry.UnregisterPrefabModule(CannonPrefabs.Instance.ModuleId);

    if (HarmonyInstance != null)
    {
      var unpatchSelf = typeof(Harmony).GetMethod("UnpatchSelf", Type.EmptyTypes);
      if (unpatchSelf != null)
      {
        unpatchSelf.Invoke(HarmonyInstance, null);
      }
      else
      {
        var unpatchAll = typeof(Harmony).GetMethod("UnpatchAll", [typeof(string)]);
        unpatchAll?.Invoke(HarmonyInstance, [HarmonyInstance.Id]);
      }

      HarmonyInstance = null;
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
