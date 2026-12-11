using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure, headless culling rules and occlusion timer tracking for
/// <see cref="ValheimVehicles.Components.VehicleCameraCullingComponent"/>.
/// </summary>
public sealed class VehicleCameraCullingCore
{
  public const float OcclusionIntervalMultiplier = 3f;

  private readonly Dictionary<int, float> _occlusionTimeById = new();

  public static bool IsNeverOccludedPrefabName(string? objectName)
  {
    if (string.IsNullOrEmpty(objectName)) return false;
    return objectName!.StartsWith(PrefabNames.ShipAnchorWood) ||
           objectName.StartsWith(PrefabNames.ShipSteeringWheel);
  }

  public static bool IsWithinKeepDistance(
    Vector3 objectPosition,
    Vector3 playerPosition,
    float keepDistance)
  {
    if (keepDistance <= 0f) return false;
    var delta = objectPosition - playerPosition;
    return delta.sqrMagnitude < keepDistance * keepDistance;
  }

  public static bool StepDebounce(
    ref float debounceAccumulator,
    float fixedDeltaTime,
    float interval,
    out float elapsed)
  {
    if (debounceAccumulator < interval)
    {
      debounceAccumulator += fixedDeltaTime;
      elapsed = 0f;
      return false;
    }

    elapsed = debounceAccumulator;
    debounceAccumulator = 0f;
    return true;
  }

  public bool UpdateOcclusionTimer(
    int objectId,
    bool isOccluded,
    float elapsed,
    float occlusionInterval)
  {
    if (!isOccluded)
    {
      if (_occlusionTimeById.ContainsKey(objectId))
      {
        _occlusionTimeById[objectId] = 0f;
      }

      return false;
    }

    if (!_occlusionTimeById.TryGetValue(objectId, out var accumulated))
    {
      accumulated = 0f;
    }

    accumulated += elapsed;
    _occlusionTimeById[objectId] = accumulated;

    return accumulated > occlusionInterval * OcclusionIntervalMultiplier;
  }

  public float GetAccumulatedOcclusionTime(int objectId)
  {
    return _occlusionTimeById.TryGetValue(objectId, out var value) ? value : 0f;
  }

  public void Clear()
  {
    _occlusionTimeById.Clear();
  }
}
