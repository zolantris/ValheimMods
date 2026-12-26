using System;
using System.Collections.Generic;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleGuiMermaidTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness().UseModule(new UnityUiHarnessModule());
    _harmony = new Harmony($"com.valheimvehicles.tests.mermaid.{Guid.NewGuid():N}");

    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null)
    {
      _harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(VehicleGuiMermaidTests), nameof(SkipMethod)));
    }

    var crossFade = AccessTools.Method(
      typeof(Graphic),
      nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null)
    {
      _harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(VehicleGuiMermaidTests), nameof(SkipMethod)));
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
  public void MermaidDiagramParser_ParsesDirectionsShapesEdgesLabelsAndIgnoresDirectives()
  {
    Assert.That(MermaidDiagramParser.Parse(null).Nodes, Is.Empty);
    Assert.That(MermaidDiagramParser.Parse("   ").Nodes, Is.Empty);

    // Unsupported diagram types fall back to empty graph.
    Assert.That(MermaidDiagramParser.Parse("sequenceDiagram\nA->>B: hi").Nodes, Is.Empty);
    Assert.That(MermaidDiagramParser.Parse("pie title Test\n\"A\": 50").Nodes, Is.Empty);
    Assert.That(MermaidDiagramParser.Parse("classDiagram\nclass Foo").Nodes, Is.Empty);
    Assert.That(MermaidDiagramParser.Parse("stateDiagram-v2\n[*] --> Active").Nodes, Is.Empty);

    // Header direction variants.
    Assert.That(MermaidDiagramParser.Parse("graph LR\nA --> B").Direction, Is.EqualTo(MermaidDiagramDirection.LeftRight));
    Assert.That(MermaidDiagramParser.Parse("flowchart RL\nA --> B").Direction, Is.EqualTo(MermaidDiagramDirection.RightLeft));
    Assert.That(MermaidDiagramParser.Parse("flowchart BT\nA --> B").Direction, Is.EqualTo(MermaidDiagramDirection.BottomTop));
    Assert.That(MermaidDiagramParser.Parse("flowchart TB\nA --> B").Direction, Is.EqualTo(MermaidDiagramDirection.TopDown));
    // Missing header defaults to TopDown.
    var headerless = MermaidDiagramParser.Parse("A --> B");
    Assert.That(headerless.Direction, Is.EqualTo(MermaidDiagramDirection.TopDown));
    Assert.That(headerless.Nodes.Count, Is.EqualTo(2));
    Assert.That(headerless.Edges.Count, Is.EqualTo(1));

    var source = string.Join("\n", new[]
    {
      "%% Comment line",
      "flowchart TD",
      ";",
      "subgraph Core",
      "  A[\"Alpha\\n&amp; One\"];",
      "  B([\"Stadium (B)\"])",
      "  C((Circle))",
      "  D{Decision<br/>Node}",
      "  E{{Hexagon}}",
      "  F(Rounded)",
      "  G[Plain]",
      "end",
      "classDef foo fill:#333",
      "class A foo",
      "style B stroke:#fff",
      "linkStyle 0 stroke:#00f",
      "click A \"https://example.com\"",
      "H --> I --> J",
      "H[\"Hero &lt;H&gt;\"]",
      "A -->|pipe| B",
      "B -- infix --> C",
      "C -. optional .-> D",
      "D -.->|dashed| E",
      "E ==>|thick| F",
      "F == thickInfix ==> G",
      "G --- H",
      "I -.-|dashUndir| J",
      "A-->B",
      "A ==> B",
      "---",
      "A --> [broken",
      "A -- noEnd"
    });

    var graph = MermaidDiagramParser.Parse(source);
    Assert.That(graph.Direction, Is.EqualTo(MermaidDiagramDirection.TopDown));
    Assert.That(graph.HasDashedEdges, Is.True);
    Assert.That(graph.Nodes.Count, Is.EqualTo(10));

    var byId = new Dictionary<string, MermaidDiagramNode>(StringComparer.OrdinalIgnoreCase);
    foreach (var node in graph.Nodes) byId[node.Id] = node;

    Assert.That(byId["A"].Label, Is.EqualTo("Alpha\n& One"));
    Assert.That(byId["B"].Label, Is.EqualTo("Stadium (B)"));
    Assert.That(byId["C"].Label, Is.EqualTo("Circle"));
    Assert.That(byId["D"].Label, Is.EqualTo("Decision\nNode"));
    Assert.That(byId["E"].Label, Is.EqualTo("Hexagon"));
    Assert.That(byId["F"].Label, Is.EqualTo("Rounded"));
    Assert.That(byId["G"].Label, Is.EqualTo("Plain"));
    // Explicit declaration later overrides bare ID placeholder.
    Assert.That(byId["H"].Label, Is.EqualTo("Hero <H>"));
    Assert.That(byId["I"].Label, Is.EqualTo("I"));
    Assert.That(byId["J"].Label, Is.EqualTo("J"));

    Assert.That(graph.Edges.Exists(e => e.FromId == "A" && e.ToId == "B" && e.Label == "pipe" && !e.IsDashed && e.HasArrow), Is.True);
    Assert.That(graph.Edges.Exists(e => e.FromId == "B" && e.ToId == "C" && e.Label == "infix" && !e.IsDashed && e.HasArrow), Is.True);
    Assert.That(graph.Edges.Exists(e => e.FromId == "C" && e.ToId == "D" && e.Label == "optional" && e.IsDashed && e.HasArrow), Is.True);
    Assert.That(graph.Edges.Exists(e => e.FromId == "D" && e.ToId == "E" && e.Label == "dashed" && e.IsDashed && e.HasArrow), Is.True);
    Assert.That(graph.Edges.Exists(e => e.FromId == "E" && e.ToId == "F" && e.Label == "thick" && !e.IsDashed && e.HasArrow), Is.True);
    Assert.That(graph.Edges.Exists(e => e.FromId == "F" && e.ToId == "G" && e.Label == "thickInfix" && !e.IsDashed && e.HasArrow), Is.True);
    Assert.That(graph.Edges.Exists(e => e.FromId == "G" && e.ToId == "H" && !e.IsDashed && !e.HasArrow), Is.True);
    Assert.That(graph.Edges.Exists(e => e.FromId == "I" && e.ToId == "J" && e.Label == "dashUndir" && e.IsDashed && !e.HasArrow), Is.True);

    var noDashed = MermaidDiagramParser.Parse("flowchart TD\nA --> B");
    Assert.That(noDashed.HasDashedEdges, Is.False);
  }

  [Test]
  public void MermaidGraphLayoutCore_LaysOutAllDirectionsWrapsHandlesCyclesAndMultiLineNodes()
  {
    var emptyNull = MermaidGraphLayoutCore.BuildLayout(null);
    Assert.That(emptyNull.Nodes, Is.Empty);
    Assert.That(emptyNull.CanvasWidth, Is.GreaterThan(0f));

    var emptyGraph = MermaidGraphLayoutCore.BuildLayout(new MermaidDiagramGraph());
    Assert.That(emptyGraph.Nodes, Is.Empty);

    // TD with wrapping (> 4 nodes in one layer) and multi-line label.
    var tdGraph = MermaidDiagramParser.Parse(string.Join("\n", new[]
    {
      "flowchart TD",
      "Root[\"Line 1\\nLine 2\"] --> N1",
      "Root --> N2",
      "Root --> N3",
      "Root --> N4",
      "Root --> N5",
      "Root --> Root"
    }));
    var tdLayout = MermaidGraphLayoutCore.BuildLayout(tdGraph);
    Assert.That(tdLayout.Nodes.Count, Is.EqualTo(6));
    Assert.That(tdLayout.Nodes[0].Height, Is.GreaterThan(56f));
    Assert.That(tdLayout.CanvasHeight, Is.GreaterThan(tdLayout.Nodes[0].BottomPortY));
    Assert.That(tdLayout.Edges.Count, Is.EqualTo(6));

    // BT reverses layers so Root sits below N1.
    tdGraph.Direction = MermaidDiagramDirection.BottomTop;
    var btLayout = MermaidGraphLayoutCore.BuildLayout(tdGraph);
    var btRoot = btLayout.Nodes.Find(n => n.Node.Id == "Root")!;
    var btN1 = btLayout.Nodes.Find(n => n.Node.Id == "N1")!;
    Assert.That(btRoot.Y, Is.GreaterThan(btN1.Y));

    // LR places A to the left of B, wrapping wide column.
    var lrGraph = MermaidDiagramParser.Parse(string.Join("\n", new[]
    {
      "flowchart LR",
      "A --> B1",
      "A --> B2",
      "A --> B3",
      "A --> B4",
      "A --> B5"
    }));
    var lrLayout = MermaidGraphLayoutCore.BuildLayout(lrGraph);
    var lrA = lrLayout.Nodes.Find(n => n.Node.Id == "A")!;
    var lrB1 = lrLayout.Nodes.Find(n => n.Node.Id == "B1")!;
    Assert.That(lrA.X, Is.LessThan(lrB1.X));

    // RL reverses columns so A sits to the right of B1.
    lrGraph.Direction = MermaidDiagramDirection.RightLeft;
    var rlLayout = MermaidGraphLayoutCore.BuildLayout(lrGraph);
    var rlA = rlLayout.Nodes.Find(n => n.Node.Id == "A")!;
    var rlB1 = rlLayout.Nodes.Find(n => n.Node.Id == "B1")!;
    Assert.That(rlA.X, Is.GreaterThan(rlB1.X));

    // Cycle fallback does not loop infinitely and keeps edges connected.
    var cycleGraph = MermaidDiagramParser.Parse("flowchart TD\nA --> B\nB --> A\nA --> C");
    var cycleLayout = MermaidGraphLayoutCore.BuildLayout(cycleGraph);
    Assert.That(cycleLayout.Nodes.Count, Is.EqualTo(3));
    Assert.That(cycleLayout.Edges.Count, Is.EqualTo(3));

    // Degenerate zero-length edge yields 0 angle.
    var sameNode = new MermaidNodeLayout
    {
      Node = new MermaidDiagramNode { Id = "Same" },
      X = 10f,
      Y = 10f,
      Width = 100f,
      Height = 0f
    };
    var zeroEdge = MermaidGraphLayoutCore.CreateEdgeLayout(sameNode, sameNode, new MermaidDiagramEdge(), MermaidDiagramDirection.TopDown);
    Assert.That(zeroEdge.Length, Is.EqualTo(0f).Within(0.001f));
    Assert.That(zeroEdge.AngleDeg, Is.EqualTo(0f).Within(0.001f));

    // Edge referencing missing node is ignored cleanly.
    var badEdgeGraph = new MermaidDiagramGraph();
    badEdgeGraph.Nodes.Add(new MermaidDiagramNode { Id = "Only", Label = "Only" });
    badEdgeGraph.Edges.Add(new MermaidDiagramEdge { FromId = "Only", ToId = "Missing" });
    var badEdgeLayout = MermaidGraphLayoutCore.BuildLayout(badEdgeGraph);
    Assert.That(badEdgeLayout.Edges, Is.Empty);
  }

  [Test]
  public void VehicleGuiMermaidRenderer_AndMarkdownRenderer_RenderAllBranchesInUnity()
  {
    var widgets = new VehicleGuiWidgets(fontProvider: () => null);
    var images = new MarkdownImageLoader();
    var openedUrls = new List<string>();
    var openedSubReadmes = new List<string>();
    var rootGo = new GameObject("Root", typeof(RectTransform));

    // Null guards return false.
    Assert.That(VehicleGuiMermaidRenderer.TryRender(null, widgets, "flowchart TD\nA --> B"), Is.False);
    Assert.That(VehicleGuiMermaidRenderer.TryRender(rootGo.transform, null, "flowchart TD\nA --> B"), Is.False);
    Assert.That(VehicleGuiMermaidRenderer.TryRender(rootGo.transform, widgets, "sequenceDiagram\nA->>B: hi"), Is.False);

    // Captions for all directions + singular/plural + dashed legend.
    var singleNode = MermaidDiagramParser.Parse("flowchart BT\nSolo");
    Assert.That(VehicleGuiMermaidRenderer.BuildCaption(singleNode), Is.EqualTo("Mermaid Flowchart (BT • 1 node • 0 edges)"));
    var rlGraph = MermaidDiagramParser.Parse("flowchart RL\nA -. opt .-> B");
    Assert.That(VehicleGuiMermaidRenderer.BuildCaption(rlGraph), Does.Contain("RL • 2 nodes • 1 edge"));
    Assert.That(VehicleGuiMermaidRenderer.BuildCaption(rlGraph), Does.Contain("optional"));

    // Pre-seed image cache with a valid texture and an unavailable (null) entry to cover all RenderImage branches without HTTP.
    var cacheField = AccessTools.Field(typeof(MarkdownImageLoader), "_cache");
    var cache = (Dictionary<string, Texture2D?>)cacheField.GetValue(images);
    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    cache["https://example.com/loaded.png"] = tex;
    cache["https://example.com/missing.png"] = null;
    cache["https://example.com/missing-noalt.png"] = null;

    var md = string.Join("\n", new[]
    {
      "# Title",
      "Body text with [Web](https://example.com/web) and [Sub](docs/sub.md).",
      "",
      "[Web](https://example.com/web)",
      "",
      "[Sub](docs/sub.md)",
      "",
      "```csharp",
      "var x = 1;",
      "```",
      "```mermaid",
      "flowchart LR",
      "  A[\"Start\"] -->|go| B[\"End\"]",
      "  B -. opt .-> C[\"Opt\"]",
      "  A --- C",
      "  A --> A",
      "  B -.-> B",
      "```",
      "```mermaid",
      "sequenceDiagram",
      "  Alice->>Bob: fallback code block",
      "```",
      "![Loaded](https://example.com/loaded.png)",
      "![Broken](https://example.com/missing.png)",
      "![](https://example.com/missing-noalt.png)",
      "![]()",
      "<table><tr><th>Name</th><th>Icon</th><th>Notes</th></tr><tr><td>Item</td><td><img src=\"https://example.com/loaded.png\" width=\"64\" alt=\"Icon\"/></td><td>Details</td></tr></table>"
    });

    var renderer = new VehicleGuiMarkdownRenderer(widgets, images, url => openedUrls.Add(url), sub => openedSubReadmes.Add(sub));
    renderer.Render(rootGo.transform, md);

    // Mermaid container rendered with caption, canvas, edges (including dashed + labeled + arrowheads), and 3 nodes.
    var mermaidContainer = rootGo.transform.Find("MermaidDiagramContainer");
    Assert.That(mermaidContainer, Is.Not.Null);
    var caption = mermaidContainer!.Find("MermaidDiagramCaption")!.GetComponent<Text>().text;
    Assert.That(caption, Does.Contain("LR • 3 nodes • 5 edges"));
    Assert.That(caption, Does.Contain("optional"));

    var canvas = mermaidContainer.Find("MermaidDiagramCanvas");
    Assert.That(canvas, Is.Not.Null);
    var nodes = canvas!.Find("MermaidNodes");
    var edges = canvas.Find("MermaidEdges");
    Assert.That(nodes!.childCount, Is.EqualTo(3));
    Assert.That(nodes.Find("MermaidNode_A"), Is.Not.Null);
    Assert.That(nodes.Find("MermaidNode_B"), Is.Not.Null);
    Assert.That(nodes.Find("MermaidNode_C"), Is.Not.Null);
    Assert.That(edges!.Find("Edge_A_to_B"), Is.Not.Null);
    Assert.That(edges.Find("EdgeLabel_A_to_B"), Is.Not.Null);
    Assert.That(edges.Find("ArrowL_A_to_B"), Is.Not.Null);
    Assert.That(edges.Find("EdgeDash_B_to_C_0"), Is.Not.Null);
    Assert.That(edges.Find("Edge_A_to_C"), Is.Not.Null);

    // Unsupported mermaid block fell back to CodeBlock (so 2 CodeBlock cards exist: csharp + sequenceDiagram).
    var codeBlocks = 0;
    var hyperlinks = new List<Button>();
    for (var i = 0; i < rootGo.transform.childCount; i++)
    {
      var child = rootGo.transform.GetChild(i);
      if (child.name == "CodeBlock") codeBlocks++;
      if (child.name == "Hyperlink") hyperlinks.Add(child.GetComponent<Button>());
    }
    Assert.That(codeBlocks, Is.EqualTo(2));
    Assert.That(hyperlinks.Count, Is.EqualTo(2));

    hyperlinks[0].onClick.Invoke();
    hyperlinks[1].onClick.Invoke();
    Assert.That(openedUrls, Is.EqualTo(new[] { "https://example.com/web" }));
    Assert.That(openedSubReadmes, Is.EqualTo(new[] { "docs/sub.md" }));

    UnityEngine.Object.Destroy(tex);
  }
}
