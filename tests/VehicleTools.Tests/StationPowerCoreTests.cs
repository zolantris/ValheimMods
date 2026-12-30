using NUnit.Framework;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.Fabrication;

namespace VehicleTools.Tests;

[TestFixture]
public class StationPowerCoreTests
{
  [TearDown]
  public void TearDown()
  {
    VehiclePowerConfigBridge.Reset();
  }

  [Test]
  public void Defaults_MatchMax100AndCore50_AndNoCoal()
  {
    var config = FabricationPowerConfig.Default;

    Assert.That(config.MaxStationCharge, Is.EqualTo(100f));
    Assert.That(config.ChargePerSurtlingCore, Is.EqualTo(50f));
    Assert.That(config.EnableSurtlingCorePower, Is.True);
    Assert.That(config.RequirePowerWithoutPowerSystem, Is.True);
    Assert.That(config.RefundUnspentCoresOnDestroy, Is.True);
    Assert.That(config.AllowCoalFallback, Is.False);
    Assert.That(config.CoalPerEitrUnit, Is.EqualTo(0f));
    Assert.That(config.ChargeItemPrefabName, Is.EqualTo("SurtlingCore"));
    Assert.That(FabricationZdoVars.StationCoreCharge, Does.StartWith("ValheimVehicles_"));
  }

  [Test]
  public void SanitizeNonNegative_HandlesNaNInfinityAndNegative()
  {
    Assert.That(StationPowerCore.SanitizeNonNegative(float.NaN), Is.EqualTo(0f));
    Assert.That(StationPowerCore.SanitizeNonNegative(float.PositiveInfinity), Is.EqualTo(0f));
    Assert.That(StationPowerCore.SanitizeNonNegative(float.NegativeInfinity), Is.EqualTo(0f));
    Assert.That(StationPowerCore.SanitizeNonNegative(-10f), Is.EqualTo(0f));
    Assert.That(StationPowerCore.SanitizeNonNegative(42.5f), Is.EqualTo(42.5f));
  }

  [Test]
  public void ComputeBuildAndScrapPowerCost_BehaveCorrectly()
  {
    var config = FabricationPowerConfig.Default;

    Assert.That(StationPowerCore.ComputeBuildPowerCost(0, 0, config), Is.EqualTo(0f));
    Assert.That(StationPowerCore.ComputeBuildPowerCost(10, 2, config), Is.EqualTo(50f));
    Assert.That(StationPowerCore.ComputeScrapPowerCost(0, 0, config), Is.EqualTo(0f));
    Assert.That(StationPowerCore.ComputeScrapPowerCost(10, 2, config), Is.EqualTo(25f));
    Assert.That(StationPowerCore.ComputeScrapPowerCost(1, 0, config), Is.EqualTo(15f));

    config.RequirePowerForScrap = false;
    Assert.That(StationPowerCore.ComputeScrapPowerCost(10, 2, config), Is.EqualTo(0f));
  }

  [Test]
  public void EvaluatePower_FollowsStrictPriorityWithoutCoal()
  {
    var config = FabricationPowerConfig.Default;

    var free = StationPowerCore.EvaluatePower(0f, false, 0f, 0f, config);
    Assert.That(free.HasSufficientPower, Is.True);
    Assert.That(free.SelectedSource, Is.EqualTo(StationPowerSource.FreePower));

    var eitr = StationPowerCore.EvaluatePower(50f, true, 75f, 100f, config);
    Assert.That(eitr.HasSufficientPower, Is.True);
    Assert.That(eitr.SelectedSource, Is.EqualTo(StationPowerSource.PowerNetworkEitr));

    var fallbackCore = StationPowerCore.EvaluatePower(50f, true, 20f, 50f, config);
    Assert.That(fallbackCore.HasSufficientPower, Is.True);
    Assert.That(fallbackCore.SelectedSource, Is.EqualTo(StationPowerSource.StationCoreCharge));

    var offlineCore = StationPowerCore.EvaluatePower(50f, false, 0f, 50f, config);
    Assert.That(offlineCore.HasSufficientPower, Is.True);
    Assert.That(offlineCore.SelectedSource, Is.EqualTo(StationPowerSource.StationCoreCharge));

    var insufficient = StationPowerCore.EvaluatePower(90f, false, 0f, 20f, config);
    Assert.That(insufficient.HasSufficientPower, Is.False);
    Assert.That(insufficient.SelectedSource, Is.EqualTo(StationPowerSource.None));
    Assert.That(insufficient.CoresNeededToMeetRequirement, Is.EqualTo(2));

    config.RequirePowerWithoutPowerSystem = false;
    var bypass = StationPowerCore.EvaluatePower(90f, false, 0f, 0f, config);
    Assert.That(bypass.HasSufficientPower, Is.True);
    Assert.That(bypass.SelectedSource, Is.EqualTo(StationPowerSource.FreePower));
  }

  [Test]
  public void TryAddCores_SupportsSingleFillClampAndRejections()
  {
    var config = FabricationPowerConfig.Default;

    var addOne = StationPowerCore.TryAddCores(0f, 1, config);
    Assert.That(addOne.Accepted, Is.True);
    Assert.That(addOne.CoresConsumed, Is.EqualTo(1));
    Assert.That(addOne.ChargeAdded, Is.EqualTo(50f));
    Assert.That(addOne.NewStationCharge, Is.EqualTo(50f));

    var fill = StationPowerCore.TryAddCores(0f, 5, config);
    Assert.That(fill.Accepted, Is.True);
    Assert.That(fill.CoresConsumed, Is.EqualTo(2));
    Assert.That(fill.NewStationCharge, Is.EqualTo(100f));

    var partialClamp = StationPowerCore.TryAddCores(80f, 1, config);
    Assert.That(partialClamp.Accepted, Is.True);
    Assert.That(partialClamp.CoresConsumed, Is.EqualTo(1));
    Assert.That(partialClamp.ChargeAdded, Is.EqualTo(20f));
    Assert.That(partialClamp.NewStationCharge, Is.EqualTo(100f));

    var full = StationPowerCore.TryAddCores(100f, 1, config);
    Assert.That(full.Accepted, Is.False);
    Assert.That(full.RejectionReason, Is.EqualTo(StationChargeRejectionReason.StationFull));

    var invalidAmount = StationPowerCore.TryAddCores(0f, 0, config);
    Assert.That(invalidAmount.Accepted, Is.False);
    Assert.That(invalidAmount.RejectionReason, Is.EqualTo(StationChargeRejectionReason.InvalidAmount));

    config.EnableSurtlingCorePower = false;
    var disabled = StationPowerCore.TryAddCores(0f, 1, config);
    Assert.That(disabled.Accepted, Is.False);
    Assert.That(disabled.RejectionReason, Is.EqualTo(StationChargeRejectionReason.Disabled));
  }

  [Test]
  public void TryDeductStationCharge_AndRefundWholeCores_AndMatchItem()
  {
    Assert.That(StationPowerCore.TryDeductStationCharge(50f, 50f, out var rem), Is.True);
    Assert.That(rem, Is.EqualTo(0f));

    Assert.That(StationPowerCore.TryDeductStationCharge(40f, 50f, out var unchanged), Is.False);
    Assert.That(unchanged, Is.EqualTo(40f));

    Assert.That(StationPowerCore.TryDeductStationCharge(25f, 0f, out var zeroCost), Is.True);
    Assert.That(zeroCost, Is.EqualTo(25f));

    Assert.That(StationPowerCore.ComputeRefundableWholeCores(0f, 50f), Is.EqualTo(0));
    Assert.That(StationPowerCore.ComputeRefundableWholeCores(49f, 50f), Is.EqualTo(0));
    Assert.That(StationPowerCore.ComputeRefundableWholeCores(50f, 50f), Is.EqualTo(1));
    Assert.That(StationPowerCore.ComputeRefundableWholeCores(100f, 50f), Is.EqualTo(2));
    Assert.That(StationPowerCore.ComputeRefundableWholeCores(100f, 0f), Is.EqualTo(0));

    var config = FabricationPowerConfig.Default;
    Assert.That(StationPowerCore.IsMatchingChargeItem("SurtlingCore", config), Is.True);
    Assert.That(StationPowerCore.IsMatchingChargeItem("surtlingcore(Clone)", config), Is.True);
    Assert.That(StationPowerCore.IsMatchingChargeItem("Coal", config), Is.False);
    Assert.That(StationPowerCore.IsMatchingChargeItem("", config), Is.False);
  }

  [Test]
  public void FabricationConfig_PowerSystemOverridesTakePrecedence()
  {
    VehiclePowerConfigBridge.StationMaxChargeProvider = () => 250f;
    VehiclePowerConfigBridge.StationChargePerSurtlingCoreProvider = () => 75f;
    VehiclePowerConfigBridge.StationEnableSurtlingCorePowerProvider = () => false;
    VehiclePowerConfigBridge.StationRefundCoresOnDestroyProvider = () => false;

    var config = FabricationConfig.GetPowerConfig();

    Assert.That(config.MaxStationCharge, Is.EqualTo(250f));
    Assert.That(config.ChargePerSurtlingCore, Is.EqualTo(75f));
    Assert.That(config.EnableSurtlingCorePower, Is.False);
    Assert.That(config.RefundUnspentCoresOnDestroy, Is.False);
    Assert.That(config.AllowCoalFallback, Is.False);
  }
}
