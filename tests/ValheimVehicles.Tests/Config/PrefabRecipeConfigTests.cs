using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using NUnit.Framework;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.Shared;

namespace ValheimVehicles.Tests.Config;

[TestFixture]
public class PrefabRecipeConfigTests
{
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    LoggerProvider.Setup(new ManualLogSource("PrefabRecipeConfigTests"));
  }

  [SetUp]
  public void SetUp()
  {
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_recipe_test_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false);

    var instance = new PrefabRecipeConfig();
    instance.OnBindConfig(_configFile);
  }

  [TearDown]
  public void TearDown()
  {
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
  }

  [Test]
  public void AllRailAndChestPrefabs_HaveDefaultRecipesAndEnabledToggles()
  {
    var expectedPrefabs = new[]
    {
      PrefabNames.VehicleStation,
      RailPrefabNames.RailRelaySpire,
      RailPrefabNames.RailController,
      PrefabNames.RailVehicle,
      LogisticsPrefabNames.SupplyCrate,
      LogisticsPrefabNames.DemandCrate,
      LogisticsPrefabNames.BufferCrate,
      LogisticsPrefabNames.CollectorCrate
    };

    foreach (var prefab in expectedPrefabs)
    {
      Assert.That(PrefabRecipeConfig.DefaultRequirements.ContainsKey(prefab), Is.True,
        $"Missing default requirements for {prefab}");
      Assert.That(PrefabRecipeConfig.RecipeRequirementConfigs.ContainsKey(prefab), Is.True,
        $"Missing requirement config for {prefab}");
      Assert.That(PrefabRecipeConfig.RecipeEnabledConfigs.ContainsKey(prefab), Is.True,
        $"Missing enabled config for {prefab}");
      Assert.That(PrefabRecipeConfig.IsRecipeEnabled(prefab), Is.True, $"Expected {prefab} to be enabled by default");
      Assert.That(PrefabRecipeConfig.GetRequirements(prefab).Length, Is.GreaterThan(0),
        $"Expected non-empty requirements for {prefab}");
    }
  }

  [Test]
  public void RailVehicleFrame_DefaultRequirementsAreRecoverable()
  {
    var requirements = PrefabRecipeConfig.GetRequirements(PrefabNames.RailVehicle);

    Assert.That(requirements, Has.Length.EqualTo(2));
    foreach (var requirement in requirements)
    {
      Assert.That(requirement.Recover, Is.True,
        $"Expected {requirement.Item} to be recoverable for rail vehicle frame");
    }
  }

  [Test]
  public void VehiclePrefabs_VehicleRequirementApis_AreAccessible()
  {
    Assert.That(VehiclePrefabs.GetWaterVehicleRequirements(), Is.Not.Empty);
    Assert.That(VehiclePrefabs.GetLandVehicleRequirements(), Is.Not.Empty);
    Assert.That(VehiclePrefabs.GetRailVehicleRequirements(), Is.Not.Empty);
    Assert.That(VehiclePrefabs.IsRailPieceEnabled(), Is.True);
  }

  [Test]
  public void AllMechanismPrefabs_HaveDefaultRecipesAndEnabledToggles()
  {
    var expectedPrefabs = new[]
    {
      PrefabNames.Mechanism_Power_Storage_Eitr,
      PrefabNames.Mechanism_Power_Source_Eitr,
      PrefabNames.Mechanism_Power_Conduit_Charge_Plate,
      PrefabNames.Mechanism_Power_Conduit_Drain_Plate,
      PrefabNames.Mechanism_Power_Pylon,
      PrefabNames.Mechanism_ToggleSwitch
    };

    foreach (var prefab in expectedPrefabs)
    {
      Assert.That(PrefabRecipeConfig.DefaultRequirements.ContainsKey(prefab), Is.True,
        $"Missing default requirements for {prefab}");
      Assert.That(PrefabRecipeConfig.RecipeRequirementConfigs.ContainsKey(prefab), Is.True,
        $"Missing requirement config for {prefab}");
      Assert.That(PrefabRecipeConfig.RecipeEnabledConfigs.ContainsKey(prefab), Is.True,
        $"Missing enabled config for {prefab}");
      Assert.That(PrefabRecipeConfig.IsRecipeEnabled(prefab), Is.True, $"Expected {prefab} to be enabled by default");
      Assert.That(PrefabRecipeConfig.GetRequirements(prefab).Length, Is.GreaterThan(0),
        $"Expected non-empty requirements for {prefab}");
    }

    var storageReqs = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_Power_Storage_Eitr);
    Assert.That(storageReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "BlackMetal" && r.Amount == 6 && r.Recover));
    Assert.That(storageReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Eitr" && r.Amount == 20 && r.Recover));
    Assert.That(storageReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "BlackMarble" && r.Amount == 6 && r.Recover));

    var sourceReqs = PrefabRecipeConfig.GetRequirements(PrefabNames.Mechanism_Power_Source_Eitr);
    Assert.That(sourceReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "BlackMetal" && r.Amount == 8 && r.Recover));
    Assert.That(sourceReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Eitr" && r.Amount == 15 && r.Recover));
    Assert.That(sourceReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "BlackMarble" && r.Amount == 6 && r.Recover));

    foreach (var plate in new[] { PrefabNames.Mechanism_Power_Conduit_Charge_Plate, PrefabNames.Mechanism_Power_Conduit_Drain_Plate })
    {
      var plateReqs = PrefabRecipeConfig.GetRequirements(plate);
      Assert.That(plateReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "BlackMetal" && r.Amount == 4 && r.Recover));
      Assert.That(plateReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Eitr" && r.Amount == 2 && r.Recover));
    }
  }

  [Test]
  public void VehicleStationAndRailPylonTower_RequireMistlandsMaterials()
  {
    var expectedItems = new[] { "Copper", "BlackMetal", "Eitr" };

    foreach (var prefab in new[] { PrefabNames.VehicleStation, RailPrefabNames.RailRelaySpire })
    {
      var reqs = PrefabRecipeConfig.GetRequirements(prefab);
      foreach (var item in expectedItems)
      {
        Assert.That(reqs,
          Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == item && r.Amount > 0 && r.Recover),
          $"Expected {prefab} recipe to require {item}");
      }
    }
  }

  [Test]
  public void AllLogisticsStorageChests_RequireEitrInDefaultRecipe()
  {
    var logisticsCrates = new[]
    {
      LogisticsPrefabNames.SupplyCrate,
      LogisticsPrefabNames.DemandCrate,
      LogisticsPrefabNames.BufferCrate,
      LogisticsPrefabNames.CollectorCrate
    };

    foreach (var crate in logisticsCrates)
    {
      var reqs = PrefabRecipeConfig.GetRequirements(crate);
      Assert.That(reqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Eitr" && r.Amount > 0),
        $"Expected {crate} recipe to require Eitr");
    }
  }

  [Test]
  public void CustomRecipeConfig_OverridesDefaultRequirements()
  {
    PrefabRecipeConfig.RecipeRequirementConfigs[PrefabNames.VehicleStation].Value = "Stone,12,false,2|Wood,5,true";

    var reqs = PrefabRecipeConfig.GetRequirements(PrefabNames.VehicleStation);
    Assert.That(reqs.Length, Is.EqualTo(2));
    Assert.That(reqs[0].Item, Is.EqualTo("Stone"));
    Assert.That(reqs[0].Amount, Is.EqualTo(12));
    Assert.That(reqs[0].Recover, Is.False);
    Assert.That(reqs[0].AmountPerLevel, Is.EqualTo(2));
    Assert.That(reqs[1].Item, Is.EqualTo("Wood"));
    Assert.That(reqs[1].Amount, Is.EqualTo(5));
    Assert.That(reqs[1].Recover, Is.True);
    Assert.That(reqs[1].AmountPerLevel, Is.EqualTo(0));
  }

  [Test]
  public void DisableRecipe_ViaEnabledToggle_UpdatesStateAndFiresEvent()
  {
    var events = new List<(string prefab, bool enabled)>();

    void Handler(string prefab, bool enabled)
    {
      events.Add((prefab, enabled));
    }

    PrefabRecipeConfig.OnRecipeEnabledChanged += Handler;
    try
    {
      PrefabRecipeConfig.RecipeEnabledConfigs[LogisticsPrefabNames.SupplyCrate].Value = false;
      Assert.That(PrefabRecipeConfig.IsRecipeEnabled(LogisticsPrefabNames.SupplyCrate), Is.False);
      Assert.That(events, Has.Count.EqualTo(1));
      Assert.That(events[0], Is.EqualTo((LogisticsPrefabNames.SupplyCrate, false)));

      PrefabRecipeConfig.RecipeEnabledConfigs[LogisticsPrefabNames.SupplyCrate].Value = true;
      Assert.That(PrefabRecipeConfig.IsRecipeEnabled(LogisticsPrefabNames.SupplyCrate), Is.True);
      Assert.That(events, Has.Count.EqualTo(2));
      Assert.That(events[1], Is.EqualTo((LogisticsPrefabNames.SupplyCrate, true)));
    }
    finally
    {
      PrefabRecipeConfig.OnRecipeEnabledChanged -= Handler;
    }
  }

  [Test]
  public void DisableRecipe_ViaDisabledOrNoneString_DisablesAndReturnsEmptyRequirements()
  {
    PrefabRecipeConfig.RecipeRequirementConfigs[RailPrefabNames.RailRelaySpire].Value = "disabled";
    Assert.That(PrefabRecipeConfig.IsRecipeEnabled(RailPrefabNames.RailRelaySpire), Is.False);
    Assert.That(PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailRelaySpire), Is.Empty);

    PrefabRecipeConfig.RecipeRequirementConfigs[LogisticsPrefabNames.BufferCrate].Value = "NONE";
    Assert.That(PrefabRecipeConfig.IsRecipeEnabled(LogisticsPrefabNames.BufferCrate), Is.False);
    Assert.That(PrefabRecipeConfig.GetRequirements(LogisticsPrefabNames.BufferCrate), Is.Empty);
  }

  [Test]
  public void IsRecipeEnabled_HandlesBlankAndUnknownPrefabs()
  {
    Assert.That(PrefabRecipeConfig.IsRecipeEnabled(""), Is.False);
    Assert.That(PrefabRecipeConfig.IsRecipeEnabled("   "), Is.False);
    Assert.That(PrefabRecipeConfig.IsRecipeEnabled("UnknownPrefab"), Is.True);
    Assert.That(PrefabRecipeConfig.GetRequirements("UnknownPrefab"), Is.Empty);
  }

  [Test]
  public void HullMaterialRecipes_AreNotInEnabledConfigsAndComputeScaledAmounts()
  {
    var woodKey = PrefabRecipeConfig.GetHullMaterialRecipe(HullMaterial.Wood);
    var ironKey = PrefabRecipeConfig.GetHullMaterialRecipe(HullMaterial.Iron);

    Assert.That(PrefabRecipeConfig.IsHullMaterialRecipe(woodKey), Is.True);
    Assert.That(PrefabRecipeConfig.IsHullMaterialRecipe(PrefabNames.VehicleStation), Is.False);
    Assert.That(PrefabRecipeConfig.RecipeEnabledConfigs.ContainsKey(woodKey), Is.False);
    Assert.That(PrefabRecipeConfig.RecipeEnabledConfigs.ContainsKey(ironKey), Is.False);

    var ironReqs = PrefabRecipeConfig.GetHullMaterialRecipeConfig(HullMaterial.Iron, 8);
    Assert.That(ironReqs.Length, Is.EqualTo(4));
    Assert.That(PrefabRecipeConfig.GetHullMaterialAmountByItem("Iron", 8), Is.EqualTo(2));
    Assert.That(PrefabRecipeConfig.GetHullMaterialAmountByItem("Bronze", 8), Is.EqualTo(2));
    Assert.That(PrefabRecipeConfig.GetHullMaterialAmountByItem("YggdrasilWood", 8), Is.EqualTo(8));
    Assert.That(PrefabRecipeConfig.GetHullMaterialAmountByItem("BronzeNails", 8), Is.EqualTo(8));
    Assert.That(PrefabRecipeConfig.GetHullMaterialAmountByItem("Wood", 4), Is.EqualTo(8));
    Assert.That(PrefabRecipeConfig.GetHullMaterialAmountByItem("OtherItem", 4), Is.EqualTo(1));

    var unknownHull = PrefabRecipeConfig.GetHullMaterialRecipeConfig("nonexistent_hull_variant", 4);
    Assert.That(unknownHull, Is.Empty);
  }

  [Test]
  public void HullRecipeConfigChanges_FireOnHullRecipeConfigChanged()
  {
    var fired = 0;
    Action handler = () => fired++;
    PrefabRecipeConfig.OnHullRecipeConfigChanged += handler;
    try
    {
      PrefabRecipeConfig.HullMaterialWoodRatio.Value = 3f;
      PrefabRecipeConfig.HullMaterialIronRatio.Value = 0.5f;
      PrefabRecipeConfig.HullMaterialBronzeRatio.Value = 0.5f;
      PrefabRecipeConfig.HullMaterialNailsRatio.Value = 2f;
      PrefabRecipeConfig.HullMaterialYggdrasilWoodRatio.Value = 2f;
      PrefabRecipeConfig.RecipeRequirementConfigs[PrefabRecipeConfig.GetHullMaterialRecipe(HullMaterial.Wood)].Value = "Wood,4,true";

      Assert.That(fired, Is.EqualTo(6));
    }
    finally
    {
      PrefabRecipeConfig.OnHullRecipeConfigChanged -= handler;
    }
  }

  [Test]
  public void HullMaterialRecipes_TwoByOne_IsHalfCostOfTwoByTwoAndOmitsZeroRequirements()
  {
    var area2x1 = PrefabNames.GetPrefabSizeArea(PrefabNames.PrefabSizeVariant.TwoByOne);
    var area2x2 = PrefabNames.GetPrefabSizeArea(PrefabNames.PrefabSizeVariant.TwoByTwo);
    Assert.That(area2x1, Is.EqualTo(2));
    Assert.That(area2x2, Is.EqualTo(4));

    var wood2x1 = PrefabRecipeConfig.GetHullMaterialRecipeConfig(HullMaterial.Wood, area2x1);
    var wood2x2 = PrefabRecipeConfig.GetHullMaterialRecipeConfig(HullMaterial.Wood, area2x2);
    Assert.That(wood2x1.Length, Is.EqualTo(1));
    Assert.That(wood2x1[0].Item, Is.EqualTo("Wood"));
    Assert.That(wood2x1[0].Amount, Is.EqualTo(4));
    Assert.That(wood2x1[0].Amount * 2, Is.EqualTo(wood2x2[0].Amount));

    var iron2x1 = PrefabRecipeConfig.GetHullMaterialRecipeConfig(HullMaterial.Iron, area2x1);
    Assert.That(iron2x1.All(r => r.Amount > 0), Is.True);
    Assert.That(iron2x1.First(r => r.Item == "YggdrasilWood").Amount, Is.EqualTo(2));
    Assert.That(iron2x1.First(r => r.Item == "BronzeNails").Amount, Is.EqualTo(2));
    Assert.That(iron2x1.Any(r => r.Item == "Iron"), Is.False);
    Assert.That(iron2x1.Any(r => r.Item == "Bronze"), Is.False);
  }

  [Test]
  public void ParseRequirements_HandlesEmptyInvalidAndClamping()
  {
    Assert.That(PrefabRecipeConfig.ParseRequirements(""), Is.Empty);

    var parsed = PrefabRecipeConfig.ParseRequirements("BadEntry|Wood,500|Iron,-5|Stone,notanumber");
    Assert.That(parsed.Length, Is.EqualTo(3));
    Assert.That(parsed[0]!.Item, Is.EqualTo("Wood"));
    Assert.That(parsed[0]!.Amount, Is.EqualTo(100));
    Assert.That(parsed[1]!.Item, Is.EqualTo("Iron"));
    Assert.That(parsed[1]!.Amount, Is.EqualTo(0));
    Assert.That(parsed[2]!.Item, Is.EqualTo("Stone"));
    Assert.That(parsed[2]!.Amount, Is.EqualTo(1));
  }

  [Test]
  public void LogisticsConfig_BindsEnableLogisticsPrefabsAndDefaults()
  {
    var tempPath = Path.Combine(Path.GetTempPath(), $"vv_logistics_cfg_{Guid.NewGuid():N}.cfg");
    try
    {
      var cfg = new ConfigFile(tempPath, false);
      var logisticsConfig = new LogisticsConfig();
      logisticsConfig.OnBindConfig(cfg);

      Assert.That(LogisticsConfig.EnableLogisticsPrefabs.Value, Is.True);
      LogisticsConfig.EnableLogisticsPrefabs.Value = false;
      Assert.That(LogisticsConfig.EnableLogisticsPrefabs.Value, Is.False);
      LogisticsConfig.EnableLogisticsPrefabs.Value = true;

      var defaults = LogisticsConfig.BuildGlobalDefaults();
      Assert.That(defaults.DefaultTransferRadius, Is.GreaterThan(0f));

      Assert.That(LogisticsConfig.GetContainerDimensions(LogisticsCrateRole.Supply), Is.EqualTo((6, 4)));
      Assert.That(LogisticsConfig.GetContainerDimensions(LogisticsCrateRole.Demand), Is.EqualTo((6, 4)));
      Assert.That(LogisticsConfig.GetContainerDimensions(LogisticsCrateRole.Buffer), Is.EqualTo((6, 4)));
      Assert.That(LogisticsConfig.GetContainerDimensions((LogisticsCrateRole)99), Is.EqualTo((6, 4)));
    }
    finally
    {
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }
}