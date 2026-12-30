using System;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Fabrication;
using ValheimVehicles.UI;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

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

  public bool IsSurtlingCorePowerEnabled => FabricationConfig.GetPowerConfig().EnableSurtlingCorePower;

  public void GetStationChargeStatus(string stationId, out float currentCharge, out float maxCharge)
  {
    var config = FabricationConfig.GetPowerConfig();
    maxCharge = config.MaxStationCharge;
    currentCharge = string.IsNullOrWhiteSpace(stationId)
      ? 0f
      : VehicleFabricationController.GetStationCoreCharge(stationId);
  }

  public bool TryUseChargeItemOnStation(
    string stationId,
    string itemPrefabName,
    Func<bool> tryConsumeOneItem,
    Action<string>? notifyPlayer)
  {
    if (string.IsNullOrWhiteSpace(stationId) || string.IsNullOrWhiteSpace(itemPrefabName) || tryConsumeOneItem == null)
    {
      return false;
    }

    var config = FabricationConfig.GetPowerConfig();
    if (!config.EnableSurtlingCorePower)
    {
      return false;
    }

    if (!StationPowerCore.IsMatchingChargeItem(itemPrefabName, config))
    {
      return false;
    }

    var currentCharge = VehicleFabricationController.GetStationCoreCharge(stationId);
    var preview = StationPowerCore.TryAddCores(currentCharge, 1, config);
    if (!preview.Accepted)
    {
      notifyPlayer?.Invoke(
        preview.RejectionReason == StationChargeRejectionReason.StationFull
          ? "Vehicle Station charge is already full."
          : "Cannot charge Vehicle Station right now.");
      return true;
    }

    if (!tryConsumeOneItem())
    {
      return false;
    }

    FabricationRPC.RequestChargeFromPlayerItem(stationId, 1);
    notifyPlayer?.Invoke(
      $"Charged Vehicle Station (+{preview.ChargeAdded:0} power, {preview.NewStationCharge:0}/{preview.MaxStationCharge:0}).");
    return true;
  }

  public string GetStationPowerHoverLine(string stationId)
  {
    var config = FabricationConfig.GetPowerConfig();
    if (!config.EnableSurtlingCorePower || string.IsNullOrWhiteSpace(stationId))
    {
      return string.Empty;
    }

    var currentCharge = VehicleFabricationController.GetStationCoreCharge(stationId);
    var maxCharge = config.MaxStationCharge;
    var powerService = PowerServiceRegistry.Current;

    string line;
    if (powerService.IsPowerSystemActive)
    {
      var networkEitr = VehicleFabricationController.GetStationAvailableEitrZdo(stationId);
      line = networkEitr > 0f
        ? $"Power: Eitr Network ({networkEitr:0} Eitr) | Core Charge: {currentCharge:0}/{maxCharge:0}"
        : $"Core Charge: {currentCharge:0} / {maxCharge:0}";
    }
    else
    {
      line = $"Core Charge: {currentCharge:0} / {maxCharge:0}";
    }

    if (currentCharge < maxCharge - 0.001f)
    {
      line += $"\n[<color=yellow><b>1-8</b></color>] Use {config.ChargeItemPrefabName} to Charge";
    }

    return line;
  }

  public void OnVehicleStationDestroyed(string stationId, Vector3 worldPosition, bool isServer)
  {
    VehicleFabricationController.Server_OnStationDestroyed(stationId, worldPosition, isServer);
  }
}
