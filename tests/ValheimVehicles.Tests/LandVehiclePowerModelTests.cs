using NUnit.Framework;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests;

[TestFixture]
public class LandVehiclePowerModelTests
{
  [Test]
  public void CalculateStepEitrCost_DrivingForward_ChargesDistanceBasedCost()
  {
    var config = LandVehiclePowerConfig.Default;

    var cost = LandVehiclePowerModel.CalculateStepEitrCost(
      deltaMeters: 100f,
      deltaYawDegrees: 15f,
      inputMovement: 1f,
      inputTurnForce: 0.5f,
      in config);

    Assert.That(cost, Is.EqualTo(5f).Within(0.0001f));
  }

  [Test]
  public void CalculateStepEitrCost_TurningInPlace_ChargesLowYawCost()
  {
    var config = LandVehiclePowerConfig.Default;

    var fullSpinCost = LandVehiclePowerModel.CalculateStepEitrCost(
      deltaMeters: 0.5f,
      deltaYawDegrees: -360f,
      inputMovement: 0f,
      inputTurnForce: 1f,
      in config);

    var driving100mCost = LandVehiclePowerModel.CalculateStepEitrCost(
      deltaMeters: 100f,
      deltaYawDegrees: 0f,
      inputMovement: 1f,
      inputTurnForce: 0f,
      in config);

    Assert.That(fullSpinCost, Is.EqualTo(0.72f).Within(0.0001f));
    Assert.That(fullSpinCost, Is.LessThan(driving100mCost));
  }

  [Test]
  public void CalculateStepEitrCost_IdleOrCoasting_CostsZero()
  {
    var config = LandVehiclePowerConfig.Default;

    var coastCost = LandVehiclePowerModel.CalculateStepEitrCost(
      deltaMeters: 25f,
      deltaYawDegrees: 45f,
      inputMovement: 0f,
      inputTurnForce: 0f,
      in config);

    Assert.That(coastCost, Is.EqualTo(0f));
  }

  [Test]
  public void CalculateStepEitrCost_WhenPowerNotRequired_CostsZero()
  {
    var config = LandVehiclePowerConfig.Default;
    config.RequirePower = false;

    var cost = LandVehiclePowerModel.CalculateStepEitrCost(
      deltaMeters: 100f,
      deltaYawDegrees: 90f,
      inputMovement: 1f,
      inputTurnForce: 1f,
      in config);

    Assert.That(cost, Is.EqualTo(0f));
  }

  [Test]
  public void CanMove_BlocksWhenBothInternalAndStorageAreEmpty()
  {
    var config = LandVehiclePowerConfig.Default;

    Assert.That(LandVehiclePowerModel.CanMove(0f, 0f, in config), Is.False);
    Assert.That(LandVehiclePowerModel.CanMove(1f, 0f, in config), Is.True);
    Assert.That(LandVehiclePowerModel.CanMove(0f, 1f, in config), Is.True);

    config.RequirePower = false;
    Assert.That(LandVehiclePowerModel.CanMove(0f, 0f, in config), Is.True);
  }

  [Test]
  public void ConsumeEitr_DrawsFromOnboardStorageFirstThenFallsBackToInternal()
  {
    var config = LandVehiclePowerConfig.Default;

    // Storage covers full cost
    var storageOnly = LandVehiclePowerModel.ConsumeEitr(10f, internalEitr: 50f, onboardStorageEitr: 25f, in config);
    Assert.That(storageOnly.ConsumedFromStorage, Is.EqualTo(10f).Within(0.0001f));
    Assert.That(storageOnly.ConsumedFromInternal, Is.EqualTo(0f).Within(0.0001f));
    Assert.That(storageOnly.RemainingStorageEitr, Is.EqualTo(15f).Within(0.0001f));
    Assert.That(storageOnly.RemainingInternalEitr, Is.EqualTo(50f).Within(0.0001f));
    Assert.That(storageOnly.HasPowerRemaining, Is.True);

    // Spills over from storage into internal
    var spillOver = LandVehiclePowerModel.ConsumeEitr(30f, internalEitr: 50f, onboardStorageEitr: 10f, in config);
    Assert.That(spillOver.ConsumedFromStorage, Is.EqualTo(10f).Within(0.0001f));
    Assert.That(spillOver.ConsumedFromInternal, Is.EqualTo(20f).Within(0.0001f));
    Assert.That(spillOver.RemainingStorageEitr, Is.EqualTo(0f).Within(0.0001f));
    Assert.That(spillOver.RemainingInternalEitr, Is.EqualTo(30f).Within(0.0001f));
    Assert.That(spillOver.HasPowerRemaining, Is.True);

    // Drains both pools completely
    var depleted = LandVehiclePowerModel.ConsumeEitr(100f, internalEitr: 20f, onboardStorageEitr: 10f, in config);
    Assert.That(depleted.ConsumedFromStorage, Is.EqualTo(10f).Within(0.0001f));
    Assert.That(depleted.ConsumedFromInternal, Is.EqualTo(20f).Within(0.0001f));
    Assert.That(depleted.RemainingStorageEitr, Is.EqualTo(0f));
    Assert.That(depleted.RemainingInternalEitr, Is.EqualTo(0f));
    Assert.That(depleted.HasPowerRemaining, Is.False);
  }

  [Test]
  public void ConsumeEitr_WhenZeroCostOrPowerNotRequired_DoesNotDeduct()
  {
    var config = LandVehiclePowerConfig.Default;

    var zeroCost = LandVehiclePowerModel.ConsumeEitr(0f, internalEitr: 40f, onboardStorageEitr: 10f, in config);
    Assert.That(zeroCost.TotalCost, Is.EqualTo(0f));
    Assert.That(zeroCost.RemainingInternalEitr, Is.EqualTo(40f));
    Assert.That(zeroCost.RemainingStorageEitr, Is.EqualTo(10f));
    Assert.That(zeroCost.HasPowerRemaining, Is.True);

    config.RequirePower = false;
    var noPowerRequired = LandVehiclePowerModel.ConsumeEitr(50f, internalEitr: 0f, onboardStorageEitr: 0f, in config);
    Assert.That(noPowerRequired.TotalCost, Is.EqualTo(0f));
    Assert.That(noPowerRequired.HasPowerRemaining, Is.True);
  }

  [Test]
  public void DefaultConfig_UsesBuiltInCapacity50AndRateLimit5()
  {
    var config = LandVehiclePowerConfig.Default;
    Assert.That(config.InternalEitrCapacity, Is.EqualTo(50f));
    Assert.That(config.InternalChargeRatePerSecond, Is.EqualTo(5f));
  }

  [Test]
  public void ChargeInternalEitr_RateClampsAndCapsAtInternalCapacity()
  {
    var config = LandVehiclePowerConfig.Default; // 5 Eitr/sec

    // Rate-clamped: 5 * 0.5s = 2.5 Eitr even when generator has 50 available
    var transferred1 = LandVehiclePowerModel.ChargeInternalEitr(
      currentInternalEitr: 10f,
      internalCapacity: 50f,
      availableGeneratorEnergy: 50f,
      deltaSeconds: 0.5f,
      in config,
      out var updated1);
    Assert.That(transferred1, Is.EqualTo(2.5f).Within(0.0001f));
    Assert.That(updated1, Is.EqualTo(12.5f).Within(0.0001f));

    // Capped at internal capacity
    var transferred2 = LandVehiclePowerModel.ChargeInternalEitr(
      currentInternalEitr: 48f,
      internalCapacity: 50f,
      availableGeneratorEnergy: 50f,
      deltaSeconds: 1f,
      in config,
      out var updated2);
    Assert.That(transferred2, Is.EqualTo(2f).Within(0.0001f));
    Assert.That(updated2, Is.EqualTo(50f).Within(0.0001f));

    // Already full -> 0 transferred
    var transferred3 = LandVehiclePowerModel.ChargeInternalEitr(
      currentInternalEitr: 50f,
      internalCapacity: 50f,
      availableGeneratorEnergy: 50f,
      deltaSeconds: 1f,
      in config,
      out var updated3);
    Assert.That(transferred3, Is.EqualTo(0f));
    Assert.That(updated3, Is.EqualTo(50f));
  }

  [Test]
  public void ChargeInternalEitrWithBudget_SharesSingleRateCapAcrossMultipleSources()
  {
    var config = LandVehiclePowerConfig.Default; // 5 Eitr/sec
    var budget = LandVehiclePowerModel.ComputeMaxInternalChargeTransfer(deltaSeconds: 1f, in config);
    Assert.That(budget, Is.EqualTo(5f).Within(0.0001f));

    // First source only offers 3 Eitr -> draws 3, leaving 2 Eitr in tick budget
    var fromGen1 = LandVehiclePowerModel.ChargeInternalEitrWithBudget(
      currentInternalEitr: 0f,
      internalCapacity: 50f,
      availableEnergy: 3f,
      ref budget,
      out var current);
    Assert.That(fromGen1, Is.EqualTo(3f).Within(0.0001f));
    Assert.That(current, Is.EqualTo(3f).Within(0.0001f));
    Assert.That(budget, Is.EqualTo(2f).Within(0.0001f));

    // Second source offers 100 Eitr -> capped to remaining 2 Eitr budget
    var fromGen2 = LandVehiclePowerModel.ChargeInternalEitrWithBudget(
      currentInternalEitr: current,
      internalCapacity: 50f,
      availableEnergy: 100f,
      ref budget,
      out current);
    Assert.That(fromGen2, Is.EqualTo(2f).Within(0.0001f));
    Assert.That(current, Is.EqualTo(5f).Within(0.0001f));
    Assert.That(budget, Is.EqualTo(0f).Within(0.0001f));

    // Third source cannot draw anything once budget is exhausted
    var fromStorage = LandVehiclePowerModel.ChargeInternalEitrWithBudget(
      currentInternalEitr: current,
      internalCapacity: 50f,
      availableEnergy: 100f,
      ref budget,
      out current);
    Assert.That(fromStorage, Is.EqualTo(0f));
    Assert.That(current, Is.EqualTo(5f).Within(0.0001f));
  }

  [Test]
  public void EdgeCases_NaNInfinityAndNegativeInputs_AreSanitizedSafely()
  {
    var config = LandVehiclePowerConfig.Default;

    Assert.That(LandVehiclePowerModel.GetTotalAvailableEitr(float.NaN, float.PositiveInfinity), Is.EqualTo(0f));
    Assert.That(LandVehiclePowerModel.GetTotalAvailableEitr(-10f, -5f), Is.EqualTo(0f));
    Assert.That(LandVehiclePowerModel.CalculateStepEitrCost(float.NaN, float.NegativeInfinity, 1f, 0f, in config), Is.EqualTo(0f));

    var consumed = LandVehiclePowerModel.ConsumeEitr(float.NaN, float.NegativeInfinity, -10f, in config);
    Assert.That(consumed.TotalCost, Is.EqualTo(0f));
    Assert.That(consumed.RemainingInternalEitr, Is.EqualTo(0f));
    Assert.That(consumed.RemainingStorageEitr, Is.EqualTo(0f));
    Assert.That(consumed.HasPowerRemaining, Is.False);

    var charged = LandVehiclePowerModel.ChargeInternalEitr(float.NaN, 100f, float.PositiveInfinity, -1f, in config, out var updated);
    Assert.That(charged, Is.EqualTo(0f));
    Assert.That(updated, Is.EqualTo(0f));
  }

  [Test]
  public void FormatHoverStatus_ShowsInternalStorageAndLowPowerStates()
  {
    var internalOnly = LandVehiclePowerModel.FormatHoverStatus(80f, 100f, 0f, 0f, "Low Power");
    Assert.That(internalOnly, Does.Contain("80/100"));
    Assert.That(internalOnly, Does.Contain("#66E0FF"));
    Assert.That(internalOnly, Does.Not.Contain("Low Power"));

    var withStorageLow = LandVehiclePowerModel.FormatHoverStatus(10f, 100f, 5f, 100f, "Low Power");
    Assert.That(withStorageLow, Does.Contain("15/200"));
    Assert.That(withStorageLow, Does.Contain("orange"));
    Assert.That(withStorageLow, Does.Contain("Internal 10/100 + Storage 5/100"));

    var empty = LandVehiclePowerModel.FormatHoverStatus(0f, 100f, 0f, 0f, "Low Power");
    Assert.That(empty, Does.Contain("0/100"));
    Assert.That(empty, Does.Contain("red"));
    Assert.That(empty, Does.Contain("Low Power"));
  }

  [Test]
  public void FormatDrivingHudText_ShowsEitrNumbersAndNoEitrWarning()
  {
    var normal = LandVehiclePowerModel.FormatDrivingHudText(85f, 100f, 0f, 0f);
    Assert.That(normal, Is.EqualTo("<color=#66E0FF>EITR 85/100</color>"));

    var lowWithState = LandVehiclePowerModel.FormatDrivingHudText(10f, 100f, 5f, 100f, "BRAKING");
    Assert.That(lowWithState, Is.EqualTo("BRAKING\n<color=orange>EITR 15/200</color>"));

    var empty = LandVehiclePowerModel.FormatDrivingHudText(0f, 100f, 0f, 0f, "BRAKING");
    Assert.That(empty, Is.EqualTo("BRAKING\n<color=red>NO EITR (0/100)</color>"));
  }
}
