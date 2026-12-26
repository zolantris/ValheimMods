using System;
using NUnit.Framework;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
public class PrefabNamesTests
{
  [SetUp]
  public void SetUp()
  {
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (_, _) => {};
  }

  [TearDown]
  public void TearDown()
  {
    LoggerProvider.ResetForTesting();
  }

  [TestCase(PrefabNames.PrefabSizeVariant.None, "", 1)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByOneByTwo, "2x1x2", 3)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByOneByEight, "2x1x8", 16)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByTwoByTwo, "2x2x2", 4)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByTwoByFour, "2x2x4", 8)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByTwoByEight, "2x2x8", 16)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByOne, "2x1", 2)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByTwo, "2x2", 4)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByThree, "2x3", 6)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByFour, "2x4", 8)]
  [TestCase(PrefabNames.PrefabSizeVariant.TwoByEight, "2x8", 16)]
  [TestCase(PrefabNames.PrefabSizeVariant.FourByFour, "4x4", 16)]
  [TestCase(PrefabNames.PrefabSizeVariant.FourByEight, "4x8", 32)]
  public void SizeVariant_NameAndArea_ReturnExpectedValues(PrefabNames.PrefabSizeVariant variant, string expectedName, int expectedArea)
  {
    Assert.That(PrefabNames.GetPrefabSizeVariantName(variant), Is.EqualTo(expectedName));
    Assert.That(PrefabNames.GetPrefabSizeArea(variant), Is.EqualTo(expectedArea));
  }

  [Test]
  public void SizeVariant_InvalidEnum_HandledCleanly()
  {
    var invalid = (PrefabNames.PrefabSizeVariant)999;
    Assert.That(PrefabNames.GetPrefabSizeVariantName(invalid), Is.EqualTo(""));
    Assert.Throws<ArgumentOutOfRangeException>(() => PrefabNames.GetPrefabSizeArea(invalid));
  }

  [Test]
  public void HullAndRamNameBuilders_ProduceExpectedPrefabNames()
  {
    Assert.That(PrefabNames.GetDirectionName(PrefabNames.DirectionVariant.Left), Is.EqualTo("left"));

    Assert.That(PrefabNames.GetHullProwVariants(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByFour),
      Is.EqualTo($"{PrefabNames.HullProw}_Iron_2x4"));
    Assert.That(PrefabNames.GetHullProwVariants(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo),
      Is.EqualTo($"{PrefabNames.HullProw}_Wood_2x2"));

    Assert.That(PrefabNames.GetHullPrefabV4Name("base", HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo, PrefabNames.DirectionVariant.Left),
      Is.EqualTo("base_left_Iron_left"));
    Assert.That(PrefabNames.GetHullPrefabV4Name("base", HullMaterial.Wood, null, null),
      Is.EqualTo("base_Wood"));

    Assert.That(PrefabNames.GetHullProwRibVariants(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo, PrefabNames.DirectionVariant.Right, "v1"),
      Is.EqualTo($"{PrefabNames.HullProwRib}_v1_2x2_Iron_right"));
    Assert.That(PrefabNames.GetHullProwRibVariants(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo, null, "v1"),
      Is.EqualTo($"{PrefabNames.HullProwRib}_v1_2x2_Wood"));

    Assert.That(PrefabNames.GetHullRibName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo),
      Is.EqualTo($"{PrefabNames.HullRib_BaseName}_Iron"));
    Assert.That(PrefabNames.GetHullRibName(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwoByFour),
      Is.EqualTo($"{PrefabNames.HullRib_BaseName}_2x2x4_Wood"));

    Assert.That(PrefabNames.GetHullRibCornerName(HullMaterial.Iron, null, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo),
      Is.EqualTo($"{PrefabNames.HullRibCorner}_Iron"));
    Assert.That(PrefabNames.GetHullRibCornerName(HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.TwoByTwoByFour),
      Is.EqualTo($"{PrefabNames.HullRibCorner}_2x2x4_Left_Wood"));

    Assert.That(PrefabNames.GetHullRibCornerFloorName(HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.None),
      Is.EqualTo($"{PrefabNames.HullRibCornerFloor}_left_Wood"));
    Assert.That(PrefabNames.GetHullRibCornerFloorName(HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo),
      Is.EqualTo($"{PrefabNames.HullRibCornerFloor}_left_Wood"));
    Assert.That(PrefabNames.GetHullRibCornerFloorName(HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.TwoByTwoByFour),
      Is.EqualTo($"{PrefabNames.HullRibCornerFloor}_2x2x4_right_Iron"));

    Assert.That(PrefabNames.GetHullSlabName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour),
      Is.EqualTo($"{PrefabNames.HullSlab}_Iron_4x4"));
    Assert.That(PrefabNames.GetHullWallName(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByEight),
      Is.EqualTo($"{PrefabNames.HullWall}_Wood_2x8"));

    Assert.That(PrefabNames.GetShipHullCenterName(HullMaterial.Iron), Is.EqualTo(PrefabNames.ShipHullCenterIronPrefabName));
    Assert.That(PrefabNames.GetShipHullCenterName(HullMaterial.Wood), Is.EqualTo(PrefabNames.ShipHullCenterWoodPrefabName));
    Assert.That(PrefabNames.GetShipHullCenterName("Unknown"), Is.EqualTo(""));

    Assert.That(PrefabNames.GetRamBladeName("TOP"), Does.Contain("_top_"));
    Assert.That(PrefabNames.GetRamStakeName("tier1", 1), Does.EndWith("_1x2"));
    Assert.That(PrefabNames.GetRamStakeName("tier1", 2), Does.EndWith("_2x4"));
  }

  [Test]
  public void MastValidation_And_Predicates_WorkAsExpected()
  {
    Assert.That(PrefabNames.GetMastByLevelFromAssetBundle(PrefabNames.MastLevels.ONE), Is.EqualTo("mast_level_1"));
    Assert.That(PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.TWO), Is.EqualTo($"{PrefabNames.CustomMast}_level_2"));
    Assert.That(PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.THREE), Is.EqualTo($"{PrefabNames.CustomMast}_level_3"));
    Assert.Throws<ArgumentException>(() => PrefabNames.ValidateMastTypeName("invalid"));

    Assert.That(PrefabNames.IsVehicleCollider(PrefabNames.WaterVehicleBlockingCollider + "_1"), Is.True);
    Assert.That(PrefabNames.IsVehicleCollider(PrefabNames.ConvexHull + "_1"), Is.True);
    Assert.That(PrefabNames.IsVehicleCollider("random_piece"), Is.False);

    Assert.That(PrefabNames.IsVehiclePiecesContainer(PrefabNames.VehiclePiecesContainer + "_1"), Is.True);
    Assert.That(PrefabNames.IsVehiclePiecesContainer("other"), Is.False);

    Assert.That(PrefabNames.IsVehicleTreadCollider(PrefabNames.ConvexTreadCollider + "_1"), Is.True);
    Assert.That(PrefabNames.IsVehicleTreadCollider("other"), Is.False);

    Assert.That(PrefabNames.IsHull(PrefabNames.ShipHullCenterWoodPrefabName), Is.True);
    Assert.That(PrefabNames.IsHull(PrefabNames.HullWall + "_Wood_2x2"), Is.True);
    Assert.That(PrefabNames.IsHull(PrefabNames.HullFloor4X4Wood), Is.True);
    Assert.That(PrefabNames.IsHull(PrefabNames.HullFloor4X4Iron), Is.True);
    Assert.That(PrefabNames.IsHull(PrefabNames.HullFloor2X2Wood), Is.True);
    Assert.That(PrefabNames.IsHull(PrefabNames.HullFloor2X2Iron), Is.True);
    Assert.That(PrefabNames.IsHull("wood_floor"), Is.False);

    Assert.That(PrefabNames.IsVehicle(PrefabNames.WaterVehicleShip), Is.True);
    Assert.That(PrefabNames.IsVehicle(PrefabNames.LandVehicle), Is.True);
    Assert.That(PrefabNames.IsVehicle(PrefabNames.RailVehicle), Is.True);
    Assert.That(PrefabNames.IsVehicle("Karve"), Is.False);
  }
}
