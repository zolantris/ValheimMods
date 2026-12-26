using System;
using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsPowerCostHelperTests
{
  [Test]
  public void GetEffectiveTransferCost_WhenDisabledOrInvalid_ReturnsZero()
  {
    Assert.That(LogisticsPowerCostHelper.GetEffectiveTransferCost(null), Is.EqualTo(0f));

    var disabled = new LogisticsGlobalDefaults { RequireEitrPower = false, EitrCostPerTransfer = 5f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveTransferCost(disabled), Is.EqualTo(0f));

    var zeroCost = new LogisticsGlobalDefaults { RequireEitrPower = true, EitrCostPerTransfer = 0f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveTransferCost(zeroCost), Is.EqualTo(0f));

    var negativeCost = new LogisticsGlobalDefaults { RequireEitrPower = true, EitrCostPerTransfer = -2f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveTransferCost(negativeCost), Is.EqualTo(0f));

    var nanCost = new LogisticsGlobalDefaults { RequireEitrPower = true, EitrCostPerTransfer = float.NaN };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveTransferCost(nanCost), Is.EqualTo(0f));

    var infCost = new LogisticsGlobalDefaults { RequireEitrPower = true, EitrCostPerTransfer = float.PositiveInfinity };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveTransferCost(infCost), Is.EqualTo(0f));
  }

  [Test]
  public void GetEffectiveTransferCost_WhenEnabledAndPositive_ReturnsConfiguredCost()
  {
    var defaults = new LogisticsGlobalDefaults { RequireEitrPower = true, EitrCostPerTransfer = 2.5f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveTransferCost(defaults), Is.EqualTo(2.5f).Within(1e-5f));
  }

  [Test]
  public void GetEffectiveCollectorStackCost_WhenDisabledOrInvalid_ReturnsZero()
  {
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorStackCost(null), Is.EqualTo(0f));

    var disabled = new LogisticsGlobalDefaults { RequireEitrPower = false, CollectorEitrCostPerStack = 5f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorStackCost(disabled), Is.EqualTo(0f));

    var zeroCost = new LogisticsGlobalDefaults { RequireEitrPower = true, CollectorEitrCostPerStack = 0f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorStackCost(zeroCost), Is.EqualTo(0f));

    var negativeCost = new LogisticsGlobalDefaults { RequireEitrPower = true, CollectorEitrCostPerStack = -1f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorStackCost(negativeCost), Is.EqualTo(0f));

    var nanCost = new LogisticsGlobalDefaults { RequireEitrPower = true, CollectorEitrCostPerStack = float.NaN };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorStackCost(nanCost), Is.EqualTo(0f));

    var infCost = new LogisticsGlobalDefaults { RequireEitrPower = true, CollectorEitrCostPerStack = float.PositiveInfinity };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorStackCost(infCost), Is.EqualTo(0f));
  }

  [Test]
  public void GetEffectiveCollectorStackCost_WhenEnabledAndPositive_ReturnsConfiguredCost()
  {
    var defaults = new LogisticsGlobalDefaults { RequireEitrPower = true, CollectorEitrCostPerStack = 0.75f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorStackCost(defaults), Is.EqualTo(0.75f).Within(1e-5f));
  }

  [Test]
  public void SumAvailableEnergy_HandlesNullEmptyAndInvalidValues()
  {
    Assert.That(LogisticsPowerCostHelper.SumAvailableEnergy(null), Is.EqualTo(0f));
    Assert.That(LogisticsPowerCostHelper.SumAvailableEnergy(Array.Empty<float>()), Is.EqualTo(0f));

    var energies = new[] { 3.5f, -1f, float.NaN, float.PositiveInfinity, 0f, 1.5f };
    Assert.That(LogisticsPowerCostHelper.SumAvailableEnergy(energies), Is.EqualTo(5.0f).Within(1e-5f));
  }

  [Test]
  public void TryPlanNetworkDrain_NullDeductions_Throws()
  {
    Assert.Throws<ArgumentNullException>(() =>
      LogisticsPowerCostHelper.TryPlanNetworkDrain(new[] { 10f }, 1f, null!));
  }

  [Test]
  public void TryPlanNetworkDrain_ZeroOrInvalidCost_SucceedsWithNoDeductions()
  {
    var deductions = new List<LogisticsStorageDeduction>();
    Assert.That(LogisticsPowerCostHelper.TryPlanNetworkDrain(null, 0f, deductions), Is.True);
    Assert.That(deductions, Is.Empty);

    Assert.That(LogisticsPowerCostHelper.TryPlanNetworkDrain(null, float.NaN, deductions), Is.True);
    Assert.That(deductions, Is.Empty);
  }

  [Test]
  public void TryPlanNetworkDrain_InsufficientOrEmptyStorage_ReturnsFalse()
  {
    var deductions = new List<LogisticsStorageDeduction>();
    Assert.That(LogisticsPowerCostHelper.TryPlanNetworkDrain(null, 1f, deductions), Is.False);
    Assert.That(LogisticsPowerCostHelper.TryPlanNetworkDrain(Array.Empty<float>(), 1f, deductions), Is.False);
    Assert.That(LogisticsPowerCostHelper.TryPlanNetworkDrain(new[] { 0.4f, 0.5f }, 1f, deductions), Is.False);
    Assert.That(deductions, Is.Empty);
  }

  [Test]
  public void TryPlanNetworkDrain_DrainsHighestEnergyStoragesFirst()
  {
    var energies = new[] { 1.0f, 5.0f, 3.0f, 0f };
    var deductions = new List<LogisticsStorageDeduction>();

    var ok = LogisticsPowerCostHelper.TryPlanNetworkDrain(energies, 6.5f, deductions);

    Assert.That(ok, Is.True);
    Assert.That(deductions.Count, Is.EqualTo(2));
    Assert.That(deductions[0].StorageIndex, Is.EqualTo(1));
    Assert.That(deductions[0].Amount, Is.EqualTo(5.0f).Within(1e-4f));
    Assert.That(deductions[1].StorageIndex, Is.EqualTo(2));
    Assert.That(deductions[1].Amount, Is.EqualTo(1.5f).Within(1e-4f));
  }

  [Test]
  public void TryPlanNetworkDrain_TieBreaksByIndex()
  {
    var energies = new[] { 2.0f, 2.0f };
    var deductions = new List<LogisticsStorageDeduction>();

    var ok = LogisticsPowerCostHelper.TryPlanNetworkDrain(energies, 1.5f, deductions);

    Assert.That(ok, Is.True);
    Assert.That(deductions.Count, Is.EqualTo(1));
    Assert.That(deductions[0].StorageIndex, Is.EqualTo(0));
    Assert.That(deductions[0].Amount, Is.EqualTo(1.5f).Within(1e-4f));
  }

  [Test]
  public void TrySelectAndPlanTransferDrain_NullDeductions_Throws()
  {
    Assert.Throws<ArgumentNullException>(() =>
      LogisticsPowerCostHelper.TrySelectAndPlanTransferDrain(null, null, false, false, null, out _, null!));
  }

  [Test]
  public void TrySelectAndPlanTransferDrain_WhenEitrDisabled_AllowsFreeTransferWithoutPower()
  {
    var defaults = new LogisticsGlobalDefaults { RequireEitrPower = false, EitrCostPerTransfer = 5f };
    var deductions = new List<LogisticsStorageDeduction>();

    var ok = LogisticsPowerCostHelper.TrySelectAndPlanTransferDrain(
      null,
      null,
      sourceConnected: false,
      destConnected: false,
      defaults,
      out var paidByDest,
      deductions);

    Assert.That(ok, Is.True);
    Assert.That(paidByDest, Is.False);
    Assert.That(deductions, Is.Empty);
  }

  [Test]
  public void TrySelectAndPlanTransferDrain_PrefersSourceThenFallsBackToDest()
  {
    var defaults = new LogisticsGlobalDefaults
    {
      RequireEitrPower = true,
      EitrCostPerTransfer = 2.0f,
      RequireBothCratesPowered = false
    };
    var deductions = new List<LogisticsStorageDeduction>();

    // Source has enough -> paid by source
    var okSrc = LogisticsPowerCostHelper.TrySelectAndPlanTransferDrain(
      new[] { 5.0f },
      new[] { 10.0f },
      sourceConnected: true,
      destConnected: true,
      defaults,
      out var paidByDest1,
      deductions);

    Assert.That(okSrc, Is.True);
    Assert.That(paidByDest1, Is.False);
    Assert.That(deductions.Count, Is.EqualTo(1));
    Assert.That(deductions[0].Amount, Is.EqualTo(2.0f).Within(1e-4f));

    // Source unpowered, dest powered -> falls back to dest
    var okDst = LogisticsPowerCostHelper.TrySelectAndPlanTransferDrain(
      Array.Empty<float>(),
      new[] { 3.0f },
      sourceConnected: false,
      destConnected: true,
      defaults,
      out var paidByDest2,
      deductions);

    Assert.That(okDst, Is.True);
    Assert.That(paidByDest2, Is.True);
    Assert.That(deductions.Count, Is.EqualTo(1));
    Assert.That(deductions[0].Amount, Is.EqualTo(2.0f).Within(1e-4f));

    // Neither has enough -> blocked
    var okNone = LogisticsPowerCostHelper.TrySelectAndPlanTransferDrain(
      new[] { 1.0f },
      new[] { 1.0f },
      sourceConnected: true,
      destConnected: true,
      defaults,
      out _,
      deductions);

    Assert.That(okNone, Is.False);
    Assert.That(deductions, Is.Empty);
  }

  [Test]
  public void TrySelectAndPlanTransferDrain_RequireBothCratesPowered_BlocksWhenOneSideDisconnected()
  {
    var defaults = new LogisticsGlobalDefaults
    {
      RequireEitrPower = true,
      EitrCostPerTransfer = 1.0f,
      RequireBothCratesPowered = true
    };
    var deductions = new List<LogisticsStorageDeduction>();

    var ok = LogisticsPowerCostHelper.TrySelectAndPlanTransferDrain(
      new[] { 10.0f },
      Array.Empty<float>(),
      sourceConnected: true,
      destConnected: false,
      defaults,
      out _,
      deductions);

    Assert.That(ok, Is.False);
    Assert.That(deductions, Is.Empty);
  }

  [Test]
  public void ComputeRefundedEnergy_ClampsToCapacityAndSanitizesInvalidInputs()
  {
    Assert.That(LogisticsPowerCostHelper.ComputeRefundedEnergy(8f, 10f, 5f), Is.EqualTo(10f).Within(1e-4f));
    Assert.That(LogisticsPowerCostHelper.ComputeRefundedEnergy(3f, 10f, 2f), Is.EqualTo(5f).Within(1e-4f));
    Assert.That(LogisticsPowerCostHelper.ComputeRefundedEnergy(3f, 0f, 2f), Is.EqualTo(5f).Within(1e-4f));
    Assert.That(LogisticsPowerCostHelper.ComputeRefundedEnergy(float.NaN, 10f, -5f), Is.EqualTo(0f).Within(1e-4f));
  }

  [Test]
  public void GetEffectiveCollectorPullCost_ScalesWithDistanceAndRespectsConfig()
  {
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(null, 10f), Is.EqualTo(0f));

    var disabled = new LogisticsGlobalDefaults { RequireEitrPower = false, CollectorEitrCostPerStack = 0.5f, CollectorEitrCostPerMeter = 0.1f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(disabled, 20f), Is.EqualTo(0f));

    var defaults = new LogisticsGlobalDefaults
    {
      RequireEitrPower = true,
      CollectorEitrCostPerStack = 0.1f,
      CollectorEitrCostPerMeter = 0.05f
    };

    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(defaults, 0f), Is.EqualTo(0.1f).Within(1e-4f));
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(defaults, 10f), Is.EqualTo(0.6f).Within(1e-4f));
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(defaults, 40f), Is.EqualTo(2.1f).Within(1e-4f));
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(defaults, -5f), Is.EqualTo(0.1f).Within(1e-4f));
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(defaults, float.NaN), Is.EqualTo(0.1f).Within(1e-4f));
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(defaults, float.PositiveInfinity), Is.EqualTo(0.1f).Within(1e-4f));

    var zeroPerMeter = new LogisticsGlobalDefaults { RequireEitrPower = true, CollectorEitrCostPerStack = 0.25f, CollectorEitrCostPerMeter = 0f };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(zeroPerMeter, 25f), Is.EqualTo(0.25f).Within(1e-4f));

    var invalidPerMeter = new LogisticsGlobalDefaults { RequireEitrPower = true, CollectorEitrCostPerStack = 0.25f, CollectorEitrCostPerMeter = float.NaN };
    Assert.That(LogisticsPowerCostHelper.GetEffectiveCollectorPullCost(invalidPerMeter, 25f), Is.EqualTo(0.25f).Within(1e-4f));
  }
}
