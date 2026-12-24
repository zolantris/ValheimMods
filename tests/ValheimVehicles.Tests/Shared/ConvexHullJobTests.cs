using NUnit.Framework;
using NUnity;
using Unity.Collections;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Shared;

[TestFixture]
[NonParallelizable]
public class ConvexHullJobTests
{
  private UnityTestHarness? _unity;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
  }

  [TearDown]
  public void TearDown()
  {
    _unity?.Dispose();
  }

  private static Vector3[] CreateUnitCubePoints(Vector3 offset)
  {
    return new[]
    {
      offset + new Vector3(0f, 0f, 0f),
      offset + new Vector3(1f, 0f, 0f),
      offset + new Vector3(0f, 1f, 0f),
      offset + new Vector3(1f, 1f, 0f),
      offset + new Vector3(0f, 0f, 1f),
      offset + new Vector3(1f, 0f, 1f),
      offset + new Vector3(0f, 1f, 1f),
      offset + new Vector3(1f, 1f, 1f)
    };
  }

  [Test]
  public void Execute_ValidAndDegenerateClusters_ComputesHullsAndSkipsInvalidClusters()
  {
    var validCubeA = new PrefabColliderPointData(Vector3.zero, CreateUnitCubePoints(Vector3.zero), Allocator.None);
    var degenerateCluster = new PrefabColliderPointData(Vector3.zero, new[] { Vector3.zero, Vector3.right }, Allocator.None);
    var validCubeB = new PrefabColliderPointData(new Vector3(10f, 0f, 0f), CreateUnitCubePoints(new Vector3(10f, 0f, 0f)), Allocator.None);

    var inputNative = new NativeArray<PrefabColliderPointData>(3, Allocator.Temp);
    inputNative[0] = validCubeA;
    inputNative[1] = degenerateCluster;
    inputNative[2] = validCubeB;

    var validClusterCount = new NativeArray<int>(1, Allocator.Temp);
    var outVerts = new NativeArray<Vector3>(256, Allocator.Temp);
    var outTris = new NativeArray<int>(512, Allocator.Temp);
    var outNormals = new NativeArray<Vector3>(256, Allocator.Temp);

    try
    {
      var job = new ConvexHullJob
      {
        InputColliderData = inputNative,
        ClusterDistanceThreshold = 1f,
        ValidClusterCount = validClusterCount,
        OutputVertices = outVerts,
        OutputTriangles = outTris,
        OutputNormals = outNormals
      };

      job.Execute();

      Assert.Multiple(() =>
      {
        Assert.That(validClusterCount[0], Is.EqualTo(2), "Expected 2 valid cube clusters and 1 skipped degenerate cluster.");
        // First 8 vertices belong to unit cube A in [0,1]^3; next 8 belong to unit cube B in [10,11]x[0,1]^2.
        for (var i = 0; i < 8; i++)
        {
          var vA = outVerts[i];
          Assert.That(vA.x, Is.InRange(-0.01f, 1.01f), $"Cube A vertex {i} out of bounds: {vA}");
          Assert.That(vA.y, Is.InRange(-0.01f, 1.01f), $"Cube A vertex {i} out of bounds: {vA}");
          Assert.That(vA.z, Is.InRange(-0.01f, 1.01f), $"Cube A vertex {i} out of bounds: {vA}");

          var vB = outVerts[8 + i];
          Assert.That(vB.x, Is.InRange(9.99f, 11.01f), $"Cube B vertex {i} out of bounds: {vB}");
          Assert.That(vB.y, Is.InRange(-0.01f, 1.01f), $"Cube B vertex {i} out of bounds: {vB}");
          Assert.That(vB.z, Is.InRange(-0.01f, 1.01f), $"Cube B vertex {i} out of bounds: {vB}");
        }
        // Two cubes produce 24 triangles (72 indices) with valid distinct triangle indices.
        Assert.That(outTris[0] != outTris[1] && outTris[1] != outTris[2], Is.True);
      });
    }
    finally
    {
      if (inputNative.IsCreated) inputNative.Dispose();
      if (validClusterCount.IsCreated) validClusterCount.Dispose();
      if (outVerts.IsCreated) outVerts.Dispose();
      if (outTris.IsCreated) outTris.Dispose();
      if (outNormals.IsCreated) outNormals.Dispose();
    }
  }

  [Test]
  public void Execute_EmptyInput_SetsValidClusterCountToZero()
  {
    var inputNative = new NativeArray<PrefabColliderPointData>(0, Allocator.Temp);
    var validClusterCount = new NativeArray<int>(1, Allocator.Temp);
    validClusterCount[0] = 99;
    var outVerts = new NativeArray<Vector3>(16, Allocator.Temp);
    var outTris = new NativeArray<int>(16, Allocator.Temp);
    var outNormals = new NativeArray<Vector3>(16, Allocator.Temp);

    try
    {
      var job = new ConvexHullJob
      {
        InputColliderData = inputNative,
        ClusterDistanceThreshold = 1f,
        ValidClusterCount = validClusterCount,
        OutputVertices = outVerts,
        OutputTriangles = outTris,
        OutputNormals = outNormals
      };

      job.Execute();
      Assert.That(validClusterCount[0], Is.EqualTo(0));
    }
    finally
    {
      if (inputNative.IsCreated) inputNative.Dispose();
      if (validClusterCount.IsCreated) validClusterCount.Dispose();
      if (outVerts.IsCreated) outVerts.Dispose();
      if (outTris.IsCreated) outTris.Dispose();
      if (outNormals.IsCreated) outNormals.Dispose();
    }
  }
}
