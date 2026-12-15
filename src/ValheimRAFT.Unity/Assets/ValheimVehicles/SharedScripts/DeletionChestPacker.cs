using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts
{
  public sealed class RefundItemEntry
  {
    public string ItemPrefabName { get; set; } = string.Empty;
    public int Stack { get; set; }
    public int MaxStackSize { get; set; } = 1;
    public int Quality { get; set; } = 1;
    public int Variant { get; set; }
  }

  public sealed class DeletionChestManifest
  {
    public List<RefundItemEntry> Stacks { get; } = new();
    public Vector3 LocalOffset { get; set; }
  }

  /// <summary>
  /// Pure C# packer that aggregates refunded vehicle build materials and container items,
  /// splits them into valid stack sizes, and partitions them across 1..N deletion chests
  /// with non-overlapping grid spawn offsets.
  /// </summary>
  public static class DeletionChestPacker
  {
    public const int DefaultChestWidth = 8;
    public const int DefaultChestHeight = 6;
    public const int DefaultSlotsPerChest = DefaultChestWidth * DefaultChestHeight;
    public const float DefaultChestSpacing = 1.6f;

    public static List<DeletionChestManifest> Pack(
      IEnumerable<RefundItemEntry>? rawItems,
      int slotsPerChest = DefaultSlotsPerChest,
      float chestSpacing = DefaultChestSpacing)
    {
      var result = new List<DeletionChestManifest>();
      if (rawItems == null) return result;

      var capacity = Math.Max(1, slotsPerChest);
      var spacing = float.IsNaN(chestSpacing) || float.IsInfinity(chestSpacing) || chestSpacing <= 0f
        ? DefaultChestSpacing
        : chestSpacing;

      // Aggregate identical (prefab, quality, variant) entries while preserving insertion order
      var keyToIndex = new Dictionary<(string, int, int), int>(StringTupleComparer.Instance);
      var aggregated = new List<RefundItemEntry>();

      foreach (var item in rawItems)
      {
        if (item == null || string.IsNullOrWhiteSpace(item.ItemPrefabName) || item.Stack <= 0)
        {
          continue;
        }

        var maxStack = Math.Max(1, item.MaxStackSize);
        var quality = Math.Max(1, item.Quality);
        var variant = Math.Max(0, item.Variant);
        var key = (item.ItemPrefabName, quality, variant);

        if (keyToIndex.TryGetValue(key, out var idx))
        {
          aggregated[idx].Stack += item.Stack;
          if (maxStack > aggregated[idx].MaxStackSize)
          {
            aggregated[idx].MaxStackSize = maxStack;
          }
        }
        else
        {
          keyToIndex[key] = aggregated.Count;
          aggregated.Add(new RefundItemEntry
          {
            ItemPrefabName = item.ItemPrefabName,
            Stack = item.Stack,
            MaxStackSize = maxStack,
            Quality = quality,
            Variant = variant
          });
        }
      }

      if (aggregated.Count == 0) return result;

      // Split into maxStackSize chunks and partition across chests
      DeletionChestManifest? currentChest = null;
      foreach (var entry in aggregated)
      {
        var remaining = entry.Stack;
        while (remaining > 0)
        {
          var chunk = Math.Min(remaining, entry.MaxStackSize);
          remaining -= chunk;

          if (currentChest == null || currentChest.Stacks.Count >= capacity)
          {
            currentChest = new DeletionChestManifest();
            result.Add(currentChest);
          }

          currentChest.Stacks.Add(new RefundItemEntry
          {
            ItemPrefabName = entry.ItemPrefabName,
            Stack = chunk,
            MaxStackSize = entry.MaxStackSize,
            Quality = entry.Quality,
            Variant = entry.Variant
          });
        }
      }

      // Compute centered grid offsets for all chests
      var count = result.Count;
      var cols = Mathf.CeilToInt(Mathf.Sqrt(count));
      var rows = Mathf.CeilToInt((float)count / cols);
      var startX = -(cols - 1) * spacing * 0.5f;
      var startZ = -(rows - 1) * spacing * 0.5f;

      for (var i = 0; i < count; i++)
      {
        var col = i % cols;
        var row = i / cols;
        result[i].LocalOffset = new Vector3(startX + col * spacing, 0f, startZ + row * spacing);
      }

      return result;
    }

    private sealed class StringTupleComparer : IEqualityComparer<(string, int, int)>
    {
      public static readonly StringTupleComparer Instance = new();

      public bool Equals((string, int, int) x, (string, int, int) y)
      {
        return string.Equals(x.Item1, y.Item1, StringComparison.Ordinal) &&
               x.Item2 == y.Item2 &&
               x.Item3 == y.Item3;
      }

      public int GetHashCode((string, int, int) obj)
      {
        unchecked
        {
          var hash = 17;
          hash = hash * 31 + StringComparer.Ordinal.GetHashCode(obj.Item1);
          hash = hash * 31 + obj.Item2;
          hash = hash * 31 + obj.Item3;
          return hash;
        }
      }
    }
  }
}
