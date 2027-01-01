using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class SwivelPanelStateTests
{
  [Test]
  public void Open_ResetsTabUnsavedAndStatusState()
  {
    var state = new SwivelPanelState();
    state.MarkConnectionEdited();
    state.MarkConfigEdited();
    state.SetStatus("Error: stale", true);

    state.Open(SwivelPanelTab.Config);

    Assert.Multiple(() =>
    {
      Assert.That(state.ActiveTab, Is.EqualTo(SwivelPanelTab.Config));
      Assert.That(state.HasUnsavedConnectionChanges, Is.False);
      Assert.That(state.HasUnsavedConfigChanges, Is.False);
      Assert.That(state.StatusMessage, Is.EqualTo(string.Empty));
      Assert.That(state.StatusIsError, Is.False);
    });
  }

  [Test]
  public void SetStatus_HandlesNullEmptySuccessAndError()
  {
    var state = new SwivelPanelState();

    state.SetStatus("Saved", false);
    Assert.That(state.StatusMessage, Is.EqualTo("Saved"));
    Assert.That(state.StatusIsError, Is.False);

    state.SetStatus("Error: Invalid", true);
    Assert.That(state.StatusMessage, Is.EqualTo("Error: Invalid"));
    Assert.That(state.StatusIsError, Is.True);

    state.SetStatus(null, true);
    Assert.That(state.StatusMessage, Is.EqualTo(string.Empty));
    Assert.That(state.StatusIsError, Is.False);
  }

  [Test]
  public void SelectingTabs_PreservesIndependentDirtyState()
  {
    var state = new SwivelPanelState();

    state.MarkConnectionEdited();
    state.SelectTab(SwivelPanelTab.Config);
    state.MarkConfigEdited();
    state.MarkConnectionSaved();

    Assert.Multiple(() =>
    {
      Assert.That(state.ActiveTab, Is.EqualTo(SwivelPanelTab.Config));
      Assert.That(state.HasUnsavedConnectionChanges, Is.False);
      Assert.That(state.HasUnsavedConfigChanges, Is.True);
      state.MarkConfigSaved();
      Assert.That(state.HasUnsavedConfigChanges, Is.False);
    });
  }

  [TestCase(false, 0, false, SwivelConfigUnavailableReason.NoMechanismContext)]
  [TestCase(true, 0, false, SwivelConfigUnavailableReason.NoSwivelSelected)]
  [TestCase(true, 42, false, SwivelConfigUnavailableReason.SwivelUnavailable)]
  [TestCase(false, 42, false, SwivelConfigUnavailableReason.SwivelUnavailable)]
  [TestCase(true, 42, true, SwivelConfigUnavailableReason.None)]
  [TestCase(false, 0, true, SwivelConfigUnavailableReason.None)]
  public void GetConfigUnavailableReason_ExplainsConnectionState(
    bool hasMechanismContext,
    int selectedSwivelId,
    bool hasResolvedSwivel,
    SwivelConfigUnavailableReason expected)
  {
    Assert.That(
      SwivelPanelState.GetConfigUnavailableReason(hasMechanismContext, selectedSwivelId, hasResolvedSwivel),
      Is.EqualTo(expected));
  }

  [TestCase(MechanismAction.SwivelActivateMode, true)]
  [TestCase(MechanismAction.SwivelEditMode, true)]
  [TestCase(MechanismAction.CommandsHud, false)]
  [TestCase(MechanismAction.CreativeMode, false)]
  [TestCase(MechanismAction.ColliderEditMode, false)]
  [TestCase(MechanismAction.None, false)]
  [TestCase(MechanismAction.VehicleDock, false)]
  [TestCase(MechanismAction.FireCannonGroup, false)]
  public void UsesSwivelConnection_MatchesSwivelModes(MechanismAction action, bool expected)
  {
    Assert.That(SwivelPanelState.UsesSwivelConnection(action), Is.EqualTo(expected));
  }

  [TestCase(false, MechanismAction.None, true)]
  [TestCase(false, MechanismAction.CommandsHud, true)]
  [TestCase(true, MechanismAction.SwivelActivateMode, true)]
  [TestCase(true, MechanismAction.SwivelEditMode, true)]
  [TestCase(true, MechanismAction.None, false)]
  [TestCase(true, MechanismAction.CommandsHud, false)]
  [TestCase(true, MechanismAction.CreativeMode, false)]
  [TestCase(true, MechanismAction.ColliderEditMode, false)]
  [TestCase(true, MechanismAction.VehicleDock, false)]
  [TestCase(true, MechanismAction.FireCannonGroup, false)]
  public void ShowsSwivelConfigTab_RequiresSwivelContext(bool hasMechanismContext, MechanismAction action, bool expected)
  {
    Assert.That(SwivelPanelState.ShowsSwivelConfigTab(hasMechanismContext, action), Is.EqualTo(expected));
  }

  [TestCase(0, 1f)]
  [TestCase(1, 2f)]
  [TestCase(2, 3f)]
  [TestCase(10, 3f)]
  public void AxisValue_ReadsAndUpdatesTheSelectedComponent(int axis, float expected)
  {
    var value = new Vector3(1f, 2f, 3f);

    Assert.That(SwivelPanelState.GetAxisValue(value, axis), Is.EqualTo(expected));
    Assert.That(SwivelPanelState.GetAxisValue(
      SwivelPanelState.SetAxisValue(value, axis, 9f), axis),
      Is.EqualTo(9f));
  }

  [Test]
  public void ToggleHingeAxis_FlipsSingleAxisWithoutClearingOthers()
  {
    var axes = HingeAxis.Y;
    axes = SwivelPanelState.ToggleHingeAxis(axes, HingeAxis.X);
    Assert.That(axes, Is.EqualTo(HingeAxis.X | HingeAxis.Y));

    axes = SwivelPanelState.ToggleHingeAxis(axes, HingeAxis.Z);
    Assert.That(axes, Is.EqualTo(HingeAxis.X | HingeAxis.Y | HingeAxis.Z));

    axes = SwivelPanelState.ToggleHingeAxis(axes, HingeAxis.Y);
    Assert.That(axes, Is.EqualTo(HingeAxis.X | HingeAxis.Z));
  }

  [Test]
  public void NormalizeSliderValue_ClampsRoundsAndHandlesNonFiniteInputs()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelPanelState.NormalizeSliderValue(10.3f, 1f, 100f, 0.5f), Is.EqualTo(10.5f));
      Assert.That(SwivelPanelState.NormalizeSliderValue(-20f, 1f, 100f, 0.5f), Is.EqualTo(1f));
      Assert.That(SwivelPanelState.NormalizeSliderValue(999f, 1f, 100f, 0.5f), Is.EqualTo(100f));
      Assert.That(SwivelPanelState.NormalizeSliderValue(float.NaN, 1f, 100f, 0.5f), Is.EqualTo(1f));
      Assert.That(SwivelPanelState.NormalizeSliderValue(float.PositiveInfinity, 1f, 100f, 0.5f), Is.EqualTo(1f));
      Assert.That(SwivelPanelState.NormalizeSliderValue(12.34f, 0f, 100f, 0f), Is.EqualTo(12.34f).Within(1e-4f));
      Assert.That(SwivelPanelState.NormalizeSliderValue(5f, float.NaN, float.NaN, 1f), Is.EqualTo(0f));
    });
  }

  [Test]
  public void ClampPanelAnchoredPosition_PreventsOffscreenTopRightAndHandlesZeroInitialRect()
  {
    // Regression: legacy top-right coordinates (1400, 800) must clamp safely inside 1920x1080 canvas
    var clamped = SwivelPanelState.ClampPanelAnchoredPosition(
      anchoredPosition: new Vector2(1400f, 800f),
      rectSize: Vector2.zero,
      sizeDelta: new Vector2(980f, 760f),
      parentRectSize: Vector2.zero);

    // maxOffsetX = (1920 - 980) / 2 - 8 = 462, maxOffsetY = (1080 - 760) / 2 - 8 = 152
    Assert.That(clamped.x, Is.EqualTo(462f).Within(1e-3f));
    Assert.That(clamped.y, Is.EqualTo(152f).Within(1e-3f));

    // When both rectSize and parentRectSize are valid, they are used directly
    var customClamped = SwivelPanelState.ClampPanelAnchoredPosition(
      anchoredPosition: new Vector2(-999f, -999f),
      rectSize: new Vector2(800f, 600f),
      sizeDelta: new Vector2(980f, 760f),
      parentRectSize: new Vector2(1600f, 900f));

    // maxOffsetX = (1600 - 800) / 2 - 8 = 392, maxOffsetY = (900 - 600) / 2 - 8 = 142
    Assert.That(customClamped.x, Is.EqualTo(-392f).Within(1e-3f));
    Assert.That(customClamped.y, Is.EqualTo(-142f).Within(1e-3f));

    // Zero/invalid rectSize and sizeDelta fall back to default panel dimensions
    var fallback = SwivelPanelState.ClampPanelAnchoredPosition(
      anchoredPosition: new Vector2(float.NaN, 5000f),
      rectSize: Vector2.zero,
      sizeDelta: Vector2.zero,
      parentRectSize: new Vector2(1920f, 1080f));
    Assert.That(fallback.x, Is.EqualTo(0f));
    Assert.That(fallback.y, Is.EqualTo(152f).Within(1e-3f));
  }

  [TestCase(10, 10, false, false)]
  [TestCase(11, 10, true, false)]
  [TestCase(11, 10, false, true)]
  public void CanCloseOnEscape_RespectsOpenFrameAndConsole(
    int currentFrame,
    int openedFrame,
    bool consoleVisible,
    bool expected)
  {
    Assert.That(SwivelPanelState.CanCloseOnEscape(currentFrame, openedFrame, consoleVisible), Is.EqualTo(expected));
  }

  [Test]
  public void FormatSwivelRowLabel_FormatsDistanceIdNameAndSelectedIndicator()
  {
    Assert.That(SwivelPanelState.FormatSwivelRowLabel(42, 3.45f, false), Is.EqualTo("3.5m · Swivel #42"));
    Assert.That(SwivelPanelState.FormatSwivelRowLabel(42, 3.45f, true), Is.EqualTo("[SELECTED] 3.5m · Swivel #42"));
    Assert.That(SwivelPanelState.FormatSwivelRowLabel(42, 3.45f, false, "Cargo Ramp"), Is.EqualTo("3.5m · Cargo Ramp (#42)"));
    Assert.That(SwivelPanelState.FormatSwivelRowLabel(42, 3.45f, true, "  Cargo Ramp "), Is.EqualTo("[SELECTED] 3.5m · Cargo Ramp (#42)"));
    Assert.That(SwivelPanelState.FormatSwivelRowLabel(7, float.NaN, false), Is.EqualTo("0.0m · Swivel #7"));
    Assert.That(SwivelPanelState.FormatSwivelRowLabel(7, -5f, false), Is.EqualTo("0.0m · Swivel #7"));

    Assert.That(SwivelPanelState.FormatSwivelSelectionSummary(0, null, "No Connection"), Is.EqualTo("No Connection"));
    Assert.That(SwivelPanelState.FormatSwivelSelectionSummary(42, null), Is.EqualTo("Selected: Swivel #42"));
    Assert.That(SwivelPanelState.FormatSwivelSelectionSummary(42, "Cargo Ramp"), Is.EqualTo("Selected: Cargo Ramp (#42)"));
  }

  [Test]
  public void FilterAndSortSwivelOptions_SupportsClosestFirstDescendingSearchByNameAndTieBreaking()
  {
    var options = new List<SwivelConnectionOption>
    {
      new(30, 12.0f, SwivelPanelState.FormatSwivelRowLabel(30, 12.0f, false, "Stern Gate"), false, "Stern Gate"),
      new(10, 5.0f, SwivelPanelState.FormatSwivelRowLabel(10, 5.0f, false, "Bow Ramp"), false, "Bow Ramp"),
      new(20, 5.0f, SwivelPanelState.FormatSwivelRowLabel(20, 5.0f, true), true),
      new(5, float.NaN, SwivelPanelState.FormatSwivelRowLabel(5, float.NaN, false), false)
    };

    Assert.That(SwivelPanelState.FilterAndSortSwivelOptions(null, null), Is.Empty);
    Assert.That(SwivelPanelState.FilterAndSortSwivelOptions(new List<SwivelConnectionOption>(), new GuiListState()), Is.Empty);

    var state = new GuiListState(sortAscending: true);
    var asc = SwivelPanelState.FilterAndSortSwivelOptions(options, state);
    Assert.That(asc.ConvertAll(x => x.PersistentId), Is.EqualTo(new[] { 10, 20, 30, 5 }));

    state.ToggleSortDirection();
    var desc = SwivelPanelState.FilterAndSortSwivelOptions(options, state);
    Assert.That(desc.ConvertAll(x => x.PersistentId), Is.EqualTo(new[] { 5, 30, 10, 20 }));

    state.SetSearchQuery("  20 ");
    var filtered = SwivelPanelState.FilterAndSortSwivelOptions(options, state);
    Assert.That(filtered.ConvertAll(x => x.PersistentId), Is.EqualTo(new[] { 20 }));

    state.SetSearchQuery("stern gate");
    var filteredByName = SwivelPanelState.FilterAndSortSwivelOptions(options, state);
    Assert.That(filteredByName.ConvertAll(x => x.PersistentId), Is.EqualTo(new[] { 30 }));
  }

  [Test]
  public void StatusFormatters_FormatReleaseDebugAndErrorToasts()
  {
    Assert.Multiple(() =>
    {
      Assert.That(
        SwivelPanelState.FormatConnectionSavedStatus(MechanismAction.SwivelActivateMode, 42, isDebugBuild: false),
        Is.EqualTo("Saved"));
      Assert.That(
        SwivelPanelState.FormatConnectionSavedStatus(MechanismAction.SwivelActivateMode, 42, isDebugBuild: true, "Saved"),
        Is.EqualTo("Saved (action=SwivelActivateMode, swivelId=42)"));

      Assert.That(
        SwivelPanelState.FormatConfigSavedStatus(
          SwivelMode.Rotate, 12.5f, HingeAxis.Y, new Vector3(0f, 90f, 0f), Vector3.zero, isDebugBuild: false),
        Is.EqualTo("Saved"));
      Assert.That(
        SwivelPanelState.FormatConfigSavedStatus(
          SwivelMode.Move, 15f, HingeAxis.None, Vector3.zero, new Vector3(1f, 2.5f, -3f), isDebugBuild: true, "Saved"),
        Is.EqualTo("Saved (mode=Move, speed=15, axes=None, euler=0/0/0, offset=1/2.5/-3)"));

      Assert.That(SwivelPanelState.FormatErrorStatus("Error", "No swivel"), Is.EqualTo("Error: No swivel"));
      Assert.That(SwivelPanelState.FormatErrorStatus(null, "  "), Is.EqualTo("Error: Unknown error"));

      var fullConfig = new SwivelCustomConfig
      {
        SwivelName = "Cargo Gate",
        Mode = SwivelMode.Rotate,
        InterpolationSpeed = 20f,
        HingeAxes = HingeAxis.Y,
        StartPosition = new Vector3(1f, 2f, 3f),
        StartEuler = new Vector3(0f, 45f, 0f),
        MaxEuler = new Vector3(0f, 270f, 0f),
        MovementOffset = Vector3.zero,
        ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
        StationDockedState = SwivelStationDockedState.AtStart,
        LoopMode = SwivelLoopMode.MaxLoops,
        MaxLoops = 4,
        LoopDelayMode = SwivelLoopDelayMode.Delayed,
        LoopDelaySeconds = 2.5f
      };

      Assert.That(SwivelPanelState.FormatConfigSavedStatus(fullConfig, isDebugBuild: false), Is.EqualTo("Saved"));
      var debugFull = SwivelPanelState.FormatConfigSavedStatus(fullConfig, isDebugBuild: true, "Saved");
      Assert.That(debugFull, Does.Contain("name=Cargo Gate"));
      Assert.That(debugFull, Does.Contain("startPos=1/2/3"));
      Assert.That(debugFull, Does.Contain("startRot=0/45/0"));
      Assert.That(debugFull, Does.Contain("trigger=VehicleStationDock/AtStart"));
      Assert.That(debugFull, Does.Contain("loop=MaxLoops/4/Delayed/2.5s"));
    });
  }

  [Test]
  public void StationTriggerDescriptionsAndVisibilityHelpers_MatchConfigState()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelPanelState.ShowsActivationAndLoopSettings(SwivelMode.Rotate), Is.True);
      Assert.That(SwivelPanelState.ShowsActivationAndLoopSettings(SwivelMode.Move), Is.True);
      Assert.That(SwivelPanelState.ShowsActivationAndLoopSettings(SwivelMode.TargetWind), Is.False);
      Assert.That(SwivelPanelState.ShowsActivationAndLoopSettings(SwivelMode.None), Is.False);

      Assert.That(SwivelPanelState.ShowsStartPoseSettings(SwivelMode.None), Is.False);
      Assert.That(SwivelPanelState.ShowsStartPoseSettings(SwivelMode.Rotate), Is.True);
      Assert.That(SwivelPanelState.ShowsStartPoseSettings(SwivelMode.Move), Is.True);
      Assert.That(SwivelPanelState.ShowsStartPoseSettings(SwivelMode.TargetWind), Is.True);

      Assert.That(
        SwivelPanelState.FormatStationTriggerDescription(SwivelStationDockedState.AtTarget, SwivelLoopMode.None),
        Does.Contain("Arriving").And.Contain("Target"));
      Assert.That(
        SwivelPanelState.FormatStationTriggerDescription(SwivelStationDockedState.AtStart, SwivelLoopMode.None),
        Does.Contain("Arriving").And.Contain("Start"));
      Assert.That(
        SwivelPanelState.FormatStationTriggerDescription(SwivelStationDockedState.AtTarget, SwivelLoopMode.Infinite),
        Does.Contain("starts looping"));
      Assert.That(
        SwivelPanelState.FormatStationTriggerDescription(SwivelStationDockedState.AtStart, SwivelLoopMode.MaxLoops),
        Does.Contain("Exiting").And.Contain("starts looping"));
    });
  }

  [Test]
  public void MultiSwivelHelpers_CycleTargetMode_Labels_Descriptions_Summary_AndSavedStatus()
  {
    Assert.Multiple(() =>
    {
      Assert.That(SwivelPanelState.CycleTargetMode(MechanismSwivelTargetMode.StartToEnd), Is.EqualTo(MechanismSwivelTargetMode.EndToStart));
      Assert.That(SwivelPanelState.CycleTargetMode(MechanismSwivelTargetMode.EndToStart), Is.EqualTo(MechanismSwivelTargetMode.ToggleCurrent));
      Assert.That(SwivelPanelState.CycleTargetMode(MechanismSwivelTargetMode.ToggleCurrent), Is.EqualTo(MechanismSwivelTargetMode.ForceToEnd));
      Assert.That(SwivelPanelState.CycleTargetMode(MechanismSwivelTargetMode.ForceToEnd), Is.EqualTo(MechanismSwivelTargetMode.ForceToStart));
      Assert.That(SwivelPanelState.CycleTargetMode(MechanismSwivelTargetMode.ForceToStart), Is.EqualTo(MechanismSwivelTargetMode.StartToEnd));

      Assert.That(SwivelPanelState.FormatTriggerModeLabel(MechanismSwivelTriggerMode.SyncAll), Is.EqualTo("Sync All"));
      Assert.That(SwivelPanelState.FormatTriggerModeLabel(MechanismSwivelTriggerMode.ToggleCurrent), Is.EqualTo("Toggle Each"));
      Assert.That(SwivelPanelState.FormatTriggerModeLabel(MechanismSwivelTriggerMode.CustomPerSwivel), Is.EqualTo("Custom States"));

      Assert.That(SwivelPanelState.FormatTriggerModeDescription(MechanismSwivelTriggerMode.SyncAll), Does.Contain("lockstep"));
      Assert.That(SwivelPanelState.FormatTriggerModeDescription(MechanismSwivelTriggerMode.ToggleCurrent), Does.Contain("independently"));
      Assert.That(SwivelPanelState.FormatTriggerModeDescription(MechanismSwivelTriggerMode.CustomPerSwivel), Does.Contain("configured behavior"));

      Assert.That(SwivelPanelState.FormatTargetModeLabel(MechanismSwivelTargetMode.StartToEnd), Is.EqualTo("Start -> End"));
      Assert.That(SwivelPanelState.FormatTargetModeLabel(MechanismSwivelTargetMode.EndToStart), Is.EqualTo("End -> Start"));
      Assert.That(SwivelPanelState.FormatTargetModeLabel(MechanismSwivelTargetMode.ToggleCurrent), Is.EqualTo("Toggle"));
      Assert.That(SwivelPanelState.FormatTargetModeLabel(MechanismSwivelTargetMode.ForceToEnd), Is.EqualTo("Force End"));
      Assert.That(SwivelPanelState.FormatTargetModeLabel(MechanismSwivelTargetMode.ForceToStart), Is.EqualTo("Force Start"));

      Assert.That(
        SwivelPanelState.FormatMultiSwivelSelectionSummary(null, MechanismSwivelTriggerMode.SyncAll, null, "No Connection"),
        Is.EqualTo("No Connection"));
      Assert.That(
        SwivelPanelState.FormatMultiSwivelSelectionSummary(
          new[] { new MechanismSwivelTargetEntry(42, MechanismSwivelTargetMode.StartToEnd) },
          MechanismSwivelTriggerMode.SyncAll,
          id => id == 42 ? "Bow Gate" : null),
        Is.EqualTo("Selected: Bow Gate (#42)"));
      Assert.That(
        SwivelPanelState.FormatMultiSwivelSelectionSummary(
          new[]
          {
            new MechanismSwivelTargetEntry(1, MechanismSwivelTargetMode.StartToEnd),
            new MechanismSwivelTargetEntry(2, MechanismSwivelTargetMode.EndToStart)
          },
          MechanismSwivelTriggerMode.CustomPerSwivel),
        Is.EqualTo("2 Swivels Connected (Custom States)"));

      Assert.That(
        SwivelPanelState.FormatConnectionSavedStatus(MechanismAction.SwivelActivateMode, 2, MechanismSwivelTriggerMode.SyncAll, 101, isDebugBuild: false),
        Is.EqualTo("Saved"));
      Assert.That(
        SwivelPanelState.FormatConnectionSavedStatus(MechanismAction.SwivelActivateMode, 2, MechanismSwivelTriggerMode.CustomPerSwivel, 101, isDebugBuild: true),
        Is.EqualTo("Saved (action=SwivelActivateMode, count=2, mode=CustomPerSwivel, primarySwivelId=101)"));

      var opt = new SwivelConnectionOption(10, 2f, "lbl", true, "Door", MechanismSwivelTargetMode.EndToStart);
      Assert.That(opt.IsConnected, Is.True);
      Assert.That(opt.TargetMode, Is.EqualTo(MechanismSwivelTargetMode.EndToStart));
    });
  }
}
