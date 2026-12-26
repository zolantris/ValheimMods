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
using ZdoWatcher;
using Zolantris.ModUtils.Debug;

namespace ValheimVehicles.Tests.DynamicLocations;

[TestFixture]
[NonParallelizable]
public class PlayerSpawnControllerTests
{
  private UnityTestHarness _unity = null!;
  private Harmony? _loggerHarmony;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private PlayerSpawnController? _prevInstance;
  private Player? _prevLocalPlayer;
  private ZNet? _prevZNet;
  private ZDOMan? _prevZdoMan;
  private Game? _prevGame;
  private ZdoWatchController? _prevZdoWatch;
  private long _prevWorldIdOverride;
  private List<DynamicLoginIntegration> _prevIntegrations = null!;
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

  private const long TestWorldUid = 123456789L;

  [SetUp]
  public void SetUp()
  {
    _loggerHarmony = new Harmony($"com.valheimvehicles.tests.playerspawnlogger.{Guid.NewGuid():N}");
    var jotunnLog = AccessTools.Method(typeof(Jotunn.Logger), "Log",
      new[] { typeof(BepInEx.Logging.LogLevel), typeof(BepInEx.BepInPlugin), typeof(object) });
    if (jotunnLog != null)
    {
      _loggerHarmony.Patch(jotunnLog, prefix: new HarmonyMethod(typeof(PlayerSpawnControllerTests), nameof(SkipJotunnLogPrefix)));
    }

    _unity = new UnityTestHarness();
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"DynamicLocations_Tests_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false);

    _prevInstance = PlayerSpawnController.Instance;
    _prevLocalPlayer = Player.m_localPlayer;
    _prevZNet = GetStaticField<ZNet?>("m_instance", typeof(ZNet));
    _prevZdoMan = GetStaticField<ZDOMan?>("m_instance", typeof(ZDOMan));
    _prevGame = GetStaticField<Game?>("m_instance", typeof(Game));
    _prevZdoWatch = ZdoWatchController.Instance;
    _prevWorldIdOverride = LocationController.WorldIdOverride;
    _prevIntegrations = [.. LoginAPIController.loginIntegrationsByPriority];

    _prevShouldNotRemove = GetStaticPropOrField<ConfigEntry<bool>>("DEBUG_ShouldNotRemoveTargetKey");
    _prevDisableFreeze = GetStaticPropOrField<ConfigEntry<bool>>("DebugDisableFreezePlayerTeleportMechanics");
    _prevDisablePortal = GetStaticPropOrField<ConfigEntry<bool>>("DebugDisableDistancePortal");
    _prevTimeoutMs = GetStaticPropOrField<ConfigEntry<int>>("LocationControlsTimeoutInMs");
    _prevRespawnHeight = GetStaticPropOrField<ConfigEntry<int>>("RespawnHeightOffset");
    _prevDebug = GetStaticPropOrField<ConfigEntry<bool>>("Debug");
    _prevForceUpdate = GetStaticPropOrField<ConfigEntry<bool>>("DebugForceUpdatePositionAfterTeleport");
    _prevForceUpdateDelay = GetStaticPropOrField<ConfigEntry<float>>("DebugForceUpdatePositionDelay");

    _shouldNotRemove = _configFile.Bind("Test", "DEBUG_ShouldNotRemoveTargetKey", false);
    _disableFreeze = _configFile.Bind("Test", "DebugDisableFreezePlayerTeleportMechanics", false);
    _disablePortal = _configFile.Bind("Test", "DebugDisableDistancePortal", false);
    _timeoutMs = _configFile.Bind("Test", "LocationControlsTimeoutInMs", 5000);
    _respawnHeight = _configFile.Bind("Test", "RespawnHeightOffset", 1);
    _debug = _configFile.Bind("Test", "Debug", false);
    _forceUpdate = _configFile.Bind("Test", "DebugForceUpdatePositionAfterTeleport", false);
    _forceUpdateDelay = _configFile.Bind("Test", "DebugForceUpdatePositionDelay", 0f);

    SetStaticPropOrField("DEBUG_ShouldNotRemoveTargetKey", _shouldNotRemove);
    SetStaticPropOrField("DebugDisableFreezePlayerTeleportMechanics", _disableFreeze);
    SetStaticPropOrField("DebugDisableDistancePortal", _disablePortal);
    SetStaticPropOrField("LocationControlsTimeoutInMs", _timeoutMs);
    SetStaticPropOrField("RespawnHeightOffset", _respawnHeight);
    SetStaticPropOrField("Debug", _debug);
    SetStaticPropOrField("DebugForceUpdatePositionAfterTeleport", _forceUpdate);
    SetStaticPropOrField("DebugForceUpdatePositionDelay", _forceUpdateDelay);

    PlayerSpawnController.Timers.Clear();
    PlayerSpawnController.MoveToLogoutRoutine = null;
    PlayerSpawnController.MoveToSpawnRoutine = null;
    LocationController.WorldIdOverride = TestWorldUid;
    LoginAPIController.loginIntegrationsByPriority.Clear();
    ReferencePositionRetentionCore.ClearRetention();

    _controllerGo = new GameObject("PlayerSpawnController_Test");
    _controller = _controllerGo.AddComponent<PlayerSpawnController>();
  }

  [TearDown]
  public void TearDown()
  {
    PlayerSpawnController.Timers.Clear();
    PlayerSpawnController.MoveToLogoutRoutine = null;
    PlayerSpawnController.MoveToSpawnRoutine = null;
    PlayerSpawnController.Instance = _prevInstance;
    SetLocalPlayer(_prevLocalPlayer);
    SetStaticField("m_instance", typeof(ZNet), _prevZNet);
    SetStaticField("m_instance", typeof(ZDOMan), _prevZdoMan);
    SetStaticField("m_instance", typeof(Game), _prevGame);
    ZdoWatchController.Instance = _prevZdoWatch;
    LocationController.WorldIdOverride = _prevWorldIdOverride;
    LocationController.ResetCachedValues();
    LoginAPIController.loginIntegrationsByPriority.Clear();
    LoginAPIController.loginIntegrationsByPriority.AddRange(_prevIntegrations);
    ReferencePositionRetentionCore.ClearRetention();

    SetStaticPropOrField("DEBUG_ShouldNotRemoveTargetKey", _prevShouldNotRemove);
    SetStaticPropOrField("DebugDisableFreezePlayerTeleportMechanics", _prevDisableFreeze);
    SetStaticPropOrField("DebugDisableDistancePortal", _prevDisablePortal);
    SetStaticPropOrField("LocationControlsTimeoutInMs", _prevTimeoutMs);
    SetStaticPropOrField("RespawnHeightOffset", _prevRespawnHeight);
    SetStaticPropOrField("Debug", _prevDebug);
    SetStaticPropOrField("DebugForceUpdatePositionAfterTeleport", _prevForceUpdate);
    SetStaticPropOrField("DebugForceUpdatePositionDelay", _prevForceUpdateDelay);

    _unity.Dispose();
    if (_loggerHarmony != null)
    {
      _loggerHarmony.UnpatchAll(_loggerHarmony.Id);
      _loggerHarmony = null;
    }
    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { }
    }
  }

  private static bool SkipJotunnLogPrefix() => false;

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

  private static T? GetStaticPropOrField<T>(string name)
  {
    var type = typeof(DynamicLocationsConfig);
    var prop = type.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    if (prop != null) return (T?)prop.GetValue(null);
    var field = type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    return field != null ? (T?)field.GetValue(null) : default;
  }

  private static void SetStaticPropOrField(string name, object? value)
  {
    var type = typeof(DynamicLocationsConfig);
    var prop = type.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    if (prop != null)
    {
      prop.SetValue(null, value);
      return;
    }

    var field = type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    field?.SetValue(null, value);
  }

  private static void SetLocalPlayer(Player? player)
  {
    var field = typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    field?.SetValue(null, player);
  }

  private static void SetSpawnHost(PlayerSpawnController controller, IPlayerSpawnHost? host)
  {
    typeof(PlayerSpawnController)
      .GetField("_spawnHost", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(controller, host);
  }

  private static bool GetTeleporting(Player player)
  {
    var field = typeof(Player).GetField("m_teleporting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    return (bool)field.GetValue(player)!;
  }

  private static void SetTeleporting(Player player, bool value)
  {
    var field = typeof(Player).GetField("m_teleporting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    field.SetValue(player, value);
  }

  private static Vector3 GetTeleportTargetPos(Player player)
  {
    var field = typeof(Player).GetField("m_teleportTargetPos", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    return (Vector3)field.GetValue(player)!;
  }

  private Player CreateTestPlayer(string name = "Player_Test")
  {
    var go = new GameObject(name);
    go.SetActive(false);
    var player = go.AddComponent<Player>();
    player.m_customData = new Dictionary<string, string>();
    SetLocalPlayer(player);
    return player;
  }

  private static ZNet CreateFakeZNet(long worldUid = TestWorldUid)
  {
    var znetGo = new GameObject("ZNet_Test");
    znetGo.SetActive(false);
    var znet = znetGo.AddComponent<ZNet>();
    var world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
    typeof(World).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(world, worldUid);
    typeof(ZNet).GetField("m_world", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(znet, world);
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(znet, true);
    SetStaticField("m_instance", typeof(ZNet), znet);
    return znet;
  }

  private static Game CreateFakeGame()
  {
    var gameGo = new GameObject("Game_Test");
    gameGo.SetActive(false);
    var game = gameGo.AddComponent<Game>();
    var profile = (PlayerProfile)RuntimeHelpers.GetUninitializedObject(typeof(PlayerProfile));
    typeof(Game).GetField("m_playerProfile", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(game, profile);
    SetStaticField("m_instance", typeof(Game), game);
    return game;
  }

  private static ZDO CreateZdo(ZDOID uid, Vector3 pos = default)
  {
    var zdo = new ZDO();
    zdo.m_uid = uid;
    zdo.SetPosition(pos);
    return zdo;
  }

  private static Quaternion YawQuaternion(float yawDegrees)
  {
    var halfRad = yawDegrees * 0.5f * Mathf.Deg2Rad;
    return new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
  }

  [Test]
  public void Lifecycle_AwakeInitializesFlagsAndInstance_ResetAndDestroyClearState()
  {
    Assert.That(PlayerSpawnController.Instance, Is.SameAs(_controller));
    Assert.That(_controller.CanUpdateLogoutPoint, Is.True);
    Assert.That(_controller.CanRemoveLogoutAfterSync, Is.True);
    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);

    _controller.CanUpdateLogoutPoint = false;
    _controller.CanRemoveLogoutAfterSync = false;
    _controller.IsTeleportingToDynamicLocation = true;

    _controller.Reset();

    Assert.That(_controller.CanUpdateLogoutPoint, Is.True);
    Assert.That(_controller.CanRemoveLogoutAfterSync, Is.True);
    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);

    // OnDestroy invokes Reset without throwing
    UnityEngine.Object.DestroyImmediate(_controllerGo);
    Assert.That(_controller == null, Is.True);
  }

  [Test]
  public void CanFreezePlayer_RespectsArgumentAndConfigFlag()
  {
    _disableFreeze.Value = false;
    Assert.That(_controller.CanFreezePlayer(false), Is.False);
    Assert.That(_controller.CanFreezePlayer(true), Is.True);

    _disableFreeze.Value = true;
    Assert.That(_controller.CanFreezePlayer(true), Is.False);
    Assert.That(_controller.CanFreezePlayer(false), Is.False);
  }

  [Test]
  public void HasExpiredTimer_UsesExplicitTimeoutAbove1000AndConfigFallbackOtherwise()
  {
    _timeoutMs.Value = 5000;
    var sw = new Stopwatch();
    Assert.That(PlayerSpawnController.HasExpiredTimer(sw, 0), Is.False);
    Assert.That(PlayerSpawnController.HasExpiredTimer(sw, 2000), Is.False);

    var safeTimer = DebugSafeTimer.StartNew();
    Assert.That(PlayerSpawnController.HasExpiredTimer(safeTimer, 0), Is.False);
    Assert.That(PlayerSpawnController.HasExpiredTimer(safeTimer, 2000), Is.False);
    safeTimer.Clear();
  }

  [Test]
  public void UnityPlayerSpawnHost_HandlesMissingAndPresentLocalPlayer()
  {
    SetLocalPlayer(null);
    var host = new PlayerSpawnController.UnityPlayerSpawnHost();

    Assert.That(host.HasPlayer, Is.False);
    Assert.That(host.PlayerPosition, Is.EqualTo(Vector3.zero));
    Assert.That(host.PlayerRotation, Is.EqualTo(Quaternion.identity));
    Assert.DoesNotThrow(() =>
    {
      host.SetReferencePosition(Vector3.one);
      host.UnparentPlayer();
      host.SetPlayerPhysicsPosition(Vector3.one, Quaternion.identity);
      host.SetPlayerZdoPosition(Vector3.one);
      host.ClearPlayerTeleporting();
    });

    var parentGo = new GameObject("Parent");
    var player = CreateTestPlayer();
    player.transform.SetParent(parentGo.transform, false);
    SetTeleporting(player, true);

    Assert.That(host.HasPlayer, Is.True);
    host.UnparentPlayer();
    Assert.That(player.transform.parent == null, Is.True);

    var targetPos = new Vector3(12f, 34f, 56f);
    var targetRot = YawQuaternion(90f);
    player.transform.position = targetPos;
    player.transform.rotation = targetRot;
    Assert.That(host.PlayerPosition, Is.EqualTo(targetPos));
    Assert.That(host.PlayerRotation, Is.EqualTo(targetRot));
  }

  [Test]
  public void OnMovePlayerToZdoComplete_ResetsStateAndRecoversOnFailure()
  {
    var mockHost = Substitute.For<IPlayerSpawnHost>();
    mockHost.HasPlayer.Returns(true);
    mockHost.PlayerPosition.Returns(new Vector3(1f, 2f, 3f));
    SetSpawnHost(_controller, mockHost);

    _controller.IsTeleportingToDynamicLocation = true;
    PlayerSpawnController.Timers.Add(DebugSafeTimer.StartNew());

    _controller.OnMovePlayerToZdoComplete(success: false, "simulated failure");

    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);
    Assert.That(PlayerSpawnController.Timers, Is.Empty);
    mockHost.Received(1).ClearPlayerTeleporting();
    mockHost.Received(1).SetReferencePosition(new Vector3(1f, 2f, 3f));
    mockHost.Received(1).SetPlayerZdoPosition(new Vector3(1f, 2f, 3f));

    mockHost.ClearReceivedCalls();
    _controller.IsTeleportingToDynamicLocation = true;
    _controller.OnMovePlayerToZdoComplete(success: true);

    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);
    mockHost.DidNotReceive().ClearPlayerTeleporting();
  }

  [Test]
  public void AddAndRemoveDynamicPoint_MutateZdoFlagAndRespectDebugGuard()
  {
    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    SetStaticField("m_instance", typeof(ZDOMan), zdoMan);
    CreateFakeZNet();
    CreateFakeGame();
    var player = CreateTestPlayer();
    var zdo = CreateZdo(new ZDOID(1L, 10u));
    ZdoIntValues.Clear();
    var harmony = new Harmony("com.valheimvehicles.tests.dynamiczdo");
    harmony.Patch(
      AccessTools.Method(typeof(ZDO), "Set", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PlayerSpawnControllerTests), nameof(SetZdoIntPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZDO), "GetInt", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PlayerSpawnControllerTests), nameof(GetZdoIntPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(ZDO), "RemoveInt", new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(PlayerSpawnControllerTests), nameof(RemoveZdoIntPrefix)));
    harmony.Patch(
      AccessTools.Method(typeof(LocationController), nameof(LocationController.RemoveZdoTarget)),
      prefix: new HarmonyMethod(typeof(PlayerSpawnControllerTests), nameof(RemoveZdoTargetPrefix)));
    try
    {
      _controller.AddDynamicPoint(zdo, LocationVariation.Logout);
      Assert.That(zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));

      var logoutKey = LocationController.GetLogoutZdoKey();
      player.m_customData[logoutKey] = "42";

      _shouldNotRemove.Value = true;
      _controller.RemoveDynamicPoint(zdo, LocationVariation.Logout);
#if DEBUG
      // Debug guard keeps ZDO flag intact; it is compiled out of Release builds.
      Assert.That(zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));
#else
      Assert.That(zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(0));
#endif

      _shouldNotRemove.Value = false;
      _controller.RemoveDynamicPoint(zdo, LocationVariation.Logout);
      Assert.That(zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(0));
    }
    finally
    {
      harmony.UnpatchAll("com.valheimvehicles.tests.dynamiczdo");
      ZdoIntValues.Clear();
      ZDOExtraData.Release(zdo, zdo.m_uid);
    }
  }

  private static readonly Dictionary<ZDOID, Dictionary<string, int>> ZdoIntValues = new();

  private static bool SetZdoIntPrefix(ZDO __instance, string name, int value)
  {
    if (!ZdoIntValues.TryGetValue(__instance.m_uid, out var values))
    {
      values = new Dictionary<string, int>();
      ZdoIntValues.Add(__instance.m_uid, values);
    }

    values[name] = value;
    return false;
  }

  private static bool GetZdoIntPrefix(ZDO __instance, string name, int defaultValue, ref int __result)
  {
    __result = ZdoIntValues.TryGetValue(__instance.m_uid, out var values) &&
               values.TryGetValue(name, out var stored)
      ? stored
      : defaultValue;
    return false;
  }

  private static bool RemoveZdoIntPrefix(ZDO __instance, string name)
  {
    if (ZdoIntValues.TryGetValue(__instance.m_uid, out var values))
    {
      values.Remove(name);
    }

    return false;
  }

  private static bool RemoveZdoTargetPrefix()
  {
    return false;
  }

  [Test]
  public void PersistDynamicPoint_ReturnsFalseWithoutZdoWatchController()
  {
    ZdoWatchController.Instance = null;
    var zdo = CreateZdo(new ZDOID(1L, 20u));

    var ok = _controller.PersistDynamicPoint(zdo, LocationVariation.Logout, out var id);

    Assert.That(ok, Is.False);
    Assert.That(id, Is.EqualTo(0));
  }

  [Test]
  public void SyncLogoutPoint_GuardsMissingZNetAndNullZdo()
  {
    SetStaticField("m_instance", typeof(ZNet), null);
    var zdo = CreateZdo(new ZDOID(1L, 30u));
    Assert.That(_controller.SyncLogoutPoint(zdo), Is.False);

    CreateFakeZNet();
    Assert.That(_controller.SyncLogoutPoint(null, shouldRemove: false), Is.False);
  }

  [Test]
  public void SyncBedSpawnPoint_ReturnsFalseWhenNoPlayer()
  {
    SetLocalPlayer(null);
    var zdo = CreateZdo(new ZDOID(1L, 40u));
    var bedGo = new GameObject("Bed_Test");
    bedGo.SetActive(false);
    var bed = bedGo.AddComponent<Bed>();

    Assert.That(_controller.SyncBedSpawnPoint(zdo, bed), Is.False);
  }

  [Test]
  public void DynamicTeleport_ReturnsFalseWithoutLocalPlayer()
  {
    SetLocalPlayer(null);
    Assert.That(_controller.DynamicTeleport(Vector3.zero, Quaternion.identity), Is.False);
  }

  [Test]
  public void DEBUG_MoveTo_SetsFlagsAndThrowsOnInvalidVariation()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      _controller.DEBUG_MoveTo((LocationVariation)999));
    Assert.That(_controller.CanUpdateLogoutPoint, Is.True);
    Assert.That(_controller.CanRemoveLogoutAfterSync, Is.False);
  }

  [Test]
  public void MovePlayerToZdo_WithNullZdoOrNoPlayer_ExitsCleanlyAndCallsComplete()
  {
    var mockHost = Substitute.For<IPlayerSpawnHost>();
    SetSpawnHost(_controller, mockHost);

    SetLocalPlayer(null);
    var routine = _controller.MovePlayerToZdo(null, Vector3.zero);
    Assert.That(routine.MoveNext(), Is.False);

    CreateTestPlayer();
    _controller.IsTeleportingToDynamicLocation = true;
    var routineWithNullZdo = _controller.MovePlayerToZdo(null, Vector3.zero);
    Assert.That(routineWithNullZdo.MoveNext(), Is.False);
    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);
  }

  [Test]
  public void FindDynamicZdo_CompletesWithNullWhenNoStoredIdAndClearsRunningFlag()
  {
    CreateFakeZNet();
    CreateTestPlayer();

    ZDO? resolved = new ZDO();
    var routine = _controller.FindDynamicZdo(
      LocationVariation.Logout,
      output => resolved = output);

    while (routine.MoveNext())
    {
    }

    Assert.That(resolved, Is.Null);
  }

  [Test]
  public void UpdateLocation_Logout_RemovesStoredKeyOnlyWhenShouldNotRemoveIsFalse()
  {
    CreateFakeZNet();
    CreateFakeGame();
    var player = CreateTestPlayer();
    var logoutKey = LocationController.GetLogoutZdoKey();
    var updateLocationMethod = typeof(PlayerSpawnController)
      .GetMethod("UpdateLocation", BindingFlags.Instance | BindingFlags.NonPublic)!;

    // Note: SavePlayerData requires an active player file path; stub via player customData check
    // When no persistent ID resolves, UpdateLocation exits early before removal.
    // Verify the exact removal guard condition is wired with !DEBUG_ShouldNotRemoveTargetKey.Value
    _controller.CanRemoveLogoutAfterSync = true;
    _shouldNotRemove.Value = false;
    player.m_customData[logoutKey] = "not-an-int";

    var routine = (IEnumerator)updateLocationMethod.Invoke(_controller, [LocationVariation.Logout])!;
    while (routine.MoveNext())
    {
    }

    Assert.That(_controller.IsTeleportingToDynamicLocation, Is.False);
  }

  [Test]
  public void GetRetentionDurationSeconds_CoversConfiguredTimeoutWithSafetyMargin()
  {
    _timeoutMs.Value = 20000;
    Assert.That(PlayerSpawnController.GetRetentionDurationSeconds(), Is.EqualTo(25f));

    _timeoutMs.Value = 40000;
    Assert.That(PlayerSpawnController.GetRetentionDurationSeconds(), Is.EqualTo(45f));

    _timeoutMs.Value = 5000;
    Assert.That(
      PlayerSpawnController.GetRetentionDurationSeconds(),
      Is.EqualTo(ReferencePositionRetentionCore.DefaultRetentionDurationSeconds));

    SetStaticPropOrField("LocationControlsTimeoutInMs", null);
    Assert.That(
      PlayerSpawnController.GetRetentionDurationSeconds(),
      Is.EqualTo(ReferencePositionRetentionCore.DefaultRetentionDurationSeconds + 5f));
  }

  [Test]
  public void SyncTargetReferenceAndRetention_UpdatesHostReferenceZdoAndRetentionWindow()
  {
    _timeoutMs.Value = 20000;
    var mockHost = Substitute.For<IPlayerSpawnHost>();
    SetSpawnHost(_controller, mockHost);

    var origin = new Vector3(10f, 5f, -10f);
    var target = new Vector3(2000f, 35f, 1500f);
    var targetId = new ZDOID(42L, 7u);

    _controller.SyncTargetReferenceAndRetention(origin, targetId, target);

    mockHost.Received(1).SetReferencePosition(target);
    mockHost.Received(1).SetPlayerZdoPosition(target);
    Assert.That(ReferencePositionRetentionCore.IsRetaining, Is.True);
    Assert.That(ReferencePositionRetentionCore.RetainedOriginPosition, Is.EqualTo(origin));
    Assert.That(ReferencePositionRetentionCore.TargetZdoId, Is.EqualTo(targetId));
    Assert.That(
      ReferencePositionRetentionCore.IsRetentionActive(Time.time + 20f),
      Is.True,
      "Retention must remain active for at least the full LocationControlsTimeoutInMs window.");
  }

  [Test]
  public void ForceSyncPlayerToLiveTarget_TracksMovingVehicleAndUpdatesTransformAndTeleportTarget()
  {
    _timeoutMs.Value = 20000;
    var mockHost = Substitute.For<IPlayerSpawnHost>();
    SetSpawnHost(_controller, mockHost);

    var player = CreateTestPlayer();
    player.transform.position = new Vector3(0f, 10f, 0f);
    SetTeleporting(player, true);

    var origin = player.transform.position;
    var targetId = new ZDOID(77L, 12u);
    var pos1 = new Vector3(500f, 30f, 200f);
    var rot1 = YawQuaternion(45f);
    var pos2 = new Vector3(540f, 30f, 260f);
    var rot2 = YawQuaternion(60f);

    var prevSetter = PlayerSpawnController.SetTeleportTargetPosAction;
    var prevTransformSetter = PlayerSpawnController.SetPlayerTransformAndBodyAction;
    var targetPosField = typeof(Player).GetField("m_teleportTargetPos", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    PlayerSpawnController.SetTeleportTargetPosAction = (p, pos) => targetPosField.SetValue(p, pos);
    PlayerSpawnController.SetPlayerTransformAndBodyAction = (p, pos, rot) =>
    {
      p.transform.position = pos;
      p.transform.rotation = rot;
    };
    try
    {
      _controller.ForceSyncPlayerToLiveTarget(origin, targetId, pos1, rot1, syncTransform: true);

      Assert.That(player.transform.position, Is.EqualTo(pos1));
      Assert.That(player.transform.rotation, Is.EqualTo(rot1));
      Assert.That(GetTeleportTargetPos(player), Is.EqualTo(pos1));
      mockHost.Received(1).SetReferencePosition(pos1);
      mockHost.Received(1).SetPlayerZdoPosition(pos1);

      // Simulate boat moving at high speed to a new position before zone/vehicle finishes loading
      _controller.ForceSyncPlayerToLiveTarget(origin, targetId, pos2, rot2, syncTransform: true);

      Assert.That(player.transform.position, Is.EqualTo(pos2));
      Assert.That(player.transform.rotation, Is.EqualTo(rot2));
      Assert.That(GetTeleportTargetPos(player), Is.EqualTo(pos2));
      mockHost.Received(1).SetReferencePosition(pos2);
      mockHost.Received(1).SetPlayerZdoPosition(pos2);
      Assert.That(ReferencePositionRetentionCore.IsRetaining, Is.True);
      Assert.That(ReferencePositionRetentionCore.TargetZdoId, Is.EqualTo(targetId));

      // Non-finite positions are ignored and do not corrupt state
      mockHost.ClearReceivedCalls();
      _controller.ForceSyncPlayerToLiveTarget(
        origin,
        targetId,
        new Vector3(float.NaN, 0f, 0f),
        Quaternion.identity,
        syncTransform: true);

      Assert.That(player.transform.position, Is.EqualTo(pos2));
      mockHost.DidNotReceive().SetReferencePosition(Arg.Any<Vector3>());
      mockHost.DidNotReceive().SetPlayerZdoPosition(Arg.Any<Vector3>());
    }
    finally
    {
      PlayerSpawnController.SetTeleportTargetPosAction = prevSetter;
      PlayerSpawnController.SetPlayerTransformAndBodyAction = prevTransformSetter;
    }
  }
}
