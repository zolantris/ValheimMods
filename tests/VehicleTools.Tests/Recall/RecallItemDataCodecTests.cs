using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Recall;

namespace VehicleTools.Tests.Recall;

[TestFixture]
public class RecallItemDataCodecTests
{
  [Test]
  public void Read_NullOrEmpty_ReturnsUnboundDefaults()
  {
    var fromNull = RecallItemDataCodec.Read(null);
    Assert.That(fromNull.IsBound, Is.False);
    Assert.That(fromNull.VehiclePersistentId, Is.EqualTo(0));
    Assert.That(fromNull.RecallEpoch, Is.EqualTo(0));
    Assert.That(fromNull.StoredCharge, Is.EqualTo(0f));

    var fromEmpty = RecallItemDataCodec.Read(new Dictionary<string, string>());
    Assert.That(fromEmpty.IsBound, Is.False);
  }

  [Test]
  public void WriteAndRead_RoundTripsAllFields()
  {
    var data = new Dictionary<string, string>();
    var original = new RecallBindingState
    {
      VehiclePersistentId = 42,
      RecallEpoch = 3,
      VehicleName = "Longship Alpha",
      VehicleVariant = "Water",
      StoredCharge = 87.5f
    };

    RecallItemDataCodec.Write(data, original);
    var parsed = RecallItemDataCodec.Read(data);

    Assert.That(parsed.IsBound, Is.True);
    Assert.That(parsed.VehiclePersistentId, Is.EqualTo(42));
    Assert.That(parsed.RecallEpoch, Is.EqualTo(3));
    Assert.That(parsed.VehicleName, Is.EqualTo("Longship Alpha"));
    Assert.That(parsed.VehicleVariant, Is.EqualTo("Water"));
    Assert.That(parsed.StoredCharge, Is.EqualTo(87.5f).Within(0.001f));
  }

  [Test]
  public void Read_MalformedValuesSanitizedToZero_AndNegativeVehicleIdPreserved()
  {
    var data = new Dictionary<string, string>
    {
      [RecallConstants.CustomDataVehicleId] = "-5",
      [RecallConstants.CustomDataEpoch] = "abc",
      [RecallConstants.CustomDataCharge] = "NaN"
    };

    var parsed = RecallItemDataCodec.Read(data);
    Assert.That(parsed.IsBound, Is.False);
    Assert.That(parsed.VehiclePersistentId, Is.EqualTo(-5));
    Assert.That(parsed.RecallEpoch, Is.EqualTo(0));
    Assert.That(parsed.StoredCharge, Is.EqualTo(0f));
  }

  [Test]
  public void ComputeDisplayedDurability_EnforcesEquippedFloor()
  {
    var equippedEmpty = RecallItemDataCodec.ComputeDisplayedDurability(0f, 100f, 100f, isEquipped: true);
    Assert.That(equippedEmpty, Is.EqualTo(RecallConstants.EquippedEmptyDurabilityFloor).Within(0.0001f));

    var unequippedEmpty = RecallItemDataCodec.ComputeDisplayedDurability(0f, 100f, 100f, isEquipped: false);
    Assert.That(unequippedEmpty, Is.EqualTo(0f));

    var half = RecallItemDataCodec.ComputeDisplayedDurability(75f, 150f, 100f, isEquipped: true);
    Assert.That(half, Is.EqualTo(50f).Within(0.001f));
  }

  [Test]
  public void PreserveChargeAcrossUpgrade_DoesNotRefillCharge()
  {
    var data = new Dictionary<string, string>();
    var newDurability = RecallItemDataCodec.PreserveChargeAcrossUpgrade(data, 40f, 200f, 100f, isEquipped: true);

    var state = RecallItemDataCodec.Read(data);
    Assert.That(state.StoredCharge, Is.EqualTo(40f).Within(0.001f));
    Assert.That(newDurability, Is.EqualTo(20f).Within(0.001f));
  }

  [Test]
  public void ClearBinding_PreservesStoredCharge()
  {
    var data = new Dictionary<string, string>();
    RecallItemDataCodec.Write(data, new RecallBindingState
    {
      VehiclePersistentId = 7,
      RecallEpoch = 2,
      VehicleName = "Skiff",
      VehicleVariant = "Water",
      StoredCharge = 55f
    });

    RecallItemDataCodec.ClearBinding(data);
    var parsed = RecallItemDataCodec.Read(data);
    Assert.That(parsed.IsBound, Is.False);
    Assert.That(parsed.StoredCharge, Is.EqualTo(55f).Within(0.001f));
    Assert.That(parsed.WorldKey, Is.EqualTo(string.Empty));
  }

  [Test]
  public void ReadForWorld_IsolatesBindingByWorldAndPreservesCharge()
  {
    var data = new Dictionary<string, string>();
    RecallItemDataCodec.Write(data, new RecallBindingState
    {
      VehiclePersistentId = 42,
      RecallEpoch = 2,
      VehicleName = "Longship",
      VehicleVariant = "Water",
      WorldKey = "123456789",
      StoredCharge = 75f
    });

    var sameWorld = RecallItemDataCodec.ReadForWorld(data, "123456789");
    Assert.That(sameWorld.IsBound, Is.True);
    Assert.That(sameWorld.VehiclePersistentId, Is.EqualTo(42));
    Assert.That(sameWorld.WorldKey, Is.EqualTo("123456789"));
    Assert.That(sameWorld.StoredCharge, Is.EqualTo(75f).Within(0.001f));

    var otherWorld = RecallItemDataCodec.ReadForWorld(data, "987654321");
    Assert.That(otherWorld.IsBound, Is.False);
    Assert.That(otherWorld.VehiclePersistentId, Is.EqualTo(0));
    Assert.That(otherWorld.RecallEpoch, Is.EqualTo(0));
    Assert.That(otherWorld.WorldKey, Is.EqualTo(string.Empty));
    Assert.That(otherWorld.StoredCharge, Is.EqualTo(75f).Within(0.001f));

    // Legacy item without WorldKey stays readable
    var legacy = new Dictionary<string, string>();
    RecallItemDataCodec.Write(legacy, new RecallBindingState
    {
      VehiclePersistentId = 9,
      RecallEpoch = 1,
      VehicleName = "Karve",
      VehicleVariant = "Water",
      StoredCharge = 33f
    });
    var parsedLegacy = RecallItemDataCodec.ReadForWorld(legacy, "987654321");
    Assert.That(parsedLegacy.IsBound, Is.True);
    Assert.That(parsedLegacy.VehiclePersistentId, Is.EqualTo(9));
  }
}
