// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Cross-mod snapshot summary of logistics supply, demand, or onboard cargo
  /// returned through <see cref="ILogisticsBridge"/> for rail scheduling.
  /// </summary>
  public struct LogisticsRailQuerySummary
  {
    public int AvailableCount;
    public int UnmetDemandCount;
    public int TotalCapacity;
    public float FillRatio;
    public bool HasActiveTransfer;
  }

  /// <summary>
  /// Cross-mod soft-dependency bridge allowing satellite mods (such as RailSystem and VehicleTools)
  /// to query and request transfers from Logistics containers without a hard DLL reference.
  /// </summary>
  public interface ILogisticsBridge
  {
    bool IsLogisticsActive { get; }
    float DefaultTransferRadiusMeters { get; }
    float EitrTransferBeamWidthScale { get; }
    bool IsLogisticsCrate(GameObject? go);
    bool HasNearbyLogisticsNetwork(Vector3 worldPosition, float rangeMeters);
    int CountAvailableItems(Vector3 worldPosition, float rangeMeters, string itemPrefabName);
    bool TryRequestItemTransfer(Vector3 sourcePosition, Vector3 destinationPosition, string itemPrefabName, int count);
    LogisticsRailQuerySummary QueryStationSupply(Vector3 stationPosition, string channelId, string? itemPrefabName, float minSearchRadiusMeters);
    LogisticsRailQuerySummary QueryStationDemand(Vector3 stationPosition, string channelId, string? itemPrefabName, float minSearchRadiusMeters);
    LogisticsRailQuerySummary QueryVehicleCargo(int persistentVehicleId, string channelId, string? itemPrefabName);
  }

  /// <summary>
  /// Default no-op <see cref="ILogisticsBridge"/> when the Logistics package is not installed.
  /// </summary>
  public sealed class NoOpLogisticsBridge : ILogisticsBridge
  {
    public static NoOpLogisticsBridge Instance { get; } = new NoOpLogisticsBridge();

    public bool IsLogisticsActive => false;
    public float DefaultTransferRadiusMeters => 12f;
    public float EitrTransferBeamWidthScale => 1.0f;

    public bool IsLogisticsCrate(GameObject? go) =>
      go != null && LogisticsPrefabNames.IsLogisticsPrefab(go.name);

    public bool HasNearbyLogisticsNetwork(Vector3 worldPosition, float rangeMeters) => false;

    public int CountAvailableItems(Vector3 worldPosition, float rangeMeters, string itemPrefabName) => 0;

    public bool TryRequestItemTransfer(
      Vector3 sourcePosition,
      Vector3 destinationPosition,
      string itemPrefabName,
      int count) => false;

    public LogisticsRailQuerySummary QueryStationSupply(
      Vector3 stationPosition,
      string channelId,
      string? itemPrefabName,
      float minSearchRadiusMeters) => default;

    public LogisticsRailQuerySummary QueryStationDemand(
      Vector3 stationPosition,
      string channelId,
      string? itemPrefabName,
      float minSearchRadiusMeters) => default;

    public LogisticsRailQuerySummary QueryVehicleCargo(
      int persistentVehicleId,
      string channelId,
      string? itemPrefabName) => default;
  }

  /// <summary>
  /// Static service locator for <see cref="ILogisticsBridge"/>.
  /// </summary>
  public static class LogisticsBridgeRegistry
  {
    private static readonly object SyncRoot = new object();
    private static readonly List<Func<int, bool>> DockedVehicleProviders = new List<Func<int, bool>>();
    private static ILogisticsBridge _current = NoOpLogisticsBridge.Instance;

    public static ILogisticsBridge Current
    {
      get
      {
        lock (SyncRoot)
        {
          return _current;
        }
      }
    }

    public static bool IsLogisticsActive => Current.IsLogisticsActive;

    public static event Action<ILogisticsBridge>? OnBridgeChanged;

    public static void Register(ILogisticsBridge bridge)
    {
      if (bridge == null) throw new ArgumentNullException(nameof(bridge));

      lock (SyncRoot)
      {
        _current = bridge;
      }

      OnBridgeChanged?.Invoke(bridge);
    }

    public static void Unregister(ILogisticsBridge bridge)
    {
      if (bridge == null) return;

      bool changed;
      lock (SyncRoot)
      {
        changed = ReferenceEquals(_current, bridge);
        if (changed)
        {
          _current = NoOpLogisticsBridge.Instance;
        }
      }

      if (changed)
      {
        OnBridgeChanged?.Invoke(NoOpLogisticsBridge.Instance);
      }
    }

    public static void RegisterDockedVehicleProvider(Func<int, bool> provider)
    {
      if (provider == null) return;

      lock (SyncRoot)
      {
        if (!DockedVehicleProviders.Contains(provider))
        {
          DockedVehicleProviders.Add(provider);
        }
      }
    }

    public static void UnregisterDockedVehicleProvider(Func<int, bool> provider)
    {
      if (provider == null) return;

      lock (SyncRoot)
      {
        DockedVehicleProviders.Remove(provider);
      }
    }

    public static bool IsVehicleDocked(int persistentVehicleId)
    {
      if (persistentVehicleId == 0) return false;

      Func<int, bool>[] snapshot;
      lock (SyncRoot)
      {
        if (DockedVehicleProviders.Count == 0) return false;
        snapshot = DockedVehicleProviders.ToArray();
      }

      for (var i = 0; i < snapshot.Length; i++)
      {
        if (snapshot[i](persistentVehicleId))
        {
          return true;
        }
      }

      return false;
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        _current = NoOpLogisticsBridge.Instance;
        DockedVehicleProviders.Clear();
        OnBridgeChanged = null;
      }
    }
  }
}
