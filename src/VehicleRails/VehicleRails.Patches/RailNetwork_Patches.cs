using System.Diagnostics.CodeAnalysis;
using HarmonyLib;
using ValheimVehicles.Integrations.RailSystem;

namespace ValheimVehicles.Patches;

/// <summary>
/// Hooks Valheim world lifecycle events so the server loads/saves the Eitr Rail
/// network snapshot per world, and joining clients automatically request a full sync.
/// </summary>
public static class RailNetwork_Patches
{
  [ExcludeFromCodeCoverage(Justification = "Harmony postfix glue around Valheim ZNet.Start.")]
  [HarmonyPatch(typeof(ZNet), nameof(ZNet.Start))]
  [HarmonyPostfix]
  private static void ZNet_Start_InitRailNetwork()
  {
    RailNetworkController.EnsureInstance()?.OnWorldStarted();
  }

  [ExcludeFromCodeCoverage(Justification = "Harmony prefix glue around Valheim ZNet.SaveWorld.")]
  [HarmonyPatch(typeof(ZNet), nameof(ZNet.SaveWorld))]
  [HarmonyPrefix]
  private static void ZNet_SaveWorld_PersistRailCarTripStates()
  {
    RailNetworkController.Instance?.Server_PersistAllCarTripStatesToZdo();
  }

  [ExcludeFromCodeCoverage(Justification = "Harmony prefix glue around Valheim ZDOMan.DestroyZDO.")]
  [HarmonyPatch(typeof(ZDOMan), nameof(ZDOMan.DestroyZDO))]
  [HarmonyPrefix]
  private static void ZDOMan_DestroyZDO_RemoveRailEntities(ZDO zdo)
  {
    if (zdo == null) return;
    RailNetworkController.Instance?.HandleZdoDestroyed(zdo);
  }

  [ExcludeFromCodeCoverage(Justification = "Harmony prefix glue around Valheim ZDOMan.HandleDestroyedZDO so client-initiated destructions also clean up rail entities on dedicated servers.")]
  [HarmonyPatch(typeof(ZDOMan), nameof(ZDOMan.HandleDestroyedZDO))]
  [HarmonyPrefix]
  private static void ZDOMan_HandleDestroyedZDO_RemoveRailEntities(ZDOMan __instance, ZDOID uid)
  {
    if (__instance == null || uid.IsNone()) return;
    var zdo = __instance.GetZDO(uid);
    if (zdo == null) return;
    RailNetworkController.Instance?.HandleZdoDestroyed(zdo);
  }
}
