using System;
using System.Collections.Generic;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Pure C# core orchestration for <see cref="AmmoController"/>: manages container
  /// inventory change subscriptions, unsubscription on container removal or controller
  /// teardown, debounced partial ammo updates, authoritative recounts, and ammo consumption.
  /// Standalone Unity-safe with no Valheim or Unity native ICall dependencies.
  /// </summary>
  public sealed class AmmoControllerCore<TContainer, TInventory>
    where TContainer : class
    where TInventory : class
  {
    private readonly struct SubscriptionEntry
    {
      public readonly TInventory Inventory;
      public readonly Action Handler;

      public SubscriptionEntry(TInventory inventory, Action handler)
      {
        Inventory = inventory;
        Handler = handler;
      }
    }

    public struct AmmoInventorySnapshot
    {
      public int explosiveAmmo;
      public int solidAmmo;
    }

    private readonly HashSet<TContainer> _nearbyContainers = new();
    private readonly Dictionary<TContainer, SubscriptionEntry> _subscriptions = new();
    private readonly HashSet<TContainer> _queuedInventoryUpdates = new();
    private readonly Dictionary<TInventory, AmmoInventorySnapshot> _inventorySnapshots = new();
    private readonly List<TContainer> _pruneBuffer = new();
    private readonly List<TContainer> _queueBuffer = new();

    public bool CanTriggerChangeUpdate { get; set; } = true;
    public bool HasPendingPartialUpdate { get; private set; }
    public int SolidAmmo { get; private set; }
    public int ExplosiveAmmo { get; private set; }

    public int TrackedContainerCount => _nearbyContainers.Count;
    public int ActiveSubscriptionCount => _subscriptions.Count;
    public int QueuedUpdateCount => _queuedInventoryUpdates.Count;
    public int SnapshotCount => _inventorySnapshots.Count;

    public IReadOnlyCollection<TContainer> NearbyContainers => _nearbyContainers;
    public HashSet<TContainer> QueuedInventoryUpdates => _queuedInventoryUpdates;

    public void SetAmmo(int solidAmmo, int explosiveAmmo)
    {
      SolidAmmo = Math.Max(0, solidAmmo);
      ExplosiveAmmo = Math.Max(0, explosiveAmmo);
    }

    public void SetAmmoByVariant(CannonballVariant variant, int amount)
    {
      if (variant == CannonballVariant.Solid)
      {
        SolidAmmo = amount;
      }
      else if (variant == CannonballVariant.Explosive)
      {
        ExplosiveAmmo = amount;
      }
    }

    public int GetAmmoByVariant(CannonballVariant variant)
    {
      return variant == CannonballVariant.Solid ? SolidAmmo : ExplosiveAmmo;
    }

    /// <summary>
    /// Evaluates whether a container should be tracked by an <see cref="AmmoController"/>.
    /// </summary>
    public static bool ShouldTrackContainer(
      bool isContainerTrackable,
      bool isActiveAndEnabled,
      bool hasInventory,
      bool isPiecesController,
      bool isContainerOnVehiclePieces,
      float distance,
      float maxSearchRadius)
    {
      if (!isContainerTrackable || !isActiveAndEnabled || !hasInventory)
      {
        return false;
      }

      if (isPiecesController)
      {
        return isContainerOnVehiclePieces;
      }

      return distance <= maxSearchRadius;
    }

    /// <summary>
    /// Tracks a container and registers a stored <see cref="Action"/> handler on its inventory
    /// so it can be deterministically unsubscribed later.
    /// </summary>
    public bool TrySubscribeContainer(
      TContainer? container,
      TInventory? inventory,
      Action<TInventory, Action> subscribeInventory,
      Action<TContainer> onContainerChanged)
    {
      if (container == null || inventory == null)
      {
        return false;
      }

      if (!_nearbyContainers.Add(container))
      {
        return false;
      }

      Action handler = () => onContainerChanged(container);
      _subscriptions[container] = new SubscriptionEntry(inventory, handler);
      subscribeInventory(inventory, handler);
      return true;
    }

    /// <summary>
    /// Unsubscribes a single container's inventory change handler, removes all tracked state for it,
    /// and subtracts its last snapshotted ammo contribution from the cached totals.
    /// Safe to call even if the container's Unity object has already been destroyed.
    /// </summary>
    public bool UnsubscribeContainer(
      TContainer? container,
      Action<TInventory, Action> unsubscribeInventory)
    {
      if (container == null)
      {
        return false;
      }

      var removed = _nearbyContainers.Remove(container);
      _queuedInventoryUpdates.Remove(container);

      if (_subscriptions.TryGetValue(container, out var entry))
      {
        _subscriptions.Remove(container);
        if (_inventorySnapshots.TryGetValue(entry.Inventory, out var snapshot))
        {
          _inventorySnapshots.Remove(entry.Inventory);
          SolidAmmo = Math.Max(0, SolidAmmo - snapshot.solidAmmo);
          ExplosiveAmmo = Math.Max(0, ExplosiveAmmo - snapshot.explosiveAmmo);
        }
        unsubscribeInventory(entry.Inventory, entry.Handler);
        return true;
      }

      return removed;
    }

    /// <summary>
    /// Prunes any tracked containers that are no longer valid (destroyed, disabled, untrackable, or out of range)
    /// and unsubscribes their stored inventory change handlers.
    /// </summary>
    public int PruneInvalidContainers(
      Func<TContainer, bool> isContainerValid,
      Action<TInventory, Action> unsubscribeInventory)
    {
      _pruneBuffer.Clear();

      foreach (var container in _nearbyContainers)
      {
        if (!isContainerValid(container))
        {
          _pruneBuffer.Add(container);
        }
      }

      var pruned = 0;
      for (var i = 0; i < _pruneBuffer.Count; i++)
      {
        if (UnsubscribeContainer(_pruneBuffer[i], unsubscribeInventory))
        {
          pruned++;
        }
      }

      _pruneBuffer.Clear();
      return pruned;
    }

    /// <summary>
    /// Unsubscribes all tracked container inventory change handlers and clears all state.
    /// Idempotent and safe to call from both OnDisable and OnDestroy.
    /// </summary>
    public void UnsubscribeAll(
      Action<TInventory, Action> unsubscribeInventory,
      Action? cancelPendingInvoke = null)
    {
      if (_subscriptions.Count > 0)
      {
        foreach (var entry in _subscriptions.Values)
        {
          unsubscribeInventory(entry.Inventory, entry.Handler);
        }

        _subscriptions.Clear();
      }

      _nearbyContainers.Clear();
      _queuedInventoryUpdates.Clear();
      _inventorySnapshots.Clear();

      if (HasPendingPartialUpdate)
      {
        HasPendingPartialUpdate = false;
        cancelPendingInvoke?.Invoke();
      }
    }

    /// <summary>
    /// Handles an inventory change callback defensively, guarding against destroyed or disabled
    /// controllers/containers and debouncing partial ammo recalculations.
    /// </summary>
    public bool HandleContainerChanged(
      TContainer? container,
      bool isControllerAliveAndEnabled,
      bool isContainerAliveAndEnabled,
      bool isActiveInHierarchy,
      Action cancelPendingInvoke,
      Action schedulePendingInvoke)
    {
      if (!isControllerAliveAndEnabled || !CanTriggerChangeUpdate)
      {
        return false;
      }

      if (container == null || !isContainerAliveAndEnabled)
      {
        return false;
      }

      _queuedInventoryUpdates.Add(container);

      if (HasPendingPartialUpdate)
      {
        cancelPendingInvoke();
        HasPendingPartialUpdate = false;
      }

      if (isActiveInHierarchy)
      {
        schedulePendingInvoke();
        HasPendingPartialUpdate = true;
      }

      return true;
    }

    /// <summary>
    /// Applies queued incremental inventory diffs to the cached ammo totals.
    /// </summary>
    public void ProcessPartialUpdates(
      Func<TContainer, bool> isContainerValid,
      Func<TContainer, TInventory?> getInventory,
      Func<TInventory, int> countSolid,
      Func<TInventory, int> countExplosive)
    {
      HasPendingPartialUpdate = false;

      if (_queuedInventoryUpdates.Count == 0)
      {
        return;
      }

      _queueBuffer.Clear();
      foreach (var item in _queuedInventoryUpdates)
      {
        _queueBuffer.Add(item);
      }
      _queuedInventoryUpdates.Clear();

      var solid = SolidAmmo;
      var explosive = ExplosiveAmmo;

      for (var i = 0; i < _queueBuffer.Count; i++)
      {
        UpdateAvailableFromInventory(
          _queueBuffer[i],
          ref solid,
          ref explosive,
          isDiffUpdate: true,
          isContainerValid,
          getInventory,
          countSolid,
          countExplosive);
      }

      _queueBuffer.Clear();
      SolidAmmo = Math.Max(0, solid);
      ExplosiveAmmo = Math.Max(0, explosive);
    }

    /// <summary>
    /// Performs an authoritative full recount across all tracked containers and rebuilds snapshots.
    /// </summary>
    public void RecountAllContainers(
      Func<TContainer, bool> isContainerValid,
      Func<TContainer, TInventory?> getInventory,
      Func<TInventory, int> countSolid,
      Func<TInventory, int> countExplosive)
    {
      _inventorySnapshots.Clear();

      var currentSolid = 0;
      var currentExplosive = 0;

      foreach (var container in _nearbyContainers)
      {
        UpdateAvailableFromInventory(
          container,
          ref currentSolid,
          ref currentExplosive,
          isDiffUpdate: false,
          isContainerValid,
          getInventory,
          countSolid,
          countExplosive);
      }

      SolidAmmo = Math.Max(0, currentSolid);
      ExplosiveAmmo = Math.Max(0, currentExplosive);
    }

    /// <summary>
    /// Removes requested solid/explosive ammo across tracked containers, then performs
    /// an authoritative recount to keep cached totals and snapshots synchronized.
    /// </summary>
    public void ConsumeAmmoFromContainers(
      int ammoToRemoveSolid,
      int ammoToRemoveExplosive,
      Func<TContainer, bool> isContainerValid,
      Func<TContainer, TInventory?> getInventory,
      Func<TInventory, int> countSolid,
      Func<TInventory, int> countExplosive,
      Func<TInventory, int, int> removeSolidReturningRemainder,
      Func<TInventory, int, int> removeExplosiveReturningRemainder,
      out int remainingSolidToRemove,
      out int remainingExplosiveToRemove)
    {
      remainingSolidToRemove = Math.Max(0, ammoToRemoveSolid);
      remainingExplosiveToRemove = Math.Max(0, ammoToRemoveExplosive);

      if (remainingSolidToRemove > 0 || remainingExplosiveToRemove > 0)
      {
        foreach (var container in _nearbyContainers)
        {
          if (!isContainerValid(container)) continue;

          var inventory = getInventory(container);
          if (inventory == null) continue;

          if (remainingSolidToRemove > 0)
          {
            var localSolid = countSolid(inventory);
            if (localSolid > 0)
            {
              var requested = Math.Min(remainingSolidToRemove, localSolid);
              var remainder = removeSolidReturningRemainder(inventory, requested);
              var actuallyRemoved = Math.Max(0, requested - remainder);
              remainingSolidToRemove -= actuallyRemoved;
            }
          }

          if (remainingExplosiveToRemove > 0)
          {
            var localExplosive = countExplosive(inventory);
            if (localExplosive > 0)
            {
              var requested = Math.Min(remainingExplosiveToRemove, localExplosive);
              var remainder = removeExplosiveReturningRemainder(inventory, requested);
              var actuallyRemoved = Math.Max(0, requested - remainder);
              remainingExplosiveToRemove -= actuallyRemoved;
            }
          }

          if (remainingSolidToRemove <= 0 && remainingExplosiveToRemove <= 0)
          {
            break;
          }
        }
      }

      RecountAllContainers(isContainerValid, getInventory, countSolid, countExplosive);
    }

    private void UpdateAvailableFromInventory(
      TContainer? container,
      ref int currentSolidAmmo,
      ref int currentExplosiveAmmo,
      bool isDiffUpdate,
      Func<TContainer, bool> isContainerValid,
      Func<TContainer, TInventory?> getInventory,
      Func<TInventory, int> countSolid,
      Func<TInventory, int> countExplosive)
    {
      if (container == null || !isContainerValid(container))
      {
        return;
      }

      var inventory = getInventory(container);
      if (inventory == null)
      {
        return;
      }

      var localSolidAmmo = countSolid(inventory);
      var localExplosiveAmmo = countExplosive(inventory);

      if (isDiffUpdate &&
          _inventorySnapshots.TryGetValue(inventory, out var snapshotData))
      {
        currentSolidAmmo -= snapshotData.solidAmmo;
        currentExplosiveAmmo -= snapshotData.explosiveAmmo;
      }

      currentSolidAmmo += localSolidAmmo;
      currentExplosiveAmmo += localExplosiveAmmo;

      _inventorySnapshots[inventory] = new AmmoInventorySnapshot
      {
        explosiveAmmo = localExplosiveAmmo,
        solidAmmo = localSolidAmmo
      };
    }
  }
}
