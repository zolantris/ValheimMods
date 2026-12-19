using System;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure C# color palette, selection, and label formatting logic for the Water Mask Configurator.
/// </summary>
public static class WaterMaskConfiguratorCore
{
  private const float GoldenRatioConjugate = 0.61803398875f;
  private const float DefaultSaturation = 0.78f;
  private const float DefaultValue = 0.95f;

  /// <summary>
  /// Returns a deterministic, visually distinct color for a 0-based mask index.
  /// </summary>
  public static Color GetMaskColor(int zeroBasedIndex, float alpha = 0.35f)
  {
    var safeIndex = zeroBasedIndex < 0 ? 0 : zeroBasedIndex;
    var safeAlpha = float.IsNaN(alpha) || float.IsInfinity(alpha)
      ? 0.35f
      : Mathf.Clamp01(alpha);

    var hue = (0.55f + safeIndex * GoldenRatioConjugate) % 1f;
    var rgb = Color.HSVToRGB(hue, DefaultSaturation, DefaultValue);
    return new Color(rgb.r, rgb.g, rgb.b, safeAlpha);
  }

  public static Color GetMaskSwatchColor(int zeroBasedIndex)
  {
    return GetMaskColor(zeroBasedIndex, alpha: 1f);
  }

  public static int SelectInitialMaskIndex(int maskCount, int currentMaskIndex)
  {
    if (maskCount <= 0)
    {
      return -1;
    }

    if (currentMaskIndex >= 0 && currentMaskIndex < maskCount)
    {
      return currentMaskIndex;
    }

    return 0;
  }

  public static string FormatMaskDisplayName(int oneBasedIndex, bool isCurrentMask)
  {
    var safeIndex = Math.Max(1, oneBasedIndex);
    return isCurrentMask
      ? $"Mask #{safeIndex} (Current)"
      : $"Mask #{safeIndex}";
  }

  public static string FormatShortModeLabel(WaterZoneMode mode)
  {
    return mode == WaterZoneMode.WaterZoneOnly ? "Water Zone Only" : "Hide Water";
  }

  public static string FormatMaskRowLabel(
    int oneBasedIndex,
    WaterZoneMode mode,
    float distanceMeters,
    bool isCurrentMask)
  {
    var safeIndex = Math.Max(1, oneBasedIndex);
    var modeText = FormatShortModeLabel(mode);
    if (isCurrentMask)
    {
      return $"Mask #{safeIndex} [You are here] - {modeText}";
    }

    var safeDistance = float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters) || distanceMeters < 0f
      ? 0f
      : distanceMeters;
    return $"Mask #{safeIndex} ({safeDistance:0.0}m) - {modeText}";
  }

  public const float DefaultOverlayAlpha = 0.22f;
  public const float OverlayScaleEpsilonStep = 0.003f;

  /// <summary>
  /// Returns a tiny per-mask scale multiplier so coplanar edit overlays never Z-fight.
  /// </summary>
  public static float ComputeOverlayScaleOffset(int oneBasedIndex)
  {
    var safeIndex = Math.Max(1, oneBasedIndex);
    return 1f + (safeIndex - 1) * OverlayScaleEpsilonStep;
  }

  public static string FormatFloatingLabel(int oneBasedIndex, WaterZoneMode mode, bool isCurrentMask)
  {
    var name = FormatMaskDisplayName(oneBasedIndex, isCurrentMask);
    var modeText = FormatShortModeLabel(mode);
    return $"{name}\n{modeText}";
  }

  /// <summary>
  /// Human-readable labels matching the 8 corner indices returned by
  /// <see cref="ComputeColliderCornerLocalPositions"/>.
  /// </summary>
  public static readonly string[] CornerSnapPointLabels =
  [
    "Bottom Back Left",
    "Bottom Back Right",
    "Top Back Left",
    "Top Back Right",
    "Bottom Front Left",
    "Bottom Front Right",
    "Top Front Left",
    "Top Front Right"
  ];

  /// <summary>
  /// Computes the 8 local-space corner positions for a BoxCollider's center and size.
  /// Using local-space coordinates ensures snap points always scale cleanly with both
  /// BoxCollider.size and Transform.localScale.
  /// </summary>
  public static Vector3[] ComputeColliderCornerLocalPositions(Vector3 colliderCenter, Vector3 colliderSize)
  {
    var halfX = Mathf.Abs(colliderSize.x) * 0.5f;
    var halfY = Mathf.Abs(colliderSize.y) * 0.5f;
    var halfZ = Mathf.Abs(colliderSize.z) * 0.5f;

    return
    [
      colliderCenter + new Vector3(-halfX, -halfY, -halfZ),
      colliderCenter + new Vector3(halfX, -halfY, -halfZ),
      colliderCenter + new Vector3(-halfX, halfY, -halfZ),
      colliderCenter + new Vector3(halfX, halfY, -halfZ),
      colliderCenter + new Vector3(-halfX, -halfY, halfZ),
      colliderCenter + new Vector3(halfX, -halfY, halfZ),
      colliderCenter + new Vector3(-halfX, halfY, halfZ),
      colliderCenter + new Vector3(halfX, halfY, halfZ)
    ];
  }
}
