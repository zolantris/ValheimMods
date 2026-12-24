using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;
using static ValheimVehicles.Controllers.VehicleStorageController;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.Shared;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class VehicleFabricationControllerCoverageTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;
  private ZNet? _origZNetInstance;
  private static bool _fakeIsServer;

  private static readonly FieldInfo ZNetInstanceField =
    AccessTools.Field(typeof(ZNet), "m_instance")!;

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
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _origZNetInstance = (ZNet?)ZNetInstanceField.GetValue(null);
    ZNetInstanceField.SetValue(null, null);
    _fakeIsServer = false;

    _harmony = new Harmony($"com.valheimvehicles.tests.fabcov.{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(IsServerPrefix)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(Jotunn.Managers.PrefabManager), nameof(Jotunn.Managers.PrefabManager.Instance)),
      prefix: new HarmonyMethod(typeof(VehicleFabricationControllerCoverageTests), nameof(ReturnNullPrefabManagerPrefix)));

    ResetControllerState();
  }

  [TearDown]
  public void TearDown()
  {
    ResetControllerState();
    ZNetInstanceField.SetValue(null, _origZNetInstance);
    _harmony?.UnpatchAll(_harmony.Id);
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity?.Dispose();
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
}
