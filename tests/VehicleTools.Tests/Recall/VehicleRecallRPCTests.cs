using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using VehicleTools.Components;
using VehicleTools.Controllers;
using VehicleTools.Integrations;
using VehicleTools.Prefabs;
using VehicleTools.RPC;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Services;
using Zolantris.ModUtils.Interfaces;

namespace VehicleTools.Tests.Recall;

[TestFixture]
[NonParallelizable]
public class VehicleRecallRPCTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;

  private static readonly FieldInfo ZNetInstanceField = typeof(ZNet).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZdoManInstanceField = typeof(ZDOMan).GetField("s_instance", AnyMember) ?? typeof(ZDOMan).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcInstanceField = typeof(ZRoutedRpc).GetField("s_instance", AnyMember) ?? typeof(ZRoutedRpc).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcServerField = typeof(ZRoutedRpc).GetField("m_server", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcIdField = typeof(ZRoutedRpc).GetField("m_id", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcPeersField = typeof(ZRoutedRpc).GetField("m_peers", AnyMember)!;
  private static readonly FieldInfo ZRoutedRpcFunctionsField = typeof(ZRoutedRpc).GetField("m_functions", AnyMember)!;
  private static readonly FieldInfo RpcLastInstanceField = typeof(RPCManager).GetField("_lastRoutedRpcInstance", AnyMember)!;
  private static readonly FieldInfo ZdoWatchRegistryField = typeof(ZdoWatchController).GetField("_registry", AnyMember)!;
  private static readonly FieldInfo ZdoPositionField = AccessTools.Field(typeof(ZDO), "m_position")!;
  private static readonly FieldInfo HumanoidInventoryField = typeof(Humanoid).GetField("m_inventory", AnyMember)!;

  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevRoutedRpc;
  private ZdoWatchController? _prevZdoWatch;
  private Player? _prevLocalPlayer;
  private Action<Player, Vector3, Quaternion, int, Vector3>? _prevTeleportCallback;
  private Dictionary<string, RPCEntity>? _origRpcEntities;
  private Dictionary<int, string>? _origRpcHashMap;
  private HashSet<string>? _origRpcNames;
  private bool _origHasRegistered;
  private object? _origLastRoutedRpc;

  private ZNet _znet = null!;
  private ZDOMan _zdoMan = null!;
  private ZRoutedRpc _routedRpc = null!;
  private PersistentIdRegistry _registry = null!;
  private readonly List<ZDO> _createdZdos = new();
  private static readonly Dictionary<ZDOID, ZDO> ZdoById = new();

  private static bool _isServer = true;
  private static bool _teleportToVehicleResult = true;
  private static readonly List<(long Target, string Method, object[] Args)> RpcCalls = new();
  private static readonly List<string> PlayerMessages = new();
  private static readonly List<(Player Player, Vector3 Pos, Quaternion Rot, int VehicleId, Vector3 LocalPos, Quaternion LocalRot, ZDOID BeaconId)> TeleportToVehicleCalls = new();
  private static readonly List<(Player Player, Vector3 Pos, Quaternion Rot, ZDOID ObjectId, int ParentVehicleId)> TeleportToObjectCalls = new();

  private static int _playTransferVfxCalls;

  private static bool PlayTransferVfxPrefix()
  {
    _playTransferVfxCalls++;
    return false;
  }

  private static bool IsTeleportablePrefix(ref bool __result)
  {
    __result = true;
    return false;
  }

  private static bool SkipPrefix() => false;

  private static bool IsServerPrefix(ref bool __result)
  {
    __result = _isServer;
    return false;
  }

  private static bool GetServerPeerIdPrefix(ref long __result)
  {
    __result = 1L;
    return false;
  }

  private static bool GetZdoPrefix(ZDOID id, ref ZDO? __result)
  {
    ZdoById.TryGetValue(id, out __result);
    return false;
  }

  private static bool InvokeRoutedRpcPrefix(long targetPeerID, string methodName, object[] parameters)
  {
    RpcCalls.Add((targetPeerID, methodName, parameters));
    return false;
  }

  private static bool PlayerMessagePrefix(MessageHud.MessageType __0, string __1)
  {
    PlayerMessages.Add(__1);
    return false;
  }

  private static bool TeleportToVehiclePrefix(
    Player player,
    Vector3 targetWorldPos,
    Quaternion targetWorldRot,
    int parentVehicleId,
    Vector3 localBeaconOffset,
    Quaternion localBeaconRotation,
    ZDOID beaconZdoId,
    ref bool __result)
  {
    TeleportToVehicleCalls.Add((player, targetWorldPos, targetWorldRot, parentVehicleId, localBeaconOffset, localBeaconRotation, beaconZdoId));
    __result = _teleportToVehicleResult;
    return false;
  }

  private static bool TeleportToObjectPrefix(
    Player __instance,
    Vector3 pos,
    Quaternion rot,
    ZDOID objectId,
    int parentVehicleId,
    ref bool __result)
  {
    TeleportToObjectCalls.Add((__instance, pos, rot, objectId, parentVehicleId));
    __result = _teleportToVehicleResult;
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.vehicletools.recallrpc.{Guid.NewGuid():N}");

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevRoutedRpc = ZRoutedRpcInstanceField.GetValue(null);
    _prevZdoWatch = ZdoWatchController.Instance;
    _prevLocalPlayer = Player.m_localPlayer;
    _prevTeleportCallback = VehicleRecallController.OnTeleportExecuteRequested;

    _origRpcEntities = new Dictionary<string, RPCEntity>(RPCManager.rpcEntities);
    _origRpcHashMap = new Dictionary<int, string>(RPCManager.RPCHashIdsToHashNames);
    _origRpcNames = new HashSet<string>(RPCManager.registeredRpcNames);
    _origHasRegistered = RPCManager.HasRegistered;
    _origLastRoutedRpc = RpcLastInstanceField?.GetValue(null);

    RPCManager.rpcEntities.Clear();
    RPCManager.RPCHashIdsToHashNames.Clear();
    RPCManager.registeredRpcNames.Clear();
    RPCManager.HasRegistered = false;
    RpcLastInstanceField?.SetValue(null, null);
    VehicleRecallRPC.ResetRegisteredEntitiesForTests();

    _isServer = true;
    _teleportToVehicleResult = true;
    ZdoById.Clear();
    RpcCalls.Clear();
    PlayerMessages.Clear();
    TeleportToVehicleCalls.Clear();
    TeleportToObjectCalls.Clear();
    _playTransferVfxCalls = 0;
    _createdZdos.Clear();
    VehicleRecallController.ResetCooldowns();
    VehicleRecallController.OnTeleportExecuteRequested = null;
    VehicleRecallBeaconPrefab.ResetCachedPoints();
    FabricationServiceRegistry.Reset();

    var znetGo = new GameObject("ZNetHost");
    _znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    _harness.Registry.RegisterComponent(znetGo, _znet);
    ZNetInstanceField.SetValue(null, _znet);

    _zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(_zdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(_zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(_zdoMan, ZdoById);
    ZdoManInstanceField.SetValue(null, _zdoMan);

    _routedRpc = (ZRoutedRpc)FormatterServices.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedRpcServerField?.SetValue(_routedRpc, true);
    ZRoutedRpcIdField?.SetValue(_routedRpc, 100L);
    ZRoutedRpcPeersField?.SetValue(_routedRpc, new List<ZNetPeer>());
    if (ZRoutedRpcFunctionsField != null)
    {
      ZRoutedRpcFunctionsField.SetValue(_routedRpc, Activator.CreateInstance(ZRoutedRpcFunctionsField.FieldType));
    }
    ZRoutedRpcInstanceField.SetValue(null, _routedRpc);

    var watchGo = new GameObject("ZdoWatch");
    watchGo.SetActive(false);
    var watch = (ZdoWatchController)FormatterServices.GetUninitializedObject(typeof(ZdoWatchController));
    _harness.Registry.RegisterComponent(watchGo, watch);
    _registry = new PersistentIdRegistry();
    ZdoWatchRegistryField.SetValue(watch, _registry);
    ZdoWatchController.Instance = watch;

    var skip = new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(SkipPrefix));
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.Message)), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(PlayerMessagePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.Message)), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(PlayerMessagePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Humanoid), nameof(Humanoid.IsTeleportable)), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(IsTeleportablePrefix)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(GetHostPlayerIdPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(IsServerPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(GetServerPeerIdPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(GetZdoPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.InvokeRoutedRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(InvokeRoutedRpcPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Teleport_Patch), nameof(Teleport_Patch.TeleportToVehicle)),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(TeleportToVehiclePrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(Teleport_Patch), nameof(Teleport_Patch.TeleportToObject)),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(TeleportToObjectPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(RecallTransferVfxPool), nameof(RecallTransferVfxPool.PlayTransferVfx)),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(PlayTransferVfxPrefix)));
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.useWorldSpace)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.loop)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sortingOrder)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.enabled)), prefix: skip);
    _harmony.Patch(AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.shadowCastingMode)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.receiveShadows)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sortingOrder)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.enabled)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.sharedMaterial)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.positionCount)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.loop)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthMultiplier)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.startColor)), prefix: skip);
    _harmony.Patch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.endColor)), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(LineRenderer), nameof(LineRenderer.SetPositions), new[] { typeof(Vector3[]) }), prefix: skip);
  }

  [TearDown]
  public void TearDown()
  {
    VehicleRecallController.ResetCooldowns();
    VehicleRecallController.OnTeleportExecuteRequested = _prevTeleportCallback;
    VehicleRecallBeaconPrefab.ResetCachedPoints();
    FabricationServiceRegistry.Reset();
    VehicleRecallRPC.ClearRemoteChannelHosts();
    VehicleRecallRPC.ResetRegisteredEntitiesForTests();

    RPCManager.rpcEntities.Clear();
    if (_origRpcEntities != null)
    {
      foreach (var kv in _origRpcEntities) RPCManager.rpcEntities[kv.Key] = kv.Value;
    }

    RPCManager.RPCHashIdsToHashNames.Clear();
    if (_origRpcHashMap != null)
    {
      foreach (var kv in _origRpcHashMap) RPCManager.RPCHashIdsToHashNames[kv.Key] = kv.Value;
    }

    RPCManager.registeredRpcNames.Clear();
    if (_origRpcNames != null)
    {
      foreach (var n in _origRpcNames) RPCManager.registeredRpcNames.Add(n);
    }

    RPCManager.HasRegistered = _origHasRegistered;
    RpcLastInstanceField?.SetValue(null, _origLastRoutedRpc);

    ZdoById.Clear();
    RpcCalls.Clear();
    PlayerMessages.Clear();
    TeleportToVehicleCalls.Clear();
    TeleportToObjectCalls.Clear();
    _playTransferVfxCalls = 0;
    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore */ }
    }
    _createdZdos.Clear();

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZRoutedRpcInstanceField.SetValue(null, _prevRoutedRpc);
    ZdoWatchController.Instance = _prevZdoWatch!;
    Player.m_localPlayer = _prevLocalPlayer;

    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  private ZDO CreateZdo(uint id, int prefabHash, Vector3 pos, Quaternion? rot = null)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(10L, id);
    zdo.SetOwner(100L);
    zdo.SetPrefab(prefabHash);
    ZdoPositionField.SetValue(zdo, pos);
    zdo.SetRotation(rot ?? Quaternion.identity);
    ZdoById[zdo.m_uid] = zdo;
    _createdZdos.Add(zdo);
    return zdo;
  }

  private static void InvokePrivateStatic(string methodName, params object?[] args)
  {
    var mi = typeof(VehicleRecallRPC).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic)!;
    mi.Invoke(null, args);
  }

  private static Quaternion YawQuaternion(float degrees)
  {
    var halfRad = degrees * 0.5f * Mathf.Deg2Rad;
    return new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
  }

  [Test]
  public void HasActiveBeaconOnVehicle_ReturnsOffsetRotationAndZdoId_AndBuildVehicleStatusResolvesVariant()
  {
    var vehZdo = CreateZdo(1u, PrefabNames.LandVehicle.GetStableHashCode(), new Vector3(50f, 10f, 60f));
    _registry.Register(42, vehZdo.m_uid);

    var rot90 = YawQuaternion(90f);
    var beaconZdo = CreateZdo(2u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), new Vector3(52f, 10f, 63f));
    beaconZdo.Set(VehicleZdoVars.MBParentId, 42);
    beaconZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(2f, 0.5f, 3f));
    beaconZdo.Set(VehicleZdoVars.MBRotationHash, rot90);

    Assert.That(VehicleRecallRPC.HasActiveBeaconOnVehicle(42, out var shortOffset), Is.True);
    Assert.That(shortOffset, Is.EqualTo(new Vector3(2f, 0.5f, 3f)));

    Assert.That(VehicleRecallRPC.HasActiveBeaconOnVehicle(42, out var offset, out var rot, out var zdoId), Is.True);
    Assert.That(offset, Is.EqualTo(new Vector3(2f, 0.5f, 3f)));
    Assert.That(Mathf.Abs(Quaternion.Dot(rot, rot90)), Is.EqualTo(1f).Within(1e-4f));
    Assert.That(zdoId, Is.EqualTo(beaconZdo.m_uid));

    var status = VehicleRecallRPC.BuildVehicleStatus(42);
    Assert.That(status.Exists, Is.True);
    Assert.That(status.HasActiveBeacon, Is.True);
    Assert.That(status.LiveVariant, Is.EqualTo("Land"));
    Assert.That(status.LiveName, Is.EqualTo("Land #42"));

    Assert.That(VehicleRecallRPC.HasActiveBeaconOnVehicle(999, out _), Is.False);
    Assert.That(VehicleRecallRPC.BuildVehicleStatus(0).Exists, Is.False);
  }

  [Test]
  public void ServerRequestTeleport_AndClientTeleportReply_PropagateTeleportPointPoseAndBeaconZdoId()
  {
    // Cache prefab teleport_point at (0, 1.029, -1)
    VehicleRecallBeaconPrefab.HasTeleportPoint = true;
    VehicleRecallBeaconPrefab.TeleportPointLocalPosition = new Vector3(0f, 1.029f, -1f);
    VehicleRecallBeaconPrefab.TeleportPointLocalRotation = Quaternion.identity;

    var vehZdo = CreateZdo(10u, PrefabNames.WaterVehicleShip.GetStableHashCode(), new Vector3(100f, 5f, 200f), Quaternion.identity);
    _registry.Register(77, vehZdo.m_uid);

    var rot90 = YawQuaternion(90f);
    var beaconZdo = CreateZdo(11u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), new Vector3(102f, 5f, 203f));
    beaconZdo.Set(VehicleZdoVars.MBParentId, 77);
    beaconZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(2f, 0f, 3f));
    beaconZdo.Set(VehicleZdoVars.MBRotationHash, rot90);

    // Request teleport from client
    var reqPkg = new ZPackage();
    reqPkg.Write(77);
    reqPkg.Write(RecallConstants.DefaultRecallEpoch);
    reqPkg.Write(100f);
    reqPkg.Write(1);
    reqPkg.Write(new Vector3(90f, 5f, 200f));
    reqPkg.Write(true);
    reqPkg.SetPos(0);

    InvokePrivateStatic("Server_RequestTeleport", 555L, reqPkg);

    Assert.That(RpcCalls.Count, Is.EqualTo(2));
    Assert.That(RpcCalls[0].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcBeaconBroadcastVfx)));
    var vfxPkg = (ZPackage)RpcCalls[0].Args[0];
    vfxPkg.SetPos(0);
    Assert.That((RecallVfxKind)vfxPkg.ReadInt(), Is.EqualTo(RecallVfxKind.SkyTeleportBeam));
    Assert.That(RpcCalls[1].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcTeleportReply)));
    var replyPkg = (ZPackage)RpcCalls[1].Args[0];
    replyPkg.SetPos(0);

    // Execute Client_TeleportReply with local player holding recall tool
    var playerGo = new GameObject("LocalPlayer");
    playerGo.SetActive(false);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);
    var inv = new Inventory("Inv", null, 8, 4);
    HumanoidInventoryField.SetValue(player, inv);
    Player.m_localPlayer = player;

    InvokePrivateStatic("Client_TeleportReply", 1L, replyPkg);

    Assert.That(TeleportToVehicleCalls.Count, Is.EqualTo(1));
    var call = TeleportToVehicleCalls[0];
    // Beacon local (2,0,3) + rot(+90Y) * (0,1.029,-1) = (2,0,3) + (-1,1.029,0) = (1, 1.029, 3)
    // World = (100,5,200) + (1,1.029,3) = (101, 6.029, 203)
    Assert.That(call.VehicleId, Is.EqualTo(77));
    Assert.That(call.Pos.x, Is.EqualTo(101f).Within(0.001f));
    Assert.That(call.Pos.y, Is.EqualTo(6.029f).Within(0.001f));
    Assert.That(call.Pos.z, Is.EqualTo(203f).Within(0.001f));
    Assert.That(call.LocalPos.x, Is.EqualTo(1f).Within(0.001f));
    Assert.That(call.LocalPos.y, Is.EqualTo(1.029f).Within(0.001f));
    Assert.That(call.LocalPos.z, Is.EqualTo(3f).Within(0.001f));
    Assert.That(Mathf.Abs(Quaternion.Dot(call.LocalRot, rot90)), Is.EqualTo(1f).Within(1e-4f));
    Assert.That(call.BeaconId, Is.EqualTo(beaconZdo.m_uid));
  }

  [Test]
  public void EpochHelpers_DiscoveredStatus_AndResetBindings_WorkEndToEnd()
  {
    Assert.That(VehicleRecallRPC.GetVehicleRecallEpoch(null), Is.EqualTo(RecallConstants.DefaultRecallEpoch));
    Assert.That(VehicleRecallRPC.BumpVehicleRecallEpoch(null!), Is.EqualTo(RecallConstants.DefaultRecallEpoch));

    var vehZdo = CreateZdo(20u, PrefabNames.AirVehicle.GetStableHashCode(), Vector3.zero);
    _registry.Register(99, vehZdo.m_uid);
    Assert.That(VehicleRecallRPC.BumpVehicleRecallEpoch(vehZdo), Is.EqualTo(2));

    VehicleRecallRPC.RequestResetVehicleBindings(vehZdo.m_uid, 99);
    Assert.That(RpcCalls.Count, Is.EqualTo(1));
    Assert.That(RpcCalls[0].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcResetVehicleBindings)));

    VehicleRecallRPC.Server_ResetVehicleBindings(100L, vehZdo.m_uid, 99);
    Assert.That(VehicleRecallRPC.GetVehicleRecallEpoch(vehZdo), Is.EqualTo(3));

    int? observedEpoch = null;
    Action<int, int> onEpoch = (_, ep) => observedEpoch = ep;
    VehicleRecallRPC.OnVehicleEpochChanged += onEpoch;
    try
    {
      InvokePrivateStatic("Client_VehicleEpochChanged", 1L, 99, 3);
      Assert.That(observedEpoch, Is.EqualTo(3));
    }
    finally
    {
      VehicleRecallRPC.OnVehicleEpochChanged -= onEpoch;
    }

    // Discovered status round-trip
    VehicleRecallRPC.RequestDiscoveredStatus(new[] { 99 });
    var queryPkg = (ZPackage)RpcCalls[RpcCalls.Count - 1].Args[0];
    queryPkg.SetPos(0);
    InvokePrivateStatic("Server_QueryDiscoveredStatus", 123L, queryPkg);
    var statusReplyPkg = (ZPackage)RpcCalls[RpcCalls.Count - 1].Args[0];
    statusReplyPkg.SetPos(0);

    List<RecallVehicleStatus>? received = null;
    Action<List<RecallVehicleStatus>> onStatus = list => received = list;
    VehicleRecallRPC.OnDiscoveredStatusReceived += onStatus;
    try
    {
      InvokePrivateStatic("Client_DiscoveredStatusReply", 1L, statusReplyPkg);
      Assert.That(received, Is.Not.Null);
      Assert.That(received!.Count, Is.EqualTo(1));
      Assert.That(received[0].LiveVariant, Is.EqualTo("Air"));
    }
    finally
    {
      VehicleRecallRPC.OnDiscoveredStatusReceived -= onStatus;
    }
  }

  [Test]
  public void RegisterAll_WhileRoutedRpcNull_RegistersInRpcManager_AndRebindsOnReconnect()
  {
    // Simulate Game.Start() before ZRoutedRpc.instance exists
    var prev = ZRoutedRpcInstanceField.GetValue(null);
    ZRoutedRpcInstanceField.SetValue(null, null);

    VehicleRecallRPC.RegisterAll();
    Assert.That(RPCManager.rpcEntities.Count, Is.EqualTo(10));
    Assert.That(RPCManager.rpcEntities.ContainsKey(RPCEntity.GetRPCName(VehicleRecallRPC.RpcRequestTeleport)), Is.True);
    Assert.That(RPCManager.registeredRpcNames, Is.Empty);

    // Once ZRoutedRpc.instance becomes available, RegisterAllRPCs binds all 10
    ZRoutedRpcInstanceField.SetValue(null, prev);
    RPCManager.RegisterAllRPCs();
    Assert.That(RPCManager.registeredRpcNames.Count, Is.EqualTo(10));
    Assert.That(RPCManager.HasRegistered, Is.True);

    // Simulate reconnect with a brand-new ZRoutedRpc instance
    var newRouted = (ZRoutedRpc)FormatterServices.GetUninitializedObject(typeof(ZRoutedRpc));
    if (ZRoutedRpcFunctionsField != null)
    {
      ZRoutedRpcFunctionsField.SetValue(newRouted, Activator.CreateInstance(ZRoutedRpcFunctionsField.FieldType));
    }
    ZRoutedRpcInstanceField.SetValue(null, newRouted);
    RPCManager.RegisterAllRPCs();
    Assert.That(RPCManager.registeredRpcNames.Count, Is.EqualTo(10));
  }

  [Test]
  public void LocalHostRoundTrip_WithNegativeVehicleId_TeleportsDeductsChargeAndSetsCooldown()
  {
    // Configure local singleplayer host: ZRoutedRpc.m_server = true, m_id = 100L, GetServerPeerID returns 100L
    _harmony.Unpatch(AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"), HarmonyPatchType.Prefix, _harmony.Id);
    _harmony.Patch(
      AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(GetLocalHostPeerIdPrefix)));

    const int negativeVehicleId = -54321;
    var vehZdo = CreateZdo(50u, PrefabNames.WaterVehicleShip.GetStableHashCode(), new Vector3(100f, 5f, 200f));
    _registry.Register(negativeVehicleId, vehZdo.m_uid);

    var beaconZdo = CreateZdo(51u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), new Vector3(101f, 5f, 202f));
    beaconZdo.Set(VehicleZdoVars.MBParentId, negativeVehicleId);
    beaconZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(1f, 0f, 2f));
    beaconZdo.Set(VehicleZdoVars.MBRotationHash, Quaternion.identity);

    var playerGo = new GameObject("HostPlayer");
    playerGo.transform.position = new Vector3(90f, 5f, 200f);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);
    var inv = new Inventory("Inv", null, 8, 4);
    HumanoidInventoryField.SetValue(player, inv);
    Player.m_localPlayer = player;
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(GetHostPlayerIdPrefix)));

    var tool = new ItemDrop.ItemData
    {
      m_dropPrefab = new GameObject(PrefabNames.VehicleRecallTool),
      m_quality = 1,
      m_stack = 1,
      m_durability = 100f,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$valheim_vehicles_recall_tool",
        m_maxStackSize = 1,
        m_maxDurability = 100f,
        m_useDurability = true
      }
    };
    RecallItemDataCodec.Write(tool.m_customData, new RecallBindingState
    {
      VehiclePersistentId = negativeVehicleId,
      RecallEpoch = RecallConstants.DefaultRecallEpoch,
      StoredCharge = 100f,
      VehicleName = "Negative Ship"
    });
    inv.AddItem(tool);

    VehicleRecallRPC.RequestTeleportFromClient(player, tool);

    // Self-call executes synchronously through RPCEntity.Send without calling InvokeRoutedRPC
    Assert.That(TeleportToVehicleCalls.Count, Is.EqualTo(1));
    Assert.That(TeleportToVehicleCalls[0].VehicleId, Is.EqualTo(negativeVehicleId));
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).StoredCharge, Is.LessThan(100f));
    Assert.That(VehicleRecallController.GetRemainingCooldown(777L, Time.time), Is.GreaterThan(0f));

    // Local-host round-trip for discovered status query & reply
    List<RecallVehicleStatus>? queriedStatuses = null;
    Action<List<RecallVehicleStatus>> onDiscovered = list => queriedStatuses = list;
    VehicleRecallRPC.OnDiscoveredStatusReceived += onDiscovered;
    try
    {
      VehicleRecallRPC.RequestDiscoveredStatus(new[] { negativeVehicleId });
      Assert.That(queriedStatuses, Is.Not.Null);
      Assert.That(queriedStatuses!.Count, Is.EqualTo(1));
      Assert.That(queriedStatuses[0].VehiclePersistentId, Is.EqualTo(negativeVehicleId));
      Assert.That(queriedStatuses[0].HasActiveBeacon, Is.True);
    }
    finally
    {
      VehicleRecallRPC.OnDiscoveredStatusReceived -= onDiscovered;
    }

    // Local-host round-trip for reset vehicle bindings (increments epoch 1 -> 2)
    Assert.That(VehicleRecallRPC.GetVehicleRecallEpoch(vehZdo), Is.EqualTo(1));
    VehicleRecallRPC.RequestResetVehicleBindings(vehZdo.m_uid, negativeVehicleId);
    Assert.That(VehicleRecallRPC.GetVehicleRecallEpoch(vehZdo), Is.EqualTo(2));
  }

  [Test]
  public void StandaloneBeacon_WithoutParentVehicle_ResolvesStatusAndTeleportsOnLocalHost()
  {
    _harmony.Unpatch(AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"), HarmonyPatchType.Prefix, _harmony.Id);
    _harmony.Patch(
      AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(GetLocalHostPeerIdPrefix)));

    const int beaconPid = -88123;
    var beaconZdo = CreateZdo(60u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), new Vector3(40f, 15f, -20f));
    _registry.Register(beaconPid, beaconZdo.m_uid);

    var status = VehicleRecallRPC.BuildVehicleStatus(beaconPid);
    Assert.That(status.Exists, Is.True);
    Assert.That(status.HasActiveBeacon, Is.True);
    Assert.That(status.LiveVariant, Is.EqualTo("Beacon"));
    Assert.That(status.LiveName, Does.Contain($"#{beaconPid}"));

    Assert.That(VehicleRecallRPC.HasActiveBeaconOnVehicle(beaconPid, out var localOffset, out var localRot, out var foundZdoId), Is.True);
    Assert.That(localOffset, Is.EqualTo(Vector3.zero));
    Assert.That(localRot, Is.EqualTo(Quaternion.identity));
    Assert.That(foundZdoId, Is.EqualTo(beaconZdo.m_uid));

    var playerGo = new GameObject("StandalonePlayer");
    playerGo.transform.position = new Vector3(30f, 15f, -20f);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);
    var inv = new Inventory("Inv", null, 8, 4);
    HumanoidInventoryField.SetValue(player, inv);
    Player.m_localPlayer = player;

    var tool = new ItemDrop.ItemData
    {
      m_dropPrefab = new GameObject(PrefabNames.VehicleRecallTool),
      m_quality = 1,
      m_stack = 1,
      m_durability = 100f,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$valheim_vehicles_recall_tool",
        m_maxStackSize = 1,
        m_maxDurability = 100f,
        m_useDurability = true
      }
    };
    RecallItemDataCodec.Write(tool.m_customData, new RecallBindingState
    {
      VehiclePersistentId = beaconPid,
      RecallEpoch = RecallConstants.DefaultRecallEpoch,
      StoredCharge = 100f,
      VehicleName = status.LiveName,
      VehicleVariant = "Beacon"
    });
    inv.AddItem(tool);

    VehicleRecallRPC.RequestTeleportFromClient(player, tool);

    Assert.That(TeleportToVehicleCalls, Is.Empty);
    Assert.That(TeleportToObjectCalls.Count, Is.EqualTo(1));
    Assert.That(TeleportToObjectCalls[0].ObjectId, Is.EqualTo(beaconZdo.m_uid));
    Assert.That(TeleportToObjectCalls[0].ParentVehicleId, Is.EqualTo(0));
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).StoredCharge, Is.LessThan(100f));
  }

  private static bool GetLocalHostPeerIdPrefix(ref long __result)
  {
    __result = 100L;
    return false;
  }

  private static bool GetHostPlayerIdPrefix(ref long __result)
  {
    __result = 777L;
    return false;
  }

  [Test]
  public void RequestTeleportFromClient_WhenRpcUnavailable_NotifiesPlayer()
  {
    var playerGo = new GameObject("OfflinePlayer");
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);
    var tool = new ItemDrop.ItemData { m_customData = new Dictionary<string, string>() };

    ZRoutedRpcInstanceField.SetValue(null, null);
    VehicleRecallRPC.RequestTeleportFromClient(player, tool);
    Assert.That(PlayerMessages, Contains.Item(ToolsTranslations.Recall_ErrorNetworkUnavailable));
  }

  [Test]
  public void RegisterAll_RequestTeleport_BroadcastVfx_AndFailurePaths_AreCovered()
  {
    VehicleRecallRPC.RegisterAll();
    RPCManager.RegisterAllRPCs();

    // Rail variant + custom name (and live pose resolution via RailServiceRegistry)
    var railZdo = CreateZdo(30u, PrefabNames.RailVehicle.GetStableHashCode(), new Vector3(1f, 2f, 3f));
    railZdo.Set("ValheimVehicles_VehicleName", "Express One");
    railZdo.Set(RailZdoVars.RailCarId, "car-1");
    _registry.Register(123, railZdo.m_uid);

    var railService = Substitute.For<IRailNetworkService>();
    railService.IsRailSystemActive.Returns(true);
    railService.TryResolveRailVehiclePose(
        "car-1",
        railZdo.m_uid.UserID,
        railZdo.m_uid.ID,
        Arg.Any<long>(),
        Arg.Any<Vector3>(),
        out Arg.Any<Vector3>(),
        out Arg.Any<Quaternion>())
      .Returns(call =>
      {
        call[5] = new Vector3(450f, 12f, -300f);
        call[6] = Quaternion.identity;
        return true;
      });
    RailServiceRegistry.Register(railService);
    try
    {
      var railStatus = VehicleRecallRPC.BuildVehicleStatus(123);
      Assert.That(railStatus.LiveVariant, Is.EqualTo("Rail"));
      Assert.That(railStatus.LiveName, Is.EqualTo("Express One"));
      Assert.That(railStatus.WorldPosition, Is.EqualTo(new Vector3(450f, 12f, -300f)));
    }
    finally
    {
      RailServiceRegistry.Reset();
    }

    // RequestTeleportFromClient
    var playerGo = new GameObject("ClientPlayer");
    playerGo.SetActive(false);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);
    var inv = new Inventory("Inv", null, 8, 4);
    HumanoidInventoryField.SetValue(player, inv);
    Player.m_localPlayer = player;
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetPlayerID)),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(GetHostPlayerIdPrefix)));

    var tool = new ItemDrop.ItemData
    {
      m_dropPrefab = new GameObject(PrefabNames.VehicleRecallTool),
      m_quality = 2,
      m_stack = 1,
      m_durability = 100f,
      m_customData = new Dictionary<string, string>(),
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = "$valheim_vehicles_recall_tool",
        m_maxStackSize = 1,
        m_maxDurability = 100f,
        m_useDurability = true
      }
    };
    RecallItemDataCodec.WriteChargeOnly(tool.m_customData, 100f, 150f);
    inv.AddItem(tool);

    VehicleRecallRPC.RequestTeleportFromClient(player, tool);
    Assert.That(RpcCalls[RpcCalls.Count - 1].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcRequestTeleport)));

    // BroadcastVfxToNearbyPeers & Client_BeaconBroadcastVfx (out of range and in range)
    // Note: RPCEntity.Send(Everybody, ...) runs locally on the host as well (at Vector3.zero, in range of local player).
    VehicleRecallRPC.BroadcastVfxToNearbyPeers(RecallVfxKind.BeaconToPlayer, Vector3.zero, Vector3.one, ZDOID.None);
    Assert.That(RpcCalls[RpcCalls.Count - 1].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcBeaconBroadcastVfx)));
    Assert.That(_playTransferVfxCalls, Is.EqualTo(1));
    InvokePrivateStatic("Client_BeaconBroadcastVfx", 1L, (int)RecallVfxKind.BeaconToPlayer, new Vector3(500f, 0f, 0f), Vector3.zero, ZDOID.None, null, 0);
    Assert.That(_playTransferVfxCalls, Is.EqualTo(1));
    InvokePrivateStatic("Client_BeaconBroadcastVfx", 1L, (int)RecallVfxKind.BeaconToPlayer, Vector3.zero, Vector3.zero, ZDOID.None, Color.magenta, 0);
    Assert.That(_playTransferVfxCalls, Is.EqualTo(2));

    // BroadcastBeaconSlotAnimation & Client_BeaconSlotAnimation (in range, out of range, self-echo)
    var beaconGo = new GameObject("RemoteAnimBeacon");
    beaconGo.transform.position = Vector3.zero;
    var remoteBeacon = beaconGo.AddComponent<VehicleRecallBeaconComponent>();
    VehicleRecallBeaconComponent.ClearActiveBeacons();
    typeof(VehicleRecallBeaconComponent).GetMethod("OnEnable", AnyMember)!.Invoke(remoteBeacon, null);
    try
    {
      VehicleRecallRPC.BroadcastBeaconSlotAnimation(ZDOID.None, Vector3.zero, ZDOID.None, slotHandheldVisual: true, chargingDuration: 1.4f);
      Assert.That(RpcCalls[RpcCalls.Count - 1].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcBeaconSlotAnimation)));
      // Regression: BroadcastBeaconSlotAnimation must not echo locally via sender=0L
      Assert.That(remoteBeacon.IsSlotAnimationActive, Is.False);

      // Sender 0L loopback is ignored directly
      VehicleRecallRPC.Client_BeaconSlotAnimation(0L, ZDOID.None, Vector3.zero, ZDOID.None, true, 1.4f);
      Assert.That(remoteBeacon.IsSlotAnimationActive, Is.False);

      // Out of range is ignored
      VehicleRecallRPC.Client_BeaconSlotAnimation(999L, ZDOID.None, new Vector3(500f, 0f, 0f), ZDOID.None, true, 1.4f);
      Assert.That(remoteBeacon.IsSlotAnimationActive, Is.False);

      // In range from another peer starts slot animation
      VehicleRecallRPC.Client_BeaconSlotAnimation(999L, ZDOID.None, Vector3.zero, ZDOID.None, true, 1.4f);
      Assert.That(remoteBeacon.IsSlotAnimationActive, Is.True);
      Assert.That(remoteBeacon.ActiveChargingDuration, Is.EqualTo(1.4f).Within(0.01f));
    }
    finally
    {
      VehicleRecallBeaconComponent.ClearActiveBeacons();
      UnityEngine.Object.Destroy(beaconGo);
    }

    // BroadcastChannelVfx & Client_ChannelVfx (out of range ignored, in range starts & stops with break effect, exact ZDOID player lookup)
    var znetSceneField = typeof(ZNetScene).GetField("s_instance", AnyMember) ?? typeof(ZNetScene).GetField("m_instance", AnyMember)!;
    var prevNetScene = znetSceneField.GetValue(null);
    SceneViewsByZdo.Clear();
    znetSceneField.SetValue(null, FormatterServices.GetUninitializedObject(typeof(ZNetScene)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(FindSceneViewByZdoPrefix)));
    try
    {
      var remotePlayerZdo = CreateZdo(42u, "Player".GetStableHashCode(), new Vector3(2f, 0f, 0f));
      var remotePlayerZdoId = remotePlayerZdo.m_uid;
      var remotePlayerGo = new GameObject("RemoteChannelPlayer");
      remotePlayerGo.transform.position = new Vector3(2f, 0f, 0f);
      var remotePlayerNv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
      _harness.Registry.RegisterComponent(remotePlayerGo, remotePlayerNv);
      typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(remotePlayerNv, remotePlayerZdo);
      var remotePlayerComp = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
      _harness.Registry.RegisterComponent(remotePlayerGo, remotePlayerComp);
      SceneViewsByZdo[remotePlayerZdo] = remotePlayerNv;

      Assert.That(VehicleRecallRPC.ResolvePlayerByZdoId(remotePlayerZdoId), Is.SameAs(remotePlayerComp));
      Assert.That(VehicleRecallRPC.ResolvePlayerByZdoId(ZDOID.None), Is.Null);
      Assert.That(VehicleRecallRPC.ResolvePlayerByZdoId(new ZDOID(888L, 99u)), Is.Null);

      VehicleRecallRPC.BroadcastChannelVfx(true, false, remotePlayerZdoId, Vector3.zero, 2.0f, true, new Vector3(400f, 5f, 0f));
      Assert.That(RpcCalls[RpcCalls.Count - 1].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcChannelVfx)));
      // Regression: BroadcastChannelVfx must not spawn a local loopback remote host (sender=0L)
      Assert.That(VehicleRecallRPC.Client_ChannelVfx(0L, true, false, remotePlayerZdoId, Vector3.zero, 2.0f, true, new Vector3(400f, 5f, 0f)), Is.Null);
      Assert.That(VehicleRecallRPC.Client_ChannelVfx(0L, false, true, remotePlayerZdoId, Vector3.zero, 0f, false, Vector3.zero), Is.Null);

      var outOfRange = VehicleRecallRPC.Client_ChannelVfx(777L, true, false, remotePlayerZdoId, new Vector3(500f, 0f, 0f), 2.0f, false, Vector3.zero);
      Assert.That(outOfRange, Is.Null);

      var remoteHost = VehicleRecallRPC.Client_ChannelVfx(777L, true, false, remotePlayerZdoId, Vector3.zero, 2.0f, true, new Vector3(400f, 5f, 0f));
      Assert.That(remoteHost, Is.Not.Null);
      Assert.That(remoteHost!.IsChanneling, Is.True);
      Assert.That(remoteHost.IsRemoteVisualOnly, Is.True);

      VehicleRecallRPC.Client_ChannelVfx(777L, false, true, remotePlayerZdoId, Vector3.zero, 0f, false, Vector3.zero);
      Assert.That(remoteHost.IsChanneling, Is.False);
      Assert.That(remoteHost.IsBreakEffectActive, Is.True);

      UnityEngine.Object.Destroy(remotePlayerGo);
    }
    finally
    {
      SceneViewsByZdo.Clear();
      znetSceneField.SetValue(null, prevNetScene);
      VehicleRecallRPC.ClearRemoteChannelHosts();
    }

    // Client_VehicleEpochChanged with local player notifies player
    InvokePrivateStatic("Client_VehicleEpochChanged", 1L, 123, 5);

    // Client_TeleportReply failure branches show detailed charge/cooldown/distance messages
    PlayerMessages.Clear();
    var chargeFailPkg = new ZPackage();
    chargeFailPkg.Write(false);
    chargeFailPkg.Write((int)RecallFailureReason.InsufficientCharge);
    chargeFailPkg.Write(123);
    chargeFailPkg.Write(65f);
    chargeFailPkg.Write(800f);
    chargeFailPkg.Write(1000f);
    chargeFailPkg.Write(20f);
    chargeFailPkg.Write(0f);
    chargeFailPkg.SetPos(0);
    InvokePrivateStatic("Client_TeleportReply", 1L, chargeFailPkg);
    Assert.That(TeleportToVehicleCalls, Is.Empty);
    Assert.That(PlayerMessages, Has.Some.Contains("20/65"));
    Assert.That(PlayerMessages, Has.Some.Contains("800m"));

    PlayerMessages.Clear();
    var cdFailPkg = new ZPackage();
    cdFailPkg.Write(false);
    cdFailPkg.Write((int)RecallFailureReason.CooldownActive);
    cdFailPkg.Write(123);
    cdFailPkg.Write(0f);
    cdFailPkg.Write(0f);
    cdFailPkg.Write(1000f);
    cdFailPkg.Write(100f);
    cdFailPkg.Write(8.2f);
    cdFailPkg.SetPos(0);
    InvokePrivateStatic("Client_TeleportReply", 1L, cdFailPkg);
    Assert.That(PlayerMessages, Has.Some.Contains("9s"));

    // Client_TeleportReply when TeleportToVehicle returns false does NOT deduct charge and notifies player
    PlayerMessages.Clear();
    _teleportToVehicleResult = false;
    var failedTeleportPkg = new ZPackage();
    failedTeleportPkg.Write(true);
    failedTeleportPkg.Write((int)RecallFailureReason.None);
    failedTeleportPkg.Write(123);
    failedTeleportPkg.Write(25f);
    failedTeleportPkg.Write(10f);
    failedTeleportPkg.Write(1000f);
    failedTeleportPkg.Write(100f);
    failedTeleportPkg.Write(0f);
    failedTeleportPkg.Write(new Vector3(1f, 2f, 3f));
    failedTeleportPkg.Write(Quaternion.identity);
    failedTeleportPkg.Write(false);
    failedTeleportPkg.Write(Vector3.zero);
    failedTeleportPkg.Write(Quaternion.identity);
    failedTeleportPkg.Write(ZDOID.None);
    failedTeleportPkg.SetPos(0);
    InvokePrivateStatic("Client_TeleportReply", 1L, failedTeleportPkg);
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).StoredCharge, Is.EqualTo(100f).Within(0.01f));
    Assert.That(PlayerMessages, Contains.Item(ToolsTranslations.Recall_ErrorTeleportFailed));
    _teleportToVehicleResult = true;

    // Client_TeleportReply with OnTeleportExecuteRequested callback & tool charge deduction
    var callbackInvoked = false;
    VehicleRecallController.OnTeleportExecuteRequested = (_, _, _, _, _) => callbackInvoked = true;
    var okPkg = new ZPackage();
    okPkg.Write(true);
    okPkg.Write((int)RecallFailureReason.None);
    okPkg.Write(123);
    okPkg.Write(25f);
    okPkg.Write(10f);
    okPkg.Write(1000f);
    okPkg.Write(100f);
    okPkg.Write(0f);
    okPkg.Write(new Vector3(1f, 2f, 3f));
    okPkg.Write(Quaternion.identity);
    okPkg.Write(false);
    okPkg.Write(Vector3.zero);
    okPkg.Write(Quaternion.identity);
    okPkg.Write(ZDOID.None);
    okPkg.SetPos(0);
    InvokePrivateStatic("Client_TeleportReply", 1L, okPkg);
    Assert.That(callbackInvoked, Is.True);
    Assert.That(RecallItemDataCodec.Read(tool.m_customData).StoredCharge, Is.EqualTo(75f).Within(0.01f));
  }

  [Test]
  public void ServerRequestTeleport_UsesMBRotationVecHashAndVehicleRotation_SoPlayerLandsInFrontOfConsole()
  {
    // Matches vehicle_recall_beacon.prefab: teleport_point is in front of console at (0, 2.5, -2)
    VehicleRecallBeaconPrefab.HasTeleportPoint = true;
    VehicleRecallBeaconPrefab.TeleportPointLocalPosition = new Vector3(0f, 2.5f, -2f);
    VehicleRecallBeaconPrefab.TeleportPointLocalRotation = Quaternion.identity;

    // Vehicle at (100, 10, 200) rotated +90Y
    var vehicleRot90 = YawQuaternion(90f);
    var vehZdo = CreateZdo(80u, PrefabNames.WaterVehicleShip.GetStableHashCode(), new Vector3(100f, 10f, 200f), vehicleRot90);
    _registry.Register(880, vehZdo.m_uid);

    // Beacon placed via VehiclePiecesController stores rotation ONLY in MBRotationVecHash (Euler angles),
    // NOT in MBRotationHash!
    var beaconZdo = CreateZdo(81u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), new Vector3(103f, 10.5f, 198f));
    beaconZdo.Set(VehicleZdoVars.MBParentId, 880);
    beaconZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(2f, 0.5f, 3f));
    beaconZdo.Set(VehicleZdoVars.MBRotationVecHash, new Vector3(0f, 90f, 0f));

    Assert.That(VehicleRecallRPC.HasActiveBeaconOnVehicle(880, out var offset, out var rot, out _), Is.True);
    Assert.That(offset, Is.EqualTo(new Vector3(2f, 0.5f, 3f)));
    Assert.That(Mathf.Abs(Quaternion.Dot(rot, YawQuaternion(90f))), Is.EqualTo(1f).Within(1e-4f));

    var reqPkg = new ZPackage();
    reqPkg.Write(880);
    reqPkg.Write(RecallConstants.DefaultRecallEpoch);
    reqPkg.Write(100f);
    reqPkg.Write(1);
    reqPkg.Write(new Vector3(95f, 10f, 200f));
    reqPkg.Write(true);
    reqPkg.SetPos(0);

    InvokePrivateStatic("Server_RequestTeleport", 555L, reqPkg);

    Assert.That(RpcCalls.Count, Is.EqualTo(2));
    Assert.That(RpcCalls[0].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcBeaconBroadcastVfx)));
    Assert.That(RpcCalls[1].Method, Is.EqualTo(RPCEntity.GetRPCName(VehicleRecallRPC.RpcTeleportReply)));
    var replyPkg = (ZPackage)RpcCalls[1].Args[0];
    replyPkg.SetPos(0);

    var playerGo = new GameObject("RotatedRecallPlayer");
    playerGo.SetActive(false);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);
    HumanoidInventoryField.SetValue(player, new Inventory("Inv", null, 8, 4));
    Player.m_localPlayer = player;

    InvokePrivateStatic("Client_TeleportReply", 1L, replyPkg);

    Assert.That(TeleportToVehicleCalls.Count, Is.EqualTo(1));
    var call = TeleportToVehicleCalls[0];
    // Beacon local (2,0.5,3) + rot(+90Y)*(0,2.5,-2) = (0, 3.0, 3)
    // World = (100,10,200) + rot(+90Y)*(0, 3.0, 3) = (103, 13.0, 200)
    // Final rotation = rot(+90Y) * rot(+90Y) = rot(+180Y)
    Assert.That(call.Pos.x, Is.EqualTo(103f).Within(0.001f));
    Assert.That(call.Pos.y, Is.EqualTo(13f).Within(0.001f));
    Assert.That(call.Pos.z, Is.EqualTo(200f).Within(0.001f));
    Assert.That(Mathf.Abs(Quaternion.Dot(call.Rot, YawQuaternion(180f))), Is.EqualTo(1f).Within(1e-3f));
    Assert.That(call.LocalPos.x, Is.EqualTo(0f).Within(0.001f));
    Assert.That(call.LocalPos.y, Is.EqualTo(3f).Within(0.001f));
    Assert.That(call.LocalPos.z, Is.EqualTo(3f).Within(0.001f));
    Assert.That(Mathf.Abs(Quaternion.Dot(call.LocalRot, YawQuaternion(90f))), Is.EqualTo(1f).Within(1e-3f));
  }

  private static readonly Dictionary<ZDO, ZNetView> SceneViewsByZdo = new();

  private static bool FindSceneViewByZdoPrefix(ZDO zdo, ref ZNetView? __result)
  {
    if (zdo == null)
    {
      __result = null;
      return false;
    }

    SceneViewsByZdo.TryGetValue(zdo, out __result);
    return false;
  }

  [Test]
  public void ServerRequestTeleport_UsesLiveMountedTeleportPoint_StandaloneLiveTeleportPoint_AndRailRotation()
  {
    var znetSceneField = typeof(ZNetScene).GetField("s_instance", AnyMember) ?? typeof(ZNetScene).GetField("m_instance", AnyMember)!;
    var prevNetScene = znetSceneField.GetValue(null);
    SceneViewsByZdo.Clear();

    var netScene = (ZNetScene)FormatterServices.GetUninitializedObject(typeof(ZNetScene));
    znetSceneField.SetValue(null, netScene);
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDO) }),
      prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(FindSceneViewByZdoPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(VehicleManager), "Awake"), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(SkipPrefix)));
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), prefix: new HarmonyMethod(typeof(VehicleRecallRPCTests), nameof(SkipPrefix)));

    try
    {
      var playerGo = new GameObject("LiveScenePlayer");
      playerGo.SetActive(false);
      var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
      _harness.Registry.RegisterComponent(playerGo, player);
      HumanoidInventoryField.SetValue(player, new Inventory("Inv", null, 8, 4));
      Player.m_localPlayer = player;

      // Case 1: Live loaded vehicle + beacon mounted on separate-root PiecesController (prefab cache unset!)
      VehicleRecallBeaconPrefab.ResetCachedPoints();
      var vehZdo = CreateZdo(90u, PrefabNames.WaterVehicleShip.GetStableHashCode(), new Vector3(10f, 0f, 10f), Quaternion.identity);
      _registry.Register(901, vehZdo.m_uid);

      var vehGo = new GameObject("LiveVehicleRoot");
      vehGo.transform.position = new Vector3(50f, 4f, 60f);
      vehGo.transform.rotation = YawQuaternion(90f);
      var vehNv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
      _harness.Registry.RegisterComponent(vehGo, vehNv);
      typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(vehNv, vehZdo);
      SceneViewsByZdo[vehZdo] = vehNv;

      var vehMgr = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
      _harness.Registry.RegisterComponent(vehGo, vehMgr);
      var piecesGo = new GameObject("LivePiecesContainer");
      piecesGo.transform.position = vehGo.transform.position;
      piecesGo.transform.rotation = vehGo.transform.rotation;
      var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
      _harness.Registry.RegisterComponent(piecesGo, pieces);
      vehMgr.PiecesController = pieces;

      var beaconGo = new GameObject("LiveMountedBeacon");
      beaconGo.transform.SetParent(piecesGo.transform, false);
      beaconGo.transform.localPosition = new Vector3(0f, 1f, 2f);
      beaconGo.transform.localRotation = YawQuaternion(90f);
      var tpGo = new GameObject("teleport_point");
      tpGo.transform.SetParent(beaconGo.transform, false);
      tpGo.transform.localPosition = new Vector3(0f, 2.5f, -2f);
      tpGo.transform.localRotation = Quaternion.identity;

      var beaconZdo = CreateZdo(91u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), beaconGo.transform.position);
      beaconZdo.Set(VehicleZdoVars.MBParentId, 901);
      beaconZdo.Set(VehicleZdoVars.MBPositionHash, new Vector3(0f, 1f, 2f));
      beaconZdo.Set(VehicleZdoVars.MBRotationVecHash, new Vector3(0f, 90f, 0f));
      var beaconNv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
      _harness.Registry.RegisterComponent(beaconGo, beaconNv);
      typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(beaconNv, beaconZdo);
      SceneViewsByZdo[beaconZdo] = beaconNv;

      var req1 = new ZPackage();
      req1.Write(901);
      req1.Write(RecallConstants.DefaultRecallEpoch);
      req1.Write(100f);
      req1.Write(1);
      req1.Write(new Vector3(12f, 0f, 10f));
      req1.Write(true);
      req1.SetPos(0);
      InvokePrivateStatic("Server_RequestTeleport", 501L, req1);
      var reply1 = (ZPackage)RpcCalls[RpcCalls.Count - 1].Args[0];
      reply1.SetPos(0);
      InvokePrivateStatic("Client_TeleportReply", 1L, reply1);

      Assert.That(TeleportToVehicleCalls.Count, Is.EqualTo(1));
      Assert.That(TeleportToVehicleCalls[0].Pos.x, Is.EqualTo(tpGo.transform.position.x).Within(1e-3f));
      Assert.That(TeleportToVehicleCalls[0].Pos.y, Is.EqualTo(tpGo.transform.position.y).Within(1e-3f));
      Assert.That(TeleportToVehicleCalls[0].Pos.z, Is.EqualTo(tpGo.transform.position.z).Within(1e-3f));
      Assert.That(Mathf.Abs(Quaternion.Dot(TeleportToVehicleCalls[0].Rot, tpGo.transform.rotation)), Is.EqualTo(1f).Within(1e-3f));

      // Case 2: Live loaded standalone beacon resolves directly to its teleport_point world pose
      var standaloneZdo = CreateZdo(92u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), new Vector3(20f, 2f, 30f), YawQuaternion(90f));
      _registry.Register(902, standaloneZdo.m_uid);
      var standaloneGo = new GameObject("LiveStandaloneBeacon");
      standaloneGo.transform.position = new Vector3(20f, 2f, 30f);
      standaloneGo.transform.rotation = YawQuaternion(90f);
      var standaloneTp = new GameObject("teleport_point");
      standaloneTp.transform.SetParent(standaloneGo.transform, false);
      standaloneTp.transform.localPosition = new Vector3(0f, 2.5f, -2f);
      standaloneTp.transform.localRotation = Quaternion.identity;
      var standaloneNv = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
      _harness.Registry.RegisterComponent(standaloneGo, standaloneNv);
      typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(standaloneNv, standaloneZdo);
      SceneViewsByZdo[standaloneZdo] = standaloneNv;

      var req2 = new ZPackage();
      req2.Write(902);
      req2.Write(RecallConstants.DefaultRecallEpoch);
      req2.Write(100f);
      req2.Write(1);
      req2.Write(new Vector3(18f, 2f, 30f));
      req2.Write(true);
      req2.SetPos(0);
      InvokePrivateStatic("Server_RequestTeleport", 502L, req2);
      var reply2 = (ZPackage)RpcCalls[RpcCalls.Count - 1].Args[0];
      reply2.SetPos(0);
      InvokePrivateStatic("Client_TeleportReply", 1L, reply2);

      Assert.That(TeleportToObjectCalls.Count, Is.EqualTo(1));
      Assert.That(TeleportToObjectCalls[0].Pos.x, Is.EqualTo(18f).Within(1e-3f));
      Assert.That(TeleportToObjectCalls[0].Pos.y, Is.EqualTo(4.5f).Within(1e-3f));
      Assert.That(TeleportToObjectCalls[0].Pos.z, Is.EqualTo(30f).Within(1e-3f));
      Assert.That(Mathf.Abs(Quaternion.Dot(TeleportToObjectCalls[0].Rot, YawQuaternion(90f))), Is.EqualTo(1f).Within(1e-3f));

      // Case 3: Unloaded rail vehicle resolves BOTH live rail position AND live rail rotation
      VehicleRecallBeaconPrefab.HasTeleportPoint = true;
      VehicleRecallBeaconPrefab.TeleportPointLocalPosition = new Vector3(0f, 2.5f, -2f);
      VehicleRecallBeaconPrefab.TeleportPointLocalRotation = Quaternion.identity;

      var railZdo = CreateZdo(93u, PrefabNames.RailVehicle.GetStableHashCode(), new Vector3(0f, 0f, 0f), Quaternion.identity);
      railZdo.Set(RailZdoVars.RailCarId, "rail-rot-car");
      _registry.Register(903, railZdo.m_uid);

      var railBeaconZdo = CreateZdo(94u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), Vector3.zero);
      railBeaconZdo.Set(VehicleZdoVars.MBParentId, 903);
      railBeaconZdo.Set(VehicleZdoVars.MBPositionHash, Vector3.zero);
      railBeaconZdo.Set(VehicleZdoVars.MBRotationVecHash, new Vector3(0f, 90f, 0f));

      var railService = Substitute.For<IRailNetworkService>();
      railService.IsRailSystemActive.Returns(true);
      railService.TryResolveRailVehiclePose(
          "rail-rot-car",
          railZdo.m_uid.UserID,
          railZdo.m_uid.ID,
          Arg.Any<long>(),
          Arg.Any<Vector3>(),
          out Arg.Any<Vector3>(),
          out Arg.Any<Quaternion>())
        .Returns(call =>
        {
          call[5] = new Vector3(200f, 10f, 300f);
          call[6] = YawQuaternion(90f);
          return true;
        });
      RailServiceRegistry.Register(railService);
      try
      {
        var req3 = new ZPackage();
        req3.Write(903);
        req3.Write(RecallConstants.DefaultRecallEpoch);
        req3.Write(100f);
        req3.Write(1);
        req3.Write(new Vector3(195f, 10f, 300f));
        req3.Write(true);
        req3.SetPos(0);
        InvokePrivateStatic("Server_RequestTeleport", 503L, req3);
        var reply3 = (ZPackage)RpcCalls[RpcCalls.Count - 1].Args[0];
        reply3.SetPos(0);
        InvokePrivateStatic("Client_TeleportReply", 1L, reply3);

        Assert.That(TeleportToVehicleCalls.Count, Is.EqualTo(2));
        // Beacon local (0,0,0) + rot(+90Y)*(0,2.5,-2) = (-2, 2.5, 0)
        // Rail world = (200,10,300) + rot(+90Y)*(-2, 2.5, 0) = (200, 12.5, 302)
        // Combined rot = rot(+90Y) * rot(+90Y) = rot(+180Y)
        Assert.That(TeleportToVehicleCalls[1].Pos.x, Is.EqualTo(200f).Within(1e-3f));
        Assert.That(TeleportToVehicleCalls[1].Pos.y, Is.EqualTo(12.5f).Within(1e-3f));
        Assert.That(TeleportToVehicleCalls[1].Pos.z, Is.EqualTo(302f).Within(1e-3f));
        Assert.That(Mathf.Abs(Quaternion.Dot(TeleportToVehicleCalls[1].Rot, YawQuaternion(180f))), Is.EqualTo(1f).Within(1e-3f));
      }
      finally
      {
        RailServiceRegistry.Reset();
      }
    }
    finally
    {
      SceneViewsByZdo.Clear();
      znetSceneField.SetValue(null, prevNetScene);
    }
  }

  [Test]
  public void ClientChannelVfx_IgnoresStaleSequenceStartAndStop_AndSupportsLegacySequenceZero()
  {
    var playerGo = new GameObject("SequenceLocalPlayer");
    playerGo.transform.position = Vector3.zero;
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(playerGo, player);
    Player.m_localPlayer = player;

    const long remoteSender = 888L;
    var targetPos = new Vector3(300f, 5f, 0f);
    try
    {
      // Start seq=1, then recast seq=2
      var host1 = VehicleRecallRPC.Client_ChannelVfx(remoteSender, true, false, ZDOID.None, Vector3.zero, 3.0f, true, targetPos, channelSequence: 1);
      Assert.That(host1, Is.Not.Null);
      Assert.That(host1!.IsChanneling, Is.True);

      var host2 = VehicleRecallRPC.Client_ChannelVfx(remoteSender, true, false, ZDOID.None, Vector3.zero, 3.0f, true, targetPos, channelSequence: 2);
      Assert.That(host2, Is.SameAs(host1));
      Assert.That(host2!.IsChanneling, Is.True);

      // Delayed stop for seq=1 must NOT kill seq=2
      var ignoredStop = VehicleRecallRPC.Client_ChannelVfx(remoteSender, false, true, ZDOID.None, Vector3.zero, 0f, false, Vector3.zero, channelSequence: 1);
      Assert.That(ignoredStop, Is.Null);
      Assert.That(host2.IsChanneling, Is.True);
      Assert.That(host2.IsBreakEffectActive, Is.False);

      // Delayed start for seq=1 while seq=2 is active must be ignored
      var ignoredStart = VehicleRecallRPC.Client_ChannelVfx(remoteSender, true, false, ZDOID.None, Vector3.one, 3.0f, true, targetPos, channelSequence: 1);
      Assert.That(ignoredStart, Is.Null);
      Assert.That(host2.IsChanneling, Is.True);

      // Matching stop for seq=2 stops channel cleanly
      var stopped = VehicleRecallRPC.Client_ChannelVfx(remoteSender, false, false, ZDOID.None, Vector3.zero, 0f, false, Vector3.zero, channelSequence: 2);
      Assert.That(stopped, Is.SameAs(host2));
      Assert.That(host2.IsChanneling, Is.False);
      Assert.That(host2.IsBreakEffectActive, Is.False);

      // Legacy packets with channelSequence == 0 still work identically
      var legacyHost = VehicleRecallRPC.Client_ChannelVfx(remoteSender, true, false, ZDOID.None, Vector3.zero, 2.0f, false, Vector3.zero, channelSequence: 0);
      Assert.That(legacyHost, Is.Not.Null);
      Assert.That(legacyHost!.IsChanneling, Is.True);
      var legacyStop = VehicleRecallRPC.Client_ChannelVfx(remoteSender, false, true, ZDOID.None, Vector3.zero, 0f, false, Vector3.zero, channelSequence: 0);
      Assert.That(legacyStop, Is.SameAs(legacyHost));
      Assert.That(legacyHost.IsChanneling, Is.False);
      Assert.That(legacyHost.IsBreakEffectActive, Is.True);
    }
    finally
    {
      VehicleRecallRPC.ClearRemoteChannelHosts();
      UnityEngine.Object.Destroy(playerGo);
    }
  }

  [Test]
  public void ClientChannelVfx_AppliesPerPlayerStyleAndActivatesDestinationSkyBeamForNearbyPeer()
  {
    var prevLocal = Player.m_localPlayer;
    var localGo = new GameObject("ObserverAtBeacon");
    var localPlayer = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(localGo, localPlayer);
    Player.m_localPlayer = localPlayer;

    var beaconGo = new GameObject("DestBeacon");
    var beacon = beaconGo.AddComponent<VehicleRecallBeaconComponent>();
    VehicleRecallBeaconComponent.ClearActiveBeacons();
    typeof(VehicleRecallBeaconComponent).GetMethod("OnEnable", AnyMember)!.Invoke(beacon, null);

    try
    {
      const long remoteSender = 4242L;
      var farPlayerOrigin = new Vector3(800f, 5f, 0f);
      var beaconPos = new Vector3(10f, 2f, 20f);
      beaconGo.transform.position = beaconPos;
      var customColor = new Color(0.2f, 0.9f, 0.4f, 0.85f);
      localGo.transform.position = beaconPos + Vector3.right * 5f;

      // Observer is near destination beacon, NOT near farPlayerOrigin -> destination sky beam activates
      var destHost = VehicleRecallRPC.Client_ChannelVfx(
        remoteSender,
        active: true,
        playBreakEffect: false,
        playerZdoId: ZDOID.None,
        playerPos: farPlayerOrigin,
        durationSeconds: 3.0f,
        hasTargetPos: true,
        targetPos: beaconPos,
        channelSequence: 10,
        animationSetOverride: RecallTeleportAnimationSet.HelixSpiral,
        colorOverride: customColor,
        widthScaleOverride: 1.5f);

      Assert.That(destHost, Is.Not.Null);
      Assert.That(destHost!.IsChanneling, Is.True);
      Assert.That(destHost.IsDestinationBeamOnly, Is.True);
      Assert.That(destHost.TargetWorldPosition, Is.EqualTo(farPlayerOrigin));
      Assert.That(destHost.ActiveAnimationSet, Is.EqualTo(RecallTeleportAnimationSet.HelixSpiral));
      Assert.That(destHost.ActiveBeamColor.r, Is.EqualTo(customColor.r).Within(0.01f));
      Assert.That(destHost.ActiveBeamColor.g, Is.EqualTo(customColor.g).Within(0.01f));
      Assert.That(destHost.ActiveBeamColor.b, Is.EqualTo(customColor.b).Within(0.01f));
      Assert.That(destHost.ActiveBeamColor.a, Is.EqualTo(customColor.a).Within(0.01f));
      Assert.That(beacon.IsTeleportPulseActive, Is.True);

      // Observer far from both player and destination sees nothing
      localGo.transform.position = new Vector3(-500f, 0f, -500f);
      var ignored = VehicleRecallRPC.Client_ChannelVfx(
        remoteSender,
        active: true,
        playBreakEffect: false,
        playerZdoId: ZDOID.None,
        playerPos: farPlayerOrigin,
        durationSeconds: 3.0f,
        hasTargetPos: true,
        targetPos: beaconPos,
        channelSequence: 11);
      Assert.That(ignored, Is.Null);

      // Observer moves near recalling player in the same area as the beacon -> full remote channel (not destination-only)
      localGo.transform.position = beaconPos;
      var sameAreaPlayerPos = beaconPos + Vector3.right * 12f;
      var sameAreaHost = VehicleRecallRPC.Client_ChannelVfx(
        remoteSender,
        active: true,
        playBreakEffect: false,
        playerZdoId: ZDOID.None,
        playerPos: sameAreaPlayerPos,
        durationSeconds: 3.0f,
        hasTargetPos: true,
        targetPos: beaconPos,
        channelSequence: 12,
        animationSetOverride: RecallTeleportAnimationSet.LightningPillar,
        colorOverride: Color.cyan,
        widthScaleOverride: 0.8f);

      Assert.That(sameAreaHost, Is.SameAs(destHost));
      Assert.That(sameAreaHost!.IsChanneling, Is.True);
      Assert.That(sameAreaHost.IsDestinationBeamOnly, Is.False);
      Assert.That(sameAreaHost.ActiveAnimationSet, Is.EqualTo(RecallTeleportAnimationSet.LightningPillar));
      Assert.That(sameAreaHost.ActiveBeamColor.g, Is.EqualTo(1f).Within(0.01f));

      // Clean stop turns off the remote host
      VehicleRecallRPC.Client_ChannelVfx(remoteSender, false, false, ZDOID.None, sameAreaPlayerPos, 0f, false, Vector3.zero, channelSequence: 12);
      Assert.That(sameAreaHost.IsChanneling, Is.False);

      // End-to-end RPC ZPackage round-trip for BroadcastVfxToNearbyPeers and BroadcastChannelVfx with style overrides
      VehicleRecallRPC.RegisterAll();
      RPCManager.RegisterAllRPCs();
      RpcCalls.Clear();
      VehicleRecallRPC.BroadcastVfxToNearbyPeers(
        RecallVfxKind.SkyTeleportBeam,
        beaconPos,
        farPlayerOrigin,
        ZDOID.None,
        colorOverride: customColor);
      Assert.That(RpcCalls.Count, Is.EqualTo(1));
      var vfxPkg = (ZPackage)RpcCalls[0].Args[0];
      vfxPkg.SetPos(0);
      var vfxEnum = (System.Collections.IEnumerator)typeof(VehicleRecallRPC)
        .GetMethod("RPC_RecallBeacon_BroadcastVfx", BindingFlags.Static | BindingFlags.NonPublic)!
        .Invoke(null, new object[] { remoteSender, vfxPkg })!;
      while (vfxEnum.MoveNext()) { }

      RpcCalls.Clear();
      VehicleRecallRPC.BroadcastChannelVfx(
        active: true,
        playBreakEffect: false,
        ZDOID.None,
        farPlayerOrigin,
        durationSeconds: 2.5f,
        hasTargetPos: true,
        targetPos: beaconPos,
        channelSequence: 20,
        animationSetOverride: RecallTeleportAnimationSet.OrbitalSwirl,
        colorOverride: customColor,
        widthScaleOverride: 1.3f);
      Assert.That(RpcCalls.Count, Is.EqualTo(1));
      var chanPkg = (ZPackage)RpcCalls[0].Args[0];
      chanPkg.SetPos(0);
      localGo.transform.position = beaconPos;
      var chanEnum = (System.Collections.IEnumerator)typeof(VehicleRecallRPC)
        .GetMethod("RPC_Recall_ChannelVfx", BindingFlags.Static | BindingFlags.NonPublic)!
        .Invoke(null, new object[] { remoteSender, chanPkg })!;
      while (chanEnum.MoveNext()) { }

      Assert.That(destHost.IsChanneling, Is.True);
      Assert.That(destHost.IsDestinationBeamOnly, Is.True);
      Assert.That(destHost.ActiveAnimationSet, Is.EqualTo(RecallTeleportAnimationSet.OrbitalSwirl));
      Assert.That(destHost.ActiveBeamColor.r, Is.EqualTo(customColor.r).Within(0.01f));
      Assert.That(destHost.ActiveBeamColor.g, Is.EqualTo(customColor.g).Within(0.01f));
      Assert.That(destHost.ActiveBeamColor.b, Is.EqualTo(customColor.b).Within(0.01f));
      Assert.That(destHost.ActiveBeamColor.a, Is.EqualTo(customColor.a).Within(0.01f));
    }
    finally
    {
      VehicleRecallBeaconComponent.ClearActiveBeacons();
      VehicleRecallRPC.ClearRemoteChannelHosts();
      Player.m_localPlayer = prevLocal;
      UnityEngine.Object.Destroy(beaconGo);
      UnityEngine.Object.Destroy(localGo);
    }
  }

  [Test]
  public void LiveVehicleBeacon_OverridesStaleZdoPosition_ForStatusAndChannelVfx()
  {
    const int vehicleId = 9001;
    var staleZdoPos = new Vector3(0f, 0f, 0f);
    var liveBeaconPos = new Vector3(250f, 4f, 150f);
    var movedBeaconPos = new Vector3(260f, 4f, 160f);

    var vehZdo = CreateZdo(901u, PrefabNames.WaterVehicleShip.GetStableHashCode(), staleZdoPos);
    _registry.Register(vehicleId, vehZdo.m_uid);

    var beaconZdo = CreateZdo(902u, PrefabNames.VehicleRecallBeacon.GetStableHashCode(), staleZdoPos);
    beaconZdo.Set(VehicleZdoVars.MBParentId, vehicleId);

    var beaconGo = new GameObject("LiveMountedVehicleBeacon");
    beaconGo.transform.position = liveBeaconPos;
    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    typeof(ZNetView).GetField("m_zdo", AnyMember)?.SetValue(nview, beaconZdo);
    _harness.Registry.RegisterComponent(beaconGo, nview);
    var beacon = beaconGo.AddComponent<VehicleRecallBeaconComponent>();
    typeof(VehicleRecallBeaconComponent).GetField("_nview", AnyMember)?.SetValue(beacon, nview);
    VehicleRecallBeaconComponent.ClearActiveBeacons();
    typeof(VehicleRecallBeaconComponent).GetMethod("OnEnable", AnyMember)!.Invoke(beacon, null);

    var prevLocal = Player.m_localPlayer;
    var observerGo = new GameObject("ObserverNearLiveVehicle");
    var observer = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _harness.Registry.RegisterComponent(observerGo, observer);
    Player.m_localPlayer = observer;
    observerGo.transform.position = liveBeaconPos + Vector3.right * 4f;

    try
    {
      // Lookup finds live mounted beacon even though ZDO is at (0,0,0)
      var found = VehicleRecallBeaconComponent.FindBeaconTransformByAnchorId(vehicleId);
      Assert.That(found, Is.SameAs(beaconGo.transform));

      // BuildVehicleStatus reports live beacon position, not stale ZDO.position
      var status = VehicleRecallRPC.BuildVehicleStatus(vehicleId);
      Assert.That(status.Exists, Is.True);
      Assert.That(status.WorldPosition, Is.EqualTo(liveBeaconPos));

      // Remote observer near the LIVE vehicle sees the destination beam even though sender sent staleZdoPos
      var farPlayerOrigin = new Vector3(1200f, 5f, 0f);
      var destHost = VehicleRecallRPC.Client_ChannelVfx(
        sender: 8888L,
        active: true,
        playBreakEffect: false,
        playerZdoId: ZDOID.None,
        playerPos: farPlayerOrigin,
        durationSeconds: 3.0f,
        hasTargetPos: true,
        targetPos: staleZdoPos,
        channelSequence: 1,
        animationSetOverride: RecallTeleportAnimationSet.RisingRings,
        colorOverride: Color.green,
        widthScaleOverride: 1.0f,
        vehiclePersistentId: vehicleId);

      Assert.That(destHost, Is.Not.Null);
      Assert.That(destHost!.IsDestinationBeamOnly, Is.True);
      Assert.That(destHost.DestinationTransform, Is.SameAs(beaconGo.transform));

      // Move vehicle beacon and step channel -> beam tracks live transform position
      beaconGo.transform.position = movedBeaconPos;
      destHost.Step(0.1f);
      Assert.That(destHost.IsChanneling, Is.True);

      // Now observer and recalling player are in the same area as the live vehicle
      var nearPlayerPos = liveBeaconPos + Vector3.forward * 10f;
      var sameAreaHost = VehicleRecallRPC.Client_ChannelVfx(
        sender: 8888L,
        active: true,
        playBreakEffect: false,
        playerZdoId: ZDOID.None,
        playerPos: nearPlayerPos,
        durationSeconds: 3.0f,
        hasTargetPos: true,
        targetPos: staleZdoPos,
        channelSequence: 2,
        animationSetOverride: RecallTeleportAnimationSet.RisingRings,
        colorOverride: Color.green,
        widthScaleOverride: 1.0f,
        vehiclePersistentId: vehicleId);

      Assert.That(sameAreaHost, Is.Not.Null);
      Assert.That(sameAreaHost!.IsDestinationBeamOnly, Is.False);
      Assert.That(sameAreaHost.TargetTransform, Is.SameAs(beaconGo.transform));
      Assert.That(sameAreaHost.TargetWorldPosition, Is.EqualTo(movedBeaconPos));
    }
    finally
    {
      VehicleRecallBeaconComponent.ClearActiveBeacons();
      VehicleRecallRPC.ClearRemoteChannelHosts();
      Player.m_localPlayer = prevLocal;
      UnityEngine.Object.Destroy(beaconGo);
      UnityEngine.Object.Destroy(observerGo);
    }
  }
}
