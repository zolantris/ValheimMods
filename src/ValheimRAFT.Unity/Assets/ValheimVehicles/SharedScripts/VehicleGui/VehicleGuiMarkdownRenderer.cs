using System;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.SharedScripts.VehicleGui
{
  /// <summary>
  /// Thin uGUI adapter that draws <see cref="MarkdownRenderPlanner"/> output. Layout rules live in the planner;
  /// this class only maps render items to widgets.
  /// </summary>
  public sealed class VehicleGuiMarkdownRenderer
  {
    private readonly VehicleGuiWidgets _widgets;
    private readonly MarkdownImageLoader _images;
    private readonly Action<string> _openUrl;
    private readonly Action<string> _openSubReadme;

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner tests." */)]
    public VehicleGuiMarkdownRenderer(VehicleGuiWidgets widgets, MarkdownImageLoader images, Action<string> openUrl, Action<string> openSubReadme)
    {
      _widgets = widgets;
      _images = images;
      _openUrl = openUrl;
      _openSubReadme = openSubReadme;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner tests." */)]
    public void Render(Transform parent, string markdown)
    {
      var items = MarkdownRenderPlanner.Plan(MarkdownDocumentParser.Parse(markdown));
      foreach (var item in items)
      {
        RenderItem(parent, item);
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner tests." */)]
    private void RenderItem(Transform parent, MarkdownRenderItem item)
    {
      switch (item.Kind)
      {
        case MarkdownRenderItemKind.Text:
          _widgets.CreateWrappedText(parent, item.Text, item.FontSize,
            item.Style == MarkdownTextStyle.Heading ? VehicleGuiWidgets.HeadingColor : VehicleGuiWidgets.ParagraphColor);
          break;
        case MarkdownRenderItemKind.CodeBlock:
          var codeCard = VehicleGuiWidgets.CreateColumnCard(parent, "CodeBlock");
          _widgets.CreateWrappedText(codeCard, item.Text, item.FontSize, VehicleGuiWidgets.CodeColor);
          break;
        case MarkdownRenderItemKind.Hyperlink:
          var url = item.Url;
          var action = item.LinkAction;
          _widgets.CreateHyperlink(parent, item.Text, () =>
          {
            if (action == MarkdownLinkAction.OpenSubReadme) _openSubReadme(url);
            else _openUrl(url);
          });
          break;
        case MarkdownRenderItemKind.Image:
          RenderImage(parent, item.Url, item.Text, item.ImageWidth);
          break;
        case MarkdownRenderItemKind.TableRow:
          RenderTableRow(parent, item);
          break;
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner tests." */)]
    private void RenderTableRow(Transform parent, MarkdownRenderItem item)
    {
      var cells = item.Cells;
      var rowGo = new GameObject("TableRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      rowGo.transform.SetParent(parent, false);
      rowGo.GetComponent<Image>().color = new Color(0.16f, 0.13f, 0.10f, 0.82f);
      var rowLe = rowGo.GetComponent<LayoutElement>();
      rowLe.minHeight = 56f;
      rowLe.flexibleHeight = 0f;

      var hl = rowGo.GetComponent<HorizontalLayoutGroup>();
      hl.padding = new RectOffset(10, 10, 8, 8);
      hl.spacing = 12f;
      hl.childAlignment = TextAnchor.MiddleLeft;
      hl.childControlWidth = true;
      hl.childControlHeight = true;
      hl.childForceExpandWidth = false;
      hl.childForceExpandHeight = false;

      for (var i = 0; i < cells.Count; i++)
      {
        var cell = cells[i];
        if (!string.IsNullOrWhiteSpace(cell.ImageUrl))
        {
          var constrainedW = Mathf.Clamp(cell.ImageWidth ?? 120, 48, 200);
          RenderImage(rowGo.transform, cell.ImageUrl, cell.ImageAlt, constrainedW);
          continue;
        }

        var txt = _widgets.CreateWrappedText(rowGo.transform, cell.Text, cell.IsHeader ? 18 : 16,
          cell.IsHeader ? VehicleGuiWidgets.HeadingColor : Color.white);
        var cellLe = txt.gameObject.AddComponent<LayoutElement>();
        if (i == 0 && cells.Count >= 3)
        {
          cellLe.minWidth = 200f;
          cellLe.preferredWidth = 240f;
          cellLe.flexibleWidth = 0f;
        }
        else if (i == 1 && cells.Count >= 3)
        {
          cellLe.minWidth = 110f;
          cellLe.preferredWidth = 120f;
          cellLe.flexibleWidth = 0f;
        }
        else
        {
          cellLe.flexibleWidth = 1f;
        }
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner tests." */)]
    private void RenderImage(Transform parent, string url, string altText, int? requestedWidth)
    {
      var width = Mathf.Clamp(requestedWidth ?? 200, 48, 320);
      var holder = new GameObject("MarkdownImage", typeof(RectTransform), typeof(LayoutElement));
      holder.transform.SetParent(parent, false);
      var le = holder.GetComponent<LayoutElement>();
      le.minWidth = width;
      le.preferredWidth = width;
      le.minHeight = Mathf.Min(width, 160);
      le.preferredHeight = Mathf.Min(width, 160);
      le.flexibleWidth = 0f;

      if (_images.TryGet(url, out var texture))
      {
        if (texture != null)
        {
          holder.AddComponent<RawImage>().texture = texture;
          return;
        }

        _widgets.CreateWrappedText(holder.transform, string.IsNullOrWhiteSpace(altText) ? "[Image unavailable]" : $"[{altText}]", 15, Color.gray);
        return;
      }

      _widgets.CreateWrappedText(holder.transform, string.IsNullOrWhiteSpace(altText) ? "[Loading image...]" : $"[{altText}]", 15, Color.gray);
      _images.Request(url);
    }
  }
}
