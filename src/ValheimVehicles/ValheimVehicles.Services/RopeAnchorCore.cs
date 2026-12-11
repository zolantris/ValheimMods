using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure identifier for a rope attachment endpoint (persistent target ID + attachment point index).
/// </summary>
public readonly struct RopeAttachmentTarget : IEquatable<RopeAttachmentTarget>
{
  public int Id { get; }
  public byte Index { get; }

  public RopeAttachmentTarget(int id, byte index)
  {
    Id = id;
    Index = index;
  }

  public override int GetHashCode()
  {
    unchecked
    {
      return (Id * 397) ^ Index;
    }
  }

  public bool Equals(RopeAttachmentTarget other)
  {
    return Id == other.Id && Index == other.Index;
  }

  public override bool Equals(object? obj)
  {
    return obj is RopeAttachmentTarget target && Equals(target);
  }

  public static bool operator ==(RopeAttachmentTarget a, RopeAttachmentTarget b)
  {
    return a.Equals(b);
  }

  public static bool operator !=(RopeAttachmentTarget a, RopeAttachmentTarget b)
  {
    return !a.Equals(b);
  }
}

/// <summary>
/// Pure rope distance, attachment selection, dock validation, and ZDO target reconciliation logic
/// for <see cref="ValheimVehicles.Components.RopeAnchorComponent"/>.
/// </summary>
public static class RopeAnchorCore
{
  public const float DefaultMaxRopeDistance = 64f;
  public const float RopeBreakSlackAllowance = 8f;
  public const float SpringMaxDistanceSlack = 2f;
  public const float DockRopeColliderSize = 0.1f;
  public const float StandardRopeColliderSize = 0.3f;

  public const string DockRequiresVehicleAndLandMessage =
    "A dock clamp must connect a vehicle to land.";

  public const string DockRequiresOtherDockMessage =
    "A dock clamp must connect to another dock clamp.";

  private static readonly Dictionary<string, string[]> DefaultAttachmentPoints =
    CreateDefaultAttachmentPoints();

  public static Dictionary<string, string[]> CreateDefaultAttachmentPoints()
  {
    return new Dictionary<string, string[]>
    {
      [$"{PrefabNames.DockAttachpoint}(Clone)"] = ["attachpoint"],
      ["Karve(Clone)"] =
      [
        "ship/ropes/mastrope",
        "ship/ropes/RopeAttachLeft_bottom_front",
        "ship/ropes/RopeAttachLeft_bottom_back",
        "ship/ropes/RopeAttachRight_bottom_front (1)",
        "ship/ropes/RopeAttachRight_bottom_back (1)"
      ],
      ["VikingShip(Clone)"] =
      [
        "interactive/front",
        "interactive/mast",
        "interactive/ladder_right",
        "interactive/ladder_left",
        "ship/visual/ropes/RopeAttachLeft_bottom_front",
        "ship/visual/ropes/RopeAttachLeft_bottom_back",
        "ship/visual/ropes/RopeAttachRight_bottom_front (1)",
        "ship/visual/ropes/RopeAttachRight_bottom_back (1)"
      ],
      ["Deer(Clone)"] = ["Visual/CG/Pelvis/Spine/Spine1/Spine2/Neck"],
      ["Boar(Clone)"] = ["Visual/CG/Pelvis/Spine/Spine1/Spine2/Neck"],
      ["Boar_piggy(Clone)"] = ["Visual/CG/Pelvis/Spine/Spine1/Spine2/Neck"],
      ["Neck(Clone)"] = ["Visual/Armature/Hips/Spine/Spine1/Neck"]
    };
  }

  public static bool IsDockAnchorName(string? objectName)
  {
    return !string.IsNullOrEmpty(objectName) &&
           objectName!.StartsWith(PrefabNames.DockAttachpoint, StringComparison.Ordinal);
  }

  public static float ComputeMaxRopeDistance(
    bool isDockAnchor,
    float dockVerticalHeight,
    float defaultMaxDistance = DefaultMaxRopeDistance)
  {
    return isDockAnchor
      ? Mathf.Max(dockVerticalHeight, defaultMaxDistance)
      : defaultMaxDistance;
  }

  public static bool ShouldBreakRope(
    float currentDistance,
    float maxRopeDistance,
    float attachDistance,
    float slackAllowance = RopeBreakSlackAllowance)
  {
    return currentDistance > maxRopeDistance ||
           currentDistance > attachDistance + slackAllowance;
  }

  public static float ComputeSpringMaxDistance(
    float attachDistance,
    float springSlack = SpringMaxDistanceSlack)
  {
    return attachDistance + springSlack;
  }

  public static float GetRopeColliderSize(bool isDockAnchor)
  {
    return isDockAnchor ? DockRopeColliderSize : StandardRopeColliderSize;
  }

  public static string GetRopeObjectName(bool isDockAnchor)
  {
    var ropeType = isDockAnchor ? "dock_rope" : "rope";
    return $"valheim_vehicles_{ropeType}";
  }

  public static bool TryGetAttachmentPointPath(
    string? prefabName,
    byte index,
    out string? path)
  {
    path = null;
    if (string.IsNullOrEmpty(prefabName))
    {
      return false;
    }

    if (DefaultAttachmentPoints.TryGetValue(prefabName!, out var points) &&
        index < points.Length)
    {
      path = points[index];
      return true;
    }

    return false;
  }

  public static bool TryGetAttachmentPointPaths(
    string? prefabName,
    out string[]? paths)
  {
    paths = null;
    if (string.IsNullOrEmpty(prefabName))
    {
      return false;
    }

    return DefaultAttachmentPoints.TryGetValue(prefabName!, out paths);
  }

  /// <summary>
  /// Finds the index of the closest non-null attachment position within <paramref name="maxRopeDistance"/>.
  /// Compares squared distances against <c>maxRopeDistance * maxRopeDistance</c>.
  /// </summary>
  public static byte FindClosestAttachmentIndex(
    Vector3 referencePosition,
    IReadOnlyList<Vector3?>? attachmentPositions,
    float maxRopeDistance)
  {
    if (attachmentPositions == null || attachmentPositions.Count == 0 || maxRopeDistance <= 0f)
    {
      return 0;
    }

    byte bestIndex = 0;
    var bestDistanceSqr = maxRopeDistance * maxRopeDistance;
    var count = Mathf.Min(attachmentPositions.Count, byte.MaxValue + 1);

    for (var i = 0; i < count; i++)
    {
      var candidate = attachmentPositions[i];
      if (!candidate.HasValue)
      {
        continue;
      }

      var distanceSqr = (referencePosition - candidate.Value).sqrMagnitude;
      if (distanceSqr < bestDistanceSqr)
      {
        bestIndex = (byte)i;
        bestDistanceSqr = distanceSqr;
      }
    }

    return bestIndex;
  }

  public static bool ValidateDockConnection(
    bool isLocalDockAnchor,
    bool isTargetDockAnchor,
    bool hasLocalVehicle,
    bool hasTargetVehicle,
    out string? errorMessage)
  {
    errorMessage = null;

    if (!isLocalDockAnchor && !isTargetDockAnchor)
    {
      return true;
    }

    if (hasLocalVehicle == hasTargetVehicle)
    {
      errorMessage = DockRequiresVehicleAndLandMessage;
      return false;
    }

    var landAnchorIsDock = hasLocalVehicle ? isTargetDockAnchor : isLocalDockAnchor;
    if (!landAnchorIsDock)
    {
      errorMessage = DockRequiresOtherDockMessage;
      return false;
    }

    return true;
  }

  public static bool ShouldUseLocalSpaceRope(
    bool hasTargetRigidbody,
    bool sameParent,
    bool sameRigidbody)
  {
    return (!hasTargetRigidbody && sameParent) || sameRigidbody;
  }

  public static void ReconcileRopeTargets(
    IReadOnlyList<RopeAttachmentTarget> existingTargets,
    IReadOnlyCollection<RopeAttachmentTarget> desiredTargets,
    out List<int> indicesToRemove,
    out List<RopeAttachmentTarget> targetsToAdd)
  {
    indicesToRemove = [];
    targetsToAdd = [];

    var desiredSet = desiredTargets as HashSet<RopeAttachmentTarget> ??
                     new HashSet<RopeAttachmentTarget>(desiredTargets);

    var existingSet = new HashSet<RopeAttachmentTarget>();
    for (var i = 0; i < existingTargets.Count; i++)
    {
      var target = existingTargets[i];
      if (!desiredSet.Contains(target))
      {
        indicesToRemove.Add(i);
      }
      else
      {
        existingSet.Add(target);
      }
    }

    foreach (var desired in desiredSet)
    {
      if (!existingSet.Contains(desired))
      {
        targetsToAdd.Add(desired);
      }
    }
  }
}
