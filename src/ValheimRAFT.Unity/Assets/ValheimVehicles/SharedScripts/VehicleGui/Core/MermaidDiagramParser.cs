using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  public enum MermaidDiagramDirection
  {
    TopDown,
    BottomTop,
    LeftRight,
    RightLeft
  }

  public sealed class MermaidDiagramNode
  {
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
  }

  public sealed class MermaidDiagramEdge
  {
    public string FromId { get; set; } = string.Empty;
    public string ToId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool IsDashed { get; set; }
    public bool HasArrow { get; set; } = true;
  }

  public sealed class MermaidDiagramGraph
  {
    public MermaidDiagramDirection Direction { get; set; } = MermaidDiagramDirection.TopDown;
    public List<MermaidDiagramNode> Nodes { get; } = new List<MermaidDiagramNode>();
    public List<MermaidDiagramEdge> Edges { get; } = new List<MermaidDiagramEdge>();

    public bool HasDashedEdges
    {
      get
      {
        for (var i = 0; i < Edges.Count; i++)
        {
          if (Edges[i].IsDashed) return true;
        }
        return false;
      }
    }
  }

  /// <summary>
  /// Pure-C# (C# 9.0 / Unity compatible) parser for Mermaid <c>flowchart</c> and <c>graph</c> blocks.
  /// Unsupported diagram types return an empty graph so callers fall back cleanly to raw code display.
  /// </summary>
  public static class MermaidDiagramParser
  {
    private static readonly Regex HeaderRegex = new(@"^(?:flowchart|graph)\s+(?<dir>TD|TB|BT|LR|RL)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex BrRegex = new(@"<br\s*/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] UnsupportedKeywords =
    {
      "sequenceDiagram",
      "classDiagram",
      "erDiagram",
      "stateDiagram",
      "stateDiagram-v2",
      "pie",
      "gantt",
      "xychart-beta",
      "gitGraph"
    };

    private static readonly string[] IgnoredPrefixes =
    {
      "%%",
      "subgraph ",
      "classDef ",
      "class ",
      "style ",
      "linkStyle ",
      "click "
    };

    public static MermaidDiagramGraph Parse(string? source)
    {
      var graph = new MermaidDiagramGraph();
      if (string.IsNullOrWhiteSpace(source)) return graph;

      var nodeMap = new Dictionary<string, MermaidDiagramNode>(StringComparer.OrdinalIgnoreCase);
      var lines = source!.Replace("\r\n", "\n").Split('\n');
      var headerChecked = false;

      for (var i = 0; i < lines.Length; i++)
      {
        var trimmed = lines[i].Trim();
        if (trimmed.Length == 0) continue;
        if (trimmed.EndsWith(";", StringComparison.Ordinal))
        {
          trimmed = trimmed.Substring(0, trimmed.Length - 1).Trim();
          if (trimmed.Length == 0) continue;
        }

        if (ShouldIgnoreLine(trimmed)) continue;

        if (!headerChecked)
        {
          headerChecked = true;
          if (IsUnsupportedDiagram(trimmed))
          {
            return new MermaidDiagramGraph();
          }

          var headerMatch = HeaderRegex.Match(trimmed);
          if (headerMatch.Success)
          {
            graph.Direction = ParseDirection(headerMatch.Groups["dir"].Value);
            continue;
          }
        }

        ParseStatement(trimmed, graph, nodeMap);
      }

      return graph;
    }

    private static void ParseStatement(
      string line,
      MermaidDiagramGraph graph,
      Dictionary<string, MermaidDiagramNode> nodeMap)
    {
      var pos = 0;
      if (!TryReadNodeToken(line, ref pos, out var currentId, out var currentLabel))
      {
        return;
      }

      RegisterNode(graph, nodeMap, currentId, currentLabel);

      while (TryReadEdgeToken(line, ref pos, out var edgeLabel, out var isDashed, out var hasArrow))
      {
        if (!TryReadNodeToken(line, ref pos, out var nextId, out var nextLabel))
        {
          break;
        }

        RegisterNode(graph, nodeMap, nextId, nextLabel);
        graph.Edges.Add(new MermaidDiagramEdge
        {
          FromId = currentId,
          ToId = nextId,
          Label = edgeLabel,
          IsDashed = isDashed,
          HasArrow = hasArrow
        });
        currentId = nextId;
      }
    }

    private static void RegisterNode(
      MermaidDiagramGraph graph,
      Dictionary<string, MermaidDiagramNode> nodeMap,
      string id,
      string? explicitLabel)
    {
      if (nodeMap.TryGetValue(id, out var existing))
      {
        if (explicitLabel != null)
        {
          existing.Label = explicitLabel;
        }
        return;
      }

      var node = new MermaidDiagramNode
      {
        Id = id,
        Label = explicitLabel ?? id
      };
      nodeMap[id] = node;
      graph.Nodes.Add(node);
    }

    private static bool TryReadNodeToken(string line, ref int pos, out string id, out string? label)
    {
      SkipWhitespace(line, ref pos);
      id = string.Empty;
      label = null;

      var start = pos;
      while (pos < line.Length)
      {
        var ch = line[pos];
        if (char.IsWhiteSpace(ch) || ch == '[' || ch == '(' || ch == '{' || ch == '|' || ch == ';')
        {
          break;
        }
        if (IsEdgeOperatorAt(line, pos))
        {
          break;
        }
        pos++;
      }

      if (pos == start) return false;
      id = line.Substring(start, pos - start).Trim();

      SkipWhitespace(line, ref pos);
      if (pos < line.Length && TryReadShapeLabel(line, ref pos, out var rawLabel))
      {
        label = NormalizeLabel(rawLabel);
      }

      return id.Length > 0;
    }

    private static bool TryReadShapeLabel(string line, ref int pos, out string rawLabel)
    {
      rawLabel = string.Empty;
      if (MatchesAt(line, pos, "(["))
      {
        return TryReadDelimited(line, ref pos, "([", "])", out rawLabel);
      }
      if (MatchesAt(line, pos, "(("))
      {
        return TryReadDelimited(line, ref pos, "((", "))", out rawLabel);
      }
      if (MatchesAt(line, pos, "{{"))
      {
        return TryReadDelimited(line, ref pos, "{{", "}}", out rawLabel);
      }
      if (MatchesAt(line, pos, "["))
      {
        return TryReadDelimited(line, ref pos, "[", "]", out rawLabel);
      }
      if (MatchesAt(line, pos, "("))
      {
        return TryReadDelimited(line, ref pos, "(", ")", out rawLabel);
      }
      if (MatchesAt(line, pos, "{"))
      {
        return TryReadDelimited(line, ref pos, "{", "}", out rawLabel);
      }
      return false;
    }

    private static bool TryReadDelimited(
      string line,
      ref int pos,
      string open,
      string close,
      out string content)
    {
      content = string.Empty;
      var i = pos + open.Length;
      var inQuotes = false;

      while (i < line.Length)
      {
        var ch = line[i];
        if (ch == '"')
        {
          inQuotes = !inQuotes;
        }
        else if (!inQuotes && MatchesAt(line, i, close))
        {
          content = line.Substring(pos + open.Length, i - (pos + open.Length));
          pos = i + close.Length;
          return true;
        }
        i++;
      }

      return false;
    }

    private static bool TryReadEdgeToken(
      string line,
      ref int pos,
      out string label,
      out bool isDashed,
      out bool hasArrow)
    {
      SkipWhitespace(line, ref pos);
      label = string.Empty;
      isDashed = false;
      hasArrow = true;

      // Infix labeled forms: -. label .->, -- label -->, == label ==>
      if (TryReadInfixLabeledEdge(line, ref pos, "-.", ".->", out var dashedLabel))
      {
        label = NormalizeLabel(dashedLabel);
        isDashed = true;
        hasArrow = true;
        return true;
      }
      if (TryReadInfixLabeledEdge(line, ref pos, "--", "-->", out var solidLabel))
      {
        label = NormalizeLabel(solidLabel);
        isDashed = false;
        hasArrow = true;
        return true;
      }
      if (TryReadInfixLabeledEdge(line, ref pos, "==", "==>", out var thickLabel))
      {
        label = NormalizeLabel(thickLabel);
        isDashed = false;
        hasArrow = true;
        return true;
      }

      if (MatchesAt(line, pos, "-.->"))
      {
        pos += 4;
        isDashed = true;
        hasArrow = true;
      }
      else if (MatchesAt(line, pos, "-.-"))
      {
        pos += 3;
        isDashed = true;
        hasArrow = false;
      }
      else if (MatchesAt(line, pos, "-->"))
      {
        pos += 3;
        isDashed = false;
        hasArrow = true;
      }
      else if (MatchesAt(line, pos, "==>"))
      {
        pos += 3;
        isDashed = false;
        hasArrow = true;
      }
      else if (MatchesAt(line, pos, "---"))
      {
        pos += 3;
        isDashed = false;
        hasArrow = false;
      }
      else
      {
        return false;
      }

      SkipWhitespace(line, ref pos);
      if (pos < line.Length && line[pos] == '|')
      {
        var endPipe = line.IndexOf('|', pos + 1);
        if (endPipe > pos)
        {
          label = NormalizeLabel(line.Substring(pos + 1, endPipe - pos - 1));
          pos = endPipe + 1;
        }
      }

      return true;
    }

    private static bool TryReadInfixLabeledEdge(
      string line,
      ref int pos,
      string startToken,
      string endToken,
      out string label)
    {
      label = string.Empty;
      if (!MatchesAt(line, pos, startToken)) return false;

      var afterStart = pos + startToken.Length;
      if (afterStart >= line.Length || !char.IsWhiteSpace(line[afterStart])) return false;

      var endIdx = line.IndexOf(endToken, afterStart, StringComparison.Ordinal);
      if (endIdx < 0) return false;

      label = line.Substring(afterStart, endIdx - afterStart).Trim();
      pos = endIdx + endToken.Length;
      return true;
    }

    private static bool IsEdgeOperatorAt(string line, int pos)
    {
      return MatchesAt(line, pos, "-->") ||
             MatchesAt(line, pos, "---") ||
             MatchesAt(line, pos, "-.->") ||
             MatchesAt(line, pos, "-.-") ||
             MatchesAt(line, pos, "==>");
    }

    private static string NormalizeLabel(string raw)
    {
      var trimmed = raw.Trim();
      if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[trimmed.Length - 1] == '"')
      {
        trimmed = trimmed.Substring(1, trimmed.Length - 2);
      }

      trimmed = trimmed.Replace("\\n", "\n");
      trimmed = BrRegex.Replace(trimmed, "\n");
      return trimmed
        .Replace("&amp;", "&")
        .Replace("&lt;", "<")
        .Replace("&gt;", ">")
        .Replace("&quot;", "\"")
        .Replace("&#39;", "'")
        .Trim();
    }

    private static bool ShouldIgnoreLine(string trimmed)
    {
      if (string.Equals(trimmed, "end", StringComparison.OrdinalIgnoreCase)) return true;
      for (var i = 0; i < IgnoredPrefixes.Length; i++)
      {
        if (trimmed.StartsWith(IgnoredPrefixes[i], StringComparison.OrdinalIgnoreCase)) return true;
      }
      return false;
    }

    private static bool IsUnsupportedDiagram(string trimmed)
    {
      for (var i = 0; i < UnsupportedKeywords.Length; i++)
      {
        var kw = UnsupportedKeywords[i];
        if (string.Equals(trimmed, kw, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(kw + " ", StringComparison.OrdinalIgnoreCase))
        {
          return true;
        }
      }
      return false;
    }

    private static MermaidDiagramDirection ParseDirection(string dir)
    {
      switch (dir.ToUpperInvariant())
      {
        case "BT":
          return MermaidDiagramDirection.BottomTop;
        case "LR":
          return MermaidDiagramDirection.LeftRight;
        case "RL":
          return MermaidDiagramDirection.RightLeft;
        default:
          return MermaidDiagramDirection.TopDown;
      }
    }

    private static bool MatchesAt(string text, int index, string token)
    {
      if (index + token.Length > text.Length) return false;
      for (var i = 0; i < token.Length; i++)
      {
        if (text[index + i] != token[i]) return false;
      }
      return true;
    }

    private static void SkipWhitespace(string text, ref int pos)
    {
      while (pos < text.Length && char.IsWhiteSpace(text[pos]))
      {
        pos++;
      }
    }
  }
}
