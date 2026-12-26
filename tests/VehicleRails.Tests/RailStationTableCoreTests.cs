using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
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
}
