using System;
using System.Collections.Generic;
using PowerSystem.RPC;
using UnityEngine;
using Zolantris.ModUtils;

namespace PowerSystem;

public static class PowerRpcManager
{
  public static readonly Dictionary<string, PowerRpcEntity> rpcEntities = new();
  public static readonly HashSet<string> registeredRpcNames = new();
  public static readonly Dictionary<int, string> RPCHashIdsToHashNames = new();
  public static bool HasRegistered;
  private static ZRoutedRpc? _lastRoutedRpcInstance;

  private static readonly List<Action> _moduleRegistrars = new();
  private static readonly HashSet<Action> _executedRegistrars = new();

  public static void RegisterModuleRegistrar(Action registrar)
  {
    if (registrar == null) return;
    if (!_moduleRegistrars.Contains(registrar))
    {
      _moduleRegistrars.Add(registrar);
    }
  }

  public static void RunModuleRegistrars()
  {
    for (var i = 0; i < _moduleRegistrars.Count; i++)
    {
      var registrar = _moduleRegistrars[i];
      if (_executedRegistrars.Add(registrar))
      {
        registrar.Invoke();
      }
    }
  }

  public static PowerRpcEntity RegisterRPC(string rpcName, PowerRpcCoroutine action)
  {
    var fullName = PowerRpcEntity.GetRPCName(rpcName);
    if (!rpcEntities.TryGetValue(fullName, out var existing))
    {
      var entity = new PowerRpcEntity(rpcName, action);
      rpcEntities.Add(entity.Name, entity);
      RPCHashIdsToHashNames[entity.Name.GetStableHashCode()] = rpcName;
      return entity;
    }
    return existing;
  }

  public static void RegisterAllRPCs()
  {
    RunModuleRegistrars();

    var currentInstance = ZRoutedRpc.instance;
    if (currentInstance == null)
    {
      HasRegistered = false;
      LoggerProvider.LogDebug("PowerRpcManager.RegisterAllRPCs deferred because ZRoutedRpc.instance is null.");
      return;
    }

    if (_lastRoutedRpcInstance != null && _lastRoutedRpcInstance != currentInstance)
    {
      registeredRpcNames.Clear();
      HasRegistered = false;
      LoggerProvider.LogWarning("ZRoutedRpc.instance changed! Cleared previously registered PowerSystem RPCs.");
    }
    _lastRoutedRpcInstance = currentInstance;

    foreach (var rpcEntity in rpcEntities.Values)
    {
      if (registeredRpcNames.Contains(rpcEntity.Name)) continue;
      ZRoutedRpc.instance.Register<ZPackage>(rpcEntity.Name, (sender, pkg) =>
      {
        if (ZNet.instance == null) return;
        pkg.SetPos(0);
        ZNet.instance.StartCoroutine(rpcEntity.Action(sender, pkg));
      });
      registeredRpcNames.Add(rpcEntity.Name);
    }

    HasRegistered = true;
  }

  public static void ResetForTests()
  {
    rpcEntities.Clear();
    registeredRpcNames.Clear();
    RPCHashIdsToHashNames.Clear();
    _moduleRegistrars.Clear();
    _executedRegistrars.Clear();
    _lastRoutedRpcInstance = null;
    HasRegistered = false;
    PowerRpcEntity.ExecutingAssemblyName = string.Empty;
  }

  private static float DistanceXZ(Vector3 a, Vector3 b)
  {
    var dx = a.x - b.x;
    var dz = a.z - b.z;
    return Mathf.Sqrt(dx * dx + dz * dz);
  }

  public static bool HasNearbyPlayersOrPeers(List<ZDO> nodes, float maxDistance = 50f)
  {
    if (Player.m_localPlayer != null)
    {
      foreach (var node in nodes)
      {
        if (node != null && DistanceXZ(node.GetPosition(), Player.m_localPlayer.transform.position) < maxDistance)
          return true;
      }
    }

    if (ZNet.instance == null) return false;

    var peers = ZNet.instance.GetPeers();
    if (peers.Count == 0) return false;
    foreach (var node in nodes)
    {
      if (node == null) continue;
      foreach (var peer in peers)
      {
        if (DistanceXZ(node.GetPosition(), peer.m_refPos) < maxDistance)
          return true;
      }
    }

    return false;
  }

  public static bool TryGetNearbyPeers(ZDO? zdo, float maxDistance, out List<ZNetPeer> matchingPeers)
  {
    matchingPeers = new List<ZNetPeer>();
    if (zdo == null) return false;

    var zdoPosition = zdo.GetPosition();

    if (Player.m_localPlayer != null &&
        ZRoutedRpc.instance != null &&
        DistanceXZ(zdoPosition, Player.m_localPlayer.transform.position) < maxDistance)
    {
      var playerPeer = ZRoutedRpc.instance.GetPeer(Player.m_localPlayer.GetOwner());
      matchingPeers.Add(playerPeer);
    }

    if (ZNet.instance != null)
    {
      var peers = ZNet.instance.GetPeers();
      foreach (var peer in peers)
      {
        if (DistanceXZ(zdoPosition, peer.m_refPos) < maxDistance)
          matchingPeers.Add(peer);
      }
    }

    return matchingPeers.Count > 0;
  }

  public static void RunIfNearby(ZDO zdo, float threshold, Action<long> action)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      LoggerProvider.LogError("PowerRpcManager.RunIfNearby is not supported on non-server clients.");
      return;
    }

    if (Player.m_localPlayer != null && DistanceXZ(zdo.GetPosition(), ZNet.instance.m_referencePosition) < threshold)
    {
      action(Player.m_localPlayer.GetOwner());
    }

    if (!TryGetNearbyPeers(zdo, threshold, out var matchingPeers)) return;
    for (var i = 0; i < matchingPeers.Count; i++)
    {
      var peer = matchingPeers[i];
      if (peer == null) continue;
      action(peer.m_uid);
    }
  }
}
