using System;
using System.Collections.Generic;
using System.Globalization;
using ValheimVehicles.SharedScripts.Recall;
using Zolantris.ModUtils;

namespace VehicleTools.Services;

/// <summary>
/// Wraps <see cref="VehicleDiscoveryStoreCore"/> against <see cref="ItemDrop.ItemData.m_customData"/>
/// so discovered vehicles travel with the recall handheld item and stay isolated per world UID.
/// </summary>
public static class VehicleDiscoveryService
{
  public static string ResolveWorldKey()
  {
    if (ZNet.instance != null && ZNet.m_world != null)
    {
      var worldUid = ZNet.instance.GetWorldUID();
      if (worldUid != 0L)
      {
        return worldUid.ToString(CultureInfo.InvariantCulture);
      }

      var worldName = ZNet.instance.GetWorldName();
      if (!string.IsNullOrWhiteSpace(worldName))
      {
        return worldName;
      }
    }

    return "default";
  }

  // TODO: Remove legacy Player.m_customData migration once players have migrated their recall data to items.
  public static bool MigrateLegacyPlayerData(Player? player, ItemDrop.ItemData? item, string? worldKey = null)
  {
    if (player == null || player.m_customData == null)
    {
      return false;
    }

    if (!player.m_customData.TryGetValue(RecallConstants.PlayerDiscoveredVehiclesKey, out var legacyRaw))
    {
      return false;
    }

    if (string.IsNullOrWhiteSpace(legacyRaw))
    {
      player.m_customData.Remove(RecallConstants.PlayerDiscoveredVehiclesKey);
      return false;
    }

    if (item == null || item.m_customData == null)
    {
      return false;
    }

    var key = string.IsNullOrWhiteSpace(worldKey) ? ResolveWorldKey() : worldKey!;
    item.m_customData.TryGetValue(RecallConstants.ItemDiscoveredVehiclesKey, out var existingItemRaw);
    var merged = VehicleDiscoveryStoreCore.MergeAllWorlds(
      existingItemRaw,
      legacyRaw,
      key,
      RecallConstants.MaxDiscoveryPayloadBytes,
      out var evictedWorlds);
    item.m_customData[RecallConstants.ItemDiscoveredVehiclesKey] = merged;
    player.m_customData.Remove(RecallConstants.PlayerDiscoveredVehiclesKey);

    if (evictedWorlds != null && evictedWorlds.Count > 0)
    {
      LoggerProvider.LogInfo($"[VehicleDiscoveryService] Evicted oldest recall world data during migration: {string.Join(", ", evictedWorlds)}.");
    }

    LoggerProvider.LogInfo("[VehicleDiscoveryService] Migrated legacy Player discovered recall data onto handheld item and removed it from Player.m_customData.");
    return true;
  }

  public static List<DiscoveredVehicleRecord> Load(ItemDrop.ItemData? item, string? worldKey = null)
  {
    if (item == null || item.m_customData == null)
    {
      return new List<DiscoveredVehicleRecord>();
    }

    var key = string.IsNullOrWhiteSpace(worldKey) ? ResolveWorldKey() : worldKey!;
    item.m_customData.TryGetValue(RecallConstants.ItemDiscoveredVehiclesKey, out var raw);
    return VehicleDiscoveryStoreCore.LoadForWorld(raw, key);
  }

  public static void Save(ItemDrop.ItemData? item, IReadOnlyList<DiscoveredVehicleRecord> records, string? worldKey = null)
  {
    if (item == null || item.m_customData == null) return;
    var key = string.IsNullOrWhiteSpace(worldKey) ? ResolveWorldKey() : worldKey!;
    item.m_customData.TryGetValue(RecallConstants.ItemDiscoveredVehiclesKey, out var existing);
    item.m_customData[RecallConstants.ItemDiscoveredVehiclesKey] =
      VehicleDiscoveryStoreCore.SaveForWorld(
        existing,
        key,
        records,
        RecallConstants.MaxDiscoveryPayloadBytes,
        out var evictedWorlds);

    if (evictedWorlds != null && evictedWorlds.Count > 0)
    {
      LoggerProvider.LogInfo($"[VehicleDiscoveryService] Evicted oldest recall world data to stay within {RecallConstants.MaxDiscoveryPayloadBytes} bytes: {string.Join(", ", evictedWorlds)}.");
    }
  }

  public static bool RecordDiscovery(
    ItemDrop.ItemData? item,
    int vehiclePersistentId,
    int currentEpoch,
    string? vehicleName,
    string? vehicleVariant,
    string? worldKey = null)
  {
    if (item == null || vehiclePersistentId == 0) return false;
    var records = Load(item, worldKey);
    var changed = VehicleDiscoveryStoreCore.UpsertDiscovery(
      records,
      vehiclePersistentId,
      currentEpoch,
      vehicleName,
      vehicleVariant,
      DateTime.UtcNow.Ticks);
    if (changed)
    {
      Save(item, records, worldKey);
    }

    return changed;
  }

  public static bool PruneDiscovery(ItemDrop.ItemData? item, int vehiclePersistentId, string? worldKey = null)
  {
    if (item == null || vehiclePersistentId == 0) return false;
    var records = Load(item, worldKey);
    var removed = VehicleDiscoveryStoreCore.Prune(records, vehiclePersistentId);
    if (removed)
    {
      Save(item, records, worldKey);
    }

    return removed;
  }
}
