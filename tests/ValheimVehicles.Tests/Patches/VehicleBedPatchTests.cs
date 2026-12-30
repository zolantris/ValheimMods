using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DynamicLocations.Config;
using DynamicLocations.Controllers;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class VehicleBedPatchTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"VehicleBedPatch_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var boundKeysField = typeof(Zolantris.ModUtils.BepInExConfigUtils).GetField("BoundKeys", AnyMember);
    (boundKeysField?.GetValue(null) as HashSet<string>)?.Clear();
    DynamicLocationsConfig.BindConfig(_configFile);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { }
    }
  }

  private Player? _prevLocalPlayer;
  private Game? _prevGame;
  private ZNet? _prevZNet;
  private long _prevWorldIdOverride;

  private static bool _bedIsMine;
  private static bool _hasCustomSpawnPoint;
  private static Vector3 _customSpawnPoint;
  private static int _setCustomSpawnPointCalls;
  private static Vector3 _lastSetCustomSpawnPoint;
  private static int _getZdoFromStoreCalls;
  private static int? _storedSpawnId;
  private static readonly Dictionary<ZNetView, bool> ValidByView = new();
  private static readonly Dictionary<ZNetView, ZDO?> ZdoByView = new();
  private static readonly Dictionary<ZDOID, Dictionary<string, int>> ZdoInts = new();
  private static readonly Dictionary<ZDOID, Dictionary<int, int>> ZdoIntHashes = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _harmony = new Harmony($"test.vehiclebedpatch.{Guid.NewGuid():N}");
    DynamicLocationsConfig.EnableDynamicSpawnPoint.Value = true;

    _prevLocalPlayer = Player.m_localPlayer;
    _prevGame = (Game?)typeof(Game).GetField("<instance>k__BackingField", AnyMember)?.GetValue(null);
    _prevZNet = (ZNet?)typeof(ZNet).GetField("m_instance", AnyMember)?.GetValue(null);
    _prevWorldIdOverride = LocationController.WorldIdOverride;

    LocationController.WorldIdOverride = 987654L;
    VehicleBed_Patch.ClearCache();
    _bedIsMine = true;
    _hasCustomSpawnPoint = true;
    _customSpawnPoint = Vector3.zero;
    _setCustomSpawnPointCalls = 0;
    _lastSetCustomSpawnPoint = Vector3.zero;
    _getZdoFromStoreCalls = 0;
    _storedSpawnId = 555;
    ValidByView.Clear();
    ZdoByView.Clear();
    ZdoInts.Clear();
    ZdoIntHashes.Clear();

    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(IsValidPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(GetZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "GetInt", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(GetZdoIntPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "GetInt", new[] { typeof(int), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(GetZdoIntHashPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Bed), "IsMine"),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(BedIsMinePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.GetZDOID)),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(GetPlayerZdoIdPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.HaveCustomSpawnPoint)),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(HaveCustomSpawnPointPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.GetCustomSpawnPoint)),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(GetCustomSpawnPointPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.SetCustomSpawnPoint)),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(SetCustomSpawnPointPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(LocationController), nameof(LocationController.GetZdoFromStore)),
      prefix: new HarmonyMethod(typeof(VehicleBedPatchTests), nameof(GetZdoFromStorePrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    VehicleBed_Patch.ClearCache();
    _harmony.UnpatchAll(_harmony.Id);
    Player.m_localPlayer = _prevLocalPlayer;
    typeof(Game).GetField("<instance>k__BackingField", AnyMember)?.SetValue(null, _prevGame);
    typeof(ZNet).GetField("m_instance", AnyMember)?.SetValue(null, _prevZNet);
    LocationController.WorldIdOverride = _prevWorldIdOverride;
    _unity.Dispose();
  }

  private static bool IsValidPrefix(ZNetView __instance, ref bool __result)
  {
    __result = ValidByView.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool GetZdoPrefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = ZdoByView.TryGetValue(__instance, out var z) ? z : null;
    return false;
  }

  private static bool GetZdoIntPrefix(ZDO __instance, string name, int defaultValue, ref int __result)
  {
    __result = ZdoInts.TryGetValue(__instance.m_uid, out var map) && map.TryGetValue(name, out var val)
      ? val
      : defaultValue;
    return false;
  }

  private static bool GetZdoIntHashPrefix(ZDO __instance, int hash, int defaultValue, ref int __result)
  {
    if (hash == ZdoVarController.PersistentUidHash)
    {
      __result = ZDOExtraData.GetInt(__instance.m_uid, hash, defaultValue);
      return false;
    }

    __result = ZdoIntHashes.TryGetValue(__instance.m_uid, out var map) && map.TryGetValue(hash, out var val)
      ? val
      : defaultValue;
    return false;
  }

  private static bool BedIsMinePrefix(ref bool __result)
  {
    __result = _bedIsMine;
    return false;
  }

  private static bool GetPlayerZdoIdPrefix(ref ZDOID __result)
  {
    __result = new ZDOID(10L, 99u);
    return false;
  }

  private static bool HaveCustomSpawnPointPrefix(ref bool __result)
  {
    __result = _hasCustomSpawnPoint;
    return false;
  }

  private static bool GetCustomSpawnPointPrefix(ref Vector3 __result)
  {
    __result = _customSpawnPoint;
    return false;
  }

  private static bool SetCustomSpawnPointPrefix(Vector3 point)
  {
    _setCustomSpawnPointCalls++;
    _lastSetCustomSpawnPoint = point;
    _customSpawnPoint = point;
    return false;
  }

  private static bool GetZdoFromStorePrefix(ref int? __result)
  {
    _getZdoFromStoreCalls++;
    __result = _storedSpawnId;
    return false;
  }

  private (GameObject go, Bed bed, ZNetView nv, ZDO zdo) CreateBed(
    uint zdoId,
    int vehicleParentId,
    int swivelParentId,
    int persistentId,
    Vector3 pos,
    bool withSpawnPoint = true)
  {
    var go = new GameObject($"Bed_{zdoId}");
    go.SetActive(false);
    go.transform.position = pos;
    var bed = (Bed)RuntimeHelpers.GetUninitializedObject(typeof(Bed));
    _unity.Registry.RegisterComponent(go, bed);

    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(44L, zdoId);
    ZdoInts[zdo.m_uid] = new Dictionary<string, int>
    {
      [VehicleZdoVars.SwivelParentId] = swivelParentId
    };
    ZdoIntHashes[zdo.m_uid] = new Dictionary<int, int>
    {
      [VehicleZdoVars.MBParentId] = vehicleParentId
    };
    if (persistentId != 0)
    {
      ZDOExtraData.Set(zdo.m_uid, ZdoVarController.PersistentUidHash, persistentId);
    }

    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    ValidByView[nv] = true;
    ZdoByView[nv] = zdo;
    typeof(Bed).GetField("m_nview", AnyMember)!.SetValue(bed, nv);

    if (withSpawnPoint)
    {
      var sp = new GameObject("spawn_point");
      sp.transform.SetParent(go.transform, false);
      sp.transform.localPosition = new Vector3(0f, 0.5f, 1f);
      bed.m_spawnPoint = sp.transform;
    }

    return (go, bed, nv, zdo);
  }

  private void SetupGameAndPlayer()
  {
    var gameGo = new GameObject("Game");
    gameGo.SetActive(false);
    var game = gameGo.AddComponent<Game>();
    var profile = (PlayerProfile)RuntimeHelpers.GetUninitializedObject(typeof(PlayerProfile));
    typeof(Game).GetField("m_playerProfile", AnyMember)!.SetValue(game, profile);
    typeof(Game).GetField("<instance>k__BackingField", AnyMember)!.SetValue(null, game);

    var playerGo = new GameObject("Player");
    playerGo.SetActive(false);
    var player = playerGo.AddComponent<Player>();
    Player.m_localPlayer = player;
  }

  [Test]
  public void CoreHelpers_CoverMountRefreshAndCacheValidation()
  {
    Assert.That(VehicleBedSpawnCore.IsMountedVehicleBed(0, 0), Is.False);
    Assert.That(VehicleBedSpawnCore.IsMountedVehicleBed(10, 0), Is.True);
    Assert.That(VehicleBedSpawnCore.IsMountedVehicleBed(0, 20), Is.True);

    Assert.That(VehicleBedSpawnCore.ShouldRefreshCustomSpawnPoint(true, Vector3.zero, new Vector3(1f, 0f, 0f)), Is.True);
    Assert.That(VehicleBedSpawnCore.ShouldRefreshCustomSpawnPoint(true, Vector3.zero, new Vector3(0.2f, 0f, 0f)), Is.False);
    Assert.That(VehicleBedSpawnCore.ShouldRefreshCustomSpawnPoint(false, Vector3.zero, Vector3.one), Is.True);
    Assert.That(VehicleBedSpawnCore.ShouldRefreshCustomSpawnPoint(true, Vector3.zero, new Vector3(float.NaN, 0f, 0f)), Is.False);
    Assert.That(VehicleBedSpawnCore.ShouldRefreshCustomSpawnPoint(true, Vector3.zero, Vector3.one, float.NaN), Is.True);

    var a = new ZDOID(1L, 1u);
    var b = new ZDOID(1L, 2u);
    Assert.That(VehicleBedSpawnCore.IsCacheEntryValid(true, a, a, b, b, 10f, 10.5f, 1f), Is.True);
    Assert.That(VehicleBedSpawnCore.IsCacheEntryValid(true, a, a, b, b, 10f, 11.5f, 1f), Is.False);
    Assert.That(VehicleBedSpawnCore.IsCacheEntryValid(false, a, a, b, b, 10f, 10.5f, 1f), Is.False);
    Assert.That(VehicleBedSpawnCore.IsCacheEntryValid(true, a, b, b, b, 10f, 10.5f, 1f), Is.False);
    Assert.That(VehicleBedSpawnCore.IsCacheEntryValid(true, a, a, b, b, float.NaN, 10.5f, 1f), Is.False);
    Assert.That(VehicleBedSpawnCore.IsCacheEntryValid(true, a, a, b, b, 10f, 10.5f, float.NaN), Is.True);
  }

  [Test]
  public void KeepVehicleBedCurrent_CoversFastPathGuardsVehicleAndSwivelBedsAndCaching()
  {
    SetupGameAndPlayer();

    // Fast path: already true
    bool result = true;
    VehicleBed_Patch.KeepVehicleBedCurrent(null!, ref result);
    Assert.That(result, Is.True);

    // Null bed -> stays false
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(null!, ref result);
    Assert.That(result, Is.False);

    var (_, vehicleBed, _, _) = CreateBed(1u, vehicleParentId: 42, swivelParentId: 0, persistentId: 555, pos: new Vector3(100f, 10f, 200f));
    var (_, swivelBed, _, _) = CreateBed(2u, vehicleParentId: 0, swivelParentId: 77, persistentId: 555, pos: new Vector3(50f, 5f, 50f), withSpawnPoint: false);
    var (_, landBed, _, _) = CreateBed(3u, vehicleParentId: 0, swivelParentId: 0, persistentId: 555, pos: new Vector3(10f, 0f, 10f));

    // Config disabled -> ignored
    DynamicLocationsConfig.EnableDynamicSpawnPoint.Value = false;
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(vehicleBed, ref result);
    Assert.That(result, Is.False);
    DynamicLocationsConfig.EnableDynamicSpawnPoint.Value = true;

    // Non-vehicle land bed -> ignored
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(landBed, ref result);
    Assert.That(result, Is.False);

    // Not my bed -> ignored
    _bedIsMine = false;
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(vehicleBed, ref result);
    Assert.That(result, Is.False);
    _bedIsMine = true;

    // Matching vehicle bed -> returns true and refreshes custom spawn point
    _customSpawnPoint = Vector3.zero;
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(vehicleBed, ref result);
    Assert.That(result, Is.True);
    Assert.That(_setCustomSpawnPointCalls, Is.EqualTo(1));
    Assert.That(_lastSetCustomSpawnPoint, Is.EqualTo(vehicleBed.GetSpawnPoint()));

    // Matching swivel bed without m_spawnPoint falls back to transform.position
    _customSpawnPoint = Vector3.zero;
    VehicleBed_Patch.ClearCache();
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(swivelBed, ref result);
    Assert.That(result, Is.True);
    Assert.That(_lastSetCustomSpawnPoint, Is.EqualTo(swivelBed.transform.position));

    // Mismatched bed is cached so repeated calls within TTL do NOT re-query LocationController
    VehicleBed_Patch.ClearCache();
    _storedSpawnId = 9999;
    _getZdoFromStoreCalls = 0;
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(vehicleBed, ref result);
    Assert.That(result, Is.False);
    Assert.That(_getZdoFromStoreCalls, Is.EqualTo(1));

    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(vehicleBed, ref result);
    Assert.That(result, Is.False);
    Assert.That(_getZdoFromStoreCalls, Is.EqualTo(1));

    // Clearing cache forces a fresh lookup
    VehicleBed_Patch.ClearCache();
    _storedSpawnId = 555;
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(vehicleBed, ref result);
    Assert.That(result, Is.True);
    Assert.That(_getZdoFromStoreCalls, Is.EqualTo(2));
  }

  [Test]
  public void WorldSessionState_ClearsBedCacheRegistriesAndHandlesWorldScope()
  {
    SetupGameAndPlayer();
    var (_, vehicleBed, _, _) = CreateBed(10u, vehicleParentId: 42, swivelParentId: 0, persistentId: 555, pos: new Vector3(100f, 10f, 200f));
    _storedSpawnId = 9999;
    _getZdoFromStoreCalls = 0;

    // Populate VehicleBed_Patch cache via a mismatch
    bool result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(vehicleBed, ref result);
    Assert.That(_getZdoFromStoreCalls, Is.EqualTo(1));

    // ResetZdoScopedRegistries clears VehicleBed_Patch cache so next lookup re-queries
    WorldSessionState.ResetZdoScopedRegistries();
    _storedSpawnId = 555;
    result = false;
    VehicleBed_Patch.KeepVehicleBedCurrent(vehicleBed, ref result);
    Assert.That(result, Is.True);
    Assert.That(_getZdoFromStoreCalls, Is.EqualTo(2));

    // EnsureWorldScope / ResetStaticEntries / OnSessionTeardown
    var prevCanClear = WorldSessionState.canClearWorldScopeState;
    var prevWatch = ZdoWatchController.Instance;
    try
    {
      var watchGo = new GameObject("ZdoWatch_Session");
      watchGo.SetActive(false);
      ZdoWatchController.Instance = watchGo.AddComponent<ZdoWatchController>();

      WorldSessionState.canClearWorldScopeState = false;
      WorldSessionState.OnSessionTeardown();
      WorldSessionState.EnsureWorldScope(0L);
      WorldSessionState.EnsureWorldScope(101L);
      WorldSessionState.EnsureWorldScope(101L);

      WorldSessionState.canClearWorldScopeState = true;
      WorldSessionState.EnsureWorldScope(202L);
      WorldSessionState.ResetStaticEntries();
      WorldSessionState.OnSessionTeardown();
    }
    finally
    {
      WorldSessionState.canClearWorldScopeState = prevCanClear;
      ZdoWatchController.Instance = prevWatch;
    }
  }
}
