using System;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
namespace ValheimVehicles.Components;

/// <summary>
/// A workaround for an inventory patch done by some mods that can break ammo decrementing of a single value. First call seems to be thrown out when it should not be.
/// </summary>
public static class ValheimInventoryCompat
{
  public static void RemoveItemWithRemainder(Inventory inventory, string name, int amount, out int remainder)
  {
    RemoveItemFromListWithRemainder(inventory.GetAllItems(), name, amount, Game.m_worldLevel, out remainder);
    inventory.Changed();
  }

  public static void RemoveItemFromListWithRemainder(
    System.Collections.Generic.List<ItemDrop.ItemData> items,
    string name,
    int amount,
    int minWorldLevel,
    out int remainder)
  {
    foreach (var itemData in items)
    {
      if (itemData.m_shared.m_name == name && itemData.m_worldLevel >= minWorldLevel)
      {
        var num = Mathf.Min(itemData.m_stack, amount);
        itemData.m_stack -= num;
        amount -= num;
        if (amount <= 0)
          break;
      }
    }
    remainder = Mathf.Max(0, amount);
    if (remainder > 0)
    {
      LoggerProvider.LogWarning("Did not remove all ammo requested.");
    }

    items.RemoveAll((Predicate<ItemDrop.ItemData>)(x => x.m_stack <= 0));
  }
}