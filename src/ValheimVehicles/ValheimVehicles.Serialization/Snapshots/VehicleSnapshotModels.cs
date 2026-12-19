using System;
using System.Collections.Generic;

namespace ValheimVehicles.Serialization.Snapshots;

public static class VehicleSnapshotSchema
{
  /// <summary>
  /// Increment this version and register a corresponding IVehicleSnapshotMigration
  /// whenever a breaking change is made to VehicleSnapshotDocument or VehicleSnapshotPiece.
  /// Enforced by VehicleSnapshotSchemaContractTests in CI.
  /// </summary>
  public const int CurrentVersion = 2;

  public const int MaxPieceCount = 10000;
  public const float MaxCoordinateMagnitude = 5000f;
  public const int MaxJsonByteLength = 10 * 1024 * 1024; // 10 MB

  public static bool IsSupportedVersion(int version) => version >= 1 && version <= CurrentVersion;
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
  public int SchemaVersion { get; set; } = VehicleSnapshotSchema.CurrentVersion;
  public string ModVersion { get; set; } = string.Empty;
  public string VehicleName { get; set; } = string.Empty;
  public string CreatedAtUtc { get; set; } = string.Empty;
  public VehicleSnapshotOrigin Origin { get; set; } = new();
  public List<VehicleSnapshotModDependency> RequiredMods { get; set; } = new();
  public List<VehicleSnapshotPiece> Pieces { get; set; } = new();
}
