using PowerSystem.Components;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using PowerSystem.Config;
using PowerSystem.RPC;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Services
{
  /// <summary>
  /// Production <see cref="IPowerService"/> backed by <see cref="PowerSystemClusterManager"/>
  /// and <see cref="PowerSystemRegistry"/>.
  /// Registered into <see cref="PowerServiceRegistry"/> on PowerSystem initialization.
  /// </summary>
  public sealed class PowerNetworkService : IPowerService
  {
    public static PowerNetworkService Instance { get; } = new PowerNetworkService();
    internal static Action<ZDO, string, float> SetZdoFloat = PowerZdoDeltaWriter.SetDelta;
    internal static Action<IReadOnlyList<PowerTransferVisualEvent>, float> DispatchTransferVisualEvents =
      PowerSystemRPC.Broadcast_PowerTransferVisuals;
    internal static Action<Vector3, Vector3, bool, Vector3, Vector3, float> DispatchDirectTransferBeam =
      PowerSystemRPC.Broadcast_DirectTransferBeam;

    public bool IsPowerSystemActive => true;

    public float PylonConnectionRange => PowerSystemConfig.PowerPylonRange?.Value ?? 60f;

    public float SimulationDistanceThreshold => PowerSystemConfig.PowerSimulationDistanceThreshold?.Value ?? 50f;

    public bool DoSwivelsRequirePower => !(PowerSystemConfig.Swivels_DoNotRequirePower?.Value ?? false);

    public sealed class PowerConsumerDataHandle : IPowerConsumerHandle
    {
      public PowerConsumerData Data { get; }

      public PowerConsumerDataHandle(PowerConsumerData data)
      {
        Data = data ?? throw new ArgumentNullException(nameof(data));
      }

      public bool IsDemanding => Data.IsDemanding;
      public bool IsPowerDenied => !Data.CanRunConsumerForDeltaTime(1f);
      public string NetworkId => Data.NetworkId ?? string.Empty;

      public void SetDemandState(bool demanding)
      {
        Data.SetDemandState(demanding);
      }

      public void SetPowerIntensity(int intensityLevel)
      {
        Data.SetPowerIntensity((PowerIntensityLevel)intensityLevel);
      }

      public void Load()
      {
        Data.Load();
      }

      public void Save()
      {
        Data.Save();
      }
    }

    public sealed class PowerConsumerBridgeHandle : IPowerConsumerHandle
    {
      public PowerConsumerBridge Bridge { get; }

      public PowerConsumerBridgeHandle(PowerConsumerBridge bridge)
      {
        if (bridge == null) throw new ArgumentNullException(nameof(bridge));
        Bridge = bridge;
      }

      public bool IsDemanding => Bridge != null && Bridge.IsDemanding;
      public bool IsPowerDenied => Bridge != null && Bridge.IsPowerDenied;
      public string NetworkId => Bridge != null && Bridge.Data != null ? Bridge.Data.NetworkId ?? string.Empty : string.Empty;

      public void SetDemandState(bool demanding)
      {
        if (Bridge != null && Bridge.Data != null)
        {
          Bridge.Data.SetDemandState(demanding);
        }
      }

      public void SetPowerIntensity(int intensityLevel)
      {
        if (Bridge != null && Bridge.Data != null)
        {
          Bridge.Data.SetPowerIntensity((PowerIntensityLevel)intensityLevel);
        }
      }

      public void Load()
      {
        if (Bridge != null && Bridge.Data != null)
        {
          Bridge.Data.Load();
        }
      }

      public void Save()
      {
        if (Bridge != null && Bridge.Data != null)
        {
          Bridge.Data.Save();
        }
      }
    }

    public static void RegisterZdoHooks()
    {
      PowerConsumerHookRegistry.SetConsumerDemandHandler = HandleSetConsumerDemand;
      PowerConsumerHookRegistry.CreateConsumerHandleHandler = HandleCreateConsumerHandle;
      PowerConsumerHookRegistry.AttachConsumerHandler = HandleAttachConsumer;
      PowerConsumerHookRegistry.RequestUpdateConsumerHandler = HandleRequestUpdateConsumer;
      PowerConsumerHookRegistry.RegisterPowerDataHandler = HandleRegisterPowerData;
    }

    private static void HandleRegisterPowerData(object zdoObj)
    {
      if (zdoObj is ZDO zdo)
      {
        PowerSystemClusterManager.RegisterPowerData(zdo);
      }
    }

    public static void UnregisterZdoHooks()
    {
      PowerConsumerHookRegistry.Reset();
    }

    private static IPowerConsumerHandle? HandleAttachConsumer(GameObject target)
    {
      if (target == null) return null;
      var bridge = target.GetComponent<PowerConsumerBridge>();
      if (bridge == null)
      {
        bridge = target.AddComponent<PowerConsumerBridge>();
      }

      return new PowerConsumerBridgeHandle(bridge);
    }

    private static void HandleRequestUpdateConsumer(object zdoObj, IPowerConsumerHandle handle)
    {
      if (zdoObj is not ZDO zdo || handle == null) return;
      PowerConsumerData? data = handle is PowerConsumerBridgeHandle bh
        ? (bh.Bridge != null ? bh.Bridge.Data : null)
        : (handle is PowerConsumerDataHandle dh ? dh.Data : null);
      if (data != null)
      {
        PowerSystemRPC.Request_UpdatePowerConsumer(zdo.m_uid, data);
      }
    }

    private static void HandleSetConsumerDemand(object zdoObj, bool isDemanding, bool notifyNearby)
    {
      if (zdoObj is not ZDO zdo) return;
      PowerSystemRPC.Server_UpdatePowerConsumer(zdo, isDemanding);
      if (!notifyNearby) return;
      if (PowerSystemRegistry.TryGetData<PowerConsumerData>(zdo, out var powerData) && powerData != null)
      {
        if (powerData.IsDemanding != isDemanding)
        {
          powerData.SetDemandState(isDemanding);
        }

        if (PowerSystemClusterManager.TryBuildPowerNetworkSimData(powerData.NetworkId, out var simNetworkData) &&
            simNetworkData != null)
        {
          PowerSystemRPC.Request_PowerZDOsChangedToNearbyPlayers(
            powerData.NetworkId,
            new List<ZDOID> { zdo.m_uid },
            simNetworkData);
        }
      }
    }

    private static IPowerConsumerHandle? HandleCreateConsumerHandle(object zdoObj)
    {
      if (zdoObj is not ZDO zdo) return null;
      return new PowerConsumerDataHandle(new PowerConsumerData(zdo));
    }

    public void GetNetworkEnergySummary(string networkId, out float available, out float capacity)
    {
      available = 0f;
      capacity = 0f;
      if (string.IsNullOrEmpty(networkId)) return;
      if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData) || simData == null) return;

      for (var i = 0; i < simData.Storages.Count; i++)
      {
        var storage = simData.Storages[i];
        if (storage == null) continue;
        var zdoEnergy = storage.zdo != null && storage.zdo.IsValid()
          ? storage.zdo.GetFloat(PowerZdoVars.PowerSystem_Energy, storage.Energy)
          : storage.Energy;
        var zdoCap = storage.zdo != null && storage.zdo.IsValid()
          ? storage.zdo.GetFloat(PowerZdoVars.PowerSystem_EnergyCapacity, storage.EnergyCapacity)
          : storage.EnergyCapacity;
        available += Mathf.Max(0f, Mathf.Max(storage.Energy, zdoEnergy));
        capacity += Mathf.Max(0f, Mathf.Max(storage.EnergyCapacity, zdoCap));
      }
    }

    public string GetMechanismRequiredPowerStatus(bool hasPower)
    {
      return PowerNetworkController.GetMechanismRequiredPowerStatus(hasPower);
    }

    public string GetNetworkPowerStatusString(string networkId)
    {
      return PowerNetworkController.GetNetworkPowerStatusString(networkId);
    }

    public float GetAvailableNetworkEnergy(string networkId)
    {
      if (string.IsNullOrEmpty(networkId)) return 0f;
      if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData) || simData == null)
      {
        return 0f;
      }

      var total = 0f;
      for (var i = 0; i < simData.Storages.Count; i++)
      {
        var storage = simData.Storages[i];
        if (storage == null) continue;
        var zdoEnergy = storage.zdo != null && storage.zdo.IsValid()
          ? storage.zdo.GetFloat(PowerZdoVars.PowerSystem_Energy, storage.Energy)
          : storage.Energy;
        total += Mathf.Max(0f, Mathf.Max(storage.Energy, zdoEnergy));
      }

      return total;
    }

    public float ConsumeNetworkEnergy(string networkId, float requestedAmount)
    {
      if (string.IsNullOrEmpty(networkId) ||
          float.IsNaN(requestedAmount) ||
          float.IsInfinity(requestedAmount) ||
          requestedAmount <= 0f)
      {
        return 0f;
      }

      if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData) || simData == null)
      {
        return 0f;
      }

      var remaining = requestedAmount;
      var consumed = 0f;
      for (var i = 0; i < simData.Storages.Count && remaining > 0f; i++)
      {
        var storage = simData.Storages[i];
        if (storage == null) continue;
        var zdo = storage.zdo;
        var currentEnergy = zdo != null && zdo.IsValid()
          ? Mathf.Max(0f, Mathf.Max(storage.Energy, zdo.GetFloat(PowerZdoVars.PowerSystem_Energy, storage.Energy)))
          : Mathf.Max(0f, storage.Energy);
        if (currentEnergy <= 0f) continue;

        var take = Mathf.Min(currentEnergy, remaining);
        var nextEnergy = Mathf.Max(0f, currentEnergy - take);
        storage.Energy = nextEnergy;
        storage.Save();
        if (zdo != null && zdo.IsValid())
        {
          if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
          SetZdoFloat(zdo, PowerZdoVars.PowerSystem_Energy, nextEnergy);
        }
        remaining -= take;
        consumed += take;
      }

      // Drain from any connected Eitr Drain Plates when storage cannot cover the request.
      for (var i = 0; i < simData.Conduits.Count && remaining > 0f; i++)
      {
        var conduit = simData.Conduits[i];
        if (conduit == null || conduit.Mode != PowerConduitMode.Drain) continue;
        var drained = conduit.SimulateConduit(remaining, 1f);
        if (drained <= 0f) continue;

        remaining -= drained;
        consumed += drained;
      }

      return consumed;
    }

    public bool TryConsumeNetworkEnergy(string networkId, float requiredAmount)
    {
      if (float.IsNaN(requiredAmount) || float.IsInfinity(requiredAmount))
      {
        return false;
      }

      if (requiredAmount <= 0f)
      {
        return true;
      }

      if (string.IsNullOrEmpty(networkId)) return false;
      if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData) || simData == null)
      {
        return false;
      }

      var available = 0f;
      for (var i = 0; i < simData.Storages.Count; i++)
      {
        var storage = simData.Storages[i];
        if (storage != null && storage.Energy > 0f)
        {
          available += storage.Energy;
        }
      }

      if (available < requiredAmount)
      {
        return false;
      }

      var remaining = requiredAmount;
      for (var i = 0; i < simData.Storages.Count && remaining > 0f; i++)
      {
        var storage = simData.Storages[i];
        if (storage == null || storage.Energy <= 0f) continue;

        var take = Mathf.Min(storage.Energy, remaining);
        storage.Energy = Mathf.Max(0f, storage.Energy - take);
        storage.Save();
        remaining -= take;
      }

      return true;
    }

    public bool TryReserveNetworkEnergy(
      string networkId,
      float requiredAmount,
      out PowerEnergyReservation? reservation)
    {
      reservation = null;
      if (float.IsNaN(requiredAmount) || float.IsInfinity(requiredAmount))
      {
        return false;
      }

      if (requiredAmount <= 0f)
      {
        reservation = new PowerEnergyReservation(networkId, 0f, 0f, false);
        return true;
      }

      if (string.IsNullOrEmpty(networkId)) return false;
      if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData) || simData == null)
      {
        return false;
      }

      var available = 0f;
      for (var i = 0; i < simData.Storages.Count; i++)
      {
        var storage = simData.Storages[i];
        if (storage != null && storage.Energy > 0f)
        {
          available += storage.Energy;
        }
      }

      if (available < requiredAmount)
      {
        return false;
      }

      var deductions = new List<(PowerStorageData Storage, float Amount)>();
      var remaining = requiredAmount;
      for (var i = 0; i < simData.Storages.Count && remaining > 0f; i++)
      {
        var storage = simData.Storages[i];
        if (storage == null || storage.Energy <= 0f) continue;

        var take = Mathf.Min(storage.Energy, remaining);
        storage.Energy = Mathf.Max(0f, storage.Energy - take);
        storage.Save();
        deductions.Add((storage, take));
        remaining -= take;
      }

      reservation = new PowerEnergyReservation(
        networkId,
        requiredAmount,
        requiredAmount - remaining,
        false,
        () =>
        {
          for (var i = 0; i < deductions.Count; i++)
          {
            var entry = deductions[i];
            if (entry.Storage == null) continue;
            entry.Storage.Energy = entry.Storage.EnergyCapacity > 0f
              ? Mathf.Min(entry.Storage.EnergyCapacity, entry.Storage.Energy + entry.Amount)
              : entry.Storage.Energy + entry.Amount;
            entry.Storage.Save();
          }
        });

      return true;
    }

    public void RefundReservation(PowerEnergyReservation? reservation)
    {
      reservation?.Refund();
    }

    public bool TryFindNearestNetwork(Vector3 worldPosition, float maxRange, out string networkId)
    {
      networkId = string.Empty;
      if (float.IsNaN(maxRange) || float.IsInfinity(maxRange) || maxRange <= 0f)
      {
        return false;
      }

      var bestSqr = maxRange * maxRange;
      var found = false;

      foreach (var kvp in PowerSystemClusterManager.Networks)
      {
        var zdos = kvp.Value;
        if (string.IsNullOrEmpty(kvp.Key) || zdos == null) continue;
        for (var i = 0; i < zdos.Count; i++)
        {
          var zdo = zdos[i];
          if (zdo == null || !zdo.IsValid()) continue;
          var sqr = (zdo.GetPosition() - worldPosition).sqrMagnitude;
          if (sqr <= bestSqr)
          {
            bestSqr = sqr;
            networkId = kvp.Key;
            found = true;
          }
        }
      }

      return found;
    }

    public void GetVehicleOnboardStorageTotals(int vehiclePersistentId, out float totalEnergy, out float totalCapacity)
    {
      totalEnergy = 0f;
      totalCapacity = 0f;
      if (vehiclePersistentId == 0) return;

      var storages = PowerSystemRegistry.GetAllStorages();
      for (var i = 0; i < storages.Count; i++)
      {
        var storage = storages[i];
        var zdo = storage?.zdo;
        if (storage == null || zdo == null || !zdo.IsValid()) continue;
        if (zdo.GetInt(PowerZdoVars.MBParentIdHash, 0) != vehiclePersistentId) continue;

        var currentEnergy = Mathf.Max(0f, Mathf.Max(storage.Energy, zdo.GetFloat(PowerZdoVars.PowerSystem_Energy, storage.Energy)));
        var capacity = Mathf.Max(0f, Mathf.Max(storage.EnergyCapacity, zdo.GetFloat(PowerZdoVars.PowerSystem_EnergyCapacity, storage.EnergyCapacity)));
        totalEnergy += currentEnergy;
        totalCapacity += capacity;
      }
    }

    public float ConsumeVehicleOnboardStorageEnergy(int vehiclePersistentId, float amount)
    {
      if (vehiclePersistentId == 0 ||
          float.IsNaN(amount) ||
          float.IsInfinity(amount) ||
          amount <= 0f)
      {
        return 0f;
      }

      var remaining = amount;
      var consumed = 0f;
      var storages = PowerSystemRegistry.GetAllStorages();
      for (var i = 0; i < storages.Count && remaining > 0f; i++)
      {
        var storage = storages[i];
        var zdo = storage?.zdo;
        if (storage == null || zdo == null || !zdo.IsValid()) continue;
        if (zdo.GetInt(PowerZdoVars.MBParentIdHash, 0) != vehiclePersistentId) continue;

        var currentEnergy = Mathf.Max(0f, Mathf.Max(storage.Energy, zdo.GetFloat(PowerZdoVars.PowerSystem_Energy, storage.Energy)));
        if (currentEnergy <= 0f) continue;

        var take = Mathf.Min(currentEnergy, remaining);
        var nextEnergy = Mathf.Max(0f, currentEnergy - take);
        storage.Energy = nextEnergy;
        storage.Save();
        if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
        SetZdoFloat(zdo, PowerZdoVars.PowerSystem_Energy, nextEnergy);
        remaining -= take;
        consumed += take;
      }

      return consumed;
    }

    public float ChargeVehicleFromOnboardSources(
      int vehiclePersistentId,
      float deltaTime,
      float missingEnergy,
      float maxTransferPerSecond)
    {
      if (vehiclePersistentId == 0 ||
          float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f ||
          float.IsNaN(missingEnergy) || float.IsInfinity(missingEnergy) || missingEnergy <= 0f ||
          float.IsNaN(maxTransferPerSecond) || float.IsInfinity(maxTransferPerSecond) || maxTransferPerSecond <= 0f)
      {
        return 0f;
      }

      var remainingMissing = missingEnergy;
      var totalTransferred = 0f;
      var maxThisStep = maxTransferPerSecond * deltaTime;

      var sources = PowerSystemRegistry.GetAllSources();
      for (var i = 0; i < sources.Count && remainingMissing > 0f; i++)
      {
        var source = sources[i];
        var zdo = source?.zdo;
        if (source == null || zdo == null || !zdo.IsValid()) continue;
        if (zdo.GetInt(PowerZdoVars.MBParentIdHash, 0) != vehiclePersistentId) continue;

        source.ConsolidateFuel();
        var cap = Mathf.Min(remainingMissing, maxThisStep);
        var available = source.RequestAvailablePower(deltaTime, cap, true);
        if (available <= 0f) continue;

        var taken = Mathf.Min(available, remainingMissing);
        source.CommitEnergyUsed(taken);
        source.SetRunning(true);
        source.Save();
        remainingMissing -= taken;
        totalTransferred += taken;
      }

      var conduits = PowerSystemRegistry.GetAllConduits();
      for (var i = 0; i < conduits.Count && remainingMissing > 0f; i++)
      {
        var conduit = conduits[i];
        var zdo = conduit?.zdo;
        if (conduit == null || conduit.Mode != PowerConduitMode.Drain || zdo == null || !zdo.IsValid()) continue;
        if (zdo.GetInt(PowerZdoVars.MBParentIdHash, 0) != vehiclePersistentId) continue;

        var cap = Mathf.Min(remainingMissing, maxThisStep);
        var drained = conduit.SimulateConduit(cap, deltaTime);
        if (drained <= 0f) continue;

        remainingMissing -= drained;
        totalTransferred += drained;
      }

      return totalTransferred;
    }

    public void EmitNodePowerTransferVisual(
      string networkId,
      int vehiclePersistentId,
      Vector3 targetTopPosition,
      Vector3 targetBottomPosition,
      float maxRange,
      float energyTransferred)
    {
      if (float.IsNaN(energyTransferred) || float.IsInfinity(energyTransferred) || energyTransferred <= 0f)
      {
        return;
      }

      if (TryResolveNodeTransferSourcePosition(
            networkId,
            vehiclePersistentId,
            targetTopPosition,
            maxRange,
            out var sourcePos))
      {
        var events = new List<PowerTransferVisualEvent>(1)
        {
          new PowerTransferVisualEvent(sourcePos, targetTopPosition, isChargingVehicle: true, energyTransferred)
        };
        DispatchTransferVisualEvents(events, Mathf.Max(60f, maxRange));
      }

      if ((targetBottomPosition - targetTopPosition).sqrMagnitude > 0.0001f)
      {
        DispatchDirectTransferBeam(
          targetTopPosition,
          targetBottomPosition,
          true,
          Vector3.down,
          Vector3.down,
          Mathf.Max(60f, maxRange));
      }
    }

    internal static bool TryResolveNodeTransferSourcePosition(
      string networkId,
      int vehiclePersistentId,
      Vector3 targetPosition,
      float maxRange,
      out Vector3 sourcePosition)
    {
      sourcePosition = Vector3.zero;
      var safeRange = maxRange > 0f && !float.IsNaN(maxRange) && !float.IsInfinity(maxRange) ? maxRange : 0f;

      if (!string.IsNullOrEmpty(networkId) &&
          PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData) &&
          simData != null)
      {
        var networkSource = PowerTransferPathRouter.FindNearestPylonOrStorage(
          targetPosition,
          safeRange,
          string.Empty,
          simData.Pylons,
          simData.Storages);
        if (networkSource != null)
        {
          sourcePosition = networkSource.Position;
          return true;
        }

        // Fallback to the nearest in-range Eitr Drain Plate when no pylon or storage is present.
        PowerConduitData? bestConduit = null;
        var bestConduitSqr = safeRange * safeRange;
        for (var i = 0; i < simData.Conduits.Count; i++)
        {
          var conduit = simData.Conduits[i];
          if (conduit == null || conduit.Mode != PowerConduitMode.Drain) continue;
          var sqr = (conduit.Position - targetPosition).sqrMagnitude;
          if (sqr <= bestConduitSqr)
          {
            bestConduitSqr = sqr;
            bestConduit = conduit;
          }
        }

        if (bestConduit != null)
        {
          sourcePosition = bestConduit.Position;
          return true;
        }
      }

      if (vehiclePersistentId != 0)
      {
        var allPylons = PowerSystemRegistry.GetAllPylons();
        var onboardStorages = new List<PowerStorageData>();
        var allStorages = PowerSystemRegistry.GetAllStorages();
        for (var i = 0; i < allStorages.Count; i++)
        {
          var storage = allStorages[i];
          var zdo = storage?.zdo;
          if (storage == null || zdo == null || !zdo.IsValid()) continue;
          if (zdo.GetInt(PowerZdoVars.MBParentIdHash, 0) != vehiclePersistentId) continue;
          onboardStorages.Add(storage);
        }

        var vehicleSource = PowerTransferPathRouter.FindNearestPylonOrStorage(
          targetPosition,
          safeRange,
          string.Empty,
          allPylons,
          onboardStorages);
        if (vehicleSource != null)
        {
          sourcePosition = vehicleSource.Position;
          return true;
        }
      }

      return false;
    }

    public void RegisterClusterParticipant(IPowerClusterParticipant participant)
    {
      PowerSystemClusterManager.RegisterParticipant(participant);
    }

    public bool UnregisterClusterParticipant(int prefabHash)
    {
      return PowerSystemClusterManager.UnregisterParticipant(prefabHash);
    }

    public bool TryGetClusterParticipant(int prefabHash, out IPowerClusterParticipant? participant)
    {
      return PowerSystemClusterManager.TryGetParticipant(prefabHash, out participant);
    }

    public IReadOnlyCollection<IPowerClusterParticipant> GetClusterParticipants()
    {
      return PowerSystemClusterManager.GetParticipants();
    }
  }
}
