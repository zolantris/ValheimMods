using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Patches;
using ValheimVehicles.RPC;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class VehicleCorePatchesAndTrackerTests
{
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyStatic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", AnyStatic)!;
  private static readonly FieldInfo GameInstanceField =
    typeof(Game).GetField("<instance>k__BackingField", AnyStatic)!;
  private static readonly FieldInfo NViewFunctionsField =
    typeof(ZNetView).GetField("m_functions", AnyInstance)!;
  private static readonly FieldInfo MineRockTempCollidersField =
    typeof(MineRock5).GetField("m_tempColliders", AnyStatic)!;
  private static readonly FieldInfo MineRockTempColliderSetField =
    typeof(MineRock5).GetField("m_tempColliderSet", AnyStatic)!;
  private static readonly FieldInfo MineRockNViewField =
    typeof(MineRock5).GetField("m_nview", AnyInstance)!;
  private static readonly FieldInfo MineRockHitAreasField =
    typeof(MineRock5).GetField("m_hitAreas", AnyInstance)!;
  private static readonly FieldInfo MineRockAllDestroyedField =
    typeof(MineRock5).GetField("m_allDestroyed", AnyInstance)!;
  private static readonly Type MineRockHitAreaListType =
    typeof(List<>).MakeGenericType(typeof(MineRock5).GetNestedType("HitArea", BindingFlags.Public | BindingFlags.NonPublic)!);
  private static readonly MethodInfo MineRockGetAreaIndexMethod =
    typeof(MineRock5).GetMethod("GetAreaIndex", AnyInstance)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  // Saved global state
  private Collider[] _prevTempColliders = null!;
  private HashSet<Collider> _prevTempColliderSet = null!;
  private object? _prevZNet;
  private object? _prevZNetScene;
  private object? _prevGame;
  private Player? _prevLocalPlayer;
  private NearestTargetScanManager? _prevTrackerInstance;

  // Hook state
  private static readonly Dictionary<ZNetView, bool> NViewValidMap = new();
  private static readonly List<(ZNetView View, string RpcName, object[] Args)> RpcCalls = new();
  private static readonly Dictionary<Collider, int> AreaIndexMap = new();
  private static Action<int>? _onAreaIndexCallback;
  private static Collider?[] _overlapResults = Array.Empty<Collider?>();
  private static int _overlapReturnOverride = -1;
  private static float _lastOverlapRadius;
  private static int _lastOverlapMask;
  private static Vector3 _lastOverlapOrigin;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _harmony = new Harmony($"com.valheimvehicles.tests.patches.{Guid.NewGuid():N}");

    _prevTempColliders = (Collider[])MineRockTempCollidersField.GetValue(null)!;
    _prevTempColliderSet = (HashSet<Collider>)MineRockTempColliderSetField.GetValue(null)!;
    MineRockTempCollidersField.SetValue(null, new Collider[8]);
    MineRockTempColliderSetField.SetValue(null, new HashSet<Collider>());

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevGame = GameInstanceField.GetValue(null);
    _prevLocalPlayer = Player.m_localPlayer;
    _prevTrackerInstance = NearestTargetScanManager.Instance;

    NViewValidMap.Clear();
    RpcCalls.Clear();
    AreaIndexMap.Clear();
    _onAreaIndexCallback = null;
    _overlapResults = Array.Empty<Collider?>();
    _overlapReturnOverride = -1;
    _lastOverlapRadius = -1f;
    _lastOverlapMask = 0;
    _lastOverlapOrigin = Vector3.zero;

    _harmony.Patch(
      AccessTools.Method(typeof(MineRock5), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(SkipPrefix)));
    _harmony.Patch(
      MineRockGetAreaIndexMethod,
      prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(StubGetAreaIndex)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(StubNViewIsValid)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(StubInvokeRpc)));
    _harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphereNonAlloc),
        new[] { typeof(Vector3), typeof(float), typeof(Collider[]), typeof(int) }),
      prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(StubOverlapSphereNonAlloc)));
    _harmony.Patch(
      AccessTools.Method(typeof(Character), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Player), "Awake"),
      prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(SkipPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    MineRockTempCollidersField.SetValue(null, _prevTempColliders);
    MineRockTempColliderSetField.SetValue(null, _prevTempColliderSet);

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    GameInstanceField.SetValue(null, _prevGame);
    Player.m_localPlayer = _prevLocalPlayer;
    typeof(SingletonBehaviour<NearestTargetScanManager>).GetProperty("Instance", AnyStatic)!
      .DeclaringType!.GetField("<Instance>k__BackingField", AnyStatic)!
      .SetValue(null, _prevTrackerInstance);

#if DEBUG
    typeof(RPCRegistryDebugger_Patches).GetField("lastRoutedRPCName", AnyStatic)?.SetValue(null, "");
    var dict = (Dictionary<int, string>?)typeof(RPCRegistryDebugger_Patches).GetField("allRPCHashIdsToNames", AnyStatic)?.GetValue(null);
    dict?.Clear();
#endif

    LoggerProvider.ResetForTesting();
    _unity.Dispose();
  }

  private static bool SkipPrefix() => false;

  private static bool StubGetAreaIndex(Collider area, ref int __result)
  {
    __result = AreaIndexMap.TryGetValue(area, out var idx) ? idx : -1;
    _onAreaIndexCallback?.Invoke(__result);
    return false;
  }

  private static bool StubNViewIsValid(ZNetView __instance, ref bool __result)
  {
    __result = NViewValidMap.TryGetValue(__instance, out var valid) && valid;
    return false;
  }

  private static bool StubInvokeRpc(ZNetView __instance, string method, object[] parameters)
  {
    RpcCalls.Add((__instance, method, parameters));
    return false;
  }

  private static bool StubOverlapSphereNonAlloc(Vector3 position, float radius, Collider[] results, int layerMask, ref int __result)
  {
    _lastOverlapOrigin = position;
    _lastOverlapRadius = radius;
    _lastOverlapMask = layerMask;

    var copyCount = Mathf.Min(results.Length, _overlapResults.Length);
    for (var i = 0; i < copyCount; i++)
      results[i] = _overlapResults[i]!;

    __result = _overlapReturnOverride >= 0 ? _overlapReturnOverride : copyCount;
    return false;
  }

  private MineRock5 CreateMineRock(bool withValidView = true, bool withHitAreas = true)
  {
    var rockGo = new GameObject("TestMineRock");
    var rock = rockGo.AddComponent<MineRock5>();
    if (withValidView)
    {
      var nview = rockGo.AddComponent<ZNetView>();
      NViewValidMap[nview] = true;
      MineRockNViewField.SetValue(rock, nview);
    }
    if (withHitAreas)
    {
      MineRockHitAreasField.SetValue(rock, Activator.CreateInstance(MineRockHitAreaListType)!);
    }
    return rock;
  }

  // -------------------- MineRock_Patches --------------------

  [Test]
  public void MineRockPatches_Damage_ReturnsFalseWhenViewInvalidOrHitAreasMissing()
  {
    var hit = new HitData();

    var noView = CreateMineRock(withValidView: false);
    Assert.That(MineRock_Patches.Damage(noView, hit), Is.False);

    var invalidView = CreateMineRock(withValidView: true);
    NViewValidMap[(ZNetView)MineRockNViewField.GetValue(invalidView)!] = false;
    Assert.That(MineRock_Patches.Damage(invalidView, hit), Is.False);

    var noAreas = CreateMineRock(withValidView: true, withHitAreas: false);
    Assert.That(MineRock_Patches.Damage(noAreas, hit), Is.False);

    Assert.That(RpcCalls, Is.Empty);
  }

  [Test]
  public void MineRockPatches_Damage_DirectCollider_InvokesRpcOnlyForValidAreaIndex()
  {
    var rock = CreateMineRock();
    var childGo = new GameObject("RockArea");
    childGo.transform.SetParent(rock.transform, false);
    var col = childGo.AddComponent<BoxCollider>();

    var hit = new HitData { m_hitCollider = col, m_radius = 0f };

    // Invalid area index -> logs debug, does not send RPC
    AreaIndexMap[col] = -1;
    Assert.That(MineRock_Patches.Damage(rock, hit), Is.False);
    Assert.That(RpcCalls, Is.Empty);

    // Valid area index -> sends RPC_Damage(hit, areaIndex)
    AreaIndexMap[col] = 3;
    Assert.That(MineRock_Patches.Damage(rock, hit), Is.False);
    Assert.That(RpcCalls.Count, Is.EqualTo(1));
    Assert.That(RpcCalls[0].View, Is.SameAs((ZNetView)MineRockNViewField.GetValue(rock)!));
    Assert.That(RpcCalls[0].RpcName, Is.EqualTo("RPC_Damage"));
    Assert.That(RpcCalls[0].Args[0], Is.SameAs(hit));
    Assert.That(RpcCalls[0].Args[1], Is.EqualTo(3));
  }

  [Test]
  public void MineRockPatches_Damage_SphereOverlap_ClampsBufferOverflowAndMatchesChildAndGrandchild()
  {
    var rock = CreateMineRock();

    // Direct child collider (valid area 1)
    var childGo = new GameObject("Child");
    childGo.transform.SetParent(rock.transform, false);
    var childCol = childGo.AddComponent<BoxCollider>();
    AreaIndexMap[childCol] = 1;

    // Grandchild collider (valid area 2)
    var midGo = new GameObject("Mid");
    midGo.transform.SetParent(rock.transform, false);
    var grandChildGo = new GameObject("GrandChild");
    grandChildGo.transform.SetParent(midGo.transform, false);
    var grandChildCol = grandChildGo.AddComponent<BoxCollider>();
    AreaIndexMap[grandChildCol] = 2;

    // Unrelated collider (ignored)
    var otherParent = new GameObject("OtherParent");
    var otherGo = new GameObject("OtherChild");
    otherGo.transform.SetParent(otherParent.transform, false);
    var otherCol = otherGo.AddComponent<BoxCollider>();
    AreaIndexMap[otherCol] = 9;

    // Rootless collider (parent == null -> skipped)
    var rootlessGo = new GameObject("Rootless");
    var rootlessCol = rootlessGo.AddComponent<BoxCollider>();

    MineRockTempCollidersField.SetValue(null, new Collider[5]);
    _overlapResults = new Collider?[] { null, rootlessCol, otherCol, childCol, grandChildCol };
    // Simulate Unity OverlapSphereNonAlloc returning more hits than buffer length (regression)
    _overlapReturnOverride = 99;

    var hit = new HitData { m_hitCollider = null, m_point = new Vector3(1f, 2f, 3f), m_radius = 0f };
    Assert.That(MineRock_Patches.Damage(rock, hit), Is.False);
    // Default fallback radius when hit.m_radius <= 0 is 0.05f
    Assert.That(_lastOverlapRadius, Is.EqualTo(0.05f).Within(1e-5f));
    Assert.That(RpcCalls.Count, Is.EqualTo(2));
    Assert.That(RpcCalls[0].Args[1], Is.EqualTo(1));
    Assert.That(RpcCalls[1].Args[1], Is.EqualTo(2));

    // When m_allDestroyed becomes true mid-loop, stops immediately after first RPC
    RpcCalls.Clear();
    _overlapReturnOverride = -1;
    _onAreaIndexCallback = _ => MineRockAllDestroyedField.SetValue(rock, true);
    hit = new HitData { m_hitCollider = childCol, m_radius = 2.5f };
    Assert.That(MineRock_Patches.Damage(rock, hit), Is.False);
    Assert.That(_lastOverlapRadius, Is.EqualTo(2.5f).Within(1e-5f));
    Assert.That(RpcCalls.Count, Is.EqualTo(1));
  }

  [Test]
  public void MineRockPatches_Damage_SphereOverlap_WithNoValidAreas_LogsAndReturnsFalse()
  {
    var rock = CreateMineRock();
    var childGo = new GameObject("IgnoredChild");
    childGo.transform.SetParent(rock.transform, false);
    var childCol = childGo.AddComponent<BoxCollider>();
    AreaIndexMap[childCol] = -1;

    _overlapResults = new Collider?[] { childCol };
    var hit = new HitData { m_hitCollider = null, m_point = Vector3.zero, m_radius = 1.0f };

    Assert.That(MineRock_Patches.Damage(rock, hit), Is.False);
    Assert.That(RpcCalls, Is.Empty);
  }

  // -------------------- RPCRegistryDebugger_Patches --------------------

#if DEBUG
  [Test]
  public void RPCRegistryDebuggerPatches_LogsMissingRpcFromRegistryCacheOrLastRouted()
  {
    var logs = new List<(LogLevel Level, string Message)>();
    LoggerProvider.ResetForTesting();
    LoggerProvider.FallbackLogSink = (lvl, msg) => logs.Add((lvl, msg));

    var handleMethod = typeof(RPCRegistryDebugger_Patches)
      .GetMethod("ZNetView_HandleRoutedRPC_InjectRPC", AnyStatic)!;
    var nviewGo = new GameObject("RpcView");
    var nview = nviewGo.AddComponent<ZNetView>();
    var functions = Activator.CreateInstance(NViewFunctionsField.FieldType)!;
    NViewFunctionsField.SetValue(nview, functions);

    // Null rpcData -> no log
    handleMethod.Invoke(null, new object?[] { nview, null });
    Assert.That(logs, Is.Empty);

    // Unregistered hash with empty lastRoutedRPCName -> no log
    var unknownRpcName = $"VV_Unknown_{Guid.NewGuid():N}";
    var unknownData = new ZRoutedRpc.RoutedRPCData { m_methodHash = PowerPrefabNames.GetStableHashCode(unknownRpcName) };
    handleMethod.Invoke(null, new object?[] { nview, unknownData });
    Assert.That(logs, Is.Empty);

    // Known via RPCManager.RPCHashIdsToHashNames
    var managedName = $"VV_Managed_{Guid.NewGuid():N}";
    var managedHash = PowerPrefabNames.GetStableHashCode(managedName);
    RPCManager.RPCHashIdsToHashNames[managedHash] = managedName;
    try
    {
      handleMethod.Invoke(null, new object?[] { nview, new ZRoutedRpc.RoutedRPCData { m_methodHash = managedHash } });
      Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
        l => l.Message.Contains($"Detected missing registered RPC method for {managedName}")));
    }
    finally
    {
      RPCManager.RPCHashIdsToHashNames.Remove(managedHash);
    }

    // Recorded via ZRoutedRpc_ZNet_InvokeRoutedRPC (both new hash and duplicate hash path)
    var routedName = $"VV_Routed_{Guid.NewGuid():N}";
    var routedHash = PowerPrefabNames.GetStableHashCode(routedName);
    RPCRegistryDebugger_Patches.ZRoutedRpc_ZNet_InvokeRoutedRPC(1L, ZDOID.None, routedName, Array.Empty<object>());
    RPCRegistryDebugger_Patches.ZRoutedRpc_ZNet_InvokeRoutedRPC(2L, ZDOID.None, routedName, Array.Empty<object>());
    logs.Clear();

    handleMethod.Invoke(null, new object?[] { nview, new ZRoutedRpc.RoutedRPCData { m_methodHash = routedHash } });
    Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
      l => l.Message.Contains($"Detected missing registered RPC method for {routedName}")));

    // Fallback to lastRoutedRPCName when hash not in either map
    logs.Clear();
    handleMethod.Invoke(null, new object?[] { nview, unknownData });
    Assert.That(logs, Has.Some.Matches<(LogLevel Level, string Message)>(
      l => l.Message.Contains($"lastRoutedRPC: {routedName}")));
  }
#endif

  // -------------------- NearestTargetScanManager (NearestTargetTracker.cs) --------------------

  [Test]
  public void NearestTargetScanManager_AwakeAndFixedUpdate_ScansOnlyCharactersAfterInterval()
  {
    var trackerGo = new GameObject("NearestTargetScanManager");
    var skipPlayer = AccessTools.Method(typeof(Player), "FixedUpdate");
    if (skipPlayer != null) _harmony.Patch(skipPlayer, prefix: new HarmonyMethod(typeof(VehicleCorePatchesAndTrackerTests), nameof(SkipPrefix)));
    var tracker = trackerGo.AddComponent<NearestTargetScanManager>();
    tracker.scanRadius = 15f;

    // Awake sets Instance and computes layer mask for "character" (layer 9)
    Assert.That(NearestTargetScanManager.Instance, Is.SameAs(tracker));

    var playerGo = new GameObject("LocalPlayer");
    playerGo.transform.position = new Vector3(4f, 0f, 8f);
    var player = playerGo.AddComponent<Player>();
    Player.m_localPlayer = player;

    var enemyGo = new GameObject("Enemy");
    var enemyCol = enemyGo.AddComponent<BoxCollider>();
    var enemyChar = enemyGo.AddComponent<Character>();

    var propGo = new GameObject("Prop");
    var propCol = propGo.AddComponent<BoxCollider>();

    _overlapResults = new Collider?[] { enemyCol, propCol };

    // Missing ZNet / ZNetScene / Game prevents scanning
    _unity.StepFixedUpdate(1.5f);
    Assert.That(tracker.CachedCharacters, Is.Empty);

    ZNetInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
    ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
    GameInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(Game)));

    // Before scanInterval (1f) elapses, no scan occurs
    _unity.Registry.TimeSeconds = 0.5f;
    _unity.StepFixedUpdate(0.02f);
    Assert.That(tracker.CachedCharacters, Is.Empty);

    // Null localPlayer guards scan safely
    Player.m_localPlayer = null;
    _unity.Registry.TimeSeconds = 1.2f;
    _unity.StepFixedUpdate(0.02f);
    Assert.That(tracker.CachedCharacters, Is.Empty);

    // Valid player and elapsed interval scans and caches only Character colliders
    Player.m_localPlayer = player;
    _unity.Registry.TimeSeconds = 1.5f;
    _unity.StepFixedUpdate(0.02f);

    Assert.That(_lastOverlapOrigin, Is.EqualTo(new Vector3(4f, 0f, 8f)));
    Assert.That(_lastOverlapRadius, Is.EqualTo(15f));
    Assert.That(_lastOverlapMask, Is.EqualTo(1 << 9));
    Assert.That(tracker.CachedCharacters.Count, Is.EqualTo(1));
    Assert.That(tracker.CachedCharacters[0], Is.SameAs(enemyChar));

    // Subsequent scan after interval clears previous list
    _overlapResults = Array.Empty<Collider?>();
    _unity.Registry.TimeSeconds = 3.0f;
    _unity.StepFixedUpdate(0.02f);
    Assert.That(tracker.CachedCharacters, Is.Empty);
  }
}
