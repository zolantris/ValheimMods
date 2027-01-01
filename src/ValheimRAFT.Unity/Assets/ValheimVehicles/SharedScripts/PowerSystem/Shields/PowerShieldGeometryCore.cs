// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using PowerSystem.Enums;
using UnityEngine;

namespace PowerSystem.SharedScripts
{
  /// <summary>
  /// Outward-facing plane belonging to a shield convex hull (<c>dot(Normal, p) + Distance &lt;= 0</c> is inside).
  /// </summary>
  public struct PowerShieldPlane
  {
    public Vector3 Normal;
    public float Distance;

    public PowerShieldPlane(Vector3 normal, float distance)
    {
      Normal = normal;
      Distance = distance;
    }

    public float GetSignedDistance(Vector3 point)
    {
      return Vector3.Dot(Normal, point) + Distance;
    }
  }

  /// <summary>
  /// Pure C# mesh output for procedural PowerSystem shield barriers (Dome, Rectangle, Custom ConvexHull).
  /// </summary>
  public sealed class PowerShieldMeshData
  {
    public Vector3[] Vertices = Array.Empty<Vector3>();
    public int[] Triangles = Array.Empty<int>();
    public Vector3[] Normals = Array.Empty<Vector3>();
    public Vector2[] Uvs = Array.Empty<Vector2>();
    public PowerShieldPlane[] FacePlanes = Array.Empty<PowerShieldPlane>();
    public float SurfaceArea;
    public float BoundsExtent;
    public Vector3 Center;
  }

  /// <summary>
  /// Pure C# geometry, mesh generation, containment, and combat/one-way-exit queries for PowerSystem shields.
  /// Zero Valheim dependencies so it runs identically in Unity, Valheim, and headless NUnit tests.
  /// </summary>
  public static class PowerShieldGeometryCore
  {
    private const float PlaneEpsilon = 1e-4f;

    /// <summary>
    /// Builds a geodesic icosphere mesh for Dome shields.
    /// </summary>
    public static PowerShieldMeshData BuildDomeMeshData(float radius, int subdivisions = 2)
    {
      var safeRadius = float.IsNaN(radius) || float.IsInfinity(radius) ? 4f : Mathf.Clamp(radius, 1f, 200f);
      var safeSubdivisions = Mathf.Clamp(subdivisions, 0, 3);

      var verts = new List<Vector3>();
      var tris = new List<int>();

      var t = (1f + Mathf.Sqrt(5f)) * 0.5f;
      AddNormalized(verts, new Vector3(-1f, t, 0f));
      AddNormalized(verts, new Vector3(1f, t, 0f));
      AddNormalized(verts, new Vector3(-1f, -t, 0f));
      AddNormalized(verts, new Vector3(1f, -t, 0f));

      AddNormalized(verts, new Vector3(0f, -1f, t));
      AddNormalized(verts, new Vector3(0f, 1f, t));
      AddNormalized(verts, new Vector3(0f, -1f, -t));
      AddNormalized(verts, new Vector3(0f, 1f, -t));

      AddNormalized(verts, new Vector3(t, 0f, -1f));
      AddNormalized(verts, new Vector3(t, 0f, 1f));
      AddNormalized(verts, new Vector3(-t, 0f, -1f));
      AddNormalized(verts, new Vector3(-t, 0f, 1f));

      int[] baseIndices =
      {
        0, 11, 5,   0, 5, 1,    0, 1, 7,    0, 7, 10,   0, 10, 11,
        1, 5, 9,    5, 11, 4,   11, 10, 2,  10, 7, 6,   7, 1, 8,
        3, 9, 4,    3, 4, 2,    3, 2, 6,    3, 6, 8,    3, 8, 9,
        4, 9, 5,    2, 4, 11,   6, 2, 10,   8, 6, 7,    9, 8, 1
      };
      tris.AddRange(baseIndices);

      var midpointCache = new Dictionary<long, int>();
      for (var s = 0; s < safeSubdivisions; s++)
      {
        var nextTris = new List<int>(tris.Count * 4);
        for (var i = 0; i < tris.Count; i += 3)
        {
          var a = tris[i];
          var b = tris[i + 1];
          var c = tris[i + 2];

          var ab = GetOrCreateMidpoint(verts, midpointCache, a, b);
          var bc = GetOrCreateMidpoint(verts, midpointCache, b, c);
          var ca = GetOrCreateMidpoint(verts, midpointCache, c, a);

          nextTris.Add(a); nextTris.Add(ab); nextTris.Add(ca);
          nextTris.Add(b); nextTris.Add(bc); nextTris.Add(ab);
          nextTris.Add(c); nextTris.Add(ca); nextTris.Add(bc);
          nextTris.Add(ab); nextTris.Add(bc); nextTris.Add(ca);
        }
        tris = nextTris;
      }

      var finalVerts = new Vector3[verts.Count];
      var finalNormals = new Vector3[verts.Count];
      var finalUvs = new Vector2[verts.Count];
      for (var i = 0; i < verts.Count; i++)
      {
        var dir = verts[i].normalized;
        finalNormals[i] = dir;
        finalVerts[i] = dir * safeRadius;
        var u = 0.5f + Mathf.Atan2(dir.z, dir.x) / (2f * Mathf.PI);
        var v = 0.5f - Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) / Mathf.PI;
        finalUvs[i] = new Vector2(u, v);
      }

      return new PowerShieldMeshData
      {
        Vertices = finalVerts,
        Triangles = tris.ToArray(),
        Normals = finalNormals,
        Uvs = finalUvs,
        FacePlanes = Array.Empty<PowerShieldPlane>(),
        SurfaceArea = 4f * Mathf.PI * safeRadius * safeRadius,
        BoundsExtent = safeRadius,
        Center = Vector3.zero
      };
    }

    /// <summary>
    /// Builds a subdivided thin box barrier mesh for rectangular (4x4 / 8x8 / custom sized) panel shields.
    /// Front face points toward +Z (exterior), back face toward -Z (interior).
    /// </summary>
    public static PowerShieldMeshData BuildRectangleMeshData(
      float width,
      float height,
      float thickness = 0.25f,
      int subdivisions = 2)
    {
      var safeW = float.IsNaN(width) || float.IsInfinity(width) ? 4f : Mathf.Clamp(width, 1f, 64f);
      var safeH = float.IsNaN(height) || float.IsInfinity(height) ? 4f : Mathf.Clamp(height, 1f, 64f);
      var safeT = float.IsNaN(thickness) || float.IsInfinity(thickness) ? 0.25f : Mathf.Clamp(thickness, 0.05f, 2f);
      var grid = Mathf.Clamp(subdivisions, 1, 8);

      var verts = new List<Vector3>();
      var normals = new List<Vector3>();
      var uvs = new List<Vector2>();
      var tris = new List<int>();

      var halfW = safeW * 0.5f;
      var halfH = safeH * 0.5f;
      var halfT = safeT * 0.5f;

      // Subdivided front (+Z) and back (-Z) faces for clean impact distortion across the panel.
      AddSubdividedFace(verts, normals, uvs, tris, new Vector3(-halfW, -halfH, halfT), Vector3.right * safeW, Vector3.up * safeH, Vector3.forward, grid, flipWinding: false);
      AddSubdividedFace(verts, normals, uvs, tris, new Vector3(halfW, -halfH, -halfT), Vector3.left * safeW, Vector3.up * safeH, Vector3.back, grid, flipWinding: false);

      // Thin border rim faces (top, bottom, left, right)
      AddSubdividedFace(verts, normals, uvs, tris, new Vector3(-halfW, halfH, halfT), Vector3.right * safeW, Vector3.back * safeT, Vector3.up, 1, flipWinding: false);
      AddSubdividedFace(verts, normals, uvs, tris, new Vector3(-halfW, -halfH, -halfT), Vector3.right * safeW, Vector3.forward * safeT, Vector3.down, 1, flipWinding: false);
      AddSubdividedFace(verts, normals, uvs, tris, new Vector3(halfW, -halfH, halfT), Vector3.back * safeT, Vector3.up * safeH, Vector3.right, 1, flipWinding: false);
      AddSubdividedFace(verts, normals, uvs, tris, new Vector3(-halfW, -halfH, -halfT), Vector3.forward * safeT, Vector3.up * safeH, Vector3.left, 1, flipWinding: false);

      var planes = new PowerShieldPlane[]
      {
        new PowerShieldPlane(Vector3.forward, -halfT),
        new PowerShieldPlane(Vector3.back, -halfT),
        new PowerShieldPlane(Vector3.right, -halfW),
        new PowerShieldPlane(Vector3.left, -halfW),
        new PowerShieldPlane(Vector3.up, -halfH),
        new PowerShieldPlane(Vector3.down, -halfH)
      };

      return new PowerShieldMeshData
      {
        Vertices = verts.ToArray(),
        Triangles = tris.ToArray(),
        Normals = normals.ToArray(),
        Uvs = uvs.ToArray(),
        FacePlanes = planes,
        SurfaceArea = safeW * safeH,
        BoundsExtent = Mathf.Max(halfW, halfH),
        Center = Vector3.zero
      };
    }

    /// <summary>
    /// Builds a padded 3D convex hull mesh wrapping the provided local-space points.
    /// Safely falls back to a padded bounding box if points are degenerate, coplanar, or fewer than 4.
    /// </summary>
    public static PowerShieldMeshData BuildConvexHullMeshData(IReadOnlyList<Vector3>? localPoints, float padding = 1.25f)
    {
      var safePadding = float.IsNaN(padding) || float.IsInfinity(padding) ? 1.25f : Mathf.Clamp(padding, 0f, 10f);
      var cleaned = SanitizeDistinctPoints(localPoints);
      if (cleaned.Count < 4)
      {
        return BuildPaddedBoxMeshData(cleaned, safePadding);
      }

      if (!TryBuildIncrementalConvexHull(cleaned, out var hullVerts, out var hullFaces))
      {
        return BuildPaddedBoxMeshData(cleaned, safePadding);
      }

      var centroid = Vector3.zero;
      for (var i = 0; i < hullVerts.Count; i++)
      {
        centroid += hullVerts[i];
      }
      centroid /= hullVerts.Count;

      // Expand vertices outward from centroid by padding so the barrier clears exterior geometry cleanly.
      var paddedVerts = new Vector3[hullVerts.Count];
      var maxExtent = 0.5f;
      for (var i = 0; i < hullVerts.Count; i++)
      {
        var dir = hullVerts[i] - centroid;
        var mag = dir.magnitude;
        var padded = mag > 1e-4f
          ? hullVerts[i] + (dir / mag) * safePadding
          : hullVerts[i] + Vector3.up * safePadding;
        paddedVerts[i] = padded;
        var extent = (padded - centroid).magnitude;
        if (extent > maxExtent) maxExtent = extent;
      }

      var outVerts = new List<Vector3>(hullFaces.Count * 3);
      var outNormals = new List<Vector3>(hullFaces.Count * 3);
      var outUvs = new List<Vector2>(hullFaces.Count * 3);
      var outTris = new List<int>(hullFaces.Count * 3);
      var planes = new List<PowerShieldPlane>(hullFaces.Count);
      var totalArea = 0f;

      for (var f = 0; f < hullFaces.Count; f++)
      {
        var face = hullFaces[f];
        var a = paddedVerts[face.A];
        var b = paddedVerts[face.B];
        var c = paddedVerts[face.C];

        var cross = Vector3.Cross(b - a, c - a);
        var crossMag = cross.magnitude;
        if (crossMag <= 1e-5f) continue;

        var normal = cross / crossMag;
        if (Vector3.Dot(normal, a - centroid) < 0f)
        {
          // Ensure outward winding
          var tmp = b;
          b = c;
          c = tmp;
          normal = -normal;
        }

        totalArea += crossMag * 0.5f;

        var baseIdx = outVerts.Count;
        outVerts.Add(a);
        outVerts.Add(b);
        outVerts.Add(c);
        outNormals.Add(normal);
        outNormals.Add(normal);
        outNormals.Add(normal);

        outUvs.Add(ComputeTriplanarUv(a, normal));
        outUvs.Add(ComputeTriplanarUv(b, normal));
        outUvs.Add(ComputeTriplanarUv(c, normal));

        outTris.Add(baseIdx);
        outTris.Add(baseIdx + 1);
        outTris.Add(baseIdx + 2);

        planes.Add(new PowerShieldPlane(normal, -Vector3.Dot(normal, a)));
      }

      if (outTris.Count == 0)
      {
        return BuildPaddedBoxMeshData(cleaned, safePadding);
      }

      return new PowerShieldMeshData
      {
        Vertices = outVerts.ToArray(),
        Triangles = outTris.ToArray(),
        Normals = outNormals.ToArray(),
        Uvs = outUvs.ToArray(),
        FacePlanes = planes.ToArray(),
        SurfaceArea = Mathf.Max(4f, totalArea),
        BoundsExtent = maxExtent,
        Center = centroid
      };
    }

    /// <summary>
    /// Determines whether a local-space point lies on the protected interior side of a shield.
    /// </summary>
    public static bool IsPointInsideShield(
      PowerShieldType shieldType,
      Vector3 localPoint,
      float domeRadius,
      float panelWidth,
      float panelHeight,
      IReadOnlyList<PowerShieldPlane>? convexHullPlanes = null)
    {
      if (float.IsNaN(localPoint.x) || float.IsNaN(localPoint.y) || float.IsNaN(localPoint.z))
      {
        return false;
      }

      switch (shieldType)
      {
        case PowerShieldType.Dome:
        {
          var r = Mathf.Max(0.1f, domeRadius);
          return localPoint.sqrMagnitude <= r * r;
        }
        case PowerShieldType.Rectangle4x4:
        case PowerShieldType.Rectangle8x8:
        {
          // Local -Z is behind/interior of the panel; +Z is exterior.
          var halfW = Mathf.Max(0.5f, panelWidth * 0.5f) + 1f;
          var halfH = Mathf.Max(0.5f, panelHeight * 0.5f) + 1f;
          return localPoint.z < 0f &&
                 Mathf.Abs(localPoint.x) <= halfW &&
                 Mathf.Abs(localPoint.y) <= halfH;
        }
        case PowerShieldType.Custom:
        {
          if (convexHullPlanes == null || convexHullPlanes.Count == 0)
          {
            var r = Mathf.Max(0.5f, domeRadius);
            return localPoint.sqrMagnitude <= r * r;
          }

          for (var i = 0; i < convexHullPlanes.Count; i++)
          {
            if (convexHullPlanes[i].GetSignedDistance(localPoint) > 0.05f)
            {
              return false;
            }
          }
          return true;
        }
        default:
          return false;
      }
    }

    /// <summary>
    /// Returns true when an attack should pass through the shield unblocked.
    /// </summary>
    public static bool ShouldAllowAttack(PowerShieldAttackMode mode, bool attackerIsInside)
    {
      return mode == PowerShieldAttackMode.AllowInteriorAttacks && attackerIsInside;
    }

    /// <summary>
    /// Evaluates one-way exit permission for a player interacting with an active physical shield.
    /// Players who start inside may pass outward through the barrier; once outside, re-entry is blocked
    /// until the shield is turned off (e.g. using the Shield Remote).
    /// </summary>
    public static bool EvaluateOneWayExitPassThrough(
      bool wasTrackedInside,
      bool isCurrentlyInside,
      bool isNearBoundary,
      bool allowOneWayExit,
      out bool nextTrackedInside)
    {
      if (!allowOneWayExit)
      {
        nextTrackedInside = isCurrentlyInside;
        return false;
      }

      if (isCurrentlyInside)
      {
        nextTrackedInside = true;
        return isNearBoundary;
      }

      // Already crossed outside: allow clearance only while still overlapping boundary on exit frame,
      // then lock out re-entry once clear.
      if (wasTrackedInside && isNearBoundary)
      {
        nextTrackedInside = true;
        return true;
      }

      nextTrackedInside = false;
      return false;
    }

    private struct HullFace
    {
      public int A;
      public int B;
      public int C;
      public Vector3 Normal;
      public float Distance;

      public HullFace(int a, int b, int c, List<Vector3> pts)
      {
        A = a;
        B = b;
        C = c;
        var n = Vector3.Cross(pts[b] - pts[a], pts[c] - pts[a]);
        var mag = n.magnitude;
        Normal = mag > 1e-6f ? n / mag : Vector3.up;
        Distance = -Vector3.Dot(Normal, pts[a]);
      }

      public float SignedDistance(Vector3 p)
      {
        return Vector3.Dot(Normal, p) + Distance;
      }
    }

    private static List<Vector3> SanitizeDistinctPoints(IReadOnlyList<Vector3>? raw)
    {
      var result = new List<Vector3>();
      if (raw == null) return result;
      var seen = new HashSet<Vector3Int>();
      for (var i = 0; i < raw.Count; i++)
      {
        var p = raw[i];
        if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) ||
            float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z))
        {
          continue;
        }
        var key = new Vector3Int(
          Mathf.RoundToInt(p.x * 100f),
          Mathf.RoundToInt(p.y * 100f),
          Mathf.RoundToInt(p.z * 100f));
        if (seen.Add(key))
        {
          result.Add(p);
        }
      }
      return result;
    }

    private static bool TryBuildIncrementalConvexHull(
      List<Vector3> points,
      out List<Vector3> hullVerts,
      out List<HullFace> faces)
    {
      hullVerts = points;
      faces = new List<HullFace>();

      // Step 1: pick initial non-degenerate tetrahedron.
      var i0 = 0;
      var i1 = -1;
      var bestDistSqr = 0f;
      for (var i = 1; i < points.Count; i++)
      {
        var d = (points[i] - points[i0]).sqrMagnitude;
        if (d > bestDistSqr)
        {
          bestDistSqr = d;
          i1 = i;
        }
      }
      if (i1 < 0 || bestDistSqr < 1e-6f) return false;

      var lineDir = (points[i1] - points[i0]).normalized;
      var i2 = -1;
      var bestLineDistSqr = 0f;
      for (var i = 0; i < points.Count; i++)
      {
        if (i == i0 || i == i1) continue;
        var cross = Vector3.Cross(points[i] - points[i0], lineDir);
        var d = cross.sqrMagnitude;
        if (d > bestLineDistSqr)
        {
          bestLineDistSqr = d;
          i2 = i;
        }
      }
      if (i2 < 0 || bestLineDistSqr < 1e-6f) return false;

      var triNormal = Vector3.Cross(points[i1] - points[i0], points[i2] - points[i0]).normalized;
      var i3 = -1;
      var bestPlaneDist = 0f;
      for (var i = 0; i < points.Count; i++)
      {
        if (i == i0 || i == i1 || i == i2) continue;
        var d = Mathf.Abs(Vector3.Dot(points[i] - points[i0], triNormal));
        if (d > bestPlaneDist)
        {
          bestPlaneDist = d;
          i3 = i;
        }
      }
      if (i3 < 0 || bestPlaneDist < 1e-4f) return false;

      var tetCenter = (points[i0] + points[i1] + points[i2] + points[i3]) * 0.25f;
      faces.Add(CreateOutwardFace(i0, i1, i2, points, tetCenter));
      faces.Add(CreateOutwardFace(i0, i1, i3, points, tetCenter));
      faces.Add(CreateOutwardFace(i1, i2, i3, points, tetCenter));
      faces.Add(CreateOutwardFace(i2, i0, i3, points, tetCenter));

      // Step 2: incremental hull expansion.
      var visibleIndices = new List<int>();
      var edgeCounts = new Dictionary<long, int>();
      var edgeOrder = new List<long>();

      for (var pIdx = 0; pIdx < points.Count; pIdx++)
      {
        if (pIdx == i0 || pIdx == i1 || pIdx == i2 || pIdx == i3) continue;
        var p = points[pIdx];

        visibleIndices.Clear();
        for (var f = 0; f < faces.Count; f++)
        {
          if (faces[f].SignedDistance(p) > PlaneEpsilon)
          {
            visibleIndices.Add(f);
          }
        }

        if (visibleIndices.Count == 0) continue;

        edgeCounts.Clear();
        edgeOrder.Clear();
        for (var v = 0; v < visibleIndices.Count; v++)
        {
          var face = faces[visibleIndices[v]];
          CountDirectedEdge(edgeCounts, edgeOrder, face.A, face.B);
          CountDirectedEdge(edgeCounts, edgeOrder, face.B, face.C);
          CountDirectedEdge(edgeCounts, edgeOrder, face.C, face.A);
        }

        // Remove visible faces in reverse order.
        for (var v = visibleIndices.Count - 1; v >= 0; v--)
        {
          faces.RemoveAt(visibleIndices[v]);
        }

        // Add horizon faces connecting boundary edges to the new vertex.
        for (var e = 0; e < edgeOrder.Count; e++)
        {
          var directed = edgeOrder[e];
          var a = (int)(directed >> 32);
          var b = (int)(directed & 0xFFFFFFFFL);
          var reverseKey = ((long)b << 32) | (uint)a;
          if (!edgeCounts.ContainsKey(reverseKey))
          {
            faces.Add(CreateOutwardFace(a, b, pIdx, points, tetCenter));
          }
        }
      }

      return faces.Count >= 4;
    }

    private static HullFace CreateOutwardFace(int a, int b, int c, List<Vector3> pts, Vector3 interiorPoint)
    {
      var face = new HullFace(a, b, c, pts);
      if (face.SignedDistance(interiorPoint) > 0f)
      {
        face = new HullFace(a, c, b, pts);
      }
      return face;
    }

    private static void CountDirectedEdge(Dictionary<long, int> counts, List<long> order, int a, int b)
    {
      var key = ((long)a << 32) | (uint)b;
      if (counts.TryGetValue(key, out var existing))
      {
        counts[key] = existing + 1;
      }
      else
      {
        counts[key] = 1;
        order.Add(key);
      }
    }

    private static PowerShieldMeshData BuildPaddedBoxMeshData(List<Vector3> points, float padding)
    {
      Vector3 min;
      Vector3 max;
      if (points.Count == 0)
      {
        var half = Mathf.Max(2f, padding + 2f);
        min = new Vector3(-half, -half, -half);
        max = new Vector3(half, half, half);
      }
      else
      {
        min = points[0];
        max = points[0];
        for (var i = 1; i < points.Count; i++)
        {
          min = Vector3.Min(min, points[i]);
          max = Vector3.Max(max, points[i]);
        }
        var pad = Vector3.one * Mathf.Max(0.5f, padding);
        min -= pad;
        max += pad;
      }

      var size = max - min;
      var center = (min + max) * 0.5f;
      var box = BuildRectangleMeshData(
        Mathf.Max(1f, size.x),
        Mathf.Max(1f, size.y),
        Mathf.Max(1f, size.z),
        subdivisions: 2);

      for (var i = 0; i < box.Vertices.Length; i++)
      {
        box.Vertices[i] += center;
      }

      var halfSize = size * 0.5f;
      box.FacePlanes = new PowerShieldPlane[]
      {
        new PowerShieldPlane(Vector3.right, -Vector3.Dot(Vector3.right, center + Vector3.right * halfSize.x)),
        new PowerShieldPlane(Vector3.left, -Vector3.Dot(Vector3.left, center + Vector3.left * halfSize.x)),
        new PowerShieldPlane(Vector3.up, -Vector3.Dot(Vector3.up, center + Vector3.up * halfSize.y)),
        new PowerShieldPlane(Vector3.down, -Vector3.Dot(Vector3.down, center + Vector3.down * halfSize.y)),
        new PowerShieldPlane(Vector3.forward, -Vector3.Dot(Vector3.forward, center + Vector3.forward * halfSize.z)),
        new PowerShieldPlane(Vector3.back, -Vector3.Dot(Vector3.back, center + Vector3.back * halfSize.z))
      };
      box.SurfaceArea = 2f * (size.x * size.y + size.y * size.z + size.x * size.z);
      box.BoundsExtent = halfSize.magnitude;
      box.Center = center;
      return box;
    }

    private static void AddNormalized(List<Vector3> verts, Vector3 v)
    {
      verts.Add(v.normalized);
    }

    private static int GetOrCreateMidpoint(List<Vector3> verts, Dictionary<long, int> cache, int a, int b)
    {
      var smaller = a < b ? a : b;
      var larger = a < b ? b : a;
      var key = ((long)smaller << 32) | (uint)larger;
      if (cache.TryGetValue(key, out var existing)) return existing;

      var mid = ((verts[a] + verts[b]) * 0.5f).normalized;
      var idx = verts.Count;
      verts.Add(mid);
      cache[key] = idx;
      return idx;
    }

    private static void AddSubdividedFace(
      List<Vector3> verts,
      List<Vector3> normals,
      List<Vector2> uvs,
      List<int> tris,
      Vector3 origin,
      Vector3 rightAxis,
      Vector3 upAxis,
      Vector3 normal,
      int grid,
      bool flipWinding)
    {
      var baseIdx = verts.Count;
      var stride = grid + 1;
      for (var y = 0; y <= grid; y++)
      {
        var v = (float)y / grid;
        for (var x = 0; x <= grid; x++)
        {
          var u = (float)x / grid;
          verts.Add(origin + rightAxis * u + upAxis * v);
          normals.Add(normal);
          uvs.Add(new Vector2(u, v));
        }
      }

      for (var y = 0; y < grid; y++)
      {
        for (var x = 0; x < grid; x++)
        {
          var i0 = baseIdx + y * stride + x;
          var i1 = i0 + 1;
          var i2 = i0 + stride;
          var i3 = i2 + 1;

          if (!flipWinding)
          {
            tris.Add(i0); tris.Add(i2); tris.Add(i1);
            tris.Add(i1); tris.Add(i2); tris.Add(i3);
          }
          else
          {
            tris.Add(i0); tris.Add(i1); tris.Add(i2);
            tris.Add(i1); tris.Add(i3); tris.Add(i2);
          }
        }
      }
    }

    private static Vector2 ComputeTriplanarUv(Vector3 pos, Vector3 normal)
    {
      var absN = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
      if (absN.x >= absN.y && absN.x >= absN.z)
      {
        return new Vector2(pos.z, pos.y);
      }
      if (absN.y >= absN.x && absN.y >= absN.z)
      {
        return new Vector2(pos.x, pos.z);
      }
      return new Vector2(pos.x, pos.y);
    }
  }
}
