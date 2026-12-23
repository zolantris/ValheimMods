using System;
using System.Reflection;
using System.Runtime.Serialization;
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
  }

  [TearDown]
  public void TearDown()
  {
    _physics.Reset();
    _unity.Dispose();
  }

  private (GameObject rootGo, RailCarMovementDriver driver, Rigidbody syncBody, GameObject piecesGo, VehiclePiecesController pieces, Rigidbody localBody)
    CreateRailRig()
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
    IsRailField.SetValue(manager, true);

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(rootGo, nview);
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(nview, zdo);
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(zdo, new ZDOID(1, 1));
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

    return (rootGo, driver, syncBody, piecesGo, pieces, localBody);
  }

  private static void InvokeApplyKinematicPose(
    RailCarMovementDriver driver,
    Vector3 targetPos,
    Quaternion targetRot,
    float maxKinematicSpeed,
    float yawSpeed,
    bool allowSnapResync = true,
    bool useCanonicalRailRotation = true)
  {
    ApplyKinematicPoseMethod.Invoke(
      driver,
      new object[] { targetPos, targetRot, maxKinematicSpeed, yawSpeed, allowSnapResync, useCanonicalRailRotation });
  }

  [Test]
  public void ApplyKinematicPose_BeforeKinematicSync_ReplicatesExactSplitBetweenRootAndPiecesRigidbodies()
  {
    var (_, driver, syncBody, _, pieces, localBody) = CreateRailRig();

    const float speed = 35f;
    const float dt = 0.02f;
    var maxSplit = 0f;
    var splitFrames = 0;

    for (var frame = 1; frame <= 50; frame++)
    {
      var targetPos = new Vector3(speed * dt * frame, 0f, 0f);

      // Execution order: RailCarMovementDriver.FixedUpdate() runs BEFORE VehiclePiecesController.FixedUpdate().
      InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, speed * 1.5f, 90f);
      // Real VehiclePiecesController.KinematicSync() reads m_syncRigidbody.position (still previous frame under deferred MovePosition!).
      pieces.KinematicSync();

      // Unity PhysX commits queued MovePosition / Move calls at end of FixedUpdate.
      _physics.SimulateStep();

      var split = Vector3.Distance(syncBody.position, localBody.position);
      if (split > 0.001f)
      {
        splitFrames++;
        if (split > maxSplit) maxSplit = split;
      }
    }

    TestContext.WriteLine($"[Order: Driver -> KinematicSync] splitFrames={splitFrames}/50 maxSplit={maxSplit:F4}m (expected 0.7000m at 35 m/s)");
    // Directly proves the split bug: every single frame, localBody (pieces) lags behind syncBody (root) by speed * dt = 0.70m!
    Assert.That(splitFrames, Is.EqualTo(50));
    Assert.That(maxSplit, Is.EqualTo(speed * dt).Within(0.001f));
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

      // Execution order: VehiclePiecesController.FixedUpdate() runs BEFORE RailCarMovementDriver.FixedUpdate().
      pieces.KinematicSync();
      InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, speed * 1.5f, 90f);

      _physics.SimulateStep();

      var split = Vector3.Distance(syncBody.position, localBody.position);
      if (split > maxSplit) maxSplit = split;
    }

    TestContext.WriteLine($"[Order: KinematicSync -> Driver] maxSplit={maxSplit:F4}m");
    Assert.That(maxSplit, Is.EqualTo(0f).Within(0.0001f));
  }

  [Test]
  public void ApplyKinematicPose_FirstCanonicalPoseOverSnapThreshold_SnapsBothBodiesAndSetsFlag()
  {
    var (_, driver, syncBody, _, _, localBody) = CreateRailRig();
    var targetPos = new Vector3(50f, 10f, 5f);
    var targetRot = Quaternion.Euler(0f, 90f, 0f);

    InvokeApplyKinematicPose(driver, targetPos, targetRot, maxKinematicSpeed: 12f, yawSpeed: 90f, allowSnapResync: true, useCanonicalRailRotation: true);
    _physics.SimulateStep();

    Assert.That(syncBody.position, Is.EqualTo(targetPos));
    Assert.That(Quaternion.Angle(syncBody.rotation, targetRot), Is.LessThan(0.01f));
    Assert.That(localBody.position, Is.EqualTo(targetPos));
    Assert.That(Quaternion.Angle(localBody.rotation, targetRot), Is.LessThan(0.01f));
  }

  [Test]
  public void ApplyKinematicPose_WithoutRigidbody_UpdatesTransformAndLocalBody()
  {
    var (rootGo, driver, _, _, _, localBody) = CreateRailRig();
    BodyField.SetValue(driver, null);
    var targetPos = new Vector3(0.24f, 0f, 0f);

    InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, maxKinematicSpeed: 12f, yawSpeed: 90f, allowSnapResync: false, useCanonicalRailRotation: true);
    _physics.SimulateStep();

    Assert.That(rootGo.transform.position.x, Is.EqualTo(0.24f).Within(0.001f));
    Assert.That(localBody.position.x, Is.EqualTo(0.24f).Within(0.001f));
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
  public void LateUpdate_AfterApplyKinematicPose_ResetsUpdateFlagAndDetectsDrift()
  {
    var (rootGo, driver, syncBody, _, _, localBody) = CreateRailRig();
    LastDriftLogFrameField.SetValue(driver, -1);

    InvokeApplyKinematicPose(driver, new Vector3(0.24f, 0f, 0f), Quaternion.identity, maxKinematicSpeed: 12f, yawSpeed: 90f, allowSnapResync: false, useCanonicalRailRotation: true);
    _physics.SimulateStep();

    Assert.That((bool)HasExpectedPosField.GetValue(driver)!, Is.True);
    Assert.That((bool)DriverUpdatedField.GetValue(driver)!, Is.True);
    Assert.That(((Vector3)ExpectedPosField.GetValue(driver)!).x, Is.EqualTo(0.24f).Within(0.001f));

    // Align root transform with expected pos so drift is zero first.
    rootGo.transform.position = (Vector3)ExpectedPosField.GetValue(driver)!;
    LateUpdateMethod.Invoke(driver, null);

    Assert.That((bool)DriverUpdatedField.GetValue(driver)!, Is.False);
    Assert.That((int)FramesWithoutUpdateField.GetValue(driver)!, Is.EqualTo(0));
    Assert.That((int)LastDriftLogFrameField.GetValue(driver)!, Is.EqualTo(-1));

    // Overwrite localBody to simulate another component pulling pieces away.
    localBody.position = new Vector3(2f, 0f, 0f);
    syncBody.position = rootGo.transform.position;
    LateUpdateMethod.Invoke(driver, null);

    Assert.That((int)FramesWithoutUpdateField.GetValue(driver)!, Is.EqualTo(1));
    Assert.That((int)LastDriftLogFrameField.GetValue(driver)!, Is.EqualTo(Time.frameCount));
  }

  [Test]
  public void LateUpdate_WhenDriverStopsUpdating_TracksStaleFramesAndResetsOnDisable()
  {
    var (rootGo, driver, _, _, _, _) = CreateRailRig();
    var targetPos = new Vector3(0.24f, 0f, 0f);
    InvokeApplyKinematicPose(driver, targetPos, Quaternion.identity, maxKinematicSpeed: 12f, yawSpeed: 90f, allowSnapResync: false, useCanonicalRailRotation: true);
    _physics.SimulateStep();
    rootGo.transform.position = (Vector3)ExpectedPosField.GetValue(driver)!;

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
}
