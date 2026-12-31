using System;
using System.Reflection;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using PowerSystem.SharedScripts;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
[NonParallelizable]
public class SwivelComponentTests
{
  private static readonly FieldInfo InterpolationSpeedField =
    typeof(SwivelComponent).GetField("interpolationSpeed", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo OnValidateMethod =
    typeof(SwivelComponent).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo OnDestroyMethod =
    typeof(SwivelComponent).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo InterpolateAndMoveMethod =
    typeof(SwivelComponent).GetMethod("InterpolateAndMove", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo GetCurrentTargetPositionMethod =
    typeof(SwivelComponent).GetMethod("GetCurrentTargetPosition", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly MethodInfo GetCurrentTargetRotationMethod =
    typeof(SwivelComponent).GetMethod("GetCurrentTargetRotation", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo AnimatedRigidbodyField =
    typeof(SwivelComponent).GetField("animatedRigidbody", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo IsAuthoritativeField =
    typeof(SwivelComponent).GetField("_isAuthoritativeMotionActive", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo MotionStartTimeField =
    typeof(SwivelComponent).GetField("_motionStartTime", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private static readonly FieldInfo MotionDurationField =
    typeof(SwivelComponent).GetField("_motionDuration", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private UnityMathAndHierarchyModule _mathModule = null!;
  private bool _origIsPowered;
  private bool _origRunUpdate;
  private bool _origRunFixedUpdate;
  private Func<GameObject, IPowerConsumerHandle?>? _origAttachConsumerHandler;

  private sealed class FakeConsumerHandle : IPowerConsumerHandle
  {
    public bool IsDemanding { get; private set; }
    public bool IsPowerDenied { get; set; }
    public string NetworkId { get; set; } = string.Empty;
    public int LastIntensity { get; private set; }
    public void SetDemandState(bool demanding) => IsDemanding = demanding;
    public void SetPowerIntensity(int intensityLevel) => LastIntensity = intensityLevel;
    public void Load() {}
    public void Save() {}
  }

  [SetUp]
  public void SetUp()
  {
    _origAttachConsumerHandler = PowerConsumerHookRegistry.AttachConsumerHandler;
    PowerConsumerHookRegistry.AttachConsumerHandler = _ => new FakeConsumerHandle();
    var fakePower = NSubstitute.Substitute.For<Zolantris.ModUtils.Power.IPowerService>();
    fakePower.IsPowerSystemActive.Returns(true);
    fakePower.DoSwivelsRequirePower.Returns(true);
    PowerServiceRegistry.Register(fakePower);
    _origIsPowered = SwivelComponent.IsPoweredSwivel;
    _origRunUpdate = SwivelComponent.CanRunSwivelDuringUpdate;
    _origRunFixedUpdate = SwivelComponent.CanRunSwivelDuringFixedUpdate;
    SwivelComponent.Instances.Clear();
    SwivelComponent.IsPoweredSwivel = true;
    SwivelComponent.CanRunSwivelDuringUpdate = true;
    SwivelComponent.CanRunSwivelDuringFixedUpdate = true;

    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _mathModule = new UnityMathAndHierarchyModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(_mathModule);
    _unity.Registry.TimeSeconds = 1f;
    _unity.Registry.FixedDeltaTime = 0.02f;
  }

  [TearDown]
  public void TearDown()
  {
    PowerServiceRegistry.Reset();
    PowerConsumerHookRegistry.AttachConsumerHandler = _origAttachConsumerHandler;
    SwivelComponent.Instances.Clear();
    SwivelComponent.IsPoweredSwivel = _origIsPowered;
    SwivelComponent.CanRunSwivelDuringUpdate = _origRunUpdate;
    SwivelComponent.CanRunSwivelDuringFixedUpdate = _origRunFixedUpdate;
    _rbModule.Reset();
    _unity.Dispose();
  }

  private (GameObject root, SwivelComponent swivel, GameObject animatedGo, GameObject pieceContainerGo) CreateSwivelHierarchy(
    bool withExistingRigidbody = false,
    bool runAwake = true)
  {
    var root = new GameObject("SwivelRoot");
    var snappoint = new GameObject(SwivelComponent.SNAPPOINT_TAG);
    snappoint.transform.SetParent(root.transform, false);

    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(root.transform, false);
    if (withExistingRigidbody)
    {
      animated.AddComponent<Rigidbody>();
    }

    var pieceContainer = new GameObject("piece_container");
    pieceContainer.transform.SetParent(animated.transform, false);

    var debugArrow = new GameObject("direction_debugger_arrow");
    debugArrow.transform.SetParent(pieceContainer.transform, false);

    var connector = new GameObject("connector_container");
    connector.transform.SetParent(root.transform, false);

    if (!runAwake)
    {
      root.SetActive(false);
    }

    var swivel = root.AddComponent<SwivelComponent>();
    if (!runAwake)
    {
      root.SetActive(true);
    }

    return (root, swivel, animated, pieceContainer);
  }

  [Test]
  public void Awake_MissingAnimatedContainer_ThrowsMissingComponentException()
  {
    var root = new GameObject("EmptySwivel");

    Assert.Throws<MissingComponentException>(() => root.AddComponent<SwivelComponent>());
  }

  [Test]
  public void Awake_Start_And_OnValidate_ClampZeroOrInvalidSerializedInterpolationSpeed()
  {
    var root = new GameObject("SwivelRootZero");
    root.SetActive(false);
    root.AddComponent<PowerConsumerComponent>();
    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(root.transform, false);
    animated.AddComponent<Rigidbody>();
    var pieceContainer = new GameObject("piece_container");
    pieceContainer.transform.SetParent(animated.transform, false);
    var swivel = root.AddComponent<SwivelComponent>();

    // Simulate Unity prefab/scene serialization initializing the private field to 0f before Awake runs.
    InterpolationSpeedField.SetValue(swivel, 0f);
    Assert.That(swivel.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));

    root.SetActive(true);
    Assert.Multiple(() =>
    {
      Assert.That(swivel.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
      Assert.That(swivel.computedInterpolationSpeed, Is.GreaterThanOrEqualTo(SwivelInterpolationCore.MinSpeed));
      Assert.That(SwivelComponent.Instances, Contains.Item(swivel));
    });

    // Awake called twice does not duplicate instance entry.
    swivel.Awake();
    Assert.That(SwivelComponent.Instances.Count, Is.EqualTo(1));

    // OnValidate clamps 0 / NaN / out-of-range values from Inspector edits.
    InterpolationSpeedField.SetValue(swivel, 0f);
    OnValidateMethod.Invoke(swivel, null);
    Assert.That(swivel.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));

    InterpolationSpeedField.SetValue(swivel, float.NaN);
    OnValidateMethod.Invoke(swivel, null);
    Assert.That(swivel.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));

    InterpolationSpeedField.SetValue(swivel, 250f);
    OnValidateMethod.Invoke(swivel, null);
    Assert.That(swivel.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.MaxSpeed));

    swivel.Start();
    Assert.That(swivel.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.MaxSpeed));
  }

  [TestCase(0f, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(-15f, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(float.NaN, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(float.PositiveInfinity, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(0.2f, SwivelInterpolationCore.MinSpeed)]
  [TestCase(20f, 20f)]
  [TestCase(200f, SwivelInterpolationCore.MaxSpeed)]
  public void SetInterpolationSpeed_NormalizesSpeedAndComputesEffectiveSpeed(float input, float expected)
  {
    var (_, swivel, _, _) = CreateSwivelHierarchy();
    swivel.SetMode(SwivelMode.Move);
    swivel.SetInterpolationSpeed(input);

    var expectedMoveComputed = Mathf.Clamp(
      expected * SwivelComponent.MovementInterpolationSpeedMultiplier,
      SwivelInterpolationCore.MinSpeed,
      200f);

    Assert.Multiple(() =>
    {
      Assert.That(swivel.InterpolationSpeed, Is.EqualTo(expected));
      Assert.That(swivel.computedInterpolationSpeed, Is.EqualTo(expectedMoveComputed).Within(0.001f));
    });

    swivel.SetMode(SwivelMode.Rotate);
    swivel.InterpolationSpeed = input;
    var expectedRotateComputed = Mathf.Clamp(
      expected * SwivelComponent.RotationInterpolateSpeedMultiplier,
      SwivelInterpolationCore.MinSpeed,
      200f);

    Assert.That(swivel.computedInterpolationSpeed, Is.EqualTo(expectedRotateComputed).Within(0.001f));
  }

  [Test]
  public void OnTransformParentChanged_GuardSwivelValues_And_OnDestroy_ManageState()
  {
    var parent = new GameObject("Parent");
    var parentBody = parent.AddComponent<Rigidbody>();
    var (root, swivel, animated, _) = CreateSwivelHierarchy();

    root.transform.SetParent(parent.transform, false);
    swivel.OnTransformParentChanged();

    // Parent fast velocity enables CanRunSwivelDuringUpdate in CanUpdate.
    _rbModule.GetOrCreateState(parentBody).LinearVelocity = new Vector3(0f, 5f, 0f);
    swivel._IsReady = false;
    Assert.That(swivel.CanUpdate(), Is.False);

    swivel._IsReady = true;
    swivel._lastUpdateTime = -10f;
    Assert.That(swivel.CanUpdate(), Is.True);
    Assert.That(SwivelComponent.CanRunSwivelDuringUpdate, Is.True);

    // Same frame returns true immediately.
    swivel._lastUpdateTime = _unity.Registry.TimeSeconds;
    Assert.That(swivel.CanUpdate(), Is.True);

    // Detach from parent -> no parent rigidbody, interval debounce runs.
    root.transform.SetParent(null, false);
    swivel.OnTransformParentChanged();
    swivel._lastUpdateTime = -10f;
    swivel._nextUpdate = _unity.Registry.TimeSeconds + 10f;
    Assert.That(swivel.CanUpdate(), Is.False);

    swivel._nextUpdate = _unity.Registry.TimeSeconds - 0.1f;
    Assert.That(swivel.CanUpdate(), Is.True);

    // GuardSwivelValues in AtTarget Move/Rotate and AtStart.
    swivel.SetMode(SwivelMode.Move);
    swivel.MotionState = MotionState.AtTarget;
    animated.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
    swivel.GuardSwivelValues();
    Assert.That(animated.transform.localRotation, Is.EqualTo(swivel.startRotation));

    swivel.SetMode(SwivelMode.Rotate);
    swivel.MotionState = MotionState.AtTarget;
    animated.transform.localPosition = new Vector3(5f, 0f, 0f);
    swivel.GuardSwivelValues();
    Assert.That(animated.transform.localPosition, Is.EqualTo(swivel.startLocalPosition));

    swivel.MotionState = MotionState.AtStart;
    animated.transform.localPosition = new Vector3(2f, 2f, 2f);
    animated.transform.localRotation = Quaternion.Euler(30f, 0f, 0f);
    swivel.GuardSwivelValues();
    Assert.Multiple(() =>
    {
      Assert.That(animated.transform.localPosition, Is.EqualTo(swivel.startLocalPosition));
      Assert.That(animated.transform.localRotation, Is.EqualTo(swivel.startRotation));
    });

    // Guard with missing animatedTransform returns cleanly.
    swivel.animatedTransform = null!;
    Assert.DoesNotThrow(() => swivel.GuardSwivelValues());

    OnDestroyMethod.Invoke(swivel, null);
    Assert.That(SwivelComponent.Instances, Does.Not.Contain(swivel));
  }

  [Test]
  public void ComputeMotionDuration_HandlesMoveRotateAndFallbackModes()
  {
    var moveConfig = new SwivelCustomConfig
    {
      Mode = SwivelMode.Move,
      InterpolationSpeed = 0f, // normalizes to DefaultSpeed (10f)
      MovementOffset = new Vector3(10f, 0f, 0f)
    };

    var moveToTarget = SwivelComponent.ComputeMotionDuration(moveConfig, MotionState.ToTarget);
    var moveToStart = SwivelComponent.ComputeMotionDuration(moveConfig, MotionState.ToStart);
    Assert.Multiple(() =>
    {
      Assert.That(moveToTarget, Is.EqualTo(5f).Within(0.01f));
      Assert.That(moveToStart, Is.EqualTo(5f).Within(0.01f));
    });

    var rotateConfig = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      InterpolationSpeed = 10f,
      HingeAxes = HingeAxis.X | HingeAxis.Y | HingeAxis.Z,
      MaxEuler = new Vector3(90f, 0f, 0f)
    };

    var rotToTarget = SwivelComponent.ComputeMotionDuration(rotateConfig, MotionState.ToTarget);
    var rotToStart = SwivelComponent.ComputeMotionDuration(rotateConfig, MotionState.ToStart);
    Assert.Multiple(() =>
    {
      Assert.That(rotToTarget, Is.EqualTo(3f).Within(0.01f));
      Assert.That(rotToStart, Is.EqualTo(3f).Within(0.01f));
    });

    var windConfig = new SwivelCustomConfig { Mode = SwivelMode.TargetWind };
    Assert.That(SwivelComponent.ComputeMotionDuration(windConfig, MotionState.ToTarget), Is.EqualTo(0.01f));
  }

  [Test]
  public void Updates_Interpolation_Wind_Enemy_And_Callbacks_ExerciseAllModes()
  {
    var (_, swivel, animated, _) = CreateSwivelHierarchy();
    swivel.Request_NextMotionState();

    // Target helpers.
    swivel.SetMovementOffset(new Vector3(0f, 5f, 0f));
    swivel.MotionState = MotionState.ToTarget;
    Assert.That((Vector3)GetCurrentTargetPositionMethod.Invoke(swivel, null)!, Is.EqualTo(new Vector3(0f, 5f, 0f)));
    swivel.MotionState = MotionState.ToStart;
    Assert.That((Vector3)GetCurrentTargetPositionMethod.Invoke(swivel, null)!, Is.EqualTo(Vector3.zero));

    swivel.SetMode(SwivelMode.Rotate);
    swivel.SetHingeAxes(HingeAxis.X | HingeAxis.Y | HingeAxis.Z);
    swivel.xHingeDirection = SwivelComponent.HingeDirection.Backward;
    swivel.yHingeDirection = SwivelComponent.HingeDirection.Backward;
    swivel.zHingeDirection = SwivelComponent.HingeDirection.Backward;
    swivel.SetMaxEuler(new Vector3(30f, 45f, 60f));
    swivel.MotionState = MotionState.ToTarget;
    var rotTarget = (Quaternion)GetCurrentTargetRotationMethod.Invoke(swivel, null)!;
    Assert.That(Quaternion.Angle(rotTarget, Quaternion.identity), Is.GreaterThan(1f));

    swivel.MotionState = MotionState.ToStart;
    var rotReturnTarget = (Quaternion)GetCurrentTargetRotationMethod.Invoke(swivel, null)!;
    Assert.That(Quaternion.Angle(rotReturnTarget, swivel.startRotation), Is.LessThan(0.01f));

    swivel.SetMode(SwivelMode.Move);
    Assert.That((Quaternion)GetCurrentTargetRotationMethod.Invoke(swivel, null)!, Is.EqualTo(Quaternion.identity));

    // Rotate mode: AtTarget, AtStart, and Authoritative motion.
    swivel.SetMode(SwivelMode.Rotate);
    swivel.MotionState = MotionState.AtTarget;
    swivel.Update();
    swivel.MotionState = MotionState.AtStart;
    swivel.FixedUpdate();

    IsAuthoritativeField.SetValue(swivel, true);
    MotionStartTimeField.SetValue(swivel, 0.5);
    MotionDurationField.SetValue(swivel, 1.0f);
    swivel._motionFromLocalPos = Vector3.zero;
    swivel._motionToLocalPos = new Vector3(0f, 3f, 0f);
    swivel._motionFromLocalRot = Quaternion.identity;
    swivel._motionToLocalRot = Quaternion.Euler(0f, 90f, 0f);
    swivel.SwivelUpdate();

    // Move mode: Authoritative, AtTarget, AtStart.
    swivel.SetMode(SwivelMode.Move);
    swivel.SwivelUpdate();
    IsAuthoritativeField.SetValue(swivel, false);
    swivel.MotionState = MotionState.AtTarget;
    swivel.SwivelUpdate();
    swivel.MotionState = MotionState.AtStart;
    swivel.SwivelUpdate();

    // Wind targeting mode: null wind, tiny wind, and real wind direction with >180deg yaw clamp.
    swivel.SetMode(SwivelMode.TargetWind);
    Assert.That(swivel.CalculateTargetWindDirectionRotation(), Is.EqualTo(Quaternion.identity));

    var windGo = new GameObject("WindDir");
    swivel.windDirectionTransform = windGo.transform;
    windGo.transform.position = Vector3.zero;
    var unchanged = swivel.CalculateTargetWindDirectionRotation();
    Assert.That(unchanged, Is.EqualTo(animated.transform.localRotation));

    windGo.transform.position = new Vector3(-10f, 0f, -1f);
    swivel.SwivelUpdate();

#if DEBUG
    // TargetEnemy mode: null target, out-of-range target, valid target.
    swivel.SetMode(SwivelMode.TargetEnemy);
    swivel.SwivelUpdate();

    var enemyGo = new GameObject("Enemy");
    swivel.nearestTarget = enemyGo;
    enemyGo.transform.position = new Vector3(1f, 0f, 0f); // too close (<5f)
    swivel.SwivelUpdate();

    enemyGo.transform.position = new Vector3(15f, 0f, 0f); // within 5..50
    swivel.SwivelUpdate();
#endif

    // Unknown mode warns cleanly.
    swivel.SetMode((SwivelMode)999);
    Assert.DoesNotThrow(() => swivel.SwivelUpdate());

    // InterpolateAndMove fallback when animatedRigidbody is missing.
    AnimatedRigidbodyField.SetValue(swivel, null);
    swivel.SwivelUpdate(); // returns early due to missing rigidbody
    InterpolateAndMoveMethod.Invoke(swivel, new object[] { 0.5f, Vector3.zero, Vector3.up, Quaternion.identity, Quaternion.identity });
    Assert.That(animated.transform.localPosition, Is.EqualTo(new Vector3(0f, 0.5f, 0f)));

    // Power intensity levels, consumer updates, callbacks, interface properties, and motion state debounce.
    Assert.Multiple(() =>
    {
      Assert.That(SwivelComponent.GetPowerIntensityLevelFromLerp(10f), Is.EqualTo(PowerIntensityLevel.Low));
      Assert.That(SwivelComponent.GetPowerIntensityLevelFromLerp(35f), Is.EqualTo(PowerIntensityLevel.Medium));
      Assert.That(SwivelComponent.GetPowerIntensityLevelFromLerp(75f), Is.EqualTo(PowerIntensityLevel.High));
    });

    swivel.SetMode(SwivelMode.Move);
    swivel.SetMotionState(MotionState.ToTarget);
    Assert.That(swivel.swivelPowerConsumer!.IsDemanding, Is.True);
    swivel.SetMotionState(MotionState.AtTarget);
    Assert.That(swivel.swivelPowerConsumer.IsDemanding, Is.False);

    swivel.swivelPowerConsumer = null!;
    swivel.UpdatePowerConsumer();
    Assert.That(swivel.swivelPowerConsumer, Is.Not.Null);

    SwivelComponent.IsPoweredSwivel = false;
    swivel.UpdateBasePowerConsumption();
    swivel.UpdatePowerConsumer();
    swivel.ActivatePowerConsumer();
    swivel.DeactivatePowerConsumer();
    SwivelComponent.IsPoweredSwivel = true;

    var rotRet = 0;
    var rotTargetHit = 0;
    var moveRet = 0;
    var moveTargetHit = 0;
    swivel.onRotationReturned += () => rotRet++;
    swivel.onRotationReachedTarget += () => rotTargetHit++;
    swivel.onMovementReturned += () => moveRet++;
    swivel.onMovementReachedTarget += () => moveTargetHit++;
    swivel.SetRotationReturned();
    swivel.SetRotationReachedTarget();
    swivel.SetMoveReturned();
    swivel.SetMoveReachedTarget();

    swivel.SetTrackingRange(3f, 65f);
    swivel.SwivelPersistentId = 77;
    ISwivelConfig iface = swivel;
    iface.HingeAxes = HingeAxis.Y;
    iface.MaxEuler = new Vector3(10f, 20f, 30f);

    swivel._lastUpdateTime = 5f;
    swivel._lastUpdatedMotionTime = 4f;

    Assert.Multiple(() =>
    {
      Assert.That(rotRet, Is.EqualTo(1));
      Assert.That(rotTargetHit, Is.EqualTo(1));
      Assert.That(moveRet, Is.EqualTo(1));
      Assert.That(moveTargetHit, Is.EqualTo(1));
      Assert.That(swivel.MinTrackingRange, Is.EqualTo(3f));
      Assert.That(swivel.MaxTrackingRange, Is.EqualTo(65f));
      Assert.That(swivel.SwivelPersistentId, Is.EqualTo(77));
      Assert.That(swivel.HingeAxes, Is.EqualTo(HingeAxis.Y));
      Assert.That(iface.HingeAxes, Is.EqualTo(HingeAxis.Y));
      Assert.That(swivel.MaxEuler, Is.EqualTo(new Vector3(10f, 20f, 30f)));
      Assert.That(iface.MaxEuler, Is.EqualTo(new Vector3(10f, 20f, 30f)));
      Assert.That(swivel.MovementOffset, Is.EqualTo(new Vector3(0f, 5f, 0f)));
      Assert.That(swivel.CanUpdateMotionState(), Is.True);
    });
  }

  [Test]
  public void CustomStartPositionAndRotation_SurviveAwakeAndParentChangesAndUpdateRestPose()
  {
    var parent = new GameObject("VehicleParent");
    var root = new GameObject("SwivelCustomStartRoot");
    root.SetActive(false);

    var animated = new GameObject(SwivelComponent.AnimatedContainerName);
    animated.transform.SetParent(root.transform, false);
    var pieceContainer = new GameObject("piece_container");
    pieceContainer.transform.SetParent(animated.transform, false);

    // Pre-configure custom start pose before Awake activates.
    var swivel = root.AddComponent<SwivelComponent>();
    swivel.startLocalPosition = new Vector3(1.5f, 2f, -3f);
    swivel.startRotationEuler = new Vector3(10f, 90f, -15f);
    root.SetActive(true);

    var expectedStartRot = Quaternion.Euler(10f, 90f, -15f);
    Assert.Multiple(() =>
    {
      Assert.That(swivel.StartPosition, Is.EqualTo(new Vector3(1.5f, 2f, -3f)));
      Assert.That(swivel.StartEuler, Is.EqualTo(new Vector3(10f, 90f, -15f)));
      Assert.That(Quaternion.Angle(swivel.startRotation, expectedStartRot), Is.LessThan(0.01f));
    });

    // Regression: parenting to a vehicle must NOT wipe custom start position/rotation to zero/identity.
    root.transform.SetParent(parent.transform, false);
    swivel.OnTransformParentChanged();

    Assert.Multiple(() =>
    {
      Assert.That(swivel.startLocalPosition, Is.EqualTo(new Vector3(1.5f, 2f, -3f)));
      Assert.That(Quaternion.Angle(swivel.startRotation, expectedStartRot), Is.LessThan(0.01f));
      Assert.That(animated.transform.localPosition, Is.EqualTo(new Vector3(1.5f, 2f, -3f)));
      Assert.That(Quaternion.Angle(animated.transform.localRotation, expectedStartRot), Is.LessThan(0.01f));
    });

    // Editing StartPosition & StartEuler while resting at AtTarget immediately updates target rest pose.
    swivel.SetMode(SwivelMode.Move);
    swivel.SetMovementOffset(new Vector3(0f, 4f, 0f));
    swivel.currentMotionState = MotionState.AtTarget;
    swivel.StartPosition = new Vector3(2f, 1f, 0f);
    swivel.StartEuler = new Vector3(0f, 45f, 0f);

    Assert.Multiple(() =>
    {
      Assert.That(animated.transform.localPosition, Is.EqualTo(new Vector3(2f, 5f, 0f)));
      Assert.That(Quaternion.Angle(animated.transform.localRotation, Quaternion.Euler(0f, 45f, 0f)), Is.LessThan(0.01f));
    });

    // Rotate mode at AtTarget keeps custom StartPosition and applies StartEuler + hinge delta.
    swivel.SetMode(SwivelMode.Rotate);
    swivel.SetHingeAxes(HingeAxis.Y);
    swivel.SetMaxEuler(new Vector3(0f, 90f, 0f));
    swivel.ApplyRestPose();

    var expectedRotateAtTarget = Quaternion.Euler(0f, 45f, 0f) * Quaternion.Euler(0f, 90f, 0f);
    Assert.Multiple(() =>
    {
      Assert.That(animated.transform.localPosition, Is.EqualTo(new Vector3(2f, 1f, 0f)));
      Assert.That(Quaternion.Angle(animated.transform.localRotation, expectedRotateAtTarget), Is.LessThan(0.01f));
    });

    // Non-Move/Rotate mode at AtTarget falls back cleanly via GuardSwivelValues.
    swivel.SetMode(SwivelMode.TargetWind);
    Assert.DoesNotThrow(() => swivel.ApplyRestPose());
  }

  [Test]
  public void SwivelRotateUpdate_AuthoritativeParametricSweep_Unwinds270DegreesInReverseDirection()
  {
    var (_, swivel, animated, _) = CreateSwivelHierarchy(withExistingRigidbody: true);
    var rb = animated.GetComponent<Rigidbody>();

    swivel.SetMode(SwivelMode.Rotate);
    swivel.SetHingeAxes(HingeAxis.Y);
    swivel.SetStartPosition(new Vector3(1f, 2f, 3f));
    swivel.SetStartEuler(new Vector3(0f, 30f, 0f));
    swivel.SetMaxEuler(new Vector3(0f, 270f, 0f));

    // Authoritative return sweep: progress 1.0 -> 0.0 over 2 seconds.
    IsAuthoritativeField.SetValue(swivel, true);
    MotionStartTimeField.SetValue(swivel, 1.0);
    MotionDurationField.SetValue(swivel, 2.0f);
    swivel._motionFromProgress = 1f;
    swivel._motionToProgress = 0f;

    // At t = 0.25 (time = 1.5s), progress = 0.75 -> Start(30) + 202.5 = 232.5 deg (NOT shortest-arc shortcut!).
    _unity.Registry.TimeSeconds = 1.5f;
    swivel.SwivelRotateUpdate();
    _rbModule.SimulateStep();

    var bodyState = _rbModule.GetOrCreateState(rb);
    var expectedAtQuarter = Quaternion.Euler(0f, 30f, 0f) * Quaternion.Euler(0f, 270f * 0.75f, 0f);
    Assert.Multiple(() =>
    {
      Assert.That(swivel._motionLerp, Is.EqualTo(0.75f).Within(0.001f));
      Assert.That(bodyState.Position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
      Assert.That(Quaternion.Angle(bodyState.Rotation, expectedAtQuarter), Is.LessThan(0.05f));
    });

    // At t = 0.75 (time = 2.5s), progress = 0.25 -> Start(30) + 67.5 = 97.5 deg.
    _unity.Registry.TimeSeconds = 2.5f;
    swivel.SwivelRotateUpdate();
    _rbModule.SimulateStep();

    var expectedAtThreeQuarter = Quaternion.Euler(0f, 30f, 0f) * Quaternion.Euler(0f, 270f * 0.25f, 0f);
    Assert.Multiple(() =>
    {
      Assert.That(swivel._motionLerp, Is.EqualTo(0.25f).Within(0.001f));
      Assert.That(Quaternion.Angle(bodyState.Rotation, expectedAtThreeQuarter), Is.LessThan(0.05f));
    });
  }

  [Test]
  public void TriggerAndLoopProperties_And_OnValidate_NormalizeAndRoundTrip()
  {
    var (_, swivel, _, _) = CreateSwivelHierarchy();
    ISwivelConfig iface = swivel;

    iface.SwivelName = "  Portside Ramp  ";
    iface.ActivationTrigger = SwivelActivationTrigger.VehicleStationDock;
    iface.StationDockedState = SwivelStationDockedState.AtStart;
    iface.LoopMode = SwivelLoopMode.MaxLoops;
    iface.MaxLoops = 7;
    iface.LoopDelayMode = SwivelLoopDelayMode.Delayed;
    iface.LoopDelaySeconds = 4.5f;

    Assert.Multiple(() =>
    {
      Assert.That(swivel.SwivelName, Is.EqualTo("Portside Ramp"));
      Assert.That(swivel.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
      Assert.That(swivel.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtStart));
      Assert.That(swivel.LoopMode, Is.EqualTo(SwivelLoopMode.MaxLoops));
      Assert.That(swivel.MaxLoops, Is.EqualTo(7));
      Assert.That(swivel.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Delayed));
      Assert.That(swivel.LoopDelaySeconds, Is.EqualTo(4.5f));
    });

    // Invalid values normalize cleanly on OnValidate.
    swivel.maxLoops = -10;
    swivel.loopDelaySeconds = float.NaN;
    swivel.startLocalPosition = new Vector3(float.NaN, 1f, float.PositiveInfinity);
    swivel.startRotationEuler = new Vector3(float.NegativeInfinity, 20f, float.NaN);
    OnValidateMethod.Invoke(swivel, null);

    Assert.Multiple(() =>
    {
      Assert.That(swivel.MaxLoops, Is.EqualTo(SwivelLoopCore.DefaultMaxLoops));
      Assert.That(swivel.LoopDelaySeconds, Is.EqualTo(SwivelLoopCore.DefaultDelaySeconds));
      Assert.That(swivel.StartPosition, Is.EqualTo(new Vector3(0f, 1f, 0f)));
      Assert.That(swivel.StartEuler, Is.EqualTo(new Vector3(0f, 20f, 0f)));
    });
  }

  [Test]
  public void NewlyInstantiatedSwivelComponent_DefaultsMatchSwivelCustomConfig()
  {
    var (_, swivel, _, _) = CreateSwivelHierarchy();
    swivel.Start();
    var configDefaults = new SwivelCustomConfig();

    Assert.Multiple(() =>
    {
      Assert.That(swivel.Mode, Is.EqualTo(configDefaults.Mode));
      Assert.That(swivel.InterpolationSpeed, Is.EqualTo(configDefaults.InterpolationSpeed));
      Assert.That(swivel.HingeAxes, Is.EqualTo(configDefaults.HingeAxes));
      Assert.That(swivel.MaxEuler, Is.EqualTo(configDefaults.MaxEuler));
      Assert.That(swivel.MovementOffset, Is.EqualTo(configDefaults.MovementOffset));
      Assert.That(swivel.StartPosition, Is.EqualTo(configDefaults.StartPosition));
      Assert.That(swivel.StartEuler, Is.EqualTo(configDefaults.StartEuler));
      Assert.That(swivel.MinTrackingRange, Is.EqualTo(configDefaults.MinTrackingRange));
      Assert.That(swivel.MaxTrackingRange, Is.EqualTo(configDefaults.MaxTrackingRange));
      Assert.That(swivel.MotionState, Is.EqualTo(configDefaults.MotionState));
    });
  }
}
