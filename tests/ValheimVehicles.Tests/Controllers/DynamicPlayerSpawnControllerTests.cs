using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DynamicLocations.API;
using DynamicLocations.Config;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using DynamicLocations.Structs;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Tests.RailSystem;
using ZdoWatcher;
using Zolantris.ModUtils.Debug;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class DynamicPlayerSpawnControllerTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.dynamicplayerspawncontroller";
  private const long TestWorldUid = 246813579L;
  private static uint _nextZdoCounter = 92000u;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private PlayerSpawnController? _prevInstance;
  private Player? _prevLocalPlayer;
  private ZNet? _prevZNet;
  private ZDOMan? _prevZdoMan;
  private ZNetScene? _prevZNetScene;
  private ZoneSystem? _prevZoneSystem;
  private Game? _prevGame;
  private ZdoWatchController? _prevZdoWatch;
  private long _prevWorldIdOverride;
  private List<DynamicLoginIntegration> _prevIntegrations = null!;
  private Func<float> _prevDeltaTimeProvider = null!;

  private ConfigEntry<bool>? _prevShouldNotRemove;
  private ConfigEntry<bool>? _prevDisableFreeze;
  private ConfigEntry<bool>? _prevDisablePortal;
  private ConfigEntry<int>? _prevTimeoutMs;
  private ConfigEntry<int>? _prevRespawnHeight;
  private ConfigEntry<bool>? _prevDebug;
  private ConfigEntry<bool>? _prevForceUpdate;
  private ConfigEntry<float>? _prevForceUpdateDelay;

  private ConfigEntry<bool> _shouldNotRemove = null!;
  private ConfigEntry<bool> _disableFreeze = null!;
  private ConfigEntry<bool> _disablePortal = null!;
  private ConfigEntry<int> _timeoutMs = null!;
  private ConfigEntry<int> _respawnHeight = null!;
  private ConfigEntry<bool> _debug = null!;
  private ConfigEntry<bool> _forceUpdate = null!;
  private ConfigEntry<float> _forceUpdateDelay = null!;

  private GameObject _controllerGo = null!;
  private PlayerSpawnController _controller = null!;

  // Harmony patch state
  private static int _savePlayerDataCalls;
  private static int _persistentIdReturn;
  private static bool _bedIsMineReturn;
  private static bool _teleportToReturn;
  private static bool _teleportToLastDistant;
  private static Vector3 _teleportToLastPos;
  private static bool _teleportToSawNullParent;
  private static bool _zoneLoadedReturn;
  private static int _zonePokeCalls;
  private static Vector3 _lastRefPosition;
  private static bool _isDebugFlying;
  private static int _toggleDebugFlyCalls;
  private static Func<ZDOID, ZDO?>? _getZdoHandler;
  private static Func<ZDO, ZNetView?>? _findInstanceHandler;
  private static ZDO? _serverAsyncResult;
  private static readonly Dictionary<ZDOID, Dictionary<string, int>> _zdoInts = new();
  private static readonly FieldInfo ZdoPositionField = typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private sealed class StubLoginIntegration : DynamicLoginIntegration
  {
    public int CallCount { get; private set; }
    public ZDO? LastZdo { get; private set; }
    public Vector3? LastOffset { get; private set; }

    public StubLoginIntegration(string guid, string prefabName)
      : base(new IntegrationConfig(guid, "StubMod", "1.0.0", prefabName))
    {
    }

    public override bool OnLoginMatchZdoPrefab(ZDO zdo) => true;

    protected override IEnumerator OnLoginMoveToZDO(ZDO zdo, Vector3? offset, PlayerSpawnController playerSpawnController)
    {
      CallCount++;
      LastZdo = zdo;
      LastOffset = offset;
      yield break;
    }
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new RigidbodyHarnessModule());
    _harmony = new Harmony(HarmonyId);
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"DynamicPlayerSpawnControllerTests_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };

    _prevInstance = PlayerSpawnController.Instance;
    _prevLocalPlayer = Player.m_localPlayer;
    _prevZNet = GetStaticField<ZNet?>("m_instance", typeof(ZNet));
    _prevZdoMan = GetStaticField<ZDOMan?>("s_instance", typeof(ZDOMan));
    _prevZNetScene = GetStaticField<ZNetScene?>("s_instance", typeof(ZNetScene));
    _prevZoneSystem = GetStaticField<ZoneSystem?>("s_instance", typeof(ZoneSystem));
    _prevGame = GetStaticField<Game?>("<instance>k__BackingField", typeof(Game));
    _prevZdoWatch = ZdoWatchController.Instance;
    _prevWorldIdOverride = LocationController.WorldIdOverride;
    _prevIntegrations = [.. LoginAPIController.loginIntegrationsByPriority];
    _prevDeltaTimeProvider = DebugSafeTimer.DeltaTimeProvider;

    _prevShouldNotRemove = GetConfigProp<ConfigEntry<bool>>("DEBUG_ShouldNotRemoveTargetKey");
    _prevDisableFreeze = GetConfigProp<ConfigEntry<bool>>("DebugDisableFreezePlayerTeleportMechanics");
    _prevDisablePortal = GetConfigProp<ConfigEntry<bool>>("DebugDisableDistancePortal");
    _prevTimeoutMs = GetConfigProp<ConfigEntry<int>>("LocationControlsTimeoutInMs");
    _prevRespawnHeight = GetConfigProp<ConfigEntry<int>>("RespawnHeightOffset");
    _prevDebug = GetConfigProp<ConfigEntry<bool>>("Debug");
    _prevForceUpdate = GetConfigProp<ConfigEntry<bool>>("DebugForceUpdatePositionAfterTeleport");
    _prevForceUpdateDelay = GetConfigProp<ConfigEntry<float>>("DebugForceUpdatePositionDelay");

    _shouldNotRemove = _configFile.Bind("Test", "DEBUG_ShouldNotRemoveTargetKey", false);
    _disableFreeze = _configFile.Bind("Test", "DebugDisableFreezePlayerTeleportMechanics", false);
    _disablePortal = _configFile.Bind("Test", "DebugDisableDistancePortal", false);
    _timeoutMs = _configFile.Bind("Test", "LocationControlsTimeoutInMs", 2000);
    _respawnHeight = _configFile.Bind("Test", "RespawnHeightOffset", 1);
    _debug = _configFile.Bind("Test", "Debug", false);
    _forceUpdate = _configFile.Bind("Test", "DebugForceUpdatePositionAfterTeleport", false);
    _forceUpdateDelay = _configFile.Bind("Test", "DebugForceUpdatePositionDelay", 0f);

    SetConfigProp("DEBUG_ShouldNotRemoveTargetKey", _shouldNotRemove);
    SetConfigProp("DebugDisableFreezePlayerTeleportMechanics", _disableFreeze);
    SetConfigProp("DebugDisableDistancePortal", _disablePortal);
    SetConfigProp("LocationControlsTimeoutInMs", _timeoutMs);
    SetConfigProp("RespawnHeightOffset", _respawnHeight);
    SetConfigProp("Debug", _debug);
    SetConfigProp("DebugForceUpdatePositionAfterTeleport", _forceUpdate);
    SetConfigProp("DebugForceUpdatePositionDelay", _forceUpdateDelay);

    PlayerSpawnController.Timers.Clear();
    PlayerSpawnController.MoveToLogoutRoutine = null;
    PlayerSpawnController.MoveToSpawnRoutine = null;
    LocationController.WorldIdOverride = TestWorldUid;
    LocationController.ResetCachedValues();
    LoginAPIController.loginIntegrationsByPriority.Clear();
    ReferencePositionRetentionCore.ClearRetention();

    _savePlayerDataCalls = 0;
    _persistentIdReturn = 500;
    _bedIsMineReturn = true;
    _teleportToReturn = true;
    _teleportToLastDistant = false;
    _teleportToLastPos = Vector3.zero;
    _teleportToSawNullParent = false;
    _zoneLoadedReturn = true;
    _zonePokeCalls = 0;
    _lastRefPosition = Vector3.zero;
    _isDebugFlying = false;
    _toggleDebugFlyCalls = 0;
    _getZdoHandler = null;
    _findInstanceHandler = null;
    _serverAsyncResult = null;
    _zdoInts.Clear();

    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "Set", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(SetZdoIntPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "GetInt", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(GetZdoIntPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "RemoveInt", new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(RemoveZdoIntPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.SetPosition), new[] { typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(SetZdoPositionPrefix)));

    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.SavePlayerData)),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(SavePlayerDataPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.SetReferencePosition)),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(SetReferencePositionPrefix)));
    var isZoneLoadedSector = Array.Find(
      typeof(ZoneSystem).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic),
      m => m.Name == nameof(ZoneSystem.IsZoneLoaded) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType != typeof(Vector3));
    _harmony.Patch(
      isZoneLoadedSector,
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(IsZoneLoadedPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(GetPlayerNamePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(GetPlayerIdPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZoneSystem), "PokeLocalZone"),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(PokeLocalZonePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO)),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(GetZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(FindInstancePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.TeleportTo)),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(TeleportToPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), "IsDebugFlying"),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(IsDebugFlyingPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), "ToggleDebugFly"),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(ToggleDebugFlyPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Bed), "IsMine"),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(BedIsMinePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID)),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(GetOrCreatePersistentIdPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetZdoFromServerAsync)),
      prefix: new HarmonyMethod(typeof(DynamicPlayerSpawnControllerTests), nameof(GetZdoFromServerAsyncPrefix)));

    _controllerGo = new GameObject("PlayerSpawnController_DynamicTest");
    _controller = _controllerGo.AddComponent<PlayerSpawnController>();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(HarmonyId);

    DebugSafeTimer.DeltaTimeProvider = _prevDeltaTimeProvider;
    PlayerSpawnController.Timers.Clear();
    PlayerSpawnController.MoveToLogoutRoutine = null;
    PlayerSpawnController.MoveToSpawnRoutine = null;
    PlayerSpawnController.Instance = _prevInstance;

    SetLocalPlayer(_prevLocalPlayer);
    SetStaticField("m_instance", typeof(ZNet), _prevZNet);
    SetStaticField("s_instance", typeof(ZDOMan), _prevZdoMan);
    SetStaticField("s_instance", typeof(ZNetScene), _prevZNetScene);
    SetStaticField("s_instance", typeof(ZoneSystem), _prevZoneSystem);
    SetStaticField("<instance>k__BackingField", typeof(Game), _prevGame);
    _zdoInts.Clear();
    ZdoWatchController.Instance = _prevZdoWatch!;
    LocationController.WorldIdOverride = _prevWorldIdOverride;
    LocationController.ResetCachedValues();
    LoginAPIController.loginIntegrationsByPriority.Clear();
    LoginAPIController.loginIntegrationsByPriority.AddRange(_prevIntegrations);
    ReferencePositionRetentionCore.ClearRetention();

    SetConfigProp("DEBUG_ShouldNotRemoveTargetKey", _prevShouldNotRemove);
    SetConfigProp("DebugDisableFreezePlayerTeleportMechanics", _prevDisableFreeze);
    SetConfigProp("DebugDisableDistancePortal", _prevDisablePortal);
    SetConfigProp("LocationControlsTimeoutInMs", _prevTimeoutMs);
    SetConfigProp("RespawnHeightOffset", _prevRespawnHeight);
    SetConfigProp("Debug", _prevDebug);
    SetConfigProp("DebugForceUpdatePositionAfterTeleport", _prevForceUpdate);
    SetConfigProp("DebugForceUpdatePositionDelay", _prevForceUpdateDelay);

    _unity.Dispose();
    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { }
    }
  }

  // Harmony prefixes
  private static bool SavePlayerDataPrefix() { _savePlayerDataCalls++; return false; }
  private static bool GetPlayerNamePrefix(ref string __result) { __result = "TestPlayer"; return false; }
  private static bool GetPlayerIdPrefix(ref long __result) { __result = 12345L; return false; }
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
  private static bool SetZdoPositionPrefix(ZDO __instance, Vector3 pos)
  {
    ZdoPositionField.SetValue(__instance, pos);
    return false;
  }
  private static bool SetReferencePositionPrefix(Vector3 pos) { _lastRefPosition = pos; return false; }
  private static bool IsZoneLoadedPrefix(ref bool __result) { __result = _zoneLoadedReturn; return false; }
  private static bool PokeLocalZonePrefix() { _zonePokeCalls++; return false; }
  private static bool GetZdoPrefix(ZDOID id, ref ZDO? __result)
  {
    __result = _getZdoHandler != null ? _getZdoHandler(id) : null;
    return false;
  }
  private static bool FindInstancePrefix(ZDO zdo, ref ZNetView? __result)
  {
    __result = _findInstanceHandler != null ? _findInstanceHandler(zdo) : null;
    return false;
  }
  private static bool TeleportToPrefix(Player __instance, Vector3 pos, Quaternion rot, bool distantTeleport, ref bool __result)
  {
    _teleportToSawNullParent = __instance.transform.parent == null;
    _teleportToLastPos = pos;
    _teleportToLastDistant = distantTeleport;
    __result = _teleportToReturn;
    return false;
  }
  private static bool IsDebugFlyingPrefix(ref bool __result) { __result = _isDebugFlying; return false; }
  private static bool ToggleDebugFlyPrefix() { _toggleDebugFlyCalls++; return false; }
  private static bool BedIsMinePrefix(ref bool __result) { __result = _bedIsMineReturn; return false; }
  private static bool GetOrCreatePersistentIdPrefix(ZDO zdo, ref int __result)
  {
    __result = _persistentIdReturn;
    if (_persistentIdReturn != 0)
    {
      ZDOExtraData.Set(zdo.m_uid, global::ZdoWatcher.ZdoVarController.PersistentUidHash, _persistentIdReturn);
    }
    return false;
  }
  private static bool GetZdoFromServerAsyncPrefix(int persistentId, Action<ZDO?> onComplete, int timeoutInMs, ref IEnumerator __result)
  {
    __result = ImmediateCallback(_serverAsyncResult, onComplete);
    return false;
  }
  private static IEnumerator ImmediateCallback(ZDO? zdo, Action<ZDO?> onComplete)
  {
    yield return null;
    onComplete(zdo);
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

  private static void SetSpawnHost(PlayerSpawnController controller, IPlayerSpawnHost? host)
  {
    typeof(PlayerSpawnController)
      .GetField("_spawnHost", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(controller, host);
  }

  private static bool GetTeleporting(Player player)
  {
    return (bool)typeof(Player)
      .GetField("m_teleporting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .GetValue(player)!;
  }

  private static void SetTeleporting(Player player, bool value)
  {
    typeof(Player)
      .GetField("m_teleporting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(player, value);
  }

  private static Vector3 GetTeleportTargetPos(Player player)
  {
    return (Vector3)typeof(Player)
      .GetField("m_teleportTargetPos", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .GetValue(player)!;
  }

  private Player CreateTestPlayer(bool withBody = false, bool withZNetView = false, ZDO? playerZdo = null)
  {
    var go = new GameObject("Player_SpawnTest");
    go.SetActive(false);
    var player = go.AddComponent<Player>();
    player.m_customData = new Dictionary<string, string>();
    if (withBody)
    {
      var body = go.AddComponent<Rigidbody>();
      typeof(Character).GetField("m_body", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(player, body);
    }
    if (withZNetView)
    {
      var nview = CreateFakeNetView(go, playerZdo ?? CreateTestZdo(Vector3.zero));
      typeof(Character).GetField("m_nview", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(player, nview);
    }
    SetLocalPlayer(player);
    return player;
  }

  private ZNetView CreateFakeNetView(GameObject go, ZDO zdo)
  {
    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(nview, zdo);
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nview);
    return nview;
  }

  private ZNet CreateFakeZNet()
  {
    var go = new GameObject("ZNet_SpawnTest");
    go.SetActive(false);
    var znet = go.AddComponent<ZNet>();
    var world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
    typeof(World).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(world, TestWorldUid);
    typeof(ZNet).GetField("m_world", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(znet, world);
    SetStaticField("m_instance", typeof(ZNet), znet);
    return znet;
  }

  private Game CreateFakeGame()
  {
    var go = new GameObject("Game_SpawnTest");
    go.SetActive(false);
    var game = go.AddComponent<Game>();
    var profile = (PlayerProfile)RuntimeHelpers.GetUninitializedObject(typeof(PlayerProfile));
    typeof(Game).GetField("m_playerProfile", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(game, profile);
    SetStaticField("<instance>k__BackingField", typeof(Game), game);
    return game;
  }

  private ZdoWatchController CreateFakeZdoWatchController()
  {
    var go = new GameObject("ZdoWatchController_SpawnTest");
    go.SetActive(false);
    var ctrl = go.AddComponent<ZdoWatchController>();
    ZdoWatchController.Instance = ctrl;
    return ctrl;
  }

  private void SetupWorldSingletons()
  {
    CreateFakeZNet();
    CreateFakeGame();
    CreateFakeZdoWatchController();

    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    SetStaticField("s_instance", typeof(ZDOMan), zdoMan);

    var znetSceneGo = new GameObject("ZNetScene_SpawnTest");
    znetSceneGo.SetActive(false);
    var znetScene = znetSceneGo.AddComponent<ZNetScene>();
    SetStaticField("s_instance", typeof(ZNetScene), znetScene);

    var zoneSystemGo = new GameObject("ZoneSystem_SpawnTest");
    zoneSystemGo.SetActive(false);
    var zoneSystem = zoneSystemGo.AddComponent<ZoneSystem>();
    SetStaticField("s_instance", typeof(ZoneSystem), zoneSystem);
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

  private static Rigidbody GetBody(Player player)
  {
    return (Rigidbody)typeof(Character)
      .GetField("m_body", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .GetValue(player)!;
  }

  private static ZDO CreateTestZdo(Vector3 position, int persistentId = 0, int dynamicPointFlag = 1)
  {
    var uid = new ZDOID(888L, ++_nextZdoCounter);
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdoPositionField.SetValue(zdo, position);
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

  private static void DrainCoroutine(IEnumerator routine, Action? onStep = null, int maxSteps = 50)
  {
    var stack = new Stack<IEnumerator>();
    stack.Push(routine);
    var steps = 0;
    while (stack.Count > 0 && steps++ < maxSteps)
    {
      var current = stack.Peek();
      if (!current.MoveNext())
      {
        stack.Pop();
        continue;
      }

      onStep?.Invoke();
      if (current.Current is IEnumerator nested)
      {
        stack.Push(nested);
      }
    }
  }

  [Test]
  public void UnityPlayerSpawnHost_CoversNullAndValidPlayerOperations()
  {
    var host = new PlayerSpawnController.UnityPlayerSpawnHost();

    // Null player & null ZNet paths
    SetLocalPlayer(null);
    SetStaticField("m_instance", typeof(ZNet), null);
    Assert.That(host.HasPlayer, Is.False);
    Assert.That(host.PlayerPosition, Is.EqualTo(Vector3.zero));
    Assert.That(host.PlayerRotation, Is.EqualTo(Quaternion.identity));
    host.SetReferencePosition(new Vector3(1, 2, 3));
    host.UnparentPlayer();
    host.SetPlayerPhysicsPosition(Vector3.one, Quaternion.identity);
    host.SetPlayerZdoPosition(Vector3.one);
    host.ClearPlayerTeleporting();

    // Valid player with parent, kinematic body, and ZNetView
    CreateFakeZNet();
    var playerZdo = CreateTestZdo(Vector3.zero);
    var player = CreateTestPlayer(withBody: true, withZNetView: true, playerZdo: playerZdo);
    var parentGo = new GameObject("VehicleParent");
    player.transform.SetParent(parentGo.transform);
    player.transform.position = new Vector3(10f, 20f, 30f);
    player.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
    var body = GetBody(player);
    body.isKinematic = true;
    SetTeleporting(player, true);

    Assert.That(host.HasPlayer, Is.True);
    Assert.That(host.PlayerPosition, Is.EqualTo(player.transform.position));
    Assert.That(host.PlayerRotation, Is.EqualTo(player.transform.rotation));

    var targetPos = new Vector3(100f, 15f, -50f);
    var targetRot = Quaternion.Euler(0f, 90f, 0f);
    host.SetReferencePosition(targetPos);
    Assert.That(_lastRefPosition, Is.EqualTo(targetPos));

    host.UnparentPlayer();
    Assert.That(player.transform.parent == null, Is.True);

    host.SetPlayerPhysicsPosition(targetPos, targetRot);
    Assert.That(body.isKinematic, Is.False);
    Assert.That(player.transform.position, Is.EqualTo(targetPos));
    Assert.That(body.linearVelocity, Is.EqualTo(Vector3.zero));
    Assert.That(body.angularVelocity, Is.EqualTo(Vector3.zero));

    host.SetPlayerZdoPosition(targetPos);
    Assert.That(playerZdo.GetPosition(), Is.EqualTo(targetPos));

    host.ClearPlayerTeleporting();
    Assert.That(GetTeleporting(player), Is.False);
  }

  [Test]
  public void Lifecycle_AwakeSetupUpdateOnDisableOnDestroy_WorkCorrectly()
  {
    var player = CreateTestPlayer();
    player.m_customData["k1"] = "v1";

    // Disable the SetUp controller so only the new controller ticks static Timers
    _controllerGo.SetActive(false);
    var go = new GameObject("PSC_Lifecycle");
    var ctrl = go.AddComponent<PlayerSpawnController>();
    Assert.That(PlayerSpawnController.Instance, Is.SameAs(ctrl));
    Assert.That(ctrl.CanUpdateLogoutPoint, Is.True);
    Assert.That(ctrl.CanRemoveLogoutAfterSync, Is.True);

    // Update ticks active timers
    DebugSafeTimer.DeltaTimeProvider = () => 0.25f;
    var timer = DebugSafeTimer.StartNew(PlayerSpawnController.Timers);
    _unity.StepUpdate(0.25f);
    Assert.That(timer.ElapsedMilliseconds, Is.EqualTo(250f).Within(0.1f));

    // OnDisable and OnDestroy clean up
    go.SetActive(false);
    UnityEngine.Object.Destroy(go);
    Assert.That(ctrl.IsTeleportingToDynamicLocation, Is.False);
  }

  [Test]
  public void DebugMoveTo_DispatchesSpawnLogoutAndThrowsOnInvalid()
  {
    SetupWorldSingletons();
    CreateTestPlayer();

    _controller.DEBUG_MoveTo(LocationVariation.Spawn);
    Assert.That(_controller.CanUpdateLogoutPoint, Is.True);
    Assert.That(_controller.CanRemoveLogoutAfterSync, Is.False);

    _controller.DEBUG_MoveTo(LocationVariation.Logout);
    Assert.That(_controller.CanRemoveLogoutAfterSync, Is.False);

    Assert.Throws<ArgumentOutOfRangeException>(() => _controller.DEBUG_MoveTo((LocationVariation)42));
  }

  [Test]
  public void OnMovePlayerToZdoComplete_RecoversOnFailure_AndSkipsRecoveryOnSuccess()
  {
    var mockHost = Substitute.For<IPlayerSpawnHost>();
    mockHost.HasPlayer.Returns(true);
    mockHost.PlayerPosition.Returns(new Vector3(5f, 6f, 7f));
    SetSpawnHost(_controller, mockHost);

    _controller.OnMovePlayerToZdoComplete(success: true);
    mockHost.DidNotReceive().ClearPlayerTeleporting();

    _controller.OnMovePlayerToZdoComplete(success: false, errorMessage: "failed");
    mockHost.Received(1).ClearPlayerTeleporting();
    mockHost.Received(1).SetReferencePosition(new Vector3(5f, 6f, 7f));
    mockHost.Received(1).SetPlayerZdoPosition(new Vector3(5f, 6f, 7f));
  }

  [Test]
  public void PersistAndRemoveDynamicPoint_HandleWatcherNullZeroIdAndDebugFlag()
  {
    SetupWorldSingletons();
    var player = CreateTestPlayer();
    var zdo = CreateTestZdo(Vector3.zero, persistentId: 0, dynamicPointFlag: 0);

    // Watcher null -> false
    ZdoWatchController.Instance = null!;
    Assert.That(_controller.PersistDynamicPoint(zdo, LocationVariation.Spawn, out var id0), Is.False);
    Assert.That(id0, Is.EqualTo(0));

    // Watcher present, returns 0 for Spawn -> removes dynamic point & returns false
    CreateFakeZdoWatchController();
    _persistentIdReturn = 0;
    Assert.That(_controller.PersistDynamicPoint(zdo, LocationVariation.Spawn, out var idSpawnZero), Is.False);
    Assert.That(idSpawnZero, Is.EqualTo(0));

    // Watcher present, returns 0 for Logout -> returns false
    Assert.That(_controller.PersistDynamicPoint(zdo, LocationVariation.Logout, out var idLogoutZero), Is.False);

    // Watcher returns non-zero -> sets DynamicLocationsPoint = 1
    _persistentIdReturn = 321;
    Assert.That(_controller.PersistDynamicPoint(zdo, LocationVariation.Spawn, out var idValid), Is.True);
    Assert.That(idValid, Is.EqualTo(321));
    Assert.That(zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));

#if DEBUG
    // RemoveDynamicPoint with DEBUG_ShouldNotRemoveTargetKey = true keeps flag
    _shouldNotRemove.Value = true;
    _controller.RemoveDynamicPoint(zdo, LocationVariation.Spawn);
    Assert.That(zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));
#endif

    // RemoveDynamicPoint with DEBUG_ShouldNotRemoveTargetKey = false removes flag
    _shouldNotRemove.Value = false;
    _controller.RemoveDynamicPoint(zdo, LocationVariation.Spawn);
    Assert.That(zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(0));
  }

  [Test]
  public void SyncBedSpawnPoint_ChecksPlayerOwnershipAndPersistsOffset()
  {
    SetupWorldSingletons();
    var bedGo = new GameObject("Bed_Test");
    bedGo.SetActive(false);
    var bed = bedGo.AddComponent<Bed>();
    bedGo.transform.position = new Vector3(10f, 5f, 20f);
    bedGo.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
    var spawnPointGo = new GameObject("spawn_point");
    spawnPointGo.transform.SetParent(bedGo.transform, false);
    spawnPointGo.transform.localPosition = new Vector3(1.5f, 0.5f, -2f);
    bed.m_spawnPoint = spawnPointGo.transform;
    var zdo = CreateTestZdo(bedGo.transform.position, persistentId: 707, dynamicPointFlag: 0);

    // Null player -> false
    SetLocalPlayer(null);
    Assert.That(_controller.SyncBedSpawnPoint(zdo, bed), Is.False);

    // Not my bed -> false
    var player = CreateTestPlayer();
    player.transform.position = new Vector3(8f, 5f, 18f);
    _bedIsMineReturn = false;
    Assert.That(_controller.SyncBedSpawnPoint(zdo, bed), Is.False);

    // My bed -> persists bed-local spawn point offset that round-trips cleanly after moving/rotating (#395)
    _bedIsMineReturn = true;
    _persistentIdReturn = 707;
    zdo.Set(ZdoVarKeys.DynamicLocationsPoint, 1);
    Assert.That(_controller.SyncBedSpawnPoint(zdo, bed), Is.True);
    Assert.That(LocationController.GetZdoFromStore(LocationVariation.Spawn, player), Is.EqualTo(707));
    var storedOffset = LocationController.GetOffset(LocationVariation.Spawn, player);
    Assert.That(storedOffset.x, Is.EqualTo(1.5f).Within(1e-4f));
    Assert.That(storedOffset.y, Is.EqualTo(0.5f).Within(1e-4f));
    Assert.That(storedOffset.z, Is.EqualTo(-2f).Within(1e-4f));

    // Verify round-trip matches moved/rotated bed world spawn point
    bedGo.transform.position = new Vector3(-40f, 12f, 80f);
    bedGo.transform.rotation = Quaternion.Euler(0f, -60f, 0f);
    var respawnPos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
      bedGo.transform.position,
      bedGo.transform.rotation,
      storedOffset,
      heightOffset: 0f);
    var expectedSpawn = bed.GetSpawnPoint();
    Assert.That(respawnPos.x, Is.EqualTo(expectedSpawn.x).Within(1e-4f));
    Assert.That(respawnPos.y, Is.EqualTo(expectedSpawn.y).Within(1e-4f));
    Assert.That(respawnPos.z, Is.EqualTo(expectedSpawn.z).Within(1e-4f));
  }

  [Test]
  public void SyncLogoutPoint_CoversGuardsRemovalDuplicateAndParentedOffset()
  {
    SetupWorldSingletons();
    var zdo = CreateTestZdo(new Vector3(1, 2, 3), persistentId: 0, dynamicPointFlag: 0);

    // Null ZNet -> false
    SetStaticField("m_instance", typeof(ZNet), null);
    Assert.That(_controller.SyncLogoutPoint(zdo), Is.False);

    CreateFakeZNet();
    // Null ZDO without shouldRemove -> false
    Assert.That(_controller.SyncLogoutPoint(null, shouldRemove: false), Is.False);

    // shouldRemove = true -> removes & saves
    var player = CreateTestPlayer();
    Assert.That(_controller.SyncLogoutPoint(zdo, shouldRemove: true), Is.True);
    Assert.That(_savePlayerDataCalls, Is.GreaterThanOrEqualTo(1));

    // Persist fails -> false
    _persistentIdReturn = 0;
    Assert.That(_controller.SyncLogoutPoint(zdo, shouldRemove: false), Is.False);

    // Valid persist with parented player (localPosition != position) -> saves offset & ZDO
    _persistentIdReturn = 808;
    var parentGo = new GameObject("ShipRoot");
    parentGo.transform.position = new Vector3(100f, 10f, 200f);
    player.transform.SetParent(parentGo.transform);
    player.transform.localPosition = new Vector3(1f, 2f, 3f);

    Assert.That(_controller.SyncLogoutPoint(zdo, shouldRemove: false), Is.True);
    Assert.That(LocationController.GetZdoFromStore(LocationVariation.Logout, player), Is.EqualTo(808));
    Assert.That(LocationController.GetOffset(LocationVariation.Logout, player), Is.EqualTo(new Vector3(1f, 2f, 3f)));

    // Calling again with same stored persistent ID -> returns false (duplicate skipped)
    Assert.That(_controller.SyncLogoutPoint(zdo, shouldRemove: false), Is.False);

    // Null player after persist -> returns false
    SetLocalPlayer(null);
    _persistentIdReturn = 809;
    Assert.That(_controller.SyncLogoutPoint(zdo, shouldRemove: false), Is.False);
  }

  [Test]
  public void DynamicTeleport_GuardsNullPlayer_UnparentsAndRespectsPortalConfig()
  {
    SetLocalPlayer(null);
    Assert.That(_controller.DynamicTeleport(Vector3.one, Quaternion.identity), Is.False);

    var player = CreateTestPlayer();
    var parentGo = new GameObject("ParentShip");
    player.transform.SetParent(parentGo.transform);
    SetTeleporting(player, true);

    _disablePortal.Value = false;
    _teleportToReturn = true;
    var target = new Vector3(50f, 12f, -30f);

    Assert.That(_controller.DynamicTeleport(target, Quaternion.identity), Is.True);
    Assert.That(_teleportToSawNullParent, Is.True);
    Assert.That(player.transform.parent == null, Is.True);
    Assert.That(_teleportToLastPos, Is.EqualTo(target));
    Assert.That(_teleportToLastDistant, Is.True);
    Assert.That(GetTeleporting(player), Is.False);

    _disablePortal.Value = true;
    _controller.DynamicTeleport(target, Quaternion.identity);
    Assert.That(_teleportToLastDistant, Is.False);
  }

  [Test]
  public void RetentionHelpers_TimersAndCanFreezePlayer_BehaveAsExpected()
  {
    // Retention duration with small timeout -> clamped to default
    _timeoutMs.Value = 2000;
    Assert.That(PlayerSpawnController.GetRetentionDurationSeconds(),
      Is.EqualTo(ReferencePositionRetentionCore.DefaultRetentionDurationSeconds));

    // Retention duration with large timeout -> timeoutSeconds + 5f
    _timeoutMs.Value = 30000;
    Assert.That(PlayerSpawnController.GetRetentionDurationSeconds(), Is.EqualTo(35f));

    // Retention duration with null config -> default + 5f
    SetConfigProp("LocationControlsTimeoutInMs", null);
    Assert.That(PlayerSpawnController.GetRetentionDurationSeconds(),
      Is.EqualTo(ReferencePositionRetentionCore.DefaultRetentionDurationSeconds + 5f));
    SetConfigProp("LocationControlsTimeoutInMs", _timeoutMs);

    // HasExpiredTimer(Stopwatch)
    _timeoutMs.Value = 2000;
    var sw = new Stopwatch();
    Assert.That(PlayerSpawnController.HasExpiredTimer(sw, 1000), Is.False);
    Assert.That(PlayerSpawnController.HasExpiredTimer(sw, 1500), Is.False);

    // HasExpiredTimer(DebugSafeTimer)
    DebugSafeTimer.DeltaTimeProvider = () => 1.5f;
    var safeTimer = DebugSafeTimer.StartNew(PlayerSpawnController.Timers);
    _unity.StepUpdate(1.5f); // 1500ms
    Assert.That(PlayerSpawnController.HasExpiredTimer(safeTimer, 1000), Is.False); // uses 2000ms config
    Assert.That(PlayerSpawnController.HasExpiredTimer(safeTimer, 1200), Is.True);  // uses 1200ms arg

    // CanFreezePlayer
    _disableFreeze.Value = false;
    Assert.That(_controller.CanFreezePlayer(true), Is.True);
    Assert.That(_controller.CanFreezePlayer(false), Is.False);
    _disableFreeze.Value = true;
    Assert.That(_controller.CanFreezePlayer(true), Is.False);
  }

  [Test]
  public void ForceSyncPlayerToLiveTarget_GuardsNonFinite_AndSyncsTeleportingPlayerAndZone()
  {
    SetupWorldSingletons();
    var player = CreateTestPlayer(withBody: true, withZNetView: true);
    SetTeleporting(player, true);

    // Non-finite position is ignored
    _controller.ForceSyncPlayerToLiveTarget(Vector3.zero, new ZDOID(1, 2), new Vector3(float.NaN, 0, 0), Quaternion.identity);
    Assert.That(_zonePokeCalls, Is.EqualTo(0));

    // Finite position updates teleport target, body, transform, retention, and pokes zone
    var targetPos = new Vector3(120f, 30f, -60f);
    var targetRot = Quaternion.Euler(0f, 90f, 0f);
    _controller.ForceSyncPlayerToLiveTarget(new Vector3(1, 2, 3), new ZDOID(1, 2), targetPos, targetRot, syncTransform: true);

    Assert.That(GetTeleportTargetPos(player), Is.EqualTo(targetPos));
    Assert.That(player.transform.position, Is.EqualTo(targetPos));
    Assert.That(_zonePokeCalls, Is.EqualTo(1));
    Assert.That(ReferencePositionRetentionCore.IsRetaining, Is.True);
  }

  [Test]
  public void FindDynamicZdo_AndUpdateLocation_LogoutAndSpawnPaths()
  {
    SetupWorldSingletons();
    var player = CreateTestPlayer(withBody: true, withZNetView: true);
    var targetZdo = CreateTestZdo(new Vector3(40f, 10f, 50f), persistentId: 901, dynamicPointFlag: 1);
    _serverAsyncResult = targetZdo;
    _getZdoHandler = id => id == targetZdo.m_uid ? targetZdo : null;

    var targetGo = new GameObject("TargetShip");
    targetGo.transform.position = new Vector3(40f, 10f, 50f);
    var targetNetView = CreateFakeNetView(targetGo, targetZdo);
    _findInstanceHandler = z => z == targetZdo ? targetNetView : null;

    // 1. MovePlayerToSpawnPoint returns null when no spawn key stored
    Assert.That(_controller.MovePlayerToSpawnPoint(), Is.Null);

    // 2. FindDynamicZdo with shouldAdjustReferencePoint = true
    player.m_customData[LocationController.GetLogoutZdoKey()] = "901";
    ZDO? found = null;
    DrainCoroutine(_controller.FindDynamicZdo(LocationVariation.Logout, z => found = z, shouldAdjustReferencePoint: true));
    Assert.That(found, Is.SameAs(targetZdo));
    Assert.That(ReferencePositionRetentionCore.IsRetaining, Is.True);

    // 3. MovePlayerToLogoutPoint runs integration and removes logout key
    var integration = new StubLoginIntegration("test.stub.logout", "Ship");
    LoginAPIController.loginIntegrationsByPriority.Add(integration);
    _controller.CanRemoveLogoutAfterSync = true;
    _shouldNotRemove.Value = false;

    _controller.MovePlayerToLogoutPoint();
    for (var i = 0; i < 6; i++)
    {
      _unity.StepFixedUpdate();
      _unity.StepUpdate(0.05f);
    }

    Assert.That(integration.CallCount, Is.EqualTo(1));
    Assert.That(player.m_customData.ContainsKey(LocationController.GetLogoutZdoKey()), Is.False);
    Assert.That(PlayerSpawnController.MoveToLogoutRoutine, Is.Null);

    // 4. MovePlayerToLogoutPoint when ZDO resolves to null aborts cleanly
    player.m_customData[LocationController.GetLogoutZdoKey()] = "901";
    _serverAsyncResult = null;
    _controller.MovePlayerToLogoutPoint();
    for (var i = 0; i < 6; i++)
    {
      _unity.StepUpdate(0.05f);
    }
    Assert.That(PlayerSpawnController.MoveToLogoutRoutine, Is.Null);

    // 5. MovePlayerToSpawnPoint starts routine and returns existing while running
    player.m_customData[LocationController.GetSpawnZdoKey()] = "901";
    _serverAsyncResult = targetZdo;
    _zoneLoadedReturn = false; // keep UpdateLocation running for 1 tick
    var routine = _controller.MovePlayerToSpawnPoint();
    Assert.That(routine, Is.Not.Null);
    var secondCall = _controller.MovePlayerToSpawnPoint();
    Assert.That(secondCall, Is.SameAs(routine));

    // Allow zone to load and finish
    _zoneLoadedReturn = true;
    for (var i = 0; i < 12; i++)
    {
      _unity.StepFixedUpdate();
      _unity.StepUpdate(0.05f);
    }
    Assert.That(PlayerSpawnController.MoveToSpawnRoutine, Is.Null);
  }

  [Test]
  public void MovePlayerToZdo_GuardsNullInputs_MissingZdo_FailedTeleport_AndZoneTimeoutRegression()
  {
    SetupWorldSingletons();
    var player = CreateTestPlayer(withBody: true, withZNetView: true);
    var targetZdo = CreateTestZdo(new Vector3(20f, 5f, 30f), persistentId: 902, dynamicPointFlag: 1);

    // 1. Null ZDO exits immediately
    DrainCoroutine(_controller.MovePlayerToZdo(null, null));
    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);

    // 2. ZDO disappears during zone-load loop
    _zoneLoadedReturn = false;
    _getZdoHandler = _ => null;
    DrainCoroutine(_controller.MovePlayerToZdo(targetZdo, null));
    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);

    // 3. Regression test: zone never loads -> timer registered in Timers MUST expire instead of hanging forever
    _timeoutMs.Value = 1500;
    _getZdoHandler = id => id == targetZdo.m_uid ? targetZdo : null;
    _zoneLoadedReturn = false;
    DebugSafeTimer.DeltaTimeProvider = () => 0.6f; // 600ms per tick -> exceeds 1500ms on tick 3

    var steps = 0;
    DrainCoroutine(_controller.MovePlayerToZdo(targetZdo, null), onStep: () =>
    {
      steps++;
      _unity.StepUpdate(0.6f);
    }, maxSteps: 20);
    Assert.That(steps, Is.LessThan(10), "MovePlayerToZdo must time out via Timers when zone never loads");
    Assert.That(PlayerSpawnController.Timers, Is.Empty);

    // 4. TeleportTo returns false -> exits with failure after zone loads
    _zoneLoadedReturn = true;
    _teleportToReturn = false;
    DrainCoroutine(_controller.MovePlayerToZdo(targetZdo, null));
    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);
  }

  [Test]
  public void MovePlayerToZdo_FullHappyPaths_FreezeDebugFlyDelayKeepFrozenAndNetViewTimeout()
  {
    SetupWorldSingletons();
    var player = CreateTestPlayer(withBody: true, withZNetView: true);
    var targetZdo = CreateTestZdo(new Vector3(60f, 15f, -40f), persistentId: 903, dynamicPointFlag: 1);
    var targetGo = new GameObject("TargetBed");
    targetGo.transform.position = new Vector3(62f, 15f, -38f);
    var targetNetView = CreateFakeNetView(targetGo, targetZdo);

    _debug.Value = true;
    _timeoutMs.Value = 2000;
    _zoneLoadedReturn = true;
    _teleportToReturn = true;
    _isDebugFlying = true;
    typeof(Character).GetField("m_debugFly", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(player, true);
    _forceUpdate.Value = true;
    _forceUpdateDelay.Value = 0.05f;
    DebugSafeTimer.DeltaTimeProvider = () => 0.05f;

    // Simulate 1 teleporting frame, then 2 frames before NetView appears (1 with liveZdo != null, 1 with liveZdo == null)
    var teleportChecks = 0;
    var findCalls = 0;
    _getZdoHandler = id =>
    {
      if (findCalls == 1) return null; // exercise else branch in NetView wait loop
      return id == targetZdo.m_uid ? targetZdo : null;
    };
    _findInstanceHandler = z =>
    {
      findCalls++;
      return findCalls >= 4 ? targetNetView : null;
    };

    var body = GetBody(player);
    SetTeleporting(player, true);
    DrainCoroutine(_controller.MovePlayerToZdo(targetZdo, new Vector3(1f, 0f, 0f), freezePlayerOnTeleport: true, shouldKeepPlayerFrozen: false),
      onStep: () =>
      {
        teleportChecks++;
        if (teleportChecks >= 2)
        {
          SetTeleporting(player, false);
        }
        _unity.StepUpdate(0.05f);
      }, maxSteps: 30);

    Assert.That(_toggleDebugFlyCalls, Is.EqualTo(2));
    Assert.That(GetTeleporting(player), Is.False);
    Assert.That(body.isKinematic, Is.False);

    // Path 2: shouldKeepPlayerFrozen = true with non-zero offset
    _forceUpdateDelay.Value = 0f;
    _getZdoHandler = id => id == targetZdo.m_uid ? targetZdo : null;
    _findInstanceHandler = z => targetNetView;
    DrainCoroutine(_controller.MovePlayerToZdo(targetZdo, new Vector3(0f, 2f, 0f), freezePlayerOnTeleport: true, shouldKeepPlayerFrozen: true));
    Assert.That(body.isKinematic, Is.True);
    Assert.That(GetTeleporting(player), Is.False);

    // Path 3: DebugForceUpdatePositionAfterTeleport = false and zero offset -> else branch
    _forceUpdate.Value = false;
    DrainCoroutine(_controller.MovePlayerToZdo(targetZdo, Vector3.zero, freezePlayerOnTeleport: false, shouldKeepPlayerFrozen: false));
    Assert.That(GetTeleporting(player), Is.False);

    // Path 4: Timeout waiting for NetView instance
    _findInstanceHandler = _ => null;
    DebugSafeTimer.DeltaTimeProvider = () => 0.8f;
    var timeoutSteps = 0;
    DrainCoroutine(_controller.MovePlayerToZdo(targetZdo, null), onStep: () =>
    {
      timeoutSteps++;
      _unity.StepUpdate(0.8f);
    }, maxSteps: 20);
    Assert.That(timeoutSteps, Is.LessThan(10));
    Assert.That(PlayerSpawnController.Timers, Is.Empty);
  }
}
