// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using PowerSystem.Enums;
using UnityEngine;

namespace PowerSystem.SharedScripts
{
  /// <summary>
  /// Computed per-frame visual parameters pushed to the shield renderer via <see cref="MaterialPropertyBlock"/>.
  /// </summary>
  public struct PowerShieldVisualParameters
  {
    public Color TintColor;
    public float CrackIntensity;
    public float DistortionStrength;
    public float AdaptiveTileScale;
    public float Opacity;
    public Vector3 HitPoint;
    public float NormalizedHealth;
  }

  /// <summary>
  /// Pure C# visual calculations for PowerSystem shields:
  /// - Blue -&gt; Amber -&gt; Red health tint
  /// - Progressive crack intensity as integrity drops
  /// - Hit impact distortion decay at impact point
  /// - Adaptive pattern tiling across small (4x4) and large (dome / convex hull) shields
  /// </summary>
  public static class PowerShieldVisualCore
  {
    public static readonly Color HealthyColor = new Color(0.18f, 0.68f, 1.0f, 0.62f);
    public static readonly Color MidHealthColor = new Color(1.0f, 0.78f, 0.18f, 0.68f);
    public static readonly Color CriticalColor = new Color(1.0f, 0.16f, 0.12f, 0.78f);

    public const float DefaultRippleDurationSeconds = 0.75f;
    public const float CrackStartHealthThreshold = 0.75f;

    public static Color ComputeHealthColor(float normalizedHealth)
    {
      var h = Clamp01Safe(normalizedHealth);
      if (h >= 0.5f)
      {
        var t = (h - 0.5f) * 2f;
        return Color.Lerp(MidHealthColor, HealthyColor, t);
      }
      else
      {
        var t = h * 2f;
        return Color.Lerp(CriticalColor, MidHealthColor, t);
      }
    }

    public static float ComputeCrackIntensity(float normalizedHealth)
    {
      var h = Clamp01Safe(normalizedHealth);
      if (h >= CrackStartHealthThreshold) return 0f;
      return Mathf.Clamp01((CrackStartHealthThreshold - h) / CrackStartHealthThreshold);
    }

    public static float ComputeDistortionStrength(float nowTime, float lastHitTime, float rippleDuration = DefaultRippleDurationSeconds)
    {
      if (float.IsNaN(nowTime) || float.IsNaN(lastHitTime) || float.IsInfinity(nowTime) || float.IsInfinity(lastHitTime))
      {
        return 0f;
      }

      var duration = float.IsNaN(rippleDuration) || float.IsInfinity(rippleDuration) || rippleDuration <= 0.01f
        ? DefaultRippleDurationSeconds
        : rippleDuration;

      var elapsed = nowTime - lastHitTime;
      if (elapsed < 0f || elapsed >= duration) return 0f;

      var progress = elapsed / duration;
      return (1f - progress) * (1f - progress);
    }

    /// <summary>
    /// Computes world-space pattern tiling density so small 4x4 shields, 8x8 panels, large domes,
    /// and huge convex hulls all maintain crisp, well-proportioned energy grid and crack features.
    /// </summary>
    public static float ComputeAdaptiveTileScale(
      PowerShieldType shieldType,
      float radius,
      float width,
      float height,
      float boundsExtent)
    {
      float characteristicSize;
      switch (shieldType)
      {
        case PowerShieldType.Rectangle4x4:
        case PowerShieldType.Rectangle8x8:
          characteristicSize = Mathf.Max(1f, Mathf.Sqrt(Mathf.Max(1f, width) * Mathf.Max(1f, height)));
          break;
        case PowerShieldType.Custom:
          characteristicSize = Mathf.Max(2f, boundsExtent * 2f);
          break;
        case PowerShieldType.Dome:
        default:
          characteristicSize = Mathf.Max(2f, radius * 2f);
          break;
      }

      if (float.IsNaN(characteristicSize) || float.IsInfinity(characteristicSize))
      {
        characteristicSize = 8f;
      }

      // Logarithmic adaptation keeps grid cells readable on tiny 4m panels and prevents moire on 60m domes.
      var normalized = Mathf.Log(Mathf.Max(2f, characteristicSize), 2f);
      return Mathf.Clamp(2.2f / Mathf.Max(1f, normalized * 0.5f), 0.25f, 1.5f);
    }

    public static PowerShieldVisualParameters Evaluate(
      PowerShieldType shieldType,
      float normalizedHealth,
      float nowTime,
      float lastHitTime,
      Vector3 lastHitPoint,
      float radius,
      float width,
      float height,
      float boundsExtent,
      float rippleDuration = DefaultRippleDurationSeconds)
    {
      var h = Clamp01Safe(normalizedHealth);
      var color = ComputeHealthColor(h);
      var cracks = ComputeCrackIntensity(h);
      var distortion = ComputeDistortionStrength(nowTime, lastHitTime, rippleDuration);
      var tileScale = ComputeAdaptiveTileScale(shieldType, radius, width, height, boundsExtent);
      var opacity = Mathf.Clamp(color.a + distortion * 0.2f + cracks * 0.1f, 0.2f, 0.95f);

      return new PowerShieldVisualParameters
      {
        TintColor = color,
        CrackIntensity = cracks,
        DistortionStrength = distortion,
        AdaptiveTileScale = tileScale,
        Opacity = opacity,
        HitPoint = lastHitPoint,
        NormalizedHealth = h
      };
    }

    private static float Clamp01Safe(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
      return Mathf.Clamp01(value);
    }
  }
}
