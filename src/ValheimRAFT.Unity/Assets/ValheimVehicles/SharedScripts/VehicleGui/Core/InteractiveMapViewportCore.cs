// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.VehicleGui
{
  /// <summary>
  /// Pure C# 9.0 projection, panning, zooming, and fit-view math shared across dedicated
  /// uGUI interactive world-map overlays (Rail Network Map, Vehicle Recall Map, etc.).
  /// </summary>
  public static class InteractiveMapViewportCore
  {
    public const float MinMapZoom = 0.0001f;
    public const float MapEdgePaddingUv = 0.08f;
    public const float MaxMapZoom = 1.0f + MapEdgePaddingUv * 2f;
    public const float DefaultFallbackZoom = 0.15f;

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
    public static Vector2 PanCenterUv(
      Vector2 centerUv,
      Vector2 dragDeltaPx,
      Rect uvRect,
      float viewportWidth,
      float viewportHeight)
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

    public static float ClampZoom(float zoom)
    {
      if (float.IsNaN(zoom) || float.IsInfinity(zoom)) return DefaultFallbackZoom;
      return Mathf.Clamp(zoom, MinMapZoom, MaxMapZoom);
    }

    public static bool IsInsideViewport(
      Vector2 localPos,
      float viewportWidth,
      float viewportHeight,
      float margin = 24f)
    {
      var halfW = viewportWidth * 0.5f + margin;
      var halfH = viewportHeight * 0.5f + margin;
      return localPos.x >= -halfW && localPos.x <= halfW &&
             localPos.y >= -halfH && localPos.y <= halfH;
    }

    /// <summary>
    /// Computes a center UV and aspect-preserving zoom factor that comfortably frames
    /// all valid world positions inside the given viewport.
    /// </summary>
    public static void ComputeFitView(
      IReadOnlyList<Vector3>? worldPositions,
      int textureSize,
      float pixelSize,
      float viewportWidth,
      float viewportHeight,
      Vector3 fallbackCenter,
      float defaultZoom,
      float minFitZoom,
      float paddingFactor,
      out Vector2 centerUv,
      out float zoom)
    {
      var safeDefaultZoom = ClampZoom(defaultZoom);
      var safeMinFitZoom = ClampZoom(minFitZoom);
      var safePadding = paddingFactor > 1f && !float.IsNaN(paddingFactor) && !float.IsInfinity(paddingFactor)
        ? paddingFactor
        : 1.0f;

      var minU = float.MaxValue;
      var maxU = float.MinValue;
      var minV = float.MaxValue;
      var maxV = float.MinValue;
      var validCount = 0;

      if (worldPositions != null)
      {
        for (var i = 0; i < worldPositions.Count; i++)
        {
          var pos = worldPositions[i];
          if (float.IsNaN(pos.x) || float.IsInfinity(pos.x) ||
              float.IsNaN(pos.z) || float.IsInfinity(pos.z))
          {
            continue;
          }

          var uv = WorldToMapUv(pos, textureSize, pixelSize);
          if (uv.x < minU) minU = uv.x;
          if (uv.x > maxU) maxU = uv.x;
          if (uv.y < minV) minV = uv.y;
          if (uv.y > maxV) maxV = uv.y;
          validCount++;
        }
      }

      if (validCount == 0)
      {
        centerUv = WorldToMapUv(fallbackCenter, textureSize, pixelSize);
        zoom = safeDefaultZoom;
        return;
      }

      if (validCount == 1)
      {
        centerUv = new Vector2(minU, minV);
        zoom = safeDefaultZoom;
        return;
      }

      centerUv = new Vector2((minU + maxU) * 0.5f, (minV + maxV) * 0.5f);
      var spanU = (maxU - minU) * safePadding;
      var spanV = (maxV - minV) * safePadding;

      var aspect = (viewportHeight > 0f && viewportWidth > 0f) ? (viewportWidth / viewportHeight) : 1f;
      var requiredZoom = aspect >= 1f
        ? Mathf.Max(spanV, spanU / aspect)
        : Mathf.Max(spanU, spanV * aspect);

      zoom = ClampZoom(Mathf.Clamp(requiredZoom, safeMinFitZoom, MaxMapZoom));
    }

    private static float ClampCenterAxis(float value, float halfSpan)
    {
      if (halfSpan >= 0.5f) return 0.5f;
      return Mathf.Clamp(value, halfSpan, 1f - halfSpan);
    }
  }
}
