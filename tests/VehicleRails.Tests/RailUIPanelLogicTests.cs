using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailUIPanelLogicTests
{
  [TestCase(null, 0f, 72f)]
  [TestCase("Map", 0f, 72f)]
  [TestCase("Schedules", 0f, 100f)]
  [TestCase("Open Interactive Network Map", 0f, 252f)]
  [TestCase("A", 40f, 56f)]
  [TestCase("A very long station action label that needs a hard cap", 0f, 280f)]
  public void ComputeButtonWidth_ProducesCompactBoundedWidths(string? label, float fixedWidth, float expected)
  {
    Assert.That(RailUIPanelLogic.ComputeButtonWidth(label, fixedWidth), Is.EqualTo(expected));
  }

  [Test]
  public void CompactButtonMetrics_AreSmallerThanLegacyPanelButtons()
  {
    Assert.That(RailUIPanelLogic.ButtonHeight, Is.EqualTo(32f));
    Assert.That(RailUIPanelLogic.ButtonFontSize, Is.EqualTo(14));
  }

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

  [Test]
  public void ResolveScheduleNetworkAnchorStationId_PrefersCarStationThenActiveLineThenActiveStation()
  {
    Assert.That(RailUIPanelLogic.ResolveScheduleNetworkAnchorStationId(null, null, "A"), Is.EqualTo(string.Empty));

    var graph = new RailNetworkGraph();
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "Alpha", Position = Vector3.zero }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "Beta", Position = new Vector3(30f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateLine("L1", "A", "B", new List<Vector3> { new(10f, 0f, 0f), new(20f, 0f, 0f) }, out _, out _), Is.True);

    var carAtB = new RailCarState { CarId = "c1", CurrentStationId = "B" };
    Assert.That(RailUIPanelLogic.ResolveScheduleNetworkAnchorStationId(graph, carAtB, "A"), Is.EqualTo("B"));

    var carOnLine = new RailCarState { CarId = "c2", ActiveLineId = "L1" };
    Assert.That(RailUIPanelLogic.ResolveScheduleNetworkAnchorStationId(graph, carOnLine, null), Is.EqualTo("A"));

    var graphMissingA = new RailNetworkGraph();
    Assert.That(graphMissingA.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "Alpha", Position = Vector3.zero }, out _), Is.True);
    Assert.That(graphMissingA.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "Beta", Position = new Vector3(30f, 0f, 0f) }, out _), Is.True);
    Assert.That(graphMissingA.AddOrUpdateLine("L1", "A", "B", new List<Vector3> { new(10f, 0f, 0f), new(20f, 0f, 0f) }, out _, out _), Is.True);
    graphMissingA.RemoveStation("A");
    Assert.That(RailUIPanelLogic.ResolveScheduleNetworkAnchorStationId(graphMissingA, carOnLine, null), Is.EqualTo(string.Empty));

    var unanchoredCar = new RailCarState { CarId = "c3" };
    Assert.That(RailUIPanelLogic.ResolveScheduleNetworkAnchorStationId(graph, unanchoredCar, "A"), Is.EqualTo("A"));
    Assert.That(RailUIPanelLogic.ResolveScheduleNetworkAnchorStationId(graph, unanchoredCar, "UNKNOWN"), Is.EqualTo(string.Empty));
  }

  [Test]
  public void GetConnectedStopCandidateStationIds_ExcludesOrphanedAndDisconnectedStations()
  {
    Assert.That(RailUIPanelLogic.GetConnectedStopCandidateStationIds(null, null, "A"), Is.Empty);

    var graph = new RailNetworkGraph();
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "Main", Position = Vector3.zero }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "Outpost", Position = new Vector3(30f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "ORPHAN", Name = "Orphan", Position = new Vector3(5f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "OTHER_1", Name = "Other1", Position = new Vector3(100f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "OTHER_2", Name = "Other2", Position = new Vector3(130f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateLine("L1", "A", "B", new List<Vector3> { new(10f, 0f, 0f), new(20f, 0f, 0f) }, out _, out _), Is.True);
    Assert.That(graph.AddOrUpdateLine("L2", "OTHER_1", "OTHER_2", new List<Vector3> { new(110f, 0f, 0f), new(120f, 0f, 0f) }, out _, out _), Is.True);

    var car = new RailCarState { CarId = "c1", CurrentStationId = "A" };
    var candidates = RailUIPanelLogic.GetConnectedStopCandidateStationIds(graph, car, "A");

    Assert.That(candidates, Is.EquivalentTo(new[] { "A", "B" }));
    Assert.That(candidates.Contains("ORPHAN"), Is.False);
    Assert.That(candidates.Contains("OTHER_1"), Is.False);

    var filtered = RailUIPanelLogic.GetConnectedStopCandidateStationIds(graph, car, "A", id => id == "B");
    Assert.That(filtered, Is.EquivalentTo(new[] { "B" }));

    Assert.That(RailUIPanelLogic.GetConnectedStopCandidateStationIds(graph, null, "UNKNOWN"), Is.Empty);
  }

  [Test]
  public void TryAddScheduleStop_AppendsStopWithSanitizedDwellAndValidatesStationId()
  {
    Assert.That(
      RailUIPanelLogic.TryAddScheduleStop(null, "  ", 10f, 60f, out var invalidResult, out var invalidErr),
      Is.False);
    Assert.That(invalidResult, Is.Null);
    Assert.That(invalidErr, Is.Not.Empty);

    Assert.That(
      RailUIPanelLogic.TryAddScheduleStop(null, " ST-1 ", 30f, 15f, out var created, out var err),
      Is.True);
    Assert.That(err, Is.Empty);
    Assert.That(created, Is.Not.Null);
    Assert.That(created!.Stops, Has.Count.EqualTo(1));
    Assert.That(created.Stops[0].StationId, Is.EqualTo("ST-1"));
    Assert.That(created.Stops[0].MinDwellSeconds, Is.EqualTo(30f));
    Assert.That(created.Stops[0].MaxDwellSeconds, Is.EqualTo(30f));
  }

  [Test]
  public void TrySwitchScheduleStop_ReplacesStationWhilePreservingPresetDwellAndConditions()
  {
    var original = new RailPlatformSchedule { Mode = RailScheduleMode.DemandShuttle };
    original.Stops.Add(new RailScheduleStop
    {
      StationId = "PRESET-OLD",
      MinDwellSeconds = 25f,
      MaxDwellSeconds = 90f,
      RequireLogisticsIdle = false,
      Combinator = RailConditionCombinator.Any,
      Conditions =
      {
        new RailScheduleCondition
        {
          Type = RailScheduleConditionType.OnboardCargoAtLeast,
          ItemPrefabName = "Iron",
          ThresholdCount = 30
        }
      }
    });

    Assert.That(
      RailUIPanelLogic.TrySwitchScheduleStop(original, 0, "NEW-CONNECTED", out var updated, out var err),
      Is.True);
    Assert.That(err, Is.Empty);
    Assert.That(updated, Is.Not.Null);
    Assert.That(original.Stops[0].StationId, Is.EqualTo("PRESET-OLD"));
    Assert.That(updated!.Stops[0].StationId, Is.EqualTo("NEW-CONNECTED"));
    Assert.That(updated.Stops[0].MinDwellSeconds, Is.EqualTo(25f));
    Assert.That(updated.Stops[0].MaxDwellSeconds, Is.EqualTo(90f));
    Assert.That(updated.Stops[0].RequireLogisticsIdle, Is.False);
    Assert.That(updated.Stops[0].Combinator, Is.EqualTo(RailConditionCombinator.Any));
    Assert.That(updated.Stops[0].Conditions, Has.Count.EqualTo(1));
    Assert.That(updated.Stops[0].Conditions[0].ItemPrefabName, Is.EqualTo("Iron"));

    Assert.That(RailUIPanelLogic.TrySwitchScheduleStop(null, 0, "A", out _, out _), Is.False);
    Assert.That(RailUIPanelLogic.TrySwitchScheduleStop(original, -1, "A", out _, out _), Is.False);
    Assert.That(RailUIPanelLogic.TrySwitchScheduleStop(original, 1, "A", out _, out _), Is.False);
    Assert.That(RailUIPanelLogic.TrySwitchScheduleStop(original, 0, " ", out _, out _), Is.False);
  }

  [Test]
  public void CanClickInteractiveMapStation_RespectsInteractivitySourceAndAllowedSet()
  {
    var allowed = new HashSet<string> { "A", "B" };

    Assert.That(RailUIPanelLogic.CanClickInteractiveMapStation(false, false, true, "B", allowed), Is.False);
    Assert.That(RailUIPanelLogic.CanClickInteractiveMapStation(true, true, false, "A", allowed), Is.False);
    Assert.That(RailUIPanelLogic.CanClickInteractiveMapStation(true, true, true, "A", allowed), Is.True);
    Assert.That(RailUIPanelLogic.CanClickInteractiveMapStation(true, false, true, "ORPHAN", allowed), Is.False);
    Assert.That(RailUIPanelLogic.CanClickInteractiveMapStation(true, false, true, "", allowed), Is.False);
    Assert.That(RailUIPanelLogic.CanClickInteractiveMapStation(true, false, false, "ANY", null), Is.True);
  }

  [Test]
  public void EvaluateLateUpdateRefresh_DefersDuringInteractionAndSkipsUnchangedFingerprint()
  {
    // Closed panel never refreshes
    Assert.That(
      RailUIPanelLogic.EvaluateLateUpdateRefresh(false, true, true, false, "fp1", "fp2"),
      Is.EqualTo(RailUIRefreshAction.None));

    // Explicit user action always rebuilds
    Assert.That(
      RailUIPanelLogic.EvaluateLateUpdateRefresh(true, true, false, true, "fp1", "fp1"),
      Is.EqualTo(RailUIRefreshAction.Rebuild));

    // No network change -> no-op
    Assert.That(
      RailUIPanelLogic.EvaluateLateUpdateRefresh(true, false, false, false, "fp1", "fp1"),
      Is.EqualTo(RailUIRefreshAction.None));

    // Background network update while user is typing/clicking/dropdown open -> Defer
    Assert.That(
      RailUIPanelLogic.EvaluateLateUpdateRefresh(true, false, true, true, "fp1", "fp2"),
      Is.EqualTo(RailUIRefreshAction.Defer));

    // Background network update with identical visible fingerprint -> SyncVersionOnly (zero flicker)
    Assert.That(
      RailUIPanelLogic.EvaluateLateUpdateRefresh(true, false, true, false, "fp1", "fp1"),
      Is.EqualTo(RailUIRefreshAction.SyncVersionOnly));

    // Background network update with changed visible fingerprint while idle -> Rebuild
    Assert.That(
      RailUIPanelLogic.EvaluateLateUpdateRefresh(true, false, true, false, "fp1", "fp2"),
      Is.EqualTo(RailUIRefreshAction.Rebuild));
  }

  [Test]
  public void ShouldRequestMissingStationSync_OnlyRetriesClientsWhenDue()
  {
    Assert.That(RailUIPanelLogic.ShouldRequestMissingStationSync(false, false, 5f, 4f), Is.False);
    Assert.That(RailUIPanelLogic.ShouldRequestMissingStationSync(true, true, 5f, 4f), Is.False);
    Assert.That(RailUIPanelLogic.ShouldRequestMissingStationSync(true, false, 3f, 4f), Is.False);
    Assert.That(RailUIPanelLogic.ShouldRequestMissingStationSync(true, false, 5f, 4f), Is.True);
  }

  [Test]
  public void ComputeStationSchedulesFingerprint_ChangesOnlyWhenVisibleScheduleDataChanges()
  {
    Assert.That(RailUIPanelLogic.ComputeCarScheduleFingerprint(null), Is.EqualTo("null"));

    var car1 = new RailCarState
    {
      CarId = "car-1",
      Name = "Swift Wagon",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st-1",
      Schedule = new RailPlatformSchedule { Enabled = false, Mode = RailScheduleMode.DemandShuttle }
    };
    var car2 = new RailCarState
    {
      CarId = "car-2",
      Name = "Other Wagon",
      Status = RailCarStatus.Moving,
      CurrentStationId = "st-2"
    };

    var fpInitial = RailUIPanelLogic.ComputeStationSchedulesFingerprint(
      "st-1", new[] { car1 }, new[] { car2 }, networkOnly: true, editingCarId: string.Empty);

    // Unrelated change on car2 while networkOnly=true should NOT change fingerprint
    car2.Status = RailCarStatus.Docked;
    var fpAfterUnrelated = RailUIPanelLogic.ComputeStationSchedulesFingerprint(
      "st-1", new[] { car1 }, new[] { car2 }, networkOnly: true, editingCarId: string.Empty);
    Assert.That(fpAfterUnrelated, Is.EqualTo(fpInitial));

    // Showing all networks includes car2
    var fpAllNetworks = RailUIPanelLogic.ComputeStationSchedulesFingerprint(
      "st-1", new[] { car1 }, new[] { car2 }, networkOnly: false, editingCarId: string.Empty);
    Assert.That(fpAllNetworks, Is.Not.EqualTo(fpInitial));

    // Adding a stop to car1 changes fingerprint
    car1.Schedule!.Stops.Add(new RailScheduleStop { StationId = "st-2" });
    var fpAfterStopAdded = RailUIPanelLogic.ComputeStationSchedulesFingerprint(
      "st-1", new[] { car1 }, new[] { car2 }, networkOnly: true, editingCarId: string.Empty);
    Assert.That(fpAfterStopAdded, Is.Not.EqualTo(fpInitial));
  }

  [Test]
  public void FormatVehicleEitrStatus_FormatsCapacityAndHealthBands()
  {
    Assert.That(RailUIPanelLogic.FormatVehicleEitrStatus(null), Is.EqualTo("Eitr: --"));
    Assert.That(RailUIPanelLogic.FormatVehicleEitrStatus(new RailCarState { OnboardEitr = 0f, OnboardEitrCapacity = 0f }),
      Is.EqualTo("0/0 (No Capacity)"));
    Assert.That(RailUIPanelLogic.FormatVehicleEitrStatus(new RailCarState { OnboardEitr = 0f, OnboardEitrCapacity = 100f }),
      Is.EqualTo("0/100 (Empty)"));
    Assert.That(RailUIPanelLogic.FormatVehicleEitrStatus(new RailCarState { OnboardEitr = 15f, OnboardEitrCapacity = 100f }),
      Is.EqualTo("15/100 (Low)"));
    Assert.That(RailUIPanelLogic.FormatVehicleEitrStatus(new RailCarState { OnboardEitr = 80f, OnboardEitrCapacity = 100f }),
      Is.EqualTo("80/100 (Ready)"));
  }

  [Test]
  public void BuildReachableSendDestinations_ReturnsOnlyReachableStationsAndExcludesCurrentDockedStation()
  {
    var graph = new RailNetworkGraph();
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "Midgard Bay", Position = Vector3.zero }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "Hel_1", Position = new Vector3(156f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "DISCONNECTED", Name = "Lava", Position = new Vector3(5000f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateLine("L1", "A", "B", new List<Vector3> { new(50f, 0f, 0f), new(100f, 0f, 0f) }, out _, out _), Is.True);

    var car = new RailCarState { CarId = "c1", CurrentStationId = "A", Status = RailCarStatus.Docked };
    var destinations = RailUIPanelLogic.BuildReachableSendDestinations(graph, car, "A", Vector3.zero);

    Assert.That(destinations, Has.Count.EqualTo(1));
    Assert.That(destinations[0].Id, Is.EqualTo("B"));
    Assert.That(destinations[0].Name, Is.EqualTo("Hel_1"));
    Assert.That(destinations[0].DistanceToVehicle, Is.EqualTo(156f).Within(0.01f));

    Assert.That(RailUIPanelLogic.BuildReachableSendDestinations(null, car, "A", Vector3.zero), Is.Empty);
    Assert.That(RailUIPanelLogic.BuildReachableSendDestinations(graph, null, "", Vector3.zero), Is.Empty);
  }

  [Test]
  public void FormatUnregisteredStationTabNotice_ExplainsEveryTabForClientAndServer()
  {
    var tabs = new[] { "Overview", "Vehicles", "Schedules", "Routes", "Rail IDs", "Builder", "Map" };
    foreach (var tab in tabs)
    {
      var clientNotice = RailUIPanelLogic.FormatUnregisteredStationTabNotice(tab, "station-1", isClient: true);
      var serverNotice = RailUIPanelLogic.FormatUnregisteredStationTabNotice(tab, "station-1", isClient: false);

      Assert.That(clientNotice, Is.Not.Empty, $"Client notice for {tab}");
      Assert.That(clientNotice, Does.Contain("station-1"));
      Assert.That(clientNotice, Does.Contain("Retry Sync / Register Station"));

      Assert.That(serverNotice, Is.Not.Empty, $"Server notice for {tab}");
      Assert.That(serverNotice, Does.Contain("station-1"));
      Assert.That(serverNotice, Does.Contain("Register Station"));
    }

    var fallbackNotice = RailUIPanelLogic.FormatUnregisteredStationTabNotice("CustomTab", "  ", isClient: true);
    Assert.That(fallbackNotice, Does.Contain("unknown"));
    var blankTabNotice = RailUIPanelLogic.FormatUnregisteredStationTabNotice(" ", "st-9", isClient: false);
    Assert.That(blankTabNotice, Does.Contain("Station settings"));
  }

  [Test]
  public void FormatVehicleStationLinkStatus_LabelsMovingStoppedUnlinkedDockedHereAndOther()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData("st-a", "Alpha Dock", Vector3.zero, 0f), out _);
    graph.AddOrUpdateStation(new VehicleStationData("st-b", "Beta Dock", new Vector3(100f, 0f, 0f), 0f), out _);

    Assert.That(RailUIPanelLogic.FormatVehicleStationLinkStatus(null, "st-a", graph), Is.EqualTo("Unknown"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleStationLinkStatus(new RailCarState { Status = RailCarStatus.Moving }, "st-a", graph),
      Is.EqualTo("Moving"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleStationLinkStatus(new RailCarState { Status = RailCarStatus.Stopped }, "st-a", graph),
      Is.EqualTo("Stopped"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleStationLinkStatus(
        new RailCarState { Status = RailCarStatus.Docked, CurrentStationId = string.Empty }, "st-a", graph),
      Is.EqualTo("Unlinked"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleStationLinkStatus(
        new RailCarState { Status = RailCarStatus.Docked, CurrentStationId = "st-a" }, "st-a", graph),
      Is.EqualTo("Docked (Here)"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleStationLinkStatus(
        new RailCarState { Status = RailCarStatus.Docked, CurrentStationId = "st-b" }, "st-a", graph),
      Is.EqualTo("Docked (Beta Dock)"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleStationLinkStatus(
        new RailCarState { Status = RailCarStatus.Docked, CurrentStationId = "st-missing" }, "st-a", graph),
      Is.EqualTo("Docked (Unknown Station)"));
  }

  [Test]
  public void FormatVehicleDestinationStatus_IncludesDestinationStationForActiveAndBlockedStates()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData("st-a", "Alpha Dock", Vector3.zero, 0f), out _);
    graph.AddOrUpdateStation(new VehicleStationData("st-b", "Beta Dock", new Vector3(100f, 0f, 0f), 0f), out _);
    graph.AddOrUpdateLine("line-ab", "st-a", "st-b", new[] { Vector3.zero, new Vector3(100f, 0f, 0f) }, out _, out _);

    Assert.That(RailUIPanelLogic.FormatVehicleDestinationStatus(null, "st-a", graph), Is.EqualTo("Unknown"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleDestinationStatus(
        new RailCarState { Status = RailCarStatus.Moving, ItineraryStationIds = new List<string> { "st-a", "st-b" } },
        "st-a",
        graph),
      Is.EqualTo("Moving To (Beta Dock)"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleDestinationStatus(
        new RailCarState { Status = RailCarStatus.EnteringDock, ItineraryStationIds = new List<string> { "st-a", "st-b" } },
        "st-a",
        graph),
      Is.EqualTo("Entering Dock (Beta Dock)"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleDestinationStatus(
        new RailCarState { Status = RailCarStatus.ExitingDock, ItineraryStationIds = new List<string> { "st-a", "st-b" } },
        "st-a",
        graph),
      Is.EqualTo("Exiting Dock (Beta Dock)"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleDestinationStatus(
        new RailCarState { Status = RailCarStatus.Stopped, ItineraryStationIds = new List<string> { "st-a", "st-b" } },
        "st-a",
        graph),
      Is.EqualTo("Stopped (Beta Dock)"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleDestinationStatus(
        new RailCarState { Status = RailCarStatus.OutOfFuel, ActiveLineId = "line-ab", CurrentStationId = "st-a" },
        "st-a",
        graph),
      Is.EqualTo("Out of Fuel (Beta Dock)"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleDestinationStatus(
        new RailCarState { Status = RailCarStatus.WaitingForPower, CurrentStationId = "st-a" },
        "st-a",
        graph),
      Is.EqualTo("Waiting Power"));
  }

  [Test]
  public void FormatVehicleScheduleSummary_And_TableStatus_RenderTwoLines()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData("st-a", "Alpha Dock", Vector3.zero, 0f), out _);
    graph.AddOrUpdateStation(new VehicleStationData("st-b", "Base", new Vector3(100f, 0f, 0f), 0f), out _);

    Assert.That(RailUIPanelLogic.FormatVehicleScheduleSummary(null), Is.EqualTo("Sched: Off"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleScheduleSummary(new RailCarState { Schedule = new RailPlatformSchedule { Enabled = false } }),
      Is.EqualTo("Sched: Off"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleScheduleSummary(new RailCarState
      {
        Schedule = new RailPlatformSchedule { Enabled = true, ManualOverridePaused = true }
      }),
      Is.EqualTo("Sched: Paused"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleScheduleSummary(new RailCarState
      {
        Schedule = new RailPlatformSchedule { Enabled = true }
      }),
      Is.EqualTo("Sched: No Stops"));

    var activeScheduledCar = new RailCarState
    {
      Status = RailCarStatus.Moving,
      ItineraryStationIds = new List<string> { "st-a", "st-b" },
      Schedule = new RailPlatformSchedule
      {
        Enabled = true,
        Stops = new List<RailScheduleStop> { new() { StationId = "st-b" } }
      }
    };

    Assert.That(
      RailUIPanelLogic.FormatVehicleTableStatus(activeScheduledCar, "st-a", graph),
      Is.EqualTo("Moving To (Base)\nSched: Active"));
    Assert.That(
      RailUIPanelLogic.FormatVehicleTableStatus(activeScheduledCar, "st-a", graph, richText: true),
      Is.EqualTo("Moving To (Base)\n<color=#8CE08C>Sched: Active</color>"));
  }

  [Test]
  public void CanConnectVehicleToStation_ValidatesRangeAndState()
  {
    var station = new VehicleStationData("st-a", "Alpha", Vector3.zero, 0f);
    var unlinkedCar = new RailCarState { CarId = "c1", Status = RailCarStatus.Docked, CurrentStationId = string.Empty };

    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(null, station, true, Vector3.zero, 50f, out var r1), Is.False);
    Assert.That(r1, Is.Not.Empty);

    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(unlinkedCar, null, true, Vector3.zero, 50f, out var r2), Is.False);
    Assert.That(r2, Is.Not.Empty);

    var movingCar = new RailCarState { CarId = "c2", Status = RailCarStatus.Moving };
    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(movingCar, station, true, Vector3.zero, 50f, out var r3), Is.False);
    Assert.That(r3, Does.Contain("moving"));

    var dockedHere = new RailCarState { CarId = "c3", Status = RailCarStatus.Docked, CurrentStationId = "st-a" };
    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(dockedHere, station, true, Vector3.zero, 50f, out var r4), Is.False);
    Assert.That(r4, Does.Contain("Already docked"));

    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(unlinkedCar, station, false, Vector3.zero, 50f, out var r5), Is.False);
    Assert.That(r5, Does.Contain("position unavailable"));

    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(unlinkedCar, station, true, new Vector3(120f, 0f, 0f), 50f, out var r6), Is.False);
    Assert.That(r6, Does.Contain("Out of docking range"));

    Assert.That(RailUIPanelLogic.CanConnectVehicleToStation(unlinkedCar, station, true, new Vector3(10f, 0f, 0f), 50f, out var r7), Is.True);
    Assert.That(r7, Is.Empty);
  }

  [Test]
  public void LiveRefreshCadence_AndTextDiffHelpers_OnlyUpdateOnRealChanges()
  {
    Assert.That(RailUIPanelLogic.LiveEitrRefreshIntervalSeconds, Is.EqualTo(0.25f));
    Assert.That(RailUIPanelLogic.LivePositionRefreshIntervalSeconds, Is.EqualTo(2.0f));

    Assert.That(RailUIPanelLogic.ShouldRefreshLiveElement(1.9f, 2.0f), Is.False);
    Assert.That(RailUIPanelLogic.ShouldRefreshLiveElement(2.0f, 2.0f), Is.True);
    Assert.That(RailUIPanelLogic.ShouldRefreshLiveElement(2.5f, 2.0f), Is.True);

    Assert.That(RailUIPanelLogic.TryComputeUpdatedText(null, "", out var unchangedEmpty), Is.False);
    Assert.That(unchangedEmpty, Is.EqualTo(string.Empty));

    Assert.That(RailUIPanelLogic.TryComputeUpdatedText("128/500 (Ready)", "128/500 (Ready)", out var unchanged), Is.False);
    Assert.That(unchanged, Is.EqualTo("128/500 (Ready)"));

    Assert.That(RailUIPanelLogic.TryComputeUpdatedText("128/500 (Ready)", "135/500 (Ready)", out var updated), Is.True);
    Assert.That(updated, Is.EqualTo("135/500 (Ready)"));

    Assert.That(RailUIPanelLogic.TryComputeUpdatedText("7m from station", null, out var cleared), Is.True);
    Assert.That(cleared, Is.EqualTo(string.Empty));
  }

  [Test]
  public void FormatCarControllerFuelAndEitr_FormatsNullCapacitorAndStorageModes()
  {
    Assert.That(RailUIPanelLogic.FormatCarControllerFuelAndEitr(null), Is.EqualTo("Wood Fuel: 0.0/0  |  Eitr: 0.0/0"));

    var capacitorOnly = new RailCarState
    {
      LocalWoodFuel = 42.5f,
      LocalWoodCapacity = 200f,
      OnboardEitr = 128.4f,
      OnboardEitrCapacity = 500f,
      OnboardStorageCapacity = 0f
    };
    Assert.That(
      RailUIPanelLogic.FormatCarControllerFuelAndEitr(capacitorOnly),
      Is.EqualTo("Wood Fuel: 42.5/200  |  Eitr: 128.4/500"));

    var withStorage = new RailCarState
    {
      LocalWoodFuel = 10f,
      LocalWoodCapacity = 200f,
      OnboardEitr = 120f,
      OnboardEitrCapacity = 500f,
      OnboardStorageEitr = 80.5f,
      OnboardStorageCapacity = 1000f
    };
    Assert.That(
      RailUIPanelLogic.FormatCarControllerFuelAndEitr(withStorage),
      Is.EqualTo("Wood Fuel: 10.0/200  |  Eitr: 200.5/1500 (Storage: 80.5/1000)"));
  }

  [Test]
  public void FormatRelativePosition_FormatsDistanceSuffixesAndUnavailableFallback()
  {
    Assert.That(
      RailUIPanelLogic.FormatRelativePosition(false, Vector3.zero, new Vector3(10f, 0f, 0f)),
      Is.EqualTo("Position unavailable"));

    Assert.That(
      RailUIPanelLogic.FormatRelativePosition(true, Vector3.zero, new Vector3(7f, 0f, 0f)),
      Is.EqualTo("7m from station"));

    Assert.That(
      RailUIPanelLogic.FormatRelativePosition(true, Vector3.zero, new Vector3(15f, 0f, 0f), "away"),
      Is.EqualTo("15m away"));

    Assert.That(
      RailUIPanelLogic.FormatRelativePosition(true, Vector3.zero, new Vector3(12f, 0f, 0f), "   "),
      Is.EqualTo("12m from station"));
  }

  [Test]
  public void TryResolveVehicleWorldPosition_AdvancesMovingCarOnSplineAndFallsBackCleanly()
  {
    Assert.That(
      RailUIPanelLogic.TryResolveVehicleWorldPosition(null, null, 0L, true, Vector3.one, null, out _),
      Is.False);

    var graph = new RailNetworkGraph();
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData("st-a", "Alpha", Vector3.zero, 0f), out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData("st-b", "Beta", new Vector3(100f, 0f, 0f), 0f), out _), Is.True);
    Assert.That(graph.AddOrUpdateLine("L1", "st-a", "st-b", new List<Vector3> { new(30f, 0f, 0f), new(70f, 0f, 0f) }, out _, out _), Is.True);

    var startTicks = 10_000_000L;
    var movingCar = new RailCarState
    {
      CarId = "c-move",
      Status = RailCarStatus.Moving,
      ActiveLineId = "L1",
      Direction = RailTravelDirection.Forward,
      LineLength = 100f,
      Speed = 10f,
      DepartureTicks = startTicks
    };
    var evaluator = new RailCarMovementDriverCore();
    var staleZdoPos = new Vector3(999f, 0f, 0f);

    // Moving car uses live spline position rather than stale ZDO position
    Assert.That(
      RailUIPanelLogic.TryResolveVehicleWorldPosition(
        movingCar, graph, startTicks + System.TimeSpan.FromSeconds(2).Ticks, true, staleZdoPos, evaluator, out var posAt2s),
      Is.True);
    Assert.That(
      RailUIPanelLogic.TryResolveVehicleWorldPosition(
        movingCar, graph, startTicks + System.TimeSpan.FromSeconds(4).Ticks, true, staleZdoPos, evaluator, out var posAt4s),
      Is.True);
    Assert.That(posAt4s.x, Is.GreaterThan(posAt2s.x + 15f));

    // Moving car whose line is missing falls back to ZDO position
    var movingMissingLine = new RailCarState
    {
      CarId = "c-missing-line",
      Status = RailCarStatus.Moving,
      ActiveLineId = "NO_SUCH_LINE"
    };
    Assert.That(
      RailUIPanelLogic.TryResolveVehicleWorldPosition(
        movingMissingLine, graph, startTicks, true, new Vector3(12f, 0f, 0f), null, out var zdoFallback),
      Is.True);
    Assert.That(zdoFallback, Is.EqualTo(new Vector3(12f, 0f, 0f)));

    // Docked car with valid ZDO position returns exact ZDO offset (e.g. 7m from station)
    var dockedCar = new RailCarState
    {
      CarId = "c-dock",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st-a"
    };
    Assert.That(
      RailUIPanelLogic.TryResolveVehicleWorldPosition(
        dockedCar, graph, startTicks, true, new Vector3(7f, 0f, 0f), null, out var dockedZdoPos),
      Is.True);
    Assert.That(dockedZdoPos, Is.EqualTo(new Vector3(7f, 0f, 0f)));

    // Docked car without ZDO resolves dock pose via TryStep
    Assert.That(
      RailUIPanelLogic.TryResolveVehicleWorldPosition(
        dockedCar, graph, startTicks, false, Vector3.zero, null, out var dockedStepPos),
      Is.True);
    Assert.That(Vector3.Distance(dockedStepPos, Vector3.zero), Is.LessThan(20f));

    // Docked car with stale/missing ActiveLineId and no ZDO falls back to CurrentStationId position
    var dockedBrokenLine = new RailCarState
    {
      CarId = "c-broken-line",
      Status = RailCarStatus.Docked,
      ActiveLineId = "REMOVED_LINE",
      CurrentStationId = "st-b"
    };
    Assert.That(
      RailUIPanelLogic.TryResolveVehicleWorldPosition(
        dockedBrokenLine, graph, startTicks, false, Vector3.zero, null, out var stationFallbackPos),
      Is.True);
    Assert.That(stationFallbackPos, Is.EqualTo(new Vector3(100f, 0f, 0f)));

    // Unlinked car with no ZDO and no station returns false
    var unlinked = new RailCarState { CarId = "c-unlinked", Status = RailCarStatus.Docked };
    Assert.That(
      RailUIPanelLogic.TryResolveVehicleWorldPosition(
        unlinked, graph, startTicks, false, Vector3.zero, null, out _),
      Is.False);
  }

  [Test]
  public void ComputeStationVehiclesTableFingerprint_StaysStableOnEitrUpdatesAndChangesOnStructuralEdits()
  {
    const int sortName = 0;
    const int sortDistance = 1;

    var fpEmpty = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", null, null, true, sortName, true);
    Assert.That(fpEmpty, Does.Contain("empty"));

    var carA = new RailCarState
    {
      CarId = "car-a",
      Name = "Cursed Eikthyr",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st-1",
      OnboardEitr = 128f,
      OnboardEitrCapacity = 500f,
      OnboardStorageEitr = 0f,
      LocalWoodFuel = 10f
    };
    var carB = new RailCarState
    {
      CarId = "car-b",
      Name = "Singing Lox-Pie",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st-1",
      OnboardEitr = 500f,
      OnboardEitrCapacity = 500f
    };
    var carOther = new RailCarState
    {
      CarId = "car-other",
      Name = "Remote Wagon",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st-other"
    };
    var connectedIds = new HashSet<string> { "car-a", "car-b" };

    var fpInitial = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", new[] { carA, carB, carOther }, connectedIds, true, sortName, true, _ => false);

    // Order-independent for input car list
    var fpReordered = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", new[] { carOther, carB, carA }, connectedIds, true, sortName, true, _ => false);
    Assert.That(fpReordered, Is.EqualTo(fpInitial));

    // Mutating Eitr & fuel MUST NOT change the structural fingerprint (no row regeneration)
    carA.OnboardEitr = 265f;
    carA.OnboardStorageEitr = 75f;
    carA.LocalWoodFuel = 0f;
    carOther.Status = RailCarStatus.Moving;
    var fpAfterLiveTelemetry = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", new[] { carA, carB, carOther }, connectedIds, true, sortName, true, _ => false);
    Assert.That(fpAfterLiveTelemetry, Is.EqualTo(fpInitial));

    // Showing all networks changes fingerprint
    var fpAllNetworks = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", new[] { carA, carB, carOther }, connectedIds, false, sortName, true, _ => false);
    Assert.That(fpAllNetworks, Is.Not.EqualTo(fpInitial));

    // Dock-button eligibility change updates fingerprint
    var fpDockChanged = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", new[] { carA, carB, carOther }, connectedIds, true, sortName, true, c => c.CarId == "car-a");
    Assert.That(fpDockChanged, Is.Not.EqualTo(fpInitial));

    // Status change updates fingerprint
    carA.Status = RailCarStatus.Moving;
    var fpStatusChanged = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", new[] { carA, carB, carOther }, connectedIds, true, sortName, true, _ => false);
    Assert.That(fpStatusChanged, Is.Not.EqualTo(fpInitial));

    // Null entry in list is safely skipped
    var fpWithNull = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", new RailCarState?[] { null, carB }!, connectedIds, true, sortDistance, false);
    Assert.That(fpWithNull, Does.Contain("car-b"));
  }

  [Test]
  public void ComputeStationSendPanelFingerprint_StaysStableOnEitrUpdatesAndChangesOnStructure()
  {
    var fpMissing = RailUIPanelLogic.ComputeStationSendPanelFingerprint("st-1", null, "", null);
    Assert.That(fpMissing, Does.Contain("missing"));

    var car = new RailCarState
    {
      CarId = "car-1",
      Name = "Cursed Eikthyr",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st-1",
      OnboardEitr = 128f,
      OnboardEitrCapacity = 500f,
      Schedule = new RailPlatformSchedule { Enabled = true, ManualOverridePaused = false }
    };

    var fp1 = RailUIPanelLogic.ComputeStationSendPanelFingerprint("st-1", car, "", new[] { "st-c", "", "st-b" });
    var fpReordered = RailUIPanelLogic.ComputeStationSendPanelFingerprint("st-1", car, "", new[] { "st-b", "st-c" });
    Assert.That(fpReordered, Is.EqualTo(fp1));

    // Live Eitr charging does not change Send panel structural fingerprint
    car.OnboardEitr = 410f;
    var fpAfterCharge = RailUIPanelLogic.ComputeStationSendPanelFingerprint("st-1", car, "", new[] { "st-b", "st-c" });
    Assert.That(fpAfterCharge, Is.EqualTo(fp1));

    // Selecting pending destination or disabling schedule changes fingerprint
    var fpPending = RailUIPanelLogic.ComputeStationSendPanelFingerprint("st-1", car, "st-b", new[] { "st-b", "st-c" });
    Assert.That(fpPending, Is.Not.EqualTo(fp1));

    car.Schedule.Enabled = false;
    var fpScheduleOff = RailUIPanelLogic.ComputeStationSendPanelFingerprint("st-1", car, "", new[] { "st-b", "st-c" });
    Assert.That(fpScheduleOff, Is.Not.EqualTo(fp1));
  }

  [Test]
  public void ComputeCarControllerFingerprint_StaysStableOnFuelAndEitrUpdates()
  {
    Assert.That(RailUIPanelLogic.ComputeCarControllerFingerprint(null, 0, "", ""), Is.EqualTo("car|missing|0"));

    var car = new RailCarState
    {
      CarId = "car-1",
      Name = "Cursed Eikthyr",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st-1",
      OnboardEitr = 128f,
      OnboardStorageEitr = 10f,
      LocalWoodFuel = 45f,
      DisableDamageColliders = true,
      VerticalAlignMode = RailVerticalAlignMode.Bottom,
      YawSmoothingSeconds = 0.5f,
      HeightOffset = 0f,
      UseMinHeight = false,
      MinHeight = 0f
    };

    var fp1 = RailUIPanelLogic.ComputeCarControllerFingerprint(car, 0, "Alpha", "");

    car.OnboardEitr = 390f;
    car.OnboardStorageEitr = 200f;
    car.LocalWoodFuel = 12f;
    Assert.That(RailUIPanelLogic.ComputeCarControllerFingerprint(car, 0, "Alpha", ""), Is.EqualTo(fp1));

    car.Status = RailCarStatus.Moving;
    Assert.That(RailUIPanelLogic.ComputeCarControllerFingerprint(car, 0, "Alpha", "st-2"), Is.Not.EqualTo(fp1));
  }

  [Test]
  public void RailCarTelemetryTracker_DetectsVisibleEitrAndFuelChangesAndIgnoresSteadyState()
  {
    var tracker = new RailCarTelemetryTracker();
    Assert.That(tracker.HasSignificantChange(null), Is.False);
    Assert.That(tracker.HasSignificantChange(System.Array.Empty<RailCarState>()), Is.False);

    var car = new RailCarState
    {
      CarId = "car-1",
      OnboardEitr = 128f,
      OnboardEitrCapacity = 500f,
      OnboardStorageEitr = 0f,
      OnboardStorageCapacity = 0f,
      LocalWoodFuel = 50f,
      LocalWoodCapacity = 200f
    };

    // Unseen car triggers sync
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);

    // After recording broadcast, steady state returns false
    tracker.RecordBroadcast(new RailCarState?[] { null, new RailCarState { CarId = "" }, car }!);
    Assert.That(tracker.HasSignificantChange(new RailCarState?[] { null, new RailCarState { CarId = "" }, car }!), Is.False);

    // Sub-epsilon change that keeps the same displayed integer stays quiet
    car.OnboardEitr = 128.2f;
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.False);

    // Crossing displayed integer boundary (128 -> 129) triggers sync even below 0.5 delta
    car.OnboardEitr = 128.6f;
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);
    tracker.RecordBroadcast(new[] { car });
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.False);

    // Charging onboard Eitr triggers sync
    car.OnboardEitr = 153.6f;
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);
    tracker.RecordBroadcast(new[] { car });

    // Changing capacity, storage Eitr, storage capacity, wood fuel, wood capacity each trigger sync
    car.OnboardEitrCapacity = 600f;
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);
    tracker.RecordBroadcast(new[] { car });

    car.OnboardStorageEitr = 25f;
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);
    tracker.RecordBroadcast(new[] { car });

    car.OnboardStorageCapacity = 1000f;
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);
    tracker.RecordBroadcast(new[] { car });

    car.LocalWoodFuel = 48f;
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);
    tracker.RecordBroadcast(new[] { car });

    car.LocalWoodCapacity = 250f;
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);
    tracker.RecordBroadcast(new[] { car });

    // Removed car count mismatch triggers sync
    Assert.That(tracker.HasSignificantChange(System.Array.Empty<RailCarState>()), Is.True);

    // Clear resets baseline so existing car triggers again
    tracker.Clear();
    tracker.RecordBroadcast(null);
    Assert.That(tracker.HasSignificantChange(new[] { car }), Is.True);
  }

  [Test]
  public void BuildVehicleDestinationOptions_WhenOrphanedNearRoute_IncludesReconnectStations()
  {
    var sim = new RailNetworkSimulationCore();
    sim.Graph.MinPylonTowersPerLine = 1;
    sim.Graph.AddOrUpdateStation(
      new VehicleStationData("A", "Alpha", Vector3.zero, dockOffset: Vector3.zero),
      out _);
    sim.Graph.AddOrUpdateStation(
      new VehicleStationData("B", "Beta", new Vector3(100f, 0f, 0f), dockOffset: Vector3.zero),
      out _);
    sim.Graph.AddOrUpdateLine(
      "L1",
      "A",
      "B",
      new[] { new Vector3(50f, 0f, 0f) },
      out _,
      out _);

    var orphan = new RailCarState
    {
      CarId = "orphan",
      Status = RailCarStatus.Stopped,
      CurrentStationId = string.Empty
    };
    sim.RegisterOrUpdateCar(orphan);

    var options = RailUIPanelLogic.BuildVehicleDestinationOptions(
      sim,
      orphan,
      1000L,
      10f,
      2f,
      new Vector3(50f, 0f, 20f),
      25f);

    Assert.That(options.Select(o => o.StationId), Is.EquivalentTo(new[] { "A", "B" }));
    Assert.That(options.All(o => o.CanDispatch), Is.True);
    Assert.That(options.All(o => o.SummaryLabel.Contains("Reconnect")), Is.True);
  }

  [Test]
  public void BuildStationSendDestinationOptions_WhenStoppedMidLine_IncludesReturnToDepartureStationWithDistanceAndEta()
  {
    var sim = new RailNetworkSimulationCore();
    Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData("A", "Skywatch", Vector3.zero, 0f), out _), Is.True);
    Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData("B", "Station 2", new Vector3(100f, 0f, 0f), 0f), out _), Is.True);
    Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData("C", "Station 1", new Vector3(200f, 0f, 0f), 0f), out _), Is.True);
    Assert.That(sim.Graph.AddOrUpdateLine("L_AB", "A", "B", new List<Vector3> { new(33f, 0f, 0f), new(66f, 0f, 0f) }, out _, out _), Is.True);
    Assert.That(sim.Graph.AddOrUpdateLine("L_BC", "B", "C", new List<Vector3> { new(133f, 0f, 0f), new(166f, 0f, 0f) }, out _, out _), Is.True);

    var car = new RailCarState { CarId = "car1", Name = "Singing Lox-Pie", CurrentStationId = "A", Status = RailCarStatus.Docked };
    sim.RegisterOrUpdateCar(car);

    var fuel = new RailFuelConfig { RequireFuel = false };
    var t0 = 1_000_000_000L;

    // Docked at A: A is excluded from station send options
    var dockedOptions = RailUIPanelLogic.BuildStationSendDestinationOptions(sim, car, t0, 10f, 2f);
    Assert.That(dockedOptions.Select(o => o.StationId), Is.EquivalentTo(new[] { "B", "C" }));
    Assert.That(dockedOptions.All(o => o.CanDispatch && !o.IsReturnMidLine), Is.True);

    // Dispatch A -> C and stop mid-line on L_AB at 40m (after ExitingDock clearance + 2.8s at 10 m/s)
    Assert.That(sim.DispatchCarToStation("car1", "C", t0, false, 10f, 2f, in fuel, out _, out var dispatchErr), Is.True, dispatchErr);
    var tStop = t0 + TimeSpan.FromSeconds(car.ExitingDurationSeconds + 2.8f).Ticks;
    Assert.That(sim.StopCar("car1", tStop), Is.True);

    var stoppedOptions = RailUIPanelLogic.BuildStationSendDestinationOptions(sim, car, tStop, 10f, 2f);
    var returnOpt = stoppedOptions.Single(o => o.StationId == "A");
    Assert.That(returnOpt.IsReturnMidLine, Is.True);
    Assert.That(returnOpt.CanDispatch, Is.True);
    Assert.That(returnOpt.DistanceMeters, Is.EqualTo(40f).Within(1f));
    Assert.That(returnOpt.EstimatedSeconds, Is.EqualTo(4f).Within(0.2f));

    var forwardOpt = stoppedOptions.Single(o => o.StationId == "B");
    Assert.That(forwardOpt.IsReturnMidLine, Is.False);
    Assert.That(forwardOpt.DistanceMeters, Is.EqualTo(60f).Within(1f));
    Assert.That(forwardOpt.EstimatedSeconds, Is.EqualTo(6f).Within(0.2f));

    // One-way line without loop cannot reverse back to departure station
    var oneWaySim = new RailNetworkSimulationCore();
    oneWaySim.Graph.AddOrUpdateStation(new VehicleStationData("A", "Skywatch", Vector3.zero, 0f), out _);
    oneWaySim.Graph.AddOrUpdateStation(new VehicleStationData("B", "Station 2", new Vector3(100f, 0f, 0f), 0f), out _);
    oneWaySim.Graph.AddOrUpdateLine("L_ONE", "A", "B", new List<Vector3> { new(33f, 0f, 0f), new(66f, 0f, 0f) }, out _, out _, directionMode: RailLineDirectionMode.OneWay);
    var oneWayCar = new RailCarState { CarId = "ow1", CurrentStationId = "A", Status = RailCarStatus.Docked };
    oneWaySim.RegisterOrUpdateCar(oneWayCar);
    Assert.That(oneWaySim.DispatchCarToStation("ow1", "B", t0, false, 10f, 2f, in fuel, out _, out _), Is.True);
    Assert.That(oneWaySim.StopCar("ow1", tStop), Is.True);

    var oneWayOptions = RailUIPanelLogic.BuildStationSendDestinationOptions(oneWaySim, oneWayCar, tStop, 10f, 2f);
    Assert.That(oneWayOptions.Select(o => o.StationId), Is.EquivalentTo(new[] { "B" }));

    // Null guards
    Assert.That(RailUIPanelLogic.BuildStationSendDestinationOptions(null, car, tStop, 10f, 2f), Is.Empty);
    Assert.That(RailUIPanelLogic.BuildStationSendDestinationOptions(sim, null, tStop, 10f, 2f), Is.Empty);
  }

  [Test]
  public void BuildSendMapPickerAllowedStationIds_AllowsPickingCurrentStationWhenVehicleCanReturnToIt()
  {
    var returnOption = new RailVehicleDestinationOption("A", "Skywatch", false, true, true, 1, 40f, 4f, "Skywatch (Return)");
    var otherOption = new RailVehicleDestinationOption("B", "Station 2", false, false, true, 1, 60f, 6f, "Station 2");
    var dockedOption = new RailVehicleDestinationOption("A", "Skywatch", true, false, false, 0, 0f, 0f, "Skywatch (Current)");
    var emptyIdOption = new RailVehicleDestinationOption("", "Bad", false, false, true, 1, 10f, 1f, "Bad");

    // Mid-line stopped vehicle: current station A is dispatchable, so map picker allows clicking A
    var midLineAllowed = RailUIPanelLogic.BuildSendMapPickerAllowedStationIds(
      new[] { returnOption, otherOption, emptyIdOption }, "A", out var allowSourceMidLine);
    Assert.That(allowSourceMidLine, Is.True);
    Assert.That(midLineAllowed, Is.EquivalentTo(new[] { "A", "B" }));
    Assert.That(
      RailUIPanelLogic.CanClickInteractiveMapStation(true, isSource: true, allowSourceMidLine, "A", midLineAllowed),
      Is.True);
    Assert.That(
      RailUIPanelLogic.CanClickInteractiveMapStation(true, isSource: false, allowSourceMidLine, "DISCONNECTED", midLineAllowed),
      Is.False);

    // Docked vehicle at A: A is NOT dispatchable, so map picker blocks clicking A
    var dockedAllowed = RailUIPanelLogic.BuildSendMapPickerAllowedStationIds(
      new[] { dockedOption, otherOption }, "A", out var allowSourceDocked);
    Assert.That(allowSourceDocked, Is.False);
    Assert.That(dockedAllowed, Is.EquivalentTo(new[] { "B" }));
    Assert.That(
      RailUIPanelLogic.CanClickInteractiveMapStation(true, isSource: true, allowSourceDocked, "A", dockedAllowed),
      Is.False);

    // Null / empty guards
    var emptyAllowed = RailUIPanelLogic.BuildSendMapPickerAllowedStationIds(null, "A", out var allowNull);
    Assert.That(emptyAllowed, Is.Empty);
    Assert.That(allowNull, Is.False);
  }

  [Test]
  public void BuildReachableSendDestinations_IncludesCurrentStationWhenVehicleIsStoppedMidLine()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData("A", "Skywatch", Vector3.zero, 0f), out _);
    graph.AddOrUpdateStation(new VehicleStationData("B", "Station 2", new Vector3(100f, 0f, 0f), 0f), out _);
    graph.AddOrUpdateLine("L1", "A", "B", new List<Vector3> { new(33f, 0f, 0f), new(66f, 0f, 0f) }, out _, out _);

    var stoppedCar = new RailCarState { CarId = "c1", CurrentStationId = "A", Status = RailCarStatus.Stopped };
    var destinations = RailUIPanelLogic.BuildReachableSendDestinations(graph, stoppedCar, "A", new Vector3(40f, 0f, 0f));
    Assert.That(destinations.Select(d => d.Id), Is.EquivalentTo(new[] { "A", "B" }));
  }

  [Test]
  public void FormatStationPowerOverview_HandlesConnectedDisconnectedAndEdgeValues()
  {
    var connected = RailUIPanelLogic.FormatStationPowerOverview("net_1", 800f, 1000f, 2, 1250f, 2000f);
    Assert.That(connected, Does.Contain("Dedicated Station Power (net_1): 800/1000 Eitr"));
    Assert.That(connected, Does.Contain("Rail Network Storage (2 net(s)): 1250/2000 Eitr"));

    var noCap = RailUIPanelLogic.FormatStationPowerOverview("net_1", 320f, 0f, 1, 320f, 0f);
    Assert.That(noCap, Does.Contain("Dedicated Station Power (net_1): 320 Eitr"));
    Assert.That(noCap, Does.Contain("Rail Network Storage (1 net(s)): 320 Eitr"));

    var disconnected = RailUIPanelLogic.FormatStationPowerOverview(null, float.NaN, -5f, 0, float.PositiveInfinity, 0f);
    Assert.That(disconnected, Does.Contain("Dedicated Station Power: Not Connected (0 Eitr)"));
    Assert.That(disconnected, Does.Contain("Rail Network Storage: Not Connected (0 Eitr)"));
  }

  [Test]
  public void DockOffset_DefaultStepIsHalfMeterAndStepRoundsAndClamps()
  {
    Assert.That(RailUIPanelLogic.DefaultDockOffsetStep, Is.EqualTo(0.5f));

    var start = new Vector3(11.5f, 0f, 14f);
    Assert.That(RailUIPanelLogic.StepDockOffset(start, Vector3.right), Is.EqualTo(new Vector3(12f, 0f, 14f)));
    Assert.That(RailUIPanelLogic.StepDockOffset(start, Vector3.left), Is.EqualTo(new Vector3(11f, 0f, 14f)));
    Assert.That(RailUIPanelLogic.StepDockOffset(start, Vector3.up, 0.25f), Is.EqualTo(new Vector3(11.5f, 0.25f, 14f)));
    Assert.That(RailUIPanelLogic.StepDockOffset(start, Vector3.forward, -1f), Is.EqualTo(new Vector3(11.5f, 0f, 14.5f)));
    Assert.That(RailUIPanelLogic.StepDockOffset(start, Vector3.forward, float.NaN), Is.EqualTo(new Vector3(11.5f, 0f, 14.5f)));
    Assert.That(RailUIPanelLogic.StepDockOffset(new Vector3(999.9f, -999.9f, float.NaN), Vector3.right, 1f),
      Is.EqualTo(new Vector3(1000f, -999.9f, 0f)));
  }

  [Test]
  public void DockOffset_FormattingShowsFineDecimalsAndNormalizesZero()
  {
    Assert.That(RailUIPanelLogic.FormatDockOffsetComponent(0f), Is.EqualTo("0"));
    Assert.That(RailUIPanelLogic.FormatDockOffsetComponent(-0.0000001f), Is.EqualTo("0"));
    Assert.That(RailUIPanelLogic.FormatDockOffsetComponent(float.NaN), Is.EqualTo("0"));
    Assert.That(RailUIPanelLogic.FormatDockOffsetComponent(0.5f), Is.EqualTo("0.5"));
    Assert.That(RailUIPanelLogic.FormatDockOffsetComponent(-1.25f), Is.EqualTo("-1.25"));

    var label = RailUIPanelLogic.FormatDockOffsetLabel("Boarding Dock Offset", new Vector3(11.25f, 0f, 14.5f));
    Assert.That(label, Is.EqualTo("Boarding Dock Offset (Local X:11.25m, Y:0m, Z:14.5m):"));
    Assert.That(RailUIPanelLogic.FormatDockOffsetLabel(" ", Vector3.zero),
      Is.EqualTo("Dock Offset (Local X:0m, Y:0m, Z:0m):"));
  }

  [Test]
  public void TryParseDockOffset_ParsesValidCustomValuesAndRejectsInvalidInputs()
  {
    Assert.That(RailUIPanelLogic.TryParseDockOffset(" 11.25 ", "-0.1", "14.5", out var parsed, out var error), Is.True);
    Assert.That(error, Is.Empty);
    Assert.That(parsed, Is.EqualTo(new Vector3(11.25f, -0.1f, 14.5f)));

    Assert.That(RailUIPanelLogic.TryParseDockOffset("", "0", "0", out _, out error), Is.False);
    Assert.That(error, Does.Contain("X"));

    Assert.That(RailUIPanelLogic.TryParseDockOffset("0", "abc", "0", out _, out error), Is.False);
    Assert.That(error, Does.Contain("Y"));

    Assert.That(RailUIPanelLogic.TryParseDockOffset("0", "0", "NaN", out _, out error), Is.False);
    Assert.That(error, Does.Contain("Z"));

    Assert.That(RailUIPanelLogic.TryParseDockOffset("1001", "0", "0", out _, out error), Is.False);
    Assert.That(error, Does.Contain("1000"));
  }

  [Test]
  public void ComputeStationVehiclesTableFingerprint_IncludesNonRailDockVehicles_AndFormatsStatus()
  {
    var waterNear = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Vehicle,
      TargetId = "vehicle_10",
      DisplayName = "Drakkar",
      VariantLabel = "Water",
      IsInRange = true,
      HasDockClamp = true,
      StatusBadge = "In Range"
    };
    var landFar = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Vehicle,
      TargetId = "vehicle_20",
      DisplayName = "Wagon",
      VariantLabel = "Land",
      DistanceMeters = 150f,
      IsInRange = false,
      HasDockClamp = false,
      StatusBadge = "Out of Range (150m / 30m — 120m closer)"
    };

    var fpCurrent = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", null, null, true, 0, true, null, new[] { waterNear, landFar }, requireDockClampOnVehicle: true);
    Assert.That(fpCurrent, Does.Contain("D1:vehicle_10|Drakkar|Water|In Range|0|1;"));
    Assert.That(fpCurrent, Does.Not.Contain("vehicle_20"));

    var fpAll = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", null, null, false, 0, true, null, new[] { waterNear, landFar }, requireDockClampOnVehicle: true);
    Assert.That(fpAll, Does.Contain("D2:"));
    Assert.That(fpAll, Does.Contain("vehicle_20"));

    Assert.That(RailUIPanelLogic.FormatStationDockVehicleStatus(null, richText: true), Is.Empty);
    Assert.That(RailUIPanelLogic.FormatStationDockVehicleStatus(waterNear, richText: false), Is.EqualTo("In Range"));
    Assert.That(RailUIPanelLogic.FormatStationDockVehicleStatus(waterNear, richText: true), Is.EqualTo("<color=#88DDFF>In Range</color>"));
    waterNear.IsDockedHere = true;
    waterNear.StatusBadge = "Docked Here";
    Assert.That(RailUIPanelLogic.FormatStationDockVehicleStatus(waterNear, richText: true), Is.EqualTo("<color=#88FF88>Docked Here</color>"));
    landFar.StatusBadge = "Needs Dock Clamp";
    Assert.That(RailUIPanelLogic.FormatStationDockVehicleStatus(landFar, richText: true), Is.EqualTo("<color=#FFCC66>Needs Dock Clamp</color>"));

    // PvP channel privacy + Admin-only All-mode visibility
    var enemyBoat = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Vehicle,
      TargetId = "vehicle_30",
      DisplayName = "Raider",
      VariantLabel = "Water",
      DistanceMeters = 12f,
      IsInRange = true,
      IsChannelCompatible = false,
      DockChannels = "clan_b",
      StatusBadge = "Channel Mismatch"
    };
    var fpAllPlayer = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", null, null, false, 0, true, null, new[] { waterNear, enemyBoat }, requireDockClampOnVehicle: true, isAdmin: false);
    Assert.That(fpAllPlayer, Does.Not.Contain("vehicle_30"));

    var fpCurrentAdmin = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", null, null, true, 0, true, null, new[] { waterNear, enemyBoat }, requireDockClampOnVehicle: true, isAdmin: true);
    Assert.That(fpCurrentAdmin, Does.Not.Contain("vehicle_30"));

    var fpAllAdmin = RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
      "st-1", null, null, false, 0, true, null, new[] { waterNear, enemyBoat }, requireDockClampOnVehicle: true, isAdmin: true);
    Assert.That(fpAllAdmin, Does.Contain("vehicle_30"));

    Assert.That(
      RailUIPanelLogic.FormatStationDockVehicleStatus(enemyBoat, richText: false, isAdmin: true),
      Is.EqualTo("[Admin Only] Different Dock Channel (clan_b)"));
    Assert.That(
      RailUIPanelLogic.FormatStationDockVehicleStatus(enemyBoat, richText: true, isAdmin: true),
      Is.EqualTo("<color=#FFCC66>[Admin Only] Different Dock Channel (clan_b)</color>"));
  }
}
