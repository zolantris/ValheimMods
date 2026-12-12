using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class MonoBehaviourCoreSeamTests
{
  [Test]
  public void BasePiecesCore_TryScheduleBoundsRebuild_GuardsRebuildingAndTracksRevisions()
  {
    var host = Substitute.For<IBasePiecesHost>();
    host.PieceCount.Returns(50);
    host.CurrentTime.Returns(12.5f);
    host.IsRebuilding.Returns(true);

    var core = new BasePiecesCore();

    // Already rebuilding -> rejected
    Assert.That(core.TryScheduleBoundsRebuild(host), Is.False);
    host.DidNotReceive().ScheduleBoundsRebuild(Arg.Any<float>());

    // Ready -> schedules with clamped delay (50 * 0.02 = 1.0s)
    host.IsRebuilding.Returns(false);
    Assert.That(core.TryScheduleBoundsRebuild(host), Is.True);
    host.Received(1).ScheduleBoundsRebuild(1f);
    Assert.That(core.LastRebuildPieceRevision, Is.EqualTo(core.LastPieceRevision));
    Assert.That(core.LastRebuildItemCount, Is.EqualTo(50));
    Assert.That(core.LastRebuildTime, Is.EqualTo(12.5f));

    // Unchanged revision & piece count -> no duplicate rebuild
    Assert.That(core.TryScheduleBoundsRebuild(host), Is.False);
    host.Received(1).ScheduleBoundsRebuild(Arg.Any<float>());

    // Revision bumped -> schedules again
    core.MarkPieceRevisionChanged();
    Assert.That(core.TryScheduleBoundsRebuild(host), Is.True);
    host.Received(2).ScheduleBoundsRebuild(1f);
  }

  [Test]
  public void BasePiecesCore_TryRecenterPiecesToBounds_ShiftsOnlyWhenValidAndMoved()
  {
    var host = Substitute.For<IBasePiecesHost>();
    var core = new BasePiecesCore
    {
      EnableOriginRecentering = true,
      RecenterOnlyXZ = true,
      OriginShiftMinDistance = 1f
    };

    var bounds = new Bounds(new Vector3(4f, 10f, -3f), Vector3.one * 8f);

    // No pieces -> false
    host.PieceCount.Returns(0);
    Assert.That(core.TryRecenterPiecesToBounds(host, bounds), Is.False);

    // Shift below min distance -> false
    host.PieceCount.Returns(10);
    var tinyBounds = new Bounds(new Vector3(0.2f, 5f, 0.1f), Vector3.one);
    Assert.That(core.TryRecenterPiecesToBounds(host, tinyBounds), Is.False);

    // Host reports no pieces moved -> does not fire OnOriginRecentered
    host.ShiftAllTrackedPieces(Arg.Any<Vector3>()).Returns(false);
    Assert.That(core.TryRecenterPiecesToBounds(host, bounds), Is.False);
    host.DidNotReceive().OnOriginRecentered(Arg.Any<Vector3>());

    // Host shifts pieces -> fires OnOriginRecentered with XZ shift (4, 0, -3)
    host.ShiftAllTrackedPieces(new Vector3(-4f, 0f, 3f)).Returns(true);
    Assert.That(core.TryRecenterPiecesToBounds(host, bounds), Is.True);
    host.Received(1).OnOriginRecentered(new Vector3(4f, 0f, -3f));
  }

  [Test]
  public void VehicleMovementCore_StepPhysics_ComputesAnchoredAndUnanchoredOutputs()
  {
    var baseSnapshot = new VehiclePhysicsSnapshot
    {
      AnchorState = AnchorState.Idle,
      Speed = Ship.Speed.Full,
      AllowFlight = true,
      IsFlying = true,
      IsWindPowerActive = false,
      OnboardMaxY = 40f,
      WaterLevel = 30f,
      TargetHeight = 50f,
      SurfaceOffset = 0f,
      FlightClimbingOffset = 2f,
      BallastClimbingOffset = 0.5f,
      BackSpeed = 2f,
      SlowSpeed = 4f,
      HalfSpeed = 8f,
      FullSpeed = 15f,
      MaxLinearVelocity = 12f,
      WindDirection = Vector3.right,
      ShipForward = Vector3.forward,
      ShipUp = Vector3.up,
      SailSize = 3f,
      WindAngleFactor = 0.5f,
      SailForceFactor = 4f
    };

    VehicleMovementCore.StepPhysics(in baseSnapshot, out var unanchored);
    Assert.That(unanchored.IsAnchored, Is.False);
    Assert.That(unanchored.MaxVerticalOffset, Is.EqualTo(2f));
    Assert.That(unanchored.RudderForce, Is.EqualTo(12f)); // clamped to MaxLinearVelocity
    Assert.That(unanchored.CrossWindDirection, Is.EqualTo(-Vector3.right));
    Assert.That(unanchored.WindSailTurnTime, Is.EqualTo(0.5f).Within(0.0001f));
    Assert.That(unanchored.SailForceEnergy, Is.EqualTo(6f).Within(0.0001f));

    var anchoredSnapshot = baseSnapshot;
    anchoredSnapshot.AnchorState = AnchorState.Anchored;
    VehicleMovementCore.StepPhysics(in anchoredSnapshot, out var anchored);
    Assert.That(anchored.IsAnchored, Is.True);
    Assert.That(anchored.RudderForce, Is.EqualTo(0f));
    Assert.That(anchored.SailForceEnergy, Is.EqualTo(0f));
  }

  [Test]
  public void VehicleMovementCore_ComputeFlyingVerticalVelocity_ClampsAndRespectsDeadzone()
  {
    // Inside deadzone (err = 0.01 < 0.03) -> decelerates toward 0
    var deadzoneVy = VehicleMovementCore.ComputeFlyingVerticalVelocity(
      currentY: 10f, targetHeight: 10.01f, currentVy: 1f, fixedDeltaTime: 0.1f);
    Assert.That(deadzoneVy, Is.EqualTo(0f).Within(0.0001f));

    // Large positive error -> desiredVy clamped to +6, accel*dt = 20*0.1 = 2
    var climbVy = VehicleMovementCore.ComputeFlyingVerticalVelocity(
      currentY: 0f, targetHeight: 50f, currentVy: 0f, fixedDeltaTime: 0.1f);
    Assert.That(climbVy, Is.EqualTo(2f).Within(0.0001f));

    // Large negative error -> desiredVy clamped to -6
    var descendVy = VehicleMovementCore.ComputeFlyingVerticalVelocity(
      currentY: 50f, targetHeight: 0f, currentVy: -5f, fixedDeltaTime: 0.1f);
    Assert.That(descendVy, Is.EqualTo(-6f).Within(0.0001f));
  }

  [Test]
  public void VehicleManager_StaticDockingMap_RegressionTests_KeyedByParentAndRemovesChild()
  {
    VehicleManager.VehicleParentToChildrenMap.Clear();
    VehicleManager.VehicleChildToParentMap.Clear();
    try
    {
      // Regression: previously stored under childManagerId instead of parentManagerId
      VehicleManager.AddVehicleChildToParentMap(childManagerId: 10, parentManagerId: 1);
      Assert.That(VehicleManager.VehicleParentToChildrenMap.ContainsKey(1), Is.True);
      Assert.That(VehicleManager.VehicleParentToChildrenMap[1], Contains.Item(10));
      Assert.That(VehicleManager.VehicleChildToParentMap[10], Is.EqualTo(1));

      // Regression: previously removed parentManagerId instead of childManagerId from ChildToParentMap
      VehicleManager.RemoveVehicleChildToParentMap(childManagerId: 10, parentManagerId: 1);
      Assert.That(VehicleManager.VehicleChildToParentMap.ContainsKey(10), Is.False);
      Assert.That(VehicleManager.VehicleParentToChildrenMap.ContainsKey(1), Is.False);
    }
    finally
    {
      VehicleManager.VehicleParentToChildrenMap.Clear();
      VehicleManager.VehicleChildToParentMap.Clear();
    }
  }
}
