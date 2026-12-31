using System;
using BepInEx;
using HarmonyLib;
using Jotunn.Utils;
using ServerSync;
using UnityEngine;
using ValheimVehicles;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Providers;
using ValheimVehicles.RPC;
using VehicleTools.Config;
using VehicleTools.Controllers;
using VehicleTools.Integrations;
using VehicleTools.Patches;
using VehicleTools.Prefabs;
using VehicleTools.RPC;
using VehicleTools.Services;
using VehicleTools.UI;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace VehicleTools;

[BepInPlugin(ModGuid, ModName, Version)]
[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(Jotunn.Main.ModGuid)]
[BepInDependency("zolantris.VehicleLogistics", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("zolantris.SwivelMechanisms", BepInDependency.DependencyFlags.SoftDependency)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class VehicleToolsPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "VehicleTools";
  public const string ModGuid = $"{Author}.{ModName}";
  public const string Version = "7.0.0";
  public const int RequiredVehicleCoreMajorVersion = 7;
  internal static readonly string[] LegacyConfigSections = ["Vehicle Fabrication"];

  public static VehicleToolsPlugin? Instance { get; private set; }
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

    LoggerProvider.Setup(Logger, typeof(VehicleToolsPlugin).Assembly);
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
        LoggerProvider.LogWarning($"VehicleTools legacy config migration skipped: {e.Message}");
      }
    }

    if (Config != null)
    {
      FabricationConfig.BindConfig(Config, ModConfigSync);
      RecallConfig.BindConfig(Config, ModConfigSync);
    }

    var toolsBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-tools",
      typeof(VehicleToolsPlugin).Assembly);
    if (toolsBundle != null)
    {
      LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-tools", toolsBundle);
    }

    FabricationService.Instance.Subscribe();
    ToolsServiceRegistry.Register(ToolsService.Instance);
    ToolsTranslations.Initialize(LocalizationHelper.ResolveTranslationsDirectory(Info?.Location));
    FabricationServiceRegistry.Register(FabricationService.Instance);
    VehiclePieceModuleRegistry.Register(ToolsPieceModule.Id, () => new ToolsPieceModule());
    RPCManager.RegisterModuleRegistrar(FabricationRPC.RegisterAll);
    RPCManager.RegisterModuleRegistrar(VehicleRecallRPC.RegisterAll);
    RecallWaterUse_Patches.OnRecallToolUsed = VehicleRecallController.HandleToolUse;
    VehicleRecallController.OnOpenConfiguratorRequested = item => VehicleRecallUIPanel.EnsureInstance().Open(item);
    PrefabRegistryController.RegisterModule(ToolsPrefabs.Instance);

    HarmonyInstance = new Harmony(ModGuid);
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(HarnessFallDamagePatch));
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(FabricationWearNTear_Patches));
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(RecallRepairBlock_Patches));
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(RecallUpgradeTier_Patches));
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(RecallWaterUse_Patches));

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized.");
  }

  private void OnDestroy()
  {
    if (_isApplicationQuitting) return;

    FabricationService.Instance.Unsubscribe();
    ToolsServiceRegistry.Unregister(ToolsService.Instance);
    FabricationServiceRegistry.Unregister(FabricationService.Instance);
    VehiclePieceModuleRegistry.Unregister(ToolsPieceModule.Id);
    VehicleRecallController.OnOpenConfiguratorRequested = null;
    VehicleRecallItemRegistry.UnsubscribeFromRecipeChanges();
    VehicleRecallBeaconPrefab.UnsubscribeFromRecipeChanges();
    AssetBundleRegistry.UnregisterPrefabModule(ToolsPrefabs.Instance.ModuleId);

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
