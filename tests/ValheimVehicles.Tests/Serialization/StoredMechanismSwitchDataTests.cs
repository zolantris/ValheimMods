using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Serialization;

[TestFixture]
[NonParallelizable]
public class StoredMechanismSwitchDataTests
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

  private sealed class ZdoTestEnv : IDisposable
  {
    private readonly object? _prevZdoMan;
    private readonly object? _prevZNet;
    private readonly object? _prevIsServer;
    private readonly List<ZDO> _created = new();

    public ZdoTestEnv(long sessionId = 505L)
    {
      _prevZdoMan = ZdoManInstanceField.GetValue(null);
      _prevZNet = ZNetInstanceField.GetValue(null);
      _prevIsServer = ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;

      var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
      ZNetInstanceField.SetValue(null, znet);
      ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, true);

      var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
      ZdoManSessionIdField.SetValue(zdoMan, sessionId);
      ZdoManClientChangeQueueField.SetValue(zdoMan, new HashSet<ZDOID>());
      ZdoManObjectsByIdField.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
      ZdoManInstanceField.SetValue(null, zdoMan);
    }

    public ZDO CreateZdo(long userId, uint id)
    {
      var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
      zdo.m_uid = new ZDOID(userId, id);
      ZdoPositionField.SetValue(zdo, Vector3.zero);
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
    }
  }

  private static (MechanismSwitch sw, ZNetView nv) CreateSwitchWithZdo(
    UnityTestHarness unity,
    ZDO zdo,
    MechanismAction action,
    int targetSwivelId,
    bool hasInitLoaded = true)
  {
    var go = new GameObject("MechanismSwitchObj");
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    unity.Registry.RegisterComponent(go, nv);
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(nv, zdo);

    var sw = (MechanismSwitch)RuntimeHelpers.GetUninitializedObject(typeof(MechanismSwitch));
    unity.Registry.RegisterComponent(go, sw);
    sw.m_nview = nv;
    sw.prefabConfigSync = (MechanismSwitchConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(MechanismSwitchConfigSync));
    unity.Registry.RegisterComponent(go, sw.prefabConfigSync);
    sw.prefabConfigSync.HasInitLoaded = hasInitLoaded;
    typeof(MechanismSwitchConfigSync).BaseType!
      .GetField("_customConfig", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(sw.prefabConfigSync, new MechanismSwitchCustomConfig
      {
        SelectedAction = action,
        TargetSwivelId = targetSwivelId
      });
    sw.hasInitPrefabConfigSync = true;
    typeof(MechanismSwitch)
      .GetField("targetSwivelId", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(sw, targetSwivelId);
    return (sw, nv);
  }

  private static SwivelComponentBridge CreateSwivelBridgeWithZdo(UnityTestHarness unity, ZDO zdo, int persistentId)
  {
    var go = new GameObject($"Swivel_{persistentId}");
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    unity.Registry.RegisterComponent(go, nv);
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(nv, zdo);

    zdo.Set(ZdoVarController.PersistentUidHash, persistentId);
    var bridge = (SwivelComponentBridge)RuntimeHelpers.GetUninitializedObject(typeof(SwivelComponentBridge));
    unity.Registry.RegisterComponent(go, bridge);
    bridge.m_nview = nv;
    typeof(SwivelComponentBridge).GetField("swivelId", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(bridge, persistentId);
    typeof(SwivelComponentBridge).GetField("_persistentZdoId", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(bridge, persistentId);
    return bridge;
  }

  [TestCase("SwivelActivateMode", MechanismAction.SwivelActivateMode)]
  [TestCase("SwivelEditMode", MechanismAction.SwivelEditMode)]
  [TestCase("VehicleDock", MechanismAction.VehicleDock)]
  [TestCase("NotAnAction", MechanismAction.None)]
  [TestCase("", MechanismAction.None)]
  [TestCase(null, MechanismAction.None)]
  public void ParseAction_ParsesValidEnumsAndFallsBackCleanly(string? raw, MechanismAction expected)
  {
    Assert.That(StoredMechanismSwitchDataSerializer.ParseAction(raw), Is.EqualTo(expected));
  }

  [Test]
  public void PopulateCustomPieceDataFromZdo_And_PopulateSwivelConnectionLinks_PreserveNamesAndSwitchConnections()
  {
    using var env = new ZdoTestEnv(505L);

    var swivelZdo = env.CreateZdo(505L, 1u);
    swivelZdo.Set(ZdoVarController.PersistentUidHash, 1001);
    var swivelCfg = new SwivelCustomConfig
    {
      SwivelName = "Cargo Ramp",
      Mode = SwivelMode.Rotate,
      HingeAxes = HingeAxis.X,
      MaxEuler = new Vector3(90f, 0f, 0f),
      StartEuler = new Vector3(0f, 45f, 0f),
      StartPosition = new Vector3(0f, 1f, 0f),
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
      StationDockedState = SwivelStationDockedState.AtTarget,
      LoopMode = SwivelLoopMode.MaxLoops,
      MaxLoops = 2,
      LoopDelayMode = SwivelLoopDelayMode.Delayed,
      LoopDelaySeconds = 1.5f
    };
    swivelCfg.SaveAll(swivelZdo, swivelCfg);

    var switch1Zdo = env.CreateZdo(505L, 2u);
    switch1Zdo.Set(ZdoVarController.PersistentUidHash, 2002);
    switch1Zdo.Set(VehicleZdoVars.ToggleSwitchAction, nameof(MechanismAction.SwivelActivateMode));
    switch1Zdo.Set(VehicleZdoVars.Mechanism_Swivel_TargetId, 1001);

    var switch2Zdo = env.CreateZdo(505L, 3u);
    switch2Zdo.Set(ZdoVarController.PersistentUidHash, 2001);
    switch2Zdo.Set(VehicleZdoVars.ToggleSwitchAction, nameof(MechanismAction.SwivelEditMode));
    switch2Zdo.Set(VehicleZdoVars.Mechanism_Swivel_TargetId, 1001);

    var childPieceZdo = env.CreateZdo(505L, 4u);
    childPieceZdo.Set(ZdoVarController.PersistentUidHash, 3001);
    childPieceZdo.Set(VehicleZdoVars.SwivelParentId, 1001);

    var swivelPiece = new VehicleStorageController.StoredPieceData { PrefabName = PrefabNames.SwivelPrefabName };
    var switch1Piece = new VehicleStorageController.StoredPieceData { PrefabName = PrefabNames.Mechanism_ToggleSwitch };
    var switch2Piece = new VehicleStorageController.StoredPieceData { PrefabName = PrefabNames.Mechanism_ToggleSwitch };
    var childPiece = new VehicleStorageController.StoredPieceData { PrefabName = "wood_floor" };

    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);
    try
    {
      StoredMechanismSwitchDataSerializer.PopulateCustomPieceDataFromZdo(swivelPiece, swivelZdo, PrefabNames.SwivelPrefabName);
      StoredMechanismSwitchDataSerializer.PopulateCustomPieceDataFromZdo(switch1Piece, switch1Zdo, PrefabNames.Mechanism_ToggleSwitch);
      StoredMechanismSwitchDataSerializer.PopulateCustomPieceDataFromZdo(switch2Piece, switch2Zdo, PrefabNames.Mechanism_ToggleSwitch);
      StoredMechanismSwitchDataSerializer.PopulateCustomPieceDataFromZdo(childPiece, childPieceZdo, "wood_floor");
      StoredMechanismSwitchDataSerializer.PopulateCustomPieceDataFromZdo(null!, swivelZdo, PrefabNames.SwivelPrefabName);
      StoredMechanismSwitchDataSerializer.PopulateCustomPieceDataFromZdo(childPiece, null, "wood_floor");
    }
    finally
    {
      global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
    }

    var pieces = new List<VehicleStorageController.StoredPieceData> { swivelPiece, switch1Piece, switch2Piece, childPiece };
    StoredMechanismSwitchDataSerializer.PopulateSwivelConnectionLinks(pieces);

    // JSON round-trip (as done when snapshotting / scrapping a vehicle).
    var json = JsonConvert.SerializeObject(pieces);
    var roundTripped = JsonConvert.DeserializeObject<List<VehicleStorageController.StoredPieceData>>(json)!;

    Assert.Multiple(() =>
    {
      Assert.That(roundTripped[0].PersistentId, Is.EqualTo(1001));
      Assert.That(roundTripped[0].SwivelConfigData!.SwivelName, Is.EqualTo("Cargo Ramp"));
      Assert.That(roundTripped[0].SwivelConfigData!.ConnectedMechanismSwitchIds, Is.EqualTo(new[] { 2001, 2002 }));

      Assert.That(roundTripped[1].PersistentId, Is.EqualTo(2002));
      Assert.That(roundTripped[1].MechanismSwitchData!.SelectedAction, Is.EqualTo(MechanismAction.SwivelActivateMode));
      Assert.That(roundTripped[1].MechanismSwitchData!.TargetSwivelPersistentId, Is.EqualTo(1001));

      Assert.That(roundTripped[2].PersistentId, Is.EqualTo(2001));
      Assert.That(roundTripped[2].MechanismSwitchData!.SelectedAction, Is.EqualTo(MechanismAction.SwivelEditMode));
      Assert.That(roundTripped[2].MechanismSwitchData!.TargetSwivelPersistentId, Is.EqualTo(1001));

      Assert.That(roundTripped[3].PrefabSwivelParentId, Is.EqualTo(1001));
      Assert.That(roundTripped[3].MechanismSwitchData, Is.Null);
    });

    // Reverse index built from ConnectedMechanismSwitchIds maps both switch IDs -> swivel 1001.
    var reverseIndex = StoredMechanismSwitchDataSerializer.BuildSwitchToSwivelReverseIndex(roundTripped);
    Assert.That(reverseIndex[2001], Is.EqualTo(1001));
    Assert.That(reverseIndex[2002], Is.EqualTo(1001));
  }

  [Test]
  public void RemapConnection_RemapsInternalSwivels_UsesReverseIndex_AndClearsExternalTargets()
  {
    var oldToNew = new Dictionary<int, int> { [1001] = 9001 };
    var reverseIndex = new Dictionary<int, int> { [2002] = 1001 };

    // Direct match on internal vehicle swivel
    var direct = StoredMechanismSwitchDataSerializer.RemapConnection(
      new StoredMechanismSwitchData { SelectedAction = MechanismAction.SwivelActivateMode, TargetSwivelPersistentId = 1001 },
      2001,
      oldToNew,
      reverseIndex);
    Assert.That(direct, Is.EqualTo((MechanismAction.SwivelActivateMode, 9001)));

    // Reverse-index fallback when switchData.TargetSwivelPersistentId is 0
    var reversed = StoredMechanismSwitchDataSerializer.RemapConnection(
      new StoredMechanismSwitchData { SelectedAction = MechanismAction.SwivelEditMode, TargetSwivelPersistentId = 0 },
      2002,
      oldToNew,
      reverseIndex);
    Assert.That(reversed, Is.EqualTo((MechanismAction.SwivelEditMode, 9001)));

    // External swivel (not in vehicle map) clears target to 0 while preserving SelectedAction
    var external = StoredMechanismSwitchDataSerializer.RemapConnection(
      new StoredMechanismSwitchData { SelectedAction = MechanismAction.SwivelActivateMode, TargetSwivelPersistentId = 7777 },
      2003,
      oldToNew,
      reverseIndex);
    Assert.That(external, Is.EqualTo((MechanismAction.SwivelActivateMode, 0)));

    // Null switchData / null map defaults cleanly
    var empty = StoredMechanismSwitchDataSerializer.RemapConnection(null, 0, null, null);
    Assert.That(empty, Is.EqualTo((MechanismAction.None, 0)));
  }

  [Test]
  public void FromMechanismSwitch_And_RestorePendingMechanismSwitches_RoundTripEndToEnd()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new ZdoTestEnv(506L);

    var prevWatchController = ZdoWatchController.Instance;
    try
    {
      var watchGo = new GameObject("ZdoWatchHost");
      var watchController = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
      unity.Registry.RegisterComponent(watchGo, watchController);
      var registryField = typeof(ZdoWatchController).GetField("_registry", BindingFlags.Instance | BindingFlags.NonPublic)!;
      registryField.SetValue(watchController, Activator.CreateInstance(registryField.FieldType)!);
      ZdoWatchController.Instance = watchController;

      // 1. Live MechanismSwitch capture (both loaded and ZDO-fallback paths)
      var zdoSource = env.CreateZdo(506L, 10u);
      zdoSource.Set(VehicleZdoVars.ToggleSwitchAction, nameof(MechanismAction.SwivelActivateMode));
      zdoSource.Set(VehicleZdoVars.Mechanism_Swivel_TargetId, 1001);

      var (loadedSwitch, _) = CreateSwitchWithZdo(unity, zdoSource, MechanismAction.SwivelEditMode, 1001, hasInitLoaded: true);
      var capturedLoaded = StoredMechanismSwitchDataSerializer.FromMechanismSwitch(loadedSwitch, zdoSource);
      Assert.That(capturedLoaded!.SelectedAction, Is.EqualTo(MechanismAction.SwivelEditMode));
      Assert.That(capturedLoaded.TargetSwivelPersistentId, Is.EqualTo(1001));

      var (unloadedSwitch, _) = CreateSwitchWithZdo(unity, zdoSource, MechanismAction.CommandsHud, 0, hasInitLoaded: false);
      var capturedFallback = StoredMechanismSwitchDataSerializer.FromMechanismSwitch(unloadedSwitch, zdoSource);
      Assert.That(capturedFallback!.SelectedAction, Is.EqualTo(MechanismAction.SwivelActivateMode));
      Assert.That(capturedFallback.TargetSwivelPersistentId, Is.EqualTo(1001));

      // Null switch delegates cleanly to FromZdo
      var fromNullSwitch = StoredMechanismSwitchDataSerializer.FromMechanismSwitch(null, zdoSource);
      Assert.That(fromNullSwitch!.TargetSwivelPersistentId, Is.EqualTo(1001));
      Assert.That(StoredMechanismSwitchDataSerializer.FromZdo(null), Is.Null);

      // 2. Restore pending mechanism switches onto newly spawned swivel (new persistent ID = 9001)
      var newSwivelZdo = env.CreateZdo(506L, 20u);
      var newSwivelBridge = CreateSwivelBridgeWithZdo(unity, newSwivelZdo, 9001);

      var newSwitchZdo = env.CreateZdo(506L, 21u);
      var (restoredSwitch, _) = CreateSwitchWithZdo(unity, newSwitchZdo, MechanismAction.CommandsHud, 0, hasInitLoaded: true);

      var pending = new List<(MechanismSwitch Switch, StoredMechanismSwitchData? SwitchData, int OldPersistentId)>
      {
        (restoredSwitch, new StoredMechanismSwitchData { SelectedAction = MechanismAction.SwivelActivateMode, TargetSwivelPersistentId = 1001 }, 2001)
      };

      var restoredCount = StoredMechanismSwitchDataSerializer.RestorePendingMechanismSwitches(
        pending,
        new Dictionary<int, int>(), // empty map tests fallback to swivelBridge.GetPersistentId()
        new Dictionary<int, global::ValheimVehicles.Interfaces.ISwivelController> { [1001] = newSwivelBridge },
        new Dictionary<int, int> { [2001] = 1001 });

      Assert.Multiple(() =>
      {
        Assert.That(restoredCount, Is.EqualTo(1));
        Assert.That(restoredSwitch.SelectedAction, Is.EqualTo(MechanismAction.SwivelActivateMode));
        Assert.That(restoredSwitch.TargetSwivelId, Is.EqualTo(9001));
        Assert.That(restoredSwitch.TargetSwivel, Is.SameAs(newSwivelBridge));
        Assert.That(newSwitchZdo.GetString(VehicleZdoVars.ToggleSwitchAction), Is.EqualTo(nameof(MechanismAction.SwivelActivateMode)));
        Assert.That(newSwitchZdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TargetId), Is.EqualTo(9001));
      });

      // Null / empty guards
      Assert.That(StoredMechanismSwitchDataSerializer.ApplyRestoredSwitchData(null, MechanismAction.None, 0), Is.False);
      Assert.That(StoredMechanismSwitchDataSerializer.RestorePendingMechanismSwitches(null, null, null, null), Is.EqualTo(0));
      StoredMechanismSwitchDataSerializer.PopulateSwivelConnectionLinks(null);
      Assert.That(StoredMechanismSwitchDataSerializer.BuildSwitchToSwivelReverseIndex(null), Is.Empty);
      Assert.That(StoredMechanismSwitchDataSerializer.BuildSwitchToSwivelMultiReverseIndex(null), Is.Empty);
    }
    finally
    {
      ZdoWatchController.Instance = prevWatchController;
      rbModule.Reset();
    }
  }

  [Test]
  public void MultiSwivel_SnapshotLinks_MultiReverseIndex_RemapConnections_AndRestoreRoundTrip()
  {
    using var unity = new UnityTestHarness();
    var rbModule = new RigidbodyHarnessModule();
    unity.UseModule(rbModule);
    unity.UseModule(new UnityMathAndHierarchyModule());
    using var env = new ZdoTestEnv(509L);

    try
    {
      var sw1Zdo = env.CreateZdo(509L, 1u);
      var sw2Zdo = env.CreateZdo(509L, 2u);
      var sw1Bridge = CreateSwivelBridgeWithZdo(unity, sw1Zdo, 9101);
      var sw2Bridge = CreateSwivelBridgeWithZdo(unity, sw2Zdo, 9202);

      var multiSwitchData = new StoredMechanismSwitchData
      {
        SelectedAction = MechanismAction.SwivelActivateMode,
        TargetSwivelPersistentId = 1001,
        SwivelTriggerMode = MechanismSwivelTriggerMode.CustomPerSwivel,
        SwivelSyncPhaseAtTarget = true,
        SwivelTargets = new List<StoredMechanismSwivelTarget>
        {
          new() { SwivelPersistentId = 1001, TargetMode = MechanismSwivelTargetMode.StartToEnd },
          new() { SwivelPersistentId = 1002, TargetMode = MechanismSwivelTargetMode.EndToStart },
          new() { SwivelPersistentId = 7777, TargetMode = MechanismSwivelTargetMode.ForceToEnd } // external
        }
      };

      var pieces = new List<VehicleStorageController.StoredPieceData>
      {
        new() { PrefabName = PrefabNames.SwivelPrefabName, PersistentId = 1001, SwivelConfigData = new StoredSwivelCustomConfig() },
        new() { PrefabName = PrefabNames.SwivelPrefabName, PersistentId = 1002, SwivelConfigData = new StoredSwivelCustomConfig() },
        new() { PrefabName = PrefabNames.Mechanism_ToggleSwitch, PersistentId = 2001, MechanismSwitchData = multiSwitchData }
      };

      // Populate links registers switch 2001 on BOTH swivels
      StoredMechanismSwitchDataSerializer.PopulateSwivelConnectionLinks(pieces);
      Assert.Multiple(() =>
      {
        Assert.That(pieces[0].SwivelConfigData!.ConnectedMechanismSwitchIds, Is.EqualTo(new[] { 2001 }));
        Assert.That(pieces[1].SwivelConfigData!.ConnectedMechanismSwitchIds, Is.EqualTo(new[] { 2001 }));
      });

      var multiReverse = StoredMechanismSwitchDataSerializer.BuildSwitchToSwivelMultiReverseIndex(pieces);
      Assert.That(multiReverse[2001], Is.EqualTo(new[] { 1001, 1002 }));

      // RemapConnections drops external swivel 7777 and preserves per-swivel TargetMode
      var oldToNew = new Dictionary<int, int> { [1001] = 9101, [1002] = 9202 };
      var (action, mode, remapped, syncPhase) = StoredMechanismSwitchDataSerializer.RemapConnections(
        multiSwitchData, 2001, oldToNew, null, multiReverse);
      Assert.Multiple(() =>
      {
        Assert.That(action, Is.EqualTo(MechanismAction.SwivelActivateMode));
        Assert.That(mode, Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));
        Assert.That(syncPhase, Is.True);
        Assert.That(remapped, Is.EqualTo(new[]
        {
          new MechanismSwivelTargetEntry(9101, MechanismSwivelTargetMode.StartToEnd),
          new MechanismSwivelTargetEntry(9202, MechanismSwivelTargetMode.EndToStart)
        }));
      });

      // Reverse multi-index fallback when SwitchData has no targets
      var (_, _, fromReverse, _) = StoredMechanismSwitchDataSerializer.RemapConnections(
        new StoredMechanismSwitchData { SelectedAction = MechanismAction.SwivelActivateMode },
        2001, oldToNew, null, multiReverse);
      Assert.That(fromReverse.ConvertAll(x => x.SwivelId), Is.EqualTo(new[] { 9101, 9202 }));

      // RestorePendingMechanismSwitches restores all targets, modes, and phase to live switch & ZDO
      var newSwitchZdo = env.CreateZdo(509L, 3u);
      var (restoredSwitch, _) = CreateSwitchWithZdo(unity, newSwitchZdo, MechanismAction.None, 0, hasInitLoaded: true);
      var pending = new List<(MechanismSwitch, StoredMechanismSwitchData?, int)>
      {
        (restoredSwitch, multiSwitchData, 2001)
      };

      var count = StoredMechanismSwitchDataSerializer.RestorePendingMechanismSwitches(
        pending,
        oldToNew,
        new Dictionary<int, global::ValheimVehicles.Interfaces.ISwivelController>
        {
          [1001] = sw1Bridge,
          [1002] = sw2Bridge
        },
        null,
        multiReverse);

      Assert.Multiple(() =>
      {
        Assert.That(count, Is.EqualTo(1));
        Assert.That(restoredSwitch.SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));
        Assert.That(restoredSwitch.SwivelSyncPhaseAtTarget, Is.True);
        Assert.That(restoredSwitch.TargetSwivelId, Is.EqualTo(9101));
        Assert.That(restoredSwitch.SwivelTargets, Has.Count.EqualTo(2));
        Assert.That(restoredSwitch.SwivelTargets[1], Is.EqualTo(new MechanismSwivelTargetEntry(9202, MechanismSwivelTargetMode.EndToStart)));
        Assert.That(newSwitchZdo.GetString(VehicleZdoVars.Mechanism_Swivel_Targets), Is.EqualTo("9101:0,9202:1"));
        Assert.That(newSwitchZdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TriggerMode), Is.EqualTo((int)MechanismSwivelTriggerMode.CustomPerSwivel));
        Assert.That(newSwitchZdo.GetBool(VehicleZdoVars.Mechanism_Swivel_SyncPhaseAtTarget), Is.True);
      });

      // FromZdo reads multi-swivel ZDO back cleanly
      var roundTripped = StoredMechanismSwitchDataSerializer.FromZdo(newSwitchZdo);
      Assert.Multiple(() =>
      {
        Assert.That(roundTripped, Is.Not.Null);
        Assert.That(roundTripped!.SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));
        Assert.That(roundTripped.SwivelSyncPhaseAtTarget, Is.True);
        Assert.That(roundTripped.SwivelTargets, Has.Count.EqualTo(2));
        Assert.That(roundTripped.TargetSwivelPersistentId, Is.EqualTo(9101));
      });
    }
    finally
    {
      rbModule.Reset();
    }
  }
}
