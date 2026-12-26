using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class ZoneManagerTests
{
  private UnityTestHarness _unity = null!;
  private VoxelTestHarnessSupport _support = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness().UseModule(new UnityRenderingHarnessModule());
    _support = new VoxelTestHarnessSupport("zonemanager");
  }

  [TearDown]
  public void TearDown()
  {
    _support?.Dispose();
    _unity?.Dispose();
  }

  private static void SetPrivateField<T>(ZoneManager manager, string fieldName, T value)
  {
    var field = typeof(ZoneManager).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!;
    field.SetValue(manager, value);
  }

  private static Dictionary<Vector3Int, ZoneInstance> GetActiveZones(ZoneManager manager)
  {
    var field = typeof(ZoneManager).GetField("_activeZones", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (Dictionary<Vector3Int, ZoneInstance>)field.GetValue(manager)!;
  }

  private static Dictionary<Vector3Int, ZoneData> GetActiveZoneData(ZoneManager manager)
  {
    var field = typeof(ZoneManager).GetField("_activeZoneData", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (Dictionary<Vector3Int, ZoneData>)field.GetValue(manager)!;
  }

  private static ZoneTerrainConfig CreateFastConfig(int seed = 100)
  {
    return new ZoneTerrainConfig
    {
      heightmapResolution = 3,
      terrainWorldSize = 2f,
      maxHeight = 2f,
      chunkSize = 2,
      worldSeed = seed,
      generateUnityTerrain = false,
      generateSurfaceMesh = false,
      generateVoxelChunks = false
    };
  }

  [Test]
  public void Start_WithBuildPositionOverrideAndRandomSeed_CreatesZonesAndAppliesMaterials()
  {
    var go = new GameObject("ZoneManager");
    go.SetActive(false);
    var manager = go.AddComponent<ZoneManager>();
    manager.terrainMaterial = new Material(Shader.Find("Standard")) { name = "TerrainMat" };
    manager.cubeMaterial = new Material(Shader.Find("Standard")) { name = "CubeMat" };
    manager.fillerMaterial = new Material(Shader.Find("Standard")) { name = "FillerMat" };
    manager.canRandomizeWorldSeed = true;
    SetPrivateField(manager, "terrainConfig", CreateFastConfig(seed: 123));
    SetPrivateField(manager, "activeRadius", 0);
    SetPrivateField(manager, "useBuildPositionOverride", true);
    SetPrivateField(manager, "buildPositionOverride", new Vector3(130f, 0f, -10f)); // zone (2, 0, -1)

    _support.NextRandomRangeInt = 55555;

    go.SetActive(true);
    _unity.StepFixedUpdate(); // exercises FixedUpdate() + Start()
    _unity.StepUpdate(); // completes CreateZone yield return null

    var activeZones = GetActiveZones(manager);
    var activeData = GetActiveZoneData(manager);
    var expectedCoord = new Vector3Int(2, 0, -1);

    Assert.That(activeZones.ContainsKey(expectedCoord), Is.True);
    var zone = activeZones[expectedCoord];
    Assert.That(zone.gameObject.name, Is.EqualTo("Zone_2_-1"));
    Assert.That(zone.transform.position, Is.EqualTo(ZoneUtil.GetZoneWorldOrigin(expectedCoord)));
    Assert.That(zone.terrainMaterial, Is.SameAs(manager.terrainMaterial));
    Assert.That(zone.cubeMaterial, Is.SameAs(manager.cubeMaterial));
    Assert.That(zone.fillerMaterial, Is.SameAs(manager.fillerMaterial));

    Assert.That(activeData[expectedCoord].TerrainConfig.worldSeed, Is.EqualTo(55555));
    Assert.That(activeData[expectedCoord].IsActive, Is.True);
    Assert.That(_support.RandomRangeCalls, Is.EqualTo(1));

    // Disable triggers OnDisable -> StopAllCoroutines
    go.SetActive(false);
    Assert.That(go.activeSelf, Is.False);
  }

  [Test]
  public void CreateAllZones_UsesCameraMain_SkipsExistingAndDestroysZonesOutsideRadius()
  {
    var camGo = new GameObject("MainCamera");
    camGo.transform.position = new Vector3(10f, 0f, 10f); // zone (0, 0, 0)
    _support.MainCamera = camGo.AddComponent<Camera>();

    var go = new GameObject("ZoneManager");
    go.SetActive(false);
    var manager = go.AddComponent<ZoneManager>();
    manager.canRandomizeWorldSeed = false;
    SetPrivateField(manager, "terrainConfig", CreateFastConfig(seed: 321));
    SetPrivateField(manager, "activeRadius", 0);
    SetPrivateField(manager, "useBuildPositionOverride", false);

    go.SetActive(true);
    _unity.StepUpdate();
    _unity.StepUpdate();

    var activeZones = GetActiveZones(manager);
    Assert.That(activeZones, Has.Count.EqualTo(1));
    var originalZone = activeZones[new Vector3Int(0, 0, 0)];
    Assert.That(GetActiveZoneData(manager)[new Vector3Int(0, 0, 0)].TerrainConfig.worldSeed, Is.EqualTo(321));
    Assert.That(_support.RandomRangeCalls, Is.EqualTo(0));

    // Calling again at same position reuses the existing zone without recreating
    var samePosRoutine = manager.CreateAllZones();
    while (samePosRoutine.MoveNext())
    {
      if (samePosRoutine.Current is System.Collections.IEnumerator sub1)
      {
        while (sub1.MoveNext()) { }
      }
    }
    Assert.That(activeZones[new Vector3Int(0, 0, 0)], Is.SameAs(originalZone));

    // Move camera far away -> old zone destroyed & removed from _activeZones, new zone created
    camGo.transform.position = new Vector3(640f, 0f, 0f); // zone (10, 0, 0)
    var moveRoutine = manager.CreateAllZones();
    while (moveRoutine.MoveNext())
    {
      if (moveRoutine.Current is System.Collections.IEnumerator sub2)
      {
        while (sub2.MoveNext()) { }
      }
    }

    Assert.That(originalZone == null, Is.True);
    Assert.That(activeZones.ContainsKey(new Vector3Int(0, 0, 0)), Is.False);
    Assert.That(activeZones.ContainsKey(new Vector3Int(10, 0, 0)), Is.True);
    Assert.That(activeZones, Has.Count.EqualTo(1));
  }
}
