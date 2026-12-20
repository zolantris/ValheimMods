using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.Shared;

namespace ValheimVehicles.RPC;

public enum RailControlAction
{
  Stop = 0,
  Resume = 1,
  ContinueNext = 2
}

public static class RailSystemRPC
{
  private static RPCEntity _syncSnapshotRpc = null!;
  private static RPCEntity _requestFullSyncRpc = null!;
  private static RPCEntity _requestDispatchRpc = null!;
  private static RPCEntity _requestControlRpc = null!;
  private static RPCEntity _requestAddOrUpdateLineRpc = null!;
  private static RPCEntity _requestRemoveLineRpc = null!;
  private static RPCEntity _requestRenameStationRpc = null!;
  private static RPCEntity _requestRenameCarRpc = null!;
  private static RPCEntity _requestAddWoodFuelRpc = null!;
  private static RPCEntity _requestRegisterCarRpc = null!;
  private static RPCEntity _requestDockCarRpc = null!;
  private static RPCEntity _requestUpdateCarSettingsRpc = null!;
  private static RPCEntity _requestUpdateCarAlignmentRpc = null!;
  private static RPCEntity _requestRemoveStationRpc = null!;
  private static RPCEntity _requestRemovePylonTowerRpc = null!;
  private static RPCEntity _requestSetStationNetworkRpc = null!;
  private static RPCEntity _requestSubscribeCarNetworkRpc = null!;
  private static RPCEntity _requestRegisterPylonTowerRpc = null!;
  private static RPCEntity _requestConnectUsingPolesRpc = null!;
  private static RPCEntity _requestAssignPoleLineRpc = null!;
  private static RPCEntity _requestUpdateStationDockOffsetRpc = null!;
  private static RPCEntity _requestUpdateStationDockYawOffsetRpc = null!;
  private static RPCEntity _requestUpdateCarDockOffsetRpc = null!;
  private static RPCEntity _requestRemoveCarRpc = null!;
  private static RPCEntity _requestUpdateCarScheduleRpc = null!;
  private static RPCEntity _requestSetCarScheduleEnabledRpc = null!;
  private static RPCEntity _requestRegisterStationRpc = null!;
  private static RPCEntity _requestUpdateCarBoundsRpc = null!;

  public static void RegisterAll()
  {
    _syncSnapshotRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_SyncSnapshot), RPC_Rail_SyncSnapshot);
    _requestFullSyncRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestFullSync), RPC_Rail_RequestFullSync);
    _requestDispatchRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestDispatch), RPC_Rail_RequestDispatch);
    _requestControlRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestControl), RPC_Rail_RequestControl);
    _requestAddOrUpdateLineRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestAddOrUpdateLine), RPC_Rail_RequestAddOrUpdateLine);
    _requestRemoveLineRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRemoveLine), RPC_Rail_RequestRemoveLine);
    _requestRenameStationRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRenameStation), RPC_Rail_RequestRenameStation);
    _requestRenameCarRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRenameCar), RPC_Rail_RequestRenameCar);
    _requestAddWoodFuelRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestAddWoodFuel), RPC_Rail_RequestAddWoodFuel);
    _requestRegisterCarRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRegisterCar), RPC_Rail_RequestRegisterCar);
    _requestDockCarRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestDockCarToStation), RPC_Rail_RequestDockCarToStation);
    _requestUpdateCarSettingsRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestUpdateCarSettings), RPC_Rail_RequestUpdateCarSettings);
    _requestUpdateCarAlignmentRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestUpdateCarAlignment), RPC_Rail_RequestUpdateCarAlignment);
    _requestRemoveStationRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRemoveStation), RPC_Rail_RequestRemoveStation);
    _requestRemovePylonTowerRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRemovePylonTower), RPC_Rail_RequestRemovePylonTower);
    _requestSetStationNetworkRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestSetStationNetwork), RPC_Rail_RequestSetStationNetwork);
    _requestSubscribeCarNetworkRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestSubscribeCarToNetwork), RPC_Rail_RequestSubscribeCarToNetwork);
    _requestRegisterPylonTowerRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRegisterPylonTower), RPC_Rail_RequestRegisterPylonTower);
    _requestConnectUsingPolesRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestConnectUsingRegisteredPoles), RPC_Rail_RequestConnectUsingRegisteredPoles);
    _requestAssignPoleLineRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestAssignPylonTowerToLine), RPC_Rail_RequestAssignPylonTowerToLine);
    _requestUpdateStationDockOffsetRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestUpdateStationDockOffset), RPC_Rail_RequestUpdateStationDockOffset);
    _requestUpdateStationDockYawOffsetRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestUpdateStationDockYawOffset), RPC_Rail_RequestUpdateStationDockYawOffset);
    _requestUpdateCarDockOffsetRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestUpdateCarDockOffset), RPC_Rail_RequestUpdateCarDockOffset);
    _requestRemoveCarRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRemoveCar), RPC_Rail_RequestRemoveCar);
    _requestUpdateCarScheduleRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestUpdateCarSchedule), RPC_Rail_RequestUpdateCarSchedule);
    _requestSetCarScheduleEnabledRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestSetCarScheduleEnabled), RPC_Rail_RequestSetCarScheduleEnabled);
    _requestRegisterStationRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestRegisterStation), RPC_Rail_RequestRegisterStation);
    _requestUpdateCarBoundsRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestUpdateCarBounds), RPC_Rail_RequestUpdateCarBounds);
  }

  public static void BroadcastSnapshot(RailNetworkSnapshot snapshot, long targetPeer = ZRoutedRpc.Everybody)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var json = RailJsonSerializer.Serialize(snapshot);
    var pkg = new ZPackage();
    pkg.Write(json);
    _syncSnapshotRpc.Send(targetPeer, pkg);
  }

  public static void RequestFullSync()
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    _requestFullSyncRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), new ZPackage());
  }

  public static void RequestDispatch(string carId, string targetStationId, bool isAutoDispatch)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    pkg.Write(targetStationId ?? string.Empty);
    pkg.Write(isAutoDispatch);
    _requestDispatchRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestControl(string carId, RailControlAction action)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    pkg.Write((int)action);
    _requestControlRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestAddOrUpdateLine(
    string lineId,
    string stationAId,
    string stationBId,
    IReadOnlyList<Vector3> pylonTowers,
    string colorHex = "",
    bool isRemoteBuilt = false,
    RailLineDirectionMode directionMode = RailLineDirectionMode.BiDirectional)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(lineId ?? string.Empty);
    pkg.Write(stationAId ?? string.Empty);
    pkg.Write(stationBId ?? string.Empty);
    pkg.Write(colorHex ?? string.Empty);
    pkg.Write(isRemoteBuilt);
    pkg.Write((int)directionMode);
    pkg.Write(pylonTowers?.Count ?? 0);
    if (pylonTowers != null)
    {
      for (var i = 0; i < pylonTowers.Count; i++)
      {
        pkg.Write(pylonTowers[i]);
      }
    }
    _requestAddOrUpdateLineRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRemoveLine(string lineId)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(lineId ?? string.Empty);
    _requestRemoveLineRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRenameStation(string stationId, string newName)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(stationId ?? string.Empty);
    pkg.Write(newName ?? string.Empty);
    _requestRenameStationRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRenameCar(string carId, string newName)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    pkg.Write(newName ?? string.Empty);
    _requestRenameCarRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestAddWoodFuel(string carId, string itemPrefabName, int count)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    pkg.Write(itemPrefabName ?? string.Empty);
    pkg.Write(count);
    _requestAddWoodFuelRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRegisterCar(RailCarState car)
  {
    if (car == null || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(RailJsonSerializer.Serialize(car));
    _requestRegisterCarRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestDockCarToStation(string carId, string stationId)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    pkg.Write(stationId ?? string.Empty);
    _requestDockCarRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestUpdateCarSettings(string carId, float heightOffset, bool useMinHeight, float minHeight, bool disableDamageColliders)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    pkg.Write(heightOffset);
    pkg.Write(useMinHeight);
    pkg.Write(minHeight);
    pkg.Write(disableDamageColliders);
    _requestUpdateCarSettingsRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestUpdateCarAlignment(string carId, float yawSmoothingSeconds, int alignMode)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    pkg.Write(yawSmoothingSeconds);
    pkg.Write(alignMode);
    _requestUpdateCarAlignmentRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  private static IEnumerator RPC_Rail_RequestUpdateCarAlignment(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var yawSmoothing = pkg.ReadSingle();
    var alignMode = pkg.ReadInt();
    RailNetworkController.EnsureInstance()?.Server_UpdateCarAlignment(carId, yawSmoothing, alignMode);
  }

  public static void RequestRemoveStation(string stationId)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(stationId ?? string.Empty);
    _requestRemoveStationRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRemovePylonTower(Vector3 polePosition)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(polePosition);
    _requestRemovePylonTowerRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestSetStationNetwork(string stationId, string railNetworkId)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(stationId ?? string.Empty);
    pkg.Write(railNetworkId ?? string.Empty);
    _requestSetStationNetworkRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestSubscribeCarToNetwork(string carId, string railNetworkId)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    pkg.Write(railNetworkId ?? string.Empty);
    _requestSubscribeCarNetworkRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRegisterPylonTower(RailPylonTowerData pole)
  {
    if (pole == null || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(RailJsonSerializer.Serialize(pole));
    _requestRegisterPylonTowerRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestConnectUsingRegisteredPoles(
    string lineId,
    string stationAId,
    string stationBId,
    RailLineDirectionMode directionMode = RailLineDirectionMode.BiDirectional)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(lineId ?? string.Empty);
    pkg.Write(stationAId ?? string.Empty);
    pkg.Write(stationBId ?? string.Empty);
    pkg.Write((int)directionMode);
    _requestConnectUsingPolesRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestAssignPylonTowerToLine(string poleId, string lineId)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(poleId ?? string.Empty);
    pkg.Write(lineId ?? string.Empty);
    _requestAssignPoleLineRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestUpdateStationDockOffset(string stationId, Vector3 dockOffset)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(stationId ?? string.Empty);
    pkg.Write(dockOffset);
    _requestUpdateStationDockOffsetRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestUpdateStationDockYawOffset(string stationId, float dockYawOffsetDegrees)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(stationId ?? string.Empty);
    pkg.Write(dockYawOffsetDegrees);
    _requestUpdateStationDockYawOffsetRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRemoveCar(string carId)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId ?? string.Empty);
    _requestRemoveCarRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestRegisterStation(VehicleStationData station)
  {
    if (station == null || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(RailJsonSerializer.Serialize(station));
    _requestRegisterStationRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestUpdateCarBounds(
    string carId,
    float width,
    float height,
    float length,
    float minY,
    Vector3 hullReference,
    Vector3 hullFront,
    Vector3 hullRear)
  {
    if (string.IsNullOrEmpty(carId) || ZNet.instance == null || ZRoutedRpc.instance == null) return;
    var pkg = new ZPackage();
    pkg.Write(carId);
    pkg.Write(width);
    pkg.Write(height);
    pkg.Write(length);
    pkg.Write(minY);
    pkg.Write(hullReference);
    pkg.Write(hullFront);
    pkg.Write(hullRear);
    _requestUpdateCarBoundsRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  private static IEnumerator RPC_Rail_SyncSnapshot(long sender, ZPackage pkg)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var json = pkg.ReadString();
    if (string.IsNullOrEmpty(json)) yield break;

    try
    {
      var snapshot = RailJsonSerializer.Deserialize<RailNetworkSnapshot>(json);
      RailNetworkController.EnsureInstance()?.Client_ApplySnapshot(snapshot);
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"[RailSystemRPC] Failed to deserialize rail snapshot: {e}");
    }
  }

  private static IEnumerator RPC_Rail_RequestFullSync(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) yield break;
    BroadcastSnapshot(controller.Simulation.ExportSnapshot(), sender);
  }

  private static IEnumerator RPC_Rail_RequestDispatch(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var targetStationId = pkg.ReadString();
    var isAutoDispatch = pkg.ReadBool();

    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) yield break;
    controller.Server_DispatchCar(carId, targetStationId, isAutoDispatch, out _);
  }

  private static IEnumerator RPC_Rail_RequestControl(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var action = (RailControlAction)pkg.ReadInt();

    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) yield break;
    controller.Server_HandleControlAction(carId, action, out _);
  }

  private static IEnumerator RPC_Rail_RequestAddOrUpdateLine(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var lineId = pkg.ReadString();
    var stationAId = pkg.ReadString();
    var stationBId = pkg.ReadString();
    var colorHex = pkg.ReadString();
    var isRemoteBuilt = pkg.ReadBool();
    var directionMode = (RailLineDirectionMode)pkg.ReadInt();
    var poleCount = pkg.ReadInt();
    var poles = new List<Vector3>(Mathf.Max(0, poleCount));
    for (var i = 0; i < poleCount; i++)
    {
      poles.Add(pkg.ReadVector3());
    }

    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) yield break;
    controller.Server_AddOrUpdateLine(lineId, stationAId, stationBId, poles, out _, colorHex, isRemoteBuilt, directionMode);
  }

  private static IEnumerator RPC_Rail_RequestRemoveLine(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var lineId = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_RemoveLine(lineId);
  }

  private static IEnumerator RPC_Rail_RequestRenameStation(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var stationId = pkg.ReadString();
    var newName = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_RenameStation(stationId, newName);
  }

  private static IEnumerator RPC_Rail_RequestRenameCar(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var newName = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_RenameCar(carId, newName);
  }

  private static IEnumerator RPC_Rail_RequestAddWoodFuel(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var itemPrefabName = pkg.ReadString();
    var count = pkg.ReadInt();
    RailNetworkController.EnsureInstance()?.Server_AddWoodFuel(carId, itemPrefabName, count);
  }

  private static IEnumerator RPC_Rail_RequestRegisterCar(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var json = pkg.ReadString();
    if (string.IsNullOrEmpty(json)) yield break;

    try
    {
      var car = RailJsonSerializer.Deserialize<RailCarState>(json);
      if (car != null)
      {
        RailNetworkController.EnsureInstance()?.Server_RegisterCar(car);
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"[RailSystemRPC] Failed to deserialize rail car registration: {e}");
    }
  }

  private static IEnumerator RPC_Rail_RequestRegisterStation(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var json = pkg.ReadString();
    if (string.IsNullOrEmpty(json)) yield break;

    try
    {
      var station = RailJsonSerializer.Deserialize<VehicleStationData>(json);
      if (station != null)
      {
        RailNetworkController.EnsureInstance()?.Server_RegisterStationOrSyncPeer(station, sender);
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"[RailSystemRPC] Failed to deserialize rail station registration: {e}");
    }
  }

  private static IEnumerator RPC_Rail_RequestUpdateCarBounds(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var width = pkg.ReadSingle();
    var height = pkg.ReadSingle();
    var length = pkg.ReadSingle();
    var minY = pkg.ReadSingle();
    var hullReference = pkg.ReadVector3();
    var hullFront = pkg.ReadVector3();
    var hullRear = pkg.ReadVector3();

    RailNetworkController.EnsureInstance()?.Server_UpdateCarBounds(
      carId,
      width,
      height,
      length,
      minY,
      hullReference,
      hullFront,
      hullRear);
  }

  private static IEnumerator RPC_Rail_RequestDockCarToStation(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var stationId = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_DockCarToStation(carId, stationId);
  }

  private static IEnumerator RPC_Rail_RequestUpdateCarSettings(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var heightOffset = pkg.ReadSingle();
    var useMinHeight = pkg.ReadBool();
    var minHeight = pkg.ReadSingle();
    var disableDamageColliders = pkg.ReadBool();
    RailNetworkController.EnsureInstance()?.Server_UpdateCarSettings(carId, heightOffset, useMinHeight, minHeight, disableDamageColliders);
  }

  private static IEnumerator RPC_Rail_RequestRemoveStation(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var stationId = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_RemoveStation(stationId);
  }

  private static IEnumerator RPC_Rail_RequestRemovePylonTower(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var pos = pkg.ReadVector3();
    RailNetworkController.EnsureInstance()?.Server_RemovePylonTowerAt(pos);
  }

  private static IEnumerator RPC_Rail_RequestSetStationNetwork(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var stationId = pkg.ReadString();
    var netId = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_SetStationNetwork(stationId, netId);
  }

  private static IEnumerator RPC_Rail_RequestSubscribeCarToNetwork(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var netId = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_SubscribeCarToNetwork(carId, netId);
  }

  private static IEnumerator RPC_Rail_RequestRegisterPylonTower(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var json = pkg.ReadString();
    if (string.IsNullOrEmpty(json)) yield break;

    try
    {
      var pole = RailJsonSerializer.Deserialize<RailPylonTowerData>(json);
      if (pole != null)
      {
        RailNetworkController.EnsureInstance()?.Server_RegisterPylonTower(pole);
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"[RailSystemRPC] Failed to deserialize pylon tower registration: {e}");
    }
  }

  private static IEnumerator RPC_Rail_RequestConnectUsingRegisteredPoles(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var lineId = pkg.ReadString();
    var stationAId = pkg.ReadString();
    var stationBId = pkg.ReadString();
    var directionMode = (RailLineDirectionMode)pkg.ReadInt();
    RailNetworkController.EnsureInstance()?.Server_ConnectUsingRegisteredPoles(lineId, stationAId, stationBId, out _, directionMode);
  }

  private static IEnumerator RPC_Rail_RequestAssignPylonTowerToLine(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var poleId = pkg.ReadString();
    var lineId = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_AssignPylonTowerToLine(poleId, lineId, out _);
  }

  private static IEnumerator RPC_Rail_RequestUpdateStationDockOffset(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var stationId = pkg.ReadString();
    var dockOffset = pkg.ReadVector3();
    RailNetworkController.EnsureInstance()?.Server_UpdateStationDockOffset(stationId, dockOffset);
  }

  private static IEnumerator RPC_Rail_RequestUpdateStationDockYawOffset(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var stationId = pkg.ReadString();
    var dockYawOffsetDegrees = pkg.ReadSingle();
    RailNetworkController.EnsureInstance()?.Server_UpdateStationDockYawOffset(stationId, dockYawOffsetDegrees);
  }

  public static void RequestUpdateCarDockOffset(string carId, Vector3 dockOffset)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    if (string.IsNullOrWhiteSpace(carId)) return;
    var pkg = new ZPackage();
    pkg.Write(carId);
    pkg.Write(dockOffset);
    _requestUpdateCarDockOffsetRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  private static IEnumerator RPC_Rail_RequestUpdateCarDockOffset(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var dockOffset = pkg.ReadVector3();
    RailNetworkController.EnsureInstance()?.Server_UpdateCarDockOffset(carId, dockOffset);
  }

  public static void RequestUpdateCarSchedule(string carId, RailPlatformSchedule schedule)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    if (string.IsNullOrWhiteSpace(carId) || schedule == null) return;
    var json = RailJsonSerializer.Serialize(schedule);
    var pkg = new ZPackage();
    pkg.Write(carId);
    pkg.Write(json);
    _requestUpdateCarScheduleRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void RequestSetCarScheduleEnabled(string carId, bool enabled)
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
    if (string.IsNullOrWhiteSpace(carId)) return;
    var pkg = new ZPackage();
    pkg.Write(carId);
    pkg.Write(enabled);
    _requestSetCarScheduleEnabledRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  private static IEnumerator RPC_Rail_RequestRemoveCar(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    RailNetworkController.EnsureInstance()?.Server_RemoveCar(carId);
  }

  private static IEnumerator RPC_Rail_RequestUpdateCarSchedule(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var json = pkg.ReadString();
    var schedule = RailJsonSerializer.Deserialize<RailPlatformSchedule>(json);
    if (schedule != null)
    {
      RailNetworkController.EnsureInstance()?.Server_UpdateCarSchedule(carId, schedule);
    }
  }

  private static IEnumerator RPC_Rail_RequestSetCarScheduleEnabled(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var carId = pkg.ReadString();
    var enabled = pkg.ReadBool();
    RailNetworkController.EnsureInstance()?.Server_SetCarScheduleEnabled(carId, enabled);
  }
}
