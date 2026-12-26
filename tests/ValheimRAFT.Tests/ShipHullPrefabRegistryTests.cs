using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using ValheimVehicles.SharedScripts.Enums;
using ValheimVehicles.SharedScripts.Prefabs;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class ShipHullPrefabRegistryTests
{
  private sealed class TextureState
  {
    public int Width;
    public int Height;
    public TextureFormat Format = TextureFormat.RGBA32;
    public Color[] Pixels = Array.Empty<Color>();
    public bool Readable = true;
    public bool ApplyCalled;
  }

  private sealed class RenderTextureState
  {
    public int Width;
    public int Height;
    public Color[] Pixels = Array.Empty<Color>();
    public bool Released;
  }

  private sealed class SpriteState
  {
    public Texture2D? Texture;
    public Rect Rect;
    public Rect TextureRect;
    public Vector2 Pivot;
    public Vector2 NormalizedPivot;
    public float PixelsPerUnit = 100f;
    public Vector4 Border;
    public bool Packed;
    public SpritePackingRotation PackingRotation = SpritePackingRotation.None;
  }

  private sealed class MeshState
  {
    public Vector3[] Vertices = Array.Empty<Vector3>();
    public int[] Triangles = Array.Empty<int>();
    public Vector3[] Normals = Array.Empty<Vector3>();
    public bool ThrowOnGetVertices;
    public int RecalculateNormalsCalls;
    public int RecalculateBoundsCalls;
  }

  private sealed class MeshColliderState
  {
    public Mesh? SharedMesh;
    public bool Convex;
  }

  private static readonly FieldInfo WntSupportField =
    AccessTools.Field(typeof(WearNTear), "m_support")!;
  private static readonly FieldInfo WntRoofField =
    AccessTools.Field(typeof(WearNTear), "m_roof")!;
  private static readonly FieldInfo AliasMapField =
    AccessTools.Field(typeof(PrefabRegistryController), "_prefabAliasMap")!;
  private static readonly FieldInfo AliasInfoMapField =
    AccessTools.Field(typeof(PrefabRegistryController), "_aliasInfoMap")!;

  private static readonly Dictionary<string, string> V4HullNames = new(StringComparer.Ordinal)
  {
    ["hull_floor_2x2_wood"] = "wood",
    ["hull_floor_2x2_iron"] = "iron",
    ["hull_floor_4x4_wood"] = "wood",
    ["hull_floor_4x4_iron"] = "iron",
    ["hull_wall_2x1_wood"] = "wood",
    ["hull_wall_2x1_iron"] = "iron",
    ["hull_wall_2x2_iron"] = "iron",
    ["hull_wall_4x4_iron"] = "iron",
    ["hull_floor_keel_4x2_left_wood"] = "wood",
    ["hull_floor_keel_4x2_right_wood"] = "wood",
    ["hull_floor_keel_4x2_left_iron"] = "iron",
    ["hull_floor_keel_4x2_right_iron"] = "iron",
    ["hull_rib_wood"] = "wood",
    ["hull_rib_iron"] = "iron",
    ["hull_bow_center_wood"] = "wood",
    ["hull_bow_center_iron"] = "iron",
    ["hull_bow_curved_left_wood"] = "wood",
    ["hull_bow_curved_right_wood"] = "wood",
    ["hull_bow_curved_left_iron"] = "iron",
    ["hull_bow_curved_right_iron"] = "iron",
    ["hull_bow_tri_left_wood"] = "wood",
    ["hull_bow_tri_right_wood"] = "wood",
    ["hull_bow_tri_left_iron"] = "iron",
    ["hull_bow_tri_right_iron"] = "iron",
    ["hull_rib_aft_center_iron"] = "iron",
    ["hull_rib_aft_center_wood"] = "wood",
    ["hull_rib_aft_left_wood"] = "wood",
    ["hull_rib_aft_right_wood"] = "wood",
    ["hull_rib_aft_left_iron"] = "iron",
    ["hull_rib_aft_right_iron"] = "iron",
    ["hull_rib_expander_left_wood"] = "wood",
    ["hull_rib_expander_right_wood"] = "wood",
    ["hull_rib_expander_left_iron"] = "iron",
    ["hull_rib_expander_right_iron"] = "iron",
    ["hull_seal_bow_left_wood"] = "wood",
    ["hull_seal_bow_right_wood"] = "wood",
    ["hull_seal_bow_left_iron"] = "iron",
    ["hull_seal_bow_right_iron"] = "iron",
    ["hull_seal_corner_left_wood"] = "wood",
    ["hull_seal_corner_right_wood"] = "wood",
    ["hull_seal_corner_left_iron"] = "iron",
    ["hull_seal_corner_right_iron"] = "iron",
    ["hull_seal_expander_left_iron"] = "iron",
    ["hull_seal_expander_right_iron"] = "iron",
    ["hull_seal_expander_left_wood"] = "wood",
    ["hull_seal_expander_right_wood"] = "wood",
    ["hull_seal_tri_bow_left_wood"] = "wood",
    ["hull_seal_tri_bow_right_wood"] = "wood",
    ["hull_seal_tri_bow_left_iron"] = "iron",
    ["hull_seal_tri_bow_right_iron"] = "iron",
    ["hull_rail_straight_wood"] = "wood",
    ["hull_rail_connector_wood"] = "wood",
    ["hull_rail_25deg_wood"] = "wood",
    ["hull_rail_45deg_wood"] = "wood",
    ["hull_rail_corner_wood"] = "wood",
    ["hull_rail_prow_corner_left_wood"] = "wood",
    ["hull_rail_prow_corner_right_wood"] = "wood",
    ["hull_rail_straight_iron"] = "iron",
    ["hull_rail_connector_iron"] = "iron",
    ["hull_rail_25deg_iron"] = "iron",
    ["hull_rail_45deg_iron"] = "iron",
    ["hull_rail_corner_iron"] = "iron",
    ["hull_rail_prow_corner_left_iron"] = "iron",
    ["hull_rail_prow_corner_right_iron"] = "iron"
  };

  private UnityTestHarness _unity = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private Harmony _harmony = null!;
  private string _tempDir = string.Empty;
  private ConfigFile _tempConfig = null!;

  // Saved static state
  private AssetBundle? _prevVehicleBundle;
  private AssetBundle? _prevControllerBundle;
  private float _prevBaseHealth;
  private Piece? _prevWoodFloorPiece;
  private WearNTear? _prevWoodFloorWnt;
  private WearNTear? _prevIronWallWnt;
  private SpriteAtlas? _prevVehicleSprites;
  private ConvexHullCalculator? _prevHullCalculator;
  private ConfigEntry<bool>? _prevSortByMaterial;
  private ConfigEntry<float>? _prevIronRatio;
  private ConfigEntry<float>? _prevBronzeRatio;
  private ConfigEntry<float>? _prevWoodRatio;
  private ConfigEntry<float>? _prevYggRatio;
  private ConfigEntry<float>? _prevNailsRatio;
  private Dictionary<string, ConfigEntry<string>> _savedRecipeConfigs = new();
  private Dictionary<string, ConfigEntry<bool>> _savedRecipeEnabledConfigs = new();
  private Dictionary<string, PrefabRegistryHelpers.PieceData> _savedPieceData = new();
  private Dictionary<int, int> _savedAliasMap = new();
  private Dictionary<int, object> _savedAliasInfoMap = new();

  private GameObject? _prevWindowStandalone;
  private GameObject? _prevWindow2x2;
  private GameObject? _prevWindow4x4;
  private GameObject? _prevWindow6x4;
  private GameObject? _prevWindow8x4;
  private GameObject? _prevWindowFloor4x4;
  private GameObject? _prevHullWood;
  private GameObject? _prevHullIron;
  private GameObject? _prevSlab2x2Wood;
  private GameObject? _prevSlab2x2Iron;
  private GameObject? _prevSlab4x4Wood;
  private GameObject? _prevSlab4x4Iron;
  private GameObject? _prevWall2x2Wood;
  private GameObject? _prevWall2x2Iron;
  private GameObject? _prevWall4x4Wood;
  private GameObject? _prevWall4x4Iron;

  // Hook state
  private static AssetBundle? _stubBundle;
  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static readonly Dictionary<string, GameObject> BundleAssets = new(StringComparer.Ordinal);
  private static readonly Dictionary<AssetBundle, Dictionary<string, GameObject>> PerBundleAssets =
    new(ReferenceEqualityComparer.Instance);
  private static readonly Dictionary<string, GameObject> RegisteredPrefabs = new(StringComparer.Ordinal);
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly Dictionary<string, PieceConfig> CapturedPieceConfigs = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, Sprite> FakeSprites = new(StringComparer.Ordinal);
  private static readonly List<string> RequestedSprites = new();
  private static readonly List<string> LoggedErrors = new();
  private static readonly List<string> LoggedWarnings = new();
  private static readonly List<string> LoggedDebugs = new();
  private static readonly List<string> LoggedDevs = new();

  private static readonly Dictionary<Texture2D, TextureState> TextureStates = new(ReferenceEqualityComparer.Instance);
  private static readonly Dictionary<RenderTexture, RenderTextureState> RenderTextureStates = new(ReferenceEqualityComparer.Instance);
  private static readonly Dictionary<Sprite, SpriteState> SpriteStates = new(ReferenceEqualityComparer.Instance);
  private static readonly Dictionary<Mesh, MeshState> MeshStates = new(ReferenceEqualityComparer.Instance);
  private static readonly Dictionary<MeshFilter, Mesh?> MeshFilterMeshes = new(ReferenceEqualityComparer.Instance);
  private static readonly Dictionary<MeshCollider, MeshColliderState> MeshColliderStates = new(ReferenceEqualityComparer.Instance);

  private static RenderTexture? _activeRenderTexture;
  private static int _renderTextureGetCalls;
  private static int _renderTextureReleaseCalls;
  private static int _graphicsBlitCalls;
  private static bool _throwOnBlit;
  private static bool _throwOnRectGetPixels;
  private static bool _throwOnCreateClonedPrefab;
  private static bool _throwOnGetPieceTableName;

  private static EffectList _woodHitEffect = null!;
  private static EffectList _woodSwitchEffect = null!;
  private static EffectList _woodDestroyEffect = null!;
  private static EffectList _woodPlaceEffect = null!;
  private static EffectList _ironHitEffect = null!;
  private static EffectList _ironSwitchEffect = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityUiHarnessModule());
    _rendering = new UnityRenderingHarnessModule();
    _unity.UseModule(_rendering);
    _harmony = new Harmony($"com.valheimraft.tests.shiphullprefabregistry.{Guid.NewGuid():N}");

    _tempDir = Path.Combine(Path.GetTempPath(), $"ValheimRaftShipHullTests_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _tempConfig = new ConfigFile(Path.Combine(_tempDir, "shiphull.cfg"), saveOnInit: false);

    AssetBundleRegistry.Reset();

    // Snapshot static state
    _prevVehicleBundle = LoadValheimVehicleAssets._bundle;
    _prevControllerBundle = PrefabRegistryController.vehicleAssetBundle;
    _prevBaseHealth = PrefabRegistryController.wearNTearBaseHealth;
    _prevWoodFloorPiece = LoadValheimAssets.woodFloorPiece;
    _prevWoodFloorWnt = LoadValheimAssets.woodFloorPieceWearNTear;
    _prevIronWallWnt = LoadValheimAssets.ironWallWearNTear;
    _prevVehicleSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevHullCalculator = ShipHullPrefabRegistry.convexHullCalculator;
    _prevSortByMaterial = PrefabConfig.SortModePieceMenuItemsByMaterial;
    _prevIronRatio = PrefabRecipeConfig.HullMaterialIronRatio;
    _prevBronzeRatio = PrefabRecipeConfig.HullMaterialBronzeRatio;
    _prevWoodRatio = PrefabRecipeConfig.HullMaterialWoodRatio;
    _prevYggRatio = PrefabRecipeConfig.HullMaterialYggdrasilWoodRatio;
    _prevNailsRatio = PrefabRecipeConfig.HullMaterialNailsRatio;
    _savedRecipeConfigs = new Dictionary<string, ConfigEntry<string>>(PrefabRecipeConfig.RecipeRequirementConfigs);
    _savedRecipeEnabledConfigs = new Dictionary<string, ConfigEntry<bool>>(PrefabRecipeConfig.RecipeEnabledConfigs);
    _savedPieceData = new Dictionary<string, PrefabRegistryHelpers.PieceData>(PrefabRegistryHelpers.PieceDataDictionary);

    _savedAliasMap = new Dictionary<int, int>((ConcurrentDictionary<int, int>)AliasMapField.GetValue(null)!);
    _savedAliasInfoMap = new Dictionary<int, object>();
    var aliasInfoDict = (System.Collections.IDictionary)AliasInfoMapField.GetValue(null)!;
    foreach (System.Collections.DictionaryEntry entry in aliasInfoDict)
    {
      _savedAliasInfoMap[(int)entry.Key] = entry.Value!;
    }

    _prevWindowStandalone = LoadValheimVehicleAssets.ShipWindowPortholeStandalone;
    _prevWindow2x2 = LoadValheimVehicleAssets.ShipWindowPortholeWall2x2;
    _prevWindow4x4 = LoadValheimVehicleAssets.ShipWindowPortholeWall4x4;
    _prevWindow6x4 = LoadValheimVehicleAssets.ShipWindowPortholeWall6x4;
    _prevWindow8x4 = LoadValheimVehicleAssets.ShipWindowPortholeWall8x4;
    _prevWindowFloor4x4 = LoadValheimVehicleAssets.ShipWindowPortholeFloor4x4;
    _prevHullWood = LoadValheimVehicleAssets.ShipHullWoodAsset;
    _prevHullIron = LoadValheimVehicleAssets.ShipHullIronAsset;
    _prevSlab2x2Wood = LoadValheimVehicleAssets.ShipHullSlab2X2WoodAsset;
    _prevSlab2x2Iron = LoadValheimVehicleAssets.ShipHullSlab2X2IronAsset;
    _prevSlab4x4Wood = LoadValheimVehicleAssets.ShipHullSlab4X4WoodAsset;
    _prevSlab4x4Iron = LoadValheimVehicleAssets.ShipHullSlab4X4IronAsset;
    _prevWall2x2Wood = LoadValheimVehicleAssets.ShipHullWall2X2WoodAsset;
    _prevWall2x2Iron = LoadValheimVehicleAssets.ShipHullWall2X2IronAsset;
    _prevWall4x4Wood = LoadValheimVehicleAssets.ShipHullWall4X4WoodAsset;
    _prevWall4x4Iron = LoadValheimVehicleAssets.ShipHullWall4X4IronAsset;

    // Reset per-test state
    ResetHookState();
    PrefabRegistryHelpers.PieceDataDictionary.Clear();
    ((ConcurrentDictionary<int, int>)AliasMapField.GetValue(null)!).Clear();
    aliasInfoDict.Clear();

    // Configure real BepInEx config entries
    PrefabConfig.SortModePieceMenuItemsByMaterial =
      _tempConfig.Bind("Prefabs", "SortModePieceMenuItemsByMaterial", false);
    PrefabRecipeConfig.HullMaterialIronRatio = _tempConfig.Bind("Recipe", "IronRatio", 0.25f);
    PrefabRecipeConfig.HullMaterialBronzeRatio = _tempConfig.Bind("Recipe", "BronzeRatio", 0.25f);
    PrefabRecipeConfig.HullMaterialWoodRatio = _tempConfig.Bind("Recipe", "WoodRatio", 2f);
    PrefabRecipeConfig.HullMaterialYggdrasilWoodRatio = _tempConfig.Bind("Recipe", "YggdrasilWoodRatio", 1f);
    PrefabRecipeConfig.HullMaterialNailsRatio = _tempConfig.Bind("Recipe", "NailsRatio", 1f);
    PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
    PrefabRecipeConfig.RecipeEnabledConfigs.Clear();

    ShipHullPrefabRegistry.convexHullCalculator = new ConvexHullCalculator();

    _stubBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    LoadValheimVehicleAssets._bundle = _stubBundle;
    PrefabRegistryController.vehicleAssetBundle = _stubBundle;
    PrefabRegistryController.wearNTearBaseHealth = 250f;
    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));

    InstallPatches();

    // Seed Valheim base piece & WearNTear effect templates
    _woodHitEffect = new EffectList();
    _woodSwitchEffect = new EffectList();
    _woodDestroyEffect = new EffectList();
    _woodPlaceEffect = new EffectList();
    _ironHitEffect = new EffectList();
    _ironSwitchEffect = new EffectList();

    var woodFloorGo = new GameObject("wood_floor");
    var woodFloorPiece = woodFloorGo.AddComponent<Piece>();
    woodFloorPiece.m_placeEffect = _woodPlaceEffect;
    var woodFloorWnt = woodFloorGo.AddComponent<WearNTear>();
    woodFloorWnt.m_hitEffect = _woodHitEffect;
    woodFloorWnt.m_switchEffect = _woodSwitchEffect;
    woodFloorWnt.m_destroyedEffect = _woodDestroyEffect;
    woodFloorWnt.m_hitNoise = 1.5f;

    var ironWallGo = new GameObject("iron_wall_2x2");
    var ironWallWnt = ironWallGo.AddComponent<WearNTear>();
    ironWallWnt.m_hitEffect = _ironHitEffect;
    ironWallWnt.m_switchEffect = _ironSwitchEffect;
    ironWallWnt.m_hitNoise = 3.5f;

    LoadValheimAssets.woodFloorPiece = woodFloorPiece;
    LoadValheimAssets.woodFloorPieceWearNTear = woodFloorWnt;
    LoadValheimAssets.ironWallWearNTear = ironWallWnt;

    SeedDefaultV3Assets();
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      AssetBundleRegistry.Reset();

      LoadValheimVehicleAssets._bundle = _prevVehicleBundle!;
      PrefabRegistryController.vehicleAssetBundle = _prevControllerBundle!;
      PrefabRegistryController.wearNTearBaseHealth = _prevBaseHealth;
      LoadValheimAssets.woodFloorPiece = _prevWoodFloorPiece!;
      LoadValheimAssets.woodFloorPieceWearNTear = _prevWoodFloorWnt!;
      LoadValheimAssets.ironWallWearNTear = _prevIronWallWnt!;
      LoadValheimVehicleAssets.VehicleSprites = _prevVehicleSprites!;
      ShipHullPrefabRegistry.convexHullCalculator = _prevHullCalculator!;

      PrefabConfig.SortModePieceMenuItemsByMaterial = _prevSortByMaterial!;
      PrefabRecipeConfig.HullMaterialIronRatio = _prevIronRatio!;
      PrefabRecipeConfig.HullMaterialBronzeRatio = _prevBronzeRatio!;
      PrefabRecipeConfig.HullMaterialWoodRatio = _prevWoodRatio!;
      PrefabRecipeConfig.HullMaterialYggdrasilWoodRatio = _prevYggRatio!;
      PrefabRecipeConfig.HullMaterialNailsRatio = _prevNailsRatio!;

      PrefabRecipeConfig.RecipeRequirementConfigs.Clear();
      foreach (var kv in _savedRecipeConfigs)
        PrefabRecipeConfig.RecipeRequirementConfigs[kv.Key] = kv.Value;

      PrefabRecipeConfig.RecipeEnabledConfigs.Clear();
      foreach (var kv in _savedRecipeEnabledConfigs)
        PrefabRecipeConfig.RecipeEnabledConfigs[kv.Key] = kv.Value;

      PrefabRegistryHelpers.PieceDataDictionary.Clear();
      foreach (var kv in _savedPieceData)
        PrefabRegistryHelpers.PieceDataDictionary[kv.Key] = kv.Value;

      var aliasMap = (ConcurrentDictionary<int, int>)AliasMapField.GetValue(null)!;
      aliasMap.Clear();
      foreach (var kv in _savedAliasMap)
        aliasMap[kv.Key] = kv.Value;

      var aliasInfoDict = (System.Collections.IDictionary)AliasInfoMapField.GetValue(null)!;
      aliasInfoDict.Clear();
      foreach (var kv in _savedAliasInfoMap)
        aliasInfoDict[kv.Key] = kv.Value;

      LoadValheimVehicleAssets.ShipWindowPortholeStandalone = _prevWindowStandalone!;
      LoadValheimVehicleAssets.ShipWindowPortholeWall2x2 = _prevWindow2x2!;
      LoadValheimVehicleAssets.ShipWindowPortholeWall4x4 = _prevWindow4x4!;
      LoadValheimVehicleAssets.ShipWindowPortholeWall6x4 = _prevWindow6x4!;
      LoadValheimVehicleAssets.ShipWindowPortholeWall8x4 = _prevWindow8x4!;
      LoadValheimVehicleAssets.ShipWindowPortholeFloor4x4 = _prevWindowFloor4x4!;
      LoadValheimVehicleAssets.ShipHullWoodAsset = _prevHullWood!;
      LoadValheimVehicleAssets.ShipHullIronAsset = _prevHullIron!;
      LoadValheimVehicleAssets.ShipHullSlab2X2WoodAsset = _prevSlab2x2Wood!;
      LoadValheimVehicleAssets.ShipHullSlab2X2IronAsset = _prevSlab2x2Iron!;
      LoadValheimVehicleAssets.ShipHullSlab4X4WoodAsset = _prevSlab4x4Wood!;
      LoadValheimVehicleAssets.ShipHullSlab4X4IronAsset = _prevSlab4x4Iron!;
      LoadValheimVehicleAssets.ShipHullWall2X2WoodAsset = _prevWall2x2Wood!;
      LoadValheimVehicleAssets.ShipHullWall2X2IronAsset = _prevWall2x2Iron!;
      LoadValheimVehicleAssets.ShipHullWall4X4WoodAsset = _prevWall4x4Wood!;
      LoadValheimVehicleAssets.ShipHullWall4X4IronAsset = _prevWall4x4Iron!;

      ResetHookState();
    }
    finally
    {
      _harmony.UnpatchAll(_harmony.Id);
      _unity.Dispose();
      if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
      {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best-effort cleanup */ }
      }
    }
  }

  private static void ResetHookState()
  {
    BundleAssets.Clear();
    PerBundleAssets.Clear();
    RegisteredPrefabs.Clear();
    AddedPieces.Clear();
    CapturedPieceConfigs.Clear();
    FakeSprites.Clear();
    RequestedSprites.Clear();
    LoggedErrors.Clear();
    LoggedWarnings.Clear();
    LoggedDebugs.Clear();
    LoggedDevs.Clear();
    TextureStates.Clear();
    RenderTextureStates.Clear();
    SpriteStates.Clear();
    MeshStates.Clear();
    MeshFilterMeshes.Clear();
    MeshColliderStates.Clear();
    _activeRenderTexture = null;
    _renderTextureGetCalls = 0;
    _renderTextureReleaseCalls = 0;
    _graphicsBlitCalls = 0;
    _throwOnBlit = false;
    _throwOnRectGetPixels = false;
    _throwOnCreateClonedPrefab = false;
    _throwOnGetPieceTableName = false;
  }

  private void InstallPatches()
  {
    // Jotunn guards & piece config capture
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        PatchPrefix(ctor, nameof(SkipNoOp));
    }

    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "ApplyPieceConfig") PatchPrefix(m, nameof(SkipNoOp));
    }

    foreach (var m in typeof(PieceConfig).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "Apply") PatchPrefix(m, nameof(SkipNoOp));
    }

    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(SkipNoOp));
    PatchPrefix(
      typeof(CustomPiece).GetConstructor(new[] { typeof(GameObject), typeof(bool), typeof(PieceConfig) }),
      nameof(CaptureCustomPieceConfig));

    // Managers & controller boundaries
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManager));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManager));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefab));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }),
      nameof(AddPiece));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)),
      nameof(GetPieceTableName));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)),
      nameof(SetCategoryName));

    // Skip unrelated native Awake methods
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipNoOp));

    // LoggerProvider capture
    PatchPrefix(AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogError), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureLogError));
    PatchPrefix(AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogWarning), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureLogWarning));
    PatchPrefix(AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogDebug), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureLogDebug));
    PatchPrefix(AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogDev), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureLogDev));

    // AssetBundle & SpriteAtlas
    PatchStrip(AccessTools.Method(typeof(AssetBundle), "LoadAsset", new[] { typeof(string), typeof(Type) }), nameof(AssetBundle_LoadAsset));
    PatchStrip(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(SpriteAtlas_GetSprite));

    // Texture2D / Texture / RenderTexture / Graphics / Sprite
    PatchStrip(typeof(Texture2D).GetConstructor(new[] { typeof(int), typeof(int), typeof(TextureFormat), typeof(bool) }), nameof(Texture2D_Ctor));
    PatchStrip(AccessTools.PropertyGetter(typeof(Texture), nameof(Texture.width)), nameof(Texture_GetWidth));
    PatchStrip(AccessTools.PropertyGetter(typeof(Texture), nameof(Texture.height)), nameof(Texture_GetHeight));
    PatchStrip(typeof(RenderTexture).GetProperty(nameof(RenderTexture.width), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)?.GetGetMethod(), nameof(RenderTexture_GetWidth));
    PatchStrip(typeof(RenderTexture).GetProperty(nameof(RenderTexture.height), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)?.GetGetMethod(), nameof(RenderTexture_GetHeight));
    PatchStrip(AccessTools.Method(typeof(Texture2D), nameof(Texture2D.GetPixels), Type.EmptyTypes), nameof(Texture2D_GetPixelsAll));
    PatchStrip(AccessTools.Method(typeof(Texture2D), nameof(Texture2D.GetPixels), new[] { typeof(int), typeof(int), typeof(int), typeof(int) }), nameof(Texture2D_GetPixelsRect));
    PatchStrip(AccessTools.Method(typeof(Texture2D), nameof(Texture2D.SetPixels), new[] { typeof(Color[]) }), nameof(Texture2D_SetPixels));
    PatchStrip(AccessTools.Method(typeof(Texture2D), nameof(Texture2D.Apply), new[] { typeof(bool), typeof(bool) }), nameof(Texture2D_Apply));
    PatchStrip(AccessTools.Method(typeof(Texture2D), nameof(Texture2D.ReadPixels), new[] { typeof(Rect), typeof(int), typeof(int) }), nameof(Texture2D_ReadPixels));

    PatchStrip(
      AccessTools.Method(typeof(RenderTexture), nameof(RenderTexture.GetTemporary),
        new[] { typeof(int), typeof(int), typeof(int), typeof(RenderTextureFormat), typeof(RenderTextureReadWrite) }),
      nameof(RenderTexture_GetTemporary));
    PatchStrip(AccessTools.Method(typeof(RenderTexture), nameof(RenderTexture.ReleaseTemporary), new[] { typeof(RenderTexture) }), nameof(RenderTexture_ReleaseTemporary));
    PatchStrip(AccessTools.PropertyGetter(typeof(RenderTexture), nameof(RenderTexture.active)), nameof(RenderTexture_GetActive));
    PatchStrip(AccessTools.PropertySetter(typeof(RenderTexture), nameof(RenderTexture.active)), nameof(RenderTexture_SetActive));
    PatchStrip(AccessTools.Method(typeof(Graphics), nameof(Graphics.Blit), new[] { typeof(Texture), typeof(RenderTexture) }), nameof(Graphics_Blit));

    PatchStrip(
      AccessTools.Method(typeof(Sprite), nameof(Sprite.Create),
        new[] { typeof(Texture2D), typeof(Rect), typeof(Vector2), typeof(float), typeof(uint), typeof(SpriteMeshType), typeof(Vector4) }),
      nameof(Sprite_Create));
    PatchStrip(AccessTools.PropertyGetter(typeof(Sprite), nameof(Sprite.texture)), nameof(Sprite_GetTexture));
    PatchStrip(AccessTools.PropertyGetter(typeof(Sprite), nameof(Sprite.textureRect)), nameof(Sprite_GetTextureRect));
    PatchStrip(AccessTools.PropertyGetter(typeof(Sprite), nameof(Sprite.rect)), nameof(Sprite_GetRect));
    PatchStrip(AccessTools.PropertyGetter(typeof(Sprite), nameof(Sprite.pivot)), nameof(Sprite_GetPivot));
    PatchStrip(AccessTools.PropertyGetter(typeof(Sprite), nameof(Sprite.pixelsPerUnit)), nameof(Sprite_GetPixelsPerUnit));
    PatchStrip(AccessTools.PropertyGetter(typeof(Sprite), nameof(Sprite.border)), nameof(Sprite_GetBorder));
    PatchStrip(AccessTools.PropertyGetter(typeof(Sprite), nameof(Sprite.packed)), nameof(Sprite_GetPacked));
    PatchStrip(AccessTools.PropertyGetter(typeof(Sprite), nameof(Sprite.packingRotation)), nameof(Sprite_GetPackingRotation));

    // Mesh / MeshFilter / MeshCollider
    PatchStrip(typeof(Mesh).GetConstructor(Type.EmptyTypes), nameof(Mesh_Ctor));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_GetVertices));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.vertices)), nameof(Mesh_SetVertices));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_GetTriangles));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.triangles)), nameof(Mesh_SetTriangles));
    PatchStrip(AccessTools.PropertyGetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_GetNormals));
    PatchStrip(AccessTools.PropertySetter(typeof(Mesh), nameof(Mesh.normals)), nameof(Mesh_SetNormals));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateNormals), Type.EmptyTypes), nameof(Mesh_RecalculateNormals));
    PatchStrip(AccessTools.Method(typeof(Mesh), nameof(Mesh.RecalculateBounds), Type.EmptyTypes), nameof(Mesh_RecalculateBounds));
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MeshFilter_GetSharedMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.sharedMesh)), nameof(MeshFilter_SetSharedMesh));
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCollider_GetSharedMesh));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.sharedMesh)), nameof(MeshCollider_SetSharedMesh));
    PatchStrip(AccessTools.PropertyGetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCollider_GetConvex));
    PatchStrip(AccessTools.PropertySetter(typeof(MeshCollider), nameof(MeshCollider.convex)), nameof(MeshCollider_SetConvex));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(ShipHullPrefabRegistryTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(ShipHullPrefabRegistryTests), prefixName),
      transpiler: new HarmonyMethod(typeof(ShipHullPrefabRegistryTests), nameof(StripOriginalBody)));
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

  // ==================== Harmony callbacks ====================

  private static bool SkipNoOp() => false;

  private static bool CaptureCustomPieceConfig(GameObject __0, bool __1, PieceConfig __2)
  {
    if (__0 != null && __2 != null)
      CapturedPieceConfigs[__0.name] = __2;
    return true;
  }

  private static bool GetPrefabManager(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }
  private static bool GetPieceManager(ref PieceManager? __result) { __result = _fakePieceManager; return false; }

  private static bool GetPieceTableName(ref string __result)
  {
    if (_throwOnGetPieceTableName) throw new InvalidOperationException("Simulated piece table failure");
    __result = "_ValheimVehiclesPieceTable";
    return false;
  }

  private static bool SetCategoryName(string __0, ref string __result) { __result = __0; return false; }

  private static bool CreateClonedPrefab(string __0, GameObject __1, ref GameObject __result)
  {
    if (_throwOnCreateClonedPrefab) throw new InvalidOperationException("Simulated clone failure");
    __result = CloneHierarchy(__1, __0, null);
    return false;
  }

  private static GameObject CloneHierarchy(GameObject source, string name, Transform? parent)
  {
    var clone = new GameObject(name);
    clone.tag = source.tag;
    clone.layer = source.layer;
    clone.SetActive(source.activeSelf);
    if (parent != null)
      clone.transform.SetParent(parent, false);
    clone.transform.localPosition = source.transform.localPosition;
    clone.transform.localRotation = source.transform.localRotation;
    clone.transform.localScale = source.transform.localScale;

    var srcFilter = source.GetComponent<MeshFilter>();
    if (srcFilter != null)
      clone.AddComponent<MeshFilter>().sharedMesh = srcFilter.sharedMesh;

    if (source.GetComponent<BoxCollider>() != null)
      clone.AddComponent<BoxCollider>();

    for (var i = 0; i < source.transform.childCount; i++)
    {
      var child = source.transform.GetChild(i).gameObject;
      CloneHierarchy(child, child.name, clone.transform);
    }

    return clone;
  }

  private static bool AddPiece(CustomPiece __0, bool __1, ref bool __result)
  {
    if (__0 != null)
    {
      AddedPieces.Add(__0);
      if (__0.PiecePrefab != null)
        RegisteredPrefabs[__0.PiecePrefab.name] = __0.PiecePrefab;
    }
    __result = true;
    return false;
  }

  private static bool CaptureLogError(string __0) { LoggedErrors.Add(__0); return false; }
  private static bool CaptureLogWarning(string __0) { LoggedWarnings.Add(__0); return false; }
  private static bool CaptureLogDebug(string __0) { LoggedDebugs.Add(__0); return false; }
  private static bool CaptureLogDev(string __0) { LoggedDevs.Add(__0); return false; }

  private static bool AssetBundle_LoadAsset(AssetBundle __instance, string __0, Type __1, ref UnityEngine.Object? __result)
  {
    if (__1 == typeof(GameObject))
    {
      if (PerBundleAssets.TryGetValue(__instance, out var bundleMap))
      {
        __result = bundleMap.TryGetValue(__0, out var scopedGo) ? scopedGo : null;
        return false;
      }

      if (BundleAssets.TryGetValue(__0, out var go))
      {
        __result = go;
        return false;
      }
    }
    __result = null;
    return false;
  }

  private static bool SpriteAtlas_GetSprite(string __0, ref Sprite? __result)
  {
    RequestedSprites.Add(__0);
    FakeSprites.TryGetValue(__0, out __result);
    return false;
  }

  // Texture / RenderTexture / Graphics / Sprite stubs
  private static bool Texture2D_Ctor(Texture2D __instance, int __0, int __1, TextureFormat __2, bool __3)
  {
    TextureStates[__instance] = new TextureState
    {
      Width = __0,
      Height = __1,
      Format = __2,
      Pixels = new Color[Math.Max(0, __0 * __1)]
    };
    return false;
  }

  private static bool Texture_GetWidth(Texture __instance, ref int __result)
  {
    if (__instance is Texture2D t2d && TextureStates.TryGetValue(t2d, out var ts))
    {
      __result = ts.Width;
      return false;
    }
    if (__instance is RenderTexture rt && RenderTextureStates.TryGetValue(rt, out var rts))
    {
      __result = rts.Width;
      return false;
    }
    __result = 0;
    return false;
  }

  private static bool Texture_GetHeight(Texture __instance, ref int __result)
  {
    if (__instance is Texture2D t2d && TextureStates.TryGetValue(t2d, out var ts))
    {
      __result = ts.Height;
      return false;
    }
    if (__instance is RenderTexture rt && RenderTextureStates.TryGetValue(rt, out var rts))
    {
      __result = rts.Height;
      return false;
    }
    __result = 0;
    return false;
  }

  private static bool RenderTexture_GetWidth(RenderTexture __instance, ref int __result)
    => Texture_GetWidth(__instance, ref __result);

  private static bool RenderTexture_GetHeight(RenderTexture __instance, ref int __result)
    => Texture_GetHeight(__instance, ref __result);

  private static bool Texture2D_GetPixelsAll(Texture2D __instance, ref Color[] __result)
  {
    if (!TextureStates.TryGetValue(__instance, out var ts))
    {
      __result = Array.Empty<Color>();
      return false;
    }
    if (!ts.Readable) throw new ArgumentException("Texture is not readable");
    __result = (Color[])ts.Pixels.Clone();
    return false;
  }

  private static bool Texture2D_GetPixelsRect(Texture2D __instance, int __0, int __1, int __2, int __3, ref Color[] __result)
  {
    if (!TextureStates.TryGetValue(__instance, out var ts))
    {
      __result = Array.Empty<Color>();
      return false;
    }
    if (!ts.Readable) throw new ArgumentException("Texture is not readable");
    if (_throwOnRectGetPixels) throw new InvalidOperationException("Simulated rect read failure");

    var output = new Color[__2 * __3];
    for (var row = 0; row < __3; row++)
    for (var col = 0; col < __2; col++)
    {
      var srcIndex = (__1 + row) * ts.Width + (__0 + col);
      output[row * __2 + col] = ts.Pixels[srcIndex];
    }
    __result = output;
    return false;
  }

  private static bool Texture2D_SetPixels(Texture2D __instance, Color[] __0)
  {
    if (!TextureStates.TryGetValue(__instance, out var ts))
    {
      ts = new TextureState();
      TextureStates[__instance] = ts;
    }
    ts.Pixels = (Color[])__0.Clone();
    return false;
  }

  private static bool Texture2D_Apply(Texture2D __instance, bool __0, bool __1)
  {
    if (TextureStates.TryGetValue(__instance, out var ts))
      ts.ApplyCalled = true;
    return false;
  }

  private static bool Texture2D_ReadPixels(Texture2D __instance, Rect __0, int __1, int __2)
  {
    if (_activeRenderTexture == null || !RenderTextureStates.TryGetValue(_activeRenderTexture, out var rts))
      return false;
    if (!TextureStates.TryGetValue(__instance, out var ts))
      return false;
    var w = Mathf.RoundToInt(__0.width);
    var h = Mathf.RoundToInt(__0.height);
    var dest = new Color[w * h];
    Array.Copy(rts.Pixels, dest, Math.Min(rts.Pixels.Length, dest.Length));
    ts.Pixels = dest;
    return false;
  }

  private static bool RenderTexture_GetTemporary(int __0, int __1, int __2, RenderTextureFormat __3, RenderTextureReadWrite __4, ref RenderTexture __result)
  {
    _renderTextureGetCalls++;
    var rt = (RenderTexture)RuntimeHelpers.GetUninitializedObject(typeof(RenderTexture));
    RenderTextureStates[rt] = new RenderTextureState
    {
      Width = __0,
      Height = __1,
      Pixels = new Color[Math.Max(0, __0 * __1)]
    };
    __result = rt;
    return false;
  }

  private static bool RenderTexture_ReleaseTemporary(RenderTexture __0)
  {
    _renderTextureReleaseCalls++;
    if (__0 != null && RenderTextureStates.TryGetValue(__0, out var rts))
      rts.Released = true;
    return false;
  }

  private static bool RenderTexture_GetActive(ref RenderTexture? __result)
  {
    __result = _activeRenderTexture;
    return false;
  }

  private static bool RenderTexture_SetActive(RenderTexture? __0)
  {
    _activeRenderTexture = __0;
    return false;
  }

  private static bool Graphics_Blit(Texture __0, RenderTexture __1)
  {
    _graphicsBlitCalls++;
    if (_throwOnBlit) throw new InvalidOperationException("Simulated blit failure");
    if (__0 is Texture2D src && TextureStates.TryGetValue(src, out var ts) &&
        RenderTextureStates.TryGetValue(__1, out var rts))
    {
      rts.Pixels = (Color[])ts.Pixels.Clone();
    }
    return false;
  }

  private static bool Sprite_Create(Texture2D __0, Rect __1, Vector2 __2, float __3, uint __4, SpriteMeshType __5, Vector4 __6, ref Sprite __result)
  {
    var sprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    SpriteStates[sprite] = new SpriteState
    {
      Texture = __0,
      Rect = __1,
      TextureRect = __1,
      NormalizedPivot = __2,
      Pivot = new Vector2(__2.x * __1.width, __2.y * __1.height),
      PixelsPerUnit = __3,
      Border = __6
    };
    __result = sprite;
    return false;
  }

  private static bool Sprite_GetTexture(Sprite __instance, ref Texture2D? __result)
  {
    __result = SpriteStates.TryGetValue(__instance, out var ss) ? ss.Texture : null;
    return false;
  }

  private static bool Sprite_GetTextureRect(Sprite __instance, ref Rect __result)
  {
    __result = SpriteStates.TryGetValue(__instance, out var ss) ? ss.TextureRect : default;
    return false;
  }

  private static bool Sprite_GetRect(Sprite __instance, ref Rect __result)
  {
    __result = SpriteStates.TryGetValue(__instance, out var ss) ? ss.Rect : default;
    return false;
  }

  private static bool Sprite_GetPivot(Sprite __instance, ref Vector2 __result)
  {
    __result = SpriteStates.TryGetValue(__instance, out var ss) ? ss.Pivot : Vector2.zero;
    return false;
  }

  private static bool Sprite_GetPixelsPerUnit(Sprite __instance, ref float __result)
  {
    __result = SpriteStates.TryGetValue(__instance, out var ss) ? ss.PixelsPerUnit : 100f;
    return false;
  }

  private static bool Sprite_GetBorder(Sprite __instance, ref Vector4 __result)
  {
    __result = SpriteStates.TryGetValue(__instance, out var ss) ? ss.Border : Vector4.zero;
    return false;
  }

  private static bool Sprite_GetPacked(Sprite __instance, ref bool __result)
  {
    __result = SpriteStates.TryGetValue(__instance, out var ss) && ss.Packed;
    return false;
  }

  private static bool Sprite_GetPackingRotation(Sprite __instance, ref SpritePackingRotation __result)
  {
    __result = SpriteStates.TryGetValue(__instance, out var ss) ? ss.PackingRotation : SpritePackingRotation.None;
    return false;
  }

  // Mesh / MeshFilter / MeshCollider stubs
  private static bool Mesh_Ctor(Mesh __instance)
  {
    MeshStates[__instance] = new MeshState();
    return false;
  }

  private static MeshState GetOrCreateMeshState(Mesh mesh)
  {
    if (!MeshStates.TryGetValue(mesh, out var ms))
    {
      ms = new MeshState();
      MeshStates[mesh] = ms;
    }
    return ms;
  }

  private static bool Mesh_GetVertices(Mesh __instance, ref Vector3[] __result)
  {
    var ms = GetOrCreateMeshState(__instance);
    if (ms.ThrowOnGetVertices) throw new InvalidOperationException("Simulated vertex read failure");
    __result = ms.Vertices;
    return false;
  }

  private static bool Mesh_SetVertices(Mesh __instance, Vector3[] __0)
  {
    GetOrCreateMeshState(__instance).Vertices = __0 ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_GetTriangles(Mesh __instance, ref int[] __result)
  {
    __result = GetOrCreateMeshState(__instance).Triangles;
    return false;
  }

  private static bool Mesh_SetTriangles(Mesh __instance, int[] __0)
  {
    GetOrCreateMeshState(__instance).Triangles = __0 ?? Array.Empty<int>();
    return false;
  }

  private static bool Mesh_GetNormals(Mesh __instance, ref Vector3[] __result)
  {
    __result = GetOrCreateMeshState(__instance).Normals;
    return false;
  }

  private static bool Mesh_SetNormals(Mesh __instance, Vector3[] __0)
  {
    GetOrCreateMeshState(__instance).Normals = __0 ?? Array.Empty<Vector3>();
    return false;
  }

  private static bool Mesh_RecalculateNormals(Mesh __instance)
  {
    GetOrCreateMeshState(__instance).RecalculateNormalsCalls++;
    return false;
  }

  private static bool Mesh_RecalculateBounds(Mesh __instance)
  {
    GetOrCreateMeshState(__instance).RecalculateBoundsCalls++;
    return false;
  }

  private static bool MeshFilter_GetSharedMesh(MeshFilter __instance, ref Mesh? __result)
  {
    MeshFilterMeshes.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool MeshFilter_SetSharedMesh(MeshFilter __instance, Mesh? __0)
  {
    MeshFilterMeshes[__instance] = __0;
    return false;
  }

  private static MeshColliderState GetOrCreateMeshColliderState(MeshCollider mc)
  {
    if (!MeshColliderStates.TryGetValue(mc, out var mcs))
    {
      mcs = new MeshColliderState();
      MeshColliderStates[mc] = mcs;
    }
    return mcs;
  }

  private static bool MeshCollider_GetSharedMesh(MeshCollider __instance, ref Mesh? __result)
  {
    __result = GetOrCreateMeshColliderState(__instance).SharedMesh;
    return false;
  }

  private static bool MeshCollider_SetSharedMesh(MeshCollider __instance, Mesh? __0)
  {
    GetOrCreateMeshColliderState(__instance).SharedMesh = __0;
    return false;
  }

  private static bool MeshCollider_GetConvex(MeshCollider __instance, ref bool __result)
  {
    __result = GetOrCreateMeshColliderState(__instance).Convex;
    return false;
  }

  private static bool MeshCollider_SetConvex(MeshCollider __instance, bool __0)
  {
    GetOrCreateMeshColliderState(__instance).Convex = __0;
    return false;
  }

  // ==================== Test asset helpers ====================

  private static GameObject BuildHullAsset(string name, bool withCollider = true, string? visualChildName = null, Mesh? visualMesh = null)
  {
    var go = new GameObject(name);
    if (withCollider)
      go.AddComponent<BoxCollider>();
    if (visualChildName != null)
    {
      var visual = new GameObject(visualChildName);
      visual.transform.SetParent(go.transform, false);
      if (visualMesh != null)
        visual.AddComponent<MeshFilter>().sharedMesh = visualMesh;
    }
    return go;
  }

  private static Mesh BuildCubeMesh()
  {
    var mesh = new Mesh();
    mesh.vertices = new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(0f, 1f, 0f),
      new Vector3(1f, 1f, 0f),
      new Vector3(0f, 0f, 1f),
      new Vector3(1f, 0f, 1f),
      new Vector3(0f, 1f, 1f),
      new Vector3(1f, 1f, 1f)
    };
    return mesh;
  }

  private static Sprite BuildSprite(
    string name,
    int width = 2,
    int height = 2,
    Color[]? pixels = null,
    Vector2? pivot = null,
    bool readable = true,
    bool packed = false,
    SpritePackingRotation packingRotation = SpritePackingRotation.None,
    bool withTexture = true)
  {
    Texture2D? tex = null;
    if (withTexture)
    {
      tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
      tex.name = $"{name}_tex";
      var ts = TextureStates[tex];
      ts.Readable = readable;
      ts.Pixels = pixels ?? Enumerable.Repeat(Color.white, width * height).ToArray();
    }

    var sprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    sprite.name = name;
    var pxPivot = pivot ?? new Vector2(width * 0.5f, height * 0.5f);
    SpriteStates[sprite] = new SpriteState
    {
      Texture = tex,
      Rect = new Rect(0f, 0f, width, height),
      TextureRect = new Rect(0f, 0f, width, height),
      Pivot = pxPivot,
      NormalizedPivot = new Vector2(pxPivot.x / width, pxPivot.y / height),
      PixelsPerUnit = 100f,
      Border = new Vector4(1f, 2f, 3f, 4f),
      Packed = packed,
      PackingRotation = packingRotation
    };
    return sprite;
  }

  private static void SeedDefaultV3Assets()
  {
    var standalone = BuildHullAsset("window_porthole_standalone");
    var trim = new GameObject("trim");
    trim.transform.SetParent(standalone.transform, false);
    var trimSnap = new GameObject("snap_trim");
    trimSnap.tag = PrefabRegistryHelpers.SnappointTag;
    trimSnap.transform.SetParent(trim.transform, false);
    LoadValheimVehicleAssets.ShipWindowPortholeStandalone = standalone;

    LoadValheimVehicleAssets.ShipWindowPortholeWall2x2 = BuildHullAsset("porthole_wall_2x2");
    LoadValheimVehicleAssets.ShipWindowPortholeWall4x4 = BuildHullAsset("porthole_wall_4x4");
    LoadValheimVehicleAssets.ShipWindowPortholeWall6x4 = BuildHullAsset("porthole_wall_6x4");
    LoadValheimVehicleAssets.ShipWindowPortholeWall8x4 = BuildHullAsset("porthole_wall_8x4");
    LoadValheimVehicleAssets.ShipWindowPortholeFloor4x4 = BuildHullAsset("porthole_floor_4x4");

    LoadValheimVehicleAssets.ShipHullWoodAsset = BuildHullWithNewWornBroken("hull_center_wood");
    LoadValheimVehicleAssets.ShipHullIronAsset = BuildHullWithNewWornBroken("hull_center_iron");
    LoadValheimVehicleAssets.ShipHullSlab2X2WoodAsset = BuildHullWithNewWornBroken("hull_slab_2x2_wood");
    LoadValheimVehicleAssets.ShipHullSlab2X2IronAsset = BuildHullWithNewWornBroken("hull_slab_2x2_iron");
    LoadValheimVehicleAssets.ShipHullSlab4X4WoodAsset = BuildHullWithNewWornBroken("hull_slab_4x4_wood");
    LoadValheimVehicleAssets.ShipHullSlab4X4IronAsset = BuildHullWithNewWornBroken("hull_slab_4x4_iron");
    LoadValheimVehicleAssets.ShipHullWall2X2WoodAsset = BuildHullWithNewWornBroken("hull_wall_2x2_wood");
    LoadValheimVehicleAssets.ShipHullWall2X2IronAsset = BuildHullWithNewWornBroken("hull_wall_2x2_iron");
    LoadValheimVehicleAssets.ShipHullWall4X4WoodAsset = BuildHullWithNewWornBroken("hull_wall_4x4_wood");
    LoadValheimVehicleAssets.ShipHullWall4X4IronAsset = BuildHullWithNewWornBroken("hull_wall_4x4_iron");
  }

  private static GameObject BuildHullWithNewWornBroken(string name, bool includeNew = true)
  {
    var go = BuildHullAsset(name);
    if (includeNew)
    {
      var newObj = new GameObject("new");
      newObj.transform.SetParent(go.transform, false);
      var snap = new GameObject("snap_new");
      snap.tag = PrefabRegistryHelpers.SnappointTag;
      snap.transform.SetParent(newObj.transform, false);
    }
    var worn = new GameObject("worn");
    worn.transform.SetParent(go.transform, false);
    var broken = new GameObject("broken");
    broken.transform.SetParent(go.transform, false);
    return go;
  }

  private static CustomPiece? FindPiece(string prefabName)
  {
    return AddedPieces.Find(p => p.PiecePrefab != null && p.PiecePrefab.name == prefabName);
  }

  private static MethodInfo GetPrivateMethod(string name)
  {
    return typeof(ShipHullPrefabRegistry).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)!;
  }

  // ==================== GetV4PrefabSizeVariant & GetInverseDirection ====================

  [TestCase("hull_wall_2x1_wood", PrefabNames.PrefabSizeVariant.TwoByOne)]
  [TestCase("hull_rail_straight_wood", PrefabNames.PrefabSizeVariant.TwoByTwo)]
  [TestCase("hull_floor_2x2_iron", PrefabNames.PrefabSizeVariant.TwoByTwo)]
  [TestCase("hull_floor_4x4_wood", PrefabNames.PrefabSizeVariant.FourByFour)]
  [TestCase("hull_seal_expander_left_iron", PrefabNames.PrefabSizeVariant.FourByFour)]
  [TestCase("hull_seal_bow_left_wood", PrefabNames.PrefabSizeVariant.TwoByThree)]
  [TestCase("hull_rib_aft_center_iron", PrefabNames.PrefabSizeVariant.TwoByThree)]
  [TestCase("hull_rib_expander_left_wood", PrefabNames.PrefabSizeVariant.FourByEight)]
  [TestCase("hull_bow_curved_left_iron", PrefabNames.PrefabSizeVariant.FourByEight)]
  [TestCase("hull_rib_wood", PrefabNames.PrefabSizeVariant.FourByFour)]
  [TestCase("hull_corner_custom", PrefabNames.PrefabSizeVariant.FourByFour)]
  [TestCase("hull_unknown_piece", PrefabNames.PrefabSizeVariant.None)]
  public void GetV4PrefabSizeVariant_ClassifiesExpectedSizeVariant(string prefabName, PrefabNames.PrefabSizeVariant expected)
  {
    var registry = new ShipHullPrefabRegistry();
    Assert.That(registry.GetV4PrefabSizeVariant(prefabName), Is.EqualTo(expected));
  }

  [Test]
  public void GetInverseDirection_SwapsLeftAndRight()
  {
    var registry = new ShipHullPrefabRegistry();
    Assert.That(registry.GetInverseDirection(PrefabNames.DirectionVariant.Left), Is.EqualTo(PrefabNames.DirectionVariant.Right));
    Assert.That(registry.GetInverseDirection(PrefabNames.DirectionVariant.Right), Is.EqualTo(PrefabNames.DirectionVariant.Left));
  }

  // ==================== OnRegister & RegisterV3Prefabs ====================

  [Test]
  public void OnRegister_RegistersAllV4V3AndInversePrefabsWithAliasesIconsAndColliders()
  {
    foreach (var name in V4HullNames.Keys)
    {
      if (name == "hull_floor_2x2_wood")
      {
        // No collider + Visual child with valid cube mesh -> triggers convex hull generation.
        BundleAssets[$"{name}.prefab"] = BuildHullAsset(name, withCollider: false, visualChildName: "Visual", visualMesh: BuildCubeMesh());
      }
      else if (name == "hull_floor_2x2_iron")
      {
        // No collider + no Visual child -> triggers debug log branch.
        BundleAssets[$"{name}.prefab"] = BuildHullAsset(name, withCollider: false);
      }
      else
      {
        var go = BuildHullAsset(name);
        var child = new GameObject("child_part");
        child.transform.SetParent(go.transform, false);
        child.transform.localPosition = new Vector3(1f, 2f, 3f);
        BundleAssets[$"{name}.prefab"] = go;
      }
    }

    // Exercise all TryCreateInverseIcon branches during OnRegister
    var topColor = new Color(1f, 0f, 0f, 1f);
    var bottomColor = new Color(0f, 0f, 1f, 1f);
    FakeSprites["hull_bow_curved_right_wood"] = BuildSprite(
      "hull_bow_curved_right_wood",
      width: 2,
      height: 2,
      pixels: new[] { bottomColor, bottomColor, topColor, topColor },
      pivot: new Vector2(1f, 0.5f),
      readable: true);
    FakeSprites["hull_bow_tri_right_wood"] = BuildSprite(
      "hull_bow_tri_right_wood",
      width: 2,
      height: 2,
      pixels: new[] { bottomColor, bottomColor, topColor, topColor },
      readable: false);
    FakeSprites["hull_rib_wood"] = BuildSprite(
      "hull_rib_wood",
      packed: true,
      packingRotation: SpritePackingRotation.FlipHorizontal);
    FakeSprites["hull_bow_center_iron"] = BuildSprite("hull_bow_center_iron", withTexture: false);
    FakeSprites[SpriteNames.ErrorIcon] = BuildSprite(SpriteNames.ErrorIcon);

    PrefabConfig.SortModePieceMenuItemsByMaterial.Value = true;

    var registry = new ShipHullPrefabRegistry();
    registry.OnRegister();

    // 64 v4 hulls + 20 inverse variants + 5 porthole windows + 4 v3 slab/wall pieces = 93
    Assert.That(AddedPieces, Has.Count.EqualTo(93),
      () => $"Errors:\n{string.Join("\n", LoggedErrors)}\nWarnings:\n{string.Join("\n", LoggedWarnings)}");

    // Material sorting places all wood v4 pieces before iron v4 pieces (among first 84 registered)
    var firstIronIdx = AddedPieces.FindIndex(p => p.PiecePrefab.name.Contains("_iron"));
    var lastWoodV4Idx = AddedPieces.FindLastIndex(p => p.PiecePrefab.name.StartsWith($"{PrefabNames.ValheimVehiclesPrefix}_hull_") && p.PiecePrefab.name.Contains("_wood"));
    Assert.That(firstIronIdx, Is.GreaterThan(lastWoodV4Idx));

    // Prefab alias registered for v4 hulls
    Assert.That(
      PrefabRegistryController.ResolveAliasedHash(PowerPrefabNames.GetStableHashCode("hull_floor_4x4_iron")),
      Is.EqualTo(PowerPrefabNames.GetStableHashCode($"{PrefabNames.ValheimVehiclesPrefix}_hull_floor_4x4_iron")));

    // Verify convex hull generated for hull_floor_2x2_wood Visual child
    var floorWood = FindPiece($"{PrefabNames.ValheimVehiclesPrefix}_hull_floor_2x2_wood")!;
    Assert.That(floorWood, Is.Not.Null);
    var visualMc = floorWood.PiecePrefab.transform.Find("Visual").GetComponent<MeshCollider>();
    Assert.That(visualMc, Is.Not.Null);
    Assert.That(visualMc.convex, Is.False);
    Assert.That(visualMc.sharedMesh, Is.Not.Null);
    Assert.That(visualMc.sharedMesh.name, Is.EqualTo($"generated_mesh_{floorWood.PiecePrefab.name}"));
    Assert.That(MeshStates[visualMc.sharedMesh].RecalculateNormalsCalls, Is.EqualTo(1));
    Assert.That(MeshStates[visualMc.sharedMesh].RecalculateBoundsCalls, Is.EqualTo(1));

    // Missing Visual child logged debug message
    Assert.That(LoggedDebugs, Does.Contain("Failed to find visual to add collider to"));

    // Readable inverse icon flipped pixels vertically and flipped normalized pivot Y (1 - 0.25 = 0.75)
    var curvedLeftInv = FindPiece($"{PrefabNames.ValheimVehiclesPrefix}_hull_bow_curved_left_wood_inverse")!;
    Assert.That(curvedLeftInv, Is.Not.Null);
    var invIcon = curvedLeftInv.PiecePrefab.GetComponent<Piece>().m_icon;
    Assert.That(invIcon, Is.Not.SameAs(FakeSprites["hull_bow_curved_right_wood"]));
    var invState = SpriteStates[invIcon];
    Assert.That(invState.NormalizedPivot.x, Is.EqualTo(0.5f).Within(1e-4f));
    Assert.That(invState.NormalizedPivot.y, Is.EqualTo(0.75f).Within(1e-4f));
    Assert.That(TextureStates[invState.Texture!].Pixels[0], Is.EqualTo(topColor));
    Assert.That(TextureStates[invState.Texture!].Pixels[2], Is.EqualTo(bottomColor));
    Assert.That(TextureStates[invState.Texture!].ApplyCalled, Is.True);

    // Non-readable inverse icon used RenderTexture blit fallback and released temporary RT
    Assert.That(_renderTextureGetCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_graphicsBlitCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_renderTextureReleaseCalls, Is.EqualTo(_renderTextureGetCalls));

    // Packed/rotated sprite was NOT flipped and logged a warning
    var ribWoodInv = FindPiece($"{PrefabNames.ValheimVehiclesPrefix}_hull_rib_wood_inverse")!;
    Assert.That(ribWoodInv.PiecePrefab.GetComponent<Piece>().m_icon, Is.SameAs(FakeSprites["hull_rib_wood"]));
    Assert.That(LoggedWarnings.Any(w => w.Contains("packed/rotated")), Is.True);

    // Textureless sprite returned original sprite safely
    var bowCenterIronInv = FindPiece($"{PrefabNames.ValheimVehiclesPrefix}_hull_bow_center_iron_inverse")!;
    Assert.That(bowCenterIronInv.PiecePrefab.GetComponent<Piece>().m_icon, Is.SameAs(FakeSprites["hull_bow_center_iron"]));

    // Inverse top-level layout transformed child via (0,4,0) pivot rotated (180,180,0) and removed pivot
    Assert.That(curvedLeftInv.PiecePrefab.transform.Find("__inverse_pivot__"), Is.Null);
    var invChild = curvedLeftInv.PiecePrefab.transform.Find("child_part");
    Assert.That(invChild, Is.Not.Null);
    Assert.That(invChild.localPosition.x, Is.EqualTo(-1f).Within(1e-3f));
    Assert.That(invChild.localPosition.y, Is.EqualTo(2f).Within(1e-3f));
    Assert.That(invChild.localPosition.z, Is.EqualTo(3f).Within(1e-3f));

    // Categories verified
    Assert.That(CapturedPieceConfigs[$"{PrefabNames.ValheimVehiclesPrefix}_hull_floor_4x4_iron"].Category,
      Is.EqualTo(VehicleHammerTableCategories.Hull));
    Assert.That(CapturedPieceConfigs[PrefabNames.WindowWallPorthole2x2Prefab].Category,
      Is.EqualTo(VehicleHammerTableCategories.Structure));
    Assert.That(CapturedPieceConfigs[PrefabNames.GetHullSlabName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo)].Category,
      Is.EqualTo(VehicleHammerTableCategories.Deprecated));

    // Floor window health is halved (500 * 6 / 2 = 1500)
    var floorWindow = FindPiece(PrefabNames.WindowFloorPorthole4x4Prefab)!;
    Assert.That(floorWindow.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(1500f));
  }

  // ==================== RegisterHullV4Prefab error & edge cases ====================

  [Test]
  public void RegisterHullV4Prefab_MissingAsset_LogsWarningAndDoesNotRegister()
  {
    var registry = new ShipHullPrefabRegistry();
    var data = new ShipHullPrefabRegistry.TranslationData { Name = "n", Description = "d" };

    registry.RegisterHullV4Prefab("missing_hull_wood", data, HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo);

    Assert.That(AddedPieces, Is.Empty);
    Assert.That(LoggedWarnings.Any(w => w.Contains("Failed to find prefab asset")), Is.True);
  }

  [Test]
  public void RegisterHullV4Prefab_DuplicatePieceData_LogsWarningAndSkips()
  {
    var assetName = "hull_floor_2x2_wood";
    var prefabName = $"{PrefabNames.ValheimVehiclesPrefix}_{assetName}";
    BundleAssets[$"{assetName}.prefab"] = BuildHullAsset(assetName);
    PrefabRegistryHelpers.PieceDataDictionary.Add(prefabName, new PrefabRegistryHelpers.PieceData { Name = "existing" });

    var registry = new ShipHullPrefabRegistry();
    registry.RegisterHullV4Prefab(assetName, new ShipHullPrefabRegistry.TranslationData { Name = "n", Description = "d" },
      HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo);

    Assert.That(AddedPieces, Is.Empty);
    Assert.That(LoggedWarnings.Any(w => w.Contains("Already registered")), Is.True);
  }

  [Test]
  public void RegisterHullV4Prefab_WhenCloneThrows_LogsErrorAndDoesNotThrow()
  {
    var assetName = "hull_floor_2x2_wood";
    BundleAssets[$"{assetName}.prefab"] = BuildHullAsset(assetName);
    _throwOnCreateClonedPrefab = true;

    var registry = new ShipHullPrefabRegistry();
    Assert.DoesNotThrow(() =>
      registry.RegisterHullV4Prefab(assetName, new ShipHullPrefabRegistry.TranslationData { Name = "n", Description = "d" },
        HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo));

    Assert.That(LoggedErrors.Any(e => e.Contains("Error while registering for HullRibProw")), Is.True);
  }

  [Test]
  public void RegisterHullV4Prefab_InverseIconFailures_FallBackToOriginalSpriteAndLogWarning()
  {
    // 1. RenderTexture blit throws -> TryCreateReadableTexture returns null
    var assetName = "hull_rib_wood";
    BundleAssets[$"{assetName}.prefab"] = BuildHullAsset(assetName);
    var nonReadable = BuildSprite(assetName, readable: false);
    FakeSprites[assetName] = nonReadable;
    _throwOnBlit = true;

    var registry = new ShipHullPrefabRegistry();
    registry.RegisterHullV4Prefab(assetName, new ShipHullPrefabRegistry.TranslationData { Name = "n", Description = "d" },
      HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour);

    var invRib = FindPiece($"{PrefabNames.ValheimVehiclesPrefix}_{assetName}_inverse")!;
    Assert.That(invRib.PiecePrefab.GetComponent<Piece>().m_icon, Is.SameAs(nonReadable));
    Assert.That(LoggedWarnings.Any(w => w.Contains("Failed to create readable texture copy")), Is.True);

    // 2. Rect GetPixels throws inside TryCreateInverseIcon -> outer catch falls back to original sprite
    _throwOnBlit = false;
    _throwOnRectGetPixels = true;
    var assetName2 = "hull_rib_iron";
    BundleAssets[$"{assetName2}.prefab"] = BuildHullAsset(assetName2);
    var rectFail = BuildSprite(assetName2, readable: true);
    FakeSprites[assetName2] = rectFail;

    registry.RegisterHullV4Prefab(assetName2, new ShipHullPrefabRegistry.TranslationData { Name = "n", Description = "d" },
      HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour);

    _throwOnRectGetPixels = false;
    var invRibIron = FindPiece($"{PrefabNames.ValheimVehiclesPrefix}_{assetName2}_inverse")!;
    Assert.That(invRibIron.PiecePrefab.GetComponent<Piece>().m_icon, Is.SameAs(rectFail));
    Assert.That(LoggedWarnings.Any(w => w.Contains("Failed to flip inverse icon")), Is.True);
  }

  // ==================== RegisterHullProwSeal & window helpers ====================

  [Test]
  public void RegisterHullProwSeal_HandlesMissingAssetAndRegistersWithErrorIconFallback()
  {
    ShipHullPrefabRegistry.RegisterHullProwSeal();
    Assert.That(AddedPieces, Is.Empty);
    Assert.That(LoggedWarnings.Any(w => w.Contains("Failed to load Valheim Prow Seal")), Is.True);

    BundleAssets["hull_prow_seal_iron"] = BuildHullAsset("hull_prow_seal_iron");
    FakeSprites[SpriteNames.ErrorIcon] = BuildSprite(SpriteNames.ErrorIcon);

    ShipHullPrefabRegistry.RegisterHullProwSeal();

    var prefabName = $"{PrefabNames.HullRibProwSeal}_{HullMaterial.Iron}";
    var piece = FindPiece(prefabName)!;
    Assert.That(piece, Is.Not.Null);
    Assert.That(piece.PiecePrefab.GetComponent<Piece>().m_icon, Is.SameAs(FakeSprites[SpriteNames.ErrorIcon]));
    Assert.That(piece.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(500f * 16));
    Assert.That(CapturedPieceConfigs[prefabName].Category, Is.EqualTo(VehicleHammerTableCategories.Deprecated));
  }

  [Test]
  public void RegisterWindowPortholeMethods_ConfigureExpectedHealthCategoriesAndHoistedSnappoints()
  {
    ShipHullPrefabRegistry.RegisterWindowPortholeIronStandalone();
    ShipHullPrefabRegistry.RegisterWindowWallPorthole2x2Iron();
    ShipHullPrefabRegistry.RegisterWindowWallPorthole4x4Iron();
    ShipHullPrefabRegistry.RegisterWindowWallPorthole6x4Iron();
    ShipHullPrefabRegistry.RegisterWindowWallPorthole8x4Iron();
    ShipHullPrefabRegistry.RegisterWindowFloorPorthole4x4Iron();

    var standalone = FindPiece(PrefabNames.WindowPortholeStandalonePrefab)!;
    Assert.That(standalone.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(500f));
    Assert.That(standalone.PiecePrefab.transform.Find("snap_trim"), Is.Not.Null);
    Assert.That(standalone.PiecePrefab.transform.Find("snap_trim").gameObject.activeSelf, Is.False);
    Assert.That(CapturedPieceConfigs[PrefabNames.WindowPortholeStandalonePrefab].Category,
      Is.EqualTo(VehicleHammerTableCategories.Deprecated));

    Assert.That(FindPiece(PrefabNames.WindowWallPorthole2x2Prefab)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(1000f));
    Assert.That(FindPiece(PrefabNames.WindowWallPorthole4x4Prefab)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(2000f));
    Assert.That(FindPiece(PrefabNames.WindowWallPorthole6x4Prefab)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(3000f));
    Assert.That(FindPiece(PrefabNames.WindowWallPorthole8x4Prefab)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(4000f));
    Assert.That(FindPiece(PrefabNames.WindowFloorPorthole4x4Prefab)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(1500f));
  }

  // ==================== GetRequirements & SetHullWnt ====================

  [Test]
  public void GetRequirements_UsesRecipeConfigWhenPresent_AndFallsBackWhenEmpty()
  {
    var ironReqs = ShipHullPrefabRegistry.GetRequirements(HullMaterial.Iron, 8);
    Assert.That(ironReqs.Select(r => (r.Item, r.Amount)), Is.EquivalentTo(new[]
    {
      ("Iron", 2),
      ("Bronze", 2),
      ("BronzeNails", 8),
      ("YggdrasilWood", 8)
    }));

    var woodReqs = ShipHullPrefabRegistry.GetRequirements(HullMaterial.Wood, 4);
    Assert.That(woodReqs.Select(r => (r.Item, r.Amount)), Is.EquivalentTo(new[] { ("Wood", 8) }));

    // Zero out ratios so PrefabRecipeConfig returns empty arrays -> triggers fallback switch
    PrefabRecipeConfig.HullMaterialIronRatio.Value = 0f;
    PrefabRecipeConfig.HullMaterialBronzeRatio.Value = 0f;
    PrefabRecipeConfig.HullMaterialNailsRatio.Value = 0f;
    PrefabRecipeConfig.HullMaterialYggdrasilWoodRatio.Value = 0f;
    PrefabRecipeConfig.HullMaterialWoodRatio.Value = 0f;

    var fallbackIron = ShipHullPrefabRegistry.GetRequirements(HullMaterial.Iron, 8);
    Assert.That(fallbackIron.Select(r => (r.Item, r.Amount)), Is.EquivalentTo(new[]
    {
      ("Iron", 2),
      ("Bronze", 2),
      ("BronzeNails", 16),
      ("YggdrasilWood", 8)
    }));

    var fallbackWood = ShipHullPrefabRegistry.GetRequirements(HullMaterial.Wood, 6);
    Assert.That(fallbackWood.Select(r => (r.Item, r.Amount)), Is.EquivalentTo(new[] { ("Wood", 12) }));

    var fallbackUnknown = ShipHullPrefabRegistry.GetRequirements("obsidian", 4);
    Assert.That(fallbackUnknown, Is.Empty);
    Assert.That(LoggedWarnings.Count(w => w.Contains("deprecated material method")), Is.EqualTo(3));
  }

  [Test]
  public void SetHullWnt_ConfiguresWoodAndIronEffectsNoiseAndImmunities()
  {
    var woodGo = new GameObject("wood_hull");
    var woodWnt = woodGo.AddComponent<WearNTear>();
    ShipHullPrefabRegistry.SetHullWnt(woodWnt, HullMaterial.Wood);

    Assert.That(woodWnt.m_supports, Is.True);
    Assert.That((float)WntSupportField.GetValue(woodWnt)!, Is.EqualTo(2000f));
    Assert.That(woodWnt.m_noSupportWear, Is.True);
    Assert.That(WntRoofField.GetValue(woodWnt), Is.SameAs(woodGo));
    Assert.That(woodWnt.m_noRoofWear, Is.False);
    Assert.That(woodWnt.m_hitEffect, Is.SameAs(_woodHitEffect));
    Assert.That(woodWnt.m_switchEffect, Is.SameAs(_woodSwitchEffect));
    Assert.That(woodWnt.m_hitNoise, Is.EqualTo(1.5f));
    Assert.That(woodWnt.m_burnable, Is.True);
    Assert.That(woodWnt.m_ashDamageImmune, Is.False);

    var ironGo = new GameObject("iron_hull");
    var ironWnt = ironGo.AddComponent<WearNTear>();
    ShipHullPrefabRegistry.SetHullWnt(ironWnt, HullMaterial.Iron);

    Assert.That(ironWnt.m_hitEffect, Is.SameAs(_ironHitEffect));
    Assert.That(ironWnt.m_switchEffect, Is.SameAs(_ironSwitchEffect));
    Assert.That(ironWnt.m_hitNoise, Is.EqualTo(3.5f));
    Assert.That(ironWnt.m_burnable, Is.False);
    Assert.That(ironWnt.m_ashDamageImmune, Is.True);
  }

  // ==================== Legacy hull rib / corner / prow / experimental methods ====================

  [Test]
  public void RegisterHullRibCorner_CoversMissingSuccessAndExceptionPaths()
  {
    var registry = new ShipHullPrefabRegistry();
    registry.RegisterInverseHullRibCorner(HullMaterial.Wood, PrefabNames.DirectionVariant.Left);

    // Missing asset
    registry.RegisterHullRibCorner(HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(LoggedErrors.Any(e => e.Contains("Failed to load")), Is.True);

    // Success
    var assetName = LoadValheimVehicleAssets.GetShipHullRibCornerAssetName(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    var asset = BuildHullAsset(assetName);
    var mesh = new GameObject("mesh");
    mesh.transform.SetParent(asset.transform, false);
    BundleAssets[$"{assetName}.prefab"] = asset;

    registry.RegisterHullRibCorner(HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    var prefabName = PrefabNames.GetHullRibCornerName(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(FindPiece(prefabName), Is.Not.Null);
    Assert.That(FindPiece(prefabName)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(2000f));

    // Exception
    _throwOnCreateClonedPrefab = true;
    var woodAsset = LoadValheimVehicleAssets.GetShipHullRibCornerAssetName(
      HullMaterial.Wood, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    BundleAssets[$"{woodAsset}.prefab"] = BuildHullAsset(woodAsset);
    registry.RegisterHullRibCorner(HullMaterial.Wood, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(LoggedErrors.Any(e => e.Contains("Error while registering for HullRibCorner")), Is.True);
  }

  [Test]
  public void RegisterHullCornerFloor_CoversMissingSuccessAndExceptionPaths()
  {
    var registry = new ShipHullPrefabRegistry();

    // Missing asset
    registry.RegisterHullCornerFloor(HullMaterial.Wood, PrefabNames.DirectionVariant.Left, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(LoggedErrors.Any(e => e.Contains("Failed to load")), Is.True);

    // Success
    var assetName = LoadValheimVehicleAssets.GetShipHullCornerFloorAssetName(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    var asset = BuildHullAsset(assetName);
    var mesh = new GameObject("mesh");
    mesh.transform.SetParent(asset.transform, false);
    BundleAssets[$"{assetName}.prefab"] = asset;

    registry.RegisterHullCornerFloor(HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    var prefabName = PrefabNames.GetHullRibCornerFloorName(
      HullMaterial.Iron, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(FindPiece(prefabName), Is.Not.Null);
    Assert.That(FindPiece(prefabName)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(500f));

    // Exception
    _throwOnCreateClonedPrefab = true;
    var woodAsset = LoadValheimVehicleAssets.GetShipHullCornerFloorAssetName(
      HullMaterial.Wood, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    BundleAssets[$"{woodAsset}.prefab"] = BuildHullAsset(woodAsset);
    registry.RegisterHullCornerFloor(HullMaterial.Wood, PrefabNames.DirectionVariant.Right, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(LoggedErrors.Any(e => e.Contains("Error while registering for HullRibCorner")), Is.True);
  }

  [Test]
  public void RegisterCornerWindow_CoversMissingAndSuccessPaths()
  {
    var registry = new ShipHullPrefabRegistry();
    registry.RegisterCornerWindow("corner_window_missing");
    Assert.That(LoggedErrors.Any(e => e.Contains("Failed to load corner_window_missing.prefab")), Is.True);

    BundleAssets["corner_window_iron.prefab"] = BuildHullAsset("corner_window_iron");
    registry.RegisterCornerWindow("corner_window_iron");

    var prefabName = $"{PrefabNames.ValheimVehiclesPrefix}_corner_window_iron";
    Assert.That(FindPiece(prefabName), Is.Not.Null);
    Assert.That(FindPiece(prefabName)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(500f * 32));
    Assert.That(LoggedDebugs, Does.Contain("Successfully registered double hull prow"));
  }

  [Test]
  public void RegisterHullProwSpecialVariant_CoversMissingDuplicateSuccessAndException()
  {
    var registry = new ShipHullPrefabRegistry();

    // Missing asset
    registry.RegisterHullProwSpecialVariant(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByEight, PrefabNames.DirectionVariant.Left, "cutter");
    Assert.That(LoggedWarnings.Any(w => w.Contains("Failed to find prefab asset")), Is.True);

    // Success with ErrorIcon fallback
    var assetName = LoadValheimVehicleAssets.GetShipProwRibSpecialVariantAssetName(
      HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByEight, PrefabNames.DirectionVariant.Left, "cutter");
    BundleAssets[$"{assetName}.prefab"] = BuildHullAsset(assetName);
    FakeSprites[SpriteNames.ErrorIcon] = BuildSprite(SpriteNames.ErrorIcon);

    registry.RegisterHullProwSpecialVariant(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByEight, PrefabNames.DirectionVariant.Left, "cutter");
    var prefabName = PrefabNames.GetHullProwRibVariants(
      HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByEight, PrefabNames.DirectionVariant.Left, "cutter");
    Assert.That(FindPiece(prefabName), Is.Not.Null);
    Assert.That(FindPiece(prefabName)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(500f * 32));

    // Duplicate
    registry.RegisterHullProwSpecialVariant(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByEight, PrefabNames.DirectionVariant.Left, "cutter");
    Assert.That(LoggedWarnings.Any(w => w.Contains("Already registered")), Is.True);

    // Exception
    _throwOnCreateClonedPrefab = true;
    var asset2 = LoadValheimVehicleAssets.GetShipProwRibSpecialVariantAssetName(
      HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour, null, "smooth");
    BundleAssets[$"{asset2}.prefab"] = BuildHullAsset(asset2);
    registry.RegisterHullProwSpecialVariant(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour, null, "smooth");
    Assert.That(LoggedErrors.Any(e => e.Contains("Error while registering for HullRibProw")), Is.True);
  }

  [Test]
  public void RegisterHullProw_CoversSuccessDuplicateAndException()
  {
    var registry = new ShipHullPrefabRegistry();
    var assetName = LoadValheimVehicleAssets.GetShipProwAssetName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour);
    BundleAssets[$"{assetName}.prefab"] = BuildHullAsset(assetName);
    FakeSprites[SpriteNames.ErrorIcon] = BuildSprite(SpriteNames.ErrorIcon);

    registry.RegisterHullProw(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour);
    var prefabName = PrefabNames.GetHullProwVariants(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(FindPiece(prefabName), Is.Not.Null);
    Assert.That(FindPiece(prefabName)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(500f * 16));

    // Duplicate
    registry.RegisterHullProw(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(LoggedWarnings.Any(w => w.Contains("Already registered")), Is.True);

    // Exception
    _throwOnCreateClonedPrefab = true;
    var woodAsset = LoadValheimVehicleAssets.GetShipProwAssetName(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo);
    BundleAssets[$"{woodAsset}.prefab"] = BuildHullAsset(woodAsset);
    registry.RegisterHullProw(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo);
    Assert.That(LoggedErrors.Any(e => e.Contains("Error while registering for HullRib")), Is.True);
  }

  [Test]
  public void RegisterAngularWallsAndExperimentalHullPieces_RegisterExpectedPrefabsAndHandleErrors()
  {
    var registry = new ShipHullPrefabRegistry();
    BundleAssets["hull_wall_angular_45.prefab"] = BuildHullAsset("hull_wall_angular_45");
    BundleAssets["hull_wall_angular_45_seal.prefab"] = BuildHullAsset("hull_wall_angular_45_seal");
    BundleAssets["hull_wall_angular_45_seal_inverse.prefab"] = BuildHullAsset("hull_wall_angular_45_seal_inverse");
    BundleAssets["exp_hull_test.prefab"] = BuildHullAsset("exp_hull_test");
    FakeSprites[SpriteNames.ExperimentIcon] = BuildSprite(SpriteNames.ExperimentIcon);

    registry.RegisterHullWallAngular45();
    registry.RegisterHullWallAngular45Seal();
    registry.RegisterHullWallAngular45SealInverse();
    registry.RegisterExperimentalHullPiece("exp_hull_test");

    Assert.That(FindPiece("Valheim_Vehicles_HullWallAngular_45")!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(400f));
    Assert.That(FindPiece("Valheim_Vehicles_HullWallAngular_45_seal")!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(400f));
    Assert.That(FindPiece("Valheim_Vehicles_HullWallAngular_45_seal_inverse")!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(400f));
    var expPiece = FindPiece("exp_hull_test")!;
    Assert.That(expPiece.PiecePrefab.GetComponent<Piece>().m_icon, Is.SameAs(FakeSprites[SpriteNames.ExperimentIcon]));

    // Exception path
    _throwOnCreateClonedPrefab = true;
    BundleAssets["exp_hull_fail.prefab"] = BuildHullAsset("exp_hull_fail");
    registry.RegisterExperimentalHullPiece("exp_hull_fail");
    Assert.That(LoggedErrors.Any(e => e.Contains("Error registering")), Is.True);
  }

  // ==================== Convex hull generation ====================

  [Test]
  public void GenerateConvexHullMeshFromMeshFilters_CoversEmptyDegenerateExceptionAndReuseCollider()
  {
    var registry = new ShipHullPrefabRegistry();
    var prefab = new GameObject("test_hull");
    var meshObj = new GameObject("Visual");
    meshObj.transform.SetParent(prefab.transform, false);

    // 1. Null meshObject in GenerateMeshFromConvexOutput is a safe no-op
    Assert.DoesNotThrow(() =>
      registry.GenerateMeshFromConvexOutput(null!, Array.Empty<Vector3>(), Array.Empty<int>(), Array.Empty<Vector3>()));

    // 2. MeshFilter with null sharedMesh -> no MeshCollider added
    var mf = meshObj.AddComponent<MeshFilter>();
    registry.GenerateConvexHullMeshFromMeshFilters(prefab, meshObj);
    Assert.That(meshObj.GetComponent<MeshCollider>(), Is.Null);

    // 3. Degenerate coplanar mesh -> warning logged, no MeshCollider added
    var flatMesh = new Mesh();
    flatMesh.vertices = new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(0f, 0f, 1f)
    };
    mf.sharedMesh = flatMesh;
    registry.GenerateConvexHullMeshFromMeshFilters(prefab, meshObj);
    Assert.That(meshObj.GetComponent<MeshCollider>(), Is.Null);
    Assert.That(LoggedWarnings.Any(w => w.Contains("Cannot generate a solid convex hull")), Is.True);

    // 4. Valid cube mesh -> adds MeshCollider
    mf.sharedMesh = BuildCubeMesh();
    registry.GenerateConvexHullMeshFromMeshFilters(prefab, meshObj);
    var mc = meshObj.GetComponent<MeshCollider>();
    Assert.That(mc, Is.Not.Null);
    Assert.That(mc.convex, Is.False);
    Assert.That(mc.sharedMesh, Is.Not.Null);

    // 5. Re-running reuses the existing MeshCollider
    var prevMesh = mc.sharedMesh;
    registry.GenerateConvexHullMeshFromMeshFilters(prefab, meshObj);
    Assert.That(meshObj.GetComponents<MeshCollider>(), Has.Length.EqualTo(1));
    Assert.That(mc.sharedMesh, Is.Not.SameAs(prevMesh));

    // 6. Exception inside hull generation -> error logged and swallowed
    ShipHullPrefabRegistry.convexHullCalculator = null!;
    Assert.DoesNotThrow(() => registry.GenerateConvexHullMeshFromMeshFilters(prefab, meshObj));
    Assert.That(LoggedErrors.Any(e => e.Contains("Error with generating convex hull")), Is.True);
  }

  // ==================== SetupHullPrefab, RegisterHullRib, GetShipHullAssetByMaterial, RegisterHull ====================

  [Test]
  public void SetupHullPrefab_WhenGetPieceTableNameThrows_LogsErrorAndDoesNotThrow()
  {
    _throwOnGetPieceTableName = true;
    var setup = GetPrivateMethod("SetupHullPrefab");
    var go = new GameObject("fail_setup");

    Assert.DoesNotThrow(() =>
      setup.Invoke(null, new object?[] { go, "fail_setup", HullMaterial.Iron, 4, null, null, "InvalidCategory" }));

    Assert.That(LoggedErrors.Any(e => e.Contains("Failed to setupHullPrefab")), Is.True);
  }

  [Test]
  public void RegisterHullRib_CoversMissingSuccessDuplicateAndExceptionPaths()
  {
    var method = GetPrivateMethod("RegisterHullRib");

    // Missing asset (also registers PieceData)
    method.Invoke(null, new object[] { HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour });
    Assert.That(AddedPieces, Is.Empty);

    // Duplicate PieceData + asset WITH "new" child
    var assetName = LoadValheimVehicleAssets.GetShipHullRibAssetName(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour);
    BundleAssets[$"{assetName}.prefab"] = BuildHullWithNewWornBroken(assetName, includeNew: true);
    method.Invoke(null, new object[] { HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour });
    var prefabName = PrefabNames.GetHullRibName(HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour);
    Assert.That(FindPiece(prefabName), Is.Not.Null);
    Assert.That(FindPiece(prefabName)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(800f));

    // Asset WITHOUT "new" child falls back to prefab.transform
    var ironAssetName = LoadValheimVehicleAssets.GetShipHullRibAssetName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo);
    BundleAssets[$"{ironAssetName}.prefab"] = BuildHullWithNewWornBroken(ironAssetName, includeNew: false);
    method.Invoke(null, new object[] { HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo });
    var ironPrefabName = PrefabNames.GetHullRibName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo);
    Assert.That(FindPiece(ironPrefabName), Is.Not.Null);
    Assert.That(FindPiece(ironPrefabName)!.PiecePrefab.GetComponent<WearNTear>().m_health, Is.EqualTo(4000f));

    // Exception path
    _throwOnCreateClonedPrefab = true;
    var failAssetName = LoadValheimVehicleAssets.GetShipHullRibAssetName(HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour);
    BundleAssets[$"{failAssetName}.prefab"] = BuildHullAsset(failAssetName);
    method.Invoke(null, new object[] { HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour });
    Assert.That(LoggedErrors.Any(e => e.Contains("Error registering RegisterHullRib")), Is.True);
  }

  [Test]
  public void GetShipHullAssetByMaterial_ReturnsMatchingAssetForAllWallSlabAndCenterVariants()
  {
    var method = GetPrivateMethod("GetShipHullAssetByMaterial");
    GameObject Call(string prefabName, string mat, PrefabNames.PrefabSizeVariant size) =>
      (GameObject)method.Invoke(null, new object[] { prefabName, mat, size })!;

    Assert.That(Call(PrefabNames.HullWall, HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour), Is.SameAs(LoadValheimVehicleAssets.ShipHullWall4X4IronAsset));
    Assert.That(Call(PrefabNames.HullWall, HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour), Is.SameAs(LoadValheimVehicleAssets.ShipHullWall4X4WoodAsset));
    Assert.That(Call(PrefabNames.HullWall, HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo), Is.SameAs(LoadValheimVehicleAssets.ShipHullWall2X2IronAsset));
    Assert.That(Call(PrefabNames.HullWall, HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo), Is.SameAs(LoadValheimVehicleAssets.ShipHullWall2X2WoodAsset));

    Assert.That(Call(PrefabNames.HullSlab, HullMaterial.Iron, PrefabNames.PrefabSizeVariant.FourByFour), Is.SameAs(LoadValheimVehicleAssets.ShipHullSlab4X4IronAsset));
    Assert.That(Call(PrefabNames.HullSlab, HullMaterial.Wood, PrefabNames.PrefabSizeVariant.FourByFour), Is.SameAs(LoadValheimVehicleAssets.ShipHullSlab4X4WoodAsset));
    Assert.That(Call(PrefabNames.HullSlab, HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo), Is.SameAs(LoadValheimVehicleAssets.ShipHullSlab2X2IronAsset));
    Assert.That(Call(PrefabNames.HullSlab, HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo), Is.SameAs(LoadValheimVehicleAssets.ShipHullSlab2X2WoodAsset));

    Assert.That(Call(PrefabNames.ShipHullCenterIronPrefabName, HullMaterial.Iron, PrefabNames.PrefabSizeVariant.TwoByTwo), Is.SameAs(LoadValheimVehicleAssets.ShipHullIronAsset));
    Assert.That(Call(PrefabNames.ShipHullCenterWoodPrefabName, HullMaterial.Wood, PrefabNames.PrefabSizeVariant.TwoByTwo), Is.SameAs(LoadValheimVehicleAssets.ShipHullWoodAsset));
  }

  [Test]
  public void RegisterHull_RegistersCenterHullWithNewWornBrokenAndHoistsSnappoints()
  {
    var method = GetPrivateMethod("RegisterHull");
    method.Invoke(null, new object[]
    {
      PrefabNames.ShipHullCenterIronPrefabName,
      HullMaterial.Iron,
      8,
      PrefabNames.PrefabSizeVariant.TwoByTwo
    });

    var piece = FindPiece(PrefabNames.ShipHullCenterIronPrefabName)!;
    Assert.That(piece, Is.Not.Null);
    var wnt = piece.PiecePrefab.GetComponent<WearNTear>();
    Assert.That(wnt.m_health, Is.EqualTo(4000f));
    Assert.That(wnt.m_new, Is.Not.Null);
    Assert.That(wnt.m_worn, Is.Not.Null);
    Assert.That(wnt.m_broken, Is.Not.Null);
    Assert.That(piece.PiecePrefab.transform.Find("snap_new"), Is.Not.Null);
  }

  [Test]
  public void OnRegister_SplitBundles_RegistersAllV4HullsFromRaftAndCoreBundles()
  {
    // Reproduce exact split-bundle layout from AssetBundle/valheim-vehicles-core.manifest
    // and AssetBundle/valheim-vehicles-raft.manifest:
    // - core bundle holds only hull_floor_4x4_wood and hull_floor_4x4_iron
    // - raft bundle holds the remaining 62 V4 hulls plus legacy prow seal / angular / window hulls
    var coreBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    var raftBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));

    var coreMap = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    var raftMap = new Dictionary<string, GameObject>(StringComparer.Ordinal);

    foreach (var name in V4HullNames.Keys)
    {
      var go = BuildHullAsset(name);
      if (name == "hull_floor_4x4_wood" || name == "hull_floor_4x4_iron")
      {
        coreMap[$"{name}.prefab"] = go;
      }
      else
      {
        raftMap[$"{name}.prefab"] = go;
      }
    }

    raftMap["hull_prow_seal_iron"] = BuildHullAsset("hull_prow_seal_iron");
    raftMap["corner_window_test.prefab"] = BuildHullAsset("corner_window_test");
    raftMap["hull_wall_angular_45.prefab"] = BuildHullAsset("hull_wall_angular_45");
    raftMap["hull_wall_angular_45_seal.prefab"] = BuildHullAsset("hull_wall_angular_45_seal");
    raftMap["hull_wall_angular_45_seal_inverse.prefab"] = BuildHullAsset("hull_wall_angular_45_seal_inverse");
    raftMap["exp_hull_piece.prefab"] = BuildHullAsset("exp_hull_piece");

    PerBundleAssets[coreBundle] = coreMap;
    PerBundleAssets[raftBundle] = raftMap;

    LoadValheimVehicleAssets._bundle = coreBundle;
    PrefabRegistryController.vehicleAssetBundle = coreBundle;
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-raft", raftBundle);

    var registry = new ShipHullPrefabRegistry();
    registry.OnRegister();

    Assert.That(coreMap, Has.Count.EqualTo(2));
    Assert.That(raftMap, Has.Count.GreaterThanOrEqualTo(62));

    // All 64 V4 hulls + 20 inverse variants + 5 porthole windows + 4 v3 slab/wall pieces = 93
    Assert.That(AddedPieces, Has.Count.EqualTo(93),
      () => $"Errors:\n{string.Join("\n", LoggedErrors)}\nWarnings:\n{string.Join("\n", LoggedWarnings)}");

    foreach (var hullName in V4HullNames.Keys)
    {
      var fullPrefabName = $"{PrefabNames.ValheimVehiclesPrefix}_{hullName}";
      Assert.That(RegisteredPrefabs.ContainsKey(fullPrefabName), Is.True, $"Missing {fullPrefabName}");
      Assert.That(CapturedPieceConfigs[fullPrefabName].Category, Is.EqualTo(VehicleHammerTableCategories.Hull));
    }

    Assert.That(LoggedErrors, Is.Empty);
    Assert.That(LoggedWarnings.Any(w => w.Contains("Failed to find prefab asset")), Is.False);

    // Confirm non-V4 hull registration paths also resolve from valheim-vehicles-raft
    ShipHullPrefabRegistry.RegisterHullProwSeal();
    registry.RegisterCornerWindow("corner_window_test");
    registry.RegisterHullWallAngular45();
    registry.RegisterHullWallAngular45Seal();
    registry.RegisterHullWallAngular45SealInverse();
    registry.RegisterExperimentalHullPiece("exp_hull_piece");

    Assert.That(RegisteredPrefabs.ContainsKey($"{PrefabNames.HullRibProwSeal}_iron"), Is.True);
    Assert.That(RegisteredPrefabs.ContainsKey($"{PrefabNames.ValheimVehiclesPrefix}_corner_window_test"), Is.True);
    Assert.That(RegisteredPrefabs.ContainsKey("Valheim_Vehicles_HullWallAngular_45"), Is.True);
    Assert.That(RegisteredPrefabs.ContainsKey("Valheim_Vehicles_HullWallAngular_45_seal"), Is.True);
    Assert.That(RegisteredPrefabs.ContainsKey("Valheim_Vehicles_HullWallAngular_45_seal_inverse"), Is.True);
    Assert.That(RegisteredPrefabs.ContainsKey("exp_hull_piece"), Is.True);
    Assert.That(LoggedErrors, Is.Empty);
  }
}
