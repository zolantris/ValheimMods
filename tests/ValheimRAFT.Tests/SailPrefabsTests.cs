using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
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
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class SailPrefabsTests
{
  private UnityTestHarness _unity = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private Harmony _harmony = null!;
  private string _tempDir = string.Empty;
  private ConfigFile _tempConfig = null!;

  // Saved static state
  private GameObject? _prevVikingShip;
  private GameObject? _prevDrakkar;
  private GameObject? _prevVanillaRaft;
  private GameObject? _prevRaftMast;
  private GameObject? _prevCustomSail;
  private Piece? _prevWoodFloorPiece;
  private Shader? _prevCustomPieceShader;
  private SpriteAtlas? _prevVehicleSprites;
  private GameObject? _prevSailCreatorPrefab;
  private ConfigEntry<float>? _prevTier1;
  private ConfigEntry<float>? _prevTier2;
  private ConfigEntry<float>? _prevTier3;
  private ConfigEntry<float>? _prevTier4;

  // Hook state
  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static readonly Dictionary<string, GameObject> RegisteredPrefabs = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, GameObject> SourcePrefabs = new(StringComparer.Ordinal);
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly List<(string PrefabName, int Tier)> WearNTearCalls = new();
  private static readonly List<(string Name, GameObject Parent)> SnapPointCalls = new();
  private static readonly List<GameObject> FixRopesCalls = new();
  private static readonly List<GameObject> FixCollisionLayerCalls = new();
  private static readonly List<GameObject> FixSnapPointCalls = new();
  private static readonly List<string> LoggedErrors = new();
  private static readonly List<string> LoggedWarnings = new();
  private static readonly Dictionary<string, Sprite> FakeSprites = new(StringComparer.Ordinal);
  private static readonly List<string> RequestedSprites = new();
  private static int _addNetViewCalls;
  private static readonly FieldInfo MastSailClothField =
    typeof(MastComponent).GetField("m_sailCloth")!;
  private static readonly FieldInfo MastVanillaSailClothField =
    typeof(MastComponent).GetField("m_vanillaSailCloth")!;
  private static readonly FieldInfo SailComponentSailClothField =
    typeof(SailComponent).GetField("m_sailCloth")!;
  private static readonly Type MagicaClothType = MastSailClothField.FieldType;
  private static readonly FieldInfo ShipSailClothField =
    typeof(Ship).GetField("m_sailCloth")!;

  private static bool _isHeadless;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityUiHarnessModule());
    _rendering = new UnityRenderingHarnessModule();
    _rendering.SetLayerMapping("piece_nonsolid", 16);
    _unity.UseModule(_rendering);
    _harmony = new Harmony($"com.valheimraft.tests.sailprefabs.{Guid.NewGuid():N}");

    _tempDir = Path.Combine(Path.GetTempPath(), $"ValheimRaftSailPrefabsTests_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _tempConfig = new ConfigFile(Path.Combine(_tempDir, "sailprefabs.cfg"), saveOnInit: false);

    // Save static state
    _prevVikingShip = LoadValheimAssets.vikingShipPrefab;
    _prevDrakkar = LoadValheimAssets.drakkarPrefab;
    _prevVanillaRaft = LoadValheimAssets.vanillaRaftPrefab;
    _prevRaftMast = LoadValheimAssets.raftMast;
    _prevCustomSail = LoadValheimVehicleAssets.CustomSail;
    _prevWoodFloorPiece = LoadValheimAssets.woodFloorPiece;
    _prevCustomPieceShader = LoadValheimAssets.CustomPieceShader;
    _prevVehicleSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevSailCreatorPrefab = SailCreatorComponent.sailPrefab;
    _prevTier1 = PropulsionConfig.SailTier1Area;
    _prevTier2 = PropulsionConfig.SailTier2Area;
    _prevTier3 = PropulsionConfig.SailTier3Area;
    _prevTier4 = PropulsionConfig.SailTier4Area;

    // Reset hook state
    RegisteredPrefabs.Clear();
    SourcePrefabs.Clear();
    AddedPieces.Clear();
    WearNTearCalls.Clear();
    SnapPointCalls.Clear();
    FixRopesCalls.Clear();
    FixCollisionLayerCalls.Clear();
    FixSnapPointCalls.Clear();
    LoggedErrors.Clear();
    LoggedWarnings.Clear();
    FakeSprites.Clear();
    RequestedSprites.Clear();
    _addNetViewCalls = 0;
    _isHeadless = false;

    PropulsionConfig.SailTier1Area = _tempConfig.Bind("Propulsion", "SailTier1Area", 12f);
    PropulsionConfig.SailTier2Area = _tempConfig.Bind("Propulsion", "SailTier2Area", 24f);
    PropulsionConfig.SailTier3Area = _tempConfig.Bind("Propulsion", "SailTier3Area", 36f);
    PropulsionConfig.SailTier4Area = _tempConfig.Bind("Propulsion", "SailTier4Area", 48f);

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));

    // Patch Jotunn static managers & CustomPiece constructors
    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(SkipNoOp));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(SkipNoOp));
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(SkipNoOp));
      }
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

    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManager));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManager));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefab));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string), typeof(bool) }),
      nameof(CreateEmptyPrefab));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.AddPrefab), new[] { typeof(GameObject) }),
      nameof(AddPrefab));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.GetPrefab), new[] { typeof(string) }),
      nameof(GetPrefab));

    // Patch PrefabRegistryController & PrefabRegistryHelpers boundaries
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }),
      nameof(AddPiece));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)),
      nameof(GetPieceTableName));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)),
      nameof(SetCategoryName));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)),
      nameof(AddNetViewWithPersistence));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.SetWearNTear)),
      nameof(SetWearNTear));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddSnapPoint)),
      nameof(AddSnapPoint));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixRopes)),
      nameof(FixRopes));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixCollisionLayers)),
      nameof(FixCollisionLayers));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixSnapPoints)),
      nameof(FixSnapPoints));

    // Patch SpriteAtlas.GetSprite & RuntimeEnv.IsHeadlessServer & Logger.LogError
    PatchPrefix(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(SpriteAtlas_GetSprite));
    PatchPrefix(AccessTools.Method(typeof(RuntimeEnv), nameof(RuntimeEnv.IsHeadlessServer)), nameof(RuntimeEnv_IsHeadlessServer));
    PatchPrefix(AccessTools.Method(typeof(Jotunn.Logger), nameof(Jotunn.Logger.LogError), new[] { typeof(object) }), nameof(CaptureLogError));
    PatchPrefix(AccessTools.Method(typeof(Jotunn.Logger), nameof(Jotunn.Logger.LogWarning), new[] { typeof(object) }), nameof(CaptureLogWarning));
    PatchPrefix(AccessTools.Method(typeof(Zolantris.ModUtils.LoggerProvider), nameof(Zolantris.ModUtils.LoggerProvider.LogWarning), new[] { typeof(string), typeof(string), typeof(int) }), nameof(CaptureProviderWarning));

    // Skip unrelated component Awake methods so AddComponent doesn't trigger native game/Magica calls
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(MastComponent), nameof(MastComponent.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), nameof(SailComponent.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(SailComponent), "OnEnable"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(SailCreatorComponent), nameof(SailCreatorComponent.Awake)), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(MagicaClothType, "Awake"), nameof(SkipNoOp));
    PatchPrefix(AccessTools.Method(typeof(Ship), "Awake"), nameof(SkipNoOp));

    // Seed shared assets
    var woodFloorGo = new GameObject("wood_floor");
    var woodFloorPiece = woodFloorGo.AddComponent<Piece>();
    woodFloorPiece.m_placeEffect = new EffectList();
    LoadValheimAssets.woodFloorPiece = woodFloorPiece;
    LoadValheimAssets.CustomPieceShader = Shader.Find("Custom/Piece");
    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));

    FakeSprites[SpriteNames.VikingMast] = CreateFakeSprite();
    FakeSprites["raftmast"] = CreateFakeSprite();
    FakeSprites["karvemast"] = CreateFakeSprite();
    FakeSprites["customsail_tri"] = CreateFakeSprite();
    FakeSprites["customsail"] = CreateFakeSprite();

    // Seed all ship prefabs required by OnRegister
    var raftShipGo = BuildVanillaShip("Raft", "RaftMast", includeKarveSailChild: false);
    LoadValheimAssets.vanillaRaftPrefab = raftShipGo;
    LoadValheimAssets.raftMast = raftShipGo.GetComponent<Ship>().m_mastObject;

    var karveShipGo = BuildVanillaShip("Karve", "KarveMast", includeKarveSailChild: false);
    SourcePrefabs["Karve"] = karveShipGo;

    var vikingShipGo = BuildVanillaShip("VikingShip", "VikingMast", includeKarveSailChild: true);
    LoadValheimAssets.vikingShipPrefab = vikingShipGo;

    var drakkarShipGo = BuildVanillaShip("VikingShip_Ashlands", "DrakkarMast", includeKarveSailChild: false);
    LoadValheimAssets.drakkarPrefab = drakkarShipGo;

    var customSailGo = new GameObject("custom_sail_src");
    customSailGo.AddComponent<MeshRenderer>();
    LoadValheimVehicleAssets.CustomSail = customSailGo;
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      LoadValheimAssets.vikingShipPrefab = _prevVikingShip!;
      LoadValheimAssets.drakkarPrefab = _prevDrakkar!;
      LoadValheimAssets.vanillaRaftPrefab = _prevVanillaRaft!;
      LoadValheimAssets.raftMast = _prevRaftMast!;
      LoadValheimVehicleAssets.CustomSail = _prevCustomSail!;
      LoadValheimAssets.woodFloorPiece = _prevWoodFloorPiece!;
      LoadValheimAssets.CustomPieceShader = _prevCustomPieceShader!;
      LoadValheimVehicleAssets.VehicleSprites = _prevVehicleSprites!;
      SailCreatorComponent.sailPrefab = _prevSailCreatorPrefab!;
      PropulsionConfig.SailTier1Area = _prevTier1!;
      PropulsionConfig.SailTier2Area = _prevTier2!;
      PropulsionConfig.SailTier3Area = _prevTier3!;
      PropulsionConfig.SailTier4Area = _prevTier4!;

      RegisteredPrefabs.Clear();
      SourcePrefabs.Clear();
      AddedPieces.Clear();
      WearNTearCalls.Clear();
      SnapPointCalls.Clear();
      FixRopesCalls.Clear();
      FixCollisionLayerCalls.Clear();
      FixSnapPointCalls.Clear();
      LoggedErrors.Clear();
      LoggedWarnings.Clear();
      FakeSprites.Clear();
      RequestedSprites.Clear();
      _addNetViewCalls = 0;
      _isHeadless = false;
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

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(SailPrefabsTests), prefixName));
  }

  private static bool SkipNoOp() => false;
  private static bool GetPrefabManager(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }
  private static bool GetPieceManager(ref PieceManager? __result) { __result = _fakePieceManager; return false; }
  private static bool GetPieceTableName(ref string __result) { __result = "_ValheimVehiclesPieceTable"; return false; }
  private static bool SetCategoryName(string __0, ref string __result) { __result = __0; return false; }
  private static bool RuntimeEnv_IsHeadlessServer(ref bool __result) { __result = _isHeadless; return false; }

  private static bool CaptureLogError(object data)
  {
    LoggedErrors.Add(data?.ToString() ?? string.Empty);
    return false;
  }

  private static bool CaptureLogWarning(object data)
  {
    LoggedWarnings.Add(data?.ToString() ?? string.Empty);
    return false;
  }

  private static bool CaptureProviderWarning(string val)
  {
    LoggedWarnings.Add(val);
    return false;
  }

  private static bool SpriteAtlas_GetSprite(string name, ref Sprite? __result)
  {
    RequestedSprites.Add(name);
    FakeSprites.TryGetValue(name, out __result);
    return false;
  }

  private static bool CreateClonedPrefab(string __0, GameObject __1, ref GameObject __result)
  {
    __1.name = __0;
    __result = __1;
    return false;
  }

  private static bool CreateEmptyPrefab(string __0, bool __1, ref GameObject __result)
  {
    var go = new GameObject(__0);
    go.AddComponent<MeshRenderer>();
    __result = go;
    return false;
  }

  private static bool AddPrefab(GameObject __0)
  {
    RegisteredPrefabs[__0.name] = __0;
    return false;
  }

  private static bool GetPrefab(string __0, ref GameObject? __result)
  {
    if (RegisteredPrefabs.TryGetValue(__0, out var reg))
    {
      __result = reg;
      return false;
    }

    SourcePrefabs.TryGetValue(__0, out __result);
    return false;
  }

  private static bool AddPiece(CustomPiece __0)
  {
    if (__0 != null)
    {
      AddedPieces.Add(__0);
      if (__0.PiecePrefab != null)
      {
        RegisteredPrefabs[__0.PiecePrefab.name] = __0.PiecePrefab;
      }
    }
    return false;
  }

  private static bool AddNetViewWithPersistence(GameObject __0, ref ZNetView __result)
  {
    _addNetViewCalls++;
    __result = __0.AddComponent<ZNetView>();
    return false;
  }

  private static bool SetWearNTear(GameObject __0, int __1)
  {
    WearNTearCalls.Add((__0.name, __1));
    return false;
  }

  private static bool AddSnapPoint(string __0, GameObject __1)
  {
    SnapPointCalls.Add((__0, __1));
    return false;
  }

  private static bool FixRopes(GameObject __0)
  {
    FixRopesCalls.Add(__0);
    return false;
  }

  private static bool FixCollisionLayers(GameObject __0)
  {
    FixCollisionLayerCalls.Add(__0);
    return false;
  }

  private static bool FixSnapPoints(GameObject __0)
  {
    FixSnapPointCalls.Add(__0);
    return false;
  }

  private static Sprite CreateFakeSprite()
  {
    return (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
  }

  private static GameObject BuildVanillaShip(string shipName, string mastName, bool includeKarveSailChild)
  {
    var shipGo = new GameObject(shipName);
    var ship = shipGo.AddComponent<Ship>();

    var mastGo = new GameObject(mastName);
    mastGo.transform.SetParent(shipGo.transform, false);

    // Note: Keep sibling indices aligned with ConfigureVanillaSail's RemapTransform
    var sailChildName = includeKarveSailChild ? SailPrefabs.ValheimSailName : "SailCloth";
    var sailGo = new GameObject(sailChildName);
    sailGo.transform.SetParent(mastGo.transform, false);
    var cloth = sailGo.AddComponent(MagicaClothType);

    var bottom = new GameObject("Bottom").transform;
    bottom.SetParent(mastGo.transform, false);
    var furled = new GameObject("Furled").transform;
    furled.SetParent(mastGo.transform, false);
    var mid = new GameObject("Mid").transform;
    mid.SetParent(mastGo.transform, false);
    var unfurled = new GameObject("Unfurled").transform;
    unfurled.SetParent(mastGo.transform, false);

    ship.m_mastObject = mastGo;
    ShipSailClothField.SetValue(ship, cloth);
    ship.m_sailBottomTransform = bottom;
    ship.m_sailFurledPosition = furled;
    ship.m_sailMidfurledPosition = mid;
    ship.m_sailUnfurledPosition = unfurled;
    ship.m_sailBlendWeightCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f));

    return shipGo;
  }

  private static CustomPiece FindPiece(string prefabName)
  {
    return AddedPieces.Find(p => p.PiecePrefab != null && p.PiecePrefab.name == prefabName)!;
  }

  [Test]
  public void OnRegister_RegistersAllMastsCustomSailAndSailCreators()
  {
    var registry = new SailPrefabs();
    registry.OnRegister();

    Assert.That(AddedPieces, Has.Count.EqualTo(6), () => "Warnings:\n" + string.Join("\n", LoggedWarnings) + "\nErrors:\n" + string.Join("\n", LoggedErrors));
    Assert.That(RegisteredPrefabs.ContainsKey(PrefabNames.Tier1CustomSailName), Is.True, () => "Warnings:\n" + string.Join("\n", LoggedWarnings) + "\nErrors:\n" + string.Join("\n", LoggedErrors));
    Assert.That(SailCreatorComponent.sailPrefab, Is.SameAs(RegisteredPrefabs[PrefabNames.Tier1CustomSailName]));
    Assert.That(_addNetViewCalls, Is.EqualTo(5)); // 4 masts + 1 custom sail

    // Raft mast (Tier 1)
    var raftPiece = FindPiece(PrefabNames.Tier1RaftMastName);
    Assert.That(raftPiece, Is.Not.Null);
    var raftComp = raftPiece.PiecePrefab.GetComponent<Piece>();
    var raftMast = raftPiece.PiecePrefab.GetComponent<MastComponent>();
    Assert.That(raftComp.m_name, Is.EqualTo("$mb_raft_mast"));
    Assert.That(raftComp.m_description, Is.EqualTo("$mb_raft_mast_desc"));
    Assert.That(raftMast.m_allowSailRotation, Is.True);
    Assert.That(raftMast.m_allowSailShrinking, Is.True);
    Assert.That(MastVanillaSailClothField.GetValue(raftMast), Is.Not.Null);
    Assert.That(WearNTearCalls, Does.Contain((PrefabNames.Tier1RaftMastName, 1)));

    // Karve mast (Tier 2)
    var karvePiece = FindPiece(PrefabNames.Tier2RaftMastName);
    Assert.That(karvePiece, Is.Not.Null);
    var karveComp = karvePiece.PiecePrefab.GetComponent<Piece>();
    var karveMast = karvePiece.PiecePrefab.GetComponent<MastComponent>();
    Assert.That(karveComp.m_name, Is.EqualTo("$mb_karve_mast"));
    Assert.That(karveComp.m_description, Is.EqualTo("$mb_karve_mast_desc"));
    Assert.That(karveMast.m_allowSailRotation, Is.True);
    Assert.That(karveMast.m_allowSailShrinking, Is.True);
    Assert.That(MastVanillaSailClothField.GetValue(karveMast), Is.Not.Null);
    Assert.That(WearNTearCalls, Does.Contain((PrefabNames.Tier2RaftMastName, 2)));

    // Viking mast (Tier 3)
    var vikingPiece = FindPiece(PrefabNames.Tier3RaftMastName);
    Assert.That(vikingPiece, Is.Not.Null);
    var vikingComp = vikingPiece.PiecePrefab.GetComponent<Piece>();
    var vikingMast = vikingPiece.PiecePrefab.GetComponent<MastComponent>();
    Assert.That(vikingComp.m_name, Is.EqualTo("$mb_vikingship_mast"));
    Assert.That(vikingComp.m_description, Does.Contain("36"));
    Assert.That(vikingComp.transform.localScale, Is.EqualTo(new Vector3(2f, 2f, 2f)));
    Assert.That(vikingPiece.PiecePrefab.transform.localPosition, Is.EqualTo(new Vector3(0f, -1f, 0f)));
    Assert.That(vikingMast.m_sailObject!.name, Is.EqualTo(SailPrefabs.ValheimSailName));
    Assert.That(MastSailClothField.GetValue(vikingMast), Is.Not.Null);
    Assert.That(MastVanillaSailClothField.GetValue(vikingMast), Is.Not.Null);
    Assert.That(vikingMast.m_allowSailRotation, Is.True);
    Assert.That(vikingMast.m_allowSailShrinking, Is.True);
    Assert.That(WearNTearCalls, Does.Contain((PrefabNames.Tier3RaftMastName, 3)));

    // Drakkar mast (Tier 4)
    var drakkarPiece = FindPiece(PrefabNames.Tier4RaftMastName);
    Assert.That(drakkarPiece, Is.Not.Null);
    var drakkarComp = drakkarPiece.PiecePrefab.GetComponent<Piece>();
    var drakkarMast = drakkarPiece.PiecePrefab.GetComponent<MastComponent>();
    Assert.That(drakkarComp.m_name, Is.EqualTo("$valheim_vehicles_drakkalship_mast"));
    Assert.That(drakkarComp.m_description, Does.Contain("48"));
    Assert.That(drakkarComp.transform.localScale, Is.EqualTo(Vector3.one));
    Assert.That(MastVanillaSailClothField.GetValue(drakkarMast), Is.Not.Null);
    Assert.That(drakkarMast.m_allowSailRotation, Is.True);
    Assert.That(drakkarMast.m_allowSailShrinking, Is.True);
    Assert.That(WearNTearCalls, Does.Contain((PrefabNames.Tier4RaftMastName, 3)));

    // Custom sail prefab (not added as a Piece, added to PrefabManager directly)
    var customSail = RegisteredPrefabs[PrefabNames.Tier1CustomSailName];
    var customPiece = customSail.GetComponent<Piece>();
    var customMast = customSail.GetComponent<MastComponent>();
    var customSailComp = customSail.GetComponent<SailComponent>();
    Assert.That(customPiece.m_name, Is.EqualTo("$mb_sail"));
    Assert.That(customPiece.m_description, Is.EqualTo("$mb_sail_desc"));
    Assert.That(customMast.m_sailObject, Is.SameAs(customSail));
    Assert.That(customMast.m_allowSailRotation, Is.False);
    Assert.That(customMast.m_allowSailShrinking, Is.True);
    Assert.That(MastSailClothField.GetValue(customMast), Is.SameAs(SailComponentSailClothField.GetValue(customSailComp)));
    Assert.That(WearNTearCalls, Does.Contain((PrefabNames.Tier1CustomSailName, 1)));
    Assert.That(FixSnapPointCalls, Does.Contain(customSail));

    // Sail creators (3 and 4 corners)
    var creator3 = FindPiece($"{PrefabNames.SailCreator}_3");
    var creator4 = FindPiece($"{PrefabNames.SailCreator}_4");
    Assert.That(creator3, Is.Not.Null);
    Assert.That(creator4, Is.Not.Null);

    Assert.That(creator3.PiecePrefab.layer, Is.EqualTo(16));
    Assert.That(creator3.PiecePrefab.GetComponent<Piece>().m_name, Is.EqualTo("$mb_sail"));
    Assert.That(creator3.PiecePrefab.GetComponent<Piece>().m_description, Is.EqualTo("$mb_sail_3_desc"));
    Assert.That(creator3.PiecePrefab.GetComponent<Piece>().m_canRotate, Is.False);
    Assert.That(creator3.PiecePrefab.GetComponent<SailCreatorComponent>().m_sailSize, Is.EqualTo(3));
    Assert.That(creator3.PiecePrefab.GetComponent<MeshRenderer>().material.color, Is.EqualTo(Color.green));
    Assert.That(creator3.PiecePrefab.transform.localScale, Is.EqualTo(new Vector3(0.1f, 0.1f, 0.1f)));

    Assert.That(creator4.PiecePrefab.layer, Is.EqualTo(16));
    Assert.That(creator4.PiecePrefab.GetComponent<Piece>().m_name, Is.EqualTo("$mb_sail_4"));
    Assert.That(creator4.PiecePrefab.GetComponent<Piece>().m_description, Is.EqualTo("$mb_sail_4_desc"));
    Assert.That(creator4.PiecePrefab.GetComponent<Piece>().m_canRotate, Is.False);
    Assert.That(creator4.PiecePrefab.GetComponent<SailCreatorComponent>().m_sailSize, Is.EqualTo(4));

    Assert.That(SnapPointCalls, Has.Count.EqualTo(4));
    Assert.That(FixRopesCalls, Has.Count.EqualTo(4));
    Assert.That(FixCollisionLayerCalls, Has.Count.EqualTo(4));
    Assert.That(RequestedSprites, Does.Contain("raftmast"));
    Assert.That(RequestedSprites, Does.Contain("karvemast"));
    Assert.That(RequestedSprites, Does.Contain(SpriteNames.VikingMast));
    Assert.That(RequestedSprites, Does.Contain("customsail_tri"));
    Assert.That(RequestedSprites, Does.Contain("customsail"));
  }

  [Test]
  public void RegisterCustomSailCreator_OnHeadlessServer_SkipsMaterialAndScale()
  {
    _isHeadless = true;
    var registry = new SailPrefabs();
    var method = typeof(SailPrefabs).GetMethod("RegisterCustomSailCreator", BindingFlags.Instance | BindingFlags.NonPublic)!;

    method.Invoke(registry, new object[] { 3 });

    var creator3 = FindPiece($"{PrefabNames.SailCreator}_3");
    Assert.That(creator3, Is.Not.Null);
    Assert.That(creator3.PiecePrefab.transform.localScale, Is.EqualTo(Vector3.one));
  }

  [Test]
  public void RegisterCustomSailCreator_WithInvalidSailCount_LogsErrorAndDoesNotRegister()
  {
    var registry = new SailPrefabs();
    var method = typeof(SailPrefabs).GetMethod("RegisterCustomSailCreator", BindingFlags.Instance | BindingFlags.NonPublic)!;

    method.Invoke(registry, new object[] { 5 });

    Assert.That(AddedPieces, Is.Empty);
    Assert.That(LoggedErrors, Has.Count.EqualTo(1));
    Assert.That(LoggedErrors[0], Does.Contain("5"));
  }

  [TestCase(1, "$mb_raft_mast_desc", "12")]
  [TestCase(2, "$mb_karve_mast_desc", "24")]
  [TestCase(3, "$mb_vikingship_mast_desc", "36")]
  [TestCase(4, "$valheim_vehicles_drakkalship_mast_desc", "48")]
  public void GetTieredSailAreaText_ReturnsLocalizedDescriptionWithConfiguredArea(int tier, string expectedPrefix, string expectedArea)
  {
    var text = SailPrefabs.GetTieredSailAreaText(tier);

    Assert.That(text, Does.StartWith(expectedPrefix));
    Assert.That(text, Does.Contain($"<b>{expectedArea}</b>"));
  }

  [TestCase(0)]
  [TestCase(-1)]
  [TestCase(5)]
  public void GetTieredSailAreaText_ForUnknownTier_ReturnsEmptyString(int tier)
  {
    Assert.That(SailPrefabs.GetTieredSailAreaText(tier), Is.EqualTo(string.Empty));
  }

  [Test]
  public void IsSail_MatchesTier2ToTier4AndRejectsNonSailNames()
  {
    Assert.That(SailPrefabs.IsSail(PrefabNames.Tier2RaftMastName), Is.True);
    Assert.That(SailPrefabs.IsSail($"{PrefabNames.Tier2RaftMastName}(Clone)"), Is.True);
    Assert.That(SailPrefabs.IsSail(PrefabNames.Tier3RaftMastName), Is.True);
    Assert.That(SailPrefabs.IsSail(PrefabNames.Tier4RaftMastName), Is.True);
    Assert.That(SailPrefabs.IsSail("wood_floor"), Is.False);
    Assert.That(SailPrefabs.IsSail(""), Is.False);
    // NOTE: Pre-existing bug in SailPrefabs.IsSail: uses `&&` instead of `||` between
    // Tier1RaftMastName ("MBRaftMast") and Tier1CustomSailName ("MBSail"), so neither
    // Tier 1 prefab matches. Intentionally not asserting the buggy `false` return here.
  }
}
