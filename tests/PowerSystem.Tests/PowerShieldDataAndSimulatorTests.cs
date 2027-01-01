using System.Collections.Generic;
using NUnit.Framework;
using PowerSystem.Compute;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using UnityEngine;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Tests;

[TestFixture]
[NonParallelizable]
public class PowerShieldDataAndSimulatorTests
{
  [SetUp]
  public void SetUp()
  {
    ResetDefaults();
  }

  [TearDown]
  public void TearDown()
  {
    ResetDefaults();
  }

  private static void ResetDefaults()
  {
    PowerShieldGeneratorData.TransferRatePerSecondDefault = PowerShieldGeneratorData.DefaultTransferRatePerSecond;
    PowerShieldGeneratorData.DomeRadiusBonusDefault = PowerShieldGeneratorData.DefaultDomeRadiusBonus;
    PowerShieldGeneratorData.HealthCapacityBonusDefault = PowerShieldGeneratorData.DefaultHealthCapacityBonus;

    PowerShieldEmitterData.OverloadCooldownSecondsDefault = PowerShieldEmitterData.DefaultOverloadCooldownSeconds;
    PowerShieldEmitterData.BaseHealthDefault = PowerShieldEmitterData.DefaultBaseHealth;
    PowerShieldEmitterData.EnergyPerHealthPointDefault = PowerShieldEmitterData.DefaultEnergyPerHealthPoint;
    PowerShieldEmitterData.DomeMinRadiusDefault = PowerShieldEmitterData.DefaultDomeMinRadius;
    PowerShieldEmitterData.DomeBaseMaxRadiusDefault = PowerShieldEmitterData.DefaultDomeBaseMaxRadius;
    PowerShieldEmitterData.DomeRadiusBonusPerGeneratorDefault = PowerShieldEmitterData.DefaultDomeRadiusBonusPerGenerator;
    PowerShieldEmitterData.DomeRadiusBonusPerNearbyEmitterDefault = PowerShieldEmitterData.DefaultDomeRadiusBonusPerNearbyEmitter;
    PowerShieldEmitterData.DomeHardMaxRadiusDefault = PowerShieldEmitterData.DefaultDomeHardMaxRadius;
    PowerShieldEmitterData.DomeUpkeepPerMeterDefault = PowerShieldEmitterData.DefaultDomeUpkeepPerMeter;
    PowerShieldEmitterData.RectangleUpkeepPerSquareMeterDefault = PowerShieldEmitterData.DefaultRectangleUpkeepPerSquareMeter;
    PowerShieldEmitterData.CustomUpkeepPerSquareMeterDefault = PowerShieldEmitterData.DefaultCustomUpkeepPerSquareMeter;
    PowerShieldEmitterData.AttackModeDefault = PowerShieldAttackMode.BlockBothSides;
    PowerShieldEmitterData.NearbyEmitterSupportRangeDefault = PowerShieldEmitterData.DefaultNearbyEmitterSupportRange;
  }

  [Test]
  public void ShieldGeneratorData_HandlesPropertiesTransferRateAndInactiveGuards()
  {
    var gen = new PowerShieldGeneratorData();
    Assert.That(gen.GetEffectiveTransferRatePerSecond(), Is.EqualTo(PowerShieldGeneratorData.DefaultTransferRatePerSecond));

    gen.SetTransferRate(25f);
    Assert.That(gen.TransferRatePerSecond, Is.EqualTo(25f));
    gen.SetTransferRate(25f); // idempotent
    gen.SetTransferRate(-5f);
    Assert.That(gen.TransferRatePerSecond, Is.EqualTo(0f));
    gen.SetTransferRate(float.NaN);
    Assert.That(gen.TransferRatePerSecond, Is.EqualTo(0f));
    gen.SetTransferRate(float.PositiveInfinity);
    Assert.That(gen.TransferRatePerSecond, Is.EqualTo(0f));

    gen.SetTransferRate(30f);
    gen.SetActive(false);
    Assert.That(gen.GetEffectiveTransferRatePerSecond(), Is.EqualTo(0f));

    gen.SetActive(true);
    gen.IsValid = false;
    Assert.That(gen.GetEffectiveTransferRatePerSecond(), Is.EqualTo(0f));

    PowerShieldGeneratorData.TransferRatePerSecondDefault = float.NaN;
    PowerShieldGeneratorData.DomeRadiusBonusDefault = -2f;
    PowerShieldGeneratorData.HealthCapacityBonusDefault = float.PositiveInfinity;
    gen.OnPropertiesUpdate();
    Assert.Multiple(() =>
    {
      Assert.That(gen.TransferRatePerSecond, Is.EqualTo(PowerShieldGeneratorData.DefaultTransferRatePerSecond));
      Assert.That(gen.DomeRadiusBonus, Is.EqualTo(PowerShieldGeneratorData.DefaultDomeRadiusBonus));
      Assert.That(gen.HealthCapacityBonus, Is.EqualTo(PowerShieldGeneratorData.DefaultHealthCapacityBonus));
    });
  }

  [Test]
  public void ShieldEmitterData_ResolvesTypesConfiguresDimensionsAndClampsInputs()
  {
    Assert.Multiple(() =>
    {
      Assert.That(PowerShieldEmitterData.ResolveTypeFromPrefabHash(PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome)), Is.EqualTo(PowerShieldType.Dome));
      Assert.That(PowerShieldEmitterData.ResolveTypeFromPrefabHash(PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4)), Is.EqualTo(PowerShieldType.Rectangle4x4));
      Assert.That(PowerShieldEmitterData.ResolveTypeFromPrefabHash(PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8)), Is.EqualTo(PowerShieldType.Rectangle8x8));
      Assert.That(PowerShieldEmitterData.ResolveTypeFromPrefabHash(PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom)), Is.EqualTo(PowerShieldType.Custom));
      Assert.That(PowerShieldEmitterData.ResolveTypeFromPrefabHash(99999), Is.EqualTo(PowerShieldType.Dome));
    });

    var rect4 = new PowerShieldEmitterData();
    rect4.ConfigureForType(PowerShieldType.Rectangle4x4);
    Assert.Multiple(() =>
    {
      Assert.That(rect4.PanelWidth, Is.EqualTo(4f));
      Assert.That(rect4.PanelHeight, Is.EqualTo(4f));
      Assert.That(rect4.ComputeUpkeepPerSecond(), Is.EqualTo(16f * PowerShieldEmitterData.DefaultRectangleUpkeepPerSquareMeter).Within(0.001f));
    });

    var rect8 = new PowerShieldEmitterData();
    rect8.ConfigureForType(PowerShieldType.Rectangle8x8);
    Assert.That(rect8.PanelWidth, Is.EqualTo(8f));
    Assert.That(rect8.PanelHeight, Is.EqualTo(8f));
    rect8.SetPanelDimensions(10f, 12f);
    Assert.That(rect8.PanelWidth, Is.EqualTo(10f));
    Assert.That(rect8.PanelHeight, Is.EqualTo(12f));
    rect8.SetPanelDimensions(float.NaN, 5f); // ignored
    Assert.That(rect8.PanelWidth, Is.EqualTo(10f));

    var custom = new PowerShieldEmitterData();
    custom.ConfigureForType(PowerShieldType.Custom);
    custom.SetCustomHullSurfaceArea(200f);
    Assert.That(custom.CustomHullSurfaceArea, Is.EqualTo(200f));
    Assert.That(custom.ComputeUpkeepPerSecond(), Is.EqualTo(200f * PowerShieldEmitterData.DefaultCustomUpkeepPerSquareMeter).Within(0.001f));
    custom.SetCustomHullSurfaceArea(float.PositiveInfinity); // ignored
    Assert.That(custom.CustomHullSurfaceArea, Is.EqualTo(200f));
    custom.SetConfiguredRadius(25f);
    Assert.That(custom.ConfiguredRadius, Is.EqualTo(25f));
    custom.SetConfiguredRadius(float.NaN); // ignored
    Assert.That(custom.ConfiguredRadius, Is.EqualTo(25f));

    custom.SetAttackMode(PowerShieldAttackMode.AllowInteriorAttacks);
    Assert.That(custom.AttackMode, Is.EqualTo(PowerShieldAttackMode.AllowInteriorAttacks));
    custom.SetAttackMode(PowerShieldAttackMode.AllowInteriorAttacks); // idempotent
  }

  [Test]
  public void DomeMaxRadiusAndCost_ScaleWithRadiusAndNearbyGeneratorsAndEmitters()
  {
    var dome = new PowerShieldEmitterData();
    dome.ConfigureForType(PowerShieldType.Dome);
    dome.SetConfiguredRadius(30f);

    // 0 generators, 0 nearby emitters -> capped at base max (12m)
    var max0 = dome.ComputeEffectiveMaxRadius(0, 0);
    Assert.That(max0, Is.EqualTo(12f));

    // 2 generators (+12m) + 2 nearby emitters (+6m) -> 30m
    var maxBoosted = dome.ComputeEffectiveMaxRadius(2, 2);
    Assert.That(maxBoosted, Is.EqualTo(30f));

    // Hard cap prevents runaway radius
    var maxCapped = dome.ComputeEffectiveMaxRadius(20, 20);
    Assert.That(maxCapped, Is.EqualTo(PowerShieldEmitterData.DefaultDomeHardMaxRadius));

    // Upkeep scales monotonically with effective radius
    dome.EffectiveRadius = 6f;
    var smallCost = dome.ComputeUpkeepPerSecond();
    dome.EffectiveRadius = 24f;
    var largeCost = dome.ComputeUpkeepPerSecond();
    Assert.That(largeCost, Is.GreaterThan(smallCost * 3.5f));
  }

  [Test]
  public void OverwhelmingDamage_BreaksShieldForCooldownWithZeroDrain_ThenReDeploys()
  {
    PowerShieldEmitterData.OverloadCooldownSecondsDefault = 300f;
    var emitter = new PowerShieldEmitterData();
    emitter.ConfigureForType(PowerShieldType.Dome);

    // Activate via simulation tick with generator + energy
    emitter.StepSimulation(1f, 500f, 15f, 1, 0, 250f, out var initialConsumed);
    Assert.Multiple(() =>
    {
      Assert.That(emitter.CurrentState, Is.EqualTo(PowerShieldState.Active));
      Assert.That(emitter.IsBarrierDeployed, Is.True);
      Assert.That(initialConsumed, Is.GreaterThan(0f));
    });

    // Invalid damage inputs are ignored
    var zeroHit = emitter.ApplyIncomingDamage(0f, Vector3.zero, 1f);
    Assert.That(zeroHit.Absorbed, Is.False);
    var nanHit = emitter.ApplyIncomingDamage(float.NaN, Vector3.zero, 1f);
    Assert.That(nanHit.Absorbed, Is.False);

    // Partial damage reduces health without overload
    var hit1 = emitter.ApplyIncomingDamage(200f, new Vector3(1f, 2f, 3f), 5f);
    Assert.Multiple(() =>
    {
      Assert.That(hit1.Absorbed, Is.True);
      Assert.That(hit1.AbsorbedDamage, Is.EqualTo(200f));
      Assert.That(hit1.OverflowDamage, Is.EqualTo(0f));
      Assert.That(hit1.TriggeredOverload, Is.False);
      Assert.That(emitter.LastHitPoint, Is.EqualTo(new Vector3(1f, 2f, 3f)));
      Assert.That(emitter.LastHitTime, Is.EqualTo(5f));
    });

    // Overwhelming blow breaks shield and starts 300s cooldown
    var remaining = emitter.Health;
    var breakHit = emitter.ApplyIncomingDamage(remaining + 150f, Vector3.forward, 6f);
    Assert.Multiple(() =>
    {
      Assert.That(breakHit.Absorbed, Is.True);
      Assert.That(breakHit.AbsorbedDamage, Is.EqualTo(remaining).Within(0.01f));
      Assert.That(breakHit.OverflowDamage, Is.EqualTo(150f).Within(0.01f));
      Assert.That(breakHit.TriggeredOverload, Is.True);
      Assert.That(emitter.IsOverloaded, Is.True);
      Assert.That(emitter.IsBarrierDeployed, Is.False);
      Assert.That(emitter.CooldownRemainingSeconds, Is.EqualTo(300f));
    });

    // Hits while overloaded do not absorb
    var hitWhileBroken = emitter.ApplyIncomingDamage(50f, Vector3.zero, 7f);
    Assert.That(hitWhileBroken.Absorbed, Is.False);
    Assert.That(hitWhileBroken.OverflowDamage, Is.EqualTo(50f));

    // Tick 100s during cooldown: consumes ZERO power and stays Overloaded
    emitter.StepSimulation(100f, 1000f, 30f, 2, 0, 500f, out var duringCooldownConsumed);
    Assert.Multiple(() =>
    {
      Assert.That(duringCooldownConsumed, Is.EqualTo(0f));
      Assert.That(emitter.CurrentState, Is.EqualTo(PowerShieldState.Overloaded));
      Assert.That(emitter.IsBarrierDeployed, Is.False);
      Assert.That(emitter.CooldownRemainingSeconds, Is.EqualTo(200f).Within(0.01f));
    });

    // Tick remaining 200s to complete cooldown: shield bootstraps back to Active
    emitter.StepSimulation(200f, 1000f, 30f, 2, 0, 500f, out var bootstrapConsumed);
    Assert.Multiple(() =>
    {
      Assert.That(emitter.CooldownRemainingSeconds, Is.EqualTo(0f));
      Assert.That(emitter.CurrentState, Is.EqualTo(PowerShieldState.Active));
      Assert.That(emitter.IsBarrierDeployed, Is.True);
      Assert.That(emitter.Health, Is.GreaterThan(0f));
      Assert.That(bootstrapConsumed, Is.GreaterThan(0f));
    });
  }

  [Test]
  public void MoreShieldGenerators_SustainHigherIncomingDpsWithoutBeingOverwhelmed()
  {
    // Single generator: 15 Eitr/s transfer - 1.6 Eitr/s upkeep = 13.4 Eitr/s -> ~53.6 HP/s recharge
    // Three generators: 45 Eitr/s transfer - 1.6 Eitr/s upkeep = 43.4 Eitr/s -> ~173.6 HP/s recharge
    var weakShield = new PowerShieldEmitterData();
    weakShield.ConfigureForType(PowerShieldType.Dome);
    weakShield.StepSimulation(1f, 5000f, 15f, 1, 0, 250f, out _);

    var strongShield = new PowerShieldEmitterData();
    strongShield.ConfigureForType(PowerShieldType.Dome);
    strongShield.StepSimulation(1f, 5000f, 45f, 3, 0, 750f, out _);

    // Sustained 120 DPS for 15 seconds overwhelms 1-generator shield, while 3-generator shield holds!
    for (var s = 0; s < 15; s++)
    {
      weakShield.ApplyIncomingDamage(120f, Vector3.forward, s);
      weakShield.StepSimulation(1f, 5000f, 15f, 1, 0, 250f, out _);

      strongShield.ApplyIncomingDamage(120f, Vector3.forward, s);
      strongShield.StepSimulation(1f, 5000f, 45f, 3, 0, 750f, out _);
    }

    Assert.Multiple(() =>
    {
      Assert.That(weakShield.IsOverloaded, Is.True, "Single Shield Generator should be overwhelmed by 120 DPS.");
      Assert.That(strongShield.IsOverloaded, Is.False, "Three Shield Generators should sustain 120 DPS.");
      Assert.That(strongShield.IsBarrierDeployed, Is.True);
    });
  }

  [Test]
  public void DisabledAndUnpoweredAndZeroDeltaGuards_WorkCleanly()
  {
    var emitter = new PowerShieldEmitterData();
    emitter.ConfigureForType(PowerShieldType.Rectangle4x4);

    // Zero / NaN deltaTime
    emitter.StepSimulation(0f, 100f, 15f, 1, 0, 250f, out var c0);
    Assert.That(c0, Is.EqualTo(0f));
    emitter.StepSimulation(float.NaN, 100f, 15f, 1, 0, 250f, out var cNan);
    Assert.That(cNan, Is.EqualTo(0f));

    // User disabled consumes 0 power
    emitter.SetUserEnabled(false);
    emitter.StepSimulation(1f, 100f, 15f, 1, 0, 250f, out var cDisabled);
    Assert.That(cDisabled, Is.EqualTo(0f));
    Assert.That(emitter.CurrentState, Is.EqualTo(PowerShieldState.Disabled));

    // Enabled but no generator transfer rate -> Unpowered
    emitter.SetUserEnabled(true);
    emitter.StepSimulation(1f, 100f, 0f, 0, 0, 0f, out var cNoGen);
    Assert.That(cNoGen, Is.EqualTo(0f));
    Assert.That(emitter.CurrentState, Is.EqualTo(PowerShieldState.Unpowered));

    // Enabled with generator but 0 network energy -> Unpowered
    emitter.StepSimulation(1f, 0f, 15f, 1, 0, 250f, out var cNoEnergy);
    Assert.That(cNoEnergy, Is.EqualTo(0f));
    Assert.That(emitter.CurrentState, Is.EqualTo(PowerShieldState.Unpowered));

    // Bootstrap with 0 remaining transfer (upkeep consumes all transfer) -> Unpowered
    emitter.Health = 0f;
    emitter.StepSimulation(1f, 100f, emitter.ComputeUpkeepPerSecond(), 1, 0, 250f, out _);
    Assert.That(emitter.CurrentState, Is.EqualTo(PowerShieldState.Unpowered));
  }

  [Test]
  public void PowerSystemSimulator_SimulatesShieldNetworkDrawsEnergyAndEmitsVisuals()
  {
    var simData = new PowerSimulationData
    {
      NetworkId = "net_shield",
      DeltaTime = 1f
    };

    var storage = new PowerStorageData { EnergyCapacity = 1000f, Energy = 500f, Position = Vector3.zero, ConnectionRange = 20f };
    var source = new PowerSourceData { Fuel = 50f, FuelCapacity = 100f, Position = new Vector3(-2f, 0f, 0f), ConnectionRange = 20f };
    var shieldGen = new PowerShieldGeneratorData { Position = new Vector3(2f, 0f, 0f), ConnectionRange = 20f };
    var dome1 = new PowerShieldEmitterData { Position = new Vector3(6f, 0f, 0f), ConnectionRange = 20f };
    dome1.ConfigureForType(PowerShieldType.Dome);
    dome1.SetConfiguredRadius(16f);
    dome1.Health = 400f; // needs recharge

    var dome2 = new PowerShieldEmitterData { Position = new Vector3(10f, 0f, 0f), ConnectionRange = 20f };
    dome2.ConfigureForType(PowerShieldType.Dome);
    dome2.SetConfiguredRadius(8f);

    simData.Storages.Add(storage);
    simData.Sources.Add(source);
    simData.ShieldGenerators.Add(shieldGen);
    simData.ShieldEmitters.Add(dome1);
    simData.ShieldEmitters.Add(dome2);

    var visualEvents = new List<PowerTransferVisualEvent>();
    var estimatedDemand = PowerSystemSimulator.EstimateShieldNetworkDemand(simData, 1f);
    Assert.That(estimatedDemand, Is.GreaterThan(0f));

    PowerSystemSimulator.Simulate(simData, visualEvents);

    Assert.Multiple(() =>
    {
      Assert.That(dome1.CurrentState, Is.EqualTo(PowerShieldState.Active));
      Assert.That(dome2.CurrentState, Is.EqualTo(PowerShieldState.Active));
      Assert.That(dome1.NearbySupportingEmitterCount, Is.EqualTo(1));
      Assert.That(dome1.EffectiveMaxRadius, Is.GreaterThanOrEqualTo(21f)); // 12 base + 6 gen + 3 nearby emitter
      Assert.That(dome1.Health, Is.GreaterThan(400f));
      Assert.That(shieldGen.ConnectedShieldCount, Is.EqualTo(2));
      Assert.That(shieldGen.LastDeliveredEnergyPerSecond, Is.GreaterThan(0f));
      Assert.That(visualEvents.Count, Is.GreaterThan(0));
    });

    // Edge cases: empty/null/overloaded/zero-transfer demand estimation + storage visual fallback
    Assert.That(PowerSystemSimulator.EstimateShieldNetworkDemand(null!, 1f), Is.EqualTo(0f));
    var genOnlySim = new PowerSimulationData { DeltaTime = 1f };
    genOnlySim.ShieldGenerators.Add(new PowerShieldGeneratorData());
    var supply = 100f;
    Assert.That(PowerSystemSimulator.RunShieldNetworkUpdate(genOnlySim, 1f, ref supply), Is.EqualTo(0f));

    var inactiveGenSim = new PowerSimulationData { DeltaTime = 1f };
    var offGen = new PowerShieldGeneratorData();
    offGen.SetActive(false);
    inactiveGenSim.ShieldGenerators.Add(offGen);
    inactiveGenSim.ShieldEmitters.Add(new PowerShieldEmitterData());
    Assert.That(PowerSystemSimulator.EstimateShieldNetworkDemand(inactiveGenSim, 1f), Is.EqualTo(0f));
  }
}
