using System.Collections;
using System.Reflection;
using HarmonyLib;
using ZdoWatcher.ZdoWatcher.Services;

namespace ZdoWatcher.Patches;

public class ZDOMan_Patch
{
  private static readonly FieldInfo PeersField = typeof(ZDOMan).GetField(
    "m_peers",
    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly MethodInfo SyncToPeerMethod =
    typeof(ZdoWatchController).GetMethod(
      nameof(ZdoWatchController.SyncToPeer),
      BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  [HarmonyPatch(typeof(ZDOMan), nameof(ZDOMan.AddPeer))]
  [HarmonyPostfix]
  private static void OnAddPeer(ZDOMan __instance)
  {
    TrySyncNewestPeer(__instance);
  }

  internal static bool TrySyncNewestPeer(ZDOMan instance)
  {
    var peers = (IList)PeersField.GetValue(instance);
    if (!PersistentIdService.TryGetNewestPeerIndex(peers.Count, out var peerIndex))
    {
      return false;
    }

    var controller = ZdoWatchController.Instance;
    if (controller != null)
      SyncToPeerMethod.Invoke(controller, new[] { peers[peerIndex] });
    return true;
  }
}