using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Geometry;

[TestFixture]
public class ConvexHullCalculatorTests
{
  private ConvexHullCalculator _calculator = null!;
  private List<Vector3> _vertices = null!;
  private List<int> _triangles = null!;
  private List<Vector3> _normals = null!;

  [SetUp]
  public void SetUp()
  {
    _calculator = new ConvexHullCalculator();
    _vertices = new List<Vector3>();
    _triangles = new List<int>();
    _normals = new List<Vector3>();
  }

  private static List<Vector3> CreateCube(float scale = 1f)
  {
    var points = new List<Vector3>(8);
    foreach (var x in new[] { -1f, 1f })
    foreach (var y in new[] { -1f, 1f })
    foreach (var z in new[] { -1f, 1f })
    {
      points.Add(new Vector3(x, y, z) * scale);
    }
    return points;
  }

  private void AssertValidHull(List<Vector3> points, bool splitVertices = false)
  {
    var generated = _calculator.GenerateHull(points, splitVertices, ref _vertices, ref _triangles, ref _normals, out var bailed);
    Assert.That(generated, Is.True, "Valid geometry was rejected.");
    Assert.That(bailed, Is.False, "Valid geometry should not bail.");
    Assert.That(_vertices.Count, Is.GreaterThanOrEqualTo(4), "Hull must have at least 4 vertices.");
    Assert.That(_triangles.Count, Is.GreaterThanOrEqualTo(12), "Hull must have at least 4 triangles.");
    Assert.That(_triangles.Count % 3, Is.EqualTo(0), "Triangle index count must be divisible by 3.");

    double volume = 0;
    for (var i = 0; i < _triangles.Count; i += 3)
    {
      var i0 = _triangles[i];
      var i1 = _triangles[i + 1];
      var i2 = _triangles[i + 2];
      Assert.That(i0, Is.InRange(0, _vertices.Count - 1), "Invalid triangle index.");
      Assert.That(i1, Is.InRange(0, _vertices.Count - 1), "Invalid triangle index.");
      Assert.That(i2, Is.InRange(0, _vertices.Count - 1), "Invalid triangle index.");

      var a = _vertices[i0];
      var b = _vertices[i1];
      var c = _vertices[i2];
      var face = Vector3.Cross(b - a, c - a);
      Assert.That(float.IsFinite(face.sqrMagnitude) && face.sqrMagnitude > 0f, Is.True, "Degenerate triangle detected.");

      var unitNormal = face / face.magnitude;
      var tolerance = Math.Max(0.00001f, (b - a).magnitude * 0.00001f);
      foreach (var point in points)
      {
        Assert.That(Vector3.Dot(unitNormal, point - a), Is.LessThanOrEqualTo(tolerance),
          "A source point lies outside the generated hull.");
      }

      volume += Vector3.Dot(a - points[0], Vector3.Cross(b - points[0], c - points[0])) / 6.0;
    }

    Assert.That(double.IsFinite(volume) && volume > 0, Is.True, "Mesh has no positive enclosed volume.");
    if (splitVertices)
    {
      Assert.That(_normals.Count, Is.EqualTo(_vertices.Count), "Split-vertex normals count mismatch.");
      foreach (var n in _normals)
      {
        Assert.That(n.magnitude, Is.EqualTo(1f).Within(0.001f), "Normal must be unit length.");
      }
    }
  }

  private void AssertRejectedPreservesPreviousHull(List<Vector3> points)
  {
    // Seed with a known valid hull so we verify failure preserves previous output.
    AssertValidHull(new List<Vector3> { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward });

    var previousVertices = _vertices.ToArray();
    var previousTriangles = _triangles.ToArray();
    var previousNormals = _normals.ToArray();

    var generated = _calculator.GenerateHull(points, false, ref _vertices, ref _triangles, ref _normals, out var bailed);
    Assert.That(generated, Is.False, "Invalid geometry was accepted.");
    Assert.That(bailed, Is.True, "Invalid geometry should signal bailed=true.");
    Assert.That(_vertices, Is.EqualTo(previousVertices), "Previous hull vertices were overwritten on failure.");
    Assert.That(_triangles, Is.EqualTo(previousTriangles), "Previous hull triangles were overwritten on failure.");
    Assert.That(_normals, Is.EqualTo(previousNormals), "Previous hull normals were overwritten on failure.");
  }

  [Test]
  public void GenerateHull_Tetrahedron_Succeeds()
  {
    AssertValidHull(new List<Vector3> { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward });
  }

  [TestCase(0)]
  [TestCase(1)]
  [TestCase(2)]
  [TestCase(3)]
  public void GenerateHull_FewerThanFourPoints_RejectsAndPreservesPrevious(int count)
  {
    AssertRejectedPreservesPreviousHull(CreateCube().Take(count).ToList());
  }

  [Test]
  public void GenerateHull_CoincidentPoints_RejectsAndPreservesPrevious()
  {
    AssertRejectedPreservesPreviousHull(Enumerable.Repeat(Vector3.one, 32).ToList());
  }

  [Test]
  public void GenerateHull_DuplicatesLeavingThreeUniquePoints_Rejects()
  {
    AssertRejectedPreservesPreviousHull(new List<Vector3>
    {
      Vector3.zero, Vector3.right, Vector3.up,
      Vector3.zero, Vector3.right, Vector3.up
    });
  }

  [Test]
  public void GenerateHull_TinyPointCloudCollapsedBySanitization_Rejects()
  {
    AssertRejectedPreservesPreviousHull(new List<Vector3>
    {
      Vector3.zero,
      Vector3.right * 0.0001f,
      Vector3.up * 0.0001f,
      Vector3.forward * 0.0001f
    });
  }

  [Test]
  public void GenerateHull_CollinearPoints_Rejects()
  {
    AssertRejectedPreservesPreviousHull(Enumerable.Range(0, 100).Select(i => new Vector3(i, i, i)).ToList());
  }

  [Test]
  public void GenerateHull_FlatDeck_Rejects()
  {
    AssertRejectedPreservesPreviousHull(
      Enumerable.Range(0, 10000).Select(i => new Vector3(i % 100, 0, i / 100)).ToList());
  }

  [Test]
  public void GenerateHull_TiltedPlane_Rejects()
  {
    AssertRejectedPreservesPreviousHull(
      Enumerable.Range(0, 100).Select(i => new Vector3(i % 10, i / 10, i % 10 + i / 10)).ToList());
  }

  [TestCase(float.NaN)]
  [TestCase(float.PositiveInfinity)]
  [TestCase(float.NegativeInfinity)]
  public void GenerateHull_NonFiniteCoordinate_Rejects(float invalid)
  {
    var points = CreateCube();
    points.Add(new Vector3(invalid, 0, 0));
    AssertRejectedPreservesPreviousHull(points);
  }

  [TestCase(0.01f)]
  [TestCase(1f)]
  [TestCase(1000f)]
  public void GenerateHull_CubeAtScale_Succeeds(float scale)
  {
    AssertValidHull(CreateCube(scale));
  }

  [TestCase(0.01f)]
  [TestCase(1f)]
  [TestCase(1000f)]
  public void GenerateHull_TransformedCubeAtScale_Succeeds(float scale)
  {
    var rotated = CreateCube(scale).Select(p =>
      new Vector3(p.x * 0.6f - p.z * 0.8f, p.y, p.x * 0.8f + p.z * 0.6f) + new Vector3(17, 31, -47)).ToList();
    AssertValidHull(rotated);
  }

  [Test]
  public void GenerateHull_DuplicatedCube_Succeeds()
  {
    AssertValidHull(CreateCube().Concat(CreateCube()).ToList());
  }

  [Test]
  public void GenerateHull_DensePointCloudAndReversedOrder_Succeeds()
  {
    var random = new System.Random(1729);
    var cloud = Enumerable.Range(0, 500).Select(_ => new Vector3(
      (float)random.NextDouble() * 10,
      (float)random.NextDouble() * 10,
      (float)random.NextDouble() * 10)).ToList();

    AssertValidHull(cloud);
    AssertValidHull(cloud.AsEnumerable().Reverse().ToList());
  }

  [Test]
  public void GenerateHull_CurvedShell512Points_PreservesAllExteriorVertices()
  {
    var shell = Enumerable.Range(0, 512).Select(i =>
    {
      var y = 1.0 - 2.0 * (i + 0.5) / 512;
      var radius = Math.Sqrt(1.0 - y * y);
      var angle = i * Math.PI * (3.0 - Math.Sqrt(5.0));
      return new Vector3((float)(radius * Math.Cos(angle)), (float)y, (float)(radius * Math.Sin(angle))) * 10f;
    }).ToList();

    AssertValidHull(shell);
    Assert.That(_vertices.Count, Is.EqualTo(shell.Count), "Curved shell exterior vertices were dropped.");
  }

  [Test]
  public void GenerateHull_SplitVertexCube_ProducesUnitNormals()
  {
    AssertValidHull(CreateCube(), splitVertices: true);
  }

  [Test]
  public void GenerateHull_IterationLimit_PreservesPreviousHullAndRecovers()
  {
    var previousLimit = ConvexHullCalculator.maxLoopDepthMultiplier;
    try
    {
      ConvexHullCalculator.maxLoopDepthMultiplier = 0;
      AssertRejectedPreservesPreviousHull(CreateCube());
      AssertValidHull(new List<Vector3> { Vector3.zero, Vector3.right, Vector3.up, Vector3.forward });
    }
    finally
    {
      ConvexHullCalculator.maxLoopDepthMultiplier = previousLimit;
    }

    AssertValidHull(CreateCube());
  }

  private static List<Vector3> CreateFibonacciSphere(int pointCount, float radius = 10f)
  {
    return Enumerable.Range(0, pointCount).Select(i =>
    {
      var y = 1.0 - 2.0 * (i + 0.5) / pointCount;
      var r = Math.Sqrt(1.0 - y * y);
      var angle = i * Math.PI * (3.0 - Math.Sqrt(5.0));
      return new Vector3((float)(r * Math.Cos(angle)), (float)y, (float)(r * Math.Sin(angle))) * radius;
    }).ToList();
  }

  [Test]
  public void GenerateBoundedHull_WithinLimit_PreservesExactHull()
  {
    var cube = CreateCube(2f);
    var generated = _calculator.GenerateBoundedHull(
      cube,
      false,
      ConvexHullDataSerializer.MaxTrianglesPerCollider,
      ref _vertices,
      ref _triangles,
      ref _normals,
      out var bailed);

    Assert.That(generated, Is.True);
    Assert.That(bailed, Is.False);
    Assert.That(_triangles.Count / 3, Is.EqualTo(12));
  }

  [Test]
  public void GenerateBoundedHull_InvalidInput_ReturnsFalse()
  {
    var generated = _calculator.GenerateBoundedHull(
      CreateCube().Take(3).ToList(),
      false,
      ConvexHullDataSerializer.MaxTrianglesPerCollider,
      ref _vertices,
      ref _triangles,
      ref _normals,
      out var bailed);

    Assert.That(generated, Is.False);
    Assert.That(bailed, Is.True);
  }

  [TestCase(160, false)]
  [TestCase(160, true)]
  [TestCase(512, false)]
  public void GenerateBoundedHull_Exceeding255Triangles_SimplifiesWithinPhysXAndSerializerLimit(
    int pointCount,
    bool splitVerts)
  {
    var shell = CreateFibonacciSphere(pointCount, 12f);

    // Confirm unconstrained hull actually exceeds 255 triangles (reproduces the 280-triangle bug).
    var rawVerts = new List<Vector3>();
    var rawTris = new List<int>();
    var rawNormals = new List<Vector3>();
    Assert.That(_calculator.GenerateHull(shell, false, ref rawVerts, ref rawTris, ref rawNormals, out _), Is.True);
    Assert.That(rawTris.Count / 3, Is.GreaterThan(ConvexHullDataSerializer.MaxTrianglesPerCollider));

    var expectedMin = shell.Aggregate(shell[0], Vector3.Min);
    var expectedMax = shell.Aggregate(shell[0], Vector3.Max);

    var generated = _calculator.GenerateBoundedHull(
      shell,
      splitVerts,
      ConvexHullDataSerializer.MaxTrianglesPerCollider,
      ref _vertices,
      ref _triangles,
      ref _normals,
      out var bailed);

    Assert.That(generated, Is.True);
    Assert.That(bailed, Is.False);
    Assert.That(_triangles.Count % 3, Is.EqualTo(0));
    Assert.That(_triangles.Count / 3, Is.InRange(4, ConvexHullDataSerializer.MaxTrianglesPerCollider));
    Assert.That(_vertices.Count, Is.LessThanOrEqualTo(ConvexHullDataSerializer.MaxVerticesPerCollider));

    // Axis-aligned extremes must be preserved so vehicle bounds do not shrink.
    var actualMin = _vertices.Aggregate(_vertices[0], Vector3.Min);
    var actualMax = _vertices.Aggregate(_vertices[0], Vector3.Max);
    Assert.That(actualMin.x, Is.EqualTo(expectedMin.x).Within(0.01f));
    Assert.That(actualMax.x, Is.EqualTo(expectedMax.x).Within(0.01f));
    Assert.That(actualMin.y, Is.EqualTo(expectedMin.y).Within(0.01f));
    Assert.That(actualMax.y, Is.EqualTo(expectedMax.y).Within(0.01f));
    Assert.That(actualMin.z, Is.EqualTo(expectedMin.z).Within(0.01f));
    Assert.That(actualMax.z, Is.EqualTo(expectedMax.z).Within(0.01f));
  }

  [Test]
  public void GenerateBoundedHull_VerySmallLimit_FallsBackCleanlyWithinLimit()
  {
    var shell = CreateFibonacciSphere(80, 5f);
    var generated = _calculator.GenerateBoundedHull(
      shell,
      false,
      12,
      ref _vertices,
      ref _triangles,
      ref _normals,
      out var bailed);

    Assert.That(generated, Is.True);
    Assert.That(bailed, Is.False);
    Assert.That(_triangles.Count / 3, Is.InRange(4, 12));
  }

  [Test]
  public void SimplifyHullPoints_HandlesNullEmptyNoOpAndLimits()
  {
    var output = new List<Vector3> { Vector3.one };
    ConvexHullCalculator.SimplifyHullPoints(null, 10, output);
    Assert.That(output, Is.Empty);

    ConvexHullCalculator.SimplifyHullPoints(Array.Empty<Vector3>(), 10, output);
    Assert.That(output, Is.Empty);

    var cube = CreateCube();
    ConvexHullCalculator.SimplifyHullPoints(cube, 0, output);
    Assert.That(output, Has.Count.EqualTo(8));

    ConvexHullCalculator.SimplifyHullPoints(cube, 16, output);
    Assert.That(output, Has.Count.EqualTo(8));

    ConvexHullCalculator.SimplifyHullPoints(cube, 4, output);
    Assert.That(output, Has.Count.EqualTo(4));

    var medium = CreateFibonacciSphere(180);
    ConvexHullCalculator.SimplifyHullPoints(medium, 128, output);
    Assert.That(output, Has.Count.EqualTo(128));

    var large = CreateFibonacciSphere(420);
    ConvexHullCalculator.SimplifyHullPoints(large, 128, output);
    Assert.That(output, Has.Count.EqualTo(128));
  }

  [Test]
  public void GenerateBoundedHull_CoplanarExtremesUnderTinyLimit_FallsBackToAabbBox()
  {
    // Diamond in the XY plane (minX, maxX, minY, maxY all have z = 0) plus Z apexes.
    // Under maxTriangles = 4 (targetVertexCount = 4), the 4 locked extremes are coplanar,
    // exercising the retry break and guaranteed 8-corner AABB fallback (12 triangles).
    var points = new List<Vector3>
    {
      new(-10f, 0f, 0f),
      new(10f, 0f, 0f),
      new(0f, -10f, 0f),
      new(0f, 10f, 0f),
      new(0f, 0f, -5f),
      new(0f, 0f, 5f)
    };

    var generated = _calculator.GenerateBoundedHull(
      points,
      false,
      4,
      ref _vertices,
      ref _triangles,
      ref _normals,
      out var bailed);

    Assert.That(generated, Is.True);
    Assert.That(bailed, Is.False);
    Assert.That(_triangles.Count / 3, Is.EqualTo(12));
  }

  [Test]
  public void GenerateHull_IterationLimitWithPointDumpingEnabled_FormatsTruncatedDumpAndRecovers()
  {
    var prevLimit = ConvexHullCalculator.maxLoopDepthMultiplier;
    var prevDump = ConvexHullCalculator.hasPointDumpingEnabled;
    var prevMaxLog = ConvexHullCalculator.maxPointsToLog;
    try
    {
      ConvexHullCalculator.maxLoopDepthMultiplier = 0;
      ConvexHullCalculator.hasPointDumpingEnabled = true;
      ConvexHullCalculator.maxPointsToLog = 4;

      var generated = _calculator.GenerateHull(CreateCube(), false, ref _vertices, ref _triangles, ref _normals, out var bailed);
      Assert.That(generated, Is.False);
      Assert.That(bailed, Is.True);
    }
    finally
    {
      ConvexHullCalculator.maxLoopDepthMultiplier = prevLimit;
      ConvexHullCalculator.hasPointDumpingEnabled = prevDump;
      ConvexHullCalculator.maxPointsToLog = prevMaxLog;
    }
  }
}
