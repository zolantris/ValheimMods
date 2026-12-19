using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehiclePiecesCoreTests
{
  [Test]
  public void CanRemoveRigidbodyFromChild_FiltersProtectedPrefabs()
  {
    Assert.That(VehiclePiecesCore.CanRemoveRigidbodyFromChild(null), Is.False);
    Assert.That(VehiclePiecesCore.CanRemoveRigidbodyFromChild(""), Is.False);
    Assert.That(VehiclePiecesCore.CanRemoveRigidbodyFromChild("wood_floor"), Is.True);
    Assert.That(VehiclePiecesCore.CanRemoveRigidbodyFromChild(PrefabNames.ShipAnchorWood + "(Clone)"), Is.False);
    Assert.That(VehiclePiecesCore.CanRemoveRigidbodyFromChild(PrefabNames.WaterVehicleShip), Is.False);
    Assert.That(VehiclePiecesCore.CanRemoveRigidbodyFromChild(PrefabNames.VehiclePiecesContainer), Is.False);
    Assert.That(VehiclePiecesCore.CanRemoveRigidbodyFromChild(PrefabNames.SwivelPrefabName + "_1"), Is.False);
  }

  [Test]
  public void IsExcludedBoundsItem_MatchesShipAnchorOnly()
  {
    Assert.That(VehiclePiecesCore.IsExcludedBoundsItem(null), Is.False);
    Assert.That(VehiclePiecesCore.IsExcludedBoundsItem("wood_wall"), Is.False);
    Assert.That(VehiclePiecesCore.IsExcludedBoundsItem(PrefabNames.ShipAnchorWood + "(Clone)"), Is.True);
  }

  [Test]
  public void IsEraserCubeOverlappingChunk_HandlesPartialFullEnclosureAndDisjoint()
  {
    var chunk = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));

    // Partial overlap
    var partial = new Bounds(new Vector3(3f, 0f, 0f), new Vector3(4f, 4f, 4f));
    Assert.That(VehiclePiecesCore.IsEraserCubeOverlappingChunk(chunk, partial), Is.True);

    // Regression: eraser cube completely encloses chunk (none of eraser's corners are inside chunk)
    var enclosing = new Bounds(Vector3.zero, new Vector3(20f, 20f, 20f));
    Assert.That(VehiclePiecesCore.IsEraserCubeOverlappingChunk(chunk, enclosing), Is.True);

    // Disjoint
    var disjoint = new Bounds(new Vector3(50f, 0f, 0f), new Vector3(2f, 2f, 2f));
    Assert.That(VehiclePiecesCore.IsEraserCubeOverlappingChunk(chunk, disjoint), Is.False);
  }

  [Test]
  public void TryComputeCombinedBounds_EncapsulatesAllOrReturnsFalseWhenEmpty()
  {
    Assert.That(VehiclePiecesCore.TryComputeCombinedBounds(null, out _), Is.False);
    Assert.That(VehiclePiecesCore.TryComputeCombinedBounds(new List<Bounds>(), out _), Is.False);

    var boundsList = new List<Bounds>
    {
      new Bounds(new Vector3(-2f, 0f, 0f), Vector3.one * 2f),
      new Bounds(new Vector3(4f, 2f, 0f), Vector3.one * 2f)
    };

    Assert.That(VehiclePiecesCore.TryComputeCombinedBounds(boundsList, out var combined), Is.True);
    Assert.That(combined.min, Is.EqualTo(new Vector3(-3f, -1f, -1f)));
    Assert.That(combined.max, Is.EqualTo(new Vector3(5f, 3f, 1f)));
  }

  [Test]
  public void GetEraserAreaSize_UsesAbsoluteScaleOrFallsBackToDefault()
  {
    Assert.That(VehiclePiecesCore.GetEraserAreaSize(new Vector3(4f, 6f, 8f)), Is.EqualTo(new Vector3(4f, 6f, 8f)));
    Assert.That(VehiclePiecesCore.GetEraserAreaSize(new Vector3(-2f, -3f, -5f)), Is.EqualTo(new Vector3(2f, 3f, 5f)));
    Assert.That(VehiclePiecesCore.GetEraserAreaSize(Vector3.zero), Is.EqualTo(Vector3.one * VehiclePiecesCore.DefaultEraserAreaSize));
    Assert.That(
      VehiclePiecesCore.GetEraserAreaSize(new Vector3(float.NaN, float.PositiveInfinity, float.NegativeInfinity)),
      Is.EqualTo(Vector3.one * VehiclePiecesCore.DefaultEraserAreaSize));
  }

  [Test]
  public void IsTargetOverlappingEraserArea_ChecksPointContainmentAndBoundsIntersection()
  {
    var eraserArea = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));

    // Point inside area, no bounds provided
    Assert.That(VehiclePiecesCore.IsTargetOverlappingEraserArea(eraserArea, new Vector3(1f, 0f, -1f)), Is.True);

    // Point outside area, no bounds provided
    Assert.That(VehiclePiecesCore.IsTargetOverlappingEraserArea(eraserArea, new Vector3(10f, 0f, 0f)), Is.False);

    // Point outside area, but target bounds overlap eraser area
    var overlappingTarget = new Bounds(new Vector3(5f, 0f, 0f), new Vector3(8f, 2f, 2f));
    Assert.That(
      VehiclePiecesCore.IsTargetOverlappingEraserArea(eraserArea, new Vector3(5f, 0f, 0f), overlappingTarget),
      Is.True);

    // Point outside area and target bounds disjoint
    var disjointTarget = new Bounds(new Vector3(20f, 0f, 0f), new Vector3(2f, 2f, 2f));
    Assert.That(
      VehiclePiecesCore.IsTargetOverlappingEraserArea(eraserArea, new Vector3(20f, 0f, 0f), disjointTarget),
      Is.False);
  }

  [Test]
  public void EraserPrefabMatchers_MatchSailAndWaterMaskErasersAndSpriteName()
  {
    Assert.That(VehicleChunkController.IsShipSailEraser(PrefabNames.ShipSailEraser), Is.True);
    Assert.That(VehicleChunkController.IsShipSailEraser(PrefabNames.ShipSailEraser + "(Clone)"), Is.True);
    Assert.That(VehicleChunkController.IsShipSailEraser(PrefabNames.ShipChunkBoundaryEraser), Is.False);
    Assert.That(VehicleChunkController.IsShipSailEraser(""), Is.False);
    Assert.That(VehicleChunkController.IsShipSailEraser(null!), Is.False);

    Assert.That(VehicleChunkController.IsShipWaterMaskEraser(PrefabNames.ShipWaterMaskEraser), Is.True);
    Assert.That(VehicleChunkController.IsShipWaterMaskEraser(PrefabNames.ShipWaterMaskEraser + "(Clone)"), Is.True);
    Assert.That(VehicleChunkController.IsShipWaterMaskEraser(PrefabNames.ShipChunkBoundaryEraser), Is.False);
    Assert.That(VehicleChunkController.IsShipWaterMaskEraser(""), Is.False);
    Assert.That(VehicleChunkController.IsShipWaterMaskEraser(null!), Is.False);

    Assert.That(SpriteNames.SailDeleteIcon, Is.EqualTo("remove_sails"));
    Assert.That(SpriteNames.WaterOpacityBucketReset, Is.EqualTo("water_opacity_bucket_reset"));
    Assert.That(SpriteNames.GetRamBladeName("top"), Is.EqualTo("ram_blade_top"));
    Assert.That(SpriteNames.GetCustomMastName(PrefabNames.MastLevels.ONE), Is.EqualTo(PrefabNames.GetMastByLevelFromAssetBundle(PrefabNames.MastLevels.ONE)));
    Assert.That(SpriteNames.GetRamStakeName("wood", 1), Is.EqualTo("ram_stake_wood_1x2"));
    Assert.That(SpriteNames.GetRamStakeName("iron", 2), Is.EqualTo("ram_stake_iron_2x4"));
  }

  [Test]
  public void IsReadyForBoundsExpansion_EnforcesInitWaitOwnerSwitchAndNinetyPercentLoadedRatio()
  {
    // Uninitialized or invalid timestamps block expansion
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(10f, -1f, 0f, 10, 10), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(float.NaN, 0f, 0f, 10, 10), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(10f, float.PositiveInfinity, 0f, 10, 10), Is.False);

    // Blocks during first 5 seconds after initialization
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(14.99f, 10f, 0f, 10, 10), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(15.0f, 10f, 0f, 10, 10), Is.True);

    // Blocks during 5 seconds after an ownership switch
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(24.5f, 10f, 20f, 10, 10), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(25.0f, 10f, 20f, 10, 10), Is.True);

    // Blocks when fewer than 90% of expected pieces are loaded
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(20f, 10f, 0f, 0, 10), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(20f, 10f, 0f, 8, 10), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(20f, 10f, 0f, 89, 100), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(20f, 10f, 0f, 90, 100), Is.True);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(20f, 10f, 0f, 100, 100), Is.True);

    // Brand-new empty vehicle (0 expected pieces) can expand once init wait elapses
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(14.9f, 10f, 0f, 0, 0), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(15.0f, 10f, 0f, 0, 0), Is.True);

    // Invalid optional guard/ratio parameters fall back to defaults safely
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(14.9f, 10f, 0f, 10, 10, -1f, float.NaN), Is.False);
    Assert.That(VehiclePiecesCore.IsReadyForBoundsExpansion(15.0f, 10f, 0f, 9, 10, float.NaN, float.NaN), Is.True);
  }

  [Test]
  public void CanAttachOnboardItem_AllowsOnlyDynamicItemDropsAndRejectsStaticWorldObjects()
  {
    // Dynamic dropped item (ItemDrop + non-kinematic Rigidbody, no static world component)
    Assert.That(VehiclePiecesCore.CanAttachOnboardItem(true, true, false), Is.True);

    // Rejects static world pickables/plants/rocks on the item layer
    Assert.That(VehiclePiecesCore.CanAttachOnboardItem(false, false, true), Is.False);
    Assert.That(VehiclePiecesCore.CanAttachOnboardItem(true, true, true), Is.False);
    Assert.That(VehiclePiecesCore.CanAttachOnboardItem(true, false, false), Is.False);
    Assert.That(VehiclePiecesCore.CanAttachOnboardItem(false, true, false), Is.False);
  }
}
