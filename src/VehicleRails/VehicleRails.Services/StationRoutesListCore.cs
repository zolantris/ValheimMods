using System;
using System.Collections.Generic;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Services;

public readonly struct AvailableStationRouteListItem
{
  public AvailableStationRouteListItem(string stationId, string stationName, float distance)
  {
    StationId = stationId ?? string.Empty;
    StationName = stationName ?? string.Empty;
    Distance = distance;
  }

  public string StationId { get; }
  public string StationName { get; }
  public float Distance { get; }
}

public static class StationRoutesListCore
{
  public static List<StationRouteTableEntry> FilterAndSortConnectedRoutes(
    IReadOnlyList<StationRouteTableEntry>? routes,
    string? searchQuery,
    bool ascending = true)
  {
    if (routes == null)
    {
      return new List<StationRouteTableEntry>();
    }

    var results = GuiListFilterCore.FilterAndSort(
      routes,
      searchQuery,
      route => new[]
      {
        route.RailId,
        route.OtherStationName,
        route.OtherStationId,
        route.DirectionType
      },
      route => route.ArcLength,
      sortByDistance: true,
      ascending: ascending);

    results.Sort((left, right) =>
    {
      var distanceComparison = left.ArcLength.CompareTo(right.ArcLength);
      if (distanceComparison != 0)
      {
        return ascending ? distanceComparison : -distanceComparison;
      }

      var nameComparison = string.Compare(
        left.OtherStationName,
        right.OtherStationName,
        StringComparison.OrdinalIgnoreCase);
      if (nameComparison != 0)
      {
        return nameComparison;
      }

      return string.Compare(left.RailId, right.RailId, StringComparison.OrdinalIgnoreCase);
    });

    return results;
  }

  public static List<AvailableStationRouteListItem> FilterAndSortAvailableStations(
    IReadOnlyList<AvailableStationRouteListItem>? stations,
    string? searchQuery,
    bool ascending = true)
  {
    if (stations == null)
    {
      return new List<AvailableStationRouteListItem>();
    }

    var results = GuiListFilterCore.FilterAndSort(
      stations,
      searchQuery,
      station => new[] { station.StationName, station.StationId },
      station => station.Distance,
      sortByDistance: true,
      ascending: ascending);

    results.Sort((left, right) =>
    {
      var distanceComparison = left.Distance.CompareTo(right.Distance);
      if (distanceComparison != 0)
      {
        return ascending ? distanceComparison : -distanceComparison;
      }

      var nameComparison = string.Compare(
        left.StationName,
        right.StationName,
        StringComparison.OrdinalIgnoreCase);
      if (nameComparison != 0)
      {
        return nameComparison;
      }

      return string.Compare(left.StationId, right.StationId, StringComparison.OrdinalIgnoreCase);
    });

    return results;
  }
}
