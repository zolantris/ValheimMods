using System;
using System.Collections.Generic;
using ZdoWatcher.ZdoWatcher.Utils;

namespace ZdoWatcher.ZdoWatcher.Services;

/// <summary>
/// Pure C# persistent id (int) to ZDOID lookup. Split from ZdoWatchController so the collision/registration rules can be tested offline.
/// </summary>
public class PersistentIdRegistry
{
  private readonly Dictionary<int, ZDOID> _lookup = new();

  public int Count => _lookup.Count;

  public IEnumerable<ZDOID> Values => _lookup.Values;

  public bool TryGet(int id, out ZDOID zdoId)
  {
    return _lookup.TryGetValue(id, out zdoId);
  }

  public bool Contains(int id)
  {
    return _lookup.ContainsKey(id);
  }

  /// <summary>
  /// Creates a new unique persistent id for the zdoId, incrementing on collision, and registers it.
  /// </summary>
  public int Allocate(ZDOID zdoId)
  {
    var id = ZdoUtils.ZdoIdToId(zdoId);
    while (_lookup.ContainsKey(id))
      ++id;
    _lookup[id] = zdoId;
    return id;
  }

  /// <summary>
  /// Registers an existing persistent id. Invalid (None) zdoIds are rejected.
  /// </summary>
  public bool Register(int id, ZDOID zdoId)
  {
    if (zdoId == ZDOID.None) return false;
    _lookup[id] = zdoId;
    return true;
  }

  /// <summary>
  /// Only removes the mapping if it still points at this zdoId. Another ZDO may have registered the same id since.
  /// </summary>
  public bool Deregister(int id, ZDOID zdoId)
  {
    if (_lookup.TryGetValue(id, out var registered) && registered == zdoId)
    {
      return _lookup.Remove(id);
    }

    return false;
  }

  public void Clear()
  {
    _lookup.Clear();
  }

  public Dictionary<int, ZDOID> Snapshot()
  {
    return new Dictionary<int, ZDOID>(_lookup);
  }
}

public static class ZdoCallbackInvoker
{
  /// <summary>
  /// Invokes the callback and swallows exceptions so a subscriber can never break ZDO loading. Returns false if the callback threw.
  /// </summary>
  public static bool TryInvoke<T>(Action<T>? callback, T arg, Action<Exception> onError)
  {
    if (callback == null) return true;
    try
    {
      callback(arg);
      return true;
    }
    catch (Exception e)
    {
      onError(e);
      return false;
    }
  }
}
