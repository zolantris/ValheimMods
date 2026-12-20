using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public enum RailPowerZdoKind
  {
    RailPylon = 0,
    RailStation = 1,
    RailVehicle = 2,
    PowerStorage = 3
  }

  public static class RailPowerZdoKindResolver
  {
    public static RailPowerZdoKind? Resolve(
      int prefabHash,
      int railPylonHash,
      int railStationHash,
      int railVehicleHash,
      int powerStorageHash)
    {
      if (prefabHash == railPylonHash) return RailPowerZdoKind.RailPylon;
      if (prefabHash == railStationHash) return RailPowerZdoKind.RailStation;
      if (prefabHash == railVehicleHash) return RailPowerZdoKind.RailVehicle;
      if (prefabHash == powerStorageHash) return RailPowerZdoKind.PowerStorage;
      return null;
    }
  }

  public readonly struct RailPowerZdoRecord
  {
    public RailPowerZdoRecord(long userId, uint id, RailPowerZdoKind kind)
    {
      UserId = userId;
      Id = id;
      Kind = kind;
    }

    public long UserId { get; }
    public uint Id { get; }
    public RailPowerZdoKind Kind { get; }
  }

  public sealed class RailPowerZdoIndexCore
  {
    private readonly Dictionary<(long UserId, uint Id), RailPowerZdoKind> _records = new();

    public int Count => _records.Count;

    public bool Add(long userId, uint id, RailPowerZdoKind kind)
    {
      if (userId == 0L && id == 0u) return false;

      var key = (userId, id);
      if (_records.TryGetValue(key, out var existing) && existing == kind) return false;
      _records[key] = kind;
      return true;
    }

    public bool Remove(long userId, uint id)
    {
      return _records.Remove((userId, id));
    }

    public void Clear()
    {
      _records.Clear();
    }

    public bool Replace(IEnumerable<RailPowerZdoRecord>? records)
    {
      var replacement = new Dictionary<(long UserId, uint Id), RailPowerZdoKind>();
      if (records != null)
      {
        foreach (var record in records)
        {
          if (record.UserId != 0L || record.Id != 0u)
            replacement[(record.UserId, record.Id)] = record.Kind;
        }
      }

      if (_records.Count == replacement.Count)
      {
        var equal = true;
        foreach (var pair in replacement)
        {
          if (!_records.TryGetValue(pair.Key, out var kind) || kind != pair.Value)
          {
            equal = false;
            break;
          }
        }

        if (equal) return false;
      }

      _records.Clear();
      foreach (var pair in replacement) _records.Add(pair.Key, pair.Value);
      return true;
    }

    public List<RailPowerZdoRecord> Snapshot()
    {
      var snapshot = new List<RailPowerZdoRecord>(_records.Count);
      foreach (var pair in _records)
        snapshot.Add(new RailPowerZdoRecord(pair.Key.UserId, pair.Key.Id, pair.Value));
      return snapshot;
    }
  }
}
