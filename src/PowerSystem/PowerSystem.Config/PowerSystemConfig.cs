using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using System.Diagnostics.CodeAnalysis;
using BepInEx.Configuration;
using UnityEngine;
using PowerSystem.Integrations;
using PowerSystem.Components;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils;
namespace PowerSystem.Config;

public class PowerSystemConfig : BepInExBaseConfig<PowerSystemConfig>
{
  // connectivity / range
  public static ConfigEntry<float> PowerPylonRange = null!;
  public static ConfigEntry<float> PowerMechanismRange = null!;


  // generic
  public static ConfigEntry<bool> PowerNetwork_ShowAdditionalPowerInformationByDefault = null!;

  // plates/conduits
  public static ConfigEntry<bool> PowerPlate_ShowStatus = null!;
  public static ConfigEntry<bool> PowerPlate_IgnoreGodModeForEitrDrain = null!;
  public static ConfigEntry<float> PowerPlate_TransferRate = null!;
  public static ConfigEntry<float> PowerPlate_EitrDrainCostPerSecond = null!;
  public static ConfigEntry<float> PowerPlate_EnergyGainPerSecond = null!;

  // power transfer visual effects (charge / drain plates & network transfer arcs)
  public static ConfigEntry<bool> PowerTransferBeam_Enabled = null!;
  public static ConfigEntry<Color> PowerTransferBeam_ChargeColor = null!;
  public static ConfigEntry<Color> PowerTransferBeam_DrainColor = null!;
  public static ConfigEntry<float> PowerTransferBeam_WidthScale = null!;
  public static ConfigEntry<float> PowerTransferBeam_Opacity = null!;

  // sources
  public static ConfigEntry<bool> PowerSource_AllowNearbyFuelingWithEitr = null!;
  public static ConfigEntry<float> PowerSource_FuelCapacity = null!;
  public static ConfigEntry<float> PowerSource_EitrEfficiency = null!;
  public static ConfigEntry<float> PowerSource_BaseFuelEfficiency = null!;
  public static ConfigEntry<float> PowerSource_FuelConsumptionRate = null!;

  public static ConfigEntry<float> PowerSimulationDistanceThreshold = null!;

  // storage
  public static ConfigEntry<float> PowerStorage_Capacity = null!;

  // mechanism
  public static ConfigEntry<MechanismAction> Mechanism_Switch_DefaultAction = null!;

  // consumers & transfers
  public static ConfigEntry<float> PowerConsumer_MaxTransferRatePerSecond = null!;

  // swivels
  public static ConfigEntry<bool> Swivels_DoNotRequirePower { get; set; }
  public static ConfigEntry<float> SwivelPowerDrain = null!;

  // vehicles
  public static ConfigEntry<bool> LandVehicle_DoNotRequirePower { get; set; }
  public static ConfigEntry<float> LandVehicle_PowerDrain = null!;
  public static ConfigEntry<float> LandVehicle_InternalEitrCapacity = null!;
  public static ConfigEntry<float> LandVehicle_EitrCostPerMeter = null!;
  public static ConfigEntry<float> LandVehicle_TurnInPlaceEitrPerDegree = null!;
  public static ConfigEntry<float> LandVehicle_InternalChargeRatePerSecond = null!;

  // vehicle station power (overrides VehicleTools local FabricationConfig when PowerSystem is installed)
  public static ConfigEntry<bool> VehicleStation_EnableSurtlingCorePower = null!;
  public static ConfigEntry<float> VehicleStation_MaxCharge = null!;
  public static ConfigEntry<float> VehicleStation_ChargePerSurtlingCore = null!;
  public static ConfigEntry<bool> VehicleStation_RefundUnspentCoresOnDestroy = null!;

  // shields
  public static ConfigEntry<float> Shield_OverloadCooldownSeconds = null!;
  public static ConfigEntry<float> Shield_GeneratorTransferRatePerSecond = null!;
  public static ConfigEntry<float> Shield_EnergyPerHealthPoint = null!;
  public static ConfigEntry<float> Shield_BaseHealth = null!;
  public static ConfigEntry<float> Shield_HealthPerGeneratorBonus = null!;
  public static ConfigEntry<float> Shield_DomeMinRadius = null!;
  public static ConfigEntry<float> Shield_DomeBaseMaxRadius = null!;
  public static ConfigEntry<float> Shield_DomeRadiusBonusPerGenerator = null!;
  public static ConfigEntry<float> Shield_DomeRadiusBonusPerNearbyEmitter = null!;
  public static ConfigEntry<float> Shield_DomeHardMaxRadius = null!;
  public static ConfigEntry<float> Shield_DomeUpkeepPerMeter = null!;
  public static ConfigEntry<float> Shield_RectangleUpkeepPerSquareMeter = null!;
  public static ConfigEntry<float> Shield_CustomUpkeepPerSquareMeter = null!;
  public static ConfigEntry<PowerShieldAttackMode> Shield_DefaultAttackMode = null!;
  public static ConfigEntry<float> Shield_RemoteMaxRange = null!;
  public static ConfigEntry<bool> Shield_AllowOneWayExit = null!;
  public static ConfigEntry<float> Shield_CustomHullPadding = null!;
  public static ConfigEntry<float> Shield_CustomScanRadius = null!;
  public static ConfigEntry<bool> Shield_UseValheimBubbleMaterialFirst = null!;

  public static LandVehiclePowerConfig GetLandVehiclePowerConfig()
  {
    return new LandVehiclePowerConfig
    {
      RequirePower = !(LandVehicle_DoNotRequirePower?.Value ?? false),
      InternalEitrCapacity = LandVehicle_InternalEitrCapacity?.Value ?? LandVehiclePowerConfig.Default.InternalEitrCapacity,
      EitrCostPerMeter = LandVehicle_EitrCostPerMeter?.Value ?? LandVehiclePowerConfig.Default.EitrCostPerMeter,
      TurnInPlaceEitrPerDegree = LandVehicle_TurnInPlaceEitrPerDegree?.Value ?? LandVehiclePowerConfig.Default.TurnInPlaceEitrPerDegree,
      InternalChargeRatePerSecond = LandVehicle_InternalChargeRatePerSecond?.Value ?? LandVehiclePowerConfig.Default.InternalChargeRatePerSecond,
      InputDeadzone = LandVehiclePowerConfig.Default.InputDeadzone
    };
  }


  public static void UpdatePowerConduits()
  {
    PowerConduitData.RechargeRate = PowerPlate_TransferRate.Value;
    PowerConduitData.EitrRegenCostPerInterval = PowerPlate_EitrDrainCostPerSecond.Value;
    PowerConduitData.EnergyChargePerInterval = PowerPlate_EnergyGainPerSecond.Value;
  }

  public static void UpdatePowerTransferVisuals()
  {
    if (PowerTransferVisualPool.Instance != null)
    {
      PowerTransferVisualPool.Instance.RefreshPresetsFromConfig();
    }
  }

  public static void UpdatePowerRanges()
  {
    PowerSystemComputeData.PowerRangeDefault = PowerMechanismRange.Value;
    PowerSystemComputeData.PowerRangePylonDefault = PowerPylonRange.Value;

    foreach (var pylon in PowerSystemRegistry._pylons)
    {
      pylon.ConnectionRange = PowerPylonRange.Value;
    }
  }

  public void UpdatePowerSources()
  {
    PowerSourceData.FuelConsumptionRateDefault = PowerSource_FuelConsumptionRate.Value;
    PowerSourceData.FuelCapacityDefault = PowerSource_FuelCapacity.Value;

    PowerSourceData.FuelEfficiencyDefault = PowerSource_BaseFuelEfficiency.Value;
    PowerSourceData.EitrFuelEfficiency = PowerSource_EitrEfficiency.Value;

    foreach (var powerSource in PowerSystemRegistry._sources)
    {
      powerSource.BaseFuelEfficiency = PowerSource_BaseFuelEfficiency.Value;
      powerSource.OnPropertiesUpdate();
    }
  }

  public static void UpdatePowerStorages()
  {
    foreach (var powerStorage in PowerSystemRegistry._storages)
    {
      powerStorage.SetEnergy(PowerStorage_Capacity.Value);
    }
  }

  public static void UpdatePowerConsumers()
  {
    PowerConsumerData.PowerConsumerBaseValues.Swivel = SwivelPowerDrain.Value;
    PowerConsumerData.PowerConsumerBaseValues.LandVehicleEngine = LandVehicle_PowerDrain.Value;
    var maxTransferRate = PowerConsumer_MaxTransferRatePerSecond?.Value ?? PowerConsumerData.DefaultMaxTransferRatePerSecond;
    PowerConsumerData.MaxTransferRatePerSecondDefault = maxTransferRate;
    PowerCrossNetworkTransferSimulator.MaxTransferRatePerSecond = maxTransferRate;

    foreach (var powerConsumerData in PowerSystemRegistry._consumers)
    {
      powerConsumerData.MaxTransferRatePerSecond = maxTransferRate;
      powerConsumerData.UpdateBasePowerConsumption();
    }

    OnPowerConsumerConfigUpdated?.Invoke();
    VehiclePowerConfigBridge.RaisePowerConsumerConfigUpdated();
  }

  public static void UpdatePowerShields()
  {
    if (Shield_OverloadCooldownSeconds != null)
      PowerShieldEmitterData.OverloadCooldownSecondsDefault = Shield_OverloadCooldownSeconds.Value;
    if (Shield_GeneratorTransferRatePerSecond != null)
      PowerShieldGeneratorData.TransferRatePerSecondDefault = Shield_GeneratorTransferRatePerSecond.Value;
    if (Shield_EnergyPerHealthPoint != null)
      PowerShieldEmitterData.EnergyPerHealthPointDefault = Shield_EnergyPerHealthPoint.Value;
    if (Shield_BaseHealth != null)
      PowerShieldEmitterData.BaseHealthDefault = Shield_BaseHealth.Value;
    if (Shield_HealthPerGeneratorBonus != null)
      PowerShieldGeneratorData.HealthCapacityBonusDefault = Shield_HealthPerGeneratorBonus.Value;
    if (Shield_DomeMinRadius != null)
      PowerShieldEmitterData.DomeMinRadiusDefault = Shield_DomeMinRadius.Value;
    if (Shield_DomeBaseMaxRadius != null)
      PowerShieldEmitterData.DomeBaseMaxRadiusDefault = Shield_DomeBaseMaxRadius.Value;
    if (Shield_DomeRadiusBonusPerGenerator != null)
    {
      PowerShieldEmitterData.DomeRadiusBonusPerGeneratorDefault = Shield_DomeRadiusBonusPerGenerator.Value;
      PowerShieldGeneratorData.DomeRadiusBonusDefault = Shield_DomeRadiusBonusPerGenerator.Value;
    }
    if (Shield_DomeRadiusBonusPerNearbyEmitter != null)
      PowerShieldEmitterData.DomeRadiusBonusPerNearbyEmitterDefault = Shield_DomeRadiusBonusPerNearbyEmitter.Value;
    if (Shield_DomeHardMaxRadius != null)
      PowerShieldEmitterData.DomeHardMaxRadiusDefault = Shield_DomeHardMaxRadius.Value;
    if (Shield_DomeUpkeepPerMeter != null)
      PowerShieldEmitterData.DomeUpkeepPerMeterDefault = Shield_DomeUpkeepPerMeter.Value;
    if (Shield_RectangleUpkeepPerSquareMeter != null)
      PowerShieldEmitterData.RectangleUpkeepPerSquareMeterDefault = Shield_RectangleUpkeepPerSquareMeter.Value;
    if (Shield_CustomUpkeepPerSquareMeter != null)
      PowerShieldEmitterData.CustomUpkeepPerSquareMeterDefault = Shield_CustomUpkeepPerSquareMeter.Value;
    if (Shield_DefaultAttackMode != null)
      PowerShieldEmitterData.AttackModeDefault = Shield_DefaultAttackMode.Value;

    foreach (var shieldGenerator in PowerSystemRegistry._shieldGenerators)
    {
      shieldGenerator.OnPropertiesUpdate();
    }
  }

  public static event System.Action? OnPowerConsumerConfigUpdated;
  public static event System.Action? OnVehiclePowerConfigUpdated;
  public static event System.Action<bool>? OnSwivelPowerRequirementChanged;

  public static void UpdateVehiclePower()
  {
    OnVehiclePowerConfigUpdated?.Invoke();
    VehiclePowerConfigBridge.ConfigProvider = GetLandVehiclePowerConfig;
    VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider =
      () => Mechanism_Switch_DefaultAction != null ? Mechanism_Switch_DefaultAction.Value : MechanismAction.None;
    VehiclePowerConfigBridge.SwivelEnergyDrainProvider =
      () => SwivelPowerDrain != null ? SwivelPowerDrain.Value : null;
    VehiclePowerConfigBridge.SwivelsRequirePowerProvider =
      () => Swivels_DoNotRequirePower != null ? !Swivels_DoNotRequirePower.Value : null;
    VehiclePowerConfigBridge.StationMaxChargeProvider =
      () => VehicleStation_MaxCharge != null ? VehicleStation_MaxCharge.Value : null;
    VehiclePowerConfigBridge.StationChargePerSurtlingCoreProvider =
      () => VehicleStation_ChargePerSurtlingCore != null ? VehicleStation_ChargePerSurtlingCore.Value : null;
    VehiclePowerConfigBridge.StationEnableSurtlingCorePowerProvider =
      () => VehicleStation_EnableSurtlingCorePower != null ? VehicleStation_EnableSurtlingCorePower.Value : null;
    VehiclePowerConfigBridge.StationRefundCoresOnDestroyProvider =
      () => VehicleStation_RefundUnspentCoresOnDestroy != null ? VehicleStation_RefundUnspentCoresOnDestroy.Value : null;
    VehiclePowerConfigBridge.RaiseVehiclePowerConfigUpdated();
  }

  public const string SectionKey = "PowerSystem";

  public override void OnBindConfig(ConfigFile config)
  {

#if DEBUG
    var acceptableRange = new AcceptableValueRange<float>(0.000001f, 10000f);
#else
    var acceptableRange = new AcceptableValueRange<float>(1f, 100f);
#endif

    PowerPylonRange = config.BindUnique(SectionKey, "PowerPylonRange", 10f, ConfigHelpers.CreateConfigDescription("The power range per power pylon prefab. Large values will make huge networks. Max range is 50. But this could span entire continents as ZDOs are not limited to render distance.", true, false, new AcceptableValueRange<float>(10f, 50f)));
    PowerSimulationDistanceThreshold = config.BindUnique(SectionKey, nameof(PowerSimulationDistanceThreshold), 50f, ConfigHelpers.CreateConfigDescription("The maximum threshold in which to simulate networks. This means if a player or client/peer is nearby the power system will continue to simulate. Keeping this value lower will make running powersystems much faster at the cost of power not running while away from an area.", true, false, new AcceptableValueRange<float>(25f, 10000f)));

    PowerMechanismRange = config.BindUnique(SectionKey, "PowerMechanismRange", 15f, ConfigHelpers.CreateConfigDescription("The power range per mechanism power item. This excludes pylons and is capped at a lower number. These items are meant to be connected to pylons but at higher values could connect together.", true, false, new AcceptableValueRange<float>(4f, 50f)));

    PowerPlate_ShowStatus = config.BindUnique(SectionKey, "PowerDrainPlate_ShowStatus", false, ConfigHelpers.CreateConfigDescription("Shows the power drain activity and tells you what type of plate is being used when hovering over it. This flag will be ignored if the PowerNetwork inspector is enabled which allows viewing all power values.", false, false));
    PowerSource_AllowNearbyFuelingWithEitr = config.BindUnique(SectionKey, "PowerSource_AllowNearbyFuelingWithEitr", false, ConfigHelpers.CreateConfigDescription("This will allow for the player to fuel from chests when interacting with Vehicle sources. This may not be needed with chest mods.", true, false));

    PowerNetwork_ShowAdditionalPowerInformationByDefault = config.BindUnique(SectionKey, "PowerNetwork_ShowAdditionalPowerInformationByDefault", false, ConfigHelpers.CreateConfigDescription("This will show the power network information by default per prefab. This acts as a tutorial. Most power items will have a visual indicator but it may not be clear to players immediately.", false, false));

    PowerPlate_TransferRate = config.BindUnique(SectionKey,
      "PowerPlate_TransferRate", 0.05f,
      ConfigHelpers.CreateConfigDescription(
        "How much eitr energy is charged/drained per time to convert to power system energy units. Eitr energy is renewable but should be considered less refined. To maintain balance keep this at a higher number.",
        true, false,
        new AcceptableValueRange<float>(0.001f, 1f)));

    PowerPlate_EitrDrainCostPerSecond = config.BindUnique(SectionKey,
      nameof(PowerPlate_EitrDrainCostPerSecond), 10f,
      ConfigHelpers.CreateConfigDescription(
        "The amount of player eitr that is required per second to power a system.",
        true, false,
        acceptableRange));
    PowerPlate_EnergyGainPerSecond = config.BindUnique(SectionKey,
      nameof(PowerPlate_EnergyGainPerSecond), 1f,
      ConfigHelpers.CreateConfigDescription(
        "The amount of energy gained when draining player eitr per second.",
        true, false,
        acceptableRange));

    // sources
    PowerSource_FuelCapacity = config.BindUnique(SectionKey,
      "PowerSourceFuelCapacity", 100f,
      ConfigHelpers.CreateConfigDescription(
        "The maximum amount of fuel a power source can hold.",
        true, false,
        new AcceptableValueRange<float>(1f, 1000f)));
    PowerSource_BaseFuelEfficiency = config.BindUnique(SectionKey,
      "PowerSource_BaseEfficiency", 1f,
      ConfigHelpers.CreateConfigDescription(
        "The base efficiency of all fuel. This can be used to tweak all fuels and keep them scaling.",
        true, false,
        new AcceptableValueRange<float>(1f, 10f)));
    PowerSource_EitrEfficiency = config.BindUnique(SectionKey,
      "PowerSource_EitrEfficiency", 10f,
      ConfigHelpers.CreateConfigDescription(
        "The efficiency of Eitr as fuel. IE 1 eitr turns into X fuel. This will be used for balancing with other fuel types if more fuel types are added.",
        true, false,
        new AcceptableValueRange<float>(1f, 1000f)));
    PowerSource_FuelConsumptionRate = config.BindUnique(SectionKey,
      "PowerSource_FuelConsumptionRate", 0.1f,
      ConfigHelpers.CreateConfigDescription(
        "The amount of fuel consumed per physics update tick at full power output by a power source.",
        true, false,
        new AcceptableValueRange<float>(0.0001f, 100f)));

    // storage
    PowerStorage_Capacity = config.BindUnique(SectionKey,
      "PowerStorageCapacity", 800f,
      ConfigHelpers.CreateConfigDescription(
        "The maximum amount of energy a power storage unit can hold.",
        true, false,
        new AcceptableValueRange<float>(10f, 2000f)));

    LandVehicle_DoNotRequirePower = config.BindUnique(SectionKey,
      "LandVehicle_DoNotRequirePower", false,
      ConfigHelpers.CreateConfigDescription(
        $"Allows for free usage of land-vehicles without power system. Very unbalanced.",
        true));

    Swivels_DoNotRequirePower = config.BindUnique(SectionKey, "Swivels_DoNotRequirePower",
      false,
      ConfigHelpers.CreateConfigDescription(
        "Allows you to use swivels without the vehicle power system.",
        true));

    LandVehicle_PowerDrain = config.BindUnique(SectionKey,
      "LandVehicle_PowerDrain", 1f,
      ConfigHelpers.CreateConfigDescription(
        $"How much power (watts) is consumed by a LandVehicle per second. This is a base value. Each additional mode will ramp up power. Applies only if {LandVehicle_DoNotRequirePower.Definition.Key} is false.",
        true, false,
        new AcceptableValueRange<float>(0f, 100f)));

    PowerConsumer_MaxTransferRatePerSecond = config.BindUnique(SectionKey,
      nameof(PowerConsumer_MaxTransferRatePerSecond), PowerConsumerData.DefaultMaxTransferRatePerSecond,
      ConfigHelpers.CreateConfigDescription(
        "Maximum Eitr energy per second that a power consumer or vehicle transfer link can draw from a power network so transfers are gradual rather than instant.",
        true, false,
        new AcceptableValueRange<float>(0.1f, 500f)));

    LandVehicle_InternalEitrCapacity = config.BindUnique(SectionKey,
      nameof(LandVehicle_InternalEitrCapacity), LandVehiclePowerConfig.DefaultInternalEitrCapacity,
      ConfigHelpers.CreateConfigDescription(
        "Internal Eitr buffer capacity built into every LandVehicle (onboard PowerStorage pieces add optional extra capacity).",
        true, false,
        new AcceptableValueRange<float>(0f, 10000f)));

    LandVehicle_EitrCostPerMeter = config.BindUnique(SectionKey,
      nameof(LandVehicle_EitrCostPerMeter), 0.05f,
      ConfigHelpers.CreateConfigDescription(
        "Eitr consumed per meter driven by a LandVehicle while applying movement input (coasting/idle costs 0).",
        true, false,
        new AcceptableValueRange<float>(0f, 10f)));

    LandVehicle_TurnInPlaceEitrPerDegree = config.BindUnique(SectionKey,
      nameof(LandVehicle_TurnInPlaceEitrPerDegree), 0.002f,
      ConfigHelpers.CreateConfigDescription(
        "Eitr consumed per degree rotated while turning a LandVehicle in place.",
        true, false,
        new AcceptableValueRange<float>(0f, 1f)));

    LandVehicle_InternalChargeRatePerSecond = config.BindUnique(SectionKey,
      nameof(LandVehicle_InternalChargeRatePerSecond), LandVehiclePowerConfig.DefaultInternalChargeRatePerSecond,
      ConfigHelpers.CreateConfigDescription(
        "Maximum Eitr per second transferred from onboard PowerSource generators or storage into a LandVehicle's internal Eitr buffer.",
        true, false,
        new AcceptableValueRange<float>(0f, 500f)));

    SwivelPowerDrain = config.BindUnique(SectionKey,
      "SwivelPowerDrain", 1f,
      ConfigHelpers.CreateConfigDescription(
        $"How much power (watts) is consumed by a Swivel per second. Swivels have 1 power mode but swivel lerp speed will affect power cost. Applies only if {Swivels_DoNotRequirePower.Definition.Key} is false.",
        true, false,
        new AcceptableValueRange<float>(0f, 100f)));

    Mechanism_Switch_DefaultAction = config.BindUnique(SectionKey,
      "Mechanism_Switch_DefaultAction", MechanismAction.None,
      ConfigHelpers.CreateConfigDescription("Default action of the mechanism switch. Defaults to None (Disabled) so accidental clicks do not open menus."));

    PowerPlate_IgnoreGodModeForEitrDrain = config.BindUnique(SectionKey,
      "PowerPlate_IgnoreGodModeForEitrDrain", false,
      ConfigHelpers.CreateConfigDescription("If enabled, Eitr Drain Plates will still drain Eitr from players even while God Mode is active."));

    PowerTransferBeam_Enabled = config.BindUnique(SectionKey,
      "PowerTransferBeam_Enabled", true,
      ConfigHelpers.CreateConfigDescription(
        "Enable or disable power transfer beam VFX for charge/drain plates and cross-network power transfers.",
        false, false));

    PowerTransferBeam_ChargeColor = config.BindUnique(SectionKey,
      "PowerTransferBeam_ChargeColor", EitrTransferBeamConfig.DefaultPowerTransferColor,
      ConfigHelpers.CreateConfigDescription(
        "Customizable tint color for Power Charge Plate and vehicle-charging power transfer beams.",
        false, false));

    PowerTransferBeam_DrainColor = config.BindUnique(SectionKey,
      "PowerTransferBeam_DrainColor", EitrTransferBeamConfig.DefaultPowerTransferColor,
      ConfigHelpers.CreateConfigDescription(
        "Customizable tint color for Eitr Drain Plate and vehicle-draining power transfer beams. Defaults to match the Charge Plate color.",
        false, false));

    PowerTransferBeam_WidthScale = config.BindUnique(SectionKey,
      "PowerTransferBeam_WidthScale", 1.0f,
      ConfigHelpers.CreateConfigDescription(
        "Width multiplier for power transfer beams (charge/drain plates and cross-network power transfers).",
        false, false,
        new AcceptableValueRange<float>(0.1f, 3.0f)));

    PowerTransferBeam_Opacity = config.BindUnique(SectionKey,
      "PowerTransferBeam_Opacity", 1.0f,
      ConfigHelpers.CreateConfigDescription(
        "Opacity multiplier for power transfer beams (lower = more translucent).",
        false, false,
        new AcceptableValueRange<float>(0.05f, 1.0f)));

    VehicleStation_EnableSurtlingCorePower = config.BindUnique(SectionKey,
      "VehicleStation_EnableSurtlingCorePower", true,
      ConfigHelpers.CreateConfigDescription(
        "Overrides VehicleTools local setting when PowerSystem is installed: allow charging Vehicle Stations with Surtling Cores as off-grid backup power.",
        true, false));

    VehicleStation_MaxCharge = config.BindUnique(SectionKey,
      "VehicleStation_MaxCharge", 100f,
      ConfigHelpers.CreateConfigDescription(
        "Overrides VehicleTools local setting when PowerSystem is installed: maximum local Surtling Core charge stored in a Vehicle Station.",
        true, false,
        new AcceptableValueRange<float>(10f, 5000f)));

    VehicleStation_ChargePerSurtlingCore = config.BindUnique(SectionKey,
      "VehicleStation_ChargePerSurtlingCore", 50f,
      ConfigHelpers.CreateConfigDescription(
        "Overrides VehicleTools local setting when PowerSystem is installed: amount of local station power added by each Surtling Core.",
        true, false,
        new AcceptableValueRange<float>(10f, 1000f)));

    VehicleStation_RefundUnspentCoresOnDestroy = config.BindUnique(SectionKey,
      "VehicleStation_RefundUnspentCoresOnDestroy", true,
      ConfigHelpers.CreateConfigDescription(
        "Overrides VehicleTools local setting when PowerSystem is installed: drop unspent whole Surtling Cores when a Vehicle Station is destroyed/dismantled.",
        true, false));

    // shields
    Shield_OverloadCooldownSeconds = config.BindUnique(SectionKey,
      nameof(Shield_OverloadCooldownSeconds), PowerShieldEmitterData.DefaultOverloadCooldownSeconds,
      ConfigHelpers.CreateConfigDescription(
        "Cooldown duration in seconds after a shield is overwhelmed/destroyed. Broken shields cannot re-deploy or drain power until cooled down (default 300s = 5 minutes).",
        true, false,
        new AcceptableValueRange<float>(5f, 3600f)));

    Shield_GeneratorTransferRatePerSecond = config.BindUnique(SectionKey,
      nameof(Shield_GeneratorTransferRatePerSecond), PowerShieldGeneratorData.DefaultTransferRatePerSecond,
      ConfigHelpers.CreateConfigDescription(
        "Maximum Eitr energy per second each Shield Generator can transfer into connected shields. Fewer Shield Generators mean shields are easier to overwhelm.",
        true, false,
        new AcceptableValueRange<float>(1f, 500f)));

    Shield_EnergyPerHealthPoint = config.BindUnique(SectionKey,
      nameof(Shield_EnergyPerHealthPoint), PowerShieldEmitterData.DefaultEnergyPerHealthPoint,
      ConfigHelpers.CreateConfigDescription(
        "Eitr energy required to regenerate 1 point of shield integrity.",
        true, false,
        new AcceptableValueRange<float>(0.01f, 20f)));

    Shield_BaseHealth = config.BindUnique(SectionKey,
      nameof(Shield_BaseHealth), PowerShieldEmitterData.DefaultBaseHealth,
      ConfigHelpers.CreateConfigDescription(
        "Base shield integrity buffer before size and connected Shield Generator bonuses.",
        true, false,
        new AcceptableValueRange<float>(50f, 20000f)));

    Shield_HealthPerGeneratorBonus = config.BindUnique(SectionKey,
      nameof(Shield_HealthPerGeneratorBonus), PowerShieldGeneratorData.DefaultHealthCapacityBonus,
      ConfigHelpers.CreateConfigDescription(
        "Additional base shield integrity granted by each connected Shield Generator.",
        true, false,
        new AcceptableValueRange<float>(0f, 5000f)));

    Shield_DomeMinRadius = config.BindUnique(SectionKey,
      nameof(Shield_DomeMinRadius), PowerShieldEmitterData.DefaultDomeMinRadius,
      ConfigHelpers.CreateConfigDescription(
        "Minimum radius in meters for Dome Shield Emitters.",
        true, false,
        new AcceptableValueRange<float>(2f, 20f)));

    Shield_DomeBaseMaxRadius = config.BindUnique(SectionKey,
      nameof(Shield_DomeBaseMaxRadius), PowerShieldEmitterData.DefaultDomeBaseMaxRadius,
      ConfigHelpers.CreateConfigDescription(
        "Base maximum radius in meters for a single Dome Shield Emitter before nearby shield/generator bonuses.",
        true, false,
        new AcceptableValueRange<float>(4f, 60f)));

    Shield_DomeRadiusBonusPerGenerator = config.BindUnique(SectionKey,
      nameof(Shield_DomeRadiusBonusPerGenerator), PowerShieldEmitterData.DefaultDomeRadiusBonusPerGenerator,
      ConfigHelpers.CreateConfigDescription(
        "Extra maximum dome radius in meters added by each connected Shield Generator.",
        true, false,
        new AcceptableValueRange<float>(0f, 25f)));

    Shield_DomeRadiusBonusPerNearbyEmitter = config.BindUnique(SectionKey,
      nameof(Shield_DomeRadiusBonusPerNearbyEmitter), PowerShieldEmitterData.DefaultDomeRadiusBonusPerNearbyEmitter,
      ConfigHelpers.CreateConfigDescription(
        "Extra maximum dome radius in meters added by each nearby active shield emitter.",
        true, false,
        new AcceptableValueRange<float>(0f, 20f)));

    Shield_DomeHardMaxRadius = config.BindUnique(SectionKey,
      nameof(Shield_DomeHardMaxRadius), PowerShieldEmitterData.DefaultDomeHardMaxRadius,
      ConfigHelpers.CreateConfigDescription(
        "Absolute maximum radius in meters allowed for any Dome Shield Emitter.",
        true, false,
        new AcceptableValueRange<float>(10f, 150f)));

    Shield_DomeUpkeepPerMeter = config.BindUnique(SectionKey,
      nameof(Shield_DomeUpkeepPerMeter), PowerShieldEmitterData.DefaultDomeUpkeepPerMeter,
      ConfigHelpers.CreateConfigDescription(
        "Continuous Eitr upkeep per second per meter of Dome Shield radius.",
        true, false,
        new AcceptableValueRange<float>(0f, 20f)));

    Shield_RectangleUpkeepPerSquareMeter = config.BindUnique(SectionKey,
      nameof(Shield_RectangleUpkeepPerSquareMeter), PowerShieldEmitterData.DefaultRectangleUpkeepPerSquareMeter,
      ConfigHelpers.CreateConfigDescription(
        "Continuous Eitr upkeep per second per square meter of Rectangular (4x4 / 8x8) Shield panels.",
        true, false,
        new AcceptableValueRange<float>(0f, 10f)));

    Shield_CustomUpkeepPerSquareMeter = config.BindUnique(SectionKey,
      nameof(Shield_CustomUpkeepPerSquareMeter), PowerShieldEmitterData.DefaultCustomUpkeepPerSquareMeter,
      ConfigHelpers.CreateConfigDescription(
        "Continuous Eitr upkeep per second per square meter of Custom Convex Hull shield surface area.",
        true, false,
        new AcceptableValueRange<float>(0f, 10f)));

    Shield_DefaultAttackMode = config.BindUnique(SectionKey,
      nameof(Shield_DefaultAttackMode), PowerShieldAttackMode.BlockBothSides,
      ConfigHelpers.CreateConfigDescription(
        "Default combat attack rule for newly placed shields: BlockBothSides blocks all attacks; AllowInteriorAttacks lets defenders attack outward through the shield.",
        true, false));

    Shield_RemoteMaxRange = config.BindUnique(SectionKey,
      nameof(Shield_RemoteMaxRange), PowerShieldRemoteService.DefaultMaxRange,
      ConfigHelpers.CreateConfigDescription(
        "Maximum range in meters at which the handheld Shield Remote can toggle shields on its bound channel.",
        true, false,
        new AcceptableValueRange<float>(10f, 500f)));

    Shield_AllowOneWayExit = config.BindUnique(SectionKey,
      nameof(Shield_AllowOneWayExit), true,
      ConfigHelpers.CreateConfigDescription(
        "When enabled, players inside a physical shield may exit outward, but cannot re-enter without turning off the shield via a Shield Remote.",
        true, false));

    Shield_CustomHullPadding = config.BindUnique(SectionKey,
      nameof(Shield_CustomHullPadding), 1.25f,
      ConfigHelpers.CreateConfigDescription(
        "Outward padding in meters applied when generating Custom Convex Hull shield barriers.",
        true, false,
        new AcceptableValueRange<float>(0.25f, 8f)));

    Shield_CustomScanRadius = config.BindUnique(SectionKey,
      nameof(Shield_CustomScanRadius), PowerShieldEmitterData.DefaultCustomScanRadius,
      ConfigHelpers.CreateConfigDescription(
        "Default scan radius in meters used by standalone Custom Shield Emitters to wrap nearby base structures in a convex hull.",
        true, false,
        new AcceptableValueRange<float>(4f, 64f)));

    Shield_UseValheimBubbleMaterialFirst = config.BindUnique(SectionKey,
      nameof(Shield_UseValheimBubbleMaterialFirst), true,
      ConfigHelpers.CreateConfigDescription(
        "Prefer Valheim's native shield bubble material when available, falling back to the custom adaptive PowerShield shader.",
        false, false));

    PowerMechanismRange.SettingChanged += (sender, args) => UpdatePowerRanges();
    PowerPylonRange.SettingChanged += (sender, args) => UpdatePowerRanges();

    //sources
    PowerSource_FuelCapacity.SettingChanged += (sender, args) => UpdatePowerSources();
    PowerSource_BaseFuelEfficiency.SettingChanged += (sender, args) => UpdatePowerSources();
    PowerSource_EitrEfficiency.SettingChanged += (sender, args) => UpdatePowerSources();
    PowerSource_FuelConsumptionRate.SettingChanged += (sender, args) => UpdatePowerSources();
    // storages
    PowerStorage_Capacity.SettingChanged += (sender, args) => UpdatePowerSources();

    // consumers (swivels, vehicles)
    PowerConsumer_MaxTransferRatePerSecond.SettingChanged += (sender, args) => UpdatePowerConsumers();
    SwivelPowerDrain.SettingChanged += (sender, args) => UpdatePowerConsumers();
    LandVehicle_PowerDrain.SettingChanged += (sender, args) => UpdatePowerConsumers();

    OnSwivelPowerRequirementChanged?.Invoke(!Swivels_DoNotRequirePower.Value);
    VehiclePowerConfigBridge.RaiseSwivelPowerRequirementChanged(!Swivels_DoNotRequirePower.Value);
    Swivels_DoNotRequirePower.SettingChanged += (sender, args) =>
    {
      OnSwivelPowerRequirementChanged?.Invoke(!Swivels_DoNotRequirePower.Value);
      VehiclePowerConfigBridge.RaiseSwivelPowerRequirementChanged(!Swivels_DoNotRequirePower.Value);
    };


    PowerNetwork_ShowAdditionalPowerInformationByDefault.SettingChanged += (sender, args) =>
    {
      PowerNetworkController.CanShowNetworkData = PowerNetwork_ShowAdditionalPowerInformationByDefault.Value;
    };

    PowerNetworkController.CanShowNetworkData = PowerNetwork_ShowAdditionalPowerInformationByDefault.Value;


    // conduits
    PowerPlate_EnergyGainPerSecond.SettingChanged += (sender, args) => UpdatePowerConduits();
    PowerPlate_EitrDrainCostPerSecond.SettingChanged += (sender, args) => UpdatePowerConduits();
    PowerPlate_TransferRate.SettingChanged += (sender, args) => UpdatePowerConduits();

    // power transfer beam visuals
    PowerTransferBeam_ChargeColor.SettingChanged += (_, _) => UpdatePowerTransferVisuals();
    PowerTransferBeam_DrainColor.SettingChanged += (_, _) => UpdatePowerTransferVisuals();
    PowerTransferBeam_WidthScale.SettingChanged += (_, _) => UpdatePowerTransferVisuals();
    PowerTransferBeam_Opacity.SettingChanged += (_, _) => UpdatePowerTransferVisuals();

    OnVehiclePowerConfigUpdated?.Invoke();
    VehiclePowerConfigBridge.ConfigProvider = GetLandVehiclePowerConfig;
    VehiclePowerConfigBridge.MechanismSwitchDefaultActionProvider =
      () => Mechanism_Switch_DefaultAction != null ? Mechanism_Switch_DefaultAction.Value : MechanismAction.None;
    VehiclePowerConfigBridge.SwivelEnergyDrainProvider =
      () => SwivelPowerDrain != null ? SwivelPowerDrain.Value : null;
    VehiclePowerConfigBridge.SwivelsRequirePowerProvider =
      () => Swivels_DoNotRequirePower != null ? !Swivels_DoNotRequirePower.Value : null;
    VehiclePowerConfigBridge.StationMaxChargeProvider =
      () => VehicleStation_MaxCharge != null ? VehicleStation_MaxCharge.Value : null;
    VehiclePowerConfigBridge.StationChargePerSurtlingCoreProvider =
      () => VehicleStation_ChargePerSurtlingCore != null ? VehicleStation_ChargePerSurtlingCore.Value : null;
    VehiclePowerConfigBridge.StationEnableSurtlingCorePowerProvider =
      () => VehicleStation_EnableSurtlingCorePower != null ? VehicleStation_EnableSurtlingCorePower.Value : null;
    VehiclePowerConfigBridge.StationRefundCoresOnDestroyProvider =
      () => VehicleStation_RefundUnspentCoresOnDestroy != null ? VehicleStation_RefundUnspentCoresOnDestroy.Value : null;
    VehiclePowerConfigBridge.RaiseVehiclePowerConfigUpdated();

    // trigger synchronous updates
    UpdatePowerRanges();
    UpdatePowerSources();
    UpdatePowerStorages();
    UpdatePowerConduits();
    UpdatePowerConsumers();
    UpdatePowerShields();

    Shield_OverloadCooldownSeconds.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_GeneratorTransferRatePerSecond.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_EnergyPerHealthPoint.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_BaseHealth.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_HealthPerGeneratorBonus.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_DomeMinRadius.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_DomeBaseMaxRadius.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_DomeRadiusBonusPerGenerator.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_DomeRadiusBonusPerNearbyEmitter.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_DomeHardMaxRadius.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_DomeUpkeepPerMeter.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_RectangleUpkeepPerSquareMeter.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_CustomUpkeepPerSquareMeter.SettingChanged += (_, _) => UpdatePowerShields();
    Shield_DefaultAttackMode.SettingChanged += (_, _) => UpdatePowerShields();
  }
}