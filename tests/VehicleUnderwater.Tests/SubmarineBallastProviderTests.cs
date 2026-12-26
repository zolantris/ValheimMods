using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Providers;
using ValheimVehicles.Structs;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils.Interfaces;

namespace VehicleUnderwater.Tests;

[TestFixture]
[NonParallelizable]
public sealed class SubmarineBallastProviderTests
{
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private GameObject _go = null!;
  private Rigidbody _rb = null!;
  private VehicleMovementController _controller = null!;

  private static bool _fakeIsFlying;
  private static ShipFloatation _fakeShipFloatation;
  private static int _updateColliderPositionsCalls;
  private static int _updateShipFloatationCalls;
  private static int _updateFlyingVehicleCalls;
  private static int _applyAnchorAngularBrakeCalls;
  private static int _applyRudderRotationForceCalls;
  private static int _applyTurnStabilityCalls;
  private static int _applyRudderLinearForceCalls;
  private static int _clampVehicleAccelerationCalls;

  private static bool IsFlyingPrefix(ref bool __result)
  {
    __result = _fakeIsFlying;
    return false;
  }

  private static bool GetShipFloatationObjPrefix(ref ShipFloatation __result)
  {
    __result = _fakeShipFloatation;
    return false;
  }

  private static bool UpdateColliderPositionsPrefix()
  {
    _updateColliderPositionsCalls++;
    return false;
  }

  private static bool UpdateShipFloatationPrefix(ShipFloatation shipFloatation)
  {
    _updateShipFloatationCalls++;
    return false;
  }

  private static bool UpdateFlyingVehiclePrefix()
  {
    _updateFlyingVehicleCalls++;
    return false;
  }

  private static bool ApplyAnchorAngularBrakePrefix()
  {
    _applyAnchorAngularBrakeCalls++;
    return false;
  }

  private static bool ApplyRudderRotationForcePrefix()
  {
    _applyRudderRotationForceCalls++;
    return false;
  }

  private static bool ApplyTurnStabilityPrefix()
  {
    _applyTurnStabilityCalls++;
    return false;
  }

  private static bool ApplyRudderLinearForcePrefix()
  {
    _applyRudderLinearForceCalls++;
    return false;
  }

  private static bool ClampVehicleAccelerationPrefix()
  {
    _clampVehicleAccelerationCalls++;
    return false;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(SubmarineBallastProviderTests), prefixName));
  }

  [SetUp]
  public void SetUp()
  {
    _fakeIsFlying = false;
    _fakeShipFloatation = default;
    _updateColliderPositionsCalls = 0;
    _updateShipFloatationCalls = 0;
    _updateFlyingVehicleCalls = 0;
    _applyAnchorAngularBrakeCalls = 0;
    _applyRudderRotationForceCalls = 0;
    _applyTurnStabilityCalls = 0;
    _applyRudderLinearForceCalls = 0;
    _clampVehicleAccelerationCalls = 0;

    WaterZoneServiceRegistry.Reset();

    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(_rbModule);
    _unity.RegisterProperty<Rigidbody, RigidbodyConstraints>(nameof(Rigidbody.constraints), RigidbodyConstraints.None);

    _harmony = new Harmony($"test.vehicleunderwater.submarineballast.{Guid.NewGuid():N}");
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.IsFlying)), nameof(IsFlyingPrefix));
    PatchPrefix(AccessTools.PropertyGetter(typeof(VehicleMovementController), nameof(VehicleMovementController.ShipFloatationObj)), nameof(GetShipFloatationObjPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdateColliderPositions)), nameof(UpdateColliderPositionsPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdateShipFloatation), new[] { typeof(ShipFloatation) }), nameof(UpdateShipFloatationPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.UpdateFlyingVehicle)), nameof(UpdateFlyingVehiclePrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.ApplyAnchorAngularBrake)), nameof(ApplyAnchorAngularBrakePrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.ApplyRudderRotationForce)), nameof(ApplyRudderRotationForcePrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.ApplyTurnStability)), nameof(ApplyTurnStabilityPrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.ApplyRudderLinearForce)), nameof(ApplyRudderLinearForcePrefix));
    PatchPrefix(AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.ClampVehicleAcceleration)), nameof(ClampVehicleAccelerationPrefix));

    _go = new GameObject("SubmarineTestHost");
    _rb = _go.AddComponent<Rigidbody>();
    _controller = (VehicleMovementController)RuntimeHelpers.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(_go, _controller);
    _controller.m_body = _rb;
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    WaterZoneServiceRegistry.Reset();
    _rbModule.Reset();
    _unity.Dispose();
  }

  [Test]
  public void FixedUpdatePhysics_SubmergedNotFlyingAnchored_ClearsConstraintsAppliesFloatationAndAnchorBrake()
  {
    _fakeIsFlying = false;
    _fakeShipFloatation = new ShipFloatation { IsAboveBuoyantLevel = false };
    _controller.isAnchored = true;
    _rb.constraints = RigidbodyConstraints.FreezeAll;

    var provider = new SubmarineBallastProvider();
    var callbackCalls = 0;
    provider.OnFixedUpdatePhysics = _ => callbackCalls++;
    var ctx = new VehicleMovementContext(_controller, null, SubmarineBallastProvider.ModeId, 0.02f, true);

    provider.FixedUpdatePhysics(in ctx);

    Assert.Multiple(() =>
    {
      Assert.That(provider.FixedUpdateCount, Is.EqualTo(1));
      Assert.That(_rb.constraints, Is.EqualTo(RigidbodyConstraints.None));
      Assert.That(_updateColliderPositionsCalls, Is.EqualTo(1));
      Assert.That(_updateShipFloatationCalls, Is.EqualTo(1));
      Assert.That(_updateFlyingVehicleCalls, Is.EqualTo(0));
      Assert.That(_applyAnchorAngularBrakeCalls, Is.EqualTo(1));
      Assert.That(_applyRudderRotationForceCalls, Is.EqualTo(1));
      Assert.That(_applyTurnStabilityCalls, Is.EqualTo(1));
      Assert.That(_applyRudderLinearForceCalls, Is.EqualTo(1));
      Assert.That(_clampVehicleAccelerationCalls, Is.EqualTo(1));
      Assert.That(callbackCalls, Is.EqualTo(1));
    });
  }

  [Test]
  public void FixedUpdatePhysics_AboveBuoyantLevelFlyingNotAnchored_PreservesConstraintsAndCallsFlying()
  {
    _fakeIsFlying = true;
    _fakeShipFloatation = new ShipFloatation { IsAboveBuoyantLevel = true };
    _controller.isAnchored = false;
    _rb.constraints = RigidbodyConstraints.FreezePositionY;

    var provider = new SubmarineBallastProvider();
    var ctx = new VehicleMovementContext(_controller, null, SubmarineBallastProvider.ModeId, 0.02f, true);

    provider.FixedUpdatePhysics(in ctx);

    Assert.Multiple(() =>
    {
      Assert.That(_rb.constraints, Is.EqualTo(RigidbodyConstraints.FreezePositionY));
      Assert.That(_updateColliderPositionsCalls, Is.EqualTo(1));
      Assert.That(_updateShipFloatationCalls, Is.EqualTo(0));
      Assert.That(_updateFlyingVehicleCalls, Is.EqualTo(1));
      Assert.That(_applyAnchorAngularBrakeCalls, Is.EqualTo(0));
      Assert.That(_applyRudderRotationForceCalls, Is.EqualTo(1));
      Assert.That(_applyTurnStabilityCalls, Is.EqualTo(1));
      Assert.That(_applyRudderLinearForceCalls, Is.EqualTo(1));
      Assert.That(_clampVehicleAccelerationCalls, Is.EqualTo(1));
    });
  }

  [Test]
  public void FixedUpdatePhysics_AboveBuoyantLevelNotFlyingNotAnchored_ClearsConstraintsAndSkipsFloatationAndFlying()
  {
    _fakeIsFlying = false;
    _fakeShipFloatation = new ShipFloatation { IsAboveBuoyantLevel = true };
    _controller.isAnchored = false;
    _rb.constraints = RigidbodyConstraints.FreezeRotation;

    var provider = new SubmarineBallastProvider();
    var ctx = new VehicleMovementContext(_controller, null, SubmarineBallastProvider.ModeId, 0.02f, true);

    provider.FixedUpdatePhysics(in ctx);

    Assert.Multiple(() =>
    {
      Assert.That(_rb.constraints, Is.EqualTo(RigidbodyConstraints.None));
      Assert.That(_updateColliderPositionsCalls, Is.EqualTo(1));
      Assert.That(_updateShipFloatationCalls, Is.EqualTo(0));
      Assert.That(_updateFlyingVehicleCalls, Is.EqualTo(0));
      Assert.That(_applyAnchorAngularBrakeCalls, Is.EqualTo(0));
      Assert.That(_applyRudderRotationForceCalls, Is.EqualTo(1));
      Assert.That(_applyTurnStabilityCalls, Is.EqualTo(1));
      Assert.That(_applyRudderLinearForceCalls, Is.EqualTo(1));
      Assert.That(_clampVehicleAccelerationCalls, Is.EqualTo(1));
    });
  }

  [Test]
  public void Provider_NullControllerHostFallback_Callbacks_CanMove_AndServiceFlag()
  {
    var host = Substitute.For<IVehicleMovementHost>();
    var ctx = new VehicleMovementContext(null, null, SubmarineBallastProvider.ModeId, 0.02f, true, host);
    var provider = new SubmarineBallastProvider();

    Assert.Multiple(() =>
    {
      Assert.That(provider.MovementModeId, Is.EqualTo(SubmarineBallastProvider.ModeId));
      Assert.That(provider.IsWaterZoneServiceActive, Is.False);
      Assert.That(provider.CanMove(in ctx), Is.True);
    });

    var waterService = Substitute.For<IWaterZoneService>();
    waterService.IsUnderwaterModuleActive.Returns(true);
    WaterZoneServiceRegistry.Register(waterService);
    Assert.That(provider.IsWaterZoneServiceActive, Is.True);

    provider.CanMovePredicate = _ => false;
    Assert.That(provider.CanMove(in ctx), Is.False);

    var callbacks = 0;
    provider.OnFixedUpdatePhysics = _ => callbacks++;
    provider.OnUpdateControls = _ => callbacks++;
    provider.OnUpdateHud = _ => callbacks++;
    provider.OnVariantChangedCallback = _ => callbacks++;

    provider.FixedUpdatePhysics(in ctx);
    provider.UpdateControls(in ctx);
    provider.UpdateHud(in ctx);
    provider.OnVariantChanged(in ctx);

    Assert.Multiple(() =>
    {
      Assert.That(provider.FixedUpdateCount, Is.EqualTo(1));
      Assert.That(provider.ControlUpdateCount, Is.EqualTo(1));
      Assert.That(provider.HudUpdateCount, Is.EqualTo(1));
      Assert.That(provider.VariantChangeCount, Is.EqualTo(1));
      Assert.That(callbacks, Is.EqualTo(4));
    });

    host.Received(1).ExecuteSubmarineBallastFixedUpdate();
    host.Received(1).ExecuteBallastControlsUpdate();
  }
}
