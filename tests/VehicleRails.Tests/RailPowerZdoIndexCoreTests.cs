using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailPowerZdoIndexCoreTests
{
  [Test]
  public void Resolve_ClassifiesKnownPrefabsAndRejectsUnknownHashes()
  {
    Assert.Multiple(() =>
    {
      Assert.That(RailPowerZdoKindResolver.Resolve(10, 10, 20, 30, 40), Is.EqualTo(RailPowerZdoKind.RailPylon));
      Assert.That(RailPowerZdoKindResolver.Resolve(20, 10, 20, 30, 40), Is.EqualTo(RailPowerZdoKind.RailStation));
      Assert.That(RailPowerZdoKindResolver.Resolve(30, 10, 20, 30, 40), Is.EqualTo(RailPowerZdoKind.RailVehicle));
      Assert.That(RailPowerZdoKindResolver.Resolve(40, 10, 20, 30, 40), Is.EqualTo(RailPowerZdoKind.PowerStorage));
      Assert.That(RailPowerZdoKindResolver.Resolve(50, 10, 20, 30, 40), Is.Null);
    });
  }

  [Test]
  public void Add_DeduplicatesIds_AndUpdatesChangedKinds()
  {
    var index = new RailPowerZdoIndexCore();

    Assert.That(index.Add(0, 0, RailPowerZdoKind.RailStation), Is.False);
    Assert.That(index.Add(4, 10, RailPowerZdoKind.RailStation), Is.True);
    Assert.That(index.Add(4, 10, RailPowerZdoKind.RailStation), Is.False);
    Assert.That(index.Add(4, 10, RailPowerZdoKind.RailVehicle), Is.True);

    var record = index.Snapshot()[0];
    Assert.Multiple(() =>
    {
      Assert.That(index.Count, Is.EqualTo(1));
      Assert.That(record.UserId, Is.EqualTo(4));
      Assert.That(record.Id, Is.EqualTo(10));
      Assert.That(record.Kind, Is.EqualTo(RailPowerZdoKind.RailVehicle));
    });
  }

  [Test]
  public void Remove_AndClear_OnlyRemoveExistingData()
  {
    var index = new RailPowerZdoIndexCore();
    index.Add(1, 2, RailPowerZdoKind.RailPylon);

    Assert.That(index.Remove(9, 9), Is.False);
    Assert.That(index.Remove(1, 2), Is.True);
    Assert.That(index.Remove(1, 2), Is.False);

    index.Add(3, 4, RailPowerZdoKind.PowerStorage);
    index.Clear();
    Assert.That(index.Snapshot(), Is.Empty);
  }

  [Test]
  public void Replace_NormalizesInvalidRecords_AndDetectsEquivalentSets()
  {
    var index = new RailPowerZdoIndexCore();
    var first = new List<RailPowerZdoRecord>
    {
      new(0, 0, RailPowerZdoKind.RailStation),
      new(5, 6, RailPowerZdoKind.PowerStorage),
      new(7, 8, RailPowerZdoKind.RailVehicle)
    };

    Assert.That(index.Replace(first), Is.True);
    Assert.That(index.Count, Is.EqualTo(2));
    Assert.That(index.Replace(new[]
    {
      new RailPowerZdoRecord(7, 8, RailPowerZdoKind.RailVehicle),
      new RailPowerZdoRecord(5, 6, RailPowerZdoKind.PowerStorage)
    }), Is.False);

    Assert.That(index.Replace(new[]
    {
      new RailPowerZdoRecord(5, 6, RailPowerZdoKind.RailStation),
      new RailPowerZdoRecord(7, 8, RailPowerZdoKind.RailVehicle)
    }), Is.True);
    Assert.That(index.Snapshot(), Has.Some.Matches<RailPowerZdoRecord>(
      record => record.UserId == 5 && record.Id == 6 && record.Kind == RailPowerZdoKind.RailStation));
  }

  [Test]
  public void Replace_WithNull_ClearsIndexAndEmptyEqualSetIsUnchanged()
  {
    var index = new RailPowerZdoIndexCore();
    index.Add(1, 1, RailPowerZdoKind.RailStation);

    Assert.That(index.Replace(null), Is.True);
    Assert.That(index.Replace(null), Is.False);
  }
}
