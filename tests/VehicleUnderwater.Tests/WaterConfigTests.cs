using System;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Config;

[TestFixture]
public class WaterConfigTests
{
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    WaterConfig.AllowList.Clear();
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_water_config_test_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false);

    var instance = new WaterConfig();
    instance.OnBindConfig(_configFile);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    WaterConfig.AllowList.Clear();
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
  }

  [Test]
  public void OnBindConfig_BindsAllWaterMaskAndShellDefaults()
  {
    Assert.That(WaterConfig.WaterMaskRenderQueue.Value, Is.EqualTo(2899));
    Assert.That(WaterConfig.WaterMaskOverlayRenderQueue.Value, Is.EqualTo(2898));
    Assert.That(WaterConfig.UnderwaterShellRenderQueue.Value, Is.EqualTo(3001));
    Assert.That(WaterConfig.UnderwaterShellBottomOffset.Value, Is.EqualTo(0.25f).Within(1e-5f));
    Assert.That(WaterConfig.UnderwaterShellEnabled.Value, Is.True);
    Assert.That(WaterConfig.UnderwaterCameraEffectEnabled.Value, Is.True);
    Assert.That(WaterConfig.UnderwaterShellPadding.Value, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(WaterConfig.UnderwaterShellDensity.Value, Is.EqualTo(0.065f).Within(1e-5f));
    Assert.That(WaterConfig.UnderwaterShellDeepStartDistance.Value, Is.EqualTo(18f).Within(1e-5f));
    Assert.That(WaterConfig.UnderwaterShellDistortion.Value, Is.EqualTo(0.001f).Within(1e-5f));
    Assert.That(WaterConfig.UnderwaterShellBlur.Value, Is.EqualTo(1.5f).Within(1e-5f));
    Assert.That(WaterConfig.UnderwaterShellMotionEnabled.Value, Is.True);
    Assert.That(WaterConfig.UnderwaterShellMotionSpeed.Value, Is.EqualTo(0.374f).Within(1e-5f));
    Assert.That(WaterConfig.UnderwaterShellShallowColor.Value, Is.EqualTo(new Color(0.078f, 0.322f, 0.420f, 0.075f)));
    Assert.That(WaterConfig.UnderwaterShellDeepColor.Value, Is.EqualTo(new Color(0.045f, 0.220f, 0.310f, 0.96f)));
    Assert.That(WaterConfig.UnderwaterShellFresnelColor.Value, Is.EqualTo(new Color(0.22f, 0.55f, 0.68f, 0.35f)));
    Assert.That(WaterConfig.UnderwaterBubbleEffectColor.Value, Is.EqualTo(new Color(0f, 0.4f, 0.4f, 0.8f)));
    Assert.That(WaterConfig.HasUnderwaterHullBubbleEffect.Value, Is.True);
  }

  [Test]
  public void OnBindConfig_BindsDebugAndModeDefaults()
  {
    Assert.That(WaterConfig.DEBUG_WaterDisplacementMeshPrimitive.Value, Is.EqualTo(PrimitiveType.Cube));
    Assert.That(WaterConfig.DEBUG_HasDepthOverrides.Value, Is.False);
    Assert.That(WaterConfig.DEBUG_WaterDepthOverride.Value, Is.EqualTo(30f).Within(1e-5f));
    Assert.That(WaterConfig.DEBUG_LiquidCacheDepthOverride.Value, Is.EqualTo(0f).Within(1e-5f));
    Assert.That(WaterConfig.DEBUG_LiquidDepthOverride.Value, Is.EqualTo(15f).Within(1e-5f));
    Assert.That(WaterConfig.DEBUG_SwimDepthOverride.Value, Is.EqualTo(15f).Within(1e-5f));
    Assert.That(WaterConfig.DEBUG_WaveSizeMultiplier.Value, Is.EqualTo(1f).Within(1e-5f));

    Assert.That(WaterConfig.WaterBallastEnabled.Value, Is.False);
    Assert.That(WaterConfig.AboveSurfaceBallastMaxShipSizeAboveWater.Value, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(WaterConfig.EXPERIMENTAL_AboveSurfaceBallastUsesShipMass.Value, Is.False);
    Assert.That(WaterConfig.AllowMonsterCharactersUnderwater.Value, Is.True);
    Assert.That(WaterConfig.AllowTamedCharactersUnderwater.Value, Is.True);
    Assert.That(WaterConfig.FlipWatermeshMode.Value, Is.EqualTo(WaterConfig.WaterMeshFlipModeType.Disabled));
    Assert.That(WaterConfig.UnderwaterFogEnabled.Value, Is.True);
    Assert.That(WaterConfig.UnderWaterFogColor.Value, Is.EqualTo(new Color(0.10f, 0.23f, 0.07f, 1.00f)));
    Assert.That(WaterConfig.UnderWaterFogIntensity.Value, Is.EqualTo(0.03f).Within(1e-5f));
    Assert.That(WaterConfig.UnderwaterAccessMode.Value, Is.EqualTo(WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask));
    Assert.That(WaterConfig.IsDisabled, Is.False);
  }

  [Test]
  public void AllowedCharacterList_SettingChanged_UpdatesAllowListIgnoringEmptyEntries()
  {
    WaterConfig.AllowedCharacterList.Value = "Boar,,Wolf,Lox,";

    Assert.That(WaterConfig.AllowList, Is.EqualTo(new[] { "Boar", "Wolf", "Lox" }));
  }
}
