using System;
using BepInEx;
using Jotunn.Utils;
using ServerSync;
using UnityEngine;
using ValheimVehicles;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Providers;
using VehicleLand.Integrations;
using VehicleLand.Prefabs;
using VehicleLand.Providers;
using VehicleLand.Services;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace VehicleLand;

[BepInPlugin(ModGuid, ModName, Version)]
[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(Jotunn.Main.ModGuid)]
[BepInDependency("zolantris.PowerSystem", BepInDependency.DependencyFlags.SoftDependency)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class VehicleLandPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "VehicleLand";
  public const string ModGuid = $"{Author}.{ModName}";
  public const string Version = "7.0.0";
  public const int RequiredVehicleCoreMajorVersion = 7;

  public static VehicleLandPlugin? Instance { get; private set; }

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

    LoggerProvider.Setup(Logger, typeof(VehicleLandPlugin).Assembly);
    if (!VehicleCoreApi.ValidateCompatibility(ModName, RequiredVehicleCoreMajorVersion, out _))
    {
      return;
    }

    var landBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-land",
      typeof(VehicleLandPlugin).Assembly);
    if (landBundle != null)
    {
      LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-land", landBundle);
    }

    LandVehicleServiceRegistry.Register(LandVehicleService.Instance);
    LandTranslations.Initialize(LocalizationHelper.ResolveTranslationsDirectory(Info?.Location));
    VehicleMovementRegistry.Register(LandMovementProvider.ModeId, () => new LandMovementProvider());
    VehiclePieceModuleRegistry.Register(LandPieceModule.Id, () => new LandPieceModule());
    PrefabRegistryController.RegisterModule(LandPrefabs.Instance);
    LandVehicleService.Instance.EnsureFallbackPrefabs(
      LoadValheimVehicleAssets.TankTreadsSingle,
      LoadValheimVehicleAssets.WheelSingle);

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized.");
  }

  private void OnDestroy()
  {
    if (_isApplicationQuitting) return;

    LandVehicleServiceRegistry.Unregister(LandVehicleService.Instance);
    VehicleMovementRegistry.Unregister(LandMovementProvider.ModeId);
    VehiclePieceModuleRegistry.Unregister(LandPieceModule.Id);
    AssetBundleRegistry.UnregisterPrefabModule(LandPrefabs.Instance.ModuleId);
    Application.quitting -= OnApplicationQuitting;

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
