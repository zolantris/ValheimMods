using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ValheimVehicles.Serialization.Snapshots;

public readonly struct VehicleSnapshotSchemaVersion :
  IComparable<VehicleSnapshotSchemaVersion>,
  IEquatable<VehicleSnapshotSchemaVersion>
{
  public int Major { get; }
  public int Minor { get; }
  public int Patch { get; }

  public VehicleSnapshotSchemaVersion(int major, int minor, int patch)
  {
    if (major < 1) throw new ArgumentOutOfRangeException(nameof(major), "Schema Major version must be >= 1.");
    if (minor < 0) throw new ArgumentOutOfRangeException(nameof(minor), "Schema Minor version must be >= 0.");
    if (patch < 0) throw new ArgumentOutOfRangeException(nameof(patch), "Schema Patch version must be >= 0.");

    Major = major;
    Minor = minor;
    Patch = patch;
  }

  public static bool TryParse(string? raw, out VehicleSnapshotSchemaVersion version)
  {
    version = default;
    if (string.IsNullOrWhiteSpace(raw))
    {
      return false;
    }

    var trimmed = raw!.Trim();
    if (trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase))
    {
      trimmed = trimmed.Substring(1);
    }

    // Legacy snapshot files stored SchemaVersion as a single integer (e.g. 1, 2).
    if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var legacyMajor))
    {
      if (legacyMajor < 1)
      {
        return false;
      }

      version = new VehicleSnapshotSchemaVersion(legacyMajor, 0, 0);
      return true;
    }

    var parts = trimmed.Split('.');
    if (parts.Length != 3)
    {
      return false;
    }

    if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
        !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ||
        !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch) ||
        major < 1)
    {
      return false;
    }

    version = new VehicleSnapshotSchemaVersion(major, minor, patch);
    return true;
  }

  public static bool TryParseToken(JToken? token, out VehicleSnapshotSchemaVersion version)
  {
    version = default;
    if (token == null || token.Type == JTokenType.Null)
    {
      return false;
    }

    if (token.Type == JTokenType.Integer)
    {
      var legacyMajor = token.Value<int>();
      if (legacyMajor < 1)
      {
        return false;
      }

      version = new VehicleSnapshotSchemaVersion(legacyMajor, 0, 0);
      return true;
    }

    if (token.Type == JTokenType.String)
    {
      return TryParse(token.Value<string>(), out version);
    }

    return false;
  }

  public int CompareTo(VehicleSnapshotSchemaVersion other)
  {
    var majorCmp = Major.CompareTo(other.Major);
    if (majorCmp != 0) return majorCmp;
    var minorCmp = Minor.CompareTo(other.Minor);
    if (minorCmp != 0) return minorCmp;
    return Patch.CompareTo(other.Patch);
  }

  public bool Equals(VehicleSnapshotSchemaVersion other) =>
    Major == other.Major && Minor == other.Minor && Patch == other.Patch;

  public override bool Equals(object? obj) =>
    obj is VehicleSnapshotSchemaVersion other && Equals(other);

  public override int GetHashCode()
  {
    unchecked
    {
      var hash = 17;
      hash = hash * 31 + Major;
      hash = hash * 31 + Minor;
      hash = hash * 31 + Patch;
      return hash;
    }
  }

  public override string ToString() => $"{Major}.{Minor}.{Patch}";

  public static bool operator ==(VehicleSnapshotSchemaVersion left, VehicleSnapshotSchemaVersion right) => left.Equals(right);
  public static bool operator !=(VehicleSnapshotSchemaVersion left, VehicleSnapshotSchemaVersion right) => !left.Equals(right);
  public static bool operator <(VehicleSnapshotSchemaVersion left, VehicleSnapshotSchemaVersion right) => left.CompareTo(right) < 0;
  public static bool operator <=(VehicleSnapshotSchemaVersion left, VehicleSnapshotSchemaVersion right) => left.CompareTo(right) <= 0;
  public static bool operator >(VehicleSnapshotSchemaVersion left, VehicleSnapshotSchemaVersion right) => left.CompareTo(right) > 0;
  public static bool operator >=(VehicleSnapshotSchemaVersion left, VehicleSnapshotSchemaVersion right) => left.CompareTo(right) >= 0;
}

public static class VehicleSnapshotSchema
{
  /// <summary>
  /// Semantic Version (MAJOR.MINOR.PATCH) of the vehicle snapshot schema:
  /// - Bump MAJOR for breaking changes (removals, renames, type changes, new required fields)
  ///   and register an IVehicleSnapshotMigration.
  /// - Bump MINOR for backwards-compatible additive fields (e.g. optional metadata like $schema).
  /// - Bump PATCH for schema documentation or non-breaking validation refinements.
  /// Enforced by VehicleSnapshotSchemaContractTests in CI.
  /// </summary>
  public const string CurrentVersion = "2.0.0";

  public static readonly VehicleSnapshotSchemaVersion CurrentSemVer = new(2, 0, 0);
  public static readonly VehicleSnapshotSchemaVersion LegacyDefaultSemVer = new(1, 0, 0);

  public const int MaxPieceCount = 10000;
  public const float MaxCoordinateMagnitude = 5000f;
  public const int MaxJsonByteLength = 10 * 1024 * 1024; // 10 MB

  public static bool IsSupportedVersion(VehicleSnapshotSchemaVersion version) =>
    version.Major >= 1 && version.Major <= CurrentSemVer.Major;

  public static bool IsSupportedVersion(string? version) =>
    VehicleSnapshotSchemaVersion.TryParse(version, out var parsed) && IsSupportedVersion(parsed);

  public static bool RequiresMigration(VehicleSnapshotSchemaVersion version) =>
    version.Major < CurrentSemVer.Major;

  public static bool RequiresMigration(string? version) =>
    VehicleSnapshotSchemaVersion.TryParse(version, out var parsed) && RequiresMigration(parsed);

  public const string MainSchemaUrl =
    "https://raw.githubusercontent.com/zolantris/ValheimMods/main/vehicle-snapshots/vehicle-snapshot.schema.json";

  public static string GetSchemaUrl(string modVersion, bool isRelease, string releaseChannel)
  {
    if (string.IsNullOrWhiteSpace(modVersion) || !isRelease)
    {
      return MainSchemaUrl;
    }

    var channel = string.IsNullOrWhiteSpace(releaseChannel)
      ? "stable"
      : releaseChannel.Trim();
    var tagSuffix = channel.Equals("stable", StringComparison.OrdinalIgnoreCase)
      ? string.Empty
      : $"-{channel}";
    return $"https://raw.githubusercontent.com/zolantris/ValheimMods/ValheimRAFT-v{modVersion}{tagSuffix}/vehicle-snapshots/vehicle-snapshot.schema.json";
  }
}

public enum VehicleSnapshotOriginType
{
  Local = 0,
  GitHub = 1,
  Thunderstore = 2,
  Unknown = 3
}

[Serializable]
public sealed class VehicleSnapshotOrigin
{
  public VehicleSnapshotOriginType Type { get; set; } = VehicleSnapshotOriginType.Local;
  public string Source { get; set; } = string.Empty;
  public string PackName { get; set; } = string.Empty;
}

[Serializable]
public sealed class VehicleSnapshotModDependency
{
  public string Guid { get; set; } = string.Empty;
  public string Name { get; set; } = string.Empty;
  public string MinVersion { get; set; } = string.Empty;
}

[Serializable]
public sealed class VehicleSnapshotPiece
{
  public string PrefabName { get; set; } = string.Empty;
  public int PrefabId { get; set; }
  public float PosX { get; set; }
  public float PosY { get; set; }
  public float PosZ { get; set; }
  public float RotX { get; set; }
  public float RotY { get; set; }
  public float RotZ { get; set; }
  public float RotW { get; set; } = 1f;
  public string? RequiredModGuid { get; set; }
  public string? RequiredModName { get; set; }
}

[Serializable]
public sealed class VehicleSnapshotDocument
{
  [JsonProperty("$schema")]
  public string SchemaUrl { get; set; } = VehicleSnapshotSchema.MainSchemaUrl;
  public string SchemaVersion { get; set; } = VehicleSnapshotSchema.CurrentVersion;
  public string ModVersion { get; set; } = string.Empty;
  public string VehicleName { get; set; } = string.Empty;
  public string CreatedAtUtc { get; set; } = string.Empty;
  public VehicleSnapshotOrigin Origin { get; set; } = new();
  public List<VehicleSnapshotModDependency> RequiredMods { get; set; } = new();
  public List<VehicleSnapshotPiece> Pieces { get; set; } = new();
}
