using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.ModSupport;
using ValheimVehicles.Providers;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Providers;

[TestFixture]
[NonParallelizable]
public class ProvidersAndModSupportTests
{
  private sealed class FakeMovementProvider : IVehicleMovementProvider
  {
    public string MovementModeId { get; }
    public bool CanMoveResult { get; set; } = true;
    public int OnVariantChangedCalls { get; private set; }
    public int FixedUpdateCalls { get; private set; }
    public int UpdateControlsCalls { get; private set; }
    public int UpdateHudCalls { get; private set; }

    public FakeMovementProvider(string movementModeId, bool canMoveResult = true)
    {
      MovementModeId = movementModeId;
      CanMoveResult = canMoveResult;
    }

    public bool CanMove(in VehicleMovementContext ctx) => CanMoveResult;
    public void FixedUpdatePhysics(in VehicleMovementContext ctx) => FixedUpdateCalls++;
    public void UpdateControls(in VehicleMovementContext ctx) => UpdateControlsCalls++;
    public void UpdateHud(in VehicleMovementContext ctx) => UpdateHudCalls++;
    public void OnVariantChanged(in VehicleMovementContext ctx) => OnVariantChangedCalls++;
  }

  private sealed class ZdoStubData
  {
    public bool IsValid = true;
    public Dictionary<int, int> Ints = new();
  }

  private static readonly FieldInfo ZdoUidField =
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly Dictionary<ZDO, ZdoStubData> ZdoStubs = new();

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private Func<GameObject?, IWearNTearStub?>? _prevWearNTearResolver;
  private Action<ZDO>? _prevOnDeserialize;
  private Action<ZDO>? _prevOnLoad;
  private Action<ZDO>? _prevOnReset;
  private readonly List<string> _registeredModeIds = new();
  private readonly List<int> _touchedVehicleIds = new();
  private readonly List<int> _touchedSwivelIds = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"com.valheimvehicles.tests.providers.{Guid.NewGuid():N}");

    _prevWearNTearResolver = WearNTearProviderBase.GetWearNTearComponent;
    _prevOnDeserialize = ZdoWatchController.OnDeserialize;
    _prevOnLoad = ZdoWatchController.OnLoad;
    _prevOnReset = ZdoWatchController.OnReset;
    ZdoWatchController.OnDeserialize = null;
    ZdoWatchController.OnLoad = null;
    ZdoWatchController.OnReset = null;

    ZdoStubs.Clear();
    _registeredModeIds.Clear();
    _touchedVehicleIds.Clear();
    _touchedSwivelIds.Clear();

    _harmony.Patch(
      AccessTools.Method(typeof(WearNTear), "Awake"),
      prefix: new HarmonyMethod(typeof(ProvidersAndModSupportTests), nameof(SkipPrefix)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
      prefix: new HarmonyMethod(typeof(ProvidersAndModSupportTests), nameof(Zdo_IsValid)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(int), typeof(int) }),
      prefix: new HarmonyMethod(typeof(ProvidersAndModSupportTests), nameof(Zdo_GetIntHash)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.GetInt), new[] { typeof(string), typeof(int) }),
      prefix: new HarmonyMethod(typeof(ProvidersAndModSupportTests), nameof(Zdo_GetIntString)));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    WearNTearProviderBase.GetWearNTearComponent = _prevWearNTearResolver;
    LoggerProvider.ResetForTesting();

    ZdoWatchController.OnDeserialize = _prevOnDeserialize;
    ZdoWatchController.OnLoad = _prevOnLoad;
    ZdoWatchController.OnReset = _prevOnReset;

    foreach (var modeId in _registeredModeIds)
      VehicleMovementRegistry.Unregister(modeId);

    foreach (var vehicleId in _touchedVehicleIds)
      VehiclePiecesController.m_allPieces.Remove(vehicleId);

    foreach (var swivelId in _touchedSwivelIds)
      SwivelComponentBridge.AllSwivelPieces.Remove(swivelId);

    ZdoStubs.Clear();
    _unity.Dispose();
  }

  private static bool SkipPrefix() => false;

  private static bool Zdo_IsValid(ZDO __instance, ref bool __result)
  {
    if (ZdoStubs.TryGetValue(__instance, out var data))
    {
      __result = data.IsValid;
      return false;
    }
    return true;
  }

  private static bool Zdo_GetIntHash(ZDO __instance, int hash, int defaultValue, ref int __result)
  {
    if (ZdoStubs.TryGetValue(__instance, out var data))
    {
      __result = data.Ints.TryGetValue(hash, out var value) ? value : defaultValue;
      return false;
    }
    return true;
  }

  private static bool Zdo_GetIntString(ZDO __instance, string name, int defaultValue, ref int __result)
  {
    if (ZdoStubs.TryGetValue(__instance, out var data))
    {
      var hash = PowerPrefabNames.GetStableHashCode(name);
      __result = data.Ints.TryGetValue(hash, out var value) ? value : defaultValue;
      return false;
    }
    return true;
  }

  private ZDO CreateStubZdo(ZDOID uid, int prefabHash, int vehicleParentId, int swivelParentId)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    ZdoUidField.SetValue(zdo, uid);
    ZdoPrefabField.SetValue(zdo, prefabHash);
    var data = new ZdoStubData { IsValid = true };
    if (vehicleParentId != 0)
    {
      data.Ints[VehicleZdoVars.MBParentId] = vehicleParentId;
      _touchedVehicleIds.Add(vehicleParentId);
    }
    if (swivelParentId != 0)
    {
      data.Ints[PowerPrefabNames.GetStableHashCode(VehicleZdoVars.SwivelParentId)] = swivelParentId;
      _touchedSwivelIds.Add(swivelParentId);
    }
    ZdoStubs[zdo] = data;
    return zdo;
  }

  private string RegisterTempMode(string suffix, Func<IVehicleMovementProvider> factory)
  {
    var modeId = $"test_{suffix}_{Guid.NewGuid():N}";
    VehicleMovementRegistry.Register(modeId, factory);
    _registeredModeIds.Add(modeId);
    return modeId;
  }

  // -------------------- ProviderInitializers --------------------

  [Test]
  public void ProviderInitializers_InitProviders_SetsWearNTearResolverAndLogger()
  {
    WearNTearProviderBase.GetWearNTearComponent = null;
    var logger = new ManualLogSource("TestVVProviders");
    var hostGo = new GameObject("ProviderHost");

    ProviderInitializers.InitProviders(logger, hostGo);

    Assert.That(WearNTearProviderBase.GetWearNTearComponent, Is.Not.Null);
    Assert.That(WearNTearProviderBase.GetWearNTearComponent!(null), Is.Null);
    Assert.That(WearNTearProviderBase.GetWearNTearComponent!(hostGo), Is.Null);

    var wntGo = new GameObject("WearNTearHost");
    wntGo.AddComponent<WearNTear>();
    var stub = WearNTearProviderBase.GetWearNTearComponent!(wntGo);
    Assert.That(stub, Is.Not.Null);
  }

  // -------------------- VehicleMovementDispatcher --------------------

  [Test]
  public void VehicleMovementDispatcher_UnregisteredOrEmptyMode_ClearsAndAllowsMove()
  {
    var dispatcher = new VehicleMovementDispatcher();
    var ctx = new VehicleMovementContext(null, null, "", 0.02f, true);

    Assert.That(dispatcher.ActiveProvider, Is.Null);
    Assert.That(dispatcher.ActiveModeId, Is.Empty);

    Assert.That(dispatcher.EnsureProvider(null!, in ctx), Is.Null);
    Assert.That(dispatcher.EnsureProvider("unknown_mode_xyz", in ctx), Is.Null);
    Assert.That(dispatcher.CanMove("unknown_mode_xyz", in ctx), Is.True);

    Assert.DoesNotThrow(() =>
    {
      dispatcher.FixedUpdatePhysics("unknown_mode_xyz", in ctx);
      dispatcher.UpdateControls("unknown_mode_xyz", in ctx);
      dispatcher.UpdateHud("unknown_mode_xyz", in ctx);
    });
  }

  [Test]
  public void VehicleMovementDispatcher_CachesCaseInsensitivelySwitchesAndClears()
  {
    var factoryCallsA = 0;
    FakeMovementProvider providerA = null!;
    var modeA = RegisterTempMode("modeA", () =>
    {
      factoryCallsA++;
      return providerA;
    });
    providerA = new FakeMovementProvider(modeA, canMoveResult: false);

    FakeMovementProvider providerB = null!;
    var modeB = RegisterTempMode("modeB", () => providerB);
    providerB = new FakeMovementProvider(modeB, canMoveResult: true);

    var dispatcher = new VehicleMovementDispatcher();
    var ctx = new VehicleMovementContext(null, null, modeA, 0.02f, true);

    var first = dispatcher.EnsureProvider(modeA, in ctx);
    Assert.That(first, Is.SameAs(providerA));
    Assert.That(dispatcher.ActiveProvider, Is.SameAs(providerA));
    Assert.That(dispatcher.ActiveModeId, Is.EqualTo(modeA));
    Assert.That(factoryCallsA, Is.EqualTo(1));
    Assert.That(providerA.OnVariantChangedCalls, Is.EqualTo(1));

    // Case-insensitive cache hit must not recreate provider or re-fire OnVariantChanged
    var cached = dispatcher.EnsureProvider(modeA.ToUpperInvariant(), in ctx);
    Assert.That(cached, Is.SameAs(providerA));
    Assert.That(factoryCallsA, Is.EqualTo(1));
    Assert.That(providerA.OnVariantChangedCalls, Is.EqualTo(1));

    // Delegates lifecycle methods to active provider
    Assert.That(dispatcher.CanMove(modeA, in ctx), Is.False);
    dispatcher.FixedUpdatePhysics(modeA, in ctx);
    dispatcher.UpdateControls(modeA, in ctx);
    dispatcher.UpdateHud(modeA, in ctx);
    Assert.That(providerA.FixedUpdateCalls, Is.EqualTo(1));
    Assert.That(providerA.UpdateControlsCalls, Is.EqualTo(1));
    Assert.That(providerA.UpdateHudCalls, Is.EqualTo(1));

    // Switching mode creates new provider and triggers OnVariantChanged
    var switched = dispatcher.EnsureProvider(modeB, in ctx);
    Assert.That(switched, Is.SameAs(providerB));
    Assert.That(dispatcher.ActiveModeId, Is.EqualTo(modeB));
    Assert.That(dispatcher.CanMove(modeB, in ctx), Is.True);
    Assert.That(providerB.OnVariantChangedCalls, Is.EqualTo(1));

    // Switching to unknown mode clears cached provider
    Assert.That(dispatcher.EnsureProvider("does_not_exist", in ctx), Is.Null);
    Assert.That(dispatcher.ActiveProvider, Is.Null);
    Assert.That(dispatcher.ActiveModeId, Is.Empty);

    // Null-returning factory clears provider safely
    var modeNull = RegisterTempMode("null", () => null!);
    Assert.That(dispatcher.EnsureProvider(modeNull, in ctx), Is.Null);
    Assert.That(dispatcher.ActiveProvider, Is.Null);

    // Clear resets active provider and mode ID
    dispatcher.EnsureProvider(modeB, in ctx);
    dispatcher.Clear();
    Assert.That(dispatcher.ActiveProvider, Is.Null);
    Assert.That(dispatcher.ActiveModeId, Is.Empty);
  }

  // -------------------- VehicleZDOWatcherDelegate --------------------

  [Test]
  public void VehicleZDOWatcherDelegate_RegisterToZdoManager_DispatchesLoadDeserializeAndReset()
  {
    VehicleZDOWatcherDelegate.RegisterToZdoManager();

    Assert.That(ZdoWatchController.OnLoad, Is.Not.Null);
    Assert.That(ZdoWatchController.OnDeserialize, Is.Not.Null);
    Assert.That(ZdoWatchController.OnReset, Is.Not.Null);

    const int vehicleIdA = 9182731;
    const int swivelIdA = 9182732;
    const int vehicleIdB = 9182733;
    const int swivelIdB = 9182734;
    var piecePrefabHash = PowerPrefabNames.GetStableHashCode("wood_floor");

    var uidA = new ZDOID(101, 1);
    var zdoA = CreateStubZdo(uidA, piecePrefabHash, vehicleIdA, swivelIdA);

    ZdoWatchController.OnLoad!.Invoke(zdoA);
    Assert.That(VehiclePiecesController.m_allPieces.ContainsKey(vehicleIdA), Is.True);
    Assert.That(VehiclePiecesController.m_allPieces[vehicleIdA], Does.Contain(uidA));
    Assert.That(SwivelComponentBridge.AllSwivelPieces.ContainsKey(swivelIdA), Is.True);
    Assert.That(SwivelComponentBridge.AllSwivelPieces[swivelIdA], Does.Contain(uidA));

    ZdoWatchController.OnReset!.Invoke(zdoA);
    Assert.That(VehiclePiecesController.m_allPieces[vehicleIdA], Does.Not.Contain(uidA));
    Assert.That(SwivelComponentBridge.AllSwivelPieces[swivelIdA], Does.Not.Contain(uidA));

    var uidB = new ZDOID(202, 2);
    var zdoB = CreateStubZdo(uidB, piecePrefabHash, vehicleIdB, swivelIdB);

    ZdoWatchController.OnDeserialize!.Invoke(zdoB);
    Assert.That(VehiclePiecesController.m_allPieces[vehicleIdB], Does.Contain(uidB));
    Assert.That(SwivelComponentBridge.AllSwivelPieces[swivelIdB], Does.Contain(uidB));

    VehicleZDOWatcherDelegate.OnZdoReset(zdoB);
    Assert.That(VehiclePiecesController.m_allPieces[vehicleIdB], Does.Not.Contain(uidB));
    Assert.That(SwivelComponentBridge.AllSwivelPieces[swivelIdB], Does.Not.Contain(uidB));
  }
}
