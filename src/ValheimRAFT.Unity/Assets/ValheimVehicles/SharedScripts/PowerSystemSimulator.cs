// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using System.Linq;
using ValheimVehicles.SharedScripts.Modules;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;

namespace ValheimVehicles.SharedScripts.PowerSystem
{
  /// <summary>
  /// Meant to be run on a single thread.
  ///
  /// Todo consider running these computes on background task thread.
  /// </summary>
  public static class PowerSystemSimulator
  {
    // re-usable variables.

    public static float GetTotalCapacityFromStorages(List<PowerStorageData> storages)
    {
      return storages.Sum(s => s.EnergyCapacity);
    }

    public class PowerSystemDisplayData
    {

      // Power status of the entire network. This is only computed 1 time per request.
      public string Cached_NetworkDataString = "";
      public string NetworkConsumerPowerStatus = "";
      public float NetworkFuelCapacity;

      public float NetworkFuelSupply;
      public float NetworkPowerCapacity;

      public float NetworkPowerDemand;
      public float NetworkPowerSupply;
    }

    /// <summary>
    /// Demand Conduits consume the system energy by charging player eitr-diffused energy.
    /// </summary>
    public static float RunDemandConduitUpdate(PowerConduitData conduit, float deltaTime, ref float totalSupply, ref float totalDemand)
    {
      var energyUsed = conduit.SimulateConduit(totalSupply, deltaTime);

      // removes supply adds demand
      totalSupply -= energyUsed;
      totalDemand += energyUsed;
      return energyUsed;
    }

    /// <summary>
    /// Supply Conduits supply the system by draining player eitr energy.
    /// </summary>
    public static float RunSupplyConduitUpdate(PowerConduitData conduit, float deltaTime, ref float totalSupply, ref float totalDemand)
    {
      var energyUsed = conduit.SimulateConduit(totalDemand, deltaTime);

      // adds supply removes demand
      totalSupply += energyUsed;
      totalDemand -= energyUsed;
      return energyUsed;
    }

    public static float RunConsumerUpdate(PowerConsumerData consumer, float deltaTime, ref float totalSupply, ref float totalDemand)
    {
      var energyRequired = consumer.GetRequestedEnergy(deltaTime);
      var canRun = totalSupply >= energyRequired;
      consumer.SetActive(canRun);
      if (!canRun)
      {
        return 0f;
      }

      totalSupply -= energyRequired;
      return energyRequired;
    }

    public static void SortStoragesByEnergy(List<PowerStorageData> storages)
    {
      storages.Sort((x, y) => x.Energy > y.Energy ? -1 : 1);
    }

    /// <summary>
    /// This allows for lossless fuel additions while the simulation is running.
    /// </summary>
    /// <param name="sources"></param>
    public static void ConsolidateAllPendingFuel(List<PowerSourceData> sources)
    {
      foreach (var x in sources)
      {
        x.ConsolidateFuel();
      }
    }

    public static void Simulate(PowerSimulationData SimulationData, List<PowerTransferVisualEvent>? outVisualEvents = null)
    {
      var deltaTime = SimulationData.DeltaTime;

      SimulationData.Consumers.ForEach(x => x.Load());
      SimulationData.Conduits.ForEach(x => x.Load());
      SimulationData.Storages.ForEach(x => x.Load());
      SimulationData.Sources.ForEach(x => x.Load());
      SimulationData.Pylons.ForEach(x => x.Load());

      SortStoragesByEnergy(SimulationData.Storages);
      ConsolidateAllPendingFuel(SimulationData.Sources);

      // Step 1: Calculate Supply and Demand
      var consumerDemand = SimulationData.Consumers.Sum(c => c.GetRequestedEnergy(deltaTime));
      var conduitDemand = SimulationData.Conduits.Sum(c => c.EstimateTotalDemand(deltaTime));
      var storageDemand = SimulationData.Storages.Sum(s => s.EnergyCapacityRemaining);

      var conduitSupply = SimulationData.Conduits.Sum(c => c.EstimateTotalSupply(deltaTime));
      var storageSupply = SimulationData.Storages.Sum(s => s.Energy);

      var demandConduits = SimulationData.Conduits.Where(c => c.Mode == PowerConduitMode.Charge).ToList();
      var supplyConduits = SimulationData.Conduits.Where(c => c.Mode == PowerConduitMode.Drain).ToList();

      // maximum amount of energy that can be stored. Total supply must not exceed this.
      var totalEnergyCapacity = GetTotalCapacityFromStorages(SimulationData.Storages);

      // demand must be zero before bailing on energy generation
      var totalDemand = consumerDemand + conduitDemand + storageDemand;

      // supply must be at max storage and fulfill demand before bailing on energy generation
      var totalSupply = conduitSupply + storageSupply;

      // Step 2: Supply power to players if there is supply.
      // simulate every conduit. This will fulfill the demand / supply contracts of these conduits.
      foreach (var conduit in demandConduits)
      {
        if (totalSupply <= 0f) break;
        var energyUsed = RunDemandConduitUpdate(conduit, deltaTime, ref totalSupply, ref totalDemand);
        if (energyUsed > 0f && outVisualEvents != null)
        {
          EmitConduitVisuals(conduit, isReceivingPower: true, energyUsed, SimulationData, outVisualEvents);
        }
      }
      foreach (var conduit in supplyConduits)
      {
        var energyUsed = RunSupplyConduitUpdate(conduit, deltaTime, ref totalSupply, ref totalDemand);
        if (energyUsed > 0f && outVisualEvents != null)
        {
          EmitConduitVisuals(conduit, isReceivingPower: false, energyUsed, SimulationData, outVisualEvents);
        }
      }

      // Step 4: Apply power to consumers
      foreach (var consumer in SimulationData.Consumers)
      {
        var energyUsed = RunConsumerUpdate(consumer, deltaTime, ref totalSupply, ref totalDemand);
        if (energyUsed > 0f && outVisualEvents != null)
        {
          var nearestStorage = PowerTransferPathRouter.FindNearestNode(consumer.Position, SimulationData.Storages, consumer.Channel);
          if (nearestStorage != null)
          {
            PowerTransferPathRouter.EmitRoutedTransferEvents(
              nearestStorage.Position,
              nearestStorage.ConnectionRange,
              consumer.Position,
              consumer.ConnectionRange,
              consumer.Channel,
              SimulationData.Pylons,
              isCharging: true,
              energyUsed,
              outVisualEvents);
          }
        }
      }

      // generate power to fulfill demand and target maximum storage capacity. 
      var hasChargeableStorageCapacity = totalEnergyCapacity > storageSupply;


      foreach (var source in SimulationData.Sources)
      {
        if (!hasChargeableStorageCapacity || totalSupply >= totalEnergyCapacity)
        {
          source.SetRunning(false);
          continue;
        }
        var offered = source.RequestAvailablePower(deltaTime, totalDemand, totalDemand > 0f);
        if (offered <= 0f) continue;

        source.CommitEnergyUsed(offered);
        totalSupply += offered;

        if (outVisualEvents != null)
        {
          EmitSourceVisuals(source, offered, SimulationData, outVisualEvents);
        }
      }

      foreach (var storage in SimulationData.Storages)
      {
        var energyToUse = MathX.Min(totalSupply, storage.EnergyCapacity);
        storage.SetEnergy(energyToUse);
        totalSupply -= energyToUse;
        totalSupply = MathX.Max(totalSupply, 0f);
      }

      SimulationData.Sources.ForEach(x => x.Save());
      SimulationData.Storages.ForEach(x => x.Save());
      SimulationData.Conduits.ForEach(x => x.Save());
      SimulationData.Consumers.ForEach(x => x.Save());
    }

    private static void EmitConduitVisuals(
      PowerConduitData conduit,
      bool isReceivingPower,
      float energyTransferred,
      PowerSimulationData simData,
      List<PowerTransferVisualEvent> outVisualEvents)
    {
      var nearestStorage = PowerTransferPathRouter.FindNearestNode(conduit.Position, simData.Storages, conduit.Channel);
      var nearestPylonOrStorage = PowerTransferPathRouter.FindNearestPylonOrStorage(
        conduit.Position,
        conduit.ConnectionRange,
        conduit.Channel,
        simData.Pylons,
        simData.Storages);

      if (nearestStorage != null)
      {
        if (isReceivingPower)
        {
          PowerTransferPathRouter.EmitRoutedTransferEvents(
            nearestStorage.Position,
            nearestStorage.ConnectionRange,
            conduit.Position,
            conduit.ConnectionRange,
            conduit.Channel,
            simData.Pylons,
            isCharging: true,
            energyTransferred,
            outVisualEvents);
        }
        else
        {
          PowerTransferPathRouter.EmitRoutedTransferEvents(
            conduit.Position,
            conduit.ConnectionRange,
            nearestStorage.Position,
            nearestStorage.ConnectionRange,
            conduit.Channel,
            simData.Pylons,
            isCharging: false,
            energyTransferred,
            outVisualEvents);
        }
      }
      else if (nearestPylonOrStorage != null)
      {
        var fromPos = isReceivingPower ? nearestPylonOrStorage.Position : conduit.Position;
        var toPos = isReceivingPower ? conduit.Position : nearestPylonOrStorage.Position;
        outVisualEvents.Add(new PowerTransferVisualEvent(fromPos, toPos, isReceivingPower, energyTransferred));
      }
      else if (!isReceivingPower)
      {
        var nearestConsumer = PowerTransferPathRouter.FindNearestNode(conduit.Position, simData.Consumers, conduit.Channel);
        if (nearestConsumer != null)
        {
          PowerTransferPathRouter.EmitRoutedTransferEvents(
            conduit.Position,
            conduit.ConnectionRange,
            nearestConsumer.Position,
            nearestConsumer.ConnectionRange,
            conduit.Channel,
            simData.Pylons,
            isCharging: false,
            energyTransferred,
            outVisualEvents);
        }
      }
      else
      {
        var nearestSource = PowerTransferPathRouter.FindNearestNode(conduit.Position, simData.Sources, conduit.Channel);
        if (nearestSource != null)
        {
          PowerTransferPathRouter.EmitRoutedTransferEvents(
            nearestSource.Position,
            nearestSource.ConnectionRange,
            conduit.Position,
            conduit.ConnectionRange,
            conduit.Channel,
            simData.Pylons,
            isCharging: true,
            energyTransferred,
            outVisualEvents);
        }
      }
    }

    private static void EmitSourceVisuals(
      PowerSourceData source,
      float energyTransferred,
      PowerSimulationData simData,
      List<PowerTransferVisualEvent> outVisualEvents)
    {
      var targetStorage = FindNearestChargeableStorage(source.Position, simData.Storages, source.Channel)
        ?? PowerTransferPathRouter.FindNearestNode(source.Position, simData.Storages, source.Channel);

      if (targetStorage != null)
      {
        PowerTransferPathRouter.EmitRoutedTransferEvents(
          source.Position,
          source.ConnectionRange,
          targetStorage.Position,
          targetStorage.ConnectionRange,
          source.Channel,
          simData.Pylons,
          isCharging: true,
          energyTransferred,
          outVisualEvents);
        return;
      }

      var targetConsumer = PowerTransferPathRouter.FindNearestNode(source.Position, simData.Consumers, source.Channel);
      if (targetConsumer != null)
      {
        PowerTransferPathRouter.EmitRoutedTransferEvents(
          source.Position,
          source.ConnectionRange,
          targetConsumer.Position,
          targetConsumer.ConnectionRange,
          source.Channel,
          simData.Pylons,
          isCharging: true,
          energyTransferred,
          outVisualEvents);
      }
    }

    private static PowerStorageData? FindNearestChargeableStorage(
      UnityEngine.Vector3 originPos,
      IReadOnlyList<PowerStorageData>? storages,
      string channel)
    {
      if (storages == null || storages.Count == 0) return null;

      PowerStorageData? best = null;
      var bestSqr = float.PositiveInfinity;
      for (var i = 0; i < storages.Count; i++)
      {
        var storage = storages[i];
        if (storage == null || storage.EnergyCapacityRemaining <= 0f) continue;
        if (!PowerSystemComputeData.AreChannelsCompatible(channel, storage.Channel)) continue;

        var sqr = (storage.Position - originPos).sqrMagnitude;
        if (sqr < bestSqr)
        {
          bestSqr = sqr;
          best = storage;
        }
      }

      return best;
    }
  }
}