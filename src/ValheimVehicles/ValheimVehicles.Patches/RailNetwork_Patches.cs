using System.Diagnostics.CodeAnalysis;
using HarmonyLib;
using ValheimVehicles.Integrations.RailSystem;

namespace ValheimVehicles.Patches;

/// <summary>
/// Hooks Valheim world lifecycle events so the server loads/saves the Eitr Rail
/// network snapshot per world, and joining clients automatically request a full sync.
/// </summary>
[ExcludeFromCodeCoverage]
public static class RailNetwork_Patches
{
  [HarmonyPatch(typeof(ZNet), nameof(ZNet.Start))]
  [HarmonyPostfix]
  private static void ZNet_Start_InitRailNetwork()
  {
    RailNetworkController.EnsureInstance()?.OnWorldStarted();
  }

  [HarmonyPatch(typeof(ZNet), nameof(ZNet.SaveWorld))]
  [HarmonyPrefix]
  private static void ZNet_SaveWorld_PersistRailNetwork()
  {
    RailNetworkController.Instance?.Server_SaveToDisk();
  }

  [HarmonyPatch(typeof(ZDOMan), nameof(ZDOMan.DestroyZDO))]
  [HarmonyPrefix]
  private static void ZDOMan_DestroyZDO_RemoveRailEntities(ZDO zdo)
  {
    if (zdo == null) return;
    RailNetworkController.Instance?.HandleZdoDestroyed(zdo);
  }
}
