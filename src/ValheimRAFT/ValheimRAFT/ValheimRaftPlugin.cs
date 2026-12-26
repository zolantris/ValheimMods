using System;
using BepInEx;
using BepInEx.Configuration;
using JetBrains.Annotations;
using Jotunn;
using Jotunn.Managers;
using Jotunn.Utils;
using ServerSync;
using UnityEngine;
using ValheimRAFT.Integrations;
using ValheimRAFT.Prefabs;
using ValheimRAFT.Services;
using ValheimVehicles;
using ValheimVehicles.Compat;
using ValheimVehicles.Constants;
using ValheimVehicles.Injections;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Providers;
using ValheimVehicles.SharedScripts;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.BepInExAutoDoc;
using Zolantris.ModUtils.Interfaces;

namespace ValheimRAFT;

/// <summary>
/// Lite water-vehicle plugin (<c>zolantris.ValheimRAFT</c>) depending on <c>zolantris.VehicleCore</c>
/// and <c>zolantris.VehicleTools</c>.
/// Owns sails, masts, rudders, anchors, boarding ramps, ship hulls, and custom sail textures.
/// </summary>
[BepInPlugin(ModGuid, ModName, BuildInfo.Version)]
[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]
[BepInDependency("zolantris.VehicleTools", "7.0.0")]
[BepInDependency(Jotunn.Main.ModGuid)]
[NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
public class ValheimRaftPlugin : BaseUnityPlugin
{
  public const string Author = "zolantris";
  public const string ModName = "ValheimRAFT";
  public const string ModGuid = $"{Author}.{ModName}";
  public const int RequiredVehicleCoreMajorVersion = 7;
  public static string Version => BuildInfo.Version;
  public static string HarmonyGuid => ModGuid;

  public const string ModDescription =
    "Valheim Mod for building on the sea, requires Jotunn and VehicleCore to be installed.";

  public const string CopyRight = "Copyright © 2023-2026, GNU-v3 licensed";

  public static ValheimRaftPlugin Instance { get; private set; } = null!;

  private static bool _isApplicationQuitting;

  public static ConfigSync ModConfigSync = new(ModName)
  {
    DisplayName = ModName,
    CurrentVersion = GetPluginVersion(),
    ModRequired = true,
    IsLocked = true
  };

  [UsedImplicitly]
  public static string GetPluginVersion() => Version;

  [UsedImplicitly]
  public static string GetPluginName() => ModName;

  public void Awake()
  {
    Instance = this;
    Application.quitting += OnApplicationQuitting;

    if (Logger != null)
    {
      LoggerProvider.Setup(Logger, typeof(ValheimRaftPlugin).Assembly);
    }

    if (!VehicleCoreApi.ValidateCompatibility(ModName, RequiredVehicleCoreMajorVersion, out _))
    {
      return;
    }
    ValheimRAFT_API.RegisterHost(Instance);

    var raftBundle = AssetBundleRegistry.TryLoadAndRegisterEmbeddedBundle(
      "valheim-vehicles-raft",
      typeof(ValheimRaftPlugin).Assembly);
    if (raftBundle != null)
    {
      LoadValheimVehicleAssets.Instance.InitModuleBundle("valheim-vehicles-raft", raftBundle);
    }

    RaftServiceRegistry.Register(RaftVehicleService.Instance);
    RaftTranslations.Initialize(LocalizationHelper.ResolveTranslationsDirectory(Info?.Location));
    VehicleMovementRegistry.Register(RaftMovementProvider.ModeId, () => new RaftMovementProvider());
    VehiclePieceModuleRegistry.Register(RaftPieceModule.Id, () => new RaftPieceModule());
    PrefabRegistryController.RegisterModule(RaftPrefabs.Instance);

    PrefabManager.OnVanillaPrefabsAvailable += () =>
    {
      if (ZNet.instance == null || ZNet.instance.IsLocalInstance() || ZNet.instance.IsClientInstance() ||
          ZNet.instance.IsDedicated() == false)
      {
        LoadCustomTextures();
      }
    };

    LoggerProvider.LogInfo($"Plugin {ModName} {Version} initialized (lite water package).");
  }

  private void Start()
  {
    GenerateAutoDocs();
  }

  private void OnDestroy()
  {
    Application.quitting -= OnApplicationQuitting;
    if (_isApplicationQuitting) return;

    RaftServiceRegistry.Unregister(RaftVehicleService.Instance);
    VehicleMovementRegistry.Unregister(RaftMovementProvider.ModeId);
    VehiclePieceModuleRegistry.Unregister(RaftPieceModule.Id);
    AssetBundleRegistry.UnregisterPrefabModule(RaftPrefabs.Instance.ModuleId);
  }

  private static void OnApplicationQuitting()
  {
    _isApplicationQuitting = true;
  }

  private void GenerateAutoDocs()
  {
    if (ModEnvironment.IsDebug && Info != null && Config != null)
    {
      new BepInExConfigAutoDoc().Generate(Info, Config, "ValheimRAFT");
    }
  }

  internal void LoadCustomTextures()
  {
    try
    {
      var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-raft");
      if (bundle == null) bundle = LoadValheimVehicleAssets._bundle;
      if (bundle != null && LoadValheimRaftAssets.sailTexture == null)
      {
        LoadValheimRaftAssets.Instance.Init(bundle);
      }

      var sails = CustomTextureGroup.GetOrCreate("Sails");
      sails.AddTexture("sail", LoadValheimRaftAssets.sailTexture, LoadValheimRaftAssets.sailTextureNormal);
      CustomTextureGroup.Load("Sails");
      foreach (var texture3 in sails.Textures)
      {
        texture3.Texture.wrapMode = TextureWrapMode.Clamp;
        if (texture3.Normal != null)
          texture3.Normal.wrapMode = TextureWrapMode.Clamp;
      }

      var patterns = CustomTextureGroup.GetOrCreate("Patterns");
      patterns.AddTexture("checker", LoadValheimRaftAssets.patternChecker);
      patterns.AddTexture("dot", LoadValheimRaftAssets.patternDot);
      patterns.AddTexture("dot2", LoadValheimRaftAssets.patternDot2);
      patterns.AddTexture("stripe", LoadValheimRaftAssets.patternStripe);
      CustomTextureGroup.Load("Patterns");
      foreach (var texture2 in patterns.Textures)
      {
        texture2.Texture.filterMode = FilterMode.Point;
        texture2.Texture.wrapMode = TextureWrapMode.Repeat;
        if (texture2.Normal != null)
          texture2.Normal.wrapMode = TextureWrapMode.Repeat;
      }

      var logos = CustomTextureGroup.GetOrCreate("Logos");
      logos.AddTexture("pirate_skull", LoadValheimRaftAssets.logoPirateSkull);
      logos.AddTexture("stag", LoadValheimRaftAssets.logoStag);
      CustomTextureGroup.Load("Logos");
      foreach (var texture in logos.Textures)
      {
        texture.Texture.wrapMode = TextureWrapMode.Clamp;
        if (texture.Normal != null) texture.Normal.wrapMode = TextureWrapMode.Clamp;
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Problem occurred when loading custom textures. \n{e}");
    }
  }
}
