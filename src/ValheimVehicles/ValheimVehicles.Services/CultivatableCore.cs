using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Computed UV offset, scale, and rotation parameters for a cultivatable piece's material.
/// </summary>
public readonly struct CultivatableUvParams
{
  public Vector2 Offset { get; }
  public Vector2 Scale { get; }
  public float Rotation { get; }

  public CultivatableUvParams(Vector2 offset, Vector2 scale, float rotation)
  {
    Offset = offset;
    Scale = scale;
    Rotation = rotation;
  }
}

/// <summary>
/// Pure headless logic for <c>CultivatableComponent</c>: UV projection math and
/// parent-to-child persistent ID tracking.
/// </summary>
public sealed class CultivatableCore
{
  public const float DefaultTextureScale = 8f;

  private readonly Dictionary<int, List<int>> _childObjects = new();

  public int ParentCount => _childObjects.Count;

  /// <summary>
  /// Computes the UV offset, scale, and normalized rotation for a cultivatable surface.
  /// Uses local transform values when parented, or world transform values when unparented.
  /// </summary>
  public static CultivatableUvParams ComputeUvParams(
    bool hasParent,
    Vector3 worldPosition,
    Vector3 localPosition,
    float worldYawDegrees,
    float localYawDegrees,
    Vector3 localScale,
    float textureScale = DefaultTextureScale)
  {
    var safeTextureScale =
      float.IsNaN(textureScale) || float.IsInfinity(textureScale) || textureScale <= 0f
        ? DefaultTextureScale
        : textureScale;

    var pos = hasParent ? localPosition : worldPosition;
    var yaw = hasParent ? localYawDegrees : worldYawDegrees;

    var uvOffset = new Vector2(0f - pos.x, 0f - pos.z) / safeTextureScale;
    var uvRotation = (0f - yaw) / 360f;
    var uvScale = new Vector2(localScale.x, localScale.z) / safeTextureScale;

    return new CultivatableUvParams(uvOffset, uvScale, uvRotation);
  }

  /// <summary>
  /// Registers a child persistent ID under a parent persistent ID.
  /// Rejects zero IDs, self-parenting, and duplicate entries.
  /// </summary>
  public bool AddChild(int parentId, int childId)
  {
    if (parentId == 0 || childId == 0 || parentId == childId)
    {
      return false;
    }

    if (!_childObjects.TryGetValue(parentId, out var list))
    {
      list = new List<int>();
      _childObjects.Add(parentId, list);
    }
    else if (list.Contains(childId))
    {
      return false;
    }

    list.Add(childId);
    return true;
  }

  /// <summary>
  /// Attempts to retrieve the registered children for a parent persistent ID.
  /// </summary>
  public bool TryGetChildren(int parentId, out IReadOnlyList<int> children)
  {
    if (_childObjects.TryGetValue(parentId, out var list))
    {
      children = list;
      return true;
    }

    children = Array.Empty<int>();
    return false;
  }

  /// <summary>
  /// Removes and returns the list of child persistent IDs for the given parent,
  /// or <c>null</c> if the parent has no registered children.
  /// </summary>
  public List<int>? TakeChildren(int parentId)
  {
    if (!_childObjects.TryGetValue(parentId, out var list))
    {
      return null;
    }

    _childObjects.Remove(parentId);
    return list;
  }

  /// <summary>
  /// Removes a parent entry from the registry.
  /// </summary>
  public bool RemoveParent(int parentId)
  {
    return _childObjects.Remove(parentId);
  }

  /// <summary>
  /// Clears all parent-child registrations.
  /// </summary>
  public void Clear()
  {
    _childObjects.Clear();
  }
}
