using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ZdoWatcher;

namespace ValheimVehicles.Integrations;

public readonly struct DockSwivelTarget
{
  public ZDO Zdo { get; }
  public int ParentVehiclePersistentId { get; }
  public Vector3 WorldPosition { get; }

  public DockSwivelTarget(ZDO zdo, int parentVehiclePersistentId, Vector3 worldPosition)
  {
    Zdo = zdo;
    ParentVehiclePersistentId = parentVehiclePersistentId;
    WorldPosition = worldPosition;
  }
}

/// <summary>
/// Server-authoritative coordinator that fires <see cref="SwivelActivationTrigger.VehicleStationDock"/>
/// swivels when land or water vehicles dock/undock via <see cref="VehicleDockController"/>
/// or <see cref="VehicleDockRPC"/> (both Vehicle Station docks and vehicle-to-vehicle dock clamps).
/// Also supports reconciling a swivel immediately when its config is saved while already docked.
/// </summary>
public static class VehicleDockSwivelTriggerService
{
  private static readonly Dictionary<int, bool> LastVehicleDockedState = new();
  private static readonly Dictionary<string, bool> LastStationOccupiedState = new(StringComparer.Ordinal);
  private static readonly Dictionary<int, (StationDockTargetKind TargetKind, string StationId, int ParentVehicleId)> ActiveDockTargets = new();
  private static readonly HashSet<ZDOID> SeenZdos = new();
  private static readonly List<DockSwivelTarget> SwivelScratch = new();

  // Overridable seams for deterministic headless unit testing.
  internal static Func<bool>? IsServerProvider;
  internal static Action<List<DockSwivelTarget>>? CollectSwivelsProvider;
  internal static Func<ZDO, bool, bool>? TriggerSwivelProvider;
  internal static Func<string, Vector3?>? StationPositionProvider;
  internal static Func<float>? MaxDockDistanceProvider;

  public static void Reset()
  {
    LastVehicleDockedState.Clear();
    LastStationOccupiedState.Clear();
    ActiveDockTargets.Clear();
    SeenZdos.Clear();
    SwivelScratch.Clear();
    IsServerProvider = null;
    CollectSwivelsProvider = null;
    TriggerSwivelProvider = null;
    StationPositionProvider = null;
    MaxDockDistanceProvider = null;
  }

  /// <summary>
  /// Maps a land/water vehicle <see cref="StationDockPhase"/> to a swivel dock boolean.
  /// Returns <c>null</c> during approach phases so planks/ramps do not drop before the vehicle locks in.
  /// </summary>
  public static bool? EvaluatePhaseDockedCondition(StationDockPhase phase)
  {
    return phase switch
    {
      StationDockPhase.Docked => true,
      StationDockPhase.Undocking => false,
      StationDockPhase.ExitingDock => false,
      StationDockPhase.Undocked => false,
      _ => null
    };
  }

  public static int HandleVehicleDockStateChanged(VehicleDockController? controller)
  {
    if (controller == null) return 0;
    var manager = controller.Manager;
    if (manager == null) return 0;

    return HandleDockPhaseTransition(
      manager.PersistentZdoId,
      controller.CurrentPhase,
      controller.ActiveTargetKind,
      controller.DockedStationId,
      controller.DockedParentVehicleId);
  }

  public static int HandleDockPhaseTransition(
    int vehiclePersistentId,
    StationDockPhase phase,
    StationDockTargetKind targetKind,
    string? stationId,
    int parentVehicleId)
  {
    if (vehiclePersistentId == 0) return 0;

    var evaluated = EvaluatePhaseDockedCondition(phase);
    if (!evaluated.HasValue) return 0;

    var isDocked = evaluated.Value;
    var hadPrevious = LastVehicleDockedState.TryGetValue(vehiclePersistentId, out var prevDocked);
    var effectivePrevious = hadPrevious && prevDocked;

    if (effectivePrevious == isDocked)
    {
      return 0;
    }

    LastVehicleDockedState[vehiclePersistentId] = isDocked;

    var normalizedStationId = stationId?.Trim() ?? string.Empty;
    var effectiveTargetKind = targetKind;
    var effectiveParentVehicleId = parentVehicleId;

    if (isDocked)
    {
      ActiveDockTargets[vehiclePersistentId] = (effectiveTargetKind, normalizedStationId, effectiveParentVehicleId);
    }
    else if (ActiveDockTargets.TryGetValue(vehiclePersistentId, out var previousTarget))
    {
      ActiveDockTargets.Remove(vehiclePersistentId);
      if (effectiveTargetKind == StationDockTargetKind.Station &&
          string.IsNullOrEmpty(normalizedStationId) &&
          previousTarget.TargetKind == StationDockTargetKind.Station)
      {
        normalizedStationId = previousTarget.StationId;
      }
      else if (effectiveParentVehicleId == 0 && previousTarget.TargetKind == StationDockTargetKind.Vehicle)
      {
        effectiveTargetKind = previousTarget.TargetKind;
        effectiveParentVehicleId = previousTarget.ParentVehicleId;
      }
    }

    if (!IsServerAuthoritative()) return 0;

    SwivelScratch.Clear();
    CollectCandidateSwivels(SwivelScratch);
    if (SwivelScratch.Count == 0) return 0;

    var triggeredCount = 0;

    // 1. Trigger swivels mounted on the docking/undocking vehicle itself.
    triggeredCount += TriggerSwivelsForVehicle(vehiclePersistentId, isDocked);

    // 2. For vehicle-to-vehicle docking, also trigger swivels mounted on the parent vehicle.
    if (effectiveTargetKind == StationDockTargetKind.Vehicle &&
        effectiveParentVehicleId != 0 &&
        effectiveParentVehicleId != vehiclePersistentId)
    {
      triggeredCount += TriggerSwivelsForVehicle(effectiveParentVehicleId, isDocked);
    }

    // 3. For Vehicle Station docking, trigger world-placed station-side swivels within dock range.
    if (effectiveTargetKind == StationDockTargetKind.Station && !string.IsNullOrEmpty(normalizedStationId))
    {
      var stationOccupied = isDocked || VehicleStationDockRegistry.TryGetDockedVehicleAtStation(normalizedStationId, out _);
      var hadPrevOccupied = LastStationOccupiedState.TryGetValue(normalizedStationId, out var prevOccupied);
      if (!hadPrevOccupied || prevOccupied != stationOccupied)
      {
        LastStationOccupiedState[normalizedStationId] = stationOccupied;
        triggeredCount += TriggerWorldSwivelsNearStation(normalizedStationId, stationOccupied);
      }
    }

    return triggeredCount;
  }

  /// <summary>
  /// Reconciles a single swivel immediately against active land/water vehicle docks
  /// (for example right after the user saves a swivel config with Vehicle Station trigger enabled).
  /// </summary>
  public static bool ReconcileSwivel(ZDO? zdo, Vector3 worldPosition)
  {
    if (zdo == null || !zdo.IsValid()) return false;
    if (!IsServerAuthoritative()) return false;

    var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
    if (parentId != 0)
    {
      var isDocked = IsVehicleOrChildDocked(parentId);
      if (!isDocked) return false;
      return TriggerSwivel(zdo, isDocked: true);
    }

    // World-placed swivel: check if any occupied Vehicle Station is within dock range.
    var maxDist = Mathf.Max(1f, GetMaxDockDistance());
    var maxDistSq = maxDist * maxDist;

    foreach (var kvp in VehicleStationComponent.ActiveById)
    {
      var station = kvp.Value;
      if (station == null) continue;
      if ((worldPosition - station.transform.position).sqrMagnitude > maxDistSq) continue;
      if (VehicleStationDockRegistry.TryGetDockedVehicleAtStation(station.StationId, out _))
      {
        return TriggerSwivel(zdo, isDocked: true);
      }
    }

    return false;
  }

  private static bool IsVehicleOrChildDocked(int vehiclePersistentId)
  {
    if (vehiclePersistentId == 0) return false;
    if (LastVehicleDockedState.TryGetValue(vehiclePersistentId, out var isDocked) && isDocked)
    {
      return true;
    }

    if (VehicleStationDockRegistry.IsVehicleDockedAtAnyStation(vehiclePersistentId))
    {
      return true;
    }

    var vehicle = VehicleManager.GetVehicle(vehiclePersistentId);
    if (vehicle != null &&
        vehicle.DockController != null &&
        vehicle.DockController.CurrentPhase == StationDockPhase.Docked)
    {
      return true;
    }

    foreach (var kvp in ActiveDockTargets)
    {
      if (kvp.Value.TargetKind == StationDockTargetKind.Vehicle &&
          kvp.Value.ParentVehicleId == vehiclePersistentId)
      {
        return true;
      }
    }

    return false;
  }

  private static int TriggerSwivelsForVehicle(int vehiclePersistentId, bool isDocked)
  {
    var count = 0;
    for (var i = 0; i < SwivelScratch.Count; i++)
    {
      var target = SwivelScratch[i];
      if (target.ParentVehiclePersistentId != vehiclePersistentId) continue;
      if (TriggerSwivel(target.Zdo, isDocked))
      {
        count++;
      }
    }
    return count;
  }

  private static int TriggerWorldSwivelsNearStation(string stationId, bool isOccupied)
  {
    var stationPos = ResolveStationPosition(stationId);
    if (!stationPos.HasValue) return 0;

    var maxDist = Mathf.Max(1f, GetMaxDockDistance());
    var maxDistSq = maxDist * maxDist;
    var count = 0;

    for (var i = 0; i < SwivelScratch.Count; i++)
    {
      var target = SwivelScratch[i];
      if (target.ParentVehiclePersistentId != 0) continue;
      if ((target.WorldPosition - stationPos.Value).sqrMagnitude > maxDistSq) continue;
      if (TriggerSwivel(target.Zdo, isOccupied))
      {
        count++;
      }
    }

    return count;
  }

  private static bool IsServerAuthoritative()
  {
    return IsServerProvider != null
      ? IsServerProvider()
      : ZNet.instance == null || ZNet.instance.IsServer();
  }

  private static float GetMaxDockDistance()
  {
    return MaxDockDistanceProvider != null
      ? MaxDockDistanceProvider()
      : DockingConfig.DockRangeMeters;
  }

  private static Vector3? ResolveStationPosition(string stationId)
  {
    if (StationPositionProvider != null)
    {
      return StationPositionProvider(stationId);
    }

    if (VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) && station != null)
    {
      return station.transform.position;
    }

    return null;
  }

  private static bool TriggerSwivel(ZDO zdo, bool isDocked)
  {
    return TriggerSwivelProvider != null
      ? TriggerSwivelProvider(zdo, isDocked)
      : SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked);
  }

  private static void CollectCandidateSwivels(List<DockSwivelTarget> results)
  {
    if (CollectSwivelsProvider != null)
    {
      CollectSwivelsProvider(results);
      return;
    }

    SeenZdos.Clear();

    foreach (var kvp in SwivelComponentBridge.ZdoToComponent)
    {
      var zdo = kvp.Key;
      var bridge = kvp.Value;
      if (zdo == null || !zdo.IsValid() || !SeenZdos.Add(zdo.m_uid)) continue;

      var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
      var worldPos = bridge != null ? bridge.transform.position : zdo.GetPosition();
      results.Add(new DockSwivelTarget(zdo, parentId, worldPos));
    }

    foreach (var bridge in SwivelComponentBridge.ActiveInstances.Values)
    {
      if (bridge == null || !bridge.IsNetViewValid(out var netView)) continue;
      var zdo = netView.GetZDO();
      if (zdo == null || !zdo.IsValid() || !SeenZdos.Add(zdo.m_uid)) continue;

      var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
      results.Add(new DockSwivelTarget(zdo, parentId, bridge.transform.position));
    }

    // Dedicated servers and unloaded zones do not instantiate SwivelComponentBridge MonoBehaviours.
    if (ZDOMan.instance != null && ZDOMan.instance.m_objectsByID != null)
    {
      var swivelPrefabHash = PrefabNameHashes.Mechanism_Power_Consumer_Swivel;
      foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
      {
        if (zdo == null || !zdo.IsValid()) continue;
        if (zdo.GetPrefab() != swivelPrefabHash) continue;
        if (!SeenZdos.Add(zdo.m_uid)) continue;

        var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
        results.Add(new DockSwivelTarget(zdo, parentId, zdo.GetPosition()));
      }
    }
  }
}
