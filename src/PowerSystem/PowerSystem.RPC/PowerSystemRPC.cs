// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using PowerSystem;
using System;
using System.Collections;
using System.Collections.Generic;
using PowerSystem.Integrations;
using PowerSystem.Components;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.SharedScripts;
using PowerSystem.Enums;
using UnityEngine;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.RPC
{
  public static class PowerSystemRPC
  {
    // conduits
    private static PowerRpcEntity Conduit_PlayerExitedConduit_RPC;
    private static PowerRpcEntity Conduit_OfferAllEitr_RPC;

    // object config update
    private static PowerRpcEntity NotifyZDOsChanged_RPC;

    // consumers
    private static PowerRpcEntity UpdatePowerConsumer_RPC;

    // fuel
    private static PowerRpcEntity AddFuelToSource_RPC;
    private static PowerRpcEntity CommitFuelUsed_RPC;

    // node settings & transfer visuals
    private static PowerRpcEntity UpdatePowerNodeSettings_RPC;
    private static PowerRpcEntity BroadcastPowerTransferVisuals_RPC;
    private static PowerRpcEntity BroadcastDirectTransferBeam_RPC;

    public static void RegisterAll()
    {
      Conduit_PlayerExitedConduit_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_Conduit_PlayerExitedConduit), RPC_Conduit_PlayerExitedConduit);
      Conduit_OfferAllEitr_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_Conduit_OfferAllEitr), RPC_Conduit_OfferAllEitr);

      // object config update
      NotifyZDOsChanged_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_Client_NotifyZDOsChanged), RPC_Client_NotifyZDOsChanged);

      // consumers
      UpdatePowerConsumer_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_UpdatePowerConsumer), RPC_UpdatePowerConsumer);

      // fuel
      AddFuelToSource_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerSystem_AddFuel), RPC_PowerSystem_AddFuel);
      CommitFuelUsed_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerSystem_CommitFuel), RPC_PowerSystem_CommitFuel);

      // node settings & transfer visuals
      UpdatePowerNodeSettings_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerSystem_UpdateNodeSettings), RPC_PowerSystem_UpdateNodeSettings);
      BroadcastPowerTransferVisuals_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerSystem_BroadcastTransferVisuals), RPC_PowerSystem_BroadcastTransferVisuals);
      BroadcastDirectTransferBeam_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerSystem_BroadcastDirectTransferBeam), RPC_PowerSystem_BroadcastDirectTransferBeam);
    }

    public static void Request_UpdatePowerNodeSettings(
      ZDOID zdoid,
      PowerSharingMode sharingMode,
      string channel,
      bool ignoreVehicles = false)
    {
      var normalized = PowerSystemComputeData.NormalizeChannel(channel);
      if (ZNet.instance == null || ZNet.instance.IsServer())
      {
        ApplyPowerNodeSettingsOnServer(zdoid, sharingMode, normalized, ignoreVehicles);
        return;
      }

      // Optimistic local update for immediate UI refresh
      var localZdo = ZDOMan.instance?.GetZDO(zdoid);
      if (localZdo != null && localZdo.IsValid())
      {
        localZdo.Set(PowerZdoVars.PowerSystem_SharingMode, (int)sharingMode);
        localZdo.Set(PowerZdoVars.PowerSystem_Channel, normalized);
        localZdo.Set(PowerZdoVars.PowerSystem_IgnoreVehicles, ignoreVehicles);
        if (PowerSystemRegistry.TryGetData<PowerSystemComputeData>(localZdo, out var data) && data != null)
        {
          data.SharingMode = sharingMode;
          data.Channel = normalized;
          data.IgnoreVehicles = ignoreVehicles;
        }
      }

      var pkg = new ZPackage();
      pkg.Write(zdoid);
      pkg.Write((int)sharingMode);
      pkg.Write(normalized);
      pkg.Write(ignoreVehicles);
      UpdatePowerNodeSettings_RPC.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
    }

    private static IEnumerator RPC_PowerSystem_UpdateNodeSettings(long sender, ZPackage pkg)
    {
      if (!ZNet.instance || !ZNet.instance.IsServer()) yield break;
      var zdoid = pkg.ReadZDOID();
      var rawMode = pkg.ReadInt();
      var channel = pkg.ReadString();
      var ignoreVehicles = pkg.GetPos() < pkg.Size() && pkg.ReadBool();
      var mode = Enum.IsDefined(typeof(PowerSharingMode), rawMode)
        ? (PowerSharingMode)rawMode
        : PowerSharingMode.VehicleInternalOnly;
      ApplyPowerNodeSettingsOnServer(zdoid, mode, PowerSystemComputeData.NormalizeChannel(channel), ignoreVehicles);
    }

    private static void ApplyPowerNodeSettingsOnServer(
      ZDOID zdoid,
      PowerSharingMode sharingMode,
      string normalizedChannel,
      bool ignoreVehicles)
    {
      var zdo = ZDOMan.instance?.GetZDO(zdoid);
      if (zdo == null || !zdo.IsValid()) return;
      if (!zdo.IsOwner())
      {
        zdo.SetOwner(ZDOMan.GetSessionID());
      }

      zdo.Set(PowerZdoVars.PowerSystem_SharingMode, (int)sharingMode);
      zdo.Set(PowerZdoVars.PowerSystem_Channel, normalizedChannel);
      zdo.Set(PowerZdoVars.PowerSystem_IgnoreVehicles, ignoreVehicles);

      if (PowerSystemRegistry.TryGetData<PowerSystemComputeData>(zdo, out var data) && data != null)
      {
        data.SharingMode = sharingMode;
        data.Channel = normalizedChannel;
        data.IgnoreVehicles = ignoreVehicles;
      }

      PowerNetworkRebuildScheduler.Trigger();
    }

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

    public static void Broadcast_DirectTransferBeam(
      Vector3 fromPosition,
      Vector3 toPosition,
      bool isChargingVehicle,
      Vector3 startDirection,
      Vector3 endDirection,
      float range = 60f)
    {
      if ((toPosition - fromPosition).sqrMagnitude <= 0.0001f) return;

      if (!ZNet.instance)
      {
        PowerTransferVisualPool.EnsureInstance().EnqueueDirectTransferBeam(
          fromPosition, toPosition, isChargingVehicle, startDirection, endDirection);
        return;
      }

      if (!ZNet.instance.IsDedicated())
      {
        PowerTransferVisualPool.EnsureInstance().EnqueueDirectTransferBeam(
          fromPosition, toPosition, isChargingVehicle, startDirection, endDirection);
      }

      var peers = ZNet.instance.m_peers;
      if (peers == null || peers.Count == 0) return;

      var pkg = new ZPackage();
      pkg.Write(fromPosition);
      pkg.Write(toPosition);
      pkg.Write(isChargingVehicle);
      pkg.Write(startDirection);
      pkg.Write(endDirection);

      var rangeSqr = range * range;
      foreach (var peer in peers)
      {
        if (peer == null || !peer.IsReady()) continue;
        var refPos = peer.m_refPos;
        if ((fromPosition - refPos).sqrMagnitude <= rangeSqr ||
            (toPosition - refPos).sqrMagnitude <= rangeSqr)
        {
          BroadcastDirectTransferBeam_RPC.Send(peer.m_uid, pkg);
        }
      }
    }

    private static IEnumerator RPC_PowerSystem_BroadcastDirectTransferBeam(long sender, ZPackage pkg)
    {
      if (!ZNet.instance || ZNet.instance.IsDedicated()) yield break;
      var fromPos = pkg.ReadVector3();
      var toPos = pkg.ReadVector3();
      var isCharging = pkg.ReadBool();
      var startDir = pkg.ReadVector3();
      var endDir = pkg.ReadVector3();
      PowerTransferVisualPool.EnsureInstance().EnqueueDirectTransferBeam(
        fromPos, toPos, isCharging, startDir, endDir);
    }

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

    public static void Request_AddFuelToSource(ZDOID zdoid, int amount, string commitId)
    {
      if (!ZNet.instance) return;
      var pkg = new ZPackage();
      pkg.Write(zdoid);
      pkg.Write(amount);
      pkg.Write(commitId);

      AddFuelToSource_RPC.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
    }

    public static void Request_CommitFuelUsed(long sender, string commitId)
    {
      if (!ZNet.instance) return;
      var pkg = new ZPackage();
      pkg.Write(commitId);

      CommitFuelUsed_RPC.Send(sender, pkg);
    }


  #region RPCS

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

    private static IEnumerator RPC_PowerSystem_CommitFuel(long sender, ZPackage pkg)
    {
      pkg.SetPos(0);
      var commitId = pkg.ReadString();
      PowerHoverComponent.PendingFuelPromisesResolutions.Remove(commitId);
      yield return null;
    }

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

    public static void Request_UpdatePowerConsumer(ZDOID consumerId, PowerConsumerData data)
    {
      var pkg = new ZPackage();
      pkg.Write(consumerId);
      pkg.Write(data.IsDemanding);
      pkg.Write((int)data.PowerIntensityLevel);
      UpdatePowerConsumer_RPC.Send(pkg);
    }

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