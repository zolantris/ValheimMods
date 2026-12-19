using System;
using System.Collections.Generic;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace ValheimVehicles.SharedScripts.RailSystem {

/// <summary>
/// Pure C# naming helpers so Rail Cars always resolve their display name
/// from the vehicle's configured VehicleName (VehicleCustomConfig.Key_VehicleName)
/// rather than duplicating an independent naming scheme.
/// </summary>
public static class RailCarNaming
{
  public const int MaxCarNameLength = 64;

  public static string FormatDefaultCarName(string? carId)
  {
    if (string.IsNullOrWhiteSpace(carId))
    {
      return "Rail Car";
    }

    var trimmed = carId!.Trim();
    var suffix = trimmed.Length <= 4 ? trimmed : trimmed.Substring(trimmed.Length - 4);
    return $"Rail Car {suffix}";
  }

  public static string FormatDefaultStationName(string? stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId))
    {
      return "Rail Station";
    }

    var trimmed = stationId!.Trim();
    var suffix = trimmed.Length <= 4 ? trimmed : trimmed.Substring(trimmed.Length - 4);
    return $"Station {suffix}";
  }

  public static IReadOnlyList<string> ParseNameList(string? rawContent)
  {
    if (string.IsNullOrWhiteSpace(rawContent))
    {
      return Array.Empty<string>();
    }

    var results = new List<string>();
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var lines = rawContent!.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
    for (var i = 0; i < lines.Length; i++)
    {
      var trimmed = lines[i].Trim();
      if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
      {
        continue;
      }

      var clamped = ClampLength(trimmed);
      if (seen.Add(clamped))
      {
        results.Add(clamped);
      }
    }

    return results;
  }

  public static string PickUniqueRandomName(
    IReadOnlyList<string>? candidates,
    IEnumerable<string>? existingNames,
    string fallbackName,
    Random? rng = null)
  {
    if (candidates != null && candidates.Count > 0)
    {
      var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      if (existingNames != null)
      {
        foreach (var existing in existingNames)
        {
          if (!string.IsNullOrWhiteSpace(existing))
          {
            used.Add(existing.Trim());
          }
        }
      }

      var available = new List<string>(candidates.Count);
      for (var i = 0; i < candidates.Count; i++)
      {
        var candidate = candidates[i];
        if (string.IsNullOrWhiteSpace(candidate)) continue;
        var trimmed = ClampLength(candidate.Trim());
        if (!used.Contains(trimmed))
        {
          available.Add(trimmed);
        }
      }

      if (available.Count > 0)
      {
        var random = rng ?? new Random();
        return available[random.Next(available.Count)];
      }
    }

    return ClampLength(string.IsNullOrWhiteSpace(fallbackName) ? "Rail Car" : fallbackName.Trim());
  }

  public static string ResolveCarName(string? vehicleName, string? carId, string? fallbackName = null)
  {
    if (!string.IsNullOrWhiteSpace(vehicleName))
    {
      return ClampLength(vehicleName!.Trim());
    }

    if (!string.IsNullOrWhiteSpace(fallbackName))
    {
      return ClampLength(fallbackName!.Trim());
    }

    return FormatDefaultCarName(carId);
  }

  public static bool TryNormalizeRequestedName(string? requestedName, out string normalizedName)
  {
    if (string.IsNullOrWhiteSpace(requestedName))
    {
      normalizedName = string.Empty;
      return false;
    }

    normalizedName = ClampLength(requestedName!.Trim());
    return normalizedName.Length > 0;
  }

  private static string ClampLength(string value)
  {
    return value.Length > MaxCarNameLength
      ? value.Substring(0, MaxCarNameLength)
      : value;
  }
}
}