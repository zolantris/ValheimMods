using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

#nullable enable
namespace ValheimVehicles.UI;

/// <summary>
/// Renders a layered node-and-edge dependency diagram for mod assemblies in Unity uGUI
/// using <see cref="DependencyGraphLayoutCore"/>.
/// </summary>
public static class DependencyGraphDiagramView
{
  private static readonly Color CanvasBackgroundColor = new(0.08f, 0.10f, 0.14f, 0.94f);
  private static readonly Color EdgeDefaultColor = new(0.46f, 0.72f, 0.92f, 0.85f);
  private static readonly Color EdgeInactiveColor = new(0.45f, 0.49f, 0.56f, 0.36f);
  private static readonly Color EdgeBrokenColor = new(0.96f, 0.30f, 0.28f, 0.95f);
  private static readonly Color EdgeHighlightColor = new(0.98f, 0.78f, 0.28f, 0.98f);
  private static readonly Color EdgeDimmedColor = new(0.42f, 0.48f, 0.56f, 0.20f);

  private static readonly Color NodeSelectedColor = new(0.32f, 0.25f, 0.12f, 0.98f);
  private static readonly Color NodeConnectedColor = new(0.18f, 0.26f, 0.34f, 0.96f);
  private static readonly Color NodeDimmedColor = new(0.11f, 0.13f, 0.17f, 0.65f);
  private static readonly Color NodeDetectedColor = new(0.11f, 0.22f, 0.16f, 0.96f);
  private static readonly Color NodeOutdatedColor = new(0.25f, 0.19f, 0.09f, 0.96f);
  private static readonly Color NodeNotInstalledColor = new(0.10f, 0.11f, 0.13f, 0.62f);
  private static readonly Color NodeMissingColor = new(0.34f, 0.09f, 0.10f, 0.98f);
  private static readonly Color NodeBrokenColor = new(0.27f, 0.12f, 0.10f, 0.96f);

  private static readonly Color BannerBackgroundColor = new(0.36f, 0.09f, 0.10f, 0.96f);
  private static readonly Color TextDetectedSubtitleColor = new(0.84f, 0.88f, 0.92f, 1f);
  private static readonly Color TextMutedTitleColor = new(0.64f, 0.68f, 0.74f, 0.90f);
  private static readonly Color TextMutedSubtitleColor = new(0.55f, 0.59f, 0.65f, 0.85f);

  private static readonly Color StatusOkColor = new(0.35f, 0.88f, 0.48f, 1f);
  private static readonly Color StatusOutdatedColor = new(0.95f, 0.78f, 0.25f, 1f);
  private static readonly Color StatusOptionalColor = new(0.50f, 0.54f, 0.60f, 0.90f);
  private static readonly Color StatusMissingColor = new(0.96f, 0.30f, 0.30f, 1f);
  private static readonly Color StatusBrokenColor = new(0.98f, 0.48f, 0.28f, 1f);

  private const float EdgeThickness = 2.5f;
  private const float InactiveEdgeThickness = 1.8f;
  private const float BrokenEdgeThickness = 3.5f;
  private const float HighlightedEdgeThickness = 3.5f;
  private const float ArrowBarbLength = 9f;
  private const float ArrowBarbAngleOffset = 145f;

  public static GameObject? Render(
    Transform? parent,
    IReadOnlyList<BinaryVersionReport>? reports,
    string? selectedAssembly,
    Action<string>? onSelectNode,
    Func<Transform, string, int, Color, Text>? createText = null,
    DependencyGraphLayoutOptions? options = null)
  {
    if (parent == null) return null;

    var textFactory = createText ?? CreateFallbackText;
    var layout = DependencyGraphLayoutCore.BuildLayout(reports, options);
    var highlights = DependencyGraphLayoutCore.ComputeHighlights(layout, selectedAssembly);

    var container = new GameObject(
      "DependencyDiagramContainer",
      typeof(RectTransform),
      typeof(VerticalLayoutGroup),
      typeof(LayoutElement));
    container.transform.SetParent(parent, false);

    var vlg = container.GetComponent<VerticalLayoutGroup>();
    vlg.spacing = 8f;
    vlg.childControlWidth = true;
    vlg.childControlHeight = true;
    vlg.childForceExpandWidth = true;
    vlg.childForceExpandHeight = false;

    var containerLe = container.GetComponent<LayoutElement>();
    containerLe.flexibleWidth = 1f;

    var captionText = BuildCaptionText(layout, highlights);
    var hintLabel = textFactory(container.transform, captionText, 14, new Color(0.88f, 0.90f, 0.94f, 1f));
    ConfigureBannerText(hintLabel, 15);
    hintLabel.gameObject.name = "DiagramCaption";

    if (layout.Nodes.Count == 0)
    {
      var emptyLabel = textFactory(container.transform, ModTranslations.BinaryUI_EmptyState, 15, new Color(0.75f, 0.75f, 0.75f, 1f));
      ConfigureBannerText(emptyLabel, 15);
      return container;
    }

    var legendLabel = textFactory(container.transform, BuildLegendText(layout), 13, new Color(0.84f, 0.88f, 0.92f, 1f));
    ConfigureBannerText(legendLabel, 14);
    legendLabel.gameObject.name = "DiagramLegend";

    if (layout.HasTreeBreak)
    {
      RenderTreeBreakBanner(container.transform, layout, textFactory);
    }

    var canvas = new GameObject(
      "DependencyDiagramCanvas",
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

    var edgesRoot = CreateLayerRoot(canvas.transform, "DiagramEdges");
    for (var i = 0; i < layout.Edges.Count; i++)
    {
      var edge = layout.Edges[i];
      var isHighlighted = highlights.HasSelection && highlights.HighlightedEdgeIndices.Contains(i);
      var edgeColor = ResolveEdgeColor(edge, highlights.HasSelection, isHighlighted);
      var thickness = ResolveEdgeThickness(edge, isHighlighted);
      RenderEdge(edgesRoot, edge, edgeColor, thickness);
    }

    var nodesRoot = CreateLayerRoot(canvas.transform, "DiagramNodes");
    for (var i = 0; i < layout.Nodes.Count; i++)
    {
      var node = layout.Nodes[i];
      RenderNode(nodesRoot, node, highlights, onSelectNode, textFactory);
    }

    return container;
  }

  public static string BuildLegendText(DependencyGraphLayout layout)
  {
    var parts = new List<string>
    {
      $"<color=#59E07A>■ {ModTranslations.BinaryUI_DiagramLegendDetected}: {layout.DetectedCount}</color>",
      $"<color=#808A99>■ {ModTranslations.BinaryUI_DiagramLegendNotAdded}: {layout.NotInstalledCount}</color>"
    };

    if (layout.OutdatedCount > 0)
    {
      parts.Add($"<color=#F2C740>■ {ModTranslations.BinaryUI_DiagramLegendOutdated}: {layout.OutdatedCount}</color>");
    }

    if (layout.MissingCount > 0)
    {
      parts.Add($"<color=#F54D4D>■ {ModTranslations.BinaryUI_DiagramLegendMissing}: {layout.MissingCount}</color>");
    }

    if (layout.ImpactedNodeCount > 0)
    {
      parts.Add($"<color=#FA7A47>■ {ModTranslations.BinaryUI_DiagramLegendBroken}: {layout.ImpactedNodeCount}</color>");
    }

    return string.Join("   •   ", parts);
  }

  public static string BuildTreeBreakBannerText(DependencyGraphLayout layout)
  {
    if (!layout.HasTreeBreak) return string.Empty;

    var roots = layout.MissingRootAssemblies.Count > 0
      ? string.Join(", ", layout.MissingRootAssemblies)
      : "Unknown";
    return string.Format(ModTranslations.BinaryUI_DiagramTreeBreakBanner, roots, layout.ImpactedNodeCount);
  }

  public static string BuildCaptionText(DependencyGraphLayout layout, DependencyGraphHighlightSet highlights)
  {
    if (!highlights.HasSelection)
    {
      return ModTranslations.BinaryUI_DiagramHint;
    }

    DependencyGraphNodeLayout? selectedNode = null;
    for (var i = 0; i < layout.Nodes.Count; i++)
    {
      if (string.Equals(layout.Nodes[i].Report.AssemblyName, highlights.SelectedAssembly, StringComparison.OrdinalIgnoreCase))
      {
        selectedNode = layout.Nodes[i];
        break;
      }
    }

    if (selectedNode == null)
    {
      return ModTranslations.BinaryUI_DiagramHint;
    }

    var selected = selectedNode.Report;
    var role = selected.IsOptional ? "Optional" : "Required";
    var statusLabel = GetNodeStatusBadge(selectedNode);
    var depsSummary = selected.Dependencies != null && selected.Dependencies.Count > 0
      ? $"{ModTranslations.BinaryUI_RequiredDepsLabel} {string.Join(", ", selected.Dependencies)}"
      : ModTranslations.BinaryUI_NoDeps;

    var breakSuffix = selectedNode.MissingUpstreamDependencies.Count > 0
      ? $" — <color=#FA7A47>{ModTranslations.BinaryUI_DiagramStatusBroken}: {string.Format(ModTranslations.BinaryUI_DiagramTreeBreakNeeds, string.Join(", ", selectedNode.MissingUpstreamDependencies))}</color>"
      : string.Empty;

    return $"<b>{selected.AssemblyName}</b> • {role} • {selected.DetectedVersion} (req {selected.RequiredVersion}) • [{statusLabel}] — {depsSummary}{breakSuffix}";
  }

  public static Color GetStatusColor(BinaryVersionStatus status)
  {
    return status == BinaryVersionStatus.Ok
      ? StatusOkColor
      : status == BinaryVersionStatus.Outdated
        ? StatusOutdatedColor
        : status == BinaryVersionStatus.NotInstalled
          ? StatusOptionalColor
          : StatusMissingColor;
  }

  public static string GetNodeStatusBadge(DependencyGraphNodeLayout node)
  {
    if (node.IsBreakRoot)
    {
      return ModTranslations.BinaryUI_DiagramStatusMissing;
    }

    if (node.IsTreeBroken)
    {
      return ModTranslations.BinaryUI_DiagramStatusBroken;
    }

    return node.Report.Status switch
    {
      BinaryVersionStatus.Ok => ModTranslations.BinaryUI_DiagramStatusDetected,
      BinaryVersionStatus.Outdated => ModTranslations.BinaryUI_DiagramStatusOutdated,
      BinaryVersionStatus.NotInstalled => ModTranslations.BinaryUI_DiagramStatusNotAdded,
      _ => ModTranslations.BinaryUI_DiagramStatusMissing
    };
  }

  private static Color ResolveEdgeColor(DependencyGraphEdgeLayout edge, bool hasSelection, bool isHighlighted)
  {
    if (hasSelection)
    {
      if (isHighlighted)
      {
        return edge.IsBroken ? EdgeBrokenColor : EdgeHighlightColor;
      }

      return edge.IsBroken
        ? new Color(EdgeBrokenColor.r, EdgeBrokenColor.g, EdgeBrokenColor.b, 0.42f)
        : EdgeDimmedColor;
    }

    if (edge.IsBroken) return EdgeBrokenColor;
    if (edge.IsInactive) return EdgeInactiveColor;
    return EdgeDefaultColor;
  }

  private static float ResolveEdgeThickness(DependencyGraphEdgeLayout edge, bool isHighlighted)
  {
    if (edge.IsBroken) return BrokenEdgeThickness;
    if (isHighlighted) return HighlightedEdgeThickness;
    if (edge.IsInactive) return InactiveEdgeThickness;
    return EdgeThickness;
  }

  private static Color ResolveNodeCardColor(DependencyGraphNodeLayout node, bool isSelected, bool isConnected, bool hasSelection)
  {
    if (isSelected) return NodeSelectedColor;
    if (node.IsBreakRoot) return NodeMissingColor;
    if (node.IsTreeBroken) return NodeBrokenColor;
    if (isConnected) return NodeConnectedColor;
    if (hasSelection) return NodeDimmedColor;

    return node.Report.Status switch
    {
      BinaryVersionStatus.Ok => NodeDetectedColor,
      BinaryVersionStatus.Outdated => NodeOutdatedColor,
      BinaryVersionStatus.NotInstalled => NodeNotInstalledColor,
      _ => NodeMissingColor
    };
  }

  private static Color ResolveNodeAccentColor(DependencyGraphNodeLayout node)
  {
    if (node.IsBreakRoot) return StatusMissingColor;
    if (node.IsTreeBroken) return StatusBrokenColor;
    return GetStatusColor(node.Report.Status);
  }

  private static void RenderTreeBreakBanner(
    Transform parent,
    DependencyGraphLayout layout,
    Func<Transform, string, int, Color, Text> textFactory)
  {
    var bannerObj = new GameObject(
      "DiagramBreakBanner",
      typeof(RectTransform),
      typeof(Image),
      typeof(HorizontalLayoutGroup),
      typeof(LayoutElement));
    bannerObj.transform.SetParent(parent, false);
    bannerObj.GetComponent<Image>().color = BannerBackgroundColor;

    var bannerLe = bannerObj.GetComponent<LayoutElement>();
    bannerLe.minHeight = 36f;
    bannerLe.preferredHeight = -1f;
    bannerLe.flexibleWidth = 1f;

    var hlg = bannerObj.GetComponent<HorizontalLayoutGroup>();
    hlg.padding = new RectOffset(12, 12, 6, 6);
    hlg.spacing = 8f;
    hlg.childAlignment = TextAnchor.MiddleLeft;
    hlg.childControlWidth = true;
    hlg.childControlHeight = true;
    hlg.childForceExpandWidth = true;
    hlg.childForceExpandHeight = false;

    var bannerText = textFactory(bannerObj.transform, $"<b>{BuildTreeBreakBannerText(layout)}</b>", 14, new Color(1f, 0.86f, 0.86f, 1f));
    ConfigureBannerText(bannerText, 14);
    bannerText.gameObject.name = "DiagramBreakBannerText";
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

  private static void RenderEdge(Transform parent, DependencyGraphEdgeLayout edge, Color color, float thickness)
  {
    var lineObj = new GameObject($"Edge_{edge.FromAssembly}_to_{edge.ToAssembly}", typeof(RectTransform), typeof(Image));
    lineObj.transform.SetParent(parent, false);
    var lineImg = lineObj.GetComponent<Image>();
    lineImg.color = color;
    lineImg.raycastTarget = false;

    var lineRt = (RectTransform)lineObj.transform;
    lineRt.anchorMin = new Vector2(0f, 1f);
    lineRt.anchorMax = new Vector2(0f, 1f);
    lineRt.pivot = new Vector2(0.5f, 0.5f);
    lineRt.anchoredPosition = new Vector2(edge.MidX, -edge.MidY);
    lineRt.sizeDelta = new Vector2(edge.Length, thickness);
    lineRt.localRotation = Quaternion.Euler(0f, 0f, edge.AngleDeg);

    CreateArrowBarb(parent, $"ArrowL_{edge.FromAssembly}_to_{edge.ToAssembly}", edge.EndX, edge.EndY, edge.AngleDeg + ArrowBarbAngleOffset, color, thickness);
    CreateArrowBarb(parent, $"ArrowR_{edge.FromAssembly}_to_{edge.ToAssembly}", edge.EndX, edge.EndY, edge.AngleDeg - ArrowBarbAngleOffset, color, thickness);
  }

  private static void CreateArrowBarb(
    Transform parent,
    string name,
    float tipX,
    float tipY,
    float angleDeg,
    Color color,
    float thickness)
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
    rt.sizeDelta = new Vector2(ArrowBarbLength, thickness);
    rt.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
  }

  private static void RenderNode(
    Transform parent,
    DependencyGraphNodeLayout node,
    DependencyGraphHighlightSet highlights,
    Action<string>? onSelectNode,
    Func<Transform, string, int, Color, Text> textFactory)
  {
    var report = node.Report;
    var isSelected = highlights.HasSelection &&
                     string.Equals(highlights.SelectedAssembly, report.AssemblyName, StringComparison.OrdinalIgnoreCase);
    var isConnected = highlights.HasSelection && highlights.HighlightedNodes.Contains(report.AssemblyName);

    var cardColor = ResolveNodeCardColor(node, isSelected, isConnected, highlights.HasSelection);
    var accentColor = ResolveNodeAccentColor(node);

    var cardObj = new GameObject($"Node_{report.AssemblyName}", typeof(RectTransform), typeof(Image), typeof(Button));
    cardObj.transform.SetParent(parent, false);
    cardObj.GetComponent<Image>().color = cardColor;

    var cardRt = (RectTransform)cardObj.transform;
    cardRt.anchorMin = new Vector2(0f, 1f);
    cardRt.anchorMax = new Vector2(0f, 1f);
    cardRt.pivot = new Vector2(0f, 1f);
    cardRt.anchoredPosition = new Vector2(node.X, -node.Y);
    cardRt.sizeDelta = new Vector2(node.Width, node.Height);

    var accentObj = new GameObject("StatusAccent", typeof(RectTransform), typeof(Image));
    accentObj.transform.SetParent(cardObj.transform, false);
    var accentImg = accentObj.GetComponent<Image>();
    accentImg.color = accentColor;
    accentImg.raycastTarget = false;
    var accentRt = (RectTransform)accentObj.transform;
    accentRt.anchorMin = new Vector2(0f, 0f);
    accentRt.anchorMax = new Vector2(0f, 1f);
    accentRt.pivot = new Vector2(0f, 0.5f);
    accentRt.offsetMin = Vector2.zero;
    accentRt.offsetMax = new Vector2(7f, 0f);

    var textGroup = new GameObject("NodeContent", typeof(RectTransform), typeof(VerticalLayoutGroup));
    textGroup.transform.SetParent(cardObj.transform, false);
    var textGroupRt = (RectTransform)textGroup.transform;
    textGroupRt.anchorMin = Vector2.zero;
    textGroupRt.anchorMax = Vector2.one;
    textGroupRt.offsetMin = new Vector2(13f, 6f);
    textGroupRt.offsetMax = new Vector2(-8f, -6f);

    var vlg = textGroup.GetComponent<VerticalLayoutGroup>();
    vlg.spacing = 2f;
    vlg.childAlignment = TextAnchor.MiddleLeft;
    vlg.childControlWidth = true;
    vlg.childControlHeight = true;
    vlg.childForceExpandWidth = true;
    vlg.childForceExpandHeight = false;

    var isMuted = !node.IsDetected && !node.IsTreeBroken;
    var titleColor = isMuted ? TextMutedTitleColor : Color.white;
    var subtitleColor = isMuted ? TextMutedSubtitleColor : TextDetectedSubtitleColor;

    var title = textFactory(textGroup.transform, $"<b>{report.AssemblyName}</b>", 15, titleColor);
    ConfigureNodeText(title, fontSize: 15, minFontSize: 11, rowHeight: 24f);
    title.gameObject.name = "NodeTitle";

    var role = report.IsOptional ? "Optional" : "Required";
    var versionText = node.IsDetected
      ? $"v{report.DetectedVersion}"
      : report.Status == BinaryVersionStatus.NotInstalled
        ? ModTranslations.BinaryUI_DiagramLegendNotAdded
        : report.DetectedVersion;
    var subtitle = textFactory(textGroup.transform, $"{role} • {versionText}", 12, subtitleColor);
    ConfigureNodeText(subtitle, fontSize: 12, minFontSize: 10, rowHeight: 20f);
    subtitle.gameObject.name = "NodeSubtitle";

    var statusLine = BuildNodeStatusLine(node);
    var statusText = textFactory(textGroup.transform, statusLine, 12, accentColor);
    ConfigureNodeText(statusText, fontSize: 12, minFontSize: 9, rowHeight: 22f);
    statusText.gameObject.name = "NodeStatus";

    var capturedName = report.AssemblyName;
    var btn = cardObj.GetComponent<Button>();
    btn.onClick.AddListener(() => onSelectNode?.Invoke(capturedName));
  }

  private static string BuildNodeStatusLine(DependencyGraphNodeLayout node)
  {
    var badge = GetNodeStatusBadge(node);
    if (node.IsBreakRoot)
    {
      return $"[{badge}]";
    }

    if (node.IsTreeBroken)
    {
      var firstMissing = node.MissingUpstreamDependencies[0];
      var missingSummary = node.MissingUpstreamDependencies.Count > 1
        ? $"{firstMissing} (+{node.MissingUpstreamDependencies.Count - 1})"
        : firstMissing;
      return $"[{badge}] {string.Format(ModTranslations.BinaryUI_DiagramTreeBreakNeeds, missingSummary)}";
    }

    if (node.Report.Status == BinaryVersionStatus.NotInstalled)
    {
      return $"[{badge}]";
    }

    return $"[{badge}] (req {node.Report.RequiredVersion})";
  }

  private static void ConfigureNodeText(Text txt, int fontSize, int minFontSize, float rowHeight)
  {
    txt.supportRichText = true;
    txt.fontSize = fontSize;
    txt.resizeTextForBestFit = true;
    txt.resizeTextMinSize = minFontSize;
    txt.resizeTextMaxSize = fontSize;
    txt.horizontalOverflow = HorizontalWrapMode.Wrap;
    txt.verticalOverflow = VerticalWrapMode.Overflow;
    txt.alignment = TextAnchor.MiddleLeft;
    txt.raycastTarget = false;

    var le = txt.gameObject.GetComponent<LayoutElement>() ?? txt.gameObject.AddComponent<LayoutElement>();
    le.minHeight = rowHeight;
    le.preferredHeight = rowHeight;
    le.flexibleWidth = 1f;
  }

  private static void ConfigureBannerText(Text txt, int fontSize)
  {
    txt.supportRichText = true;
    txt.fontSize = fontSize;
    txt.horizontalOverflow = HorizontalWrapMode.Wrap;
    txt.verticalOverflow = VerticalWrapMode.Overflow;
  }

  private static Text CreateFallbackText(Transform parent, string value, int fontSize, Color color)
  {
    var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
    go.transform.SetParent(parent, false);
    var txt = go.GetComponent<Text>();
    txt.text = value;
    txt.fontSize = fontSize;
    txt.color = color;
    txt.alignment = TextAnchor.MiddleLeft;
    txt.horizontalOverflow = HorizontalWrapMode.Wrap;
    txt.verticalOverflow = VerticalWrapMode.Overflow;
    return txt;
  }
}
