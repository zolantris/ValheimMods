// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ValheimVehicles.SharedScripts.Recall
{
  /// <summary>
  /// Pure C# 9.0 per-world store for discovered vehicles saved in <c>Player.m_customData</c>.
  /// Uses a dependency-free line-based codec so it works identically in Unity, .NET 8 tests,
  /// and dedicated servers without external JSON dependencies.
  /// Format per world block: <c>worldUid\tpersistentId\tepoch\tlastTicks\tvariant\tname</c>
  /// </summary>
  public static class VehicleDiscoveryStoreCore
  {
    private const string FormatHeader = "VVRD1";

    public static List<DiscoveredVehicleRecord> LoadForWorld(string? serialized, string worldKey)
    {
      var results = new List<DiscoveredVehicleRecord>();
      if (string.IsNullOrWhiteSpace(serialized) || string.IsNullOrWhiteSpace(worldKey))
      {
        return results;
      }

      var all = ParseAllEntries(serialized!);
      for (var i = 0; i < all.Count; i++)
      {
        if (string.Equals(all[i].WorldKey, worldKey, StringComparison.Ordinal))
        {
          results.Add(all[i].Record);
        }
      }

      return results;
    }

    public static string SaveForWorld(
      string? existingSerialized,
      string worldKey,
      IReadOnlyList<DiscoveredVehicleRecord>? worldRecords)
    {
      return SaveForWorld(
        existingSerialized,
        worldKey,
        worldRecords,
        RecallConstants.MaxDiscoveryPayloadBytes,
        out _);
    }

    public static string SaveForWorld(
      string? existingSerialized,
      string worldKey,
      IReadOnlyList<DiscoveredVehicleRecord>? worldRecords,
      int maxUtf8Bytes,
      out List<string>? evictedWorldKeys)
    {
      evictedWorldKeys = null;
      if (string.IsNullOrWhiteSpace(worldKey))
      {
        return existingSerialized ?? string.Empty;
      }

      var retained = new List<WorldRecordEntry>();
      if (!string.IsNullOrWhiteSpace(existingSerialized))
      {
        var all = ParseAllEntries(existingSerialized!);
        for (var i = 0; i < all.Count; i++)
        {
          if (!string.Equals(all[i].WorldKey, worldKey, StringComparison.Ordinal))
          {
            retained.Add(all[i]);
          }
        }
      }

      if (worldRecords != null)
      {
        for (var i = 0; i < worldRecords.Count; i++)
        {
          var record = worldRecords[i];
          if (record == null || record.VehiclePersistentId == 0 || record.DiscoveredEpoch <= 0)
          {
            continue;
          }

          retained.Add(new WorldRecordEntry(worldKey, record));
        }
      }

      var serialized = SerializeAllEntries(retained);
      if (maxUtf8Bytes > 0 && Encoding.UTF8.GetByteCount(serialized) > maxUtf8Bytes)
      {
        serialized = EvictOldestInactiveWorlds(retained, worldKey, maxUtf8Bytes, out evictedWorldKeys);
      }

      return serialized;
    }

    /// <summary>
    /// Merges all world blocks from <paramref name="sourceSerialized"/> into
    /// <paramref name="targetSerialized"/>, preserving existing entries and enforcing
    /// the UTF-8 byte budget by evicting oldest inactive worlds first.
    /// </summary>
    public static string MergeAllWorlds(
      string? targetSerialized,
      string? sourceSerialized,
      string activeWorldKey,
      int maxUtf8Bytes,
      out List<string>? evictedWorldKeys)
    {
      evictedWorldKeys = null;
      if (string.IsNullOrWhiteSpace(sourceSerialized))
      {
        return targetSerialized ?? string.Empty;
      }

      var combined = string.IsNullOrWhiteSpace(targetSerialized)
        ? new List<WorldRecordEntry>()
        : ParseAllEntries(targetSerialized!);
      var source = ParseAllEntries(sourceSerialized!);

      for (var i = 0; i < source.Count; i++)
      {
        var src = source[i];
        var matchedIndex = -1;
        for (var j = 0; j < combined.Count; j++)
        {
          if (string.Equals(combined[j].WorldKey, src.WorldKey, StringComparison.Ordinal) &&
              combined[j].Record.VehiclePersistentId == src.Record.VehiclePersistentId)
          {
            matchedIndex = j;
            break;
          }
        }

        if (matchedIndex < 0)
        {
          combined.Add(src);
        }
        else
        {
          var existing = combined[matchedIndex].Record;
          var replaceEpoch = src.Record.DiscoveredEpoch > existing.DiscoveredEpoch;
          var replaceTicks = src.Record.LastDiscoveredUtcTicks > existing.LastDiscoveredUtcTicks;
          if (replaceEpoch || replaceTicks)
          {
            existing.DiscoveredEpoch = Math.Max(existing.DiscoveredEpoch, src.Record.DiscoveredEpoch);
            if (!string.IsNullOrEmpty(src.Record.LastKnownName)) existing.LastKnownName = src.Record.LastKnownName;
            if (!string.IsNullOrEmpty(src.Record.VehicleVariant)) existing.VehicleVariant = src.Record.VehicleVariant;
            if (replaceTicks) existing.LastDiscoveredUtcTicks = src.Record.LastDiscoveredUtcTicks;
          }
        }
      }

      var serialized = SerializeAllEntries(combined);
      if (maxUtf8Bytes > 0 && Encoding.UTF8.GetByteCount(serialized) > maxUtf8Bytes)
      {
        serialized = EvictOldestInactiveWorlds(combined, activeWorldKey, maxUtf8Bytes, out evictedWorldKeys);
      }

      return serialized;
    }

    private static string EvictOldestInactiveWorlds(
      List<WorldRecordEntry> entries,
      string activeWorldKey,
      int maxUtf8Bytes,
      out List<string>? evictedWorldKeys)
    {
      evictedWorldKeys = null;
      var serialized = SerializeAllEntries(entries);

      while (Encoding.UTF8.GetByteCount(serialized) > maxUtf8Bytes)
      {
        var oldestWorld = FindOldestInactiveWorldKey(entries, activeWorldKey);
        if (oldestWorld == null)
        {
          break;
        }

        for (var i = entries.Count - 1; i >= 0; i--)
        {
          if (string.Equals(entries[i].WorldKey, oldestWorld, StringComparison.Ordinal))
          {
            entries.RemoveAt(i);
          }
        }

        if (evictedWorldKeys == null)
        {
          evictedWorldKeys = new List<string>();
        }

        evictedWorldKeys.Add(oldestWorld);
        serialized = SerializeAllEntries(entries);
      }

      return serialized;
    }

    private static string? FindOldestInactiveWorldKey(List<WorldRecordEntry> entries, string activeWorldKey)
    {
      var latestTickByWorld = new Dictionary<string, long>(StringComparer.Ordinal);
      for (var i = 0; i < entries.Count; i++)
      {
        var worldKey = entries[i].WorldKey;
        if (!string.IsNullOrEmpty(activeWorldKey) &&
            string.Equals(worldKey, activeWorldKey, StringComparison.Ordinal))
        {
          continue;
        }

        var ticks = entries[i].Record.LastDiscoveredUtcTicks;
        if (!latestTickByWorld.TryGetValue(worldKey, out var currentMax) || ticks > currentMax)
        {
          latestTickByWorld[worldKey] = ticks;
        }
      }

      string? oldestKey = null;
      var oldestTicks = long.MaxValue;
      foreach (var kvp in latestTickByWorld)
      {
        if (oldestKey == null ||
            kvp.Value < oldestTicks ||
            (kvp.Value == oldestTicks && string.Compare(kvp.Key, oldestKey, StringComparison.Ordinal) < 0))
        {
          oldestKey = kvp.Key;
          oldestTicks = kvp.Value;
        }
      }

      return oldestKey;
    }

    public static bool UpsertDiscovery(
      List<DiscoveredVehicleRecord> records,
      int vehiclePersistentId,
      int currentEpoch,
      string? vehicleName,
      string? vehicleVariant,
      long utcTicks)
    {
      if (records == null) throw new ArgumentNullException(nameof(records));
      if (vehiclePersistentId == 0) return false;
      var safeEpoch = currentEpoch > 0 ? currentEpoch : RecallConstants.DefaultRecallEpoch;
      var safeName = SanitizeField(vehicleName);
      var safeVariant = SanitizeField(vehicleVariant);

      for (var i = 0; i < records.Count; i++)
      {
        var existing = records[i];
        if (existing.VehiclePersistentId != vehiclePersistentId) continue;

        var changed =
          existing.DiscoveredEpoch != safeEpoch ||
          !string.Equals(existing.LastKnownName, safeName, StringComparison.Ordinal) ||
          !string.Equals(existing.VehicleVariant, safeVariant, StringComparison.Ordinal);

        existing.DiscoveredEpoch = safeEpoch;
        if (!string.IsNullOrEmpty(safeName)) existing.LastKnownName = safeName;
        if (!string.IsNullOrEmpty(safeVariant)) existing.VehicleVariant = safeVariant;
        existing.LastDiscoveredUtcTicks = utcTicks;
        return changed;
      }

      records.Add(new DiscoveredVehicleRecord
      {
        VehiclePersistentId = vehiclePersistentId,
        DiscoveredEpoch = safeEpoch,
        LastKnownName = safeName,
        VehicleVariant = safeVariant,
        LastDiscoveredUtcTicks = utcTicks
      });
      return true;
    }

    public static bool Prune(List<DiscoveredVehicleRecord> records, int vehiclePersistentId)
    {
      if (records == null) throw new ArgumentNullException(nameof(records));
      for (var i = records.Count - 1; i >= 0; i--)
      {
        if (records[i].VehiclePersistentId == vehiclePersistentId)
        {
          records.RemoveAt(i);
          return true;
        }
      }

      return false;
    }

    public static bool IsEpochMismatch(DiscoveredVehicleRecord record, int liveEpoch)
    {
      if (record == null) return true;
      var safeLive = liveEpoch > 0 ? liveEpoch : RecallConstants.DefaultRecallEpoch;
      return record.DiscoveredEpoch != safeLive;
    }

    private static string SerializeAllEntries(List<WorldRecordEntry> entries)
    {
      if (entries.Count == 0)
      {
        return string.Empty;
      }

      var sb = new StringBuilder(entries.Count * 64 + 8);
      sb.Append(FormatHeader).Append('\n');

      for (var i = 0; i < entries.Count; i++)
      {
        var entry = entries[i];
        var rec = entry.Record;
        sb.Append(EncodeField(entry.WorldKey)).Append('\t')
          .Append(rec.VehiclePersistentId.ToString(CultureInfo.InvariantCulture)).Append('\t')
          .Append(rec.DiscoveredEpoch.ToString(CultureInfo.InvariantCulture)).Append('\t')
          .Append(rec.LastDiscoveredUtcTicks.ToString(CultureInfo.InvariantCulture)).Append('\t')
          .Append(EncodeField(rec.VehicleVariant)).Append('\t')
          .Append(EncodeField(rec.LastKnownName))
          .Append('\n');
      }

      return sb.ToString();
    }

    private static List<WorldRecordEntry> ParseAllEntries(string serialized)
    {
      var result = new List<WorldRecordEntry>();
      if (string.IsNullOrEmpty(serialized)) return result;

      var lines = serialized.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
      if (lines.Length == 0 || !string.Equals(lines[0], FormatHeader, StringComparison.Ordinal))
      {
        return result;
      }

      for (var i = 1; i < lines.Length; i++)
      {
        var parts = lines[i].Split('\t');
        if (parts.Length < 6) continue;

        if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var vehicleId) ||
            vehicleId == 0)
        {
          continue;
        }

        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch) ||
            epoch <= 0)
        {
          continue;
        }

        if (!long.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks))
        {
          ticks = 0L;
        }

        var worldKey = DecodeField(parts[0]);
        if (string.IsNullOrWhiteSpace(worldKey)) continue;

        result.Add(new WorldRecordEntry(worldKey, new DiscoveredVehicleRecord
        {
          VehiclePersistentId = vehicleId,
          DiscoveredEpoch = epoch,
          LastDiscoveredUtcTicks = ticks,
          VehicleVariant = DecodeField(parts[4]),
          LastKnownName = DecodeField(parts[5])
        }));
      }

      return result;
    }

    private static string SanitizeField(string? value)
    {
      if (string.IsNullOrEmpty(value)) return string.Empty;
      return value!.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static string EncodeField(string? value)
    {
      var sanitized = SanitizeField(value);
      return Uri.EscapeDataString(sanitized);
    }

    private static string DecodeField(string? value)
    {
      if (string.IsNullOrEmpty(value)) return string.Empty;
      try
      {
        return Uri.UnescapeDataString(value!);
      }
      catch (UriFormatException)
      {
        return string.Empty;
      }
    }

    private readonly struct WorldRecordEntry
    {
      public readonly string WorldKey;
      public readonly DiscoveredVehicleRecord Record;

      public WorldRecordEntry(string worldKey, DiscoveredVehicleRecord record)
      {
        WorldKey = worldKey;
        Record = record;
      }
    }
  }
}
