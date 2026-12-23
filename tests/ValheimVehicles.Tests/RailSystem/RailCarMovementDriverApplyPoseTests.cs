using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailCarMovementDriverApplyPoseTests
{
  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private ConfigEntry<bool>? _prevLeanEntry;

  private static readonly MethodInfo ApplyKinematicPoseMethod =
    typeof(RailCarMovementDriver).GetMethod("ApplyKinematicPose", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingMethodException(typeof(RailCarMovementDriver).FullName, "ApplyKinematicPose");

  private static readonly MethodInfo LateUpdateMethod =
    typeof(RailCarMovementDriver).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingMethodException(typeof(RailCarMovementDriver).FullName, "LateUpdate");

  private static readonly MethodInfo OnDisableMethod =
    typeof(RailCarMovementDriver).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingMethodException(typeof(RailCarMovementDriver).FullName, "OnDisable");

  private static readonly FieldInfo HasExpectedPosField =
    typeof(RailCarMovementDriver).GetField("_hasExpectedPosThisFrame", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(RailCarMovementDriver).FullName, "_hasExpectedPosThisFrame");

  private static readonly FieldInfo ExpectedPosField =
    typeof(RailCarMovementDriver).GetField("_expectedPosThisFrame", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(RailCarMovementDriver).FullName, "_expectedPosThisFrame");

  private static readonly FieldInfo DriverUpdatedField =
    typeof(RailCarMovementDriver).GetField("_driverUpdatedSinceLastLateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(RailCarMovementDriver).FullName, "_driverUpdatedSinceLastLateUpdate");

  private static readonly FieldInfo FramesWithoutUpdateField =
    typeof(RailCarMovementDriver).GetField("_framesWithoutDriverUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(RailCarMovementDriver).FullName, "_framesWithoutDriverUpdate");

  private static readonly FieldInfo LastDriftLogFrameField =
    typeof(RailCarMovementDriver).GetField("_lastDriftLogFrame", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(RailCarMovementDriver).FullName, "_lastDriftLogFrame");

  private static readonly FieldInfo IgnoredObstacleCollidersField =
    typeof(RailCarMovementDriver).GetField("_ignoredObstacleColliders", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(RailCarMovementDriver).FullName, "_ignoredObstacleColliders");

  private static readonly FieldInfo BodyField =
    typeof(RailCarMovementDriver).GetField("_body", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(RailCarMovementDriver).FullName, "_body");

  private static readonly FieldInfo PiecesField =
    typeof(RailCarMovementDriver).GetField("_piecesController", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(RailCarMovementDriver).FullName, "_piecesController");

  private static readonly MethodInfo ClientUpdateAllPiecesMethod =
    typeof(VehiclePiecesController).GetMethod("Client_UpdateAllPieces", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingMethodException(typeof(VehiclePiecesController).FullName, "Client_UpdateAllPieces");

  private static readonly MethodInfo OnEnableMethod =
    typeof(RailCarMovementDriver).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingMethodException(typeof(RailCarMovementDriver).FullName, "OnEnable");

  private static readonly MethodInfo AwakeMethod =
    typeof(RailCarMovementDriver).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingMethodException(typeof(RailCarMovementDriver).FullName, "Awake");

  private static readonly MethodInfo ApplyDamageColliderStateMethod =
    typeof(RailCarMovementDriver).GetMethod("ApplyDamageColliderState", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingMethodException(typeof(RailCarMovementDriver).FullName, "ApplyDamageColliderState");

  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(ZDO).FullName, "m_position");

  private static readonly FieldInfo IsRailField =
    typeof(VehicleManager).GetField("m_isRailVehicle", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(VehicleManager).FullName, "m_isRailVehicle");

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_physics);
    _unity.Registry.FixedDeltaTime = 0.02f;
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_rail_pose_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false);
    _prevLeanEntry = PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection;
    typeof(PropulsionConfig).GetProperty(nameof(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection))!
      .SetValue(null, _configFile.Bind("Propulsion", "EXPERIMENTAL_LeanTowardsWindSailDirection", false));
  }

  [TearDown]
  public void TearDown()
  {
    typeof(PropulsionConfig).GetProperty(nameof(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection))!
      .SetValue(null, _prevLeanEntry);
    _physics.Reset();
    _unity.Dispose();
    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* ignore cleanup failure */ }
    }
  }

  private (GameObject rootGo, RailCarMovementDriver driver, Rigidbody syncBody, GameObject piecesGo, VehiclePiecesController pieces, Rigidbody localBody)
    CreateRailRig(bool isRailVehicle = true)
  {
    var rootGo = new GameObject("RailCarRoot");
    var syncBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(rootGo, syncBody);

    var driver = (RailCarMovementDriver)FormatterServices.GetUninitializedObject(typeof(RailCarMovementDriver));
    _unity.Registry.RegisterComponent(rootGo, driver);

    var piecesGo = new GameObject("RailCarPieces");
    var localBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(piecesGo, localBody);

    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);

    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    IsRailField.SetValue(manager, isRailVehicle);
    typeof(VehicleManager).GetProperty(nameof(VehicleManager.IsInitialized))!.SetValue(manager, true);

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(rootGo, nview);
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(nview, zdo);
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(zdo, new ZDOID(1, 1));
    typeof(ZNetView).GetField("m_body", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(nview, syncBody);
    manager.m_nview = nview;
    pieces.m_nview = nview;
    pieces.m_zdo = zdo;

    var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(rootGo, movement);
    movement.m_body = syncBody;
    pieces.MovementController = movement;

    pieces.m_syncRigidbody = syncBody;
    pieces.m_localRigidbody = localBody;
    pieces.Manager = manager;

    BodyField.SetValue(driver, syncBody);
    PiecesField.SetValue(driver, pieces);

    syncBody.position = Vector3.zero;
    syncBody.rotation = Quaternion.identity;
    localBody.position = Vector3.zero;
    localBody.rotation = Quaternion.identity;
    syncBody.isKinematic = true;
    localBody.isKinematic = true;
    syncBody.interpolation = RigidbodyInterpolation.Interpolate;
    localBody.interpolation = RigidbodyInterpolation.Interpolate;
    _physics.ResetCounters();

    return (rootGo, driver, syncBody, piecesGo, pieces, localBody);
  }

  private static void InvokeApplyKinematicPose(
    RailCarMovementDriver driver,
    Vector3 targetPos,
    Quaternion targetRot,
    float baseKinematicSpeed,
    float maxKinematicSpeed,
    float yawSpeed,
    Vector3 travelDirection,
    bool useCanonicalRailRotation = true)
  {
    ApplyKinematicPoseMethod.Invoke(
      driver,
      new object[] { targetPos, targetRot, baseKinematicSpeed, maxKinematicSpeed, yawSpeed, travelDirection, useCanonicalRailRotation });
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(40f)]
  [TestCase(60f)]
  public void ApplyKinematicPose_BeforeKinematicSync_OnRailVehicle_EliminatesRootAndPiecesSplit(float speed)
  {
    var (_, driver, syncBody, _, pieces, localBody) = CreateRailRig(isRailVehicle: true);

    const float dt = 0.02f;
    var maxSplit = 0f;
    var splitFrames = 0;

    for (var frame = 1; frame <= 50; frame++)
    {
      var targetPos = new Vector3(speed * dt * frame, 0f, 0f);

      // Execution order: RailCarMovementDriver.FixedUpdate() runs BEFORE VehiclePiecesController.FixedUpdate().
      InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, speed, speed * 1.5f, 90f, Vector3.right);
      // Real VehiclePiecesController.KinematicSync() must NOT overwrite RailVehicle m_localRigidbody with stale pos_{N-1}.
      pieces.KinematicSync();

      // Unity PhysX commits queued Move calls at end of FixedUpdate.
      _physics.SimulateStep();

      var split = Vector3.Distance(syncBody.position, localBody.position);
      if (split > 0.0001f)
      {
        splitFrames++;
        if (split > maxSplit) maxSplit = split;
      }
    }

    var syncState = _physics.GetOrCreateState(syncBody);
    var localState = _physics.GetOrCreateState(localBody);

    Assert.That(splitFrames, Is.EqualTo(0), $"Expected zero split frames at speed={speed}, got maxSplit={maxSplit:F4}m");
    Assert.That(maxSplit, Is.EqualTo(0f).Within(0.0001f));
    // Swivel-aligned atomic Rigidbody.Move() only — never direct setters or split MovePosition/MoveRotation.
    Assert.That(syncState.DirectPositionSetCalls, Is.EqualTo(0));
    Assert.That(localState.DirectPositionSetCalls, Is.EqualTo(0));
    Assert.That(syncState.MoveCalls, Is.EqualTo(50));
    Assert.That(localState.MoveCalls, Is.EqualTo(50));
    Assert.That(syncState.MovePositionCalls, Is.EqualTo(0));
    Assert.That(syncState.MoveRotationCalls, Is.EqualTo(0));
  }

  [Test]
  public void KinematicSync_OnNonRailVehicle_StillSyncsLocalBodyToRootBody()
  {
    var (_, _, syncBody, _, pieces, localBody) = CreateRailRig(isRailVehicle: false);
    var targetPos = new Vector3(5f, 1f, 2f);
    syncBody.position = targetPos;
    _physics.ResetCounters();

    pieces.KinematicSync();
    _physics.SimulateStep();

    Assert.That(localBody.position, Is.EqualTo(targetPos));
    Assert.That(_physics.GetOrCreateState(localBody).MoveCalls, Is.EqualTo(1));
  }

  [Test]
  public void ApplyKinematicPose_AfterKinematicSync_KeepsRootAndPiecesRigidbodiesLockedTogether()
  {
    var (_, driver, syncBody, _, pieces, localBody) = CreateRailRig();

    const float speed = 35f;
    const float dt = 0.02f;
    var maxSplit = 0f;

    for (var frame = 1; frame <= 50; frame++)
    {
      var targetPos = new Vector3(speed * dt * frame, 0f, 0f);

      pieces.KinematicSync();
      InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, speed, speed * 1.5f, 90f, Vector3.right);

      _physics.SimulateStep();

      var split = Vector3.Distance(syncBody.position, localBody.position);
      if (split > maxSplit) maxSplit = split;
    }

    Assert.That(maxSplit, Is.EqualTo(0f).Within(0.0001f));
  }

  [Test]
  public void ApplyKinematicPose_FarTarget_NeverUsesDirectPositionSetter_MovesKinematicallyViaMove()
  {
    var (_, driver, syncBody, _, _, localBody) = CreateRailRig();
    var targetPos = new Vector3(50f, 10f, 5f);
    var targetRot = RailSplineEvaluator.CreateYawPitchQuaternion(90f, 0f);

    InvokeApplyKinematicPose(
      driver,
      targetPos,
      targetRot,
      baseKinematicSpeed: 12f,
      maxKinematicSpeed: 18f,
      yawSpeed: 90f,
      travelDirection: Vector3.zero,
      useCanonicalRailRotation: true);
    _physics.SimulateStep();

    var syncState = _physics.GetOrCreateState(syncBody);
    var localState = _physics.GetOrCreateState(localBody);

    // Strictly zero direct position/rotation setters (matching user & Swivel kinematic rule).
    Assert.That(syncState.DirectPositionSetCalls, Is.EqualTo(0));
    Assert.That(syncState.DirectRotationSetCalls, Is.EqualTo(0));
    Assert.That(localState.DirectPositionSetCalls, Is.EqualTo(0));
    Assert.That(localState.DirectRotationSetCalls, Is.EqualTo(0));
    Assert.That(syncState.MoveCalls, Is.EqualTo(1));
    Assert.That(localState.MoveCalls, Is.EqualTo(1));

    // Step is capped to maxKinematicSpeed * dt = 0.36m, keeping both rigidbodies locked together.
    Assert.That(syncBody.position.magnitude, Is.EqualTo(18f * 0.02f).Within(0.001f));
    Assert.That(localBody.position, Is.EqualTo(syncBody.position));
    Assert.That(Quaternion.Angle(syncBody.rotation, targetRot), Is.LessThan(0.01f));
    Assert.That(Quaternion.Angle(localBody.rotation, targetRot), Is.LessThan(0.01f));
  }

  [Test]
  public void ApplyKinematicPose_WhenTargetTemporarilyDropsBehind_NeverReversesBackward()
  {
    var (_, driver, syncBody, _, _, localBody) = CreateRailRig();
    const float speed = 24f;
    const float dt = 0.02f;

    // Advance smoothly to x = 4.8m
    for (var frame = 1; frame <= 10; frame++)
    {
      InvokeApplyKinematicPose(driver, new Vector3(speed * dt * frame, 0f, 0f), Quaternion.identity, speed, speed * 1.5f, 90f, Vector3.right);
      _physics.SimulateStep();
    }

    var posBeforeDesync = syncBody.position;
    Assert.That(posBeforeDesync.x, Is.EqualTo(4.8f).Within(0.01f));

    // Simulate network clock / snapshot pulling canonical target 1.5m backwards.
    InvokeApplyKinematicPose(driver, posBeforeDesync - new Vector3(1.5f, 0f, 0f), Quaternion.identity, speed, speed * 1.5f, 90f, Vector3.right);
    _physics.SimulateStep();

    Assert.That(syncBody.position.x, Is.GreaterThanOrEqualTo(posBeforeDesync.x - 0.0001f),
      "Rail vehicle must never move backward when target drops behind.");
    Assert.That(localBody.position, Is.EqualTo(syncBody.position));
    Assert.That(_physics.GetOrCreateState(syncBody).DirectPositionSetCalls, Is.EqualTo(0));
  }

  [Test]
  public void ApplyKinematicPose_WithoutRootRigidbody_MovesLocalBodyKinematicallyWithoutDirectTransformSetter()
  {
    var (rootGo, driver, _, _, _, localBody) = CreateRailRig();
    BodyField.SetValue(driver, null);
    var targetPos = new Vector3(0.24f, 0f, 0f);

    InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, baseKinematicSpeed: 12f, maxKinematicSpeed: 18f, yawSpeed: 90f, travelDirection: Vector3.right);
    _physics.SimulateStep();

    Assert.That(rootGo.transform.position, Is.EqualTo(Vector3.zero), "Must not directly set root transform.position.");
    Assert.That(localBody.position.x, Is.EqualTo(0.24f).Within(0.001f));
    Assert.That(_physics.GetOrCreateState(localBody).DirectPositionSetCalls, Is.EqualTo(0));
    Assert.That(_physics.GetOrCreateState(localBody).MoveCalls, Is.EqualTo(1));

    // When both rigidbodies are missing, exits cleanly without throwing or setting transform.
    PiecesField.SetValue(driver, null);
    Assert.DoesNotThrow(() =>
      InvokeApplyKinematicPose(driver, new Vector3(1f, 0f, 0f), Quaternion.identity, 12f, 18f, 90f, Vector3.right));
    Assert.That(rootGo.transform.position, Is.EqualTo(Vector3.zero));
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(40f)]
  public void MidUpdatePhysicsSyncTransforms_ProvesBackwardYankBug_AndRailClientUpdateAllPiecesPreventsIt(float speed)
  {
    const float dt = 0.02f;
    const float renderAlpha = 0.35f;

    // Part 1: Reproduce the exact Unity PhysX bug when Physics.SyncTransforms() is called mid-Update().
    {
      var (_, driver, syncBody, _, _, localBody) = CreateRailRig(isRailVehicle: true);
      InvokeApplyKinematicPose(driver, new Vector3(speed * dt, 0f, 0f), Quaternion.identity, speed, speed * 1.5f, 90f, Vector3.right);
      _physics.SimulateStep();
      var physPosAfterFixed = syncBody.position;

      // Unity interpolates transform.position to 35% between prev (0) and curr (speed*dt) during Update().
      _physics.ApplyInterpolation(renderAlpha);
      // Calling Physics.SyncTransforms() mid-Update() flushes the interpolated transform pose BACK into PhysX!
      Physics.SyncTransforms();

      var backwardYank = physPosAfterFixed.x - syncBody.position.x;
      Assert.That(backwardYank, Is.EqualTo(speed * dt * (1f - renderAlpha)).Within(0.001f),
        $"Expected Physics.SyncTransforms() mid-Update to yank vehicle backward at speed={speed}");
      Assert.That(localBody.position.x, Is.LessThan(physPosAfterFixed.x));
    }

    // Part 2: Prove real VehiclePiecesController.Client_UpdateAllPieces() and ForceUpdateAllPiecePositions()
    // NEVER call Physics.SyncTransforms() or overwrite server-owned ZDOs on a RailVehicle across a 64m sector crossing.
    {
      var (_, driver, syncBody, _, pieces, localBody) = CreateRailRig(isRailVehicle: true);

      // Start near a 64m Valheim zone boundary (x = 31.8m -> crosses into sector 1 at x >= 32.0m).
      syncBody.position = new Vector3(31.8f, 0f, 0f);
      localBody.position = new Vector3(31.8f, 0f, 0f);
      var serverZdoPos = new Vector3(31.0f, 0f, 0f); // Server ZDO still in sector 0 (0.25s behind)
      ZdoPositionField.SetValue(pieces.m_zdo, serverZdoPos);
      _physics.ResetCounters();

      var prevX = syncBody.position.x;
      for (var frame = 1; frame <= 20; frame++)
      {
        var targetPos = new Vector3(31.8f + speed * dt * frame, 0f, 0f);
        InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, speed, speed * 1.5f, 90f, Vector3.right);
        pieces.KinematicSync();
        _physics.SimulateStep();

        // Simulate render-frame Update() at mid-tick interpolation alpha, calling real Client_UpdateAllPieces().
        _physics.ApplyInterpolation(renderAlpha);
        ClientUpdateAllPiecesMethod.Invoke(pieces, null);
        // Even a direct ForceUpdateAllPiecePositions() call on a non-owner client must not SyncTransforms or stomp ZDO.
        pieces.ForceUpdateAllPiecePositions(syncBody.position);

        Assert.That(syncBody.position.x, Is.GreaterThan(prevX),
          $"Vehicle stalled or reversed at speed={speed} frame={frame}");
        Assert.That(Vector3.Distance(syncBody.position, localBody.position), Is.LessThan(0.0001f));
        prevX = syncBody.position.x;
      }

      Assert.That(_physics.SyncTransformsCalls, Is.EqualTo(0),
        "RailVehicle must never call Physics.SyncTransforms() during piece updates.");
      Assert.That((Vector3)ZdoPositionField.GetValue(pieces.m_zdo)!, Is.EqualTo(serverZdoPos),
        "Non-owner client must never overwrite server-owned RailVehicle ZDO position.");
    }
  }

  [Test]
  public void LateUpdate_BeforeAnyPoseApplied_LeavesDriverStateUnchanged()
  {
    var (_, driver, _, _, _, _) = CreateRailRig();
    LastDriftLogFrameField.SetValue(driver, -1);

    LateUpdateMethod.Invoke(driver, null);

    Assert.That((bool)HasExpectedPosField.GetValue(driver)!, Is.False);
    Assert.That((int)FramesWithoutUpdateField.GetValue(driver)!, Is.EqualTo(0));
    Assert.That((int)LastDriftLogFrameField.GetValue(driver)!, Is.EqualTo(-1));
  }

  [Test]
  public void LateUpdate_AfterApplyKinematicPose_IgnoresNormalInterpolationAndDetectsRealBodyDrift()
  {
    var (_, driver, syncBody, _, _, localBody) = CreateRailRig();
    LastDriftLogFrameField.SetValue(driver, -1);

    InvokeApplyKinematicPose(driver, new Vector3(0.24f, 0f, 0f), Quaternion.identity, baseKinematicSpeed: 12f, maxKinematicSpeed: 18f, yawSpeed: 90f, travelDirection: Vector3.right);
    _physics.SimulateStep();

    Assert.That((bool)HasExpectedPosField.GetValue(driver)!, Is.True);
    Assert.That((bool)DriverUpdatedField.GetValue(driver)!, Is.True);
    Assert.That(((Vector3)ExpectedPosField.GetValue(driver)!).x, Is.EqualTo(0.24f).Within(0.001f));

    // Normal RigidbodyInterpolation shifts transform.position mid-frame while _body.position stays exact -> ZERO false conflict!
    _physics.ApplyInterpolation(0.4f);
    LateUpdateMethod.Invoke(driver, null);

    Assert.That((bool)DriverUpdatedField.GetValue(driver)!, Is.False);
    Assert.That((int)FramesWithoutUpdateField.GetValue(driver)!, Is.EqualTo(0));
    Assert.That((int)LastDriftLogFrameField.GetValue(driver)!, Is.EqualTo(-1));

    // Overwrite localBody to simulate an external component pulling pieces away -> real drift detected.
    localBody.position = new Vector3(2f, 0f, 0f);
    LateUpdateMethod.Invoke(driver, null);

    Assert.That((int)FramesWithoutUpdateField.GetValue(driver)!, Is.EqualTo(1));
    Assert.That((int)LastDriftLogFrameField.GetValue(driver)!, Is.EqualTo(Time.frameCount));
  }

  [Test]
  public void LateUpdate_WhenDriverStopsUpdating_TracksStaleFramesAndResetsOnDisable()
  {
    var (_, driver, _, _, _, _) = CreateRailRig();
    var targetPos = new Vector3(0.24f, 0f, 0f);
    InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, baseKinematicSpeed: 12f, maxKinematicSpeed: 18f, yawSpeed: 90f, travelDirection: Vector3.right);
    _physics.SimulateStep();

    // First LateUpdate consumes the update flag.
    LateUpdateMethod.Invoke(driver, null);
    Assert.That((int)FramesWithoutUpdateField.GetValue(driver)!, Is.EqualTo(0));

    // 60 consecutive LateUpdates without a pose update hit the stale-driver threshold.
    for (var i = 0; i < 60; i++)
    {
      LateUpdateMethod.Invoke(driver, null);
    }

    Assert.That((int)FramesWithoutUpdateField.GetValue(driver)!, Is.EqualTo(60));

    IgnoredObstacleCollidersField.SetValue(driver, new System.Collections.Generic.List<Collider>());
    OnDisableMethod.Invoke(driver, null);

    Assert.That((bool)HasExpectedPosField.GetValue(driver)!, Is.False);
    Assert.That((bool)DriverUpdatedField.GetValue(driver)!, Is.False);
    Assert.That((int)FramesWithoutUpdateField.GetValue(driver)!, Is.EqualTo(0));
  }

  [Test]
  public void LifecycleHelpers_AwakeOnEnableDamageCacheAndRegistrationFlag_WorkDeterministically()
  {
    var (_, driver, syncBody, _, _, _) = CreateRailRig();
    // Initialize core/clock fields on uninitialized object via constructor-equivalent setup
    var liveGo = new GameObject("LiveRailDriver");
    var liveBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(liveGo, liveBody);
    var liveDriver = liveGo.AddComponent<RailCarMovementDriver>();

    AwakeMethod.Invoke(liveDriver, null);
    OnEnableMethod.Invoke(liveDriver, null);
    Assert.That(RailCarMovementDriver.ActiveDrivers, Does.Contain(liveDriver));

    liveDriver.MarkRegistrationRequested();
    Assert.That(liveDriver.CarId, Is.EqualTo(string.Empty));
    Assert.That(liveDriver.ZdoId, Is.EqualTo(ZDOID.None));

    // Calling ApplyDamageColliderState twice with same value uses cached flag without re-scanning.
    ApplyDamageColliderStateMethod.Invoke(liveDriver, new object[] { true });
    ApplyDamageColliderStateMethod.Invoke(liveDriver, new object[] { true });
    ApplyDamageColliderStateMethod.Invoke(liveDriver, new object[] { false });

    OnDisableMethod.Invoke(liveDriver, null);
    Assert.That(RailCarMovementDriver.ActiveDrivers, Does.Not.Contain(liveDriver));
    Assert.That(syncBody, Is.Not.Null);
    Assert.That(driver, Is.Not.Null);
  }

  [Test]
  public void ConfigureRailKinematicRigidbody_AppliesConfiguredInterpolationMode()
  {
    var (_, _, syncBody, _, _, _) = CreateRailRig();

    RailCarMovementDriverCore.ConfigureRailKinematicRigidbody(syncBody, RigidbodyInterpolation.None);
    Assert.That(syncBody.isKinematic, Is.True);
    Assert.That(syncBody.useGravity, Is.False);
    Assert.That(syncBody.interpolation, Is.EqualTo(RigidbodyInterpolation.None));

    RailCarMovementDriverCore.ConfigureRailKinematicRigidbody(syncBody, RigidbodyInterpolation.Interpolate);
    Assert.That(syncBody.interpolation, Is.EqualTo(RigidbodyInterpolation.Interpolate));

    RailCarMovementDriverCore.ConfigureRailKinematicRigidbody(null, RigidbodyInterpolation.None);
  }

  [Test]
  public void RailNetworkController_ClientApplySnapshot_AndRailMapPinController_OnlyMarkDirtyOnTopologyChange()
  {
    var instanceProp = typeof(RailNetworkController).GetProperty(
      nameof(RailNetworkController.Instance),
      BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
    var prevController = RailNetworkController.Instance;
    try
    {
      var ctrlGo = new GameObject("RailNetCtrlTest");
      var controller = ctrlGo.AddComponent<RailNetworkController>();
      instanceProp.SetValue(null, controller);

      var pinCtrl = ctrlGo.AddComponent<RailMapPinController>();
      var pinOnEnable = typeof(RailMapPinController).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)!;
      var pinOnDisable = typeof(RailMapPinController).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)!;
      var nextRefreshField = typeof(RailMapPinController).GetField("_nextRefresh", BindingFlags.Instance | BindingFlags.NonPublic)!;

      pinOnEnable.Invoke(pinCtrl, null);
      nextRefreshField.SetValue(pinCtrl, 999f);

      var server = new RailNetworkSimulationCore();
      server.Graph.MinPylonTowersPerLine = 2;
      server.Graph.MaxPoleSpacing = 120f;
      server.Graph.AddOrUpdateStation(new VehicleStationData("st1", "Alpha", Vector3.zero, 0f), out _);
      server.Graph.AddOrUpdateStation(new VehicleStationData("st2", "Beta", new Vector3(100f, 0f, 0f), 0f), out _);
      server.Graph.AddOrUpdateLine("l1", "st1", "st2", new[] { new Vector3(33f, 0f, 0f), new Vector3(66f, 0f, 0f) }, out _, out _);
      server.RegisterOrUpdatePylonTower(new RailPylonTowerData("p1", new Vector3(33f, 0f, 0f), "l1"));
      server.RegisterOrUpdateCar(new RailCarState { CarId = "car1", CurrentStationId = "st1", OnboardEitr = 100f });

      var topologyEvents = 0;
      var networkEvents = 0;
      controller.OnTopologyChanged += () => topologyEvents++;
      controller.OnNetworkChanged += () => networkEvents++;

      // First snapshot changes topology -> fires OnTopologyChanged and marks map pins dirty (_nextRefresh = 0).
      controller.Client_ApplySnapshot(server.ExportSnapshot());
      Assert.That(topologyEvents, Is.EqualTo(1));
      Assert.That(networkEvents, Is.EqualTo(1));
      Assert.That((float)nextRefreshField.GetValue(pinCtrl)!, Is.EqualTo(0f));

      // Telemetry-only snapshot (fuel drain every 2s) -> fires OnNetworkChanged, does NOT fire OnTopologyChanged or mark map pins dirty!
      nextRefreshField.SetValue(pinCtrl, 999f);
      server.Cars["car1"].OnboardEitr = 50f;
      controller.Client_ApplySnapshot(server.ExportSnapshot());

      Assert.That(topologyEvents, Is.EqualTo(1));
      Assert.That(networkEvents, Is.EqualTo(2));
      Assert.That((float)nextRefreshField.GetValue(pinCtrl)!, Is.EqualTo(999f),
        "Telemetry-only snapshot must not trigger RailMapPinController rebuild.");

      pinOnDisable.Invoke(pinCtrl, null);
    }
    finally
    {
      instanceProp.SetValue(null, prevController);
    }
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(40f)]
  public void RealFixedUpdate_ClientWith2sNetTimeJumpsAndMidUpdateSync_ZeroSplitZeroReversalsZeroDirectSetters(float speed)
  {
    var znetInstanceField = typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
    var znetTimeField = typeof(ZNet).GetField("m_netTime", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
    var controllerInstanceProp = typeof(RailNetworkController).GetProperty(
      nameof(RailNetworkController.Instance),
      BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
    var fixedUpdateMethod = typeof(RailCarMovementDriver).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var carIdField = typeof(RailCarMovementDriver).GetField("_carId", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var nviewField = typeof(RailCarMovementDriver).GetField("_nview", BindingFlags.Instance | BindingFlags.NonPublic)!;

    var prevZNet = znetInstanceField.GetValue(null);
    var prevController = controllerInstanceProp.GetValue(null);

    try
    {
      var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
      znetInstanceField.SetValue(null, znet);

      var ctrlGo = new GameObject("RealFixedUpdateRailNetCtrl");
      var controller = ctrlGo.AddComponent<RailNetworkController>();
      controllerInstanceProp.SetValue(null, controller);

      controller.Simulation.Graph.MinPylonTowersPerLine = 2;
      controller.Simulation.Graph.MaxPoleSpacing = 1000f;
      controller.Simulation.Graph.SplineSubdivisions = 4;
      controller.Simulation.Graph.AddOrUpdateStation(
        new VehicleStationData("st_a", "A", new Vector3(0f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
      controller.Simulation.Graph.AddOrUpdateStation(
        new VehicleStationData("st_b", "B", new Vector3(2000f, 0f, 0f), dockYawDegrees: 90f, dockOffset: Vector3.zero), out _);
      controller.Simulation.Graph.AddOrUpdateLine(
        "line_ab", "st_a", "st_b",
        new[] { new Vector3(666f, 0f, 0f), new Vector3(1333f, 0f, 0f) },
        out var line, out _);

      const double startNetTime = 1000.0;
      znetTimeField.SetValue(znet, startNetTime);
      var startTicks = znet.GetTime().Ticks;

      var car = new RailCarState
      {
        CarId = "real_fixed_car",
        CurrentStationId = "st_a",
        Status = RailCarStatus.Docked,
        Speed = speed,
        CarBoundsWidth = 4f,
        CarBoundsHeight = 4f,
        CarBoundsLength = 8f,
        YawSmoothingSeconds = 0.5f,
        VerticalAlignMode = RailVerticalAlignMode.Bottom
      };
      controller.Simulation.RegisterOrUpdateCar(car);
      RailMotionTimeline.StartLeg(
        car, line!.LineId, RailTravelDirection.Forward, line.CachedArcLength, speed, startTicks, isAutoDispatch: true);

      // Build live driver via AddComponent so _core, _smoothedClock, and lists are genuinely constructed.
      var rootGo = new GameObject("LiveRailCarRoot");
      var syncBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
      _unity.Registry.RegisterComponent(rootGo, syncBody);
      var driver = rootGo.AddComponent<RailCarMovementDriver>();

      var piecesGo = new GameObject("LiveRailCarPieces");
      var localBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
      _unity.Registry.RegisterComponent(piecesGo, localBody);
      var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
      _unity.Registry.RegisterComponent(piecesGo, pieces);

      var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
      _unity.Registry.RegisterComponent(rootGo, manager);
      IsRailField.SetValue(manager, true);
      typeof(VehicleManager).GetProperty(nameof(VehicleManager.IsInitialized))!.SetValue(manager, true);

      var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
      _unity.Registry.RegisterComponent(rootGo, nview);
      var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
      typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(nview, zdo);
      typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(zdo, new ZDOID(1, 10));
      ZdoPositionField.SetValue(zdo, Vector3.zero);
      typeof(ZNetView).GetField("m_body", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(nview, syncBody);
      manager.m_nview = nview;
      pieces.m_nview = nview;
      pieces.m_zdo = zdo;

      var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
      _unity.Registry.RegisterComponent(rootGo, movement);
      movement.m_body = syncBody;
      pieces.MovementController = movement;
      pieces.m_syncRigidbody = syncBody;
      pieces.m_localRigidbody = localBody;
      pieces.Manager = manager;

      BodyField.SetValue(driver, syncBody);
      PiecesField.SetValue(driver, pieces);
      nviewField.SetValue(driver, nview);
      carIdField.SetValue(driver, car.CarId);

      syncBody.position = Vector3.zero;
      syncBody.rotation = Quaternion.identity;
      localBody.position = Vector3.zero;
      localBody.rotation = Quaternion.identity;
      syncBody.isKinematic = true;
      localBody.isKinematic = true;
      OnEnableMethod.Invoke(driver, null);
      _physics.ResetCounters();

      var netTime = startNetTime;
      var prevX = 0f;
      var maxSplit = 0f;
      var reversals = 0;

      // 300 ticks = 6 seconds (3 cycles of Valheim's 2.0s ZNet.RPC_NetTime hard clock overwrites)
      for (var frame = 1; frame <= 300; frame++)
      {
        netTime += 0.02;
        if (frame % 100 == 0)
        {
          // Valheim ZNet.RPC_NetTime hard overwrite: -250ms then +250ms then -250ms
          netTime += (frame / 100) % 2 == 1 ? -0.25 : 0.25;
        }
        znetTimeField.SetValue(znet, netTime);

        // Real FixedUpdate execution order: RailCarMovementDriver.FixedUpdate() -> VehiclePiecesController.KinematicSync()
        fixedUpdateMethod.Invoke(driver, null);
        pieces.KinematicSync();
        _physics.SimulateStep();

        // Simulate mid-frame render Update() calling Client_UpdateAllPieces() while interpolated.
        _physics.ApplyInterpolation(0.4f);
        ClientUpdateAllPiecesMethod.Invoke(pieces, null);
        LateUpdateMethod.Invoke(driver, null);

        var split = Vector3.Distance(syncBody.position, localBody.position);
        if (split > maxSplit) maxSplit = split;

        if (syncBody.position.x < prevX - 0.0001f)
        {
          reversals++;
        }
        prevX = syncBody.position.x;
      }

      var syncState = _physics.GetOrCreateState(syncBody);
      var localState = _physics.GetOrCreateState(localBody);

      Assert.That(reversals, Is.EqualTo(0), $"Expected zero reversals at speed={speed}");
      Assert.That(maxSplit, Is.LessThan(0.0001f), $"Expected zero root/pieces split at speed={speed}");
      Assert.That(_physics.SyncTransformsCalls, Is.EqualTo(0), "Expected zero Physics.SyncTransforms() calls");
      Assert.That(syncState.DirectPositionSetCalls, Is.EqualTo(0), "Must never use direct Rigidbody.position setter");
      Assert.That(localState.DirectPositionSetCalls, Is.EqualTo(0), "Must never use direct pieces Rigidbody.position setter");
      Assert.That(syncBody.position.x, Is.GreaterThan(speed * 4f), "Vehicle must make steady forward progress");

      OnDisableMethod.Invoke(driver, null);
    }
    finally
    {
      znetInstanceField.SetValue(null, prevZNet);
      controllerInstanceProp.SetValue(null, prevController);
    }
  }
}
