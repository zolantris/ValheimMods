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
using Zolantris.ModUtils;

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
  public void AllRecallPrefabs_HaveDefaultRecipesAndEnabledToggles()
  {
    var expectedPrefabs = new[]
    {
      PrefabNames.VehicleRecallTool,
      PrefabNames.VehicleRecallBeacon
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

    var toolReqs = PrefabRecipeConfig.GetRequirements(PrefabNames.VehicleRecallTool);
    Assert.That(toolReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Bronze" && r.Amount == 1 && r.AmountPerLevel == 1 && !r.Recover));
    Assert.That(toolReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "SurtlingCore" && r.Amount == 1 && r.AmountPerLevel == 1 && !r.Recover));

    var beaconReqs = PrefabRecipeConfig.GetRequirements(PrefabNames.VehicleRecallBeacon);
    Assert.That(beaconReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Bronze" && r.Amount == 6 && r.Recover));
    Assert.That(beaconReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "SurtlingCore" && r.Amount == 2 && r.Recover));

    // Tiered ranges live inline in the single VehicleRecallTool recipe entry (no biome-specific keys).
    var q1 = PrefabRecipeConfig.GetRequirementsForQuality(PrefabNames.VehicleRecallTool, 1, out var start1);
    Assert.That(start1, Is.EqualTo(1));
    Assert.That(q1, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Bronze" && r.Amount == 1 && r.AmountPerLevel == 1 && !r.Recover));
    Assert.That(q1, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "SurtlingCore" && r.Amount == 1 && r.AmountPerLevel == 1 && !r.Recover));

    var q4 = PrefabRecipeConfig.GetRequirementsForQuality(PrefabNames.VehicleRecallTool, 4, out var start4);
    Assert.That(start4, Is.EqualTo(4));
    Assert.That(q4, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "FlametalNew" && r.Amount == 1 && r.AmountPerLevel == 1 && !r.Recover));
    Assert.That(q4, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Eitr" && r.Amount == 1 && r.AmountPerLevel == 1 && !r.Recover));

    // Supports single-level (N:), open-ended (N+:), and range (Min-Max:) segments.
    var parsed = PrefabRecipeConfig.ParseTieredRequirements("1-2:Wood,1,true,1;3:Bronze,2,false;4+:FlametalNew,3,false,1");
    Assert.That(parsed.Length, Is.EqualTo(3));
    Assert.That(parsed[0].MinQuality, Is.EqualTo(1));
    Assert.That(parsed[0].MaxQuality, Is.EqualTo(2));
    Assert.That(parsed[1].MinQuality, Is.EqualTo(3));
    Assert.That(parsed[1].MaxQuality, Is.EqualTo(3));
    Assert.That(parsed[2].MinQuality, Is.EqualTo(4));
    Assert.That(parsed[2].MaxQuality, Is.EqualTo(int.MaxValue));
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
    Assert.That(VehiclePrefabs.IsRailPieceEnabled(), Is.False);
    Zolantris.ModUtils.Interfaces.RailServiceRegistry.Register(VehicleRails.Services.RailNetworkService.Instance);
    try
    {
      Assert.That(VehiclePrefabs.IsRailPieceEnabled(), Is.True);
    }
    finally
    {
      Zolantris.ModUtils.Interfaces.RailServiceRegistry.Reset();
    }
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
  public void VehicleStation_RequiresPlainsMaterials_AndRailPylonTower_RequiresMistlandsMaterials()
  {
    // Vehicle Station is Plains tier: Copper x3, BlackMetal x6, SurtlingCore x1 (no Eitr).
    var stationReqs = PrefabRecipeConfig.GetRequirements(PrefabNames.VehicleStation);
    Assert.That(stationReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Copper" && r.Amount == 3 && r.Recover));
    Assert.That(stationReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "BlackMetal" && r.Amount == 6 && r.Recover));
    Assert.That(stationReqs, Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "SurtlingCore" && r.Amount == 1 && r.Recover));
    Assert.That(stationReqs, Has.None.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == "Eitr"));

    var spireReqs = PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailRelaySpire);
    foreach (var item in new[] { "Copper", "BlackMetal", "Eitr" })
    {
      Assert.That(spireReqs,
        Has.Some.Matches<Jotunn.Configs.RequirementConfig>(r => r.Item == item && r.Amount > 0 && r.Recover),
        $"Expected {RailPrefabNames.RailRelaySpire} recipe to require {item}");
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
  public void BindConfig_RegistersAllRecipeRequirementsTogglesAndHullRatiosWithServerSync()
  {
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
    var tempPath = Path.Combine(Path.GetTempPath(), $"vv_recipe_sync_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(tempPath, false);
    var sync = ValheimMods.TestKit.ServerSyncTestHelper.CreateHeadlessConfigSync("RecipeSyncTest");

    try
    {
      PrefabRecipeConfig.BindConfig(cfg, sync);

      var registered = ValheimMods.TestKit.ServerSyncTestHelper.GetRegisteredConfigEntries(sync);
      Assert.That(registered, Contains.Item(PrefabRecipeConfig.HullMaterialIronRatio));
      Assert.That(registered, Contains.Item(PrefabRecipeConfig.HullMaterialBronzeRatio));
      Assert.That(registered, Contains.Item(PrefabRecipeConfig.HullMaterialWoodRatio));
      Assert.That(registered, Contains.Item(PrefabRecipeConfig.HullMaterialYggdrasilWoodRatio));
      Assert.That(registered, Contains.Item(PrefabRecipeConfig.HullMaterialNailsRatio));

      foreach (var entry in PrefabRecipeConfig.RecipeRequirementConfigs.Values)
      {
        Assert.That(registered, Contains.Item(entry), $"Missing ServerSync for recipe requirement {entry.Definition.Key}");
      }

      foreach (var entry in PrefabRecipeConfig.RecipeEnabledConfigs.Values)
      {
        Assert.That(registered, Contains.Item(entry), $"Missing ServerSync for recipe toggle {entry.Definition.Key}");
      }
    }
    finally
    {
      ServerSyncConfigSyncUtil.ResetForTesting();
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }
}