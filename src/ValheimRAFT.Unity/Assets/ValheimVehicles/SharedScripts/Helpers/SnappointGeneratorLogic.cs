#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace ValheimVehicles.SharedScripts.Helpers
{
  /// <summary>
  /// Layout preset for generated Valheim snappoints.
  /// </summary>
  public enum SnappointGenerationMode
  {
    /// <summary>Automatically detects whether the bottom footprint is circular or rectangular.</summary>
    Auto,
    /// <summary>Single bottom center snappoint ($hud_snappoint_bottom).</summary>
    BottomOnly,
    /// <summary>Bottom circular snappoints ($hud_snappoint_center first, then front/back/left/right).</summary>
    BottomCircle,
    /// <summary>Bottom rectangular corner snappoints ($hud_snappoint_center first, then 4 corners).</summary>
    BottomRectangle,
    /// <summary>Top and bottom circular snappoints.</summary>
    TopAndBottomCircle,
    /// <summary>Top and bottom rectangular corner snappoints.</summary>
    TopAndBottomRectangle,
    /// <summary>Top and bottom snappoints using automatic circle/rectangle detection.</summary>
    TopAndBottomAuto,
    /// <summary>Full set including center, bottom, top, front, back, left, right, inner, outer, and corners.</summary>
    FullBox
  }

  /// <summary>
  /// Detected 2D footprint shape on the XZ plane.
  /// </summary>
  public enum DetectedFootprintShape
  {
    Rectangle,
    Circle
  }

  /// <summary>
  /// A single generated snappoint definition in prefab-local space.
  /// </summary>
  public readonly struct SnappointSpec : IEquatable<SnappointSpec>
  {
    public string Name { get; }
    public Vector3 LocalPosition { get; }

    public SnappointSpec(string name, Vector3 localPosition)
    {
      Name = name ?? string.Empty;
      LocalPosition = localPosition;
    }

    public bool Equals(SnappointSpec other)
    {
      return string.Equals(Name, other.Name, StringComparison.Ordinal) &&
             LocalPosition.Equals(other.LocalPosition);
    }

    public override bool Equals(object obj)
    {
      return obj is SnappointSpec other && Equals(other);
    }

    public override int GetHashCode()
    {
      unchecked
      {
        return ((Name != null ? Name.GetHashCode() : 0) * 397) ^ LocalPosition.GetHashCode();
      }
    }
  }

  /// <summary>
  /// Configuration options for <see cref="SnappointGeneratorLogic"/>.
  /// </summary>
  public sealed class SnappointGenerationOptions
  {
    public SnappointGenerationMode Mode { get; set; } = SnappointGenerationMode.Auto;

    /// <summary>Grid increment in meters for snapping generated positions. Values &lt;= 0 disable grid snapping.</summary>
    public float GridSize { get; set; } = 0.5f;

    /// <summary>Whether to include $hud_snappoint_center as the first snappoint for circle/rectangle layouts.</summary>
    public bool IncludeCenterFirst { get; set; } = true;

    /// <summary>Whether to include $hud_snappoint_inner and $hud_snappoint_outer variants when applicable.</summary>
    public bool IncludeInnerOuter { get; set; }

    /// <summary>Normalized inset ratio (0..0.9) used for $hud_snappoint_inner relative to half-extents.</summary>
    public float InnerInsetRatio { get; set; } = 0.5f;

    /// <summary>Normalized vertical band (0..1 of total height) from bounds.min.y used to sample bottom vertices for Auto detection.</summary>
    public float BottomSliceRatio { get; set; } = 0.25f;
  }

  /// <summary>
  /// Pure C# geometry, naming, exclusion, and footprint-detection logic for generating
  /// Valheim-compatible snappoints around combined mesh bounds.
  /// </summary>
  public static class SnappointGeneratorLogic
  {
    public const string SnappointTag = "snappoint";
    public const string DefaultParentName = "snappoint";

    public const string HudCenter = "$hud_snappoint_center";
    public const string HudBottom = "$hud_snappoint_bottom";
    public const string HudTop = "$hud_snappoint_top";
    public const string HudFront = "$hud_snappoint_front";
    public const string HudBack = "$hud_snappoint_back";
    public const string HudLeft = "$hud_snappoint_left";
    public const string HudRight = "$hud_snappoint_right";
    public const string HudInner = "$hud_snappoint_inner";
    public const string HudOuter = "$hud_snappoint_outer";
    public const string HudCorner = "$hud_snappoint_corner";

    /// <summary>
    /// Returns true if <paramref name="objectName"/> matches any entry in <paramref name="excludedNames"/>
    /// (case-insensitive substring or exact match, ignoring blank patterns).
    /// </summary>
    public static bool IsNameExcluded(string objectName, IReadOnlyList<string> excludedNames, bool exactMatch = false)
    {
      if (string.IsNullOrEmpty(objectName) || excludedNames == null || excludedNames.Count == 0)
      {
        return false;
      }

      for (var i = 0; i < excludedNames.Count; i++)
      {
        var pattern = excludedNames[i];
        if (string.IsNullOrWhiteSpace(pattern))
        {
          continue;
        }

        var trimmed = pattern.Trim();
        if (exactMatch)
        {
          if (string.Equals(objectName, trimmed, StringComparison.OrdinalIgnoreCase))
          {
            return true;
          }
        }
        else
        {
          if (objectName.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
          {
            return true;
          }
        }
      }

      return false;
    }

    /// <summary>
    /// Returns true if <paramref name="objectName"/> is a snappoint container folder
    /// ("snappoint" or "snappoints", case-insensitive).
    /// </summary>
    public static bool IsSnappointContainerName(string objectName)
    {
      if (string.IsNullOrWhiteSpace(objectName))
      {
        return false;
      }

      var trimmed = objectName.Trim();
      return string.Equals(trimmed, "snappoint", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(trimmed, "snappoints", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Snaps a vector to the nearest <paramref name="gridSize"/> increment.
    /// If <paramref name="gridSize"/> is &lt;= 0 or non-finite, returns <paramref name="position"/> unchanged.
    /// </summary>
    public static Vector3 SnapToGrid(Vector3 position, float gridSize)
    {
      if (gridSize <= 0f || float.IsNaN(gridSize) || float.IsInfinity(gridSize))
      {
        return position;
      }

      return new Vector3(
        Mathf.Round(position.x / gridSize) * gridSize,
        Mathf.Round(position.y / gridSize) * gridSize,
        Mathf.Round(position.z / gridSize) * gridSize
      );
    }

    /// <summary>
    /// Encapsulates a sequence of local-space points into a single <see cref="Bounds"/>.
    /// Returns false when <paramref name="points"/> is null or empty.
    /// </summary>
    public static bool TryComputeBounds(IReadOnlyList<Vector3> points, out Bounds bounds)
    {
      if (points == null || points.Count == 0)
      {
        bounds = default;
        return false;
      }

      bounds = new Bounds(points[0], Vector3.zero);
      for (var i = 1; i < points.Count; i++)
      {
        bounds.Encapsulate(points[i]);
      }

      return true;
    }

    /// <summary>
    /// Computes the local-space translation offset needed to move <paramref name="combinedBounds"/>
    /// so its minimum corner sits at (0, 0, 0) and all geometry/colliders extend into the positive (+X, +Y, +Z) octant.
    /// </summary>
    public static Vector3 ComputeForwardCenterOffset(
      Bounds combinedBounds,
      bool alignX = true,
      bool alignY = true,
      bool alignZ = true)
    {
      var min = combinedBounds.min;
      return new Vector3(
        alignX ? -min.x : 0f,
        alignY ? -min.y : 0f,
        alignZ ? -min.z : 0f
      );
    }

    /// <summary>
    /// Classifies the bottom XZ footprint of <paramref name="localPoints"/> as either
    /// <see cref="DetectedFootprintShape.Circle"/> or <see cref="DetectedFootprintShape.Rectangle"/>.
    /// </summary>
    public static DetectedFootprintShape DetectBottomFootprintShape(
      IReadOnlyList<Vector3> localPoints,
      Bounds bounds,
      float bottomSliceRatio = 0.25f)
    {
      if (localPoints == null || localPoints.Count < 8)
      {
        return DetectedFootprintShape.Rectangle;
      }

      var halfX = bounds.extents.x;
      var halfZ = bounds.extents.z;
      if (halfX <= 1e-4f || halfZ <= 1e-4f)
      {
        return DetectedFootprintShape.Rectangle;
      }

      // Strongly elongated footprints are treated as rectangular.
      var aspect = Mathf.Max(halfX, halfZ) / Mathf.Min(halfX, halfZ);
      if (aspect > 1.35f)
      {
        return DetectedFootprintShape.Rectangle;
      }

      var clampedRatio = Mathf.Clamp(bottomSliceRatio, 0.01f, 1f);
      var maxBottomY = bounds.min.y + Mathf.Max(bounds.size.y * clampedRatio, 0.05f);
      var centerX = bounds.center.x;
      var centerZ = bounds.center.z;

      var sampledCount = 0;
      var cornerCount = 0;
      var perimeterCount = 0;
      var maxNormalizedRadius = 0f;

      for (var i = 0; i < localPoints.Count; i++)
      {
        var p = localPoints[i];
        if (p.y > maxBottomY)
        {
          continue;
        }

        sampledCount++;
        var nx = Mathf.Abs((p.x - centerX) / halfX);
        var nz = Mathf.Abs((p.z - centerZ) / halfZ);
        var r = Mathf.Sqrt(nx * nx + nz * nz);

        if (r > maxNormalizedRadius)
        {
          maxNormalizedRadius = r;
        }

        if (r >= 0.75f)
        {
          perimeterCount++;
        }

        // A true circle inscribed in [-1, 1]^2 has max radius 1.0, so points with both |nx| and |nz| > 0.78
        // (radius > ~1.10) only exist in rectangular/boxy corners.
        if (nx > 0.78f && nz > 0.78f)
        {
          cornerCount++;
        }
      }

      if (sampledCount < 8 || perimeterCount == 0)
      {
        return DetectedFootprintShape.Rectangle;
      }

      // Inscribed circle max radius is 1.0; square corner radius is sqrt(2) ~= 1.414.
      if (cornerCount > 0 || maxNormalizedRadius > 1.15f)
      {
        return DetectedFootprintShape.Rectangle;
      }

      return DetectedFootprintShape.Circle;
    }

    /// <summary>
    /// Generates Valheim snappoint specifications for the given <paramref name="bounds"/> and <paramref name="options"/>.
    /// </summary>
    public static List<SnappointSpec> GenerateSnappoints(
      Bounds bounds,
      SnappointGenerationOptions options,
      IReadOnlyList<Vector3> localMeshPoints = null)
    {
      var opts = options ?? new SnappointGenerationOptions();
      var results = new List<SnappointSpec>();

      var mode = opts.Mode;
      if (mode == SnappointGenerationMode.Auto)
      {
        var shape = DetectBottomFootprintShape(localMeshPoints, bounds, opts.BottomSliceRatio);
        mode = shape == DetectedFootprintShape.Circle
          ? SnappointGenerationMode.BottomCircle
          : SnappointGenerationMode.BottomRectangle;
      }
      else if (mode == SnappointGenerationMode.TopAndBottomAuto)
      {
        var shape = DetectBottomFootprintShape(localMeshPoints, bounds, opts.BottomSliceRatio);
        mode = shape == DetectedFootprintShape.Circle
          ? SnappointGenerationMode.TopAndBottomCircle
          : SnappointGenerationMode.TopAndBottomRectangle;
      }

      var min = bounds.min;
      var max = bounds.max;
      var center = bounds.center;
      var grid = opts.GridSize;

      switch (mode)
      {
        case SnappointGenerationMode.BottomOnly:
          AddSpec(results, HudBottom, new Vector3(center.x, min.y, center.z), grid);
          break;

        case SnappointGenerationMode.BottomCircle:
          AddCircleLayer(results, center, min.y, bounds.extents, opts, includeTopBottomLabel: false);
          break;

        case SnappointGenerationMode.BottomRectangle:
          AddRectangleLayer(results, min, max, center, min.y, opts);
          break;

        case SnappointGenerationMode.TopAndBottomCircle:
          AddCircleLayer(results, center, min.y, bounds.extents, opts, includeTopBottomLabel: true, isTop: false);
          AddCircleLayer(results, center, max.y, bounds.extents, opts, includeTopBottomLabel: true, isTop: true);
          break;

        case SnappointGenerationMode.TopAndBottomRectangle:
          AddSpec(results, HudBottom, new Vector3(center.x, min.y, center.z), grid);
          AddRectangleCorners(results, min.x, max.x, min.z, max.z, min.y, grid);
          AddSpec(results, HudTop, new Vector3(center.x, max.y, center.z), grid);
          AddRectangleCorners(results, min.x, max.x, min.z, max.z, max.y, grid);
          break;

        case SnappointGenerationMode.FullBox:
          AddSpec(results, HudCenter, center, grid);
          AddSpec(results, HudBottom, new Vector3(center.x, min.y, center.z), grid);
          AddSpec(results, HudTop, new Vector3(center.x, max.y, center.z), grid);
          AddSpec(results, HudFront, new Vector3(center.x, center.y, max.z), grid);
          AddSpec(results, HudBack, new Vector3(center.x, center.y, min.z), grid);
          AddSpec(results, HudLeft, new Vector3(min.x, center.y, center.z), grid);
          AddSpec(results, HudRight, new Vector3(max.x, center.y, center.z), grid);
          AddRectangleCorners(results, min.x, max.x, min.z, max.z, min.y, grid);
          AddRectangleCorners(results, min.x, max.x, min.z, max.z, max.y, grid);
          if (opts.IncludeInnerOuter)
          {
            AddInnerOuter(results, center, min.y, bounds.extents, opts.InnerInsetRatio, grid);
          }
          break;
      }

      return results;
    }

    private static void AddCircleLayer(
      List<SnappointSpec> results,
      Vector3 center,
      float y,
      Vector3 extents,
      SnappointGenerationOptions opts,
      bool includeTopBottomLabel,
      bool isTop = false)
    {
      var grid = opts.GridSize;
      if (includeTopBottomLabel)
      {
        AddSpec(results, isTop ? HudTop : HudBottom, new Vector3(center.x, y, center.z), grid);
      }
      else if (opts.IncludeCenterFirst)
      {
        AddSpec(results, HudCenter, new Vector3(center.x, y, center.z), grid);
      }

      AddSpec(results, HudFront, new Vector3(center.x, y, center.z + extents.z), grid);
      AddSpec(results, HudBack, new Vector3(center.x, y, center.z - extents.z), grid);
      AddSpec(results, HudLeft, new Vector3(center.x - extents.x, y, center.z), grid);
      AddSpec(results, HudRight, new Vector3(center.x + extents.x, y, center.z), grid);

      if (opts.IncludeInnerOuter)
      {
        AddInnerOuter(results, center, y, extents, opts.InnerInsetRatio, grid);
      }
    }

    private static void AddRectangleLayer(
      List<SnappointSpec> results,
      Vector3 min,
      Vector3 max,
      Vector3 center,
      float y,
      SnappointGenerationOptions opts)
    {
      var grid = opts.GridSize;
      if (opts.IncludeCenterFirst)
      {
        AddSpec(results, HudCenter, new Vector3(center.x, y, center.z), grid);
      }

      AddRectangleCorners(results, min.x, max.x, min.z, max.z, y, grid);

      if (opts.IncludeInnerOuter)
      {
        AddInnerOuter(results, center, y, (max - min) * 0.5f, opts.InnerInsetRatio, grid);
      }
    }

    private static void AddRectangleCorners(
      List<SnappointSpec> results,
      float minX,
      float maxX,
      float minZ,
      float maxZ,
      float y,
      float grid)
    {
      AddSpec(results, HudCorner, new Vector3(minX, y, maxZ), grid);
      AddSpec(results, HudCorner, new Vector3(maxX, y, maxZ), grid);
      AddSpec(results, HudCorner, new Vector3(minX, y, minZ), grid);
      AddSpec(results, HudCorner, new Vector3(maxX, y, minZ), grid);
    }

    private static void AddInnerOuter(
      List<SnappointSpec> results,
      Vector3 center,
      float y,
      Vector3 extents,
      float innerInsetRatio,
      float grid)
    {
      var ratio = Mathf.Clamp(innerInsetRatio, 0.1f, 0.9f);
      AddSpec(results, HudInner, new Vector3(center.x, y, center.z + extents.z * ratio), grid);
      AddSpec(results, HudOuter, new Vector3(center.x, y, center.z + extents.z), grid);
    }

    private static void AddSpec(List<SnappointSpec> results, string name, Vector3 localPos, float grid)
    {
      results.Add(new SnappointSpec(name, SnapToGrid(localPos, grid)));
    }
  }
}
