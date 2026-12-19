using System.Collections.Generic;
using Newtonsoft.Json;
using NUnit.Framework;
using ValheimVehicles.Controllers;
using ValheimVehicles.Serialization;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Serialization;

[TestFixture]
public class StoredRopeDataTests
{
  [Test]
  public void FromTargets_ReturnsNull_WhenNullOrEmptyOrAllZeroIds()
  {
    Assert.That(StoredRopeDataExtensions.FromTargets(null), Is.Null);
    Assert.That(StoredRopeDataExtensions.FromTargets(new List<RopeAttachmentTarget>()), Is.Null);
    Assert.That(
      StoredRopeDataExtensions.FromTargets(new List<RopeAttachmentTarget>
      {
        new(0, 0),
        new(0, 2)
      }),
      Is.Null);
  }

  [Test]
  public void FromTargets_DeduplicatesAndSkipsZeroIds()
  {
    var targets = new List<RopeAttachmentTarget>
    {
      new(0, 0),
      new(101, 0),
      new(101, 0),
      new(101, 2),
      new(202, 1)
    };

    var result = StoredRopeDataExtensions.FromTargets(targets);

    Assert.That(result, Is.Not.Null);
    Assert.That(result!.Connections, Has.Count.EqualTo(3));
    Assert.That(result.Connections[0].TargetPersistentId, Is.EqualTo(101));
    Assert.That(result.Connections[0].AttachmentIndex, Is.EqualTo(0));
    Assert.That(result.Connections[1].TargetPersistentId, Is.EqualTo(101));
    Assert.That(result.Connections[1].AttachmentIndex, Is.EqualTo(2));
    Assert.That(result.Connections[2].TargetPersistentId, Is.EqualTo(202));
    Assert.That(result.Connections[2].AttachmentIndex, Is.EqualTo(1));
  }

  [Test]
  public void RemapTargets_ReturnsEmpty_WhenInputsNullOrEmpty()
  {
    var validMap = new Dictionary<int, int> { [101] = 501 };
    var emptyData = new StoredRopeData();
    var nullConnectionsData = new StoredRopeData { Connections = null! };
    var validData = new StoredRopeData
    {
      Connections = new List<StoredRopeConnection>
      {
        new() { TargetPersistentId = 101, AttachmentIndex = 0 }
      }
    };

    Assert.That(StoredRopeDataExtensions.RemapTargets(null, validMap), Is.Empty);
    Assert.That(StoredRopeDataExtensions.RemapTargets(emptyData, validMap), Is.Empty);
    Assert.That(StoredRopeDataExtensions.RemapTargets(nullConnectionsData, validMap), Is.Empty);
    Assert.That(StoredRopeDataExtensions.RemapTargets(validData, null), Is.Empty);
    Assert.That(StoredRopeDataExtensions.RemapTargets(validData, new Dictionary<int, int>()), Is.Empty);
  }

  [Test]
  public void RemapTargets_RemapsIntraVehicleTargets_SkipsExternalZeroNullAndDuplicates()
  {
    var ropeData = new StoredRopeData
    {
      Connections = new List<StoredRopeConnection>
      {
        null!,
        new() { TargetPersistentId = 0, AttachmentIndex = 0 },
        new() { TargetPersistentId = 1001, AttachmentIndex = 0 },
        new() { TargetPersistentId = 1001, AttachmentIndex = 0 }, // duplicate
        new() { TargetPersistentId = 1002, AttachmentIndex = 3 }, // maps to 0 (invalid)
        new() { TargetPersistentId = 9999, AttachmentIndex = 0 }, // external world/dock target
        new() { TargetPersistentId = 1003, AttachmentIndex = 2 }
      }
    };

    var map = new Dictionary<int, int>
    {
      [1001] = 2001,
      [1002] = 0,
      [1003] = 2003
    };

    var remapped = StoredRopeDataExtensions.RemapTargets(ropeData, map);

    Assert.That(remapped, Is.EqualTo(new List<RopeAttachmentTarget>
    {
      new(2001, 0),
      new(2003, 2)
    }));
  }

  [Test]
  public void StoredPieceData_JsonRoundTrip_PersistsRopeDataAndPersistentId()
  {
    var piece = new VehicleStorageController.StoredPieceData
    {
      PrefabName = "MBRopeAnchor",
      PrefabId = -1490622,
      PersistentId = 4242,
      RopeData = StoredRopeDataExtensions.FromTargets(new List<RopeAttachmentTarget>
      {
        new(5353, 0)
      })
    };

    var json = JsonConvert.SerializeObject(piece, Formatting.Indented);
    var deserialized = JsonConvert.DeserializeObject<VehicleStorageController.StoredPieceData>(json);

    Assert.That(deserialized, Is.Not.Null);
    Assert.That(deserialized!.PersistentId, Is.EqualTo(4242));
    Assert.That(deserialized.RopeData, Is.Not.Null);
    Assert.That(deserialized.RopeData!.Connections, Has.Count.EqualTo(1));
    Assert.That(deserialized.RopeData.Connections[0].TargetPersistentId, Is.EqualTo(5353));
    Assert.That(deserialized.RopeData.Connections[0].AttachmentIndex, Is.EqualTo(0));
  }

  [Test]
  public void StoredPieceData_DeserializesLegacyJsonWithoutRopeData()
  {
    const string legacyJson = """
      {
        "PrefabName": "MBRopeAnchor",
        "PrefabId": -1490622,
        "PrefabSwivelParentId": null,
        "PersistentId": null,
        "SwivelConfigData": null,
        "SailData": null
      }
      """;

    var deserialized = JsonConvert.DeserializeObject<VehicleStorageController.StoredPieceData>(legacyJson);

    Assert.That(deserialized, Is.Not.Null);
    Assert.That(deserialized!.PrefabName, Is.EqualTo("MBRopeAnchor"));
    Assert.That(deserialized.RopeData, Is.Null);
  }
}
