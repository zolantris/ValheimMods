using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Logistics
{
  /// <summary>
  /// Pure C# zero-loss, slot- and stack-safe logistics transfer planner.
  /// Handles proximity dwell tracking, docked-only gating, stack-rate throttling,
  /// strict DAG role enforcement, pass-through loop detection, and balanced multi-receiver allocation.
  /// </summary>
  public class LogisticsTransferPlanner
  {
    private readonly Dictionary<string, double> _pairDwellStart = new(StringComparer.Ordinal);
    private readonly List<string> _neighborScratch = new(32);
    private readonly List<LogisticsContainerSnapshot> _eligibleReceivers = new(16);
    private readonly List<int> _receiverCaps = new(16);
    private readonly HashSet<string> _activePairKeys = new(StringComparer.Ordinal);

    public LogisticsLoopDetector LoopDetector { get; }

    public LogisticsTransferPlanner(LogisticsLoopDetector? loopDetector = null)
    {
      LoopDetector = loopDetector ?? new LogisticsLoopDetector();
    }

    /// <summary>
    /// Computes how many items matching <paramref name="rule"/> are currently in <paramref name="container"/>.
    /// </summary>
    public static int CountMatchingItems(LogisticsContainerSnapshot container, LogisticsItemRule rule)
    {
      if (container == null || rule == null || string.IsNullOrEmpty(rule.ItemPrefabName)) return 0;
      var total = 0;
      var slots = container.Slots;
      for (var i = 0; i < slots.Count; i++)
      {
        if (rule.MatchesSlot(slots[i]))
        {
          total += slots[i].Stack;
        }
      }
      return total;
    }

    /// <summary>
    /// Computes the exact maximum number of additional items of <paramref name="itemPrefabName"/>
    /// that can safely fit into <paramref name="dest"/> without losing any items.
    /// </summary>
    public static int ComputeMaxReceivable(
      LogisticsContainerSnapshot dest,
      string itemPrefabName,
      int maxStackSize,
      bool matchExactQuality = false,
      int quality = 1,
      int variant = 0,
      bool hasCustomData = false)
    {
      if (dest == null || string.IsNullOrEmpty(itemPrefabName)) return 0;
      var safeMaxStack = Math.Max(1, maxStackSize);
      var totalSlots = dest.TotalSlots;
      if (totalSlots <= 0) return 0;

      var occupiedSlots = dest.Slots.Count;
      var emptySlots = Math.Max(0, totalSlots - occupiedSlots);

      var partialSpace = 0;
      if (safeMaxStack > 1 && !hasCustomData)
      {
        for (var i = 0; i < dest.Slots.Count; i++)
        {
          var slot = dest.Slots[i];
          if (!string.Equals(slot.ItemPrefabName, itemPrefabName, StringComparison.Ordinal)) continue;
          if (slot.HasCustomData) continue;
          if (slot.Variant != variant) continue;
          if (matchExactQuality && slot.Quality != quality) continue;
          if (!matchExactQuality && slot.Quality != quality) continue;

          var slotMax = Math.Max(1, slot.MaxStackSize);
          if (slot.Stack < slotMax)
          {
            partialSpace += slotMax - slot.Stack;
          }
        }
      }

      long emptySpace = (long)emptySlots * safeMaxStack;
      long totalSpace = partialSpace + emptySpace;
      return totalSpace > int.MaxValue ? int.MaxValue : (int)totalSpace;
    }

    /// <summary>
    /// Computes how many items a source crate can export for a given rule.
    /// Supply crates respect MinReserve (and optional TargetQuantity cap if > 0).
    /// Buffer crates can deliver all currently held matching items to Demand crates.
    /// </summary>
    public static int ComputeAvailableToExport(LogisticsContainerSnapshot source, LogisticsItemRule rule)
    {
      if (source == null || rule == null) return 0;
      var held = CountMatchingItems(source, rule);
      if (held <= 0) return 0;

      if (source.Settings.Role == LogisticsCrateRole.Supply)
      {
        var exportable = Math.Max(0, held - Math.Max(0, rule.MinReserve));
        if (rule.TargetQuantity > 0)
        {
          exportable = Math.Min(exportable, rule.TargetQuantity);
        }
        return exportable;
      }

      if (source.Settings.Role == LogisticsCrateRole.Buffer)
      {
        return held;
      }

      return 0;
    }

    /// <summary>
    /// Finds the representative stack size, quality, and variant of the first matching slot in source.
    /// </summary>
    public static bool TryGetSourceItemSpec(
      LogisticsContainerSnapshot source,
      LogisticsItemRule rule,
      out int maxStackSize,
      out int quality,
      out int variant,
      out bool hasCustomData)
    {
      if (source != null && rule != null)
      {
        for (var i = 0; i < source.Slots.Count; i++)
        {
          var slot = source.Slots[i];
          if (slot.Stack <= 0) continue;
          if (!rule.MatchesSlot(slot)) continue;
          maxStackSize = Math.Max(1, slot.MaxStackSize);
          quality = Math.Max(1, slot.Quality);
          variant = slot.Variant;
          hasCustomData = slot.HasCustomData;
          return true;
        }
      }

      maxStackSize = 1;
      quality = 1;
      variant = 0;
      hasCustomData = false;
      return false;
    }

    /// <summary>
    /// Proportionally distributes <paramref name="availableSupply"/> across receivers according to
    /// <paramref name="receiverCaps"/> using largest-remainder allocation so no receiver starves
    /// and the sum never exceeds <paramref name="availableSupply"/> or any individual cap.
    /// </summary>
    public static void DistributeBalanced(int availableSupply, IReadOnlyList<int> receiverCaps, int[] allocations)
    {
      if (receiverCaps == null) throw new ArgumentNullException(nameof(receiverCaps));
      if (allocations == null) throw new ArgumentNullException(nameof(allocations));
      var count = receiverCaps.Count;
      if (allocations.Length < count) throw new ArgumentException("Allocations buffer too small.", nameof(allocations));

      for (var i = 0; i < count; i++) allocations[i] = 0;
      if (availableSupply <= 0 || count == 0) return;

      long totalDemand = 0;
      for (var i = 0; i < count; i++)
      {
        if (receiverCaps[i] > 0) totalDemand += receiverCaps[i];
      }

      if (totalDemand <= 0) return;

      if (availableSupply >= totalDemand)
      {
        for (var i = 0; i < count; i++)
        {
          allocations[i] = Math.Max(0, receiverCaps[i]);
        }
        return;
      }

      var assigned = 0;
      var remainders = new double[count];
      for (var i = 0; i < count; i++)
      {
        var cap = Math.Max(0, receiverCaps[i]);
        if (cap == 0) continue;
        var exact = (double)availableSupply * cap / totalDemand;
        var floored = Math.Min(cap, (int)Math.Floor(exact));
        allocations[i] = floored;
        assigned += floored;
        remainders[i] = exact - floored;
      }

      var leftover = availableSupply - assigned;
      while (leftover > 0)
      {
        var bestIdx = -1;
        var bestRem = -1.0;
        for (var i = 0; i < count; i++)
        {
          if (allocations[i] >= receiverCaps[i]) continue;
          if (remainders[i] > bestRem)
          {
            bestRem = remainders[i];
            bestIdx = i;
          }
        }

        if (bestIdx < 0) break;
        allocations[bestIdx]++;
        remainders[bestIdx] = -1.0;
        leftover--;
      }
    }

    /// <summary>
    /// Plans a batch of safe, rate-limited, loop-checked transfers for the current server tick.
    /// </summary>
    public void PlanTransfers(
      IReadOnlyDictionary<string, LogisticsContainerSnapshot> crates,
      LogisticsSpatialGrid spatialGrid,
      LogisticsGlobalDefaults defaults,
      double nowSeconds,
      int maxTransfersPerTick,
      List<LogisticsTransferOrder> outOrders)
    {
      if (outOrders == null) throw new ArgumentNullException(nameof(outOrders));
      outOrders.Clear();
      if (crates == null || spatialGrid == null || crates.Count < 2 || maxTransfersPerTick <= 0) return;

      var cfg = defaults ?? LogisticsGlobalDefaults.CreateDefault();
      _activePairKeys.Clear();

      // Pre-check pass-through conflicts on Buffer crates before planning transfers
      DetectBufferPassThroughConflicts(crates, spatialGrid, cfg, nowSeconds);

      var sourceBudgetRemaining = new Dictionary<string, int>(StringComparer.Ordinal);
      var destBudgetRemaining = new Dictionary<string, int>(StringComparer.Ordinal);

      foreach (var source in crates.Values)
      {
        if (outOrders.Count >= maxTransfersPerTick) break;
        if (!IsCrateEligibleBase(source, cfg, nowSeconds)) continue;
        if (source.Settings.Role == LogisticsCrateRole.Demand) continue;

        var sourceRadius = source.Settings.ResolveTransferRadius(cfg);
        var queryRadius = Math.Max(sourceRadius, cfg.MaxAllowedTransferRadius);
        spatialGrid.QueryNeighbors(source.Position, queryRadius, _neighborScratch, source.CrateId);
        if (_neighborScratch.Count == 0) continue;

        var rules = source.Settings.ItemRules;
        for (var r = 0; r < rules.Count && outOrders.Count < maxTransfersPerTick; r++)
        {
          var sourceRule = rules[r];
          if (sourceRule == null || string.IsNullOrEmpty(sourceRule.ItemPrefabName)) continue;
          if (LoopDetector.IsItemFlagged(source.CrateId, sourceRule.ItemPrefabName)) continue;

          var available = ComputeAvailableToExport(source, sourceRule);
          if (available <= 0) continue;
          if (!TryGetSourceItemSpec(source, sourceRule, out var maxStackSize, out var itemQuality, out var itemVariant, out var hasCustomData))
          {
            continue;
          }

          var sourceStacksBudget = GetOrInitStacksBudget(sourceBudgetRemaining, source, cfg);
          if (sourceStacksBudget <= 0) break;

          _eligibleReceivers.Clear();
          _receiverCaps.Clear();

          for (var n = 0; n < _neighborScratch.Count; n++)
          {
            if (!crates.TryGetValue(_neighborScratch[n], out var dest)) continue;
            if (!IsPairEligible(source, dest, cfg, nowSeconds)) continue;
            if (LoopDetector.IsItemFlagged(dest.CrateId, sourceRule.ItemPrefabName)) continue;

            var destRule = FindMatchingRule(dest.Settings.ItemRules, sourceRule.ItemPrefabName, itemQuality);
            if (destRule == null || destRule.TargetQuantity <= 0) continue;

            var currentInDest = CountMatchingItems(dest, destRule);
            var deficit = Math.Max(0, destRule.TargetQuantity - currentInDest);
            if (deficit <= 0) continue;

            var maxReceivable = ComputeMaxReceivable(
              dest,
              sourceRule.ItemPrefabName,
              maxStackSize,
              destRule.MatchExactQuality,
              itemQuality,
              itemVariant,
              hasCustomData);
            if (maxReceivable <= 0) continue;

            var destStacksBudget = GetOrInitStacksBudget(destBudgetRemaining, dest, cfg);
            if (destStacksBudget <= 0) continue;

            var destStackCap = destStacksBudget * maxStackSize;
            var cap = Math.Min(deficit, Math.Min(maxReceivable, destStackCap));
            if (cap <= 0) continue;

            _eligibleReceivers.Add(dest);
            _receiverCaps.Add(cap);
          }

          if (_eligibleReceivers.Count == 0) continue;

          var sourceItemCap = sourceStacksBudget * maxStackSize;
          var totalToSend = Math.Min(available, sourceItemCap);
          var allocations = new int[_eligibleReceivers.Count];
          DistributeBalanced(totalToSend, _receiverCaps, allocations);

          for (var i = 0; i < _eligibleReceivers.Count && outOrders.Count < maxTransfersPerTick; i++)
          {
            var amount = allocations[i];
            if (amount <= 0) continue;

            var dest = _eligibleReceivers[i];
            var stacksUsed = Math.Max(1, (amount + maxStackSize - 1) / maxStackSize);
            sourceBudgetRemaining[source.CrateId] = Math.Max(0, sourceBudgetRemaining[source.CrateId] - stacksUsed);
            destBudgetRemaining[dest.CrateId] = Math.Max(0, destBudgetRemaining[dest.CrateId] - stacksUsed);

            outOrders.Add(new LogisticsTransferOrder(
              source.CrateId,
              dest.CrateId,
              sourceRule.ItemPrefabName,
              amount,
              maxStackSize,
              sourceRule.MatchExactQuality,
              itemQuality,
              source.Settings.Role,
              dest.Settings.Role));
          }
        }
      }

      PruneStaleDwellPairs();
    }

    private void DetectBufferPassThroughConflicts(
      IReadOnlyDictionary<string, LogisticsContainerSnapshot> crates,
      LogisticsSpatialGrid spatialGrid,
      LogisticsGlobalDefaults cfg,
      double nowSeconds)
    {
      foreach (var buffer in crates.Values)
      {
        if (buffer.Settings.Role != LogisticsCrateRole.Buffer) continue;
        if (!buffer.Settings.Enabled || buffer.IsInUse) continue;

        var queryRadius = Math.Max(buffer.Settings.ResolveTransferRadius(cfg), cfg.MaxAllowedTransferRadius);
        spatialGrid.QueryNeighbors(buffer.Position, queryRadius, _neighborScratch, buffer.CrateId);
        if (_neighborScratch.Count < 2) continue;

        for (var r = 0; r < buffer.Settings.ItemRules.Count; r++)
        {
          var rule = buffer.Settings.ItemRules[r];
          if (rule == null || string.IsNullOrEmpty(rule.ItemPrefabName)) continue;

          var hasSupply = false;
          var hasDemand = false;

          for (var n = 0; n < _neighborScratch.Count; n++)
          {
            if (!crates.TryGetValue(_neighborScratch[n], out var neighbor)) continue;
            if (!neighbor.Settings.Enabled || neighbor.IsInUse) continue;
            if (!string.Equals(buffer.Settings.NormalizedChannelId, neighbor.Settings.NormalizedChannelId, StringComparison.Ordinal))
            {
              continue;
            }

            if (!IsWithinEffectiveRange(buffer, neighbor, cfg)) continue;

            if (neighbor.Settings.Role == LogisticsCrateRole.Supply &&
                HasRuleForItem(neighbor.Settings.ItemRules, rule.ItemPrefabName))
            {
              hasSupply = true;
            }
            else if (neighbor.Settings.Role == LogisticsCrateRole.Demand &&
                     HasRuleForItem(neighbor.Settings.ItemRules, rule.ItemPrefabName))
            {
              hasDemand = true;
            }

            if (hasSupply && hasDemand)
            {
              LoopDetector.FlagLoop(
                buffer.CrateId,
                rule.ItemPrefabName,
                $"Pass-through loop conflict: Buffer sees both Supply and Demand for '{rule.ItemPrefabName}' simultaneously.",
                nowSeconds);
              break;
            }
          }
        }
      }
    }

    private bool IsCrateEligibleBase(LogisticsContainerSnapshot crate, LogisticsGlobalDefaults cfg, double nowSeconds)
    {
      if (crate == null || !crate.Settings.Enabled || crate.IsInUse) return false;
      if (crate.IsOnVehicle && crate.Settings.ResolveRequireDockedAtStation(cfg) && !crate.IsVehicleDocked)
      {
        return false;
      }

      var interval = crate.Settings.ResolveTransferIntervalSeconds(cfg);
      if (!double.IsNegativeInfinity(crate.LastTransferTimeSeconds) &&
          nowSeconds - crate.LastTransferTimeSeconds < interval)
      {
        return false;
      }

      return true;
    }

    private bool IsPairEligible(
      LogisticsContainerSnapshot source,
      LogisticsContainerSnapshot dest,
      LogisticsGlobalDefaults cfg,
      double nowSeconds)
    {
      if (dest == null || !IsCrateEligibleBase(dest, cfg, nowSeconds)) return false;
      if (!LogisticsLoopDetector.CanTransferRoles(source.Settings.Role, dest.Settings.Role)) return false;

      if (!string.Equals(source.Settings.NormalizedChannelId, dest.Settings.NormalizedChannelId, StringComparison.Ordinal))
      {
        return false;
      }

      if (source.IsOnVehicle && dest.IsOnVehicle && source.ParentVehicleId == dest.ParentVehicleId)
      {
        if (!source.Settings.AllowSameVehicleTransfer || !dest.Settings.AllowSameVehicleTransfer)
        {
          return false;
        }
      }

      if (!IsWithinEffectiveRange(source, dest, cfg)) return false;

      // Enforce proximity dwell timer for vehicle-mounted crates when not skipped by docked state
      var needsDwell = false;
      var requiredDwell = 0f;

      if (source.IsOnVehicle && !(cfg.SkipDwellWhenDocked && source.IsVehicleDocked))
      {
        needsDwell = true;
        requiredDwell = Math.Max(requiredDwell, source.Settings.ResolveProximityDwellSeconds(cfg));
      }
      if (dest.IsOnVehicle && !(cfg.SkipDwellWhenDocked && dest.IsVehicleDocked))
      {
        needsDwell = true;
        requiredDwell = Math.Max(requiredDwell, dest.Settings.ResolveProximityDwellSeconds(cfg));
      }

      if (needsDwell && requiredDwell > 0f)
      {
        var pairKey = source.CrateId + "|" + dest.CrateId;
        _activePairKeys.Add(pairKey);
        if (!_pairDwellStart.TryGetValue(pairKey, out var start))
        {
          _pairDwellStart[pairKey] = nowSeconds;
          return false;
        }
        if (nowSeconds - start < requiredDwell)
        {
          return false;
        }
      }

      return true;
    }

    private static bool IsWithinEffectiveRange(
      LogisticsContainerSnapshot a,
      LogisticsContainerSnapshot b,
      LogisticsGlobalDefaults cfg)
    {
      var radius = Math.Min(a.Settings.ResolveTransferRadius(cfg), b.Settings.ResolveTransferRadius(cfg));
      return (a.Position - b.Position).sqrMagnitude <= radius * radius;
    }

    private static int GetOrInitStacksBudget(
      Dictionary<string, int> budgetMap,
      LogisticsContainerSnapshot crate,
      LogisticsGlobalDefaults cfg)
    {
      if (!budgetMap.TryGetValue(crate.CrateId, out var budget))
      {
        budget = crate.Settings.ResolveStacksPerTransfer(cfg);
        budgetMap[crate.CrateId] = budget;
      }
      return budget;
    }

    private static LogisticsItemRule? FindMatchingRule(List<LogisticsItemRule> rules, string itemPrefabName, int itemQuality)
    {
      for (var i = 0; i < rules.Count; i++)
      {
        var r = rules[i];
        if (r == null) continue;
        if (!string.Equals(r.ItemPrefabName, itemPrefabName, StringComparison.Ordinal)) continue;
        if (r.MatchExactQuality && r.Quality != itemQuality) continue;
        return r;
      }
      return null;
    }

    private static bool HasRuleForItem(List<LogisticsItemRule> rules, string itemPrefabName)
    {
      for (var i = 0; i < rules.Count; i++)
      {
        if (rules[i] != null && string.Equals(rules[i].ItemPrefabName, itemPrefabName, StringComparison.Ordinal))
        {
          return true;
        }
      }
      return false;
    }

    private void PruneStaleDwellPairs()
    {
      if (_pairDwellStart.Count == 0) return;
      List<string>? toRemove = null;
      foreach (var key in _pairDwellStart.Keys)
      {
        if (!_activePairKeys.Contains(key))
        {
          toRemove ??= new List<string>();
          toRemove.Add(key);
        }
      }

      if (toRemove != null)
      {
        for (var i = 0; i < toRemove.Count; i++)
        {
          _pairDwellStart.Remove(toRemove[i]);
        }
      }
    }
  }
}

