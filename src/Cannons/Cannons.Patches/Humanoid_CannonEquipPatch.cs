using System;
using System.Collections.Generic;
using HarmonyLib;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Helpers;
using Zolantris.ModUtils;

namespace Cannons.Patches;

/// <summary>
/// Harmony patches handling handheld cannon equip/unequip syncing and firing trigger dispatch.
/// Split out of VehicleCore's <c>Humanoid_EquipPatch</c>.
/// </summary>
public static class Humanoid_CannonEquipPatch
{
  // must use translation names for shared.m_name
  public static Dictionary<Player, CannonHandHeldController> PlayerCannonController = new();

  public static bool _HandCannonWasHandled = false;
  public static bool AllowOtherPrefixesToApplyToHandheldCannon = false;

  internal static void ResetForTests()
  {
    PlayerCannonController.Clear();
    _HandCannonWasHandled = false;
    AllowOtherPrefixesToApplyToHandheldCannon = false;
  }

#if DEBUG
  [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.EquipItem), new Type[] { typeof(ItemDrop.ItemData), typeof(bool) })]
#else
  [HarmonyPatch(typeof(Humanoid), "EquipItem", new Type[] { typeof(ItemDrop.ItemData), typeof(bool) })]
#endif
  [HarmonyPostfix]
  private static void EquipItemPatch(Player __instance, ItemDrop.ItemData item, bool triggerEquipEffects)
  {
    try
    {
      if (__instance == null) return;
      if (item == null) return;
      if (item.m_shared == null) return;
      if (item.m_shared.m_name != PrefabItemNameToken.CannonHandHeldName) return;
      CannonPrefabConfig.SyncHandheldItemData(item);
    }
    catch (Exception e)
    {
      LoggerProvider.LogDebugDebounced($"Problem occurred with EquipItemPatch (Cannons). Report this issue. {e}");
    }
  }

#if DEBUG
  [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.UnequipItem), new Type[] { typeof(ItemDrop.ItemData), typeof(bool) })]
#else
  [HarmonyPatch(typeof(Humanoid), "UnequipItem", new Type[] { typeof(ItemDrop.ItemData), typeof(bool) })]
#endif
  [HarmonyPostfix]
  private static void UnequipItemPatch(Player __instance, ItemDrop.ItemData item, bool triggerEquipEffects)
  {
    if (item == null || __instance == null) return;
    if (item.m_shared == null) return;
    if (item.m_shared.m_name != PrefabItemNameToken.CannonHandHeldName) return;
    PlayerCannonController.Remove(__instance);
    PlayerCannonController.RemoveNullKeys();
  }

  [HarmonyPrefix]
  [HarmonyPriority(Priority.VeryHigh)]
#if DEBUG
  [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.OnAttackTrigger))]
#else
  [HarmonyPatch(typeof(Humanoid), "OnAttackTrigger")]
#endif
  private static bool HandCannon_OnAttackTrigger(Player __instance)
  {
    _HandCannonWasHandled = false;

    if (__instance == null) return true;
    if (__instance.IsDead()) return true;

    var currentWeapon = __instance.GetCurrentWeapon();
    if (currentWeapon == null || currentWeapon.m_shared.m_name != PrefabItemNameToken.CannonHandHeldName) return true;
    if (!PlayerCannonController.TryGetValue(__instance, out var cannonHandheldController) || cannonHandheldController == null)
    {
      cannonHandheldController = __instance.GetComponentInChildren<CannonHandHeldController>();
      if (cannonHandheldController)
      {
        PlayerCannonController[__instance] = cannonHandheldController;
      }
    }

    if (!cannonHandheldController)
    {
      PlayerCannonController.Remove(__instance);
      return true;
    }

    CannonPrefabConfig.SyncHandheldItemData(currentWeapon);

    _HandCannonWasHandled = true;

    var ammoItem = __instance.GetAmmoItem();

    if (ammoItem == null)
    {
      return AllowOtherPrefixesToApplyToHandheldCannon;
    }

    cannonHandheldController.SetAmmoVariantFromToken(ammoItem.m_shared.m_name);
    cannonHandheldController.Request_FireHandHeld();

    return AllowOtherPrefixesToApplyToHandheldCannon;
  }

  [HarmonyPrefix]
  [HarmonyPriority(Priority.Last)]
#if DEBUG
  [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.OnAttackTrigger))]
#else
  [HarmonyPatch(typeof(Humanoid), "OnAttackTrigger")]
#endif
  private static bool HandCannon_OnAttackTriggerShouldBail(Player __instance)
  {
    if (_HandCannonWasHandled)
    {
      _HandCannonWasHandled = false;
      return false;
    }

    return true;
  }
}
