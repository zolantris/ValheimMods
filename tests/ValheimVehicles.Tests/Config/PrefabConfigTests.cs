using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using NUnit.Framework;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Compat;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs.Registry;

namespace ValheimVehicles.Tests.Config;

[TestFixture]
public class PrefabConfigTests
{
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_prefab_config_test_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    var instance = new PrefabConfig();
    instance.OnBindConfig(_configFile);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
  }

  [Test]
  public void VersionedConfigUtil_ReturnsMajorAndMinorKeysFromPluginVersion()
  {
    var parsed = System.Version.Parse(ValheimRAFT_API.GetPluginVersion());
    var expectedMajor = $"{parsed.Major}.x.x";
    var expectedMinor = $"{parsed.Major}.{parsed.Minor}.x";

    Assert.That(VersionedConfigUtil.GetDynamicMajorVersionKey(), Is.EqualTo(expectedMajor));
    Assert.That(VersionedConfigUtil.GetDynamicMajorVersionKey(), Is.EqualTo(expectedMajor));
    Assert.That(VersionedConfigUtil.GetDynamicMinorVersionKey(), Is.EqualTo(expectedMinor));
    Assert.That(VersionedConfigUtil.GetDynamicMinorVersionKey(), Is.EqualTo(expectedMinor));
  }

  [Test]
  public void OnBindConfig_BindsVersionedVehicleHammerCategoryOrderAndDefaults()
  {
    var expectedKey = $"VehicleHammerCategoryOrder_{VersionedConfigUtil.GetDynamicMajorVersionKey()}";
    Assert.That(PrefabConfig.VehicleHammerOrder.VehicleHammerCategoryOrderCsv.Definition.Key, Is.EqualTo(expectedKey));
    Assert.That(PrefabConfig.GetVehicleHammerCategoryOrder(), Is.EqualTo(VehicleHammerTableCategories.AllVehicleHammerCategoriesFallbackNames));
    Assert.That(PrefabConfig.GetVehicleHammerCategoryOrder()[^1], Is.EqualTo(VehicleHammerTableCategories.Deprecated));
    Assert.That(PrefabConfig.VehicleHammerOrder.GetNormalizedCsv(), Is.EqualTo(string.Join(",", VehicleHammerTableCategories.AllVehicleHammerCategoriesFallbackNames)));

    Assert.That(PrefabConfig.SortModePieceMenuItemsByMaterial.Value, Is.True);
    Assert.That(PrefabConfig.AllowTieredMastToRotate.Value, Is.True);
    Assert.That(PrefabConfig.ProtectVehiclePiecesOnErrorFromWearNTearDamage.Value, Is.True);
    Assert.That(PrefabConfig.EnableLandVehicles.Value, Is.False);
    Assert.That(PrefabConfig.VehicleStaminaHaulingCost.Value, Is.EqualTo(5f));
    Assert.That(PrefabConfig.VehicleHaulingSnapsOnStaminaZero.Value, Is.False);
    Assert.That(PrefabConfig.ExperimentalTreadScaleX.Value, Is.EqualTo(1f));
    Assert.That(PrefabConfig.AdminsCanOnlyBuildRaft.Value, Is.False);
    Assert.That(PrefabConfig.AllowExperimentalPrefabs.Value, Is.False);
    Assert.That(PrefabConfig.Graphics_AllowSailsFadeInFog.Value, Is.False);
    Assert.That(PrefabConfig.MakeAllPiecesWaterProof.Value, Is.True);
    Assert.That(PrefabConfig.VehicleLandMaxTreadWidth.Value, Is.EqualTo(8));
    Assert.That(PrefabConfig.VehicleLandMaxTreadLength.Value, Is.EqualTo(20));
    Assert.That(PrefabConfig.VehicleDockPositionChangeSpeed.Value, Is.EqualTo(1f));
    Assert.That(PrefabConfig.VehicleDockVerticalHeight.Value, Is.EqualTo(200f));
    Assert.That(PrefabConfig.VehicleDockSphericalRadius.Value, Is.EqualTo(20f));

    Assert.That(PrefabConfig.StartingPiece.Value, Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood));
    Assert.That(PrefabConfig.LandVehicleStartingPiece.Value, Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood));
    Assert.That(PrefabConfig.RailVehicleStartingPiece.Value, Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron));

    Assert.That(PrefabConfig.PlayerHarnessEnableLineHotkeys.Value, Is.True);
    Assert.That(PrefabConfig.PlayerHarnessHoverToggleShortcut.Value, Is.EqualTo(new KeyboardShortcut(UnityEngine.KeyCode.E, UnityEngine.KeyCode.LeftShift)));
    Assert.That(PrefabConfig.PlayerHarnessHoverHoldDurationSeconds.Value, Is.EqualTo(2.5f));
    Assert.That(PrefabConfig.PlayerHarnessAscendShortcut.Value, Is.EqualTo(new KeyboardShortcut(UnityEngine.KeyCode.W, UnityEngine.KeyCode.LeftShift)));
    Assert.That(PrefabConfig.PlayerHarnessDescendShortcut.Value, Is.EqualTo(new KeyboardShortcut(UnityEngine.KeyCode.S, UnityEngine.KeyCode.LeftShift)));
  }

  [Test]
  public void PlayerHarnessShortcuts_AreNotSynchronizedWithServerSync()
  {
    var shortcuts = new ConfigEntryBase[]
    {
      PrefabConfig.PlayerHarnessGlobalPullShortcut,
      PrefabConfig.PlayerHarnessHoverToggleShortcut,
      PrefabConfig.PlayerHarnessAscendShortcut,
      PrefabConfig.PlayerHarnessDescendShortcut
    };

    foreach (var entry in shortcuts)
    {
      var uiMeta = System.Linq.Enumerable.OfType<Zolantris.ModUtils.ConfigHelpers.UiMetaTag>(entry.Description.Tags);
      Assert.That(System.Linq.Enumerable.First(uiMeta).Synchronized, Is.False,
        $"{entry.Definition.Key} must be client-only so ServerSync does not fail deserializing KeyboardShortcut.");
    }
  }

  [Test]
  public void StartingPieceConfigs_FireOnStartingPieceConfigChanged_WhenSwapped()
  {
    var changeCount = 0;
    Action handler = () => changeCount++;
    PrefabConfig.OnStartingPieceConfigChanged += handler;
    try
    {
      PrefabConfig.StartingPiece.Value = PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron;
      PrefabConfig.LandVehicleStartingPiece.Value = PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron;
      PrefabConfig.RailVehicleStartingPiece.Value = PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood;

      Assert.That(changeCount, Is.EqualTo(3));
    }
    finally
    {
      PrefabConfig.OnStartingPieceConfigChanged -= handler;
      PrefabConfig.StartingPiece.Value = PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood;
      PrefabConfig.LandVehicleStartingPiece.Value = PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood;
      PrefabConfig.RailVehicleStartingPiece.Value = PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron;
    }
  }

  [Test]
  public void VehicleHammerOrder_NormalizesCustomCsv_DeduplicatesAndAppendsMissing()
  {
    var section = "Prefabs";
    var key = "CustomOrderTest";
    _configFile.Bind(section, key, "Storage;RailSystem|Storage,UnknownCat, ,Tools");

    var changedCount = 0;
    Action<IReadOnlyList<string>> handler = _ => changedCount++;
    PrefabConfig.VehicleHammerOrder.OnOrderChanged += handler;
    try
    {
      PrefabConfig.VehicleHammerOrder.Bind(_configFile, section, key);

      var order = PrefabConfig.GetVehicleHammerCategoryOrder();
      Assert.That(order[0], Is.EqualTo(VehicleHammerTableCategories.Storage));
      Assert.That(order[1], Is.EqualTo(VehicleHammerTableCategories.RailSystem));
      Assert.That(order[2], Is.EqualTo(VehicleHammerTableCategories.Tools));
      Assert.That(order.Count, Is.EqualTo(VehicleHammerTableCategories.AllVehicleHammerCategoriesFallbackNames.Count));
      Assert.That(order[^1], Is.EqualTo(VehicleHammerTableCategories.Deprecated));
      Assert.That(PrefabConfig.VehicleHammerOrder.VehicleHammerCategoryOrderCsv.Value, Is.EqualTo(string.Join(",", order)));
      Assert.That(changedCount, Is.GreaterThanOrEqualTo(1));

      // Whitespace CSV falls back to DefaultOrder via SettingChanged
      PrefabConfig.VehicleHammerOrder.VehicleHammerCategoryOrderCsv.Value = "   ";
      Assert.That(PrefabConfig.GetVehicleHammerCategoryOrder(), Is.EqualTo(VehicleHammerTableCategories.AllVehicleHammerCategoriesFallbackNames));
    }
    finally
    {
      PrefabConfig.VehicleHammerOrder.OnOrderChanged -= handler;
    }
  }

  [Test]
  public void VehicleHammerOrder_SortInPlaceAndGetIndex_HandleKnownAndUnknownCategories()
  {
    Assert.That(PrefabConfig.VehicleHammerOrder.GetIndex(VehicleHammerTableCategories.Tools), Is.EqualTo(0));
    Assert.That(PrefabConfig.VehicleHammerOrder.GetIndex("NonExistentCategory"), Is.EqualTo(int.MaxValue));

    var list = new List<string>
    {
      "ZUnknown",
      VehicleHammerTableCategories.Deprecated,
      "AUnknown",
      VehicleHammerTableCategories.Tools,
      VehicleHammerTableCategories.RailSystem
    };

    PrefabConfig.VehicleHammerOrder.SortInPlace(list);

    Assert.That(list, Is.EqualTo(new[]
    {
      VehicleHammerTableCategories.Tools,
      VehicleHammerTableCategories.RailSystem,
      VehicleHammerTableCategories.Deprecated,
      "AUnknown",
      "ZUnknown"
    }));
    Assert.That(PrefabConfig.VehicleHammerOrder.CategoryComparer.Compare(VehicleHammerTableCategories.Tools, VehicleHammerTableCategories.Tools), Is.EqualTo(0));
  }

  [Test]
  public void SettingChangedCallbacks_UpdateRuntimeStateWithoutThrowing()
  {
    PrefabConfig.VehicleStaminaHaulingCost.Value = 7.5f;
    Assert.That(VehicleMovementController.staminaHaulCost, Is.EqualTo(7.5f));

    PrefabConfig.VehicleHaulingSnapsOnStaminaZero.Value = true;
    Assert.That(VehicleMovementController.ShouldHaulingLineSnapOnZeroStamina, Is.True);

    Assert.DoesNotThrow(() =>
    {
      PrefabConfig.VehicleLandMaxTreadWidth.Value = 10;
      PrefabConfig.VehicleLandMaxTreadLength.Value = 24;
      PrefabConfig.ExperimentalTreadScaleX.Value = 1.5f;
    });
  }
}
