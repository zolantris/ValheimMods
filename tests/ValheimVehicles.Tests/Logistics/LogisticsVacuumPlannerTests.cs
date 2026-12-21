using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics
{
  [TestFixture]
  public class LogisticsVacuumPlannerTests
  {
    private static LogisticsContainerSnapshot CreateCollector(
      float radius = 10f,
      int stacksPerTransfer = 4,
      int width = 2,
      int height = 1,
      LogisticsPullFilterMode mode = LogisticsPullFilterMode.AllowAll,
      params string[] filterItems)
    {
      var settings = new LogisticsCrateSettings
      {
        Role = LogisticsCrateRole.Collector,
        Enabled = true,
        ActAsSupplyCrate = true,
        TransferRadiusOverride = radius,
        StacksPerTransferOverride = stacksPerTransfer,
        PullFilterMode = mode
      };
      for (var i = 0; i < filterItems.Length; i++)
      {
        settings.AddPullFilterItem(filterItems[i]);
      }

      return new LogisticsContainerSnapshot
      {
        CrateId = "collector_1",
        Position = Vector3.zero,
        Width = width,
        Height = height,
        Settings = settings
      };
    }

    [Test]
    public void PlanPulls_AllowAll_PullsNearestWithinRadius_RespectingBudget()
    {
      var collector = CreateCollector(radius: 10f, stacksPerTransfer: 2, width: 4, height: 1);
      var candidates = new List<GroundItemCandidate>
      {
        new("far", "Wood", 5, 50, new Vector3(15f, 0f, 0f)),
        new("mid", "Stone", 10, 50, new Vector3(6f, 0f, 0f)),
        new("near", "Iron", 8, 30, new Vector3(2f, 0f, 0f)),
        new("mid2", "CopperOre", 4, 30, new Vector3(8f, 0f, 0f)),
        new("unclaimable", "Wood", 5, 50, new Vector3(1f, 0f, 0f), isClaimable: false),
        new("nan", "Wood", 5, 50, new Vector3(float.NaN, 0f, 0f))
      };

      var orders = new List<VacuumPullOrder>();
      LogisticsVacuumPlanner.PlanPulls(collector, candidates, LogisticsGlobalDefaults.CreateDefault(), orders);

      Assert.That(orders.Count, Is.EqualTo(2));
      Assert.That(orders[0].ItemId, Is.EqualTo("near"));
      Assert.That(orders[0].PullCount, Is.EqualTo(8));
      Assert.That(orders[1].ItemId, Is.EqualTo("mid"));
      Assert.That(orders[1].PullCount, Is.EqualTo(10));
    }

    [Test]
    public void PlanPulls_AllowList_AndExcludeList_FilterCorrectly()
    {
      var candidates = new List<GroundItemCandidate>
      {
        new("1", "Wood", 5, 50, new Vector3(1f, 0f, 0f)),
        new("2", "Stone", 5, 50, new Vector3(2f, 0f, 0f)),
        new("3", "Iron", 5, 30, new Vector3(3f, 0f, 0f))
      };

      var allowCollector = CreateCollector(mode: LogisticsPullFilterMode.AllowList, filterItems: new[] { "Iron" });
      var allowOrders = new List<VacuumPullOrder>();
      LogisticsVacuumPlanner.PlanPulls(allowCollector, candidates, null, allowOrders);
      Assert.That(allowOrders.Count, Is.EqualTo(1));
      Assert.That(allowOrders[0].ItemPrefabName, Is.EqualTo("Iron"));

      var excludeCollector = CreateCollector(mode: LogisticsPullFilterMode.ExcludeList, filterItems: new[] { "Stone" });
      var excludeOrders = new List<VacuumPullOrder>();
      LogisticsVacuumPlanner.PlanPulls(excludeCollector, candidates, null, excludeOrders);
      Assert.That(excludeOrders.Count, Is.EqualTo(2));
      Assert.That(excludeOrders[0].ItemPrefabName, Is.EqualTo("Wood"));
      Assert.That(excludeOrders[1].ItemPrefabName, Is.EqualTo("Iron"));
    }

    [Test]
    public void PlanPulls_TopsUpPartialStacks_AndStopsWhenFull()
    {
      var collector = CreateCollector(width: 1, height: 1, stacksPerTransfer: 4);
      collector.Slots.Add(new LogisticsSlotSnapshot("Wood", 45, 50));

      var candidates = new List<GroundItemCandidate>
      {
        new("1", "Wood", 10, 50, new Vector3(1f, 0f, 0f)),
        new("2", "Stone", 5, 50, new Vector3(2f, 0f, 0f))
      };

      var orders = new List<VacuumPullOrder>();
      LogisticsVacuumPlanner.PlanPulls(collector, candidates, null, orders);

      Assert.That(orders.Count, Is.EqualTo(1));
      Assert.That(orders[0].ItemId, Is.EqualTo("1"));
      Assert.That(orders[0].PullCount, Is.EqualTo(5));
    }

    [Test]
    public void PlanPulls_SkipsWhenDisabled_InUse_OrWrongRole()
    {
      var candidates = new List<GroundItemCandidate>
      {
        new("1", "Wood", 5, 50, new Vector3(1f, 0f, 0f))
      };
      var orders = new List<VacuumPullOrder>();

      var disabled = CreateCollector();
      disabled.Settings.Enabled = false;
      LogisticsVacuumPlanner.PlanPulls(disabled, candidates, null, orders);
      Assert.That(orders, Is.Empty);

      var inUse = CreateCollector();
      inUse.IsInUse = true;
      LogisticsVacuumPlanner.PlanPulls(inUse, candidates, null, orders);
      Assert.That(orders, Is.Empty);

      var wrongRole = CreateCollector();
      wrongRole.Settings.Role = LogisticsCrateRole.Supply;
      LogisticsVacuumPlanner.PlanPulls(wrongRole, candidates, null, orders);
      Assert.That(orders, Is.Empty);

      Assert.Throws<ArgumentNullException>(() =>
        LogisticsVacuumPlanner.PlanPulls(CreateCollector(), candidates, null, null!));
    }

    [Test]
    public void Collector_ActsAsSupplyCrate_DefaultsToSupplyAll_AndRespectsToggleAndRules()
    {
      var collector = CreateCollector(radius: 15f, stacksPerTransfer: 2, width: 4, height: 2);
      collector.Slots.Add(new LogisticsSlotSnapshot("Wood", 25, 50));
      collector.Slots.Add(new LogisticsSlotSnapshot("Iron", 10, 30));

      var demand = new LogisticsContainerSnapshot
      {
        CrateId = "demand_1",
        Position = new Vector3(5f, 0f, 0f),
        Width = 4,
        Height = 2,
        Settings = new LogisticsCrateSettings
        {
          Role = LogisticsCrateRole.Demand,
          Enabled = true,
          TransferRadiusOverride = 15f,
          StacksPerTransferOverride = 2,
          ItemRules = new List<LogisticsItemRule>
          {
            new("Wood", 50),
            new("Iron", 50)
          }
        }
      };

      var crates = new Dictionary<string, LogisticsContainerSnapshot>
      {
        [collector.CrateId] = collector,
        [demand.CrateId] = demand
      };
      var grid = new LogisticsSpatialGrid();
      grid.Upsert(collector.CrateId, collector.Position);
      grid.Upsert(demand.CrateId, demand.Position);

      var planner = new LogisticsTransferPlanner();
      var orders = new List<LogisticsTransferOrder>();
      planner.PlanTransfers(crates, grid, LogisticsGlobalDefaults.CreateDefault(), 100.0, 10, orders);

      // Default: ActAsSupplyCrate=true & empty ItemRules => supplies all pulled items
      Assert.That(orders.Count, Is.EqualTo(2));

      // With SupplyAllItems=false & explicit Supply ItemRules => only supplies matching rule
      collector.Settings.SupplyAllItems = false;
      collector.Settings.ItemRules.Add(new LogisticsItemRule("Iron", 0, minReserve: 2));
      planner.PlanTransfers(crates, grid, LogisticsGlobalDefaults.CreateDefault(), 200.0, 10, orders);
      Assert.That(orders.Count, Is.EqualTo(1));
      Assert.That(orders[0].ItemPrefabName, Is.EqualTo("Iron"));
      Assert.That(orders[0].Count, Is.EqualTo(8));

      // With ActAsSupplyCrate=false => exports nothing
      collector.Settings.ActAsSupplyCrate = false;
      planner.PlanTransfers(crates, grid, LogisticsGlobalDefaults.CreateDefault(), 300.0, 10, orders);
      Assert.That(orders, Is.Empty);
    }

    [Test]
    public void PrefabNames_AndPullFilterHelpers_HandleCollectorRole()
    {
      Assert.That(LogisticsPrefabNames.GetPrefabNameForRole(LogisticsCrateRole.Collector),
        Is.EqualTo(LogisticsPrefabNames.CollectorCrate));
      Assert.That(LogisticsPrefabNames.TryGetRoleFromPrefabName(LogisticsPrefabNames.CollectorCrate + "(Clone)", out var role),
        Is.True);
      Assert.That(role, Is.EqualTo(LogisticsCrateRole.Collector));

      var settings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Collector };
      Assert.That(settings.AddPullFilterItem("Wood"), Is.True);
      Assert.That(settings.AddPullFilterItem("Wood"), Is.False);
      Assert.That(settings.AddPullFilterItem("  "), Is.False);
      Assert.That(settings.RemovePullFilterItem("Wood"), Is.True);
      Assert.That(settings.RemovePullFilterItem("Wood"), Is.False);
      settings.AddPullFilterItem("Iron");
      var clone = settings.Clone();
      Assert.That(clone.PullFilterItems, Is.EquivalentTo(new[] { "Iron" }));
      settings.ClearPullFilterItems();
      Assert.That(settings.PullFilterItems, Is.Empty);
    }

    [Test]
    public void ComputePullDurationSeconds_ScalesWithDistanceAndClamps()
    {
      // Null defaults use standard defaults (0.35 + 0.08 * dist)
      Assert.That(LogisticsVacuumPlanner.ComputePullDurationSeconds(null, 0f), Is.EqualTo(0.35f).Within(1e-4f));
      Assert.That(LogisticsVacuumPlanner.ComputePullDurationSeconds(null, 10f), Is.EqualTo(1.15f).Within(1e-4f));
      Assert.That(LogisticsVacuumPlanner.ComputePullDurationSeconds(null, 30f), Is.EqualTo(2.75f).Within(1e-4f));

      // Clamped to MaxPullDurationSeconds
      Assert.That(LogisticsVacuumPlanner.ComputePullDurationSeconds(null, 500f),
        Is.EqualTo(LogisticsVacuumPlanner.MaxPullDurationSeconds).Within(1e-4f));

      // Clamped to MinPullDurationSeconds
      var tiny = new LogisticsGlobalDefaults
      {
        CollectorBasePullDurationSeconds = 0f,
        CollectorPullDurationPerMeterSeconds = 0f
      };
      Assert.That(LogisticsVacuumPlanner.ComputePullDurationSeconds(tiny, 5f),
        Is.EqualTo(LogisticsVacuumPlanner.MinPullDurationSeconds).Within(1e-4f));

      // NaN / negative inputs fall back safely
      var invalid = new LogisticsGlobalDefaults
      {
        CollectorBasePullDurationSeconds = float.NaN,
        CollectorPullDurationPerMeterSeconds = -1f
      };
      Assert.That(LogisticsVacuumPlanner.ComputePullDurationSeconds(invalid, -10f), Is.EqualTo(0.35f).Within(1e-4f));
      Assert.That(LogisticsVacuumPlanner.ComputePullDurationSeconds(invalid, float.NaN), Is.EqualTo(0.35f).Within(1e-4f));
    }
  }
}
