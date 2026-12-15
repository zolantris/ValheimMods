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

    public static bool ValidateGuidePoles(
      Vector3 stationA,
      Vector3 stationB,
      IReadOnlyList<Vector3>? guidePoles,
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
        reason = "Minimum guide poles cannot be negative.";
        return false;
      }

      if (maxPoleSpacing <= 0f || float.IsNaN(maxPoleSpacing) || float.IsInfinity(maxPoleSpacing))
      {
        reason = "Max pole spacing must be positive and finite.";
        return false;
      }

      var poleCount = guidePoles?.Count ?? 0;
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
        var pole = guidePoles![i];
        if (!IsFinite(pole))
        {
          reason = $"Guide pole at index {i} has non-finite coordinates.";
          return false;
        }

        var spanSq = (pole - prev).sqrMagnitude;
        if (spanSq < minSpanSq)
        {
          reason = $"Guide pole at index {i} overlaps the previous point.";
          return false;
        }

        if (spanSq > maxSpacingSq)
        {
          reason = $"Span to guide pole {i} ({Mathf.Sqrt(spanSq):F1}m) exceeds max spacing ({maxPoleSpacing:F1}m).";
          return false;
        }

        prev = pole;
      }

      var finalSpanSq = (stationB - prev).sqrMagnitude;
      if (finalSpanSq < minSpanSq)
      {
        reason = "Final guide pole overlaps the destination station.";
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

    public static List<Vector3> GenerateAutoGuidePoles(
      Vector3 stationA,
      Vector3 stationB,
      int minPoles,
      float maxPoleSpacing)
    {
      return GenerateAutoGuidePoles(stationA, stationB, minPoles, maxPoleSpacing, null, 0f);
    }

    public static List<Vector3> GenerateAutoGuidePoles(
      Vector3 stationA,
      Vector3 stationB,
      int minPoles,
      float maxPoleSpacing,
      Func<float, float, float>? sampleGroundHeight,
      float waterLevel,
      float oceanClearance = 0.5f)
    {
      var result = new List<Vector3>();
      if (!IsFinite(stationA) || !IsFinite(stationB) ||
          maxPoleSpacing <= 0f || float.IsNaN(maxPoleSpacing) || float.IsInfinity(maxPoleSpacing))
      {
        return result;
      }

      var dist = Vector3.Distance(stationA, stationB);
      var requiredSpans = Mathf.Max(1, Mathf.CeilToInt(dist / maxPoleSpacing));
      var poleCount = Mathf.Max(Mathf.Max(0, minPoles), requiredSpans - 1);

      if (sampleGroundHeight == null)
      {
        for (var i = 1; i <= poleCount; i++)
        {
          var t = i / (float)(poleCount + 1);
          result.Add(Vector3.Lerp(stationA, stationB, t));
        }

        return result;
      }

      var hasWater = !float.IsNaN(waterLevel) && !float.IsInfinity(waterLevel);
      var safeClearance = float.IsNaN(oceanClearance) || float.IsInfinity(oceanClearance) ? 0f : oceanClearance;

      Vector3 ResolveTerrainPole(Vector3 rawPos)
      {
        var sampledY = sampleGroundHeight(rawPos.x, rawPos.z);
        if (float.IsNaN(sampledY) || float.IsInfinity(sampledY))
        {
          return rawPos;
        }

        var targetY = hasWater && sampledY < waterLevel
          ? waterLevel + safeClearance
          : sampledY;
        return new Vector3(rawPos.x, targetY, rawPos.z);
      }

      for (var i = 1; i <= poleCount; i++)
      {
        var t = i / (float)(poleCount + 1);
        result.Add(ResolveTerrainPole(Vector3.Lerp(stationA, stationB, t)));
      }

      // Steep terrain can stretch a 3D span beyond maxPoleSpacing; subdivide any oversized span.
      var maxSpacingSq = maxPoleSpacing * maxPoleSpacing;
      var refined = new List<Vector3>(result.Count);
      var prev = stationA;

      for (var i = 0; i <= result.Count; i++)
      {
        var next = i < result.Count ? result[i] : stationB;
        var spanSq = (next - prev).sqrMagnitude;
        if (spanSq > maxSpacingSq)
        {
          var spanDist = Mathf.Sqrt(spanSq);
          var subSpans = Mathf.Min(8, Mathf.Max(2, Mathf.CeilToInt(spanDist / maxPoleSpacing)));
          for (var s = 1; s < subSpans; s++)
          {
            var st = s / (float)subSpans;
            refined.Add(ResolveTerrainPole(Vector3.Lerp(prev, next, st)));
          }
        }

        if (i < result.Count)
        {
          refined.Add(next);
        }

        prev = next;
      }

      return refined;
    }

    public static List<Vector3> BuildControlPoints(
      Vector3 stationA,
      Vector3 stationB,
      IReadOnlyList<Vector3>? guidePoles,
      RailTravelDirection direction)
    {
      var poleCount = guidePoles?.Count ?? 0;
      var points = new List<Vector3>(poleCount + 2);

      if (direction == RailTravelDirection.Forward)
      {
        points.Add(stationA);
        for (var i = 0; i < poleCount; i++)
        {
          points.Add(guidePoles![i]);
        }
        points.Add(stationB);
      }
      else
      {
        points.Add(stationB);
        for (var i = poleCount - 1; i >= 0; i--)
        {
          points.Add(guidePoles![i]);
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
            : EvaluateCatmullRom(p0, p1, p2, p3, t);

          var prev = _samples[_samples.Count - 1];
          TotalLength += Vector3.Distance(prev, pt);
          _samples.Add(pt);
          _cumulativeLengths.Add(TotalLength);
        }
      }
    }

    public static Quaternion CreateYawQuaternion(float yawDegrees)
    {
      var halfRad = yawDegrees * Mathf.Deg2Rad * 0.5f;
      return new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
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
        return new RailPose
        {
          Position = new Vector3(0f, verticalOffset, 0f),
          Rotation = CreateYawQuaternion(fallbackYawDegrees),
          YawDegrees = fallbackYawDegrees,
          HorizontalTangent = CreateYawForward(fallbackYawDegrees),
          ProgressDistance = 0f,
          NormalizedProgress = 0f,
          VerticalOffset = verticalOffset,
          IsComplete = true
        };
      }

      if (_samples.Count == 1 || TotalLength <= 0.0001f)
      {
        var pos = _samples[0] + new Vector3(0f, verticalOffset, 0f);
        return new RailPose
        {
          Position = pos,
          Rotation = CreateYawQuaternion(fallbackYawDegrees),
          YawDegrees = fallbackYawDegrees,
          HorizontalTangent = CreateYawForward(fallbackYawDegrees),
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

      return new RailPose
      {
        Position = position,
        Rotation = CreateYawQuaternion(yaw),
        YawDegrees = yaw,
        HorizontalTangent = normalizedHorizontal,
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
