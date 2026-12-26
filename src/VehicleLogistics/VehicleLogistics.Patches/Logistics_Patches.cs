using HarmonyLib;
using ValheimVehicles.Integrations.Logistics;

namespace VehicleLogistics.Patches;

/// <summary>
/// Hooks Valheim world lifecycle events so the server loads/saves world-synced
/// Logistics presets and initializes the ZDO-level LogisticsManager.
/// </summary>
public static class Logistics_Patches
{
  [HarmonyPatch(typeof(ZNet), nameof(ZNet.Start))]
  [HarmonyPostfix]
  private static void ZNet_Start_InitLogistics()
  {
    LogisticsManager.EnsureInstance()?.OnWorldStarted();
  }

  [HarmonyPatch(typeof(ZNet), nameof(ZNet.SaveWorld))]
  [HarmonyPrefix]
  private static void ZNet_SaveWorld_PersistLogistics()
  {
    LogisticsManager.Instance?.Server_SavePresetsToDisk();
  }
}
