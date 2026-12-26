using System;
using System.Collections.Generic;
using Zolantris.ModUtils;

namespace ValheimVehicles.Services;

public enum BinaryVersionStatus
{
  Ok,
  Outdated,
  Missing,
  NotInstalled
}

public enum BinarySortField
{
  Tree,
  Name,
  Requirement,
  Version,
  Status
}

public sealed class RequiredBinarySpec
{
  public string AssemblyName { get; }
  public string MinVersion { get; }
  public bool IsOptional { get; }
  public IReadOnlyList<string> Dependencies { get; }

  public RequiredBinarySpec(
    string assemblyName,
    string minVersion)
    : this(assemblyName, minVersion, false, null)
  {
  }

  public RequiredBinarySpec(
    string assemblyName,
    string minVersion,
    bool isOptional)
    : this(assemblyName, minVersion, isOptional, null)
  {
  }

  public RequiredBinarySpec(
    string assemblyName,
    string minVersion,
    bool isOptional,
    IEnumerable<string>? dependencies)
  {
    AssemblyName = assemblyName;
    MinVersion = minVersion;
    IsOptional = isOptional;
    Dependencies = NormalizeDependencies(dependencies);
  }

  private static IReadOnlyList<string> NormalizeDependencies(IEnumerable<string>? dependencies)
  {
    if (dependencies == null) return Array.Empty<string>();
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var list = new List<string>();
    foreach (var dep in dependencies)
    {
      if (string.IsNullOrWhiteSpace(dep)) continue;
      var trimmed = dep.Trim();
      if (seen.Add(trimmed))
      {
        list.Add(trimmed);
      }
    }

    return list.Count == 0 ? Array.Empty<string>() : list.ToArray();
  }
}

public sealed class BinaryDependencyDetail
{
  public string AssemblyName { get; set; } = string.Empty;
  public string RequiredVersion { get; set; } = string.Empty;
  public string DetectedVersion { get; set; } = string.Empty;
  public BinaryVersionStatus Status { get; set; }
}

public sealed class BinaryVersionReport
{
  public string AssemblyName { get; set; } = string.Empty;
  public string RequiredVersion { get; set; } = string.Empty;
  public string DetectedVersion { get; set; } = string.Empty;
  public BinaryVersionStatus Status { get; set; }
  public bool IsOptional { get; set; }
  public IReadOnlyList<string> Dependencies { get; set; } = Array.Empty<string>();
  public IReadOnlyList<BinaryDependencyDetail> DependencyDetails { get; set; } = Array.Empty<BinaryDependencyDetail>();
  public int TreeDepth { get; set; }
  public int TreeOrder { get; set; }
}

public static class ModBinaryInfoService
{
  public static IReadOnlyList<RequiredBinarySpec> GetDefaultRequiredBinaries(string currentModVersion)
  {
    var ver = string.IsNullOrWhiteSpace(currentModVersion) ? "1.0.0" : currentModVersion;
    return new[]
    {
      // Foundation libraries & hard runtime dependencies (top of dependency tree)
      new RequiredBinarySpec("Jotunn", "2.20.0"),
      new RequiredBinarySpec("Zolantris.ModUtils", "1.0.0"),
      new RequiredBinarySpec("ConvexHullLib", "1.0.0"),
      new RequiredBinarySpec("ZdoWatcher", "1.0.0", isOptional: false, dependencies: new[] { "Zolantris.ModUtils" }),
      new RequiredBinarySpec("DynamicLocations", "1.0.1", isOptional: false, dependencies: new[] { "Zolantris.ModUtils", "ZdoWatcher" }),
      new RequiredBinarySpec("VehicleCore", ver, isOptional: false, dependencies: new[] { "Jotunn", "Zolantris.ModUtils", "ConvexHullLib", "ZdoWatcher", "DynamicLocations" }),

      // Optional feature modules
      new RequiredBinarySpec("ValheimRAFT", ver, isOptional: true, dependencies: new[] { "VehicleCore", "DynamicLocations", "ZdoWatcher", "Zolantris.ModUtils" }),
      new RequiredBinarySpec("VehicleLand", ver, isOptional: true, dependencies: new[] { "VehicleCore", "ZdoWatcher", "Zolantris.ModUtils" }),
      new RequiredBinarySpec("VehicleUnderwater", ver, isOptional: true, dependencies: new[] { "VehicleCore", "ConvexHullLib", "ZdoWatcher", "Zolantris.ModUtils" }),
      new RequiredBinarySpec("VehicleRails", ver, isOptional: true, dependencies: new[] { "VehicleCore", "ZdoWatcher", "Zolantris.ModUtils" }),
      new RequiredBinarySpec("VehicleLogistics", ver, isOptional: true, dependencies: new[] { "VehicleCore", "ZdoWatcher", "Zolantris.ModUtils" }),
      new RequiredBinarySpec("VehicleTools", ver, isOptional: true, dependencies: new[] { "VehicleCore", "ZdoWatcher", "Zolantris.ModUtils" }),
      new RequiredBinarySpec("Cannons", ver, isOptional: true, dependencies: new[] { "VehicleCore", "ZdoWatcher", "Zolantris.ModUtils" }),
      new RequiredBinarySpec("PowerSystem", ver, isOptional: true, dependencies: new[] { "ZdoWatcher", "Zolantris.ModUtils" })
    };
  }

  public static List<BinaryVersionReport> EvaluateBinaries(
    IEnumerable<RequiredBinarySpec> required,
    IReadOnlyDictionary<string, string>? detectedVersions)
  {
    var reports = new List<BinaryVersionReport>();
    if (required == null) return reports;

    var byName = new Dictionary<string, BinaryVersionReport>(StringComparer.OrdinalIgnoreCase);
    foreach (var spec in required)
    {
      if (spec == null || string.IsNullOrWhiteSpace(spec.AssemblyName)) continue;

      BinaryVersionReport report;
      if (detectedVersions == null || !detectedVersions.TryGetValue(spec.AssemblyName, out var detected) ||
          string.IsNullOrWhiteSpace(detected))
      {
        report = new BinaryVersionReport
        {
          AssemblyName = spec.AssemblyName,
          RequiredVersion = spec.MinVersion,
          DetectedVersion = spec.IsOptional ? "Not Installed" : "Missing",
          Status = spec.IsOptional ? BinaryVersionStatus.NotInstalled : BinaryVersionStatus.Missing,
          IsOptional = spec.IsOptional,
          Dependencies = spec.Dependencies
        };
      }
      else
      {
        var status = IsVersionAtLeast(detected, spec.MinVersion)
          ? BinaryVersionStatus.Ok
          : BinaryVersionStatus.Outdated;

        report = new BinaryVersionReport
        {
          AssemblyName = spec.AssemblyName,
          RequiredVersion = spec.MinVersion,
          DetectedVersion = detected,
          Status = status,
          IsOptional = spec.IsOptional,
          Dependencies = spec.Dependencies
        };
      }

      reports.Add(report);
      byName[report.AssemblyName] = report;
    }

    PopulateDependencyDetails(reports, byName);
    AssignTreeOrderAndDepth(reports, byName);
    return reports;
  }

  public static List<BinaryVersionReport> FilterAndSort(
    IReadOnlyList<BinaryVersionReport> reports,
    string? searchQuery,
    BinarySortField sortField,
    bool ascending)
  {
    if (reports == null) return new List<BinaryVersionReport>();

    var filtered = GuiListFilterCore.FilterAndSort(
      reports,
      searchQuery,
      GetSearchableText,
      distanceSelector: null,
      sortByDistance: false,
      ascending: ascending);

    filtered.Sort((left, right) => CompareReports(left, right, sortField, ascending));
    return filtered;
  }

  public static string FormatRequirementSummary(BinaryVersionReport report)
  {
    if (report == null) return string.Empty;
    var kind = report.IsOptional ? "Optional" : "Required";
    if (report.Dependencies == null || report.Dependencies.Count == 0)
    {
      return kind;
    }

    return $"{kind} (Needs: {string.Join(", ", report.Dependencies)})";
  }

  public static string BuildMermaidDependencyGraph(IReadOnlyList<BinaryVersionReport> reports)
  {
    var builder = new MermaidDiagramBuilder(MermaidFlowDirection.TopDown);
    if (reports == null || reports.Count == 0)
    {
      return builder.Build();
    }

    for (var i = 0; i < reports.Count; i++)
    {
      var report = reports[i];
      if (report == null || string.IsNullOrWhiteSpace(report.AssemblyName)) continue;

      var role = report.IsOptional ? "Optional" : "Required";
      var label = $"{report.AssemblyName} ({role})\\n{report.DetectedVersion} [{report.Status}]";
      builder.AddNode(report.AssemblyName, label);
    }

    for (var i = 0; i < reports.Count; i++)
    {
      var report = reports[i];
      if (report == null || report.Dependencies == null) continue;

      for (var d = 0; d < report.Dependencies.Count; d++)
      {
        var depName = report.Dependencies[d];
        if (string.IsNullOrWhiteSpace(depName)) continue;
        builder.AddEdge(depName, report.AssemblyName);
      }
    }

    return builder.Build();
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

  private static IEnumerable<string> GetSearchableText(BinaryVersionReport report)
  {
    if (report == null) yield break;
    yield return report.AssemblyName;
    yield return report.IsOptional ? "Optional" : "Required";
    yield return report.RequiredVersion;
    yield return report.DetectedVersion;
    yield return report.Status.ToString();
    if (report.Dependencies != null)
    {
      for (var i = 0; i < report.Dependencies.Count; i++)
      {
        yield return report.Dependencies[i];
      }
    }
  }

  private static int CompareReports(
    BinaryVersionReport left,
    BinaryVersionReport right,
    BinarySortField sortField,
    bool ascending)
  {
    var cmp = sortField switch
    {
      BinarySortField.Tree => left.TreeOrder.CompareTo(right.TreeOrder),
      BinarySortField.Name => string.Compare(left.AssemblyName, right.AssemblyName, StringComparison.OrdinalIgnoreCase),
      BinarySortField.Requirement => left.IsOptional.CompareTo(right.IsOptional),
      BinarySortField.Version => CompareVersions(left.DetectedVersion, right.DetectedVersion),
      BinarySortField.Status => GetStatusRank(left.Status).CompareTo(GetStatusRank(right.Status)),
      _ => left.TreeOrder.CompareTo(right.TreeOrder)
    };

    if (cmp == 0)
    {
      cmp = string.Compare(left.AssemblyName, right.AssemblyName, StringComparison.OrdinalIgnoreCase);
    }

    return ascending ? cmp : -cmp;
  }

  private static int CompareVersions(string left, string right)
  {
    var leftParsed = System.Version.TryParse(NormalizeVersion(left), out var leftVer);
    var rightParsed = System.Version.TryParse(NormalizeVersion(right), out var rightVer);
    if (leftParsed && rightParsed)
    {
      return leftVer.CompareTo(rightVer);
    }

    return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
  }

  private static int GetStatusRank(BinaryVersionStatus status)
  {
    return status switch
    {
      BinaryVersionStatus.Missing => 0,
      BinaryVersionStatus.Outdated => 1,
      BinaryVersionStatus.NotInstalled => 2,
      BinaryVersionStatus.Ok => 3,
      _ => 4
    };
  }

  private static void PopulateDependencyDetails(
    List<BinaryVersionReport> reports,
    Dictionary<string, BinaryVersionReport> byName)
  {
    for (var i = 0; i < reports.Count; i++)
    {
      var report = reports[i];
      if (report.Dependencies == null || report.Dependencies.Count == 0)
      {
        report.DependencyDetails = Array.Empty<BinaryDependencyDetail>();
        continue;
      }

      var details = new BinaryDependencyDetail[report.Dependencies.Count];
      for (var d = 0; d < report.Dependencies.Count; d++)
      {
        var depName = report.Dependencies[d];
        if (byName.TryGetValue(depName, out var depReport))
        {
          details[d] = new BinaryDependencyDetail
          {
            AssemblyName = depReport.AssemblyName,
            RequiredVersion = depReport.RequiredVersion,
            DetectedVersion = depReport.DetectedVersion,
            Status = depReport.Status
          };
        }
        else
        {
          details[d] = new BinaryDependencyDetail
          {
            AssemblyName = depName,
            RequiredVersion = "Unknown",
            DetectedVersion = "Unknown",
            Status = BinaryVersionStatus.Missing
          };
        }
      }

      report.DependencyDetails = details;
    }
  }

  private static void AssignTreeOrderAndDepth(
    List<BinaryVersionReport> reports,
    Dictionary<string, BinaryVersionReport> byName)
  {
    var depthCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    int ComputeDepth(BinaryVersionReport node)
    {
      if (depthCache.TryGetValue(node.AssemblyName, out var cached)) return cached;
      if (!visiting.Add(node.AssemblyName)) return 0; // guard cycles

      var maxParentDepth = -1;
      if (node.Dependencies != null)
      {
        for (var i = 0; i < node.Dependencies.Count; i++)
        {
          if (byName.TryGetValue(node.Dependencies[i], out var parent))
          {
            var parentDepth = ComputeDepth(parent);
            if (parentDepth > maxParentDepth) maxParentDepth = parentDepth;
          }
        }
      }

      visiting.Remove(node.AssemblyName);
      var depth = maxParentDepth + 1;
      depthCache[node.AssemblyName] = depth;
      return depth;
    }

    for (var i = 0; i < reports.Count; i++)
    {
      reports[i].TreeDepth = ComputeDepth(reports[i]);
    }

    var ordered = new List<BinaryVersionReport>(reports);
    ordered.Sort((left, right) =>
    {
      var depthCmp = left.TreeDepth.CompareTo(right.TreeDepth);
      if (depthCmp != 0) return depthCmp;

      var optCmp = left.IsOptional.CompareTo(right.IsOptional);
      if (optCmp != 0) return optCmp;

      return string.Compare(left.AssemblyName, right.AssemblyName, StringComparison.OrdinalIgnoreCase);
    });

    for (var i = 0; i < ordered.Count; i++)
    {
      ordered[i].TreeOrder = i;
    }
  }

  private static string NormalizeVersion(string raw)
  {
    var trimmed = raw.Trim();
    var dashIdx = trimmed.IndexOf('-');
    if (dashIdx > 0) trimmed = trimmed.Substring(0, dashIdx);
    return trimmed;
  }
}
