using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Serialization;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.UI.State;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class SwivelDecouplingSeamsTests
{
  private UnityTestHarness _unity = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    SwivelServiceRegistry.Reset();
    SwivelRuntimeBridgeRegistry.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    SwivelServiceRegistry.Reset();
    SwivelRuntimeBridgeRegistry.Reset();
    _unity.Dispose();
  }

  [Test]
  public void SwivelServiceRegistry_CoversNoOpRegisterUnregisterResetAndGuards()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelServiceRegistry.IsSwivelModuleActive, Is.False);
      Assert.That(NoOpSwivelService.Instance.IsSwivelModuleActive, Is.False);
      Assert.That(NoOpSwivelService.Instance.IsSwivelPanelOpen, Is.False);
      Assert.Throws<System.ArgumentNullException>(() => SwivelServiceRegistry.Register(null!));
    });

    SwivelServiceRegistry.Unregister(null!);

    var events = new List<ISwivelService>();
    void Handler(ISwivelService s) => events.Add(s);
    SwivelServiceRegistry.OnServiceChanged += Handler;
    try
    {
      var svc = Substitute.For<ISwivelService>();
      svc.IsSwivelModuleActive.Returns(true);
      svc.IsSwivelPanelOpen.Returns(true);

      SwivelServiceRegistry.Register(svc);
      Assert.That(SwivelServiceRegistry.IsSwivelModuleActive, Is.True);
      Assert.That(SwivelServiceRegistry.Current.IsSwivelPanelOpen, Is.True);

      var other = Substitute.For<ISwivelService>();
      SwivelServiceRegistry.Unregister(other); // ignored since not current
      Assert.That(SwivelServiceRegistry.Current, Is.SameAs(svc));

      SwivelServiceRegistry.Unregister(svc);
      Assert.That(SwivelServiceRegistry.Current, Is.SameAs(NoOpSwivelService.Instance));

      SwivelServiceRegistry.Register(svc);
      SwivelServiceRegistry.Reset();
      Assert.That(SwivelServiceRegistry.IsSwivelModuleActive, Is.False);
      Assert.That(events.Count, Is.EqualTo(4));
    }
    finally
    {
      SwivelServiceRegistry.OnServiceChanged -= Handler;
    }
  }

  [Test]
  public void SwivelRuntimeBridgeRegistry_AndNoOpBridge_CoverAllMembersSafely()
  {
    var noop = NoOpSwivelRuntimeBridge.Instance;
    var go = new GameObject("DummyPiece");
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, 1u);

    Assert.Multiple(() =>
    {
      Assert.That(SwivelRuntimeBridgeRegistry.IsActive, Is.False);
      Assert.That(noop.IsActive, Is.False);
      Assert.That(noop.IsSwivelPanelOpen, Is.False);
      Assert.That(noop.ActiveSwivelCount, Is.EqualTo(0));
      Assert.That(noop.IsSwivelParentActive(12), Is.False);
      Assert.That(noop.IsSwivelParent(null), Is.False);
      Assert.That(noop.TryGetSwivelParentId(null, out var pid), Is.False);
      Assert.That(pid, Is.EqualTo(0));
      Assert.That(noop.TryActivateSwivelChildPiece(null!, zdo), Is.False);
      Assert.That(noop.IsColliderOnSwivel(null), Is.False);
      Assert.That(noop.ResolveSwivelComponent(10), Is.Null);
      Assert.That(noop.GetSwivelPersistentId(null), Is.EqualTo(0));
      Assert.That(noop.FindAllSwivelsWithinRange(Vector3.zero, out var nearby, out var closest), Is.False);
      Assert.That(nearby, Is.Empty);
      Assert.That(closest, Is.Null);
      Assert.That(noop.TryGetSwivelPowerStatus(null, out var denied, out var netId), Is.False);
      Assert.That(denied, Is.False);
      Assert.That(netId, Is.Null);
      Assert.That(noop.TryGetSwivelMotionState(null, out var motionState), Is.False);
      Assert.That(motionState, Is.EqualTo(MotionState.AtStart));
      Assert.That(noop.TryTriggerSwivelAction(null, out var triggerDenied), Is.False);
      Assert.That(triggerDenied, Is.False);
      Assert.That(noop.TryTriggerSwivelBatch(new List<(Component, MechanismSwivelCommandKind)>(), out var trigCount, out var denCount), Is.False);
      Assert.That(trigCount, Is.EqualTo(0));
      Assert.That(denCount, Is.EqualTo(0));
      Assert.That(noop.TryOpenUnifiedPanel(null!, false, false), Is.False);
      Assert.That(noop.TryReadStoredSwivelConfig(zdo, out var readCfg), Is.False);
      Assert.That(readCfg, Is.Null);
      Assert.That(noop.TryApplyStoredSwivelConfig(go, new StoredSwivelCustomConfig(), out var ctrl), Is.False);
      Assert.That(ctrl, Is.Null);
      Assert.That(noop.ServerTryTriggerStationDockState(zdo, true), Is.False);
      Assert.That(noop.TryReconcileSwivelDockState(go, (_, _, _) => true), Is.False);
      Assert.That(noop.ShouldRetainSwivelView(null!, zdo, new HashSet<int>()), Is.False);
      Assert.That(noop.DoesAnyRetainedSwivelMatchZdo(zdo, new HashSet<int>()), Is.False);
      Assert.Throws<System.ArgumentNullException>(() => SwivelRuntimeBridgeRegistry.Register(null!));
    });

    Assert.DoesNotThrow(() => noop.StartActivatePendingSwivelPieces(5));
    Assert.DoesNotThrow(() => noop.ResetZdoScopedState());
    Assert.DoesNotThrow(() => noop.CollectCandidateSwivels(new List<SwivelCandidateTarget>()));
    Assert.DoesNotThrow(() => noop.CollectRetainedSwivelIds(null!, new HashSet<int>(), new HashSet<int>(), _ => true, _ => 0));

    var changed = 0;
    void OnChanged(ISwivelRuntimeBridge _) => changed++;
    SwivelRuntimeBridgeRegistry.OnBridgeChanged += OnChanged;
    try
    {
      var mock = Substitute.For<ISwivelRuntimeBridge>();
      mock.IsActive.Returns(true);
      SwivelRuntimeBridgeRegistry.Register(mock);
      Assert.That(SwivelRuntimeBridgeRegistry.IsActive, Is.True);
      SwivelRuntimeBridgeRegistry.Unregister(null!);
      SwivelRuntimeBridgeRegistry.Unregister(Substitute.For<ISwivelRuntimeBridge>());
      Assert.That(SwivelRuntimeBridgeRegistry.Current, Is.SameAs(mock));
      SwivelRuntimeBridgeRegistry.Unregister(mock);
      Assert.That(SwivelRuntimeBridgeRegistry.Current, Is.SameAs(noop));
      SwivelRuntimeBridgeRegistry.Register(mock);
      SwivelRuntimeBridgeRegistry.Reset();
      Assert.That(changed, Is.EqualTo(4));
    }
    finally
    {
      SwivelRuntimeBridgeRegistry.OnBridgeChanged -= OnChanged;
    }
  }

  [Test]
  public void SwivelBlueprintNormalization_AndPanelStrings_HandleBoundsAndDefaults()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelBlueprintNormalization.NormalizeSwivelName(null), Is.Empty);
      Assert.That(SwivelBlueprintNormalization.NormalizeSwivelName("  Door  "), Is.EqualTo("Door"));
      Assert.That(SwivelBlueprintNormalization.NormalizeSwivelName(new string('A', 100)).Length, Is.EqualTo(48));

      Assert.That(SwivelBlueprintNormalization.NormalizeInterpolationSpeed(float.NaN), Is.EqualTo(10f));
      Assert.That(SwivelBlueprintNormalization.NormalizeInterpolationSpeed(-5f), Is.EqualTo(10f));
      Assert.That(SwivelBlueprintNormalization.NormalizeInterpolationSpeed(999f), Is.EqualTo(100f));
      Assert.That(SwivelBlueprintNormalization.NormalizeInterpolationSpeed(25f), Is.EqualTo(25f));

      Assert.That(SwivelBlueprintNormalization.NormalizeActivationTrigger(SwivelActivationTrigger.VehicleStationDock), Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
      Assert.That(SwivelBlueprintNormalization.NormalizeActivationTrigger((SwivelActivationTrigger)99), Is.EqualTo(SwivelActivationTrigger.Manual));

      Assert.That(SwivelBlueprintNormalization.NormalizeStationDockedState(SwivelStationDockedState.AtStart), Is.EqualTo(SwivelStationDockedState.AtStart));
      Assert.That(SwivelBlueprintNormalization.NormalizeStationDockedState((SwivelStationDockedState)99), Is.EqualTo(SwivelStationDockedState.AtTarget));

      Assert.That(SwivelBlueprintNormalization.NormalizeLoopMode(SwivelLoopMode.Infinite), Is.EqualTo(SwivelLoopMode.Infinite));
      Assert.That(SwivelBlueprintNormalization.NormalizeLoopMode(SwivelLoopMode.MaxLoops), Is.EqualTo(SwivelLoopMode.MaxLoops));
      Assert.That(SwivelBlueprintNormalization.NormalizeLoopMode((SwivelLoopMode)99), Is.EqualTo(SwivelLoopMode.None));

      Assert.That(SwivelBlueprintNormalization.NormalizeMaxLoops(0), Is.EqualTo(1));
      Assert.That(SwivelBlueprintNormalization.NormalizeMaxLoops(500), Is.EqualTo(100));
      Assert.That(SwivelBlueprintNormalization.NormalizeMaxLoops(7), Is.EqualTo(7));

      Assert.That(SwivelBlueprintNormalization.NormalizeLoopDelayMode(SwivelLoopDelayMode.Delayed), Is.EqualTo(SwivelLoopDelayMode.Delayed));
      Assert.That(SwivelBlueprintNormalization.NormalizeLoopDelayMode((SwivelLoopDelayMode)99), Is.EqualTo(SwivelLoopDelayMode.Instant));

      Assert.That(SwivelBlueprintNormalization.NormalizeLoopDelaySeconds(float.PositiveInfinity), Is.EqualTo(1f));
      Assert.That(SwivelBlueprintNormalization.NormalizeLoopDelaySeconds(-1f), Is.EqualTo(1f));
      Assert.That(SwivelBlueprintNormalization.NormalizeLoopDelaySeconds(120f), Is.EqualTo(60f));
      Assert.That(SwivelBlueprintNormalization.NormalizeLoopDelaySeconds(2.5f), Is.EqualTo(2.5f));

      Assert.That(SwivelUIPanelStrings.Save, Is.Not.Empty);
      Assert.That(SwivelUIPanelStrings.Saved, Is.Not.Empty);
      Assert.That(SwivelUIPanelStrings.SwivelMode_Rotate, Is.Not.Empty);
    });
  }

  [Test]
  public void PanelResizeMath_ClampPanelAnchoredPosition_CoversFallbacks()
  {
    var clampedFromRect = PanelResizeMath.ClampPanelAnchoredPosition(
      new Vector2(2000f, -2000f),
      new Vector2(400f, 300f),
      Vector2.zero,
      new Vector2(1000f, 800f));
    Assert.That(clampedFromRect, Is.EqualTo(new Vector2(292f, -242f)));

    var clampedFromSizeDelta = PanelResizeMath.ClampPanelAnchoredPosition(
      new Vector2(-2000f, 2000f),
      Vector2.zero,
      new Vector2(600f, 400f),
      new Vector2(1200f, 900f));
    Assert.That(clampedFromSizeDelta, Is.EqualTo(new Vector2(-292f, 242f)));

    var clampedDefaults = PanelResizeMath.ClampPanelAnchoredPosition(
      new Vector2(float.NaN, float.PositiveInfinity),
      Vector2.zero,
      Vector2.zero,
      Vector2.zero);
    Assert.That(clampedDefaults, Is.EqualTo(Vector2.zero));
  }
}
