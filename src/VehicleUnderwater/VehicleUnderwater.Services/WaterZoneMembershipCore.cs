using System.Collections.Generic;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure membership tracker for characters inside (possibly overlapping) water mask zones.
/// Keyed by the character id, not the zone id.
/// </summary>
public class WaterZoneMembershipCore<TKey, TZone>
  where TKey : notnull
  where TZone : class
{
  private readonly Dictionary<TKey, HashSet<TZone>> _zonesByMember = new();

  public int MemberCount => _zonesByMember.Count;

  public bool IsMember(TKey key) => _zonesByMember.ContainsKey(key);

  public int GetZoneCount(TKey key)
  {
    return _zonesByMember.TryGetValue(key, out var zones) ? zones.Count : 0;
  }

  public bool IsInZone(TKey key, TZone zone)
  {
    return _zonesByMember.TryGetValue(key, out var zones) &&
           zones.Contains(zone);
  }

  /// <returns>true when this is the first zone the member entered (new membership)</returns>
  public bool Enter(TKey key, TZone zone)
  {
    if (_zonesByMember.TryGetValue(key, out var zones))
    {
      zones.Add(zone);
      return false;
    }

    _zonesByMember[key] = [zone];
    return true;
  }

  /// <returns>true when the member left their last zone (membership removed)</returns>
  public bool Exit(TKey key, TZone zone)
  {
    if (!_zonesByMember.TryGetValue(key, out var zones)) return false;
    if (!zones.Remove(zone)) return false;
    if (zones.Count > 0) return false;
    _zonesByMember.Remove(key);
    return true;
  }

  /// <summary>Returns any remaining zone for the member, otherwise null.</summary>
  public TZone? GetAnyZone(TKey key)
  {
    if (!_zonesByMember.TryGetValue(key, out var zones)) return null;
    foreach (var zone in zones) return zone;
    return null;
  }

  /// <summary>Removes the zone from every member. Returns members that no longer belong to any zone.</summary>
  public List<TKey> RemoveZone(TZone zone)
  {
    var released = new List<TKey>();
    var keys = new List<TKey>(_zonesByMember.Keys);
    foreach (var key in keys)
    {
      if (Exit(key, zone)) released.Add(key);
    }

    return released;
  }

  public void Clear() => _zonesByMember.Clear();
}
