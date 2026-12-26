using System;
using System.Collections.Generic;

namespace ValheimVehicles.Services;

public readonly struct ScrapVehicleListItem
{
  public ScrapVehicleListItem(int vehiclePersistentId, string vehicleName, string vehicleType, float distance)
  {
    VehiclePersistentId = vehiclePersistentId;
    VehicleName = vehicleName ?? string.Empty;
    VehicleType = vehicleType ?? string.Empty;
    Distance = distance;
  }

  public int VehiclePersistentId { get; }
  public string VehicleName { get; }
  public string VehicleType { get; }
  public float Distance { get; }
}

public static class ScrapVehicleListCore
{
  public static List<ScrapVehicleListItem> FilterAndSort(
    IReadOnlyList<ScrapVehicleListItem> items,
    string search,
    bool sortByDistance)
  {
    return FilterAndSort(items, search, sortByDistance, true);
  }

  public static List<ScrapVehicleListItem> FilterAndSort(
    IReadOnlyList<ScrapVehicleListItem> items,
    string search,
    bool sortByDistance,
    bool ascending)
  {
    var results = GuiListFilterCore.FilterAndSort(
      items,
      search,
      item => new[] { item.VehicleName, item.VehicleType },
      item => item.Distance,
      sortByDistance,
      ascending);

    results.Sort((left, right) =>
    {
      if (sortByDistance)
      {
        var distanceComparison = left.Distance.CompareTo(right.Distance);
        if (distanceComparison != 0)
        {
          return ascending ? distanceComparison : -distanceComparison;
        }
      }

      var nameComparison = string.Compare(left.VehicleName, right.VehicleName, StringComparison.OrdinalIgnoreCase);
      return sortByDistance ? nameComparison : (ascending ? nameComparison : -nameComparison);
    });

    return results;
  }
}
