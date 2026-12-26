using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class ModularReadmeMarkdownTests
{
  private const string RawMainPrefix = "https://raw.githubusercontent.com/zolantris/ValheimMods/main/";

  private static readonly string[] LeakedHtmlTokens =
  {
    "<img", "<table", "<thead", "<tbody", "<tr", "<td", "<th",
    "<div", "<details", "<summary", "<strong", "<code", "<a ", "<br"
  };

  private static readonly string[] ModularReadmePaths =
  {
    "src/ValheimVehiclesFull/README.md",
    "src/ValheimRAFT/README.md",
    "src/VehicleCore/README.md",
    "src/PowerSystem/README.md",
    "src/Cannons/README.md",
    "src/VehicleLand/README.md",
    "src/VehicleLogistics/README.md",
    "src/VehicleRails/README.md",
    "src/VehicleTools/README.md",
    "src/VehicleUnderwater/README.md",
    "src/ModUtils/README.md",
    "src/DynamicLocations/README.md"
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

    Assert.Fail("Could not locate repository root containing build/packages.json.");
    return string.Empty;
  }

  private static bool FileExistsExactCase(string repoRoot, string relativeUnixPath, out string fullPath)
  {
    fullPath = repoRoot;
    var segments = relativeUnixPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
    for (var i = 0; i < segments.Length; i++)
    {
      var matches = Directory.GetFileSystemEntries(fullPath, segments[i]);
      var exact = matches.FirstOrDefault(m =>
        string.Equals(Path.GetFileName(m), segments[i], StringComparison.Ordinal));
      if (exact == null)
      {
        fullPath = Path.Combine(fullPath, segments[i]);
        return false;
      }

      fullPath = exact;
    }

    return File.Exists(fullPath);
  }

  [Test]
  public void AllKnownSuiteModulesAndActivePackages_HaveReadmes()
  {
    var repoRoot = FindRepoRoot();

    foreach (var spec in ModDocDiscoveryService.KnownSuiteModules)
    {
      var readme = Path.Combine(repoRoot, spec.RepoFolder.Replace('/', Path.DirectorySeparatorChar), "README.md");
      Assert.That(File.Exists(readme), Is.True, $"Missing README.md for KnownSuiteModule '{spec.AssemblyName}' at {readme}");
    }

    var packagesJson = JObject.Parse(File.ReadAllText(Path.Combine(repoRoot, "build", "packages.json")));
    var packages = packagesJson["packages"] as JArray;
    Assert.That(packages, Is.Not.Null);

    foreach (var pkg in packages!)
    {
      var status = pkg["status"]?.ToString();
      var bundledIn = pkg["bundledIn"]?.ToString();
      if (!string.Equals(status, "active", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(bundledIn))
      {
        continue;
      }

      var folder = pkg["folder"]?.ToString();
      Assert.That(folder, Is.Not.Null.And.Not.Empty, $"Active package '{pkg["id"]}' missing folder.");
      var readme = Path.Combine(repoRoot, folder!.Replace('/', Path.DirectorySeparatorChar), "README.md");
      Assert.That(File.Exists(readme), Is.True, $"Missing README.md for active package '{pkg["id"]}' at {readme}");
    }
  }

  [TestCaseSource(nameof(ModularReadmePaths))]
  public void ModularReadme_ParsesCleanlyWithValidLocalIcons(string relativeReadmePath)
  {
    var repoRoot = FindRepoRoot();
    var absPath = Path.Combine(repoRoot, relativeReadmePath.Replace('/', Path.DirectorySeparatorChar));
    Assert.That(File.Exists(absPath), Is.True, $"README not found: {absPath}");

    var markdown = File.ReadAllText(absPath);
    var blocks = MarkdownDocumentParser.Parse(markdown);
    var renderItems = MarkdownRenderPlanner.Plan(blocks);

    Assert.That(blocks, Is.Not.Empty, $"{relativeReadmePath} produced no parsed blocks.");
    Assert.That(renderItems, Is.Not.Empty, $"{relativeReadmePath} produced no render items.");

    var firstHeading = blocks.FirstOrDefault(b => b.Kind == MarkdownBlockKind.Heading);
    Assert.That(firstHeading, Is.Not.Null, $"{relativeReadmePath} has no heading.");
    Assert.That(firstHeading!.HeadingLevel, Is.EqualTo(1), $"{relativeReadmePath} first heading must be H1.");

    foreach (var block in blocks)
    {
      if (!string.IsNullOrEmpty(block.Text))
      {
        AssertNoLeakedMarkup(relativeReadmePath, block.Text, block.Kind == MarkdownBlockKind.Paragraph);
      }

      foreach (var link in block.Links)
      {
        Assert.That(link.Url.StartsWith("#", StringComparison.Ordinal), Is.False,
          $"{relativeReadmePath} leaked anchor-only link '{link.Url}' into block.Links.");
      }

      if (block.Kind == MarkdownBlockKind.ExternalLink)
      {
        Assert.That(block.Url.StartsWith("#", StringComparison.Ordinal), Is.False,
          $"{relativeReadmePath} emitted anchor-only ExternalLink '{block.Url}'.");
      }

      if (block.Kind == MarkdownBlockKind.Image)
      {
        AssertValidLocalRawImage(repoRoot, relativeReadmePath, block.Url);
      }

      foreach (var cell in block.Cells)
      {
        if (!string.IsNullOrEmpty(cell.Text))
        {
          AssertNoLeakedMarkup(relativeReadmePath, cell.Text, isParagraph: false);
        }

        if (!string.IsNullOrEmpty(cell.ImageUrl))
        {
          AssertValidLocalRawImage(repoRoot, relativeReadmePath, cell.ImageUrl);
        }
      }
    }
  }

  private static bool SkipMethod() => false;

  [Test]
  public void AllModularReadmeMermaidBlocks_ParseLayoutAndRenderInUnity()
  {
    var repoRoot = FindRepoRoot();
    using var unity = new UnityTestHarness().UseModule(new UnityUiHarnessModule());
    var harmony = new Harmony($"com.valheimvehicles.tests.readmemermaid.{Guid.NewGuid():N}");
    try
    {
      var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
      if (sendChildProp != null)
      {
        harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(ModularReadmeMarkdownTests), nameof(SkipMethod)));
      }

      var crossFade = AccessTools.Method(
        typeof(Graphic),
        nameof(Graphic.CrossFadeColor),
        new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
      if (crossFade != null)
      {
        harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(ModularReadmeMarkdownTests), nameof(SkipMethod)));
      }

      var widgets = new VehicleGuiWidgets(fontProvider: () => null);
      var totalDiagrams = 0;

      foreach (var relPath in ModularReadmePaths)
      {
        var absPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
        var blocks = MarkdownDocumentParser.Parse(File.ReadAllText(absPath));
        foreach (var block in blocks)
        {
          if (block.Kind != MarkdownBlockKind.MermaidDiagram) continue;

          totalDiagrams++;
          var graph = MermaidDiagramParser.Parse(block.Text);
          Assert.That(graph.Nodes.Count, Is.GreaterThanOrEqualTo(2), $"{relPath} Mermaid diagram must have >= 2 nodes.");
          Assert.That(graph.Edges.Count, Is.GreaterThanOrEqualTo(1), $"{relPath} Mermaid diagram must have >= 1 edge.");

          var layout = MermaidGraphLayoutCore.BuildLayout(graph);
          Assert.That(float.IsFinite(layout.CanvasWidth) && layout.CanvasWidth > 0f, Is.True, $"{relPath} invalid CanvasWidth.");
          Assert.That(float.IsFinite(layout.CanvasHeight) && layout.CanvasHeight > 0f, Is.True, $"{relPath} invalid CanvasHeight.");
          Assert.That(layout.Nodes.Count, Is.EqualTo(graph.Nodes.Count), $"{relPath} node layout count mismatch.");
          Assert.That(layout.Edges.Count, Is.EqualTo(graph.Edges.Count), $"{relPath} edge layout count mismatch.");

          var root = new GameObject($"ReadmeMermaid_{totalDiagrams}", typeof(RectTransform));
          Assert.That(VehicleGuiMermaidRenderer.TryRender(root.transform, widgets, block.Text), Is.True,
            $"{relPath} Mermaid diagram failed to render in VehicleGuiMermaidRenderer.");
        }
      }

      Assert.That(totalDiagrams, Is.GreaterThanOrEqualTo(6), "Expected Mermaid diagrams in at least 6 modular READMEs.");
    }
    finally
    {
      harmony.UnpatchAll(harmony.Id);
    }
  }

  private static void AssertNoLeakedMarkup(string readmePath, string text, bool isParagraph)
  {
    var lower = text.ToLowerInvariant();
    foreach (var token in LeakedHtmlTokens)
    {
      Assert.That(lower.Contains(token, StringComparison.Ordinal), Is.False,
        $"{readmePath} leaked raw HTML token '{token}' in: {text}");
    }

    Assert.That(text.Contains("&amp;", StringComparison.Ordinal), Is.False, $"{readmePath} leaked '&amp;' in: {text}");
    Assert.That(text.Contains("&lt;", StringComparison.Ordinal), Is.False, $"{readmePath} leaked '&lt;' in: {text}");
    Assert.That(text.Contains("&gt;", StringComparison.Ordinal), Is.False, $"{readmePath} leaked '&gt;' in: {text}");
    Assert.That(text.Contains("][", StringComparison.Ordinal), Is.False, $"{readmePath} leaked reference link '][' in: {text}");

    if (isParagraph)
    {
      Assert.That(text.StartsWith("#### ", StringComparison.Ordinal), Is.False, $"{readmePath} leaked raw heading in: {text}");
      Assert.That(text.Trim(), Is.Not.EqualTo("---"), $"{readmePath} leaked horizontal rule '---'.");
      Assert.That(text.StartsWith("> ", StringComparison.Ordinal), Is.False, $"{readmePath} leaked raw blockquote '> ' in: {text}");
    }
  }

  private static void AssertValidLocalRawImage(string repoRoot, string readmePath, string url)
  {
    if (!url.StartsWith(RawMainPrefix, StringComparison.Ordinal))
    {
      return;
    }

    var relPath = url.Substring(RawMainPrefix.Length);
    var exists = FileExistsExactCase(repoRoot, relPath, out var fullPath);
    Assert.That(exists, Is.True, $"{readmePath} references missing or wrong-case icon: {url}");

    var length = new FileInfo(fullPath).Length;
    Assert.That(MarkdownDocumentParser.CanEmbedImage(length), Is.True,
      $"{readmePath} icon '{relPath}' is {length} bytes (must be > 0 and <= {MarkdownDocumentParser.MaxEmbeddedImageBytes} bytes).");
  }
}
