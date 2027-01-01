using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Integrations;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Interfaces;
using ValheimVehicles.Structs;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class MechanismSwitchConfigSyncTests
{
  private DockingTestScope _scope = null!;
  private Harmony _harmony = null!;

  private static bool _fakeIsValid;
  private static bool _fakeIsOwner;
  private static bool _fakeIsServer;
  private static ZDO? _fakeZdo;
  private static readonly List<(long target, string method, object[] args)> _rpcCalls = new();
  private static readonly List<MechanismSwitchCustomConfig> _committedConfigs = new();
  private static readonly List<string> _registeredRpcNames = new();

  private static readonly FieldInfo SyncCustomConfigField =
    typeof(PrefabConfigSync<MechanismSwitchCustomConfig, IMechanismSwitchConfig>)
      .GetField("_customConfig", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo? ZNetViewFunctionsField =
    typeof(ZNetView).GetField("m_functions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

  private static readonly FieldInfo? ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

  private object? _prevZNet;

  [SetUp]
  public void SetUp()
  {
    _scope = new DockingTestScope();
    _harmony = new Harmony($"com.valheimvehicles.tests.msconfigsync.{Guid.NewGuid():N}");

    _fakeIsValid = true;
    _fakeIsOwner = true;
    _fakeIsServer = true;
    _fakeZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    _rpcCalls.Clear();
    _committedConfigs.Clear();
    _registeredRpcNames.Clear();

    _prevZNet = ZNetInstanceField?.GetValue(null);
    ZNetInstanceField?.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));

    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(MechanismSwitchConfigSyncTests), nameof(ZNetView_IsValid_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
      prefix: new HarmonyMethod(typeof(MechanismSwitchConfigSyncTests), nameof(ZNetView_IsOwner_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(MechanismSwitchConfigSyncTests), nameof(ZNetView_GetZDO_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC),
        new[] { typeof(long), typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(MechanismSwitchConfigSyncTests), nameof(ZNetView_InvokeRPC_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetOwner)),
      prefix: new HarmonyMethod(typeof(MechanismSwitchConfigSyncTests), nameof(ZDO_GetOwner_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(MechanismSwitchConfigSyncTests), nameof(ZNet_IsServer_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabConfigSync<MechanismSwitchCustomConfig, IMechanismSwitchConfig>),
        nameof(PrefabConfigSync<MechanismSwitchCustomConfig, IMechanismSwitchConfig>.CommitConfigChange)),
      prefix: new HarmonyMethod(typeof(MechanismSwitchConfigSyncTests), nameof(CommitConfigChange_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabConfigSync<MechanismSwitchCustomConfig, IMechanismSwitchConfig>),
        nameof(PrefabConfigSync<MechanismSwitchCustomConfig, IMechanismSwitchConfig>.RegisterRPCListeners)),
      prefix: new HarmonyMethod(typeof(MechanismSwitchConfigSyncTests), nameof(SkipBaseRegister_Prefix)));
  }

  [TearDown]
  public void TearDown()
  {
    ZNetInstanceField?.SetValue(null, _prevZNet);
    _harmony.UnpatchAll(_harmony.Id);
    _scope.Dispose();
  }

  [Test]
  public void MechanismSwitchConfigSync_CoversOwnerRequests_RemoteRpcs_Handlers_AndListenerRegistration()
  {
    var go = new GameObject("SwitchSyncHost");
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    if (ZNetViewFunctionsField != null)
    {
      ZNetViewFunctionsField.SetValue(nv, Activator.CreateInstance(ZNetViewFunctionsField.FieldType));
    }
    _scope.Harness.Registry.RegisterComponent(go, nv);

    var sync = (MechanismSwitchConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(MechanismSwitchConfigSync));
    SyncCustomConfigField.SetValue(sync, new MechanismSwitchCustomConfig());
    sync.m_nview = nv;
    sync.InitRPCHandler();
    _scope.Harness.Registry.RegisterComponent(go, sync);

    // 1. Owner Request_SetSelectedAction commits updated action (verifies bug fix over stale Config!)
    _fakeIsValid = true;
    _fakeIsOwner = true;
    sync.Request_SetSelectedAction(MechanismAction.VehicleDock);
    Assert.That(_committedConfigs, Has.Count.EqualTo(1));
    Assert.That(_committedConfigs[0].SelectedAction, Is.EqualTo(MechanismAction.VehicleDock));

    // 2. Owner Request_SetSwivelTargetId & Request_ClearSwivelId
    sync.Request_SetSwivelTargetId(55);
    Assert.That(_committedConfigs, Has.Count.EqualTo(2));
    Assert.That(_committedConfigs[1].TargetSwivelId, Is.EqualTo(55));
    sync.Request_ClearSwivelId();
    Assert.That(_committedConfigs, Has.Count.EqualTo(3));
    Assert.That(_committedConfigs[2].TargetSwivelId, Is.EqualTo(0));

    // 3. Non-owner sends RPC packets to owner
    _fakeIsOwner = false;
    _rpcCalls.Clear();
    sync.Request_SetSelectedAction(MechanismAction.CommandsHud);
    sync.Request_SetSwivelTargetId(77);
    Assert.That(_rpcCalls, Has.Count.EqualTo(2));
    Assert.That(_rpcCalls[0].method, Is.EqualTo("RPC_SetSelectedAction"));
    Assert.That(_rpcCalls[1].method, Is.EqualTo("RPC_SetSwivelTargetId"));

    // 4. Invalid NetView early returns
    _fakeIsValid = false;
    _rpcCalls.Clear();
    sync.Request_SetSelectedAction(MechanismAction.VehicleDock);
    sync.Request_SetSwivelTargetId(88);
    Assert.That(_rpcCalls, Is.Empty);

    // 5. RPC_SetSelectedAction & RPC_SetSwivelTargetId handlers (guards + valid execution)
    var rpcActionMethod = typeof(MechanismSwitchConfigSync).GetMethod("RPC_SetSelectedAction", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var rpcSwivelMethod = typeof(MechanismSwitchConfigSync).GetMethod("RPC_SetSwivelTargetId", BindingFlags.Instance | BindingFlags.NonPublic)!;

    var actionPkg = new ZPackage();
    actionPkg.Write((int)MechanismAction.VehicleDock);
    var swivelPkg = new ZPackage();
    swivelPkg.Write(99);

    // Invalid NetView guard
    _fakeIsValid = false;
    rpcActionMethod.Invoke(sync, new object[] { 1L, actionPkg });
    rpcSwivelMethod.Invoke(sync, new object[] { 1L, swivelPkg });

    // Non-owner / non-server guard
    _fakeIsValid = true;
    _fakeIsOwner = false;
    _fakeIsServer = false;
    rpcActionMethod.Invoke(sync, new object[] { 1L, actionPkg });
    rpcSwivelMethod.Invoke(sync, new object[] { 1L, swivelPkg });

    // Owner + Server valid execution
    _fakeIsOwner = true;
    _fakeIsServer = true;
    _committedConfigs.Clear();
    rpcActionMethod.Invoke(sync, new object[] { 1L, actionPkg });
    rpcSwivelMethod.Invoke(sync, new object[] { 1L, swivelPkg });
    Assert.That(_committedConfigs, Has.Count.EqualTo(2));
    Assert.That(_committedConfigs[0].SelectedAction, Is.EqualTo(MechanismAction.VehicleDock));
    Assert.That(_committedConfigs[1].TargetSwivelId, Is.EqualTo(99));

    // 6. RegisterRPCListeners registers all RPCs on SafeRPCHandler & ZNetView.m_functions
    sync.RegisterRPCListeners();
    Assert.That(sync.rpcHandler, Is.Not.Null);
    Assert.That(sync.rpcHandler!.IsRegistered("RPC_SetSelectedAction"), Is.True);
    Assert.That(sync.rpcHandler!.IsRegistered("RPC_SetSwivelTargetId"), Is.True);
    Assert.That(sync.rpcHandler!.IsRegistered("RPC_SetSwivelTargets"), Is.True);
    Assert.That(sync.rpcHandler!.IsRegistered("RPC_SetSwivelSyncPhase"), Is.True);

    // 7. Multi-swivel targets & sync phase requests (owner, non-owner, invalid NetView, RPC handlers)
    var multiTargets = new List<MechanismSwivelTargetEntry>
    {
      new(101, MechanismSwivelTargetMode.StartToEnd),
      new(202, MechanismSwivelTargetMode.EndToStart)
    };

    _fakeIsValid = true;
    _fakeIsOwner = true;
    _committedConfigs.Clear();
    sync.Request_SetSwivelTargets(multiTargets, MechanismSwivelTriggerMode.CustomPerSwivel);
    sync.Request_SetSwivelSyncPhase(true);
    Assert.That(_committedConfigs, Has.Count.EqualTo(2));
    Assert.That(_committedConfigs[0].SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));
    Assert.That(_committedConfigs[0].SwivelTargets, Is.EqualTo(multiTargets));
    Assert.That(_committedConfigs[0].TargetSwivelId, Is.EqualTo(101));
    Assert.That(_committedConfigs[1].SwivelSyncPhaseAtTarget, Is.True);

    _fakeIsOwner = false;
    _rpcCalls.Clear();
    sync.Request_SetSwivelTargets(multiTargets, MechanismSwivelTriggerMode.SyncAll);
    sync.Request_SetSwivelSyncPhase(false);
    Assert.That(_rpcCalls, Has.Count.EqualTo(2));
    Assert.That(_rpcCalls[0].method, Is.EqualTo("RPC_SetSwivelTargets"));
    Assert.That(_rpcCalls[1].method, Is.EqualTo("RPC_SetSwivelSyncPhase"));

    _fakeIsValid = false;
    _rpcCalls.Clear();
    sync.Request_SetSwivelTargets(multiTargets, MechanismSwivelTriggerMode.SyncAll);
    sync.Request_SetSwivelSyncPhase(true);
    Assert.That(_rpcCalls, Is.Empty);

    var rpcTargetsMethod = typeof(MechanismSwitchConfigSync).GetMethod("RPC_SetSwivelTargets", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var rpcPhaseMethod = typeof(MechanismSwitchConfigSync).GetMethod("RPC_SetSwivelSyncPhase", BindingFlags.Instance | BindingFlags.NonPublic)!;

    var targetsPkg = new ZPackage();
    targetsPkg.Write((int)MechanismSwivelTriggerMode.CustomPerSwivel);
    targetsPkg.Write(MechanismSwivelTargetsCodec.Serialize(multiTargets));
    var phasePkg = new ZPackage();
    phasePkg.Write(true);

    // Invalid / non-owner guards
    _fakeIsValid = false;
    rpcTargetsMethod.Invoke(sync, new object[] { 1L, targetsPkg });
    rpcPhaseMethod.Invoke(sync, new object[] { 1L, phasePkg });
    _fakeIsValid = true;
    _fakeIsOwner = false;
    rpcTargetsMethod.Invoke(sync, new object[] { 1L, targetsPkg });
    rpcPhaseMethod.Invoke(sync, new object[] { 1L, phasePkg });

    // Owner valid execution
    _fakeIsOwner = true;
    _committedConfigs.Clear();
    rpcTargetsMethod.Invoke(sync, new object[] { 1L, targetsPkg });
    rpcPhaseMethod.Invoke(sync, new object[] { 1L, phasePkg });
    Assert.That(_committedConfigs, Has.Count.EqualTo(2));
    Assert.That(_committedConfigs[0].SwivelTargets, Is.EqualTo(multiTargets));
    Assert.That(_committedConfigs[1].SwivelSyncPhaseAtTarget, Is.True);
  }

  private static bool ZNetView_IsValid_Prefix(ref bool __result) { __result = _fakeIsValid; return false; }
  private static bool ZNetView_IsOwner_Prefix(ref bool __result) { __result = _fakeIsOwner; return false; }
  private static bool ZNetView_GetZDO_Prefix(ref ZDO? __result) { __result = _fakeZdo; return false; }
  private static bool ZNetView_InvokeRPC_Prefix(long targetID, string method, object[] parameters)
  {
    _rpcCalls.Add((targetID, method, parameters));
    return false;
  }
  private static bool ZDO_GetOwner_Prefix(ref long __result) { __result = 500L; return false; }
  private static bool ZNet_IsServer_Prefix(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool CommitConfigChange_Prefix(MechanismSwitchCustomConfig __0)
  {
    _committedConfigs.Add(__0);
    return false;
  }
  private static bool SkipBaseRegister_Prefix() => false;
}
