using BepInEx.Configuration;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.ModUtils;

namespace ValheimVehicles.BepInExConfig;

public class LogisticsConfig : BepInExBaseConfig<LogisticsConfig>
{
  public const string SectionKey = "LogisticsSystem";

  // Core & Performance
  public static ConfigEntry<bool> EnableLogisticsSystem = null!;
  public static ConfigEntry<bool> EnableLogisticsPrefabs = null!;
  public static ConfigEntry<float> ServerTickIntervalSeconds = null!;
  public static ConfigEntry<int> MaxCratesPerTick = null!;
  public static ConfigEntry<int> MaxTransfersPerTick = null!;
  public static ConfigEntry<int> LoopChurnThreshold = null!;
  public static ConfigEntry<float> LoopChurnWindowSeconds = null!;

  // Eitr Power Cost
  public static ConfigEntry<bool> RequireEitrPower = null!;
  public static ConfigEntry<float> EitrCostPerTransfer = null!;
  public static ConfigEntry<float> CollectorEitrCostPerStack = null!;
  public static ConfigEntry<float> CollectorEitrCostPerMeter = null!;
  public static ConfigEntry<float> CollectorBasePullDurationSeconds = null!;
  public static ConfigEntry<float> CollectorPullDurationPerMeterSeconds = null!;
  public static ConfigEntry<bool> RequireBothCratesPowered = null!;

  // Transfer Rate, Dwell & Sync Mode Defaults
  public static ConfigEntry<float> DefaultTransferIntervalSeconds = null!;
  public static ConfigEntry<int> DefaultStacksPerTransfer = null!;
  public static ConfigEntry<float> DefaultProximityDwellSeconds = null!;
  public static ConfigEntry<bool> SkipDwellWhenDocked = null!;
  public static ConfigEntry<bool> DefaultRequireDockedAtStation = null!;
  public static ConfigEntry<float> DefaultTransferRadius = null!;
  public static ConfigEntry<float> MaxAllowedTransferRadius = null!;

  // Per-Chest-Type Defaults
  public static ConfigEntry<float> SupplyDefaultRadius = null!;
  public static ConfigEntry<float> DemandDefaultRadius = null!;
  public static ConfigEntry<float> BufferDefaultRadius = null!;
  public static ConfigEntry<bool> BufferDefaultRequireDockedAtStation = null!;
  public static ConfigEntry<int> SupplyContainerWidth = null!;
  public static ConfigEntry<int> SupplyContainerHeight = null!;
  public static ConfigEntry<int> DemandContainerWidth = null!;
  public static ConfigEntry<int> DemandContainerHeight = null!;
  public static ConfigEntry<int> BufferContainerWidth = null!;
  public static ConfigEntry<int> BufferContainerHeight = null!;

  // Visuals & Permissions
  public static ConfigEntry<bool> EnableTransferVisuals = null!;
  public static ConfigEntry<bool> EnableEitrTransferBeams = null!;
  public static ConfigEntry<Color> EitrTransferBeamColor = null!;
  public static ConfigEntry<float> EitrTransferBeamWidthScale = null!;
  public static ConfigEntry<float> EitrTransferBeamOpacity = null!;
  public static ConfigEntry<float> EitrTransferBeamIntensity = null!;
  public static ConfigEntry<float> EitrTransferBeamVerticalOffset = null!;
  public static ConfigEntry<int> MaxConcurrentTransferVisuals = null!;
  public static ConfigEntry<float> VisualRenderRadius = null!;
  public static ConfigEntry<bool> EnableTransferDebugLabels = null!;
  public static ConfigEntry<bool> AllowNonAdminServerPresetEdits = null!;

  public static LogisticsGlobalDefaults BuildGlobalDefaults()
  {
    return new LogisticsGlobalDefaults
    {
      DefaultTransferIntervalSeconds = DefaultTransferIntervalSeconds?.Value ?? 5.0f,
      MinTransferIntervalSeconds = ServerTickIntervalSeconds?.Value ?? 0.5f,
      DefaultStacksPerTransfer = DefaultStacksPerTransfer?.Value ?? 1,
      DefaultProximityDwellSeconds = DefaultProximityDwellSeconds?.Value ?? 5.0f,
      SkipDwellWhenDocked = SkipDwellWhenDocked?.Value ?? true,
      DefaultRequireDockedAtStation = DefaultRequireDockedAtStation?.Value ?? false,
      DefaultTransferRadius = DefaultTransferRadius?.Value ?? 12.0f,
      MaxAllowedTransferRadius = MaxAllowedTransferRadius?.Value ?? 50.0f,
      SupplyDefaultRadius = SupplyDefaultRadius?.Value ?? 0f,
      DemandDefaultRadius = DemandDefaultRadius?.Value ?? 0f,
      BufferDefaultRadius = BufferDefaultRadius?.Value ?? 0f,
      BufferDefaultRequireDockedAtStation = BufferDefaultRequireDockedAtStation != null
        ? BufferDefaultRequireDockedAtStation.Value
        : null,
      LoopChurnThreshold = LoopChurnThreshold?.Value ?? 4,
      LoopChurnWindowSeconds = LoopChurnWindowSeconds?.Value ?? 30.0f,
      RequireEitrPower = RequireEitrPower?.Value ?? true,
      EitrCostPerTransfer = EitrCostPerTransfer?.Value ?? 0.1f,
      CollectorEitrCostPerStack = CollectorEitrCostPerStack?.Value ?? 0.1f,
      CollectorEitrCostPerMeter = CollectorEitrCostPerMeter?.Value ?? 0.02f,
      CollectorBasePullDurationSeconds = CollectorBasePullDurationSeconds?.Value ?? 0.35f,
      CollectorPullDurationPerMeterSeconds = CollectorPullDurationPerMeterSeconds?.Value ?? 0.08f,
      RequireBothCratesPowered = RequireBothCratesPowered?.Value ?? false
    };
  }

  public static (int width, int height) GetContainerDimensions(LogisticsCrateRole role)
  {
    return role switch
    {
      LogisticsCrateRole.Supply => (SupplyContainerWidth?.Value ?? 6, SupplyContainerHeight?.Value ?? 4),
      LogisticsCrateRole.Demand => (DemandContainerWidth?.Value ?? 6, DemandContainerHeight?.Value ?? 4),
      LogisticsCrateRole.Buffer => (BufferContainerWidth?.Value ?? 6, BufferContainerHeight?.Value ?? 4),
      _ => (6, 4)
    };
  }

  public override void OnBindConfig(ConfigFile config)
  {
    EnableLogisticsSystem = config.BindUnique(
      SectionKey,
      "EnableLogisticsSystem",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Enable automated Supply / Demand / Buffer logistics transfers on the server.",
        true,
        false));

    EnableLogisticsPrefabs = config.BindUnique(
      SectionKey,
      "EnableLogisticsPrefabs",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Enable or disable all Logistics Crate buildable recipes (Supply, Demand, Buffer crates). When false, players cannot place logistics crate prefabs.",
        true,
        false));
    EnableLogisticsPrefabs.SettingChanged += (_, _) => LogisticsPrefabs.OnEnabledChange();

    ServerTickIntervalSeconds = config.BindUnique(
      SectionKey,
      "ServerTickIntervalSeconds",
      0.5f,
      ConfigHelpers.CreateConfigDescription(
        "How often (seconds) the server evaluates logistics transfers. Also acts as the minimum allowed per-crate transfer interval.",
        true,
        false,
        new AcceptableValueRange<float>(0.25f, 10.0f)));

    MaxCratesPerTick = config.BindUnique(
      SectionKey,
      "MaxCratesPerTick",
      16,
      ConfigHelpers.CreateConfigDescription(
        "Maximum number of logistics crates evaluated per server tick.",
        true,
        false,
        new AcceptableValueRange<int>(1, 256)));

    MaxTransfersPerTick = config.BindUnique(
      SectionKey,
      "MaxTransfersPerTick",
      32,
      ConfigHelpers.CreateConfigDescription(
        "Maximum number of item transfer orders executed per server tick.",
        true,
        false,
        new AcceptableValueRange<int>(1, 256)));

    LoopChurnThreshold = config.BindUnique(
      SectionKey,
      "LoopChurnThreshold",
      4,
      ConfigHelpers.CreateConfigDescription(
        "Number of inbound/outbound direction alternations for the same item within LoopChurnWindowSeconds before flagging an infinite loop.",
        true,
        false,
        new AcceptableValueRange<int>(2, 20)));

    LoopChurnWindowSeconds = config.BindUnique(
      SectionKey,
      "LoopChurnWindowSeconds",
      30.0f,
      ConfigHelpers.CreateConfigDescription(
        "Sliding time window (seconds) used to detect pull/push churn loops.",
        true,
        false,
        new AcceptableValueRange<float>(5f, 300f)));

    RequireEitrPower = config.BindUnique(
      SectionKey,
      "RequireEitrPower",
      true,
      ConfigHelpers.CreateConfigDescription(
        "When true, logistics crates require an Eitr power network and consume Eitr energy per transfer. Set to false to disable Eitr power requirements and transfer costs.",
        true,
        false));

    EitrCostPerTransfer = config.BindUnique(
      SectionKey,
      "EitrCostPerTransfer",
      0.1f,
      ConfigHelpers.CreateConfigDescription(
        "Amount of Eitr energy consumed from the connected power network per completed logistics transfer (only applies when RequireEitrPower is true).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 100f)));

    CollectorEitrCostPerStack = config.BindUnique(
      SectionKey,
      "CollectorEitrCostPerStack",
      0.1f,
      ConfigHelpers.CreateConfigDescription(
        "Base amount of Eitr energy consumed from the connected power network per item stack pulled by a Logistics Collector Crate (only applies when RequireEitrPower is true).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 100f)));

    CollectorEitrCostPerMeter = config.BindUnique(
      SectionKey,
      "CollectorEitrCostPerMeter",
      0.02f,
      ConfigHelpers.CreateConfigDescription(
        "Additional Eitr energy consumed per meter of distance when a Logistics Collector Crate pulls an item stack (total cost = CollectorEitrCostPerStack + CollectorEitrCostPerMeter * distance; only applies when RequireEitrPower is true).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 10f)));

    CollectorBasePullDurationSeconds = config.BindUnique(
      SectionKey,
      "CollectorBasePullDurationSeconds",
      0.35f,
      ConfigHelpers.CreateConfigDescription(
        "Base travel time (seconds) for a Logistics Collector Crate to reel in a ground item at 0m distance.",
        true,
        false,
        new AcceptableValueRange<float>(0.15f, 5f)));

    CollectorPullDurationPerMeterSeconds = config.BindUnique(
      SectionKey,
      "CollectorPullDurationPerMeterSeconds",
      0.08f,
      ConfigHelpers.CreateConfigDescription(
        "Additional travel time (seconds per meter of distance) for a Logistics Collector Crate to reel in a ground item (total duration = Base + PerMeter * distance, clamped to [0.15, 10] seconds).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 1f)));

    RequireBothCratesPowered = config.BindUnique(
      SectionKey,
      "RequireBothCratesPowered",
      false,
      ConfigHelpers.CreateConfigDescription(
        "When true, both source and destination crates must be connected to a powered Eitr network. When false, either crate's connected network can pay the Eitr transfer cost.",
        true,
        false));

    DefaultTransferIntervalSeconds = config.BindUnique(
      SectionKey,
      "DefaultTransferIntervalSeconds",
      5.0f,
      ConfigHelpers.CreateConfigDescription(
        "Default interval (seconds) between logistics transfers per crate. Overridable per crate.",
        true,
        false,
        new AcceptableValueRange<float>(0.5f, 120f)));

    DefaultStacksPerTransfer = config.BindUnique(
      SectionKey,
      "DefaultStacksPerTransfer",
      1,
      ConfigHelpers.CreateConfigDescription(
        "Default number of item stacks transferred per crate per interval (1 stack = item's native max stack size). Overridable per crate.",
        true,
        false,
        new AcceptableValueRange<int>(1, 24)));

    DefaultProximityDwellSeconds = config.BindUnique(
      SectionKey,
      "DefaultProximityDwellSeconds",
      5.0f,
      ConfigHelpers.CreateConfigDescription(
        "Seconds a vehicle-mounted crate must remain within transfer range before proximity transfers begin. Overridable per crate.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 60f)));

    SkipDwellWhenDocked = config.BindUnique(
      SectionKey,
      "SkipDwellWhenDocked",
      true,
      ConfigHelpers.CreateConfigDescription(
        "When true, vehicles explicitly docked at a Rail Station skip the proximity dwell warmup.",
        true,
        false));

    DefaultRequireDockedAtStation = config.BindUnique(
      SectionKey,
      "DefaultRequireDockedAtStation",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Default setting for vehicle-mounted crates: false = proximity sync enabled by default; true = only sync when docked at a station. Overridable per crate.",
        true,
        false));

    DefaultTransferRadius = config.BindUnique(
      SectionKey,
      "DefaultTransferRadius",
      12.0f,
      ConfigHelpers.CreateConfigDescription(
        "Default transfer radius (meters) between logistics crates. Overridable per crate.",
        true,
        false,
        new AcceptableValueRange<float>(2f, 50f)));

    MaxAllowedTransferRadius = config.BindUnique(
      SectionKey,
      "MaxAllowedTransferRadius",
      50.0f,
      ConfigHelpers.CreateConfigDescription(
        "Server-enforced maximum transfer radius (meters) allowed for per-crate overrides.",
        true,
        false,
        new AcceptableValueRange<float>(5f, 100f)));

    SupplyDefaultRadius = config.BindUnique(
      SectionKey,
      "SupplyDefaultRadius",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Optional default transfer radius (meters) specifically for Supply crates (0 = inherit DefaultTransferRadius).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 100f)));

    DemandDefaultRadius = config.BindUnique(
      SectionKey,
      "DemandDefaultRadius",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Optional default transfer radius (meters) specifically for Demand crates (0 = inherit DefaultTransferRadius).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 100f)));

    BufferDefaultRadius = config.BindUnique(
      SectionKey,
      "BufferDefaultRadius",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Optional default transfer radius (meters) specifically for Buffer crates (0 = inherit DefaultTransferRadius).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 100f)));

    BufferDefaultRequireDockedAtStation = config.BindUnique(
      SectionKey,
      "BufferDefaultRequireDockedAtStation",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Default docked-only setting specifically for Buffer crates when placed on vehicles (false = proximity sync enabled by default).",
        true,
        false));

    SupplyContainerWidth = config.BindUnique(
      SectionKey,
      "SupplyContainerWidth",
      6,
      ConfigHelpers.CreateConfigDescription(
        "Inventory column width for Supply crates. Requires a game restart to apply the chest grid size update.",
        true,
        false,
        new AcceptableValueRange<int>(2, 8)));

    SupplyContainerHeight = config.BindUnique(
      SectionKey,
      "SupplyContainerHeight",
      4,
      ConfigHelpers.CreateConfigDescription(
        "Inventory row height for Supply crates. Requires a game restart to apply the chest grid size update.",
        true,
        false,
        new AcceptableValueRange<int>(2, 8)));

    DemandContainerWidth = config.BindUnique(
      SectionKey,
      "DemandContainerWidth",
      6,
      ConfigHelpers.CreateConfigDescription(
        "Inventory column width for Demand crates. Requires a game restart to apply the chest grid size update.",
        true,
        false,
        new AcceptableValueRange<int>(2, 8)));

    DemandContainerHeight = config.BindUnique(
      SectionKey,
      "DemandContainerHeight",
      4,
      ConfigHelpers.CreateConfigDescription(
        "Inventory row height for Demand crates. Requires a game restart to apply the chest grid size update.",
        true,
        false,
        new AcceptableValueRange<int>(2, 8)));

    BufferContainerWidth = config.BindUnique(
      SectionKey,
      "BufferContainerWidth",
      6,
      ConfigHelpers.CreateConfigDescription(
        "Inventory column width for Buffer crates. Requires a game restart to apply the chest grid size update.",
        true,
        false,
        new AcceptableValueRange<int>(2, 8)));

    BufferContainerHeight = config.BindUnique(
      SectionKey,
      "BufferContainerHeight",
      4,
      ConfigHelpers.CreateConfigDescription(
        "Inventory row height for Buffer crates. Requires a game restart to apply the chest grid size update.",
        true,
        false,
        new AcceptableValueRange<int>(2, 8)));

    EnableTransferVisuals = config.BindUnique(
      SectionKey,
      "EnableTransferVisuals",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Show pooled visual transfer effects when items move between nearby logistics crates.",
        false,
        false));

    EnableEitrTransferBeams = config.BindUnique(
      SectionKey,
      "EnableEitrTransferBeams",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Feature flag to enable or disable all Eitr transfer beam VFX between logistics chests.",
        false,
        false));

    EitrTransferBeamColor = config.BindUnique(
      SectionKey,
      "EitrTransferBeamColor",
      new Color(0.2706f, 0.1176f, 0.7490f, 0.5451f),
      ConfigHelpers.CreateConfigDescription(
        "Customizable tint color for Eitr storage transfer beams.",
        false,
        false));

    EitrTransferBeamWidthScale = config.BindUnique(
      SectionKey,
      "EitrTransferBeamWidthScale",
      1.0f,
      ConfigHelpers.CreateConfigDescription(
        "Global width multiplier for all Eitr transfer beams (logistics transfers, Collector vacuum pulls, and scrapper beams).",
        false,
        false,
        new AcceptableValueRange<float>(0.1f, 3.0f)));

    EitrTransferBeamOpacity = config.BindUnique(
      SectionKey,
      "EitrTransferBeamOpacity",
      1.0f,
      ConfigHelpers.CreateConfigDescription(
        "Transparency / core opacity for Eitr transfer beams (lower = more translucent).",
        false,
        false,
        new AcceptableValueRange<float>(0.05f, 1.0f)));

    EitrTransferBeamIntensity = config.BindUnique(
      SectionKey,
      "EitrTransferBeamIntensity",
      1.35f,
      ConfigHelpers.CreateConfigDescription(
        "HDR glow intensity multiplier for Eitr transfer beams.",
        false,
        false,
        new AcceptableValueRange<float>(0.2f, 5.0f)));

    EitrTransferBeamVerticalOffset = config.BindUnique(
      SectionKey,
      "EitrTransferBeamVerticalOffset",
      EitrTransferBeamPathBuilder.DefaultVerticalOffset,
      ConfigHelpers.CreateConfigDescription(
        "Vertical height (meters) the Eitr transfer beam shoots upward from the source connection point and descends into the target connection point.",
        false,
        false,
        new AcceptableValueRange<float>(0.05f, 3.0f)));

    MaxConcurrentTransferVisuals = config.BindUnique(
      SectionKey,
      "MaxConcurrentTransferVisuals",
      24,
      ConfigHelpers.CreateConfigDescription(
        "Maximum number of simultaneous pooled transfer VFX arcs rendered locally.",
        false,
        false,
        new AcceptableValueRange<int>(4, 64)));

    VisualRenderRadius = config.BindUnique(
      SectionKey,
      "VisualRenderRadius",
      60.0f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum distance (meters) from local player to render logistics transfer visuals.",
        false,
        false,
        new AcceptableValueRange<float>(10f, 150f)));

    EnableTransferDebugLabels = config.BindUnique(
      SectionKey,
      "EnableTransferDebugLabels",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Display floating debug transfer labels (e.g. '+50 Wood') when items transfer between crates.",
        false,
        false));

    AllowNonAdminServerPresetEdits = config.BindUnique(
      SectionKey,
      "AllowNonAdminServerPresetEdits",
      true,
      ConfigHelpers.CreateConfigDescription(
        "When true, any connected player may create, update, or delete server-synced world presets. When false, only admins/host may modify server-synced presets.",
        true,
        false));
  }
}
