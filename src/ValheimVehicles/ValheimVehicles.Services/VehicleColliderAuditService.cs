using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ValheimVehicles.Services;

public readonly struct ColliderAuditEntry
{
  public ColliderAuditEntry(
    int id,
    string name,
    string category,
    int layer,
    bool enabled,
    bool isTrigger,
    Bounds bounds)
  {
    Id = id;
    Name = string.IsNullOrWhiteSpace(name) ? "<unnamed>" : name;
    Category = string.IsNullOrWhiteSpace(category) ? "Unknown" : category;
    Layer = layer;
    Enabled = enabled;
    IsTrigger = isTrigger;
    Bounds = bounds;
  }

  public int Id { get; }
  public string Name { get; }
  public string Category { get; }
  public int Layer { get; }
  public bool Enabled { get; }
  public bool IsTrigger { get; }
  public Bounds Bounds { get; }
}

public readonly struct ColliderConflict
{
  public ColliderConflict(ColliderAuditEntry first, ColliderAuditEntry second, bool isOverlapping)
  {
    First = first;
    Second = second;
    IsOverlapping = isOverlapping;
  }

  public ColliderAuditEntry First { get; }
  public ColliderAuditEntry Second { get; }
  public bool IsOverlapping { get; }
}

public sealed class ColliderAuditReport
{
  public ColliderAuditReport(
    int totalCollidersScanned,
    int activePhysicalColliders,
    int totalPairsChecked,
    IReadOnlyList<ColliderConflict> conflicts,
    int overlappingConflictCount)
  {
    TotalCollidersScanned = totalCollidersScanned;
    ActivePhysicalColliders = activePhysicalColliders;
    TotalPairsChecked = totalPairsChecked;
    Conflicts = conflicts;
    OverlappingConflictCount = overlappingConflictCount;
  }

  public int TotalCollidersScanned { get; }
  public int ActivePhysicalColliders { get; }
  public int TotalPairsChecked { get; }
  public IReadOnlyList<ColliderConflict> Conflicts { get; }
  public int OverlappingConflictCount { get; }
}

/// <summary>
/// Pure C# auditor that identifies physical colliders onboard a vehicle that are not ignoring each other.
/// </summary>
public static class VehicleColliderAuditService
{
  public static ColliderAuditReport Audit(
    IReadOnlyList<ColliderAuditEntry>? entries,
    Func<int, int, bool>? areCollidersIgnored,
    Func<int, int, bool>? areLayersIgnored)
  {
    if (entries == null || entries.Count == 0)
    {
      return new ColliderAuditReport(0, 0, 0, Array.Empty<ColliderConflict>(), 0);
    }

    var active = new List<ColliderAuditEntry>(entries.Count);
    for (var i = 0; i < entries.Count; i++)
    {
      var entry = entries[i];
      if (!entry.Enabled || entry.IsTrigger) continue;
      active.Add(entry);
    }

    var conflicts = new List<ColliderConflict>();
    var overlappingCount = 0;
    var pairsChecked = 0;

    for (var i = 0; i < active.Count; i++)
    {
      var a = active[i];
      for (var j = i + 1; j < active.Count; j++)
      {
        var b = active[j];
        pairsChecked++;

        if (areLayersIgnored != null && areLayersIgnored(a.Layer, b.Layer))
        {
          continue;
        }

        if (areCollidersIgnored != null && areCollidersIgnored(a.Id, b.Id))
        {
          continue;
        }

        var isOverlapping = a.Bounds.Intersects(b.Bounds);
        if (isOverlapping)
        {
          overlappingCount++;
        }

        conflicts.Add(new ColliderConflict(a, b, isOverlapping));
      }
    }

    conflicts.Sort(CompareConflicts);

    return new ColliderAuditReport(
      entries.Count,
      active.Count,
      pairsChecked,
      conflicts,
      overlappingCount);
  }

  public static string FormatSummary(ColliderAuditReport? report, int maxEntries = 10)
  {
    if (report == null)
    {
      return "No collider audit run yet.";
    }

    if (report.ActivePhysicalColliders == 0)
    {
      return $"Scanned {report.TotalCollidersScanned} colliders (0 active physical colliders).";
    }

    var sb = new StringBuilder();
    sb.AppendLine(
      $"Scanned {report.ActivePhysicalColliders}/{report.TotalCollidersScanned} physical colliders ({report.TotalPairsChecked} pairs): {report.Conflicts.Count} non-ignored ({report.OverlappingConflictCount} overlapping).");

    if (report.Conflicts.Count == 0)
    {
      sb.Append("All active vehicle/piece colliders are properly ignoring each other.");
      return sb.ToString();
    }

    var limit = Math.Max(1, Math.Min(maxEntries, report.Conflicts.Count));
    for (var i = 0; i < limit; i++)
    {
      var c = report.Conflicts[i];
      var tag = c.IsOverlapping ? "[OVERLAP]" : "[NOT IGNORED]";
      sb.AppendLine(
        $"{tag} ({c.First.Category}) {c.First.Name} [L{c.First.Layer}] <-> ({c.Second.Category}) {c.Second.Name} [L{c.Second.Layer}]");
    }

    if (report.Conflicts.Count > limit)
    {
      sb.Append($"...and {report.Conflicts.Count - limit} more (see BepInEx log).");
    }

    return sb.ToString().TrimEnd();
  }

  private static int CompareConflicts(ColliderConflict x, ColliderConflict y)
  {
    var overlapCmp = y.IsOverlapping.CompareTo(x.IsOverlapping);
    if (overlapCmp != 0) return overlapCmp;

    var xCross = !string.Equals(x.First.Category, x.Second.Category, StringComparison.Ordinal);
    var yCross = !string.Equals(y.First.Category, y.Second.Category, StringComparison.Ordinal);
    var crossCmp = yCross.CompareTo(xCross);
    if (crossCmp != 0) return crossCmp;

    var firstCmp = string.Compare(x.First.Name, y.First.Name, StringComparison.Ordinal);
    if (firstCmp != 0) return firstCmp;

    return string.Compare(x.Second.Name, y.Second.Name, StringComparison.Ordinal);
  }
}
