using System;
using UnityEngine;

namespace Zolantris.ModUtils
{
  /// <summary>
  /// Shared, Inspector- and config-tunable visual & animation parameters for all
  /// EitrTransferBeam usages (crate-to-crate logistics transfers, Collector vacuum pulls,
  /// and scrapper beams).
  /// </summary>
  [Serializable]
  public class EitrTransferBeamConfig
  {
    public const float DefaultStartWidth = 1.05f;
    public const float DefaultEndWidth = 0.95f;
    public const float DefaultMidWidthMultiplier = 1.15f;
    public const float DefaultDuration = 0.85f;
    public const float DefaultVerticalOffset = EitrTransferBeamPathBuilder.DefaultVerticalOffset;
    public const int DefaultCurveSegments = 16;
    public const float DefaultJitterAmplitude = 0.10f;
    public const float DefaultJitterRefreshInterval = 0.055f;
    public const float DefaultFadeInFraction = 0.15f;
    public const float DefaultFadeOutFraction = 0.25f;

    // Geometry / LineRenderer
    public float StartWidth = DefaultStartWidth;
    public float EndWidth = DefaultEndWidth;
    public float MidWidthMultiplier = DefaultMidWidthMultiplier;
    public LineTextureMode TextureMode = LineTextureMode.Stretch;
    public float TextureTilingPerMeter = 0.65f;
    public float VerticalOffset = DefaultVerticalOffset;
    public int CurveSegments = DefaultCurveSegments;

    // Animation
    public float Duration = DefaultDuration;
    public float FadeInFraction = DefaultFadeInFraction;
    public float FadeOutFraction = DefaultFadeOutFraction;
    public float JitterAmplitude = DefaultJitterAmplitude;
    public float JitterRefreshInterval = DefaultJitterRefreshInterval;

    // Shader properties (applied via MaterialPropertyBlock)
    public Color Color = new(0.2706f, 0.1176f, 0.7490f, 0.5451f); // #451EBF8B
    public Vector2 ScrollSpeed = new(-2.2f, 0.0f);
    public float Intensity = 1.35f;
    public float Contrast = 1.45f;
    public float PulseSpeed = 0.85f;
    public float PulseWidth = 0.45f;
    public float PulseIntensity = 0.1f;
    public float EdgeFade = 0.06f;
    public float RadialSoftness = 0.65f;
    public float CoreOpacity = 1.0f;

    public static EitrTransferBeamConfig CreateDefault() => new();

    public static EitrTransferBeamConfig CreateCollectorPullPreset()
    {
      return new EitrTransferBeamConfig
      {
        StartWidth = 0.85f,
        EndWidth = 0.55f,
        MidWidthMultiplier = 1.05f,
        TextureMode = LineTextureMode.Stretch,
        TextureTilingPerMeter = 0.55f,
        VerticalOffset = 0.15f,
        CurveSegments = 14,
        Duration = 0.65f,
        JitterAmplitude = 0.12f,
        JitterRefreshInterval = 0.05f,
        Color = new Color(0.2706f, 0.1176f, 0.7490f, 0.5451f), // #451EBF8B
        ScrollSpeed = new Vector2(-2.8f, 0.0f),
        Intensity = 1.25f,
        Contrast = 1.45f,
        PulseSpeed = 0.95f,
        PulseWidth = 0.45f,
        PulseIntensity = 0.1f,
        EdgeFade = 0.06f,
        RadialSoftness = 0.65f,
        CoreOpacity = 1.0f
      };
    }

    public static EitrTransferBeamConfig CreateScrapperPreset()
    {
      return new EitrTransferBeamConfig
      {
        StartWidth = 0.44f,
        EndWidth = 0.24f,
        MidWidthMultiplier = 1.10f,
        TextureMode = LineTextureMode.Stretch,
        TextureTilingPerMeter = 0.70f,
        VerticalOffset = 0.0f,
        CurveSegments = 16,
        Duration = 0.75f,
        JitterAmplitude = 0.18f,
        JitterRefreshInterval = 0.045f,
        Color = new Color(0.42f, 0.88f, 1.0f, 0.90f),
        ScrollSpeed = new Vector2(-3.8f, 0.0f),
        Intensity = 1.55f,
        Contrast = 1.6f,
        PulseSpeed = 3.6f,
        PulseWidth = 0.28f,
        PulseIntensity = 1.9f,
        EdgeFade = 0.06f,
        RadialSoftness = 1.75f,
        CoreOpacity = 0.75f
      };
    }

    public static EitrTransferBeamConfig CreateRailPylonPreset()
    {
      return new EitrTransferBeamConfig
      {
        StartWidth = 0.85f,
        EndWidth = 0.85f,
        MidWidthMultiplier = 1.05f,
        TextureMode = LineTextureMode.Stretch,
        TextureTilingPerMeter = 0.45f,
        VerticalOffset = 0.0f,
        CurveSegments = 14,
        Duration = 1.0f,
        JitterAmplitude = 0.18f,
        JitterRefreshInterval = 0.055f,
        Color = new Color(0.22f, 0.85f, 0.95f, 0.78f),
        ScrollSpeed = new Vector2(-2.4f, 0.0f),
        Intensity = 1.55f,
        Contrast = 1.45f,
        PulseSpeed = 1.8f,
        PulseWidth = 0.30f,
        PulseIntensity = 1.15f,
        EdgeFade = 0.04f,
        RadialSoftness = 0.65f,
        CoreOpacity = 0.90f
      };
    }

    public static readonly Color DefaultPowerTransferColor = new(0.443137258f, 0.308078617f, 0.8066038f, 0.545098066f);

    /// <summary>
    /// Warm portal orange-yellow default tint for Vehicle Recall teleport channeling VFX.
    /// </summary>
    public static readonly Color DefaultRecallTeleportColor = new Color(1.0f, 0.62f, 0.14f, 0.92f);

    /// <summary>
    /// EitrTransferBeam preset for Vehicle Recall teleport channeling animations.
    /// Uses a smooth, continuous electrical glow and warm portal orange-yellow tint without rapid flickering.
    /// </summary>
    public static EitrTransferBeamConfig CreateRecallTeleportPreset()
    {
      return new EitrTransferBeamConfig
      {
        StartWidth = 0.58f,
        EndWidth = 0.58f,
        MidWidthMultiplier = 1.05f,
        TextureMode = LineTextureMode.Stretch,
        TextureTilingPerMeter = 0.65f,
        VerticalOffset = 0.0f,
        CurveSegments = 16,
        Duration = 1.0f,
        FadeInFraction = 0.15f,
        FadeOutFraction = 0.25f,
        JitterAmplitude = 0.08f,
        JitterRefreshInterval = 0.08f,
        Color = DefaultRecallTeleportColor,
        ScrollSpeed = new Vector2(-1.1f, 0.0f),
        Intensity = 2.4f,
        Contrast = 1.15f,
        PulseSpeed = 0.65f,
        PulseWidth = 0.45f,
        PulseIntensity = 0.25f,
        EdgeFade = 0.0f,
        RadialSoftness = 0.55f,
        CoreOpacity = 1.0f
      };
    }

    /// <summary>
    /// Eitr-tinted EitrTransferBeam preset for power sent from a storage bank into a vehicle or charge plate.
    /// </summary>
    public static EitrTransferBeamConfig CreatePowerChargePreset()
    {
      return new EitrTransferBeamConfig
      {
        StartWidth = 0.48f,
        EndWidth = 0.43f,
        MidWidthMultiplier = 0.57f,
        TextureMode = LineTextureMode.Tile,
        TextureTilingPerMeter = 0.65f,
        VerticalOffset = 0.25f,
        CurveSegments = 16,
        Duration = 0.85f,
        FadeInFraction = 0.15f,
        FadeOutFraction = 0.25f,
        JitterAmplitude = 0.1f,
        JitterRefreshInterval = 0.055f,
        Color = DefaultPowerTransferColor,
        ScrollSpeed = new Vector2(-2.2f, 0.0f),
        Intensity = 2.8f,
        Contrast = 1.15f,
        PulseSpeed = 2.4f,
        PulseWidth = 0.35f,
        PulseIntensity = 0.1f,
        EdgeFade = 0.06f,
        RadialSoftness = 0.55f,
        CoreOpacity = 1.0f
      };
    }

    /// <summary>
    /// EitrTransferBeam preset for power drained or exported from a vehicle or drain plate.
    /// Defaults to the same color as <see cref="CreatePowerChargePreset"/> and can be customized via BepInEx config.
    /// </summary>
    public static EitrTransferBeamConfig CreatePowerDrainPreset()
    {
      return new EitrTransferBeamConfig
      {
        StartWidth = 0.32f,
        EndWidth = 0.20f,
        MidWidthMultiplier = 1.08f,
        TextureMode = LineTextureMode.Stretch,
        TextureTilingPerMeter = 0.65f,
        VerticalOffset = 0.65f,
        CurveSegments = 16,
        Duration = 0.90f,
        FadeInFraction = 0.12f,
        FadeOutFraction = 0.25f,
        JitterAmplitude = 0.14f,
        JitterRefreshInterval = 0.05f,
        Color = DefaultPowerTransferColor,
        ScrollSpeed = new Vector2(-3.0f, 0.0f),
        Intensity = 1.65f,
        Contrast = 1.50f,
        PulseSpeed = 3.0f,
        PulseWidth = 0.30f,
        PulseIntensity = 1.65f,
        EdgeFade = 0.0f,
        RadialSoftness = 1.70f,
        CoreOpacity = 0.78f
      };
    }

    public EitrTransferBeamConfig Clone()
    {
      return new EitrTransferBeamConfig
      {
        StartWidth = StartWidth,
        EndWidth = EndWidth,
        MidWidthMultiplier = MidWidthMultiplier,
        TextureMode = TextureMode,
        TextureTilingPerMeter = TextureTilingPerMeter,
        VerticalOffset = VerticalOffset,
        CurveSegments = CurveSegments,
        Duration = Duration,
        FadeInFraction = FadeInFraction,
        FadeOutFraction = FadeOutFraction,
        JitterAmplitude = JitterAmplitude,
        JitterRefreshInterval = JitterRefreshInterval,
        Color = Color,
        ScrollSpeed = ScrollSpeed,
        Intensity = Intensity,
        Contrast = Contrast,
        PulseSpeed = PulseSpeed,
        PulseWidth = PulseWidth,
        PulseIntensity = PulseIntensity,
        EdgeFade = EdgeFade,
        RadialSoftness = RadialSoftness,
        CoreOpacity = CoreOpacity
      };
    }

    public void Sanitize()
    {
      StartWidth = SanitizeRange(StartWidth, 0.02f, 3.0f, DefaultStartWidth);
      EndWidth = SanitizeRange(EndWidth, 0.02f, 3.0f, DefaultEndWidth);
      MidWidthMultiplier = SanitizeRange(MidWidthMultiplier, 0.25f, 3.0f, DefaultMidWidthMultiplier);
      TextureTilingPerMeter = SanitizeRange(TextureTilingPerMeter, 0.05f, 10.0f, 0.65f);
      VerticalOffset = SanitizeRange(VerticalOffset, 0f, 5.0f, DefaultVerticalOffset);
      CurveSegments = Mathf.Clamp(CurveSegments, 4, 48);

      Duration = SanitizeRange(Duration, 0.05f, 30.0f, DefaultDuration);
      FadeInFraction = SanitizeRange(FadeInFraction, 0f, 0.5f, DefaultFadeInFraction);
      FadeOutFraction = SanitizeRange(FadeOutFraction, 0f, 0.5f, DefaultFadeOutFraction);
      JitterAmplitude = SanitizeRange(JitterAmplitude, 0f, 2.0f, DefaultJitterAmplitude);
      JitterRefreshInterval = SanitizeRange(JitterRefreshInterval, 0.01f, 1.0f, DefaultJitterRefreshInterval);

      ScrollSpeed = new Vector2(
        SanitizeRange(ScrollSpeed.x, -30f, 30f, -2.8f),
        SanitizeRange(ScrollSpeed.y, -30f, 30f, 0f));
      Intensity = SanitizeRange(Intensity, 0f, 10f, 1.45f);
      Contrast = SanitizeRange(Contrast, 0.2f, 5f, 1.65f);
      PulseSpeed = SanitizeRange(PulseSpeed, 0f, 15f, 2.8f);
      PulseWidth = SanitizeRange(PulseWidth, 0.05f, 1f, 0.32f);
      PulseIntensity = SanitizeRange(PulseIntensity, 0f, 5f, 1.65f);
      EdgeFade = SanitizeRange(EdgeFade, 0f, 0.25f, 0.08f);
      RadialSoftness = SanitizeRange(RadialSoftness, 0.2f, 6f, 0.55f);
      CoreOpacity = SanitizeRange(CoreOpacity, 0.05f, 1f, 1.0f);

      if (Color.r <= 0.001f && Color.g <= 0.001f && Color.b <= 0.001f && Color.a <= 0.001f)
      {
        Color = new Color(0.2706f, 0.1176f, 0.7490f, 0.5451f);
      }
    }

    public float EvaluateFade(float normalizedTime)
    {
      var t = Mathf.Clamp01(float.IsNaN(normalizedTime) ? 0f : normalizedTime);
      var fadeIn = SanitizeRange(FadeInFraction, 0f, 0.5f, DefaultFadeInFraction);
      var fadeOut = SanitizeRange(FadeOutFraction, 0f, 0.5f, DefaultFadeOutFraction);

      if (fadeIn > 0.0001f && t < fadeIn)
      {
        return Mathf.Clamp01(t / fadeIn);
      }

      if (fadeOut > 0.0001f && t > 1f - fadeOut)
      {
        return Mathf.Clamp01((1f - t) / fadeOut);
      }

      return 1f;
    }

    public void GetWidthProfile(out float start, out float mid, out float end)
    {
      start = SanitizeRange(StartWidth, 0.02f, 3.0f, DefaultStartWidth);
      end = SanitizeRange(EndWidth, 0.02f, 3.0f, DefaultEndWidth);
      var midMult = SanitizeRange(MidWidthMultiplier, 0.25f, 3.0f, DefaultMidWidthMultiplier);
      mid = (start + end) * 0.5f * midMult;
    }

    private static float SanitizeRange(float value, float min, float max, float fallback)
    {
      if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
      return Mathf.Clamp(value, min, max);
    }
  }
}
