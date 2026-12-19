using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  /// <summary>
  /// Bounded LRU cache for computed <see cref="FabricationPlanSummary"/> entries so opening
  /// the Builder panel does not recompute prefab requirements repeatedly.
  /// </summary>
  public sealed class FabricationBlueprintCache
  {
    private readonly int _capacity;
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _map;
    private readonly LinkedList<CacheEntry> _lru;

    private struct CacheEntry
    {
      public string Key;
      public FabricationPlanSummary Value;
    }

    public FabricationBlueprintCache(int capacity = 64)
    {
      if (capacity < 1)
      {
        throw new ArgumentOutOfRangeException(nameof(capacity), "Cache capacity must be at least 1.");
      }

      _capacity = capacity;
      _map = new Dictionary<string, LinkedListNode<CacheEntry>>(capacity, StringComparer.Ordinal);
      _lru = new LinkedList<CacheEntry>();
    }

    public int Capacity => _capacity;
    public int Count => _map.Count;

    public bool TryGet(string blueprintHash, out FabricationPlanSummary summary)
    {
      if (string.IsNullOrWhiteSpace(blueprintHash) || !_map.TryGetValue(blueprintHash, out var node))
      {
        summary = null;
        return false;
      }

      _lru.Remove(node);
      _lru.AddFirst(node);
      summary = node.Value.Value;
      return true;
    }

    public void Set(string blueprintHash, FabricationPlanSummary summary)
    {
      if (string.IsNullOrWhiteSpace(blueprintHash))
      {
        throw new ArgumentException("Blueprint hash cannot be null or whitespace.", nameof(blueprintHash));
      }

      if (summary == null)
      {
        throw new ArgumentNullException(nameof(summary));
      }

      if (_map.TryGetValue(blueprintHash, out var existing))
      {
        _lru.Remove(existing);
        existing.Value = new CacheEntry { Key = blueprintHash, Value = summary };
        _lru.AddFirst(existing);
        return;
      }

      if (_map.Count >= _capacity)
      {
        EvictOldest(1);
      }

      var node = new LinkedListNode<CacheEntry>(new CacheEntry { Key = blueprintHash, Value = summary });
      _lru.AddFirst(node);
      _map[blueprintHash] = node;
    }

    public bool Remove(string blueprintHash)
    {
      if (string.IsNullOrWhiteSpace(blueprintHash) || !_map.TryGetValue(blueprintHash, out var node))
      {
        return false;
      }

      _lru.Remove(node);
      _map.Remove(blueprintHash);
      return true;
    }

    public int EvictOldest(int count)
    {
      if (count <= 0)
      {
        return 0;
      }

      var evicted = 0;
      while (evicted < count && _lru.Last != null)
      {
        var last = _lru.Last;
        _lru.RemoveLast();
        _map.Remove(last.Value.Key);
        evicted++;
      }

      return evicted;
    }

    public void Clear()
    {
      _lru.Clear();
      _map.Clear();
    }
  }
}
