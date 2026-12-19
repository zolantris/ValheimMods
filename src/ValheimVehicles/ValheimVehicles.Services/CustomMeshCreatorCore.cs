using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Services;

public enum MeshCreationReadiness
{
  Waiting,
  Ready,
  ResetRequired
}

public sealed class WaterMaskHullData
{
  public Vector3[] Vertices { get; }
  public int[] Triangles { get; }
  public Vector3[] Normals { get; }
  public Vector3 LocalCenter { get; }
  public Vector3 LocalSize { get; }

  public WaterMaskHullData(
    Vector3[] vertices,
    int[] triangles,
    Vector3[] normals,
    Vector3 localCenter,
    Vector3 localSize)
  {
    Vertices = vertices;
    Triangles = triangles;
    Normals = normals;
    LocalCenter = localCenter;
    LocalSize = localSize;
  }
}

/// <summary>
/// Pure readiness, convex hull generation, serialization, and edit-mode policy math for
/// <see cref="CustomMeshCreatorComponent"/> and <see cref="WaterZoneController"/>.
/// </summary>
public static class CustomMeshCreatorCore
{
  private const byte HullFormatVersion = 1;
  private const int MaxHullVertices = 4096;
  private const int MaxHullTriangleIndices = 16384;

  /// <summary>
  /// Render queue for visible transparent water-mask creator/cube preview materials.
  /// Valheim's water surface renders at queue 2900 and WaterMask at 2899;
  /// using 2898 renders cube placement previews before water so watermesh
  /// transparency does not clip them.
  /// </summary>
  public const int WaterMaskCreatorRenderQueue = 2898;

  public static readonly int[] WaterMaskCubeSizes = [2, 4];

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
    int minRequiredCount,
    bool hasNullEntry)
  {
    if (hasNullEntry) return MeshCreationReadiness.ResetRequired;
    if (activeCount >= minRequiredCount) return MeshCreationReadiness.Ready;
    return MeshCreationReadiness.Waiting;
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

  /// <summary>
  /// Generates a centered 3D convex hull from at least <paramref name="minPointCount"/> local points.
  /// </summary>
  public static bool TryBuildConvexHull(
    IReadOnlyList<Vector3>? localPositions,
    int minPointCount,
    out WaterMaskHullData? hullData)
  {
    hullData = null;
    if (localPositions == null || localPositions.Count < minPointCount || minPointCount < 4)
    {
      return false;
    }

    for (var i = 0; i < localPositions.Count; i++)
    {
      var p = localPositions[i];
      if (!IsFinite(p))
      {
        return false;
      }
    }

    var localBounds = ComputeLocalBounds(localPositions);
    var centeredPoints = new List<Vector3>(localPositions.Count);
    for (var i = 0; i < localPositions.Count; i++)
    {
      centeredPoints.Add(localPositions[i] - localBounds.center);
    }

    var calculator = new ConvexHullCalculator();
    var verts = new List<Vector3>();
    var tris = new List<int>();
    var normals = new List<Vector3>();

    var generated = calculator.GenerateHull(
      centeredPoints,
      false,
      ref verts,
      ref tris,
      ref normals,
      out _);

    if (!generated || verts == null || tris == null || verts.Count < 4 || tris.Count < 12 || tris.Count % 3 != 0)
    {
      return false;
    }

    hullData = new WaterMaskHullData(
      verts.ToArray(),
      tris.ToArray(),
      normals != null && normals.Count == verts.Count ? normals.ToArray() : Array.Empty<Vector3>(),
      localBounds.center,
      localBounds.size);

    return true;
  }

  public static byte[] SerializeHullData(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles)
  {
    if (vertices == null || vertices.Count < 4 || vertices.Count > MaxHullVertices)
    {
      throw new ArgumentException("Hull vertex count is out of valid range.", nameof(vertices));
    }

    if (triangles == null || triangles.Count < 12 || triangles.Count % 3 != 0 || triangles.Count > MaxHullTriangleIndices)
    {
      throw new ArgumentException("Hull triangle index count is out of valid range.", nameof(triangles));
    }

    using var stream = new MemoryStream();
    using var writer = new BinaryWriter(stream);

    writer.Write(HullFormatVersion);
    writer.Write(vertices.Count);
    for (var i = 0; i < vertices.Count; i++)
    {
      var v = vertices[i];
      writer.Write(v.x);
      writer.Write(v.y);
      writer.Write(v.z);
    }

    writer.Write(triangles.Count);
    for (var i = 0; i < triangles.Count; i++)
    {
      writer.Write(triangles[i]);
    }

    writer.Flush();
    return stream.ToArray();
  }

  public static bool TryDeserializeHullData(
    byte[]? payload,
    out Vector3[] vertices,
    out int[] triangles)
  {
    vertices = Array.Empty<Vector3>();
    triangles = Array.Empty<int>();

    if (payload == null || payload.Length < 1 + sizeof(int) * 2)
    {
      return false;
    }

    try
    {
      using var stream = new MemoryStream(payload);
      using var reader = new BinaryReader(stream);

      var version = reader.ReadByte();
      if (version != HullFormatVersion)
      {
        return false;
      }

      var vertexCount = reader.ReadInt32();
      if (vertexCount < 4 || vertexCount > MaxHullVertices)
      {
        return false;
      }

      var verts = new Vector3[vertexCount];
      for (var i = 0; i < vertexCount; i++)
      {
        var x = reader.ReadSingle();
        var y = reader.ReadSingle();
        var z = reader.ReadSingle();
        var v = new Vector3(x, y, z);
        if (!IsFinite(v))
        {
          return false;
        }
        verts[i] = v;
      }

      var triCount = reader.ReadInt32();
      if (triCount < 12 || triCount % 3 != 0 || triCount > MaxHullTriangleIndices)
      {
        return false;
      }

      var tris = new int[triCount];
      for (var i = 0; i < triCount; i++)
      {
        var idx = reader.ReadInt32();
        if (idx < 0 || idx >= vertexCount)
        {
          return false;
        }
        tris[i] = idx;
      }

      if (stream.Position != stream.Length)
      {
        return false;
      }

      vertices = verts;
      triangles = tris;
      return true;
    }
    catch (EndOfStreamException)
    {
      return false;
    }
  }

  public static bool IsWaterMaskPointCreatorPiece(string? pieceName)
  {
    if (string.IsNullOrEmpty(pieceName))
    {
      return false;
    }

    var normalized = pieceName!.Replace("(Clone)", string.Empty).Trim();
    return string.Equals(normalized, PrefabNames.CustomWaterMaskCreator, StringComparison.Ordinal);
  }

  public static bool IsWaterMaskCubePiece(string? pieceName)
  {
    if (string.IsNullOrEmpty(pieceName))
    {
      return false;
    }

    var normalized = pieceName!.Replace("(Clone)", string.Empty).Trim();
    return string.Equals(normalized, PrefabNames.CustomWaterMaskCube2x2, StringComparison.Ordinal) ||
           string.Equals(normalized, PrefabNames.CustomWaterMaskCube4x4, StringComparison.Ordinal);
  }

  public static bool IsWaterMeshRelatedPiece(string? pieceName)
  {
    if (string.IsNullOrEmpty(pieceName))
    {
      return false;
    }

    var normalized = pieceName!.Replace("(Clone)", string.Empty).Trim();
    return string.Equals(normalized, PrefabNames.CustomWaterMaskCreator, StringComparison.Ordinal) ||
           string.Equals(normalized, PrefabNames.CustomWaterMaskCube2x2, StringComparison.Ordinal) ||
           string.Equals(normalized, PrefabNames.CustomWaterMaskCube4x4, StringComparison.Ordinal) ||
           string.Equals(normalized, PrefabNames.ShipWaterMaskEraser, StringComparison.Ordinal);
  }

  public static bool ShouldShowWaterMeshes(
    bool isHoldingVehicleHammer,
    bool inPlaceMode,
    string? selectedPieceName,
    bool isRemovePiece)
  {
    if (!isHoldingVehicleHammer || !inPlaceMode)
    {
      return false;
    }

    return isRemovePiece || IsWaterMeshRelatedPiece(selectedPieceName);
  }

  private static bool IsFinite(Vector3 v)
  {
    return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
           !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
           !float.IsNaN(v.z) && !float.IsInfinity(v.z);
  }
}
