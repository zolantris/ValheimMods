using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Compares elevated and lateral guideways by their complete three-dimensional travel distance.
  /// Terrain is sampled at metre intervals; explicit obstacle bounds also contribute exact edge crossings.
  /// </summary>
  public static class RailAutoRoutePlanner
  {
    public static List<Vector3> Generate(
      Vector3 start, Vector3 end, int minPoles, float maxSpacing,
      Func<float, float, float>? sampleGroundHeight, float waterLevel, float oceanClearance,
      IReadOnlyList<RailObstacleSnapshot>? obstacles, float obstacleClearance, float maxSlope)
    {
      List<Vector3> Elevated(Vector3 a, Vector3 b, int minimum)
      {
        return RailSplineEvaluator.GenerateElevatedPylonTowers(a, b, minimum, maxSpacing,
          sampleGroundHeight, waterLevel, oceanClearance, obstacles, obstacleClearance, maxSlope);
      }

      var direct = Elevated(start, end, minPoles);
      if (!RailSplineEvaluator.IsFinite(start) || !RailSplineEvaluator.IsFinite(end) ||
          maxSpacing <= 0f || float.IsNaN(maxSpacing) || float.IsInfinity(maxSpacing) ||
          (end - start).sqrMagnitude <= 0.000001f)
      {
        return direct;
      }
      var flat = RailPylonBeamMath.NormalizeHorizontal(end - start);
      if (flat == Vector3.zero || (sampleGroundHeight == null && (obstacles == null || obstacles.Count == 0)))
      {
        return direct;
      }

      var bestLength = Length(start, end, direct);
      if (bestLength <= Vector3.Distance(start, end) + 0.001f) return direct;
      var padding = float.IsNaN(obstacleClearance) || float.IsInfinity(obstacleClearance)
        ? 2f
        : Mathf.Max(0f, obstacleClearance);
      var nodes = new List<Vector3> { start, end };
      void AddNode(float x, float z)
      {
        var t = Mathf.Clamp01(Vector3.Dot(new Vector3(x - start.x, 0f, z - start.z), flat) /
                              Mathf.Max(0.0001f, Vector3.Dot(end - start, flat)));
        var y = Mathf.Lerp(start.y, end.y, t);
        var ground = sampleGroundHeight != null ? sampleGroundHeight(x, z) : float.NaN;
        if (!float.IsNaN(ground) && !float.IsInfinity(ground)) y = Mathf.Max(y, ground);
        if (!float.IsNaN(waterLevel) && !float.IsInfinity(waterLevel) &&
            start.y >= waterLevel && end.y >= waterLevel)
        {
          y = Mathf.Max(y, waterLevel + (float.IsNaN(oceanClearance) || float.IsInfinity(oceanClearance)
            ? 0f : Mathf.Max(0f, oceanClearance)));
        }
        if (obstacles != null)
        {
          for (var i = 0; i < obstacles.Count; i++)
          {
            var bounds = obstacles[i].Bounds;
            if (x >= bounds.min.x - padding && x <= bounds.max.x + padding &&
                z >= bounds.min.z - padding && z <= bounds.max.z + padding)
            {
              y = Mathf.Max(y, bounds.max.y + padding);
            }
          }
        }
        var point = new Vector3(x, y, z);
        for (var i = 0; i < nodes.Count; i++)
        {
          if ((nodes[i] - point).sqrMagnitude < 0.0001f) return;
        }
        if (Vector3.Distance(start, point) + Vector3.Distance(point, end) < bestLength)
        {
          nodes.Add(point);
        }
      }

      if (obstacles != null)
      {
        for (var i = 0; i < obstacles.Count; i++)
        {
          var bounds = obstacles[i].Bounds;
          if (!RailSplineEvaluator.IsFinite(bounds.center) || !RailSplineEvaluator.IsFinite(bounds.size)) continue;
          var margin = padding * 2f + 1f;
          AddNode(bounds.min.x - margin, bounds.min.z - margin);
          AddNode(bounds.min.x - margin, bounds.max.z + margin);
          AddNode(bounds.max.x + margin, bounds.min.z - margin);
          AddNode(bounds.max.x + margin, bounds.max.z + margin);
        }
      }
      if (sampleGroundHeight != null)
      {
        var side = new Vector3(-flat.z, 0f, flat.x);
        var width = Mathf.Max(4f, Vector3.Dot(end - start, flat) / 8f);
        // Bounded lateral probes also find routes around terrain without collider snapshots.
        for (var scale = 1; scale <= 4; scale *= 2)
        {
          for (var sign = -1; sign <= 1; sign += 2)
          {
            var offset = side * (width * scale * sign);
            var a = Vector3.Lerp(start, end, 1f / 3f) + offset;
            var b = Vector3.Lerp(start, end, 2f / 3f) + offset;
            AddNode(a.x, a.z);
            AddNode(b.x, b.z);
          }
        }
      }

      var costs = new float[nodes.Count];
      var previous = new int[nodes.Count];
      var visited = new bool[nodes.Count];
      var edges = new Dictionary<(int, int), List<Vector3>>();
      for (var i = 0; i < nodes.Count; i++)
      {
        costs[i] = float.PositiveInfinity;
        previous[i] = -1;
      }
      costs[0] = 0f;
      costs[1] = bestLength;
      previous[1] = 0;
      edges[(0, 1)] = direct;
      while (true)
      {
        var current = -1;
        var shortest = float.PositiveInfinity;
        for (var i = 0; i < nodes.Count; i++)
        {
          var estimate = costs[i] + Vector3.Distance(nodes[i], end);
          if (!visited[i] && estimate < shortest)
          {
            shortest = estimate;
            current = i;
          }
        }
        if (current < 0 || current == 1) break;
        visited[current] = true;
        for (var next = 1; next < nodes.Count; next++)
        {
          if (visited[next] || current == next ||
              costs[current] + Vector3.Distance(nodes[current], nodes[next]) +
              Vector3.Distance(nodes[next], end) >= costs[1]) continue;
          var poles = Elevated(nodes[current], nodes[next], 0);
          var candidate = costs[current] + Length(nodes[current], nodes[next], poles);
          if (candidate >= costs[next]) continue;
          costs[next] = candidate;
          previous[next] = current;
          edges[(current, next)] = poles;
        }
      }
      if (previous[1] == 0) return direct;

      var order = new List<int>();
      for (var node = 1; node >= 0; node = previous[node]) order.Add(node);
      order.Reverse();
      var detour = new List<Vector3>();
      for (var i = 1; i < order.Count; i++)
      {
        detour.AddRange(edges[(order[i - 1], order[i])]);
        if (order[i] != 1) detour.Add(nodes[order[i]]);
      }
      while (detour.Count < Mathf.Max(0, minPoles))
      {
        var longest = -1;
        var length = 0f;
        var a = start;
        for (var i = 0; i <= detour.Count; i++)
        {
          var b = i < detour.Count ? detour[i] : end;
          if ((b - a).sqrMagnitude > length)
          {
            longest = i;
            length = (b - a).sqrMagnitude;
          }
          a = b;
        }
        detour.Insert(longest, (longest == 0 ? start : detour[longest - 1]) * 0.5f +
                               (longest == detour.Count ? end : detour[longest]) * 0.5f);
      }
      if (Length(start, end, detour) >= bestLength ||
          !IsClear(start, end, detour, sampleGroundHeight, obstacles, padding))
      {
        return direct;
      }
      return detour;
    }

    private static float Length(Vector3 a, Vector3 b, IReadOnlyList<Vector3> poles)
    {
      return RailSplineEvaluator.ComputeTotalLength(
        RailSplineEvaluator.BuildControlPoints(a, b, poles, RailTravelDirection.Forward));
    }

    private static bool IsClear(
      Vector3 a, Vector3 b, IReadOnlyList<Vector3> poles,
      Func<float, float, float>? ground, IReadOnlyList<RailObstacleSnapshot>? obstacles, float padding)
    {
      var evaluator = new RailSplineEvaluator();
      evaluator.Build(RailSplineEvaluator.BuildControlPoints(a, b, poles, RailTravelDirection.Forward), 16);
      var bounds = new List<Bounds>();
      if (obstacles != null)
      {
        for (var i = 0; i < obstacles.Count; i++) bounds.Add(obstacles[i].Bounds);
      }
      if (RailRouteSafetyMath.RouteBoxIntersectsBounds(
            evaluator.Samples, Vector3.one * (padding * 1.99f), bounds)) return false;
      if (ground == null) return true;
      for (var i = 0; i < evaluator.Samples.Count - 1; i++)
      {
        var start = evaluator.Samples[i];
        var end = evaluator.Samples[i + 1];
        var steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(start, end)));
        for (var s = 0; s <= steps; s++)
        {
          var point = Vector3.Lerp(start, end, s / (float)steps);
          if ((point - a).sqrMagnitude < 1f || (point - b).sqrMagnitude < 1f) continue;
          if (ground(point.x, point.z) > point.y + 0.001f) return false;
        }
      }
      return true;
    }
  }
}
