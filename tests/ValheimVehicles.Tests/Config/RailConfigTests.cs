using System;
using System.IO;
using BepInEx.Configuration;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;

namespace ValheimVehicles.Tests.Config;

[TestFixture]
public class RailConfigTests
{
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_rail_config_test_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false);
    new RailConfig().OnBindConfig(_configFile);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
  }

  [Test]
  public void OnBindConfig_HidesRailPylonsAndRoutesOnWorldMapByDefault()
  {
    Assert.That(RailConfig.ShowRoutesOnMap.Value, Is.False);
  }

  [Test]
  public void OnBindConfig_DefaultsBuiltInEitrCapacityTo0AndChargeRateTo5()
  {
    Assert.That(RailConfig.OnboardEitrCapacity.Value, Is.EqualTo(0f));
    Assert.That(RailConfig.StationChargeRatePerSecond.Value, Is.EqualTo(5f));

    var fuelCfg = RailConfig.GetFuelConfig();
    Assert.That(fuelCfg.StationChargeRatePerSecond, Is.EqualTo(5f));
    Assert.That(fuelCfg.RequireFuel, Is.True);
    Assert.That(fuelCfg.RequireEitrForAutoTravel, Is.True);

    var scheduleCfg = RailConfig.GetScheduleConfig();
    Assert.That(scheduleCfg.EnableRailScheduling, Is.True);

    var dockOffset = RailConfig.GetDefaultStationDockOffset();
    Assert.That(dockOffset.x, Is.EqualTo(5.5f).Within(0.001f));
  }

  [Test]
  public void OnBindConfig_AllowsSwappingRigidbodyInterpolationBetweenInterpolateAndNone()
  {
    var original = RailConfig.RigidbodyInterpolationMode.Value;
    try
    {
      Assert.That(original, Is.EqualTo(RigidbodyInterpolation.Interpolate));

      RailConfig.RigidbodyInterpolationMode.Value = RigidbodyInterpolation.None;
      Assert.That(RailConfig.RigidbodyInterpolationMode.Value, Is.EqualTo(RigidbodyInterpolation.None));

      RailConfig.RigidbodyInterpolationMode.Value = RigidbodyInterpolation.Interpolate;
      Assert.That(RailConfig.RigidbodyInterpolationMode.Value, Is.EqualTo(RigidbodyInterpolation.Interpolate));
    }
    finally
    {
      RailConfig.RigidbodyInterpolationMode.Value = original;
    }
  }
}
