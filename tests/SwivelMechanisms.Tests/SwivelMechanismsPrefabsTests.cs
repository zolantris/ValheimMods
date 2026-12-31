using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using SwivelMechanisms.Prefabs;
using UnityEngine;
using UnityEngine.U2D;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using Zolantris.ModUtils;

namespace SwivelMechanisms.Tests;

[TestFixture]
[NonParallelizable]
public class SwivelMechanismsPrefabsTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private static readonly Harmony StaticInitHarmony = new("test.swivelmechanisms.prefabs.staticinits");
  private static bool _staticInitsPatched;

  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static readonly Dictionary<AssetBundle, Dictionary<string, GameObject>> BundleAssets = new();
  private static readonly List<(AssetBundle Bundle, string AssetName)> LoadAssetCalls = new();
  private static readonly List<(string PrefabName, GameObject Source)> CreateClonedPrefabCalls = new();
  private static readonly List<CustomPiece> AddedPieces = new();
  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private static readonly Dictionary<CustomPiece, PieceConfig> PieceConfigs = new(RefEq<CustomPiece>.Instance);
  private static readonly Dictionary<string, CustomPiece?> PiecesByName = new(StringComparer.Ordinal);
  private static Sprite? _fakeSprite;

  private GameObject? _prevMechanismSwivel;
  private SpriteAtlas? _prevSprites;
  private Action<LogLevel, string>? _prevLogSink;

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

  private static bool GetPiecePrefix(string __0, ref CustomPiece? __result)
  {
    PiecesByName.TryGetValue(__0, out __result);
    return false;
  }

  private static bool AssetBundleLoadAssetPrefix(AssetBundle __instance, string __0, Type __1, ref UnityEngine.Object? __result)
  {
    LoadAssetCalls.Add((__instance, __0));
    if (BundleAssets.TryGetValue(__instance, out var assets) && assets.TryGetValue(__0, out var go))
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
    var clone = new GameObject(__0);
    __result = clone;
    return false;
  }

  private static bool AddNetViewWithPersistencePrefix(GameObject __0, ref ZNetView __result)
  {
    __result = __0.AddComponent<ZNetView>();
    __result.m_persistent = true;
    return false;
  }

  private static bool AddPieceForPrefabPrefix(string __0, GameObject __1, ref Piece __result)
  {
    __result = __1.AddComponent<Piece>();
    __result.m_name = __0;
    return false;
  }

  private static bool RegistryAddPiecePrefix(CustomPiece __0, bool __1)
  {
    if (__0 != null) AddedPieces.Add(__0);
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
    __result = __0 == SpriteNames.MechanismSwivel ? _fakeSprite : null;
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
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(SwivelMechanismsPrefabsTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(SwivelMechanismsPrefabsTests), prefixName),
      transpiler: new HarmonyMethod(typeof(SwivelMechanismsPrefabsTests), nameof(StripBody)));
  }

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;
    var skip = new HarmonyMethod(typeof(SwivelMechanismsPrefabsTests), nameof(Skip));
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
    _harmony = new Harmony($"test.swivelmechanisms.prefabs.{Guid.NewGuid():N}");

    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _prevMechanismSwivel = LoadValheimVehicleAssets.Mechanism_Swivel;
    _prevSprites = LoadValheimVehicleAssets.VehicleSprites;

    ResetState();
    AssetBundleRegistry.Reset();
    SwivelMechanismsPrefabs.ResetListenerForTests();
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.SwivelPrefabName);

    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));
    _fakeSprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
    LoadValheimVehicleAssets.VehicleSprites = (SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(SpriteAtlas));
    LoadValheimVehicleAssets.Mechanism_Swivel = null!;

    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManagerPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManagerPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPiece), new[] { typeof(string) }),
      nameof(GetPiecePrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(CreateClonedPrefabPrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)),
      nameof(AddNetViewWithPersistencePrefix));
    PatchPrefix(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), new[] { typeof(string), typeof(GameObject) }),
      nameof(AddPieceForPrefabPrefix));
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
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(SwivelComponentBridge), "Awake"), nameof(Skip));
    PatchPrefix(AccessTools.Method(typeof(SwivelComponent), "Awake"), nameof(Skip));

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
    ResetState();
    AssetBundleRegistry.Reset();
    SwivelMechanismsPrefabs.ResetListenerForTests();
    PrefabRegistryHelpers.PieceDataDictionary.Remove(PrefabNames.SwivelPrefabName);

    LoadValheimVehicleAssets.Mechanism_Swivel = _prevMechanismSwivel!;
    LoadValheimVehicleAssets.VehicleSprites = _prevSprites!;
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _harness.Dispose();
  }

  private static void ResetState()
  {
    _fakePrefabManager = null;
    _fakePieceManager = null;
    _fakeSprite = null;
    BundleAssets.Clear();
    LoadAssetCalls.Clear();
    CreateClonedPrefabCalls.Clear();
    AddedPieces.Clear();
    PieceConfigs.Clear();
    PiecesByName.Clear();
  }

  [Test]
  public void RegisterPrefabs_UsesSwivelsBundle_AndIsIdempotentForPieceDataAndListener()
  {
    var swivelsBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    var sourceAsset = new GameObject("mechanism_swivel");
    BundleAssets[swivelsBundle] = new Dictionary<string, GameObject>
    {
      ["mechanism_swivel.prefab"] = sourceAsset
    };
    AssetBundleRegistry.RegisterBundle("valheim-vehicles-swivels", swivelsBundle);

    SwivelMechanismsPrefabs.Instance.RegisterPrefabs();

    Assert.Multiple(() =>
    {
      Assert.That(LoadAssetCalls, Has.Count.EqualTo(1));
      Assert.That(LoadAssetCalls[0].Bundle, Is.SameAs(swivelsBundle));
      Assert.That(LoadAssetCalls[0].AssetName, Is.EqualTo("mechanism_swivel.prefab"));
      Assert.That(CreateClonedPrefabCalls, Has.Count.EqualTo(1));
      Assert.That(CreateClonedPrefabCalls[0].PrefabName, Is.EqualTo(PrefabNames.SwivelPrefabName));
      Assert.That(CreateClonedPrefabCalls[0].Source, Is.SameAs(sourceAsset));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
      Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.SwivelPrefabName), Is.True);
    });

    var customPiece = AddedPieces[0];
    Assert.Multiple(() =>
    {
      Assert.That(customPiece.PiecePrefab.GetComponent<ZNetView>() != null, Is.True);
      Assert.That(customPiece.PiecePrefab.GetComponent<SwivelComponentBridge>() != null, Is.True);
      Assert.That(customPiece.PiecePrefab.GetComponent<Piece>() != null, Is.True);
      Assert.That(PieceConfigs.TryGetValue(customPiece, out var config), Is.True);
      Assert.That(config!.PieceTable, Is.EqualTo("_ValheimVehiclesPieceTable"));
      Assert.That(config.Category, Is.EqualTo(VehicleHammerTableCategories.Power));
      Assert.That(config.Enabled, Is.EqualTo(PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.SwivelPrefabName)));
    });

    // Second call skips duplicate PieceDataDictionary insert and listener re-subscription
    SwivelMechanismsPrefabs.Instance.RegisterPrefabs();
    Assert.That(AddedPieces, Has.Count.EqualTo(2));
    Assert.That(PrefabRegistryHelpers.PieceDataDictionary.ContainsKey(PrefabNames.SwivelPrefabName), Is.True);
  }

  [Test]
  public void RegisterPrefabs_FallsBackToLegacyAsset_AndSkipsWhenSourceMissing()
  {
    // Missing asset anywhere logs error and skips AddPiece
    SwivelMechanismsPrefabs.Instance.RegisterPrefabs();
    Assert.Multiple(() =>
    {
      Assert.That(CreateClonedPrefabCalls, Is.Empty);
      Assert.That(AddedPieces, Is.Empty);
    });

    // Fallback to LoadValheimVehicleAssets.Mechanism_Swivel when bundle unregistered
    var legacyAsset = new GameObject("legacy_swivel");
    LoadValheimVehicleAssets.Mechanism_Swivel = legacyAsset;
    SwivelMechanismsPrefabs.Instance.RegisterPrefabs();

    Assert.Multiple(() =>
    {
      Assert.That(CreateClonedPrefabCalls, Has.Count.EqualTo(1));
      Assert.That(CreateClonedPrefabCalls[0].Source, Is.SameAs(legacyAsset));
      Assert.That(AddedPieces, Has.Count.EqualTo(1));
    });
  }

  [Test]
  public void OnRecipeEnabledChanged_UpdatesPieceEnabled_AndHandlesNullOrWrongPrefab()
  {
    var go = new GameObject(PrefabNames.SwivelPrefabName);
    var pieceComp = go.AddComponent<Piece>();
    pieceComp.m_enabled = false;
    var customPiece = new CustomPiece(go, false, new PieceConfig());
    Assert.That(customPiece.Piece, Is.SameAs(pieceComp));
    PiecesByName[PrefabNames.SwivelPrefabName] = customPiece;

    // Wrong prefab name -> early return
    Assert.DoesNotThrow(() => SwivelMechanismsPrefabs.OnRecipeEnabledChanged("SomeOtherPrefab", true));
    Assert.That(pieceComp.m_enabled, Is.False);

    // Null PieceManager -> early return
    var prevPm = _fakePieceManager;
    _fakePieceManager = null;
    Assert.DoesNotThrow(() => SwivelMechanismsPrefabs.OnRecipeEnabledChanged(PrefabNames.SwivelPrefabName, true));
    Assert.That(pieceComp.m_enabled, Is.False);

    // Null piece from GetPiece -> no throw
    _fakePieceManager = prevPm;
    PiecesByName[PrefabNames.SwivelPrefabName] = null;
    Assert.DoesNotThrow(() => SwivelMechanismsPrefabs.OnRecipeEnabledChanged(PrefabNames.SwivelPrefabName, true));

    // Valid piece -> updates m_enabled to PrefabRecipeConfig.IsRecipeEnabled(...)
    PiecesByName[PrefabNames.SwivelPrefabName] = customPiece;
    SwivelMechanismsPrefabs.OnRecipeEnabledChanged(PrefabNames.SwivelPrefabName, true);
    Assert.That(pieceComp.m_enabled, Is.EqualTo(PrefabRecipeConfig.IsRecipeEnabled(PrefabNames.SwivelPrefabName)));

    // ResetListenerForTests is safe to call repeatedly
    SwivelMechanismsPrefabs.ResetListenerForTests();
    SwivelMechanismsPrefabs.ResetListenerForTests();
  }
}
