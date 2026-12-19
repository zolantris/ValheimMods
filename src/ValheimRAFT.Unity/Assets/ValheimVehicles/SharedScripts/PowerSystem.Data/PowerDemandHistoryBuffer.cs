// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.PowerSystem.Compute
{
  public enum PowerDemandEventKind
  {
    ConsumerDemand = 0,
    ConduitCharge = 1,
    ConduitDrain = 2,
    VehicleCharge = 3,
    VehicleExport = 4,
    StorageRefill = 5
  }

  public readonly struct PowerDemandHistoryEntry
  {
    public readonly float TimestampSeconds;
    public readonly PowerDemandEventKind Kind;
    public readonly float DemandAmount;
    public readonly float SupplyAmount;
    public readonly bool Fulfilled;

    public PowerDemandHistoryEntry(
      float timestampSeconds,
      PowerDemandEventKind kind,
      float demandAmount,
      float supplyAmount,
      bool fulfilled)
    {
      TimestampSeconds = timestampSeconds;
      Kind = kind;
      DemandAmount = demandAmount;
      SupplyAmount = supplyAmount;
      Fulfilled = fulfilled;
    }
  }

  /// <summary>
  /// Fixed-capacity ring buffer storing demand events for a single power network
  /// within a rolling retention window (default 5 minutes / 300 seconds).
  /// Allocates a single backing array on construction and never grows in memory.
  /// </summary>
  public sealed class PowerDemandHistoryBuffer
  {
    public const int DefaultCapacity = 128;
    public const float DefaultRetentionWindowSeconds = 300f;

    private readonly PowerDemandHistoryEntry[] _ring;
    private readonly float _retentionWindowSeconds;
    private int _head;
    private int _count;

    public int Capacity => _ring.Length;
    public float RetentionWindowSeconds => _retentionWindowSeconds;
    public int Count => _count;

    public PowerDemandHistoryBuffer(
      int capacity = DefaultCapacity,
      float retentionWindowSeconds = DefaultRetentionWindowSeconds)
    {
      var safeCapacity = capacity > 0 ? capacity : DefaultCapacity;
      _ring = new PowerDemandHistoryEntry[safeCapacity];
      _retentionWindowSeconds = retentionWindowSeconds > 0f && !float.IsNaN(retentionWindowSeconds) && !float.IsInfinity(retentionWindowSeconds)
        ? retentionWindowSeconds
        : DefaultRetentionWindowSeconds;
    }

    public void Record(PowerDemandHistoryEntry entry)
    {
      if (float.IsNaN(entry.TimestampSeconds) || float.IsInfinity(entry.TimestampSeconds))
      {
        return;
      }

      _ring[_head] = entry;
      _head = (_head + 1) % _ring.Length;
      if (_count < _ring.Length)
      {
        _count++;
      }
    }

    /// <summary>
    /// Populates <paramref name="outEntries"/> with entries within the retention window
    /// relative to <paramref name="nowSeconds"/>, ordered newest-first.
    /// </summary>
    public int GetRecentEntries(float nowSeconds, List<PowerDemandHistoryEntry> outEntries)
    {
      if (outEntries == null) return 0;
      outEntries.Clear();
      if (_count == 0 || float.IsNaN(nowSeconds) || float.IsInfinity(nowSeconds))
      {
        return 0;
      }

      var cutoff = nowSeconds - _retentionWindowSeconds;
      for (var offset = 0; offset < _count; offset++)
      {
        var idx = (_head - 1 - offset + _ring.Length) % _ring.Length;
        var entry = _ring[idx];
        if (entry.TimestampSeconds < cutoff)
        {
          continue;
        }
        outEntries.Add(entry);
      }

      return outEntries.Count;
    }

    public void Clear()
    {
      _head = 0;
      _count = 0;
    }
  }

  /// <summary>
  /// Per-network store of bounded <see cref="PowerDemandHistoryBuffer"/> instances
  /// with explicit pruning of stale/removed network IDs to prevent memory leaks.
  /// </summary>
  public static class PowerNetworkDemandHistoryStore
  {
    private static readonly Dictionary<string, PowerDemandHistoryBuffer> Buffers = new();
    private static readonly List<string> StaleKeysScratch = new();

    public static int TrackedNetworkCount => Buffers.Count;

    public static void Record(
      string? networkId,
      float timestampSeconds,
      PowerDemandEventKind kind,
      float demandAmount,
      float supplyAmount,
      bool fulfilled)
    {
      if (string.IsNullOrEmpty(networkId)) return;

      if (!Buffers.TryGetValue(networkId!, out var buffer))
      {
        buffer = new PowerDemandHistoryBuffer();
        Buffers[networkId!] = buffer;
      }

      buffer.Record(new PowerDemandHistoryEntry(timestampSeconds, kind, demandAmount, supplyAmount, fulfilled));
    }

    public static int GetRecentEntries(
      string? networkId,
      float nowSeconds,
      List<PowerDemandHistoryEntry> outEntries)
    {
      if (outEntries == null) return 0;
      outEntries.Clear();
      if (string.IsNullOrEmpty(networkId)) return 0;
      if (!Buffers.TryGetValue(networkId!, out var buffer)) return 0;

      return buffer.GetRecentEntries(nowSeconds, outEntries);
    }

    public static void RemoveNetwork(string? networkId)
    {
      if (string.IsNullOrEmpty(networkId)) return;
      Buffers.Remove(networkId!);
    }

    public static int PruneInactiveNetworks(ICollection<string>? activeNetworkIds)
    {
      if (Buffers.Count == 0) return 0;

      StaleKeysScratch.Clear();
      foreach (var key in Buffers.Keys)
      {
        if (activeNetworkIds == null || !activeNetworkIds.Contains(key))
        {
          StaleKeysScratch.Add(key);
        }
      }

      for (var i = 0; i < StaleKeysScratch.Count; i++)
      {
        Buffers.Remove(StaleKeysScratch[i]);
      }

      var removed = StaleKeysScratch.Count;
      StaleKeysScratch.Clear();
      return removed;
    }

    public static void Clear()
    {
      Buffers.Clear();
    }
  }
}
