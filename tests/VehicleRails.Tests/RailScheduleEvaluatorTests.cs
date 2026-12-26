using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem
{
  [TestFixture]
  public class RailScheduleEvaluatorTests
  {
    private static readonly long BaseTicks = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc).Ticks;

    private static long AddSeconds(long ticks, float seconds) =>
      ticks + TimeSpan.FromSeconds(seconds).Ticks;

    private static RailNetworkSimulationCore CreateTwoStationSim(out RailCarState car)
    {
      var sim = new RailNetworkSimulationCore();
      sim.Graph.AddOrUpdateStation(new VehicleStationData("stA", "Alpha", Vector3.zero), out _);
      sim.Graph.AddOrUpdateStation(new VehicleStationData("stB", "Beta", new Vector3(100f, 0f, 0f)), out _);
      sim.Graph.AddOrUpdateLine(
        "lineAB",
        "stA",
        "stB",
        new List<Vector3> { new(33f, 0f, 0f), new(66f, 0f, 0f) },
        out _,
        out _);

      car = new RailCarState
      {
        CarId = "car1",
        Name = "Express",
        CurrentStationId = "stA",
        Status = RailCarStatus.Docked,
        OnboardEitr = 500f,
        OnboardEitrCapacity = 500f
      };
      sim.RegisterOrUpdateCar(car);
      return sim;
    }

    [Test]
    public void StubLogisticsProvider_ReturnsZeroWhenUnavailable_AndValuesWhenEnabled()
    {
      var stub = new StubRailLogisticsQueryProvider(false);
      stub.SetStationSupply("stA", "default", "Wood", new RailLogisticsItemSummary { AvailableCount = 50 });
      stub.SetStationDemand("stB", "default", "Wood", new RailLogisticsItemSummary { UnmetDemandCount = 30 });
      stub.SetCarCargo("car1", "default", "Wood", new RailLogisticsItemSummary { AvailableCount = 20, TotalCapacity = 50, FillRatio = 0.4f });

      Assert.That(stub.IsLogisticsAvailable, Is.False);
      Assert.That(stub.QueryStationSupply("stA", "default", "Wood").AvailableCount, Is.EqualTo(0));
      Assert.That(stub.QueryStationDemand("stB", "default", "Wood").UnmetDemandCount, Is.EqualTo(0));
      Assert.That(stub.QueryCarCargo("car1", "default", "Wood").AvailableCount, Is.EqualTo(0));

      stub.IsLogisticsAvailable = true;
      Assert.That(stub.QueryStationSupply("stA", "default", "Wood").AvailableCount, Is.EqualTo(50));
      Assert.That(stub.QueryStationDemand("stB", "default", "Wood").UnmetDemandCount, Is.EqualTo(30));
      Assert.That(stub.QueryCarCargo("car1", "default", "Wood").AvailableCount, Is.EqualTo(20));
      Assert.That(stub.QueryStationSupply("missing", "", null).AvailableCount, Is.EqualTo(0));

      stub.Clear();
      Assert.That(stub.QueryStationSupply("stA", "default", "Wood").AvailableCount, Is.EqualTo(0));
    }

    [Test]
    public void ScheduleModels_NormalizeAndClone_SanitizesInvalidValues()
    {
      var cfg = new RailScheduleConfig
      {
        EnableRailScheduling = true,
        ScheduleEvaluationIntervalSeconds = float.NaN,
        DefaultMinDwellSeconds = -5f,
        DefaultMaxDwellSeconds = float.PositiveInfinity,
        DispatchCooldownSeconds = -1f
      };
      cfg.Sanitize();
      Assert.That(cfg.ScheduleEvaluationIntervalSeconds, Is.EqualTo(0.25f));
      Assert.That(cfg.DefaultMinDwellSeconds, Is.EqualTo(0f));
      Assert.That(cfg.DefaultMaxDwellSeconds, Is.EqualTo(0f));
      Assert.That(cfg.DispatchCooldownSeconds, Is.EqualTo(0f));

      var schedule = new RailPlatformSchedule
      {
        Enabled = true,
        ChannelId = "  ",
        ActiveStopIndex = 99,
        Stops = new List<RailScheduleStop>
        {
          null!,
          new RailScheduleStop { StationId = "  " },
          new RailScheduleStop
          {
            StationId = " stA ",
            MinDwellSeconds = 20f,
            MaxDwellSeconds = 5f,
            Conditions = new List<RailScheduleCondition>
            {
              null!,
              new RailScheduleCondition
              {
                Type = RailScheduleConditionType.OnboardCargoFull,
                ItemPrefabName = " Wood ",
                ThresholdCount = -3,
                FillRatioThreshold = float.NaN,
                DurationSeconds = -10f,
                DayFractionStart = float.NaN,
                DayFractionEnd = 2.5f
              }
            }
          }
        }
      };

      var cloned = schedule.Clone();
      cloned.Normalize();

      Assert.That(cloned.ChannelId, Is.EqualTo("default"));
      Assert.That(cloned.Stops.Count, Is.EqualTo(1));
      Assert.That(cloned.ActiveStopIndex, Is.EqualTo(0));
      Assert.That(cloned.Stops[0].StationId, Is.EqualTo("stA"));
      Assert.That(cloned.Stops[0].MaxDwellSeconds, Is.EqualTo(20f));
      Assert.That(cloned.Stops[0].Conditions.Count, Is.EqualTo(1));
      Assert.That(cloned.Stops[0].Conditions[0].ItemPrefabName, Is.EqualTo("Wood"));
      Assert.That(cloned.Stops[0].Conditions[0].ThresholdCount, Is.EqualTo(1));
      Assert.That(cloned.Stops[0].Conditions[0].FillRatioThreshold, Is.EqualTo(0.95f));
      Assert.That(cloned.Stops[0].Conditions[0].DurationSeconds, Is.EqualTo(0f));
      Assert.That(cloned.Stops[0].Conditions[0].DayFractionStart, Is.EqualTo(0f));
      Assert.That(cloned.Stops[0].Conditions[0].DayFractionEnd, Is.EqualTo(1f));
    }

    [Test]
    public void EvaluateCar_Guards_DisabledInactiveManualPausedAndCooldown()
    {
      var car = new RailCarState { CarId = "c1", CurrentStationId = "stA", Status = RailCarStatus.Docked };
      var cfg = RailScheduleConfig.Default;

      cfg.EnableRailScheduling = false;
      Assert.That(RailScheduleEvaluator.EvaluateCar(car, BaseTicks, 0.5f, in cfg, null).ShouldDispatch, Is.False);

      cfg.EnableRailScheduling = true;
      Assert.That(RailScheduleEvaluator.EvaluateCar(car, BaseTicks, 0.5f, in cfg, null).ShouldDispatch, Is.False);

      car.Schedule.Enabled = true;
      car.Schedule.ManualOverridePaused = true;
      Assert.That(RailScheduleEvaluator.EvaluateCar(car, BaseTicks, 0.5f, in cfg, null).ShouldDispatch, Is.False);

      car.Schedule.ManualOverridePaused = false;
      Assert.That(RailScheduleEvaluator.EvaluateCar(car, BaseTicks, 0.5f, in cfg, null).ShouldDispatch, Is.False);

      car.Schedule.Stops.Add(new RailScheduleStop { StationId = "stA", MinDwellSeconds = 0f });
      car.Schedule.Stops.Add(new RailScheduleStop { StationId = "stB", MinDwellSeconds = 0f });

      car.Status = RailCarStatus.Moving;
      Assert.That(RailScheduleEvaluator.EvaluateCar(car, BaseTicks, 0.5f, in cfg, null).ShouldDispatch, Is.False);

      car.Status = RailCarStatus.Docked;
      car.CurrentStationId = string.Empty;
      Assert.That(RailScheduleEvaluator.EvaluateCar(car, BaseTicks, 0.5f, in cfg, null).ShouldDispatch, Is.False);

      car.CurrentStationId = "stA";
      car.Schedule.LastDispatchTicks = BaseTicks;
      var cooldownRes = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 2f), 0.5f, in cfg, null);
      Assert.That(cooldownRes.ShouldDispatch, Is.False);
      Assert.That(cooldownRes.StatusReason, Does.Contain("cooldown"));
    }

    [Test]
    public void TimetableLoop_RespectsMinDwell_TimeElapsed_AndMaxDwellTimeout()
    {
      var car = new RailCarState
      {
        CarId = "c1",
        CurrentStationId = "stA",
        Status = RailCarStatus.Docked,
        Schedule = new RailPlatformSchedule
        {
          Enabled = true,
          Mode = RailScheduleMode.TimetableLoop,
          DockedSinceTicks = BaseTicks,
          Stops = new List<RailScheduleStop>
          {
            new RailScheduleStop
            {
              StationId = "stA",
              MinDwellSeconds = 10f,
              MaxDwellSeconds = 60f,
              Conditions = new List<RailScheduleCondition>
              {
                new RailScheduleCondition { Type = RailScheduleConditionType.TimeElapsed, DurationSeconds = 30f }
              }
            },
            new RailScheduleStop { StationId = "stB", MinDwellSeconds = 5f, MaxDwellSeconds = 60f }
          }
        }
      };

      var cfg = RailScheduleConfig.Default;
      // Before MinDwell
      var r1 = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 5f), 0.5f, in cfg, null);
      Assert.That(r1.ShouldDispatch, Is.False);
      Assert.That(r1.StatusReason, Does.Contain("Dwelling"));

      // After MinDwell but before TimeElapsed
      var r2 = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 15f), 0.5f, in cfg, null);
      Assert.That(r2.ShouldDispatch, Is.False);
      Assert.That(r2.StatusReason, Does.Contain("Waiting"));

      // After TimeElapsed
      var r3 = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 31f), 0.5f, in cfg, null);
      Assert.That(r3.ShouldDispatch, Is.True);
      Assert.That(r3.TargetStationId, Is.EqualTo("stB"));
      Assert.That(r3.NextStopIndex, Is.EqualTo(1));
    }

    [Test]
    public void TimeOfDayWindow_SupportsNormalAndMidnightWrapAround()
    {
      Assert.That(RailScheduleEvaluator.IsWithinDayFractionWindow(0.5f, 0.25f, 0.75f), Is.True);
      Assert.That(RailScheduleEvaluator.IsWithinDayFractionWindow(0.1f, 0.25f, 0.75f), Is.False);
      // Wrap around midnight (0.85 -> 0.15)
      Assert.That(RailScheduleEvaluator.IsWithinDayFractionWindow(0.95f, 0.85f, 0.15f), Is.True);
      Assert.That(RailScheduleEvaluator.IsWithinDayFractionWindow(0.05f, 0.85f, 0.15f), Is.True);
      Assert.That(RailScheduleEvaluator.IsWithinDayFractionWindow(0.50f, 0.85f, 0.15f), Is.False);
      Assert.That(RailScheduleEvaluator.IsWithinDayFractionWindow(float.NaN, 0f, 1f), Is.False);
    }

    [Test]
    public void DemandShuttle_EvaluatesSupplyDemandCargo_AndRequireLogisticsIdle()
    {
      var stub = new StubRailLogisticsQueryProvider(true);
      var car = new RailCarState
      {
        CarId = "c1",
        CurrentStationId = "stA",
        Status = RailCarStatus.Docked,
        Schedule = new RailPlatformSchedule
        {
          Enabled = true,
          Mode = RailScheduleMode.DemandShuttle,
          ChannelId = "iron",
          DockedSinceTicks = BaseTicks,
          Stops = new List<RailScheduleStop>
          {
            new RailScheduleStop
            {
              StationId = "stB",
              MinDwellSeconds = 0f,
              MaxDwellSeconds = 120f,
              RequireLogisticsIdle = true,
              Combinator = RailConditionCombinator.All,
              Conditions = new List<RailScheduleCondition>
              {
                new RailScheduleCondition { Type = RailScheduleConditionType.StationSupplyAvailable, ItemPrefabName = "IronScrap", ThresholdCount = 10 },
                new RailScheduleCondition { Type = RailScheduleConditionType.StationDemandActive, ItemPrefabName = "IronScrap", ThresholdCount = 10 },
                new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoAtLeast, ItemPrefabName = "IronScrap", ThresholdCount = 5 }
              }
            }
          }
        }
      };

      var cfg = RailScheduleConfig.Default;
      // Active transfer blocks departure while below MaxDwellSeconds
      stub.SetCarCargo("c1", "iron", null, new RailLogisticsItemSummary { HasActiveTransfer = true });
      var activeTransfer = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 5f), 0.5f, in cfg, stub);
      Assert.That(activeTransfer.ShouldDispatch, Is.False);
      Assert.That(activeTransfer.StatusReason, Does.Contain("transfer"));

      // Clear active transfer, satisfy supply + demand + cargo
      stub.SetCarCargo("c1", "iron", null, new RailLogisticsItemSummary { HasActiveTransfer = false });
      stub.SetStationSupply("stA", "iron", "IronScrap", new RailLogisticsItemSummary { AvailableCount = 20 });
      stub.SetStationDemand("stB", "iron", "IronScrap", new RailLogisticsItemSummary { UnmetDemandCount = 15 });
      stub.SetCarCargo("c1", "iron", "IronScrap", new RailLogisticsItemSummary { AvailableCount = 10, TotalCapacity = 20, FillRatio = 0.5f });

      var ready = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 10f), 0.5f, in cfg, stub);
      Assert.That(ready.ShouldDispatch, Is.True);
      Assert.That(ready.TargetStationId, Is.EqualTo("stB"));
    }

    [Test]
    public void AnyCombinator_AllowsTimeConditionWhenLogisticsStubbed()
    {
      var stub = new StubRailLogisticsQueryProvider(false);
      var car = new RailCarState
      {
        CarId = "c1",
        CurrentStationId = "stA",
        Status = RailCarStatus.Docked,
        Schedule = new RailPlatformSchedule
        {
          Enabled = true,
          Mode = RailScheduleMode.TimetableLoop,
          DockedSinceTicks = BaseTicks,
          Stops = new List<RailScheduleStop>
          {
            new RailScheduleStop
            {
              StationId = "stA",
              MinDwellSeconds = 0f,
              MaxDwellSeconds = 0f,
              Combinator = RailConditionCombinator.Any,
              Conditions = new List<RailScheduleCondition>
              {
                new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoFull, FillRatioThreshold = 0.9f },
                new RailScheduleCondition { Type = RailScheduleConditionType.TimeOfDayWindow, DayFractionStart = 0.4f, DayFractionEnd = 0.6f }
              }
            },
            new RailScheduleStop { StationId = "stB", MinDwellSeconds = 0f }
          }
        }
      };

      var cfg = RailScheduleConfig.Default;
      // Outside time window and logistics unavailable -> holds
      var hold = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 5f), 0.1f, in cfg, stub);
      Assert.That(hold.ShouldDispatch, Is.False);
      Assert.That(hold.StatusReason, Does.Contain("Logistics"));

      // Inside time window -> OR succeeds even though logistics is stubbed
      var go = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 5f), 0.5f, in cfg, stub);
      Assert.That(go.ShouldDispatch, Is.True);
      Assert.That(go.TargetStationId, Is.EqualTo("stB"));
    }

    [Test]
    public void OnboardCargoEmptyAndFull_EvaluateCorrectly()
    {
      var stub = new StubRailLogisticsQueryProvider(true);
      var car = new RailCarState { CarId = "c1", CurrentStationId = "stA", Status = RailCarStatus.Docked };

      stub.SetCarCargo("c1", "default", "Wood", new RailLogisticsItemSummary { AvailableCount = 0, TotalCapacity = 50, FillRatio = 0f });
      var emptyCond = new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoEmpty, ItemPrefabName = "Wood" };
      Assert.That(RailScheduleEvaluator.EvaluateCondition(car, "default", "stB", emptyCond, 10f, 0.5f, stub, out _), Is.True);

      stub.SetCarCargo("c1", "default", "Wood", new RailLogisticsItemSummary { AvailableCount = 50, TotalCapacity = 50, FillRatio = 1f });
      Assert.That(RailScheduleEvaluator.EvaluateCondition(car, "default", "stB", emptyCond, 10f, 0.5f, stub, out _), Is.False);

      var fullCond = new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoFull, ItemPrefabName = "Wood", FillRatioThreshold = 0.95f };
      Assert.That(RailScheduleEvaluator.EvaluateCondition(car, "default", "stB", fullCond, 10f, 0.5f, stub, out _), Is.True);
    }

    [Test]
    public void SimulationCore_ServerStep_DispatchesScheduledCar_AndManualStopPausesSchedule()
    {
      var sim = CreateTwoStationSim(out var car);
      var schedule = new RailPlatformSchedule
      {
        Enabled = true,
        Mode = RailScheduleMode.TimetableLoop,
        DockedSinceTicks = BaseTicks,
        Stops = new List<RailScheduleStop>
        {
          new RailScheduleStop { StationId = "stA", MinDwellSeconds = 5f, MaxDwellSeconds = 60f },
          new RailScheduleStop { StationId = "stB", MinDwellSeconds = 5f, MaxDwellSeconds = 60f }
        }
      };

      Assert.That(sim.UpdateCarSchedule("car1", schedule, BaseTicks), Is.True);

      var fuelCfg = RailFuelConfig.Default;
      var schedCfg = RailScheduleConfig.Default;

      // Step at +6s -> should auto-dispatch to stB (starts in ExitingDock)
      var changed = sim.ServerStep(AddSeconds(BaseTicks, 6f), 1f, 12f, 5f, in fuelCfg, scheduleConfig: schedCfg);
      Assert.That(changed, Is.True);
      Assert.That(car.Status, Is.EqualTo(RailCarStatus.ExitingDock));
      Assert.That(car.IsAutoDispatch, Is.True);
      Assert.That(car.Schedule.ActiveStopIndex, Is.EqualTo(1));

      // Manual stop pauses schedule
      Assert.That(sim.StopCar("car1", AddSeconds(BaseTicks, 8f)), Is.True);
      Assert.That(car.Schedule.ManualOverridePaused, Is.True);

      // Re-enabling schedule clears manual pause
      Assert.That(sim.SetCarScheduleEnabled("car1", true, AddSeconds(BaseTicks, 9f)), Is.True);
      Assert.That(car.Schedule.ManualOverridePaused, Is.False);

      // Disabling schedule sets disabled reason
      Assert.That(sim.SetCarScheduleEnabled("car1", false, AddSeconds(BaseTicks, 10f)), Is.True);
      Assert.That(car.Schedule.Enabled, Is.False);
    }

    [Test]
    public void EdgeCases_MaxDwellTimeout_StationAlignment_UnsatisfiedLogistics_AndEmptySchedule()
    {
      var empty = new RailPlatformSchedule { Stops = new List<RailScheduleStop>() };
      empty.Normalize();
      Assert.That(empty.ActiveStopIndex, Is.EqualTo(0));

      var badStop = new RailScheduleStop { StationId = "stA", MinDwellSeconds = float.NaN, MaxDwellSeconds = -5f };
      badStop.Normalize();
      Assert.That(badStop.MinDwellSeconds, Is.EqualTo(0f));
      Assert.That(badStop.MaxDwellSeconds, Is.EqualTo(0f));

      var stub = new StubRailLogisticsQueryProvider(true);
      var car = new RailCarState
      {
        CarId = "c1",
        CurrentStationId = "stB",
        Status = RailCarStatus.Docked,
        Schedule = new RailPlatformSchedule
        {
          Enabled = true,
          Mode = RailScheduleMode.TimetableLoop,
          ActiveStopIndex = 99, // out of range -> aligns to stB
          DockedSinceTicks = 0, // auto-initialized
          Stops = new List<RailScheduleStop>
          {
            new RailScheduleStop { StationId = "stA", MinDwellSeconds = 0f, MaxDwellSeconds = 10f },
            new RailScheduleStop
            {
              StationId = "stB",
              MinDwellSeconds = 0f,
              MaxDwellSeconds = 10f,
              Conditions = new List<RailScheduleCondition>
              {
                new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoAtLeast, ItemPrefabName = "Wood", ThresholdCount = 100 }
              }
            }
          }
        }
      };

      var cfg = RailScheduleConfig.Default;
      // First eval initializes DockedSinceTicks and holds on unsatisfied cargo
      var r1 = RailScheduleEvaluator.EvaluateCar(car, BaseTicks, 0.5f, in cfg, stub);
      Assert.That(r1.ShouldDispatch, Is.False);
      Assert.That(car.Schedule.DockedSinceTicks, Is.EqualTo(BaseTicks));

      // After MaxDwellSeconds (10s), forces departure to stA
      var r2 = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 12f), 0.5f, in cfg, stub);
      Assert.That(r2.ShouldDispatch, Is.True);
      Assert.That(r2.TargetStationId, Is.EqualTo("stA"));

      // Single-stop TimetableLoop holds because next stop is current station
      car.Schedule.Stops.RemoveAt(0);
      car.Schedule.ActiveStopIndex = 0;
      var rSingle = RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 15f), 0.5f, in cfg, stub);
      Assert.That(rSingle.ShouldDispatch, Is.False);

      // DemandShuttle skips current station and holds when supply/demand/cargoFull unsatisfied
      car.Schedule.Mode = RailScheduleMode.DemandShuttle;
      car.Schedule.Stops = new List<RailScheduleStop>
      {
        new RailScheduleStop { StationId = "stB", MinDwellSeconds = 0f, MaxDwellSeconds = 0f },
        new RailScheduleStop
        {
          StationId = "stA",
          MinDwellSeconds = 0f,
          MaxDwellSeconds = 0f,
          Conditions = new List<RailScheduleCondition>
          {
            new RailScheduleCondition { Type = RailScheduleConditionType.StationSupplyAvailable, ItemPrefabName = "Wood", ThresholdCount = 10 }
          }
        }
      };
      Assert.That(RailScheduleEvaluator.EvaluateCar(car, AddSeconds(BaseTicks, 15f), 0.5f, in cfg, stub).ShouldDispatch, Is.False);

      var demandCond = new RailScheduleCondition { Type = RailScheduleConditionType.StationDemandActive, ItemPrefabName = "Wood", ThresholdCount = 10 };
      Assert.That(RailScheduleEvaluator.EvaluateCondition(car, "default", "stA", demandCond, 10f, 0.5f, stub, out _), Is.False);

      var fullCond = new RailScheduleCondition { Type = RailScheduleConditionType.OnboardCargoFull, FillRatioThreshold = 0.9f };
      Assert.That(RailScheduleEvaluator.EvaluateCondition(car, "default", "stA", fullCond, 10f, 0.5f, stub, out _), Is.False);

      var unknownCond = new RailScheduleCondition { Type = (RailScheduleConditionType)999 };
      Assert.That(RailScheduleEvaluator.EvaluateCondition(car, "default", "stA", unknownCond, 10f, 0.5f, stub, out _), Is.False);
    }

    [Test]
    public void DockStackAndProximityAvoidance_OnlyOffsetsUpward_AndSeparatesOverlappingCars()
    {
      var cars = new List<RailCarState>
      {
        new RailCarState { CarId = "car_a", CurrentStationId = "stA", Status = RailCarStatus.Docked, CarBoundsHeight = 4f },
        new RailCarState { CarId = "car_b", CurrentStationId = "stA", Status = RailCarStatus.Docked, CarBoundsHeight = 5f },
        new RailCarState { CarId = "car_c", CurrentStationId = "stB", Status = RailCarStatus.Docked, CarBoundsHeight = 4f },
        new RailCarState { CarId = "car_d", CurrentStationId = "stA", Status = RailCarStatus.Moving, CarBoundsHeight = 4f }
      };

      // Empty station or null cars -> 0
      Assert.That(RailPassingResolver.ComputeDockStackVerticalOffset("car_a", 4f, "", cars, 6f), Is.EqualTo(0f));
      Assert.That(RailPassingResolver.ComputeDockStackVerticalOffset("car_a", 4f, "stA", null, 6f), Is.EqualTo(0f));

      // Lowest CarId stays at baseline dock (0f — never negative/underground/underwater)
      Assert.That(RailPassingResolver.ComputeDockStackVerticalOffset("car_a", 4f, "stA", cars, 6f), Is.EqualTo(0f));
      // Second docked car stacks cleanly upward above car_a (car_a height 4 + padding 6 = 10)
      Assert.That(RailPassingResolver.ComputeDockStackVerticalOffset("car_b", 5f, "stA", cars, 6f), Is.EqualTo(10f));
      // Brand-new spawn (empty subjectCarId) stacks above both car_a (4+6=10) and car_b (5+6=11) => 21
      var newSpawnOffset = RailPassingResolver.ComputeDockStackVerticalOffset(string.Empty, 4f, "stA", cars, 6f);
      Assert.That(newSpawnOffset, Is.EqualTo(21f));
      // Growing car_a height pushes car_b higher dynamically
      cars[0].CarBoundsHeight = 9f;
      Assert.That(RailPassingResolver.ComputeDockStackVerticalOffset("car_b", 5f, "stA", cars, RailPassingResolver.DefaultDockStackPadding),
        Is.EqualTo(9f + RailPassingResolver.DefaultDockStackPadding).Within(0.001f));

      // Proximity avoidance: moving car approaching docked car rises upward; docked car stays at 0
      var others = new List<RailCarProximitySnapshot>
      {
        new RailCarProximitySnapshot { CarId = "car_a", Position = Vector3.zero, CarBoundsHeight = 4f, IsMoving = false },
        new RailCarProximitySnapshot { CarId = "car_b", Position = new Vector3(100f, 0f, 0f), CarBoundsHeight = 4f, IsMoving = true }
      };

      Assert.That(RailPassingResolver.ComputeWorldProximityVerticalOffset("car_a", Vector3.zero, 4f, false, null, 40f, 6f), Is.EqualTo(0f));
      // Docked car_a does not yield to moving car_b
      Assert.That(RailPassingResolver.ComputeWorldProximityVerticalOffset("car_a", Vector3.zero, 4f, false, others, 40f, 6f), Is.EqualTo(0f));
      // Docked car_z overlapping docked car_a uses lower car height (4) + dock padding (1.5) = 5.5
      var dockedOverlapOffset = RailPassingResolver.ComputeWorldProximityVerticalOffset("car_z", Vector3.zero, 10f, false, others, 40f, RailPassingResolver.DefaultDockStackPadding);
      Assert.That(dockedOverlapOffset, Is.EqualTo(4f + RailPassingResolver.DefaultDockStackPadding).Within(0.01f));
      // Moving car_z right next to docked car_a rises upward by full clearance (4 + 6 = 10)
      var fullOffset = RailPassingResolver.ComputeWorldProximityVerticalOffset("car_z", Vector3.zero, 4f, true, others, 40f, 6f);
      Assert.That(fullOffset, Is.EqualTo(10f).Within(0.01f));
      // Moving car_z halfway inside encounter distance rises smoothly (> 0, < 10)
      var midOffset = RailPassingResolver.ComputeWorldProximityVerticalOffset("car_z", new Vector3(20f, 0f, 0f), 4f, true, others, 40f, 6f);
      Assert.That(midOffset, Is.GreaterThan(0f).And.LessThan(10f));
    }

    [Test]
    public void StationDockOffset_AppliesPerVehicleOffsetOnTopOfUniversalStationOffset()
    {
      var station = new VehicleStationData(
        "stA",
        "Alpha",
        new Vector3(10f, 2f, 20f),
        dockYawDegrees: 90f,
        dockOffset: new Vector3(5f, 1f, 0f));

      // Universal dock position (yaw 90 deg: local +X rotates to world -Z)
      var baseDock = station.GetDockWorldPosition();
      Assert.That(baseDock.x, Is.EqualTo(10f).Within(0.01f));
      Assert.That(baseDock.y, Is.EqualTo(3f).Within(0.01f));
      Assert.That(baseDock.z, Is.EqualTo(15f).Within(0.01f));

      // Per-vehicle local offset (2, 3, 4) added on top of universal (5, 1, 0) => total (7, 4, 4)
      // At yaw 90 deg: rotatedX = 7*0 + 4*1 = 4, rotatedZ = -7*1 + 4*0 = -7
      var customDock = station.GetDockWorldPosition(new Vector3(2f, 3f, 4f));
      Assert.That(customDock.x, Is.EqualTo(14f).Within(0.01f));
      Assert.That(customDock.y, Is.EqualTo(6f).Within(0.01f));
      Assert.That(customDock.z, Is.EqualTo(13f).Within(0.01f));

      // Non-finite per-vehicle offset falls back cleanly to universal dock position
      var nanDock = station.GetDockWorldPosition(new Vector3(float.NaN, 1f, 0f));
      Assert.That(nanDock, Is.EqualTo(baseDock));

      // Driver core uses car.StationDockOffset when docked and defaults to universal position when zero
      var graph = new RailNetworkGraph();
      graph.AddOrUpdateStation(station, out _);
      var driver = new RailCarMovementDriverCore();

      var car1 = new RailCarState { CarId = "car1", CurrentStationId = "stA", Status = RailCarStatus.Docked };
      Assert.That(driver.TryStep(car1, graph, 0, 0.02f, null, 40f, 6f, 90f, out var out1), Is.True);
      Assert.That(out1.Position.x, Is.EqualTo(baseDock.x).Within(0.01f));
      Assert.That(out1.Position.y, Is.EqualTo(baseDock.y).Within(0.01f));
      Assert.That(out1.Position.z, Is.EqualTo(baseDock.z).Within(0.01f));

      var car2 = new RailCarState
      {
        CarId = "car2",
        CurrentStationId = "stA",
        Status = RailCarStatus.Docked,
        StationDockOffset = new Vector3(2f, 3f, 4f)
      };
      Assert.That(driver.TryStep(car2, graph, 0, 0.02f, null, 40f, 6f, 90f, out var out2), Is.True);
      Assert.That(out2.Position.x, Is.EqualTo(customDock.x).Within(0.01f));
      Assert.That(out2.Position.y, Is.EqualTo(customDock.y).Within(0.01f));
      Assert.That(out2.Position.z, Is.EqualTo(customDock.z).Within(0.01f));
    }

    [Test]
    public void EvaluateCar_PreservesDispatchFailureReasonDuringCooldown()
    {
      var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
      var cfg = new RailScheduleConfig
      {
        EnableRailScheduling = true,
        DispatchCooldownSeconds = 5f,
        ScheduleEvaluationIntervalSeconds = 1f
      };

      var car = new RailCarState
      {
        CarId = "c1",
        CurrentStationId = "stA",
        Status = RailCarStatus.Docked,
        Schedule = new RailPlatformSchedule
        {
          Enabled = true,
          Mode = RailScheduleMode.TimetableLoop,
          LastDispatchTicks = t0,
          LastStatusReason = "Dispatch failed: Automated travel requires 10.0 Eitr",
          Stops = new List<RailScheduleStop>
          {
            new() { StationId = "stA", MinDwellSeconds = 2f },
            new() { StationId = "stB", MinDwellSeconds = 2f }
          }
        }
      };

      var res1 = RailScheduleEvaluator.EvaluateCar(car, t0 + TimeSpan.FromSeconds(2).Ticks, 0.5f, in cfg, null);
      Assert.That(res1.ShouldDispatch, Is.False);
      Assert.That(res1.StatusReason, Is.EqualTo("Dispatch failed: Automated travel requires 10.0 Eitr (retry in 3s)"));

      // Subsequent tick during cooldown updates countdown cleanly without duplicating "(retry in ...)"
      car.Schedule.LastStatusReason = res1.StatusReason;
      var res2 = RailScheduleEvaluator.EvaluateCar(car, t0 + TimeSpan.FromSeconds(4).Ticks, 0.5f, in cfg, null);
      Assert.That(res2.ShouldDispatch, Is.False);
      Assert.That(res2.StatusReason, Is.EqualTo("Dispatch failed: Automated travel requires 10.0 Eitr (retry in 1s)"));
    }
  }
}
