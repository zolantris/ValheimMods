using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace ValheimVehicles.Services;

/// <summary>
/// Discovers loaded modular ValheimVehicles-suite assemblies and reads their embedded or on-disk markdown documentation.
/// </summary>
public static class ModDocDiscoveryService
{
  private const string RepoBlobBaseUrl = "https://github.com/zolantris/ValheimMods/blob/main/";

  public sealed class ModDocSpec
  {
    public string AssemblyName { get; }
    public string DisplayName { get; }
    public string RepoFolder { get; }

    public ModDocSpec(string assemblyName, string displayName, string repoFolder)
    {
      AssemblyName = assemblyName;
      DisplayName = displayName;
      RepoFolder = repoFolder;
    }
  }

  public static IReadOnlyList<ModDocSpec> KnownSuiteModules { get; } = new[]
  {
    new ModDocSpec("ValheimRAFT", "ValheimRAFT", "src/ValheimRAFT"),
    new ModDocSpec("VehicleCore", "VehicleCore", "src/VehicleCore"),
    new ModDocSpec("VehicleLand", "VehicleLand", "src/VehicleLand"),
    new ModDocSpec("VehicleUnderwater", "VehicleUnderwater", "src/VehicleUnderwater"),
    new ModDocSpec("VehicleRails", "VehicleRails", "src/VehicleRails"),
    new ModDocSpec("VehicleLogistics", "VehicleLogistics", "src/VehicleLogistics"),
    new ModDocSpec("VehicleTools", "VehicleTools", "src/VehicleTools"),
    new ModDocSpec("Cannons", "Cannons", "src/Cannons"),
    new ModDocSpec("PowerSystem", "PowerSystem", "src/PowerSystem"),
    new ModDocSpec("Zolantris.ModUtils", "ModUtils", "src/ModUtils"),
    new ModDocSpec("DynamicLocations", "DynamicLocations", "src/DynamicLocations")
  };

  public static IReadOnlyList<ModDocEntry> DiscoverLoadedModDocs(IEnumerable<Assembly>? loadedAssemblies = null)
  {
    var byName = IndexAssemblies(loadedAssemblies ?? AppDomain.CurrentDomain.GetAssemblies());
    var entries = new List<ModDocEntry>(KnownSuiteModules.Count);

    for (var i = 0; i < KnownSuiteModules.Count; i++)
    {
      var spec = KnownSuiteModules[i];
      if (!byName.TryGetValue(spec.AssemblyName, out var assembly))
      {
        continue;
      }

      var hasReadme = TryReadMarkdownFromAssemblyOrDisk(assembly, VehicleGuiDocNavigation.ReadmePath) != null;
      var version = ExtractVersion(assembly);
      var url = $"{RepoBlobBaseUrl}{spec.RepoFolder}/{VehicleGuiDocNavigation.ReadmePath}";
      entries.Add(new ModDocEntry(spec.AssemblyName, spec.DisplayName, version, hasReadme, url));
    }

    return entries;
  }

  public static string? TryReadModDoc(
    string? modId,
    string relativePath,
    IEnumerable<Assembly>? loadedAssemblies = null)
  {
    var normalized = NormalizeRelativePath(relativePath);
    if (normalized == null)
    {
      return null;
    }

    var byName = IndexAssemblies(loadedAssemblies ?? AppDomain.CurrentDomain.GetAssemblies());

    if (!string.IsNullOrWhiteSpace(modId))
    {
      return byName.TryGetValue(modId!.Trim(), out var targetAssembly)
        ? TryReadMarkdownFromAssemblyOrDisk(targetAssembly, normalized)
        : null;
    }

    var coreContent = TryReadMarkdownFromAssemblyOrDisk(typeof(ValheimVehiclesPlugin).Assembly, normalized);
    if (coreContent != null)
    {
      return coreContent;
    }

    if (byName.TryGetValue("ValheimRAFT", out var raftAssembly))
    {
      return TryReadMarkdownFromAssemblyOrDisk(raftAssembly, normalized);
    }

    return null;
  }

  public static string? TryReadMarkdownFromAssemblyOrDisk(Assembly? assembly, string relativePath)
  {
    if (assembly == null)
    {
      return null;
    }

    var normalized = NormalizeRelativePath(relativePath);
    if (normalized == null)
    {
      return null;
    }

    var embedded = EmbeddedMarkdownReader.TryRead(assembly, normalized);
    if (embedded != null)
    {
      return embedded;
    }

    var asmDir = TryGetAssemblyDirectory(assembly);
    if (string.IsNullOrWhiteSpace(asmDir))
    {
      return null;
    }

    return TryReadFromDirectory(asmDir!, normalized);
  }

  public static string? TryReadFromDirectory(string baseDir, string relativePath)
  {
    if (string.IsNullOrWhiteSpace(baseDir))
    {
      return null;
    }

    var normalized = NormalizeRelativePath(relativePath);
    if (normalized == null)
    {
      return null;
    }

    try
    {
      var osRelative = normalized.Replace('/', Path.DirectorySeparatorChar);
      var candidates = new[]
      {
        Path.Combine(baseDir, osRelative),
        Path.Combine(baseDir, "..", osRelative)
      };

      for (var i = 0; i < candidates.Length; i++)
      {
        var full = Path.GetFullPath(candidates[i]);
        if (File.Exists(full))
        {
          return File.ReadAllText(full);
        }
      }
    }
    catch
    {
      // Fall back cleanly if disk access fails.
    }

    return null;
  }

  public static string ExtractVersion(Assembly? assembly)
  {
    if (assembly == null)
    {
      return string.Empty;
    }

    var infoAttr = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
    if (infoAttr != null && !string.IsNullOrWhiteSpace(infoAttr.InformationalVersion))
    {
      var raw = infoAttr.InformationalVersion.Trim();
      var plusIndex = raw.IndexOf('+');
      return plusIndex > 0 ? raw.Substring(0, plusIndex) : raw;
    }

    var version = assembly.GetName().Version;
    if (version == null)
    {
      return string.Empty;
    }

    return version.Build >= 0
      ? $"{version.Major}.{version.Minor}.{version.Build}"
      : $"{version.Major}.{version.Minor}";
  }

  public static string BuildMissingReadmeFallback(ModDocEntry? entry)
  {
    if (entry == null)
    {
      return "# ValheimRAFT / ValheimVehicles\n\nNo local README.md was found in the plugin folder.\n\n[View README on GitHub](https://github.com/zolantris/ValheimMods)";
    }

    var url = string.IsNullOrWhiteSpace(entry.GitHubUrl)
      ? "https://github.com/zolantris/ValheimMods"
      : entry.GitHubUrl;
    return $"# {entry.DisplayName}\n\nNo local README.md was found for {entry.DisplayName}.\n\n[View README on GitHub]({url})";
  }

  public static string? NormalizeRelativePath(string? relativePath)
  {
    if (string.IsNullOrWhiteSpace(relativePath))
    {
      return null;
    }

    var normalized = relativePath!.Trim().Replace('\\', '/');
    while (normalized.StartsWith("./", StringComparison.Ordinal))
    {
      normalized = normalized.Substring(2);
    }

    if (normalized.Length == 0 ||
        normalized.StartsWith("/", StringComparison.Ordinal) ||
        normalized.Contains("..", StringComparison.Ordinal) ||
        Path.IsPathRooted(relativePath))
    {
      return null;
    }

    return normalized;
  }

  private static Dictionary<string, Assembly> IndexAssemblies(IEnumerable<Assembly> assemblies)
  {
    var byName = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
    foreach (var assembly in assemblies)
    {
      if (assembly == null) continue;
      var name = assembly.GetName().Name;
      if (string.IsNullOrWhiteSpace(name)) continue;
      if (!byName.ContainsKey(name))
      {
        byName[name] = assembly;
      }
    }

    return byName;
  }

  private static string? TryGetAssemblyDirectory(Assembly assembly)
  {
    if (assembly.IsDynamic)
    {
      return null;
    }

    try
    {
      var location = assembly.Location;
      return string.IsNullOrWhiteSpace(location) ? null : Path.GetDirectoryName(location);
    }
    catch
    {
      return null;
    }
  }
}
