using System;
using BepInEx;
using HarmonyLib;
using Jotunn.Managers;
using Jotunn.Utils;
using PowerSystem.Patches;
using ServerSync;
using UnityEngine;
using UnityEngine.U2D;
using PowerSystem.Config;
using PowerSystem.Integrations;
using PowerSystem.Components;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using ValheimVehicles.Prefabs;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem;

[BepInPlugin(ModGuid, ModName, Version)]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(Jotunn.Main.ModGuid)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class PowerSystemPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "PowerSystem";
  public const string ModGuid = $"{Author}.{ModName}";
  public const string Version = "7.0.0";

  public static PowerSystemPlugin? Instance { get; private set; }
  internal static Harmony? HarmonyInstance { get; private set; }
  internal static PowerNetworkControllerIntegration? NetworkController { get; private set; }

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

    LoggerProvider.Setup(Logger, typeof(PowerSystemPlugin).Assembly);
    LocalizationHelper.LocalizeDelegate ??= key =>
      Localization.instance != null ? Localization.instance.Localize(key) : string.Empty;
    LocalizationHelper.SelectedLanguageProvider ??= () =>
      Localization.instance != null ? Localization.instance.GetSelectedLanguage() : string.Empty;
    PowerLocalization.LocalizeHandler ??= (key, fallback) =>
      LocalizationHelper.SafeLocalize(key, fallback);
    var translationsDir = LocalizationHelper.ResolveTranslationsDirectory(Info?.Location);
    PowerTranslations.Initialize(translationsDir);

    EnsureStandaloneBundleAndProviders(typeof(PowerSystemPlugin).Assembly);

    if (Config != null && !string.IsNullOrEmpty(Config.ConfigFilePath))
    {
      try
      {
        LegacyConfigMigrator.MigrateFromValheimRaft(Config.ConfigFilePath, "PowerSystem");
      }
      catch (Exception e)
      {
        LoggerProvider.LogWarning($"PowerSystem legacy config migration skipped: {e.Message}");
      }
    }

    if (Config != null)
    {
      PowerSystemConfig.BindConfig(Config, ModConfigSync);
    }

    NetworkController = gameObject.AddComponent<PowerNetworkControllerIntegration>();
    PowerSystemClusterManager.Init();
    PrefabManager.OnVanillaPrefabsAvailable += OnVanillaPrefabsAvailable;

    HarmonyInstance = new Harmony(ModGuid);
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(PowerRpcManagerPatches));
    HarmonyHelper.TryPatchAll(HarmonyInstance, typeof(PowerShieldRemotePatches));

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized.");
  }

  internal static void EnsureStandaloneBundleAndProviders(System.Reflection.Assembly assembly)
  {
    var powerBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle("valheim-vehicles-power", assembly);
    if (powerBundle == null)
    {
      return;
    }

    PowerRuntimeHost.PrefabAssetProvider ??= key => key switch
    {
      "Mechanism_Power_Storage_Eitr" => powerBundle.LoadAsset<GameObject>("mechanism_power_storage_eitr.prefab"),
      "Mechanism_Power_Source_Eitr" => powerBundle.LoadAsset<GameObject>("mechanism_power_source_eitr.prefab"),
      "Mechanism_Power_Activator_Plate" => powerBundle.LoadAsset<GameObject>("mechanism_activator_plate.prefab"),
      "Mechanism_PowerPylon" => powerBundle.LoadAsset<GameObject>("mechanism_power_pylon.prefab"),
      "Mechanism_Power_Shield_Generator" => powerBundle.LoadAsset<GameObject>("mechanism_power_shield_generator.prefab"),
      "Mechanism_Power_Shield_Emitter_Dome" => powerBundle.LoadAsset<GameObject>("mechanism_power_shield_emitter_dome.prefab"),
      "Mechanism_Power_Shield_Emitter_4x4" => powerBundle.LoadAsset<GameObject>("mechanism_power_shield_emitter_4x4.prefab"),
      "Mechanism_Power_Shield_Emitter_8x8" => powerBundle.LoadAsset<GameObject>("mechanism_power_shield_emitter_8x8.prefab"),
      "Mechanism_Power_Shield_Emitter_Custom" => powerBundle.LoadAsset<GameObject>("mechanism_power_shield_emitter_custom.prefab"),
      "Item_Power_Shield_Remote" => powerBundle.LoadAsset<GameObject>("item_power_shield_remote.prefab"),
      _ => null
    };
    PowerRuntimeHost.SpriteAssetProvider ??= key =>
      powerBundle.LoadAsset<SpriteAtlas>("vehicle_icons.spriteatlasv2")?.GetSprite(key);
    PowerRuntimeHost.BeamMaterialProvider ??= () =>
    {
      var mat = powerBundle.LoadAsset<Material>("M_EitrTransferBeam.mat");
      if (mat != null) return mat;
      var shader = powerBundle.LoadAsset<Shader>("S_EitrTransferBeam.shader");
      return shader != null ? new Material(shader) : null;
    };
    PowerRuntimeHost.ShieldMaterialProvider ??= () =>
    {
      var mat = powerBundle.LoadAsset<Material>("M_PowerShield.mat");
      if (mat != null) return mat;
      var shader = powerBundle.LoadAsset<Shader>("S_PowerShield.shader");
      return shader != null ? new Material(shader) : null;
    };
    PowerRuntimeHost.WireMaterialProvider ??= () =>
    {
      var mat = powerBundle.LoadAsset<Material>("debug_line_material.mat");
      return mat != null ? new Material(mat) { color = Color.black } : null;
    };
  }

  internal static void OnVanillaPrefabsAvailable()
  {
    PowerSystemPrefabs.Instance.RegisterPrefabsIfNeeded();
  }

  private void OnDestroy()
  {
    if (_isApplicationQuitting) return;
    PrefabManager.OnVanillaPrefabsAvailable -= OnVanillaPrefabsAvailable;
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
