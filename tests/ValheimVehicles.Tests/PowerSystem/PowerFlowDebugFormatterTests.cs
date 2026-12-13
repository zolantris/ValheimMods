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
