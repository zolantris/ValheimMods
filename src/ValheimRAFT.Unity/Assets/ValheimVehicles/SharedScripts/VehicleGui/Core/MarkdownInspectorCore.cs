using System.Collections.Generic;
using System.Text;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  /// <summary>
  /// Summarizes how <see cref="MarkdownDocumentParser"/> parsed a document so the Unity markdown tester
  /// can show the raw AST next to the rendered preview.
  /// </summary>
  public static class MarkdownInspectorCore
  {
    public const int MaxDescribedTextLength = 80;

    public static Dictionary<MarkdownBlockKind, int> CountByKind(IReadOnlyList<MarkdownBlock> blocks)
    {
      var counts = new Dictionary<MarkdownBlockKind, int>();
      foreach (var block in blocks)
      {
        counts.TryGetValue(block.Kind, out var current);
        counts[block.Kind] = current + 1;
      }

      return counts;
    }

    public static string DescribeSummary(IReadOnlyList<MarkdownBlock> blocks)
    {
      if (blocks.Count == 0) return "0 blocks";

      var counts = CountByKind(blocks);
      var sb = new StringBuilder();
      sb.Append(blocks.Count).Append(blocks.Count == 1 ? " block" : " blocks").Append(": ");
      var first = true;
      foreach (var kind in (MarkdownBlockKind[])System.Enum.GetValues(typeof(MarkdownBlockKind)))
      {
        if (!counts.TryGetValue(kind, out var count)) continue;
        if (!first) sb.Append(", ");
        sb.Append(kind).Append('=').Append(count);
        first = false;
      }

      return sb.ToString();
    }

    public static string DescribeBlock(int index, MarkdownBlock block)
    {
      var sb = new StringBuilder();
      sb.Append('[').Append(index).Append("] ").Append(block.Kind);
      if (block.Kind == MarkdownBlockKind.Heading) sb.Append(" h").Append(block.HeadingLevel);
      if (block.Kind == MarkdownBlockKind.TableRow) sb.Append(" cells=").Append(block.Cells.Count);
      if (block.IsVideoLink) sb.Append(" video");
      if (block.ImageWidth.HasValue) sb.Append(" width=").Append(block.ImageWidth.Value);
      if (block.Links.Count > 0) sb.Append(" links=").Append(block.Links.Count);
      if (!string.IsNullOrEmpty(block.Url)) sb.Append(" url=").Append(block.Url);

      var text = Truncate(block.Text.Replace('\n', ' '));
      if (text.Length > 0) sb.Append(" \"").Append(text).Append('"');
      return sb.ToString();
    }

    public static string DescribeAst(IReadOnlyList<MarkdownBlock> blocks)
    {
      var sb = new StringBuilder();
      for (var i = 0; i < blocks.Count; i++)
      {
        if (i > 0) sb.Append('\n');
        sb.Append(DescribeBlock(i, blocks[i]));
      }

      return sb.ToString();
    }

    private static string Truncate(string value)
    {
      return value.Length <= MaxDescribedTextLength
        ? value
        : value.Substring(0, MaxDescribedTextLength) + "…";
    }
  }
}
