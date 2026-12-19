using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  [Serializable]
  public struct RailObstacleSnapshot
  {
    public Bounds Bounds;
  }

  /// <summary>
  /// Builds a stable, distance-based vertical clearance profile from precomputed
  /// route and obstacle snapshots. Integration adapters provide snapshots; this
  /// class owns the shared rail clearance rules.
  /// </summary>
  public sealed class RailObstacleClearanceProfile
  {
    private readonly List<float> _cumulativeLengths = new();
    private readonly List<RailObstacleProfileSegment> _segments = new();
    private float _totalLength;

    private readonly struct RailObstacleProfileSegment
    {
      public readonly float StartDistance;
      public readonly float EndDistance;
      public readonly float Lift;
      public readonly float RampDistance;

      public RailObstacleProfileSegment(float startDistance, float endDistance, float lift, float rampDistance)
      {
        StartDistance = startDistance;
        EndDistance = endDistance;
        Lift = lift;
        RampDistance = rampDistance;
      }
    }

    public void Build(
      IReadOnlyList<Vector3> routePoints,
      IReadOnlyList<RailObstacleSnapshot> obstacles,
      float railHeight,
      float clearance,
      float rampDistance)
    {
      _segments.Clear();
      _cumulativeLengths.Clear();
      _totalLength = 0f;
      if (routePoints == null || routePoints.Count < 2)
      {
        return;
      }

      _cumulativeLengths.Add(0f);
      for (var i = 0; i < routePoints.Count - 1; i++)
      {
        var length = Vector3.Distance(routePoints[i], routePoints[i + 1]);
        _totalLength += length;
        _cumulativeLengths.Add(_totalLength);
      }

      var safeRailHeight = float.IsNaN(railHeight) || float.IsInfinity(railHeight) ? 0f : railHeight;
      var safeClearance = Mathf.Max(0f, float.IsNaN(clearance) || float.IsInfinity(clearance) ? 0f : clearance);
      var safeRamp = Mathf.Max(1f, float.IsNaN(rampDistance) || float.IsInfinity(rampDistance) ? 1f : rampDistance);

      for (var i = 0; i < obstacles.Count; i++)
      {
        var bounds = obstacles[i].Bounds;
        if (!RailSplineEvaluator.IsFinite(bounds.center) ||
            !RailSplineEvaluator.IsFinite(bounds.size))
        {
          continue;
        }

        var top = bounds.max.y;
        if (top <= safeRailHeight + safeClearance)
        {
          continue;
        }

        if (!TryProjectBoundsToRoute(routePoints, bounds, out var startDistance, out var endDistance))
        {
          continue;
        }

        var lift = top - safeRailHeight + safeClearance;
        _segments.Add(new RailObstacleProfileSegment(
          startDistance,
          endDistance,
          lift,
          safeRamp));
      }
    }

    public float Evaluate(float progressDistance)
    {
      if (_segments.Count == 0 || float.IsNaN(progressDistance) || float.IsInfinity(progressDistance))
      {
        return 0f;
      }

      var result = 0f;
      for (var i = 0; i < _segments.Count; i++)
      {
        var segment = _segments[i];
        var before = segment.StartDistance - segment.RampDistance;
        var after = segment.EndDistance + segment.RampDistance;
        if (progressDistance < before || progressDistance > after)
        {
          continue;
        }

        float lift;
        if (progressDistance < segment.StartDistance)
        {
          lift = Mathf.InverseLerp(before, segment.StartDistance, progressDistance) * segment.Lift;
        }
        else if (progressDistance > segment.EndDistance)
        {
          var denominator = Mathf.Max(0.0001f, after - segment.EndDistance);
          lift = Mathf.Clamp01((after - progressDistance) / denominator) * segment.Lift;
        }
        else
        {
          lift = segment.Lift;
        }

        result = Mathf.Max(result, lift);
      }

      return result;
    }

    private bool TryProjectBoundsToRoute(
      IReadOnlyList<Vector3> routePoints,
      Bounds bounds,
      out float startDistance,
      out float endDistance)
    {
      startDistance = _totalLength;
      endDistance = 0f;
      var found = false;

      var cumulative = 0f;
      for (var i = 0; i < routePoints.Count - 1; i++)
      {
        var a = routePoints[i];
        var b = routePoints[i + 1];
        var segment = b - a;
        var segmentLength = segment.magnitude;
        if (segmentLength <= 0.0001f)
        {
          continue;
        }

        var steps = Mathf.CeilToInt(segmentLength / 2f);
        for (var step = 0; step <= steps; step++)
        {
          var t = step / (float)steps;
          var point = Vector3.Lerp(a, b, t);
          var horizontal = new Vector3(point.x, bounds.center.y, point.z);
          if (!ContainsHorizontal(bounds, horizontal))
          {
            continue;
          }

          var distance = cumulative + segmentLength * t;
          if (!found || distance < startDistance)
          {
            startDistance = distance;
          }

          if (!found || distance > endDistance)
          {
            endDistance = distance;
          }

          found = true;
        }

        cumulative += segmentLength;
      }

      if (!found)
      {
        return false;
      }

      var sizePadding = 2f;
      startDistance = Mathf.Max(0f, startDistance - sizePadding);
      endDistance = Mathf.Min(_totalLength, endDistance + sizePadding);
      return endDistance >= startDistance;
    }

    private static bool ContainsHorizontal(Bounds bounds, Vector3 point)
    {
      var min = bounds.min;
      var max = bounds.max;
      return point.x >= min.x && point.x <= max.x && point.z >= min.z && point.z <= max.z;
    }
  }
}
