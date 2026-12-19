using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  /// <summary>
  /// Pure C# calculator for determining whether nearby station containers have enough free
  /// inventory slots to safely receive all scrapped vehicle refunds and onboard container items.
  /// </summary>
  public static class ScrapSlotCalculator
  {
    public static int ComputeRequiredSlots(
      IReadOnlyDictionary<string, int> refundResources,
      Func<string, int> lookupMaxStackSize,
      IReadOnlyList<ScrapItemStack> onboardContainerItems)
    {
      if (lookupMaxStackSize == null)
      {
        throw new ArgumentNullException(nameof(lookupMaxStackSize));
      }

      var totalSlots = 0;

      // Aggregate stackable items by prefab name; unique-metadata items each require their own slot.
      var stackableTotals = new Dictionary<string, int>(StringComparer.Ordinal);
      var maxStacks = new Dictionary<string, int>(StringComparer.Ordinal);

      if (refundResources != null)
      {
        foreach (var kvp in refundResources)
        {
          if (string.IsNullOrWhiteSpace(kvp.Key) || kvp.Value <= 0)
          {
            continue;
          }

          stackableTotals[kvp.Key] = stackableTotals.TryGetValue(kvp.Key, out var cur)
            ? cur + kvp.Value
            : kvp.Value;

          if (!maxStacks.ContainsKey(kvp.Key))
          {
            var max = lookupMaxStackSize(kvp.Key);
            maxStacks[kvp.Key] = max < 1 ? 1 : max;
          }
        }
      }

      if (onboardContainerItems != null)
      {
        for (var i = 0; i < onboardContainerItems.Count; i++)
        {
          var item = onboardContainerItems[i];
          if (string.IsNullOrWhiteSpace(item.PrefabName) || item.StackSize <= 0)
          {
            continue;
          }

          var max = item.MaxStackSize < 1 ? 1 : item.MaxStackSize;
          if (item.IsUniqueMetadata || max == 1)
          {
            totalSlots += (int)Math.Ceiling((double)item.StackSize / max);
            continue;
          }

          stackableTotals[item.PrefabName] = stackableTotals.TryGetValue(item.PrefabName, out var cur)
            ? cur + item.StackSize
            : item.StackSize;

          if (!maxStacks.ContainsKey(item.PrefabName))
          {
            maxStacks[item.PrefabName] = max;
          }
        }
      }

      foreach (var kvp in stackableTotals)
      {
        var max = maxStacks.TryGetValue(kvp.Key, out var m) && m > 0 ? m : 1;
        totalSlots += (int)Math.Ceiling((double)kvp.Value / max);
      }

      return totalSlots;
    }

    public static void PopulateSlotRequirements(
      ScrapManifest manifest,
      int availableFreeSlots,
      Func<string, int> lookupMaxStackSize)
    {
      if (manifest == null)
      {
        throw new ArgumentNullException(nameof(manifest));
      }

      var clampedAvailable = availableFreeSlots < 0 ? 0 : availableFreeSlots;
      var required = ComputeRequiredSlots(manifest.RefundResources, lookupMaxStackSize, manifest.OnboardContainerItems);

      manifest.RequiredSlots = required;
      manifest.AvailableSlots = clampedAvailable;
      manifest.MissingSlots = required > clampedAvailable ? required - clampedAvailable : 0;
    }
  }
}
