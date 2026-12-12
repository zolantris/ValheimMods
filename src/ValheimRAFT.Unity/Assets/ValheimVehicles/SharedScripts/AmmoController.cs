using Zolantris.Shared;

#region

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
#if VALHEIM
using ValheimVehicles.Components;
#endif

#endregion

#if VALHEIM
using System.Linq;
using ValheimVehicles.Controllers;
using ValheimVehicles.ModSupport;
#endif
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// ContainerAmmoController is meant to be run with TargetController
  /// </summary>
  [RequireComponent(typeof(TargetController))]
  public class AmmoController : MonoBehaviour
  {
    private static readonly HashSet<AmmoController> Instances = new();
    private CoroutineHandle _containerFindRoutine = null!;
    private CoroutineHandle _ammoUpdateRoutine = null!;
    public static bool HasUnlimitedAmmo = false;

    [Header("Distances")]
    public static float MaxContainerDistance = 50f;
    public static float MaxContainerSearchRadius => MaxContainerDistance / 2f;

    [Header("Ammo")]
    [Tooltip("Amount of ammo in a TargetController area")]
    [SerializeField] private int _explosiveAmmo;
    [SerializeField] private int _solidAmmo;
    [SerializeField] public bool IsHandheld;
    [SerializeField] private bool _canTriggerChangeUpdate = true;

#if VALHEIM
    private AmmoControllerCore<Container, Inventory>? _core;
    private AmmoControllerCore<Container, Inventory> Core => _core ??= new AmmoControllerCore<Container, Inventory>();
    public HashSet<Container> _queuedInventoryUpdates => Core.QueuedInventoryUpdates;
#endif
    public struct AmmoInventoryData
    {
      public int explosiveAmmo;
      public int solidAmmo;
    }

    public int SolidAmmo => _solidAmmo;
    public int ExplosiveAmmo => _explosiveAmmo;

    public bool IsPiecesController;

    public void SetAmmoByVariant(CannonballVariant variant, int amount)
    {
      if (variant == CannonballVariant.Solid)
      {
        _solidAmmo = amount;
      }
      if (variant == CannonballVariant.Explosive)
      {
        _explosiveAmmo = amount;
      }
#if VALHEIM
      Core.SetAmmoByVariant(variant, amount);
#endif
    }

    public static int UpdateConsumedAmmo(CannonballVariant variant, int requestAmount, ref int ammoSolidUsage, ref int ammoExplosiveUsage, int totalSolid, int totalExplosive)
    {
      var delta = 0;
      if (variant == CannonballVariant.Solid)
      {
        var remaining = totalSolid - ammoSolidUsage;
        delta = Mathf.Max(0, Mathf.Min(requestAmount, remaining));
        ammoSolidUsage += delta;
        return delta;
      }
      if (variant == CannonballVariant.Explosive)
      {
        var remaining = totalExplosive - ammoExplosiveUsage;
        delta = Mathf.Max(0, Mathf.Min(requestAmount, remaining));
        ammoExplosiveUsage += delta;
        return delta;
      }

      LoggerProvider.LogWarning($"Unexpected variant {variant}. Could not subtract ammo.");
      return delta;
    }

    [ExcludeFromCodeCoverage]
    private void Awake()
    {
      IsPiecesController = PrefabNames.IsVehiclePiecesContainer(transform.root.name);
      IsHandheld = transform.name.Contains("handheld");
      InitCoroutines();
    }

    [ExcludeFromCodeCoverage]
    private void InitCoroutines()
    {
      _ammoUpdateRoutine ??= new CoroutineHandle(this);
      _containerFindRoutine ??= new CoroutineHandle(this);
    }

    [ExcludeFromCodeCoverage]
    private void OnTransformParentChanged()
    {
      IsPiecesController = PrefabNames.IsVehiclePiecesContainer(transform.root.name);
    }

    [ExcludeFromCodeCoverage]
    private void OnEnable()
    {
      // bail on handheld.
      if (IsHandheld) return;
      Instances.Add(this);
      InitCoroutines();

#if VALHEIM
      ValheimContainerTracker.OnContainerAddSubscriptions += TryAddNearbyContainer;
      ValheimContainerTracker.OnContainerRemoveSubscriptions += RemoveNearbyContainer;
#endif
    }

    [ExcludeFromCodeCoverage]
    private void OnDisable()
    {
      Instances.Remove(this);
#if VALHEIM
      ValheimContainerTracker.OnContainerAddSubscriptions -= TryAddNearbyContainer;
      ValheimContainerTracker.OnContainerRemoveSubscriptions -= RemoveNearbyContainer;
      UnsubscribeAllContainers();
#endif
    }

    [ExcludeFromCodeCoverage]
    private void OnDestroy()
    {
      Instances.Remove(this);
#if VALHEIM
      ValheimContainerTracker.OnContainerAddSubscriptions -= TryAddNearbyContainer;
      ValheimContainerTracker.OnContainerRemoveSubscriptions -= RemoveNearbyContainer;
      UnsubscribeAllContainers();
#endif
    }

    [ExcludeFromCodeCoverage]
    private void Start()
    {
      StartNearbyContainers();

      InvokeRepeating(nameof(StartNearbyContainers), 5f, 15f);
    }

    /// <summary>
    /// To be called when placing a Container piece nearby active cannon areas.
    /// </summary>
    /// <param name="position"></param>
    [ExcludeFromCodeCoverage]
    private static void ForceUpdateAllNearbyInstances(Vector3 position)
    {
      Instances.RemoveWhere(x => x == null);
      foreach (var containerAmmoController in Instances)
      {
        if (containerAmmoController == null) continue;
        var distance = Vector3.Distance(containerAmmoController.transform.position, position);
        // Only trigger an update on containers if nearby.
        if (distance > MaxContainerDistance)
        {
          continue;
        }
        containerAmmoController.StartNearbyContainers();
      }
    }

    [ExcludeFromCodeCoverage]
    public void StartNearbyContainers()
    {
      if (IsHandheld)
      {
        _ammoUpdateRoutine.Start(UpdateAvailableAmmoTypes());
        return;
      }
      if (_containerFindRoutine.IsRunning)
      {
        return;
      }
      _containerFindRoutine.Start(UpdateNearbyContainers());
    }

#if VALHEIM
    [ExcludeFromCodeCoverage]
    private static void SubscribeInventory(Inventory inventory, Action handler)
    {
      if (inventory != null)
      {
        inventory.m_onChanged += handler;
      }
    }

    [ExcludeFromCodeCoverage]
    private static void UnsubscribeInventory(Inventory inventory, Action handler)
    {
      if (inventory != null)
      {
        inventory.m_onChanged -= handler;
      }
    }

    [ExcludeFromCodeCoverage]
    private static bool IsContainerActiveAndTrackable(Container container)
    {
      return container != null &&
             container.isActiveAndEnabled &&
             ValheimContainerTracker.IsTrackableContainer(container);
    }

    [ExcludeFromCodeCoverage]
    private bool IsContainerStillValidForTracking(Container container)
    {
      if (!IsContainerActiveAndTrackable(container)) return false;
      var inventory = container.m_inventory ?? container.GetInventory();
      var isOnVehicle = PrefabNames.IsVehiclePiecesContainer(container.transform.root.name);
      var distance = IsPiecesController
        ? 0f
        : Vector3.Distance(container.transform.position, transform.position);

      return AmmoControllerCore<Container, Inventory>.ShouldTrackContainer(
        isContainerTrackable: true,
        isActiveAndEnabled: true,
        hasInventory: inventory != null,
        isPiecesController: IsPiecesController,
        isContainerOnVehiclePieces: isOnVehicle,
        distance: distance,
        maxSearchRadius: MaxContainerSearchRadius);
    }

    [ExcludeFromCodeCoverage]
    private static Inventory? GetContainerInventory(Container container)
    {
      return container != null ? container.GetInventory() : null;
    }

    [ExcludeFromCodeCoverage]
    private static int CountSolidAmmo(Inventory inventory)
    {
      return inventory.CountItems(PrefabItemNameToken.CannonSolidAmmo);
    }

    [ExcludeFromCodeCoverage]
    private static int CountExplosiveAmmo(Inventory inventory)
    {
      return inventory.CountItems(PrefabItemNameToken.CannonExplosiveAmmo);
    }

    [ExcludeFromCodeCoverage]
    private static int RemoveSolidAmmo(Inventory inventory, int requested)
    {
      ValheimInventoryCompat.RemoveItemWithRemainder(
        inventory,
        PrefabItemNameToken.CannonSolidAmmo,
        requested,
        out var remainder);
      return remainder;
    }

    [ExcludeFromCodeCoverage]
    private static int RemoveExplosiveAmmo(Inventory inventory, int requested)
    {
      ValheimInventoryCompat.RemoveItemWithRemainder(
        inventory,
        PrefabItemNameToken.CannonExplosiveAmmo,
        requested,
        out var remainder);
      return remainder;
    }

    [ExcludeFromCodeCoverage]
    private void SyncAmmoFromCore()
    {
      _solidAmmo = Core.SolidAmmo;
      _explosiveAmmo = Core.ExplosiveAmmo;
    }

    [ExcludeFromCodeCoverage]
    public void TryAddNearbyContainer(Container container)
    {
      if (this == null || !isActiveAndEnabled) return;
      if (!IsContainerActiveAndTrackable(container)) return;

      var inventory = container.m_inventory ?? container.GetInventory();
      if (inventory == null) return;

      var isOnVehicle = PrefabNames.IsVehiclePiecesContainer(container.transform.root.name);
      var distance = IsPiecesController
        ? 0f
        : Vector3.Distance(container.transform.position, transform.position);

      if (!AmmoControllerCore<Container, Inventory>.ShouldTrackContainer(
            isContainerTrackable: true,
            isActiveAndEnabled: true,
            hasInventory: true,
            isPiecesController: IsPiecesController,
            isContainerOnVehiclePieces: isOnVehicle,
            distance: distance,
            maxSearchRadius: MaxContainerSearchRadius))
      {
        return;
      }

      Core.TrySubscribeContainer(
        container,
        inventory,
        SubscribeInventory,
        OnContainerChanged);
    }

    [ExcludeFromCodeCoverage]
    public void RemoveNearbyContainer(Container container)
    {
      if (_core == null || ReferenceEquals(container, null)) return;
      _core.UnsubscribeContainer(container, UnsubscribeInventory);
    }

    [ExcludeFromCodeCoverage]
    private void UnsubscribeAllContainers()
    {
      if (_core == null) return;
      _core.UnsubscribeAll(
        UnsubscribeInventory,
        () =>
        {
          if (this != null)
          {
            CancelInvoke(nameof(UpdatePartialRemainingAmmo));
          }
        });
    }
#endif

    public static CannonballVariant GetAmmoVariantFromToken(string tokenId)
    {
      if (tokenId == PrefabItemNameToken.CannonSolidAmmo)
      {
        return CannonballVariant.Solid;
      }
      if (tokenId == PrefabItemNameToken.CannonExplosiveAmmo)
      {
        return CannonballVariant.Explosive;
      }

      LoggerProvider.LogWarning($"Unexpected token {tokenId}");
      return CannonballVariant.Solid;
    }

    [ExcludeFromCodeCoverage]
    private IEnumerator UpdateNearbyContainers()
    {
#if VALHEIM
      yield return new WaitForFixedUpdate();
      if (this == null || !isActiveAndEnabled) yield break;

      Core.PruneInvalidContainers(IsContainerStillValidForTracking, UnsubscribeInventory);

      // copy it in case modification can happen.
      var containersCopy = ValheimContainerTracker.ActiveContainers.ToList();

      var pieceController = VehiclePiecesController.GetVehiclePiecesController(gameObject);

      if (pieceController != null)
      {
        var containersOnShip = pieceController.GetComponentsInChildren<Container>();
        if (containersOnShip != null)
        {
          foreach (var container in containersOnShip)
          {
            TryAddNearbyContainer(container);
          }
        }
      }
      else
      {
        foreach (var container in containersCopy)
        {
          TryAddNearbyContainer(container);
        }
      }
#endif
      yield return null;
      yield return UpdateAvailableAmmoTypes();
    }

#if VALHEIM
    [ExcludeFromCodeCoverage]
    private void UpdatePartialRemainingAmmo()
    {
      if (this == null || !isActiveAndEnabled) return;

      Core.ProcessPartialUpdates(
        IsContainerActiveAndTrackable,
        GetContainerInventory,
        CountSolidAmmo,
        CountExplosiveAmmo);

      SyncAmmoFromCore();
    }
#endif

    [ExcludeFromCodeCoverage]
    private IEnumerator UpdateAvailableAmmoTypes()
    {
      if (HasUnlimitedAmmo)
      {
        _explosiveAmmo = 999;
        _solidAmmo = 999;
        yield break;
      }

#if VALHEIM
      if (!IsHandheld)
      {
        Core.RecountAllContainers(
          IsContainerActiveAndTrackable,
          GetContainerInventory,
          CountSolidAmmo,
          CountExplosiveAmmo);

        SyncAmmoFromCore();
      }
      else
      {
        var player = GetComponentInParent<Player>();

        if (player == null ||
            player.IsDead() ||
            player.IsTeleporting())
        {
          yield break;
        }

        var inventory = player.GetInventory();
        if (inventory == null)
        {
          yield break;
        }

        var currentSolidAmmo = CountSolidAmmo(inventory);
        var currentExplosiveAmmo = CountExplosiveAmmo(inventory);

        Core.SetAmmo(currentSolidAmmo, currentExplosiveAmmo);
        SyncAmmoFromCore();
      }
#endif

      yield return null;
    }

    private void RemoveAndUpdateAmmoTypes(
      int ammoToRemoveSolid,
      int ammoToRemoveExplosive)
    {
      if (HasUnlimitedAmmo)
      {
        _explosiveAmmo = 999;
        _solidAmmo = 999;
        return;
      }

      if (ammoToRemoveExplosive <= 0 &&
          ammoToRemoveSolid <= 0)
      {
        return;
      }

#if VALHEIM
      RemoveAndUpdateAmmoTypesValheim(ammoToRemoveSolid, ammoToRemoveExplosive);
#endif
    }

#if VALHEIM
    [ExcludeFromCodeCoverage]
    private void RemoveAndUpdateAmmoTypesValheim(
      int ammoToRemoveSolid,
      int ammoToRemoveExplosive)
    {
      int remainingSolidToRemove;
      int remainingExplosiveToRemove;

      if (!IsHandheld)
      {
        Core.ConsumeAmmoFromContainers(
          ammoToRemoveSolid,
          ammoToRemoveExplosive,
          IsContainerActiveAndTrackable,
          GetContainerInventory,
          CountSolidAmmo,
          CountExplosiveAmmo,
          RemoveSolidAmmo,
          RemoveExplosiveAmmo,
          out remainingSolidToRemove,
          out remainingExplosiveToRemove);

        SyncAmmoFromCore();
      }
      else
      {
        remainingSolidToRemove = ammoToRemoveSolid;
        remainingExplosiveToRemove = ammoToRemoveExplosive;

        var player = GetComponentInParent<Player>();

        if (player == null ||
            player.IsDead() ||
            player.IsTeleporting())
        {
          return;
        }

        var inventory = player.GetInventory();
        if (inventory == null)
        {
          return;
        }

        if (remainingSolidToRemove > 0)
        {
          var localSolidAmmo = CountSolidAmmo(inventory);
          if (localSolidAmmo > 0)
          {
            var requestedRemoval = Math.Min(remainingSolidToRemove, localSolidAmmo);
            var remainder = RemoveSolidAmmo(inventory, requestedRemoval);
            var actuallyRemoved = Math.Max(0, requestedRemoval - remainder);
            remainingSolidToRemove -= actuallyRemoved;
          }
        }

        if (remainingExplosiveToRemove > 0)
        {
          var localExplosiveAmmo = CountExplosiveAmmo(inventory);
          if (localExplosiveAmmo > 0)
          {
            var requestedRemoval = Math.Min(remainingExplosiveToRemove, localExplosiveAmmo);
            var remainder = RemoveExplosiveAmmo(inventory, requestedRemoval);
            var actuallyRemoved = Math.Max(0, requestedRemoval - remainder);
            remainingExplosiveToRemove -= actuallyRemoved;
          }
        }

        var currentSolidAmmo = CountSolidAmmo(inventory);
        var currentExplosiveAmmo = CountExplosiveAmmo(inventory);
        Core.SetAmmo(currentSolidAmmo, currentExplosiveAmmo);
        SyncAmmoFromCore();
      }

      if (remainingSolidToRemove > 0)
      {
        LoggerProvider.LogWarning(
          $"Could not remove {remainingSolidToRemove} of " +
          $"{ammoToRemoveSolid} requested solid ammo.");
      }

      if (remainingExplosiveToRemove > 0)
      {
        LoggerProvider.LogWarning(
          $"Could not remove {remainingExplosiveToRemove} of " +
          $"{ammoToRemoveExplosive} requested explosive ammo.");
      }
    }
#endif

    public int GetAmmoAmountFromCannonballVariant(CannonballVariant variant)
    {
      return variant == CannonballVariant.Solid ? _solidAmmo : _explosiveAmmo;
    }

    public void OnAmmoChangedFromVariant(CannonballVariant variant, int delta)
    {
      switch (variant)
      {
        case CannonballVariant.Solid:
          RemoveAndUpdateAmmoTypes(delta, 0);
          break;
        case CannonballVariant.Explosive:
          RemoveAndUpdateAmmoTypes(0, delta);
          break;
      }
    }

    /// <summary>
    /// To be called by TargetController or after the player fires with HandheldCannon.
    /// </summary>
    public void OnAmmoChanged(int ammoToRemoveSolid, int ammoToRemoveExplosive)
    {
      // guards against self triggering of OnContainerChanged when RemoveItem is called.
      _canTriggerChangeUpdate = false;
#if VALHEIM
      Core.CanTriggerChangeUpdate = false;
#endif
      try
      {
        RemoveAndUpdateAmmoTypes(ammoToRemoveSolid, ammoToRemoveExplosive);
      }
      finally
      {
        _canTriggerChangeUpdate = true;
#if VALHEIM
        Core.CanTriggerChangeUpdate = true;
#endif
      }
    }

#if VALHEIM
    /// <summary>
    /// To be called whenever a container that we watch updates.
    /// </summary>
    [ExcludeFromCodeCoverage]
    private void OnContainerChanged(Container container)
    {
      // Guard against Unity fake-null (destroyed AmmoController) before accessing
      // isActiveAndEnabled or gameObject to prevent NREs inside Inventory.Changed().
      if (this == null || !isActiveAndEnabled) return;
      if (container == null || !container.isActiveAndEnabled) return;

      Core.HandleContainerChanged(
        container,
        isControllerAliveAndEnabled: true,
        isContainerAliveAndEnabled: true,
        isActiveInHierarchy: gameObject != null && gameObject.activeInHierarchy,
        cancelPendingInvoke: () => CancelInvoke(nameof(UpdatePartialRemainingAmmo)),
        schedulePendingInvoke: () => Invoke(nameof(UpdatePartialRemainingAmmo), 5f));
    }
#endif
  }
}
