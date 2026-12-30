// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Globalization;
using ValheimVehicles.Services;

#nullable enable
namespace ValheimVehicles.SharedScripts.Docking
{
  /// <summary>
  /// Pure C# 9.0 search filtering and deterministic sorting for the Vehicle GUI Docking tab
  /// and Mechanism Switch Target Station list, built on <see cref="GuiListFilterCore"/>.
  /// </summary>
  public static class StationDockListCore
  {
    public static List<StationDockCandidate> FilterAndSort(
      IReadOnlyList<StationDockCandidate>? candidates,
      GuiListState? listState,
      StationDockSortField sortField = StationDockSortField.Distance)
    {
      if (candidates == null || candidates.Count == 0)
      {
        return new List<StationDockCandidate>();
      }

      var query = listState != null ? listState.SearchQuery : string.Empty;
      var ascending = listState == null || listState.SortAscending;

      var filtered = GuiListFilterCore.FilterAndSort(
        candidates,
        query,
        BuildSearchTokens,
        candidate => StationDockAlignmentCore.IsFinite(candidate.DistanceMeters)
          ? candidate.DistanceMeters
          : float.MaxValue,
        sortByDistance: sortField == StationDockSortField.Distance,
        ascending: ascending);

      filtered.Sort((left, right) => CompareCandidates(left, right, sortField, ascending));
      return filtered;
    }

    private static IEnumerable<string> BuildSearchTokens(StationDockCandidate candidate)
    {
      var kindLabel = candidate.TargetKind == StationDockTargetKind.Station ? "Station" : "Vehicle";
      var distText = StationDockAlignmentCore.IsFinite(candidate.DistanceMeters)
        ? $"{Math.Max(0f, candidate.DistanceMeters).ToString("0", CultureInfo.InvariantCulture)}m"
        : string.Empty;

      return new[]
      {
        candidate.DisplayName ?? string.Empty,
        candidate.TargetId ?? string.Empty,
        kindLabel,
        candidate.VariantLabel ?? string.Empty,
        candidate.DockChannels ?? string.Empty,
        candidate.StatusBadge ?? string.Empty,
        distText
      };
    }

    private static int CompareCandidates(
      StationDockCandidate left,
      StationDockCandidate right,
      StationDockSortField sortField,
      bool ascending)
    {
      if (sortField == StationDockSortField.Distance)
      {
        var leftDist = StationDockAlignmentCore.IsFinite(left.DistanceMeters) ? left.DistanceMeters : float.MaxValue;
        var rightDist = StationDockAlignmentCore.IsFinite(right.DistanceMeters) ? right.DistanceMeters : float.MaxValue;
        var distCompare = leftDist.CompareTo(rightDist);
        if (distCompare != 0)
        {
          return ascending ? distCompare : -distCompare;
        }
      }
      else
      {
        var namePrimary = string.Compare(
          left.DisplayName ?? string.Empty,
          right.DisplayName ?? string.Empty,
          StringComparison.OrdinalIgnoreCase);
        if (namePrimary != 0)
        {
          return ascending ? namePrimary : -namePrimary;
        }
      }

      // Deterministic tie-breaking: DisplayName (ordinal ignore-case), then TargetKind, then TargetId.
      var nameTie = string.Compare(
        left.DisplayName ?? string.Empty,
        right.DisplayName ?? string.Empty,
        StringComparison.OrdinalIgnoreCase);
      if (nameTie != 0)
      {
        return nameTie;
      }

      var kindTie = left.TargetKind.CompareTo(right.TargetKind);
      if (kindTie != 0)
      {
        return kindTie;
      }

      return string.Compare(
        left.TargetId ?? string.Empty,
        right.TargetId ?? string.Empty,
        StringComparison.Ordinal);
    }
  }
}
