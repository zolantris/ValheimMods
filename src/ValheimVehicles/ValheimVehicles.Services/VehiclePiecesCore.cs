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

  public const float DefaultEraserAreaSize = 4f;

  /// <summary>
  /// Full AABB overlap check between a chunk and an eraser cube, including when
  /// the eraser cube completely encloses the chunk.
  /// </summary>
  public static bool IsEraserCubeOverlappingChunk(Bounds chunkBounds, Bounds eraserCubeBounds)
  {
    return chunkBounds.Intersects(eraserCubeBounds);
  }

  /// <summary>
  /// Computes a valid positive eraser area size from a transform scale, falling back to
  /// <see cref="DefaultEraserAreaSize"/> on any non-positive or non-finite axis.
  /// </summary>
  public static Vector3 GetEraserAreaSize(Vector3 scale)
  {
    var x = !float.IsNaN(scale.x) && !float.IsInfinity(scale.x) && Mathf.Abs(scale.x) > 0.001f
      ? Mathf.Abs(scale.x)
      : DefaultEraserAreaSize;
    var y = !float.IsNaN(scale.y) && !float.IsInfinity(scale.y) && Mathf.Abs(scale.y) > 0.001f
      ? Mathf.Abs(scale.y)
      : DefaultEraserAreaSize;
    var z = !float.IsNaN(scale.z) && !float.IsInfinity(scale.z) && Mathf.Abs(scale.z) > 0.001f
      ? Mathf.Abs(scale.z)
      : DefaultEraserAreaSize;
    return new Vector3(x, y, z);
  }

  /// <summary>
  /// Returns true if a target's prefab point is inside the eraser area OR its bounds overlap the eraser area.
  /// </summary>
  public static bool IsTargetOverlappingEraserArea(
    Bounds eraserAreaBounds,
    Vector3 targetPoint,
    Bounds? targetBounds = null)
  {
    var min = eraserAreaBounds.min;
    var max = eraserAreaBounds.max;
    if (targetPoint.x >= min.x && targetPoint.x <= max.x &&
        targetPoint.y >= min.y && targetPoint.y <= max.y &&
        targetPoint.z >= min.z && targetPoint.z <= max.z)
    {
      return true;
    }

    if (targetBounds.HasValue && eraserAreaBounds.Intersects(targetBounds.Value)) return true;
    return false;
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
