using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DynamicLocations.Config;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class DynamicLocationsLogoutPatchTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.dynamiclocationslogoutpatch";
  private const long TestWorldUid = 123456789L;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  private Player? _prevLocalPlayer;
  private ZNet? _prevZNet;
  private Game? _prevGame;
  private PlayerSpawnController? _prevSpawnController;
  private ZdoWatchController? _prevZdoWatch;
  private long _prevWorldIdOverride;

  private static readonly Dictionary<ZDOID, Dictionary<string, int>> ZdoInts = new();
  private static int _savePlayerDataCalls;
  private static Action<ZDO?, bool>? _syncLogoutPointCallback;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"DynamicLocationsLogoutPatchTests_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var boundKeysField = typeof(Zolantris.ModUtils.BepInExConfigUtils).GetField(
      "BoundKeys",
      BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
    (boundKeysField?.GetValue(null) as HashSet<string>)?.Clear();
    DynamicLocationsConfig.BindConfig(_configFile);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* best-effort */ }
    }
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _harmony = new Harmony(HarmonyId);

    _prevLocalPlayer = Player.m_localPlayer;
    _prevZNet = GetStaticField<ZNet?>("m_instance", typeof(ZNet));
    _prevGame = GetStaticField<Game?>("<instance>k__BackingField", typeof(Game));
    _prevSpawnController = PlayerSpawnController.Instance;
    _prevZdoWatch = ZdoWatchController.Instance;
    _prevWorldIdOverride = LocationController.WorldIdOverride;

    LocationController.WorldIdOverride = TestWorldUid;
    ZdoInts.Clear();
    _savePlayerDataCalls = 0;

    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.SavePlayerData)),
      prefix: new HarmonyMethod(typeof(DynamicLocationsLogoutPatchTests), nameof(SavePlayerDataPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)),
      prefix: new HarmonyMethod(typeof(DynamicLocationsLogoutPatchTests), nameof(GetPlayerNamePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)),
      prefix: new HarmonyMethod(typeof(DynamicLocationsLogoutPatchTests), nameof(GetPlayerIdPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(HarmonyId);

    Player.m_localPlayer = _prevLocalPlayer!;
    SetStaticField("m_instance", typeof(ZNet), _prevZNet);
    SetStaticField("<instance>k__BackingField", typeof(Game), _prevGame);
    PlayerSpawnController.Instance = _prevSpawnController;
    ZdoWatchController.Instance = _prevZdoWatch;
    LocationController.WorldIdOverride = _prevWorldIdOverride;

    _unity.Dispose();
  }

  [Test]
  public void BindConfig_DefaultsDebugShouldNotRemoveTargetKey_ToFalse()
  {
    Assert.That(DynamicLocationsConfig.DEBUG_ShouldNotRemoveTargetKey.Value, Is.False);
  }

  [Test]
  public void Game_OnSavePlayerProfile_WhenSetLogoutPointFalse_DoesNotClearLogoutKey()
  {
    var player = CreatePlayerWithZdo(new ZDOID(100, 1));
    SetGameAndZNet();
    var spawnController = CreateSpawnController();

    var logoutKey = LocationController.GetLogoutZdoKey();
    player.m_customData[logoutKey] = "42";

    InvokePatchMethod("Game_OnSavePlayerProfile", false);

    Assert.That(player.m_customData.ContainsKey(logoutKey), Is.True);
    Assert.That(spawnController, Is.Not.Null);
  }

  [Test]
  public void Game_OnSavePlayerProfile_WhenNotOnboard_ClearsStaleLogoutKey()
  {
    var player = CreatePlayerWithZdo(new ZDOID(101, 1));
    SetGameAndZNet();
    CreateSpawnController();

    var logoutKey = LocationController.GetLogoutZdoKey();
    var logoutOffsetKey = LocationController.GetLogoutZdoOffsetKey();
    player.m_customData[logoutKey] = "42";
    player.m_customData[logoutOffsetKey] = "1,2,3";

    InvokePatchMethod("Game_OnSavePlayerProfile", true);

    Assert.That(player.m_customData.ContainsKey(logoutKey), Is.False);
    Assert.That(player.m_customData.ContainsKey(logoutOffsetKey), Is.False);
    Assert.That(_savePlayerDataCalls, Is.GreaterThan(0));
  }

  [Test]
  public void Game_OnContinueLogout_WhenNotOnboard_ClearsStaleLogoutKey()
  {
    var player = CreatePlayerWithZdo(new ZDOID(102, 1));
    SetGameAndZNet();
    CreateSpawnController();

    var logoutKey = LocationController.GetLogoutZdoKey();
    player.m_customData[logoutKey] = "99";

    InvokePatchMethod("Game_OnContinueLogout");

    Assert.That(player.m_customData.ContainsKey(logoutKey), Is.False);
    Assert.That(_savePlayerDataCalls, Is.GreaterThan(0));
  }

  [Test]
  public void SyncLogoutPointForLocalPlayer_GuardsNullPlayerAndMissingController()
  {
    Player.m_localPlayer = null!;
    Assert.DoesNotThrow(DynamicLocations_Game_LogoutPatch.SyncLogoutPointForLocalPlayer);

    CreatePlayerWithZdo(ZDOID.None);
    Assert.DoesNotThrow(DynamicLocations_Game_LogoutPatch.SyncLogoutPointForLocalPlayer);

    CreatePlayerWithZdo(new ZDOID(103, 1));
    PlayerSpawnController.Instance = null;
    Assert.DoesNotThrow(DynamicLocations_Game_LogoutPatch.SyncLogoutPointForLocalPlayer);
  }

  [Test]
  public void Game_OnContinueLogout_WhenOnboardValidVehicle_SyncsVehicleLogoutPointWithoutClearing()
  {
    var playerZdoId = new ZDOID(104, 1);
    var player = CreatePlayerWithZdo(playerZdoId);
    SetGameAndZNet();
    CreateSpawnController();

    var vehicleGo = new GameObject("TestVehicleOnboard");
    vehicleGo.SetActive(false);
    var onboardController = vehicleGo.AddComponent<VehicleOnboardController>();
    var vehicleNview = vehicleGo.AddComponent<ZNetView>();
    var vehicleZdo = CreateZdo(new ZDOID(204, 1));
    SetField(vehicleNview, "m_zdo", vehicleZdo);
    onboardController.m_nview = vehicleNview;

    var logoutKey = LocationController.GetLogoutZdoKey();
    player.m_customData[logoutKey] = "existing";

    var capturedZdo = (ZDO?)null;
    var capturedShouldRemove = true;
    var syncCalls = 0;

    var syncMethod = AccessTools.Method(typeof(PlayerSpawnController), nameof(PlayerSpawnController.SyncLogoutPoint));
    _syncLogoutPointCallback = (zdo, shouldRemove) =>
    {
      syncCalls++;
      capturedZdo = zdo;
      capturedShouldRemove = shouldRemove;
    };
    _harmony.Patch(
      syncMethod,
      prefix: new HarmonyMethod(typeof(DynamicLocationsLogoutPatchTests), nameof(SyncLogoutPointCapturePrefix)));

    VehicleOnboardController.CharacterOnboardDataItems[playerZdoId] =
      new global::ValheimVehicles.Components.WaterZoneCharacterData(player, onboardController);
    try
    {
      InvokePatchMethod("Game_OnContinueLogout");

      Assert.That(syncCalls, Is.EqualTo(1));
      Assert.That(capturedZdo, Is.SameAs(vehicleZdo));
      Assert.That(capturedShouldRemove, Is.False);
      Assert.That(player.m_customData.ContainsKey(logoutKey), Is.True);
    }
    finally
    {
      VehicleOnboardController.CharacterOnboardDataItems.Remove(playerZdoId);
      _syncLogoutPointCallback = null;
    }
  }

  private Player CreatePlayerWithZdo(ZDOID zdoId)
  {
    var go = new GameObject("TestPlayer");
    go.SetActive(false);
    var player = go.AddComponent<Player>();
    player.m_customData = new Dictionary<string, string>();
    var nview = go.AddComponent<ZNetView>();
    var zdo = CreateZdo(zdoId);
    SetField(nview, "m_zdo", zdo);
    SetField(player, "m_nview", nview);
    Player.m_localPlayer = player;
    return player;
  }

  private PlayerSpawnController CreateSpawnController()
  {
    var go = new GameObject("TestSpawnController");
    var controller = go.AddComponent<PlayerSpawnController>();
    PlayerSpawnController.Instance = controller;
    return controller;
  }

  private void SetGameAndZNet()
  {
    var znetGo = new GameObject("TestZNet");
    znetGo.SetActive(false);
    var znet = znetGo.AddComponent<ZNet>();
    SetStaticField("m_instance", typeof(ZNet), znet);

    var gameGo = new GameObject("TestGame");
    gameGo.SetActive(false);
    var game = gameGo.AddComponent<Game>();
    var profile = (PlayerProfile)RuntimeHelpers.GetUninitializedObject(typeof(PlayerProfile));
    SetField(game, "m_playerProfile", profile);
    SetStaticField("<instance>k__BackingField", typeof(Game), game);
  }

  private static ZDO CreateZdo(ZDOID id)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = id;
    return zdo;
  }

  private static void InvokePatchMethod(string methodName, params object[] args)
  {
    var method = typeof(DynamicLocations_Game_LogoutPatch).GetMethod(
      methodName,
      BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
    Assert.That(method, Is.Not.Null, $"Expected method {methodName}");
    method!.Invoke(null, args);
  }

  private static bool SavePlayerDataPrefix()
  {
    _savePlayerDataCalls++;
    return false;
  }

  private static bool SyncLogoutPointCapturePrefix(ZDO? zdo, bool shouldRemove, ref bool __result)
  {
    _syncLogoutPointCallback?.Invoke(zdo, shouldRemove);
    __result = true;
    return false;
  }

  private static bool GetPlayerNamePrefix(ref string __result)
  {
    __result = "TestViking";
    return false;
  }

  private static bool GetPlayerIdPrefix(ref long __result)
  {
    __result = 42L;
    return false;
  }

  private static bool SetZdoIntPrefix(ZDO __instance, string key, int value)
  {
    if (!ZdoInts.TryGetValue(__instance.m_uid, out var map))
    {
      map = new Dictionary<string, int>();
      ZdoInts[__instance.m_uid] = map;
    }
    map[key] = value;
    return false;
  }

  private static bool GetZdoIntPrefix(ZDO __instance, string key, int defaultValue, ref int __result)
  {
    if (ZdoInts.TryGetValue(__instance.m_uid, out var map) && map.TryGetValue(key, out var val))
    {
      __result = val;
    }
    else
    {
      __result = defaultValue;
    }
    return false;
  }

  private static bool RemoveZdoIntPrefix(ZDO __instance, string key)
  {
    if (ZdoInts.TryGetValue(__instance.m_uid, out var map))
    {
      map.Remove(key);
    }
    return false;
  }

  private static T GetStaticField<T>(string name, Type type)
  {
    var field = type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    return field != null ? (T)field.GetValue(null)! : default!;
  }

  private static void SetStaticField(string name, Type type, object? value)
  {
    var field = type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    field?.SetValue(null, value);
  }

  private static void SetField(object target, string name, object? value)
  {
    var type = target.GetType();
    while (type != null)
    {
      var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
      if (field != null)
      {
        field.SetValue(target, value);
        return;
      }
      type = type.BaseType;
    }
  }
}
