using System;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.UI;
using Zolantris.ModUtils.Interfaces;

namespace VehicleTools.Services;

/// <summary>
/// Production <see cref="IFabricationService"/> implementation backing VehicleCore and
/// VehicleRails soft-dependency hooks for blueprint fabrication, holograms, and scrapping.
/// </summary>
public sealed class FabricationService : IFabricationService
{
  public static FabricationService Instance { get; } = new();

  private readonly FabricationSnapshotChangeTracker _builderSnapshotChanges = new();
  private bool _isSubscribed;

  public bool IsFabricationActive => true;

  public event Action<string>? OnStationStateChanged;

  public void Subscribe()
  {
    if (_isSubscribed) return;
    VehicleFabricationController.OnStationStateChanged += HandleStationStateChanged;
    _isSubscribed = true;
  }

  public void Unsubscribe()
  {
    if (!_isSubscribed) return;
    VehicleFabricationController.OnStationStateChanged -= HandleStationStateChanged;
    _isSubscribed = false;
  }

  private void HandleStationStateChanged(string stationId, StationFabricationSnapshot snapshot)
  {
    if (!_builderSnapshotChanges.TryMarkChanged(snapshot)) return;
    OnStationStateChanged?.Invoke(stationId);
  }

  public bool IsVehicleFabricating(int vehiclePersistentId)
  {
    return vehiclePersistentId != 0 && VehicleFabricationController.IsVehicleFabricating(vehiclePersistentId);
  }

  public void OnVehicleStationStarted(Component stationComponent, string stationId, bool isServer)
  {
    if (stationComponent == null || string.IsNullOrEmpty(stationId)) return;
    var go = stationComponent.gameObject;
    var hologram = go.GetComponent<FabricationHologramProjector>() ??
                   go.AddComponent<FabricationHologramProjector>();
    hologram.BindStation(stationId);
    if (!isServer)
    {
      FabricationRPC.RequestSync(stationId);
    }
  }

  public void ClearScrapHighlight()
  {
    VehicleScrapHighlightController.ClearHighlight();
  }

  public void BuildStationBuilderTab(Transform contentRoot, string stationId, Action onChanged, Action<string> setStatus)
  {
    VehicleStationBuilderTabView.Build(contentRoot, stationId, onChanged, setStatus);
  }

  public bool ShouldRefreshBuilderTab(string stationId, bool isBuilderTabActive, float now)
  {
    return isBuilderTabActive && !string.IsNullOrEmpty(stationId);
  }

  public void ResetBuilderSnapshotTracker()
  {
    _builderSnapshotChanges.Reset();
  }
}
