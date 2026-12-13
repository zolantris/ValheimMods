using System.Collections.Generic;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Serialization;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Serialization;

[TestFixture]
public class VehicleRopeAndSailSerializationTests
{
  #region StoredRopeDataSerializer.FromTargets

  [Test]
  public void FromTargets_NullOrEmpty_ReturnsNull()
  {
    Assert.That(StoredRopeDataSerializer.FromTargets(null), Is.Null);
    Assert.That(StoredRopeDataSerializer.FromTargets(new List<RopeAttachmentTarget>()), Is.Null);
  }

  [Test]
  public void FromTargets_OnlyZeroIds_ReturnsNull()
  {
    var targets = new List<RopeAttachmentTarget>
    {
      new(0, 0),
      new(0, 2)
    };

    Assert.That(StoredRopeDataSerializer.FromTargets(targets), Is.Null);
  }

  [Test]
  public void FromTargets_DeduplicatesAndSkipsZeroIds()
  {
    var targets = new List<RopeAttachmentTarget>
    {
      new(101, 0),
      new(0, 1),
      new(101, 0),
      new(101, 2),
      new(202, 3)
    };

    var result = StoredRopeDataSerializer.FromTargets(targets);

    Assert.That(result, Is.Not.Null);
    Assert.That(result!.Connections.Count, Is.EqualTo(3));
    Assert.That(result.Connections[0].TargetPersistentId, Is.EqualTo(101));
    Assert.That(result.Connections[0].AttachmentIndex, Is.EqualTo(0));
    Assert.That(result.Connections[1].TargetPersistentId, Is.EqualTo(101));
    Assert.That(result.Connections[1].AttachmentIndex, Is.EqualTo(2));
    Assert.That(result.Connections[2].TargetPersistentId, Is.EqualTo(202));
    Assert.That(result.Connections[2].AttachmentIndex, Is.EqualTo(3));
  }

  #endregion

  #region StoredRopeDataSerializer.RemapConnections

  [Test]
  public void RemapConnections_NullOrEmptyInputs_ReturnsEmptyList()
  {
    var validMap = new Dictionary<int, int> { [10] = 100 };
    var validData = new StoredRopeData
    {
      Connections = new List<StoredRopeConnection>
      {
        new() { TargetPersistentId = 10, AttachmentIndex = 0 }
      }
    };

    Assert.That(StoredRopeDataSerializer.RemapConnections(null, validMap), Is.Empty);
    Assert.That(StoredRopeDataSerializer.RemapConnections(new StoredRopeData(), validMap), Is.Empty);
    Assert.That(StoredRopeDataSerializer.RemapConnections(validData, null), Is.Empty);
    Assert.That(StoredRopeDataSerializer.RemapConnections(validData, new Dictionary<int, int>()), Is.Empty);
  }

  [Test]
  public void RemapConnections_MapsKnownTargetsAndFiltersUnresolvedSelfZeroAndDuplicates()
  {
    var ropeData = new StoredRopeData
    {
      Connections = new List<StoredRopeConnection>
      {
        null!,
        new() { TargetPersistentId = 0, AttachmentIndex = 0 },
        new() { TargetPersistentId = 10, AttachmentIndex = 1 }, // remaps to 1001
        new() { TargetPersistentId = 10, AttachmentIndex = 1 }, // duplicate
        new() { TargetPersistentId = 20, AttachmentIndex = 0 }, // remaps to self (2002) -> skipped
        new() { TargetPersistentId = 30, AttachmentIndex = 2 }, // unresolved (e.g. land dock) -> skipped
        new() { TargetPersistentId = 40, AttachmentIndex = 0 }, // maps to 0 -> skipped
        new() { TargetPersistentId = 50, AttachmentIndex = 4 }  // remaps to 5005
      }
    };

    var idMap = new Dictionary<int, int>
    {
      [10] = 1001,
      [20] = 2002,
      [40] = 0,
      [50] = 5005
    };

    var remapped = StoredRopeDataSerializer.RemapConnections(ropeData, idMap, selfNewPersistentId: 2002);

    Assert.That(remapped.Count, Is.EqualTo(2));
    Assert.That(remapped[0], Is.EqualTo(new RopeAttachmentTarget(1001, 1)));
    Assert.That(remapped[1], Is.EqualTo(new RopeAttachmentTarget(5005, 4)));
  }

  #endregion

  #region StoredRopeDataSerializer Binary Codec

  [Test]
  public void EncodeAndDecodeTargetsV2_RoundTripsMultipleTargets()
  {
    var targets = new List<RopeAttachmentTarget>
    {
      new(42, 0),
      new(-999, 7),
      new(int.MaxValue, 255)
    };

    var bytes = StoredRopeDataSerializer.EncodeTargets(targets);
    var decoded = StoredRopeDataSerializer.DecodeTargetsV2(bytes);

    Assert.That(decoded, Is.EqualTo(targets));
  }

  [Test]
  public void EncodeAndDecodeTargetsV2_HandlesNullEmptyLegacyAndTruncatedPayloads()
  {
    var emptyEncoded = StoredRopeDataSerializer.EncodeTargets(null);
    Assert.That(StoredRopeDataSerializer.DecodeTargetsV2(emptyEncoded), Is.Empty);
    Assert.That(StoredRopeDataSerializer.DecodeTargetsV2(null), Is.Empty);
    Assert.That(StoredRopeDataSerializer.DecodeTargetsV2(System.Array.Empty<byte>()), Is.Empty);

    // Version 1 legacy payload is not decoded by V2-only decoder
    Assert.That(StoredRopeDataSerializer.DecodeTargetsV2(new byte[] { 1, 0, 0, 0, 0, 0 }), Is.Empty);

    // Truncated trailing bytes are ignored safely
    Assert.That(StoredRopeDataSerializer.DecodeTargetsV2(new byte[] { 2, 1, 2, 3 }), Is.Empty);
  }

  #endregion

  #region StoredSailColorCodec

  [Test]
  public void StoredSailColorCodec_RoundTripsColor()
  {
    var expected = new Color(0.25f, 0.5f, 0.75f, 0.9f);
    var bytes = StoredSailColorCodec.EncodeColor(expected);
    var actual = StoredSailColorCodec.DecodeColor(bytes);

    Assert.That(bytes.Length, Is.EqualTo(16));
    Assert.That(actual.r, Is.EqualTo(expected.r).Within(1e-6f));
    Assert.That(actual.g, Is.EqualTo(expected.g).Within(1e-6f));
    Assert.That(actual.b, Is.EqualTo(expected.b).Within(1e-6f));
    Assert.That(actual.a, Is.EqualTo(expected.a).Within(1e-6f));
  }

  [Test]
  public void StoredSailColorCodec_NullOrShortBytes_ReturnsWhite()
  {
    Assert.That(StoredSailColorCodec.DecodeColor(null), Is.EqualTo(Color.white));
    Assert.That(StoredSailColorCodec.DecodeColor(System.Array.Empty<byte>()), Is.EqualTo(Color.white));
    Assert.That(StoredSailColorCodec.DecodeColor(new byte[15]), Is.EqualTo(Color.white));
  }

  #endregion

  #region JSON Round-Trip & Backward Compatibility

  [Test]
  public void StoredVehicleData_JsonRoundTrip_PreservesRopesAndSails()
  {
    var vehicle = new VehicleStorageController.StoredVehicleData
    {
      ModVersion = "3.0.0",
      VehicleName = "",
      Settings = new VehicleStorageController.VehicleSettings
      {
        vehicleVariant = VehicleVariant.Water
      },
      Pieces = new List<VehicleStorageController.StoredPieceData>
      {
        new()
        {
          PrefabName = "ValheimVehicles_Rope_Anchor",
          PrefabId = 1,
          PersistentId = 1001,
          Position = new SerializableVector3(new Vector3(1f, 2f, 3f)),
          Rotation = new SerializableQuaternion(Quaternion.identity),
          RopeData = new StoredRopeData
          {
            Connections = new List<StoredRopeConnection>
            {
              new() { TargetPersistentId = 1002, AttachmentIndex = 0 },
              new() { TargetPersistentId = 1003, AttachmentIndex = 2 }
            }
          }
        },
        new()
        {
          PrefabName = "ValheimVehicles_Rope_Anchor",
          PrefabId = 2,
          PersistentId = 1002,
          Position = new SerializableVector3(new Vector3(4f, 2f, 3f)),
          Rotation = new SerializableQuaternion(Quaternion.identity)
        },
        new()
        {
          PrefabName = "ValheimVehicles_CustomSail_Tier1",
          PrefabId = 3,
          PersistentId = 1003,
          Position = new SerializableVector3(new Vector3(0f, 5f, 0f)),
          Rotation = new SerializableQuaternion(new Quaternion(0f, 0.70710677f, 0f, 0.70710677f)),
          SailData = new StoredSailData
          {
            SailCorners = new List<SerializableVector3>
            {
              new(new Vector3(-2f, 4f, 0f)),
              new(new Vector3(2f, 4f, 0f)),
              new(new Vector3(2f, 0f, 0f)),
              new(new Vector3(-2f, 0f, 0f))
            },
            LockedSides = 3,
            LockedCorners = 15,
            MaterialVariant = 1,
            MainHash = 111,
            MainScale = new SerializableVector2(new Vector2(1.5f, 2.0f)),
            MainOffset = new SerializableVector2(new Vector2(0.1f, 0.2f)),
            MainColor = new SerializableColor(new Color(0.8f, 0.7f, 0.6f, 1f)),
            PatternHash = 222,
            PatternScale = new SerializableVector2(new Vector2(2f, 2f)),
            PatternOffset = new SerializableVector2(new Vector2(0.25f, 0.5f)),
            PatternColor = new SerializableColor(new Color(0.1f, 0.2f, 0.3f, 0.9f)),
            PatternRotation = 45f,
            LogoHash = 333,
            LogoScale = new SerializableVector2(new Vector2(0.5f, 0.5f)),
            LogoOffset = new SerializableVector2(new Vector2(0.3f, 0.4f)),
            LogoColor = new SerializableColor(new Color(1f, 0f, 0f, 1f)),
            LogoRotation = 90f,
            SailFlags = 5
          }
        }
      }
    };

    var json = JsonConvert.SerializeObject(vehicle, Formatting.Indented);
    var restored = JsonConvert.DeserializeObject<VehicleStorageController.StoredVehicleData>(json);

    Assert.That(restored, Is.Not.Null);
    Assert.That(restored!.Pieces.Count, Is.EqualTo(3));

    var restoredRopePiece = restored.Pieces[0];
    Assert.That(restoredRopePiece.PersistentId, Is.EqualTo(1001));
    Assert.That(restoredRopePiece.RopeData, Is.Not.Null);
    Assert.That(restoredRopePiece.RopeData!.Connections.Count, Is.EqualTo(2));
    Assert.That(restoredRopePiece.RopeData.Connections[0].TargetPersistentId, Is.EqualTo(1002));
    Assert.That(restoredRopePiece.RopeData.Connections[0].AttachmentIndex, Is.EqualTo(0));
    Assert.That(restoredRopePiece.RopeData.Connections[1].TargetPersistentId, Is.EqualTo(1003));
    Assert.That(restoredRopePiece.RopeData.Connections[1].AttachmentIndex, Is.EqualTo(2));

    var restoredSail = restored.Pieces[2].SailData;
    Assert.That(restoredSail, Is.Not.Null);
    Assert.That(restoredSail!.SailCorners.Count, Is.EqualTo(4));
    Assert.That(restoredSail.SailCorners[0].ToVector3(), Is.EqualTo(new Vector3(-2f, 4f, 0f)));
    Assert.That(restoredSail.LockedSides, Is.EqualTo(3));
    Assert.That(restoredSail.LockedCorners, Is.EqualTo(15));
    Assert.That(restoredSail.MaterialVariant, Is.EqualTo(1));
    Assert.That(restoredSail.MainHash, Is.EqualTo(111));
    Assert.That(restoredSail.MainScale.ToVector2(), Is.EqualTo(new Vector2(1.5f, 2.0f)));
    Assert.That(restoredSail.MainOffset.ToVector2(), Is.EqualTo(new Vector2(0.1f, 0.2f)));
    Assert.That(restoredSail.MainColor.ToColor().r, Is.EqualTo(0.8f).Within(1e-6f));
    Assert.That(restoredSail.PatternHash, Is.EqualTo(222));
    Assert.That(restoredSail.PatternRotation, Is.EqualTo(45f).Within(1e-6f));
    Assert.That(restoredSail.LogoHash, Is.EqualTo(333));
    Assert.That(restoredSail.LogoRotation, Is.EqualTo(90f).Within(1e-6f));
    Assert.That(restoredSail.SailFlags, Is.EqualTo(5));
  }

  [Test]
  public void StoredVehicleData_LegacyJsonWithoutRopeData_DeserializesCleanly()
  {
    const string legacyJson = """
    {
      "ModVersion": "2.4.0",
      "VehicleName": "",
      "Settings": { "vehicleVariant": 0 },
      "Pieces": [
        {
          "Position": { "x": 1.0, "y": 2.0, "z": 3.0 },
          "Rotation": { "x": 0.0, "y": 0.0, "z": 0.0, "w": 1.0 },
          "PrefabName": "ValheimVehicles_Rope_Anchor",
          "PrefabId": 42
        }
      ]
    }
    """;

    var restored = JsonConvert.DeserializeObject<VehicleStorageController.StoredVehicleData>(legacyJson);

    Assert.That(restored, Is.Not.Null);
    Assert.That(restored!.Pieces.Count, Is.EqualTo(1));
    Assert.That(restored.Pieces[0].PrefabName, Is.EqualTo("ValheimVehicles_Rope_Anchor"));
    Assert.That(restored.Pieces[0].RopeData, Is.Null);
    Assert.That(restored.Pieces[0].SailData, Is.Null);
    Assert.That(restored.Pieces[0].PersistentId, Is.Null);
  }

  #endregion
}
