using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure geometry builder for custom sail <see cref="MeshCollider"/> meshes.
/// Extrudes 3-point and 4-point sails into closed 3D prisms so Unity PhysX
/// convex hull cooking succeeds reliably for any orientation (including flat
/// horizontal roof-like sails).
/// </summary>
public static class SailCollisionMeshBuilder
{
  public const float DefaultHalfThickness = 0.05f;
  public const float MinimumNormalSqr = 1e-6f;

  public readonly struct CollisionMeshData
  {
    public readonly string Name;
    public readonly Vector3[] Vertices;
    public readonly int[] Triangles;
    public readonly Vector3 Normal;

    public CollisionMeshData(
      string name,
      Vector3[] vertices,
      int[] triangles,
      Vector3 normal)
    {
      Name = name;
      Vertices = vertices;
      Triangles = triangles;
      Normal = normal;
    }
  }

  public static bool TryBuildPrism(
    IReadOnlyList<Vector3>? corners,
    out CollisionMeshData meshData,
    float halfThickness = DefaultHalfThickness)
  {
    meshData = default;

    if (corners == null || corners.Count is not (3 or 4))
    {
      return false;
    }

    var effectiveHalfThickness = Mathf.Max(halfThickness, 0.01f);

    if (!TryComputePlaneNormal(corners, out var normal))
    {
      return false;
    }

    var offset = normal * effectiveHalfThickness;

    if (corners.Count == 3)
    {
      var vertices = new[]
      {
        corners[0] + offset, // 0: front A
        corners[1] + offset, // 1: front B
        corners[2] + offset, // 2: front C
        corners[0] - offset, // 3: back A
        corners[1] - offset, // 4: back B
        corners[2] - offset  // 5: back C
      };

      // Outward-facing triangles assuming (0, 1, 2) winds around +normal.
      var triangles = new[]
      {
        // Front face (+normal)
        0, 1, 2,
        // Back face (-normal)
        3, 5, 4,
        // Side AB
        0, 3, 4,
        0, 4, 1,
        // Side BC
        1, 4, 5,
        1, 5, 2,
        // Side CA
        2, 5, 3,
        2, 3, 0
      };

      meshData = new CollisionMeshData(
        "SailCollider_TriPrism",
        vertices,
        triangles,
        normal);
      return true;
    }

    var quadVertices = new[]
    {
      corners[0] + offset, // 0: front 0
      corners[1] + offset, // 1: front 1
      corners[2] + offset, // 2: front 2
      corners[3] + offset, // 3: front 3
      corners[0] - offset, // 4: back 0
      corners[1] - offset, // 5: back 1
      corners[2] - offset, // 6: back 2
      corners[3] - offset  // 7: back 3
    };

    var quadTriangles = new[]
    {
      // Front face (+normal)
      0, 1, 2,
      0, 2, 3,
      // Back face (-normal)
      4, 6, 5,
      4, 7, 6,
      // Side 0-1
      0, 4, 5,
      0, 5, 1,
      // Side 1-2
      1, 5, 6,
      1, 6, 2,
      // Side 2-3
      2, 6, 7,
      2, 7, 3,
      // Side 3-0
      3, 7, 4,
      3, 4, 0
    };

    meshData = new CollisionMeshData(
      "SailCollider_QuadPrism",
      quadVertices,
      quadTriangles,
      normal);
    return true;
  }

  public static bool TryComputePlaneNormal(
    IReadOnlyList<Vector3>? corners,
    out Vector3 normal)
  {
    normal = Vector3.zero;

    if (corners == null || corners.Count is not (3 or 4))
    {
      return false;
    }

    if (corners.Count == 3)
    {
      var cross = Vector3.Cross(
        corners[1] - corners[0],
        corners[2] - corners[0]);

      if (cross.sqrMagnitude <= MinimumNormalSqr)
      {
        return false;
      }

      normal = cross.normalized;
      return true;
    }

    // For a 4-point quad, sum the two triangle normals so slightly non-planar
    // quads or a degenerate single corner still yield a stable plane normal.
    var crossA = Vector3.Cross(
      corners[1] - corners[0],
      corners[2] - corners[0]);
    var crossB = Vector3.Cross(
      corners[2] - corners[0],
      corners[3] - corners[0]);

    var combined = crossA + crossB;
    if (combined.sqrMagnitude <= MinimumNormalSqr)
    {
      combined = crossA.sqrMagnitude >= crossB.sqrMagnitude ? crossA : crossB;
    }

    if (combined.sqrMagnitude <= MinimumNormalSqr)
    {
      return false;
    }

    normal = combined.normalized;
    return true;
  }
}
