using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ValheimVehicles.Serialization.Snapshots;

public sealed class VehicleSnapshotValidationResult
{
  public bool IsValid => Errors.Count == 0;
  public List<string> Errors { get; } = new();
  public List<string> Warnings { get; } = new();
  public VehicleSnapshotDocument? Document { get; set; }
  public bool NeedsMigration { get; set; }
  public string DetectedSchemaVersion { get; set; } = string.Empty;
}

public static class VehicleSnapshotValidator
{
  public static VehicleSnapshotValidationResult ValidateJson(string? json, string? fallbackVehicleName = null)
  {
    var result = new VehicleSnapshotValidationResult();
    if (string.IsNullOrWhiteSpace(json))
    {
      result.Errors.Add("Snapshot JSON is empty.");
      return result;
    }

    if (Encoding.UTF8.GetByteCount(json) > VehicleSnapshotSchema.MaxJsonByteLength)
    {
      result.Errors.Add($"Snapshot JSON exceeds maximum allowed size of {VehicleSnapshotSchema.MaxJsonByteLength} bytes.");
      return result;
    }

    JObject root;
    try
    {
      root = JObject.Parse(json);
    }
    catch (JsonException ex)
    {
      result.Errors.Add($"Invalid JSON syntax: {ex.Message}");
      return result;
    }

    VehicleSnapshotSchemaVersion detectedVersion;
    if (root.TryGetValue("SchemaVersion", StringComparison.OrdinalIgnoreCase, out var versionToken))
    {
      if (!VehicleSnapshotSchemaVersion.TryParseToken(versionToken, out detectedVersion))
      {
        result.Errors.Add($"Invalid SchemaVersion '{versionToken}'. Expected SemVer (MAJOR.MINOR.PATCH) with Major >= 1.");
        return result;
      }
    }
    else
    {
      detectedVersion = VehicleSnapshotSchema.LegacyDefaultSemVer;
    }

    result.DetectedSchemaVersion = detectedVersion.ToString();

    if (detectedVersion.Major > VehicleSnapshotSchema.CurrentSemVer.Major)
    {
      result.Errors.Add(
        $"Snapshot SchemaVersion {detectedVersion} has a newer major version than supported {VehicleSnapshotSchema.CurrentVersion}. Please update ValheimRAFT.");
      return result;
    }

    if (detectedVersion > VehicleSnapshotSchema.CurrentSemVer)
    {
      result.Warnings.Add(
        $"Snapshot uses newer compatible SchemaVersion {detectedVersion} (current: {VehicleSnapshotSchema.CurrentVersion}).");
    }
    else if (VehicleSnapshotSchema.RequiresMigration(detectedVersion))
    {
      result.NeedsMigration = true;
      result.Warnings.Add(
        $"Snapshot uses legacy SchemaVersion {detectedVersion} (current: {VehicleSnapshotSchema.CurrentVersion}). Run migration before spawning.");
    }

    VehicleSnapshotDocument? doc;
    try
    {
      doc = root.ToObject<VehicleSnapshotDocument>();
    }
    catch (Exception ex)
    {
      result.Errors.Add($"Failed to deserialize snapshot document: {ex.Message}");
      return result;
    }

    if (doc == null)
    {
      result.Errors.Add("Snapshot document deserialized to null.");
      return result;
    }

    doc.SchemaVersion = detectedVersion.ToString();
    if (string.IsNullOrWhiteSpace(doc.VehicleName) && !string.IsNullOrWhiteSpace(fallbackVehicleName))
    {
      doc.VehicleName = fallbackVehicleName.Trim();
    }
    if (doc.Pieces == null)
    {
      doc.Pieces = new List<VehicleSnapshotPiece>();
    }

    result.Document = doc;
    ValidateDocumentFields(doc, result, allowMissingVehicleName: VehicleSnapshotSchema.RequiresMigration(detectedVersion));
    ValidateLegacyPieceFields(root, result);
    return result;
  }

  public static VehicleSnapshotValidationResult ValidateDocument(VehicleSnapshotDocument? doc)
  {
    var result = new VehicleSnapshotValidationResult();
    if (doc == null)
    {
      result.Errors.Add("Snapshot document is null.");
      return result;
    }

    result.Document = doc;
    var allowMissingVehicleName = false;
    if (!VehicleSnapshotSchemaVersion.TryParse(doc.SchemaVersion, out var parsedVersion))
    {
      result.DetectedSchemaVersion = doc.SchemaVersion ?? string.Empty;
      result.Errors.Add($"Invalid SchemaVersion '{doc.SchemaVersion}'. Expected SemVer (MAJOR.MINOR.PATCH) with Major >= 1.");
    }
    else
    {
      result.DetectedSchemaVersion = parsedVersion.ToString();
      if (!VehicleSnapshotSchema.IsSupportedVersion(parsedVersion))
      {
        result.Errors.Add($"Unsupported SchemaVersion {parsedVersion}.");
      }
      else if (parsedVersion > VehicleSnapshotSchema.CurrentSemVer)
      {
        result.Warnings.Add($"Snapshot uses newer compatible SchemaVersion {parsedVersion}.");
      }
      else if (VehicleSnapshotSchema.RequiresMigration(parsedVersion))
      {
        result.NeedsMigration = true;
        allowMissingVehicleName = true;
        result.Warnings.Add($"Snapshot uses legacy SchemaVersion {parsedVersion}.");
      }
    }

    ValidateDocumentFields(doc, result, allowMissingVehicleName: allowMissingVehicleName);
    return result;
  }

  private static void ValidateDocumentFields(
    VehicleSnapshotDocument doc,
    VehicleSnapshotValidationResult result,
    bool allowMissingVehicleName)
  {
    if (string.IsNullOrWhiteSpace(doc.VehicleName))
    {
      if (!allowMissingVehicleName)
      {
        result.Errors.Add("VehicleName is required.");
      }
    }
    else if (doc.VehicleName.Contains("..") || doc.VehicleName.Contains('/') || doc.VehicleName.Contains('\\'))
    {
      result.Errors.Add("VehicleName contains disallowed path characters.");
    }

    if (doc.Pieces == null)
    {
      result.Errors.Add("Pieces list cannot be null.");
      return;
    }

    if (doc.Pieces.Count > VehicleSnapshotSchema.MaxPieceCount)
    {
      result.Errors.Add($"Piece count {doc.Pieces.Count} exceeds safety limit of {VehicleSnapshotSchema.MaxPieceCount}.");
      return;
    }

    for (var i = 0; i < doc.Pieces.Count; i++)
    {
      var piece = doc.Pieces[i];
      if (piece == null)
      {
        result.Errors.Add($"Piece at index {i} is null.");
        continue;
      }

      if (string.IsNullOrWhiteSpace(piece.PrefabName))
      {
        result.Errors.Add($"Piece at index {i} has an empty PrefabName.");
      }

      if (!IsValidCoordinate(piece.PosX) || !IsValidCoordinate(piece.PosY) || !IsValidCoordinate(piece.PosZ))
      {
        result.Errors.Add($"Piece '{piece.PrefabName}' at index {i} has invalid or out-of-bounds position.");
      }

      if (!IsFinite(piece.RotX) || !IsFinite(piece.RotY) || !IsFinite(piece.RotZ) || !IsFinite(piece.RotW))
      {
        result.Errors.Add($"Piece '{piece.PrefabName}' at index {i} has non-finite rotation.");
      }
    }
  }

  private static void ValidateLegacyPieceFields(JObject root, VehicleSnapshotValidationResult result)
  {
    if (root["Pieces"] is not JArray pieces)
    {
      return;
    }

    for (var i = 0; i < pieces.Count; i++)
    {
      if (pieces[i] is not JObject piece)
      {
        continue;
      }

      if (piece["Position"] is JObject position)
      {
        foreach (var coordinate in new[] { "x", "y", "z" })
        {
          if (!TryGetFiniteFloat(position, coordinate, out var value) || !IsValidCoordinate(value))
          {
            result.Errors.Add($"Legacy piece at index {i} has invalid or out-of-bounds {coordinate} position.");
          }
        }
      }

      if (piece["Rotation"] is JObject rotation)
      {
        foreach (var component in new[] { "x", "y", "z", "w" })
        {
          if (!TryGetFiniteFloat(rotation, component, out var value) || !IsFinite(value))
          {
            result.Errors.Add($"Legacy piece at index {i} has invalid {component} rotation.");
          }
        }
      }
    }
  }

  private static bool TryGetFiniteFloat(JObject obj, string propertyName, out float value)
  {
    value = 0f;
    if (!obj.TryGetValue(propertyName, StringComparison.OrdinalIgnoreCase, out var token) ||
        token.Type == JTokenType.Null)
    {
      return false;
    }

    try
    {
      value = token.Value<float>();
      return IsFinite(value);
    }
    catch
    {
      return false;
    }
  }

  private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

  private static bool IsValidCoordinate(float v) =>
    IsFinite(v) && Math.Abs(v) <= VehicleSnapshotSchema.MaxCoordinateMagnitude;
}
