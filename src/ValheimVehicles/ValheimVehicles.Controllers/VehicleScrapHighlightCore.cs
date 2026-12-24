using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Controllers;

public readonly struct ScrapHighlightCircle
{
  public ScrapHighlightCircle(Vector3 localCenter, float radius, float minLocalY = 0.25f, float maxLocalY = 3.25f)
  {
    LocalCenter = localCenter;
    Radius = radius;
    MinLocalY = minLocalY;
    MaxLocalY = maxLocalY;
  }

  public Vector3 LocalCenter { get; }
  public float Radius { get; }
  public float MinLocalY { get; }
  public float MaxLocalY { get; }
}

/// <summary>
/// Pure geometry calculations for the scrap selection radius circle indicator.
/// </summary>
public static class VehicleScrapHighlightCore
{
  public const float DefaultMinRadius = 5f;
  public const float DefaultRadiusPadding = 1.5f;
  public const int DefaultSegmentCount = 64;
  public const float DefaultVerticalOffset = 0.25f;
  public const float DefaultMinScanHeight = 2.5f;
  public const float DefaultScanSpeed = 1.8f;

  public static ScrapHighlightCircle ComputeBoundingCircle(
    Vector3 anchorWorldPosition,
    IReadOnlyList<Bounds>? rendererBounds,
    float minRadius = DefaultMinRadius,
    float padding = DefaultRadiusPadding,
    float verticalOffset = DefaultVerticalOffset)
  {
    var safeMinRadius = float.IsNaN(minRadius) || float.IsInfinity(minRadius)
      ? DefaultMinRadius
      : Mathf.Max(0.5f, minRadius);
    var safePadding = float.IsNaN(padding) || float.IsInfinity(padding)
      ? DefaultRadiusPadding
      : Mathf.Max(0f, padding);
    var safeVerticalOffset = float.IsNaN(verticalOffset) || float.IsInfinity(verticalOffset)
      ? DefaultVerticalOffset
      : verticalOffset;

    if (rendererBounds == null || rendererBounds.Count == 0)
    {
      return new ScrapHighlightCircle(new Vector3(0f, safeVerticalOffset, 0f), safeMinRadius);
    }

    var hasValidBounds = false;
    var minX = float.PositiveInfinity;
    var maxX = float.NegativeInfinity;
    var minZ = float.PositiveInfinity;
    var maxZ = float.NegativeInfinity;
    var minY = float.PositiveInfinity;
    var maxY = float.NegativeInfinity;

    for (var i = 0; i < rendererBounds.Count; i++)
    {
      var bounds = rendererBounds[i];
      if (!IsFinite(bounds.center) || !IsFinite(bounds.extents))
      {
        continue;
      }

      if (bounds.extents.x < 0f || bounds.extents.y < 0f || bounds.extents.z < 0f)
      {
        continue;
      }

      hasValidBounds = true;
      minX = Mathf.Min(minX, bounds.min.x);
      maxX = Mathf.Max(maxX, bounds.max.x);
      minZ = Mathf.Min(minZ, bounds.min.z);
      maxZ = Mathf.Max(maxZ, bounds.max.z);
      minY = Mathf.Min(minY, bounds.min.y);
      maxY = Mathf.Max(maxY, bounds.max.y);
    }

    if (!hasValidBounds)
    {
      return new ScrapHighlightCircle(new Vector3(0f, safeVerticalOffset, 0f), safeMinRadius);
    }

    var centerX = (minX + maxX) * 0.5f;
    var centerZ = (minZ + maxZ) * 0.5f;
    var maxHorizontalRadius = 0f;

    for (var i = 0; i < rendererBounds.Count; i++)
    {
      var bounds = rendererBounds[i];
      if (!IsFinite(bounds.center) || !IsFinite(bounds.extents))
      {
        continue;
      }

      if (bounds.extents.x < 0f || bounds.extents.y < 0f || bounds.extents.z < 0f)
      {
        continue;
      }

      var dx = Mathf.Abs(bounds.center.x - centerX) + bounds.extents.x;
      var dz = Mathf.Abs(bounds.center.z - centerZ) + bounds.extents.z;
      var cornerDistance = Mathf.Sqrt(dx * dx + dz * dz);
      if (cornerDistance > maxHorizontalRadius)
      {
        maxHorizontalRadius = cornerDistance;
      }
    }

    var radius = Mathf.Max(safeMinRadius, maxHorizontalRadius + safePadding);
    var minLocalY = Mathf.Max(safeVerticalOffset, minY - anchorWorldPosition.y + safeVerticalOffset);
    var maxLocalY = Mathf.Max(minLocalY + DefaultMinScanHeight, maxY - anchorWorldPosition.y + safeVerticalOffset);
    var ringWorldY = Mathf.Max(anchorWorldPosition.y, (minY + maxY) * 0.5f) + safeVerticalOffset;
    var localCenter = new Vector3(
      centerX - anchorWorldPosition.x,
      ringWorldY - anchorWorldPosition.y,
      centerZ - anchorWorldPosition.z);

    return new ScrapHighlightCircle(localCenter, radius, minLocalY, maxLocalY);
  }

  public static float ComputeScanOffsetY(
    float elapsedSeconds,
    float minLocalY,
    float maxLocalY,
    float speed = DefaultScanSpeed)
  {
    var safeElapsed = float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ? 0f : elapsedSeconds;
    var safeSpeed = float.IsNaN(speed) || float.IsInfinity(speed) || speed <= 0f ? DefaultScanSpeed : speed;
    var low = Mathf.Min(minLocalY, maxLocalY);
    var high = Mathf.Max(minLocalY, maxLocalY);
    var t = 0.5f - 0.5f * Mathf.Cos(safeElapsed * safeSpeed);
    return Mathf.Lerp(low, high, t);
  }

  public static Vector3[] BuildCirclePoints(
    Vector3 center,
    float radius,
    int segments = DefaultSegmentCount)
  {
    var safeSegments = Math.Max(3, segments);
    var safeRadius = float.IsNaN(radius) || float.IsInfinity(radius)
      ? DefaultMinRadius
      : Mathf.Max(0.1f, radius);

    var points = new Vector3[safeSegments];
    var step = Mathf.PI * 2f / safeSegments;
    for (var i = 0; i < safeSegments; i++)
    {
      var angle = i * step;
      points[i] = new Vector3(
        center.x + Mathf.Cos(angle) * safeRadius,
        center.y,
        center.z + Mathf.Sin(angle) * safeRadius);
    }

    return points;
  }

  private static bool IsFinite(Vector3 value)
  {
    return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
           !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
           !float.IsNaN(value.z) && !float.IsInfinity(value.z);
  }
}
