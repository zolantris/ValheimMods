using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils;

namespace VehicleRails.Tests;

[TestFixture]
[NonParallelizable]
public class RailVisualPolePoolTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private RailNetworkController _controller = null!;
  private RailVisualPolePool _pool = null!;
  private GameObject _poolGo = null!;
  private string _cfgPath = string.Empty;
  private Dictionary<string, ConfigEntryBase?> _prevConfigSnapshot = null!;
  private HashSet<string> _boundKeys = null!;
  private List<string> _prevBoundKeys = null!;

  private static bool _fakeRaycastHit;
  private static bool _fakeHasZoneGround;
  private static float _fakeZoneGroundY;
  private static float _fakeWorldGenY;
  private static int _aimTurretCalls;
  private static int _setBeamsEnabledCalls;
  private static int _setBeamsDisabledCalls;
  private static int _updateStaticCalls;
  private static int _updateVehicleExpandedCalls;
  private static int _updateOceanShaftCalls;
  private static int _clearOceanShaftCalls;
  private static bool _lastStaticHighDetail;
  private static bool _fakeThrusterAnchorsResult;

  private static readonly FieldInfo? ControllerInstanceField =
    typeof(RailNetworkController).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly FieldInfo? PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZoneSystemInstanceField =
    typeof(ZoneSystem).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZoneSystem).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? WorldGenInstanceField =
    typeof(WorldGenerator).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(WorldGenerator).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

  private object? _prevPlayer;
  private object? _prevZoneSystem;
  private object? _prevWorldGen;
  private GameObject? _prevPylonTowerPrefab;

  private static bool GetMaskPrefix(ref int __result) { __result = 1; return false; }
  private static readonly FieldInfo? RaycastHitPointField =
    typeof(RaycastHit).GetField("m_Point", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
  private static readonly FieldInfo? RaycastHitNormalField =
    typeof(RaycastHit).GetField("m_Normal", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

  private static bool RaycastPrefix(Vector3 __0, Vector3 __1, out RaycastHit hitInfo, ref bool __result)
  {
    object boxed = default(RaycastHit);
    if (_fakeRaycastHit)
    {
      RaycastHitPointField?.SetValue(boxed, __0 + __1 * 1f);
      RaycastHitNormalField?.SetValue(boxed, -__1.normalized);
    }
    hitInfo = (RaycastHit)boxed;
    __result = _fakeRaycastHit;
    return false;
  }
  private static bool CloneWithParentPrefix(UnityEngine.Object __0, Transform __1, ref UnityEngine.Object __result)
  {
    if (__0 is GameObject src)
    {
      var clone = new GameObject(src.name);
      clone.SetActive(src.activeSelf);
      clone.transform.SetParent(__1, false);
      if (src.GetComponent<ZNetView>() != null) clone.AddComponent<ZNetView>();
      if (src.GetComponent<Piece>() != null) clone.AddComponent<Piece>();
      if (src.GetComponent<WearNTear>() != null) clone.AddComponent<WearNTear>();
      __result = clone;
      return false;
    }
    return true;
  }
  private static bool GetGroundHeightPrefix(out float height, ref bool __result)
  {
    height = _fakeZoneGroundY;
    __result = _fakeHasZoneGround;
    return false;
  }
  private static bool GetWorldGenHeightPrefix(ref float __result) { __result = _fakeWorldGenY; return false; }
  private static bool CreatePrimitivePrefix(ref GameObject __result)
  {
    __result = new GameObject("PrimitiveCube");
    return false;
  }
  private static bool Skip() => false;
  private static bool AimTurretPrefix() { _aimTurretCalls++; return false; }
  private static bool GetEntryAnchorsPrefix(out Vector3 leftEntry, out Vector3 rightEntry)
  {
    leftEntry = new Vector3(-0.5f, 3.8f, 0f);
    rightEntry = new Vector3(0.5f, 3.8f, 0f);
    return false;
  }
  private static bool SetBeamsEnabledPrefix(bool __0)
  {
    if (__0) _setBeamsEnabledCalls++;
    else _setBeamsDisabledCalls++;
    return false;
  }
  private static bool UpdateStaticBeamsPrefix(bool __6)
  {
    _updateStaticCalls++;
    _lastStaticHighDetail = __6;
    return false;
  }
  private static bool UpdateVehicleExpandedBeamsPrefix()
  {
    _updateVehicleExpandedCalls++;
    return false;
  }
  private static bool UpdateOceanShaftExtensionsPrefix()
  {
    _updateOceanShaftCalls++;
    return false;
  }
  private static bool ClearOceanShaftExtensionsPrefix()
  {
    _clearOceanShaftCalls++;
    return false;
  }
  private static bool TryGetThrusterAnchorsPrefix(
    out Vector3 leftRear,
    out Vector3 leftFront,
    out Vector3 rightRear,
    out Vector3 rightFront,
    ref bool __result)
  {
    leftRear = new Vector3(-1f, 3f, -2f);
    leftFront = new Vector3(-1f, 3f, 2f);
    rightRear = new Vector3(1f, 3f, -2f);
    rightFront = new Vector3(1f, 3f, 2f);
    __result = _fakeThrusterAnchorsResult;
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.railvisualpolepool.{Guid.NewGuid():N}");

    _prevPlayer = PlayerLocalField?.GetValue(null);
    _prevZoneSystem = ZoneSystemInstanceField?.GetValue(null);
    _prevWorldGen = WorldGenInstanceField?.GetValue(null);
    _prevPylonTowerPrefab = LoadValheimVehicleAssets.PylonTower;
    LoadValheimVehicleAssets.PylonTower = null;
    VehicleStationComponent.ActiveById.Clear();
    RailVehicleChassisController.ActiveInstances.Clear();

    _harness.Registry.TimeSeconds = 1f;
    _fakeRaycastHit = false;
    _fakeHasZoneGround = false;
    _fakeZoneGroundY = 0f;
    _fakeWorldGenY = 0f;
    _aimTurretCalls = 0;
    _setBeamsEnabledCalls = 0;
    _setBeamsDisabledCalls = 0;
    _updateStaticCalls = 0;
    _updateVehicleExpandedCalls = 0;
    _updateOceanShaftCalls = 0;
    _clearOceanShaftCalls = 0;
    _lastStaticHighDetail = false;
    _fakeThrusterAnchorsResult = true;

    _prevConfigSnapshot = new Dictionary<string, ConfigEntryBase?>();
    foreach (var field in typeof(RailConfig).GetFields(BindingFlags.Static | BindingFlags.Public))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
        _prevConfigSnapshot[field.Name] = (ConfigEntryBase?)field.GetValue(null);
    }

    _cfgPath = Path.Combine(Path.GetTempPath(), $"vr_pool_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_cfgPath, false) { SaveOnConfigSet = false };
    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    _boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    _prevBoundKeys = new List<string>(_boundKeys);
    _boundKeys.Clear();
    new RailConfig().OnBindConfig(cfg);

    _harmony.Patch(
      AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(GetMaskPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.Raycast),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(RaycastPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.GetGroundHeight), new[] { typeof(Vector3), typeof(float).MakeByRefType() }),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(GetGroundHeightPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(WorldGenerator), nameof(WorldGenerator.GetHeight), new[] { typeof(float), typeof(float) }),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(GetWorldGenHeightPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(CreatePrimitivePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent",
        new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(CloneWithParentPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), "Awake"),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(Skip)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), nameof(RailPylonTowerController.AimTurret)),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(AimTurretPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), nameof(RailPylonTowerController.GetEntryAnchors)),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(GetEntryAnchorsPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), nameof(RailPylonTowerController.SetBeamsEnabled)),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(SetBeamsEnabledPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), nameof(RailPylonTowerController.UpdateStaticBeams)),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(UpdateStaticBeamsPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), nameof(RailPylonTowerController.UpdateVehicleExpandedBeams)),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(UpdateVehicleExpandedBeamsPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), nameof(RailPylonTowerController.UpdateOceanShaftExtensions)),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(UpdateOceanShaftExtensionsPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailPylonTowerController), nameof(RailPylonTowerController.ClearOceanShaftExtensions)),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(ClearOceanShaftExtensionsPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailVehicleChassisController), nameof(RailVehicleChassisController.TryGetThrusterBeamAnchors)),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(TryGetThrusterAnchorsPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailVehicleChassisController), "Awake"),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(Skip)));
    _harmony.Patch(
      AccessTools.Method(typeof(RailCarMovementDriver), "Awake"),
      prefix: new HarmonyMethod(typeof(RailVisualPolePoolTests), nameof(Skip)));

    ControllerInstanceField?.SetValue(null, null);
    var ctrlGo = new GameObject("RailNetCtrl");
    _controller = ctrlGo.AddComponent<RailNetworkController>();

    _poolGo = new GameObject("RailVisualPolePoolHost");
    _pool = _poolGo.AddComponent<RailVisualPolePool>();
  }

  [TearDown]
  public void TearDown()
  {
    VehicleStationComponent.ActiveById.Clear();
    RailVehicleChassisController.ActiveInstances.Clear();
    LoadValheimVehicleAssets.PylonTower = _prevPylonTowerPrefab;
    PlayerLocalField?.SetValue(null, _prevPlayer);
    ZoneSystemInstanceField?.SetValue(null, _prevZoneSystem);
    WorldGenInstanceField?.SetValue(null, _prevWorldGen);
    ControllerInstanceField?.SetValue(null, null);

    _boundKeys.Clear();
    foreach (var k in _prevBoundKeys) _boundKeys.Add(k);
    foreach (var kvp in _prevConfigSnapshot)
      typeof(RailConfig).GetField(kvp.Key, BindingFlags.Static | BindingFlags.Public)?.SetValue(null, kvp.Value);
    if (!string.IsNullOrEmpty(_cfgPath) && File.Exists(_cfgPath)) File.Delete(_cfgPath);

    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  private void InvokeUpdate() =>
    typeof(RailVisualPolePool).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_pool, null);

  private void InvokeLateUpdate() =>
    typeof(RailVisualPolePool).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_pool, null);

  private void SeedLineWithStations(out VehicleStationComponent stationA, out VehicleStationComponent stationB)
  {
    _controller.Server_RegisterStation(new VehicleStationData(
      "stA", "Alpha", new Vector3(0f, 0f, 0f), 0f, "", "default", Vector3.zero, 0f), out _);
    _controller.Server_RegisterStation(new VehicleStationData(
      "stB", "Beta", new Vector3(90f, 0f, 0f), 0f, "", "default", Vector3.zero, 0f), out _);
    _controller.Simulation.Graph.AddOrUpdateLine(
      "line_1",
      "stA",
      "stB",
      new List<Vector3> { new(20f, 0f, 0f), new(50f, 0f, 0f) },
      out _,
      out _,
      "#00FFAA");

    stationA = CreateStationWithPylon("stA", Vector3.zero);
    stationB = CreateStationWithPylon("stB", new Vector3(90f, 0f, 0f));
    VehicleStationComponent.ActiveById["stA"] = stationA;
    VehicleStationComponent.ActiveById["stB"] = stationB;
  }

  private VehicleStationComponent CreateStationWithPylon(string stationId, Vector3 position)
  {
    var stGo = new GameObject($"Station_{stationId}");
    stGo.transform.position = position;
    var st = stGo.AddComponent<VehicleStationComponent>();
    var pylonGo = new GameObject("pylon_tower");
    pylonGo.transform.SetParent(stGo.transform, false);
    var pylonCtrl = pylonGo.AddComponent<RailPylonTowerController>();
    typeof(VehicleStationComponent).GetField("_pylonForwarder", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(st, pylonCtrl);
    return st;
  }

  private Player PlaceLocalPlayer(Vector3 position)
  {
    var pGo = new GameObject("LocalPlayer");
    pGo.transform.position = position;
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(pGo, player);
    PlayerLocalField?.SetValue(null, player);
    return player;
  }

  private RailVehicleChassisController CreateVehicleOnSpan(string carId, Vector3 position, RailCarStatus status)
  {
    var vGo = new GameObject($"Veh_{carId}");
    vGo.transform.position = position;
    var chassis = vGo.AddComponent<RailVehicleChassisController>();
    var driver = vGo.AddComponent<RailCarMovementDriver>();
    driver.InitializeCarId(carId);
    _controller.Server_RegisterCar(new RailCarState
    {
      CarId = carId,
      Name = carId,
      CurrentStationId = "stA",
      Status = status
    });
    if (!RailVehicleChassisController.ActiveInstances.Contains(chassis))
      RailVehicleChassisController.ActiveInstances.Add(chassis);
    return chassis;
  }

  [Test]
  public void RailTempPoleHover_ReturnsExpectedTextNameAndOffset()
  {
    var go = new GameObject("HoverHost");
    var hover = go.AddComponent<RailTempPoleHover>();
    hover.LineId = "line_alpha";

    Assert.Multiple(() =>
    {
      Assert.That(hover.GetHoverText(), Is.EqualTo("Rail Pylon Tower\nRoute: line_alpha"));
      Assert.That(hover.GetHoverName(), Is.EqualTo("Rail Pylon Tower"));
      Assert.That(hover.GetHoverOffset(), Is.EqualTo(0f));
    });
  }

  [Test]
  public void Update_ThrottlesRefresh_HandlesNullController_AndDeactivatesUnusedPoles()
  {
    SeedLineWithStations(out _, out _);
    PlaceLocalPlayer(new Vector3(20f, 0f, 0f));
    RailConfig.VisualPoleRenderRadius.Value = 200f;

    // ZoneSystem provides ground height on first refresh
    ZoneSystemInstanceField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZoneSystem)));
    _fakeHasZoneGround = true;
    _fakeZoneGroundY = -3f;

    InvokeUpdate();
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(2));
    Assert.That(_aimTurretCalls, Is.GreaterThanOrEqualTo(4)); // 2 poles + 2 station forwarders
    Assert.That(_updateOceanShaftCalls, Is.EqualTo(2));

    // Throttled before RefreshInterval elapses
    var prevAimCalls = _aimTurretCalls;
    _harness.Registry.TimeSeconds += 0.1f;
    InvokeUpdate();
    Assert.That(_aimTurretCalls, Is.EqualTo(prevAimCalls));

    // Next refresh with wall-mount raycast hit clears ocean shaft extensions
    _harness.Registry.TimeSeconds += 1f;
    _fakeRaycastHit = true;
    InvokeUpdate();
    Assert.That(_clearOceanShaftCalls, Is.GreaterThanOrEqualTo(2));

    // Next refresh without raycast hit or ZoneSystem falls back to WorldGenerator height
    _harness.Registry.TimeSeconds += 1f;
    _fakeRaycastHit = false;
    ZoneSystemInstanceField?.SetValue(null, null);
    WorldGenInstanceField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(WorldGenerator)));
    _fakeWorldGenY = 1.5f;
    var prevOceanCalls = _updateOceanShaftCalls;
    InvokeUpdate();
    Assert.That(_updateOceanShaftCalls, Is.GreaterThan(prevOceanCalls));

    // Next refresh with player far away deactivates pooled pylons
    _harness.Registry.TimeSeconds += 1f;
    PlaceLocalPlayer(new Vector3(5000f, 0f, 0f));
    InvokeUpdate();
    Assert.Multiple(() =>
    {
      Assert.That(_poolGo.transform.GetChild(0).gameObject.activeSelf, Is.False);
      Assert.That(_poolGo.transform.GetChild(1).gameObject.activeSelf, Is.False);
      Assert.That(_setBeamsDisabledCalls, Is.GreaterThanOrEqualTo(2));
    });

    // Null controller path deactivates any active pylons cleanly
    _harness.Registry.TimeSeconds += 1f;
    ControllerInstanceField?.SetValue(null, null);
    InvokeUpdate();
    InvokeLateUpdate(); // early return when controller is null
  }

  [Test]
  public void Update_UsesPylonTowerPrefabTemplate_AndStripsNestedNetworkComponents()
  {
    var template = new GameObject("PylonTowerTemplate");
    template.SetActive(false);
    template.AddComponent<ZNetView>();
    template.AddComponent<Piece>();
    template.AddComponent<WearNTear>();
    LoadValheimVehicleAssets.PylonTower = template;

    SeedLineWithStations(out _, out _);
    PlaceLocalPlayer(new Vector3(20f, 0f, 0f));
    RailConfig.VisualPoleRenderRadius.Value = 200f;

    InvokeUpdate();
    Assert.That(_poolGo.transform.childCount, Is.EqualTo(2));
    var spawned = _poolGo.transform.GetChild(0).gameObject;
    Assert.Multiple(() =>
    {
      Assert.That(spawned.name, Is.EqualTo("ValheimVehicles_PooledRailPylonTower"));
      Assert.That(spawned.GetComponent<ZNetView>(), Is.Null);
      Assert.That(spawned.GetComponent<Piece>(), Is.Null);
      Assert.That(spawned.GetComponent<WearNTear>(), Is.Null);
      Assert.That(spawned.GetComponent<RailTempPoleHover>()?.LineId, Is.EqualTo("line_1"));
      Assert.That(spawned.GetComponent<RailPylonTowerController>(), Is.Not.Null);
    });
  }

  [Test]
  public void LateUpdate_DrivesStaticVehicleAndFallbackBeams_AndStationAForwarder()
  {
    SeedLineWithStations(out _, out _);
    PlaceLocalPlayer(new Vector3(20f, 0f, 0f));
    RailConfig.VisualPoleRenderRadius.Value = 200f;
    RailConfig.EnableGuideBeams.Value = true;
    RailConfig.PylonBeamUseRouteColors.Value = true;
    RailConfig.PylonBeamEffectCount.Value = 2;

    InvokeUpdate();

    // 1) AlwaysHide disables beams
    RailConfig.PylonBeamDisplayMode.Value = RailPylonBeamDisplayMode.AlwaysHide;
    InvokeLateUpdate();
    Assert.That(_setBeamsDisabledCalls, Is.GreaterThanOrEqualTo(2));

    // 2) ActivePowerDrainOnly with no moving vehicle disables beams on poles + StationA
    _setBeamsDisabledCalls = 0;
    RailConfig.PylonBeamDisplayMode.Value = RailPylonBeamDisplayMode.ActivePowerDrainOnly;
    InvokeLateUpdate();
    Assert.That(_setBeamsDisabledCalls, Is.GreaterThanOrEqualTo(3));

    // 3) AlwaysShow updates static beams at high LOD when player is close, skips before StaticBeamRefreshInterval
    _harness.Registry.TimeSeconds += 1f;
    _updateStaticCalls = 0;
    RailConfig.PylonBeamDisplayMode.Value = RailPylonBeamDisplayMode.AlwaysShow;
    InvokeLateUpdate();
    Assert.Multiple(() =>
    {
      Assert.That(_updateStaticCalls, Is.GreaterThanOrEqualTo(3)); // 2 poles + StationA
      Assert.That(_lastStaticHighDetail, Is.True);
    });

    var prevStatic = _updateStaticCalls;
    _harness.Registry.TimeSeconds += 0.05f;
    InvokeLateUpdate();
    Assert.That(_updateStaticCalls, Is.EqualTo(prevStatic));

    // 4) AlwaysShow with moving player far away uses low detail
    _harness.Registry.TimeSeconds += 1f;
    PlaceLocalPlayer(new Vector3(500f, 0f, 0f));
    _updateStaticCalls = 0;
    InvokeLateUpdate();
    Assert.Multiple(() =>
    {
      Assert.That(_updateStaticCalls, Is.GreaterThanOrEqualTo(3));
      Assert.That(_lastStaticHighDetail, Is.False);
    });

    // 5) Docked vehicle is skipped in ActivePowerDrainOnly; moving vehicles expand beams on both spans
    _updateVehicleExpandedCalls = 0;
    CreateVehicleOnSpan("car_docked", new Vector3(35f, 0f, 0f), RailCarStatus.Docked);
    RailConfig.PylonBeamDisplayMode.Value = RailPylonBeamDisplayMode.ActivePowerDrainOnly;
    InvokeLateUpdate();
    Assert.That(_updateVehicleExpandedCalls, Is.EqualTo(0));

    CreateVehicleOnSpan("car_mid", new Vector3(35f, 0f, 0f), RailCarStatus.Moving);
    CreateVehicleOnSpan("car_start", new Vector3(10f, 0f, 0f), RailCarStatus.Moving);
    InvokeLateUpdate();
    Assert.That(_updateVehicleExpandedCalls, Is.GreaterThanOrEqualTo(2));

    // 6) Fallback target entry anchor when next pylon and StationB are absent
    VehicleStationComponent.ActiveById.Remove("stB");
    _controller.Simulation.Graph.Lines["line_1"].PylonTowers.Add(new Vector3(80f, 0f, 0f));
    RailConfig.VisualPoleRenderRadius.Value = 35f; // only pole 0 in range
    _harness.Registry.TimeSeconds += 1f;
    PlaceLocalPlayer(new Vector3(20f, 0f, 0f));
    InvokeUpdate();
    RailConfig.PylonBeamDisplayMode.Value = RailPylonBeamDisplayMode.AlwaysShow;
    _harness.Registry.TimeSeconds += 1f;
    _updateStaticCalls = 0;
    InvokeLateUpdate();
    Assert.That(_updateStaticCalls, Is.GreaterThanOrEqualTo(1));
  }
}
