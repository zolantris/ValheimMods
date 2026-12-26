using PowerSystem.Config;
using PowerSystem.UI;
using PowerSystem.Integrations;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.Patches;
using ValheimVehicles.RPC;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using ValheimVehicles.UI;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
[NonParallelizable]
public class PowerPylonAndRpcPatchTests
{
  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManSessionIdField =
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RpcLastRoutedField =
    typeof(RPCManager).GetField("_lastRoutedRpcInstance", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedFunctionsField =
    typeof(ZRoutedRpc).GetField("m_functions", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
  private static readonly FieldInfo ControllerNextUpdateField =
    typeof(PowerNetworkController).GetField("_nextUpdate", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevRouted;
  private bool _prevCanShow;
  private Func<string, string, string>? _prevLocalizer;
  private bool _prevRpcHasReg;
  private object? _prevRpcLastRouted;
  private Dictionary<string, RPCEntity> _prevRpcEntities = null!;
  private HashSet<string> _prevRpcNames = null!;
  private Dictionary<int, string> _prevRpcHashes = null!;
  private string _tempCfgPath = string.Empty;

  private static bool _fakeIsDedicated;
  private static bool _fakeNvValid = true;
  private static bool _fakeZdoValid = true;
  private static long _lastSetOwner;
  private static readonly Dictionary<ZDO, string> FakeZdoStrings = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _harmony = new Harmony($"test.power-pylon-and-rpc-patch.{Guid.NewGuid():N}");

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevRouted = ZRoutedInstanceField.GetValue(null);
    _prevCanShow = PowerNetworkController.CanShowNetworkData;
    _prevLocalizer = PowerLocalization.LocalizeHandler;
    _prevRpcHasReg = RPCManager.HasRegistered;
    _prevRpcLastRouted = RpcLastRoutedField.GetValue(null);
    _prevRpcEntities = new Dictionary<string, RPCEntity>(RPCManager.rpcEntities);
    _prevRpcNames = new HashSet<string>(RPCManager.registeredRpcNames);
    _prevRpcHashes = new Dictionary<int, string>(RPCManager.RPCHashIdsToHashNames);

    _fakeIsDedicated = false;
    _fakeNvValid = true;
    _fakeZdoValid = true;
    _lastSetOwner = 0L;
    FakeZdoStrings.Clear();
    PowerSystemRegistry._byZdoId.Clear();
    PowerSystemRegistry._byData.Clear();
    PowerSystemRegistry._pylons.Clear();
    RPCManager.ClearModuleRegistrarsForTests();
    RPCManager_Patches.ResetForTests();

    if (PowerSystemConfig.PowerPylonRange == null || PowerSystemConfig.PowerMechanismRange == null)
    {
      _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_m8_{Guid.NewGuid():N}.cfg");
      var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
      PowerSystemConfig.PowerPylonRange ??= cfg.Bind("PowerSystem", "PowerPylonRange", 30f);
      PowerSystemConfig.PowerMechanismRange ??= cfg.Bind("PowerSystem", "PowerMechanismRange", 12f);
    }

    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);
    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    ZdoManSessionIdField.SetValue(zdoMan, 777L);
    ZdoManInstanceField.SetValue(null, zdoMan);

    _harmony.Patch(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(ZNet_IsDedicated_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(ZNetView_IsValid_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(ZDO_IsValid_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner), new[] { typeof(long) }),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(ZDO_SetOwner_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(ZDO_GetString_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(ZDO_GetInt_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(ZDO_GetBool_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(ZDO_GetPosition_Prefix)));
    _harmony.Patch(AccessTools.Method(typeof(PowerSettingsUIPanel), nameof(PowerSettingsUIPanel.EnsureInstance)),
      prefix: new HarmonyMethod(typeof(PowerPylonAndRpcPatchTests), nameof(SkipPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    PowerSystemRegistry._byZdoId.Clear();
    PowerSystemRegistry._byData.Clear();
    PowerSystemRegistry._pylons.Clear();
    PowerNetworkController.CanShowNetworkData = _prevCanShow;
    PowerLocalization.LocalizeHandler = _prevLocalizer;
    typeof(SingletonBehaviour<PowerNetworkController>)
      .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(null, null);

    RPCManager.ClearModuleRegistrarsForTests();
    RPCManager_Patches.ResetForTests();
    RPCManager.rpcEntities.Clear();
    foreach (var kv in _prevRpcEntities) RPCManager.rpcEntities[kv.Key] = kv.Value;
    RPCManager.registeredRpcNames.Clear();
    foreach (var n in _prevRpcNames) RPCManager.registeredRpcNames.Add(n);
    RPCManager.RPCHashIdsToHashNames.Clear();
    foreach (var kv in _prevRpcHashes) RPCManager.RPCHashIdsToHashNames[kv.Key] = kv.Value;
    RPCManager.HasRegistered = _prevRpcHasReg;
    RpcLastRoutedField.SetValue(null, _prevRpcLastRouted);

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZRoutedInstanceField.SetValue(null, _prevRouted);

    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      File.Delete(_tempCfgPath);
    }
  }

  private static bool ZNet_IsDedicated_Prefix(ref bool __result) { __result = _fakeIsDedicated; return false; }
  private static bool ZNetView_IsValid_Prefix(ref bool __result) { __result = _fakeNvValid; return false; }
  private static bool ZDO_IsValid_Prefix(ref bool __result) { __result = _fakeZdoValid; return false; }
  private static bool ZDO_SetOwner_Prefix(long __0) { _lastSetOwner = __0; return false; }
  private static bool ZDO_GetString_Prefix(ZDO __instance, string __0, string __1, ref string __result)
  {
    __result = FakeZdoStrings.TryGetValue(__instance, out var v) && __0 == PowerZdoVars.PowerSystem_NetworkId ? v : __1;
    return false;
  }
  private static bool ZDO_GetInt_Prefix(int __1, ref int __result) { __result = __1; return false; }
  private static bool ZDO_GetBool_Prefix(bool __1, ref bool __result) { __result = __1; return false; }
  private static bool ZDO_GetPosition_Prefix(ref Vector3 __result) { __result = Vector3.zero; return false; }
  private static bool SkipPrefix() => false;

  [Test]
  public void RPCManager_RunModuleRegistrars_IsIdempotent_And_SupportsLateRegistrars()
  {
    var count1 = 0;
    var count2 = 0;
    Action r1 = () => count1++;
    Action r2 = () => count2++;

    RPCManager.RegisterModuleRegistrar(r1);
    RPCManager.RunModuleRegistrars();
    Assert.That(count1, Is.EqualTo(1));

    // Re-running does not re-execute r1
    RPCManager.RunModuleRegistrars();
    Assert.That(count1, Is.EqualTo(1));

    // Late-registered module registrar executes on next RunModuleRegistrars without re-running r1
    RPCManager.RegisterModuleRegistrar(r2);
    RPCManager.RunModuleRegistrars();
    Assert.That(count1, Is.EqualTo(1));
    Assert.That(count2, Is.EqualTo(1));
  }

  [Test]
  public void RPCManager_Patches_RegisterAllAndPostfixHooks_RunModuleRegistrars()
  {
    RPCManager.rpcEntities.Clear();
    RPCManager.registeredRpcNames.Clear();
    RPCManager.RPCHashIdsToHashNames.Clear();
    RPCManager.HasRegistered = false;
    RpcLastRoutedField.SetValue(null, null);

    var routed = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    ZRoutedFunctionsField.SetValue(routed, Activator.CreateInstance(ZRoutedFunctionsField.FieldType)!);
    ZRoutedInstanceField.SetValue(null, routed);

    var moduleRegistrarRuns = 0;
    RPCManager.RegisterModuleRegistrar(() => moduleRegistrarRuns++);

    RPCManager_Patches.RegisterAllRPCs();
    Assert.That(RPCManager_Patches.hasRegisteredAllRPCs, Is.True);
    Assert.That(moduleRegistrarRuns, Is.EqualTo(1));

    // Calling via all 3 Harmony postfix hooks stays idempotent
    typeof(RPCManager_Patches).GetMethod("Game_Start_InjectRPC", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
    typeof(RPCManager_Patches).GetMethod("ZNetScene_Awake_InjectRPC", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
    typeof(RPCManager_Patches).GetMethod("ZNet_Start_InjectRPC", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
    Assert.That(moduleRegistrarRuns, Is.EqualTo(1));
  }

  [Test]
  public void PowerPylonComponentIntegration_LifecycleSyncHoverAndInteract()
  {
    PowerLocalization.LocalizeHandler = (_, fallback) => $"LOC:{fallback}";

    var go = new GameObject("PylonIntegrationTest");
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(88L, 1u);
    ZdoPrefabField.SetValue(zdo, PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Pylon));

    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(go, nv);

    var pylon = go.AddComponent<PowerPylonComponentIntegration>();
    Assert.That(pylon.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(pylon.UseItem(null!, null!), Is.False);
    pylon.m_zdo = zdo;
    Assert.That(pylon.m_zdo, Is.SameAs(zdo));

    // Empty NetworkId hover
    Assert.That(pylon.GetHoverName(), Is.EqualTo("LOC:Power Pylon"));

    // ZDO string fallback path
    FakeZdoStrings[zdo] = "net_zdo";
    PowerNetworkController.CanShowNetworkData = false;
    Assert.That(pylon.GetHoverName(), Is.EqualTo("LOC:Power Pylon (Network: net_zdo)"));
    Assert.That(pylon.GetHoverText(), Does.Contain("LOC:[E] Hide Network Info"));

    // Registry lookup takes priority
    var data = new PowerPylonData(zdo) { NetworkId = "net_reg" };
    PowerSystemRegistry.Register(zdo, data);
    PowerNetworkController.CanShowNetworkData = true;
    Assert.That(pylon.GetHoverName(), Is.EqualTo("LOC:Power Pylon (Network: net_reg)"));
    Assert.That(pylon.GetHoverText(), Does.Contain("LOC:[E] Show Network Info"));

    // Non-hold Interact toggles CanShowNetworkData
    Assert.That(pylon.Interact(null!, hold: false, alt: false), Is.True);
    Assert.That(PowerNetworkController.CanShowNetworkData, Is.False);

    // Hold Interact opens power settings UI
    string? openedLabel = null;
    Action<ZDO, string> handler = (_, lbl) => openedLabel = lbl;
    PowerUIEvents.OpenPowerPieceRequested += handler;
    try
    {
      Assert.That(pylon.Interact(null!, hold: true, alt: false), Is.True);
      Assert.That(openedLabel, Is.EqualTo("LOC:Power Pylon"));
    }
    finally
    {
      PowerUIEvents.OpenPowerPieceRequested -= handler;
    }

    // Start() on dedicated server claims ownership
    _fakeIsDedicated = true;
    _lastSetOwner = 0L;
    typeof(PowerPylonComponentIntegration)
      .GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(pylon, null);
    _unity.StepUpdate(0.1f);
    Assert.That(_lastSetOwner, Is.EqualTo(777L));
  }

  [Test]
  public void PowerNetworkController_FixedUpdateAndOnDestroy_ExecuteCleanly()
  {
    var go = new GameObject("NetworkControllerTest");
    var controller = go.AddComponent<PowerNetworkController>();
    var fixedUpdate = typeof(PowerNetworkController).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(PowerNetworkController).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    // Early return branch when Time.time < _nextUpdate
    ControllerNextUpdateField.SetValue(controller, 99999f);
    fixedUpdate.Invoke(controller, null);
    Assert.That((float)ControllerNextUpdateField.GetValue(controller)!, Is.EqualTo(99999f));

    // Update branch when Time.time >= _nextUpdate
    ControllerNextUpdateField.SetValue(controller, -1f);
    fixedUpdate.Invoke(controller, null);
    Assert.That((float)ControllerNextUpdateField.GetValue(controller)!, Is.GreaterThan(0f));

    onDestroy.Invoke(controller, null);
  }
}
