using HarmonyLib;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;

namespace ValheimVehicles.Patches;

public static class Fireplace_WaterPatches
{
  [HarmonyPatch(typeof(Fireplace), nameof(Fireplace.IsBurning))]
  [HarmonyPostfix]
  public static void IsBurning_Underwater(Fireplace __instance,
    ref bool __result)
  {
    if (__result == false &&
        __instance != null &&
        __instance.m_nview != null &&
        __instance.m_nview.IsValid() &&
        !__instance.m_blocked &&
        !__instance.m_wet &&
        __instance.m_nview.GetZDO()?.GetInt(ZDOVars.s_state, 1) == 1 &&
        (__instance.m_infiniteFuel || __instance.m_nview.GetZDO()?.GetFloat(ZDOVars.s_fuel) > 0f) &&
        (IsFireInDisplacedVehicle(__instance) ||
         WaterZoneController.IsPointInWaterFreeZone(__instance.transform.position)))
    {
      __result = true;
    }
  }

  public static bool IsFireInDisplacedVehicle(Fireplace __instance)
  {
    return VehiclePiecesController.IsWithin(__instance.transform,
      out _);
  }
}