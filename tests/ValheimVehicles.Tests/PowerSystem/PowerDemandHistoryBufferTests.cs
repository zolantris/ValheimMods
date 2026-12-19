using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;

namespace ValheimVehicles.Tests.PowerSystem
{
  [TestFixture]
  public class PowerDemandHistoryBufferTests
  {
    [TearDown]
    public void TearDown()
    {
      PowerNetworkDemandHistoryStore.Clear();
    }

    [Test]
    public void RingBuffer_NeverExceedsCapacity_AndReturnsNewestFirst()
    {
      var buffer = new PowerDemandHistoryBuffer(capacity: 4, retentionWindowSeconds: 300f);

      for (var i = 1; i <= 7; i++)
      {
        buffer.Record(new PowerDemandHistoryEntry(i * 10f, PowerDemandEventKind.ConsumerDemand, i, 100f, true));
      }

      Assert.That(buffer.Count, Is.EqualTo(4));
      Assert.That(buffer.Capacity, Is.EqualTo(4));
      Assert.That(buffer.RetentionWindowSeconds, Is.EqualTo(300f));

      var recent = new List<PowerDemandHistoryEntry>();
      var count = buffer.GetRecentEntries(nowSeconds: 100f, recent);

      Assert.That(count, Is.EqualTo(4));
      Assert.That(recent[0].TimestampSeconds, Is.EqualTo(70f));
      Assert.That(recent[1].TimestampSeconds, Is.EqualTo(60f));
      Assert.That(recent[2].TimestampSeconds, Is.EqualTo(50f));
      Assert.That(recent[3].TimestampSeconds, Is.EqualTo(40f));

      buffer.Clear();
      Assert.That(buffer.Count, Is.EqualTo(0));
    }

    [Test]
    public void RingBuffer_FiltersEntriesOlderThanFiveMinutes()
    {
      var buffer = new PowerDemandHistoryBuffer(capacity: 16, retentionWindowSeconds: 300f);
      buffer.Record(new PowerDemandHistoryEntry(50f, PowerDemandEventKind.ConsumerDemand, 10f, 50f, true));
      buffer.Record(new PowerDemandHistoryEntry(100f, PowerDemandEventKind.ConduitCharge, 5f, 50f, true));
      buffer.Record(new PowerDemandHistoryEntry(399f, PowerDemandEventKind.VehicleCharge, 20f, 50f, true));

      var recent = new List<PowerDemandHistoryEntry>();
      // At now = 400s, cutoff = 100s -> 50s is expired, 100s and 399s are included
      var count = buffer.GetRecentEntries(nowSeconds: 400f, recent);

      Assert.That(count, Is.EqualTo(2));
      Assert.That(recent[0].TimestampSeconds, Is.EqualTo(399f));
      Assert.That(recent[1].TimestampSeconds, Is.EqualTo(100f));
    }

    [Test]
    public void RingBuffer_IgnoresNaNAndInfinityTimestamps()
    {
      var buffer = new PowerDemandHistoryBuffer();
      buffer.Record(new PowerDemandHistoryEntry(float.NaN, PowerDemandEventKind.ConsumerDemand, 1f, 1f, true));
      buffer.Record(new PowerDemandHistoryEntry(float.PositiveInfinity, PowerDemandEventKind.ConsumerDemand, 1f, 1f, true));

      Assert.That(buffer.Count, Is.EqualTo(0));
      var recent = new List<PowerDemandHistoryEntry>();
      Assert.That(buffer.GetRecentEntries(float.NaN, recent), Is.EqualTo(0));
    }

    [Test]
    public void Store_PruneInactiveNetworks_RemovesStaleEntries()
    {
      PowerNetworkDemandHistoryStore.Record("net-a", 10f, PowerDemandEventKind.ConsumerDemand, 5f, 50f, true);
      PowerNetworkDemandHistoryStore.Record("net-b", 12f, PowerDemandEventKind.ConduitDrain, 0f, 10f, true);
      Assert.That(PowerNetworkDemandHistoryStore.TrackedNetworkCount, Is.EqualTo(2));

      var removed = PowerNetworkDemandHistoryStore.PruneInactiveNetworks(new[] { "net-a" });
      Assert.That(removed, Is.EqualTo(1));
      Assert.That(PowerNetworkDemandHistoryStore.TrackedNetworkCount, Is.EqualTo(1));

      var recent = new List<PowerDemandHistoryEntry>();
      Assert.That(PowerNetworkDemandHistoryStore.GetRecentEntries("net-b", 20f, recent), Is.EqualTo(0));
      Assert.That(PowerNetworkDemandHistoryStore.GetRecentEntries("net-a", 20f, recent), Is.EqualTo(1));

      PowerNetworkDemandHistoryStore.RemoveNetwork("net-a");
      Assert.That(PowerNetworkDemandHistoryStore.TrackedNetworkCount, Is.EqualTo(0));
    }

    [Test]
    public void PowerFlowDebugFormatter_FormatsHistoryRowsAndRelativeAges()
    {
      Assert.That(PowerFlowDebugFormatter.FormatRelativeAge(0f), Is.EqualTo("0s"));
      Assert.That(PowerFlowDebugFormatter.FormatRelativeAge(-5f), Is.EqualTo("0s"));
      Assert.That(PowerFlowDebugFormatter.FormatRelativeAge(float.NaN), Is.EqualTo("0s"));
      Assert.That(PowerFlowDebugFormatter.FormatRelativeAge(45f), Is.EqualTo("-45s"));
      Assert.That(PowerFlowDebugFormatter.FormatRelativeAge(125f), Is.EqualTo("-2m 05s"));

      Assert.That(PowerFlowDebugFormatter.FormatDemandEventKind(PowerDemandEventKind.ConsumerDemand), Is.EqualTo("Consumer"));
      Assert.That(PowerFlowDebugFormatter.FormatDemandEventKind(PowerDemandEventKind.ConduitCharge), Is.EqualTo("Charge Plate"));
      Assert.That(PowerFlowDebugFormatter.FormatDemandEventKind(PowerDemandEventKind.ConduitDrain), Is.EqualTo("Drain Plate"));
      Assert.That(PowerFlowDebugFormatter.FormatDemandEventKind(PowerDemandEventKind.VehicleCharge), Is.EqualTo("Vehicle Charge"));
      Assert.That(PowerFlowDebugFormatter.FormatDemandEventKind(PowerDemandEventKind.VehicleExport), Is.EqualTo("Vehicle Export"));
      Assert.That(PowerFlowDebugFormatter.FormatDemandEventKind(PowerDemandEventKind.StorageRefill), Is.EqualTo("Storage Refill"));

      var entry = new PowerDemandHistoryEntry(100f, PowerDemandEventKind.ConduitCharge, 12.5f, 80f, false);
      var row = PowerFlowDebugFormatter.FormatDemandHistoryRow(entry, nowSeconds: 115f);
      Assert.That(row.TimeCol, Is.EqualTo("-15s"));
      Assert.That(row.EventCol, Is.EqualTo("Charge Plate"));
      Assert.That(row.DemandCol, Is.EqualTo("-12.5"));
      Assert.That(row.SupplyCol, Is.EqualTo("+80.0"));
      Assert.That(row.StatusCol, Is.EqualTo("Low"));
    }
  }
}
