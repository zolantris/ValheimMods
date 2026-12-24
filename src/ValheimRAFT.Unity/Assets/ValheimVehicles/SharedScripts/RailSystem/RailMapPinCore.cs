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
    public const float MinMapZoom = 0.0001f;
    public const float MapEdgePaddingUv = 0.08f;
    public const float MaxMapZoom = 1.0f + MapEdgePaddingUv * 2f;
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
      var worldSpan = textureSize * pixelSize;
      if (worldSpan <= 0f || float.IsNaN(worldSpan) || float.IsInfinity(worldSpan))
      {
        return new Vector2(0.5f, 0.5f);
      }

      var u = 0.5f + worldPos.x / worldSpan;
      var v = 0.5f + worldPos.z / worldSpan;
      return new Vector2(u, v);
    }

    /// <summary>
    /// Converts a normalized [0..1] map texture UV coordinate back to Valheim world XZ coordinates.
    /// </summary>
    public static Vector3 MapUvToWorld(Vector2 uv, int textureSize, float pixelSize)
    {
      var worldSpan = textureSize * pixelSize;
      if (worldSpan <= 0f || float.IsNaN(worldSpan) || float.IsInfinity(worldSpan))
      {
        return Vector3.zero;
      }

      var x = (uv.x - 0.5f) * worldSpan;
      var z = (uv.y - 0.5f) * worldSpan;
      return new Vector3(x, 0f, z);
    }

    /// <summary>
    /// Computes the Valheim Minimap shader _pixelSize uniform for a given zoom factor,
    /// matching Minimap.CenterMap (200f / zoom).
    /// </summary>
    public static float ComputeShaderPixelSize(float zoom)
    {
      return 200f / ClampZoom(zoom);
    }

    /// <summary>
    /// Computes an aspect-preserving UV rect for a custom uGUI RawImage map viewport given center UV,
    /// zoom factor (fraction of map along the viewport's minor axis), and viewport dimensions.
    /// Never distorts the aspect ratio when zoomed out; instead pads beyond [0..1] (clamped by
    /// Valheim's TextureWrapMode.Clamp map textures) and centers axes wider than the full map.
    /// </summary>
    public static Rect ComputeUvRect(Vector2 centerUv, float zoom, float viewportWidth, float viewportHeight)
    {
      var clampedZoom = ClampZoom(zoom);
      var aspect = (viewportHeight > 0f && viewportWidth > 0f) ? (viewportWidth / viewportHeight) : 1f;
      float uvW;
      float uvH;
      if (aspect >= 1f)
      {
        uvH = clampedZoom;
        uvW = clampedZoom * aspect;
      }
      else
      {
        uvW = clampedZoom;
        uvH = clampedZoom / aspect;
      }

      var halfW = uvW * 0.5f;
      var halfH = uvH * 0.5f;
      var cx = ClampCenterAxis(centerUv.x, halfW);
      var cy = ClampCenterAxis(centerUv.y, halfH);

      return new Rect(cx - halfW, cy - halfH, uvW, uvH);
    }

    /// <summary>
    /// Projects a normalized map UV coordinate into local anchored position (pixels)
    /// relative to the center of the map viewport.
    /// </summary>
    public static Vector2 MapUvToLocalPos(Vector2 uv, Rect uvRect, float viewportWidth, float viewportHeight)
    {
      if (uvRect.width <= 0f || uvRect.height <= 0f)
      {
        return Vector2.zero;
      }

      var normX = (uv.x - uvRect.x) / uvRect.width;
      var normY = (uv.y - uvRect.y) / uvRect.height;
      return new Vector2(
        (normX - 0.5f) * viewportWidth,
        (normY - 0.5f) * viewportHeight);
    }

    /// <summary>
    /// Adjusts the map center UV by a screen-space pixel drag delta.
    /// </summary>
    public static Vector2 PanCenterUv(Vector2 centerUv, Vector2 dragDeltaPx, Rect uvRect, float viewportWidth, float viewportHeight)
    {
      if (viewportWidth <= 0f || viewportHeight <= 0f) return centerUv;

      var du = -(dragDeltaPx.x / viewportWidth) * uvRect.width;
      var dv = -(dragDeltaPx.y / viewportHeight) * uvRect.height;
      var halfW = uvRect.width * 0.5f;
      var halfH = uvRect.height * 0.5f;
      return new Vector2(
        ClampCenterAxis(centerUv.x + du, halfW),
        ClampCenterAxis(centerUv.y + dv, halfH));
    }

    private static float ClampCenterAxis(float value, float halfSpan)
    {
      if (halfSpan >= 0.5f) return 0.5f;
      return Mathf.Clamp(value, halfSpan, 1f - halfSpan);
    }

    public static float ClampZoom(float zoom)
    {
      if (float.IsNaN(zoom) || float.IsInfinity(zoom)) return 0.15f;
      return Mathf.Clamp(zoom, MinMapZoom, MaxMapZoom);
    }

    public static bool IsInsideViewport(Vector2 localPos, float viewportWidth, float viewportHeight, float margin = 24f)
    {
      var halfW = viewportWidth * 0.5f + margin;
      var halfH = viewportHeight * 0.5f + margin;
      return localPos.x >= -halfW && localPos.x <= halfW &&
             localPos.y >= -halfH && localPos.y <= halfH;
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
