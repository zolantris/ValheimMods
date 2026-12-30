using HarmonyLib;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;

namespace VehicleTools.Patches;

/// <summary>
/// Prevents vanilla crafting stations from repairing (free-refilling) the Vehicle Recall Tool,
/// and preserves stored Eitr charge across upgrades so upgrading never grants a free refill.
/// </summary>
[HarmonyPatch]
public static class RecallRepairBlock_Patches
{
  public static bool IsRecallToolItem(ItemDrop.ItemData? item)
  {
    if (item == null) return false;
    var dropName = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
    if (dropName == PrefabNames.VehicleRecallTool) return true;
    var sharedName = item.m_shared != null ? item.m_shared.m_name : null;
    return sharedName == "$valheim_vehicles_recall_tool";
  }

  [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.CanRepair))]
  [HarmonyPostfix]
  public static void CanRepair_Postfix(ItemDrop.ItemData item, ref bool __result)
  {
    if (!__result) return;
    if (IsRecallToolItem(item))
    {
      __result = false;
    }
  }

  /// <summary>
  /// Helper invoked after upgrading a Recall Tool so stored Eitr charge is preserved
  /// and durability is re-mapped against the new quality level's capacity.
  /// </summary>
  public static void ApplyPreservedChargeAfterUpgrade(
    ItemDrop.ItemData item,
    float previousCharge,
    bool isEquipped)
  {
    if (item == null || item.m_customData == null) return;
    var baseCap = RecallConfig.BaseMaxChargeCapacity != null ? RecallConfig.BaseMaxChargeCapacity.Value : 100f;
    var bonus = RecallConfig.UpgradeChargeCapacityBonusPerLevel != null
      ? RecallConfig.UpgradeChargeCapacityBonusPerLevel.Value
      : 50f;
    var newMaxCap = RecallValidationCore.ComputeEffectiveMaxChargeCapacity(item.m_quality, baseCap, bonus);
    var maxDurability = item.GetMaxDurability();
    item.m_durability = RecallItemDataCodec.PreserveChargeAcrossUpgrade(
      item.m_customData,
      previousCharge,
      newMaxCap,
      maxDurability,
      isEquipped);
  }
}
