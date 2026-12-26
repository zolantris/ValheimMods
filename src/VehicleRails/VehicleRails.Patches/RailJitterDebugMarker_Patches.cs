#if DEBUG
using System.Diagnostics.CodeAnalysis;
using HarmonyLib;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.UI;

namespace VehicleRails.Patches;

[HarmonyPatch(typeof(VehicleGui), nameof(VehicleGui.ToggleColliderDebugger))]
public static class RailJitterDebugMarkerPatches
{
  [HarmonyPostfix]
  [ExcludeFromCodeCoverage(Justification = "DEBUG-only debug-menu Harmony hook; marker layout is covered separately.")]
  public static void ToggleColliderDebugger()
  {
    var vehicle = VehicleCommands.GetNearestVehicleManager(notifyIfNotFound: false);
    if (vehicle == null || vehicle.PiecesController == null || !vehicle.IsRailVehicle)
      return;

    RailJitterDebugMarkers.Toggle(vehicle.PiecesController);
  }
}
#endif
