using PowerSystem.Integrations;
using PowerSystem.Enums;
using PowerSystem.Config;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;

namespace ValheimVehicles.Tests.Config;

[TestFixture]
public class PowerSystemConfigTests
{
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private PowerSystemConfig _powerConfig = null!;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_power_config_test_{Guid.NewGuid():N}.cfg");
    File.WriteAllText(_tempConfigPath, $"[{PowerSystemConfig.SectionKey}]\nMechanism_Switch_DefaultAction = CommandsHud\n");
    _configFile = new ConfigFile(_tempConfigPath, false);
    _powerConfig = new PowerSystemConfig();
    _powerConfig.OnBindConfig(_configFile);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    PowerConsumerData.MaxTransferRatePerSecondDefault = PowerConsumerData.DefaultMaxTransferRatePerSecond;
    PowerCrossNetworkTransferSimulator.MaxTransferRatePerSecond = PowerCrossNetworkTransferSimulator.DefaultTransferRatePerSecond;
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
  }

  [Test]
  public void OnBindConfig_DefaultsLandVehicleBuiltInCapacityTo50AndTransferRatesTo5()
  {
    Assert.That(PowerSystemConfig.LandVehicle_InternalEitrCapacity.Value, Is.EqualTo(50f));
    Assert.That(PowerSystemConfig.LandVehicle_InternalChargeRatePerSecond.Value, Is.EqualTo(5f));
    Assert.That(PowerSystemConfig.PowerConsumer_MaxTransferRatePerSecond.Value, Is.EqualTo(5f));

      var landCfg = PowerSystemConfig.GetLandVehiclePowerConfig();
      Assert.That(landCfg.InternalEitrCapacity, Is.EqualTo(50f));
      Assert.That(landCfg.InternalChargeRatePerSecond, Is.EqualTo(5f));
      Assert.That(landCfg.RequirePower, Is.True);
    }

  [Test]
  public void OnBindConfig_IgnoresLegacyCommandsHudDefault_AndDefaultsMechanismSwitchToNone()
  {
    Assert.That(PowerSystemConfig.Mechanism_Switch_DefaultAction.Definition.Key, Is.EqualTo("Mechanism_Switch_DefaultAction_v2"));
    Assert.That(PowerSystemConfig.Mechanism_Switch_DefaultAction.Value, Is.EqualTo(MechanismAction.None));
    Assert.That(global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.MechanismSwitchDefaultAction, Is.EqualTo(MechanismAction.None));
  }

    [Test]
    public void OnBindConfig_DefaultsPowerTransferBeamColorsToMatchChargePlate_AndAppliesOverrides()
    {
      Assert.That(PowerSystemConfig.PowerTransferBeam_Enabled.Value, Is.True);
      Assert.That(PowerSystemConfig.PowerTransferBeam_ChargeColor.Value,
        Is.EqualTo(EitrTransferBeamConfig.DefaultPowerTransferColor));
      Assert.That(PowerSystemConfig.PowerTransferBeam_DrainColor.Value,
        Is.EqualTo(PowerSystemConfig.PowerTransferBeam_ChargeColor.Value));
      Assert.That(PowerSystemConfig.PowerTransferBeam_WidthScale.Value, Is.EqualTo(1.0f));
      Assert.That(PowerSystemConfig.PowerTransferBeam_Opacity.Value, Is.EqualTo(1.0f));

      var defaultCharge = PowerTransferVisualPool.BuildConfiguredPreset(isChargingVehicle: true);
      var defaultDrain = PowerTransferVisualPool.BuildConfiguredPreset(isChargingVehicle: false);
      Assert.That(defaultDrain.Color, Is.EqualTo(defaultCharge.Color));

      var customChargeColor = new Color(0.1f, 0.2f, 0.9f, 0.8f);
      var customDrainColor = new Color(0.9f, 0.3f, 0.1f, 0.75f);
      try
      {
        PowerSystemConfig.PowerTransferBeam_ChargeColor.Value = customChargeColor;
        PowerSystemConfig.PowerTransferBeam_DrainColor.Value = customDrainColor;
        PowerSystemConfig.PowerTransferBeam_WidthScale.Value = 1.5f;
        PowerSystemConfig.PowerTransferBeam_Opacity.Value = 0.5f;

        var customCharge = PowerTransferVisualPool.BuildConfiguredPreset(isChargingVehicle: true);
        var customDrain = PowerTransferVisualPool.BuildConfiguredPreset(isChargingVehicle: false);

        Assert.That(customCharge.Color, Is.EqualTo(customChargeColor));
        Assert.That(customDrain.Color, Is.EqualTo(customDrainColor));
        Assert.That(customCharge.StartWidth, Is.EqualTo(EitrTransferBeamConfig.CreatePowerChargePreset().StartWidth * 1.5f).Within(0.001f));
        Assert.That(customDrain.CoreOpacity, Is.EqualTo(EitrTransferBeamConfig.CreatePowerDrainPreset().CoreOpacity * 0.5f).Within(0.001f));
      }
      finally
      {
        PowerSystemConfig.PowerTransferBeam_ChargeColor.Value = EitrTransferBeamConfig.DefaultPowerTransferColor;
        PowerSystemConfig.PowerTransferBeam_DrainColor.Value = EitrTransferBeamConfig.DefaultPowerTransferColor;
        PowerSystemConfig.PowerTransferBeam_WidthScale.Value = 1.0f;
        PowerSystemConfig.PowerTransferBeam_Opacity.Value = 1.0f;
      }
    }

  [Test]
  public void UpdateHelpers_PropagateTransferRateAndConfigSettings()
  {
    var flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    var pylons = (List<PowerPylonData>)typeof(PowerSystemRegistry).GetField("_pylons", flags)!.GetValue(null)!;
    var sources = (List<PowerSourceData>)typeof(PowerSystemRegistry).GetField("_sources", flags)!.GetValue(null)!;
    var storages = (List<PowerStorageData>)typeof(PowerSystemRegistry).GetField("_storages", flags)!.GetValue(null)!;
    var consumers = (List<PowerConsumerData>)typeof(PowerSystemRegistry).GetField("_consumers", flags)!.GetValue(null)!;

    var pylon = new PowerPylonData();
    var source = new PowerSourceData();
    var storage = new PowerStorageData { Energy = 0f, EnergyCapacity = 1000f };
    var consumer = new PowerConsumerData { PrefabHash = PrefabNameHashes.Mechanism_Power_Consumer_LandVehicle };

    pylons.Add(pylon);
    sources.Add(source);
    storages.Add(storage);
    consumers.Add(consumer);

    try
    {
      PowerSystemConfig.PowerConsumer_MaxTransferRatePerSecond.Value = 7.5f;
      PowerSystemConfig.UpdatePowerConsumers();

      Assert.That(PowerConsumerData.MaxTransferRatePerSecondDefault, Is.EqualTo(7.5f).Within(0.001f));
      Assert.That(PowerCrossNetworkTransferSimulator.MaxTransferRatePerSecond, Is.EqualTo(7.5f).Within(0.001f));
      Assert.That(consumer.MaxTransferRatePerSecond, Is.EqualTo(7.5f).Within(0.001f));

      // Restore default and exercise remaining config sync helpers against registered nodes
      PowerSystemConfig.PowerConsumer_MaxTransferRatePerSecond.Value = PowerConsumerData.DefaultMaxTransferRatePerSecond;
      PowerSystemConfig.UpdatePowerConsumers();
      PowerSystemConfig.UpdatePowerConduits();
      PowerSystemConfig.UpdatePowerRanges();
      _powerConfig.UpdatePowerSources();
      PowerSystemConfig.UpdatePowerStorages();
      PowerSystemConfig.UpdateVehiclePower();

      Assert.That(PowerConsumerData.MaxTransferRatePerSecondDefault, Is.EqualTo(5f).Within(0.001f));
      Assert.That(PowerCrossNetworkTransferSimulator.MaxTransferRatePerSecond, Is.EqualTo(5f).Within(0.001f));
      Assert.That(consumer.MaxTransferRatePerSecond, Is.EqualTo(5f).Within(0.001f));
      Assert.That(pylon.ConnectionRange, Is.EqualTo(PowerSystemConfig.PowerPylonRange.Value).Within(0.001f));
      Assert.That(source.BaseFuelEfficiency, Is.EqualTo(PowerSystemConfig.PowerSource_BaseFuelEfficiency.Value).Within(0.001f));
      Assert.That(storage.Energy, Is.EqualTo(PowerSystemConfig.PowerStorage_Capacity.Value).Within(0.001f));
    }
    finally
    {
      pylons.Remove(pylon);
      sources.Remove(source);
      storages.Remove(storage);
      consumers.Remove(consumer);
    }
  }

  [Test]
  public void PowerNetworkControllerIntegration_ClampTransferDeltaTimeAndHealthStatus()
  {
    Assert.That(PowerNetworkControllerIntegration.ClampCrossNetworkTransferDeltaTime(float.NaN), Is.EqualTo(0f));
    Assert.That(PowerNetworkControllerIntegration.ClampCrossNetworkTransferDeltaTime(float.PositiveInfinity), Is.EqualTo(0f));
    Assert.That(PowerNetworkControllerIntegration.ClampCrossNetworkTransferDeltaTime(-2f), Is.EqualTo(0f));
    Assert.That(PowerNetworkControllerIntegration.ClampCrossNetworkTransferDeltaTime(1.5f), Is.EqualTo(1.5f).Within(0.001f));
    Assert.That(PowerNetworkControllerIntegration.ClampCrossNetworkTransferDeltaTime(30f), Is.EqualTo(5f).Within(0.001f));

    var status = string.Empty;
    var poweredOrInactive = 0;
    var inactiveDemanding = 0;

    PowerNetworkControllerIntegration.GetNetworkHealthStatusEnumeration(null, ref status, ref poweredOrInactive, ref inactiveDemanding);
    Assert.That(status, Is.EqualTo(global::Zolantris.ModUtils.Power.PowerLocalization.Localize(
      global::Zolantris.ModUtils.Power.PowerLocalization.Key_NetworkFullPower, "Full Power")));

    var inactiveConsumer = new PowerConsumerData { IsDemanding = true };
    inactiveConsumer.SetActive(false);
    PowerNetworkControllerIntegration.GetNetworkHealthStatusEnumeration(inactiveConsumer, ref status, ref poweredOrInactive, ref inactiveDemanding);
    Assert.That(poweredOrInactive, Is.EqualTo(1));

    var activeConsumer = new PowerConsumerData { IsDemanding = true };
    activeConsumer.SetActive(true);
    PowerNetworkControllerIntegration.GetNetworkHealthStatusEnumeration(activeConsumer, ref status, ref poweredOrInactive, ref inactiveDemanding);
    Assert.That(inactiveDemanding, Is.EqualTo(1));
    Assert.That(status, Is.EqualTo(global::Zolantris.ModUtils.Power.PowerLocalization.Localize(
      global::Zolantris.ModUtils.Power.PowerLocalization.Key_NetworkPartialPower, "Partial Power")));

    poweredOrInactive = 0;
    inactiveDemanding = 0;
    PowerNetworkControllerIntegration.GetNetworkHealthStatusEnumeration(activeConsumer, ref status, ref poweredOrInactive, ref inactiveDemanding);
    Assert.That(status, Is.EqualTo(global::Zolantris.ModUtils.Power.PowerLocalization.Localize(
      global::Zolantris.ModUtils.Power.PowerLocalization.Key_NetworkLowPower, "Low Power")));

    // Exercise RecordNetworkDemandHistory with consumer, charge conduit, and drain conduit
    const string testNetId = "power_test_history_net";
    try
    {
      var simData = new PowerSimulationData { NetworkId = testNetId, DeltaTime = 1f };
      simData.Storages.Add(new PowerStorageData { Energy = 50f, EnergyCapacity = 100f });
      simData.Consumers.Add(new PowerConsumerData { IsDemanding = true });

      var chargeConduit = new PowerConduitData { Mode = PowerConduitMode.Charge };
      chargeConduit.PlayerPeerToData[1L] = new PowerConduitData.PlayerEitrData(1L, 10f, 100f, chargeConduit);
      simData.Conduits.Add(chargeConduit);

      var drainConduit = new PowerConduitData { Mode = PowerConduitMode.Drain };
      drainConduit.PlayerPeerToData[2L] = new PowerConduitData.PlayerEitrData(2L, 80f, 100f, drainConduit);
      simData.Conduits.Add(drainConduit);

      PowerNetworkControllerIntegration.RecordNetworkDemandHistory(testNetId, simData, nowSeconds: 100f);

      var entries = new List<PowerDemandHistoryEntry>();
      var count = PowerNetworkDemandHistoryStore.GetRecentEntries(testNetId, 100f, entries);
      Assert.That(count, Is.EqualTo(3));
      Assert.That(entries.Count, Is.EqualTo(3));
    }
    finally
    {
      PowerNetworkDemandHistoryStore.RemoveNetwork(testNetId);
    }
  }
}
