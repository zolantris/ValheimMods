using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using static ValheimVehicles.Controllers.VehicleStorageController;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Serialization;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class VehicleFabricationControllerCoverageTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;
  private ZNet? _origZNetInstance;
  private ZDOMan? _origZdoManInstance;
  private ZNetScene? _origZNetSceneInstance;
  private ZdoWatchController? _origZdoWatchInstance;
  private IPowerService _origPowerService = null!;
  private IRailNetworkService _origRailService = null!;
  private static bool _fakeIsServer;
  private static bool _fakeIsDedicated;
  private static GameObject? _fakeHullPrefab;
  private static Dictionary<int, GameObject> _fakePrefabsByHash = new();
  private static List<ZDO> _createdZdos = new();
  private static uint _nextZdoId = 100;
  private static int _nextPersistentId = 5000;

  private static readonly FieldInfo ZNetInstanceField =
    AccessTools.Field(typeof(ZNet), "m_instance")!;
  private static readonly FieldInfo ZdoManInstanceField =
    AccessTools.Field(typeof(ZDOMan), "s_instance")!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    AccessTools.Field(typeof(ZNetScene), "s_instance")!;
  private static readonly FieldInfo VehicleManagerIsRailField =
    AccessTools.Field(typeof(VehicleManager), "m_isRailVehicle")!;

  private static readonly FieldInfo StationPinnedBlueprintsField =
    typeof(VehicleFabricationController).GetField("_stationPinnedBlueprints", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo StationCompressedPayloadsField =
    typeof(VehicleFabricationController).GetField("_stationCompressedPayloads", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ClientSnapshotsField =
    typeof(VehicleFabricationController).GetField("_clientSnapshots", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo FabricatingVehicleIdsField =
    typeof(VehicleFabricationController).GetField("_fabricatingVehicleIds", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo HydratedStationsField =
    typeof(VehicleFabricationController).GetField("_hydratedStations", BindingFlags.Static | BindingFlags.NonPublic)!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.RegisterProperty<Rigidbody, bool>(nameof(Rigidbody.isKinematic), false);
    _unity.RegisterProperty<Rigidbody, RigidbodyConstraints>(nameof(Rigidbody.constraints), RigidbodyConstraints.None);
    _unity.RegisterProperty<Rigidbody, Vector3>(nameof(Rigidbody.linearVelocity), Vector3.zero);
    _unity.RegisterProperty<Rigidbody, Vector3>(nameof(Rigidbody.angularVelocity), Vector3.zero);
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _origZNetInstance = (ZNet?)ZNetInstanceField.GetValue(null);
    _origZdoManInstance = (ZDOMan?)ZdoManInstanceField.GetValue(null);
    _origZNetSceneInstance = (ZNetScene?)ZNetSceneInstanceField.GetValue(null);
    _origZdoWatchInstance = ZdoWatchController.Instance;
    _origPowerService = PowerServiceRegistry.Current;
    _origRailService = RailServiceRegistry.Current;

    ZNetInstanceField.SetValue(null, null);
    ZdoManInstanceField.SetValue(null, null);
    ZNetSceneInstanceField.SetValue(null, null);
    _fakeIsServer = false;
    _fakeIsDedicated = false;
    _fakeHullPrefab = null;
    _fakePrefabsByHash = new Dictionary<int, GameObject>();
    _createdZdos = new List<ZDO>();
    _nextZdoId = 100;
    _nextPersistentId = 5000;

    _harmony = new Harmony($"com.valheimvehicles.tests.fabcov.{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(IsServerPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(IsDedicatedPrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Jotunn.Managers.PrefabManager), nameof(Jotunn.Managers.PrefabManager.Instance)),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(ReturnNullPrefabManagerPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleManager), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleManager), "OnEnable"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleManager), "OnDisable"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleMovementController), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleMovementController), "OnEnable"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(VehicleMovementController), "OnDisable"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));

    ResetControllerState();
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      ResetControllerState();
      VehiclePiecesController.m_allPieces.Clear();
      if (_origPowerService != null) PowerServiceRegistry.Register(_origPowerService);
      if (_origRailService != null) RailServiceRegistry.Register(_origRailService);
      ZNetInstanceField.SetValue(null, _origZNetInstance);
      ZdoManInstanceField.SetValue(null, _origZdoManInstance);
      ZNetSceneInstanceField.SetValue(null, _origZNetSceneInstance);
      ZdoWatchController.Instance = _origZdoWatchInstance!;
    }
    finally
    {
      _harmony?.UnpatchAll(_harmony.Id);
      LoggerProvider.FallbackLogSink = _prevLogSink;
      _unity?.Dispose();
    }
  }

  private static bool SkipPrefix() => false;

  private static bool ReturnNullPrefabManagerPrefix(ref Jotunn.Managers.PrefabManager? __result)
  {
    __result = null;
    return false;
  }

  private static bool IsServerPrefix(ref bool __result)
  {
    __result = _fakeIsServer;
    return false;
  }

  private static bool IsDedicatedPrefix(ref bool __result)
  {
    __result = _fakeIsDedicated;
    return false;
  }

  private static bool FakeGetVehicleTypePrefix(ref GameObject? __result)
  {
    __result = _fakeHullPrefab;
    return false;
  }

  private static bool FakeCreateNewZdoPrefix(Vector3 position, int prefabHash, ref ZDO __result)
  {
    var zdo = CreateTestZdo(_nextZdoId++);
    AccessTools.Field(typeof(ZDO), "m_position")!.SetValue(zdo, position);
    zdo.SetPrefab(prefabHash);
    _createdZdos.Add(zdo);
    __result = zdo;
    return false;
  }

  private static bool FakeGetPrefabByHashPrefix(int hash, ref GameObject? __result)
  {
    _fakePrefabsByHash.TryGetValue(hash, out __result);
    return false;
  }

  private static bool FakeGetOrCreatePersistentIdPrefix(ZDO zdo, ref int __result)
  {
    __result = _nextPersistentId++;
    return false;
  }

  private static ZDO CreateTestZdo(uint id)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, id);
    return zdo;
  }

  private static void ResetControllerState()
  {
    ((Dictionary<string, StoredVehicleData>)StationPinnedBlueprintsField.GetValue(null)!).Clear();
    ((Dictionary<string, byte[]>)StationCompressedPayloadsField.GetValue(null)!).Clear();
    ((Dictionary<string, StationFabricationSnapshot>)ClientSnapshotsField.GetValue(null)!).Clear();
    ((HashSet<int>)FabricatingVehicleIdsField.GetValue(null)!).Clear();
    ((HashSet<string>)HydratedStationsField.GetValue(null)!).Clear();
    ((Dictionary<string, StationFabricationSnapshot>)typeof(FabricationStateMachine)
      .GetField("_stations", BindingFlags.Instance | BindingFlags.NonPublic)!
      .GetValue(VehicleFabricationController.StateMachine)!).Clear();
    VehicleFabricationController.BlueprintCache.Clear();
  }

  [Test]
  public void IsVehicleFabricating_ReturnsTrueOnlyForPositiveTrackedIds()
  {
    var ids = (HashSet<int>)FabricatingVehicleIdsField.GetValue(null)!;
    ids.Add(42);
    ids.Add(0);
    ids.Add(-7);

    Assert.That(VehicleFabricationController.IsVehicleFabricating(42), Is.True);
    Assert.That(VehicleFabricationController.IsVehicleFabricating(99), Is.False);
    Assert.That(VehicleFabricationController.IsVehicleFabricating(0), Is.False);
    Assert.That(VehicleFabricationController.IsVehicleFabricating(-7), Is.False);
  }

  [Test]
  public void GetStationSnapshot_EmptyOrWhitespace_ReturnsDefaultSnapshot()
  {
    var emptySnap = VehicleFabricationController.GetStationSnapshot(string.Empty);
    var spaceSnap = VehicleFabricationController.GetStationSnapshot("   ");

    Assert.That(emptySnap, Is.Not.Null);
    Assert.That(emptySnap.StationId, Is.EqualTo(string.Empty));
    Assert.That(spaceSnap, Is.Not.Null);
    Assert.That(spaceSnap.StationId, Is.EqualTo(string.Empty));
  }

  [Test]
  public void GetStationSnapshot_ClientPath_ReturnsCachedOrNewSnapshot()
  {
    var missing = VehicleFabricationController.GetStationSnapshot("station-missing");
    Assert.That(missing.StationId, Is.EqualTo("station-missing"));
    Assert.That(missing.State, Is.EqualTo(FabricationState.Idle));

    var cachedSnap = new StationFabricationSnapshot
    {
      StationId = "station-client",
      State = FabricationState.Pinned,
      StatusMessage = "Ready"
    };
    VehicleFabricationController.Client_ApplyBroadcastState(cachedSnap, Array.Empty<byte>());

    var retrieved = VehicleFabricationController.GetStationSnapshot("station-client");
    Assert.That(retrieved, Is.SameAs(cachedSnap));
    Assert.That(retrieved.State, Is.EqualTo(FabricationState.Pinned));
    Assert.That(retrieved.StatusMessage, Is.EqualTo("Ready"));
  }

  [Test]
  public void GetStationSnapshot_ServerPath_ReturnsStateMachineSnapshot()
  {
    var znetGo = new GameObject("FakeZNet");
    var znet = znetGo.AddComponent<ZNet>();
    ZNetInstanceField.SetValue(null, znet);
    _fakeIsServer = true;

    var snap = VehicleFabricationController.GetStationSnapshot("station-server");
    Assert.That(snap, Is.Not.Null);
    Assert.That(snap.StationId, Is.EqualTo("station-server"));
    Assert.That(snap, Is.SameAs(VehicleFabricationController.StateMachine.GetOrCreateStation("station-server")));
  }

  [Test]
  public void GetStationSnapshot_NonServerZNetInstance_UsesClientCache()
  {
    var znetGo = new GameObject("FakeZNetClient");
    var znet = znetGo.AddComponent<ZNet>();
    ZNetInstanceField.SetValue(null, znet);
    _fakeIsServer = false;

    var snap = VehicleFabricationController.GetStationSnapshot("station-nonserver");
    Assert.That(snap.StationId, Is.EqualTo("station-nonserver"));
    Assert.That(snap.State, Is.EqualTo(FabricationState.Idle));
  }

  [Test]
  public void GetPinnedBlueprintData_HandlesBlankMissingAndPopulatedStations()
  {
    Assert.That(VehicleFabricationController.GetPinnedBlueprintData(string.Empty), Is.Null);
    Assert.That(VehicleFabricationController.GetPinnedBlueprintData("   "), Is.Null);
    Assert.That(VehicleFabricationController.GetPinnedBlueprintData("unknown"), Is.Null);

    var vehicleData = new StoredVehicleData
    {
      VehicleName = "TestSkiff",
      Pieces = new List<StoredPieceData>
      {
        new StoredPieceData { PrefabName = "wood_floor" }
      }
    };
    var compressed = FabricationPayloadCodec.CompressJson(JsonConvert.SerializeObject(vehicleData));
    VehicleFabricationController.Client_ApplyBroadcastState(
      new StationFabricationSnapshot { StationId = "station-1" },
      compressed);

    var loaded = VehicleFabricationController.GetPinnedBlueprintData("station-1");
    Assert.That(loaded, Is.Not.Null);
    Assert.That(loaded!.VehicleName, Is.EqualTo("TestSkiff"));
    Assert.That(loaded.Pieces, Has.Count.EqualTo(1));
  }

  [Test]
  public void BuildPieceDescriptors_HandlesNullVehicleNullPiecesAndMixedEntries()
  {
    Assert.That(VehicleFabricationController.BuildPieceDescriptors(null!), Is.Empty);

    var noPieces = new StoredVehicleData { Pieces = null! };
    Assert.That(VehicleFabricationController.BuildPieceDescriptors(noPieces), Is.Empty);

    var vehicleData = new StoredVehicleData
    {
      VehicleName = "Cruiser",
      Pieces = new List<StoredPieceData>
      {
        null!,
        new StoredPieceData
        {
          PrefabName = "wood_wall",
          PersistentId = 101,
          PrefabSwivelParentId = 55,
          SwivelConfigData = new StoredSwivelCustomConfig(),
          RopeData = new StoredRopeData(),
          SailData = new StoredSailData()
        },
        new StoredPieceData
        {
          PrefabName = null!,
          PersistentId = null,
          PrefabSwivelParentId = null,
          SwivelConfigData = null,
          RopeData = null,
          SailData = null
        }
      }
    };

    var descriptors = VehicleFabricationController.BuildPieceDescriptors(vehicleData);
    Assert.That(descriptors, Has.Count.EqualTo(2));

    Assert.That(descriptors[0].OriginalIndex, Is.EqualTo(1));
    Assert.That(descriptors[0].PrefabName, Is.EqualTo("wood_wall"));
    Assert.That(descriptors[0].PersistentId, Is.EqualTo(101));
    Assert.That(descriptors[0].SwivelParentId, Is.EqualTo(55));
    Assert.That(descriptors[0].HasSwivel, Is.True);
    Assert.That(descriptors[0].HasRope, Is.True);
    Assert.That(descriptors[0].HasSail, Is.True);

    Assert.That(descriptors[1].OriginalIndex, Is.EqualTo(2));
    Assert.That(descriptors[1].PrefabName, Is.EqualTo(string.Empty));
    Assert.That(descriptors[1].PersistentId, Is.EqualTo(0));
    Assert.That(descriptors[1].SwivelParentId, Is.EqualTo(0));
    Assert.That(descriptors[1].HasSwivel, Is.False);
    Assert.That(descriptors[1].HasRope, Is.False);
    Assert.That(descriptors[1].HasSail, Is.False);
  }

  [Test]
  public void ComputeOrGetCachedPlan_ComputesOnMissAndReturnsCachedInstanceOnHit()
  {
    var vehicleData = new StoredVehicleData
    {
      VehicleName = "CargoBarge",
      Pieces = new List<StoredPieceData>
      {
        new StoredPieceData { PrefabName = "wood_floor", PersistentId = 1 },
        new StoredPieceData { PrefabName = "wood_wall", PersistentId = 2 }
      }
    };
    var rawJson = JsonConvert.SerializeObject(vehicleData);

    var first = VehicleFabricationController.ComputeOrGetCachedPlan(rawJson, vehicleData);
    Assert.That(first, Is.Not.Null);
    Assert.That(first.VehicleName, Is.EqualTo("CargoBarge"));
    Assert.That(first.TotalPieceCount, Is.EqualTo(2));
    Assert.That(first.BlueprintHash, Is.EqualTo(FabricationPayloadCodec.ComputeContentHash(rawJson)));

    var second = VehicleFabricationController.ComputeOrGetCachedPlan(rawJson, vehicleData);
    Assert.That(second, Is.SameAs(first));
  }

  [Test]
  public void ConfigureFabricatedZdo_CopiesZNetViewPersistenceTypeAndDistant_AndDefaultsPersistentTrue()
  {
    Assert.DoesNotThrow(() =>
      VehicleFabricationController.ConfigureFabricatedZdo(null!, null, 123, Quaternion.identity));

    var prefabWithNv = new GameObject("HullPrefab");
    var nv = prefabWithNv.AddComponent<ZNetView>();
    nv.m_persistent = true;
    nv.m_type = ZDO.ObjectType.Prioritized;
    nv.m_distant = true;

    var zdoFromPrefab = CreateTestZdo(1);
    var rot = Quaternion.Euler(0f, 45f, 0f);
    VehicleFabricationController.ConfigureFabricatedZdo(zdoFromPrefab, prefabWithNv, 777, rot);

    Assert.That(zdoFromPrefab.Persistent, Is.True);
    Assert.That(zdoFromPrefab.Type, Is.EqualTo(ZDO.ObjectType.Prioritized));
    Assert.That(zdoFromPrefab.Distant, Is.True);
    Assert.That(zdoFromPrefab.GetPrefab(), Is.EqualTo(777));

    var nonPersistentPrefab = new GameObject("TempPrefab");
    var nvNonPersistent = nonPersistentPrefab.AddComponent<ZNetView>();
    nvNonPersistent.m_persistent = false;
    var zdoNonPersistent = CreateTestZdo(2);
    VehicleFabricationController.ConfigureFabricatedZdo(zdoNonPersistent, nonPersistentPrefab, 888, Quaternion.identity);
    Assert.That(zdoNonPersistent.Persistent, Is.False);

    var zdoNoPrefab = CreateTestZdo(3);
    VehicleFabricationController.ConfigureFabricatedZdo(zdoNoPrefab, null, 999, Quaternion.identity);
    Assert.That(zdoNoPrefab.Persistent, Is.True);
    Assert.That(zdoNoPrefab.GetPrefab(), Is.EqualTo(999));
  }

  [Test]
  public void InitializeFabricatedHullAndPieceZdos_SetInitStatePersistenceAndRegisterManifest()
  {
    Assert.DoesNotThrow(() =>
      VehicleFabricationController.InitializeFabricatedHullZdo(null!, null, 1, Quaternion.identity));
    Assert.DoesNotThrow(() =>
      VehicleFabricationController.InitializeFabricatedPieceZdo(
        null!, null, 1, Quaternion.identity, 42, Vector3.zero, Quaternion.identity));

    var hullZdo = CreateTestZdo(10);
    VehicleFabricationController.InitializeFabricatedHullZdo(hullZdo, null, 1234, Quaternion.identity);
    Assert.That(hullZdo.Persistent, Is.True);
    Assert.That(hullZdo.GetBool(VehicleZdoVars.ZdoKeyBaseVehicleInitState, false), Is.True);

    var pieceZdo = CreateTestZdo(11);
    var localPos = new Vector3(1f, 2f, 3f);
    var localRot = Quaternion.Euler(0f, 90f, 0f);
    VehicleFabricationController.InitializeFabricatedPieceZdo(
      pieceZdo, null, 5678, localRot, 4242, localPos, localRot);

    Assert.That(pieceZdo.Persistent, Is.True);
    Assert.That(pieceZdo.GetInt(VehicleZdoVars.MBParentId, 0), Is.EqualTo(4242));
    Assert.That(pieceZdo.GetVec3(VehicleZdoVars.MBPositionHash, Vector3.zero), Is.EqualTo(localPos));
    Assert.That(VehiclePiecesController.m_allPieces.TryGetValue(4242, out var pieces), Is.True);
    Assert.That(pieces, Does.Contain(pieceZdo.m_uid));
  }

  [Test]
  public void FabricateVehicleZdoCoroutine_CreatesPersistentInitializedVehicleAndSavesManifest()
  {
    var znetGo = new GameObject("ServerZNet");
    var znet = znetGo.AddComponent<ZNet>();
    ZNetInstanceField.SetValue(null, znet);
    _fakeIsServer = true;

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    ZdoManInstanceField.SetValue(null, zdoMan);

    var znetScene = (ZNetScene)FormatterServices.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, znetScene);

    var zdoWatch = (ZdoWatchController)FormatterServices.GetUninitializedObject(typeof(ZdoWatchController));
    ZdoWatchController.Instance = zdoWatch;

    _harmony.Patch(
      AccessTools.Method(typeof(VehicleStorageController), nameof(VehicleStorageController.GetVehicleTypeFromVehicleData)),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(FakeGetVehicleTypePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.CreateNewZDO), new[] { typeof(Vector3), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(FakeCreateNewZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.GetPrefab), new[] { typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(FakeGetPrefabByHashPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID), new[] { typeof(ZDO) }),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(FakeGetOrCreatePersistentIdPrefix)));

    var vehicleData = new StoredVehicleData
    {
      VehicleName = "BuilderSkiff",
      Pieces = new List<StoredPieceData>
      {
        new StoredPieceData
        {
          PrefabName = "wood_floor",
          Position = new SerializableVector3(Vector3.zero),
          Rotation = new SerializableQuaternion(Quaternion.identity)
        },
        new StoredPieceData
        {
          PrefabName = "ValheimVehicles_ShipSteeringWheel",
          Position = new SerializableVector3(new Vector3(0f, 1f, 2f)),
          Rotation = new SerializableQuaternion(Quaternion.identity)
        }
      }
    };

    var plan = VehicleFabricationController.ComputeOrGetCachedPlan(JsonConvert.SerializeObject(vehicleData), vehicleData);
    VehicleFabricationController.StateMachine.TryPinBlueprint("st-zdo-abort", plan, out _);
    VehicleFabricationController.StateMachine.TryBeginFabrication("st-zdo-abort", out _);

    // 1. Missing hull prefab aborts cleanly.
    _fakeHullPrefab = null;
    var abortEnum = VehicleFabricationController.FabricateVehicleZdoCoroutine(
      "st-zdo-abort", Vector3.zero, Quaternion.identity, vehicleData);
    while (abortEnum.MoveNext()) { }
    Assert.That(VehicleFabricationController.StateMachine.GetOrCreateStation("st-zdo-abort").State,
      Is.EqualTo(FabricationState.Pinned));

    // 2. Valid hull + pieces creates persistent ZDOs, sets ZdoKeyBaseVehicleInitState,
    //    registers pieces, saves piece manifest, and clears _fabricatingVehicleIds on finish.
    var hullPrefab = new GameObject("ValheimVehicles_WaterVehicleShip");
    var hullNv = hullPrefab.AddComponent<ZNetView>();
    hullNv.m_persistent = true;
    hullNv.m_type = ZDO.ObjectType.Prioritized;
    _fakeHullPrefab = hullPrefab;

    var floorPrefab = new GameObject("wood_floor");
    var floorNv = floorPrefab.AddComponent<ZNetView>();
    floorNv.m_persistent = true;
    _fakePrefabsByHash[Zolantris.ModUtils.Power.PowerPrefabNames.GetStableHashCode("wood_floor")] = floorPrefab;

    VehicleFabricationController.StateMachine.TryPinBlueprint("st-zdo-ok", plan, out _);
    VehicleFabricationController.StateMachine.TryBeginFabrication("st-zdo-ok", out _);

    var buildEnum = VehicleFabricationController.FabricateVehicleZdoCoroutine(
      "st-zdo-ok", new Vector3(10f, 0f, 20f), Quaternion.identity, vehicleData);
    Assert.That(buildEnum.MoveNext(), Is.True, "First step yields delay after piece 1");
    Assert.That(VehicleFabricationController.IsVehicleFabricating(5000), Is.True,
      "Vehicle must be marked fabricating while ZDO pieces are still being spawned");
    while (buildEnum.MoveNext()) { }

    Assert.That(VehicleFabricationController.IsVehicleFabricating(5000), Is.False,
      "Vehicle must no longer be marked fabricating after completion");
    Assert.That(_createdZdos, Has.Count.EqualTo(3));

    var hullZdo = _createdZdos[0];
    Assert.That(hullZdo.Persistent, Is.True, "Hull ZDO must be persistent so it survives zone unload");
    Assert.That(hullZdo.Type, Is.EqualTo(ZDO.ObjectType.Prioritized));
    Assert.That(hullZdo.GetBool(VehicleZdoVars.ZdoKeyBaseVehicleInitState, false), Is.True,
      "Hull ZDO must mark ZdoKeyBaseVehicleInitState=true so client enables vehicle physics and movement");
    Assert.That(hullZdo.GetInt(VehicleZdoVars.MBPieceCount, 0), Is.EqualTo(2),
      "Hull ZDO must record MBPieceCount matching fabricated pieces");

    for (var i = 1; i < _createdZdos.Count; i++)
    {
      var pzdo = _createdZdos[i];
      Assert.That(pzdo.Persistent, Is.True, $"Piece ZDO {i} must be persistent so it survives zone unload");
      Assert.That(pzdo.GetInt(VehicleZdoVars.MBParentId, 0), Is.EqualTo(5000));
    }

    var manifestBytes = hullZdo.GetByteArray(VehicleZdoVars.VehiclePieceZdoIds);
    Assert.That(manifestBytes, Is.Not.Null.And.Not.Empty,
      "Hull ZDO must persist VehiclePieceZdoIds manifest after ZDO fabrication");
    var restored = new HashSet<ZDOID>();
    VehiclePieceZdoManifestCore.MergeInto(manifestBytes, restored);
    Assert.That(restored, Does.Contain(_createdZdos[1].m_uid));
    Assert.That(restored, Does.Contain(_createdZdos[2].m_uid));
  }

  [Test]
  public void FabricateVehicleZdoCoroutine_BasicTwoFloorThreeWallSnapshot_InitializesCleanly()
  {
    var znetGo = new GameObject("ServerZNetBasic");
    var znet = znetGo.AddComponent<ZNet>();
    ZNetInstanceField.SetValue(null, znet);
    _fakeIsServer = true;

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    ZdoManInstanceField.SetValue(null, zdoMan);

    var znetScene = (ZNetScene)FormatterServices.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, znetScene);

    var zdoWatch = (ZdoWatchController)FormatterServices.GetUninitializedObject(typeof(ZdoWatchController));
    ZdoWatchController.Instance = zdoWatch;

    _harmony.Patch(
      AccessTools.Method(typeof(VehicleStorageController), nameof(VehicleStorageController.GetVehicleTypeFromVehicleData)),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(FakeGetVehicleTypePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.CreateNewZDO), new[] { typeof(Vector3), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(FakeCreateNewZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.GetPrefab), new[] { typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(FakeGetPrefabByHashPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID), new[] { typeof(ZDO) }),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(FakeGetOrCreatePersistentIdPrefix)));

    var hullPrefab = new GameObject("ValheimVehicles_WaterVehicleShip");
    var hullNv = hullPrefab.AddComponent<ZNetView>();
    hullNv.m_persistent = true;
    _fakeHullPrefab = hullPrefab;

    var basicSnapshot = new StoredVehicleData
    {
      VehicleName = "",
      Settings = new VehicleSettings { vehicleVariant = Enums.VehicleVariant.Water },
      Pieces = new List<StoredPieceData>
      {
        new StoredPieceData { PrefabName = "wood_floor", Position = new SerializableVector3(new Vector3(0f, 0f, 0f)), Rotation = new SerializableQuaternion(Quaternion.identity) },
        new StoredPieceData { PrefabName = "wood_floor", Position = new SerializableVector3(new Vector3(2f, 0f, 0f)), Rotation = new SerializableQuaternion(Quaternion.identity) },
        new StoredPieceData { PrefabName = "wood_wall", Position = new SerializableVector3(new Vector3(0f, 0f, 1f)), Rotation = new SerializableQuaternion(Quaternion.identity) },
        new StoredPieceData { PrefabName = "wood_wall", Position = new SerializableVector3(new Vector3(2f, 0f, 1f)), Rotation = new SerializableQuaternion(Quaternion.identity) },
        new StoredPieceData { PrefabName = "wood_wall", Position = new SerializableVector3(new Vector3(0f, 0f, -1f)), Rotation = new SerializableQuaternion(Quaternion.identity) }
      }
    };

    var plan = VehicleFabricationController.ComputeOrGetCachedPlan(JsonConvert.SerializeObject(basicSnapshot), basicSnapshot);
    Assert.That(plan.TotalPieceCount, Is.EqualTo(5));
    Assert.That(VehicleFabricationController.StateMachine.TryPinBlueprint("st-basic", plan, out _), Is.True);
    Assert.That(VehicleFabricationController.StateMachine.TryBeginFabrication("st-basic", out _), Is.True);

    var buildEnum = VehicleFabricationController.FabricateVehicleZdoCoroutine(
      "st-basic", new Vector3(0f, 30f, 0f), Quaternion.identity, basicSnapshot);
    while (buildEnum.MoveNext()) { }

    Assert.That(_createdZdos, Has.Count.EqualTo(6), "1 hull ZDO + 5 piece ZDOs");
    var hullZdo = _createdZdos[0];
    Assert.That(hullZdo.Persistent, Is.True);
    Assert.That(hullZdo.GetBool(VehicleZdoVars.ZdoKeyBaseVehicleInitState, false), Is.True);
    Assert.That(hullZdo.GetInt(VehicleZdoVars.MBPieceCount, 0), Is.EqualTo(5));

    var manifestBytes = hullZdo.GetByteArray(VehicleZdoVars.VehiclePieceZdoIds);
    var restored = new HashSet<ZDOID>();
    VehiclePieceZdoManifestCore.MergeInto(manifestBytes, restored);
    Assert.That(restored, Has.Count.EqualTo(5));
    for (var i = 1; i < _createdZdos.Count; i++)
    {
      Assert.That(_createdZdos[i].Persistent, Is.True);
      Assert.That(restored, Does.Contain(_createdZdos[i].m_uid));
    }
  }

  [Test]
  public void SetVehicleFrozen_PreservesMovementControllerEnabledChildRigidbodiesAndConstraints()
  {
    Assert.That(VehicleFabricationController.GetVehicleMovementRigidbody(null), Is.Null);
    Assert.DoesNotThrow(() =>
      VehicleFabricationController.SetVehicleFrozen(null!, Vector3.zero, Quaternion.identity, true));

    var hullGo = new GameObject("FabricatedVehicle");
    var manager = hullGo.AddComponent<VehicleManager>();
    var movement = hullGo.AddComponent<VehicleMovementController>();
    var rootRb = hullGo.AddComponent<Rigidbody>();
    movement.m_body = rootRb;
    manager.MovementController = movement;

    rootRb.isKinematic = false;
    rootRb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
    rootRb.linearVelocity = new Vector3(5f, -2f, 3f);
    rootRb.angularVelocity = new Vector3(1f, 2f, 3f);

    var childGo = new GameObject("KinematicChildPiece");
    childGo.transform.SetParent(hullGo.transform);
    var childRb = childGo.AddComponent<Rigidbody>();
    childRb.isKinematic = true;
    childRb.constraints = RigidbodyConstraints.FreezePositionY;

    var targetPos = new Vector3(42f, 3f, -15f);
    var targetRot = Quaternion.Euler(0f, 90f, 0f);
    var savedConstraints = rootRb.constraints;

    // Freeze: keeps MovementController.enabled=true so RPC listeners are never unregistered,
    // freezes only root movement rigidbody, leaves child rigidbody untouched.
    VehicleFabricationController.SetVehicleFrozen(manager, targetPos, targetRot, frozen: true);

    Assert.That(movement.enabled, Is.True,
      "SetVehicleFrozen must never disable MovementController (which unregisters wheel RPC listeners in OnDisable)");
    Assert.That(rootRb.isKinematic, Is.True);
    Assert.That(rootRb.constraints, Is.EqualTo(RigidbodyConstraints.FreezeAll));
    Assert.That(rootRb.linearVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(rootRb.angularVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(hullGo.transform.position, Is.EqualTo(targetPos));
    Assert.That(childRb.isKinematic, Is.True);
    Assert.That(childRb.constraints, Is.EqualTo(RigidbodyConstraints.FreezePositionY));

    // Unfreeze: restores saved constraints and dynamic physics on rootRb, leaves childRb kinematic.
    VehicleFabricationController.SetVehicleFrozen(manager, targetPos, targetRot, frozen: false, savedConstraints);

    Assert.That(movement.enabled, Is.True);
    Assert.That(rootRb.isKinematic, Is.False);
    Assert.That(rootRb.constraints, Is.EqualTo(savedConstraints));
    Assert.That(childRb.isKinematic, Is.True);
    Assert.That(childRb.constraints, Is.EqualTo(RigidbodyConstraints.FreezePositionY));

    // Rail vehicles must stay kinematic when unfrozen.
    VehicleManagerIsRailField.SetValue(manager, true);
    VehicleFabricationController.SetVehicleFrozen(manager, targetPos, targetRot, frozen: false, savedConstraints);
    Assert.That(rootRb.isKinematic, Is.True);

    // Dedicated server vehicles must stay kinematic when unfrozen.
    VehicleManagerIsRailField.SetValue(manager, false);
    var znetGo = new GameObject("DedicatedZNet");
    var znet = znetGo.AddComponent<ZNet>();
    ZNetInstanceField.SetValue(null, znet);
    _fakeIsDedicated = true;
    VehicleFabricationController.SetVehicleFrozen(manager, targetPos, targetRot, frozen: false, savedConstraints);
    Assert.That(rootRb.isKinematic, Is.True);

    // Fallback when MovementController is null uses VehicleManager.GetComponent<Rigidbody>().
    manager.MovementController = null;
    Assert.That(VehicleFabricationController.GetVehicleMovementRigidbody(manager), Is.SameAs(rootRb));
  }

  [Test]
  public void GetStationAvailableEitrAndZdo_HandlesNullInactiveEmptyAndMultipleNetworks()
  {
    Assert.That(VehicleFabricationController.GetStationAvailableEitr(null!), Is.EqualTo(0f));

    var powerService = Substitute.For<IPowerService>();
    var railService = Substitute.For<IRailNetworkService>();
    PowerServiceRegistry.Register(powerService);
    RailServiceRegistry.Register(railService);

    powerService.IsPowerSystemActive.Returns(false);
    Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("st-1"), Is.EqualTo(float.PositiveInfinity));

    powerService.IsPowerSystemActive.Returns(true);
    Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("   "), Is.EqualTo(0f));

    railService.GetStationConnectedPowerNetworkIds("st-empty").Returns(Array.Empty<string>());
    Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("st-empty"), Is.EqualTo(0f));

    railService.GetStationConnectedPowerNetworkIds("st-net").Returns(new[] { "net-a", "net-b" });
    powerService.GetAvailableNetworkEnergy("net-a").Returns(15f);
    powerService.GetAvailableNetworkEnergy("net-b").Returns(27.5f);
    Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("st-net"), Is.EqualTo(42.5f).Within(0.001f));

    var stationGo = new GameObject("StationForEitr");
    var station = stationGo.AddComponent<VehicleStationComponent>();
    AccessTools.Field(typeof(VehicleStationComponent), "_stationId")!
      .SetValue(station, "st-net");
    Assert.That(VehicleFabricationController.GetStationAvailableEitr(station), Is.EqualTo(42.5f).Within(0.001f));
  }
}
