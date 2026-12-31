using BepInEx.Configuration;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;
using Zolantris.ModUtils;

namespace VehicleTools.Config;

public class RecallConfig : BepInExBaseConfig<RecallConfig>
{
  private const string SectionKey = "Vehicle Recall";

  public static ConfigEntry<bool> EnableVehicleRecallTool { get; private set; } = null!;
  public static ConfigEntry<int> MaxToolQuality { get; private set; } = null!;
  public static ConfigEntry<float> BaseMaxChargeCapacity { get; private set; } = null!;
  public static ConfigEntry<float> UpgradeChargeCapacityBonusPerLevel { get; private set; } = null!;
  public static ConfigEntry<float> BaseEnergyCostPerRecall { get; private set; } = null!;
  public static ConfigEntry<float> DistanceEnergyCostPer1000m { get; private set; } = null!;
  public static ConfigEntry<float> UpgradeEnergyDiscountPerLevel { get; private set; } = null!;
  public static ConfigEntry<float> BaseMaxRecallDistanceMeters { get; private set; } = null!;
  public static ConfigEntry<float> UpgradeDistanceBonusPerLevel { get; private set; } = null!;
  public static ConfigEntry<float> UpgradeDistanceBonusPerLevelHighTier { get; private set; } = null!;
  public static ConfigEntry<float> EitrToChargeRatio { get; private set; } = null!;
  public static ConfigEntry<float> ChargeRangeMeters { get; private set; } = null!;
  public static ConfigEntry<bool> AllowChargePlateAutoCharge { get; private set; } = null!;
  public static ConfigEntry<bool> AllowFreeChargeWhenPowerSystemMissing { get; private set; } = null!;
  public static ConfigEntry<float> RecallChannelDurationSeconds { get; private set; } = null!;
  public static ConfigEntry<float> RecallCooldownSeconds { get; private set; } = null!;
  public static ConfigEntry<bool> CancelChannelOnDamage { get; private set; } = null!;
  public static ConfigEntry<float> MaxChannelDriftLandMeters { get; private set; } = null!;
  public static ConfigEntry<float> MaxChannelDriftWaterMeters { get; private set; } = null!;
  public static ConfigEntry<bool> RespectVanillaPortalRestrictions { get; private set; } = null!;
  public static ConfigEntry<bool> AllowUpgradeToBypassPortalRestrictions { get; private set; } = null!;
  public static ConfigEntry<int> OreBypassRequiredQuality { get; private set; } = null!;
  public static ConfigEntry<bool> ResetToolsRequireAdminOrCreator { get; private set; } = null!;
  public static ConfigEntry<bool> RequireBeaconOnVehicleToBind { get; private set; } = null!;
  public static ConfigEntry<bool> RequireBeaconOnVehicleToRecall { get; private set; } = null!;
  public static ConfigEntry<float> BeaconMaxEnergyCapacity { get; private set; } = null!;
  public static ConfigEntry<float> BeaconEnergyPerEitrItem { get; private set; } = null!;
  public static ConfigEntry<float> BeaconEnergyPerSurtlingCore { get; private set; } = null!;
  public static ConfigEntry<float> BeaconAutoChargeRatePerSecond { get; private set; } = null!;
  public static ConfigEntry<float> BeaconToolTransferRatePerSecond { get; private set; } = null!;
  public static ConfigEntry<float> BeaconToolChargeRadius { get; private set; } = null!;
  public static ConfigEntry<bool> AllowBeaconProximityCharge { get; private set; } = null!;
  public static ConfigEntry<float> BeaconPowerLinkRange { get; private set; } = null!;
  public static ConfigEntry<bool> EnableBeaconTransferVfx { get; private set; } = null!;
  public static ConfigEntry<bool> EnableRecallMessages { get; private set; } = null!;
  public static ConfigEntry<RecallTeleportAnimationSet> TeleportAnimationSet { get; private set; } = null!;
  public static ConfigEntry<Color> TeleportVfxColor { get; private set; } = null!;
  public static ConfigEntry<float> TeleportVfxWidthScale { get; private set; } = null!;
  public static ConfigEntry<float> TeleportVfxOpacity { get; private set; } = null!;

  public static RecallTeleportAnimationSet GetTeleportAnimationSet()
  {
    return TeleportAnimationSet != null
      ? TeleportAnimationSet.Value
      : RecallTeleportAnimationSet.RisingRings;
  }

  public static EitrTransferBeamConfig BuildTeleportBeamConfig()
  {
    var beamConfig = EitrTransferBeamConfig.CreateRecallTeleportPreset();
    var color = TeleportVfxColor != null ? TeleportVfxColor.Value : EitrTransferBeamConfig.DefaultRecallTeleportColor;
    var widthScale = TeleportVfxWidthScale != null ? Mathf.Clamp(TeleportVfxWidthScale.Value, 0.2f, 3.0f) : 1.0f;
    var opacity = TeleportVfxOpacity != null ? Mathf.Clamp(TeleportVfxOpacity.Value, 0.05f, 1.0f) : 1.0f;

    beamConfig.StartWidth *= widthScale;
    beamConfig.EndWidth *= widthScale;
    color.a *= opacity;
    beamConfig.Color = color;
    beamConfig.Sanitize();
    return beamConfig;
  }

  public override void OnBindConfig(ConfigFile config)
  {
    EnableVehicleRecallTool = config.BindUnique(
      SectionKey,
      "EnableVehicleRecallTool",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Master toggle for crafting and using the Vehicle Recall Tool and Recall Beacon.",
        true,
        false));

    MaxToolQuality = config.BindUnique(
      SectionKey,
      "MaxToolQuality",
      6,
      ConfigHelpers.CreateConfigDescription(
        "Maximum upgrade tier for the Vehicle Recall Tool (Levels 1-3 Bronze + Surtling Core, Levels 4-6 Ashlands Flametal + Eitr).",
        true,
        false,
        new AcceptableValueRange<int>(1, 10)));

    BaseMaxChargeCapacity = config.BindUnique(
      SectionKey,
      "BaseMaxChargeCapacity",
      100f,
      ConfigHelpers.CreateConfigDescription(
        "Base maximum Eitr charge stored in the Recall Tool at Quality 1.",
        true,
        false,
        new AcceptableValueRange<float>(10f, 5000f)));

    UpgradeChargeCapacityBonusPerLevel = config.BindUnique(
      SectionKey,
      "UpgradeChargeCapacityBonusPerLevel",
      50f,
      ConfigHelpers.CreateConfigDescription(
        "Additional stored Eitr capacity gained per upgrade level.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 1000f)));

    BaseEnergyCostPerRecall = config.BindUnique(
      SectionKey,
      "BaseEnergyCostPerRecall",
      25f,
      ConfigHelpers.CreateConfigDescription(
        "Flat base Eitr charge consumed per recall.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 1000f)));

    DistanceEnergyCostPer1000m = config.BindUnique(
      SectionKey,
      "DistanceEnergyCostPer1000m",
      50f,
      ConfigHelpers.CreateConfigDescription(
        "Additional Eitr charge consumed per 1,000 meters of recall distance.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 1000f)));

    UpgradeEnergyDiscountPerLevel = config.BindUnique(
      SectionKey,
      "UpgradeEnergyDiscountPerLevel",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Optional fractional energy cost discount per upgrade level (clamped to 75%).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 0.25f)));

    BaseMaxRecallDistanceMeters = config.BindUnique(
      SectionKey,
      "BaseMaxRecallDistanceMeters",
      1000f,
      ConfigHelpers.CreateConfigDescription(
        "Base maximum recall distance in meters at Quality 1 (<= 0 disables the distance cap).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 50000f)));

    UpgradeDistanceBonusPerLevel = config.BindUnique(
      SectionKey,
      "UpgradeDistanceBonusPerLevel",
      500f,
      ConfigHelpers.CreateConfigDescription(
        "Additional maximum recall distance (meters) gained per upgrade level for base tier upgrades (Levels 2-3).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 10000f)));

    UpgradeDistanceBonusPerLevelHighTier = config.BindUnique(
      SectionKey,
      "UpgradeDistanceBonusPerLevelHighTier",
      1000f,
      ConfigHelpers.CreateConfigDescription(
        "Additional maximum recall distance (meters) gained per upgrade level for high-tier upgrades (Levels 4+).",
        true,
        false,
        new AcceptableValueRange<float>(0f, 10000f)));

    EitrToChargeRatio = config.BindUnique(
      SectionKey,
      "EitrToChargeRatio",
      1f,
      ConfigHelpers.CreateConfigDescription(
        "Conversion ratio from network Eitr energy to tool charge.",
        true,
        false,
        new AcceptableValueRange<float>(0.1f, 20f)));

    ChargeRangeMeters = config.BindUnique(
      SectionKey,
      "ChargeRangeMeters",
      8f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum distance to an Eitr network/node for direct charging.",
        true,
        false,
        new AcceptableValueRange<float>(2f, 50f)));

    AllowChargePlateAutoCharge = config.BindUnique(
      SectionKey,
      "AllowChargePlateAutoCharge",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Auto trickle-charge uncharged Recall Tools while standing on an active Eitr Charge Plate.",
        true,
        false));

    AllowFreeChargeWhenPowerSystemMissing = config.BindUnique(
      SectionKey,
      "AllowFreeChargeWhenPowerSystemMissing",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Allow free direct recharge when PowerSystem is not installed. (Recall Beacons fueled with Refined Eitr always work.)",
        true,
        false));

    RecallChannelDurationSeconds = config.BindUnique(
      SectionKey,
      "RecallChannelDurationSeconds",
      3f,
      ConfigHelpers.CreateConfigDescription(
        "Channel duration in seconds before the teleport executes.",
        true,
        false,
        new AcceptableValueRange<float>(0.1f, 30f)));

    RecallCooldownSeconds = config.BindUnique(
      SectionKey,
      "RecallCooldownSeconds",
      1f,
      ConfigHelpers.CreateConfigDescription(
        "Per-player cooldown in seconds between completed recalls.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 600f)));

    CancelChannelOnDamage = config.BindUnique(
      SectionKey,
      "CancelChannelOnDamage",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Abort the recall channel (with zero Eitr charge spent) when the player takes damage.",
        true,
        false));

    MaxChannelDriftLandMeters = config.BindUnique(
      SectionKey,
      "MaxChannelDriftLandMeters",
      1.0f,
      ConfigHelpers.CreateConfigDescription(
        "Allowed horizontal drift in meters while channeling on land.",
        true,
        false,
        new AcceptableValueRange<float>(0.1f, 15f)));

    MaxChannelDriftWaterMeters = config.BindUnique(
      SectionKey,
      "MaxChannelDriftWaterMeters",
      2.5f,
      ConfigHelpers.CreateConfigDescription(
        "Allowed horizontal drift in meters while channeling in water.",
        true,
        false,
        new AcceptableValueRange<float>(0.1f, 20f)));

    RespectVanillaPortalRestrictions = config.BindUnique(
      SectionKey,
      "RespectVanillaPortalRestrictions",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Block portal-restricted items (ores/metals) when recalling unless bypassed by tool upgrade tier.",
        true,
        false));

    AllowUpgradeToBypassPortalRestrictions = config.BindUnique(
      SectionKey,
      "AllowUpgradeToBypassPortalRestrictions",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Allow upgraded Recall Tools to bypass vanilla portal restrictions.",
        true,
        false));

    OreBypassRequiredQuality = config.BindUnique(
      SectionKey,
      "OreBypassRequiredQuality",
      4,
      ConfigHelpers.CreateConfigDescription(
        "Minimum Recall Tool quality required to bypass portal restrictions (default 4 = Ashlands tier).",
        true,
        false,
        new AcceptableValueRange<int>(1, 10)));

    ResetToolsRequireAdminOrCreator = config.BindUnique(
      SectionKey,
      "ResetToolsRequireAdminOrCreator",
      false,
      ConfigHelpers.CreateConfigDescription(
        "If true, restrict 'Remove All Recall Tools' to the vehicle creator or server admins.",
        true,
        false));

    RequireBeaconOnVehicleToBind = config.BindUnique(
      SectionKey,
      "RequireBeaconOnVehicleToBind",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Require an active Vehicle Recall Beacon on a vehicle to bind a tool.",
        true,
        false));

    RequireBeaconOnVehicleToRecall = config.BindUnique(
      SectionKey,
      "RequireBeaconOnVehicleToRecall",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Reject recalls if the bound vehicle no longer has an active Vehicle Recall Beacon.",
        true,
        false));

    BeaconMaxEnergyCapacity = config.BindUnique(
      SectionKey,
      "BeaconMaxEnergyCapacity",
      300f,
      ConfigHelpers.CreateConfigDescription(
        "Internal Eitr energy storage capacity of each Vehicle Recall Beacon.",
        true,
        false,
        new AcceptableValueRange<float>(50f, 5000f)));

    BeaconEnergyPerEitrItem = config.BindUnique(
      SectionKey,
      "BeaconEnergyPerEitrItem",
      50f,
      ConfigHelpers.CreateConfigDescription(
        "Internal energy gained per manually fed Refined Eitr item.",
        true,
        false,
        new AcceptableValueRange<float>(1f, 500f)));

    BeaconEnergyPerSurtlingCore = config.BindUnique(
      SectionKey,
      "BeaconEnergyPerSurtlingCore",
      25f,
      ConfigHelpers.CreateConfigDescription(
        "Internal energy gained per manually fed Surtling Core item.",
        true,
        false,
        new AcceptableValueRange<float>(1f, 500f)));

    BeaconAutoChargeRatePerSecond = config.BindUnique(
      SectionKey,
      "BeaconAutoChargeRatePerSecond",
      25f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum energy per second a Recall Beacon automatically pulls from PowerSystem.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 500f)));

    BeaconToolTransferRatePerSecond = config.BindUnique(
      SectionKey,
      "BeaconToolTransferRatePerSecond",
      50f,
      ConfigHelpers.CreateConfigDescription(
        "Energy per second transferred from a Recall Beacon to a player's Recall Tool.",
        true,
        false,
        new AcceptableValueRange<float>(1f, 500f)));

    BeaconToolChargeRadius = config.BindUnique(
      SectionKey,
      "BeaconToolChargeRadius",
      5f,
      ConfigHelpers.CreateConfigDescription(
        "Proximity radius in meters within which a Recall Beacon automatically charges carried Recall Tools.",
        true,
        false,
        new AcceptableValueRange<float>(1f, 25f)));

    AllowBeaconProximityCharge = config.BindUnique(
      SectionKey,
      "AllowBeaconProximityCharge",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Allow Recall Beacons to passively charge carried Recall Tools by proximity without interacting/slotting. Disabled by default so players interact with the beacon to slot and recharge their tool.",
        true,
        false));

    BeaconPowerLinkRange = config.BindUnique(
      SectionKey,
      "BeaconPowerLinkRange",
      16f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum range in meters for Recall Beacon auto-discovery of nearby PowerSystem networks.",
        true,
        false,
        new AcceptableValueRange<float>(4f, 64f)));

    EnableBeaconTransferVfx = config.BindUnique(
      SectionKey,
      "EnableBeaconTransferVfx",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Enable pooled Eitr transfer beams and swirling orbital circle VFX around the player.",
        true,
        false));

    EnableRecallMessages = config.BindUnique(
      SectionKey,
      "EnableRecallMessages",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Show Vehicle Recall status and error messages in the top-left corner of the HUD. Client-side preference (not admin-locked).",
        false,
        false));

    TeleportAnimationSet = config.BindUnique(
      SectionKey,
      "TeleportAnimationSet",
      RecallTeleportAnimationSet.RisingRings,
      ConfigHelpers.CreateConfigDescription(
        "Animation set used while channeling a Vehicle Recall teleport (RisingRings, HelixSpiral, LightningPillar, OrbitalSwirl, or None).",
        false,
        false));

    TeleportVfxColor = config.BindUnique(
      SectionKey,
      "TeleportVfxColor",
      EitrTransferBeamConfig.DefaultRecallTeleportColor,
      ConfigHelpers.CreateConfigDescription(
        "Custom tint color for Vehicle Recall teleport channeling lightning VFX (defaults to portal orange-yellow).",
        false,
        false));

    TeleportVfxWidthScale = config.BindUnique(
      SectionKey,
      "TeleportVfxWidthScale",
      1.0f,
      ConfigHelpers.CreateConfigDescription(
        "Width multiplier for Vehicle Recall teleport channeling lightning VFX.",
        false,
        false,
        new AcceptableValueRange<float>(0.2f, 3.0f)));

    TeleportVfxOpacity = config.BindUnique(
      SectionKey,
      "TeleportVfxOpacity",
      1.0f,
      ConfigHelpers.CreateConfigDescription(
        "Opacity multiplier for Vehicle Recall teleport channeling lightning VFX.",
        false,
        false,
        new AcceptableValueRange<float>(0.05f, 1.0f)));
  }
}
