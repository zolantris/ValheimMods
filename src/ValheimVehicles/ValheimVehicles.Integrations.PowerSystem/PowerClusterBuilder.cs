// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.Integrations.PowerSystem
{
  /// <summary>
  /// Pure clustering logic for grouping power network nodes into connected clusters.
  /// Nodes sharing the same non-zero vehicle ID always join the same cluster regardless
  /// of world-space distance; otherwise nodes join when within <paramref name="maxJoinSqr"/>.
  /// </summary>
  public static class PowerClusterBuilder
  {
    /// <summary>
    /// Returns true if two power nodes should be connected in the same power cluster.
    /// </summary>
    public static bool ShouldJoinCluster(
      Vector3 positionA,
      int vehicleIdA,
      Vector3 positionB,
      int vehicleIdB,
      float maxJoinSqr)
    {
      if (vehicleIdA != 0 && vehicleIdA == vehicleIdB)
      {
        return true;
      }

      return (positionA - positionB).sqrMagnitude <= maxJoinSqr;
    }

    /// <summary>
    /// Partitions <paramref name="nodes"/> into connected power clusters using BFS.
    /// </summary>
    public static List<List<T>> BuildClusters<T>(
      IReadOnlyList<T> nodes,
      Func<T, Vector3> getPosition,
      Func<T, int> getVehicleId,
      float maxJoinSqr)
    {
      var clusters = new List<List<T>>();
      if (nodes == null || nodes.Count == 0)
      {
        return clusters;
      }

      var count = nodes.Count;
      var positions = new Vector3[count];
      var vehicleIds = new int[count];
      for (var i = 0; i < count; i++)
      {
        positions[i] = getPosition(nodes[i]);
        vehicleIds[i] = getVehicleId(nodes[i]);
      }

      var visited = new bool[count];
      var pending = new Queue<int>();

      for (var seed = 0; seed < count; seed++)
      {
        if (visited[seed]) continue;

        var cluster = new List<T>();
        visited[seed] = true;
        pending.Enqueue(seed);

        while (pending.Count > 0)
        {
          var currentIdx = pending.Dequeue();
          cluster.Add(nodes[currentIdx]);

          var currentPos = positions[currentIdx];
          var currentVehicleId = vehicleIds[currentIdx];

          for (var otherIdx = 0; otherIdx < count; otherIdx++)
          {
            if (visited[otherIdx]) continue;

            if (ShouldJoinCluster(currentPos, currentVehicleId, positions[otherIdx], vehicleIds[otherIdx], maxJoinSqr))
            {
              visited[otherIdx] = true;
              pending.Enqueue(otherIdx);
            }
          }
        }

        clusters.Add(cluster);
      }

      return clusters;
    }
  }
}
