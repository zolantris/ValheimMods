using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace ValheimVehicles.Tests.Shared;

/// <summary>
/// Enforces Unity C# 9.0 compatibility (-langversion:9.0) across all Unity-compiled C# source files
/// under src/ValheimRAFT.Unity/Assets/, src/ModUtils/, and src/Eldritch.Core/.
/// Mod .csproj projects compile with LangVersion 12, so without these tests C# 10+ constructs
/// (such as file-scoped namespaces `namespace Foo;`) pass `dotnet test` but fail Unity compilation.
/// </summary>
[TestFixture]
public class UnityCSharp9CompatibilityTests
{
  private static readonly Regex FileScopedNamespaceRegex =
    new(@"\bnamespace\s+[A-Za-z_@][A-Za-z0-9_@.]*\s*;", RegexOptions.Compiled);

  private static readonly Regex GlobalUsingRegex =
    new(@"^\s*global\s+using\b", RegexOptions.Compiled | RegexOptions.Multiline);

  private static readonly Regex RecordStructRegex =
    new(@"\brecord\s+struct\b", RegexOptions.Compiled);

  private static readonly Regex FileTypeModifierRegex =
    new(
      @"^\s*file\s+(?:(?:sealed|static|abstract|partial|readonly|ref|unsafe)\s+)*(?:class|struct|interface|enum|record|delegate)\b",
      RegexOptions.Compiled | RegexOptions.Multiline);

  private static readonly Regex RequiredMemberModifierRegex =
    new(
      @"^\s*(?:(?:public|internal|private|protected|virtual|override|new|sealed|unsafe|readonly)\s+)+required\b",
      RegexOptions.Compiled | RegexOptions.Multiline);

  private static readonly Regex EmptyCollectionExprRegex =
    new(@"(?:=>|(?<![=!<>])=|\breturn)\s*\[\s*\]\s*(?=[;,)])", RegexOptions.Compiled);

  private static readonly Regex CscLangVersionErrorRegex =
    new(
      @"error\s+CS(?:8370|8400|8652|8773|8904|8936|8957|9058)\b|is not available in C# 9\.0|Please use language version",
      RegexOptions.Compiled | RegexOptions.IgnoreCase);

  private static string FindRepoRoot()
  {
    var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
    while (dir != null)
    {
      if (File.Exists(Path.Combine(dir.FullName, "ValheimMods.sln")))
      {
        return dir.FullName;
      }

      dir = dir.Parent;
    }

    Assert.Fail("Could not locate ValheimMods.sln.");
    return string.Empty;
  }

  private static List<string> EnumerateUnityCSharpFiles(string repoRoot)
  {
    var roots = new[]
    {
      Path.Combine(repoRoot, "src", "ValheimRAFT.Unity", "Assets"),
      Path.Combine(repoRoot, "src", "ModUtils"),
      Path.Combine(repoRoot, "src", "Eldritch.Core"),
    };

    var excludedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
      "obj",
      "bin",
      "Library",
      "Temp",
      "Logs",
      "UserSettings",
      "Generated",
    };

    var results = new List<string>();
    foreach (var root in roots)
    {
      if (!Directory.Exists(root)) continue;
      CollectCsFiles(root, excludedDirs, results);
    }

    results.Sort(StringComparer.OrdinalIgnoreCase);
    return results;
  }

  private static void CollectCsFiles(
    string dir,
    HashSet<string> excludedDirs,
    List<string> results)
  {
    foreach (var file in Directory.GetFiles(dir, "*.cs"))
    {
      results.Add(file);
    }

    foreach (var subDir in Directory.GetDirectories(dir))
    {
      var name = Path.GetFileName(subDir);
      if (excludedDirs.Contains(name)) continue;
      CollectCsFiles(subDir, excludedDirs, results);
    }
  }

  private static int GetLineNumberAt(string text, int index)
  {
    var line = 1;
    for (var i = 0; i < index && i < text.Length; i++)
    {
      if (text[i] == '\n') line++;
    }

    return line;
  }

  private static string SanitizeCSharpSource(
    string source,
    string relativePath,
    List<string> violations)
  {
    if (source.Length > 0 && source[0] == '\uFEFF')
    {
      source = " " + source.Substring(1);
    }

    var sb = new StringBuilder(source.Length);
    var n = source.Length;
    var i = 0;
    var line = 1;

    while (i < n)
    {
      var ch = source[i];
      var next = i + 1 < n ? source[i + 1] : '\0';

      // Line comment
      if (ch == '/' && next == '/')
      {
        sb.Append("  ");
        i += 2;
        while (i < n && source[i] != '\n')
        {
          sb.Append(source[i] == '\r' ? '\r' : ' ');
          i++;
        }

        continue;
      }

      // Block comment
      if (ch == '/' && next == '*')
      {
        sb.Append("  ");
        i += 2;
        while (i < n)
        {
          if (source[i] == '*' && i + 1 < n && source[i + 1] == '/')
          {
            sb.Append("  ");
            i += 2;
            break;
          }

          if (source[i] == '\n')
          {
            line++;
            sb.Append('\n');
          }
          else
          {
            sb.Append(source[i] == '\r' ? '\r' : ' ');
          }

          i++;
        }

        continue;
      }

      // Verbatim string literal: @"...", $@"...", @$"..."
      var isVerbatim =
        (ch == '@' && next == '"') ||
        (ch == '$' && next == '@' && i + 2 < n && source[i + 2] == '"') ||
        (ch == '@' && next == '$' && i + 2 < n && source[i + 2] == '"');
      if (isVerbatim)
      {
        var prefixLen = ch == '@' && next == '"' ? 2 : 3;
        sb.Append(' ', prefixLen - 1);
        sb.Append('"');
        i += prefixLen;
        while (i < n)
        {
          if (source[i] == '"')
          {
            if (i + 1 < n && source[i + 1] == '"')
            {
              sb.Append("  ");
              i += 2;
              continue;
            }

            sb.Append('"');
            i++;
            break;
          }

          if (source[i] == '\n')
          {
            line++;
            sb.Append('\n');
          }
          else
          {
            sb.Append(source[i] == '\r' ? '\r' : ' ');
          }

          i++;
        }

        continue;
      }

      // Raw string literal (C# 11+): """...""" or $"""..."""
      var rawQuoteStart = -1;
      if (ch == '"' && next == '"' && i + 2 < n && source[i + 2] == '"')
      {
        rawQuoteStart = i;
      }
      else if (ch == '$')
      {
        var k = i;
        while (k < n && source[k] == '$') k++;
        if (k + 2 < n && source[k] == '"' && source[k + 1] == '"' && source[k + 2] == '"')
        {
          rawQuoteStart = k;
        }
      }

      if (rawQuoteStart >= 0)
      {
        violations.Add(
          $"{relativePath}:{line} -> Raw string literal ('\"\"\"') is C# 11+ and breaks Unity (-langversion:9.0).");
        while (i < rawQuoteStart)
        {
          sb.Append(' ');
          i++;
        }

        var quoteCount = 0;
        while (i < n && source[i] == '"')
        {
          sb.Append(' ');
          quoteCount++;
          i++;
        }

        while (i < n)
        {
          if (source[i] == '"')
          {
            var run = 0;
            while (i + run < n && source[i + run] == '"') run++;
            sb.Append(' ', run);
            i += run;
            if (run >= quoteCount) break;
            continue;
          }

          if (source[i] == '\n')
          {
            line++;
            sb.Append('\n');
          }
          else
          {
            sb.Append(source[i] == '\r' ? '\r' : ' ');
          }

          i++;
        }

        continue;
      }

      // Regular or interpolated string literal
      if (ch == '"' || (ch == '$' && next == '"'))
      {
        if (ch == '$')
        {
          sb.Append(' ');
          i++;
        }

        sb.Append('"');
        i++;
        while (i < n)
        {
          if (source[i] == '\\' && i + 1 < n)
          {
            if (source[i + 1] == '\n')
            {
              line++;
              sb.Append(" \n");
            }
            else
            {
              sb.Append("  ");
            }

            i += 2;
            continue;
          }

          if (source[i] == '"')
          {
            sb.Append('"');
            i++;
            break;
          }

          if (source[i] == '\n')
          {
            line++;
            sb.Append('\n');
            i++;
            break;
          }

          sb.Append(source[i] == '\r' ? '\r' : ' ');
          i++;
        }

        continue;
      }

      // Char literal
      if (ch == '\'')
      {
        sb.Append('\'');
        i++;
        while (i < n)
        {
          if (source[i] == '\\' && i + 1 < n)
          {
            sb.Append("  ");
            i += 2;
            continue;
          }

          if (source[i] == '\'')
          {
            sb.Append('\'');
            i++;
            break;
          }

          if (source[i] == '\n')
          {
            line++;
            sb.Append('\n');
            i++;
            break;
          }

          sb.Append(' ');
          i++;
        }

        continue;
      }

      if (ch == '\n') line++;
      sb.Append(ch);
      i++;
    }

    return sb.ToString();
  }

  private static List<string> FindStaticCSharp9Violations(string source, string relativePath)
  {
    var violations = new List<string>();
    if (string.IsNullOrEmpty(source)) return violations;

    var sanitized = SanitizeCSharpSource(source, relativePath, violations);

    foreach (Match m in FileScopedNamespaceRegex.Matches(sanitized))
    {
      var ln = GetLineNumberAt(sanitized, m.Index);
      violations.Add(
        $"{relativePath}:{ln} -> File-scoped namespace ('{Regex.Replace(m.Value, @"\s+", " ").Trim()}') is C# 10+ and breaks Unity (-langversion:9.0). Use block-scoped 'namespace ... {{ ... }}'.");
    }

    foreach (Match m in GlobalUsingRegex.Matches(sanitized))
    {
      var ln = GetLineNumberAt(sanitized, m.Index);
      violations.Add(
        $"{relativePath}:{ln} -> 'global using' directive is C# 10+ and breaks Unity (-langversion:9.0).");
    }

    foreach (Match m in RecordStructRegex.Matches(sanitized))
    {
      var ln = GetLineNumberAt(sanitized, m.Index);
      violations.Add(
        $"{relativePath}:{ln} -> 'record struct' is C# 10+ and breaks Unity (-langversion:9.0).");
    }

    foreach (Match m in FileTypeModifierRegex.Matches(sanitized))
    {
      var ln = GetLineNumberAt(sanitized, m.Index);
      violations.Add(
        $"{relativePath}:{ln} -> 'file'-scoped type modifier is C# 11+ and breaks Unity (-langversion:9.0).");
    }

    foreach (Match m in RequiredMemberModifierRegex.Matches(sanitized))
    {
      var ln = GetLineNumberAt(sanitized, m.Index);
      violations.Add(
        $"{relativePath}:{ln} -> 'required' member modifier is C# 11+ and breaks Unity (-langversion:9.0).");
    }

    foreach (Match m in EmptyCollectionExprRegex.Matches(sanitized))
    {
      var ln = GetLineNumberAt(sanitized, m.Index);
      violations.Add(
        $"{relativePath}:{ln} -> Collection expression ('[]') is C# 12+ and breaks Unity (-langversion:9.0).");
    }

    return violations;
  }

  private static (string DotnetExe, string CscDll, List<string> NetStandardRefs) LocateCscToolchain()
  {
    var candidateRoots = new List<string>();
    var dotnetRootEnv = Environment.GetEnvironmentVariable("DOTNET_ROOT");
    if (!string.IsNullOrWhiteSpace(dotnetRootEnv))
    {
      candidateRoots.Add(dotnetRootEnv);
    }

    var currentExe = Process.GetCurrentProcess().MainModule?.FileName;
    if (!string.IsNullOrWhiteSpace(currentExe) &&
        Path.GetFileNameWithoutExtension(currentExe)
          .Equals("dotnet", StringComparison.OrdinalIgnoreCase))
    {
      var dir = Path.GetDirectoryName(currentExe);
      if (!string.IsNullOrWhiteSpace(dir)) candidateRoots.Add(dir);
    }

    var programFilesDotnet = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
      "dotnet");
    candidateRoots.Add(programFilesDotnet);
    candidateRoots.Add("/usr/share/dotnet");
    candidateRoots.Add("/usr/local/share/dotnet");

    foreach (var root in candidateRoots.Distinct(StringComparer.OrdinalIgnoreCase))
    {
      if (!Directory.Exists(root)) continue;
      var sdkDir = Path.Combine(root, "sdk");
      if (!Directory.Exists(sdkDir)) continue;

      var cscDll = Directory.GetDirectories(sdkDir)
        .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
        .Select(d => Path.Combine(d, "Roslyn", "bincore", "csc.dll"))
        .FirstOrDefault(File.Exists);

      if (cscDll == null) continue;

      var exeName = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
      var dotnetExe = Path.Combine(root, exeName);
      if (!File.Exists(dotnetExe)) dotnetExe = "dotnet";

      var refs = new List<string>();
      var refPackRoot = Path.Combine(root, "packs", "NETStandard.Library.Ref");
      if (Directory.Exists(refPackRoot))
      {
        var refDir = Directory.GetDirectories(refPackRoot)
          .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
          .Select(d => Path.Combine(d, "ref", "netstandard2.1"))
          .FirstOrDefault(Directory.Exists);
        if (refDir != null)
        {
          refs.AddRange(Directory.GetFiles(refDir, "*.dll"));
        }
      }

      return (dotnetExe, cscDll, refs);
    }

    Assert.Fail("Could not locate .NET SDK Roslyn csc.dll to validate C# 9.0 syntax.");
    return (string.Empty, string.Empty, new List<string>());
  }

  private static List<string> RunCscLangVersion9Check(
    IReadOnlyList<string> filePaths,
    string defines)
  {
    var (dotnetExe, cscDll, netStandardRefs) = LocateCscToolchain();
    var rspPath = Path.Combine(
      Path.GetTempPath(),
      $"unity-cs9-check-{Guid.NewGuid():N}.rsp");

    try
    {
      var rspLines = new List<string>
      {
        "-langversion:9.0",
        "-t:library",
        "-nologo",
        "-nowarn:8632",
        "-unsafe",
      };
      if (!string.IsNullOrWhiteSpace(defines))
      {
        rspLines.Add($"-define:{defines}");
      }

      foreach (var r in netStandardRefs)
      {
        rspLines.Add($"-r:\"{r}\"");
      }

      foreach (var file in filePaths)
      {
        rspLines.Add($"\"{file}\"");
      }

      File.WriteAllLines(rspPath, rspLines, Encoding.UTF8);

      var psi = new ProcessStartInfo
      {
        FileName = dotnetExe,
        Arguments = $"\"{cscDll}\" \"@{rspPath}\"",
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
      };

      using var proc = Process.Start(psi);
      Assert.That(proc, Is.Not.Null, "Failed to start dotnet csc.dll process.");

      var stdOutTask = proc!.StandardOutput.ReadToEndAsync();
      var stdErrTask = proc.StandardError.ReadToEndAsync();
      proc.WaitForExit();

      var combined = stdOutTask.GetAwaiter().GetResult() + "\n" + stdErrTask.GetAwaiter().GetResult();
      var langErrors = combined
        .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
        .Where(line => CscLangVersionErrorRegex.IsMatch(line))
        .ToList();

      return langErrors;
    }
    finally
    {
      if (File.Exists(rspPath))
      {
        File.Delete(rspPath);
      }
    }
  }

  [Test]
  public void StaticScanner_RejectsFileScopedNamespaceAndCSharp10Plus_AndAllowsValidCSharp9()
  {
    const string validCs9 = "\uFEFFusing System;\n" +
                            "// namespace Comment.Ignored;\n" +
                            "/* namespace BlockComment.Ignored; */\n" +
                            "namespace ValheimVehicles.SharedScripts.Test\n" +
                            "{\n" +
                            "  public class Ok\n" +
                            "  {\n" +
                            "    private const string S = \"namespace String.Ignored;\";\n" +
                            "    private const string V = @\"namespace Verbatim.Ignored; \"\"q\"\"\";\n" +
                            "    private const string Q = @\"\"\"\";\n" +
                            "    public bool Check(bool required) => required;\n" +
                            "  }\n" +
                            "}\n";

    Assert.That(FindStaticCSharp9Violations(validCs9, "Good.cs"), Is.Empty);

    const string fileScoped = "using UnityEngine;\nnamespace ValheimVehicles.SharedScripts.Bad;\npublic class Bad {}\n";
    var nsViolations = FindStaticCSharp9Violations(fileScoped, "Bad.cs");
    Assert.That(nsViolations, Has.Count.EqualTo(1));
    Assert.That(nsViolations[0], Does.Contain("Bad.cs:2"));
    Assert.That(nsViolations[0], Does.Contain("File-scoped namespace"));

    const string modern = "global using System;\n" +
                          "namespace Demo\n" +
                          "{\n" +
                          "  public record struct S(int X);\n" +
                          "  file class F {}\n" +
                          "  public class C\n" +
                          "  {\n" +
                          "    public required int R { get; set; }\n" +
                          "    public string Raw => \"\"\"hello\"\"\";\n" +
                          "    public int[] Empty() => [];\n" +
                          "  }\n" +
                          "}\n";

    var modernViolations = FindStaticCSharp9Violations(modern, "Modern.cs");
    Assert.That(modernViolations.Any(v => v.Contains("global using")), Is.True);
    Assert.That(modernViolations.Any(v => v.Contains("record struct")), Is.True);
    Assert.That(modernViolations.Any(v => v.Contains("'file'-scoped")), Is.True);
    Assert.That(modernViolations.Any(v => v.Contains("'required' member")), Is.True);
    Assert.That(modernViolations.Any(v => v.Contains("Raw string literal")), Is.True);
    Assert.That(modernViolations.Any(v => v.Contains("Collection expression")), Is.True);
  }

  [Test]
  public void CscLangVersion9Check_RejectsSyntheticFileScopedNamespaceFile()
  {
    var tmpFile = Path.Combine(
      Path.GetTempPath(),
      $"unity-cs9-selftest-{Guid.NewGuid():N}.cs");
    try
    {
      File.WriteAllText(
        tmpFile,
        "namespace ValheimVehicles.SharedScripts.SelfTest;\npublic class Bad {}\n",
        Encoding.UTF8);

      var errors = RunCscLangVersion9Check(new[] { tmpFile }, string.Empty);
      Assert.That(errors, Is.Not.Empty, "Expected Roslyn csc -langversion:9.0 to reject file-scoped namespace.");
      Assert.That(errors.Any(e => e.Contains("CS8773") && e.Contains("file-scoped namespace")), Is.True);
    }
    finally
    {
      if (File.Exists(tmpFile))
      {
        File.Delete(tmpFile);
      }
    }
  }

  [Test]
  public void AllUnityCSharpFiles_MustUseBlockScopedNamespacesAndValidCSharp9Syntax()
  {
    var repoRoot = FindRepoRoot();
    var files = EnumerateUnityCSharpFiles(repoRoot);
    Assert.That(files, Is.Not.Empty, "Expected Unity C# files under src/ValheimRAFT.Unity/Assets.");

    var staticViolations = new List<string>();
    foreach (var fullPath in files)
    {
      var rel = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
      var src = File.ReadAllText(fullPath, Encoding.UTF8);
      staticViolations.AddRange(FindStaticCSharp9Violations(src, rel));
    }

    Assert.That(
      staticViolations,
      Is.Empty,
      "Found C# 10+ syntax (e.g., file-scoped namespaces) in Unity-compiled files:\n" +
      string.Join("\n", staticViolations));
  }

  [Test]
  public void AllUnityCSharpFiles_PassRoslynCSharp9LanguageVersionCheck()
  {
    var repoRoot = FindRepoRoot();
    var excludedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
      "obj",
      "bin",
      "Library",
      "Temp",
      "Logs",
      "UserSettings",
      "Generated",
    };

    var rootGroups = new[]
    {
      ("src/ValheimRAFT.Unity/Assets", Path.Combine(repoRoot, "src", "ValheimRAFT.Unity", "Assets")),
      ("src/ModUtils", Path.Combine(repoRoot, "src", "ModUtils")),
      ("src/Eldritch.Core", Path.Combine(repoRoot, "src", "Eldritch.Core")),
    };

    var defineSets = new[]
    {
      "UNITY_EDITOR;UNITY_6000_0_OR_NEWER;UNITY_2021_2_OR_NEWER;UNITY_2018_2_OR_NEWER;DEBUG",
      "VALHEIM;DEBUG",
    };

    var allErrors = new List<string>();
    var totalFilesChecked = 0;

    foreach (var (label, rootPath) in rootGroups)
    {
      if (!Directory.Exists(rootPath)) continue;
      var files = new List<string>();
      CollectCsFiles(rootPath, excludedDirs, files);
      if (files.Count == 0) continue;
      totalFilesChecked += files.Count;

      foreach (var defines in defineSets)
      {
        var errors = RunCscLangVersion9Check(files, defines);
        foreach (var err in errors)
        {
          allErrors.Add($"[{label} | {defines}] {err}");
        }
      }
    }

    Assert.That(totalFilesChecked, Is.GreaterThan(0), "Expected Unity C# files to validate.");
    Assert.That(
      allErrors,
      Is.Empty,
      "Unity compiles with -langversion:9.0; fix the following C# 10+ syntax errors:\n" +
      string.Join("\n", allErrors));
  }
}
