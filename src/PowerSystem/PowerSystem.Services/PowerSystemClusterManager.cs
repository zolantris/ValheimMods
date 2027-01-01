// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using PowerSystem;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.SharedScripts;
using PowerSystem.Enums;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Services
{
  public static class PowerSystemClusterManager
  {
    internal static readonly HashSet<int> _powerHashes = new();
    internal static readonly Dictionary<int, string> _powerHashToName = new();
    internal static readonly Dictionary<string, int> _powerNameToHash = new();
    internal static readonly Dictionary<int, IPowerClusterParticipant> _participants = new();
    internal static readonly float MaxJoinDistance = 8f;
    internal static readonly float MaxJoinSqr = MaxJoinDistance * MaxJoinDistance;

    internal static readonly Dictionary<string, List<ZDO>> _networks = new();
    public static IReadOnlyDictionary<string, List<ZDO>> Networks => _networks;
    internal static readonly Dictionary<string, PowerSimulationData> _cachedSimulateData = new();
    public static Action<ZDO, string, string> SetZdoString = PowerZdoDeltaWriter.SetDelta;

    public static void Init()
    {
      RegisterHashes();
      PowerServiceRegistry.Register(PowerNetworkService.Instance);
      PowerNetworkService.RegisterZdoHooks();
      PowerConsumerHookRegistry.AttachPylonHandler = prefab =>
      {
        if (prefab != null && prefab.GetComponent<PowerPylon>() == null)
        {
          prefab.AddComponent<PowerPylon>();
        }
      };
      PowerRuntimeHost.RailPowerHarnessFactory = () => new PowerSystemHarnessSimulation();
      PowerRpcManager.RegisterModuleRegistrar(PowerSystemRPC.RegisterAll);
      PowerRpcManager.RegisterModuleRegistrar(PowerShieldRPC.RegisterAll);
      PowerRpcManager.RegisterModuleRegistrar(PlayerEitrRPC.RegisterAll);
      PowerRuntimeHost.RegisterPrefabCallback(PowerSystemPrefabs.Instance.RegisterPrefabs);
      ZdoWatchController.OnDeserialize += zdo => RegisterPowerData(zdo);
      ZdoWatchController.OnLoad += zdo => RegisterPowerData(zdo);

      ZdoWatchController.OnReset += zdo => RemovePowerData(zdo);
      LoggerProvider.LogInfo("[PowerZDONetworkManager] Init complete.");
    }

    public static void RegisterParticipant(IPowerClusterParticipant participant)
    {
      if (participant == null) throw new ArgumentNullException(nameof(participant));
      _participants[participant.PrefabHash] = participant;
      RegisterHash(participant.PrefabHash, participant.PrefabName);
    }

    public static bool UnregisterParticipant(int prefabHash)
    {
      return _participants.Remove(prefabHash);
    }

    public static bool TryGetParticipant(int prefabHash, out IPowerClusterParticipant? participant)
    {
      return _participants.TryGetValue(prefabHash, out participant);
    }

    public static IReadOnlyCollection<IPowerClusterParticipant> GetParticipants()
    {
      return _participants.Values;
    }

    private static readonly int CorePylonHash = PowerPrefabNames.Mechanism_Power_Pylon.GetStableHashCode();
    private static readonly int CoreSourceCoalHash = PowerPrefabNames.Mechanism_Power_Source_Coal.GetStableHashCode();
    private static readonly int CoreSourceEitrHash = PowerPrefabNames.Mechanism_Power_Source_Eitr.GetStableHashCode();
    private static readonly int CoreConduitChargeHash = PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate.GetStableHashCode();
    private static readonly int CoreConduitDrainHash = PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate.GetStableHashCode();
    private static readonly int CoreStorageEitrHash = PowerPrefabNames.Mechanism_Power_Storage_Eitr.GetStableHashCode();
    private static readonly int CoreShieldGeneratorHash = PowerPrefabNames.Mechanism_Power_Shield_Generator.GetStableHashCode();
    private static readonly int CoreShieldEmitterDomeHash = PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome.GetStableHashCode();
    private static readonly int CoreShieldEmitter4x4Hash = PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4.GetStableHashCode();
    private static readonly int CoreShieldEmitter8x8Hash = PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8.GetStableHashCode();
    private static readonly int CoreShieldEmitterCustomHash = PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom.GetStableHashCode();

    private static void RegisterHashes()
    {
      // Core PowerSystem prefabs only; Swivel, LandVehicle, Rail, Station, and Logistics register as participants.
      RegisterHash(CorePylonHash, PowerPrefabNames.Mechanism_Power_Pylon);
      RegisterHash(CoreSourceCoalHash, PowerPrefabNames.Mechanism_Power_Source_Coal);
      RegisterHash(CoreSourceEitrHash, PowerPrefabNames.Mechanism_Power_Source_Eitr);
      RegisterHash(CoreConduitChargeHash, PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate);
      RegisterHash(CoreConduitDrainHash, PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate);
      RegisterHash(CoreStorageEitrHash, PowerPrefabNames.Mechanism_Power_Storage_Eitr);
      RegisterHash(CoreShieldGeneratorHash, PowerPrefabNames.Mechanism_Power_Shield_Generator);
      RegisterHash(CoreShieldEmitterDomeHash, PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome);
      RegisterHash(CoreShieldEmitter4x4Hash, PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4);
      RegisterHash(CoreShieldEmitter8x8Hash, PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8);
      RegisterHash(CoreShieldEmitterCustomHash, PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom);
    }

    public static void RegisterHash(int hash, string hashName)
    {
      _powerHashes.Add(hash);
      if (!_powerHashToName.ContainsKey(hash)) _powerHashToName[hash] = hashName;
      if (!_powerNameToHash.ContainsKey(hashName)) _powerNameToHash[hashName] = hash;
    }

    // --- Registration/Removal, all handled by PowerNetworkDataManager ---

    public static void RegisterPowerData(ZDO zdo)
    {
      if (zdo == null || !_powerHashes.Contains(zdo.GetPrefab())) return;
      if (PowerSystemRegistry.ContainsZDO(zdo)) return; // already registered

      if (ZNet.instance != null && ZNet.instance.IsServer())
        ZdoWatchController.Instance?.GetOrCreatePersistentID(zdo);

      var data = CreatePowerDataForZdo(zdo);
      if (data != null)
      {
        PowerSystemRegistry.Register(zdo, data);
      }
    }

    internal static PowerSystemComputeData? CreatePowerDataForZdo(ZDO? zdo)
    {
      if (zdo == null || !_powerHashes.Contains(zdo.GetPrefab())) return null;

      var prefab = zdo.GetPrefab();
      if (_participants.TryGetValue(prefab, out var participant))
      {
        return CreatePowerDataForRole(zdo, participant.Role);
      }

      switch (prefab)
      {
        case var p when p == CoreConduitChargeHash:
        case var p2 when p2 == CoreConduitDrainHash:
          return new PowerConduitData(zdo);
        case var p when p == CoreStorageEitrHash:
          return new PowerStorageData(zdo);
        case var p when p == CoreSourceEitrHash:
        case var p2 when p2 == CoreSourceCoalHash:
          return new PowerSourceData(zdo);
        case var p when p == CorePylonHash:
          return new PowerPylonData(zdo);
        case var p when p == CoreShieldGeneratorHash:
          return new PowerShieldGeneratorData(zdo);
        case var p when p == CoreShieldEmitterDomeHash:
        case var p2 when p2 == CoreShieldEmitter4x4Hash:
        case var p3 when p3 == CoreShieldEmitter8x8Hash:
        case var p4 when p4 == CoreShieldEmitterCustomHash:
          return new PowerShieldEmitterData(zdo);
        default:
          return null;
      }
    }

    internal static PowerSystemComputeData? CreatePowerDataForRole(ZDO zdo, PowerClusterRole role)
    {
      return role switch
      {
        PowerClusterRole.Source => new PowerSourceData(zdo),
        PowerClusterRole.Storage => new PowerStorageData(zdo),
        PowerClusterRole.Consumer => new PowerConsumerData(zdo),
        PowerClusterRole.PassiveConsumer => new PowerConsumerData(zdo) { IsDemanding = false },
        PowerClusterRole.Conduit => new PowerConduitData(zdo),
        PowerClusterRole.Pylon => new PowerPylonData(zdo),
        _ => null
      };
    }

    private static void RemovePowerData(ZDO? zdo)
    {
      if (zdo == null) return;
      if (!_powerHashes.Contains(zdo.GetPrefab()) || !PowerSystemRegistry.ContainsZDO(zdo)) return;
      PowerSystemRegistry.Unregister(zdo);
    }

    public static int GetVehicleId(ZDO? zdo)
    {
      if (zdo == null) return 0;
      return zdo.GetInt(PowerZdoVars.MBParentIdKey, 0);
    }

    // --- Cluster/network rebuilds and logging ---

    public static float GetNodeJoinRange(ZDO? zdo)
    {
      if (zdo == null) return MaxJoinDistance;
      var prefab = zdo.GetPrefab();
      if (_participants.TryGetValue(prefab, out var participant) && participant.MinJoinRange > 0f)
      {
        var baseRange = participant.Role == PowerClusterRole.Pylon
          ? PowerSystemComputeData.PowerRangePylonDefault
          : PowerSystemComputeData.PowerRangeDefault;
        return Mathf.Max(baseRange, participant.MinJoinRange);
      }

      if (prefab == CorePylonHash)
      {
        return PowerSystemComputeData.PowerRangePylonDefault > 0f
          ? PowerSystemComputeData.PowerRangePylonDefault
          : MaxJoinDistance;
      }

      return PowerSystemComputeData.PowerRangeDefault > 0f
        ? PowerSystemComputeData.PowerRangeDefault
        : MaxJoinDistance;
    }

    public static string GetNodeChannel(ZDO? zdo)
    {
      if (zdo == null) return string.Empty;
      return PowerSystemComputeData.NormalizeChannel(zdo.GetString(PowerZdoVars.PowerSystem_Channel, string.Empty));
    }

    public static PowerSharingMode GetNodeSharingMode(ZDO? zdo)
    {
      if (zdo == null) return PowerSharingMode.VehicleInternalOnly;
      var raw = zdo.GetInt(PowerZdoVars.PowerSystem_SharingMode, (int)PowerSharingMode.VehicleInternalOnly);
      return Enum.IsDefined(typeof(PowerSharingMode), raw)
        ? (PowerSharingMode)raw
        : PowerSharingMode.VehicleInternalOnly;
    }

    public static void RebuildClusters()
    {
      var canWriteNetworkIds =
        ZNet.instance == null || ZNet.instance.IsServer();
      RebuildClusters(canWriteNetworkIds);
    }

    public static void RebuildClusters(bool canWriteNetworkIds)
    {
      _networks.Clear();
      ResetPowerNetworkSimDataCache();

      var zdos = new List<ZDO>(PowerSystemRegistry.GetAllZDOs());
      var clusters = PowerClusterBuilder.BuildClusters(
        zdos,
        PowerSystemComputeData.ResolveWorldPosition,
        GetVehicleId,
        GetNodeJoinRange,
        GetNodeChannel,
        GetNodeSharingMode);

      foreach (var cluster in clusters)
      {
        var networkId = CreateStableNetworkId(cluster);

        // Assign the chosen network ID to every ZDO in the cluster and sync in-memory data
        foreach (var zdo in cluster)
        {
          if (canWriteNetworkIds)
          {
            SetZdoString(zdo, PowerZdoVars.PowerSystem_NetworkId, networkId);
          }
          if (PowerSystemRegistry.TryGetData<PowerSystemComputeData>(zdo, out var computeData) && computeData != null)
          {
            computeData.NetworkId = networkId;
          }
        }

        // Register the cluster
        _networks[networkId] = cluster;

        // (Optional) Warn if cluster is unusually large
        if (cluster.Count > 0)
        {
          var origin = PowerSystemComputeData.ResolveWorldPosition(cluster[0]);
          var maxDist = cluster.Max(z => Vector3.Distance(PowerSystemComputeData.ResolveWorldPosition(z), origin));
          if (maxDist > 250f)
            LoggerProvider.LogWarning($"[PowerZDONetworkManager] Large network {networkId} spans {maxDist:F1} units");
        }
      }

      PowerNetworkDemandHistoryStore.PruneInactiveNetworks(_networks.Keys);
      NetworkRebuildLogger();
    }

    internal static string CreateStableNetworkId(IReadOnlyList<ZDO> cluster)
    {
      if (cluster == null || cluster.Count == 0)
      {
        return string.Empty;
      }

      ZDO? first = null;
      for (var i = 0; i < cluster.Count; i++)
      {
        var candidate = cluster[i];
        if (candidate == null || !candidate.IsValid()) continue;
        if (first == null ||
            candidate.m_uid.UserID < first.m_uid.UserID ||
            (candidate.m_uid.UserID == first.m_uid.UserID &&
             candidate.m_uid.ID < first.m_uid.ID))
        {
          first = candidate;
        }
      }

      return first == null
        ? string.Empty
        : $"power_{first.m_uid.UserID}_{first.m_uid.ID}";
    }

    public static bool IsLogisticsPowerNode(int prefabHash)
    {
      return _participants.TryGetValue(prefabHash, out var participant) &&
             participant.Role == PowerClusterRole.PassiveConsumer;
    }

    public static void NetworkRebuildLogger()
    {
      LoggerProvider.LogDebug($"[PowerZDONetworkManager] Rebuilt {_networks.Count} networks from {PowerSystemRegistry.GetAllZDOs().Count} ZDOs.");

#if DEBUG
      foreach (var keyValuePair in _networks)
      {
        var loggerString = $"[PowerZDONetworkManager] Network {keyValuePair.Key} has {keyValuePair.Value.Count} ZDOs.";
        var nearest = string.Empty;
        keyValuePair.Value.ForEach(zdo =>
        {
          if (zdo == null) return;
          if (!_powerHashToName.TryGetValue(zdo.GetPrefab(), out var prefabName))
          {
            prefabName = "Unknown";
          }
          if (nearest == string.Empty)
          {
            nearest = $"\nPosition: {zdo.GetPosition()}";
            loggerString += nearest;
          }
          loggerString += $"\n\tPrefabName: <{prefabName}>, Hash: <{zdo.GetPrefab()}>";
        });
        LoggerProvider.LogDebugDebounced(loggerString);
      }
#endif
    }

    // --- Simulation Data Caching/Rebuild ---

    public static bool TryBuildPowerNetworkSimData(string networkId, out PowerSimulationData simData, bool forceUpdate = false)
    {
      if (!_cachedSimulateData.TryGetValue(networkId, out simData) || forceUpdate)
      {
        if (!Networks.TryGetValue(networkId, out var zdos) || zdos == null)
        {
#if DEBUG
          LoggerProvider.LogDebugDebounced($"networkId: {networkId}, Network not found for zdos");
#endif
          return false;
        }

        BuildPowerNetworkSimData(networkId, zdos);
        simData = _cachedSimulateData[networkId]; // safe: just built
      }

      return simData != null;
    }

    public static void ResetPowerNetworkSimDataCache()
    {
      _cachedSimulateData.Clear();
    }

    public static void BuildPowerNetworkSimData(string networkId, List<ZDO> zdos)
    {
      var simData = new PowerSimulationData();

      // LoggerProvider.LogDev($"[SIM] Rebuilding {networkId} with {zdos.Count} ZDOs");

      foreach (var zdo in zdos)
      {
        var prefab = zdo.GetPrefab();

        if (_participants.TryGetValue(prefab, out var participant))
        {
          AddParticipantToSimData(simData, zdo, participant.Role);
          continue;
        }

        if (prefab == CoreSourceCoalHash ||
            prefab == CoreSourceEitrHash)
        {
          if (PowerSystemRegistry.TryGetData<PowerSourceData>(zdo, out var source))
            simData.Sources.Add(source);
        }
        else if (prefab == CoreStorageEitrHash)
        {
          if (PowerSystemRegistry.TryGetData<PowerStorageData>(zdo, out var storage))
            simData.Storages.Add(storage);
        }
        else if (prefab == CoreConduitChargeHash ||
                 prefab == CoreConduitDrainHash)
        {
          if (PowerSystemRegistry.TryGetData<PowerConduitData>(zdo, out var conduit))
          {
            simData.Conduits.Add(conduit);
          }
        }
        else if (prefab == CorePylonHash)
        {
          if (PowerSystemRegistry.TryGetData<PowerPylonData>(zdo, out var pylon))
          {
            simData.Pylons.Add(pylon);
          }
        }
        else if (prefab == CoreShieldGeneratorHash)
        {
          if (PowerSystemRegistry.TryGetData<PowerShieldGeneratorData>(zdo, out var shieldGen))
          {
            simData.ShieldGenerators.Add(shieldGen);
          }
        }
        else if (prefab == CoreShieldEmitterDomeHash ||
                 prefab == CoreShieldEmitter4x4Hash ||
                 prefab == CoreShieldEmitter8x8Hash ||
                 prefab == CoreShieldEmitterCustomHash)
        {
          if (PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(zdo, out var shieldEmitter))
          {
            simData.ShieldEmitters.Add(shieldEmitter);
          }
        }
      }

      _cachedSimulateData[networkId] = simData;
    }

    private static void AddParticipantToSimData(PowerSimulationData simData, ZDO zdo, PowerClusterRole role)
    {
      switch (role)
      {
        case PowerClusterRole.Source:
          if (PowerSystemRegistry.TryGetData<PowerSourceData>(zdo, out var source)) simData.Sources.Add(source);
          break;
        case PowerClusterRole.Storage:
          if (PowerSystemRegistry.TryGetData<PowerStorageData>(zdo, out var storage)) simData.Storages.Add(storage);
          break;
        case PowerClusterRole.Consumer:
          if (PowerSystemRegistry.TryGetData<PowerConsumerData>(zdo, out var consumer)) simData.Consumers.Add(consumer);
          break;
        case PowerClusterRole.Conduit:
          if (PowerSystemRegistry.TryGetData<PowerConduitData>(zdo, out var conduit)) simData.Conduits.Add(conduit);
          break;
        case PowerClusterRole.Pylon:
          if (PowerSystemRegistry.TryGetData<PowerPylonData>(zdo, out var pylon)) simData.Pylons.Add(pylon);
          break;
        case PowerClusterRole.PassiveConsumer:
        case PowerClusterRole.None:
        default:
          break;
      }
    }
  }
}