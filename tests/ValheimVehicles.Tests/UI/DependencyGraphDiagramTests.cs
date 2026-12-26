using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class DependencyGraphDiagramTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness().UseModule(new UnityUiHarnessModule());
    _harmony = new Harmony($"com.valheimvehicles.tests.depdiagram.{Guid.NewGuid():N}");
    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null)
    {
      _harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(DependencyGraphDiagramTests), nameof(SkipMethod)));
    }

    var crossFade = AccessTools.Method(
      typeof(Graphic),
      nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null)
    {
      _harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(DependencyGraphDiagramTests), nameof(SkipMethod)));
    }
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private static bool SkipMethod() => false;

  [Test]
  public void BuildLayout_HandlesNullEmptyAndBlankReports()
  {
    var nullLayout = DependencyGraphLayoutCore.BuildLayout(null);
    Assert.That(nullLayout.Nodes, Is.Empty);
    Assert.That(nullLayout.Edges, Is.Empty);
    Assert.That(nullLayout.CanvasWidth, Is.GreaterThan(0f));
    Assert.That(nullLayout.CanvasHeight, Is.GreaterThan(0f));

    var emptyLayout = DependencyGraphLayoutCore.BuildLayout(Array.Empty<BinaryVersionReport>());
    Assert.That(emptyLayout.Nodes, Is.Empty);

    var blankOnly = new List<BinaryVersionReport>
    {
      null!,
      new() { AssemblyName = "   " }
    };
    var blankLayout = DependencyGraphLayoutCore.BuildLayout(blankOnly);
    Assert.That(blankLayout.Nodes, Is.Empty);
    Assert.That(blankLayout.Edges, Is.Empty);
  }

  [Test]
  public void BuildLayout_PlacesDefaultModSuiteIntoTiersWrapsRowsAndReducesTransitiveEdges()
  {
    var reports = BuildSampleModSuiteReports();

    var reduced = DependencyGraphLayoutCore.BuildLayout(reports);
    Assert.That(reduced.Nodes.Count, Is.EqualTo(reports.Count));
    Assert.That(reduced.CanvasWidth, Is.GreaterThan(200f));
    Assert.That(reduced.CanvasHeight, Is.GreaterThan(200f));

    var byName = reduced.Nodes.ToDictionary(n => n.Report.AssemblyName, StringComparer.OrdinalIgnoreCase);
    Assert.That(byName["Jotunn"].Tier, Is.EqualTo(0));
    Assert.That(byName["Zolantris.ModUtils"].Tier, Is.EqualTo(0));
    Assert.That(byName["ConvexHullLib"].Tier, Is.EqualTo(0));
    Assert.That(byName["ZdoWatcher"].Tier, Is.EqualTo(1));
    Assert.That(byName["DynamicLocations"].Tier, Is.EqualTo(2));
    Assert.That(byName["VehicleCore"].Tier, Is.EqualTo(3));
    Assert.That(byName["ValheimRAFT"].Tier, Is.EqualTo(4));

    // Tier 4 has 7 add-ons -> wrapped across 2 visual rows when MaxNodesPerRow == 4.
    var tier4Rows = reduced.Nodes.Where(n => n.Tier == 4).Select(n => n.VisualRow).Distinct().ToList();
    Assert.That(tier4Rows.Count, Is.EqualTo(2));

    // Higher tiers sit strictly below lower tiers.
    Assert.That(byName["ZdoWatcher"].Y, Is.GreaterThan(byName["Zolantris.ModUtils"].BottomPortY));
    Assert.That(byName["VehicleCore"].Y, Is.GreaterThan(byName["DynamicLocations"].BottomPortY));
    Assert.That(byName["ValheimRAFT"].Y, Is.GreaterThan(byName["VehicleCore"].BottomPortY));

    // Transitive reduction keeps direct spine edges and removes redundant transitive edges.
    Assert.That(reduced.Edges.Any(e => e.FromAssembly == "VehicleCore" && e.ToAssembly == "ValheimRAFT"), Is.True);
    Assert.That(reduced.Edges.Any(e => e.FromAssembly == "Zolantris.ModUtils" && e.ToAssembly == "ZdoWatcher"), Is.True);
    Assert.That(reduced.Edges.Any(e => e.FromAssembly == "ZdoWatcher" && e.ToAssembly == "DynamicLocations"), Is.True);
    Assert.That(reduced.Edges.Any(e => e.FromAssembly == "Zolantris.ModUtils" && e.ToAssembly == "ValheimRAFT"), Is.False);
    Assert.That(reduced.Edges.Any(e => e.FromAssembly == "Zolantris.ModUtils" && e.ToAssembly == "VehicleCore"), Is.False);

    // With ReduceTransitiveEdges = false, direct raw edges are preserved.
    var unreduced = DependencyGraphLayoutCore.BuildLayout(reports, new DependencyGraphLayoutOptions
    {
      ReduceTransitiveEdges = false
    });
    Assert.That(unreduced.Edges.Count, Is.GreaterThan(reduced.Edges.Count));
    Assert.That(unreduced.Edges.Any(e => e.FromAssembly == "Zolantris.ModUtils" && e.ToAssembly == "ValheimRAFT"), Is.True);
  }

  [Test]
  public void BuildLayout_IgnoresDuplicateNodesSelfDepsUnknownDepsAndSurvivesCycles()
  {
    var reports = new List<BinaryVersionReport>
    {
      new()
      {
        AssemblyName = "Alpha",
        TreeDepth = 0,
        Dependencies = new[] { "Alpha", "MissingDep", "Beta", "Beta" }
      },
      new()
      {
        AssemblyName = "Alpha", // duplicate ignored
        TreeDepth = 0
      },
      new()
      {
        AssemblyName = "Beta",
        TreeDepth = 1,
        Dependencies = new[] { "Alpha" }
      },
      new()
      {
        AssemblyName = "Gamma",
        TreeDepth = 2,
        Dependencies = null!
      }
    };

    var layout = DependencyGraphLayoutCore.BuildLayout(reports);
    Assert.That(layout.Nodes.Count, Is.EqualTo(3));
    Assert.That(layout.Edges.Count, Is.EqualTo(2));
  }

  [Test]
  public void CreateEdgeLayout_ComputesExpectedMidpointLengthAndAngle()
  {
    var top = new DependencyGraphNodeLayout
    {
      Report = new BinaryVersionReport { AssemblyName = "Top" },
      X = 100f,
      Y = 0f,
      Width = 100f,
      Height = 50f
    };
    var bottom = new DependencyGraphNodeLayout
    {
      Report = new BinaryVersionReport { AssemblyName = "Bottom" },
      X = 100f,
      Y = 150f,
      Width = 100f,
      Height = 50f
    };

    var downEdge = DependencyGraphLayoutCore.CreateEdgeLayout(top, bottom);
    Assert.That(downEdge.StartX, Is.EqualTo(150f).Within(0.01f));
    Assert.That(downEdge.StartY, Is.EqualTo(50f).Within(0.01f));
    Assert.That(downEdge.EndX, Is.EqualTo(150f).Within(0.01f));
    Assert.That(downEdge.EndY, Is.EqualTo(150f).Within(0.01f));
    Assert.That(downEdge.MidX, Is.EqualTo(150f).Within(0.01f));
    Assert.That(downEdge.MidY, Is.EqualTo(100f).Within(0.01f));
    Assert.That(downEdge.Length, Is.EqualTo(100f).Within(0.01f));
    Assert.That(downEdge.AngleDeg, Is.EqualTo(-90f).Within(0.01f));

    // Degenerate zero-length segment returns 0 angle safely.
    var samePort = new DependencyGraphNodeLayout
    {
      Report = new BinaryVersionReport { AssemblyName = "Same" },
      X = 100f,
      Y = 50f,
      Width = 100f,
      Height = 50f
    };
    var zeroEdge = DependencyGraphLayoutCore.CreateEdgeLayout(top, samePort);
    Assert.That(zeroEdge.Length, Is.EqualTo(0f).Within(0.001f));
    Assert.That(zeroEdge.AngleDeg, Is.EqualTo(0f).Within(0.001f));
  }

  [Test]
  public void ComputeHighlights_SelectsConnectedNodesAndEdgesAndHandlesMissingSelection()
  {
    var layout = DependencyGraphLayoutCore.BuildLayout(BuildSampleModSuiteReports());

    Assert.That(DependencyGraphLayoutCore.ComputeHighlights(null, "VehicleCore").HasSelection, Is.False);
    Assert.That(DependencyGraphLayoutCore.ComputeHighlights(layout, " ").HasSelection, Is.False);
    Assert.That(DependencyGraphLayoutCore.ComputeHighlights(layout, "DoesNotExist").HasSelection, Is.False);

    var highlights = DependencyGraphLayoutCore.ComputeHighlights(layout, "VehicleCore");
    Assert.That(highlights.HasSelection, Is.True);
    Assert.That(highlights.SelectedAssembly, Is.EqualTo("VehicleCore"));
    Assert.That(highlights.HighlightedNodes, Does.Contain("VehicleCore"));
    Assert.That(highlights.HighlightedNodes, Does.Contain("Jotunn"));
    Assert.That(highlights.HighlightedNodes, Does.Contain("ConvexHullLib"));
    Assert.That(highlights.HighlightedNodes, Does.Contain("DynamicLocations"));
    Assert.That(highlights.HighlightedNodes, Does.Contain("ValheimRAFT"));
    Assert.That(highlights.HighlightedNodes, Does.Not.Contain("PowerSystem"));
    Assert.That(highlights.HighlightedEdgeIndices.Count, Is.GreaterThan(0));
  }

  [Test]
  public void Render_CreatesUnityHierarchyNodesEdgesSelectionAndCaption()
  {
    Assert.That(DependencyGraphDiagramView.Render(null, BuildSampleModSuiteReports(), null, null), Is.Null);

    var rootGo = new GameObject("Root", typeof(RectTransform));

    // Empty reports renders empty state without canvas.
    var emptyContainer = DependencyGraphDiagramView.Render(rootGo.transform, Array.Empty<BinaryVersionReport>(), null, null);
    Assert.That(emptyContainer, Is.Not.Null);
    Assert.That(emptyContainer!.transform.Find("DependencyDiagramCanvas"), Is.Null);
    Assert.That(emptyContainer.transform.Find("DiagramCaption"), Is.Not.Null);

    // Full reports with all 4 statuses renders nodes, edges, arrowheads, and clickable selection.
    var reports = BuildSampleModSuiteReports();
    string? clicked = null;
    var container = DependencyGraphDiagramView.Render(
      rootGo.transform,
      reports,
      selectedAssembly: null,
      onSelectNode: name => clicked = name);

    Assert.That(container, Is.Not.Null);
    var canvas = container!.transform.Find("DependencyDiagramCanvas");
    Assert.That(canvas, Is.Not.Null);
    var edgesRoot = canvas!.Find("DiagramEdges");
    var nodesRoot = canvas.Find("DiagramNodes");
    Assert.That(edgesRoot, Is.Not.Null);
    Assert.That(nodesRoot, Is.Not.Null);
    Assert.That(nodesRoot!.childCount, Is.EqualTo(reports.Count));
    Assert.That(edgesRoot!.childCount, Is.GreaterThan(0));

    // Clicking VehicleCore node triggers callback with "VehicleCore".
    var coreNode = nodesRoot.Find("Node_VehicleCore");
    Assert.That(coreNode, Is.Not.Null);
    var coreBtn = coreNode!.GetComponent<Button>();
    Assert.That(coreBtn, Is.Not.Null);
    coreBtn!.onClick.Invoke();
    Assert.That(clicked, Is.EqualTo("VehicleCore"));

    // Legend and break banner are rendered because DynamicLocations is missing in sample reports.
    var legend = container.transform.Find("DiagramLegend");
    Assert.That(legend, Is.Not.Null);
    Assert.That(legend!.GetComponent<Text>().text, Does.Contain(ModTranslations.BinaryUI_DiagramLegendDetected));
    Assert.That(legend.GetComponent<Text>().text, Does.Contain(ModTranslations.BinaryUI_DiagramLegendNotAdded));
    Assert.That(legend.GetComponent<Text>().text, Does.Contain(ModTranslations.BinaryUI_DiagramLegendOutdated));
    Assert.That(legend.GetComponent<Text>().text, Does.Contain(ModTranslations.BinaryUI_DiagramLegendMissing));
    Assert.That(legend.GetComponent<Text>().text, Does.Contain(ModTranslations.BinaryUI_DiagramLegendBroken));

    var breakBanner = container.transform.Find("DiagramBreakBanner");
    Assert.That(breakBanner, Is.Not.Null);
    var breakBannerText = breakBanner!.Find("DiagramBreakBannerText")!.GetComponent<Text>().text;
    Assert.That(breakBannerText, Does.Contain("DynamicLocations"));

    // Render with VehicleCore selected -> caption includes assembly name, deps, and tree break details.
    var selectedContainer = DependencyGraphDiagramView.Render(
      rootGo.transform,
      reports,
      selectedAssembly: "VehicleCore",
      onSelectNode: null);
    var selectedCaption = selectedContainer!.transform.Find("DiagramCaption")!.GetComponent<Text>().text;
    Assert.That(selectedCaption, Does.Contain("VehicleCore"));
    Assert.That(selectedCaption, Does.Contain(ModTranslations.BinaryUI_RequiredDepsLabel));
    Assert.That(selectedCaption, Does.Contain(ModTranslations.BinaryUI_DiagramStatusBroken));
    Assert.That(selectedCaption, Does.Contain("DynamicLocations"));

    // Render with foundation library selected -> caption includes NoDeps label.
    var foundationContainer = DependencyGraphDiagramView.Render(
      rootGo.transform,
      reports,
      selectedAssembly: "Jotunn",
      onSelectNode: null);
    var foundationCaption = foundationContainer!.transform.Find("DiagramCaption")!.GetComponent<Text>().text;
    Assert.That(foundationCaption, Does.Contain("Jotunn"));
    Assert.That(foundationCaption, Does.Contain(ModTranslations.BinaryUI_NoDeps));

    // BuildCaptionText fallback when selection points to a node not in layout.
    var orphanHighlights = new DependencyGraphHighlightSet
    {
      HasSelection = true,
      SelectedAssembly = "GhostMod"
    };
    Assert.That(
      DependencyGraphDiagramView.BuildCaptionText(new DependencyGraphLayout(), orphanHighlights),
      Is.EqualTo(ModTranslations.BinaryUI_DiagramHint));

    // BuildTreeBreakBannerText returns empty when healthy and handles fallback unknown root safely.
    Assert.That(DependencyGraphDiagramView.BuildTreeBreakBannerText(new DependencyGraphLayout()), Is.EqualTo(string.Empty));
    var syntheticBrokenLayout = new DependencyGraphLayout { ImpactedNodeCount = 1 };
    Assert.That(DependencyGraphDiagramView.BuildTreeBreakBannerText(syntheticBrokenLayout), Does.Contain("Unknown"));

    // Status color coverage for all enum variants.
    Assert.That(DependencyGraphDiagramView.GetStatusColor(BinaryVersionStatus.Ok), Is.Not.EqualTo(DependencyGraphDiagramView.GetStatusColor(BinaryVersionStatus.Outdated)));
    Assert.That(DependencyGraphDiagramView.GetStatusColor(BinaryVersionStatus.NotInstalled), Is.Not.EqualTo(DependencyGraphDiagramView.GetStatusColor(BinaryVersionStatus.Missing)));

    // GetNodeStatusBadge fallback when status is Missing without IsBreakRoot.
    var fallbackMissingNode = new DependencyGraphNodeLayout
    {
      Report = new BinaryVersionReport { AssemblyName = "Ghost", Status = BinaryVersionStatus.Missing },
      IsBreakRoot = false
    };
    Assert.That(DependencyGraphDiagramView.GetNodeStatusBadge(fallbackMissingNode), Is.EqualTo(ModTranslations.BinaryUI_DiagramStatusMissing));
  }

  [Test]
  public void BuildLayout_MissingModUtilsFlagsBreakAcrossDependentTreeAndLeavesIndependentRootsHealthy()
  {
    var required = ModBinaryInfoService.GetDefaultRequiredBinaries("7.0.0");
    var detected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
      ["Jotunn"] = "2.30.3",
      // Zolantris.ModUtils intentionally missing -> breaks the tree!
      ["ConvexHullLib"] = "1.0.0",
      ["ZdoWatcher"] = "1.0.0",
      ["DynamicLocations"] = "1.0.1",
      ["VehicleCore"] = "7.0.0",
      ["ValheimRAFT"] = "7.0.0"
    };
    var reports = ModBinaryInfoService.EvaluateBinaries(required, detected);

    var layout = DependencyGraphLayoutCore.BuildLayout(reports);
    Assert.That(layout.HasTreeBreak, Is.True);
    Assert.That(layout.MissingCount, Is.EqualTo(1));
    Assert.That(layout.MissingRootAssemblies, Is.EqualTo(new[] { "Zolantris.ModUtils" }));
    Assert.That(layout.ImpactedNodeCount, Is.GreaterThanOrEqualTo(10));

    var byName = layout.Nodes.ToDictionary(n => n.Report.AssemblyName, StringComparer.OrdinalIgnoreCase);
    Assert.That(byName["Zolantris.ModUtils"].IsBreakRoot, Is.True);
    Assert.That(byName["Zolantris.ModUtils"].IsTreeBroken, Is.True);
    Assert.That(byName["Zolantris.ModUtils"].IsDetected, Is.False);

    Assert.That(byName["ZdoWatcher"].IsTreeBroken, Is.True);
    Assert.That(byName["ZdoWatcher"].MissingUpstreamDependencies, Does.Contain("Zolantris.ModUtils"));
    Assert.That(byName["DynamicLocations"].IsTreeBroken, Is.True);
    Assert.That(byName["VehicleCore"].IsTreeBroken, Is.True);
    Assert.That(byName["ValheimRAFT"].IsTreeBroken, Is.True);
    Assert.That(byName["PowerSystem"].IsTreeBroken, Is.True);

    // Independent roots without a ModUtils dependency remain healthy.
    Assert.That(byName["Jotunn"].IsTreeBroken, Is.False);
    Assert.That(byName["Jotunn"].IsDetected, Is.True);
    Assert.That(byName["ConvexHullLib"].IsTreeBroken, Is.False);
    Assert.That(byName["ConvexHullLib"].IsDetected, Is.True);

    // Edges propagating from the missing root are marked broken.
    Assert.That(layout.Edges.Single(e => e.FromAssembly == "Zolantris.ModUtils" && e.ToAssembly == "ZdoWatcher").IsBroken, Is.True);
    Assert.That(layout.Edges.Single(e => e.FromAssembly == "ZdoWatcher" && e.ToAssembly == "DynamicLocations").IsBroken, Is.True);
    Assert.That(layout.Edges.Single(e => e.FromAssembly == "VehicleCore" && e.ToAssembly == "ValheimRAFT").IsBroken, Is.True);
    Assert.That(layout.Edges.Single(e => e.FromAssembly == "Jotunn" && e.ToAssembly == "VehicleCore").IsBroken, Is.False);
  }

  [Test]
  public void BuildLayout_HealthyTreeDistinguishesActiveFromNotAddedAndHasNoBreak()
  {
    var required = ModBinaryInfoService.GetDefaultRequiredBinaries("7.0.0");
    var detected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
      ["Jotunn"] = "2.30.3",
      ["Zolantris.ModUtils"] = "1.0.0",
      ["ConvexHullLib"] = "1.0.0",
      ["ZdoWatcher"] = "1.0.0",
      ["DynamicLocations"] = "1.0.1",
      ["VehicleCore"] = "7.0.0",
      ["ValheimRAFT"] = "7.0.0"
      // Remaining optional add-ons are not installed.
    };
    var reports = ModBinaryInfoService.EvaluateBinaries(required, detected);

    var layout = DependencyGraphLayoutCore.BuildLayout(reports);
    Assert.That(layout.HasTreeBreak, Is.False);
    Assert.That(layout.DetectedCount, Is.EqualTo(7));
    Assert.That(layout.NotInstalledCount, Is.EqualTo(7));
    Assert.That(layout.MissingCount, Is.EqualTo(0));
    Assert.That(layout.ImpactedNodeCount, Is.EqualTo(0));

    var activeEdge = layout.Edges.Single(e => e.FromAssembly == "VehicleCore" && e.ToAssembly == "ValheimRAFT");
    Assert.That(activeEdge.IsBroken, Is.False);
    Assert.That(activeEdge.IsInactive, Is.False);

    var notAddedEdge = layout.Edges.Single(e => e.FromAssembly == "VehicleCore" && e.ToAssembly == "VehicleLand");
    Assert.That(notAddedEdge.IsBroken, Is.False);
    Assert.That(notAddedEdge.IsInactive, Is.True);

    // Healthy diagram renders without a break banner and clearly labels Active vs Not Added nodes.
    var rootGo = new GameObject("HealthyRoot", typeof(RectTransform));
    var container = DependencyGraphDiagramView.Render(rootGo.transform, reports, null, null);
    Assert.That(container!.transform.Find("DiagramBreakBanner"), Is.Null);
    Assert.That(container.transform.Find("DiagramLegend"), Is.Not.Null);

    var healthyNodes = container.transform.Find("DependencyDiagramCanvas/DiagramNodes")!;
    Assert.That(
      healthyNodes.Find("Node_ValheimRAFT/NodeContent/NodeStatus")!.GetComponent<Text>().text,
      Does.Contain(ModTranslations.BinaryUI_DiagramStatusDetected));
    Assert.That(
      healthyNodes.Find("Node_VehicleLand/NodeContent/NodeStatus")!.GetComponent<Text>().text,
      Does.Contain(ModTranslations.BinaryUI_DiagramStatusNotAdded));
  }

  [Test]
  public void BuildLayout_FlagsBreakWhenInstalledModDependsOnNotInstalledOrMultipleMissingDeps()
  {
    var reports = new List<BinaryVersionReport>
    {
      new()
      {
        AssemblyName = "OptionalBase",
        RequiredVersion = "1.0.0",
        DetectedVersion = "Not Installed",
        Status = BinaryVersionStatus.NotInstalled,
        IsOptional = true,
        TreeDepth = 0
      },
      new()
      {
        AssemblyName = "MissingRequired",
        RequiredVersion = "1.0.0",
        DetectedVersion = "Missing",
        Status = BinaryVersionStatus.Missing,
        IsOptional = false,
        TreeDepth = 0
      },
      new()
      {
        AssemblyName = "InstalledDependent",
        RequiredVersion = "1.0.0",
        DetectedVersion = "1.0.0",
        Status = BinaryVersionStatus.Ok,
        IsOptional = true,
        TreeDepth = 1,
        Dependencies = new[] { "OptionalBase", "MissingRequired", "UnknownExternal", " " }
      }
    };

    var layout = DependencyGraphLayoutCore.BuildLayout(reports);
    Assert.That(layout.HasTreeBreak, Is.True);
    var depNode = layout.Nodes.Single(n => n.Report.AssemblyName == "InstalledDependent");
    Assert.That(depNode.IsTreeBroken, Is.True);
    Assert.That(depNode.MissingUpstreamDependencies, Is.EquivalentTo(new[] { "MissingRequired", "OptionalBase", "UnknownExternal" }));
    Assert.That(layout.Edges.Single(e => e.FromAssembly == "OptionalBase" && e.ToAssembly == "InstalledDependent").IsBroken, Is.True);

    // Rendering a node with >1 missing dependency shows the (+N) summary in NodeStatus.
    var rootGo = new GameObject("MultiBreakRoot", typeof(RectTransform));
    var container = DependencyGraphDiagramView.Render(rootGo.transform, reports, null, null);
    var statusTxt = container!.transform
      .Find("DependencyDiagramCanvas/DiagramNodes/Node_InstalledDependent/NodeContent/NodeStatus")!
      .GetComponent<Text>();
    Assert.That(statusTxt.text, Does.Contain("(+2)"));
  }

  [Test]
  public void Render_OverridesWidgetCreateTextClampingSoNodeLabelsAreNeverBlank()
  {
    var reports = BuildSampleModSuiteReports();
    var rootGo = new GameObject("WidgetFactoryRoot", typeof(RectTransform));

    // Mimics VehicleGuiWidgets.CreateText which forces fontSize = Max(18, fontSize + 2) and Truncate overflow.
    static Text MimicWidgetsCreateText(Transform parent, string value, int fontSize, Color color)
    {
      var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
      go.transform.SetParent(parent, false);
      var txt = go.GetComponent<Text>();
      txt.text = value;
      txt.fontSize = Mathf.Max(18, fontSize + 2);
      txt.resizeTextMinSize = 16;
      txt.verticalOverflow = VerticalWrapMode.Truncate;
      txt.color = color;
      return txt;
    }

    var container = DependencyGraphDiagramView.Render(
      rootGo.transform,
      reports,
      selectedAssembly: null,
      onSelectNode: null,
      createText: MimicWidgetsCreateText);

    var nodesRoot = container!.transform.Find("DependencyDiagramCanvas/DiagramNodes")!;
    for (var i = 0; i < nodesRoot.childCount; i++)
    {
      var nodeTransform = nodesRoot.GetChild(i);
      var title = nodeTransform.Find("NodeContent/NodeTitle")!.GetComponent<Text>();
      var subtitle = nodeTransform.Find("NodeContent/NodeSubtitle")!.GetComponent<Text>();
      var status = nodeTransform.Find("NodeContent/NodeStatus")!.GetComponent<Text>();

      Assert.That(title.text, Is.Not.Empty);
      Assert.That(subtitle.text, Is.Not.Empty);
      Assert.That(status.text, Is.Not.Empty);

      Assert.That(title.fontSize, Is.LessThanOrEqualTo(15));
      Assert.That(subtitle.fontSize, Is.LessThanOrEqualTo(12));
      Assert.That(status.fontSize, Is.LessThanOrEqualTo(12));

      Assert.That(title.resizeTextForBestFit, Is.True);
      Assert.That(title.verticalOverflow, Is.EqualTo(VerticalWrapMode.Overflow));
      Assert.That(subtitle.verticalOverflow, Is.EqualTo(VerticalWrapMode.Overflow));
      Assert.That(status.verticalOverflow, Is.EqualTo(VerticalWrapMode.Overflow));
    }

    var activeNodeStatus = nodesRoot.Find("Node_Jotunn/NodeContent/NodeStatus")!.GetComponent<Text>().text;
    Assert.That(activeNodeStatus, Does.Contain(ModTranslations.BinaryUI_DiagramStatusDetected));

    var notAddedNodeSubtitle = nodesRoot.Find("Node_VehicleLand/NodeContent/NodeSubtitle")!.GetComponent<Text>().text;
    Assert.That(notAddedNodeSubtitle, Does.Contain(ModTranslations.BinaryUI_DiagramLegendNotAdded));
    var notAddedNodeStatus = nodesRoot.Find("Node_VehicleLand/NodeContent/NodeStatus")!.GetComponent<Text>().text;
    Assert.That(notAddedNodeStatus, Does.Contain(ModTranslations.BinaryUI_DiagramStatusBroken));

    var missingNodeStatus = nodesRoot.Find("Node_DynamicLocations/NodeContent/NodeStatus")!.GetComponent<Text>().text;
    Assert.That(missingNodeStatus, Does.Contain(ModTranslations.BinaryUI_DiagramStatusMissing));

    var brokenNodeStatus = nodesRoot.Find("Node_VehicleCore/NodeContent/NodeStatus")!.GetComponent<Text>().text;
    Assert.That(brokenNodeStatus, Does.Contain(ModTranslations.BinaryUI_DiagramStatusBroken));
    Assert.That(brokenNodeStatus, Does.Contain("DynamicLocations"));
  }

  private static List<BinaryVersionReport> BuildSampleModSuiteReports()
  {
    var required = ModBinaryInfoService.GetDefaultRequiredBinaries("7.0.0");
    var detected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
      ["Jotunn"] = "2.30.3",
      ["Zolantris.ModUtils"] = "1.0.0.0",
      ["ConvexHullLib"] = "0.9.0",       // Outdated
      ["ZdoWatcher"] = "1.2.0",
      // DynamicLocations intentionally omitted -> Missing
      ["VehicleCore"] = "7.0.0",
      ["ValheimRAFT"] = "7.0.0",
      ["PowerSystem"] = "7.0.0"
      // Remaining optional add-ons omitted -> NotInstalled
    };
    return ModBinaryInfoService.EvaluateBinaries(required, detected);
  }
}
