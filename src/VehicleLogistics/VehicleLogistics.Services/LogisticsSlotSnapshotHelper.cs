using System;
using System.Collections.Generic;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.SharedScripts.Logistics;

namespace VehicleLogistics.Services;

/// <summary>
/// Converts live Valheim <see cref="Inventory"/> contents into pure C#
/// <see cref="LogisticsSlotSnapshot"/> records for the transfer planner.
/// </summary>
public static class LogisticsSlotSnapshotHelper
{
  public static void PopulateSlotSnapshots(Inventory? inv, List<LogisticsSlotSnapshot> target)
  {
    target.Clear();
    if (inv == null) return;

    var items = inv.GetAllItems();
    if (items == null) return;

    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (item == null || item.m_stack <= 0) continue;

      var prefabName = LogisticsZdoInventoryHelper.GetItemPrefabName(item);
      if (string.IsNullOrEmpty(prefabName)) continue;

      var maxStack = item.m_shared != null ? Math.Max(1, item.m_shared.m_maxStackSize) : 1;
      var hasCustomData = item.m_customData != null && item.m_customData.Count > 0;
      target.Add(new LogisticsSlotSnapshot(
        prefabName,
        item.m_stack,
        maxStack,
        item.m_quality,
        item.m_variant,
        hasCustomData));
    }
  }
}
