using System.Collections.Generic;
using System;
using NUnit.Framework;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Fabrication;

namespace ValheimVehicles.Tests.Fabrication;

[TestFixture]
public class ScrapVehicleListCoreTests
{
  [Test]
  public void FilterAndSort_SearchesNameAndTypeAndDefaultsNearestFirst()
  {
    var items = new List<ScrapVehicleListItem>
    {
      new(1, "Captain's Cart", "Land", 40f),
      new(2, "Harbor Hauler", "Water", 10f),
      new(3, "Rail Runner", "Rail", 20f)
    };

    var byType = ScrapVehicleListCore.FilterAndSort(items, "rail", true);
    Assert.That(byType.ConvertAll(x => x.VehiclePersistentId), Is.EqualTo(new[] { 3 }));

    var nearest = ScrapVehicleListCore.FilterAndSort(items, "ha", true);
    Assert.That(nearest.ConvertAll(x => x.VehiclePersistentId), Is.EqualTo(new[] { 2 }));

    var allNearest = ScrapVehicleListCore.FilterAndSort(items, string.Empty, true);
    Assert.That(allNearest.ConvertAll(x => x.VehiclePersistentId), Is.EqualTo(new[] { 2, 3, 1 }));
  }

  [Test]
  public void FilterAndSort_SortsNameAndTieBreaksByName()
  {
    var items = new List<ScrapVehicleListItem>
    {
      new(1, "Zeta", "Water", 10f),
      new(2, "Alpha", "Land", 10f),
      new(3, "Beta", "Rail", 30f)
    };

    var sorted = ScrapVehicleListCore.FilterAndSort(items, string.Empty, false);

    Assert.That(sorted.ConvertAll(x => x.VehicleName), Is.EqualTo(new[] { "Alpha", "Beta", "Zeta" }));

    var distanceTies = ScrapVehicleListCore.FilterAndSort(items, string.Empty, true);
    Assert.That(distanceTies.ConvertAll(x => x.VehicleName), Is.EqualTo(new[] { "Alpha", "Zeta", "Beta" }));
  }

  [Test]
  public void FilterAndSort_TrimsSearchAndHandlesEmptyData()
  {
    var items = new List<ScrapVehicleListItem>
    {
      new(1, "Ocean Runner", "Water", 5f)
    };

    Assert.That(ScrapVehicleListCore.FilterAndSort(items, "  WATER  ", true),
      Has.Count.EqualTo(1));
    Assert.That(ScrapVehicleListCore.FilterAndSort(new List<ScrapVehicleListItem>(), "water", true),
      Is.Empty);
  }

  [Test]
  public void FilterAndSort_SupportsDistanceAscendingAndDescending()
  {
    var items = new List<ScrapVehicleListItem>
    {
      new(1, "Far", "Water", 40f),
      new(2, "Near", "Land", 10f),
      new(3, "Middle", "Rail", 20f)
    };

    var ascending = ScrapVehicleListCore.FilterAndSort(items, string.Empty, true, true);
    Assert.That(ascending.ConvertAll(x => x.VehiclePersistentId), Is.EqualTo(new[] { 2, 3, 1 }));

    var descending = ScrapVehicleListCore.FilterAndSort(items, string.Empty, true, false);
    Assert.That(descending.ConvertAll(x => x.VehiclePersistentId), Is.EqualTo(new[] { 1, 3, 2 }));
  }

  [Test]
  public void GuiListState_ResetsSearchAndTogglesDirection()
  {
    var state = new GuiListState();
    Assert.That(state.SearchQuery, Is.Empty);
    Assert.That(state.SortAscending, Is.True);

    Assert.That(state.SetSearchQuery("  Ship  "), Is.True);
    Assert.That(state.SearchQuery, Is.EqualTo("Ship"));
    Assert.That(state.SetSearchQuery("Ship"), Is.False);
    state.ToggleSortDirection();
    Assert.That(state.SortAscending, Is.False);
    Assert.That(state.SetSortAscending(false), Is.False);

    state.Reset(false);
    Assert.That(state.SearchQuery, Is.Empty);
    Assert.That(state.SortAscending, Is.False);
  }

  [TestCase(true, "↑")]
  [TestCase(false, "↓")]
  public void GuiListFilterCore_FormatsCurrentSortDirection(bool ascending, string expected)
  {
    Assert.That(GuiListFilterCore.GetSortDirectionArrow(ascending), Is.EqualTo(expected));
  }

  [Test]
  public void GuiListFilterCore_SearchesAndSortsDistance()
  {
    Assert.That(GuiListFilterCore.FilterAndSort<ScrapVehicleListItem>(
      null!,
      "ship",
      null!,
      null,
      true,
      true), Is.Empty);

    var items = new List<ScrapVehicleListItem>
    {
      new(1, "Far Ship", "Water", 40f),
      new(2, "Near Cart", "Land", 10f)
    };

    var found = GuiListFilterCore.FilterAndSort(
      items,
      "land",
      item => new[] { item.VehicleName, item.VehicleType },
      item => item.Distance,
      true,
      true);
    Assert.That(found.ConvertAll(x => x.VehiclePersistentId), Is.EqualTo(new[] { 2 }));

    var closest = GuiListFilterCore.FilterAndSort(
      items,
      string.Empty,
      item => new[] { item.VehicleName, item.VehicleType },
      item => item.Distance,
      true,
      true);
    Assert.That(closest.ConvertAll(x => x.VehiclePersistentId), Is.EqualTo(new[] { 2, 1 }));

    var farthest = GuiListFilterCore.FilterAndSort(
      items,
      string.Empty,
      item => new[] { item.VehicleName, item.VehicleType },
      item => item.Distance,
      true,
      false);
    Assert.That(farthest.ConvertAll(x => x.VehiclePersistentId), Is.EqualTo(new[] { 1, 2 }));
  }

  [Test]
  public void FabricationSnapshotChangeTracker_IgnoresDuplicateStateButAcceptsActualChanges()
  {
    var tracker = new FabricationSnapshotChangeTracker();
    Assert.That(FabricationSnapshotChangeTracker.ComputeFingerprint(null), Is.Empty);
    Assert.That(tracker.TryMarkChanged(null), Is.False);
    Assert.That(tracker.TryMarkChanged(new StationFabricationSnapshot { StationId = " " }), Is.False);

    var snapshot = new StationFabricationSnapshot
    {
      StationId = "station-1",
      State = FabricationState.Fabricating,
      BuiltPieceCount = 2,
      TotalPieceCount = 5,
      PinnedPlan = new FabricationPlanSummary
      {
        BlueprintHash = "hash",
        VehicleName = "Barge",
        ResourceCosts = new Dictionary<string, int>
        {
          ["Wood"] = 10,
          ["Iron"] = 2
        }
      }
    };

    Assert.That(tracker.TryMarkChanged(snapshot), Is.True);
    Assert.That(tracker.TryMarkChanged(snapshot), Is.False);

    var duplicateWithDifferentDictionaryOrder = new StationFabricationSnapshot
    {
      StationId = snapshot.StationId,
      State = snapshot.State,
      BuiltPieceCount = snapshot.BuiltPieceCount,
      TotalPieceCount = snapshot.TotalPieceCount,
      PinnedPlan = new FabricationPlanSummary
      {
        BlueprintHash = snapshot.PinnedPlan.BlueprintHash,
        VehicleName = snapshot.PinnedPlan.VehicleName,
        ResourceCosts = new Dictionary<string, int>
        {
          ["Iron"] = 2,
          ["Wood"] = 10
        }
      }
    };
    Assert.That(tracker.TryMarkChanged(duplicateWithDifferentDictionaryOrder), Is.False);

    duplicateWithDifferentDictionaryOrder.BuiltPieceCount++;
    Assert.That(tracker.TryMarkChanged(duplicateWithDifferentDictionaryOrder), Is.True);
  }

  [Test]
  public void FabricationSnapshotChangeTracker_HandlesMissingPlanAndCollections()
  {
    var noPlan = new StationFabricationSnapshot { StationId = "station-no-plan" };
    Assert.That(
      FabricationSnapshotChangeTracker.ComputeFingerprint(noPlan),
      Does.EndWith("-1;"));

    noPlan.PinnedPlan = new FabricationPlanSummary
    {
      ResourceCosts = null!,
      PrefabCounts = null!
    };
    Assert.That(
      FabricationSnapshotChangeTracker.ComputeFingerprint(noPlan),
      Does.Contain("-1;-1;"));
  }
}
