using System;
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
using ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class PrefabRegistryClassesTests
{
  private sealed class DummyRegisterPrefab : RegisterPrefab<DummyRegisterPrefab>
  {
    public static int OnRegisterCalls;
    public static Action? OnRegisterAction;

    public override void OnRegister()
    {
      OnRegisterCalls++;
      OnRegisterAction?.Invoke();
    }
  }

  private sealed class BaseVirtualRegisterPrefab : RegisterPrefab<BaseVirtualRegisterPrefab>
  {
  }

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempDir = null!;
  private ConfigFile _configFile = null!;

  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static ItemManager? _fakeItemManager;
  private static bool _returnNullPrefabManager;
  private static bool _returnNullPieceManager;
  private static bool _returnNullItemManager;

  private static bool _addPieceResult;
  private static bool _addItemResult;
  private static bool _addPieceTableResult;
  private static bool _createClonedPrefabThrows;
  private static readonly List<CustomPiece> AddedPieces = new();
  private static readonly List<CustomItem> AddedItems = new();
  private static readonly List<CustomPieceTable> AddedPieceTables = new();
  private static readonly Dictionary<string, GameObject> FakePrefabs = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, CustomPiece> FakePieces = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, PieceTable> FakePieceTables = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, Piece.PieceCategory> FakePieceCategories = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, Sprite> FakeSprites = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, UnityEngine.Object?> FakeBundleAssets = new(StringComparer.Ordinal);
  private static PieceTable? _fakeResolvedPieceTable;
  private static string _fakePieceTableName = VehicleHammerTableRegistry.VehicleHammerTableName;
  private static int _addNetViewCalls;
  private static int _addPieceForPrefabCalls;
  private static string? _lastPieceForPrefabName;
  private static readonly List<PieceConfig> CapturedPieceConfigs = new();
  private static readonly List<ItemConfig> CapturedItemConfigs = new();

  private PrefabManager? _prevPrefabManagerInstance;
  private PieceManager? _prevPieceManagerInstance;
  private ItemManager? _prevItemManagerInstance;
  private Game? _prevGameInstance;
  private Localization? _prevLocalizationInstance;
  private Delegate? _prevOnLanguageChange;
  private Delegate? _prevOnOrderChanged;
  private List<string>? _prevEffectiveOrder;
  private ConfigEntry<string>? _prevOrderCsv;
  private ConfigEntry<bool>? _prevAllowExperimental;
  private CustomPieceTable? _prevVehicleHammerTable;
  private bool _prevHasRegisteredNautilus;
  private SpriteAtlas? _prevVehicleSprites;
  private GameObject? _prevVehicleHammer;
  private GameObject? _prevShipNautilus;
  private Piece? _prevWoodFloorPiece;

  private static readonly FieldInfo? PrefabManagerInstanceField =
    AccessTools.Field(typeof(PrefabManager), "_instance");
  private static readonly FieldInfo? PieceManagerInstanceField =
    AccessTools.Field(typeof(PieceManager), "_instance");
  private static readonly FieldInfo? ItemManagerInstanceField =
    AccessTools.Field(typeof(ItemManager), "_instance");
  private static readonly FieldInfo? GameInstanceField =
    AccessTools.Field(typeof(Game), "<instance>k__BackingField")
    ?? AccessTools.Field(typeof(Game), "m_instance")
    ?? AccessTools.Field(typeof(Game), "s_instance");
  private static readonly FieldInfo? LocalizationInstanceField =
    AccessTools.Field(typeof(Localization), "m_instance") ?? AccessTools.Field(typeof(Localization), "s_instance");
  private static Localization? _fakeLocalization;
  private static readonly FieldInfo? LocalizationOnLanguageChangeField =
    AccessTools.Field(typeof(Localization), "OnLanguageChange");
  private static readonly FieldInfo? OnOrderChangedField =
    typeof(PrefabConfig.VehicleHammerOrder).GetField("OnOrderChanged", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
  private static readonly FieldInfo? EffectiveOrderField =
    typeof(PrefabConfig.VehicleHammerOrder).GetField("_effectiveOrder", BindingFlags.Static | BindingFlags.NonPublic);
  private static readonly PropertyInfo? OrderCsvProp =
    typeof(PrefabConfig.VehicleHammerOrder).GetProperty(nameof(PrefabConfig.VehicleHammerOrder.VehicleHammerCategoryOrderCsv));
  private static readonly PropertyInfo? VehicleHammerTableProp =
    typeof(VehicleHammerTableRegistry).GetProperty(nameof(VehicleHammerTableRegistry.VehicleHammerTable), BindingFlags.Static | BindingFlags.Public);

  private static readonly BepInEx.PluginInfo FakePluginInfo = CreateFakePluginInfo();

  private static BepInEx.PluginInfo CreateFakePluginInfo()
  {
    var info = (BepInEx.PluginInfo)RuntimeHelpers.GetUninitializedObject(typeof(BepInEx.PluginInfo));
    typeof(BepInEx.PluginInfo)
      .GetField("<Metadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(info, new BepInEx.BepInPlugin("valheimvehicles.tests", "ValheimVehiclesTests", "1.0.0"));
    return info;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());
    _harmony = new Harmony($"com.valheimvehicles.tests.prefabregistryclasses.{Guid.NewGuid():N}");

    _tempDir = Path.Combine(Path.GetTempPath(), $"vv_prefab_classes_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _configFile = new ConfigFile(Path.Combine(_tempDir, "test.cfg"), false) { SaveOnConfigSet = false };

    ResetStaticFakes();
    DummyRegisterPrefab.OnRegisterCalls = 0;
    DummyRegisterPrefab.OnRegisterAction = null;

    _prevPrefabManagerInstance = PrefabManagerInstanceField?.GetValue(null) as PrefabManager;
    _prevPieceManagerInstance = PieceManagerInstanceField?.GetValue(null) as PieceManager;
    _prevItemManagerInstance = ItemManagerInstanceField?.GetValue(null) as ItemManager;
    _prevGameInstance = GameInstanceField?.GetValue(null) as Game;
    _prevLocalizationInstance = LocalizationInstanceField?.GetValue(null) as Localization;
    _fakeLocalization = null;
    _prevOnLanguageChange = LocalizationOnLanguageChangeField?.GetValue(null) as Delegate;
    _prevOnOrderChanged = OnOrderChangedField?.GetValue(null) as Delegate;
    _prevEffectiveOrder = EffectiveOrderField?.GetValue(null) as List<string> is { } order
      ? new List<string>(order)
      : null;
    _prevOrderCsv = PrefabConfig.VehicleHammerOrder.VehicleHammerCategoryOrderCsv;
    _prevAllowExperimental = PrefabConfig.AllowExperimentalPrefabs;
    _prevVehicleHammerTable = VehicleHammerTableRegistry.VehicleHammerTable;
    _prevHasRegisteredNautilus = ExperimentalPrefabRegistry.HasRegisteredNautilus;
    _prevVehicleSprites = LoadValheimVehicleAssets.VehicleSprites;
    _prevVehicleHammer = LoadValheimVehicleAssets.VehicleHammer;
    _prevShipNautilus = LoadValheimVehicleAssets.ShipNautilus;
    _prevWoodFloorPiece = LoadValheimAssets.woodFloorPiece;

    OnOrderChangedField?.SetValue(null, null);
    LocalizationOnLanguageChangeField?.SetValue(null, null);
    ExperimentalPrefabRegistry.HasRegisteredNautilus = false;
    VehicleHammerTableProp?.SetValue(null, null);
    PrefabConfig.AllowExperimentalPrefabs = _configFile.Bind(PrefabConfig.PrefabConfigKey, "AllowExperimentalPrefabs", false);

    // Patch static type initializers before touching Jotunn singletons
    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(SkipMethod));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(SkipMethod));
    PatchPrefix(typeof(ItemManager).TypeInitializer, nameof(SkipMethod));

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));
    _fakeItemManager = (ItemManager)RuntimeHelpers.GetUninitializedObject(typeof(ItemManager));

    PrefabManagerInstanceField?.SetValue(null, _fakePrefabManager);
    PieceManagerInstanceField?.SetValue(null, _fakePieceManager);
    ItemManagerInstanceField?.SetValue(null, _fakeItemManager);

    var fakeAtlas = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    LoadValheimVehicleAssets.VehicleSprites = fakeAtlas;

    // Patch Awake hooks before adding any Valheim components
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(PieceTable), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ZSyncTransform), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(ItemDrop), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertyGetter(typeof(Localization), nameof(Localization.instance)), nameof(Localization_GetInstance));

    var woodFloorGo = new GameObject("wood_floor_stub");
    var woodPiece = woodFloorGo.AddComponent<Piece>();
    woodPiece.m_placeEffect = new EffectList { m_effectPrefabs = new[] { new EffectList.EffectData() } };
    LoadValheimAssets.woodFloorPiece = woodPiece;

    // Jotunn entity construction glue
    var bepUtilsType = AccessTools.TypeByName("Jotunn.Utils.BepInExUtils");
    if (bepUtilsType != null)
    {
      foreach (var m in bepUtilsType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
      {
        if (m.Name == "GetPluginInfoFromAssembly" && !m.IsGenericMethod)
          PatchPrefix(m, nameof(BepInExUtils_GetPluginInfo));
      }
    }

    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(SkipMethod));
      }
    }

    PatchAllOverloads(typeof(CustomPiece), "ApplyPieceConfig", nameof(SkipMethod));
    PatchAllOverloads(typeof(PieceConfig), "Apply", nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(SkipMethod));
    PatchAllOverloads(typeof(CustomItem), "ApplyItemConfig", nameof(SkipMethod));
    PatchAllOverloads(typeof(ItemConfig), "Apply", nameof(SkipMethod));
    PatchAllOverloads(typeof(PieceTableConfig), "Apply", nameof(SkipMethod));
    PatchAllOverloads(typeof(PieceManager), "AddPieceCategory", nameof(SkipMethod));

    // Capture configs constructed for CustomPiece / CustomItem
    PatchPrefix(AccessTools.Constructor(typeof(CustomPiece), new[] { typeof(GameObject), typeof(bool), typeof(PieceConfig) }), nameof(CustomPiece_Ctor));
    PatchPrefix(AccessTools.Constructor(typeof(CustomItem), new[] { typeof(GameObject), typeof(bool), typeof(ItemConfig) }), nameof(CustomItem_Ctor));

    // Jotunn managers
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(PrefabManager_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }), nameof(PrefabManager_CreateClonedPrefab));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.GetPrefab), new[] { typeof(string) }), nameof(PrefabManager_GetPrefab));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string), typeof(bool) }), nameof(PrefabManager_CreateEmptyPrefab2));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string) }), nameof(PrefabManager_CreateEmptyPrefab1));

    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(PieceManager_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPiece), new[] { typeof(string) }), nameof(PieceManager_GetPiece));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPieceTable), new[] { typeof(string) }), nameof(PieceManager_GetPieceTable));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.AddPieceTable), new[] { typeof(CustomPieceTable) }), nameof(PieceManager_AddPieceTable));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPieceCategory), new[] { typeof(string) }), nameof(PieceManager_GetPieceCategory));

    PatchPrefix(AccessTools.PropertyGetter(typeof(ItemManager), nameof(ItemManager.Instance)), nameof(ItemManager_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(ItemManager), nameof(ItemManager.AddItem), new[] { typeof(CustomItem) }), nameof(ItemManager_AddItem));

    // PrefabRegistryController & PrefabRegistryHelpers seams
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }), nameof(RegistryController_AddPiece));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)), nameof(RegistryController_GetPieceTableName));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTable)), nameof(RegistryController_GetPieceTable));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName), new[] { typeof(string) }), nameof(RegistryController_SetCategoryName));

    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence), new[] { typeof(GameObject), typeof(bool) }), nameof(Helpers_AddNetViewWithPersistence));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), new[] { typeof(string), typeof(GameObject) }), nameof(Helpers_AddPieceForPrefab));

    // Unity / Valheim lifecycle & rendering stubs
    PatchStrip(AccessTools.Method(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), new[] { typeof(string) }), nameof(SpriteAtlas_GetSprite));
    var assetBundleType = AccessTools.TypeByName("UnityEngine.AssetBundle");
    if (assetBundleType != null)
    {
      PatchStrip(AccessTools.Method(assetBundleType, "LoadAsset", new[] { typeof(string), typeof(Type) }), nameof(AssetBundle_LoadAsset));
    }
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    LocalizationOnLanguageChangeField?.SetValue(null, _prevOnLanguageChange);
    OnOrderChangedField?.SetValue(null, _prevOnOrderChanged);
    if (_prevEffectiveOrder != null) EffectiveOrderField?.SetValue(null, _prevEffectiveOrder);
    OrderCsvProp?.SetValue(null, _prevOrderCsv);
    PrefabConfig.AllowExperimentalPrefabs = _prevAllowExperimental!;
    VehicleHammerTableProp?.SetValue(null, _prevVehicleHammerTable);
    ExperimentalPrefabRegistry.HasRegisteredNautilus = _prevHasRegisteredNautilus;
    LoadValheimVehicleAssets.VehicleSprites = _prevVehicleSprites!;
    LoadValheimVehicleAssets.VehicleHammer = _prevVehicleHammer!;
    LoadValheimVehicleAssets.ShipNautilus = _prevShipNautilus!;
    LoadValheimAssets.woodFloorPiece = _prevWoodFloorPiece!;

    PrefabManagerInstanceField?.SetValue(null, _prevPrefabManagerInstance);
    PieceManagerInstanceField?.SetValue(null, _prevPieceManagerInstance);
    ItemManagerInstanceField?.SetValue(null, _prevItemManagerInstance);
    GameInstanceField?.SetValue(null, _prevGameInstance);
    _fakeLocalization = null;
    LocalizationInstanceField?.SetValue(null, _prevLocalizationInstance);

    AssetBundleRegistry.Reset();
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.Nautilus);
    ResetStaticFakes();

    if (Directory.Exists(_tempDir))
    {
      try { Directory.Delete(_tempDir, true); } catch { /* ignore cleanup races */ }
    }

    _unity.Dispose();
  }

  private static void ResetStaticFakes()
  {
    _returnNullPrefabManager = false;
    _returnNullPieceManager = false;
    _returnNullItemManager = false;
    _addPieceResult = true;
    _addItemResult = true;
    _addPieceTableResult = true;
    _createClonedPrefabThrows = false;
    AddedPieces.Clear();
    AddedItems.Clear();
    AddedPieceTables.Clear();
    FakePrefabs.Clear();
    FakePieces.Clear();
    FakePieceTables.Clear();
    FakePieceCategories.Clear();
    FakeSprites.Clear();
    FakeBundleAssets.Clear();
    _fakeResolvedPieceTable = null;
    _fakePieceTableName = VehicleHammerTableRegistry.VehicleHammerTableName;
    _addNetViewCalls = 0;
    _addPieceForPrefabCalls = 0;
    _lastPieceForPrefabName = null;
    CapturedPieceConfigs.Clear();
    CapturedItemConfigs.Clear();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PrefabRegistryClassesTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string methodName, string prefixName)
  {
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == methodName && !m.IsGenericMethod)
        PatchPrefix(m, prefixName);
    }
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(PrefabRegistryClassesTests), prefixName),
      transpiler: new HarmonyMethod(typeof(PrefabRegistryClassesTests), nameof(StripOriginalBody)));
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

  private static bool BepInExUtils_GetPluginInfo(ref BepInEx.PluginInfo __result)
  {
    __result = FakePluginInfo;
    return false;
  }

  private static bool PrefabManager_GetInstance(ref PrefabManager? __result)
  {
    __result = _returnNullPrefabManager ? null : _fakePrefabManager;
    return false;
  }

  private static bool PieceManager_GetInstance(ref PieceManager? __result)
  {
    __result = _returnNullPieceManager ? null : _fakePieceManager;
    return false;
  }

  private static bool ItemManager_GetInstance(ref ItemManager? __result)
  {
    __result = _returnNullItemManager ? null : _fakeItemManager;
    return false;
  }

  private static bool PrefabManager_CreateClonedPrefab(string __0, GameObject __1, ref GameObject __result)
  {
    if (_createClonedPrefabThrows) throw new InvalidOperationException("Simulated clone failure");
    __1.name = __0;
    FakePrefabs[__0] = __1;
    __result = __1;
    return false;
  }

  private static bool PrefabManager_GetPrefab(string __0, ref GameObject? __result)
  {
    FakePrefabs.TryGetValue(__0, out __result);
    return false;
  }

  private static bool PrefabManager_CreateEmptyPrefab2(string __0, bool __1, ref GameObject __result)
  {
    __result = new GameObject(__0);
    return false;
  }

  private static bool PrefabManager_CreateEmptyPrefab1(string __0, ref GameObject __result)
  {
    __result = new GameObject(__0);
    return false;
  }

  private static bool PieceManager_GetPiece(string __0, ref CustomPiece? __result)
  {
    FakePieces.TryGetValue(__0, out __result);
    return false;
  }

  private static bool PieceManager_GetPieceTable(string __0, ref PieceTable? __result)
  {
    FakePieceTables.TryGetValue(__0, out __result);
    return false;
  }

  private static bool PieceManager_AddPieceTable(CustomPieceTable __0, ref bool __result)
  {
    AddedPieceTables.Add(__0);
    __result = _addPieceTableResult;
    if (_addPieceTableResult && __0 != null && __0.PieceTable != null)
    {
      FakePieceTables[VehicleHammerTableRegistry.VehicleHammerTableName] = __0.PieceTable;
    }
    return false;
  }

  private static bool PieceManager_GetPieceCategory(string __0, ref Piece.PieceCategory? __result)
  {
    if (FakePieceCategories.TryGetValue(__0, out var cat))
    {
      __result = cat;
      return false;
    }
    __result = null;
    return false;
  }

  private static bool ItemManager_AddItem(CustomItem __0, ref bool __result)
  {
    AddedItems.Add(__0);
    __result = _addItemResult;
    return false;
  }

  private static bool CustomPiece_Ctor(CustomPiece __instance, GameObject __0, bool __1, PieceConfig __2)
  {
    CapturedPieceConfigs.Add(__2);
    var piece = __0.GetComponent<Piece>();
    typeof(CustomPiece).GetField("<PiecePrefab>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(__instance, __0);
    typeof(CustomPiece).GetField("<Piece>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(__instance, piece);
    return false;
  }

  private static bool CustomItem_Ctor(CustomItem __instance, GameObject __0, bool __1, ItemConfig __2)
  {
    CapturedItemConfigs.Add(__2);
    var itemDrop = __0.GetComponent<ItemDrop>();
    typeof(CustomItem).GetField("<ItemPrefab>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(__instance, __0);
    typeof(CustomItem).GetField("<ItemDrop>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(__instance, itemDrop);
    return false;
  }

  private static bool RegistryController_AddPiece(CustomPiece __0, bool __1, ref bool __result)
  {
    AddedPieces.Add(__0);
    __result = _addPieceResult;
    return false;
  }

  private static bool RegistryController_GetPieceTableName(ref string __result)
  {
    __result = _fakePieceTableName;
    return false;
  }

  private static bool RegistryController_GetPieceTable(ref PieceTable? __result)
  {
    __result = _fakeResolvedPieceTable;
    return false;
  }

  private static bool RegistryController_SetCategoryName(string __0, ref string __result)
  {
    __result = __0;
    return false;
  }

  private static bool Helpers_AddNetViewWithPersistence(GameObject __0, bool __1, ref ZNetView __result)
  {
    _addNetViewCalls++;
    var nv = __0.GetComponent<ZNetView>();
    if (nv == null) nv = __0.AddComponent<ZNetView>();
    nv.m_persistent = true;
    __result = nv;
    return false;
  }

  private static bool Helpers_AddPieceForPrefab(string __0, GameObject __1, ref Piece __result)
  {
    _addPieceForPrefabCalls++;
    _lastPieceForPrefabName = __0;
    var p = __1.AddComponent<Piece>();
    p.name = __0;
    __result = p;
    return false;
  }

  private static bool SpriteAtlas_GetSprite(string __0, ref Sprite? __result)
  {
    FakeSprites.TryGetValue(__0, out __result);
    return false;
  }

  private static bool AssetBundle_LoadAsset(string __0, Type __1, ref UnityEngine.Object? __result)
  {
    FakeBundleAssets.TryGetValue(__0, out __result);
    return false;
  }

  private static Sprite CreateFakeSprite() =>
    (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));

  private static void SetGameInstancePresent()
  {
    var fakeGame = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
    GameInstanceField?.SetValue(null, fakeGame);
  }

  private static void SeedDefaultCategoryMappings()
  {
    FakePieceCategories.Clear();
    var all = VehicleHammerTableCategories.AllVehicleHammerCategoriesFallbackNames;
    for (var i = 0; i < all.Count; i++)
    {
      FakePieceCategories[all[i]] = (Piece.PieceCategory)(100 + i);
    }
  }

  // ==================== RegisterPrefab<TSelf> ====================

  [Test]
  public void RegisterPrefab_SkipsWhenManagersAreNull()
  {
    _returnNullPrefabManager = true;
    PrefabManagerInstanceField?.SetValue(null, null);
    DummyRegisterPrefab.Register();
    Assert.That(DummyRegisterPrefab.OnRegisterCalls, Is.EqualTo(0));

    _returnNullPrefabManager = false;
    PrefabManagerInstanceField?.SetValue(null, _fakePrefabManager);
    _returnNullPieceManager = true;
    PieceManagerInstanceField?.SetValue(null, null);
    DummyRegisterPrefab.Register();
    Assert.That(DummyRegisterPrefab.OnRegisterCalls, Is.EqualTo(0));
  }

  [Test]
  public void RegisterPrefab_InvokesOnRegisterAndCatchesExceptions()
  {
    DummyRegisterPrefab.Register();
    Assert.That(DummyRegisterPrefab.OnRegisterCalls, Is.EqualTo(1));

    DummyRegisterPrefab.OnRegisterAction = () => throw new InvalidOperationException("Boom");
    Assert.DoesNotThrow(DummyRegisterPrefab.Register);
    Assert.That(DummyRegisterPrefab.OnRegisterCalls, Is.EqualTo(2));

    Assert.DoesNotThrow(BaseVirtualRegisterPrefab.Register);
  }

  [Test]
  public void RegisterPrefab_TryRegister_InvokesActionAndCatchesExceptions()
  {
    var controller = new DummyRegisterPrefab();
    var ran = false;
    controller.TryRegister(() => ran = true);
    Assert.That(ran, Is.True);

    Assert.DoesNotThrow(() => controller.TryRegister(() => throw new InvalidOperationException("Step failed")));
  }

  // ==================== CommandsPieceRegistry ====================

  [Test]
  public void CommandsPieceRegistry_OnRegister_RegistersBothCommandPiecesWithExpectedConfigs()
  {
    var anchorSprite = CreateFakeSprite();
    FakeSprites[SpriteNames.Anchor] = anchorSprite;

    new CommandsPieceRegistry().OnRegister();

    Assert.That(AddedPieces, Has.Count.EqualTo(2));
    Assert.That(CapturedPieceConfigs, Has.Count.EqualTo(2));

    Assert.Multiple(() =>
    {
      Assert.That(AddedPieces[0].PiecePrefab.name, Is.EqualTo("Vehicle_CreativeModeToggle"));
      Assert.That(AddedPieces[0].PiecePrefab.GetComponent<CommandsPieceRegistry.CommandPieceController>(), Is.Not.Null);
      Assert.That(CapturedPieceConfigs[0].PieceTable, Is.EqualTo(_fakePieceTableName));
      Assert.That(CapturedPieceConfigs[0].Category, Is.EqualTo(VehicleHammerTableCategories.Tools));
      Assert.That(CapturedPieceConfigs[0].Icon, Is.SameAs(anchorSprite));
      Assert.That(CapturedPieceConfigs[0].Name, Is.EqualTo("Toggle Edit-Mode"));
      Assert.That(CapturedPieceConfigs[0].Description, Does.Contain("<creative>"));

      Assert.That(AddedPieces[1].PiecePrefab.name, Is.EqualTo("Vehicle_DebugMenu"));
      Assert.That(AddedPieces[1].PiecePrefab.GetComponent<CommandsPieceRegistry.CommandPieceController>(), Is.Not.Null);
      Assert.That(CapturedPieceConfigs[1].PieceTable, Is.EqualTo(_fakePieceTableName));
      Assert.That(CapturedPieceConfigs[1].Category, Is.EqualTo(VehicleHammerTableCategories.Tools));
      Assert.That(CapturedPieceConfigs[1].Icon, Is.SameAs(anchorSprite));
      Assert.That(CapturedPieceConfigs[1].Name, Is.EqualTo("Toggle Debug Menu"));
      Assert.That(CapturedPieceConfigs[1].Description, Is.Not.Empty);
    });
  }

  [Test]
  public void CommandsPieceRegistry_OnRegister_HandlesAddPieceFailureWithoutThrowing()
  {
    _addPieceResult = false;
    Assert.DoesNotThrow(() => new CommandsPieceRegistry().OnRegister());
    Assert.That(AddedPieces, Has.Count.EqualTo(2));
  }

  // ==================== ExperimentalPrefabRegistry ====================

  [Test]
  public void ExperimentalPrefabRegistry_GuardsWhenManagersOrGameAreNull()
  {
    PrefabConfig.AllowExperimentalPrefabs.Value = true;
    LoadValheimVehicleAssets.ShipNautilus = new GameObject("nautilus_src");

    // Null PrefabManager
    _returnNullPrefabManager = true;
    PrefabManagerInstanceField?.SetValue(null, null);
    ExperimentalPrefabRegistry.OnExperimentalPrefabSettingsChange(this, EventArgs.Empty);
    ExperimentalPrefabRegistry.RegisterNautilus();
    Assert.That(ExperimentalPrefabRegistry.HasRegisteredNautilus, Is.False);

    // Null PieceManager
    _returnNullPrefabManager = false;
    PrefabManagerInstanceField?.SetValue(null, _fakePrefabManager);
    _returnNullPieceManager = true;
    PieceManagerInstanceField?.SetValue(null, null);
    ExperimentalPrefabRegistry.OnExperimentalPrefabSettingsChange(this, EventArgs.Empty);
    Assert.That(ExperimentalPrefabRegistry.HasRegisteredNautilus, Is.False);

    // Non-null managers, null Game.instance
    _returnNullPieceManager = false;
    PieceManagerInstanceField?.SetValue(null, _fakePieceManager);
    GameInstanceField?.SetValue(null, null);
    ExperimentalPrefabRegistry.OnExperimentalPrefabSettingsChange(this, EventArgs.Empty);
    Assert.That(ExperimentalPrefabRegistry.HasRegisteredNautilus, Is.False);
    Assert.That(AddedPieces, Is.Empty);
  }

  [Test]
  public void ExperimentalPrefabRegistry_SkipsWhenDisabledOrAssetUnavailable()
  {
    SetGameInstancePresent();
    PrefabConfig.AllowExperimentalPrefabs.Value = false;
    LoadValheimVehicleAssets.ShipNautilus = new GameObject("nautilus_src");

    new ExperimentalPrefabRegistry().OnRegister();
    Assert.That(ExperimentalPrefabRegistry.HasRegisteredNautilus, Is.False);
    Assert.That(AddedPieces, Is.Empty);

    // Enabled but both ShipNautilus and underwater bundle asset are unavailable
    PrefabConfig.AllowExperimentalPrefabs.Value = true;
    LoadValheimVehicleAssets.ShipNautilus = null!;
    ExperimentalPrefabRegistry.RegisterNautilus();
    Assert.That(ExperimentalPrefabRegistry.HasRegisteredNautilus, Is.False);
    Assert.That(AddedPieces, Is.Empty);
  }

  [Test]
  public void ExperimentalPrefabRegistry_RegistersFromDirectAssetAndGuardsDuplicateRegistration()
  {
    SetGameInstancePresent();
    PrefabConfig.AllowExperimentalPrefabs.Value = true;
    var nautilusSrc = new GameObject("nautilus_src");
    LoadValheimVehicleAssets.ShipNautilus = nautilusSrc;

    new ExperimentalPrefabRegistry().OnRegister();

    Assert.Multiple(() =>
    {
      Assert.That(ExperimentalPrefabRegistry.HasRegisteredNautilus, Is.True);
      Assert.That(_addNetViewCalls, Is.EqualTo(1));
      Assert.That(_addPieceForPrefabCalls, Is.EqualTo(1));
      Assert.That(_lastPieceForPrefabName, Is.EqualTo(PrefabNames.Nautilus));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(AddedPieces[0].PiecePrefab.name, Is.EqualTo(PrefabNames.Nautilus));
      Assert.That(CapturedPieceConfigs[0].PieceTable, Is.EqualTo(_fakePieceTableName));
      Assert.That(CapturedPieceConfigs[0].Category, Is.EqualTo(VehicleHammerTableCategories.Structure));
      Assert.That(CapturedPieceConfigs[0].Enabled, Is.True);
      Assert.That(CapturedPieceConfigs[0].Requirements, Has.Length.EqualTo(1));
      Assert.That(CapturedPieceConfigs[0].Requirements[0].Item, Is.EqualTo("Bronze"));
      Assert.That(CapturedPieceConfigs[0].Requirements[0].Amount, Is.EqualTo(200));
      Assert.That(CapturedPieceConfigs[0].Requirements[0].Recover, Is.True);
    });

    // Clear prefab lookup to hit the HasRegisteredNautilus early-return guard
    FakePrefabs.Clear();
    ExperimentalPrefabRegistry.RegisterNautilus();
    Assert.That(AddedPieces, Has.Count.EqualTo(1));
  }

  [Test]
  public void ExperimentalPrefabRegistry_RegistersFromUnderwaterBundleFallback_AndRecoversOnError()
  {
    SetGameInstancePresent();
    PrefabConfig.AllowExperimentalPrefabs.Value = true;
    LoadValheimVehicleAssets.ShipNautilus = null!;

    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-underwater", fakeBundle);
    var bundleNautilus = new GameObject("nautilus_bundle_src");
    FakeBundleAssets["nautilus.prefab"] = bundleNautilus;

    // First attempt throws inside CreateClonedPrefab -> resets flag to false
    _createClonedPrefabThrows = true;
    Assert.DoesNotThrow(() => ExperimentalPrefabRegistry.OnExperimentalPrefabSettingsChange(this, EventArgs.Empty));
    Assert.That(ExperimentalPrefabRegistry.HasRegisteredNautilus, Is.False);
    Assert.That(AddedPieces, Is.Empty);

    // Second attempt succeeds via bundle fallback
    _createClonedPrefabThrows = false;
    ExperimentalPrefabRegistry.RegisterNautilus();
    Assert.That(ExperimentalPrefabRegistry.HasRegisteredNautilus, Is.True);
    Assert.That(AddedPieces, Has.Count.EqualTo(1));
    Assert.That(AddedPieces[0].PiecePrefab, Is.SameAs(bundleNautilus));

    // When disabled with prefab present but no registered CustomPiece, exits cleanly.
    // Note: when piece != null, production code assigns piece.Piece.enabled = false (Component)
    // instead of piece.Piece.m_enabled = false (Piece visibility flag); flagged for review, not cemented.
    PrefabConfig.AllowExperimentalPrefabs.Value = false;
    Assert.DoesNotThrow(ExperimentalPrefabRegistry.RegisterNautilus);
  }

  // ==================== VehicleHammerItemRegistry ====================

  [Test]
  public void VehicleHammerItemRegistry_VehicleBuildHammer_ReturnsFalseForInteractAndUseItem()
  {
    var go = new GameObject("HammerInteractable");
    var hammer = go.AddComponent<VehicleHammerItemRegistry.VehicleBuildHammer>();
    Assert.That(hammer.Interact(null!, false, false), Is.False);
    Assert.That(hammer.UseItem(null!, null!), Is.False);
  }

  [Test]
  public void VehicleHammerItemRegistry_SkipsWhenHammerAssetMissing()
  {
    LoadValheimVehicleAssets.VehicleHammer = null!;
    new VehicleHammerItemRegistry().OnRegister();
    Assert.That(AddedItems, Is.Empty);
  }

  [Test]
  public void VehicleHammerItemRegistry_OnRegister_ConfiguresComponentsItemDataAndItemConfig()
  {
    var hammerGo = new GameObject("VehicleHammerSrc");
    var hammerIcon = CreateFakeSprite();
    var pieceTableGo = new GameObject("HammerPieceTable");
    var pieceTable = pieceTableGo.AddComponent<PieceTable>();
    LoadValheimVehicleAssets.VehicleHammer = hammerGo;
    FakeSprites[SpriteNames.VehicleHammer] = hammerIcon;
    _fakeResolvedPieceTable = pieceTable;

    new VehicleHammerItemRegistry().OnRegister();

    Assert.That(AddedItems, Has.Count.EqualTo(1));
    Assert.That(CapturedItemConfigs, Has.Count.EqualTo(1));

    var nv = hammerGo.GetComponent<ZNetView>();
    var zsync = hammerGo.GetComponent<ZSyncTransform>();
    var drop = hammerGo.GetComponent<ItemDrop>();
    var shared = drop.m_itemData.m_shared;
    var cfg = CapturedItemConfigs[0];

    Assert.Multiple(() =>
    {
      Assert.That(nv, Is.Not.Null);
      Assert.That(nv.m_persistent, Is.True);
      Assert.That(zsync, Is.Not.Null);
      Assert.That(zsync.m_syncBodyVelocity, Is.False);
      Assert.That(zsync.m_syncRotation, Is.True);
      Assert.That(zsync.m_syncPosition, Is.True);

      var itemDropNView = typeof(ItemDrop)
        .GetField("m_nview", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?.GetValue(drop);
      Assert.That(drop, Is.Not.Null);
      Assert.That(itemDropNView, Is.SameAs(nv));
      Assert.That(shared.m_name, Is.EqualTo(PrefabNames.VehicleHammer));
      Assert.That(shared.m_maxQuality, Is.EqualTo(5));
      Assert.That(shared.m_useDurability, Is.True);
      Assert.That(shared.m_useDurabilityDrain, Is.EqualTo(1f));
      Assert.That(shared.m_durabilityDrain, Is.EqualTo(0f));
      Assert.That(shared.m_durabilityPerLevel, Is.EqualTo(200f));
      Assert.That(shared.m_maxDurability, Is.EqualTo(100f));
      Assert.That(shared.m_icons, Is.EqualTo(new[] { hammerIcon }));
      Assert.That(shared.m_buildPieces, Is.SameAs(pieceTable));
      Assert.That(shared.m_toolTier, Is.EqualTo(0));
      Assert.That(shared.m_animationState, Is.EqualTo(ItemDrop.ItemData.AnimationState.OneHanded));
      Assert.That(shared.m_equipDuration, Is.EqualTo(0f));
      Assert.That(shared.m_skillType, Is.EqualTo(Skills.SkillType.Swords));
      Assert.That(shared.m_itemType, Is.EqualTo(ItemDrop.ItemData.ItemType.Tool));

      Assert.That(shared.m_attack, Is.Not.Null);
      Assert.That(shared.m_attack.m_attackAnimation, Is.EqualTo("swing_hammer"));
      Assert.That(shared.m_attack.m_attackType, Is.EqualTo(Attack.AttackType.Horizontal));
      Assert.That(shared.m_attack.m_attackStamina, Is.EqualTo(5f));
      Assert.That(shared.m_attack.m_hitTerrain, Is.True);

      Assert.That(cfg.Name, Is.EqualTo("$valheim_vehicles_hammer_name"));
      Assert.That(cfg.Description, Is.EqualTo("$valheim_vehicles_hammer_description"));
      Assert.That(cfg.Icon, Is.SameAs(hammerIcon));
      Assert.That(cfg.RepairStation, Is.EqualTo("piece_workbench"));
      Assert.That(cfg.PieceTable, Is.EqualTo(_fakePieceTableName));
      Assert.That(cfg.Requirements, Has.Length.EqualTo(1));
      Assert.That(cfg.Requirements[0].Item, Is.EqualTo("Wood"));
      Assert.That(cfg.Requirements[0].Amount, Is.EqualTo(3));
    });
  }

  [Test]
  public void VehicleHammerItemRegistry_HandlesAddItemFailureWithoutThrowing()
  {
    LoadValheimVehicleAssets.VehicleHammer = new GameObject("VehicleHammerFail");
    _addItemResult = false;
    Assert.DoesNotThrow(() => new VehicleHammerItemRegistry().OnRegister());
    Assert.That(AddedItems, Has.Count.EqualTo(1));
  }

  // ==================== VehicleHammerTableRegistry ====================

  [Test]
  public void VehicleHammerTableRegistry_RefreshCategoriesAndLabels_ReturnsWhenTableMissing()
  {
    Assert.DoesNotThrow(VehicleHammerTableRegistry.RefreshCategoriesAndLabels);
  }

  [Test]
  public void VehicleHammerTableRegistry_OnRegister_ClearsTableWhenAddPieceTableFails()
  {
    PrefabConfig.VehicleHammerOrder.Bind(_configFile, PrefabConfig.PrefabConfigKey);
    _addPieceTableResult = false;

    new VehicleHammerTableRegistry().OnRegister();

    Assert.That(AddedPieceTables, Has.Count.EqualTo(1));
    Assert.That(VehicleHammerTableRegistry.VehicleHammerTable, Is.Null);
    Assert.That(LocalizationOnLanguageChangeField?.GetValue(null), Is.Null);
    Assert.That(OnOrderChangedField?.GetValue(null), Is.Null);
  }

  [Test]
  public void VehicleHammerTableRegistry_OnRegister_InitializesCategoriesAndSyncsOnOrderAndLanguageChange()
  {
    PrefabConfig.VehicleHammerOrder.Bind(_configFile, PrefabConfig.PrefabConfigKey);
    SeedDefaultCategoryMappings();
    // Simulate one unmapped canonical category and one duplicate enum mapping
    FakePieceCategories.Remove(VehicleHammerTableCategories.Deprecated);
    FakePieceCategories[VehicleHammerTableCategories.RailSystem] = FakePieceCategories[VehicleHammerTableCategories.Tools];

    // Ensure CustomPieceTable.PieceTable is populated even if PieceTableConfig.Apply is skipped
    var tableGo = new GameObject(VehicleHammerTableRegistry.VehicleHammerTableName);
    var pt = tableGo.AddComponent<PieceTable>();
    pt.m_categories = new List<Piece.PieceCategory>();
    pt.m_categoryLabels = new List<string>();
    PatchPrefix(
      AccessTools.Constructor(typeof(CustomPieceTable), new[] { typeof(string), typeof(PieceTableConfig) }),
      nameof(CustomPieceTable_InjectFakeTable));
    _pendingInjectedPieceTable = pt;

    new VehicleHammerTableRegistry().OnRegister();

    Assert.That(VehicleHammerTableRegistry.VehicleHammerTable, Is.Not.Null);
    Assert.That(pt.m_categories, Has.Count.EqualTo(7));
    Assert.That(pt.m_categoryLabels[0], Is.EqualTo(VehicleHammerTableCategories.Tools));
    Assert.That(pt.m_categories[0], Is.EqualTo(FakePieceCategories[VehicleHammerTableCategories.Tools]));
    Assert.That(pt.m_categoryLabels[1], Is.EqualTo(VehicleHammerTableCategories.Hull));

    // Reorder via config change -> triggers OnOrderChanged -> RefreshCategoriesAndLabels
    PrefabConfig.VehicleHammerOrder.VehicleHammerCategoryOrderCsv.Value =
      $"{VehicleHammerTableCategories.Structure},{VehicleHammerTableCategories.Tools}";

    Assert.That(pt.m_categories[0], Is.EqualTo(FakePieceCategories[VehicleHammerTableCategories.Structure]));
    Assert.That(pt.m_categoryLabels[0], Is.EqualTo(VehicleHammerTableCategories.Structure));
    Assert.That(pt.m_categories[1], Is.EqualTo(FakePieceCategories[VehicleHammerTableCategories.Tools]));
    Assert.That(pt.m_categoryLabels[1], Is.EqualTo(VehicleHammerTableCategories.Tools));

    // Simulate Jotunn pruning empty categories + another mod appending two extra categories (one with label, one without)
    var extraWithLabel = (Piece.PieceCategory)901;
    var extraWithoutLabel = (Piece.PieceCategory)902;
    pt.m_categories = new List<Piece.PieceCategory>
    {
      FakePieceCategories[VehicleHammerTableCategories.Hull],
      extraWithLabel,
      extraWithoutLabel
    };
    pt.m_categoryLabels = new List<string>
    {
      "OldHullLabel",
      "OtherModTab"
    };

    // Trigger Localization.OnLanguageChange
    var onLangChange = LocalizationOnLanguageChangeField?.GetValue(null) as Action;
    Assert.That(onLangChange, Is.Not.Null);
    onLangChange!.Invoke();

    // Must NOT resurrect pruned canonical categories, and must preserve both extra categories + labels
    Assert.That(pt.m_categories, Is.EqualTo(new[]
    {
      FakePieceCategories[VehicleHammerTableCategories.Hull],
      extraWithLabel,
      extraWithoutLabel
    }));
    Assert.That(pt.m_categoryLabels, Is.EqualTo(new[]
    {
      VehicleHammerTableCategories.Hull,
      "OtherModTab",
      extraWithoutLabel.ToString()
    }));
  }

  private static PieceTable? _pendingInjectedPieceTable;

  private static bool CustomPieceTable_InjectFakeTable(CustomPieceTable __instance, string __0, PieceTableConfig __1)
  {
    typeof(CustomPieceTable)
      .GetField("<PieceTable>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(__instance, _pendingInjectedPieceTable);
    return false;
  }

  [Test]
  public void DockClampPrefabs_RegistersPlaceholderAndBundleAsset_AndHandlesRecipeEnableToggle()
  {
    var prevBundle = LoadValheimVehicleAssets._bundle;
    var prevWoodWnt = LoadValheimAssets.woodFloorPieceWearNTear;
    var prevStoneWnt = LoadValheimAssets.stoneFloorPieceWearNTear;
    var listenerField = typeof(DockClampPrefabs).GetField("_recipeListenerRegistered", BindingFlags.Static | BindingFlags.NonPublic);
    var prevListenerFlag = (bool)(listenerField?.GetValue(null) ?? false);
    PatchPrefix(
      AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive), new[] { typeof(PrimitiveType) }),
      nameof(GameObject_CreatePrimitive_Prefix));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));

    try
    {
      var wntHost = new GameObject("WntHost");
      var fakeWnt = (WearNTear)RuntimeHelpers.GetUninitializedObject(typeof(WearNTear));
      fakeWnt.m_destroyedEffect = new EffectList { m_effectPrefabs = new[] { new EffectList.EffectData() } };
      fakeWnt.m_hitEffect = new EffectList { m_effectPrefabs = new[] { new EffectList.EffectData() } };
      _unity.Registry.RegisterComponent(wntHost, fakeWnt);
      LoadValheimAssets.woodFloorPieceWearNTear = fakeWnt;
      LoadValheimAssets.stoneFloorPieceWearNTear = fakeWnt;

      // 1. Placeholder fallback path when bundle is null
      LoadValheimVehicleAssets._bundle = null;
      listenerField?.SetValue(null, false);
      AddedPieces.Clear();
      new DockClampPrefabs().OnRegister();

      var registered = AddedPieces.FirstOrDefault(p => p.PiecePrefab.name == PrefabNames.DockAttachpoint);
      Assert.That(registered, Is.Not.Null);
      Assert.That(registered!.PiecePrefab.GetComponent<global::ValheimVehicles.Components.VehicleDockClampComponent>(), Is.Not.Null);
      Assert.That(registered.PiecePrefab.transform.Find("wrap_point_front"), Is.Not.Null);
      Assert.That(registered.PiecePrefab.transform.Find("wrap_point_back"), Is.Not.Null);
      Assert.That(registered.PiecePrefab.transform.Find("wrap_point_left"), Is.Not.Null);
      Assert.That(registered.PiecePrefab.transform.Find("wrap_point_right"), Is.Not.Null);
      Assert.That(registered.PiecePrefab.GetComponent<LineRenderer>(), Is.Not.Null);

      // OnRecipeEnabledChanged updates piece.m_enabled for matching prefab and ignores non-matching
      FakePieces[PrefabNames.DockAttachpoint] = registered;
      var onChangedMethod = typeof(DockClampPrefabs).GetMethod("OnRecipeEnabledChanged", BindingFlags.Static | BindingFlags.NonPublic)!;
      onChangedMethod.Invoke(null, new object[] { "SomeOtherPrefab", false });
      onChangedMethod.Invoke(null, new object[] { PrefabNames.DockAttachpoint, true });
      Assert.That(registered.Piece.m_enabled, Is.EqualTo(DockClampPrefabs.IsDockClampEnabled()));

      // 2. Bundle asset path when dock_tie_off.prefab is provided by AssetBundle + sprite fallbacks
      //    and raftMast supplies a child LineRenderer material to clone.
      var prevRaftMast = LoadValheimAssets.raftMast;
      var mastGo = new GameObject("raft_mast_stub");
      var mastRopeGo = new GameObject("mast_rope");
      mastRopeGo.transform.SetParent(mastGo.transform, false);
      var mastLine = mastRopeGo.AddComponent<LineRenderer>();
      var mastMaterial = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
      mastLine.material = mastMaterial;
      LoadValheimAssets.raftMast = mastGo;

      var assetPrefab = new GameObject("dock_tie_off_asset");
      var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
      LoadValheimVehicleAssets._bundle = fakeBundle;
      FakeBundleAssets["dock_tie_off.prefab"] = assetPrefab;

      var prevSprites = LoadValheimVehicleAssets.VehicleSprites;
      var fakeSprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
      LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
      try
      {
        FakeSprites["dock_tie_off"] = fakeSprite;
        AddedPieces.Clear();
        new DockClampPrefabs().OnRegister();
        var bundleRegistered = AddedPieces.FirstOrDefault(p => p.PiecePrefab.name == PrefabNames.DockAttachpoint);
        Assert.That(bundleRegistered, Is.Not.Null);
        var clonedRope = bundleRegistered!.PiecePrefab.GetComponent<LineRenderer>();
        Assert.That(clonedRope, Is.Not.Null);
        Assert.That(clonedRope.material, Is.Not.Null);
        Assert.That(clonedRope.material, Is.Not.SameAs(mastMaterial));

        FakeSprites.Remove("dock_tie_off");
        FakeSprites[SpriteNames.Dock] = fakeSprite;
        AddedPieces.Clear();
        new DockClampPrefabs().OnRegister();
        Assert.That(AddedPieces.Any(p => p.PiecePrefab.name == PrefabNames.DockAttachpoint), Is.True);

        FakeSprites.Remove(SpriteNames.Dock);
        FakeSprites["rope_anchor"] = fakeSprite;
        AddedPieces.Clear();
        new DockClampPrefabs().OnRegister();
        Assert.That(AddedPieces.Any(p => p.PiecePrefab.name == PrefabNames.DockAttachpoint), Is.True);
      }
      finally
      {
        FakeSprites.Remove("dock_tie_off");
        FakeSprites.Remove(SpriteNames.Dock);
        FakeSprites.Remove("rope_anchor");
        LoadValheimVehicleAssets.VehicleSprites = prevSprites;
        LoadValheimAssets.raftMast = prevRaftMast;
      }
    }
    finally
    {
      FakeBundleAssets.Remove("dock_tie_off.prefab");
      LoadValheimVehicleAssets._bundle = prevBundle;
      LoadValheimAssets.woodFloorPieceWearNTear = prevWoodWnt;
      LoadValheimAssets.stoneFloorPieceWearNTear = prevStoneWnt;
      listenerField?.SetValue(null, prevListenerFlag);
    }
  }

  private static bool GameObject_CreatePrimitive_Prefix(PrimitiveType type, ref GameObject __result)
  {
    __result = new GameObject($"Primitive_{type}");
    return false;
  }
}
