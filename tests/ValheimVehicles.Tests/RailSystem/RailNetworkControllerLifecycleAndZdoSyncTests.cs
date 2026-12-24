using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
[NonParallelizable]
public class RailNetworkControllerLifecycleAndZdoSyncTests : RailNetworkControllerTestBase
{
  [Test]
  public void EnsureInstance_ReturnsExistingOrCreatesSingleton()
  {
    Assert.That(RailNetworkController.Instance, Is.SameAs(Controller));
    Assert.That(RailNetworkController.EnsureInstance(), Is.SameAs(Controller));

    UnityEngine.Object.DestroyImmediate(Controller.gameObject);
    Assert.That(RailNetworkController.Instance, Is.Null);

    var created = RailNetworkController.EnsureInstance();
    Assert.That(created, Is.Not.Null);
    Assert.That(RailNetworkController.Instance, Is.SameAs(created));
    Assert.That(RailNetworkController.EnsureInstance(), Is.SameAs(created));
    UnityEngine.Object.DestroyImmediate(created!.gameObject);
  }

  [Test]
  public void Awake_DuplicateInstance_DestroysDuplicate()
  {
    var dupGo = new GameObject("DuplicateRailController");
    var dup = dupGo.AddComponent<RailNetworkController>();

    Assert.That(RailNetworkController.Instance, Is.SameAs(Controller));
    Assert.That(dup == null || dupGo == null, Is.True);
  }

  [Test]
  public void RegisterAndLookupZdoIds_HandlesValidAndInvalidInputs()
  {
    Assert.That(Controller.TryGetCarZdoId(string.Empty, out var noneId), Is.False);
    Assert.That(noneId, Is.EqualTo(ZDOID.None));

    var carUid = new ZDOID(10, 1);
    Controller.RegisterCarZdo(string.Empty, carUid);
    Controller.RegisterCarZdo("car_1", ZDOID.None);
    Assert.That(Controller.TryGetCarZdoId("car_1", out _), Is.False);

    Controller.RegisterCarZdo("car_1", carUid);
    Assert.That(Controller.TryGetCarZdoId("car_1", out var found), Is.True);
    Assert.That(found, Is.EqualTo(carUid));

    var stationUid = new ZDOID(10, 2);
    Controller.RegisterStationZdo(string.Empty, stationUid);
    Controller.RegisterStationZdo("st_1", ZDOID.None);
    Controller.RegisterStationZdo("st_1", stationUid);
    Assert.That(GetPrivateDict<string, ZDOID>(Controller, "_stationZdoIds")["st_1"], Is.EqualTo(stationUid));
  }

  [Test]
  public void OnWorldStarted_ServerInitializesFromZdos_ClientRequestsFullSync()
  {
    ClearZNetInstance();
    Controller.OnWorldStarted();
    Assert.That(FullSyncRequestCount, Is.EqualTo(0));

    InstallFakeZNetAndZdoMan();
    IsServer = false;
    Controller.OnWorldStarted();
    Assert.That(FullSyncRequestCount, Is.EqualTo(1));

    IsServer = true;
    var stUid = new ZDOID(11, 1);
    var stZdo = CreateFakeZdo(stUid, StableHash(PrefabNames.VehicleStation), new Vector3(1f, 2f, 3f));
    ZdoStrings[(stZdo, RailZdoVars.RailStationId)] = "st_world";
    ZdoStrings[(stZdo, RailZdoVars.RailStationName)] = "WorldStation";

    var topologyEvents = 0;
    var networkEvents = 0;
    Controller.OnTopologyChanged += () => topologyEvents++;
    Controller.OnNetworkChanged += () => networkEvents++;

    Controller.OnWorldStarted();
    Assert.That(Controller.Simulation.Graph.Stations.ContainsKey("st_world"), Is.True);
    Assert.That(topologyEvents, Is.GreaterThanOrEqualTo(1));
    Assert.That(networkEvents, Is.GreaterThanOrEqualTo(1));

    // Calling again for same world key is a no-op
    var versionBefore = Controller.NetworkVersion;
    Controller.Server_InitializeFromZdos();
    Assert.That(Controller.NetworkVersion, Is.EqualTo(versionBefore));

    // Empty world name is a no-op
    WorldName = string.Empty;
    Controller.Server_InitializeFromZdos();
    Assert.That(Controller.NetworkVersion, Is.EqualTo(versionBefore));
  }

  [Test]
  public void Server_SyncNewPeers_SendsToReadyPeersAndPrunesDisconnected()
  {
    var peer1 = CreateFakePeer(1001L, isReady: true);
    var peer2 = CreateFakePeer(1002L, isReady: false);
    Peers.Add(peer1);
    Peers.Add(peer2);

    InvokePrivate(Controller, "Server_SyncNewPeers");
    Assert.That(BroadcastedSnapshots, Has.Count.EqualTo(1));
    Assert.That(BroadcastedSnapshots[0].Peer, Is.EqualTo(1001L));

    // Second call does not re-send to already synced peer
    InvokePrivate(Controller, "Server_SyncNewPeers");
    Assert.That(BroadcastedSnapshots, Has.Count.EqualTo(1));

    // Disconnect peer1, then reconnect -> receives fresh sync
    Peers.Clear();
    InvokePrivate(Controller, "Server_SyncNewPeers");
    Peers.Add(peer1);
    InvokePrivate(Controller, "Server_SyncNewPeers");
    Assert.That(BroadcastedSnapshots, Has.Count.EqualTo(2));
    Assert.That(BroadcastedSnapshots[1].Peer, Is.EqualTo(1001L));
  }

  [Test]
  public void HandleZdoLoadedOrDeserialized_SyncsPoleStationAndPlatform()
  {
    // Null/invalid/non-server are no-ops
    InvokePrivate(Controller, "HandleZdoLoadedOrDeserialized", new object?[] { null });
    IsServer = false;
    var poleUid = new ZDOID(20, 1);
    var poleZdo = CreateFakeZdo(poleUid, StableHash(RailPrefabNames.RailRelaySpire), new Vector3(10f, 0f, 0f), isOwner: false);
    InvokePrivate(Controller, "HandleZdoLoadedOrDeserialized", poleZdo);
    Assert.That(Controller.Simulation.PylonTowers, Is.Empty);

    // Server syncs new pole
    IsServer = true;
    ZdoStrings[(poleZdo, RailZdoVars.RailPoleId)] = "pole_1";
    ZdoStrings[(poleZdo, RailZdoVars.RailPoleLineId)] = "line_a";
    InvokePrivate(Controller, "HandleZdoLoadedOrDeserialized", poleZdo);
    Assert.That(Controller.Simulation.PylonTowers.ContainsKey("pole_1"), Is.True);
    Assert.That(Controller.Simulation.PylonTowers["pole_1"].AssignedLineId, Is.EqualTo("line_a"));

    // Updating pole position + syncing assigned line back to ZDO when ZDO differs
    ZdoPositions[poleZdo] = new Vector3(25f, 0f, 0f);
    ZdoStrings[(poleZdo, RailZdoVars.RailPoleLineId)] = string.Empty;
    InvokePrivate(Controller, "HandleZdoLoadedOrDeserialized", poleZdo);
    Assert.That(Controller.Simulation.PylonTowers["pole_1"].Position, Is.EqualTo(new Vector3(25f, 0f, 0f)));
    Assert.That(ZdoStrings[(poleZdo, RailZdoVars.RailPoleLineId)], Is.EqualTo("line_a"));
    Assert.That(ZdoOwner[poleZdo], Is.True);

    // Station with empty name gets auto-named and attaches nearby unconnected car
    var carUid = new ZDOID(20, 2);
    var carZdo = CreateFakeZdo(carUid, StableHash(PrefabNames.RailVehicle), new Vector3(50f, 0f, 0f), isOwner: false);
    ZdoHashInts[(carZdo, VehicleZdoVars.MBPieceCount)] = 5;
    ZdoStrings[(carZdo, RailZdoVars.RailCarSubscribedNetworkId)] = "net_1";
    var schedule = new RailPlatformSchedule { Enabled = true };
    schedule.Stops.Add(new RailScheduleStop { StationId = "st_auto" });
    ZdoStrings[(carZdo, RailZdoVars.RailCarSchedule)] = RailScheduleSerializer.SerializeSchedule(schedule, null, false);
    ZdoBools[(carZdo, RailZdoVars.RailCarScheduleEnabled)] = true;
    ZdoStrings[(carZdo, RailZdoVars.RailCarTripState)] = "{invalid json";

    InvokePrivate(Controller, "HandleZdoLoadedOrDeserialized", carZdo);
    var expectedCarId = RailCarZdoSyncHelper.ResolveCarId(string.Empty, carUid.UserID, carUid.ID);
    Assert.That(Controller.Simulation.Cars.ContainsKey(expectedCarId), Is.True);
    Assert.That(Controller.Simulation.Cars[expectedCarId].SubscribedNetworkId, Is.EqualTo("net_1"));
    Assert.That(Controller.Simulation.Cars[expectedCarId].Schedule.Enabled, Is.True);
    Assert.That(ZdoStrings[(carZdo, RailZdoVars.RailCarId)], Is.EqualTo(expectedCarId));

    var stUid = new ZDOID(20, 3);
    var stZdo = CreateFakeZdo(stUid, StableHash(PrefabNames.VehicleStation), new Vector3(52f, 0f, 0f));
    ZdoStrings[(stZdo, RailZdoVars.RailStationId)] = "st_auto";
    InvokePrivate(Controller, "HandleZdoLoadedOrDeserialized", stZdo);
    Assert.That(Controller.Simulation.Graph.Stations.ContainsKey("st_auto"), Is.True);
    Assert.That(ZdoStrings[(stZdo, RailZdoVars.RailStationName)], Is.Not.Empty);
  }

  [Test]
  public void HandleZdoReset_RemovesPoleStationAndCar()
  {
    var poleUid = new ZDOID(21, 1);
    var poleZdo = CreateFakeZdo(poleUid, StableHash(RailPrefabNames.RailRelaySpire), new Vector3(5f, 0f, 0f));
    var poleId = $"pole_{poleUid.UserID}_{poleUid.ID}";
    Controller.Simulation.RegisterOrUpdatePylonTower(new RailPylonTowerData(poleId, new Vector3(5f, 0f, 0f), string.Empty));
    GetPrivateDict<string, ZDOID>(Controller, "_poleZdoIds")[poleId] = poleUid;

    var stUid = new ZDOID(21, 2);
    var stZdo = CreateFakeZdo(stUid, StableHash(PrefabNames.VehicleStation), Vector3.zero);
    var stId = $"station_{stUid.UserID}_{stUid.ID}";
    Controller.Simulation.Graph.AddOrUpdateStation(new VehicleStationData(stId, "S", Vector3.zero, 0f, "", "default", Vector3.zero), out _);
    GetPrivateDict<string, ZDOID>(Controller, "_stationZdoIds")[stId] = stUid;

    var carUid = new ZDOID(21, 3);
    var carZdo = CreateFakeZdo(carUid, StableHash(PrefabNames.RailVehicle), Vector3.zero);
    var carId = RailCarZdoSyncHelper.ResolveCarId(string.Empty, carUid.UserID, carUid.ID);
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = carId });
    GetPrivateDict<string, ZDOID>(Controller, "_carZdoIds")[carId] = carUid;

    var unknownZdo = CreateFakeZdo(new ZDOID(21, 4), 999999);
    InvokePrivate(Controller, "HandleZdoReset", new object?[] { null });
    InvokePrivate(Controller, "HandleZdoReset", unknownZdo);

    InvokePrivate(Controller, "HandleZdoReset", poleZdo);
    InvokePrivate(Controller, "HandleZdoReset", stZdo);
    InvokePrivate(Controller, "HandleZdoReset", carZdo);

    Assert.That(Controller.Simulation.PylonTowers.ContainsKey(poleId), Is.False);
    Assert.That(Controller.Simulation.Graph.Stations.ContainsKey(stId), Is.False);
    Assert.That(Controller.Simulation.Cars.ContainsKey(carId), Is.False);
  }

  [Test]
  public void Server_ScanZdoWatcherForRailZdos_RestoresStationsLinesPlatformsAndPrunesStale()
  {
    Controller.Simulation.Graph.MinPylonTowersPerLine = 0;

    var stAUid = new ZDOID(22, 1);
    var stAZdo = CreateFakeZdo(stAUid, StableHash(PrefabNames.VehicleStation), Vector3.zero);
    ZdoStrings[(stAZdo, RailZdoVars.RailStationId)] = "st_a";
    ZdoStrings[(stAZdo, RailZdoVars.RailStationName)] = "Alpha";

    var stBUid = new ZDOID(22, 2);
    var stBZdo = CreateFakeZdo(stBUid, StableHash(PrefabNames.VehicleStation), new Vector3(40f, 0f, 0f));
    ZdoStrings[(stBZdo, RailZdoVars.RailStationId)] = "st_b";
    ZdoStrings[(stBZdo, RailZdoVars.RailStationName)] = "Beta";

    var savedLines = new List<RailLineData>
    {
      new() { LineId = "line_ab", StationAId = "st_a", StationBId = "st_b", PylonTowers = new List<Vector3>() }
    };
    ZdoStrings[(stAZdo, RailZdoVars.RailStationLines)] = RailJsonSerializer.Serialize(savedLines, false);

    // Stale station that has no backing ZDO should be pruned
    Controller.Simulation.Graph.AddOrUpdateStation(new VehicleStationData("st_stale", "Stale", Vector3.one, 0f, "", "default", Vector3.zero), out _);

    InvokePrivate(Controller, "Server_ScanZdoWatcherForRailZdos");

    Assert.That(Controller.Simulation.Graph.Stations.ContainsKey("st_a"), Is.True);
    Assert.That(Controller.Simulation.Graph.Stations.ContainsKey("st_b"), Is.True);
    Assert.That(Controller.Simulation.Graph.Stations.ContainsKey("st_stale"), Is.False);
    Assert.That(Controller.Simulation.Graph.Lines.ContainsKey("line_ab"), Is.True);
  }

  [Test]
  public void Client_ApplySnapshot_UpdatesSimulationAndInvokesEvents()
  {
    var snapshot = new RailNetworkSnapshot
    {
      Stations = new List<VehicleStationData>
      {
        new("st_snap", "SnapStation", Vector3.zero, 0f, "", "default", Vector3.zero)
      },
      PylonTowers = new List<RailPylonTowerData>
      {
        new("pole_snap", new Vector3(10f, 0f, 0f), "line_snap")
      }
    };

    var topoCount = 0;
    var netCount = 0;
    Controller.OnTopologyChanged += () => topoCount++;
    Controller.OnNetworkChanged += () => netCount++;

    Controller.Client_ApplySnapshot(snapshot);

    Assert.That(Controller.Simulation.Graph.Stations.ContainsKey("st_snap"), Is.True);
    Assert.That(Controller.Simulation.PylonTowers.ContainsKey("pole_snap"), Is.True);
    Assert.That(topoCount, Is.EqualTo(1));
    Assert.That(netCount, Is.EqualTo(1));
  }

  [Test]
  public void Update_RunsServerTickScanAndPowerRefresh()
  {
    // Non-server is no-op
    IsServer = false;
    Harness.StepUpdate(0.5f);
    Assert.That(BroadcastedSnapshots, Is.Empty);

    // Server initializes, ticks, broadcasts when dirty, and runs power refresh
    IsServer = true;
    Controller.Simulation.IsDirty = true;
    Harness.StepUpdate(0.5f);
    Assert.That(Controller.Simulation.IsDirty, Is.False);
    Assert.That(BroadcastedSnapshots, Is.Not.Empty);

    // Advance past TripStatePersistInterval and power link refresh interval
    BroadcastedSnapshots.Clear();
    Peers.Add(CreateFakePeer(5001L, isReady: true));
    Harness.StepUpdate(2.5f);
    Assert.That(BroadcastedSnapshots, Is.Not.Empty);
  }

  [Test]
  public void Server_TryReconcileSwivelDockState_NullSwivelReturnsFalse()
  {
    Assert.That(Controller.Server_TryReconcileSwivelDockState(null), Is.False);
  }

  [Test]
  public void Server_SyncRailZdo_CoversExistingPoleLineAdoptionUnknownPrefabAndValidTripRestore()
  {
    // Existing pole with empty AssignedLineId adopts zdoLineId
    var poleUid = new ZDOID(25, 1);
    var poleZdo = CreateFakeZdo(poleUid, StableHash(RailPrefabNames.RailRelaySpire), Vector3.zero);
    ZdoStrings[(poleZdo, RailZdoVars.RailPoleId)] = "pole_adopt";
    ZdoStrings[(poleZdo, RailZdoVars.RailPoleLineId)] = "line_adopted";
    Controller.Simulation.RegisterOrUpdatePylonTower(new RailPylonTowerData("pole_adopt", Vector3.zero, string.Empty));
    Assert.That((bool)InvokePrivate(Controller, "Server_SyncRailZdo", poleZdo)!, Is.True);
    Assert.That(Controller.Simulation.PylonTowers["pole_adopt"].AssignedLineId, Is.EqualTo("line_adopted"));

    // Unknown prefab returns false
    var unknownZdo = CreateFakeZdo(new ZDOID(25, 2), 123456789);
    Assert.That((bool)InvokePrivate(Controller, "Server_SyncRailZdo", unknownZdo)!, Is.False);

    // Valid trip state JSON restore on new platform ZDO + pass 3 in Server_ScanZdoWatcherForRailZdos
    var stUid = new ZDOID(25, 3);
    var stZdo = CreateFakeZdo(stUid, StableHash(PrefabNames.VehicleStation), Vector3.zero);
    ZdoStrings[(stZdo, RailZdoVars.RailStationId)] = "st_trip";
    ZdoStrings[(stZdo, RailZdoVars.RailStationName)] = "TripStation";

    var carUid = new ZDOID(25, 4);
    var carZdo = CreateFakeZdo(carUid, StableHash(PrefabNames.RailVehicle), Vector3.zero);
    ZdoStrings[(carZdo, RailZdoVars.RailCarId)] = "car_trip";
    ZdoStrings[(carZdo, RailZdoVars.RailCarTripState)] = RailJsonSerializer.Serialize(new RailCarTripPersistenceData
    {
      Status = RailCarStatus.Stopped,
      CurrentStationId = "st_trip"
    }, false);

    // Stale pole with no backing ZDO should be pruned by Server_PruneDestroyedEntities
    Controller.Simulation.RegisterOrUpdatePylonTower(new RailPylonTowerData("pole_stale", new Vector3(99f, 0f, 0f), string.Empty));

    InvokePrivate(Controller, "Server_ScanZdoWatcherForRailZdos");
    Assert.That(Controller.Simulation.Cars.ContainsKey("car_trip"), Is.True);
    Assert.That(Controller.Simulation.PylonTowers.ContainsKey("pole_stale"), Is.False);
  }

  [Test]
  public void Update_TelemetryOnlyChangeBroadcastsToConnectedPeersAndPeriodicTripPersist()
  {
    var carUid = new ZDOID(26, 1);
    var carZdo = CreateFakeZdo(carUid, StableHash(PrefabNames.RailVehicle), Vector3.zero);
    ZdoStrings[(carZdo, RailZdoVars.RailCarId)] = "car_tel";
    ZdoStrings[(carZdo, "vehicle_name")] = "TelCar";
    Controller.Server_InitializeFromZdos();

    Peers.Add(CreateFakePeer(6001L, isReady: true));
    // First update syncs peer and sets timers
    Harness.StepUpdate(0.3f);
    // Second update sets _nextPowerLinkRefresh = now + 2f
    Harness.StepUpdate(0.3f);
    BroadcastedSnapshots.Clear();

    // Mutate telemetry significantly without setting IsDirty
    Controller.Simulation.Cars["car_tel"].OnboardEitr = 400f;
    Harness.StepUpdate(2.5f);

    Assert.That(BroadcastedSnapshots, Is.Not.Empty);
  }

  [Test]
  public void HandleRailConfigSettingChanged_AppliesConfigToGraph()
  {
    Controller.Simulation.Graph.MinPylonTowersPerLine = 99;
    InvokePrivate(Controller, "HandleRailConfigSettingChanged", this, EventArgs.Empty);
    Assert.That(Controller.Simulation.Graph.MinPylonTowersPerLine, Is.Not.EqualTo(99));
  }
}
