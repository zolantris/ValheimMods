using PowerSystem.Enums;
using PowerSystem.Integrations;
using System;
using System.Collections.Generic;
using NSubstitute;
using NUnit.Framework;
using ValheimVehicles.Integrations;
using ValheimVehicles.SharedScripts;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
public class PowerConduitHoverStatusTests
{
  private const string TestNetworkId = "test-conduit-hover-network";
  private Func<float>? _previousTimeProvider;

  [SetUp]
  public void SetUp()
  {
    _previousTimeProvider = LoggerProvider.TimeProvider;
    LoggerProvider.TimeProvider = () => 1f;
    ModTranslations.PowerState_Active = "Active";
    ModTranslations.PowerState_Inactive = "Inactive";
    ModTranslations.PowerState_Inactive_NoEitrOnPlayers = "No Eitr on player(s)";
    ModTranslations.PowerState_StorageFull = "Power Storage Full";
    ModTranslations.PowerConduit_DrainPlate_Name = "Drain Plate";
    ModTranslations.PowerConduit_ChargePlate_Name = "Charge Plate";
    PowerNetworkController.PowerNetworkDataInstances.Remove(TestNetworkId);
  }

  [TearDown]
  public void TearDown()
  {
    if (_previousTimeProvider != null)
    {
      LoggerProvider.TimeProvider = _previousTimeProvider;
    }
    PowerNetworkController.PowerNetworkDataInstances.Remove(TestNetworkId);
  }

  [Test]
  public void IsNetworkStorageFull_ReturnsFalse_WhenNetworkIdMissingOrUnknown()
  {
    Assert.That(PowerNetworkController.IsNetworkStorageFull(null), Is.False);
    Assert.That(PowerNetworkController.IsNetworkStorageFull(""), Is.False);
    Assert.That(PowerNetworkController.IsNetworkStorageFull(TestNetworkId), Is.False);
  }

  [Test]
  public void IsNetworkStorageFull_ReturnsFalse_WhenNoStorageCapacityOrNotFullOrHasDemand()
  {
    PowerNetworkController.UpdateNetworkPowerData(TestNetworkId, new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkPowerCapacity = 0f,
      NetworkPowerSupply = 0f,
      NetworkPowerDemand = 0f
    });
    Assert.That(PowerNetworkController.IsNetworkStorageFull(TestNetworkId), Is.False);

    PowerNetworkController.UpdateNetworkPowerData(TestNetworkId, new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkPowerCapacity = 100f,
      NetworkPowerSupply = 99.5f,
      NetworkPowerDemand = 0f
    });
    Assert.That(PowerNetworkController.IsNetworkStorageFull(TestNetworkId), Is.False);

    PowerNetworkController.UpdateNetworkPowerData(TestNetworkId, new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkPowerCapacity = 100f,
      NetworkPowerSupply = 100f,
      NetworkPowerDemand = 5f
    });
    Assert.That(PowerNetworkController.IsNetworkStorageFull(TestNetworkId), Is.False);
  }

  [Test]
  public void IsNetworkStorageFull_ReturnsTrue_WhenAllStoragesFullAndNoDemand()
  {
    PowerNetworkController.UpdateNetworkPowerData(TestNetworkId, new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkPowerCapacity = 100f,
      NetworkPowerSupply = 100f,
      NetworkPowerDemand = 0f
    });

    Assert.That(PowerNetworkController.IsNetworkStorageFull(TestNetworkId), Is.True);
  }

  [Test]
  public void GetDrainMechanismActivationStatus_HandlesAllStates()
  {
    var inactive = PowerNetworkController.GetDrainMechanismActivationStatus(isActive: false, hasPlayersWithEitr: true, isNetworkStorageFull: true);
    Assert.That(inactive, Does.Contain("Inactive"));
    Assert.That(inactive, Does.Contain("red"));

    var storageFull = PowerNetworkController.GetDrainMechanismActivationStatus(isActive: true, hasPlayersWithEitr: false, isNetworkStorageFull: true);
    Assert.That(storageFull, Does.Contain("Power Storage Full"));
    Assert.That(storageFull, Does.Contain("yellow"));

    var noEitr = PowerNetworkController.GetDrainMechanismActivationStatus(isActive: true, hasPlayersWithEitr: false, isNetworkStorageFull: false);
    Assert.That(noEitr, Does.Contain("No Eitr on player(s)"));
    Assert.That(noEitr, Does.Contain("red"));

    var active = PowerNetworkController.GetDrainMechanismActivationStatus(isActive: true, hasPlayersWithEitr: true, isNetworkStorageFull: false);
    Assert.That(active, Does.Contain("Active"));
    Assert.That(active, Does.Contain("yellow"));
  }

  [Test]
  public void GetPowerConduitHoverText_ShowsStorageFull_OnlyForDrainPlateWhenNetworkFull()
  {
    PowerNetworkController.UpdateNetworkPowerData(TestNetworkId, new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkPowerCapacity = 200f,
      NetworkPowerSupply = 200f,
      NetworkPowerDemand = 0f
    });

    var drainConduit = new PowerConduitData
    {
      Mode = PowerConduitMode.Drain,
      NetworkId = TestNetworkId
    };
    var drainText = PowerHoverComponent.GetPowerConduitHoverText(drainConduit);
    Assert.That(PowerHoverComponent.AddOneCount, Is.GreaterThan(0));
    Assert.That(drainText, Does.Contain("Drain Plate"));
    Assert.That(drainText, Does.Contain("Power Storage Full"));
    Assert.That(drainText, Does.Not.Contain("No Eitr on player(s)"));

    var chargeConduit = new PowerConduitData
    {
      Mode = PowerConduitMode.Charge,
      NetworkId = TestNetworkId
    };
    var chargeText = PowerHoverComponent.GetPowerConduitHoverText(chargeConduit);
    Assert.That(chargeText, Does.Contain("Charge Plate"));
    Assert.That(chargeText, Does.Not.Contain("Power Storage Full"));
    Assert.That(chargeText, Does.Contain("No Eitr on player(s)"));
  }

  [Test]
  public void PowerNetworkController_VisualHelpers_CoverStatusAndNetworkFormatting()
  {
    ModTranslations.PowerState_HasPower = "Powered";
    ModTranslations.PowerState_NoPower = "Power Required";
    ModTranslations.Power_NetworkInfo_NetworkData = "Network Data";
    ModTranslations.Power_NetworkInfo_NetworkStatus = "Status";
    ModTranslations.Power_NetworkInfo_NetworkId = "ID";
    ModTranslations.Power_NetworkInfo_NetworkPower = "Power";
    ModTranslations.Power_NetworkInfo_NetworkFuel = "Fuel";
    ModTranslations.Power_NetworkInfo_NetworkDemand = "Demand";
    ModTranslations.Power_NetworkInfo_NetworkFullPower = "Full";
    ModTranslations.Power_NetworkInfo_NetworkPartialPower = "Partial";
    ModTranslations.Power_NetworkInfo_NetworkLowPower = "Low";

    Assert.That(PowerNetworkController.GetMechanismActivationStatus(true), Does.Contain("Active"));
    Assert.That(PowerNetworkController.GetMechanismActivationStatus(false), Does.Contain("Inactive"));

    var originalPoweredSwivel = SwivelComponent.IsPoweredSwivel;
    var originalPowerService = Zolantris.ModUtils.Power.PowerServiceRegistry.Current;
    try
    {
      Zolantris.ModUtils.Power.PowerServiceRegistry.Reset();
      SwivelComponent.IsPoweredSwivel = true;
      Assert.That(PowerNetworkController.GetMechanismRequiredPowerStatus(false), Does.Contain("∞"));

      Zolantris.ModUtils.Power.PowerServiceRegistry.Register(
        global::PowerSystem.Services.PowerNetworkService.Instance);
      var prevSwivelProvider = global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePowerProvider;
      try
      {
        global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePowerProvider = () => false;
        Assert.That(PowerNetworkController.GetMechanismRequiredPowerStatus(false), Does.Contain("∞"));
        global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePowerProvider = () => true;
        Assert.That(PowerNetworkController.GetMechanismRequiredPowerStatus(true), Does.Contain("Powered"));
        Assert.That(PowerNetworkController.GetMechanismRequiredPowerStatus(false), Does.Contain("Power Required"));
      }
      finally
      {
        global::ValheimVehicles.BepInExConfig.VehiclePowerConfigBridge.SwivelsRequirePowerProvider = prevSwivelProvider;
      }
    }
    finally
    {
      SwivelComponent.IsPoweredSwivel = originalPoweredSwivel;
      Zolantris.ModUtils.Power.PowerServiceRegistry.Reset();
      if (originalPowerService != null && originalPowerService.IsPowerSystemActive)
      {
        Zolantris.ModUtils.Power.PowerServiceRegistry.Register(originalPowerService);
      }
    }

    var prevLoc = Zolantris.ModUtils.Power.PowerLocalization.LocalizeHandler;
    Zolantris.ModUtils.Power.PowerLocalization.LocalizeHandler = (key, fallback) => key switch
    {
      Zolantris.ModUtils.Power.PowerLocalization.Key_NetworkFullPower => "Full",
      Zolantris.ModUtils.Power.PowerLocalization.Key_NetworkPartialPower => "Partial",
      Zolantris.ModUtils.Power.PowerLocalization.Key_NetworkLowPower => "Low",
      _ => fallback
    };
    try
    {
      Assert.That(PowerNetworkController.GetNetworkHealthStatus(new List<IPowerConsumer>()), Is.EqualTo("Full"));

      var starved = Substitute.For<IPowerConsumer>();
      starved.IsActive.Returns(false);
      starved.IsDemanding.Returns(true);
      var active = Substitute.For<IPowerConsumer>();
      active.IsActive.Returns(true);
      active.IsDemanding.Returns(true);

      Assert.That(PowerNetworkController.GetNetworkHealthStatus(new List<IPowerConsumer> { starved }), Is.EqualTo("Full"));
      Assert.That(PowerNetworkController.GetNetworkHealthStatus(new List<IPowerConsumer> { starved, active }), Is.EqualTo("Partial"));
      Assert.That(PowerNetworkController.GetNetworkHealthStatus(new List<IPowerConsumer> { active }), Is.EqualTo("Low"));
    }
    finally
    {
      Zolantris.ModUtils.Power.PowerLocalization.LocalizeHandler = prevLoc;
    }

    Assert.That(PowerNetworkController.TryNetworkPowerData(null!, out _), Is.False);
    Assert.That(PowerNetworkController.TryNetworkPowerData(TestNetworkId, out _), Is.False);

    var displayData = new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkConsumerPowerStatus = "Full",
      NetworkPowerSupply = 50f,
      NetworkPowerCapacity = 100f,
      NetworkFuelSupply = 10f,
      NetworkFuelCapacity = 20f,
      NetworkPowerDemand = 5f
    };
    displayData.Cached_NetworkDataString = PowerNetworkController.GenerateNetworkDataString(TestNetworkId, displayData);
    Assert.That(displayData.Cached_NetworkDataString, Does.Contain(TestNetworkId));
    Assert.That(displayData.Cached_NetworkDataString, Does.Contain("50/100"));

    PowerNetworkController.UpdateNetworkPowerData(TestNetworkId, displayData);
    Assert.That(PowerNetworkController.TryNetworkPowerData(TestNetworkId, out var fetched), Is.True);
    Assert.That(fetched, Is.SameAs(displayData));

    var originalCanShow = PowerNetworkController.CanShowNetworkData;
    try
    {
      PowerNetworkController.CanShowNetworkData = false;
      Assert.That(PowerNetworkController.GetNetworkPowerStatusString(TestNetworkId), Is.EqualTo(string.Empty));
      PowerNetworkController.CanShowNetworkData = true;
      Assert.That(PowerNetworkController.GetNetworkPowerStatusString(TestNetworkId), Is.EqualTo(displayData.Cached_NetworkDataString));
      Assert.That(PowerNetworkController.GetNetworkPowerStatusString("missing-net"), Is.EqualTo(string.Empty));
    }
    finally
    {
      PowerNetworkController.CanShowNetworkData = originalCanShow;
    }
  }

  [Test]
  public void UpdatePowerTranslations_RunsCleanlyWithoutLocalizationInstance()
  {
    Assert.DoesNotThrow(ModTranslations.UpdatePowerTranslations);
  }
}
