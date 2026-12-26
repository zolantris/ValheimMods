using System;
using System.Collections.Generic;
using System.Text;

#nullable enable
namespace Zolantris.ModUtils
{
  public enum MermaidFlowDirection
  {
    TopDown,
    LeftRight
  }

  public sealed class MermaidNode
  {
    public string Id { get; }
    public string Label { get; }

    public MermaidNode(string id, string label)
    {
      Id = id ?? string.Empty;
      Label = label ?? string.Empty;
    }
  }

  public sealed class MermaidEdge
  {
    public string FromId { get; }
    public string ToId { get; }
    public string? Label { get; }

    public MermaidEdge(string fromId, string toId, string? label = null)
    {
      FromId = fromId ?? string.Empty;
      ToId = toId ?? string.Empty;
      Label = label;
    }
  }

  /// <summary>
  /// Lightweight, Unity-compatible (C# 9.0) Mermaid flowchart builder shared across mods.
  /// </summary>
  public sealed class MermaidDiagramBuilder
  {
    private readonly MermaidFlowDirection _direction;
    private readonly List<MermaidNode> _nodes = new List<MermaidNode>();
    private readonly Dictionary<string, string> _sanitizedIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<MermaidEdge> _edges = new List<MermaidEdge>();

    public MermaidDiagramBuilder(MermaidFlowDirection direction = MermaidFlowDirection.TopDown)
    {
      _direction = direction;
    }

    public IReadOnlyList<MermaidNode> Nodes
    {
      get { return _nodes; }
    }

    public IReadOnlyList<MermaidEdge> Edges
    {
      get { return _edges; }
    }

    public string AddNode(string key, string label)
    {
      if (string.IsNullOrWhiteSpace(key)) return string.Empty;
      var trimmedKey = key.Trim();
      if (_sanitizedIds.TryGetValue(trimmedKey, out var existing))
      {
        return existing;
      }

      var nodeId = SanitizeId(trimmedKey);
      _sanitizedIds[trimmedKey] = nodeId;
      _nodes.Add(new MermaidNode(nodeId, label ?? trimmedKey));
      return nodeId;
    }

    public void AddEdge(string fromKey, string toKey, string? label = null)
    {
      if (string.IsNullOrWhiteSpace(fromKey) || string.IsNullOrWhiteSpace(toKey)) return;
      var fromId = ResolveOrSanitizeId(fromKey.Trim());
      var toId = ResolveOrSanitizeId(toKey.Trim());
      _edges.Add(new MermaidEdge(fromId, toId, string.IsNullOrWhiteSpace(label) ? null : label!.Trim()));
    }

    public string Build()
    {
      var sb = new StringBuilder();
      sb.AppendLine(_direction == MermaidFlowDirection.LeftRight ? "flowchart LR" : "flowchart TD");

      for (var i = 0; i < _nodes.Count; i++)
      {
        var node = _nodes[i];
        sb.Append("  ")
          .Append(node.Id)
          .Append("[\"")
          .Append(EscapeLabel(node.Label))
          .AppendLine("\"]");
      }

      for (var i = 0; i < _edges.Count; i++)
      {
        var edge = _edges[i];
        sb.Append("  ").Append(edge.FromId);
        if (!string.IsNullOrEmpty(edge.Label))
        {
          sb.Append(" -->|")
            .Append(EscapeLabel(edge.Label!))
            .Append("| ");
        }
        else
        {
          sb.Append(" --> ");
        }

        sb.AppendLine(edge.ToId);
      }

      return sb.ToString().TrimEnd();
    }

    public static string SanitizeId(string? raw)
    {
      if (string.IsNullOrWhiteSpace(raw)) return "node";
      var sb = new StringBuilder(raw!.Length);
      for (var i = 0; i < raw.Length; i++)
      {
        var ch = raw[i];
        sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
      }

      return sb.Length == 0 ? "node" : sb.ToString();
    }

    public static string EscapeLabel(string? raw)
    {
      if (string.IsNullOrEmpty(raw)) return string.Empty;
      return raw!.Replace("\"", "'");
    }

    private string ResolveOrSanitizeId(string key)
    {
      if (_sanitizedIds.TryGetValue(key, out var existing))
      {
        return existing;
      }

      return SanitizeId(key);
    }
  }
}
