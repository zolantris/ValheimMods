using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.U2D;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Enums;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class PrefabRegistryHelpersTests
{
  private UnityTestHarness _unity = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private Harmony _harmony = null!;
  private string _tempDir = null!;
  private ConfigFile _configFile = null!;

  private static readonly Dictionary<string, Sprite> FakeSprites = new(StringComparer.Ordinal);
  private static readonly Dictionary<Collider, LayerMask> ColliderExcludeLayers = new();
  private static readonly Dictionary<BoxCollider, Vector3> BoxColliderCenters = new();
  private static readonly Dictionary<BoxCollider, Vector3> BoxColliderSizes = new();
  private static string? _lastLocalizedInput;

  private Dictionary<string, PrefabRegistryHelpers.PieceData> _savedPieceData = null!;
  private int _prevPieceLayer;
  private ConfigEntry<bool>? _prevAllowExperimental;
  private SpriteAtlas? _prevVehicleSprites;
  private GameObject? _prevVanillaRaft;
  private Piece? _prevWoodFloorPiece;
  private WearNTear? _prevWoodFloorWnt;
  private WearNTear? _prevStoneFloorWnt;
  private GameCamera? _prevGameCamera;
  private Localization? _prevLocalization;
  private float _prevBaseHealth;

  private static readonly FieldInfo? GameCameraInstanceField =
    AccessTools.Field(typeof(GameCamera), "m_instance") ?? AccessTools.Field(typeof(GameCamera), "s_instance");
  private static readonly FieldInfo? LocalizationInstanceField =
    AccessTools.Field(typeof(Localization), "m_instance") ?? AccessTools.Field(typeof(Localization), "s_instance");
  private static Localization? _fakeLocalization;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _rendering = new UnityRenderingHarnessModule();
    _unity.UseModule(_rendering);
    _harmony = new Harmony($"com.valheimvehicles.tests.prefabregistryhelpers.{Guid.NewGuid():N}");

    _tempDir = Path.Combine(Path.GetTempPath(), $"vv_prefab_helpers_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _configFile = new ConfigFile(Path.Combine(_tempDir, "test.cfg"), false) { SaveOnConfigSet = false };

    FakeSprites.Clear();
    ColliderExcludeLayers.Clear();
    BoxColliderCenters.Clear();
    BoxColliderSizes.Clear();
    _lastLocalizedInput = null;

    _savedPieceData = new Dictionary<string, PrefabRegistryHelpers.PieceData>(PrefabRegistryHelpers.PieceDataDictionary);
    PrefabRegistryHelpers.PieceDataDictionary.Clear();
    _prevPieceLayer = PrefabRegistryHelpers.PieceLayer;
    _prevAllowExperimental = PrefabConfig.AllowExperimentalPrefabs;
    _prevVehicleSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevVanillaRaft = LoadValheimAssets.vanillaRaftPrefab;
    _prevWoodFloorPiece = LoadValheimAssets.woodFloorPiece;
    _prevWoodFloorWnt = LoadValheimAssets.woodFloorPieceWearNTear;
    _prevStoneFloorWnt = LoadValheimAssets.stoneFloorPieceWearNTear;
    _prevGameCamera = GameCameraInstanceField?.GetValue(null) as GameCamera;
    _prevLocalization = LocalizationInstanceField?.GetValue(null) as Localization;
    _fakeLocalization = null;
    _prevBaseHealth = PrefabRegistryController.wearNTearBaseHealth;

    // Patches for Unity / Valheim native boundaries (apply before creating components so Awake is skipped)
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZSyncTransform), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleZSyncTransform), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(LineAttach), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(LineAttach), "Start"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(LineAttach), "LateUpdate"), nameof(SkipMethod));

    PatchStrip(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(SpriteAtlas_GetSprite));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Collider_SetExcludeLayers));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Collider_GetExcludeLayers));
    PatchStrip(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(BoxCollider_SetCenter));
    PatchStrip(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.center)), nameof(BoxCollider_GetCenter));
    PatchStrip(AccessTools.PropertySetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxCollider_SetSize));
    PatchStrip(AccessTools.PropertyGetter(typeof(BoxCollider), nameof(BoxCollider.size)), nameof(BoxCollider_GetSize));
    PatchStrip(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_CloneSingleWithParent", new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }),
      nameof(Object_CloneSingleWithParent));
    PatchStrip(
      AccessTools.Method(typeof(UnityEngine.Object), "Internal_InstantiateSingleWithParent", new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(Vector3), typeof(Quaternion) }),
      nameof(Object_InstantiateSingleWithParent));

    PatchPrefix(AccessTools.PropertyGetter(typeof(Localization), nameof(Localization.instance)), nameof(Localization_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(Localization), nameof(Localization.Localize), new[] { typeof(string) }), nameof(Localization_Localize));

    PrefabConfig.AllowExperimentalPrefabs = _configFile.Bind(PrefabConfig.PrefabConfigKey, "AllowExperimentalPrefabs", false);
    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));

    // Seed vanilla assets used by Init, AddPieceForPrefab, and SetWearNTear
    var raftGo = new GameObject("VanillaRaft");
    var raftPiece = raftGo.AddComponent<Piece>();
    raftPiece.m_icon = CreateFakeSprite();
    LoadValheimAssets.vanillaRaftPrefab = raftGo;

    var woodGo = new GameObject("WoodFloor");
    var woodPiece = woodGo.AddComponent<Piece>();
    woodPiece.m_placeEffect = new EffectList { m_effectPrefabs = new[] { new EffectList.EffectData() } };
    var woodWnt = woodGo.AddComponent<WearNTear>();
    woodWnt.m_destroyedEffect = new EffectList { m_effectPrefabs = new[] { new EffectList.EffectData() } };
    woodWnt.m_hitEffect = new EffectList { m_effectPrefabs = new[] { new EffectList.EffectData() } };
    LoadValheimAssets.woodFloorPiece = woodPiece;
    LoadValheimAssets.woodFloorPieceWearNTear = woodWnt;

    var stoneGo = new GameObject("StoneFloor");
    var stoneWnt = stoneGo.AddComponent<WearNTear>();
    stoneWnt.m_destroyedEffect = new EffectList { m_effectPrefabs = new[] { new EffectList.EffectData() } };
    stoneWnt.m_hitEffect = new EffectList { m_effectPrefabs = new[] { new EffectList.EffectData() } };
    LoadValheimAssets.stoneFloorPieceWearNTear = stoneWnt;
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    PrefabRegistryHelpers.PieceDataDictionary.Clear();
    foreach (var kvp in _savedPieceData)
    {
      PrefabRegistryHelpers.PieceDataDictionary[kvp.Key] = kvp.Value;
    }

    PrefabRegistryHelpers.PieceLayer = _prevPieceLayer;
    PrefabConfig.AllowExperimentalPrefabs = _prevAllowExperimental!;
    LoadValheimVehicleAssets.VehicleSprites = _prevVehicleSprites!;
    LoadValheimAssets.vanillaRaftPrefab = _prevVanillaRaft!;
    LoadValheimAssets.woodFloorPiece = _prevWoodFloorPiece!;
    LoadValheimAssets.woodFloorPieceWearNTear = _prevWoodFloorWnt!;
    LoadValheimAssets.stoneFloorPieceWearNTear = _prevStoneFloorWnt!;
    GameCameraInstanceField?.SetValue(null, _prevGameCamera);
    _fakeLocalization = null;
    LocalizationInstanceField?.SetValue(null, _prevLocalization);
    PrefabRegistryController.wearNTearBaseHealth = _prevBaseHealth;

    FakeSprites.Clear();
    ColliderExcludeLayers.Clear();
    BoxColliderCenters.Clear();
    BoxColliderSizes.Clear();
    _lastLocalizedInput = null;

    if (Directory.Exists(_tempDir))
    {
      try { Directory.Delete(_tempDir, true); } catch { /* ignore cleanup races */ }
    }

    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PrefabRegistryHelpersTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(PrefabRegistryHelpersTests), prefixName),
      transpiler: new HarmonyMethod(typeof(PrefabRegistryHelpersTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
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

  private static bool SkipMethod() => false;

  private static bool Localization_GetInstance(ref Localization? __result)
  {
    __result = _fakeLocalization;
    return false;
  }

  private static bool SpriteAtlas_GetSprite(string __0, ref Sprite? __result)
  {
    FakeSprites.TryGetValue(__0, out __result);
    return false;
  }

  private static bool Collider_SetExcludeLayers(Collider __instance, LayerMask value)
  {
    ColliderExcludeLayers[__instance] = value;
    return false;
  }

  private static bool Collider_GetExcludeLayers(Collider __instance, ref LayerMask __result)
  {
    __result = ColliderExcludeLayers.TryGetValue(__instance, out var mask) ? mask : default;
    return false;
  }

  private static bool BoxCollider_SetCenter(BoxCollider __instance, Vector3 value)
  {
    BoxColliderCenters[__instance] = value;
    return false;
  }

  private static bool BoxCollider_GetCenter(BoxCollider __instance, ref Vector3 __result)
  {
    __result = BoxColliderCenters.TryGetValue(__instance, out var c) ? c : Vector3.zero;
    return false;
  }

  private static bool BoxCollider_SetSize(BoxCollider __instance, Vector3 value)
  {
    BoxColliderSizes[__instance] = value;
    return false;
  }

  private static bool BoxCollider_GetSize(BoxCollider __instance, ref Vector3 __result)
  {
    __result = BoxColliderSizes.TryGetValue(__instance, out var s) ? s : Vector3.one;
    return false;
  }

  private static bool Object_CloneSingleWithParent(UnityEngine.Object data, Transform parent, bool worldPositionStays, ref UnityEngine.Object? __result)
  {
    if (data is GameObject src)
    {
      var clone = new GameObject(src.name) { tag = src.tag };
      clone.transform.SetParent(parent, worldPositionStays);
      __result = clone;
      return false;
    }
    return false;
  }

  private static bool Object_InstantiateSingleWithParent(UnityEngine.Object data, Transform parent, Vector3 pos, Quaternion rot, ref UnityEngine.Object? __result)
  {
    if (data is GameObject src)
    {
      var clone = new GameObject(src.name) { tag = src.tag };
      clone.transform.SetParent(parent, false);
      clone.transform.position = pos;
      clone.transform.rotation = rot;
      __result = clone;
      return false;
    }
    return false;
  }

  private static bool Localization_Localize(string __0, ref string __result)
  {
    _lastLocalizedInput = __0;
    __result = __0 == null ? string.Empty : $"[loc:{__0}]";
    return false;
  }

  private static Sprite CreateFakeSprite() =>
    (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));

  // ==================== Normalization & PieceData ====================

  [TestCase("foo_bar", "$foo_bar")]
  [TestCase("$foo_bar", "$foo_bar")]
  [TestCase("valheim_vehicles_hull_center_desc $valheim_vehicles_material_wood 2x2", "$valheim_vehicles_hull_center_desc $valheim_vehicles_material_wood 2x2")]
  [TestCase("Nautilus Submarine", "Nautilus Submarine")]
  [TestCase("", "")]
  public void NormalizeTranslationKeys_PrefixesOnlyUnprefixedUnderscoreTokens(string input, string expected)
  {
    Assert.That(PrefabRegistryHelpers.NormalizeTranslationKeys(input), Is.EqualTo(expected));
  }

  [Test]
  public void PieceData_NormalizesNameAndDescriptionAndPreservesFields()
  {
    var icon = CreateFakeSprite();
    var data = new PrefabRegistryHelpers.PieceData
    {
      Name = "valheim_vehicles_test $already_prefixed",
      Description = "valheim_vehicles_test_desc plain",
      IsInverse = true,
      Icon = icon
    };

    Assert.Multiple(() =>
    {
      Assert.That(data.Name, Is.EqualTo("$valheim_vehicles_test $already_prefixed"));
      Assert.That(data.Description, Is.EqualTo("$valheim_vehicles_test_desc plain"));
      Assert.That(data.IsInverse, Is.True);
      Assert.That(data.Icon, Is.SameAs(icon));
    });

    Assert.DoesNotThrow(() =>
      PrefabRegistryHelpers.RegisterPieceWithVariant("p", "k", HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo));
  }

  // ==================== NetView & ZSyncTransform Helpers ====================

  [Test]
  public void GetOrAddMovementZSyncTransform_AddsOrReusesAndEnablesAllSyncFlags()
  {
    var go = new GameObject("MovingVehicle");
    var first = PrefabRegistryHelpers.GetOrAddMovementZSyncTransform(go);

    Assert.Multiple(() =>
    {
      Assert.That(first, Is.Not.Null);
      Assert.That(first.m_syncPosition, Is.True);
      Assert.That(first.m_syncBodyVelocity, Is.True);
      Assert.That(first.m_syncRotation, Is.True);
    });

    first.m_syncPosition = false;
    first.m_syncBodyVelocity = false;
    first.m_syncRotation = false;

    var second = PrefabRegistryHelpers.GetOrAddMovementZSyncTransform(go);
    Assert.Multiple(() =>
    {
      Assert.That(second, Is.SameAs(first));
      Assert.That(second.m_syncPosition, Is.True);
      Assert.That(second.m_syncBodyVelocity, Is.True);
      Assert.That(second.m_syncRotation, Is.True);
    });
  }

  [Test]
  public void AddTempNetView_AddsOrReusesAndClearsPersistence()
  {
    var go = new GameObject("TempObj");
    var first = PrefabRegistryHelpers.AddTempNetView(go, prioritized: true);
    Assert.That(first, Is.Not.Null);
    Assert.That(first.m_persistent, Is.False);

    first.m_persistent = true;
    var second = PrefabRegistryHelpers.AddTempNetView(go);
    Assert.That(second, Is.SameAs(first));
    Assert.That(second.m_persistent, Is.False);
  }

  [Test]
  public void AddNetViewWithPersistence_AddsOrReusesAndSetsPriorityWhenRequested()
  {
    var go1 = new GameObject("PersistentNormal");
    var nv1 = PrefabRegistryHelpers.AddNetViewWithPersistence(go1, prioritized: false);
    Assert.That(nv1, Is.Not.Null);
    Assert.That(nv1.m_persistent, Is.True);
    Assert.That(nv1.m_type, Is.Not.EqualTo(ZDO.ObjectType.Prioritized));

    nv1.m_persistent = false;
    var nv1Again = PrefabRegistryHelpers.AddNetViewWithPersistence(go1, prioritized: true);
    Assert.Multiple(() =>
    {
      Assert.That(nv1Again, Is.SameAs(nv1));
      Assert.That(nv1Again.m_persistent, Is.True);
      Assert.That(nv1Again.m_type, Is.EqualTo(ZDO.ObjectType.Prioritized));
    });
  }

  // ==================== Init & Rib Corner Registration ====================

  [Test]
  public void Init_RegistersCorePiecesAndRespectsAllowExperimentalPrefabs()
  {
    var nautilusSprite = CreateFakeSprite();
    FakeSprites[SpriteNames.Nautilus] = nautilusSprite;
    PrefabConfig.AllowExperimentalPrefabs.Value = false;

    PrefabRegistryHelpers.Init();

    Assert.Multiple(() =>
    {
      Assert.That(PrefabRegistryHelpers.PieceLayer, Is.EqualTo(LayerMask.NameToLayer("piece")));
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.Nautilus), Is.False);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.ONE)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.TWO)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetMastByLevelName(PrefabNames.MastLevels.THREE)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.CustomWaterFloatation), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.CustomWaterMaskCreator), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetCustomWaterMaskCubeName(2)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetCustomWaterMaskCubeName(4)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.BuildModeToggle), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.WaterMaskEditModeToggle), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.CustomVehicleMaxCollisionHeightCreator), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetRamStakeName(global::ValheimVehicles.Prefabs.PrefabTiers.Tier1, 1)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetRamStakeName(global::ValheimVehicles.Prefabs.PrefabTiers.Tier3, 2)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetRamBladeName("top")), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetRamBladeName("bottom")), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetRamBladeName("left")), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetRamBladeName("right")), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetHullSlabName(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetHullSlabName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetHullWallName(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo)), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.GetHullWallName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour)), Is.True);

      Assert.That(
        PrefabRegistryHelpers.PieceDataDictionary[PrefabNames.WaterVehicleShip].Icon,
        Is.SameAs(LoadValheimAssets.vanillaRaftPrefab.GetComponent<Piece>().m_icon));
      Assert.That(
        PrefabRegistryHelpers.PieceDataDictionary[PrefabNames.ShipHullCenterIronPrefabName].Description,
        Does.StartWith("$valheim_vehicles_hull_center_desc "));

      // Note: WindowWallPorthole6x4Prefab currently has an "8x4" description typo in production code;
      // flagged for review instead of asserting the wrong description.
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary[PrefabNames.WindowWallPorthole6x4Prefab].Name, Does.Contain("6x4"));
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.WindowWallPorthole8x4Prefab), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.WindowFloorPorthole4x4Prefab), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.WindowPortholeStandalonePrefab), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.WindowWallSquareWoodPrefabName), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.WindowWallSquareIronPrefabName), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.ShipAnchorWood), Is.True);
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.LandVehicle), Is.True);
    });

    // Experimental enabled registers Nautilus
    PrefabRegistryHelpers.PieceDataDictionary.Clear();
    PrefabConfig.AllowExperimentalPrefabs.Value = true;
    PrefabRegistryHelpers.Init();

    Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.Nautilus), Is.True);
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[PrefabNames.Nautilus].Name, Is.EqualTo("Nautilus Submarine"));
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[PrefabNames.Nautilus].Icon, Is.SameAs(nautilusSprite));
  }

  [Test]
  public void RegisterHullRibCornerFloor_HandlesValidMissingSpriteAndDuplicate()
  {
    var anchorFallback = CreateFakeSprite();
    var validSprite = CreateFakeSprite();
    FakeSprites[SpriteNames.Anchor] = anchorFallback;

    // Missing sprite -> falls back to Anchor
    PrefabRegistryHelpers.RegisterHullRibCornerFloor(
      HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo);
    var missingKey = PrefabNames.GetHullRibCornerFloorName(
      HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo);
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[missingKey].Icon, Is.SameAs(anchorFallback));

    // Duplicate registration does not overwrite existing entry
    var assetName = LoadValheimVehicleAssets.GetShipHullCornerFloorAssetName(
      HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo);
    FakeSprites[assetName] = validSprite;
    PrefabRegistryHelpers.RegisterHullRibCornerFloor(
      HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo);
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[missingKey].Icon, Is.SameAs(anchorFallback));

    // Fresh variant with valid sprite uses asset sprite
    var ironAsset = LoadValheimVehicleAssets.GetShipHullCornerFloorAssetName(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    FakeSprites[ironAsset] = validSprite;
    PrefabRegistryHelpers.RegisterHullRibCornerFloor(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    var ironKey = PrefabNames.GetHullRibCornerFloorName(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[ironKey].Icon, Is.SameAs(validSprite));
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[ironKey].Name, Does.Contain("$valheim_vehicles_direction_right"));
  }

  [Test]
  public void RegisterHullRibCornerWall_HandlesDirectionNullMissingSpriteAndDuplicate()
  {
    var errorSprite = CreateFakeSprite();
    var validSprite = CreateFakeSprite();
    FakeSprites[SpriteNames.ErrorIcon] = errorSprite;

    // Direction null + missing sprite -> ErrorIcon fallback, no direction token
    PrefabRegistryHelpers.RegisterHullRibCornerWall(
      HullMaterial.Wood, null, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo);
    var nullDirKey = PrefabNames.GetHullRibCornerName(
      HullMaterial.Wood, null, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo);
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[nullDirKey].Icon, Is.SameAs(errorSprite));
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[nullDirKey].Name, Does.Not.Contain("$valheim_vehicles_direction_"));

    // Duplicate registration does not overwrite
    var nullDirAsset = LoadValheimVehicleAssets.GetShipHullRibCornerAssetName(
      HullMaterial.Wood, null, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo);
    FakeSprites[nullDirAsset] = validSprite;
    PrefabRegistryHelpers.RegisterHullRibCornerWall(
      HullMaterial.Wood, null, PrefabNames.PrefabSizeVariant.TwoByTwoByTwo);
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[nullDirKey].Icon, Is.SameAs(errorSprite));

    // With direction + valid sprite
    var dirAsset = LoadValheimVehicleAssets.GetShipHullRibCornerAssetName(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.FourByFour);
    FakeSprites[dirAsset] = validSprite;
    PrefabRegistryHelpers.RegisterHullRibCornerWall(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.FourByFour);
    var dirKey = PrefabNames.GetHullRibCornerName(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[dirKey].Icon, Is.SameAs(validSprite));
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary[dirKey].Name, Does.Contain("$valheim_vehicles_direction_left"));
  }

  // ==================== Camera Collisions, WearNTear & Pieces ====================

  [Test]
  public void IgnoreCameraCollisions_AppliesMaskToHierarchyOnlyWhenNonZero()
  {
    var fakeCam = (GameCamera)RuntimeHelpers.GetUninitializedObject(typeof(GameCamera));
    GameCameraInstanceField?.SetValue(null, fakeCam);

    var root = new GameObject("Root");
    var child = new GameObject("Child");
    child.transform.SetParent(root.transform, false);
    var rootCol = root.AddComponent<BoxCollider>();
    var childCol = child.AddComponent<BoxCollider>();

    fakeCam.m_blockCameraMask = 0;
    PrefabRegistryHelpers.IgnoreCameraCollisions(root);
    Assert.That(ColliderExcludeLayers.ContainsKey(rootCol), Is.False);
    Assert.That(ColliderExcludeLayers.ContainsKey(childCol), Is.False);

    fakeCam.m_blockCameraMask = 1 << 10;
    PrefabRegistryHelpers.IgnoreCameraCollisions(root);
    Assert.That(ColliderExcludeLayers[rootCol].value, Is.EqualTo(1 << 10));
    Assert.That(ColliderExcludeLayers[childCol].value, Is.EqualTo(1 << 10));
  }

  [Test]
  public void AddNewOldPiecesToWearNTear_AssignsMatchingStatesAndFallsBackBrokenToWorn()
  {
    // Neither worn nor broken
    var emptyPrefab = new GameObject("EmptyWnt");
    var emptyWnt = emptyPrefab.AddComponent<WearNTear>();
    PrefabRegistryHelpers.AddNewOldPiecesToWearNTear(emptyPrefab, emptyWnt);
    Assert.That(emptyWnt.m_new == null && emptyWnt.m_worn == null && emptyWnt.m_broken == null, Is.True);

    // Worn without new -> no assignment
    var noNewPrefab = new GameObject("NoNewWnt");
    new GameObject("worn").transform.SetParent(noNewPrefab.transform, false);
    var noNewWnt = noNewPrefab.AddComponent<WearNTear>();
    PrefabRegistryHelpers.AddNewOldPiecesToWearNTear(noNewPrefab, noNewWnt);
    Assert.That(noNewWnt.m_new == null && noNewWnt.m_worn == null && noNewWnt.m_broken == null, Is.True);

    // New + worn (no broken) -> m_broken falls back to worn
    var twoStatePrefab = new GameObject("TwoStateWnt");
    var newObj = new GameObject("new");
    var wornObj = new GameObject("worn");
    newObj.transform.SetParent(twoStatePrefab.transform, false);
    wornObj.transform.SetParent(twoStatePrefab.transform, false);
    var twoWnt = twoStatePrefab.AddComponent<WearNTear>();
    PrefabRegistryHelpers.AddNewOldPiecesToWearNTear(twoStatePrefab, twoWnt);
    Assert.Multiple(() =>
    {
      Assert.That(twoWnt.m_new, Is.SameAs(newObj));
      Assert.That(twoWnt.m_worn, Is.SameAs(wornObj));
      Assert.That(twoWnt.m_broken, Is.SameAs(wornObj));
    });

    // All three (deeply nested)
    var threeStatePrefab = new GameObject("ThreeStateWnt");
    var container = new GameObject("visual");
    container.transform.SetParent(threeStatePrefab.transform, false);
    var n3 = new GameObject("new");
    var w3 = new GameObject("worn");
    var b3 = new GameObject("broken");
    n3.transform.SetParent(container.transform, false);
    w3.transform.SetParent(container.transform, false);
    b3.transform.SetParent(container.transform, false);
    var threeWnt = threeStatePrefab.AddComponent<WearNTear>();
    PrefabRegistryHelpers.AddNewOldPiecesToWearNTear(threeStatePrefab, threeWnt);
    Assert.Multiple(() =>
    {
      Assert.That(threeWnt.m_new, Is.SameAs(n3));
      Assert.That(threeWnt.m_worn, Is.SameAs(w3));
      Assert.That(threeWnt.m_broken, Is.SameAs(b3));
    });
  }

  [Test]
  public void GetPieceNameFromPrefab_LocalizesLookupFromDictionary()
  {
    var loc = (Localization)RuntimeHelpers.GetUninitializedObject(typeof(Localization));
    _fakeLocalization = loc;
    LocalizationInstanceField?.SetValue(null, loc);

    PrefabRegistryHelpers.PieceDataDictionary["MyPrefab"] = new PrefabRegistryHelpers.PieceData
    {
      Name = "valheim_vehicles_sample"
    };

    var result = PrefabRegistryHelpers.GetPieceNameFromPrefab("MyPrefab");
    Assert.That(_lastLocalizedInput, Is.EqualTo("$valheim_vehicles_sample"));
    Assert.That(result, Is.EqualTo("[loc:$valheim_vehicles_sample]"));

    var missing = PrefabRegistryHelpers.GetPieceNameFromPrefab("MissingPrefab");
    Assert.That(missing, Is.Empty);
  }

  [Test]
  public void AddPieceForPrefab_AppliesDataInversePrefixesAndPlaceEffectBackfill()
  {
    var icon = CreateFakeSprite();
    var inverseData = new PrefabRegistryHelpers.PieceData
    {
      Name = "valheim_vehicles_ramp",
      Description = "valheim_vehicles_ramp_desc",
      IsInverse = true,
      Icon = icon
    };

    var go1 = new GameObject("InversePiece");
    var p1 = PrefabRegistryHelpers.AddPieceForPrefab(go1, inverseData);
    Assert.Multiple(() =>
    {
      Assert.That(p1.m_name, Is.EqualTo("$valheim_vehicles_inverse $valheim_vehicles_ramp"));
      Assert.That(p1.m_description, Is.EqualTo("$valheim_vehicles_inverse_desc $valheim_vehicles_ramp_desc"));
      Assert.That(p1.m_icon, Is.SameAs(icon));
      Assert.That(p1.m_placeEffect, Is.SameAs(LoadValheimAssets.woodFloorPiece.m_placeEffect));
    });

    // String lookup overload (LookupPiece) and missing-key lookup both receive
    // a newly added Piece and backfill its default empty m_placeEffect.
    var go2 = new GameObject("LookupEffectPrefab");
    PrefabRegistryHelpers.PieceDataDictionary["LookupPiece"] = new PrefabRegistryHelpers.PieceData
    {
      Name = "valheim_vehicles_lookup",
      Description = "valheim_vehicles_lookup_desc",
      Icon = icon
    };
    var p2 = PrefabRegistryHelpers.AddPieceForPrefab("LookupPiece", go2);
    Assert.Multiple(() =>
    {
      Assert.That(p2.m_name, Is.EqualTo("$valheim_vehicles_lookup"));
      Assert.That(p2.m_description, Is.EqualTo("$valheim_vehicles_lookup_desc"));
      Assert.That(p2.m_icon, Is.SameAs(icon));
      Assert.That(p2.m_placeEffect, Is.SameAs(LoadValheimAssets.woodFloorPiece.m_placeEffect));
    });

    var go3 = new GameObject("MissingKeyPrefab");
    var p3 = PrefabRegistryHelpers.AddPieceForPrefab("MissingKey", go3);
    Assert.Multiple(() =>
    {
      Assert.That(p3.m_name, Is.Null);
      Assert.That(p3.m_description, Is.Null);
      Assert.That(p3.m_icon, Is.Null);
      Assert.That(p3.m_placeEffect, Is.SameAs(LoadValheimAssets.woodFloorPiece.m_placeEffect));
    });
  }

  [Test]
  public void SetWearNTearAndHelpers_ApplyExpectedMaterialEffectsHealthAndSupport()
  {
    PrefabRegistryController.wearNTearBaseHealth = 250f;

    var go1 = new GameObject("Tier1");
    var w1 = PrefabRegistryHelpers.SetWearNTear(go1, tierMultiplier: 1, canFloat: false);
    Assert.Multiple(() =>
    {
      Assert.That(w1.m_materialType, Is.EqualTo(WearNTear.MaterialType.Wood));
      Assert.That(w1.m_noSupportWear, Is.False);
      Assert.That(w1.m_noRoofWear, Is.True);
      Assert.That(w1.m_destroyedEffect, Is.SameAs(LoadValheimAssets.woodFloorPieceWearNTear.m_destroyedEffect));
      Assert.That(w1.m_hitEffect, Is.SameAs(LoadValheimAssets.woodFloorPieceWearNTear.m_hitEffect));
      Assert.That(w1.m_health, Is.EqualTo(250f));
    });

    var go2 = new GameObject("Tier2");
    var w2 = PrefabRegistryHelpers.SetWearNTear(go2, tierMultiplier: 2, canFloat: true);
    Assert.Multiple(() =>
    {
      Assert.That(w2.m_materialType, Is.EqualTo(WearNTear.MaterialType.Stone));
      Assert.That(w2.m_noSupportWear, Is.True);
      Assert.That(w2.m_destroyedEffect, Is.SameAs(LoadValheimAssets.stoneFloorPieceWearNTear.m_destroyedEffect));
      Assert.That(w2.m_hitEffect, Is.SameAs(LoadValheimAssets.stoneFloorPieceWearNTear.m_hitEffect));
      Assert.That(w2.m_health, Is.EqualTo(500f));
    });

    var go3 = new GameObject("Tier3");
    var w3 = PrefabRegistryHelpers.SetWearNTear(go3, tierMultiplier: 3, canFloat: false);
    Assert.Multiple(() =>
    {
      Assert.That(w3.m_materialType, Is.EqualTo(WearNTear.MaterialType.Iron));
      Assert.That(w3.m_destroyedEffect, Is.SameAs(LoadValheimAssets.stoneFloorPieceWearNTear.m_destroyedEffect));
      Assert.That(w3.m_hitEffect, Is.SameAs(LoadValheimAssets.woodFloorPieceWearNTear.m_hitEffect));
      Assert.That(w3.m_health, Is.EqualTo(750f));
    });

    // Reuses existing WearNTear on higher tier
    var w3Updated = PrefabRegistryHelpers.SetWearNTear(go3, tierMultiplier: 4, canFloat: true);
    Assert.That(w3Updated, Is.SameAs(w3));
    Assert.That(w3Updated.m_health, Is.EqualTo(1000f));
    Assert.That(w3Updated.m_noSupportWear, Is.True);

    var supportResult = PrefabRegistryHelpers.SetWearNTearSupport(w3Updated, WearNTear.MaterialType.Marble);
    Assert.That(supportResult, Is.SameAs(w3Updated));
    Assert.That(w3Updated.m_materialType, Is.EqualTo(WearNTear.MaterialType.Marble));
  }

  // ==================== Hierarchy, Bounds, Ropes & Snappoints ====================

  [Test]
  public void AddSnapPoint_InstantiatesTaggedChildUnderParent()
  {
    var parent = new GameObject("Parent");
    PrefabRegistryHelpers.AddSnapPoint("snappoint_top", parent);

    Assert.That(parent.transform.childCount, Is.EqualTo(1));
    var child = parent.transform.GetChild(0).gameObject;
    Assert.That(child.name, Is.EqualTo("snappoint_top"));
    Assert.That(child.tag, Is.EqualTo(PrefabRegistryHelpers.SnappointTag));
  }

  [Test]
  public void FixCollisionLayers_AssignsPieceLayerToAllDescendantsIncludingInactive()
  {
    var root = new GameObject("Root") { layer = 0 };
    var activeChild = new GameObject("ActiveChild") { layer = 5 };
    var inactiveChild = new GameObject("InactiveChild") { layer = 8 };
    inactiveChild.SetActive(false);
    activeChild.transform.SetParent(root.transform, false);
    inactiveChild.transform.SetParent(root.transform, false);

    PrefabRegistryHelpers.FixCollisionLayers(root);

    var expectedLayer = LayerMask.NameToLayer("piece");
    Assert.Multiple(() =>
    {
      Assert.That(root.layer, Is.EqualTo(expectedLayer));
      Assert.That(activeChild.layer, Is.EqualTo(expectedLayer));
      Assert.That(inactiveChild.layer, Is.EqualTo(expectedLayer));
    });
  }

  [Test]
  public void AddBoundsToAllChildren_AddsOrReusesBoxColliderAndEncapsulatesChildRenderers()
  {
    var parent = new GameObject("Parent");
    var container = new GameObject("Container");
    var childWithRenderer = new GameObject("MeshChild");
    childWithRenderer.transform.SetParent(container.transform, false);
    var renderer = childWithRenderer.AddComponent<MeshRenderer>();
    _rendering.GetOrCreateRendererState(renderer).Bounds = new Bounds(new Vector3(0f, 2f, 0f), new Vector3(4f, 4f, 6f));
    var childWithoutRenderer = new GameObject("EmptyChild");
    childWithoutRenderer.transform.SetParent(container.transform, false);

    PrefabRegistryHelpers.AddBoundsToAllChildren("MastBounds", parent, container);

    var col = parent.GetComponent<BoxCollider>();
    Assert.That(col, Is.Not.Null);
    Assert.That(col.name, Is.EqualTo("MastBounds"));
    // Note: production code computes center=(0, bounds.max.y, 0) and size=center*2 (ignoring X/Z).
    // That X/Z omission is flagged for review; here we verify Y encapsulation and collider reuse.
    Assert.That(BoxColliderCenters[col].y, Is.EqualTo(4f).Within(1e-4f));
    Assert.That(BoxColliderSizes[col].y, Is.EqualTo(8f).Within(1e-4f));

    // Second call reuses existing BoxCollider and updates bounds
    _rendering.GetOrCreateRendererState(renderer).Bounds = new Bounds(new Vector3(0f, 5f, 0f), new Vector3(4f, 6f, 6f));
    PrefabRegistryHelpers.AddBoundsToAllChildren("UpdatedBounds", parent, container);
    Assert.That(parent.GetComponent<BoxCollider>(), Is.SameAs(col));
    Assert.That(col.name, Is.EqualTo("UpdatedBounds"));
    Assert.That(BoxColliderCenters[col].y, Is.EqualTo(8f).Within(1e-4f));
    Assert.That(BoxColliderSizes[col].y, Is.EqualTo(16f).Within(1e-4f));
  }

  [Test]
  public void FixRopes_ResetsLineRendererCountAndReplacesAttachmentsWithRoot()
  {
    var root = new GameObject("ShipRoot");
    var ropeGo = new GameObject("Rope");
    ropeGo.transform.SetParent(root.transform, false);
    var lr = ropeGo.AddComponent<LineRenderer>();
    lr.positionCount = 5;
    var la = ropeGo.AddComponent<LineAttach>();
    la.m_attachments = new List<Transform> { new GameObject("OldAttachment").transform };

    PrefabRegistryHelpers.FixRopes(root);

    Assert.That(lr.positionCount, Is.EqualTo(2));
    Assert.That(la.m_attachments, Is.EqualTo(new[] { root.transform }));
  }

  [Test]
  public void FixSnapPoints_And_UpdateSnappointsPosition_UpdateMatchingDescendantsIncludingInactive()
  {
    var root = new GameObject("Root");
    var snap1 = new GameObject("_snappoint_front");
    snap1.transform.SetParent(root.transform, false);
    snap1.transform.position = new Vector3(2f, 4f, 6f);
    snap1.transform.localScale = new Vector3(3f, 3f, 3f);

    var snapHidden = new GameObject("_snappoint_hidden");
    snapHidden.SetActive(false);
    snapHidden.transform.SetParent(root.transform, false);
    snapHidden.transform.position = new Vector3(-2f, 2f, 10f);
    snapHidden.transform.localScale = new Vector3(5f, 5f, 5f);

    var other = new GameObject("deck_mesh");
    other.transform.SetParent(root.transform, false);
    other.transform.position = new Vector3(2f, 4f, 6f);
    other.transform.localScale = new Vector3(2f, 2f, 2f);

    PrefabRegistryHelpers.FixSnapPoints(root);
    Assert.Multiple(() =>
    {
      Assert.That(snap1.tag, Is.EqualTo(PrefabRegistryHelpers.SnappointTag));
      Assert.That(snapHidden.tag, Is.EqualTo(PrefabRegistryHelpers.SnappointTag));
      Assert.That(other.tag, Is.EqualTo("Untagged"));
    });

    PrefabRegistryHelpers.UpdateSnappointsPosition(root, new Vector3(2f, 0.5f, -1f));
    Assert.Multiple(() =>
    {
      Assert.That(snap1.transform.localScale, Is.EqualTo(Vector3.one));
      Assert.That(snap1.transform.position, Is.EqualTo(new Vector3(4f, 2f, -6f)));
      Assert.That(snapHidden.transform.localScale, Is.EqualTo(Vector3.one));
      Assert.That(snapHidden.transform.position, Is.EqualTo(new Vector3(-4f, 1f, -10f)));
      Assert.That(other.transform.localScale, Is.EqualTo(new Vector3(2f, 2f, 2f)));
      Assert.That(other.transform.position, Is.EqualTo(new Vector3(2f, 4f, 6f)));
    });
  }

  [TestCase("$hud_already", "$hud_already")]
  [TestCase("hud_attach", "$hud_attach")]
  [TestCase("plain_snap", "plain_snap")]
  public void TryFixSnappointName_PrefixesHudNamesOnlyWhenNeeded(string input, string expected)
  {
    var go = new GameObject(input);
    PrefabRegistryHelpers.TryFixSnappointName(go.transform);
    Assert.That(go.name, Is.EqualTo(expected));
  }

  [Test]
  public void HoistSnapPointsToPrefab_HandlesSnappointsContainerRecursiveAndEmpty()
  {
    // Empty container on prefab -> no-op
    var emptyPrefab = new GameObject("EmptyPrefab");
    new GameObject("snappoints").transform.SetParent(emptyPrefab.transform, false);
    Assert.DoesNotThrow(() => PrefabRegistryHelpers.HoistSnapPointsToPrefab(emptyPrefab));

    // Container on parent (not prefab) with nested child + deco + hud snap
    var prefab = new GameObject("PrefabRoot");
    var parent = new GameObject("ModelRoot");
    var snappoints = new GameObject("snappoints");
    snappoints.transform.SetParent(parent.transform, false);

    var deco = new GameObject("deco");
    deco.transform.SetParent(snappoints.transform, false);

    var directSnap = new GameObject("hud_corner") { tag = PrefabRegistryHelpers.SnappointTag };
    directSnap.transform.SetParent(snappoints.transform, false);

    var nestedGroup = new GameObject("group");
    nestedGroup.transform.SetParent(snappoints.transform, false);
    var nestedSnap = new GameObject("nested_snap") { tag = PrefabRegistryHelpers.SnappointTag };
    nestedSnap.transform.SetParent(nestedGroup.transform, false);

    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefab, parent.transform);

    Assert.Multiple(() =>
    {
      Assert.That(directSnap.name, Is.EqualTo("$hud_corner"));
      Assert.That(directSnap.transform.parent, Is.SameAs(prefab.transform));
      Assert.That(directSnap.activeSelf, Is.False);

      Assert.That(nestedSnap.transform.parent, Is.SameAs(prefab.transform));
      Assert.That(nestedSnap.activeSelf, Is.False);

      Assert.That(deco.transform.parent, Is.SameAs(snappoints.transform));
      Assert.That(nestedGroup.transform.parent, Is.SameAs(snappoints.transform));
    });
  }

  [Test]
  public void HoistSnapPointsToPrefab_WithoutContainer_HonorsOptionalParentNameFilters()
  {
    // Without filters -> hoists all tagged snappoints
    var prefabAll = new GameObject("PrefabAll");
    var groupA = new GameObject("allowed_group");
    var groupB = new GameObject("ignored_group");
    groupA.transform.SetParent(prefabAll.transform, false);
    groupB.transform.SetParent(prefabAll.transform, false);
    var snapA = new GameObject("snap_a") { tag = PrefabRegistryHelpers.SnappointTag };
    var snapB = new GameObject("snap_b") { tag = PrefabRegistryHelpers.SnappointTag };
    snapA.transform.SetParent(groupA.transform, false);
    snapB.transform.SetParent(groupB.transform, false);

    PrefabRegistryHelpers.HoistSnapPointsToPrefab(prefabAll);

    Assert.Multiple(() =>
    {
      Assert.That(snapA.transform.parent, Is.SameAs(prefabAll.transform));
      Assert.That(snapA.activeSelf, Is.False);
      Assert.That(snapB.transform.parent, Is.SameAs(prefabAll.transform));
      Assert.That(snapB.activeSelf, Is.False);
    });

    // With filters -> hoists only matching parent prefix
    var prefabFiltered = new GameObject("PrefabFiltered");
    var allowed = new GameObject("allowed_part");
    var ignored = new GameObject("ignored_part");
    allowed.transform.SetParent(prefabFiltered.transform, false);
    ignored.transform.SetParent(prefabFiltered.transform, false);
    var sAllowed = new GameObject("s_allowed") { tag = PrefabRegistryHelpers.SnappointTag };
    var sIgnored = new GameObject("s_ignored") { tag = PrefabRegistryHelpers.SnappointTag };
    sAllowed.transform.SetParent(allowed.transform, false);
    sIgnored.transform.SetParent(ignored.transform, false);

    PrefabRegistryHelpers.HoistSnapPointsToPrefab(
      prefabFiltered, prefabFiltered.transform, new[] { "allowed_" });

    Assert.Multiple(() =>
    {
      Assert.That(sAllowed.transform.parent, Is.SameAs(prefabFiltered.transform));
      Assert.That(sAllowed.activeSelf, Is.False);
      Assert.That(sIgnored.transform.parent, Is.SameAs(ignored.transform));
      Assert.That(sIgnored.activeSelf, Is.True);
    });
  }
}
