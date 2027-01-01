using ValheimVehicles.SharedScripts;
using PowerSystem.Components;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using PowerSystem;
using UnityEngine;
using PowerSystem.Config;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Integrations;

public partial class PowerNetworkControllerIntegration : PowerNetworkController
{
  private readonly List<string> _networksToRemove = new();
  private readonly List<PowerSimulationData> _simulatedNetworks = new();
  private readonly List<PowerTransferVisualEvent> _transferVisualEvents = new();
  private readonly List<PowerTransferVisualEvent> _crossNetworkVisualEvents = new();
  public static bool CanRunClientOnDedicated = false;

  public float lastUpdate = 0f;
  public float lastDeltaTime = 0f;
  public bool canLateUpdate = false;


  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour Update tick wrapper; power simulation logic is tested in PowerSystemSimulator and PowerCrossNetworkTransferSimulator.")]
  protected override void Update()
  {
    base.Update();

    if (Time.time < _nextUpdate) return;
    lastUpdate = _nextUpdate;
    _nextUpdate = Time.time + _updateInterval;
    canLateUpdate = true;
    lastDeltaTime = _nextUpdate - lastUpdate;

    // doing this outside physics update is better otherwise host will pause power simulation when pausing.
    Server_Simulate();
  }

  // Do nothing for fixed update. Hosts can run for it. But a host/client could freeze and not run this causing massive desyncs for non-hosts. 
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour FixedUpdate no-op override.")]
  protected override void FixedUpdate()
  {
    // SimulateOnClientAndServer();
  }

  /// <summary>
  /// For nesting in a loop so O(n) can be reached.
  /// </summary>
  /// <param name="consumer"></param>
  /// <param name="status"></param>
  /// <param name="poweredOrInactiveConsumers"></param>
  /// <param name="inactiveDemandingConsumers"></param>
  public static void GetNetworkHealthStatusEnumeration(PowerConsumerData? consumer, ref string status, ref int poweredOrInactiveConsumers, ref int inactiveDemandingConsumers)
  {
    if (consumer == null && poweredOrInactiveConsumers == 0 && inactiveDemandingConsumers == 0)
    {
      status = PowerLocalization.Localize(PowerLocalization.Key_NetworkFullPower, "Full Power");
      return;
    }

    if (!consumer.IsActive && consumer.IsDemanding)
    {
      poweredOrInactiveConsumers++;
    }
    else
    {
      inactiveDemandingConsumers++;
    }

    if (inactiveDemandingConsumers == 0)
    {
      status = PowerLocalization.Localize(PowerLocalization.Key_NetworkFullPower, "Full Power");
      return;
    }

    if (inactiveDemandingConsumers > 0 && poweredOrInactiveConsumers > 0)
    {
      status = PowerLocalization.Localize(PowerLocalization.Key_NetworkPartialPower, "Partial Power");
      return;
    }

    status = PowerLocalization.Localize(PowerLocalization.Key_NetworkLowPower, "Low Power");
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim client stats synchronization wrapper over PowerSystemClusterManager and PowerNetworkController.")]
  public static void Client_SyncNetworkStats(string networkId, float dt)
  {
    if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData))
    {
      LoggerProvider.LogError($"Failed to build sim data for network {networkId}");
      return;
    }

    var totalDemand = 0f;
    var totalCapacity = 0f;

    var totalSupply = 0f;
    var totalFuel = 0f;
    var totalFuelCapacity = 0f;


    var poweredOrInactiveConsumers = 0;
    var inactiveDemandingConsumers = 0;
    var NetworkConsumerPowerStatus = "";

    // Default Needed if there are no consumers.
    GetNetworkHealthStatusEnumeration(null, ref NetworkConsumerPowerStatus, ref poweredOrInactiveConsumers, ref inactiveDemandingConsumers);

    foreach (var data in simData.Consumers)
    {
      totalDemand += data.GetRequestedEnergy(dt);
      GetNetworkHealthStatusEnumeration(data, ref NetworkConsumerPowerStatus, ref poweredOrInactiveConsumers, ref inactiveDemandingConsumers);
    }

    totalDemand += PowerSystemSimulator.EstimateShieldNetworkDemand(simData, dt);

    foreach (var data in simData.Storages)
    {
      totalSupply += data.Energy;
      totalCapacity += data.EnergyCapacity;
    }

    foreach (var data in simData.Sources)
    {
      totalFuel += data.Fuel;
      totalFuelCapacity += data.FuelCapacity;
    }

    var newData = new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkConsumerPowerStatus = NetworkConsumerPowerStatus,
      NetworkPowerSupply = MathUtils.RoundToHundredth(totalSupply),
      NetworkPowerCapacity = MathUtils.RoundToHundredth(totalCapacity),
      NetworkPowerDemand = MathUtils.RoundToHundredth(totalDemand),
      NetworkFuelSupply = MathUtils.RoundToHundredth(totalFuel),
      NetworkFuelCapacity = MathUtils.RoundToHundredth(totalFuelCapacity)
    };
    newData.Cached_NetworkDataString = GenerateNetworkDataString(networkId, newData);
    UpdateNetworkPowerData(networkId, newData);
  }

  public static void Client_SyncActiveInstances()
  {
    foreach (var powerStorageComponentIntegration in PowerStorageBridge.Instances)
    {
      if (powerStorageComponentIntegration != null)
        powerStorageComponentIntegration.Data.Load();
    }

    foreach (var powerConduitIntegration in PowerConduitPlateBridge.Instances)
    {
      if (powerConduitIntegration != null)
        powerConduitIntegration.Data.Load();
    }
    foreach (var powerSourceIntegration in PowerSourceBridge.Instances)
    {
      if (powerSourceIntegration != null)
        powerSourceIntegration.Data.Load();
    }
    foreach (var powerConsumerIntegration in PowerConsumerBridge.Instances)
    {
      if (powerConsumerIntegration != null)
        powerConsumerIntegration.Data.Load();
    }
    foreach (var shieldGenerator in PowerShieldGeneratorBridge.Instances)
    {
      if (shieldGenerator != null)
        shieldGenerator.Data.Load();
    }
    foreach (var shieldEmitter in PowerShieldEmitterBridge.Instances)
    {
      if (shieldEmitter != null)
      {
        shieldEmitter.Data.Load();
        shieldEmitter.RefreshBarrierState(Time.time);
      }
    }
  }


  public static float ClampCrossNetworkTransferDeltaTime(float deltaTime)
  {
    if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f) return 0f;
    return Mathf.Clamp(deltaTime, 0f, 5f);
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim server ZNet/ZoneSystem simulation loop and RPC dispatch wrapper; core simulation is tested directly.")]
  public void Server_Simulate()
  {
    if (!isActiveAndEnabled || !ZNet.instance || !ZoneSystem.instance || !ZNet.instance.IsServer()) return;

    _simulatedNetworks.Clear();
    _transferVisualEvents.Clear();

    foreach (var pair in PowerSystemClusterManager.Networks)
    {
      var nodes = pair.Value;
      var networkId = pair.Key;

      if (nodes.Count == 0)
      {
        _networksToRemove.Add(networkId);
        continue;
      }

      nodes.RemoveAll(n => n == null);

      if (nodes.Count == 0)
      {
        _networksToRemove.Add(networkId);
        continue;
      }

      // simulates entire network if there is a network item loaded in each peer's area.
      if (!PowerRpcManager.HasNearbyPlayersOrPeers(nodes, PowerSystemConfig.PowerSimulationDistanceThreshold.Value)) continue;

      if (PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData))
      {
        simData.NetworkId = networkId;
        simData.DeltaTime = lastDeltaTime;
        PowerSystemSimulator.Simulate(simData, _transferVisualEvents);
        RecordNetworkDemandHistory(networkId, simData, Time.time);
        _simulatedNetworks.Add(simData);
        var zdoidNodes = nodes.Select(x => x.m_uid).ToList();
        PowerSystemRPC.Request_PowerZDOsChangedToNearbyPlayers(networkId, zdoidNodes, simData);
      }
      else
      {
        LoggerProvider.LogError($"Failed to build sim data for network {networkId}");
      }
    }

    if (_simulatedNetworks.Count >= 2)
    {
      var transferDt = ClampCrossNetworkTransferDeltaTime(lastDeltaTime);
      var maxTransferRate = PowerSystemConfig.PowerConsumer_MaxTransferRatePerSecond?.Value
        ?? PowerCrossNetworkTransferSimulator.MaxTransferRatePerSecond;
      PowerCrossNetworkTransferSimulator.SimulateTransfers(
        _simulatedNetworks,
        _crossNetworkVisualEvents,
        transferDt,
        maxTransferRate);
      if (_crossNetworkVisualEvents.Count > 0)
      {
        for (var i = 0; i < _crossNetworkVisualEvents.Count; i++)
        {
          _transferVisualEvents.Add(_crossNetworkVisualEvents[i]);
        }
      }
    }

    if (_transferVisualEvents.Count > 0)
    {
      PowerSystemRPC.Broadcast_PowerTransferVisuals(_transferVisualEvents);
    }

    foreach (var key in _networksToRemove)
    {
      powerNodeNetworks.Remove(key);
      PowerNetworkDemandHistoryStore.RemoveNetwork(key);
    }

    _networksToRemove.Clear();
  }

  public static void RecordNetworkDemandHistory(string networkId, PowerSimulationData simData, float nowSeconds)
  {
    var dt = simData.DeltaTime > 0f ? simData.DeltaTime : 1f;
    var totalSupply = 0f;
    for (var i = 0; i < simData.Storages.Count; i++)
    {
      totalSupply += simData.Storages[i].Energy;
    }

    var consumerDemand = 0f;
    for (var i = 0; i < simData.Consumers.Count; i++)
    {
      consumerDemand += simData.Consumers[i].GetRequestedEnergy(dt);
    }
    consumerDemand += PowerSystemSimulator.EstimateShieldNetworkDemand(simData, dt);
    if (consumerDemand > 0.001f)
    {
      PowerNetworkDemandHistoryStore.Record(
        networkId,
        nowSeconds,
        PowerDemandEventKind.ConsumerDemand,
        consumerDemand,
        totalSupply,
        totalSupply >= consumerDemand);
    }

    var chargeDemand = 0f;
    var drainSupply = 0f;
    for (var i = 0; i < simData.Conduits.Count; i++)
    {
      var c = simData.Conduits[i];
      if (c.Mode == PowerConduitMode.Charge)
      {
        chargeDemand += c.EstimateTotalDemand(dt);
      }
      else
      {
        drainSupply += c.EstimateTotalSupply(dt);
      }
    }

    if (chargeDemand > 0.001f)
    {
      PowerNetworkDemandHistoryStore.Record(
        networkId,
        nowSeconds,
        PowerDemandEventKind.ConduitCharge,
        chargeDemand,
        totalSupply,
        totalSupply >= chargeDemand);
    }

    if (drainSupply > 0.001f)
    {
      PowerNetworkDemandHistoryStore.Record(
        networkId,
        nowSeconds,
        PowerDemandEventKind.ConduitDrain,
        0f,
        drainSupply,
        true);
    }
  }


  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour LateUpdate wrapper over client sync helpers.")]
  public void LateUpdate()
  {
    if (!canLateUpdate || !ZNet.instance) return;
    if (ZNet.instance.IsDedicated() && !CanRunClientOnDedicated) return;

    canLateUpdate = false;
    foreach (var pair in PowerSystemClusterManager.Networks)
    {
      var networkId = pair.Key;
      Client_SyncActiveInstances();
      Client_SyncNetworkStats(networkId, lastDeltaTime);
    }
  }
}