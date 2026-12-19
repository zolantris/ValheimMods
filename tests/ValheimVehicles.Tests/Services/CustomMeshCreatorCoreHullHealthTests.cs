using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Services;
using Random = System.Random;

namespace ValheimVehicles.Tests.Services;

/// <summary>
/// Asserts hulls built via CustomMeshCreatorCore are healthy regardless of point order.
/// </summary>
[TestFixture]
public class CustomMeshCreatorCoreHullHealthTests
{
  private const float Eps = 1e-3f;

  private static List<Vector3> BoxWithExtras()
  {
    return new List<Vector3>
    {
      new(0f, 0f, 0f), new(4f, 0f, 0f), new(0f, 4f, 0f), new(4f, 4f, 0f),
      new(0f, 0f, 4f), new(4f, 0f, 4f), new(0f, 4f, 4f), new(4f, 4f, 4f),
      new(2f, 2f, 6f), // apex outside the box
      new(2f, 2f, 2f), // interior point
      new(2f, 0f, 2f) // face point (not a corner)
    };
  }

  private static List<Vector3> Shuffle(List<Vector3> source, int seed)
  {
    var rng = new Random(seed);
    var copy = new List<Vector3>(source);
    for (var i = copy.Count - 1; i > 0; i--)
    {
      var j = rng.Next(i + 1);
      (copy[i], copy[j]) = (copy[j], copy[i]);
    }

    return copy;
  }

  private static float SignedVolume(WaterMaskHullData h)
  {
    var volume = 0f;
    for (var i = 0; i < h.Triangles.Length; i += 3)
    {
      var a = h.Vertices[h.Triangles[i]];
      var b = h.Vertices[h.Triangles[i + 1]];
      var c = h.Vertices[h.Triangles[i + 2]];
      volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6f;
    }

    return volume;
  }

  private static void AssertHealthy(WaterMaskHullData h, IReadOnlyList<Vector3> input)
  {
    Assert.That(h.Triangles.Length % 3, Is.EqualTo(0));
    Assert.That(h.Triangles.Length, Is.GreaterThanOrEqualTo(12));

    // indices valid
    foreach (var idx in h.Triangles)
    {
      Assert.That(idx, Is.InRange(0, h.Vertices.Length - 1));
    }

    // vertices finite and unique, and each one is one of the (centered) input points
    var seen = new HashSet<Vector3>();
    foreach (var v in h.Vertices)
    {
      Assert.That(float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z), Is.True);
      Assert.That(seen.Add(v), Is.True, "duplicate vertex " + v);
      var matches = false;
      foreach (var p in input)
      {
        if ((p - h.LocalCenter - v).sqrMagnitude < Eps * Eps)
        {
          matches = true;
          break;
        }
      }

      Assert.That(matches, Is.True, "vertex not from input: " + v);
    }

    // no degenerate triangles, each face is outward facing, all points lie inside every face plane
    for (var i = 0; i < h.Triangles.Length; i += 3)
    {
      var a = h.Vertices[h.Triangles[i]];
      var b = h.Vertices[h.Triangles[i + 1]];
      var c = h.Vertices[h.Triangles[i + 2]];
      var cross = Vector3.Cross(b - a, c - a);
      Assert.That(cross.magnitude, Is.GreaterThan(Eps), "degenerate triangle");
      var n = cross.normalized;
      Assert.That(Vector3.Dot(n, ((a + b + c) / 3f)), Is.GreaterThan(0f), "face not outward");
      foreach (var p in input)
      {
        var centered = p - h.LocalCenter;
        Assert.That(Vector3.Dot(n, centered - a), Is.LessThanOrEqualTo(Eps), "point outside hull");
      }
    }

    Assert.That(SignedVolume(h), Is.GreaterThan(0f));

    // closed manifold: every directed edge has exactly one opposite
    var edges = new Dictionary<(int, int), int>();
    for (var i = 0; i < h.Triangles.Length; i += 3)
    {
      for (var k = 0; k < 3; k++)
      {
        var e = (h.Triangles[i + k], h.Triangles[i + (k + 1) % 3]);
        edges[e] = edges.TryGetValue(e, out var n) ? n + 1 : 1;
      }
    }

    foreach (var kv in edges)
    {
      Assert.That(kv.Value, Is.EqualTo(1), "edge used twice in same direction");
      Assert.That(edges.ContainsKey((kv.Key.Item2, kv.Key.Item1)), Is.True, "open edge");
    }
  }

  [Test]
  public void TryBuildConvexHull_OrderedPoints_IsHealthy()
  {
    var points = BoxWithExtras();
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(points, 8, out var hull), Is.True);
    AssertHealthy(hull!, points);
  }

  [Test]
  public void TryBuildConvexHull_RandomOrders_AreHealthyAndEquivalent()
  {
    var baseline = BoxWithExtras();
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(baseline, 8, out var baseHull), Is.True);
    var baseVolume = SignedVolume(baseHull!);

    for (var seed = 0; seed < 50; seed++)
    {
      var shuffled = Shuffle(baseline, seed);
      Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(shuffled, 8, out var hull), Is.True, "seed " + seed);
      AssertHealthy(hull!, shuffled);
      Assert.That(SignedVolume(hull!), Is.EqualTo(baseVolume).Within(0.01f), "seed " + seed);
      Assert.That(hull!.LocalCenter, Is.EqualTo(baseHull!.LocalCenter));
      Assert.That(hull.LocalSize, Is.EqualTo(baseHull.LocalSize));
      // coplanar face points may legitimately be kept or dropped depending on order, so only volume/bounds must match.
    }
  }

  [Test]
  public void TryBuildConvexHull_RandomScatteredPoints_AreHealthyForAnyOrder()
  {
    var rng = new Random(1234);
    var points = new List<Vector3>();
    for (var i = 0; i < 20; i++)
    {
      points.Add(new Vector3(
        (float)(rng.NextDouble() * 10 - 5),
        (float)(rng.NextDouble() * 6 - 3),
        (float)(rng.NextDouble() * 10 - 5)));
    }

    for (var seed = 0; seed < 25; seed++)
    {
      var shuffled = Shuffle(points, seed);
      Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(shuffled, 8, out var hull), Is.True, "seed " + seed);
      AssertHealthy(hull!, shuffled);
    }
  }

  [Test]
  public void TryBuildConvexHull_UserPlacedPointsAtDifferentHeightsAndShuffled_IsHealthy()
  {
    // roughly a hull shape: uneven y/world offsets, like placed in-game
    var points = new List<Vector3>
    {
      new(100f, 30f, 100f), new(104f, 30f, 100f), new(104f, 30f, 108f), new(100f, 30f, 108f),
      new(100f, 33f, 100f), new(104f, 33.5f, 100f), new(104f, 33f, 108f), new(100f, 32.5f, 108f),
      new(102f, 28f, 104f)
    };

    for (var seed = 0; seed < 25; seed++)
    {
      var shuffled = Shuffle(points, seed);
      Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(shuffled, 8, out var hull), Is.True, "seed " + seed);
      AssertHealthy(hull!, shuffled);
    }
  }

  [Test]
  public void TryBuildConvexHull_DuplicatePointsInAnyOrder_StillHealthy()
  {
    var points = BoxWithExtras();
    points.Add(new Vector3(0f, 0f, 0f));
    points.Add(new Vector3(4f, 4f, 4f));

    for (var seed = 0; seed < 20; seed++)
    {
      var shuffled = Shuffle(points, seed);
      if (CustomMeshCreatorCore.TryBuildConvexHull(shuffled, 8, out var hull))
      {
        AssertHealthy(hull!, shuffled);
      }
    }
  }

  [Test]
  public void TryBuildConvexHull_CoplanarPointsInAnyOrder_NeverReturnsBrokenHull()
  {
    var flat = new List<Vector3>();
    for (var x = 0; x < 3; x++)
    for (var z = 0; z < 3; z++)
    {
      flat.Add(new Vector3(x, 5f, z));
    }

    for (var seed = 0; seed < 20; seed++)
    {
      var shuffled = Shuffle(flat, seed);
      Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(shuffled, 8, out var hull), Is.False, "seed " + seed);
      Assert.That(hull, Is.Null);
    }
  }
}
