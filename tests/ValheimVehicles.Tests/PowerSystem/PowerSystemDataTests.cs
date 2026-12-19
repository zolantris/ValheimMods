using System;
using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
public class PowerSystemDataTests
{
  private class TestComputeData : PowerSystemComputeData
  {
    public bool HasDirtyField(string key) => _dirtyFields.Contains(key);
    public int DirtyCount => _dirtyFields.Count;
  }

  #region PowerSystemComputeData

  [Test]
  public void ComputeData_IsTempNetworkId_ReflectsAssignedState()
  {
    var data = new TestComputeData();
    Assert.That(data.NetworkId, Is.EqualTo(PowerSystemComputeData.NetworkIdUnassigned));
    Assert.That(data.IsTempNetworkId, Is.False);
    Assert.That(PowerSystemComputeData.IsTempNetworkIdStatic(""), Is.False);
    Assert.That(PowerSystemComputeData.IsTempNetworkIdStatic(PowerSystemComputeData.NetworkIdUnassigned), Is.False);
    Assert.That(PowerSystemComputeData.IsTempNetworkIdStatic("net-1"), Is.True);

    data.SetNetworkId("net-1");
    Assert.That(data.IsTempNetworkId, Is.True);
    Assert.That(data.DirtyCount, Is.EqualTo(1));

    // Setting same value is a no-op
    data.ClearDirty();
    Assert.That(data.DirtyCount, Is.EqualTo(0));
    data.SetNetworkId("net-1");
    Assert.That(data.DirtyCount, Is.EqualTo(0));
  }

  [Test]
  public void ComputeData_SetActive_InvokesCallbackAndMarksDirtyOnlyOnChange()
  {
    var data = new TestComputeData();
    var activeCallbackCount = 0;
    data.OnActive = () => activeCallbackCount++;

    Assert.That(data.IsActive, Is.True);
    data.SetActive(true);
    Assert.That(activeCallbackCount, Is.EqualTo(0));
    Assert.That(data.DirtyCount, Is.EqualTo(0));

    data.SetActive(false);
    Assert.That(data.IsActive, Is.False);
    Assert.That(activeCallbackCount, Is.EqualTo(1));
    Assert.That(data.DirtyCount, Is.EqualTo(1));
  }

  [Test]
  public void ComputeData_LoadAndSave_InvokeCallbacks()
  {
    var data = new TestComputeData();
    var loaded = false;
    var saved = false;
    data.OnLoad = () => loaded = true;
    data.OnSave = () => saved = true;

    data.Load();
    data.Save();

    Assert.That(loaded, Is.True);
    Assert.That(saved, Is.True);
  }

  #endregion

  #region PowerStorageData

  [Test]
  public void StorageData_EstimateAndClamp_RespectsCapacity()
  {
    var storage = new PowerStorageData { EnergyCapacity = 100f, Energy = 150f };
    Assert.That(storage.EstimateAvailableEnergy(), Is.EqualTo(100f));
    Assert.That(storage.EnergyCapacityRemaining, Is.EqualTo(0f));

    storage.Energy = 40f;
    Assert.That(storage.EstimateAvailableEnergy(), Is.EqualTo(40f));
    Assert.That(storage.EnergyCapacityRemaining, Is.EqualTo(60f));
    Assert.That(storage.NeedsCharging(), Is.True);

    storage.Energy = 100f;
    Assert.That(storage.NeedsCharging(), Is.False);
  }

  [Test]
  public void StorageData_AddAndDrainEnergy_ConservesAndClamps()
  {
    var storage = new PowerStorageData { EnergyCapacity = 100f, Energy = 80f };

    var added = storage.AddEnergy(50f);
    Assert.That(added, Is.EqualTo(20f).Within(0.001f));
    Assert.That(storage.Energy, Is.EqualTo(100f).Within(0.001f));

    var drained = storage.DrainEnergy(35f);
    Assert.That(drained, Is.EqualTo(35f).Within(0.001f));
    Assert.That(storage.Energy, Is.EqualTo(65f).Within(0.001f));

    var drainedRest = storage.DrainEnergy(200f);
    Assert.That(drainedRest, Is.EqualTo(65f).Within(0.001f));
    Assert.That(storage.Energy, Is.EqualTo(0f).Within(0.001f));
  }

  [Test]
  public void StorageData_PeekAndCommitDischarge_DeductsEnergyAndResetsPeek()
  {
    var storage = new PowerStorageData { EnergyCapacity = 100f, Energy = 50f };

    var peek1 = storage.PeekDischarge(30f);
    Assert.That(peek1, Is.EqualTo(30f).Within(0.001f));

    var peek2 = storage.PeekDischarge(40f, 25.126f);
    Assert.That(peek2, Is.EqualTo(25.13f).Within(0.001f));

    storage.CommitDischarge(20f);
    Assert.That(storage.Energy, Is.EqualTo(30f).Within(0.01f));
    Assert.That(storage._peekedDischargeAmount, Is.EqualTo(0f));
  }

  [Test]
  public void StorageData_SetEnergy_CanFillToExactMaxCapacity()
  {
    // Regression test: SetEnergy previously compared nextEnergy against EnergyCapacity instead of Energy,
    // preventing storage from ever reaching 100% capacity via SetEnergy.
    var storage = new PowerStorageData { EnergyCapacity = 100f, Energy = 50f };

    storage.SetEnergy(100f);
    Assert.That(storage.Energy, Is.EqualTo(100f).Within(0.0001f));

    storage.SetEnergy(250f);
    Assert.That(storage.Energy, Is.EqualTo(100f).Within(0.0001f));

    storage.SetEnergy(-10f);
    Assert.That(storage.Energy, Is.EqualTo(0f).Within(0.0001f));
  }

  [Test]
  public void StorageData_SetCapacity_ClampsDownOnShrink_DoesNotGrantFreeEnergyOnGrow()
  {
    // Regression test: SetCapacity previously set Energy = EnergyCapacity when capacity increased.
    var storage = new PowerStorageData { EnergyCapacity = 100f, Energy = 40f };

    storage.SetCapacity(100f); // unchanged
    Assert.That(storage.Energy, Is.EqualTo(40f));

    storage.SetCapacity(200f); // grow: energy must stay 40
    Assert.That(storage.EnergyCapacity, Is.EqualTo(200f));
    Assert.That(storage.Energy, Is.EqualTo(40f));

    storage.SetCapacity(25f); // shrink below energy: energy must clamp to 25
    Assert.That(storage.EnergyCapacity, Is.EqualTo(25f));
    Assert.That(storage.Energy, Is.EqualTo(25f));
  }

  #endregion

  #region PowerSourceData

  [Test]
  public void SourceData_GetFuelEfficiency_HandlesAllFuelTypesAndInvalid()
  {
    var source = new PowerSourceData { BaseFuelEfficiency = 2f };

    Assert.That(source.IsActive, Is.True);
    Assert.That(source.GetFuelEfficiency(FuelType.Coal), Is.EqualTo(2f * PowerSourceData.CoalFuelEfficiency));
    Assert.That(source.GetFuelEfficiency(FuelType.SurtlingCore), Is.EqualTo(2f * PowerSourceData.SurtlingCoreFuelEfficiency));
    Assert.That(source.GetFuelEfficiency(FuelType.Eitr), Is.EqualTo(2f * PowerSourceData.EitrFuelEfficiency));
    Assert.Throws<ArgumentOutOfRangeException>(() => source.GetFuelEfficiency((FuelType)999));
  }

  [Test]
  public void SourceData_CanProducePower_And_GetMaxPotentialOutput_RespectFuelAndRates()
  {
    var source = new PowerSourceData
    {
      Fuel = 0f,
      FuelConsumptionRate = 2f,
      FuelEnergyYield = 10f,
      FuelEfficiency = 1f,
      OutputRate = 15f
    };

    Assert.That(source.CanProducePower(1f, 10f), Is.False);
    Assert.That(source.GetMaxPotentialOutput(1f), Is.EqualTo(0f));

    source.Fuel = 5f;
    Assert.That(source.CanProducePower(1f, 0f), Is.False);
    Assert.That(source.CanProducePower(1f, 10f), Is.True);
    // maxFuelUsable = 2, maxEnergyFromFuel = 20, capped by OutputRate * dt = 15
    Assert.That(source.GetMaxPotentialOutput(1f), Is.EqualTo(15f).Within(0.001f));

    source.Fuel = 0.5f;
    // maxFuelUsable = 0.5, maxEnergyFromFuel = 5 < OutputRate * dt = 15
    Assert.That(source.GetMaxPotentialOutput(1f), Is.EqualTo(5f).Within(0.001f));
  }

  [Test]
  public void SourceData_AddFuel_SetFuel_And_ConsolidateFuel_RespectCapacity()
  {
    var source = new PowerSourceData { FuelCapacity = 50f, Fuel = 10f };

    source.AddFuel(100f);
    Assert.That(source.PendingFuel, Is.EqualTo(40f).Within(0.001f));

    source.ConsolidateFuel();
    Assert.That(source.Fuel, Is.EqualTo(50f).Within(0.001f));
    Assert.That(source.PendingFuel, Is.EqualTo(0f));

    source.SetFuel(50f); // unchanged
    Assert.That(source.Fuel, Is.EqualTo(50f));

    source.SetFuel(-5f);
    Assert.That(source.Fuel, Is.EqualTo(0f));
  }

  [Test]
  public void SourceData_RequestAvailablePower_HandlesLowFuelAndPartialFuel()
  {
    var source = new PowerSourceData
    {
      Fuel = 0.00005f,
      FuelConsumptionRate = 1f,
      FuelEnergyYield = 10f,
      FuelEfficiency = 1f
    };

    // Very low fuel zeroes fuel and stops running
    var offered = source.RequestAvailablePower(1f, 50f, true);
    Assert.That(offered, Is.EqualTo(0f));
    Assert.That(source.Fuel, Is.EqualTo(0f));
    Assert.That(source.IsRunning, Is.False);

    // Partial fuel: 0.3 fuel * 10 = 3 energy, demand is 10
    source.Fuel = 0.3f;
    offered = source.RequestAvailablePower(1f, 10f, true);
    Assert.That(offered, Is.EqualTo(3f).Within(0.001f));
    Assert.That(source.IsRunning, Is.False);
  }

  [Test]
  public void SourceData_DebugHelpers_ProduceEstimateAndOffer()
  {
#if DEBUG
    var source = new PowerSourceData
    {
      Fuel = 5f,
      FuelConsumptionRate = 2f,
      FuelEnergyYield = 10f,
      FuelEfficiency = 1f,
      OutputRate = 15f
    };

    Assert.That(source.EstimateFuelCost(20f), Is.EqualTo(2f).Within(0.001f));
    Assert.That(source.GetOfferEstimate(1f, 0f, 50f, false, 5f), Is.EqualTo(0f));
    Assert.That(source.GetOfferEstimate(1f, 50f, 50f, true, 5f), Is.EqualTo(0f));
    Assert.That(source.GetOfferEstimate(1f, 0f, 50f, true, 5f), Is.EqualTo(15f).Within(0.001f));

    var produced = source.ProducePower(20f);
    Assert.That(produced, Is.EqualTo(20f).Within(0.001f));
    Assert.That(source.Fuel, Is.EqualTo(3f).Within(0.001f));
#else
    Assert.Pass();
#endif
  }

  #endregion

  #region PowerConduitData

  [Test]
  public void ConduitData_GetVariant_And_UpdateActiveStatus_And_ConvertEitr()
  {
    Assert.That(PowerConduitData.GetVariant(PrefabNameHashes.Mechanism_Power_Conduit_Charge_Plate), Is.EqualTo(PowerConduitMode.Charge));
    Assert.That(PowerConduitData.GetVariant(PrefabNameHashes.Mechanism_Power_Conduit_Drain_Plate), Is.EqualTo(PowerConduitMode.Drain));

    var prevLevel = Zolantris.Shared.LoggerProvider.ActiveLogLevel;
    try
    {
      Zolantris.Shared.LoggerProvider.ActiveLogLevel = BepInEx.Logging.LogLevel.None;
      Assert.That(PowerConduitData.GetVariant(-1), Is.EqualTo(PowerConduitMode.Charge));
    }
    finally
    {
      Zolantris.Shared.LoggerProvider.ActiveLogLevel = prevLevel;
    }

    var conduit = new PowerConduitData { DeltaTime = 0.5f };
    Assert.That(conduit.DeltaTimeRechargeRate, Is.EqualTo(0.5f * PowerConduitData.RechargeRate).Within(0.001f));
    Assert.That(conduit.ConvertPlayerEitrToEnergy(2f), Is.EqualTo(2f * PowerConduitData.EitrRegenCostPerInterval / PowerConduitData.EnergyChargePerInterval).Within(0.001f));

    conduit.UpdateActiveStatus();
    Assert.That(conduit.IsActive, Is.False);

    conduit.PlayerPeerToData.Add(1L, new PowerConduitData.PlayerEitrData(1L, 50f, 100f, conduit));
    conduit.UpdateActiveStatus();
    Assert.That(conduit.IsActive, Is.True);
  }

  [Test]
  public void ConduitData_EstimateTotalSupply_UsesAvailablePlayerEitr()
  {
    // Regression test: EstimateTotalSupply previously called GetAllPlayerRemainingEitrCapacity(),
    // returning 0 when the player had full Eitr.
    var conduit = new PowerConduitData { Mode = PowerConduitMode.Drain };
    conduit.PlayerPeerToData.Add(1L, new PowerConduitData.PlayerEitrData(1L, 100f, 100f, conduit));

    Assert.That(conduit.GetAllPlayerEitr(), Is.EqualTo(100f));
    Assert.That(conduit.EstimateTotalSupply(1f), Is.EqualTo(PowerConduitData.EnergyChargePerInterval).Within(0.001f));
    Assert.That(conduit.EstimateTotalDemand(1f), Is.EqualTo(0f));

    // Sub-interval dt cannot run simulation yet
    Assert.That(conduit.EstimateTotalSupply(0.1f), Is.EqualTo(0f));
    Assert.That(conduit.SimulateConduit(10f, 0.1f), Is.EqualTo(0f));
  }

  [Test]
  public void ConduitData_ChargeAndDrain_TryGetNeededEitr_ClampsToRemainingEnergy()
  {
    var conduit = new PowerConduitData { Mode = PowerConduitMode.Charge };
    var addedEitr = 0f;
    var player = new PowerConduitData.PlayerEitrData(1L, 20f, 100f, conduit)
    {
      Request_AddEitr = (_, amt) => addedEitr += amt
    };
    conduit.PlayerPeerToData.Add(1L, player);

    var energyUsed = conduit.SimulateConduit(5f, 1f);
    Assert.That(energyUsed, Is.GreaterThan(0f));
    Assert.That(addedEitr, Is.GreaterThan(0f));

    Assert.That(conduit.TryGetNeededEitr(0.5f, 10f, out var deltaEitr, out var deltaEnergy), Is.True);
    Assert.That(deltaEnergy, Is.EqualTo(0.5f).Within(0.001f));
    Assert.That(deltaEitr, Is.EqualTo(5f).Within(0.001f));
  }

  #endregion

  #region PowerSystemSimulator

  [Test]
  public void Simulator_RunConsumerUpdate_ActivatesWhenSuppliedAndDeactivatesWhenInsufficient()
  {
    var consumer = new PowerConsumerData { IsDemanding = true };
    var required = consumer.GetRequestedEnergy(1f);
    var supply = required + 5f;
    var demand = required;

    PowerSystemSimulator.RunConsumerUpdate(consumer, 1f, ref supply, ref demand);
    Assert.That(consumer.IsActive, Is.True);
    Assert.That(supply, Is.EqualTo(5f).Within(0.001f));

    supply = required * 0.5f;
    PowerSystemSimulator.RunConsumerUpdate(consumer, 1f, ref supply, ref demand);
    Assert.That(consumer.IsActive, Is.False);
    Assert.That(supply, Is.EqualTo(required * 0.5f).Within(0.001f));
  }

  [Test]
  public void Simulator_FullStorage_StopsSourcesFromBurningFuel()
  {
    var display = new PowerSystemSimulator.PowerSystemDisplayData();
    Assert.That(display.Cached_NetworkDataString, Is.EqualTo(""));

    var simData = new PowerSimulationData { DeltaTime = 1f };
    var storage = new PowerStorageData { Energy = 100f, EnergyCapacity = 100f };
    var source = new PowerSourceData { Fuel = 50f, FuelEnergyYield = 10f, FuelEfficiency = 1f, IsRunning = true };
    var consumer = new PowerConsumerData { IsDemanding = true };

    simData.Storages.Add(storage);
    simData.Sources.Add(source);
    simData.Consumers.Add(consumer);

    PowerSystemSimulator.Simulate(simData);

    Assert.That(consumer.IsActive, Is.True);
    Assert.That(source.IsRunning, Is.False);
    Assert.That(source.Fuel, Is.EqualTo(50f));
  }

  #endregion

  #region PowerConsumerData

  [Test]
  public void ConsumerData_GetVariant_ReturnsExpectedBaseValues()
  {
    Assert.That(PowerConsumerData.GetVariant(PrefabNameHashes.Mechanism_Power_Consumer_Swivel),
      Is.EqualTo(PowerConsumerData.PowerConsumerBaseValues.Swivel));
    Assert.That(PowerConsumerData.GetVariant(PrefabNameHashes.Mechanism_Power_Consumer_LandVehicle),
      Is.EqualTo(PowerConsumerData.PowerConsumerBaseValues.LandVehicleEngine));
    Assert.That(PowerConsumerData.GetVariant(PrefabNameHashes.Mechanism_Power_Consumer_WaterVehicle),
      Is.EqualTo(PowerConsumerData.PowerConsumerBaseValues.WaterVehicleEngine));
    Assert.That(PowerConsumerData.GetVariant(0), Is.EqualTo(0f));

    var prevLevel = Zolantris.Shared.LoggerProvider.ActiveLogLevel;
    try
    {
      Zolantris.Shared.LoggerProvider.ActiveLogLevel = BepInEx.Logging.LogLevel.None;
      Assert.That(PowerConsumerData.GetVariant(-999), Is.EqualTo(1f));
    }
    finally
    {
      Zolantris.Shared.LoggerProvider.ActiveLogLevel = prevLevel;
    }
  }

  [Test]
  public void ConsumerData_IntensityAndDemand_ComputesRequestedEnergy()
  {
    var consumer = new PowerConsumerData
    {
      PrefabHash = PrefabNameHashes.Mechanism_Power_Consumer_LandVehicle
    };
    consumer.UpdateBasePowerConsumption();
    Assert.That(consumer.BasePowerConsumption, Is.EqualTo(PowerConsumerData.PowerConsumerBaseValues.LandVehicleEngine));
    // Calling again with same PrefabHash is a no-op
    consumer.UpdateBasePowerConsumption();

    Assert.That(consumer.GetRequestedEnergy(2f), Is.EqualTo(0f)); // IsDemanding is false

    consumer.SetDemandState(true);
    Assert.That(consumer.PowerIntensityLevel, Is.EqualTo(PowerIntensityLevel.Low));
    Assert.That(consumer.GetRequestedEnergy(2f), Is.EqualTo(2f).Within(0.001f));

    consumer.SetPowerIntensity(PowerIntensityLevel.Low); // same level no-op
    consumer.SetPowerIntensity(PowerIntensityLevel.Medium);
    Assert.That(consumer.GetRequestedEnergy(2f), Is.EqualTo(4f).Within(0.001f));

    consumer.SetPowerIntensity(PowerIntensityLevel.High);
    Assert.That(consumer.GetRequestedEnergy(2f), Is.EqualTo(8f).Within(0.001f));

    consumer.SetPowerIntensity(PowerIntensityLevel.None);
    Assert.That(consumer.GetRequestedEnergy(2f), Is.EqualTo(0f).Within(0.001f));

    Assert.That(PowerConsumerData.GetPowerIntensityFromPrefab((int)PowerIntensityLevel.None), Is.EqualTo(PowerIntensityLevel.Low));
    Assert.That(PowerConsumerData.GetPowerIntensityFromPrefab((int)PowerIntensityLevel.High), Is.EqualTo(PowerIntensityLevel.High));
  }

  #endregion

  #region PowerConduitPlateZoneAndDrain

  [Test]
  public void PowerConduitPlate_IsLocalPointInBox_DetectsInsideBoundaryMarginAndOutside()
  {
    var center = new UnityEngine.Vector3(0f, 0.5f, 0f);
    var size = new UnityEngine.Vector3(2f, 1f, 2f);

    Assert.That(PowerConduitData.IsLocalPointInBox(new UnityEngine.Vector3(0f, 0.5f, 0f), center, size), Is.True);
    Assert.That(PowerConduitData.IsLocalPointInBox(new UnityEngine.Vector3(1f, 1f, -1f), center, size), Is.True);
    Assert.That(PowerConduitData.IsLocalPointInBox(new UnityEngine.Vector3(1.2f, 0.5f, 0f), center, size, margin: 0f), Is.False);
    Assert.That(PowerConduitData.IsLocalPointInBox(new UnityEngine.Vector3(1.2f, 0.5f, 0f), center, size, margin: 0.35f), Is.True);
    Assert.That(PowerConduitData.IsLocalPointInBox(new UnityEngine.Vector3(0f, 1.5f, 0f), center, size, margin: 0.35f), Is.False);
    Assert.That(PowerConduitData.IsLocalPointInBox(new UnityEngine.Vector3(0f, 0.5f, -1.5f), center, size, margin: 0.35f), Is.False);
  }

  [Test]
  public void ConduitData_TryGetNeededEitr_ScalesEnergyWhenPlayerHasPartialEitr()
  {
    var conduit = new PowerConduitData { Mode = PowerConduitMode.Drain };

    var ok = conduit.TryGetNeededEitr(remainingEnergy: 10f, eitrRegenAvailable: 5f, out var deltaEitr, out var deltaEnergy);
    Assert.That(ok, Is.True);
    Assert.That(deltaEitr, Is.EqualTo(5f).Within(0.001f));
    Assert.That(deltaEnergy, Is.EqualTo(0.5f).Within(0.001f));

    // When remainingEnergy is smaller than the proportional energy produced, clamp both.
    var okClamped = conduit.TryGetNeededEitr(remainingEnergy: 0.2f, eitrRegenAvailable: 5f, out var clampedEitr, out var clampedEnergy);
    Assert.That(okClamped, Is.True);
    Assert.That(clampedEitr, Is.EqualTo(2f).Within(0.001f));
    Assert.That(clampedEnergy, Is.EqualTo(0.2f).Within(0.001f));
  }

  [Test]
  public void ConduitData_AddOrUpdateAndSanitize_PreservesMultipleValidPlayers()
  {
    var conduit = new PowerConduitData { Mode = PowerConduitMode.Drain };
    conduit.AddOrUpdate(1001L, 50f, 100f);
    conduit.AddOrUpdate(1002L, 80f, 100f);

    Assert.That(conduit.PlayerPeerToData.Count, Is.EqualTo(2));
    Assert.That(conduit.PlayerPeerToData.ContainsKey(1001L), Is.True);
    Assert.That(conduit.PlayerPeerToData.ContainsKey(1002L), Is.True);

    // Invalid entries (key 0 or null value) are pruned while valid players remain.
    conduit.PlayerPeerToData[0L] = new PowerConduitData.PlayerEitrData(0L, 10f, 100f, conduit);
    conduit.PlayerPeerToData[9999L] = null!;
    conduit.SanitizePlayerDataDictionary();

    Assert.That(conduit.PlayerPeerToData.Count, Is.EqualTo(2));
    Assert.That(conduit.PlayerPeerToData.ContainsKey(0L), Is.False);
    Assert.That(conduit.PlayerPeerToData.ContainsKey(9999L), Is.False);
  }

  [Test]
  public void ConduitData_TryRemoveEitrFromPlayers_DeductsEitrAndInvokesCallbackWithPeerId()
  {
    var conduit = new PowerConduitData { Mode = PowerConduitMode.Drain };
    long callbackPeerId = 0;
    float callbackAmount = 0f;

    var playerData = new PowerConduitData.PlayerEitrData(4242L, 50f, 100f, conduit)
    {
      Request_UseEitr = (peerId, amount) =>
      {
        callbackPeerId = peerId;
        callbackAmount = amount;
      }
    };
    conduit.PlayerPeerToData[4242L] = playerData;

    var energyProduced = conduit.TryRemoveEitrFromPlayers(maxEnergyDrainable: 5f);

    Assert.That(energyProduced, Is.EqualTo(1f).Within(0.001f));
    Assert.That(callbackPeerId, Is.EqualTo(4242L));
    Assert.That(callbackAmount, Is.EqualTo(10f).Within(0.001f));
    Assert.That(playerData.Eitr, Is.EqualTo(40f).Within(0.001f));
  }

  #endregion
}
