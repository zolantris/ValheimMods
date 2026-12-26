using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using Jotunn.Configs;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Enums;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleStarterPieceCoreTests
{
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  [SetUp]
  public void SetUp()
  {
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (_, _) => {};
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_starter_core_test_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    new PrefabRecipeConfig().OnBindConfig(_configFile);
  }

  [TearDown]
  public void TearDown()
  {
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    LoggerProvider.ResetForTesting();
  }

  [Test]
  public void ResolveConfiguredOption_DefaultsToV4FourByFourWoodForWaterAndLand_AndIronForRail()
  {
    Assert.That(
      VehicleStarterPieceCore.ResolveConfiguredOption(VehicleVariant.Water, null, null, null),
      Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood));
    Assert.That(
      VehicleStarterPieceCore.ResolveConfiguredOption(VehicleVariant.Land, null, null, null),
      Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood));
    Assert.That(
      VehicleStarterPieceCore.ResolveConfiguredOption(VehicleVariant.Rail, null, null, null),
      Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron));

    Assert.That(
      VehicleStarterPieceCore.ResolveConfiguredOption(
        VehicleVariant.Water,
        PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron,
        PrefabConfig.VehicleShipInitPiece.HullFloor2X2Wood,
        PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood),
      Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron));
    Assert.That(
      VehicleStarterPieceCore.ResolveConfiguredOption(
        VehicleVariant.Land,
        PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron,
        PrefabConfig.VehicleShipInitPiece.HullFloor2X2Wood,
        PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood),
      Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor2X2Wood));
    Assert.That(
      VehicleStarterPieceCore.ResolveConfiguredOption(
        VehicleVariant.Rail,
        PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron,
        PrefabConfig.VehicleShipInitPiece.HullFloor2X2Wood,
        PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood),
      Is.EqualTo(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood));
  }

  [Test]
  public void ResolveSpec_MapsAllOptionsToExpectedPrefabsCountsAndCenteredLocalOffsets()
  {
    var wood4x4 = VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood);
    Assert.That(wood4x4.PrefabName, Is.EqualTo(PrefabNames.HullFloor4X4Wood));
    Assert.That(wood4x4.HullMaterialName, Is.EqualTo(HullMaterial.Wood));
    Assert.That(wood4x4.SizeVariant, Is.EqualTo(PrefabNames.PrefabSizeVariant.FourByFour));
    Assert.That(wood4x4.Count, Is.EqualTo(2));
    Assert.That(wood4x4.IsHullVariant, Is.True);
    Assert.That(wood4x4.LocalPositions, Is.EqualTo(new[]
    {
      new Vector3(2f, 0f, -4f),
      new Vector3(2f, 0f, 0f)
    }));

    var iron4x4 = VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron);
    Assert.That(iron4x4.PrefabName, Is.EqualTo(PrefabNames.HullFloor4X4Iron));
    Assert.That(iron4x4.HullMaterialName, Is.EqualTo(HullMaterial.Iron));
    Assert.That(iron4x4.SizeVariant, Is.EqualTo(PrefabNames.PrefabSizeVariant.FourByFour));
    Assert.That(iron4x4.Count, Is.EqualTo(2));
    Assert.That(iron4x4.IsHullVariant, Is.True);
    Assert.That(iron4x4.LocalPositions, Is.EqualTo(wood4x4.LocalPositions));

    var wood2x2 = VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor2X2Wood);
    Assert.That(wood2x2.PrefabName, Is.EqualTo(PrefabNames.HullFloor2X2Wood));
    Assert.That(wood2x2.HullMaterialName, Is.EqualTo(HullMaterial.Wood));
    Assert.That(wood2x2.SizeVariant, Is.EqualTo(PrefabNames.PrefabSizeVariant.TwoByTwo));
    Assert.That(wood2x2.Count, Is.EqualTo(1));
    Assert.That(wood2x2.LocalPositions, Is.EqualTo(new[] { new Vector3(1f, 0f, -1f) }));

    var iron2x2 = VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor2X2Iron);
    Assert.That(iron2x2.PrefabName, Is.EqualTo(PrefabNames.HullFloor2X2Iron));
    Assert.That(iron2x2.HullMaterialName, Is.EqualTo(HullMaterial.Iron));
    Assert.That(iron2x2.SizeVariant, Is.EqualTo(PrefabNames.PrefabSizeVariant.TwoByTwo));
    Assert.That(iron2x2.Count, Is.EqualTo(1));

    var woodFloor = VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.WoodFloor2X2);
    Assert.That(woodFloor.PrefabName, Is.EqualTo(VehicleStarterPieceCore.FallbackStarterPrefabName));
    Assert.That(woodFloor.IsHullVariant, Is.False);
    Assert.That(woodFloor.Count, Is.EqualTo(1));
    Assert.That(woodFloor.LocalPositions, Is.EqualTo(new[] { Vector3.zero }));

    var nautilus = VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.Nautilus);
    Assert.That(nautilus.PrefabName, Is.EqualTo(PrefabNames.Nautilus));
    Assert.That(nautilus.IsHullVariant, Is.False);
    Assert.That(nautilus.Count, Is.EqualTo(1));

    // Unknown enum value falls back safely to 2x hull_floor_4x4_wood
    var fallback = VehicleStarterPieceCore.ResolveSpec((PrefabConfig.VehicleShipInitPiece)999);
    Assert.That(fallback.PrefabName, Is.EqualTo(PrefabNames.HullFloor4X4Wood));
    Assert.That(fallback.Count, Is.EqualTo(2));

    // Overload taking variant + per-variant options delegates cleanly
    var railDefault = VehicleStarterPieceCore.ResolveSpec(VehicleVariant.Rail, null, null, null);
    Assert.That(railDefault.PrefabName, Is.EqualTo(PrefabNames.HullFloor4X4Iron));
    Assert.That(railDefault.Count, Is.EqualTo(2));
  }

  [Test]
  public void VehicleStarterPieceSpec_Constructor_ValidatesNullArguments()
  {
    Assert.Throws<ArgumentNullException>(() =>
      new VehicleStarterPieceSpec(null!, null, PrefabNames.PrefabSizeVariant.FourByFour, Array.Empty<Vector3>()));
    Assert.Throws<ArgumentNullException>(() =>
      new VehicleStarterPieceSpec(PrefabNames.HullFloor4X4Wood, HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour, null!));
  }

  [Test]
  public void TwoFourByFourHullPositions_CoverCenteredFourByEightFootprintMatchingBottomRightCornerPivot()
  {
    // Each v4 hull_floor_4x4 prefab has pivot at (+X, -Z), spanning X:[px-4, px], Z:[pz, pz+4]
    var minX = float.PositiveInfinity;
    var maxX = float.NegativeInfinity;
    var minZ = float.PositiveInfinity;
    var maxZ = float.NegativeInfinity;

    foreach (var pos in VehicleStarterPieceCore.TwoFourByFourHullLocalPositions)
    {
      minX = Mathf.Min(minX, pos.x - 4f);
      maxX = Mathf.Max(maxX, pos.x);
      minZ = Mathf.Min(minZ, pos.z);
      maxZ = Mathf.Max(maxZ, pos.z + 4f);
    }

    Assert.That(minX, Is.EqualTo(-2f).Within(1e-4f));
    Assert.That(maxX, Is.EqualTo(2f).Within(1e-4f));
    Assert.That(minZ, Is.EqualTo(-4f).Within(1e-4f));
    Assert.That(maxZ, Is.EqualTo(4f).Within(1e-4f));
  }

  [Test]
  public void ComputeWorldSpawnPosition_AppliesVehicleRotationAndTranslation()
  {
    var origin = new Vector3(100f, 32f, -50f);
    // +90 deg yaw around Y axis without calling Unity native Quaternion.Euler ICall
    var halfAngle = Mathf.PI * 0.25f;
    var yaw90 = new Quaternion(0f, Mathf.Sin(halfAngle), 0f, Mathf.Cos(halfAngle));
    var local = new Vector3(2f, 0f, -4f);

    var world = VehicleStarterPieceCore.ComputeWorldSpawnPosition(origin, yaw90, local);
    // Rotating (2, 0, -4) by +90 deg around Y maps +X -> -Z and +Z -> +X => (-4, 0, -2)
    Assert.That(world.x, Is.EqualTo(96f).Within(1e-3f));
    Assert.That(world.y, Is.EqualTo(32f).Within(1e-3f));
    Assert.That(world.z, Is.EqualTo(-52f).Within(1e-3f));
  }

  [Test]
  public void ShouldInitStarterPieces_EnforcesOwnerValidNetViewZeroPiecesAndCreatedState()
  {
    Assert.That(
      VehicleStarterPieceCore.ShouldInitStarterPieces(true, true, true, false, 0, InitializationState.Created),
      Is.True);

    Assert.That(
      VehicleStarterPieceCore.ShouldInitStarterPieces(false, true, true, false, 0, InitializationState.Created),
      Is.False);
    Assert.That(
      VehicleStarterPieceCore.ShouldInitStarterPieces(true, false, true, false, 0, InitializationState.Created),
      Is.False);
    Assert.That(
      VehicleStarterPieceCore.ShouldInitStarterPieces(true, true, false, false, 0, InitializationState.Created),
      Is.False);
    Assert.That(
      VehicleStarterPieceCore.ShouldInitStarterPieces(true, true, true, false, 1, InitializationState.Created),
      Is.False);
    Assert.That(
      VehicleStarterPieceCore.ShouldInitStarterPieces(true, true, true, false, 0, InitializationState.Complete),
      Is.False);
    Assert.That(
      VehicleStarterPieceCore.ShouldInitStarterPieces(true, true, true, false, 0, InitializationState.Pending),
      Is.False);
    Assert.That(
      VehicleStarterPieceCore.ShouldInitStarterPieces(true, true, true, true, 0, InitializationState.Created),
      Is.False);
  }

  [Test]
  public void ShouldMarkInitCompleteWithoutStarterPiece_RequiresBypassFlagAndOwnership()
  {
    Assert.That(
      VehicleStarterPieceCore.ShouldMarkInitCompleteWithoutStarterPiece(false, true, true),
      Is.True);
    Assert.That(
      VehicleStarterPieceCore.ShouldMarkInitCompleteWithoutStarterPiece(true, true, true),
      Is.False);
    Assert.That(
      VehicleStarterPieceCore.ShouldMarkInitCompleteWithoutStarterPiece(false, false, true),
      Is.False);
    Assert.That(
      VehicleStarterPieceCore.ShouldMarkInitCompleteWithoutStarterPiece(false, true, false),
      Is.False);
  }

  [Test]
  public void BuildStarterPieceRequirements_ScalesFourByFourWoodAndIronCostsByTwo()
  {
    var area4x4 = PrefabNames.GetPrefabSizeArea(PrefabNames.PrefabSizeVariant.FourByFour);
    var singleWood = PrefabRecipeConfig.GetHullMaterialRecipeConfig(HullMaterial.Wood, area4x4);
    var singleIron = PrefabRecipeConfig.GetHullMaterialRecipeConfig(HullMaterial.Iron, area4x4);

    var woodSpec = VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood);
    var woodReqs = VehicleStarterPieceCore.BuildStarterPieceRequirements(
      woodSpec,
      PrefabRecipeConfig.GetHullMaterialRecipeConfig);

    Assert.That(woodReqs, Has.Length.EqualTo(singleWood.Length));
    foreach (var single in singleWood)
    {
      var matched = woodReqs.Single(r => r.Item == single.Item);
      Assert.That(matched.Amount, Is.EqualTo(single.Amount * 2));
      Assert.That(matched.Recover, Is.False);
    }

    var ironSpec = VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron);
    var ironReqs = VehicleStarterPieceCore.BuildStarterPieceRequirements(
      ironSpec,
      PrefabRecipeConfig.GetHullMaterialRecipeConfig);

    Assert.That(ironReqs, Has.Length.EqualTo(singleIron.Length));
    foreach (var single in singleIron)
    {
      var matched = ironReqs.Single(r => r.Item == single.Item);
      Assert.That(matched.Amount, Is.EqualTo(single.Amount * 2));
      Assert.That(matched.Recover, Is.False);
    }

    // Swapping between wood and iron changes the vehicle's wood/iron recipe dynamically
    Assert.That(woodReqs.Any(r => r.Item == "Wood"), Is.True);
    Assert.That(woodReqs.Any(r => r.Item == "Iron"), Is.False);
    Assert.That(ironReqs.Any(r => r.Item == "Iron"), Is.True);
    Assert.That(ironReqs.Any(r => r.Item == "Bronze"), Is.True);
  }

  [Test]
  public void BuildStarterPieceRequirements_HandlesNonHullVariantsAndEdgeCases()
  {
    Assert.Throws<ArgumentNullException>(() =>
      VehicleStarterPieceCore.BuildStarterPieceRequirements(null!, PrefabRecipeConfig.GetHullMaterialRecipeConfig));
    Assert.Throws<ArgumentNullException>(() =>
      VehicleStarterPieceCore.BuildStarterPieceRequirements(
        VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood),
        null!));

    var woodFloorReqs = VehicleStarterPieceCore.BuildStarterPieceRequirements(
      VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.WoodFloor2X2),
      PrefabRecipeConfig.GetHullMaterialRecipeConfig);
    Assert.That(woodFloorReqs, Has.Length.EqualTo(1));
    Assert.That(woodFloorReqs[0].Item, Is.EqualTo("Wood"));
    Assert.That(woodFloorReqs[0].Amount, Is.EqualTo(2));
    Assert.That(woodFloorReqs[0].Recover, Is.False);

    var nautilusReqs = VehicleStarterPieceCore.BuildStarterPieceRequirements(
      VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.Nautilus),
      PrefabRecipeConfig.GetHullMaterialRecipeConfig);
    Assert.That(nautilusReqs.Select(r => (r.Item, r.Amount)), Is.EqualTo(new[]
    {
      ("Iron", 80),
      ("Bronze", 40),
      ("YggdrasilWood", 80)
    }));

    // Empty / invalid provider results are filtered safely
    var emptyHull = VehicleStarterPieceCore.BuildStarterPieceRequirements(
      VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood),
      (_, _) => Array.Empty<RequirementConfig>());
    Assert.That(emptyHull, Is.Empty);

    var filteredHull = VehicleStarterPieceCore.BuildStarterPieceRequirements(
      VehicleStarterPieceCore.ResolveSpec(PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood),
      (_, _) => new[]
      {
        null!,
        new RequirementConfig { Item = "  ", Amount = 5 },
        new RequirementConfig { Item = "Wood", Amount = 0 },
        new RequirementConfig { Item = "Wood", Amount = 3, AmountPerLevel = 1 }
      });
    Assert.That(filteredHull, Has.Length.EqualTo(1));
    Assert.That(filteredHull[0].Amount, Is.EqualTo(6));
    Assert.That(filteredHull[0].AmountPerLevel, Is.EqualTo(1));

    var unknownNonHull = VehicleStarterPieceCore.BuildStarterPieceRequirements(
      new VehicleStarterPieceSpec("CustomUnknownPiece", null, PrefabNames.PrefabSizeVariant.TwoByTwo, new[] { Vector3.zero }),
      PrefabRecipeConfig.GetHullMaterialRecipeConfig);
    Assert.That(unknownNonHull, Is.Empty);
  }

  [Test]
  public void BuildVehicleRequirements_MergesBaseAndStarterCosts_WithoutDuplicatingItemsOrRecoverFlag()
  {
    // WaterVehicle: pure 2x starter hull cost
    var waterWood = VehicleStarterPieceCore.BuildVehicleRequirements(
      VehicleVariant.Water,
      PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood,
      PrefabRecipeConfig.GetHullMaterialRecipeConfig);
    Assert.That(waterWood, Has.Length.EqualTo(1));
    Assert.That(waterWood[0].Item, Is.EqualTo("Wood"));
    Assert.That(waterWood[0].Amount, Is.EqualTo(64));
    Assert.That(waterWood[0].Recover, Is.False);

    // LandVehicle: BlackMetal 12 + Tar 12 + 2x wood starter hull (64 Wood)
    var landWood = VehicleStarterPieceCore.BuildVehicleRequirements(
      VehicleVariant.Land,
      PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood,
      PrefabRecipeConfig.GetHullMaterialRecipeConfig);
    Assert.That(landWood.Single(r => r.Item == "BlackMetal").Amount, Is.EqualTo(12));
    Assert.That(landWood.Single(r => r.Item == "Tar").Amount, Is.EqualTo(12));
    Assert.That(landWood.Single(r => r.Item == "Wood").Amount, Is.EqualTo(64));

    // RailVehicle with default 2x hull_floor_4x4_iron merges Iron from frame (10) + 2x 4x4 iron hull (8) = 18
    var railFrameBase = PrefabRecipeConfig.GetRequirements(PrefabNames.RailVehicle);
    var railIron = VehicleStarterPieceCore.BuildVehicleRequirements(
      VehicleVariant.Rail,
      PrefabConfig.VehicleShipInitPiece.HullFloor4X4Iron,
      PrefabRecipeConfig.GetHullMaterialRecipeConfig,
      railFrameBase);

    Assert.That(railIron.Count(r => r.Item == "Iron"), Is.EqualTo(1), "Duplicate Iron requirements must be merged");
    Assert.That(railIron.Single(r => r.Item == "BlackMetal").Amount, Is.EqualTo(24));
    Assert.That(railIron.Single(r => r.Item == "BlackMetal").Recover, Is.True);
    Assert.That(railIron.Single(r => r.Item == "Iron").Amount, Is.EqualTo(10 + 8));
    Assert.That(railIron.Single(r => r.Item == "Iron").Recover, Is.False, "Merged starter Iron must not double-recover");
    Assert.That(railIron.Single(r => r.Item == "Bronze").Amount, Is.EqualTo(8));
    Assert.That(railIron.Single(r => r.Item == "YggdrasilWood").Amount, Is.EqualTo(32));
    Assert.That(railIron.Single(r => r.Item == "BronzeNails").Amount, Is.EqualTo(32));

    // Swapping RailVehicle to 2x hull_floor_4x4_wood swaps out iron hull mats for 64 Wood while keeping base frame Iron 10
    var railWood = VehicleStarterPieceCore.BuildVehicleRequirements(
      VehicleVariant.Rail,
      PrefabConfig.VehicleShipInitPiece.HullFloor4X4Wood,
      PrefabRecipeConfig.GetHullMaterialRecipeConfig,
      railFrameBase);
    Assert.That(railWood.Single(r => r.Item == "BlackMetal").Amount, Is.EqualTo(24));
    Assert.That(railWood.Single(r => r.Item == "Iron").Amount, Is.EqualTo(10));
    Assert.That(railWood.Single(r => r.Item == "Iron").Recover, Is.True);
    Assert.That(railWood.Single(r => r.Item == "Wood").Amount, Is.EqualTo(64));
    Assert.That(railWood.Single(r => r.Item == "Wood").Recover, Is.False);
    Assert.That(railWood.Any(r => r.Item == "Bronze"), Is.False);
  }

  [Test]
  public void MergeRequirements_HandlesNullsEmptyAndZeroEntriesCleanly()
  {
    var merged = VehicleStarterPieceCore.MergeRequirements(
      new[]
      {
        null!,
        new RequirementConfig { Item = "", Amount = 5 },
        new RequirementConfig { Item = "Wood", Amount = 0 },
        new RequirementConfig { Item = "Wood", Amount = 4, Recover = true, AmountPerLevel = 1 }
      },
      new[]
      {
        new RequirementConfig { Item = "Wood", Amount = 6, Recover = true, AmountPerLevel = 2 },
        new RequirementConfig { Item = "Iron", Amount = 2, Recover = false }
      });

    Assert.That(merged, Has.Length.EqualTo(2));
    Assert.That(merged[0].Item, Is.EqualTo("Wood"));
    Assert.That(merged[0].Amount, Is.EqualTo(10));
    Assert.That(merged[0].Recover, Is.True);
    Assert.That(merged[0].AmountPerLevel, Is.EqualTo(3));
    Assert.That(merged[1].Item, Is.EqualTo("Iron"));
    Assert.That(merged[1].Amount, Is.EqualTo(2));
    Assert.That(merged[1].Recover, Is.False);

    Assert.That(VehicleStarterPieceCore.MergeRequirements(null, null), Is.Empty);
  }
}
