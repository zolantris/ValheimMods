using System.Diagnostics.CodeAnalysis;
using BepInEx.Configuration;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.Shared;

namespace ValheimVehicles.BepInExConfig;

public enum RailPylonBeamDisplayMode
{
  ActivePowerDrainOnly,
  AlwaysShow,
  AlwaysHide
}

public class RailConfig : BepInExBaseConfig<RailConfig>
{
  public const string SectionKey = "RailSystem";

  // Network & Pylon Towers
  public static ConfigEntry<bool> EnableRailPrefabs = null!;
  public static ConfigEntry<int> MinPylonTowersPerLine = null!;
  public static ConfigEntry<float> MaxPoleSpacing = null!;
  public static ConfigEntry<float> VisualPoleRenderRadius = null!;
  public static ConfigEntry<bool> EnableGuideBeams = null!;
  public static ConfigEntry<RailPylonBeamDisplayMode> PylonBeamDisplayMode = null!;
  public static ConfigEntry<bool> PylonBeamUseRouteColors = null!;
  public static ConfigEntry<Color> PylonBeamPrimaryColor = null!;
  public static ConfigEntry<Color> PylonBeamSecondaryColor = null!;
  public static ConfigEntry<int> PylonBeamEffectCount = null!;
  public static ConfigEntry<bool> RequireEitrForRemotePylonTowers = null!;
  public static ConfigEntry<int> RemotePylonTowerEitrCost = null!;

  // Motion & Passing
  public static ConfigEntry<float> DefaultRailSpeed = null!;
  public static ConfigEntry<bool> EnableStraightLineFixedStepDebug = null!;
  public static ConfigEntry<float> StraightLineFixedStepDistance = null!;
  public static ConfigEntry<float> StationDwellSeconds = null!;
  public static ConfigEntry<float> PassingVerticalClearance = null!;
  public static ConfigEntry<float> PassingEncounterDistance = null!;
  public static ConfigEntry<float> YawTurnSpeed = null!;
  public static ConfigEntry<float> DefaultHeightOffset = null!;
  public static ConfigEntry<float> YawSmoothingSeconds = null!;
  public static ConfigEntry<RailVerticalAlignMode> VerticalAlignMode = null!;
  public static ConfigEntry<bool> DisableDamageCollidersByDefault = null!;
  public static ConfigEntry<float> MaxDockingDistance = null!;
  public static ConfigEntry<float> DockingApproachSpeed = null!;
  public static ConfigEntry<float> DockingYawTurnSpeed = null!;
  public static ConfigEntry<float> DefaultStationDockOffsetX = null!;
  public static ConfigEntry<float> DefaultStationDockOffsetY = null!;
  public static ConfigEntry<float> DefaultStationDockOffsetZ = null!;

  public static Vector3 GetDefaultStationDockOffset()
  {
    return new Vector3(
      DefaultStationDockOffsetX?.Value ?? 5.5f,
      DefaultStationDockOffsetY?.Value ?? 0f,
      DefaultStationDockOffsetZ?.Value ?? 0f);
  }

  // Power & Fuel
  public static ConfigEntry<bool> RequireFuel = null!;
  public static ConfigEntry<bool> RequireEitrForAutoTravel = null!;
  public static ConfigEntry<float> OnboardEitrCapacity = null!;
  public static ConfigEntry<float> LocalWoodCapacity = null!;
  public static ConfigEntry<float> StationChargeRatePerSecond = null!;
  public static ConfigEntry<float> EitrCostPerMeter = null!;
  public static ConfigEntry<float> WoodFuelPerMeter = null!;
  public static ConfigEntry<float> BaseWoodItemFuelValue = null!;

  // Map & Sync
  public static ConfigEntry<bool> ShowStationsOnMap = null!;
  public static ConfigEntry<bool> ShowRoutesOnMap = null!;
  public static ConfigEntry<bool> ShowRailCarsOnMap = null!;
  public static ConfigEntry<float> UnloadedZoneSyncIntervalSeconds = null!;

  // Scheduling
  public static ConfigEntry<bool> EnableRailScheduling = null!;
  public static ConfigEntry<float> ScheduleEvaluationIntervalSeconds = null!;
  public static ConfigEntry<float> DefaultScheduleMinDwellSeconds = null!;
  public static ConfigEntry<float> DefaultScheduleMaxDwellSeconds = null!;
  public static ConfigEntry<float> ScheduleDispatchCooldownSeconds = null!;

  // Self-Destruct
  public static ConfigEntry<int> RailSelfDestructMaxPiecesForPlayers = null!;

  public static RailScheduleConfig GetScheduleConfig()
  {
    return new RailScheduleConfig
    {
      EnableRailScheduling = EnableRailScheduling?.Value ?? true,
      ScheduleEvaluationIntervalSeconds = ScheduleEvaluationIntervalSeconds?.Value ?? 1.0f,
      DefaultMinDwellSeconds = DefaultScheduleMinDwellSeconds?.Value ?? 10f,
      DefaultMaxDwellSeconds = DefaultScheduleMaxDwellSeconds?.Value ?? 120f,
      DispatchCooldownSeconds = ScheduleDispatchCooldownSeconds?.Value ?? 5f
    };
  }

  public static RailFuelConfig GetFuelConfig()
  {
    return new RailFuelConfig
    {
      RequireFuel = RequireFuel?.Value ?? true,
      RequireEitrForAutoTravel = RequireEitrForAutoTravel?.Value ?? true,
      WoodFuelPerMeter = WoodFuelPerMeter?.Value ?? 0.05f,
      EitrCostPerMeter = EitrCostPerMeter?.Value ?? 0.1f,
      StationChargeRatePerSecond = StationChargeRatePerSecond?.Value ?? RailFuelConfig.DefaultStationChargeRatePerSecond,
      BaseWoodItemFuelValue = BaseWoodItemFuelValue?.Value ?? 10f
    };
  }

  public override void OnBindConfig(ConfigFile config)
  {
    EnableRailPrefabs = config.BindUnique(
      SectionKey,
      "EnableRailPrefabs",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Enable or disable all Eitr Rail Network buildable recipes (Rail Station, Rail Pylon Tower, Rail Controller, Rail Platform). When false, players cannot place rail prefabs.",
        true,
        false));
    EnableRailPrefabs.SettingChanged += (_, _) => RailPrefabs.OnEnabledChange();

    MinPylonTowersPerLine = config.BindUnique(
      SectionKey,
      "MinPylonTowersPerLine",
      2,
      ConfigHelpers.CreateConfigDescription(
        "Minimum number of Rail Pylon Towers required to connect two Rail Stations.",
        true,
        false,
        new AcceptableValueRange<int>(0, 20)));

    RailSelfDestructMaxPiecesForPlayers = config.BindUnique(
      SectionKey,
      "RailSelfDestructMaxPiecesForPlayers",
      5,
      ConfigHelpers.CreateConfigDescription(
        "Maximum number of pieces on a Rail Vehicle that any non-admin player is allowed to self-destruct from the Vehicle Menu. Above this threshold, self-destruct is admin-only.",
        true,
        false,
        new AcceptableValueRange<int>(0, 1000)));

    MaxPoleSpacing = config.BindUnique(
      SectionKey,
      "MaxPoleSpacing",
      100f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum distance (meters) allowed between consecutive stations and pylon towers on a rail line.",
        true,
        false,
        new AcceptableValueRange<float>(10f, 1000f)));

    VisualPoleRenderRadius = config.BindUnique(
      SectionKey,
      "VisualPoleRenderRadius",
      120f,
      ConfigHelpers.CreateConfigDescription(
        "Radius (meters) around players and active rail cars in which temporary visual pylon towers are spawned.",
        false,
        false,
        new AcceptableValueRange<float>(20f, 400f)));

    EnableGuideBeams = config.BindUnique(
      SectionKey,
      "EnableGuideBeams",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Render glowing Eitr guide beams between spawned temporary pylon towers.",
        false,
        false));

    PylonBeamDisplayMode = config.BindUnique(
      SectionKey,
      "PylonBeamDisplayMode",
      RailPylonBeamDisplayMode.ActivePowerDrainOnly,
      ConfigHelpers.CreateConfigDescription(
        "Controls when Rail Pylon Tower lightning beams are rendered: ActivePowerDrainOnly (only while a vehicle is actively moving/draining power), AlwaysShow (debug override), or AlwaysHide.",
        false,
        false));

    PylonBeamUseRouteColors = config.BindUnique(
      SectionKey,
      "PylonBeamUseRouteColors",
      false,
      ConfigHelpers.CreateConfigDescription(
        "When false (default), all rail routes render their pylon beams using the standard PylonBeamPrimaryColor + PylonBeamSecondaryColor (blue + green). When true, each route tints its primary pylon beam using its map route color.",
        false,
        false));

    PylonBeamPrimaryColor = config.BindUnique(
      SectionKey,
      "PylonBeamPrimaryColor",
      RailPylonBeamMath.DefaultPrimaryBeamColor,
      ConfigHelpers.CreateConfigDescription(
        "Primary Rail Pylon lightning beam color used across all routes by default (standard blue).",
        false,
        false));

    PylonBeamSecondaryColor = config.BindUnique(
      SectionKey,
      "PylonBeamSecondaryColor",
      RailPylonBeamMath.DefaultSecondaryBeamColor,
      ConfigHelpers.CreateConfigDescription(
        "Secondary Rail Pylon eitr beam color used across all routes by default (standard green).",
        false,
        false));

    PylonBeamEffectCount = config.BindUnique(
      SectionKey,
      "PylonBeamEffectCount",
      RailPylonBeamMath.MaxBeamEffectCount,
      ConfigHelpers.CreateConfigDescription(
        "Number of lightning beam effect layers rendered per pylon side: 0 = disabled, 1 = primary beam only, 2 = primary + secondary eitr beams (default).",
        false,
        false,
        new AcceptableValueRange<int>(0, RailPylonBeamMath.MaxBeamEffectCount)));

    RequireEitrForRemotePylonTowers = config.BindUnique(
      SectionKey,
      "RequireEitrForRemotePylonTowers",
      true,
      ConfigHelpers.CreateConfigDescription(
        "When true (default), auto-building pylon towers remotely from the Rail Station GUI requires Eitr in addition to normal pole build materials.",
        true,
        false));

    RemotePylonTowerEitrCost = config.BindUnique(
      SectionKey,
      "RemotePylonTowerEitrCost",
      1,
      ConfigHelpers.CreateConfigDescription(
        "Refined Eitr items required per pylon tower when auto-building a rail line remotely (when RequireEitrForRemotePylonTowers is enabled).",
        true,
        false,
        new AcceptableValueRange<int>(0, 20)));

    DefaultRailSpeed = config.BindUnique(
      SectionKey,
      "DefaultRailSpeed",
      12f,
      ConfigHelpers.CreateConfigDescription(
        "Default travel speed (m/s) for rail cars along guideways.",
        true,
        false,
        new AcceptableValueRange<float>(1f, 60f)));

    EnableStraightLineFixedStepDebug = config.BindUnique(
      SectionKey,
      "EnableStraightLineFixedStepDebug",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Temporary rail jitter diagnostic: move between station positions on a straight line using one fixed distance per FixedUpdate, ignoring pylons, terrain incline, and rotation while Moving.",
        true,
        false));

    StraightLineFixedStepDistance = config.BindUnique(
      SectionKey,
      "StraightLineFixedStepDistance",
      0.24f,
      ConfigHelpers.CreateConfigDescription(
        "Meters applied during each FixedUpdate while the straight-line rail diagnostic is enabled. At Unity's 50 Hz physics rate, 0.24 equals 12 m/s.",
        true,
        false,
        new AcceptableValueRange<float>(0.001f, 10f)));

    StationDwellSeconds = config.BindUnique(
      SectionKey,
      "StationDwellSeconds",
      5f,
      ConfigHelpers.CreateConfigDescription(
        "Seconds a rail car pauses at intermediate stations during a multi-hop itinerary.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 60f)));

    PassingVerticalClearance = config.BindUnique(
      SectionKey,
      "PassingVerticalClearance",
      6f,
      ConfigHelpers.CreateConfigDescription(
        "Extra vertical clearance (meters) added above the tallest rail car when two oncoming rail cars pass on the same line.",
        true,
        false,
        new AcceptableValueRange<float>(1f, 30f)));

    PassingEncounterDistance = config.BindUnique(
      SectionKey,
      "PassingEncounterDistance",
      40f,
      ConfigHelpers.CreateConfigDescription(
        "Distance (meters) at which oncoming rail cars begin smoothly elevating to pass each other.",
        true,
        false,
        new AcceptableValueRange<float>(10f, 150f)));

    YawTurnSpeed = config.BindUnique(
      SectionKey,
      "YawTurnSpeed",
      90f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum horizontal yaw turn rate (degrees/second) for rail cars following curves.",
        false,
        false,
        new AcceptableValueRange<float>(15f, 360f)));

    DefaultHeightOffset = config.BindUnique(
      SectionKey,
      "DefaultHeightOffset",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Default vertical height offset (meters) applied to newly created rail vehicles.",
        true,
        false,
        new AcceptableValueRange<float>(-10f, 50f)));

    YawSmoothingSeconds = config.BindUnique(
      SectionKey,
      "YawSmoothingSeconds",
      0.5f,
      ConfigHelpers.CreateConfigDescription(
        "Smoothing time (seconds) for rail car turning between pylon towers. Higher is smoother/slower; 0 disables smoothing.",
        false,
        false,
        new AcceptableValueRange<float>(0f, 5f)));

    VerticalAlignMode = config.BindUnique(
      SectionKey,
      "VerticalAlignMode",
      RailVerticalAlignMode.Bottom,
      ConfigHelpers.CreateConfigDescription(
        "Which part of the rail car aligns with the pylon tower line: Bottom, Center, or Top.",
        true,
        false));

    DisableDamageCollidersByDefault = config.BindUnique(
      SectionKey,
      "DisableDamageCollidersByDefault",
      true,
      ConfigHelpers.CreateConfigDescription(
        "When true, newly created rail vehicles disable ram/damage colliders by default so they pass cleanly without damaging structures or terrain objects.",
        true,
        false));

    MaxDockingDistance = config.BindUnique(
      SectionKey,
      "MaxDockingDistance",
      50f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum distance (meters) from a Rail Station at which a Rail Platform can dock/link to it.",
        true,
        false,
        new AcceptableValueRange<float>(10f, 200f)));

    DockingApproachSpeed = config.BindUnique(
      SectionKey,
      "DockingApproachSpeed",
      6f,
      ConfigHelpers.CreateConfigDescription(
        "Speed (m/s) at which a rail vehicle smoothly glides into a station dock or adjusts height so riders are never flung.",
        true,
        false,
        new AcceptableValueRange<float>(1f, 20f)));

    DockingYawTurnSpeed = config.BindUnique(
      SectionKey,
      "DockingYawTurnSpeed",
      RailCarMovementDriverCore.DefaultDockingYawTurnSpeed,
      ConfigHelpers.CreateConfigDescription(
        "Maximum gentle yaw/pitch rotation rate (degrees/second) while a rail vehicle is in the Docking state aligning with a station dock.",
        true,
        false,
        new AcceptableValueRange<float>(5f, 90f)));

    DefaultStationDockOffsetX = config.BindUnique(
      SectionKey,
      "DefaultStationDockOffsetX",
      5.5f,
      ConfigHelpers.CreateConfigDescription(
        "Default local X dock offset (meters) alongside a Rail Station where a rail vehicle's midpoint aligns for boarding without overlapping the station.",
        true,
        false,
        new AcceptableValueRange<float>(-30f, 30f)));

    DefaultStationDockOffsetY = config.BindUnique(
      SectionKey,
      "DefaultStationDockOffsetY",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Default local Y dock height offset (meters) at a Rail Station.",
        true,
        false,
        new AcceptableValueRange<float>(-10f, 30f)));

    DefaultStationDockOffsetZ = config.BindUnique(
      SectionKey,
      "DefaultStationDockOffsetZ",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Default local Z dock offset (meters) along a Rail Station.",
        true,
        false,
        new AcceptableValueRange<float>(-30f, 30f)));

    RequireFuel = config.BindUnique(
      SectionKey,
      "RequireFuel",
      true,
      ConfigHelpers.CreateConfigDescription(
        "When false, rail cars travel freely without consuming wood or Eitr.",
        true,
        false));

    RequireEitrForAutoTravel = config.BindUnique(
      SectionKey,
      "RequireEitrForAutoTravel",
      true,
      ConfigHelpers.CreateConfigDescription(
        "When true, automated / remote-dispatched rail travel requires onboard Eitr charged at powered stations. Disable to allow wood-only automated travel.",
        true,
        false));

    OnboardEitrCapacity = config.BindUnique(
      SectionKey,
      "OnboardEitrCapacity",
      RailCarState.DefaultOnboardEitrCapacity,
      ConfigHelpers.CreateConfigDescription(
        "Maximum built-in Eitr energy stored in a rail car's onboard capacitor (add onboard Eitr Storage pieces for extra capacity).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 10000f)));

    LocalWoodCapacity = config.BindUnique(
      SectionKey,
      "LocalWoodCapacity",
      200f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum local wood fuel capacity in a Rail Controller firebox.",
        true,
        false,
        new AcceptableValueRange<float>(20f, 5000f)));

    StationChargeRatePerSecond = config.BindUnique(
      SectionKey,
      "StationChargeRatePerSecond",
      RailFuelConfig.DefaultStationChargeRatePerSecond,
      ConfigHelpers.CreateConfigDescription(
        "Rate (Eitr/sec) at which a powered Rail Station charges a docked rail car's onboard Eitr capacitor.",
        true,
        false,
        new AcceptableValueRange<float>(0.5f, 500f)));

    EitrCostPerMeter = config.BindUnique(
      SectionKey,
      "EitrCostPerMeter",
      0.1f,
      ConfigHelpers.CreateConfigDescription(
        "Eitr energy consumed per meter of automated rail travel.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 10f)));

    WoodFuelPerMeter = config.BindUnique(
      SectionKey,
      "WoodFuelPerMeter",
      0.05f,
      ConfigHelpers.CreateConfigDescription(
        "Local wood fuel consumed per meter of manual/local rail travel.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 10f)));

    BaseWoodItemFuelValue = config.BindUnique(
      SectionKey,
      "BaseWoodItemFuelValue",
      10f,
      ConfigHelpers.CreateConfigDescription(
        "Base fuel value of 1 standard Wood item in a Rail Controller firebox (higher-tier woods and coal apply multipliers).",
        true,
        false,
        new AcceptableValueRange<float>(1f, 200f)));

    ShowStationsOnMap = config.BindUnique(
      SectionKey,
      "ShowStationsOnMap",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Display Vehicle Station pins on the world map.",
        false,
        false));

    ShowRoutesOnMap = config.BindUnique(
      SectionKey,
      "ShowRoutesOnMap",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Display rail pylon tower and color-coded route pins on the world map.",
        false,
        false));

    ShowRailCarsOnMap = config.BindUnique(
      SectionKey,
      "ShowRailCarsOnMap",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Display live rail car pins on the world map.",
        false,
        false));

    UnloadedZoneSyncIntervalSeconds = config.BindUnique(
      SectionKey,
      "UnloadedZoneSyncIntervalSeconds",
      4f,
      ConfigHelpers.CreateConfigDescription(
        "Interval (seconds) at which the server updates rail car ZDO positions while traveling through unloaded zones.",
        true,
        false,
        new AcceptableValueRange<float>(1f, 30f)));

    EnableRailScheduling = config.BindUnique(
      SectionKey,
      "EnableRailScheduling",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Enable automated time-based and logistics-based scheduling for Rail Platforms.",
        true,
        false));

    ScheduleEvaluationIntervalSeconds = config.BindUnique(
      SectionKey,
      "ScheduleEvaluationIntervalSeconds",
      1.0f,
      ConfigHelpers.CreateConfigDescription(
        "Interval (seconds) between server-side schedule condition evaluations.",
        true,
        false,
        new AcceptableValueRange<float>(0.25f, 30f)));

    DefaultScheduleMinDwellSeconds = config.BindUnique(
      SectionKey,
      "DefaultScheduleMinDwellSeconds",
      10f,
      ConfigHelpers.CreateConfigDescription(
        "Default minimum dwell time (seconds) a scheduled rail platform stays docked before departing.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 600f)));

    DefaultScheduleMaxDwellSeconds = config.BindUnique(
      SectionKey,
      "DefaultScheduleMaxDwellSeconds",
      120f,
      ConfigHelpers.CreateConfigDescription(
        "Default maximum dwell timeout (seconds) before a scheduled rail platform departs (0 = no timeout).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 3600f)));

    ScheduleDispatchCooldownSeconds = config.BindUnique(
      SectionKey,
      "ScheduleDispatchCooldownSeconds",
      5f,
      ConfigHelpers.CreateConfigDescription(
        "Minimum cooldown (seconds) between automated schedule dispatch attempts for a rail platform.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 120f)));
  }
}
