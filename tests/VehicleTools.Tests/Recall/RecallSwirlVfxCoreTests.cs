using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Recall;

namespace VehicleTools.Tests.Recall;

[TestFixture]
public class RecallSwirlVfxCoreTests
{
  [Test]
  public void FillSwirlVertices_WritesOrbitalRingWithoutAllocation()
  {
    var buffer = new Vector3[32];
    var count = RecallSwirlVfxCore.FillSwirlVertices(buffer, Vector3.zero, 1.05f, 0.5f, 0.5f);
    Assert.That(count, Is.EqualTo(32));

    var firstDist = Mathf.Sqrt(buffer[0].x * buffer[0].x + buffer[0].z * buffer[0].z);
    Assert.That(firstDist, Is.EqualTo(1.05f).Within(0.001f));
    Assert.That(RecallSwirlVfxCore.FillSwirlVertices(null, Vector3.zero, 1f, 0f, 0f), Is.EqualTo(0));
    Assert.That(RecallSwirlVfxCore.FillSwirlVertices(new Vector3[2], Vector3.zero, 1f, 0f, 0f), Is.EqualTo(0));
  }

  [Test]
  public void PortSwirlConstants_AreCompactAndOrdered_AndGenerateVerticesAroundPortCenter()
  {
    Assert.That(RecallSwirlVfxCore.DefaultPortRadius, Is.GreaterThan(0f));
    Assert.That(RecallSwirlVfxCore.DefaultPortRadius, Is.LessThan(RecallSwirlVfxCore.DefaultRadius));
    Assert.That(RecallSwirlVfxCore.DefaultPortBaseHeight, Is.LessThan(0f));
    Assert.That(RecallSwirlVfxCore.DefaultPortMaxHeight, Is.GreaterThan(0f));
    Assert.That(RecallSwirlVfxCore.DefaultPortWaveAmplitude, Is.GreaterThan(0f));
    Assert.That(RecallSwirlVfxCore.DefaultPortLineWidth, Is.GreaterThan(0f));
    Assert.That(RecallSwirlVfxCore.DefaultPortLineWidth, Is.LessThan(RecallSwirlVfxCore.DefaultPlayerLineWidth));

    var portCenter = new Vector3(12f, 3.5f, -4f);
    var buffer = new Vector3[40];
    var count = RecallSwirlVfxCore.FillSwirlVertices(
      buffer,
      portCenter,
      RecallSwirlVfxCore.DefaultPortRadius,
      elapsedSeconds: 0.35f,
      progress01: 0.5f,
      baseHeight: RecallSwirlVfxCore.DefaultPortBaseHeight,
      maxHeight: RecallSwirlVfxCore.DefaultPortMaxHeight,
      waveAmplitude: RecallSwirlVfxCore.DefaultPortWaveAmplitude);

    Assert.That(count, Is.EqualTo(40));
    for (var i = 0; i < count; i++)
    {
      var dx = buffer[i].x - portCenter.x;
      var dz = buffer[i].z - portCenter.z;
      var horizDist = Mathf.Sqrt(dx * dx + dz * dz);
      Assert.That(horizDist, Is.EqualTo(RecallSwirlVfxCore.DefaultPortRadius).Within(0.001f));
      Assert.That(Mathf.Abs(buffer[i].y - portCenter.y), Is.LessThanOrEqualTo(0.25f));
    }
  }

  [Test]
  public void ComputeFadeAlpha_FadesInAndOut()
  {
    Assert.That(RecallSwirlVfxCore.ComputeFadeAlpha(0f, 1f), Is.EqualTo(0f));
    Assert.That(RecallSwirlVfxCore.ComputeFadeAlpha(0.5f, 1f), Is.EqualTo(1f).Within(0.001f));
    Assert.That(RecallSwirlVfxCore.ComputeFadeAlpha(1.0f, 1f), Is.EqualTo(0f));
    Assert.That(RecallSwirlVfxCore.ComputeFadeAlpha(0.9f, 1f, 0.15f, 0.25f), Is.EqualTo(0.4f).Within(0.001f));
  }

  [Test]
  public void FillHelixSpiralVertices_GeneratesAscendingStrandAndHandlesInvalidInputs()
  {
    var buffer = new Vector3[24];
    var count = RecallSwirlVfxCore.FillHelixSpiralVertices(buffer, Vector3.zero, 0.95f, 0.5f, 0.25f, out var alpha);
    Assert.That(count, Is.EqualTo(24));
    Assert.That(alpha, Is.GreaterThan(0f));
    Assert.That(buffer[23].y, Is.GreaterThan(buffer[0].y));

    Assert.That(RecallSwirlVfxCore.FillHelixSpiralVertices(null, Vector3.zero, 1f, 0f, 0f, out _), Is.EqualTo(0));
    Assert.That(RecallSwirlVfxCore.FillHelixSpiralVertices(new Vector3[2], Vector3.zero, 1f, 0f, 0f, out _), Is.EqualTo(0));
    Assert.That(RecallSwirlVfxCore.FillHelixSpiralVertices(buffer, Vector3.zero, float.NaN, float.NaN, float.NaN, out _, turns: float.NaN), Is.EqualTo(24));
  }

  [Test]
  public void FillLightningPillarVertices_GeneratesVerticalArcAndHandlesInvalidInputs()
  {
    var buffer = new Vector3[24];
    var count = RecallSwirlVfxCore.FillLightningPillarVertices(buffer, Vector3.zero, 0.95f, 0.5f, 0.5f, out var alpha);
    Assert.That(count, Is.EqualTo(24));
    Assert.That(alpha, Is.GreaterThan(0f));
    Assert.That(buffer[23].y, Is.GreaterThan(buffer[0].y));

    Assert.That(RecallSwirlVfxCore.FillLightningPillarVertices(null, Vector3.zero, 1f, 0f, 0f, out _), Is.EqualTo(0));
    Assert.That(RecallSwirlVfxCore.FillLightningPillarVertices(new Vector3[2], Vector3.zero, 1f, 0f, 0f, out _), Is.EqualTo(0));
    Assert.That(RecallSwirlVfxCore.FillLightningPillarVertices(buffer, Vector3.zero, float.NaN, float.NaN, float.NaN, out _), Is.EqualTo(24));
  }

  [Test]
  public void FillTeleportAnimationVertices_DispatchesAllAnimationSets()
  {
    var buffer = new Vector3[36];

    var risingCount = RecallSwirlVfxCore.FillTeleportAnimationVertices(
      RecallTeleportAnimationSet.RisingRings, buffer, Vector3.zero, 0.95f, 0.4f, 0.5f, 0.25f, out var risingAlpha, out var risingLoop);
    Assert.That(risingCount, Is.EqualTo(36));
    Assert.That(risingLoop, Is.True);
    Assert.That(risingAlpha, Is.GreaterThan(0f));

    var helixCount = RecallSwirlVfxCore.FillTeleportAnimationVertices(
      RecallTeleportAnimationSet.HelixSpiral, buffer, Vector3.zero, 0.95f, 0.4f, 0.5f, 0.25f, out var helixAlpha, out var helixLoop);
    Assert.That(helixCount, Is.EqualTo(36));
    Assert.That(helixLoop, Is.False);
    Assert.That(helixAlpha, Is.GreaterThan(0f));

    var pillarCount = RecallSwirlVfxCore.FillTeleportAnimationVertices(
      RecallTeleportAnimationSet.LightningPillar, buffer, Vector3.zero, 0.95f, 0.4f, 0.5f, 0.25f, out var pillarAlpha, out var pillarLoop);
    Assert.That(pillarCount, Is.EqualTo(36));
    Assert.That(pillarLoop, Is.False);
    Assert.That(pillarAlpha, Is.GreaterThan(0f));

    var swirlCount = RecallSwirlVfxCore.FillTeleportAnimationVertices(
      RecallTeleportAnimationSet.OrbitalSwirl, buffer, Vector3.zero, 0.95f, 0.4f, 0.5f, 0.25f, out var swirlAlpha, out var swirlLoop);
    Assert.That(swirlCount, Is.EqualTo(36));
    Assert.That(swirlLoop, Is.True);
    Assert.That(swirlAlpha, Is.GreaterThan(0f));

    var noneCount = RecallSwirlVfxCore.FillTeleportAnimationVertices(
      RecallTeleportAnimationSet.None, buffer, Vector3.zero, 0.95f, 0.4f, 0.5f, 0.25f, out var noneAlpha, out var noneLoop);
    Assert.That(noneCount, Is.EqualTo(0));
    Assert.That(noneLoop, Is.False);
    Assert.That(noneAlpha, Is.EqualTo(0f));
  }

  [Test]
  public void EvaluateChannelIntensity_EscalatesAndSurgesStrongerBeforeTeleport()
  {
    var p0 = RecallSwirlVfxCore.EvaluateChannelIntensity(0f);
    var p30 = RecallSwirlVfxCore.EvaluateChannelIntensity(0.30f);
    var p60 = RecallSwirlVfxCore.EvaluateChannelIntensity(0.60f);
    var p85 = RecallSwirlVfxCore.EvaluateChannelIntensity(0.85f);
    var p100 = RecallSwirlVfxCore.EvaluateChannelIntensity(1.0f);

    // Strictly escalates toward teleport
    Assert.That(p30.WidthMultiplier, Is.GreaterThan(p0.WidthMultiplier));
    Assert.That(p60.WidthMultiplier, Is.GreaterThan(p30.WidthMultiplier));
    Assert.That(p85.WidthMultiplier, Is.GreaterThan(p60.WidthMultiplier));
    Assert.That(p100.WidthMultiplier, Is.GreaterThan(p85.WidthMultiplier));

    Assert.That(p100.IntensityMultiplier, Is.GreaterThan(p60.IntensityMultiplier));
    // Speed and pulse rates stay strictly constant so effects glide continuously without strobing/flickering
    Assert.That(p0.PulseSpeedMultiplier, Is.EqualTo(1.0f).Within(0.001f));
    Assert.That(p100.PulseSpeedMultiplier, Is.EqualTo(1.0f).Within(0.001f));
    Assert.That(p0.PulseIntensityMultiplier, Is.EqualTo(1.0f).Within(0.001f));
    Assert.That(p100.PulseIntensityMultiplier, Is.EqualTo(1.0f).Within(0.001f));
    Assert.That(p0.SpeedScale, Is.EqualTo(1.0f).Within(0.001f));
    Assert.That(p100.SpeedScale, Is.EqualTo(1.0f).Within(0.001f));
    Assert.That(p100.AlphaMultiplier, Is.GreaterThan(p0.AlphaMultiplier));
    Assert.That(p100.JitterScale, Is.GreaterThan(p0.JitterScale));
    Assert.That(p100.JitterScale, Is.LessThanOrEqualTo(1.25f));

    // Final 35% surge is noticeably steeper than early 30% ramp
    var earlyIntensityGain = p30.IntensityMultiplier - p0.IntensityMultiplier;
    var lateIntensityGain = p100.IntensityMultiplier - RecallSwirlVfxCore.EvaluateChannelIntensity(0.65f).IntensityMultiplier;
    Assert.That(lateIntensityGain, Is.GreaterThan(earlyIntensityGain * 3f));

    // Extra surge strands & hot-core flare activate only as teleport nears
    Assert.That(p30.SurgeStrandAlpha, Is.EqualTo(0f));
    Assert.That(p85.SurgeStrandAlpha, Is.GreaterThan(0.5f));
    Assert.That(p100.SurgeStrandAlpha, Is.EqualTo(1f).Within(0.001f));

    Assert.That(p60.HotCoreBlend, Is.EqualTo(0f));
    Assert.That(p85.HotCoreBlend, Is.GreaterThan(0f));
    Assert.That(p100.HotCoreBlend, Is.GreaterThan(p85.HotCoreBlend));

    // Rings tighten slightly around player right before teleport
    Assert.That(p100.RadiusScale, Is.LessThan(p0.RadiusScale));

    // Out-of-range and NaN inputs clamp cleanly
    var nanProfile = RecallSwirlVfxCore.EvaluateChannelIntensity(float.NaN);
    var negProfile = RecallSwirlVfxCore.EvaluateChannelIntensity(-2f);
    var overProfile = RecallSwirlVfxCore.EvaluateChannelIntensity(5f);
    Assert.That(nanProfile.WidthMultiplier, Is.EqualTo(p0.WidthMultiplier).Within(0.001f));
    Assert.That(negProfile.IntensityMultiplier, Is.EqualTo(p0.IntensityMultiplier).Within(0.001f));
    Assert.That(overProfile.IntensityMultiplier, Is.EqualTo(p100.IntensityMultiplier).Within(0.001f));
  }

  [Test]
  public void FillTeleportAnimationVertices_TightensRadiusAndRaisesAlphaNearCompletion()
  {
    var earlyBuf = new Vector3[36];
    var lateBuf = new Vector3[36];

    RecallSwirlVfxCore.FillTeleportAnimationVertices(
      RecallTeleportAnimationSet.RisingRings, earlyBuf, Vector3.zero, 1.0f, 0.4f, progress01: 0.05f, 0.0f, out var earlyAlpha, out _);
    RecallSwirlVfxCore.FillTeleportAnimationVertices(
      RecallTeleportAnimationSet.RisingRings, lateBuf, Vector3.zero, 1.0f, 0.4f, progress01: 0.95f, 0.0f, out var lateAlpha, out _);

    Assert.That(lateAlpha, Is.GreaterThan(earlyAlpha));

    var earlyMeanRadius = 0f;
    var lateMeanRadius = 0f;
    for (var i = 0; i < earlyBuf.Length; i++)
    {
      earlyMeanRadius += Mathf.Sqrt(earlyBuf[i].x * earlyBuf[i].x + earlyBuf[i].z * earlyBuf[i].z);
      lateMeanRadius += Mathf.Sqrt(lateBuf[i].x * lateBuf[i].x + lateBuf[i].z * lateBuf[i].z);
    }

    earlyMeanRadius /= earlyBuf.Length;
    lateMeanRadius /= lateBuf.Length;
    Assert.That(lateMeanRadius, Is.LessThan(earlyMeanRadius));

    // Invalid jitterScale falls back safely to default 1f
    var buf = new Vector3[24];
    Assert.That(RecallSwirlVfxCore.FillRisingLightningRingVertices(buf, Vector3.zero, 1f, 0.2f, 0f, out _, jitterScale: float.NaN), Is.EqualTo(24));
    Assert.That(RecallSwirlVfxCore.FillHelixSpiralVertices(buf, Vector3.zero, 1f, 0.2f, 0f, out _, jitterScale: -5f), Is.EqualTo(24));
    Assert.That(RecallSwirlVfxCore.FillLightningPillarVertices(buf, Vector3.zero, 1f, 0.2f, 0f, out _, jitterScale: float.PositiveInfinity), Is.EqualTo(24));

    // Rising rings continuously travel upward and smoothly fade in at the base and fade out toward the top
    RecallSwirlVfxCore.FillRisingLightningRingVertices(buf, Vector3.zero, 1f, elapsedSeconds: 0.0f, ringPhaseOffset01: 0f, out var bottomAlpha, cycleSeconds: 1.6f);
    RecallSwirlVfxCore.FillRisingLightningRingVertices(buf, Vector3.zero, 1f, elapsedSeconds: 0.56f, ringPhaseOffset01: 0f, out var midAlpha, cycleSeconds: 1.6f);
    RecallSwirlVfxCore.FillRisingLightningRingVertices(buf, Vector3.zero, 1f, elapsedSeconds: 1.36f, ringPhaseOffset01: 0f, out var upperAlpha, cycleSeconds: 1.6f);
    Assert.That(bottomAlpha, Is.EqualTo(0f).Within(0.001f));
    Assert.That(midAlpha, Is.EqualTo(1f).Within(0.001f));
    Assert.That(upperAlpha, Is.GreaterThan(0f).And.LessThan(0.5f));
  }

  [Test]
  public void FillSkyBeamVertices_ShootsUpwardTowardRemoteTarget_AndHandlesDegenerateInputs()
  {
    Assert.That(RecallSwirlVfxCore.FillSkyBeamVertices(null, Vector3.zero, Vector3.right * 500f, 0f), Is.EqualTo(0));
    Assert.That(RecallSwirlVfxCore.FillSkyBeamVertices(new Vector3[1], Vector3.zero, Vector3.right * 500f, 0f), Is.EqualTo(0));

    var origin = new Vector3(10f, 2f, 20f);
    var farTarget = new Vector3(1010f, 5f, 20f);
    var bufA = new Vector3[28];
    var bufB = new Vector3[28];

    var count = RecallSwirlVfxCore.FillSkyBeamVertices(bufA, origin, farTarget, elapsedSeconds: 0.25f);
    Assert.That(count, Is.EqualTo(28));
    // Base is firmly anchored at origin (zero crackle offset at t=0)
    Assert.That(Vector3.Distance(bufA[0], origin), Is.LessThan(0.001f));
    // Sky tip rises sharply into the sky and bends along +X toward the far target
    Assert.That(bufA[count - 1].y, Is.EqualTo(origin.y + RecallSwirlVfxCore.DefaultSkyBeamHeight).Within(1.0f));
    Assert.That(bufA[count - 1].x, Is.GreaterThan(origin.x + 25f));
    Assert.That(bufA[count - 1].x, Is.LessThan(origin.x + 45f));

    // Mid-arc crackle animates over time
    RecallSwirlVfxCore.FillSkyBeamVertices(bufB, origin, farTarget, elapsedSeconds: 1.15f);
    Assert.That(Vector3.Distance(bufA[12], bufB[12]), Is.GreaterThan(0.01f));

    // Near target clamps reach so the arc does not overshoot
    var nearTarget = origin + new Vector3(8f, 0f, 0f);
    RecallSwirlVfxCore.FillSkyBeamVertices(bufA, origin, nearTarget, elapsedSeconds: 0f);
    Assert.That(bufA[count - 1].x, Is.LessThanOrEqualTo(origin.x + 9f));

    // Coincident origin/target stays vertical with finite coordinates
    RecallSwirlVfxCore.FillSkyBeamVertices(bufA, origin, origin, elapsedSeconds: float.NaN, skyHeight: -10f, horizontalReach: float.PositiveInfinity, jitterScale: -2f);
    Assert.That(bufA[count - 1].y, Is.GreaterThan(origin.y + 40f));
    Assert.That(Mathf.Abs(bufA[count - 1].x - origin.x), Is.LessThan(1.5f));
  }

  [Test]
  public void ShouldUseDirectConnectionBeam_ChecksRadiusAndDegenerateInputs()
  {
    var origin = new Vector3(10f, 0f, 20f);
    Assert.That(RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, origin + new Vector3(15f, 0f, 0f), 60f), Is.True);
    Assert.That(RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, origin + new Vector3(60f, 0f, 0f), 60f), Is.True);
    Assert.That(RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, origin + new Vector3(61f, 0f, 0f), 60f), Is.False);
    Assert.That(RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, origin, 0f), Is.False);
    Assert.That(RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, origin, float.NaN), Is.False);
    Assert.That(RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, origin, float.PositiveInfinity), Is.False);
    Assert.That(RecallSwirlVfxCore.ShouldUseDirectConnectionBeam(origin, new Vector3(float.NaN, 0f, 0f), 60f), Is.False);
  }

  [Test]
  public void FillDirectBeamVertices_TouchesBothEndpoints_AnimatesMidpoint_AndHandlesDegenerateInputs()
  {
    Assert.That(RecallSwirlVfxCore.FillDirectBeamVertices(null, Vector3.zero, Vector3.right * 10f, 0f), Is.EqualTo(0));
    Assert.That(RecallSwirlVfxCore.FillDirectBeamVertices(new Vector3[1], Vector3.zero, Vector3.right * 10f, 0f), Is.EqualTo(0));

    var start = new Vector3(0f, 1.1f, 0f);
    var end = new Vector3(20f, 1.35f, 5f);
    var bufA = new Vector3[28];
    var bufB = new Vector3[28];

    var count = RecallSwirlVfxCore.FillDirectBeamVertices(bufA, start, end, elapsedSeconds: 0.25f);
    Assert.That(count, Is.EqualTo(28));
    Assert.That(bufA[0], Is.EqualTo(start));
    Assert.That(bufA[count - 1], Is.EqualTo(end));
    // Arcs high overhead into the sky instead of cutting straight through the center
    Assert.That(bufA[count / 2].y, Is.GreaterThan(Mathf.Max(start.y, end.y) + 8f));

    RecallSwirlVfxCore.FillDirectBeamVertices(bufB, start, end, elapsedSeconds: 1.25f);
    Assert.That(Vector3.Distance(bufA[14], bufB[14]), Is.GreaterThan(0.005f));

    // Coincident endpoints stay exact and finite
    RecallSwirlVfxCore.FillDirectBeamVertices(bufA, start, start, elapsedSeconds: float.NaN, jitterScale: -5f);
    Assert.That(bufA[0], Is.EqualTo(start));
    Assert.That(bufA[count - 1], Is.EqualTo(start));

    // Vertical beam uses alternate perpendicular axis cleanly
    var upEnd = start + Vector3.up * 15f;
    RecallSwirlVfxCore.FillDirectBeamVertices(bufA, start, upEnd, elapsedSeconds: 0.5f);
    Assert.That(bufA[0], Is.EqualTo(start));
    Assert.That(bufA[count - 1], Is.EqualTo(upEnd));
  }
}
