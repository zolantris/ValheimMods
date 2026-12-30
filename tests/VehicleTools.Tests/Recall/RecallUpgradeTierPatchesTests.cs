using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Config;
using VehicleTools.Patches;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class RecallUpgradeTierPatchesTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _mockHarmony = null!;
  private Harmony _patchHarmony = null!;
  private ObjectDB? _prevObjectDb;
  private ConfigEntry<float>? _prevBaseMaxCharge;
  private ConfigEntry<float>? _prevChargeBonus;

  private static readonly Dictionary<string, GameObject> FakePrefabs = new(StringComparer.Ordinal);
  private static readonly List<string> LoggedErrors = new();

  private static bool GetItemPrefabPrefix(string __0, ref GameObject? __result)
  {
    __result = FakePrefabs.TryGetValue(__0, out var go) ? go : null;
    return false;
  }

  private static void SetRecallConfigProp(string propName, object? value)
  {
    AccessTools.PropertySetter(typeof(RecallConfig), propName)?.Invoke(null, new[] { value });
  }

  private static void SetObjectDbInstance(ObjectDB? db)
  {
    var field = AccessTools.Field(typeof(ObjectDB), "m_instance");
    field?.SetValue(null, db);
  }

  private static void SetSelectedRecipe(InventoryGui gui, Recipe? recipe)
  {
    var field = AccessTools.Field(typeof(InventoryGui), "m_selectedRecipe");
    var pair = Activator.CreateInstance(
      field!.FieldType,
      new object?[] { recipe, null, null, false });
    field.SetValue(gui, pair);
  }

  private GameObject CreateItemPrefab(string prefabName, string sharedName = "")
  {
    var go = new GameObject(prefabName);
    var drop = go.AddComponent<ItemDrop>();
    drop.m_itemData = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = sharedName,
        m_maxDurability = 100f
      }
    };
    return go;
  }

  private Recipe CreateRecipe(GameObject itemPrefab)
  {
    var recipe = (Recipe)RuntimeHelpers.GetUninitializedObject(typeof(Recipe));
    recipe.m_item = itemPrefab.GetComponent<ItemDrop>();
    recipe.m_resources = Array.Empty<Piece.Requirement>();
    return recipe;
  }

  private InventoryGui CreateInventoryGui()
  {
    var go = new GameObject("InventoryGui");
    var gui = (InventoryGui)RuntimeHelpers.GetUninitializedObject(typeof(InventoryGui));
    _harness.Registry.RegisterComponent(go, gui);
    return gui;
  }

  private ObjectDB CreateObjectDb()
  {
    var go = new GameObject("ObjectDB");
    var db = (ObjectDB)RuntimeHelpers.GetUninitializedObject(typeof(ObjectDB));
    _harness.Registry.RegisterComponent(go, db);
    return db;
  }

  private (Player Player, Inventory Inventory) CreatePlayerWithInventory()
  {
    var go = new GameObject("Player");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    var inventory = new Inventory("Inv", null, 8, 4);
    AccessTools.Field(typeof(Humanoid), "m_inventory")!.SetValue(player, inventory);
    _harness.Registry.RegisterComponent(go, player);
    return (player, inventory);
  }

  private static void PlaceInInventory(Inventory inventory, ItemDrop.ItemData item, int x, int y)
  {
    item.m_gridPos = new Vector2i(x, y);
    var items = (List<ItemDrop.ItemData>)AccessTools.Field(typeof(Inventory), "m_inventory")!.GetValue(inventory)!;
    items.Add(item);
  }

  private static ItemDrop.ItemData CreateRecallItem(int quality, float durability, GameObject? dropPrefab = null)
  {
    return new ItemDrop.ItemData
    {
      m_quality = quality,
      m_durability = durability,
      m_dropPrefab = dropPrefab,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$valheim_vehicles_recall_tool",
        m_maxDurability = 100f,
        m_durabilityPerLevel = 0f,
        m_maxStackSize = 1
      }
    };
  }

  private void SeedStandardPrefabs()
  {
    FakePrefabs["Bronze"] = CreateItemPrefab("Bronze", "$item_bronze");
    FakePrefabs["SurtlingCore"] = CreateItemPrefab("SurtlingCore", "$item_surtlingcore");
    FakePrefabs["FlametalNew"] = CreateItemPrefab("FlametalNew", "$item_flametal");
    FakePrefabs["Eitr"] = CreateItemPrefab("Eitr", "$item_eitr");
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _mockHarmony = new Harmony($"test.vehicletools.recalltier.mock.{Guid.NewGuid():N}");
    _patchHarmony = new Harmony($"test.vehicletools.recalltier.sut.{Guid.NewGuid():N}");

    FakePrefabs.Clear();
    LoggedErrors.Clear();
    RecallUpgradeTier_Patches.ResetCache();

    _prevObjectDb = ObjectDB.instance;
    _prevBaseMaxCharge = RecallConfig.BaseMaxChargeCapacity;
    _prevChargeBonus = RecallConfig.UpgradeChargeCapacityBonusPerLevel;

    SetRecallConfigProp(nameof(RecallConfig.BaseMaxChargeCapacity), null);
    SetRecallConfigProp(nameof(RecallConfig.UpgradeChargeCapacityBonusPerLevel), null);

    var itemDropAwake = AccessTools.Method(typeof(ItemDrop), "Awake");
    if (itemDropAwake != null)
    {
      _mockHarmony.Patch(itemDropAwake, prefix: new HarmonyMethod(typeof(RecallUpgradeTierPatchesTests), nameof(Skip)));
    }

    var itemDropOnDestroy = AccessTools.Method(typeof(ItemDrop), "OnDestroy");
    if (itemDropOnDestroy != null)
    {
      _mockHarmony.Patch(itemDropOnDestroy, prefix: new HarmonyMethod(typeof(RecallUpgradeTierPatchesTests), nameof(Skip)));
    }

    _mockHarmony.Patch(
      AccessTools.Method(typeof(ObjectDB), nameof(ObjectDB.GetItemPrefab), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(RecallUpgradeTierPatchesTests), nameof(GetItemPrefabPrefix)));

    SetObjectDbInstance(CreateObjectDb());
    SeedStandardPrefabs();
  }

  private static bool Skip() => false;

  [TearDown]
  public void TearDown()
  {
    _patchHarmony.UnpatchAll(_patchHarmony.Id);
    _mockHarmony.UnpatchAll(_mockHarmony.Id);
    RecallUpgradeTier_Patches.ResetCache();
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
    FakePrefabs.Clear();
    SetObjectDbInstance(_prevObjectDb);
    SetRecallConfigProp(nameof(RecallConfig.BaseMaxChargeCapacity), _prevBaseMaxCharge);
    SetRecallConfigProp(nameof(RecallConfig.UpgradeChargeCapacityBonusPerLevel), _prevChargeBonus);
    _harness.Dispose();
  }

  [Test]
  public void HarmonyPatches_ResolveAllFourTargetsWithoutErrors()
  {
    var processor = _patchHarmony.CreateClassProcessor(typeof(RecallUpgradeTier_Patches));
    Assert.DoesNotThrow(() => processor.Patch());

    var getAmount = AccessTools.Method(typeof(Piece.Requirement), nameof(Piece.Requirement.GetAmount), new[] { typeof(int) });
    var haveReqs = AccessTools.Method(typeof(Player), nameof(Player.HaveRequirements), new[] { typeof(Recipe), typeof(bool), typeof(int), typeof(int) });
    var setupReqList = AccessTools.Method(typeof(InventoryGui), "SetupRequirementList", new[] { typeof(int), typeof(Player), typeof(bool), typeof(int) });
    var doCrafting = AccessTools.Method(typeof(InventoryGui), "DoCrafting", new[] { typeof(Player) });

    Assert.That(getAmount, Is.Not.Null);
    Assert.That(haveReqs, Is.Not.Null);
    Assert.That(setupReqList, Is.Not.Null);
    Assert.That(doCrafting, Is.Not.Null);

    Assert.That(Harmony.GetPatchInfo(getAmount)!.Owners, Contains.Item(_patchHarmony.Id));
    Assert.That(Harmony.GetPatchInfo(haveReqs)!.Owners, Contains.Item(_patchHarmony.Id));
    Assert.That(Harmony.GetPatchInfo(setupReqList)!.Owners, Contains.Item(_patchHarmony.Id));
    Assert.That(Harmony.GetPatchInfo(doCrafting)!.Owners, Contains.Item(_patchHarmony.Id));
  }

  [Test]
  public void RequirementGetAmount_ReturnsExactTierAmountsForRecallRequirements_AndVanillaForOthers()
  {
    _patchHarmony.CreateClassProcessor(typeof(RecallUpgradeTier_Patches)).Patch();

    var expected = new (int Quality, string First, int FirstAmt, string Second, int SecondAmt)[]
    {
      (1, "Bronze", 1, "SurtlingCore", 1),
      (2, "Bronze", 2, "SurtlingCore", 2),
      (3, "Bronze", 3, "SurtlingCore", 3),
      (4, "FlametalNew", 1, "Eitr", 1),
      (5, "FlametalNew", 2, "Eitr", 2),
      (6, "FlametalNew", 3, "Eitr", 3)
    };

    foreach (var (quality, first, firstAmt, second, secondAmt) in expected)
    {
      var reqs = RecallUpgradeTier_Patches.BuildRequirementsForQuality(quality);
      Assert.That(reqs.Length, Is.EqualTo(2));
      Assert.That(reqs[0].m_resItem.name, Is.EqualTo(first));
      Assert.That(reqs[0].GetAmount(quality), Is.EqualTo(firstAmt), $"Quality {quality} first ingredient");
      Assert.That(reqs[1].m_resItem.name, Is.EqualTo(second));
      Assert.That(reqs[1].GetAmount(quality), Is.EqualTo(secondAmt), $"Quality {quality} second ingredient");
    }

    // Unrelated requirement still uses vanilla GetAmount formula
    var vanilla = new Piece.Requirement { m_amount = 10, m_amountPerLevel = 5 };
    Assert.That(vanilla.GetAmount(1), Is.EqualTo(10));
    Assert.That(vanilla.GetAmount(2), Is.EqualTo(5));
    Assert.That(vanilla.GetAmount(3), Is.EqualTo(10));
  }

  [Test]
  public void IsRecallToolRecipe_MatchesPrefabOrLocalizedName_AndRejectsNullOrUnrelated()
  {
    Assert.That(RecallUpgradeTier_Patches.IsRecallToolRecipe(null), Is.False);

    var noItem = (Recipe)RuntimeHelpers.GetUninitializedObject(typeof(Recipe));
    Assert.That(RecallUpgradeTier_Patches.IsRecallToolRecipe(noItem), Is.False);

    var byPrefab = CreateRecipe(CreateItemPrefab(PrefabNames.VehicleRecallTool));
    Assert.That(RecallUpgradeTier_Patches.IsRecallToolRecipe(byPrefab), Is.True);

    var bySharedName = CreateRecipe(CreateItemPrefab("CustomAlias", "$valheim_vehicles_recall_tool"));
    Assert.That(RecallUpgradeTier_Patches.IsRecallToolRecipe(bySharedName), Is.True);

    var unrelated = CreateRecipe(CreateItemPrefab("SwordIron", "$item_sword_iron"));
    Assert.That(RecallUpgradeTier_Patches.IsRecallToolRecipe(unrelated), Is.False);
  }

  [Test]
  public void PrefixesAndPostfix_SwapRequirementsPerQuality_AndPreserveChargeOnUpgrade()
  {
    var toolRecipe = CreateRecipe(CreateItemPrefab(PrefabNames.VehicleRecallTool, "$valheim_vehicles_recall_tool"));
    var unrelatedRecipe = CreateRecipe(CreateItemPrefab("SwordIron", "$item_sword_iron"));
    var unrelatedReqs = new[] { new Piece.Requirement { m_amount = 7 } };
    unrelatedRecipe.m_resources = unrelatedReqs;

    // HaveRequirements_Prefix ignores unrelated recipe and swaps recall recipe
    RecallUpgradeTier_Patches.HaveRequirements_Prefix(unrelatedRecipe, 3);
    Assert.That(unrelatedRecipe.m_resources, Is.SameAs(unrelatedReqs));

    RecallUpgradeTier_Patches.HaveRequirements_Prefix(toolRecipe, 2);
    Assert.That(toolRecipe.m_resources[0].m_resItem.name, Is.EqualTo("Bronze"));
    Assert.That(toolRecipe.m_resources[0].m_amount, Is.EqualTo(2));
    Assert.That(toolRecipe.m_resources[1].m_resItem.name, Is.EqualTo("SurtlingCore"));
    Assert.That(toolRecipe.m_resources[1].m_amount, Is.EqualTo(2));

    // SetupRequirementList_Prefix handles null instance, switches 4 -> 1
    Assert.DoesNotThrow(() => RecallUpgradeTier_Patches.SetupRequirementList_Prefix(null!, 4));

    var gui = CreateInventoryGui();
    SetSelectedRecipe(gui, toolRecipe);
    RecallUpgradeTier_Patches.SetupRequirementList_Prefix(gui, 4);
    Assert.That(toolRecipe.m_resources[0].m_resItem.name, Is.EqualTo("FlametalNew"));
    Assert.That(toolRecipe.m_resources[0].m_amount, Is.EqualTo(1));
    Assert.That(toolRecipe.m_resources[1].m_resItem.name, Is.EqualTo("Eitr"));
    Assert.That(toolRecipe.m_resources[1].m_amount, Is.EqualTo(1));

    RecallUpgradeTier_Patches.SetupRequirementList_Prefix(gui, 1);
    Assert.That(toolRecipe.m_resources[0].m_resItem.name, Is.EqualTo("Bronze"));
    Assert.That(toolRecipe.m_resources[0].m_amount, Is.EqualTo(1));
    Assert.That(toolRecipe.m_resources[1].m_resItem.name, Is.EqualTo("SurtlingCore"));
    Assert.That(toolRecipe.m_resources[1].m_amount, Is.EqualTo(1));

    // DoCrafting_Prefix handles null / unrelated safely
    RecallUpgradeTier_Patches.DoCrafting_Prefix(null!, null!, out var nullState);
    Assert.That(nullState.IsUpgrade, Is.False);

    AccessTools.Field(typeof(InventoryGui), "m_craftRecipe")!.SetValue(gui, unrelatedRecipe);
    RecallUpgradeTier_Patches.DoCrafting_Prefix(gui, null!, out var unrelatedState);
    Assert.That(unrelatedState.IsUpgrade, Is.False);

    // Fresh craft (no upgrade item) targets quality 1
    AccessTools.Field(typeof(InventoryGui), "m_craftRecipe")!.SetValue(gui, toolRecipe);
    AccessTools.Field(typeof(InventoryGui), "m_craftUpgradeItem")!.SetValue(gui, null);
    RecallUpgradeTier_Patches.DoCrafting_Prefix(gui, null!, out var freshState);
    Assert.That(freshState.IsUpgrade, Is.False);
    Assert.That(toolRecipe.m_resources[0].m_resItem.name, Is.EqualTo("Bronze"));
    Assert.That(toolRecipe.m_resources[0].m_amount, Is.EqualTo(1));

    // Upgrade from quality 3 -> 4 simulates vanilla RemoveItem + AddItem replacement at the same grid slot
    var (player, inventory) = CreatePlayerWithInventory();
    var toolPrefab = toolRecipe.m_item.gameObject;
    var oldItem = CreateRecallItem(quality: 3, durability: 21f, dropPrefab: toolPrefab);
    RecallItemDataCodec.WriteChargeOnly(oldItem.m_customData, 42f, 200f);
    PlaceInInventory(inventory, oldItem, 2, 1);
    AccessTools.Field(typeof(InventoryGui), "m_craftUpgradeItem")!.SetValue(gui, oldItem);

    RecallUpgradeTier_Patches.DoCrafting_Prefix(gui, player, out var upgradeState);
    Assert.That(upgradeState.IsUpgrade, Is.True);
    Assert.That(upgradeState.PreviousCharge, Is.EqualTo(42f).Within(0.01f));
    Assert.That(upgradeState.GridPos, Is.EqualTo(new Vector2i(2, 1)));
    Assert.That(toolRecipe.m_resources[0].m_resItem.name, Is.EqualTo("FlametalNew"));
    Assert.That(toolRecipe.m_resources[0].m_amount, Is.EqualTo(1));

    // Vanilla removes oldItem and inserts a brand-new ItemData with empty m_customData and full durability
    inventory.RemoveItem(oldItem);
    var newItem = CreateRecallItem(quality: 4, durability: 100f, dropPrefab: toolPrefab);
    PlaceInInventory(inventory, newItem, 2, 1);

    RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, player, default);
    Assert.That(newItem.m_durability, Is.EqualTo(100f));

    RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, player, upgradeState);
    Assert.That(RecallItemDataCodec.Read(newItem.m_customData).StoredCharge, Is.EqualTo(42f).Within(0.01f));
    // At Q4 max capacity is 250f -> 42 / 250 * 100 = 16.8f
    Assert.That(newItem.m_durability, Is.EqualTo(16.8f).Within(0.1f));
  }

  [Test]
  public void DoCraftingPostfix_HandlesEdgeCasesAndMultipleRecallTools()
  {
    var toolPrefab = CreateItemPrefab(PrefabNames.VehicleRecallTool, "$valheim_vehicles_recall_tool");
    var toolRecipe = CreateRecipe(toolPrefab);
    var gui = CreateInventoryGui();
    AccessTools.Field(typeof(InventoryGui), "m_craftRecipe")!.SetValue(gui, toolRecipe);

    var (player, inventory) = CreatePlayerWithInventory();

    // Two recall tools in inventory: upgrade the lower-charged one at (1, 0), leave (3, 0) untouched
    var targetOld = CreateRecallItem(quality: 1, durability: 15f, dropPrefab: toolPrefab);
    RecallItemDataCodec.WriteChargeOnly(targetOld.m_customData, 15f, 100f);
    PlaceInInventory(inventory, targetOld, 1, 0);

    var otherTool = CreateRecallItem(quality: 2, durability: 90f, dropPrefab: toolPrefab);
    RecallItemDataCodec.WriteChargeOnly(otherTool.m_customData, 135f, 150f);
    PlaceInInventory(inventory, otherTool, 3, 0);

    AccessTools.Field(typeof(InventoryGui), "m_craftUpgradeItem")!.SetValue(gui, targetOld);
    RecallUpgradeTier_Patches.DoCrafting_Prefix(gui, player, out var state);

    // Null gui / null player / null inventory are safe no-ops
    Assert.DoesNotThrow(() => RecallUpgradeTier_Patches.DoCrafting_Postfix(null!, player, state));
    Assert.DoesNotThrow(() => RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, null!, state));

    var (noInvPlayer, _) = CreatePlayerWithInventory();
    AccessTools.Field(typeof(Humanoid), "m_inventory")!.SetValue(noInvPlayer, null);
    Assert.DoesNotThrow(() => RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, noInvPlayer, state));

    // Aborted craft (same item still in slot) does not overwrite durability
    RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, player, state);
    Assert.That(targetOld.m_durability, Is.EqualTo(15f));

    // Missing item at slot (e.g., broken by upgrader) is a safe no-op
    inventory.RemoveItem(targetOld);
    Assert.DoesNotThrow(() => RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, player, state));

    // Unrelated item placed at the same slot is not touched
    var unrelated = new ItemDrop.ItemData
    {
      m_quality = 1,
      m_durability = 100f,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_sword_iron", m_maxDurability = 100f }
    };
    PlaceInInventory(inventory, unrelated, 1, 0);
    RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, player, state);
    Assert.That(unrelated.m_durability, Is.EqualTo(100f));
    inventory.RemoveItem(unrelated);

    // Replaced recall tool at (1, 0) receives preserved charge; otherTool at (3, 0) is untouched
    var targetNew = CreateRecallItem(quality: 2, durability: 100f, dropPrefab: toolPrefab);
    PlaceInInventory(inventory, targetNew, 1, 0);
    RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, player, state);

    Assert.That(RecallItemDataCodec.Read(targetNew.m_customData).StoredCharge, Is.EqualTo(15f).Within(0.01f));
    // Q2 capacity is 150f -> 15 / 150 * 100 = 10f
    Assert.That(targetNew.m_durability, Is.EqualTo(10f).Within(0.1f));
    Assert.That(RecallItemDataCodec.Read(otherTool.m_customData).StoredCharge, Is.EqualTo(135f).Within(0.01f));
    Assert.That(otherTool.m_durability, Is.EqualTo(90f));

    // Empty (0 charge) tool stays empty after upgrade (no free refill)
    var emptyOld = CreateRecallItem(quality: 1, durability: 0f, dropPrefab: toolPrefab);
    PlaceInInventory(inventory, emptyOld, 0, 2);
    AccessTools.Field(typeof(InventoryGui), "m_craftUpgradeItem")!.SetValue(gui, emptyOld);
    RecallUpgradeTier_Patches.DoCrafting_Prefix(gui, player, out var emptyState);
    inventory.RemoveItem(emptyOld);
    var emptyNew = CreateRecallItem(quality: 2, durability: 100f, dropPrefab: toolPrefab);
    PlaceInInventory(inventory, emptyNew, 0, 2);
    RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, player, emptyState);

    Assert.That(RecallItemDataCodec.Read(emptyNew.m_customData).StoredCharge, Is.EqualTo(0f));
    Assert.That(emptyNew.m_durability, Is.EqualTo(0f));

    // Negative grid position is a safe no-op
    var invalidPosState = new RecallUpgradeTier_Patches.CraftUpgradeState(emptyOld, 10f, new Vector2i(-1, -1));
    Assert.DoesNotThrow(() => RecallUpgradeTier_Patches.DoCrafting_Postfix(gui, player, invalidPosState));
  }

  [Test]
  public void Cache_ReusesArray_AndInvalidatesOnConfigChange_ObjectDbChange_AndDestroyedPrefab()
  {
    var toolRecipe = CreateRecipe(CreateItemPrefab(PrefabNames.VehicleRecallTool, "$valheim_vehicles_recall_tool"));

    RecallUpgradeTier_Patches.ApplyRequirementsForQuality(toolRecipe, 2);
    var firstRef = toolRecipe.m_resources;
    Assert.That(firstRef[0].m_amount, Is.EqualTo(2));

    // Repeated call reuses exact cached array instance
    RecallUpgradeTier_Patches.ApplyRequirementsForQuality(toolRecipe, 2);
    Assert.That(toolRecipe.m_resources, Is.SameAs(firstRef));

    // Config change in PrefabRecipeConfig invalidates cache
    var tempPath = Path.Combine(Path.GetTempPath(), $"recall-tier-cache-{Guid.NewGuid():N}.cfg");
    try
    {
      var cfg = new ConfigFile(tempPath, false);
      new PrefabRecipeConfig().OnBindConfig(cfg);
      PrefabRecipeConfig.RecipeRequirementConfigs[PrefabNames.VehicleRecallTool].Value = "Bronze,12,false,1|SurtlingCore,1,false,1";
      RecallUpgradeTier_Patches.ApplyRequirementsForQuality(toolRecipe, 2);
      var afterConfigRef = toolRecipe.m_resources;
      Assert.That(afterConfigRef, Is.Not.SameAs(firstRef));
      Assert.That(afterConfigRef[0].m_amount, Is.EqualTo(13));

      // ObjectDB instance change invalidates cache
      SetObjectDbInstance(CreateObjectDb());
      RecallUpgradeTier_Patches.ApplyRequirementsForQuality(toolRecipe, 2);
      var afterDbRef = toolRecipe.m_resources;
      Assert.That(afterDbRef, Is.Not.SameAs(afterConfigRef));

      // Destroying cached ItemDrop (fake-null) invalidates cache and rebuilds
      UnityEngine.Object.Destroy(FakePrefabs["Bronze"]);
      var replacementBronze = CreateItemPrefab("Bronze", "$item_bronze");
      FakePrefabs["Bronze"] = replacementBronze;
      RecallUpgradeTier_Patches.ApplyRequirementsForQuality(toolRecipe, 2);
      Assert.That(toolRecipe.m_resources, Is.Not.SameAs(afterDbRef));
      Assert.That(toolRecipe.m_resources[0].m_resItem, Is.SameAs(replacementBronze.GetComponent<ItemDrop>()));

      // Missing ObjectDB yields empty result without crashing
      SetObjectDbInstance(null);
      Assert.That(RecallUpgradeTier_Patches.BuildRequirementsForQuality(2), Is.Empty);
    }
    finally
    {
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }

  [Test]
  public void BuildRequirementsForQuality_HonorsCustomPrefabRecipeConfigForBaseTier()
  {
    var tempPath = Path.Combine(Path.GetTempPath(), $"recall-tier-custom-{Guid.NewGuid():N}.cfg");
    try
    {
      var cfg = new ConfigFile(tempPath, false);
      new PrefabRecipeConfig().OnBindConfig(cfg);
      PrefabRecipeConfig.RecipeRequirementConfigs[PrefabNames.VehicleRecallTool].Value = "Bronze,3,true,2|SurtlingCore,2,false,1";

      var q1 = RecallUpgradeTier_Patches.BuildRequirementsForQuality(1);
      Assert.That(q1.Length, Is.EqualTo(2));
      Assert.That(q1[0].m_amount, Is.EqualTo(3));
      Assert.That(q1[0].m_recover, Is.True);
      Assert.That(q1[1].m_amount, Is.EqualTo(2));
      Assert.That(q1[1].m_recover, Is.False);

      var q3 = RecallUpgradeTier_Patches.BuildRequirementsForQuality(3);
      Assert.That(q3[0].m_amount, Is.EqualTo(7));
      Assert.That(q3[1].m_amount, Is.EqualTo(4));

      // Disabled custom recipe returns empty
      PrefabRecipeConfig.RecipeRequirementConfigs[PrefabNames.VehicleRecallTool].Value = "disabled";
      Assert.That(RecallUpgradeTier_Patches.BuildRequirementsForQuality(1), Is.Empty);

      // Single entry supports inline tier ranges for both 1-3 and 4-6
      PrefabRecipeConfig.RecipeRequirementConfigs[PrefabNames.VehicleRecallTool].Value =
        "1-3:Bronze,3,true,2|SurtlingCore,2,false,1;4-6:FlametalNew,4,true,2|Eitr,3,false,1";
      var q4 = RecallUpgradeTier_Patches.BuildRequirementsForQuality(4);
      Assert.That(q4.Length, Is.EqualTo(2));
      Assert.That(q4[0].m_resItem.name, Is.EqualTo("FlametalNew"));
      Assert.That(q4[0].m_amount, Is.EqualTo(4));
      Assert.That(q4[0].m_recover, Is.True);
      Assert.That(q4[1].m_resItem.name, Is.EqualTo("Eitr"));
      Assert.That(q4[1].m_amount, Is.EqualTo(3));

      var q6 = RecallUpgradeTier_Patches.BuildRequirementsForQuality(6);
      Assert.That(q6[0].m_amount, Is.EqualTo(8));
      Assert.That(q6[1].m_amount, Is.EqualTo(5));
    }
    finally
    {
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }

  [Test]
  public void RecallRepairBlock_CanRepair_Postfix_BlocksOnlyRecallToolWhenResultTrue()
  {
    var recallByShared = CreateRecallItem(quality: 1, durability: 25f, dropPrefab: null);
    var recallPrefab = CreateItemPrefab(PrefabNames.VehicleRecallTool, sharedName: "$other");
    var recallByPrefab = new ItemDrop.ItemData
    {
      m_dropPrefab = recallPrefab,
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$other" }
    };
    var bronzeItem = new ItemDrop.ItemData
    {
      m_dropPrefab = FakePrefabs["Bronze"],
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_bronze" }
    };

    var result = false;
    RecallRepairBlock_Patches.CanRepair_Postfix(recallByShared, ref result);
    Assert.That(result, Is.False);

    result = true;
    RecallRepairBlock_Patches.CanRepair_Postfix(bronzeItem, ref result);
    Assert.That(result, Is.True);

    result = true;
    RecallRepairBlock_Patches.CanRepair_Postfix(recallByShared, ref result);
    Assert.That(result, Is.False);

    result = true;
    RecallRepairBlock_Patches.CanRepair_Postfix(recallByPrefab, ref result);
    Assert.That(result, Is.False);
  }
}
