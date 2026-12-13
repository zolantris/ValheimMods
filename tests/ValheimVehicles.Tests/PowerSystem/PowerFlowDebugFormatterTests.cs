using NUnit.Framework;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
public class PowerFlowDebugFormatterTests
{
  [Test]
  public void MaxOutputPerSecond_ZeroWithoutFuel_CappedWithFuel()
  {
    var src = new PowerSourceData();
    Assert.That(src.GetMaxOutputPerSecond(), Is.EqualTo(0f));
    src.Fuel = 5f;
    Assert.That(src.GetMaxOutputPerSecond(), Is.GreaterThan(0f).And.LessThanOrEqualTo(100f));
  }

  [Test]
  public void Generator_NeverBurnsFasterThanConsumptionRate()
  {
    var original = PowerSourceData.FuelConsumptionRateDefault;
    try
    {
      // simulates the config value being applied, then properties refreshing.
      PowerSourceData.FuelConsumptionRateDefault = 0.1f;
      var src = new PowerSourceData { Fuel = 13f };
      src.OnPropertiesUpdate();
      Assert.That(src.FuelConsumptionRate, Is.EqualTo(0.1f).Within(0.0001f));
      var offered = src.RequestAvailablePower(1f, 10000f, true);
      src.CommitEnergyUsed(offered);
      Assert.That(13f - src.Fuel, Is.LessThanOrEqualTo(0.1f + 0.001f));

      // config changes later are picked up on refresh (regression: stale 1/s rate)
      PowerSourceData.FuelConsumptionRateDefault = 0.5f;
      src.OnPropertiesUpdate();
      Assert.That(src.FuelConsumptionRate, Is.EqualTo(0.5f).Within(0.0001f));
    }
    finally
    {
      PowerSourceData.FuelConsumptionRateDefault = original;
    }
  }

  [Test]
  public void Generator_NeverBurnsFasterThanConsumptionRate()
  {
    var original = PowerSourceData.FuelConsumptionRateDefault;
    try
    {
      // simulates the config value being applied, then properties refreshing.
      PowerSourceData.FuelConsumptionRateDefault = 0.1f;
      var src = new PowerSourceData { Fuel = 13f };
      src.OnPropertiesUpdate();
      Assert.That(src.FuelConsumptionRate, Is.EqualTo(0.1f).Within(0.0001f));
      var offered = src.RequestAvailablePower(1f, 10000f, true);
      src.CommitEnergyUsed(offered);
      Assert.That(13f - src.Fuel, Is.LessThanOrEqualTo(0.1f + 0.001f));

      // config changes later are picked up on refresh (regression: stale 1/s rate)
      PowerSourceData.FuelConsumptionRateDefault = 0.5f;
      src.OnPropertiesUpdate();
      Assert.That(src.FuelConsumptionRate, Is.EqualTo(0.5f).Within(0.0001f));
    }
    finally
    {
      PowerSourceData.FuelConsumptionRateDefault = original;
    }
  }

  [Test]
  public void RateStatus_ReportsNoFuel_AndGeneration()
  {
    var sim = new PowerSimulationData { DeltaTime = 1f };
    var src = new PowerSourceData();
    sim.Sources.Add(src);
    Assert.That(PowerFlowDebugFormatter.FormatRateStatus(sim), Does.Contain("No fuel"));
    src.Fuel = 10f;
    Assert.That(PowerFlowDebugFormatter.FormatRateStatus(sim), Does.Contain("Eitr/s: +").And.Contain("Idle"));
  }

  [Test]
  public void Format_NullSimData_ReportsUnavailable_AndListsSources()
  {
    Assert.That(PowerFlowDebugFormatter.Format("", null), Does.Contain("unavailable"));
    var sim = new PowerSimulationData();
    sim.Sources.Add(new PowerSourceData { Fuel = 13f });
    var text = PowerFlowDebugFormatter.Format("net", sim);
    Assert.That(text, Does.Contain("Fuel 13.00").And.Contain("Sources: 1"));
  }
}


