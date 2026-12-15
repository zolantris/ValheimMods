using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.Shared;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Server-authoritative controller for the Eitr Rail Network.
/// Mirrors PowerNetworkControllerIntegration: ticks in Update() (never FixedUpdate),
/// integrates with PowerSystemClusterManager to charge docked rail cars from Eitr power
/// networks, and broadcasts infrequent state snapshots over RailSystemRPC.
/// </summary>
[ExcludeFromCodeCoverage]
public class RailNetworkController : MonoBehaviour
{
  public static RailNetworkController? Instance { get; private set; }

  public RailNetworkSimulationCore Simulation { get; } = new();
  public int NetworkVersion { get; private set; }
  public event Action? OnNetworkChanged;

  private readonly Dictionary<string, ZDOID> _carZdoIds = new(StringComparer.Ordinal);
  private readonly Dictionary<string, ZDOID> _poleZdoIds = new(StringComparer.Ordinal);
  private readonly Dictionary<string, ZDOID> _stationZdoIds = new(StringComparer.Ordinal);
  private static readonly int RailGuidePolePrefabHash = RailPrefabNames.RailPylonTower.GetStableHashCode();
  private static readonly int RailStationPrefabHash = RailPrefabNames.RailStation.GetStableHashCode();
  private static readonly int RailPlatformPrefabHash = RailPrefabNames.RailPlatform.GetStableHashCode();
  private readonly HashSet<long> _syncedPeerIds = new();
  private readonly RailCarMovementDriverCore _unloadedPoseEvaluator = new();
  private float _nextServerTick;
  private float _nextUnloadedZdoSync;
  private float _nextPowerLinkRefresh;
  private float _lastTickTime;
  private string _loadedWorldKey = string.Empty;
  private const float ServerTickInterval = 0.25f;

  public static RailNetworkController? EnsureInstance()
  {
    if (Instance != null) return Instance;
    var go = new GameObject("ValheimVehicles_RailNetworkController");
    DontDestroyOnLoad(go);
    Instance = go.AddComponent<RailNetworkController>();
    go.AddComponent<RailVisualPolePool>();
    go.AddComponent<RailMapPinController>();
    go.AddComponent<RailUIPanel>();
    return Instance;
  }

  private void Awake()
  {
    if (Instance != null && Instance != this)
    {
      Destroy(gameObject);
      return;
    }
    Instance = this;
    ApplyConfigToGraph();
    ZdoWatchController.OnLoad += HandleZdoLoadedOrDeserialized;
    ZdoWatchController.OnDeserialize += HandleZdoLoadedOrDeserialized;
    ZdoWatchController.OnReset += HandleZdoReset;
  }

  private void OnDestroy()
  {
    ZdoWatchController.OnLoad -= HandleZdoLoadedOrDeserialized;
    ZdoWatchController.OnDeserialize -= HandleZdoLoadedOrDeserialized;
    ZdoWatchController.OnReset -= HandleZdoReset;
    if (Instance == this)
    {
      Instance = null;
    }
  }

  private void HandleZdoLoadedOrDeserialized(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return;
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    Server_SyncRailZdo(zdo);
  }

  private void HandleZdoReset(ZDO zdo)
  {
    if (zdo == null) return;
    RailZdoMigration.MigrateIfNeeded(zdo);
    var prefab = zdo.GetPrefab();
    if (prefab != RailGuidePolePrefabHash && prefab != RailStationPrefabHash && prefab != RailPlatformPrefabHash) return;

    if (prefab == RailGuidePolePrefabHash)
    {
      var poleId = zdo.GetString(RailZdoVars.RailPoleId, string.Empty);
      if (string.IsNullOrEmpty(poleId)) poleId = $"pole_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      _poleZdoIds.Remove(poleId);
    }
    else if (prefab == RailStationPrefabHash)
    {
      var stationId = zdo.GetString(RailZdoVars.RailStationId, string.Empty);
      if (string.IsNullOrEmpty(stationId)) stationId = $"station_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      _stationZdoIds.Remove(stationId);
    }
    else if (prefab == RailPlatformPrefabHash)
    {
      var carId = RailCarZdoSyncHelper.ResolveCarId(
        zdo.GetString(RailZdoVars.RailCarId, string.Empty),
        zdo.m_uid.UserID,
        zdo.m_uid.ID);
      _carZdoIds.Remove(carId);
    }
  }

  private bool Server_SyncRailZdo(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return false;
    RailZdoMigration.MigrateIfNeeded(zdo);
    var prefab = zdo.GetPrefab();

    if (prefab == RailGuidePolePrefabHash)
    {
      ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
      var poleId = zdo.GetString(RailZdoVars.RailPoleId, string.Empty);
      if (string.IsNullOrEmpty(poleId))
      {
        poleId = $"pole_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      }

      _poleZdoIds[poleId] = zdo.m_uid;
      var zdoLineId = zdo.GetString(RailZdoVars.RailPoleLineId, string.Empty);

      if (Simulation.GuidePoles.TryGetValue(poleId, out var existing) && existing != null)
      {
        var changed = false;
        var pos = zdo.GetPosition();
        if ((existing.Position - pos).sqrMagnitude > 0.01f)
        {
          existing.Position = pos;
          changed = true;
        }

        if (string.IsNullOrEmpty(existing.AssignedLineId) && !string.IsNullOrEmpty(zdoLineId))
        {
          existing.AssignedLineId = zdoLineId;
          changed = true;
        }
        else if (!string.IsNullOrEmpty(existing.AssignedLineId) &&
                 !string.Equals(existing.AssignedLineId, zdoLineId, StringComparison.Ordinal))
        {
          if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
          zdo.Set(RailZdoVars.RailPoleLineId, existing.AssignedLineId);
        }

        if (changed) Simulation.IsDirty = true;
        return changed;
      }

      var poleData = new RailGuidePoleData(poleId, zdo.GetPosition(), zdoLineId);
      return Simulation.RegisterOrUpdateGuidePole(poleData);
    }

    if (prefab == RailStationPrefabHash)
    {
      ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
      var stationId = zdo.GetString(RailZdoVars.RailStationId, string.Empty);
      if (string.IsNullOrEmpty(stationId))
      {
        stationId = $"station_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      }

      _stationZdoIds[stationId] = zdo.m_uid;
      if (Simulation.Graph.TryGetStation(stationId, out _)) return false;

      var stationName = zdo.GetString(RailZdoVars.RailStationName, string.Empty);
      if (string.IsNullOrWhiteSpace(stationName))
      {
        var existingStationNames = new List<string>(Simulation.Graph.Stations.Count);
        foreach (var st in Simulation.Graph.Stations.Values)
        {
          if (st != null && !string.IsNullOrWhiteSpace(st.Name))
          {
            existingStationNames.Add(st.Name);
          }
        }

        stationName = RailNameCatalog.PickUniqueDockStationName(existingStationNames, stationId);
        zdo.Set(RailZdoVars.RailStationName, stationName);
      }
      var dockOffset = zdo.GetVec3(RailZdoVars.RailDockOffset, RailConfig.GetDefaultStationDockOffset());
      var dockYawOffset = zdo.GetFloat(RailZdoVars.RailDockYawOffset, 0f);
      var stationData = new RailStationData(
        stationId,
        stationName,
        zdo.GetPosition(),
        zdo.GetRotation().eulerAngles.y,
        string.Empty,
        "default",
        dockOffset,
        dockYawOffset);
      var addedStation = Simulation.Graph.AddOrUpdateStation(stationData, out _);
      var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
      var attachedCars = RailCarZdoSyncHelper.TryAttachUnconnectedCarsNearStation(
        Simulation,
        stationId,
        TryGetCarZdoPosition,
        maxDockDist);
      if (attachedCars)
      {
        foreach (var car in Simulation.Cars.Values)
        {
          if (car != null && string.Equals(car.CurrentStationId, stationId, StringComparison.Ordinal))
          {
            PersistCarStationIdToZdo(car.CarId, stationId);
          }
        }
      }
      return addedStation || attachedCars;
    }

    if (prefab == RailPlatformPrefabHash)
    {
      return Server_SyncRailPlatformZdo(zdo);
    }

    return false;
  }

  private Vector3? TryGetCarZdoPosition(string carId)
  {
    if (string.IsNullOrEmpty(carId) || ZDOMan.instance == null) return null;
    if (!_carZdoIds.TryGetValue(carId, out var zdoId) || zdoId.IsNone()) return null;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null || !zdo.IsValid()) return null;
    return zdo.GetPosition();
  }

  private bool Server_SyncRailPlatformZdo(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return false;
    var pieceCount = zdo.GetInt(VehicleZdoVars.MBPieceCount, -1);
    if (pieceCount == 0) return false;

    ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
    var rawCarId = zdo.GetString(RailZdoVars.RailCarId, string.Empty);
    var carId = RailCarZdoSyncHelper.ResolveCarId(rawCarId, zdo.m_uid.UserID, zdo.m_uid.ID);
    _carZdoIds[carId] = zdo.m_uid;

    var defaultHeightOffset = RailConfig.DefaultHeightOffset?.Value ?? 0f;
    var defaultDisableDamage = RailConfig.DisableDamageCollidersByDefault?.Value ?? true;
    var snapshot = new RailCarZdoSnapshot
    {
      CarId = carId,
      VehicleName = zdo.GetString(VehicleCustomConfig.Key_VehicleName, string.Empty),
      PersistedStationId = zdo.GetString(RailZdoVars.RailCarStationId, string.Empty),
      Position = zdo.GetPosition(),
      ZdoUserId = zdo.m_uid.UserID,
      ZdoId = zdo.m_uid.ID,
      PieceCount = pieceCount,
      HeightOffset = zdo.GetFloat(RailZdoVars.RailHeightOffset, defaultHeightOffset),
      StationDockOffset = zdo.GetVec3(RailZdoVars.RailCarDockOffset, Vector3.zero),
      YawSmoothingSeconds = zdo.GetFloat(RailZdoVars.RailYawSmoothing, RailConfig.YawSmoothingSeconds?.Value ?? 0.5f),
      VerticalAlignMode = (RailVerticalAlignMode)zdo.GetInt(RailZdoVars.RailAlignMode, (int)(RailConfig.VerticalAlignMode?.Value ?? RailVerticalAlignMode.Bottom)),
      UseMinHeight = zdo.GetBool(RailZdoVars.RailUseMinHeight, false),
      MinHeight = zdo.GetFloat(RailZdoVars.RailMinHeight, 0f),
      DisableDamageColliders = zdo.GetBool(RailZdoVars.RailDisableDamageColliders, defaultDisableDamage)
    };

    var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
    var changed = RailCarZdoSyncHelper.TrySyncCarFromZdo(
      Simulation,
      in snapshot,
      RailConfig.DefaultRailSpeed?.Value ?? 12f,
      RailConfig.LocalWoodCapacity?.Value ?? 200f,
      RailConfig.OnboardEitrCapacity?.Value ?? 500f,
      maxDockDist,
      id =>
      {
        var existingCarNames = new List<string>(Simulation.Cars.Count);
        foreach (var existing in Simulation.Cars.Values)
        {
          if (existing != null && !string.IsNullOrWhiteSpace(existing.Name))
          {
            existingCarNames.Add(existing.Name);
          }
        }
        return RailNameCatalog.PickUniqueVehicleName(existingCarNames, id);
      });

    if (changed && Simulation.TryGetCar(carId, out var syncedCar) && syncedCar != null)
    {
      if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
      if (string.IsNullOrEmpty(rawCarId))
      {
        zdo.Set(RailZdoVars.RailCarId, carId);
      }
      if (string.IsNullOrWhiteSpace(snapshot.VehicleName) && !string.IsNullOrWhiteSpace(syncedCar.Name))
      {
        zdo.Set(VehicleCustomConfig.Key_VehicleName, syncedCar.Name);
      }
      if (!string.IsNullOrEmpty(syncedCar.CurrentStationId))
      {
        zdo.Set(RailZdoVars.RailCarStationId, syncedCar.CurrentStationId);
      }
    }

    return changed;
  }

  private void Server_ScanZdoWatcherForRailZdos()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    if (ZdoWatchController.Instance == null || ZDOMan.instance == null) return;

    var guids = ZdoWatchController.Instance.GetAllZdoIdGuids();
    var anyChanged = false;
    var deferredPlatformZdos = new List<ZDO>();

    // Pass 1: sync Stations and Guide Poles so the graph is populated before RailPlatforms resolve stations.
    foreach (var kvp in guids)
    {
      var zdo = ZDOMan.instance.GetZDO(kvp.Value);
      if (zdo == null || !zdo.IsValid()) continue;
      if (zdo.GetPrefab() == RailPlatformPrefabHash)
      {
        deferredPlatformZdos.Add(zdo);
        continue;
      }

      if (Server_SyncRailZdo(zdo))
      {
        anyChanged = true;
      }
    }

    // Pass 2: sync unloaded RailPlatform ZDOs now that all stations are registered.
    for (var i = 0; i < deferredPlatformZdos.Count; i++)
    {
      if (Server_SyncRailZdo(deferredPlatformZdos[i]))
      {
        anyChanged = true;
      }
    }

    if (anyChanged)
    {
      BroadcastAndNotify();
    }
  }

  private void PersistPoleAssignedLineIdToZdo(string poleId, string assignedLineId)
  {
    if (string.IsNullOrEmpty(poleId)) return;

    if (_poleZdoIds.TryGetValue(poleId, out var zdoId) && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailPoleLineId, assignedLineId ?? string.Empty);
      }
    }

    for (var i = 0; i < RailGuidePoleComponent.ActivePoles.Count; i++)
    {
      var comp = RailGuidePoleComponent.ActivePoles[i];
      if (comp != null && string.Equals(comp.PoleId, poleId, StringComparison.Ordinal))
      {
        comp.SaveAssignedLineIdToZdo(assignedLineId ?? string.Empty);
        break;
      }
    }
  }

  public void ApplyConfigToGraph()
  {
    Simulation.Graph.MinGuidePolesPerLine = RailConfig.MinGuidePolesPerLine?.Value ?? 2;
    Simulation.Graph.MaxPoleSpacing = RailConfig.MaxPoleSpacing?.Value ?? 120f;
  }

  public void RegisterCarZdo(string carId, ZDOID zdoId)
  {
    if (string.IsNullOrEmpty(carId) || zdoId.IsNone()) return;
    _carZdoIds[carId] = zdoId;
  }

  private void Update()
  {
    if (ZNet.instance == null) return;
    if (!ZNet.instance.IsServer()) return;

    // Ensure world snapshot is loaded once ZNet.GetWorldName() is populated.
    if (string.IsNullOrEmpty(_loadedWorldKey))
    {
      Server_LoadFromDisk();
    }

    // Automatically push full Rail Network snapshot to any newly connected / rejoining peer once ready.
    Server_SyncNewPeers();

    if (Time.time < _nextServerTick) return;
    var now = Time.time;
    var dt = _lastTickTime > 0f ? Mathf.Clamp(now - _lastTickTime, 0f, 5f) : ServerTickInterval;
    _lastTickTime = now;
    _nextServerTick = now + ServerTickInterval;

    ApplyConfigToGraph();
    EnsureLogisticsProviderWired();
    var ticks = ZNet.instance.GetTime().Ticks;
    var fuelConfig = RailConfig.GetFuelConfig();
    var scheduleConfig = RailConfig.GetScheduleConfig();
    var defaultSpeed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
    var dwellSeconds = RailConfig.StationDwellSeconds?.Value ?? 5f;
    var dayFraction = EnvMan.instance != null ? EnvMan.instance.GetDayFraction() : 0.5f;

    var changed = Simulation.ServerStep(
      ticks,
      dt,
      defaultSpeed,
      dwellSeconds,
      in fuelConfig,
      GetAvailablePowerNetworkEnergy,
      ConsumePowerNetworkEnergy,
      scheduleConfig,
      dayFraction,
      GetAvailableOnboardCarEnergy,
      ConsumeOnboardCarEnergy);

    if (changed || Simulation.IsDirty)
    {
      Simulation.IsDirty = false;
      foreach (var car in Simulation.Cars.Values)
      {
        if (car != null && !string.IsNullOrEmpty(car.CurrentStationId))
        {
          PersistCarStationIdToZdo(car.CarId, car.CurrentStationId);
        }
      }
      Server_UpdateUnloadedCarZdoPositions(ticks);
      BroadcastAndNotify();
    }

    var zdoSyncInterval = RailConfig.UnloadedZoneSyncIntervalSeconds?.Value ?? 4f;
    if (now >= _nextUnloadedZdoSync)
    {
      _nextUnloadedZdoSync = now + Mathf.Max(1f, zdoSyncInterval);
      Server_UpdateUnloadedCarZdoPositions(ticks);
    }

    if (now >= _nextPowerLinkRefresh)
    {
      _nextPowerLinkRefresh = now + 2f;
      var powerChanged = Server_RefreshStationPowerLinks();
      var onboardChanged = Server_RefreshCarOnboardPower();
      var prunedCars = Server_PruneDestroyedCars();
      if (powerChanged || onboardChanged || prunedCars)
      {
        BroadcastAndNotify();
      }
    }
  }

  public void Client_ApplySnapshot(RailNetworkSnapshot? snapshot)
  {
    ApplyConfigToGraph();
    Simulation.ImportSnapshot(snapshot);
    NetworkVersion++;

    // Keep loaded Guide Pole ZDOs aligned with server-authoritative Rail IDs.
    for (var i = 0; i < RailGuidePoleComponent.ActivePoles.Count; i++)
    {
      var comp = RailGuidePoleComponent.ActivePoles[i];
      if (comp != null && !string.IsNullOrEmpty(comp.PoleId) &&
          Simulation.GuidePoles.TryGetValue(comp.PoleId, out var poleData))
      {
        comp.SaveAssignedLineIdToZdo(poleData.AssignedLineId);
      }
    }

    OnNetworkChanged?.Invoke();
  }

  public bool Server_RegisterStation(RailStationData station, out string error)
  {
    ApplyConfigToGraph();
    if (!Simulation.Graph.AddOrUpdateStation(station, out error)) return false;
    BroadcastAndNotify();
    return true;
  }

  public void Server_RemoveStation(string stationId)
  {
    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    if (Simulation.RemoveStationAndResetAffectedCars(stationId, ticks))
    {
      BroadcastAndNotify();
    }
  }

  public void Server_SetStationNetwork(string stationId, string railNetworkId)
  {
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;
    station.RailNetworkId = string.IsNullOrWhiteSpace(railNetworkId) ? "default" : railNetworkId.Trim();
    BroadcastAndNotify();
  }

  public void Server_RegisterGuidePole(RailGuidePoleData pole)
  {
    if (pole == null) return;
    if (Simulation.RegisterOrUpdateGuidePole(pole))
    {
      BroadcastAndNotify();
    }
  }

  public bool Server_AssignGuidePoleToLine(string poleId, string lineId, out string error)
  {
    ApplyConfigToGraph();
    if (!Simulation.AssignGuidePoleToLine(poleId, lineId, out error))
    {
      return false;
    }

    // Persist assigned Rail ID directly to the Guide Pole ZDO (loaded or unloaded) as well as the world JSON snapshot.
    PersistPoleAssignedLineIdToZdo(poleId, Simulation.GuidePoles[poleId].AssignedLineId);

    BroadcastAndNotify();
    return true;
  }

  public bool Server_ConnectUsingRegisteredPoles(
    string lineId,
    string stationAId,
    string stationBId,
    out string error,
    RailLineDirectionMode directionMode = RailLineDirectionMode.BiDirectional)
  {
    ApplyConfigToGraph();
    var corridorHalfWidth = Mathf.Max(50f, (RailConfig.MaxPoleSpacing?.Value ?? 100f) * 0.75f);
    if (!Simulation.ConnectStationsUsingRegisteredPoles(lineId, stationAId, stationBId, corridorHalfWidth, out _, out error, directionMode))
    {
      return false;
    }
    foreach (var pole in Simulation.GuidePoles.Values)
    {
      if (pole != null && string.Equals(pole.AssignedLineId, lineId, StringComparison.Ordinal))
      {
        PersistPoleAssignedLineIdToZdo(pole.PoleId, lineId);
      }
    }
    BroadcastAndNotify();
    return true;
  }

  public void Server_RemoveGuidePoleAt(Vector3 polePosition)
  {
    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    if (Simulation.RemoveGuidePoleAtPosition(polePosition, matchRadius: 2.5f, ticks))
    {
      BroadcastAndNotify();
    }
  }

  public void Server_RenameStation(string stationId, string newName)
  {
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;
    station.Name = string.IsNullOrWhiteSpace(newName) ? station.StationId : newName.Trim();

    // Persist station name directly to its ZDO so it survives even without the JSON snapshot.
    if (_stationZdoIds.TryGetValue(stationId, out var zdoId) && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null)
      {
        zdo.Set(RailZdoVars.RailStationName, station.Name);
      }
    }

    var stations = FindObjectsOfType<RailStationComponent>();
    for (var i = 0; i < stations.Length; i++)
    {
      if (stations[i] != null && string.Equals(stations[i].StationId, stationId, StringComparison.Ordinal))
      {
        stations[i].ApplyStationName(station.Name);
      }
    }

    BroadcastAndNotify();
  }

  public void Server_RenameCar(string carId, string newName)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    var resolvedName = RailCarNaming.ResolveCarName(newName, car.CarId);
    car.Name = resolvedName;

    // Persist directly to the vehicle's canonical VehicleName ZDO key so VehicleConfig, MapPinSync, and Rail UI stay in sync.
    var zdoId = ZDOID.None;
    if (_carZdoIds.TryGetValue(carId, out var registeredZdoId) && registeredZdoId != ZDOID.None)
    {
      zdoId = registeredZdoId;
    }
    else if (car.ZdoUserId != 0L || car.ZdoId != 0u)
    {
      zdoId = new ZDOID(car.ZdoUserId, car.ZdoId);
    }

    if (zdoId != ZDOID.None && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(VehicleCustomConfig.Key_VehicleName, resolvedName);
      }
    }

    var drivers = FindObjectsOfType<RailCarMovementDriver>();
    for (var i = 0; i < drivers.Length; i++)
    {
      if (drivers[i] != null && string.Equals(drivers[i].CarId, carId, StringComparison.Ordinal))
      {
        drivers[i].ApplyVehicleName(resolvedName);
      }
    }

    BroadcastAndNotify();
  }

  public void Server_UpdateStationDockOffset(string stationId, Vector3 dockOffset)
  {
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;
    if (!RailSplineEvaluator.IsFinite(dockOffset)) return;

    station.DockOffset = new Vector3(
      Mathf.Clamp(dockOffset.x, -30f, 30f),
      Mathf.Clamp(dockOffset.y, -10f, 30f),
      Mathf.Clamp(dockOffset.z, -30f, 30f));

    // Recalculate incident line lengths with updated dock endpoint.
    Simulation.Graph.AddOrUpdateStation(station, out _);

    // Persist to loaded station ZDO if present.
    var stations = FindObjectsByType<RailStationComponent>(FindObjectsSortMode.None);
    for (var i = 0; i < stations.Length; i++)
    {
      if (string.Equals(stations[i].StationId, stationId, StringComparison.Ordinal))
      {
        var nv = stations[i].GetComponent<ZNetView>();
        if (nv != null && nv.IsValid())
        {
          var zdo = nv.GetZDO();
          if (zdo != null) zdo.Set(RailZdoVars.RailDockOffset, station.DockOffset);
        }
        break;
      }
    }

    BroadcastAndNotify();
  }

  public void Server_UpdateStationDockYawOffset(string stationId, float dockYawOffsetDegrees)
  {
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;
    if (float.IsNaN(dockYawOffsetDegrees) || float.IsInfinity(dockYawOffsetDegrees)) return;

    station.DockYawOffsetDegrees = RailStationData.NormalizeYawDegrees(dockYawOffsetDegrees);
    Simulation.Graph.AddOrUpdateStation(station, out _);

    var stations = FindObjectsByType<RailStationComponent>(FindObjectsSortMode.None);
    for (var i = 0; i < stations.Length; i++)
    {
      if (string.Equals(stations[i].StationId, stationId, StringComparison.Ordinal))
      {
        var nv = stations[i].GetComponent<ZNetView>();
        if (nv != null && nv.IsValid())
        {
          var zdo = nv.GetZDO();
          if (zdo != null) zdo.Set(RailZdoVars.RailDockYawOffset, station.DockYawOffsetDegrees);
        }
        break;
      }
    }

    BroadcastAndNotify();
  }

  public bool Server_AddOrUpdateLine(
    string lineId,
    string stationAId,
    string stationBId,
    IReadOnlyList<Vector3> guidePoles,
    out string error,
    string? colorHex = null,
    bool isRemoteBuilt = false,
    RailLineDirectionMode directionMode = RailLineDirectionMode.BiDirectional)
  {
    ApplyConfigToGraph();
    if (!Simulation.Graph.AddOrUpdateLine(lineId, stationAId, stationBId, guidePoles, out _, out error, colorHex, isRemoteBuilt, directionMode))
    {
      return false;
    }
    var updatedPoles = Simulation.SyncPoleAssignmentsForLine(lineId, guidePoles);
    for (var i = 0; i < updatedPoles.Count; i++)
    {
      PersistPoleAssignedLineIdToZdo(updatedPoles[i].PoleId, lineId);
    }
    BroadcastAndNotify();
    return true;
  }

  public void Server_RemoveLine(string lineId)
  {
    var releasedPoleIds = new List<string>();
    foreach (var pole in Simulation.GuidePoles.Values)
    {
      if (pole != null && string.Equals(pole.AssignedLineId, lineId, StringComparison.Ordinal))
      {
        releasedPoleIds.Add(pole.PoleId);
      }
    }

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    if (Simulation.RemoveLineAndResetAffectedCars(lineId, ticks))
    {
      for (var i = 0; i < releasedPoleIds.Count; i++)
      {
        PersistPoleAssignedLineIdToZdo(releasedPoleIds[i], string.Empty);
      }
      BroadcastAndNotify();
    }
  }

  public bool Server_DispatchCar(string carId, string targetStationId, bool isAutoDispatch, out string error)
  {
    if (ZNet.instance == null)
    {
      error = "ZNet not initialized.";
      return false;
    }

    // Ensure stations and onboard vehicle storages have up-to-date power data before checking power.
    Server_RefreshStationPowerLinks();
    Server_RefreshCarOnboardPower();

    var fuelConfig = RailConfig.GetFuelConfig();
    var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
    var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
    var ok = Simulation.DispatchCarToStation(
      carId,
      targetStationId,
      ZNet.instance.GetTime().Ticks,
      isAutoDispatch,
      speed,
      dwell,
      in fuelConfig,
      out _,
      out error,
      GetAvailablePowerNetworkEnergy,
      ConsumePowerNetworkEnergy,
      GetAvailableOnboardCarEnergy,
      ConsumeOnboardCarEnergy);

    if (ok)
    {
      BroadcastAndNotify();
    }
    return ok;
  }

  public bool Server_HandleControlAction(string carId, RailControlAction action, out string error)
  {
    error = string.Empty;
    if (ZNet.instance == null)
    {
      error = "ZNet not initialized.";
      return false;
    }

    var ticks = ZNet.instance.GetTime().Ticks;
    var fuelConfig = RailConfig.GetFuelConfig();
    var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
    var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;

    Server_RefreshStationPowerLinks();
    Server_RefreshCarOnboardPower();

    var ok = action switch
    {
      RailControlAction.Stop => Simulation.StopCar(carId, ticks),
      RailControlAction.Resume => Simulation.ResumeCar(carId, ticks, in fuelConfig, out error, GetAvailableOnboardCarEnergy, ConsumeOnboardCarEnergy),
      RailControlAction.ContinueNext => Simulation.ContinueToNextStation(
        carId,
        ticks,
        speed,
        dwell,
        in fuelConfig,
        out error,
        GetAvailablePowerNetworkEnergy,
        ConsumePowerNetworkEnergy,
        GetAvailableOnboardCarEnergy,
        ConsumeOnboardCarEnergy),
      _ => false
    };

    if (ok)
    {
      BroadcastAndNotify();
    }
    return ok;
  }

  public void Server_AddWoodFuel(string carId, string itemPrefabName, int count)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    var baseValue = RailConfig.BaseWoodItemFuelValue?.Value ?? 10f;
    if (RailPowerAndFuelModel.AddWoodFuel(car, itemPrefabName, count, baseValue) > 0f)
    {
      BroadcastAndNotify();
    }
  }

  public void SetLogisticsQueryProvider(IRailLogisticsQueryProvider? provider)
  {
    Simulation.LogisticsProvider = provider ?? new StubRailLogisticsQueryProvider(false);
  }

  private void EnsureLogisticsProviderWired()
  {
    if (Simulation.LogisticsProvider is StubRailLogisticsQueryProvider &&
        Logistics.LogisticsManager.Instance != null)
    {
      Simulation.LogisticsProvider = new LogisticsRailQueryAdapter(Simulation);
    }
  }

  public void Server_UpdateCarSchedule(string carId, RailPlatformSchedule schedule)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var ticks = ZNet.instance.GetTime().Ticks;
    if (Simulation.UpdateCarSchedule(carId, schedule, ticks))
    {
      BroadcastAndNotify();
    }
  }

  public void Server_SetCarScheduleEnabled(string carId, bool enabled)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var ticks = ZNet.instance.GetTime().Ticks;
    if (Simulation.SetCarScheduleEnabled(carId, enabled, ticks))
    {
      BroadcastAndNotify();
    }
  }

  public void OnWorldStarted()
  {
    if (ZNet.instance == null) return;
    ApplyConfigToGraph();

    if (ZNet.instance.IsServer())
    {
      Server_LoadFromDisk();
    }
    else
    {
      ZdoWatchController.Instance?.RequestAllPersistentZdosFromServer();
      RailSystemRPC.RequestFullSync();
    }
  }

  public void Server_RegisterCar(RailCarState car)
  {
    if (car == null) return;
    if (car.ZdoUserId != 0 || car.ZdoId != 0)
    {
      _carZdoIds[car.CarId] = new ZDOID(car.ZdoUserId, car.ZdoId);
    }
    if (Simulation.RegisterOrUpdateCar(car))
    {
      if (!string.IsNullOrEmpty(car.CurrentStationId))
      {
        PersistCarStationIdToZdo(car.CarId, car.CurrentStationId);
      }
      BroadcastAndNotify();
    }
  }

  private void PersistCarStationIdToZdo(string carId, string stationId)
  {
    if (string.IsNullOrEmpty(carId) || ZDOMan.instance == null) return;
    if (!_carZdoIds.TryGetValue(carId, out var zdoId) || zdoId.IsNone()) return;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null || !zdo.IsValid()) return;
    var current = zdo.GetString(RailZdoVars.RailCarStationId, string.Empty);
    if (string.Equals(current, stationId ?? string.Empty, StringComparison.Ordinal)) return;
    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
    zdo.Set(RailZdoVars.RailCarStationId, stationId ?? string.Empty);
  }

  public void Server_RemoveCar(string carId)
  {
    _carZdoIds.Remove(carId);
    if (Simulation.RemoveCar(carId))
    {
      BroadcastAndNotify();
    }
  }

  /// <summary>
  /// Called from ZDOMan.DestroyZDO prefix so rail vehicles, manually placed guide poles,
  /// and stations are immediately removed from the network when ZDOMan deletes their ZDO.
  /// </summary>
  public void HandleZdoDestroyed(ZDO zdo)
  {
    if (zdo == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;
    RailZdoMigration.MigrateIfNeeded(zdo);
    var prefab = zdo.GetPrefab();
    var uid = zdo.m_uid;

    if (prefab == RailPrefabNames.RailPlatform.GetStableHashCode())
    {
      var carId = zdo.GetString(RailZdoVars.RailCarId, string.Empty);
      if (string.IsNullOrEmpty(carId))
      {
        foreach (var kvp in _carZdoIds)
        {
          if (kvp.Value == uid)
          {
            carId = kvp.Key;
            break;
          }
        }
      }
      if (!string.IsNullOrEmpty(carId))
      {
        Server_RemoveCar(carId);
      }
      return;
    }

    if (prefab == RailPrefabNames.RailPylonTower.GetStableHashCode())
    {
      var poleId = zdo.GetString(RailZdoVars.RailPoleId, string.Empty);
      if (string.IsNullOrEmpty(poleId))
      {
        foreach (var kvp in _poleZdoIds)
        {
          if (kvp.Value == uid)
          {
            poleId = kvp.Key;
            break;
          }
        }
      }
      if (!string.IsNullOrEmpty(poleId))
      {
        _poleZdoIds.Remove(poleId);
        Server_RemoveGuidePoleAt(zdo.GetPosition());
      }
      return;
    }

    if (prefab == RailPrefabNames.RailStation.GetStableHashCode())
    {
      var stationId = zdo.GetString(RailZdoVars.RailStationId, string.Empty);
      if (string.IsNullOrEmpty(stationId))
      {
        foreach (var kvp in _stationZdoIds)
        {
          if (kvp.Value == uid)
          {
            stationId = kvp.Key;
            break;
          }
        }
      }
      if (!string.IsNullOrEmpty(stationId))
      {
        Server_RemoveStation(stationId);
      }
    }
  }

  /// <summary>
  /// Removes any rail car whose backing ZDO no longer exists in ZDOMan (deleted/broken vehicle).
  /// Unloaded zones retain their ZDO in ZDOMan, so unloaded rail cars are never pruned.
  /// </summary>
  private bool Server_PruneDestroyedCars()
  {
    if (ZDOMan.instance == null) return false;
    var toRemove = new List<string>();
    foreach (var car in Simulation.Cars.Values)
    {
      ZDOID zdoId;
      if (_carZdoIds.TryGetValue(car.CarId, out var mapped) && !mapped.IsNone())
      {
        zdoId = mapped;
      }
      else if (car.ZdoUserId != 0 || car.ZdoId != 0)
      {
        zdoId = new ZDOID(car.ZdoUserId, car.ZdoId);
        _carZdoIds[car.CarId] = zdoId;
      }
      else if (RailCarMovementDriverCore.TryParseCarIdZdo(car.CarId, out var parsedUserId, out var parsedId))
      {
        zdoId = new ZDOID(parsedUserId, parsedId);
        car.ZdoUserId = parsedUserId;
        car.ZdoId = parsedId;
        _carZdoIds[car.CarId] = zdoId;
      }
      else
      {
        // Legacy or orphaned car with no ZDOID: adopt from a loaded driver if one exists, otherwise prune.
        var adopted = false;
        for (var i = 0; i < RailCarMovementDriver.ActiveDrivers.Count; i++)
        {
          var drv = RailCarMovementDriver.ActiveDrivers[i];
          if (drv != null && string.Equals(drv.CarId, car.CarId, StringComparison.Ordinal) && !drv.ZdoId.IsNone())
          {
            zdoId = drv.ZdoId;
            car.ZdoUserId = zdoId.UserID;
            car.ZdoId = zdoId.ID;
            _carZdoIds[car.CarId] = zdoId;
            adopted = true;
            break;
          }
        }

        if (!adopted)
        {
          toRemove.Add(car.CarId);
          continue;
        }
        zdoId = _carZdoIds[car.CarId];
      }

      var zdo = ZDOMan.instance.GetZDO(zdoId);
      var railPlatformHash = RailPrefabNames.RailPlatform.GetStableHashCode();
      if (zdo == null || !zdo.IsValid() || zdo.GetPrefab() != railPlatformHash)
      {
        toRemove.Add(car.CarId);
        continue;
      }

      var zdoCarId = zdo.GetString(RailZdoVars.RailCarId, string.Empty);
      if (!string.IsNullOrEmpty(zdoCarId) && !string.Equals(zdoCarId, car.CarId, StringComparison.Ordinal))
      {
        toRemove.Add(car.CarId);
        continue;
      }

      // Prune orphaned 0-piece RailPlatform ZDOs (e.g. left behind after all pieces were destroyed).
      if (zdo.GetInt(VehicleZdoVars.MBPieceCount, -1) == 0)
      {
        if (ZNetScene.instance != null)
        {
          var inst = ZNetScene.instance.FindInstance(zdoId);
          if (inst != null)
          {
            ZNetScene.instance.Destroy(inst);
          }
          else
          {
            ZDOMan.instance.DestroyZDO(zdo);
          }
        }
        else
        {
          ZDOMan.instance.DestroyZDO(zdo);
        }
        toRemove.Add(car.CarId);
      }
    }

    for (var i = 0; i < toRemove.Count; i++)
    {
      _carZdoIds.Remove(toRemove[i]);
      Simulation.RemoveCar(toRemove[i]);
    }

    return toRemove.Count > 0;
  }

  public void Server_SubscribeCarToNetwork(string carId, string railNetworkId)
  {
    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    if (Simulation.SubscribeCarToNetwork(carId, railNetworkId, ticks))
    {
      BroadcastAndNotify();
    }
  }

  public void Server_DockCarToStation(string carId, string stationId)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    if (!Simulation.CanCarAccessStation(car, stationId)) return;
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;

    // Reject docking if the rail car is too far away from the station.
    var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
    if (_carZdoIds.TryGetValue(carId, out var zdoId) && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && !RailCarMovementDriverCore.IsWithinDockingRange(zdo.GetPosition(), station.Position, maxDockDist))
      {
        return;
      }
    }

    car.CurrentStationId = stationId;
    car.ActiveLineId = string.Empty;
    car.StopProgressDistance = 0f;
    car.ItineraryStationIds.Clear();
    car.CurrentLegIndex = 0;
    car.Status = RailCarStatus.Docked;
    PersistCarStationIdToZdo(carId, stationId);
    BroadcastAndNotify();
  }

  public void Server_UpdateCarSettings(string carId, float heightOffset, bool useMinHeight, float minHeight, bool disableDamageColliders)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;

    car.HeightOffset = Mathf.Clamp(float.IsNaN(heightOffset) ? 0f : heightOffset, -50f, 200f);
    car.UseMinHeight = useMinHeight;
    car.MinHeight = Mathf.Clamp(float.IsNaN(minHeight) ? 0f : minHeight, -500f, 5000f);
    car.DisableDamageColliders = disableDamageColliders;

    // Persist directly to the vehicle ZDO as well as the world Rail snapshot.
    if (_carZdoIds.TryGetValue(carId, out var zdoId) && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailHeightOffset, car.HeightOffset);
        zdo.Set(RailZdoVars.RailUseMinHeight, car.UseMinHeight);
        zdo.Set(RailZdoVars.RailMinHeight, car.MinHeight);
        zdo.Set(RailZdoVars.RailDisableDamageColliders, car.DisableDamageColliders);
      }
    }

    BroadcastAndNotify();
  }

  public void Server_UpdateCarDockOffset(string carId, Vector3 dockOffset)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    if (!RailSplineEvaluator.IsFinite(dockOffset)) return;

    car.StationDockOffset = new Vector3(
      Mathf.Clamp(dockOffset.x, -30f, 30f),
      Mathf.Clamp(dockOffset.y, -10f, 30f),
      Mathf.Clamp(dockOffset.z, -30f, 30f));

    if (_carZdoIds.TryGetValue(carId, out var zdoId) && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailCarDockOffset, car.StationDockOffset);
      }
    }

    BroadcastAndNotify();
  }

  public void Server_UpdateCarAlignment(string carId, float yawSmoothingSeconds, int alignMode)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;

    car.YawSmoothingSeconds = Mathf.Clamp(float.IsNaN(yawSmoothingSeconds) ? 0f : yawSmoothingSeconds, 0f, 5f);
    car.VerticalAlignMode = System.Enum.IsDefined(typeof(RailVerticalAlignMode), alignMode)
      ? (RailVerticalAlignMode)alignMode
      : RailVerticalAlignMode.Bottom;

    if (_carZdoIds.TryGetValue(carId, out var zdoId) && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailYawSmoothing, car.YawSmoothingSeconds);
        zdo.Set(RailZdoVars.RailAlignMode, (int)car.VerticalAlignMode);
      }
    }

    BroadcastAndNotify();
  }

  public void Server_SaveToDisk()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var worldKey = GetWorldKey();
    if (string.IsNullOrEmpty(_loadedWorldKey) || !string.Equals(_loadedWorldKey, worldKey, StringComparison.Ordinal))
    {
      // Never overwrite the persisted world snapshot before Server_LoadFromDisk() has loaded it.
      return;
    }

    var path = GetWorldPersistencePath();
    if (string.IsNullOrEmpty(path)) return;

    try
    {
      var dir = Path.GetDirectoryName(path);
      if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
      {
        Directory.CreateDirectory(dir);
      }

      var json = RailJsonSerializer.Serialize(Simulation.ExportSnapshot(), pretty: true);
      File.WriteAllText(path, json);
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"[RailNetworkController] Failed to save rail network snapshot: {e}");
    }
  }

  public void Server_LoadFromDisk()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var worldName = ZNet.instance.GetWorldName();
    if (string.IsNullOrEmpty(worldName)) return;

    var worldKey = GetWorldKey();
    if (string.Equals(_loadedWorldKey, worldKey, StringComparison.Ordinal)) return;
    _loadedWorldKey = worldKey;
    _syncedPeerIds.Clear();

    Simulation.Clear();
    var path = GetWorldPersistencePath();
    if (string.IsNullOrEmpty(path) || !File.Exists(path))
    {
      LoggerProvider.LogInfo($"[RailNetworkController] No existing rail network save at '{path}'.");
      Server_ScanZdoWatcherForRailZdos();
      return;
    }

    try
    {
      var json = File.ReadAllText(path);
      var snapshot = RailJsonSerializer.Deserialize<RailNetworkSnapshot>(json);
      Simulation.ImportSnapshot(snapshot);
      NetworkVersion++;
      LoggerProvider.LogInfo($"[RailNetworkController] Loaded {Simulation.Graph.Stations.Count} station(s), {Simulation.Graph.Lines.Count} line(s), {Simulation.GuidePoles.Count} pole(s), {Simulation.Cars.Count} car(s) from '{path}'.");
      Server_ScanZdoWatcherForRailZdos();
      if (Server_PruneDestroyedCars())
      {
        Server_SaveToDisk();
      }
      OnNetworkChanged?.Invoke();
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"[RailNetworkController] Failed to load rail network snapshot: {e}");
    }
  }

  private void Server_SyncNewPeers()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var peers = ZNet.instance.m_peers;
    if (peers == null) return;

    // Prune disconnected peers so rejoining players always receive a fresh full sync.
    if (_syncedPeerIds.Count > 0)
    {
      var activeIds = new HashSet<long>();
      for (var i = 0; i < peers.Count; i++)
      {
        if (peers[i] != null && peers[i].IsReady())
        {
          activeIds.Add(peers[i].m_uid);
        }
      }
      _syncedPeerIds.RemoveWhere(id => !activeIds.Contains(id));
    }

    for (var i = 0; i < peers.Count; i++)
    {
      var peer = peers[i];
      if (peer == null || !peer.IsReady()) continue;
      if (_syncedPeerIds.Add(peer.m_uid))
      {
        RailSystemRPC.BroadcastSnapshot(Simulation.ExportSnapshot(), peer.m_uid);
      }
    }
  }

  private static string GetWorldKey()
  {
    var worldName = ZNet.instance != null ? ZNet.instance.GetWorldName() : string.Empty;
    var worldUid = ZNet.instance != null ? ZNet.instance.GetWorldUID().ToString() : "0";
    return $"{worldName}_{worldUid}";
  }

  private static string GetWorldPersistencePath()
  {
    if (ZNet.instance == null) return string.Empty;
    var worldName = ZNet.instance.GetWorldName();
    if (string.IsNullOrEmpty(worldName)) return string.Empty;

    var safeName = string.Join("_", worldName.Split(Path.GetInvalidFileNameChars()));
    var root = Path.Combine(Utils.GetSaveDataPath(FileHelpers.FileSource.Local), "ValheimVehicles", "RailNetworks");
    return Path.Combine(root, $"{safeName}_{ZNet.instance.GetWorldUID()}.json");
  }

  private void BroadcastAndNotify()
  {
    NetworkVersion++;
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      Server_SaveToDisk();
      RailSystemRPC.BroadcastSnapshot(Simulation.ExportSnapshot());
    }
    OnNetworkChanged?.Invoke();
  }

  /// <summary>
  /// Discovers nearby Eitr Power Storages, Power Generators (Sources), or Power Pylons
  /// for every Rail Station using PowerSystemClusterManager.Networks (authoritative cluster keys
  /// &amp; ZDO positions, works across unloaded zones even when in-memory data.NetworkId is unset).
  /// </summary>
  private bool Server_RefreshStationPowerLinks()
  {
    var range = Mathf.Max(60f, PowerSystemConfig.PowerPylonRange?.Value ?? 60f);
    var rangeSq = range * range;
    var anyChanged = false;

    foreach (var station in Simulation.Graph.Stations.Values)
    {
      var bestDistSq = rangeSq;
      var bestNetId = string.Empty;

      foreach (var kvp in PowerSystemClusterManager.Networks)
      {
        var netId = kvp.Key;
        var zdos = kvp.Value;
        if (string.IsNullOrEmpty(netId) || zdos == null) continue;

        for (var i = 0; i < zdos.Count; i++)
        {
          var zdo = zdos[i];
          if (zdo == null || !zdo.IsValid()) continue;
          var dSq = (zdo.GetPosition() - station.Position).sqrMagnitude;
          if (dSq < bestDistSq)
          {
            bestDistSq = dSq;
            bestNetId = netId;
          }
        }
      }

      if (!string.Equals(station.PowerNetworkId, bestNetId, StringComparison.Ordinal))
      {
        station.PowerNetworkId = bestNetId;
        anyChanged = true;
      }
    }

    return anyChanged;
  }

  /// <summary>
  /// Resolves the backing vehicle ZDO and persistent vehicle ID for a Rail Car.
  /// </summary>
  private bool TryGetCarPersistentId(RailCarState car, out int persistentId)
  {
    persistentId = 0;
    if (car == null || ZDOMan.instance == null) return false;

    ZDOID zdoId;
    if (_carZdoIds.TryGetValue(car.CarId, out var mapped) && !mapped.IsNone())
    {
      zdoId = mapped;
    }
    else if (car.ZdoUserId != 0 || car.ZdoId != 0)
    {
      zdoId = new ZDOID(car.ZdoUserId, car.ZdoId);
      _carZdoIds[car.CarId] = zdoId;
    }
    else
    {
      return false;
    }

    var carZdo = ZDOMan.instance.GetZDO(zdoId);
    if (carZdo == null || !carZdo.IsValid()) return false;
    return ZdoWatchController.GetPersistentID(carZdo, out persistentId) && persistentId != 0;
  }

  /// <summary>
  /// Scans Power Storages and Power Generators built directly onto each Rail Platform vehicle
  /// (matched via MBParentId == vehicle persistent ZDO ID, works in loaded and unloaded zones)
  /// and syncs their live Eitr energy &amp; capacity into RailCarState.
  /// </summary>
  private bool Server_RefreshCarOnboardPower()
  {
    var anyChanged = false;
    var storages = PowerSystemRegistry.GetAllStorages();

    foreach (var car in Simulation.Cars.Values)
    {
      var totalEnergy = 0f;
      var totalCapacity = 0f;

      if (TryGetCarPersistentId(car, out var persistentId))
      {
        for (var i = 0; i < storages.Count; i++)
        {
          var storage = storages[i];
          var zdo = storage?.zdo;
          if (zdo == null || !zdo.IsValid()) continue;
          if (zdo.GetInt(VehicleZdoVars.MBParentId, 0) != persistentId) continue;

          var zdoEnergy = zdo.GetFloat(VehicleZdoVars.PowerSystem_Energy, storage!.Energy);
          var zdoCap = zdo.GetFloat(VehicleZdoVars.PowerSystem_EnergyCapacity, storage.EnergyCapacity);
          var energy = Mathf.Max(0f, Mathf.Max(storage.Energy, zdoEnergy));
          var cap = Mathf.Max(0f, Mathf.Max(storage.EnergyCapacity, zdoCap));
          totalEnergy += energy;
          totalCapacity += cap;
        }
      }

      if (Mathf.Abs(car.OnboardStorageEitr - totalEnergy) > 0.05f ||
          Mathf.Abs(car.OnboardStorageCapacity - totalCapacity) > 0.05f)
      {
        car.OnboardStorageEitr = totalEnergy;
        car.OnboardStorageCapacity = totalCapacity;
        anyChanged = true;
      }
    }

    return anyChanged;
  }

  private float GetAvailableOnboardCarEnergy(string carId)
  {
    if (string.IsNullOrEmpty(carId) || !Simulation.TryGetCar(carId, out var car) || car == null) return 0f;
    if (!TryGetCarPersistentId(car, out var persistentId)) return 0f;

    var total = 0f;
    var storages = PowerSystemRegistry.GetAllStorages();
    for (var i = 0; i < storages.Count; i++)
    {
      var storage = storages[i];
      var zdo = storage?.zdo;
      if (zdo == null || !zdo.IsValid()) continue;
      if (zdo.GetInt(VehicleZdoVars.MBParentId, 0) != persistentId) continue;

      var zdoEnergy = zdo.GetFloat(VehicleZdoVars.PowerSystem_Energy, storage!.Energy);
      total += Mathf.Max(0f, Mathf.Max(storage.Energy, zdoEnergy));
    }

    return total;
  }

  private void ConsumeOnboardCarEnergy(string carId, float amount)
  {
    if (string.IsNullOrEmpty(carId) || amount <= 0f) return;
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    if (!TryGetCarPersistentId(car, out var persistentId)) return;

    var remaining = amount;
    var storages = PowerSystemRegistry.GetAllStorages();
    for (var i = 0; i < storages.Count && remaining > 0.0001f; i++)
    {
      var storage = storages[i];
      var zdo = storage?.zdo;
      if (zdo == null || !zdo.IsValid()) continue;
      if (zdo.GetInt(VehicleZdoVars.MBParentId, 0) != persistentId) continue;

      var currentEnergy = Mathf.Max(0f, Mathf.Max(storage!.Energy, zdo.GetFloat(VehicleZdoVars.PowerSystem_Energy, storage.Energy)));
      if (currentEnergy <= 0f) continue;

      var draw = Mathf.Min(currentEnergy, remaining);
      var newEnergy = Mathf.Max(0f, currentEnergy - draw);
      storage.Energy = newEnergy;
      storage.Save();
      if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
      ValheimExtensions.SetDelta(zdo, VehicleZdoVars.PowerSystem_Energy, newEnergy);
      remaining -= draw;
    }

    // Generator fuel is never drawn directly: generators only feed storages via the power simulation (rate-capped).
  }

  public List<string> GetStationConnectedPowerNetworkIds(string stationId)
  {
    return Simulation.Graph.GetConnectedPowerNetworkIds(stationId);
  }

  public float GetAvailableStationNetworkEnergy(string stationId)
  {
    var networkIds = GetStationConnectedPowerNetworkIds(stationId);
    var total = 0f;
    for (var i = 0; i < networkIds.Count; i++)
    {
      total += GetAvailablePowerNetworkEnergy(networkIds[i]);
    }
    return total;
  }

  public bool TryConsumeStationNetworkEnergy(string stationId, float amount, out string error)
  {
    var networkIds = GetStationConnectedPowerNetworkIds(stationId);
    var primaryNetworkId = networkIds.Count > 0 ? networkIds[0] : string.Empty;
    var available = GetAvailableStationNetworkEnergy(stationId);
    if (!RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(true, primaryNetworkId, available, amount, out error))
    {
      return false;
    }

    var remaining = amount;
    for (var i = 0; i < networkIds.Count && remaining > 0.0001f; i++)
    {
      var netId = networkIds[i];
      var netAvail = GetAvailablePowerNetworkEnergy(netId);
      if (netAvail <= 0f) continue;
      var draw = Mathf.Min(netAvail, remaining);
      ConsumePowerNetworkEnergy(netId, draw);
      remaining -= draw;
    }

    return true;
  }

  public float GetAvailablePowerNetworkEnergy(string networkId)
  {
    if (string.IsNullOrEmpty(networkId)) return 0f;
    if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData)) return 0f;

    var total = 0f;
    for (var i = 0; i < simData.Storages.Count; i++)
    {
      var storage = simData.Storages[i];
      var zdoEnergy = storage.zdo != null && storage.zdo.IsValid()
        ? storage.zdo.GetFloat(VehicleZdoVars.PowerSystem_Energy, storage.Energy)
        : storage.Energy;
      total += Mathf.Max(0f, Mathf.Max(storage.Energy, zdoEnergy));
    }

    // Only stored energy counts. Generator fuel is not spendable power; generators fill storages at a capped rate.

    return total;
  }

  public bool TryConsumePowerNetworkEnergy(string networkId, float amount, out string error)
  {
    var available = GetAvailablePowerNetworkEnergy(networkId);
    if (!RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(true, networkId, available, amount, out error))
    {
      return false;
    }

    ConsumePowerNetworkEnergy(networkId, amount);
    return true;
  }

  private void ConsumePowerNetworkEnergy(string networkId, float amount)
  {
    if (string.IsNullOrEmpty(networkId) || amount <= 0f) return;
    if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData)) return;

    var remaining = amount;
    for (var i = 0; i < simData.Storages.Count && remaining > 0.0001f; i++)
    {
      var storage = simData.Storages[i];
      var zdo = storage.zdo;
      var currentEnergy = zdo != null && zdo.IsValid()
        ? Mathf.Max(0f, Mathf.Max(storage.Energy, zdo.GetFloat(VehicleZdoVars.PowerSystem_Energy, storage.Energy)))
        : Mathf.Max(0f, storage.Energy);
      if (currentEnergy <= 0f) continue;

      var draw = Mathf.Min(currentEnergy, remaining);
      var newEnergy = Mathf.Max(0f, currentEnergy - draw);
      storage.Energy = newEnergy;
      storage.Save();
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        ValheimExtensions.SetDelta(zdo, VehicleZdoVars.PowerSystem_Energy, newEnergy);
      }
      remaining -= draw;
    }

  }

  private static bool IsCarLoadedInScene(string carId)
  {
    for (var i = 0; i < RailCarMovementDriver.ActiveDrivers.Count; i++)
    {
      var driver = RailCarMovementDriver.ActiveDrivers[i];
      if (driver != null && string.Equals(driver.CarId, carId, StringComparison.Ordinal))
      {
        return true;
      }
    }
    return false;
  }

  private void Server_UpdateUnloadedCarZdoPositions(long currentTicks)
  {
    if (ZDOMan.instance == null) return;

    var passingSnapshots = Simulation.BuildActivePassingSnapshots(currentTicks);
    var encounterDist = RailConfig.PassingEncounterDistance?.Value ?? 40f;
    var clearance = RailConfig.PassingVerticalClearance?.Value ?? 6f;

    foreach (var car in Simulation.Cars.Values)
    {
      if (car == null) continue;
      if (IsCarLoadedInScene(car.CarId)) continue;
      if (!_carZdoIds.TryGetValue(car.CarId, out var zdoId) || zdoId.IsNone()) continue;
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo == null || !zdo.IsValid()) continue;

      if (_unloadedPoseEvaluator.TryStep(car, Simulation.Graph, currentTicks, 0f, passingSnapshots, encounterDist, clearance, 0f, out var pose) && pose.HasValidPose)
      {
        if ((zdo.GetPosition() - pose.Position).sqrMagnitude > 0.25f)
        {
          if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
          zdo.SetPosition(pose.Position);
          zdo.SetRotation(pose.Rotation);
        }
      }
    }
  }
}
