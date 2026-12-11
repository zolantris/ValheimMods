using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure C# piece classification and bounds math extracted from VehiclePiecesController.
/// </summary>
public static class VehiclePiecesCore
{
  public static bool CanRemoveRigidbodyFromChild(string? name)
  {
    if (string.IsNullOrEmpty(name)) return false;

    return !RamPrefabRegistry.IsRam(name!) &&
           !name!.Contains(PrefabNames.ShipAnchorWood) &&
           !PrefabNames.IsVehicle(name) &&
           !PrefabNames.IsVehiclePiecesContainer(name) &&
           !name.StartsWith(PrefabNames.SwivelPrefabName);
  }

  public static bool IsExcludedBoundsItem(string? name)
  {
    if (string.IsNullOrEmpty(name)) return false;
    return name!.StartsWith(PrefabNames.ShipAnchorWood);
  }

  /// <summary>
  /// Full AABB overlap check between a chunk and an eraser cube, including when
  /// the eraser cube completely encloses the chunk.
  /// </summary>
  public static bool IsEraserCubeOverlappingChunk(Bounds chunkBounds, Bounds eraserCubeBounds)
  {
    return chunkBounds.Intersects(eraserCubeBounds);
  }

  public static bool TryComputeCombinedBounds(IReadOnlyList<Bounds>? pieceBounds, out Bounds combined)
  {
    if (pieceBounds == null || pieceBounds.Count == 0)
    {
      combined = default;
      return false;
    }

    combined = pieceBounds[0];
    for (var i = 1; i < pieceBounds.Count; i++)
    {
      combined.Encapsulate(pieceBounds[i]);
    }
    return true;
  }
}
