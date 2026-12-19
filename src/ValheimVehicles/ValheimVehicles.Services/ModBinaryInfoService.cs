using System;
using System.Collections.Generic;

namespace ValheimVehicles.Services;

public enum BinaryVersionStatus
{
  Ok,
  Outdated,
  Missing
}

public sealed class RequiredBinarySpec
{
  public string AssemblyName { get; }
  public string MinVersion { get; }

  public RequiredBinarySpec(string assemblyName, string minVersion)
  {
    AssemblyName = assemblyName;
    MinVersion = minVersion;
  }
}

public sealed class BinaryVersionReport
{
  public string AssemblyName { get; set; } = string.Empty;
  public string RequiredVersion { get; set; } = string.Empty;
  public string DetectedVersion { get; set; } = string.Empty;
  public BinaryVersionStatus Status { get; set; }
}

public static class ModBinaryInfoService
{
  public static IReadOnlyList<RequiredBinarySpec> GetDefaultRequiredBinaries(string currentModVersion)
  {
    var ver = string.IsNullOrWhiteSpace(currentModVersion) ? "1.0.0" : currentModVersion;
    return new[]
    {
      new RequiredBinarySpec("ValheimVehicles", ver),
      new RequiredBinarySpec("ValheimVehicles.SharedScripts", ver),
      new RequiredBinarySpec("ZdoWatcher", "1.0.0"),
      new RequiredBinarySpec("DynamicLocations", "1.0.0"),
      new RequiredBinarySpec("Jotunn", "2.20.0")
    };
  }

  public static List<BinaryVersionReport> EvaluateBinaries(
    IEnumerable<RequiredBinarySpec> required,
    IReadOnlyDictionary<string, string>? detectedVersions)
  {
    var reports = new List<BinaryVersionReport>();
    if (required == null) return reports;

    foreach (var spec in required)
    {
      if (spec == null || string.IsNullOrWhiteSpace(spec.AssemblyName)) continue;

      if (detectedVersions == null || !detectedVersions.TryGetValue(spec.AssemblyName, out var detected) ||
          string.IsNullOrWhiteSpace(detected))
      {
        reports.Add(new BinaryVersionReport
        {
          AssemblyName = spec.AssemblyName,
          RequiredVersion = spec.MinVersion,
          DetectedVersion = "Missing",
          Status = BinaryVersionStatus.Missing
        });
        continue;
      }

      var status = IsVersionAtLeast(detected, spec.MinVersion)
        ? BinaryVersionStatus.Ok
        : BinaryVersionStatus.Outdated;

      reports.Add(new BinaryVersionReport
      {
        AssemblyName = spec.AssemblyName,
        RequiredVersion = spec.MinVersion,
        DetectedVersion = detected,
        Status = status
      });
    }

    return reports;
  }

  public static bool IsVersionAtLeast(string detectedVersion, string minVersion)
  {
    if (System.Version.TryParse(NormalizeVersion(detectedVersion), out var detected) &&
        System.Version.TryParse(NormalizeVersion(minVersion), out var min))
    {
      return detected >= min;
    }

    return string.Equals(detectedVersion, minVersion, StringComparison.OrdinalIgnoreCase);
  }

  private static string NormalizeVersion(string raw)
  {
    var trimmed = raw.Trim();
    var dashIdx = trimmed.IndexOf('-');
    if (dashIdx > 0) trimmed = trimmed.Substring(0, dashIdx);
    return trimmed;
  }
}
