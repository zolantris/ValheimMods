using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.Shared;
namespace ValheimVehicles.ModSupport;

public static class ValheimContainerTracker
{
  private static readonly HashSet<Container> _activeContainers = new();
  private static float lastSanitize = 0f;
  private static float sanitizeInterval = 5f;
  public static HashSet<Container> ActiveContainers => _activeContainers;
  public static Action<Container>? OnContainerAddSubscriptions = null;
  public static Action<Container>? OnContainerRemoveSubscriptions = null;

  /// <summary>
  /// Pure predicate evaluating whether a container is a valid, networked world/vehicle
  /// container rather than a non-networked or player-attached proxy container (e.g. backpack proxies).
  /// </summary>
  public static bool IsTrackableContainerState(
    bool isContainerValid,
    bool hasInventory,
    bool hasValidZNetView,
    bool isUnderPlayer)
  {
    return isContainerValid && hasInventory && hasValidZNetView && !isUnderPlayer;
  }

  /// <summary>
  /// Returns true only for active world/vehicle containers with a valid ZNetView/ZDO
  /// and not parented under a <see cref="Player"/>.
  /// </summary>
  public static bool IsTrackableContainer(Container? container)
  {
    if (container == null) return false;
    var hasInventory = container.m_inventory != null || container.GetInventory() != null;
    var hasValidZNetView = container.m_nview != null && container.m_nview.IsValid();
    var isUnderPlayer = container.GetComponentInParent<Player>() != null;
    return IsTrackableContainerState(true, hasInventory, hasValidZNetView, isUnderPlayer);
  }

  public static void AddContainer(Container container)
  {
    if (!IsTrackableContainer(container)) return;
    _activeContainers.Add(container);
    SanitizeContainers();

    // actions
    OnContainerAddSubscriptions?.Invoke(container);
  }

  public static void RemoveContainer(Container container)
  {
    if (ReferenceEquals(container, null)) return;
    _activeContainers.Remove(container);
    SanitizeContainers();

    // actions
    OnContainerRemoveSubscriptions?.Invoke(container);
  }

  private static void SanitizeContainers()
  {
    try
    {
      if (Time.fixedTime > lastSanitize + sanitizeInterval)
      {
        lastSanitize = Time.fixedTime;
        _activeContainers.RemoveWhere(x => x == null);
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Error sanitizing containers: {e}");
    }
  }

  /// <summary>
  /// Removes container items by Name and returns number removed.
  /// </summary>
  public static int RemoveItemsByName(Inventory inventory, string tokenId, int amount)
  {
    var removed = 0;

    try
    {
      while (amount > 0)
      {
        var item = inventory.GetItem(tokenId);
        if (item == null) break; // No more items to remove
        var take = Mathf.Min(item.m_stack, amount);
        if (take <= 0) break;
        if (inventory.RemoveItem(item, take))
        {
          removed += take;
          amount -= take;
        }
        else
        {
          break; // Defensive, should never fail here, but...
        }
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"Error removing items by name: {e}");
    }
    return removed;
  }
}