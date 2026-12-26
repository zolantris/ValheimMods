// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Cross-mod soft-dependency bridge allowing VehicleCore, VehicleTools, and other modules
  /// to interact with the RailSystem package (<c>zolantris.VehicleRails</c>) without a hard DLL reference.
  /// </summary>
  public interface IRailNetworkService
  {
    bool IsRailSystemActive { get; }
    bool ShowRoutesOnMap { get; set; }
    bool ShowStationsOnMap { get; set; }
    bool ShowRailCarsOnMap { get; set; }
    float MaxDockingDistance { get; }
    Vector3 DefaultStationDockOffset { get; }
    int MaxSelfDestructPlayerPieces { get; }

    event Action? OnShowRailCarsOnMapChanged;

    bool TryGetStationPose(string stationId, out Vector3 position, out float yawDegrees);
    bool TryGetStationName(string stationId, out string name);
    int GetStationConnectedLineCount(string stationId);
    IReadOnlyList<string> GetStationConnectedPowerNetworkIds(string stationId);
    IReadOnlyCollection<string> GetAllStationNames();
    string PickUniqueDockStationName(IReadOnlyCollection<string> existingNames, string stationId);

    void RegisterStationZdo(string stationId, long zdoUserId, uint zdoId);
    void RegisterStationFromScene(
      string stationId,
      string stationName,
      Vector3 position,
      float yawDegrees,
      string powerNetworkId,
      Vector3 dockOffset,
      float dockYawOffset,
      bool isServer);
    void RemoveStation(string stationId, bool isServer);
    GameObject? SpawnRailPlatformAtDock(string stationId, Vector3 stationPos, float stationYaw, Vector3 defaultDockOffset);

    void RequestFullSyncIfClient();
    void RequestOpenStation(string stationId);
    void ConfigureStationPylonChild(GameObject pylonChild);
    void AttachStationPylonChild(Transform parent, string childName, Vector3 localPosition);

    bool TryResolveRailVehiclePose(
      string rawCarId,
      long zdoUserId,
      uint zdoId,
      long currentTicks,
      Vector3 fallbackPosition,
      out Vector3 position,
      out Quaternion rotation);
    void ClearMapPoseCache();

    bool TryReconcileSwivelDockState(object swivelBridge);
    void SyncVehicleNameToRailNetwork(GameObject vehicleGo, string newName);
    void NotifyVehicleChassisBoundsChanged(GameObject vehicleGo, Bounds? bounds);
    void AttachRailVehicleComponents(GameObject vehiclePrefab);
    bool AreRailPrefabsEnabled { get; }
    void OnMinimapStart(object minimap);
  }

  /// <summary>
  /// Default no-op <see cref="IRailNetworkService"/> when <c>zolantris.VehicleRails</c> is not installed.
  /// </summary>
  public sealed class NoOpRailNetworkService : IRailNetworkService
  {
    public static NoOpRailNetworkService Instance { get; } = new NoOpRailNetworkService();

    public bool IsRailSystemActive => false;
    public bool ShowRoutesOnMap { get; set; }
    public bool ShowStationsOnMap { get; set; } = true;
    public bool ShowRailCarsOnMap { get; set; } = true;
    public float MaxDockingDistance => 15f;
    public Vector3 DefaultStationDockOffset => new Vector3(0f, 0.5f, 8f);
    public int MaxSelfDestructPlayerPieces => 5;
    public bool AreRailPrefabsEnabled => false;

    public event Action? OnShowRailCarsOnMapChanged
    {
      add { }
      remove { }
    }

    public bool TryGetStationPose(string stationId, out Vector3 position, out float yawDegrees)
    {
      position = Vector3.zero;
      yawDegrees = 0f;
      return false;
    }

    public bool TryGetStationName(string stationId, out string name)
    {
      name = string.Empty;
      return false;
    }

    public int GetStationConnectedLineCount(string stationId) => 0;

    public IReadOnlyList<string> GetStationConnectedPowerNetworkIds(string stationId) => Array.Empty<string>();

    public IReadOnlyCollection<string> GetAllStationNames() => Array.Empty<string>();

    public string PickUniqueDockStationName(IReadOnlyCollection<string> existingNames, string stationId)
    {
      if (string.IsNullOrWhiteSpace(stationId)) return "Vehicle Station";
      var suffix = stationId.Length > 6 ? stationId.Substring(stationId.Length - 6) : stationId;
      return $"Vehicle Station {suffix}";
    }

    public void RegisterStationZdo(string stationId, long zdoUserId, uint zdoId) { }

    public void RegisterStationFromScene(
      string stationId,
      string stationName,
      Vector3 position,
      float yawDegrees,
      string powerNetworkId,
      Vector3 dockOffset,
      float dockYawOffset,
      bool isServer) { }

    public void RemoveStation(string stationId, bool isServer) { }

    public GameObject? SpawnRailPlatformAtDock(string stationId, Vector3 stationPos, float stationYaw, Vector3 defaultDockOffset) => null;

    public void RequestFullSyncIfClient() { }

    public void RequestOpenStation(string stationId) { }

    public void ConfigureStationPylonChild(GameObject pylonChild) { }

    public void AttachStationPylonChild(Transform parent, string childName, Vector3 localPosition) { }

    public bool TryResolveRailVehiclePose(
      string rawCarId,
      long zdoUserId,
      uint zdoId,
      long currentTicks,
      Vector3 fallbackPosition,
      out Vector3 position,
      out Quaternion rotation)
    {
      position = fallbackPosition;
      rotation = Quaternion.identity;
      return false;
    }

    public void ClearMapPoseCache() { }

    public bool TryReconcileSwivelDockState(object swivelBridge) => false;

    public void SyncVehicleNameToRailNetwork(GameObject vehicleGo, string newName) { }

    public void NotifyVehicleChassisBoundsChanged(GameObject vehicleGo, Bounds? bounds) { }

    public void AttachRailVehicleComponents(GameObject vehiclePrefab) { }

    public void OnMinimapStart(object minimap) { }
  }

  /// <summary>
  /// Static service locator for <see cref="IRailNetworkService"/>.
  /// </summary>
  public static class RailServiceRegistry
  {
    private static readonly object SyncRoot = new object();
    private static IRailNetworkService _current = NoOpRailNetworkService.Instance;

    public static IRailNetworkService Current
    {
      get
      {
        lock (SyncRoot)
        {
          return _current;
        }
      }
    }

    public static bool IsRailSystemActive => Current.IsRailSystemActive;

    public static event Action<IRailNetworkService>? OnServiceChanged;

    public static void Register(IRailNetworkService service)
    {
      if (service == null) throw new ArgumentNullException(nameof(service));
      lock (SyncRoot)
      {
        _current = service;
      }
      OnServiceChanged?.Invoke(service);
    }

    public static void Unregister(IRailNetworkService service)
    {
      if (service == null) return;
      IRailNetworkService next;
      lock (SyncRoot)
      {
        if (!ReferenceEquals(_current, service)) return;
        _current = NoOpRailNetworkService.Instance;
        next = _current;
      }
      OnServiceChanged?.Invoke(next);
    }

    public static void Reset()
    {
      IRailNetworkService next;
      lock (SyncRoot)
      {
        _current = NoOpRailNetworkService.Instance;
        next = _current;
      }
      OnServiceChanged?.Invoke(next);
    }
  }
}
