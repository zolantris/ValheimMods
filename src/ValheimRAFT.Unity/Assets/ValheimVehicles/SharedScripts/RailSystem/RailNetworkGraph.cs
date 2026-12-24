using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# bi-directional Rail Network graph with pole validation and
  /// Dijkstra shortest-time itinerary resolution.
  /// </summary>
  public class RailNetworkGraph
  {
    private static readonly string[] RouteColorPalette =
    {
      "#3498DB", // Blue
      "#E74C3C", // Red
      "#2ECC71", // Green
      "#F39C12", // Amber
      "#9B59B6", // Purple
      "#1ABC9C", // Teal
      "#E67E22", // Orange
      "#E91E63", // Pink
      "#00BCD4", // Cyan
      "#CDDC39"  // Lime
    };

    private readonly Dictionary<string, VehicleStationData> _stations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RailLineData> _lines = new(StringComparer.Ordinal);
    private int _colorSequence;

    public int MinPylonTowersPerLine { get; set; } = 2;
    public float MaxPoleSpacing { get; set; } = 100f;
    public int SplineSubdivisions { get; set; } = 4;

    public IReadOnlyDictionary<string, VehicleStationData> Stations => _stations;
    public IReadOnlyDictionary<string, RailLineData> Lines => _lines;

    public static string GetColorHexForIndex(int index)
    {
      var safeIdx = ((index % RouteColorPalette.Length) + RouteColorPalette.Length) % RouteColorPalette.Length;
      return RouteColorPalette[safeIdx];
    }

    /// <summary>
    /// Deterministic canonical Rail ID for a pair of stations regardless of endpoint order.
    /// </summary>
    public static string BuildCanonicalLineId(string stationIdA, string stationIdB)
    {
      if (string.IsNullOrWhiteSpace(stationIdA) || string.IsNullOrWhiteSpace(stationIdB))
      {
        return string.Empty;
      }

      return string.CompareOrdinal(stationIdA, stationIdB) <= 0
        ? $"rail_{stationIdA}_{stationIdB}"
        : $"rail_{stationIdB}_{stationIdA}";
    }

    public void Clear()
    {
      _stations.Clear();
      _lines.Clear();
      _colorSequence = 0;
    }

    public bool AddOrUpdateStation(VehicleStationData station, out string error)
    {
      if (station == null)
      {
        error = "Station cannot be null.";
        return false;
      }

      if (string.IsNullOrWhiteSpace(station.StationId))
      {
        error = "StationId cannot be empty.";
        return false;
      }

      if (!RailSplineEvaluator.IsFinite(station.Position))
      {
        error = "Station position must be finite.";
        return false;
      }

      _stations[station.StationId] = station;
      RecalculateIncidentLineLengths(station.StationId);
      error = string.Empty;
      return true;
    }

    public bool RemoveStation(string stationId)
    {
      if (string.IsNullOrEmpty(stationId) || !_stations.Remove(stationId))
      {
        return false;
      }

      var linesToRemove = new List<string>();
      foreach (var kvp in _lines)
      {
        if (kvp.Value.ConnectsStation(stationId))
        {
          linesToRemove.Add(kvp.Key);
        }
      }

      for (var i = 0; i < linesToRemove.Count; i++)
      {
        _lines.Remove(linesToRemove[i]);
      }

      return true;
    }

    public bool TryGetStation(string stationId, out VehicleStationData? station)
    {
      if (string.IsNullOrEmpty(stationId))
      {
        station = null;
        return false;
      }

      return _stations.TryGetValue(stationId, out station);
    }

    public bool TryGetLine(string lineId, out RailLineData? line)
    {
      if (string.IsNullOrEmpty(lineId))
      {
        line = null;
        return false;
      }

      return _lines.TryGetValue(lineId, out line);
    }

    public bool TryGetLineBetween(string stationIdA, string stationIdB, out RailLineData? line)
    {
      foreach (var candidate in _lines.Values)
      {
        if (candidate.CanTraverse(stationIdA, stationIdB))
        {
          line = candidate;
          return true;
        }
      }

      foreach (var candidate in _lines.Values)
      {
        if (candidate.Connects(stationIdA, stationIdB))
        {
          line = candidate;
          return true;
        }
      }

      line = null;
      return false;
    }

    public bool AddOrUpdateLine(
      string lineId,
      string stationAId,
      string stationBId,
      IReadOnlyList<Vector3> pylonTowers,
      out RailLineData? createdLine,
      out string error,
      string? colorHexOverride = null,
      bool isRemoteBuilt = false,
      RailLineDirectionMode directionMode = RailLineDirectionMode.BiDirectional)
    {
      createdLine = null;

      if (string.IsNullOrWhiteSpace(lineId))
      {
        error = "Rail ID cannot be empty.";
        return false;
      }

      if (string.IsNullOrWhiteSpace(stationAId) || string.IsNullOrWhiteSpace(stationBId))
      {
        error = "Both endpoints must be specified.";
        return false;
      }

      if (string.Equals(stationAId, stationBId, StringComparison.Ordinal))
      {
        error = "A rail line cannot connect a station to itself.";
        return false;
      }

      if (!_stations.TryGetValue(stationAId, out var stationA) || !_stations.TryGetValue(stationBId, out var stationB))
      {
        error = "Both stations must exist in the rail network before creating a line.";
        return false;
      }

      // Enforce direction mutual-exclusion between any pair of stations:
      // Either 1 Bi-Directional line OR 1-2 One-Way lines in OPPOSITE directions.
      foreach (var other in _lines.Values)
      {
        if (string.Equals(other.LineId, lineId, StringComparison.Ordinal)) continue;
        if (!other.Connects(stationAId, stationBId)) continue;

        if (directionMode == RailLineDirectionMode.BiDirectional)
        {
          error = $"Cannot add Bi-Directional line '{lineId}': line '{other.LineId}' already connects these stations.";
          return false;
        }

        if (other.DirectionMode == RailLineDirectionMode.BiDirectional)
        {
          error = $"Cannot add One-Way line '{lineId}': Bi-Directional line '{other.LineId}' already connects these stations.";
          return false;
        }

        if (string.Equals(other.StationAId, stationAId, StringComparison.Ordinal) &&
            string.Equals(other.StationBId, stationBId, StringComparison.Ordinal))
        {
          error = $"Cannot add One-Way line '{lineId}': One-Way line '{other.LineId}' already goes in the same direction.";
          return false;
        }
      }

      if (!RailSplineEvaluator.ValidatePylonTowers(
            stationA.GetDockWorldPosition(),
            stationB.GetDockWorldPosition(),
            pylonTowers,
            MinPylonTowersPerLine,
            MaxPoleSpacing,
            out error))
      {
        return false;
      }

      // Preserve exact A -> B order for One-Way lines; canonicalize A < B for Bi-Directional lines.
      string finalA;
      string finalB;
      List<Vector3> finalPoles;
      if (directionMode == RailLineDirectionMode.OneWay || string.CompareOrdinal(stationAId, stationBId) <= 0)
      {
        finalA = stationAId;
        finalB = stationBId;
        finalPoles = new List<Vector3>(pylonTowers);
      }
      else
      {
        finalA = stationBId;
        finalB = stationAId;
        finalPoles = new List<Vector3>(pylonTowers.Count);
        for (var i = pylonTowers.Count - 1; i >= 0; i--)
        {
          finalPoles.Add(pylonTowers[i]);
        }
      }

      var colorHex = !string.IsNullOrWhiteSpace(colorHexOverride)
        ? colorHexOverride!
        : (_lines.TryGetValue(lineId, out var existing) ? existing.ColorHex : GetColorHexForIndex(_colorSequence++));

      var controlPoints = RailSplineEvaluator.BuildControlPoints(
        _stations[finalA].GetDockWorldPosition(),
        _stations[finalB].GetDockWorldPosition(),
        finalPoles,
        RailTravelDirection.Forward);

      var arcLength = RailSplineEvaluator.ComputeTotalLength(controlPoints, SplineSubdivisions);

      createdLine = new RailLineData
      {
        LineId = lineId,
        StationAId = finalA,
        StationBId = finalB,
        PylonTowers = finalPoles,
        ColorHex = colorHex,
        CachedArcLength = arcLength,
        IsRemoteBuilt = isRemoteBuilt,
        DirectionMode = directionMode
      };

      _lines[lineId] = createdLine;
      error = string.Empty;
      return true;
    }

    public bool RemoveLine(string lineId)
    {
      if (string.IsNullOrEmpty(lineId)) return false;
      return _lines.Remove(lineId);
    }

    public List<RailLineData> GetLinesForStation(string stationId)
    {
      var result = new List<RailLineData>();
      if (string.IsNullOrEmpty(stationId)) return result;

      foreach (var line in _lines.Values)
      {
        if (line.ConnectsStation(stationId))
        {
          result.Add(line);
        }
      }

      return result;
    }

    /// <summary>
    /// Finds the nearest route spline to a world position and reports its forward
    /// station-A-to-station-B progress distance.
    /// </summary>
    public bool TryGetNearestLine(
      Vector3 position,
      float maxDistance,
      out RailLineData? line,
      out float progressDistance,
      out float nearestDistance)
    {
      line = null;
      progressDistance = 0f;
      nearestDistance = float.PositiveInfinity;
      if (!RailSplineEvaluator.IsFinite(position) || maxDistance <= 0f)
      {
        nearestDistance = 0f;
        return false;
      }

      var bestDistanceSq = maxDistance * maxDistance;
      var found = false;
      foreach (var candidate in _lines.Values)
      {
        if (candidate == null ||
            !TryGetStation(candidate.StationAId, out var stationA) ||
            stationA == null ||
            !TryGetStation(candidate.StationBId, out var stationB) ||
            stationB == null)
        {
          continue;
        }

        var controlPoints = RailSplineEvaluator.BuildControlPoints(
          stationA.GetDockWorldPosition(),
          stationB.GetDockWorldPosition(),
          candidate.PylonTowers,
          RailTravelDirection.Forward);
        var evaluator = new RailSplineEvaluator();
        evaluator.Build(controlPoints, SplineSubdivisions);

        var distanceAlongSpline = 0f;
        var previousSample = Vector3.zero;
        var hasPreviousSample = false;
        for (var i = 0; i < evaluator.Samples.Count; i++)
        {
          var sample = evaluator.Samples[i];
          if (hasPreviousSample)
          {
            distanceAlongSpline += Vector3.Distance(previousSample, sample);
          }

          var delta = sample - position;
          var distanceSq = delta.x * delta.x + delta.y * delta.y + delta.z * delta.z;
          if (distanceSq <= bestDistanceSq)
          {
            bestDistanceSq = distanceSq;
            line = candidate;
            progressDistance = distanceAlongSpline;
            nearestDistance = Mathf.Sqrt(distanceSq);
            found = true;
          }

          previousSample = sample;
          hasPreviousSample = true;
        }
      }

      if (!found)
      {
        nearestDistance = 0f;
      }

      return found;
    }

    public HashSet<string> GetReachableStations(string fromStationId)
    {
      var visited = new HashSet<string>(StringComparer.Ordinal);
      if (string.IsNullOrEmpty(fromStationId) || !_stations.ContainsKey(fromStationId))
      {
        return visited;
      }

      var queue = new Queue<string>();
      queue.Enqueue(fromStationId);
      visited.Add(fromStationId);

      while (queue.Count > 0)
      {
        var current = queue.Dequeue();
        foreach (var line in _lines.Values)
        {
          if (!line.ConnectsStation(current)) continue;
          var next = line.GetOtherStationId(current);
          if (!line.CanTraverse(current, next)) continue;
          if (visited.Add(next))
          {
            queue.Enqueue(next);
          }
        }
      }

      visited.Remove(fromStationId);
      return visited;
    }

    /// <summary>
    /// Returns all stations in the same undirected rail network component as
    /// <paramref name="stationId"/> (including <paramref name="stationId"/> itself),
    /// traversing both Bi-Directional and One-Way lines regardless of direction.
    /// Used for Eitr power flow across connected stations.
    /// </summary>
    public HashSet<string> GetConnectedNetworkStations(string stationId)
    {
      var visited = new HashSet<string>(StringComparer.Ordinal);
      if (string.IsNullOrEmpty(stationId) || !_stations.ContainsKey(stationId))
      {
        return visited;
      }

      var queue = new Queue<string>();
      queue.Enqueue(stationId);
      visited.Add(stationId);

      while (queue.Count > 0)
      {
        var current = queue.Dequeue();
        foreach (var line in _lines.Values)
        {
          if (!line.ConnectsStation(current)) continue;
          var next = line.GetOtherStationId(current);
          if (string.IsNullOrEmpty(next) || !_stations.ContainsKey(next)) continue;
          if (visited.Add(next))
          {
            queue.Enqueue(next);
          }
        }
      }

      return visited;
    }

    /// <summary>
    /// Collects all unique non-empty Eitr PowerNetworkIds attached to any station
    /// connected to <paramref name="stationId"/> (regardless of line direction).
    /// The station's own local PowerNetworkId is placed first if present.
    /// </summary>
    public List<string> GetConnectedPowerNetworkIds(string stationId)
    {
      var result = new List<string>();
      if (string.IsNullOrEmpty(stationId) || !_stations.TryGetValue(stationId, out var originStation))
      {
        return result;
      }

      var seen = new HashSet<string>(StringComparer.Ordinal);
      if (!string.IsNullOrEmpty(originStation.PowerNetworkId) && seen.Add(originStation.PowerNetworkId))
      {
        result.Add(originStation.PowerNetworkId);
      }

      var connectedStations = GetConnectedNetworkStations(stationId);
      foreach (var stId in connectedStations)
      {
        if (_stations.TryGetValue(stId, out var st) &&
            !string.IsNullOrEmpty(st.PowerNetworkId) &&
            seen.Add(st.PowerNetworkId))
        {
          result.Add(st.PowerNetworkId);
        }
      }

      return result;
    }

    /// <summary>
    /// Resolves the shortest-time itinerary between two stations using Dijkstra's algorithm.
    /// Intermediate stations incur <paramref name="stationDwellSeconds"/>.
    /// </summary>
    public RailItinerary FindShortestTimeItinerary(
      string fromStationId,
      string toStationId,
      float trainSpeed,
      float stationDwellSeconds = 0f)
    {
      if (string.IsNullOrWhiteSpace(fromStationId) || string.IsNullOrWhiteSpace(toStationId))
      {
        return RailItinerary.Invalid("Origin and destination station IDs are required.");
      }

      if (!_stations.ContainsKey(fromStationId))
      {
        return RailItinerary.Invalid($"Origin station '{fromStationId}' not found.");
      }

      if (!_stations.ContainsKey(toStationId))
      {
        return RailItinerary.Invalid($"Destination station '{toStationId}' not found.");
      }

      if (trainSpeed <= 0f || float.IsNaN(trainSpeed) || float.IsInfinity(trainSpeed))
      {
        return RailItinerary.Invalid("Train speed must be positive and finite.");
      }

      if (string.Equals(fromStationId, toStationId, StringComparison.Ordinal))
      {
        return new RailItinerary
        {
          IsValid = true,
          TotalDistance = 0f,
          TotalEstimatedSeconds = 0f
        };
      }

      var safeDwell = Mathf.Max(0f, float.IsNaN(stationDwellSeconds) ? 0f : stationDwellSeconds);

      var bestTime = new Dictionary<string, float>(StringComparer.Ordinal);
      var prevStation = new Dictionary<string, string>(StringComparer.Ordinal);
      var prevLine = new Dictionary<string, RailLineData>(StringComparer.Ordinal);
      var unvisited = new HashSet<string>(StringComparer.Ordinal);

      foreach (var stationId in _stations.Keys)
      {
        bestTime[stationId] = float.PositiveInfinity;
        unvisited.Add(stationId);
      }

      bestTime[fromStationId] = 0f;

      while (unvisited.Count > 0)
      {
        string? current = null;
        var currentBest = float.PositiveInfinity;

        foreach (var candidate in unvisited)
        {
          var candidateTime = bestTime[candidate];
          if (candidateTime < currentBest)
          {
            currentBest = candidateTime;
            current = candidate;
          }
        }

        if (current == null || float.IsPositiveInfinity(currentBest))
        {
          break;
        }

        unvisited.Remove(current);

        if (string.Equals(current, toStationId, StringComparison.Ordinal))
        {
          break;
        }

        foreach (var line in _lines.Values)
        {
          if (!line.ConnectsStation(current)) continue;
          var neighbor = line.GetOtherStationId(current);
          if (!line.CanTraverse(current, neighbor)) continue;
          if (!unvisited.Contains(neighbor)) continue;

          var legTravelSeconds = line.CachedArcLength / trainSpeed;
          var dwellPenalty = string.Equals(current, fromStationId, StringComparison.Ordinal) ? 0f : safeDwell;
          var candidateTotal = currentBest + dwellPenalty + legTravelSeconds;

          if (candidateTotal < bestTime[neighbor])
          {
            bestTime[neighbor] = candidateTotal;
            prevStation[neighbor] = current;
            prevLine[neighbor] = line;
          }
        }
      }

      if (!prevStation.ContainsKey(toStationId))
      {
        return RailItinerary.Invalid($"No connected rail route from '{fromStationId}' to '{toStationId}'.");
      }

      var legs = new List<RailRouteLeg>();
      var cursor = toStationId;
      while (!string.Equals(cursor, fromStationId, StringComparison.Ordinal))
      {
        var prior = prevStation[cursor];
        var line = prevLine[cursor];
        legs.Add(new RailRouteLeg
        {
          LineId = line.LineId,
          FromStationId = prior,
          ToStationId = cursor,
          Direction = line.GetDirection(prior, cursor),
          ArcLength = line.CachedArcLength,
          EstimatedSeconds = line.CachedArcLength / trainSpeed
        });
        cursor = prior;
      }

      legs.Reverse();

      var totalDist = 0f;
      var totalSecs = 0f;
      for (var i = 0; i < legs.Count; i++)
      {
        totalDist += legs[i].ArcLength;
        totalSecs += legs[i].EstimatedSeconds;
        if (i > 0)
        {
          totalSecs += safeDwell;
        }
      }

      return new RailItinerary
      {
        Legs = legs,
        TotalDistance = totalDist,
        TotalEstimatedSeconds = totalSecs,
        IsValid = true
      };
    }

    private void RecalculateIncidentLineLengths(string stationId)
    {
      foreach (var line in _lines.Values)
      {
        if (!line.ConnectsStation(stationId)) continue;
        if (!_stations.TryGetValue(line.StationAId, out var a) || !_stations.TryGetValue(line.StationBId, out var b))
        {
          continue;
        }

        var controlPoints = RailSplineEvaluator.BuildControlPoints(a.GetDockWorldPosition(), b.GetDockWorldPosition(), line.PylonTowers, RailTravelDirection.Forward);
        line.CachedArcLength = RailSplineEvaluator.ComputeTotalLength(controlPoints, SplineSubdivisions);
      }
    }
  }
}
