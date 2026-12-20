// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.SharedScripts.PowerSystem.Enums;

namespace ValheimVehicles.SharedScripts.PowerSystem
{
  public enum PowerDemoNodeRole
  {
    Source = 0,
    Storage = 1,
    Pylon = 2,
    Station = 3,
    Consumer = 4,
    LandVehicle = 5
  }

  public enum PowerDemoLinkKind
  {
    None = 0,
    Normal = 1,
    StationRelay = 2,
    VehicleTransfer = 3,
    BlockedDifferentChannel = 4,
    BlockedSharingMode = 5
  }

  public sealed class PowerDemoNodeState
  {
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public PowerDemoNodeRole Role { get; set; }
    public Vector3 Position { get; set; }
    public string Channel { get; set; } = string.Empty;
    public PowerSharingMode SharingMode { get; set; } = PowerSharingMode.Shared;
    public int VehicleId { get; set; }
    public float ConnectionRange { get; set; } = 10f;
    public float StationRelayRange { get; set; } = 35f;
    public float Energy { get; set; }
    public float MaxEnergy { get; set; } = 100f;
    public float GenerationRate { get; set; }
    public float ConsumptionRate { get; set; }
    public float LastNetFlowRate { get; set; }
  }

  public struct PowerDemoLink
  {
    public string FromId;
    public string ToId;
    public PowerDemoLinkKind Kind;
    public float Distance;
    public bool IsActiveTransfer;
  }

  /// <summary>
  /// Pure C# simulation planner for the Unity PowerSystemDemo scene.
  /// Evaluates pylon/station connectivity, channel (ID tag) isolation, vehicle sharing mode,
  /// station-to-station long-range relays, and per-cluster Eitr flow.
  /// </summary>
  public sealed class PowerDemoSimulationPlanner
  {
    private readonly List<int> _bfsQueue = new();
    private readonly List<int> _clusterIndices = new();
    private readonly List<List<int>> _adjacency = new();
    private readonly List<bool> _visited = new();

    public static bool CanConnect(
      PowerDemoNodeState? a,
      PowerDemoNodeState? b,
      out PowerDemoLinkKind kind,
      out float distance)
    {
      kind = PowerDemoLinkKind.None;
      distance = 0f;

      if (a == null || b == null || ReferenceEquals(a, b))
      {
        return false;
      }

      var isStationPair = a.Role == PowerDemoNodeRole.Station && b.Role == PowerDemoNodeRole.Station;
      var maxRange = isStationPair
        ? Mathf.Max(a.StationRelayRange, b.StationRelayRange)
        : Mathf.Max(a.ConnectionRange, b.ConnectionRange);

      if (maxRange <= 0f)
      {
        return false;
      }

      distance = Vector3.Distance(a.Position, b.Position);
      if (distance > maxRange)
      {
        return false;
      }

      if (!PowerSystemComputeData.AreChannelsCompatible(a.Channel, b.Channel))
      {
        kind = PowerDemoLinkKind.BlockedDifferentChannel;
        return false;
      }

      if (a.VehicleId != b.VehicleId)
      {
        if (a.SharingMode != PowerSharingMode.Shared || b.SharingMode != PowerSharingMode.Shared)
        {
          kind = PowerDemoLinkKind.BlockedSharingMode;
          return false;
        }

        kind = PowerDemoLinkKind.VehicleTransfer;
        return true;
      }

      kind = isStationPair ? PowerDemoLinkKind.StationRelay : PowerDemoLinkKind.Normal;
      return true;
    }

    public void EvaluateLinks(
      IReadOnlyList<PowerDemoNodeState> nodes,
      List<PowerDemoLink> activeLinks,
      List<PowerDemoLink> blockedLinks)
    {
      activeLinks.Clear();
      blockedLinks.Clear();

      if (nodes == null || nodes.Count < 2)
      {
        return;
      }

      for (var i = 0; i < nodes.Count; i++)
      {
        for (var j = i + 1; j < nodes.Count; j++)
        {
          var a = nodes[i];
          var b = nodes[j];
          var connected = CanConnect(a, b, out var kind, out var distance);
          if (connected)
          {
            activeLinks.Add(new PowerDemoLink
            {
              FromId = a.Id,
              ToId = b.Id,
              Kind = kind,
              Distance = distance,
              IsActiveTransfer = false
            });
          }
          else if (kind == PowerDemoLinkKind.BlockedDifferentChannel || kind == PowerDemoLinkKind.BlockedSharingMode)
          {
            blockedLinks.Add(new PowerDemoLink
            {
              FromId = a.Id,
              ToId = b.Id,
              Kind = kind,
              Distance = distance,
              IsActiveTransfer = false
            });
          }
        }
      }
    }

    public void Step(
      IReadOnlyList<PowerDemoNodeState> nodes,
      float deltaTime,
      List<PowerDemoLink> activeLinks,
      List<PowerDemoLink> blockedLinks,
      float maxTransferRatePerSecond = PowerCrossNetworkTransferSimulator.DefaultTransferRatePerSecond)
    {
      EvaluateLinks(nodes, activeLinks, blockedLinks);

      if (nodes == null || nodes.Count == 0 || deltaTime <= 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
      {
        return;
      }

      var count = nodes.Count;
      EnsureBuffers(count);

      for (var i = 0; i < count; i++)
      {
        nodes[i].LastNetFlowRate = 0f;
        _adjacency[i].Clear();
        _visited[i] = false;
      }

      // Build adjacency from active links
      for (var i = 0; i < count; i++)
      {
        for (var j = i + 1; j < count; j++)
        {
          if (CanConnect(nodes[i], nodes[j], out _, out _))
          {
            _adjacency[i].Add(j);
            _adjacency[j].Add(i);
          }
        }
      }

      var activeTransferClusterIds = new HashSet<string>(StringComparer.Ordinal);

      for (var start = 0; start < count; start++)
      {
        if (_visited[start]) continue;

        _clusterIndices.Clear();
        _bfsQueue.Clear();
        _visited[start] = true;
        _bfsQueue.Add(start);

        var head = 0;
        while (head < _bfsQueue.Count)
        {
          var current = _bfsQueue[head++];
          _clusterIndices.Add(current);
          var neighbors = _adjacency[current];
          for (var n = 0; n < neighbors.Count; n++)
          {
            var next = neighbors[n];
            if (!_visited[next])
            {
              _visited[next] = true;
              _bfsQueue.Add(next);
            }
          }
        }

        var clusterTransferred = SimulateCluster(nodes, _clusterIndices, deltaTime, Mathf.Max(0f, maxTransferRatePerSecond));
        if (clusterTransferred)
        {
          for (var k = 0; k < _clusterIndices.Count; k++)
          {
            activeTransferClusterIds.Add(nodes[_clusterIndices[k]].Id);
          }
        }
      }

      for (var i = 0; i < activeLinks.Count; i++)
      {
        var link = activeLinks[i];
        if (activeTransferClusterIds.Contains(link.FromId) && activeTransferClusterIds.Contains(link.ToId))
        {
          link.IsActiveTransfer = true;
          activeLinks[i] = link;
        }
      }
    }

    private static bool SimulateCluster(
      IReadOnlyList<PowerDemoNodeState> nodes,
      List<int> clusterIndices,
      float deltaTime,
      float maxTransferRatePerSecond)
    {
      var generatedPool = 0f;
      var anyTransfer = false;

      // 1. Sources generate Eitr into the cluster pool.
      for (var i = 0; i < clusterIndices.Count; i++)
      {
        var node = nodes[clusterIndices[i]];
        if (node.Role == PowerDemoNodeRole.Source && node.GenerationRate > 0f)
        {
          var produced = node.GenerationRate * deltaTime;
          generatedPool += produced;
          node.LastNetFlowRate -= node.GenerationRate;
        }
      }

      // 2. Consumers and LandVehicles draw from generated pool first, then from cluster storages.
      for (var i = 0; i < clusterIndices.Count; i++)
      {
        var node = nodes[clusterIndices[i]];
        if (node.Role != PowerDemoNodeRole.Consumer && node.Role != PowerDemoNodeRole.LandVehicle)
        {
          continue;
        }

        var demand = Mathf.Max(0f, node.ConsumptionRate * deltaTime);
        if (demand > 0f)
        {
          var fromGen = Mathf.Min(generatedPool, demand);
          generatedPool -= fromGen;
          var remaining = demand - fromGen;

          if (remaining > 0f && node.Role == PowerDemoNodeRole.LandVehicle)
          {
            // LandVehicle burns its own onboard Eitr when moving
            var selfBurn = Mathf.Min(node.Energy, remaining);
            node.Energy -= selfBurn;
            remaining -= selfBurn;
            node.LastNetFlowRate -= selfBurn / deltaTime;
          }

          if (remaining > 0f)
          {
            var pulled = PullFromStorages(nodes, clusterIndices, remaining, deltaTime, node.Id);
            remaining -= pulled;
            if (pulled > 0f) anyTransfer = true;
          }

          if (fromGen > 0f)
          {
            anyTransfer = true;
            node.LastNetFlowRate += fromGen / deltaTime;
          }
        }

        // Recharge LandVehicle onboard capacitor from cluster pool / storages if below max
        if (node.Role == PowerDemoNodeRole.LandVehicle && node.Energy < node.MaxEnergy)
        {
          var space = node.MaxEnergy - node.Energy;
          var cap = Mathf.Min(space, maxTransferRatePerSecond * deltaTime);

          var fromGen = Mathf.Min(generatedPool, cap);
          generatedPool -= fromGen;
          var added = fromGen;

          var stillNeeded = cap - added;
          if (stillNeeded > 0f)
          {
            added += PullFromStorages(nodes, clusterIndices, stillNeeded, deltaTime, node.Id);
          }

          if (added > 0f)
          {
            node.Energy = Mathf.Min(node.MaxEnergy, node.Energy + added);
            node.LastNetFlowRate += added / deltaTime;
            anyTransfer = true;
          }
        }
      }

      // 3. Remaining generated Eitr charges storages in the cluster.
      if (generatedPool > 0f)
      {
        for (var i = 0; i < clusterIndices.Count && generatedPool > 0f; i++)
        {
          var node = nodes[clusterIndices[i]];
          if (node.Role != PowerDemoNodeRole.Storage || node.Energy >= node.MaxEnergy) continue;

          var space = node.MaxEnergy - node.Energy;
          var deposit = Mathf.Min(space, generatedPool);
          if (deposit > 0f)
          {
            node.Energy += deposit;
            generatedPool -= deposit;
            node.LastNetFlowRate += deposit / deltaTime;
            anyTransfer = true;
          }
        }
      }

      // 4. Equalize storages across the cluster (e.g. across Station-to-Station relays).
      var maxTransfer = maxTransferRatePerSecond * deltaTime;
      if (maxTransfer > 0f)
      {
        PowerDemoNodeState? highest = null;
        PowerDemoNodeState? lowest = null;

        for (var i = 0; i < clusterIndices.Count; i++)
        {
          var node = nodes[clusterIndices[i]];
          if (node.Role != PowerDemoNodeRole.Storage || node.MaxEnergy <= 0f) continue;

          if (highest == null || node.Energy > highest.Energy) highest = node;
          if (lowest == null || node.Energy < lowest.Energy) lowest = node;
        }

        if (highest != null && lowest != null && !ReferenceEquals(highest, lowest))
        {
          var diff = highest.Energy - lowest.Energy;
          if (diff > 0.25f)
          {
            var transfer = Mathf.Min(diff * 0.5f, Mathf.Min(maxTransfer, lowest.MaxEnergy - lowest.Energy));
            if (transfer > 0f)
            {
              highest.Energy -= transfer;
              lowest.Energy += transfer;
              highest.LastNetFlowRate -= transfer / deltaTime;
              lowest.LastNetFlowRate += transfer / deltaTime;
              anyTransfer = true;
            }
          }
        }
      }

      return anyTransfer;
    }

    private static float PullFromStorages(
      IReadOnlyList<PowerDemoNodeState> nodes,
      List<int> clusterIndices,
      float amount,
      float deltaTime,
      string excludeId)
    {
      var pulledTotal = 0f;
      for (var i = 0; i < clusterIndices.Count && pulledTotal < amount; i++)
      {
        var node = nodes[clusterIndices[i]];
        if (node.Role != PowerDemoNodeRole.Storage || node.Id == excludeId || node.Energy <= 0f)
        {
          continue;
        }

        var take = Mathf.Min(node.Energy, amount - pulledTotal);
        if (take > 0f)
        {
          node.Energy -= take;
          node.LastNetFlowRate -= take / deltaTime;
          pulledTotal += take;
        }
      }

      return pulledTotal;
    }

    private void EnsureBuffers(int count)
    {
      while (_adjacency.Count < count)
      {
        _adjacency.Add(new List<int>(4));
      }

      while (_visited.Count < count)
      {
        _visited.Add(false);
      }
    }
  }
}
