using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Serialization;

namespace ValheimVehicles.Tests.Serialization;

[TestFixture]
public class ConvexHullDataSerializerTests
{
  private static byte[] BuildPayload(
    byte version,
    byte colliderCount,
    Action<BinaryWriter>? writeBody = null)
  {
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write(version);
    w.Write(colliderCount);
    writeBody?.Invoke(w);
    w.Flush();
    return ms.ToArray();
  }

  private static void WriteSimpleTriangleCollider(BinaryWriter w, bool isTrigger = false)
  {
    w.Write(isTrigger);
    w.Write((ushort)3); // 3 vertices
    w.Write((ushort)1); // 1 triangle
    // v0
    w.Write(0f); w.Write(0f); w.Write(0f);
    // v1
    w.Write(1f); w.Write(0f); w.Write(0f);
    // v2
    w.Write(0f); w.Write(1f); w.Write(0f);
    // tri 0
    w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)2);
  }

  [Test]
  public void Deserialize_ValidMultiColliderPayload_ReturnsExactGeometry()
  {
    var payload = BuildPayload(1, 2, w =>
    {
      WriteSimpleTriangleCollider(w, isTrigger: false);
      WriteSimpleTriangleCollider(w, isTrigger: true);
    });

    var colliders = ConvexHullDataSerializer.Deserialize(payload);

    Assert.That(colliders, Has.Count.EqualTo(2));
    Assert.That(colliders[0].IsTrigger, Is.False);
    Assert.That(colliders[0].Vertices, Has.Length.EqualTo(3));
    Assert.That(colliders[0].Vertices[1], Is.EqualTo(new Vector3(1f, 0f, 0f)));
    Assert.That(colliders[0].Triangles, Is.EqualTo(new[] { 0, 1, 2 }));
    Assert.That(colliders[1].IsTrigger, Is.True);
  }

  [Test]
  public void Deserialize_RejectsNullAndInvalidSizes()
  {
    Assert.Throws<ArgumentNullException>(() => ConvexHullDataSerializer.Deserialize(null!));
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(Array.Empty<byte>()));
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(new byte[1]));
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(new byte[ConvexHullDataSerializer.MaxPayloadBytes + 1]));
  }

  [Test]
  public void Deserialize_RejectsBadVersionAndColliderCounts()
  {
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(BuildPayload(2, 1)));
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(BuildPayload(1, 0)));
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(BuildPayload(1, ConvexHullDataSerializer.MaxColliders + 1)));
  }

  [Test]
  public void Deserialize_RejectsInvalidVertexAndTriangleCounts()
  {
    var zeroVerts = BuildPayload(1, 1, w => { w.Write(false); w.Write((ushort)0); w.Write((ushort)1); });
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(zeroVerts));

    var tooManyVerts = BuildPayload(1, 1, w => { w.Write(false); w.Write((ushort)(ConvexHullDataSerializer.MaxVerticesPerCollider + 1)); w.Write((ushort)1); });
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(tooManyVerts));

    var zeroTris = BuildPayload(1, 1, w => { w.Write(false); w.Write((ushort)3); w.Write((ushort)0); });
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(zeroTris));

    var tooManyTris = BuildPayload(1, 1, w => { w.Write(false); w.Write((ushort)3); w.Write((ushort)(ConvexHullDataSerializer.MaxTrianglesPerCollider + 1)); });
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(tooManyTris));
  }

  [Test]
  public void Deserialize_RejectsTruncatedNonFiniteOutOfRangeAndTrailingBytes()
  {
    // Truncated body
    var truncated = BuildPayload(1, 1, w => { w.Write(false); w.Write((ushort)3); w.Write((ushort)1); w.Write(0f); });
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(truncated));

    // Non-finite vertex (NaN)
    var nanVert = BuildPayload(1, 1, w =>
    {
      w.Write(false); w.Write((ushort)3); w.Write((ushort)1);
      w.Write(float.NaN); w.Write(0f); w.Write(0f);
      w.Write(1f); w.Write(0f); w.Write(0f);
      w.Write(0f); w.Write(1f); w.Write(0f);
      w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)2);
    });
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(nanVert));

    // Out-of-range triangle index
    var badIndex = BuildPayload(1, 1, w =>
    {
      w.Write(false); w.Write((ushort)3); w.Write((ushort)1);
      w.Write(0f); w.Write(0f); w.Write(0f);
      w.Write(1f); w.Write(0f); w.Write(0f);
      w.Write(0f); w.Write(1f); w.Write(0f);
      w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)9);
    });
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(badIndex));

    // Trailing bytes
    var trailing = BuildPayload(1, 1, w =>
    {
      WriteSimpleTriangleCollider(w);
      w.Write((byte)0xFF);
    });
    Assert.Throws<InvalidDataException>(() => ConvexHullDataSerializer.Deserialize(trailing));
  }

  [Test]
  public void Serialize_And_CreateMesh_ValidateNullArguments()
  {
    Assert.Throws<ArgumentNullException>(() => ConvexHullDataSerializer.Serialize(null!, new List<MeshCollider>()));
    Assert.Throws<ArgumentNullException>(() => ConvexHullDataSerializer.CreateMesh(null!));
  }
}
