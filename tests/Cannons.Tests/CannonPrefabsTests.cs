using System;
using System.Collections.Generic;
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
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Components;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests
{
  [SetUpFixture]
  public class JotunnManagerStaticCtorGuard
  {
    private static Harmony? _guardHarmony;

    [OneTimeSetUp]
    public void GuardJotunnManagerStaticConstructors()
    {
      if (_guardHarmony != null) return;
      _guardHarmony = new Harmony("com.valheimvehicles.tests.jotunn.cctor.guard");
      var skip = new HarmonyMethod(typeof(JotunnManagerStaticCtorGuard), nameof(SkipStaticCtor));
      TryPatch(_guardHarmony, typeof(PrefabManager).TypeInitializer, skip);
      TryPatch(_guardHarmony, typeof(ItemManager).TypeInitializer, skip);
      TryPatch(_guardHarmony, typeof(PieceManager).TypeInitializer, skip);
      TryPatch(_guardHarmony, typeof(GUIManager).TypeInitializer, skip);
    }

    private static void TryPatch(Harmony harmony, MethodBase? target, HarmonyMethod prefix)
    {
      if (target == null) return;
      try { harmony.Patch(target, prefix: prefix); }
      catch { /* already initialized or patched */ }
    }

    private static bool SkipStaticCtor() => false;
  }
}

namespace ValheimVehicles.Tests.Prefabs
{

[TestFixture]
[NonParallelizable]
public class CannonPrefabsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;

  private static readonly Dictionary<Collider, LayerMask> ColliderInclude = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Collider, LayerMask> ColliderExclude = new(RefEq<Collider>.Instance);
  private static readonly Dictionary<Rigidbody, LayerMask> BodyInclude = new(RefEq<Rigidbody>.Instance);
  private static readonly Dictionary<Rigidbody, LayerMask> BodyExclude = new(RefEq<Rigidbody>.Instance);
  private static readonly Dictionary<Rigidbody, float> BodyMass = new(RefEq<Rigidbody>.Instance);
  private static readonly Dictionary<string, GameObject> RegisteredPrefabs = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, GameObject> RegisteredItems = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, CustomPiece> RegisteredPieces = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, CustomRecipe> RegisteredRecipes = new(StringComparer.Ordinal);
  private static bool _returnNullAssets;
  private static bool _failAddItem;

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    ResetState();

    _tempConfigPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vv_cannon_prefabs_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false);
    CannonPrefabConfig.EnableCannons = cfg.Bind("Cannon", "EnableCannons", true);
    CannonPrefabConfig.CannonBallInventoryWeight = cfg.Bind("Cannon", "CannonBallInventoryWeight", 1f);
    CannonPrefabConfig.CannonHandHeld_ReloadTime = cfg.Bind("Cannon", "CannonHandHeld_ReloadTime", 3f);

    _harmony = new Harmony($"com.valheimvehicles.tests.cannonprefabs.{Guid.NewGuid():N}");

    // Collider / Rigidbody layer & mass properties
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Col_GetInclude));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Col_SetInclude));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Col_GetExclude));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Col_SetExclude));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(Rb_GetInclude));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.includeLayers)), nameof(Rb_SetInclude));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.excludeLayers)), nameof(Rb_GetExclude));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.excludeLayers)), nameof(Rb_SetExclude));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(Rb_GetMass));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(Rb_SetMass));

    // AssetBundle & SpriteAtlas (resolve AssetBundle via reflection so test project needs no extra module ref)
    var assetBundleType = AccessTools.TypeByName("UnityEngine.AssetBundle");
    if (assetBundleType != null)
    {
      PatchStrip(
        AccessTools.Method(assetBundleType, "LoadAsset", new[] { typeof(string), typeof(Type) }),
        nameof(AssetBundle_LoadAsset));
    }
    PatchStrip(
      AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }),
      nameof(SpriteAtlas_GetSprite));

    // Jotunn & registry integration boundaries — patch singleton static ctors before touching singleton types
    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(SkipMethod));
    PatchPrefix(typeof(ItemManager).TypeInitializer, nameof(SkipMethod));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(SkipMethod));
    PatchPrefix(typeof(GUIManager).TypeInitializer, nameof(SkipMethod));
    var bepUtilsType = AccessTools.TypeByName("Jotunn.Utils.BepInExUtils");
    if (bepUtilsType != null)
    {
      PatchAllOverloads(bepUtilsType, "GetPluginInfoFromAssembly", nameof(BepInExUtils_GetPluginInfo));
    }
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(SkipMethod));
      }
    }
    PatchAllOverloads(typeof(CustomItem), "ApplyItemConfig", nameof(SkipMethod));
    PatchAllOverloads(typeof(ItemConfig), "Apply", nameof(SkipMethod));
    PatchAllOverloads(typeof(PieceConfig), "Apply", nameof(SkipMethod));
    PatchAllOverloads(typeof(RecipeConfig), "GetRecipe", nameof(RecipeConfig_GetRecipe));
    PatchAllOverloads(typeof(CustomPiece), "ApplyPieceConfig", nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(SkipMethod));
    PatchAllOverloads(typeof(PieceManager), "AddPieceCategory", nameof(SkipMethod));

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakeItemManager = (ItemManager)RuntimeHelpers.GetUninitializedObject(typeof(ItemManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));

    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(PrefabManager_GetInstance));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(PrefabManager_CreateClonedPrefab));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.GetPrefab), new[] { typeof(string) }),
      nameof(PrefabManager_GetPrefab));

    PatchPrefix(AccessTools.PropertyGetter(typeof(ItemManager), nameof(ItemManager.Instance)), nameof(ItemManager_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(ItemManager), nameof(ItemManager.AddItem), new[] { typeof(CustomItem) }), nameof(ItemManager_AddItem));
    PatchPrefix(AccessTools.Method(typeof(ItemManager), nameof(ItemManager.AddRecipe), new[] { typeof(CustomRecipe) }), nameof(ItemManager_AddRecipe));
    PatchPrefix(AccessTools.Method(typeof(ItemManager), nameof(ItemManager.GetRecipe), new[] { typeof(string) }), nameof(ItemManager_GetRecipe));

    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(PieceManager_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPiece), new[] { typeof(string) }), nameof(PieceManager_GetPiece));

    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.HoistSnapPointsToPrefab), nameof(SkipMethod));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence), nameof(Helpers_AddNetView));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddTempNetView), nameof(Helpers_AddNetView));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), nameof(Helpers_AddPiece));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.SetWearNTear), nameof(Helpers_SetWearNTear));

    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), nameof(Registry_AddPiece));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPrefab), nameof(Registry_AddPrefab));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName), nameof(Registry_GetPieceTableName));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTable), nameof(Registry_GetPieceTable));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName), nameof(Registry_SetCategoryName));
    PatchAllOverloads(typeof(PrefabRecipeConfig), nameof(PrefabRecipeConfig.GetRequirements), nameof(Recipe_GetRequirements));

    // Skip component Awakes that require full Unity asset hierarchies
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZSyncTransform), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ItemDrop), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(Cannonball), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(AmmoController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(CannonHandHeldController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(TargetController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(TargetControlsInteractive), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(PowderBarrel), "Awake"), nameof(SkipMethod));

    var bundleField = typeof(LoadValheimVehicleAssets).GetField(nameof(LoadValheimVehicleAssets._bundle), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
    bundleField.SetValue(null, RuntimeHelpers.GetUninitializedObject(bundleField.FieldType));
    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ResetState();
    var bundleField = typeof(LoadValheimVehicleAssets).GetField(nameof(LoadValheimVehicleAssets._bundle), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
    bundleField.SetValue(null, null);
    LoadValheimVehicleAssets.VehicleSprites = null!;
    CannonController.CannonballSolidPrefab = null!;
    CannonController.CannonballExplosivePrefab = null!;
    CannonPrefabs.CannonballSolidProjectile = null!;
    CannonPrefabs.CannonballExplosiveProjectile = null!;
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonFixedTier1);
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonTurretTier1);
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonControlCenter);
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.PowderBarrel);
    if (System.IO.File.Exists(_tempConfigPath)) System.IO.File.Delete(_tempConfigPath);
    _unity.Dispose();
  }

  private static void ResetState()
  {
    ColliderInclude.Clear();
    ColliderExclude.Clear();
    BodyInclude.Clear();
    BodyExclude.Clear();
    BodyMass.Clear();
    RegisteredPrefabs.Clear();
    RegisteredItems.Clear();
    RegisteredPieces.Clear();
    RegisteredRecipes.Clear();
    _returnNullAssets = false;
    _failAddItem = false;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    if (target.DeclaringType != target.ReflectedType && target.DeclaringType != null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(CannonPrefabsTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string methodName, string prefixName)
  {
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
    {
      if (m.Name == methodName && !m.IsGenericMethod)
      {
        PatchPrefix(m, prefixName);
      }
    }
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(CannonPrefabsTests), prefixName),
      transpiler: new HarmonyMethod(typeof(CannonPrefabsTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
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

  private static bool SkipMethod() => false;

  private static bool Col_GetInclude(Collider __instance, ref LayerMask __result) { __result = ColliderInclude.TryGetValue(__instance, out var v) ? v : 0; return false; }
  private static bool Col_SetInclude(Collider __instance, LayerMask value) { ColliderInclude[__instance] = value; return false; }
  private static bool Col_GetExclude(Collider __instance, ref LayerMask __result) { __result = ColliderExclude.TryGetValue(__instance, out var v) ? v : 0; return false; }
  private static bool Col_SetExclude(Collider __instance, LayerMask value) { ColliderExclude[__instance] = value; return false; }
  private static bool Rb_GetInclude(Rigidbody __instance, ref LayerMask __result) { __result = BodyInclude.TryGetValue(__instance, out var v) ? v : 0; return false; }
  private static bool Rb_SetInclude(Rigidbody __instance, LayerMask value) { BodyInclude[__instance] = value; return false; }
  private static bool Rb_GetExclude(Rigidbody __instance, ref LayerMask __result) { __result = BodyExclude.TryGetValue(__instance, out var v) ? v : 0; return false; }
  private static bool Rb_SetExclude(Rigidbody __instance, LayerMask value) { BodyExclude[__instance] = value; return false; }
  private static bool Rb_GetMass(Rigidbody __instance, ref float __result) { __result = BodyMass.TryGetValue(__instance, out var v) ? v : 1f; return false; }
  private static bool Rb_SetMass(Rigidbody __instance, float value) { BodyMass[__instance] = value; return false; }

  private static GameObject CreateSimulatedAsset(string assetName)
  {
    var go = new GameObject(assetName) { layer = 0 };
    if (assetName is "cannon_ball_bronze" or "cannon_ball_blackmetal")
    {
      var rb = go.AddComponent<Rigidbody>();
      BodyInclude[rb] = 202769921;
      BodyExclude[rb] = 0;
      BodyMass[rb] = 26f;

      var colGo = new GameObject("cannonball_collider") { layer = 0 };
      colGo.transform.SetParent(go.transform, false);
      var sphere = colGo.AddComponent<SphereCollider>();
      ColliderInclude[sphere] = 202769921;
      ColliderExclude[sphere] = 0;
    }
    else if (assetName == "cannon_handheld")
    {
      var attach = new GameObject("attach");
      attach.transform.SetParent(go.transform, false);
      var child = new GameObject("cannon_handheld");
      child.transform.SetParent(attach.transform, false);
    }
    return go;
  }

  private static bool AssetBundle_LoadAsset(string name, Type type, ref UnityEngine.Object? __result)
  {
    __result = _returnNullAssets ? null : CreateSimulatedAsset(name);
    return false;
  }

  private static bool SpriteAtlas_GetSprite(string name, ref Sprite? __result)
  {
    __result = null;
    return false;
  }

  private static PrefabManager? _fakePrefabManager;
  private static ItemManager? _fakeItemManager;
  private static PieceManager? _fakePieceManager;

  private static readonly BepInEx.PluginInfo FakePluginInfo = CreateFakePluginInfo();

  private static BepInEx.PluginInfo CreateFakePluginInfo()
  {
    var info = (BepInEx.PluginInfo)RuntimeHelpers.GetUninitializedObject(typeof(BepInEx.PluginInfo));
    var metaProp = typeof(BepInEx.PluginInfo).GetProperty("Metadata", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    var metaField = typeof(BepInEx.PluginInfo).GetField("<Metadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
    var pluginMeta = new BepInEx.BepInPlugin("valheimvehicles.tests", "ValheimVehiclesTests", "1.0.0");
    if (metaField != null) metaField.SetValue(info, pluginMeta);
    else metaProp?.SetValue(info, pluginMeta);
    return info;
  }

  private static bool BepInExUtils_GetPluginInfo(ref BepInEx.PluginInfo __result)
  {
    __result = FakePluginInfo;
    return false;
  }

  private static bool RecipeConfig_GetRecipe(RecipeConfig __instance, ref Recipe __result)
  {
    var r = (Recipe)RuntimeHelpers.GetUninitializedObject(typeof(Recipe));
    r.name = __instance.Name;
    __result = r;
    return false;
  }

  private static bool PrefabManager_GetInstance(ref PrefabManager __result) { __result = _fakePrefabManager!; return false; }
  private static bool PrefabManager_CreateClonedPrefab(string __0, GameObject? __1, ref GameObject? __result)
  {
    if (__1 == null)
    {
      __result = null;
      return false;
    }
    __1.name = __0;
    __result = __1;
    return false;
  }
  private static bool PrefabManager_GetPrefab(string __0, ref GameObject? __result)
  {
    RegisteredPrefabs.TryGetValue(__0, out __result);
    return false;
  }

  private static bool ItemManager_GetInstance(ref ItemManager __result) { __result = _fakeItemManager!; return false; }
  private static bool ItemManager_AddItem(CustomItem __0, ref bool __result)
  {
    if (__0?.ItemPrefab != null)
    {
      RegisteredItems[__0.ItemPrefab.name] = __0.ItemPrefab;
    }
    __result = !_failAddItem;
    return false;
  }
  private static bool ItemManager_AddRecipe(CustomRecipe __0, ref bool __result)
  {
    if (__0?.Recipe != null)
    {
      RegisteredRecipes[__0.Recipe.name] = __0;
    }
    __result = true;
    return false;
  }
  private static bool ItemManager_GetRecipe(string __0, ref CustomRecipe? __result)
  {
    RegisteredRecipes.TryGetValue(__0, out __result);
    return false;
  }

  private static bool PieceManager_GetInstance(ref PieceManager __result) { __result = _fakePieceManager!; return false; }
  private static bool PieceManager_GetPiece(string __0, ref CustomPiece? __result)
  {
    RegisteredPieces.TryGetValue(__0, out __result);
    return false;
  }

  private static bool Helpers_AddNetView(GameObject __0, ref ZNetView __result)
  {
    __result = __0.AddComponent<ZNetView>();
    return false;
  }

  private static bool Helpers_AddPiece(string __0, GameObject __1, ref Piece __result)
  {
    var p = __1.AddComponent<Piece>();
    p.name = __0;
    __result = p;
    return false;
  }

  private static bool Helpers_SetWearNTear(GameObject __0, ref WearNTear __result)
  {
    __result = __0.AddComponent<WearNTear>();
    return false;
  }

  private static bool Registry_AddPiece(CustomPiece __0)
  {
    if (__0?.PiecePrefab != null)
    {
      RegisteredPieces[__0.PiecePrefab.name] = __0;
    }
    return false;
  }

  private static bool Registry_AddPrefab(GameObject __0)
  {
    RegisteredPrefabs[__0.name] = __0;
    return false;
  }

  private static bool Registry_GetPieceTableName(ref string __result) { __result = "_ValheimVehiclesPieceTable"; return false; }
  private static bool Registry_GetPieceTable(ref PieceTable? __result) { __result = null; return false; }
  private static bool Registry_SetCategoryName(string __0, ref string __result) { __result = __0; return false; }
  private static bool Recipe_GetRequirements(string __0, ref RequirementConfig[] __result) { __result = Array.Empty<RequirementConfig>(); return false; }

  [Test]
  public void ConfigureDroppedItemPhysics_SetsItemLayerAndClearsProjectileOverrides()
  {
    var prevItemLayer = LayerHelpers.ItemLayer;
    LayerHelpers.ItemLayer = 12;
    try
    {
      // Null guard
      Assert.DoesNotThrow(() => CannonPrefabs.ConfigureDroppedItemPhysics(null));

      var go = CreateSimulatedAsset("cannon_ball_bronze");
      var col = go.GetComponentInChildren<SphereCollider>(true)!;
      var rb = go.GetComponent<Rigidbody>()!;

      Assert.That(go.layer, Is.EqualTo(0));
      Assert.That(col.gameObject.layer, Is.EqualTo(0));
      Assert.That(col.includeLayers.value, Is.EqualTo(202769921));
      Assert.That(rb.includeLayers.value, Is.EqualTo(202769921));
      Assert.That(rb.mass, Is.EqualTo(26f));

      CannonPrefabs.ConfigureDroppedItemPhysics(go);

      Assert.That(go.layer, Is.EqualTo(12));
      Assert.That(col.gameObject.layer, Is.EqualTo(12));
      Assert.That(col.includeLayers.value, Is.EqualTo(0));
      Assert.That(col.excludeLayers.value, Is.EqualTo(0));
      Assert.That(rb.includeLayers.value, Is.EqualTo(0));
      Assert.That(rb.excludeLayers.value, Is.EqualTo(0));
      Assert.That(rb.mass, Is.EqualTo(1f));
    }
    finally
    {
      LayerHelpers.ItemLayer = prevItemLayer;
    }
  }

  [Test]
  public void OnRegister_ConfiguresBothCannonballItemDropsForItemLayerAndHandlesToggleAndErrors()
  {
    var prevItemLayer = LayerHelpers.ItemLayer;
    LayerHelpers.ItemLayer = 12;
    try
    {
      var prefabs = new CannonPrefabs();

      // Disabled config bails cleanly
      CannonPrefabConfig.EnableCannons.Value = false;
      prefabs.OnRegister();
      Assert.That(RegisteredItems, Is.Empty);

      // Enabled config registers all items, projectiles, and pieces
      CannonPrefabConfig.EnableCannons.Value = true;
      prefabs.OnRegister();

      Assert.That(RegisteredItems.ContainsKey(PrefabNames.CannonballSolid), Is.True);
      Assert.That(RegisteredItems.ContainsKey(PrefabNames.CannonballExplosive), Is.True);

      foreach (var itemName in new[] { PrefabNames.CannonballSolid, PrefabNames.CannonballExplosive })
      {
        var itemGo = RegisteredItems[itemName];
        Assert.That(itemGo.layer, Is.EqualTo(12), $"{itemName} root must be on item layer.");
        var col = itemGo.GetComponentInChildren<SphereCollider>(true)!;
        Assert.That(col.gameObject.layer, Is.EqualTo(12), $"{itemName} cannonball_collider must be on item layer.");
        Assert.That(col.includeLayers.value, Is.EqualTo(0), $"{itemName} collider must not retain projectile includeLayers.");
        var rb = itemGo.GetComponent<Rigidbody>()!;
        Assert.That(rb.includeLayers.value, Is.EqualTo(0), $"{itemName} rigidbody must not retain projectile includeLayers.");
        Assert.That(rb.mass, Is.EqualTo(1f));
      }

      // Exercise re-registering projectiles when already present & OnEnabledChange
      var solidProjMethod = typeof(CannonPrefabs).GetMethod("RegisterCannonballSolidProjectilePrefab", BindingFlags.Instance | BindingFlags.NonPublic)!;
      var explosiveProjMethod = typeof(CannonPrefabs).GetMethod("RegisterCannonballExplosiveProjectilePrefab", BindingFlags.Instance | BindingFlags.NonPublic)!;
      solidProjMethod.Invoke(prefabs, null);
      explosiveProjMethod.Invoke(prefabs, null);

      // OnEnabledChange toggles pieces and recipes
      var fakeRecipe = (CustomRecipe)RuntimeHelpers.GetUninitializedObject(typeof(CustomRecipe));
      var recipeField = typeof(CustomRecipe).GetField("<Recipe>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
      var recipeObj = (Recipe)RuntimeHelpers.GetUninitializedObject(typeof(Recipe));
      recipeField?.SetValue(fakeRecipe, recipeObj);
      RegisteredRecipes[PrefabNames.CannonballSolid] = fakeRecipe;
      CannonPrefabConfig.EnableCannons.Value = false;
      CannonPrefabs.OnEnabledChange();
      Assert.That(RegisteredPieces[PrefabNames.CannonFixedTier1].Piece.m_enabled, Is.False);
      Assert.That(recipeObj.m_enabled, Is.False);

      // Exercise turret & telescope prefab registration (turret is #if DEBUG in OnRegister, so remove any existing key first)
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonTurretTier1);
      var turretMethod = typeof(CannonPrefabs).GetMethod("RegisterCannonTurretPrefab", BindingFlags.Instance | BindingFlags.NonPublic);
      turretMethod?.Invoke(prefabs, null);
      Assert.That(RegisteredPieces.ContainsKey(PrefabNames.CannonTurretTier1), Is.True);

      var telescopeMethod = typeof(CannonPrefabs).GetMethod("RegisterTelescopeItemPrefab", BindingFlags.Instance | BindingFlags.NonPublic);
      telescopeMethod?.Invoke(prefabs, null);

      // Exercise AddItem failure logging + missing asset error guards
      CannonPrefabConfig.EnableCannons.Value = true;
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonFixedTier1);
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonTurretTier1);
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonControlCenter);
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.PowderBarrel);
      _failAddItem = true;
      prefabs.OnRegister();

      _returnNullAssets = true;
      _failAddItem = false;
      CannonPrefabs.CannonballSolidProjectile = null!;
      CannonPrefabs.CannonballExplosiveProjectile = null!;
      CannonController.CannonballSolidPrefab = null!;
      CannonController.CannonballExplosivePrefab = null!;
      RegisteredPrefabs.Clear();
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonFixedTier1);
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonTurretTier1);
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.CannonControlCenter);
      PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.PowderBarrel);

      // Missing-asset guards on methods that check null before touching prefab
      var nullSafeMethods = new[]
      {
        "RegisterCannonballSolidProjectilePrefab",
        "RegisterCannonballExplosiveProjectilePrefab",
        "RegisterCannonballSolidItemPrefab",
        "RegisterCannonballExplosiveItemPrefab",
        "RegisterCannonHandHeldPrefab",
        "RegisterTelescopeItemPrefab",
        "RegisterCannonAreaControllerTelescopePrefab",
        "RegisterPowderBarrelPrefab"
      };
      foreach (var mName in nullSafeMethods)
      {
        var m = typeof(CannonPrefabs).GetMethod(mName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.DoesNotThrow(() => m?.Invoke(prefabs, null), $"Expected {mName} to guard missing asset cleanly.");
      }

      // Exercise GetPath helper directly
      var getPath = typeof(CannonPrefabs).GetMethod("GetPath", BindingFlags.Static | BindingFlags.NonPublic);
      var parent = new GameObject("Root");
      var child = new GameObject("Child");
      child.transform.SetParent(parent.transform, false);
      Assert.That(getPath?.Invoke(null, new object[] { child.transform }), Is.EqualTo("Root/Child"));
    }
    finally
    {
      LayerHelpers.ItemLayer = prevItemLayer;
    }
  }
}
}
