using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.RPC;

namespace ValheimVehicles.Tests.RPC;

[TestFixture]
[NonParallelizable]
public class RpcEntityAndUtilsTests
{
  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetPeersField =
    typeof(ZNet).GetField("m_peers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetRefPosField =
    typeof(ZNet).GetField("m_referencePosition", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZRoutedRpcInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZRoutedRpcPeersField =
    typeof(ZRoutedRpc).GetField("m_peers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZRoutedRpcServerField =
    typeof(ZRoutedRpc).GetField("m_server", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZRoutedRpcIdField =
    typeof(ZRoutedRpc).GetField("m_id", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    ?? typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManSessionIdField =
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly List<(long TargetPeerId, string MethodName, byte[] Payload)> RecordedRoutedRpcs = new();
  private static Harmony? _rpcHarmony;

  private UnityTestHarness? _unity;
  private object? _prevZNet;
  private object? _prevIsServer;
  private object? _prevZRoutedRpc;
  private object? _prevZNetScene;
  private object? _prevZdoMan;
  private object? _prevLocalPlayer;
  private string _prevExecutingAssemblyName = string.Empty;
  private readonly List<ZDO> _ownedZdos = new();

  private sealed class DummyBehaviour : MonoBehaviour { }

  private static bool Prefix_InvokeRoutedRPC(long targetPeerID, string methodName, object[] parameters)
  {
    byte[] bytes = Array.Empty<byte>();
    if (parameters != null && parameters.Length > 0 && parameters[0] is ZPackage pkg)
    {
      bytes = pkg.GetArray();
    }
    RecordedRoutedRpcs.Add((targetPeerID, methodName, bytes));
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevIsServer = ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;
    _prevZRoutedRpc = ZRoutedRpcInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevLocalPlayer = PlayerLocalField.GetValue(null);
    _prevExecutingAssemblyName = RPCEntity.ExecutingAssemblyName;

    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    ZdoManSessionIdField.SetValue(zdoMan, 1L);
    ZdoManInstanceField.SetValue(null, zdoMan);

    ZNetInstanceField.SetValue(null, null);
    ZRoutedRpcInstanceField.SetValue(null, null);
    ZNetSceneInstanceField.SetValue(null, null);
    PlayerLocalField.SetValue(null, null);
    RecordedRoutedRpcs.Clear();

    _rpcHarmony = new Harmony("ValheimVehicles.Tests.RpcEntityAndUtilsTests");
    var invokeTarget = AccessTools.Method(
      typeof(ZRoutedRpc),
      nameof(ZRoutedRpc.InvokeRoutedRPC),
      new[] { typeof(long), typeof(string), typeof(object[]) });
    _rpcHarmony.Patch(
      invokeTarget,
      prefix: new HarmonyMethod(typeof(RpcEntityAndUtilsTests), nameof(Prefix_InvokeRoutedRPC)));
  }

  [TearDown]
  public void TearDown()
  {
    if (_rpcHarmony != null)
    {
      _rpcHarmony.UnpatchAll(_rpcHarmony.Id);
      _rpcHarmony = null;
    }
    RecordedRoutedRpcs.Clear();

    foreach (var zdo in _ownedZdos)
    {
      ZDOExtraData.Release(zdo, zdo.m_uid);
    }
    _ownedZdos.Clear();

    ZNetInstanceField.SetValue(null, _prevZNet);
    if (ZNetIsServerField.IsStatic && _prevIsServer != null)
    {
      ZNetIsServerField.SetValue(null, _prevIsServer);
    }
    ZRoutedRpcInstanceField.SetValue(null, _prevZRoutedRpc);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    PlayerLocalField.SetValue(null, _prevLocalPlayer);
    RPCEntity.ExecutingAssemblyName = _prevExecutingAssemblyName;

    _unity?.Dispose();
  }

  private ZNet CreateZNet(bool isServer, List<ZNetPeer>? peers = null, Vector3? refPos = null)
  {
    var go = new GameObject("ZNetHost");
    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    _unity!.Registry.RegisterComponent(go, znet);
    ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, isServer);
    ZNetPeersField.SetValue(znet, peers ?? new List<ZNetPeer>());
    if (refPos.HasValue)
    {
      ZNetRefPosField.SetValue(znet, refPos.Value);
    }
    ZNetInstanceField.SetValue(null, znet);
    return znet;
  }

  private static ZRoutedRpc CreateZRoutedRpc(bool isServer, long id, List<ZNetPeer>? peers = null)
  {
    var rpc = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedRpcServerField.SetValue(rpc, isServer);
    ZRoutedRpcIdField.SetValue(rpc, id);
    ZRoutedRpcPeersField.SetValue(rpc, peers ?? new List<ZNetPeer>());
    ZRoutedRpcInstanceField.SetValue(null, rpc);
    return rpc;
  }

  private ZNetScene CreateZNetScene()
  {
    var go = new GameObject("ZNetSceneHost");
    var scene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    _unity!.Registry.RegisterComponent(go, scene);
    ZNetSceneInstanceField.SetValue(null, scene);
    return scene;
  }

  private Player CreateLocalPlayer(Vector3 position, long ownerId)
  {
    var go = new GameObject("LocalPlayer");
    go.transform.position = position;

    var zdo = CreateZdo(position, ownerId, 1u);
    zdo.SetOwnerInternal(ownerId);
    _ownedZdos.Add(zdo);
    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity!.Registry.RegisterComponent(go, nview);
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(nview, zdo);

    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);
    typeof(Character).GetField("m_nview", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(player, nview);

    PlayerLocalField.SetValue(null, player);
    return player;
  }

  private static ZDO CreateZdo(Vector3 position, long ownerId = 1L, uint id = 1u)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(ownerId, id);
    ZdoPositionField.SetValue(zdo, position);
    return zdo;
  }

  private static ZNetPeer CreatePeer(long uid, Vector3 refPos)
  {
    var peer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    peer.m_uid = uid;
    peer.m_refPos = refPos;
    return peer;
  }

  private static ZPackage CreateIntPackage(int value)
  {
    using var ms = new MemoryStream();
    using (var bw = new BinaryWriter(ms))
    {
      bw.Write(value);
    }
    return new ZPackage(ms.ToArray());
  }

  private static void SampleHandler() { }

  // ==================== RPCUtils Tests ====================

  [Test]
  public void RPCUtils_GetRPCPrefix_FormatsStringAndActionMethodName()
  {
    Assert.That(RPCUtils.GetRPCPrefix("SyncAll"), Is.EqualTo($"{ValheimVehiclesPlugin.ModName}_SyncAll"));
    // Regression: GetRPCPrefix(Action) previously returned "..._method" via nameof(method) instead of method.Method.Name.
    Assert.That(RPCUtils.GetRPCPrefix(SampleHandler), Is.EqualTo($"{ValheimVehiclesPlugin.ModName}_{nameof(SampleHandler)}"));
    Assert.Throws<ArgumentNullException>(() => RPCUtils.GetRPCPrefix((Action)null!));
  }

  [Test]
  public void RPCUtils_SafeRPCRegister_AndWithSafeRPCRegister_WaitsUntilSingletonsReadyThenInvokes()
  {
    var invoked = 0;
    var go = new GameObject("RpcRegistrar");
    var host = go.AddComponent<DummyBehaviour>();

    host.WithSafeRPCRegister(() => invoked++);

    // Singletons are still null, so coroutine yields and does not invoke yet.
    Assert.That(invoked, Is.EqualTo(0));
    _unity!.StepUpdate(0.016f);
    Assert.That(invoked, Is.EqualTo(0));

    // Once ZNet, ZRoutedRpc, and ZNetScene are all available, the next tick invokes the callback.
    CreateZNet(isServer: true);
    CreateZRoutedRpc(isServer: true, id: 100L);
    CreateZNetScene();

    _unity.StepUpdate(0.016f);
    Assert.That(invoked, Is.EqualTo(1));
  }

  [Test]
  public void RPCUtils_HasNearbyPlayersOrPeers_ListOverload_ChecksXZDistanceForPlayerAndPeers()
  {
    // Local player within XZ distance (huge Y delta ignored)
    CreateLocalPlayer(new Vector3(10f, 500f, 10f), ownerId: 10L);
    var nearZdo = CreateZdo(new Vector3(20f, 0f, 10f));
    var farZdo = CreateZdo(new Vector3(500f, 0f, 500f));

    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(new List<ZDO> { farZdo, nearZdo }, 50f), Is.True);

    // Local player far and ZNet is null -> false
    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(new List<ZDO> { farZdo }, 50f), Is.False);

    // ZNet present with empty peer list -> false
    CreateZNet(isServer: true, peers: new List<ZNetPeer>());
    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(new List<ZDO> { farZdo }, 50f), Is.False);

    // ZNet has a remote peer near farZdo (ignoring Y)
    var peerNear = CreatePeer(200L, new Vector3(510f, -300f, 500f));
    var peerFar = CreatePeer(201L, new Vector3(9999f, 0f, 9999f));
    CreateZNet(isServer: true, peers: new List<ZNetPeer> { peerFar, peerNear });

    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(new List<ZDO> { farZdo }, 50f), Is.True);
    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(new List<ZDO> { CreateZdo(new Vector3(2000f, 0f, 2000f)) }, 50f), Is.False);
  }

  [Test]
  public void RPCUtils_HasNearbyPlayersOrPeers_SingleZdoOverload_HandlesNullAndDistances()
  {
    Assert.That(RPCUtils.HasNearbyPlayersOrPeers((ZDO)null!, 50f), Is.False);

    var target = CreateZdo(new Vector3(100f, 0f, 100f));

    // No player, no ZNet -> false (regression guard against NRE)
    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(target, 50f), Is.False);

    // Local player within XZ range -> true
    CreateLocalPlayer(new Vector3(120f, 999f, 100f), ownerId: 5L);
    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(target, 50f), Is.True);

    // Move local player away, check remote peers
    PlayerLocalField.SetValue(null, null);
    var farPeer = CreatePeer(1L, new Vector3(500f, 0f, 500f));
    var nearPeer = CreatePeer(2L, new Vector3(110f, -50f, 110f));
    CreateZNet(isServer: true, peers: new List<ZNetPeer> { farPeer });
    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(target, 50f), Is.False);

    CreateZNet(isServer: true, peers: new List<ZNetPeer> { farPeer, nearPeer });
    Assert.That(RPCUtils.HasNearbyPlayersOrPeers(target, 50f), Is.True);
  }

  [Test]
  public void RPCUtils_TryGetNearbyPeers_ReturnsMatchingPlayerAndRemotePeers()
  {
    Assert.That(RPCUtils.TryGetNearbyPeers(null!, 50f, out var empty), Is.False);
    Assert.That(empty, Is.Empty);

    var zdo = CreateZdo(new Vector3(0f, 0f, 0f));
    var localPeer = CreatePeer(77L, new Vector3(500f, 0f, 500f));
    var remoteNear = CreatePeer(88L, new Vector3(15f, 0f, 0f));
    var remoteFar = CreatePeer(99L, new Vector3(300f, 0f, 0f));

    CreateLocalPlayer(new Vector3(5f, 0f, 0f), ownerId: 77L);
    CreateZRoutedRpc(isServer: true, id: 1L, peers: new List<ZNetPeer> { localPeer, remoteNear, remoteFar });
    CreateZNet(isServer: true, peers: new List<ZNetPeer> { remoteNear, remoteFar });

    var found = RPCUtils.TryGetNearbyPeers(zdo, 50f, out var matching);
    Assert.That(found, Is.True);
    Assert.That(matching, Is.EquivalentTo(new[] { localPeer, remoteNear }));

    // Outside distance -> false
    var distant = CreateZdo(new Vector3(5000f, 0f, 5000f));
    Assert.That(RPCUtils.TryGetNearbyPeers(distant, 50f, out var none), Is.False);
    Assert.That(none, Is.Empty);
  }

  [Test]
  public void RPCUtils_RunIfNearby_GuardsServerAndDispatchesLocalAndRemotePeers()
  {
    var zdo = CreateZdo(new Vector3(10f, 0f, 10f));
    var calledPeers = new List<long>();

    // Null ZNet -> no-op
    RPCUtils.RunIfNearby(zdo, 50f, id => calledPeers.Add(id));
    Assert.That(calledPeers, Is.Empty);

    // Non-server client -> no-op
    CreateZNet(isServer: false);
    RPCUtils.RunIfNearby(zdo, 50f, id => calledPeers.Add(id));
    Assert.That(calledPeers, Is.Empty);

    // Server with nearby local player (whose GetPeer returns null) + nearby remote peer
    var remoteNear = CreatePeer(301L, new Vector3(12f, 0f, 10f));
    CreateLocalPlayer(new Vector3(10f, 0f, 10f), ownerId: 50L);
    CreateZRoutedRpc(isServer: true, id: 50L, peers: new List<ZNetPeer> { remoteNear });
    CreateZNet(isServer: true, peers: new List<ZNetPeer> { remoteNear }, refPos: new Vector3(10f, 0f, 10f));

    RPCUtils.RunIfNearby(zdo, 50f, id => calledPeers.Add(id));
    Assert.That(calledPeers, Is.EqualTo(new[] { 50L, 301L }));

    // Server with no nearby peers -> callback not invoked
    calledPeers.Clear();
    var farZdo = CreateZdo(new Vector3(9000f, 0f, 9000f));
    RPCUtils.RunIfNearby(farZdo, 50f, id => calledPeers.Add(id));
    Assert.That(calledPeers, Is.Empty);
  }

  // ==================== RPCEntity Tests ====================

  [Test]
  public void RPCEntity_NameAndGetRPCName_InitializesAssemblyPrefixOnce()
  {
    RPCEntity.ExecutingAssemblyName = string.Empty;
    var entity = new RPCEntity("TestAction", (_, _) => EmptyRoutine());

    var expectedPrefix = typeof(RPCEntity).Assembly.GetName().Name;
    Assert.Multiple(() =>
    {
      Assert.That(entity.Name, Is.EqualTo($"{expectedPrefix}_TestAction"));
      Assert.That(RPCEntity.ExecutingAssemblyName, Is.EqualTo(expectedPrefix));
      Assert.That(RPCEntity.GetRPCName("Second"), Is.EqualTo($"{expectedPrefix}_Second"));
      Assert.That(RPCEntity.RPC_Nearby, Is.EqualTo($"{expectedPrefix}_NearbyOnlyRPC"));
      Assert.That(entity.Action, Is.Not.Null);
    });
  }

  [Test]
  public void RPCEntity_Send_HandlesUnavailableSingletonsBroadcastSelfCallAndRemotePeer()
  {
    var localExecutions = new List<(long Sender, int Value)>();
    IEnumerator Handler(long sender, ZPackage pkg)
    {
      localExecutions.Add((sender, pkg.ReadInt()));
      yield break;
    }

    var entity = new RPCEntity("PayloadRpc", Handler);
    var pkg = CreateIntPackage(1234);

    // Singletons unavailable -> bails cleanly
    entity.Send(pkg);
    Assert.That(localExecutions, Is.Empty);
    Assert.That(RecordedRoutedRpcs, Is.Empty);

    // Local server (m_server=true, m_id=100, GetServerPeerID()=100 when m_server=true)
    CreateZNet(isServer: true);
    CreateZRoutedRpc(isServer: true, id: 100L);

    // 1. Broadcast (peerId == 0) with canRunOnClient=true -> runs locally AND invokes routed RPC
    entity.Send(pkg, canRunOnClient: true);
    Assert.That(localExecutions, Is.EqualTo(new[] { (0L, 1234) }));
    Assert.That(RecordedRoutedRpcs, Has.Count.EqualTo(1));
    Assert.That(RecordedRoutedRpcs[0].TargetPeerId, Is.EqualTo(0L));
    Assert.That(RecordedRoutedRpcs[0].MethodName, Is.EqualTo(entity.Name));

    // 2. Broadcast with canRunOnClient=false -> skips local coroutine, still invokes routed RPC
    localExecutions.Clear();
    RecordedRoutedRpcs.Clear();
    entity.Send(0L, pkg, canRunOnClient: false);
    Assert.That(localExecutions, Is.Empty);
    Assert.That(RecordedRoutedRpcs, Has.Count.EqualTo(1));

    // 3. Self-call on local server (peerId == serverPeerId != 0) -> runs locally, skips InvokeRoutedRPC
    localExecutions.Clear();
    RecordedRoutedRpcs.Clear();
    var serverPeerId = (long)typeof(ZRoutedRpc)
      .GetMethod("GetServerPeerID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .Invoke(ZRoutedRpc.instance, null)!;
    entity.Send(serverPeerId, pkg, canRunOnClient: true);
    Assert.That(localExecutions, Is.EqualTo(new[] { (serverPeerId, 1234) }));
    Assert.That(RecordedRoutedRpcs, Is.Empty);

    // 4. Remote peer call (peerId != 0 && peerId != serverPeerId) -> skips local coroutine, sends routed RPC
    localExecutions.Clear();
    RecordedRoutedRpcs.Clear();
    entity.Send(999L, pkg, canRunOnClient: true);
    Assert.That(localExecutions, Is.Empty);
    Assert.That(RecordedRoutedRpcs, Has.Count.EqualTo(1));
    Assert.That(RecordedRoutedRpcs[0].TargetPeerId, Is.EqualTo(999L));
  }

  [Test]
  public void RPCEntity_SendNearby_GuardsNonServerAndAvoidsDuplicateLocalExecution()
  {
    var localExecutions = new List<(long Sender, int Value)>();
    IEnumerator Handler(long sender, ZPackage pkg)
    {
      localExecutions.Add((sender, pkg.ReadInt()));
      yield break;
    }

    var entity = new RPCEntity("NearbyRpc", Handler);
    var pkg = CreateIntPackage(42);
    var zdo = CreateZdo(new Vector3(0f, 0f, 0f));

    // Null ZNet or non-server client -> no-op
    entity.SendNearby(pkg, zdo, 50f);
    CreateZNet(isServer: false);
    entity.SendNearby(pkg, zdo, 50f);
    Assert.That(localExecutions, Is.Empty);
    Assert.That(RecordedRoutedRpcs, Is.Empty);

    // Case A: Server with nearby remote peer, local player far from ZNet.m_referencePosition
    // so local player owner is NOT in sentPeerIds -> fallback runs local coroutine once.
    var remoteNear = CreatePeer(222L, new Vector3(5f, 0f, 0f));
    CreateLocalPlayer(new Vector3(500f, 0f, 500f), ownerId: 100L);
    CreateZRoutedRpc(isServer: true, id: 100L, peers: new List<ZNetPeer> { remoteNear });
    CreateZNet(isServer: true, peers: new List<ZNetPeer> { remoteNear }, refPos: new Vector3(500f, 0f, 500f));

    entity.SendNearby(pkg, zdo, 50f, canRunOnClient: true);
    Assert.That(RecordedRoutedRpcs, Has.Count.EqualTo(1));
    Assert.That(RecordedRoutedRpcs[0].TargetPeerId, Is.EqualTo(222L));
    Assert.That(localExecutions, Is.EqualTo(new[] { (100L, 42) }));

    // Case B: Local player IS already in sentPeerIds -> does NOT double-invoke local coroutine.
    localExecutions.Clear();
    RecordedRoutedRpcs.Clear();
    CreateLocalPlayer(new Vector3(1f, 0f, 0f), ownerId: 100L);
    CreateZNet(isServer: true, peers: new List<ZNetPeer> { remoteNear }, refPos: new Vector3(1f, 0f, 0f));

    entity.SendNearby(pkg, zdo, 50f, canRunOnClient: true);
    Assert.That(localExecutions, Is.EqualTo(new[] { (100L, 42) }));
    Assert.That(RecordedRoutedRpcs, Has.Count.EqualTo(1));
    Assert.That(RecordedRoutedRpcs[0].TargetPeerId, Is.EqualTo(222L));
  }

  private static IEnumerator EmptyRoutine()
  {
    yield break;
  }
}
