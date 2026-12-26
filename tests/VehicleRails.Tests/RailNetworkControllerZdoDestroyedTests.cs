using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.RailSystem;

/// <summary>
/// Regression and coverage tests for <see cref="RailNetworkController.HandleZdoDestroyed"/>
/// and <see cref="RailNetworkController.Server_RemoveStation"/>.
/// Verifies that destroying a station ZDO does not recursively re-enter
/// <see cref="ZDOMan.DestroyZDO"/> and cause a <see cref="StackOverflowException"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class RailNetworkControllerZdoDestroyedTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly MethodInfo GetStableHashCodeMethod =
    AccessTools.Method("StringExtensionMethods:GetStableHashCode", new[] { typeof(string) })!;

  private static int StableHash(string value) => (int)GetStableHashCodeMethod.Invoke(null, new object[] { value })!;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private ZNet? _prevZNet;
  private ZDOMan? _prevZdoMan;
  private RailNetworkController _controller = null!;

  private static bool _isServer;
  private static DateTime _serverTime;
  private static long _sessionId;
  private static readonly Dictionary<ZDOID, ZDO> ZdosById = new();
  private static readonly Dictionary<ZDO, int> ZdoPrefabs = new();
  private static readonly Dictionary<ZDO, bool> ZdoValid = new();
  private static readonly Dictionary<ZDO, bool> ZdoOwner = new();
  private static readonly Dictionary<ZDO, Vector3> ZdoPositions = new();
  private static readonly Dictionary<(ZDO, string), string> ZdoStrings = new();
  private static readonly List<ZDO> DestroyedZdos = new();
  private static Action<ZDO>? _onDestroyZdo;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harmony = new Harmony($"test.railnetworkcontroller.zdodestroyed.{Guid.NewGuid():N}");

    _prevZNet = GetStaticField<ZNet?>(typeof(ZNet), "m_instance");
    _prevZdoMan = GetStaticField<ZDOMan?>(typeof(ZDOMan), "s_instance");

    _isServer = true;
    _serverTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    _sessionId = 42L;
    ZdosById.Clear();
    ZdoPrefabs.Clear();
    ZdoValid.Clear();
    ZdoOwner.Clear();
    ZdoPositions.Clear();
    ZdoStrings.Clear();
    DestroyedZdos.Clear();
    _onDestroyZdo = null;

    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(ZNet_IsServer_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetTime)), nameof(ZNet_GetTime_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID)), nameof(ZDOMan_GetSessionID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }), nameof(ZDOMan_GetZDO_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.DestroyZDO), new[] { typeof(ZDO) }), nameof(ZDOMan_DestroyZDO_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPrefab)), nameof(ZDO_GetPrefab_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)), nameof(ZDO_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)), nameof(ZDO_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner), new[] { typeof(long) }), nameof(ZDO_SetOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)), nameof(ZDO_GetPosition_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }), nameof(ZDO_GetString_String_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailZdoMigration), nameof(RailZdoMigration.MigrateIfNeeded), new[] { typeof(ZDO) }), nameof(RailZdoMigration_MigrateIfNeeded_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.BroadcastSnapshot)), nameof(RailSystemRPC_BroadcastSnapshot_Prefix));

    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    SetStaticField(typeof(ZNet), "m_instance", znet);

    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    var objectsByIdField = typeof(ZDOMan).GetField("m_objectsByID", AnyMember);
    Assert.That(objectsByIdField, Is.Not.Null);
    objectsByIdField!.SetValue(zdoMan, ZdosById);
    SetStaticField(typeof(ZDOMan), "s_instance", zdoMan);

    var go = new GameObject("RailNetworkControllerTest");
    _controller = go.AddComponent<RailNetworkController>();
  }

  [TearDown]
  public void TearDown()
  {
    _onDestroyZdo = null;
    _harmony.UnpatchAll(_harmony.Id);
    SetStaticField(typeof(ZNet), "m_instance", _prevZNet);
    SetStaticField(typeof(ZDOMan), "s_instance", _prevZdoMan);
    _harness.Dispose();
  }

  [Test]
  public void HandleZdoDestroyed_StationZdo_DoesNotRecurseIntoDestroyZDO()
  {
    var stationId = "station_alpha";
    var uid = new ZDOID(100, 1);
    var stationZdo = CreateFakeZdo(uid, StableHash(PrefabNames.VehicleStation), stationId, RailZdoVars.RailStationId);

    _controller.Simulation.Graph.AddOrUpdateStation(
      new VehicleStationData(stationId, "Alpha", Vector3.zero, 0f, "", "default", Vector3.zero),
      out _);
    GetPrivateDict<string, ZDOID>(_controller, "_stationZdoIds")[stationId] = uid;

    // Simulate RailNetwork_Patches.ZDOMan_DestroyZDO_RemoveRailEntities prefix:
    // if Server_RemoveStation calls ZDOMan.DestroyZDO again, this would recurse infinitely.
    var destroyCallCount = 0;
    _onDestroyZdo = zdo =>
    {
      destroyCallCount++;
      Assert.That(destroyCallCount, Is.LessThan(5), "Infinite recursion detected in ZDOMan.DestroyZDO -> HandleZdoDestroyed!");
      _controller.HandleZdoDestroyed(zdo);
    };

    _controller.HandleZdoDestroyed(stationZdo);

    Assert.That(destroyCallCount, Is.EqualTo(0), "HandleZdoDestroyed must not call ZDOMan.DestroyZDO for a ZDO that is already being destroyed.");
    Assert.That(_controller.Simulation.Graph.Stations.ContainsKey(stationId), Is.False);
    Assert.That(GetPrivateDict<string, ZDOID>(_controller, "_stationZdoIds").ContainsKey(stationId), Is.False);
  }

  [Test]
  public void Server_RemoveStation_DestroyBackingZdo_ReenteringHandleZdoDestroyedDoesNotRecurse()
  {
    var stationId = "station_beta";
    var uid = new ZDOID(100, 2);
    var stationZdo = CreateFakeZdo(uid, StableHash(PrefabNames.VehicleStation), stationId, RailZdoVars.RailStationId, isOwner: false);

    _controller.Simulation.Graph.AddOrUpdateStation(
      new VehicleStationData(stationId, "Beta", new Vector3(10f, 0f, 0f), 0f, "", "default", Vector3.zero),
      out _);
    GetPrivateDict<string, ZDOID>(_controller, "_stationZdoIds")[stationId] = uid;

    var destroyCallCount = 0;
    _onDestroyZdo = zdo =>
    {
      destroyCallCount++;
      Assert.That(destroyCallCount, Is.LessThan(5), "Infinite recursion detected when Server_RemoveStation destroys backing ZDO!");
      // Mimic ZDOMan.DestroyZDO prefix calling HandleZdoDestroyed while ZDO is still valid.
      _controller.HandleZdoDestroyed(zdo);
    };

    _controller.Server_RemoveStation(stationId, destroyBackingZdo: true);

    Assert.That(destroyCallCount, Is.EqualTo(1));
    Assert.That(DestroyedZdos, Has.Count.EqualTo(1));
    Assert.That(DestroyedZdos[0], Is.SameAs(stationZdo));
    Assert.That(ZdoOwner[stationZdo], Is.True, "Non-owner station ZDO should be claimed before DestroyZDO.");
    Assert.That(_controller.Simulation.Graph.Stations.ContainsKey(stationId), Is.False);
  }

  [Test]
  public void Server_RemoveStation_FindsUnmappedZdoByObjectsById_AndResetsAffectedCarsAndLines()
  {
    var stationA = "station_a";
    var uidB = new ZDOID(200, 5);
    // Station ZDO has empty RailStationId string, so fallback station_{userId}_{id} is used.
    var fallbackStationId = $"station_{uidB.UserID}_{uidB.ID}";
    var stationBZdo = CreateFakeZdo(uidB, StableHash(PrefabNames.VehicleStation), string.Empty, RailZdoVars.RailStationId);

    _controller.Simulation.Graph.MinPylonTowersPerLine = 0;
    _controller.Simulation.Graph.AddOrUpdateStation(
      new VehicleStationData(stationA, "A", Vector3.zero, 0f, "", "default", Vector3.zero),
      out _);
    _controller.Simulation.Graph.AddOrUpdateStation(
      new VehicleStationData(fallbackStationId, "B", new Vector3(50f, 0f, 0f), 0f, "", "default", Vector3.zero),
      out _);
    _controller.Simulation.Graph.AddOrUpdateLine("line_1", stationA, fallbackStationId, Array.Empty<Vector3>(), out _, out _);
    _controller.Simulation.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car_1",
      CurrentStationId = fallbackStationId
    });

    _controller.Server_RemoveStation(fallbackStationId, destroyBackingZdo: true);

    Assert.That(DestroyedZdos, Has.Count.EqualTo(1));
    Assert.That(DestroyedZdos[0], Is.SameAs(stationBZdo));
    Assert.That(_controller.Simulation.Graph.Stations.ContainsKey(fallbackStationId), Is.False);
    Assert.That(_controller.Simulation.Cars["car_1"].CurrentStationId, Is.Empty);
  }

  [Test]
  public void Server_RemoveStation_EmptyStationId_IsNoOp()
  {
    _controller.Server_RemoveStation(string.Empty);
    Assert.That(DestroyedZdos, Is.Empty);
  }

  [Test]
  public void HandleZdoDestroyed_NullOrNonServer_IsNoOp()
  {
    _controller.HandleZdoDestroyed(null!);

    _isServer = false;
    var uid = new ZDOID(100, 9);
    var stationZdo = CreateFakeZdo(uid, StableHash(PrefabNames.VehicleStation), "station_keep", RailZdoVars.RailStationId);
    _controller.Simulation.Graph.AddOrUpdateStation(
      new VehicleStationData("station_keep", "Keep", Vector3.zero, 0f, "", "default", Vector3.zero),
      out _);

    _controller.HandleZdoDestroyed(stationZdo);

    Assert.That(_controller.Simulation.Graph.Stations.ContainsKey("station_keep"), Is.True);
  }

  [Test]
  public void HandleZdoDestroyed_StationCarAndPole_FallbackLookupByZdoId()
  {
    var stationUid = new ZDOID(300, 1);
    var carUid = new ZDOID(300, 2);
    var poleUid = new ZDOID(300, 3);

    var stationZdo = CreateFakeZdo(stationUid, StableHash(PrefabNames.VehicleStation), string.Empty, RailZdoVars.RailStationId);
    var carZdo = CreateFakeZdo(carUid, StableHash(PrefabNames.RailVehicle), string.Empty, RailZdoVars.RailCarId);
    var poleZdo = CreateFakeZdo(poleUid, StableHash(RailPrefabNames.RailRelaySpire), string.Empty, RailZdoVars.RailPoleId, position: new Vector3(5f, 0f, 5f));

    _controller.Simulation.Graph.AddOrUpdateStation(
      new VehicleStationData("st_fallback", "Fallback", Vector3.zero, 0f, "", "default", Vector3.zero),
      out _);
    _controller.Simulation.RegisterOrUpdateCar(new RailCarState { CarId = "car_fallback" });
    _controller.Simulation.RegisterOrUpdatePylonTower(new RailPylonTowerData { PoleId = "pole_fallback", Position = new Vector3(5f, 0f, 5f) });

    GetPrivateDict<string, ZDOID>(_controller, "_stationZdoIds")["st_fallback"] = stationUid;
    GetPrivateDict<string, ZDOID>(_controller, "_carZdoIds")["car_fallback"] = carUid;
    GetPrivateDict<string, ZDOID>(_controller, "_poleZdoIds")["pole_fallback"] = poleUid;

    _controller.HandleZdoDestroyed(stationZdo);
    _controller.HandleZdoDestroyed(carZdo);
    _controller.HandleZdoDestroyed(poleZdo);

    Assert.That(_controller.Simulation.Graph.Stations.ContainsKey("st_fallback"), Is.False);
    Assert.That(_controller.Simulation.Cars.ContainsKey("car_fallback"), Is.False);
    Assert.That(GetPrivateDict<string, ZDOID>(_controller, "_poleZdoIds").ContainsKey("pole_fallback"), Is.False);
  }

  private static ZDO CreateFakeZdo(ZDOID uid, int prefabHash, string idValue, string idKey, bool isOwner = true, Vector3? position = null)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdosById[uid] = zdo;
    ZdoPrefabs[zdo] = prefabHash;
    ZdoValid[zdo] = true;
    ZdoOwner[zdo] = isOwner;
    ZdoPositions[zdo] = position ?? Vector3.zero;
    if (!string.IsNullOrEmpty(idValue))
      ZdoStrings[(zdo, idKey)] = idValue;
    return zdo;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    var prefix = typeof(RailNetworkControllerZdoDestroyedTests).GetMethod(prefixName, AnyMember);
    Assert.That(prefix, Is.Not.Null, $"Prefix method {prefixName} not found.");
    _harmony.Patch(target, prefix: new HarmonyMethod(prefix));
  }

  private static T GetStaticField<T>(Type type, string fieldName)
  {
    var field = type.GetField(fieldName, AnyMember);
    Assert.That(field, Is.Not.Null, $"Field {type.Name}.{fieldName} not found.");
    return (T)field!.GetValue(null)!;
  }

  private static void SetStaticField(Type type, string fieldName, object? value)
  {
    var field = type.GetField(fieldName, AnyMember);
    Assert.That(field, Is.Not.Null, $"Field {type.Name}.{fieldName} not found.");
    field!.SetValue(null, value);
  }

  private static Dictionary<TKey, TValue> GetPrivateDict<TKey, TValue>(object instance, string fieldName)
    where TKey : notnull
  {
    var field = instance.GetType().GetField(fieldName, AnyMember);
    Assert.That(field, Is.Not.Null, $"Field {fieldName} not found.");
    return (Dictionary<TKey, TValue>)field!.GetValue(instance)!;
  }

  private static bool ZNet_IsServer_Prefix(ref bool __result)
  {
    __result = _isServer;
    return false;
  }

  private static bool ZNet_GetTime_Prefix(ref DateTime __result)
  {
    __result = _serverTime;
    return false;
  }

  private static bool ZDOMan_GetSessionID_Prefix(ref long __result)
  {
    __result = _sessionId;
    return false;
  }

  private static bool ZDOMan_GetZDO_Prefix(ZDOID id, ref ZDO? __result)
  {
    ZdosById.TryGetValue(id, out __result);
    return false;
  }

  private static bool ZDOMan_DestroyZDO_Prefix(ZDO zdo)
  {
    DestroyedZdos.Add(zdo);
    _onDestroyZdo?.Invoke(zdo);
    return false;
  }

  private static bool ZDO_GetPrefab_Prefix(ZDO __instance, ref int __result)
  {
    ZdoPrefabs.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool ZDO_IsValid_Prefix(ZDO __instance, ref bool __result)
  {
    ZdoValid.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool ZDO_IsOwner_Prefix(ZDO __instance, ref bool __result)
  {
    ZdoOwner.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool ZDO_SetOwner_Prefix(ZDO __instance, long uid)
  {
    ZdoOwner[__instance] = true;
    return false;
  }

  private static bool ZDO_GetPosition_Prefix(ZDO __instance, ref Vector3 __result)
  {
    ZdoPositions.TryGetValue(__instance, out __result);
    return false;
  }

  private static bool ZDO_GetString_String_Prefix(ZDO __instance, string name, string defaultValue, ref string __result)
  {
    __result = ZdoStrings.TryGetValue((__instance, name), out var value) ? value : defaultValue;
    return false;
  }

  private static bool RailZdoMigration_MigrateIfNeeded_Prefix() => false;

  private static bool RailSystemRPC_BroadcastSnapshot_Prefix() => false;
}
