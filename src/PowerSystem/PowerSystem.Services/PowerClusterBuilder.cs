// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using PowerSystem.Compute;
using PowerSystem.Enums;

namespace PowerSystem.Services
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
    /// Channel- and sharing-aware cluster join check.
    /// - Nodes on the same vehicle always join their internal vehicle cluster.
    /// - Nodes on different channels never join.
    /// - Cross-boundary (vehicle↔base or vehicle↔vehicle) nodes only merge into a single
    ///   cluster when both are opted into <see cref="PowerSharingMode.Shared"/>; otherwise
    ///   they remain separate clusters so one-way Base→Vehicle recharge can run without
    ///   leaking internal vehicle power.
    /// </summary>
    public static bool ShouldJoinCluster(
      Vector3 positionA,
      int vehicleIdA,
      string? channelA,
      PowerSharingMode sharingA,
      Vector3 positionB,
      int vehicleIdB,
      string? channelB,
      PowerSharingMode sharingB,
      float maxJoinSqr)
    {
      return ShouldJoinCluster(
        positionA,
        vehicleIdA,
        channelA,
        sharingA,
        ignoreVehiclesA: false,
        positionB,
        vehicleIdB,
        channelB,
        sharingB,
        ignoreVehiclesB: false,
        maxJoinSqr);
    }

    /// <summary>
    /// Channel-, sharing-, and ignore-vehicles-aware cluster join check.
    /// - Nodes on the same vehicle always join their internal vehicle cluster.
    /// - Nodes on different channels never join.
    /// - Cross-boundary (vehicle↔base or vehicle↔vehicle) nodes never merge if either
    ///   node has <c>ignoreVehicles</c> enabled, or if either node is not opted into
    ///   <see cref="PowerSharingMode.Shared"/>.
    /// </summary>
    public static bool ShouldJoinCluster(
      Vector3 positionA,
      int vehicleIdA,
      string? channelA,
      PowerSharingMode sharingA,
      bool ignoreVehiclesA,
      Vector3 positionB,
      int vehicleIdB,
      string? channelB,
      PowerSharingMode sharingB,
      bool ignoreVehiclesB,
      float maxJoinSqr)
    {
      if (vehicleIdA != 0 && vehicleIdA == vehicleIdB)
      {
        return true;
      }

      if (!PowerSystemComputeData.AreChannelsCompatible(channelA, channelB))
      {
        return false;
      }

      if (vehicleIdA != vehicleIdB)
      {
        if (ignoreVehiclesA || ignoreVehiclesB)
        {
          return false;
        }

        if (sharingA != PowerSharingMode.Shared || sharingB != PowerSharingMode.Shared)
        {
          return false;
        }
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
      var range = maxJoinSqr > 0f ? Mathf.Sqrt(maxJoinSqr) : 0f;
      return BuildClusters(nodes, getPosition, getVehicleId, _ => range);
    }

    /// <summary>
    /// Partitions <paramref name="nodes"/> into connected power clusters using BFS,
    /// where two nodes join if they share a non-zero vehicle ID or are within
    /// <c>max(rangeA, rangeB)</c> of each other.
    /// </summary>
    public static List<List<T>> BuildClusters<T>(
      IReadOnlyList<T> nodes,
      Func<T, Vector3> getPosition,
      Func<T, int> getVehicleId,
      Func<T, float> getJoinRange)
    {
      return BuildClusters(
        nodes,
        getPosition,
        getVehicleId,
        getJoinRange,
        _ => string.Empty,
        _ => PowerSharingMode.Shared);
    }

    /// <summary>
    /// Partitions <paramref name="nodes"/> into connected power clusters using BFS,
    /// respecting vehicle membership, power channels, and sharing modes.
    /// </summary>
    public static List<List<T>> BuildClusters<T>(
      IReadOnlyList<T> nodes,
      Func<T, Vector3> getPosition,
      Func<T, int> getVehicleId,
      Func<T, float> getJoinRange,
      Func<T, string> getChannel,
      Func<T, PowerSharingMode> getSharingMode)
    {
      return BuildClusters(
        nodes,
        getPosition,
        getVehicleId,
        getJoinRange,
        getChannel,
        getSharingMode,
        _ => false);
    }

    /// <summary>
    /// Partitions <paramref name="nodes"/> into connected power clusters using BFS,
    /// respecting vehicle membership, power channels, sharing modes, and ignore-vehicles flags.
    /// </summary>
    public static List<List<T>> BuildClusters<T>(
      IReadOnlyList<T> nodes,
      Func<T, Vector3> getPosition,
      Func<T, int> getVehicleId,
      Func<T, float> getJoinRange,
      Func<T, string> getChannel,
      Func<T, PowerSharingMode> getSharingMode,
      Func<T, bool> getIgnoreVehicles)
    {
      var clusters = new List<List<T>>();
      if (nodes == null || nodes.Count == 0)
      {
        return clusters;
      }

      var count = nodes.Count;
      var positions = new Vector3[count];
      var vehicleIds = new int[count];
      var joinRanges = new float[count];
      var channels = new string[count];
      var sharingModes = new PowerSharingMode[count];
      var ignoreVehicles = new bool[count];
      for (var i = 0; i < count; i++)
      {
        positions[i] = getPosition(nodes[i]);
        vehicleIds[i] = getVehicleId(nodes[i]);
        var r = getJoinRange(nodes[i]);
        joinRanges[i] = r > 0f && !float.IsNaN(r) && !float.IsInfinity(r) ? r : 0f;
        channels[i] = PowerSystemComputeData.NormalizeChannel(getChannel(nodes[i]));
        sharingModes[i] = getSharingMode(nodes[i]);
        ignoreVehicles[i] = getIgnoreVehicles(nodes[i]);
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
          var currentRange = joinRanges[currentIdx];
          var currentChannel = channels[currentIdx];
          var currentSharing = sharingModes[currentIdx];
          var currentIgnoreVehicles = ignoreVehicles[currentIdx];

          for (var otherIdx = 0; otherIdx < count; otherIdx++)
          {
            if (visited[otherIdx]) continue;

            var effectiveRange = currentRange >= joinRanges[otherIdx] ? currentRange : joinRanges[otherIdx];
            var effectiveMaxJoinSqr = effectiveRange * effectiveRange;
            if (ShouldJoinCluster(
                  currentPos,
                  currentVehicleId,
                  currentChannel,
                  currentSharing,
                  currentIgnoreVehicles,
                  positions[otherIdx],
                  vehicleIds[otherIdx],
                  channels[otherIdx],
                  sharingModes[otherIdx],
                  ignoreVehicles[otherIdx],
                  effectiveMaxJoinSqr))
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
