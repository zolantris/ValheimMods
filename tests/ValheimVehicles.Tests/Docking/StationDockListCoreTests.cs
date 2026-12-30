using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Docking;

namespace ValheimVehicles.Tests.Docking;

[TestFixture]
public class StationDockListCoreTests
{
  [Test]
  public void FilterAndSort_DefaultsToDistanceAscWithDeterministicTieBreaking()
  {
    var candidates = new List<StationDockCandidate>
    {
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_b", DisplayName = "Beta Harbor", VariantLabel = "Station", DistanceMeters = 10f, StatusBadge = "In Range" },
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_a", DisplayName = "Alpha Harbor", VariantLabel = "Station", DistanceMeters = 10f, StatusBadge = "In Range" },
      new() { TargetKind = StationDockTargetKind.Vehicle, TargetId = "veh_1", DisplayName = "Longship", VariantLabel = "Water", DistanceMeters = 5f, StatusBadge = "In Range" },
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_c", DisplayName = "Gamma Outpost", VariantLabel = "Station", DistanceMeters = 25f, StatusBadge = "Out of Range" }
    };

    var state = new GuiListState(sortAscending: true);
    var asc = StationDockListCore.FilterAndSort(candidates, state, StationDockSortField.Distance);

    Assert.That(asc.Select(x => x.TargetId), Is.EqualTo(new[] { "veh_1", "st_a", "st_b", "st_c" }));

    // Toggle DESC reverses distance order while keeping deterministic tie-breaking
    state.ToggleSortDirection();
    var desc = StationDockListCore.FilterAndSort(candidates, state, StationDockSortField.Distance);
    Assert.That(desc.Select(x => x.TargetId), Is.EqualTo(new[] { "st_c", "st_a", "st_b", "veh_1" }));

    // Sort by Name ASC & DESC
    state.Reset(sortAscending: true);
    var nameAsc = StationDockListCore.FilterAndSort(candidates, state, StationDockSortField.Name);
    Assert.That(nameAsc.Select(x => x.DisplayName), Is.EqualTo(new[] { "Alpha Harbor", "Beta Harbor", "Gamma Outpost", "Longship" }));

    state.ToggleSortDirection();
    var nameDesc = StationDockListCore.FilterAndSort(candidates, state, StationDockSortField.Name);
    Assert.That(nameDesc.Select(x => x.DisplayName), Is.EqualTo(new[] { "Longship", "Gamma Outpost", "Beta Harbor", "Alpha Harbor" }));

    // Search filters by name, variant, and status badge
    state.Reset(sortAscending: true);
    state.SetSearchQuery("  water ");
    var waterOnly = StationDockListCore.FilterAndSort(candidates, state);
    Assert.That(waterOnly.Select(x => x.TargetId), Is.EqualTo(new[] { "veh_1" }));

    state.SetSearchQuery("out of range");
    var outOfRange = StationDockListCore.FilterAndSort(candidates, state);
    Assert.That(outOfRange.Select(x => x.TargetId), Is.EqualTo(new[] { "st_c" }));

    // Empty / null handling
    Assert.That(StationDockListCore.FilterAndSort(null, state), Is.Empty);
    Assert.That(StationDockListCore.FilterAndSort(new List<StationDockCandidate>(), state), Is.Empty);

    // Tie-breakers when DisplayName and Distance match: TargetKind then TargetId
    var tied = new List<StationDockCandidate>
    {
      new() { TargetKind = StationDockTargetKind.Vehicle, TargetId = "veh_2", DisplayName = "Harbor", VariantLabel = "Water", DistanceMeters = 10f },
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_2", DisplayName = "Harbor", VariantLabel = "Station", DistanceMeters = 10f },
      new() { TargetKind = StationDockTargetKind.Station, TargetId = "st_1", DisplayName = "Harbor", VariantLabel = "Station", DistanceMeters = 10f }
    };
    state.Reset(sortAscending: true);
    var tiedByName = StationDockListCore.FilterAndSort(tied, state, StationDockSortField.Name);
    Assert.That(tiedByName.Select(x => x.TargetId), Is.EqualTo(new[] { "st_1", "st_2", "veh_2" }));
  }
}
