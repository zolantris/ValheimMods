using NUnit.Framework;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailUIPanelLogicTests
{
  [Test]
  public void FormatErrorToast_TrimsMessageAndFallsBackOnEmpty()
  {
    Assert.That(RailUIPanelLogic.FormatErrorToast(null), Is.EqualTo("Error: Unknown error."));
    Assert.That(RailUIPanelLogic.FormatErrorToast("   "), Is.EqualTo("Error: Unknown error."));
    Assert.That(RailUIPanelLogic.FormatErrorToast("  Missing Wood  "), Is.EqualTo("Error: Missing Wood"));
  }

  [Test]
  public void FormatSavedToast_ShowsFieldsOnlyInDebugBuild()
  {
    Assert.That(RailUIPanelLogic.FormatSavedToast("route=Rail-1", isDebugBuild: false), Is.EqualTo("Saved"));
    Assert.That(RailUIPanelLogic.FormatSavedToast(null, isDebugBuild: true), Is.EqualTo("Saved"));
    Assert.That(RailUIPanelLogic.FormatSavedToast("   ", isDebugBuild: true), Is.EqualTo("Saved"));
    Assert.That(RailUIPanelLogic.FormatSavedToast(" route=Rail-1, poles=3 ", isDebugBuild: true), Is.EqualTo("Saved (route=Rail-1, poles=3)"));
  }

  [Test]
  public void FormatSendToOptionLabel_FormatsDistancesAndEta()
  {
    var label = RailUIPanelLogic.FormatSendToOptionLabel("Station 0", 25.4f, 500.2f, "42s");
    Assert.That(label, Is.EqualTo("Station 0 (25m car / 500m here, ~42s)"));

    var fallback = RailUIPanelLogic.FormatSendToOptionLabel("", -5f, -1f, "");
    Assert.That(fallback, Is.EqualTo("Station (0m car / 0m here, ~--)"));
  }

  [Test]
  public void FormatPoleOrderRowLabel_FormatsPrevAndNextDistances()
  {
    var label = RailUIPanelLogic.FormatPoleOrderRowLabel(1, "pole_1", "AC-NEAR", 12.2f, "P2", 15.8f);
    Assert.That(label, Is.EqualTo("1. pole_1 | Prev (AC-NEAR): 12m | Next (P2): 16m"));
  }

  [Test]
  public void ScheduleOverrideHelpers_DetectAndDisableActiveSchedule()
  {
    Assert.That(RailUIPanelLogic.HasActiveScheduleForOverride(null), Is.False);
    Assert.That(RailUIPanelLogic.ApplyScheduleManualOverride(null), Is.False);

    var car = new RailCarState { CarId = "c1", Schedule = null };
    Assert.That(RailUIPanelLogic.HasActiveScheduleForOverride(car), Is.False);
    Assert.That(RailUIPanelLogic.ApplyScheduleManualOverride(car), Is.False);

    car.Schedule = new() { Enabled = true, ManualOverridePaused = false };
    Assert.That(RailUIPanelLogic.HasActiveScheduleForOverride(car), Is.True);

    Assert.That(RailUIPanelLogic.ApplyScheduleManualOverride(car), Is.True);
    Assert.That(car.Schedule.Enabled, Is.False);
    Assert.That(car.Schedule.ManualOverridePaused, Is.True);
    Assert.That(RailUIPanelLogic.HasActiveScheduleForOverride(car), Is.False);
  }

  [Test]
  public void ComputeDropdownTemplateHeight_ClampsBetweenMinAndMax()
  {
    Assert.That(RailUIPanelLogic.ComputeDropdownTemplateHeight(0), Is.EqualTo(80f));
    Assert.That(RailUIPanelLogic.ComputeDropdownTemplateHeight(3), Is.EqualTo(130f));
    Assert.That(RailUIPanelLogic.ComputeDropdownTemplateHeight(20), Is.EqualTo(260f));
  }

  [Test]
  public void ComputeAutoBuildNetworkEitrCost_ReturnsZeroForNonPositiveInputs()
  {
    Assert.That(RailUIPanelLogic.ComputeAutoBuildNetworkEitrCost(0, 5), Is.EqualTo(0f));
    Assert.That(RailUIPanelLogic.ComputeAutoBuildNetworkEitrCost(3, 0), Is.EqualTo(0f));
    Assert.That(RailUIPanelLogic.ComputeAutoBuildNetworkEitrCost(-2, 5), Is.EqualTo(0f));
    Assert.That(RailUIPanelLogic.ComputeAutoBuildNetworkEitrCost(4, 5), Is.EqualTo(20f));
  }

  [Test]
  public void ValidateNetworkEitrForAutoBuild_RejectsMissingNetworkOrInsufficientEitr()
  {
    Assert.That(RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(false, null, 0f, 10f, out var errDisabled), Is.True);
    Assert.That(errDisabled, Is.Empty);

    Assert.That(RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(true, null, 0f, 0f, out var errZero), Is.True);
    Assert.That(errZero, Is.Empty);

    Assert.That(RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(true, "", 50f, 10f, out var errNoNet), Is.False);
    Assert.That(errNoNet, Does.Contain("not connected to an Eitr Power Network"));

    Assert.That(RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(true, "net-1", 4f, 10f, out var errLow), Is.False);
    Assert.That(errLow, Does.Contain("Not enough Eitr on power network"));

    Assert.That(RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(true, "net-1", 10f, 10f, out var errOk), Is.True);
    Assert.That(errOk, Is.Empty);
  }

  [Test]
  public void FormatConnectionBuildModeOption_FormatsManualAndAutomaticLabels()
  {
    Assert.That(
      RailUIPanelLogic.FormatConnectionBuildModeOption(false, 2, 0f, ""),
      Is.EqualTo("Manual Connection (2 Placed Poles — Free)"));

    Assert.That(
      RailUIPanelLogic.FormatConnectionBuildModeOption(true, 2, 10f, "12 Wood"),
      Is.EqualTo("Automatic Connection (2 Poles — 10 Network Eitr, 12 Wood)"));

    Assert.That(
      RailUIPanelLogic.FormatConnectionBuildModeOption(true, 2, 0f, "12 Wood"),
      Is.EqualTo("Automatic Connection (2 Poles — 12 Wood)"));
  }

  [Test]
  public void FormatConditionTypeLabel_CoversAllConditionTypes()
  {
    Assert.That(RailUIPanelLogic.FormatConditionTypeLabel(RailScheduleConditionType.TimeElapsed), Is.EqualTo("Time Elapsed"));
    Assert.That(RailUIPanelLogic.FormatConditionTypeLabel(RailScheduleConditionType.TimeOfDayWindow), Is.EqualTo("Time of Day"));
    Assert.That(RailUIPanelLogic.FormatConditionTypeLabel(RailScheduleConditionType.StationSupplyAvailable), Is.EqualTo("Station Supply"));
    Assert.That(RailUIPanelLogic.FormatConditionTypeLabel(RailScheduleConditionType.StationDemandActive), Is.EqualTo("Station Demand"));
    Assert.That(RailUIPanelLogic.FormatConditionTypeLabel(RailScheduleConditionType.OnboardCargoAtLeast), Is.EqualTo("Cargo >="));
    Assert.That(RailUIPanelLogic.FormatConditionTypeLabel(RailScheduleConditionType.OnboardCargoEmpty), Is.EqualTo("Cargo Empty"));
    Assert.That(RailUIPanelLogic.FormatConditionTypeLabel(RailScheduleConditionType.OnboardCargoFull), Is.EqualTo("Cargo Full"));
    Assert.That(RailUIPanelLogic.FormatConditionTypeLabel((RailScheduleConditionType)999), Is.EqualTo("999"));
  }

  [Test]
  public void ConditionCapabilityHelpers_ClassifyTypesCorrectly()
  {
    Assert.That(RailUIPanelLogic.ConditionUsesItemPicker(RailScheduleConditionType.StationSupplyAvailable), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesItemPicker(RailScheduleConditionType.StationDemandActive), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesItemPicker(RailScheduleConditionType.OnboardCargoAtLeast), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesItemPicker(RailScheduleConditionType.OnboardCargoEmpty), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesItemPicker(RailScheduleConditionType.TimeElapsed), Is.False);
    Assert.That(RailUIPanelLogic.ConditionUsesItemPicker(RailScheduleConditionType.OnboardCargoFull), Is.False);

    Assert.That(RailUIPanelLogic.ConditionUsesThreshold(RailScheduleConditionType.StationSupplyAvailable), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesThreshold(RailScheduleConditionType.StationDemandActive), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesThreshold(RailScheduleConditionType.OnboardCargoAtLeast), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesThreshold(RailScheduleConditionType.OnboardCargoEmpty), Is.False);

    Assert.That(RailUIPanelLogic.ConditionUsesReferenceStation(RailScheduleConditionType.StationSupplyAvailable), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesReferenceStation(RailScheduleConditionType.StationDemandActive), Is.True);
    Assert.That(RailUIPanelLogic.ConditionUsesReferenceStation(RailScheduleConditionType.OnboardCargoAtLeast), Is.False);
  }

  [Test]
  public void FormatConditionSummary_FormatsAllConditionTypesAndNull()
  {
    Assert.That(RailUIPanelLogic.FormatConditionSummary(null), Is.EqualTo("  • (Invalid condition)"));

    Assert.That(
      RailUIPanelLogic.FormatConditionSummary(new RailScheduleCondition { Type = RailScheduleConditionType.TimeElapsed, DurationSeconds = 45f }),
      Is.EqualTo("  • Time >= 45s"));

    Assert.That(
      RailUIPanelLogic.FormatConditionSummary(new RailScheduleCondition { Type = RailScheduleConditionType.TimeOfDayWindow, DayFractionStart = 0.2f, DayFractionEnd = 0.75f }),
      Is.EqualTo("  • Day Window 0.20-0.75"));

    Assert.That(
      RailUIPanelLogic.FormatConditionSummary(
        new RailScheduleCondition { Type = RailScheduleConditionType.StationSupplyAvailable, ReferenceStationId = "st-1", ItemPrefabName = "Iron", ThresholdCount = 20 },
        id => id == "st-1" ? "MINE" : id),
      Is.EqualTo("  • Supply @ MINE: Iron >= 20"));

    Assert.That(
      RailUIPanelLogic.FormatConditionSummary(
        new RailScheduleCondition { Type = RailScheduleConditionType.StationDemandActive, ReferenceStationId = "st-2", ItemPrefabName = "", ThresholdCount = 5 }),
      Is.EqualTo("  • Demand @ st-2: Any >= 5"));

    Assert.That(
      RailUIPanelLogic.FormatConditionSummary(new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoAtLeast, ItemPrefabName = "Wood", ThresholdCount = 50 }),
      Is.EqualTo("  • Cargo >= Wood (50)"));

    Assert.That(
      RailUIPanelLogic.FormatConditionSummary(new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoEmpty, ItemPrefabName = "" }),
      Is.EqualTo("  • Cargo Empty (Any)"));

    Assert.That(
      RailUIPanelLogic.FormatConditionSummary(new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoFull, FillRatioThreshold = 0.85f }),
      Is.EqualTo("  • Cargo Full >= 85%"));

    Assert.That(
      RailUIPanelLogic.FormatConditionSummary(new RailScheduleCondition { Type = (RailScheduleConditionType)999 }),
      Is.EqualTo("  • 999"));
  }

  [Test]
  public void SanitizeDwellRange_ClampsInvalidAndEnsuresMaxNotLessThanMin()
  {
    Assert.That(RailUIPanelLogic.SanitizeDwellRange(-5f, 60f), Is.EqualTo((0f, 60f)));
    Assert.That(RailUIPanelLogic.SanitizeDwellRange(float.NaN, float.PositiveInfinity), Is.EqualTo((0f, 0f)));
    Assert.That(RailUIPanelLogic.SanitizeDwellRange(45f, 20f), Is.EqualTo((45f, 45f)));
    Assert.That(RailUIPanelLogic.SanitizeDwellRange(30f, 0f), Is.EqualTo((30f, 0f)));
  }

  [Test]
  public void CountUnreachableStops_CountsOnlyInaccessibleStations()
  {
    Assert.That(RailUIPanelLogic.CountUnreachableStops(null, _ => false), Is.EqualTo(0));

    var schedule = new RailPlatformSchedule();
    schedule.Stops.Add(new RailScheduleStop { StationId = "A" });
    schedule.Stops.Add(new RailScheduleStop { StationId = "B" });
    schedule.Stops.Add(new RailScheduleStop { StationId = " " });
    schedule.Stops.Add(new RailScheduleStop { StationId = "C" });

    Assert.That(RailUIPanelLogic.CountUnreachableStops(schedule, null), Is.EqualTo(0));
    Assert.That(RailUIPanelLogic.CountUnreachableStops(schedule, id => id == "A" || id == "C"), Is.EqualTo(1));
  }
}
