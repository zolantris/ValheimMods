using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using SwivelMechanisms.Integrations;
using SwivelMechanisms.Prefabs;
using SwivelMechanisms.Services;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ValheimVehicles.UI;
using ZdoWatcher;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace SwivelMechanisms.Tests;

[TestFixture]
public class SwivelMechanismsPackageTests
{
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Action<LogLevel, string>? _origLogSink;
  private bool _origIsPowered;
  private Func<GameObject, IPowerConsumerHandle?>? _origAttachHandler;
  private ZDOMan? _origZdoMan;

  private sealed class TestConsumerHandle : IPowerConsumerHandle
  {
    public bool IsDemanding { get; private set; }
    public bool IsPowerDenied { get; set; }
    public string NetworkId { get; set; } = "net-test";
    public int LastIntensity { get; private set; }
    public int LoadCalls { get; private set; }
    public void SetDemandState(bool demanding) => IsDemanding = demanding;
    public void SetPowerIntensity(int intensityLevel) => LastIntensity = intensityLevel;
    public void Load() => LoadCalls++;
    public void Save() { }
  }

  private sealed class TestSwivelConfigBridge : SwivelComponent
  {
    public int RequestNextCalls { get; private set; }
    public override void Request_NextMotionState() => RequestNextCalls++;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);

    _origLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _origIsPowered = SwivelComponent.IsPoweredSwivel;
    _origAttachHandler = PowerConsumerHookRegistry.AttachConsumerHandler;
    _origZdoMan = AccessTools.Field(typeof(ZDOMan), "s_instance")?.GetValue(null) as ZDOMan;

    PowerServiceRegistry.Reset();
    PowerConsumerHookRegistry.Reset();
    VehiclePowerConfigBridge.Reset();
    SwivelServiceRegistry.Reset();
    SwivelRuntimeBridgeRegistry.Reset();
    SwivelPowerConfigSync.Unsubscribe();
    SwivelTranslations.Reset();
    SwivelComponent.Instances.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    SwivelComponentBridge.ZdoToComponent.Clear();
    SwivelComponentBridge.AllSwivelPieces.Clear();
    SwivelComponent.IsPoweredSwivel = false;
  }

  [TearDown]
  public void TearDown()
  {
    SwivelPowerConfigSync.Unsubscribe();
    SwivelTranslations.Reset();
    SwivelMechanismsPrefabs.ResetListenerForTests();
    SwivelServiceRegistry.Reset();
    SwivelRuntimeBridgeRegistry.Reset();
    PowerServiceRegistry.Reset();
    PowerConsumerHookRegistry.Reset();
    VehiclePowerConfigBridge.Reset();

    PowerConsumerHookRegistry.AttachConsumerHandler = _origAttachHandler;
    SwivelComponent.Instances.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    SwivelComponentBridge.ZdoToComponent.Clear();
    SwivelComponentBridge.AllSwivelPieces.Clear();
    SwivelComponent.IsPoweredSwivel = _origIsPowered;
    AccessTools.Field(typeof(ZDOMan), "s_instance")?.SetValue(null, _origZdoMan);

    LoggerProvider.FallbackLogSink = _origLogSink;
    _rbModule.Reset();
    _unity.Dispose();
  }

  private static GameObject CreateSwivelGo(string name)
  {
    var go = new GameObject(name);
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(go.transform, false);
    var container = new GameObject("pieces");
    container.transform.SetParent(animated.transform, false);
    return go;
  }

  private static ZDO CreateZdo(long userId, uint id)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(userId, id);
    return zdo;
  }

  [Test]
  public void FreePowerMode_WhenPowerSystemAbsent_DisablesPowerAndAllowsMotion()
  {
    var go = CreateSwivelGo("FreePowerSwivel");
    var swivel = go.AddComponent<TestSwivelConfigBridge>();
    swivel.swivelPowerConsumer = new TestConsumerHandle { IsPowerDenied = true };
    SwivelComponent.Instances.Add(swivel);

    SwivelPowerConfigSync.SyncFromCurrentConfig();

    Assert.Multiple(() =>
    {
      Assert.That(PowerServiceRegistry.Current.IsPowerSystemActive, Is.False);
      Assert.That(SwivelComponent.IsPoweredSwivel, Is.False);
      Assert.That(swivel.swivelPowerConsumer, Is.Null);
    });

    swivel.InitPowerConsumer();
    swivel.UpdatePowerConsumer();
    swivel.UpdateBasePowerConsumption();
    swivel.ActivatePowerConsumer();
    swivel.DeactivatePowerConsumer();

    Assert.That(swivel.swivelPowerConsumer, Is.Null);

    var triggered = SwivelRuntimeBridge.Instance.TryTriggerSwivelAction(swivel, out var powerDenied);
    Assert.Multiple(() =>
    {
      Assert.That(triggered, Is.True);
      Assert.That(powerDenied, Is.False);
      Assert.That(swivel.RequestNextCalls, Is.EqualTo(1));
    });
  }

  [Test]
  public void PoweredMode_AndLoadOrderIndependence_ConvergeToConfiguredPowerRequirement()
  {
    var activePower = Substitute.For<IPowerService>();
    activePower.IsPowerSystemActive.Returns(true);
    activePower.DoSwivelsRequirePower.Returns(true);

    // Order A: Swivel subscribes BEFORE PowerSystem registers.
    SwivelPowerConfigSync.EnsureSubscribed();
    SwivelPowerConfigSync.SyncFromCurrentConfig();
    Assert.That(SwivelComponent.IsPoweredSwivel, Is.False);

    PowerServiceRegistry.Register(activePower);
    Assert.That(SwivelComponent.IsPoweredSwivel, Is.True);

    var handle = new TestConsumerHandle { IsPowerDenied = true, NetworkId = "net-alpha" };
    PowerConsumerHookRegistry.AttachConsumerHandler = _ => handle;

    var go = CreateSwivelGo("PoweredSwivel");
    var swivel = go.AddComponent<TestSwivelConfigBridge>();
    swivel.SetMode(SwivelMode.Rotate);
    swivel.InitPowerConsumer();
    Assert.That(swivel.swivelPowerConsumer, Is.SameAs(handle));

    var deniedOk = SwivelRuntimeBridge.Instance.TryTriggerSwivelAction(swivel, out var powerDenied);
    Assert.Multiple(() =>
    {
      Assert.That(deniedOk, Is.False);
      Assert.That(powerDenied, Is.True);
      Assert.That(swivel.RequestNextCalls, Is.EqualTo(0));
    });

    var hasStatus = SwivelRuntimeBridge.Instance.TryGetSwivelPowerStatus(swivel, out var statusDenied, out var networkId);
    Assert.Multiple(() =>
    {
      Assert.That(hasStatus, Is.True);
      Assert.That(statusDenied, Is.True);
      Assert.That(networkId, Is.EqualTo("net-alpha"));
    });

    // Flip DoSwivelsRequirePower to false -> free power even while PowerSystem active.
    activePower.DoSwivelsRequirePower.Returns(false);
    SwivelPowerConfigSync.SyncFromCurrentConfig();
    Assert.That(SwivelComponent.IsPoweredSwivel, Is.False);

    var freeOk = SwivelRuntimeBridge.Instance.TryTriggerSwivelAction(swivel, out var freeDenied);
    Assert.Multiple(() =>
    {
      Assert.That(freeOk, Is.True);
      Assert.That(freeDenied, Is.False);
      Assert.That(swivel.RequestNextCalls, Is.EqualTo(1));
    });

    // Order B: PowerSystem registers BEFORE Swivel subscribes.
    SwivelPowerConfigSync.Unsubscribe();
    activePower.DoSwivelsRequirePower.Returns(true);
    SwivelComponent.IsPoweredSwivel = false;
    SwivelPowerConfigSync.EnsureSubscribed();
    SwivelPowerConfigSync.SyncFromCurrentConfig();
    Assert.That(SwivelComponent.IsPoweredSwivel, Is.True);

    // Unregister PowerSystem -> automatically reverts to free power.
    PowerServiceRegistry.Unregister(activePower);
    Assert.That(SwivelComponent.IsPoweredSwivel, Is.False);
  }

  [Test]
  public void SwivelPlugin_RegisterPowerParticipants_ZdoHooks_AndMetadata()
  {
    var count = SwivelMechanismsPlugin.RegisterPowerParticipants();
    Assert.That(count, Is.EqualTo(1));

    var plugin = (SwivelMechanismsPlugin)RuntimeHelpers.GetUninitializedObject(typeof(SwivelMechanismsPlugin));
    plugin.RegisterZdoHooks();
    plugin.RegisterZdoHooks(); // idempotent

    // Fire ZDO load & reset events with null-safe behavior
    var zdo = CreateZdo(10L, 1u);
    var onLoad = typeof(SwivelMechanismsPlugin).GetMethod("OnZdoLoaded", BindingFlags.NonPublic | BindingFlags.Static)!;
    var onReset = typeof(SwivelMechanismsPlugin).GetMethod("OnZdoReset", BindingFlags.NonPublic | BindingFlags.Static)!;
    Assert.DoesNotThrow(() => onLoad.Invoke(null, new object[] { zdo }));
    Assert.DoesNotThrow(() => onReset.Invoke(null, new object[] { zdo }));

    plugin.UnregisterZdoHooks();
    plugin.UnregisterZdoHooks(); // idempotent

    Assert.That(SwivelMechanismsPlugin.ModGuid, Is.EqualTo("zolantris.SwivelMechanisms"));
    Assert.That(SwivelMechanismsPlugin.ModName, Is.EqualTo("SwivelMechanisms"));
    Assert.That(SwivelMechanismsPlugin.Version, Is.EqualTo("7.0.0"));
  }

  [Test]
  public void SwivelService_SwivelTranslations_AndSwivelMechanismsPrefabs_WorkCleanly()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelService.Instance.IsSwivelModuleActive, Is.True);
      Assert.That(SwivelService.Instance.IsSwivelPanelOpen, Is.False);
      Assert.That(SwivelMechanismsPrefabs.Instance.ModuleId, Is.EqualTo("SwivelMechanisms"));
      Assert.That(SwivelMechanismsPrefabs.Instance.ModGuid, Is.EqualTo(SwivelMechanismsPlugin.ModGuid));
      Assert.That(SwivelMechanismsPrefabs.Instance.LoadOrder, Is.EqualTo(105));
    });

    LocalizationHelper.Reset();
    SwivelTranslations.Initialize(@"C:\fake\Assets\Translations");
    Assert.That(SwivelTranslations.SwivelName, Is.EqualTo("Swivel"));
    Assert.That(SwivelTranslations.SwivelDescription, Is.Not.Empty);
    Assert.That(LocalizationHelper.GetModuleTranslationSources().ContainsKey(SwivelTranslations.ModId), Is.True);

    LocalizationHelper.NotifyLanguageChanged("French");
    SwivelTranslations.Reset();
    LocalizationHelper.Reset();

    Assert.DoesNotThrow(() => SwivelMechanismsPrefabs.OnRecipeEnabledChanged("OtherPrefab", false));
    SwivelMechanismsPrefabs.ResetListenerForTests();
  }

  [Test]
  public void SwivelRuntimeBridge_CoversNullSafeAndActivePaths()
  {
    var bridge = SwivelRuntimeBridge.Instance;
    Assert.Multiple(() =>
    {
      Assert.That(bridge.IsActive, Is.True);
      Assert.That(bridge.IsSwivelPanelOpen, Is.False);
      Assert.That(bridge.ActiveSwivelCount, Is.EqualTo(0));
      Assert.That(bridge.IsSwivelParentActive(0), Is.False);
      Assert.That(bridge.IsSwivelParentActive(999), Is.False);
      Assert.That(bridge.IsSwivelParent(null), Is.False);
      Assert.That(bridge.TryGetSwivelParentId(null, out var pid), Is.False);
      Assert.That(pid, Is.EqualTo(0));
      Assert.That(bridge.IsColliderOnSwivel(null), Is.False);
      Assert.That(bridge.ResolveSwivelComponent(0), Is.Null);
      Assert.That(bridge.GetSwivelPersistentId(null), Is.EqualTo(0));
      Assert.That(bridge.TryGetSwivelPowerStatus(null, out _, out _), Is.False);
      Assert.That(bridge.TryTriggerSwivelAction(null, out _), Is.False);
      Assert.That(bridge.TryOpenUnifiedPanel(null!, false, false), Is.False);
      Assert.That(bridge.TryReadStoredSwivelConfig(null!, out _), Is.False);
      Assert.That(bridge.TryApplyStoredSwivelConfig(null!, null!, out _), Is.False);
      Assert.That(bridge.TryReconcileSwivelDockState("not-a-swivel", (_, _, _) => true), Is.False);
      Assert.That(bridge.ShouldRetainSwivelView(null!, null!, new HashSet<int>()), Is.False);
      Assert.That(bridge.DoesAnyRetainedSwivelMatchZdo(null!, new HashSet<int>()), Is.False);
    });

    Assert.DoesNotThrow(() => bridge.StartActivatePendingSwivelPieces(0));
    Assert.DoesNotThrow(() => bridge.StartActivatePendingSwivelPieces(42));
    Assert.DoesNotThrow(() => bridge.ResetZdoScopedState());

    // Collider detection
    var swivelGo = CreateSwivelGo("SwivelColParent");
    var swivelComp = swivelGo.AddComponent<SwivelComponent>();
    var childGo = new GameObject("ChildCollider");
    childGo.transform.SetParent(swivelGo.transform, false);
    var col = childGo.AddComponent<BoxCollider>();
    Assert.That(bridge.IsColliderOnSwivel(col), Is.True);
    Assert.That(bridge.GetSwivelPersistentId(swivelComp), Is.EqualTo(swivelComp.SwivelPersistentId));

    // Reset ZDO scoped state clears both static dictionaries
    var zdo = CreateZdo(22L, 33u);
    SwivelComponentBridge.AllSwivelPieces[123] = new HashSet<ZDOID> { zdo.m_uid };
    SwivelComponentBridge.ZdoToComponent[zdo] = null!;
    bridge.ResetZdoScopedState();
    Assert.That(SwivelComponentBridge.AllSwivelPieces, Is.Empty);
    Assert.That(SwivelComponentBridge.ZdoToComponent, Is.Empty);

    // CollectCandidateSwivels with empty world
    var candidates = new List<SwivelCandidateTarget>();
    bridge.CollectCandidateSwivels(candidates);
    Assert.That(candidates, Is.Empty);

    // TryApplyStoredSwivelConfig on non-swivel object returns false
    var plainGo = new GameObject("PlainGo");
    Assert.That(bridge.TryApplyStoredSwivelConfig(plainGo, new StoredSwivelCustomConfig(), out var outCtrl), Is.False);
    Assert.That(outCtrl, Is.Null);

    // DoesAnyRetainedSwivelMatchZdo / ShouldRetainSwivelView with active entry
    var fakeBridge = (SwivelComponentBridge)RuntimeHelpers.GetUninitializedObject(typeof(SwivelComponentBridge));
    _unity.Registry.RegisterComponent(swivelGo, fakeBridge);
    fakeBridge._currentZdo = zdo;
    SwivelComponentBridge.ActiveInstances[777] = fakeBridge;
    Assert.That(bridge.ActiveSwivelCount, Is.EqualTo(1));

    var fakeNv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(swivelGo, fakeNv);
    Assert.That(bridge.ShouldRetainSwivelView(fakeNv, zdo, new HashSet<int> { 777 }), Is.True);
    Assert.That(bridge.DoesAnyRetainedSwivelMatchZdo(zdo, new HashSet<int> { 777 }), Is.False); // m_nview null/invalid
    Assert.That(bridge.IsSwivelParentActive(777), Is.False);

    // CollectRetainedSwivelIds safely exits when localPlayer is null
    bridge.CollectRetainedSwivelIds(null!, new HashSet<int>(), new HashSet<int>(), _ => true, _ => 0);

    // FindAllSwivelsWithinRange with no nearby swivels
    Assert.That(bridge.FindAllSwivelsWithinRange(Vector3.zero, out var nearby, out var closest), Is.False);
    Assert.That(nearby, Is.Empty);
    Assert.That(closest, Is.Null);

    // TryGetSwivelMotionState
    Assert.That(bridge.TryGetSwivelMotionState(null, out var nullState), Is.False);
    Assert.That(nullState, Is.EqualTo(MotionState.AtStart));
    swivelComp.currentMotionState = MotionState.AtTarget;
    Assert.That(bridge.TryGetSwivelMotionState(swivelComp, out var liveState), Is.True);
    Assert.That(liveState, Is.EqualTo(MotionState.AtTarget));

    // TryTriggerSwivelBatch: empty / null
    Assert.That(bridge.TryTriggerSwivelBatch(null!, out var t0, out var d0), Is.False);
    Assert.That(t0, Is.EqualTo(0));
    Assert.That(d0, Is.EqualTo(0));

    // TryTriggerSwivelBatch: plain SwivelComponent fallback + power denial skipping
    var plain1 = CreateSwivelGo("BatchPlain1").AddComponent<TestSwivelConfigBridge>();
    var plain2 = CreateSwivelGo("BatchPlain2").AddComponent<TestSwivelConfigBridge>();
    var consumer2 = new TestConsumerHandle { IsPowerDenied = true };
    plain2.swivelPowerConsumer = consumer2;

    var powerSvc = Substitute.For<IPowerService>();
    powerSvc.IsPowerSystemActive.Returns(true);
    powerSvc.DoSwivelsRequirePower.Returns(true);
    PowerServiceRegistry.Register(powerSvc);
    SwivelComponent.IsPoweredSwivel = true;

    var batchResult = bridge.TryTriggerSwivelBatch(
      new List<(Component, MechanismSwivelCommandKind)>
      {
        (plain1, MechanismSwivelCommandKind.DriveToEnd),
        (plain2, MechanismSwivelCommandKind.DriveToStart),
        (plain1, MechanismSwivelCommandKind.None)
      },
      out var triggered,
      out var denied);

    Assert.Multiple(() =>
    {
      Assert.That(batchResult, Is.True);
      Assert.That(triggered, Is.EqualTo(1));
      Assert.That(denied, Is.EqualTo(1));
      Assert.That(plain1.RequestNextCalls, Is.EqualTo(1));
      Assert.That(plain2.RequestNextCalls, Is.EqualTo(0));
    });
  }
}
