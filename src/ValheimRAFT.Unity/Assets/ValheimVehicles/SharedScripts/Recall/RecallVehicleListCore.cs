// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Recall
{
  public enum RecallListSortField
  {
    Distance = 0,
    Name = 1
  }

  /// <summary>
  /// Pure C# 9.0 search filtering and deterministic sorting for the Vehicle Recall UI list.
  /// Defaults to <see cref="RecallListSortField.Distance"/> ascending (closest first).
  /// </summary>
  public static class RecallVehicleListCore
  {
    public static List<RecallVehicleListEntry> FilterAndSort(
      IReadOnlyList<RecallVehicleListEntry>? entries,
      string? searchQuery,
      RecallListSortField sortField = RecallListSortField.Distance,
      bool sortAscending = true)
    {
      var result = new List<RecallVehicleListEntry>();
      if (entries == null || entries.Count == 0)
      {
        return result;
      }

      var trimmedQuery = string.IsNullOrWhiteSpace(searchQuery)
        ? string.Empty
        : searchQuery!.Trim();

      for (var i = 0; i < entries.Count; i++)
      {
        var entry = entries[i];
        if (entry == null) continue;

        if (trimmedQuery.Length > 0 && !MatchesQuery(entry, trimmedQuery))
        {
          continue;
        }

        result.Add(entry);
      }

      result.Sort((a, b) => CompareEntries(a, b, sortField, sortAscending));
      return result;
    }

    private static bool MatchesQuery(RecallVehicleListEntry entry, string query)
    {
      if (!string.IsNullOrEmpty(entry.DisplayName) &&
          entry.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
      {
        return true;
      }

      if (!string.IsNullOrEmpty(entry.Variant) &&
          entry.Variant.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
      {
        return true;
      }

      return false;
    }

    private static int CompareEntries(
      RecallVehicleListEntry a,
      RecallVehicleListEntry b,
      RecallListSortField sortField,
      bool sortAscending)
    {
      var primary = 0;
      if (sortField == RecallListSortField.Distance)
      {
        var distA = NormalizeDistance(a.DistanceMeters);
        var distB = NormalizeDistance(b.DistanceMeters);
        primary = distA.CompareTo(distB);
      }
      else
      {
        primary = string.Compare(
          a.DisplayName ?? string.Empty,
          b.DisplayName ?? string.Empty,
          StringComparison.OrdinalIgnoreCase);
      }

      if (primary != 0)
      {
        return sortAscending ? primary : -primary;
      }

      // Deterministic tie-breaking: Name (ascending), then PersistentId (ascending).
      var nameTie = string.Compare(
        a.DisplayName ?? string.Empty,
        b.DisplayName ?? string.Empty,
        StringComparison.OrdinalIgnoreCase);
      if (nameTie != 0)
      {
        return nameTie;
      }

      return a.VehiclePersistentId.CompareTo(b.VehiclePersistentId);
    }

    private static float NormalizeDistance(float distance)
    {
      if (float.IsNaN(distance) || float.IsInfinity(distance) || distance < 0f)
      {
        return float.MaxValue;
      }

      return distance;
    }

    /// <summary>
    /// Resolves marker tint color, icon size, and short status tag for a vehicle pin on the
    /// dedicated interactive Recall Map.
    /// </summary>
    public static void ResolvePinVisualStyle(
      RecallVehicleListEntry? entry,
      bool isFocusedSelected,
      out Color tint,
      out float iconSize,
      out string statusTag)
    {
      statusTag = string.Empty;
      if (entry == null)
      {
        tint = new Color(0.85f, 0.96f, 1f, 1f);
        iconSize = 28f;
        return;
      }

      if (entry.IsLockedByFabricationOrScrap)
      {
        statusTag = "Locked";
      }
      else if (entry.Eligibility == RecallEligibilityStatus.NoBeacon)
      {
        statusTag = "NoBeacon";
      }
      else if (entry.Eligibility == RecallEligibilityStatus.Reset)
      {
        statusTag = "Reset";
      }
      else if (entry.Eligibility == RecallEligibilityStatus.Destroyed)
      {
        statusTag = "Missing";
      }

      if (isFocusedSelected)
      {
        tint = new Color(1f, 0.88f, 0.25f, 1f);
        iconSize = 34f;
        return;
      }

      if (entry.Eligibility != RecallEligibilityStatus.Eligible || entry.IsLockedByFabricationOrScrap)
      {
        tint = new Color(0.82f, 0.36f, 0.36f, 0.85f);
        iconSize = 24f;
        return;
      }

      if (entry.IsSelected)
      {
        tint = new Color(0.45f, 1f, 0.58f, 1f);
        iconSize = 30f;
        return;
      }

      if (entry.IsOutOfRange)
      {
        tint = new Color(1f, 0.68f, 0.32f, 0.95f);
        iconSize = 26f;
        return;
      }

      tint = new Color(0.85f, 0.96f, 1f, 1f);
      iconSize = 28f;
    }

    /// <summary>
    /// Formats the compact label rendered beneath a vehicle pin on the interactive Recall Map.
    /// </summary>
    public static string FormatMapPinLabel(RecallVehicleListEntry? entry)
    {
      if (entry == null) return string.Empty;
      var name = string.IsNullOrEmpty(entry.DisplayName) ? string.Empty : entry.DisplayName;
      if (float.IsNaN(entry.DistanceMeters) || float.IsInfinity(entry.DistanceMeters) || entry.DistanceMeters < 0f)
      {
        return name;
      }

      return string.IsNullOrEmpty(name)
        ? $"{entry.DistanceMeters:0}m"
        : $"{name} ({entry.DistanceMeters:0}m)";
    }

    /// <summary>
    /// Sanitizes a player-supplied vehicle or recall beacon display name by stripping
    /// control whitespace, trimming edges, and clamping to <see cref="RecallConstants.MaxAnchorNameLength"/>.
    /// </summary>
    public static string SanitizeAnchorName(string? name)
    {
      if (string.IsNullOrWhiteSpace(name))
      {
        return string.Empty;
      }

      var cleaned = name!.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
      if (cleaned.Length > RecallConstants.MaxAnchorNameLength)
      {
        cleaned = cleaned.Substring(0, RecallConstants.MaxAnchorNameLength).TrimEnd();
      }

      return cleaned;
    }
  }
}
