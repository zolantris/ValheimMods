using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;

namespace VehicleTools.Patches;

/// <summary>
/// Applies the two-tier upgrade recipe for the Vehicle Recall Tool:
/// Levels 1-3 (Base/Forge): Bronze + Surtling Core
/// Levels 4-6 (Ashlands): Flametal + Refined Eitr
/// Uses exact per-quality requirement amounts and preserves stored Eitr charge across upgrades.
/// </summary>
[HarmonyPatch]
public static class RecallUpgradeTier_Patches
{
  private sealed class ExactRequirementAmount
  {
    public readonly int Amount;

    public ExactRequirementAmount(int amount)
    {
      Amount = amount;
    }
  }

  private readonly struct SettingsSignature : IEquatable<SettingsSignature>
  {
    public readonly int MaxQuality;
    public readonly string RecipeValue;

    public SettingsSignature(int maxQuality, string recipeValue)
    {
      MaxQuality = maxQuality;
      RecipeValue = recipeValue;
    }

    public bool Equals(SettingsSignature other)
    {
      return MaxQuality == other.MaxQuality
        && string.Equals(RecipeValue, other.RecipeValue, StringComparison.Ordinal);
    }
  }

  private static readonly ConditionalWeakTable<Piece.Requirement, ExactRequirementAmount> ExactAmounts = new();
  private static readonly Dictionary<int, Piece.Requirement[]> CachedRequirements = new();
  private static ObjectDB? _cachedObjectDb;
  private static SettingsSignature _cachedSignature;
  private static bool _hasCachedSignature;

  internal static void ResetCache()
  {
    CachedRequirements.Clear();
    _cachedObjectDb = null;
    _hasCachedSignature = false;
  }

  public static bool IsRecallToolRecipe(Recipe? recipe)
  {
    if (recipe == null || recipe.m_item == null) return false;
    if (recipe.m_item.name == PrefabNames.VehicleRecallTool) return true;
    var itemData = recipe.m_item.m_itemData;
    return itemData != null && itemData.m_shared != null && itemData.m_shared.m_name == "$valheim_vehicles_recall_tool";
  }

  private static int ResolveMaxQuality()
  {
    var val = RecallConfig.MaxToolQuality != null ? RecallConfig.MaxToolQuality.Value : 6;
    return val < 1 ? 1 : val;
  }

  private static string GetRecipeConfigValue(string recipeKey)
  {
    return PrefabRecipeConfig.RecipeRequirementConfigs.TryGetValue(recipeKey, out var entry)
      ? (entry.Value?.Trim() ?? string.Empty)
      : string.Empty;
  }

  public static Piece.Requirement[] BuildRequirementsForQuality(int targetQuality)
  {
    return BuildRequirementsForQuality(targetQuality, ResolveMaxQuality());
  }

  private static Piece.Requirement[] BuildRequirementsForQuality(int targetQuality, int maxQuality)
  {
    var objectDb = ObjectDB.instance;
    if (objectDb == null) return Array.Empty<Piece.Requirement>();

    var quality = targetQuality < 1 ? 1 : (targetQuality > maxQuality ? maxQuality : targetQuality);
    var reqs = PrefabRecipeConfig.GetRequirementsForQuality(
      PrefabNames.VehicleRecallTool,
      quality,
      out var tierStartQuality);
    if (reqs.Length == 0) return Array.Empty<Piece.Requirement>();

    var steps = Math.Max(0, quality - tierStartQuality);
    var result = new List<Piece.Requirement>(reqs.Length);
    for (var i = 0; i < reqs.Length; i++)
    {
      var r = reqs[i];
      var go = objectDb.GetItemPrefab(r.Item);
      var itemDrop = go != null ? go.GetComponent<ItemDrop>() : null;
      if (itemDrop == null) continue;
      var amount = Math.Max(1, r.Amount + steps * Math.Max(0, r.AmountPerLevel));
      var req = new Piece.Requirement
      {
        m_resItem = itemDrop,
        m_amount = amount,
        m_amountPerLevel = amount,
        m_recover = r.Recover
      };
      ExactAmounts.Add(req, new ExactRequirementAmount(amount));
      result.Add(req);
    }

    return result.ToArray();
  }

  private static bool AreRequirementsValid(Piece.Requirement[] requirements)
  {
    for (var i = 0; i < requirements.Length; i++)
    {
      if (requirements[i] == null || requirements[i].m_resItem == null)
      {
        return false;
      }
    }

    return true;
  }

  private static Piece.Requirement[] GetOrBuildRequirementsForQuality(int targetQuality)
  {
    var objectDb = ObjectDB.instance;
    var maxQuality = ResolveMaxQuality();
    var signature = new SettingsSignature(
      maxQuality,
      GetRecipeConfigValue(PrefabNames.VehicleRecallTool));

    if (!ReferenceEquals(_cachedObjectDb, objectDb) || !_hasCachedSignature || !_cachedSignature.Equals(signature))
    {
      CachedRequirements.Clear();
      _cachedObjectDb = objectDb;
      _cachedSignature = signature;
      _hasCachedSignature = true;
    }

    if (CachedRequirements.TryGetValue(targetQuality, out var cached) && AreRequirementsValid(cached))
    {
      return cached;
    }

    var built = BuildRequirementsForQuality(targetQuality, maxQuality);
    if (built.Length > 0)
    {
      CachedRequirements[targetQuality] = built;
    }

    return built;
  }

  public static void ApplyRequirementsForQuality(Recipe? recipe, int targetQuality)
  {
    if (!IsRecallToolRecipe(recipe)) return;
    var requirements = GetOrBuildRequirementsForQuality(targetQuality);
    if (requirements.Length > 0 && !ReferenceEquals(recipe!.m_resources, requirements))
    {
      recipe.m_resources = requirements;
    }
  }

  [HarmonyPatch(typeof(Piece.Requirement), nameof(Piece.Requirement.GetAmount))]
  [HarmonyPrefix]
  public static bool Requirement_GetAmount_Prefix(Piece.Requirement __instance, ref int __result)
  {
    if (__instance != null && ExactAmounts.TryGetValue(__instance, out var exact))
    {
      __result = exact.Amount;
      return false;
    }

    return true;
  }

  [HarmonyPatch(typeof(Player), nameof(Player.HaveRequirements), typeof(Recipe), typeof(bool), typeof(int), typeof(int))]
  [HarmonyPrefix]
  public static void HaveRequirements_Prefix(Recipe recipe, int qualityLevel)
  {
    ApplyRequirementsForQuality(recipe, qualityLevel);
  }

  [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.SetupRequirementList))]
  [HarmonyPrefix]
  public static void SetupRequirementList_Prefix(InventoryGui __instance, int quality)
  {
    if (__instance == null) return;
    ApplyRequirementsForQuality(__instance.m_selectedRecipe.Recipe, quality);
  }

  public readonly struct CraftUpgradeState
  {
    public readonly bool IsUpgrade;
    public readonly ItemDrop.ItemData? OriginalItem;
    public readonly float PreviousCharge;
    public readonly Vector2i GridPos;

    public CraftUpgradeState(
      ItemDrop.ItemData originalItem,
      float previousCharge,
      Vector2i gridPos)
    {
      IsUpgrade = true;
      OriginalItem = originalItem;
      PreviousCharge = previousCharge;
      GridPos = gridPos;
    }
  }

  private static ItemDrop.ItemData? ResolveUpgradedItem(Player? player, CraftUpgradeState state)
  {
    if (player == null)
    {
      return null;
    }

    var inventory = player.GetInventory();
    if (inventory == null || state.GridPos.x < 0 || state.GridPos.y < 0)
    {
      return null;
    }

    var candidate = inventory.GetItemAt(state.GridPos.x, state.GridPos.y);
    if (candidate == null || ReferenceEquals(candidate, state.OriginalItem))
    {
      return null;
    }

    return RecallRepairBlock_Patches.IsRecallToolItem(candidate) ? candidate : null;
  }

  [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.DoCrafting))]
  [HarmonyPrefix]
  public static void DoCrafting_Prefix(InventoryGui __instance, Player player, out CraftUpgradeState __state)
  {
    __state = default;
    if (__instance == null || __instance.m_craftRecipe == null || !IsRecallToolRecipe(__instance.m_craftRecipe))
    {
      return;
    }

    var upgradeItem = __instance.m_craftUpgradeItem;
    var targetQuality = upgradeItem != null ? upgradeItem.m_quality + 1 : 1;
    ApplyRequirementsForQuality(__instance.m_craftRecipe, targetQuality);

    if (upgradeItem != null)
    {
      __state = new CraftUpgradeState(
        upgradeItem,
        RecallItemDataCodec.Read(upgradeItem.m_customData).StoredCharge,
        upgradeItem.m_gridPos);
    }
  }

  [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.DoCrafting))]
  [HarmonyPostfix]
  public static void DoCrafting_Postfix(InventoryGui __instance, Player player, CraftUpgradeState __state)
  {
    if (!__state.IsUpgrade || __instance == null)
    {
      return;
    }

    var upgraded = ResolveUpgradedItem(player, __state);
    if (upgraded == null)
    {
      return;
    }

    RecallRepairBlock_Patches.ApplyPreservedChargeAfterUpgrade(
      upgraded,
      __state.PreviousCharge,
      upgraded.m_equipped);
  }
}
