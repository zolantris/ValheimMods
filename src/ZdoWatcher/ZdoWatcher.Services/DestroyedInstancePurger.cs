using System;
using System.Collections.Generic;

namespace ZdoWatcher.ZdoWatcher.Services;

/// <summary>Thin seam over ZDO / ZDOMan operations used when purging destroyed instances.</summary>
public interface IPurgeZdoOps<in TZdo> where TZdo : class
{
  void SetCreated(TZdo zdo, bool created);
  byte GetTempRemoveEarmark(TZdo zdo);
  bool IsPersistent(TZdo zdo);
  bool IsOwner(TZdo zdo);
  void DestroyZdo(TZdo zdo);
}

/// <summary>
/// Pure decision logic for ZNetScene.m_instances purging. Entries whose view was destroyed
/// (alive == false) are removed, their ZDO flagged Created=false and, if out of range, non-persistent
/// and owned, destroyed.
/// </summary>
public class DestroyedInstancePurger<TZdo> where TZdo : class
{
  private readonly List<TZdo> _destroyed = new();

  /// <returns>number of purged entries</returns>
  public int Purge(IEnumerable<KeyValuePair<TZdo, bool>> instances,
    Action<TZdo> removeInstance, IPurgeZdoOps<TZdo> ops, byte currentEarmark)
  {
    _destroyed.Clear();
    foreach (var kvp in instances)
      if (!kvp.Value) _destroyed.Add(kvp.Key);

    var count = _destroyed.Count;
    if (count == 0) return 0;

    foreach (var zdo in _destroyed)
    {
      if (zdo == null) continue;
      removeInstance(zdo);
      ops.SetCreated(zdo, false);
      if (ops.GetTempRemoveEarmark(zdo) != currentEarmark && !ops.IsPersistent(zdo) && ops.IsOwner(zdo))
        ops.DestroyZdo(zdo);
    }

    _destroyed.Clear();
    return count;
  }
}
