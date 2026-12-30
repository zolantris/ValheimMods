using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Recall;

namespace VehicleTools.Tests.Recall;

[TestFixture]
public class VehicleDiscoveryStoreCoreTests
{
  [Test]
  public void SaveAndLoadForWorld_IsolatesWorlds()
  {
    var worldARecords = new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 1, DiscoveredEpoch = 1, LastKnownName = "Ship A", VehicleVariant = "Water", LastDiscoveredUtcTicks = 100 }
    };
    var worldBRecords = new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 2, DiscoveredEpoch = 2, LastKnownName = "Rover B", VehicleVariant = "Land", LastDiscoveredUtcTicks = 200 }
    };

    var saved = VehicleDiscoveryStoreCore.SaveForWorld(null, "WorldA", worldARecords);
    saved = VehicleDiscoveryStoreCore.SaveForWorld(saved, "WorldB", worldBRecords);

    var loadedA = VehicleDiscoveryStoreCore.LoadForWorld(saved, "WorldA");
    var loadedB = VehicleDiscoveryStoreCore.LoadForWorld(saved, "WorldB");

    Assert.That(loadedA.Count, Is.EqualTo(1));
    Assert.That(loadedA[0].VehiclePersistentId, Is.EqualTo(1));
    Assert.That(loadedA[0].LastKnownName, Is.EqualTo("Ship A"));

    Assert.That(loadedB.Count, Is.EqualTo(1));
    Assert.That(loadedB[0].VehiclePersistentId, Is.EqualTo(2));
    Assert.That(loadedB[0].LastKnownName, Is.EqualTo("Rover B"));
  }

  [Test]
  public void UpsertAndPrune_UpdatesEpochAndRemovesStale()
  {
    var list = new List<DiscoveredVehicleRecord>();
    Assert.That(VehicleDiscoveryStoreCore.UpsertDiscovery(list, 10, 1, "Airship\tOne", "Air", 10), Is.True);
    Assert.That(list.Count, Is.EqualTo(1));
    Assert.That(list[0].LastKnownName, Is.EqualTo("Airship One"));

    Assert.That(VehicleDiscoveryStoreCore.IsEpochMismatch(list[0], 2), Is.True);
    Assert.That(VehicleDiscoveryStoreCore.UpsertDiscovery(list, 10, 2, "Airship One", "Air", 20), Is.True);
    Assert.That(VehicleDiscoveryStoreCore.IsEpochMismatch(list[0], 2), Is.False);

    Assert.That(VehicleDiscoveryStoreCore.Prune(list, 10), Is.True);
    Assert.That(list.Count, Is.EqualTo(0));
    Assert.That(VehicleDiscoveryStoreCore.Prune(list, 10), Is.False);
  }

  [Test]
  public void LoadForWorld_CorruptPayload_ReturnsEmpty()
  {
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld("not-valid-header", "W"), Is.Empty);
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld("VVRD1\nbad\tline", "W"), Is.Empty);
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld("VVRD1\nW\t0\t1\t10\tWater\tZeroId\nW\t-99\t0\t10\tWater\tZeroEpoch\nW\t-99\t1\tbadticks\tWater\tNegId", "W").Count, Is.EqualTo(1));
  }

  [Test]
  public void SaveAndUpsert_PreservesNegativeIds_AndSkipsZeroOrEmptyWorld()
  {
    Assert.That(VehicleDiscoveryStoreCore.SaveForWorld("existing", "", null), Is.EqualTo("existing"));
    var records = new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 0, DiscoveredEpoch = 1, LastKnownName = "Zero" },
      new() { VehiclePersistentId = -123456, DiscoveredEpoch = 1, LastKnownName = "NegShip", VehicleVariant = "Water" }
    };
    var saved = VehicleDiscoveryStoreCore.SaveForWorld(null, "WorldNeg", records);
    var loaded = VehicleDiscoveryStoreCore.LoadForWorld(saved, "WorldNeg");
    Assert.That(loaded.Count, Is.EqualTo(1));
    Assert.That(loaded[0].VehiclePersistentId, Is.EqualTo(-123456));
    Assert.That(VehicleDiscoveryStoreCore.SaveForWorld(saved, "WorldNeg", new List<DiscoveredVehicleRecord>()), Is.EqualTo(string.Empty));
    Assert.That(VehicleDiscoveryStoreCore.IsEpochMismatch(null!, 1), Is.True);
  }

  [Test]
  public void SaveForWorld_ExceedsByteBudget_EvictsOldestInactiveWorldAndPreservesActiveWorld()
  {
    var oldest = new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 1, DiscoveredEpoch = 1, LastKnownName = "OldShipOneWithLongName", VehicleVariant = "Water", LastDiscoveredUtcTicks = 100 }
    };
    var middle = new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 2, DiscoveredEpoch = 1, LastKnownName = "MidShipTwoWithLongName", VehicleVariant = "Water", LastDiscoveredUtcTicks = 200 }
    };
    var active = new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 3, DiscoveredEpoch = 1, LastKnownName = "ActiveShip", VehicleVariant = "Water", LastDiscoveredUtcTicks = 50 }
    };

    var saved = VehicleDiscoveryStoreCore.SaveForWorld(null, "1001", oldest, 4096, out _);
    saved = VehicleDiscoveryStoreCore.SaveForWorld(saved, "1002", middle, 4096, out _);

    // Budget big enough for active + middle, too small for all three
    saved = VehicleDiscoveryStoreCore.SaveForWorld(saved, "1003", active, 90, out var evicted);

    Assert.That(evicted, Is.Not.Null);
    Assert.That(evicted!, Contains.Item("1001"));
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld(saved, "1001"), Is.Empty);
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld(saved, "1002").Count, Is.EqualTo(1));
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld(saved, "1003").Count, Is.EqualTo(1));
  }

  [Test]
  public void SaveForWorld_WhenOnlyActiveWorldExceedsBudget_NeverEvictsActiveWorld()
  {
    var active = new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 10, DiscoveredEpoch = 1, LastKnownName = "VeryLongActiveShipName", VehicleVariant = "Water", LastDiscoveredUtcTicks = 100 }
    };

    var saved = VehicleDiscoveryStoreCore.SaveForWorld(null, "active", active, 10, out var evicted);
    Assert.That(evicted, Is.Null);
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld(saved, "active").Count, Is.EqualTo(1));
  }

  [Test]
  public void MergeAllWorlds_CombinesUpdatesAndEnforcesBudget()
  {
    var target = VehicleDiscoveryStoreCore.SaveForWorld(null, "W1", new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 1, DiscoveredEpoch = 1, LastKnownName = "OldName", VehicleVariant = "Water", LastDiscoveredUtcTicks = 100 }
    });
    var source = VehicleDiscoveryStoreCore.SaveForWorld(null, "W1", new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 1, DiscoveredEpoch = 2, LastKnownName = "NewName", VehicleVariant = "Water", LastDiscoveredUtcTicks = 200 },
      new() { VehiclePersistentId = 2, DiscoveredEpoch = 1, LastKnownName = "AddedShip", VehicleVariant = "Air", LastDiscoveredUtcTicks = 150 }
    });
    source = VehicleDiscoveryStoreCore.SaveForWorld(source, "W2", new List<DiscoveredVehicleRecord>
    {
      new() { VehiclePersistentId = 3, DiscoveredEpoch = 1, LastKnownName = "OtherWorld", VehicleVariant = "Land", LastDiscoveredUtcTicks = 50 }
    });

    var merged = VehicleDiscoveryStoreCore.MergeAllWorlds(target, source, "W1", 4096, out var evicted);
    Assert.That(evicted, Is.Null);

    var w1 = VehicleDiscoveryStoreCore.LoadForWorld(merged, "W1");
    Assert.That(w1.Count, Is.EqualTo(2));
    Assert.That(w1[0].DiscoveredEpoch, Is.EqualTo(2));
    Assert.That(w1[0].LastKnownName, Is.EqualTo("NewName"));
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld(merged, "W2").Count, Is.EqualTo(1));

    Assert.That(VehicleDiscoveryStoreCore.MergeAllWorlds(target, "", "W1", 4096, out _), Is.EqualTo(target));

    var trimmed = VehicleDiscoveryStoreCore.MergeAllWorlds(target, source, "W1", 70, out var trimmedEvicted);
    Assert.That(trimmedEvicted, Is.Not.Null);
    Assert.That(trimmedEvicted!, Contains.Item("W2"));
    Assert.That(VehicleDiscoveryStoreCore.LoadForWorld(trimmed, "W2"), Is.Empty);
  }
}
