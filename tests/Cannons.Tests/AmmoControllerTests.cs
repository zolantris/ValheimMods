using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.ModSupport;
using ValheimVehicles.Patches;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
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

  private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private bool _originalUnlimitedAmmo;
  private float _originalMaxContainerDistance;
  private bool _originalForceDisableInit;
  private int _originalWorldLevel;
  private Action<LogLevel, string>? _previousLogSink;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _originalUnlimitedAmmo = AmmoController.HasUnlimitedAmmo;
    _originalMaxContainerDistance = AmmoController.MaxContainerDistance;
    _originalForceDisableInit = ZNetView.m_forceDisableInit;
    _originalWorldLevel = Game.m_worldLevel;

    AmmoController.HasUnlimitedAmmo = false;
    AmmoController.MaxContainerDistance = 50f;
    ZNetView.m_forceDisableInit = false;
    Game.m_worldLevel = 0;

    ValheimContainerTracker.ActiveContainers.Clear();
    ValheimContainerTracker.OnContainerAddSubscriptions = null;
    ValheimContainerTracker.OnContainerRemoveSubscriptions = null;
    ValheimContainerTracker.ResetSanitizeTimerForTests();
  }

  [TearDown]
  public void TearDown()
  {
    ValheimContainerTracker.ActiveContainers.Clear();
    ValheimContainerTracker.OnContainerAddSubscriptions = null;
    ValheimContainerTracker.OnContainerRemoveSubscriptions = null;
    ValheimContainerTracker.ResetSanitizeTimerForTests();

    ZNetView.m_forceDisableInit = _originalForceDisableInit;
    Game.m_worldLevel = _originalWorldLevel;
    AmmoController.HasUnlimitedAmmo = _originalUnlimitedAmmo;
    AmmoController.MaxContainerDistance = _originalMaxContainerDistance;
    LoggerProvider.FallbackLogSink = _previousLogSink;

    _unity.Dispose();
  }

  private static void Subscribe(FakeInventory inv, Action handler) => inv.OnChanged += handler;
  private static void Unsubscribe(FakeInventory inv, Action handler) => inv.OnChanged -= handler;

  private static ItemDrop.ItemData CreateAmmoItem(string tokenName, int stack)
  {
    return new ItemDrop.ItemData
    {
      m_stack = stack,
      m_worldLevel = 0,
      m_shared = new ItemDrop.ItemData.SharedData
      {
        m_name = tokenName,
        m_maxStackSize = 100,
        m_weight = 1f
      }
    };
  }

  private static Inventory CreateInventoryWithAmmo(int solidStack, int explosiveStack)
  {
    var inventory = new Inventory("test_chest", null, 8, 4);
    if (solidStack > 0)
    {
      inventory.GetAllItems().Add(CreateAmmoItem(PrefabItemNameToken.CannonSolidAmmo, solidStack));
    }
    if (explosiveStack > 0)
    {
      inventory.GetAllItems().Add(CreateAmmoItem(PrefabItemNameToken.CannonExplosiveAmmo, explosiveStack));
    }
    return inventory;
  }

  private static ZNetView CreateValidZNetView(GameObject go, ulong id = 1u)
  {
    var nview = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(100L, (uint)id);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nview, zdo);
    UnityTestHarness.Current!.Registry.RegisterComponent(go, nview);
    return nview;
  }

  private static readonly FieldInfo ContainerNetViewField =
    typeof(Container).GetField("m_nview", AnyMember)!;

  private static readonly FieldInfo ContainerInventoryField =
    typeof(Container).GetField("m_inventory", AnyMember)!;

  private static void SetContainerNetView(Container container, ZNetView? nview) =>
    ContainerNetViewField.SetValue(container, nview);

  private static void SetContainerInventory(Container container, Inventory? inventory) =>
    ContainerInventoryField.SetValue(container, inventory);

  private static Inventory GetContainerInventory(Container container) =>
    (Inventory)ContainerInventoryField.GetValue(container)!;

  private static Container CreateNetworkedContainer(
    string name,
    Vector3 position,
    int solidAmmo,
    int explosiveAmmo,
    Transform? parent = null,
    bool validNetView = true,
    bool withInventory = true)
  {
    var go = new GameObject(name);
    if (parent != null)
    {
      go.transform.SetParent(parent, false);
    }
    go.transform.position = position;

    var container = (Container)RuntimeHelpers.GetUninitializedObject(typeof(Container));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, container);

    if (validNetView)
    {
      SetContainerNetView(container, CreateValidZNetView(go));
    }

    if (withInventory)
    {
      SetContainerInventory(container, CreateInventoryWithAmmo(solidAmmo, explosiveAmmo));
    }

    return container;
  }

  private static AmmoController CreateAmmoController(
    string name,
    Vector3 position,
    Transform? parent = null)
  {
    var go = new GameObject(name);
    if (parent != null)
    {
      go.transform.SetParent(parent, false);
    }
    go.transform.position = position;
    return go.AddComponent<AmmoController>();
  }

  private void PumpCoroutines(int steps = 4)
  {
    for (var i = 0; i < steps; i++)
    {
      _unity.StepFixedUpdate(0.02f);
      _unity.StepUpdate(0.02f);
    }
  }

  private static void InvokePrivate(object target, string methodName, params object[] args)
  {
    var method = target.GetType().GetMethod(methodName, AnyMember);
    Assert.That(method, Is.Not.Null, $"Expected method {methodName} on {target.GetType().Name}");
    method!.Invoke(target, args);
  }

  // ==================== Core Logic Tests ====================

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

    // Subsequent Inventory.Changed() (e.g. Container.DropAllItems -> RemoveAll -> Changed)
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

    Assert.That(core.HandleContainerChanged(null, true, true, true, () => cancelCalls++, () => scheduleCalls++), Is.False);
    Assert.That(core.HandleContainerChanged(container, true, false, true, () => cancelCalls++, () => scheduleCalls++), Is.False);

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

    Assert.That(core.HandleContainerChanged(container, true, true, false, () => cancelCalls++, () => scheduleCalls++), Is.True);
    Assert.That(core.QueuedUpdateCount, Is.EqualTo(1));
    Assert.That(core.HasPendingPartialUpdate, Is.False);
    Assert.That(scheduleCalls, Is.EqualTo(0));

    Assert.That(core.HandleContainerChanged(container, true, true, true, () => cancelCalls++, () => scheduleCalls++), Is.True);
    Assert.That(core.HasPendingPartialUpdate, Is.True);
    Assert.That(cancelCalls, Is.EqualTo(0));
    Assert.That(scheduleCalls, Is.EqualTo(1));

    Assert.That(core.HandleContainerChanged(container, true, true, true, () => cancelCalls++, () => scheduleCalls++), Is.True);
    Assert.That(core.HasPendingPartialUpdate, Is.True);
    Assert.That(cancelCalls, Is.EqualTo(1));
    Assert.That(scheduleCalls, Is.EqualTo(2));
  }

  [Test]
  public void TrySubscribeContainer_RejectsNullAndDuplicates_AndUnsubscribeSubtractsSnapshot()
  {
    var core = new AmmoControllerCore<FakeContainer, FakeInventory>();
    var container = new FakeContainer { Inventory = new FakeInventory { SolidCount = 8, ExplosiveCount = 3 } };
    var callbackCount = 0;

    Assert.That(core.TrySubscribeContainer(null, container.Inventory, Subscribe, _ => callbackCount++), Is.False);
    Assert.That(core.TrySubscribeContainer(container, null, Subscribe, _ => callbackCount++), Is.False);

    Assert.That(core.TrySubscribeContainer(container, container.Inventory, Subscribe, _ => callbackCount++), Is.True);
    Assert.That(core.TrySubscribeContainer(container, container.Inventory, Subscribe, _ => callbackCount++), Is.False);

    core.RecountAllContainers(c => c.IsValid, c => c.Inventory, i => i.SolidCount, i => i.ExplosiveCount);
    Assert.That(core.SolidAmmo, Is.EqualTo(8));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(3));

    container.Inventory!.TriggerChanged();
    Assert.That(callbackCount, Is.EqualTo(1));

    Assert.That(core.UnsubscribeContainer(null, Unsubscribe), Is.False);
    Assert.That(core.UnsubscribeContainer(new FakeContainer(), Unsubscribe), Is.False);

    Assert.That(core.UnsubscribeContainer(container, Unsubscribe), Is.True);
    Assert.That(core.TrackedContainerCount, Is.EqualTo(0));
    Assert.That(core.ActiveSubscriptionCount, Is.EqualTo(0));
    Assert.That(core.SolidAmmo, Is.EqualTo(0));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(0));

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

  [TestCase(false, true, true, false, false, 5f, 25f, false)]
  [TestCase(true, false, true, false, false, 5f, 25f, false)]
  [TestCase(true, true, false, false, false, 5f, 25f, false)]
  [TestCase(true, true, true, true, false, 5f, 25f, false)]
  [TestCase(true, true, true, true, true, 100f, 25f, true)]
  [TestCase(true, true, true, false, false, 25f, 25f, true)]
  [TestCase(true, true, true, false, false, 25.01f, 25f, false)]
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

    core.ProcessPartialUpdates(c => c.IsValid, c => c.Inventory, i => i.SolidCount, i => i.ExplosiveCount);

    core.RecountAllContainers(c => c.IsValid, c => c.Inventory, i => i.SolidCount, i => i.ExplosiveCount);
    Assert.That(core.SolidAmmo, Is.EqualTo(15));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(6));
    Assert.That(core.SnapshotCount, Is.EqualTo(2));

    chestA.Inventory!.SolidCount = 3;
    chestA.Inventory.ExplosiveCount = 9;
    core.HandleContainerChanged(chestA, true, true, true, () => { }, () => { });
    core.HandleContainerChanged(nullInvChest, true, true, true, () => { }, () => { });

    core.ProcessPartialUpdates(c => c.IsValid, c => c.Inventory, i => i.SolidCount, i => i.ExplosiveCount);
    Assert.That(core.HasPendingPartialUpdate, Is.False);
    Assert.That(core.QueuedUpdateCount, Is.EqualTo(0));
    Assert.That(core.SolidAmmo, Is.EqualTo(8));
    Assert.That(core.ExplosiveAmmo, Is.EqualTo(11));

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

    nullInvChest.Inventory = null;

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

    Assert.That(
      AmmoController.GetAmmoVariantFromToken(PrefabItemNameToken.CannonSolidAmmo),
      Is.EqualTo(CannonballVariant.Solid));
    Assert.That(
      AmmoController.GetAmmoVariantFromToken(PrefabItemNameToken.CannonExplosiveAmmo),
      Is.EqualTo(CannonballVariant.Explosive));
    Assert.That(
      AmmoController.GetAmmoVariantFromToken("unknown_token"),
      Is.EqualTo(CannonballVariant.Solid));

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

  // ==================== NUnity MonoBehaviour & Regression Tests ====================

  [Test]
  public void PlacementGhostAmmoController_NeverSubscribesToChests_AndNeverBlocksChestDestruction()
  {
    // Arrange: existing chest with cannonballs in the world.
    var chest = CreateNetworkedContainer("piece_chest_wood", Vector3.zero, solidAmmo: 10, explosiveAmmo: 5);
    Container_Patches.Container_OnAwake(chest);
    Assert.That(ValheimContainerTracker.ActiveContainers, Does.Contain(chest));

    // Act: simulate Player.SetupPlacementGhost() instantiating a CannonControlCenter ghost.
    ZNetView.m_forceDisableInit = true;
    var ghostController = CreateAmmoController("ValheimVehicles_CannonControlCenter(Clone)", Vector3.zero);
    ZNetView.m_forceDisableInit = false;

    Assert.That(ghostController.IsPlacementGhost, Is.True);

    PumpCoroutines();
    ghostController.StartNearbyContainers();
    ghostController.TryAddNearbyContainer(chest);
    PumpCoroutines();

    // Ghost must never attach any callback to chest inventory's m_onChanged.
    Assert.That(ghostController.TrackedContainerCount, Is.EqualTo(0));
    Assert.That(ghostController.ActiveSubscriptionCount, Is.EqualTo(0));
    Assert.That(GetContainerInventory(chest).m_onChanged, Is.Null);

    // Destroy the placement ghost (e.g. player places the real controller or closes hammer).
    UnityEngine.Object.Destroy(ghostController.gameObject);

    // Now simulate chest destruction: WearNTear.Destroy -> Container.OnDestroyed -> DropAllItems -> RemoveAll -> Changed.
    Assert.DoesNotThrow(() =>
    {
      Container_Patches.Container_OnDestroyed_Prefix(chest);
      GetContainerInventory(chest).RemoveAll();
      Container_Patches.Container_OnDestroyed(chest);
    });
  }

  [Test]
  public void DestroyedAmmoController_UnsubscribesFromChest_SoChestDestructionNeverThrows()
  {
    // Regression test for infinite chest destruction / resource refund bug:
    // Accessing cannonballs from a chest via AmmoController must detach m_onChanged when
    // AmmoController is disabled/destroyed so Container.OnDestroyed -> DropAllItems -> RemoveAll -> Changed
    // never throws inside WearNTear.Destroy before ZNetScene.Destroy(gameObject).
    var chest = CreateNetworkedContainer("piece_chest_wood", new Vector3(2f, 0f, 0f), solidAmmo: 12, explosiveAmmo: 6);
    var chestInv = GetContainerInventory(chest);
    Container_Patches.Container_OnAwake(chest);

    var controller = CreateAmmoController("ValheimVehicles_CannonControlCenter", Vector3.zero);
    PumpCoroutines();

    Assert.That(controller.TrackedContainerCount, Is.EqualTo(1));
    Assert.That(controller.ActiveSubscriptionCount, Is.EqualTo(1));
    Assert.That(controller.SolidAmmo, Is.EqualTo(12));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(6));
    Assert.That(chestInv.m_onChanged, Is.Not.Null);

    // Fire cannons consuming cannonballs from the chest.
    controller.OnAmmoChanged(4, 2);
    Assert.That(controller.SolidAmmo, Is.EqualTo(8));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(4));
    Assert.That(chestInv.CountItems(PrefabItemNameToken.CannonSolidAmmo), Is.EqualTo(8));
    Assert.That(chestInv.CountItems(PrefabItemNameToken.CannonExplosiveAmmo), Is.EqualTo(4));

    // Destroy the Cannon Controller (or remove its TargetController).
    UnityEngine.Object.Destroy(controller.gameObject);

    // Chest's m_inventory.m_onChanged must have ZERO dangling handlers from the destroyed AmmoController.
    Assert.That(chestInv.m_onChanged, Is.Null);
    Assert.That(controller.TrackedContainerCount, Is.EqualTo(0));
    Assert.That(controller.ActiveSubscriptionCount, Is.EqualTo(0));

    // Destroying the chest afterwards must complete cleanly without throwing.
    Assert.DoesNotThrow(() =>
    {
      Container_Patches.Container_OnDestroyed_Prefix(chest);
      chestInv.RemoveAll();
      Container_Patches.Container_OnDestroyed(chest);
    });
  }

  [Test]
  public void ActiveAmmoController_DetachesBeforeContainerRemoveAll_WhenChestIsDestroyed()
  {
    var chest = CreateNetworkedContainer("piece_chest_wood", new Vector3(3f, 0f, 0f), solidAmmo: 10, explosiveAmmo: 5);
    var chestInv = GetContainerInventory(chest);
    Container_Patches.Container_OnAwake(chest);

    var controller = CreateAmmoController("ValheimVehicles_CannonControlCenter", Vector3.zero);
    PumpCoroutines();

    Assert.That(controller.TrackedContainerCount, Is.EqualTo(1));
    Assert.That(controller.SolidAmmo, Is.EqualTo(10));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(5));

    // Simulate Container.OnDestroyed lifecycle:
    // 1. Container_Patches Prefix detaches AmmoController BEFORE DropAllItems -> RemoveAll -> Changed runs.
    Container_Patches.Container_OnDestroyed_Prefix(chest);

    Assert.That(ValheimContainerTracker.ActiveContainers, Does.Not.Contain(chest));
    Assert.That(controller.TrackedContainerCount, Is.EqualTo(0));
    Assert.That(controller.ActiveSubscriptionCount, Is.EqualTo(0));
    Assert.That(chestInv.m_onChanged, Is.Null);
    Assert.That(controller.SolidAmmo, Is.EqualTo(0));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(0));

    // 2. Container.DropAllItems -> m_inventory.RemoveAll() -> Changed() fires cleanly with no AmmoController callback.
    Assert.DoesNotThrow(() => chestInv.RemoveAll());

    // 3. Container_Patches Postfix is idempotent.
    Assert.DoesNotThrow(() => Container_Patches.Container_OnDestroyed(chest));
  }

  [Test]
  public void OnContainerChanged_GuardsDestroyedControllerAndDestroyedContainer_WithoutThrowing()
  {
    var chest = CreateNetworkedContainer("piece_chest_wood", Vector3.zero, solidAmmo: 6, explosiveAmmo: 2);
    var chestInv = GetContainerInventory(chest);
    Container_Patches.Container_OnAwake(chest);

    var controller = CreateAmmoController("ValheimVehicles_CannonControlCenter", Vector3.zero);
    PumpCoroutines();

    // Live inventory change queues partial update and recalculates when invoked.
    chestInv.GetAllItems().Add(CreateAmmoItem(PrefabItemNameToken.CannonSolidAmmo, 4));
    InvokePrivate(chestInv, "Changed", false, false);
    Assert.That(controller._queuedInventoryUpdates, Does.Contain(chest));

    InvokePrivate(controller, "UpdatePartialRemainingAmmo");
    Assert.That(controller.SolidAmmo, Is.EqualTo(10));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(2));

    // Destroying the chest without prefix (e.g. direct Unity destroy) still lets OnContainerChanged detach cleanly.
    UnityEngine.Object.Destroy(chest.gameObject);
    Assert.DoesNotThrow(() => controller.OnContainerChanged(chest));
    Assert.That(controller.TrackedContainerCount, Is.EqualTo(0));

    // Re-add a second chest, then destroy the controller and invoke OnContainerChanged directly on fake-null controller.
    var chest2 = CreateNetworkedContainer("piece_chest_wood_2", Vector3.zero, solidAmmo: 5, explosiveAmmo: 1);
    Container_Patches.Container_OnAwake(chest2);
    Assert.That(controller.TrackedContainerCount, Is.EqualTo(1));

    UnityEngine.Object.Destroy(controller.gameObject);
    Assert.DoesNotThrow(() => controller.OnContainerChanged(chest2));
    Assert.DoesNotThrow(() => InvokePrivate(controller, "UpdatePartialRemainingAmmo"));
  }

  [Test]
  public void AmmoController_VehiclePiecesMode_OnlyTracksOnboardContainersAndPrunesMovedChests()
  {
    var vehicleRoot = new GameObject(PrefabNames.VehiclePiecesContainer);
    var piecesController = (VehiclePiecesController)RuntimeHelpers.GetUninitializedObject(typeof(VehiclePiecesController));
    UnityTestHarness.Current!.Registry.RegisterComponent(vehicleRoot, piecesController);

    var onboardChest = CreateNetworkedContainer(
      "onboard_chest",
      Vector3.zero,
      solidAmmo: 7,
      explosiveAmmo: 3,
      parent: vehicleRoot.transform);
    var externalChest = CreateNetworkedContainer(
      "external_chest",
      Vector3.zero,
      solidAmmo: 20,
      explosiveAmmo: 10);

    Container_Patches.Container_OnAwake(onboardChest);
    Container_Patches.Container_OnAwake(externalChest);

    var controller = CreateAmmoController("AmmoHost", Vector3.zero, parent: vehicleRoot.transform);
    InvokePrivate(controller, "OnTransformParentChanged");
    Assert.That(controller.IsPiecesController, Is.True);

    PumpCoroutines();

    // Only the onboard chest should be tracked (external chest must not be stolen by a vehicle).
    Assert.That(controller.TrackedContainerCount, Is.EqualTo(1));
    Assert.That(controller.SolidAmmo, Is.EqualTo(7));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(3));

    // Consume via OnAmmoChangedFromVariant for both variants and test short-supply warning path.
    controller.OnAmmoChangedFromVariant(CannonballVariant.Solid, 2);
    controller.OnAmmoChangedFromVariant(CannonballVariant.Explosive, 1);
    Assert.That(controller.SolidAmmo, Is.EqualTo(5));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(2));

    controller.OnAmmoChanged(10, 10);
    Assert.That(controller.SolidAmmo, Is.EqualTo(0));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(0));

    // Deactivating the chest -> next scan prunes and unsubscribes it cleanly.
    onboardChest.enabled = false;
    controller.StartNearbyContainers();
    PumpCoroutines();

    Assert.That(controller.TrackedContainerCount, Is.EqualTo(0));
    Assert.That(GetContainerInventory(onboardChest).m_onChanged, Is.Null);
  }

  [Test]
  public void AmmoController_OutOfRangeAndInvalidContainers_AreRejectedAndPruned()
  {
    AmmoController.MaxContainerDistance = 20f; // search radius = 10f

    var nearChest = CreateNetworkedContainer("near_chest", new Vector3(5f, 0f, 0f), solidAmmo: 4, explosiveAmmo: 1);
    var farChest = CreateNetworkedContainer("far_chest", new Vector3(15f, 0f, 0f), solidAmmo: 9, explosiveAmmo: 9);
    var noNetViewChest = CreateNetworkedContainer("ghost_chest", Vector3.zero, solidAmmo: 9, explosiveAmmo: 9, validNetView: false);
    var noInvChest = CreateNetworkedContainer("no_inv_chest", Vector3.zero, solidAmmo: 0, explosiveAmmo: 0, withInventory: false);

    Container_Patches.Container_OnAwake(nearChest);
    Container_Patches.Container_OnAwake(farChest);
    Container_Patches.Container_OnAwake(noNetViewChest);
    Container_Patches.Container_OnAwake(noInvChest);

    var controller = CreateAmmoController("ValheimVehicles_CannonControlCenter", Vector3.zero);
    PumpCoroutines();

    Assert.That(controller.TrackedContainerCount, Is.EqualTo(1));
    Assert.That(controller.SolidAmmo, Is.EqualTo(4));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(1));

    // Move nearChest out of range -> pruned on next scan.
    nearChest.transform.position = new Vector3(50f, 0f, 0f);
    controller.StartNearbyContainers();
    // Calling StartNearbyContainers while already running is a safe no-op.
    controller.StartNearbyContainers();
    PumpCoroutines();

    Assert.That(controller.TrackedContainerCount, Is.EqualTo(0));
    Assert.That(controller.SolidAmmo, Is.EqualTo(0));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(0));
  }

  [Test]
  public void AmmoController_HandheldMode_ReadsAndConsumesFromPlayerInventory()
  {
    var playerGo = new GameObject("Player");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    UnityTestHarness.Current!.Registry.RegisterComponent(playerGo, player);
    var playerNetView = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    typeof(Character).GetField("m_nview", AnyMember)!.SetValue(player, playerNetView);
    var playerInv = CreateInventoryWithAmmo(solidStack: 5, explosiveStack: 3);
    typeof(Humanoid).GetField("m_inventory", AnyMember)!.SetValue(player, playerInv);

    var handheld = CreateAmmoController("cannon_handheld", Vector3.zero, parent: playerGo.transform);
    Assert.That(handheld.IsHandheld, Is.True);

    PumpCoroutines();
    Assert.That(handheld.SolidAmmo, Is.EqualTo(5));
    Assert.That(handheld.ExplosiveAmmo, Is.EqualTo(3));

    handheld.OnAmmoChanged(2, 1);
    Assert.That(handheld.SolidAmmo, Is.EqualTo(3));
    Assert.That(handheld.ExplosiveAmmo, Is.EqualTo(2));

    // Unlimited ammo mode sets both to 999 during recount and consumption.
    AmmoController.HasUnlimitedAmmo = true;
    handheld.StartNearbyContainers();
    PumpCoroutines();
    Assert.That(handheld.SolidAmmo, Is.EqualTo(999));
    Assert.That(handheld.ExplosiveAmmo, Is.EqualTo(999));

    handheld.OnAmmoChanged(1, 1);
    Assert.That(handheld.SolidAmmo, Is.EqualTo(999));
    Assert.That(handheld.ExplosiveAmmo, Is.EqualTo(999));

    // Missing/null player inventory is handled cleanly without throwing.
    AmmoController.HasUnlimitedAmmo = false;
    typeof(Humanoid).GetField("m_inventory", AnyMember)!.SetValue(player, null);
    Assert.DoesNotThrow(() =>
    {
      handheld.StartNearbyContainers();
      PumpCoroutines();
      handheld.OnAmmoChanged(1, 1);
    });

    // No parent Player at all is also handled cleanly.
    handheld.transform.SetParent(null, false);
    Assert.DoesNotThrow(() =>
    {
      handheld.StartNearbyContainers();
      PumpCoroutines();
      handheld.OnAmmoChanged(1, 1);
    });
  }

  [Test]
  public void AmmoController_InstanceSettersAndZeroDeltas_WorkCleanly()
  {
    var controller = CreateAmmoController("ValheimVehicles_CannonControlCenter", Vector3.zero);
    controller.SetAmmoByVariant(CannonballVariant.Solid, 14);
    controller.SetAmmoByVariant(CannonballVariant.Explosive, 9);

    Assert.That(controller.SolidAmmo, Is.EqualTo(14));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(9));
    Assert.That(controller.GetAmmoAmountFromCannonballVariant(CannonballVariant.Solid), Is.EqualTo(14));
    Assert.That(controller.GetAmmoAmountFromCannonballVariant(CannonballVariant.Explosive), Is.EqualTo(9));

    controller.OnAmmoChanged(0, 0);
    controller.OnAmmoChangedFromVariant(CannonballVariant.Solid, 0);
    controller.OnAmmoChangedFromVariant(CannonballVariant.Explosive, 0);
    Assert.That(controller.SolidAmmo, Is.EqualTo(14));
    Assert.That(controller.ExplosiveAmmo, Is.EqualTo(9));

    // RemoveNearbyContainer on null is a safe no-op.
    Assert.DoesNotThrow(() => controller.RemoveNearbyContainer(null!));
  }

  // ==================== ValheimContainerTracker & Container_Patches Tests ====================

  [Test]
  public void ValheimContainerTracker_FiltersPlayerAttachedProxyAndSanitizesDestroyedContainers()
  {
    Assert.That(ValheimContainerTracker.IsTrackableContainer(null), Is.False);

    // Player-parented container (backpack proxy) must be rejected.
    var playerGo = new GameObject("Player");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    UnityTestHarness.Current!.Registry.RegisterComponent(playerGo, player);

    var proxyChest = CreateNetworkedContainer("AB_BackpackProxy", Vector3.zero, 5, 0, parent: playerGo.transform);
    Assert.That(ValheimContainerTracker.IsTrackableContainer(proxyChest), Is.False);
    Container_Patches.Container_OnAwake(proxyChest);
    Assert.That(ValheimContainerTracker.ActiveContainers, Does.Not.Contain(proxyChest));

    // Null arguments to patches are safe no-ops.
    Assert.DoesNotThrow(() => Container_Patches.Container_OnAwake(null!));
    Assert.DoesNotThrow(() => Container_Patches.Container_OnDestroyed_Prefix(null!));
    Assert.DoesNotThrow(() => Container_Patches.Container_OnDestroyed(null!));
    Assert.DoesNotThrow(() => ValheimContainerTracker.RemoveContainer(null!));

    // Destroyed containers are sanitized when fixedTime advances past sanitizeInterval (5s).
    var chest = CreateNetworkedContainer("world_chest", Vector3.zero, 3, 0);
    ValheimContainerTracker.AddContainer(chest);
    Assert.That(ValheimContainerTracker.ActiveContainers, Does.Contain(chest));

    UnityEngine.Object.Destroy(chest.gameObject);
    _unity.StepFixedUpdate(6f);
    ValheimContainerTracker.SanitizeContainers();
    Assert.That(ValheimContainerTracker.ActiveContainers.Count, Is.EqualTo(0));
  }

  [Test]
  public void ValheimContainerTracker_IsolatesThrowingSubscribers_SoContainerDestructionNeverAborts()
  {
    var chest = CreateNetworkedContainer("world_chest", Vector3.zero, 2, 0);
    var addCount = 0;
    var removeCount = 0;

    ValheimContainerTracker.OnContainerAddSubscriptions += _ => throw new InvalidOperationException("Boom on add");
    ValheimContainerTracker.OnContainerAddSubscriptions += _ => addCount++;

    ValheimContainerTracker.OnContainerRemoveSubscriptions += _ => throw new InvalidOperationException("Boom on remove");
    ValheimContainerTracker.OnContainerRemoveSubscriptions += _ => removeCount++;

    Assert.DoesNotThrow(() => ValheimContainerTracker.AddContainer(chest));
    Assert.That(addCount, Is.EqualTo(1));

    Assert.DoesNotThrow(() => ValheimContainerTracker.RemoveContainer(chest));
    Assert.That(removeCount, Is.EqualTo(1));
  }

  [Test]
  public void ValheimContainerTracker_RemoveItemsByName_RemovesRequestedAmountAndHandlesNull()
  {
    var inv = CreateInventoryWithAmmo(solidStack: 5, explosiveStack: 0);

    var removed = ValheimContainerTracker.RemoveItemsByName(inv, PrefabItemNameToken.CannonSolidAmmo, 3);
    Assert.That(removed, Is.EqualTo(3));
    Assert.That(inv.CountItems(PrefabItemNameToken.CannonSolidAmmo), Is.EqualTo(2));

    var removedRemainder = ValheimContainerTracker.RemoveItemsByName(inv, PrefabItemNameToken.CannonSolidAmmo, 10);
    Assert.That(removedRemainder, Is.EqualTo(2));
    Assert.That(inv.CountItems(PrefabItemNameToken.CannonSolidAmmo), Is.EqualTo(0));

    // Null inventory catches exception cleanly and returns 0.
    Assert.That(ValheimContainerTracker.RemoveItemsByName(null!, PrefabItemNameToken.CannonSolidAmmo, 1), Is.EqualTo(0));
  }
}
