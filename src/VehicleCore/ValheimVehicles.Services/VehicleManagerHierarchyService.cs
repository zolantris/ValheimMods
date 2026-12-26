using System.Collections.Generic;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure C# parent-child docking hierarchy tracker for VehicleManager instances
/// (1:many parent -> children, 1:1 child -> parent) with self-parent and reparenting safety.
/// </summary>
public class VehicleManagerHierarchyService
{
  private readonly Dictionary<int, HashSet<int>> _parentToChildren = new();
  private readonly Dictionary<int, int> _childToParent = new();

  public bool TryLinkChildToParent(int childManagerId, int parentManagerId)
  {
    if (childManagerId == 0 || parentManagerId == 0 || childManagerId == parentManagerId)
      return false;

    if (_childToParent.TryGetValue(childManagerId, out var existingParent))
    {
      if (existingParent == parentManagerId) return true;
      UnlinkChild(childManagerId);
    }

    if (!_parentToChildren.TryGetValue(parentManagerId, out var children))
    {
      children = new HashSet<int>();
      _parentToChildren[parentManagerId] = children;
    }

    children.Add(childManagerId);
    _childToParent[childManagerId] = parentManagerId;
    return true;
  }

  public bool UnlinkChild(int childManagerId)
  {
    if (!_childToParent.TryGetValue(childManagerId, out var parentId))
      return false;

    _childToParent.Remove(childManagerId);

    if (_parentToChildren.TryGetValue(parentId, out var children))
    {
      children.Remove(childManagerId);
      if (children.Count == 0)
        _parentToChildren.Remove(parentId);
    }

    return true;
  }

  public void RemoveParent(int parentManagerId)
  {
    if (!_parentToChildren.TryGetValue(parentManagerId, out var children))
      return;

    foreach (var childId in children)
    {
      _childToParent.Remove(childId);
    }

    _parentToChildren.Remove(parentManagerId);
  }

  public bool TryGetParent(int childManagerId, out int parentManagerId)
  {
    return _childToParent.TryGetValue(childManagerId, out parentManagerId);
  }

  public IReadOnlyCollection<int> GetChildren(int parentManagerId)
  {
    return _parentToChildren.TryGetValue(parentManagerId, out var children)
      ? children
      : System.Array.Empty<int>();
  }

  public void Clear()
  {
    _parentToChildren.Clear();
    _childToParent.Clear();
  }
}
