using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;
using Zolantris.Shared;

namespace ValheimVehicles.RPC;

/// <summary>
/// Server-authoritative vehicle deletion RPC transport and Valheim ZDO execution adapter.
/// All deletion rules, authorization, empty-vehicle verification, and ordering live in
/// <see cref="VehicleDeletionCore"/>.
/// </summary>
public static class VehicleDeletionRPC
{
  private static RPCEntity? _requestDestroyRpc;
  private static RPCEntity? _emptyDestroyedFeedbackRpc;
  private static RPCEntity? _queryWorldVehiclesRpc;
  private static RPCEntity? _worldVehiclesResponseRpc;

  public static event Action<List<WorldVehicleEntry>>? OnWorldVehiclesReceived;

  private static ValheimVehicleZdoDeletionHost? _hostInstance;

  [ExcludeFromCodeCoverage(Justification = "Lazy singleton factory for the Valheim ZDOMan/ZNetScene deletion host adapter.")]
  private static ValheimVehicleZdoDeletionHost GetHost() => _hostInstance ??= new ValheimVehicleZdoDeletionHost();

  private sealed class ValheimVehicleZdoDeletionHost : IVehicleZdoDeletionHost
  {
    [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan/ZNetScene native ZDO ownership and destruction adapter; ordering is tested via VehicleDeletionCore.")]
    public bool ClaimAndDestroyZdo(VehicleZdoKey key)
    {
      if (key.IsNone || ZDOMan.instance == null) return false;
      var zdo = ZDOMan.instance.GetZDO(new ZDOID(key.UserId, key.Id));
      if (zdo == null || !zdo.IsValid()) return false;
      return ClaimAndDestroyZdoInternal(zdo);
    }

    [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan ZDO mutation adapter; plan selection is tested via VehicleDeletionCore.")]
    public void UnparentDockedVehicle(VehicleZdoKey key)
    {
      if (key.IsNone || ZDOMan.instance == null) return;
      var zdo = ZDOMan.instance.GetZDO(new ZDOID(key.UserId, key.Id));
      if (zdo == null || !zdo.IsValid()) return;
      if (!zdo.IsOwner())
      {
        zdo.SetOwner(ZDOMan.GetSessionID());
      }

      VehiclePiecesController.RemoveVehicleDataFromZdo(zdo);
    }

    [ExcludeFromCodeCoverage(Justification = "Static VehiclePiecesController registry cleanup adapter; invocation is tested via VehicleDeletionCore.")]
    public void CleanupVehicleRegistries(int persistentVehicleId)
    {
      if (persistentVehicleId == 0) return;
      VehiclePiecesController.m_pendingPieces.Remove(persistentVehicleId);
      VehiclePiecesController.m_allPieces.Remove(persistentVehicleId);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC registration glue.")]
  public static void RegisterAll()
  {
    _requestDestroyRpc = RPCManager.RegisterRPC(
      nameof(RPC_Vehicle_RequestDestroy),
      RPC_Vehicle_RequestDestroy);
    _emptyDestroyedFeedbackRpc = RPCManager.RegisterRPC(
      nameof(RPC_Vehicle_EmptyDestroyedFeedback),
      RPC_Vehicle_EmptyDestroyedFeedback);
    _queryWorldVehiclesRpc = RPCManager.RegisterRPC(
      nameof(RPC_Vehicle_QueryWorldVehicles),
      RPC_Vehicle_QueryWorldVehicles);
    _worldVehiclesResponseRpc = RPCManager.RegisterRPC(
      nameof(RPC_Vehicle_WorldVehiclesResponse),
      RPC_Vehicle_WorldVehiclesResponse);
  }

  /// <summary>
  /// Claims ZDO ownership and destroys both any instantiated <see cref="ZNetScene"/> object
  /// and the backing <see cref="ZDO"/> in <see cref="ZDOMan"/>.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetView/ZNetScene/ZDOMan native destruction adapter.")]
  public static bool ClaimAndDestroyNetView(ZNetView? netView)
  {
    if (netView == null) return false;

    var zdo = netView.IsValid() ? netView.GetZDO() : null;
    if (zdo != null && zdo.IsValid())
    {
      if (!zdo.IsOwner())
      {
        netView.ClaimOwnership();
        zdo.SetOwner(ZDOMan.GetSessionID());
      }

      if (ZNetScene.instance != null)
      {
        ZNetScene.instance.Destroy(netView.gameObject);
        return true;
      }

      if (ZDOMan.instance != null)
      {
        ZDOMan.instance.DestroyZDO(zdo);
        UnityEngine.Object.Destroy(netView.gameObject);
        return true;
      }
    }

    if (ZNetScene.instance != null && netView.gameObject != null)
    {
      ZNetScene.instance.Destroy(netView.gameObject);
      return true;
    }

    if (netView.gameObject != null)
    {
      UnityEngine.Object.Destroy(netView.gameObject);
      return true;
    }

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNetScene/ZDOMan native ZDO destruction adapter.")]
  private static bool ClaimAndDestroyZdoInternal(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return false;

    if (!zdo.IsOwner())
    {
      zdo.SetOwner(ZDOMan.GetSessionID());
    }

    var instance = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdo) : null;
    if (instance != null && ZNetScene.instance != null)
    {
      var netView = instance.GetComponent<ZNetView>();
      if (netView != null)
      {
        netView.ClaimOwnership();
      }

      ZNetScene.instance.Destroy(instance.gameObject);
      return true;
    }

    if (ZDOMan.instance != null)
    {
      ZDOMan.instance.DestroyZDO(zdo);
      return true;
    }

    return false;
  }

  /// <summary>
  /// Requests authoritative deletion of an empty vehicle (0 pieces remaining).
  /// On singleplayer/server, claims ownership and destroys immediately; on a remote client,
  /// sends a server-verified RPC so non-owned / server-owned vehicles are deleted cleanly
  /// without respawning.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim vehicle deletion dispatch adapter; transport routing is tested in VehicleDeletionCore.")]
  public static bool RequestDestroyEmptyVehicle(
    VehicleManager? vehicle,
    ZDOID lastDestroyedPieceZdoId = default,
    bool verifyWorldZdosWhenLocal = false)
  {
    if (vehicle == null || vehicle.m_nview == null || !vehicle.m_nview.IsValid())
    {
      return false;
    }

    var zdo = vehicle.m_nview.GetZDO();
    if (zdo == null || !zdo.IsValid())
    {
      return false;
    }

    var hasZNet = ZNet.instance != null;
    var isServer = hasZNet && ZNet.instance.IsServer();
    var hasRoutedRpc = ZRoutedRpc.instance != null && _requestDestroyRpc != null;

    var transport = VehicleDeletionCore.ResolveTransport(hasZNet, isServer, hasRoutedRpc);
    if (transport == VehicleDeletionTransport.Unavailable)
    {
      return false;
    }

    var persistentId = ResolvePersistentId(zdo, vehicle.PersistentZdoId);

    if (transport == VehicleDeletionTransport.LocalAuthoritative)
    {
      if (verifyWorldZdosWhenLocal && ZDOMan.instance != null)
      {
        var excludedKey = new VehicleZdoKey(lastDestroyedPieceZdoId.UserID, lastDestroyedPieceZdoId.ID);
        var plan = BuildPlanFromServerZdos(VehicleDeletionMode.EmptyVehicle, zdo, persistentId, excludedKey);
        if (!plan.CanProceed)
        {
          if (plan.EmptyStatus == EmptyVehicleCheckStatus.WaitForInFlightPiece &&
              !lastDestroyedPieceZdoId.IsNone())
          {
            vehicle.StartCoroutine(
              WaitAndDestroyLocalEmptyVehicle(vehicle, zdo.m_uid, persistentId, lastDestroyedPieceZdoId));
            return true;
          }

          return false;
        }
      }

      return DestroyEmptyVehicleLocallyAuthoritative(vehicle, zdo, persistentId);
    }

    SendRequestToServer(
      VehicleDeletionMode.EmptyVehicle,
      zdo.m_uid,
      persistentId,
      lastDestroyedPieceZdoId);
    return true;
  }

  /// <summary>
  /// Requests authoritative force-deletion of a vehicle and all of its pieces (Vehicle GUI /
  /// <c>vehicle destroy</c> debug command).
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim vehicle deletion dispatch adapter; transport routing and planning are tested in VehicleDeletionCore.")]
  public static bool RequestForceDestroyVehicle(VehicleManager? vehicle)
  {
    if (vehicle == null) return false;

    if (vehicle.PiecesController != null)
    {
      vehicle.PiecesController.RemovePlayersFromBoat();
    }

    var nview = vehicle.m_nview != null ? vehicle.m_nview : vehicle.GetComponent<ZNetView>();
    if (nview == null || !nview.IsValid())
    {
      UnityEngine.Object.Destroy(vehicle.gameObject);
      return true;
    }

    var zdo = nview.GetZDO();
    if (zdo == null || !zdo.IsValid())
    {
      UnityEngine.Object.Destroy(vehicle.gameObject);
      return true;
    }

    var hasZNet = ZNet.instance != null;
    var isServer = hasZNet && ZNet.instance.IsServer();
    var hasRoutedRpc = ZRoutedRpc.instance != null && _requestDestroyRpc != null;
    var transport = VehicleDeletionCore.ResolveTransport(hasZNet, isServer, hasRoutedRpc);

    var persistentId = ResolvePersistentId(zdo, vehicle.PersistentZdoId);

    if (transport == VehicleDeletionTransport.RemoteServerRpc)
    {
      SendRequestToServer(
        VehicleDeletionMode.ForceDestroy,
        zdo.m_uid,
        persistentId,
        ZDOID.None);
      return true;
    }

    if (transport == VehicleDeletionTransport.Unavailable)
    {
      LoggerProvider.LogWarning("[VehicleDeletion] Unable to route force-destroy request: ZRoutedRpc is unavailable.");
      return false;
    }

    // LocalAuthoritative (Singleplayer / Listen Host / Server):
    // First destroy any locally tracked pieces (belt-and-suspenders for pieces missing MBParentId),
    // then run the full ZDOMan-backed plan so unloaded and swivel child ZDOs are destroyed too.
    if (vehicle.PiecesController != null)
    {
      var localPieces = new List<ZNetView>(vehicle.PiecesController.m_pieces);
      for (var i = 0; i < localPieces.Count; i++)
      {
        ClaimAndDestroyNetView(localPieces[i]);
      }
    }

    var destroyed = ExecuteServerForceOrSelfDestruct(
      VehicleDeletionMode.ForceDestroy,
      zdo,
      persistentId,
      senderPeerId: 0L,
      isServerOrHost: true);

    if (destroyed == 0)
    {
      ClaimAndDestroyNetView(nview);
      GetHost().CleanupVehicleRegistries(persistentId);
    }

    return true;
  }

  /// <summary>
  /// Requests authoritative completion of a Rail Vehicle self-destruct (destroying any remaining
  /// child ZDOs and the vehicle root ZDO on the server so server-owned rail cars cannot resurrect).
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim vehicle deletion dispatch adapter; authorization and planning are tested in VehicleDeletionCore.")]
  public static bool RequestSelfDestructVehicle(VehicleManager? vehicle)
  {
    if (vehicle == null) return false;

    if (vehicle.PiecesController != null)
    {
      vehicle.PiecesController.RemovePlayersFromBoat();
    }

    var nview = vehicle.m_nview != null ? vehicle.m_nview : vehicle.GetComponent<ZNetView>();
    if (nview == null || !nview.IsValid())
    {
      UnityEngine.Object.Destroy(vehicle.gameObject);
      return true;
    }

    var zdo = nview.GetZDO();
    if (zdo == null || !zdo.IsValid())
    {
      UnityEngine.Object.Destroy(vehicle.gameObject);
      return true;
    }

    var hasZNet = ZNet.instance != null;
    var isServer = hasZNet && ZNet.instance.IsServer();
    var hasRoutedRpc = ZRoutedRpc.instance != null && _requestDestroyRpc != null;
    var transport = VehicleDeletionCore.ResolveTransport(hasZNet, isServer, hasRoutedRpc);
    var persistentId = ResolvePersistentId(zdo, vehicle.PersistentZdoId);

    if (transport == VehicleDeletionTransport.RemoteServerRpc)
    {
      SendRequestToServer(
        VehicleDeletionMode.SelfDestruct,
        zdo.m_uid,
        persistentId,
        ZDOID.None);
      return true;
    }

    if (transport == VehicleDeletionTransport.Unavailable)
    {
      return false;
    }

    var destroyed = ExecuteServerForceOrSelfDestruct(
      VehicleDeletionMode.SelfDestruct,
      zdo,
      persistentId,
      senderPeerId: 0L,
      isServerOrHost: true);

    if (destroyed == 0)
    {
      ClaimAndDestroyNetView(nview);
      GetHost().CleanupVehicleRegistries(persistentId);
    }

    return true;
  }

  /// <summary>
  /// Requests authoritative deletion of either all child items (<c>MBParentId</c> / swivel
  /// children) on a vehicle or the entire vehicle + its items by <see cref="VehicleZdoKey"/>.
  /// Works for both loaded and unloaded vehicles across singleplayer, host, and remote admin clients.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDOID deletion dispatch adapter; planning and authorization are tested in VehicleDeletionCore.")]
  public static bool RequestDeleteVehicleByZdoId(VehicleZdoKey vehicleKey, bool deleteWholeVehicle)
  {
    if (vehicleKey.IsNone) return false;

    var mode = deleteWholeVehicle
      ? VehicleDeletionMode.ForceDestroy
      : VehicleDeletionMode.DeleteAllItemsOnly;

    var hasZNet = ZNet.instance != null;
    var isServer = hasZNet && ZNet.instance.IsServer();
    var hasRoutedRpc = ZRoutedRpc.instance != null && _requestDestroyRpc != null;
    var transport = VehicleDeletionCore.ResolveTransport(hasZNet, isServer, hasRoutedRpc);

    if (transport == VehicleDeletionTransport.Unavailable)
    {
      LoggerProvider.LogWarning("[VehicleDeletion] Unable to route ZDOID deletion request: ZRoutedRpc is unavailable.");
      return false;
    }

    var zdoid = new ZDOID(vehicleKey.UserId, vehicleKey.Id);

    if (transport == VehicleDeletionTransport.RemoteServerRpc)
    {
      var localZdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(zdoid) : null;
      var localPersistentId = localZdo != null && localZdo.IsValid() ? ResolvePersistentId(localZdo, 0) : 0;
      SendRequestToServer(mode, zdoid, localPersistentId, ZDOID.None);
      return true;
    }

    if (ZDOMan.instance == null) return false;
    var zdo = ZDOMan.instance.GetZDO(zdoid);
    if (zdo == null || !zdo.IsValid()) return false;

    var persistentId = ResolvePersistentId(zdo, 0);

    var instance = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdo) : null;
    var manager = instance != null ? instance.GetComponent<VehicleManager>() : null;
    if (manager != null && manager.PiecesController != null)
    {
      manager.PiecesController.RemovePlayersFromBoat();
      var localPieces = new List<ZNetView>(manager.PiecesController.m_pieces);
      for (var i = 0; i < localPieces.Count; i++)
      {
        ClaimAndDestroyNetView(localPieces[i]);
      }

      if (!deleteWholeVehicle)
      {
        manager.PiecesController.m_pieces.Clear();
      }
    }

    var destroyed = ExecuteServerForceOrSelfDestruct(
      mode,
      zdo,
      persistentId,
      senderPeerId: 0L,
      isServerOrHost: true);

    if (deleteWholeVehicle && destroyed == 0)
    {
      ClaimAndDestroyZdoInternal(zdo);
      GetHost().CleanupVehicleRegistries(persistentId);
    }

    return true;
  }

  /// <summary>
  /// Queries all vehicles in the world (and their <c>MBParentId</c> prefab counts/breakdowns).
  /// Runs locally on singleplayer/listen-host or via server RPC on remote clients.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDOMan world vehicle query adapter; aggregation is tested in WorldVehicleDebugCore.")]
  public static bool RequestWorldVehicles(Vector3 referencePosition)
  {
    var hasZNet = ZNet.instance != null;
    var isServer = hasZNet && ZNet.instance.IsServer();
    if (!hasZNet || isServer)
    {
      var entries = BuildWorldVehicleEntriesFromZdoMan(referencePosition);
      OnWorldVehiclesReceived?.Invoke(entries);
      return true;
    }

    // A world query can run before ZRoutedRpc finishes its first Awake/Start cycle.
    // Re-register entities and bind to the live routed-RPC instance instead of
    // permanently returning the GUI's unavailable state.
    if (_queryWorldVehiclesRpc == null)
    {
      RegisterAll();
      RPCManager.RegisterAllRPCs();
    }

    if (ZRoutedRpc.instance == null || _queryWorldVehiclesRpc == null)
    {
      return false;
    }

    var pkg = new ZPackage();
    pkg.Write(referencePosition.x);
    pkg.Write(referencePosition.y);
    pkg.Write(referencePosition.z);
    _queryWorldVehiclesRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan.m_objectsByID world vehicle snapshot builder.")]
  private static List<WorldVehicleEntry> BuildWorldVehicleEntriesFromZdoMan(Vector3 referencePosition)
  {
    if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null)
    {
      return new List<WorldVehicleEntry>();
    }

    var snapshots = new List<WorldVehicleZdoSnapshot>(ZDOMan.instance.m_objectsByID.Count);
    foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
    {
      if (zdo == null || !zdo.IsValid()) continue;

      var prefabHash = zdo.GetPrefab();
      var isVehicle = VehicleDeletionCore.IsVehiclePrefabHash(prefabHash);
      var parentVehicleId = zdo.GetInt(VehicleZdoVars.MBParentId, 0);
      var swivelParentId = zdo.GetInt(VehicleZdoVars.SwivelParentId, 0);
      if (!isVehicle && parentVehicleId == 0 && swivelParentId == 0)
      {
        continue;
      }

      ZdoWatchController.GetPersistentID(zdo, out var persistentId);
      var vehicleName = isVehicle
        ? zdo.GetString(VehicleCustomConfig.Key_VehicleName, "Unnamed")
        : string.Empty;

      snapshots.Add(new WorldVehicleZdoSnapshot(
        new VehicleZdoKey(zdo.m_uid.UserID, zdo.m_uid.ID),
        prefabHash,
        persistentId,
        parentVehicleId,
        swivelParentId,
        vehicleName,
        zdo.GetPosition()));
    }

    return WorldVehicleDebugCore.BuildWorldVehicleList(
      snapshots,
      referencePosition,
      hash =>
      {
        if (ZNetScene.instance == null) return null;
        var prefab = ZNetScene.instance.GetPrefab(hash);
        return prefab != null ? prefab.name : null;
      });
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server RPC for querying all world vehicles.")]
  private static IEnumerator RPC_Vehicle_QueryWorldVehicles(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null || _worldVehiclesResponseRpc == null)
    {
      yield break;
    }

    var isServerOrHost = ZRoutedRpc.instance != null && sender == ZRoutedRpc.instance.GetServerPeerID();
    var isAdmin = isServerOrHost || IsPeerAdmin(sender);
    var allowDebugForNonAdmins = VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins?.Value ?? false;
    if (!isAdmin && !allowDebugForNonAdmins)
    {
      yield break;
    }

    pkg.SetPos(0);
    var refPos = new Vector3(pkg.ReadSingle(), pkg.ReadSingle(), pkg.ReadSingle());
    var entries = BuildWorldVehicleEntriesFromZdoMan(refPos);
    var payload = WorldVehicleDebugCore.SerializeEntries(entries);

    var responsePkg = new ZPackage();
    responsePkg.Write(payload);
    _worldVehiclesResponseRpc.Send(sender, responsePkg, canRunOnClient: false);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim client RPC receiving serialized world vehicle entries.")]
  private static IEnumerator RPC_Vehicle_WorldVehiclesResponse(long sender, ZPackage pkg)
  {
    pkg.SetPos(0);
    var payload = pkg.ReadByteArray();
    var refPos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
    var entries = WorldVehicleDebugCore.DeserializeEntries(payload, refPos);
    OnWorldVehiclesReceived?.Invoke(entries);
    yield break;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim WearNTear/ZNetScene local destruction adapter.")]
  private static bool DestroyEmptyVehicleLocallyAuthoritative(
    VehicleManager vehicle,
    ZDO zdo,
    int persistentId)
  {
    if (vehicle.PiecesController != null)
    {
      vehicle.PiecesController.RemovePlayersFromBoat();
    }

    if (!zdo.IsOwner())
    {
      vehicle.m_nview.ClaimOwnership();
      zdo.SetOwner(ZDOMan.GetSessionID());
    }

    var wntShip = vehicle.GetComponent<WearNTear>();
    if ((bool)wntShip)
    {
      wntShip.Destroy();
    }
    else
    {
      ClaimAndDestroyNetView(vehicle.m_nview);
    }

    GetHost().CleanupVehicleRegistries(persistentId);
    return true;
  }

  private static IEnumerator WaitAndDestroyLocalEmptyVehicle(
    VehicleManager vehicle,
    ZDOID vehicleZdoId,
    int requestedPersistentId,
    ZDOID excludedZdoId)
  {
    var waitDeadline = Time.unscaledTime + VehicleDeletionCore.DefaultInFlightPieceWaitTimeoutSeconds;
    var excludedKey = new VehicleZdoKey(excludedZdoId.UserID, excludedZdoId.ID);

    while (true)
    {
      yield return null;

      if (vehicle == null || vehicle.IsDestroying || ZDOMan.instance == null)
      {
        yield break;
      }

      var vehicleZdo = ZDOMan.instance.GetZDO(vehicleZdoId);
      if (vehicleZdo == null || !vehicleZdo.IsValid())
      {
        yield break;
      }

      var persistentId = ResolvePersistentId(vehicleZdo, requestedPersistentId);
      var plan = BuildPlanFromServerZdos(VehicleDeletionMode.EmptyVehicle, vehicleZdo, persistentId, excludedKey);

      if (plan.EmptyStatus == EmptyVehicleCheckStatus.WaitForInFlightPiece &&
          Time.unscaledTime < waitDeadline &&
          ZDOMan.instance.GetZDO(excludedZdoId) != null)
      {
        continue;
      }

      if (!plan.CanProceed)
      {
        yield break;
      }

      if (vehicle.m_nview != null && vehicle.m_nview.IsValid())
      {
        DestroyEmptyVehicleLocallyAuthoritative(vehicle, vehicleZdo, persistentId);
      }

      yield break;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZPackage serialization wrapper for routed RPC.")]
  private static void SendRequestToServer(
    VehicleDeletionMode mode,
    ZDOID vehicleZdoId,
    int persistentId,
    ZDOID excludingPieceZdoId)
  {
    if (_requestDestroyRpc == null || ZRoutedRpc.instance == null) return;

    var pkg = new ZPackage();
    pkg.Write((int)mode);
    pkg.Write(vehicleZdoId.UserID);
    pkg.Write(vehicleZdoId.ID);
    pkg.Write(persistentId);
    pkg.Write(excludingPieceZdoId.UserID);
    pkg.Write(excludingPieceZdoId.ID);

    _requestDestroyRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server RPC coroutine; core validation and planning are tested in VehicleDeletionCore.")]
  private static IEnumerator RPC_Vehicle_RequestDestroy(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
    {
      yield break;
    }

    pkg.SetPos(0);
    var rawMode = pkg.ReadInt();
    if (!Enum.IsDefined(typeof(VehicleDeletionMode), rawMode))
    {
      yield break;
    }

    var mode = (VehicleDeletionMode)rawMode;
    var vehicleUserId = pkg.ReadLong();
    var vehicleId = pkg.ReadUInt();
    var requestedPersistentId = pkg.ReadInt();
    var excludedUserId = pkg.ReadLong();
    var excludedId = pkg.ReadUInt();

    var vehicleZdoId = new ZDOID(vehicleUserId, vehicleId);
    var excludedZdoId = new ZDOID(excludedUserId, excludedId);
    var excludedKey = new VehicleZdoKey(excludedUserId, excludedId);

    var vehicleZdo = ZDOMan.instance.GetZDO(vehicleZdoId);
    if (vehicleZdo == null || !vehicleZdo.IsValid())
    {
      yield break;
    }

    var persistentId = ResolvePersistentId(vehicleZdo, requestedPersistentId);

    if (mode == VehicleDeletionMode.EmptyVehicle)
    {
      var waitDeadline = Time.unscaledTime + VehicleDeletionCore.DefaultInFlightPieceWaitTimeoutSeconds;

      while (true)
      {
        vehicleZdo = ZDOMan.instance.GetZDO(vehicleZdoId);
        if (vehicleZdo == null || !vehicleZdo.IsValid())
        {
          yield break;
        }

        persistentId = ResolvePersistentId(vehicleZdo, requestedPersistentId);
        var plan = BuildPlanFromServerZdos(mode, vehicleZdo, persistentId, excludedKey);

        if (plan.EmptyStatus == EmptyVehicleCheckStatus.WaitForInFlightPiece &&
            Time.unscaledTime < waitDeadline &&
            !excludedZdoId.IsNone() &&
            ZDOMan.instance.GetZDO(excludedZdoId) != null)
        {
          yield return null;
          continue;
        }

        if (!plan.CanProceed)
        {
          LoggerProvider.LogDebug(
            $"[VehicleDeletion] Server declined empty-vehicle delete for ZDO {vehicleZdoId} (persistentId={persistentId}): status={plan.EmptyStatus}, remainingPieces={plan.TotalChildPieceCount}.");
          yield break;
        }

        // Notify the requesting client on a dedicated server so it can drop recoverable
        // vehicle-root resources and play destroy effects once before the ZDO vanishes.
        if (ZNet.instance.IsDedicated() && sender != 0L && _emptyDestroyedFeedbackRpc != null)
        {
          var feedbackPkg = new ZPackage();
          feedbackPkg.Write(vehicleZdoId.UserID);
          feedbackPkg.Write(vehicleZdoId.ID);
          _emptyDestroyedFeedbackRpc.Send(sender, feedbackPkg, canRunOnClient: false);
        }

        // On a listen host, prefer WearNTear.Destroy on the local vehicle instance after claiming ownership.
        if (!ZNet.instance.IsDedicated() && ZNetScene.instance != null)
        {
          var instance = ZNetScene.instance.FindInstance(vehicleZdo);
          var manager = instance != null ? instance.GetComponent<VehicleManager>() : null;
          if (manager != null && manager.m_nview != null && manager.m_nview.IsValid())
          {
            DestroyEmptyVehicleLocallyAuthoritative(manager, vehicleZdo, persistentId);
            LoggerProvider.LogMessage(
              $"[VehicleDeletion] Server destroyed empty vehicle ZDO {vehicleZdoId} (persistentId={persistentId}).");
            yield break;
          }
        }

        VehicleDeletionCore.ExecutePlan(plan, persistentId, GetHost());
        LoggerProvider.LogMessage(
          $"[VehicleDeletion] Server destroyed empty vehicle ZDO {vehicleZdoId} (persistentId={persistentId}).");
        yield break;
      }
    }

    var isServerOrHost = ZRoutedRpc.instance != null && sender == ZRoutedRpc.instance.GetServerPeerID();
    ExecuteServerForceOrSelfDestruct(mode, vehicleZdo, persistentId, sender, isServerOrHost);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim client VFX/resource-drop feedback callback after server-confirmed empty-vehicle deletion.")]
  private static IEnumerator RPC_Vehicle_EmptyDestroyedFeedback(long sender, ZPackage pkg)
  {
    if (ZDOMan.instance == null || ZNetScene.instance == null)
    {
      yield break;
    }

    pkg.SetPos(0);
    var userId = pkg.ReadLong();
    var id = pkg.ReadUInt();
    var zdo = ZDOMan.instance.GetZDO(new ZDOID(userId, id));
    if (zdo == null || !zdo.IsValid())
    {
      yield break;
    }

    var instance = ZNetScene.instance.FindInstance(zdo);
    if (instance == null)
    {
      yield break;
    }

    var manager = instance.GetComponent<VehicleManager>();
    if (manager != null && manager.PiecesController != null)
    {
      manager.PiecesController.RemovePlayersFromBoat();
    }

    var piece = instance.GetComponent<Piece>();
    if (piece != null)
    {
      piece.DropResources();
    }

    var wnt = instance.GetComponent<WearNTear>();
    if (wnt != null && wnt.m_destroyedEffect != null)
    {
      wnt.m_destroyedEffect.Create(
        instance.transform.position,
        instance.transform.rotation,
        instance.transform);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server ZDOMan snapshot and execution adapter; rules are tested in VehicleDeletionCore.")]
  private static int ExecuteServerForceOrSelfDestruct(
    VehicleDeletionMode mode,
    ZDO vehicleZdo,
    int persistentId,
    long senderPeerId,
    bool isServerOrHost)
  {
    var plan = BuildPlanFromServerZdos(mode, vehicleZdo, persistentId, VehicleZdoKey.None);
    if (!plan.CanProceed)
    {
      return 0;
    }

    var isAdmin = isServerOrHost || IsPeerAdmin(senderPeerId);
    var allowDebugForNonAdmins = VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins?.Value ?? false;
    var isRailVehicle = VehicleDeletionCore.IsRailVehiclePrefabHash(vehicleZdo.GetPrefab());
    var maxSelfDestructPieces = RailConfig.RailSelfDestructMaxPiecesForPlayers?.Value
                                ?? RailSelfDestructPolicy.DefaultMaxPlayerPieces;

    if (!VehicleDeletionCore.IsAuthorized(
          mode,
          isServerOrHost,
          isAdmin,
          allowDebugForNonAdmins,
          isRailVehicle,
          plan.TotalChildPieceCount,
          maxSelfDestructPieces))
    {
      LoggerProvider.LogWarning(
        $"[VehicleDeletion] Rejected {mode} request from peer {senderPeerId} for vehicle ZDO {vehicleZdo.m_uid} (isAdmin={isAdmin}, pieces={plan.TotalChildPieceCount}).");
      return 0;
    }

    var destroyedCount = VehicleDeletionCore.ExecutePlan(
      plan,
      persistentId,
      GetHost());

    LoggerProvider.LogMessage(
      $"[VehicleDeletion] Server executed {mode} for vehicle ZDO {vehicleZdo.m_uid} (persistentId={persistentId}): destroyed {destroyedCount} ZDO(s).");

    return destroyedCount;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDOMan.m_objectsByID snapshot adapter.")]
  private static VehicleDeletionPlan BuildPlanFromServerZdos(
    VehicleDeletionMode mode,
    ZDO vehicleZdo,
    int persistentId,
    VehicleZdoKey excludingPieceKey)
  {
    var targetRecord = new WorldZdoRecord(
      new VehicleZdoKey(vehicleZdo.m_uid.UserID, vehicleZdo.m_uid.ID),
      vehicleZdo.GetPrefab(),
      persistentId,
      vehicleZdo.GetInt(VehicleZdoVars.MBParentId, 0),
      vehicleZdo.GetInt(VehicleZdoVars.SwivelParentId, 0));

    var candidates = new List<WorldZdoRecord>();
    if (persistentId != 0 && ZDOMan.instance != null && ZDOMan.instance.m_objectsByID != null)
    {
      foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
      {
        if (zdo == null || !zdo.IsValid()) continue;
        if (zdo.m_uid == vehicleZdo.m_uid) continue;

        var parentVehicleId = zdo.GetInt(VehicleZdoVars.MBParentId, 0);
        var swivelParentId = zdo.GetInt(VehicleZdoVars.SwivelParentId, 0);
        if (parentVehicleId != persistentId && swivelParentId == 0) continue;

        ZdoWatchController.GetPersistentID(zdo, out var zdoPersistentId);
        candidates.Add(new WorldZdoRecord(
          new VehicleZdoKey(zdo.m_uid.UserID, zdo.m_uid.ID),
          zdo.GetPrefab(),
          zdoPersistentId,
          parentVehicleId,
          swivelParentId));
      }
    }

    var isFabricating = persistentId != 0 && VehicleFabricationController.IsVehicleFabricating(persistentId);
    return VehicleDeletionCore.BuildDeletionPlan(
      mode,
      targetRecord,
      candidates,
      excludingPieceKey,
      isFabricating);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZdoWatchController persistent ID helper.")]
  private static int ResolvePersistentId(ZDO zdo, int fallbackPersistentId)
  {
    if (ZdoWatchController.GetPersistentID(zdo, out var id) && id != 0)
    {
      return id;
    }

    return fallbackPersistentId;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZNet admin-list peer verification helper.")]
  private static bool IsPeerAdmin(long senderPeerId)
  {
    if (ZNet.instance == null) return false;
    var peer = ZNet.instance.GetPeer(senderPeerId);
    if (peer == null || peer.m_socket == null) return false;
    return ZNet.instance.ListContainsId(ZNet.instance.m_adminList, peer.m_socket.GetHostName());
  }
}
