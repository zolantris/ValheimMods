using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public struct StationRouteTableEntry
  {
    public string RailId;
    public string DirectionType; // "Bi-Dir", "Outbound", "Inbound"
    public string OtherStationId;
    public string OtherStationName;
    public string StatusLabel;   // "Connected" or "In Use (N)"
    public int PoleCount;
    public float ArcLength;
    public bool IsRemoteBuilt;
  }

  public struct RailIdTableEntry
  {
    public string RailId;
    public string DisplayName;
    public bool IsConnected;
    public int ActiveVehicleCount;
    public int PoleCount;
    public float NearestAnchorDistance;
    public bool IsWithinRange;
  }

  [Serializable]
  public class RailNetworkSnapshot
  {
    public List<VehicleStationData> Stations = new();
    public List<RailLineData> Lines = new();
    public List<RailCarState> Cars = new();
    public List<RailPylonTowerData> PylonTowers = new();
  }

  /// <summary>
  /// Pure C# server-authoritative orchestration core for the Rail Network.
  /// Manages dispatching, multi-hop leg transitions, dwell pauses, fuel/Eitr
  /// consumption, station Eitr charging, and snapshot import/export.
  /// </summary>
  public class RailNetworkSimulationCore
  {
    private readonly Dictionary<string, RailCarState> _cars = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RailPylonTowerData> _pylonTowers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _lastConsumedDistance = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _dwellUntilTicks = new(StringComparer.Ordinal);
    private readonly List<RailCarPassingSnapshot> _passingBuffer = new();
    private readonly RailCarMovementDriverCore _poseEvaluator = new();
    private readonly RailSplineEvaluator _departureSplineEvaluator = new();

    public RailNetworkGraph Graph { get; } = new();
    public IReadOnlyDictionary<string, RailCarState> Cars => _cars;
    public IReadOnlyDictionary<string, RailPylonTowerData> PylonTowers => _pylonTowers;
    public IRailLogisticsQueryProvider LogisticsProvider { get; set; } = new StubRailLogisticsQueryProvider(false);
    public bool IsDirty { get; set; }

    private long _lastScheduleEvalTicks;

    public void Clear()
    {
      Graph.Clear();
      _cars.Clear();
      _pylonTowers.Clear();
      _lastConsumedDistance.Clear();
      _dwellUntilTicks.Clear();
      _passingBuffer.Clear();
      IsDirty = true;
    }

    public bool RegisterOrUpdatePylonTower(RailPylonTowerData pole)
    {
      if (pole == null || string.IsNullOrWhiteSpace(pole.PoleId) || !RailSplineEvaluator.IsFinite(pole.Position))
      {
        return false;
      }

      if (_pylonTowers.TryGetValue(pole.PoleId, out var existing))
      {
        existing.Position = pole.Position;
        if (!string.IsNullOrWhiteSpace(pole.AssignedLineId))
        {
          existing.AssignedLineId = pole.AssignedLineId;
        }
      }
      else
      {
        _pylonTowers[pole.PoleId] = pole;
      }

      IsDirty = true;
      return true;
    }

    public bool AssignPylonTowerToLine(string poleId, string lineId)
    {
      return AssignPylonTowerToLine(poleId, lineId, out _);
    }

    /// <summary>
    /// Assigns a pylon tower to a Rail ID (or clears it when empty).
    /// Enforces MaxPoleSpacing against existing poles/stations on that Rail ID once
    /// at least one pole is already bound, preventing cross-map mis-binding.
    /// </summary>
    public bool AssignPylonTowerToLine(string poleId, string lineId, out string error)
    {
      error = string.Empty;
      if (string.IsNullOrEmpty(poleId) || !_pylonTowers.TryGetValue(poleId, out var pole))
      {
        error = "Pylon tower not found.";
        return false;
      }

      var normalized = string.IsNullOrWhiteSpace(lineId) ? string.Empty : lineId.Trim();
      if (string.IsNullOrEmpty(normalized))
      {
        pole.AssignedLineId = string.Empty;
        IsDirty = true;
        return true;
      }

      var maxSpacing = Graph.MaxPoleSpacing > 0f ? Graph.MaxPoleSpacing : 100f;
      if (!IsPositionWithinRailIdRange(pole.Position, normalized, poleId, maxSpacing, out var nearestDist, out var hasExistingAnchors))
      {
        error = $"Pole is {nearestDist:F0}m from the nearest point on '{GetLineDisplayName(normalized)}' (max {maxSpacing:F0}m).";
        return false;
      }

      pole.AssignedLineId = normalized;
      IsDirty = true;
      return true;
    }

    public bool IsPositionWithinRailIdRange(
      Vector3 position,
      string railId,
      string? ignorePoleId,
      float maxSpacing,
      out float nearestDistance,
      out bool hasExistingAnchors)
    {
      nearestDistance = 0f;
      hasExistingAnchors = false;
      if (string.IsNullOrEmpty(railId)) return true;

      var bestDistSq = float.PositiveInfinity;

      foreach (var p in _pylonTowers.Values)
      {
        if (!string.Equals(p.AssignedLineId, railId, StringComparison.Ordinal)) continue;
        if (!string.IsNullOrEmpty(ignorePoleId) && string.Equals(p.PoleId, ignorePoleId, StringComparison.Ordinal)) continue;
        hasExistingAnchors = true;
        var dSq = (p.Position - position).sqrMagnitude;
        if (dSq < bestDistSq) bestDistSq = dSq;
      }

      if (Graph.TryGetLine(railId, out var line) && line != null)
      {
        if (Graph.TryGetStation(line.StationAId, out var stA) && stA != null)
        {
          hasExistingAnchors = true;
          var dSq = (stA.Position - position).sqrMagnitude;
          if (dSq < bestDistSq) bestDistSq = dSq;
        }
        if (Graph.TryGetStation(line.StationBId, out var stB) && stB != null)
        {
          hasExistingAnchors = true;
          var dSq = (stB.Position - position).sqrMagnitude;
          if (dSq < bestDistSq) bestDistSq = dSq;
        }
      }

      if (!hasExistingAnchors)
      {
        nearestDistance = 0f;
        return true;
      }

      nearestDistance = Mathf.Sqrt(bestDistSq);
      return nearestDistance <= maxSpacing;
    }

    /// <summary>
    /// Builds a Rail ID table showing connection status, active vehicle usage, pole count,
    /// and proximity relative to <paramref name="referencePosition"/>.
    /// </summary>
    public List<RailIdTableEntry> BuildRailIdTable(
      Vector3 referencePosition,
      bool includeOutOfRange,
      string? ignorePoleId = null)
    {
      var maxSpacing = Graph.MaxPoleSpacing > 0f ? Graph.MaxPoleSpacing : 100f;
      var options = GetAvailableRouteOptions();
      var table = new List<RailIdTableEntry>(options.Count);

      for (var i = 0; i < options.Count; i++)
      {
        var railId = options[i].LineId;
        var isConnected = Graph.TryGetLine(railId, out _);
        var poleCount = 0;
        foreach (var p in _pylonTowers.Values)
        {
          if (string.Equals(p.AssignedLineId, railId, StringComparison.Ordinal)) poleCount++;
        }

        var activeVehicles = 0;
        foreach (var car in _cars.Values)
        {
          if (string.Equals(car.ActiveLineId, railId, StringComparison.Ordinal))
          {
            activeVehicles++;
          }
        }

        var inRange = IsPositionWithinRailIdRange(referencePosition, railId, ignorePoleId, maxSpacing, out var nearestDist, out _);
        if (!inRange && !includeOutOfRange) continue;

        table.Add(new RailIdTableEntry
        {
          RailId = railId,
          DisplayName = options[i].DisplayName,
          IsConnected = isConnected,
          ActiveVehicleCount = activeVehicles,
          PoleCount = poleCount,
          NearestAnchorDistance = nearestDist,
          IsWithinRange = inRange
        });
      }

      return table;
    }

    /// <summary>
    /// Builds the route table for a specific station showing every connected
    /// Inbound, Outbound, and Bi-Directional route touching this station (synced
    /// automatically at both endpoints from the shared server graph).
    /// </summary>
    public List<StationRouteTableEntry> BuildStationRoutesTable(string stationId)
    {
      var result = new List<StationRouteTableEntry>();
      if (string.IsNullOrEmpty(stationId) || !Graph.TryGetStation(stationId, out _))
      {
        return result;
      }

      var lines = Graph.GetLinesForStation(stationId);
      for (var i = 0; i < lines.Count; i++)
      {
        var line = lines[i];
        var otherId = line.GetOtherStationId(stationId);
        var otherName = Graph.TryGetStation(otherId, out var other) && other != null ? other.Name : otherId;

        string dirType;
        if (line.DirectionMode == RailLineDirectionMode.BiDirectional)
        {
          dirType = "Bi-Dir";
        }
        else if (string.Equals(line.StationAId, stationId, StringComparison.Ordinal))
        {
          dirType = "Outbound";
        }
        else
        {
          dirType = "Inbound";
        }

        var activeCars = 0;
        foreach (var car in _cars.Values)
        {
          if (string.Equals(car.ActiveLineId, line.LineId, StringComparison.Ordinal))
          {
            activeCars++;
          }
        }

        result.Add(new StationRouteTableEntry
        {
          RailId = line.LineId,
          DirectionType = dirType,
          OtherStationId = otherId,
          OtherStationName = otherName,
          StatusLabel = activeCars > 0 ? $"In Use ({activeCars})" : "Connected",
          PoleCount = line.PylonTowers?.Count ?? 0,
          ArcLength = line.CachedArcLength,
          IsRemoteBuilt = line.IsRemoteBuilt
        });
      }

      result.Sort((a, b) => string.Compare(a.RailId, b.RailId, StringComparison.OrdinalIgnoreCase));
      return result;
    }

    public string GetLineDisplayName(string lineId)
    {
      if (string.IsNullOrEmpty(lineId))
      {
        return "Unassigned";
      }

      if (Graph.TryGetLine(lineId, out var line) && line != null)
      {
        var nameA = Graph.TryGetStation(line.StationAId, out var a) && a != null ? a.Name : line.StationAId;
        var nameB = Graph.TryGetStation(line.StationBId, out var b) && b != null ? b.Name : line.StationBId;
        var arrow = line.DirectionMode == RailLineDirectionMode.OneWay ? "->" : "<->";
        return $"{line.LineId} ({nameA} {arrow} {nameB})";
      }

      // Custom player-created Rail ID (not yet connected to stations)
      return lineId;
    }

    /// <summary>
    /// Returns ONLY real Rail IDs (connected lines + player-created Rail IDs on poles).
    /// Stations are never listed as fake Rail IDs.
    /// </summary>
    public List<(string LineId, string DisplayName)> GetAvailableRouteOptions()
    {
      var seen = new HashSet<string>(StringComparer.Ordinal);
      var list = new List<(string LineId, string DisplayName)>();

      foreach (var line in Graph.Lines.Values)
      {
        if (seen.Add(line.LineId))
        {
          list.Add((line.LineId, GetLineDisplayName(line.LineId)));
        }
      }

      foreach (var pole in _pylonTowers.Values)
      {
        if (!string.IsNullOrEmpty(pole.AssignedLineId) && seen.Add(pole.AssignedLineId))
        {
          list.Add((pole.AssignedLineId, GetLineDisplayName(pole.AssignedLineId)));
        }
      }

      list.Sort((x, y) => string.Compare(x.DisplayName, y.DisplayName, StringComparison.OrdinalIgnoreCase));
      return list;
    }

    /// <summary>
    /// Returns all rail cars currently docked at <paramref name="stationId"/> or at any
    /// station reachable from <paramref name="stationId"/> on the connected rail graph.
    /// </summary>
    public List<RailCarState> GetConnectedCarsForStation(string stationId)
    {
      var result = new List<RailCarState>();
      if (string.IsNullOrEmpty(stationId) || !Graph.TryGetStation(stationId, out _))
      {
        return result;
      }

      var connectedNetwork = Graph.GetConnectedNetworkStations(stationId);
      connectedNetwork.Add(stationId);

      foreach (var car in _cars.Values)
      {
        if (!string.IsNullOrEmpty(car.CurrentStationId) && connectedNetwork.Contains(car.CurrentStationId))
        {
          result.Add(car);
        }
      }

      result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
      return result;
    }

    public int CountCandidatePolesBetween(string lineId, string stationAId, string stationBId, float corridorHalfWidth)
    {
      if (!Graph.TryGetStation(stationAId, out var stationA) || stationA == null ||
          !Graph.TryGetStation(stationBId, out var stationB) || stationB == null)
      {
        return 0;
      }

      var fromPos = stationA.Position;
      var toPos = stationB.Position;
      var seg = toPos - fromPos;
      var lenSq = Mathf.Max(0.01f, seg.sqrMagnitude);
      var corridorSq = corridorHalfWidth * corridorHalfWidth;
      var count = 0;

      foreach (var pole in _pylonTowers.Values)
      {
        var explicitlyAssignedHere = !string.IsNullOrEmpty(lineId) &&
                                     string.Equals(pole.AssignedLineId, lineId, StringComparison.Ordinal);
        if (!explicitlyAssignedHere && !string.IsNullOrEmpty(pole.AssignedLineId)) continue;

        var t = Vector3.Dot(pole.Position - fromPos, seg) / lenSq;
        if (t <= 0.01f || t >= 0.99f) continue;

        if (!explicitlyAssignedHere)
        {
          var closestOnSeg = fromPos + seg * t;
          if ((pole.Position - closestOnSeg).sqrMagnitude > corridorSq) continue;
        }

        count++;
      }

      return count;
    }

    public bool ConnectStationsUsingRegisteredPoles(
      string lineId,
      string stationAId,
      string stationBId,
      float corridorHalfWidth,
      out RailLineData? createdLine,
      out string error,
      RailLineDirectionMode directionMode = RailLineDirectionMode.BiDirectional)
    {
      createdLine = null;
      if (!Graph.TryGetStation(stationAId, out var stationA) || stationA == null ||
          !Graph.TryGetStation(stationBId, out var stationB) || stationB == null)
      {
        error = "Both stations must exist before connecting.";
        return false;
      }

      var fromPos = stationA.Position;
      var toPos = stationB.Position;
      var seg = toPos - fromPos;
      var lenSq = Mathf.Max(0.01f, seg.sqrMagnitude);
      var corridorSq = corridorHalfWidth * corridorHalfWidth;

      var candidatePoles = new List<RailPylonTowerData>();
      foreach (var pole in _pylonTowers.Values)
      {
        var explicitlyAssignedHere = !string.IsNullOrEmpty(lineId) &&
                                     string.Equals(pole.AssignedLineId, lineId, StringComparison.Ordinal);

        // Only use unassigned poles or poles explicitly designated for this exact Rail ID.
        if (!explicitlyAssignedHere && !string.IsNullOrEmpty(pole.AssignedLineId))
        {
          continue;
        }

        var t = Vector3.Dot(pole.Position - fromPos, seg) / lenSq;
        if (t <= 0.01f || t >= 0.99f) continue;

        if (!explicitlyAssignedHere)
        {
          var closestOnSeg = fromPos + seg * t;
          if ((pole.Position - closestOnSeg).sqrMagnitude > corridorSq) continue;
        }

        candidatePoles.Add(pole);
      }

      var orderedPoles = OrderPolesByNearestChain(fromPos, candidatePoles);
      var orderedPositions = new List<Vector3>(orderedPoles.Count);
      for (var i = 0; i < orderedPoles.Count; i++)
      {
        orderedPositions.Add(orderedPoles[i].Position);
      }

      if (!Graph.AddOrUpdateLine(lineId, stationAId, stationBId, orderedPositions, out createdLine, out error, null, false, directionMode))
      {
        return false;
      }

      // Designate every used pole to this line so nearby lines cannot steal them.
      for (var i = 0; i < orderedPoles.Count; i++)
      {
        orderedPoles[i].AssignedLineId = lineId;
      }

      IsDirty = true;
      return true;
    }

    /// <summary>
    /// Orders <paramref name="poles"/> greedily by shortest linear distance starting from
    /// <paramref name="startPosition"/>, recursively stepping to the nearest unvisited pole.
    /// </summary>
    public static List<RailPylonTowerData> OrderPolesByNearestChain(
      Vector3 startPosition,
      IReadOnlyList<RailPylonTowerData>? poles)
    {
      var ordered = new List<RailPylonTowerData>();
      if (poles == null || poles.Count == 0) return ordered;

      var remaining = new List<RailPylonTowerData>(poles.Count);
      for (var i = 0; i < poles.Count; i++)
      {
        if (poles[i] != null) remaining.Add(poles[i]);
      }

      var current = startPosition;
      while (remaining.Count > 0)
      {
        var bestIdx = 0;
        var bestDistSq = (remaining[0].Position - current).sqrMagnitude;
        for (var i = 1; i < remaining.Count; i++)
        {
          var dSq = (remaining[i].Position - current).sqrMagnitude;
          if (dSq < bestDistSq)
          {
            bestDistSq = dSq;
            bestIdx = i;
          }
        }

        var next = remaining[bestIdx];
        ordered.Add(next);
        current = next.Position;
        remaining.RemoveAt(bestIdx);
      }

      return ordered;
    }

    /// <summary>
    /// Ensures every registered pylon tower matching the given <paramref name="pylonTowerPositions"/>
    /// (within <paramref name="matchRadius"/>) has its <see cref="RailPylonTowerData.AssignedLineId"/>
    /// synchronized to <paramref name="lineId"/>.
    /// </summary>
    public List<RailPylonTowerData> SyncPoleAssignmentsForLine(
      string lineId,
      IReadOnlyList<Vector3>? pylonTowerPositions,
      float matchRadius = 2.5f)
    {
      var updated = new List<RailPylonTowerData>();
      if (string.IsNullOrWhiteSpace(lineId) || pylonTowerPositions == null || pylonTowerPositions.Count == 0)
      {
        return updated;
      }

      var radiusSq = Mathf.Max(0.01f, matchRadius * matchRadius);
      foreach (var pole in _pylonTowers.Values)
      {
        if (pole == null) continue;
        for (var i = 0; i < pylonTowerPositions.Count; i++)
        {
          if ((pole.Position - pylonTowerPositions[i]).sqrMagnitude <= radiusSq)
          {
            if (!string.Equals(pole.AssignedLineId, lineId, StringComparison.Ordinal))
            {
              pole.AssignedLineId = lineId;
              IsDirty = true;
            }
            updated.Add(pole);
            break;
          }
        }
      }

      return updated;
    }

    private void ReleasePolesForLine(string lineId)
    {
      foreach (var pole in _pylonTowers.Values)
      {
        if (string.Equals(pole.AssignedLineId, lineId, StringComparison.Ordinal))
        {
          pole.AssignedLineId = string.Empty;
        }
      }
    }

    public bool TryFindCarByZdo(long zdoUserId, uint zdoId, out RailCarState? car)
    {
      car = null;
      if (zdoUserId == 0L && zdoId == 0u) return false;

      foreach (var candidate in _cars.Values)
      {
        if (candidate != null && candidate.ZdoUserId == zdoUserId && candidate.ZdoId == zdoId)
        {
          car = candidate;
          return true;
        }
      }

      return false;
    }

    public bool RegisterOrUpdateCar(RailCarState car)
    {
      if (car == null || string.IsNullOrWhiteSpace(car.CarId)) return false;

      RailCarState? prior = null;
      if (_cars.TryGetValue(car.CarId, out var existingSameId) && existingSameId != null)
      {
        prior = existingSameId;
      }

      // Deduplicate any stale entry referencing the exact same physical ZDO under a different CarId.
      if (car.ZdoUserId != 0L || car.ZdoId != 0u)
      {
        string? duplicateCarId = null;
        foreach (var kvp in _cars)
        {
          var existing = kvp.Value;
          if (existing == null || string.Equals(kvp.Key, car.CarId, StringComparison.Ordinal)) continue;
          if (existing.ZdoUserId == car.ZdoUserId && existing.ZdoId == car.ZdoId)
          {
            duplicateCarId = kvp.Key;
            prior ??= existing;
            break;
          }
        }

        if (!string.IsNullOrEmpty(duplicateCarId))
        {
          _cars.Remove(duplicateCarId!);
          _lastConsumedDistance.Remove(duplicateCarId!);
          _dwellUntilTicks.Remove(duplicateCarId!);
        }
      }

      if (prior != null && !ReferenceEquals(prior, car))
      {
        if (string.IsNullOrEmpty(car.CurrentStationId) && !string.IsNullOrEmpty(prior.CurrentStationId))
        {
          car.CurrentStationId = prior.CurrentStationId;
        }

        if (car.ZdoUserId == 0L && car.ZdoId == 0u && (prior.ZdoUserId != 0L || prior.ZdoId != 0u))
        {
          car.ZdoUserId = prior.ZdoUserId;
          car.ZdoId = prior.ZdoId;
        }

        if (car.OnboardEitr <= 0f && prior.OnboardEitr > 0f)
        {
          car.OnboardEitr = prior.OnboardEitr;
        }

        if (car.LocalWoodFuel <= 0f && prior.LocalWoodFuel > 0f)
        {
          car.LocalWoodFuel = prior.LocalWoodFuel;
        }

        if (car.HullLocalReferenceOffset == Vector3.zero &&
            car.HullLocalFrontPoint == Vector3.zero &&
            car.HullLocalRearPoint == Vector3.zero &&
            (prior.HullLocalReferenceOffset != Vector3.zero ||
             prior.HullLocalFrontPoint != Vector3.zero ||
             prior.HullLocalRearPoint != Vector3.zero))
        {
          car.CarBoundsWidth = prior.CarBoundsWidth;
          car.CarBoundsHeight = prior.CarBoundsHeight;
          car.CarBoundsLength = prior.CarBoundsLength;
          car.CarBoundsMinY = prior.CarBoundsMinY;
          car.HullLocalReferenceOffset = prior.HullLocalReferenceOffset;
          car.HullLocalFrontPoint = prior.HullLocalFrontPoint;
          car.HullLocalRearPoint = prior.HullLocalRearPoint;
        }

        if ((car.Schedule == null || car.Schedule.Stops == null || car.Schedule.Stops.Count == 0) &&
            prior.Schedule != null && prior.Schedule.Stops != null && prior.Schedule.Stops.Count > 0)
        {
          car.Schedule = prior.Schedule.Clone();
        }

        var priorHasTripOrNonDocked =
          prior.Status != RailCarStatus.Docked ||
          !string.IsNullOrEmpty(prior.ActiveLineId) ||
          (prior.ItineraryStationIds != null && prior.ItineraryStationIds.Count > 0);
        var incomingIsBlankDocked =
          car.Status == RailCarStatus.Docked &&
          string.IsNullOrEmpty(car.ActiveLineId) &&
          (car.ItineraryStationIds == null || car.ItineraryStationIds.Count == 0);

        if (priorHasTripOrNonDocked && incomingIsBlankDocked)
        {
          car.Status = prior.Status;
          car.CurrentStationId = prior.CurrentStationId;
          car.ActiveLineId = prior.ActiveLineId;
          car.Direction = prior.Direction;
          car.DepartureTicks = prior.DepartureTicks;
          car.Speed = prior.Speed;
          car.LineLength = prior.LineLength;
          car.StopProgressDistance = prior.StopProgressDistance;
          car.ConsumedDistance = prior.ConsumedDistance;
          car.DockingStartTicks = prior.DockingStartTicks;
          car.DockingDurationSeconds = prior.DockingDurationSeconds;
          car.DockingStartPosition = prior.DockingStartPosition;
          car.DockingStartYawDegrees = prior.DockingStartYawDegrees;
          car.DockingStartPitchDegrees = prior.DockingStartPitchDegrees;
          car.ExitingStartTicks = prior.ExitingStartTicks;
          car.ExitingDurationSeconds = prior.ExitingDurationSeconds;
          car.ExitingTargetProgressDistance = prior.ExitingTargetProgressDistance;
          car.ExitingStartPosition = prior.ExitingStartPosition;
          car.ExitingStartYawDegrees = prior.ExitingStartYawDegrees;
          car.ExitingStartPitchDegrees = prior.ExitingStartPitchDegrees;
          car.HasDepartureYaw = prior.HasDepartureYaw;
          car.DepartureYawDegrees = prior.DepartureYawDegrees;
          car.TravelYawOffsetDegrees = prior.TravelYawOffsetDegrees;
          car.ItineraryStationIds = new List<string>(prior.ItineraryStationIds ?? new List<string>());
          car.CurrentLegIndex = prior.CurrentLegIndex;
          car.IsAutoDispatch = prior.IsAutoDispatch;
        }
      }

      _cars[car.CarId] = car;
      IsDirty = true;
      return true;
    }

    public bool UpdateCarBounds(
      string carId,
      float width,
      float height,
      float length,
      float minY,
      Vector3 hullReference,
      Vector3 hullFront,
      Vector3 hullRear)
    {
      if (!TryGetCar(carId, out var car) || car == null) return false;
      if (!RailCarMovementDriverCore.SanitizeHullBounds(
            width,
            height,
            length,
            minY,
            hullReference,
            hullFront,
            hullRear,
            out var safeWidth,
            out var safeHeight,
            out var safeLength,
            out var safeMinY,
            out var safeRef,
            out var safeFront,
            out var safeRear))
      {
        return false;
      }

      var changed =
        Mathf.Abs(car.CarBoundsWidth - safeWidth) > 0.05f ||
        Mathf.Abs(car.CarBoundsHeight - safeHeight) > 0.05f ||
        Mathf.Abs(car.CarBoundsLength - safeLength) > 0.05f ||
        Mathf.Abs(car.CarBoundsMinY - safeMinY) > 0.05f ||
        (car.HullLocalReferenceOffset - safeRef).sqrMagnitude > 0.0025f ||
        (car.HullLocalFrontPoint - safeFront).sqrMagnitude > 0.0025f ||
        (car.HullLocalRearPoint - safeRear).sqrMagnitude > 0.0025f;

      if (!changed) return false;

      car.CarBoundsWidth = safeWidth;
      car.CarBoundsHeight = safeHeight;
      car.CarBoundsLength = safeLength;
      car.CarBoundsMinY = safeMinY;
      car.HullLocalReferenceOffset = safeRef;
      car.HullLocalFrontPoint = safeFront;
      car.HullLocalRearPoint = safeRear;
      IsDirty = true;
      return true;
    }

    public bool RemoveCar(string carId)
    {
      if (string.IsNullOrEmpty(carId) || !_cars.Remove(carId)) return false;
      _lastConsumedDistance.Remove(carId);
      _dwellUntilTicks.Remove(carId);
      IsDirty = true;
      return true;
    }

    public bool TryGetCar(string carId, out RailCarState? car)
    {
      if (string.IsNullOrEmpty(carId))
      {
        car = null;
        return false;
      }

      return _cars.TryGetValue(carId, out car);
    }

    /// <summary>
    /// Connects a vehicle to <paramref name="stationId"/> and smoothly lerps it into the
    /// station dock pose via <see cref="RailCarStatus.EnteringDock"/> from its current pose
    /// instead of teleporting it.
    /// </summary>
    public bool DockCarToStation(
      string carId,
      string stationId,
      Vector3 currentPosition,
      Quaternion currentRotation,
      long currentTicks,
      float dockingLinearSpeed = RailCarMovementDriverCore.DefaultDockingLinearSpeed,
      float dockingYawTurnSpeed = RailCarMovementDriverCore.DefaultDockingYawTurnSpeed)
    {
      if (!TryGetCar(carId, out var car) || car == null) return false;
      if (!CanCarAccessStation(car, stationId)) return false;
      if (!Graph.TryGetStation(stationId, out _)) return false;

      car.CurrentStationId = stationId;
      car.ActiveLineId = string.Empty;
      car.StopProgressDistance = 0f;
      car.ExitingStartTicks = 0L;
      car.ExitingDurationSeconds = 0f;
      car.ExitingTargetProgressDistance = 0f;
      RailMotionTimeline.ClearTransitionState(car);
      RailMotionTimeline.ClearStoppedPose(car);
      car.HasDepartureYaw = false;
      car.TravelYawOffsetDegrees = 0f;
      car.ItineraryStationIds.Clear();
      car.CurrentLegIndex = 0;
      _dwellUntilTicks.Remove(car.CarId);
      car.ConsumedDistance = 0f;
      _lastConsumedDistance[car.CarId] = 0f;

      var hasValidPose = RailSplineEvaluator.IsFinite(currentPosition);
      var arrivalPose = new RailDriverStepOutput
      {
        HasValidPose = hasValidPose,
        Position = currentPosition,
        Rotation = currentRotation,
        YawDegrees = RailCarMovementDriverCore.ExtractYawDegrees(currentRotation)
      };

      StartEnteringDockOrComplete(
        car,
        stationId,
        currentTicks,
        dwellSeconds: 0f,
        hasArrivalPose: hasValidPose,
        arrivalPose,
        dockingLinearSpeed,
        dockingYawTurnSpeed);

      IsDirty = true;
      return true;
    }

    public bool RemoveStationAndResetAffectedCars(string stationId, long currentTicks)
    {
      if (string.IsNullOrEmpty(stationId)) return false;

      // Capture incident lines before Graph.RemoveStation deletes them.
      var removedLines = Graph.GetLinesForStation(stationId);
      var removedLineIds = new HashSet<string>(StringComparer.Ordinal);
      for (var i = 0; i < removedLines.Count; i++)
      {
        removedLineIds.Add(removedLines[i].LineId);
      }

      if (!Graph.RemoveStation(stationId)) return false;

      foreach (var removedLineId in removedLineIds)
      {
        ReleasePolesForLine(removedLineId);
      }

      foreach (var car in _cars.Values)
      {
        var onRemovedLine = !string.IsNullOrEmpty(car.ActiveLineId) && removedLineIds.Contains(car.ActiveLineId);
        var atRemovedStation = string.Equals(car.CurrentStationId, stationId, StringComparison.Ordinal);
        var headingToRemovedStation = car.ItineraryStationIds.Contains(stationId);

        if (onRemovedLine || atRemovedStation || headingToRemovedStation)
        {
          UnbindAndResetCarPath(car, currentTicks, clearCurrentStation: atRemovedStation || onRemovedLine);
        }
      }

      IsDirty = true;
      return true;
    }

    public bool RemoveLineAndResetAffectedCars(string lineId, long currentTicks)
    {
      if (string.IsNullOrEmpty(lineId)) return false;
      if (!Graph.TryGetLine(lineId, out var line) || line == null) return false;
      var stationA = line.StationAId;
      var stationB = line.StationBId;

      if (!Graph.RemoveLine(lineId)) return false;
      ReleasePolesForLine(lineId);

      foreach (var car in _cars.Values)
      {
        var onRemovedLine = string.Equals(car.ActiveLineId, lineId, StringComparison.Ordinal);
        var itineraryUsesLine = ItineraryUsesEdge(car.ItineraryStationIds, stationA, stationB);

        if (onRemovedLine || itineraryUsesLine)
        {
          UnbindAndResetCarPath(car, currentTicks, clearCurrentStation: onRemovedLine);
        }
      }

      IsDirty = true;
      return true;
    }

    /// <summary>
    /// Handles destruction of a physical pylon tower at <paramref name="polePosition"/>.
    /// Removes the matching pole from any line within <paramref name="matchRadius"/>;
    /// if a line drops below MinPylonTowersPerLine, the line is deleted and affected cars are reset.
    /// </summary>
    public bool RemovePylonTowerAtPosition(Vector3 polePosition, float matchRadius, long currentTicks)
    {
      if (matchRadius <= 0f) return false;
      var matchRadiusSq = matchRadius * matchRadius;
      var linesToDelete = new List<string>();
      var anyChanged = false;

      // Also remove matching server-registered physical poles.
      var poleIdsToRemove = new List<string>();
      foreach (var kvp in _pylonTowers)
      {
        if ((kvp.Value.Position - polePosition).sqrMagnitude <= matchRadiusSq)
        {
          poleIdsToRemove.Add(kvp.Key);
        }
      }
      for (var i = 0; i < poleIdsToRemove.Count; i++)
      {
        _pylonTowers.Remove(poleIdsToRemove[i]);
        anyChanged = true;
      }

      foreach (var line in Graph.Lines.Values)
      {
        if (line.PylonTowers == null || line.PylonTowers.Count == 0) continue;

        var removedFromLine = false;
        for (var i = line.PylonTowers.Count - 1; i >= 0; i--)
        {
          if ((line.PylonTowers[i] - polePosition).sqrMagnitude <= matchRadiusSq)
          {
            line.PylonTowers.RemoveAt(i);
            removedFromLine = true;
          }
        }

        if (!removedFromLine) continue;
        anyChanged = true;

        if (line.PylonTowers.Count < Graph.MinPylonTowersPerLine)
        {
          linesToDelete.Add(line.LineId);
        }
        else if (Graph.TryGetStation(line.StationAId, out var a) && a != null &&
                 Graph.TryGetStation(line.StationBId, out var b) && b != null)
        {
          var ctrl = RailSplineEvaluator.BuildControlPoints(a.Position, b.Position, line.PylonTowers, RailTravelDirection.Forward);
          line.CachedArcLength = RailSplineEvaluator.ComputeTotalLength(ctrl, Graph.SplineSubdivisions);
        }
      }

      for (var i = 0; i < linesToDelete.Count; i++)
      {
        RemoveLineAndResetAffectedCars(linesToDelete[i], currentTicks);
      }

      if (anyChanged)
      {
        IsDirty = true;
      }

      return anyChanged;
    }

    public bool SubscribeCarToNetwork(string carId, string railNetworkId, long currentTicks)
    {
      if (!TryGetCar(carId, out var car) || car == null) return false;
      var normalized = string.IsNullOrWhiteSpace(railNetworkId) ? "default" : railNetworkId.Trim();
      if (string.Equals(car.SubscribedNetworkId, normalized, StringComparison.Ordinal)) return true;

      car.SubscribedNetworkId = normalized;
      // Unbind from any station/path belonging to the previous network.
      if (!string.IsNullOrEmpty(car.CurrentStationId) &&
          Graph.TryGetStation(car.CurrentStationId, out var currentStation) &&
          currentStation != null &&
          !string.Equals(currentStation.RailNetworkId, normalized, StringComparison.Ordinal))
      {
        UnbindAndResetCarPath(car, currentTicks, clearCurrentStation: true);
      }
      else if (!string.IsNullOrEmpty(car.ActiveLineId))
      {
        UnbindAndResetCarPath(car, currentTicks, clearCurrentStation: true);
      }

      IsDirty = true;
      return true;
    }

    public bool CanCarAccessStation(RailCarState car, string stationId)
    {
      if (car == null || string.IsNullOrEmpty(stationId)) return false;
      if (!Graph.TryGetStation(stationId, out var station) || station == null) return false;
      var carNet = string.IsNullOrWhiteSpace(car.SubscribedNetworkId) ? "default" : car.SubscribedNetworkId;
      var stationNet = string.IsNullOrWhiteSpace(station.RailNetworkId) ? "default" : station.RailNetworkId;
      return string.Equals(carNet, stationNet, StringComparison.Ordinal);
    }

    /// <summary>
    /// Re-attaches an unlinked or stopped rail vehicle to the nearest existing route spline.
    /// The vehicle remains stopped at its current saved position until a destination is selected.
    /// </summary>
    public bool TryReconnectCarToNearbyLine(
      string carId,
      Vector3 currentPosition,
      float maxDistance,
      out RailLineData? line,
      out float progressDistance,
      out string error)
    {
      line = null;
      progressDistance = 0f;
      error = "Rail car not found.";
      if (!TryGetCar(carId, out var car) || car == null)
      {
        return false;
      }

      if (car.Status == RailCarStatus.Moving ||
          car.Status == RailCarStatus.EnteringDock ||
          car.Status == RailCarStatus.ExitingDock ||
          car.Status == RailCarStatus.Transitioning)
      {
        error = "Moving or docking rail vehicles must be stopped before reconnecting.";
        return false;
      }

      if (!Graph.TryGetNearestLine(currentPosition, maxDistance, out line, out progressDistance, out var nearestDistance))
      {
        error = $"No rail route line is within {maxDistance:F0}m of the vehicle.";
        return false;
      }

      if (line == null ||
          !Graph.TryGetStation(line.StationAId, out var stationA) ||
          stationA == null ||
          !Graph.TryGetStation(line.StationBId, out var stationB) ||
          stationB == null)
      {
        error = "The nearest rail route is missing one or both station endpoints.";
        return false;
      }

      var forwardProgress = Mathf.Clamp(progressDistance, 0f, Mathf.Max(0f, line.CachedArcLength));
      var lineLength = Mathf.Max(0f, line.CachedArcLength);
      if (lineLength <= 0.0001f)
      {
        lineLength = RailSplineEvaluator.ComputeTotalLength(
          RailSplineEvaluator.BuildControlPoints(
            stationA.GetDockWorldPosition(),
            stationB.GetDockWorldPosition(),
            line.PylonTowers,
            RailTravelDirection.Forward),
          Graph.SplineSubdivisions);
        forwardProgress = Mathf.Clamp(progressDistance, 0f, lineLength);
      }

      var stationADistanceSq = (stationA.GetDockWorldPosition() - currentPosition).sqrMagnitude;
      var stationBDistanceSq = (stationB.GetDockWorldPosition() - currentPosition).sqrMagnitude;
      if (stationADistanceSq <= stationBDistanceSq)
      {
        car.Direction = RailTravelDirection.Forward;
        car.CurrentStationId = line.StationAId;
        car.StopProgressDistance = forwardProgress;
      }
      else
      {
        car.Direction = RailTravelDirection.Reverse;
        car.CurrentStationId = line.StationBId;
        car.StopProgressDistance = Mathf.Max(0f, lineLength - forwardProgress);
      }

      var networkId = string.IsNullOrWhiteSpace(stationA.RailNetworkId)
        ? "default"
        : stationA.RailNetworkId;
      car.SubscribedNetworkId = networkId;
      car.Status = RailCarStatus.Stopped;
      car.ActiveLineId = line.LineId;
      car.LineLength = lineLength;
      car.ConsumedDistance = car.StopProgressDistance;
      car.DockingStartTicks = 0L;
      car.DockingDurationSeconds = 0f;
      car.ExitingStartTicks = 0L;
      car.ExitingDurationSeconds = 0f;
      car.ExitingTargetProgressDistance = 0f;
      RailMotionTimeline.ClearTransitionState(car);
      RailMotionTimeline.ClearStoppedPose(car);
      car.ItineraryStationIds.Clear();
      car.CurrentLegIndex = 0;
      car.HasDepartureYaw = false;
      car.TravelYawOffsetDegrees = 0f;
      _dwellUntilTicks.Remove(carId);
      _lastConsumedDistance[carId] = car.ConsumedDistance;
      IsDirty = true;
      error = string.Empty;
      return true;
    }

    private void UnbindAndResetCarPath(RailCarState car, long currentTicks, bool clearCurrentStation)
    {
      if (car.Status == RailCarStatus.Moving)
      {
        RailMotionTimeline.PauseAtCurrentTime(car, currentTicks, RailCarStatus.Stopped);
      }
      else
      {
        car.Status = RailCarStatus.Stopped;
      }

      car.ActiveLineId = string.Empty;
      car.StopProgressDistance = 0f;
      car.DockingStartTicks = 0L;
      car.DockingDurationSeconds = 0f;
      car.ExitingStartTicks = 0L;
      car.ExitingDurationSeconds = 0f;
      car.ExitingTargetProgressDistance = 0f;
      RailMotionTimeline.ClearTransitionState(car);
      RailMotionTimeline.ClearStoppedPose(car);
      car.HasDepartureYaw = false;
      car.TravelYawOffsetDegrees = 0f;
      car.ItineraryStationIds.Clear();
      car.CurrentLegIndex = 0;
      _dwellUntilTicks.Remove(car.CarId);
      car.ConsumedDistance = 0f;
      _lastConsumedDistance[car.CarId] = 0f;

      if (clearCurrentStation)
      {
        car.CurrentStationId = string.Empty;
      }
    }

    private static bool ItineraryUsesEdge(IReadOnlyList<string> stationIds, string stationA, string stationB)
    {
      if (stationIds == null || stationIds.Count < 2) return false;
      for (var i = 0; i < stationIds.Count - 1; i++)
      {
        var from = stationIds[i];
        var to = stationIds[i + 1];
        if ((string.Equals(from, stationA, StringComparison.Ordinal) && string.Equals(to, stationB, StringComparison.Ordinal)) ||
            (string.Equals(from, stationB, StringComparison.Ordinal) && string.Equals(to, stationA, StringComparison.Ordinal)))
        {
          return true;
        }
      }
      return false;
    }

    public bool DispatchCarToStation(
      string carId,
      string targetStationId,
      long currentTicks,
      bool isAutoDispatch,
      float speed,
      float dwellSeconds,
      in RailFuelConfig fuelConfig,
      out RailItinerary itinerary,
      out string error,
      Func<string, float>? getAvailableStationEnergy = null,
      Action<string, float>? consumeStationEnergy = null,
      Func<string, float>? getOnboardCarEnergy = null,
      Action<string, float>? consumeOnboardCarEnergy = null)
    {
      itinerary = RailItinerary.Invalid("Dispatch failed.");

      if (!TryGetCar(carId, out var car) || car == null)
      {
        error = $"Rail car '{carId}' not found.";
        return false;
      }

      var originStationId = car.CurrentStationId;
      if (car.Status == RailCarStatus.EnteringDock &&
          string.Equals(car.CurrentStationId, targetStationId, StringComparison.Ordinal))
      {
        error = "Rail car is already entering dock at that destination.";
        return false;
      }

      if ((car.Status == RailCarStatus.Moving ||
           car.Status == RailCarStatus.ExitingDock ||
           car.Status == RailCarStatus.Transitioning) &&
          string.Equals(RailMotionTimeline.GetDestinationStationId(car), targetStationId, StringComparison.Ordinal))
      {
        error = "Rail car is already en route to that destination.";
        return false;
      }

      if (!CanCarAccessStation(car, targetStationId))
      {
        error = "Target station belongs to a different Rail Network. Subscribe this Rail Controller to that network first.";
        return false;
      }

      // Mid-exit, mid-transition, or stopped-near-station redirect back to the departure station:
      // smoothly transition from the exact current pose into EnteringDock!
      var returnDockClearance = RailCarMovementDriverCore.ComputeDepartureClearanceDistance(
        car.CarBoundsLength,
        car.CarBoundsWidth,
        car.LineLength);
      var isNearOriginForReturnDock =
        car.Status == RailCarStatus.ExitingDock ||
        (car.Status == RailCarStatus.Stopped &&
         car.HasStoppedPose &&
         car.StopProgressDistance <= returnDockClearance + 0.01f) ||
        (car.Status == RailCarStatus.Transitioning &&
         car.TransitionTargetProgressDistance <= returnDockClearance + 0.01f);
      if (isNearOriginForReturnDock &&
          !string.IsNullOrEmpty(originStationId) &&
          string.Equals(originStationId, targetStationId, StringComparison.Ordinal))
      {
        _poseEvaluator.ResetCache();
        var hasCurrentExitPose = _poseEvaluator.TryEvaluateAuthoritativePose(
          car,
          Graph,
          _cars.Values,
          currentTicks,
          0f,
          null,
          0f,
          0f,
          0f,
          out var currentExitPose) && currentExitPose.HasValidPose;

        car.ActiveLineId = string.Empty;
        car.StopProgressDistance = 0f;
        car.ExitingStartTicks = 0L;
        car.ExitingDurationSeconds = 0f;
        car.ExitingTargetProgressDistance = 0f;
        RailMotionTimeline.ClearTransitionState(car);
        RailMotionTimeline.ClearStoppedPose(car);
        car.HasDepartureYaw = false;
        car.TravelYawOffsetDegrees = 0f;
        car.ItineraryStationIds.Clear();
        car.CurrentLegIndex = 0;
        _dwellUntilTicks.Remove(carId);
        car.ConsumedDistance = 0f;
        _lastConsumedDistance[carId] = 0f;

        StartEnteringDockOrComplete(
          car,
          originStationId,
          currentTicks,
          dwellSeconds,
          hasCurrentExitPose,
          currentExitPose,
          RailCarMovementDriverCore.DefaultDockingLinearSpeed,
          RailCarMovementDriverCore.DefaultDockingYawTurnSpeed);

        itinerary = new RailItinerary { IsValid = true, TotalDistance = 0f, TotalEstimatedSeconds = 0f };
        IsDirty = true;
        error = string.Empty;
        return true;
      }

      var isMidLine = RailMotionTimeline.IsMidLine(car, currentTicks, out _);
      if (string.IsNullOrEmpty(originStationId) && !isMidLine)
      {
        error = "Rail car must be at a known station or on a nearby rail route to start a new itinerary.";
        return false;
      }

      var firstLegStartProgress = 0f;
      if (isMidLine)
      {
        if (!TryBuildMidLineItinerary(car, targetStationId, currentTicks, speed, dwellSeconds, out itinerary, out firstLegStartProgress))
        {
          error = itinerary.FailureReason;
          return false;
        }
      }
      else
      {
        if (car.Status != RailCarStatus.Moving &&
            car.Status != RailCarStatus.ExitingDock &&
            string.Equals(originStationId, targetStationId, StringComparison.Ordinal))
        {
          error = "Rail car is already at the destination station.";
          return false;
        }

        itinerary = Graph.FindShortestTimeItinerary(originStationId, targetStationId, speed, dwellSeconds);
        if (!itinerary.IsValid)
        {
          error = itinerary.FailureReason;
          return false;
        }

        if (itinerary.Legs.Count == 0)
        {
          error = "Rail car is already at the destination station.";
          return false;
        }
      }

      // Rail cars are powered by the connected Rail Station power network (dedicated station power storage).
      // Draw the exact trip Eitr from connected stations at dispatch time (manual trips can still use local wood fuel).
      if (fuelConfig.RequireFuel)
      {
        var neededEitr = RailPowerAndFuelModel.CalculateRequiredEitr(itinerary.TotalDistance, in fuelConfig);
        var neededWood = RailPowerAndFuelModel.CalculateRequiredWood(itinerary.TotalDistance, in fuelConfig);
        var manualCoveredByWood = !isAutoDispatch && car.LocalWoodFuel + 0.0001f >= neededWood;

        if (!manualCoveredByWood && getAvailableStationEnergy != null &&
            car.OnboardEitr + 0.0001f < neededEitr)
        {
          TryDrawNetworkEitrForTrip(car, originStationId, targetStationId, neededEitr, getAvailableStationEnergy, consumeStationEnergy);
        }

        if (!manualCoveredByWood && car.OnboardEitr + 0.0001f < neededEitr && getOnboardCarEnergy != null)
        {
          TryDrawOnboardCarEitrForTrip(car, neededEitr, getOnboardCarEnergy, consumeOnboardCarEnergy);
        }
      }

      if (!RailPowerAndFuelModel.CanStartTrip(car, itinerary.TotalDistance, isAutoDispatch, in fuelConfig, out error))
      {
        return false;
      }

      var firstLeg = itinerary.Legs[0];
      var reversedMidLine = isMidLine && firstLeg.Direction != car.Direction;
      _poseEvaluator.ResetCache();
      var hasStartPose = _poseEvaluator.TryEvaluateAuthoritativePose(
        car,
        Graph,
        _cars.Values,
        currentTicks,
        0f,
        null,
        0f,
        0f,
        0f,
        out var startPose) && startPose.HasValidPose;

      car.CurrentStationId = firstLeg.FromStationId;
      car.ItineraryStationIds.Clear();
      car.ItineraryStationIds.Add(firstLeg.FromStationId);
      for (var i = 0; i < itinerary.Legs.Count; i++)
      {
        car.ItineraryStationIds.Add(itinerary.Legs[i].ToStationId);
      }

      car.CurrentLegIndex = 0;
      _dwellUntilTicks.Remove(carId);
      RailMotionTimeline.ClearTransitionState(car);
      RailMotionTimeline.ClearStoppedPose(car);

      if (isMidLine)
      {
        car.DockingStartTicks = 0L;
        car.DockingDurationSeconds = 0f;
        car.ExitingStartTicks = 0L;
        car.ExitingDurationSeconds = 0f;
        car.ExitingTargetProgressDistance = 0f;
        car.HasDepartureYaw = false;
        if (reversedMidLine)
        {
          car.TravelYawOffsetDegrees = VehicleStationData.NormalizeYawDegrees(car.TravelYawOffsetDegrees + 180f);
        }

        RailMotionTimeline.StartLegAtProgress(
          car,
          firstLeg.LineId,
          firstLeg.Direction,
          firstLeg.ArcLength,
          firstLegStartProgress,
          speed,
          currentTicks,
          isAutoDispatch);
        car.ConsumedDistance = firstLegStartProgress;
        _lastConsumedDistance[carId] = firstLegStartProgress;

        StartTransitionOrComplete(
          car,
          RailCarStatus.Moving,
          currentTicks,
          hasStartPose,
          startPose,
          firstLegStartProgress,
          RailCarMovementDriverCore.DefaultDockingLinearSpeed,
          RailCarMovementDriverCore.DefaultDockingYawTurnSpeed);
      }
      else
      {
        StartExitingDockLeg(
          car,
          firstLeg.FromStationId,
          firstLeg.LineId,
          firstLeg.Direction,
          firstLeg.ArcLength,
          speed,
          currentTicks,
          isAutoDispatch,
          hasStartPose,
          startPose,
          RailCarMovementDriverCore.DefaultDockingLinearSpeed);
        car.ConsumedDistance = 0f;
        _lastConsumedDistance[carId] = 0f;
      }

      if (!isAutoDispatch && car.Schedule != null && car.Schedule.Enabled)
      {
        car.Schedule.ManualOverridePaused = true;
        car.Schedule.LastStatusReason = "Paused by manual dispatch";
      }
      IsDirty = true;
      error = string.Empty;
      return true;
    }

    /// <summary>
    /// Computes the shortest-time itinerary starting from a car's exact current mid-line spline progress,
    /// choosing between continuing forward or reversing (if the active line is bi-directional) without
    /// teleporting the car back to the departure station.
    /// </summary>
    public bool TryBuildMidLineItinerary(
      RailCarState car,
      string targetStationId,
      long currentTicks,
      float speed,
      float dwellSeconds,
      out RailItinerary itinerary,
      out float startProgressDistance)
    {
      itinerary = RailItinerary.Invalid("No valid route from current mid-line position.");
      startProgressDistance = 0f;

      if (car == null || string.IsNullOrEmpty(targetStationId))
        return false;

      if (!RailMotionTimeline.IsMidLine(car, currentTicks, out var currentProgress))
        return false;

      if (!Graph.TryGetLine(car.ActiveLineId, out var activeLine) || activeLine == null)
        return false;

      var lineLength = car.LineLength > 0.01f ? car.LineLength : activeLine.CachedArcLength;
      var clampedProgress = Mathf.Clamp(currentProgress, 0f, lineLength);
      var effectiveSpeed = Mathf.Max(0.1f, speed);
      var clampedDwell = Mathf.Max(0f, dwellSeconds);

      var legFromId = car.Direction == RailTravelDirection.Forward ? activeLine.StationAId : activeLine.StationBId;
      var legToId = car.Direction == RailTravelDirection.Forward ? activeLine.StationBId : activeLine.StationAId;

      RailItinerary? forwardCandidate = null;
      var forwardStart = clampedProgress;
      if (TryBuildMidLineCandidate(
            activeLine,
            legFromId,
            legToId,
            car.Direction,
            lineLength,
            forwardStart,
            targetStationId,
            effectiveSpeed,
            clampedDwell,
            out var fwdItin))
      {
        forwardCandidate = fwdItin;
      }

      RailItinerary? reverseCandidate = null;
      var reverseStart = Mathf.Max(0f, lineLength - clampedProgress);
      var reverseDir = car.Direction == RailTravelDirection.Forward
        ? RailTravelDirection.Reverse
        : RailTravelDirection.Forward;
      if (activeLine.CanTraverse(legToId, legFromId) &&
          TryBuildMidLineCandidate(
            activeLine,
            legToId,
            legFromId,
            reverseDir,
            lineLength,
            reverseStart,
            targetStationId,
            effectiveSpeed,
            clampedDwell,
            out var revItin))
      {
        reverseCandidate = revItin;
      }

      if (forwardCandidate == null && reverseCandidate == null)
        return false;

      if (forwardCandidate != null &&
          (reverseCandidate == null || forwardCandidate.TotalEstimatedSeconds <= reverseCandidate.TotalEstimatedSeconds))
      {
        itinerary = forwardCandidate;
        startProgressDistance = forwardStart;
        return true;
      }

      itinerary = reverseCandidate!;
      startProgressDistance = reverseStart;
      return true;
    }

    private bool TryBuildMidLineCandidate(
      RailLineData activeLine,
      string legFromId,
      string legToId,
      RailTravelDirection legDirection,
      float lineLength,
      float startProgress,
      string targetStationId,
      float effectiveSpeed,
      float clampedDwell,
      out RailItinerary candidate)
    {
      candidate = RailItinerary.Invalid("No route.");
      var remainingFirstLeg = Mathf.Max(0f, lineLength - startProgress);
      var firstLegSeconds = remainingFirstLeg / effectiveSpeed;

      var firstLeg = new RailRouteLeg
      {
        LineId = activeLine.LineId,
        FromStationId = legFromId,
        ToStationId = legToId,
        Direction = legDirection,
        ArcLength = lineLength,
        EstimatedSeconds = firstLegSeconds
      };

      if (string.Equals(legToId, targetStationId, StringComparison.Ordinal))
      {
        candidate = new RailItinerary
        {
          IsValid = true,
          TotalDistance = remainingFirstLeg,
          TotalEstimatedSeconds = firstLegSeconds
        };
        candidate.Legs.Add(firstLeg);
        return true;
      }

      var rest = Graph.FindShortestTimeItinerary(legToId, targetStationId, effectiveSpeed, clampedDwell);
      if (!rest.IsValid || rest.Legs.Count == 0)
        return false;

      candidate = new RailItinerary
      {
        IsValid = true,
        TotalDistance = remainingFirstLeg + rest.TotalDistance,
        TotalEstimatedSeconds = firstLegSeconds + clampedDwell + rest.TotalEstimatedSeconds
      };
      candidate.Legs.Add(firstLeg);
      for (var i = 0; i < rest.Legs.Count; i++)
      {
        candidate.Legs.Add(rest.Legs[i]);
      }

      return true;
    }

    private static void TryDrawOnboardCarEitrForTrip(
      RailCarState car,
      float neededEitr,
      Func<string, float> getOnboardCarEnergy,
      Action<string, float>? consumeOnboardCarEnergy)
    {
      var shortfall = neededEitr - car.OnboardEitr;
      if (shortfall <= 0f) return;

      var available = Mathf.Max(0f, getOnboardCarEnergy(car.CarId));
      if (available <= 0f) return;

      var draw = Mathf.Min(available, shortfall);
      consumeOnboardCarEnergy?.Invoke(car.CarId, draw);
      car.OnboardEitr += draw;
      car.OnboardStorageEitr = Mathf.Max(0f, car.OnboardStorageEitr - draw);
    }

    private void TryDrawNetworkEitrForTrip(
      RailCarState car,
      string originStationId,
      string targetStationId,
      float neededEitr,
      Func<string, float> getAvailableStationEnergy,
      Action<string, float>? consumeStationEnergy)
    {
      var shortfall = neededEitr - car.OnboardEitr;
      if (shortfall <= 0f) return;

      // Collect all unique PowerNetworkIds attached to any station in the connected rail network
      // (undirected: Eitr flows across both One-Way and Bi-Directional lines).
      var powerNetworkIds = Graph.GetConnectedPowerNetworkIds(originStationId);
      if (!string.IsNullOrEmpty(targetStationId) && !string.Equals(targetStationId, originStationId, StringComparison.Ordinal))
      {
        var seenNets = new HashSet<string>(powerNetworkIds, StringComparer.Ordinal);
        var targetNets = Graph.GetConnectedPowerNetworkIds(targetStationId);
        for (var i = 0; i < targetNets.Count; i++)
        {
          if (seenNets.Add(targetNets[i]))
          {
            powerNetworkIds.Add(targetNets[i]);
          }
        }
      }

      var totalAvailable = 0f;
      for (var i = 0; i < powerNetworkIds.Count; i++)
      {
        totalAvailable += Mathf.Max(0f, getAvailableStationEnergy(powerNetworkIds[i]));
      }

      if (totalAvailable + 0.0001f < shortfall) return;

      var remaining = shortfall;
      for (var i = 0; i < powerNetworkIds.Count && remaining > 0.0001f; i++)
      {
        var netId = powerNetworkIds[i];
        var avail = Mathf.Max(0f, getAvailableStationEnergy(netId));
        if (avail <= 0f) continue;
        var draw = Mathf.Min(avail, remaining);
        consumeStationEnergy?.Invoke(netId, draw);
        car.OnboardEitr += draw;
        remaining -= draw;
      }
    }

    public bool StopCar(string carId, long currentTicks)
    {
      if (!TryGetCar(carId, out var car) || car == null) return false;
      if (car.Status != RailCarStatus.Moving &&
          car.Status != RailCarStatus.ExitingDock &&
          car.Status != RailCarStatus.EnteringDock &&
          car.Status != RailCarStatus.Transitioning)
      {
        return false;
      }

      _poseEvaluator.ResetCache();
      var hasStoppedPose = _poseEvaluator.TryEvaluateAuthoritativePose(
        car,
        Graph,
        _cars.Values,
        currentTicks,
        0f,
        null,
        0f,
        0f,
        0f,
        out var stoppedPose) && stoppedPose.HasValidPose;

      RailMotionTimeline.PauseAtCurrentTime(car, currentTicks, RailCarStatus.Stopped);
      car.DockingStartTicks = 0L;
      car.DockingDurationSeconds = 0f;
      car.DockingTurnFraction = 0f;
      car.ExitingStartTicks = 0L;
      car.ExitingDurationSeconds = 0f;
      car.ExitingTargetProgressDistance = 0f;
      RailMotionTimeline.ClearTransitionState(car);
      if (hasStoppedPose)
      {
        car.HasStoppedPose = true;
        car.StoppedPosition = stoppedPose.Position;
        car.StoppedYawDegrees = stoppedPose.YawDegrees;
        car.StoppedPitchDegrees = RailCarMovementDriverCore.ExtractPitchDegrees(stoppedPose.Rotation);
      }
      else
      {
        RailMotionTimeline.ClearStoppedPose(car);
      }
      if (car.Schedule != null && car.Schedule.Enabled)
      {
        car.Schedule.ManualOverridePaused = true;
        car.Schedule.LastStatusReason = "Paused by manual stop";
      }
      IsDirty = true;
      return true;
    }

    public bool UpdateCarSchedule(string carId, RailPlatformSchedule? schedule, long currentTicks = 0)
    {
      if (!TryGetCar(carId, out var car) || car == null) return false;

      var next = schedule != null ? schedule.Clone() : new RailPlatformSchedule();
      next.Normalize();
      if (car.Status == RailCarStatus.Docked && next.DockedSinceTicks <= 0 && currentTicks > 0)
      {
        next.DockedSinceTicks = currentTicks;
        next.RestoredDockedElapsedSeconds = 0f;
      }

      car.Schedule = next;
      IsDirty = true;
      return true;
    }

    public bool SetCarScheduleEnabled(string carId, bool enabled, long currentTicks = 0)
    {
      if (!TryGetCar(carId, out var car) || car == null) return false;

      car.Schedule ??= new RailPlatformSchedule();
      car.Schedule.Enabled = enabled;
      if (enabled)
      {
        car.Schedule.ManualOverridePaused = false;
        car.Schedule.LastStatusReason = "Schedule active";
        if (car.Status == RailCarStatus.Docked && currentTicks > 0)
        {
          car.Schedule.DockedSinceTicks = currentTicks;
          car.Schedule.RestoredDockedElapsedSeconds = 0f;
        }
      }
      else
      {
        car.Schedule.LastStatusReason = "Schedule disabled";
      }

      IsDirty = true;
      return true;
    }

    public bool ResumeCar(
      string carId,
      long currentTicks,
      in RailFuelConfig fuelConfig,
      out string error,
      Func<string, float>? getOnboardCarEnergy = null,
      Action<string, float>? consumeOnboardCarEnergy = null,
      Func<string, float>? getAvailableStationEnergy = null,
      Action<string, float>? consumeStationEnergy = null)
    {
      if (!TryGetCar(carId, out var car) || car == null)
      {
        error = $"Rail car '{carId}' not found.";
        return false;
      }

      if (car.Status != RailCarStatus.Stopped &&
          car.Status != RailCarStatus.OutOfFuel &&
          car.Status != RailCarStatus.WaitingForPower)
      {
        error = "Rail car is not stopped.";
        return false;
      }

      var remainingDist = Mathf.Max(0f, car.LineLength - car.StopProgressDistance);
      if (fuelConfig.RequireFuel)
      {
        var neededEitr = RailPowerAndFuelModel.CalculateRequiredEitr(remainingDist, in fuelConfig);
        var neededWood = RailPowerAndFuelModel.CalculateRequiredWood(remainingDist, in fuelConfig);
        var manualCoveredByWood = !car.IsAutoDispatch && car.LocalWoodFuel + 0.0001f >= neededWood;

        if (!manualCoveredByWood && getAvailableStationEnergy != null &&
            car.OnboardEitr + 0.0001f < neededEitr)
        {
          var stationA = car.CurrentStationId;
          var stationB = string.Empty;
          if (!string.IsNullOrEmpty(car.ActiveLineId) && Graph.TryGetLine(car.ActiveLineId, out var activeLine) && activeLine != null)
          {
            stationA = string.IsNullOrEmpty(stationA) ? activeLine.StationAId : stationA;
            stationB = string.Equals(stationA, activeLine.StationAId, StringComparison.Ordinal)
              ? activeLine.StationBId
              : activeLine.StationAId;
          }

          if (!string.IsNullOrEmpty(stationA))
          {
            TryDrawNetworkEitrForTrip(car, stationA, stationB, neededEitr, getAvailableStationEnergy, consumeStationEnergy);
          }
        }

        if (!manualCoveredByWood && car.OnboardEitr + 0.0001f < neededEitr && getOnboardCarEnergy != null)
        {
          TryDrawOnboardCarEitrForTrip(car, neededEitr, getOnboardCarEnergy, consumeOnboardCarEnergy);
        }
      }

      if (!RailPowerAndFuelModel.CanStartTrip(car, remainingDist, car.IsAutoDispatch, in fuelConfig, out error))
      {
        return false;
      }

      _poseEvaluator.ResetCache();
      var hasStartPose = _poseEvaluator.TryEvaluateAuthoritativePose(
        car,
        Graph,
        _cars.Values,
        currentTicks,
        0f,
        null,
        0f,
        0f,
        0f,
        out var startPose) && startPose.HasValidPose;

      RailMotionTimeline.ClearStoppedPose(car);
      RailMotionTimeline.ClearTransitionState(car);
      RailMotionTimeline.ResumeAtCurrentTime(car, currentTicks);
      StartTransitionOrComplete(
        car,
        RailCarStatus.Moving,
        currentTicks,
        hasStartPose,
        startPose,
        car.StopProgressDistance,
        RailCarMovementDriverCore.DefaultDockingLinearSpeed,
        RailCarMovementDriverCore.DefaultDockingYawTurnSpeed);
      IsDirty = true;
      error = string.Empty;
      return true;
    }

    /// <summary>
    /// Continues a docked rail car to the next connected station (or resumes if stopped mid-line).
    /// </summary>
    public bool ContinueToNextStation(
      string carId,
      long currentTicks,
      float speed,
      float dwellSeconds,
      in RailFuelConfig fuelConfig,
      out string error,
      Func<string, float>? getAvailableStationEnergy = null,
      Action<string, float>? consumeStationEnergy = null,
      Func<string, float>? getOnboardCarEnergy = null,
      Action<string, float>? consumeOnboardCarEnergy = null)
    {
      if (!TryGetCar(carId, out var car) || car == null)
      {
        error = $"Rail car '{carId}' not found.";
        return false;
      }

      if (car.Status == RailCarStatus.Stopped || car.Status == RailCarStatus.OutOfFuel)
      {
        return ResumeCar(carId, currentTicks, in fuelConfig, out error, getOnboardCarEnergy, consumeOnboardCarEnergy);
      }

      if (car.Status == RailCarStatus.Moving ||
          car.Status == RailCarStatus.ExitingDock ||
          car.Status == RailCarStatus.Transitioning)
      {
        error = "Rail car is already moving.";
        return false;
      }

      var connectedLines = Graph.GetLinesForStation(car.CurrentStationId);
      if (connectedLines.Count == 0)
      {
        error = "Current station has no connected rail lines.";
        return false;
      }

      var nextStationId = connectedLines[0].GetOtherStationId(car.CurrentStationId);
      return DispatchCarToStation(
        carId,
        nextStationId,
        currentTicks,
        isAutoDispatch: false,
        speed,
        dwellSeconds,
        in fuelConfig,
        out _,
        out error,
        getAvailableStationEnergy,
        consumeStationEnergy,
        getOnboardCarEnergy,
        consumeOnboardCarEnergy);
    }

    /// <summary>
    /// Advances all server-authoritative rail cars: fuel burn, multi-hop leg transitions,
    /// station dwell pauses, and docked Eitr capacitor charging.
    /// Returns true if any state changed that should be synced to clients.
    /// </summary>
    public bool ServerStep(
      long currentTicks,
      float deltaSeconds,
      float defaultSpeed,
      float dwellSeconds,
      in RailFuelConfig fuelConfig,
      Func<string, float>? getAvailableStationEnergy = null,
      Action<string, float>? consumeStationEnergy = null,
      RailScheduleConfig? scheduleConfig = null,
      float dayFraction = 0.5f,
      Func<string, float>? getOnboardCarEnergy = null,
      Action<string, float>? consumeOnboardCarEnergy = null,
      float dockingLinearSpeed = RailCarMovementDriverCore.DefaultDockingLinearSpeed,
      float dockingYawTurnSpeed = RailCarMovementDriverCore.DefaultDockingYawTurnSpeed)
    {
      var stateChanged = false;

      foreach (var car in _cars.Values)
      {
        if (car.Status == RailCarStatus.Transitioning)
        {
          RailMotionTimeline.ComputeTransitionNormalizedProgress(car, currentTicks, out var isTransitionComplete);
          if (isTransitionComplete)
          {
            stateChanged |= CompleteTransition(car, currentTicks);
          }
        }

        if (car.Status == RailCarStatus.ExitingDock)
        {
          RailMotionTimeline.ComputeExitingNormalizedProgress(car, currentTicks, out var isExitComplete);
          if (isExitComplete)
          {
            stateChanged |= CompleteExitingDock(car, currentTicks);
          }
        }

        if (car.Status == RailCarStatus.Moving)
        {
          var progress = RailMotionTimeline.ComputeProgressDistance(car, currentTicks, out var hasArrived);
          var prevConsumed = Mathf.Max(
            car.ConsumedDistance,
            _lastConsumedDistance.TryGetValue(car.CarId, out var prev) ? prev : 0f);
          var deltaDist = Mathf.Max(0f, progress - prevConsumed);

          if (deltaDist > 0f)
          {
            var hasFuel = RailPowerAndFuelModel.ConsumeForDistance(car, deltaDist, car.IsAutoDispatch, in fuelConfig);
            car.ConsumedDistance = progress;
            _lastConsumedDistance[car.CarId] = progress;
            if (!hasFuel)
            {
              RailMotionTimeline.PauseAtCurrentTime(car, currentTicks, RailCarStatus.OutOfFuel);
              stateChanged = true;
              continue;
            }
          }

          var arrivalClearance = RailCarMovementDriverCore.ComputeDepartureClearanceDistance(
            car.CarBoundsLength,
            car.CarBoundsWidth,
            car.LineLength);
          var arrivalTriggerProgress = Mathf.Max(0f, car.LineLength - arrivalClearance);
          if (hasArrived || (arrivalClearance > 0.01f && progress >= arrivalTriggerProgress))
          {
            stateChanged |= HandleLegArrival(car, currentTicks, dwellSeconds, dockingLinearSpeed, dockingYawTurnSpeed);
          }
        }
        else if (car.Status == RailCarStatus.EnteringDock)
        {
          RailMotionTimeline.ComputeDockingNormalizedProgress(car, currentTicks, out var isDockingComplete);
          if (isDockingComplete)
          {
            stateChanged |= CompleteDocking(car, currentTicks, dwellSeconds);
          }
        }
        else if (car.Status == RailCarStatus.Docked)
        {
          // Check if waiting in dwell between multi-hop legs
          if (_dwellUntilTicks.TryGetValue(car.CarId, out var resumeTicks))
          {
            if (currentTicks >= resumeTicks)
            {
              _dwellUntilTicks.Remove(car.CarId);
              stateChanged |= TryStartNextItineraryLeg(car, currentTicks, defaultSpeed, in fuelConfig, dockingLinearSpeed);
            }
          }
        }
      }

      if (scheduleConfig.HasValue)
      {
        var schedCfg = scheduleConfig.Value;
        schedCfg.Sanitize();
        if (schedCfg.EnableRailScheduling)
        {
          var intervalTicks = TimeSpan.FromSeconds(schedCfg.ScheduleEvaluationIntervalSeconds).Ticks;
          if (_lastScheduleEvalTicks <= 0 || currentTicks - _lastScheduleEvalTicks >= intervalTicks)
          {
            _lastScheduleEvalTicks = currentTicks;
            stateChanged |= EvaluateSchedules(
              currentTicks,
              defaultSpeed,
              dwellSeconds,
              in fuelConfig,
              in schedCfg,
              dayFraction,
              getAvailableStationEnergy,
              consumeStationEnergy,
              getOnboardCarEnergy,
              consumeOnboardCarEnergy);
          }
        }
      }

      if (stateChanged)
      {
        IsDirty = true;
      }

      return stateChanged;
    }

    private bool EvaluateSchedules(
      long currentTicks,
      float defaultSpeed,
      float dwellSeconds,
      in RailFuelConfig fuelConfig,
      in RailScheduleConfig scheduleConfig,
      float dayFraction,
      Func<string, float>? getAvailableStationEnergy,
      Action<string, float>? consumeStationEnergy,
      Func<string, float>? getOnboardCarEnergy,
      Action<string, float>? consumeOnboardCarEnergy)
    {
      var anyChanged = false;
      foreach (var car in _cars.Values)
      {
        if (car.Schedule == null || !car.Schedule.Enabled) continue;

        if ((car.Status == RailCarStatus.Stopped ||
             car.Status == RailCarStatus.OutOfFuel ||
             car.Status == RailCarStatus.WaitingForPower) &&
            !car.Schedule.ManualOverridePaused)
        {
          if (!string.IsNullOrEmpty(car.ActiveLineId) && Graph.TryGetLine(car.ActiveLineId, out _))
          {
            var prevResumeReason = car.Schedule.LastStatusReason;
            if (ResumeCar(
                  car.CarId,
                  currentTicks,
                  in fuelConfig,
                  out var resumeError,
                  getOnboardCarEnergy,
                  consumeOnboardCarEnergy,
                  getAvailableStationEnergy,
                  consumeStationEnergy))
            {
              car.Schedule.LastStatusReason = "Resumed mid-route";
              anyChanged = true;
            }
            else if (!string.IsNullOrEmpty(resumeError) &&
                     !string.Equals(prevResumeReason, resumeError, StringComparison.Ordinal))
            {
              car.Schedule.LastStatusReason = resumeError;
              anyChanged = true;
            }
            continue;
          }

          if (car.Status == RailCarStatus.WaitingForPower &&
              car.ItineraryStationIds.Count > car.CurrentLegIndex + 1)
          {
            var fromId = car.ItineraryStationIds[car.CurrentLegIndex];
            var toId = car.ItineraryStationIds[car.CurrentLegIndex + 1];
            if (fuelConfig.RequireFuel && Graph.TryGetLineBetween(fromId, toId, out var nextLine) && nextLine != null)
            {
              var neededEitr = RailPowerAndFuelModel.CalculateRequiredEitr(nextLine.CachedArcLength, in fuelConfig);
              if (getAvailableStationEnergy != null && car.OnboardEitr + 0.0001f < neededEitr)
              {
                TryDrawNetworkEitrForTrip(car, fromId, toId, neededEitr, getAvailableStationEnergy, consumeStationEnergy);
              }
              if (getOnboardCarEnergy != null && car.OnboardEitr + 0.0001f < neededEitr)
              {
                TryDrawOnboardCarEitrForTrip(car, neededEitr, getOnboardCarEnergy, consumeOnboardCarEnergy);
              }
            }

            if (TryStartNextItineraryLeg(car, currentTicks, defaultSpeed, in fuelConfig, RailCarMovementDriverCore.DefaultDockingLinearSpeed) &&
                car.Status != RailCarStatus.WaitingForPower)
            {
              car.Schedule.LastStatusReason = "Resumed itinerary leg";
              anyChanged = true;
            }
            continue;
          }
        }

        if (car.Status != RailCarStatus.Docked) continue;
        if (_dwellUntilTicks.ContainsKey(car.CarId)) continue;

        var prevReason = car.Schedule.LastStatusReason;
        var result = RailScheduleEvaluator.EvaluateCar(
          car,
          currentTicks,
          dayFraction,
          in scheduleConfig,
          LogisticsProvider);

        car.Schedule.LastStatusReason = result.StatusReason;

        if (!result.ShouldDispatch || string.IsNullOrEmpty(result.TargetStationId))
        {
          if (!string.Equals(prevReason, car.Schedule.LastStatusReason, StringComparison.Ordinal))
          {
            anyChanged = true;
          }
          continue;
        }

        if (DispatchCarToStation(
              car.CarId,
              result.TargetStationId,
              currentTicks,
              isAutoDispatch: true,
              defaultSpeed,
              dwellSeconds,
              in fuelConfig,
              out _,
              out var dispatchError,
              getAvailableStationEnergy,
              consumeStationEnergy,
              getOnboardCarEnergy,
              consumeOnboardCarEnergy))
        {
          car.Schedule.ActiveStopIndex = result.NextStopIndex;
          car.Schedule.LastDispatchTicks = currentTicks;
          car.Schedule.RestoredDispatchCooldownElapsedSeconds = 0f;
          car.Schedule.LastStatusReason = result.StatusReason;
          anyChanged = true;
        }
        else
        {
          car.Schedule.LastDispatchTicks = currentTicks;
          car.Schedule.RestoredDispatchCooldownElapsedSeconds = 0f;
          car.Schedule.LastStatusReason = $"Dispatch failed: {dispatchError}";
          anyChanged = true;
        }
      }

      return anyChanged;
    }

    public IReadOnlyList<RailCarPassingSnapshot> BuildActivePassingSnapshots(long currentTicks)
    {
      _passingBuffer.Clear();
      foreach (var car in _cars.Values)
      {
        if (car.Status != RailCarStatus.Moving &&
            car.Status != RailCarStatus.Stopped &&
            car.Status != RailCarStatus.ExitingDock)
        {
          continue;
        }
        if (string.IsNullOrEmpty(car.ActiveLineId)) continue;

        var progress = RailMotionTimeline.ComputeProgressDistance(car, currentTicks, out _);
        _passingBuffer.Add(new RailCarPassingSnapshot
        {
          CarId = car.CarId,
          LineId = car.ActiveLineId,
          Direction = car.Direction,
          ProgressDistance = progress,
          LineLength = car.LineLength,
          CarBoundsHeight = car.CarBoundsHeight,
          IsActiveOnLine = true
        });
      }

      return _passingBuffer;
    }

    public RailNetworkSnapshot ExportSnapshot()
    {
      var snapshot = new RailNetworkSnapshot();
      foreach (var station in Graph.Stations.Values)
      {
        snapshot.Stations.Add(station);
      }

      foreach (var line in Graph.Lines.Values)
      {
        snapshot.Lines.Add(line);
      }

      foreach (var car in _cars.Values)
      {
        snapshot.Cars.Add(car);
      }

      foreach (var pole in _pylonTowers.Values)
      {
        snapshot.PylonTowers.Add(pole);
      }

      return snapshot;
    }

    public void ImportSnapshot(RailNetworkSnapshot? snapshot)
    {
      ImportSnapshot(snapshot, out _);
    }

    /// <summary>
    /// Imports a server snapshot and reports whether static network topology
    /// (stations, lines, or pylon towers) actually changed. Telemetry-only updates
    /// (such as moving-car fuel drain every 2 seconds) skip clearing and rebuilding
    /// every spline in <see cref="Graph"/> to avoid per-broadcast CPU hitches.
    /// </summary>
    public bool ImportSnapshot(RailNetworkSnapshot? snapshot, out bool topologyChanged)
    {
      topologyChanged = false;
      if (snapshot == null) return false;

      topologyChanged = HasTopologyChanged(snapshot);

      if (topologyChanged)
      {
        Graph.Clear();
        _pylonTowers.Clear();

        if (snapshot.Stations != null)
        {
          for (var i = 0; i < snapshot.Stations.Count; i++)
          {
            Graph.AddOrUpdateStation(snapshot.Stations[i], out _);
          }
        }

        if (snapshot.Lines != null)
        {
          for (var i = 0; i < snapshot.Lines.Count; i++)
          {
            var line = snapshot.Lines[i];
            Graph.AddOrUpdateLine(line.LineId, line.StationAId, line.StationBId, line.PylonTowers, out _, out _, line.ColorHex, line.IsRemoteBuilt, line.DirectionMode);
          }
        }

        if (snapshot.PylonTowers != null)
        {
          for (var i = 0; i < snapshot.PylonTowers.Count; i++)
          {
            var pole = snapshot.PylonTowers[i];
            if (pole != null && !string.IsNullOrWhiteSpace(pole.PoleId))
            {
              _pylonTowers[pole.PoleId] = pole;
            }
          }
        }
      }

      _cars.Clear();
      _lastConsumedDistance.Clear();
      _dwellUntilTicks.Clear();

      if (snapshot.Cars != null)
      {
        for (var i = 0; i < snapshot.Cars.Count; i++)
        {
          var car = snapshot.Cars[i];
          if (car != null && !string.IsNullOrWhiteSpace(car.CarId))
          {
            _cars[car.CarId] = car;
            _lastConsumedDistance[car.CarId] = Mathf.Max(car.ConsumedDistance, car.StopProgressDistance);
            if (car.Status == RailCarStatus.Docked &&
                car.ItineraryStationIds != null &&
                car.ItineraryStationIds.Count > car.CurrentLegIndex + 1)
            {
              _dwellUntilTicks[car.CarId] = 0L;
            }
          }
        }
      }

      IsDirty = false;
      return true;
    }

    private bool HasTopologyChanged(RailNetworkSnapshot snapshot)
    {
      var nextStations = snapshot.Stations;
      var nextStationCount = nextStations?.Count ?? 0;
      if (nextStationCount != Graph.Stations.Count) return true;
      for (var i = 0; i < nextStationCount; i++)
      {
        var st = nextStations![i];
        if (st == null || !Graph.TryGetStation(st.StationId, out var existing) || existing == null)
          return true;
        if (!string.Equals(existing.Name, st.Name, StringComparison.Ordinal) ||
            !string.Equals(existing.PowerNetworkId, st.PowerNetworkId, StringComparison.Ordinal) ||
            !string.Equals(existing.RailNetworkId, st.RailNetworkId, StringComparison.Ordinal) ||
            (existing.Position - st.Position).sqrMagnitude > 0.0001f ||
            (existing.DockOffset - st.DockOffset).sqrMagnitude > 0.0001f ||
            Mathf.Abs(existing.DockYawDegrees - st.DockYawDegrees) > 0.01f ||
            Mathf.Abs(existing.DockYawOffsetDegrees - st.DockYawOffsetDegrees) > 0.01f)
        {
          return true;
        }
      }

      var nextLines = snapshot.Lines;
      var nextLineCount = nextLines?.Count ?? 0;
      if (nextLineCount != Graph.Lines.Count) return true;
      for (var i = 0; i < nextLineCount; i++)
      {
        var line = nextLines![i];
        if (line == null || !Graph.TryGetLine(line.LineId, out var existing) || existing == null)
          return true;
        if (!string.Equals(existing.StationAId, line.StationAId, StringComparison.Ordinal) ||
            !string.Equals(existing.StationBId, line.StationBId, StringComparison.Ordinal) ||
            !string.Equals(existing.ColorHex, line.ColorHex, StringComparison.Ordinal) ||
            existing.IsRemoteBuilt != line.IsRemoteBuilt ||
            existing.DirectionMode != line.DirectionMode)
        {
          return true;
        }

        var existingPoles = existing.PylonTowers;
        var nextLinePoles = line.PylonTowers;
        var poleCount = nextLinePoles?.Count ?? 0;
        if ((existingPoles?.Count ?? 0) != poleCount) return true;
        for (var p = 0; p < poleCount; p++)
        {
          if ((existingPoles![p] - nextLinePoles![p]).sqrMagnitude > 0.0001f) return true;
        }
      }

      var nextPoles = snapshot.PylonTowers;
      var nextPoleCount = nextPoles?.Count ?? 0;
      if (nextPoleCount != _pylonTowers.Count) return true;
      for (var i = 0; i < nextPoleCount; i++)
      {
        var pole = nextPoles![i];
        if (pole == null || string.IsNullOrWhiteSpace(pole.PoleId) ||
            !_pylonTowers.TryGetValue(pole.PoleId, out var existing) || existing == null)
          return true;
        if (!string.Equals(existing.AssignedLineId, pole.AssignedLineId, StringComparison.Ordinal) ||
            (existing.Position - pole.Position).sqrMagnitude > 0.0001f)
        {
          return true;
        }
      }

      return false;
    }

    private void StartExitingDockLeg(
      RailCarState car,
      string fromStationId,
      string lineId,
      RailTravelDirection direction,
      float lineLength,
      float speed,
      long currentTicks,
      bool isAutoDispatch,
      bool hasStartPose,
      in RailDriverStepOutput startPose,
      float exitingLinearSpeed)
    {
      car.DockingStartTicks = 0L;
      car.DockingDurationSeconds = 0f;
      car.DockingTurnFraction = 0f;

      var clampedLength = Mathf.Max(0f, lineLength);
      car.ActiveLineId = lineId ?? string.Empty;
      car.Direction = direction;
      car.LineLength = clampedLength;
      car.Speed = Mathf.Max(0.1f, speed);
      car.StopProgressDistance = 0f;
      car.DepartureTicks = currentTicks;
      car.IsAutoDispatch = isAutoDispatch;

      if (Graph.TryGetStation(fromStationId, out var originStation) && originStation != null &&
          Graph.TryGetLine(lineId, out var line) && line != null &&
          Graph.TryGetStation(line.StationAId, out var stationA) && stationA != null &&
          Graph.TryGetStation(line.StationBId, out var stationB) && stationB != null)
      {
        var controlPoints = RailSplineEvaluator.BuildControlPoints(
          stationA.GetDockWorldPosition(car.StationDockOffset),
          stationB.GetDockWorldPosition(car.StationDockOffset),
          line.PylonTowers,
          direction);
        if (controlPoints.Count > 2)
        {
          for (var i = 1; i < controlPoints.Count - 1; i++)
          {
            var pt = controlPoints[i];
            pt.y += RailCarMovementDriverCore.DefaultPylonClearanceHeight;
            controlPoints[i] = pt;
          }
        }

        _departureSplineEvaluator.Build(controlPoints, Graph.SplineSubdivisions);
        var startYaw = hasStartPose ? startPose.YawDegrees : originStation.GetEffectiveDockYawDegrees();
        var startPitch = hasStartPose ? RailCarMovementDriverCore.ExtractPitchDegrees(startPose.Rotation) : 0f;
        var startPos = hasStartPose ? startPose.Position : originStation.GetDockWorldPosition(car.StationDockOffset);

        var targetProgress = RailCarMovementDriverCore.ComputeDepartureClearanceDistance(
          car.CarBoundsLength,
          car.CarBoundsWidth,
          _departureSplineEvaluator.TotalLength);
        var targetSplinePose = _departureSplineEvaluator.EvaluateAtDistance(targetProgress, 0f, startYaw);
        var travelYawOffset = RailCarMovementDriverCore.ComputeDepartureTravelYawOffset(
          startYaw,
          targetSplinePose.YawDegrees);
        var targetPitch = RailCarMovementDriverCore.IsReverseOriented(travelYawOffset)
          ? -targetSplinePose.PitchDegrees
          : targetSplinePose.PitchDegrees;

        var targetPos = targetSplinePose.Position;
        targetPos.y = RailCarMovementDriverCore.ApplyHeightConstraints(
            targetPos.y,
            car.HeightOffset,
            car.UseMinHeight,
            car.MinHeight)
          + RailCarMovementDriverCore.ComputeAlignOffset(car.VerticalAlignMode, car.CarBoundsHeight, car.CarBoundsMinY);

        car.HasDepartureYaw = true;
        car.DepartureYawDegrees = startYaw;
        car.TravelYawOffsetDegrees = travelYawOffset;

        var effectiveExitSpeed = Mathf.Max(
          1f,
          Mathf.Min(car.Speed, exitingLinearSpeed > 0.01f ? exitingLinearSpeed : RailCarMovementDriverCore.DefaultDockingLinearSpeed));
        var exitDuration = RailMotionTimeline.ComputeExitingDurationSeconds(startPos, targetPos, effectiveExitSpeed);
        if (exitDuration > 0f && targetProgress > 0.01f)
        {
          car.Status = RailCarStatus.ExitingDock;
          car.ExitingStartTicks = currentTicks;
          car.ExitingDurationSeconds = exitDuration;
          car.ExitingTargetProgressDistance = Mathf.Clamp(targetProgress, 0f, clampedLength);
          car.ExitingStartPosition = startPos;
          car.ExitingStartYawDegrees = startYaw;
          car.ExitingStartPitchDegrees = startPitch;
          return;
        }
      }
      else
      {
        car.HasDepartureYaw = false;
        car.TravelYawOffsetDegrees = 0f;
      }

      car.ExitingStartTicks = 0L;
      car.ExitingDurationSeconds = 0f;
      car.ExitingTargetProgressDistance = 0f;
      car.Status = RailCarStatus.Moving;
    }

    private bool CompleteExitingDock(
      RailCarState car,
      long currentTicks)
    {
      var lineLength = Mathf.Max(0f, car.LineLength);
      var handoffProgress = Mathf.Clamp(car.ExitingTargetProgressDistance, 0f, lineLength);
      var exitDur = float.IsNaN(car.ExitingDurationSeconds) || float.IsInfinity(car.ExitingDurationSeconds)
        ? 0f
        : Mathf.Max(0f, car.ExitingDurationSeconds);
      var exitEndTicks = car.ExitingStartTicks + TimeSpan.FromSeconds(exitDur).Ticks;

      car.ExitingStartTicks = 0L;
      car.ExitingDurationSeconds = 0f;
      car.ExitingTargetProgressDistance = 0f;
      car.StopProgressDistance = handoffProgress;
      car.DepartureTicks = Math.Min(currentTicks, exitEndTicks);
      car.Status = RailCarStatus.Moving;
      return true;
    }

    private bool StartTransitionOrComplete(
      RailCarState car,
      RailCarStatus targetStatus,
      long currentTicks,
      bool hasStartPose,
      in RailDriverStepOutput startPose,
      float targetProgressDistance,
      float linearSpeed,
      float yawTurnSpeed)
    {
      if (!hasStartPose)
      {
        return false;
      }

      _poseEvaluator.ResetCache();
      if (!_poseEvaluator.TryEvaluateAuthoritativePose(
            car,
            Graph,
            _cars.Values,
            currentTicks,
            0f,
            null,
            0f,
            0f,
            0f,
            out var targetPose) || !targetPose.HasValidPose)
      {
        return false;
      }

      var startPitch = RailCarMovementDriverCore.ExtractPitchDegrees(startPose.Rotation);
      var targetPitch = RailCarMovementDriverCore.ExtractPitchDegrees(targetPose.Rotation);
      var duration = RailMotionTimeline.ComputeTransitionPhaseDurations(
        startPose.Position,
        startPose.YawDegrees,
        startPitch,
        targetPose.Position,
        targetPose.YawDegrees,
        targetPitch,
        linearSpeed,
        yawTurnSpeed,
        out var turnDuration,
        out _);

      if (duration <= 0f)
      {
        return false;
      }

      car.Status = RailCarStatus.Transitioning;
      car.TransitionTargetStatus = targetStatus;
      car.TransitionStartTicks = currentTicks;
      car.TransitionDurationSeconds = duration;
      car.TransitionTurnFraction = Mathf.Clamp01(turnDuration / duration);
      car.TransitionStartPosition = startPose.Position;
      car.TransitionStartYawDegrees = startPose.YawDegrees;
      car.TransitionStartPitchDegrees = startPitch;
      car.TransitionTargetPosition = targetPose.Position;
      car.TransitionTargetYawDegrees = targetPose.YawDegrees;
      car.TransitionTargetPitchDegrees = targetPitch;
      car.TransitionTargetProgressDistance = Mathf.Max(0f, targetProgressDistance);
      return true;
    }

    private bool CompleteTransition(RailCarState car, long currentTicks)
    {
      var targetStatus = car.TransitionTargetStatus;
      var targetProgress = Mathf.Clamp(car.TransitionTargetProgressDistance, 0f, Mathf.Max(0f, car.LineLength));
      var duration = float.IsNaN(car.TransitionDurationSeconds) || float.IsInfinity(car.TransitionDurationSeconds)
        ? 0f
        : Mathf.Max(0f, car.TransitionDurationSeconds);
      var transitionEndTicks = car.TransitionStartTicks + TimeSpan.FromSeconds(duration).Ticks;

      RailMotionTimeline.ClearTransitionState(car);
      RailMotionTimeline.ClearStoppedPose(car);

      if (targetStatus == RailCarStatus.Moving)
      {
        car.StopProgressDistance = targetProgress;
        car.DepartureTicks = Math.Min(currentTicks, transitionEndTicks);
        car.Status = RailCarStatus.Moving;
      }
      else
      {
        car.Status = targetStatus;
      }

      return true;
    }

    private bool HandleLegArrival(
      RailCarState car,
      long currentTicks,
      float dwellSeconds,
      float dockingLinearSpeed,
      float dockingYawTurnSpeed)
    {
      var arrivalEvalTicks = currentTicks;
      var arrivalClearance = RailCarMovementDriverCore.ComputeDepartureClearanceDistance(
        car.CarBoundsLength,
        car.CarBoundsWidth,
        car.LineLength);
      var arrivalTriggerProgress = Mathf.Max(0f, car.LineLength - arrivalClearance);
      var currentProgress = RailMotionTimeline.ComputeProgressDistance(car, currentTicks, out _);
      if (arrivalClearance > 0.01f && currentProgress > arrivalTriggerProgress && car.Speed > 0f)
      {
        var triggerSec = Math.Max(0.0, (arrivalTriggerProgress - car.StopProgressDistance) / car.Speed);
        arrivalEvalTicks = car.DepartureTicks + TimeSpan.FromSeconds(triggerSec).Ticks;
      }

      _poseEvaluator.ResetCache();
      var hasArrivalPose = _poseEvaluator.TryEvaluateAuthoritativePose(
        car,
        Graph,
        _cars.Values,
        arrivalEvalTicks,
        0f,
        null,
        0f,
        0f,
        0f,
        out var arrivalPose) && arrivalPose.HasValidPose;

      var arrivedStationId = string.Empty;
      if (car.ItineraryStationIds.Count > car.CurrentLegIndex + 1)
      {
        arrivedStationId = car.ItineraryStationIds[car.CurrentLegIndex + 1];
      }
      else if (Graph.TryGetLine(car.ActiveLineId, out var line) && line != null)
      {
        arrivedStationId = car.Direction == RailTravelDirection.Forward ? line.StationBId : line.StationAId;
      }

      car.CurrentStationId = arrivedStationId;
      car.ActiveLineId = string.Empty;
      car.StopProgressDistance = 0f;
      car.CurrentLegIndex++;
      car.ConsumedDistance = 0f;
      _lastConsumedDistance[car.CarId] = 0f;
      car.HasDepartureYaw = false;
      car.TravelYawOffsetDegrees = 0f;

      return StartEnteringDockOrComplete(
        car,
        arrivedStationId,
        currentTicks,
        dwellSeconds,
        hasArrivalPose,
        arrivalPose,
        dockingLinearSpeed,
        dockingYawTurnSpeed);
    }

    private bool StartEnteringDockOrComplete(
      RailCarState car,
      string arrivedStationId,
      long currentTicks,
      float dwellSeconds,
      bool hasArrivalPose,
      in RailDriverStepOutput arrivalPose,
      float dockingLinearSpeed,
      float dockingYawTurnSpeed)
    {
      if (hasArrivalPose &&
          !string.IsNullOrEmpty(arrivedStationId) &&
          Graph.TryGetStation(arrivedStationId, out var arrivedStation) && arrivedStation != null)
      {
        car.Status = RailCarStatus.Docked;
        _poseEvaluator.ResetCache();
        if (_poseEvaluator.TryEvaluateAuthoritativePose(
              car,
              Graph,
              _cars.Values,
              currentTicks,
              0f,
              null,
              0f,
              0f,
              0f,
              out var targetDockPose) && targetDockPose.HasValidPose)
        {
          var arrivalPitch = RailCarMovementDriverCore.ExtractPitchDegrees(arrivalPose.Rotation);
          var dockingDuration = RailMotionTimeline.ComputeDockingPhaseDurations(
            arrivalPose.Position,
            arrivalPose.YawDegrees,
            arrivalPitch,
            targetDockPose.Position,
            targetDockPose.YawDegrees,
            dockingLinearSpeed,
            dockingYawTurnSpeed,
            out var turnDuration,
            out _);

          if (dockingDuration > 0f)
          {
            car.Status = RailCarStatus.EnteringDock;
            car.DockingStartTicks = currentTicks;
            car.DockingDurationSeconds = dockingDuration;
            car.DockingTurnFraction = Mathf.Clamp01(turnDuration / dockingDuration);
            car.DockingStartPosition = arrivalPose.Position;
            car.DockingStartYawDegrees = arrivalPose.YawDegrees;
            car.DockingStartPitchDegrees = arrivalPitch;
            return true;
          }
        }
      }

      return CompleteDocking(car, currentTicks, dwellSeconds);
    }

    private bool CompleteDocking(RailCarState car, long currentTicks, float dwellSeconds)
    {
      car.Status = RailCarStatus.Docked;
      car.DockingStartTicks = 0L;
      car.DockingDurationSeconds = 0f;
      car.DockingTurnFraction = 0f;

      // More legs in itinerary? Schedule dwell before next leg.
      if (car.ItineraryStationIds.Count > car.CurrentLegIndex + 1)
      {
        var dwellTicks = TimeSpan.FromSeconds(Mathf.Max(0f, dwellSeconds)).Ticks;
        _dwellUntilTicks[car.CarId] = currentTicks + dwellTicks;
      }
      else
      {
        car.ItineraryStationIds.Clear();
        car.CurrentLegIndex = 0;
        if (car.Schedule != null)
        {
          car.Schedule.DockedSinceTicks = currentTicks;
          car.Schedule.RestoredDockedElapsedSeconds = 0f;
        }
      }

      return true;
    }

    private bool TryStartNextItineraryLeg(
      RailCarState car,
      long currentTicks,
      float defaultSpeed,
      in RailFuelConfig fuelConfig,
      float exitingLinearSpeed)
    {
      if (car.ItineraryStationIds.Count <= car.CurrentLegIndex + 1) return false;

      var fromId = car.ItineraryStationIds[car.CurrentLegIndex];
      var toId = car.ItineraryStationIds[car.CurrentLegIndex + 1];

      if (!Graph.TryGetLineBetween(fromId, toId, out var line) || line == null)
      {
        car.ItineraryStationIds.Clear();
        car.CurrentLegIndex = 0;
        return true;
      }

      if (!RailPowerAndFuelModel.CanStartTrip(car, line.CachedArcLength, car.IsAutoDispatch, in fuelConfig, out _))
      {
        car.Status = RailCarStatus.WaitingForPower;
        return true;
      }

      _poseEvaluator.ResetCache();
      var hasStartPose = _poseEvaluator.TryEvaluateAuthoritativePose(
        car,
        Graph,
        _cars.Values,
        currentTicks,
        0f,
        null,
        0f,
        0f,
        0f,
        out var startPose) && startPose.HasValidPose;

      var speed = car.Speed > 0.1f ? car.Speed : defaultSpeed;
      var direction = line.GetDirection(fromId, toId);
      StartExitingDockLeg(
        car,
        fromId,
        line.LineId,
        direction,
        line.CachedArcLength,
        speed,
        currentTicks,
        car.IsAutoDispatch,
        hasStartPose,
        startPose,
        exitingLinearSpeed);
      car.ConsumedDistance = 0f;
      _lastConsumedDistance[car.CarId] = 0f;
      return true;
    }

    public bool TryGetItineraryDwellRemainingSeconds(string carId, long currentTicks, out float remainingSeconds)
    {
      remainingSeconds = 0f;
      if (string.IsNullOrEmpty(carId) || !_dwellUntilTicks.TryGetValue(carId, out var resumeTicks))
      {
        return false;
      }

      var remainingTicks = Math.Max(0L, resumeTicks - currentTicks);
      remainingSeconds = Mathf.Max(0f, (float)(remainingTicks / (double)TimeSpan.TicksPerSecond));
      return true;
    }

    public void SetItineraryDwellRemainingSeconds(string carId, long currentTicks, float remainingSeconds)
    {
      if (string.IsNullOrEmpty(carId)) return;
      var clamped = float.IsNaN(remainingSeconds) || float.IsInfinity(remainingSeconds)
        ? 0f
        : Mathf.Max(0f, remainingSeconds);
      _dwellUntilTicks[carId] = currentTicks + TimeSpan.FromSeconds(clamped).Ticks;
    }

    /// <summary>
    /// Reconciles live rail car onboard Eitr and local wood capacities against current server config.
    /// Safe to call repeatedly (including after late config initialization or live config sync).
    /// </summary>
    public bool ApplyCarCapacities(float onboardEitrCapacity, float localWoodCapacity)
    {
      var safeEitrCap = float.IsNaN(onboardEitrCapacity) || float.IsInfinity(onboardEitrCapacity)
        ? RailCarState.DefaultOnboardEitrCapacity
        : Mathf.Max(0f, onboardEitrCapacity);
      var safeWoodCap = float.IsNaN(localWoodCapacity) || float.IsInfinity(localWoodCapacity)
        ? 200f
        : Mathf.Max(0f, localWoodCapacity);

      var changed = false;
      foreach (var car in Cars.Values)
      {
        if (car == null) continue;

        if (!Mathf.Approximately(car.OnboardEitrCapacity, safeEitrCap))
        {
          car.OnboardEitrCapacity = safeEitrCap;
          changed = true;
        }

        if (car.OnboardEitr > car.OnboardEitrCapacity)
        {
          car.OnboardEitr = car.OnboardEitrCapacity;
          changed = true;
        }

        if (!Mathf.Approximately(car.LocalWoodCapacity, safeWoodCap))
        {
          car.LocalWoodCapacity = safeWoodCap;
          changed = true;
        }

        if (car.LocalWoodFuel > car.LocalWoodCapacity)
        {
          car.LocalWoodFuel = car.LocalWoodCapacity;
          changed = true;
        }
      }

      if (changed)
      {
        IsDirty = true;
      }

      return changed;
    }
  }
}
