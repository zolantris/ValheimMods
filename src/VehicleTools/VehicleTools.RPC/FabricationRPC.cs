using System;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.SharedScripts.Fabrication;
using Zolantris.ModUtils;

namespace ValheimVehicles.RPC;

public static class FabricationRPC
{
  private static RPCEntity _requestPinBlueprintRpc = null!;
  private static RPCEntity _requestUnpinBlueprintRpc = null!;
  private static RPCEntity _requestStartBuildRpc = null!;
  private static RPCEntity _requestStartScrapRpc = null!;
  private static RPCEntity _requestSetBuildZoneRpc = null!;
  private static RPCEntity _requestSetSpawnVehicleTypeRpc = null!;
  private static RPCEntity _requestSyncRpc = null!;
  private static RPCEntity _broadcastStateRpc = null!;
  private static RPCEntity _playPieceVfxRpc = null!;
  private static RPCEntity _requestChargeFromContainersRpc = null!;
  private static RPCEntity _requestChargeFromPlayerItemRpc = null!;
  private static RPCEntity _refundChargeItemRpc = null!;

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC registration glue.")]
  public static void RegisterAll()
  {
    _requestPinBlueprintRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestPinBlueprint), RPC_Fabrication_RequestPinBlueprint);
    _requestUnpinBlueprintRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestUnpinBlueprint), RPC_Fabrication_RequestUnpinBlueprint);
    _requestStartBuildRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestStartBuild), RPC_Fabrication_RequestStartBuild);
    _requestStartScrapRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestStartScrap), RPC_Fabrication_RequestStartScrap);
    _requestSetBuildZoneRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestSetBuildZone), RPC_Fabrication_RequestSetBuildZone);
    _requestSetSpawnVehicleTypeRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestSetSpawnVehicleType), RPC_Fabrication_RequestSetSpawnVehicleType);
    _requestSyncRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestSync), RPC_Fabrication_RequestSync);
    _broadcastStateRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_BroadcastState), RPC_Fabrication_BroadcastState);
    _playPieceVfxRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_PlayPieceVfx), RPC_Fabrication_PlayPieceVfx);
    _requestChargeFromContainersRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestChargeFromContainers), RPC_Fabrication_RequestChargeFromContainers);
    _requestChargeFromPlayerItemRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RequestChargeFromPlayerItem), RPC_Fabrication_RequestChargeFromPlayerItem);
    _refundChargeItemRpc = RPCManager.RegisterRPC(
      nameof(RPC_Fabrication_RefundChargeItem), RPC_Fabrication_RefundChargeItem);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestPinBlueprint(string stationId, string rawBlueprintJson)
  {
    if (string.IsNullOrWhiteSpace(stationId) || string.IsNullOrWhiteSpace(rawBlueprintJson))
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleFabricationController.Server_PinBlueprint(stationId, rawBlueprintJson);
      return;
    }

    var compressed = FabricationPayloadCodec.CompressJson(rawBlueprintJson);
    var pkg = new ZPackage();
    pkg.Write(stationId);
    pkg.Write(compressed);
    _requestPinBlueprintRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestUnpinBlueprint(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleFabricationController.Server_UnpinBlueprint(stationId);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationId);
    _requestUnpinBlueprintRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestStartBuild(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleFabricationController.Server_StartFabrication(stationId, ZRoutedRpc.instance.GetServerPeerID());
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationId);
    _requestStartBuildRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestStartScrap(string stationId, int vehiclePersistentId)
  {
    if (string.IsNullOrWhiteSpace(stationId) || vehiclePersistentId == 0)
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleScrapController.Server_StartScrap(stationId, vehiclePersistentId);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationId);
    pkg.Write(vehiclePersistentId);
    _requestStartScrapRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestSetBuildZone(string stationId, float x, float y, float z, float yaw)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleFabricationController.Server_SetBuildZone(stationId, x, y, z, yaw);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationId);
    pkg.Write(x);
    pkg.Write(y);
    pkg.Write(z);
    pkg.Write(yaw);
    _requestSetBuildZoneRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestSetSpawnVehicleType(string stationId, SpawnVehicleTypeOverride vehicleType)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleFabricationController.Server_SetSpawnVehicleType(stationId, vehicleType);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationId);
    pkg.Write((int)vehicleType);
    _requestSetSpawnVehicleTypeRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestSync(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleFabricationController.Server_BroadcastStationState(stationId, ZRoutedRpc.Everybody);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationId);
    _requestSyncRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC server broadcast transport adapter.")]
  public static void BroadcastStationState(
    long targetPeer,
    StationFabricationSnapshot snapshot,
    byte[]? compressedBlueprintJson)
  {
    if (snapshot == null || _broadcastStateRpc == null)
    {
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(JsonConvert.SerializeObject(snapshot));
    pkg.Write(compressedBlueprintJson ?? Array.Empty<byte>());
    _broadcastStateRpc.Send(targetPeer, pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC VFX broadcast transport adapter.")]
  public static void BroadcastPieceLightningVfx(
    Vector3 stationOrigin,
    Vector3 startPos,
    Vector3 targetPos,
    float duration,
    ZDOID pieceZdoId = default)
  {
    if (_playPieceVfxRpc == null)
    {
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationOrigin);
    pkg.Write(startPos);
    pkg.Write(targetPos);
    pkg.Write(duration);
    pkg.Write(pieceZdoId);
    _playPieceVfxRpc.Send(ZRoutedRpc.Everybody, pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestPinBlueprint(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    try
    {
      var stationId = pkg.ReadString();
      var compressed = pkg.ReadByteArray();
      var json = FabricationPayloadCodec.DecompressJson(compressed);
      VehicleFabricationController.Server_PinBlueprint(stationId, json);
    }
    catch (Exception ex)
    {
      LoggerProvider.LogError($"[FabricationRPC] Failed to pin blueprint from peer {sender}: {ex.Message}");
    }

    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestUnpinBlueprint(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationId = pkg.ReadString();
    VehicleFabricationController.Server_UnpinBlueprint(stationId);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestStartBuild(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationId = pkg.ReadString();
    VehicleFabricationController.Server_StartFabrication(stationId, sender);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestStartScrap(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationId = pkg.ReadString();
    var vehiclePersistentId = pkg.ReadInt();
    VehicleScrapController.Server_StartScrap(stationId, vehiclePersistentId);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestSetBuildZone(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationId = pkg.ReadString();
    var x = pkg.ReadSingle();
    var y = pkg.ReadSingle();
    var z = pkg.ReadSingle();
    var yaw = pkg.ReadSingle();
    VehicleFabricationController.Server_SetBuildZone(stationId, x, y, z, yaw);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestSetSpawnVehicleType(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationId = pkg.ReadString();
    var vehicleType = (SpawnVehicleTypeOverride)pkg.ReadInt();
    VehicleFabricationController.Server_SetSpawnVehicleType(stationId, vehicleType);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestSync(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationId = pkg.ReadString();
    VehicleFabricationController.Server_BroadcastStationState(stationId, sender);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_BroadcastState(long sender, ZPackage pkg)
  {
    try
    {
      var snapshotJson = pkg.ReadString();
      var compressedBlueprint = pkg.ReadByteArray();
      var snapshot = JsonConvert.DeserializeObject<StationFabricationSnapshot>(snapshotJson);
      if (snapshot != null)
      {
        VehicleFabricationController.Client_ApplyBroadcastState(snapshot, compressedBlueprint);
      }
    }
    catch (Exception ex)
    {
      LoggerProvider.LogError($"[FabricationRPC] Failed to apply broadcast state: {ex.Message}");
    }

    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_PlayPieceVfx(long sender, ZPackage pkg)
  {
    // Avoid duplicating VFX on the server/host if it already renders the beam locally.
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationOrigin = pkg.ReadVector3();
    var startPos = pkg.ReadVector3();
    var targetPos = pkg.ReadVector3();
    var duration = Mathf.Clamp(pkg.ReadSingle(), 0.05f, 1.5f);
    var pieceZdoId = pkg.GetPos() < pkg.Size() ? pkg.ReadZDOID() : ZDOID.None;

    var runner = ValheimVehiclesPlugin.Instance;
    if (runner != null)
    {
      runner.StartCoroutine(VehicleScrapController.PlayClientLightningBeamCoroutine(stationOrigin, startPos, targetPos, duration));
      if (pieceZdoId != ZDOID.None)
      {
        runner.StartCoroutine(VehicleScrapController.PlayClientPieceFlyInCoroutine(pieceZdoId, startPos, targetPos, duration));
      }
    }

    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestChargeFromContainers(string stationId, int requestedCores)
  {
    if (string.IsNullOrWhiteSpace(stationId) || requestedCores <= 0)
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleFabricationController.Server_ChargeStationFromContainers(stationId, requestedCores);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationId);
    pkg.Write(requestedCores);
    _requestChargeFromContainersRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void RequestChargeFromPlayerItem(string stationId, int requestedCores)
  {
    if (string.IsNullOrWhiteSpace(stationId) || requestedCores <= 0)
    {
      return;
    }

    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      VehicleFabricationController.Server_ChargeStationFromPlayerItem(stationId, requestedCores, ZRoutedRpc.instance.GetServerPeerID());
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(stationId);
    pkg.Write(requestedCores);
    _requestChargeFromPlayerItemRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC client/server transport adapter.")]
  public static void SendRefundChargeItem(long targetPeer, string itemPrefabName, int count)
  {
    if (string.IsNullOrWhiteSpace(itemPrefabName) || count <= 0)
    {
      return;
    }

    if (ZNet.instance != null && targetPeer == ZRoutedRpc.instance.GetServerPeerID())
    {
      VehicleFabricationController.Client_RefundChargeItem(itemPrefabName, count);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(itemPrefabName);
    pkg.Write(count);
    _refundChargeItemRpc.Send(targetPeer, pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestChargeFromContainers(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationId = pkg.ReadString();
    var requestedCores = pkg.ReadInt();
    VehicleFabricationController.Server_ChargeStationFromContainers(stationId, requestedCores);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RequestChargeFromPlayerItem(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      yield break;
    }

    var stationId = pkg.ReadString();
    var requestedCores = pkg.ReadInt();
    VehicleFabricationController.Server_ChargeStationFromPlayerItem(stationId, requestedCores, sender);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC receive handler glue.")]
  private static IEnumerator RPC_Fabrication_RefundChargeItem(long sender, ZPackage pkg)
  {
    var itemPrefabName = pkg.ReadString();
    var count = pkg.ReadInt();
    VehicleFabricationController.Client_RefundChargeItem(itemPrefabName, count);
    yield break;
  }
}
