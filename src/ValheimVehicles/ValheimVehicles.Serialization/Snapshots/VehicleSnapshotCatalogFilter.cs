using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Serialization.Snapshots;

public sealed class VehicleSnapshotCatalogEntry
{
  public string FilePath { get; set; } = string.Empty;
  public string VehicleName { get; set; } = string.Empty;
  public int PieceCount { get; set; }
  public VehicleSnapshotOriginType OriginType { get; set; } = VehicleSnapshotOriginType.Local;
  public string OriginSource { get; set; } = string.Empty;
  public string PackName { get; set; } = string.Empty;
  public string ModVersion { get; set; } = string.Empty;
  public int SchemaVersion { get; set; } = VehicleSnapshotSchema.CurrentVersion;
  public DateTime SavedAtUtc { get; set; }
  public bool HasParseError { get; set; }
  public string ParseErrorMessage { get; set; } = string.Empty;
  public bool NeedsMigration => !HasParseError && SchemaVersion < VehicleSnapshotSchema.CurrentVersion;
  public List<MissingModDependency> MissingMods { get; set; } = new();
  public bool HasMissingMods => MissingMods.Count > 0;
}

public static class VehicleSnapshotCatalogFilter
{
  public static List<VehicleSnapshotCatalogEntry> FilterAndSort(
    IEnumerable<VehicleSnapshotCatalogEntry>? entries,
    string? searchQuery,
    SnapshotSortField sortField,
    bool ascending)
  {
    if (entries == null) return new List<VehicleSnapshotCatalogEntry>();

    var filtered = entries;
    if (!string.IsNullOrWhiteSpace(searchQuery))
    {
      var query = searchQuery.Trim();
      filtered = filtered.Where(e =>
        e != null &&
        (ContainsIgnoreCase(e.VehicleName, query) ||
         ContainsIgnoreCase(e.PackName, query) ||
         ContainsIgnoreCase(e.OriginSource, query) ||
         ContainsIgnoreCase(e.OriginType.ToString(), query)));
    }
    else
    {
      filtered = filtered.Where(e => e != null);
    }

    IOrderedEnumerable<VehicleSnapshotCatalogEntry> ordered = sortField switch
    {
      SnapshotSortField.Name => ascending
        ? filtered.OrderBy(e => e.VehicleName, StringComparer.OrdinalIgnoreCase)
        : filtered.OrderByDescending(e => e.VehicleName, StringComparer.OrdinalIgnoreCase),
      SnapshotSortField.Version => ascending
        ? filtered.OrderBy(e => e.SchemaVersion).ThenBy(e => e.ModVersion, StringComparer.OrdinalIgnoreCase)
        : filtered.OrderByDescending(e => e.SchemaVersion).ThenByDescending(e => e.ModVersion, StringComparer.OrdinalIgnoreCase),
      SnapshotSortField.Pack => ascending
        ? filtered.OrderBy(e => e.PackName, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.VehicleName, StringComparer.OrdinalIgnoreCase)
        : filtered.OrderByDescending(e => e.PackName, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.VehicleName, StringComparer.OrdinalIgnoreCase),
      _ => ascending
        ? filtered.OrderBy(e => e.SavedAtUtc)
        : filtered.OrderByDescending(e => e.SavedAtUtc)
    };

    return ordered.ToList();
  }

  private static bool ContainsIgnoreCase(string? source, string value)
  {
    return !string.IsNullOrEmpty(source) &&
           source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
  }

  public static bool RenameSnapshotFile(
    string currentFilePath,
    string newName,
    out string newFilePath,
    out string error)
  {
    newFilePath = string.Empty;
    error = string.Empty;

    if (string.IsNullOrWhiteSpace(currentFilePath) || !File.Exists(currentFilePath))
    {
      error = "Snapshot file does not exist.";
      return false;
    }

    var trimmed = (newName ?? string.Empty).Trim();
    if (trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
    {
      trimmed = trimmed.Substring(0, trimmed.Length - 5).Trim();
    }

    if (string.IsNullOrWhiteSpace(trimmed) ||
        trimmed.Contains("..") ||
        trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
    {
      error = "Invalid snapshot name.";
      return false;
    }

    var dir = Path.GetDirectoryName(currentFilePath) ?? string.Empty;
    newFilePath = Path.Combine(dir, $"{trimmed}.json");
    if (string.Equals(currentFilePath, newFilePath, StringComparison.OrdinalIgnoreCase))
    {
      return true;
    }

    if (File.Exists(newFilePath))
    {
      error = $"A snapshot named '{trimmed}' already exists.";
      return false;
    }

    File.Move(currentFilePath, newFilePath);
    return true;
  }
}
