using System.Diagnostics.CodeAnalysis;
using HarmonyLib;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.RailSystem;

namespace ValheimVehicles.Patches;

/// <summary>
/// Hooks Valheim world lifecycle events so the server loads/saves the Eitr Rail
/// network snapshot per world, joining clients automatically request a full sync,
/// and Rail Stations / Guide Poles ignore WearNTear damage when configured.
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

  [HarmonyPatch(typeof(WearNTear), nameof(WearNTear.Damage))]
  [HarmonyPrefix]
  private static bool WearNTear_Damage_ProtectRailInfrastructure(WearNTear __instance)
  {
    if (__instance == null) return true;
    if (!(RailConfig.DisableStationWearNTearDamage?.Value ?? true)) return true;

    if (__instance.GetComponent<RailStationComponent>() != null ||
        __instance.GetComponent<RailGuidePoleComponent>() != null)
    {
      return false;
    }

    return true;
  }

  [HarmonyPatch(typeof(Minimap), nameof(Minimap.OnMapLeftClick))]
  [HarmonyPrefix]
  private static bool Minimap_OnMapLeftClick_RailStationPicker(Minimap __instance)
  {
    if (__instance == null) return true;
    var mapPins = RailMapPinController.Instance;
    if (mapPins != null && mapPins.TryHandleMapLeftClick(__instance))
    {
      return false;
    }
    return true;
  }
}
