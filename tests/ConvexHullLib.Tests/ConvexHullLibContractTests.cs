using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;

namespace ConvexHullLib.Tests;

[TestFixture]
public class ConvexHullLibContractTests
{
  [Test]
  public void Assembly_HasMajorPinnedVersion_AndNoValheimOrBepInExDependencies()
  {
    var assembly = typeof(ConvexHullCalculator).Assembly;
    var name = assembly.GetName();

    Assert.That(name.Name, Is.EqualTo("ConvexHullLib"));
    Assert.That(name.Version, Is.EqualTo(new System.Version(1, 0, 0, 0)));

    var referencedNames = assembly.GetReferencedAssemblies()
      .Select(a => a.Name ?? string.Empty)
      .ToList();

    Assert.That(referencedNames, Does.Not.Contain("ValheimVehicles"));
    Assert.That(referencedNames, Does.Not.Contain("assembly_valheim"));
    Assert.That(referencedNames, Does.Not.Contain("BepInEx"));
    Assert.That(referencedNames, Does.Not.Contain("Jotunn"));
  }

  [Test]
  public void CalculatorAndSerializer_RoundTripUnitCubeHull()
  {
    var cubePoints = new List<Vector3>
    {
      new Vector3(0, 0, 0),
      new Vector3(1, 0, 0),
      new Vector3(0, 1, 0),
      new Vector3(1, 1, 0),
      new Vector3(0, 0, 1),
      new Vector3(1, 0, 1),
      new Vector3(0, 1, 1),
      new Vector3(1, 1, 1),
      new Vector3(0.5f, 0.5f, 0.5f) // interior point must be discarded
    };

    var calculator = new ConvexHullCalculator();
    var verts = new List<Vector3>();
    var tris = new List<int>();
    var normals = new List<Vector3>();

    calculator.GenerateHull(cubePoints, false, ref verts, ref tris, ref normals, out var hasBailed);

    Assert.That(hasBailed, Is.False);
    Assert.That(verts.Count, Is.EqualTo(8));
    Assert.That(tris.Count, Is.EqualTo(36));
    Assert.That(normals.Count, Is.EqualTo(0));

    var splitVerts = new List<Vector3>();
    var splitTris = new List<int>();
    var splitNormals = new List<Vector3>();
    calculator.GenerateHull(cubePoints, true, ref splitVerts, ref splitTris, ref splitNormals, out var splitBailed);
    Assert.That(splitBailed, Is.False);
    Assert.That(splitVerts.Count, Is.EqualTo(36));
    Assert.That(splitNormals.Count, Is.EqualTo(36));

    using var ms = new System.IO.MemoryStream();
    using (var writer = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, true))
    {
      writer.Write((byte)1); // format version
      writer.Write((byte)1); // collider count
      writer.Write(false);   // isTrigger
      writer.Write((ushort)verts.Count);
      writer.Write((ushort)(tris.Count / 3));
      foreach (var v in verts)
      {
        writer.Write(v.x);
        writer.Write(v.y);
        writer.Write(v.z);
      }
      foreach (var t in tris)
      {
        writer.Write((ushort)t);
      }
    }

    var deserialized = ConvexHullDataSerializer.Deserialize(ms.ToArray());
    Assert.That(deserialized, Has.Count.EqualTo(1));
    Assert.That(deserialized[0].Vertices.Length, Is.EqualTo(verts.Count));
    Assert.That(deserialized[0].Triangles.Length, Is.EqualTo(tris.Count));
  }
}
