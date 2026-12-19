using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Logistics
{
  /// <summary>
  /// Enforces the strict acyclic role graph (no Buffer->Buffer transfers) and detects/flags
  /// spatial pass-through conflicts and pull/push churn loops per crate.
  /// </summary>
  public class LogisticsLoopDetector
  {
    private readonly struct TransferEvent
    {
      public readonly string ItemPrefabName;
      public readonly bool IsInbound;
      public readonly double TimestampSeconds;

      public TransferEvent(string itemPrefabName, bool isInbound, double timestampSeconds)
      {
        ItemPrefabName = itemPrefabName;
        IsInbound = isInbound;
        TimestampSeconds = timestampSeconds;
      }
    }

    private const int MaxHistoryPerCrate = 32;
    private readonly Dictionary<string, List<TransferEvent>> _history = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LogisticsLoopStatus> _flags = new(StringComparer.Ordinal);

    /// <summary>
    /// Strict DAG role edge check:
    /// Allowed: Supply -> Demand, Supply -> Buffer, Buffer -> Demand.
    /// Forbidden: Buffer -> Buffer, Demand -> *, * -> Supply.
    /// </summary>
    public static bool CanTransferRoles(LogisticsCrateRole source, LogisticsCrateRole dest)
    {
      if (source == LogisticsCrateRole.Supply || source == LogisticsCrateRole.Collector)
      {
        return dest == LogisticsCrateRole.Demand || dest == LogisticsCrateRole.Buffer;
      }

      if (source == LogisticsCrateRole.Buffer)
      {
        return dest == LogisticsCrateRole.Demand;
      }

      return false;
    }

    public bool IsFlagged(string crateId)
    {
      return !string.IsNullOrEmpty(crateId) &&
             _flags.TryGetValue(crateId, out var status) &&
             status.IsLoopFlagged;
    }

    public bool IsItemFlagged(string crateId, string itemPrefabName)
    {
      if (string.IsNullOrEmpty(crateId) || string.IsNullOrEmpty(itemPrefabName)) return false;
      if (!_flags.TryGetValue(crateId, out var status) || !status.IsLoopFlagged) return false;
      return string.IsNullOrEmpty(status.FlaggedItemPrefabName) ||
             string.Equals(status.FlaggedItemPrefabName, itemPrefabName, StringComparison.Ordinal);
    }

    public bool TryGetFlag(string crateId, out LogisticsLoopStatus status)
    {
      if (!string.IsNullOrEmpty(crateId) && _flags.TryGetValue(crateId, out status) && status.IsLoopFlagged)
      {
        return true;
      }
      status = default;
      return false;
    }

    public void FlagLoop(string crateId, string itemPrefabName, string reason, double nowSeconds)
    {
      if (string.IsNullOrEmpty(crateId)) return;
      _flags[crateId] = new LogisticsLoopStatus(
        true,
        string.IsNullOrWhiteSpace(reason) ? "Infinite logistics loop detected" : reason,
        itemPrefabName ?? string.Empty,
        nowSeconds);
    }

    public bool ClearFlag(string crateId)
    {
      if (string.IsNullOrEmpty(crateId)) return false;
      var removed = _flags.Remove(crateId);
      if (_history.TryGetValue(crateId, out var list))
      {
        list.Clear();
      }
      return removed;
    }

    public void RemoveCrate(string crateId)
    {
      if (string.IsNullOrEmpty(crateId)) return;
      _flags.Remove(crateId);
      _history.Remove(crateId);
    }

    public void ClearAll()
    {
      _flags.Clear();
      _history.Clear();
    }

    /// <summary>
    /// Records a transfer event for a crate and checks whether the same item has alternated
    /// inbound/outbound (pull/push churn) at least <paramref name="churnThreshold"/> times
    /// within <paramref name="windowSeconds"/>. Returns true if a loop was newly flagged.
    /// </summary>
    public bool RecordTransferAndCheckChurn(
      string crateId,
      string itemPrefabName,
      bool isInbound,
      double nowSeconds,
      int churnThreshold = 4,
      float windowSeconds = 30f,
      string? counterpartCrateId = null)
    {
      if (string.IsNullOrEmpty(crateId) || string.IsNullOrEmpty(itemPrefabName)) return false;
      var threshold = Math.Max(2, churnThreshold);
      var window = windowSeconds > 0f && !float.IsNaN(windowSeconds) && !float.IsInfinity(windowSeconds)
        ? windowSeconds
        : 30f;

      if (!_history.TryGetValue(crateId, out var events))
      {
        events = new List<TransferEvent>(8);
        _history[crateId] = events;
      }

      // Prune expired events outside the sliding window
      var cutoff = nowSeconds - window;
      for (var i = events.Count - 1; i >= 0; i--)
      {
        if (events[i].TimestampSeconds < cutoff)
        {
          events.RemoveAt(i);
        }
      }

      if (events.Count >= MaxHistoryPerCrate)
      {
        events.RemoveAt(0);
      }

      events.Add(new TransferEvent(itemPrefabName, isInbound, nowSeconds));

      // Count direction alternations for this item within the window
      var alternations = 0;
      bool? lastDir = null;
      for (var i = 0; i < events.Count; i++)
      {
        if (!string.Equals(events[i].ItemPrefabName, itemPrefabName, StringComparison.Ordinal))
        {
          continue;
        }

        if (lastDir.HasValue && lastDir.Value != events[i].IsInbound)
        {
          alternations++;
        }
        lastDir = events[i].IsInbound;
      }

      if (alternations >= threshold)
      {
        var chestInfo = string.IsNullOrEmpty(counterpartCrateId)
          ? $"on chest '{crateId}'"
          : $"between chests '{crateId}' and '{counterpartCrateId}'";
        FlagLoop(
          crateId,
          itemPrefabName,
          $"Churn loop detected for '{itemPrefabName}' {chestInfo} ({alternations} pull/push alternations in {window:0.#}s).",
          nowSeconds);
        return true;
      }

      return false;
    }
  }
}

