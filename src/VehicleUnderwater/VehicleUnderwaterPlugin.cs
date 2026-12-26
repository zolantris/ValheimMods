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
using ValheimVehicles.Providers;
using VehicleUnderwater.Integrations;
using VehicleUnderwater.Prefabs;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace VehicleUnderwater;

[BepInPlugin(ModGuid, ModName, Version)]
[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(Jotunn.Main.ModGuid)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class VehicleUnderwaterPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "VehicleUnderwater";
  public const string ModGuid = $"{Author}.{ModName}";
  public const string Version = "7.0.0";
  public const int RequiredVehicleCoreMajorVersion = 7;
  internal static readonly string[] LegacyConfigSections = ["Underwater", "Underwater: Debug", "CustomMesh"];

  public static VehicleUnderwaterPlugin? Instance { get; private set; }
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

    LoggerProvider.Setup(Logger, typeof(VehicleUnderwaterPlugin).Assembly);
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
        LoggerProvider.LogWarning($"VehicleUnderwater legacy config migration skipped: {e.Message}");
      }
    }

    if (Config != null)
    {
      CustomMeshConfig.BindConfig(Config, ModConfigSync);
      WaterConfig.BindConfig(Config, ModConfigSync);
    }

    var underwaterBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-underwater",
      typeof(VehicleUnderwaterPlugin).Assembly);
    if (underwaterBundle != null)
    {
      LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-underwater", underwaterBundle);
    }

    WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
    UnderwaterTranslations.Initialize(LocalizationHelper.ResolveTranslationsDirectory(Info?.Location));
    VehicleMovementRegistry.Register(SubmarineBallastProvider.ModeId, () => new SubmarineBallastProvider());
    VehiclePieceModuleRegistry.Register(UnderwaterPieceModule.Id, () => new UnderwaterPieceModule());
    PrefabRegistryController.RegisterModule(UnderwaterPrefabs.Instance);

    HarmonyInstance = new Harmony(ModGuid);
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(WaterVolume_WaterPatches));
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(GameCamera_WaterPatches));
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(Character_WaterPatches));
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(Fireplace_WaterPatches));

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized.");
  }

  private void OnDestroy()
  {
    if (_isApplicationQuitting) return;

    WaterZoneServiceRegistry.Unregister(WaterZoneServiceImpl.Instance);
    VehicleMovementRegistry.Unregister(SubmarineBallastProvider.ModeId);
    VehiclePieceModuleRegistry.Unregister(UnderwaterPieceModule.Id);
    AssetBundleRegistry.UnregisterPrefabModule(UnderwaterPrefabs.Instance.ModuleId);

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
