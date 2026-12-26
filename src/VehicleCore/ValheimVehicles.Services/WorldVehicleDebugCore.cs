using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Lightweight pure-C# snapshot of a world ZDO for building the debug world-vehicle list.
/// </summary>
public readonly struct WorldVehicleZdoSnapshot
{
  public readonly VehicleZdoKey Key;
  public readonly int PrefabHash;
  public readonly int PersistentId;
  public readonly int ParentVehicleId;
  public readonly int SwivelParentId;
  public readonly string VehicleName;
  public readonly Vector3 Position;

  public WorldVehicleZdoSnapshot(
    VehicleZdoKey key,
    int prefabHash,
    int persistentId,
    int parentVehicleId,
    int swivelParentId,
    string? vehicleName,
    Vector3 position)
  {
    Key = key;
    PrefabHash = prefabHash;
    PersistentId = persistentId;
    ParentVehicleId = parentVehicleId;
    SwivelParentId = swivelParentId;
    VehicleName = vehicleName ?? string.Empty;
    Position = position;
  }
}

/// <summary>
/// Aggregated count of a single prefab type registered to a vehicle.
/// </summary>
public readonly struct WorldVehiclePrefabEntry
{
  public string PrefabName { get; }
  public int Count { get; }

  public WorldVehiclePrefabEntry(string prefabName, int count)
  {
    PrefabName = string.IsNullOrWhiteSpace(prefabName) ? "Unknown" : prefabName;
    Count = Math.Max(0, count);
  }
}

/// <summary>
/// Debug summary entry for a single vehicle in the world, including its registered
/// <c>MBParentId</c> / swivel-child prefab breakdown.
/// </summary>
public sealed class WorldVehicleEntry
{
  public VehicleZdoKey VehicleKey { get; }
  public int PersistentId { get; }
  public string VehicleName { get; }
  public string VehicleType { get; }
  public Vector3 Position { get; }
  public float Distance { get; }
  public int RegisteredPrefabCount { get; }
  public IReadOnlyList<WorldVehiclePrefabEntry> PrefabBreakdown { get; }

  public WorldVehicleEntry(
    VehicleZdoKey vehicleKey,
    int persistentId,
    string? vehicleName,
    string? vehicleType,
    Vector3 position,
    float distance,
    int registeredPrefabCount,
    IReadOnlyList<WorldVehiclePrefabEntry>? prefabBreakdown)
  {
    VehicleKey = vehicleKey;
    PersistentId = persistentId;
    VehicleName = string.IsNullOrWhiteSpace(vehicleName) ? "Unnamed" : vehicleName!.Trim();
    VehicleType = string.IsNullOrWhiteSpace(vehicleType) ? "Vehicle" : vehicleType!.Trim();
    Position = position;
    Distance = float.IsNaN(distance) || float.IsInfinity(distance) ? 0f : distance;
    RegisteredPrefabCount = Math.Max(0, registeredPrefabCount);
    PrefabBreakdown = prefabBreakdown ?? Array.Empty<WorldVehiclePrefabEntry>();
  }
}

/// <summary>
/// Pure C# aggregation, filtering, sorting, and binary serialization for the
/// World Vehicles debug inspector.
/// </summary>
public static class WorldVehicleDebugCore
{
  private const int SerializationVersion = 1;

  public static List<WorldVehicleEntry> BuildWorldVehicleList(
    IReadOnlyList<WorldVehicleZdoSnapshot>? worldZdos,
    Vector3 referencePosition,
    Func<int, string?>? resolvePrefabName)
  {
    var results = new List<WorldVehicleEntry>();
    if (worldZdos == null || worldZdos.Count == 0)
    {
      return results;
    }

    var vehicleRecords = new List<WorldVehicleZdoSnapshot>();
    var childrenByParentId = new Dictionary<int, List<WorldVehicleZdoSnapshot>>();
    var childrenBySwivelId = new Dictionary<int, List<WorldVehicleZdoSnapshot>>();

    for (var i = 0; i < worldZdos.Count; i++)
    {
      var rec = worldZdos[i];
      if (rec.Key.IsNone)
      {
        continue;
      }

      if (VehicleDeletionCore.IsVehiclePrefabHash(rec.PrefabHash))
      {
        vehicleRecords.Add(rec);
        continue;
      }

      if (rec.ParentVehicleId != 0)
      {
        if (!childrenByParentId.TryGetValue(rec.ParentVehicleId, out var list))
        {
          list = new List<WorldVehicleZdoSnapshot>();
          childrenByParentId[rec.ParentVehicleId] = list;
        }
        list.Add(rec);
      }

      if (rec.SwivelParentId != 0)
      {
        if (!childrenBySwivelId.TryGetValue(rec.SwivelParentId, out var swivelList))
        {
          swivelList = new List<WorldVehicleZdoSnapshot>();
          childrenBySwivelId[rec.SwivelParentId] = swivelList;
        }
        swivelList.Add(rec);
      }
    }

    for (var i = 0; i < vehicleRecords.Count; i++)
    {
      var vehicle = vehicleRecords[i];
      var countsByPrefab = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
      var seenKeys = new HashSet<VehicleZdoKey>();
      var childPersistentIds = new List<int>();
      var totalCount = 0;

      if (vehicle.PersistentId != 0 &&
          childrenByParentId.TryGetValue(vehicle.PersistentId, out var directChildren))
      {
        for (var j = 0; j < directChildren.Count; j++)
        {
          var child = directChildren[j];
          if (child.Key == vehicle.Key || !seenKeys.Add(child.Key))
          {
            continue;
          }

          totalCount++;
          IncrementPrefabCount(countsByPrefab, ResolveName(child.PrefabHash, resolvePrefabName));

          if (child.PersistentId != 0)
          {
            childPersistentIds.Add(child.PersistentId);
          }
        }
      }

      for (var j = 0; j < childPersistentIds.Count; j++)
      {
        if (!childrenBySwivelId.TryGetValue(childPersistentIds[j], out var swivelChildren))
        {
          continue;
        }

        for (var k = 0; k < swivelChildren.Count; k++)
        {
          var swivelChild = swivelChildren[k];
          if (swivelChild.Key == vehicle.Key || !seenKeys.Add(swivelChild.Key))
          {
            continue;
          }

          totalCount++;
          IncrementPrefabCount(countsByPrefab, ResolveName(swivelChild.PrefabHash, resolvePrefabName));
        }
      }

      var breakdown = new List<WorldVehiclePrefabEntry>(countsByPrefab.Count);
      foreach (var kvp in countsByPrefab)
      {
        breakdown.Add(new WorldVehiclePrefabEntry(kvp.Key, kvp.Value));
      }

      breakdown.Sort((a, b) => string.Compare(a.PrefabName, b.PrefabName, StringComparison.OrdinalIgnoreCase));

      var dist = SafeDistance(referencePosition, vehicle.Position);
      var vehicleType = ResolveName(vehicle.PrefabHash, resolvePrefabName);

      results.Add(new WorldVehicleEntry(
        vehicle.Key,
        vehicle.PersistentId,
        vehicle.VehicleName,
        vehicleType,
        vehicle.Position,
        dist,
        totalCount,
        breakdown));
    }

    return results;
  }

  public static List<WorldVehicleEntry> FilterAndSort(
    IReadOnlyList<WorldVehicleEntry>? items,
    string? searchQuery,
    bool sortAscending = true)
  {
    if (items == null || items.Count == 0)
    {
      return new List<WorldVehicleEntry>();
    }

    var results = GuiListFilterCore.FilterAndSort(
      items,
      searchQuery,
      item => new[]
      {
        item.VehicleName,
        item.VehicleType,
        item.PersistentId.ToString(),
        item.VehicleKey.ToString()
      },
      item => item.Distance,
      sortByDistance: true,
      ascending: sortAscending);

    results.Sort((left, right) =>
    {
      var distanceComparison = left.Distance.CompareTo(right.Distance);
      if (distanceComparison != 0)
      {
        return sortAscending ? distanceComparison : -distanceComparison;
      }

      var nameComparison = string.Compare(left.VehicleName, right.VehicleName, StringComparison.OrdinalIgnoreCase);
      if (nameComparison != 0)
      {
        return nameComparison;
      }

      var persistentComparison = left.PersistentId.CompareTo(right.PersistentId);
      if (persistentComparison != 0)
      {
        return persistentComparison;
      }

      var userComparison = left.VehicleKey.UserId.CompareTo(right.VehicleKey.UserId);
      if (userComparison != 0)
      {
        return userComparison;
      }

      return left.VehicleKey.Id.CompareTo(right.VehicleKey.Id);
    });

    return results;
  }

  public static byte[] SerializeEntries(IReadOnlyList<WorldVehicleEntry>? entries)
  {
    using var ms = new MemoryStream();
    using var writer = new BinaryWriter(ms);

    writer.Write(SerializationVersion);
    var count = entries?.Count ?? 0;
    writer.Write(count);

    for (var i = 0; i < count; i++)
    {
      var entry = entries![i];
      writer.Write(entry.VehicleKey.UserId);
      writer.Write(entry.VehicleKey.Id);
      writer.Write(entry.PersistentId);
      writer.Write(entry.VehicleName);
      writer.Write(entry.VehicleType);
      writer.Write(entry.Position.x);
      writer.Write(entry.Position.y);
      writer.Write(entry.Position.z);
      writer.Write(entry.RegisteredPrefabCount);

      var breakdown = entry.PrefabBreakdown;
      writer.Write(breakdown.Count);
      for (var j = 0; j < breakdown.Count; j++)
      {
        writer.Write(breakdown[j].PrefabName);
        writer.Write(breakdown[j].Count);
      }
    }

    writer.Flush();
    return ms.ToArray();
  }

  public static List<WorldVehicleEntry> DeserializeEntries(byte[]? data, Vector3 referencePosition)
  {
    var results = new List<WorldVehicleEntry>();
    if (data == null || data.Length == 0)
    {
      return results;
    }

    try
    {
      using var ms = new MemoryStream(data);
      using var reader = new BinaryReader(ms);

      var version = reader.ReadInt32();
      if (version != SerializationVersion)
      {
        return results;
      }

      var count = reader.ReadInt32();
      if (count < 0)
      {
        return results;
      }

      for (var i = 0; i < count; i++)
      {
        var userId = reader.ReadInt64();
        var id = reader.ReadUInt32();
        var persistentId = reader.ReadInt32();
        var vehicleName = reader.ReadString();
        var vehicleType = reader.ReadString();
        var x = reader.ReadSingle();
        var y = reader.ReadSingle();
        var z = reader.ReadSingle();
        var registeredCount = reader.ReadInt32();
        var breakdownCount = reader.ReadInt32();

        var breakdown = new List<WorldVehiclePrefabEntry>(Math.Max(0, breakdownCount));
        for (var j = 0; j < breakdownCount; j++)
        {
          var prefabName = reader.ReadString();
          var prefabCount = reader.ReadInt32();
          breakdown.Add(new WorldVehiclePrefabEntry(prefabName, prefabCount));
        }

        var pos = new Vector3(x, y, z);
        var dist = SafeDistance(referencePosition, pos);
        results.Add(new WorldVehicleEntry(
          new VehicleZdoKey(userId, id),
          persistentId,
          vehicleName,
          vehicleType,
          pos,
          dist,
          registeredCount,
          breakdown));
      }
    }
    catch (EndOfStreamException)
    {
      results.Clear();
    }

    return results;
  }

  private static string ResolveName(int prefabHash, Func<int, string?>? resolvePrefabName)
  {
    var resolved = resolvePrefabName?.Invoke(prefabHash);
    return string.IsNullOrWhiteSpace(resolved) ? $"Unknown ({prefabHash})" : resolved!.Trim();
  }

  private static void IncrementPrefabCount(Dictionary<string, int> counts, string prefabName)
  {
    if (counts.TryGetValue(prefabName, out var current))
    {
      counts[prefabName] = current + 1;
    }
    else
    {
      counts[prefabName] = 1;
    }
  }

  private static float SafeDistance(Vector3 a, Vector3 b)
  {
    if (float.IsNaN(a.x) || float.IsNaN(a.y) || float.IsNaN(a.z) ||
        float.IsNaN(b.x) || float.IsNaN(b.y) || float.IsNaN(b.z) ||
        float.IsInfinity(a.x) || float.IsInfinity(a.y) || float.IsInfinity(a.z) ||
        float.IsInfinity(b.x) || float.IsInfinity(b.y) || float.IsInfinity(b.z))
    {
      return 0f;
    }

    return Vector3.Distance(a, b);
  }
}
