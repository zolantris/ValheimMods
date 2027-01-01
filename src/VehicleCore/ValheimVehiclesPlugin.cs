using System;
using System.Collections;
using System.Diagnostics;
using BepInEx;
using BepInEx.Configuration;
using DynamicLocations;
using DynamicLocations.API;
using DynamicLocations.Controllers;
using JetBrains.Annotations;
using Jotunn.Managers;
using Jotunn.Utils;
using ServerSync;
using UnityEngine;
using UnityEngine.Rendering;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.Injections;
using ValheimVehicles.Integrations;
using ValheimVehicles.ModSupport;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Providers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using ValheimVehicles.ValheimVehicles.Integrations;
using ZdoWatcher;
using Zolantris.ModUtils;

namespace ValheimVehicles;

/// <summary>
/// Standalone BepInEx core plugin (<c>zolantris.VehicleCore</c>) owning shared vehicle
/// controllers, physics settings, core configs, Harmony patches, DynamicLocations integration,
/// and extension registries for ValheimRAFT and modular vehicle add-ons.
/// </summary>
[BepInPlugin(VehicleCoreApi.PluginGuid, "VehicleCore", BuildInfo.Version)]
[BepInDependency(ZdoWatcherPlugin.ModGuid)]
[BepInDependency(DynamicLocationsPlugin.BepInGuid, DynamicLocationsPlugin.Version)]
[BepInDependency(Jotunn.Main.ModGuid)]
[BepInDependency("zolantris.PowerSystem", BepInDependency.DependencyFlags.SoftDependency)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class ValheimVehiclesPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string Version = BuildInfo.Version;
  public const string ModName = "ValheimVehicles";
  public const string ModGuid = VehicleCoreApi.PluginGuid;
  public const string HarmonyGuid = ModGuid;

  internal static readonly string[] LegacyCoreConfigSections =
  [
    "Patches",
    "PrefabConfig",
    "Server config",
    "Graphics",
    "Ram: Prefabs",
    "Ram: Vehicles",
    "RecipeConfig",
    "RecipeConfig: Enabled",
    "RecipeConfig: HullMaterial",
    "Vehicle Debugging",
    "Vehicle Pieces",
    "Propulsion",
    "ModSupport:Generic",
    "ModSupport:Assets",
    "ModSupport:DynamicLocations",
    "ModSupport:DebugOptimizations",
    "Vehicle Physics",
    "Vehicle Physics: Floatation",
    "Vehicle Physics: Velocity Mode",
    "MinimapConfig",
    "Hud",
    "Camera Optimizations",
    "Camera Zoom",
    "Rendering",
    "VehicleGlobal",
    "VehicleGlobal:Sound",
    "VehicleGlobal:Updates",
    "Gui",
    "Input",
    "Edge Climb",
    "Docking",
    "Docking: Client",
    "Mod: PieceOverlap"
  ];

  public static bool HasRunSetup;
  private static bool HasCreatedConfig = false;
  private static bool _isApplicationQuitting;
  private static bool _hasBootstrappedCore;
  private RetryGuard _languageRetry;

  private MapPinSync _mapPinSync;
  private ScreenSizeWatcher _screenSizeWatcher;

  public static ValheimVehiclesPlugin Instance { get; private set; }
  private Coroutine? translationRoutine = null;

  private void Awake()
  {
    Instance = this;
    Application.quitting += OnApplicationQuitting;
    _languageRetry = new RetryGuard(Instance);

    if (Logger != null)
    {
      ProviderInitializers.InitProviders(Logger, gameObject);
    }

    // Wire shared LocalizationHelper delegates so satellite mods and Lite-mode installs
    // localize cleanly even when PowerSystem is not installed.
    LocalizationHelper.LocalizeDelegate ??= key =>
      Localization.instance != null ? Localization.instance.Localize(key) : string.Empty;
    LocalizationHelper.SelectedLanguageProvider ??= () =>
      Localization.instance != null ? Localization.instance.GetSelectedLanguage() : string.Empty;

    var coreTranslationsDir = LocalizationHelper.ResolveTranslationsDirectory(Info?.Location);
    if (!string.IsNullOrWhiteSpace(coreTranslationsDir))
    {
      LocalizationHelper.RegisterModuleTranslationSource(ModGuid, coreTranslationsDir!);
    }

    if (!LoadValheimVehicleAssets._bundle)
    {
      PrefabRegistryController.InitValheimVehiclesAssetBundle();
    }

    // Migrate legacy ValheimRAFT settings when running as a standalone BepInEx plugin.
    if (Config != null && !string.IsNullOrEmpty(Config.ConfigFilePath))
    {
      try
      {
        LegacyConfigMigrator.MigrateSectionsFromValheimRaft(Config.ConfigFilePath, LegacyCoreConfigSections);
      }
      catch (Exception e)
      {
        LoggerProvider.LogWarning($"VehicleCore legacy config migration skipped: {e.Message}");
      }
    }

    if (Config != null && !_hasBootstrappedCore)
    {
      BootstrapCoreRuntime(Config);
    }

    // critical for tmp pro to work. Default fonts are not set or resolved without this.
    TMPProHelpers.Init();
  }

  private void BootstrapCoreRuntime(ConfigFile config)
  {
    _hasBootstrappedCore = true;

    ModConfigSync ??= new ConfigSync("VehicleCore")
    {
      DisplayName = "VehicleCore",
      CurrentVersion = BuildInfo.Version,
      ModRequired = true,
      IsLocked = true
    };

    CreateConfigFromValheimRAFTPluginConfig(ModConfigSync, config);
    PatchController.Apply(HarmonyGuid);
    AddPhysicsSettings();
    RegisterCoreConsoleCommands();

    Zolantris.ModUtils.Power.PowerRuntimeHost.DeferStandalonePrefabRegistration = true;
    PrefabManager.OnVanillaPrefabsAvailable += () =>
    {
      PrefabRegistryController.Initialize(config, VehicleCoreApi.PackageId, BuildInfo.Version);
      PrefabRegistryController.InitAfterVanillaItemsAndPrefabsAreAvailable();
    };

    VehicleZDOWatcherDelegate.RegisterToZdoManager();
    AddModSupportDynamicLocations();

    var renderPipeline = GraphicsSettings.defaultRenderPipeline;
    if (renderPipeline != null)
    {
      LoggerProvider.LogDebug($"Valheim GameEngine is using: <{renderPipeline}> graphics pipeline ");
    }
  }

  private void AddModSupportDynamicLocations()
  {
    var loginConfig = DynamicLoginIntegration.CreateConfig(this, PrefabNames.WaterVehicleShip);
    var integrationInstance = new DynamicLocationsLoginIntegration(loginConfig);
    LoginAPIController.AddLoginApiIntegration(integrationInstance);
  }

  private static void RegisterCoreConsoleCommands()
  {
#if DEBUG
    CommandManager.Instance.AddConsoleCommand(new VehicleDebugCommands());
#endif
    CommandManager.Instance.AddConsoleCommand(new VehicleCommands());
  }

  internal static void AddPhysicsSettings()
  {
    LayerHelpers.PrintAllLayers();

    var layer = LayerMask.NameToLayer("vehicle");
    for (var index = 0; index < 32; ++index)
    {
      Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, index,
        Physics.GetIgnoreLayerCollision(layer, index));
    }

    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("vehicle"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("piece"), false);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("character"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("smoke"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("character_ghost"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("weapon"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("blocker"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("pathblocker"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("viewblock"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("character_net"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("character_noenv"), true);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("Default_small"), false);
    Physics.IgnoreLayerCollision(LayerHelpers.CustomRaftLayer, LayerMask.NameToLayer("Default"), false);
  }

  private void OnDestroy()
  {
    Application.quitting -= OnApplicationQuitting;
    if (_isApplicationQuitting) return;
    if (_hasBootstrappedCore)
    {
      PatchController.UnpatchSelf();
      _hasBootstrappedCore = false;
    }
  }

  private static void OnApplicationQuitting()
  {
    _isApplicationQuitting = true;
  }

  private IEnumerator UpdateTranslationsRoutine()
  {
    // bail at 10 seconds and add OnLanguageChanged regardless
    var timer = Stopwatch.StartNew();
    while (timer.ElapsedMilliseconds < 10000 && !ModTranslations.CanRunLocalization())
    {
      yield return null;
    }
    Localization.OnLanguageChange += OnLanguageChanged;
    OnLanguageChanged();

    ModTranslations.ForceUpdateTranslations();
    // must wait for next-frame otherwise Awake and other lifecycles might not have fired for translations api.
    yield return new WaitForFixedUpdate();
    ModTranslations.ForceUpdateTranslations();
    yield return new WaitForSeconds(3f);
    ModTranslations.ForceUpdateTranslations();


    // wait a bit then fire next update. ModTranslations API is flaky on init.
    yield return new WaitForSeconds(10f);
    _languageRetry.Reset();
    OnLanguageChanged();

    // do it 1 more time.
    yield return new WaitForSeconds(20f);
    _languageRetry.Reset();
    OnLanguageChanged();

    translationRoutine = null;
  }

  private void OnEnable()
  {
    Setup();
    translationRoutine = StartCoroutine(UpdateTranslationsRoutine());
  }

  private void OnDisable()
  {
    // cancels retries.
    CancelInvoke();

    if (translationRoutine != null)
    {
      StopCoroutine(translationRoutine);
      translationRoutine = null;
    }

    HasRunSetup = false;
    if (_mapPinSync != null)
    {
      Destroy(_mapPinSync);
    }

    if (Localization.instance != null)
    {

      Localization.OnLanguageChange -= OnLanguageChanged;
    }
  }

  public void Setup()
  {
    if (HasRunSetup) return;
    // components
    SetupComponents();

    HasRunSetup = true;
  }

  private void SetupComponents()
  {
    _mapPinSync = gameObject.AddComponent<MapPinSync>();
    _screenSizeWatcher = gameObject.AddComponent<ScreenSizeWatcher>();
  }

  private void OnLanguageChanged()
  {
    ModTranslations.ForceUpdateTranslations();
    if (!string.IsNullOrEmpty(ModTranslations.CurrentLocalizeLanguage))
    {
      LocalizationHelper.NotifyLanguageChanged(ModTranslations.CurrentLocalizeLanguage);
    }
    if (!ModTranslations.IsHealthy())
    {
      _languageRetry.Retry(OnLanguageChanged, 1f);
    }
    else
    {
      _languageRetry.Reset();
    }
  }

  internal static ConfigSync ModConfigSync = null!;

  /// <summary>
  /// This should only be called from the ValheimRAFT mod.
  /// </summary>
  [UsedImplicitly]
  public static void CreateConfigFromValheimRAFTPluginConfig(ConfigSync configSync, ConfigFile config)
  {
    if (HasCreatedConfig)
    {
      return;
    }

    ModConfigSync = configSync;

    PatchConfig.BindConfig(config, ModConfigSync);

    // generic prefab config (catch all until these are specialized)
    PrefabConfig.BindConfig(config, ModConfigSync);

    // other configs
    RamConfig.BindConfig(config, ModConfigSync);
    PrefabRecipeConfig.BindConfig(config, ModConfigSync);
    VehicleGuiMenuConfig.BindConfig(config, ModConfigSync);
    PropulsionConfig.BindConfig(config, ModConfigSync);
    ModSupportConfig.BindConfig(config, ModConfigSync);
    PhysicsConfig.BindConfig(config, ModConfigSync);
    MinimapConfig.BindConfig(config, ModConfigSync);
    HudConfig.BindConfig(config, ModConfigSync);
    CameraConfig.BindConfig(config, ModConfigSync);
    RenderingConfig.BindConfig(config, ModConfigSync);
    VehicleGlobalConfig.BindConfig(config, ModConfigSync);
    GuiConfig.BindConfig(config, ModConfigSync);
    InputsConfig.BindConfig(config, ModConfigSync);
    EdgeClimbConfig.BindConfig(config, ModConfigSync);
    DockingConfig.BindConfig(config, ModConfigSync);

    // Sub-Mods
    Mod_PieceOverlapConfig.BindConfig(config, ModConfigSync);

    LoggerProvider.LogInfo("Plugin ValheimVehicles started on server.");

    HasCreatedConfig = true;
  }
}