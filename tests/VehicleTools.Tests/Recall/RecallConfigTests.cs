using System;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;
using Zolantris.ModUtils;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class RecallConfigTests
{
  private string _tempPath = string.Empty;
  private ConfigFile _configFile = null!;
  private PropertyInfo[] _configProps = null!;
  private object?[] _prevValues = null!;

  [SetUp]
  public void SetUp()
  {
    _tempPath = Path.Combine(Path.GetTempPath(), $"recall-config-{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempPath, false);

    _configProps = typeof(RecallConfig).GetProperties(BindingFlags.Public | BindingFlags.Static);
    _prevValues = new object?[_configProps.Length];
    for (var i = 0; i < _configProps.Length; i++)
    {
      _prevValues[i] = _configProps[i].GetValue(null);
      _configProps[i].SetValue(null, null);
    }
  }

  [TearDown]
  public void TearDown()
  {
    for (var i = 0; i < _configProps.Length; i++)
    {
      _configProps[i].SetValue(null, _prevValues[i]);
    }

    if (File.Exists(_tempPath))
    {
      File.Delete(_tempPath);
    }
  }

  [Test]
  public void Defaults_BeforeOnBindConfig_ReturnExpectedBeamAndAnimationDefaults()
  {
    Assert.That(RecallConfig.GetTeleportAnimationSet(), Is.EqualTo(RecallTeleportAnimationSet.RisingRings));
    var defaultBeam = RecallConfig.BuildTeleportBeamConfig();
    Assert.That(defaultBeam.Color, Is.EqualTo(EitrTransferBeamConfig.DefaultRecallTeleportColor));
    Assert.That(defaultBeam.StartWidth, Is.GreaterThanOrEqualTo(0.4f));
    Assert.That(defaultBeam.EndWidth, Is.GreaterThanOrEqualTo(0.4f));
  }

  [Test]
  public void OnBindConfig_BindsAllEntries_WithoutDuplicateRecipeCostKeys()
  {
    new RecallConfig().OnBindConfig(_configFile);

    Assert.That(RecallConfig.EnableVehicleRecallTool.Value, Is.True);
    Assert.That(RecallConfig.RecallCooldownSeconds.Value, Is.EqualTo(1f));
    Assert.That(RecallConfig.AllowBeaconProximityCharge.Value, Is.False);
    Assert.That(RecallConfig.MaxToolQuality.Value, Is.EqualTo(6));
    Assert.That(RecallConfig.OreBypassRequiredQuality.Value, Is.EqualTo(4));
    Assert.That(RecallConfig.BaseMaxRecallDistanceMeters.Value, Is.EqualTo(1000f));
    Assert.That(RecallConfig.UpgradeDistanceBonusPerLevel.Value, Is.EqualTo(500f));
    Assert.That(RecallConfig.UpgradeDistanceBonusPerLevelHighTier.Value, Is.EqualTo(1000f));

    // Recipe costs must live exclusively in PrefabRecipeConfig (single source of truth).
    Assert.That(AccessTools.Property(typeof(RecallConfig), "BaseTierBaseBronze"), Is.Null);
    Assert.That(AccessTools.Property(typeof(RecallConfig), "BaseTierBronzePerLevel"), Is.Null);
    Assert.That(AccessTools.Property(typeof(RecallConfig), "BaseTierBaseSurtlingCore"), Is.Null);
    Assert.That(AccessTools.Property(typeof(RecallConfig), "BaseTierSurtlingCorePerLevel"), Is.Null);
    Assert.That(AccessTools.Property(typeof(RecallConfig), "AshlandsBaseFlametal"), Is.Null);
    Assert.That(AccessTools.Property(typeof(RecallConfig), "AshlandsFlametalPerLevel"), Is.Null);
    Assert.That(AccessTools.Property(typeof(RecallConfig), "AshlandsBaseEitr"), Is.Null);
    Assert.That(AccessTools.Property(typeof(RecallConfig), "AshlandsEitrPerLevel"), Is.Null);

    Assert.That(RecallConfig.TeleportAnimationSet.Value, Is.EqualTo(RecallTeleportAnimationSet.RisingRings));
    Assert.That(RecallConfig.TeleportVfxColor.Value, Is.EqualTo(EitrTransferBeamConfig.DefaultRecallTeleportColor));
    Assert.That(RecallConfig.EnableRecallMessages.Value, Is.True);

    var msgTags = RecallConfig.EnableRecallMessages.Description.Tags;
    var msgUiMeta = msgTags.OfType<Zolantris.ModUtils.ConfigHelpers.UiMetaTag>().Single();
    Assert.That(msgUiMeta.IsAdmin, Is.False);
    Assert.That(msgUiMeta.Synchronized, Is.False);

    RecallConfig.TeleportAnimationSet.Value = RecallTeleportAnimationSet.OrbitalSwirl;
    RecallConfig.TeleportVfxColor.Value = new Color(0.416f, 0.0f, 0.388f, 0.8f);
    RecallConfig.TeleportVfxWidthScale.Value = 1.5f;
    RecallConfig.TeleportVfxOpacity.Value = 0.5f;

    Assert.That(RecallConfig.GetTeleportAnimationSet(), Is.EqualTo(RecallTeleportAnimationSet.OrbitalSwirl));
    var customBeam = RecallConfig.BuildTeleportBeamConfig();
    Assert.That(customBeam.Color.r, Is.EqualTo(0.416f).Within(0.001f));
    Assert.That(customBeam.Color.g, Is.EqualTo(0.0f).Within(0.001f));
    Assert.That(customBeam.Color.b, Is.EqualTo(0.388f).Within(0.001f));
    Assert.That(customBeam.Color.a, Is.EqualTo(0.4f).Within(0.001f));
    Assert.That(customBeam.StartWidth, Is.EqualTo(EitrTransferBeamConfig.CreateRecallTeleportPreset().StartWidth * 1.5f).Within(0.001f));
  }
}
