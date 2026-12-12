using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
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
}
