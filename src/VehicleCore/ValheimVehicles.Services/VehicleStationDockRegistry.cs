using System;
using System.Collections.Generic;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Services;

/// <summary>
/// Tracks active Vehicle Station dock occupancy and registers a docked-vehicle provider
/// with <see cref="LogisticsBridgeRegistry"/> so any vehicle docked at a station
/// automatically participates in VehicleLogistics crate transfers.
/// </summary>
public static class VehicleStationDockRegistry
{
  private static readonly object SyncRoot = new();
  private static readonly Dictionary<string, int> StationToVehicle = new(StringComparer.Ordinal);
  private static readonly Dictionary<int, string> VehicleToStation = new();
  private static bool _logisticsProviderRegistered;

  public static event Action<string, int>? OnVehicleDockedAtStation;
  public static event Action<string, int>? OnVehicleUndockedFromStation;

  public static void EnsureRegisteredWithLogisticsBridge()
  {
    lock (SyncRoot)
    {
      if (_logisticsProviderRegistered) return;
      _logisticsProviderRegistered = true;
    }

    LogisticsBridgeRegistry.RegisterDockedVehicleProvider(IsVehicleDockedAtAnyStation);
  }

  public static void RegisterStationDock(string stationId, int vehiclePersistentId)
  {
    if (string.IsNullOrWhiteSpace(stationId) || vehiclePersistentId == 0) return;

    EnsureRegisteredWithLogisticsBridge();
    var normalizedId = stationId.Trim();
    string? previousStation = null;

    lock (SyncRoot)
    {
      if (VehicleToStation.TryGetValue(vehiclePersistentId, out var existingStation) &&
          !string.Equals(existingStation, normalizedId, StringComparison.Ordinal))
      {
        previousStation = existingStation;
        if (StationToVehicle.TryGetValue(existingStation, out var existingVeh) &&
            existingVeh == vehiclePersistentId)
        {
          StationToVehicle.Remove(existingStation);
        }
      }

      StationToVehicle[normalizedId] = vehiclePersistentId;
      VehicleToStation[vehiclePersistentId] = normalizedId;
    }

    if (!string.IsNullOrEmpty(previousStation))
    {
      OnVehicleUndockedFromStation?.Invoke(previousStation!, vehiclePersistentId);
    }

    OnVehicleDockedAtStation?.Invoke(normalizedId, vehiclePersistentId);
  }

  public static bool UnregisterStationDock(int vehiclePersistentId)
  {
    if (vehiclePersistentId == 0) return false;

    string? removedStation = null;
    lock (SyncRoot)
    {
      if (!VehicleToStation.TryGetValue(vehiclePersistentId, out var stationId))
      {
        return false;
      }

      removedStation = stationId;
      VehicleToStation.Remove(vehiclePersistentId);
      if (StationToVehicle.TryGetValue(stationId, out var occupant) && occupant == vehiclePersistentId)
      {
        StationToVehicle.Remove(stationId);
      }
    }

    if (!string.IsNullOrEmpty(removedStation))
    {
      OnVehicleUndockedFromStation?.Invoke(removedStation!, vehiclePersistentId);
    }

    return true;
  }

  public static int UnregisterAllAtStation(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId)) return 0;

    var normalizedId = stationId.Trim();
    var removedVehicleId = 0;

    lock (SyncRoot)
    {
      if (StationToVehicle.TryGetValue(normalizedId, out var vehicleId))
      {
        removedVehicleId = vehicleId;
        StationToVehicle.Remove(normalizedId);
        if (VehicleToStation.TryGetValue(vehicleId, out var mapped) &&
            string.Equals(mapped, normalizedId, StringComparison.Ordinal))
        {
          VehicleToStation.Remove(vehicleId);
        }
      }
    }

    if (removedVehicleId != 0)
    {
      OnVehicleUndockedFromStation?.Invoke(normalizedId, removedVehicleId);
      return 1;
    }

    return 0;
  }

  public static bool TryGetDockedVehicleAtStation(string stationId, out int vehiclePersistentId)
  {
    vehiclePersistentId = 0;
    if (string.IsNullOrWhiteSpace(stationId)) return false;

    lock (SyncRoot)
    {
      return StationToVehicle.TryGetValue(stationId.Trim(), out vehiclePersistentId) &&
             vehiclePersistentId != 0;
    }
  }

  public static bool TryGetDockedStationForVehicle(int vehiclePersistentId, out string stationId)
  {
    stationId = string.Empty;
    if (vehiclePersistentId == 0) return false;

    lock (SyncRoot)
    {
      return VehicleToStation.TryGetValue(vehiclePersistentId, out stationId) &&
             !string.IsNullOrEmpty(stationId);
    }
  }

  public static bool IsStationOccupiedByOther(string stationId, int requestingVehiclePersistentId)
  {
    if (!TryGetDockedVehicleAtStation(stationId, out var occupantId))
    {
      return false;
    }

    return occupantId != 0 && occupantId != requestingVehiclePersistentId;
  }

  public static bool IsVehicleDockedAtAnyStation(int vehiclePersistentId)
  {
    if (vehiclePersistentId == 0) return false;

    lock (SyncRoot)
    {
      return VehicleToStation.ContainsKey(vehiclePersistentId);
    }
  }

  public static void Reset()
  {
    lock (SyncRoot)
    {
      StationToVehicle.Clear();
      VehicleToStation.Clear();
      _logisticsProviderRegistered = false;
      OnVehicleDockedAtStation = null;
      OnVehicleUndockedFromStation = null;
    }
  }
}
