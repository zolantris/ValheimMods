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
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Helpers;

[TestFixture]
[NonParallelizable]
public class WaterZoneUtilsCoverageTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private Action<BepInEx.Logging.LogLevel, string>? _prevLogSink;

  private Player? _origLocalPlayer;
  private float _origPlayerOffset;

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

  private static float GetField(Character c, FieldInfo f) => (float)f.GetValue(c)!;
  private static void SetField(Character c, FieldInfo f, float v) => f.SetValue(c, v);

  private static readonly Dictionary<Collision, ContactPoint[]> FakeCollisionContacts = new();
  private static readonly List<(Collider A, Collider B, bool Ignore)> IgnoreCollisionCalls = new();
  private static readonly Dictionary<Collider, Bounds> FakeColliderBounds = new();
  private static readonly HashSet<Character> AttachedCharacters = new();
  private static readonly HashSet<Character> MonsterCharacters = new();
  private static readonly HashSet<Character> TamedCharacters = new();
  private static readonly HashSet<Character> TeleportingCharacters = new();
  private static readonly HashSet<Character> AttachedToShipCharacters = new();
  private static readonly Dictionary<Character, Ship?> StandingOnShipMap = new();
  private static readonly Dictionary<Character, ZDOID> CharacterZdoidMap = new();
  private static readonly HashSet<Character> WaterFreeZoneCharacters = new();
  private static readonly Dictionary<Vector3, RaycastHit[]> RaycastResultsByDirection = new();
  private static RaycastHit[]? DefaultRaycastHits;
  private static float _fakeWaterLevel = 30f;
  private static int _cameraStateUpdateCount;
  private static readonly Dictionary<int, Collider> ContactThisColliderByIdx = new();
  private static readonly Dictionary<int, Collider> ContactOtherColliderByIdx = new();
  private static readonly Dictionary<int, Transform> HitTransformByColliderId = new();

  private sealed class RaycastHitKey
  {
    public Collider? Collider;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_waterzoneutils_test_{Guid.NewGuid():N}.cfg");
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
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    WaterConfig.AllowMonsterCharactersUnderwater.Value = true;
    WaterConfig.AllowTamedCharactersUnderwater.Value = true;
    WaterConfig.DEBUG_HasDepthOverrides.Value = false;

    _origLocalPlayer = (Player?)LocalPlayerField.GetValue(null);
    LocalPlayerField.SetValue(null, null);
    _origPlayerOffset = WaterZoneUtils.PlayerOffset;

    ResetTestState();

    _harmony = new Harmony($"com.valheimvehicles.tests.waterzoneutils.{Guid.NewGuid():N}");
    InstallPatches(_harmony);
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Register(WaterZoneServiceImpl.Instance);
  }

  [TearDown]
  public void TearDown()
  {
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Reset();
    ResetTestState();
    WaterZoneUtils.PlayerOffset = _origPlayerOffset;
    LocalPlayerField.SetValue(null, _origLocalPlayer);
    _harmony?.UnpatchAll(_harmony.Id);
    WaterConfig.AllowList.Clear();
    if (File.Exists(_tempConfigPath)) File.Delete(_tempConfigPath);
    LoggerProvider.FallbackLogSink = _prevLogSink;
    _unity?.Dispose();
  }

  private static void ResetTestState()
  {
    FakeCollisionContacts.Clear();
    IgnoreCollisionCalls.Clear();
    FakeColliderBounds.Clear();
    AttachedCharacters.Clear();
    MonsterCharacters.Clear();
    TamedCharacters.Clear();
    TeleportingCharacters.Clear();
    AttachedToShipCharacters.Clear();
    StandingOnShipMap.Clear();
    CharacterZdoidMap.Clear();
    WaterFreeZoneCharacters.Clear();
    RaycastResultsByDirection.Clear();
    DefaultRaycastHits = null;
    _fakeWaterLevel = 30f;
    _cameraStateUpdateCount = 0;
    ContactThisColliderByIdx.Clear();
    ContactOtherColliderByIdx.Clear();
    HitTransformByColliderId.Clear();

    WaterZoneUtils.CharacterExcludedContactPoints.Clear();
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.CharacterWaterVolumeRefs.Clear();
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateAllowList(new List<string>());
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    VehicleOnboardController.DelayedExitSubscriptions.Clear();
    WaterZoneController.Instances.Clear();
    ValheimBaseGameShip.s_currentShips.Clear();
  }

  private static void InstallPatches(Harmony harmony)
  {
    void SkipIfFound(Type t, string methodName)
    {
      var m = AccessTools.Method(t, methodName);
      if (m != null) harmony.Patch(m, prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(SkipPrefix)));
    }

    SkipIfFound(typeof(Character), "Awake");
    SkipIfFound(typeof(Player), "Awake");
    SkipIfFound(typeof(Ship), "Awake");
    SkipIfFound(typeof(VehiclePiecesController), "Awake");
    SkipIfFound(typeof(VehicleOnboardController), "Awake");

    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contactCount)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(CollisionContactCountPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contacts)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(CollisionContactsPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.thisCollider)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(ContactThisColliderPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(ContactPoint), nameof(ContactPoint.otherCollider)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(ContactOtherColliderPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IgnoreCollisionPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.RaycastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int) }),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(RaycastNonAllocPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.transform)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(RaycastHitTransformPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(GetMaskPrefix)));
    harmony.Patch(
      AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.bounds)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(ColliderBoundsPrefix)));

    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsAttached)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsAttachedPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsMonsterFaction), new[] { typeof(float) }),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsMonsterFactionPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsTamed)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsTamedPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsTeleportingPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsTeleportingPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.GetStandingOnShip)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(GetStandingOnShipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.IsAttachedToShip)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsAttachedToShipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.IsAttachedToShip)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsAttachedToShipPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(GetZdoidPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.IsCharacterInWaterFreeZone), new[] { typeof(Character) }),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsCharacterInWaterFreeZonePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(WaterZoneController), nameof(WaterZoneController.IsInWaterFreeZone), new[] { typeof(Character) }),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(IsCharacterInWaterFreeZonePrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(Floating), nameof(Floating.GetWaterLevel), new[] { typeof(Vector3), typeof(WaterVolume).MakeByRefType() }),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(GetWaterLevelPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(WaterVolume_WaterPatches), nameof(WaterVolume_WaterPatches.UpdateCameraState)),
      prefix: new HarmonyMethod(typeof(WaterZoneUtilsCoverageTests), nameof(UpdateCameraStatePrefix)));
  }

  private static bool SkipPrefix() => false;

  private static bool CollisionContactCountPrefix(Collision __instance, ref int __result)
  {
    __result = FakeCollisionContacts.TryGetValue(__instance, out var contacts) ? contacts.Length : 0;
    return false;
  }

  private static bool CollisionContactsPrefix(Collision __instance, ref ContactPoint[] __result)
  {
    __result = FakeCollisionContacts.TryGetValue(__instance, out var contacts) ? contacts : Array.Empty<ContactPoint>();
    return false;
  }

  private static bool ContactThisColliderPrefix(ref ContactPoint __instance, ref Collider? __result)
  {
    var id = GetContactId(ref __instance, "m_ThisColliderInstanceID");
    ContactThisColliderByIdx.TryGetValue(id, out __result);
    return false;
  }

  private static bool ContactOtherColliderPrefix(ref ContactPoint __instance, ref Collider? __result)
  {
    var id = GetContactId(ref __instance, "m_OtherColliderInstanceID");
    ContactOtherColliderByIdx.TryGetValue(id, out __result);
    return false;
  }

  private static int GetContactId(ref ContactPoint cp, string fieldName)
  {
    var field = typeof(ContactPoint).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
    return field != null ? (int)field.GetValue(cp)! : 0;
  }

  private static ContactPoint MakeContactPoint(int thisId, Collider? thisCol, int otherId, Collider? otherCol)
  {
    object boxed = default(ContactPoint);
    typeof(ContactPoint).GetField("m_ThisColliderInstanceID", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, thisId);
    typeof(ContactPoint).GetField("m_OtherColliderInstanceID", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, otherId);
    if (thisCol != null) ContactThisColliderByIdx[thisId] = thisCol;
    if (otherCol != null) ContactOtherColliderByIdx[otherId] = otherCol;
    return (ContactPoint)boxed;
  }

  private static RaycastHit MakeRaycastHit(int colliderId, Transform targetTransform)
  {
    object boxed = default(RaycastHit);
    typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, colliderId);
    HitTransformByColliderId[colliderId] = targetTransform;
    return (RaycastHit)boxed;
  }

  private static bool RaycastHitTransformPrefix(ref RaycastHit __instance, ref Transform? __result)
  {
    var id = (int)typeof(RaycastHit).GetField("m_Collider", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(__instance)!;
    HitTransformByColliderId.TryGetValue(id, out __result);
    return false;
  }

  private static bool IgnoreCollisionPrefix(Collider collider1, Collider collider2, bool ignore)
  {
    IgnoreCollisionCalls.Add((collider1, collider2, ignore));
    return false;
  }

  private static bool RaycastNonAllocPrefix(Vector3 origin, Vector3 direction, RaycastHit[] results, float maxDistance, int layerMask, ref int __result)
  {
    RaycastHit[]? hits = null;
    foreach (var kvp in RaycastResultsByDirection)
    {
      if (Vector3.Dot(kvp.Key.normalized, direction.normalized) > 0.99f)
      {
        hits = kvp.Value;
        break;
      }
    }

    hits ??= DefaultRaycastHits;
    if (hits == null || hits.Length == 0)
    {
      __result = 0;
      return false;
    }

    var count = Math.Min(hits.Length, results.Length);
    for (var i = 0; i < count; i++)
    {
      results[i] = hits[i];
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

  private static bool IsAttachedPrefix(Character __instance, ref bool __result)
  {
    __result = AttachedCharacters.Contains(__instance);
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

  private static Collision CreateCollision(params ContactPoint[] contacts)
  {
    var collision = (Collision)RuntimeHelpers.GetUninitializedObject(typeof(Collision));
    FakeCollisionContacts[collision] = contacts;
    return collision;
  }

  private Character CreateCharacter(string name, ZDOID zdoid, bool isPlayer = false)
  {
    var go = new GameObject(name);
    Character c = isPlayer ? go.AddComponent<Player>() : go.AddComponent<Character>();
    CharacterZdoidMap[c] = zdoid;
    return c;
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

  [Test]
  public void IgnoreColliderIfAttachedAndOnVehicle_AndRestore_TracksAndRestoresCollisions()
  {
    var (root, _, _, vehicleCol) = CreateVehicleHierarchy(new Bounds(Vector3.zero, Vector3.one * 4f));
    var charGo = new GameObject("Player(Clone)");
    var character = charGo.AddComponent<Player>();
    var charCol = charGo.AddComponent<BoxCollider>();

    // Empty collision -> no-op
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision());
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints, Is.Empty);

    // Not attached -> no-op
    var cp1 = MakeContactPoint(1, charCol, 2, vehicleCol);
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision(cp1));
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints, Is.Empty);

    // Attached but not under VehiclePiecesContainer -> no-op
    AttachedCharacters.Add(character);
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision(cp1));
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints, Is.Empty);

    // Attached and parented under VehiclePiecesContainer -> ignores & records
    charGo.transform.SetParent(root.transform);
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision(cp1));
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints[character], Has.Count.EqualTo(1));
    Assert.That(IgnoreCollisionCalls, Has.Count.EqualTo(1));
    Assert.That(IgnoreCollisionCalls[0], Is.EqualTo((charCol, vehicleCol, true)));

    // Second contact appends to existing list
    var cp2 = MakeContactPoint(3, charCol, 4, vehicleCol);
    WaterZoneUtils.IgnoreColliderIfAttachedAndOnVehicle(character, CreateCollision(cp2));
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints[character], Has.Count.EqualTo(2));

    // Also test a contact with null thisCollider (regression for bug where otherCollider was checked twice)
    var cpNullThis = MakeContactPoint(5, null, 6, vehicleCol);
    WaterZoneUtils.CharacterExcludedContactPoints[character].Add(cpNullThis);
    var cpNullOther = MakeContactPoint(7, charCol, 8, null);
    WaterZoneUtils.CharacterExcludedContactPoints[character].Add(cpNullOther);

    IgnoreCollisionCalls.Clear();
    WaterZoneUtils.RestoreColliderCollisionsAfterDetach(character);
    Assert.That(WaterZoneUtils.CharacterExcludedContactPoints.ContainsKey(character), Is.False);
    Assert.That(IgnoreCollisionCalls, Has.Count.EqualTo(2));
    Assert.That(IgnoreCollisionCalls[0].Ignore, Is.False);
    Assert.That(IgnoreCollisionCalls[1].Ignore, Is.False);

    // Restoring again when absent is a no-op
    WaterZoneUtils.RestoreColliderCollisionsAfterDetach(character);
    Assert.That(IgnoreCollisionCalls, Has.Count.EqualTo(2));
  }

  [Test]
  public void UpdateAllowList_EmptyList_RestoresDefaultPlayerRegex()
  {
    var playerNamed = CreateCharacter("Player(Clone)", new ZDOID(1, 1), isPlayer: false);
    var emptyNamed = CreateCharacter("", new ZDOID(1, 2), isPlayer: false);
    var boar = CreateCharacter("Boar(Clone)", new ZDOID(1, 3), isPlayer: false);

    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;

    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateAllowList(new List<string> { "Boar(Clone)" });
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(boar), Is.True);
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(playerNamed), Is.False);

    // Regression: empty list must restore default ^Player\(Clone\)$ and NOT match ""
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateAllowList(new List<string>());
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(playerNamed), Is.True);
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(emptyNamed), Is.False);
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(boar), Is.False);
  }

  [Test]
  public void IsAllowedUnderwater_ChecksNullPlayerMonsterTamedAndAllowList()
  {
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(null!), Is.False);

    var player = CreateCharacter("Hero", new ZDOID(1, 10), isPlayer: true);
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(player), Is.True);

    var monster = CreateCharacter("Greydwarf", new ZDOID(1, 11));
    MonsterCharacters.Add(monster);
    WaterConfig.AllowMonsterCharactersUnderwater.Value = true;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(monster), Is.True);

    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(monster), Is.False);

    var tamed = CreateCharacter("Wolf", new ZDOID(1, 12));
    TamedCharacters.Add(tamed);
    WaterConfig.AllowTamedCharactersUnderwater.Value = true;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(tamed), Is.True);

    WaterConfig.AllowTamedCharactersUnderwater.Value = false;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsAllowedUnderwater(tamed), Is.False);
  }

  [Test]
  public void IsInLiquidSwimDepth_ClearsSwimResultAndSetsTimerInWaterFreeZone()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(1, 20), isPlayer: true);
    var result = true;

    // Disabled -> no change
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsInLiquidSwimDepth(player, ref result);
    Assert.That(result, Is.True);

    // Not allowed underwater -> no change
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;
    var deer = CreateCharacter("Deer", new ZDOID(1, 21));
    WaterFreeZoneCharacters.Add(deer);
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsInLiquidSwimDepth(deer, ref result);
    Assert.That(result, Is.True);

    // Allowed + in water free zone -> clears result and sets swimTimer
    WaterFreeZoneCharacters.Add(player);
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.IsInLiquidSwimDepth(player, ref result);
    Assert.That(result, Is.False);
    Assert.That(GetField(player, SwimTimerField), Is.EqualTo(999f));
  }

  [Test]
  public void IsOnboard_AndHullDirectionHelpers_WorkAcrossBranches()
  {
    Assert.That(WaterZoneUtils.IsOnboard(null!, out var nullData), Is.False);
    Assert.That(nullData, Is.Null);

    var (root, pieces, onboard, _) = CreateVehicleHierarchy(new Bounds(new Vector3(0f, 10f, 0f), new Vector3(4f, 4f, 4f)));

    // Not allowed underwater -> falls back to IsInVehicleShipBounds
    WaterConfig.AllowMonsterCharactersUnderwater.Value = false;
    WaterConfig.AllowTamedCharactersUnderwater.Value = false;
    var deer = CreateCharacter("Deer", new ZDOID(2, 1));
    Assert.That(WaterZoneUtils.IsOnboard(deer), Is.False);

    deer.transform.SetParent(root.transform);
    Assert.That(WaterZoneUtils.IsOnboard(deer), Is.True);

    // Allowed underwater player standing over vehicle -> auto-registers on onboard controller
    var player = CreateCharacter("Player(Clone)", new ZDOID(2, 2), isPlayer: true);
    var nonVehicleGo = new GameObject("Rock");
    var hitNonVehicle = MakeRaycastHit(101, nonVehicleGo.transform);
    var hitVehicle = MakeRaycastHit(102, root.transform);
    DefaultRaycastHits = new[] { hitNonVehicle, hitVehicle };

    Assert.That(WaterZoneUtils.IsOnboard(player, out var dataBefore), Is.True);
    Assert.That(dataBefore, Is.Null);
    Assert.That(VehicleOnboardController.IsCharacterOnboard(player), Is.True);
    Assert.That(onboard.m_localPlayers.Contains((Player)player), Is.True);

    // IsWithinHull checks down, left, right
    Assert.That(WaterZoneUtils.IsWithinHull(player), Is.True);

    // Missing right piece -> IsWithinHull returns false
    RaycastResultsByDirection[Vector3.down] = new[] { hitVehicle };
    RaycastResultsByDirection[Vector3.left] = new[] { hitVehicle };
    RaycastResultsByDirection[Vector3.right] = Array.Empty<RaycastHit>();
    DefaultRaycastHits = null;
    Assert.That(WaterZoneUtils.IsWithinHull(player), Is.False);
  }

  [Test]
  public void UpdateDepthValues_OverloadsAndDebugOverrides_AndLocalPlayerCameraUpdate()
  {
    var player = (Player)CreateCharacter("Player(Clone)", new ZDOID(3, 1), isPlayer: true);
    var other = CreateCharacter("Other", new ZDOID(3, 2));
    player.transform.position = new Vector3(0f, 5f, 0f);
    other.transform.position = new Vector3(0f, 5f, 0f);

    // Disabled mode
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthValues(player), Is.True);
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthValues(player, 20f, LiquidType.Water), Is.False);

    // Enabled mode: water-free zone and not onboard
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    WaterFreeZoneCharacters.Add(player);
    LocalPlayerField.SetValue(null, player);
    SetField(player, TarLevelField, 10f);

    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthValues(player), Is.False);
    Assert.That(GetField(player, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetField(player, TarLevelField), Is.EqualTo(-10000f));
    Assert.That(GetField(player, LiquidLevelField), Is.EqualTo(0f));
    Assert.That(GetField(player, SwimDepthField), Is.EqualTo(-2f));
    Assert.That(GetField(player, CashedInLiquidDepthField), Is.EqualTo(0f));
    Assert.That(_cameraStateUpdateCount, Is.EqualTo(1));

    // Not in water-free zone, not onboard -> uses water volume height
    WaterFreeZoneCharacters.Remove(player);
    _fakeWaterLevel = 25f;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthValues(player), Is.False);
    Assert.That(GetField(player, WaterLevelField), Is.EqualTo(25f));
    Assert.That(GetField(player, SwimDepthField), Is.EqualTo(2f));
    Assert.That(GetField(player, CashedInLiquidDepthField), Is.EqualTo(20f));

    // 3-arg overload
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthValues(other, 18f, LiquidType.Water), Is.False);
    Assert.That(GetField(other, WaterLevelField), Is.EqualTo(18f));

    // Tar and All liquid types do not mutate m_waterLevel
    SetField(other, WaterLevelField, 12f);
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateLiquidDepthValues(other, 99f, LiquidType.Tar, false);
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateLiquidDepthValues(other, 99f, LiquidType.All, false);
    Assert.That(GetField(other, WaterLevelField), Is.EqualTo(12f));

    // DEBUG overrides
    WaterConfig.DEBUG_HasDepthOverrides.Value = true;
    WaterConfig.DEBUG_LiquidDepthOverride.Value = 11f;
    WaterConfig.DEBUG_LiquidCacheDepthOverride.Value = 3f;
    WaterConfig.DEBUG_SwimDepthOverride.Value = 7f;

    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthValues(other, 20f, LiquidType.Water, false);
    Assert.That(GetField(other, WaterLevelField), Is.EqualTo(11f));
    Assert.That(GetField(other, LiquidLevelField), Is.EqualTo(11f));
    Assert.That(GetField(other, CashedInLiquidDepthField), Is.EqualTo(3f));
    Assert.That(GetField(other, SwimDepthField), Is.EqualTo(7f));
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.GetLiquidDepthFromBounds(null, other), Is.EqualTo(11f));
  }

  [Test]
  public void UpdateCachedLiquid_ZerosWhenTeleportingStandingOnShipOrAttachedToShip()
  {
    var character = CreateCharacter("Player(Clone)", new ZDOID(4, 1), isPlayer: true);
    SetField(character, LiquidLevelField, 30f);
    character.transform.position = new Vector3(0f, 10f, 0f);

    TeleportingCharacters.Add(character);
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetField(character, CashedInLiquidDepthField), Is.EqualTo(0f));
    TeleportingCharacters.Remove(character);

    var shipGo = new GameObject("VanillaShip");
    StandingOnShipMap[character] = shipGo.AddComponent<Ship>();
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetField(character, CashedInLiquidDepthField), Is.EqualTo(0f));
    StandingOnShipMap.Remove(character);

    AttachedToShipCharacters.Add(character);
    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetField(character, CashedInLiquidDepthField), Is.EqualTo(0f));
    AttachedToShipCharacters.Remove(character);

    VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateCachedLiquid(character, false);
    Assert.That(GetField(character, CashedInLiquidDepthField), Is.EqualTo(20f));
  }

  [Test]
  public void UpdateDepthFromMode_CoversAllModesAndResolutions()
  {
    var player = CreateCharacter("Player(Clone)", new ZDOID(5, 1), isPlayer: true);
    var (root, _, onboard, _) = CreateVehicleHierarchy(new Bounds(new Vector3(0f, 12f, 0f), new Vector3(4f, 4f, 4f)));

    // Disabled
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Disabled;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.False);

    // Everywhere -> WaterFreeEverywhere
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.Everywhere;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.True);
    Assert.That(GetField(player, WaterLevelField), Is.EqualTo(0f));

    // OnboardOnly, not on vehicle -> UseVanillaWater
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOnly;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthFromMode(player, 28f), Is.True);
    Assert.That(GetField(player, WaterLevelField), Is.EqualTo(28f));

    // OnboardOrWaterMask, on vehicle with ship underneath -> UseVehicleBounds
    WaterConfig.UnderwaterAccessMode.Value = WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask;
    onboard.AddCharacter(player);
    DefaultRaycastHits = new[] { MakeRaycastHit(201, root.transform) };
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.UpdateDepthFromMode(player, 30f), Is.True);
    Assert.That(GetField(player, WaterLevelField), Is.EqualTo(0f));
    Assert.That(GetField(player, SwimDepthField), Is.EqualTo(-2f));

    // GetLiquidDepthFromBounds with vehicle underneath vs without
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.GetLiquidDepthFromBounds(onboard, player), Is.EqualTo(10f).Within(1e-4f));
    DefaultRaycastHits = null;
    _fakeWaterLevel = 22f;
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.GetLiquidDepthFromBounds(onboard, player), Is.EqualTo(22f).Within(1e-4f));
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.GetLiquidDepthFromBounds(null, player), Is.EqualTo(22f).Within(1e-4f));
  }

  [Test]
  public void MathAndMiscHelpers_RoundSmoothLocalPlayerAndNoOpStub()
  {
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.RoundToNearestMultipleOfThree(4.6f), Is.EqualTo(6f));
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.RoundToNearestMultipleOfThree(4.4f), Is.EqualTo(3f));
    Assert.That(VehicleUnderwater.Helpers.UnderwaterZoneUtils.RoundToNearestMultipleOfThree(0f), Is.EqualTo(0f));

    var smoothed = VehicleUnderwater.Helpers.UnderwaterZoneUtils.SmoothDepthUpdate(10f, 0.5f);
    Assert.That(float.IsNaN(smoothed), Is.False);

    var p1 = CreateCharacter("Player1", new ZDOID(6, 1), isPlayer: true);
    var p2 = CreateCharacter("Player2", new ZDOID(6, 2), isPlayer: true);
    Assert.That(WaterZoneUtils.IsCharacterTheLocalPlayer(p1), Is.False);

    LocalPlayerField.SetValue(null, p1);
    Assert.That(WaterZoneUtils.IsCharacterTheLocalPlayer(p1), Is.True);
    Assert.That(WaterZoneUtils.IsCharacterTheLocalPlayer(p2), Is.False);

  }
}
