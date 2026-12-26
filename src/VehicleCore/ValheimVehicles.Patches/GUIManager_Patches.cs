using System.Diagnostics.CodeAnalysis;
using HarmonyLib;
using Jotunn.Managers;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.SharedScripts.UI;

namespace ValheimVehicles.Patches;

public static class GUIManager_Patches
{
  [HarmonyPatch(typeof(GUIManager), nameof(GUIManager.BlockInput))]
  [HarmonyPrefix]
  [ExcludeFromCodeCoverage(Justification = "Thin Harmony prefix bridging Jotunn GUIManager.BlockInput to PanelInputBlockPolicy.")]
  private static bool GUIManager_BlockInput(bool state)
  {
    var configured = InputsConfig.PanelsBlockGameInput?.Value ?? InputsConfig.DefaultPanelsBlockGameInput;
    var configuredForController =
      InputsConfig.PanelsBlockGameInputForController?.Value ?? InputsConfig.DefaultPanelsBlockGameInputForController;
    return PanelInputBlockPolicy.ShouldAllowBlockInputRequest(
      requestedState: state,
      blockGameInputWhenPanelsOpen: configured,
      isControllerActive: ZInput.IsGamepadActive(),
      blockGameInputForController: configuredForController);
  }

  [HarmonyPatch(typeof(Player), nameof(Player.RemovePiece))]
  [HarmonyPrefix]
  [HarmonyPriority(Priority.High)]
  [ExcludeFromCodeCoverage(Justification = "Thin Harmony prefix delegating Vehicle Hammer GUI hotkey removal suppression to VehicleHammerHotkeyCore.")]
  private static bool Player_RemovePiece_SuppressForVehicleHammerGui(Player __instance, ref bool __result)
  {
    if (VehicleHammerInputListener.ShouldSuppressHammerRemovePiece(__instance))
    {
      __result = false;
      return false;
    }

    return true;
  }
}
