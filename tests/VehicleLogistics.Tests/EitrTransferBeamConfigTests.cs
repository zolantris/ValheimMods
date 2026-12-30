using NUnit.Framework;
using UnityEngine;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Logistics
{
  [TestFixture]
  public class EitrTransferBeamConfigTests
  {
    [Test]
    public void CreateDefault_AndPresets_HaveLargerSoftBeamDefaults()
    {
      var def = EitrTransferBeamConfig.CreateDefault();
      var collector = EitrTransferBeamConfig.CreateCollectorPullPreset();
      var scrapper = EitrTransferBeamConfig.CreateScrapperPreset();
      var railPylon = EitrTransferBeamConfig.CreateRailPylonPreset();
      var recall = EitrTransferBeamConfig.CreateRecallTeleportPreset();
      var powerCharge = EitrTransferBeamConfig.CreatePowerChargePreset();
      var powerDrain = EitrTransferBeamConfig.CreatePowerDrainPreset();

      Assert.That(def.StartWidth, Is.GreaterThanOrEqualTo(0.8f));
      Assert.That(def.RadialSoftness, Is.GreaterThanOrEqualTo(0.2f));
      Assert.That(def.CoreOpacity, Is.LessThanOrEqualTo(1.0f));
      Assert.That(collector.StartWidth, Is.GreaterThan(collector.EndWidth));
      Assert.That(scrapper.JitterAmplitude, Is.GreaterThan(def.JitterAmplitude));
      Assert.That(railPylon.StartWidth, Is.EqualTo(railPylon.EndWidth));
      Assert.That(railPylon.TextureMode, Is.EqualTo(LineTextureMode.Stretch));
      Assert.That(railPylon.TextureTilingPerMeter, Is.GreaterThan(0f));
      Assert.That(railPylon.PulseSpeed, Is.GreaterThan(0f));
      Assert.That(railPylon.VerticalOffset, Is.EqualTo(0f));
      Assert.That(recall.StartWidth, Is.EqualTo(recall.EndWidth));
      Assert.That(recall.Intensity, Is.GreaterThanOrEqualTo(2.0f));
      Assert.That(recall.CoreOpacity, Is.EqualTo(1.0f));
      Assert.That(powerCharge.Intensity, Is.GreaterThan(1.0f));
      Assert.That(def.ScrollSpeed.y, Is.EqualTo(0f));
      Assert.That(collector.ScrollSpeed.y, Is.EqualTo(0f));
      Assert.That(scrapper.ScrollSpeed.y, Is.EqualTo(0f));
      Assert.That(railPylon.ScrollSpeed.y, Is.EqualTo(0f));
      Assert.That(recall.ScrollSpeed.y, Is.EqualTo(0f));
      Assert.That(powerCharge.ScrollSpeed.y, Is.EqualTo(0f));
      Assert.That(powerDrain.ScrollSpeed.y, Is.EqualTo(0f));
      Assert.That(powerDrain.Color, Is.EqualTo(EitrTransferBeamConfig.DefaultPowerTransferColor));
    }

    [Test]
    public void Clone_CreatesIndependentCopy()
    {
      var original = EitrTransferBeamConfig.CreateDefault();
      original.StartWidth = 0.75f;
      original.RadialSoftness = 2.5f;

      var copy = original.Clone();
      copy.StartWidth = 0.25f;

      Assert.That(original.StartWidth, Is.EqualTo(0.75f));
      Assert.That(copy.StartWidth, Is.EqualTo(0.25f));
      Assert.That(copy.RadialSoftness, Is.EqualTo(2.5f));
    }

    [Test]
    public void Sanitize_ClampsOutOfRangeAndNaNValues()
    {
      var cfg = new EitrTransferBeamConfig
      {
        StartWidth = float.NaN,
        EndWidth = 999f,
        MidWidthMultiplier = float.PositiveInfinity,
        TextureTilingPerMeter = -5f,
        VerticalOffset = 50f,
        CurveSegments = 2,
        Duration = 0f,
        FadeInFraction = 2f,
        FadeOutFraction = -1f,
        JitterAmplitude = float.NegativeInfinity,
        JitterRefreshInterval = 0f,
        ScrollSpeed = new Vector2(float.NaN, 100f),
        Intensity = -3f,
        Contrast = 99f,
        PulseSpeed = -1f,
        PulseWidth = 0f,
        PulseIntensity = 99f,
        EdgeFade = 5f,
        RadialSoftness = 0f,
        CoreOpacity = 5f,
        Color = new Color(0f, 0f, 0f, 0f)
      };

      cfg.Sanitize();

      Assert.That(cfg.Color.a, Is.GreaterThan(0.5f));

      Assert.That(cfg.StartWidth, Is.EqualTo(EitrTransferBeamConfig.DefaultStartWidth));
      Assert.That(cfg.EndWidth, Is.EqualTo(3.0f));
      Assert.That(cfg.MidWidthMultiplier, Is.EqualTo(EitrTransferBeamConfig.DefaultMidWidthMultiplier));
      Assert.That(cfg.TextureTilingPerMeter, Is.EqualTo(0.05f));
      Assert.That(cfg.VerticalOffset, Is.EqualTo(5.0f));
      Assert.That(cfg.CurveSegments, Is.EqualTo(4));
      Assert.That(cfg.Duration, Is.EqualTo(0.05f));
      Assert.That(cfg.FadeInFraction, Is.EqualTo(0.5f));
      Assert.That(cfg.FadeOutFraction, Is.EqualTo(0f));
      Assert.That(cfg.JitterAmplitude, Is.EqualTo(EitrTransferBeamConfig.DefaultJitterAmplitude));
      Assert.That(cfg.JitterRefreshInterval, Is.EqualTo(0.01f));
      Assert.That(cfg.ScrollSpeed.x, Is.EqualTo(-2.8f).Within(0.001f));
      Assert.That(cfg.ScrollSpeed.y, Is.EqualTo(30f));
      Assert.That(cfg.Intensity, Is.EqualTo(0f));
      Assert.That(cfg.Contrast, Is.EqualTo(5f));
      Assert.That(cfg.PulseSpeed, Is.EqualTo(0f));
      Assert.That(cfg.PulseWidth, Is.EqualTo(0.05f));
      Assert.That(cfg.PulseIntensity, Is.EqualTo(5f));
      Assert.That(cfg.EdgeFade, Is.EqualTo(0.25f));
      Assert.That(cfg.RadialSoftness, Is.EqualTo(0.2f));
      Assert.That(cfg.CoreOpacity, Is.EqualTo(1f));

      cfg.ScrollSpeed = new Vector2(float.NaN, float.NaN);
      cfg.Sanitize();
      Assert.That(cfg.ScrollSpeed.x, Is.EqualTo(-2.8f).Within(0.001f));
      Assert.That(cfg.ScrollSpeed.y, Is.EqualTo(0f));
    }

    [Test]
    public void EvaluateFade_AndBuildWidthCurve_ProduceExpectedValues()
    {
      var cfg = EitrTransferBeamConfig.CreateDefault();
      cfg.FadeInFraction = 0.2f;
      cfg.FadeOutFraction = 0.25f;

      Assert.That(cfg.EvaluateFade(0f), Is.EqualTo(0f).Within(0.001f));
      Assert.That(cfg.EvaluateFade(0.1f), Is.EqualTo(0.5f).Within(0.001f));
      Assert.That(cfg.EvaluateFade(0.5f), Is.EqualTo(1f).Within(0.001f));
      Assert.That(cfg.EvaluateFade(0.875f), Is.EqualTo(0.5f).Within(0.001f));
      Assert.That(cfg.EvaluateFade(1f), Is.EqualTo(0f).Within(0.001f));
      Assert.That(cfg.EvaluateFade(float.NaN), Is.EqualTo(0f).Within(0.001f));

      cfg.GetWidthProfile(out var startW, out var midW, out var endW);
      Assert.That(startW, Is.EqualTo(cfg.StartWidth).Within(0.01f));
      Assert.That(endW, Is.EqualTo(cfg.EndWidth).Within(0.01f));
      Assert.That(midW, Is.EqualTo((cfg.StartWidth + cfg.EndWidth) * 0.5f * cfg.MidWidthMultiplier).Within(0.01f));
    }
  }
}
