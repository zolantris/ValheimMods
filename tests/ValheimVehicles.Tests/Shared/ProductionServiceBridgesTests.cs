using PowerSystem.Config;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
[NonParallelizable]
public class ProductionServiceBridgesTests
{
  private sealed class SpySwivelComponent : SwivelComponent
  {
    public int BasePowerCalls { get; private set; }
    public int ConsumerUpdateCalls { get; private set; }

    public override void UpdateBasePowerConsumption()
    {
      BasePowerCalls++;
      base.UpdateBasePowerConsumption();
    }

    public override void UpdatePowerConsumer()
    {
      ConsumerUpdateCalls++;
      base.UpdatePowerConsumer();
    }
  }

  private string _tempConfigPath = string.Empty;

  [SetUp]
  public void SetUp()
  {
    LogisticsBridgeRegistry.Reset();
    WaterZoneServiceRegistry.Reset();
    SwivelPowerConfigSync.Unsubscribe();
  }

  [TearDown]
  public void TearDown()
  {
    LogisticsBridgeRegistry.Reset();
    WaterZoneServiceRegistry.Reset();
    SwivelPowerConfigSync.Unsubscribe();
    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      File.Delete(_tempConfigPath);
    }
  }

  [Test]
  public void WaterZoneServiceImpl_GuardsInvalidInputsAndDelegatesQueries()
  {
    var service = new WaterZoneServiceImpl(
      pos => pos.y < 0f,
      id => id == 42);

    WaterZoneServiceRegistry.Register(service);
    Assert.That(WaterZoneServiceRegistry.IsUnderwaterModuleActive, Is.True);

    Assert.That(service.IsPositionInDryWaterZone(new Vector3(float.NaN, 0f, 0f)), Is.False);
    Assert.That(service.IsPositionInDryWaterZone(new Vector3(0f, -5f, 0f)), Is.True);
    Assert.That(service.IsPositionInDryWaterZone(new Vector3(0f, 5f, 0f)), Is.False);

    Assert.That(service.IsCharacterUnderwater(0), Is.False);
    Assert.That(service.IsCharacterUnderwater(42), Is.True);
    Assert.That(service.IsCharacterUnderwater(7), Is.False);

    // Default singleton safe checks with empty WaterZoneController.Instances
    Assert.That(WaterZoneServiceImpl.Instance.IsUnderwaterModuleActive, Is.True);
    Assert.That(WaterZoneServiceImpl.Instance.IsCharacterUnderwater(12345), Is.False);
    Assert.That(WaterZoneServiceImpl.Instance.IsPositionInDryWaterZone(new Vector3(0f, 100f, 0f)), Is.False);
    Assert.That(NoOpWaterZoneService.Instance.IsUnderwaterAccessEnabled, Is.False);

    var prevAccess = global::ValheimVehicles.BepInExConfig.WaterConfig.UnderwaterAccessMode;
    try
    {
      global::ValheimVehicles.BepInExConfig.WaterConfig.UnderwaterAccessMode = null!;
      Assert.That(WaterZoneServiceImpl.Instance.IsUnderwaterAccessEnabled, Is.False);
    }
    finally
    {
      global::ValheimVehicles.BepInExConfig.WaterConfig.UnderwaterAccessMode = prevAccess;
    }
  }

  [Test]
  public void SwivelPowerConfigSync_SyncsSwivelFlagsAndEventsWithoutDirectConfigCoupling()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_swivel_sync_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var prevNoPower = PowerSystemConfig.Swivels_DoNotRequirePower;
    var prevDrain = PowerSystemConfig.SwivelPowerDrain;
    var prevLandDrain = PowerSystemConfig.LandVehicle_PowerDrain;
    var prevIsPowered = SwivelComponent.IsPoweredSwivel;
    var prevSwivelDrain = SwivelComponent.SwivelEnergyDrain;
    var prevRequireProvider = VehiclePowerConfigBridge.SwivelsRequirePowerProvider;
    var prevDrainProvider = VehiclePowerConfigBridge.SwivelEnergyDrainProvider;

    try
    {
      PowerSystemConfig.Swivels_DoNotRequirePower = cfg.Bind("PowerSystem", "Swivels_DoNotRequirePower", false);
      PowerSystemConfig.SwivelPowerDrain = cfg.Bind("PowerSystem", "SwivelPowerDrain", 3.5f);
      PowerSystemConfig.LandVehicle_PowerDrain = cfg.Bind("PowerSystem", "LandVehicle_PowerDrain", 1f);
      PowerSystemConfig.UpdateVehiclePower();

      Assert.That(SwivelPowerConfigSync.IsSubscribed, Is.False);
      SwivelPowerConfigSync.EnsureSubscribed();
      SwivelPowerConfigSync.EnsureSubscribed();
      Assert.That(SwivelPowerConfigSync.IsSubscribed, Is.True);

      PowerSystemConfig.Swivels_DoNotRequirePower.Value = true;
      SwivelPowerConfigSync.SyncFromCurrentConfig();
      Assert.That(SwivelComponent.IsPoweredSwivel, Is.False);
      Assert.That(SwivelComponent.SwivelEnergyDrain, Is.EqualTo(3.5f));

      PowerSystemConfig.Swivels_DoNotRequirePower.Value = false;
      PowerSystemConfig.SwivelPowerDrain.Value = 7.25f;
      SwivelPowerConfigSync.SyncFromCurrentConfig();
      PowerSystemConfig.UpdatePowerConsumers();
      Assert.That(SwivelComponent.IsPoweredSwivel, Is.True);
      Assert.That(SwivelComponent.SwivelEnergyDrain, Is.EqualTo(7.25f));

      SwivelPowerConfigSync.Unsubscribe();
      SwivelPowerConfigSync.Unsubscribe();
      Assert.That(SwivelPowerConfigSync.IsSubscribed, Is.False);
    }
    finally
    {
      PowerSystemConfig.Swivels_DoNotRequirePower = prevNoPower;
      PowerSystemConfig.SwivelPowerDrain = prevDrain;
      PowerSystemConfig.LandVehicle_PowerDrain = prevLandDrain;
      SwivelComponent.IsPoweredSwivel = prevIsPowered;
      SwivelComponent.SwivelEnergyDrain = prevSwivelDrain;
      VehiclePowerConfigBridge.SwivelsRequirePowerProvider = prevRequireProvider;
      VehiclePowerConfigBridge.SwivelEnergyDrainProvider = prevDrainProvider;
    }
  }

  [Test]
  public void WaterZoneServiceImpl_QueriesLiveWaterZoneControllerInstances()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_waterzone_svc_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var prevAccessMode = WaterConfig.UnderwaterAccessMode;
    var nullId = new ZDOID(99L, 1u);
    var zoneId = new ZDOID(99L, 2u);
    var nullDataId = new ZDOID(99L, 3u);
    var nullCharId = new ZDOID(99L, 4u);
    var liveCharId = new ZDOID(99L, 5u);

    using var harness = new UnityTestHarness();
    harness.UseModule(new UnityMathAndHierarchyModule());
    var go = new GameObject("TestWaterZone");
    go.SetActive(false);
    var zone = go.AddComponent<WaterZoneController>();

    var charGo = new GameObject("TestChar");
    charGo.SetActive(false);
    var character = charGo.AddComponent<Character>();

    try
    {
      WaterConfig.UnderwaterAccessMode = cfg.Bind(
        "Water",
        "UnderwaterAccessMode",
        WaterConfig.UnderwaterAccessModeType.Everywhere);

      WaterZoneController.Instances[nullId] = null!;
      WaterZoneController.Instances[zoneId] = zone;

      Assert.That(WaterZoneServiceImpl.Instance.IsPositionInDryWaterZone(Vector3.zero), Is.True);
      WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
      Assert.That(WaterZoneServiceImpl.Instance.IsPositionInDryWaterZone(Vector3.zero), Is.False);

      var nullCharData = (WaterZoneCharacterData)RuntimeHelpers.GetUninitializedObject(typeof(WaterZoneCharacterData));
      var liveData = (WaterZoneCharacterData)RuntimeHelpers.GetUninitializedObject(typeof(WaterZoneCharacterData));
      liveData.character = character;
      liveData.IsUnderwater = true;

      WaterZoneController.WaterZoneCharacterData[nullDataId] = null!;
      WaterZoneController.WaterZoneCharacterData[nullCharId] = nullCharData;
      WaterZoneController.WaterZoneCharacterData[liveCharId] = liveData;

      var charId = character.GetInstanceID();
      Assert.That(charId, Is.Not.EqualTo(0));
      Assert.That(WaterZoneServiceImpl.Instance.IsCharacterUnderwater(charId), Is.True);

      liveData.IsUnderwater = false;
      Assert.That(WaterZoneServiceImpl.Instance.IsCharacterUnderwater(charId), Is.False);

      Assert.That(WaterZoneServiceImpl.Instance.IsCharacterUnderwater(charId + 9999), Is.False);
    }
    finally
    {
      WaterZoneController.Instances.Remove(nullId);
      WaterZoneController.Instances.Remove(zoneId);
      WaterZoneController.WaterZoneCharacterData.Remove(nullDataId);
      WaterZoneController.WaterZoneCharacterData.Remove(nullCharId);
      WaterZoneController.WaterZoneCharacterData.Remove(liveCharId);
      WaterConfig.UnderwaterAccessMode = prevAccessMode;
    }
  }

  [Test]
  public void SwivelPowerConfigSync_NotifiesLiveSwivelInstancesAndSkipsNullEntries()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_swivel_live_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var prevNoPower = PowerSystemConfig.Swivels_DoNotRequirePower;
    var prevDrain = PowerSystemConfig.SwivelPowerDrain;
    var prevLandDrain = PowerSystemConfig.LandVehicle_PowerDrain;
    var prevIsPowered = SwivelComponent.IsPoweredSwivel;
    var prevSwivelDrain = SwivelComponent.SwivelEnergyDrain;
    var prevInstances = new List<SwivelComponent>(SwivelComponent.Instances);
    var prevRequireProvider = VehiclePowerConfigBridge.SwivelsRequirePowerProvider;
    var prevDrainProvider = VehiclePowerConfigBridge.SwivelEnergyDrainProvider;

    using var harness = new UnityTestHarness();
    harness.UseModule(new UnityMathAndHierarchyModule());
    var go = new GameObject("SpySwivel");
    go.SetActive(false);
    var spy = go.AddComponent<SpySwivelComponent>();

    try
    {
      PowerSystemConfig.Swivels_DoNotRequirePower = cfg.Bind("PowerSystem", "Swivels_DoNotRequirePower", true);
      PowerSystemConfig.SwivelPowerDrain = cfg.Bind("PowerSystem", "SwivelPowerDrain", 5.25f);
      PowerSystemConfig.LandVehicle_PowerDrain = cfg.Bind("PowerSystem", "LandVehicle_PowerDrain", 1f);
      PowerSystemConfig.UpdateVehiclePower();

      SwivelComponent.Instances.Clear();
      SwivelComponent.Instances.Add(null!);
      SwivelComponent.Instances.Add(spy);

      SwivelPowerConfigSync.EnsureSubscribed();
      SwivelPowerConfigSync.SyncFromCurrentConfig();
      PowerSystemConfig.UpdatePowerConsumers();

      Assert.That(SwivelComponent.IsPoweredSwivel, Is.False);
      Assert.That(SwivelComponent.SwivelEnergyDrain, Is.EqualTo(5.25f));
      Assert.That(spy.ConsumerUpdateCalls, Is.EqualTo(1));
      Assert.That(spy.BasePowerCalls, Is.EqualTo(2));
    }
    finally
    {
      SwivelComponent.Instances.Clear();
      SwivelComponent.Instances.AddRange(prevInstances);
      PowerSystemConfig.Swivels_DoNotRequirePower = prevNoPower;
      PowerSystemConfig.SwivelPowerDrain = prevDrain;
      PowerSystemConfig.LandVehicle_PowerDrain = prevLandDrain;
      SwivelComponent.IsPoweredSwivel = prevIsPowered;
      SwivelComponent.SwivelEnergyDrain = prevSwivelDrain;
      VehiclePowerConfigBridge.SwivelsRequirePowerProvider = prevRequireProvider;
      VehiclePowerConfigBridge.SwivelEnergyDrainProvider = prevDrainProvider;
    }
  }
}
