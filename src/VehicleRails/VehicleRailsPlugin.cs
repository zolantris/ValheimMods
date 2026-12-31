using System;
using BepInEx;
using HarmonyLib;
using Jotunn.Utils;
using ServerSync;
using UnityEngine;
using ValheimVehicles;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Providers;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.RailSystem;
using VehicleRails.Integrations;
using VehicleRails.Providers;
using VehicleRails.Services;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace VehicleRails;

[BepInPlugin(ModGuid, ModName, Version)]
[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(Jotunn.Main.ModGuid)]
[BepInDependency("zolantris.PowerSystem", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("zolantris.VehicleLogistics", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("zolantris.SwivelMechanisms", BepInDependency.DependencyFlags.SoftDependency)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class VehicleRailsPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "VehicleRails";
  public const string ModGuid = $"{Author}.{ModName}";
  public const string Version = "7.0.0";
  public const int RequiredVehicleCoreMajorVersion = 7;
  public const float RelaySpireMinJoinRange = 64f;

  public static VehicleRailsPlugin? Instance { get; private set; }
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

  public static int RegisterPowerParticipants()
  {
    PowerServiceRegistry.RegisterClusterParticipant(new PowerClusterParticipantDescriptor(
      RailPrefabNames.RailRelaySpire.GetStableHashCode(),
      RailPrefabNames.RailRelaySpire,
      PowerClusterRole.Pylon,
      RelaySpireMinJoinRange));
    return 1;
  }

  private void Awake()
  {
    Instance = this;
    Application.quitting += OnApplicationQuitting;

    LoggerProvider.Setup(Logger, typeof(VehicleRailsPlugin).Assembly);
    if (!VehicleCoreApi.ValidateCompatibility(ModName, RequiredVehicleCoreMajorVersion, out _))
    {
      return;
    }

    if (Config != null && !string.IsNullOrEmpty(Config.ConfigFilePath))
    {
      try
      {
        LegacyConfigMigrator.MigrateFromValheimRaft(Config.ConfigFilePath, RailConfig.SectionKey);
      }
      catch (Exception e)
      {
        LoggerProvider.LogWarning($"VehicleRails legacy config migration skipped: {e.Message}");
      }
    }

    if (Config != null)
    {
      RailConfig.BindConfig(Config, ModConfigSync);
    }

    if (RailConfig.ShowRailCarsOnMap != null)
    {
      RailConfig.ShowRailCarsOnMap.SettingChanged += HandleShowRailCarsOnMapChanged;
    }

    var railsBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-rails",
      typeof(VehicleRailsPlugin).Assembly);
    if (railsBundle != null)
    {
      LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-rails", railsBundle);
    }

    RegisterPowerParticipants();
    RailServiceRegistry.Register(RailNetworkService.Instance);
    RailTranslations.Initialize(LocalizationHelper.ResolveTranslationsDirectory(Info?.Location));
    VehiclePiecePlacementRules.RegisterDisallowedOnVehicle(RailPrefabNames.IsDisallowedOnVehicle);
    VehicleMovementRegistry.Register(RailMovementProvider.ModeId, () => new RailMovementProvider());
    VehiclePieceModuleRegistry.Register(RailPieceModule.Id, () => new RailPieceModule());
    RailPowerDebugProvider.Register();
    RPCManager.RegisterModuleRegistrar(RegisterAllRpcs);
    PrefabRegistryController.RegisterModule(RailPrefabs.Instance);

    HarmonyInstance = new Harmony(ModGuid);
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(RailNetwork_Patches));
#if DEBUG
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(VehicleRails.Patches.RailJitterDebugMarkerPatches));
#endif

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized.");
  }

  private static void RegisterAllRpcs()
  {
    RailSystemRPC.RegisterAll();
    RailTrackedZdoRPC.RegisterAll();
  }

  private static void HandleShowRailCarsOnMapChanged(object sender, EventArgs e)
  {
    RailNetworkService.Instance.NotifyShowRailCarsOnMapChanged();
  }

  private void OnDestroy()
  {
    if (_isApplicationQuitting) return;

    if (RailConfig.ShowRailCarsOnMap != null)
    {
      RailConfig.ShowRailCarsOnMap.SettingChanged -= HandleShowRailCarsOnMapChanged;
    }

    RailServiceRegistry.Unregister(RailNetworkService.Instance);
    VehicleMovementRegistry.Unregister(RailMovementProvider.ModeId);
    VehiclePieceModuleRegistry.Unregister(RailPieceModule.Id);
    VehiclePiecePlacementRules.UnregisterDisallowedOnVehicle(RailPrefabNames.IsDisallowedOnVehicle);
    RailPowerDebugProvider.Unregister();
    AssetBundleRegistry.UnregisterPrefabModule(RailPrefabs.Instance.ModuleId);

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
