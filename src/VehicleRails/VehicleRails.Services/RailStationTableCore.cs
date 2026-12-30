using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Services;

public enum RailStationTableSort
{
  Name,
  Distance,
  Status
}

public readonly struct StationVehicleTableRow
{
  public StationVehicleTableRow(
    RailCarState? railCar,
    StationDockCandidate? dockVehicle,
    string displayName,
    string searchHaystack,
    float? distanceMeters,
    string statusText)
  {
    RailCar = railCar;
    DockVehicle = dockVehicle;
    DisplayName = displayName;
    SearchHaystack = searchHaystack;
    DistanceMeters = distanceMeters;
    StatusText = statusText;
  }

  public RailCarState? RailCar { get; }
  public StationDockCandidate? DockVehicle { get; }
  public bool IsRailVehicle => RailCar != null;
  public string DisplayName { get; }
  public string SearchHaystack { get; }
  public float? DistanceMeters { get; }
  public string StatusText { get; }
}

public readonly struct RailStationTableDestination
{
  public RailStationTableDestination(string id, string name, float distanceToVehicle)
  {
    Id = id;
    Name = name;
    DistanceToVehicle = distanceToVehicle;
  }

  public string Id { get; }
  public string Name { get; }
  public float DistanceToVehicle { get; }
}

public static class RailStationTableCore
{
  public static List<T> FilterAndSort<T>(
    IReadOnlyList<T> rows,
    string search,
    Func<T, string> nameSelector,
    Func<T, float?> distanceSelector,
    Func<T, string>? statusSelector,
    RailStationTableSort sort,
    bool ascending,
    Func<T, bool>? filter = null)
  {
    var result = new List<T>();
    var query = search?.Trim() ?? string.Empty;
    foreach (var row in rows)
    {
      if (filter != null && !filter(row)) continue;
      if (!string.IsNullOrEmpty(query) &&
          (nameSelector(row)?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) < 0)
      {
        continue;
      }
      result.Add(row);
    }

    result.Sort((left, right) =>
    {
      var comparison = Compare(left, right, nameSelector, distanceSelector, statusSelector, sort);
      return ascending ? comparison : -comparison;
    });
    return result;
  }

  public static List<RailStationTableDestination> FilterAndSortDestinations(
    IReadOnlyList<RailStationTableDestination> destinations,
    string search,
    RailStationTableSort sort,
    bool ascending)
  {
    var result = new List<RailStationTableDestination>();
    var query = search?.Trim() ?? string.Empty;
    foreach (var destination in destinations)
    {
      if (!string.IsNullOrEmpty(query) &&
          destination.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
      {
        continue;
      }
      result.Add(destination);
    }

    result.Sort((left, right) =>
    {
      var comparison = sort == RailStationTableSort.Distance
        ? left.DistanceToVehicle.CompareTo(right.DistanceToVehicle)
        : string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
      if (comparison == 0)
      {
        comparison = string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
      }
      return ascending ? comparison : -comparison;
    });
    return result;
  }

  public static (RailStationTableSort Sort, bool Ascending) CycleDistanceOrNameSort(
    RailStationTableSort currentSort,
    bool currentAscending)
  {
    return (currentSort, currentAscending) switch
    {
      (RailStationTableSort.Distance, true) => (RailStationTableSort.Distance, false),
      (RailStationTableSort.Distance, false) => (RailStationTableSort.Name, true),
      (RailStationTableSort.Name, true) => (RailStationTableSort.Name, false),
      _ => (RailStationTableSort.Distance, true)
    };
  }

  public static List<RailStationTableDestination> BuildConnectedStopDestinations(
    RailNetworkGraph? graph,
    RailCarState? car,
    string? activeStationId,
    Vector3 referencePosition,
    Func<string, bool>? canCarAccessStation = null)
  {
    var destinations = new List<RailStationTableDestination>();
    if (graph == null) return destinations;

    var connectedIds = RailUIPanelLogic.GetConnectedStopCandidateStationIds(
      graph,
      car,
      activeStationId,
      canCarAccessStation);

    foreach (var stationId in connectedIds)
    {
      if (!graph.TryGetStation(stationId, out var station) || station == null) continue;
      var distance = Vector3.Distance(referencePosition, station.Position);
      destinations.Add(new RailStationTableDestination(station.StationId, station.Name, distance));
    }

    return destinations;
  }

  /// <summary>
  /// Builds the unified Vehicle Station [Vehicles] table combining Rail vehicles and
  /// non-rail vehicles (Water, Land, Air, Submarine), applying search, current-scope/network filtering,
  /// and sorting (Name, Distance, or Status).
  /// </summary>
  public static List<StationVehicleTableRow> BuildUnifiedVehicleRows(
    IReadOnlyList<RailCarState>? railCars,
    ICollection<string>? connectedRailCarIds,
    Func<RailCarState, float?> railDistanceSelector,
    Func<RailCarState, string> railStatusSelector,
    IReadOnlyList<StationDockCandidate>? dockVehicles,
    string search,
    RailStationTableSort sort,
    bool ascending,
    bool currentNetworkOrRangeOnly,
    bool isAdmin = false)
  {
    var combined = new List<StationVehicleTableRow>();
    var query = search?.Trim() ?? string.Empty;

    if (railCars != null)
    {
      for (var i = 0; i < railCars.Count; i++)
      {
        var car = railCars[i];
        if (car == null) continue;
        if (currentNetworkOrRangeOnly && (connectedRailCarIds == null || !connectedRailCarIds.Contains(car.CarId)))
        {
          continue;
        }

        var status = railStatusSelector(car) ?? string.Empty;
        var haystack = $"{car.Name} Rail {status}";
        if (!string.IsNullOrEmpty(query) &&
            haystack.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
        {
          continue;
        }

        combined.Add(new StationVehicleTableRow(
          railCar: car,
          dockVehicle: null,
          displayName: car.Name ?? string.Empty,
          searchHaystack: haystack,
          distanceMeters: railDistanceSelector(car),
          statusText: status));
      }
    }

    if (dockVehicles != null)
    {
      for (var i = 0; i < dockVehicles.Count; i++)
      {
        var candidate = dockVehicles[i];
        if (!StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(candidate, currentNetworkOrRangeOnly, isAdmin))
        {
          continue;
        }

        var variant = string.IsNullOrWhiteSpace(candidate.VariantLabel) ? "Vehicle" : candidate.VariantLabel;
        var status = RailUIPanelLogic.FormatStationDockVehicleStatus(candidate, richText: false, isAdmin: isAdmin);
        var displayName = string.IsNullOrWhiteSpace(candidate.DisplayName)
          ? candidate.TargetId ?? "Vehicle"
          : candidate.DisplayName;
        var haystack = $"{displayName} {variant} {status}";
        if (!string.IsNullOrEmpty(query) &&
            haystack.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
        {
          continue;
        }

        float? distance = StationDockAlignmentCore.IsFinite(candidate.DistanceMeters)
          ? candidate.DistanceMeters
          : null;

        combined.Add(new StationVehicleTableRow(
          railCar: null,
          dockVehicle: candidate,
          displayName: displayName,
          searchHaystack: haystack,
          distanceMeters: distance,
          statusText: status));
      }
    }

    combined.Sort((left, right) =>
    {
      var comparison = Compare(
        left,
        right,
        row => row.DisplayName,
        row => row.DistanceMeters,
        row => row.StatusText,
        sort);
      return ascending ? comparison : -comparison;
    });

    return combined;
  }

  private static int Compare<T>(
    T left,
    T right,
    Func<T, string> nameSelector,
    Func<T, float?> distanceSelector,
    Func<T, string>? statusSelector,
    RailStationTableSort sort)
  {
    var comparison = sort switch
    {
      RailStationTableSort.Distance => CompareNullableDistances(distanceSelector(left), distanceSelector(right)),
      RailStationTableSort.Status => string.Compare(statusSelector?.Invoke(left), statusSelector?.Invoke(right),
        StringComparison.OrdinalIgnoreCase),
      _ => string.Compare(nameSelector(left), nameSelector(right), StringComparison.OrdinalIgnoreCase)
    };

    return comparison != 0
      ? comparison
      : string.Compare(nameSelector(left), nameSelector(right), StringComparison.OrdinalIgnoreCase);
  }

  private static int CompareNullableDistances(float? left, float? right)
  {
    if (!left.HasValue) return right.HasValue ? 1 : 0;
    if (!right.HasValue) return -1;
    return left.Value.CompareTo(right.Value);
  }
}
