using System;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class MechanismAndHotkeysTests
{
  // =========================================================================
  // MechanismSwitchCore
  // =========================================================================

  [TestCase(MechanismAction.SwivelActivateMode, true)]
  [TestCase(MechanismAction.SwivelEditMode, true)]
  [TestCase(MechanismAction.None, false)]
  [TestCase(MechanismAction.CommandsHud, false)]
  [TestCase(MechanismAction.CreativeMode, false)]
  [TestCase(MechanismAction.ColliderEditMode, false)]
  [TestCase(MechanismAction.VehicleDock, false)]
  [TestCase(MechanismAction.FireCannonGroup, false)]
  public void MechanismSwitch_IsSwivelAction_ClassifiesActions(MechanismAction action, bool expected)
  {
    Assert.That(MechanismSwitchCore.IsSwivelAction(action), Is.EqualTo(expected));
  }

  [Test]
  public void MechanismSwitch_ResolveIntendedAction_ExistingSwivelAction_VerifiesSwivel()
  {
    var decision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId: 42,
      selectedAction: MechanismAction.SwivelActivateMode,
      hasClosestSwivel: false,
      closestSwivelDistance: float.PositiveInfinity,
      parentComponentName: null,
      defaultAction: MechanismAction.CommandsHud);

    Assert.That(decision.Kind, Is.EqualTo(MechanismIntendedActionKind.VerifyExistingSwivel));
    Assert.That(decision.Action, Is.EqualTo(MechanismAction.SwivelActivateMode));
    Assert.That(decision.ShouldBindParentSwivel, Is.False);
  }

  [Test]
  public void MechanismSwitch_ResolveIntendedAction_ExistingNonSwivelAction_KeepsExisting()
  {
    var decision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId: 0,
      selectedAction: MechanismAction.VehicleDock,
      hasClosestSwivel: true,
      closestSwivelDistance: 0.2f,
      parentComponentName: PrefabNames.SwivelPrefabName,
      defaultAction: MechanismAction.CommandsHud);

    Assert.That(decision.Kind, Is.EqualTo(MechanismIntendedActionKind.KeepExisting));
    Assert.That(decision.Action, Is.EqualTo(MechanismAction.VehicleDock));
  }

  [Test]
  public void MechanismSwitch_ResolveIntendedAction_TargetSwivelIdSetWithNoneAction_KeepsExisting()
  {
    var decision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId: 99,
      selectedAction: MechanismAction.None,
      hasClosestSwivel: false,
      closestSwivelDistance: float.PositiveInfinity,
      parentComponentName: null,
      defaultAction: MechanismAction.CommandsHud);

    Assert.That(decision.Kind, Is.EqualTo(MechanismIntendedActionKind.KeepExisting));
    Assert.That(decision.Action, Is.EqualTo(MechanismAction.None));
  }

  [Test]
  public void MechanismSwitch_ResolveIntendedAction_NearbySwivelWithinRange_BindsClosestSwivel()
  {
    var decision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId: 0,
      selectedAction: MechanismAction.None,
      hasClosestSwivel: true,
      closestSwivelDistance: 0.99f,
      parentComponentName: PrefabNames.WaterVehicleShip,
      defaultAction: MechanismAction.CommandsHud);

    Assert.That(decision.Kind, Is.EqualTo(MechanismIntendedActionKind.BindClosestSwivel));
    Assert.That(decision.Action, Is.EqualTo(MechanismAction.SwivelActivateMode));
  }

  [Test]
  public void MechanismSwitch_ResolveIntendedAction_NearbySwivelAtExactBoundary_FallsThroughToParent()
  {
    var decision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId: 0,
      selectedAction: MechanismAction.None,
      hasClosestSwivel: true,
      closestSwivelDistance: MechanismSwitchCore.NearbySwivelMaxDistance,
      parentComponentName: PrefabNames.SwivelPrefabName,
      defaultAction: MechanismAction.CreativeMode);

    Assert.That(decision.Kind, Is.EqualTo(MechanismIntendedActionKind.BindParentSwivel));
    Assert.That(decision.Action, Is.EqualTo(MechanismAction.SwivelActivateMode));
    Assert.That(decision.ShouldBindParentSwivel, Is.True);
  }

  [Test]
  public void MechanismSwitch_ResolveIntendedAction_VehicleParent_SelectsCommandsHud()
  {
    var decision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId: 0,
      selectedAction: MechanismAction.None,
      hasClosestSwivel: false,
      closestSwivelDistance: float.PositiveInfinity,
      parentComponentName: PrefabNames.WaterVehicleShip,
      defaultAction: MechanismAction.CreativeMode);

    Assert.That(decision.Kind, Is.EqualTo(MechanismIntendedActionKind.SelectAction));
    Assert.That(decision.Action, Is.EqualTo(MechanismAction.CommandsHud));
  }

  [Test]
  public void MechanismSwitch_ResolveIntendedAction_UnrelatedOrNullParent_SelectsDefaultAction()
  {
    var unrelatedDecision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId: 0,
      selectedAction: MechanismAction.None,
      hasClosestSwivel: false,
      closestSwivelDistance: float.PositiveInfinity,
      parentComponentName: "SomeOtherPiece",
      defaultAction: MechanismAction.FireCannonGroup);

    var nullDecision = MechanismSwitchCore.ResolveIntendedAction(
      targetSwivelId: 0,
      selectedAction: MechanismAction.None,
      hasClosestSwivel: false,
      closestSwivelDistance: float.PositiveInfinity,
      parentComponentName: null,
      defaultAction: MechanismAction.ColliderEditMode);

    Assert.That(unrelatedDecision.Kind, Is.EqualTo(MechanismIntendedActionKind.SelectAction));
    Assert.That(unrelatedDecision.Action, Is.EqualTo(MechanismAction.FireCannonGroup));
    Assert.That(nullDecision.Kind, Is.EqualTo(MechanismIntendedActionKind.SelectAction));
    Assert.That(nullDecision.Action, Is.EqualTo(MechanismAction.ColliderEditMode));
  }

  [TestCase(0d, false)]
  [TestCase(1000d, false)]
  [TestCase(1000.1d, true)]
  public void MechanismSwitch_ShouldResetHoldTimer_RespectsTimeout(double elapsedMs, bool expected)
  {
    Assert.That(MechanismSwitchCore.ShouldResetHoldTimer(elapsedMs), Is.EqualTo(expected));
  }

  [TestCase(MechanismAction.SwivelActivateMode, true, true)]
  [TestCase(MechanismAction.SwivelActivateMode, false, false)]
  [TestCase(MechanismAction.SwivelEditMode, true, false)]
  [TestCase(MechanismAction.CommandsHud, false, false)]
  public void MechanismSwitch_CanTriggerHoldAction_ChecksSwivelAndAction(
    MechanismAction action,
    bool hasTargetSwivel,
    bool expected)
  {
    Assert.That(MechanismSwitchCore.CanTriggerHoldAction(action, hasTargetSwivel), Is.EqualTo(expected));
  }

  [TestCase(MechanismAction.FireCannonGroup, true, false, false, MechanismInteractionOutcome.FireCannonGroup)]
  [TestCase(MechanismAction.CommandsHud, true, false, false, MechanismInteractionOutcome.Ignore)]
  [TestCase(MechanismAction.SwivelActivateMode, true, true, false, MechanismInteractionOutcome.StartSwivelHoldTimer)]
  [TestCase(MechanismAction.SwivelActivateMode, true, true, true, MechanismInteractionOutcome.Ignore)]
  [TestCase(MechanismAction.CommandsHud, false, false, false, MechanismInteractionOutcome.Press)]
  [TestCase(MechanismAction.CommandsHud, false, true, false, MechanismInteractionOutcome.AltPress)]
  [TestCase(MechanismAction.CommandsHud, true, true, false, MechanismInteractionOutcome.AltPress)]
  public void MechanismSwitch_ResolveInteraction_RoutesCorrectly(
    MechanismAction action,
    bool hold,
    bool alt,
    bool isHoldTimerRunning,
    MechanismInteractionOutcome expected)
  {
    Assert.That(
      MechanismSwitchCore.ResolveInteraction(action, hold, alt, isHoldTimerRunning),
      Is.EqualTo(expected));
  }

  [TestCase(false, 0, false, false)]
  [TestCase(true, 0, false, true)]
  [TestCase(false, 123, false, true)]
  [TestCase(false, 0, true, true)]
  public void MechanismSwitch_IsCurrentlyDocked_ChecksAllConditions(
    bool hasVehicleParent,
    int parentId,
    bool forceDocked,
    bool expected)
  {
    Assert.That(
      MechanismSwitchCore.IsCurrentlyDocked(hasVehicleParent, parentId, forceDocked),
      Is.EqualTo(expected));
  }

  [Test]
  public void MechanismSwitch_ComputeDockBoxCastStartPoint_OffsetsByBoundsExtentsY()
  {
    var pos = new Vector3(10f, 5f, -3f);
    var bounds = new Bounds(Vector3.zero, new Vector3(4f, 6f, 8f));

    var startPoint = MechanismSwitchCore.ComputeDockBoxCastStartPoint(pos, bounds);

    Assert.That(startPoint, Is.EqualTo(new Vector3(10f, 8f, -3f)));
  }

  [TestCase(false, 0f, MechanismIkMode.ClearAndZeroWeight)]
  [TestCase(false, 0.5f, MechanismIkMode.WeightOnly)]
  [TestCase(true, 0f, MechanismIkMode.AttachAndWeight)]
  [TestCase(true, 0.75f, MechanismIkMode.AttachAndWeight)]
  public void MechanismSwitch_EvaluateIkMode_ReturnsExpectedMode(
    bool isToggleInProgress,
    float lerpedHandDistance,
    MechanismIkMode expected)
  {
    Assert.That(
      MechanismSwitchCore.EvaluateIkMode(isToggleInProgress, lerpedHandDistance),
      Is.EqualTo(expected));
  }

  [Test]
  public void MechanismSwitch_BuildHoverText_NonSwivelAction_FormatsBaseLinesOnly()
  {
    var text = MechanismSwitchCore.BuildHoverText(new MechanismHoverTextInput
    {
      SelectedAction = MechanismAction.CommandsHud,
      CurrentActionPrefix = "Action:",
      ActionLabel = "Commands HUD",
      AltActionLabel = "[Shift+E] Configure",
      AltHoldActionLabel = "[Hold Shift+E] Swivel UI",
      NoMechanismNearbyLabel = "No mechanism nearby",
      HasTargetSwivel = false,
      HasPowerConsumer = false
    });

    Assert.That(text, Is.EqualTo("Action: Commands HUD\n[Shift+E] Configure"));
  }

  [Test]
  public void MechanismSwitch_BuildHoverText_SwivelActivateWithoutTarget_ShowsAltHoldAndNoMechanism()
  {
    var text = MechanismSwitchCore.BuildHoverText(new MechanismHoverTextInput
    {
      SelectedAction = MechanismAction.SwivelActivateMode,
      CurrentActionPrefix = "Action:",
      ActionLabel = "Swivel",
      AltActionLabel = "[Shift+E] Configure",
      AltHoldActionLabel = "[Hold Shift+E] Swivel UI",
      NoMechanismNearbyLabel = "No mechanism nearby",
      HasTargetSwivel = false,
      HasPowerConsumer = false
    });

    Assert.That(
      text,
      Is.EqualTo("Action: Swivel\n[Shift+E] Configure\n[Hold Shift+E] Swivel UI\nNo mechanism nearby"));
  }

  [Test]
  public void MechanismSwitch_BuildHoverText_SwivelActivateWithPowerConsumer_IncludesPowerAndNetwork()
  {
    var text = MechanismSwitchCore.BuildHoverText(new MechanismHoverTextInput
    {
      SelectedAction = MechanismAction.SwivelActivateMode,
      CurrentActionPrefix = "Action:",
      ActionLabel = "Swivel",
      AltActionLabel = "[Shift+E] Configure",
      AltHoldActionLabel = "[Hold Shift+E] Swivel UI",
      NoMechanismNearbyLabel = "No mechanism nearby",
      HasTargetSwivel = true,
      HasPowerConsumer = true,
      RequiredPowerStatus = "Powered",
      NetworkPowerStatus = "\nNetwork: 100/100"
    });

    Assert.That(
      text,
      Is.EqualTo("Action: Swivel\n[Shift+E] Configure\n[Hold Shift+E] Swivel UI\n[Powered]\nNetwork: 100/100"));
  }

  [Test]
  public void MechanismSwitch_BuildHoverText_SwivelEditWithTargetAndPower_OmitsAltHoldAndNetwork()
  {
    var text = MechanismSwitchCore.BuildHoverText(new MechanismHoverTextInput
    {
      SelectedAction = MechanismAction.SwivelEditMode,
      CurrentActionPrefix = "Action:",
      ActionLabel = "Swivel Edit",
      AltActionLabel = "[Shift+E] Configure",
      AltHoldActionLabel = "[Hold Shift+E] Swivel UI",
      NoMechanismNearbyLabel = "No mechanism nearby",
      HasTargetSwivel = true,
      HasPowerConsumer = true,
      RequiredPowerStatus = "No Power",
      NetworkPowerStatus = "\nNetwork: 0/100"
    });

    Assert.That(text, Is.EqualTo("Action: Swivel Edit\n[Shift+E] Configure\n[No Power]"));
  }

  // =========================================================================
  // CannonFiringHotkeysCore
  // =========================================================================

  [Test]
  public void CannonHotkeys_InitialState_HasExpectedDefaults()
  {
    var core = new CannonFiringHotkeysCore();

    Assert.That(core.LastManualGroup, Is.EqualTo(CannonDirectionGroup.Forward));
    Assert.That(core.GetGroupTilt(CannonDirectionGroup.Forward), Is.EqualTo(CannonFiringHotkeysCore.DefaultTiltDegrees));
    Assert.That(core.GetGroupTilt(CannonDirectionGroup.Left), Is.EqualTo(CannonFiringHotkeysCore.DefaultTiltDegrees));
    Assert.That(core.GetGroupTilt(CannonDirectionGroup.Right), Is.EqualTo(CannonFiringHotkeysCore.DefaultTiltDegrees));
    Assert.That(core.GetGroupTilt(CannonDirectionGroup.Back), Is.EqualTo(CannonFiringHotkeysCore.DefaultTiltDegrees));
    Assert.That(core.GetGroupTilt((CannonDirectionGroup)999), Is.EqualTo(CannonFiringHotkeysCore.DefaultTiltDegrees));
    Assert.That(core.GetHoldStartTime(CannonDirectionGroup.Forward), Is.EqualTo(-1f));
    Assert.That(core.GetHoldStartTime((CannonDirectionGroup)999), Is.EqualTo(-1f));
  }

  [Test]
  public void CannonHotkeys_SetGroup_OnlyReportsChangeWhenGroupDiffers()
  {
    var core = new CannonFiringHotkeysCore();

    Assert.That(core.SetGroup(CannonDirectionGroup.Forward), Is.False);
    Assert.That(core.SetGroup(CannonDirectionGroup.Left), Is.True);
    Assert.That(core.LastManualGroup, Is.EqualTo(CannonDirectionGroup.Left));
    Assert.That(core.SetGroup(CannonDirectionGroup.Left), Is.False);
  }

  [Test]
  public void CannonHotkeys_OnGroupPressedAndReleased_TapFires_HoldDoesNotFire()
  {
    var core = new CannonFiringHotkeysCore();

    var changed = core.OnGroupPressed(CannonDirectionGroup.Right, 10.0f);
    Assert.That(changed, Is.True);
    Assert.That(core.LastManualGroup, Is.EqualTo(CannonDirectionGroup.Right));
    Assert.That(core.GetHoldStartTime(CannonDirectionGroup.Right), Is.EqualTo(10.0f));

    // Short tap at exact threshold fires
    Assert.That(core.OnGroupReleased(CannonDirectionGroup.Right, 10.5f, 0.5f), Is.True);
    Assert.That(core.GetHoldStartTime(CannonDirectionGroup.Right), Is.EqualTo(-1f));

    // Long hold beyond threshold does not fire
    Assert.That(core.OnGroupPressed(CannonDirectionGroup.Right, 20.0f), Is.False);
    Assert.That(core.OnGroupReleased(CannonDirectionGroup.Right, 20.6f, 0.5f), Is.False);
    Assert.That(core.GetHoldStartTime(CannonDirectionGroup.Right), Is.EqualTo(-1f));
  }

  [Test]
  public void CannonHotkeys_OnGroupReleased_WithoutPriorPress_DoesNotFire()
  {
    var core = new CannonFiringHotkeysCore();

    Assert.That(core.OnGroupReleased(CannonDirectionGroup.Back, 0.1f, 0.5f), Is.False);
    Assert.That(core.GetHoldStartTime(CannonDirectionGroup.Back), Is.EqualTo(-1f));
  }

  [Test]
  public void CannonHotkeys_OnGroupReleased_NegativeElapsedTime_DoesNotFire()
  {
    var core = new CannonFiringHotkeysCore();
    core.OnGroupPressed(CannonDirectionGroup.Left, 10.0f);

    Assert.That(core.OnGroupReleased(CannonDirectionGroup.Left, 9.5f, 0.5f), Is.False);
    Assert.That(core.GetHoldStartTime(CannonDirectionGroup.Left), Is.EqualTo(-1f));
  }

  [Test]
  public void CannonHotkeys_AdjustManualGroupTilt_ClampsToMinAndMaxPerGroup()
  {
    var core = new CannonFiringHotkeysCore();

    var up = core.AdjustManualGroupTilt(CannonDirectionGroup.Forward, 50f, -35f, 35f);
    var down = core.AdjustManualGroupTilt(CannonDirectionGroup.Back, -100f, -35f, 35f);
    var mid = core.AdjustManualGroupTilt(CannonDirectionGroup.Left, 5f, -35f, 35f);

    Assert.That(up, Is.EqualTo(35f));
    Assert.That(down, Is.EqualTo(-35f));
    Assert.That(mid, Is.EqualTo(20f));
    Assert.That(core.GetGroupTilt(CannonDirectionGroup.Right), Is.EqualTo(15f));
  }

  [TestCase(0f, 2f, 0f)]
  [TestCase(0.01f, 2f, 0f)]
  [TestCase(-0.01f, 2f, 0f)]
  [TestCase(0.5f, 2f, 2f)]
  [TestCase(-0.5f, 2f, -2f)]
  public void CannonHotkeys_ComputeScrollTiltDelta_AppliesDeadzoneAndStep(
    float scrollY,
    float tiltStep,
    float expected)
  {
    Assert.That(
      CannonFiringHotkeysCore.ComputeScrollTiltDelta(scrollY, tiltStep),
      Is.EqualTo(expected));
  }

  [TestCase(0f, 30f, 0.1f, 0f)]
  [TestCase(0.2f, 30f, 0.1f, 0f)]
  [TestCase(-0.2f, 30f, 0.1f, 0f)]
  [TestCase(0.5f, 30f, 0.1f, 1.5f)]
  [TestCase(-1.0f, 30f, 0.5f, -15f)]
  public void CannonHotkeys_ComputeStickTiltDelta_AppliesDeadzoneAndSpeed(
    float stickY,
    float tiltSpeed,
    float deltaTime,
    float expected)
  {
    Assert.That(
      CannonFiringHotkeysCore.ComputeStickTiltDelta(stickY, tiltSpeed, deltaTime),
      Is.EqualTo(expected).Within(1e-5f));
  }

  [TestCase(false, false, 2f, 0.5f, 0f)]
  [TestCase(true, false, 2f, 0.5f, 1f)]
  [TestCase(false, true, 2f, 0.5f, -1f)]
  [TestCase(true, true, 2f, 0.5f, 0f)]
  public void CannonHotkeys_ComputeDpadHoldTiltDelta_CombinesDirections(
    bool upHeld,
    bool downHeld,
    float tiltStep,
    float deltaTime,
    float expected)
  {
    Assert.That(
      CannonFiringHotkeysCore.ComputeDpadHoldTiltDelta(upHeld, downHeld, tiltStep, deltaTime),
      Is.EqualTo(expected).Within(1e-5f));
  }

  [TestCase(CannonDirectionGroup.Forward, -1, CannonDirectionGroup.Right)]
  [TestCase(CannonDirectionGroup.Right, -1, CannonDirectionGroup.Left)]
  [TestCase(CannonDirectionGroup.Left, -1, CannonDirectionGroup.Back)]
  [TestCase(CannonDirectionGroup.Back, -1, CannonDirectionGroup.Forward)]
  [TestCase(CannonDirectionGroup.Forward, 1, CannonDirectionGroup.Back)]
  [TestCase(CannonDirectionGroup.Back, 1, CannonDirectionGroup.Left)]
  [TestCase(CannonDirectionGroup.Left, 1, CannonDirectionGroup.Right)]
  [TestCase(CannonDirectionGroup.Right, 1, CannonDirectionGroup.Forward)]
  public void CannonHotkeys_GetNextGroup_CyclesAllDirections(
    CannonDirectionGroup current,
    int dir,
    CannonDirectionGroup expected)
  {
    Assert.That(CannonFiringHotkeysCore.GetNextGroup(current, dir), Is.EqualTo(expected));
  }

  [Test]
  public void CannonHotkeys_GetNextGroup_InvalidDirOrGroup_Throws()
  {
    Assert.Throws<ArgumentException>(() => CannonFiringHotkeysCore.GetNextGroup(CannonDirectionGroup.Forward, 0));
    Assert.Throws<ArgumentException>(() => CannonFiringHotkeysCore.GetNextGroup(CannonDirectionGroup.Forward, 2));
    Assert.Throws<ArgumentOutOfRangeException>(() => CannonFiringHotkeysCore.GetNextGroup((CannonDirectionGroup)999, -1));
    Assert.Throws<ArgumentOutOfRangeException>(() => CannonFiringHotkeysCore.GetNextGroup((CannonDirectionGroup)999, 1));
  }
}
