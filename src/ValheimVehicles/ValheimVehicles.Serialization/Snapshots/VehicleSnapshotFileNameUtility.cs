using System;
using System.IO;

namespace ValheimVehicles.Serialization.Snapshots;

public static class VehicleSnapshotFileNameUtility
{
  public static string SanitizeName(string? value, string fallback = "Vehicle")
  {
    var trimmed = (value ?? string.Empty).Trim();
    if (string.IsNullOrWhiteSpace(trimmed))
    {
      trimmed = fallback;
    }

    foreach (var invalid in Path.GetInvalidFileNameChars())
    {
      trimmed = trimmed.Replace(invalid.ToString(), "_");
    }

    trimmed = trimmed.Replace(' ', '_');
    while (trimmed.Contains("__", StringComparison.Ordinal))
    {
      trimmed = trimmed.Replace("__", "_", StringComparison.Ordinal);
    }

    return trimmed.Trim('_');
  }

  public static string BuildTimestampedName(string? vehicleName, DateTime timestampUtc)
  {
    var safeName = SanitizeName(vehicleName);
    return $"{safeName}_{timestampUtc:yyyy-MM-dd_HH-mm-ss}";
  }
}
