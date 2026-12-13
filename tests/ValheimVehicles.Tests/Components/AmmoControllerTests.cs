using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using NUnit.Framework;
using ValheimVehicles.ModSupport;
using ValheimVehicles.SharedScripts;
using Zolantris.Shared;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class AmmoControllerTests
{
  private sealed class FakeInventory
  {
    public int SolidCount;
    public int ExplosiveCount;
    public Action? OnChanged;

    public void TriggerChanged()
    {
      OnChanged?.Invoke();
    }

    public int RemoveSolid(int requested)
    {
      var removed = Math.Min(SolidCount, requested);
      SolidCount -= removed;
      TriggerChanged();
      return requested - removed;
    }

    public int RemoveExplosive(int requested)
    {
      var removed = Math.Min(ExplosiveCount, requested);
      ExplosiveCount -= removed;
      TriggerChanged();
      return requested - removed;
    }
  }

  private sealed class FakeContainer
  {
    public bool IsValid = true;
    public FakeInventory? Inventory = new();
  }

  private bool _originalUnlimitedAmmo;
  private float _originalMaxContainerDistance;
  private Action<LogLevel, string>? _previousLogSink;

  [SetUp]
  public void SetUp()
  {
    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _originalUnlimitedAmmo = AmmoController.HasUnlimitedAmmo;
    _originalMaxContainerDistance = AmmoController.MaxContainerDistance;
    AmmoController.HasUnlimitedAmmo = false;
    AmmoController.MaxContainerDistance = 50f;
  }

  [TearDown]
  public void TearDown()
  {
    LoggerProvider.FallbackLogSink = _previousLogSink;
    AmmoController.HasUnlimitedAmmo = _originalUnlimitedAmmo;
    AmmoController.MaxContainerDistance = _originalMaxContainerDistance;
  }

  private static void Subscribe(FakeInventory inv, Action handler) => inv.OnChanged += handler;
  private static void Unsubscribe(FakeInventory inv, Action handler) => inv.OnChanged -= handler;

  [Test]
  public void Issue365_UnsubscribeAll_DetachesInventoryOnChanged_SoRemovedControllerNeverThrows()
  {
    var core = new AmmoControllerCore<FakeContainer, FakeInventory>();
    var container = new FakeContainer { Inventory = new FakeInventory { SolidCount = 10 } };

    var callbackCount = 0;
    var controllerDestroyed = false;

    void OnChangedCallback(FakeContainer c)
    {
      if (controllerDestroyed)
      {
        throw new NullReferenceException("Simulated Unity isActiveAndEnabled NRE on destroyed AmmoController");
      }
      callbackCount++;
    }

    var added = core.TrySubscribeContainer(container, container.Inventory, Subscribe, OnChangedCallback);
    Assert.That(added, Is.True);
    Assert.That(core.TrackedContainerCount, Is.EqualTo(1));
    Assert.That(core.ActiveSubscriptionCount, Is.EqualTo(1));

    // While alive, inventory change fires the callback.
    container.Inventory!.TriggerChanged();
    Assert.That(callbackCount, Is.EqualTo(1));

    // Simulate AmmoController.OnDisable() / OnDestroy() when TargetController is removed.
    var cancelCount = 0;
    core.HandleContainerChanged(container, true, true, true, () => cancelCount++, () => { });
    Assert.That(core.HasPendingPartialUpdate, Is.True);

    core.UnsubscribeAll(Unsubscribe, () => cancelCount++);
    controllerDestroyed = true;

    Assert.That(core.TrackedContainerCount, Is.EqualTo(0));
    Assert.That(core.ActiveSubscriptionCount, Is.EqualTo(0));
    Assert.That(core.QueuedUpdateCount, Is.EqualTo(0));
    Assert.That(core.SnapshotCount, Is.EqualTo(0));
    Assert.That(core.HasPendingPartialUpdate, Is.False);
    Assert.That(cancelCount, Is.EqualTo(1));

    // Subsequent Inventory.Changed() (e.g. MoveItemToThis / MoveAll on a backpack proxy or surviving chest)
    // must NOT invoke the destroyed controller or throw.
    Assert.DoesNotThrow(() => container.Inventory.TriggerChanged());
    Assert.That(callbackCount, Is.EqualTo(1));

    // Calling UnsubscribeAll a second time (e.g. OnDisable followed by OnDestroy) is idempotent.
    Assert.DoesNotThrow(() => core.UnsubscribeAll(Unsubscribe, () => cancelCount++));
    Assert.That(cancelCount, Is.EqualTo(1));
  }

  [Test]
  public void Issue365_HandleContainerChanged_WhenControllerDestroyedOrDisabled_ReturnsFalseWithoutSideEffects()
  {
    var core = new AmmoControllerCore<FakeContainer, FakeInventory>();
    var container = new FakeContainer();
    var cancelCalls = 0;
    var scheduleCalls = 0;

    // Destroyed / disabled controller
    var handled = core.HandleContainerChanged(
      container,
      isControllerAliveAndEnabled: false,
      isContainerAliveAndEnabled: true,
      isActiveInHierarchy: true,
      cancelPendingInvoke: () => cancelCalls++,
      schedulePendingInvoke: () => scheduleCalls++);

    Assert.That(handled, Is.False);
    Assert.That(core.QueuedUpdateCount, Is.EqualTo(0));
    Assert.That(cancelCalls, Is.EqualTo(0));
    Assert.That(scheduleCalls, Is.EqualTo(0));

    // Destroyed / null container
    Assert.That(core.HandleContainerChanged(null, true, true, true, () => cancelCalls++, () => scheduleCalls++), Is.False);
    Assert.That(core.HandleContainerChanged(container, true, false, true, () => cancelCalls++, () => scheduleCalls++), Is.False);

    // Self-trigger suppressed while firing ammo
    core.CanTriggerChangeUpdate = false;
    Assert.That(core.HandleContainerChanged(container, true, true, true, () => cancelCalls++, () => scheduleCalls++), Is.False);
    Assert.That(cancelCalls, Is.EqualTo(0));
    Assert.That(scheduleCalls, Is.EqualTo(0));
  }

  [Test]
  public void HandleContainerChanged_DebouncesAndRespectsActiveInHierarchy()
  {
    var core = new AmmoControllerCore<FakeContainer, FakeInventory>();
    var container = new FakeContainer();
    var cancelCalls = 0;
    var scheduleCalls = 0;

    // Inactive in hierarchy: queues update but does not schedule Invoke
    Assert.That(core.HandleContainerChanged(container, true, true, false, () => cancelCalls++, () => scheduleCalls++), Is.True);
    Assert.That(core.QueuedUpdateCount, Is.EqualTo(1));
    Assert.That(core.HasPendingPartialUpdate, Is.False);
    Assert.That(scheduleCalls, Is.EqualTo(0));

    // First active change schedules Invoke
    Assert.That(core.HandleContainerChanged(container, true, true, true, () => cancelCalls++, () => scheduleCalls++), Is.True);
    Assert.That(core.HasPendingPartialUpdate, Is.True);
    Assert.That(cancelCalls, Is.EqualTo(0));
    Assert.That(scheduleCalls, Is.EqualTo(1));

    // Second active change cancels prior Invoke and reschedules
    Assert.That(core.HandleContainerChanged(container, true, true, true, () => cancelCalls++, () => scheduleCalls++), Is.True);
    Assert.That(core.HasPendingPartialUpdate, Is.True);
    Assert.That(cancelCalls, Is.EqualTo(1));
    Assert.That(scheduleCalls, Is.EqualTo(2));
  }

  [Test]
  public void TrySubscribeContainer_RejectsNullAndDuplicates_AndUnsubscribeContainerCleansUp()
  {
    var core = new AmmoControllerCore<FakeContainer, FakeInventory>();
    var container = new FakeContainer();
    var callbackCount = 0;

    Assert.That(core.TrySubscribeContainer(null, container.Inventory, Subscribe, _ => callbackCount++), Is.False);
    Assert.That(core.TrySubscribeContainer(container, null, Subscribe, _ => callbackCount++), Is.False);

    Assert.That(core.TrySubscribeContainer(container, container.Inventory, Subscribe, _ => callbackCount++), Is.True);
    // Duplicate subscription is ignored
    Assert.That(core.TrySubscribeContainer(container, container.Inventory, Subscribe, _ => callbackCount++), Is.False);

    container.Inventory!.TriggerChanged();
    Assert.That(callbackCount, Is.EqualTo(1));

    // Unsubscribe null returns false
    Assert.That(core.UnsubscribeContainer(null, Unsubscribe), Is.False);

    // Unsubscribe unknown container returns false
    Assert.That(core.UnsubscribeContainer(new FakeContainer(), Unsubscribe), Is.False);

    // Unsubscribe tracked container detaches delegate
    Assert.That(core.UnsubscribeContainer(container, Unsubscribe), Is.True);
    Assert.That(core.TrackedContainerCount, Is.EqualTo(0));
    Assert.That(core.ActiveSubscriptionCount, Is.EqualTo(0));

    container.Inventory.TriggerChanged();
    Assert.That(callbackCount, Is.EqualTo(1));
  }

  [Test]
  public void PruneInvalidContainers_UnsubscribesStaleContainersAndKeepsValidOnes()
  {
    var core = new AmmoControllerCore<FakeContainer, FakeInventory>();
    var validContainer = new FakeContainer { IsValid = true };
    var destroyedContainer = new FakeContainer { IsValid = false };

    var validCallbacks = 0;
    var destroyedCallbacks = 0;

    core.TrySubscribeContainer(validContainer, validContainer.Inventory, Subscribe, _ => validCallbacks++);
    core.TrySubscribeContainer(destroyedContainer, destroyedContainer.Inventory, Subscribe, _ => destroyedCallbacks++);

    var pruned = core.PruneInvalidContainers(c => c.IsValid, Unsubscribe);

    Assert.That(pruned, Is.EqualTo(1));
    Assert.That(core.TrackedContainerCount, Is.EqualTo(1));
    Assert.That(core.ActiveSubscriptionCount, Is.EqualTo(1));
    Assert.That(core.NearbyContainers, Does.Contain(validContainer));

    destroyedContainer.Inventory!.TriggerChanged();
    validContainer.Inventory!.TriggerChanged();

    Assert.That(destroyedCallbacks, Is.EqualTo(0));
    Assert.That(validCallbacks, Is.EqualTo(1));
  }

  [TestCase(false, true, true, false, false, Description = "Null/destroyed container rejected")]
  [TestCase(true, false, true, false, false, Description = "Missing inventory rejected")]
  [TestCase(true, true, false, false, false, Description = "Non-networked proxy/ghost container (invalid ZNetView) rejected")]
  [TestCase(true, true, true, true, false, Description = "Player-attached proxy container (e.g. AB_BackpackProxy) rejected")]
  [TestCase(true, true, true, false, true, Description = "Valid networked world/vehicle container accepted")]
  public void ValheimContainerTracker_IsTrackableContainerState_FiltersProxyContainers(
    bool isContainerValid,
    bool hasInventory,
    bool hasValidZNetView,
    bool isUnderPlayer,
    bool expected)
  {
    var actual = ValheimContainerTracker.IsTrackableContainerState(
      isContainerValid,
      hasInventory,
      hasValidZNetView,
      isUnderPlayer);

    Assert.That(actual, Is.EqualTo(expected));
  }

  [TestCase(false, true, true, false, false, 5f, 25f, false, Description = "Untrackable proxy rejected")]
  [TestCase(true, false, true, false, false, 5f, 25f, false, Description = "Inactive container rejected")]
  [TestCase(true, true, false, false, false, 5f, 25f, false, Description = "Null inventory rejected")]
  [TestCase(true, true, true, true, false, 5f, 25f, false, Description = "Vehicle controller rejects non-vehicle chest")]
  [TestCase(true, true, true, true, true, 100f, 25f, true, Description = "Vehicle controller accepts vehicle chest regardless of distance")]
  [TestCase(true, true, true, false, false, 25f, 25f, true, Description = "World controller accepts chest at exact radius")]
  [TestCase(true, true, true, false, false, 25.01f, 25f, false, Description = "World controller rejects chest beyond radius")]
  public void ShouldTrackContainer_EnforcesTrackabilityVehicleOwnershipAndDistance(
    bool isContainerTrackable,
    bool isActiveAndEnabled,
    bool hasInventory,
    bool isPiecesController,
    bool isContainerOnVehiclePieces,
    float distance,
    float maxSearchRadius,
    bool expected)
  {
    var result = AmmoControllerCore<FakeContainer, FakeInventory>.ShouldTrackContainer(
      isContainerTrackable,
      isActiveAndEnabled,
      hasInventory,
      isPiecesController,
      isContainerOnVehiclePieces,
      distance,
      maxSearchRadius);

    Assert.That(result, Is.EqualTo(expected));
  }

  [Test]
  public void RecountAndPartialDiffUpdates_KeepAmmoCountsAndSnapshotsSynchronized()
  {
    var core = new AmmoControllerCore<FakeContainer, FakeInventory>();
    var chestA = new FakeContainer { Inventory = new FakeInventory { SolidCount = 10, ExplosiveCount = 4 } };
    var chestB = new FakeContainer { Inventory = new FakeInventory { SolidCount = 5, ExplosiveCount = 2 } };
    var nullInvChest = new FakeContainer { Inventory = null };
    var invalidChest = new FakeContainer { IsValid = false, Inventory = new FakeInventory { SolidCount = 99 } };

    core.TrySubscribeContainer(chestA, chestA.Inventory, Subscribe, _ => { });
    core.TrySubscribeContainer(chestB, chestB.Inventory, Subscribe, _ => { });
    core.TrySubscribeContainer(invalidChest, invalidChest.Inventory, Subscribe, _ => { });

    // Empty partial update queue is a clean no-op
    core.ProcessPartialUpdates(c => c.IsValid, c => c.Inventory, i => i.SolidCount, i => i.ExplosiveCount);

    // Full authoritative recount
    core.RecountAllContainers(c => c.IsValid, c => c.Inventory, i => i.SolidCount, i => i.ExplosiveCount);
    Assert.That(core.SolidAmmo, Is.EqualTo(15));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(6));
    Assert.That(core.SnapshotCount, Is.EqualTo(2));

    // Mutate chestA and apply diff update
    chestA.Inventory!.SolidCount = 3;
    chestA.Inventory.ExplosiveCount = 9;
    core.HandleContainerChanged(chestA, true, true, true, () => { }, () => { });
    core.HandleContainerChanged(nullInvChest, true, true, true, () => { }, () => { });

    core.ProcessPartialUpdates(c => c.IsValid, c => c.Inventory, i => i.SolidCount, i => i.ExplosiveCount);
    Assert.That(core.HasPendingPartialUpdate, Is.False);
    Assert.That(core.QueuedUpdateCount, Is.EqualTo(0));
    Assert.That(core.SolidAmmo, Is.EqualTo(8));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(11));

    // SetAmmo clamps negatives
    core.SetAmmo(-5, -1);
    Assert.That(core.SolidAmmo, Is.EqualTo(0));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(0));

    core.SetAmmoByVariant(CannonballVariant.Solid, 12);
    core.SetAmmoByVariant(CannonballVariant.Explosive, 7);
    Assert.That(core.GetAmmoByVariant(CannonballVariant.Solid), Is.EqualTo(12));
    Assert.That(core.GetAmmoByVariant(CannonballVariant.Explosive), Is.EqualTo(7));
  }

  [Test]
  public void ConsumeAmmoFromContainers_RemovesAcrossChestsAndRecountsAuthoritatively()
  {
    var core = new AmmoControllerCore<FakeContainer, FakeInventory>();
    var chestA = new FakeContainer { Inventory = new FakeInventory { SolidCount = 4, ExplosiveCount = 2 } };
    var chestB = new FakeContainer { Inventory = new FakeInventory { SolidCount = 6, ExplosiveCount = 5 } };
    var invalidChest = new FakeContainer { IsValid = false, Inventory = new FakeInventory { SolidCount = 10 } };
    var nullInvChest = new FakeContainer { Inventory = new FakeInventory { SolidCount = 1 } };

    core.TrySubscribeContainer(invalidChest, invalidChest.Inventory, Subscribe, _ => { });
    core.TrySubscribeContainer(nullInvChest, nullInvChest.Inventory, Subscribe, _ => { });
    core.TrySubscribeContainer(chestA, chestA.Inventory, Subscribe, _ => { });
    core.TrySubscribeContainer(chestB, chestB.Inventory, Subscribe, _ => { });

    // Simulate chest losing inventory reference later
    nullInvChest.Inventory = null;

    // Remove 7 solid (4 from A + 3 from B) and 3 explosive (2 from A + 1 from B)
    core.ConsumeAmmoFromContainers(
      ammoToRemoveSolid: 7,
      ammoToRemoveExplosive: 3,
      isContainerValid: c => c.IsValid,
      getInventory: c => c.Inventory,
      countSolid: i => i.SolidCount,
      countExplosive: i => i.ExplosiveCount,
      removeSolidReturningRemainder: (i, req) => i.RemoveSolid(req),
      removeExplosiveReturningRemainder: (i, req) => i.RemoveExplosive(req),
      out var remainingSolid,
      out var remainingExplosive);

    Assert.That(remainingSolid, Is.EqualTo(0));
    Assert.That(remainingExplosive, Is.EqualTo(0));
    Assert.That(chestA.Inventory!.SolidCount, Is.EqualTo(0));
    Assert.That(chestA.Inventory.ExplosiveCount, Is.EqualTo(0));
    Assert.That(chestB.Inventory!.SolidCount, Is.EqualTo(3));
    Assert.That(chestB.Inventory.ExplosiveCount, Is.EqualTo(4));
    Assert.That(core.SolidAmmo, Is.EqualTo(3));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(4));

    // Request more than available -> reports accurate remainder and recounts to 0
    core.ConsumeAmmoFromContainers(
      ammoToRemoveSolid: 10,
      ammoToRemoveExplosive: 10,
      isContainerValid: c => c.IsValid,
      getInventory: c => c.Inventory,
      countSolid: i => i.SolidCount,
      countExplosive: i => i.ExplosiveCount,
      removeSolidReturningRemainder: (i, req) => i.RemoveSolid(req),
      removeExplosiveReturningRemainder: (i, req) => i.RemoveExplosive(req),
      out remainingSolid,
      out remainingExplosive);

    Assert.That(remainingSolid, Is.EqualTo(7));
    Assert.That(remainingExplosive, Is.EqualTo(6));
    Assert.That(core.SolidAmmo, Is.EqualTo(0));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(0));
  }

  [Test]
  public void AmmoController_StaticAndPureHelpers_WorkAsExpected()
  {
    AmmoController.MaxContainerDistance = 60f;
    Assert.That(AmmoController.MaxContainerSearchRadius, Is.EqualTo(30f));

    // GetAmmoVariantFromToken
    Assert.That(
      AmmoController.GetAmmoVariantFromToken(PrefabItemNameToken.CannonSolidAmmo),
      Is.EqualTo(CannonballVariant.Solid));
    Assert.That(
      AmmoController.GetAmmoVariantFromToken(PrefabItemNameToken.CannonExplosiveAmmo),
      Is.EqualTo(CannonballVariant.Explosive));
    Assert.That(
      AmmoController.GetAmmoVariantFromToken("unknown_token"),
      Is.EqualTo(CannonballVariant.Solid));

    // UpdateConsumedAmmo
    var solidUsed = 0;
    var explosiveUsed = 0;
    Assert.That(
      AmmoController.UpdateConsumedAmmo(CannonballVariant.Solid, 3, ref solidUsed, ref explosiveUsed, 5, 4),
      Is.EqualTo(3));
    Assert.That(solidUsed, Is.EqualTo(3));

    Assert.That(
      AmmoController.UpdateConsumedAmmo(CannonballVariant.Solid, 5, ref solidUsed, ref explosiveUsed, 5, 4),
      Is.EqualTo(2));
    Assert.That(solidUsed, Is.EqualTo(5));

    Assert.That(
      AmmoController.UpdateConsumedAmmo(CannonballVariant.Explosive, 6, ref solidUsed, ref explosiveUsed, 5, 4),
      Is.EqualTo(4));
    Assert.That(explosiveUsed, Is.EqualTo(4));

    Assert.That(
      AmmoController.UpdateConsumedAmmo((CannonballVariant)99, 2, ref solidUsed, ref explosiveUsed, 5, 4),
      Is.EqualTo(0));
  }

  [Test]
  public void AmmoController_InstancePureMethods_TrackAmmoAndHandleUnlimitedMode()
  {
    var controller = (AmmoController)RuntimeHelpers.GetUninitializedObject(typeof(AmmoController));

    controller.SetAmmoByVariant(CannonballVariant.Solid, 14);
    controller.SetAmmoByVariant(CannonballVariant.Explosive, 9);

    Assert.That(controller.SolidAmmo, Is.EqualTo(14));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(9));
    Assert.That(controller.GetAmmoAmountFromCannonballVariant(CannonballVariant.Solid), Is.EqualTo(14));
    Assert.That(controller.GetAmmoAmountFromCannonballVariant(CannonballVariant.Explosive), Is.EqualTo(9));
    Assert.That(controller._queuedInventoryUpdates, Is.Not.Null);

    // Zero-delta OnAmmoChanged and OnAmmoChangedFromVariant are safe no-ops
    controller.OnAmmoChanged(0, 0);
    controller.OnAmmoChangedFromVariant(CannonballVariant.Solid, 0);
    controller.OnAmmoChangedFromVariant(CannonballVariant.Explosive, 0);
    Assert.That(controller.SolidAmmo, Is.EqualTo(14));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(9));

    // Unlimited ammo mode sets both counts to 999
    AmmoController.HasUnlimitedAmmo = true;
    controller.OnAmmoChanged(2, 1);
    Assert.That(controller.SolidAmmo, Is.EqualTo(999));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(999));
  }
}
