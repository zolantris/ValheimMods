using System.Reflection;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class ZoneTerrainInstanceControllerTests
{
  private UnityTestHarness _unity = null!;
  private VoxelTestHarnessSupport _support = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness().UseModule(new UnityRenderingHarnessModule());
    _support = new VoxelTestHarnessSupport("zoneterrain");
  }

  [TearDown]
  public void TearDown()
  {
    _support?.Dispose();
    _unity?.Dispose();
  }

  private static ZoneData CreateZoneData(int resolution = 4, bool generateUnityTerrain = true)
  {
    return new ZoneData
    {
      Coord = new Vector3Int(1, 0, 2),
      TerrainConfig = new ZoneTerrainConfig
      {
        heightmapResolution = resolution,
        terrainWorldSize = 8f,
        maxHeight = 20f,
        chunkSize = 4,
        worldSeed = 42,
        generateUnityTerrain = generateUnityTerrain,
        generateVoxelChunks = false,
        generateSurfaceMesh = false,
        canRegenerateOnChange = false
      }
    };
  }

  private static GameObject? GetTerrainGO(ZoneTerrainInstanceController ctrl)
  {
    var field = typeof(ZoneTerrainInstanceController).GetField("_terrainGO", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (GameObject?)field.GetValue(ctrl);
  }

  [Test]
  public void Init_AppliesClonedConfigAndGeneratesTerrainWithDebugTexture()
  {
    var go = new GameObject("ZoneHost");
    go.transform.position = new Vector3(64f, 0f, 128f);
    var zoneData = CreateZoneData(resolution: 5, generateUnityTerrain: true);

    var ctrl = ZoneTerrainInstanceController.Init(go, zoneData);
    ctrl.terrainMaterial = new Material(Shader.Find("Standard")) { name = "TerrainMat" };
    ctrl.cubeMaterial = new Material(Shader.Find("Standard")) { name = "CubeMat" };
    ctrl.fillerMaterial = new Material(Shader.Find("Standard")) { name = "FillerMat" };

    Assert.That(ctrl.heightmapResolution, Is.EqualTo(5));
    Assert.That(ctrl.terrainWorldSize, Is.EqualTo(8f));
    Assert.That(ctrl.maxHeight, Is.EqualTo(20f));
    Assert.That(ctrl.chunkSize, Is.EqualTo(4));
    Assert.That(ctrl.worldSeed, Is.EqualTo(42));
    Assert.That(ctrl.HasConfigChanged(), Is.True);

    ctrl.ForceRebuild();
    // Duplicate call while running is ignored
    ctrl.RebuildEverything();

    _unity.StepUpdate();
    _unity.StepUpdate();

    Assert.That(_support.CreateTerrainGameObjectCalls, Is.EqualTo(1));
    var terrainGO = GetTerrainGO(ctrl);
    Assert.That(terrainGO, Is.Not.Null);
    Assert.That(terrainGO!.name, Is.EqualTo("Terrain"));
    Assert.That(terrainGO.transform.position, Is.EqualTo(go.transform.position));

    var terrain = terrainGO.GetComponent<Terrain>();
    Assert.That(terrain.terrainData, Is.Not.Null);
    var tdState = _support.GetOrCreateTerrainData(terrain.terrainData);
    Assert.That(tdState.HeightmapResolution, Is.EqualTo(5));
    Assert.That(tdState.Size, Is.EqualTo(new Vector3(8f, 20f, 8f)));
    Assert.That(tdState.Heights, Is.Not.Null);
    Assert.That(tdState.Heights!.GetLength(0), Is.EqualTo(5));
    Assert.That(tdState.Heights.GetLength(1), Is.EqualTo(5));
    Assert.That(tdState.Layers, Has.Length.EqualTo(1));

    var layerState = _support.GetOrCreateTerrainLayer(tdState.Layers![0]);
    Assert.That(layerState.TileSize, Is.EqualTo(new Vector2(8f, 8f)));
    Assert.That(layerState.TileOffset, Is.EqualTo(Vector2.zero));
    Assert.That(layerState.DiffuseTexture, Is.Not.Null);

    var texState = _support.GetOrCreateTexture(layerState.DiffuseTexture!);
    Assert.That(texState.Width, Is.EqualTo(5));
    Assert.That(texState.Height, Is.EqualTo(5));
    Assert.That(texState.PixelWrites, Is.EqualTo(25));
    Assert.That(texState.Applied, Is.True);

    // Hash matches right after build; changing a field triggers HasConfigChanged and FixedUpdate rebuild
    Assert.That(ctrl.HasConfigChanged(), Is.False);
    ctrl.worldSeed = 999;
    Assert.That(ctrl.HasConfigChanged(), Is.True);

    // canRegenerateOnChange=false does not trigger rebuild
    _unity.StepFixedUpdate();
    Assert.That(_support.CreateTerrainGameObjectCalls, Is.EqualTo(1));

    // canRegenerateOnChange=true destroys old terrain GO and rebuilds
    ctrl.canRegenerateOnChange = true;
    _unity.StepFixedUpdate();
    _unity.StepUpdate();
    Assert.That(terrainGO == null, Is.True);
    Assert.That(_support.CreateTerrainGameObjectCalls, Is.EqualTo(2));

    // Disable triggers OnDisable -> StopAllCoroutines
    go.SetActive(false);
    Assert.That(go.activeSelf, Is.False);
  }

  [Test]
  public void GenerateTerrain_ReusesExistingTerrainComponentAndExitsCleanlyWhenFactoryReturnsNoTerrain()
  {
    // Case 1: existing Terrain already attached on host GameObject
    var host = new GameObject("HostWithTerrain");
    var existingTerrain = host.AddComponent<Terrain>();
    var existingData = new TerrainData { heightmapResolution = 3, size = new Vector3(8f, 20f, 8f) };
    existingTerrain.terrainData = existingData;

    var ctrl = ZoneTerrainInstanceController.Init(host, CreateZoneData(resolution: 3, generateUnityTerrain: true));
    ctrl.RebuildEverything();
    _unity.StepUpdate();

    Assert.That(_support.CreateTerrainGameObjectCalls, Is.EqualTo(0));
    Assert.That(host.name, Is.EqualTo("Terrain"));
    Assert.That(GetTerrainGO(ctrl), Is.SameAs(host));
    Assert.That(_support.GetOrCreateTerrainData(existingData).Layers, Has.Length.EqualTo(1));

    // Case 2: CreateTerrainGameObject returns a GameObject lacking a Terrain component
    _support.CreateTerrainWithoutComponent = true;
    var host2 = new GameObject("HostMissingTerrain");
    var ctrl2 = ZoneTerrainInstanceController.Init(host2, CreateZoneData(resolution: 3, generateUnityTerrain: true));
    ctrl2.RebuildEverything();
    _unity.StepUpdate();

    Assert.That(_support.CreateTerrainGameObjectCalls, Is.EqualTo(1));
    Assert.That(GetTerrainGO(ctrl2), Is.Null);
  }

  [Test]
  public void RebuildEverythingRoutine_WhenRuntimeInjected_AttachesReaderOnlyWhenTerrainExists()
  {
    // Without child Terrain: no TerrainRuntimeVoxelIntegrator attached
    var emptyHost = new GameObject("EmptyRuntime");
    var ctrlEmpty = ZoneTerrainInstanceController.Init(emptyHost, CreateZoneData(resolution: 3));
    ctrlEmpty.isRuntimeInjected = true;
    var r1 = ctrlEmpty.RebuildEverythingRoutine();
    while (r1.MoveNext()) { }
    Assert.That(emptyHost.GetComponent<TerrainRuntimeVoxelIntegrator>(), Is.Null);

    // With child Terrain: attaches TerrainRuntimeVoxelIntegrator and runs Initialize
    var host = new GameObject("RuntimeHost");
    var child = new GameObject("ChildTerrain");
    child.transform.SetParent(host.transform);
    var terrain = child.AddComponent<Terrain>();
    terrain.terrainData = new TerrainData
    {
      heightmapResolution = 3,
      size = new Vector3(8f, 20f, 8f)
    };
    terrain.terrainData.SetHeights(0, 0, new float[3, 3]);

    var ctrl = ZoneTerrainInstanceController.Init(host, CreateZoneData(resolution: 3));
    ctrl.isRuntimeInjected = true;
    var r2 = ctrl.RebuildEverythingRoutine();
    while (r2.MoveNext()) { }

    Assert.That(host.GetComponent<TerrainRuntimeVoxelIntegrator>(), Is.Not.Null);
    Assert.That(child.transform.childCount, Is.EqualTo(4)); // 8/4 x 8/4 = 2x2 RuntimeChunks
  }
}
