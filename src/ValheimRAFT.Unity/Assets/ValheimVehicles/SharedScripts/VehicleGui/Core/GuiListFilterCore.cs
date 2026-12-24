using System;
using System.Collections.Generic;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{

public sealed class GuiListState
{
  public string SearchQuery { get; private set; } = string.Empty;
  public bool SortAscending { get; private set; } = true;

  public GuiListState(bool sortAscending = true)
  {
    SortAscending = sortAscending;
  }

  public bool SetSearchQuery(string? searchQuery)
  {
    var next = searchQuery?.Trim() ?? string.Empty;
    if (string.Equals(SearchQuery, next, StringComparison.Ordinal))
    {
      return false;
    }

    SearchQuery = next;
    return true;
  }

  public void ToggleSortDirection()
  {
    SortAscending = !SortAscending;
  }

  public bool SetSortAscending(bool sortAscending)
  {
    if (SortAscending == sortAscending)
    {
      return false;
    }

    SortAscending = sortAscending;
    return true;
  }

  public void Reset(bool sortAscending = true)
  {
    SearchQuery = string.Empty;
    SortAscending = sortAscending;
  }
}

public static class GuiListFilterCore
{
  public static string GetSortDirectionArrow(bool ascending)
  {
    return ascending ? "↑" : "↓";
  }

  public static List<T> FilterAndSort<T>(
    IReadOnlyList<T> items,
    string? searchQuery,
    Func<T, IEnumerable<string>> searchableText,
    Func<T, float>? distanceSelector,
    bool sortByDistance,
    bool ascending)
  {
    if (items == null)
    {
      return new List<T>();
    }

    var query = searchQuery?.Trim() ?? string.Empty;
    var results = new List<T>();
    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (!string.IsNullOrEmpty(query) &&
          (searchableText == null ||
           !ContainsSearchText(searchableText(item), query)))
      {
        continue;
      }

      results.Add(item);
    }

    results.Sort((left, right) =>
    {
      if (sortByDistance && distanceSelector != null)
      {
        var distanceComparison = distanceSelector(left).CompareTo(distanceSelector(right));
        if (distanceComparison != 0)
        {
          return ascending ? distanceComparison : -distanceComparison;
        }
      }

      return 0;
    });

    return results;
  }

  private static bool ContainsSearchText(IEnumerable<string> values, string query)
  {
    foreach (var value in values)
    {
      if (!string.IsNullOrEmpty(value) &&
          value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
      {
        return true;
      }
    }

    return false;
  }
}
}
