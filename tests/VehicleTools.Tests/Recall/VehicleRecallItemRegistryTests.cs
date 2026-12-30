using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.U2D;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using VehicleTools.Config;
using VehicleTools.Prefabs;
using Zolantris.ModUtils;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class VehicleRecallItemRegistryTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private static readonly Harmony StaticInitHarmony = new("test.vehicletools.recallitem.staticinits");
  private static bool _staticInitsPatched;

  private static PrefabManager? _fakePrefabManager;
  private static ItemManager? _fakeItemManager;
  private static readonly Dictionary<AssetBundle, Dictionary<string, GameObject>> BundleAssets = new(RefEq<AssetBundle>.Instance);
  private static readonly List<(AssetBundle Bundle, string AssetName)> LoadAssetCalls = new();
  private static readonly List<(string PrefabName, GameObject Source)> CreateClonedPrefabCalls = new();
  private static readonly List<CustomItem> AddedItems = new();
  private static readonly List<ItemConfig> AddedItemConfigs = new();
  private static readonly Dictionary<string, Sprite> FakeSprites = new(StringComparer.Ordinal);
  private static bool _throwOnLoadAsset;
  private static bool _returnNullClone;

  private static readonly FieldInfo BundleField =
    typeof(LoadValheimVehicleAssets).GetField(
      nameof(LoadValheimVehicleAssets._bundle),
      BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

  private object? _prevBundle;
  private SpriteAtlas? _prevSprites;
  private ConfigEntry<bool>? _prevEnableTool;
  private ConfigEntry<int>? _prevMaxQuality;

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static void SetRecallConfigProp(string propName, object? value)
  {
    AccessTools.PropertySetter(typeof(RecallConfig), propName)?.Invoke(null, new[] { value });
  }

  private static bool Skip() => false;

  private static bool ItemDropAwakePrefix(ItemDrop __instance)
  {
    return false;
  }

  private static bool GetPrefabManagerPrefix(ref PrefabManager? __result)
  {
    __result = _fakePrefabManager;
    return false;
  }

  private static bool GetItemManagerPrefix(ref ItemManager? __result)
  {
    __result = _fakeItemManager;
    return false;
  }

  private static bool AssetBundleLoadAssetPrefix(AssetBundle __instance, string __0, Type __1, ref UnityEngine.Object? __result)
  {
    LoadAssetCalls.Add((__instance, __0));
    if (_throwOnLoadAsset)
    {
      throw new InvalidOperationException("Simulated bundle load failure");
    }

    if (BundleAssets.TryGetValue(__instance, out var assets) &&
        assets.TryGetValue(__0, out var go))
    {
      __result = go;
      return false;
    }

    __result = null;
    return false;
  }

  private static bool CreateClonedPrefabPrefix(string __0, GameObject __1, ref GameObject? __result)
  {
    CreateClonedPrefabCalls.Add((__0, __1));
    if (_returnNullClone)
    {
      __result = null;
      return false;
    }

    __1.name = __0;
    __result = __1;
    return false;
  }

  private static bool AddItemPrefix(CustomItem __0, ref bool __result)
  {
    if (__0 != null)
    {
      AddedItems.Add(__0);
    }

    __result = true;
    return false;
  }

  private static bool CustomItemCtorPrefix(CustomItem __instance, GameObject __0, bool __1, ItemConfig __2)
  {
    if (__2 != null)
    {
      AddedItemConfigs.Add(__2);
    }

    return false;
  }

  private static bool GetSpritePrefix(string __0, ref Sprite? __result)
  {
    __result = FakeSprites.TryGetValue(__0, out var sprite) ? sprite : null;
    return false;
  }

  private static IEnumerable<CodeInstruction> StripBody(
    IEnumerable<CodeInstruction> _,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }

    yield return new CodeInstruction(OpCodes.Ret);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleRecallItemRegistryTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleRecallItemRegistryTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleRecallItemRegistryTests), nameof(StripBody)));
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(VehicleRecallItemRegistryTests), nameof(Skip));
    if (typeof(PrefabManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PrefabManager).TypeInitializer, prefix: skip);
    if (typeof(ItemManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(ItemManager).TypeInitializer, prefix: skip);
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harmony = new Harmony("test.vehicletools.recallitem." + Guid.NewGuid().ToString("N"));

    BundleAssets.Clear();
    LoadAssetCalls.Clear();
    CreateClonedPrefabCalls.Clear();
    AddedItems.Clear();
    AddedItemConfigs.Clear();
    FakeSprites.Clear();
    _throwOnLoadAsset = false;
    _returnNullClone = false;

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakeItemManager = (ItemManager)RuntimeHelpers.GetUninitializedObject(typeof(ItemManager));

    _prevBundle = BundleField.GetValue(null);
    _prevSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevEnableTool = RecallConfig.EnableVehicleRecallTool;
    _prevMaxQuality = RecallConfig.MaxToolQuality;

    SetRecallConfigProp(nameof(RecallConfig.EnableVehicleRecallTool), null);
    SetRecallConfigProp(nameof(RecallConfig.MaxToolQuality), null);

    AssetBundleRegistry.Reset();

    PatchPrefix(AccessTools.Method(typeof(ItemDrop), "Awake"), nameof(ItemDropAwakePrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManagerPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ItemManager), nameof(ItemManager.Instance)), nameof(GetItemManagerPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefabPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(ItemManager), nameof(ItemManager.AddItem), new[] { typeof(CustomItem) }),
      nameof(AddItemPrefix));
    PatchPrefix(
      typeof(CustomItem).GetConstructor(new[] { typeof(GameObject), typeof(bool), typeof(ItemConfig) }),
      nameof(CustomItemCtorPrefix));

    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }

    PatchStrip(
      AccessTools.Method(typeof(AssetBundle), nameof(AssetBundle.LoadAsset), new[] { typeof(string), typeof(Type) }),
      nameof(AssetBundleLoadAssetPrefix));
    PatchStrip(
      AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }),
      nameof(GetSpritePrefix));
    var skipAwake = new HarmonyMethod(typeof(VehicleRecallItemRegistryTests), nameof(Skip));
    var nvAwake = AccessTools.Method(typeof(ZNetView), "Awake");
    if (nvAwake != null) _harmony.Patch(nvAwake, prefix: skipAwake);
    var zstAwake = AccessTools.Method(typeof(ZSyncTransform), "Awake");
    if (zstAwake != null) _harmony.Patch(zstAwake, prefix: skipAwake);
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    VehicleRecallItemRegistry.UnsubscribeFromRecipeChanges();
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
    AssetBundleRegistry.Reset();
    BundleField.SetValue(null, _prevBundle);
    LoadValheimVehicleAssets.VehicleSprites = _prevSprites!;
    SetRecallConfigProp(nameof(RecallConfig.EnableVehicleRecallTool), _prevEnableTool);
    SetRecallConfigProp(nameof(RecallConfig.MaxToolQuality), _prevMaxQuality);
    _harness.Dispose();
  }

  private static AssetBundle CreateFakeBundle(string assetName, GameObject asset)
  {
    var bundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    BundleAssets[bundle] = new Dictionary<string, GameObject>(StringComparer.Ordinal)
    {
      [assetName] = asset
    };
    return bundle;
  }

  private static GameObject CreateHandheldStub()
  {
    var go = new GameObject("vehicle_recall_beacon_handheld");
    var itemDrop = go.AddComponent<ItemDrop>();
    itemDrop.m_itemData = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData()
    };
    return go;
  }

  [Test]
  public void Register_LoadsFromToolsSplitBundle_AndConfiguresItemDrop()
  {
    var stub = CreateHandheldStub();
    var toolsBundle = CreateFakeBundle("vehicle_recall_beacon_handheld.prefab", stub);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);

    var atlas = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    var sprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    FakeSprites["vehicle_recall_beacon_handheld"] = sprite;
    LoadValheimVehicleAssets.VehicleSprites = atlas;

    VehicleRecallItemRegistry.Register();

    Assert.That(LoadAssetCalls.Count, Is.EqualTo(1));
    Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(toolsBundle));
    Assert.That(LoadAssetCalls[0].AssetName, Is.EqualTo("vehicle_recall_beacon_handheld.prefab"));
    Assert.That(CreateClonedPrefabCalls.Count, Is.EqualTo(1));
    Assert.That(CreateClonedPrefabCalls[0].PrefabName, Is.EqualTo(PrefabNames.VehicleRecallTool));
    Assert.That(AddedItems.Count, Is.EqualTo(1));

    var shared = stub.GetComponent<ItemDrop>().m_itemData.m_shared;
    Assert.That(shared.m_name, Is.EqualTo("$valheim_vehicles_recall_tool"));
    Assert.That(shared.m_description, Is.EqualTo("$valheim_vehicles_recall_tool_desc"));
    Assert.That(shared.m_itemType, Is.EqualTo(ItemDrop.ItemData.ItemType.Tool));
    Assert.That(shared.m_useDurability, Is.True);
    Assert.That(shared.m_maxDurability, Is.EqualTo(100f));
    Assert.That(shared.m_maxQuality, Is.EqualTo(6));
    Assert.That(shared.m_canBeReparied, Is.False);
    Assert.That(shared.m_icons, Is.Not.Null);
    Assert.That(shared.m_icons.Length, Is.EqualTo(1));
    Assert.That(shared.m_icons[0], Is.SameAs(sprite));

    Assert.That(AddedItemConfigs.Count, Is.EqualTo(1));
    var itemConfig = AddedItemConfigs[0];
    Assert.That(itemConfig.CraftingStation, Is.EqualTo("forge"));
    Assert.That(itemConfig.MinStationLevel, Is.EqualTo(1));
    Assert.That(itemConfig.Requirements.Length, Is.EqualTo(2));
    Assert.That(itemConfig.Requirements[0].Item, Is.EqualTo("Bronze"));
    Assert.That(itemConfig.Requirements[0].Amount, Is.EqualTo(1));
    Assert.That(itemConfig.Requirements[0].AmountPerLevel, Is.EqualTo(1));
    Assert.That(itemConfig.Requirements[1].Item, Is.EqualTo("SurtlingCore"));
    Assert.That(itemConfig.Requirements[1].Amount, Is.EqualTo(1));
    Assert.That(itemConfig.Requirements[1].AmountPerLevel, Is.EqualTo(1));
  }

  [Test]
  public void Register_RespectsPrefabRecipeConfigOverridesAndToggleEvent()
  {
    var tempPath = Path.Combine(Path.GetTempPath(), $"recall-item-cfg-{Guid.NewGuid():N}.cfg");
    CustomRecipe? fakeCustomRecipe = null;
    Recipe? fakeRecipe = null;
    try
    {
      var cfg = new ConfigFile(tempPath, false);
      new PrefabRecipeConfig().OnBindConfig(cfg);
      PrefabRecipeConfig.RecipeRequirementConfigs[PrefabNames.VehicleRecallTool].Value = "Bronze,14,false,7|SurtlingCore,4,true,2";
      PrefabRecipeConfig.RecipeEnabledConfigs[PrefabNames.VehicleRecallTool].Value = false;

      var stub = CreateHandheldStub();
      var toolsBundle = CreateFakeBundle("vehicle_recall_beacon_handheld.prefab", stub);
      AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);

      VehicleRecallItemRegistry.Register();

      Assert.That(VehicleRecallItemRegistry.IsEnabled(), Is.False);
      Assert.That(AddedItemConfigs.Count, Is.EqualTo(1));
      Assert.That(AddedItemConfigs[0].Enabled, Is.False);
      var reqs = AddedItemConfigs[0].Requirements;
      Assert.That(reqs.Length, Is.EqualTo(2));
      Assert.That(reqs[0].Item, Is.EqualTo("Bronze"));
      Assert.That(reqs[0].Amount, Is.EqualTo(14));
      Assert.That(reqs[0].Recover, Is.False);
      Assert.That(reqs[0].AmountPerLevel, Is.EqualTo(7));
      Assert.That(reqs[1].Item, Is.EqualTo("SurtlingCore"));
      Assert.That(reqs[1].Amount, Is.EqualTo(4));
      Assert.That(reqs[1].Recover, Is.True);
      Assert.That(reqs[1].AmountPerLevel, Is.EqualTo(2));

      fakeRecipe = (Recipe)RuntimeHelpers.GetUninitializedObject(typeof(Recipe));
      fakeRecipe.m_enabled = false;
      fakeCustomRecipe = (CustomRecipe)RuntimeHelpers.GetUninitializedObject(typeof(CustomRecipe));
      var recipeBackingField = AccessTools.Field(typeof(CustomRecipe), "<Recipe>k__BackingField")
                               ?? AccessTools.Field(typeof(CustomRecipe), "Recipe");
      if (recipeBackingField != null)
      {
        recipeBackingField.SetValue(fakeCustomRecipe, fakeRecipe);
      }
      else
      {
        AccessTools.PropertySetter(typeof(CustomRecipe), nameof(CustomRecipe.Recipe))?.Invoke(fakeCustomRecipe, new object?[] { fakeRecipe });
      }
      Assert.That(fakeCustomRecipe.Recipe, Is.SameAs(fakeRecipe));
      _harmony.Patch(
        AccessTools.Method(typeof(ItemManager), nameof(ItemManager.GetRecipe), new[] { typeof(string) }),
        prefix: new HarmonyMethod(typeof(VehicleRecallItemRegistryTests), nameof(GetRecipeNullPrefix)));

      // Ignore unrelated prefab changes
      PrefabRecipeConfig.RecipeEnabledConfigs[PrefabNames.VehicleRecallBeacon].Value = false;
      Assert.That(VehicleRecallItemRegistry.IsEnabled(), Is.False);

      // Re-enable target recipe without crashing when GetRecipe returns null
      PrefabRecipeConfig.RecipeEnabledConfigs[PrefabNames.VehicleRecallTool].Value = true;
      Assert.That(VehicleRecallItemRegistry.IsEnabled(), Is.True);

      _fakeReturnedRecipe = fakeCustomRecipe;
      PrefabRecipeConfig.RecipeEnabledConfigs[PrefabNames.VehicleRecallTool].Value = false;
      Assert.That(fakeRecipe.m_enabled, Is.False);
      PrefabRecipeConfig.RecipeEnabledConfigs[PrefabNames.VehicleRecallTool].Value = true;
      Assert.That(fakeRecipe.m_enabled, Is.True);
    }
    finally
    {
      _fakeReturnedRecipe = null;
      VehicleRecallItemRegistry.UnsubscribeFromRecipeChanges();
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }

  private static CustomRecipe? _fakeReturnedRecipe;

  private static bool GetRecipeNullPrefix(ref CustomRecipe? __result)
  {
    __result = _fakeReturnedRecipe;
    return false;
  }

  [Test]
  public void Register_FallsBackToLegacyToolOrBeaconSprite_WhenHandheldSpriteMissing()
  {
    var stub = CreateHandheldStub();
    var toolsBundle = CreateFakeBundle("vehicle_recall_beacon_handheld.prefab", stub);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);

    var atlas = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    var beaconSprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    FakeSprites["vehicle_recall_beacon"] = beaconSprite;
    LoadValheimVehicleAssets.VehicleSprites = atlas;

    VehicleRecallItemRegistry.Register();

    var shared = stub.GetComponent<ItemDrop>().m_itemData.m_shared;
    Assert.That(shared.m_icons, Is.Not.Null);
    Assert.That(shared.m_icons[0], Is.SameAs(beaconSprite));
  }

  [Test]
  public void Register_FallsBackToLegacyBundle_WhenSplitBundleMissing()
  {
    var stub = CreateHandheldStub();
    var legacyBundle = CreateFakeBundle("vehicle_recall_beacon_handheld.prefab", stub);
    BundleField.SetValue(null, legacyBundle);
    LoadValheimVehicleAssets.VehicleSprites = null!;

    VehicleRecallItemRegistry.Register();

    Assert.That(LoadAssetCalls.Count, Is.EqualTo(1));
    Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(legacyBundle));
    Assert.That(AddedItems.Count, Is.EqualTo(1));
  }

  [Test]
  public void Register_AddsItemDropWhenMissingOnStubPrefab()
  {
    var stub = new GameObject("vehicle_recall_beacon_handheld_no_itemdrop");
    var toolsBundle = CreateFakeBundle("vehicle_recall_beacon_handheld.prefab", stub);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);

    VehicleRecallItemRegistry.Register();

    Assert.That(stub.GetComponent<ItemDrop>(), Is.Not.Null);
    Assert.That(AddedItems.Count, Is.EqualTo(1));
  }

  [Test]
  public void Register_ReturnsEarly_WhenDisabledByConfig()
  {
    var tempPath = Path.Combine(Path.GetTempPath(), $"recall-test-{Guid.NewGuid():N}.cfg");
    try
    {
      var cfg = new ConfigFile(tempPath, false);
      SetRecallConfigProp(nameof(RecallConfig.EnableVehicleRecallTool), cfg.Bind("Recall", "Enable", false));

      VehicleRecallItemRegistry.Register();

      Assert.That(LoadAssetCalls, Is.Empty);
      Assert.That(AddedItems, Is.Empty);
    }
    finally
    {
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }

  [Test]
  public void Register_ReturnsSafely_WhenBundleLoadThrows()
  {
    var stub = CreateHandheldStub();
    var toolsBundle = CreateFakeBundle("vehicle_recall_beacon_handheld.prefab", stub);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);
    _throwOnLoadAsset = true;

    Assert.DoesNotThrow(() => VehicleRecallItemRegistry.Register());
    Assert.That(AddedItems, Is.Empty);
  }

  [Test]
  public void Register_ReturnsSafely_WhenCreateClonedPrefabReturnsNull()
  {
    var stub = CreateHandheldStub();
    var toolsBundle = CreateFakeBundle("vehicle_recall_beacon_handheld.prefab", stub);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);
    _returnNullClone = true;

    VehicleRecallItemRegistry.Register();

    Assert.That(CreateClonedPrefabCalls.Count, Is.EqualTo(1));
    Assert.That(AddedItems, Is.Empty);
  }
}
