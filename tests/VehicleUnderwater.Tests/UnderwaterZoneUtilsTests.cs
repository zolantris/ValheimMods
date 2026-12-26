using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.SharedScripts;
using VehicleUnderwater.Helpers;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace VehicleUnderwater.Tests;

[TestFixture]
[NonParallelizable]
public class UnderwaterZoneUtilsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;
  private IWaterZoneService _prevWaterZoneService = null!;
  private Player? _origLocalPlayer;

  private static readonly FieldInfo LocalPlayerField =
    AccessTools.Field(typeof(Player), "m_localPlayer")!;
  private static readonly FieldInfo SwimTimerField =
    AccessTools.Field(typeof(Character), "m_swimTimer")!;
  private static readonly FieldInfo WaterLevelField =
    AccessTools.Field(typeof(Character), "m_waterLevel")!;
  private static readonly FieldInfo TarLevelField =
    AccessTools.Field(typeof(Character), "m_tarLevel")!;
  private static readonly FieldInfo LiquidLevelField =
    AccessTools.Field(typeof(Character), "m_liquidLevel")!;
  private static readonly FieldInfo CashedInLiquidDepthField =
    AccessTools.Field(typeof(Character), "m_cashedInLiquidDepth")!;
  private static readonly FieldInfo SwimDepthField =
    AccessTools.Field(typeof(Character), "m_swimDepth")!;
  private static readonly FieldInfo SmoothCurrentDepthField =
    AccessTools.Field(typeof(UnderwaterZoneUtils), "_currentDepth")!;
  private static readonly FieldInfo SmoothVelocityField =
    AccessTools.Field(typeof(UnderwaterZoneUtils), "_smoothDepthVelocity")!;
  private static readonly FieldInfo TarEffectsField =
    AccessTools.Field(typeof(Character), "m_tarEffects")!;
  private static readonly FieldInfo SeManField =
    AccessTools.Field(typeof(Character), "m_seman")!;
  private static readonly FieldInfo RaycastHitColliderField =
    AccessTools.Field(typeof(RaycastHit), "m_Collider")!;

  private static float GetFloat(Character c, FieldInfo f) => (float)f.GetValue(c)!;
  private static void SetFloat(Character c, FieldInfo f, float v) => f.SetValue(c, v);

  private static readonly Dictionary<Collider, Bounds> FakeColliderBounds = new();
  private static readonly HashSet<Character> MonsterCharacters = new();
  private static readonly HashSet<Character> TamedCharacters = new();
  private static readonly HashSet<Character> TeleportingCharacters = new();
  private static readonly HashSet<Character> AttachedToShipCharacters = new();
  private static readonly Dictionary<Character, Ship?> StandingOnShipMap = new();
  private static readonly Dictionary<Character, ZDOID> CharacterZdoidMap = new();
  private static readonly HashSet<Character> WaterFreeZoneCharacters = new();
  private static readonly Dictionary<int, Transform> HitTransformByColliderId = new();
  private static readonly Dictionary<EffectList, bool> TarHasEffectsMap = new();
  private static readonly Dictionary<SEMan, StatusEffect?> TaredStatusEffectMap = new();
  private static readonly List<(SEMan SeMan, int NameHash, bool Silent)> RemovedStatusEffects = new();
  private static readonly List<(SEMan SeMan, int NameHash)> QueriedStatusEffects = new();
  private static readonly HashSet<Component> NullGameObjectComponents = new();
  private static RaycastHit[]? _defaultRaycastHits;
  private static float _fakeWaterLevel = 30f;
  private static int _cameraStateUpdateCount;

  private static float _origLiquidDepthOverride;
  private static float _origLiquidCacheDepthOverride;
  private static float _origSwimDepthOverride;
  private static bool _origHasDepthOverrides;
  private static bool _origAllowMonster;
  private static bool _origAllowTamed;
  private static WaterConfig.UnderwaterAccessModeType _origAccessMode;
  private static string _origAllowedCharacterList = "";

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_underwater_zone_utils_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    if (WaterConfig.UnderwaterAccessMode == null)
    {
      WaterConfig.AllowList.Clear();
      new WaterConfig().OnBindConfig(_configFile);
    }
    if (PhysicsConfig.removeCameraCollisionWithObjectsOnBoat == null)
    {
      new PhysicsConfig().OnBindConfig(_configFile);
    }
    if (CameraConfig.CameraZoomOverridesEnabled == null)
    {
      new CameraConfig().OnBindConfig(_configFile);
    }
    if (PrefabConfig.VehicleLandMaxTreadWidth == null)
    {
      new PrefabConfig().OnBindConfig(_configFile);
    }
    if (PropulsionConfig.DefaultPhysicsMode == null)
    {
      new PropulsionConfig().OnBindConfig(_configFile);
    }

    _origAccessMode = WaterConfig.UnderwaterAccessMode!.Value;
    _origAllowMonster = WaterConfig.AllowMonsterCharactersUnderwater!.Value;
    _origAllowTamed = WaterConfig.AllowTamedCharactersUnderwater!.Value;
    _origHasDepthOverrides = WaterConfig.DEBUG_HasDepthOverrides!.Value;
    _origLiquidDepthOverride = WaterConfig.DEBUG_LiquidDepthOverride!.Value;
    _origLiquidCacheDepthOverride = WaterConfig.DEBUG_LiquidCacheDepthOverride!.Value;
    _origSwimDepthOverride = WaterConfig.DEBUG_SwimDepthOverride!.Value;
    _origAllowedCharacterList = WaterConfig.AllowedCharacterList!.Value;

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    WaterConfig.AllowMonsterCharactersUnderwater.Value = true;
    WaterConfig.AllowTamedCharactersUnderwater.Value = true;
    WaterConfig.DEBUG_HasDepthOverrides.Value = false;
    WaterConfig.DEBUG_LiquidDepthOverride.Value = 15f;
    WaterConfig.DEBUG_LiquidCacheDepthOverride.Value = 0f;
    WaterConfig.DEBUG_SwimDepthOverride.Value = 15f;

    _prevWaterZoneService = WaterZoneServiceRegistry.Current;
    WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);

    _origLocalPlayer = (Player?)LocalPlayerField.GetValue(null);
    LocalPlayerField.SetValue(null, null);

    ResetTestState();

    _harmony = new Harmony($"com.vehicleunderwater.tests.underwaterzoneutils.{Guid.NewGuid():N}");
    InstallPatches(_harmony);
  }

  [TearDown]
  public void TearDown()
  {
    ResetTestState();

    WaterConfig.UnderwaterAccessMode!.Value = _origAccessMode;
    WaterConfig.AllowMonsterCharactersUnderwater!.Value = _origAllowMonster;
    WaterConfig.AllowTamedCharactersUnderwater!.Value = _origAllowTamed;
    WaterConfig.DEBUG_HasDepthOverrides!.Value = _origHasDepthOverrides;
    WaterConfig.DEBUG_LiquidDepthOverride!.Value = _origLiquidDepthOverride;
    WaterConfig.DEBUG_LiquidCacheDepthOverride!.Value = _origLiquidCacheDepthOverride;
    WaterConfig.DEBUG_SwimDepthOverride!.Value = _origSwimDepthOverride;
    WaterConfig.AllowedCharacterList!.Value = _origAllowedCharacterList;
    WaterConfig.AllowList.Clear();

    WaterZoneServiceRegistry.Register(_prevWaterZoneService);
    LocalPlayerField.SetValue(null, _origLocalPlayer);

    _harmony?.UnpatchAll(_harmony.Id);

    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity?.Dispose();
  }

  private static void ResetTestState()
  {
    FakeColliderBounds.Clear();
    MonsterCharacters.Clear();
    TamedCharacters.Clear();
    TeleportingCharacters.Clear();
    AttachedToShipCharacters.Clear();
    StandingOnShipMap.Clear();
    CharacterZdoidMap.Clear();
    WaterFreeZoneCharacters.Clear();
    HitTransformByColliderId.Clear();
    TarHasEffectsMap.Clear();
    TaredStatusEffectMap.Clear();
    RemovedStatusEffects.Clear();
    QueriedStatusEffects.Clear();
    NullGameObjectComponents.Clear();
    _defaultRaycastHits = null;
    _fakeWaterLevel = 30f;
    _cameraStateUpdateCount = 0;

    UnderwaterZoneUtils.CharacterWaterVolumeRefs.Clear();
    UnderwaterZoneUtils.UpdateAllowList(new List<string>());
    SmoothCurrentDepthField.SetValue(null, 0f);
    SmoothVelocityField.SetValue(null, 0f);

    WaterZoneUtils.CharacterExcludedContactPoints.Clear();
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    WaterZoneController.WaterZoneCharacterData.Clear();
    WaterZoneController.Instances.Clear();
  }

  private static void InstallPatches(Harmony harmony)
  {
    void SkipIfFound(Type t, string methodName)
    {
      var m = AccessTools.Method(t, methodName);
      if (m != null)
      {
        harmony.Patch(m, prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(SkipPrefix)));
      }
    }

    SkipIfFound(typeof(Character), "Awake");
    SkipIfFound(typeof(Character), "OnDestroy");
    SkipIfFound(typeof(Player), "Awake");
    SkipIfFound(typeof(Player), "OnDestroy");
    SkipIfFound(typeof(Ship), "Awake");
    SkipIfFound(typeof(VehiclePiecesController), "Awake");
    SkipIfFound(typeof(VehicleOnboardController), "Awake");

    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Component), nameof(Component.gameObject)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(ComponentGameObjectPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.RaycastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int) }),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(RaycastNonAllocPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.transform)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(RaycastHitTransformPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(GetMaskPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(ColliderBoundsPrefix)));

    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsMonsterFaction), new[] { typeof(float) }),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(IsMonsterFactionPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsTamed)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(IsTamedPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(IsTeleportingPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(IsTeleportingPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.GetStandingOnShip)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(GetStandingOnShipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsAttachedToShip)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(IsAttachedToShipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.IsAttachedToShip)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(IsAttachedToShipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(GetZdoidPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.IsCharacterInWaterFreeZone), new[] { typeof(Character) }),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(IsCharacterInWaterFreeZonePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.IsInWaterFreeZone), new[] { typeof(Character) }),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(IsCharacterInWaterFreeZonePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Floating), nameof(Floating.GetWaterLevel), new[] { typeof(Vector3), typeof(WaterVolume).MakeByRefType() }),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(GetWaterLevelPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(WaterVolume_WaterPatches), nameof(WaterVolume_WaterPatches.UpdateCameraState)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(UpdateCameraStatePrefix)));

    harmony.Patch(
      AccessTools.Method(typeof(EffectList), nameof(EffectList.HasEffects)),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(HasEffectsPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(SEMan), nameof(SEMan.GetStatusEffect), new[] { typeof(int) }),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(GetStatusEffectPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(SEMan), nameof(SEMan.RemoveStatusEffect), new[] { typeof(int), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(UnderwaterZoneUtilsTests), nameof(RemoveStatusEffectPrefix)));
  }

  private static bool SkipPrefix() => false;

  [HarmonyPriority(Priority.First)]
  private static bool ComponentGameObjectPrefix(Component __instance, ref GameObject? __result)
  {
    if (__instance != null && NullGameObjectComponents.Contains(__instance))
    {
      __result = null;
      return false;
    }

    return true;
  }

  private static RaycastHit MakeRaycastHit(int colliderId, Transform targetTransform)
  {
    object boxed = default(RaycastHit);
    RaycastHitColliderField.SetValue(boxed, colliderId);
    HitTransformByColliderId[colliderId] = targetTransform;
    return (RaycastHit)boxed;
  }

  private static bool RaycastHitTransformPrefix(ref RaycastHit __instance, ref Transform? __result)
  {
    var id = (int)RaycastHitColliderField.GetValue(__instance)!;
    HitTransformByColliderId.TryGetValue(id, out __result);
    return false;
  }

  private static bool RaycastNonAllocPrefix(Vector3 origin, Vector3 direction, RaycastHit[] results, float maxDistance, int layerMask, ref int __result)
  {
    if (_defaultRaycastHits == null || _defaultRaycastHits.Length == 0)
    {
      __result = 0;
      return false;
    }

    var count = Math.Min(_defaultRaycastHits.Length, results.Length);
    for (var i = 0; i < count; i++)
    {
      results[i] = _defaultRaycastHits[i];
    }

    __result = count;
    return false;
  }

  private static bool GetMaskPrefix(ref int __result)
  {
    __result = 1 << 10;
    return false;
  }

  private static bool ColliderBoundsPrefix(Collider __instance, ref Bounds __result)
  {
    __result = FakeColliderBounds.TryGetValue(__instance, out var b) ? b : new Bounds(Vector3.zero, Vector3.one);
    return false;
  }

  private static bool IsMonsterFactionPrefix(Character __instance, ref bool __result)
  {
    __result = MonsterCharacters.Contains(__instance);
    return false;
  }

  private static bool IsTamedPrefix(Character __instance, ref bool __result)
  {
    __result = TamedCharacters.Contains(__instance);
    return false;
  }

  private static bool IsTeleportingPrefix(Character __instance, ref bool __result)
  {
    __result = TeleportingCharacters.Contains(__instance);
    return false;
  }

  private static bool GetStandingOnShipPrefix(Character __instance, ref Ship? __result)
  {
    StandingOnShipMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool IsAttachedToShipPrefix(Character __instance, ref bool __result)
  {
    __result = AttachedToShipCharacters.Contains(__instance);
    return false;
  }

  private static bool GetZdoidPrefix(Character __instance, ref ZDOID __result)
  {
    __result = CharacterZdoidMap.TryGetValue(__instance, out var id) ? id : ZDOID.None;
    return false;
  }

  private static bool IsCharacterInWaterFreeZonePrefix(Character character, ref bool __result)
  {
    __result = character != null && WaterFreeZoneCharacters.Contains(character);
    return false;
  }

  private static bool GetWaterLevelPrefix(ref float __result)
  {
    __result = _fakeWaterLevel;
    return false;
  }

  private static bool UpdateCameraStatePrefix()
  {
    _cameraStateUpdateCount++;
    return false;
  }

  private static bool HasEffectsPrefix(EffectList __instance, ref bool __result)
  {
    __result = TarHasEffectsMap.TryGetValue(__instance, out var has) && has;
    return false;
  }

  private static bool GetStatusEffectPrefix(SEMan __instance, int nameHash, ref StatusEffect? __result)
  {
    QueriedStatusEffects.Add((__instance, nameHash));
    TaredStatusEffectMap.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool RemoveStatusEffectPrefix(SEMan __instance, int nameHash, bool quiet, ref bool __result)
  {
    RemovedStatusEffects.Add((__instance, nameHash, quiet));
    __result = true;
    return false;
  }

  private Character CreateCharacter(string name, ZDOID zdoid, bool isPlayer = false)
  {
    var go = new GameObject(name);
    Character c = isPlayer ? go.AddComponent<Player>() : go.AddComponent<Character>();
    CharacterZdoidMap[c] = zdoid;
    return c;
  }

  private (EffectList TarEffects, SEMan SeMan) AttachTarAndSeMan(Character character, bool hasEffects, StatusEffect? taredEffect)
  {
    var tarEffects = new EffectList();
    var seman = (SEMan)RuntimeHelpers.GetUninitializedObject(typeof(SEMan));
    TarEffectsField.SetValue(character, tarEffects);
    SeManField.SetValue(character, seman);
    TarHasEffectsMap[tarEffects] = hasEffects;
    TaredStatusEffectMap[seman] = taredEffect;
    return (tarEffects, seman);
  }

  private (GameObject Root, VehiclePiecesController Pieces, VehicleOnboardController Onboard, BoxCollider Collider) CreateVehicleHierarchy(Bounds onboardBounds)
  {
    var root = new GameObject($"{PrefabNames.VehiclePiecesContainer}_Test");
    var pieces = root.AddComponent<VehiclePiecesController>();
    var onboardGo = new GameObject("OnboardTrigger");
    onboardGo.transform.SetParent(root.transform);
    var box = onboardGo.AddComponent<BoxCollider>();
    FakeColliderBounds[box] = onboardBounds;
    var onboard = onboardGo.AddComponent<VehicleOnboardController>();
    onboard.OnboardCollider = box;
    onboard.PiecesController = pieces;
    pieces.OnboardController = onboard;
    return (root, pieces, onboard, box);
  }

  // --- UnderwaterZoneUtils ---

  [Test]
  public void IsInLiquidSwimDepth_HandlesDisabledDisallowedOutsideAndInsideWaterFreeZone()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(1, 1), isPlayer: true);
    var deer = CreateCharacter("Deer", new ZDOID(1, 2));
    SetFloat(player, SwimTimerField, 0f);
    var result = true;

    // Disabled -> unchanged
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    WaterFreeZoneCharacters.Add(player);
    UnderwaterZoneUtils.IsInLiquidSwimDepth(player, ref result);
    Assert.That(result, Is.True);
    Assert.That(GetFloat(player, SwimTimerField), Is.EqualTo(0f));

    // Not allowed underwater -> unchanged
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;
    WaterFreeZoneCharacters.Add(deer);
    UnderwaterZoneUtils.IsInLiquidSwimDepth(deer, ref result);
    Assert.That(result, Is.True);

    // Allowed but NOT in water-free zone -> unchanged
    WaterFreeZoneCharacters.Remove(player);
    UnderwaterZoneUtils.IsInLiquidSwimDepth(player, ref result);
    Assert.That(result, Is.True);
    Assert.That(GetFloat(player, SwimTimerField), Is.EqualTo(0f));

    // Allowed and IN water-free zone -> clears swim flag and sets swimTimer to 999
    WaterFreeZoneCharacters.Add(player);
    UnderwaterZoneUtils.IsInLiquidSwimDepth(player, ref result);
    Assert.That(result, Is.False);
    Assert.That(GetFloat(player, SwimTimerField), Is.EqualTo(999f));
  }

  [Test]
  public void UpdateAllowList_EscapesRegexAndEmptyListRestoresDefault()
  {
    var defaultPlayer = CreateCharacter("Player(Clone)", new ZDOID(2, 1));
    var emptyName = CreateCharacter("", new ZDOID(2, 2));
    var boar = CreateCharacter("Boar(Clone)", new ZDOID(2, 3));
    var boarDot = CreateCharacter("BoarXClone)", new ZDOID(2, 4));
    var wolf = CreateCharacter("Wolf.Special+1", new ZDOID(2, 5));
    var wolfUnescaped = CreateCharacter("WolfXSpecial1", new ZDOID(2, 6));

    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;

    UnderwaterZoneUtils.UpdateAllowList(new List<string> { "Boar(Clone)", "Wolf.Special+1" });
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(boar), Is.True);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(wolf), Is.True);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(boarDot), Is.False);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(wolfUnescaped), Is.False);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(defaultPlayer), Is.False);

    UnderwaterZoneUtils.UpdateAllowList(new List<string>());
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(defaultPlayer), Is.True);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(emptyName), Is.False);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(boar), Is.False);
  }

  [Test]
  public void IsAllowedUnderwater_CoversNullNullGameObjectPlayerMonsterTamedAndRegex()
  {
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(null!), Is.False);

    var destroyedGoChar = CreateCharacter("Player(Clone)", new ZDOID(3, 1));
    NullGameObjectComponents.Add(destroyedGoChar);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(destroyedGoChar), Is.False);
    NullGameObjectComponents.Remove(destroyedGoChar);

    var realDestroyed = CreateCharacter("Player(Clone)", new ZDOID(3, 2), isPlayer: true);
    UnityEngine.Object.DestroyImmediate(realDestroyed.gameObject);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(realDestroyed), Is.False);

    var player = CreateCharacter("Hero", new ZDOID(3, 3), isPlayer: true);
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(player), Is.True);

    var monster = CreateCharacter("Greydwarf", new ZDOID(3, 4));
    MonsterCharacters.Add(monster);
    WaterConfig.AllowMonsterCharactersUnderwater.Value = true;
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(monster), Is.True);
    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(monster), Is.False);

    var tamed = CreateCharacter("Wolf", new ZDOID(3, 5));
    TamedCharacters.Add(tamed);
    WaterConfig.AllowTamedCharactersUnderwater.Value = true;
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(tamed), Is.True);
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(tamed), Is.False);

    var other = CreateCharacter("Neck", new ZDOID(3, 6));
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(other), Is.False);
    UnderwaterZoneUtils.UpdateAllowList(new List<string> { "Neck" });
    Assert.That(UnderwaterZoneUtils.IsAllowedUnderwater(other), Is.True);
  }

  [Test]
  public void UpdateSwimDepth_UsesLiquidLevelMinusTwoWhenOnboardAndTwoOtherwise()
  {
    var character = CreateCharacter("Player(Clone)", new ZDOID(4, 1), isPlayer: true);
    SetFloat(character, LiquidLevelField, 14.5f);

    UnderwaterZoneUtils.UpdateSwimDepth(character, true);
    Assert.That(GetFloat(character, SwimDepthField), Is.EqualTo(12.5f).Within(1e-5f));

    UnderwaterZoneUtils.UpdateSwimDepth(character, false);
    Assert.That(GetFloat(character, SwimDepthField), Is.EqualTo(2f).Within(1e-5f));
  }

  [Test]
  public void UpdateDepthValues_AllThreeOverloads_CoverDisabledWaterFreeOnboardBoundsDebugAndLocalPlayer()
  {
    var player = (Player)CreateCharacter("Player(Clone)", new ZDOID(5, 1), isPlayer: true);
    var other = CreateCharacter("Other", new ZDOID(5, 2));
    player.transform.position = new Vector3(0f, 5f, 0f);
    other.transform.position = new Vector3(0f, 5f, 0f);
    var (root, _, onboard, _) = CreateVehicleHierarchy(new Bounds(new Vector3(0f, 12f, 0f), new Vector3(4f, 4f, 4f)));

    // Disabled mode
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(player), Is.True);
    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(player, 20f, LiquidType.Water), Is.False);

    // 2-arg overload: water-free zone and NOT onboard -> liquidLevel=0f, isOnboard=true
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    LocalPlayerField.SetValue(null, player);
    WaterFreeZoneCharacters.Add(player);
    SetFloat(player, TarLevelField, 10f);

    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(player), Is.False);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetFloat(player, TarLevelField), Is.EqualTo(-10000f));
    Assert.That(GetFloat(player, LiquidLevelField), Is.EqualTo(0f));
    Assert.That(GetFloat(player, SwimDepthField), Is.EqualTo(-2f));
    Assert.That(GetFloat(player, CashedInLiquidDepthField), Is.EqualTo(0f));
    Assert.That(_cameraStateUpdateCount, Is.EqualTo(1));

    // 2-arg overload: NOT water-free zone, NOT onboard -> water volume height & cached depth
    WaterFreeZoneCharacters.Remove(player);
    _fakeWaterLevel = 25f;
    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(player), Is.False);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(25f));
    Assert.That(GetFloat(player, SwimDepthField), Is.EqualTo(2f));
    Assert.That(GetFloat(player, CashedInLiquidDepthField), Is.EqualTo(20f));
    Assert.That(_cameraStateUpdateCount, Is.EqualTo(2));
    Assert.That(UnderwaterZoneUtils.CharacterWaterVolumeRefs.ContainsKey(player.GetZDOID()), Is.True);

    // Second call hits existing CharacterWaterVolumeRefs cache entry
    _fakeWaterLevel = 27f;
    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(player), Is.False);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(27f));
    Assert.That(_cameraStateUpdateCount, Is.EqualTo(3));

    // 2-arg overload: onboard with null waterZoneData first time (auto-registers), then with non-null data
    _defaultRaycastHits = new[] { MakeRaycastHit(501, root.transform) };
    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(player), Is.False);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetFloat(player, SwimDepthField), Is.EqualTo(-2f));
    Assert.That(VehicleOnboardController.IsCharacterOnboard(player), Is.True);

    // Second call with player already onboard and NOT in water-free zone -> waterZoneData is non-null
    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(player), Is.False);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetFloat(player, SwimDepthField), Is.EqualTo(-2f));

    // Already onboard and in water-free zone -> isOnboard || isWaterFreeZone
    WaterFreeZoneCharacters.Add(player);
    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(player), Is.False);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
    WaterFreeZoneCharacters.Remove(player);
    _defaultRaycastHits = null;

    // 3-arg overload on non-local player -> does not update camera state
    var camCountBefore = _cameraStateUpdateCount;
    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(other, 18f, LiquidType.Water), Is.False);
    Assert.That(GetFloat(other, WaterLevelField), Is.EqualTo(18f));
    Assert.That(_cameraStateUpdateCount, Is.EqualTo(camCountBefore));

    // 4-arg overload with DEBUG_HasDepthOverrides enabled
    WaterConfig.DEBUG_HasDepthOverrides.Value = true;
    WaterConfig.DEBUG_LiquidDepthOverride.Value = 11f;
    WaterConfig.DEBUG_LiquidCacheDepthOverride.Value = 3f;
    WaterConfig.DEBUG_SwimDepthOverride.Value = 7f;

    Assert.That(UnderwaterZoneUtils.UpdateDepthValues(other, 20f, LiquidType.Water, false), Is.False);
    Assert.That(GetFloat(other, WaterLevelField), Is.EqualTo(11f));
    Assert.That(GetFloat(other, LiquidLevelField), Is.EqualTo(11f));
    Assert.That(GetFloat(other, CashedInLiquidDepthField), Is.EqualTo(3f));
    Assert.That(GetFloat(other, SwimDepthField), Is.EqualTo(7f));
    Assert.That(_cameraStateUpdateCount, Is.EqualTo(camCountBefore));
    Assert.That(UnderwaterZoneUtils.GetLiquidDepthFromBounds(onboard, other), Is.EqualTo(11f));
  }

  [Test]
  public void UpdateCachedLiquid_HandlesTeleportingStandingOnShipAttachedOnboardAndClamping()
  {
    var character = CreateCharacter("Player(Clone)", new ZDOID(6, 1), isPlayer: true);
    SetFloat(character, LiquidLevelField, 30f);
    character.transform.position = new Vector3(0f, 10f, 0f);

    TeleportingCharacters.Add(character);
    UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetFloat(character, CashedInLiquidDepthField), Is.EqualTo(0f));
    TeleportingCharacters.Remove(character);

    var shipGo = new GameObject("VanillaShip");
    StandingOnShipMap[character] = shipGo.AddComponent<Ship>();
    UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetFloat(character, CashedInLiquidDepthField), Is.EqualTo(0f));
    StandingOnShipMap.Remove(character);

    AttachedToShipCharacters.Add(character);
    UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetFloat(character, CashedInLiquidDepthField), Is.EqualTo(0f));
    AttachedToShipCharacters.Remove(character);

    UnderwaterZoneUtils.UpdateCachedLiquid(character, true);
    Assert.That(GetFloat(character, CashedInLiquidDepthField), Is.EqualTo(0f));

    UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetFloat(character, CashedInLiquidDepthField), Is.EqualTo(20f));

    // Above liquid level clamps to 0
    character.transform.position = new Vector3(0f, 45f, 0f);
    UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetFloat(character, CashedInLiquidDepthField), Is.EqualTo(0f));
  }

  [Test]
  public void UpdateLiquidDepthValues_IgnoresNonWaterAndClearsTarOnlyInWaterFreeZone()
  {
    var character = CreateCharacter("Player(Clone)", new ZDOID(7, 1), isPlayer: true);

    SetFloat(character, WaterLevelField, 12f);
    SetFloat(character, TarLevelField, 5f);
    SetFloat(character, LiquidLevelField, 12f);

    UnderwaterZoneUtils.UpdateLiquidDepthValues(character, 99f, LiquidType.Tar, false);
    UnderwaterZoneUtils.UpdateLiquidDepthValues(character, 99f, LiquidType.All, false);
    Assert.That(GetFloat(character, WaterLevelField), Is.EqualTo(12f));
    Assert.That(GetFloat(character, LiquidLevelField), Is.EqualTo(12f));

    // Tar higher than water, NOT in water-free zone -> tar level preserved
    SetFloat(character, TarLevelField, 8f);
    UnderwaterZoneUtils.UpdateLiquidDepthValues(character, 0f, LiquidType.Water, true);
    Assert.That(GetFloat(character, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetFloat(character, TarLevelField), Is.EqualTo(8f));
    Assert.That(GetFloat(character, LiquidLevelField), Is.EqualTo(8f));

    // Tar higher than water, IN water-free zone -> tar reset to -10000f
    WaterFreeZoneCharacters.Add(character);
    UnderwaterZoneUtils.UpdateLiquidDepthValues(character, 0f, LiquidType.Water, true);
    Assert.That(GetFloat(character, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetFloat(character, TarLevelField), Is.EqualTo(-10000f));
    Assert.That(GetFloat(character, LiquidLevelField), Is.EqualTo(0f));

    // Tar lower than water -> keeps tar level, uses water level
    SetFloat(character, TarLevelField, 5f);
    UnderwaterZoneUtils.UpdateLiquidDepthValues(character, 20f, LiquidType.Water, false);
    Assert.That(GetFloat(character, WaterLevelField), Is.EqualTo(20f));
    Assert.That(GetFloat(character, TarLevelField), Is.EqualTo(5f));
    Assert.That(GetFloat(character, LiquidLevelField), Is.EqualTo(20f));
  }

  [Test]
  public void UpdateDepthFromMode_CoversAllModesAndEdgeCases()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(8, 1), isPlayer: true);
    var (root, _, onboard, box) = CreateVehicleHierarchy(new Bounds(new Vector3(0f, 12f, 0f), new Vector3(4f, 4f, 4f)));

    // Disabled
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.False);

    // Everywhere -> WaterFreeEverywhere
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Everywhere;
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.True);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetFloat(player, SwimDepthField), Is.EqualTo(-2f));

    // DEBUG_WaterZoneOnly outside and inside zone
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly;
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.False);
    WaterFreeZoneCharacters.Add(player);
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.True);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
    WaterFreeZoneCharacters.Remove(player);

    // OnboardOnly not on vehicle -> UseVanillaWater
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOnly;
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 28f), Is.True);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(28f));
    Assert.That(GetFloat(player, SwimDepthField), Is.EqualTo(2f));

    // OnboardOnly in water-free zone -> WaterFreeEverywhere
    WaterFreeZoneCharacters.Add(player);
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 28f), Is.True);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
    WaterFreeZoneCharacters.Remove(player);

    // OnboardOrWaterMask with onboard vehicle & ship underneath -> UseVehicleBounds (positive, negative, NaN bounds)
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    onboard.AddCharacter(player);
    _defaultRaycastHits = new[] { MakeRaycastHit(801, root.transform) };
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.True);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetFloat(player, SwimDepthField), Is.EqualTo(-2f));

    FakeColliderBounds[box] = new Bounds(new Vector3(0f, -5f, 0f), new Vector3(4f, 4f, 4f));
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.True);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));

    FakeColliderBounds[box] = new Bounds(new Vector3(0f, float.NaN, 0f), new Vector3(4f, 4f, 4f));
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 22f), Is.True);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));

    // OnboardOrWaterMask with vehicle data whose OnboardCollider is null -> falls back to UseVanillaWater
    onboard.OnboardCollider = null!;
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 24f), Is.True);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(24f));

    // Unknown mode value -> default Disabled branch returns false
    WaterConfig.UnderwaterAccessMode.Value = (WaterConfig.UnderwaterAccessModeType)999;
    Assert.That(UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.False);
  }

  [Test]
  public void GetLiquidDepthFromBounds_ReturnsBoundsMinWhenValidAndWaterHeightOtherwise()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(9, 1), isPlayer: true);
    var (root, _, onboard, _) = CreateVehicleHierarchy(new Bounds(new Vector3(0f, 12f, 0f), new Vector3(4f, 4f, 4f)));
    _fakeWaterLevel = 22f;

    // Null controller -> water height
    Assert.That(UnderwaterZoneUtils.GetLiquidDepthFromBounds(null, player), Is.EqualTo(22f).Within(1e-4f));

    // Controller with ship underneath -> bounds.min.y (12 - 2 = 10)
    _defaultRaycastHits = new[] { MakeRaycastHit(901, root.transform) };
    Assert.That(UnderwaterZoneUtils.GetLiquidDepthFromBounds(onboard, player), Is.EqualTo(10f).Within(1e-4f));

    // No ship underneath -> water height
    _defaultRaycastHits = null;
    Assert.That(UnderwaterZoneUtils.GetLiquidDepthFromBounds(onboard, player), Is.EqualTo(22f).Within(1e-4f));

    // Null OnboardCollider -> water height
    onboard.OnboardCollider = null!;
    Assert.That(UnderwaterZoneUtils.GetLiquidDepthFromBounds(onboard, player), Is.EqualTo(22f).Within(1e-4f));

    // Debug override short-circuits
    WaterConfig.DEBUG_HasDepthOverrides.Value = true;
    WaterConfig.DEBUG_LiquidDepthOverride.Value = 13.5f;
    Assert.That(UnderwaterZoneUtils.GetLiquidDepthFromBounds(onboard, player), Is.EqualTo(13.5f).Within(1e-4f));
  }

  [Test]
  public void RoundToNearestMultipleOfThree_AndSmoothDepthUpdate_ComputeExpectedValues()
  {
    Assert.That(UnderwaterZoneUtils.RoundToNearestMultipleOfThree(4.6f), Is.EqualTo(6f));
    Assert.That(UnderwaterZoneUtils.RoundToNearestMultipleOfThree(4.4f), Is.EqualTo(3f));
    Assert.That(UnderwaterZoneUtils.RoundToNearestMultipleOfThree(0f), Is.EqualTo(0f));
    Assert.That(UnderwaterZoneUtils.RoundToNearestMultipleOfThree(-4.6f), Is.EqualTo(-6f));

    var smoothed = UnderwaterZoneUtils.SmoothDepthUpdate(10f, 0.5f);
    Assert.That(float.IsNaN(smoothed), Is.False);
    Assert.That(float.IsInfinity(smoothed), Is.False);
  }

  // --- Character_WaterPatches ---

  [Test]
  public void CharacterWaterPatches_InWaterAndInLiquid_ReturnCleanlyWhenDisabledOrEnabled()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(10, 1), isPlayer: true);
    var result = true;

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.DoesNotThrow(() => Character_WaterPatches.InWater(player, true));
    Assert.DoesNotThrow(() => Character_WaterPatches.Character_InLiquid(player, ref result));
    Assert.That(result, Is.True);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    Assert.DoesNotThrow(() => Character_WaterPatches.InWater(player, false));
    Assert.DoesNotThrow(() => Character_WaterPatches.Character_InLiquid(player, ref result));
    Assert.That(result, Is.True);
  }

  [Test]
  public void Character_RemoveThatTar_RemovesTaredEffectOnlyWhenAllowedOnboardAndPresent()
  {
    var (_, _, onboard, _) = CreateVehicleHierarchy(new Bounds(Vector3.zero, Vector3.one * 4f));
    var taredEffect = (StatusEffect)RuntimeHelpers.GetUninitializedObject(typeof(StatusEffect));

    // Not allowed underwater -> no removal
    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;
    var deer = CreateCharacter("Deer", new ZDOID(11, 1));
    AttachTarAndSeMan(deer, hasEffects: true, taredEffect);
    onboard.AddCharacter(deer);
    Character_WaterPatches.Character_RemoveThatTar(deer);
    Assert.That(RemovedStatusEffects, Is.Empty);

    // Allowed but NOT onboard -> no removal
    var offboardPlayer = CreateCharacter("Player(Clone)", new ZDOID(11, 2), isPlayer: true);
    AttachTarAndSeMan(offboardPlayer, hasEffects: true, taredEffect);
    Character_WaterPatches.Character_RemoveThatTar(offboardPlayer);
    Assert.That(RemovedStatusEffects, Is.Empty);

    // Allowed and onboard, but no tar effects -> no query or removal
    var onboardPlayer = CreateCharacter("Player(Clone)", new ZDOID(11, 3), isPlayer: true);
    var (tarEffects, seman) = AttachTarAndSeMan(onboardPlayer, hasEffects: false, taredEffect);
    onboard.AddCharacter(onboardPlayer);
    Character_WaterPatches.Character_RemoveThatTar(onboardPlayer);
    Assert.That(QueriedStatusEffects, Is.Empty);
    Assert.That(RemovedStatusEffects, Is.Empty);

    // Has tar effects, but status effect not active -> queried, not removed
    TarHasEffectsMap[tarEffects] = true;
    TaredStatusEffectMap[seman] = null;
    Character_WaterPatches.Character_RemoveThatTar(onboardPlayer);
    Assert.That(QueriedStatusEffects, Has.Count.EqualTo(1));
    Assert.That(QueriedStatusEffects[0].NameHash, Is.EqualTo(SEMan.s_statusEffectTared));
    Assert.That(RemovedStatusEffects, Is.Empty);

    // Has tar effects and tared status effect present -> removed
    TaredStatusEffectMap[seman] = taredEffect;
    Character_WaterPatches.Character_RemoveThatTar(onboardPlayer);
    Assert.That(RemovedStatusEffects, Has.Count.EqualTo(1));
    Assert.That(RemovedStatusEffects[0].SeMan, Is.SameAs(seman));
    Assert.That(RemovedStatusEffects[0].NameHash, Is.EqualTo(SEMan.s_statusEffectTared));
  }

  [Test]
  public void Character_CalculateLiquidDepth_SkipsOriginalOnlyWhenEnabledAndAllowed()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(12, 1), isPlayer: true);
    var deer = CreateCharacter("Deer", new ZDOID(12, 2));
    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;

    // Disabled -> runs original (returns true)
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(Character_WaterPatches.Character_CalculateLiquidDepth(player), Is.True);

    // Enabled, not allowed -> runs original (returns true)
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    Assert.That(Character_WaterPatches.Character_CalculateLiquidDepth(deer), Is.True);

    // Enabled, allowed -> updates depth and skips original (returns false)
    _fakeWaterLevel = 19f;
    player.transform.position = new Vector3(0f, 5f, 0f);
    Assert.That(Character_WaterPatches.Character_CalculateLiquidDepth(player), Is.False);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(19f));
    Assert.That(GetFloat(player, CashedInLiquidDepthField), Is.EqualTo(14f));
  }

  [Test]
  public void Character_InTar_ClearsResultOnlyWhenEnabledAndOnboard()
  {
    var (_, _, onboard, _) = CreateVehicleHierarchy(new Bounds(Vector3.zero, Vector3.one * 4f));
    var player = CreateCharacter("Player(Clone)", new ZDOID(13, 1), isPlayer: true);
    var result = true;

    // Disabled -> unchanged
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    onboard.AddCharacter(player);
    Character_WaterPatches.Character_InTar(player, ref result);
    Assert.That(result, Is.True);

    // Enabled, NOT onboard -> unchanged
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    var offboardPlayer = CreateCharacter("Player(Clone)", new ZDOID(13, 2), isPlayer: true);
    Character_WaterPatches.Character_InTar(offboardPlayer, ref result);
    Assert.That(result, Is.True);

    // Enabled and onboard -> cleared to false
    Character_WaterPatches.Character_InTar(player, ref result);
    Assert.That(result, Is.False);
  }

  [Test]
  public void Character_InLiquidSwimDepth_BothOverloads_DelegateWhenEnabled()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(14, 1), isPlayer: true);
    WaterFreeZoneCharacters.Add(player);

    // Overload 1: disabled -> unchanged; enabled -> cleared
    var res1 = true;
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Character_WaterPatches.Character_InLiquidSwimDepth1(player, ref res1);
    Assert.That(res1, Is.True);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    SetFloat(player, SwimTimerField, 0f);
    Character_WaterPatches.Character_InLiquidSwimDepth1(player, ref res1);
    Assert.That(res1, Is.False);
    Assert.That(GetFloat(player, SwimTimerField), Is.EqualTo(999f));

    // Overload 2: disabled -> unchanged; enabled -> cleared
    var res2 = true;
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Character_WaterPatches.Character_InLiquidSwimDepth2(player, ref res2);
    Assert.That(res2, Is.True);

    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    SetFloat(player, SwimTimerField, 0f);
    Character_WaterPatches.Character_InLiquidSwimDepth2(player, ref res2);
    Assert.That(res2, Is.False);
    Assert.That(GetFloat(player, SwimTimerField), Is.EqualTo(999f));
  }

  [Test]
  public void Character_SetLiquidLevel_GuardsDisabledTarDisallowedAndReturnsInvertedHandledFlag()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(15, 1), isPlayer: true);
    var deer = CreateCharacter("Deer", new ZDOID(15, 2));
    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;

    // Disabled -> returns true (run vanilla)
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(Character_WaterPatches.Character_SetLiquidLevel(player, 30f, LiquidType.Water, player), Is.True);

    // Tar -> returns true
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    Assert.That(Character_WaterPatches.Character_SetLiquidLevel(player, 30f, LiquidType.Tar, player), Is.True);

    // Not allowed underwater -> returns true
    Assert.That(Character_WaterPatches.Character_SetLiquidLevel(deer, 30f, LiquidType.Water, deer), Is.True);

    // Null character -> returns true
    Assert.That(Character_WaterPatches.Character_SetLiquidLevel(null!, 30f, LiquidType.Water, null!), Is.True);

    // DEBUG_WaterZoneOnly outside zone -> UpdateDepthFromMode returns false -> patch returns true
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly;
    Assert.That(Character_WaterPatches.Character_SetLiquidLevel(player, 30f, LiquidType.Water, player), Is.True);

    // Everywhere -> UpdateDepthFromMode returns true -> patch returns false (skip vanilla)
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Everywhere;
    Assert.That(Character_WaterPatches.Character_SetLiquidLevel(player, 30f, LiquidType.Water, player), Is.False);
    Assert.That(GetFloat(player, WaterLevelField), Is.EqualTo(0f));
  }
}
