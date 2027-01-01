using System.Collections;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Integrations;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Docking;
using Zolantris.ModUtils;

namespace ValheimVehicles.RPC;

/// <summary>
/// Server-authoritative RPC transport for unified vehicle docking (Vehicle-to-Station,
/// Rail towing, and Vehicle-to-Vehicle tethering).
/// Enforces the Parent–Child invariant, range/occupancy/cycle validation, and ZDO state sync.
/// </summary>
public static class VehicleDockRPC
{
  private static RPCEntity? _requestStationDockRpc;
  private static RPCEntity? _requestVehicleTetherRpc;
  private static RPCEntity? _requestUndockRpc;
  private static RPCEntity? _syncStateRpc;

  public static void RegisterAll()
  {
    _requestStationDockRpc = RPCManager.RegisterRPC(
      nameof(RPC_Dock_RequestStationDock),
      RPC_Dock_RequestStationDock);
    _requestVehicleTetherRpc = RPCManager.RegisterRPC(
      nameof(RPC_Dock_RequestVehicleTether),
      RPC_Dock_RequestVehicleTether);
    _requestUndockRpc = RPCManager.RegisterRPC(
      nameof(RPC_Dock_RequestUndock),
      RPC_Dock_RequestUndock);
    _syncStateRpc = RPCManager.RegisterRPC(
      nameof(RPC_Dock_SyncState),
      RPC_Dock_SyncState);
  }

  internal static void ResetForTests()
  {
    _requestStationDockRpc = null;
    _requestVehicleTetherRpc = null;
    _requestUndockRpc = null;
    _syncStateRpc = null;
  }

  internal static bool ShouldExecuteLocally(VehicleManager vehicle, out long targetPeerId)
  {
    targetPeerId = 0L;
    if (ZNet.instance == null) return true;
    if (ZNet.instance.IsDedicated()) return false;

    var nview = vehicle.m_nview;
    if (nview == null || !nview.IsValid())
    {
      return true;
    }

    if (nview.IsOwner())
    {
      return true;
    }

    if (!nview.HasOwner())
    {
      nview.ClaimOwnership();
      return true;
    }

    var zdo = nview.GetZDO();
    var ownerPeerId = zdo != null ? zdo.GetOwner() : 0L;
    if (ownerPeerId != 0L)
    {
      targetPeerId = ownerPeerId;
      return false;
    }

    targetPeerId = ZRoutedRpc.instance != null ? ZRoutedRpc.instance.GetServerPeerID() : 0L;
    return false;
  }

  public static bool RequestStationDock(
    VehicleManager? vehicle,
    string? stationId,
    int explicitClampIndex = -1,
    int worldYawSnapDegrees = StationDockConstants.DefaultWorldYawSnapDegrees)
  {
    if (vehicle == null || string.IsNullOrWhiteSpace(stationId)) return false;

    var normalizedSnap = StationDockAlignmentCore.NormalizeWorldYawSnapDegrees(worldYawSnapDegrees);
    var trimmedStationId = stationId!.Trim();

    if (ShouldExecuteLocally(vehicle, out var targetPeerId))
    {
      var success = ExecuteStationDockAuthoritative(vehicle, trimmedStationId, explicitClampIndex, normalizedSnap, out _);
      if (success && ZNet.instance != null)
      {
        BroadcastDockState(vehicle);
      }

      return success;
    }

    if (_requestStationDockRpc == null || ZRoutedRpc.instance == null)
    {
      return ExecuteStationDockAuthoritative(vehicle, trimmedStationId, explicitClampIndex, normalizedSnap, out _);
    }

    if (!ValidateStationDockLocally(vehicle, trimmedStationId, explicitClampIndex, normalizedSnap, out _))
    {
      return false;
    }

    var pkg = new ZPackage();
    pkg.Write(vehicle.PersistentZdoId);
    pkg.Write(trimmedStationId);
    pkg.Write(explicitClampIndex);
    pkg.Write(normalizedSnap);
    _requestStationDockRpc.Send(targetPeerId != 0L ? targetPeerId : ZRoutedRpc.instance.GetServerPeerID(), pkg);
    return true;
  }

  public static bool RequestVehicleTether(
    VehicleManager? parentVehicle,
    VehicleManager? childVehicle,
    int explicitChildClampIndex = -1)
  {
    if (parentVehicle == null || childVehicle == null) return false;

    if (ShouldExecuteLocally(childVehicle, out var targetPeerId))
    {
      var success = ExecuteVehicleTetherAuthoritative(parentVehicle, childVehicle, explicitChildClampIndex, out _);
      if (success && ZNet.instance != null)
      {
        BroadcastDockState(childVehicle);
      }

      return success;
    }

    if (_requestVehicleTetherRpc == null || ZRoutedRpc.instance == null)
    {
      return ExecuteVehicleTetherAuthoritative(parentVehicle, childVehicle, explicitChildClampIndex, out _);
    }

    if (!ValidateVehicleTetherLocally(parentVehicle, childVehicle, explicitChildClampIndex, out _))
    {
      return false;
    }

    var pkg = new ZPackage();
    pkg.Write(parentVehicle.PersistentZdoId);
    pkg.Write(childVehicle.PersistentZdoId);
    pkg.Write(explicitChildClampIndex);
    _requestVehicleTetherRpc.Send(targetPeerId != 0L ? targetPeerId : ZRoutedRpc.instance.GetServerPeerID(), pkg);
    return true;
  }

  public static bool RequestUndock(VehicleManager? vehicle, bool useGuidedExit = false)
  {
    if (vehicle == null) return false;

    if (ShouldExecuteLocally(vehicle, out var targetPeerId))
    {
      var success = ExecuteUndockAuthoritative(vehicle, useGuidedExit);
      if (success && ZNet.instance != null)
      {
        BroadcastDockState(vehicle);
      }

      return success;
    }

    if (_requestUndockRpc == null || ZRoutedRpc.instance == null)
    {
      return ExecuteUndockAuthoritative(vehicle, useGuidedExit);
    }

    var pkg = new ZPackage();
    pkg.Write(vehicle.PersistentZdoId);
    pkg.Write(useGuidedExit);
    _requestUndockRpc.Send(targetPeerId != 0L ? targetPeerId : ZRoutedRpc.instance.GetServerPeerID(), pkg);
    return true;
  }

  internal static bool ValidateStationDockLocally(
    VehicleManager vehicle,
    string stationId,
    int explicitClampIndex,
    int worldYawSnapDegrees,
    out StationDockFailureReason failureReason)
  {
    var controller = vehicle.GetOrAddDockController();
    failureReason = StationDockFailureReason.TargetUnavailable;
    if (!VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) || station == null)
    {
      controller.SetLastFailureReason(failureReason);
      return false;
    }

    return controller.TryValidateStationDock(station, explicitClampIndex, worldYawSnapDegrees, out _, out failureReason);
  }

  internal static bool ValidateVehicleTetherLocally(
    VehicleManager parentVehicle,
    VehicleManager childVehicle,
    int explicitChildClampIndex,
    out StationDockFailureReason failureReason)
  {
    var controller = childVehicle.GetOrAddDockController();
    return controller.TryValidateVehicleTether(parentVehicle, explicitChildClampIndex, out _, out failureReason);
  }

  internal static bool ExecuteStationDockAuthoritative(
    VehicleManager vehicle,
    string stationId,
    int explicitClampIndex,
    int worldYawSnapDegrees,
    out StationDockFailureReason failureReason)
  {
    var controller = vehicle.GetOrAddDockController();
    failureReason = StationDockFailureReason.TargetUnavailable;
    if (!VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) || station == null)
    {
      controller.SetLastFailureReason(failureReason);
      return false;
    }

    return controller.BeginStationDock(station, explicitClampIndex, worldYawSnapDegrees, out failureReason);
  }

  internal static bool ExecuteVehicleTetherAuthoritative(
    VehicleManager parentVehicle,
    VehicleManager childVehicle,
    int explicitChildClampIndex,
    out StationDockFailureReason failureReason)
  {
    var controller = childVehicle.GetOrAddDockController();
    return controller.BeginVehicleTether(parentVehicle, explicitChildClampIndex, out failureReason);
  }

  internal static bool ExecuteUndockAuthoritative(VehicleManager vehicle, bool useGuidedExit = false)
  {
    var controller = vehicle.GetOrAddDockController();
    return controller.BeginUndock(clearZdo: true, useGuidedExit: useGuidedExit);
  }

  internal static void BroadcastDockState(VehicleManager vehicle)
  {
    if (_syncStateRpc == null || ZRoutedRpc.instance == null) return;
    var controller = vehicle.DockController;
    if (controller == null) return;

    var pkg = SerializeSyncState(vehicle.PersistentZdoId, controller);
    _syncStateRpc.Send(ZRoutedRpc.Everybody, pkg, canRunOnClient: false);
  }

  internal static ZPackage SerializeSyncState(int vehiclePersistentId, VehicleDockController controller)
  {
    var pkg = new ZPackage();
    pkg.Write(vehiclePersistentId);
    pkg.Write((int)controller.CurrentPhase);
    pkg.Write((int)controller.ActiveTargetKind);
    pkg.Write(controller.DockedStationId ?? string.Empty);
    pkg.Write(controller.DockedParentVehicleId);
    pkg.Write(controller.SelectedClampIndex);
    pkg.Write(controller.SnappedWorldYawDegrees);
    pkg.Write(controller.IsNoDamageActive);
    pkg.Write(controller.TargetPosition);
    pkg.Write(controller.TargetRotation);
    pkg.Write(controller.HasDockedParentLocalPose);
    if (controller.HasDockedParentLocalPose)
    {
      pkg.Write(controller.DockedParentLocalPosition);
      pkg.Write(controller.DockedParentLocalRotation);
    }
    return pkg;
  }

  internal static bool ApplySyncStatePackage(ZPackage pkg)
  {
    if (pkg == null) return false;
    pkg.SetPos(0);
    var vehicleId = pkg.ReadInt();
    var phase = (StationDockPhase)pkg.ReadInt();
    var targetKind = (StationDockTargetKind)pkg.ReadInt();
    var stationId = pkg.ReadString();
    var parentVehicleId = pkg.ReadInt();
    var clampIndex = pkg.ReadInt();
    var snappedYaw = pkg.ReadSingle();
    var noDamage = pkg.ReadBool();
    Vector3? targetPos = null;
    Quaternion? targetRot = null;
    Vector3? parentLocalPos = null;
    Quaternion? parentLocalRot = null;
    if (pkg.GetPos() < pkg.Size())
    {
      targetPos = pkg.ReadVector3();
      if (pkg.GetPos() < pkg.Size())
      {
        targetRot = pkg.ReadQuaternion();
        if (pkg.GetPos() < pkg.Size())
        {
          var hasLocalPose = pkg.ReadBool();
          if (hasLocalPose && pkg.GetPos() < pkg.Size())
          {
            parentLocalPos = pkg.ReadVector3();
            if (pkg.GetPos() < pkg.Size())
            {
              parentLocalRot = pkg.ReadQuaternion();
            }
          }
        }
      }
    }

    var vehicle = VehicleManager.GetVehicle(vehicleId);
    if (vehicle == null)
    {
      // Dedicated servers and out-of-zone peers do not instantiate VehicleManager;
      // still keep VehicleStationDockRegistry synchronized for station occupancy checks.
      if (targetKind == StationDockTargetKind.Station && phase == StationDockPhase.Docked && !string.IsNullOrEmpty(stationId))
      {
        VehicleStationDockRegistry.RegisterStationDock(stationId, vehicleId);
      }
      else if (phase == StationDockPhase.Undocked)
      {
        VehicleStationDockRegistry.UnregisterStationDock(vehicleId);
      }

      VehicleDockSwivelTriggerService.HandleDockPhaseTransition(vehicleId, phase, targetKind, stationId, parentVehicleId);
      return false;
    }

    var controller = vehicle.GetOrAddDockController();
    controller.ApplySyncedState(
      phase,
      targetKind,
      stationId,
      parentVehicleId,
      clampIndex,
      snappedYaw,
      noDamage,
      targetPos,
      targetRot,
      parentLocalPos,
      parentLocalRot);
    return true;
  }

  private static bool TryForwardToSenderIfDedicated(RPCEntity? rpc, long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsDedicated()) return false;
    if (rpc != null && ZRoutedRpc.instance != null && sender != 0L && sender != ZRoutedRpc.instance.GetServerPeerID())
    {
      pkg.SetPos(0);
      rpc.Send(sender, new ZPackage(pkg.GetArray()), canRunOnClient: false);
    }

    return true;
  }

  private static void EnsureLocalOwnershipForRpc(VehicleManager vehicle)
  {
    if (vehicle.m_nview != null && vehicle.m_nview.IsValid() && !vehicle.m_nview.IsOwner())
    {
      vehicle.m_nview.ClaimOwnership();
    }
  }

  private static IEnumerator RPC_Dock_RequestStationDock(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null) yield break;
    if (TryForwardToSenderIfDedicated(_requestStationDockRpc, sender, pkg)) yield break;

    pkg.SetPos(0);
    var vehicleId = pkg.ReadInt();
    var stationId = pkg.ReadString();
    var clampIndex = pkg.ReadInt();
    var snapDegrees = pkg.ReadInt();

    var vehicle = VehicleManager.GetVehicle(vehicleId);
    if (vehicle == null) yield break;

    EnsureLocalOwnershipForRpc(vehicle);
    if (ExecuteStationDockAuthoritative(vehicle, stationId, clampIndex, snapDegrees, out var reason))
    {
      BroadcastDockState(vehicle);
    }
    else
    {
      LoggerProvider.LogDebug($"[VehicleDockRPC] Station dock denied for vehicle {vehicleId} -> {stationId}: {reason}");
    }
  }

  private static IEnumerator RPC_Dock_RequestVehicleTether(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null) yield break;
    if (TryForwardToSenderIfDedicated(_requestVehicleTetherRpc, sender, pkg)) yield break;

    pkg.SetPos(0);
    var parentId = pkg.ReadInt();
    var childId = pkg.ReadInt();
    var childClampIndex = pkg.ReadInt();

    var parent = VehicleManager.GetVehicle(parentId);
    var child = VehicleManager.GetVehicle(childId);
    if (parent == null || child == null) yield break;

    EnsureLocalOwnershipForRpc(child);
    if (ExecuteVehicleTetherAuthoritative(parent, child, childClampIndex, out var reason))
    {
      BroadcastDockState(child);
    }
    else
    {
      LoggerProvider.LogDebug($"[VehicleDockRPC] Vehicle tether denied for parent={parentId} child={childId}: {reason}");
    }
  }

  private static IEnumerator RPC_Dock_RequestUndock(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null) yield break;
    if (TryForwardToSenderIfDedicated(_requestUndockRpc, sender, pkg)) yield break;

    pkg.SetPos(0);
    var vehicleId = pkg.ReadInt();
    var useGuidedExit = pkg.GetPos() < pkg.Size() && pkg.ReadBool();

    var vehicle = VehicleManager.GetVehicle(vehicleId);
    if (vehicle == null) yield break;

    EnsureLocalOwnershipForRpc(vehicle);
    if (ExecuteUndockAuthoritative(vehicle, useGuidedExit))
    {
      BroadcastDockState(vehicle);
    }
  }

  private static IEnumerator RPC_Dock_SyncState(long sender, ZPackage pkg)
  {
    ApplySyncStatePackage(pkg);
    yield break;
  }
}
