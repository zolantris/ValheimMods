using System;
using UnityEngine;

namespace ValheimVehicles.Services;

public enum WaterZoneSubmersionState
{
  AboveWater = 0,
  IntersectingSurface = 1,
  FullySubmerged = 2
}

public readonly struct UnderwaterShellVisualDecision
{
  public UnderwaterShellVisualDecision(
    bool shouldRenderWaterMask,
    bool shouldRenderUnderwaterShell,
    WaterZoneSubmersionState submersionState)
  {
    ShouldRenderWaterMask = shouldRenderWaterMask;
    ShouldRenderUnderwaterShell = shouldRenderUnderwaterShell;
    SubmersionState = submersionState;
  }

  public bool ShouldRenderWaterMask { get; }
  public bool ShouldRenderUnderwaterShell { get; }
  public WaterZoneSubmersionState SubmersionState { get; }
}

/// <summary>
/// Pure C# geometry and visibility helpers for the deep-underwater padded shell around a WaterZone.
/// Keeps all math and state decisions testable offline without Unity native ICalls.
/// </summary>
public static class UnderwaterShellCore
{
  public const float DefaultShellPaddingMeters = 0.5f;
  public const float DefaultSurfaceMarginMeters = 0.15f;
  public const float DefaultMaxRenderDistanceMeters = 60f;
  public const int MaxShaderDryZones = 16;
  private const float MinAxisMagnitude = 1e-4f;

  /// <summary>
  /// Computes a matrix that maps world-space points into normalized local space where
  /// [-0.5, 0.5]^3 represents the dry interior of a WaterZone.
  /// Used by UnderwaterShell.shader to discard interior shell faces that fall inside
  /// any overlapping, adjacent, or nested dry zone.
  /// </summary>
  public static Matrix4x4 ComputeNormalizedDryZoneMatrix(
    Matrix4x4 worldToLocal,
    Vector3 localCenter,
    Vector3 localSize)
  {
    var sx = Mathf.Max(Mathf.Abs(localSize.x), MinAxisMagnitude);
    var sy = Mathf.Max(Mathf.Abs(localSize.y), MinAxisMagnitude);
    var sz = Mathf.Max(Mathf.Abs(localSize.z), MinAxisMagnitude);

    var invScale = Matrix4x4.Scale(new Vector3(1f / sx, 1f / sy, 1f / sz));
    var invTranslate = Matrix4x4.Translate(-localCenter);
    return invScale * invTranslate * worldToLocal;
  }

  /// <summary>
  /// Returns true when the shell center is within <paramref name="maxDistance"/> of the camera
  /// using allocation-free squared distance.
  /// </summary>
  public static bool IsWithinRenderDistance(
    Vector3 shellCenter,
    Vector3 cameraPosition,
    float maxDistance = DefaultMaxRenderDistanceMeters)
  {
    var safeMax = SanitizeNonNegative(maxDistance, DefaultMaxRenderDistanceMeters);
    if (safeMax <= 0f)
    {
      return false;
    }

    var delta = shellCenter - cameraPosition;
    return delta.sqrMagnitude <= safeMax * safeMax;
  }

  public static float SanitizeNonNegative(float value, float fallback = 0f)
  {
    if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
    {
      return fallback;
    }

    return value;
  }

  /// <summary>
  /// Classifies a world-space Y interval against the current water surface level.
  /// </summary>
  public static WaterZoneSubmersionState ClassifySubmersion(
    float worldMinY,
    float worldMaxY,
    float waterLevel,
    float surfaceMargin = DefaultSurfaceMarginMeters)
  {
    if (float.IsNaN(worldMinY) || float.IsInfinity(worldMinY) ||
        float.IsNaN(worldMaxY) || float.IsInfinity(worldMaxY) ||
        float.IsNaN(waterLevel) || float.IsInfinity(waterLevel))
    {
      return WaterZoneSubmersionState.AboveWater;
    }

    var minY = Mathf.Min(worldMinY, worldMaxY);
    var maxY = Mathf.Max(worldMinY, worldMaxY);
    var safeMargin = SanitizeNonNegative(surfaceMargin);

    if (maxY < waterLevel - safeMargin)
    {
      return WaterZoneSubmersionState.FullySubmerged;
    }

    if (minY < waterLevel)
    {
      return WaterZoneSubmersionState.IntersectingSurface;
    }

    return WaterZoneSubmersionState.AboveWater;
  }

  /// <summary>
  /// Decides whether the stencil WaterMask renderer and/or the inverted 0.5m UnderwaterShell
  /// should be active. When fully submerged and enabled, disables the stencil mask so the real
  /// Valheim water surface above remains visible and enables the depth-absorbing underwater shell.
  /// </summary>
  public static UnderwaterShellVisualDecision EvaluateVisuals(
    WaterZoneMode mode,
    bool isUnderwaterShellEnabled,
    float worldMinY,
    float worldMaxY,
    float waterLevel,
    float surfaceMargin = DefaultSurfaceMarginMeters)
  {
    var submersionState = ClassifySubmersion(worldMinY, worldMaxY, waterLevel, surfaceMargin);
    var defaultRenderMask = WaterZoneEditModeCore.ShouldRenderWaterMaskMesh(mode, isEditMode: false);

    if (!isUnderwaterShellEnabled)
    {
      return new UnderwaterShellVisualDecision(
        shouldRenderWaterMask: defaultRenderMask,
        shouldRenderUnderwaterShell: false,
        submersionState: submersionState);
    }

    if (submersionState == WaterZoneSubmersionState.FullySubmerged)
    {
      return new UnderwaterShellVisualDecision(
        shouldRenderWaterMask: false,
        shouldRenderUnderwaterShell: true,
        submersionState: submersionState);
    }

    return new UnderwaterShellVisualDecision(
      shouldRenderWaterMask: defaultRenderMask,
      shouldRenderUnderwaterShell: false,
      submersionState: submersionState);
  }

  /// <summary>
  /// Computes the local scale multiplier for a child unit-cube shell so that it expands
  /// outward by <paramref name="padding"/> meters on all 6 faces relative to <paramref name="parentScale"/>.
  /// </summary>
  public static Vector3 ComputeChildBoxScaleMultiplier(Vector3 parentScale, float padding)
  {
    var safePadding = SanitizeNonNegative(padding);
    if (safePadding <= 0f)
    {
      return Vector3.one;
    }

    var sx = Mathf.Max(Mathf.Abs(parentScale.x), MinAxisMagnitude);
    var sy = Mathf.Max(Mathf.Abs(parentScale.y), MinAxisMagnitude);
    var sz = Mathf.Max(Mathf.Abs(parentScale.z), MinAxisMagnitude);

    var expand = safePadding * 2f;
    return new Vector3(
      (sx + expand) / sx,
      (sy + expand) / sy,
      (sz + expand) / sz);
  }

  /// <summary>
  /// Inflates a closed convex hull mesh outward by <paramref name="padding"/> meters using
  /// area-weighted vertex normals, falling back to centroid radial direction for degenerate vertices.
  /// </summary>
  public static Vector3[] InflateConvexHullVertices(
    Vector3[]? vertices,
    int[]? triangles,
    float padding)
  {
    if (vertices == null || vertices.Length == 0)
    {
      return Array.Empty<Vector3>();
    }

    var safePadding = SanitizeNonNegative(padding);
    var result = new Vector3[vertices.Length];
    if (safePadding <= 0f)
    {
      Array.Copy(vertices, result, vertices.Length);
      return result;
    }

    var centroid = Vector3.zero;
    for (var i = 0; i < vertices.Length; i++)
    {
      centroid += vertices[i];
    }

    centroid /= vertices.Length;

    var normals = new Vector3[vertices.Length];
    if (triangles != null && triangles.Length >= 3)
    {
      var triCount = triangles.Length - triangles.Length % 3;
      for (var i = 0; i < triCount; i += 3)
      {
        var i0 = triangles[i];
        var i1 = triangles[i + 1];
        var i2 = triangles[i + 2];

        if (i0 < 0 || i0 >= vertices.Length ||
            i1 < 0 || i1 >= vertices.Length ||
            i2 < 0 || i2 >= vertices.Length)
        {
          continue;
        }

        var v0 = vertices[i0];
        var v1 = vertices[i1];
        var v2 = vertices[i2];

        var faceNormal = Vector3.Cross(v1 - v0, v2 - v0);
        if (faceNormal.sqrMagnitude <= 1e-10f)
        {
          continue;
        }

        // Ensure outward winding relative to hull centroid.
        var faceCenter = (v0 + v1 + v2) / 3f;
        if (Vector3.Dot(faceNormal, faceCenter - centroid) < 0f)
        {
          faceNormal = -faceNormal;
        }

        normals[i0] += faceNormal;
        normals[i1] += faceNormal;
        normals[i2] += faceNormal;
      }
    }

    for (var i = 0; i < vertices.Length; i++)
    {
      var dir = normals[i];
      if (dir.sqrMagnitude <= 1e-10f)
      {
        dir = vertices[i] - centroid;
      }

      if (dir.sqrMagnitude <= 1e-10f)
      {
        result[i] = vertices[i];
      }
      else
      {
        result[i] = vertices[i] + dir.normalized * safePadding;
      }
    }

    return result;
  }
}
