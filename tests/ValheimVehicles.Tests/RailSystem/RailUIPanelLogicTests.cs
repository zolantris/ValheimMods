using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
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
}
