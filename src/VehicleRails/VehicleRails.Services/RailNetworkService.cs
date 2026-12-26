using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.UI;
using Zolantris.ModUtils.Interfaces;

namespace VehicleRails.Services;

/// <summary>
/// Production <see cref="IRailNetworkService"/> implementation backed by <see cref="RailNetworkController"/>.
/// </summary>
public sealed class RailNetworkService : IRailNetworkService
{
  public static RailNetworkService Instance { get; } = new();

  private readonly Dictionary<string, RailCarMovementDriverCore> _mapPoseEvaluators = new(StringComparer.Ordinal);
  private Action? _onShowRailCarsOnMapChanged;

  public bool IsRailSystemActive => true;

  public bool ShowRoutesOnMap
  {
    get => RailConfig.ShowRoutesOnMap?.Value ?? false;
    set
    {
      if (RailConfig.ShowRoutesOnMap != null)
        RailConfig.ShowRoutesOnMap.Value = value;
    }
  }

  public bool ShowStationsOnMap
  {
    get => RailConfig.ShowStationsOnMap?.Value ?? true;
    set
    {
      if (RailConfig.ShowStationsOnMap != null)
        RailConfig.ShowStationsOnMap.Value = value;
    }
  }

  public bool ShowRailCarsOnMap
  {
    get => RailConfig.ShowRailCarsOnMap?.Value ?? true;
    set
    {
      if (RailConfig.ShowRailCarsOnMap != null)
        RailConfig.ShowRailCarsOnMap.Value = value;
    }
  }

  public float MaxDockingDistance => RailConfig.MaxDockingDistance?.Value ?? 15f;
  public Vector3 DefaultStationDockOffset => RailConfig.GetDefaultStationDockOffset();
  public int MaxSelfDestructPlayerPieces =>
    RailConfig.RailSelfDestructMaxPiecesForPlayers?.Value ?? RailSelfDestructPolicy.DefaultMaxPlayerPieces;
  public bool AreRailPrefabsEnabled => RailConfig.EnableRailPrefabs?.Value ?? true;

  public event Action? OnShowRailCarsOnMapChanged
  {
    add => _onShowRailCarsOnMapChanged += value;
    remove => _onShowRailCarsOnMapChanged -= value;
  }

  internal void NotifyShowRailCarsOnMapChanged()
  {
    _onShowRailCarsOnMapChanged?.Invoke();
  }

  public bool TryGetStationPose(string stationId, out Vector3 position, out float yawDegrees)
  {
    var controller = RailNetworkController.Instance;
    if (controller != null &&
        controller.Simulation.Graph.TryGetStation(stationId, out var station) &&
        station != null)
    {
      position = station.Position;
      yawDegrees = station.DockYawDegrees;
      return true;
    }

    position = Vector3.zero;
    yawDegrees = 0f;
    return false;
  }

  public bool TryGetStationName(string stationId, out string name)
  {
    var controller = RailNetworkController.Instance;
    if (controller != null &&
        controller.Simulation.Graph.TryGetStation(stationId, out var station) &&
        station != null &&
        !string.IsNullOrWhiteSpace(station.Name))
    {
      name = station.Name;
      return true;
    }

    name = string.Empty;
    return false;
  }

  public int GetStationConnectedLineCount(string stationId)
  {
    var controller = RailNetworkController.Instance;
    if (controller == null || string.IsNullOrEmpty(stationId)) return 0;
    return controller.Simulation.Graph.GetLinesForStation(stationId).Count;
  }

  public IReadOnlyList<string> GetStationConnectedPowerNetworkIds(string stationId)
  {
    var controller = RailNetworkController.Instance;
    if (controller == null || string.IsNullOrEmpty(stationId)) return Array.Empty<string>();
    if (!controller.Simulation.Graph.TryGetStation(stationId, out var record) || record == null)
      return Array.Empty<string>();
    return controller.GetStationConnectedPowerNetworkIds(stationId);
  }

  public IReadOnlyCollection<string> GetAllStationNames()
  {
    var controller = RailNetworkController.Instance;
    if (controller == null) return Array.Empty<string>();
    var names = new List<string>();
    foreach (var st in controller.Simulation.Graph.Stations.Values)
    {
      if (st != null && !string.IsNullOrWhiteSpace(st.Name))
        names.Add(st.Name);
    }
    return names;
  }

  public string PickUniqueDockStationName(IReadOnlyCollection<string> existingNames, string stationId)
  {
    return RailNameCatalog.PickUniqueDockStationName(existingNames, stationId);
  }

  public void RegisterStationZdo(string stationId, long zdoUserId, uint zdoId)
  {
    RailNetworkController.EnsureInstance()?.RegisterStationZdo(stationId, new ZDOID(zdoUserId, zdoId));
  }

  public void RegisterStationFromScene(
    string stationId,
    string stationName,
    Vector3 position,
    float yawDegrees,
    string powerNetworkId,
    Vector3 dockOffset,
    float dockYawOffset,
    bool isServer)
  {
    var controller = RailNetworkController.EnsureInstance();
    if (controller == null) return;
    if (controller.Simulation.Graph.TryGetStation(stationId, out _)) return;

    var stationData = new VehicleStationData(
      stationId,
      stationName,
      position,
      yawDegrees,
      powerNetworkId,
      "default",
      dockOffset,
      dockYawOffset);

    if (isServer)
      controller.Server_RegisterStation(stationData, out _);
    else
      RailSystemRPC.RequestRegisterStation(stationData);
  }

  public void RemoveStation(string stationId, bool isServer)
  {
    if (string.IsNullOrEmpty(stationId)) return;
    if (isServer)
      RailNetworkController.Instance?.Server_RemoveStation(stationId);
    else
      RailSystemRPC.RequestRemoveStation(stationId);
  }

  public GameObject? SpawnRailPlatformAtDock(string stationId, Vector3 stationPos, float stationYaw, Vector3 defaultDockOffset)
  {
    if (ZNetScene.instance == null) return null;
    var prefab = ZNetScene.instance.GetPrefab(PrefabNames.RailVehicle);
    if (prefab == null) return null;

    var dockWorldPos = stationPos + Quaternion.Euler(0f, stationYaw, 0f) * defaultDockOffset;
    var spawnYaw = stationYaw;
    var controller = RailNetworkController.EnsureInstance();
    if (controller != null &&
        controller.Simulation.Graph.TryGetStation(stationId, out var stationData) &&
        stationData != null)
    {
      dockWorldPos = stationData.GetDockWorldPosition();
      spawnYaw = stationData.GetEffectiveDockYawDegrees();
    }

    if (controller != null)
    {
      var stackOffset = RailPassingResolver.ComputeDockStackVerticalOffset(
        string.Empty,
        1f,
        stationId,
        controller.Simulation.Cars.Values,
        RailPassingResolver.DefaultDockStackPadding);
      if (stackOffset > 0f) dockWorldPos += Vector3.up * stackOffset;
    }

    var spawnRot = Quaternion.Euler(0f, spawnYaw, 0f);
    var instance = UnityEngine.Object.Instantiate(prefab, dockWorldPos, spawnRot);
    var driver = instance.GetComponent<RailCarMovementDriver>() ?? instance.AddComponent<RailCarMovementDriver>();

    var nview = instance.GetComponent<ZNetView>();
    var zdo = nview != null && nview.IsValid() ? nview.GetZDO() : null;
    var carId = zdo != null
      ? RailCarZdoSyncHelper.ResolveCarId(string.Empty, zdo.m_uid.UserID, zdo.m_uid.ID)
      : $"railcar_{Guid.NewGuid():N}".Substring(0, 16);
    driver.InitializeCarId(carId);
    driver.MarkRegistrationRequested();

    if (zdo != null && !string.IsNullOrEmpty(stationId))
    {
      zdo.Set(RailZdoVars.RailCarStationId, stationId);
    }

    if (controller != null && zdo != null) controller.RegisterCarZdo(carId, zdo.m_uid);

    var existingVehicleName =
      zdo != null ? zdo.GetString(VehicleCustomConfig.Key_VehicleName, string.Empty) : string.Empty;
    string initialCarName;
    if (!string.IsNullOrWhiteSpace(existingVehicleName))
    {
      initialCarName = RailCarNaming.ResolveCarName(existingVehicleName, carId);
    }
    else
    {
      var existingCarNames = new List<string>();
      if (controller != null)
      {
        foreach (var existing in controller.Simulation.Cars.Values)
        {
          if (existing != null && !string.IsNullOrWhiteSpace(existing.Name))
            existingCarNames.Add(existing.Name);
        }
      }

      initialCarName = RailNameCatalog.PickUniqueVehicleName(existingCarNames, carId);
      if (zdo != null) zdo.Set(VehicleCustomConfig.Key_VehicleName, initialCarName);
    }

    if (controller != null)
    {
      var carState = new RailCarState
      {
        CarId = carId,
        Name = initialCarName,
        CurrentStationId = stationId,
        Status = RailCarStatus.Docked,
        Speed = RailConfig.DefaultRailSpeed?.Value ?? 12f,
        LocalWoodCapacity = RailConfig.LocalWoodCapacity?.Value ?? 200f,
        OnboardEitrCapacity = RailConfig.OnboardEitrCapacity?.Value ?? 500f,
        HeightOffset = RailConfig.DefaultHeightOffset?.Value ?? 0f,
        DisableDamageColliders = RailConfig.DisableDamageCollidersByDefault?.Value ?? true,
        YawSmoothingSeconds = RailConfig.YawSmoothingSeconds?.Value ?? 0.5f,
        VerticalAlignMode = RailConfig.VerticalAlignMode?.Value ?? RailVerticalAlignMode.Bottom,
        ZdoUserId = zdo != null ? zdo.m_uid.UserID : 0L,
        ZdoId = zdo != null ? zdo.m_uid.ID : 0u
      };

      if (ZNet.instance != null && ZNet.instance.IsServer())
        controller.Server_RegisterCar(carState);
      else
        RailSystemRPC.RequestRegisterCar(carState);
    }

    return instance;
  }

  public void RequestFullSyncIfClient()
  {
    RailSystemRPC.RequestFullSync();
  }

  public void RequestOpenStation(string stationId)
  {
    RailUIEvents.RequestOpenStation(stationId);
  }

  public void ConfigureStationPylonChild(GameObject pylonChild)
  {
    RailPrefabs.ConfigurePylonTowerChild(pylonChild);
  }

  public void AttachStationPylonChild(Transform parent, string childName, Vector3 localPosition)
  {
    RailPrefabs.AttachPylonTowerChild(parent, childName, localPosition);
  }

  public bool TryResolveRailVehiclePose(
    string rawCarId,
    long zdoUserId,
    uint zdoId,
    long currentTicks,
    Vector3 fallbackPosition,
    out Vector3 position,
    out Quaternion rotation)
  {
    if (RailMapPoseResolver.TryResolveRailVehiclePose(
          RailNetworkController.Instance?.Simulation,
          rawCarId,
          zdoUserId,
          zdoId,
          currentTicks,
          out position,
          out rotation,
          _mapPoseEvaluators))
    {
      return true;
    }

    position = fallbackPosition;
    rotation = Quaternion.identity;
    return false;
  }

  public void ClearMapPoseCache()
  {
    _mapPoseEvaluators.Clear();
  }

  public bool TryReconcileSwivelDockState(object swivelBridge)
  {
    if (swivelBridge is SwivelComponentBridge bridge)
    {
      RailNetworkController.Instance?.Server_TryReconcileSwivelDockState(bridge);
      return true;
    }
    return false;
  }

  public void SyncVehicleNameToRailNetwork(GameObject vehicleGo, string newName)
  {
    if (vehicleGo == null) return;
    var driver = vehicleGo.GetComponent<RailCarMovementDriver>();
    if (driver != null)
    {
      driver.SyncVehicleNameToRailNetwork(newName);
    }
  }

  public void NotifyVehicleChassisBoundsChanged(GameObject vehicleGo, Bounds? bounds)
  {
    if (vehicleGo == null) return;
    var chassis = vehicleGo.GetComponent<RailVehicleChassisController>();
    if (chassis != null)
    {
      chassis.RebuildChassis(bounds);
    }
  }

  public void AttachRailVehicleComponents(GameObject vehiclePrefab)
  {
    if (vehiclePrefab == null) return;
    if (vehiclePrefab.GetComponent<RailCarMovementDriver>() == null)
      vehiclePrefab.AddComponent<RailCarMovementDriver>();
    if (vehiclePrefab.GetComponent<RailVehicleChassisController>() == null)
      vehiclePrefab.AddComponent<RailVehicleChassisController>();
  }

  public void OnMinimapStart(object minimap)
  {
    if (minimap is Minimap mm)
    {
      RailMapToggleButton.AttachToMinimap(mm);
    }
  }
}

public static class VehicleStationComponentRailExtensions
{
  public static VehicleStationData BuildStationDataFromScene(this VehicleStationComponent station)
  {
    var nview = station.GetComponent<ZNetView>();
    var zdo = nview != null && nview.IsValid() ? nview.GetZDO() : null;
    var powerNetworkId = station.FindNearbyPowerNetworkId();
    var dockOffset = zdo != null
      ? zdo.GetVec3(RailZdoVars.RailDockOffset, RailConfig.GetDefaultStationDockOffset())
      : RailConfig.GetDefaultStationDockOffset();
    var dockYawOffset = zdo != null ? zdo.GetFloat(RailZdoVars.RailDockYawOffset, 0f) : 0f;
    return new VehicleStationData(
      station.StationId,
      station.StationName,
      station.transform.position,
      station.transform.eulerAngles.y,
      powerNetworkId,
      "default",
      dockOffset,
      dockYawOffset);
  }
}
