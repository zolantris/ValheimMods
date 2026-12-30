using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using DynamicLocations.Config;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using DynamicLocations.Patches;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ZdoWatcher;

namespace ValheimVehicles.Tests.DynamicLocations;

[TestFixture]
[NonParallelizable]
public class BedSpawnSyncCoreTests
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
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"BedSpawnSync_{Guid.NewGuid():N}.cfg");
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
  private PlayerSpawnController? _prevSpawnController;
  private ZdoWatchController? _prevZdoWatch;

  private static bool _hasCustomSpawnPoint;
  private static Vector3 _customSpawnPoint;
  private static bool _inInterior;
  private static bool _bedIsMine;
  private static bool _claimGrantsOwnership = true;
  private static int _stopCoroutineCalls;
  private static readonly Dictionary<ZNetView, bool> ValidByView = new();
  private static readonly Dictionary<ZNetView, bool> OwnerByView = new();
  private static readonly Dictionary<ZNetView, ZDO?> ZdoByView = new();
  private static readonly Dictionary<ZNetView, Dictionary<string, Action<long>>> RegisteredRpcs = new();
  private static readonly Dictionary<ZDOID, Dictionary<string, int>> ZdoInts = new();
  private static int _claimOwnershipCalls;
  private static int _invokeRpcCalls;
  private static int _persistentIdReturn;
  private static int _zdoSetIntCalls;
  private static int _savePlayerDataCalls;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _harmony = new Harmony($"test.bedspawnsync.{Guid.NewGuid():N}");

    _prevLocalPlayer = Player.m_localPlayer;
    _prevGame = (Game?)typeof(Game).GetField("<instance>k__BackingField", AnyMember)?.GetValue(null);
    _prevSpawnController = PlayerSpawnController.Instance;
    _prevZdoWatch = ZdoWatchController.Instance;

    _hasCustomSpawnPoint = true;
    _customSpawnPoint = Vector3.zero;
    _inInterior = false;
    _bedIsMine = true;
    _claimGrantsOwnership = true;
    _unity.Registry.DeltaTime = 0.1f;
    _stopCoroutineCalls = 0;
    _claimOwnershipCalls = 0;
    _invokeRpcCalls = 0;
    _persistentIdReturn = 777;
    _zdoSetIntCalls = 0;
    _savePlayerDataCalls = 0;
    ValidByView.Clear();
    OwnerByView.Clear();
    ZdoByView.Clear();
    RegisteredRpcs.Clear();
    ZdoInts.Clear();

    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(IsValidPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(IsOwnerPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(GetZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(ClaimOwnershipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Register), new[] { typeof(string), typeof(Action<long>) }),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(RegisterRpcPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(InvokeRpcPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "Set", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(SetZdoIntPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), "GetInt", new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(GetZdoIntPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Bed), "IsMine"),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(BedIsMinePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.HaveCustomSpawnPoint)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(HaveCustomSpawnPointPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.GetCustomSpawnPoint)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(GetCustomSpawnPointPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PlayerProfile), nameof(PlayerProfile.SavePlayerData)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(SavePlayerDataPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerName)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(GetPlayerNamePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(GetPlayerIdPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Character), nameof(Character.InInterior)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(InInteriorPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(GetOrCreatePersistentIdPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(System.Collections.IEnumerator) }),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(StartCoroutinePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StopCoroutine), new[] { typeof(Coroutine) }),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(StopCoroutinePrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    Player.m_localPlayer = _prevLocalPlayer;
    typeof(Game).GetField("<instance>k__BackingField", AnyMember)?.SetValue(null, _prevGame);
    PlayerSpawnController.Instance = _prevSpawnController;
    ZdoWatchController.Instance = _prevZdoWatch;
    _unity.Dispose();
  }

  private static bool IsValidPrefix(ZNetView __instance, ref bool __result)
  {
    __result = ValidByView.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool IsOwnerPrefix(ZNetView __instance, ref bool __result)
  {
    __result = OwnerByView.TryGetValue(__instance, out var v) && v;
    return false;
  }

  private static bool GetZdoPrefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = ZdoByView.TryGetValue(__instance, out var z) ? z : null;
    return false;
  }

  private static bool ClaimOwnershipPrefix(ZNetView __instance)
  {
    _claimOwnershipCalls++;
    if (_claimGrantsOwnership)
    {
      OwnerByView[__instance] = true;
    }
    return false;
  }

  private static bool StartCoroutinePrefix(ref Coroutine? __result)
  {
    __result = (Coroutine)RuntimeHelpers.GetUninitializedObject(typeof(Coroutine));
    return false;
  }

  private static bool StopCoroutinePrefix()
  {
    _stopCoroutineCalls++;
    return false;
  }

  private static bool RegisterRpcPrefix(ZNetView __instance, string name, Action<long> f)
  {
    if (!RegisteredRpcs.TryGetValue(__instance, out var map))
    {
      map = new Dictionary<string, Action<long>>();
      RegisteredRpcs[__instance] = map;
    }
    map[name] = f;
    return false;
  }

  private static bool InvokeRpcPrefix()
  {
    _invokeRpcCalls++;
    return false;
  }

  private static bool SetZdoIntPrefix(ZDO __instance, string name, int value)
  {
    _zdoSetIntCalls++;
    if (!ZdoInts.TryGetValue(__instance.m_uid, out var map))
    {
      map = new Dictionary<string, int>();
      ZdoInts[__instance.m_uid] = map;
    }
    map[name] = value;
    return false;
  }

  private static bool GetZdoIntPrefix(ZDO __instance, string name, int defaultValue, ref int __result)
  {
    __result = ZdoInts.TryGetValue(__instance.m_uid, out var map) && map.TryGetValue(name, out var val)
      ? val
      : defaultValue;
    return false;
  }

  private static bool BedIsMinePrefix(ref bool __result)
  {
    __result = _bedIsMine;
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

  private static bool InInteriorPrefix(ref bool __result)
  {
    __result = _inInterior;
    return false;
  }

  private static bool GetOrCreatePersistentIdPrefix(ZDO zdo, ref int __result)
  {
    __result = _persistentIdReturn;
    if (_persistentIdReturn != 0)
    {
      ZDOExtraData.Set(zdo.m_uid, ZdoVarController.PersistentUidHash, _persistentIdReturn);
    }
    return false;
  }

  private (GameObject go, Bed bed, ZNetView nv, ZDO zdo) CreateBed(
    uint zdoId,
    bool isValid = true,
    bool isOwner = false,
    bool withSpawnPoint = true)
  {
    var go = new GameObject($"Bed_{zdoId}");
    go.SetActive(false);
    var bed = (Bed)RuntimeHelpers.GetUninitializedObject(typeof(Bed));
    _unity.Registry.RegisterComponent(go, bed);

    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(55L, zdoId);
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    ValidByView[nv] = isValid;
    OwnerByView[nv] = isOwner;
    ZdoByView[nv] = zdo;
    typeof(Bed).GetField("m_nview", AnyMember)!.SetValue(bed, nv);

    if (withSpawnPoint)
    {
      var spGo = new GameObject("spawn_point");
      spGo.transform.SetParent(go.transform, false);
      spGo.transform.localPosition = new Vector3(0f, 0.5f, 1.5f);
      bed.m_spawnPoint = spGo.transform;
    }

    return (go, bed, nv, zdo);
  }

  [Test]
  public void ComputeLocalBedSpawnOffset_RoundTripsRotatedAndMovedBed()
  {
    var initialBedPos = new Vector3(10f, 4f, 20f);
    var initialBedRot = Quaternion.Euler(0f, 90f, 0f);
    var localSpawn = new Vector3(1.25f, 0.5f, -2f);
    var initialWorldSpawn = initialBedPos + initialBedRot * localSpawn;

    var storedOffset = PlayerSpawnPositionCore.ComputeLocalBedSpawnOffset(
      initialBedPos,
      initialBedRot,
      initialWorldSpawn);

    Assert.That(storedOffset.x, Is.EqualTo(localSpawn.x).Within(1e-4f));
    Assert.That(storedOffset.y, Is.EqualTo(localSpawn.y).Within(1e-4f));
    Assert.That(storedOffset.z, Is.EqualTo(localSpawn.z).Within(1e-4f));

    // Move and rotate vehicle bed; round-tripping lands on the new world spawn point
    var movedBedPos = new Vector3(-250f, 12f, 480f);
    var movedBedRot = Quaternion.Euler(0f, -135f, 0f);
    var expectedMovedSpawn = movedBedPos + movedBedRot * localSpawn;
    var respawnPos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
      movedBedPos,
      movedBedRot,
      storedOffset,
      heightOffset: 0f);

    Assert.That(respawnPos.x, Is.EqualTo(expectedMovedSpawn.x).Within(1e-4f));
    Assert.That(respawnPos.y, Is.EqualTo(expectedMovedSpawn.y).Within(1e-4f));
    Assert.That(respawnPos.z, Is.EqualTo(expectedMovedSpawn.z).Within(1e-4f));

    // Non-finite inputs sanitize safely
    var zeroOffset = PlayerSpawnPositionCore.ComputeLocalBedSpawnOffset(
      new Vector3(float.NaN, 0f, 0f),
      new Quaternion(0f, 0f, 0f, 0f),
      new Vector3(float.PositiveInfinity, 0f, 0f));
    Assert.That(zeroOffset, Is.EqualTo(Vector3.zero));
    Assert.That(PlayerSpawnPositionCore.IsFinite(new Quaternion(0f, float.NaN, 0f, 1f)), Is.False);
  }

  [Test]
  public void ShouldTrackBedInteraction_ValidatesFlagsInteriorAndSpawnDistance()
  {
    var p = new Vector3(10f, 5f, 10f);
    Assert.That(BedSpawnSyncCore.ShouldTrackBedInteraction(false, false, false, true, p, p + new Vector3(0.4f, 0f, 0f)), Is.True);
    Assert.That(BedSpawnSyncCore.ShouldTrackBedInteraction(false, false, false, true, p, p + new Vector3(0.6f, 0f, 0f)), Is.False);
    Assert.That(BedSpawnSyncCore.ShouldTrackBedInteraction(true, false, false, true, p, p), Is.False);
    Assert.That(BedSpawnSyncCore.ShouldTrackBedInteraction(false, true, false, true, p, p), Is.False);
    Assert.That(BedSpawnSyncCore.ShouldTrackBedInteraction(false, false, true, true, p, p), Is.False);
    Assert.That(BedSpawnSyncCore.ShouldTrackBedInteraction(false, false, false, false, p, p), Is.False);
    Assert.That(BedSpawnSyncCore.ShouldTrackBedInteraction(false, false, false, true, new Vector3(float.NaN, 0f, 0f), p), Is.False);
    Assert.That(BedSpawnSyncCore.ShouldTrackBedInteraction(false, false, false, true, p, p, float.NaN), Is.True);
  }

  [Test]
  public void Step_HandlesOwnerImmediateSaveClientHoldResetRetryClaimAndTimeout()
  {
    // Owner saves immediately with 0s hold
    var ownerState = new BedSpawnSyncState { Elapsed = 0f, SinceLastRequest = 2f, ReadyHoldElapsed = 0f };
    Assert.That(BedSpawnSyncCore.Step(ref ownerState, 0.1f, isZdoOwner: true, isReady: true), Is.EqualTo(BedSpawnSyncAction.SaveNow));

    // Client requests owner mark immediately when SinceLastRequest >= retryEvery, waits, resets hold on blip, then saves
    var clientState = new BedSpawnSyncState { Elapsed = 0f, SinceLastRequest = 2f, ReadyHoldElapsed = 0f };
    Assert.That(BedSpawnSyncCore.Step(ref clientState, 0.1f, isZdoOwner: false, isReady: false), Is.EqualTo(BedSpawnSyncAction.RequestOwnerMark));
    Assert.That(BedSpawnSyncCore.Step(ref clientState, 0.5f, isZdoOwner: false, isReady: true), Is.EqualTo(BedSpawnSyncAction.Wait));
    Assert.That(clientState.ReadyHoldElapsed, Is.EqualTo(0.5f).Within(1e-4f));

    // Transient overwrite drops isReady -> hold timer resets to 0
    Assert.That(BedSpawnSyncCore.Step(ref clientState, 0.1f, isZdoOwner: false, isReady: false), Is.EqualTo(BedSpawnSyncAction.Wait));
    Assert.That(clientState.ReadyHoldElapsed, Is.Zero);

    // Holds full 1s -> SaveNow
    Assert.That(BedSpawnSyncCore.Step(ref clientState, 0.6f, isZdoOwner: false, isReady: true), Is.EqualTo(BedSpawnSyncAction.Wait));
    Assert.That(BedSpawnSyncCore.Step(ref clientState, 0.4f, isZdoOwner: false, isReady: true), Is.EqualTo(BedSpawnSyncAction.SaveNow));

    // After 6s elapsed, client claims ownership fallback
    var claimState = new BedSpawnSyncState { Elapsed = 6.1f, SinceLastRequest = 2f, ReadyHoldElapsed = 0f };
    Assert.That(BedSpawnSyncCore.Step(ref claimState, 0.1f, isZdoOwner: false, isReady: false), Is.EqualTo(BedSpawnSyncAction.ClaimOwnershipAndMark));

    // After 15s elapsed -> TimedOut
    var timeoutState = new BedSpawnSyncState { Elapsed = 15.1f, SinceLastRequest = 0f, ReadyHoldElapsed = 0f };
    Assert.That(BedSpawnSyncCore.Step(ref timeoutState, 0.1f, isZdoOwner: false, isReady: false), Is.EqualTo(BedSpawnSyncAction.TimedOut));

    // Non-finite config values fall back to safe defaults
    var nanState = new BedSpawnSyncState { Elapsed = 0f, SinceLastRequest = 0f, ReadyHoldElapsed = 0f };
    Assert.That(BedSpawnSyncCore.Step(ref nanState, float.NaN, false, false, float.NaN, float.NaN, float.NaN, float.NaN), Is.EqualTo(BedSpawnSyncAction.Wait));
    Assert.That(BedSpawnSyncCore.IsBedSpawnReady(true, 1, true), Is.True);
    Assert.That(BedSpawnSyncCore.IsBedSpawnReady(false, 1, true), Is.False);
    Assert.That(BedSpawnSyncCore.IsBedSpawnReady(true, 0, true), Is.False);
    Assert.That(BedSpawnSyncCore.IsBedSpawnReady(true, 1, false), Is.False);
  }

  [Test]
  public void RegisterMarkSpawn_And_OnSpawnPointUpdated_And_SaveBedWhenReady_WorkAcrossOwnerAndClient()
  {
    var watchGo = new GameObject("ZdoWatch");
    watchGo.SetActive(false);
    var watch = watchGo.AddComponent<ZdoWatchController>();
    ZdoWatchController.Instance = watch;

    // Ghost bed skipped
    DynamicLocationsPatches.RegisterMarkSpawn(null!);
    var (_, ghostBed, ghostNv, _) = CreateBed(1u, isValid: false, isOwner: false);
    DynamicLocationsPatches.RegisterMarkSpawn(ghostBed);
    Assert.That(RegisteredRpcs.ContainsKey(ghostNv), Is.False);

    // Valid bed registers RPC and owner callback writes persistent ID + DynamicLocationsPoint flag once
    var (_, ownerBed, ownerNv, ownerZdo) = CreateBed(2u, isValid: true, isOwner: true);
    DynamicLocationsPatches.RegisterMarkSpawn(ownerBed);
    Assert.That(RegisteredRpcs[ownerNv].ContainsKey(PlayerSpawnController.MarkSpawnRpc), Is.True);

    RegisteredRpcs[ownerNv][PlayerSpawnController.MarkSpawnRpc](999L);
    Assert.That(ownerZdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));
    Assert.That(_zdoSetIntCalls, Is.EqualTo(1));

    // Calling MarkSpawnZdoAsOwner again performs zero redundant ZDO writes
    PlayerSpawnController.MarkSpawnZdoAsOwner(ownerNv);
    Assert.That(_zdoSetIntCalls, Is.EqualTo(1));

    // Non-owner cannot mutate ZDO via MarkSpawnZdoAsOwner
    var (_, clientBed, clientNv, clientZdo) = CreateBed(3u, isValid: true, isOwner: false);
    PlayerSpawnController.MarkSpawnZdoAsOwner(clientNv);
    Assert.That(_zdoSetIntCalls, Is.EqualTo(1));

    // OnSpawnPointUpdated guards and triggers BeginSyncBedSpawnPoint
    var gameGo = new GameObject("Game");
    gameGo.SetActive(false);
    var game = gameGo.AddComponent<Game>();
    var profile = (PlayerProfile)RuntimeHelpers.GetUninitializedObject(typeof(PlayerProfile));
    typeof(Game).GetField("m_playerProfile", AnyMember)!.SetValue(game, profile);
    typeof(Game).GetField("<instance>k__BackingField", AnyMember)!.SetValue(null, game);

    var playerGo = new GameObject("Player");
    playerGo.SetActive(false);
    var player = playerGo.AddComponent<Player>();
    player.m_customData = new Dictionary<string, string>();
    Player.m_localPlayer = player;

    var spawnGo = new GameObject("PlayerSpawnController");
    spawnGo.SetActive(false);
    var spawnCtrl = spawnGo.AddComponent<PlayerSpawnController>();
    PlayerSpawnController.Instance = spawnCtrl;

    _customSpawnPoint = ownerBed.GetSpawnPoint();
    _hasCustomSpawnPoint = true;
    _inInterior = false;

    DynamicLocationsPatches.OnSpawnPointUpdated(null!, false, false);
    DynamicLocationsPatches.OnSpawnPointUpdated(ghostBed, false, false);
    DynamicLocationsPatches.OnSpawnPointUpdated(ownerBed, repeat: true, alt: false);
    DynamicLocationsPatches.OnSpawnPointUpdated(ownerBed, repeat: false, alt: true);

    // Interior branch with Debug enabled logs and returns without starting coroutine
    var debugProp = typeof(DynamicLocationsConfig).GetProperty("Debug", AnyMember)!;
    var debugEntry = (ConfigEntry<bool>)debugProp.GetValue(null)!;
    var prevDebug = debugEntry.Value;
    try
    {
      debugEntry.Value = true;
      _inInterior = true;
      DynamicLocationsPatches.OnSpawnPointUpdated(ownerBed, repeat: false, alt: false);
      Assert.That(spawnCtrl.SaveBedSpawnRoutine, Is.Null);
    }
    finally
    {
      debugEntry.Value = prevDebug;
      _inInterior = false;
    }

    // BeginSyncBedSpawnPoint(null) returns null; second call stops prior coroutine; Reset() stops active coroutine
    Assert.That(spawnCtrl.BeginSyncBedSpawnPoint(null!), Is.Null);
    DynamicLocationsPatches.OnSpawnPointUpdated(ownerBed, repeat: false, alt: false);
    Assert.That(spawnCtrl.SaveBedSpawnRoutine, Is.Not.Null);
    var stopsBeforeReplace = _stopCoroutineCalls;
    spawnCtrl.BeginSyncBedSpawnPoint(ownerBed);
    Assert.That(_stopCoroutineCalls, Is.EqualTo(stopsBeforeReplace + 1));
    spawnCtrl.Reset();
    Assert.That(spawnCtrl.SaveBedSpawnRoutine, Is.Null);
    Assert.That(_stopCoroutineCalls, Is.EqualTo(stopsBeforeReplace + 2));

    // Non-owner coroutine requests RPC first, then waits, then claims ownership if still unready
    _bedIsMine = false;
    var clientRoutine = spawnCtrl.SaveBedWhenReady(clientBed);
    Assert.That(clientRoutine.MoveNext(), Is.True);
    Assert.That(_invokeRpcCalls, Is.EqualTo(1));
    Assert.That(_claimOwnershipCalls, Is.EqualTo(0));
    Assert.That(clientZdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(0));

    // ClaimOwnershipAndMark when ClaimOwnership does NOT grant ownership -> falls back to InvokeRPC
    _claimGrantsOwnership = false;
    _unity.Registry.DeltaTime = 3.5f;
    Assert.That(clientRoutine.MoveNext(), Is.True); // Elapsed 0.1 -> 3.6 (RequestOwnerMark #2)
    Assert.That(clientRoutine.MoveNext(), Is.True); // Elapsed 3.6 -> 7.1 (RequestOwnerMark #3)
    Assert.That(clientRoutine.MoveNext(), Is.True); // Elapsed 7.1 >= 6 -> ClaimOwnershipAndMark (still non-owner -> RPC #4)
    Assert.That(_claimOwnershipCalls, Is.EqualTo(1));
    Assert.That(_invokeRpcCalls, Is.EqualTo(4));

    // ClaimOwnershipAndMark when ClaimOwnership DOES grant ownership -> calls MarkSpawnZdoAsOwner locally
    _bedIsMine = true;
    _claimGrantsOwnership = true;
    _unity.Registry.DeltaTime = 2.5f;
    var claimOwnerBedTuple = CreateBed(4u, isValid: true, isOwner: false);
    var claimOwnerRoutine = spawnCtrl.SaveBedWhenReady(claimOwnerBedTuple.bed);
    Assert.That(claimOwnerRoutine.MoveNext(), Is.True); // Elapsed 0 -> 2.5 (RequestOwnerMark)
    Assert.That(claimOwnerRoutine.MoveNext(), Is.True); // Elapsed 2.5 -> 5.0 (RequestOwnerMark)
    Assert.That(claimOwnerRoutine.MoveNext(), Is.True); // Elapsed 5.0 -> 7.5 (RequestOwnerMark)
    Assert.That(claimOwnerRoutine.MoveNext(), Is.True); // Elapsed 7.5 >= 6 -> ClaimOwnershipAndMark -> now owner
    Assert.That(claimOwnerBedTuple.zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));

    // Timeout branch (Elapsed >= 15s) exits cleanly
    _bedIsMine = false;
    _unity.Registry.DeltaTime = 16f;
    var timeoutBedTuple = CreateBed(5u, isValid: true, isOwner: false);
    var timeoutRoutine = spawnCtrl.SaveBedWhenReady(timeoutBedTuple.bed);
    Assert.That(timeoutRoutine.MoveNext(), Is.True); // RequestOwnerMark, Elapsed -> 16
    Assert.That(timeoutRoutine.MoveNext(), Is.False); // TimedOut

    // RequestOwnerMark when already owner (not yet ready because IsBedMine=false) calls MarkSpawnZdoAsOwner
    _bedIsMine = false;
    _unity.Registry.DeltaTime = 0.1f;
    var ownerNotMineBedTuple = CreateBed(6u, isValid: true, isOwner: true);
    var ownerNotMineRoutine = spawnCtrl.SaveBedWhenReady(ownerNotMineBedTuple.bed);
    Assert.That(ownerNotMineRoutine.MoveNext(), Is.True);
    Assert.That(ownerNotMineBedTuple.zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));

    // Non-owner AddDynamicPoint does not redundantly overwrite an already-marked ZDO
    ZdoInts[clientZdo.m_uid] = new Dictionary<string, int> { [ZdoVarKeys.DynamicLocationsPoint] = 1 };
    var beforeCalls = _zdoSetIntCalls;
    spawnCtrl.AddDynamicPoint(clientZdo, LocationVariation.Spawn);
    Assert.That(_zdoSetIntCalls, Is.EqualTo(beforeCalls));

    // Owner immediate save path in SaveBedWhenReady completes in one step
    _bedIsMine = true;
    var ownerRoutine = spawnCtrl.SaveBedWhenReady(ownerBed);
    Assert.That(ownerRoutine.MoveNext(), Is.False);
    Assert.That(spawnCtrl.SaveBedSpawnRoutine, Is.Null);

    // SyncBedSpawnPoint direct owner fallback persists persistent ID + flag when missing on owner ZDO
    var fallbackBedTuple = CreateBed(7u, isValid: true, isOwner: true);
    ZDOExtraData.Release(fallbackBedTuple.zdo, fallbackBedTuple.zdo.m_uid);
    var prevZNet = typeof(ZNet).GetField("m_instance", AnyMember)!.GetValue(null);
    var prevWorldId = LocationController.WorldIdOverride;
    var znetGo = new GameObject("ZNet_Fallback");
    znetGo.SetActive(false);
    var znet = znetGo.AddComponent<ZNet>();
    typeof(ZNet).GetField("m_instance", AnyMember)!.SetValue(null, znet);
    LocationController.WorldIdOverride = 123456L;
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)),
      prefix: new HarmonyMethod(typeof(BedSpawnSyncCoreTests), nameof(AlwaysTruePrefix)));
    try
    {
      Assert.That(spawnCtrl.SyncBedSpawnPoint(fallbackBedTuple.zdo, fallbackBedTuple.bed), Is.True);
      Assert.That(fallbackBedTuple.zdo.GetInt(ZdoVarKeys.DynamicLocationsPoint), Is.EqualTo(1));
    }
    finally
    {
      typeof(ZNet).GetField("m_instance", AnyMember)!.SetValue(null, prevZNet);
      LocationController.WorldIdOverride = prevWorldId;
    }
  }

  private static bool AlwaysTruePrefix(ref bool __result)
  {
    __result = true;
    return false;
  }
}
