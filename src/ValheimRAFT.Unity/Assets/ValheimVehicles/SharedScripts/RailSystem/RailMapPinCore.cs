using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public enum RailMapPinKind
  {
    Station = 0,
    RoutePole = 1,
    UnlinkedPole = 2,
    RailCar = 3
  }

  public enum RailInteractiveMapMode
  {
    PickStation = 0,
    PickRoute = 1,
    ViewOnly = 2
  }

  public readonly struct RailMapPinDescriptor
  {
    public readonly RailMapPinKind Kind;
    public readonly string EntityId;
    public readonly Vector3 Position;
    public readonly string Label;
    public readonly string ColorHex;
    public readonly int OrderIndex;
    public readonly float RotationDegrees;

    public RailMapPinDescriptor(
      RailMapPinKind kind,
      string entityId,
      Vector3 position,
      string label,
      string colorHex = "",
      int orderIndex = 0,
      float rotationDegrees = 0f)
    {
      Kind = kind;
      EntityId = entityId ?? string.Empty;
      Position = position;
      Label = label ?? string.Empty;
      ColorHex = colorHex ?? string.Empty;
      OrderIndex = orderIndex;
      RotationDegrees = rotationDegrees;
    }
  }

  /// <summary>
  /// Pure C# helper for building world-map pin descriptors for rail stations,
  /// ordered route pylon towers, unlinked poles, and projecting world coordinates
  /// onto a custom interactive uGUI map viewport.
  /// </summary>
  public static class RailMapPinCore
  {
    public const string DefaultRouteColorHex = "#3498DB";
    public const string UnlinkedRouteColorHex = "#F39C12";
    public const string UnassignedPoleColorHex = "#95A5A6";
    public const float MinMapZoom = InteractiveMapViewportCore.MinMapZoom;
    public const float MapEdgePaddingUv = InteractiveMapViewportCore.MapEdgePaddingUv;
    public const float MaxMapZoom = InteractiveMapViewportCore.MaxMapZoom;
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
      IReadOnlyDictionary<string, RailPylonTowerData>? allPylonTowers = null,
      bool includeRouteLabels = true)
    {
      var result = new List<RailMapPinDescriptor>();
      if (graph == null) return result;

      var coveredPositions = new List<Vector3>();

      // 1. Connected routes: render each pylon tower with optional route title + 1-based order
      foreach (var line in graph.Lines.Values)
      {
        if (line == null || line.PylonTowers == null || line.PylonTowers.Count == 0) continue;

        var routeTitle = string.IsNullOrWhiteSpace(line.LineId) ? "Route" : line.LineId;
        var colorHex = string.IsNullOrWhiteSpace(line.ColorHex) ? DefaultRouteColorHex : line.ColorHex;
        graph.TryGetStation(line.StationAId, out var stationA);
        graph.TryGetStation(line.StationBId, out var stationB);

        for (var i = 0; i < line.PylonTowers.Count; i++)
        {
          var pos = line.PylonTowers[i];
          coveredPositions.Add(pos);
          var prevPos = i > 0 ? line.PylonTowers[i - 1] : (stationA != null ? stationA.Position : pos);
          var nextPos = i + 1 < line.PylonTowers.Count ? line.PylonTowers[i + 1] : (stationB != null ? stationB.Position : pos);
          var rotationDeg = ComputeRailAngleDegrees(prevPos, pos, nextPos);
          var order = i + 1;
          var label = includeRouteLabels ? $"{routeTitle} #{order}" : string.Empty;
          result.Add(new RailMapPinDescriptor(
            RailMapPinKind.RoutePole,
            line.LineId,
            pos,
            label,
            colorHex,
            order,
            rotationDeg));
        }
      }

      if (allPylonTowers == null || allPylonTowers.Count == 0)
      {
        return result;
      }

      // 2. Unlinked / standalone pylon towers not yet part of a connected route
      var unlinkedByLine = new Dictionary<string, List<RailPylonTowerData>>(StringComparer.Ordinal);
      var unassignedPoles = new List<RailPylonTowerData>();

      foreach (var pole in allPylonTowers.Values)
      {
        if (pole == null) continue;
        if (IsPositionCovered(pole.Position, coveredPositions)) continue;

        if (!string.IsNullOrWhiteSpace(pole.AssignedLineId))
        {
          if (!unlinkedByLine.TryGetValue(pole.AssignedLineId, out var group))
          {
            group = new List<RailPylonTowerData>();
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
          var prevPos = i > 0 ? ordered[i - 1].Position : pole.Position;
          var nextPos = i + 1 < ordered.Count ? ordered[i + 1].Position : pole.Position;
          var rotationDeg = ComputeRailAngleDegrees(prevPos, pole.Position, nextPos);
          var order = i + 1;
          var label = includeRouteLabels ? $"{lineId} (unlinked) #{order}" : string.Empty;
          result.Add(new RailMapPinDescriptor(
            RailMapPinKind.UnlinkedPole,
            pole.PoleId,
            pole.Position,
            label,
            UnlinkedRouteColorHex,
            order,
            rotationDeg));
        }
      }

      for (var i = 0; i < unassignedPoles.Count; i++)
      {
        var pole = unassignedPoles[i];
        var label = includeRouteLabels ? "Pole (unassigned)" : string.Empty;
        result.Add(new RailMapPinDescriptor(
          RailMapPinKind.UnlinkedPole,
          pole.PoleId,
          pole.Position,
          label,
          UnassignedPoleColorHex));
      }

      return result;
    }

    /// <summary>
    /// Computes the 2D UI Z-rotation angle (in degrees) for a map marker so its local +Y axis
    /// aligns with the connected rail tangent in the XZ plane (North/+Z = 0 deg, East/+X = -90 deg).
    /// </summary>
    public static float ComputeRailAngleDegrees(Vector3 prevPos, Vector3 currentPos, Vector3 nextPos)
    {
      var dx = nextPos.x - prevPos.x;
      var dz = nextPos.z - prevPos.z;
      if (dx * dx + dz * dz < 1e-6f)
      {
        dx = nextPos.x - currentPos.x;
        dz = nextPos.z - currentPos.z;
      }

      if (dx * dx + dz * dz < 1e-6f)
      {
        dx = currentPos.x - prevPos.x;
        dz = currentPos.z - prevPos.z;
      }

      if (dx * dx + dz * dz < 1e-6f)
      {
        return 0f;
      }

      return Mathf.Atan2(dz, dx) * Mathf.Rad2Deg - 90f;
    }

    /// <summary>
    /// Converts a Valheim world XZ position to normalized [0..1] map texture UV coordinates.
    /// </summary>
    public static Vector2 WorldToMapUv(Vector3 worldPos, int textureSize, float pixelSize)
    {
      return InteractiveMapViewportCore.WorldToMapUv(worldPos, textureSize, pixelSize);
    }

    /// <summary>
    /// Converts a normalized [0..1] map texture UV coordinate back to Valheim world XZ coordinates.
    /// </summary>
    public static Vector3 MapUvToWorld(Vector2 uv, int textureSize, float pixelSize)
    {
      return InteractiveMapViewportCore.MapUvToWorld(uv, textureSize, pixelSize);
    }

    /// <summary>
    /// Computes the Valheim Minimap shader _pixelSize uniform for a given zoom factor,
    /// matching Minimap.CenterMap (200f / zoom).
    /// </summary>
    public static float ComputeShaderPixelSize(float zoom)
    {
      return InteractiveMapViewportCore.ComputeShaderPixelSize(zoom);
    }

    /// <summary>
    /// Computes an aspect-preserving UV rect for a custom uGUI RawImage map viewport given center UV,
    /// zoom factor (fraction of map along the viewport's minor axis), and viewport dimensions.
    /// Never distorts the aspect ratio when zoomed out; instead pads beyond [0..1] (clamped by
    /// Valheim's TextureWrapMode.Clamp map textures) and centers axes wider than the full map.
    /// </summary>
    public static Rect ComputeUvRect(Vector2 centerUv, float zoom, float viewportWidth, float viewportHeight)
    {
      return InteractiveMapViewportCore.ComputeUvRect(centerUv, zoom, viewportWidth, viewportHeight);
    }

    /// <summary>
    /// Projects a normalized map UV coordinate into local anchored position (pixels)
    /// relative to the center of the map viewport.
    /// </summary>
    public static Vector2 MapUvToLocalPos(Vector2 uv, Rect uvRect, float viewportWidth, float viewportHeight)
    {
      return InteractiveMapViewportCore.MapUvToLocalPos(uv, uvRect, viewportWidth, viewportHeight);
    }

    /// <summary>
    /// Adjusts the map center UV by a screen-space pixel drag delta.
    /// </summary>
    public static Vector2 PanCenterUv(Vector2 centerUv, Vector2 dragDeltaPx, Rect uvRect, float viewportWidth, float viewportHeight)
    {
      return InteractiveMapViewportCore.PanCenterUv(centerUv, dragDeltaPx, uvRect, viewportWidth, viewportHeight);
    }

    public static float ClampZoom(float zoom)
    {
      return InteractiveMapViewportCore.ClampZoom(zoom);
    }

    public static bool IsInsideViewport(Vector2 localPos, float viewportWidth, float viewportHeight, float margin = 24f)
    {
      return InteractiveMapViewportCore.IsInsideViewport(localPos, viewportWidth, viewportHeight, margin);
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
