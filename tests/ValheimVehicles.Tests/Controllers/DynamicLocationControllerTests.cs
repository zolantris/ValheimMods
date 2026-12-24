using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DynamicLocations;
using DynamicLocations.Config;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class DynamicLocationControllerTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.dynamiclocationcontroller";
  private const long TestWorldUid = 987654321L;
  private static uint _nextZdoCounter = 81000u;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private LocationController? _prevInstance;
  private Player? _prevLocalPlayer;
  private ZNet? _prevZNet;
  private ZDOMan? _prevZdoMan;
  private Game? _prevGame;
  private ZdoWatchController? _prevZdoWatch;
  private long _prevWorldIdOverride;

  private ConfigEntry<bool>? _prevShouldNotRemove;
  private ConfigEntry<int>? _prevTimeoutMs;
  private ConfigEntry<bool>? _prevDebug;

  private ConfigEntry<bool> _shouldNotRemove = null!;
  private ConfigEntry<int> _timeoutMs = null!;
  private ConfigEntry<bool> _debug = null!;

  private static int _savePlayerDataCalls;
  private static ZDO? _serverAsyncResult;
  private static int _serverAsyncLastPersistentId;
  private static int _serverAsyncLastTimeoutMs;
  private static readonly Dictionary<ZDOID, Dictionary<string, int>> _zdoInts = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _harmony = new Harmony(HarmonyId);
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"DynamicLocationControllerTests_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    _prevInstance = LocationController.Instance;
    _prevLocalPlayer = Player.m_localPlayer;
    _prevZNet = GetStaticField<ZNet?>("m_instance", typeof(ZNet));
    _prevZdoMan = GetStaticField<ZDOMan?>("s_instance", typeof(ZDOMan));
    _prevGame = GetStaticField<Game?>("<instance>k__BackingField", typeof(Game));
    _prevZdoWatch = ZdoWatchController.Instance;
    _prevWorldIdOverride = LocationController.WorldIdOverride;

    _prevShouldNotRemove = GetConfigProp<ConfigEntry<bool>>("DEBUG_ShouldNotRemoveTargetKey");
    _prevTimeoutMs = GetConfigProp<ConfigEntry<int>>("LocationControlsTimeoutInMs");
    _prevDebug = GetConfigProp<ConfigEntry<bool>>("Debug");

    _shouldNotRemove = _configFile.Bind("Test", "DEBUG_ShouldNotRemoveTargetKey", false);
    _timeoutMs = _configFile.Bind("Test", "LocationControlsTimeoutInMs", 3000);
    _debug = _configFile.Bind("Test", "Debug", false);

    SetConfigProp("DEBUG_ShouldNotRemoveTargetKey", _shouldNotRemove);
    SetConfigProp("LocationControlsTimeoutInMs", _timeoutMs);
    SetConfigProp("Debug", _debug);

    LocationController.WorldIdOverride = TestWorldUid;
    LocationController.ResetCachedValues();

    _savePlayerDataCalls = 0;
    _serverAsyncResult = null;
    _serverAsyncLastPersistentId = 0;
    _serverAsyncLastTimeoutMs = 0;
    _zdoInts.Clear();

    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.SavePlayerData)),
      prefix: new HarmonyMethod(typeof(DynamicLocationControllerTests), nameof(SavePlayerDataPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)),
      prefix: new HarmonyMethod(typeof(DynamicLocationControllerTests), nameof(GetPlayerNamePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)),
      prefix: new HarmonyMethod(typeof(DynamicLocationControllerTests), nameof(GetPlayerIdPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(SaveSystem), nameof(SaveSystem.GetWorldsSaveRootPath)),
      prefix: new HarmonyMethod(typeof(DynamicLocationControllerTests), nameof(GetWorldsSaveRootPathPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "Set", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(DynamicLocationControllerTests), nameof(SetZdoIntPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "GetInt", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(DynamicLocationControllerTests), nameof(GetZdoIntPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "RemoveInt", new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(DynamicLocationControllerTests), nameof(RemoveZdoIntPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(HarmonyId);

    LocationController.Instance = _prevInstance!;
    LocationController.WorldIdOverride = _prevWorldIdOverride;
    LocationController.ResetCachedValues();

    SetLocalPlayer(_prevLocalPlayer);
    SetStaticField("m_instance", typeof(ZNet), _prevZNet);
    SetStaticField("s_instance", typeof(ZDOMan), _prevZdoMan);
    SetStaticField("<instance>k__BackingField", typeof(Game), _prevGame);
    _zdoInts.Clear();
    ZdoWatchController.Instance = _prevZdoWatch!;

    SetConfigProp("DEBUG_ShouldNotRemoveTargetKey", _prevShouldNotRemove);
    SetConfigProp("LocationControlsTimeoutInMs", _prevTimeoutMs);
    SetConfigProp("Debug", _prevDebug);

    _unity.Dispose();
    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { }
    }
  }

  private static bool SavePlayerDataPrefix()
  {
    _savePlayerDataCalls++;
    return false;
  }

  private static bool GetPlayerNamePrefix(ref string __result)
  {
    __result = "TestPlayer";
    return false;
  }

  private static bool GetPlayerIdPrefix(ref long __result)
  {
    __result = 12345L;
    return false;
  }

  private static bool GetWorldsSaveRootPathPrefix(ref string __result)
  {
    __result = Path.GetTempPath();
    return false;
  }

  private static bool SetZdoIntPrefix(ZDO __instance, string name, int value)
  {
    if (!_zdoInts.TryGetValue(__instance.m_uid, out var values))
    {
      values = new Dictionary<string, int>();
      _zdoInts[__instance.m_uid] = values;
    }
    values[name] = value;
    return false;
  }

  private static bool GetZdoIntPrefix(ZDO __instance, string name, int defaultValue, ref int __result)
  {
    __result = _zdoInts.TryGetValue(__instance.m_uid, out var values) && values.TryGetValue(name, out var val)
      ? val
      : defaultValue;
    return false;
  }

  private static bool RemoveZdoIntPrefix(ZDO __instance, string name)
  {
    if (_zdoInts.TryGetValue(__instance.m_uid, out var values))
    {
      values.Remove(name);
    }
    return false;
  }

  private static bool GetZdoFromServerAsyncPrefix(int persistentId, Action<ZDO?> onComplete, int timeoutInMs, ref IEnumerator __result)
  {
    _serverAsyncLastPersistentId = persistentId;
    _serverAsyncLastTimeoutMs = timeoutInMs;
    __result = ImmediateCallback(_serverAsyncResult, onComplete);
    return false;
  }

  private static IEnumerator ImmediateCallback(ZDO? zdo, Action<ZDO?> onComplete)
  {
    onComplete(zdo);
    yield break;
  }

  private static T? GetStaticField<T>(string fieldName, Type type)
  {
    var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    return field != null ? (T?)field.GetValue(null) : default;
  }

  private static void SetStaticField(string fieldName, Type type, object? value)
  {
    var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    field?.SetValue(null, value);
  }

  private static T? GetConfigProp<T>(string name)
  {
    var prop = typeof(DynamicLocationsConfig).GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    return prop != null ? (T?)prop.GetValue(null) : default;
  }

  private static void SetConfigProp(string name, object? value)
  {
    var prop = typeof(DynamicLocationsConfig).GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    prop?.SetValue(null, value);
  }

  private static void SetLocalPlayer(Player? player)
  {
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(null, player);
  }

  private Player CreateTestPlayer(string name = "Player_LocTest")
  {
    var go = new GameObject(name);
    go.SetActive(false);
    var player = go.AddComponent<Player>();
    player.m_customData = new Dictionary<string, string>();
    SetLocalPlayer(player);
    return player;
  }

  private ZNet CreateFakeZNet(long worldUid = TestWorldUid)
  {
    var go = new GameObject("ZNet_LocTest");
    go.SetActive(false);
    var znet = go.AddComponent<ZNet>();
    var world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
    typeof(World).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(world, worldUid);
    typeof(ZNet).GetField("m_world", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(znet, world);
    SetStaticField("m_instance", typeof(ZNet), znet);
    return znet;
  }

  private Game CreateFakeGame(string devWorldName = "TestWorld")
  {
    var go = new GameObject("Game_LocTest");
    go.SetActive(false);
    var game = go.AddComponent<Game>();
    var profile = (PlayerProfile)RuntimeHelpers.GetUninitializedObject(typeof(PlayerProfile));
    typeof(Game).GetField("m_playerProfile", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(game, profile);
    typeof(Game).GetField("m_devWorldName", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(game, devWorldName);
    SetStaticField("<instance>k__BackingField", typeof(Game), game);
    return game;
  }

  private ZdoWatchController CreateFakeZdoWatchController()
  {
    var go = new GameObject("ZdoWatchController_LocTest");
    go.SetActive(false);
    var ctrl = go.AddComponent<ZdoWatchController>();
    ZdoWatchController.Instance = ctrl;
    return ctrl;
  }

  private static int GetStableHash(string str)
  {
    var num1 = 5381;
    var num2 = num1;
    for (var i = 0; i < str.Length && str[i] != '\0'; i += 2)
    {
      num1 = ((num1 << 5) + num1) ^ str[i];
      if (i == str.Length - 1 || str[i + 1] == '\0') break;
      num2 = ((num2 << 5) + num2) ^ str[i + 1];
    }
    return num1 + num2 * 1566083941;
  }

  private static ZDO CreateTestZdo(int persistentId = 0, int dynamicPointFlag = 0)
  {
    var uid = new ZDOID(777L, ++_nextZdoCounter);
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    if (persistentId != 0)
    {
      ZDOExtraData.Set(uid, global::ZdoWatcher.ZdoVarController.PersistentUidHash, persistentId);
    }
    if (dynamicPointFlag != 0)
    {
      _zdoInts[uid] = new Dictionary<string, int> { [ZdoVarKeys.DynamicLocationsPoint] = dynamicPointFlag };
    }
    return zdo;
  }

  private static void DrainCoroutine(IEnumerator routine)
  {
    var stack = new Stack<IEnumerator>();
    stack.Push(routine);
    var steps = 0;
    while (stack.Count > 0 && steps++ < 50)
    {
      var current = stack.Peek();
      if (!current.MoveNext())
      {
        stack.Pop();
        continue;
      }

      if (current.Current is IEnumerator nested)
      {
        stack.Push(nested);
      }
    }
  }

  [Test]
  public void Lifecycle_AwakeSetsInstance_AndOnDestroyClearsCachedLocations()
  {
    var go = new GameObject("LocationController_Test");
    var ctrl = go.AddComponent<LocationController>();

    Assert.That(LocationController.Instance, Is.SameAs(ctrl));

    var zdo = CreateTestZdo(persistentId: 101);
    LocationController.SetCachedDynamicLocation(LocationVariation.Spawn, new CacheLocationItem
    {
      Zdo = zdo,
      Offset = new Vector3(1f, 2f, 3f)
    });
    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Spawn), Is.Not.Null);

    UnityEngine.Object.Destroy(go);

    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Spawn), Is.Null);
  }

  [Test]
  public void CacheOperations_AddUpdateAndReset_WorkAsExpected()
  {
    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Logout), Is.Null);

    var zdo1 = CreateTestZdo(persistentId: 11);
    var item1 = new CacheLocationItem { Zdo = zdo1, Offset = new Vector3(1f, 0f, 0f) };
    Assert.That(LocationController.SetCachedDynamicLocation(LocationVariation.Logout, item1), Is.True);
    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Logout), Is.SameAs(item1));

    var zdo2 = CreateTestZdo(persistentId: 22);
    var item2 = new CacheLocationItem { Zdo = zdo2, Offset = new Vector3(0f, 5f, 0f) };
    Assert.That(LocationController.SetCachedDynamicLocation(LocationVariation.Logout, item2), Is.True);
    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Logout), Is.SameAs(item2));
    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Logout)!.Zdo, Is.SameAs(zdo2));
    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Logout)!.Offset, Is.EqualTo(new Vector3(0f, 5f, 0f)));

    LocationController.ResetCachedValues();
    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Logout), Is.Null);
  }

  [Test]
  public void PrefixAndWorldId_RespectOverrideAndZNetAvailability()
  {
    Assert.That(LocationController.GetPluginPrefix(), Is.EqualTo(DynamicLocationsPlugin.ModName));
    Assert.That(LocationController.GetFullPrefix(), Is.EqualTo($"{DynamicLocationsPlugin.ModName}_Dynamic"));

    // Override takes priority
    LocationController.WorldIdOverride = 55555L;
    Assert.That(LocationController.GetCurrentWorldId(), Is.EqualTo(55555L));

    // Without override and without ZNet -> 0L
    LocationController.WorldIdOverride = 0L;
    SetStaticField("m_instance", typeof(ZNet), null);
    Assert.That(LocationController.GetCurrentWorldId(), Is.EqualTo(0L));

    // Without override and with ZNet -> world UID from ZNet
    CreateFakeZNet(444444L);
    Assert.That(LocationController.GetCurrentWorldId(), Is.EqualTo(444444L));
  }

  [Test]
  public void StorageKeys_ReturnEmptyWithoutZNet_AndFormattedKeysWithZNet()
  {
    SetStaticField("m_instance", typeof(ZNet), null);
    Assert.That(LocationController.GetLogoutZdoKey(), Is.EqualTo(string.Empty));
    Assert.That(LocationController.GetLogoutZdoOffsetKey(), Is.EqualTo(string.Empty));
    Assert.That(LocationController.GetSpawnZdoKey(), Is.EqualTo(string.Empty));
    Assert.That(LocationController.GetSpawnZdoOffsetKey(), Is.EqualTo(string.Empty));

    CreateFakeZNet(TestWorldUid);
    LocationController.WorldIdOverride = TestWorldUid;

    Assert.That(LocationController.GetSpawnZdoKey(), Is.EqualTo($"DynamicLocations_Dynamic_SpawnZdo_{TestWorldUid}"));
    Assert.That(LocationController.GetSpawnZdoOffsetKey(), Is.EqualTo($"DynamicLocations_Dynamic_SpawnZdoOffset_{TestWorldUid}"));
    Assert.That(LocationController.GetLogoutZdoKey(), Is.EqualTo($"DynamicLocations_Dynamic_LogoutParentZdo_{TestWorldUid}"));
    Assert.That(LocationController.GetLogoutZdoOffsetKey(), Is.EqualTo($"DynamicLocations_Dynamic_LogoutParentZdoOffset_{TestWorldUid}"));

    Assert.That(LocationController.GetZdoStorageKey(LocationVariation.Spawn), Is.EqualTo(LocationController.GetSpawnZdoKey()));
    Assert.That(LocationController.GetZdoStorageKey(LocationVariation.Logout), Is.EqualTo(LocationController.GetLogoutZdoKey()));
    Assert.That(LocationController.GetOffsetStorageKey(LocationVariation.Spawn), Is.EqualTo(LocationController.GetSpawnZdoOffsetKey()));
    Assert.That(LocationController.GetOffsetStorageKey(LocationVariation.Logout), Is.EqualTo(LocationController.GetLogoutZdoOffsetKey()));

    Assert.Throws<ArgumentOutOfRangeException>(() => LocationController.GetZdoStorageKey((LocationVariation)99));
    Assert.Throws<ArgumentOutOfRangeException>(() => LocationController.GetOffsetStorageKey((LocationVariation)99));
  }

  [Test]
  public void TryGetWorldUidFromKey_MatchesCurrentWorldUid()
  {
    LocationController.WorldIdOverride = TestWorldUid;

    Assert.That(LocationController.TryGetWorldUidFromKey($"DynamicLocations_Dynamic_SpawnZdo_{TestWorldUid}", out var matched), Is.True);
    Assert.That(matched, Is.EqualTo(TestWorldUid));

    Assert.That(LocationController.TryGetWorldUidFromKey("DynamicLocations_Dynamic_SpawnZdo_11111", out var other), Is.False);
    Assert.That(other, Is.EqualTo(11111L));

    Assert.That(LocationController.TryGetWorldUidFromKey("DynamicLocations_Dynamic_SpawnZdo_invalid", out var invalid), Is.False);
    Assert.That(invalid, Is.EqualTo(0L));
  }

  [Test]
  public void GetAndSetOffset_RoundTripsNonZero_RemovesZero_AndHandlesInvalidData()
  {
    CreateFakeZNet();
    var player = CreateTestPlayer();

    Assert.That(LocationController.GetOffset(LocationVariation.Spawn, null), Is.EqualTo(Vector3.zero));
    Assert.That(LocationController.GetOffset(LocationVariation.Spawn, player), Is.EqualTo(Vector3.zero));
    Assert.That(LocationController.SetOffset(LocationVariation.Spawn, null!, Vector3.one), Is.Null);

    // Malformed stored vector falls back to Vector3.zero
    player.m_customData[LocationController.GetSpawnZdoOffsetKey()] = "1,2";
    Assert.That(LocationController.GetOffset(LocationVariation.Spawn, player), Is.EqualTo(Vector3.zero));

    // Set non-zero offset and verify round-trip
    var expected = new Vector3(1.5f, 2.25f, -3.75f);
    var saved = LocationController.SetOffset(LocationVariation.Spawn, player, expected);
    Assert.That(saved, Is.EqualTo(expected));
    Assert.That(LocationController.GetOffset(LocationVariation.Spawn, player), Is.EqualTo(expected));

    // Setting Vector3.zero scrubs the key and returns null
    Assert.That(LocationController.SetOffset(LocationVariation.Spawn, player, Vector3.zero), Is.Null);
    Assert.That(player.m_customData.ContainsKey(LocationController.GetSpawnZdoOffsetKey()), Is.False);

    // Setting Vector3.zero when key already absent still returns null cleanly
    Assert.That(LocationController.SetOffset(LocationVariation.Spawn, player, Vector3.zero), Is.Null);
  }

  [Test]
  public void GetZdoFromStore_ValidatesPlayerKeyAndIntegerParsing()
  {
    CreateFakeZNet();
    var player = CreateTestPlayer();
    var key = LocationController.GetLogoutZdoKey();

    Assert.That(LocationController.GetZdoFromStore(LocationVariation.Logout, null), Is.Null);
    Assert.That(LocationController.GetZdoFromStore(LocationVariation.Logout, player), Is.Null);

    player.m_customData[key] = "not-a-number";
    Assert.That(LocationController.GetZdoFromStore(LocationVariation.Logout, player), Is.Null);

    player.m_customData[key] = "4242";
    Assert.That(LocationController.GetZdoFromStore(LocationVariation.Logout, player), Is.EqualTo(4242));
  }

  [Test]
  public void SetZdo_GuardsNullsAndMissingPersistentId_ThenSavesAndUpdates()
  {
    CreateFakeGame();
    var player = CreateTestPlayer();
    var zdoNoId = CreateTestZdo(persistentId: 0);

    // Null ZNet
    SetStaticField("m_instance", typeof(ZNet), null);
    Assert.That(LocationController.SetZdo(LocationVariation.Spawn, player, zdoNoId), Is.Null);

    CreateFakeZNet();
    Assert.That(LocationController.SetZdo(LocationVariation.Spawn, null, zdoNoId), Is.Null);
    Assert.That(LocationController.SetZdo(LocationVariation.Spawn, player, null), Is.Null);
    Assert.That(LocationController.SetZdo(LocationVariation.Spawn, player, zdoNoId), Is.Null);

    // Valid ZDO -> adds key
    var zdo1 = CreateTestZdo(persistentId: 501);
    var res1 = LocationController.SetZdo(LocationVariation.Spawn, player, zdo1);
    Assert.That(res1, Is.SameAs(zdo1));
    Assert.That(player.m_customData[LocationController.GetSpawnZdoKey()], Is.EqualTo("501"));
    Assert.That(zdo1.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));
    Assert.That(_savePlayerDataCalls, Is.EqualTo(1));

    // Second ZDO -> updates existing key
    var zdo2 = CreateTestZdo(persistentId: 502);
    var res2 = LocationController.SetZdo(LocationVariation.Spawn, player, zdo2);
    Assert.That(res2, Is.SameAs(zdo2));
    Assert.That(player.m_customData[LocationController.GetSpawnZdoKey()], Is.EqualTo("502"));
    Assert.That(_savePlayerDataCalls, Is.EqualTo(2));
  }

  [Test]
  public void SetLocationTypeData_CachesOnSuccess_AndReturnsFalseOnFailure()
  {
    CreateFakeZNet();
    CreateFakeGame();
    var player = CreateTestPlayer();

    // Fails when ZDO has no persistent ID
    var badZdo = CreateTestZdo(persistentId: 0);
    Assert.That(LocationController.SetLocationTypeData(LocationVariation.Logout, player, badZdo, Vector3.up), Is.False);
    Assert.That(LocationController.GetCachedDynamicLocation(LocationVariation.Logout), Is.Null);

    // Succeeds with persistent ID and caches both ZDO and offset
    var goodZdo = CreateTestZdo(persistentId: 601);
    var offset = new Vector3(2f, 3f, 4f);
    Assert.That(LocationController.SetLocationTypeData(LocationVariation.Logout, player, goodZdo, offset), Is.True);

    var cached = LocationController.GetCachedDynamicLocation(LocationVariation.Logout);
    Assert.That(cached, Is.Not.Null);
    Assert.That(cached!.Zdo, Is.SameAs(goodZdo));
    Assert.That(cached.Offset, Is.EqualTo(offset));
  }

  [Test]
  public void RemoveTargetKeyAndRemoveZdoTarget_RespectGuardsAndDebugFlag()
  {
    CreateFakeGame();
    var player = CreateTestPlayer();

    // Guard: null player
    LocationController.RemoveTargetKey(LocationVariation.Logout, null);
    Assert.That(_savePlayerDataCalls, Is.EqualTo(0));

    // Guard: null ZNet
    SetStaticField("m_instance", typeof(ZNet), null);
    LocationController.RemoveTargetKey(LocationVariation.Logout, player);
    Assert.That(_savePlayerDataCalls, Is.EqualTo(0));

    CreateFakeZNet();
    var key = LocationController.GetLogoutZdoKey();
    var offsetKey = LocationController.GetLogoutZdoOffsetKey();
    player.m_customData[key] = "777";
    player.m_customData[offsetKey] = "1,2,3";

#if DEBUG
    // Guard: DEBUG_ShouldNotRemoveTargetKey = true keeps keys
    _shouldNotRemove.Value = true;
    LocationController.RemoveTargetKey(LocationVariation.Logout, player);
    Assert.That(player.m_customData.ContainsKey(key), Is.True);
    Assert.That(player.m_customData.ContainsKey(offsetKey), Is.True);
    Assert.That(_savePlayerDataCalls, Is.EqualTo(0));
#endif

    // Normal removal deletes both keys and saves player data
    _shouldNotRemove.Value = false;
    var removed = LocationController.RemoveZdoTarget(LocationVariation.Logout, player);
    Assert.That(removed, Is.True);
    Assert.That(player.m_customData.ContainsKey(key), Is.False);
    Assert.That(player.m_customData.ContainsKey(offsetKey), Is.False);
    Assert.That(_savePlayerDataCalls, Is.EqualTo(1));
  }

  [Test]
  public void GetZdoFromStoreAsync_HandlesMissingStoredId_NullWatcher_ServerNull_MissingFlag_AndValidZdo()
  {
    CreateFakeZNet();
    var player = CreateTestPlayer();
    ZDO? result = null;
    var called = false;

    // 1. No stored ID -> completes with null
    DrainCoroutine(LocationController.GetZdoFromStoreAsync(LocationVariation.Spawn, player, z =>
    {
      called = true;
      result = z;
    }));
    Assert.That(called, Is.True);
    Assert.That(result, Is.Null);

    // Store persistent ID
    var key = LocationController.GetSpawnZdoKey();
    player.m_customData[key] = "9001";

    // 2. ZdoWatchController.Instance is null -> completes with null
    ZdoWatchController.Instance = null!;
    called = false;
    DrainCoroutine(LocationController.GetZdoFromStoreAsync(LocationVariation.Spawn, player, z =>
    {
      called = true;
      result = z;
    }));
    Assert.That(called, Is.True);
    Assert.That(result, Is.Null);

    // Patch GetZdoFromServerAsync for deterministic async results
    CreateFakeZdoWatchController();
    _harmony.Patch(
      AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetZdoFromServerAsync)),
      prefix: new HarmonyMethod(typeof(DynamicLocationControllerTests), nameof(GetZdoFromServerAsyncPrefix)));

    // 3. Server returns null -> completes with null, keeps stored key, uses default timeout when config is null
    SetConfigProp("LocationControlsTimeoutInMs", null);
    _serverAsyncResult = null;
    called = false;
    DrainCoroutine(LocationController.GetZdoFromStoreAsync(LocationVariation.Spawn, player, z =>
    {
      called = true;
      result = z;
    }));
    Assert.That(called, Is.True);
    Assert.That(result, Is.Null);
    Assert.That(_serverAsyncLastPersistentId, Is.EqualTo(9001));
    Assert.That(_serverAsyncLastTimeoutMs, Is.EqualTo(global::ZdoWatcher.ZdoWatcher.Services.PersistentIdService.DefaultTimeoutMs));
    Assert.That(player.m_customData.ContainsKey(key), Is.True);

    // Restore timeout config
    SetConfigProp("LocationControlsTimeoutInMs", _timeoutMs);

    // 4. Server returns ZDO missing DynamicLocationsPoint flag -> completes with null
    _serverAsyncResult = CreateTestZdo(persistentId: 9001, dynamicPointFlag: 0);
    called = false;
    DrainCoroutine(LocationController.GetZdoFromStoreAsync(LocationVariation.Spawn, player, z =>
    {
      called = true;
      result = z;
    }));
    Assert.That(called, Is.True);
    Assert.That(result, Is.Null);
    Assert.That(_serverAsyncLastTimeoutMs, Is.EqualTo(_timeoutMs.Value));

    // 5. Server returns valid ZDO with DynamicLocationsPoint == 1 -> completes with ZDO
    var validZdo = CreateTestZdo(persistentId: 9001, dynamicPointFlag: 1);
    _serverAsyncResult = validZdo;
    called = false;
    DrainCoroutine(LocationController.GetZdoFromStoreAsync(LocationVariation.Spawn, player, z =>
    {
      called = true;
      result = z;
    }));
    Assert.That(called, Is.True);
    Assert.That(result, Is.SameAs(validZdo));
  }

  [Test]
  public void DebugCommands_RemoveAll_RemoveLogout_AndListAllKeys_BehaveCorrectly()
  {
    CreateFakeZNet();
    var player = CreateTestPlayer();

    var spawnKey = LocationController.GetSpawnZdoKey();
    var spawnOffsetKey = LocationController.GetSpawnZdoOffsetKey();
    var logoutKey = LocationController.GetLogoutZdoKey();
    var logoutOffsetKey = LocationController.GetLogoutZdoOffsetKey();

    player.m_customData[spawnKey] = "10";
    player.m_customData[spawnOffsetKey] = "1,2,3";
    player.m_customData[logoutKey] = "20";
    player.m_customData[logoutOffsetKey] = "4,5,6";
    player.m_customData["unrelated_key"] = "keep";
    player.m_customData["valheim_vehicles_debug_key"] = "vv";

    // ListAllKeys exercises all prefix buckets without mutating data
    Assert.DoesNotThrow(LocationController.DEBUGCOMMAND_ListAllKeys);
    Assert.That(player.m_customData.Count, Is.EqualTo(6));

    // RemoveLogout removes only the logout key, then logs not-found on second call
    LocationController.DEBUGCOMMAND_RemoveLogout();
    Assert.That(player.m_customData.ContainsKey(logoutKey), Is.False);
    Assert.That(player.m_customData.ContainsKey(spawnKey), Is.True);
    Assert.DoesNotThrow(LocationController.DEBUGCOMMAND_RemoveLogout);

#if DEBUG
    // RemoveAll with IsDebug = true removes dynamic keys and valheim_vehicles keys, keeps unrelated
    _debug.Value = true;
    LocationController.DEBUG_RemoveAllDynamicLocationKeys();
    Assert.That(player.m_customData.ContainsKey(spawnKey), Is.False);
    Assert.That(player.m_customData.ContainsKey(spawnOffsetKey), Is.False);
    Assert.That(player.m_customData.ContainsKey(logoutOffsetKey), Is.False);
    Assert.That(player.m_customData.ContainsKey("valheim_vehicles_debug_key"), Is.False);
    Assert.That(player.m_customData.ContainsKey("unrelated_key"), Is.True);
#endif
  }

  [Test]
  public void SaveWorldData_ExecutesWithoutThrowingWhenGameExists()
  {
    CreateFakeGame("CoverageWorld");
    Assert.DoesNotThrow(LocationController.SaveWorldData);
  }
}
