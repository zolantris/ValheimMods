// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using UnityEngine;
using PowerSystem.Compute;
using PowerSystem.Enums;

namespace PowerSystem.SharedScripts
{
  /// <summary>
  /// Represents a single cross-network power transfer arc for VFX rendering.
  /// </summary>
  public struct PowerTransferVisualEvent
  {
    public Vector3 FromPosition;
    public Vector3 ToPosition;
    public bool IsChargingVehicle;
    public float EnergyTransferred;

    public PowerTransferVisualEvent(
      Vector3 fromPosition,
      Vector3 toPosition,
      bool isChargingVehicle,
      float energyTransferred)
    {
      FromPosition = fromPosition;
      ToPosition = toPosition;
      IsChargingVehicle = isChargingVehicle;
      EnergyTransferred = energyTransferred;
    }
  }

  /// <summary>
  /// Pure cross-network power transfer pass that allows same-channel bases to recharge
  /// nearby vehicles without draining vehicle-internal storage back into the base.
  /// Also supports opt-in <see cref="PowerSharingMode.Shared"/> export from vehicles.
  /// </summary>
  public static class PowerCrossNetworkTransferSimulator
  {
    public const float MinTransferThreshold = 0.01f;
    public const float DefaultTransferRatePerSecond = 5f;
    public static float MaxTransferRatePerSecond = DefaultTransferRatePerSecond;

    /// <summary>
    /// Simulates rate-limited cross-network transfers between base networks (<c>VehicleId == 0</c>)
    /// and vehicle networks (<c>VehicleId != 0</c>) on matching channels within range.
    /// </summary>
    public static int SimulateTransfers(
      IReadOnlyList<PowerSimulationData> networks,
      List<PowerTransferVisualEvent> outVisualEvents,
      float deltaTime = 1f,
      float? maxTransferRatePerSecond = null)
    {
      outVisualEvents.Clear();
      if (networks == null || networks.Count < 2)
      {
        return 0;
      }

      if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
      {
        return 0;
      }

      var rate = maxTransferRatePerSecond ?? MaxTransferRatePerSecond;
      if (float.IsNaN(rate) || float.IsInfinity(rate) || rate <= 0f)
      {
        return 0;
      }

      var maxTransferPerTick = rate * deltaTime;
      if (maxTransferPerTick < MinTransferThreshold)
      {
        return 0;
      }

      var baseNetworks = new List<PowerSimulationData>();
      var vehicleNetworks = new List<PowerSimulationData>();

      for (var i = 0; i < networks.Count; i++)
      {
        var net = networks[i];
        if (net == null) continue;
        if (GetNetworkVehicleId(net) == 0)
        {
          baseNetworks.Add(net);
        }
        else
        {
          vehicleNetworks.Add(net);
        }
      }

      if (baseNetworks.Count == 0 || vehicleNetworks.Count == 0)
      {
        return 0;
      }

      var totalTransfers = 0;
      var vehicleReceiveBudget = new float[vehicleNetworks.Count];
      var vehicleExportBudget = new float[vehicleNetworks.Count];
      for (var i = 0; i < vehicleNetworks.Count; i++)
      {
        vehicleReceiveBudget[i] = maxTransferPerTick;
        vehicleExportBudget[i] = maxTransferPerTick;
      }

      for (var bIdx = 0; bIdx < baseNetworks.Count; bIdx++)
      {
        var baseNet = baseNetworks[bIdx];
        for (var vIdx = 0; vIdx < vehicleNetworks.Count; vIdx++)
        {
          var vehicleNet = vehicleNetworks[vIdx];
          if (!AreNetworksInRangeAndSameChannel(baseNet, vehicleNet))
          {
            continue;
          }

          var combinedPylons = CollectCombinedPylons(baseNet.Pylons, vehicleNet.Pylons);

          // 1. Base -> Vehicle recharge (rate-limited per vehicle, always allowed on same channel)
          totalTransfers += TransferBetweenStorages(
            baseNet.Storages,
            vehicleNet.Storages,
            vehicleNet.Sources,
            combinedPylons,
            requireSenderShared: false,
            isChargingVehicle: true,
            ref vehicleReceiveBudget[vIdx],
            outVisualEvents);

          // 2. Vehicle -> Base export (rate-limited per vehicle, only for vehicle storages opted into Shared)
          totalTransfers += TransferBetweenStorages(
            vehicleNet.Storages,
            baseNet.Storages,
            baseNet.Sources,
            combinedPylons,
            requireSenderShared: true,
            isChargingVehicle: false,
            ref vehicleExportBudget[vIdx],
            outVisualEvents);
        }
      }

      return totalTransfers;
    }

    public static int GetNetworkVehicleId(PowerSimulationData net)
    {
      if (net.Storages.Count > 0) return net.Storages[0].VehicleId;
      if (net.Sources.Count > 0) return net.Sources[0].VehicleId;
      if (net.Consumers.Count > 0) return net.Consumers[0].VehicleId;
      if (net.Conduits.Count > 0) return net.Conduits[0].VehicleId;
      if (net.Pylons.Count > 0) return net.Pylons[0].VehicleId;
      return 0;
    }

    public static bool AreNetworksInRangeAndSameChannel(PowerSimulationData netA, PowerSimulationData netB)
    {
      var nodesA = CollectNodes(netA);
      var nodesB = CollectNodes(netB);
      if (nodesA.Count == 0 || nodesB.Count == 0) return false;

      for (var i = 0; i < nodesA.Count; i++)
      {
        var a = nodesA[i];
        for (var j = 0; j < nodesB.Count; j++)
        {
          var b = nodesB[j];
          if (!PowerSystemComputeData.AreChannelsCompatible(a.Channel, b.Channel))
          {
            continue;
          }

          var range = a.ConnectionRange >= b.ConnectionRange ? a.ConnectionRange : b.ConnectionRange;
          if (range <= 0f) continue;

          if ((a.Position - b.Position).sqrMagnitude <= range * range)
          {
            return true;
          }
        }
      }

      return false;
    }

    private static int TransferBetweenStorages(
      List<PowerStorageData> senderStorages,
      List<PowerStorageData> receiverStorages,
      List<PowerSourceData> receiverSources,
      List<PowerPylonData> pylons,
      bool requireSenderShared,
      bool isChargingVehicle,
      ref float remainingTransferBudget,
      List<PowerTransferVisualEvent> outVisualEvents)
    {
      if (senderStorages.Count == 0 || receiverStorages.Count == 0 || remainingTransferBudget < MinTransferThreshold)
      {
        return 0;
      }

      var transferCount = 0;

      for (var rIdx = 0; rIdx < receiverStorages.Count && remainingTransferBudget >= MinTransferThreshold; rIdx++)
      {
        var receiver = receiverStorages[rIdx];
        if (receiver.IgnoreVehicles)
        {
          continue;
        }

        var needed = receiver.EnergyCapacityRemaining;
        if (needed < MinTransferThreshold) continue;

        for (var sIdx = 0; sIdx < senderStorages.Count && needed >= MinTransferThreshold && remainingTransferBudget >= MinTransferThreshold; sIdx++)
        {
          var sender = senderStorages[sIdx];
          if (sender.IgnoreVehicles)
          {
            continue;
          }

          if (requireSenderShared && sender.SharingMode != PowerSharingMode.Shared)
          {
            continue;
          }

          if (!PowerSystemComputeData.AreChannelsCompatible(sender.Channel, receiver.Channel))
          {
            continue;
          }

          if (sender.Energy < MinTransferThreshold) continue;

          var cappedNeeded = needed < remainingTransferBudget ? needed : remainingTransferBudget;
          var amount = sender.Energy < cappedNeeded ? sender.Energy : cappedNeeded;
          if (amount < MinTransferThreshold) continue;

          sender.SetEnergy(sender.Energy - amount);
          receiver.SetEnergy(receiver.Energy + amount);
          sender.Save();
          receiver.Save();

          needed -= amount;
          remainingTransferBudget = Mathf.Max(0f, remainingTransferBudget - amount);
          transferCount++;

          // Arc from storage bank through nearest pylon chain (if available) to receiver source or receiver storage.
          var targetNode = receiverSources.Count > 0
            ? (PowerSystemComputeData)receiverSources[0]
            : receiver;
          PowerTransferPathRouter.EmitRoutedTransferEvents(
            sender.Position,
            sender.ConnectionRange,
            targetNode.Position,
            targetNode.ConnectionRange,
            sender.Channel,
            pylons,
            isChargingVehicle,
            amount,
            outVisualEvents);
        }
      }

      return transferCount;
    }

    private static List<PowerPylonData> CollectCombinedPylons(
      List<PowerPylonData> pylonsA,
      List<PowerPylonData> pylonsB)
    {
      var combined = new List<PowerPylonData>(pylonsA.Count + pylonsB.Count);
      for (var i = 0; i < pylonsA.Count; i++) combined.Add(pylonsA[i]);
      for (var i = 0; i < pylonsB.Count; i++) combined.Add(pylonsB[i]);
      return combined;
    }

    private static List<PowerSystemComputeData> CollectNodes(PowerSimulationData net)
    {
      var list = new List<PowerSystemComputeData>(
        net.Storages.Count + net.Sources.Count + net.Consumers.Count + net.Conduits.Count + net.Pylons.Count);
      for (var i = 0; i < net.Storages.Count; i++) list.Add(net.Storages[i]);
      for (var i = 0; i < net.Sources.Count; i++) list.Add(net.Sources[i]);
      for (var i = 0; i < net.Consumers.Count; i++) list.Add(net.Consumers[i]);
      for (var i = 0; i < net.Conduits.Count; i++) list.Add(net.Conduits[i]);
      for (var i = 0; i < net.Pylons.Count; i++) list.Add(net.Pylons[i]);
      return list;
    }
  }
}
