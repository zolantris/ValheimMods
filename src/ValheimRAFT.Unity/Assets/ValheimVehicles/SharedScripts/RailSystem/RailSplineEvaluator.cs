using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# arc-length-parameterized spline evaluator for rail guideways.
  /// Produces level (pitch=0, roll=0) yaw-only orientations so riders stay stable on steep slopes.
  /// </summary>
  public class RailSplineEvaluator
  {
    private readonly List<Vector3> _samples = new();
    private readonly List<float> _cumulativeLengths = new();
    private bool _useSmoothTangents;

    public float TotalLength { get; private set; }
    public IReadOnlyList<Vector3> Samples => _samples;

    public static bool IsFinite(Vector3 v)
    {
      return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
             !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
             !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }

    public static bool ValidatePylonTowers(
      Vector3 stationA,
      Vector3 stationB,
      IReadOnlyList<Vector3>? pylonTowers,
      int minPoles,
      float maxPoleSpacing,
      out string reason)
    {
      if (!IsFinite(stationA) || !IsFinite(stationB))
      {
        reason = "Station positions must be finite.";
        return false;
      }

      if (minPoles < 0)
      {
        reason = "Minimum pylon towers cannot be negative.";
        return false;
      }

      if (maxPoleSpacing <= 0f || float.IsNaN(maxPoleSpacing) || float.IsInfinity(maxPoleSpacing))
      {
        reason = "Max pole spacing must be positive and finite.";
        return false;
      }

      var poleCount = pylonTowers?.Count ?? 0;
      if (poleCount < minPoles)
      {
        reason = $"At least {minPoles} guide rail pole(s) are required to connect two stations (found {poleCount}).";
        return false;
      }

      var prev = stationA;
      var maxSpacingSq = maxPoleSpacing * maxPoleSpacing;
      const float minSpanSq = 0.0001f;

      for (var i = 0; i < poleCount; i++)
      {
        var pole = pylonTowers![i];
        if (!IsFinite(pole))
        {
          reason = $"Pylon tower at index {i} has non-finite coordinates.";
          return false;
        }

        var spanSq = (pole - prev).sqrMagnitude;
        if (spanSq < minSpanSq)
        {
          reason = $"Pylon tower at index {i} overlaps the previous point.";
          return false;
        }

        if (spanSq > maxSpacingSq)
        {
          reason = $"Span to pylon tower {i} ({Mathf.Sqrt(spanSq):F1}m) exceeds max spacing ({maxPoleSpacing:F1}m).";
          return false;
        }

        prev = pole;
      }

      var finalSpanSq = (stationB - prev).sqrMagnitude;
      if (finalSpanSq < minSpanSq)
      {
        reason = "Final pylon tower overlaps the destination station.";
        return false;
      }

      if (finalSpanSq > maxSpacingSq)
      {
        reason = $"Final span to destination station ({Mathf.Sqrt(finalSpanSq):F1}m) exceeds max spacing ({maxPoleSpacing:F1}m).";
        return false;
      }

      reason = string.Empty;
      return true;
    }

    public static List<Vector3> GenerateAutoPylonTowers(
      Vector3 stationA,
      Vector3 stationB,
      int minPoles,
      float maxPoleSpacing)
    {
      return GenerateAutoPylonTowers(stationA, stationB, minPoles, maxPoleSpacing, null, 0f);
    }

    public static List<Vector3> GenerateAutoPylonTowers(
      Vector3 stationA,
      Vector3 stationB,
      int minPoles,
      float maxPoleSpacing,
      Func<float, float, float>? sampleGroundHeight,
      float waterLevel,
      float oceanClearance,
      IReadOnlyList<RailObstacleSnapshot>? obstacles,
      float obstacleClearance,
      float maxSlope = 0.267949192f)
    {
      return RailAutoRoutePlanner.Generate(stationA, stationB, minPoles, maxPoleSpacing,
        sampleGroundHeight, waterLevel, oceanClearance, obstacles, obstacleClearance, maxSlope);
    }

    internal static List<Vector3> GenerateElevatedPylonTowers(
      Vector3 stationA,
      Vector3 stationB,
      int minPoles,
      float maxPoleSpacing,
      Func<float, float, float>? sampleGroundHeight,
      float waterLevel,
      float oceanClearance,
      IReadOnlyList<RailObstacleSnapshot>? obstacles,
      float obstacleClearance,
      float maxSlope)
    {
      if (!IsFinite(stationA) || !IsFinite(stationB) ||
          maxPoleSpacing <= 0f || float.IsNaN(maxPoleSpacing) || float.IsInfinity(maxPoleSpacing) ||
          (stationB - stationA).sqrMagnitude <= 0.000001f)
      {
        return new List<Vector3>();
      }

      var flatDistance = HorizontalDistance(stationA, stationB);
      if (flatDistance <= 0.0001f || (sampleGroundHeight == null && (obstacles == null || obstacles.Count == 0)))
      {
        return SpaceEnvelope(new[] { stationA, stationB }, minPoles, maxPoleSpacing);
      }

      var clearance = float.IsNaN(obstacleClearance) || float.IsInfinity(obstacleClearance)
        ? 2f
        : Mathf.Max(0f, obstacleClearance);
      var fractions = new List<float> { 0f, 1f };
      var intervals = Mathf.Max(1, Mathf.CeilToInt(flatDistance));
      for (var i = 1; i < intervals; i++) fractions.Add(i / (float)intervals);

      var corridors = new List<(float Entry, float Exit, float Height)>();
      if (obstacles != null)
      {
        for (var i = 0; i < obstacles.Count; i++)
        {
          var bounds = obstacles[i].Bounds;
          if (!IsFinite(bounds.center) || !IsFinite(bounds.size) ||
              !TryGetObstacleCorridorFractions(stationA, stationB, bounds, clearance, out var entry, out var exit))
          {
            continue;
          }

          var height = bounds.max.y + clearance;
          if ((entry <= 0f && stationA.y < height) || (exit >= 1f && stationB.y < height))
          {
            throw new InvalidOperationException("A station dock is inside the required obstacle clearance.");
          }
          corridors.Add((entry, exit, height));
          fractions.Add(entry);
          fractions.Add(exit);
        }
      }
      fractions.Sort();

      var profile = new List<Vector3>(fractions.Count);
      var distances = new List<float>(fractions.Count);
      var enforceWaterSurface = !float.IsNaN(waterLevel) && !float.IsInfinity(waterLevel) &&
                                stationA.y >= waterLevel && stationB.y >= waterLevel;
      var waterClearance = float.IsNaN(oceanClearance) || float.IsInfinity(oceanClearance)
        ? 0f
        : Mathf.Max(0f, oceanClearance);
      for (var i = 0; i < fractions.Count; i++)
      {
        var t = fractions[i];
        if (i > 0 && t == fractions[i - 1]) continue;
        var point = Vector3.Lerp(stationA, stationB, t);
        if (t > 0f && t < 1f)
        {
          var groundY = sampleGroundHeight != null ? sampleGroundHeight(point.x, point.z) : float.NaN;
          if (!float.IsNaN(groundY) && !float.IsInfinity(groundY))
          {
            point.y = enforceWaterSurface ? Mathf.Max(groundY, waterLevel + waterClearance) : groundY;
          }
          for (var c = 0; c < corridors.Count; c++)
          {
            var corridor = corridors[c];
            if (t >= corridor.Entry && t <= corridor.Exit)
            {
              point.y = Mathf.Max(point.y, corridor.Height);
            }
          }
        }
        profile.Add(point);
        distances.Add(t * flatDistance);
      }

      // The upper hull bridges valleys instead of cutting through peaks between widely spaced supports.
      var envelope = new List<Vector3>();
      var envelopeDistances = new List<float>();
      for (var i = 0; i < profile.Count; i++)
      {
        while (envelope.Count >= 2)
        {
          var last = envelope.Count - 1;
          var leftRise = envelope[last].y - envelope[last - 1].y;
          var leftRun = envelopeDistances[last] - envelopeDistances[last - 1];
          var rightRise = profile[i].y - envelope[last].y;
          var rightRun = distances[i] - envelopeDistances[last];
          if (leftRise * rightRun > rightRise * leftRun + 0.0001f * (leftRun + rightRun)) break;
          envelope.RemoveAt(last);
          envelopeDistances.RemoveAt(last);
        }
        envelope.Add(profile[i]);
        envelopeDistances.Add(distances[i]);
      }
      return SpaceEnvelope(envelope, minPoles, maxPoleSpacing);
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
      var delta = b - a;
      return Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
    }

    private static List<Vector3> SpaceEnvelope(IReadOnlyList<Vector3> envelope, int minPoles, float maxSpacing)
    {
      var spans = new int[envelope.Count - 1];
      var totalSpans = 0;
      for (var i = 0; i < spans.Length; i++)
      {
        spans[i] = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(envelope[i], envelope[i + 1]) / maxSpacing));
        totalSpans += spans[i];
      }
      while (totalSpans < Mathf.Max(0, minPoles) + 1)
      {
        var longest = 0;
        for (var i = 1; i < spans.Length; i++)
        {
          if (Vector3.Distance(envelope[i], envelope[i + 1]) / spans[i] >
              Vector3.Distance(envelope[longest], envelope[longest + 1]) / spans[longest])
          {
            longest = i;
          }
        }
        spans[longest]++;
        totalSpans++;
      }

      var result = new List<Vector3>(totalSpans - 1);
      for (var i = 0; i < spans.Length; i++)
      {
        for (var s = 1; s <= spans[i]; s++)
        {
          if (i == spans.Length - 1 && s == spans[i]) break;
          result.Add(Vector3.Lerp(envelope[i], envelope[i + 1], s / (float)spans[i]));
        }
      }
      return result;
    }

    private static bool TryGetObstacleCorridorFractions(
      Vector3 stationA,
      Vector3 stationB,
      Bounds bounds,
      float padding,
      out float entryFraction,
      out float exitFraction)
    {
      entryFraction = 0f;
      exitFraction = 1f;
      for (var axis = 0; axis < 3; axis += 2)
      {
        var delta = stationB[axis] - stationA[axis];
        var min = bounds.min[axis] - padding;
        var max = bounds.max[axis] + padding;
        if (Mathf.Abs(delta) <= 0.000001f)
        {
          if (stationA[axis] < min || stationA[axis] > max) return false;
          continue;
        }
        var first = (min - stationA[axis]) / delta;
        var last = (max - stationA[axis]) / delta;
        if (first > last) (first, last) = (last, first);
        entryFraction = Mathf.Max(entryFraction, first);
        exitFraction = Mathf.Min(exitFraction, last);
        if (entryFraction > exitFraction) return false;
      }
      return true;
    }

    public static List<Vector3> GenerateAutoPylonTowers(
      Vector3 stationA,
      Vector3 stationB,
      int minPoles,
      float maxPoleSpacing,
      Func<float, float, float>? sampleGroundHeight,
      float waterLevel,
      float oceanClearance = 0.5f)
    {
      return GenerateAutoPylonTowers(stationA, stationB, minPoles, maxPoleSpacing,
        sampleGroundHeight, waterLevel, oceanClearance, null, 0f);
    }

    public static List<Vector3> BuildControlPoints(
      Vector3 stationA,
      Vector3 stationB,
      IReadOnlyList<Vector3>? pylonTowers,
      RailTravelDirection direction)
    {
      var poleCount = pylonTowers?.Count ?? 0;
      var points = new List<Vector3>(poleCount + 2);

      if (direction == RailTravelDirection.Forward)
      {
        points.Add(stationA);
        for (var i = 0; i < poleCount; i++)
        {
          points.Add(pylonTowers![i]);
        }
        points.Add(stationB);
      }
      else
      {
        points.Add(stationB);
        for (var i = poleCount - 1; i >= 0; i--)
        {
          points.Add(pylonTowers![i]);
        }
        points.Add(stationA);
      }

      return points;
    }

    public static float ComputeTotalLength(IReadOnlyList<Vector3> controlPoints, int subdivisionsPerSegment = 4)
    {
      var evaluator = new RailSplineEvaluator();
      evaluator.Build(controlPoints, subdivisionsPerSegment);
      return evaluator.TotalLength;
    }

    public void Build(IReadOnlyList<Vector3> controlPoints, int subdivisionsPerSegment = 4)
    {
      _samples.Clear();
      _cumulativeLengths.Clear();
      TotalLength = 0f;

      if (controlPoints == null || controlPoints.Count == 0)
      {
        return;
      }

      if (controlPoints.Count == 1)
      {
        _samples.Add(controlPoints[0]);
        _cumulativeLengths.Add(0f);
        return;
      }

      var steps = Mathf.Max(1, subdivisionsPerSegment);
      _useSmoothTangents = steps > 1;
      var count = controlPoints.Count;

      _samples.Add(controlPoints[0]);
      _cumulativeLengths.Add(0f);

      for (var i = 0; i < count - 1; i++)
      {
        var p0 = i > 0 ? controlPoints[i - 1] : controlPoints[i];
        var p1 = controlPoints[i];
        var p2 = controlPoints[i + 1];
        var p3 = i + 2 < count ? controlPoints[i + 2] : controlPoints[i + 1];

        for (var s = 1; s <= steps; s++)
        {
          var t = s / (float)steps;
          var pt = steps == 1
            ? Vector3.Lerp(p1, p2, t)
            : EvaluateGuidewayPoint(p0, p1, p2, p3, t);

          var prev = _samples[_samples.Count - 1];
          TotalLength += Vector3.Distance(prev, pt);
          _samples.Add(pt);
          _cumulativeLengths.Add(TotalLength);
        }
      }
    }

    private static Vector3 EvaluateGuidewayPoint(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
      var run = HorizontalDistance(p1, p2);
      if (run <= 0.0001f) return Vector3.Lerp(p1, p2, t);

      var previousRun = HorizontalDistance(p0, p1);
      var nextRun = HorizontalDistance(p2, p3);
      var slope = (p2.y - p1.y) / run;
      var startSlope = previousRun > 0.0001f
        ? ((p1.y - p0.y) / previousRun * run + slope * previousRun) / (previousRun + run)
        : slope;
      var endSlope = nextRun > 0.0001f
        ? (slope * nextRun + (p3.y - p2.y) / nextRun * run) / (run + nextRun)
        : slope;
      var startTangentY = startSlope * run;
      var endTangentY = endSlope * run;
      var maxStartTangentY = 2f * Mathf.Max(Mathf.Abs(p1.y - p0.y), Mathf.Abs(p2.y - p1.y));
      var maxEndTangentY = 2f * Mathf.Max(Mathf.Abs(p2.y - p1.y), Mathf.Abs(p3.y - p2.y));
      startTangentY = Mathf.Clamp(startTangentY, -maxStartTangentY, maxStartTangentY);
      endTangentY = Mathf.Clamp(endTangentY, -maxEndTangentY, maxEndTangentY);
      var t2 = t * t;
      var t3 = t2 * t;
      var height = (2f * t3 - 3f * t2 + 1f) * p1.y +
                   (t3 - 2f * t2 + t) * startTangentY +
                   (-2f * t3 + 3f * t2) * p2.y +
                   (t3 - t2) * endTangentY;
      var linear = Vector3.Lerp(p1, p2, t);
      var point = EvaluateCatmullRom(p0, p1, p2, p3, t);
      var direction = new Vector2(p2.x - p1.x, p2.z - p1.z) / run;
      var before = new Vector2(p1.x - p0.x, p1.z - p0.z);
      var after = new Vector2(p3.x - p2.x, p3.z - p2.z);
      if (Mathf.Abs(direction.x * before.y - direction.y * before.x) <= 0.0001f &&
          Mathf.Abs(direction.x * after.y - direction.y * after.x) <= 0.0001f &&
          Vector2.Dot(direction, before) >= 0f && Vector2.Dot(direction, after) >= 0f)
      {
        point.x = linear.x;
        point.z = linear.z;
      }
      // The control polygon is a clearance envelope; smoothing must not sag below it.
      point.y = Mathf.Max(linear.y, height);
      return point;
    }

    public static Quaternion CreateYawQuaternion(float yawDegrees)
    {
      var halfRad = yawDegrees * Mathf.Deg2Rad * 0.5f;
      return new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
    }

    public static Quaternion CreateYawPitchQuaternion(float yawDegrees, float pitchDegrees)
    {
      var safePitch = Mathf.Clamp(
        float.IsNaN(pitchDegrees) || float.IsInfinity(pitchDegrees) ? 0f : pitchDegrees,
        -15f,
        15f);
      var halfYaw = yawDegrees * Mathf.Deg2Rad * 0.5f;
      var halfPitch = safePitch * Mathf.Deg2Rad * 0.5f;
      return new Quaternion(
        Mathf.Cos(halfYaw) * Mathf.Sin(halfPitch),
        Mathf.Sin(halfYaw) * Mathf.Cos(halfPitch),
        -Mathf.Sin(halfYaw) * Mathf.Sin(halfPitch),
        Mathf.Cos(halfYaw) * Mathf.Cos(halfPitch));
    }

    public static float ComputePitchDegrees(Vector3 from, Vector3 to)
    {
      var delta = to - from;
      var horizontalDistance = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
      if (horizontalDistance <= 0.0001f)
      {
        return 0f;
      }

      return Mathf.Clamp(
        -Mathf.Atan2(delta.y, horizontalDistance) * Mathf.Rad2Deg,
        -15f,
        15f);
    }

    public static Vector3 CreateYawForward(float yawDegrees)
    {
      var rad = yawDegrees * Mathf.Deg2Rad;
      return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
    }

    public RailPose EvaluateAtDistance(float distance, float verticalOffset = 0f, float fallbackYawDegrees = 0f)
    {
      if (_samples.Count == 0)
      {
        var fallbackFwd = CreateYawForward(fallbackYawDegrees);
        return new RailPose
        {
          Position = new Vector3(0f, verticalOffset, 0f),
          Rotation = CreateYawQuaternion(fallbackYawDegrees),
          YawDegrees = fallbackYawDegrees,
          HorizontalTangent = fallbackFwd,
          TravelDirection = fallbackFwd,
          ProgressDistance = 0f,
          NormalizedProgress = 0f,
          VerticalOffset = verticalOffset,
          IsComplete = true
        };
      }

      if (_samples.Count == 1 || TotalLength <= 0.0001f)
      {
        var pos = _samples[0] + new Vector3(0f, verticalOffset, 0f);
        var fallbackFwd = CreateYawForward(fallbackYawDegrees);
        return new RailPose
        {
          Position = pos,
          Rotation = CreateYawQuaternion(fallbackYawDegrees),
          YawDegrees = fallbackYawDegrees,
          HorizontalTangent = fallbackFwd,
          TravelDirection = fallbackFwd,
          ProgressDistance = 0f,
          NormalizedProgress = 1f,
          VerticalOffset = verticalOffset,
          IsComplete = true
        };
      }

      var clampedDist = float.IsNaN(distance) || float.IsInfinity(distance)
        ? 0f
        : Mathf.Clamp(distance, 0f, TotalLength);

      var segmentIndex = FindSegmentIndex(clampedDist);
      var segStartLen = _cumulativeLengths[segmentIndex];
      var segEndLen = _cumulativeLengths[segmentIndex + 1];
      var segLen = segEndLen - segStartLen;
      var localT = segLen > 0.00001f ? Mathf.Clamp01((clampedDist - segStartLen) / segLen) : 0f;

      var a = _samples[segmentIndex];
      var b = _samples[segmentIndex + 1];
      var position = Vector3.Lerp(a, b, localT);
      position.y += verticalOffset;

      Vector3 blendedHorizontal;
      if (_useSmoothTangents)
      {
        var startTangent = ComputeBisectedSampleTangent(segmentIndex);
        var endTangent = ComputeBisectedSampleTangent(segmentIndex + 1);
        blendedHorizontal = Vector3.Lerp(startTangent, endTangent, localT);
        if (blendedHorizontal.sqrMagnitude <= 0.000001f)
        {
          var rawTangent = b - a;
          blendedHorizontal = new Vector3(rawTangent.x, 0f, rawTangent.z);
        }
      }
      else
      {
        var rawTangent = b - a;
        blendedHorizontal = new Vector3(rawTangent.x, 0f, rawTangent.z);
      }

      float yaw;
      Vector3 normalizedHorizontal;

      if (blendedHorizontal.sqrMagnitude > 0.000001f)
      {
        normalizedHorizontal = blendedHorizontal.normalized;
        yaw = Mathf.Atan2(normalizedHorizontal.x, normalizedHorizontal.z) * Mathf.Rad2Deg;
      }
      else
      {
        yaw = fallbackYawDegrees;
        normalizedHorizontal = CreateYawForward(fallbackYawDegrees);
      }

      var pitch = ComputePitchDegrees(a, b);
      var rawSeg = b - a;
      var travelDirection = rawSeg.sqrMagnitude > 0.000001f
        ? rawSeg.normalized
        : normalizedHorizontal;

      return new RailPose
      {
        Position = position,
        Rotation = CreateYawPitchQuaternion(yaw, pitch),
        YawDegrees = yaw,
        PitchDegrees = pitch,
        HorizontalTangent = normalizedHorizontal,
        TravelDirection = travelDirection,
        ProgressDistance = clampedDist,
        NormalizedProgress = Mathf.Clamp01(clampedDist / TotalLength),
        VerticalOffset = verticalOffset,
        IsComplete = clampedDist >= TotalLength - 0.0001f
      };
    }

    private Vector3 ComputeBisectedSampleTangent(int sampleIndex)
    {
      var hasPrev = sampleIndex > 0;
      var hasNext = sampleIndex < _samples.Count - 1;

      var inDir = hasPrev
        ? RailPylonBeamMath.NormalizeHorizontal(_samples[sampleIndex] - _samples[sampleIndex - 1])
        : Vector3.zero;
      var outDir = hasNext
        ? RailPylonBeamMath.NormalizeHorizontal(_samples[sampleIndex + 1] - _samples[sampleIndex])
        : Vector3.zero;

      if (inDir.sqrMagnitude > 0.000001f && outDir.sqrMagnitude > 0.000001f)
      {
        var bisected = RailPylonBeamMath.NormalizeHorizontal(inDir + outDir);
        if (bisected.sqrMagnitude > 0.000001f)
        {
          return bisected;
        }
        return outDir;
      }

      if (outDir.sqrMagnitude > 0.000001f) return outDir;
      if (inDir.sqrMagnitude > 0.000001f) return inDir;
      return Vector3.zero;
    }

    private int FindSegmentIndex(float distance)
    {
      var low = 0;
      var high = _cumulativeLengths.Count - 2;

      while (low <= high)
      {
        var mid = low + ((high - low) >> 1);
        if (_cumulativeLengths[mid] <= distance && distance <= _cumulativeLengths[mid + 1])
        {
          return mid;
        }

        if (_cumulativeLengths[mid] < distance)
        {
          low = mid + 1;
        }
        else
        {
          high = mid - 1;
        }
      }

      return Mathf.Clamp(low, 0, _cumulativeLengths.Count - 2);
    }

    /// <summary>
    /// Standard centripetal-like uniform Catmull-Rom interpolation (tension = 0.5).
    /// </summary>
    public static Vector3 EvaluateCatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
      var t2 = t * t;
      var t3 = t2 * t;
      return 0.5f * (
        (2f * p1) +
        (-p0 + p2) * t +
        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
        (-p0 + 3f * p1 - 3f * p2 + p3) * t3
      );
    }
  }
}
