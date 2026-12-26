using System;
using BepInEx;
using HarmonyLib;
using Jotunn.Utils;
using ServerSync;
using UnityEngine;
using ValheimVehicles;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;
using VehicleLogistics.Integrations;
using VehicleLogistics.Patches;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace VehicleLogistics;

[BepInPlugin(ModGuid, ModName, Version)]
[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(Jotunn.Main.ModGuid)]
[BepInDependency("zolantris.PowerSystem", BepInDependency.DependencyFlags.SoftDependency)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class VehicleLogisticsPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "VehicleLogistics";
  public const string ModGuid = $"{Author}.{ModName}";
  public const string Version = "7.0.0";
  public const int RequiredVehicleCoreMajorVersion = 7;

  public static VehicleLogisticsPlugin? Instance { get; private set; }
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
      LogisticsPrefabNames.SupplyCrate.GetStableHashCode(),
      LogisticsPrefabNames.SupplyCrate,
      PowerClusterRole.PassiveConsumer));
    PowerServiceRegistry.RegisterClusterParticipant(new PowerClusterParticipantDescriptor(
      LogisticsPrefabNames.DemandCrate.GetStableHashCode(),
      LogisticsPrefabNames.DemandCrate,
      PowerClusterRole.PassiveConsumer));
    PowerServiceRegistry.RegisterClusterParticipant(new PowerClusterParticipantDescriptor(
      LogisticsPrefabNames.BufferCrate.GetStableHashCode(),
      LogisticsPrefabNames.BufferCrate,
      PowerClusterRole.PassiveConsumer));
    PowerServiceRegistry.RegisterClusterParticipant(new PowerClusterParticipantDescriptor(
      LogisticsPrefabNames.CollectorCrate.GetStableHashCode(),
      LogisticsPrefabNames.CollectorCrate,
      PowerClusterRole.PassiveConsumer));
    return 4;
  }

  private void Awake()
  {
    Instance = this;
    Application.quitting += OnApplicationQuitting;

    LoggerProvider.Setup(Logger, typeof(VehicleLogisticsPlugin).Assembly);

    if (!VehicleCoreApi.ValidateCompatibility(ModName, RequiredVehicleCoreMajorVersion, out _))
    {
      return;
    }

    if (Config != null && !string.IsNullOrEmpty(Config.ConfigFilePath))
    {
      try
      {
        LegacyConfigMigrator.MigrateFromValheimRaft(Config.ConfigFilePath, LogisticsConfig.SectionKey);
      }
      catch (Exception e)
      {
        LoggerProvider.LogWarning($"VehicleLogistics legacy config migration skipped: {e.Message}");
      }
    }

    if (Config != null)
    {
      LogisticsConfig.BindConfig(Config, ModConfigSync);
    }

    var logisticsBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-logistics",
      typeof(VehicleLogisticsPlugin).Assembly);
    if (logisticsBundle != null)
    {
      LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-logistics", logisticsBundle);
    }

    RegisterPowerParticipants();
    LogisticsBridgeRegistry.Register(LogisticsBridgeService.Instance);
    LogisticsTranslations.Initialize(LocalizationHelper.ResolveTranslationsDirectory(Info?.Location));
    RPCManager.RegisterModuleRegistrar(LogisticsRPC.RegisterAll);
    PrefabRegistryController.RegisterModule(LogisticsPrefabs.Instance);

    HarmonyInstance = new Harmony(ModGuid);
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(Logistics_Patches));

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized.");
  }

  private void OnDestroy()
  {
    if (_isApplicationQuitting) return;

    LogisticsBridgeRegistry.Unregister(LogisticsBridgeService.Instance);
    AssetBundleRegistry.UnregisterPrefabModule(LogisticsPrefabs.Instance.ModuleId);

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
