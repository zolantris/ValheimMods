// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Recall
{
  /// <summary>
  /// Snapshot of recall channeling VFX intensity multipliers evaluated from channel progress (0..1).
  /// Ramps smoothly through early channeling and surges sharply just before teleport completion.
  /// </summary>
  public readonly struct RecallChannelIntensityProfile
  {
    public readonly float WidthMultiplier;
    public readonly float IntensityMultiplier;
    public readonly float PulseSpeedMultiplier;
    public readonly float PulseIntensityMultiplier;
    public readonly float AlphaMultiplier;
    public readonly float HotCoreBlend;
    public readonly float SpeedScale;
    public readonly float JitterScale;
    public readonly float RadiusScale;
    public readonly float SurgeStrandAlpha;

    public RecallChannelIntensityProfile(
      float widthMultiplier,
      float intensityMultiplier,
      float pulseSpeedMultiplier,
      float pulseIntensityMultiplier,
      float alphaMultiplier,
      float hotCoreBlend,
      float speedScale,
      float jitterScale,
      float radiusScale,
      float surgeStrandAlpha)
    {
      WidthMultiplier = widthMultiplier;
      IntensityMultiplier = intensityMultiplier;
      PulseSpeedMultiplier = pulseSpeedMultiplier;
      PulseIntensityMultiplier = pulseIntensityMultiplier;
      AlphaMultiplier = alphaMultiplier;
      HotCoreBlend = hotCoreBlend;
      SpeedScale = speedScale;
      JitterScale = jitterScale;
      RadiusScale = radiusScale;
      SurgeStrandAlpha = surgeStrandAlpha;
    }
  }

  /// <summary>
  /// Zero-allocation pure C# 9.0 geometry generator for the swirling orbital ring VFX
  /// rendered around a player while a Recall Beacon transfers Eitr power to their tool
  /// or while channeling a Vehicle Recall teleport.
  /// </summary>
  public static class RecallSwirlVfxCore
  {
    public const float DefaultRadius = 1.05f;
    public const float DefaultAngularSpeed = 3.2f;
    public const float DefaultBaseHeight = 0.25f;
    public const float DefaultMaxHeight = 1.55f;
    public const float DefaultWaveAmplitude = 0.14f;
    public const float DefaultWaveFrequency = 3f;
    public const float DefaultPortRadius = 0.28f;
    public const float DefaultPortBaseHeight = -0.16f;
    public const float DefaultPortMaxHeight = 0.16f;
    public const float DefaultPortWaveAmplitude = 0.035f;
    public const float DefaultPortLineWidth = 0.035f;
    public const float DefaultPlayerLineWidth = 0.08f;
    public const float DefaultSkyBeamHeight = 52f;
    public const float DefaultSkyBeamHorizontalReach = 34f;

    /// <summary>
    /// Evaluates recall channeling VFX escalation for normalized channel progress in [0, 1].
    /// Smoothly strengthens width, glow intensity, opacity, core warmth, and ring density right before teleport
    /// while keeping upward travel speed and shader pulse/scroll rates steady (zero strobing or flickering).
    /// </summary>
    public static RecallChannelIntensityProfile EvaluateChannelIntensity(float progress01)
    {
      var p = Clamp01(progress01);
      var ramp = p * p;
      var surgeT = Clamp01((p - 0.65f) / 0.35f);
      var surge = surgeT * surgeT * (3f - 2f * surgeT);
      var surgeStrandAlpha = Clamp01((p - 0.45f) / 0.45f);

      return new RecallChannelIntensityProfile(
        widthMultiplier: 0.95f + 0.30f * ramp + 0.55f * surge,
        intensityMultiplier: 1.25f + 0.35f * ramp + 1.20f * surge,
        pulseSpeedMultiplier: 1.00f,
        pulseIntensityMultiplier: 1.00f,
        alphaMultiplier: 0.85f + 0.08f * p + 0.07f * surge,
        hotCoreBlend: 0.28f * surge,
        speedScale: 1.00f,
        jitterScale: 0.90f + 0.15f * ramp + 0.15f * surge,
        radiusScale: 1.05f - 0.07f * ramp - 0.12f * surge,
        surgeStrandAlpha: surgeStrandAlpha);
    }

    /// <summary>
    /// Fills <paramref name="buffer"/> in-place with orbital ring world positions around
    /// <paramref name="center"/>. Zero heap allocations per frame.
    /// Returns the number of vertices written.
    /// </summary>
    public static int FillSwirlVertices(
      Vector3[]? buffer,
      Vector3 center,
      float radius,
      float elapsedSeconds,
      float progress01,
      float angularSpeed = DefaultAngularSpeed,
      float baseHeight = DefaultBaseHeight,
      float maxHeight = DefaultMaxHeight,
      float waveAmplitude = DefaultWaveAmplitude,
      float waveFrequency = DefaultWaveFrequency)
    {
      if (buffer == null || buffer.Length < 3)
      {
        return 0;
      }

      if (float.IsNaN(radius) || float.IsInfinity(radius) || radius <= 0.01f)
      {
        radius = DefaultRadius;
      }

      var safeTime = float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ? 0f : elapsedSeconds;
      var safeProgress = Clamp01(progress01);
      var safeSpeed = float.IsNaN(angularSpeed) || float.IsInfinity(angularSpeed) ? DefaultAngularSpeed : angularSpeed;
      var safeBaseY = float.IsNaN(baseHeight) || float.IsInfinity(baseHeight) ? DefaultBaseHeight : baseHeight;
      var safeMaxY = float.IsNaN(maxHeight) || float.IsInfinity(maxHeight) ? DefaultMaxHeight : maxHeight;
      var safeWaveAmp = float.IsNaN(waveAmplitude) || float.IsInfinity(waveAmplitude) ? DefaultWaveAmplitude : waveAmplitude;
      var safeWaveFreq = float.IsNaN(waveFrequency) || float.IsInfinity(waveFrequency) ? DefaultWaveFrequency : waveFrequency;

      var count = buffer.Length;
      var baseAngle = safeTime * safeSpeed;
      var ringHeight = Mathf.Lerp(safeBaseY, safeMaxY, safeProgress);
      var step = (Mathf.PI * 2f) / (count - 1);

      for (var i = 0; i < count; i++)
      {
        var theta = baseAngle + i * step;
        var wave = Mathf.Sin(theta * safeWaveFreq + safeTime * 4f) * safeWaveAmp;
        buffer[i] = new Vector3(
          center.x + Mathf.Cos(theta) * radius,
          center.y + ringHeight + wave,
          center.z + Mathf.Sin(theta) * radius);
      }

      return count;
    }

    /// <summary>
    /// Populates a pre-allocated vertex buffer for a continuously rising electrical ring that
    /// smoothly fades in at <paramref name="minHeight"/>, glides upward, and fades out toward
    /// <paramref name="maxHeight"/> without flickering.
    /// </summary>
    public static int FillRisingLightningRingVertices(
      Vector3[]? buffer,
      Vector3 center,
      float radius,
      float elapsedSeconds,
      float ringPhaseOffset01,
      out float ringAlpha,
      float cycleSeconds = 1.6f,
      float minHeight = 0.05f,
      float maxHeight = 2.35f,
      float jitterScale = 1f)
    {
      ringAlpha = 0f;
      if (buffer == null || buffer.Length < 3)
      {
        return 0;
      }

      var safeRadius = radius > 0.05f && !float.IsNaN(radius) && !float.IsInfinity(radius) ? radius : DefaultRadius;
      var safeElapsed = float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ? 0f : elapsedSeconds;
      var safeCycle = cycleSeconds > 0.05f && !float.IsNaN(cycleSeconds) && !float.IsInfinity(cycleSeconds) ? cycleSeconds : 1.6f;
      var safeOffset = float.IsNaN(ringPhaseOffset01) || float.IsInfinity(ringPhaseOffset01) ? 0f : ringPhaseOffset01;
      var safeJitter = SanitizeJitterScale(jitterScale);

      var cycleT = Mathf.Repeat(safeElapsed / safeCycle + safeOffset, 1f);
      var baseY = Mathf.Lerp(minHeight, maxHeight, cycleT);
      ringAlpha = ComputeSmoothCycleFade(cycleT, 0.12f, 0.32f);

      var count = buffer.Length;
      var step = (Mathf.PI * 2f) / count;
      var spin = safeElapsed * 1.1f;

      for (var i = 0; i < count; i++)
      {
        var angle = i * step + spin;
        var wave = Mathf.Sin(angle * 5f + safeElapsed * 3.0f + safeOffset * 13f) * 0.028f * safeJitter;
        var yWave = Mathf.Cos(angle * 3f - safeElapsed * 2.4f + safeOffset * 9f) * 0.020f * safeJitter;
        var r = safeRadius + wave;
        buffer[i] = new Vector3(
          center.x + Mathf.Cos(angle) * r,
          center.y + baseY + yWave,
          center.z + Mathf.Sin(angle) * r);
      }

      return count;
    }

    /// <summary>
    /// Populates a pre-allocated vertex buffer for an ascending helix lightning strand around
    /// <paramref name="center"/>. Non-looped strand that spirals smoothly upward without flickering.
    /// </summary>
    public static int FillHelixSpiralVertices(
      Vector3[]? buffer,
      Vector3 center,
      float radius,
      float elapsedSeconds,
      float strandPhaseOffset01,
      out float strandAlpha,
      float minHeight = 0.05f,
      float maxHeight = 2.35f,
      float turns = 1.75f,
      float jitterScale = 1f)
    {
      strandAlpha = 0f;
      if (buffer == null || buffer.Length < 3)
      {
        return 0;
      }

      var safeRadius = radius > 0.05f && !float.IsNaN(radius) && !float.IsInfinity(radius) ? radius : DefaultRadius;
      var safeElapsed = float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ? 0f : elapsedSeconds;
      var safeOffset = float.IsNaN(strandPhaseOffset01) || float.IsInfinity(strandPhaseOffset01) ? 0f : strandPhaseOffset01;
      var safeTurns = turns > 0.1f && !float.IsNaN(turns) && !float.IsInfinity(turns) ? turns : 1.75f;
      var safeJitter = SanitizeJitterScale(jitterScale);

      var count = buffer.Length;
      var baseAngle = safeOffset * Mathf.PI * 2f + safeElapsed * 1.4f;
      var inv = 1f / (count - 1);
      strandAlpha = 1f;

      for (var i = 0; i < count; i++)
      {
        var t = i * inv;
        var angle = baseAngle + t * safeTurns * Mathf.PI * 2f;
        var taper = 1f - 0.18f * t;
        var wave = Mathf.Sin(t * 11f + safeElapsed * 3.5f + safeOffset * 11f) * 0.035f * safeJitter;
        var r = safeRadius * taper + wave;
        var y = Mathf.Lerp(minHeight, maxHeight, t);
        buffer[i] = new Vector3(
          center.x + Mathf.Cos(angle) * r,
          center.y + y,
          center.z + Mathf.Sin(angle) * r);
      }

      return count;
    }

    /// <summary>
    /// Populates a pre-allocated vertex buffer for a vertical flowing lightning pillar arc
    /// arranged around <paramref name="center"/> without flickering.
    /// </summary>
    public static int FillLightningPillarVertices(
      Vector3[]? buffer,
      Vector3 center,
      float radius,
      float elapsedSeconds,
      float pillarPhaseOffset01,
      out float pillarAlpha,
      float minHeight = 0.0f,
      float maxHeight = 2.6f,
      float jitterScale = 1f)
    {
      pillarAlpha = 0f;
      if (buffer == null || buffer.Length < 3)
      {
        return 0;
      }

      var safeRadius = radius > 0.05f && !float.IsNaN(radius) && !float.IsInfinity(radius) ? radius : DefaultRadius;
      var safeElapsed = float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ? 0f : elapsedSeconds;
      var safeOffset = float.IsNaN(pillarPhaseOffset01) || float.IsInfinity(pillarPhaseOffset01) ? 0f : pillarPhaseOffset01;
      var safeJitter = SanitizeJitterScale(jitterScale);

      var count = buffer.Length;
      var inv = 1f / (count - 1);
      var baseAngle = safeOffset * Mathf.PI * 2f + safeElapsed * 0.9f;
      var cosA = Mathf.Cos(baseAngle);
      var sinA = Mathf.Sin(baseAngle);
      var tangentX = -sinA;
      var tangentZ = cosA;
      pillarAlpha = 1f;

      for (var i = 0; i < count; i++)
      {
        var t = i * inv;
        var envelope = Mathf.Sin(t * Mathf.PI);
        var radialWave = Mathf.Sin(t * 13f + safeElapsed * 4.0f + safeOffset * 17f) * 0.06f * safeJitter * envelope;
        var tangentWave = Mathf.Cos(t * 10f - safeElapsed * 3.2f + safeOffset * 13f) * 0.07f * safeJitter * envelope;
        var r = safeRadius + radialWave;
        var y = Mathf.Lerp(minHeight, maxHeight, t);
        buffer[i] = new Vector3(
          center.x + cosA * r + tangentX * tangentWave,
          center.y + y,
          center.z + sinA * r + tangentZ * tangentWave);
      }

      return count;
    }

    /// <summary>
    /// Dispatches vertex generation for the selected <see cref="RecallTeleportAnimationSet"/>,
    /// escalating radius focus, crackling jitter, and opacity as <paramref name="progress01"/> approaches 1.
    /// Zero heap allocations per frame.
    /// </summary>
    public static int FillTeleportAnimationVertices(
      RecallTeleportAnimationSet animationSet,
      Vector3[]? buffer,
      Vector3 center,
      float radius,
      float elapsedSeconds,
      float progress01,
      float strandPhaseOffset01,
      out float alpha,
      out bool isLoop)
    {
      alpha = 0f;
      isLoop = false;
      var intensity = EvaluateChannelIntensity(progress01);
      var safeRadius = radius > 0.05f && !float.IsNaN(radius) && !float.IsInfinity(radius) ? radius : DefaultRadius;
      var effectiveRadius = safeRadius * intensity.RadiusScale;

      int count;
      switch (animationSet)
      {
        case RecallTeleportAnimationSet.RisingRings:
          isLoop = true;
          count = FillRisingLightningRingVertices(
            buffer,
            center,
            effectiveRadius,
            elapsedSeconds,
            strandPhaseOffset01,
            out alpha,
            jitterScale: intensity.JitterScale);
          alpha *= intensity.AlphaMultiplier;
          return count;
        case RecallTeleportAnimationSet.HelixSpiral:
          isLoop = false;
          count = FillHelixSpiralVertices(
            buffer,
            center,
            effectiveRadius,
            elapsedSeconds,
            strandPhaseOffset01,
            out alpha,
            jitterScale: intensity.JitterScale);
          alpha *= intensity.AlphaMultiplier;
          return count;
        case RecallTeleportAnimationSet.LightningPillar:
          isLoop = false;
          count = FillLightningPillarVertices(
            buffer,
            center,
            effectiveRadius,
            elapsedSeconds,
            strandPhaseOffset01,
            out alpha,
            jitterScale: intensity.JitterScale);
          alpha *= intensity.AlphaMultiplier;
          return count;
        case RecallTeleportAnimationSet.OrbitalSwirl:
          isLoop = true;
          var swirlCount = FillSwirlVertices(
            buffer,
            center,
            effectiveRadius,
            elapsedSeconds + strandPhaseOffset01 * 1.4f,
            Clamp01(progress01),
            angularSpeed: 2.2f,
            baseHeight: 0.20f + strandPhaseOffset01 * 0.55f,
            maxHeight: 1.45f + strandPhaseOffset01 * 0.65f,
            waveAmplitude: 0.10f * intensity.JitterScale,
            waveFrequency: 3f);
          alpha = swirlCount > 0 ? intensity.AlphaMultiplier : 0f;
          return swirlCount;
        case RecallTeleportAnimationSet.None:
        default:
          return 0;
      }
    }

    /// <summary>
    /// Returns true when <paramref name="origin"/> and <paramref name="target"/> are within the same area
    /// so the recall channeling beam should connect directly between them instead of arcing into the sky.
    /// </summary>
    public static bool ShouldUseDirectConnectionBeam(
      Vector3 origin,
      Vector3 target,
      float maxDirectDistance = RecallConstants.DefaultVfxBroadcastRadius)
    {
      if (float.IsNaN(maxDirectDistance) || float.IsInfinity(maxDirectDistance) || maxDirectDistance <= 0f)
      {
        return false;
      }

      var dx = target.x - origin.x;
      var dy = target.y - origin.y;
      var dz = target.z - origin.z;
      var distSqr = dx * dx + dy * dy + dz * dz;
      if (float.IsNaN(distSqr) || float.IsInfinity(distSqr))
      {
        return false;
      }

      return distSqr <= maxDirectDistance * maxDirectDistance;
    }

    /// <summary>
    /// Fills <paramref name="buffer"/> in-place with an electrical sky-arc beam that shoots up
    /// from <paramref name="start"/> (e.g. player), arcs high overhead, and comes down into
    /// <paramref name="end"/> (e.g. top of the Recall Beacon).
    /// Crackle tapers to zero at both endpoints so the beam stays firmly anchored. Zero heap allocations per frame.
    /// </summary>
    public static int FillDirectBeamVertices(
      Vector3[]? buffer,
      Vector3 start,
      Vector3 end,
      float elapsedSeconds,
      float phaseOffset01 = 0f,
      float jitterScale = 1f)
    {
      if (buffer == null || buffer.Length < 2)
      {
        return 0;
      }

      var safeElapsed = float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ? 0f : elapsedSeconds;
      var safeOffset = float.IsNaN(phaseOffset01) || float.IsInfinity(phaseOffset01) ? 0f : phaseOffset01;
      var safeJitter = SanitizeJitterScale(jitterScale);

      var delta = end - start;
      var dist = delta.magnitude;
      var hasDir = dist > 0.01f && !float.IsNaN(dist) && !float.IsInfinity(dist);
      var dir = hasDir ? delta / dist : Vector3.up;
      var upRef = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
      var perpA = Vector3.Cross(dir, upRef).normalized;
      var perpB = Vector3.Cross(dir, perpA).normalized;

      var apexHeight = hasDir ? Mathf.Clamp(8f + dist * 0.45f, 10f, 36f) : 0f;
      var topY = Mathf.Max(start.y, end.y) + apexHeight;

      // Cubic Bezier control points: shoot straight up from player, arc across the sky, drop down into beacon top.
      var p1x = start.x + delta.x * 0.12f;
      var p1z = start.z + delta.z * 0.12f;
      var p2x = end.x - delta.x * 0.12f;
      var p2z = end.z - delta.z * 0.12f;

      var count = buffer.Length;
      var inv = 1f / (count - 1);
      var ampScale = hasDir ? Mathf.Min(0.65f, 0.12f + dist * 0.015f) : 0f;

      for (var i = 0; i < count; i++)
      {
        var t = i * inv;
        var oneMinusT = 1f - t;
        var b0 = oneMinusT * oneMinusT * oneMinusT;
        var b1 = 3f * oneMinusT * oneMinusT * t;
        var b2 = 3f * oneMinusT * t * t;
        var b3 = t * t * t;

        var basePoint = new Vector3(
          b0 * start.x + b1 * p1x + b2 * p2x + b3 * end.x,
          b0 * start.y + b1 * topY + b2 * topY + b3 * end.y,
          b0 * start.z + b1 * p1z + b2 * p2z + b3 * end.z);

        var envelope = Mathf.Sin(t * Mathf.PI);
        var freqA = t * 15f - safeElapsed * 6.0f + safeOffset * 13.7f;
        var freqB = t * 27f + safeElapsed * 8.5f + safeOffset * 21.3f;
        var offsetA = (Mathf.Sin(freqA) * 0.55f + Mathf.Cos(freqB) * 0.25f) * envelope * safeJitter * ampScale;
        var offsetB = Mathf.Sin(t * 21f + safeElapsed * 7.1f + safeOffset * 9.1f) * envelope * safeJitter * ampScale * 0.45f;

        buffer[i] = basePoint + perpA * offsetA + perpB * offsetB;
      }

      buffer[0] = start;
      buffer[count - 1] = end;
      return count;
    }

    /// <summary>
    /// Fills <paramref name="buffer"/> in-place with an electrical beam arc that shoots straight up
    /// from <paramref name="origin"/> into the sky and bends toward <paramref name="remoteTarget"/>,
    /// visually connecting distant recall coordinates without stretching a horizontal line across the world.
    /// Zero heap allocations per frame.
    /// </summary>
    public static int FillSkyBeamVertices(
      Vector3[]? buffer,
      Vector3 origin,
      Vector3 remoteTarget,
      float elapsedSeconds,
      float phaseOffset01 = 0f,
      float skyHeight = DefaultSkyBeamHeight,
      float horizontalReach = DefaultSkyBeamHorizontalReach,
      float jitterScale = 1f)
    {
      if (buffer == null || buffer.Length < 2)
      {
        return 0;
      }

      var safeElapsed = float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) ? 0f : elapsedSeconds;
      var safeOffset = float.IsNaN(phaseOffset01) || float.IsInfinity(phaseOffset01) ? 0f : phaseOffset01;
      var safeHeight = skyHeight > 1f && !float.IsNaN(skyHeight) && !float.IsInfinity(skyHeight)
        ? skyHeight
        : DefaultSkyBeamHeight;
      var safeReach = horizontalReach >= 0f && !float.IsNaN(horizontalReach) && !float.IsInfinity(horizontalReach)
        ? horizontalReach
        : DefaultSkyBeamHorizontalReach;
      var safeJitter = SanitizeJitterScale(jitterScale);

      var dx = remoteTarget.x - origin.x;
      var dz = remoteTarget.z - origin.z;
      var horizDist = Mathf.Sqrt(dx * dx + dz * dz);
      float dirX;
      float dirZ;
      if (horizDist > 0.05f && !float.IsNaN(horizDist) && !float.IsInfinity(horizDist))
      {
        dirX = dx / horizDist;
        dirZ = dz / horizDist;
      }
      else
      {
        dirX = 0f;
        dirZ = 1f;
        safeReach = 0f;
      }

      // Clamp reach if the remote target is closer than DefaultSkyBeamHorizontalReach so the arc bends smoothly over it.
      var effectiveReach = horizDist > 0.05f ? Math.Min(safeReach, horizDist) : 0f;

      // Perpendicular horizontal vector for crisp electrical crackle across the arc.
      var perpX = -dirZ;
      var perpZ = dirX;

      var count = buffer.Length;
      var inv = 1f / (count - 1);

      // Quadratic Bezier control points:
      // P0 = origin (anchored on beacon or player)
      // P1 = high straight above origin so the bolt shoots into the sky before bending
      // P2 = high in the sky along the direction of the far-away coordinate
      var p1x = origin.x + dirX * (effectiveReach * 0.12f);
      var p1y = origin.y + safeHeight * 0.72f;
      var p1z = origin.z + dirZ * (effectiveReach * 0.12f);

      var p2x = origin.x + dirX * effectiveReach;
      var p2y = origin.y + safeHeight;
      var p2z = origin.z + dirZ * effectiveReach;

      for (var i = 0; i < count; i++)
      {
        var t = i * inv;
        var oneMinusT = 1f - t;
        var b0 = oneMinusT * oneMinusT;
        var b1 = 2f * oneMinusT * t;
        var b2 = t * t;

        var x = b0 * origin.x + b1 * p1x + b2 * p2x;
        var y = b0 * origin.y + b1 * p1y + b2 * p2y;
        var z = b0 * origin.z + b1 * p1z + b2 * p2z;

        // Taper crackle to zero right at the anchor base (t=0) and soften slightly at the sky tip.
        var envelope = Mathf.Sin(Mathf.Min(1f, t * 1.15f) * Mathf.PI);
        var freqA = t * 17f - safeElapsed * 6.5f + safeOffset * 13.7f;
        var freqB = t * 29f + safeElapsed * 9.2f + safeOffset * 21.3f;
        var crackle = (Mathf.Sin(freqA) * 0.55f + Mathf.Cos(freqB) * 0.25f) * envelope * safeJitter;
        var sideJitter = crackle * (0.45f + t * 0.85f);
        var vertJitter = Mathf.Sin(t * 23f + safeElapsed * 7.8f + safeOffset * 9.1f) * 0.18f * envelope * safeJitter;

        buffer[i] = new Vector3(
          x + perpX * sideJitter,
          y + vertJitter,
          z + perpZ * sideJitter);
      }

      return count;
    }

    /// <summary>
    /// Computes smooth fade-in / fade-out alpha envelope for transfer VFX.
    /// </summary>
    public static float ComputeFadeAlpha(
      float elapsedSeconds,
      float totalDurationSeconds,
      float fadeInSeconds = 0.15f,
      float fadeOutSeconds = 0.25f)
    {
      if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) || elapsedSeconds < 0f)
      {
        return 0f;
      }

      if (float.IsNaN(totalDurationSeconds) || float.IsInfinity(totalDurationSeconds) || totalDurationSeconds <= 0f)
      {
        return 0f;
      }

      if (elapsedSeconds >= totalDurationSeconds)
      {
        return 0f;
      }

      var fadeIn = fadeInSeconds > 0f ? Clamp01(elapsedSeconds / fadeInSeconds) : 1f;
      var remaining = totalDurationSeconds - elapsedSeconds;
      var fadeOut = fadeOutSeconds > 0f ? Clamp01(remaining / fadeOutSeconds) : 1f;
      return Math.Min(fadeIn, fadeOut);
    }

    private static float ComputeSmoothCycleFade(float cycleT, float fadeInFraction, float fadeOutFraction)
    {
      var t = Clamp01(cycleT);
      var fadeIn = fadeInFraction > 0f ? SmoothStep01(t / fadeInFraction) : 1f;
      var fadeOut = fadeOutFraction > 0f ? SmoothStep01((1f - t) / fadeOutFraction) : 1f;
      return Math.Min(fadeIn, fadeOut);
    }

    private static float SmoothStep01(float value)
    {
      var t = Clamp01(value);
      return t * t * (3f - 2f * t);
    }

    private static float SanitizeJitterScale(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) return 1f;
      return Mathf.Clamp(value, 0.1f, 4f);
    }

    private static float Clamp01(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f) return 0f;
      if (value > 1f) return 1f;
      return value;
    }
  }
}
