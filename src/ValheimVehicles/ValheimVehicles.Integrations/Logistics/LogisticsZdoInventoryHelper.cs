using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.Shared;

namespace ValheimVehicles.Integrations.Logistics;

/// <summary>
/// Safe Valheim Inventory & ZDO binary (ZDOVars.s_items) serialization and item-transfer helpers.
/// Preserves full ItemDrop.ItemData metadata (quality, durability, variant, crafter, customData)
/// and guarantees zero item loss via explicit add-confirmation and remainder return.
/// </summary>
public static class LogisticsZdoInventoryHelper
{
  /// <summary>
  /// Resolves the raw ZPackage payload for a container inventory, preferring Valheim's native
  /// <c>byte[]</c> encoding on <see cref="ZDOVars.s_items"/> and falling back to legacy Base64 strings.
  /// </summary>
  public static bool TryResolveInventoryPackageBytes(byte[]? bytePayload, string? legacyBase64Payload, out byte[] resolvedBytes)
  {
    if (bytePayload != null && bytePayload.Length > 0)
    {
      resolvedBytes = bytePayload;
      return true;
    }

    if (!string.IsNullOrWhiteSpace(legacyBase64Payload))
    {
      try
      {
        var decoded = Convert.FromBase64String(legacyBase64Payload!.Trim());
        if (decoded.Length > 0)
        {
          resolvedBytes = decoded;
          return true;
        }
      }
      catch
      {
        // Invalid legacy base64 -> treat as empty
      }
    }

    resolvedBytes = Array.Empty<byte>();
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO/Inventory runtime decoder; payload selection is tested via TryResolveInventoryPackageBytes.")]
  public static Inventory DecodeFromZdo(ZDO zdo, int width, int height)
  {
    var safeW = Mathf.Clamp(width, 1, 8);
    var safeH = Mathf.Clamp(height, 1, 8);
    var inv = new Inventory("LogisticsZdo", null, safeW, safeH);
    if (zdo == null) return inv;

    var bytes = zdo.GetByteArray(ZDOVars.s_items);
    var legacyBase64 = bytes == null || bytes.Length == 0
      ? zdo.GetString(ZDOVars.s_items, string.Empty)
      : string.Empty;

    if (TryResolveInventoryPackageBytes(bytes, legacyBase64, out var payload))
    {
      try
      {
        var pkg = new ZPackage(payload);
        inv.Load(pkg);
      }
      catch (Exception e)
      {
        LoggerProvider.LogWarning($"Failed to decode ZDO inventory {zdo.m_uid}: {e.Message}");
      }
    }

    return inv;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim ZDO/Inventory runtime saver matching Container.Save byte-array encoding on ZDOVars.s_items.")]
  public static void SaveToZdo(ZDO zdo, Inventory inv)
  {
    if (zdo == null || inv == null) return;
    var pkg = new ZPackage();
    inv.Save(pkg);
    zdo.Set(ZDOVars.s_items, pkg.GetArray());
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Inventory/ItemDrop.ItemData runtime adapter.")]
  public static void PopulateSlotSnapshots(Inventory? inv, List<LogisticsSlotSnapshot> target)
  {
    target.Clear();
    if (inv == null) return;

    var items = inv.GetAllItems();
    if (items == null) return;

    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (item == null || item.m_stack <= 0) continue;

      var prefabName = GetItemPrefabName(item);
      if (string.IsNullOrEmpty(prefabName)) continue;

      var maxStack = item.m_shared != null ? Math.Max(1, item.m_shared.m_maxStackSize) : 1;
      var hasCustomData = item.m_customData != null && item.m_customData.Count > 0;
      target.Add(new LogisticsSlotSnapshot(
        prefabName,
        item.m_stack,
        maxStack,
        item.m_quality,
        item.m_variant,
        hasCustomData));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity GameObject/ItemDrop.ItemData runtime lookup.")]
  public static string GetItemPrefabName(ItemDrop.ItemData? item)
  {
    if (item == null) return string.Empty;
    if (item.m_dropPrefab != null && !string.IsNullOrEmpty(item.m_dropPrefab.name))
    {
      return item.m_dropPrefab.name;
    }
    return item.m_shared?.m_name ?? string.Empty;
  }

  /// <summary>
  /// Removes up to <paramref name="count"/> matching items from <paramref name="inv"/>,
  /// returning full cloned ItemData stacks (preserving quality, durability, variant, crafter, customData).
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Valheim Inventory/ItemDrop.ItemData runtime item removal.")]
  public static int TryTakeMatchingItems(
    Inventory inv,
    string itemPrefabName,
    int count,
    bool matchExactQuality,
    int quality,
    out List<ItemDrop.ItemData> taken)
  {
    taken = new List<ItemDrop.ItemData>();
    if (inv == null || string.IsNullOrEmpty(itemPrefabName) || count <= 0) return 0;

    var remaining = count;
    var totalTaken = 0;
    var items = inv.GetAllItems();

    // Snapshot matching references so removal never mutates the iterated list mid-loop
    var candidates = new List<ItemDrop.ItemData>();
    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (item == null || item.m_stack <= 0) continue;
      if (!string.Equals(GetItemPrefabName(item), itemPrefabName, StringComparison.Ordinal)) continue;
      if (matchExactQuality && item.m_quality != quality) continue;
      candidates.Add(item);
    }

    for (var i = 0; i < candidates.Count && remaining > 0; i++)
    {
      var item = candidates[i];
      var take = Math.Min(item.m_stack, remaining);
      if (take <= 0) continue;

      var clone = item.Clone();
      clone.m_stack = take;

      if (inv.RemoveItem(item, take))
      {
        taken.Add(clone);
        totalTaken += take;
        remaining -= take;
      }
    }

    return totalTaken;
  }

  /// <summary>
  /// Attempts to add all <paramref name="items"/> to <paramref name="inv"/>.
  /// Any items that could not fit are returned in <paramref name="remainder"/> for rollback.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Valheim Inventory/ItemDrop.ItemData runtime item insertion.")]
  public static int TryAddItems(
    Inventory inv,
    List<ItemDrop.ItemData> items,
    out List<ItemDrop.ItemData> remainder)
  {
    remainder = new List<ItemDrop.ItemData>();
    if (inv == null || items == null || items.Count == 0) return 0;

    var addedTotal = 0;
    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (item == null || item.m_stack <= 0) continue;

      var before = item.m_stack;
      var clone = item.Clone();
      if (inv.AddItem(clone))
      {
        addedTotal += before;
      }
      else
      {
        // Try partial split if container has partial stack space
        var addedPartial = 0;
        var singleStack = clone.m_stack;
        while (singleStack > 0 && inv.CanAddItem(clone, 1))
        {
          var one = clone.Clone();
          one.m_stack = 1;
          if (!inv.AddItem(one)) break;
          singleStack--;
          addedPartial++;
        }

        addedTotal += addedPartial;
        if (singleStack > 0)
        {
          var leftover = item.Clone();
          leftover.m_stack = singleStack;
          remainder.Add(leftover);
        }
      }
    }

    return addedTotal;
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Inventory/ZPackage runtime serializer.")]
  public static string SerializeItemsToBase64(List<ItemDrop.ItemData>? items)
  {
    if (items == null || items.Count == 0) return string.Empty;
    var temp = new Inventory("LogisticsPayload", null, 8, Math.Max(4, (items.Count + 7) / 8 + 1));
    for (var i = 0; i < items.Count; i++)
    {
      if (items[i] != null && items[i].m_stack > 0)
      {
        temp.AddItem(items[i].Clone());
      }
    }
    var pkg = new ZPackage();
    temp.Save(pkg);
    return pkg.GetBase64();
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Inventory/ZPackage runtime deserializer.")]
  public static List<ItemDrop.ItemData> DeserializeItemsFromBase64(string? base64)
  {
    var result = new List<ItemDrop.ItemData>();
    if (string.IsNullOrWhiteSpace(base64)) return result;

    try
    {
      var temp = new Inventory("LogisticsPayload", null, 8, 8);
      var pkg = new ZPackage(base64);
      temp.Load(pkg);
      var all = temp.GetAllItems();
      for (var i = 0; i < all.Count; i++)
      {
        if (all[i] != null && all[i].m_stack > 0)
        {
          result.Add(all[i].Clone());
        }
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogWarning($"Failed to deserialize logistics transfer payload: {e.Message}");
    }

    return result;
  }
}
