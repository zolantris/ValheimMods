using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public enum RailMapPinKind
  {
    Station = 0,
    RoutePole = 1,
    UnlinkedPole = 2,
    RailCar = 3
  }

  public readonly struct RailMapPinDescriptor
  {
    public readonly RailMapPinKind Kind;
    public readonly string EntityId;
    public readonly Vector3 Position;
    public readonly string Label;
    public readonly string ColorHex;
    public readonly int OrderIndex;

    public RailMapPinDescriptor(
      RailMapPinKind kind,
      string entityId,
      Vector3 position,
      string label,
      string colorHex = "",
      int orderIndex = 0)
    {
      Kind = kind;
      EntityId = entityId ?? string.Empty;
      Position = position;
      Label = label ?? string.Empty;
      ColorHex = colorHex ?? string.Empty;
      OrderIndex = orderIndex;
    }
  }

  /// <summary>
  /// Pure C# helper for building Valheim world-map pin descriptors for rail stations,
  /// ordered route guide poles, unlinked poles, and performing 2D XZ click hit-testing
  /// for interactive station selection on the world map.
  /// </summary>
  public static class RailMapPinCore
  {
    public const string DefaultRouteColorHex = "#3498DB";
    public const string UnlinkedRouteColorHex = "#F39C12";
    public const string UnassignedPoleColorHex = "#95A5A6";
    private const float CoveredPoleMatchDistSq = 1.0f;

    public static List<RailMapPinDescriptor> BuildStationPins(
      RailNetworkGraph? graph,
      string? activeStationId = null)
    {
      var result = new List<RailMapPinDescriptor>();
      if (graph == null) return result;

      foreach (var station in graph.Stations.Values)
      {
        if (station == null) continue;
        var displayName = string.IsNullOrWhiteSpace(station.Name)
          ? station.StationId
          : station.Name;
        var isActive = !string.IsNullOrEmpty(activeStationId) &&
                       string.Equals(station.StationId, activeStationId, StringComparison.Ordinal);
        var label = isActive ? $"[Here] {displayName}" : displayName;

        result.Add(new RailMapPinDescriptor(
          RailMapPinKind.Station,
          station.StationId,
          station.Position,
          label));
      }

      return result;
    }

    public static List<RailMapPinDescriptor> BuildRouteAndPolePins(
      RailNetworkGraph? graph,
      IReadOnlyDictionary<string, RailGuidePoleData>? allGuidePoles = null)
    {
      var result = new List<RailMapPinDescriptor>();
      if (graph == null) return result;

      var coveredPositions = new List<Vector3>();

      // 1. Connected routes: render each guide pole with route title + 1-based order
      foreach (var line in graph.Lines.Values)
      {
        if (line == null || line.GuidePoles == null || line.GuidePoles.Count == 0) continue;

        var routeTitle = string.IsNullOrWhiteSpace(line.LineId) ? "Route" : line.LineId;
        var colorHex = string.IsNullOrWhiteSpace(line.ColorHex) ? DefaultRouteColorHex : line.ColorHex;

        for (var i = 0; i < line.GuidePoles.Count; i++)
        {
          var pos = line.GuidePoles[i];
          coveredPositions.Add(pos);
          var order = i + 1;
          var label = $"{routeTitle} #{order}";
          result.Add(new RailMapPinDescriptor(
            RailMapPinKind.RoutePole,
            line.LineId,
            pos,
            label,
            colorHex,
            order));
        }
      }

      if (allGuidePoles == null || allGuidePoles.Count == 0)
      {
        return result;
      }

      // 2. Unlinked / standalone guide poles not yet part of a connected route
      var unlinkedByLine = new Dictionary<string, List<RailGuidePoleData>>(StringComparer.Ordinal);
      var unassignedPoles = new List<RailGuidePoleData>();

      foreach (var pole in allGuidePoles.Values)
      {
        if (pole == null) continue;
        if (IsPositionCovered(pole.Position, coveredPositions)) continue;

        if (!string.IsNullOrWhiteSpace(pole.AssignedLineId))
        {
          if (!unlinkedByLine.TryGetValue(pole.AssignedLineId, out var group))
          {
            group = new List<RailGuidePoleData>();
            unlinkedByLine[pole.AssignedLineId] = group;
          }
          group.Add(pole);
        }
        else
        {
          unassignedPoles.Add(pole);
        }
      }

      foreach (var kvp in unlinkedByLine)
      {
        var lineId = kvp.Key;
        var ordered = RailNetworkSimulationCore.OrderPolesByNearestChain(kvp.Value[0].Position, kvp.Value);
        for (var i = 0; i < ordered.Count; i++)
        {
          var pole = ordered[i];
          var order = i + 1;
          result.Add(new RailMapPinDescriptor(
            RailMapPinKind.UnlinkedPole,
            pole.PoleId,
            pole.Position,
            $"{lineId} (unlinked) #{order}",
            UnlinkedRouteColorHex,
            order));
        }
      }

      for (var i = 0; i < unassignedPoles.Count; i++)
      {
        var pole = unassignedPoles[i];
        result.Add(new RailMapPinDescriptor(
          RailMapPinKind.UnlinkedPole,
          pole.PoleId,
          pole.Position,
          "Pole (unassigned)",
          UnassignedPoleColorHex));
      }

      return result;
    }

    public static float ComputeMapClickRadius(
      float largeZoom,
      float baseRadius = 150f,
      float minRadius = 25f,
      float maxRadius = 600f)
    {
      if (float.IsNaN(largeZoom) || float.IsInfinity(largeZoom) || largeZoom <= 0f)
      {
        return minRadius;
      }
      return Mathf.Clamp(largeZoom * baseRadius * 2.5f, minRadius, maxRadius);
    }

    public static RailStationData? FindClickedStation(
      RailNetworkGraph? graph,
      Vector3 worldClickPos,
      float maxWorldRadius,
      string? excludeStationId = null)
    {
      if (graph == null || maxWorldRadius <= 0f || float.IsNaN(maxWorldRadius)) return null;

      var maxDistSq = maxWorldRadius * maxWorldRadius;
      RailStationData? closest = null;
      var bestDistSq = maxDistSq;

      foreach (var station in graph.Stations.Values)
      {
        if (station == null) continue;
        if (!string.IsNullOrEmpty(excludeStationId) &&
            string.Equals(station.StationId, excludeStationId, StringComparison.Ordinal))
        {
          continue;
        }

        var dx = station.Position.x - worldClickPos.x;
        var dz = station.Position.z - worldClickPos.z;
        var distSq = dx * dx + dz * dz;
        if (distSq <= bestDistSq)
        {
          bestDistSq = distSq;
          closest = station;
        }
      }

      return closest;
    }

    private static bool IsPositionCovered(Vector3 pos, List<Vector3> coveredPositions)
    {
      for (var i = 0; i < coveredPositions.Count; i++)
      {
        var dx = coveredPositions[i].x - pos.x;
        var dz = coveredPositions[i].z - pos.z;
        if (dx * dx + dz * dz <= CoveredPoleMatchDistSq)
        {
          return true;
        }
      }
      return false;
    }
  }
}
