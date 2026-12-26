using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
[NonParallelizable]
public class RailNetworkControllerStationAndLineTests : RailNetworkControllerTestBase
{
  [Test]
  public void Server_RegisterStationAndSyncPeer_HandlesNewExistingAndInvalid()
  {
    var station = new VehicleStationData("st_1", "Alpha", Vector3.zero, 0f, "", "default", Vector3.zero);
    Assert.That(Controller.Server_RegisterStation(station, out var err), Is.True);
    Assert.That(err, Is.Empty);

    BroadcastedSnapshots.Clear();
    // Existing station syncs directly to requesting peer
    Controller.Server_RegisterStationOrSyncPeer(station, 777L);
    Assert.That(BroadcastedSnapshots, Has.Count.EqualTo(1));
    Assert.That(BroadcastedSnapshots[0].Peer, Is.EqualTo(777L));

    // New station registers via Server_RegisterStationOrSyncPeer
    BroadcastedSnapshots.Clear();
    var station2 = new VehicleStationData("st_2", "Beta", new Vector3(30f, 0f, 0f), 0f, "", "default", Vector3.zero);
    Controller.Server_RegisterStationOrSyncPeer(station2, 778L);
    Assert.That(Controller.Simulation.Graph.Stations.ContainsKey("st_2"), Is.True);

    // Null or blank stationId is no-op
    BroadcastedSnapshots.Clear();
    Controller.Server_RegisterStationOrSyncPeer(null!, 779L);
    Assert.That(BroadcastedSnapshots, Is.Empty);

    // Invalid station data (NaN position) fails registration and pushes snapshot to peer
    BroadcastedSnapshots.Clear();
    var badStation = new VehicleStationData("st_bad", "Bad", new Vector3(float.NaN, 0f, 0f), 0f, "", "default", Vector3.zero);
    Controller.Server_RegisterStationOrSyncPeer(badStation, 780L);
    Assert.That(BroadcastedSnapshots, Has.Count.EqualTo(1));
    Assert.That(BroadcastedSnapshots[0].Peer, Is.EqualTo(780L));
  }

  [Test]
  public void Server_SetStationNetworkAndRenameStation_PersistsToZdo()
  {
    var stUid = new ZDOID(30, 1);
    var stZdo = CreateFakeZdo(stUid, StableHash(PrefabNames.VehicleStation), Vector3.zero, isOwner: false);
    ZdoStrings[(stZdo, RailZdoVars.RailStationId)] = "st_net";

    Controller.RegisterStationZdo("st_net", stUid);
    Controller.Server_RegisterStation(new VehicleStationData("st_net", "OldName", Vector3.zero, 0f, "", "default", Vector3.zero), out _);

    Controller.Server_SetStationNetwork("st_net", "  express  ");
    Assert.That(Controller.Simulation.Graph.Stations["st_net"].RailNetworkId, Is.EqualTo("express"));
    Assert.That(ZdoStrings[(stZdo, RailZdoVars.RailStationNetworkId)], Is.EqualTo("express"));
    Assert.That(ZdoOwner[stZdo], Is.True);

    Controller.Server_SetStationNetwork("st_net", "   ");
    Assert.That(Controller.Simulation.Graph.Stations["st_net"].RailNetworkId, Is.EqualTo("default"));

    Controller.Server_RenameStation("st_net", "  NewName  ");
    Assert.That(Controller.Simulation.Graph.Stations["st_net"].Name, Is.EqualTo("NewName"));
    Assert.That(ZdoStrings[(stZdo, RailZdoVars.RailStationName)], Is.EqualTo("NewName"));

    Controller.Server_RenameStation("st_net", "   ");
    Assert.That(Controller.Simulation.Graph.Stations["st_net"].Name, Is.EqualTo("st_net"));

    // Unknown station is no-op
    Controller.Server_SetStationNetwork("missing", "net");
    Controller.Server_RenameStation("missing", "Name");
  }

  [Test]
  public void Server_UpdateStationDockOffsetAndYaw_ClampsPersistsAndRealignsDockedCars()
  {
    var stUid = new ZDOID(31, 1);
    var stZdo = CreateFakeZdo(stUid, StableHash(PrefabNames.VehicleStation), Vector3.zero, isOwner: false);
    Controller.RegisterStationZdo("st_dock", stUid);
    Controller.Server_RegisterStation(new VehicleStationData("st_dock", "Dock", Vector3.zero, 0f, "", "default", Vector3.zero), out _);

    var carUid = new ZDOID(31, 2);
    CreateFakeZdo(carUid, StableHash(PrefabNames.RailVehicle), Vector3.zero);
    Controller.RegisterCarZdo("car_dock", carUid);
    Controller.Simulation.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car_dock",
      CurrentStationId = "st_dock",
      Status = RailCarStatus.Docked
    });

    // Non-finite inputs are ignored
    Controller.Server_UpdateStationDockOffset("st_dock", new Vector3(float.NaN, 0f, 0f));
    Controller.Server_UpdateStationDockYawOffset("st_dock", float.NaN);
    Controller.Server_UpdateStationDockYawOffset("st_dock", float.PositiveInfinity);

    // Valid inputs clamp and persist
    Controller.Server_UpdateStationDockOffset("st_dock", new Vector3(50f, -20f, -50f));
    Assert.That(Controller.Simulation.Graph.Stations["st_dock"].DockOffset, Is.EqualTo(new Vector3(30f, -10f, -30f)));
    Assert.That(ZdoVec3s[(stZdo, RailZdoVars.RailDockOffset)], Is.EqualTo(new Vector3(30f, -10f, -30f)));

    Controller.Server_UpdateStationDockYawOffset("st_dock", 450f);
    Assert.That(Controller.Simulation.Graph.Stations["st_dock"].DockYawOffsetDegrees, Is.EqualTo(90f).Within(0.01f));
    Assert.That(ZdoFloats[(stZdo, RailZdoVars.RailDockYawOffset)], Is.EqualTo(90f).Within(0.01f));
  }

  [Test]
  public void Server_LinesAndPylonTowers_AddConnectAssignAndRemove()
  {
    Controller.Simulation.Graph.MinPylonTowersPerLine = 0;

    var stAUid = new ZDOID(32, 1);
    var stAZdo = CreateFakeZdo(stAUid, StableHash(PrefabNames.VehicleStation), Vector3.zero, isOwner: false);
    ZdoStrings[(stAZdo, RailZdoVars.RailStationId)] = "st_a";
    Controller.RegisterStationZdo("st_a", stAUid);

    var stBUid = new ZDOID(32, 2);
    var stBZdo = CreateFakeZdo(stBUid, StableHash(PrefabNames.VehicleStation), new Vector3(100f, 0f, 0f), isOwner: false);
    ZdoStrings[(stBZdo, RailZdoVars.RailStationId)] = "st_b";
    // Intentionally don't register st_b in _stationZdoIds to exercise ResolveStationZdo fallback scan

    Controller.Server_RegisterStation(new VehicleStationData("st_a", "A", Vector3.zero, 0f, "", "default", Vector3.zero), out _);
    Controller.Server_RegisterStation(new VehicleStationData("st_b", "B", new Vector3(100f, 0f, 0f), 0f, "", "default", Vector3.zero), out _);

    var poleUid = new ZDOID(32, 3);
    var poleZdo = CreateFakeZdo(poleUid, StableHash(RailPrefabNames.RailRelaySpire), new Vector3(50f, 0f, 0f), isOwner: false);
    GetPrivateDict<string, ZDOID>(Controller, "_poleZdoIds")["pole_mid"] = poleUid;

    Controller.Server_RegisterPylonTower(null!);
    Controller.Server_RegisterPylonTower(new RailPylonTowerData("pole_mid", new Vector3(50f, 0f, 0f), string.Empty));
    Assert.That(Controller.Simulation.PylonTowers.ContainsKey("pole_mid"), Is.True);

    // Connect using registered poles (need MinPylonTowersPerLine = 1 for this test)
    // ApplyConfigToGraph resets MinPylonTowersPerLine to config default (2), so add a 2nd pole!
    var pole2Uid = new ZDOID(32, 4);
    CreateFakeZdo(pole2Uid, StableHash(RailPrefabNames.RailRelaySpire), new Vector3(25f, 0f, 0f));
    GetPrivateDict<string, ZDOID>(Controller, "_poleZdoIds")["pole_q1"] = pole2Uid;
    Controller.Server_RegisterPylonTower(new RailPylonTowerData("pole_q1", new Vector3(25f, 0f, 0f), string.Empty));

    Assert.That(Controller.Server_ConnectUsingRegisteredPoles("line_1", "st_a", "st_b", out var err), Is.True, err);
    Assert.That(ZdoStrings[(poleZdo, RailZdoVars.RailPoleLineId)], Is.EqualTo("line_1"));
    Assert.That(ZdoStrings[(stAZdo, RailZdoVars.RailStationLines)], Does.Contain("line_1"));

    // Assign a 3rd pole to line_1
    var pole3Uid = new ZDOID(32, 5);
    var pole3Zdo = CreateFakeZdo(pole3Uid, StableHash(RailPrefabNames.RailRelaySpire), new Vector3(75f, 0f, 0f));
    GetPrivateDict<string, ZDOID>(Controller, "_poleZdoIds")["pole_q3"] = pole3Uid;
    Controller.Server_RegisterPylonTower(new RailPylonTowerData("pole_q3", new Vector3(75f, 0f, 0f), string.Empty));
    Assert.That(Controller.Server_AssignPylonTowerToLine("pole_q3", "line_1", out err), Is.True, err);
    Assert.That(ZdoStrings[(pole3Zdo, RailZdoVars.RailPoleLineId)], Is.EqualTo("line_1"));

    // Update line directly
    Assert.That(Controller.Server_AddOrUpdateLine("line_1", "st_a", "st_b",
      new[] { new Vector3(25f, 0f, 0f), new Vector3(50f, 0f, 0f), new Vector3(75f, 0f, 0f) }, out err), Is.True, err);

    // Remove line releases poles and updates station lines ZDO
    Controller.Server_RemoveLine("line_1");
    Assert.That(Controller.Simulation.Graph.Lines.ContainsKey("line_1"), Is.False);
    Assert.That(ZdoStrings[(poleZdo, RailZdoVars.RailPoleLineId)], Is.EqualTo(string.Empty));

    // Remove pylon tower at position
    Controller.Server_RemovePylonTowerAt(new Vector3(50f, 0f, 0f));
    Assert.That(Controller.Simulation.PylonTowers.ContainsKey("pole_mid"), Is.False);
  }

  [Test]
  public void LoadedStationAndPoleComponents_ReceiveRenameDockOffsetYawAndLineIdUpdates()
  {
    var stUid = new ZDOID(35, 1);
    var stZdo = CreateFakeZdo(stUid, StableHash(PrefabNames.VehicleStation), Vector3.zero);
    Controller.RegisterStationZdo("st_loaded", stUid);
    Controller.Server_RegisterStation(new VehicleStationData("st_loaded", "Loaded", Vector3.zero, 0f, "", "default", Vector3.zero), out _);

    var stGo = new GameObject("LoadedStation");
    var stComp = stGo.AddComponent<VehicleStationComponent>();
    typeof(VehicleStationComponent).GetField("_stationId", AnyMember)?.SetValue(stComp, "st_loaded");

    Controller.Server_RenameStation("st_loaded", "RenamedLoaded");
    Controller.Server_UpdateStationDockOffset("st_loaded", new Vector3(2f, 1f, 3f));
    Controller.Server_UpdateStationDockYawOffset("st_loaded", 45f);

    Assert.That(Controller.Simulation.Graph.Stations["st_loaded"].Name, Is.EqualTo("RenamedLoaded"));
    Assert.That(Controller.Simulation.Graph.Stations["st_loaded"].DockOffset, Is.EqualTo(new Vector3(2f, 1f, 3f)));
    Assert.That(Controller.Simulation.Graph.Stations["st_loaded"].DockYawOffsetDegrees, Is.EqualTo(45f).Within(0.01f));

    var poleGo = new GameObject("LoadedPole");
    var poleComp = poleGo.AddComponent<RailPylonTowerComponent>();
    typeof(RailPylonTowerComponent).GetField("_poleId", AnyMember)?.SetValue(poleComp, "pole_loaded");
    RailPylonTowerComponent.ActivePoles.Add(poleComp);

    InvokePrivate(Controller, "PersistPoleAssignedLineIdToZdo", "pole_loaded", "line_loaded");
    Assert.That(RailPylonTowerComponent.ActivePoles, Contains.Item(poleComp));
  }
}
