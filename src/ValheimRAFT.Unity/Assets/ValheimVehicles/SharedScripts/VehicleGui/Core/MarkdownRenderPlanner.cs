using System.Collections.Generic;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  public enum MarkdownRenderItemKind
  {
    Text,
    Hyperlink,
    CodeBlock,
    MermaidDiagram,
    Image,
    TableRow
  }

  public enum MarkdownTextStyle
  {
    Body,
    Heading,
    Code
  }

  public enum MarkdownLinkAction
  {
    OpenUrl,
    OpenSubReadme
  }

  public sealed class MarkdownInlineLinkSpan
  {
    public int StartIndex { get; set; }
    public int EndIndex { get; set; }
    public string Label { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public MarkdownLinkAction LinkAction { get; set; }
  }

  /// <summary>
  /// One toolkit-agnostic render instruction produced from a <see cref="MarkdownBlock"/>.
  /// </summary>
  public sealed class MarkdownRenderItem
  {
    public MarkdownRenderItemKind Kind { get; set; }
    public MarkdownTextStyle Style { get; set; }
    public int FontSize { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public MarkdownLinkAction LinkAction { get; set; }
    public int? ImageWidth { get; set; }
    public List<MarkdownTableCell> Cells { get; set; } = new List<MarkdownTableCell>();
    public List<MarkdownInlineLinkSpan> InlineLinks { get; set; } = new List<MarkdownInlineLinkSpan>();
  }

  /// <summary>
  /// Converts parsed markdown blocks into render instructions so the uGUI renderer in-game and in the
  /// Unity test scene share identical layout rules (font sizes, link prefixes, link actions).
  /// </summary>
  public static class MarkdownRenderPlanner
  {
    public const int ParagraphFontSize = 16;
    public const int CodeFontSize = 14;
    public const string DefaultLinkPrefix = "  ↗ ";
    public const string BulletLinkPrefix = "  • ↗ ";
    public const string BulletPrefix = "  • ";
    public const string VideoLinkPrefix = "  ▶ ";
    public const string InlineLinkColorTag = "<color=#78B8FF>{0}</color>";

    public static int GetHeadingFontSize(int headingLevel)
    {
      return headingLevel == 1 ? 22 : headingLevel == 2 ? 19 : 17;
    }

    public static List<MarkdownRenderItem> Plan(IReadOnlyList<MarkdownBlock>? blocks)
    {
      var items = new List<MarkdownRenderItem>();
      if (blocks == null) return items;

      foreach (var block in blocks)
      {
        switch (block.Kind)
        {
          case MarkdownBlockKind.Heading:
            items.Add(CreateText(block.Text, GetHeadingFontSize(block.HeadingLevel), MarkdownTextStyle.Heading, block.Links));
            break;
          case MarkdownBlockKind.BulletItem:
            if (IsLinkOnlyBullet(block))
            {
              AddStandaloneLinks(items, block.Links, BulletLinkPrefix);
            }
            else
            {
              items.Add(CreateText($"{BulletPrefix}{block.Text}", ParagraphFontSize, MarkdownTextStyle.Body, block.Links));
            }

            break;
          case MarkdownBlockKind.CodeBlock:
            items.Add(new MarkdownRenderItem
            {
              Kind = MarkdownRenderItemKind.CodeBlock,
              Style = MarkdownTextStyle.Code,
              FontSize = CodeFontSize,
              Text = block.Text
            });
            break;
          case MarkdownBlockKind.MermaidDiagram:
            items.Add(new MarkdownRenderItem
            {
              Kind = MarkdownRenderItemKind.MermaidDiagram,
              Style = MarkdownTextStyle.Code,
              FontSize = CodeFontSize,
              Text = block.Text
            });
            break;
          case MarkdownBlockKind.SubReadmeLink:
            items.Add(CreateHyperlink($"{BulletPrefix}{block.Text}", block.Url, MarkdownLinkAction.OpenSubReadme));
            break;
          case MarkdownBlockKind.ExternalLink:
            var prefix = block.IsVideoLink ? VideoLinkPrefix : DefaultLinkPrefix;
            items.Add(CreateHyperlink($"{prefix}{block.Text}", block.Url, MarkdownLinkAction.OpenUrl));
            break;
          case MarkdownBlockKind.Image:
            items.Add(new MarkdownRenderItem
            {
              Kind = MarkdownRenderItemKind.Image,
              Text = block.Text,
              Url = block.Url,
              ImageWidth = block.ImageWidth
            });
            break;
          case MarkdownBlockKind.TableRow:
            if (block.Cells.Count > 0)
            {
              items.Add(new MarkdownRenderItem
              {
                Kind = MarkdownRenderItemKind.TableRow,
                Cells = block.Cells
              });
            }

            break;
          default:
            items.Add(CreateText(block.Text, ParagraphFontSize, MarkdownTextStyle.Body, block.Links));
            break;
        }
      }

      return items;
    }

    private static bool IsLinkOnlyBullet(MarkdownBlock block)
    {
      return block.Links.Count == 1 &&
             block.Text == string.Format(InlineLinkColorTag, block.Links[0].Label);
    }

    private static MarkdownRenderItem CreateText(
      string text,
      int fontSize,
      MarkdownTextStyle style,
      List<MarkdownInlineLink>? links = null)
    {
      return new MarkdownRenderItem
      {
        Kind = MarkdownRenderItemKind.Text,
        Style = style,
        FontSize = fontSize,
        Text = text,
        InlineLinks = BuildInlineLinkSpans(text, links)
      };
    }

    public static List<MarkdownInlineLinkSpan> BuildInlineLinkSpans(
      string? formattedText,
      IReadOnlyList<MarkdownInlineLink>? links)
    {
      var spans = new List<MarkdownInlineLinkSpan>();
      if (string.IsNullOrEmpty(formattedText) || links == null || links.Count == 0)
      {
        return spans;
      }

      var searchStart = 0;
      for (var i = 0; i < links.Count; i++)
      {
        var link = links[i];
        if (link == null || string.IsNullOrEmpty(link.Label))
        {
          continue;
        }

        var token = string.Format(InlineLinkColorTag, link.Label);
        var idx = formattedText!.IndexOf(token, searchStart, System.StringComparison.Ordinal);
        if (idx < 0)
        {
          idx = formattedText.IndexOf(link.Label, searchStart, System.StringComparison.Ordinal);
          if (idx < 0)
          {
            continue;
          }

          spans.Add(new MarkdownInlineLinkSpan
          {
            StartIndex = idx,
            EndIndex = idx + link.Label.Length,
            Label = link.Label,
            Url = link.Url,
            LinkAction = MarkdownDocumentParser.IsSubReadmeLink(link.Url)
              ? MarkdownLinkAction.OpenSubReadme
              : MarkdownLinkAction.OpenUrl
          });
          searchStart = idx + link.Label.Length;
          continue;
        }

        var labelStart = idx + token.IndexOf(link.Label, System.StringComparison.Ordinal);
        spans.Add(new MarkdownInlineLinkSpan
        {
          StartIndex = labelStart,
          EndIndex = labelStart + link.Label.Length,
          Label = link.Label,
          Url = link.Url,
          LinkAction = MarkdownDocumentParser.IsSubReadmeLink(link.Url)
            ? MarkdownLinkAction.OpenSubReadme
            : MarkdownLinkAction.OpenUrl
        });
        searchStart = idx + token.Length;
      }

      return spans;
    }

    private static MarkdownRenderItem CreateHyperlink(string label, string url, MarkdownLinkAction action)
    {
      return new MarkdownRenderItem
      {
        Kind = MarkdownRenderItemKind.Hyperlink,
        Text = label,
        Url = url,
        LinkAction = action
      };
    }

    private static void AddStandaloneLinks(List<MarkdownRenderItem> items, List<MarkdownInlineLink>? links, string prefix)
    {
      if (links == null) return;
      foreach (var link in links)
      {
        items.Add(CreateHyperlink(
          $"{prefix}{link.Label}",
          link.Url,
          MarkdownDocumentParser.IsSubReadmeLink(link.Url) ? MarkdownLinkAction.OpenSubReadme : MarkdownLinkAction.OpenUrl));
      }
    }
  }
}
