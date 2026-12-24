using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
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
public class RailNetworkController : MonoBehaviour
{
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public RailNetworkController()
  {
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  static RailNetworkController()
  {
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public static RailNetworkController? Instance { get; private set; }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public RailNetworkSimulationCore Simulation { get; } = new();
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public int NetworkVersion { get; private set; }
  public event Action? OnNetworkChanged;
  public event Action? OnTopologyChanged;

  private readonly Dictionary<string, ZDOID> _carZdoIds = new(StringComparer.Ordinal);
  private readonly Dictionary<string, ZDOID> _poleZdoIds = new(StringComparer.Ordinal);
  private readonly Dictionary<string, ZDOID> _stationZdoIds = new(StringComparer.Ordinal);
  private static readonly int RailPylonTowerPrefabHash = RailPrefabNames.RailRelaySpire.GetStableHashCode();
  private static readonly int RailStationPrefabHash = PrefabNames.VehicleStation.GetStableHashCode();
  private static readonly int RailPlatformPrefabHash = PrefabNames.RailVehicle.GetStableHashCode();
  private readonly HashSet<long> _syncedPeerIds = new();
  private readonly Dictionary<string, RailCarMovementDriverCore> _serverPoseEvaluators = new(StringComparer.Ordinal);
  private readonly RailCarTelemetryTracker _carTelemetryTracker = new();
  private readonly SwivelStationTriggerDispatcher _swivelStationTriggerDispatcher = new();
  private ValheimSwivelStationTriggerHost? _swivelStationTriggerHost;
  private float _nextServerTick;
  private float _nextPowerLinkRefresh;
  private float _nextRailZdoScan;
  private float _nextTripStatePersist;
  private float _lastTickTime;
  private string _loadedWorldKey = string.Empty;
  private const float ServerTickInterval = 0.25f;
  private const float TripStatePersistInterval = 1.0f;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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

  public bool TryGetCarZdoId(string carId, out ZDOID zdoId)
  {
    if (string.IsNullOrEmpty(carId))
    {
      zdoId = ZDOID.None;
      return false;
    }

    return _carZdoIds.TryGetValue(carId, out zdoId);
  }

  public bool Server_TryReconcileSwivelDockState(SwivelComponentBridge? swivel)
  {
    if (swivel == null || !swivel.IsNetViewValid(out var netView)) return false;
    var zdo = netView.GetZDO();
    if (zdo == null || !zdo.IsValid()) return false;

    _swivelStationTriggerHost ??= new ValheimSwivelStationTriggerHost(this);
    var parentId = zdo.GetInt(VehicleZdoVars.MBParentId);
    var target = new SwivelStationTriggerTarget(zdo, parentId, swivel.transform.position);
    return _swivelStationTriggerDispatcher.ReconcileSwivel(
      target,
      Simulation.Cars.Values,
      Simulation.Graph.Stations.Values,
      _swivelStationTriggerHost);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void Awake()
  {
    if (Instance != null && Instance != this)
    {
      Destroy(gameObject);
      return;
    }

    Instance = this;
    ApplyConfigToGraph();
    SubscribeToConfigChanges();
    ZdoWatchController.OnLoad += HandleZdoLoadedOrDeserialized;
    ZdoWatchController.OnDeserialize += HandleZdoLoadedOrDeserialized;
    ZdoWatchController.OnReset += HandleZdoReset;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void OnDestroy()
  {
    UnsubscribeFromConfigChanges();
    ZdoWatchController.OnLoad -= HandleZdoLoadedOrDeserialized;
    ZdoWatchController.OnDeserialize -= HandleZdoLoadedOrDeserialized;
    ZdoWatchController.OnReset -= HandleZdoReset;
    if (Instance == this) Instance = null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void SubscribeToConfigChanges()
  {
    if (RailConfig.OnboardEitrCapacity != null)
      RailConfig.OnboardEitrCapacity.SettingChanged += HandleRailConfigSettingChanged;
    if (RailConfig.LocalWoodCapacity != null)
      RailConfig.LocalWoodCapacity.SettingChanged += HandleRailConfigSettingChanged;
    if (RailConfig.MinPylonTowersPerLine != null)
      RailConfig.MinPylonTowersPerLine.SettingChanged += HandleRailConfigSettingChanged;
    if (RailConfig.MaxPoleSpacing != null)
      RailConfig.MaxPoleSpacing.SettingChanged += HandleRailConfigSettingChanged;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void UnsubscribeFromConfigChanges()
  {
    if (RailConfig.OnboardEitrCapacity != null)
      RailConfig.OnboardEitrCapacity.SettingChanged -= HandleRailConfigSettingChanged;
    if (RailConfig.LocalWoodCapacity != null)
      RailConfig.LocalWoodCapacity.SettingChanged -= HandleRailConfigSettingChanged;
    if (RailConfig.MinPylonTowersPerLine != null)
      RailConfig.MinPylonTowersPerLine.SettingChanged -= HandleRailConfigSettingChanged;
    if (RailConfig.MaxPoleSpacing != null)
      RailConfig.MaxPoleSpacing.SettingChanged -= HandleRailConfigSettingChanged;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void HandleRailConfigSettingChanged(object sender, EventArgs e)
  {
    ApplyConfigToGraph();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void HandleZdoLoadedOrDeserialized(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return;
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    if (Server_SyncRailZdo(zdo))
    {
      Simulation.IsDirty = true;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void HandleZdoReset(ZDO zdo)
  {
    if (zdo == null) return;
    RailZdoMigration.MigrateIfNeeded(zdo);
    var prefab = zdo.GetPrefab();
    if (prefab != RailPylonTowerPrefabHash && prefab != RailStationPrefabHash &&
        prefab != RailPlatformPrefabHash) return;

    if (prefab == RailPylonTowerPrefabHash)
    {
      var poleId = zdo.GetString(RailZdoVars.RailPoleId, string.Empty);
      if (string.IsNullOrEmpty(poleId)) poleId = $"pole_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      _poleZdoIds.Remove(poleId);
      if (ZNet.instance != null && ZNet.instance.IsServer() &&
          Simulation.PylonTowers.TryGetValue(poleId, out var pole) && pole != null)
        Server_RemovePylonTowerAt(pole.Position);
    }
    else if (prefab == RailStationPrefabHash)
    {
      var stationId = zdo.GetString(RailZdoVars.RailStationId, string.Empty);
      if (string.IsNullOrEmpty(stationId)) stationId = $"station_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";
      _stationZdoIds.Remove(stationId);
      if (ZNet.instance != null && ZNet.instance.IsServer())
        Server_RemoveStation(stationId);
    }
    else if (prefab == RailPlatformPrefabHash)
    {
      var carId = RailCarZdoSyncHelper.ResolveCarId(
        zdo.GetString(RailZdoVars.RailCarId, string.Empty),
        zdo.m_uid.UserID,
        zdo.m_uid.ID);
      _carZdoIds.Remove(carId);
      if (ZNet.instance != null && ZNet.instance.IsServer() && Simulation.RemoveCar(carId))
        BroadcastAndNotify();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private bool Server_SyncRailZdo(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return false;
    RailZdoMigration.MigrateIfNeeded(zdo);
    var prefab = zdo.GetPrefab();

    if (prefab == RailPylonTowerPrefabHash)
    {
      ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
      var poleId = zdo.GetString(RailZdoVars.RailPoleId, string.Empty);
      if (string.IsNullOrEmpty(poleId)) poleId = $"pole_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";

      _poleZdoIds[poleId] = zdo.m_uid;
      var zdoLineId = zdo.GetString(RailZdoVars.RailPoleLineId, string.Empty);

      if (Simulation.PylonTowers.TryGetValue(poleId, out var existing) && existing != null)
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

      var poleData = new RailPylonTowerData(poleId, zdo.GetPosition(), zdoLineId);
      return Simulation.RegisterOrUpdatePylonTower(poleData);
    }

    if (prefab == RailStationPrefabHash)
    {
      ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);
      var stationId = zdo.GetString(RailZdoVars.RailStationId, string.Empty);
      if (string.IsNullOrEmpty(stationId)) stationId = $"station_{zdo.m_uid.UserID}_{zdo.m_uid.ID}";

      _stationZdoIds[stationId] = zdo.m_uid;
      if (Simulation.Graph.TryGetStation(stationId, out _)) return false;

      var stationName = zdo.GetString(RailZdoVars.RailStationName, string.Empty);
      if (string.IsNullOrWhiteSpace(stationName))
      {
        var existingStationNames = new List<string>(Simulation.Graph.Stations.Count);
        foreach (var st in Simulation.Graph.Stations.Values)
          if (st != null && !string.IsNullOrWhiteSpace(st.Name))
            existingStationNames.Add(st.Name);

        stationName = RailNameCatalog.PickUniqueDockStationName(existingStationNames, stationId);
        zdo.Set(RailZdoVars.RailStationName, stationName);
      }

      var dockOffset = zdo.GetVec3(RailZdoVars.RailDockOffset, RailConfig.GetDefaultStationDockOffset());
      var dockYawOffset = zdo.GetFloat(RailZdoVars.RailDockYawOffset, 0f);
      var railNetworkId = zdo.GetString(RailZdoVars.RailStationNetworkId, "default");
      var stationData = new VehicleStationData(
        stationId,
        stationName,
        zdo.GetPosition(),
        zdo.GetRotation().eulerAngles.y,
        string.Empty,
        railNetworkId,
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
        foreach (var car in Simulation.Cars.Values)
          if (car != null && string.Equals(car.CurrentStationId, stationId, StringComparison.Ordinal))
            PersistCarStationIdToZdo(car.CarId, stationId);

      return addedStation || attachedCars;
    }

    if (prefab == RailPlatformPrefabHash) return Server_SyncRailPlatformZdo(zdo);

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private Vector3? TryGetCarZdoPosition(string carId)
  {
    if (string.IsNullOrEmpty(carId) || ZDOMan.instance == null) return null;
    if (!_carZdoIds.TryGetValue(carId, out var zdoId) || zdoId.IsNone()) return null;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null || !zdo.IsValid()) return null;
    return zdo.GetPosition();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private bool Server_SyncRailPlatformZdo(ZDO zdo)
  {
    if (zdo == null || !zdo.IsValid()) return false;
    var pieceCount = zdo.GetInt(VehicleZdoVars.MBPieceCount, -1);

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
      VerticalAlignMode = (RailVerticalAlignMode)zdo.GetInt(RailZdoVars.RailAlignMode,
        (int)(RailConfig.VerticalAlignMode?.Value ?? RailVerticalAlignMode.Bottom)),
      UseMinHeight = zdo.GetBool(RailZdoVars.RailUseMinHeight, false),
      MinHeight = zdo.GetFloat(RailZdoVars.RailMinHeight, 0f),
      DisableDamageColliders = zdo.GetBool(RailZdoVars.RailDisableDamageColliders, defaultDisableDamage)
    };

    var isNewCar = !Simulation.TryGetCar(carId, out _);
    var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
    var changed = RailCarZdoSyncHelper.TrySyncCarFromZdo(
      Simulation,
      in snapshot,
      RailConfig.DefaultRailSpeed?.Value ?? 12f,
      RailConfig.LocalWoodCapacity?.Value ?? 200f,
      RailConfig.OnboardEitrCapacity?.Value ?? RailCarState.DefaultOnboardEitrCapacity,
      maxDockDist,
      id =>
      {
        var existingCarNames = new List<string>(Simulation.Cars.Count);
        foreach (var existing in Simulation.Cars.Values)
          if (existing != null && !string.IsNullOrWhiteSpace(existing.Name))
            existingCarNames.Add(existing.Name);

        return RailNameCatalog.PickUniqueVehicleName(existingCarNames, id);
      });

    if (changed && Simulation.TryGetCar(carId, out var syncedCar) && syncedCar != null)
    {
      var subscribedNetId = zdo.GetString(RailZdoVars.RailCarSubscribedNetworkId, string.Empty);
      if (!string.IsNullOrWhiteSpace(subscribedNetId))
        syncedCar.SubscribedNetworkId = subscribedNetId.Trim();

      if (isNewCar || syncedCar.Schedule == null || syncedCar.Schedule.Stops == null || syncedCar.Schedule.Stops.Count == 0)
      {
        var scheduleJson = zdo.GetString(RailZdoVars.RailCarSchedule, string.Empty);
        if (!string.IsNullOrWhiteSpace(scheduleJson) &&
            RailScheduleSerializer.TryDeserializeSchedule(scheduleJson, out var restoredSchedule, out _, out _))
        {
          restoredSchedule.Enabled = zdo.GetBool(RailZdoVars.RailCarScheduleEnabled, false);
          syncedCar.Schedule = restoredSchedule;
        }
      }

      if (isNewCar)
      {
        var tripJson = zdo.GetString(RailZdoVars.RailCarTripState, string.Empty);
        if (!string.IsNullOrWhiteSpace(tripJson))
        {
          try
          {
            var tripData = RailJsonSerializer.Deserialize<RailCarTripPersistenceData>(tripJson);
            var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
            RailCarZdoSyncHelper.TryRestoreTripState(
              Simulation,
              syncedCar,
              tripData,
              nowTicks,
              snapshot.Position,
              maxDockDist);
          }
          catch (Exception ex)
          {
            LoggerProvider.LogWarning($"[RailNetworkController] Failed to restore trip state for car '{carId}': {ex.Message}");
          }
        }
      }

      if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
      if (string.IsNullOrEmpty(rawCarId)) zdo.Set(RailZdoVars.RailCarId, carId);
      if (string.IsNullOrWhiteSpace(snapshot.VehicleName) && !string.IsNullOrWhiteSpace(syncedCar.Name))
        zdo.Set(VehicleCustomConfig.Key_VehicleName, syncedCar.Name);
      if (!string.IsNullOrEmpty(syncedCar.CurrentStationId))
        zdo.Set(RailZdoVars.RailCarStationId, syncedCar.CurrentStationId);
      else if (syncedCar.Status == RailCarStatus.Stopped && string.IsNullOrEmpty(syncedCar.ActiveLineId))
        zdo.Set(RailZdoVars.RailCarStationId, string.Empty);
    }

    return changed;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void Server_ScanZdoWatcherForRailZdos()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    if (ZDOMan.instance == null || ZDOMan.instance.m_objectsByID == null) return;

    var anyChanged = false;
    var deferredStationZdos = new List<ZDO>();
    var deferredPlatformZdos = new List<ZDO>();

    // Pass 1: scan ZDOMan.m_objectsByID directly (Valheim's authoritative live world ZDO table)
    // for Stations and Pylon Towers so the graph is populated before lines and RailPlatforms resolve stations.
    foreach (var zdo in ZDOMan.instance.m_objectsByID.Values)
    {
      if (zdo == null || !zdo.IsValid()) continue;
      var prefab = zdo.GetPrefab();
      if (prefab != RailStationPrefabHash && prefab != RailPylonTowerPrefabHash && prefab != RailPlatformPrefabHash)
        continue;

      if (prefab == RailPlatformPrefabHash)
      {
        deferredPlatformZdos.Add(zdo);
        continue;
      }

      if (prefab == RailStationPrefabHash)
        deferredStationZdos.Add(zdo);

      if (Server_SyncRailZdo(zdo)) anyChanged = true;
    }

    // Pass 2: restore station-owned lines from station ZDOs now that all live stations are registered.
    for (var i = 0; i < deferredStationZdos.Count; i++)
    {
      var stationZdo = deferredStationZdos[i];
      var stationId = stationZdo.GetString(RailZdoVars.RailStationId, string.Empty);
      if (string.IsNullOrEmpty(stationId)) stationId = $"station_{stationZdo.m_uid.UserID}_{stationZdo.m_uid.ID}";
      var linesJson = stationZdo.GetString(RailZdoVars.RailStationLines, string.Empty);
      if (!string.IsNullOrWhiteSpace(linesJson) &&
          RailZdoTruthSyncCore.RestoreStationOwnedLines(
            Simulation,
            stationId,
            linesJson,
            RailJsonSerializer.Deserialize<List<RailLineData>>) > 0)
        anyChanged = true;
    }

    // Pass 3: sync unloaded RailPlatform ZDOs now that all stations and lines are registered.
    for (var i = 0; i < deferredPlatformZdos.Count; i++)
      if (Server_SyncRailZdo(deferredPlatformZdos[i]))
        anyChanged = true;

    // Pass 4: prune any station, pylon tower, or rail car whose backing ZDO no longer exists in ZDOMan.
    if (Server_PruneDestroyedEntities()) anyChanged = true;

    if (anyChanged) BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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

    for (var i = 0; i < RailPylonTowerComponent.ActivePoles.Count; i++)
    {
      var comp = RailPylonTowerComponent.ActivePoles[i];
      if (comp != null && string.Equals(comp.PoleId, poleId, StringComparison.Ordinal))
      {
        comp.SaveAssignedLineIdToZdo(assignedLineId ?? string.Empty);
        break;
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void ApplyConfigToGraph()
  {
    Simulation.Graph.MinPylonTowersPerLine = RailConfig.MinPylonTowersPerLine?.Value ?? 2;
    Simulation.Graph.MaxPoleSpacing = RailConfig.MaxPoleSpacing?.Value ?? 120f;
    Simulation.ApplyCarCapacities(
      RailConfig.OnboardEitrCapacity?.Value ?? RailCarState.DefaultOnboardEitrCapacity,
      RailConfig.LocalWoodCapacity?.Value ?? 200f);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void RegisterCarZdo(string carId, ZDOID zdoId)
  {
    if (string.IsNullOrEmpty(carId) || zdoId.IsNone()) return;
    _carZdoIds[carId] = zdoId;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void RegisterStationZdo(string stationId, ZDOID zdoId)
  {
    if (string.IsNullOrEmpty(stationId) || zdoId.IsNone()) return;
    _stationZdoIds[stationId] = zdoId;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void Update()
  {
    if (ZNet.instance == null) return;
    if (!ZNet.instance.IsServer()) return;

    // Ensure rail network is initialized from live ZDOs once ZNet.GetWorldName() is populated.
    if (string.IsNullOrEmpty(_loadedWorldKey)) Server_InitializeFromZdos();

    // Automatically push full Rail Network snapshot to any newly connected / rejoining peer once ready.
    Server_SyncNewPeers();

    if (Time.time >= _nextRailZdoScan)
    {
      _nextRailZdoScan = Time.time + 2f;
      Server_ScanZdoWatcherForRailZdos();
    }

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
    var dockingLinearSpeed = RailConfig.DockingApproachSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingLinearSpeed;
    var dockingYawSpeed = RailConfig.DockingYawTurnSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingYawTurnSpeed;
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
      ConsumeOnboardCarEnergy,
      dockingLinearSpeed,
      dockingYawSpeed);

    if (changed || Simulation.IsDirty)
    {
      Simulation.IsDirty = false;
      foreach (var car in Simulation.Cars.Values)
        if (car != null && !string.IsNullOrEmpty(car.CurrentStationId))
          PersistCarStationIdToZdo(car.CarId, car.CurrentStationId);

      Server_PersistAllCarTripStatesToZdo(ticks);
      _nextTripStatePersist = now + TripStatePersistInterval;
      Server_UpdateAuthoritativeCarZdoPositions(ticks);
      BroadcastAndNotify();
    }
    else
    {
      // Server / LAN Host is the sole data-driven source of truth for all RailVehicle ZDO positions,
      // regardless of whether Unity objects are instantiated on the server.
      Server_UpdateAuthoritativeCarZdoPositions(ticks);
      if (now >= _nextTripStatePersist)
      {
        _nextTripStatePersist = now + TripStatePersistInterval;
        Server_PersistAllCarTripStatesToZdo(ticks);
      }
    }

    if (now >= _nextPowerLinkRefresh)
    {
      _nextPowerLinkRefresh = now + 2f;
      var powerChanged = Server_RefreshStationPowerLinks();
      var onboardChanged = Server_RefreshCarOnboardPower();
      var prunedEntities = Server_PruneDestroyedEntities();
      var telemetryChanged = _carTelemetryTracker.HasSignificantChange(Simulation.Cars.Values);
      if (powerChanged || onboardChanged || prunedEntities)
      {
        BroadcastAndNotify();
      }
      else if (telemetryChanged)
      {
        _carTelemetryTracker.RecordBroadcast(Simulation.Cars.Values);
        var peers = ZNet.instance.GetPeers();
        if (peers != null && peers.Count > 0)
        {
          RailSystemRPC.BroadcastSnapshot(Simulation.ExportSnapshot());
        }
      }
    }
  }

  public void Client_ApplySnapshot(RailNetworkSnapshot? snapshot)
  {
    ApplyConfigToGraph();
    Simulation.ImportSnapshot(snapshot, out var topologyChanged);
    NetworkVersion++;

    if (topologyChanged)
    {
      // Keep loaded Pylon Tower ZDOs aligned with server-authoritative Rail IDs.
      for (var i = 0; i < RailPylonTowerComponent.ActivePoles.Count; i++)
      {
        var comp = RailPylonTowerComponent.ActivePoles[i];
        if (comp != null && !string.IsNullOrEmpty(comp.PoleId) &&
            Simulation.PylonTowers.TryGetValue(comp.PoleId, out var poleData))
          comp.SaveAssignedLineIdToZdo(poleData.AssignedLineId);
      }

      // Keep loaded Vehicle Station components aligned with server-authoritative station names.
      foreach (var kvp in VehicleStationComponent.ActiveById)
      {
        var comp = kvp.Value;
        if (comp != null && Simulation.Graph.TryGetStation(kvp.Key, out var stationData) && stationData != null)
          comp.ApplyStationName(stationData.Name, persistToZdo: false);
      }

      OnTopologyChanged?.Invoke();
    }

    OnNetworkChanged?.Invoke();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public bool Server_RegisterStation(VehicleStationData station, out string error)
  {
    ApplyConfigToGraph();
    if (!Simulation.Graph.AddOrUpdateStation(station, out error)) return false;

    if (ZNet.instance != null) Server_UpdateAuthoritativeCarZdoPositions(ZNet.instance.GetTime().Ticks);
    BroadcastAndNotify();
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RegisterStationOrSyncPeer(VehicleStationData station, long requestingPeer)
  {
    if (station == null || string.IsNullOrWhiteSpace(station.StationId)) return;
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;

    if (Simulation.Graph.TryGetStation(station.StationId, out var existing) && existing != null)
    {
      // Station already registered on server; push authoritative snapshot directly to requesting peer.
      RailSystemRPC.BroadcastSnapshot(Simulation.ExportSnapshot(), requestingPeer);
      return;
    }

    if (!Server_RegisterStation(station, out _))
    {
      RailSystemRPC.BroadcastSnapshot(Simulation.ExportSnapshot(), requestingPeer);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RemoveStation(string stationId, bool destroyBackingZdo = true)
  {
    if (string.IsNullOrEmpty(stationId)) return;

    if (destroyBackingZdo && ZNet.instance != null && ZNet.instance.IsServer() && ZDOMan.instance != null)
    {
      ZDO? stationZdo = null;
      if (_stationZdoIds.TryGetValue(stationId, out var mappedUid) && !mappedUid.IsNone())
        stationZdo = ZDOMan.instance.GetZDO(mappedUid);

      if (stationZdo == null && ZDOMan.instance.m_objectsByID != null)
        foreach (var candidate in ZDOMan.instance.m_objectsByID.Values)
        {
          if (candidate == null || !candidate.IsValid() || candidate.GetPrefab() != RailStationPrefabHash) continue;
          var candidateId = candidate.GetString(RailZdoVars.RailStationId, string.Empty);
          if (string.IsNullOrEmpty(candidateId))
            candidateId = $"station_{candidate.m_uid.UserID}_{candidate.m_uid.ID}";
          if (string.Equals(candidateId, stationId, StringComparison.Ordinal))
          {
            stationZdo = candidate;
            break;
          }
        }

      if (stationZdo != null && stationZdo.IsValid())
      {
        if (!stationZdo.IsOwner()) stationZdo.SetOwner(ZDOMan.GetSessionID());
        ZDOMan.instance.DestroyZDO(stationZdo);
      }
    }

    var affectedOwnerStations = new HashSet<string>(StringComparer.Ordinal);
    foreach (var line in Simulation.Graph.Lines.Values)
      if (line != null && line.ConnectsStation(stationId) &&
          !string.Equals(line.StationAId, stationId, StringComparison.Ordinal))
        affectedOwnerStations.Add(line.StationAId);

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var removed = Simulation.RemoveStationAndResetAffectedCars(stationId, ticks);
    _stationZdoIds.Remove(stationId);
    if (removed)
    {
      foreach (var car in Simulation.Cars.Values)
      {
        if (car != null && string.IsNullOrEmpty(car.CurrentStationId))
        {
          PersistCarStationIdToZdo(car.CarId, string.Empty);
          PersistCarTripStateToZdo(car.CarId, ticks);
        }
      }

      foreach (var ownerStationId in affectedOwnerStations)
        PersistStationLinesToZdo(ownerStationId);
      BroadcastAndNotify();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_SetStationNetwork(string stationId, string railNetworkId)
  {
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;
    station.RailNetworkId = string.IsNullOrWhiteSpace(railNetworkId) ? "default" : railNetworkId.Trim();
    if (_stationZdoIds.TryGetValue(stationId, out var zdoId) && !zdoId.IsNone() && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailStationNetworkId, station.RailNetworkId);
      }
    }

    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RegisterPylonTower(RailPylonTowerData pole)
  {
    if (pole == null) return;
    if (Simulation.RegisterOrUpdatePylonTower(pole)) BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public bool Server_AssignPylonTowerToLine(string poleId, string lineId, out string error)
  {
    ApplyConfigToGraph();
    if (!Simulation.AssignPylonTowerToLine(poleId, lineId, out error)) return false;

    // Persist assigned Rail ID directly to the Pylon Tower ZDO (loaded or unloaded) as well as the world JSON snapshot.
    PersistPoleAssignedLineIdToZdo(poleId, Simulation.PylonTowers[poleId].AssignedLineId);

    BroadcastAndNotify();
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public bool Server_ConnectUsingRegisteredPoles(
    string lineId,
    string stationAId,
    string stationBId,
    out string error,
    RailLineDirectionMode directionMode = RailLineDirectionMode.BiDirectional)
  {
    ApplyConfigToGraph();
    var corridorHalfWidth = Mathf.Max(50f, (RailConfig.MaxPoleSpacing?.Value ?? 100f) * 0.75f);
    if (!Simulation.ConnectStationsUsingRegisteredPoles(lineId, stationAId, stationBId, corridorHalfWidth,
          out var createdLine, out error, directionMode)) return false;
    foreach (var pole in Simulation.PylonTowers.Values)
      if (pole != null && string.Equals(pole.AssignedLineId, lineId, StringComparison.Ordinal))
        PersistPoleAssignedLineIdToZdo(pole.PoleId, lineId);

    PersistStationLinesForEndpoints(createdLine?.StationAId, stationAId, stationBId);
    BroadcastAndNotify();
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RemovePylonTowerAt(Vector3 polePosition)
  {
    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    if (Simulation.RemovePylonTowerAtPosition(polePosition, 2.5f, ticks)) BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RenameStation(string stationId, string newName)
  {
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;
    station.Name = string.IsNullOrWhiteSpace(newName) ? station.StationId : newName.Trim();

    // Persist station name directly to its ZDO so it survives even without the JSON snapshot.
    if (_stationZdoIds.TryGetValue(stationId, out var zdoId) && !zdoId.IsNone() && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo != null && zdo.IsValid())
      {
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        zdo.Set(RailZdoVars.RailStationName, station.Name);
      }
    }

    var stations = FindObjectsOfType<VehicleStationComponent>();
    for (var i = 0; i < stations.Length; i++)
      if (stations[i] != null && string.Equals(stations[i].StationId, stationId, StringComparison.Ordinal))
        stations[i].ApplyStationName(station.Name);

    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RenameCar(string carId, string newName)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    var resolvedName = RailCarNaming.ResolveCarName(newName, car.CarId);
    car.Name = resolvedName;

    // Persist directly to the vehicle's canonical VehicleName ZDO key so VehicleConfig, MapPinSync, and Rail UI stay in sync.
    var zdoId = ZDOID.None;
    if (_carZdoIds.TryGetValue(carId, out var registeredZdoId) && registeredZdoId != ZDOID.None)
      zdoId = registeredZdoId;
    else if (car.ZdoUserId != 0L || car.ZdoId != 0u) zdoId = new ZDOID(car.ZdoUserId, car.ZdoId);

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
      if (drivers[i] != null && string.Equals(drivers[i].CarId, carId, StringComparison.Ordinal))
        drivers[i].ApplyVehicleName(resolvedName);

    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_UpdateStationDockOffset(string stationId, Vector3 dockOffset)
  {
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;
    if (!RailSplineEvaluator.IsFinite(dockOffset)) return;

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var dockedPoses = CaptureDockedCarPosesForStation(stationId, ticks);

    station.DockOffset = new Vector3(
      Mathf.Clamp(dockOffset.x, -30f, 30f),
      Mathf.Clamp(dockOffset.y, -10f, 30f),
      Mathf.Clamp(dockOffset.z, -30f, 30f));

    // Recalculate incident line lengths with updated dock endpoint.
    Simulation.Graph.AddOrUpdateStation(station, out _);
    RealignCapturedCarsToStation(stationId, dockedPoses, ticks);

    // Persist to ZDO directly (works on headless dedicated server as well as LAN host).
    if (_stationZdoIds.TryGetValue(stationId, out var stationZdoId) && !stationZdoId.IsNone() && ZDOMan.instance != null)
    {
      var stationZdo = ZDOMan.instance.GetZDO(stationZdoId);
      if (stationZdo != null && stationZdo.IsValid())
      {
        if (!stationZdo.IsOwner()) stationZdo.SetOwner(ZDOMan.GetSessionID());
        stationZdo.Set(RailZdoVars.RailDockOffset, station.DockOffset);
      }
    }

    // Also update any loaded station component if present.
    var stations = FindObjectsByType<VehicleStationComponent>(FindObjectsSortMode.None);
    for (var i = 0; i < stations.Length; i++)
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

    if (ZNet.instance != null) Server_UpdateAuthoritativeCarZdoPositions(ZNet.instance.GetTime().Ticks);
    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_UpdateStationDockYawOffset(string stationId, float dockYawOffsetDegrees)
  {
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;
    if (float.IsNaN(dockYawOffsetDegrees) || float.IsInfinity(dockYawOffsetDegrees)) return;

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var dockedPoses = CaptureDockedCarPosesForStation(stationId, ticks);

    station.DockYawOffsetDegrees = VehicleStationData.NormalizeYawDegrees(dockYawOffsetDegrees);
    Simulation.Graph.AddOrUpdateStation(station, out _);
    RealignCapturedCarsToStation(stationId, dockedPoses, ticks);

    if (_stationZdoIds.TryGetValue(stationId, out var stationZdoId) && !stationZdoId.IsNone() && ZDOMan.instance != null)
    {
      var stationZdo = ZDOMan.instance.GetZDO(stationZdoId);
      if (stationZdo != null && stationZdo.IsValid())
      {
        if (!stationZdo.IsOwner()) stationZdo.SetOwner(ZDOMan.GetSessionID());
        stationZdo.Set(RailZdoVars.RailDockYawOffset, station.DockYawOffsetDegrees);
      }
    }

    var stations = FindObjectsByType<VehicleStationComponent>(FindObjectsSortMode.None);
    for (var i = 0; i < stations.Length; i++)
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

    if (ZNet.instance != null) Server_UpdateAuthoritativeCarZdoPositions(ZNet.instance.GetTime().Ticks);
    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public bool Server_AddOrUpdateLine(
    string lineId,
    string stationAId,
    string stationBId,
    IReadOnlyList<Vector3> pylonTowers,
    out string error,
    string? colorHex = null,
    bool isRemoteBuilt = false,
    RailLineDirectionMode directionMode = RailLineDirectionMode.BiDirectional)
  {
    ApplyConfigToGraph();
    if (!Simulation.Graph.AddOrUpdateLine(lineId, stationAId, stationBId, pylonTowers, out var createdLine, out error,
          colorHex, isRemoteBuilt, directionMode)) return false;
    var updatedPoles = Simulation.SyncPoleAssignmentsForLine(lineId, pylonTowers);
    for (var i = 0; i < updatedPoles.Count; i++) PersistPoleAssignedLineIdToZdo(updatedPoles[i].PoleId, lineId);
    PersistStationLinesForEndpoints(createdLine?.StationAId, stationAId, stationBId);
    BroadcastAndNotify();
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RemoveLine(string lineId)
  {
    string? ownerStationId = null;
    if (Simulation.Graph.Lines.TryGetValue(lineId, out var existingLine) && existingLine != null)
      ownerStationId = existingLine.StationAId;

    var releasedPoleIds = new List<string>();
    foreach (var pole in Simulation.PylonTowers.Values)
      if (pole != null && string.Equals(pole.AssignedLineId, lineId, StringComparison.Ordinal))
        releasedPoleIds.Add(pole.PoleId);

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    if (Simulation.RemoveLineAndResetAffectedCars(lineId, ticks))
    {
      for (var i = 0; i < releasedPoleIds.Count; i++) PersistPoleAssignedLineIdToZdo(releasedPoleIds[i], string.Empty);
      if (!string.IsNullOrEmpty(ownerStationId)) PersistStationLinesToZdo(ownerStationId!);
      BroadcastAndNotify();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public bool Server_DispatchCar(string carId, string targetStationId, bool isAutoDispatch, out string error)
  {
    if (ZNet.instance == null)
    {
      error = "ZNet not initialized.";
      return false;
    }

    if (Simulation.TryGetCar(carId, out var dispatchCar) &&
        dispatchCar != null &&
        string.IsNullOrEmpty(dispatchCar.CurrentStationId) &&
        (dispatchCar.Status == RailCarStatus.Docked ||
         dispatchCar.Status == RailCarStatus.Stopped ||
         dispatchCar.Status == RailCarStatus.OutOfFuel ||
         dispatchCar.Status == RailCarStatus.WaitingForPower))
    {
      ZDO? carZdo = null;
      if (_carZdoIds.TryGetValue(carId, out var zdoId) && ZDOMan.instance != null)
      {
        carZdo = ZDOMan.instance.GetZDO(zdoId);
      }

      if (carZdo == null || !carZdo.IsValid())
      {
        error = "Vehicle position is unavailable for nearby rail route recovery.";
        return false;
      }

      var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
      if (!Simulation.TryReconnectCarToNearbyLine(
            carId,
            carZdo.GetPosition(),
            maxDockDist,
            out _,
            out _,
            out error))
      {
        return false;
      }

      if (!carZdo.IsOwner()) carZdo.SetOwner(ZDOMan.GetSessionID());
      carZdo.Set(RailZdoVars.RailCarSubscribedNetworkId, dispatchCar.SubscribedNetworkId);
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
      PersistCarTripStateToZdo(carId, ZNet.instance.GetTime().Ticks);
      BroadcastAndNotify();
    }
    return ok;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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
      RailControlAction.Resume => Simulation.ResumeCar(carId, ticks, in fuelConfig, out error,
        GetAvailableOnboardCarEnergy, ConsumeOnboardCarEnergy,
        GetAvailablePowerNetworkEnergy, ConsumePowerNetworkEnergy),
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

    if (!ok && action == RailControlAction.Stop && string.IsNullOrEmpty(error))
    {
      error = "Rail car is not currently moving.";
    }

    if (ok)
    {
      PersistCarTripStateToZdo(carId, ticks);
      BroadcastAndNotify();
    }
    return ok;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_AddWoodFuel(string carId, string itemPrefabName, int count)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    var baseValue = RailConfig.BaseWoodItemFuelValue?.Value ?? 10f;
    if (RailPowerAndFuelModel.AddWoodFuel(car, itemPrefabName, count, baseValue) > 0f) BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void SetLogisticsQueryProvider(IRailLogisticsQueryProvider? provider)
  {
    Simulation.LogisticsProvider = provider ?? new StubRailLogisticsQueryProvider(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void EnsureLogisticsProviderWired()
  {
    if (Simulation.LogisticsProvider is StubRailLogisticsQueryProvider &&
        Logistics.LogisticsManager.Instance != null)
      Simulation.LogisticsProvider = new LogisticsRailQueryAdapter(Simulation);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_UpdateCarSchedule(string carId, RailPlatformSchedule schedule)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var ticks = ZNet.instance.GetTime().Ticks;
    if (Simulation.UpdateCarSchedule(carId, schedule, ticks))
    {
      PersistCarScheduleToZdo(carId);
      BroadcastAndNotify();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_SetCarScheduleEnabled(string carId, bool enabled)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var ticks = ZNet.instance.GetTime().Ticks;
    if (Simulation.SetCarScheduleEnabled(carId, enabled, ticks))
    {
      PersistCarScheduleToZdo(carId);
      BroadcastAndNotify();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void OnWorldStarted()
  {
    if (ZNet.instance == null) return;
    ApplyConfigToGraph();

    if (ZNet.instance.IsServer())
    {
      Server_InitializeFromZdos();
    }
    else
    {
      ZdoWatchController.Instance?.RequestAllPersistentZdosFromServer();
      RailSystemRPC.RequestFullSync();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RegisterCar(RailCarState car)
  {
    if (car == null) return;
    if (car.ZdoUserId != 0 || car.ZdoId != 0) _carZdoIds[car.CarId] = new ZDOID(car.ZdoUserId, car.ZdoId);

    var alreadyExists =
      (Simulation.TryGetCar(car.CarId, out var existing) && existing != null) ||
      ((car.ZdoUserId != 0L || car.ZdoId != 0u) && Simulation.TryFindCarByZdo(car.ZdoUserId, car.ZdoId, out existing) && existing != null);
    if (alreadyExists && existing != null)
    {
      BroadcastAndNotify();
      return;
    }

    if (Simulation.RegisterOrUpdateCar(car))
    {
      if (Simulation.TryGetCar(car.CarId, out var registered) && registered != null)
      {
        if (registered.ZdoUserId != 0 || registered.ZdoId != 0)
        {
          var zdoId = new ZDOID(registered.ZdoUserId, registered.ZdoId);
          _carZdoIds[registered.CarId] = zdoId;
          if (ZDOMan.instance != null)
          {
            var zdo = ZDOMan.instance.GetZDO(zdoId);
            if (zdo != null && zdo.IsValid())
            {
              if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
              zdo.Set(RailZdoVars.RailCarId, registered.CarId);
              if (!string.IsNullOrEmpty(registered.CurrentStationId))
                zdo.Set(RailZdoVars.RailCarStationId, registered.CurrentStationId);
            }
          }
        }

        if (!string.IsNullOrEmpty(registered.CurrentStationId))
          PersistCarStationIdToZdo(registered.CarId, registered.CurrentStationId);
      }

      if (ZNet.instance != null) Server_UpdateAuthoritativeCarZdoPositions(ZNet.instance.GetTime().Ticks);
      BroadcastAndNotify();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_UpdateCarBounds(
    string carId,
    float width,
    float height,
    float length,
    float minY,
    Vector3 hullReference,
    Vector3 hullFront,
    Vector3 hullRear)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    if (!Simulation.UpdateCarBounds(carId, width, height, length, minY, hullReference, hullFront, hullRear)) return;

    Server_UpdateAuthoritativeCarZdoPositions(ZNet.instance.GetTime().Ticks);
    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_RemoveCar(string carId)
  {
    _carZdoIds.Remove(carId);
    _serverPoseEvaluators.Remove(carId);
    if (Simulation.RemoveCar(carId)) BroadcastAndNotify();
  }

  /// <summary>
  /// Called from ZDOMan.DestroyZDO prefix so rail vehicles, manually placed pylon towers,
  /// and stations are immediately removed from the network when ZDOMan deletes their ZDO.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void HandleZdoDestroyed(ZDO zdo)
  {
    if (zdo == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;
    RailZdoMigration.MigrateIfNeeded(zdo);
    var prefab = zdo.GetPrefab();
    var uid = zdo.m_uid;

    if (prefab == PrefabNames.RailVehicle.GetStableHashCode())
    {
      var carId = zdo.GetString(RailZdoVars.RailCarId, string.Empty);
      if (string.IsNullOrEmpty(carId))
        foreach (var kvp in _carZdoIds)
          if (kvp.Value == uid)
          {
            carId = kvp.Key;
            break;
          }

      if (!string.IsNullOrEmpty(carId)) Server_RemoveCar(carId);
      return;
    }

    if (prefab == RailPrefabNames.RailRelaySpire.GetStableHashCode())
    {
      var poleId = zdo.GetString(RailZdoVars.RailPoleId, string.Empty);
      if (string.IsNullOrEmpty(poleId))
        foreach (var kvp in _poleZdoIds)
          if (kvp.Value == uid)
          {
            poleId = kvp.Key;
            break;
          }

      if (!string.IsNullOrEmpty(poleId))
      {
        _poleZdoIds.Remove(poleId);
        Server_RemovePylonTowerAt(zdo.GetPosition());
      }

      return;
    }

    if (prefab == PrefabNames.VehicleStation.GetStableHashCode())
    {
      var stationId = zdo.GetString(RailZdoVars.RailStationId, string.Empty);
      if (string.IsNullOrEmpty(stationId))
        foreach (var kvp in _stationZdoIds)
          if (kvp.Value == uid)
          {
            stationId = kvp.Key;
            break;
          }

      if (!string.IsNullOrEmpty(stationId)) Server_RemoveStation(stationId);
    }
  }

  /// <summary>
  /// Removes any rail car whose backing ZDO no longer exists in ZDOMan (deleted/broken vehicle).
  /// Unloaded zones retain their ZDO in ZDOMan, so unloaded rail cars are never pruned.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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
      var railPlatformHash = PrefabNames.RailVehicle.GetStableHashCode();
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

    }

    for (var i = 0; i < toRemove.Count; i++)
    {
      _carZdoIds.Remove(toRemove[i]);
      Simulation.RemoveCar(toRemove[i]);
    }

    return toRemove.Count > 0;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_SubscribeCarToNetwork(string carId, string railNetworkId)
  {
    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    if (Simulation.SubscribeCarToNetwork(carId, railNetworkId, ticks))
    {
      if (_carZdoIds.TryGetValue(carId, out var zdoId) && !zdoId.IsNone() && ZDOMan.instance != null)
      {
        var zdo = ZDOMan.instance.GetZDO(zdoId);
        if (zdo != null && zdo.IsValid())
        {
          if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
          zdo.Set(RailZdoVars.RailCarSubscribedNetworkId,
            string.IsNullOrWhiteSpace(railNetworkId) ? "default" : railNetworkId.Trim());
        }
      }

      BroadcastAndNotify();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_DockCarToStation(string carId, string stationId)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    if (!Simulation.Graph.TryGetStation(stationId, out var station) || station == null) return;

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
    ZDO? carZdo = null;
    if (_carZdoIds.TryGetValue(carId, out var zdoId) && ZDOMan.instance != null)
    {
      carZdo = ZDOMan.instance.GetZDO(zdoId);
      if (carZdo != null &&
          !RailCarMovementDriverCore.IsWithinDockingRange(carZdo.GetPosition(), station.Position, maxDockDist))
      {
        if (!Simulation.TryReconnectCarToNearbyLine(
              carId,
              carZdo.GetPosition(),
              maxDockDist,
              out _,
              out _,
              out _))
        {
          return;
        }
      }
    }

    if (!Simulation.CanCarAccessStation(car, stationId))
    {
      if (carZdo == null || !carZdo.IsValid())
      {
        return;
      }

      if (!Simulation.TryReconnectCarToNearbyLine(
            carId,
            carZdo.GetPosition(),
            maxDockDist,
            out _,
            out _,
            out _))
      {
        return;
      }
    }

    if (!Simulation.CanCarAccessStation(car, stationId)) return;

    if (carZdo != null && carZdo.IsValid())
    {
      if (!carZdo.IsOwner()) carZdo.SetOwner(ZDOMan.GetSessionID());
      carZdo.Set(RailZdoVars.RailCarSubscribedNetworkId,
        string.IsNullOrWhiteSpace(car.SubscribedNetworkId) ? "default" : car.SubscribedNetworkId);
    }

    if (!TryGetCurrentCarPose(carId, car, carZdo, ticks, out var currentPos, out var currentRot))
    {
      currentPos = station.GetDockWorldPosition(car.StationDockOffset);
      currentRot = Quaternion.Euler(0f, station.GetEffectiveDockYawDegrees(), 0f);
    }

    var approachSpeed = RailConfig.DockingApproachSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingLinearSpeed;
    var yawSpeed = RailConfig.DockingYawTurnSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingYawTurnSpeed;
    if (!Simulation.DockCarToStation(carId, stationId, currentPos, currentRot, ticks, approachSpeed, yawSpeed))
    {
      return;
    }

    PersistCarStationIdToZdo(carId, stationId);
    if (ZNet.instance != null)
    {
      PersistCarTripStateToZdo(carId, ticks);
      Server_UpdateAuthoritativeCarZdoPositions(ticks);
    }
    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private bool TryGetCurrentCarPose(
    string carId,
    RailCarState car,
    ZDO? carZdo,
    long ticks,
    out Vector3 position,
    out Quaternion rotation)
  {
    for (var i = 0; i < RailCarMovementDriver.ActiveDrivers.Count; i++)
    {
      var driver = RailCarMovementDriver.ActiveDrivers[i];
      if (driver != null && string.Equals(driver.CarId, carId, StringComparison.Ordinal))
      {
        position = driver.transform.position;
        rotation = driver.transform.rotation;
        return true;
      }
    }

    if (carZdo != null && carZdo.IsValid())
    {
      position = carZdo.GetPosition();
      rotation = carZdo.GetRotation();
      return true;
    }

    var evaluator = GetOrCreateServerPoseEvaluator(carId);
    var passingSnapshots = Simulation.BuildActivePassingSnapshots(ticks);
    var encounterDist = RailConfig.PassingEncounterDistance?.Value ?? 40f;
    var clearance = RailConfig.PassingVerticalClearance?.Value ?? 6f;
    if (evaluator.TryEvaluateAuthoritativePose(
          car,
          Simulation.Graph,
          Simulation.Cars.Values,
          ticks,
          0f,
          passingSnapshots,
          encounterDist,
          clearance,
          0f,
          out var evalPose) && evalPose.HasValidPose)
    {
      position = evalPose.Position;
      rotation = evalPose.Rotation;
      return true;
    }

    position = Vector3.zero;
    rotation = Quaternion.identity;
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private List<(string CarId, Vector3 Pos, Quaternion Rot)> CaptureDockedCarPosesForStation(string stationId, long ticks)
  {
    var captured = new List<(string CarId, Vector3 Pos, Quaternion Rot)>();
    foreach (var car in Simulation.Cars.Values)
    {
      if (car == null ||
          !string.Equals(car.CurrentStationId, stationId, StringComparison.Ordinal) ||
          !string.IsNullOrEmpty(car.ActiveLineId) ||
          (car.Status != RailCarStatus.Docked && car.Status != RailCarStatus.EnteringDock))
      {
        continue;
      }

      ZDO? carZdo = null;
      if (_carZdoIds.TryGetValue(car.CarId, out var zdoId) && ZDOMan.instance != null)
        carZdo = ZDOMan.instance.GetZDO(zdoId);

      if (TryGetCurrentCarPose(car.CarId, car, carZdo, ticks, out var pos, out var rot))
      {
        captured.Add((car.CarId, pos, rot));
      }
    }

    return captured;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void RealignCapturedCarsToStation(
    string stationId,
    List<(string CarId, Vector3 Pos, Quaternion Rot)> capturedPoses,
    long ticks)
  {
    if (capturedPoses.Count == 0) return;

    var approachSpeed = RailConfig.DockingApproachSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingLinearSpeed;
    var yawSpeed = RailConfig.DockingYawTurnSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingYawTurnSpeed;
    for (var i = 0; i < capturedPoses.Count; i++)
    {
      var entry = capturedPoses[i];
      if (Simulation.DockCarToStation(entry.CarId, stationId, entry.Pos, entry.Rot, ticks, approachSpeed, yawSpeed))
      {
        PersistCarTripStateToZdo(entry.CarId, ticks);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private bool TryCaptureDockedCarPose(
    RailCarState car,
    long ticks,
    out string stationId,
    out Vector3 pos,
    out Quaternion rot)
  {
    if ((car.Status == RailCarStatus.Docked || car.Status == RailCarStatus.EnteringDock) &&
        string.IsNullOrEmpty(car.ActiveLineId) &&
        !string.IsNullOrEmpty(car.CurrentStationId))
    {
      ZDO? carZdo = null;
      if (_carZdoIds.TryGetValue(car.CarId, out var zdoId) && ZDOMan.instance != null)
        carZdo = ZDOMan.instance.GetZDO(zdoId);

      if (TryGetCurrentCarPose(car.CarId, car, carZdo, ticks, out pos, out rot))
      {
        stationId = car.CurrentStationId;
        return true;
      }
    }

    stationId = string.Empty;
    pos = Vector3.zero;
    rot = Quaternion.identity;
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void RealignDockedCarFromPose(RailCarState car, string stationId, Vector3 pos, Quaternion rot, long ticks)
  {
    var approachSpeed = RailConfig.DockingApproachSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingLinearSpeed;
    var yawSpeed = RailConfig.DockingYawTurnSpeed?.Value ?? RailCarMovementDriverCore.DefaultDockingYawTurnSpeed;
    if (Simulation.DockCarToStation(car.CarId, stationId, pos, rot, ticks, approachSpeed, yawSpeed))
    {
      PersistCarTripStateToZdo(car.CarId, ticks);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_UpdateCarSettings(string carId, float heightOffset, bool useMinHeight, float minHeight,
    bool disableDamageColliders)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var hasCapturedPose = TryCaptureDockedCarPose(car, ticks, out var dockedStationId, out var prevPos, out var prevRot);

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

    if (hasCapturedPose) RealignDockedCarFromPose(car, dockedStationId, prevPos, prevRot, ticks);
    if (ZNet.instance != null) Server_UpdateAuthoritativeCarZdoPositions(ticks);
    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_UpdateCarDockOffset(string carId, Vector3 dockOffset)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    if (!RailSplineEvaluator.IsFinite(dockOffset)) return;

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var hasCapturedPose = TryCaptureDockedCarPose(car, ticks, out var dockedStationId, out var prevPos, out var prevRot);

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

    if (hasCapturedPose) RealignDockedCarFromPose(car, dockedStationId, prevPos, prevRot, ticks);
    if (ZNet.instance != null) Server_UpdateAuthoritativeCarZdoPositions(ticks);
    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_UpdateCarAlignment(string carId, float yawSmoothingSeconds, int alignMode)
  {
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;

    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var hasCapturedPose = TryCaptureDockedCarPose(car, ticks, out var dockedStationId, out var prevPos, out var prevRot);

    car.YawSmoothingSeconds = Mathf.Clamp(float.IsNaN(yawSmoothingSeconds) ? 0f : yawSmoothingSeconds, 0f, 5f);
    car.VerticalAlignMode = Enum.IsDefined(typeof(RailVerticalAlignMode), alignMode)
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

    if (hasCapturedPose) RealignDockedCarFromPose(car, dockedStationId, prevPos, prevRot, ticks);
    if (ZNet.instance != null) Server_UpdateAuthoritativeCarZdoPositions(ticks);
    BroadcastAndNotify();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private bool IsStationZdoAlive(string stationId)
  {
    if (string.IsNullOrEmpty(stationId) || ZDOMan.instance == null) return false;
    if (!_stationZdoIds.TryGetValue(stationId, out var zdoId) || zdoId.IsNone()) return false;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    return zdo != null && zdo.IsValid() && zdo.GetPrefab() == RailStationPrefabHash;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private bool IsPoleZdoAlive(string poleId)
  {
    if (string.IsNullOrEmpty(poleId) || ZDOMan.instance == null) return false;
    if (!_poleZdoIds.TryGetValue(poleId, out var zdoId) || zdoId.IsNone()) return false;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    return zdo != null && zdo.IsValid() && zdo.GetPrefab() == RailPylonTowerPrefabHash;
  }

  /// <summary>
  /// Enforces ZDOs as the single source of truth by pruning any station, pylon tower,
  /// or rail car whose backing ZDO no longer exists in ZDOMan.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private bool Server_PruneDestroyedEntities()
  {
    if (ZDOMan.instance == null) return false;
    var ticks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;

    var removedStations = RailZdoTruthSyncCore.PruneMissingStations(Simulation, IsStationZdoAlive, ticks);
    for (var i = 0; i < removedStations.Count; i++)
      _stationZdoIds.Remove(removedStations[i]);

    var removedPoles = RailZdoTruthSyncCore.PruneMissingPylonTowers(Simulation, IsPoleZdoAlive, ticks);
    for (var i = 0; i < removedPoles.Count; i++)
      _poleZdoIds.Remove(removedPoles[i]);

    var removedCars = Server_PruneDestroyedCars();
    return removedStations.Count > 0 || removedPoles.Count > 0 || removedCars;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void PersistStationLinesForEndpoints(string? canonicalOwnerId, string stationAId, string stationBId)
  {
    if (!string.IsNullOrEmpty(canonicalOwnerId))
      PersistStationLinesToZdo(canonicalOwnerId!);
    if (!string.IsNullOrEmpty(stationAId) && !string.Equals(stationAId, canonicalOwnerId, StringComparison.Ordinal))
      PersistStationLinesToZdo(stationAId);
    if (!string.IsNullOrEmpty(stationBId) &&
        !string.Equals(stationBId, canonicalOwnerId, StringComparison.Ordinal) &&
        !string.Equals(stationBId, stationAId, StringComparison.Ordinal))
      PersistStationLinesToZdo(stationBId);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private ZDO? ResolveStationZdo(string stationId)
  {
    if (string.IsNullOrEmpty(stationId) || ZDOMan.instance == null) return null;
    if (_stationZdoIds.TryGetValue(stationId, out var zdoId) && !zdoId.IsNone())
    {
      var cached = ZDOMan.instance.GetZDO(zdoId);
      if (cached != null && cached.IsValid()) return cached;
    }

    if (ZDOMan.instance.m_objectsByID != null)
    {
      foreach (var candidate in ZDOMan.instance.m_objectsByID.Values)
      {
        if (candidate == null || !candidate.IsValid() || candidate.GetPrefab() != RailStationPrefabHash) continue;
        var candidateId = candidate.GetString(RailZdoVars.RailStationId, string.Empty);
        if (string.IsNullOrEmpty(candidateId))
          candidateId = $"station_{candidate.m_uid.UserID}_{candidate.m_uid.ID}";
        if (string.Equals(candidateId, stationId, StringComparison.Ordinal))
        {
          _stationZdoIds[stationId] = candidate.m_uid;
          return candidate;
        }
      }
    }

    return null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void PersistStationLinesToZdo(string stationId)
  {
    var zdo = ResolveStationZdo(stationId);
    if (zdo == null || !zdo.IsValid()) return;

    var serialized = RailZdoTruthSyncCore.SerializeStationOwnedLines(
      Simulation,
      stationId,
      lines => RailJsonSerializer.Serialize(lines, false));

    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
    zdo.Set(RailZdoVars.RailStationLines, serialized);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void PersistCarTripStateToZdo(string carId, long currentTicks)
  {
    if (string.IsNullOrEmpty(carId) || ZDOMan.instance == null) return;
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    PersistCarTripStateToZdo(car, currentTicks);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void PersistCarTripStateToZdo(RailCarState car, long currentTicks)
  {
    if (car == null || ZDOMan.instance == null) return;
    ZDOID zdoId;
    if (_carZdoIds.TryGetValue(car.CarId, out var mapped) && !mapped.IsNone())
    {
      zdoId = mapped;
    }
    else if (car.ZdoUserId != 0L || car.ZdoId != 0u)
    {
      zdoId = new ZDOID(car.ZdoUserId, car.ZdoId);
      _carZdoIds[car.CarId] = zdoId;
    }
    else
    {
      return;
    }

    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null || !zdo.IsValid()) return;

    var tripData = RailCarZdoSyncHelper.BuildTripPersistenceData(Simulation, car, currentTicks);
    var serialized = tripData != null ? RailJsonSerializer.Serialize(tripData, false) : string.Empty;
    var existing = zdo.GetString(RailZdoVars.RailCarTripState, string.Empty);
    if (string.Equals(existing, serialized, StringComparison.Ordinal)) return;

    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
    zdo.Set(RailZdoVars.RailCarTripState, serialized);
  }

  /// <summary>
  /// Flushes every rail car's current active route and live progress into its backing ZDO.
  /// Called periodically on the server tick and immediately before <see cref="ZNet.SaveWorld"/>.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_PersistAllCarTripStatesToZdo(long? ticksOverride = null)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null) return;
    var currentTicks = ticksOverride ?? ZNet.instance.GetTime().Ticks;
    foreach (var car in Simulation.Cars.Values)
    {
      if (car == null) continue;
      PersistCarTripStateToZdo(car, currentTicks);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void PersistCarScheduleToZdo(string carId)
  {
    if (string.IsNullOrEmpty(carId) || ZDOMan.instance == null) return;
    if (!Simulation.TryGetCar(carId, out var car) || car == null) return;
    if (!_carZdoIds.TryGetValue(carId, out var zdoId) || zdoId.IsNone()) return;
    var zdo = ZDOMan.instance.GetZDO(zdoId);
    if (zdo == null || !zdo.IsValid()) return;

    var serialized = RailScheduleSerializer.SerializeSchedule(car.Schedule, null, false);
    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
    zdo.Set(RailZdoVars.RailCarSchedule, serialized);
    zdo.Set(RailZdoVars.RailCarScheduleEnabled, car.Schedule.Enabled);
  }

  /// <summary>
  /// Initializes the server's rail network exclusively from live ZDOs in ZDOMan.
  /// No external JSON files are read or written on disk.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void Server_InitializeFromZdos()
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var worldName = ZNet.instance.GetWorldName();
    if (string.IsNullOrEmpty(worldName)) return;

    var worldKey = GetWorldKey();
    if (string.Equals(_loadedWorldKey, worldKey, StringComparison.Ordinal)) return;
    _loadedWorldKey = worldKey;
    _syncedPeerIds.Clear();
    _stationZdoIds.Clear();
    _poleZdoIds.Clear();
    _carZdoIds.Clear();
    _carTelemetryTracker.Clear();

    Simulation.Clear();
    Server_ScanZdoWatcherForRailZdos();
    _swivelStationTriggerDispatcher.SeedSnapshot(Simulation.Cars.Values, Simulation.Graph.Stations.Values);
    _carTelemetryTracker.RecordBroadcast(Simulation.Cars.Values);
    NetworkVersion++;
    LoggerProvider.LogInfo(
      $"[RailNetworkController] Initialized rail network from ZDOs: {Simulation.Graph.Stations.Count} station(s), {Simulation.Graph.Lines.Count} line(s), {Simulation.PylonTowers.Count} pole(s), {Simulation.Cars.Count} car(s).");
    OnTopologyChanged?.Invoke();
    OnNetworkChanged?.Invoke();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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
        if (peers[i] != null && peers[i].IsReady())
          activeIds.Add(peers[i].m_uid);

      _syncedPeerIds.RemoveWhere(id => !activeIds.Contains(id));
    }

    for (var i = 0; i < peers.Count; i++)
    {
      var peer = peers[i];
      if (peer == null || !peer.IsReady()) continue;
      if (_syncedPeerIds.Add(peer.m_uid)) RailSystemRPC.BroadcastSnapshot(Simulation.ExportSnapshot(), peer.m_uid);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private static string GetWorldKey()
  {
    var worldName = ZNet.instance != null ? ZNet.instance.GetWorldName() : string.Empty;
    var worldUid = ZNet.instance != null ? ZNet.instance.GetWorldUID().ToString() : "0";
    return $"{worldName}_{worldUid}";
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void BroadcastAndNotify()
  {
    _carTelemetryTracker.RecordBroadcast(Simulation.Cars.Values);
    NetworkVersion++;
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      _swivelStationTriggerHost ??= new ValheimSwivelStationTriggerHost(this);
      _swivelStationTriggerDispatcher.ProcessTransitions(
        Simulation.Cars.Values,
        Simulation.Graph.Stations,
        _swivelStationTriggerHost);
      RailSystemRPC.BroadcastSnapshot(Simulation.ExportSnapshot());
    }

    OnTopologyChanged?.Invoke();
    OnNetworkChanged?.Invoke();
  }

  /// <summary>
  /// Discovers nearby Eitr Power Storages, Power Generators (Sources), or Power Pylons
  /// for every Rail Station using PowerSystemClusterManager.Networks (authoritative cluster keys
  /// &amp; ZDO positions, works across unloaded zones even when in-memory data.NetworkId is unset).
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private bool Server_RefreshCarOnboardPower()
  {
    var anyChanged = false;
    var storages = PowerSystemRegistry.GetAllStorages();

    foreach (var car in Simulation.Cars.Values)
    {
      var totalEnergy = 0f;
      var totalCapacity = 0f;

      if (TryGetCarPersistentId(car, out var persistentId))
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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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

      var currentEnergy = Mathf.Max(0f,
        Mathf.Max(storage!.Energy, zdo.GetFloat(VehicleZdoVars.PowerSystem_Energy, storage.Energy)));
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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public List<string> GetStationConnectedPowerNetworkIds(string stationId)
  {
    return Simulation.Graph.GetConnectedPowerNetworkIds(stationId);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public float GetAvailableStationNetworkEnergy(string stationId)
  {
    GetStationNetworkEnergySummary(stationId, out var available, out _, out _);
    return available;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void GetStationNetworkEnergySummary(
    string stationId,
    out float available,
    out float capacity,
    out int connectedNetworkCount)
  {
    var networkIds = GetStationConnectedPowerNetworkIds(stationId);
    connectedNetworkCount = networkIds.Count;
    available = 0f;
    capacity = 0f;
    for (var i = 0; i < networkIds.Count; i++)
    {
      GetPowerNetworkEnergySummary(networkIds[i], out var netAvail, out var netCap);
      available += netAvail;
      capacity += netCap;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public void GetPowerNetworkEnergySummary(string networkId, out float available, out float capacity)
  {
    available = 0f;
    capacity = 0f;
    if (string.IsNullOrEmpty(networkId)) return;
    if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData)) return;

    for (var i = 0; i < simData.Storages.Count; i++)
    {
      var storage = simData.Storages[i];
      var zdoEnergy = storage.zdo != null && storage.zdo.IsValid()
        ? storage.zdo.GetFloat(VehicleZdoVars.PowerSystem_Energy, storage.Energy)
        : storage.Energy;
      var zdoCap = storage.zdo != null && storage.zdo.IsValid()
        ? storage.zdo.GetFloat(VehicleZdoVars.PowerSystem_EnergyCapacity, storage.EnergyCapacity)
        : storage.EnergyCapacity;
      available += Mathf.Max(0f, Mathf.Max(storage.Energy, zdoEnergy));
      capacity += Mathf.Max(0f, Mathf.Max(storage.EnergyCapacity, zdoCap));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public bool TryConsumeStationNetworkEnergy(string stationId, float amount, out string error)
  {
    var networkIds = GetStationConnectedPowerNetworkIds(stationId);
    var primaryNetworkId = networkIds.Count > 0 ? networkIds[0] : string.Empty;
    var available = GetAvailableStationNetworkEnergy(stationId);
    if (!RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(true, primaryNetworkId, available, amount, out error))
      return false;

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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  public bool TryConsumePowerNetworkEnergy(string networkId, float amount, out string error)
  {
    var available = GetAvailablePowerNetworkEnergy(networkId);
    if (!RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(true, networkId, available, amount, out error)) return false;

    ConsumePowerNetworkEnergy(networkId, amount);
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private RailCarMovementDriverCore GetOrCreateServerPoseEvaluator(string carId)
  {
    if (!_serverPoseEvaluators.TryGetValue(carId, out var evaluator) || evaluator == null)
    {
      evaluator = new RailCarMovementDriverCore();
      _serverPoseEvaluators[carId] = evaluator;
    }

    return evaluator;
  }

  /// <summary>
  /// Purely data-driven authoritative ZDO pose update run exclusively on the Server / LAN Host.
  /// Owns every RailVehicle ZDO unconditionally (regardless of whether Unity objects are instantiated
  /// on the server) and writes the exact canonical pose computed from RailNetworkSimulationCore.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour and Valheim ZNet/ZDOMan/PowerSystem integration adapter; rail simulation and telemetry logic are covered by RailNetworkSimulationCore, RailZdoTruthSyncCore, and RailCarTelemetryTracker tests.")]
  private void Server_UpdateAuthoritativeCarZdoPositions(long currentTicks)
  {
    if (ZDOMan.instance == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;

    var passingSnapshots = Simulation.BuildActivePassingSnapshots(currentTicks);
    var encounterDist = RailConfig.PassingEncounterDistance?.Value ?? 40f;
    var clearance = RailConfig.PassingVerticalClearance?.Value ?? 6f;

    foreach (var car in Simulation.Cars.Values)
    {
      if (car == null) continue;
      ZDOID zdoId;
      if (!_carZdoIds.TryGetValue(car.CarId, out zdoId) || zdoId.IsNone())
      {
        if (car.ZdoUserId == 0L && car.ZdoId == 0u) continue;
        zdoId = new ZDOID(car.ZdoUserId, car.ZdoId);
        _carZdoIds[car.CarId] = zdoId;
      }

      var zdo = ZDOMan.instance.GetZDO(zdoId);
      if (zdo == null || !zdo.IsValid()) continue;

      // Server / LAN Host must always own RailVehicle ZDOs to prevent client-vs-server ownership fighting.
      if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());

      var evaluator = GetOrCreateServerPoseEvaluator(car.CarId);
      if (!evaluator.TryEvaluateAuthoritativePose(
            car,
            Simulation.Graph,
            Simulation.Cars.Values,
            currentTicks,
            0f,
            passingSnapshots,
            encounterDist,
            clearance,
            0f,
            out var pose) || !pose.HasValidPose)
      {
        continue;
      }

      var previousPos = zdo.GetPosition();
      if (RailCarMovementDriverCore.ShouldSyncAuthoritativeZdoPose(
            previousPos,
            zdo.GetRotation(),
            pose.Position,
            pose.Rotation))
      {
        var sectorChanged = ZoneSystem.GetZone(previousPos) != ZoneSystem.GetZone(pose.Position);
        zdo.SetPosition(pose.Position);
        zdo.SetRotation(pose.Rotation);
        if (sectorChanged && !ZNet.IsSinglePlayer)
        {
          ZDOMan.instance.ForceSendZDO(zdo.m_uid);
        }
      }
    }
  }
}
