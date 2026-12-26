using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using PowerSystem.Compute;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils.Power;
using ZdoWatcher;

namespace ValheimVehicles.Tests.RailSystem;

/// <summary>
/// Shared NUnity + Harmony test harness for <see cref="RailNetworkController"/> tests.
/// Provides deterministic in-memory fakes for Valheim ZNet, ZDOMan, ZDO, PowerSystem, and RPC boundaries.
/// </summary>
public abstract class RailNetworkControllerTestBase
{
  protected const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly MethodInfo GetStableHashCodeMethod =
    AccessTools.Method("StringExtensionMethods:GetStableHashCode", new[] { typeof(string) })!;

  protected static int StableHash(string value) =>
    (int)GetStableHashCodeMethod.Invoke(null, new object[] { value })!;

  protected UnityTestHarness Harness = null!;
  protected Harmony Harmony = null!;
  protected RailNetworkController Controller = null!;

  private ZNet? _prevZNet;
  private ZDOMan? _prevZdoMan;
  private bool _prevIsSinglePlayer;
  private static readonly FieldInfo? PowerSetZdoFloatField =
    typeof(PowerNetworkService).GetField("SetZdoFloat", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private Action<ZDO, string, float>? _prevSetZdoFloat;

  protected static bool IsServer;
  protected static DateTime ServerTime;
  protected static long SessionId;
  protected static string WorldName = "TestWorld";
  protected static long WorldUid = 12345L;
  protected static List<ZNetPeer> Peers = new();
  protected static readonly Dictionary<ZDOID, ZDO> ZdosById = new();
  protected static readonly Dictionary<ZDO, int> ZdoPrefabs = new();
  protected static readonly Dictionary<ZDO, bool> ZdoValid = new();
  protected static readonly Dictionary<ZDO, bool> ZdoOwner = new();
  protected static readonly Dictionary<ZDO, Vector3> ZdoPositions = new();
  protected static readonly Dictionary<ZDO, Quaternion> ZdoRotations = new();
  protected static readonly Dictionary<(ZDO, string), string> ZdoStrings = new();
  protected static readonly Dictionary<(ZDO, string), int> ZdoInts = new();
  protected static readonly Dictionary<(ZDO, int), int> ZdoHashInts = new();
  protected static readonly Dictionary<(ZDO, string), float> ZdoFloats = new();
  protected static readonly Dictionary<(ZDO, string), bool> ZdoBools = new();
  protected static readonly Dictionary<(ZDO, string), Vector3> ZdoVec3s = new();
  protected static readonly Dictionary<ZDO, int> PersistentIds = new();
  protected static readonly List<ZDO> DestroyedZdos = new();
  protected static readonly List<ZDOID> ForceSentZdos = new();
  protected static readonly List<(RailNetworkSnapshot Snapshot, long Peer)> BroadcastedSnapshots = new();
  protected static int FullSyncRequestCount;
  protected static readonly List<PowerStorageData> FakeStorages = new();
  protected static readonly Dictionary<string, PowerSimulationData> FakePowerNetworks = new(StringComparer.Ordinal);
  protected static readonly Dictionary<string, List<ZDO>> FakeClusterNetworks = new(StringComparer.Ordinal);

  [SetUp]
  public void BaseSetUp()
  {
    Harness = new UnityTestHarness();
    Harmony = new Harmony($"test.railnetworkcontroller.{GetType().Name}.{Guid.NewGuid():N}");

    _prevZNet = GetStaticField<ZNet?>(typeof(ZNet), "m_instance");
    _prevZdoMan = GetStaticField<ZDOMan?>(typeof(ZDOMan), "s_instance");
    _prevIsSinglePlayer = ZNet.IsSinglePlayer;

    IsServer = true;
    ServerTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    SessionId = 42L;
    WorldName = "TestWorld";
    WorldUid = 12345L;
    Peers = new List<ZNetPeer>();
    ZdosById.Clear();
    ZdoPrefabs.Clear();
    ZdoValid.Clear();
    ZdoOwner.Clear();
    ZdoPositions.Clear();
    ZdoRotations.Clear();
    ZdoStrings.Clear();
    ZdoInts.Clear();
    ZdoHashInts.Clear();
    ZdoFloats.Clear();
    ZdoBools.Clear();
    ZdoVec3s.Clear();
    PersistentIds.Clear();
    DestroyedZdos.Clear();
    ForceSentZdos.Clear();
    BroadcastedSnapshots.Clear();
    FullSyncRequestCount = 0;
    FakeStorages.Clear();
    FakePowerNetworks.Clear();
    FakeClusterNetworks.Clear();
    RailPylonTowerComponent.ActivePoles.Clear();
    VehicleStationComponent.ActiveById.Clear();
    RailCarMovementDriver.ActiveDrivers.Clear();

    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(ZNet_IsServer_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetTime)), nameof(ZNet_GetTime_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetWorldName)), nameof(ZNet_GetWorldName_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetWorldUID)), nameof(ZNet_GetWorldUID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetPeers)), nameof(ZNet_GetPeers_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetPeer), nameof(ZNetPeer.IsReady)), nameof(ZNetPeer_IsReady_Prefix));

    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID)), nameof(ZDOMan_GetSessionID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }), nameof(ZDOMan_GetZDO_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.DestroyZDO), new[] { typeof(ZDO) }), nameof(ZDOMan_DestroyZDO_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.ForceSendZDO), new[] { typeof(ZDOID) }), nameof(ZDOMan_ForceSendZDO_Prefix));

    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPrefab)), nameof(ZDO_GetPrefab_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)), nameof(ZDO_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)), nameof(ZDO_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner), new[] { typeof(long) }), nameof(ZDO_SetOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)), nameof(ZDO_GetPosition_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetPosition), new[] { typeof(Vector3) }), nameof(ZDO_SetPosition_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetRotation)), nameof(ZDO_GetRotation_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetRotation), new[] { typeof(Quaternion) }), nameof(ZDO_SetRotation_Prefix));

    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }), nameof(ZDO_GetString_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(string) }), nameof(ZDO_SetString_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }), nameof(ZDO_GetInt_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(int) }), nameof(ZDO_SetInt_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }), nameof(ZDO_GetIntHash_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(int), typeof(int) }), nameof(ZDO_SetIntHash_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }), nameof(ZDO_GetFloat_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(float) }), nameof(ZDO_SetFloat_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }), nameof(ZDO_GetBool_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(bool) }), nameof(ZDO_SetBool_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetVec3), new[] { typeof(string), typeof(Vector3) }), nameof(ZDO_GetVec3_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(Vector3) }), nameof(ZDO_SetVec3_Prefix));

    PatchPrefix(AccessTools.Method(typeof(RailZdoMigration), nameof(RailZdoMigration.MigrateIfNeeded), new[] { typeof(ZDO) }), nameof(RailZdoMigration_MigrateIfNeeded_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.BroadcastSnapshot), new[] { typeof(RailNetworkSnapshot), typeof(long) }), nameof(RailSystemRPC_BroadcastSnapshot_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailSystemRPC), nameof(RailSystemRPC.RequestFullSync)), nameof(RailSystemRPC_RequestFullSync_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetPersistentID), new[] { typeof(ZDO), typeof(int).MakeByRefType() }), nameof(ZdoWatchController_GetPersistentID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(PowerSystemRegistry), nameof(PowerSystemRegistry.GetAllStorages)), nameof(PowerSystemRegistry_GetAllStorages_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PowerSystemClusterManager), nameof(PowerSystemClusterManager.Networks)), nameof(PowerSystemClusterManager_Networks_Prefix));
    PatchPrefix(AccessTools.Method(typeof(PowerSystemClusterManager), nameof(PowerSystemClusterManager.TryBuildPowerNetworkSimData)), nameof(PowerSystemClusterManager_TryBuildPowerNetworkSimData_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ValheimExtensions), nameof(ValheimExtensions.SetDelta), new[] { typeof(ZDO), typeof(string), typeof(float) }), nameof(ValheimExtensions_SetDelta_Float_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailNameCatalog), nameof(RailNameCatalog.PickUniqueVehicleName)), nameof(RailNameCatalog_PickUniqueVehicleName_Prefix));
    PatchPrefix(AccessTools.Method(typeof(RailNameCatalog), nameof(RailNameCatalog.PickUniqueDockStationName)), nameof(RailNameCatalog_PickUniqueDockStationName_Prefix));

    _prevSetZdoFloat = PowerSetZdoFloatField?.GetValue(null) as Action<ZDO, string, float>;
    PowerSetZdoFloatField?.SetValue(null, (Action<ZDO, string, float>)((zdo, key, val) =>
    {
      if (zdo != null) ZdoFloats[(zdo, key)] = val;
    }));
    InstallFakeZNetAndZdoMan();
    PowerServiceRegistry.Register(PowerNetworkService.Instance);

    // Clear any stale singleton from previous test fixtures before creating our controller.
    typeof(RailNetworkController).GetProperty(nameof(RailNetworkController.Instance), AnyMember)?.SetValue(null, null);
    var go = new GameObject("RailNetworkControllerTest");
    Controller = go.AddComponent<RailNetworkController>();
  }

  [TearDown]
  public void BaseTearDown()
  {
    PowerServiceRegistry.Reset();
    if (_prevSetZdoFloat != null) PowerSetZdoFloatField?.SetValue(null, _prevSetZdoFloat);
    FakeClusterNetworks.Clear();
    RailPylonTowerComponent.ActivePoles.Clear();
    VehicleStationComponent.ActiveById.Clear();
    RailCarMovementDriver.ActiveDrivers.Clear();
    Harmony.UnpatchAll(Harmony.Id);
    typeof(RailNetworkController).GetProperty(nameof(RailNetworkController.Instance), AnyMember)?.SetValue(null, null);
    SetStaticField(typeof(ZNet), "m_instance", _prevZNet);
    SetStaticField(typeof(ZDOMan), "s_instance", _prevZdoMan);
    SetStaticField(typeof(ZNet), "m_isServer", _prevIsSinglePlayer);
    Harness.Dispose();
  }

  protected void InstallFakeZNetAndZdoMan()
  {
    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    var peersField = typeof(ZNet).GetField("m_peers", AnyMember);
    peersField?.SetValue(znet, Peers);
    SetStaticField(typeof(ZNet), "m_instance", znet);

    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    var objectsByIdField = typeof(ZDOMan).GetField("m_objectsByID", AnyMember);
    Assert.That(objectsByIdField, Is.Not.Null);
    objectsByIdField!.SetValue(zdoMan, ZdosById);
    SetStaticField(typeof(ZDOMan), "s_instance", zdoMan);
  }

  protected static void ClearZNetInstance() => SetStaticField(typeof(ZNet), "m_instance", null);
  protected static void ClearZdoManInstance() => SetStaticField(typeof(ZDOMan), "s_instance", null);

  protected static ZDO CreateFakeZdo(
    ZDOID uid,
    int prefabHash,
    Vector3? position = null,
    Quaternion? rotation = null,
    bool isOwner = true,
    bool isValid = true)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdosById[uid] = zdo;
    ZdoPrefabs[zdo] = prefabHash;
    ZdoValid[zdo] = isValid;
    ZdoOwner[zdo] = isOwner;
    ZdoPositions[zdo] = position ?? Vector3.zero;
    ZdoRotations[zdo] = rotation ?? Quaternion.identity;
    return zdo;
  }

  protected static ZNetPeer CreateFakePeer(long uid, bool isReady = true)
  {
    var peer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    peer.m_uid = uid;
    PeerReadyState[peer] = isReady;
    return peer;
  }

  private static readonly Dictionary<ZNetPeer, bool> PeerReadyState = new();

  protected void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} not found.");
    var prefix = typeof(RailNetworkControllerTestBase).GetMethod(prefixName, AnyMember);
    Assert.That(prefix, Is.Not.Null, $"Prefix method {prefixName} not found.");
    Harmony.Patch(target, prefix: new HarmonyMethod(prefix));
  }

  protected static T GetStaticField<T>(Type type, string fieldName)
  {
    var field = type.GetField(fieldName, AnyMember);
    Assert.That(field, Is.Not.Null, $"Field {type.Name}.{fieldName} not found.");
    return (T)field!.GetValue(null)!;
  }

  protected static void SetStaticField(Type type, string fieldName, object? value)
  {
    var field = type.GetField(fieldName, AnyMember);
    if (field != null) field.SetValue(null, value);
  }

  protected static Dictionary<TKey, TValue> GetPrivateDict<TKey, TValue>(object instance, string fieldName)
    where TKey : notnull
  {
    var field = instance.GetType().GetField(fieldName, AnyMember);
    Assert.That(field, Is.Not.Null, $"Field {fieldName} not found.");
    return (Dictionary<TKey, TValue>)field!.GetValue(instance)!;
  }

  protected static object? InvokePrivate(object instance, string methodName, params object?[] args)
  {
    var method = instance.GetType().GetMethod(methodName, AnyMember);
    Assert.That(method, Is.Not.Null, $"Method {methodName} not found.");
    return method!.Invoke(instance, args);
  }

  protected static PowerStorageData CreateFakeStorage(ZDO? zdo, float energy, float capacity)
  {
    var storage = (PowerStorageData)RuntimeHelpers.GetUninitializedObject(typeof(PowerStorageData));
    storage.zdo = zdo!;
    storage.Energy = energy;
    storage.EnergyCapacity = capacity;
    return storage;
  }

  private static bool ZNet_IsServer_Prefix(ref bool __result) { __result = IsServer; return false; }
  private static bool ZNet_GetTime_Prefix(ref DateTime __result) { __result = ServerTime; return false; }
  private static bool ZNet_GetWorldName_Prefix(ref string __result) { __result = WorldName; return false; }
  private static bool ZNet_GetWorldUID_Prefix(ref long __result) { __result = WorldUid; return false; }
  private static bool ZNet_GetPeers_Prefix(ref List<ZNetPeer> __result) { __result = Peers; return false; }
  private static bool ZNetPeer_IsReady_Prefix(ZNetPeer __instance, ref bool __result)
  {
    __result = PeerReadyState.TryGetValue(__instance, out var ready) && ready;
    return false;
  }

  private static bool ZDOMan_GetSessionID_Prefix(ref long __result) { __result = SessionId; return false; }
  private static bool ZDOMan_GetZDO_Prefix(ZDOID __0, ref ZDO? __result) { ZdosById.TryGetValue(__0, out __result); return false; }
  private static bool ZDOMan_DestroyZDO_Prefix(ZDO __0) { DestroyedZdos.Add(__0); return false; }
  private static bool ZDOMan_ForceSendZDO_Prefix(ZDOID __0) { ForceSentZdos.Add(__0); return false; }

  private static bool ZDO_GetPrefab_Prefix(ZDO __instance, ref int __result) { ZdoPrefabs.TryGetValue(__instance, out __result); return false; }
  private static bool ZDO_IsValid_Prefix(ZDO __instance, ref bool __result) { ZdoValid.TryGetValue(__instance, out __result); return false; }
  private static bool ZDO_IsOwner_Prefix(ZDO __instance, ref bool __result) { ZdoOwner.TryGetValue(__instance, out __result); return false; }
  private static bool ZDO_SetOwner_Prefix(ZDO __instance, long __0) { ZdoOwner[__instance] = true; return false; }
  private static bool ZDO_GetPosition_Prefix(ZDO __instance, ref Vector3 __result) { ZdoPositions.TryGetValue(__instance, out __result); return false; }
  private static bool ZDO_SetPosition_Prefix(ZDO __instance, Vector3 __0) { ZdoPositions[__instance] = __0; return false; }
  private static bool ZDO_GetRotation_Prefix(ZDO __instance, ref Quaternion __result)
  {
    __result = ZdoRotations.TryGetValue(__instance, out var r) ? r : Quaternion.identity;
    return false;
  }
  private static bool ZDO_SetRotation_Prefix(ZDO __instance, Quaternion __0) { ZdoRotations[__instance] = __0; return false; }

  private static bool ZDO_GetString_Prefix(ZDO __instance, string __0, string __1, ref string __result)
  {
    __result = ZdoStrings.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetString_Prefix(ZDO __instance, string __0, string __1) { ZdoStrings[(__instance, __0)] = __1; return false; }

  private static bool ZDO_GetInt_Prefix(ZDO __instance, string __0, int __1, ref int __result)
  {
    if (ZdoInts.TryGetValue((__instance, __0), out var v))
    {
      __result = v;
    }
    else if (ZdoHashInts.TryGetValue((__instance, StableHash(__0)), out var hv))
    {
      __result = hv;
    }
    else
    {
      __result = __1;
    }
    return false;
  }
  private static bool ZDO_SetInt_Prefix(ZDO __instance, string __0, int __1) { ZdoInts[(__instance, __0)] = __1; return false; }

  private static bool ZDO_GetIntHash_Prefix(ZDO __instance, int __0, int __1, ref int __result)
  {
    __result = ZdoHashInts.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetIntHash_Prefix(ZDO __instance, int __0, int __1) { ZdoHashInts[(__instance, __0)] = __1; return false; }

  private static bool ZDO_GetFloat_Prefix(ZDO __instance, string __0, float __1, ref float __result)
  {
    __result = ZdoFloats.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetFloat_Prefix(ZDO __instance, string __0, float __1) { ZdoFloats[(__instance, __0)] = __1; return false; }

  private static bool ZDO_GetBool_Prefix(ZDO __instance, string __0, bool __1, ref bool __result)
  {
    __result = ZdoBools.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetBool_Prefix(ZDO __instance, string __0, bool __1) { ZdoBools[(__instance, __0)] = __1; return false; }

  private static bool ZDO_GetVec3_Prefix(ZDO __instance, string __0, Vector3 __1, ref Vector3 __result)
  {
    __result = ZdoVec3s.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }
  private static bool ZDO_SetVec3_Prefix(ZDO __instance, string __0, Vector3 __1) { ZdoVec3s[(__instance, __0)] = __1; return false; }

  private static bool RailZdoMigration_MigrateIfNeeded_Prefix() => false;
  private static bool RailSystemRPC_BroadcastSnapshot_Prefix(RailNetworkSnapshot __0, long __1)
  {
    BroadcastedSnapshots.Add((__0, __1));
    return false;
  }
  private static bool RailSystemRPC_RequestFullSync_Prefix()
  {
    FullSyncRequestCount++;
    return false;
  }
  private static bool ZdoWatchController_GetPersistentID_Prefix(ZDO __0, ref int __1, ref bool __result)
  {
    if (__0 != null && PersistentIds.TryGetValue(__0, out var pid) && pid != 0)
    {
      __1 = pid;
      __result = true;
    }
    else
    {
      __1 = 0;
      __result = false;
    }
    return false;
  }
  private static bool PowerSystemRegistry_GetAllStorages_Prefix(ref IReadOnlyList<PowerStorageData> __result)
  {
    __result = FakeStorages;
    return false;
  }
  private static bool PowerSystemClusterManager_Networks_Prefix(ref IReadOnlyDictionary<string, List<ZDO>> __result)
  {
    __result = FakeClusterNetworks;
    return false;
  }
  private static bool PowerSystemClusterManager_TryBuildPowerNetworkSimData_Prefix(
    string __0,
    ref PowerSimulationData __1,
    ref bool __result)
  {
    if (!string.IsNullOrEmpty(__0) && FakePowerNetworks.TryGetValue(__0, out var simData))
    {
      __1 = simData;
      __result = true;
    }
    else
    {
      __1 = default!;
      __result = false;
    }
    return false;
  }
  private static bool ValheimExtensions_SetDelta_Float_Prefix(ZDO __0, string __1, float __2)
  {
    if (__0 != null) ZdoFloats[(__0, __1)] = __2;
    return false;
  }
  private static bool RailNameCatalog_PickUniqueVehicleName_Prefix(IEnumerable<string> __0, string __1, ref string __result)
  {
    __result = $"RailCar_{__1}";
    return false;
  }
  private static bool RailNameCatalog_PickUniqueDockStationName_Prefix(IEnumerable<string> __0, string __1, ref string __result)
  {
    __result = $"Station_{__1}";
    return false;
  }
}
