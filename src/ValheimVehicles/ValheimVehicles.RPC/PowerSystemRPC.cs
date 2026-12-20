// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.SharedScripts.PowerSystem.Enums;
using UnityEngine;
using Zolantris.Shared;

namespace ValheimVehicles.RPC
{
  public static class PowerSystemRPC
  {
    // conduits
    private static RPCEntity Conduit_PlayerExitedConduit_RPC;
    private static RPCEntity Conduit_OfferAllEitr_RPC;

    // object config update
    private static RPCEntity NotifyZDOsChanged_RPC;

    // consumers
    private static RPCEntity UpdatePowerConsumer_RPC;

    // fuel
    private static RPCEntity AddFuelToSource_RPC;
    private static RPCEntity CommitFuelUsed_RPC;

    // node settings & transfer visuals
    private static RPCEntity UpdatePowerNodeSettings_RPC;
    private static RPCEntity BroadcastPowerTransferVisuals_RPC;

    [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC registration glue.")]
    public static void RegisterAll()
    {
      Conduit_PlayerExitedConduit_RPC = RPCManager.RegisterRPC(nameof(RPC_Conduit_PlayerExitedConduit), RPC_Conduit_PlayerExitedConduit);
      Conduit_OfferAllEitr_RPC = RPCManager.RegisterRPC(nameof(RPC_Conduit_OfferAllEitr), RPC_Conduit_OfferAllEitr);

      // object config update
      NotifyZDOsChanged_RPC = RPCManager.RegisterRPC(nameof(RPC_Client_NotifyZDOsChanged), RPC_Client_NotifyZDOsChanged);

      // consumers
      UpdatePowerConsumer_RPC = RPCManager.RegisterRPC(nameof(RPC_UpdatePowerConsumer), RPC_UpdatePowerConsumer);

      // fuel
      AddFuelToSource_RPC = RPCManager.RegisterRPC(nameof(RPC_PowerSystem_AddFuel), RPC_PowerSystem_AddFuel);
      CommitFuelUsed_RPC = RPCManager.RegisterRPC(nameof(RPC_PowerSystem_CommitFuel), RPC_PowerSystem_CommitFuel);

      // node settings & transfer visuals
      UpdatePowerNodeSettings_RPC = RPCManager.RegisterRPC(nameof(RPC_PowerSystem_UpdateNodeSettings), RPC_PowerSystem_UpdateNodeSettings);
      BroadcastPowerTransferVisuals_RPC = RPCManager.RegisterRPC(nameof(RPC_PowerSystem_BroadcastTransferVisuals), RPC_PowerSystem_BroadcastTransferVisuals);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
    public static void Request_UpdatePowerNodeSettings(ZDOID zdoid, PowerSharingMode sharingMode, string channel)
    {
      var normalized = PowerSystemComputeData.NormalizeChannel(channel);
      if (ZNet.instance == null || ZNet.instance.IsServer())
      {
        ApplyPowerNodeSettingsOnServer(zdoid, sharingMode, normalized);
        return;
      }

      // Optimistic local update for immediate UI refresh
      var localZdo = ZDOMan.instance?.GetZDO(zdoid);
      if (localZdo != null && localZdo.IsValid())
      {
        localZdo.Set(VehicleZdoVars.PowerSystem_SharingMode, (int)sharingMode);
        localZdo.Set(VehicleZdoVars.PowerSystem_Channel, normalized);
        if (PowerSystemRegistry.TryGetData<PowerSystemComputeData>(localZdo, out var data) && data != null)
        {
          data.SharingMode = sharingMode;
          data.Channel = normalized;
        }
      }

      var pkg = new ZPackage();
      pkg.Write(zdoid);
      pkg.Write((int)sharingMode);
      pkg.Write(normalized);
      UpdatePowerNodeSettings_RPC.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
    private static IEnumerator RPC_PowerSystem_UpdateNodeSettings(long sender, ZPackage pkg)
    {
      if (!ZNet.instance || !ZNet.instance.IsServer()) yield break;
      var zdoid = pkg.ReadZDOID();
      var rawMode = pkg.ReadInt();
      var channel = pkg.ReadString();
      var mode = Enum.IsDefined(typeof(PowerSharingMode), rawMode)
        ? (PowerSharingMode)rawMode
        : PowerSharingMode.VehicleInternalOnly;
      ApplyPowerNodeSettingsOnServer(zdoid, mode, PowerSystemComputeData.NormalizeChannel(channel));
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDO server mutation wrapper.")]
    private static void ApplyPowerNodeSettingsOnServer(ZDOID zdoid, PowerSharingMode sharingMode, string normalizedChannel)
    {
      var zdo = ZDOMan.instance?.GetZDO(zdoid);
      if (zdo == null || !zdo.IsValid()) return;
      if (!zdo.IsOwner())
      {
        zdo.SetOwner(ZDOMan.GetSessionID());
      }

      zdo.Set(VehicleZdoVars.PowerSystem_SharingMode, (int)sharingMode);
      zdo.Set(VehicleZdoVars.PowerSystem_Channel, normalizedChannel);

      if (PowerSystemRegistry.TryGetData<PowerSystemComputeData>(zdo, out var data) && data != null)
      {
        data.SharingMode = sharingMode;
        data.Channel = normalizedChannel;
      }

      PowerNetworkRebuildScheduler.Trigger();
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
    public static void Broadcast_PowerTransferVisuals(IReadOnlyList<PowerTransferVisualEvent> events, float range = 60f)
    {
      if (events == null || events.Count == 0 || !ZNet.instance) return;

      if (!ZNet.instance.IsDedicated())
      {
        PowerTransferVisualPool.EnsureInstance().EnqueueTransferEvents(events);
      }

      var peers = ZNet.instance.m_peers;
      if (peers == null || peers.Count == 0) return;

      var pkg = new ZPackage();
      pkg.Write(events.Count);
      for (var i = 0; i < events.Count; i++)
      {
        var evt = events[i];
        pkg.Write(evt.FromPosition);
        pkg.Write(evt.ToPosition);
        pkg.Write(evt.IsChargingVehicle);
        pkg.Write(evt.EnergyTransferred);
      }

      var rangeSqr = range * range;
      var sentPeers = 0;
      foreach (var peer in peers)
      {
        if (peer == null || !peer.IsReady()) continue;
        var refPos = peer.m_refPos;
        var isNear = false;
        for (var i = 0; i < events.Count; i++)
        {
          if ((events[i].FromPosition - refPos).sqrMagnitude <= rangeSqr ||
              (events[i].ToPosition - refPos).sqrMagnitude <= rangeSqr)
          {
            isNear = true;
            break;
          }
        }

        if (isNear)
        {
          BroadcastPowerTransferVisuals_RPC.Send(peer.m_uid, pkg);
          sentPeers++;
        }
      }

      LoggerProvider.LogDebugDebounced(
        $"[PowerTransferVisuals] Server broadcast {events.Count} event(s) to {sentPeers}/{peers.Count} peer(s) (range={range:F0}m).");
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
    private static IEnumerator RPC_PowerSystem_BroadcastTransferVisuals(long sender, ZPackage pkg)
    {
      if (!ZNet.instance || ZNet.instance.IsDedicated()) yield break;
      var count = pkg.ReadInt();
      if (count <= 0) yield break;

      var events = new List<PowerTransferVisualEvent>(count);
      for (var i = 0; i < count; i++)
      {
        var fromPos = pkg.ReadVector3();
        var toPos = pkg.ReadVector3();
        var isCharging = pkg.ReadBool();
        var energy = pkg.ReadSingle();
        events.Add(new PowerTransferVisualEvent(fromPos, toPos, isCharging, energy));
      }

      LoggerProvider.LogDebugDebounced(
        $"[PowerTransferVisuals] Client received {events.Count} transfer visual event(s) from sender={sender}.");
      PowerTransferVisualPool.EnsureInstance().EnqueueTransferEvents(events);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
    public static void Request_PowerZDOsChangedToNearbyPlayers(string networkId, List<ZDOID> zdos, PowerSimulationData simData, float range = 40f)
    {
      if (!ZNet.instance) return;
      var pkg = new ZPackage();
      pkg.Write(networkId);
      pkg.Write(zdos.Count);
      foreach (var zdoid in zdos)
        pkg.Write(zdoid);

      var allPeers = ZNet.instance.m_peers;
      var notified = new HashSet<long>(); // Player ID to avoid double-RPC

      // Precompute squared range
      var rangeSqr = range * range;

      foreach (var peer in allPeers)
      {
        if (peer == null || !peer.IsReady()) continue;

        // var playerId = player.GetPlayerID();
        // var playerPos = player.transform.position;
        var refPos = peer.m_refPos;

        // Check if near any power node
        var isNearAny = false;

        foreach (var source in simData.Sources)
        {
          if ((source.zdo.GetPosition() - refPos).sqrMagnitude <= rangeSqr)
          {
            isNearAny = true;
            break;
          }
        }

        if (!isNearAny)
        {
          foreach (var storage in simData.Storages)
          {
            if ((storage.zdo.GetPosition() - refPos).sqrMagnitude <= rangeSqr)
            {
              isNearAny = true;
              break;
            }
          }
        }

        if (!isNearAny)
        {
          foreach (var conduit in simData.Conduits)
          {
            if ((conduit.zdo.GetPosition() - refPos).sqrMagnitude <= rangeSqr)
            {
              isNearAny = true;
              break;
            }
          }
        }

        if (!isNearAny)
        {
          foreach (var pylon in simData.Pylons)
          {
            if ((pylon.zdo.GetPosition() - refPos).sqrMagnitude <= rangeSqr)
            {
              isNearAny = true;
              break;
            }
          }
        }

        if (isNearAny && notified.Add(peer.m_uid))
        {
          NotifyZDOsChanged_RPC.Send(peer.m_uid, pkg);
        }
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
    public static void Request_AddFuelToSource(ZDOID zdoid, int amount, string commitId)
    {
      if (!ZNet.instance) return;
      var pkg = new ZPackage();
      pkg.Write(zdoid);
      pkg.Write(amount);
      pkg.Write(commitId);

      AddFuelToSource_RPC.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
    public static void Request_CommitFuelUsed(long sender, string commitId)
    {
      if (!ZNet.instance) return;
      var pkg = new ZPackage();
      pkg.Write(commitId);

      CommitFuelUsed_RPC.Send(sender, pkg);
    }


  #region RPCS

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper; peer ownership validation is covered by PowerConduitData.TryRemovePlayerFromPeer.")]
    private static IEnumerator RPC_Conduit_PlayerExitedConduit(long sender, ZPackage pkg)
    {
      pkg.SetPos(0);
      var conduitId = pkg.ReadZDOID();
      var playerId = pkg.ReadLong();

      var zdo = ZDOMan.instance.GetZDO(conduitId);
      if (zdo == null)
      {
        LoggerProvider.LogWarning($"[RPC_PlayerEnteredConduit] ZDO not found for {conduitId}");
        yield break;
      }

      if (!PowerSystemRegistry.TryGetData<PowerConduitData>(zdo, out var data))
      {
        LoggerProvider.LogWarning($"[PowerSystemRPC] No PowerConduitData found for {conduitId}");
        yield break;
      }

      data.TryRemovePlayerFromPeer(sender, playerId);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDO consumer update wrapper.")]
    public static void Server_UpdatePowerConsumer(ZDO zdo, bool isDemanding)
    {
      if (!PowerSystemRegistry.TryGetData<PowerConsumerData>(zdo, out var powerData)) return;
      powerData.SetDemandState(isDemanding);
      powerData.SetActive(true);
      powerData.SetPowerIntensity(PowerIntensityLevel.Low);
      powerData.Save();
    }

    /// <summary>
    /// A request called when players are within a conduit it is polled.
    /// </summary>
    /// <param name="conduitZdo"></param>
    /// <param name="players"></param>
    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper; peer report validation is covered by PowerConduitData.TryApplyPeerReport.")]
    public static void Request_OfferAllPlayerEitr(ZDO conduitZdo, List<Player> players)
    {
      if (conduitZdo == null || players == null || players.Count == 0) return;

      var validCount = 0;
      for (var i = 0; i < players.Count; i++)
      {
        if (players[i] != null) validCount++;
      }
      if (validCount == 0) return;

      var pkg = new ZPackage();
      pkg.Write(conduitZdo.m_uid);
      pkg.Write(validCount);

      for (var i = 0; i < players.Count; i++)
      {
        var player = players[i];
        if (player == null) continue;
        pkg.Write(player.GetOwner());
        pkg.Write(player.GetEitr());
        pkg.Write(player.GetMaxEitr());
      }

      Conduit_OfferAllEitr_RPC.Send(pkg);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper; peer ownership validation is covered by PowerConduitData.TryApplyPeerReport.")]
    public static IEnumerator RPC_Conduit_OfferAllEitr(long sender, ZPackage pkg)
    {
      pkg.SetPos(0);
      var conduitZDOID = pkg.ReadZDOID();

      var zdo = ZDOMan.instance.GetZDO(conduitZDOID);
      if (zdo == null)
      {
        LoggerProvider.LogWarning($"[RPC_ConduitOfferEitr] ZDO not found for {conduitZDOID}");
        yield break;
      }
      if (!PowerSystemRegistry.TryGetData<PowerConduitData>(zdo, out var conduitData)) yield break;

      var playerCount = pkg.ReadInt();
      conduitData.ClearData();
      for (var i = 0; i < playerCount; i++)
      {
        var playerPeerId = pkg.ReadLong();
        var eitrAmount = pkg.ReadSingle();
        var eitrMaxAmount = pkg.ReadSingle();
        conduitData.TryApplyPeerReport(sender, playerPeerId, eitrAmount, eitrMaxAmount);
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
    public static IEnumerator RPC_UpdatePowerConsumer(long sender, ZPackage pkg)
    {
      pkg.SetPos(0);

      var id = pkg.ReadZDOID();
      var isDemanding = pkg.ReadBool();
      var powerMode = PowerConsumerData.GetPowerIntensityFromPrefab(pkg.ReadInt());

      var zdo = ZDOMan.instance.GetZDO(id);
      if (zdo == null)
      {
        LoggerProvider.LogWarning($"[RPC_UpdatePowerConsumer] ZDO not found for {id}");
        yield break;
      }

      if (!PowerSystemRegistry.TryGetData<PowerConsumerData>(zdo, out var data))
      {
        LoggerProvider.LogWarning($"[PowerSystemRPC] No PowerConduitData found for {id}");
        yield break;
      }

      data.SetDemandState(isDemanding);
      // needed
      data.SetPowerIntensity(powerMode);

      if (zdo.IsOwner() || ZNet.instance.IsServer())
      {
        if (!zdo.IsOwner())
        {
          zdo.SetOwner(ZDOMan.GetSessionID());
        }
        data.Save();
      }
      else
      {
#if DEBUG
        LoggerProvider.LogWarning("Sent a update to power consumer but not owner or server.");
#endif
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
    private static IEnumerator RPC_PowerSystem_AddFuel(long sender, ZPackage pkg)
    {
      pkg.SetPos(0);
      var id = pkg.ReadZDOID();
      var amount = pkg.ReadInt();
      var commitId = pkg.ReadString();

      var zdo = ZDOMan.instance.GetZDO(id);
      if (!PowerSystemRegistry.TryGetData<PowerSourceData>(zdo, out var data))
      {
        LoggerProvider.LogWarning("Unable to find zdo requested for adding fuel.");
        yield break;
      }

      // update fuel for the active data model.
      data.AddFuel(amount);

      // notify sender they can remove items and update inventory.
      Request_CommitFuelUsed(sender, commitId);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
    private static IEnumerator RPC_PowerSystem_CommitFuel(long sender, ZPackage pkg)
    {
      pkg.SetPos(0);
      var commitId = pkg.ReadString();
      PowerHoverComponent.PendingFuelPromisesResolutions.Remove(commitId);
      yield return null;
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC callback wrapper.")]
    private static IEnumerator RPC_Client_NotifyZDOsChanged(long sender, ZPackage pkg)
    {
      if (ZNet.instance == null || ZNet.instance.IsDedicated()) yield break;

      pkg.SetPos(0);
      var networkId = pkg.ReadString(); // Ensure this is read first
      var count = pkg.ReadInt();

      if (!PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var networkData, shouldForceUpdateClusterOnZDOChange))
      {
        LoggerProvider.LogDebugDebounced("Failed to build network data, force rebuilding clusters now...");
        PowerSystemClusterManager.RebuildClusters();
      }

      for (var i = 0; i < count; i++)
      {
        var zdoid = pkg.ReadZDOID();
        if (!PowerSystemRegistry.TryGetByZdoid(zdoid, out var data)) continue;
        data.Data.Load();
      }
    }

  #endregion

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
    public static void Request_UpdatePowerConsumer(ZDOID consumerId, PowerConsumerData data)
    {
      var pkg = new ZPackage();
      pkg.Write(consumerId);
      pkg.Write(data.IsDemanding);
      pkg.Write((int)data.PowerIntensityLevel);
      UpdatePowerConsumer_RPC.Send(pkg);
    }

    [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper.")]
    public static void Request_PlayerExitedConduit(ZDOID conduitId, long playerId)
    {
      var pkg = new ZPackage();
      pkg.Write(conduitId);
      pkg.Write(playerId);
      Conduit_PlayerExitedConduit_RPC.Send(pkg);
    }

    public static bool shouldForceUpdateClusterOnZDOChange = false;
  }
}