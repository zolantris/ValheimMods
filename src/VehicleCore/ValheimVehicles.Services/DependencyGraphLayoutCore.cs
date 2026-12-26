using System;
using System.Collections.Generic;
using UnityEngine;

#nullable enable
namespace ValheimVehicles.Services;

public sealed class DependencyGraphLayoutOptions
{
  public float NodeWidth { get; set; } = 236f;
  public float NodeHeight { get; set; } = 86f;
  public float HorizontalGap { get; set; } = 24f;
  public float VerticalGap { get; set; } = 56f;
  public float RowWrapGap { get; set; } = 24f;
  public float Padding { get; set; } = 24f;
  public int MaxNodesPerRow { get; set; } = 4;
  public bool ReduceTransitiveEdges { get; set; } = true;
}

public sealed class DependencyGraphNodeLayout
{
  public BinaryVersionReport Report { get; set; } = new();
  public int Tier { get; set; }
  public int VisualRow { get; set; }
  public int Column { get; set; }
  public float X { get; set; }
  public float Y { get; set; }
  public float Width { get; set; }
  public float Height { get; set; }
  public bool IsDetected { get; set; }
  public bool IsBreakRoot { get; set; }
  public bool IsTreeBroken => IsBreakRoot || MissingUpstreamDependencies.Count > 0;
  public List<string> MissingUpstreamDependencies { get; } = new();

  public float CenterX => X + Width * 0.5f;
  public float TopPortY => Y;
  public float BottomPortY => Y + Height;
}

public sealed class DependencyGraphEdgeLayout
{
  public string FromAssembly { get; set; } = string.Empty;
  public string ToAssembly { get; set; } = string.Empty;
  public float StartX { get; set; }
  public float StartY { get; set; }
  public float EndX { get; set; }
  public float EndY { get; set; }
  public float MidX { get; set; }
  public float MidY { get; set; }
  public float Length { get; set; }
  public float AngleDeg { get; set; }
  public bool IsBroken { get; set; }
  public bool IsInactive { get; set; }
}

public sealed class DependencyGraphLayout
{
  public float CanvasWidth { get; set; }
  public float CanvasHeight { get; set; }
  public int DetectedCount { get; set; }
  public int NotInstalledCount { get; set; }
  public int MissingCount { get; set; }
  public int OutdatedCount { get; set; }
  public int ImpactedNodeCount { get; set; }
  public List<string> MissingRootAssemblies { get; } = new();
  public bool HasTreeBreak => MissingRootAssemblies.Count > 0 || ImpactedNodeCount > 0;
  public List<DependencyGraphNodeLayout> Nodes { get; } = new();
  public List<DependencyGraphEdgeLayout> Edges { get; } = new();
}

public sealed class DependencyGraphHighlightSet
{
  public bool HasSelection { get; set; }
  public string SelectedAssembly { get; set; } = string.Empty;
  public HashSet<string> HighlightedNodes { get; } = new(StringComparer.OrdinalIgnoreCase);
  public HashSet<int> HighlightedEdgeIndices { get; } = new();
}

/// <summary>
/// Pure-C# layered DAG layout engine for rendering mod dependency nodes and edges in Unity uGUI.
/// Coordinates use top-left origin (X right, Y down); <see cref="DependencyGraphEdgeLayout.AngleDeg"/>
/// is expressed in Unity UI space (+Y up) so it can be passed directly to <c>Quaternion.Euler(0, 0, AngleDeg)</c>.
/// </summary>
public static class DependencyGraphLayoutCore
{
  public static DependencyGraphLayout BuildLayout(
    IReadOnlyList<BinaryVersionReport>? reports,
    DependencyGraphLayoutOptions? options = null)
  {
    var opts = options ?? new DependencyGraphLayoutOptions();
    var layout = new DependencyGraphLayout();
    if (reports == null || reports.Count == 0)
    {
      layout.CanvasWidth = opts.Padding * 2f;
      layout.CanvasHeight = opts.Padding * 2f;
      return layout;
    }

    var maxPerRow = Math.Max(1, opts.MaxNodesPerRow);
    var nodeWidth = Math.Max(40f, opts.NodeWidth);
    var nodeHeight = Math.Max(24f, opts.NodeHeight);
    var hGap = Math.Max(0f, opts.HorizontalGap);
    var vGap = Math.Max(0f, opts.VerticalGap);
    var wrapGap = Math.Max(0f, opts.RowWrapGap);
    var padding = Math.Max(0f, opts.Padding);

    // Group valid reports by TreeDepth tier (foundation = 0 at top -> core -> add-ons).
    var tiers = new SortedDictionary<int, List<BinaryVersionReport>>();
    var byName = new Dictionary<string, BinaryVersionReport>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < reports.Count; i++)
    {
      var report = reports[i];
      if (report == null || string.IsNullOrWhiteSpace(report.AssemblyName)) continue;
      if (byName.ContainsKey(report.AssemblyName)) continue;
      byName[report.AssemblyName] = report;

      var tier = Math.Max(0, report.TreeDepth);
      if (!tiers.TryGetValue(tier, out var bucket))
      {
        bucket = new List<BinaryVersionReport>();
        tiers[tier] = bucket;
      }

      bucket.Add(report);
    }

    if (byName.Count == 0)
    {
      layout.CanvasWidth = padding * 2f;
      layout.CanvasHeight = padding * 2f;
      return layout;
    }

    // Build visual rows (wrapping wide tiers into sub-rows of at most maxPerRow).
    var visualRows = new List<(int Tier, bool IsContinuation, List<BinaryVersionReport> Items)>();
    var maxCols = 1;
    foreach (var kvp in tiers)
    {
      var bucket = kvp.Value;
      bucket.Sort((a, b) =>
      {
        var reqCmp = a.IsOptional.CompareTo(b.IsOptional);
        if (reqCmp != 0) return reqCmp;
        return string.Compare(a.AssemblyName, b.AssemblyName, StringComparison.OrdinalIgnoreCase);
      });

      for (var offset = 0; offset < bucket.Count; offset += maxPerRow)
      {
        var count = Math.Min(maxPerRow, bucket.Count - offset);
        var slice = bucket.GetRange(offset, count);
        visualRows.Add((kvp.Key, offset > 0, slice));
        if (count > maxCols) maxCols = count;
      }
    }

    var contentWidth = maxCols * nodeWidth + (maxCols - 1) * hGap;
    layout.CanvasWidth = contentWidth + padding * 2f;

    var nodeByName = new Dictionary<string, DependencyGraphNodeLayout>(StringComparer.OrdinalIgnoreCase);
    var cursorY = padding;
    for (var rowIndex = 0; rowIndex < visualRows.Count; rowIndex++)
    {
      var (tier, isContinuation, rowItems) = visualRows[rowIndex];
      if (rowIndex > 0)
      {
        cursorY += isContinuation ? wrapGap : vGap;
      }

      var rowWidth = rowItems.Count * nodeWidth + (rowItems.Count - 1) * hGap;
      var startX = padding + (contentWidth - rowWidth) * 0.5f;

      for (var col = 0; col < rowItems.Count; col++)
      {
        var report = rowItems[col];
        var node = new DependencyGraphNodeLayout
        {
          Report = report,
          Tier = tier,
          VisualRow = rowIndex,
          Column = col,
          X = startX + col * (nodeWidth + hGap),
          Y = cursorY,
          Width = nodeWidth,
          Height = nodeHeight,
          IsDetected = report.Status == BinaryVersionStatus.Ok || report.Status == BinaryVersionStatus.Outdated,
          IsBreakRoot = report.Status == BinaryVersionStatus.Missing
        };
        layout.Nodes.Add(node);
        nodeByName[report.AssemblyName] = node;
      }

      cursorY += nodeHeight;
    }

    layout.CanvasHeight = cursorY + padding;

    // Build adjacency map: dependency -> dependents
    var adjacency = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    var rawEdges = new List<(string From, string To)>();
    for (var i = 0; i < layout.Nodes.Count; i++)
    {
      var target = layout.Nodes[i].Report;
      if (target.Dependencies == null) continue;

      for (var d = 0; d < target.Dependencies.Count; d++)
      {
        var depName = target.Dependencies[d];
        if (string.IsNullOrWhiteSpace(depName) || !nodeByName.ContainsKey(depName)) continue;
        if (string.Equals(depName, target.AssemblyName, StringComparison.OrdinalIgnoreCase)) continue;

        if (!adjacency.TryGetValue(depName, out var list))
        {
          list = new List<string>();
          adjacency[depName] = list;
        }

        if (!list.Contains(target.AssemblyName))
        {
          list.Add(target.AssemblyName);
          rawEdges.Add((depName, target.AssemblyName));
        }
      }
    }

    AnalyzeTreeHealth(layout, nodeByName);

    for (var i = 0; i < rawEdges.Count; i++)
    {
      var (fromName, toName) = rawEdges[i];
      if (opts.ReduceTransitiveEdges && IsTransitivelyReachable(fromName, toName, adjacency))
      {
        continue;
      }

      var fromNode = nodeByName[fromName];
      var toNode = nodeByName[toName];
      var edge = CreateEdgeLayout(fromNode, toNode);
      edge.IsBroken = fromNode.IsTreeBroken || (toNode.IsDetected && !fromNode.IsDetected);
      edge.IsInactive = !edge.IsBroken && (!fromNode.IsDetected || !toNode.IsDetected);
      layout.Edges.Add(edge);
    }

    return layout;
  }

  private static void AnalyzeTreeHealth(
    DependencyGraphLayout layout,
    Dictionary<string, DependencyGraphNodeLayout> nodeByName)
  {
    var missingRootsSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < layout.Nodes.Count; i++)
    {
      var node = layout.Nodes[i];
      switch (node.Report.Status)
      {
        case BinaryVersionStatus.Ok:
          layout.DetectedCount++;
          break;
        case BinaryVersionStatus.Outdated:
          layout.DetectedCount++;
          layout.OutdatedCount++;
          break;
        case BinaryVersionStatus.NotInstalled:
          layout.NotInstalledCount++;
          break;
        case BinaryVersionStatus.Missing:
          layout.MissingCount++;
          missingRootsSet.Add(node.Report.AssemblyName);
          break;
      }
    }

    var cache = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    List<string> CollectMissingUpstream(DependencyGraphNodeLayout node)
    {
      var name = node.Report.AssemblyName;
      if (cache.TryGetValue(name, out var cached)) return cached;
      if (!visiting.Add(name)) return new List<string>();

      var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var deps = node.Report.Dependencies;
      if (deps != null)
      {
        for (var i = 0; i < deps.Count; i++)
        {
          var depName = deps[i];
          if (string.IsNullOrWhiteSpace(depName) ||
              string.Equals(depName, name, StringComparison.OrdinalIgnoreCase))
          {
            continue;
          }

          if (!nodeByName.TryGetValue(depName, out var depNode))
          {
            if (node.IsDetected || !node.Report.IsOptional)
            {
              missing.Add(depName);
              missingRootsSet.Add(depName);
            }

            continue;
          }

          if (depNode.IsBreakRoot)
          {
            missing.Add(depNode.Report.AssemblyName);
          }
          else if (node.IsDetected && !depNode.IsDetected)
          {
            missing.Add(depNode.Report.AssemblyName);
            missingRootsSet.Add(depNode.Report.AssemblyName);
          }

          var upstreamMissing = CollectMissingUpstream(depNode);
          for (var u = 0; u < upstreamMissing.Count; u++)
          {
            missing.Add(upstreamMissing[u]);
          }
        }
      }

      visiting.Remove(name);
      var sorted = new List<string>(missing);
      sorted.Sort(StringComparer.OrdinalIgnoreCase);
      cache[name] = sorted;
      return sorted;
    }

    for (var i = 0; i < layout.Nodes.Count; i++)
    {
      var node = layout.Nodes[i];
      var upstream = CollectMissingUpstream(node);
      if (upstream.Count > 0)
      {
        node.MissingUpstreamDependencies.AddRange(upstream);
        if (!node.IsBreakRoot)
        {
          layout.ImpactedNodeCount++;
        }
      }
    }

    var sortedRoots = new List<string>(missingRootsSet);
    sortedRoots.Sort(StringComparer.OrdinalIgnoreCase);
    layout.MissingRootAssemblies.AddRange(sortedRoots);
  }

  public static DependencyGraphEdgeLayout CreateEdgeLayout(
    DependencyGraphNodeLayout fromNode,
    DependencyGraphNodeLayout toNode)
  {
    var x1 = fromNode.CenterX;
    var y1 = fromNode.BottomPortY;
    var x2 = toNode.CenterX;
    var y2 = toNode.TopPortY;

    var dx = x2 - x1;
    var dyUi = y1 - y2; // Unity UI Y increases upward; layout Y increases downward.
    var length = Mathf.Sqrt(dx * dx + dyUi * dyUi);
    var angleDeg = length > 0.0001f ? Mathf.Atan2(dyUi, dx) * Mathf.Rad2Deg : 0f;

    return new DependencyGraphEdgeLayout
    {
      FromAssembly = fromNode.Report.AssemblyName,
      ToAssembly = toNode.Report.AssemblyName,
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

  public static DependencyGraphHighlightSet ComputeHighlights(
    DependencyGraphLayout? layout,
    string? selectedAssembly)
  {
    var result = new DependencyGraphHighlightSet();
    if (layout == null || string.IsNullOrWhiteSpace(selectedAssembly))
    {
      return result;
    }

    var target = selectedAssembly!.Trim();
    var exists = false;
    for (var i = 0; i < layout.Nodes.Count; i++)
    {
      if (string.Equals(layout.Nodes[i].Report.AssemblyName, target, StringComparison.OrdinalIgnoreCase))
      {
        exists = true;
        break;
      }
    }

    if (!exists) return result;

    result.HasSelection = true;
    result.SelectedAssembly = target;
    result.HighlightedNodes.Add(target);

    for (var i = 0; i < layout.Edges.Count; i++)
    {
      var edge = layout.Edges[i];
      if (string.Equals(edge.FromAssembly, target, StringComparison.OrdinalIgnoreCase) ||
          string.Equals(edge.ToAssembly, target, StringComparison.OrdinalIgnoreCase))
      {
        result.HighlightedEdgeIndices.Add(i);
        result.HighlightedNodes.Add(edge.FromAssembly);
        result.HighlightedNodes.Add(edge.ToAssembly);
      }
    }

    return result;
  }

  private static bool IsTransitivelyReachable(
    string from,
    string to,
    Dictionary<string, List<string>> adjacency)
  {
    if (!adjacency.TryGetValue(from, out var directNeighbors)) return false;

    var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { from };
    var queue = new Queue<string>();
    for (var i = 0; i < directNeighbors.Count; i++)
    {
      var neighbor = directNeighbors[i];
      if (string.Equals(neighbor, to, StringComparison.OrdinalIgnoreCase)) continue;
      if (visited.Add(neighbor))
      {
        queue.Enqueue(neighbor);
      }
    }

    while (queue.Count > 0)
    {
      var current = queue.Dequeue();
      if (!adjacency.TryGetValue(current, out var nextList)) continue;
      for (var i = 0; i < nextList.Count; i++)
      {
        var next = nextList[i];
        if (string.Equals(next, to, StringComparison.OrdinalIgnoreCase))
        {
          return true;
        }

        if (visited.Add(next))
        {
          queue.Enqueue(next);
        }
      }
    }

    return false;
  }
}
