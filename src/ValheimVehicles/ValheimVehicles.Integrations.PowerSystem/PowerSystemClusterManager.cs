// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.SharedScripts.PowerSystem.Enums;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.Structs;
using ZdoWatcher;
using Zolantris.Shared;

namespace ValheimVehicles.Integrations
{
  public static class PowerSystemClusterManager
  {
    internal static readonly HashSet<int> _powerHashes = new();
    internal static readonly Dictionary<int, string> _powerHashToName = new();
    internal static readonly Dictionary<string, int> _powerNameToHash = new();
    internal static readonly float MaxJoinDistance = 8f;
    internal static readonly float MaxJoinSqr = MaxJoinDistance * MaxJoinDistance;

    internal static readonly Dictionary<string, List<ZDO>> _networks = new();
    public static IReadOnlyDictionary<string, List<ZDO>> Networks => _networks;
    internal static readonly Dictionary<string, PowerSimulationData> _cachedSimulateData = new();
    public static Action<ZDO, string, string> SetZdoString = ValheimExtensions.SetDelta;

    private static readonly int LogisticsSupplyHash = LogisticsPrefabNames.SupplyCrate.GetStableHashCode();
    private static readonly int LogisticsDemandHash = LogisticsPrefabNames.DemandCrate.GetStableHashCode();
    private static readonly int LogisticsBufferHash = LogisticsPrefabNames.BufferCrate.GetStableHashCode();
    private static readonly int LogisticsCollectorHash = LogisticsPrefabNames.CollectorCrate.GetStableHashCode();
    private static readonly int RailRelaySpireHash = RailPrefabNames.RailRelaySpire.GetStableHashCode();
    private static readonly int VehicleStationHash = PrefabNames.VehicleStation.GetStableHashCode();
    internal const float RelaySpireMinJoinRange = 64f;

    public static void Init()
    {
      RegisterHashes();
      ZdoWatchController.OnDeserialize += zdo => RegisterPowerData(zdo);
      ZdoWatchController.OnLoad += zdo => RegisterPowerData(zdo);

      ZdoWatchController.OnReset += zdo => RemovePowerData(zdo);
      LoggerProvider.LogInfo("[PowerZDONetworkManager] Init complete.");
    }

    private static void RegisterHashes()
    {
      // power pylons/extenders/utility
      RegisterHash(PrefabNameHashes.Mechanism_Power_Pylon, PrefabNames.Mechanism_Power_Pylon);
      RegisterHash(RailRelaySpireHash, RailPrefabNames.RailRelaySpire);
      RegisterHash(VehicleStationHash, PrefabNames.VehicleStation);

      // power sources
      RegisterHash(PrefabNameHashes.Mechanism_Power_Source_Coal, PrefabNames.Mechanism_Power_Source_Coal);
      RegisterHash(PrefabNameHashes.Mechanism_Power_Source_Eitr, PrefabNames.Mechanism_Power_Source_Eitr);

      // power-conduits/activators
      RegisterHash(PrefabNameHashes.Mechanism_Power_Conduit_Charge_Plate, PrefabNames.Mechanism_Power_Conduit_Charge_Plate);
      RegisterHash(PrefabNameHashes.Mechanism_Power_Conduit_Drain_Plate, PrefabNames.Mechanism_Power_Conduit_Drain_Plate);

      // power-consumer mechanisms
      RegisterHash(PrefabNameHashes.Mechanism_Power_Consumer_Swivel, PrefabNames.SwivelPrefabName);
      RegisterHash(PrefabNameHashes.Mechanism_Power_Consumer_LandVehicle, PrefabNames.LandVehicle);

#if DEBUG
      // todo add for water vehicles
      // _powerHashes.Add(PrefabNameHashes.Mechanism_Power_Consumer_WaterVehicle);
#endif

      // power storages
      RegisterHash(PrefabNameHashes.Mechanism_Power_Storage_Eitr, PrefabNames.Mechanism_Power_Storage_Eitr);

      // logistics storage crates (discrete Eitr consumers on transfer)
      RegisterHash(LogisticsSupplyHash, LogisticsPrefabNames.SupplyCrate);
      RegisterHash(LogisticsDemandHash, LogisticsPrefabNames.DemandCrate);
      RegisterHash(LogisticsBufferHash, LogisticsPrefabNames.BufferCrate);
      RegisterHash(LogisticsCollectorHash, LogisticsPrefabNames.CollectorCrate);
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

      switch (zdo.GetPrefab())
      {
        case var p when p == PrefabNameHashes.Mechanism_Power_Conduit_Charge_Plate:
        case var p2 when p2 == PrefabNameHashes.Mechanism_Power_Conduit_Drain_Plate:
          return new PowerConduitData(zdo);
        case var p when p == PrefabNameHashes.Mechanism_Power_Storage_Eitr:
          return new PowerStorageData(zdo);
        case var p when p == PrefabNameHashes.Mechanism_Power_Consumer_Swivel:
          return new PowerConsumerData(zdo);
        case var p when p == LogisticsSupplyHash:
        case var p2 when p2 == LogisticsDemandHash:
        case var p3 when p3 == LogisticsBufferHash:
        case var p4 when p4 == LogisticsCollectorHash:
          return new PowerConsumerData(zdo)
          {
            IsDemanding = false
          };
        case var p when p == PrefabNameHashes.Mechanism_Power_Source_Eitr:
        case var p2 when p2 == PrefabNameHashes.Mechanism_Power_Source_Coal:
          return new PowerSourceData(zdo);
        case var p when p == PrefabNameHashes.Mechanism_Power_Pylon:
        case var p2 when p2 == RailRelaySpireHash:
        case var p3 when p3 == VehicleStationHash:
          return new PowerPylonData(zdo);
        default:
          return null;
      }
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
      return zdo.GetInt(VehicleZdoVars.MBParentId, 0);
    }

    // --- Cluster/network rebuilds and logging ---

    public static float GetNodeJoinRange(ZDO? zdo)
    {
      if (zdo == null) return MaxJoinDistance;
      var prefab = zdo.GetPrefab();
      if (prefab == RailRelaySpireHash || prefab == VehicleStationHash)
      {
        return Mathf.Max(PowerSystemComputeData.PowerRangePylonDefault, RelaySpireMinJoinRange);
      }

      if (prefab == PrefabNameHashes.Mechanism_Power_Pylon)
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
      return PowerSystemComputeData.NormalizeChannel(zdo.GetString(VehicleZdoVars.PowerSystem_Channel, string.Empty));
    }

    public static PowerSharingMode GetNodeSharingMode(ZDO? zdo)
    {
      if (zdo == null) return PowerSharingMode.VehicleInternalOnly;
      var raw = zdo.GetInt(VehicleZdoVars.PowerSystem_SharingMode, (int)PowerSharingMode.VehicleInternalOnly);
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
        zdo => zdo.GetPosition(),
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
            SetZdoString(zdo, VehicleZdoVars.PowerSystem_NetworkId, networkId);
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
          var maxDist = cluster.Max(z => Vector3.Distance(z.GetPosition(), cluster[0].GetPosition()));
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
      return prefabHash == LogisticsSupplyHash ||
             prefabHash == LogisticsDemandHash ||
             prefabHash == LogisticsBufferHash ||
             prefabHash == LogisticsCollectorHash;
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

        if (prefab == PrefabNameHashes.Mechanism_Power_Source_Coal ||
            prefab == PrefabNameHashes.Mechanism_Power_Source_Eitr)
        {
          if (PowerSystemRegistry.TryGetData<PowerSourceData>(zdo, out var source))
            simData.Sources.Add(source);
        }
        else if (prefab == PrefabNameHashes.Mechanism_Power_Storage_Eitr)
        {
          if (PowerSystemRegistry.TryGetData<PowerStorageData>(zdo, out var storage))
            simData.Storages.Add(storage);
        }
        else if (prefab == PrefabNameHashes.Mechanism_Power_Consumer_Swivel ||
                 prefab == PrefabNameHashes.Mechanism_Power_Consumer_LandVehicle)
        {
          if (PowerSystemRegistry.TryGetData<PowerConsumerData>(zdo, out var consumer))
            simData.Consumers.Add(consumer);
        }
        else if (prefab == PrefabNameHashes.Mechanism_Power_Conduit_Charge_Plate ||
                 prefab == PrefabNameHashes.Mechanism_Power_Conduit_Drain_Plate)
        {
          if (PowerSystemRegistry.TryGetData<PowerConduitData>(zdo, out var conduit))
          {
            simData.Conduits.Add(conduit);
          }
        }
        else if (prefab == PrefabNameHashes.Mechanism_Power_Pylon ||
                 prefab == RailRelaySpireHash ||
                 prefab == VehicleStationHash)
        {
          if (PowerSystemRegistry.TryGetData<PowerPylonData>(zdo, out var pylon))
          {
            simData.Pylons.Add(pylon);
          }
        }
      }

      _cachedSimulateData[networkId] = simData;
    }
  }
}