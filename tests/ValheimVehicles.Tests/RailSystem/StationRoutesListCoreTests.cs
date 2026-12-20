using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class StationRoutesListCoreTests
{
  [Test]
  public void FilterAndSortAvailableStations_DefaultsToClosestFirst()
  {
    var items = new List<AvailableStationRouteListItem>
    {
      new("st_elder", "Elder Bluff", 44f),
      new("st_aegir", "Aegir's Port", 1f),
      new("st_raven_b", "Raven Hearth", 3f),
      new("st_blah", "Blah", 2f),
      new("st_2a", "station_2a", 45f)
    };

    var result = StationRoutesListCore.FilterAndSortAvailableStations(items, string.Empty);

    Assert.That(result.Count, Is.EqualTo(5));
    Assert.That(result[0].StationId, Is.EqualTo("st_aegir"));
    Assert.That(result[1].StationId, Is.EqualTo("st_blah"));
    Assert.That(result[2].StationId, Is.EqualTo("st_raven_b"));
    Assert.That(result[3].StationId, Is.EqualTo("st_elder"));
    Assert.That(result[4].StationId, Is.EqualTo("st_2a"));
  }

  [Test]
  public void FilterAndSortAvailableStations_DescendingSortsFarthestFirst()
  {
    var items = new List<AvailableStationRouteListItem>
    {
      new("st_aegir", "Aegir's Port", 1f),
      new("st_elder", "Elder Bluff", 44f),
      new("st_blah", "Blah", 2f)
    };

    var result = StationRoutesListCore.FilterAndSortAvailableStations(items, null, ascending: false);

    Assert.That(result[0].StationId, Is.EqualTo("st_elder"));
    Assert.That(result[1].StationId, Is.EqualTo("st_blah"));
    Assert.That(result[2].StationId, Is.EqualTo("st_aegir"));
  }

  [Test]
  public void FilterAndSortAvailableStations_TieBreaksByNameThenId()
  {
    var items = new List<AvailableStationRouteListItem>
    {
      new("st_2", "Raven Hearth", 2f),
      new("st_1", "Raven Hearth", 2f),
      new("st_0", "Blah", 2f)
    };

    var result = StationRoutesListCore.FilterAndSortAvailableStations(items, "  ", ascending: true);

    Assert.That(result[0].StationId, Is.EqualTo("st_0"));
    Assert.That(result[1].StationId, Is.EqualTo("st_1"));
    Assert.That(result[2].StationId, Is.EqualTo("st_2"));
  }

  [Test]
  public void FilterAndSortAvailableStations_FiltersByNameOrIdCaseInsensitive()
  {
    var items = new List<AvailableStationRouteListItem>
    {
      new("st_elder", "Elder Bluff", 44f),
      new("st_aegir", "Aegir's Port", 1f),
      new("station_2a", "station_2a", 45f)
    };

    var byName = StationRoutesListCore.FilterAndSortAvailableStations(items, "  port ");
    Assert.That(byName.Count, Is.EqualTo(1));
    Assert.That(byName[0].StationId, Is.EqualTo("st_aegir"));

    var byId = StationRoutesListCore.FilterAndSortAvailableStations(items, "ST_ELDER");
    Assert.That(byId.Count, Is.EqualTo(1));
    Assert.That(byId[0].StationName, Is.EqualTo("Elder Bluff"));
  }

  [Test]
  public void FilterAndSortAvailableStations_HandlesNullInputAndNullFields()
  {
    Assert.That(StationRoutesListCore.FilterAndSortAvailableStations(null, "a"), Is.Empty);

    var item = new AvailableStationRouteListItem(null!, null!, 5f);
    Assert.That(item.StationId, Is.EqualTo(string.Empty));
    Assert.That(item.StationName, Is.EqualTo(string.Empty));
  }

  [Test]
  public void FilterAndSortConnectedRoutes_DefaultsToShortestDistanceFirst()
  {
    var routes = new List<StationRouteTableEntry>
    {
      new() { RailId = "rail-3", OtherStationId = "s3", OtherStationName = "Far Port", DirectionType = "Outbound", ArcLength = 120f },
      new() { RailId = "rail-1", OtherStationId = "s1", OtherStationName = "Near Port", DirectionType = "Bi-Dir", ArcLength = 15f },
      new() { RailId = "rail-2", OtherStationId = "s2", OtherStationName = "Mid Port", DirectionType = "Inbound", ArcLength = 50f }
    };

    var result = StationRoutesListCore.FilterAndSortConnectedRoutes(routes, string.Empty);

    Assert.That(result.Count, Is.EqualTo(3));
    Assert.That(result[0].RailId, Is.EqualTo("rail-1"));
    Assert.That(result[1].RailId, Is.EqualTo("rail-2"));
    Assert.That(result[2].RailId, Is.EqualTo("rail-3"));
  }

  [Test]
  public void FilterAndSortConnectedRoutes_DescendingAndTieBreaksByNameThenRailId()
  {
    var routes = new List<StationRouteTableEntry>
    {
      new() { RailId = "rail-b", OtherStationId = "s1", OtherStationName = "Alpha", DirectionType = "Bi-Dir", ArcLength = 20f },
      new() { RailId = "rail-a", OtherStationId = "s1", OtherStationName = "Alpha", DirectionType = "Bi-Dir", ArcLength = 20f },
      new() { RailId = "rail-c", OtherStationId = "s2", OtherStationName = "Beta", DirectionType = "Bi-Dir", ArcLength = 20f },
      new() { RailId = "rail-far", OtherStationId = "s3", OtherStationName = "Gamma", DirectionType = "Outbound", ArcLength = 90f }
    };

    var result = StationRoutesListCore.FilterAndSortConnectedRoutes(routes, null, ascending: false);

    Assert.That(result[0].RailId, Is.EqualTo("rail-far"));
    Assert.That(result[1].RailId, Is.EqualTo("rail-a"));
    Assert.That(result[2].RailId, Is.EqualTo("rail-b"));
    Assert.That(result[3].RailId, Is.EqualTo("rail-c"));
  }

  [Test]
  public void FilterAndSortConnectedRoutes_FiltersByRailIdStationNameAndDirection()
  {
    var routes = new List<StationRouteTableEntry>
    {
      new() { RailId = "rail-north", OtherStationId = "st_1", OtherStationName = "Elder Bluff", DirectionType = "Outbound", ArcLength = 40f },
      new() { RailId = "rail-south", OtherStationId = "st_2", OtherStationName = "Aegir's Port", DirectionType = "Bi-Dir", ArcLength = 10f }
    };

    var byDirection = StationRoutesListCore.FilterAndSortConnectedRoutes(routes, "bi-dir");
    Assert.That(byDirection.Count, Is.EqualTo(1));
    Assert.That(byDirection[0].RailId, Is.EqualTo("rail-south"));

    var byRailId = StationRoutesListCore.FilterAndSortConnectedRoutes(routes, "NORTH");
    Assert.That(byRailId.Count, Is.EqualTo(1));
    Assert.That(byRailId[0].OtherStationName, Is.EqualTo("Elder Bluff"));

    Assert.That(StationRoutesListCore.FilterAndSortConnectedRoutes(null, "north"), Is.Empty);
  }
}
