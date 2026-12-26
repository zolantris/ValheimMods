using System;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.SharedScripts.VehicleGui
{
  /// <summary>
  /// Renders parsed Mermaid <c>flowchart</c>/<c>graph</c> diagrams into Unity uGUI using the same visual
  /// language as <c>DependencyGraphDiagramView</c>. Returns <c>false</c> when input is unsupported or empty so
  /// callers can fall back to displaying a raw code block.
  /// </summary>
  public static class VehicleGuiMermaidRenderer
  {
    private static readonly Color CanvasBackgroundColor = new Color(0.08f, 0.10f, 0.14f, 0.94f);
    private static readonly Color SolidEdgeColor = new Color(0.52f, 0.66f, 0.82f, 0.82f);
    private static readonly Color DashedEdgeColor = new Color(0.75f, 0.68f, 0.42f, 0.80f);
    private static readonly Color NodeBackgroundColor = new Color(0.16f, 0.20f, 0.27f, 0.96f);
    private static readonly Color NodeAccentColor = new Color(0.38f, 0.72f, 0.96f, 0.95f);
    private static readonly Color EdgeLabelBackgroundColor = new Color(0.10f, 0.13f, 0.18f, 0.95f);
    private static readonly Color CaptionColor = new Color(0.84f, 0.88f, 0.94f, 1f);
    private static readonly Color EdgeLabelTextColor = new Color(0.92f, 0.90f, 0.82f, 1f);

    private const float EdgeThickness = 2.5f;
    private const float DashLength = 8f;
    private const float DashGap = 5f;
    private const float ArrowBarbLength = 8.5f;
    private const float ArrowBarbAngleOffset = 145f;

    public static bool TryRender(
      Transform? parent,
      VehicleGuiWidgets? widgets,
      string? mermaidSource,
      MermaidGraphLayoutOptions? options = null)
    {
      if (parent == null || widgets == null) return false;

      var graph = MermaidDiagramParser.Parse(mermaidSource);
      if (graph.Nodes.Count == 0) return false;

      var layout = MermaidGraphLayoutCore.BuildLayout(graph, options);

      var container = new GameObject(
        "MermaidDiagramContainer",
        typeof(RectTransform),
        typeof(VerticalLayoutGroup),
        typeof(LayoutElement));
      container.transform.SetParent(parent, false);

      var vlg = container.GetComponent<VerticalLayoutGroup>();
      vlg.spacing = 6f;
      vlg.childControlWidth = true;
      vlg.childControlHeight = true;
      vlg.childForceExpandWidth = true;
      vlg.childForceExpandHeight = false;

      var containerLe = container.GetComponent<LayoutElement>();
      containerLe.flexibleWidth = 1f;

      var caption = widgets.CreateWrappedText(container.transform, BuildCaption(graph), 13, CaptionColor);
      caption.gameObject.name = "MermaidDiagramCaption";

      var canvas = new GameObject(
        "MermaidDiagramCanvas",
        typeof(RectTransform),
        typeof(Image),
        typeof(LayoutElement));
      canvas.transform.SetParent(container.transform, false);
      canvas.GetComponent<Image>().color = CanvasBackgroundColor;

      var canvasLe = canvas.GetComponent<LayoutElement>();
      canvasLe.minWidth = layout.CanvasWidth;
      canvasLe.preferredWidth = layout.CanvasWidth;
      canvasLe.minHeight = layout.CanvasHeight;
      canvasLe.preferredHeight = layout.CanvasHeight;
      canvasLe.flexibleHeight = 0f;

      var edgesRoot = CreateLayerRoot(canvas.transform, "MermaidEdges");
      for (var i = 0; i < layout.Edges.Count; i++)
      {
        RenderEdge(edgesRoot, layout.Edges[i], widgets);
      }

      var nodesRoot = CreateLayerRoot(canvas.transform, "MermaidNodes");
      for (var i = 0; i < layout.Nodes.Count; i++)
      {
        RenderNode(nodesRoot, layout.Nodes[i], widgets);
      }

      return true;
    }

    public static string BuildCaption(MermaidDiagramGraph graph)
    {
      var dirLabel = GetDirectionCode(graph.Direction);
      var nodeWord = graph.Nodes.Count == 1 ? "node" : "nodes";
      var edgeWord = graph.Edges.Count == 1 ? "edge" : "edges";
      var baseText = $"Mermaid Flowchart ({dirLabel} • {graph.Nodes.Count} {nodeWord} • {graph.Edges.Count} {edgeWord})";
      return graph.HasDashedEdges
        ? $"{baseText}  ── solid   ╌╌ optional"
        : baseText;
    }

    private static string GetDirectionCode(MermaidDiagramDirection direction)
    {
      switch (direction)
      {
        case MermaidDiagramDirection.BottomTop:
          return "BT";
        case MermaidDiagramDirection.LeftRight:
          return "LR";
        case MermaidDiagramDirection.RightLeft:
          return "RL";
        default:
          return "TD";
      }
    }

    private static Transform CreateLayerRoot(Transform parent, string name)
    {
      var go = new GameObject(name, typeof(RectTransform));
      go.transform.SetParent(parent, false);
      var rt = (RectTransform)go.transform;
      rt.anchorMin = Vector2.zero;
      rt.anchorMax = Vector2.one;
      rt.offsetMin = Vector2.zero;
      rt.offsetMax = Vector2.zero;
      return go.transform;
    }

    private static void RenderEdge(Transform parent, MermaidEdgeLayout edgeLayout, VehicleGuiWidgets widgets)
    {
      var edge = edgeLayout.Edge;
      var color = edge.IsDashed ? DashedEdgeColor : SolidEdgeColor;
      var edgeName = $"{edge.FromId}_to_{edge.ToId}";

      if (edge.IsDashed)
      {
        RenderDashedLine(parent, edgeName, edgeLayout, color);
      }
      else
      {
        CreateLineSegment(
          parent,
          $"Edge_{edgeName}",
          edgeLayout.MidX,
          edgeLayout.MidY,
          edgeLayout.Length,
          EdgeThickness,
          edgeLayout.AngleDeg,
          color);
      }

      if (edge.HasArrow)
      {
        CreateArrowBarb(parent, $"ArrowL_{edgeName}", edgeLayout.EndX, edgeLayout.EndY, edgeLayout.AngleDeg + ArrowBarbAngleOffset, color);
        CreateArrowBarb(parent, $"ArrowR_{edgeName}", edgeLayout.EndX, edgeLayout.EndY, edgeLayout.AngleDeg - ArrowBarbAngleOffset, color);
      }

      if (!string.IsNullOrWhiteSpace(edge.Label))
      {
        RenderEdgeLabel(parent, $"EdgeLabel_{edgeName}", edgeLayout.MidX, edgeLayout.MidY, edge.Label, widgets);
      }
    }

    private static void RenderDashedLine(
      Transform parent,
      string edgeName,
      MermaidEdgeLayout edgeLayout,
      Color color)
    {
      var length = edgeLayout.Length;
      if (length <= 0.0001f)
      {
        return;
      }

      var step = DashLength + DashGap;
      var segIndex = 0;
      for (var d = 0f; d < length; d += step)
      {
        var segEnd = Mathf.Min(d + DashLength, length);
        var segLen = segEnd - d;
        if (segLen <= 0.5f) break;

        var tMid = (d + segLen * 0.5f) / length;
        var midX = Mathf.Lerp(edgeLayout.StartX, edgeLayout.EndX, tMid);
        var midY = Mathf.Lerp(edgeLayout.StartY, edgeLayout.EndY, tMid);
        CreateLineSegment(
          parent,
          $"EdgeDash_{edgeName}_{segIndex}",
          midX,
          midY,
          segLen,
          EdgeThickness,
          edgeLayout.AngleDeg,
          color);
        segIndex++;
      }
    }

    private static void CreateLineSegment(
      Transform parent,
      string name,
      float midX,
      float midY,
      float length,
      float thickness,
      float angleDeg,
      Color color)
    {
      var lineObj = new GameObject(name, typeof(RectTransform), typeof(Image));
      lineObj.transform.SetParent(parent, false);
      var img = lineObj.GetComponent<Image>();
      img.color = color;
      img.raycastTarget = false;

      var rt = (RectTransform)lineObj.transform;
      rt.anchorMin = new Vector2(0f, 1f);
      rt.anchorMax = new Vector2(0f, 1f);
      rt.pivot = new Vector2(0.5f, 0.5f);
      rt.anchoredPosition = new Vector2(midX, -midY);
      rt.sizeDelta = new Vector2(length, thickness);
      rt.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
    }

    private static void CreateArrowBarb(
      Transform parent,
      string name,
      float tipX,
      float tipY,
      float angleDeg,
      Color color)
    {
      var barbObj = new GameObject(name, typeof(RectTransform), typeof(Image));
      barbObj.transform.SetParent(parent, false);
      var img = barbObj.GetComponent<Image>();
      img.color = color;
      img.raycastTarget = false;

      var rt = (RectTransform)barbObj.transform;
      rt.anchorMin = new Vector2(0f, 1f);
      rt.anchorMax = new Vector2(0f, 1f);
      rt.pivot = new Vector2(0f, 0.5f);
      rt.anchoredPosition = new Vector2(tipX, -tipY);
      rt.sizeDelta = new Vector2(ArrowBarbLength, EdgeThickness);
      rt.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
    }

    private static void RenderEdgeLabel(
      Transform parent,
      string name,
      float midX,
      float midY,
      string label,
      VehicleGuiWidgets widgets)
    {
      var pillObj = new GameObject(name, typeof(RectTransform), typeof(Image));
      pillObj.transform.SetParent(parent, false);
      var img = pillObj.GetComponent<Image>();
      img.color = EdgeLabelBackgroundColor;
      img.raycastTarget = false;

      var width = Mathf.Clamp(label.Length * 7.5f + 16f, 52f, 160f);
      var rt = (RectTransform)pillObj.transform;
      rt.anchorMin = new Vector2(0f, 1f);
      rt.anchorMax = new Vector2(0f, 1f);
      rt.pivot = new Vector2(0.5f, 0.5f);
      rt.anchoredPosition = new Vector2(midX, -midY);
      rt.sizeDelta = new Vector2(width, 22f);

      var txt = widgets.CreateText(pillObj.transform, label, 12, EdgeLabelTextColor);
      txt.alignment = TextAnchor.MiddleCenter;
      txt.raycastTarget = false;
      VehicleGuiWidgets.StretchRect((RectTransform)txt.transform, 4f, 1f);
    }

    private static void RenderNode(
      Transform parent,
      MermaidNodeLayout nodeLayout,
      VehicleGuiWidgets widgets)
    {
      var node = nodeLayout.Node;
      var cardObj = new GameObject($"MermaidNode_{node.Id}", typeof(RectTransform), typeof(Image));
      cardObj.transform.SetParent(parent, false);
      var cardImg = cardObj.GetComponent<Image>();
      cardImg.color = NodeBackgroundColor;
      cardImg.raycastTarget = false;

      var cardRt = (RectTransform)cardObj.transform;
      cardRt.anchorMin = new Vector2(0f, 1f);
      cardRt.anchorMax = new Vector2(0f, 1f);
      cardRt.pivot = new Vector2(0f, 1f);
      cardRt.anchoredPosition = new Vector2(nodeLayout.X, -nodeLayout.Y);
      cardRt.sizeDelta = new Vector2(nodeLayout.Width, nodeLayout.Height);

      var accentObj = new GameObject("Accent", typeof(RectTransform), typeof(Image));
      accentObj.transform.SetParent(cardObj.transform, false);
      var accentImg = accentObj.GetComponent<Image>();
      accentImg.color = NodeAccentColor;
      accentImg.raycastTarget = false;

      var accentRt = (RectTransform)accentObj.transform;
      accentRt.anchorMin = new Vector2(0f, 0f);
      accentRt.anchorMax = new Vector2(0f, 1f);
      accentRt.pivot = new Vector2(0f, 0.5f);
      accentRt.offsetMin = Vector2.zero;
      accentRt.offsetMax = new Vector2(5f, 0f);

      var labelTxt = widgets.CreateWrappedText(cardObj.transform, node.Label, 13, Color.white);
      labelTxt.alignment = TextAnchor.MiddleCenter;
      labelTxt.raycastTarget = false;
      var labelRt = (RectTransform)labelTxt.transform;
      labelRt.anchorMin = Vector2.zero;
      labelRt.anchorMax = Vector2.one;
      labelRt.offsetMin = new Vector2(9f, 4f);
      labelRt.offsetMax = new Vector2(-6f, -4f);
    }
  }
}
