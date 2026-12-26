using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Shared.Constants;
using ZdoWatcher;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Helpers;

[TestFixture]
[NonParallelizable]
public class PersistentIdHelperTests
{
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo GameInstanceField =
    typeof(Game).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(Game).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(Game).GetField("<instance>k__BackingField", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(Game).GetField("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private bool _prevForceDisableInit;
  private object? _prevZNetScene;
  private object? _prevGame;
  private ZdoWatchController? _prevZdoWatchInstance;
  private Action<LogLevel, string>? _prevLogSink;
  private LogLevel _prevActiveLogLevel;

  private static readonly Dictionary<ZDO, int> FakeParentIds = new();
  private static readonly Dictionary<ZDO, int> ZdoGetIntCalls = new();
  private static readonly List<(LogLevel Level, string Message)> Logs = new();
  private static int _fakeGeneratedPersistentId;
  private static int _getOrCreateCalls;
  private static ZDO? _lastRequestedZdo;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevGame = GameInstanceField.GetValue(null);
    _prevZdoWatchInstance = ZdoWatchController.Instance;
    _prevActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _prevLogSink = LoggerProvider.FallbackLogSink;

    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = LogLevel.All;
    LoggerProvider.FallbackLogSink = (level, msg) => Logs.Add((level, msg));
    PersistentIdHelper.ClearMBParentCache();

    FakeParentIds.Clear();
    ZdoGetIntCalls.Clear();
    Logs.Clear();
    _fakeGeneratedPersistentId = 0;
    _getOrCreateCalls = 0;
    _lastRequestedZdo = null;

    _harmony = new Harmony($"com.valheimvehicles.tests.persistentidhelper.{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }),
      prefix: new HarmonyMethod(typeof(PersistentIdHelperTests), nameof(ZDO_GetInt_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      prefix: new HarmonyMethod(typeof(PersistentIdHelperTests), nameof(ZNetView_GetZDO_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID), new[] { typeof(ZDO) }),
      prefix: new HarmonyMethod(typeof(PersistentIdHelperTests), nameof(ZdoWatch_GetOrCreatePersistentID_Prefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZdoWatchController), "Awake"),
      prefix: new HarmonyMethod(typeof(PersistentIdHelperTests), nameof(SkipPrefix)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(_harmony.Id);

    PersistentIdHelper.ClearMBParentCache();
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    GameInstanceField.SetValue(null, _prevGame);
    ZdoWatchController.Instance = _prevZdoWatchInstance;
    LoggerProvider.ResetForTesting();
    LoggerProvider.ActiveLogLevel = _prevActiveLogLevel;
    LoggerProvider.FallbackLogSink = _prevLogSink;

    FakeParentIds.Clear();
    ZdoGetIntCalls.Clear();
    Logs.Clear();
    _unity.Dispose();
  }

  private static bool SkipPrefix() => false;

  private static bool ZDO_GetInt_Prefix(ZDO __instance, int __0, int __1, ref int __result)
  {
    ZdoGetIntCalls[__instance] = ZdoGetIntCalls.TryGetValue(__instance, out var c) ? c + 1 : 1;
    if (__0 == VehicleZdoVars.MBParentId && FakeParentIds.TryGetValue(__instance, out var val))
    {
      __result = val;
      return false;
    }
    __result = __1;
    return false;
  }

  private static bool ZNetView_GetZDO_Prefix(ZNetView __instance, ref ZDO? __result)
  {
    __result = (ZDO?)ZNetViewZdoField.GetValue(__instance);
    return false;
  }

  private static bool ZdoWatch_GetOrCreatePersistentID_Prefix(ZDO? __0, ref int __result)
  {
    _getOrCreateCalls++;
    _lastRequestedZdo = __0;
    __result = _fakeGeneratedPersistentId;
    return false;
  }

  private static ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(123L, id);
    return zdo;
  }

  private ZNetView CreateNetView(ZDO? zdo)
  {
    var go = new GameObject("PersistentIdTestGo");
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    ZNetViewZdoField.SetValue(nv, zdo);
    _unity.Registry.RegisterComponent(go, nv);
    return nv;
  }

  private void SetHealthyGameSingletons(bool withController = true)
  {
    ZNetView.m_forceDisableInit = false;
    ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
    GameInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(Game)));
    if (withController)
    {
      var go = new GameObject("ZdoWatchController");
      ZdoWatchController.Instance = go.AddComponent<ZdoWatchController>();
    }
    else
    {
      ZdoWatchController.Instance = null;
    }
  }

  [Test]
  public void GetMBParentId_ReturnsZeroForNullZdo()
  {
    Assert.That(PersistentIdHelper.GetMBParentId(null), Is.EqualTo(0));
  }

  [Test]
  public void GetMBParentId_CachesNonZeroIdUntilCacheCleared()
  {
    var zdo = CreateZdo(1);
    FakeParentIds[zdo] = 77;

    Assert.That(PersistentIdHelper.GetMBParentId(zdo), Is.EqualTo(77));
    Assert.That(ZdoGetIntCalls[zdo], Is.EqualTo(1));

    // Mutating underlying ZDO must not bypass cache until cleared.
    FakeParentIds[zdo] = 88;
    Assert.That(PersistentIdHelper.GetMBParentId(zdo), Is.EqualTo(77));
    Assert.That(ZdoGetIntCalls[zdo], Is.EqualTo(1));

    PersistentIdHelper.ClearMBParentCache();
    Assert.That(PersistentIdHelper.GetMBParentId(zdo), Is.EqualTo(88));
    Assert.That(ZdoGetIntCalls[zdo], Is.EqualTo(2));
  }

  [Test]
  public void GetMBParentId_DoesNotCacheZeroParentId()
  {
    var zdo = CreateZdo(2);
    FakeParentIds[zdo] = 0;

    Assert.That(PersistentIdHelper.GetMBParentId(zdo), Is.EqualTo(0));
    Assert.That(ZdoGetIntCalls[zdo], Is.EqualTo(1));

    FakeParentIds[zdo] = 55;
    Assert.That(PersistentIdHelper.GetMBParentId(zdo), Is.EqualTo(55));
    Assert.That(ZdoGetIntCalls[zdo], Is.EqualTo(2));
  }

  [Test]
  public void GetPersistentIdFrom_ReturnsZeroWhenGameOrSceneUninitialized()
  {
    var zdo = CreateZdo(10);
    var nv = CreateNetView(zdo);
    int cache = 0;

    SetHealthyGameSingletons();
    ZNetView.m_forceDisableInit = true;
    Assert.That(PersistentIdHelper.GetPersistentIdFrom(nv, ref cache), Is.EqualTo(0));

    SetHealthyGameSingletons();
    ZNetSceneInstanceField.SetValue(null, null);
    Assert.That(PersistentIdHelper.GetPersistentIdFrom(nv, ref cache), Is.EqualTo(0));

    SetHealthyGameSingletons();
    GameInstanceField.SetValue(null, null);
    Assert.That(PersistentIdHelper.GetPersistentIdFrom(nv, ref cache), Is.EqualTo(0));

    Assert.That(cache, Is.EqualTo(0));
    Assert.That(_getOrCreateCalls, Is.EqualTo(0));
  }

  [Test]
  public void GetPersistentIdFrom_ReturnsExistingCachedIdWithoutQueryingController()
  {
    SetHealthyGameSingletons(withController: false);
    var nv = CreateNetView(null);
    int cache = 404;

    var result = PersistentIdHelper.GetPersistentIdFrom(nv, ref cache);

    Assert.That(result, Is.EqualTo(404));
    Assert.That(_getOrCreateCalls, Is.EqualTo(0));
    Assert.That(Logs, Is.Empty);
  }

  [Test]
  public void GetPersistentIdFrom_LogsWarningAndReturnsZeroWhenControllerMissing()
  {
    SetHealthyGameSingletons(withController: false);
    var nv = CreateNetView(CreateZdo(11));
    int cache = 0;

    var result = PersistentIdHelper.GetPersistentIdFrom(nv, ref cache);

    Assert.That(result, Is.EqualTo(0));
    Assert.That(cache, Is.EqualTo(0));
    Assert.That(Logs, Has.Some.Matches<(LogLevel Level, string Message)>(l =>
      l.Level == LogLevel.Warning && l.Message.Contains("ZdoWatchManager")));
  }

  [Test]
  public void GetPersistentIdFrom_ReturnsZeroWhenNetViewOrZdoIsNull()
  {
    SetHealthyGameSingletons();
    int cache = 0;

    Assert.That(PersistentIdHelper.GetPersistentIdFrom(null!, ref cache), Is.EqualTo(0));
    Assert.That(PersistentIdHelper.GetPersistentIdFrom(CreateNetView(null), ref cache), Is.EqualTo(0));
    Assert.That(cache, Is.EqualTo(0));
    Assert.That(_getOrCreateCalls, Is.EqualTo(0));
  }

  [Test]
  public void GetPersistentIdFrom_QueriesControllerCachesResultAndReusesOnNextCall()
  {
    SetHealthyGameSingletons();
    var zdo = CreateZdo(12);
    var nv = CreateNetView(zdo);
    _fakeGeneratedPersistentId = 9001;
    int cache = 0;

    var first = PersistentIdHelper.GetPersistentIdFrom(nv, ref cache);
    var second = PersistentIdHelper.GetPersistentIdFrom(nv, ref cache);

    Assert.That(first, Is.EqualTo(9001));
    Assert.That(second, Is.EqualTo(9001));
    Assert.That(cache, Is.EqualTo(9001));
    Assert.That(_getOrCreateCalls, Is.EqualTo(1));
    Assert.That(_lastRequestedZdo, Is.SameAs(zdo));
  }
}
