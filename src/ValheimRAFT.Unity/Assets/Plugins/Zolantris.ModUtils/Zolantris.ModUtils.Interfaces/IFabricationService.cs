// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Cross-mod soft-dependency bridge allowing VehicleCore and VehicleRails to interact
  /// with VehicleTools fabrication, blueprint holograms, and scrapping without a hard DLL reference.
  /// </summary>
  public interface IFabricationService
  {
    bool IsFabricationActive { get; }
    event Action<string>? OnStationStateChanged;

    bool IsVehicleFabricating(int vehiclePersistentId);
    void OnVehicleStationStarted(Component stationComponent, string stationId, bool isServer);
    void ClearScrapHighlight();
    void BuildStationBuilderTab(Transform contentRoot, string stationId, Action onChanged, Action<string> setStatus);
    bool ShouldRefreshBuilderTab(string stationId, bool isBuilderTabActive, float now);
    void ResetBuilderSnapshotTracker();

    bool IsSurtlingCorePowerEnabled { get; }
    void GetStationChargeStatus(string stationId, out float currentCharge, out float maxCharge);
    bool TryUseChargeItemOnStation(string stationId, string itemPrefabName, Func<bool> tryConsumeOneItem, Action<string>? notifyPlayer);
    string GetStationPowerHoverLine(string stationId);
    void OnVehicleStationDestroyed(string stationId, Vector3 worldPosition, bool isServer);
  }

  /// <summary>
  /// Default no-op <see cref="IFabricationService"/> when <c>zolantris.VehicleTools</c> is not installed.
  /// </summary>
  public sealed class NoOpFabricationService : IFabricationService
  {
    public static NoOpFabricationService Instance { get; } = new NoOpFabricationService();

    public bool IsFabricationActive => false;

    public event Action<string>? OnStationStateChanged
    {
      add { }
      remove { }
    }

    public bool IsVehicleFabricating(int vehiclePersistentId) => false;

    public void OnVehicleStationStarted(Component stationComponent, string stationId, bool isServer) { }

    public void ClearScrapHighlight() { }

    public void BuildStationBuilderTab(Transform contentRoot, string stationId, Action onChanged, Action<string> setStatus) { }

    public bool ShouldRefreshBuilderTab(string stationId, bool isBuilderTabActive, float now) => false;

    public void ResetBuilderSnapshotTracker() { }

    public bool IsSurtlingCorePowerEnabled => false;

    public void GetStationChargeStatus(string stationId, out float currentCharge, out float maxCharge)
    {
      currentCharge = 0f;
      maxCharge = 0f;
    }

    public bool TryUseChargeItemOnStation(string stationId, string itemPrefabName, Func<bool> tryConsumeOneItem, Action<string>? notifyPlayer) => false;

    public string GetStationPowerHoverLine(string stationId) => string.Empty;

    public void OnVehicleStationDestroyed(string stationId, Vector3 worldPosition, bool isServer) { }
  }

  /// <summary>
  /// Static service locator for <see cref="IFabricationService"/>.
  /// </summary>
  public static class FabricationServiceRegistry
  {
    private static readonly object SyncRoot = new object();
    private static IFabricationService _current = NoOpFabricationService.Instance;

    public static IFabricationService Current
    {
      get
      {
        lock (SyncRoot)
        {
          return _current;
        }
      }
    }

    public static bool IsFabricationActive => Current.IsFabricationActive;

    public static event Action<IFabricationService>? OnServiceChanged;

    public static void Register(IFabricationService service)
    {
      if (service == null) throw new ArgumentNullException(nameof(service));
      lock (SyncRoot)
      {
        _current = service;
      }
      OnServiceChanged?.Invoke(service);
    }

    public static void Unregister(IFabricationService service)
    {
      if (service == null) return;
      IFabricationService next;
      lock (SyncRoot)
      {
        if (!ReferenceEquals(_current, service)) return;
        _current = NoOpFabricationService.Instance;
        next = _current;
      }
      OnServiceChanged?.Invoke(next);
    }

    public static void Reset()
    {
      IFabricationService next;
      lock (SyncRoot)
      {
        _current = NoOpFabricationService.Instance;
        next = _current;
      }
      OnServiceChanged?.Invoke(next);
    }
  }
}
