using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Zolantris.ModUtils;

namespace PowerSystem.RPC;

public delegate IEnumerator PowerRpcCoroutine(long sender, ZPackage pkg);

public class PowerRpcEntity(string name, PowerRpcCoroutine action)
{
  internal string Name => GetRPCName(name);
  internal PowerRpcCoroutine Action => action;

  public static string ExecutingAssemblyName = string.Empty;

  public static string GetRPCName(string rpcName)
  {
    if (string.IsNullOrEmpty(ExecutingAssemblyName))
    {
      ExecutingAssemblyName = Assembly.GetExecutingAssembly().GetName().Name ?? "PowerSystem";
    }
    return $"{ExecutingAssemblyName}_{rpcName}";
  }

  public void Send(ZPackage pkg, bool canRunOnClient = true)
  {
    Send(0L, pkg, canRunOnClient);
  }

  public void SendNearby(ZPackage pkg, ZDO zdo, float distance, bool canRunOnClient = true)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer())
    {
      LoggerProvider.LogWarning("PowerRpcEntity.SendNearby is not supported on non-server clients.");
      return;
    }

    var sentPeerIds = new HashSet<long>();
    PowerRpcManager.RunIfNearby(zdo, distance, peerId =>
    {
      sentPeerIds.Add(peerId);
      Send(peerId, pkg, canRunOnClient);
    });

    if (canRunOnClient && Player.m_localPlayer != null)
    {
      var owner = Player.m_localPlayer.GetOwner();
      if (!sentPeerIds.Contains(owner))
      {
        ZNet.instance.StartCoroutine(Action(owner, new ZPackage(pkg.GetArray())));
      }
    }
  }

  public void Send(long peerId, ZPackage pkg, bool canRunOnClient = true)
  {
    if (ZRoutedRpc.instance == null || ZNet.instance == null)
    {
      LoggerProvider.LogWarning($"[PowerRPC] Unable to send {Name}: ZNet or ZRoutedRpc is unavailable.");
      return;
    }

    pkg.SetPos(0);

    var serverPeerId = ZRoutedRpc.instance.GetServerPeerID();
    var isLocalServer = ZRoutedRpc.instance.m_server && ZRoutedRpc.instance.m_id == serverPeerId;
    var isServerPeerRequest = peerId == serverPeerId;
    var isSelfCall = peerId != 0L && isServerPeerRequest && isLocalServer;
    var isEveryone = peerId == 0L;

    if (canRunOnClient && (isSelfCall || isEveryone))
    {
      ZNet.instance.StartCoroutine(Action(peerId, new ZPackage(pkg.GetArray())));
    }

    if (!isSelfCall)
    {
      ZRoutedRpc.instance.InvokeRoutedRPC(peerId, Name, pkg);
    }
  }
}
