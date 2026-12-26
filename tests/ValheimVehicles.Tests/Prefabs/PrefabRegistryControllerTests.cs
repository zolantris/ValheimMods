using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnity;
using Registry;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI.State;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Prefabs;

[TestFixture]
[NonParallelizable]
public class PrefabRegistryControllerTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempDir = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static bool _pieceManagerAddPieceResult;
  private static readonly List<GameObject> AddedPrefabs = new();
  private static readonly Dictionary<string, CustomPiece> FakePieces = new(StringComparer.Ordinal);
  private static readonly List<PieceTable> FakePieceTables = new();
  private static readonly Dictionary<string, PieceTable> FakePieceTableMap = new(StringComparer.Ordinal);
  private static readonly Dictionary<string, string> FakePieceTableNameMap = new(StringComparer.Ordinal);
  private static PieceTable? _fakeHammerPieceTable;
  private static GameObject[] _fakeFoundGameObjects = Array.Empty<GameObject>();
  private static PieceTable[] _fakeFoundPieceTables = Array.Empty<PieceTable>();
  private static readonly List<WearNTear> DestroyedWearNTears = new();
  private static string _fakePluginPath = "";
  private static bool _fakeIsAdmin;
  private static bool _fakeLoadFromStreamThrows;
  private static AssetBundle? _fakeLoadedBundle;
  private static int _pipelineCallCount;
  private static bool _pipelineShouldThrow;

  private ConfigEntry<bool>? _prevAdminsCanOnlyBuildRaft;
  private CustomPieceTable? _prevVehicleHammerTable;
  private Action<string>? _prevVector3LoggerApi;
  private Material? _prevConvexHullDebugMat;
  private PrefabManager? _prevPrefabManagerInstance;
  private PieceManager? _prevPieceManagerInstance;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _tempDir = Path.Combine(Path.GetTempPath(), $"vv_prefab_reg_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _fakePluginPath = _tempDir;
    _tempConfigPath = Path.Combine(_tempDir, "test.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    _prevAdminsCanOnlyBuildRaft = PrefabConfig.AdminsCanOnlyBuildRaft;
    _prevVehicleHammerTable = VehicleHammerTableRegistry.VehicleHammerTable;
    _prevVector3LoggerApi = Vector3Logger.LoggerAPI;
    _prevConvexHullDebugMat = ConvexHullAPI.DebugMaterial;

    ResetControllerState();
    ResetFakeState();

    _harmony = new Harmony($"com.valheimvehicles.tests.prefabregistrycontroller.{Guid.NewGuid():N}");
    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));

    // Initialize internal PieceManager fields and static singleton backing fields in case
    // earlier fixtures JIT-inlined Instance/GetPieceTables/GetPieceTable before our Harmony patches.
    typeof(PieceManager).GetField("PieceTables", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(_fakePieceManager, new List<CustomPieceTable>());
    typeof(PieceManager).GetField("Pieces", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(_fakePieceManager, FakePieces);
    typeof(PieceManager).GetField("PieceTableMap", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(_fakePieceManager, FakePieceTableMap);
    typeof(PieceManager).GetField("PieceTableNameMap", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(_fakePieceManager, FakePieceTableNameMap);

    var prefabInstanceField = typeof(PrefabManager).GetField("_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var pieceInstanceField = typeof(PieceManager).GetField("_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    _prevPrefabManagerInstance = prefabInstanceField?.GetValue(null) as PrefabManager;
    _prevPieceManagerInstance = pieceInstanceField?.GetValue(null) as PieceManager;
    prefabInstanceField?.SetValue(null, _fakePrefabManager);
    pieceInstanceField?.SetValue(null, _fakePieceManager);

    PrefabRegistryController.prefabManager = _fakePrefabManager;
    PrefabRegistryController.pieceManager = _fakePieceManager;

    // Patch BepInEx.Paths.PluginPath so snapshot dir stays inside temp folder
    PatchPrefix(AccessTools.PropertyGetter(typeof(BepInEx.Paths), nameof(BepInEx.Paths.PluginPath)), nameof(Paths_GetPluginPath));

    // Patch Jotunn managers (both GameObject and CustomPrefab overloads of AddPrefab in case GameObject overload was inlined)
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(PrefabManager_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.AddPrefab), new[] { typeof(GameObject) }), nameof(PrefabManager_AddPrefab));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.AddPrefab), new[] { typeof(CustomPrefab) }), nameof(PrefabManager_AddCustomPrefab));

    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(PieceManager_GetInstance));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.AddPiece), new[] { typeof(CustomPiece) }), nameof(PieceManager_AddPiece));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPiece), new[] { typeof(string) }), nameof(PieceManager_GetPiece));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPieceTables)), nameof(PieceManager_GetPieceTables));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPieceTable), new[] { typeof(string) }), nameof(PieceManager_GetPieceTable));

    // Patch Jotunn CustomPiece construction glue
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(SkipMethod));
      }
    }
    var bepUtilsType = AccessTools.TypeByName("Jotunn.Utils.BepInExUtils");
    if (bepUtilsType != null)
    {
      foreach (var m in bepUtilsType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
      {
        if (m.Name == "GetPluginInfoFromAssembly" && !m.IsGenericMethod)
          PatchPrefix(m, nameof(BepInExUtils_GetPluginInfo));
      }
    }
    PatchAllOverloads(typeof(CustomPiece), "ApplyPieceConfig", nameof(SkipMethod));
    PatchAllOverloads(typeof(PieceConfig), "Apply", nameof(SkipMethod));
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(SkipMethod));
    PatchAllOverloads(typeof(PieceManager), "AddPieceCategory", nameof(SkipMethod));

    // Skip component Awakes
    PatchPrefix(AccessTools.Method(typeof(Piece), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));
    PatchAllOverloads(typeof(WearNTear), nameof(WearNTear.Destroy), nameof(WearNTear_Destroy));

    // Patch Resources.FindObjectsOfTypeAll(Type) (called by FindObjectsOfTypeAll<T>())
    PatchStrip(
      AccessTools.Method(typeof(Resources), nameof(Resources.FindObjectsOfTypeAll), new[] { typeof(Type) }),
      nameof(Resources_FindAllByType));

    // Patch AssetBundle.LoadFromStream(Stream)
    var assetBundleType = AccessTools.TypeByName("UnityEngine.AssetBundle");
    if (assetBundleType != null)
    {
      PatchStrip(AccessTools.Method(assetBundleType, "LoadFromStream", new[] { typeof(Stream) }), nameof(AssetBundle_LoadFromStream));
    }

    // Patch sail descriptions & SynchronizationManager admin provider for UpdatePrefabStatus tests
    PatchPrefix(AccessTools.Method(typeof(SynchronizationManagerAdminProvider), nameof(SynchronizationManagerAdminProvider.IsLocalPlayerAdmin)), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(SailPrefabs), nameof(SailPrefabs.GetTieredSailAreaText), new[] { typeof(int) }), nameof(SailPrefabs_GetTieredSailAreaText));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    ResetControllerState();
    ResetFakeState();

    PrefabConfig.AdminsCanOnlyBuildRaft = _prevAdminsCanOnlyBuildRaft!;
    SetVehicleHammerTable(_prevVehicleHammerTable);
    Vector3Logger.LoggerAPI = _prevVector3LoggerApi;
    ConvexHullAPI.DebugMaterial = _prevConvexHullDebugMat!;
    LocalAdminPermission.SetFakeAdmin(null);

    typeof(PrefabManager).GetField("_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(null, _prevPrefabManagerInstance);
    typeof(PieceManager).GetField("_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(null, _prevPieceManagerInstance);

    if (Directory.Exists(_tempDir))
    {
      try { Directory.Delete(_tempDir, true); } catch { /* ignore temp cleanup races */ }
    }
    _unity.Dispose();
  }

  private static void SetVehicleHammerTable(CustomPieceTable? table)
  {
    typeof(VehicleHammerTableRegistry)
      .GetProperty(nameof(VehicleHammerTableRegistry.VehicleHammerTable), BindingFlags.Public | BindingFlags.Static)!
      .SetValue(null, table);
  }

  private static int StableHash(string s)
  {
    var m = AccessTools.Method("StringExtensionMethods:GetStableHashCode", new[] { typeof(string) });
    return (int)m.Invoke(null, new object[] { s })!;
  }

  private static void ResetFakeState()
  {
    _pieceManagerAddPieceResult = true;
    AddedPrefabs.Clear();
    FakePieces.Clear();
    FakePieceTables.Clear();
    FakePieceTableMap.Clear();
    FakePieceTableNameMap.Clear();
    _fakeHammerPieceTable = null;
    _fakeFoundGameObjects = Array.Empty<GameObject>();
    _fakeFoundPieceTables = Array.Empty<PieceTable>();
    DestroyedWearNTears.Clear();
    _fakeIsAdmin = false;
    _fakeLoadFromStreamThrows = false;
    _fakeLoadedBundle = null;
    _pipelineCallCount = 0;
    _pipelineShouldThrow = false;
  }

  private static void ResetControllerState()
  {
    var t = typeof(PrefabRegistryController);
    const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    PrefabRegistryController.prefabManager = null!;
    PrefabRegistryController.pieceManager = null!;
    PrefabRegistryController.vehicleAssetBundle = null!;
    PrefabRegistryController.shaderAssetBundle = null;

    t.GetField("synchronizationManager", flags)?.SetValue(null, null);
    ((List<Piece>)t.GetField("raftPrefabPieces", flags)!.GetValue(null)!).Clear();
    t.GetField("prefabsEnabled", flags)?.SetValue(null, true);
    t.GetField("HasRunInitSuccessfully", flags)?.SetValue(null, false);
    t.GetField("_cachedValheimHammerPieceTable", flags)?.SetValue(null, null);
    t.GetField("_layerInitialized", flags)?.SetValue(null, false);
    t.GetField("_finalized", flags)?.SetValue(null, false);
    t.GetField("_config", flags)?.SetValue(null, null);
    t.GetField("_modGuid", flags)?.SetValue(null, "unknown.mod.guid");
    t.GetField("_modVersion", flags)?.SetValue(null, "0.0.0");
    t.GetField("_snapshotDir", flags)?.SetValue(null, null);
    t.GetField("_excludedPrefabNamesCsv", flags)?.SetValue(null, null);
    t.GetField("_excludedPrefabRegexCsv", flags)?.SetValue(null, null);
    ((HashSet<string>)t.GetField("_excludedNames", flags)!.GetValue(null)!).Clear();
    ((List<Regex>)t.GetField("_excludedRegex", flags)!.GetValue(null)!).Clear();

    var prefabEntries = t.GetField("_prefabEntries", flags)!.GetValue(null)!;
    prefabEntries.GetType().GetMethod("Clear")!.Invoke(prefabEntries, null);
    var pieceEntries = t.GetField("_pieceEntries", flags)!.GetValue(null)!;
    pieceEntries.GetType().GetMethod("Clear")!.Invoke(pieceEntries, null);

    ((ConcurrentDictionary<int, int>)t.GetField("_prefabAliasMap", flags)!.GetValue(null)!).Clear();
    var aliasInfoMap = t.GetField("_aliasInfoMap", flags)!.GetValue(null)!;
    aliasInfoMap.GetType().GetMethod("Clear")!.Invoke(aliasInfoMap, null);

    var streams = (List<Stream>)t.GetField("_retainedBundleStreams", flags)!.GetValue(null)!;
    foreach (var s in streams)
    {
      try { s.Dispose(); } catch { /* ignore */ }
    }
    streams.Clear();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    if (target.DeclaringType != target.ReflectedType && target.DeclaringType != null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PrefabRegistryControllerTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string methodName, string prefixName)
  {
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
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
      prefix: new HarmonyMethod(typeof(PrefabRegistryControllerTests), prefixName),
      transpiler: new HarmonyMethod(typeof(PrefabRegistryControllerTests), nameof(StripOriginalBody)));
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

  private static readonly BepInEx.PluginInfo FakePluginInfo = CreateFakePluginInfo();
  private static BepInEx.PluginInfo CreateFakePluginInfo()
  {
    var info = (BepInEx.PluginInfo)RuntimeHelpers.GetUninitializedObject(typeof(BepInEx.PluginInfo));
    var metaField = typeof(BepInEx.PluginInfo).GetField("<Metadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
    metaField?.SetValue(info, new BepInEx.BepInPlugin("valheimvehicles.tests", "ValheimVehiclesTests", "1.0.0"));
    return info;
  }

  private static bool BepInExUtils_GetPluginInfo(ref BepInEx.PluginInfo __result)
  {
    __result = FakePluginInfo;
    return false;
  }

  private static bool Paths_GetPluginPath(ref string __result)
  {
    __result = _fakePluginPath;
    return false;
  }

  private static bool PrefabManager_GetInstance(ref PrefabManager __result)
  {
    __result = _fakePrefabManager!;
    return false;
  }

  private static bool PrefabManager_AddPrefab(GameObject __0)
  {
    AddedPrefabs.Add(__0);
    return false;
  }

  private static bool PrefabManager_AddCustomPrefab(CustomPrefab __0)
  {
    if (__0?.Prefab != null)
    {
      AddedPrefabs.Add(__0.Prefab);
    }
    return false;
  }

  private static bool PieceManager_GetInstance(ref PieceManager __result)
  {
    __result = _fakePieceManager!;
    return false;
  }

  private static bool PieceManager_AddPiece(CustomPiece __0, ref bool __result)
  {
    __result = _pieceManagerAddPieceResult;
    if (_pieceManagerAddPieceResult && __0?.Piece != null && !string.IsNullOrEmpty(__0.Piece.name))
    {
      FakePieces[__0.Piece.name] = __0;
    }
    return false;
  }

  private static bool PieceManager_GetPiece(string __0, ref CustomPiece? __result)
  {
    FakePieces.TryGetValue(__0, out __result);
    return false;
  }

  private static bool PieceManager_GetPieceTables(ref List<PieceTable> __result)
  {
    __result = FakePieceTables;
    return false;
  }

  private static bool PieceManager_GetPieceTable(string __0, ref PieceTable? __result)
  {
    __result = _fakeHammerPieceTable;
    return false;
  }

  private static bool Resources_FindAllByType(Type __0, ref UnityEngine.Object[] __result)
  {
    if (__0 == typeof(GameObject))
    {
      __result = _fakeFoundGameObjects;
      return false;
    }
    if (__0 == typeof(PieceTable))
    {
      __result = _fakeFoundPieceTables;
      return false;
    }
    __result = Array.Empty<UnityEngine.Object>();
    return false;
  }

  private static bool WearNTear_Destroy(WearNTear __instance)
  {
    DestroyedWearNTears.Add(__instance);
    return false;
  }

  private static bool AssetBundle_LoadFromStream(Stream __0, ref AssetBundle? __result)
  {
    if (_fakeLoadFromStreamThrows) throw new InvalidOperationException("Simulated bundle load failure");
    __result = _fakeLoadedBundle;
    return false;
  }

  private static bool SailPrefabs_GetTieredSailAreaText(int __0, ref string __result)
  {
    __result = $"Tier {__0} Sail Area";
    return false;
  }

  private static bool PipelineStepStub()
  {
    if (_pipelineShouldThrow) throw new InvalidOperationException("Simulated pipeline error");
    _pipelineCallCount++;
    return false;
  }

  private static CustomPiece CreateCustomPiece(string? pieceName, string? prefabName = null, bool withPieceComponent = true)
  {
    var cp = (CustomPiece)RuntimeHelpers.GetUninitializedObject(typeof(CustomPiece));
    GameObject? go = null;
    Piece? piece = null;
    if (prefabName != null || withPieceComponent)
    {
      go = new GameObject(prefabName ?? pieceName ?? "");
      if (withPieceComponent)
      {
        piece = go.AddComponent<Piece>();
        piece.name = pieceName ?? "";
        piece.m_enabled = true;
      }
    }

    typeof(CustomPiece).GetField("<Piece>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(cp, piece);
    typeof(CustomPiece).GetField("<PiecePrefab>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(cp, go);
    return cp;
  }

  private static CustomPieceTable CreateCustomPieceTable(string tableName, List<GameObject>? pieces = null)
  {
    var cpt = (CustomPieceTable)RuntimeHelpers.GetUninitializedObject(typeof(CustomPieceTable));
    var go = new GameObject(tableName);
    var pt = go.AddComponent<PieceTable>();
    pt.name = tableName;
    pt.m_pieces = pieces ?? new List<GameObject>();
    typeof(CustomPieceTable).GetField("<PieceTable>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(cpt, pt);
    return cpt;
  }

  // ---- Initialization & Exclusion Tests ----

  [Test]
  public void Initialize_ValidatesArgumentsAndIsIdempotent()
  {
    Assert.Throws<ArgumentNullException>(() => PrefabRegistryController.Initialize(null!, "guid", "1.0.0"));
    Assert.Throws<ArgumentException>(() => PrefabRegistryController.Initialize(_configFile, "  ", "1.0.0"));
    Assert.Throws<ArgumentException>(() => PrefabRegistryController.Initialize(_configFile, "guid", ""));

    // Queries before Initialize throw InvalidOperationException
    Assert.Throws<InvalidOperationException>(() => PrefabRegistryController.RefreshExclusionsFromConfig());
    Assert.Throws<InvalidOperationException>(() => PrefabRegistryController.RegisterPrefab(null!, "TestPrefab"));
    Assert.Throws<InvalidOperationException>(() => PrefabRegistryController.IsEnabled("TestPrefab"));
    Assert.Throws<InvalidOperationException>(() => PrefabRegistryController.GetTrackedNames());

    PrefabRegistryController.Initialize(_configFile, " com.test.mod ", " 1.2.3 ");
    // Second call is a no-op
    PrefabRegistryController.Initialize(_configFile, "other.mod", "9.9.9");

    var modGuid = (string)typeof(PrefabRegistryController).GetField("_modGuid", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    var modVer = (string)typeof(PrefabRegistryController).GetField("_modVersion", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    Assert.That(modGuid, Is.EqualTo("com.test.mod"));
    Assert.That(modVer, Is.EqualTo("1.2.3"));
  }

  [Test]
  public void RefreshExclusionsFromConfig_ParsesExactNamesAndRegexesAndIgnoresInvalidRegex()
  {
    PrefabRegistryController.Initialize(_configFile, "com.test.mod", "1.0.0");

    var namesEntry = (ConfigEntry<string>)typeof(PrefabRegistryController).GetField("_excludedPrefabNamesCsv", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    var regexEntry = (ConfigEntry<string>)typeof(PrefabRegistryController).GetField("_excludedPrefabRegexCsv", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    namesEntry.Value = "ExactA, ExactB;\n\tExactC , ";
    regexEntry.Value = "^Core_.* ; [invalid(regex ; .*_Required$";

    PrefabRegistryController.RefreshExclusionsFromConfig();

    var excludedNames = (HashSet<string>)typeof(PrefabRegistryController).GetField("_excludedNames", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    var excludedRegex = (List<Regex>)typeof(PrefabRegistryController).GetField("_excludedRegex", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    Assert.That(excludedNames, Is.EquivalentTo(new[] { "ExactA", "ExactB", "ExactC" }));
    Assert.That(excludedRegex.Count, Is.EqualTo(2));

    var prefabExact = new GameObject("ExactA");
    var prefabRegex = new GameObject("Core_Hull");
    var prefabNormal = new GameObject("Optional_Sail");
    PrefabRegistryController.RegisterPrefab(prefabExact, "ExactA", defaultEnabled: false);
    PrefabRegistryController.RegisterPrefab(prefabRegex, "Core_Hull", defaultEnabled: false);
    PrefabRegistryController.RegisterPrefab(prefabNormal, "Optional_Sail", defaultEnabled: false);

    PrefabRegistryController.FinalizeRegistration();

    // Excluded items are always enabled and not configurable; non-excluded respects defaultEnabled=false
    Assert.That(PrefabRegistryController.IsEnabled("ExactA"), Is.True);
    Assert.That(PrefabRegistryController.IsEnabled("Core_Hull"), Is.True);
    Assert.That(PrefabRegistryController.IsEnabled("Optional_Sail"), Is.False);
    Assert.That(PrefabRegistryController.IsEnabled("NonExistent"), Is.False);
    Assert.That(PrefabRegistryController.IsEnabled("   "), Is.False);

    // Calling RefreshExclusionsFromConfig or Register after finalize throws
    Assert.Throws<InvalidOperationException>(() => PrefabRegistryController.RefreshExclusionsFromConfig());
    Assert.Throws<InvalidOperationException>(() => PrefabRegistryController.FinalizeRegistration());
  }

  // ---- Alias Tests ----

  [Test]
  public void PrefabAliases_RegisterResolveSummarizeAndLookup()
  {
    PrefabRegistryController.AddPrefabAlias("", "NewA");
    PrefabRegistryController.AddPrefabAlias("OldA", "  ");
    Assert.That(PrefabRegistryController.GetAliasSummaries(), Is.Empty);

    PrefabRegistryController.AddPrefabAliases(new[]
    {
      ("Legacy_Mast", "ValheimVehicles_Mast"),
      ("Legacy_Anchor", "ValheimVehicles_Anchor")
    });

    var oldMastHash = StableHash("Legacy_Mast");
    var newMastHash = StableHash("ValheimVehicles_Mast");
    var unmappedHash = StableHash("Unmapped_Item");

    Assert.That(PrefabRegistryController.ResolveAliasedHash(oldMastHash), Is.EqualTo(newMastHash));
    Assert.That(PrefabRegistryController.ResolveAliasedHash(unmappedHash), Is.EqualTo(unmappedHash));

    Assert.That(PrefabRegistryController.TryGetAliasInfo(oldMastHash, out var oldName, out var newName), Is.True);
    Assert.That(oldName, Is.EqualTo("Legacy_Mast"));
    Assert.That(newName, Is.EqualTo("ValheimVehicles_Mast"));

    Assert.That(PrefabRegistryController.TryGetAliasInfo(unmappedHash, out var missingOld, out var missingNew), Is.False);
    Assert.That(missingOld, Is.Null);
    Assert.That(missingNew, Is.Null);

    var summaries = PrefabRegistryController.GetAliasSummaries().ToList();
    Assert.That(summaries.Count, Is.EqualTo(2));
    Assert.That(summaries[0], Does.StartWith("Legacy_Anchor"));
    Assert.That(summaries[1], Does.StartWith("Legacy_Mast"));
  }

  // ---- Delegate & Registration Tests ----

  [Test]
  public void AddPieceAndTryAddPiece_HandleSuccessFailureAndExceptions()
  {
    Assert.Throws<ArgumentNullException>(() => PrefabRegistryController.AddPiece(null!));
    Assert.Throws<ArgumentNullException>(() => PrefabRegistryController.AddPiece(null!, new PieceConfig()));
    Assert.Throws<ArgumentNullException>(() => PrefabRegistryController.AddPiece(new GameObject("p"), null!));
    Assert.That(PrefabRegistryController.TryAddPiece(null!), Is.False);

    var cp = CreateCustomPiece("VV_Hull_Floor");

    // PieceManager.AddPiece returns false -> AddPiece returns false
    _pieceManagerAddPieceResult = false;
    Assert.That(PrefabRegistryController.AddPiece(cp), Is.False);

    // Layer not initialized -> RegisterPiece throws inside AddPiece, caught -> returns false
    _pieceManagerAddPieceResult = true;
    Assert.That(PrefabRegistryController.AddPiece(cp), Is.False);

    // Initialize layer -> AddPiece succeeds and tracks piece
    PrefabRegistryController.Initialize(_configFile, "com.test.mod", "1.0.0");
    Assert.That(PrefabRegistryController.AddPiece(cp, defaultEnabled: true), Is.True);
    Assert.That(PrefabRegistryController.GetTrackedNames(), Does.Contain("VV_Hull_Floor"));

    // TryAddPiece succeeds
    var cp2 = CreateCustomPiece("VV_Hull_Wall");
    Assert.That(PrefabRegistryController.TryAddPiece(cp2, defaultEnabled: false), Is.True);
    Assert.That(PrefabRegistryController.GetTrackedNames(), Does.Contain("VV_Hull_Wall"));

    // Convenience overload AddPiece(GameObject, PieceConfig, ...)
    var prefabGo = new GameObject("VV_Convenience_Piece");
    var pComp = prefabGo.AddComponent<Piece>();
    pComp.name = "VV_Convenience_Piece";
    Assert.DoesNotThrow(() => PrefabRegistryController.AddPiece(prefabGo, new PieceConfig { Name = "VV_Convenience_Piece" }));
  }

  [Test]
  public void AddPrefabAndTryAddPrefab_HandleSuccessFailureAndExceptions()
  {
    Assert.Throws<ArgumentNullException>(() => PrefabRegistryController.AddPrefab(null!));
    Assert.That(PrefabRegistryController.TryAddPrefab(null!), Is.False);

    var go = new GameObject("VV_ShipPrefab");
    // Before Initialize: PrefabManager.AddPrefab called, RegisterPrefab throws and is caught
    Assert.DoesNotThrow(() => PrefabRegistryController.AddPrefab(go));
    Assert.That(AddedPrefabs, Does.Contain(go));

    // After Initialize: tracks prefab
    PrefabRegistryController.Initialize(_configFile, "com.test.mod", "1.0.0");
    Assert.That(PrefabRegistryController.TryAddPrefab(go, defaultEnabled: true), Is.True);
    Assert.That(PrefabRegistryController.GetTrackedNames(), Does.Contain("VV_ShipPrefab"));
  }

  [Test]
  public void RegisterPrefabAndRegisterPiece_ValidateInputsAndResolvePieceNames()
  {
    PrefabRegistryController.Initialize(_configFile, "com.test.mod", "1.0.0");

    Assert.Throws<ArgumentException>(() => PrefabRegistryController.RegisterPrefab(null!, "  "));
    Assert.Throws<ArgumentNullException>(() => PrefabRegistryController.RegisterPiece(null!));

    // CustomPiece with neither Piece.name nor PiecePrefab.name throws ArgumentException
    var nameless = CreateCustomPiece(null, null, withPieceComponent: false);
    Assert.Throws<ArgumentException>(() => PrefabRegistryController.RegisterPiece(nameless));

    // CustomPiece with null Piece falls back to PiecePrefab.name
    var prefabOnlyPiece = CreateCustomPiece(null, "  VV_FromPrefabName  ", withPieceComponent: false);
    PrefabRegistryController.RegisterPiece(prefabOnlyPiece, defaultEnabled: true);
    Assert.That(PrefabRegistryController.GetTrackedNames(), Does.Contain("VV_FromPrefabName"));

    // Also test ResolvePieceName(null) directly
    var resolveMethod = typeof(PrefabRegistryController).GetMethod("ResolvePieceName", BindingFlags.Static | BindingFlags.NonPublic)!;
    Assert.That(resolveMethod.Invoke(null, new object?[] { null }), Is.Null);
  }

  // ---- Finalize & Snapshot Tests ----

  [Test]
  public void FinalizeRegistration_AppliesEnableFlagsRegistersPrefabsAndWritesSortedSnapshot()
  {
    PrefabRegistryController.Initialize(_configFile, "com.test.mod", "2.0.0:beta", "Snapshots");
    PrefabRegistryController.pieceManager = _fakePieceManager!;

    var enabledPrefabGo = new GameObject("Z_Prefab_Enabled");
    var disabledPrefabGo = new GameObject("A_Prefab_Disabled");
    PrefabRegistryController.RegisterPrefab(enabledPrefabGo, "Z_Prefab_Enabled", defaultEnabled: true);
    PrefabRegistryController.RegisterPrefab(disabledPrefabGo, "A_Prefab_Disabled", defaultEnabled: false);

    // Piece with live WeakReference
    var livePiece = CreateCustomPiece("M_Piece_Live");
    PrefabRegistryController.RegisterPiece(livePiece, defaultEnabled: false);

    // Piece whose WeakReference is null, resolved via pieceManager.GetPiece fallback
    var fallbackPiece = CreateCustomPiece("B_Piece_Fallback");
    FakePieces["B_Piece_Fallback"] = fallbackPiece;
    var fallbackRefHolder = CreateCustomPiece(null, "B_Piece_Fallback", withPieceComponent: false);
    PrefabRegistryController.RegisterPiece(fallbackRefHolder, defaultEnabled: true);

    // Piece missing everywhere -> logs warning without throwing
    var missingPiece = CreateCustomPiece(null, "C_Piece_Missing", withPieceComponent: false);
    PrefabRegistryController.RegisterPiece(missingPiece, defaultEnabled: true);

    // Ensure snapshot dir is set and write snapshot even if ModEnvironment.IsDebug is false
    var snapshotDirField = typeof(PrefabRegistryController).GetField("_snapshotDir", BindingFlags.Static | BindingFlags.NonPublic)!;
    var snapshotDir = Path.Combine(_tempDir, "com.test.mod", "Snapshots");
    Directory.CreateDirectory(snapshotDir);
    snapshotDirField.SetValue(null, snapshotDir);

    PrefabRegistryController.FinalizeRegistration();

    Assert.That(PrefabRegistryController.IsEnabled("Z_Prefab_Enabled"), Is.True);
    Assert.That(PrefabRegistryController.IsEnabled("A_Prefab_Disabled"), Is.False);
    Assert.That(PrefabRegistryController.IsEnabled("M_Piece_Live"), Is.False);
    Assert.That(PrefabRegistryController.IsEnabled("B_Piece_Fallback"), Is.True);

    Assert.That(AddedPrefabs, Does.Contain(enabledPrefabGo));
    Assert.That(AddedPrefabs, Does.Not.Contain(disabledPrefabGo));
    Assert.That(livePiece.Piece.m_enabled, Is.False);
    Assert.That(fallbackPiece.Piece.m_enabled, Is.True);

    var allTracked = PrefabRegistryController.GetTrackedNames(onlyEnabled: false);
    Assert.That(allTracked, Is.EqualTo(new[] { "A_Prefab_Disabled", "B_Piece_Fallback", "C_Piece_Missing", "M_Piece_Live", "Z_Prefab_Enabled" }));

    var onlyEnabled = PrefabRegistryController.GetTrackedNames(onlyEnabled: true);
    Assert.That(onlyEnabled, Is.EqualTo(new[] { "B_Piece_Fallback", "C_Piece_Missing", "Z_Prefab_Enabled" }));

    // Verify WriteSnapshot directly if ModEnvironment.IsDebug was false, or verify the file created by FinalizeRegistration
    var expectedFile = Path.Combine(snapshotDir, "prefabs-2.0.0_beta.json");
    if (!File.Exists(expectedFile))
    {
      var writeSnapshot = typeof(PrefabRegistryController).GetMethod("WriteSnapshot", BindingFlags.Static | BindingFlags.NonPublic)!;
      var prefabDict = typeof(PrefabRegistryController).GetField("_prefabEntries", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
      var pieceDict = typeof(PrefabRegistryController).GetField("_pieceEntries", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
      var prefabEntryType = typeof(PrefabRegistryController).GetNestedType("PrefabEntry", BindingFlags.NonPublic)!;
      var pieceEntryType = typeof(PrefabRegistryController).GetNestedType("PieceEntry", BindingFlags.NonPublic)!;
      var toListMethod = typeof(Enumerable).GetMethod(nameof(Enumerable.ToList))!;
      var pList = toListMethod.MakeGenericMethod(prefabEntryType).Invoke(null, new[] { prefabDict.GetType().GetProperty("Values")!.GetValue(prefabDict) });
      var cList = toListMethod.MakeGenericMethod(pieceEntryType).Invoke(null, new[] { pieceDict.GetType().GetProperty("Values")!.GetValue(pieceDict) });
      writeSnapshot.Invoke(null, new[] { pList, cList });
    }

    Assert.That(File.Exists(expectedFile), Is.True);
    var json = JObject.Parse(File.ReadAllText(expectedFile));
    Assert.That((string?)json["ModGuid"], Is.EqualTo("com.test.mod"));
    Assert.That((string?)json["ModVersion"], Is.EqualTo("2.0.0:beta"));
    var items = (JArray)json["Items"]!;
    Assert.That(items.Count, Is.EqualTo(5));
    // Verify alpha-sorted by Name
    Assert.That((string?)items[0]["Name"], Is.EqualTo("A_Prefab_Disabled"));
    Assert.That((string?)items[4]["Name"], Is.EqualTo("Z_Prefab_Enabled"));
  }

  // ---- Existing Helpers Tests ----

  [Test]
  public void PieceTableAndCategoryHelpers_HandleCustomTableAndFallback()
  {
    SetVehicleHammerTable(null);

    Assert.That(PrefabRegistryController.GetPieceTableName(), Is.EqualTo("Hammer"));
    Assert.That(PrefabRegistryController.SetCategoryName("MyCategory"), Is.EqualTo(PrefabNames.DEPRECATED_ValheimRaftMenuName));

    var hammerGo = new GameObject("HammerTable");
    _fakeHammerPieceTable = hammerGo.AddComponent<PieceTable>();
    _fakeHammerPieceTable.name = "Hammer";
    FakePieceTables.Add(null!);
    FakePieceTables.Add(_fakeHammerPieceTable);
    FakePieceTableMap["NullTable"] = null!;
    FakePieceTableMap["Hammer"] = _fakeHammerPieceTable;

    var resolved = PrefabRegistryController.GetPieceTable();
    Assert.That(resolved, Is.SameAs(_fakeHammerPieceTable));
    // Second call hits cache
    Assert.That(PrefabRegistryController.GetPieceTable(), Is.SameAs(_fakeHammerPieceTable));

    // With custom hammer table registered
    var customTable = CreateCustomPieceTable("VehicleHammerTable");
    SetVehicleHammerTable(customTable);

    Assert.That(PrefabRegistryController.GetPieceTableName(), Is.EqualTo(VehicleHammerTableRegistry.VehicleHammerTableName));
    Assert.That(PrefabRegistryController.GetPieceTable(), Is.SameAs(customTable.PieceTable));
    Assert.That(PrefabRegistryController.SetCategoryName("CustomCat"), Is.EqualTo("CustomCat"));
  }

  [Test]
  public void DebugDestroyAllRaftObjects_DestroysShipAndHullClonesOnly()
  {
    var shipWithWnt = new GameObject($"{PrefabNames.WaterVehicleShip}(Clone)");
    var wnt = shipWithWnt.AddComponent<WearNTear>();

    var hullWithoutWnt = new GameObject($"{PrefabNames.ShipHullCenterWoodPrefabName}(Clone)");
    var unrelated = new GameObject("OrdinaryRock(Clone)");

    _fakeFoundGameObjects = new[] { shipWithWnt, hullWithoutWnt, unrelated };

    var found = Resources.FindObjectsOfTypeAll<GameObject>();
    Assert.That(found.Length, Is.EqualTo(3), $"FindObjectsOfTypeAll<GameObject> returned {found.Length} items");
    Assert.That(shipWithWnt.GetComponent<WearNTear>(), Is.SameAs(wnt));
    Assert.That((bool)wnt, Is.True);

    PrefabRegistryController.DebugDestroyAllRaftObjects();

    Assert.That(DestroyedWearNTears, Does.Contain(wnt));
    Assert.That(hullWithoutWnt == null, Is.True);
    Assert.That(unrelated != null, Is.True);
  }

  [Test]
  public void UpdatePrefabStatusAndSailDescriptions_EnforceAdminGateAndUpdatePieces()
  {
    PrefabConfig.AdminsCanOnlyBuildRaft = _configFile.Bind("PrefabConfig", "AdminsCanOnlyBuildRaft", false);
    PrefabRegistryController.pieceManager = _fakePieceManager!;

    var trackedPiece = CreateCustomPiece("VV_Tracked_Raft");
    var missingPieceGo = new GameObject("VV_Missing_Raft");
    var missingPiece = missingPieceGo.AddComponent<Piece>();
    missingPiece.name = "VV_Missing_Raft";

    var raftList = (List<Piece>)typeof(PrefabRegistryController).GetField("raftPrefabPieces", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    raftList.Add(trackedPiece.Piece);
    raftList.Add(missingPiece);
    FakePieces["VV_Tracked_Raft"] = trackedPiece;

    // Register tiered masts for UpdateRaftSailDescriptions
    var t1 = CreateCustomPiece(PrefabNames.Tier1RaftMastName);
    var t2 = CreateCustomPiece(PrefabNames.Tier2RaftMastName);
    var t3 = CreateCustomPiece(PrefabNames.Tier3RaftMastName);
    var t4 = CreateCustomPiece(PrefabNames.Tier4RaftMastName);
    FakePieces[PrefabNames.Tier1RaftMastName] = t1;
    FakePieces[PrefabNames.Tier2RaftMastName] = t2;
    FakePieces[PrefabNames.Tier3RaftMastName] = t3;
    FakePieces[PrefabNames.Tier4RaftMastName] = t4;

    // AdminsCanOnlyBuildRaft == false && prefabsEnabled == true -> early return (no change)
    LocalAdminPermission.SetFakeAdmin(false);
    PrefabRegistryController.UpdatePrefabStatus();
    Assert.That(trackedPiece.Piece.m_enabled, Is.True);

    // Enable admin-only gate as non-admin -> disables tracked piece
    var prevRaftService = global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current;
    global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(global::ValheimRAFT.Services.RaftVehicleService.Instance);
    try
    {
      PrefabConfig.AdminsCanOnlyBuildRaft.Value = true;
      PrefabRegistryController.UpdatePrefabStatus(this, null!);
      Assert.That(trackedPiece.Piece.m_enabled, Is.False);
      Assert.That(t1.Piece.m_description, Is.EqualTo("Tier 1 Sail Area"));
      Assert.That(t2.Piece.m_description, Is.EqualTo("Tier 2 Sail Area"));
      Assert.That(t3.Piece.m_description, Is.EqualTo("Tier 3 Sail Area"));
      Assert.That(t4.Piece.m_description, Is.EqualTo("Tier 4 Sail Area"));
    }
    finally
    {
      global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Register(prevRaftService);
    }

    // Promote to admin -> re-enables tracked piece
    LocalAdminPermission.SetFakeAdmin(true);
    PrefabRegistryController.UpdatePrefabStatus();
    Assert.That(trackedPiece.Piece.m_enabled, Is.True);
  }

#if DEBUG
  [Test]
  public void LogRegisteredPieces_HandlesMissingAndPresentVehicleHammerTable()
  {
    var pGo = new GameObject("PieceA");
    var ptGo = new GameObject("TableA");
    var pt = ptGo.AddComponent<PieceTable>();
    pt.name = "TableA";
    pt.m_pieces = new List<GameObject> { pGo, null! };
    _fakeFoundPieceTables = new[] { pt };

    SetVehicleHammerTable(null);
    Assert.DoesNotThrow(PrefabRegistryController.LogRegisteredPieces);

    SetVehicleHammerTable(CreateCustomPieceTable("VehicleHammer", new List<GameObject> { pGo }));
    Assert.DoesNotThrow(PrefabRegistryController.LogRegisteredPieces);
  }
#endif

  // ---- AssetBundle Loading Tests ----

  [Test]
  public void LoadAssetBundleFromResourcesAndOptional_HandleNullsStreamsSuccessAndErrors()
  {
    Assert.Throws<ArgumentNullException>(() => PrefabRegistryController.LoadAssetBundleFromResources("any", null!));
    Assert.That(PrefabRegistryController.LoadOptionalAssetBundleFromResources("any", null!), Is.Null);

    // Non-existent resource returns null
    var thisAsm = typeof(PrefabRegistryControllerTests).Assembly;
    Assert.That(PrefabRegistryController.LoadAssetBundleFromResources("does-not-exist-bundle", thisAsm), Is.Null);
    Assert.That(PrefabRegistryController.LoadOptionalAssetBundleFromResources("does-not-exist-bundle", thisAsm), Is.Null);

    // Test LoadAssetBundleFromStreamRetained directly for null stream, null bundle, valid bundle, and exception
    var retainedMethod = typeof(PrefabRegistryController).GetMethod("LoadAssetBundleFromStreamRetained", BindingFlags.Static | BindingFlags.NonPublic)!;
    Assert.That(retainedMethod.Invoke(null, new object?[] { null }), Is.Null);

    // Null bundle -> stream is disposed
    _fakeLoadedBundle = null;
    var s1 = new MemoryStream(new byte[] { 1, 2, 3 });
    Assert.That(retainedMethod.Invoke(null, new object[] { s1 }), Is.Null);
    Assert.Throws<ObjectDisposedException>(() => _ = s1.Length);

    // Exception -> stream is disposed and rethrown
    _fakeLoadFromStreamThrows = true;
    var s2 = new MemoryStream(new byte[] { 1, 2, 3 });
    var ex = Assert.Throws<TargetInvocationException>(() => retainedMethod.Invoke(null, new object[] { s2 }));
    Assert.That(ex!.InnerException, Is.TypeOf<InvalidOperationException>());
    Assert.Throws<ObjectDisposedException>(() => _ = s2.Length);
    _fakeLoadFromStreamThrows = false;

    // Valid bundle -> stream is retained
    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    _fakeLoadedBundle = fakeBundle;
    var s3 = new MemoryStream(new byte[] { 1, 2, 3 });
    var result = retainedMethod.Invoke(null, new object[] { s3 });
    Assert.That(result, Is.SameAs(fakeBundle));
    Assert.That(s3.CanRead, Is.True);

    // Cached vehicleAssetBundle short-circuit
    PrefabRegistryController.vehicleAssetBundle = fakeBundle;
    Assert.That(PrefabRegistryController.LoadAssetBundleFromResources("anything", thisAsm), Is.SameAs(fakeBundle));
  }

  [Test]
  public void InitValheimVehiclesAssetBundle_InitializesAssetsAndHandlesErrors()
  {
    var fakeBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    _fakeLoadedBundle = fakeBundle;

    PatchPrefix(AccessTools.Method(typeof(LoadValheimRaftAssets), nameof(LoadValheimRaftAssets.Init)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(LoadValheimVehicleAssets), nameof(LoadValheimVehicleAssets.Init)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(LoadValheimVehicleAssets), nameof(LoadValheimVehicleAssets.InitShaders)), nameof(PipelineStepStub));

    PrefabRegistryController.InitValheimVehiclesAssetBundle();
    Assert.That(_pipelineCallCount, Is.EqualTo(2));

    // Second call when vehicleAssetBundle != null short-circuits
    PrefabRegistryController.vehicleAssetBundle = fakeBundle;
    var callsBefore = _pipelineCallCount;
    PrefabRegistryController.InitValheimVehiclesAssetBundle();
    Assert.That(_pipelineCallCount, Is.EqualTo(callsBefore));

    // Exception inside InitValheimVehiclesAssetBundle is caught and logged
    PrefabRegistryController.vehicleAssetBundle = null!;
    _pipelineShouldThrow = true;
    Assert.DoesNotThrow(PrefabRegistryController.InitValheimVehiclesAssetBundle);
  }

  [Test]
  public void InitAfterVanillaItemsAndPrefabsAreAvailable_RunsFullPipelineOnceAndHandlesErrors()
  {
    // Stub every downstream registry and asset initializer so the pipeline orchestrator runs cleanly
    PatchPrefix(AccessTools.Method(typeof(LoadValheimAssets), nameof(LoadValheimAssets.Init)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(LoadValheimRaftAssets), nameof(LoadValheimRaftAssets.Init)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(LoadValheimVehicleAssets), nameof(LoadValheimVehicleAssets.Init)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(LoadValheimVehicleAssets), nameof(LoadValheimVehicleAssets.InitShaders)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(VehicleHammerTableRegistry), nameof(VehicleHammerTableRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.Init)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(VehicleHammerItemRegistry), nameof(VehicleHammerItemRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(VehiclePrefabs), nameof(VehiclePrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(VehicleStationPrefabs), nameof(VehicleStationPrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(RailPrefabs), nameof(RailPrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(DeletionChestPrefab), nameof(DeletionChestPrefab.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(ShipSteeringWheelPrefab), nameof(ShipSteeringWheelPrefab.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(HarnessMechanismPrefab), nameof(HarnessMechanismPrefab.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(MechanismPrefabs), nameof(MechanismPrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(CustomMeshPrefabs), nameof(CustomMeshPrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(SwivelPrefab), nameof(SwivelPrefab.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(ShipRudderPrefabs), nameof(ShipRudderPrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(CannonPrefabs), nameof(CannonPrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(ShipHullPrefabRegistry), nameof(ShipHullPrefabRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesPrefab), nameof(VehiclePiecesPrefab.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(RamPrefabRegistry), nameof(RamPrefabRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(CustomVehicleMastRegistry), nameof(CustomVehicleMastRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(ExperimentalPrefabRegistry), nameof(ExperimentalPrefabRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(SailPrefabs), nameof(SailPrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(RopeAnchorPrefabRegistry), nameof(RopeAnchorPrefabRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(RopeLadderPrefabRegistry), nameof(RopeLadderPrefabRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(AnchorPrefabs), nameof(AnchorPrefabs.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(PierPrefabRegistry), nameof(PierPrefabRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(RampPrefabRegistry), nameof(RampPrefabRegistry.Register)), nameof(PipelineStepStub));
    PatchPrefix(AccessTools.Method(typeof(DirtFloorPrefabRegistry), nameof(DirtFloorPrefabRegistry.Register)), nameof(PipelineStepStub));

    // Error path leaves HasRunInitSuccessfully false
    _pipelineShouldThrow = true;
    PrefabRegistryController.vehicleAssetBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    Assert.DoesNotThrow(PrefabRegistryController.InitAfterVanillaItemsAndPrefabsAreAvailable);
    var hasRunField = typeof(PrefabRegistryController).GetField("HasRunInitSuccessfully", BindingFlags.Static | BindingFlags.NonPublic)!;
    Assert.That((bool)hasRunField.GetValue(null)!, Is.False);

    // Success path with layer initialized & custom hammer table populated
    _pipelineShouldThrow = false;
    PrefabRegistryController.vehicleAssetBundle = null!;
    PrefabRegistryController.Initialize(_configFile, "com.test.mod", "1.0.0");
    var pieceGo = new GameObject("AutoTrackedPiece");
    SetVehicleHammerTable(CreateCustomPieceTable("VehicleHammer", new List<GameObject> { null!, pieceGo }));

    PrefabRegistryController.InitAfterVanillaItemsAndPrefabsAreAvailable();

    Assert.That((bool)hasRunField.GetValue(null)!, Is.True);
    Assert.That(PrefabRegistryController.prefabManager, Is.SameAs(_fakePrefabManager));
    Assert.That(PrefabRegistryController.pieceManager, Is.SameAs(_fakePieceManager));
    Assert.That(Vector3Logger.LoggerAPI, Is.Not.Null);
    Assert.That(_pipelineCallCount, Is.GreaterThanOrEqualTo(10));

    // Second call is a no-op because HasRunInitSuccessfully == true
    var callsAfterFirst = _pipelineCallCount;
    PrefabRegistryController.InitAfterVanillaItemsAndPrefabsAreAvailable();
    Assert.That(_pipelineCallCount, Is.EqualTo(callsAfterFirst));
  }
}
