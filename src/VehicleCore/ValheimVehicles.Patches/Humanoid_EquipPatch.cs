using System;
using HarmonyLib;
using ValheimVehicles.Components;
using Zolantris.ModUtils;

namespace ValheimVehicles.Patches;

public static class Humanoid_EquipPatch
{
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
      if (VehicleHammerInputListener.IsCustomHammerItem(item))
      {
        VehicleHammerInputListener.OnHammerEquipped(__instance);
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogDebugDebounced($"Problem occurred with EquipItemPatch. Report this issue. {e}");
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
    if (VehicleHammerInputListener.IsCustomHammerItem(item))
    {
      VehicleHammerInputListener.OnHammerUnequipped(__instance);
    }
  }
}