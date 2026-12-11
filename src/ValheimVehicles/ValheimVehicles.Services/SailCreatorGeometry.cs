using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure sail corner ordering, plane basis construction, and validation geometry
/// for <see cref="ValheimVehicles.Components.SailCreatorComponent"/>.
/// </summary>
public static class SailCreatorGeometry
{
  public const float MinimumPlaneAreaSqr = 0.000001f;
  public const float MinimumAxisSqr = 0.000001f;

  public static bool IsValidSailCornerCount(int sailSize)
  {
    return sailSize is 3 or 4;
  }

  public static bool IsCornerDistanceExceeded(
    Vector3 firstCorner,
    Vector3 candidateCorner,
    float maxDistanceSqr)
  {
    return (firstCorner - candidateCorner).sqrMagnitude > maxDistanceSqr;
  }

  public static Vector3 CalculateCentroid(IReadOnlyList<Vector3>? points)
  {
    if (points == null || points.Count == 0)
    {
      return Vector3.zero;
    }

    var center = Vector3.zero;
    for (var i = 0; i < points.Count; i++)
    {
      center += points[i];
    }

    return center / points.Count;
  }

  public static List<Vector3> OrderCorners(
    IReadOnlyList<Vector3>? worldCorners,
    Vector3 center)
  {
    return OrderCorners(
      worldCorners,
      center,
      Vector3.forward,
      Vector3.right,
      Vector3.up);
  }

  public static List<Vector3> OrderCorners(
    IReadOnlyList<Vector3>? worldCorners,
    Vector3 center,
    Vector3 referenceForward,
    Vector3 referenceRight,
    Vector3 referenceUp)
  {
    if (worldCorners == null || !IsValidSailCornerCount(worldCorners.Count))
    {
      return [];
    }

    if (!TryBuildStablePlaneBasis(
          worldCorners,
          referenceForward,
          referenceRight,
          referenceUp,
          out var right,
          out var up))
    {
      return [];
    }

    var projected = worldCorners
      .Select(point =>
      {
        var offset = point - center;
        return new SailCornerSortData(
          point,
          Vector3.Dot(offset, right),
          Vector3.Dot(offset, up));
      })
      .ToList();

    if (worldCorners.Count == 3)
    {
      var triangleTop = projected
        .OrderByDescending(point => point.Y)
        .ThenByDescending(point => point.X)
        .First();

      var triangleBottom = projected
        .Where(point => point != triangleTop)
        .OrderBy(point => point.X)
        .ToList();

      return
      [
        triangleBottom[0].World, // BL
        triangleBottom[1].World, // BR
        triangleTop.World // TOP
      ];
    }

    /*
     * Explicitly assign the four unordered points to the topology expected by
     * SailComponent instead of choosing an angular start index.
     *
     *   3 (TL) -------- 0 (TR)
     *     |              |
     *     |              |
     *   2 (BL) -------- 1 (BR)
     */
    var verticalOrder = projected
      .OrderByDescending(point => point.Y)
      .ThenByDescending(point => point.X)
      .ToList();

    var topRow = verticalOrder
      .Take(2)
      .OrderBy(point => point.X)
      .ToList();

    var bottomRow = verticalOrder
      .Skip(2)
      .Take(2)
      .OrderBy(point => point.X)
      .ToList();

    return
    [
      topRow[1].World, // 0 = TR
      bottomRow[1].World, // 1 = BR
      bottomRow[0].World, // 2 = BL
      topRow[0].World // 3 = TL
    ];
  }

  public static bool TryBuildStablePlaneBasis(
    IReadOnlyList<Vector3>? points,
    Vector3 referenceForward,
    Vector3 referenceRight,
    Vector3 referenceUp,
    out Vector3 right,
    out Vector3 up)
  {
    right = Vector3.zero;
    up = Vector3.zero;

    if (points == null || points.Count < 3)
    {
      return false;
    }

    var deterministicPoints = points
      .OrderBy(point => point.x)
      .ThenBy(point => point.y)
      .ThenBy(point => point.z)
      .ToList();

    var bestNormal = Vector3.zero;
    var bestNormalSqr = 0f;

    for (var i = 0; i < deterministicPoints.Count - 2; i++)
    {
      for (var j = i + 1; j < deterministicPoints.Count - 1; j++)
      {
        for (var k = j + 1; k < deterministicPoints.Count; k++)
        {
          var normal = Vector3.Cross(
            deterministicPoints[j] - deterministicPoints[i],
            deterministicPoints[k] - deterministicPoints[i]);

          var normalSqr = normal.sqrMagnitude;
          if (normalSqr <= bestNormalSqr)
          {
            continue;
          }

          bestNormal = normal;
          bestNormalSqr = normalSqr;
        }
      }
    }

    if (bestNormalSqr <= MinimumPlaneAreaSqr)
    {
      return false;
    }

    var normalDirection = OrientNormalDeterministically(
      bestNormal.normalized,
      referenceForward,
      referenceRight,
      referenceUp);

    up = Vector3.ProjectOnPlane(referenceUp, normalDirection);

    if (up.sqrMagnitude <= MinimumAxisSqr)
    {
      up = Vector3.ProjectOnPlane(referenceForward, normalDirection);
    }

    if (up.sqrMagnitude <= MinimumAxisSqr)
    {
      return false;
    }

    up.Normalize();

    right = Vector3.Cross(up, normalDirection);
    if (right.sqrMagnitude <= MinimumAxisSqr)
    {
      return false;
    }

    right.Normalize();
    return true;
  }

  public static Vector3 OrientNormalDeterministically(
    Vector3 normal,
    Vector3 referenceForward,
    Vector3 referenceRight,
    Vector3 referenceUp)
  {
    Vector3[] referenceAxes =
    [
      referenceForward,
      referenceRight,
      referenceUp
    ];

    var bestDot = 0f;
    var bestAbsoluteDot = float.NegativeInfinity;

    foreach (var axis in referenceAxes)
    {
      var dot = Vector3.Dot(normal, axis.normalized);
      var absoluteDot = Mathf.Abs(dot);

      if (absoluteDot <= bestAbsoluteDot)
      {
        continue;
      }

      bestAbsoluteDot = absoluteDot;
      bestDot = dot;
    }

    return bestDot < 0f ? -normal : normal;
  }

  private sealed class SailCornerSortData
  {
    public readonly Vector3 World;
    public readonly float X;
    public readonly float Y;

    public SailCornerSortData(Vector3 world, float x, float y)
    {
      World = world;
      X = x;
      Y = y;
    }
  }
}
