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
  public string SchemaVersion { get; set; } = VehicleSnapshotSchema.CurrentVersion;
  public DateTime SavedAtUtc { get; set; }
  public bool HasParseError { get; set; }
  public string ParseErrorMessage { get; set; } = string.Empty;
  public bool NeedsMigration => !HasParseError && VehicleSnapshotSchema.RequiresMigration(SchemaVersion);
  public List<MissingModDependency> MissingMods { get; set; } = new();
  public bool HasMissingMods => MissingMods.Count > 0;
}

public static class VehicleSnapshotCatalogFilter
{
  public static List<VehicleSnapshotCatalogEntry> LoadEntries(
    IEnumerable<string>? directories,
    bool recursive,
    IInstalledModProvider? installedModProvider)
  {
    var entries = new List<VehicleSnapshotCatalogEntry>();
    var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    if (directories == null)
    {
      return entries;
    }

    foreach (var directory in directories)
    {
      if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
      {
        continue;
      }

      foreach (var file in Directory.GetFiles(
        directory,
        "*.json",
        recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
      {
        var fullPath = Path.GetFullPath(file);
        if (!seenPaths.Add(fullPath))
        {
          continue;
        }

        entries.Add(LoadEntry(fullPath, installedModProvider));
      }
    }

    return entries;
  }

  private static VehicleSnapshotCatalogEntry LoadEntry(
    string filePath,
    IInstalledModProvider? installedModProvider)
  {
    var entry = new VehicleSnapshotCatalogEntry
    {
      FilePath = filePath,
      VehicleName = Path.GetFileNameWithoutExtension(filePath),
      SavedAtUtc = File.GetLastWriteTimeUtc(filePath)
    };

    try
    {
      var json = File.ReadAllText(filePath);
      var validation = VehicleSnapshotValidator.ValidateJson(json, entry.VehicleName);
      entry.SchemaVersion = validation.DetectedSchemaVersion;
      if (!validation.IsValid || validation.Document == null)
      {
        entry.HasParseError = true;
        entry.ParseErrorMessage = string.Join("; ", validation.Errors);
        return entry;
      }

      var document = validation.Document;
      entry.VehicleName = string.IsNullOrWhiteSpace(document.VehicleName)
        ? entry.VehicleName
        : document.VehicleName;
      entry.PieceCount = document.Pieces?.Count ?? 0;
      entry.ModVersion = document.ModVersion ?? string.Empty;
      entry.OriginType = document.Origin?.Type ?? VehicleSnapshotOriginType.Local;
      entry.OriginSource = document.Origin?.Source ?? string.Empty;
      entry.PackName = document.Origin?.PackName ?? string.Empty;
      entry.MissingMods = VehicleModDependencyChecker.FindMissingMods(document, installedModProvider);
    }
    catch (Exception ex)
    {
      entry.HasParseError = true;
      entry.ParseErrorMessage = ex.Message;
    }

    return entry;
  }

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
        ? filtered.OrderBy(e => ParseSortVersion(e.SchemaVersion)).ThenBy(e => e.ModVersion, StringComparer.OrdinalIgnoreCase)
        : filtered.OrderByDescending(e => ParseSortVersion(e.SchemaVersion)).ThenByDescending(e => e.ModVersion, StringComparer.OrdinalIgnoreCase),
      SnapshotSortField.Pack => ascending
        ? filtered.OrderBy(e => e.PackName, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.VehicleName, StringComparer.OrdinalIgnoreCase)
        : filtered.OrderByDescending(e => e.PackName, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.VehicleName, StringComparer.OrdinalIgnoreCase),
      _ => ascending
        ? filtered.OrderBy(e => e.SavedAtUtc)
        : filtered.OrderByDescending(e => e.SavedAtUtc)
    };

    return ordered.ToList();
  }

  private static VehicleSnapshotSchemaVersion ParseSortVersion(string? schemaVersion)
  {
    return VehicleSnapshotSchemaVersion.TryParse(schemaVersion, out var parsed)
      ? parsed
      : default;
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
