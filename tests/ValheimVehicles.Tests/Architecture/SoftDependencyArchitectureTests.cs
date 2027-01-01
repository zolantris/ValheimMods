using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using BepInEx;
using NUnit.Framework;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.Services;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Architecture;

/// <summary>
/// Enforces all four soft-dependency safety layers driven directly from <c>build/packages.json</c>:
/// <list type="number">
///   <item>Compiled PE metadata and <c>.csproj</c> reference isolation.</item>
///   <item>Source-level namespace, <c>using</c>, and <c>global::</c> guards.</item>
///   <item>Thunderstore manifest, <c>[BepInDependency]</c> attribute parity, and safe reflection guards.</item>
///   <item>Collectible <see cref="AssemblyLoadContext"/> missing-dependency runtime inspection and fallback checks.</item>
/// </list>
/// </summary>
[TestFixture]
public class SoftDependencyArchitectureTests
{
  private static readonly Regex NamespaceDeclarationRegex =
    new(@"^\s*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)", RegexOptions.Multiline | RegexOptions.Compiled);

  private static readonly Regex UsingDirectiveRegex =
    new(@"^\s*using\s+(?:static\s+)?(?:[A-Za-z_][A-Za-z0-9_]*\s*=\s*)?([A-Za-z_][A-Za-z0-9_.]*)\s*;", RegexOptions.Multiline | RegexOptions.Compiled);

  private static readonly Regex GlobalReferenceRegex =
    new(@"global::([A-Za-z_][A-Za-z0-9_.]*)", RegexOptions.Compiled);

  private static readonly Regex TypeGetTypeCallRegex =
    new(@"Type\.GetType\s*\(([^;]*)\)", RegexOptions.Singleline | RegexOptions.Compiled);

  private static readonly Regex BepInPluginAttributeRegex =
    new(@"\[\s*BepInPlugin\s*\(", RegexOptions.Compiled);

  private static readonly string[] ExpectedBuiltSuiteAssemblies =
  [
    "Zolantris.ModUtils",
    "ConvexHullLib",
    "VehicleCore",
    "PowerSystem",
    "ValheimRAFT",
    "Cannons",
    "VehicleLogistics",
    "VehicleUnderwater",
    "VehicleLand",
    "SwivelMechanisms",
    "VehicleRails",
    "VehicleTools"
  ];

  private static readonly Dictionary<string, string[]> PackageOwnedNamespaceRoots =
    new(StringComparer.OrdinalIgnoreCase)
    {
      ["zolantris-PowerSystem"] = ["PowerSystem"],
      ["zolantris-RemoteJsonLib"] = ["RemoteJsonLib"],
      ["zolantris-Logistics"] = ["VehicleLogistics"],
      ["zolantris-VehicleLand"] = ["VehicleLand"],
      ["zolantris-SwivelMechanisms"] = ["SwivelMechanisms"],
      ["zolantris-VehicleRails"] = ["VehicleRails"],
      ["zolantris-VehicleTools"] = ["VehicleTools"],
      ["zolantris-VehicleUnderwater"] = ["VehicleUnderwater"],
      ["zolantris-Cannons"] = ["Cannons"],
      ["zolantris-ValheimRAFT"] = ["ValheimRAFT"]
    };

  private static string FindRepoRoot()
  {
    var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
    while (dir != null)
    {
      if (File.Exists(Path.Combine(dir.FullName, "build", "packages.json")))
      {
        return dir.FullName;
      }

      dir = dir.Parent;
    }

    throw new DirectoryNotFoundException("Could not locate repository root containing build/packages.json.");
  }

  private static List<PackageInfo> LoadActivePackages(string repoRoot)
  {
    var packagesJsonPath = Path.Combine(repoRoot, "build", "packages.json");
    using var doc = JsonDocument.Parse(File.ReadAllText(packagesJsonPath));
    var result = new List<PackageInfo>();

    foreach (var elem in doc.RootElement.GetProperty("packages").EnumerateArray())
    {
      var status = elem.TryGetProperty("status", out var statusProp) ? statusProp.GetString() : "active";
      if (!string.Equals(status, "active", StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      var id = elem.GetProperty("id").GetString()!;
      var guid = elem.GetProperty("guid").GetString()!;
      var folder = elem.GetProperty("folder").GetString()!;
      var csproj = elem.TryGetProperty("csproj", out var csprojProp) ? csprojProp.GetString() : null;
      var manifestPath = elem.TryGetProperty("manifestPath", out var manifestProp) ? manifestProp.GetString() : null;
      var bundledIn = elem.TryGetProperty("bundledIn", out var bundledProp) ? bundledProp.GetString() : null;
      var hasCode = elem.TryGetProperty("hasCode", out var hasCodeProp) && hasCodeProp.GetBoolean();
      var dependsOn = ReadStringArray(elem, "dependsOn");
      var softDependsOn = ReadStringArray(elem, "softDependsOn");

      var fullFolder = Path.Combine(repoRoot, folder.Replace('/', Path.DirectorySeparatorChar));
      var fullCsproj = csproj != null ? Path.Combine(repoRoot, csproj.Replace('/', Path.DirectorySeparatorChar)) : null;
      var fullManifest = manifestPath != null ? Path.Combine(repoRoot, manifestPath.Replace('/', Path.DirectorySeparatorChar)) : null;

      string? assemblyName = null;
      var csprojProjectRefs = new List<string>();
      var csprojAssemblyRefs = new List<string>();
      if (fullCsproj != null && File.Exists(fullCsproj))
      {
        var xml = XDocument.Load(fullCsproj);
        assemblyName = xml.Descendants()
          .FirstOrDefault(e => e.Name.LocalName == "AssemblyName")?.Value.Trim();
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
          assemblyName = Path.GetFileNameWithoutExtension(fullCsproj);
        }

        foreach (var pr in xml.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
        {
          var include = pr.Attribute("Include")?.Value;
          if (!string.IsNullOrWhiteSpace(include))
          {
            csprojProjectRefs.Add(include);
          }
        }

        foreach (var r in xml.Descendants().Where(e => e.Name.LocalName == "Reference"))
        {
          var include = r.Attribute("Include")?.Value;
          if (!string.IsNullOrWhiteSpace(include))
          {
            var simpleName = include.Split(',')[0].Trim();
            if (!string.IsNullOrWhiteSpace(simpleName))
            {
              csprojAssemblyRefs.Add(simpleName);
            }
          }
        }
      }

      var hasBepInPlugin = hasCode && Directory.Exists(fullFolder) &&
        EnumerateSourceFiles(fullFolder).Any(file =>
          BepInPluginAttributeRegex.IsMatch(StripCommentsAndStrings(File.ReadAllText(file))));

      result.Add(new PackageInfo(
        id,
        guid,
        folder,
        fullFolder,
        fullCsproj,
        fullManifest,
        bundledIn,
        hasCode,
        assemblyName,
        hasBepInPlugin,
        dependsOn,
        softDependsOn,
        csprojProjectRefs,
        csprojAssemblyRefs));
    }

    return result;
  }

  private static List<string> ReadStringArray(JsonElement elem, string propertyName)
  {
    if (!elem.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
    {
      return new List<string>();
    }

    return arr.EnumerateArray()
      .Select(item => item.GetString())
      .Where(item => !string.IsNullOrWhiteSpace(item))
      .Cast<string>()
      .ToList();
  }

  private static HashSet<string> ComputeAllowedHardDependencyClosure(
    PackageInfo pkg,
    Dictionary<string, PackageInfo> byId)
  {
    var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { pkg.Id };
    var queue = new Queue<string>(pkg.DependsOn);

    while (queue.Count > 0)
    {
      var depId = queue.Dequeue();
      if (!allowed.Add(depId) || !byId.TryGetValue(depId, out var depPkg))
      {
        continue;
      }

      foreach (var transitive in depPkg.DependsOn)
      {
        queue.Enqueue(transitive);
      }

      // Any library bundled inside an allowed hard dependency is shipped with it at runtime.
      foreach (var candidate in byId.Values)
      {
        if (string.Equals(candidate.BundledIn, depId, StringComparison.OrdinalIgnoreCase))
        {
          queue.Enqueue(candidate.Id);
        }
      }
    }

    // Packages bundled directly inside this package are also allowed.
    foreach (var candidate in byId.Values)
    {
      if (string.Equals(candidate.BundledIn, pkg.Id, StringComparison.OrdinalIgnoreCase))
      {
        allowed.Add(candidate.Id);
      }
    }

    return allowed;
  }

  private static IEnumerable<string> EnumerateSourceFiles(string packageDir)
  {
    var binSeg = $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}";
    var objSeg = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
    return Directory.EnumerateFiles(packageDir, "*.cs", SearchOption.AllDirectories)
      .Where(path =>
        !path.Contains(binSeg, StringComparison.OrdinalIgnoreCase) &&
        !path.Contains(objSeg, StringComparison.OrdinalIgnoreCase))
      .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
  }

  private static string? FindBuiltAssemblyPath(string repoRoot, PackageInfo pkg)
  {
    if (string.IsNullOrWhiteSpace(pkg.AssemblyName))
    {
      return null;
    }

    var testDirCandidate = Path.Combine(TestContext.CurrentContext.TestDirectory, pkg.AssemblyName + ".dll");
    if (File.Exists(testDirCandidate))
    {
      return testDirCandidate;
    }

    var folderName = Path.GetFileName(pkg.FullFolder);
    foreach (var config in new[] { "Debug", "Release" })
    {
      var buildBinCandidate = Path.Combine(repoRoot, "Build", "bin", folderName, config, pkg.AssemblyName + ".dll");
      if (File.Exists(buildBinCandidate))
      {
        return buildBinCandidate;
      }

      var lowerBuildBinCandidate = Path.Combine(repoRoot, "build", "bin", folderName, config, pkg.AssemblyName + ".dll");
      if (File.Exists(lowerBuildBinCandidate))
      {
        return lowerBuildBinCandidate;
      }
    }

    return null;
  }

  private static List<string> ReadAssemblyReferencesFromPe(string dllPath)
  {
    using var stream = File.OpenRead(dllPath);
    using var peReader = new PEReader(stream);
    var metadata = peReader.GetMetadataReader();
    var refs = new List<string>();

    foreach (var handle in metadata.AssemblyReferences)
    {
      var reference = metadata.GetAssemblyReference(handle);
      refs.Add(metadata.GetString(reference.Name));
    }

    return refs;
  }

  /// <summary>
  /// Replaces comments and string/char literal bodies with spaces while preserving line structure,
  /// so source scans never trigger false positives on comments or reflection lookup strings.
  /// </summary>
  private static string StripCommentsAndStrings(string source)
  {
    var sb = new StringBuilder(source.Length);
    var i = 0;
    while (i < source.Length)
    {
      var c = source[i];
      var next = i + 1 < source.Length ? source[i + 1] : '\0';

      if (c == '/' && next == '/')
      {
        i += 2;
        while (i < source.Length && source[i] != '\n')
        {
          i++;
        }

        continue;
      }

      if (c == '/' && next == '*')
      {
        i += 2;
        while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
        {
          if (source[i] == '\n') sb.Append('\n');
          i++;
        }

        i += 2;
        continue;
      }

      if (c == '@' && next == '"')
      {
        sb.Append(' ');
        i += 2;
        while (i < source.Length)
        {
          if (source[i] == '"')
          {
            if (i + 1 < source.Length && source[i + 1] == '"')
            {
              i += 2;
              continue;
            }

            i++;
            break;
          }

          if (source[i] == '\n') sb.Append('\n');
          i++;
        }

        continue;
      }

      if (c == '"')
      {
        sb.Append(' ');
        i++;
        while (i < source.Length)
        {
          if (source[i] == '\\')
          {
            i += 2;
            continue;
          }

          if (source[i] == '"')
          {
            i++;
            break;
          }

          if (source[i] == '\n') sb.Append('\n');
          i++;
        }

        continue;
      }

      if (c == '\'')
      {
        sb.Append(' ');
        i++;
        while (i < source.Length)
        {
          if (source[i] == '\\')
          {
            i += 2;
            continue;
          }

          if (source[i] == '\'')
          {
            i++;
            break;
          }

          i++;
        }

        continue;
      }

      sb.Append(c);
      i++;
    }

    return sb.ToString();
  }

  /// <summary>
  /// Strips only comments while keeping string literals intact (for scanning <c>Type.GetType(...)</c> calls).
  /// </summary>
  private static string StripCommentsOnly(string source)
  {
    var sb = new StringBuilder(source.Length);
    var i = 0;
    while (i < source.Length)
    {
      var c = source[i];
      var next = i + 1 < source.Length ? source[i + 1] : '\0';

      if (c == '/' && next == '/')
      {
        i += 2;
        while (i < source.Length && source[i] != '\n')
        {
          i++;
        }

        continue;
      }

      if (c == '/' && next == '*')
      {
        i += 2;
        while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
        {
          if (source[i] == '\n') sb.Append('\n');
          i++;
        }

        i += 2;
        continue;
      }

      if (c == '@' && next == '"')
      {
        sb.Append("@\"");
        i += 2;
        while (i < source.Length)
        {
          sb.Append(source[i]);
          if (source[i] == '"')
          {
            if (i + 1 < source.Length && source[i + 1] == '"')
            {
              sb.Append('"');
              i += 2;
              continue;
            }

            i++;
            break;
          }

          i++;
        }

        continue;
      }

      if (c == '"')
      {
        sb.Append('"');
        i++;
        while (i < source.Length)
        {
          sb.Append(source[i]);
          if (source[i] == '\\' && i + 1 < source.Length)
          {
            sb.Append(source[i + 1]);
            i += 2;
            continue;
          }

          if (source[i] == '"')
          {
            i++;
            break;
          }

          i++;
        }

        continue;
      }

      sb.Append(c);
      i++;
    }

    return sb.ToString();
  }

  private static bool MatchesNamespacePrefix(string identifier, string prefix)
  {
    return string.Equals(identifier, prefix, StringComparison.Ordinal) ||
           identifier.StartsWith(prefix + ".", StringComparison.Ordinal);
  }

  private static IEnumerable<TestCaseData> PackagesWithSoftDependencies()
  {
    var repoRoot = FindRepoRoot();
    var packages = LoadActivePackages(repoRoot);
    foreach (var pkg in packages.Where(p => p.HasCode && p.SoftDependsOn.Count > 0))
    {
      yield return new TestCaseData(pkg.Id).SetName($"MissingSoftDeps_{pkg.AssemblyName}");
    }
  }

  [Test]
  public void CompiledAssemblies_DoNotReferenceSoftOrUndeclaredPackages()
  {
    var repoRoot = FindRepoRoot();
    var packages = LoadActivePackages(repoRoot);
    var byId = packages.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
    var byAssemblyName = packages
      .Where(p => !string.IsNullOrWhiteSpace(p.AssemblyName))
      .ToDictionary(p => p.AssemblyName!, StringComparer.OrdinalIgnoreCase);

    var inspectedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var violations = new List<string>();

    foreach (var pkg in packages.Where(p => p.HasCode))
    {
      var dllPath = FindBuiltAssemblyPath(repoRoot, pkg);
      if (dllPath == null)
      {
        continue;
      }

      inspectedAssemblies.Add(pkg.AssemblyName!);
      var allowedIds = ComputeAllowedHardDependencyClosure(pkg, byId);
      var refs = ReadAssemblyReferencesFromPe(dllPath);

      foreach (var refName in refs)
      {
        if (!byAssemblyName.TryGetValue(refName, out var targetPkg))
        {
          continue;
        }

        if (allowedIds.Contains(targetPkg.Id))
        {
          continue;
        }

        var kind = pkg.SoftDependsOn.Contains(targetPkg.Id, StringComparer.OrdinalIgnoreCase)
          ? "soft dependency"
          : "undeclared suite package";
        violations.Add($"{pkg.AssemblyName}.dll references {kind} '{refName}' ({targetPkg.Id})");
      }
    }

    var missingExpected = ExpectedBuiltSuiteAssemblies
      .Where(name => !inspectedAssemblies.Contains(name))
      .ToList();
    Assert.That(missingExpected, Is.Empty,
      $"Expected compiled suite DLLs to be inspected for PE metadata references, but missing: {string.Join(", ", missingExpected)}");

    Assert.That(violations, Is.Empty,
      "Compiled assemblies must never hold metadata references to soft dependencies or undeclared suite packages:\n" +
      string.Join("\n", violations));
  }

  [Test]
  public void CsprojFiles_DoNotReferenceSoftOrUndeclaredPackages()
  {
    var repoRoot = FindRepoRoot();
    var packages = LoadActivePackages(repoRoot);
    var byId = packages.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
    var byCsprojPath = packages
      .Where(p => p.FullCsproj != null)
      .ToDictionary(p => Path.GetFullPath(p.FullCsproj!), StringComparer.OrdinalIgnoreCase);
    var byAssemblyName = packages
      .Where(p => !string.IsNullOrWhiteSpace(p.AssemblyName))
      .ToDictionary(p => p.AssemblyName!, StringComparer.OrdinalIgnoreCase);

    var violations = new List<string>();
    foreach (var pkg in packages.Where(p => p.HasCode && p.FullCsproj != null))
    {
      var allowedIds = ComputeAllowedHardDependencyClosure(pkg, byId);
      var csprojDir = Path.GetDirectoryName(pkg.FullCsproj!)!;

      foreach (var projectRef in pkg.CsprojProjectRefs)
      {
        var resolved = Path.GetFullPath(Path.Combine(csprojDir, projectRef.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar)));
        if (!byCsprojPath.TryGetValue(resolved, out var targetPkg) || allowedIds.Contains(targetPkg.Id))
        {
          continue;
        }

        var kind = pkg.SoftDependsOn.Contains(targetPkg.Id, StringComparer.OrdinalIgnoreCase)
          ? "soft dependency"
          : "undeclared suite package";
        violations.Add($"{pkg.Id} (.csproj ProjectReference) references {kind} '{targetPkg.Id}'");
      }

      foreach (var assemblyRef in pkg.CsprojAssemblyRefs)
      {
        if (!byAssemblyName.TryGetValue(assemblyRef, out var targetPkg) || allowedIds.Contains(targetPkg.Id))
        {
          continue;
        }

        var kind = pkg.SoftDependsOn.Contains(targetPkg.Id, StringComparer.OrdinalIgnoreCase)
          ? "soft dependency"
          : "undeclared suite package";
        violations.Add($"{pkg.Id} (.csproj Reference) references {kind} '{assemblyRef}' ({targetPkg.Id})");
      }
    }

    Assert.That(violations, Is.Empty,
      "Project files (.csproj) must never reference soft dependencies or undeclared suite packages:\n" +
      string.Join("\n", violations));
  }

  [Test]
  public void PackageSources_DoNotDeclareOrImportForeignPackageNamespaces()
  {
    var repoRoot = FindRepoRoot();
    var packages = LoadActivePackages(repoRoot);
    var byId = packages.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
    var violations = new List<string>();

    foreach (var pkg in packages.Where(p => p.HasCode && Directory.Exists(p.FullFolder)))
    {
      var allowedIds = ComputeAllowedHardDependencyClosure(pkg, byId);
      foreach (var file in EnumerateSourceFiles(pkg.FullFolder))
      {
        var relativePath = Path.GetRelativePath(repoRoot, file);
        var scrubbed = StripCommentsAndStrings(File.ReadAllText(file));

        foreach (var (ownerId, roots) in PackageOwnedNamespaceRoots)
        {
          if (string.Equals(ownerId, pkg.Id, StringComparison.OrdinalIgnoreCase))
          {
            continue;
          }

          var isAllowedHardDep = allowedIds.Contains(ownerId);
          foreach (var root in roots)
          {
            foreach (Match match in NamespaceDeclarationRegex.Matches(scrubbed))
            {
              var ns = match.Groups[1].Value;
              if (MatchesNamespacePrefix(ns, root))
              {
                violations.Add($"{relativePath}: declares namespace '{ns}' owned by '{ownerId}'");
              }
            }

            if (isAllowedHardDep)
            {
              continue;
            }

            foreach (Match match in UsingDirectiveRegex.Matches(scrubbed))
            {
              var ns = match.Groups[1].Value;
              if (MatchesNamespacePrefix(ns, root))
              {
                violations.Add($"{relativePath}: imports namespace '{ns}' owned by non-hard dependency '{ownerId}'");
              }
            }

            foreach (Match match in GlobalReferenceRegex.Matches(scrubbed))
            {
              var target = match.Groups[1].Value;
              if (MatchesNamespacePrefix(target, root))
              {
                violations.Add($"{relativePath}: references 'global::{target}' owned by non-hard dependency '{ownerId}'");
              }
            }
          }
        }
      }
    }

    Assert.That(violations, Is.Empty,
      "Package sources must never declare, import, or reference namespaces owned by soft dependencies or undeclared packages:\n" +
      string.Join("\n", violations));
  }

  [Test]
  public void ThunderstoreManifests_DoNotListSoftDependenciesAsHardDependencies()
  {
    var repoRoot = FindRepoRoot();
    var packages = LoadActivePackages(repoRoot);
    var violations = new List<string>();

    foreach (var pkg in packages.Where(p => p.SoftDependsOn.Count > 0 && p.FullManifest != null && File.Exists(p.FullManifest)))
    {
      using var doc = JsonDocument.Parse(File.ReadAllText(pkg.FullManifest!));
      if (!doc.RootElement.TryGetProperty("dependencies", out var deps) || deps.ValueKind != JsonValueKind.Array)
      {
        continue;
      }

      var manifestDeps = deps.EnumerateArray()
        .Select(d => d.GetString())
        .Where(d => !string.IsNullOrWhiteSpace(d))
        .Cast<string>()
        .ToList();

      foreach (var softDepId in pkg.SoftDependsOn)
      {
        var match = manifestDeps.FirstOrDefault(dep =>
          dep.StartsWith(softDepId + "-", StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
          violations.Add($"{Path.GetRelativePath(repoRoot, pkg.FullManifest!)}: lists soft dependency '{softDepId}' as hard Thunderstore dependency '{match}'");
        }
      }
    }

    Assert.That(violations, Is.Empty,
      "Thunderstore manifests must not list soft dependencies as required dependencies:\n" +
      string.Join("\n", violations));
  }

  [Test]
  public void ReflectionLookupsForSoftDependencies_UseNonThrowingResolution()
  {
    var repoRoot = FindRepoRoot();
    var packages = LoadActivePackages(repoRoot);
    var byId = packages.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
    var violations = new List<string>();

    foreach (var pkg in packages.Where(p => p.HasCode && p.SoftDependsOn.Count > 0 && Directory.Exists(p.FullFolder)))
    {
      var softRoots = pkg.SoftDependsOn
        .SelectMany(id =>
        {
          var roots = new List<string>();
          if (PackageOwnedNamespaceRoots.TryGetValue(id, out var mapped))
          {
            roots.AddRange(mapped);
          }

          if (byId.TryGetValue(id, out var target) && !string.IsNullOrWhiteSpace(target.AssemblyName))
          {
            roots.Add(target.AssemblyName!);
          }

          return roots;
        })
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

      foreach (var file in EnumerateSourceFiles(pkg.FullFolder))
      {
        var content = StripCommentsOnly(File.ReadAllText(file));
        var relativePath = Path.GetRelativePath(repoRoot, file);

        foreach (Match match in TypeGetTypeCallRegex.Matches(content))
        {
          var args = match.Groups[1].Value;
          if (!softRoots.Any(root => args.Contains(root, StringComparison.OrdinalIgnoreCase)))
          {
            continue;
          }

          var isNonThrowing = Regex.IsMatch(args, @",\s*(throwOnError\s*:\s*)?false\b");
          if (!isNonThrowing)
          {
            violations.Add($"{relativePath}: Type.GetType({args.Trim()}) must pass throwOnError: false for soft dependencies");
          }
        }
      }
    }

    Assert.That(violations, Is.Empty,
      "Reflective Type.GetType lookups targeting soft dependencies must be non-throwing:\n" +
      string.Join("\n", violations));
  }

  [TestCaseSource(nameof(PackagesWithSoftDependencies))]
  public void PackagesWithSoftDependencies_LoadAndInspectCleanly_WhenSoftDependenciesBlocked(string packageId)
  {
    var repoRoot = FindRepoRoot();
    var packages = LoadActivePackages(repoRoot);
    var byId = packages.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
    var pkg = byId[packageId];
    var dllPath = FindBuiltAssemblyPath(repoRoot, pkg);
    Assert.That(dllPath, Is.Not.Null, $"Could not find compiled DLL for package '{packageId}'.");

    var allowedIds = ComputeAllowedHardDependencyClosure(pkg, byId);
    var blockedAssemblies = packages
      .Where(p => p.HasCode && !string.IsNullOrWhiteSpace(p.AssemblyName) && !allowedIds.Contains(p.Id))
      .Select(p => p.AssemblyName!)
      .ToHashSet(StringComparer.OrdinalIgnoreCase);

    var expectedSoftPluginGuids = pkg.SoftDependsOn
      .Where(id => byId.TryGetValue(id, out var target) && target.HasBepInPlugin)
      .Select(id => byId[id].Guid)
      .ToList();

    var alc = new DenySoftDependenciesLoadContext($"SoftDepIsolation_{pkg.AssemblyName}", blockedAssemblies);
    try
    {
      var isolatedAssembly = alc.LoadFromAssemblyPath(dllPath!);
      Type[] allTypes;
      try
      {
        allTypes = isolatedAssembly.GetTypes();
      }
      catch (ReflectionTypeLoadException ex)
      {
        var details = string.Join("\n", ex.LoaderExceptions.Where(e => e != null).Select(e => e!.Message));
        Assert.Fail($"Failed to inspect types of '{pkg.AssemblyName}' with soft dependencies blocked:\n{details}");
        return;
      }

      Assert.That(allTypes, Is.Not.Empty, $"Expected types in '{pkg.AssemblyName}'.");

      const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
      Type? pluginType = null;
      foreach (var type in allTypes)
      {
        _ = type.BaseType;
        _ = type.GetInterfaces();
        var attrs = type.GetCustomAttributesData();
        if (attrs.Any(a => a.AttributeType.FullName == typeof(BepInPlugin).FullName))
        {
          pluginType = type;
        }

        foreach (var field in type.GetFields(flags))
        {
          InspectTypeReference(
            () => _ = field.FieldType,
            $"{type.FullName}.{field.Name}",
            blockedAssemblies);
          _ = field.GetCustomAttributesData();
        }

        foreach (var prop in type.GetProperties(flags))
        {
          InspectTypeReference(
            () => _ = prop.PropertyType,
            $"{type.FullName}.{prop.Name}",
            blockedAssemblies);
          _ = prop.GetCustomAttributesData();
        }

        foreach (var ctor in type.GetConstructors(flags))
        {
          InspectTypeReference(
            () => _ = ctor.GetParameters().Select(p => p.ParameterType).ToArray(),
            $"{type.FullName}..ctor",
            blockedAssemblies);
        }

        foreach (var method in type.GetMethods(flags))
        {
          InspectTypeReference(
            () =>
            {
              _ = method.ReturnType;
              _ = method.GetParameters().Select(p => p.ParameterType).ToArray();
            },
            $"{type.FullName}.{method.Name}",
            blockedAssemblies);
          _ = method.GetCustomAttributesData();
        }
      }

      Assert.That(pluginType, Is.Not.Null, $"Expected a [BepInPlugin] class in '{pkg.AssemblyName}'.");

      var depAttrs = pluginType!.GetCustomAttributesData()
        .Where(a => a.AttributeType.FullName == typeof(BepInDependency).FullName)
        .Select(a =>
        {
          var guid = a.ConstructorArguments.Count > 0 ? a.ConstructorArguments[0].Value as string : null;
          var flagsVal = a.ConstructorArguments.Count > 1 && a.ConstructorArguments[1].ArgumentType == typeof(BepInDependency.DependencyFlags)
            ? (BepInDependency.DependencyFlags)(int)a.ConstructorArguments[1].Value!
            : BepInDependency.DependencyFlags.HardDependency;
          return (Guid: guid, Flags: flagsVal);
        })
        .Where(entry => !string.IsNullOrEmpty(entry.Guid))
        .ToList();

      foreach (var softGuid in expectedSoftPluginGuids)
      {
        var match = depAttrs.FirstOrDefault(d => string.Equals(d.Guid, softGuid, StringComparison.OrdinalIgnoreCase));
        Assert.That(match.Guid, Is.Not.Null,
          $"{pluginType.FullName} is missing [BepInDependency(\"{softGuid}\", BepInDependency.DependencyFlags.SoftDependency)] matching build/packages.json.");
        Assert.That(match.Flags, Is.EqualTo(BepInDependency.DependencyFlags.SoftDependency),
          $"{pluginType.FullName} must declare '{softGuid}' as SoftDependency, not {match.Flags}.");
      }

      Assert.That(alc.BlockedAttempts, Is.Empty,
        $"'{pkg.AssemblyName}' attempted to load blocked soft/undeclared dependency assembly(ies): {string.Join(", ", alc.BlockedAttempts)}");
    }
    finally
    {
      alc.Unload();
    }
  }

  [Test]
  public async Task VehicleCore_SoftDependencyFallbacks_SucceedWithoutSoftDependencies()
  {
    var previousService = PowerServiceRegistry.Current;
    try
    {
      PowerServiceRegistry.Unregister(previousService);
      Assert.That(PowerServiceRegistry.IsPowerSystemActive, Is.False);
      Assert.That(PowerServiceRegistry.Current, Is.SameAs(FreeEnergyPowerService.Instance));
      Assert.That(PowerServiceRegistry.Current.TryConsumeNetworkEnergy("test-net", 10f), Is.True);
      Assert.That(PowerServiceRegistry.Current.TryReserveNetworkEnergy("test-net", 10f, out var reservation), Is.True);
      Assert.That(reservation, Is.Not.Null);
      PowerServiceRegistry.Current.RefundReservation(reservation);
      Assert.That(PowerParticipantBootstrap.RegisterBuiltInParticipants(), Is.GreaterThan(0));
    }
    finally
    {
      if (!ReferenceEquals(previousService, FreeEnergyPowerService.Instance))
      {
        PowerServiceRegistry.Register(previousService);
      }
    }

    var missingRemoteFetcher = new OptionalRemoteJsonFetcher(() => null);
    Assert.That(missingRemoteFetcher.IsAvailable, Is.False);
    var fetchResult = await missingRemoteFetcher.FetchJsonAsync(
      "https://example.invalid/manifest.json",
      allowTextPlain: true,
      maxByteLength: 1024,
      userAgent: "SoftDepTest/1.0");
    Assert.That(fetchResult.Success, Is.False);
    Assert.That(fetchResult.ErrorMessage, Is.EqualTo(OptionalRemoteJsonFetcher.MissingLibraryMessage));
    var lengthResult = await missingRemoteFetcher.GetContentLengthAsync(
      "https://example.invalid/manifest.json",
      allowTextPlain: true,
      maxByteLength: 1024,
      userAgent: "SoftDepTest/1.0");
    Assert.That(lengthResult, Is.Null);
  }

  private static void InspectTypeReference(
    Action inspect,
    string memberDescription,
    HashSet<string> blockedAssemblies)
  {
    try
    {
      inspect();
    }
    catch (TypeLoadException ex)
      when (!blockedAssemblies.Any(b => ex.Message.Contains(b, StringComparison.OrdinalIgnoreCase)) &&
            ex.Message.Contains("assembly 'PlanBuild,", StringComparison.OrdinalIgnoreCase))
    {
      // Known version skew between libs/PlanBuild.dll (0.18.1.0) and libs/assembly_valheim.dll
      // (missing PlanPiece.GetHoverOffset); unrelated to suite soft dependencies.
      TestContext.WriteLine($"[WARN] Ignoring known PlanBuild libs version-skew TypeLoadException on {memberDescription}: {ex.Message}");
    }
  }

  private sealed class DenySoftDependenciesLoadContext : AssemblyLoadContext
  {
    private readonly HashSet<string> _blockedAssemblyNames;

    public List<string> BlockedAttempts { get; } = new();

    public DenySoftDependenciesLoadContext(string name, HashSet<string> blockedAssemblyNames)
      : base(name, isCollectible: true)
    {
      _blockedAssemblyNames = blockedAssemblyNames;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
      var simpleName = assemblyName.Name;
      if (!string.IsNullOrWhiteSpace(simpleName) && _blockedAssemblyNames.Contains(simpleName))
      {
        BlockedAttempts.Add(simpleName);
        throw new FileNotFoundException(
          $"Soft/undeclared dependency '{simpleName}' is intentionally blocked in '{Name}'.",
          simpleName);
      }

      // Return null to delegate hard dependencies and Unity/BepInEx runtime assemblies to Default ALC.
      return null;
    }
  }

  private sealed record PackageInfo(
    string Id,
    string Guid,
    string Folder,
    string FullFolder,
    string? FullCsproj,
    string? FullManifest,
    string? BundledIn,
    bool HasCode,
    string? AssemblyName,
    bool HasBepInPlugin,
    List<string> DependsOn,
    List<string> SoftDependsOn,
    List<string> CsprojProjectRefs,
    List<string> CsprojAssemblyRefs);
}
