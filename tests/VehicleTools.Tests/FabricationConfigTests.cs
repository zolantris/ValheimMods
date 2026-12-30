using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts.Fabrication;
using Zolantris.ModUtils;

namespace VehicleTools.Tests;

[TestFixture]
[NonParallelizable]
public class FabricationConfigTests
{
  private static readonly FieldInfo? BoundKeysField =
    typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic);

  private static readonly PropertyInfo[] StaticConfigProperties = GetStaticConfigProperties();

  private readonly Dictionary<PropertyInfo, object?> _previousPropertyValues = new();
  private List<string>? _previousBoundKeys;
  private string _tempConfigPath = string.Empty;
  private ConfigFile _configFile = null!;

  private static PropertyInfo[] GetStaticConfigProperties()
  {
    var props = typeof(FabricationConfig).GetProperties(
      BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
    var result = new List<PropertyInfo>();
    foreach (var prop in props)
    {
      if (prop.GetSetMethod(true) != null)
      {
        result.Add(prop);
      }
    }
    return result.ToArray();
  }

  private void ResetStaticConfigEntries()
  {
    foreach (var prop in StaticConfigProperties)
    {
      prop.SetValue(null, null);
    }

    if (BoundKeysField?.GetValue(null) is HashSet<string> boundKeys)
    {
      boundKeys.Clear();
    }
  }

  [SetUp]
  public void SetUp()
  {
    _previousPropertyValues.Clear();
    foreach (var prop in StaticConfigProperties)
    {
      _previousPropertyValues[prop] = prop.GetValue(null);
    }

    if (BoundKeysField?.GetValue(null) is HashSet<string> boundKeys)
    {
      _previousBoundKeys = new List<string>(boundKeys);
    }
    else
    {
      _previousBoundKeys = null;
    }

    ResetStaticConfigEntries();

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_fabrication_config_test_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
  }

  [TearDown]
  public void TearDown()
  {
    foreach (var kvp in _previousPropertyValues)
    {
      kvp.Key.SetValue(null, kvp.Value);
    }
    _previousPropertyValues.Clear();

    if (_previousBoundKeys != null && BoundKeysField?.GetValue(null) is HashSet<string> boundKeys)
    {
      boundKeys.Clear();
      foreach (var key in _previousBoundKeys)
      {
        boundKeys.Add(key);
      }
    }
    _previousBoundKeys = null;

    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      File.Delete(_tempConfigPath);
    }
    _tempConfigPath = string.Empty;
  }

  private static void AssertFloatRange(ConfigEntry<float> entry, float expectedMin, float expectedMax)
  {
    Assert.That(entry.Description.AcceptableValues, Is.InstanceOf<AcceptableValueRange<float>>());
    var range = (AcceptableValueRange<float>)entry.Description.AcceptableValues!;
    Assert.Multiple(() =>
    {
      Assert.That(range.MinValue, Is.EqualTo(expectedMin).Within(1e-5f));
      Assert.That(range.MaxValue, Is.EqualTo(expectedMax).Within(1e-5f));
    });
  }

  [Test]
  public void GetPowerConfig_BeforeOnBindConfig_ReturnsDefault()
  {
    Assert.That(FabricationConfig.BaseEitrCost, Is.Null);

    var powerConfig = FabricationConfig.GetPowerConfig();
    var expected = FabricationPowerConfig.Default;

    Assert.Multiple(() =>
    {
      Assert.That(powerConfig.BaseEitrCost, Is.EqualTo(expected.BaseEitrCost).Within(1e-5f));
      Assert.That(powerConfig.EitrPerPiece, Is.EqualTo(expected.EitrPerPiece).Within(1e-5f));
      Assert.That(powerConfig.EitrPerComplexPiece, Is.EqualTo(expected.EitrPerComplexPiece).Within(1e-5f));
      Assert.That(powerConfig.CoalPerEitrUnit, Is.EqualTo(expected.CoalPerEitrUnit).Within(1e-5f));
      Assert.That(powerConfig.AllowCoalFallback, Is.EqualTo(expected.AllowCoalFallback));
    });
  }

  [Test]
  public void OnBindConfig_BindsAllEntriesWithExpectedDefaultsSectionsAndRanges()
  {
    new FabricationConfig().OnBindConfig(_configFile);

    Assert.Multiple(() =>
    {
      Assert.That(FabricationConfig.InstantFabrication.Value, Is.False);
      Assert.That(FabricationConfig.InstantFabrication.Definition.Section, Is.EqualTo("Vehicle Fabrication"));

      Assert.That(FabricationConfig.InstantScrap.Value, Is.False);
      Assert.That(FabricationConfig.FabricationPiecesPerSecond.Value, Is.EqualTo(12f).Within(1e-5f));
      Assert.That(FabricationConfig.ScrapPiecesPerSecond.Value, Is.EqualTo(16f).Within(1e-5f));
      Assert.That(FabricationConfig.StationContainerScanRadius.Value, Is.EqualTo(30f).Within(1e-5f));

      Assert.That(FabricationConfig.ScrapVehicleRadius.Value, Is.EqualTo(80f).Within(1e-5f));
      AssertFloatRange(FabricationConfig.ScrapVehicleRadius, 10f, 250f);

      Assert.That(FabricationConfig.MaxBuildZoneDistance.Value, Is.EqualTo(60f).Within(1e-5f));
      AssertFloatRange(FabricationConfig.MaxBuildZoneDistance, 10f, 200f);

      Assert.That(FabricationConfig.BaseEitrCost.Value, Is.EqualTo(25f).Within(1e-5f));
      Assert.That(FabricationConfig.EitrPerPiece.Value, Is.EqualTo(1.5f).Within(1e-5f));
      Assert.That(FabricationConfig.EitrPerComplexPiece.Value, Is.EqualTo(5f).Within(1e-5f));
      Assert.That(FabricationConfig.CoalPerEitrUnit.Value, Is.EqualTo(0f).Within(1e-5f));
      Assert.That(FabricationConfig.AllowCoalFallback.Value, Is.False);
      Assert.That(FabricationConfig.EnableSurtlingCorePower.Value, Is.True);
      Assert.That(FabricationConfig.RequirePowerWithoutPowerSystem.Value, Is.True);
      Assert.That(FabricationConfig.ChargePerSurtlingCore.Value, Is.EqualTo(50f).Within(1e-5f));
      AssertFloatRange(FabricationConfig.ChargePerSurtlingCore, 10f, 1000f);
      Assert.That(FabricationConfig.MaxStationCharge.Value, Is.EqualTo(100f).Within(1e-5f));
      AssertFloatRange(FabricationConfig.MaxStationCharge, 10f, 5000f);
      Assert.That(FabricationConfig.ChargeItemPrefabName.Value, Is.EqualTo("SurtlingCore"));
      Assert.That(FabricationConfig.RequirePowerForScrap.Value, Is.True);
      Assert.That(FabricationConfig.RefundUnspentCoresOnDestroy.Value, Is.True);
      Assert.That(FabricationConfig.ScrapIgnoredContainerPrefabRegex.Value, Is.EqualTo(string.Empty));

      Assert.That(FabricationConfig.HologramPreviewColor.Value, Is.EqualTo(new Color(0.796f, 0.710f, 0.482f, 1f)));
      Assert.That(FabricationConfig.HologramPreviewOpacity.Value, Is.EqualTo(0.05f).Within(1e-5f));
      AssertFloatRange(FabricationConfig.HologramPreviewOpacity, 0.01f, 1f);

      Assert.That(FabricationConfig.HologramBuildZoneColor.Value, Is.EqualTo(new Color(0.796f, 0.710f, 0.482f, 1f)));
      Assert.That(FabricationConfig.HologramBuildZoneOpacity.Value, Is.EqualTo(0.05f).Within(1e-5f));
      AssertFloatRange(FabricationConfig.HologramBuildZoneOpacity, 0.01f, 1f);

      Assert.That(FabricationConfig.HologramPreviewScale.Value, Is.EqualTo(0.09f).Within(1e-5f));
      AssertFloatRange(FabricationConfig.HologramPreviewScale, 0.01f, 0.5f);

      Assert.That(FabricationConfig.HologramPreviewOffset.Value, Is.EqualTo(new Vector3(0f, 3.5f, 0f)));

      Assert.That(FabricationConfig.HologramPreviewRotationSpeed.Value, Is.EqualTo(9f).Within(1e-5f));
      AssertFloatRange(FabricationConfig.HologramPreviewRotationSpeed, 0f, 90f);
    });
  }

  [Test]
  public void OnBindConfig_RangeClampsEnforcedByAcceptableValueRange()
  {
    new FabricationConfig().OnBindConfig(_configFile);

    FabricationConfig.ScrapVehicleRadius.Value = 1f;
    Assert.That(FabricationConfig.ScrapVehicleRadius.Value, Is.EqualTo(10f).Within(1e-5f));
    FabricationConfig.ScrapVehicleRadius.Value = 999f;
    Assert.That(FabricationConfig.ScrapVehicleRadius.Value, Is.EqualTo(250f).Within(1e-5f));

    FabricationConfig.MaxBuildZoneDistance.Value = 0f;
    Assert.That(FabricationConfig.MaxBuildZoneDistance.Value, Is.EqualTo(10f).Within(1e-5f));
    FabricationConfig.MaxBuildZoneDistance.Value = 500f;
    Assert.That(FabricationConfig.MaxBuildZoneDistance.Value, Is.EqualTo(200f).Within(1e-5f));

    FabricationConfig.HologramPreviewOpacity.Value = 0f;
    Assert.That(FabricationConfig.HologramPreviewOpacity.Value, Is.EqualTo(0.01f).Within(1e-5f));
    FabricationConfig.HologramPreviewOpacity.Value = 2f;
    Assert.That(FabricationConfig.HologramPreviewOpacity.Value, Is.EqualTo(1f).Within(1e-5f));

    FabricationConfig.HologramBuildZoneOpacity.Value = 0f;
    Assert.That(FabricationConfig.HologramBuildZoneOpacity.Value, Is.EqualTo(0.01f).Within(1e-5f));
    FabricationConfig.HologramBuildZoneOpacity.Value = 2f;
    Assert.That(FabricationConfig.HologramBuildZoneOpacity.Value, Is.EqualTo(1f).Within(1e-5f));

    FabricationConfig.HologramPreviewScale.Value = 0f;
    Assert.That(FabricationConfig.HologramPreviewScale.Value, Is.EqualTo(0.01f).Within(1e-5f));
    FabricationConfig.HologramPreviewScale.Value = 1f;
    Assert.That(FabricationConfig.HologramPreviewScale.Value, Is.EqualTo(0.5f).Within(1e-5f));

    FabricationConfig.HologramPreviewRotationSpeed.Value = -10f;
    Assert.That(FabricationConfig.HologramPreviewRotationSpeed.Value, Is.EqualTo(0f).Within(1e-5f));
    FabricationConfig.HologramPreviewRotationSpeed.Value = 180f;
    Assert.That(FabricationConfig.HologramPreviewRotationSpeed.Value, Is.EqualTo(90f).Within(1e-5f));
  }

  [Test]
  public void GetPowerConfig_AfterModifyingBoundEntries_ReturnsUpdatedValues()
  {
    new FabricationConfig().OnBindConfig(_configFile);

    FabricationConfig.BaseEitrCost.Value = 42.5f;
    FabricationConfig.EitrPerPiece.Value = 2.25f;
    FabricationConfig.EitrPerComplexPiece.Value = 8.75f;
    FabricationConfig.CoalPerEitrUnit.Value = 1.25f;
    FabricationConfig.AllowCoalFallback.Value = false;

    var powerConfig = FabricationConfig.GetPowerConfig();

    Assert.Multiple(() =>
    {
      Assert.That(powerConfig.BaseEitrCost, Is.EqualTo(42.5f).Within(1e-5f));
      Assert.That(powerConfig.EitrPerPiece, Is.EqualTo(2.25f).Within(1e-5f));
      Assert.That(powerConfig.EitrPerComplexPiece, Is.EqualTo(8.75f).Within(1e-5f));
      Assert.That(powerConfig.CoalPerEitrUnit, Is.EqualTo(0f).Within(1e-5f));
      Assert.That(powerConfig.AllowCoalFallback, Is.False);
    });
  }
}
