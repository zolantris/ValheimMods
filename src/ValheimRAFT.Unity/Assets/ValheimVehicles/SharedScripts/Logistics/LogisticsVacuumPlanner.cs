using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.Logistics
{
  public readonly struct GroundItemCandidate
  {
    public readonly string ItemId;
    public readonly string ItemPrefabName;
    public readonly int Stack;
    public readonly int MaxStackSize;
    public readonly int Quality;
    public readonly int Variant;
    public readonly bool HasCustomData;
    public readonly Vector3 Position;
    public readonly bool IsClaimable;

    public GroundItemCandidate(
      string itemId,
      string itemPrefabName,
      int stack,
      int maxStackSize,
      Vector3 position,
      int quality = 1,
      int variant = 0,
      bool hasCustomData = false,
      bool isClaimable = true)
    {
      ItemId = itemId ?? string.Empty;
      ItemPrefabName = (itemPrefabName ?? string.Empty).Trim();
      Stack = Math.Max(0, stack);
      MaxStackSize = Math.Max(1, maxStackSize);
      Quality = Math.Max(1, quality);
      Variant = variant;
      HasCustomData = hasCustomData;
      Position = position;
      IsClaimable = isClaimable;
    }
  }

  public readonly struct VacuumPullOrder
  {
    public readonly string ItemId;
    public readonly string ItemPrefabName;
    public readonly int PullCount;
    public readonly Vector3 ItemPosition;

    public VacuumPullOrder(string itemId, string itemPrefabName, int pullCount, Vector3 itemPosition)
    {
      ItemId = itemId;
      ItemPrefabName = itemPrefabName;
      PullCount = pullCount;
      ItemPosition = itemPosition;
    }
  }

  /// <summary>
  /// Pure C# planner for Logistics Collector Crate ground-item vacuuming.
  /// Evaluates radius, PullFilterMode (AllowAll / AllowList / ExcludeList),
  /// container free/partial-stack capacity, and StacksPerTransfer budget.
  /// </summary>
  public static class LogisticsVacuumPlanner
  {
    private readonly struct RankedCandidate
    {
      public readonly GroundItemCandidate Candidate;
      public readonly float DistanceSqr;

      public RankedCandidate(GroundItemCandidate candidate, float distanceSqr)
      {
        Candidate = candidate;
        DistanceSqr = distanceSqr;
      }
    }

    public const float MinPullDurationSeconds = 0.15f;
    public const float MaxPullDurationSeconds = 10.0f;

    /// <summary>
    /// Computes how long (in seconds) a Collector Crate pull takes to reel in an item
    /// from <paramref name="distanceMeters"/> away, clamped to
    /// [<see cref="MinPullDurationSeconds"/>, <see cref="MaxPullDurationSeconds"/>].
    /// </summary>
    public static float ComputePullDurationSeconds(LogisticsGlobalDefaults? defaults, float distanceMeters)
    {
      var cfg = defaults ?? LogisticsGlobalDefaults.CreateDefault();
      var baseDur = LogisticsGlobalDefaults.IsNonNegativeFinite(cfg.CollectorBasePullDurationSeconds)
        ? cfg.CollectorBasePullDurationSeconds
        : 0.35f;
      var perMeter = LogisticsGlobalDefaults.IsNonNegativeFinite(cfg.CollectorPullDurationPerMeterSeconds)
        ? cfg.CollectorPullDurationPerMeterSeconds
        : 0.08f;
      var dist = LogisticsGlobalDefaults.IsPositiveFinite(distanceMeters) ? distanceMeters : 0f;

      return Mathf.Clamp(baseDur + dist * perMeter, MinPullDurationSeconds, MaxPullDurationSeconds);
    }

    public static void PlanPulls(
      LogisticsContainerSnapshot collector,
      IReadOnlyList<GroundItemCandidate> candidates,
      LogisticsGlobalDefaults? defaults,
      List<VacuumPullOrder> outputOrders)
    {
      if (outputOrders == null) throw new ArgumentNullException(nameof(outputOrders));
      outputOrders.Clear();

      if (collector == null || candidates == null || candidates.Count == 0) return;
      if (collector.IsInUse) return;
      if (collector.Settings == null || !collector.Settings.Enabled) return;
      if (collector.Settings.Role != LogisticsCrateRole.Collector) return;

      var radius = collector.Settings.ResolveTransferRadius(defaults);
      var radiusSqr = radius * radius;
      var maxStacks = collector.Settings.ResolveStacksPerTransfer(defaults);

      var eligible = new List<RankedCandidate>(candidates.Count);
      for (var i = 0; i < candidates.Count; i++)
      {
        var c = candidates[i];
        if (!c.IsClaimable || c.Stack <= 0 || string.IsNullOrEmpty(c.ItemId) || string.IsNullOrEmpty(c.ItemPrefabName))
        {
          continue;
        }

        if (!IsFinite(c.Position) || !IsFinite(collector.Position)) continue;

        var distSqr = (c.Position - collector.Position).sqrMagnitude;
        if (distSqr > radiusSqr) continue;

        if (!collector.Settings.MatchesPullFilter(c.ItemPrefabName)) continue;

        eligible.Add(new RankedCandidate(c, distSqr));
      }

      if (eligible.Count == 0) return;

      // Nearest-first deterministic ordering
      eligible.Sort((a, b) =>
      {
        var cmp = a.DistanceSqr.CompareTo(b.DistanceSqr);
        if (cmp != 0) return cmp;
        return string.Compare(a.Candidate.ItemId, b.Candidate.ItemId, StringComparison.Ordinal);
      });

      // Simulate container slot capacity as we accept pulls so we never over-commit
      var simulatedSlots = new List<LogisticsSlotSnapshot>(collector.Slots.Count + maxStacks);
      for (var i = 0; i < collector.Slots.Count; i++)
      {
        simulatedSlots.Add(collector.Slots[i]);
      }

      var totalSlots = collector.TotalSlots;
      var stacksUsed = 0;

      for (var i = 0; i < eligible.Count && stacksUsed < maxStacks; i++)
      {
        var c = eligible[i].Candidate;
        var canFit = ComputeFitAndReserve(
          simulatedSlots,
          totalSlots,
          c.ItemPrefabName,
          c.Stack,
          c.MaxStackSize,
          c.Quality,
          c.Variant,
          c.HasCustomData);

        if (canFit <= 0) continue;

        outputOrders.Add(new VacuumPullOrder(c.ItemId, c.ItemPrefabName, canFit, c.Position));
        stacksUsed++;
      }
    }

    private static int ComputeFitAndReserve(
      List<LogisticsSlotSnapshot> slots,
      int totalSlots,
      string prefabName,
      int amount,
      int maxStackSize,
      int quality,
      int variant,
      bool hasCustomData)
    {
      var remaining = amount;
      var accepted = 0;

      // 1. Top up matching partial stacks first (when stackable and no custom data)
      if (maxStackSize > 1 && !hasCustomData)
      {
        for (var i = 0; i < slots.Count && remaining > 0; i++)
        {
          var s = slots[i];
          if (!string.Equals(s.ItemPrefabName, prefabName, StringComparison.Ordinal)) continue;
          if (s.Quality != quality || s.Variant != variant || s.HasCustomData) continue;
          var room = s.MaxStackSize - s.Stack;
          if (room <= 0) continue;

          var add = Math.Min(room, remaining);
          slots[i] = new LogisticsSlotSnapshot(s.ItemPrefabName, s.Stack + add, s.MaxStackSize, s.Quality, s.Variant, s.HasCustomData);
          accepted += add;
          remaining -= add;
        }
      }

      // 2. Allocate empty slots for any remaining items
      while (remaining > 0 && slots.Count < totalSlots)
      {
        var add = Math.Min(maxStackSize, remaining);
        slots.Add(new LogisticsSlotSnapshot(prefabName, add, maxStackSize, quality, variant, hasCustomData));
        accepted += add;
        remaining -= add;
      }

      return accepted;
    }

    private static bool IsFinite(Vector3 v)
    {
      return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
             !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
             !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
  }
}
