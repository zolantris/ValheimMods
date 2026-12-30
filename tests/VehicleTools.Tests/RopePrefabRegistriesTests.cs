using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.U2D;
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using Zolantris.ModUtils;

namespace VehicleTools.Tests;

[TestFixture]
[NonParallelizable]
public class RopePrefabRegistriesTests
{
  private const int FakePieceLayer = 10;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private static readonly Harmony StaticInitHarmony = new("test.vehicletools.ropeprefabs.staticinits");
  private static bool _staticInitsPatched;

  // Test double state (reset in SetUp and TearDown)
  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static readonly Dictionary<AssetBundle, Dictionary<string, GameObject>> BundleAssets = new(RefEq<AssetBundle>.Instance);
  private static readonly List<(AssetBundle Bundle, string AssetName)> LoadAssetCalls = new();
  private static readonly List<(string PrefabName, GameObject Source)> CreateClonedPrefabCalls = new();
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly Dictionary<CustomPiece, PieceConfig> PieceConfigs = new(RefEq<CustomPiece>.Instance);
  private static readonly Dictionary<string, Sprite> FakeSprites = new(StringComparer.Ordinal);
  private static readonly Dictionary<Renderer, Material?> RendererMaterials = new(RefEq<Renderer>.Instance);
  private static readonly Dictionary<Material, Material?> CopiedFromMaterials = new(RefEq<Material>.Instance);
  private static readonly Dictionary<LineRenderer, float> LineWidths = new(RefEq<LineRenderer>.Instance);
  private static readonly Dictionary<LineRenderer, LineTextureMode> LineTextureModes = new(RefEq<LineRenderer>.Instance);
  private static readonly Dictionary<Renderer, bool> RendererEnabled = new(RefEq<Renderer>.Instance);
  private static readonly List<string> RequestedSprites = new();

  private static readonly FieldInfo BundleField =
    typeof(LoadValheimVehicleAssets).GetField(
      nameof(LoadValheimVehicleAssets._bundle),
      BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

  private object? _prevBundle;
  private SpriteAtlas? _prevSprites;
  private GameObject? _prevRaftMast;
  private Piece? _prevWoodFloorPiece;
  private WearNTear? _prevWoodFloorWnt;
  private WearNTear? _prevStoneFloorWnt;
  private WearNTear? _prevIronWallWnt;
  private float _prevWearNTearBaseHealth;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;

  private Material _ropeSourceMaterial = null!;
  private Material _woodSourceMaterial = null!;
  private EffectList _woodPlaceEffect = null!;
  private EffectList _woodHitEffect = null!;
  private EffectList _woodDestroyEffect = null!;
  private EffectList _stoneHitEffect = null!;
  private EffectList _stoneDestroyEffect = null!;
  private EffectList _ironDestroyEffect = null!;
  private Sprite _ropeAnchorSprite = null!;
  private Sprite _ropeLadderSprite = null!;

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

  private static bool GetPieceManagerPrefix(ref PieceManager? __result)
  {
    __result = _fakePieceManager;
    return false;
  }

  private static bool AssetBundleLoadAssetPrefix(AssetBundle __instance, string __0, Type __1, ref UnityEngine.Object? __result)
  {
    LoadAssetCalls.Add((__instance, __0));
    if (BundleAssets.TryGetValue(__instance, out var assets) &&
        assets.TryGetValue(__0, out var go))
    {
      __result = go;
      return false;
    }
    __result = null;
    return false;
  }

  private static bool CreateClonedPrefabPrefix(string __0, GameObject __1, ref GameObject __result)
  {
    CreateClonedPrefabCalls.Add((__0, __1));
    __1.name = __0;
    // Keep the cloned prefab active so GetComponentInChildren<MeshRenderer>() (includeInactive: false) resolves child renderers.
    __result = __1;
    return false;
  }

  private static bool RegistryAddPiecePrefix(CustomPiece __0)
  {
    if (__0 != null)
    {
      AddedPieces.Add(__0);
    }
    return false;
  }

  private static bool GetPieceTableNamePrefix(ref string __result)
  {
    __result = "_ValheimVehiclesPieceTable";
    return false;
  }

  private static bool SetCategoryNamePrefix(string __0, ref string __result)
  {
    __result = __0;
    return false;
  }

  private static bool CustomPieceCtorPrefix(CustomPiece __instance, GameObject __0, bool __1, PieceConfig __2)
  {
    PieceConfigs[__instance] = __2;
    return true;
  }

  private static bool GetSpritePrefix(string __0, ref Sprite? __result)
  {
    RequestedSprites.Add(__0);
    __result = FakeSprites.TryGetValue(__0, out var sprite) ? sprite : null;
    return false;
  }

  private static bool NameToLayerPrefix(string __0, ref int __result)
  {
    __result = __0 == "piece" ? FakePieceLayer : 0;
    return false;
  }

  private static bool CreateWithMaterialPrefix(Material __0, Material __1)
  {
    CopiedFromMaterials[__0] = __1;
    return false;
  }

  private static bool RendererGetMaterialPrefix(Renderer __instance, ref Material? __result)
  {
    __result = RendererMaterials.TryGetValue(__instance, out var mat) ? mat : null;
    return false;
  }

  private static bool RendererSetMaterialPrefix(Renderer __instance, Material? __0)
  {
    RendererMaterials[__instance] = __0;
    return false;
  }

  private static bool RendererGetEnabledPrefix(Renderer __instance, ref bool __result)
  {
    __result = !RendererEnabled.TryGetValue(__instance, out var enabled) || enabled;
    return false;
  }

  private static bool RendererSetEnabledPrefix(Renderer __instance, bool __0)
  {
    RendererEnabled[__instance] = __0;
    return false;
  }

  private static bool LineRendererGetWidthPrefix(LineRenderer __instance, ref float __result)
  {
    __result = LineWidths.TryGetValue(__instance, out var width) ? width : 1f;
    return false;
  }

  private static bool LineRendererSetWidthPrefix(LineRenderer __instance, float __0)
  {
    LineWidths[__instance] = __0;
    return false;
  }

  private static bool LineRendererGetTextureModePrefix(LineRenderer __instance, ref LineTextureMode __result)
  {
    __result = LineTextureModes.TryGetValue(__instance, out var mode) ? mode : LineTextureMode.Stretch;
    return false;
  }

  private static bool LineRendererSetTextureModePrefix(LineRenderer __instance, LineTextureMode __0)
  {
    LineTextureModes[__instance] = __0;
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
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(RopePrefabRegistriesTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(RopePrefabRegistriesTests), prefixName),
      transpiler: new HarmonyMethod(typeof(RopePrefabRegistriesTests), nameof(StripBody)));
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(RopePrefabRegistriesTests), nameof(Skip));
    if (typeof(PrefabManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PrefabManager).TypeInitializer, prefix: skip);
    if (typeof(PieceManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PieceManager).TypeInitializer, prefix: skip);
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.vehicletools.ropeprefabs.{Guid.NewGuid():N}");

    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _prevBundle = BundleField.GetValue(null);
    _prevSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevRaftMast = LoadValheimAssets.raftMast;
    _prevWoodFloorPiece = LoadValheimAssets.woodFloorPiece;
    _prevWoodFloorWnt = LoadValheimAssets.woodFloorPieceWearNTear;
    _prevStoneFloorWnt = LoadValheimAssets.stoneFloorPieceWearNTear;
    _prevIronWallWnt = LoadValheimAssets.ironWallWearNTear;
    _prevWearNTearBaseHealth = PrefabRegistryController.wearNTearBaseHealth;

    ResetState();
    AssetBundleRegistry.Reset();

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));

    // Integration boundary patches (Jotunn singletons, AssetBundle/SpriteAtlas, Unity rendering icalls, component Awakes)
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManagerPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManagerPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefabPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }),
      nameof(RegistryAddPiecePrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)),
      nameof(GetPieceTableNamePrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)),
      nameof(SetCategoryNamePrefix));

    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }
    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "ApplyPieceConfig") PatchPrefix(m, nameof(Skip));
    }
    foreach (var m in typeof(PieceConfig).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == "Apply") PatchPrefix(m, nameof(Skip));
    }
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));
    PatchPrefix(
      typeof(CustomPiece).GetConstructor(new[] { typeof(GameObject), typeof(bool), typeof(PieceConfig) }),
      nameof(CustomPieceCtorPrefix));

    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorComponent), nameof(RopeAnchorComponent.Awake)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(RopeLadderComponent), "Awake"), nameof(Skip));

    PatchStrip(
      AccessTools.Method(typeof(AssetBundle), nameof(AssetBundle.LoadAsset), new[] { typeof(string), typeof(Type) }),
      nameof(AssetBundleLoadAssetPrefix));
    PatchStrip(
      AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }),
      nameof(GetSpritePrefix));
    PatchStrip(
      AccessTools.Method(typeof(LayerMask), nameof(LayerMask.NameToLayer), new[] { typeof(string) }),
      nameof(NameToLayerPrefix));
    PatchStrip(
      AccessTools.Method(typeof(Material), "CreateWithMaterial", new[] { typeof(Material), typeof(Material) }),
      nameof(CreateWithMaterialPrefix));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material)),
      nameof(RendererGetMaterialPrefix));
    PatchStrip(
      AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material)),
      nameof(RendererSetMaterialPrefix));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)),
      nameof(RendererGetEnabledPrefix));
    PatchStrip(
      AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)),
      nameof(RendererSetEnabledPrefix));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)),
      nameof(LineRendererGetWidthPrefix));
    PatchStrip(
      AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)),
      nameof(LineRendererSetWidthPrefix));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)),
      nameof(LineRendererGetTextureModePrefix));
    PatchStrip(
      AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)),
      nameof(LineRendererSetTextureModePrefix));

    // Seed shared Valheim asset references used by both registries and PrefabRegistryHelpers
    _ropeSourceMaterial = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    _woodSourceMaterial = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
    _woodPlaceEffect = new EffectList();
    _woodHitEffect = new EffectList();
    _woodDestroyEffect = new EffectList();
    _stoneHitEffect = new EffectList();
    _stoneDestroyEffect = new EffectList();
    _ironDestroyEffect = new EffectList();
    _ropeAnchorSprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    _ropeLadderSprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));

    var woodFloorGo = new GameObject("wood_floor");
    var woodFloorPiece = woodFloorGo.AddComponent<Piece>();
    woodFloorPiece.m_placeEffect = _woodPlaceEffect;
    var woodFloorWnt = woodFloorGo.AddComponent<WearNTear>();
    woodFloorWnt.m_hitEffect = _woodHitEffect;
    woodFloorWnt.m_destroyedEffect = _woodDestroyEffect;
    var woodFloorMesh = woodFloorGo.AddComponent<MeshRenderer>();
    RendererMaterials[woodFloorMesh] = _woodSourceMaterial;

    var stoneFloorGo = new GameObject("stone_floor");
    var stoneFloorWnt = stoneFloorGo.AddComponent<WearNTear>();
    stoneFloorWnt.m_hitEffect = _stoneHitEffect;
    stoneFloorWnt.m_destroyedEffect = _stoneDestroyEffect;

    var ironWallGo = new GameObject("iron_wall_2x2");
    var ironWallWnt = ironWallGo.AddComponent<WearNTear>();
    ironWallWnt.m_destroyedEffect = _ironDestroyEffect;

    var mastGo = new GameObject("raft_mast");
    var mastChild = new GameObject("rope_line");
    mastChild.transform.SetParent(mastGo.transform);
    var mastLine = mastChild.AddComponent<LineRenderer>();
    RendererMaterials[mastLine] = _ropeSourceMaterial;
    // Keep child inactive to exercise GetComponentInChildren<LineRenderer>(true)
    mastChild.SetActive(false);

    LoadValheimAssets.woodFloorPiece = woodFloorPiece;
    LoadValheimAssets.woodFloorPieceWearNTear = woodFloorWnt;
    LoadValheimAssets.stoneFloorPieceWearNTear = stoneFloorWnt;
    LoadValheimAssets.ironWallWearNTear = ironWallWnt;
    LoadValheimAssets.raftMast = mastGo;
    PrefabRegistryController.wearNTearBaseHealth = 250f;

    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    FakeSprites["rope_anchor"] = _ropeAnchorSprite;
    FakeSprites[SpriteNames.RopeLadder] = _ropeLadderSprite;
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ResetState();
    AssetBundleRegistry.Reset();

    BundleField.SetValue(null, _prevBundle);
    LoadValheimVehicleAssets.VehicleSprites = _prevSprites!;
    LoadValheimAssets.raftMast = _prevRaftMast!;
    LoadValheimAssets.woodFloorPiece = _prevWoodFloorPiece!;
    LoadValheimAssets.woodFloorPieceWearNTear = _prevWoodFloorWnt!;
    LoadValheimAssets.stoneFloorPieceWearNTear = _prevStoneFloorWnt!;
    LoadValheimAssets.ironWallWearNTear = _prevIronWallWnt!;
    PrefabRegistryController.wearNTearBaseHealth = _prevWearNTearBaseHealth;
    LoggerProvider.FallbackLogSink = _prevLogSink;

    _harness.Dispose();
  }

  private static void ResetState()
  {
    _fakePrefabManager = null;
    _fakePieceManager = null;
    BundleAssets.Clear();
    LoadAssetCalls.Clear();
    CreateClonedPrefabCalls.Clear();
    AddedPieces.Clear();
    PieceConfigs.Clear();
    FakeSprites.Clear();
    RendererMaterials.Clear();
    CopiedFromMaterials.Clear();
    LineWidths.Clear();
    LineTextureModes.Clear();
    RendererEnabled.Clear();
    RequestedSprites.Clear();
  }

  private static AssetBundle CreateFakeBundle()
  {
    return (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
  }

  private static GameObject CreateAnchorSourcePrefab()
  {
    var root = new GameObject("anchor_rope");
    var snappointsParent = new GameObject("snappoints");
    snappointsParent.transform.SetParent(root.transform);
    var snap = new GameObject("snap_top");
    snap.tag = PrefabRegistryHelpers.SnappointTag;
    snap.transform.SetParent(snappointsParent.transform);
    var meshChild = new GameObject("visual");
    meshChild.transform.SetParent(root.transform);
    return root;
  }

  private static GameObject CreateLadderSourcePrefab()
  {
    var root = new GameObject("rope_ladder");
    root.AddComponent<LineRenderer>();

    var stepGo = new GameObject("step");
    stepGo.transform.SetParent(root.transform);
    var stepVisual = new GameObject("step_mesh");
    stepVisual.transform.SetParent(stepGo.transform);
    stepVisual.AddComponent<MeshRenderer>();

    var snapGo = new GameObject("_snappoint_top");
    snapGo.transform.SetParent(root.transform);
    return root;
  }

  [Test]
  public void RopeAnchorPrefabRegistry_OnRegister_UsesRegisteredToolsBundleAndConfiguresPrefabAndPiece()
  {
    var toolsBundle = CreateFakeBundle();
    var sourcePrefab = CreateAnchorSourcePrefab();
    BundleAssets[toolsBundle] = new Dictionary<string, GameObject>
    {
      ["anchor_rope.prefab"] = sourcePrefab
    };
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);
    BundleField.SetValue(null, null);

    var registry = new RopeAnchorPrefabRegistry();
    registry.OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(LoadAssetCalls, Has.Count.EqualTo(1));
      Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(toolsBundle));
      Assert.That(LoadAssetCalls[0].AssetName, Is.EqualTo("anchor_rope.prefab"));

      Assert.That(CreateClonedPrefabCalls, Has.Count.EqualTo(1));
      Assert.That(CreateClonedPrefabCalls[0].PrefabName, Is.EqualTo(PrefabNames.MBRopeAnchor));
      Assert.That(CreateClonedPrefabCalls[0].Source, Is.SameAs(sourcePrefab));

      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(RequestedSprites, Is.EqualTo(new[] { "rope_anchor" }));
    });

    var customPiece = AddedPieces[0];
    var prefab = customPiece.PiecePrefab;
    Assert.That(prefab != null, Is.True);

    var piece = prefab!.GetComponent<Piece>();
    var netView = prefab.GetComponent<ZNetView>();
    var ropeAnchor = prefab.GetComponent<RopeAnchorComponent>();
    var lineRenderer = prefab.GetComponent<LineRenderer>();
    var wearNTear = prefab.GetComponent<WearNTear>();
    var hoistedSnap = prefab.transform.Find("snap_top");
    var visualChild = prefab.transform.Find("visual");

    Assert.Multiple(() =>
    {
      Assert.That(prefab.name, Is.EqualTo(PrefabNames.MBRopeAnchor));
      Assert.That(piece != null, Is.True);
      Assert.That(piece!.m_name, Is.EqualTo("$mb_rope_anchor"));
      Assert.That(piece.m_description, Is.EqualTo("$mb_rope_anchor_desc"));
      Assert.That(piece.m_placeEffect, Is.SameAs(_woodPlaceEffect));

      Assert.That(netView != null, Is.True);
      Assert.That(netView!.m_persistent, Is.True);

      Assert.That(ropeAnchor != null, Is.True);
      Assert.That(ropeAnchor!.m_rope != null, Is.True);
      Assert.That(ropeAnchor.m_rope, Is.SameAs(lineRenderer));
      Assert.That(ropeAnchor.m_rope.material, Is.Not.Null);
      Assert.That(ropeAnchor.m_rope.material, Is.Not.SameAs(_ropeSourceMaterial));
      Assert.That(CopiedFromMaterials[ropeAnchor.m_rope.material], Is.SameAs(_ropeSourceMaterial));
      Assert.That(ropeAnchor.m_rope.widthMultiplier, Is.EqualTo(0.05f));
      Assert.That(ropeAnchor.m_rope.enabled, Is.False);

      Assert.That(wearNTear != null, Is.True);
      Assert.That(wearNTear!.m_materialType, Is.EqualTo(WearNTear.MaterialType.Iron));
      Assert.That(wearNTear.m_health, Is.EqualTo(750f));
      Assert.That(wearNTear.m_supports, Is.False);
      Assert.That(wearNTear.m_noRoofWear, Is.True);
      Assert.That(wearNTear.m_hitEffect, Is.SameAs(_woodHitEffect));
      Assert.That(wearNTear.m_destroyedEffect, Is.SameAs(_ironDestroyEffect));

      Assert.That(prefab.layer, Is.EqualTo(FakePieceLayer));
      Assert.That(visualChild != null && visualChild.gameObject.layer == FakePieceLayer, Is.True);
      Assert.That(hoistedSnap != null, Is.True);
      Assert.That(hoistedSnap!.parent, Is.SameAs(prefab.transform));
      Assert.That(hoistedSnap.gameObject.activeSelf, Is.False);
      Assert.That(hoistedSnap.gameObject.layer, Is.EqualTo(FakePieceLayer));
    });

    Assert.That(PieceConfigs.TryGetValue(customPiece, out var config), Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(config!.PieceTable, Is.EqualTo("_ValheimVehiclesPieceTable"));
      Assert.That(config.Description, Is.EqualTo("$mb_rope_anchor_desc"));
      Assert.That(config.Icon, Is.SameAs(_ropeAnchorSprite));
      Assert.That(config.Category, Is.EqualTo(VehicleHammerTableCategories.Structure));
      Assert.That(config.Enabled, Is.True);
      Assert.That(config.Requirements, Has.Length.EqualTo(2));
      Assert.That(config.Requirements[0].Item, Is.EqualTo("Iron"));
      Assert.That(config.Requirements[0].Amount, Is.EqualTo(1));
      Assert.That(config.Requirements[0].Recover, Is.True);
      Assert.That(config.Requirements[1].Item, Is.EqualTo("IronNails"));
      Assert.That(config.Requirements[1].Amount, Is.EqualTo(4));
      Assert.That(config.Requirements[1].Recover, Is.True);
    });
  }

  [Test]
  public void RopeAnchorPrefabRegistry_Register_FallsBackToMonolithicBundleWhenModuleBundleUnregistered()
  {
    var fallbackBundle = CreateFakeBundle();
    var sourcePrefab = CreateAnchorSourcePrefab();
    BundleAssets[fallbackBundle] = new Dictionary<string, GameObject>
    {
      ["anchor_rope.prefab"] = sourcePrefab
    };
    BundleField.SetValue(null, fallbackBundle);

    RopeAnchorPrefabRegistry.Register();

    Assert.Multiple(() =>
    {
      Assert.That(LoadAssetCalls, Has.Count.EqualTo(1));
      Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(fallbackBundle));
      Assert.That(LoadAssetCalls[0].AssetName, Is.EqualTo("anchor_rope.prefab"));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(AddedPieces[0].PiecePrefab.name, Is.EqualTo(PrefabNames.MBRopeAnchor));
    });
  }

  [Test]
  public void RopeLadderPrefabRegistry_OnRegister_UsesRegisteredToolsBundleAndConfiguresPrefabAndPiece()
  {
    var toolsBundle = CreateFakeBundle();
    var sourcePrefab = CreateLadderSourcePrefab();
    BundleAssets[toolsBundle] = new Dictionary<string, GameObject>
    {
      ["rope_ladder.prefab"] = sourcePrefab
    };
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-tools", toolsBundle);
    BundleField.SetValue(null, null);

    var registry = new RopeLadderPrefabRegistry();
    registry.OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(LoadAssetCalls, Has.Count.EqualTo(1));
      Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(toolsBundle));
      Assert.That(LoadAssetCalls[0].AssetName, Is.EqualTo("rope_ladder.prefab"));

      Assert.That(CreateClonedPrefabCalls, Has.Count.EqualTo(1));
      Assert.That(CreateClonedPrefabCalls[0].PrefabName, Is.EqualTo(PrefabNames.MBRopeLadder));
      Assert.That(CreateClonedPrefabCalls[0].Source, Is.SameAs(sourcePrefab));

      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(RequestedSprites, Is.EqualTo(new[] { SpriteNames.RopeLadder }));
    });

    var customPiece = AddedPieces[0];
    var prefab = customPiece.PiecePrefab;
    Assert.That(prefab != null, Is.True);

    var piece = prefab!.GetComponent<Piece>();
    var netView = prefab.GetComponent<ZNetView>();
    var ropeLadder = prefab.GetComponent<RopeLadderComponent>();
    var lineRenderer = prefab.GetComponent<LineRenderer>();
    var stepTransform = prefab.transform.Find("step");
    var stepMesh = stepTransform != null ? stepTransform.GetComponentInChildren<MeshRenderer>() : null;
    var snapTransform = prefab.transform.Find("_snappoint_top");
    var wearNTear = prefab.GetComponent<WearNTear>();

    Assert.Multiple(() =>
    {
      Assert.That(prefab.name, Is.EqualTo(PrefabNames.MBRopeLadder));
      Assert.That(piece != null, Is.True);
      Assert.That(piece!.m_name, Is.EqualTo("$mb_rope_ladder"));
      Assert.That(piece.m_description, Is.EqualTo("$mb_rope_ladder_desc"));
      Assert.That(piece.m_placeEffect, Is.SameAs(_woodPlaceEffect));
      Assert.That(piece.m_primaryTarget, Is.False);
      Assert.That(piece.m_randomTarget, Is.False);

      Assert.That(netView != null, Is.True);
      Assert.That(netView!.m_persistent, Is.True);

      Assert.That(snapTransform != null, Is.True);
      Assert.That(snapTransform!.gameObject.tag, Is.EqualTo(PrefabRegistryHelpers.SnappointTag));

      Assert.That(ropeLadder != null, Is.True);
      Assert.That(ropeLadder!.m_ropeLine != null, Is.True);
      Assert.That(ropeLadder.m_ropeLine, Is.SameAs(lineRenderer));
      Assert.That(ropeLadder.m_ropeLine.material, Is.Not.Null);
      Assert.That(ropeLadder.m_ropeLine.material, Is.Not.SameAs(_ropeSourceMaterial));
      Assert.That(CopiedFromMaterials[ropeLadder.m_ropeLine.material], Is.SameAs(_ropeSourceMaterial));
      Assert.That(ropeLadder.m_ropeLine.textureMode, Is.EqualTo(LineTextureMode.Tile));
      Assert.That(ropeLadder.m_ropeLine.widthMultiplier, Is.EqualTo(0.05f));

      Assert.That(stepTransform != null, Is.True);
      Assert.That(ropeLadder.m_stepObject, Is.SameAs(stepTransform!.gameObject));
      Assert.That(stepMesh != null, Is.True);
      Assert.That(stepMesh!.material, Is.Not.Null);
      Assert.That(stepMesh.material, Is.Not.SameAs(_woodSourceMaterial));
      Assert.That(CopiedFromMaterials[stepMesh.material], Is.SameAs(_woodSourceMaterial));

      Assert.That(wearNTear != null, Is.True);
      Assert.That(wearNTear!.m_materialType, Is.EqualTo(WearNTear.MaterialType.Wood));
      Assert.That(wearNTear.m_health, Is.EqualTo(250f));
      Assert.That(wearNTear.m_supports, Is.False);
      Assert.That(wearNTear.m_noRoofWear, Is.True);
      Assert.That(wearNTear.m_hitEffect, Is.SameAs(_woodHitEffect));
      Assert.That(wearNTear.m_destroyedEffect, Is.SameAs(_woodDestroyEffect));

      Assert.That(prefab.layer, Is.EqualTo(FakePieceLayer));
      Assert.That(stepTransform.gameObject.layer, Is.EqualTo(FakePieceLayer));
      Assert.That(stepMesh.gameObject.layer, Is.EqualTo(FakePieceLayer));
      Assert.That(snapTransform.gameObject.layer, Is.EqualTo(FakePieceLayer));
    });

    Assert.That(PieceConfigs.TryGetValue(customPiece, out var config), Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(config!.PieceTable, Is.EqualTo("_ValheimVehiclesPieceTable"));
      Assert.That(config.Description, Is.EqualTo("$mb_rope_ladder_desc"));
      Assert.That(config.Icon, Is.SameAs(_ropeLadderSprite));
      Assert.That(config.Category, Is.EqualTo(VehicleHammerTableCategories.Structure));
      Assert.That(config.Enabled, Is.True);
      Assert.That(config.Requirements, Has.Length.EqualTo(1));
      Assert.That(config.Requirements[0].Item, Is.EqualTo("Wood"));
      Assert.That(config.Requirements[0].Amount, Is.EqualTo(10));
      Assert.That(config.Requirements[0].Recover, Is.True);
    });
  }

  [Test]
  public void RopeLadderPrefabRegistry_Register_FallsBackToMonolithicBundleWhenModuleBundleUnregistered()
  {
    var fallbackBundle = CreateFakeBundle();
    var sourcePrefab = CreateLadderSourcePrefab();
    BundleAssets[fallbackBundle] = new Dictionary<string, GameObject>
    {
      ["rope_ladder.prefab"] = sourcePrefab
    };
    BundleField.SetValue(null, fallbackBundle);

    RopeLadderPrefabRegistry.Register();

    Assert.Multiple(() =>
    {
      Assert.That(LoadAssetCalls, Has.Count.EqualTo(1));
      Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(fallbackBundle));
      Assert.That(LoadAssetCalls[0].AssetName, Is.EqualTo("rope_ladder.prefab"));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(AddedPieces[0].PiecePrefab.name, Is.EqualTo(PrefabNames.MBRopeLadder));
    });
  }

  [Test]
  public void RopePrefabRegistries_Register_DoesNothingWhenJotunnManagersAreNull()
  {
    _fakePrefabManager = null;
    RopeAnchorPrefabRegistry.Register();
    RopeLadderPrefabRegistry.Register();

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = null;
    RopeAnchorPrefabRegistry.Register();
    RopeLadderPrefabRegistry.Register();

    Assert.Multiple(() =>
    {
      Assert.That(LoadAssetCalls, Is.Empty);
      Assert.That(AddedPieces, Is.Empty);
    });
  }
}
