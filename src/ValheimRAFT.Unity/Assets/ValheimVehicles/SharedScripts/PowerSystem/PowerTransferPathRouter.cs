// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;

namespace ValheimVehicles.SharedScripts.PowerSystem
{
  /// <summary>
  /// Pure shortest-distance router for power transfer visuals.
  /// Prefers routing through nearby <see cref="PowerPylonData"/> relays (pylon-first,
  /// shortest Euclidean distance wins) and falls back to a direct arc when no pylon chain connects.
  /// </summary>
  public static class PowerTransferPathRouter
  {
    /// <summary>
    /// Computes the shortest-distance pylon-first path from <paramref name="startPos"/> to
    /// <paramref name="targetPos"/> and appends one <see cref="PowerTransferVisualEvent"/> per hop.
    /// Returns the number of hop events emitted.
    /// </summary>
    public static int EmitRoutedTransferEvents(
      Vector3 startPos,
      float startRange,
      Vector3 targetPos,
      float targetRange,
      string channel,
      IReadOnlyList<PowerPylonData>? pylons,
      bool isCharging,
      float energyTransferred,
      List<PowerTransferVisualEvent> outEvents)
    {
      if (outEvents == null) return 0;

      var waypoints = ComputeShortestPylonPath(startPos, startRange, targetPos, targetRange, channel, pylons);
      var emitted = 0;
      for (var i = 0; i < waypoints.Count - 1; i++)
      {
        outEvents.Add(new PowerTransferVisualEvent(
          waypoints[i],
          waypoints[i + 1],
          isCharging,
          energyTransferred));
        emitted++;
      }

      return emitted;
    }

    /// <summary>
    /// Returns the ordered list of waypoints from <paramref name="startPos"/> to <paramref name="targetPos"/>.
    /// If one or more compatible pylons form a valid chain between start and target, returns the
    /// shortest-distance pylon chain; otherwise returns <c>[startPos, targetPos]</c>.
    /// </summary>
    public static List<Vector3> ComputeShortestPylonPath(
      Vector3 startPos,
      float startRange,
      Vector3 targetPos,
      float targetRange,
      string channel,
      IReadOnlyList<PowerPylonData>? pylons)
    {
      if (pylons == null || pylons.Count == 0)
      {
        return new List<Vector3>(2) { startPos, targetPos };
      }

      var validPylons = new List<PowerPylonData>(pylons.Count);
      for (var i = 0; i < pylons.Count; i++)
      {
        var p = pylons[i];
        if (p == null || !p.IsActive) continue;
        if (!PowerSystemComputeData.AreChannelsCompatible(channel, p.Channel)) continue;
        validPylons.Add(p);
      }

      if (validPylons.Count == 0)
      {
        return new List<Vector3>(2) { startPos, targetPos };
      }

      var pylonCount = validPylons.Count;
      var startIdx = pylonCount;
      var targetIdx = pylonCount + 1;
      var totalNodes = pylonCount + 2;

      var positions = new Vector3[totalNodes];
      var ranges = new float[totalNodes];
      for (var i = 0; i < pylonCount; i++)
      {
        positions[i] = validPylons[i].Position;
        ranges[i] = SanitizeRange(validPylons[i].ConnectionRange);
      }
      positions[startIdx] = startPos;
      ranges[startIdx] = SanitizeRange(startRange);
      positions[targetIdx] = targetPos;
      ranges[targetIdx] = SanitizeRange(targetRange);

      var dist = new float[totalNodes];
      var prev = new int[totalNodes];
      var visited = new bool[totalNodes];
      for (var i = 0; i < totalNodes; i++)
      {
        dist[i] = float.PositiveInfinity;
        prev[i] = -1;
      }

      dist[startIdx] = 0f;

      // Dijkstra without a direct start->target edge so pylon-first routing always wins when reachable.
      for (var iter = 0; iter < totalNodes; iter++)
      {
        var u = -1;
        var bestDist = float.PositiveInfinity;
        for (var i = 0; i < totalNodes; i++)
        {
          if (!visited[i] && dist[i] < bestDist)
          {
            bestDist = dist[i];
            u = i;
          }
        }

        if (u == -1 || u == targetIdx) break;
        visited[u] = true;

        for (var v = 0; v < totalNodes; v++)
        {
          if (visited[v] || v == u) continue;
          // Disallow direct start->target edge so at least one pylon is used if any pylon path exists.
          if (u == startIdx && v == targetIdx) continue;

          var maxRange = ranges[u] >= ranges[v] ? ranges[u] : ranges[v];
          if (maxRange <= 0f) continue;

          var delta = positions[v] - positions[u];
          var sqrDist = delta.sqrMagnitude;
          if (sqrDist > maxRange * maxRange) continue;

          var edgeCost = Mathf.Sqrt(sqrDist);
          var alt = dist[u] + edgeCost;
          if (alt < dist[v])
          {
            dist[v] = alt;
            prev[v] = u;
          }
        }
      }

      if (float.IsPositiveInfinity(dist[targetIdx]))
      {
        return new List<Vector3>(2) { startPos, targetPos };
      }

      var path = new List<Vector3>();
      var curr = targetIdx;
      while (curr != -1)
      {
        path.Add(positions[curr]);
        curr = prev[curr];
      }
      path.Reverse();
      return path;
    }

    /// <summary>
    /// Returns the nearest channel-compatible node from <paramref name="candidates"/> by squared distance.
    /// </summary>
    public static T? FindNearestNode<T>(
      Vector3 originPos,
      IReadOnlyList<T>? candidates,
      string channel) where T : PowerSystemComputeData
    {
      if (candidates == null || candidates.Count == 0) return null;

      T? best = null;
      var bestSqr = float.PositiveInfinity;
      for (var i = 0; i < candidates.Count; i++)
      {
        var candidate = candidates[i];
        if (candidate == null) continue;
        if (!PowerSystemComputeData.AreChannelsCompatible(channel, candidate.Channel)) continue;

        var sqr = (candidate.Position - originPos).sqrMagnitude;
        if (sqr < bestSqr)
        {
          bestSqr = sqr;
          best = candidate;
        }
      }

      return best;
    }

    /// <summary>
    /// Returns the nearest in-range pylon if one exists; otherwise returns the nearest storage.
    /// Shortest distance wins within each tier.
    /// </summary>
    public static PowerSystemComputeData? FindNearestPylonOrStorage(
      Vector3 originPos,
      float originRange,
      string channel,
      IReadOnlyList<PowerPylonData>? pylons,
      IReadOnlyList<PowerStorageData>? storages)
    {
      var safeOriginRange = SanitizeRange(originRange);
      PowerPylonData? bestPylon = null;
      var bestPylonSqr = float.PositiveInfinity;

      if (pylons != null)
      {
        for (var i = 0; i < pylons.Count; i++)
        {
          var p = pylons[i];
          if (p == null || !p.IsActive) continue;
          if (!PowerSystemComputeData.AreChannelsCompatible(channel, p.Channel)) continue;

          var pRange = SanitizeRange(p.ConnectionRange);
          var maxRange = safeOriginRange >= pRange ? safeOriginRange : pRange;
          if (maxRange <= 0f) continue;

          var sqr = (p.Position - originPos).sqrMagnitude;
          if (sqr <= maxRange * maxRange && sqr < bestPylonSqr)
          {
            bestPylonSqr = sqr;
            bestPylon = p;
          }
        }
      }

      if (bestPylon != null)
      {
        return bestPylon;
      }

      return FindNearestNode(originPos, storages, channel);
    }

    private static float SanitizeRange(float range)
    {
      return range > 0f && !float.IsNaN(range) && !float.IsInfinity(range) ? range : 0f;
    }
  }
}
