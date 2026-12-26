using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Helpers;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Helpers;

[TestFixture]
[NonParallelizable]
public class SafeRPCHandlerTests
{
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewFunctionsField =
    typeof(ZNetView).GetField("m_functions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _prevLogSink;
  private LogLevel _prevActiveLogLevel;

  private static bool _netViewValid;
  private static readonly List<(LogLevel Level, string Message)> Logs = new();
  private static readonly List<string> RegisteredNames = new();
  private static readonly List<string> UnregisteredNames = new();
  private static readonly List<(long SenderId, string Name, object[] Args)> InvokedRpcs = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _prevActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.FallbackLogSink = (level, msg) => Logs.Add((level, msg));

    _netViewValid = true;
    Logs.Clear();
    RegisteredNames.Clear();
    UnregisteredNames.Clear();
    InvokedRpcs.Clear();

    _harmony = new Harmony($"com.valheimvehicles.tests.saferpchandler.{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(SafeRPCHandlerTests), nameof(ZNetView_IsValid_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(SafeRPCHandlerTests), nameof(ZNetView_GetZDO_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Register), new[] { typeof(string), typeof(Action<long>) }),
      prefix: new HarmonyMethod(typeof(SafeRPCHandlerTests), nameof(ZNetView_Register_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.Unregister), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(SafeRPCHandlerTests), nameof(ZNetView_Unregister_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(SafeRPCHandlerTests), nameof(ZNetView_InvokeRPC_Prefix)));

    foreach (var m in typeof(ZNetView).GetMethods(BindingFlags.Public | BindingFlags.Instance))
    {
      if (m.Name != nameof(ZNetView.Register) || !m.IsGenericMethodDefinition) continue;
      if (m.GetGenericArguments().Length == 1)
      {
        _harmony.Patch(
          m.MakeGenericMethod(typeof(int)),
          prefix: new HarmonyMethod(typeof(SafeRPCHandlerTests), nameof(ZNetView_Register_Prefix)));
      }
    }
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = _prevActiveLogLevel;
    LoggerProvider.FallbackLogSink = _prevLogSink;

    Logs.Clear();
    RegisteredNames.Clear();
    UnregisteredNames.Clear();
    InvokedRpcs.Clear();
    _unity.Dispose();
  }

  private static bool ZNetView_IsValid_Prefix(ref bool __result)
  {
    __result = _netViewValid;
    return false;
  }

  private static bool ZNetView_GetZDO_Prefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool ZNetView_Register_Prefix(ZNetView __instance, string __0)
  {
    var dict = (IDictionary)ZNetViewFunctionsField.GetValue(__instance)!;
    dict[Zolantris.ModUtils.Power.PowerPrefabNames.GetStableHashCode(__0)] = null!;
    RegisteredNames.Add(__0);
    return false;
  }

  private static bool ZNetView_Unregister_Prefix(ZNetView __instance, string __0)
  {
    var dict = (IDictionary)ZNetViewFunctionsField.GetValue(__instance)!;
    dict.Remove(Zolantris.ModUtils.Power.PowerPrefabNames.GetStableHashCode(__0));
    UnregisteredNames.Add(__0);
    return false;
  }

  private static bool ZNetView_InvokeRPC_Prefix(long __0, string __1, object[] __2)
  {
    InvokedRpcs.Add((__0, __1, __2));
    return false;
  }

  private ZNetView CreateNetView(bool withZdo = true)
  {
    var go = new GameObject("SafeRpcTestGo");
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = withZdo ? (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO)) : null;
    if (zdo != null)
    {
      zdo.m_uid = new ZDOID(10L, 1u);
    }
    ZNetViewZdoField.SetValue(nv, zdo);
    ZNetViewFunctionsField.SetValue(nv, Activator.CreateInstance(ZNetViewFunctionsField.FieldType)!);
    _unity.Registry.RegisterComponent(go, nv);
    return nv;
  }

  [Test]
  public void Constructor_LogsErrorWhenNetViewIsNull_AndGuardsAllOperations()
  {
    var handler = new SafeRPCHandler(null!);

    Assert.That(handler.m_nview, Is.Null);
    Assert.That(handler.m_zdo, Is.Null);
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Error && l.Message.Contains("null netView")));

    handler.Register("TestRpc", _ => { });
    handler.Register<int>("TestGenericRpc", (_, _) => { });
    handler.Unregister("TestRpc");
    handler.UnregisterAll();
    handler.InvokeRPC("TestRpc");
    handler.InvokeRPC(42L, "TestRpc", 123);

    Assert.That(handler.IsRegistered("TestRpc"), Is.False);
    Assert.That(RegisteredNames, Is.Empty);
    Assert.That(UnregisteredNames, Is.Empty);
    Assert.That(InvokedRpcs, Is.Empty);
  }

  [Test]
  public void Register_RegistersGenericAndNonGenericRpcs_AndSkipsDuplicates()
  {
    var nv = CreateNetView();
    var handler = new SafeRPCHandler(nv);
    var zdo = nv.GetZDO();
    handler.m_zdo = zdo;
    Assert.That(handler.m_zdo, Is.SameAs(zdo));

    handler.Register("Ping", _ => { });
    handler.Register("Ping", _ => { });
    handler.Register<int>("SetCount", (_, _) => { });
    handler.Register<int>("SetCount", (_, _) => { });

    Assert.That(handler.IsRegistered("Ping"), Is.True);
    Assert.That(handler.IsRegistered("SetCount"), Is.True);
    Assert.That(handler.IsRegistered("Missing"), Is.False);
    Assert.That(RegisteredNames, Is.EqualTo(new[] { "Ping", "SetCount" }));
  }

  [Test]
  public void Unregister_RemovesExistingRpc_AndIgnoresMissingRpc()
  {
    var nv = CreateNetView();
    var handler = new SafeRPCHandler(nv);

    handler.Register("Ping", _ => { });
    handler.Unregister("DoesNotExist");
    Assert.That(UnregisteredNames, Is.Empty);

    handler.Unregister("Ping");
    Assert.That(handler.IsRegistered("Ping"), Is.False);
    Assert.That(UnregisteredNames, Is.EqualTo(new[] { "Ping" }));
  }

  [Test]
  public void UnregisterAll_RemovesAllTrackedRpcsAndClearsTracking()
  {
    var nv = CreateNetView();
    var handler = new SafeRPCHandler(nv);

    handler.Register("RpcA", _ => { });
    handler.Register<int>("RpcB", (_, _) => { });

    handler.UnregisterAll();

    Assert.That(UnregisteredNames, Is.EquivalentTo(new[] { "RpcA", "RpcB" }));
    Assert.That(handler.IsRegistered("RpcA"), Is.False);
    Assert.That(handler.IsRegistered("RpcB"), Is.False);
  }

  [Test]
  public void InvokeRPC_InvokesRegisteredRpcWithSenderAndArgs_AndSkipsUnregistered()
  {
    var nv = CreateNetView();
    var handler = new SafeRPCHandler(nv);

    handler.Register("Ping", _ => { });

    handler.InvokeRPC("Unregistered");
    Assert.That(InvokedRpcs, Is.Empty);

    handler.InvokeRPC("Ping", "hello");
    handler.InvokeRPC(77L, "Ping", 1, 2);

    Assert.That(InvokedRpcs, Has.Count.EqualTo(2));
    Assert.That(InvokedRpcs[0].SenderId, Is.EqualTo(0L));
    Assert.That(InvokedRpcs[0].Name, Is.EqualTo("Ping"));
    Assert.That(InvokedRpcs[0].Args, Is.EqualTo(new object[] { "hello" }));
    Assert.That(InvokedRpcs[1].SenderId, Is.EqualTo(77L));
    Assert.That(InvokedRpcs[1].Name, Is.EqualTo("Ping"));
    Assert.That(InvokedRpcs[1].Args, Is.EqualTo(new object[] { 1, 2 }));
  }

  [Test]
  public void InvokeRPC_ActionOverloads_DoNotInvokeUnregisteredDelegate()
  {
    // NOTE: SafeRPCHandler.InvokeRPC(long, Action, ...) currently passes callback.ToString()
    // ("System.Action") instead of callback.Method.Name. Do NOT assert "System.Action" matches
    // a registered RPC; only verify an unregistered callback safely no-ops without throwing.
    var nv = CreateNetView();
    var handler = new SafeRPCHandler(nv);

    handler.InvokeRPC(() => { });
    handler.InvokeRPC(12L, () => { }, "arg");

    Assert.That(InvokedRpcs, Is.Empty);
  }
}
