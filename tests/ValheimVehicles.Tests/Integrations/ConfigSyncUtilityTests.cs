using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Integrations;

[TestFixture]
[NonParallelizable]
public class ConfigSyncUtilityTests
{
  private interface ITestController
  {
    int Value { get; set; }
    string Label { get; set; }
  }

  private sealed class TestController : ITestController
  {
    public int Value { get; set; }
    public string Label { get; set; } = string.Empty;
  }

  private sealed class TestConfigPublicHash : ISerializableConfig<TestConfigPublicHash, ITestController>
  {
    public int Value;
    public string Label = string.Empty;
    public bool ThrowOnSerialize;

    public void ApplyFrom(ITestController component)
    {
      Value = component.Value;
      Label = component.Label;
    }

    public void ApplyTo(ITestController component)
    {
      component.Value = Value;
      component.Label = Label;
    }

    public TestConfigPublicHash Load(ZDO zdo, ITestController component, string[]? filterKeys = null) => this;
    public void Save(ZDO zdo, TestConfigPublicHash config, string[]? filterKeys = null) { }

    public void Serialize(ZPackage pkg)
    {
      if (ThrowOnSerialize) throw new InvalidOperationException("Serialize boom");
      pkg.Write(Value);
      pkg.Write(Label);
    }

    public TestConfigPublicHash Deserialize(ZPackage pkg)
    {
      Value = pkg.ReadInt();
      Label = pkg.ReadString();
      return this;
    }

    public int GetStableHashCode() => HashCode.Combine(Value, Label);
  }

  private sealed class TestConfigExplicitHash : ISerializableConfig<TestConfigExplicitHash, ITestController>
  {
    public int Value;
    public string Label = string.Empty;

    public void ApplyFrom(ITestController component)
    {
      Value = component.Value;
      Label = component.Label;
    }

    public void ApplyTo(ITestController component)
    {
      component.Value = Value;
      component.Label = Label;
    }

    public TestConfigExplicitHash Load(ZDO zdo, ITestController component, string[]? filterKeys = null) => this;
    public void Save(ZDO zdo, TestConfigExplicitHash config, string[]? filterKeys = null) { }

    public void Serialize(ZPackage pkg)
    {
      pkg.Write(Value);
      pkg.Write(Label);
    }

    public TestConfigExplicitHash Deserialize(ZPackage pkg)
    {
      Value = pkg.ReadInt();
      Label = pkg.ReadString();
      return this;
    }

    // Explicit implementation hides GetStableHashCode from typeof(T).GetMethod(...),
    // exercising ConfigSyncUtility.DefaultComparer's byte serialization fallback.
    int ISerializableConfig<TestConfigExplicitHash, ITestController>.GetStableHashCode() =>
      HashCode.Combine(Value, Label);
  }

  private sealed class TestObjectConfig : ISerializableConfig<TestObjectConfig, object>
  {
    public int Value;
    public string Name = string.Empty;
    public static bool ThrowOnDeserialize;

    public void ApplyFrom(object component) { }
    public void ApplyTo(object component) { }
    public TestObjectConfig Load(ZDO zdo, object component, string[]? filterKeys = null) => this;
    public void Save(ZDO zdo, TestObjectConfig config, string[]? filterKeys = null) { }

    public void Serialize(ZPackage pkg)
    {
      pkg.Write(Value);
      pkg.Write(Name);
    }

    public TestObjectConfig Deserialize(ZPackage pkg)
    {
      if (ThrowOnDeserialize) throw new InvalidOperationException("Deserialize boom");
      Value = pkg.ReadInt();
      Name = pkg.ReadString();
      return this;
    }

    public int GetStableHashCode() => HashCode.Combine(Value, Name);
  }

  private sealed class FakeConfigSync<TConfig> : IPrefabCustomConfigRPCSync<TConfig>
  {
    public TConfig Config { get; set; } = default!;
    public ZNetView? m_nview { get; set; }
    public ZDO? m_zdo { get; set; }
    public bool hasRegisteredRPCListeners { get; set; }
    public int CommitCalls;
    public TConfig? LastCommitted;

    public void RPC_Load(long sender, ZPackage pkg) { }
    public void CommitConfigChange(TConfig newConfig)
    {
      CommitCalls++;
      LastCommitted = newConfig;
    }
    public void Request_CommitConfigChange(TConfig newConfig) { }
    public void Request_Load() { }
    public void UnregisterRPCListeners() { }
    public void RegisterRPCListeners() { }
    public void SuppressConfigSync(Action action) => action();
    public void Load(ZDO zdo, string[]? filterKeys = null) { }
    public void Save(ZDO zdo, string[]? filterKeys = null) { }
  }

  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private Action<LogLevel, string>? _prevLogSink;
  private LogLevel _prevActiveLogLevel;

  private static bool _fakeNvValid;
  private static bool _fakeNvIsOwner;
  private static long _fakeZdoOwner;
  private static readonly List<(LogLevel Level, string Message)> Logs = new();
  private static readonly List<(long Target, string RpcName, object[] Args)> InvokedRpcs = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _prevActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.FallbackLogSink = (level, msg) => Logs.Add((level, msg));

    _fakeNvValid = true;
    _fakeNvIsOwner = true;
    _fakeZdoOwner = 12345L;
    TestObjectConfig.ThrowOnDeserialize = false;
    Logs.Clear();
    InvokedRpcs.Clear();

    _harmony = new Harmony($"com.valheimvehicles.tests.configsyncutility.{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      prefix: new HarmonyMethod(typeof(ConfigSyncUtilityTests), nameof(ZNetView_IsValid_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
      prefix: new HarmonyMethod(typeof(ConfigSyncUtilityTests), nameof(ZNetView_IsOwner_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(ConfigSyncUtilityTests), nameof(ZNetView_GetZDO_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(ConfigSyncUtilityTests), nameof(ZNetView_InvokeRPC_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetOwner)),
      prefix: new HarmonyMethod(typeof(ConfigSyncUtilityTests), nameof(ZDO_GetOwner_Prefix)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = _prevActiveLogLevel;
    LoggerProvider.FallbackLogSink = _prevLogSink;
    TestObjectConfig.ThrowOnDeserialize = false;
    Logs.Clear();
    InvokedRpcs.Clear();
    _unity.Dispose();
  }

  private static bool ZNetView_IsValid_Prefix(ref bool __result) { __result = _fakeNvValid; return false; }
  private static bool ZNetView_IsOwner_Prefix(ref bool __result) { __result = _fakeNvIsOwner; return false; }
  private static bool ZNetView_GetZDO_Prefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }
  private static bool ZNetView_InvokeRPC_Prefix(long __0, string __1, object[] __2)
  {
    InvokedRpcs.Add((__0, __1, __2));
    return false;
  }
  private static bool ZDO_GetOwner_Prefix(ref long __result) { __result = _fakeZdoOwner; return false; }

  private ZNetView CreateNetView(bool withZdo = true)
  {
    var go = new GameObject("ConfigSyncTestGo");
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = withZdo ? (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO)) : null;
    if (zdo != null)
    {
      zdo.m_uid = new ZDOID(7L, 1u);
    }
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(go, nv);
    return nv;
  }

  [Test]
  public void ZPackageUtil_Serialize_And_SerializeToBytes_RoundTripAndCatchExceptions()
  {
    var cfg = new TestConfigPublicHash { Value = 42, Label = "hull" };
    var pkg = ZPackageUtil.Serialize(cfg);
    pkg.SetPos(0);
    var roundTripped = new TestConfigPublicHash().Deserialize(pkg);
    Assert.That(roundTripped.Value, Is.EqualTo(42));
    Assert.That(roundTripped.Label, Is.EqualTo("hull"));

    var bytes = ZPackageUtil.SerializeToBytes(cfg);
    Assert.That(bytes.Length, Is.GreaterThan(0));
    var fromBytes = new TestConfigPublicHash().Deserialize(new ZPackage(bytes));
    Assert.That(fromBytes.Value, Is.EqualTo(42));
    Assert.That(fromBytes.Label, Is.EqualTo("hull"));

    var failing = new TestConfigPublicHash { ThrowOnSerialize = true };
    var emptyPkg = ZPackageUtil.Serialize(failing);
    var emptyBytes = ZPackageUtil.SerializeToBytes(failing);
    Assert.That(emptyPkg.Size(), Is.EqualTo(0));
    Assert.That(emptyBytes, Is.Empty);
    Assert.That(Logs.FindAll(l => l.Level == LogLevel.Error && l.Message.Contains("Failed to serialize")), Has.Count.EqualTo(2));
  }

  [Test]
  public void ZPackageUtil_Deserialize_HandlesValidObjectConfigThrowingAndMismatchedInterface()
  {
    var src = new TestObjectConfig { Value = 9, Name = "ok" };
    var pkg = new ZPackage();
    src.Serialize(pkg);
    pkg.SetPos(0);

    var result = ZPackageUtil.Deserialize<TestObjectConfig>(pkg);
    Assert.That(result.Value, Is.EqualTo(9));
    Assert.That(result.Name, Is.EqualTo("ok"));

    // Throwing Deserialize logs error and returns default instance
    TestObjectConfig.ThrowOnDeserialize = true;
    var failed = ZPackageUtil.Deserialize<TestObjectConfig>(new ZPackage());
    Assert.That(failed.Value, Is.EqualTo(0));
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Error && l.Message.Contains("Failed to deserialize")));

    // NOTE: Because ISerializableConfig<T, TComponent> is invariant in TComponent,
    // ZPackageUtil.Deserialize<T> fails for any non-object TComponent and logs an error.
    Logs.Clear();
    var nonObject = ZPackageUtil.Deserialize<TestConfigPublicHash>(new ZPackage());
    Assert.That(nonObject.Value, Is.EqualTo(0));
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Error && l.Message.Contains("does not implement ISerializableConfig")));
  }

  [Test]
  public void RequestValidatedMutation_GuardsInvalidNetView_AndSendsSerializedSnapshotToOwner()
  {
    var nv = CreateNetView();
    var sync = new FakeConfigSync<TestConfigPublicHash> { m_nview = nv };
    ITestController controller = new TestController { Value = 15, Label = "rudder" };

    _fakeNvValid = false;
    ConfigSyncUtility.RequestValidatedMutation(sync, controller, "RPC_Mutate");
    Assert.That(InvokedRpcs, Is.Empty);

    _fakeNvValid = true;
    _fakeZdoOwner = 888L;
    ConfigSyncUtility.RequestValidatedMutation(sync, controller, "RPC_Mutate");

    Assert.That(InvokedRpcs, Has.Count.EqualTo(1));
    Assert.That(InvokedRpcs[0].Target, Is.EqualTo(888L));
    Assert.That(InvokedRpcs[0].RpcName, Is.EqualTo("RPC_Mutate"));
    var sentPkg = (ZPackage)InvokedRpcs[0].Args[0];
    sentPkg.SetPos(0);
    var decoded = new TestConfigPublicHash().Deserialize(sentPkg);
    Assert.That(decoded.Value, Is.EqualTo(15));
    Assert.That(decoded.Label, Is.EqualTo("rudder"));
  }

  [Test]
  public void RequestValidatedMutationWithPayload_GuardsInvalidNetView_AndAppendsPayload()
  {
    var nv = CreateNetView();
    var sync = new FakeConfigSync<TestConfigPublicHash> { m_nview = nv };
    ITestController controller = new TestController { Value = 7, Label = "mast" };

    _fakeNvValid = false;
    ConfigSyncUtility.RequestValidatedMutationWithPayload(sync, controller, "RPC_MutatePayload", pkg => pkg.Write(999));
    Assert.That(InvokedRpcs, Is.Empty);

    _fakeNvValid = true;
    _fakeZdoOwner = 444L;
    ConfigSyncUtility.RequestValidatedMutationWithPayload(sync, controller, "RPC_MutatePayload", pkg => pkg.Write(999));

    Assert.That(InvokedRpcs, Has.Count.EqualTo(1));
    Assert.That(InvokedRpcs[0].Target, Is.EqualTo(444L));
    Assert.That(InvokedRpcs[0].RpcName, Is.EqualTo("RPC_MutatePayload"));
    var sentPkg = (ZPackage)InvokedRpcs[0].Args[0];
    sentPkg.SetPos(0);
    var decoded = new TestConfigPublicHash().Deserialize(sentPkg);
    Assert.That(decoded.Value, Is.EqualTo(7));
    Assert.That(decoded.Label, Is.EqualTo("mast"));
    Assert.That(sentPkg.ReadInt(), Is.EqualTo(999));
  }

  [Test]
  public void HandleValidatedMutation_EnforcesOwnerResyncsOnMismatchAndCommitsOnMatch()
  {
    var nv = CreateNetView();
    var current = new TestConfigPublicHash { Value = 10, Label = "keel" };
    var sync = new FakeConfigSync<TestConfigPublicHash> { m_nview = nv, Config = current };
    var pkg = new ZPackage();
    new TestConfigPublicHash { Value = 99, Label = "stale" }.Serialize(pkg);

    // Non-owner ignored
    _fakeNvIsOwner = false;
    var mutated = false;
    pkg.SetPos(0);
    ConfigSyncUtility.HandleValidatedMutation<TestConfigPublicHash, ITestController>(
      sync, nv, 77L, pkg, ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>, _ => mutated = true);
    Assert.That(mutated, Is.False);
    Assert.That(sync.CommitCalls, Is.EqualTo(0));
    Assert.That(InvokedRpcs, Is.Empty);

    // Mismatch re-syncs sender with RPC_Load
    _fakeNvIsOwner = true;
    pkg.SetPos(0);
    ConfigSyncUtility.HandleValidatedMutation<TestConfigPublicHash, ITestController>(
      sync, nv, 77L, pkg, ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>, _ => mutated = true);
    Assert.That(mutated, Is.False);
    Assert.That(sync.CommitCalls, Is.EqualTo(0));
    Assert.That(InvokedRpcs, Has.Count.EqualTo(1));
    Assert.That(InvokedRpcs[0].Target, Is.EqualTo(77L));
    Assert.That(InvokedRpcs[0].RpcName, Is.EqualTo(nameof(sync.RPC_Load)));
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Warning && l.Message.Contains("Mismatch in proposed config")));

    // Match runs mutation and commits
    var matchPkg = new ZPackage();
    new TestConfigPublicHash { Value = 10, Label = "keel" }.Serialize(matchPkg);
    matchPkg.SetPos(0);
    ConfigSyncUtility.HandleValidatedMutation<TestConfigPublicHash, ITestController>(
      sync, nv, 77L, matchPkg, ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>, c =>
      {
        c.Value = 25;
        mutated = true;
      });
    Assert.That(mutated, Is.True);
    Assert.That(current.Value, Is.EqualTo(25));
    Assert.That(sync.CommitCalls, Is.EqualTo(1));
    Assert.That(sync.LastCommitted, Is.SameAs(current));
  }

  [Test]
  public void HandleValidatedMutationWithPayload_EnforcesOwnerResyncsOnMismatchAndAppliesPayloadOnMatch()
  {
    var nv = CreateNetView();
    var current = new TestConfigPublicHash { Value = 5, Label = "sail" };
    var sync = new FakeConfigSync<TestConfigPublicHash> { m_nview = nv, Config = current };

    var stalePkg = new ZPackage();
    new TestConfigPublicHash { Value = 6, Label = "stale" }.Serialize(stalePkg);
    stalePkg.Write("extra");

    _fakeNvIsOwner = false;
    var payloadRead = string.Empty;
    stalePkg.SetPos(0);
    ConfigSyncUtility.HandleValidatedMutationWithPayload<TestConfigPublicHash, ITestController>(
      sync, nv, 55L, stalePkg, ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>, (_, p) => payloadRead = p.ReadString());
    Assert.That(payloadRead, Is.Empty);
    Assert.That(InvokedRpcs, Is.Empty);

    _fakeNvIsOwner = true;
    stalePkg.SetPos(0);
    ConfigSyncUtility.HandleValidatedMutationWithPayload<TestConfigPublicHash, ITestController>(
      sync, nv, 55L, stalePkg, ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>, (_, p) => payloadRead = p.ReadString());
    Assert.That(payloadRead, Is.Empty);
    Assert.That(sync.CommitCalls, Is.EqualTo(0));
    Assert.That(InvokedRpcs, Has.Count.EqualTo(1));
    Assert.That(InvokedRpcs[0].Target, Is.EqualTo(55L));
    Assert.That(InvokedRpcs[0].RpcName, Is.EqualTo(nameof(sync.RPC_Load)));
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Warning && l.Message.Contains("Payload mutation failed validation")));

    var validPkg = new ZPackage();
    new TestConfigPublicHash { Value = 5, Label = "sail" }.Serialize(validPkg);
    validPkg.Write("updated-sail");
    validPkg.SetPos(0);
    ConfigSyncUtility.HandleValidatedMutationWithPayload<TestConfigPublicHash, ITestController>(
      sync, nv, 55L, validPkg, ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>, (c, p) =>
      {
        payloadRead = p.ReadString();
        c.Label = payloadRead;
      });
    Assert.That(payloadRead, Is.EqualTo("updated-sail"));
    Assert.That(current.Label, Is.EqualTo("updated-sail"));
    Assert.That(sync.CommitCalls, Is.EqualTo(1));
    Assert.That(sync.LastCommitted, Is.SameAs(current));
  }

  [Test]
  public void DefaultComparer_HandlesNullsPublicHashAndSerializedByteFallback()
  {
    Assert.That(ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>(null!, null!), Is.True);
    Assert.That(ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>(new TestConfigPublicHash(), null!), Is.False);
    Assert.That(ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>(null!, new TestConfigPublicHash()), Is.False);

    var a = new TestConfigPublicHash { Value = 1, Label = "same" };
    var b = new TestConfigPublicHash { Value = 1, Label = "same" };
    var c = new TestConfigPublicHash { Value = 2, Label = "diff" };
    Assert.That(ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>(a, b), Is.True);
    Assert.That(ConfigSyncUtility.DefaultComparer<TestConfigPublicHash, ITestController>(a, c), Is.False);

    // Explicit interface implementation triggers byte-serialization fallback path.
    var ea = new TestConfigExplicitHash { Value = 3, Label = "bytes" };
    var eb = new TestConfigExplicitHash { Value = 3, Label = "bytes" };
    var ec = new TestConfigExplicitHash { Value = 4, Label = "other" };
    Assert.That(ConfigSyncUtility.DefaultComparer<TestConfigExplicitHash, ITestController>(ea, eb), Is.True);
    Assert.That(ConfigSyncUtility.DefaultComparer<TestConfigExplicitHash, ITestController>(ea, ec), Is.False);
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Info && l.Message.Contains("fallback byte serialization")));
  }
}
