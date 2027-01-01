using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class SwivelStationTriggerCoreTests
{
  [TestCase(RailCarStatus.Docked, "st_1", false, true)]
  [TestCase(RailCarStatus.Docked, "", false, false)]
  [TestCase(RailCarStatus.EnteringDock, "st_1", true, true)]
  [TestCase(RailCarStatus.EnteringDock, "st_1", false, true)]
  [TestCase(RailCarStatus.EnteringDock, "", false, false)]
  [TestCase(RailCarStatus.ExitingDock, "st_1", true, false)]
  [TestCase(RailCarStatus.Moving, "st_1", true, false)]
  [TestCase(RailCarStatus.WaitingForPower, "st_1", true, true)]
  [TestCase(RailCarStatus.WaitingForPower, "st_1", false, false)]
  [TestCase(RailCarStatus.WaitingForPower, "", true, false)]
  [TestCase(RailCarStatus.Stopped, "st_1", true, true)]
  [TestCase(RailCarStatus.OutOfFuel, "st_1", true, true)]
  [TestCase((RailCarStatus)99, "st_1", true, false)]
  public void EvaluateRailCarDockCondition_HandlesAllStatuses(
    RailCarStatus status,
    string stationId,
    bool previousIsDocked,
    bool expected)
  {
    Assert.That(
      RailSwivelDockEvaluator.EvaluateRailCarDockCondition(status, stationId, previousIsDocked),
      Is.EqualTo(expected));
  }

  [TestCase(true, SwivelStationDockedState.AtTarget, MotionState.AtTarget)]
  [TestCase(false, SwivelStationDockedState.AtTarget, MotionState.AtStart)]
  [TestCase(true, SwivelStationDockedState.AtStart, MotionState.AtStart)]
  [TestCase(false, SwivelStationDockedState.AtStart, MotionState.AtTarget)]
  public void ResolveDesiredEndState_MapsDockedAndExitedConditions(
    bool isDocked,
    SwivelStationDockedState dockedState,
    MotionState expected)
  {
    Assert.That(
      SwivelStationTriggerCore.ResolveDesiredEndState(isDocked, dockedState),
      Is.EqualTo(expected));
  }

  [Test]
  public void TryResolveStationAction_SingleTrip_SupportsBothStartAndTargetMappingsAndIsIdempotent()
  {
    var dockedIsTarget = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
      StationDockedState = SwivelStationDockedState.AtTarget,
      LoopMode = SwivelLoopMode.None
    };

    // Arrive at station -> ToTarget
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(dockedIsTarget, MotionState.AtStart, false, isDocked: true, out var arrive), Is.True);
    Assert.That(arrive.Kind, Is.EqualTo(SwivelStationActionKind.TransitionSingle));
    Assert.That(arrive.TargetTransitionState, Is.EqualTo(MotionState.ToTarget));

    // Already at Target while docked -> no-op
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(dockedIsTarget, MotionState.AtTarget, false, isDocked: true, out _), Is.False);
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(dockedIsTarget, MotionState.ToTarget, false, isDocked: true, out _), Is.False);

    // Exit station -> ToStart
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(dockedIsTarget, MotionState.AtTarget, false, isDocked: false, out var exit), Is.True);
    Assert.That(exit.Kind, Is.EqualTo(SwivelStationActionKind.TransitionSingle));
    Assert.That(exit.TargetTransitionState, Is.EqualTo(MotionState.ToStart));

    // Reverse mapping: Docked = Start, Exit = Target
    var dockedIsStart = new SwivelCustomConfig
    {
      Mode = SwivelMode.Move,
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
      StationDockedState = SwivelStationDockedState.AtStart,
      LoopMode = SwivelLoopMode.None
    };

    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(dockedIsStart, MotionState.AtTarget, false, isDocked: true, out var dockToStart), Is.True);
    Assert.That(dockToStart.TargetTransitionState, Is.EqualTo(MotionState.ToStart));

    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(dockedIsStart, MotionState.AtStart, false, isDocked: false, out var exitToTarget), Is.True);
    Assert.That(exitToTarget.TargetTransitionState, Is.EqualTo(MotionState.ToTarget));
  }

  [Test]
  public void TryResolveStationAction_LoopEnabled_StartsLoopOnActiveConditionAndCancelsOnRestCondition()
  {
    var loopWhileDocked = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
      StationDockedState = SwivelStationDockedState.AtTarget,
      LoopMode = SwivelLoopMode.Infinite
    };

    // Arrive -> starts loop
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(loopWhileDocked, MotionState.AtStart, isLoopRunning: false, isDocked: true, out var startLoop), Is.True);
    Assert.That(startLoop.Kind, Is.EqualTo(SwivelStationActionKind.StartLoop));
    Assert.That(startLoop.TargetTransitionState, Is.EqualTo(MotionState.ToTarget));

    // Already looping while docked -> no-op
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(loopWhileDocked, MotionState.ToTarget, isLoopRunning: true, isDocked: true, out _), Is.False);

    // Starting loop while sitting at AtTarget starts with ToStart
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(loopWhileDocked, MotionState.AtTarget, isLoopRunning: false, isDocked: true, out var startLoopFromTarget), Is.True);
    Assert.That(startLoopFromTarget.Kind, Is.EqualTo(SwivelStationActionKind.StartLoop));
    Assert.That(startLoopFromTarget.TargetTransitionState, Is.EqualTo(MotionState.ToStart));

    // Exit -> cancels loop and returns to Start
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(loopWhileDocked, MotionState.ToTarget, isLoopRunning: true, isDocked: false, out var cancel), Is.True);
    Assert.That(cancel.Kind, Is.EqualTo(SwivelStationActionKind.CancelLoopAndReturn));
    Assert.That(cancel.TargetTransitionState, Is.EqualTo(MotionState.ToStart));

    // Already at Start with loop off -> no-op
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(loopWhileDocked, MotionState.AtStart, isLoopRunning: false, isDocked: false, out _), Is.False);
  }

  [Test]
  public void TryResolveStationAction_GatesNullManualAndUnsupportedModes()
  {
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(null, MotionState.AtStart, false, true, out _), Is.False);

    var manual = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      ActivationTrigger = SwivelActivationTrigger.Manual
    };
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(manual, MotionState.AtStart, false, true, out _), Is.False);

    var wind = new SwivelCustomConfig
    {
      Mode = SwivelMode.TargetWind,
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock
    };
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(wind, MotionState.AtStart, false, true, out _), Is.False);

    var none = new SwivelCustomConfig
    {
      Mode = SwivelMode.None,
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock
    };
    Assert.That(SwivelStationTriggerCore.TryResolveStationAction(none, MotionState.AtStart, false, true, out _), Is.False);
  }

  [Test]
  public void IsStationOccupied_ChecksMultipleCarsAndNulls()
  {
    var cars = new[]
    {
      new RailCarState { CarId = "c1", CurrentStationId = "st_a", Status = RailCarStatus.Moving },
      new RailCarState { CarId = "c2", CurrentStationId = "st_a", Status = RailCarStatus.Docked }
    };

    Assert.Multiple(() =>
    {
      Assert.That(RailSwivelDockEvaluator.IsStationOccupied("st_a", cars), Is.True);
      Assert.That(RailSwivelDockEvaluator.IsStationOccupied("st_b", cars), Is.False);
      Assert.That(RailSwivelDockEvaluator.IsStationOccupied("", cars), Is.False);
      Assert.That(RailSwivelDockEvaluator.IsStationOccupied("st_a", null), Is.False);
    });
  }

  [Test]
  public void RailSwivelDockTrackerCore_EmitsOnlyRealTransitionsAndPrunesRemovedEntities()
  {
    var tracker = new RailSwivelDockTrackerCore();
    var stationA = new VehicleStationData("st_a", "Alpha", Vector3.zero);
    var car1 = new RailCarState { CarId = "car_1", CurrentStationId = "st_a", Status = RailCarStatus.Docked };
    var car2 = new RailCarState { CarId = "car_2", CurrentStationId = "st_a", Status = RailCarStatus.Docked };

    var carEvents = new List<(string CarId, bool IsDocked)>();
    var stationEvents = new List<(string StationId, bool IsOccupied)>();

    // Seed initial state -> no transitions fired on unchanged evaluation.
    tracker.SeedSnapshot(new[] { car1, car2 }, new[] { stationA });
    tracker.EvaluateTransitions(new[] { car1, car2 }, new[] { stationA }, carEvents, stationEvents);
    Assert.That(carEvents, Is.Empty);
    Assert.That(stationEvents, Is.Empty);

    // Car 1 exits while Car 2 stays docked -> car_1 emits false, station stays occupied!
    car1.Status = RailCarStatus.ExitingDock;
    tracker.EvaluateTransitions(new[] { car1, car2 }, new[] { stationA }, carEvents, stationEvents);
    Assert.That(carEvents, Is.EqualTo(new[] { ("car_1", false) }));
    Assert.That(stationEvents, Is.Empty);

    // Car 2 exits -> car_2 emits false AND station becomes unoccupied!
    car2.Status = RailCarStatus.Moving;
    tracker.EvaluateTransitions(new[] { car1, car2 }, new[] { stationA }, carEvents, stationEvents);
    Assert.That(carEvents, Is.EqualTo(new[] { ("car_2", false) }));
    Assert.That(stationEvents, Is.EqualTo(new[] { ("st_a", false) }));

    // Car 1 arrives -> car_1 emits true AND station becomes occupied!
    car1.Status = RailCarStatus.Docked;
    tracker.EvaluateTransitions(new[] { car1, car2 }, new[] { stationA }, carEvents, stationEvents);
    Assert.That(carEvents, Is.EqualTo(new[] { ("car_1", true) }));
    Assert.That(stationEvents, Is.EqualTo(new[] { ("st_a", true) }));

    // Removing car2 and stationA prunes tracking dictionaries cleanly.
    tracker.EvaluateTransitions(new[] { car1 }, System.Array.Empty<VehicleStationData>(), carEvents, stationEvents);
    Assert.That(carEvents, Is.Empty);
    Assert.That(stationEvents, Is.Empty);
  }

  [Test]
  public void SwivelStationTriggerDispatcher_DispatchesVehicleAndStationSwivelsAndReconciles()
  {
    var dispatcher = new SwivelStationTriggerDispatcher();
    var host = Substitute.For<ISwivelStationTriggerHost>();
    host.GetMaxDockingDistance().Returns(50f);

    var vehicleSwivelZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var nearStationSwivelZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var farStationSwivelZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));

    var stationA = new VehicleStationData("st_a", "Alpha", new Vector3(100f, 0f, 0f));
    var stationsById = new Dictionary<string, VehicleStationData> { ["st_a"] = stationA };
    var car = new RailCarState { CarId = "car_1", CurrentStationId = "st_a", Status = RailCarStatus.Moving };

    host.TryGetVehiclePersistentIdForCar("car_1", out Arg.Any<int>())
      .Returns(ci =>
      {
        ci[1] = 777;
        return true;
      });
    host.When(h => h.CollectCandidateSwivels(Arg.Any<List<SwivelStationTriggerTarget>>()))
      .Do(ci =>
      {
        var list = ci.Arg<List<SwivelStationTriggerTarget>>();
        list.Add(new SwivelStationTriggerTarget(vehicleSwivelZdo, 777, new Vector3(105f, 0f, 0f)));
        list.Add(new SwivelStationTriggerTarget(nearStationSwivelZdo, 0, new Vector3(110f, 0f, 0f)));
        list.Add(new SwivelStationTriggerTarget(farStationSwivelZdo, 0, new Vector3(300f, 0f, 0f)));
      });
    host.TriggerSwivelDockState(Arg.Any<ZDO>(), Arg.Any<bool>()).Returns(true);

    dispatcher.SeedSnapshot(new[] { car }, stationsById.Values);

    // No change -> 0 triggered.
    Assert.That(dispatcher.ProcessTransitions(new[] { car }, stationsById, host), Is.EqualTo(0));

    // Car begins entering dock -> vehicle swivel AND near station swivel triggered immediately (far ignored).
    car.Status = RailCarStatus.EnteringDock;
    var arrivedTriggers = dispatcher.ProcessTransitions(new[] { car }, stationsById, host);
    Assert.That(arrivedTriggers, Is.EqualTo(2));
    host.Received(1).TriggerSwivelDockState(vehicleSwivelZdo, true);
    host.Received(1).TriggerSwivelDockState(nearStationSwivelZdo, true);
    host.DidNotReceive().TriggerSwivelDockState(farStationSwivelZdo, Arg.Any<bool>());

    // Completing docking while already active -> no duplicate trigger.
    car.Status = RailCarStatus.Docked;
    Assert.That(dispatcher.ProcessTransitions(new[] { car }, stationsById, host), Is.EqualTo(0));

    // Car begins exiting dock -> both triggered with false!
    car.Status = RailCarStatus.ExitingDock;
    var exitTriggers = dispatcher.ProcessTransitions(new[] { car }, stationsById, host);
    Assert.That(exitTriggers, Is.EqualTo(2));
    host.Received(1).TriggerSwivelDockState(vehicleSwivelZdo, false);
    host.Received(1).TriggerSwivelDockState(nearStationSwivelZdo, false);

    // Reconcile on-vehicle swivel and near/far station-side swivels.
    car.Status = RailCarStatus.Docked;
    Assert.That(
      dispatcher.ReconcileSwivel(new SwivelStationTriggerTarget(vehicleSwivelZdo, 777, Vector3.zero), new[] { car }, stationsById.Values, host),
      Is.True);
    Assert.That(
      dispatcher.ReconcileSwivel(new SwivelStationTriggerTarget(nearStationSwivelZdo, 0, new Vector3(112f, 0f, 0f)), new[] { car }, stationsById.Values, host),
      Is.True);
    Assert.That(
      dispatcher.ReconcileSwivel(new SwivelStationTriggerTarget(farStationSwivelZdo, 0, new Vector3(300f, 0f, 0f)), new[] { car }, stationsById.Values, host),
      Is.False);

    // Guard null host / missing car persistent id / missing station / Clear.
    Assert.That(dispatcher.ProcessTransitions(new[] { car }, stationsById, null!), Is.EqualTo(0));
    Assert.That(dispatcher.ReconcileSwivel(new SwivelStationTriggerTarget(vehicleSwivelZdo, 777, Vector3.zero), null, null, host), Is.False);
    Assert.That(dispatcher.ReconcileSwivel(new SwivelStationTriggerTarget(vehicleSwivelZdo, 999, Vector3.zero), new[] { car }, stationsById.Values, host), Is.False);
    Assert.That(dispatcher.ReconcileSwivel(new SwivelStationTriggerTarget(nearStationSwivelZdo, 0, Vector3.zero), new[] { car }, null, host), Is.False);

    var hostNoTargets = Substitute.For<ISwivelStationTriggerHost>();
    hostNoTargets.GetMaxDockingDistance().Returns(50f);
    car.Status = RailCarStatus.Moving;
    Assert.That(dispatcher.ProcessTransitions(new[] { car }, stationsById, hostNoTargets), Is.EqualTo(0));

    var hostUnmappedCar = Substitute.For<ISwivelStationTriggerHost>();
    hostUnmappedCar.GetMaxDockingDistance().Returns(50f);
    hostUnmappedCar.When(h => h.CollectCandidateSwivels(Arg.Any<List<SwivelStationTriggerTarget>>()))
      .Do(ci => ci.Arg<List<SwivelStationTriggerTarget>>().Add(new SwivelStationTriggerTarget(vehicleSwivelZdo, 777, Vector3.zero)));
    hostUnmappedCar.TryGetVehiclePersistentIdForCar(Arg.Any<string>(), out Arg.Any<int>()).Returns(false);
    car.Status = RailCarStatus.Docked;
    Assert.That(dispatcher.ProcessTransitions(new[] { car }, new Dictionary<string, VehicleStationData>(), hostUnmappedCar), Is.EqualTo(0));

    dispatcher.Clear();
  }

  [Test]
  public void TryResolveMechanismCommandAction_SupportsDriveToEndStart_Loops_AndIgnoresManualTriggerSetting()
  {
    // Works even when ActivationTrigger == Manual!
    var singleCfg = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      ActivationTrigger = SwivelActivationTrigger.Manual,
      LoopMode = SwivelLoopMode.None
    };

    Assert.Multiple(() =>
    {
      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(singleCfg, MotionState.AtStart, false, MechanismSwivelCommandKind.DriveToEnd, out var toEnd), Is.True);
      Assert.That(toEnd.Kind, Is.EqualTo(SwivelStationActionKind.TransitionSingle));
      Assert.That(toEnd.TargetTransitionState, Is.EqualTo(MotionState.ToTarget));

      // Idempotent when already at/moving to target
      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(singleCfg, MotionState.AtTarget, false, MechanismSwivelCommandKind.DriveToEnd, out _), Is.False);

      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(singleCfg, MotionState.AtTarget, false, MechanismSwivelCommandKind.DriveToStart, out var toStart), Is.True);
      Assert.That(toStart.TargetTransitionState, Is.EqualTo(MotionState.ToStart));

      // Non-endpoint command kinds and invalid configs return false
      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(singleCfg, MotionState.AtStart, false, MechanismSwivelCommandKind.ToggleNext, out _), Is.False);
      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(singleCfg, MotionState.AtStart, false, MechanismSwivelCommandKind.None, out _), Is.False);
      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(null, MotionState.AtStart, false, MechanismSwivelCommandKind.DriveToEnd, out _), Is.False);
      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(new SwivelCustomConfig { Mode = SwivelMode.TargetWind }, MotionState.AtStart, false, MechanismSwivelCommandKind.DriveToEnd, out _), Is.False);
    });

    // Looping swivel: DriveToEnd starts loop, DriveToStart cancels loop and returns to Start
    var loopCfg = new SwivelCustomConfig
    {
      Mode = SwivelMode.Move,
      ActivationTrigger = SwivelActivationTrigger.Manual,
      LoopMode = SwivelLoopMode.Infinite
    };

    Assert.Multiple(() =>
    {
      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(loopCfg, MotionState.AtStart, false, MechanismSwivelCommandKind.DriveToEnd, out var startLoop), Is.True);
      Assert.That(startLoop.Kind, Is.EqualTo(SwivelStationActionKind.StartLoop));
      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(loopCfg, MotionState.ToTarget, true, MechanismSwivelCommandKind.DriveToEnd, out _), Is.False);

      Assert.That(SwivelStationTriggerCore.TryResolveMechanismCommandAction(loopCfg, MotionState.ToTarget, true, MechanismSwivelCommandKind.DriveToStart, out var cancelLoop), Is.True);
      Assert.That(cancelLoop.Kind, Is.EqualTo(SwivelStationActionKind.CancelLoopAndReturn));
    });
  }
}
