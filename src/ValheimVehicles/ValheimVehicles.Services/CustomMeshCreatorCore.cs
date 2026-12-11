using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Components;

namespace ValheimVehicles.Services;

public enum MeshCreationReadiness
{
  Waiting,
  Ready,
  ResetRequired
}

/// <summary>
/// Pure readiness and bounds math for <see cref="CustomMeshCreatorComponent"/>.
/// </summary>
public static class CustomMeshCreatorCore
{
  public static int GetRequiredPointCount(CustomMeshCreatorComponent.MeshCreatorTypeEnum creatorType)
  {
    return creatorType switch
    {
      CustomMeshCreatorComponent.MeshCreatorTypeEnum.WaterMask => 8,
      _ => throw new ArgumentOutOfRangeException(nameof(creatorType), creatorType, null)
    };
  }

  public static MeshCreationReadiness EvaluateReadiness(
    int activeCount,
    int expectedCount,
    bool hasNullEntry)
  {
    if (hasNullEntry) return MeshCreationReadiness.ResetRequired;
    if (activeCount == expectedCount) return MeshCreationReadiness.Ready;
    if (activeCount < expectedCount) return MeshCreationReadiness.Waiting;
    return MeshCreationReadiness.ResetRequired;
  }

  public static Bounds ComputeLocalBounds(IReadOnlyList<Vector3> localPositions)
  {
    if (localPositions == null || localPositions.Count == 0)
    {
      return new Bounds(Vector3.zero, Vector3.zero);
    }

    var bounds = new Bounds(localPositions[0], Vector3.zero);
    for (var i = 1; i < localPositions.Count; i++)
    {
      bounds.Encapsulate(localPositions[i]);
    }

    return bounds;
  }

  public static Vector3 ComputeMeshWorldPosition(
    Vector3 creatorWorldPosition,
    Vector3 creatorLocalPosition,
    Vector3 boundsCenter)
  {
    return creatorWorldPosition + (boundsCenter - creatorLocalPosition);
  }
}
