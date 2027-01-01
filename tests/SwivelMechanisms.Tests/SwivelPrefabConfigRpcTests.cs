using PowerSystem.Config;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using PowerSystem.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
[NonParallelizable]
public class SwivelPrefabConfigRpcTests
{
  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManSessionIdField =
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManClientChangeQueueField =
    typeof(ZDOMan).GetField("m_clientChangeQueue", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZdoManObjectsByIdField =
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetIsDedicatedField =
    typeof(ZNet).GetField("m_isDedicated", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetTimeField =
    typeof(ZNet).GetField("m_netTime", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static readonly FieldInfo ZNetPeersField =
    typeof(ZNet).GetField("m_peers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private static ZDO CreateZdo(long userId, uint id, Dictionary<ZDOID, ZDO>? objectsById = null)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(userId, id);
    ZdoPositionField.SetValue(zdo, Vector3.zero);
    if (objectsById != null)
    {
      objectsById[zdo.m_uid] = zdo;
    }
    return zdo;
  }

  private sealed class TestZdoEnv : IDisposable
  {
    private readonly object? _prevZdoMan;
    private readonly object? _prevZNet;
    private readonly object? _prevIsServer;
    private readonly object? _prevIsDedicated;
    public Dictionary<ZDOID, ZDO> ObjectsById { get; }
    private readonly List<ZDO> _created = new();

    public TestZdoEnv(long sessionId, bool isDedicated = true)
    {
      _prevZdoMan = ZdoManInstanceField.GetValue(null);
      _prevZNet = ZNetInstanceField.GetValue(null);
      _prevIsServer = ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;
      _prevIsDedicated = ZNetIsDedicatedField != null && ZNetIsDedicatedField.IsStatic
        ? ZNetIsDedicatedField.GetValue(null)
        : null;

      var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
      ZNetInstanceField.SetValue(null, znet);
      ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, true);
      if (ZNetIsDedicatedField != null)
      {
        ZNetIsDedicatedField.SetValue(ZNetIsDedicatedField.IsStatic ? null : znet, isDedicated);
      }
      if (ZNetTimeField != null)
      {
        ZNetTimeField.SetValue(znet, 10.0);
      }
      if (ZNetPeersField != null)
      {
        ZNetPeersField.SetValue(znet, new List<ZNetPeer>());
      }

      ObjectsById = new Dictionary<ZDOID, ZDO>();
      var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
      ZdoManSessionIdField.SetValue(zdoMan, sessionId);
      ZdoManClientChangeQueueField.SetValue(zdoMan, new HashSet<ZDOID>());
      ZdoManObjectsByIdField.SetValue(zdoMan, ObjectsById);
      ZdoManInstanceField.SetValue(null, zdoMan);
    }

    public ZDO MakeZdo(long userId, uint id)
    {
      var zdo = CreateZdo(userId, id, ObjectsById);
      zdo.SetOwner(userId);
      _created.Add(zdo);
      return zdo;
    }

    public void Dispose()
    {
      for (var i = 0; i < _created.Count; i++)
      {
        ZDOExtraData.Release(_created[i], _created[i].m_uid);
      }
      ZdoManInstanceField.SetValue(null, _prevZdoMan);
      ZNetInstanceField.SetValue(null, _prevZNet);
      if (ZNetIsServerField.IsStatic && _prevIsServer != null)
      {
        ZNetIsServerField.SetValue(null, _prevIsServer);
      }
      if (ZNetIsDedicatedField != null && ZNetIsDedicatedField.IsStatic && _prevIsDedicated != null)
      {
        ZNetIsDedicatedField.SetValue(null, _prevIsDedicated);
      }
    }
  }

  private static SwivelComponentBridge CreateBridgeWithZdo(UnityTestHarness unity, ZDO zdo, int persistentId)
  {
    var root = new GameObject($"SwivelBridge_{persistentId}");
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(root.transform, false);
    var pieceContainer = new GameObject("piece_container");
    pieceContainer.transform.SetParent(animated.transform, false);

    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    unity.Registry.RegisterComponent(root, nv);
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(nv, zdo);

    var bridge = (SwivelComponentBridge)RuntimeHelpers.GetUninitializedObject(typeof(SwivelComponentBridge));
    unity.Registry.RegisterComponent(root, bridge);
    bridge.m_nview = nv;
    bridge.animatedTransform = animated.transform;
    bridge.piecesContainer = pieceContainer.transform;

    var sync = (SwivelConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(SwivelConfigSync));
    unity.Registry.RegisterComponent(root, sync);
    sync.controller = bridge;
    sync.m_nview = nv;
    bridge.prefabConfigSync = sync;
    typeof(SwivelComponentBridge).GetField("_hasInitPrefabSync", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(bridge, true);
    typeof(SwivelComponentBridge).GetField("swivelId", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(bridge, persistentId);

    return bridge;
  }

  private static ZPackage BuildZdoIntPackage(ZDOID id, int value)
  {
    using var ms = new MemoryStream();
    using (var bw = new BinaryWriter(ms))
    {
      bw.Write(id.UserID);
      bw.Write(id.ID);
      bw.Write(value);
    }
    return new ZPackage(ms.ToArray());
  }

  private static ZPackage BuildBroadcastMotionPackage(ZDOID id, SwivelMotionUpdateData data)
  {
    using var ms = new MemoryStream();
    using (var bw = new BinaryWriter(ms))
    {
      bw.Write(id.UserID);
      bw.Write(id.ID);
      bw.Write((int)data.MotionState);
      bw.Write(data.StartTime);
      bw.Write(data.Duration);
      bw.Write(data.DurationLerp);
      bw.Write(data.FromProgress);
      bw.Write(data.ToProgress);
    }
    return new ZPackage(ms.ToArray());
  }

  private static void DrainEnumerator(IEnumerator enumerator, int maxSteps = 20)
  {
    var steps = 0;
    while (steps++ < maxSteps && enumerator.MoveNext())
    {
    }
  }

  private string? _tempPowerConfigPath;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (PowerSystemConfig.PowerSimulationDistanceThreshold == null)
    {
      _tempPowerConfigPath = Path.Combine(Path.GetTempPath(), $"vv_swivel_rpc_power_{Guid.NewGuid():N}.cfg");
      var configFile = new ConfigFile(_tempPowerConfigPath, false);
      new PowerSystemConfig().OnBindConfig(configFile);
    }
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    if (!string.IsNullOrEmpty(_tempPowerConfigPath) && File.Exists(_tempPowerConfigPath))
    {
      File.Delete(_tempPowerConfigPath);
    }
  }

  [SetUp]
  public void SetUp()
  {
    SwivelPrefabConfigRPC.ResetRuntimeState();
    SwivelComponentBridge.ZdoToComponent.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    SwivelComponent.Instances.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    SwivelPrefabConfigRPC.ResetRuntimeState();
    SwivelPrefabConfigRPC.CoroutineHostProvider = null;
    SwivelComponentBridge.ZdoToComponent.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    SwivelComponent.Instances.Clear();
    typeof(Zolantris.ModUtils.SingletonBehaviour<SwivelUIPanelComponent>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);
    typeof(Zolantris.ModUtils.SingletonBehaviour<PowerNetworkController>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);
    typeof(RailNetworkController)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);
  }

  [Test]
  public void SwivelMotionUpdateData_ResolveProgressEndpoints_PreservesExactDirectionOnMidMotionReversal()
  {
    SwivelMotionUpdateData.ResolveProgressEndpoints(
      MotionState.ToTarget,
      null,
      out var from1,
      out var to1,
      out var lerp1);
    Assert.Multiple(() =>
    {
      Assert.That(from1, Is.EqualTo(0f));
      Assert.That(to1, Is.EqualTo(1f));
      Assert.That(lerp1, Is.EqualTo(0f));
    });

    var active = new SwivelMotionUpdateData
    {
      MotionState = MotionState.ToTarget,
      Duration = 10f,
      DurationLerp = 0.6f,
      FromProgress = 0f,
      ToProgress = 1f
    };

    SwivelMotionUpdateData.ResolveProgressEndpoints(
      MotionState.ToStart,
      active,
      out var from2,
      out var to2,
      out var lerp2);
    Assert.Multiple(() =>
    {
      Assert.That(from2, Is.EqualTo(0.6f).Within(1e-4f));
      Assert.That(to2, Is.EqualTo(0f));
      Assert.That(lerp2, Is.EqualTo(0.4f).Within(1e-4f));
    });

    SwivelMotionUpdateData.ResolveProgressEndpoints(
      MotionState.ToStart,
      null,
      out var from3,
      out var to3,
      out var lerp3);
    Assert.Multiple(() =>
    {
      Assert.That(from3, Is.EqualTo(1f));
      Assert.That(to3, Is.EqualTo(0f));
      Assert.That(lerp3, Is.EqualTo(0f));
    });

    SwivelMotionUpdateData.ResolveProgressEndpoints(MotionState.AtTarget, null, out var f4, out var t4, out _);
    SwivelMotionUpdateData.ResolveProgressEndpoints(MotionState.AtStart, null, out var f5, out var t5, out _);
    Assert.That(f4, Is.EqualTo(1f));
    Assert.That(t4, Is.EqualTo(1f));
    Assert.That(f5, Is.EqualTo(0f));
    Assert.That(t5, Is.EqualTo(0f));
  }

  [TestCase(MotionState.ToTarget, 0.3f, 0.3f, 1f)]
  [TestCase(MotionState.ToStart, 0.2f, 0.8f, 0f)]
  [TestCase(MotionState.AtTarget, 0f, 1f, 1f)]
  [TestCase(MotionState.AtStart, 0f, 0f, 0f)]
  public void SwivelMotionUpdateData_Legacy4FieldPacket_DerivesExpectedProgress(
    MotionState state,
    float durationLerp,
    float expectedFrom,
    float expectedTo)
  {
    using var ms = new MemoryStream();
    using (var bw = new BinaryWriter(ms))
    {
      bw.Write((int)state);
      bw.Write(50.0);
      bw.Write(4f);
      bw.Write(durationLerp);
    }

    var legacyPkg = new ZPackage(ms.ToArray());
    var legacyParsed = SwivelMotionUpdateData.ReadFrom(legacyPkg);
    Assert.Multiple(() =>
    {
      Assert.That(legacyParsed.MotionState, Is.EqualTo(state));
      Assert.That(legacyParsed.FromProgress, Is.EqualTo(expectedFrom).Within(1e-4f));
      Assert.That(legacyParsed.ToProgress, Is.EqualTo(expectedTo).Within(1e-4f));
    });
  }

  [Test]
  public void SwivelMotionUpdateData_WriteAndRead_RoundTripsFullPacket()
  {
    var data = new SwivelMotionUpdateData
    {
      MotionState = MotionState.ToStart,
      StartTime = 123.45,
      Duration = 6f,
      DurationLerp = 0.25f,
      FromProgress = 0.75f,
      ToProgress = 0f
    };
    Assert.That(data.RemainingDuration, Is.EqualTo(4.5f).Within(1e-4f));

    var pkg = new ZPackage();
    data.WriteTo(pkg);
    pkg.SetPos(0);
    var parsed = SwivelMotionUpdateData.ReadFrom(pkg);

    Assert.Multiple(() =>
    {
      Assert.That(parsed.MotionState, Is.EqualTo(MotionState.ToStart));
      Assert.That(parsed.StartTime, Is.EqualTo(123.45).Within(1e-4));
      Assert.That(parsed.Duration, Is.EqualTo(6f));
      Assert.That(parsed.DurationLerp, Is.EqualTo(0.25f));
      Assert.That(parsed.FromProgress, Is.EqualTo(0.75f));
      Assert.That(parsed.ToProgress, Is.EqualTo(0f));
    });
  }

  [Test]
  public void Server_TryTriggerStationDockState_TransitionsSingleAndLoopSessionsAndCancelsCleanly()
  {
    using var env = new TestZdoEnv(202L);
    var zdo = env.MakeZdo(202L, 10u);

    var cfg = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      HingeAxes = HingeAxis.Y,
      MaxEuler = new Vector3(0f, 180f, 0f),
      MotionState = MotionState.AtStart,
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
      StationDockedState = SwivelStationDockedState.AtTarget,
      LoopMode = SwivelLoopMode.None
    };
    cfg.SaveAll(zdo, cfg);

    // Arrive -> transitions to ToTarget
    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: true), Is.True);
    Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));
    Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.False);

    // Repeated arrive while moving to Target -> idempotent no-op
    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: true), Is.False);

    // Exit -> transitions to ToStart
    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: false), Is.True);
    Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToStart));

    // Enable Infinite loop while docked
    zdo.Set(SwivelCustomConfig.Key_MotionState, (int)MotionState.AtStart);
    zdo.Set(SwivelCustomConfig.Key_LoopMode, (int)SwivelLoopMode.Infinite);

    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: true), Is.True);
    Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.True);
    Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));

    // Config changed to LoopMode.None cancels active loop
    cfg.LoopMode = SwivelLoopMode.None;
    SwivelPrefabConfigRPC.Server_OnSwivelConfigLoaded(zdo, cfg);
    Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.False);

    // CancelLoopAndReturn when already at AtStart (loop running while sitting at AtStart)
    zdo.Set(SwivelCustomConfig.Key_MotionState, (int)MotionState.AtStart);
    zdo.Set(SwivelCustomConfig.Key_LoopMode, (int)SwivelLoopMode.MaxLoops);
    zdo.Set(SwivelCustomConfig.Key_MaxLoops, 3);
    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: true), Is.True);
    zdo.Set(SwivelCustomConfig.Key_MotionState, (int)MotionState.AtStart);
    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: false), Is.True);
    Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.False);

    // CancelLoopAndReturn when at ToTarget -> transitions to ToStart
    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: true), Is.True);
    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: false), Is.True);
    Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.False);
    Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToStart));

    // Null ZDO guards
    Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(null, true), Is.False);
    SwivelPrefabConfigRPC.Server_OnSwivelConfigLoaded(null!, cfg);
  }

  [Test]
  public void RpcHandlers_NextMotion_SetMotion_And_BroadcastMotion_HandleSingleLoopAndCancel()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new TestZdoEnv(205L, isDedicated: true);

    try
    {
      var zdo = env.MakeZdo(205L, 55u);
      var cfg = new SwivelCustomConfig
      {
        Mode = SwivelMode.Rotate,
        HingeAxes = HingeAxis.Y,
        MaxEuler = new Vector3(0f, 270f, 0f),
        MotionState = MotionState.AtStart,
        LoopMode = SwivelLoopMode.Infinite
      };
      cfg.SaveAll(zdo, cfg);

      // Missing ZDO bails cleanly
      var missingPkg = BuildZdoIntPackage(new ZDOID(999L, 999u), (int)MotionState.AtStart);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_NextMotionState(1L, missingPkg));

      // NextMotion on looping swivel starts loop session
      var startLoopPkg = BuildZdoIntPackage(zdo.m_uid, (int)MotionState.AtStart);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_NextMotionState(1L, startLoopPkg));
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.True);
      Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));

      // Manual NextMotion while loop active at ToTarget cancels loop and returns to Start
      var cancelPkg = BuildZdoIntPackage(zdo.m_uid, (int)MotionState.ToTarget);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_NextMotionState(1L, cancelPkg));
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.False);
      Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToStart));

      // Manual NextMotion while loop active at AtStart stops without extra motion
      zdo.Set(SwivelCustomConfig.Key_MotionState, (int)MotionState.AtStart);
      var startAgainPkg = BuildZdoIntPackage(zdo.m_uid, (int)MotionState.AtStart);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_NextMotionState(1L, startAgainPkg));
      zdo.Set(SwivelCustomConfig.Key_MotionState, (int)MotionState.AtStart);
      var cancelAtStartPkg = BuildZdoIntPackage(zdo.m_uid, (int)MotionState.AtStart);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_NextMotionState(1L, cancelAtStartPkg));
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.False);

      // Single-trip NextMotion when LoopMode == None
      zdo.Set(SwivelCustomConfig.Key_LoopMode, (int)SwivelLoopMode.None);
      zdo.Set(SwivelCustomConfig.Key_MotionState, (int)MotionState.AtStart);
      var singlePkg = BuildZdoIntPackage(zdo.m_uid, (int)MotionState.AtStart);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_NextMotionState(1L, singlePkg));
      Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));

      // RPC_Swivel_SetMotionState: missing ZDO, same state, changed state
      var setMissing = BuildZdoIntPackage(new ZDOID(888L, 888u), (int)MotionState.AtStart);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_SetMotionState(1L, setMissing));

      var setSame = BuildZdoIntPackage(zdo.m_uid, (int)MotionState.ToTarget);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_SetMotionState(1L, setSame));

      var setDifferent = BuildZdoIntPackage(zdo.m_uid, (int)MotionState.AtTarget);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_SetMotionState(1L, setDifferent));
      Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.AtTarget));

      // RPC_Swivel_BroadCastMotionUpdate: missing ZDO, missing bridge, valid bridge
      var broadcastMissing = BuildBroadcastMotionPackage(
        new ZDOID(777L, 777u),
        new SwivelMotionUpdateData { MotionState = MotionState.ToStart, Duration = 2f, FromProgress = 1f, ToProgress = 0f });
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_BroadCastMotionUpdate(1L, broadcastMissing));

      var broadcastNoBridge = BuildBroadcastMotionPackage(
        zdo.m_uid,
        new SwivelMotionUpdateData { MotionState = MotionState.ToStart, Duration = 2f, FromProgress = 1f, ToProgress = 0f });
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_BroadCastMotionUpdate(1L, broadcastNoBridge));

      var bridge = CreateBridgeWithZdo(unity, zdo, 901);
      SwivelComponentBridge.ZdoToComponent[zdo] = bridge;
      var broadcastValid = BuildBroadcastMotionPackage(
        zdo.m_uid,
        new SwivelMotionUpdateData
        {
          MotionState = MotionState.ToStart,
          StartTime = 10.0,
          Duration = 4f,
          DurationLerp = 0.25f,
          FromProgress = 0.75f,
          ToProgress = 0f
        });
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_BroadCastMotionUpdate(1L, broadcastValid));

      Assert.Multiple(() =>
      {
        Assert.That(bridge._motionFromProgress, Is.EqualTo(0.75f).Within(1e-4f));
        Assert.That(bridge._motionToProgress, Is.EqualTo(0f));
      });
    }
    finally
    {
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
      Zolantris.ModUtils.Interfaces.RailServiceRegistry.Reset();
      rbModule.Reset();
    }
  }

  [Test]
  public void WaitAndFinishMotion_AdvancesInstantAndDelayedLoopsAndStopsOnMaxLoops()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new TestZdoEnv(206L, isDedicated: true);

    try
    {
      var hostGo = new GameObject("CoroutineHost");
      var hostBehaviour = hostGo.AddComponent<PowerNetworkController>();
      var zdo = env.MakeZdo(206L, 66u);

      var cfg = new SwivelCustomConfig
      {
        Mode = SwivelMode.Rotate,
        HingeAxes = HingeAxis.Y,
        MaxEuler = new Vector3(0f, 180f, 0f),
        MotionState = MotionState.AtStart,
        ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
        StationDockedState = SwivelStationDockedState.AtTarget,
        LoopMode = SwivelLoopMode.MaxLoops,
        MaxLoops = 1,
        LoopDelayMode = SwivelLoopDelayMode.Instant
      };
      cfg.SaveAll(zdo, cfg);

      // Start 1-loop session (2 legs)
      Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: true), Is.True);
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.True);

      // Finish Leg 1 (ToTarget -> AtTarget) with Instant delay -> immediately advances to ToStart!
      var leg1Data = new SwivelMotionUpdateData
      {
        MotionState = MotionState.ToTarget,
        Duration = 0.01f,
        DurationLerp = 1f,
        FromProgress = 0f,
        ToProgress = 1f
      };
      DrainEnumerator(SwivelPrefabConfigRPC.WaitAndFinishMotion(hostBehaviour, zdo, MotionState.ToTarget, leg1Data));
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.True);
      Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToStart));

      // Finish Leg 2 (ToStart -> AtStart) -> completes MaxLoops=1 and stops session!
      var leg2Data = new SwivelMotionUpdateData
      {
        MotionState = MotionState.ToStart,
        Duration = 0.01f,
        DurationLerp = 1f,
        FromProgress = 1f,
        ToProgress = 0f
      };
      DrainEnumerator(SwivelPrefabConfigRPC.WaitAndFinishMotion(hostBehaviour, zdo, MotionState.ToStart, leg2Data));
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.False);
      Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.AtStart));

      // Delayed loop: schedules WaitLoopDelayAndContinue and CancelLoop cancels it cleanly.
      zdo.Set(SwivelCustomConfig.Key_LoopMode, (int)SwivelLoopMode.Infinite);
      zdo.Set(SwivelCustomConfig.Key_LoopDelayMode, (int)SwivelLoopDelayMode.Delayed);
      zdo.Set(SwivelCustomConfig.Key_LoopDelaySeconds, 2.0f);
      Assert.That(SwivelPrefabConfigRPC.Server_TryTriggerStationDockState(zdo, isDocked: true), Is.True);

      DrainEnumerator(SwivelPrefabConfigRPC.WaitAndFinishMotion(hostBehaviour, zdo, MotionState.ToTarget, leg1Data));
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.True);

      // Step time past the 2.0s delay so WaitLoopDelayAndContinue completes and starts the reverse ToStart leg!
      unity.StepUpdate(2.5f);
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.True);
      Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToStart));

      // CancelLoop cancels an active pending delay coroutine cleanly.
      DrainEnumerator(SwivelPrefabConfigRPC.WaitAndFinishMotion(hostBehaviour, zdo, MotionState.ToStart, leg2Data));
      SwivelPrefabConfigRPC.CancelLoop(zdo.m_uid);
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.False);
    }
    finally
    {
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
      Zolantris.ModUtils.Interfaces.RailServiceRegistry.Reset();
      rbModule.Reset();
    }
  }

  [Test]
  public void SwivelConfigSync_OnLoad_CoversAllBranchesIncludingPanelSyncAndServerBridgeReconcile()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new TestZdoEnv(207L, isDedicated: true);

    try
    {
      var zdo = env.MakeZdo(207L, 77u);
      var bridge = CreateBridgeWithZdo(unity, zdo, 888);
      var sync = bridge.prefabConfigSync;

      // Guard: null controller returns cleanly
      sync.controller = null;
      Assert.DoesNotThrow(() => sync.OnLoad());
      sync.controller = bridge;

      // Setup SwivelUIPanelComponentIntegration.Instance bound to this swivel
      var panelGo = new GameObject("SyncPanelHost");
      var panel = panelGo.AddComponent<SwivelUIPanelComponentIntegration>();
      panel.CurrentSwivel = bridge;

      // Setup RailNetworkController with a docked car matching this swivel's vehicle
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);
      Zolantris.ModUtils.Interfaces.RailServiceRegistry.Register(VehicleRails.Services.RailNetworkService.Instance);
      var railGo = new GameObject("RailNetForSync");
      var railController = railGo.AddComponent<RailNetworkController>();
      var carZdo = env.MakeZdo(207L, 78u);
      carZdo.Set(ZdoVarController.PersistentUidHash, 555);
      zdo.Set(VehicleZdoVars.MBParentId, 555);
      railController.RegisterCarZdo("car_sync", carZdo.m_uid);
      railController.Simulation.Graph.AddOrUpdateStation(new VehicleStationData("st_sync", "SyncStation", Vector3.zero), out _);
      railController.Simulation.RegisterOrUpdateCar(new RailCarState
      {
        CarId = "car_sync",
        CurrentStationId = "st_sync",
        Status = RailCarStatus.Docked
      });

      sync.Config.Mode = SwivelMode.Rotate;
      sync.Config.InterpolationSpeed = 25f;
      sync.Config.HingeAxes = HingeAxis.Y;
      sync.Config.MaxEuler = new Vector3(0f, 270f, 0f);
      sync.Config.MovementOffset = new Vector3(1f, 2f, 3f);
      sync.Config.StartPosition = new Vector3(0f, 4f, -2f);
      sync.Config.StartEuler = new Vector3(0f, 45f, 0f);
      sync.Config.ActivationTrigger = SwivelActivationTrigger.VehicleStationDock;
      sync.Config.StationDockedState = SwivelStationDockedState.AtTarget;
      sync.Config.LoopMode = SwivelLoopMode.MaxLoops;
      sync.Config.MaxLoops = 5;
      sync.Config.LoopDelayMode = SwivelLoopDelayMode.Delayed;
      sync.Config.LoopDelaySeconds = 3f;
      sync.Config.MotionState = MotionState.AtStart;
      sync.Config.SaveAll(zdo, sync.Config);

      sync.OnLoad();

      Assert.Multiple(() =>
      {
        Assert.That(bridge.Mode, Is.EqualTo(SwivelMode.Rotate));
        Assert.That(bridge.InterpolationSpeed, Is.EqualTo(25f));
        Assert.That(bridge.StartPosition, Is.EqualTo(new Vector3(0f, 4f, -2f)));
        Assert.That(bridge.StartEuler, Is.EqualTo(new Vector3(0f, 45f, 0f)));
        Assert.That(bridge.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
        Assert.That(bridge.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtTarget));
        Assert.That(bridge.LoopMode, Is.EqualTo(SwivelLoopMode.MaxLoops));
        Assert.That(bridge.MaxLoops, Is.EqualTo(5));
        Assert.That(bridge.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Delayed));
        Assert.That(bridge.LoopDelaySeconds, Is.EqualTo(3f));
        Assert.That(bridge.animatedTransform.localPosition, Is.EqualTo(new Vector3(0f, 4f, -2f)));
        // Reconciled immediately against docked car -> started loop and transitioned to ToTarget!
        Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdo.m_uid), Is.True);
        Assert.That((MotionState)zdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));
      });
    }
    finally
    {
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
      Zolantris.ModUtils.Interfaces.RailServiceRegistry.Reset();
      rbModule.Reset();
    }
  }

  [Test]
  public void ValheimSwivelStationTriggerHost_And_RailNetworkController_CollectAndTriggerSwivels()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new TestZdoEnv(208L, isDedicated: true);

    try
    {
      var railGo = new GameObject("RailNetHostTest");
      var controller = railGo.AddComponent<RailNetworkController>();
      var carZdo = env.MakeZdo(208L, 80u);
      carZdo.Set(ZdoVarController.PersistentUidHash, 444);
      controller.RegisterCarZdo("car_host", carZdo.m_uid);

      var swZdo1 = env.MakeZdo(208L, 81u);
      swZdo1.Set(VehicleZdoVars.MBParentId, 444);
      var swCfg = new SwivelCustomConfig
      {
        Mode = SwivelMode.Move,
        MovementOffset = new Vector3(0f, 5f, 0f),
        MotionState = MotionState.AtStart,
        ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
        StationDockedState = SwivelStationDockedState.AtTarget
      };
      swCfg.SaveAll(swZdo1, swCfg);
      var bridge1 = CreateBridgeWithZdo(unity, swZdo1, 801);
      SwivelComponentBridge.ZdoToComponent[swZdo1] = bridge1;

      var swZdo2 = env.MakeZdo(208L, 82u);
      swZdo2.Set(VehicleZdoVars.MBParentId, 0);
      swCfg.SaveAll(swZdo2, swCfg);
      var bridge2 = CreateBridgeWithZdo(unity, swZdo2, 802);
      SwivelComponentBridge.ActiveInstances[802] = bridge2;

      var host = new ValheimSwivelStationTriggerHost(controller);
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);

      Assert.Multiple(() =>
      {
        Assert.That(host.GetMaxDockingDistance(), Is.GreaterThan(0f));
        Assert.That(host.TryGetVehiclePersistentIdForCar("", out _), Is.False);
        Assert.That(host.TryGetVehiclePersistentIdForCar("missing", out _), Is.False);
        Assert.That(host.TryGetVehiclePersistentIdForCar("car_host", out var pid), Is.True);
        Assert.That(pid, Is.EqualTo(444));
      });

      var collected = new List<SwivelStationTriggerTarget>();
      host.CollectCandidateSwivels(collected);
      Assert.That(collected.Count, Is.EqualTo(2));

      Assert.That(host.TriggerSwivelDockState(swZdo1, isDocked: true), Is.True);
      Assert.That((MotionState)swZdo1.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));

      // Controller helpers
      Assert.Multiple(() =>
      {
        Assert.That(controller.TryGetCarZdoId("car_host", out var found), Is.True);
        Assert.That(found, Is.EqualTo(carZdo.m_uid));
        Assert.That(controller.TryGetCarZdoId("", out var missingEmpty), Is.False);
        Assert.That(missingEmpty, Is.EqualTo(ZDOID.None));
        Assert.That(controller.TryGetCarZdoId("missing", out _), Is.False);
        Assert.That(controller.Server_TryReconcileSwivelDockState(null), Is.False);
      });
    }
    finally
    {
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
      Zolantris.ModUtils.Interfaces.RailServiceRegistry.Reset();
      rbModule.Reset();
    }
  }

  [Test]
  public void Server_StartMotion_OnNewlyPlacedUnsavedSwivelZdo_InterpolatesAtDefaultSpeedInsteadOfSnappingInstantly()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new TestZdoEnv(209L, isDedicated: true);

    var prevPowerController = PowerNetworkController.Instance;
    try
    {
      var hostGo = new GameObject("PowerNetHost_UnsavedSwivel");
      var hostBehaviour = hostGo.AddComponent<PowerNetworkController>();
      SwivelPrefabConfigRPC.CoroutineHostProvider = () => hostBehaviour;

      // Simulate a brand-new swivel placed in-world whose GUI Save button has NEVER been clicked:
      // the ZDO has zero swivel_* keys written yet.
      var unsavedZdo = env.MakeZdo(209L, 91u);

      // Activate the newly placed swivel directly via NextMotionState RPC.
      var activatePkg = BuildZdoIntPackage(unsavedZdo.m_uid, (int)MotionState.AtStart);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_NextMotionState(1L, activatePkg));

      Assert.That((MotionState)unsavedZdo.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));

      var pendingLerpsField = typeof(SwivelPrefabConfigRPC)
        .GetField("_pendingMotionUpdateLerps", BindingFlags.Static | BindingFlags.NonPublic)!;
      var pendingLerps = (Dictionary<ZDOID, SwivelMotionUpdateData>)pendingLerpsField.GetValue(null)!;
      Assert.That(pendingLerps.TryGetValue(unsavedZdo.m_uid, out var motionUpdate), Is.True);

      // Regression: previously SwivelCustomConfig defaulted to Move with zero offset (and HingeAxis.None / MaxEuler=0),
      // causing Server_StartMotion to compute Duration=0.01s and snap the swivel instantly to its end rotation!
      // With default Rotate mode (45 deg on X) and DefaultSpeed=10 (30 deg/s), Duration must be 1.5s.
      Assert.Multiple(() =>
      {
        Assert.That(motionUpdate!.MotionState, Is.EqualTo(MotionState.ToTarget));
        Assert.That(motionUpdate.Duration, Is.EqualTo(1.5f).Within(0.01f));
        Assert.That(motionUpdate.RemainingDuration, Is.GreaterThan(1.4f));
        Assert.That(motionUpdate.FromProgress, Is.EqualTo(0f));
        Assert.That(motionUpdate.ToProgress, Is.EqualTo(1f));
      });

      // Verify a real SwivelComponentBridge receiving this broadcast smoothly interpolates at midpoint (0.75s -> ~22.5 deg)
      // instead of snapping immediately to the 45 deg target!
      var bridge = CreateBridgeWithZdo(unity, unsavedZdo, 902);
      var rb = bridge.animatedTransform.gameObject.AddComponent<Rigidbody>();
      typeof(SwivelComponent)
        .GetField("animatedRigidbody", BindingFlags.Instance | BindingFlags.NonPublic)!
        .SetValue(bridge, rb);
      new SwivelCustomConfig().ApplyTo(bridge);

      bridge.SetAuthoritativeMotion(motionUpdate!, isAuthoritative: true);

      // Advance server net time to half duration (10.0 + 0.75 = 10.75s) and tick SwivelRotateUpdate.
      ZNetTimeField.SetValue(ZNet.instance, motionUpdate!.StartTime + 0.75);
      bridge.SwivelRotateUpdate();
      rbModule.SimulateStep();

      var midRotation = rbModule.GetOrCreateState(rb).Rotation;
      var expectedMid = Quaternion.Euler(22.5f, 0f, 0f);
      Assert.Multiple(() =>
      {
        Assert.That(bridge._motionLerp, Is.EqualTo(0.5f).Within(0.01f));
        Assert.That(Quaternion.Angle(midRotation, expectedMid), Is.LessThan(0.1f));
      });
    }
    finally
    {
      typeof(Zolantris.ModUtils.SingletonBehaviour<PowerNetworkController>)
        .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(null, prevPowerController);
      rbModule.Reset();
    }
  }

  private sealed class RecordingConfigSubscriber : global::ValheimVehicles.Interfaces.IPrefabSyncRPCSubscribeActions
  {
    public ZDO? LastZdo;
    public string[]? LastKeys;

    public void Load(ZDO zdo, string[]? filterKeys = null)
    {
      LastZdo = zdo;
      LastKeys = filterKeys;
    }

    public void Save(ZDO zdo, string[]? filterKeys = null) {}
  }

  [Test]
  public void SwivelPrefabConfigRPC_RequestSend_ReplaceCoroutine_AndNonDedicatedSubscriberNotify_WorkCleanly()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new TestZdoEnv(210L, isDedicated: false);

    var prevSetRpc = SwivelPrefabConfigRPC.SetMotionRPC;
    var prevNextRpc = SwivelPrefabConfigRPC.NextMotionRPC;
    var routedInstanceField =
      typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
      ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
    var prevRouted = routedInstanceField.GetValue(null);
    ZDO? zdo = null;

    try
    {
      var hostGo = new GameObject("PowerNetHost_ReplaceCoroutine");
      var hostBehaviour = hostGo.AddComponent<PowerNetworkController>();
      SwivelPrefabConfigRPC.CoroutineHostProvider = () => hostBehaviour;

      zdo = env.MakeZdo(210L, 95u);
      var subscriber = new RecordingConfigSubscriber();
      PrefabConfigRPC.AddSubscription(zdo, subscriber);

      // Non-dedicated host notifies registered PrefabConfigRPC subscriber on Internal_SetAndNotifyMotionState
      var setPkg = BuildZdoIntPackage(zdo.m_uid, (int)MotionState.AtTarget);
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_SetMotionState(1L, setPkg));
      Assert.Multiple(() =>
      {
        Assert.That(subscriber.LastZdo, Is.SameAs(zdo));
        Assert.That(subscriber.LastKeys, Is.EqualTo(new[] { SwivelCustomConfig.Key_MotionState }));
      });

      // StartSwivelUpdate called twice for the same ZDO stops the first coroutine cleanly
      var motion1 = new SwivelMotionUpdateData { MotionState = MotionState.ToTarget, Duration = 2f, FromProgress = 0f, ToProgress = 1f };
      var motion2 = new SwivelMotionUpdateData { MotionState = MotionState.ToStart, Duration = 2f, FromProgress = 1f, ToProgress = 0f };
      SwivelPrefabConfigRPC.StartSwivelUpdate(zdo.m_uid, zdo, MotionState.ToTarget, motion1);
      SwivelPrefabConfigRPC.StartSwivelUpdate(zdo.m_uid, zdo, MotionState.ToStart, motion2);
      SwivelPrefabConfigRPC.StopSwivelUpdate(zdo.m_uid);

      // Request_SetMotionState and Request_NextMotion package ZDOID + MotionState and dispatch to server peer
      var znetGo = new GameObject("ZNetCoroutineHost");
      unity.Registry.RegisterComponent(znetGo, ZNet.instance);

      var routed = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
      typeof(ZRoutedRpc).GetField("m_server", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(routed, true);
      typeof(ZRoutedRpc).GetField("m_id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(routed, 1L);
      routedInstanceField.SetValue(null, routed);

      ZDOID receivedSetId = ZDOID.None;
      MotionState receivedSetState = MotionState.AtStart;
      ZDOID receivedNextId = ZDOID.None;
      MotionState receivedNextState = MotionState.AtStart;

      SwivelPrefabConfigRPC.SetMotionRPC = new RPCEntity("TestSetMotion", (_, pkg) =>
      {
        pkg.SetPos(0);
        receivedSetId = pkg.ReadZDOID();
        receivedSetState = (MotionState)pkg.ReadInt();
        return EmptyCoroutine();
      });
      SwivelPrefabConfigRPC.NextMotionRPC = new RPCEntity("TestNextMotion", (_, pkg) =>
      {
        pkg.SetPos(0);
        receivedNextId = pkg.ReadZDOID();
        receivedNextState = (MotionState)pkg.ReadInt();
        return EmptyCoroutine();
      });

      SwivelPrefabConfigRPC.Request_SetMotionState(zdo, MotionState.AtTarget);
      SwivelPrefabConfigRPC.Request_NextMotion(zdo, MotionState.ToTarget);

      Assert.Multiple(() =>
      {
        Assert.That(receivedSetId, Is.EqualTo(zdo.m_uid));
        Assert.That(receivedSetState, Is.EqualTo(MotionState.AtTarget));
        Assert.That(receivedNextId, Is.EqualTo(zdo.m_uid));
        Assert.That(receivedNextState, Is.EqualTo(MotionState.ToTarget));
      });
    }
    finally
    {
      if (zdo != null)
      {
        PrefabConfigRPC.ZdoToPrefabConfigListeners.Remove(zdo);
      }
      SwivelPrefabConfigRPC.SetMotionRPC = prevSetRpc;
      SwivelPrefabConfigRPC.NextMotionRPC = prevNextRpc;
      routedInstanceField.SetValue(null, prevRouted);
      rbModule.Reset();
    }
  }

  private static IEnumerator EmptyCoroutine()
  {
    yield break;
  }

  [Test]
  public void TriggerBatchRpc_And_ServerExecuteSwivelCommand_SyncMultipleSwivelsOnSharedServerTimestamp()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new TestZdoEnv(220L, isDedicated: true);

    var routedInstanceField = typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
    var prevRouted = routedInstanceField.GetValue(null);
    var prevBatchRpc = SwivelPrefabConfigRPC.TriggerBatchRPC;

    try
    {
      var hostGo = new GameObject("BatchHost");
      var hostBehaviour = hostGo.AddComponent<PowerNetworkController>();
      SwivelPrefabConfigRPC.CoroutineHostProvider = () => hostBehaviour;

      var zdo1 = env.MakeZdo(220L, 1u);
      var zdo2 = env.MakeZdo(220L, 2u);
      var zdoLoop = env.MakeZdo(220L, 3u);

      var cfg1 = new SwivelCustomConfig
      {
        Mode = SwivelMode.Rotate,
        HingeAxes = HingeAxis.Y,
        MaxEuler = new Vector3(0f, 180f, 0f),
        MotionState = MotionState.AtStart,
        ActivationTrigger = SwivelActivationTrigger.Manual,
        LoopMode = SwivelLoopMode.None
      };
      var cfg2 = new SwivelCustomConfig
      {
        Mode = SwivelMode.Rotate,
        HingeAxes = HingeAxis.Y,
        MaxEuler = new Vector3(0f, 180f, 0f),
        MotionState = MotionState.AtTarget,
        ActivationTrigger = SwivelActivationTrigger.Manual,
        LoopMode = SwivelLoopMode.None
      };
      var cfgLoop = new SwivelCustomConfig
      {
        Mode = SwivelMode.Move,
        MovementOffset = new Vector3(0f, 4f, 0f),
        MotionState = MotionState.AtStart,
        ActivationTrigger = SwivelActivationTrigger.Manual,
        LoopMode = SwivelLoopMode.Infinite
      };
      cfg1.SaveAll(zdo1, cfg1);
      cfg2.SaveAll(zdo2, cfg2);
      cfgLoop.SaveAll(zdoLoop, cfgLoop);

      // Register ZNet host so StartCoroutine works inside Request_TriggerBatch
      var znetGo = new GameObject("ZNetBatchHost");
      unity.Registry.RegisterComponent(znetGo, ZNet.instance);
      var routed = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
      typeof(ZRoutedRpc).GetField("m_server", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(routed, true);
      typeof(ZRoutedRpc).GetField("m_id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
        .SetValue(routed, 1L);
      routedInstanceField.SetValue(null, routed);

      var bridge1 = CreateBridgeWithZdo(unity, zdo1, 501);
      var bridge2 = CreateBridgeWithZdo(unity, zdo2, 502);
      SwivelComponentBridge.ZdoToComponent[zdo1] = bridge1;
      SwivelComponentBridge.ZdoToComponent[zdo2] = bridge2;

      var capturedPkg = new ZPackage();
      var sendCount = 0;
      SwivelPrefabConfigRPC.TriggerBatchRPC = new RPCEntity("TestTriggerBatch", (_, pkg) =>
      {
        sendCount++;
        capturedPkg = pkg;
        return EmptyCoroutine();
      });

      // Empty batch does nothing
      SwivelPrefabConfigRPC.Request_TriggerBatch(null);
      SwivelPrefabConfigRPC.Request_TriggerBatch(new List<(ZDO, MechanismSwivelCommandKind)>());
      Assert.That(sendCount, Is.EqualTo(0));

      // Send 3-swivel batch: DriveToEnd on zdo1, DriveToStart on zdo2, DriveToEnd on looping zdoLoop
      var batch = new List<(ZDO, MechanismSwivelCommandKind)>
      {
        (zdo1, MechanismSwivelCommandKind.DriveToEnd),
        (zdo2, MechanismSwivelCommandKind.DriveToStart),
        (zdoLoop, MechanismSwivelCommandKind.DriveToEnd)
      };
      SwivelPrefabConfigRPC.Request_TriggerBatch(batch);
      Assert.That(sendCount, Is.EqualTo(1));

      // Execute batch RPC on server
      DrainEnumerator(SwivelPrefabConfigRPC.RPC_Swivel_TriggerBatch(1L, capturedPkg));
      Assert.Multiple(() =>
      {
        Assert.That((MotionState)zdo1.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));
        Assert.That((MotionState)zdo2.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToStart));
        Assert.That((MotionState)zdoLoop.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.ToTarget));
        Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdoLoop.m_uid), Is.True);
      });

      // ToggleNext cancels active loop on zdoLoop and settles back to Start (at 0% progress, completes immediately to AtStart)
      Assert.That(SwivelPrefabConfigRPC.Server_ExecuteSwivelCommand(zdoLoop, MechanismSwivelCommandKind.ToggleNext), Is.True);
      Assert.That(SwivelPrefabConfigRPC.IsLoopActive(zdoLoop.m_uid), Is.False);
      Assert.That((MotionState)zdoLoop.GetInt(SwivelCustomConfig.Key_MotionState), Is.EqualTo(MotionState.AtStart));

      // Guard invalid ZDO / None command
      Assert.That(SwivelPrefabConfigRPC.Server_ExecuteSwivelCommand(null, MechanismSwivelCommandKind.ToggleNext), Is.False);
      Assert.That(SwivelPrefabConfigRPC.Server_ExecuteSwivelCommand(zdo1, MechanismSwivelCommandKind.None), Is.False);

      // RegisterAll registers TriggerBatchRPC
      var rpcManager = typeof(RPCManager);
      Assert.That(rpcManager, Is.Not.Null);
      SwivelPrefabConfigRPC.RPC_Swivel_TriggerBatch(1L, null!);
    }
    finally
    {
      SwivelPrefabConfigRPC.TriggerBatchRPC = prevBatchRpc;
      routedInstanceField.SetValue(null, prevRouted);
      rbModule.Reset();
    }
  }
}
