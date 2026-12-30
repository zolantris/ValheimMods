using BepInEx.Configuration;
using UnityEngine;
using ValheimVehicles.SharedScripts.Fabrication;
using Zolantris.ModUtils;

namespace ValheimVehicles.BepInExConfig;

public class FabricationConfig : BepInExBaseConfig<FabricationConfig>
{
  private const string SectionKey = "Vehicle Fabrication";

  public static ConfigEntry<bool> InstantFabrication { get; private set; } = null!;
  public static ConfigEntry<bool> InstantScrap { get; private set; } = null!;
  public static ConfigEntry<float> FabricationPiecesPerSecond { get; private set; } = null!;
  public static ConfigEntry<float> ScrapPiecesPerSecond { get; private set; } = null!;
  public static ConfigEntry<float> StationContainerScanRadius { get; private set; } = null!;
  public static ConfigEntry<float> ScrapVehicleRadius { get; private set; } = null!;
  public static ConfigEntry<float> MaxBuildZoneDistance { get; private set; } = null!;
  public static ConfigEntry<float> BaseEitrCost { get; private set; } = null!;
  public static ConfigEntry<float> EitrPerPiece { get; private set; } = null!;
  public static ConfigEntry<float> EitrPerComplexPiece { get; private set; } = null!;
  public static ConfigEntry<float> CoalPerEitrUnit { get; private set; } = null!;
  public static ConfigEntry<bool> AllowCoalFallback { get; private set; } = null!;
  public static ConfigEntry<bool> EnableSurtlingCorePower { get; private set; } = null!;
  public static ConfigEntry<bool> RequirePowerWithoutPowerSystem { get; private set; } = null!;
  public static ConfigEntry<float> ChargePerSurtlingCore { get; private set; } = null!;
  public static ConfigEntry<float> MaxStationCharge { get; private set; } = null!;
  public static ConfigEntry<string> ChargeItemPrefabName { get; private set; } = null!;
  public static ConfigEntry<bool> RequirePowerForScrap { get; private set; } = null!;
  public static ConfigEntry<float> ScrapPowerMultiplier { get; private set; } = null!;
  public static ConfigEntry<float> MinScrapPowerCost { get; private set; } = null!;
  public static ConfigEntry<bool> RefundUnspentCoresOnDestroy { get; private set; } = null!;
  public static ConfigEntry<string> ScrapIgnoredContainerPrefabRegex { get; private set; } = null!;
  public static ConfigEntry<Color> HologramPreviewColor { get; private set; } = null!;
  public static ConfigEntry<float> HologramPreviewOpacity { get; private set; } = null!;
  public static ConfigEntry<Color> HologramBuildZoneColor { get; private set; } = null!;
  public static ConfigEntry<float> HologramBuildZoneOpacity { get; private set; } = null!;
  public static ConfigEntry<float> HologramPreviewScale { get; private set; } = null!;
  public static ConfigEntry<Vector3> HologramPreviewOffset { get; private set; } = null!;
  public static ConfigEntry<float> HologramPreviewRotationSpeed { get; private set; } = null!;

  public override void OnBindConfig(ConfigFile config)
  {
    InstantFabrication = config.BindUnique(
      SectionKey,
      "InstantFabrication",
      false,
      ConfigHelpers.CreateConfigDescription(
        "If true, vehicle fabrication completes immediately instead of animating piece by piece.",
        true,
        false));

    InstantScrap = config.BindUnique(
      SectionKey,
      "InstantScrap",
      false,
      ConfigHelpers.CreateConfigDescription(
        "If true, vehicle scrapping completes immediately instead of dismantling piece by piece.",
        true,
        false));

    FabricationPiecesPerSecond = config.BindUnique(
      SectionKey,
      "FabricationPiecesPerSecond",
      12f,
      ConfigHelpers.CreateConfigDescription(
        "Number of vehicle pieces fabricated per second when InstantFabrication is false.",
        true,
        false));

    ScrapPiecesPerSecond = config.BindUnique(
      SectionKey,
      "ScrapPiecesPerSecond",
      16f,
      ConfigHelpers.CreateConfigDescription(
        "Number of vehicle pieces dismantled per second when InstantScrap is false.",
        true,
        false));

    StationContainerScanRadius = config.BindUnique(
      SectionKey,
      "StationContainerScanRadius",
      30f,
      ConfigHelpers.CreateConfigDescription(
        "Radius in meters around a Rail Station used to scan containers for fabrication resources and scrap storage.",
        true,
        false));

    ScrapVehicleRadius = config.BindUnique(
      SectionKey,
      "ScrapVehicleRadius",
      80f,
      ConfigHelpers.CreateConfigDescription(
        "Radius in meters around a Rail Station within which vehicles can be detected and scrapped.",
        true,
        false,
        new AcceptableValueRange<float>(10f, 250f)));

    MaxBuildZoneDistance = config.BindUnique(
      SectionKey,
      "MaxBuildZoneDistance",
      60f,
      ConfigHelpers.CreateConfigDescription(
        "Maximum horizontal (X/Z) distance in meters from the Rail Station that the Vehicle Build Zone can be placed.",
        true,
        false,
        new AcceptableValueRange<float>(10f, 200f)));

    BaseEitrCost = config.BindUnique(
      SectionKey,
      "BaseEitrCost",
      25f,
      ConfigHelpers.CreateConfigDescription(
        "Base Eitr power cost required to fabricate a vehicle.",
        true,
        false));

    EitrPerPiece = config.BindUnique(
      SectionKey,
      "EitrPerPiece",
      1.5f,
      ConfigHelpers.CreateConfigDescription(
        "Additional Eitr power cost per piece in the vehicle blueprint.",
        true,
        false));

    EitrPerComplexPiece = config.BindUnique(
      SectionKey,
      "EitrPerComplexPiece",
      5f,
      ConfigHelpers.CreateConfigDescription(
        "Additional Eitr power cost per complex piece (swivels, sails, ropes, mechanisms).",
        true,
        false));

    CoalPerEitrUnit = config.BindUnique(
      SectionKey,
      "CoalPerEitrUnit",
      0f,
      ConfigHelpers.CreateConfigDescription(
        "Deprecated: Coal fallback is no longer supported for Vehicle Stations. Use Surtling Cores or PowerSystem Eitr instead.",
        true,
        false));

    AllowCoalFallback = config.BindUnique(
      SectionKey,
      "AllowCoalFallback",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Deprecated: Coal fallback is no longer supported for Vehicle Stations. Use Surtling Cores or PowerSystem Eitr instead.",
        true,
        false));

    EnableSurtlingCorePower = config.BindUnique(
      SectionKey,
      "EnableSurtlingCorePower",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Allow charging Vehicle Stations with Surtling Cores to power fabrication and disassembly without PowerSystem (overridden by PowerSystem when installed).",
        true,
        false));

    RequirePowerWithoutPowerSystem = config.BindUnique(
      SectionKey,
      "RequirePowerWithoutPowerSystem",
      true,
      ConfigHelpers.CreateConfigDescription(
        "When PowerSystem is not installed, require Station Core Charge for building and disassembling vehicles. Set false for free power without PowerSystem.",
        true,
        false));

    ChargePerSurtlingCore = config.BindUnique(
      SectionKey,
      "ChargePerSurtlingCore",
      FabricationPowerConfig.DefaultChargePerSurtlingCore,
      ConfigHelpers.CreateConfigDescription(
        "Amount of local Station Power added by each Surtling Core (overridden by PowerSystem when installed).",
        true,
        false,
        new AcceptableValueRange<float>(10f, 1000f)));

    MaxStationCharge = config.BindUnique(
      SectionKey,
      "MaxStationCharge",
      FabricationPowerConfig.DefaultMaxStationCharge,
      ConfigHelpers.CreateConfigDescription(
        "Maximum local Station Power stored in a Vehicle Station (overridden by PowerSystem when installed).",
        true,
        false,
        new AcceptableValueRange<float>(10f, 5000f)));

    ChargeItemPrefabName = config.BindUnique(
      SectionKey,
      "ChargeItemPrefabName",
      FabricationPowerConfig.DefaultChargeItemPrefabName,
      ConfigHelpers.CreateConfigDescription(
        "Item prefab name accepted to charge a Vehicle Station (default: SurtlingCore).",
        true,
        false));

    RequirePowerForScrap = config.BindUnique(
      SectionKey,
      "RequirePowerForScrap",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Require Station Core Charge or PowerSystem Eitr network power to disassemble (scrap) a vehicle.",
        true,
        false));

    ScrapPowerMultiplier = config.BindUnique(
      SectionKey,
      "ScrapPowerMultiplier",
      0.5f,
      ConfigHelpers.CreateConfigDescription(
        "Fraction of a vehicle's build energy cost required to disassemble it.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 2f)));

    MinScrapPowerCost = config.BindUnique(
      SectionKey,
      "MinScrapPowerCost",
      15f,
      ConfigHelpers.CreateConfigDescription(
        "Minimum energy cost to disassemble a vehicle when RequirePowerForScrap is enabled.",
        true,
        false,
        new AcceptableValueRange<float>(0f, 500f)));

    RefundUnspentCoresOnDestroy = config.BindUnique(
      SectionKey,
      "RefundUnspentCoresOnDestroy",
      true,
      ConfigHelpers.CreateConfigDescription(
        "Drop unspent whole Surtling Cores (floor(charge / ChargePerSurtlingCore)) when a Vehicle Station is destroyed/dismantled (overridden by PowerSystem when installed).",
        true,
        false));

    ScrapIgnoredContainerPrefabRegex = config.BindUnique(
      SectionKey,
      "ScrapIgnoredContainerPrefabRegex",
      string.Empty,
      ConfigHelpers.CreateConfigDescription(
        "Optional case-insensitive regular expression matching container prefab names to ignore when scrapping vehicles (e.g. for 3rd-party mod containers).",
        true,
        false));

    HologramPreviewColor = config.BindUnique(
      SectionKey,
      "HologramPreviewColor",
      new Color(0.796f, 0.710f, 0.482f, 1f),
      ConfigHelpers.CreateConfigDescription(
        "Color used for the hovering scaled-down Vehicle Fabrication hologram preview above the Rail Station.",
        false,
        false));

    HologramPreviewOpacity = config.BindUnique(
      SectionKey,
      "HologramPreviewOpacity",
      0.05f,
      ConfigHelpers.CreateConfigDescription(
        "Transparency (0.05 = nearly invisible, 1.0 = solid) for the hovering station hologram preview.",
        false,
        false,
        new AcceptableValueRange<float>(0.01f, 1f)));

    HologramBuildZoneColor = config.BindUnique(
      SectionKey,
      "HologramBuildZoneColor",
      new Color(0.796f, 0.710f, 0.482f, 1f),
      ConfigHelpers.CreateConfigDescription(
        "Color used for the full-size Build Area Preview hologram showing where the vehicle will be built.",
        false,
        false));

    HologramBuildZoneOpacity = config.BindUnique(
      SectionKey,
      "HologramBuildZoneOpacity",
      0.05f,
      ConfigHelpers.CreateConfigDescription(
        "Transparency (0.05 = nearly invisible, 1.0 = solid) for the full-size Build Area Preview hologram.",
        false,
        false,
        new AcceptableValueRange<float>(0.01f, 1f)));

    HologramPreviewScale = config.BindUnique(
      SectionKey,
      "HologramPreviewScale",
      0.09f,
      ConfigHelpers.CreateConfigDescription(
        "Scale multiplier for the hovering scaled-down station hologram preview.",
        false,
        false,
        new AcceptableValueRange<float>(0.01f, 0.5f)));

    HologramPreviewOffset = config.BindUnique(
      SectionKey,
      "HologramPreviewOffset",
      new Vector3(0f, 3.5f, 0f),
      ConfigHelpers.CreateConfigDescription(
        "Local (X, Y, Z) offset from the Rail Station for the hovering hologram preview.",
        false,
        false));

    HologramPreviewRotationSpeed = config.BindUnique(
      SectionKey,
      "HologramPreviewRotationSpeed",
      9f,
      ConfigHelpers.CreateConfigDescription(
        "Rotation speed in degrees per second for the hovering station hologram preview (0 = stationary).",
        false,
        false,
        new AcceptableValueRange<float>(0f, 90f)));
  }

  public static FabricationPowerConfig GetPowerConfig()
  {
    var defaults = FabricationPowerConfig.Default;

    var enableCorePower = VehiclePowerConfigBridge.StationEnableSurtlingCorePower
      ?? (EnableSurtlingCorePower != null ? EnableSurtlingCorePower.Value : defaults.EnableSurtlingCorePower);
    var chargePerCore = VehiclePowerConfigBridge.StationChargePerSurtlingCore
      ?? (ChargePerSurtlingCore != null ? ChargePerSurtlingCore.Value : defaults.ChargePerSurtlingCore);
    var maxCharge = VehiclePowerConfigBridge.StationMaxCharge
      ?? (MaxStationCharge != null ? MaxStationCharge.Value : defaults.MaxStationCharge);
    var refundOnDestroy = VehiclePowerConfigBridge.StationRefundCoresOnDestroy
      ?? (RefundUnspentCoresOnDestroy != null ? RefundUnspentCoresOnDestroy.Value : defaults.RefundUnspentCoresOnDestroy);

    return new FabricationPowerConfig
    {
      BaseEitrCost = BaseEitrCost != null ? BaseEitrCost.Value : defaults.BaseEitrCost,
      EitrPerPiece = EitrPerPiece != null ? EitrPerPiece.Value : defaults.EitrPerPiece,
      EitrPerComplexPiece = EitrPerComplexPiece != null ? EitrPerComplexPiece.Value : defaults.EitrPerComplexPiece,
      CoalPerEitrUnit = 0f,
      AllowCoalFallback = false,
      EnableSurtlingCorePower = enableCorePower,
      RequirePowerWithoutPowerSystem = RequirePowerWithoutPowerSystem != null ? RequirePowerWithoutPowerSystem.Value : defaults.RequirePowerWithoutPowerSystem,
      ChargePerSurtlingCore = chargePerCore,
      MaxStationCharge = maxCharge,
      RequirePowerForScrap = RequirePowerForScrap != null ? RequirePowerForScrap.Value : defaults.RequirePowerForScrap,
      ScrapPowerMultiplier = ScrapPowerMultiplier != null ? ScrapPowerMultiplier.Value : defaults.ScrapPowerMultiplier,
      MinScrapPowerCost = MinScrapPowerCost != null ? MinScrapPowerCost.Value : defaults.MinScrapPowerCost,
      ChargeItemPrefabName = ChargeItemPrefabName != null && !string.IsNullOrWhiteSpace(ChargeItemPrefabName.Value)
        ? ChargeItemPrefabName.Value
        : defaults.ChargeItemPrefabName,
      RefundUnspentCoresOnDestroy = refundOnDestroy
    };
  }
}
