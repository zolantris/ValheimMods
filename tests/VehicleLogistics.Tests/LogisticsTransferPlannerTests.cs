using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsTransferPlannerTests
{
  private static LogisticsContainerSnapshot MakeCrate(
    string id,
    LogisticsCrateRole role,
    Vector3 pos,
    int width = 6,
    int height = 4,
    int parentVehicleId = 0,
    bool isDocked = false)
  {
    return new LogisticsContainerSnapshot
    {
      CrateId = id,
      Position = pos,
      Width = width,
      Height = height,
      ParentVehicleId = parentVehicleId,
      IsVehicleDocked = isDocked,
      Settings = new LogisticsCrateSettings { Role = role, Enabled = true }
    };
  }

  [Test]
  public void ComputeMaxReceivable_RespectsPartialStacksEmptySlotsAndFullContainer()
  {
    // 2x2 = 4 slots. 3 occupied: Wood(30/50), Wood(50/50), Stone(10/50). 1 empty slot.
    var dest = MakeCrate("d1", LogisticsCrateRole.Demand, Vector3.zero, width: 2, height: 2);
    dest.Slots.Add(new LogisticsSlotSnapshot("Wood", 30, 50));
    dest.Slots.Add(new LogisticsSlotSnapshot("Wood", 50, 50));
    dest.Slots.Add(new LogisticsSlotSnapshot("Stone", 10, 50));

    // Partial space = 20, empty slot space = 50 -> total 70
    Assert.That(LogisticsTransferPlanner.ComputeMaxReceivable(dest, "Wood", 50), Is.EqualTo(70));

    // Fill the last slot with Iron -> only partial Wood space (20) remains
    dest.Slots.Add(new LogisticsSlotSnapshot("Iron", 5, 30));
    Assert.That(LogisticsTransferPlanner.ComputeMaxReceivable(dest, "Wood", 50), Is.EqualTo(20));

    // Non-stackable (maxStackSize = 1) with 0 empty slots -> 0
    Assert.That(LogisticsTransferPlanner.ComputeMaxReceivable(dest, "SwordIron", 1), Is.EqualTo(0));

    // CustomData items do not merge into partial stacks
    Assert.That(LogisticsTransferPlanner.ComputeMaxReceivable(dest, "Wood", 50, hasCustomData: true), Is.EqualTo(0));

    // Zero-slot container -> 0
    var zeroDest = MakeCrate("z", LogisticsCrateRole.Demand, Vector3.zero, width: 0, height: 0);
    Assert.That(LogisticsTransferPlanner.ComputeMaxReceivable(zeroDest, "Wood", 50), Is.EqualTo(0));
  }

  [Test]
  public void DistributeBalanced_AllocatesProportionallyWithoutStarvationOrOverage()
  {
    var caps = new[] { 100, 100, 100 };
    var alloc = new int[3];
    LogisticsTransferPlanner.DistributeBalanced(50, caps, alloc);
    Assert.That(alloc[0] + alloc[1] + alloc[2], Is.EqualTo(50));
    Assert.That(alloc, Is.EqualTo(new[] { 17, 17, 16 }));

    // Supply exceeds total demand -> everyone gets exact cap
    LogisticsTransferPlanner.DistributeBalanced(500, new[] { 20, 30 }, alloc);
    Assert.That(alloc[0], Is.EqualTo(20));
    Assert.That(alloc[1], Is.EqualTo(30));

    // Zero supply -> all zeros
    LogisticsTransferPlanner.DistributeBalanced(0, new[] { 20, 30 }, alloc);
    Assert.That(alloc[0], Is.EqualTo(0));
    Assert.That(alloc[1], Is.EqualTo(0));

    Assert.Throws<ArgumentNullException>(() => LogisticsTransferPlanner.DistributeBalanced(10, null!, alloc));
    Assert.Throws<ArgumentNullException>(() => LogisticsTransferPlanner.DistributeBalanced(10, caps, null!));
    Assert.Throws<ArgumentException>(() => LogisticsTransferPlanner.DistributeBalanced(10, caps, new int[1]));
  }

  [Test]
  public void PlanTransfers_RespectsSupplyReserveStackRateAndBalancedReceivers()
  {
    var planner = new LogisticsTransferPlanner();
    var grid = new LogisticsSpatialGrid(16f);
    var defaults = LogisticsGlobalDefaults.CreateDefault(); // 1 stack per 5s

    // Supply has 80 Wood with MinReserve = 20 (filtered mode) -> 60 exportable, capped by 1 stack/interval = 50
    var supply = MakeCrate("s1", LogisticsCrateRole.Supply, Vector3.zero);
    supply.Settings.SupplyAllItems = false;
    supply.Settings.ItemRules.Add(new LogisticsItemRule("Wood", targetQuantity: 0, minReserve: 20));
    supply.Slots.Add(new LogisticsSlotSnapshot("Wood", 50, 50));
    supply.Slots.Add(new LogisticsSlotSnapshot("Wood", 30, 50));

    var d1 = MakeCrate("d1", LogisticsCrateRole.Demand, new Vector3(4f, 0f, 0f));
    d1.Settings.ItemRules.Add(new LogisticsItemRule("Wood", targetQuantity: 100));

    var d2 = MakeCrate("d2", LogisticsCrateRole.Demand, new Vector3(-4f, 0f, 0f));
    d2.Settings.ItemRules.Add(new LogisticsItemRule("Wood", targetQuantity: 100));

    var crates = new Dictionary<string, LogisticsContainerSnapshot>
    {
      [supply.CrateId] = supply,
      [d1.CrateId] = d1,
      [d2.CrateId] = d2
    };
    foreach (var c in crates.Values) grid.Upsert(c.CrateId, c.Position);

    var orders = new List<LogisticsTransferOrder>();
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 100.0, maxTransfersPerTick: 16, orders);

    // 1 stack = 50 Wood split evenly across 2 Demand crates (25 + 25)
    Assert.That(orders.Count, Is.EqualTo(2));
    Assert.That(orders[0].Count + orders[1].Count, Is.EqualTo(50));
    Assert.That(orders[0].Count, Is.EqualTo(25));
    Assert.That(orders[1].Count, Is.EqualTo(25));
  }

  [Test]
  public void PlanTransfers_EnforcesProximityDwellAndDockedOnlyMode()
  {
    var planner = new LogisticsTransferPlanner();
    var grid = new LogisticsSpatialGrid(16f);
    var defaults = LogisticsGlobalDefaults.CreateDefault(); // 5s dwell, SkipDwellWhenDocked = true

    var supply = MakeCrate("s1", LogisticsCrateRole.Supply, Vector3.zero);
    supply.Settings.ItemRules.Add(new LogisticsItemRule("Wood", targetQuantity: 0));
    supply.Slots.Add(new LogisticsSlotSnapshot("Wood", 50, 50));

    // Vehicle buffer in proximity mode (default RequireDockedAtStation = false)
    var vehicleBuffer = MakeCrate("vb1", LogisticsCrateRole.Buffer, new Vector3(5f, 0f, 0f), parentVehicleId: 42, isDocked: false);
    vehicleBuffer.Settings.ItemRules.Add(new LogisticsItemRule("Wood", targetQuantity: 50));

    var crates = new Dictionary<string, LogisticsContainerSnapshot>
    {
      [supply.CrateId] = supply,
      [vehicleBuffer.CrateId] = vehicleBuffer
    };
    foreach (var c in crates.Values) grid.Upsert(c.CrateId, c.Position);

    var orders = new List<LogisticsTransferOrder>();

    // t = 10s: enters range, dwell timer starts -> no transfer yet
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 10.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);

    // t = 14s: only 4s elapsed (< 5s dwell) -> still no transfer
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 14.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);

    // t = 15s: 5s dwell reached -> transfer planned!
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 15.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders.Count, Is.EqualTo(1));
    Assert.That(orders[0].Count, Is.EqualTo(50));

    // Now require docked at station: undocked vehicle is blocked even after dwell
    vehicleBuffer.Settings.RequireDockedAtStation = true;
    vehicleBuffer.IsVehicleDocked = false;
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 25.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);

    // Once docked via station callback, transfer succeeds immediately
    vehicleBuffer.IsVehicleDocked = true;
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 26.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders.Count, Is.EqualTo(1));
  }

  [Test]
  public void PlanTransfers_ForbidsBufferToBufferAndAllowsBufferIntermediaryBetweenSupplyAndDemand()
  {
    var planner = new LogisticsTransferPlanner();
    var grid = new LogisticsSpatialGrid(16f);
    var defaults = LogisticsGlobalDefaults.CreateDefault();
    defaults.DefaultProximityDwellSeconds = 0f;

    // Buffer -> Buffer must NEVER transfer
    var b1 = MakeCrate("b1", LogisticsCrateRole.Buffer, Vector3.zero);
    b1.Settings.ItemRules.Add(new LogisticsItemRule("Iron", 30));
    b1.Slots.Add(new LogisticsSlotSnapshot("Iron", 30, 30));

    var b2 = MakeCrate("b2", LogisticsCrateRole.Buffer, new Vector3(3f, 0f, 0f));
    b2.Settings.ItemRules.Add(new LogisticsItemRule("Iron", 30));

    var crates = new Dictionary<string, LogisticsContainerSnapshot>
    {
      [b1.CrateId] = b1,
      [b2.CrateId] = b2
    };
    foreach (var c in crates.Values) grid.Upsert(c.CrateId, c.Position);

    var orders = new List<LogisticsTransferOrder>();
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 50.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);

    // Intermediary flow: Buffer seeing both Supply and Demand for "Iron" simultaneously is valid (not a loop)
    var s1 = MakeCrate("s1", LogisticsCrateRole.Supply, new Vector3(-3f, 0f, 0f));
    s1.Settings.ItemRules.Add(new LogisticsItemRule("Iron", 0));
    s1.Slots.Add(new LogisticsSlotSnapshot("Iron", 30, 30));

    var d1 = MakeCrate("d1", LogisticsCrateRole.Demand, new Vector3(3f, 0f, 0f));
    d1.Settings.ItemRules.Add(new LogisticsItemRule("Iron", 30));

    crates.Clear();
    grid.Clear();
    crates[s1.CrateId] = s1;
    crates[b1.CrateId] = b1;
    crates[d1.CrateId] = d1;
    foreach (var c in crates.Values) grid.Upsert(c.CrateId, c.Position);

    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 60.0, maxTransfersPerTick: 16, orders);
    Assert.That(planner.LoopDetector.IsFlagged("b1"), Is.False);
    Assert.That(orders, Is.Not.Empty);

    // When Supply is empty, Buffer still transfers its held items to Demand (even without an explicit Buffer rule)
    s1.Slots.Clear();
    b1.Settings.ItemRules.Clear();
    orders.Clear();
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 70.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders.Count, Is.EqualTo(1));
    Assert.That(orders[0].SourceCrateId, Is.EqualTo("b1"));
    Assert.That(orders[0].DestCrateId, Is.EqualTo("d1"));
    Assert.That(orders[0].Count, Is.EqualTo(30));
  }

  [Test]
  public void PlanTransfers_RespectsSameVehicleGuardChannelInUseAndCooldown()
  {
    var planner = new LogisticsTransferPlanner();
    var grid = new LogisticsSpatialGrid(16f);
    var defaults = LogisticsGlobalDefaults.CreateDefault();
    defaults.DefaultProximityDwellSeconds = 0f;

    var s1 = MakeCrate("s1", LogisticsCrateRole.Supply, Vector3.zero, parentVehicleId: 7);
    s1.Settings.ItemRules.Add(new LogisticsItemRule("Wood", 0));
    s1.Slots.Add(new LogisticsSlotSnapshot("Wood", 50, 50));

    var d1 = MakeCrate("d1", LogisticsCrateRole.Demand, new Vector3(2f, 0f, 0f), parentVehicleId: 7);
    d1.Settings.ItemRules.Add(new LogisticsItemRule("Wood", 50));

    var crates = new Dictionary<string, LogisticsContainerSnapshot>
    {
      [s1.CrateId] = s1,
      [d1.CrateId] = d1
    };
    foreach (var c in crates.Values) grid.Upsert(c.CrateId, c.Position);

    var orders = new List<LogisticsTransferOrder>();

    // Same vehicle allowed by default
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 10.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders.Count, Is.EqualTo(1));

    // Disable AllowSameVehicleTransfer -> blocked
    s1.Settings.AllowSameVehicleTransfer = false;
    d1.Settings.AllowSameVehicleTransfer = false;
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 10.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);

    // Re-enable AllowSameVehicleTransfer on both -> allowed
    s1.Settings.AllowSameVehicleTransfer = true;
    d1.Settings.AllowSameVehicleTransfer = true;
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 10.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders.Count, Is.EqualTo(1));

    // Different channels -> blocked
    d1.Settings.ChannelId = "ore-line";
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 10.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);
    d1.Settings.ChannelId = "default";

    // IsInUse -> blocked
    d1.IsInUse = true;
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 10.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);
    d1.IsInUse = false;

    // Transfer interval cooldown -> blocked until 5s passes
    s1.LastTransferTimeSeconds = 8.0;
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 10.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 13.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders.Count, Is.EqualTo(1));
  }

  [Test]
  public void PlanTransfers_SupplyCrateWithNoExplicitRules_SuppliesRequestedItemsToDemand()
  {
    var planner = new LogisticsTransferPlanner();
    var grid = new LogisticsSpatialGrid(16f);
    var defaults = LogisticsGlobalDefaults.CreateDefault();
    defaults.DefaultProximityDwellSeconds = 0f;

    // Newly placed Supply crate with NO explicit ItemRules, holding 10 Wood
    var supply = MakeCrate("s1", LogisticsCrateRole.Supply, Vector3.zero);
    supply.Slots.Add(new LogisticsSlotSnapshot("Wood", 10, 50));

    // Demand crate requesting 10 Wood
    var demand = MakeCrate("d1", LogisticsCrateRole.Demand, new Vector3(4f, 0f, 0f));
    demand.Settings.ItemRules.Add(new LogisticsItemRule("Wood", targetQuantity: 10));

    var crates = new Dictionary<string, LogisticsContainerSnapshot>
    {
      [supply.CrateId] = supply,
      [demand.CrateId] = demand
    };
    foreach (var c in crates.Values) grid.Upsert(c.CrateId, c.Position);

    var orders = new List<LogisticsTransferOrder>();
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 100.0, maxTransfersPerTick: 16, orders);

    Assert.That(orders.Count, Is.EqualTo(1));
    Assert.That(orders[0].SourceCrateId, Is.EqualTo("s1"));
    Assert.That(orders[0].DestCrateId, Is.EqualTo("d1"));
    Assert.That(orders[0].ItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(orders[0].Count, Is.EqualTo(10));

    // When SupplyAllItems is unchecked and an explicit Supply rule is added for Stone, Wood is no longer exported
    supply.Settings.SupplyAllItems = false;
    supply.Settings.ItemRules.Add(new LogisticsItemRule("Stone", targetQuantity: 0));
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 110.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);

    // Re-checking SupplyAllItems supplies all items in the storage grid again even with saved filter rules
    supply.Settings.SupplyAllItems = true;
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 120.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders.Count, Is.EqualTo(1));
    Assert.That(orders[0].ItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(orders[0].Count, Is.EqualTo(10));

    // Unchecking SupplyAllItems with 0 rules applies empty filter -> exports nothing
    supply.Settings.SupplyAllItems = false;
    supply.Settings.ItemRules.Clear();
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 130.0, maxTransfersPerTick: 16, orders);
    Assert.That(orders, Is.Empty);
  }

  [Test]
  public void PlanTransfers_SupplyCrateWithNoExplicitRules_DeduplicatesMultiSlotItemsAndExportsAllTypes()
  {
    var planner = new LogisticsTransferPlanner();
    var grid = new LogisticsSpatialGrid(16f);
    var defaults = LogisticsGlobalDefaults.CreateDefault();
    defaults.DefaultProximityDwellSeconds = 0f;
    defaults.DefaultStacksPerTransfer = 4;

    // Supply crate with NO explicit rules, holding multiple slots of Wood and a slot of Iron
    var supply = MakeCrate("s1", LogisticsCrateRole.Supply, Vector3.zero);
    supply.Slots.Add(new LogisticsSlotSnapshot("Wood", 50, 50));
    supply.Slots.Add(new LogisticsSlotSnapshot("Wood", 30, 50));
    supply.Slots.Add(new LogisticsSlotSnapshot("Iron", 15, 30));

    var demand = MakeCrate("d1", LogisticsCrateRole.Demand, new Vector3(4f, 0f, 0f));
    demand.Settings.ItemRules.Add(new LogisticsItemRule("Wood", targetQuantity: 20));
    demand.Settings.ItemRules.Add(new LogisticsItemRule("Iron", targetQuantity: 15));

    var crates = new Dictionary<string, LogisticsContainerSnapshot>
    {
      [supply.CrateId] = supply,
      [demand.CrateId] = demand
    };
    foreach (var c in crates.Values) grid.Upsert(c.CrateId, c.Position);

    var orders = new List<LogisticsTransferOrder>();
    planner.PlanTransfers(crates, grid, defaults, nowSeconds: 100.0, maxTransfersPerTick: 16, orders);

    // Must produce exactly 1 order for Wood (20, not duplicated across the 2 Wood slots) and 1 order for Iron (15)
    Assert.That(orders.Count, Is.EqualTo(2));
    Assert.That(orders[0].ItemPrefabName, Is.EqualTo("Wood"));
    Assert.That(orders[0].Count, Is.EqualTo(20));
    Assert.That(orders[1].ItemPrefabName, Is.EqualTo("Iron"));
    Assert.That(orders[1].Count, Is.EqualTo(15));
  }
}

