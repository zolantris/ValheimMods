using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  /// <summary>
  /// Authoritative server-side state machine for Rail Station vehicle fabrication and scrapping.
  /// Enforces valid state transitions and guarantees a vehicle can never be scrapped twice.
  /// </summary>
  public sealed class FabricationStateMachine
  {
    private readonly Dictionary<string, StationFabricationSnapshot> _stations = new(StringComparer.Ordinal);
    private readonly HashSet<int> _lockedScrapVehicleIds = new();

    public StationFabricationSnapshot GetOrCreateStation(string stationId)
    {
      if (string.IsNullOrWhiteSpace(stationId))
      {
        throw new ArgumentException("Station ID cannot be null or whitespace.", nameof(stationId));
      }

      if (!_stations.TryGetValue(stationId, out var snapshot))
      {
        snapshot = new StationFabricationSnapshot
        {
          StationId = stationId,
          State = FabricationState.Idle
        };
        _stations[stationId] = snapshot;
      }

      return snapshot;
    }

    public void SetBuildZone(
      string stationId,
      float offsetX,
      float offsetY,
      float offsetZ,
      float yawDegrees,
      float maxHorizontalDistance = 60f)
    {
      var limit = maxHorizontalDistance > 0f ? maxHorizontalDistance : 60f;
      var station = GetOrCreateStation(stationId);
      station.BuildZoneOffsetX = ClampRange(offsetX, -limit, limit);
      station.BuildZoneOffsetY = ClampRange(offsetY, -20f, 40f);
      station.BuildZoneOffsetZ = ClampRange(offsetZ, -limit, limit);
      var normalizedYaw = yawDegrees % 360f;
      if (normalizedYaw < 0f)
      {
        normalizedYaw += 360f;
      }

      station.BuildZoneYaw = normalizedYaw;
    }

    public void SetSpawnVehicleType(string stationId, SpawnVehicleTypeOverride vehicleType)
    {
      var station = GetOrCreateStation(stationId);
      if (!Enum.IsDefined(typeof(SpawnVehicleTypeOverride), vehicleType))
      {
        vehicleType = SpawnVehicleTypeOverride.Inherit;
      }

      station.SpawnVehicleType = vehicleType;
    }

    private static float ClampRange(float value, float min, float max)
    {
      if (float.IsNaN(value) || float.IsInfinity(value))
      {
        return 0f;
      }

      if (value < min) return min;
      if (value > max) return max;
      return value;
    }

    public bool TryPinBlueprint(string stationId, FabricationPlanSummary plan, out string error)
    {
      if (plan == null)
      {
        error = "Blueprint plan cannot be null.";
        return false;
      }

      var station = GetOrCreateStation(stationId);
      if (station.State == FabricationState.Fabricating || station.State == FabricationState.Scrapping)
      {
        error = "Cannot change pinned blueprint while fabrication or scrapping is in progress.";
        return false;
      }

      station.PinnedPlan = plan;
      station.State = FabricationState.Pinned;
      station.BuiltPieceCount = 0;
      station.TotalPieceCount = plan.TotalPieceCount;
      station.StatusMessage = $"Pinned {plan.VehicleName}";
      error = string.Empty;
      return true;
    }

    public bool TryUnpinBlueprint(string stationId, out string error)
    {
      var station = GetOrCreateStation(stationId);
      if (station.State == FabricationState.Fabricating || station.State == FabricationState.Scrapping)
      {
        error = "Cannot unpin while fabrication or scrapping is in progress.";
        return false;
      }

      station.PinnedPlan = null;
      station.State = FabricationState.Idle;
      station.BuiltPieceCount = 0;
      station.TotalPieceCount = 0;
      station.StatusMessage = string.Empty;
      error = string.Empty;
      return true;
    }

    public bool TryBeginFabrication(string stationId, out string error)
    {
      var station = GetOrCreateStation(stationId);
      if (station.PinnedPlan == null || station.State != FabricationState.Pinned)
      {
        error = "A blueprint must be pinned before starting fabrication.";
        return false;
      }

      station.State = FabricationState.Fabricating;
      station.BuiltPieceCount = 0;
      station.TotalPieceCount = station.PinnedPlan.TotalPieceCount;
      station.StatusMessage = $"Fabricating {station.PinnedPlan.VehicleName}...";
      error = string.Empty;
      return true;
    }

    public void UpdateFabricationProgress(string stationId, int builtCount)
    {
      var station = GetOrCreateStation(stationId);
      if (station.State != FabricationState.Fabricating)
      {
        return;
      }

      station.BuiltPieceCount = builtCount < 0 ? 0 : builtCount;
    }

    public void CompleteFabrication(string stationId)
    {
      var station = GetOrCreateStation(stationId);
      if (station.State != FabricationState.Fabricating)
      {
        return;
      }

      station.BuiltPieceCount = station.TotalPieceCount;
      station.State = station.PinnedPlan != null ? FabricationState.Pinned : FabricationState.Idle;
      station.StatusMessage = station.PinnedPlan != null
        ? $"Fabricated {station.PinnedPlan.VehicleName}"
        : "Fabrication complete";
    }

    public void AbortFabrication(string stationId, string reason)
    {
      var station = GetOrCreateStation(stationId);
      station.State = station.PinnedPlan != null ? FabricationState.Pinned : FabricationState.Idle;
      station.BuiltPieceCount = 0;
      station.StatusMessage = reason ?? "Fabrication aborted";
    }

    public bool IsVehicleScrapLocked(int vehiclePersistentId)
    {
      return vehiclePersistentId != 0 && _lockedScrapVehicleIds.Contains(vehiclePersistentId);
    }

    public bool TryBeginScrap(string stationId, int vehiclePersistentId, int totalPieces, out string error)
    {
      if (vehiclePersistentId == 0)
      {
        error = "Invalid vehicle persistent ID.";
        return false;
      }

      var station = GetOrCreateStation(stationId);
      if (station.State == FabricationState.Fabricating || station.State == FabricationState.Scrapping)
      {
        error = "Station is currently busy.";
        return false;
      }

      if (!_lockedScrapVehicleIds.Add(vehiclePersistentId))
      {
        error = "Vehicle is already being scrapped.";
        return false;
      }

      station.State = FabricationState.Scrapping;
      station.ActiveScrapVehicleId = vehiclePersistentId;
      station.ScrappedPieceCount = 0;
      station.TotalScrapPieceCount = totalPieces < 0 ? 0 : totalPieces;
      station.StatusMessage = "Scrapping vehicle...";
      error = string.Empty;
      return true;
    }

    public void UpdateScrapProgress(string stationId, int scrappedCount)
    {
      var station = GetOrCreateStation(stationId);
      if (station.State != FabricationState.Scrapping)
      {
        return;
      }

      station.ScrappedPieceCount = scrappedCount < 0 ? 0 : scrappedCount;
    }

    public void CompleteScrap(string stationId, int vehiclePersistentId, bool keepVehicleLocked = true)
    {
      var station = GetOrCreateStation(stationId);
      if (!keepVehicleLocked && vehiclePersistentId != 0)
      {
        _lockedScrapVehicleIds.Remove(vehiclePersistentId);
      }

      station.ActiveScrapVehicleId = 0;
      station.ScrappedPieceCount = station.TotalScrapPieceCount;
      station.State = station.PinnedPlan != null ? FabricationState.Pinned : FabricationState.Idle;
      station.StatusMessage = "Vehicle scrapped";
    }

    public void AbortScrap(string stationId, int vehiclePersistentId, string reason)
    {
      var station = GetOrCreateStation(stationId);
      if (vehiclePersistentId != 0)
      {
        _lockedScrapVehicleIds.Remove(vehiclePersistentId);
      }

      station.ActiveScrapVehicleId = 0;
      station.ScrappedPieceCount = 0;
      station.TotalScrapPieceCount = 0;
      station.State = station.PinnedPlan != null ? FabricationState.Pinned : FabricationState.Idle;
      station.StatusMessage = reason ?? "Scrap aborted";
    }
  }
}
