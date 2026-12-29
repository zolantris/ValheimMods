#region

  using System.Diagnostics.CodeAnalysis;
  using HarmonyLib;
  using ValheimVehicles.Components;
  using ValheimVehicles.Controllers;
  using ValheimVehicles.Interfaces;

#endregion

  namespace ValheimVehicles.Patches;

  [HarmonyPatch]
  public class ZNetView_Patch
  {
    [ExcludeFromCodeCoverage(Justification = "Harmony prefix glue around Valheim ZNetView.ResetZDO.")]
    [HarmonyPatch(typeof(ZNetView), "ResetZDO")]
    [HarmonyPrefix]
    private static bool ZNetView_ResetZDO(ZNetView __instance)
    {
      if (!ZNetView.m_forceDisableInit || __instance == null)
      {
        return true;
      }

      return __instance.m_zdo != null;
    }

    [HarmonyPatch(typeof(ZNetView), "Awake")]
    [HarmonyPostfix]
    private static void ZNetView_Awake(ZNetView __instance)
    {
      if (__instance.m_zdo == null) return;

      // Defer container piece parenting until after Container.Awake so mods like Valheim Plus
      // see an unparented chest during Container.Awake and apply their configured inventory size.
      var container = __instance.GetComponent<Container>();
      if (container == null || container.m_nview != null)
      {
        BasePieceActivatorComponent.InitPiece(__instance);
      }

      // other components
      CultivatableComponent.InitPiece(__instance);
    }

    [ExcludeFromCodeCoverage(Justification = "Harmony prefix glue around Valheim ZNetView.OnDestroy; empty-vehicle deletion rules are covered by VehicleDeletionCore.")]
    [HarmonyPatch(typeof(ZNetView), "OnDestroy")]
    [HarmonyPrefix]
    private static bool ZNetView_OnDestroy(ZNetView __instance)
    {
      var controller = __instance.GetComponentInParent<IPieceController>();
      if (controller is VehiclePiecesController piecesController)
      {
        piecesController.OnPieceNetViewDestroyed(__instance);
      }
      else if (controller != null)
      {
        controller.RemovePiece(__instance);
      }

      return true;
    }
  }