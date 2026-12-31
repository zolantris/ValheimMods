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
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using VehicleTools.Components;
using VehicleTools.Config;
using VehicleTools.Prefabs;
using Zolantris.ModUtils;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class VehicleRecallBeaconPrefabTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private static readonly Harmony StaticInitHarmony = new("test.vehicletools.recallbeaconprefab.staticinits");
  private static bool _staticInitsPatched;

  private static PrefabManager? _fakePrefabManager;
  private static readonly Dictionary<AssetBundle, Dictionary<string, GameObject>> BundleAssets = new(RefEq<AssetBundle>.Instance);
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly List<PieceConfig> AddedPieceConfigs = new();
  private static readonly Dictionary<string, Sprite> FakeSprites = new(StringComparer.Ordinal);
  private static bool _returnNullClone;

  private static readonly FieldInfo BundleField =
    typeof(LoadValheimVehicleAssets).GetField(
      nameof(LoadValheimVehicleAssets._bundle),
      BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

  private object? _prevBundle;
  private SpriteAtlas? _prevSprites;
  private ConfigEntry<bool>? _prevEnableTool;
  private Piece? _prevWoodFloor;

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static bool Skip() => false;

  private static bool GetPrefabManagerPrefix(ref PrefabManager? __result)
  {
    __result = _fakePrefabManager;
    return false;
  }

  private static bool AssetBundleLoadAssetPrefix(AssetBundle __instance, string __0, Type __1, ref UnityEngine.Object? __result)
  {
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
    if (_returnNullClone)
    {
      __result = null;
      return false;
    }

    __1.name = __0;
    __result = __1;
    return false;
  }

  private static bool AddPiecePrefix(CustomPiece __0, ref bool __result)
  {
    if (__0 != null) AddedPieces.Add(__0);
    __result = true;
    return false;
  }

  private static bool CustomPieceCtorPrefix(GameObject __0, bool __1, PieceConfig __2)
  {
    if (__2 != null) AddedPieceConfigs.Add(__2);
    return false;
  }

  private static bool GetPieceTableNamePrefix(ref string __result)
  {
    __result = "Hammer";
    return false;
  }

  private static bool SetCategoryNamePrefix(string __0, ref string __result)
  {
    __result = __0;
    return false;
  }

  private static bool SetWearNTearPrefix(GameObject __0, int __1, ref WearNTear? __result)
  {
    var wnt = (WearNTear)RuntimeHelpers.GetUninitializedObject(typeof(WearNTear));
    __result = wnt;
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
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleRecallBeaconPrefabTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(VehicleRecallBeaconPrefabTests), prefixName),
      transpiler: new HarmonyMethod(typeof(VehicleRecallBeaconPrefabTests), nameof(StripBody)));
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(VehicleRecallBeaconPrefabTests), nameof(Skip));
    if (typeof(PrefabManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PrefabManager).TypeInitializer, prefix: skip);
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harmony = new Harmony("test.vehicletools.recallbeaconprefab." + Guid.NewGuid().ToString("N"));

    BundleAssets.Clear();
    AddedPieces.Clear();
    AddedPieceConfigs.Clear();
    FakeSprites.Clear();
    _returnNullClone = false;
    VehicleRecallBeaconPrefab.ResetCachedPoints();

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _prevBundle = BundleField.GetValue(null);
    _prevSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevEnableTool = RecallConfig.EnableVehicleRecallTool;
    _prevWoodFloor = LoadValheimAssets.woodFloorPiece;

    AccessTools.PropertySetter(typeof(RecallConfig), nameof(RecallConfig.EnableVehicleRecallTool))?.Invoke(null, new object?[] { null });
    LoadValheimAssets.woodFloorPiece = null!;
    AssetBundleRegistry.Reset();

    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManagerPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefabPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.SetWearNTear)), nameof(SetWearNTearPrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixCollisionLayers)), nameof(Skip));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.HoistSnapPointsToPrefab), new[] { typeof(GameObject) }),
      nameof(Skip));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }),
      nameof(AddPiecePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)), nameof(GetPieceTableNamePrefix));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)), nameof(SetCategoryNamePrefix));
    PatchPrefix(
      typeof(CustomPiece).GetConstructor(new[] { typeof(GameObject), typeof(bool), typeof(PieceConfig) }),
      nameof(CustomPieceCtorPrefix));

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
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    VehicleRecallBeaconPrefab.UnsubscribeFromRecipeChanges();
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
    AssetBundleRegistry.Reset();
    VehicleRecallBeaconPrefab.ResetCachedPoints();
    BundleField.SetValue(null, _prevBundle);
    LoadValheimVehicleAssets.VehicleSprites = _prevSprites!;
    LoadValheimAssets.woodFloorPiece = _prevWoodFloor!;
    AccessTools.PropertySetter(typeof(RecallConfig), nameof(RecallConfig.EnableVehicleRecallTool))?.Invoke(null, new object?[] { _prevEnableTool });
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

  [Test]
  public void Register_CachesTeleportPointAndDisablesHandheldVisual()
  {
    var prefab = new GameObject("vehicle_recall_beacon");
    var tpGo = new GameObject(VehicleRecallBeaconPrefab.TeleportPointChildName);
    tpGo.transform.SetParent(prefab.transform, false);
    tpGo.transform.localPosition = new Vector3(0f, 1.029f, -1f);
    var rot180 = new Quaternion(0f, 1f, 0f, 0f);
    tpGo.transform.localRotation = rot180;

    var hpGo = new GameObject(VehicleRecallBeaconPrefab.HandheldPointChildName);
    hpGo.transform.SetParent(prefab.transform, false);
    var visualGo = new GameObject(VehicleRecallBeaconPrefab.HandheldVisualChildName);
    visualGo.transform.SetParent(hpGo.transform, false);
    visualGo.SetActive(true);

    var toolsBundle = CreateFakeBundle("vehicle_recall_beacon.prefab", prefab);
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);

    var woodFloorGo = new GameObject("wood_floor");
    var woodFloorPiece = (Piece)RuntimeHelpers.GetUninitializedObject(typeof(Piece));
    _harness.Registry.RegisterComponent(woodFloorGo, woodFloorPiece);
    woodFloorPiece.m_placeEffect = new EffectList();
    LoadValheimAssets.woodFloorPiece = woodFloorPiece;

    var atlas = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    FakeSprites["vehicle_recall_beacon"] = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    LoadValheimVehicleAssets.VehicleSprites = atlas;

    VehicleRecallBeaconPrefab.Register();

    Assert.That(AddedPieces.Count, Is.EqualTo(1));
    Assert.That(prefab.GetComponent<VehicleRecallBeaconComponent>(), Is.Not.Null);
    Assert.That(VehicleRecallBeaconPrefab.HasTeleportPoint, Is.True);
    Assert.That(VehicleRecallBeaconPrefab.TeleportPointLocalPosition, Is.EqualTo(new Vector3(0f, 1.029f, -1f)));
    Assert.That(Mathf.Abs(Quaternion.Dot(VehicleRecallBeaconPrefab.TeleportPointLocalRotation, rot180)), Is.EqualTo(1f).Within(1e-4f));
    Assert.That(visualGo.activeSelf, Is.False);

    Assert.That(AddedPieceConfigs.Count, Is.EqualTo(1));
    Assert.That(AddedPieceConfigs[0].Category, Is.EqualTo(VehicleHammerTableCategories.Tools));
    var reqs = AddedPieceConfigs[0].Requirements;
    Assert.That(reqs.Length, Is.EqualTo(2));
    Assert.That(reqs[0].Item, Is.EqualTo("Bronze"));
    Assert.That(reqs[0].Amount, Is.EqualTo(6));
    Assert.That(reqs[0].Recover, Is.True);
    Assert.That(reqs[1].Item, Is.EqualTo("SurtlingCore"));
    Assert.That(reqs[1].Amount, Is.EqualTo(2));
    Assert.That(reqs[1].Recover, Is.True);
  }

  [Test]
  public void Register_ResetsCachedPointsWhenTeleportPointMissing_AndHandlesEarlyExits()
  {
    // Disabled by config -> early return
    var tempPath = Path.Combine(Path.GetTempPath(), $"recall-beacon-{Guid.NewGuid():N}.cfg");
    try
    {
      var cfg = new ConfigFile(tempPath, false);
      AccessTools.PropertySetter(typeof(RecallConfig), nameof(RecallConfig.EnableVehicleRecallTool))
        ?.Invoke(null, new object?[] { cfg.Bind("Recall", "Enable", false) });
      VehicleRecallBeaconPrefab.Register();
      Assert.That(AddedPieces, Is.Empty);
    }
    finally
    {
      AccessTools.PropertySetter(typeof(RecallConfig), nameof(RecallConfig.EnableVehicleRecallTool))
        ?.Invoke(null, new object?[] { null });
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }

    // Missing bundle -> early return
    VehicleRecallBeaconPrefab.Register();
    Assert.That(AddedPieces, Is.Empty);

    // Null clone -> early return
    var barePrefab = new GameObject("vehicle_recall_beacon_bare");
    var bundle = CreateFakeBundle("vehicle_recall_beacon.prefab", barePrefab);
    BundleField.SetValue(null, bundle);
    _returnNullClone = true;
    VehicleRecallBeaconPrefab.Register();
    Assert.That(AddedPieces, Is.Empty);

    // Bare prefab without teleport_point resets cached points
    _returnNullClone = false;
    VehicleRecallBeaconPrefab.HasTeleportPoint = true;
    LoadValheimVehicleAssets.VehicleSprites = null!;
    VehicleRecallBeaconPrefab.Register();
    Assert.That(AddedPieces.Count, Is.EqualTo(1));
    Assert.That(VehicleRecallBeaconPrefab.HasTeleportPoint, Is.False);
    Assert.That(VehicleRecallBeaconPrefab.TeleportPointLocalPosition, Is.EqualTo(Vector3.zero));

    // Nested teleport_point under a rotated intermediate wrapper caches exact prefab-relative pose
    var nestedPrefab = new GameObject("vehicle_recall_beacon_nested");
    var wrapper = new GameObject("Wrapper");
    wrapper.transform.SetParent(nestedPrefab.transform, false);
    wrapper.transform.localPosition = new Vector3(1f, 0f, 0f);
    var rot90 = new Quaternion(0f, Mathf.Sin(45f * Mathf.Deg2Rad), 0f, Mathf.Cos(45f * Mathf.Deg2Rad));
    wrapper.transform.localRotation = rot90;
    var nestedTp = new GameObject(VehicleRecallBeaconPrefab.TeleportPointChildName);
    nestedTp.transform.SetParent(wrapper.transform, false);
    nestedTp.transform.localPosition = new Vector3(0f, 2.5f, -2f);
    nestedTp.transform.localRotation = Quaternion.identity;

    BundleField.SetValue(null, CreateFakeBundle("vehicle_recall_beacon.prefab", nestedPrefab));
    VehicleRecallBeaconPrefab.Register();
    Assert.That(VehicleRecallBeaconPrefab.HasTeleportPoint, Is.True);
    // (0, 2.5, -2) rotated +90Y => (-2, 2.5, 0) + (1, 0, 0) => (-1, 2.5, 0)
    Assert.That(VehicleRecallBeaconPrefab.TeleportPointLocalPosition.x, Is.EqualTo(-1f).Within(1e-3f));
    Assert.That(VehicleRecallBeaconPrefab.TeleportPointLocalPosition.y, Is.EqualTo(2.5f).Within(1e-3f));
    Assert.That(VehicleRecallBeaconPrefab.TeleportPointLocalPosition.z, Is.EqualTo(0f).Within(1e-3f));
    Assert.That(Mathf.Abs(Quaternion.Dot(VehicleRecallBeaconPrefab.TeleportPointLocalRotation, rot90)), Is.EqualTo(1f).Within(1e-3f));
  }

  [Test]
  public void Register_RespectsPrefabRecipeConfigOverridesAndToggleEvent()
  {
    var tempPath = Path.Combine(Path.GetTempPath(), $"recall-beacon-recipe-{Guid.NewGuid():N}.cfg");
    var updated = new List<(string Name, bool Enabled)>();
    PatchPrefix(
      AccessTools.Method(typeof(PrefabConfig), nameof(PrefabConfig.UpdatePrefabEnabled)),
      nameof(Skip));
    try
    {
      var cfg = new ConfigFile(tempPath, false);
      new PrefabRecipeConfig().OnBindConfig(cfg);
      PrefabRecipeConfig.RecipeRequirementConfigs[PrefabNames.VehicleRecallBeacon].Value = "Iron,4,false|Eitr,3,true";
      PrefabRecipeConfig.RecipeEnabledConfigs[PrefabNames.VehicleRecallBeacon].Value = false;

      var stub = new GameObject("vehicle_recall_beacon_cfg");
      AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", CreateFakeBundle("vehicle_recall_beacon.prefab", stub));

      VehicleRecallBeaconPrefab.Register();

      Assert.That(VehicleRecallBeaconPrefab.IsEnabled(), Is.False);
      Assert.That(AddedPieceConfigs.Count, Is.EqualTo(1));
      Assert.That(AddedPieceConfigs[0].Enabled, Is.False);
      Assert.That(AddedPieceConfigs[0].Requirements.Length, Is.EqualTo(2));
      Assert.That(AddedPieceConfigs[0].Requirements[0].Item, Is.EqualTo("Iron"));
      Assert.That(AddedPieceConfigs[0].Requirements[0].Amount, Is.EqualTo(4));
      Assert.That(AddedPieceConfigs[0].Requirements[0].Recover, Is.False);
      Assert.That(AddedPieceConfigs[0].Requirements[1].Item, Is.EqualTo("Eitr"));
      Assert.That(AddedPieceConfigs[0].Requirements[1].Amount, Is.EqualTo(3));
      Assert.That(AddedPieceConfigs[0].Requirements[1].Recover, Is.True);

      PrefabRecipeConfig.OnRecipeEnabledChanged += (name, enabled) => updated.Add((name, enabled));
      PrefabRecipeConfig.RecipeEnabledConfigs[PrefabNames.VehicleRecallBeacon].Value = true;
      Assert.That(VehicleRecallBeaconPrefab.IsEnabled(), Is.True);
      Assert.That(updated, Has.Count.EqualTo(1));

      // Ignore unrelated prefab changes
      PrefabRecipeConfig.RecipeEnabledConfigs[PrefabNames.VehicleRecallTool].Value = false;
      Assert.That(VehicleRecallBeaconPrefab.IsEnabled(), Is.True);
    }
    finally
    {
      VehicleRecallBeaconPrefab.UnsubscribeFromRecipeChanges();
      if (File.Exists(tempPath)) File.Delete(tempPath);
    }
  }
}
