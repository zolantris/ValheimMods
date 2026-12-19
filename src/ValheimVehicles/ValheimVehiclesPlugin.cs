using System.Collections;
using System.Diagnostics;
using BepInEx;
using BepInEx.Configuration;
using JetBrains.Annotations;
using ServerSync;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using Zolantris.Shared;
using DynamicLocations;
using ValheimVehicles.ValheimVehicles.Integrations;
using ZdoWatcher;

namespace ValheimVehicles;

// todo make this a full plugin

/// <summary>
/// This is an internal plugin of ValheimRAFT and just mounts as a MonoBehavior within ValheimRAFT. ValheimVehicles is the modern API for ValheimRAFT and should never directly reference ValheimRAFT.
/// </summary>
// [BepInPlugin(ModGuid, ModName, BuildInfo.Version)]
public class ValheimVehiclesPlugin : MonoBehaviour
{
  public const string Author = "zolantris";
  public const string Version = "1.0.0";
  internal const string ModName = "ValheimVehicles";

  // not to be used. This GUID is for internal usage only. The real GUID is in ValheimRAFTPlugin.
  public const string ModGuid = $"{Author}.{ModName}";
  public static bool HasRunSetup;
  private static bool HasCreatedConfig = false;
  private RetryGuard _languageRetry;

  private MapPinSync _mapPinSync;
  private SwivelUIPanelComponentIntegration _swivelUIPanel;
  private ScreenSizeWatcher _screenSizeWatcher;
  private PowerNetworkControllerIntegration _powerNetworkController;

  public static ValheimVehiclesPlugin Instance { get; private set; }
  private Coroutine? translationRoutine = null;

  private void Awake()
  {
    Instance = this;
    _languageRetry = new RetryGuard(Instance);

    if (!LoadValheimVehicleAssets._bundle)
    {
      PrefabRegistryController.InitValheimVehiclesAssetBundle();
    }

    // critical for tmp pro to work. Default fonts are not set or resolved without this.
    TMPProHelpers.Init();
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
    _swivelUIPanel = gameObject.AddComponent<SwivelUIPanelComponentIntegration>();
    _screenSizeWatcher = gameObject.AddComponent<ScreenSizeWatcher>();
    _powerNetworkController = gameObject.AddComponent<PowerNetworkControllerIntegration>();
  }

  private void OnLanguageChanged()
  {
    ModTranslations.ForceUpdateTranslations();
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
    // prefab configs (all variants);
    CannonPrefabConfig.BindConfig(config, ModConfigSync);

    // other configs
    RamConfig.BindConfig(config, ModConfigSync);
    PrefabRecipeConfig.BindConfig(config, ModConfigSync);
    VehicleGuiMenuConfig.BindConfig(config, ModConfigSync);
    PropulsionConfig.BindConfig(config, ModConfigSync);
    ModSupportConfig.BindConfig(config, ModConfigSync);
    CustomMeshConfig.BindConfig(config, ModConfigSync);
    WaterConfig.BindConfig(config, ModConfigSync);
    PhysicsConfig.BindConfig(config, ModConfigSync);
    MinimapConfig.BindConfig(config, ModConfigSync);
    HudConfig.BindConfig(config, ModConfigSync);
    CameraConfig.BindConfig(config, ModConfigSync);
    RenderingConfig.BindConfig(config, ModConfigSync);
    VehicleGlobalConfig.BindConfig(config, ModConfigSync);
    GuiConfig.BindConfig(config, ModConfigSync);
    PowerSystemConfig.BindConfig(config, ModConfigSync);
    RailConfig.BindConfig(config, ModConfigSync);
    FabricationConfig.BindConfig(config, ModConfigSync);
    LogisticsConfig.BindConfig(config, ModConfigSync);
    InputsConfig.BindConfig(config, ModConfigSync);

    // Sub-Mods
    Mod_PieceOverlapConfig.BindConfig(config, ModConfigSync);

    LoggerProvider.LogInfo("Plugin ValheimVehicles started on server.");

    HasCreatedConfig = true;
  }
}