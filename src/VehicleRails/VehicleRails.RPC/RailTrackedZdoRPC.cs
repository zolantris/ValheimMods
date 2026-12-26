using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils;

namespace ValheimVehicles.RPC;

public static class RailTrackedZdoRPC
{
  private static RPCEntity _syncRpc = null!;
  private static RPCEntity _requestRpc = null!;

  [ExcludeFromCodeCoverage(Justification = "Valheim routed-RPC registration glue; serialization state is covered by RailPowerZdoIndexCore.")]
  public static void RegisterAll()
  {
    _syncRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_SyncTrackedZdos), RPC_Rail_SyncTrackedZdos);
    _requestRpc = RPCManager.RegisterRPC(nameof(RPC_Rail_RequestTrackedZdos), RPC_Rail_RequestTrackedZdos);
    RailTrackedZdoSyncController.EnsureInstance();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper; caller state is covered by RailPowerZdoIndexCore.")]
  public static void Request()
  {
    if (ZNet.instance == null || ZRoutedRpc.instance == null || ZNet.instance.IsServer()) return;
    _requestRpc.Send(ZRoutedRpc.instance.GetServerPeerID(), new ZPackage());
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim routed-RPC transport wrapper; caller state is covered by RailPowerZdoIndexCore.")]
  public static void Broadcast(IReadOnlyList<RailPowerZdoRecord> records, long targetPeer = ZRoutedRpc.Everybody)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer() || records == null) return;
    var pkg = new ZPackage();
    pkg.Write(records.Count);
    for (var i = 0; i < records.Count; i++)
    {
      var record = records[i];
      pkg.Write(record.UserId);
      pkg.Write(record.Id);
      pkg.Write((int)record.Kind);
    }

    _syncRpc.Send(targetPeer, pkg);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim server RPC callback; index behavior is covered by RailPowerZdoIndexCore.")]
  private static IEnumerator RPC_Rail_RequestTrackedZdos(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    RailTrackedZdoSyncController.Instance?.ServerSyncToPeer(sender);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim client RPC callback; index behavior is covered by RailPowerZdoIndexCore.")]
  private static IEnumerator RPC_Rail_SyncTrackedZdos(long sender, ZPackage pkg)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var count = Math.Max(0, pkg.ReadInt());
    if (count > 100000) yield break;

    var records = new List<RailPowerZdoRecord>(count);
    for (var i = 0; i < count; i++)
    {
      var userId = pkg.ReadLong();
      var id = pkg.ReadUInt();
      var rawKind = pkg.ReadInt();
      if (!Enum.IsDefined(typeof(RailPowerZdoKind), rawKind)) continue;
      records.Add(new RailPowerZdoRecord(userId, id, (RailPowerZdoKind)rawKind));
    }

    RailTrackedZdoSyncController.Instance?.ClientApply(records);
  }
}
