using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{

public enum MarkdownBlockKind
{
  Heading,
  Paragraph,
  BulletItem,
  CodeBlock,
  Image,
  ExternalLink,
  SubReadmeLink,
  TableRow
}

public sealed class MarkdownTableCell
{
  public string Text { get; set; } = string.Empty;
  public string ImageUrl { get; set; } = string.Empty;
  public string ImageAlt { get; set; } = string.Empty;
  public int? ImageWidth { get; set; }
  public bool IsHeader { get; set; }
}

public sealed class MarkdownInlineLink
{
  public string Label { get; set; } = string.Empty;
  public string Url { get; set; } = string.Empty;
}

public sealed class MarkdownBlock
{
  public MarkdownBlockKind Kind { get; set; }
  public int HeadingLevel { get; set; }
  public string Text { get; set; } = string.Empty;
  public string Url { get; set; } = string.Empty;
  public int? ImageWidth { get; set; }
  public bool IsVideoLink { get; set; }
  public List<MarkdownTableCell> Cells { get; set; } = new();
  public List<MarkdownInlineLink> Links { get; set; } = new();
}

public static class MarkdownDocumentParser
{
  public const long MaxEmbeddedImageBytes = 500 * 1024; // 500 KB

  private static readonly Regex ImageRegex = new(@"^!\[(?<alt>[^\]]*)\]\((?<url>[^)]+)\)\s*$", RegexOptions.Compiled);
  private static readonly Regex LinkOnlyRegex = new(@"^\[(?<label>[^\]]+)\]\((?<url>[^)]+)\)\s*$", RegexOptions.Compiled);
  private static readonly Regex HtmlImgRegex = new(@"<img\b[^>]*\bsrc\s*=\s*[""'](?<src>[^""']+)[""'][^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
  private static readonly Regex HtmlAttrWidthRegex = new(@"\bwidth\s*=\s*[""']?(?<w>\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
  private static readonly Regex HtmlAttrAltRegex = new(@"\balt\s*=\s*[""'](?<alt>[^""']*)[""']", RegexOptions.Compiled | RegexOptions.IgnoreCase);
  private static readonly Regex HtmlTrRegex = new(@"<tr\b[^>]*>(?<body>.*?)</tr>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
  private static readonly Regex HtmlCellRegex = new(@"<(?<tag>td|th)\b[^>]*>(?<body>.*?)</\k<tag>>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
  private static readonly Regex HtmlTagStripRegex = new(@"<[^>]+>", RegexOptions.Compiled);
  private static readonly Regex HtmlCommentRegex = new(@"<!--.*?-->", RegexOptions.Compiled | RegexOptions.Singleline);
  private static readonly Regex InlineLinkRegex = new(@"\[(?<label>[^\]]+)\]\((?<url>[^)]+)\)", RegexOptions.Compiled);
  private static readonly Regex BoldRegex = new(@"\*\*(?<text>.+?)\*\*", RegexOptions.Compiled);
  private static readonly Regex ItalicUnderscoreRegex = new(@"(?<!\w)_(?<text>[^_]+)_(?!\w)", RegexOptions.Compiled);
  private static readonly Regex InlineCodeRegex = new(@"`(?<text>[^`]+)`", RegexOptions.Compiled);
  private static readonly Regex HtmlBrRegex = new(@"<br\s*/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
  private static readonly Regex TableWrapperTagRegex = new(@"^</?(table|thead|tbody|tfoot|tr|td|th)\b[^>]*>$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

  public static bool CanEmbedImage(long? contentLengthBytes)
  {
    return contentLengthBytes.HasValue && contentLengthBytes.Value > 0 && contentLengthBytes.Value <= MaxEmbeddedImageBytes;
  }

  public static bool IsVideoUrl(string? url)
  {
    if (string.IsNullOrWhiteSpace(url)) return false;
    var lower = url.ToLowerInvariant();
    return lower.Contains("youtube.com/") ||
           lower.Contains("youtu.be/") ||
           lower.Contains("vimeo.com/") ||
           lower.EndsWith(".mp4") ||
           lower.EndsWith(".webm");
  }

  public static bool IsSubReadmeLink(string? url)
  {
    if (string.IsNullOrWhiteSpace(url)) return false;
    var trimmed = url.Trim();
    return !trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
           !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
           trimmed.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
  }

  public static List<MarkdownBlock> Parse(string? markdown)
  {
    var blocks = new List<MarkdownBlock>();
    if (string.IsNullOrWhiteSpace(markdown)) return blocks;

    var normalized = HtmlCommentRegex.Replace(markdown.Replace("\r\n", "\n"), string.Empty);
    // Pre-extract multi-line HTML <tr>...</tr> blocks into single-line sentinel tokens so line parser handles them cleanly
    var htmlRows = new List<MarkdownBlock>();
    normalized = HtmlTrRegex.Replace(normalized, match =>
    {
      var rowBlock = ParseHtmlTableRow(match.Groups["body"].Value);
      if (rowBlock.Cells.Count == 0) return string.Empty;
      var idx = htmlRows.Count;
      htmlRows.Add(rowBlock);
      return $"\n__HTML_TR_{idx}__\n";
    });

    var lines = normalized.Split('\n');
    var inCodeBlock = false;
    var codeLines = new List<string>();
    var pendingKind = (MarkdownBlockKind?)null;
    var pendingText = new List<string>();

    void FlushPending()
    {
      if (pendingKind.HasValue && pendingText.Count > 0)
      {
        blocks.Add(CreateFormattedBlock(pendingKind.Value, string.Join(" ", pendingText)));
      }
      pendingKind = null;
      pendingText.Clear();
    }

    foreach (var rawLine in lines)
    {
      var trimmed = rawLine.Trim();
      if (trimmed.StartsWith("```", StringComparison.Ordinal))
      {
        FlushPending();
        if (inCodeBlock)
        {
          blocks.Add(new MarkdownBlock
          {
            Kind = MarkdownBlockKind.CodeBlock,
            Text = string.Join("\n", codeLines)
          });
          codeLines.Clear();
          inCodeBlock = false;
        }
        else
        {
          inCodeBlock = true;
        }
        continue;
      }

      if (inCodeBlock)
      {
        codeLines.Add(rawLine);
        continue;
      }

      if (string.IsNullOrWhiteSpace(trimmed))
      {
        FlushPending();
        continue;
      }

      // Ignore Markdown reference-style comments: [//]: # (...)
      if (trimmed.StartsWith("[//]: #", StringComparison.Ordinal)) continue;

      if (trimmed.StartsWith("__HTML_TR_", StringComparison.Ordinal) && trimmed.EndsWith("__", StringComparison.Ordinal))
      {
        FlushPending();
        var numStr = trimmed.Substring(10, trimmed.Length - 12);
        if (int.TryParse(numStr, out var rowIdx) && rowIdx >= 0 && rowIdx < htmlRows.Count)
        {
          blocks.Add(htmlRows[rowIdx]);
        }
        continue;
      }

      if (TableWrapperTagRegex.IsMatch(trimmed))
      {
        FlushPending();
        continue;
      }

      var htmlImgMatch = HtmlImgRegex.Match(trimmed);
      if (htmlImgMatch.Success)
      {
        FlushPending();
        var src = htmlImgMatch.Groups["src"].Value.Trim();
        var widthMatch = HtmlAttrWidthRegex.Match(htmlImgMatch.Value);
        var altMatch = HtmlAttrAltRegex.Match(htmlImgMatch.Value);
        int? parsedWidth = widthMatch.Success && int.TryParse(widthMatch.Groups["w"].Value, out var w) ? w : null;
        blocks.Add(new MarkdownBlock
        {
          Kind = MarkdownBlockKind.Image,
          Text = altMatch.Success ? altMatch.Groups["alt"].Value.Trim() : string.Empty,
          Url = src,
          ImageWidth = parsedWidth
        });
        continue;
      }

      // Markdown pipe table row: | col1 | col2 |
      if (trimmed.StartsWith("|", StringComparison.Ordinal) && trimmed.EndsWith("|", StringComparison.Ordinal))
      {
        FlushPending();
        if (IsPipeTableSeparator(trimmed)) continue;
        var pipeCells = trimmed.Trim('|').Split('|');
        var rowBlock = new MarkdownBlock { Kind = MarkdownBlockKind.TableRow };
        foreach (var rawCell in pipeCells)
        {
          rowBlock.Cells.Add(new MarkdownTableCell { Text = FormatCellText(rawCell.Trim()) });
        }
        if (rowBlock.Cells.Count > 0) blocks.Add(rowBlock);
        continue;
      }

      if (trimmed.StartsWith("### ", StringComparison.Ordinal))
      {
        FlushPending();
        blocks.Add(CreateFormattedBlock(MarkdownBlockKind.Heading, trimmed.Substring(4).Trim(), 3));
        continue;
      }

      if (trimmed.StartsWith("## ", StringComparison.Ordinal))
      {
        FlushPending();
        blocks.Add(CreateFormattedBlock(MarkdownBlockKind.Heading, trimmed.Substring(3).Trim(), 2));
        continue;
      }

      if (trimmed.StartsWith("# ", StringComparison.Ordinal))
      {
        FlushPending();
        blocks.Add(CreateFormattedBlock(MarkdownBlockKind.Heading, trimmed.Substring(2).Trim(), 1));
        continue;
      }

      if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
      {
        FlushPending();
        pendingKind = MarkdownBlockKind.BulletItem;
        pendingText.Add(trimmed.Substring(2).Trim());
        continue;
      }

      var imgMatch = ImageRegex.Match(trimmed);
      if (imgMatch.Success)
      {
        FlushPending();
        var url = imgMatch.Groups["url"].Value.Trim();
        var alt = imgMatch.Groups["alt"].Value.Trim();
        if (IsVideoUrl(url))
        {
          blocks.Add(new MarkdownBlock
          {
            Kind = MarkdownBlockKind.ExternalLink,
            Text = string.IsNullOrWhiteSpace(alt) ? "Watch Video (External)" : alt,
            Url = url,
            IsVideoLink = true
          });
        }
        else
        {
          blocks.Add(new MarkdownBlock
          {
            Kind = MarkdownBlockKind.Image,
            Text = alt,
            Url = url
          });
        }
        continue;
      }

      var linkMatch = LinkOnlyRegex.Match(trimmed);
      if (linkMatch.Success && !pendingKind.HasValue)
      {
        var url = linkMatch.Groups["url"].Value.Trim();
        var label = linkMatch.Groups["label"].Value.Trim();
        if (IsSubReadmeLink(url))
        {
          blocks.Add(new MarkdownBlock
          {
            Kind = MarkdownBlockKind.SubReadmeLink,
            Text = label,
            Url = url
          });
        }
        else
        {
          blocks.Add(new MarkdownBlock
          {
            Kind = MarkdownBlockKind.ExternalLink,
            Text = label,
            Url = url,
            IsVideoLink = IsVideoUrl(url)
          });
        }
        continue;
      }

      if (!pendingKind.HasValue)
      {
        pendingKind = MarkdownBlockKind.Paragraph;
      }
      pendingText.Add(trimmed);
    }

    FlushPending();

    if (inCodeBlock && codeLines.Count > 0)
    {
      blocks.Add(new MarkdownBlock
      {
        Kind = MarkdownBlockKind.CodeBlock,
        Text = string.Join("\n", codeLines)
      });
    }

    return blocks;
  }

  private static MarkdownBlock CreateFormattedBlock(MarkdownBlockKind kind, string rawText, int headingLevel = 0)
  {
    var links = new List<MarkdownInlineLink>();
    var withLinks = InlineLinkRegex.Replace(rawText, m =>
    {
      var label = m.Groups["label"].Value.Trim();
      var url = m.Groups["url"].Value.Trim();
      links.Add(new MarkdownInlineLink { Label = label, Url = url });
      return $"<color=#78B8FF>{label}</color>";
    });

    var formatted = BoldRegex.Replace(withLinks, "<b>${text}</b>");
    formatted = ItalicUnderscoreRegex.Replace(formatted, "<i>${text}</i>");
    formatted = InlineCodeRegex.Replace(formatted, "<color=#9BE7A8>${text}</color>");
    formatted = formatted
      .Replace(":warning:", "⚠")
      .Replace(":brain:", "💡")
      .Replace(":information_source:", "ℹ");

    return new MarkdownBlock
    {
      Kind = kind,
      HeadingLevel = headingLevel,
      Text = formatted,
      Links = links
    };
  }

  private static MarkdownBlock ParseHtmlTableRow(string rowBody)
  {
    var block = new MarkdownBlock { Kind = MarkdownBlockKind.TableRow };
    foreach (Match cellMatch in HtmlCellRegex.Matches(rowBody))
    {
      var isHeader = string.Equals(cellMatch.Groups["tag"].Value, "th", StringComparison.OrdinalIgnoreCase);
      var inner = cellMatch.Groups["body"].Value.Trim();
      var cell = new MarkdownTableCell { IsHeader = isHeader };

      var imgMatch = HtmlImgRegex.Match(inner);
      if (imgMatch.Success)
      {
        cell.ImageUrl = imgMatch.Groups["src"].Value.Trim();
        var wMatch = HtmlAttrWidthRegex.Match(imgMatch.Value);
        if (wMatch.Success && int.TryParse(wMatch.Groups["w"].Value, out var w)) cell.ImageWidth = w;
        var altMatch = HtmlAttrAltRegex.Match(imgMatch.Value);
        cell.ImageAlt = altMatch.Success ? altMatch.Groups["alt"].Value.Trim() : string.Empty;
        inner = HtmlImgRegex.Replace(inner, string.Empty);
      }

      cell.Text = FormatCellText(HtmlTagStripRegex.Replace(HtmlBrRegex.Replace(inner, "\n"), " ").Trim());
      block.Cells.Add(cell);
    }

    return block;
  }

  private static string FormatCellText(string raw)
  {
    var withBreaks = HtmlBrRegex.Replace(raw, "\n");
    var formatted = BoldRegex.Replace(withBreaks, "<b>${text}</b>");
    formatted = ItalicUnderscoreRegex.Replace(formatted, "<i>${text}</i>");
    formatted = InlineCodeRegex.Replace(formatted, "<color=#9BE7A8>${text}</color>");
    return formatted;
  }

  private static bool IsPipeTableSeparator(string line)
  {
    for (var i = 0; i < line.Length; i++)
    {
      var c = line[i];
      if (c != '|' && c != '-' && c != ':' && c != ' ') return false;
    }

    return true;
  }
}
}
