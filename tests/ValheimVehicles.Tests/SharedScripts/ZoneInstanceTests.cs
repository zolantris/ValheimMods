using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class ZoneInstanceTests
{
  private UnityTestHarness _unity = null!;
  private VoxelTestHarnessSupport _support = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness().UseModule(new UnityRenderingHarnessModule());
    _support = new VoxelTestHarnessSupport("zoneinstance");
  }

  [TearDown]
  public void TearDown()
  {
    _support?.Dispose();
    _unity?.Dispose();
  }

  private static List<GameObject> GetChunkGOs(ZoneInstance instance)
  {
    var field = typeof(ZoneInstance).GetField("_chunkGOs", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (List<GameObject>)field.GetValue(instance)!;
  }

  private static GameObject? GetSurfaceGO(ZoneInstance instance)
  {
    var field = typeof(ZoneInstance).GetField("_surfaceGO", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (GameObject?)field.GetValue(instance);
  }

  [Test]
  public void Init_ClonesConfigAppliesMaterialsBuildsSurfaceAndThrottledChunks()
  {
    var go = new GameObject("Zone_0_0");
    go.transform.position = new Vector3(0f, 0f, 0f);
    var instance = go.AddComponent<ZoneInstance>();

    var terrainMat = new Material(Shader.Find("Standard")) { name = "TerrainMat" };
    var cubeMat = new Material(Shader.Find("Standard")) { name = "CubeMat" };
    var fillerMat = new Material(Shader.Find("Standard")) { name = "FillerMat" };
    instance.terrainMaterial = terrainMat;
    instance.cubeMaterial = cubeMat;
    instance.fillerMaterial = fillerMat;

    var sourceConfig = new ZoneTerrainConfig
    {
      heightmapResolution = 3,
      terrainWorldSize = 4f,
      maxHeight = 2f,
      chunkSize = 1, // 4x4 = 16 chunks (> maxInitPerFrame=10)
      worldSeed = 777,
      generateUnityTerrain = true,
      generateSurfaceMesh = true,
      generateVoxelChunks = true
    };
    var data = new ZoneData
    {
      Coord = Vector3Int.zero,
      TerrainConfig = sourceConfig
    };

    instance.Init(data);

    // Mutating caller's config must not alter the cloned config stored on ZoneData
    sourceConfig.worldSeed = 99999;
    Assert.That(data.ZoneGO, Is.SameAs(go));
    Assert.That(data.TerrainConfig, Is.Not.SameAs(sourceConfig));
    Assert.That(data.TerrainConfig.worldSeed, Is.EqualTo(777));

    var ctrl = go.GetComponent<ZoneTerrainInstanceController>();
    Assert.That(ctrl, Is.Not.Null);
    Assert.That(ctrl.terrainMaterial, Is.SameAs(terrainMat));
    Assert.That(ctrl.cubeMaterial, Is.SameAs(cubeMat));
    Assert.That(ctrl.fillerMaterial, Is.SameAs(fillerMat));

    // Calling BuildZone while already running must be a no-op
    instance.BuildZone();

    // Advance enough frames to complete nested RebuildEverythingRoutine, SurfaceMesh,
    // and both maxInitPerFrame and nextFramePause (>10s) yields inside GenerateChunksRoutine.
    _unity.StepUpdate(1f);
    _unity.StepUpdate(1f);
    _unity.StepUpdate(11f);
    _unity.StepUpdate(1f);
    _unity.StepUpdate(1f);

    var surfaceGO = GetSurfaceGO(instance);
    Assert.That(surfaceGO, Is.Not.Null);
    Assert.That(surfaceGO!.name, Is.EqualTo("SurfaceMesh"));
    var surfaceGen = surfaceGO.GetComponent<TerrainSurfaceMeshGenerator>();
    Assert.That(surfaceGen.resolution, Is.EqualTo(3));
    Assert.That(surfaceGen.size, Is.EqualTo(4f));
    Assert.That(surfaceGen.maxHeight, Is.EqualTo(2f));
    Assert.That(surfaceGen.material, Is.SameAs(terrainMat));

    var chunks = GetChunkGOs(instance);
    Assert.That(chunks, Has.Count.EqualTo(16));
    Assert.That(chunks[0].name, Is.EqualTo("Chunk_0_0"));
    Assert.That(chunks[0].GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(cubeMat));
    Assert.That(chunks[0].GetComponent<MeshFilter>().mesh, Is.Not.Null);

    // Rebuild again to verify previous chunk GameObjects are destroyed and replaced
    var oldFirstChunk = chunks[0];
    instance.BuildZone();
    _unity.StepUpdate(1f);
    _unity.StepUpdate(1f);
    _unity.StepUpdate(1f);
    _unity.StepUpdate(1f);
    _unity.StepUpdate(1f);

    Assert.That(oldFirstChunk == null, Is.True);
    Assert.That(GetChunkGOs(instance), Has.Count.EqualTo(16));
    Assert.That(GetChunkGOs(instance)[0], Is.Not.SameAs(oldFirstChunk));
  }

  [Test]
  public void Init_WhenSurfaceAndChunksDisabled_CreatesNeitherChild()
  {
    var go = new GameObject("Zone_Empty");
    var instance = go.AddComponent<ZoneInstance>();
    var data = new ZoneData
    {
      Coord = new Vector3Int(1, 0, -1),
      TerrainConfig = new ZoneTerrainConfig
      {
        generateUnityTerrain = false,
        generateSurfaceMesh = false,
        generateVoxelChunks = false
      }
    };

    instance.Init(data);
    _unity.StepUpdate();
    _unity.StepUpdate();

    Assert.That(GetSurfaceGO(instance), Is.Null);
    Assert.That(GetChunkGOs(instance), Is.Empty);
    Assert.That(go.transform.childCount, Is.EqualTo(0));
  }
}
