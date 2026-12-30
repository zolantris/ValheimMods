using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailStationTableCoreTests
{
  [Test]
  public void FilterAndSortDestinations_FiltersByNameAndSortsByDistance()
  {
    var destinations = new[]
    {
      new RailStationTableDestination("a", "Alpha", 25f),
      new RailStationTableDestination("b", "Beta", 10f),
      new RailStationTableDestination("g", "Gamma", 40f)
    };

    var nearest = RailStationTableCore.FilterAndSortDestinations(destinations, "a",
      RailStationTableSort.Distance, true);

    Assert.That(nearest.ConvertAll(x => x.Id), Is.EqualTo(new[] { "b", "a", "g" }));
  }

  [Test]
  public void FilterAndSortDestinations_SortsNameDescending()
  {
    var destinations = new[]
    {
      new RailStationTableDestination("a", "Alpha", 25f),
      new RailStationTableDestination("b", "Beta", 10f)
    };

    var sorted = RailStationTableCore.FilterAndSortDestinations(destinations, string.Empty,
      RailStationTableSort.Name, false);

    Assert.That(sorted.ConvertAll(x => x.Name), Is.EqualTo(new[] { "Beta", "Alpha" }));
  }

  [Test]
  public void FilterAndSort_GenericFiltersSearchAndNetwork()
  {
    var rows = new[] { ("Alpha", 10f), ("Beta", 5f), ("Alpine", 30f) };

    var filtered = RailStationTableCore.FilterAndSort(
      rows,
      "alp",
      row => row.Item1,
      row => row.Item2,
      null,
      RailStationTableSort.Name,
      true,
      row => row.Item2 < 20f);

    Assert.That(filtered, Has.Count.EqualTo(1));
    Assert.That(filtered[0].Item1, Is.EqualTo("Alpha"));
  }

  [Test]
  public void CycleDistanceOrNameSort_CyclesThroughAllFourSortStates()
  {
    Assert.That(
      RailStationTableCore.CycleDistanceOrNameSort(RailStationTableSort.Distance, true),
      Is.EqualTo((RailStationTableSort.Distance, false)));
    Assert.That(
      RailStationTableCore.CycleDistanceOrNameSort(RailStationTableSort.Distance, false),
      Is.EqualTo((RailStationTableSort.Name, true)));
    Assert.That(
      RailStationTableCore.CycleDistanceOrNameSort(RailStationTableSort.Name, true),
      Is.EqualTo((RailStationTableSort.Name, false)));
    Assert.That(
      RailStationTableCore.CycleDistanceOrNameSort(RailStationTableSort.Name, false),
      Is.EqualTo((RailStationTableSort.Distance, true)));
  }

  [Test]
  public void BuildConnectedStopDestinations_ExcludesOrphansAndDefaultsToClosestFirst()
  {
    Assert.That(
      RailStationTableCore.BuildConnectedStopDestinations(null, null, "A", Vector3.zero),
      Is.Empty);

    var graph = new RailNetworkGraph();
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "Main", Position = Vector3.zero }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "Far Outpost", Position = new Vector3(60f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "C", Name = "Near Pier", Position = new Vector3(30f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateStation(new VehicleStationData { StationId = "ORPHAN", Name = "Orphan", Position = new Vector3(5f, 0f, 0f) }, out _), Is.True);
    Assert.That(graph.AddOrUpdateLine("L1", "A", "B", new List<Vector3> { new(20f, 0f, 0f), new(40f, 0f, 0f) }, out _, out _), Is.True);
    Assert.That(graph.AddOrUpdateLine("L2", "A", "C", new List<Vector3> { new(10f, 0f, 0f), new(20f, 0f, 0f) }, out _, out _), Is.True);

    var car = new RailCarState { CarId = "car-1", CurrentStationId = "A" };
    var destinations = RailStationTableCore.BuildConnectedStopDestinations(graph, car, "A", Vector3.zero);
    var sortedClosestFirst = RailStationTableCore.FilterAndSortDestinations(
      destinations,
      string.Empty,
      RailStationTableSort.Distance,
      true);

    Assert.That(sortedClosestFirst.ConvertAll(d => d.Id), Is.EqualTo(new[] { "A", "C", "B" }));
    Assert.That(sortedClosestFirst.Exists(d => d.Id == "ORPHAN"), Is.False);
  }

  [Test]
  public void FilterAndSortDestinations_TieBreaksEqualDistancesByName()
  {
    var destinations = new[]
    {
      new RailStationTableDestination("z", "Zeta", 10f),
      new RailStationTableDestination("a", "Alpha", 10f)
    };

    var sorted = RailStationTableCore.FilterAndSortDestinations(
      destinations,
      string.Empty,
      RailStationTableSort.Distance,
      true);

    Assert.That(sorted.ConvertAll(d => d.Name), Is.EqualTo(new[] { "Alpha", "Zeta" }));
  }

  [Test]
  public void FilterAndSort_SortsByNullableDistanceAndStatusAndFiltersDestinations()
  {
    var rows = new (string Name, float? Dist, string Status)[]
    {
      ("NoPosB", null, "Paused"),
      ("Far", 50f, "Active"),
      ("NoPosA", null, "Paused"),
      ("Near", 10f, "Active")
    };

    var byDistance = RailStationTableCore.FilterAndSort(
      rows,
      string.Empty,
      r => r.Name,
      r => r.Dist,
      r => r.Status,
      RailStationTableSort.Distance,
      true);
    Assert.That(byDistance.ConvertAll(r => r.Name), Is.EqualTo(new[] { "Near", "Far", "NoPosA", "NoPosB" }));

    var byStatusDesc = RailStationTableCore.FilterAndSort(
      rows,
      string.Empty,
      r => r.Name,
      r => r.Dist,
      r => r.Status,
      RailStationTableSort.Status,
      false);
    Assert.That(byStatusDesc[0].Status, Is.EqualTo("Paused"));
    Assert.That(byStatusDesc[^1].Status, Is.EqualTo("Active"));

    var dests = new[]
    {
      new RailStationTableDestination("a", "Alpha", 10f),
      new RailStationTableDestination("b", "Beta", 20f)
    };
    var filteredDests = RailStationTableCore.FilterAndSortDestinations(
      dests,
      "beta",
      RailStationTableSort.Name,
      true);
    Assert.That(filteredDests.ConvertAll(d => d.Id), Is.EqualTo(new[] { "b" }));
  }

  [Test]
  public void BuildUnifiedVehicleRows_CombinesRailAndNonRailVehicles_FiltersScopeAndSearch_AndSorts()
  {
    var railConnected = new RailCarState { CarId = "rail-1", Name = "Express Train" };
    var railRemote = new RailCarState { CarId = "rail-2", Name = "Remote Freight" };
    var connectedIds = new HashSet<string> { "rail-1" };

    var waterNear = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Vehicle,
      TargetId = "vehicle_101",
      VehiclePersistentId = 101,
      DisplayName = "Viking Longship",
      VariantLabel = "Water",
      DistanceMeters = 9f,
      IsInRange = true,
      HasDockClamp = true,
      StatusBadge = "In Range"
    };
    var landDocked = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Vehicle,
      TargetId = "vehicle_102",
      VehiclePersistentId = 102,
      DisplayName = "Iron Rover",
      VariantLabel = "Land",
      DistanceMeters = 4f,
      IsInRange = true,
      IsDockedHere = true,
      HasDockClamp = true,
      StatusBadge = "Docked Here"
    };
    var airFar = new StationDockCandidate
    {
      TargetKind = StationDockTargetKind.Vehicle,
      TargetId = "vehicle_103",
      VehiclePersistentId = 103,
      DisplayName = "Sky Cruiser",
      VariantLabel = "Air",
      DistanceMeters = 120f,
      IsInRange = false,
      HasDockClamp = true,
      StatusBadge = "Out of Range"
    };

    // Current scope keeps connected rail car + in-range/docked water & land vehicles, excludes remote rail & far airship
    var currentRows = RailStationTableCore.BuildUnifiedVehicleRows(
      new[] { railConnected, railRemote },
      connectedIds,
      car => car.CarId == "rail-1" ? 15f : 200f,
      _ => "Docked",
      new[] { waterNear, landDocked, airFar },
      string.Empty,
      RailStationTableSort.Distance,
      true,
      currentNetworkOrRangeOnly: true);

    Assert.That(currentRows.Count, Is.EqualTo(3));
    Assert.That(currentRows.ConvertAll(r => r.DisplayName), Is.EqualTo(new[] { "Iron Rover", "Viking Longship", "Express Train" }));
    Assert.That(currentRows[0].IsRailVehicle, Is.False);
    Assert.That(currentRows[1].IsRailVehicle, Is.False);
    Assert.That(currentRows[2].IsRailVehicle, Is.True);

    // All scope includes remote rail car and out-of-range airship
    var allRows = RailStationTableCore.BuildUnifiedVehicleRows(
      new[] { railConnected, railRemote },
      connectedIds,
      car => car.CarId == "rail-1" ? 15f : 200f,
      _ => "Docked",
      new[] { waterNear, landDocked, airFar },
      string.Empty,
      RailStationTableSort.Name,
      true,
      currentNetworkOrRangeOnly: false);
    Assert.That(allRows.Count, Is.EqualTo(5));

    // Search matches variant label ("water")
    var waterSearch = RailStationTableCore.BuildUnifiedVehicleRows(
      new[] { railConnected },
      connectedIds,
      _ => 15f,
      _ => "Docked",
      new[] { waterNear, landDocked },
      "water",
      RailStationTableSort.Name,
      true,
      currentNetworkOrRangeOnly: false);
    Assert.That(waterSearch.Count, Is.EqualTo(1));
    Assert.That(waterSearch[0].DisplayName, Is.EqualTo("Viking Longship"));
  }
}
