using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ValheimVehicles.Serialization.Snapshots;

public interface IVehicleSnapshotMigration
{
  int FromVersion { get; }
  int ToVersion { get; }
  string Description { get; }
  JObject Migrate(JObject root);
}

public sealed class V1ToV2SnapshotMigration : IVehicleSnapshotMigration
{
  public int FromVersion => 1;
  public int ToVersion => 2;
  public string Description => "Add SchemaVersion=2, Origin metadata, RequiredMods list, and CreatedAtUtc timestamp.";

  public JObject Migrate(JObject root)
  {
    if (root == null) throw new ArgumentNullException(nameof(root));

    var migrated = (JObject)root.DeepClone();
    migrated["SchemaVersion"] = 2;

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

public sealed class V2ToV3SnapshotMigration : IVehicleSnapshotMigration
{
  public int FromVersion => 2;
  public int ToVersion => 3;
  public string Description => "Add the $schema reference for IDE validation.";

  public JObject Migrate(JObject root)
  {
    if (root == null) throw new ArgumentNullException(nameof(root));

    var migrated = (JObject)root.DeepClone();
    migrated["SchemaVersion"] = 3;
    if (string.IsNullOrWhiteSpace(migrated["$schema"]?.ToString()))
    {
      var modVersion = migrated["ModVersion"]?.ToString()?.Trim();
      migrated["$schema"] = VehicleSnapshotSchema.GetSchemaUrl(
        modVersion,
        global::ValheimVehicles.SharedScripts.BuildInfo.IsRelease,
        global::ValheimVehicles.SharedScripts.BuildInfo.ReleaseChannel);
    }
    return migrated;
  }
}

public sealed class VehicleSnapshotMigrationResult
{
  public bool Success { get; set; }
  public int FromVersion { get; set; }
  public int ToVersion { get; set; }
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
      new V1ToV2SnapshotMigration(),
      new V2ToV3SnapshotMigration()
    };
  }

  public IReadOnlyList<IVehicleSnapshotMigration> GetPendingMigrations(int fromVersion)
  {
    var pending = new List<IVehicleSnapshotMigration>();
    var cursor = fromVersion;
    while (cursor < VehicleSnapshotSchema.CurrentVersion)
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

    var currentVersion = current.TryGetValue("SchemaVersion", StringComparison.OrdinalIgnoreCase, out var token) &&
                         token.Type == JTokenType.Integer
      ? token.Value<int>()
      : 1;

    result.FromVersion = currentVersion;
    result.ToVersion = currentVersion;

    if (currentVersion > VehicleSnapshotSchema.CurrentVersion)
    {
      result.ErrorMessage = $"Cannot migrate from future SchemaVersion {currentVersion}.";
      return result;
    }

    while (currentVersion < VehicleSnapshotSchema.CurrentVersion)
    {
      var migration = _migrations.FirstOrDefault(m => m.FromVersion == currentVersion);
      if (migration == null)
      {
        result.ErrorMessage = $"No migration registered for SchemaVersion {currentVersion} -> {currentVersion + 1}.";
        return result;
      }

      current = migration.Migrate(current);
      currentVersion = migration.ToVersion;
      result.ToVersion = currentVersion;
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
