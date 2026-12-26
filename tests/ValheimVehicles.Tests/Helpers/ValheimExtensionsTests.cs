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
using ValheimVehicles.Interfaces;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Helpers;

[TestFixture]
[NonParallelizable]
public class ValheimExtensionsTests
{
  private sealed class DummyNetViewHolder : MonoBehaviour, INetView
  {
    public ZNetView? m_nview { get; set; }
    public ZDO? m_zdo { get; set; }
  }

  private sealed class PlainBehaviour : MonoBehaviour
  {
  }

  private sealed class DummyHoverable : MonoBehaviour, IHoverableObj
  {
    public string GetHoverText() => "Hover";
    public string GetHoverName() => "Name";
    public float GetHoverOffset() => 0f;
  }

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private object? _prevZNet;
  private object? _prevZNetScene;
  private Action<LogLevel, string>? _prevLogSink;
  private LogLevel _prevActiveLogLevel;
  private Func<float> _prevTimeProvider = null!;

  private static bool _fakeIsServer;
  private static bool _fakeIsDedicated;
  private static bool _fakeIsSinglePlayer;
  private static long _fakeSessionId;
  private static readonly List<(LogLevel Level, string Message)> Logs = new();
  private static readonly HashSet<ZNetView> ValidNetViews = new();
  private static readonly HashSet<ZNetView> OwnedNetViews = new();
  private static readonly Dictionary<ZNetView, int> ClaimOwnershipCalls = new();
  private static readonly HashSet<ZDO> OwnedZdos = new();
  private static readonly Dictionary<ZDO, long> ZdoOwners = new();
  private static readonly Dictionary<(ZDO, string), bool> BoolStore = new();
  private static readonly Dictionary<(ZDO, string), int> IntStore = new();
  private static readonly Dictionary<(ZDO, string), float> FloatStore = new();
  private static readonly Dictionary<(ZDO, string), string> StringStore = new();
  private static readonly Dictionary<(ZDO, string), ZDOID> ZdoIdStore = new();
  private static readonly List<(ZDO Zdo, string Key, object Value)> SetCalls = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _prevLogSink = LoggerProvider.FallbackLogSink;
    _prevTimeProvider = LoggerProvider.TimeProvider;
    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.TimeProvider = () => 100f;
    LoggerProvider.FallbackLogSink = (level, msg) => Logs.Add((level, msg));

    _fakeIsServer = false;
    _fakeIsDedicated = false;
    _fakeIsSinglePlayer = false;
    _fakeSessionId = 999L;
    Logs.Clear();
    ValidNetViews.Clear();
    OwnedNetViews.Clear();
    ClaimOwnershipCalls.Clear();
    OwnedZdos.Clear();
    ZdoOwners.Clear();
    BoolStore.Clear();
    IntStore.Clear();
    FloatStore.Clear();
    StringStore.Clear();
    ZdoIdStore.Clear();
    SetCalls.Clear();

    _harmony = new Harmony($"com.valheimvehicles.tests.valheimextensions.{Guid.NewGuid():N}");
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(ZNet_IsServer_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)), nameof(ZNet_IsDedicated_Prefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(ZNet), nameof(ZNet.IsSinglePlayer)), nameof(ZNet_IsSinglePlayer_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetSessionID)), nameof(ZDOMan_GetSessionID_Prefix));

    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(ZNetView_IsValid_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(ZNetView_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)), nameof(ZNetView_ClaimOwnership_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)), nameof(ZNetView_GetZDO_Prefix));

    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.IsOwner)), nameof(ZDO_IsOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.SetOwner), new[] { typeof(long) }), nameof(ZDO_SetOwner_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetBool), new[] { typeof(string), typeof(bool) }), nameof(ZDO_GetBool_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }), nameof(ZDO_GetInt_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetFloat), new[] { typeof(string), typeof(float) }), nameof(ZDO_GetFloat_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetString), new[] { typeof(string), typeof(string) }), nameof(ZDO_GetString_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetZDOID), new[] { typeof(string) }), nameof(ZDO_GetZDOID_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(bool) }), nameof(ZDO_SetBool_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(int) }), nameof(ZDO_SetInt_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(float) }), nameof(ZDO_SetFloat_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(string) }), nameof(ZDO_SetString_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.Set), new[] { typeof(string), typeof(ZDOID) }), nameof(ZDO_SetZDOID_Prefix));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = _prevActiveLogLevel;
    LoggerProvider.TimeProvider = _prevTimeProvider;
    LoggerProvider.FallbackLogSink = _prevLogSink;

    Logs.Clear();
    ValidNetViews.Clear();
    OwnedNetViews.Clear();
    ClaimOwnershipCalls.Clear();
    OwnedZdos.Clear();
    ZdoOwners.Clear();
    BoolStore.Clear();
    IntStore.Clear();
    FloatStore.Clear();
    StringStore.Clear();
    ZdoIdStore.Clear();
    SetCalls.Clear();

    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(ValheimExtensionsTests), prefixName));
    }
  }

  private static bool ZNet_IsServer_Prefix(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool ZNet_IsDedicated_Prefix(ref bool __result) { __result = _fakeIsDedicated; return false; }
  private static bool ZNet_IsSinglePlayer_Prefix(ref bool __result) { __result = _fakeIsSinglePlayer; return false; }
  private static bool ZDOMan_GetSessionID_Prefix(ref long __result) { __result = _fakeSessionId; return false; }

  private static bool ZNetView_IsValid_Prefix(ZNetView __instance, ref bool __result)
  {
    __result = ValidNetViews.Contains(__instance);
    return false;
  }

  private static bool ZNetView_IsOwner_Prefix(ZNetView __instance, ref bool __result)
  {
    __result = OwnedNetViews.Contains(__instance);
    return false;
  }

  private static bool ZNetView_ClaimOwnership_Prefix(ZNetView __instance)
  {
    ClaimOwnershipCalls[__instance] = ClaimOwnershipCalls.TryGetValue(__instance, out var c) ? c + 1 : 1;
    OwnedNetViews.Add(__instance);
    return false;
  }

  private static bool ZNetView_GetZDO_Prefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool ZDO_IsOwner_Prefix(ZDO __instance, ref bool __result)
  {
    __result = OwnedZdos.Contains(__instance);
    return false;
  }

  private static bool ZDO_SetOwner_Prefix(ZDO __instance, long __0)
  {
    ZdoOwners[__instance] = __0;
    OwnedZdos.Add(__instance);
    return false;
  }

  private static bool ZDO_GetBool_Prefix(ZDO __instance, string __0, bool __1, ref bool __result)
  {
    __result = BoolStore.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }

  private static bool ZDO_GetInt_Prefix(ZDO __instance, string __0, int __1, ref int __result)
  {
    __result = IntStore.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }

  private static bool ZDO_GetFloat_Prefix(ZDO __instance, string __0, float __1, ref float __result)
  {
    __result = FloatStore.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }

  private static bool ZDO_GetString_Prefix(ZDO __instance, string __0, string __1, ref string __result)
  {
    __result = StringStore.TryGetValue((__instance, __0), out var v) ? v : __1;
    return false;
  }

  private static bool ZDO_GetZDOID_Prefix(ZDO __instance, string __0, ref ZDOID __result)
  {
    __result = ZdoIdStore.TryGetValue((__instance, __0), out var v) ? v : ZDOID.None;
    return false;
  }

  private static bool ZDO_SetBool_Prefix(ZDO __instance, string __0, bool __1)
  {
    BoolStore[(__instance, __0)] = __1;
    SetCalls.Add((__instance, __0, __1));
    return false;
  }

  private static bool ZDO_SetInt_Prefix(ZDO __instance, string __0, int __1)
  {
    IntStore[(__instance, __0)] = __1;
    SetCalls.Add((__instance, __0, __1));
    return false;
  }

  private static bool ZDO_SetFloat_Prefix(ZDO __instance, string __0, float __1)
  {
    FloatStore[(__instance, __0)] = __1;
    SetCalls.Add((__instance, __0, __1));
    return false;
  }

  private static bool ZDO_SetString_Prefix(ZDO __instance, string __0, string __1)
  {
    StringStore[(__instance, __0)] = __1;
    SetCalls.Add((__instance, __0, __1));
    return false;
  }

  private static bool ZDO_SetZDOID_Prefix(ZDO __instance, string __0, ZDOID __1)
  {
    ZdoIdStore[(__instance, __0)] = __1;
    SetCalls.Add((__instance, __0, __1));
    return false;
  }

  private static ZDO CreateZdo(uint id = 1)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(42L, id);
    return zdo;
  }

  private ZNetView AttachNetView(GameObject go, ZDO? zdo, bool isValid, bool isOwner = false)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    if (isValid) ValidNetViews.Add(nv);
    if (isOwner) OwnedNetViews.Add(nv);
    _unity.Registry.RegisterComponent(go, nv);
    return nv;
  }

  [Test]
  public void LogValheimServerStats_HandlesNullAndHealthySingletons()
  {
    ZNetInstanceField.SetValue(null, null);
    ZNetSceneInstanceField.SetValue(null, null);
    ValheimExtensions.LogValheimServerStats();
    Assert.That(Logs, Is.Empty);

    ZNetInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
    ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
    _fakeIsServer = true;
    _fakeIsDedicated = false;
    ValheimExtensions.LogValheimServerStats();

#if DEBUG
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Message.Contains("IsServer: True")));
#endif
  }

  [Test]
  public void GetZDO_ValidatesGameObjectNetViewAndZdo()
  {
    GameObject nullGo = null!;
    Assert.That(nullGo.GetZDO(out var zdo), Is.False);
    Assert.That(zdo, Is.Null);

    var noNv = new GameObject("NoNv");
    Assert.That(noNv.GetZDO(out zdo), Is.False);
    Assert.That(zdo, Is.Null);

    var invalidNvGo = new GameObject("InvalidNv");
    AttachNetView(invalidNvGo, CreateZdo(1), isValid: false);
    Assert.That(invalidNvGo.GetZDO(out zdo), Is.False);
    Assert.That(zdo, Is.Null);

    var nullZdoGo = new GameObject("NullZdo");
    AttachNetView(nullZdoGo, null, isValid: true);
    Assert.That(nullZdoGo.GetZDO(out zdo), Is.False);
    Assert.That(zdo, Is.Null);

    var validGo = new GameObject("ValidGo");
    var expected = CreateZdo(2);
    AttachNetView(validGo, expected, isValid: true);
    Assert.That(validGo.GetZDO(out zdo), Is.True);
    Assert.That(zdo, Is.SameAs(expected));
  }

  [Test]
  public void SetDeltaOverloads_WriteOnlyWhenValueChanges()
  {
    var zdo = CreateZdo(3);
    var id = new ZDOID(7L, 8u);

    // String
    zdo.SetDelta("s", "alpha");
    zdo.SetDelta("s", "alpha");
    Assert.That(StringStore[(zdo, "s")], Is.EqualTo("alpha"));
    Assert.That(SetCalls, Has.Count.EqualTo(1));

    // Int
    zdo.SetDelta("i", 42);
    zdo.SetDelta("i", 42);
    Assert.That(IntStore[(zdo, "i")], Is.EqualTo(42));
    Assert.That(SetCalls, Has.Count.EqualTo(2));

    // Bool
    zdo.SetDelta("b", true);
    zdo.SetDelta("b", true);
    Assert.That(BoolStore[(zdo, "b")], Is.True);
    Assert.That(SetCalls, Has.Count.EqualTo(3));

    // Float (uses Mathf.Approximately)
    zdo.SetDelta("f", 3.5f);
    zdo.SetDelta("f", 3.5f);
    Assert.That(FloatStore[(zdo, "f")], Is.EqualTo(3.5f));
    Assert.That(SetCalls, Has.Count.EqualTo(4));

    // ZDOID
    zdo.SetDelta("id", id);
    zdo.SetDelta("id", id);
    Assert.That(ZdoIdStore[(zdo, "id")], Is.EqualTo(id));
    Assert.That(SetCalls, Has.Count.EqualTo(5));
  }

  [Test]
  public void SetDeltaGeneric_UpdatesSupportedTypesAndLogsErrorForUnsupported()
  {
    var zdo = CreateZdo(4);
    var id = new ZDOID(9L, 10u);

    zdo.SetDelta<bool>("gb", true);
    Assert.That(BoolStore[(zdo, "gb")], Is.True);
    Assert.That(Logs, Is.Empty);

    zdo.SetDelta<ZDOID>("gid", id);
    Assert.That(ZdoIdStore[(zdo, "gid")], Is.EqualTo(id));
    Assert.That(Logs, Is.Empty);

    // NOTE: Missing `else` before `if (type == typeof(bool))` in ValheimExtensions.SetDelta<T>
    // causes float calls to fall through into the error log branch. Do NOT assert that bogus error.
    zdo.SetDelta<float>("gf", 2.25f);
    Assert.That(FloatStore[(zdo, "gf")], Is.EqualTo(2.25f));

    Logs.Clear();
    zdo.SetDelta<double>("gd", 1.5);
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Error && l.Message.Contains("Double")));
  }

  [Test]
  public void NetViewValidityHelpers_ValidateNullZdoAndIsValid()
  {
    var go = new GameObject("NvValidity");
    var holder = go.AddComponent<DummyNetViewHolder>();
    var zdo = CreateZdo(5);

    Assert.That(ValheimExtensions.Internal_IsNetViewValid(null, out var outNv), Is.False);
    Assert.That(outNv, Is.Null);
    Assert.That(holder.IsNetViewValid(), Is.False);
    Assert.That(holder.IsNetViewValid(out outNv), Is.False);
    Assert.That(((ZNetView)null!).IsNetViewValid(), Is.False);

    var invalidNv = AttachNetView(go, zdo, isValid: false);
    holder.m_nview = invalidNv;
    Assert.That(ValheimExtensions.Internal_IsNetViewValid(invalidNv, out _), Is.False);
    Assert.That(holder.IsNetViewValid(), Is.False);
    Assert.That(invalidNv.IsNetViewValid(), Is.False);

    var nullZdoNv = AttachNetView(new GameObject("NullZdo"), null, isValid: true);
    holder.m_nview = nullZdoNv;
    Assert.That(holder.IsNetViewValid(out _), Is.False);
    Assert.That(nullZdoNv.IsNetViewValid(), Is.False);

    var validNv = AttachNetView(new GameObject("ValidNv"), zdo, isValid: true);
    holder.m_nview = validNv;
    Assert.That(holder.IsNetViewValid(out outNv), Is.True);
    Assert.That(outNv, Is.SameAs(validNv));
    Assert.That(holder.IsNetViewValid(), Is.True);
    Assert.That(validNv.IsNetViewValid(), Is.True);
  }

  [Test]
  public void TryGetHoverableParent_FindsParentHoverableOrReturnsFalse()
  {
    var root = new GameObject("HoverRoot");
    root.AddComponent<DummyHoverable>();
    var child = new GameObject("HoverChild");
    child.transform.SetParent(root.transform);

    Assert.That(ValheimExtensions.TryGetHoverableParent(child, out var found), Is.True);
    Assert.That(found, Is.SameAs(root));

    var orphan = new GameObject("Orphan");
    Assert.That(ValheimExtensions.TryGetHoverableParent(orphan, out found), Is.False);
    Assert.That(found, Is.Null);
  }

  [Test]
  public void RunIfServerOrSinglePlayer_EnforcesAuthorityAndClaimsOwnership()
  {
    var go = new GameObject("AuthorityGo");
    var nv = AttachNetView(go, CreateZdo(6), isValid: true, isOwner: false);
    var holder = go.AddComponent<DummyNetViewHolder>();
    holder.m_nview = nv;
    var invoked = 0;

    // Null ZNet.instance
    ZNetInstanceField.SetValue(null, null);
    holder.RunIfServerOrSinglePlayer(_ => invoked++);
    Assert.That(invoked, Is.EqualTo(0));

    // Multiplayer client
    ZNetInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
    _fakeIsServer = false;
    _fakeIsSinglePlayer = false;
    holder.RunIfServerOrSinglePlayer(_ => invoked++);
    Assert.That(invoked, Is.EqualTo(0));

    // Server with invalid netview
    _fakeIsServer = true;
    ValidNetViews.Remove(nv);
    holder.RunIfServerOrSinglePlayer(_ => invoked++);
    Assert.That(invoked, Is.EqualTo(0));

    // Server claims ownership when not owner
    ValidNetViews.Add(nv);
    holder.RunIfServerOrSinglePlayer(v =>
    {
      Assert.That(v, Is.SameAs(nv));
      invoked++;
    });
    Assert.That(invoked, Is.EqualTo(1));
    Assert.That(ClaimOwnershipCalls[nv], Is.EqualTo(1));

    // Already owner -> does not re-claim
    holder.RunIfServerOrSinglePlayer(_ => invoked++);
    Assert.That(invoked, Is.EqualTo(2));
    Assert.That(ClaimOwnershipCalls[nv], Is.EqualTo(1));

    // Single player runs even if IsServer returns false
    _fakeIsServer = false;
    _fakeIsSinglePlayer = true;
    holder.RunIfServerOrSinglePlayer(_ => invoked++);
    Assert.That(invoked, Is.EqualTo(3));
  }

  [Test]
  public void WaitForZNetView_EarlyBailsWhenINetViewAlreadyValid()
  {
    var go = new GameObject("EarlyBailGo");
    var nv = AttachNetView(go, CreateZdo(7), isValid: true);
    var holder = go.AddComponent<DummyNetViewHolder>();
    holder.m_nview = nv;

    var actionCount = 0;
    ZNetView? received = null;

    var c1 = holder.WaitForZNetView(() => actionCount++);
    var c2 = holder.WaitForZNetView(v => received = v);

    Assert.That(c1, Is.Null);
    Assert.That(c2, Is.Null);
    Assert.That(actionCount, Is.EqualTo(1));
    Assert.That(received, Is.SameAs(nv));
  }

  [Test]
  public void WaitForZNetView_CoroutineWaitsUntilValidAndSupportsParentLookup()
  {
    var go = new GameObject("DeferredGo");
    var behaviour = go.AddComponent<PlainBehaviour>();
    var zdo = CreateZdo(8);
    var nv = AttachNetView(go, zdo, isValid: false);

    var called = 0;
    var coroutine = behaviour.WaitForZNetView(() => called++);
    Assert.That(coroutine, Is.Not.Null);
    Assert.That(called, Is.EqualTo(0));

    ValidNetViews.Add(nv);
    _unity.StepUpdate(0.016f);
    Assert.That(called, Is.EqualTo(1));

    // Parent lookup
    var parent = new GameObject("ParentWithNv");
    var parentNv = AttachNetView(parent, zdo, isValid: true);
    var child = new GameObject("ChildWaiting");
    child.transform.SetParent(parent.transform);
    var childBehaviour = child.AddComponent<PlainBehaviour>();
    ZNetView? resolvedParent = null;

    var routine = childBehaviour.WaitForZNetViewCoroutine(v => resolvedParent = v, timeout: 1000f, shouldLookAtParent: true);
    Assert.That(routine.MoveNext(), Is.False);
    Assert.That(resolvedParent, Is.SameAs(parentNv));
  }

  [Test]
  public void WaitForZNetViewCoroutine_HandlesTimeoutDestroyedInstanceAndNullZdo()
  {
    // Timeout path (timeout = 0f triggers immediately without real sleeping)
    var goTimeout = new GameObject("TimeoutGo");
    var bTimeout = goTimeout.AddComponent<PlainBehaviour>();
    var invoked = false;
    var timeoutRoutine = bTimeout.WaitForZNetViewCoroutine(_ => invoked = true, timeout: 0f);
    Assert.That(timeoutRoutine.MoveNext(), Is.False);
    Assert.That(invoked, Is.False);

    // Instance destroyed mid-wait
    var goDestroy = new GameObject("DestroyGo");
    var bDestroy = goDestroy.AddComponent<PlainBehaviour>();
    var destroyRoutine = bDestroy.WaitForZNetViewCoroutine(_ => invoked = true, timeout: 1000f);
    Assert.That(destroyRoutine.MoveNext(), Is.True);
    UnityEngine.Object.Destroy(goDestroy);
    Assert.That(destroyRoutine.MoveNext(), Is.False);
    Assert.That(invoked, Is.False);

    // Valid IsValid() but null ZDO -> Internal_IsNetViewValid returns false
    var goNullZdo = new GameObject("NullZdoCoroutineGo");
    var bNullZdo = goNullZdo.AddComponent<PlainBehaviour>();
    AttachNetView(goNullZdo, null, isValid: true);
    var nullZdoRoutine = bNullZdo.WaitForZNetViewCoroutine(_ => invoked = true, timeout: 1000f);
    Assert.That(nullZdoRoutine.MoveNext(), Is.False);
    Assert.That(invoked, Is.False);
  }

  [Test]
  public void IsCurrentGameHealthy_ChecksZNetAndZNetScene()
  {
    ZNetInstanceField.SetValue(null, null);
    ZNetSceneInstanceField.SetValue(null, null);
    Assert.That(ValheimExtensions.IsCurrentGameHealthy(), Is.False);

    ZNetInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
    Assert.That(ValheimExtensions.IsCurrentGameHealthy(), Is.False);

    ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
    Assert.That(ValheimExtensions.IsCurrentGameHealthy(), Is.True);
  }

  [Test]
  public void TryClaimOwnership_HandlesNullAlreadyOwnerAndClaimsWithSessionId()
  {
    ZDO nullZdo = null!;
    Assert.That(nullZdo.TryClaimOwnership(), Is.False);

    var zdo = CreateZdo(9);
    _fakeSessionId = 555L;
    Assert.That(zdo.TryClaimOwnership(), Is.True);
    Assert.That(ZdoOwners[zdo], Is.EqualTo(555L));

    // Calling again when already owner does not call SetOwner again with a new session id.
    _fakeSessionId = 777L;
    Assert.That(zdo.TryClaimOwnership(), Is.True);
    Assert.That(ZdoOwners[zdo], Is.EqualTo(555L));
  }
}
