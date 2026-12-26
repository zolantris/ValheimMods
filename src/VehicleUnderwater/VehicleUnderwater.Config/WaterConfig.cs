using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Components;
using Zolantris.ModUtils;

namespace ValheimVehicles.BepInExConfig;

public class WaterConfig : BepInExBaseConfig<WaterConfig>
{
  public enum UnderwaterAccessModeType
  {
    Disabled,
    Everywhere, // would require nothing, but you could die when falling.
    OnboardOnly, // everything on or near the vehicle is considered
    DEBUG_WaterZoneOnly, // everything inside a waterzone is considered. Does not require a vehicle. Not ready
    OnboardOrWaterMask // onboard a vehicle OR inside a player-made water mask zone
  }

  public enum WaterMeshFlipModeType
  {
    Disabled,
    Everywhere,
    ExcludeOnboard
  }

  /// <summary>
  /// Debug
  /// </summary>
  public static ConfigEntry<PrimitiveType>
    DEBUG_WaterDisplacementMeshPrimitive { get; private set; } = null!;

  public static ConfigEntry<WaterMeshFlipModeType>
    FlipWatermeshMode { get; private set; } = null!;

  public static ConfigEntry<bool>
    HasUnderwaterHullBubbleEffect { get; private set; } = null!;

  public static ConfigEntry<bool>
    UnderwaterShellEnabled { get; private set; } = null!;

  public static ConfigEntry<bool>
    UnderwaterCameraEffectEnabled { get; private set; } = null!;

  public static ConfigEntry<float>
    UnderwaterShellPadding { get; private set; } = null!;

  public static ConfigEntry<float>
    UnderwaterShellDensity { get; private set; } = null!;

  public static ConfigEntry<float>
    UnderwaterShellDeepStartDistance { get; private set; } = null!;

  public static ConfigEntry<float>
    UnderwaterShellDistortion { get; private set; } = null!;

  public static ConfigEntry<float>
    UnderwaterShellBlur { get; private set; } = null!;

  public static ConfigEntry<bool>
    UnderwaterShellMotionEnabled { get; private set; } = null!;

  public static ConfigEntry<float>
    UnderwaterShellMotionSpeed { get; private set; } = null!;

  public static ConfigEntry<int>
    UnderwaterShellRenderQueue { get; private set; } = null!;

  public static ConfigEntry<int>
    WaterMaskRenderQueue { get; private set; } = null!;

  public static ConfigEntry<int>
    WaterMaskOverlayRenderQueue { get; private set; } = null!;

  public static ConfigEntry<float>
    UnderwaterShellBottomOffset { get; private set; } = null!;

  public static ConfigEntry<Color>
    UnderwaterShellShallowColor { get; private set; } = null!;

  public static ConfigEntry<Color>
    UnderwaterShellDeepColor { get; private set; } = null!;

  public static ConfigEntry<Color>
    UnderwaterShellFresnelColor { get; private set; } = null!;

  public static ConfigEntry<Color>
    UnderwaterBubbleEffectColor { get; private set; } = null!;

  public static ConfigEntry<float>
    DEBUG_LiquidDepthOverride { get; private set; } = null!;

  public static ConfigEntry<float>
    DEBUG_WaterDepthOverride { get; private set; } = null!;

  public static ConfigEntry<float>
    DEBUG_LiquidCacheDepthOverride { get; private set; } = null!;

  public static ConfigEntry<float>
    DEBUG_SwimDepthOverride { get; private set; } = null!;

  public static ConfigEntry<bool>
    DEBUG_HasDepthOverrides { get; private set; } = null!;

  /// <summary>
  /// Modes
  /// </summary>
  public static ConfigEntry<UnderwaterAccessModeType> UnderwaterAccessMode =
    null!;


  /// <summary>
  /// Waves
  /// </summary>
  public static ConfigEntry<float> DEBUG_WaveSizeMultiplier =
    null!;

  /// <summary>
  /// Entities
  /// </summary>
  public static ConfigEntry<string> AllowedCharacterList = null!;

  public static ConfigEntry<bool> AllowTamedCharactersUnderwater = null!;
  public static ConfigEntry<bool> AllowMonsterCharactersUnderwater = null!;


  public static ConfigEntry<bool> UnderwaterFogEnabled =
    null!;

  public static ConfigEntry<Color> UnderWaterFogColor =
    null!;

  public static ConfigEntry<float> UnderWaterFogIntensity =
    null!;

  public static ConfigEntry<bool> WaterBallastEnabled =
    null!;

  public static ConfigEntry<bool>
    EXPERIMENTAL_AboveSurfaceBallastUsesShipMass = null!;

  public static ConfigEntry<float>
    AboveSurfaceBallastMaxShipSizeAboveWater = null!;

  /// <summary>
  /// Other vars
  /// </summary>
  private const string SectionKey = "Underwater";

  private const string SectionKeyDebug = $"{SectionKey}: Debug";

  private static ConfigFile Config { get; set; } = null!;

  public static List<string> AllowList = new();

  private static void OnAllowListUpdate()
  {
    AllowList.Clear();
    var listItems = AllowedCharacterList.Value.Split(',');
    foreach (var listItem in listItems)
    {
      if (listItem == "") continue;
      AllowList.Add(listItem);
    }

    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateAllowList(AllowList);
  }

  private static void OnCharacterWaterModeUpdate()
  {
    foreach (var sCharacter in Character.s_characters) sCharacter.InvalidateCachedLiquidDepth();

    if (UnderwaterAccessMode.Value == UnderwaterAccessModeType.Disabled) GameCamera.instance.m_minWaterDistance = 0.3f;
  }

  public static bool IsDisabled => UnderwaterAccessMode.Value ==
                                   UnderwaterAccessModeType.Disabled;

  public static void InitDebugConfig(ConfigFile config)
  {
    DEBUG_WaterDisplacementMeshPrimitive = config.BindUnique(SectionKeyDebug,
      "DEBUG_WaterDisplacementMeshPrimitive",
      PrimitiveType.Cube,
      ConfigHelpers.CreateConfigDescription(
        "Lets you choose from the water displacement mesh primitives. These will be stored as ZDOs. Not super user friendly yet...",
        true, true));

    var depthRanges = new AcceptableValueRange<float>(0f, 50f);

    DEBUG_HasDepthOverrides = config.BindUnique(SectionKeyDebug,
      "DEBUG_HasDepthOverrides",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Enables depth overrides",
        true, true));
    DEBUG_WaterDepthOverride = config.BindUnique(SectionKeyDebug,
      "DEBUG_WaterDepthOverride",
      30f,
      ConfigHelpers.CreateConfigDescription(
        "Force Overrides the WATER depth for character on boats. Useful for testing how a player can swim to the lowest depth (liquid depth).",
        true, true, depthRanges));

    DEBUG_LiquidCacheDepthOverride = config.BindUnique(SectionKeyDebug,
      "DEBUG_LiquidCacheDepthOverride",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Force Overrides the liquid CACHED depth for character on boats.",
        true, true, depthRanges));

    DEBUG_LiquidDepthOverride = config.BindUnique(SectionKeyDebug,
      "DEBUG_LiquidDepthOverride",
      15f,
      ConfigHelpers.CreateConfigDescription(
        "Force Overrides the LIQUID depth for character on boats.",
        true, true, depthRanges));

    DEBUG_SwimDepthOverride = config.BindUnique(SectionKeyDebug,
      "DEBUG_SwimDepthOverride",
      15f,
      ConfigHelpers.CreateConfigDescription(
        "Force Overrides the Swim depth for character on boats. Values above the swim depth force the player into a swim animation.",
        true, true, depthRanges));

    DEBUG_WaveSizeMultiplier = config.BindUnique(
      SectionKey,
      "DEBUG_WaveSizeMultiplier",
      1f,
      ConfigHelpers.CreateConfigDescription(
        "Make the big waves applies to DEBUG builds only. This is a direct multiplier to height might not work as expected. Debug value for fun",
        false, false, new AcceptableValueRange<float>(0, 5f)));
  }

  private const string aboveSurfaceConfigKey =
    "EXPERIMENTAL_AboveSurfaceBallastUsesShipMass";

  public override void OnBindConfig(ConfigFile config)
  {
    Config = config;

    InitDebugConfig(Config);

    WaterBallastEnabled = config.BindUnique(
      SectionKey,
      "WaterBallastEnabled",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Similar to flight mechanics but at sea. Defaults with Space/Jump to increase height and Sneak/Shift to decrease height uses the same flight comamnds.",
        true, true));

    AboveSurfaceBallastMaxShipSizeAboveWater = config.BindUnique(
      SectionKey,
      "AboveSurfaceBallastMaxShipSizeAboveWater",
      0.5f,
      ConfigHelpers.CreateConfigDescription(
        $"A fixed value to set for all vehicles. Will not be applied if config <{aboveSurfaceConfigKey}> is enabled and the ship weight is more than this value. Set it to 100% to always allow the full height of the ship above the surface.",
        true, true, new AcceptableValueRange<float>(0f, 1f)));

    EXPERIMENTAL_AboveSurfaceBallastUsesShipMass = config.BindUnique(
      SectionKey,
      "EXPERIMENTAL_AboveSurfaceBallastUsesShipMass",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Ships with high mass to volume will not be able to ballast well above the surface. This adds a ship mass to onboard volume calculation. The calculation is experimental so it might be inaccurate. For now mass to volume includes the length width heigth in a box around the ship. It's unrealistic as of 2.4.0 as this includes emptyspace above water. Eventually this will be calculated via displacement (empty volume with wall all around it) calculation.",
        true, true));


    AllowMonsterCharactersUnderwater = config.BindUnique(
      SectionKey,
      "AllowMonsterCharactersUnderwater",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Allows Monster characters (untamed, and enemies too) onto the ship and underwater. This means they can go underwater similar to player.",
        true, true));

    AllowedCharacterList = config.BindUnique(
      SectionKey,
      "AllowedCharacterList",
      "",
      ConfigHelpers.CreateConfigDescription(
        "List separated by comma for entities that are allowed on the ship. For simplicity consider enabling monsters and tame creatures.",
        true, true));

    AllowTamedCharactersUnderwater = config.BindUnique(
      SectionKey,
      "AllowTamedCharactersUnderwater",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Lets tamed animals underwater too. Could break or kill them depending on config.",
        true, true));

    FlipWatermeshMode = config.BindUnique(
      SectionKey,
      "FlipWatermeshMode",
      WaterMeshFlipModeType.Disabled,
      ConfigHelpers.CreateConfigDescription(
        "Flips the water mesh underwater. This can cause some jitters. Turn it on at your own risk. It's improve immersion. Recommended to keep off if you dislike seeing a bit of tearing in the water meshes. Flipping camera above to below surface should fix things.",
        true, true));

    UnderwaterFogEnabled = config.BindUnique(
      SectionKey,
      "UnderwaterFogEnabled",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Adds fog to make underwater appear more realistic. This should be disabled if using Vikings do swim as this mod section is not compatible yet.",
        true));
    UnderWaterFogColor = config.BindUnique(
      SectionKey,
      "UnderwaterFogColor",
      new Color(0.10f, 0.23f, 0.07f, 1.00f),
      ConfigHelpers.CreateConfigDescription(
        "Adds fog to make underwater appear more realistic. This should be disabled if using Vikings do swim as this mod section is not compatible yet.",
        true));

    UnderWaterFogIntensity = config.BindUnique(
      SectionKey,
      "UnderwaterFogIntensity",
      0.03f,
      ConfigHelpers.CreateConfigDescription(
        "Adds fog to make underwater appear more realistic. This should be disabled if using Vikings do swim as this mod section is not compatible yet.",
        true));

    UnderwaterAccessMode = config.BindUnique(
      SectionKey,
      "UnderwaterAccessMode_V6",
      UnderwaterAccessModeType.OnboardOrWaterMask,
      ConfigHelpers.CreateConfigDescription(
        "Allows for walking underwater: OnboardOrWaterMask, Everywhere, OnboardOnly, or Disabled. Disabled removes all underwater logic",
        true, true));

    HasUnderwaterHullBubbleEffect = config.BindUnique(
      SectionKey,
      "HasUnderwaterHullBubbleEffect",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Adds an underwater bubble conforming around the vehicle hull. Allowing for a underwater like distortion effect without needing to use fog.",
        true, true));

    UnderwaterShellEnabled = config.BindUnique(
      SectionKey,
      "UnderwaterShellEnabled",
      true,
      ConfigHelpers.CreateConfigDescription(
        "For fully submerged water masks, replaces the stencil water mask with an inverted padded underwater shell so Valheim's surface water remains visible above while deep ocean tint hides the skybox horizontally.",
        false));

    UnderwaterCameraEffectEnabled = config.BindUnique(
      SectionKey,
      "UnderwaterCameraEffectEnabled",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Per-player toggle for the full-screen underwater camera post-process when the camera is submerged outside dry WaterZones. Disable this if using another underwater camera/fog mod (such as Vikings Do Swim).",
        false));

    UnderwaterShellPadding = config.BindUnique(
      SectionKey,
      "UnderwaterShellPadding",
      0.5f,
      ConfigHelpers.CreateConfigDescription(
        "Outward padding (in meters) around a submerged water mask for the inverted underwater shell.",
        false, false, new AcceptableValueRange<float>(0.05f, 3f)));

    UnderwaterShellDensity = config.BindUnique(
      SectionKey,
      "UnderwaterShellDensity",
      0.065f,
      ConfigHelpers.CreateConfigDescription(
        "Depth absorption density for the inverted underwater shell shader. Higher values make distant underwater scenery fade to deep ocean color faster.",
        false, false, new AcceptableValueRange<float>(0.005f, 0.5f)));

    UnderwaterShellDeepStartDistance = config.BindUnique(
      SectionKey,
      "UnderwaterShellDeepStartDistance",
      18f,
      ConfigHelpers.CreateConfigDescription(
        "Per-player distance (in meters) before the underwater shell begins fading into deep water color. Increase for clearer shallow Valheim waters, or set to 150 to mostly disable deep darkening.",
        false, false, new AcceptableValueRange<float>(0f, 150f)));

    UnderwaterShellDistortion = config.BindUnique(
      SectionKey,
      "UnderwaterShellDistortion",
      0.001f,
      ConfigHelpers.CreateConfigDescription(
        "Per-player water refraction distortion strength for the underwater shell. Set to 0 to disable distortion.",
        false, false, new AcceptableValueRange<float>(0f, 0.015f)));

    UnderwaterShellBlur = config.BindUnique(
      SectionKey,
      "UnderwaterShellBlur",
      1.5f,
      ConfigHelpers.CreateConfigDescription(
        "Per-player distance-based underwater blur strength (objects get blurrier further away through water). Set to 0 to disable blur.",
        false, false, new AcceptableValueRange<float>(0f, 4f)));

    UnderwaterShellMotionEnabled = config.BindUnique(
      SectionKey,
      "UnderwaterShellMotionEnabled",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Per-player toggle for animated water currents, ripples, and caustics on the underwater shell. Disable to skip wave calculations for maximum performance.",
        false));

    UnderwaterShellMotionSpeed = config.BindUnique(
      SectionKey,
      "UnderwaterShellMotionSpeed",
      0.374f,
      ConfigHelpers.CreateConfigDescription(
        "Per-player animation speed for underwater shell currents and ripples.",
        false, false, new AcceptableValueRange<float>(0f, 3f)));

    UnderwaterShellRenderQueue = config.BindUnique(
      SectionKey,
      "UnderwaterShellRenderQueue",
      3001,
      ConfigHelpers.CreateConfigDescription(
        "Per-player render queue for the underwater shell material (must be > 2500 for transparency/GrabPass; 2899=Just Before Valheim Water, 2900=Valheim Water, 3001=After Water and skybox which allows for hiding wear watermeshes clip at distance).",
        false, false, new AcceptableValueRange<int>(2501, 3500)));

    WaterMaskRenderQueue = config.BindUnique(
      SectionKey,
      "WaterMaskRenderQueue",
      2899,
      ConfigHelpers.CreateConfigDescription(
        "Per-player render queue for the WaterMask depth-mask material (Valheim's WaterVolume renders at 2900; 2899 hides the water surface right before it draws).",
        false, false, new AcceptableValueRange<int>(2500, 3100)));

    WaterMaskOverlayRenderQueue = config.BindUnique(
      SectionKey,
      "WaterMaskOverlayRenderQueue",
      2898,
      ConfigHelpers.CreateConfigDescription(
        "Per-player render queue for Water Mask Cube placement previews and edit overlays (default 2898 renders before WaterMask 2899 and Valheim Water 2900 to avoid watermesh transparency clipping).",
        false, false, new AcceptableValueRange<int>(2500, 3200)));

    UnderwaterShellBottomOffset = config.BindUnique(
      SectionKey,
      "UnderwaterShellBottomOffset",
      0.25f,
      ConfigHelpers.CreateConfigDescription(
        "Extra downward offset (in meters) applied to the underwater shell bottom so terrain naturally masks the shell via ZTest LEqual when touching the ocean floor, while still rendering the shell when floating.",
        false, false, new AcceptableValueRange<float>(0f, 1f)));

    UnderwaterShellShallowColor = config.BindUnique(
      SectionKey,
      "UnderwaterShellShallowColor",
      new Color(0.078f, 0.322f, 0.420f, 0.075f),
      ConfigHelpers.CreateConfigDescription(
        "Per-player shallow water tint for the underwater shell.",
        false));

    UnderwaterShellDeepColor = config.BindUnique(
      SectionKey,
      "UnderwaterShellDeepColor",
      new Color(0.045f, 0.220f, 0.310f, 0.96f),
      ConfigHelpers.CreateConfigDescription(
        "Per-player deep water color for distant underwater scenery and skybox occlusion.",
        false));

    UnderwaterShellFresnelColor = config.BindUnique(
      SectionKey,
      "UnderwaterShellFresnelColor",
      new Color(0.22f, 0.55f, 0.68f, 0.35f),
      ConfigHelpers.CreateConfigDescription(
        "Per-player Fresnel edge and ripple highlight tint for the underwater shell.",
        false));

    UnderwaterBubbleEffectColor = config.BindUnique(
      SectionKey,
      "UnderwaterBubbleEffectColor",
      new Color(0f, 0.4f, 0.4f, 0.8f),
      ConfigHelpers.CreateConfigDescription(
        "Set the underwater bubble color",
        true));

    UnderwaterBubbleEffectColor.SettingChanged += (sender, args) =>
      ConvexHullComponent.UpdatePropertiesForAllComponents();

    AllowedCharacterList.SettingChanged +=
      (sender, args) => OnAllowListUpdate();
    UnderwaterAccessMode.SettingChanged +=
      (sender, args) => OnCharacterWaterModeUpdate();
    OnAllowListUpdate();
  }
}