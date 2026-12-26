using System;
using System.Collections.Generic;
using UnityEngine;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  public sealed class MermaidGraphLayoutOptions
  {
    public float NodeWidth { get; set; } = 176f;
    public float NodeHeight { get; set; } = 56f;
    public float ExtraLineHeight { get; set; } = 16f;
    public float HorizontalGap { get; set; } = 32f;
    public float VerticalGap { get; set; } = 52f;
    public float RowWrapGap { get; set; } = 20f;
    public float Padding { get; set; } = 20f;
    public int MaxNodesPerLayerLine { get; set; } = 4;
  }

  public sealed class MermaidNodeLayout
  {
    public MermaidDiagramNode Node { get; set; } = new MermaidDiagramNode();
    public int Layer { get; set; }
    public int Slot { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }

    public float CenterX
    {
      get { return X + Width * 0.5f; }
    }

    public float CenterY
    {
      get { return Y + Height * 0.5f; }
    }

    public float TopPortY
    {
      get { return Y; }
    }

    public float BottomPortY
    {
      get { return Y + Height; }
    }

    public float LeftPortX
    {
      get { return X; }
    }

    public float RightPortX
    {
      get { return X + Width; }
    }
  }

  public sealed class MermaidEdgeLayout
  {
    public MermaidDiagramEdge Edge { get; set; } = new MermaidDiagramEdge();
    public float StartX { get; set; }
    public float StartY { get; set; }
    public float EndX { get; set; }
    public float EndY { get; set; }
    public float MidX { get; set; }
    public float MidY { get; set; }
    public float Length { get; set; }
    public float AngleDeg { get; set; }
  }

  public sealed class MermaidGraphLayout
  {
    public MermaidDiagramDirection Direction { get; set; } = MermaidDiagramDirection.TopDown;
    public float CanvasWidth { get; set; }
    public float CanvasHeight { get; set; }
    public List<MermaidNodeLayout> Nodes { get; } = new List<MermaidNodeLayout>();
    public List<MermaidEdgeLayout> Edges { get; } = new List<MermaidEdgeLayout>();
  }

  /// <summary>
  /// Pure-C# (C# 9.0 / Unity compatible) layered layout engine for <see cref="MermaidDiagramGraph"/>.
  /// Coordinates use top-left origin (X right, Y down); <see cref="MermaidEdgeLayout.AngleDeg"/> is in Unity UI
  /// space (+Y up) for direct use with <c>Quaternion.Euler(0, 0, AngleDeg)</c>.
  /// </summary>
  public static class MermaidGraphLayoutCore
  {
    public static MermaidGraphLayout BuildLayout(
      MermaidDiagramGraph? graph,
      MermaidGraphLayoutOptions? options = null)
    {
      var opts = options ?? new MermaidGraphLayoutOptions();
      var padding = Math.Max(0f, opts.Padding);
      var layout = new MermaidGraphLayout
      {
        Direction = graph != null ? graph.Direction : MermaidDiagramDirection.TopDown,
        CanvasWidth = padding * 2f,
        CanvasHeight = padding * 2f
      };

      if (graph == null || graph.Nodes.Count == 0)
      {
        return layout;
      }

      var maxPerLine = Math.Max(1, opts.MaxNodesPerLayerLine);
      var nodeWidth = Math.Max(48f, opts.NodeWidth);
      var baseNodeHeight = Math.Max(28f, opts.NodeHeight);
      var extraLineHeight = Math.Max(0f, opts.ExtraLineHeight);
      var hGap = Math.Max(0f, opts.HorizontalGap);
      var vGap = Math.Max(0f, opts.VerticalGap);
      var wrapGap = Math.Max(0f, opts.RowWrapGap);

      var layerByNode = AssignLayers(graph);
      var grouped = new SortedDictionary<int, List<MermaidDiagramNode>>();
      var maxLayer = 0;

      for (var i = 0; i < graph.Nodes.Count; i++)
      {
        var node = graph.Nodes[i];
        var layer = layerByNode[node.Id];
        if (layer > maxLayer) maxLayer = layer;
        if (!grouped.TryGetValue(layer, out var bucket))
        {
          bucket = new List<MermaidDiagramNode>();
          grouped[layer] = bucket;
        }
        bucket.Add(node);
      }

      var orderedLayers = new List<List<MermaidDiagramNode>>();
      var reverse = graph.Direction == MermaidDiagramDirection.BottomTop ||
                    graph.Direction == MermaidDiagramDirection.RightLeft;

      if (reverse)
      {
        for (var l = maxLayer; l >= 0; l--)
        {
          if (grouped.TryGetValue(l, out var bucket)) orderedLayers.Add(bucket);
        }
      }
      else
      {
        foreach (var kvp in grouped)
        {
          orderedLayers.Add(kvp.Value);
        }
      }

      var isHorizontal = graph.Direction == MermaidDiagramDirection.LeftRight ||
                         graph.Direction == MermaidDiagramDirection.RightLeft;

      var nodeHeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
      for (var i = 0; i < graph.Nodes.Count; i++)
      {
        var n = graph.Nodes[i];
        var lineCount = CountLines(n.Label);
        nodeHeights[n.Id] = baseNodeHeight + extraLineHeight * (lineCount - 1);
      }

      var nodeById = new Dictionary<string, MermaidNodeLayout>(StringComparer.OrdinalIgnoreCase);

      if (isHorizontal)
      {
        LayoutHorizontalColumns(orderedLayers, maxPerLine, nodeWidth, nodeHeights, hGap, vGap, wrapGap, padding, layout, nodeById);
      }
      else
      {
        LayoutVerticalRows(orderedLayers, maxPerLine, nodeWidth, nodeHeights, hGap, vGap, wrapGap, padding, layout, nodeById);
      }

      for (var i = 0; i < graph.Edges.Count; i++)
      {
        var edge = graph.Edges[i];
        if (!nodeById.TryGetValue(edge.FromId, out var fromNode) ||
            !nodeById.TryGetValue(edge.ToId, out var toNode))
        {
          continue;
        }

        layout.Edges.Add(CreateEdgeLayout(fromNode, toNode, edge, graph.Direction));
      }

      return layout;
    }

    public static MermaidEdgeLayout CreateEdgeLayout(
      MermaidNodeLayout fromNode,
      MermaidNodeLayout toNode,
      MermaidDiagramEdge edge,
      MermaidDiagramDirection direction)
    {
      var isHorizontal = direction == MermaidDiagramDirection.LeftRight ||
                         direction == MermaidDiagramDirection.RightLeft;

      float x1;
      float y1;
      float x2;
      float y2;

      if (isHorizontal)
      {
        var forward = fromNode.X <= toNode.X;
        x1 = forward ? fromNode.RightPortX : fromNode.LeftPortX;
        y1 = fromNode.CenterY;
        x2 = forward ? toNode.LeftPortX : toNode.RightPortX;
        y2 = toNode.CenterY;
      }
      else
      {
        var forward = fromNode.Y <= toNode.Y;
        x1 = fromNode.CenterX;
        y1 = forward ? fromNode.BottomPortY : fromNode.TopPortY;
        x2 = toNode.CenterX;
        y2 = forward ? toNode.TopPortY : toNode.BottomPortY;
      }

      var dx = x2 - x1;
      var dyUi = y1 - y2;
      var length = Mathf.Sqrt(dx * dx + dyUi * dyUi);
      var angleDeg = length > 0.0001f ? Mathf.Atan2(dyUi, dx) * Mathf.Rad2Deg : 0f;

      return new MermaidEdgeLayout
      {
        Edge = edge,
        StartX = x1,
        StartY = y1,
        EndX = x2,
        EndY = y2,
        MidX = (x1 + x2) * 0.5f,
        MidY = (y1 + y2) * 0.5f,
        Length = length,
        AngleDeg = angleDeg
      };
    }

    private static void LayoutVerticalRows(
      List<List<MermaidDiagramNode>> orderedLayers,
      int maxPerLine,
      float nodeWidth,
      Dictionary<string, float> nodeHeights,
      float hGap,
      float vGap,
      float wrapGap,
      float padding,
      MermaidGraphLayout layout,
      Dictionary<string, MermaidNodeLayout> nodeById)
    {
      var visualRows = new List<(int LayerIndex, bool IsContinuation, List<MermaidDiagramNode> Items)>();
      var maxCols = 1;
      for (var l = 0; l < orderedLayers.Count; l++)
      {
        var bucket = orderedLayers[l];
        for (var offset = 0; offset < bucket.Count; offset += maxPerLine)
        {
          var count = Math.Min(maxPerLine, bucket.Count - offset);
          visualRows.Add((l, offset > 0, bucket.GetRange(offset, count)));
          if (count > maxCols) maxCols = count;
        }
      }

      var contentWidth = maxCols * nodeWidth + (maxCols - 1) * hGap;
      layout.CanvasWidth = contentWidth + padding * 2f;

      var cursorY = padding;
      for (var r = 0; r < visualRows.Count; r++)
      {
        var row = visualRows[r];
        if (r > 0) cursorY += row.IsContinuation ? wrapGap : vGap;

        var rowWidth = row.Items.Count * nodeWidth + (row.Items.Count - 1) * hGap;
        var startX = padding + (contentWidth - rowWidth) * 0.5f;
        var rowMaxHeight = 0f;

        for (var c = 0; c < row.Items.Count; c++)
        {
          var node = row.Items[c];
          var h = nodeHeights[node.Id];
          if (h > rowMaxHeight) rowMaxHeight = h;
          var placed = new MermaidNodeLayout
          {
            Node = node,
            Layer = row.LayerIndex,
            Slot = c,
            X = startX + c * (nodeWidth + hGap),
            Y = cursorY,
            Width = nodeWidth,
            Height = h
          };
          layout.Nodes.Add(placed);
          nodeById[node.Id] = placed;
        }

        cursorY += rowMaxHeight;
      }

      layout.CanvasHeight = cursorY + padding;
    }

    private static void LayoutHorizontalColumns(
      List<List<MermaidDiagramNode>> orderedLayers,
      int maxPerLine,
      float nodeWidth,
      Dictionary<string, float> nodeHeights,
      float hGap,
      float vGap,
      float wrapGap,
      float padding,
      MermaidGraphLayout layout,
      Dictionary<string, MermaidNodeLayout> nodeById)
    {
      var visualCols = new List<(int LayerIndex, bool IsContinuation, List<MermaidDiagramNode> Items, float TotalHeight)>();
      var maxColHeight = 0f;

      for (var l = 0; l < orderedLayers.Count; l++)
      {
        var bucket = orderedLayers[l];
        for (var offset = 0; offset < bucket.Count; offset += maxPerLine)
        {
          var count = Math.Min(maxPerLine, bucket.Count - offset);
          var slice = bucket.GetRange(offset, count);
          var colHeight = 0f;
          for (var i = 0; i < slice.Count; i++)
          {
            if (i > 0) colHeight += wrapGap;
            colHeight += nodeHeights[slice[i].Id];
          }
          if (colHeight > maxColHeight) maxColHeight = colHeight;
          visualCols.Add((l, offset > 0, slice, colHeight));
        }
      }

      layout.CanvasHeight = maxColHeight + padding * 2f;
      var cursorX = padding;

      for (var c = 0; c < visualCols.Count; c++)
      {
        var col = visualCols[c];
        if (c > 0) cursorX += col.IsContinuation ? wrapGap : hGap;

        var cursorY = padding + (maxColHeight - col.TotalHeight) * 0.5f;
        for (var s = 0; s < col.Items.Count; s++)
        {
          var node = col.Items[s];
          var h = nodeHeights[node.Id];
          var placed = new MermaidNodeLayout
          {
            Node = node,
            Layer = col.LayerIndex,
            Slot = s,
            X = cursorX,
            Y = cursorY,
            Width = nodeWidth,
            Height = h
          };
          layout.Nodes.Add(placed);
          nodeById[node.Id] = placed;
          cursorY += h + wrapGap;
        }

        cursorX += nodeWidth;
      }

      layout.CanvasWidth = cursorX + padding;
    }

    private static Dictionary<string, int> AssignLayers(MermaidDiagramGraph graph)
    {
      var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
      var outgoing = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
      var layer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

      for (var i = 0; i < graph.Nodes.Count; i++)
      {
        var id = graph.Nodes[i].Id;
        inDegree[id] = 0;
        outgoing[id] = new List<string>();
        layer[id] = 0;
      }

      for (var i = 0; i < graph.Edges.Count; i++)
      {
        var e = graph.Edges[i];
        if (string.Equals(e.FromId, e.ToId, StringComparison.OrdinalIgnoreCase)) continue;
        if (!outgoing.ContainsKey(e.FromId) || !inDegree.ContainsKey(e.ToId)) continue;
        outgoing[e.FromId].Add(e.ToId);
        inDegree[e.ToId]++;
      }

      var queue = new Queue<string>();
      for (var i = 0; i < graph.Nodes.Count; i++)
      {
        var id = graph.Nodes[i].Id;
        if (inDegree[id] == 0) queue.Enqueue(id);
      }

      var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      while (queue.Count > 0)
      {
        var current = queue.Dequeue();
        visited.Add(current);
        var nextList = outgoing[current];
        for (var i = 0; i < nextList.Count; i++)
        {
          var next = nextList[i];
          var candidateLayer = layer[current] + 1;
          if (candidateLayer > layer[next]) layer[next] = candidateLayer;
          inDegree[next]--;
          if (inDegree[next] == 0) queue.Enqueue(next);
        }
      }

      // Cycle fallback: place any remaining nodes one layer past the highest assigned layer.
      if (visited.Count < graph.Nodes.Count)
      {
        var fallbackLayer = 0;
        foreach (var id in visited)
        {
          if (layer[id] + 1 > fallbackLayer) fallbackLayer = layer[id] + 1;
        }

        for (var i = 0; i < graph.Nodes.Count; i++)
        {
          var id = graph.Nodes[i].Id;
          if (!visited.Contains(id))
          {
            layer[id] = fallbackLayer;
          }
        }
      }

      return layer;
    }

    private static int CountLines(string? text)
    {
      if (string.IsNullOrEmpty(text)) return 1;
      var count = 1;
      for (var i = 0; i < text!.Length; i++)
      {
        if (text[i] == '\n') count++;
      }
      return count;
    }
  }
}
