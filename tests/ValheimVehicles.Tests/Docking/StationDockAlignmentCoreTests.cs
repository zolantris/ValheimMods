using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
[NonParallelizable]
public class StationDockAlignmentCoreTests
{
  private DockingTestScope _scope = null!;

  [SetUp]
  public void SetUp()
  {
    _scope = new DockingTestScope();
  }

  [TearDown]
  public void TearDown()
  {
    _scope.Dispose();
  }
  [TestCase(-90, -90)]
  [TestCase(-120, -90)]
  [TestCase(-68, -90)]
  [TestCase(-67, -45)]
  [TestCase(-45, -45)]
  [TestCase(-1, -45)]
  [TestCase(0, 0)]
  [TestCase(22, 0)]
  [TestCase(23, 45)]
  [TestCase(45, 45)]
  [TestCase(90, 90)]
  [TestCase(135, 135)]
  [TestCase(180, 180)]
  [TestCase(225, 225)]
  [TestCase(270, 270)]
  [TestCase(315, 315)]
  [TestCase(338, 0)]
  [TestCase(360, 0)]
  public void NormalizeWorldYawSnapDegrees_NormalizesAutoAndExplicit45DegreeSteps(int input, int expected)
  {
    Assert.That(StationDockAlignmentCore.NormalizeWorldYawSnapDegrees(input), Is.EqualTo(expected));
  }

  [Test]
  public void GetWorldYawSnapOptionIndex_MapsEveryConfiguredOption()
  {
    for (var i = 0; i < StationDockConstants.WorldYawSnapOptions.Length; i++)
    {
      var opt = StationDockConstants.WorldYawSnapOptions[i];
      Assert.That(StationDockAlignmentCore.GetWorldYawSnapOptionIndex(opt), Is.EqualTo(i));
    }
  }

  [TestCase(0f, -90, 0f)]
  [TestCase(44f, -90, 0f)]
  [TestCase(46f, -90, 90f)]
  [TestCase(134f, -90, 90f)]
  [TestCase(179f, -90, 180f)]
  [TestCase(-179f, -90, 180f)]
  [TestCase(-89f, -90, 270f)]
  [TestCase(359f, -90, 0f)]
  [TestCase(23f, -45, 45f)]
  [TestCase(67f, -45, 45f)]
  [TestCase(68f, -45, 90f)]
  [TestCase(-44f, -45, 315f)]
  [TestCase(float.NaN, -90, 0f)]
  [TestCase(float.PositiveInfinity, -45, 0f)]
  [TestCase(12f, 0, 0f)]
  [TestCase(12f, 45, 45f)]
  [TestCase(12f, 90, 90f)]
  [TestCase(12f, 135, 135f)]
  [TestCase(12f, 180, 180f)]
  [TestCase(12f, 225, 225f)]
  [TestCase(12f, 270, 270f)]
  [TestCase(12f, 315, 315f)]
  [TestCase(float.NaN, 225, 225f)]
  public void SnapWorldYawDegrees_SnapsAutoModesAndLocksExplicitAngles(float rawYaw, int snap, float expected)
  {
    Assert.That(
      StationDockAlignmentCore.SnapWorldYawDegrees(rawYaw, snap),
      Is.EqualTo(expected).Within(0.01f));
  }

  [Test]
  public void SelectBestClampIndex_ScoresMultipleClampsAndHonorsExplicitIndex()
  {
    var clamps = new List<DockClampPose>
    {
      // Port clamp facing left (-X), far from target
      new(0, new Vector3(-5f, 0f, 0f), Quaternion.LookRotation(Vector3.left, Vector3.up), Vector3.left, Vector3.up),
      // Starboard clamp facing right (+X) toward target at (+10, 0, 0) whose forward points (-X)
      new(1, new Vector3(5f, 0f, 0f), Quaternion.LookRotation(Vector3.right, Vector3.up), Vector3.right, Vector3.up)
    };

    var best = StationDockAlignmentCore.SelectBestClampIndex(
      clamps,
      targetPosition: new Vector3(10f, 0f, 0f),
      targetForward: Vector3.left);
    Assert.That(best, Is.EqualTo(1));

    // Explicit clamp override selects index 0
    var overridden = StationDockAlignmentCore.SelectBestClampIndex(
      clamps,
      targetPosition: new Vector3(10f, 0f, 0f),
      targetForward: Vector3.left,
      explicitClampIndex: 0);
    Assert.That(overridden, Is.EqualTo(0));

    // Empty/null/non-finite guards
    Assert.That(StationDockAlignmentCore.SelectBestClampIndex(null, Vector3.zero, Vector3.forward), Is.EqualTo(-1));
    Assert.That(StationDockAlignmentCore.SelectBestClampIndex(new List<DockClampPose>(), Vector3.zero, Vector3.forward), Is.EqualTo(-1));
    Assert.That(StationDockAlignmentCore.SelectBestClampIndex(clamps, new Vector3(float.NaN, 0f, 0f), Vector3.forward), Is.EqualTo(-1));
  }

  [Test]
  public void ComputeStationTargetPose_PrefersLinkedStationClampOverConfiguredOffset()
  {
    var clamp = new DockClampPose(
      0,
      new Vector3(10f, 2f, 5f),
      Quaternion.Euler(0f, 90f, 0f),
      Vector3.right,
      Vector3.up);

    var clampPose = StationDockAlignmentCore.ComputeStationTargetPose(
      stationPosition: Vector3.zero,
      stationRotation: Quaternion.identity,
      stationDockOffset: new Vector3(0f, 0f, 8f),
      stationDockYawOffset: 0f,
      stationClamp: clamp);

    Assert.That(clampPose.IsStationClamp, Is.True);
    Assert.That(clampPose.WorldPosition, Is.EqualTo(new Vector3(10f, 2f, 5f)));
    Assert.That(clampPose.TargetYawDegrees, Is.EqualTo(90f).Within(0.1f));

    var offsetPose = StationDockAlignmentCore.ComputeStationTargetPose(
      stationPosition: new Vector3(10f, 1f, 0f),
      stationRotation: Quaternion.Euler(0f, 90f, 0f),
      stationDockOffset: new Vector3(0f, 0.5f, 8f),
      stationDockYawOffset: 45f,
      stationClamp: null);

    Assert.That(offsetPose.IsStationClamp, Is.False);
    Assert.That(offsetPose.WorldPosition.x, Is.EqualTo(18f).Within(0.01f));
    Assert.That(offsetPose.WorldPosition.y, Is.EqualTo(1.5f).Within(0.01f));
    // Dock rotation is WORLD Y-axis (independent of station prefab rotation)
    Assert.That(offsetPose.TargetYawDegrees, Is.EqualTo(45f).Within(0.1f));

    // At 0° dock rotation, forward MUST point Cardinal North (+Z) regardless of station prefab rotation
    var northPose = StationDockAlignmentCore.ComputeStationTargetPose(
      stationPosition: new Vector3(10f, 1f, 0f),
      stationRotation: Quaternion.Euler(0f, 135f, 0f),
      stationDockOffset: new Vector3(0f, 0f, 4f),
      stationDockYawOffset: 0f,
      stationClamp: null);

    Assert.That(northPose.TargetYawDegrees, Is.EqualTo(0f).Within(0.01f));
    Assert.That(Vector3.Dot(northPose.WorldForward, Vector3.forward), Is.EqualTo(1f).Within(0.001f));
  }

  [Test]
  public void WorldYawHelpers_AndDockExitRotations_UseWorldCardinalAxes()
  {
    Assert.That(StationDockAlignmentCore.NormalizeWorldYawDegrees(float.NaN), Is.EqualTo(0f));
    Assert.That(StationDockAlignmentCore.NormalizeWorldYawDegrees(360f), Is.EqualTo(0f));
    Assert.That(StationDockAlignmentCore.NormalizeWorldYawDegrees(-90f), Is.EqualTo(270f).Within(0.01f));
    Assert.That(StationDockAlignmentCore.FormatWorldYawCardinal(0f), Is.EqualTo("0° (N)"));
    Assert.That(StationDockAlignmentCore.FormatWorldYawCardinal(45f), Is.EqualTo("45° (NE)"));
    Assert.That(StationDockAlignmentCore.FormatWorldYawCardinal(90f), Is.EqualTo("90° (E)"));
    Assert.That(StationDockAlignmentCore.FormatWorldYawCardinal(180f), Is.EqualTo("180° (S)"));
    Assert.That(StationDockAlignmentCore.FormatWorldYawCardinal(-90f), Is.EqualTo("270° (W)"));

    // Entry/Exit rotation is WORLD Y-axis: 0° points Cardinal North even when dock/vehicle faces East (90°)
    var eastDockPose = new StationDockPose(
      Vector3.zero,
      Quaternion.Euler(0f, 90f, 0f),
      Vector3.right,
      Vector3.up,
      isStationClamp: false,
      targetYawDegrees: 90f);

    StationDockAlignmentCore.ComputeEntryExitWorldPose(
      eastDockPose,
      new Vector3(0f, 0f, 4f),
      exitYawOffsetDegrees: 0f,
      minClearanceMeters: 3f,
      hullSpinRadiusMeters: 0f,
      out var exitPos,
      out var exitRot);

    Assert.That(exitPos.x, Is.GreaterThanOrEqualTo(4f - 0.01f));
    Assert.That(Quaternion.Angle(exitRot, Quaternion.identity), Is.LessThan(0.01f));
    Assert.That(Vector3.Dot(exitRot * Vector3.forward, Vector3.forward), Is.EqualTo(1f).Within(0.001f));

    // Docking a vehicle with a side-mounted clamp to a station configured at Dock Rotation 0° (N)
    // aligns the vehicle to Cardinal North (0°), not flipped or rotated by the clamp/station prefab.
    var stationNorthPose = StationDockAlignmentCore.ComputeStationTargetPose(
      stationPosition: Vector3.zero,
      stationRotation: Quaternion.Euler(0f, 135f, 0f),
      stationDockOffset: new Vector3(0f, 0f, 6f),
      stationDockYawOffset: 0f,
      stationClamp: null);

    var sideClamp = new List<DockClampPose>
    {
      new(0, new Vector3(-2f, 0f, 10f), Quaternion.Euler(0f, -90f, 0f), Vector3.left, Vector3.up)
    };

    var docked = StationDockAlignmentCore.ComputeStationDockAlignment(
      vehicleBodyPosition: new Vector3(0f, 0f, 10f),
      vehicleBodyRotation: Quaternion.Euler(0f, 45f, 0f),
      vehicleKind: StationDockVehicleKind.Water,
      vehicleClamps: sideClamp,
      stationTargetPose: stationNorthPose,
      requireDockClamp: true,
      explicitClampIndex: 0,
      worldYawSnapDegrees: StationDockConstants.AutoWorldYawSnap90Degrees,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 30f,
      approachSpeedMetersPerSec: 4f);

    Assert.That(docked.IsValid, Is.True);
    Assert.That(docked.SnappedWorldYawDegrees, Is.EqualTo(0f).Within(0.01f));
    Assert.That(Quaternion.Angle(docked.DesiredWorldRotation, Quaternion.identity), Is.LessThan(0.01f));
  }

  [Test]
  public void ComputeStationDockAlignment_SnapsWorldYaw45And90_AndLevelsPitchRollToZero()
  {
    var stationPose = StationDockAlignmentCore.ComputeStationTargetPose(
      new Vector3(12f, 3f, 0f),
      Quaternion.Euler(0f, 12f, 0f),
      Vector3.zero,
      0f,
      new DockClampPose(0, new Vector3(12f, 3f, 0f), Quaternion.Euler(0f, 250f, 0f), Quaternion.Euler(0f, 250f, 0f) * Vector3.forward, Vector3.up));

    // Tilted airship with bow clamp
    var startPos = new Vector3(0f, 5f, 0f);
    var tiltedRot = Quaternion.Euler(18f, 37f, -14f);
    var clampPos = startPos + tiltedRot * new Vector3(0f, 0f, 3f);
    var clamps = new List<DockClampPose>
    {
      new(0, clampPos, tiltedRot, tiltedRot * Vector3.forward, tiltedRot * Vector3.up)
    };

    var res90 = StationDockAlignmentCore.ComputeStationDockAlignment(
      startPos,
      tiltedRot,
      StationDockVehicleKind.Air,
      clamps,
      stationPose,
      requireDockClamp: true,
      explicitClampIndex: -1,
      worldYawSnapDegrees: StationDockConstants.AutoWorldYawSnap90Degrees,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f);

    Assert.That(res90.IsValid, Is.True);
    Assert.That(res90.SnappedWorldYawDegrees % 90f, Is.EqualTo(0f).Within(0.01f));
    var euler90 = res90.DesiredWorldRotation.eulerAngles;
    Assert.That(Mathf.DeltaAngle(euler90.x, 0f), Is.EqualTo(0f).Within(0.01f));
    Assert.That(Mathf.DeltaAngle(euler90.z, 0f), Is.EqualTo(0f).Within(0.01f));

    var res45 = StationDockAlignmentCore.ComputeStationDockAlignment(
      startPos,
      tiltedRot,
      StationDockVehicleKind.Air,
      clamps,
      stationPose,
      requireDockClamp: true,
      explicitClampIndex: -1,
      worldYawSnapDegrees: StationDockConstants.AutoWorldYawSnap45Degrees,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f);

    Assert.That(res45.IsValid, Is.True);
    Assert.That(res45.SnappedWorldYawDegrees % 45f, Is.EqualTo(0f).Within(0.01f));
    Assert.That(res45.TurnDurationSeconds, Is.GreaterThan(0f));
    Assert.That(res45.MoveDurationSeconds, Is.GreaterThan(0f));

    // Explicit world yaw (e.g., 135° and 315°) locks directly to the chosen angle
    var res135 = StationDockAlignmentCore.ComputeStationDockAlignment(
      startPos,
      tiltedRot,
      StationDockVehicleKind.Air,
      clamps,
      stationPose,
      requireDockClamp: true,
      explicitClampIndex: -1,
      worldYawSnapDegrees: 135,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f);

    Assert.That(res135.IsValid, Is.True);
    Assert.That(res135.SnappedWorldYawDegrees, Is.EqualTo(135f).Within(0.01f));

    var res315 = StationDockAlignmentCore.ComputeStationDockAlignment(
      startPos,
      tiltedRot,
      StationDockVehicleKind.Air,
      clamps,
      stationPose,
      requireDockClamp: true,
      explicitClampIndex: -1,
      worldYawSnapDegrees: 315,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f);

    Assert.That(res315.IsValid, Is.True);
    Assert.That(res315.SnappedWorldYawDegrees, Is.EqualTo(315f).Within(0.01f));
  }

  [Test]
  public void ComputeStationDockAlignment_VariantVerticalClamping_WaterLandAirSub()
  {
    var stationPose = new StationDockPose(
      new Vector3(10f, 10f, 0f),
      Quaternion.identity,
      Vector3.forward,
      Vector3.up,
      isStationClamp: false,
      targetYawDegrees: 0f);

    // Water vehicle clamps to water equilibrium within MaxWaterDockVerticalDelta
    var water = StationDockAlignmentCore.ComputeStationDockAlignment(
      new Vector3(0f, 2f, 0f),
      Quaternion.identity,
      StationDockVehicleKind.Water,
      vehicleClamps: null,
      stationPose,
      requireDockClamp: false,
      explicitClampIndex: -1,
      worldYawSnapDegrees: 90,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f,
      waterEquilibriumY: 2f,
      maxWaterDockVerticalDelta: 3.5f);

    Assert.That(water.IsValid, Is.True);
    Assert.That(water.DesiredWorldPosition.y, Is.EqualTo(6.5f).Within(0.01f));

    // Land vehicle uses higher of dock Y or ground clearance
    var land = StationDockAlignmentCore.ComputeStationDockAlignment(
      new Vector3(0f, 12f, 0f),
      Quaternion.identity,
      StationDockVehicleKind.Land,
      vehicleClamps: null,
      stationPose,
      requireDockClamp: false,
      explicitClampIndex: -1,
      worldYawSnapDegrees: 90,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f,
      groundClearanceY: 11.2f);

    Assert.That(land.IsValid, Is.True);
    Assert.That(land.DesiredWorldPosition.y, Is.EqualTo(11.2f).Within(0.01f));

    // Missing clamp rejected when required
    var missingClamp = StationDockAlignmentCore.ComputeStationDockAlignment(
      Vector3.zero,
      Quaternion.identity,
      StationDockVehicleKind.Water,
      vehicleClamps: null,
      stationPose,
      requireDockClamp: true,
      explicitClampIndex: -1,
      worldYawSnapDegrees: 90,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f);

    Assert.That(missingClamp.IsValid, Is.False);
    Assert.That(missingClamp.FailureReason, Is.EqualTo(StationDockFailureReason.MissingDockClamp));

    // Rail vehicle cannot dock as a child
    var railRejected = StationDockAlignmentCore.ComputeStationDockAlignment(
      Vector3.zero,
      Quaternion.identity,
      StationDockVehicleKind.Rail,
      vehicleClamps: null,
      stationPose,
      requireDockClamp: false,
      explicitClampIndex: -1,
      worldYawSnapDegrees: 90,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f);

    Assert.That(railRejected.IsValid, Is.False);
    Assert.That(railRejected.FailureReason, Is.EqualTo(StationDockFailureReason.RailCannotBeChild));
  }

  [Test]
  public void EvaluateTwoPhasePose_StrictlyRotatesInPlaceFirstThenTranslatesWithLockedRotation()
  {
    var startPos = new Vector3(0f, 2f, 0f);
    var targetPos = new Vector3(12f, 2f, 0f);
    var startRot = Quaternion.Euler(0f, 0f, 0f);
    var targetRot = Quaternion.Euler(0f, 90f, 0f);

    StationDockAlignmentCore.ComputeTwoPhaseDurations(
      startPos,
      startRot,
      targetPos,
      targetRot,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f,
      out var turnDur,
      out var moveDur,
      out var totalDur,
      out var turnFrac);

    Assert.That(turnDur, Is.GreaterThan(0f));
    Assert.That(moveDur, Is.GreaterThan(0f));
    Assert.That(totalDur, Is.EqualTo(turnDur + moveDur).Within(0.001f));
    Assert.That(turnFrac, Is.GreaterThan(0f).And.LessThan(1f));

    // Halfway through Phase 1 (Rotating): position MUST stay strictly at startPos while yaw progresses
    StationDockAlignmentCore.EvaluateTwoPhasePose(
      startPos, startRot, targetPos, targetRot,
      elapsedSeconds: turnDur * 0.5f,
      turnDur, moveDur,
      out var phase1, out var pos1, out var rot1);

    Assert.That(phase1, Is.EqualTo(StationDockPhase.Rotating));
    Assert.That(pos1, Is.EqualTo(startPos));
    Assert.That(Quaternion.Angle(startRot, rot1), Is.GreaterThan(10f));
    Assert.That(Quaternion.Angle(targetRot, rot1), Is.GreaterThan(10f));

    // Halfway through Phase 2 (Translating): rotation MUST stay strictly locked at targetRot while position moves
    StationDockAlignmentCore.EvaluateTwoPhasePose(
      startPos, startRot, targetPos, targetRot,
      elapsedSeconds: turnDur + moveDur * 0.5f,
      turnDur, moveDur,
      out var phase2, out var pos2, out var rot2);

    Assert.That(phase2, Is.EqualTo(StationDockPhase.Translating));
    Assert.That(Quaternion.Angle(targetRot, rot2), Is.LessThan(0.01f));
    Assert.That(pos2.x, Is.EqualTo(6f).Within(0.05f));

    // Completion snaps to exact target pose and Docked phase
    StationDockAlignmentCore.EvaluateTwoPhasePose(
      startPos, startRot, targetPos, targetRot,
      elapsedSeconds: totalDur + 1f,
      turnDur, moveDur,
      out var phaseDone, out var posDone, out var rotDone);

    Assert.That(phaseDone, Is.EqualTo(StationDockPhase.Docked));
    Assert.That(posDone, Is.EqualTo(targetPos));
    Assert.That(Quaternion.Angle(targetRot, rotDone), Is.LessThan(0.01f));
  }

  [Test]
  public void ComputeVehicleTetherAlignment_AlignsChildClampIntoParentClampAndRejectsInvalidInputs()
  {
    var parentClamps = new List<DockClampPose>
    {
      new(0, new Vector3(10f, 0f, 0f), Quaternion.LookRotation(Vector3.left, Vector3.up), Vector3.left, Vector3.up)
    };
    var childClamps = new List<DockClampPose>
    {
      new(0, new Vector3(2f, 0f, 0f), Quaternion.LookRotation(Vector3.forward, Vector3.up), Vector3.forward, Vector3.up)
    };

    var res = StationDockAlignmentCore.ComputeVehicleTetherAlignment(
      childBodyPosition: Vector3.zero,
      childBodyRotation: Quaternion.identity,
      childKind: StationDockVehicleKind.Water,
      childClamps: childClamps,
      parentBodyPosition: new Vector3(12f, 0f, 0f),
      parentBodyRotation: Quaternion.identity,
      parentClamps: parentClamps,
      requireDockClamp: true,
      explicitChildClampIndex: -1,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f);

    Assert.That(res.IsValid, Is.True);
    Assert.That(res.SelectedClampIndex, Is.EqualTo(0));
    Assert.That(res.DesiredWorldRotation.eulerAngles.y, Is.EqualTo(90f).Within(0.5f));
    Assert.That(res.DesiredWorldPosition.x, Is.EqualTo(9.5f).Within(0.1f));

    // NaN guard
    var bad = StationDockAlignmentCore.ComputeVehicleTetherAlignment(
      new Vector3(float.NaN, 0f, 0f),
      Quaternion.identity,
      StationDockVehicleKind.Water,
      childClamps,
      Vector3.zero,
      Quaternion.identity,
      parentClamps,
      requireDockClamp: true,
      explicitChildClampIndex: -1,
      clampClearanceMeters: 0.5f,
      yawTurnSpeedDegPerSec: 25f,
      approachSpeedMetersPerSec: 3f);
    Assert.That(bad.IsValid, Is.False);
    Assert.That(bad.FailureReason, Is.EqualTo(StationDockFailureReason.InvalidVehicle));
  }

  [Test]
  public void ValidateParentChildHierarchy_RejectsRailChildSelfDockAndCycles()
  {
    Assert.That(
      StationDockAlignmentCore.ValidateParentChildHierarchy(10, 0, false, null),
      Is.EqualTo(StationDockFailureReason.InvalidVehicle));

    Assert.That(
      StationDockAlignmentCore.ValidateParentChildHierarchy(10, 20, isChildRailVehicle: true, null),
      Is.EqualTo(StationDockFailureReason.RailCannotBeChild));

    Assert.That(
      StationDockAlignmentCore.ValidateParentChildHierarchy(10, 10, false, null),
      Is.EqualTo(StationDockFailureReason.SelfDocking));

    // Cycle: 10's parent is 20, attempting to make 10 parent of 20 -> CircularParenting
    var map = new Dictionary<int, int> { [10] = 20 };
    Assert.That(
      StationDockAlignmentCore.ValidateParentChildHierarchy(10, 20, false, id => map.TryGetValue(id, out var p) ? p : 0),
      Is.EqualTo(StationDockFailureReason.CircularParenting));

    // Valid acyclic parenting
    Assert.That(
      StationDockAlignmentCore.ValidateParentChildHierarchy(30, 20, false, id => map.TryGetValue(id, out var p) ? p : 0),
      Is.EqualTo(StationDockFailureReason.None));

    // Self-loop in lookup terminates cleanly without infinite loop
    Assert.That(
      StationDockAlignmentCore.ValidateParentChildHierarchy(50, 99, false, id => id),
      Is.EqualTo(StationDockFailureReason.None));
  }

  [Test]
  public void AlignmentHelpers_HandleNonFiniteDegenerateAndFallbackBranches()
  {
    Assert.That(StationDockAlignmentCore.SafeNormalize(new Quaternion(float.NaN, 0f, 0f, 1f)), Is.EqualTo(Quaternion.identity));
    Assert.That(StationDockAlignmentCore.SafeNormalize(new Quaternion(0f, 0f, 0f, 0f)), Is.EqualTo(Quaternion.identity));
    Assert.That(StationDockAlignmentCore.SafeLookRotation(Vector3.zero, Vector3.up), Is.EqualTo(Quaternion.identity));
    Assert.That(StationDockAlignmentCore.SafeLookRotation(Vector3.up, Vector3.up).w, Is.Not.NaN);
    Assert.That(StationDockAlignmentCore.SafeLookRotation(Vector3.right, Vector3.right).w, Is.Not.NaN);
    Assert.That(StationDockAlignmentCore.SnapWorldYawDegrees(float.NaN, StationDockConstants.AutoWorldYawSnap90Degrees), Is.EqualTo(0f));

    var verticalClamp = new DockClampPose(0, Vector3.zero, Quaternion.Euler(0f, 45f, 0f), Vector3.up, Vector3.up);
    var vPose = StationDockAlignmentCore.ComputeStationTargetPose(Vector3.zero, Quaternion.identity, Vector3.zero, 0f, verticalClamp);
    Assert.That(vPose.TargetYawDegrees, Is.EqualTo(45f).Within(1f));

    var offsetPose = StationDockAlignmentCore.ComputeStationTargetPose(
      new Vector3(10f, 0f, 0f), Quaternion.identity, Vector3.zero, 0f, null);
    var nanRes = StationDockAlignmentCore.ComputeStationDockAlignment(
      new Vector3(float.NaN, 0f, 0f), Quaternion.identity, StationDockVehicleKind.Water, null, offsetPose,
      false, -1, 90, -1f, -1f, -1f);
    Assert.That(nanRes.IsValid, Is.False);
    Assert.That(nanRes.FailureReason, Is.EqualTo(StationDockFailureReason.InvalidVehicle));

    var clamps = new List<DockClampPose>
    {
      new(0, new Vector3(1f, 0f, 0f), Quaternion.identity, Vector3.forward, Vector3.up)
    };
    var offsetWithClamp = StationDockAlignmentCore.ComputeStationDockAlignment(
      Vector3.zero, Quaternion.identity, StationDockVehicleKind.Submarine, clamps, offsetPose,
      true, 0, 90, -0.5f, 0f, 0f);
    Assert.That(offsetWithClamp.IsValid, Is.True);

    Assert.That(StationDockAlignmentCore.ApplyVariantVerticalAdjustment(StationDockVehicleKind.Water, float.NaN, 0f, 3f, 0f), Is.EqualTo(0f));
    Assert.That(StationDockAlignmentCore.ApplyVariantVerticalAdjustment(StationDockVehicleKind.Water, 5f, float.NaN, 3f, 0f), Is.EqualTo(5f));
    Assert.That(StationDockAlignmentCore.ApplyVariantVerticalAdjustment(StationDockVehicleKind.Water, 5f, 100f, -1f, 0f), Is.EqualTo(5f + StationDockConstants.DefaultMaxWaterDockVerticalDelta).Within(0.01f));
    Assert.That(StationDockAlignmentCore.ApplyVariantVerticalAdjustment(StationDockVehicleKind.Land, 4f, 0f, 3f, float.NaN), Is.EqualTo(4f));

    StationDockAlignmentCore.ComputeTwoPhaseDurations(
      Vector3.zero, Quaternion.identity, Vector3.zero, Quaternion.identity, 25f, 3f,
      out _, out _, out var tot0, out var frac0);
    Assert.That(tot0, Is.EqualTo(0f));
    Assert.That(frac0, Is.EqualTo(0f));

    StationDockAlignmentCore.ComputeTwoPhaseDurations(
      Vector3.zero, Quaternion.identity, new Vector3(0.08f, 0f, 0f), Quaternion.identity, 25f, 100f,
      out _, out _, out var totMin, out _);
    Assert.That(totMin, Is.EqualTo(StationDockConstants.MinPhaseDurationSeconds).Within(0.001f));

    StationDockAlignmentCore.EvaluateTwoPhasePose(
      Vector3.zero, Quaternion.identity, Vector3.zero, Quaternion.Euler(0f, 90f, 0f),
      elapsedSeconds: 2f, turnDurationSeconds: 1f, moveDurationSeconds: 0f,
      out var phaseDone, out var posDone, out _);
    Assert.That(phaseDone, Is.EqualTo(StationDockPhase.Docked));
    Assert.That(posDone, Is.EqualTo(Vector3.zero));

    var railChild = StationDockAlignmentCore.ComputeVehicleTetherAlignment(
      Vector3.zero, Quaternion.identity, StationDockVehicleKind.Rail, clamps,
      new Vector3(10f, 0f, 0f), Quaternion.identity, clamps, true, -1, 0.5f, 25f, 3f);
    Assert.That(railChild.FailureReason, Is.EqualTo(StationDockFailureReason.RailCannotBeChild));

    var noParentClamp = StationDockAlignmentCore.ComputeVehicleTetherAlignment(
      Vector3.zero, Quaternion.identity, StationDockVehicleKind.Water, clamps,
      new Vector3(10f, 0f, 0f), Quaternion.identity, null, true, -1, 0.5f, 25f, 3f);
    Assert.That(noParentClamp.FailureReason, Is.EqualTo(StationDockFailureReason.MissingDockClamp));

    var noChildClamp = StationDockAlignmentCore.ComputeVehicleTetherAlignment(
      Vector3.zero, Quaternion.identity, StationDockVehicleKind.Water, null,
      new Vector3(10f, 0f, 0f), Quaternion.identity, clamps, true, -1, 0.5f, 25f, 3f);
    Assert.That(noChildClamp.FailureReason, Is.EqualTo(StationDockFailureReason.MissingDockClamp));

    var fallbackNoClamps = StationDockAlignmentCore.ComputeVehicleTetherAlignment(
      Vector3.zero, Quaternion.identity, StationDockVehicleKind.Water, null,
      new Vector3(10f, 0f, 0f), Quaternion.identity, null, false, -1, -1f, 25f, 3f);
    Assert.That(fallbackNoClamps.IsValid, Is.True);
  }
}
