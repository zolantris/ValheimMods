using System;
using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.Helpers;

namespace ValheimVehicles.Tests;

[TestFixture]
public class VehiclePieceZdoManifestCoreTests
{
  [Test]
  public void SerializeAndDeserialize_RoundTripsUniqueNonNoneZdoids()
  {
    var id1 = new ZDOID(100L, 1u);
    var id2 = new ZDOID(-200L, 42u);
    var input = new[] { id1, ZDOID.None, id2, id1 };

    var bytes = VehiclePieceZdoManifestCore.Serialize(input);
    Assert.That(bytes.Length, Is.EqualTo(VehiclePieceZdoManifestCore.HeaderBytes + 2 * VehiclePieceZdoManifestCore.EntryBytes));

    var output = new List<ZDOID>();
    var ok = VehiclePieceZdoManifestCore.TryDeserialize(bytes, output);

    Assert.That(ok, Is.True);
    Assert.That(output, Is.EqualTo(new[] { id1, id2 }));
  }

  [Test]
  public void Serialize_NullOrEmpty_ProducesValidEmptyManifest()
  {
    var bytes = VehiclePieceZdoManifestCore.Serialize(null);
    Assert.That(bytes.Length, Is.EqualTo(VehiclePieceZdoManifestCore.HeaderBytes));

    var output = new List<ZDOID> { new(1L, 1u) };
    Assert.That(VehiclePieceZdoManifestCore.TryDeserialize(bytes, output), Is.True);
    Assert.That(output, Is.Empty);
  }

  [Test]
  public void TryDeserialize_RejectsMalformedTruncatedOrOutOfRangePayloads()
  {
    var output = new List<ZDOID>();
    Assert.Throws<ArgumentNullException>(() => VehiclePieceZdoManifestCore.TryDeserialize(Array.Empty<byte>(), null!));
    Assert.That(VehiclePieceZdoManifestCore.TryDeserialize(null, output), Is.False);
    Assert.That(VehiclePieceZdoManifestCore.TryDeserialize(new byte[2], output), Is.False);

    var negativeCount = BitConverter.GetBytes(-1);
    Assert.That(VehiclePieceZdoManifestCore.TryDeserialize(negativeCount, output), Is.False);

    var hugeCount = BitConverter.GetBytes(VehiclePieceZdoManifestCore.MaxEntries + 1);
    Assert.That(VehiclePieceZdoManifestCore.TryDeserialize(hugeCount, output), Is.False);

    var truncated = BitConverter.GetBytes(2);
    Assert.That(VehiclePieceZdoManifestCore.TryDeserialize(truncated, output), Is.False);
  }

  [Test]
  public void TryDeserialize_SkipsNoneAndDuplicateEntriesInRawPayload()
  {
    var raw = new byte[VehiclePieceZdoManifestCore.HeaderBytes + 3 * VehiclePieceZdoManifestCore.EntryBytes];
    BitConverter.GetBytes(3).CopyTo(raw, 0);
    // Entry 0: ZDOID.None (0, 0)
    // Entry 1: (7, 9)
    BitConverter.GetBytes(7L).CopyTo(raw, 4 + 12);
    BitConverter.GetBytes(9u).CopyTo(raw, 4 + 12 + 8);
    // Entry 2: duplicate (7, 9)
    BitConverter.GetBytes(7L).CopyTo(raw, 4 + 24);
    BitConverter.GetBytes(9u).CopyTo(raw, 4 + 24 + 8);

    var output = new List<ZDOID>();
    Assert.That(VehiclePieceZdoManifestCore.TryDeserialize(raw, output), Is.True);
    Assert.That(output, Is.EqualTo(new[] { new ZDOID(7L, 9u) }));
  }

  [Test]
  public void MergeInto_AddsOnlyNewIdsAndHandlesInvalidInputs()
  {
    var id1 = new ZDOID(1L, 10u);
    var id2 = new ZDOID(2L, 20u);
    var bytes = VehiclePieceZdoManifestCore.Serialize(new[] { id1, id2 });

    var dest = new HashSet<ZDOID> { id1 };
    Assert.That(VehiclePieceZdoManifestCore.MergeInto(bytes, dest), Is.EqualTo(1));
    Assert.That(dest, Is.EquivalentTo(new[] { id1, id2 }));

    Assert.That(VehiclePieceZdoManifestCore.MergeInto(null, dest), Is.EqualTo(0));
    Assert.That(VehiclePieceZdoManifestCore.MergeInto(bytes, null), Is.EqualTo(0));
    Assert.That(VehiclePieceZdoManifestCore.MergeInto(new byte[4] { 0xFF, 0xFF, 0xFF, 0xFF }, dest), Is.EqualTo(0));
  }
}
