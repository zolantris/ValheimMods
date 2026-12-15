using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class SailCollisionMeshBuilderTests
{
  [Test]
  public void TryBuildPrism_HorizontalRoofQuad_SEToNWOrder_ProducesNonZeroVolume3DPrism()
  {
    // Reproduces the reported placement order:
    // Facing SE: point 0, then point 1 to its right.
    // Turning NW: point 2 to its left, then point 3 to its right.
    // All four points share the same Y height (horizontal cloth roof).
    var seForward = new Vector3(1f, 0f, -1f).normalized;
    var seRight = Vector3.Cross(Vector3.up, seForward).normalized;
    var nwForward = -seForward;
    var nwRight = Vector3.Cross(Vector3.up, nwForward).normalized;

    var p0 = new Vector3(0f, 3f, 0f);
    var p1 = p0 + seRight * 4f;
    var p2 = p1 + nwForward * 2f; // NW left from p1 side
    var p3 = p2 + nwRight * 4f;   // NW right back to p0 side

    var rawCorners = new List<Vector3> { p0, p1, p2, p3 };
    var center = SailCreatorGeometry.CalculateCentroid(rawCorners);
    var orderedWorld = SailCreatorGeometry.OrderCorners(rawCorners, center);

    var localCorners = new List<Vector3>(orderedWorld.Count);
    foreach (var corner in orderedWorld)
    {
      localCorners.Add(corner - center);
    }

    var built = SailCollisionMeshBuilder.TryBuildPrism(localCorners, out var meshData);

    Assert.That(built, Is.True);
    Assert.That(meshData.Name, Is.EqualTo("SailCollider_QuadPrism"));
    Assert.That(meshData.Vertices.Length, Is.EqualTo(8));
    Assert.That(meshData.Triangles.Length, Is.EqualTo(36));
    Assert.That(Mathf.Abs(meshData.Normal.y), Is.EqualTo(1f).Within(1e-4f));

    var bounds = ComputeBounds(meshData.Vertices);
    Assert.That(bounds.size.y, Is.EqualTo(SailCollisionMeshBuilder.DefaultHalfThickness * 2f).Within(1e-4f));
    Assert.That(ComputeSignedVolume(meshData.Vertices, meshData.Triangles), Is.GreaterThan(0.1f));
  }

  [Test]
  public void TryBuildPrism_HorizontalRoofTriangle_ProducesNonZeroVolume3DPrism()
  {
    var rawCorners = new List<Vector3>
    {
      new(0f, 3f, 0f),
      new(4f, 3f, 0f),
      new(2f, 3f, 3f)
    };
    var center = SailCreatorGeometry.CalculateCentroid(rawCorners);
    var orderedWorld = SailCreatorGeometry.OrderCorners(rawCorners, center);

    var localCorners = new List<Vector3>(orderedWorld.Count);
    foreach (var corner in orderedWorld)
    {
      localCorners.Add(corner - center);
    }

    var built = SailCollisionMeshBuilder.TryBuildPrism(localCorners, out var meshData);

    Assert.That(built, Is.True);
    Assert.That(meshData.Name, Is.EqualTo("SailCollider_TriPrism"));
    Assert.That(meshData.Vertices.Length, Is.EqualTo(6));
    Assert.That(meshData.Triangles.Length, Is.EqualTo(24));
    Assert.That(Mathf.Abs(meshData.Normal.y), Is.EqualTo(1f).Within(1e-4f));

    var bounds = ComputeBounds(meshData.Vertices);
    Assert.That(bounds.size.y, Is.EqualTo(SailCollisionMeshBuilder.DefaultHalfThickness * 2f).Within(1e-4f));
    Assert.That(ComputeSignedVolume(meshData.Vertices, meshData.Triangles), Is.GreaterThan(0.1f));
  }

  [Test]
  public void TryBuildPrism_ClampsTinyOrNegativeHalfThicknessToMinimum()
  {
    var corners = new List<Vector3>
    {
      new(0f, 0f, 0f),
      new(2f, 0f, 0f),
      new(0f, 2f, 0f)
    };

    var built = SailCollisionMeshBuilder.TryBuildPrism(corners, out var meshData, halfThickness: -5f);

    Assert.That(built, Is.True);
    var bounds = ComputeBounds(meshData.Vertices);
    Assert.That(bounds.size.z, Is.EqualTo(0.02f).Within(1e-4f));
  }

  [Test]
  public void TryBuildPrism_QuadWithCollapsedFirstTriangle_FallsBackToSecondTriangleNormal()
  {
    // Corners 0 and 1 are identical so crossA is zero, but crossB (0, 2, 3) is non-zero.
    var corners = new List<Vector3>
    {
      new(0f, 0f, 0f),
      new(0f, 0f, 0f),
      new(2f, 0f, 0f),
      new(0f, 2f, 0f)
    };

    var built = SailCollisionMeshBuilder.TryBuildPrism(corners, out var meshData);

    Assert.That(built, Is.True);
    Assert.That(Mathf.Abs(meshData.Normal.z), Is.EqualTo(1f).Within(1e-4f));
  }

  [Test]
  public void TryBuildPrism_QuadWithOppositeTriangleNormals_FallsBackToLargerTriangleNormal()
  {
    // Folded quad where crossA and crossB cancel out (combined == 0), so it falls back to crossA/crossB.
    var corners = new List<Vector3>
    {
      new(0f, 0f, 0f),
      new(2f, 0f, 0f),
      new(0f, 2f, 0f),
      new(2f, 0f, 0f)
    };

    var built = SailCollisionMeshBuilder.TryBuildPrism(corners, out var meshData);

    Assert.That(built, Is.True);
    Assert.That(Mathf.Abs(meshData.Normal.z), Is.EqualTo(1f).Within(1e-4f));
  }

  [Test]
  public void TryBuildPrism_RejectsNullInvalidCountAndCollinearCorners()
  {
    Assert.That(SailCollisionMeshBuilder.TryBuildPrism(null, out _), Is.False);
    Assert.That(SailCollisionMeshBuilder.TryBuildPrism(Array.Empty<Vector3>(), out _), Is.False);
    Assert.That(SailCollisionMeshBuilder.TryBuildPrism(new[] { Vector3.zero, Vector3.right }, out _), Is.False);
    Assert.That(SailCollisionMeshBuilder.TryBuildPrism(new[]
    {
      Vector3.zero, Vector3.right, Vector3.up, Vector3.forward, Vector3.one
    }, out _), Is.False);

    // Collinear 3-point
    Assert.That(SailCollisionMeshBuilder.TryBuildPrism(new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(2f, 0f, 0f)
    }, out _), Is.False);

    // Collinear 4-point
    Assert.That(SailCollisionMeshBuilder.TryBuildPrism(new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(2f, 0f, 0f),
      new Vector3(3f, 0f, 0f)
    }, out _), Is.False);
  }

  [Test]
  public void TryComputePlaneNormal_RejectsNullAndInvalidCount()
  {
    Assert.That(SailCollisionMeshBuilder.TryComputePlaneNormal(null, out _), Is.False);
    Assert.That(SailCollisionMeshBuilder.TryComputePlaneNormal(new[] { Vector3.zero, Vector3.one }, out _), Is.False);
  }

  private static Bounds ComputeBounds(Vector3[] vertices)
  {
    var bounds = new Bounds(vertices[0], Vector3.zero);
    for (var i = 1; i < vertices.Length; i++)
    {
      bounds.Encapsulate(vertices[i]);
    }

    return bounds;
  }

  private static float ComputeSignedVolume(Vector3[] vertices, int[] triangles)
  {
    var volume = 0f;
    for (var i = 0; i < triangles.Length; i += 3)
    {
      var a = vertices[triangles[i]];
      var b = vertices[triangles[i + 1]];
      var c = vertices[triangles[i + 2]];
      volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6f;
    }

    return volume;
  }
}
