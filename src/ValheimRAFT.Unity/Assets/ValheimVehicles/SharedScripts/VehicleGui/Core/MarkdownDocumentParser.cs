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
  MermaidDiagram,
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
  public string CodeLanguage { get; set; } = string.Empty;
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
  private static readonly Regex HtmlStrongRegex = new(@"<(?:strong|b)\b[^>]*>(?<text>.*?)</(?:strong|b)>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
  private static readonly Regex HtmlEmRegex = new(@"<(?:em|i)\b[^>]*>(?<text>.*?)</(?:em|i)>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
  private static readonly Regex HtmlCodeRegex = new(@"<code\b[^>]*>(?<text>.*?)</code>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
  private static readonly Regex HorizontalWhitespaceRegex = new(@"[ \t]+", RegexOptions.Compiled);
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
    var codeFenceLanguage = string.Empty;
    var codeLines = new List<string>();
    var pendingKind = (MarkdownBlockKind?)null;
    var pendingText = new List<string>();
    string? pendingAlertPrefix = null;

    void FlushPending()
    {
      if (pendingKind.HasValue && pendingText.Count > 0)
      {
        blocks.Add(CreateFormattedBlock(pendingKind.Value, string.Join(" ", pendingText)));
      }
      pendingKind = null;
      pendingText.Clear();
    }

    void FlushAlertIfUnconsumed()
    {
      if (pendingAlertPrefix != null)
      {
        blocks.Add(CreateFormattedBlock(MarkdownBlockKind.Paragraph, pendingAlertPrefix.TrimEnd()));
        pendingAlertPrefix = null;
      }
    }

    foreach (var rawLine in lines)
    {
      var trimmed = rawLine.Trim();
      if (trimmed.StartsWith("```", StringComparison.Ordinal))
      {
        FlushPending();
        FlushAlertIfUnconsumed();
        if (inCodeBlock)
        {
          blocks.Add(CreateCodeOrMermaidBlock(codeFenceLanguage, codeLines));
          codeLines.Clear();
          codeFenceLanguage = string.Empty;
          inCodeBlock = false;
        }
        else
        {
          codeFenceLanguage = trimmed.Substring(3).Trim();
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

      if (IsHorizontalRule(trimmed))
      {
        FlushPending();
        FlushAlertIfUnconsumed();
        continue;
      }

      if (trimmed.StartsWith(">", StringComparison.Ordinal))
      {
        var quoteContent = trimmed.Length > 1 && trimmed[1] == ' '
          ? trimmed.Substring(2).Trim()
          : trimmed.Substring(1).Trim();
        if (TryNormalizeAlertMarker(quoteContent, out var alertLabel))
        {
          FlushPending();
          pendingAlertPrefix = alertLabel;
          continue;
        }

        if (string.IsNullOrWhiteSpace(quoteContent))
        {
          FlushPending();
          continue;
        }

        trimmed = pendingAlertPrefix != null
          ? $"{pendingAlertPrefix} {quoteContent}"
          : quoteContent;
        pendingAlertPrefix = null;
      }
      else
      {
        FlushAlertIfUnconsumed();
      }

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

      // Markdown pipe table row: | col1 | col2 | (checked before standalone <img> so cells with <img> parse cleanly)
      if (trimmed.StartsWith("|", StringComparison.Ordinal) && trimmed.EndsWith("|", StringComparison.Ordinal))
      {
        FlushPending();
        if (IsPipeTableSeparator(trimmed))
        {
          if (blocks.Count > 0 && blocks[blocks.Count - 1].Kind == MarkdownBlockKind.TableRow)
          {
            var prevCells = blocks[blocks.Count - 1].Cells;
            for (var ci = 0; ci < prevCells.Count; ci++)
            {
              prevCells[ci].IsHeader = true;
            }
          }
          continue;
        }

        var pipeCells = trimmed.Trim('|').Split('|');
        var rowBlock = new MarkdownBlock { Kind = MarkdownBlockKind.TableRow };
        foreach (var rawCell in pipeCells)
        {
          rowBlock.Cells.Add(ParseTableCell(rawCell.Trim(), isHeader: false));
        }
        if (rowBlock.Cells.Count > 0) blocks.Add(rowBlock);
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

      if (TryParseHeading(trimmed, out var headingLevel, out var headingText))
      {
        FlushPending();
        blocks.Add(CreateFormattedBlock(MarkdownBlockKind.Heading, headingText, headingLevel));
        continue;
      }

      if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
      {
        FlushPending();
        pendingKind = MarkdownBlockKind.BulletItem;
        pendingText.Add(trimmed.Substring(2).Trim());
        continue;
      }

      if (IsOrderedListItem(trimmed))
      {
        FlushPending();
        pendingKind = MarkdownBlockKind.Paragraph;
        pendingText.Add(trimmed);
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
    FlushAlertIfUnconsumed();

    if (inCodeBlock && codeLines.Count > 0)
    {
      blocks.Add(CreateCodeOrMermaidBlock(codeFenceLanguage, codeLines));
    }

    return blocks;
  }

  private static MarkdownBlock CreateCodeOrMermaidBlock(string language, List<string> codeLines)
  {
    var isMermaid = string.Equals(language, "mermaid", StringComparison.OrdinalIgnoreCase);
    return new MarkdownBlock
    {
      Kind = isMermaid ? MarkdownBlockKind.MermaidDiagram : MarkdownBlockKind.CodeBlock,
      CodeLanguage = language,
      Text = string.Join("\n", codeLines)
    };
  }

  private static MarkdownBlock CreateFormattedBlock(MarkdownBlockKind kind, string rawText, int headingLevel = 0)
  {
    var links = new List<MarkdownInlineLink>();
    var withLinks = InlineLinkRegex.Replace(rawText, m =>
    {
      var label = m.Groups["label"].Value.Trim();
      var url = m.Groups["url"].Value.Trim();
      if (url.StartsWith("#", StringComparison.Ordinal))
      {
        return label;
      }
      links.Add(new MarkdownInlineLink { Label = label, Url = url });
      return $"<color=#78B8FF>{label}</color>";
    });

    var formatted = BoldRegex.Replace(withLinks, "<b>${text}</b>");
    formatted = ItalicUnderscoreRegex.Replace(formatted, "<i>${text}</i>");
    formatted = InlineCodeRegex.Replace(formatted, "<color=#9BE7A8>${text}</color>");
    formatted = DecodeBasicHtmlEntities(formatted)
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
      block.Cells.Add(ParseTableCell(inner, isHeader));
    }

    return block;
  }

  private static MarkdownTableCell ParseTableCell(string inner, bool isHeader)
  {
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

    var normalized = HtmlBrRegex.Replace(inner, "\n");
    normalized = HtmlStrongRegex.Replace(normalized, "**${text}**");
    normalized = HtmlEmRegex.Replace(normalized, "_${text}_");
    normalized = HtmlCodeRegex.Replace(normalized, "`${text}`");
    normalized = HtmlTagStripRegex.Replace(normalized, string.Empty);
    normalized = DecodeBasicHtmlEntities(normalized);
    normalized = HorizontalWhitespaceRegex.Replace(normalized, " ").Trim();

    cell.Text = FormatCellText(normalized);
    return cell;
  }

  private static string DecodeBasicHtmlEntities(string text)
  {
    return text
      .Replace("&amp;", "&")
      .Replace("&lt;", "<")
      .Replace("&gt;", ">")
      .Replace("&quot;", "\"")
      .Replace("&#39;", "'");
  }

  private static bool TryParseHeading(string line, out int level, out string text)
  {
    var count = 0;
    while (count < line.Length && count < 6 && line[count] == '#')
    {
      count++;
    }

    if (count > 0 && count < line.Length && line[count] == ' ')
    {
      level = count;
      text = line.Substring(count + 1).Trim();
      return true;
    }

    level = 0;
    text = string.Empty;
    return false;
  }

  private static bool IsHorizontalRule(string line)
  {
    if (line.Length < 3) return false;
    var marker = '\0';
    var count = 0;
    for (var i = 0; i < line.Length; i++)
    {
      var c = line[i];
      if (c == ' ') continue;
      if (c != '-' && c != '*' && c != '_') return false;
      if (marker == '\0') marker = c;
      else if (c != marker) return false;
      count++;
    }

    return count >= 3;
  }

  private static bool IsOrderedListItem(string line)
  {
    var i = 0;
    while (i < line.Length && char.IsDigit(line[i]))
    {
      i++;
    }

    return i > 0 && i + 1 < line.Length && line[i] == '.' && line[i + 1] == ' ';
  }

  private static bool TryNormalizeAlertMarker(string text, out string prefix)
  {
    switch (text.ToUpperInvariant())
    {
      case "[!NOTE]":
        prefix = "**Note:**";
        return true;
      case "[!TIP]":
        prefix = "**Tip:**";
        return true;
      case "[!IMPORTANT]":
        prefix = "**Important:**";
        return true;
      case "[!WARNING]":
        prefix = "**Warning:**";
        return true;
      case "[!CAUTION]":
        prefix = "**Caution:**";
        return true;
      default:
        prefix = string.Empty;
        return false;
    }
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
