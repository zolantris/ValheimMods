using System;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailPylonMountMathTests
{
  [TestCase(1f, 0f)]
  [TestCase(-1f, 0f)]
  [TestCase(0f, 1f)]
  [TestCase(0f, -1f)]
  public void WallMount_RotatesBaseIntoWallWithoutMovingTheRailHead(float x, float z)
  {
    var head = new Vector3(15f, 40f, 25f);
    var normal = new Vector3(x, 0f, z);
    var pose = RailPylonMountMath.Resolve(head, 3.8f, (origin, direction, _) =>
      Vector3.Dot(direction, -normal) > 0.99f
        ? new RailPylonSurfaceHit { Point = origin - normal * 3.5f, Normal = normal }
        : (RailPylonSurfaceHit?)null);
    Assert.That(pose.IsWallMounted, Is.True);
    Assert.That(Vector3.Distance(pose.Rotation * Vector3.up, normal), Is.LessThan(0.0001f));
    Assert.That(Vector3.Distance(pose.Position + pose.Rotation * Vector3.up * 3.8f, head), Is.LessThan(0.0001f));
    Assert.That(Vector3.Dot(pose.Position - (head - normal * 3.5f), normal), Is.LessThan(0f),
      "The tower base should embed slightly inside the wall while preserving the rail head.");
    var turretRotation = RailPylonBeamMath.ComputeBisectedTurretRotation(head, head - Vector3.forward, head + Vector3.forward);
    Assert.That(Vector3.Distance(turretRotation * Vector3.up, Vector3.up), Is.LessThan(0.0001f));
  }

  [Test]
  public void NoSuitableWall_LeavesTowerUprightAndElevated()
  {
    var head = new Vector3(1f, 50f, 3f);
    var pose = RailPylonMountMath.Resolve(head, 4f, (_, _, _) => null);
    Assert.That(pose.Position, Is.EqualTo(new Vector3(1f, 46f, 3f)));
    Assert.That(pose.Rotation, Is.EqualTo(Quaternion.identity));
    Assert.That(pose.IsWallMounted, Is.False);
  }

  [TestCase(0)]
  [TestCase(1)]
  [TestCase(2)]
  [TestCase(3)]
  [TestCase(4)]
  public void InvalidOrUnsuitableSurface_IsNotUsedAsWallMount(int kind)
  {
    var head = new Vector3(0f, 20f, 0f);
    var pose = RailPylonMountMath.Resolve(head, 4f, (origin, direction, _) => new RailPylonSurfaceHit
    {
      Point = kind == 0 ? new Vector3(float.NaN, 0f, 0f) : origin + direction * (kind == 4 ? 10f : 2f),
      Normal = kind == 1 ? Vector3.zero : kind == 2 ? Vector3.up : kind == 3 ? direction : -direction
    });
    Assert.That(pose.IsWallMounted, Is.False);
  }

  [Test]
  public void InvalidMountInput_ReportsAnExplicitError()
  {
    Assert.Throws<ArgumentException>(() => RailPylonMountMath.Resolve(Vector3.zero, 0f, (_, _, _) => null));
    Assert.Throws<ArgumentException>(() => RailPylonMountMath.Resolve(
      new Vector3(float.NaN, 0f, 0f), 4f, (_, _, _) => null));
    Assert.Throws<ArgumentException>(() => RailPylonMountMath.Resolve(Vector3.zero, 4f, null!));
  }
}
