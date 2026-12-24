using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ValheimVehicles.Serialization.Snapshots;

public interface IVehicleSnapshotMigration
{
  VehicleSnapshotSchemaVersion FromVersion { get; }
  VehicleSnapshotSchemaVersion ToVersion { get; }
  string Description { get; }
  JObject Migrate(JObject root);
}

public sealed class V1ToV2SnapshotMigration : IVehicleSnapshotMigration
{
  public VehicleSnapshotSchemaVersion FromVersion => new(1, 0, 0);
  public VehicleSnapshotSchemaVersion ToVersion => new(2, 0, 0);
  public string Description => "Migrate SchemaVersion to 2.0.0, add $schema reference, Origin metadata, RequiredMods list, and CreatedAtUtc timestamp.";

  public JObject Migrate(JObject root)
  {
    if (root == null) throw new ArgumentNullException(nameof(root));

    var migrated = (JObject)root.DeepClone();
    migrated["SchemaVersion"] = ToVersion.ToString();

    if (string.IsNullOrWhiteSpace(migrated["$schema"]?.ToString()))
    {
      var modVersion = migrated["ModVersion"]?.ToString()?.Trim();
      migrated["$schema"] = VehicleSnapshotSchema.GetSchemaUrl(
        modVersion,
        global::ValheimVehicles.SharedScripts.BuildInfo.IsRelease,
        global::ValheimVehicles.SharedScripts.BuildInfo.ReleaseChannel);
    }

    if (migrated["Origin"] == null || migrated["Origin"]!.Type != JTokenType.Object)
    {
      migrated["Origin"] = new JObject
      {
        ["Type"] = (int)VehicleSnapshotOriginType.Local,
        ["Source"] = string.Empty,
        ["PackName"] = string.Empty
      };
    }

    if (migrated["RequiredMods"] == null || migrated["RequiredMods"]!.Type != JTokenType.Array)
    {
      migrated["RequiredMods"] = new JArray();
    }

    if (migrated["CreatedAtUtc"] == null || string.IsNullOrWhiteSpace(migrated["CreatedAtUtc"]!.ToString()))
    {
      migrated["CreatedAtUtc"] = DateTime.UtcNow.ToString("O");
    }

    return migrated;
  }
}

public sealed class VehicleSnapshotMigrationResult
{
  public bool Success { get; set; }
  public string FromVersion { get; set; } = string.Empty;
  public string ToVersion { get; set; } = string.Empty;
  public List<string> AppliedMigrations { get; } = new();
  public string? MigratedJson { get; set; }
  public string? BackupFilePath { get; set; }
  public string? ErrorMessage { get; set; }
}

public sealed class VehicleSnapshotMigrationRunner
{
  private readonly IReadOnlyList<IVehicleSnapshotMigration> _migrations;

  public VehicleSnapshotMigrationRunner(IEnumerable<IVehicleSnapshotMigration>? migrations = null)
  {
    _migrations = (migrations ?? CreateDefaultMigrations())
      .OrderBy(m => m.FromVersion)
      .ToList();
  }

  public static IReadOnlyList<IVehicleSnapshotMigration> CreateDefaultMigrations()
  {
    return new IVehicleSnapshotMigration[]
    {
      new V1ToV2SnapshotMigration()
    };
  }

  public IReadOnlyList<IVehicleSnapshotMigration> GetPendingMigrations(VehicleSnapshotSchemaVersion fromVersion)
  {
    var pending = new List<IVehicleSnapshotMigration>();
    var cursor = fromVersion;
    while (cursor < VehicleSnapshotSchema.CurrentSemVer)
    {
      var next = _migrations.FirstOrDefault(m => m.FromVersion == cursor);
      if (next == null) break;
      pending.Add(next);
      cursor = next.ToVersion;
    }

    return pending;
  }

  public VehicleSnapshotMigrationResult MigrateJson(string? json, string? fallbackVehicleName = null)
  {
    var result = new VehicleSnapshotMigrationResult();
    if (string.IsNullOrWhiteSpace(json))
    {
      result.ErrorMessage = "Snapshot JSON is empty.";
      return result;
    }

    JObject current;
    try
    {
      current = JObject.Parse(json);
    }
    catch (JsonException ex)
    {
      result.ErrorMessage = $"Invalid JSON: {ex.Message}";
      return result;
    }

    VehicleSnapshotSchemaVersion currentVersion;
    if (current.TryGetValue("SchemaVersion", StringComparison.OrdinalIgnoreCase, out var token))
    {
      if (!VehicleSnapshotSchemaVersion.TryParseToken(token, out currentVersion))
      {
        result.ErrorMessage = $"Invalid SchemaVersion '{token}'. Expected SemVer (MAJOR.MINOR.PATCH) with Major >= 1.";
        return result;
      }
    }
    else
    {
      currentVersion = VehicleSnapshotSchema.LegacyDefaultSemVer;
    }

    result.FromVersion = currentVersion.ToString();
    result.ToVersion = currentVersion.ToString();

    if (currentVersion > VehicleSnapshotSchema.CurrentSemVer)
    {
      result.ErrorMessage = $"Cannot migrate from future SchemaVersion {currentVersion}.";
      return result;
    }

    while (currentVersion < VehicleSnapshotSchema.CurrentSemVer)
    {
      var migration = _migrations.FirstOrDefault(m => m.FromVersion == currentVersion);
      if (migration == null)
      {
        result.ErrorMessage = $"No migration registered from SchemaVersion {currentVersion} toward {VehicleSnapshotSchema.CurrentVersion}.";
        return result;
      }

      current = migration.Migrate(current);
      currentVersion = migration.ToVersion;
      result.ToVersion = currentVersion.ToString();
      result.AppliedMigrations.Add($"v{migration.FromVersion}->v{migration.ToVersion}: {migration.Description}");
    }

    if (string.IsNullOrWhiteSpace(current["VehicleName"]?.ToString()) &&
        !string.IsNullOrWhiteSpace(fallbackVehicleName))
    {
      current["VehicleName"] = fallbackVehicleName.Trim();
    }

    var migratedJson = current.ToString(Formatting.Indented);
    var validation = VehicleSnapshotValidator.ValidateJson(migratedJson, fallbackVehicleName);
    if (!validation.IsValid)
    {
      result.ErrorMessage = $"Migrated snapshot failed validation: {string.Join("; ", validation.Errors)}";
      return result;
    }

    result.MigratedJson = migratedJson;
    result.Success = true;
    return result;
  }

  public VehicleSnapshotMigrationResult MigrateFileWithBackup(string filePath)
  {
    var result = new VehicleSnapshotMigrationResult();
    if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
    {
      result.ErrorMessage = $"Snapshot file not found: {filePath}";
      return result;
    }

    var originalJson = File.ReadAllText(filePath);
    var fallbackName = Path.GetFileNameWithoutExtension(filePath);
    result = MigrateJson(originalJson, fallbackName);
    if (!result.Success || result.MigratedJson == null)
    {
      return result;
    }

    var backupPath = $"{filePath}.v{result.FromVersion}.bak";
    File.Copy(filePath, backupPath, overwrite: true);
    File.WriteAllText(filePath, result.MigratedJson);
    result.BackupFilePath = backupPath;
    return result;
  }
}
