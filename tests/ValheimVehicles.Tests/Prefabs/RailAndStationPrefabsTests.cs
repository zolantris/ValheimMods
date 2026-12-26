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
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class RailAndStationPrefabsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempCfgPath = string.Empty;

  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static readonly List<string> RegisteredPieces = new();
  private static readonly Dictionary<string, CustomPiece> PiecesByName = new();
  private static bool _fakePieceManagerNull;
  private static bool _fakeRecipeEnabled = true;

  private SpriteAtlas _prevSprites = null!;
  private Piece? _prevWoodFloor;
  private GameObject? _prevPylonTower;
  private GameObject? _prevVehicleStation;
  private GameObject? _prevMechSwitch;
  private ConfigEntry<bool>? _prevEnableRail;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.railstationprefabs.{Guid.NewGuid():N}");

    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_rs_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    _prevEnableRail = RailConfig.EnableRailPrefabs;
    RailConfig.EnableRailPrefabs = cfg.Bind("Rail", "EnableRailPrefabs", true);

    _prevSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevWoodFloor = LoadValheimAssets.woodFloorPiece;
    _prevPylonTower = LoadValheimVehicleAssets.PylonTower;
    _prevVehicleStation = LoadValheimVehicleAssets.VehicleStation;
    _prevMechSwitch = LoadValheimVehicleAssets.Mechanism_Switch;

    RegisteredPieces.Clear();
    PiecesByName.Clear();
    _fakePieceManagerNull = false;
    _fakeRecipeEnabled = true;
    PowerConsumerHookRegistry.Reset();

    typeof(RailPrefabs).GetField("_subscribedToRecipeChanges", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, false);
    typeof(VehicleStationPrefabs).GetField("_recipeListenerRegistered", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, false);

    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    var woodGo = new GameObject("WoodFloor");
    LoadValheimAssets.woodFloorPiece = woodGo.AddComponent<Piece>();
    LoadValheimVehicleAssets.PylonTower = null;
    LoadValheimVehicleAssets.VehicleStation = null;
    LoadValheimVehicleAssets.Mechanism_Switch = null;

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));

    PatchStrip(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(ReturnNull));
    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(Skip));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(Skip));
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }
    PatchAllOverloads(typeof(CustomPiece), "ApplyPieceConfig", nameof(Skip));
    PatchAllOverloads(typeof(PieceConfig), "Apply", nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManager));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }), nameof(CreateClonedPrefab));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string), typeof(bool) }), nameof(CreateEmptyPrefab));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManager));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPiece), new[] { typeof(string) }), nameof(GetPiece));

    PatchPrefix(AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }), nameof(CreatePrimitive));
    PatchPrefix(AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) }), nameof(ReturnNull));
    PatchPrefix(AccessTools.Method(typeof(Material), "CreateWithShader"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(Material), "CreateWithMaterial"), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), nameof(ReturnNull));

    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.HoistSnapPointsToPrefab), nameof(Skip));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixCollisionLayers), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)), nameof(ReturnNull));
    PatchAllOverloads(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), nameof(AddPieceForPrefab));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), nameof(AddPiece));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPrefabAlias), nameof(Skip));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName), nameof(GetPieceTableName));
    PatchAllOverloads(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName), nameof(SetCategoryName));
    PatchAllOverloads(typeof(PrefabRecipeConfig), nameof(PrefabRecipeConfig.GetRequirements), nameof(GetRequirements));
    PatchAllOverloads(typeof(PrefabRecipeConfig), nameof(PrefabRecipeConfig.IsRecipeEnabled), nameof(IsRecipeEnabled));
    PatchPrefix(AccessTools.Method(typeof(EmbeddedMechanismSwitch), nameof(EmbeddedMechanismSwitch.AttachToChild)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(VehiclePrefabs), nameof(VehiclePrefabs.OnEnabledChange)), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(VehiclePrefabs), nameof(VehiclePrefabs.GetRailVehicleRequirements)), nameof(GetRequirements));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(Skip));
  }

  [TearDown]
  public void TearDown()
  {
    PowerConsumerHookRegistry.Reset();
    LoadValheimVehicleAssets.VehicleSprites = _prevSprites;
    LoadValheimAssets.woodFloorPiece = _prevWoodFloor!;
    LoadValheimVehicleAssets.PylonTower = _prevPylonTower!;
    LoadValheimVehicleAssets.VehicleStation = _prevVehicleStation!;
    LoadValheimVehicleAssets.Mechanism_Switch = _prevMechSwitch!;
    RailConfig.EnableRailPrefabs = _prevEnableRail!;
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath)) File.Delete(_tempCfgPath);
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(RailAndStationPrefabsTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string name, string prefixName)
  {
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == name) PatchPrefix(m, prefixName);
    }
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(RailAndStationPrefabsTests), prefixName),
      transpiler: new HarmonyMethod(typeof(RailAndStationPrefabsTests), nameof(StripBody)));
  }

  private static IEnumerable<CodeInstruction> StripBody(IEnumerable<CodeInstruction> _, MethodBase original)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void)) yield return new CodeInstruction(OpCodes.Ldnull);
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool Skip() => false;
  private static bool ReturnNull(ref object? __result) { __result = null; return false; }
  private static bool GetPrefabManager(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }
  private static bool GetPieceManager(ref PieceManager? __result) { __result = _fakePieceManagerNull ? null : _fakePieceManager; return false; }
  private static bool CreateClonedPrefab(string __0, ref GameObject __result) { var go = new GameObject(__0); go.SetActive(false); __result = go; return false; }
  private static bool CreateEmptyPrefab(string __0, ref GameObject __result) { var go = new GameObject(__0); go.SetActive(false); __result = go; return false; }
  private static bool CreatePrimitive(ref GameObject __result) { var go = new GameObject("Cube"); go.AddComponent<BoxCollider>(); __result = go; return false; }
  private static bool AddPieceForPrefab(GameObject __1, ref Piece __result) { __result = __1.AddComponent<Piece>(); return false; }
  private static bool GetPiece(string __0, ref CustomPiece? __result) { PiecesByName.TryGetValue(__0, out __result); return false; }
  private static bool AddPiece(CustomPiece __0) { if (__0?.PiecePrefab != null) RegisteredPieces.Add(__0.PiecePrefab.name); return false; }
  private static bool GetPieceTableName(ref string __result) { __result = "Hammer"; return false; }
  private static bool SetCategoryName(ref string __result) { __result = "Rail"; return false; }
  private static bool GetRequirements(ref RequirementConfig[] __result) { __result = Array.Empty<RequirementConfig>(); return false; }
  private static bool IsRecipeEnabled(ref bool __result) { __result = _fakeRecipeEnabled; return false; }

  private CustomPiece MakeCustomPiece(string name)
  {
    var go = new GameObject(name);
    go.AddComponent<Piece>();
    return new CustomPiece(go, false, new PieceConfig());
  }

  [Test]
  public void RailPrefabs_RegistersViaAttachPylonHook_And_HandlesPlaceholderAndRecipeToggle()
  {
    var attachedCount = 0;
    PowerConsumerHookRegistry.AttachPylonHandler = _ => attachedCount++;

    new RailPrefabs().OnRegister();
    Assert.That(RegisteredPieces, Does.Contain(RailPrefabNames.RailRelaySpire));
    Assert.That(RegisteredPieces, Does.Contain(RailPrefabNames.RailController));
    Assert.That(attachedCount, Is.EqualTo(1));

    // Re-register with real PylonTower template
    var pylonTemplate = new GameObject("PylonTowerTemplate");
    pylonTemplate.SetActive(false);
    pylonTemplate.AddComponent<ZNetView>();
    pylonTemplate.AddComponent<Piece>();
    pylonTemplate.AddComponent<WearNTear>();
    LoadValheimVehicleAssets.PylonTower = pylonTemplate;
    LoadValheimVehicleAssets.RailVehicleControls = new GameObject("RailControlsTemplate");
    LoadValheimVehicleAssets.RailVehicleControls.SetActive(false);
    PatchPrefix(AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Instantiate), new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }), nameof(InstantiateChild));
    _instantiatedObj = pylonTemplate;
    new RailPrefabs().OnRegister();

    // Also cover placeholder RailController with Mechanism_Switch child
    LoadValheimVehicleAssets.RailVehicleControls = null;
    LoadValheimVehicleAssets.Mechanism_Switch = new GameObject("SwitchTemplate");
    LoadValheimVehicleAssets.Mechanism_Switch.SetActive(false);
    new RailPrefabs().OnRegister();
    LoadValheimVehicleAssets.Mechanism_Switch = null;

    // Helpers & recipe toggles
    _ = RailPrefabs.GetRailVehicleRequirements();
    var root = RailPrefabs.CreatePlaceholderRoot("Root");
    Assert.That(root, Is.Not.Null);
    var cube = RailPrefabs.AddCubePart(root.transform, "Part", Vector3.zero, Vector3.one, Color.white, false);
    Assert.That(cube.GetComponent<Collider>(), Is.Null);

    var cp = MakeCustomPiece(RailPrefabNames.RailRelaySpire);
    PiecesByName[RailPrefabNames.RailRelaySpire] = cp;
    _fakeRecipeEnabled = false;
    RailPrefabs.OnEnabledChange();
    Assert.That(cp.Piece.m_enabled, Is.False);

    _fakePieceManagerNull = true;
    RailPrefabs.OnEnabledChange();
    _fakePieceManagerNull = false;

    var onRecipe = typeof(RailPrefabs).GetMethod("OnRecipeEnabledChanged", BindingFlags.Static | BindingFlags.NonPublic)!;
    onRecipe.Invoke(null, new object[] { "unrelated", false });
    onRecipe.Invoke(null, new object[] { RailPrefabNames.RailRelaySpire, true });
  }

  [Test]
  public void VehicleStationPrefabs_RegistersBothPlaceholderAndTemplate_ViaAttachPylonHook()
  {
    var attachedCount = 0;
    PowerConsumerHookRegistry.AttachPylonHandler = _ => attachedCount++;

    // Placeholder path with Mechanism_Switch child
    LoadValheimVehicleAssets.Mechanism_Switch = new GameObject("StationSwitchTemplate");
    LoadValheimVehicleAssets.Mechanism_Switch.SetActive(false);
    PatchPrefix(AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Instantiate), new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }), nameof(InstantiateChild));
    new VehicleStationPrefabs().OnRegister();
    LoadValheimVehicleAssets.Mechanism_Switch = null;
    Assert.That(RegisteredPieces, Does.Contain(PrefabNames.VehicleStation));
    Assert.That(attachedCount, Is.EqualTo(1));

    // Template path with embedded pylon_tower child
    var template = new GameObject("StationTemplate");
    template.SetActive(false);
    var embedded = new GameObject("pylon_tower");
    embedded.transform.SetParent(template.transform, false);
    LoadValheimVehicleAssets.VehicleStation = template;
    new VehicleStationPrefabs().OnRegister();
    Assert.That(attachedCount, Is.EqualTo(2));

    var cp = MakeCustomPiece(PrefabNames.VehicleStation);
    PiecesByName[PrefabNames.VehicleStation] = cp;
    _fakeRecipeEnabled = false;
    var onRecipe = typeof(VehicleStationPrefabs).GetMethod("OnRecipeEnabledChanged", BindingFlags.Static | BindingFlags.NonPublic)!;
    onRecipe.Invoke(null, new object[] { "other", false });
    onRecipe.Invoke(null, new object[] { PrefabNames.VehicleStation, false });
    Assert.That(cp.Piece.m_enabled, Is.False);
    _fakePieceManagerNull = true;
    onRecipe.Invoke(null, new object[] { PrefabNames.VehicleStation, true });
  }

  private static GameObject? _instantiatedObj;
  private static bool InstantiateChild(UnityEngine.Object __0, Transform __1, ref UnityEngine.Object __result)
  {
    var go = new GameObject(__0 != null ? __0.name : "Child");
    go.SetActive(false);
    go.transform.SetParent(__1, false);
    __result = go;
    return false;
  }
}
