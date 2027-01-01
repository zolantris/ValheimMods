using System.Collections.Generic;
using NUnit.Framework;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using UnityEngine;

namespace PowerSystem.Tests;

[TestFixture]
public class PowerShieldGeometryAndVisualTests
{
  [Test]
  public void BuildDomeMeshData_GeneratesValidOutwardSphereMeshAndSurfaceArea()
  {
    var mesh = PowerShieldGeometryCore.BuildDomeMeshData(10f, subdivisions: 2);

    Assert.Multiple(() =>
    {
      Assert.That(mesh.Vertices.Length, Is.GreaterThan(100));
      Assert.That(mesh.Triangles.Length % 3, Is.EqualTo(0));
      Assert.That(mesh.Normals.Length, Is.EqualTo(mesh.Vertices.Length));
      Assert.That(mesh.Uvs.Length, Is.EqualTo(mesh.Vertices.Length));
      Assert.That(mesh.SurfaceArea, Is.EqualTo(4f * Mathf.PI * 100f).Within(0.01f));
      Assert.That(mesh.BoundsExtent, Is.EqualTo(10f));
    });

    for (var i = 0; i < mesh.Vertices.Length; i++)
    {
      Assert.That(mesh.Vertices[i].magnitude, Is.EqualTo(10f).Within(0.01f));
      Assert.That(Vector3.Dot(mesh.Normals[i], mesh.Vertices[i].normalized), Is.GreaterThan(0.99f));
    }

    // NaN radius clamps safely
    var safeDome = PowerShieldGeometryCore.BuildDomeMeshData(float.NaN, subdivisions: 0);
    Assert.That(safeDome.BoundsExtent, Is.EqualTo(4f));
  }

  [Test]
  public void BuildRectangleMeshData_Generates4x4And8x8PanelsWithFacePlanes()
  {
    var rect4 = PowerShieldGeometryCore.BuildRectangleMeshData(4f, 4f);
    var rect8 = PowerShieldGeometryCore.BuildRectangleMeshData(8f, 8f);
    var rectSafe = PowerShieldGeometryCore.BuildRectangleMeshData(float.NaN, float.PositiveInfinity, float.NaN);

    Assert.Multiple(() =>
    {
      Assert.That(rect4.SurfaceArea, Is.EqualTo(16f).Within(0.01f));
      Assert.That(rect4.FacePlanes.Length, Is.EqualTo(6));
      Assert.That(rect4.Vertices.Length, Is.GreaterThan(16));
      Assert.That(rect4.Triangles.Length % 3, Is.EqualTo(0));
      Assert.That(rect8.SurfaceArea, Is.EqualTo(64f).Within(0.01f));
      Assert.That(rect8.BoundsExtent, Is.EqualTo(4f));
      Assert.That(rectSafe.SurfaceArea, Is.EqualTo(16f).Within(0.01f));
    });
  }

  [Test]
  public void BuildConvexHullMeshData_Wraps3DPointCloudAndFallsBackOnDegenerateInputs()
  {
    // 3D irregular box + interior point + NaN point
    var points = new List<Vector3>
    {
      new Vector3(-3f, -2f, -4f),
      new Vector3(3f, -2f, -4f),
      new Vector3(-3f, 2f, -4f),
      new Vector3(3f, 2f, -4f),
      new Vector3(-3f, -2f, 4f),
      new Vector3(3f, -2f, 4f),
      new Vector3(-3f, 2f, 4f),
      new Vector3(3f, 2f, 4f),
      new Vector3(0f, 5f, 0f), // roof peak
      new Vector3(0f, 0f, 0f), // interior point
      new Vector3(float.NaN, 0f, 0f)
    };

    var hull = PowerShieldGeometryCore.BuildConvexHullMeshData(points, padding: 1.5f);
    Assert.Multiple(() =>
    {
      Assert.That(hull.Vertices.Length, Is.GreaterThanOrEqualTo(12));
      Assert.That(hull.Triangles.Length % 3, Is.EqualTo(0));
      Assert.That(hull.FacePlanes.Length, Is.GreaterThanOrEqualTo(4));
      Assert.That(hull.SurfaceArea, Is.GreaterThan(50f));
      Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Custom, Vector3.zero, 10f, 4f, 4f, hull.FacePlanes), Is.True);
      Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Custom, new Vector3(0f, 20f, 0f), 10f, 4f, 4f, hull.FacePlanes), Is.False);
    });

    // Fallback: null / empty points
    var emptyFallback = PowerShieldGeometryCore.BuildConvexHullMeshData(null, padding: 1f);
    Assert.That(emptyFallback.FacePlanes.Length, Is.EqualTo(6));
    Assert.That(emptyFallback.Vertices.Length, Is.GreaterThan(0));

    // Fallback: coplanar points (all Y = 0)
    var coplanar = new List<Vector3>
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(4f, 0f, 0f),
      new Vector3(4f, 0f, 4f),
      new Vector3(0f, 0f, 4f)
    };
    var coplanarFallback = PowerShieldGeometryCore.BuildConvexHullMeshData(coplanar, padding: 1f);
    Assert.That(coplanarFallback.FacePlanes.Length, Is.EqualTo(6));
    Assert.That(coplanarFallback.SurfaceArea, Is.GreaterThan(10f));
  }

  [Test]
  public void ContainmentAttackRulesAndOneWayExit_BehaveAsSpecified()
  {
    // Dome containment
    Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Dome, new Vector3(2f, 0f, 0f), 8f, 4f, 4f), Is.True);
    Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Dome, new Vector3(12f, 0f, 0f), 8f, 4f, 4f), Is.False);
    Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Dome, new Vector3(float.NaN, 0f, 0f), 8f, 4f, 4f), Is.False);

    // Rectangle containment (-Z is interior, +Z is exterior)
    Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Rectangle4x4, new Vector3(0f, 0f, -1f), 4f, 4f, 4f), Is.True);
    Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Rectangle4x4, new Vector3(0f, 0f, 1f), 4f, 4f, 4f), Is.False);

    // Custom without planes falls back to radius
    Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Custom, Vector3.zero, 6f, 4f, 4f, null), Is.True);
    Assert.That(PowerShieldGeometryCore.IsPointInsideShield(PowerShieldType.Custom, new Vector3(20f, 0f, 0f), 6f, 4f, 4f, null), Is.False);

    // Attack rules
    Assert.Multiple(() =>
    {
      Assert.That(PowerShieldGeometryCore.ShouldAllowAttack(PowerShieldAttackMode.BlockBothSides, true), Is.False);
      Assert.That(PowerShieldGeometryCore.ShouldAllowAttack(PowerShieldAttackMode.BlockBothSides, false), Is.False);
      Assert.That(PowerShieldGeometryCore.ShouldAllowAttack(PowerShieldAttackMode.AllowInteriorAttacks, true), Is.True);
      Assert.That(PowerShieldGeometryCore.ShouldAllowAttack(PowerShieldAttackMode.AllowInteriorAttacks, false), Is.False);
    });

    // One-way exit: player starts inside -> approaches boundary -> passes out -> locked out on re-entry
    var passInside = PowerShieldGeometryCore.EvaluateOneWayExitPassThrough(false, true, true, true, out var tracked1);
    Assert.That(passInside, Is.True);
    Assert.That(tracked1, Is.True);

    // Crossing outside while still overlapping boundary
    var passCrossing = PowerShieldGeometryCore.EvaluateOneWayExitPassThrough(tracked1, false, true, true, out var tracked2);
    Assert.That(passCrossing, Is.True);
    Assert.That(tracked2, Is.True);

    // Cleared outside boundary -> tracking resets
    var passOutsideClear = PowerShieldGeometryCore.EvaluateOneWayExitPassThrough(tracked2, false, false, true, out var tracked3);
    Assert.That(passOutsideClear, Is.False);
    Assert.That(tracked3, Is.False);

    // Trying to re-enter from outside -> BLOCKED!
    var passReEnter = PowerShieldGeometryCore.EvaluateOneWayExitPassThrough(tracked3, false, true, true, out var tracked4);
    Assert.That(passReEnter, Is.False);
    Assert.That(tracked4, Is.False);

    // Disabled one-way exit always blocks
    var disabledExit = PowerShieldGeometryCore.EvaluateOneWayExitPassThrough(true, true, true, false, out _);
    Assert.That(disabledExit, Is.False);
  }

  [Test]
  public void VisualCore_ComputesHealthColorCracksDistortionAndAdaptiveScale()
  {
    var fullColor = PowerShieldVisualCore.ComputeHealthColor(1f);
    var midColor = PowerShieldVisualCore.ComputeHealthColor(0.5f);
    var critColor = PowerShieldVisualCore.ComputeHealthColor(0f);

    Assert.Multiple(() =>
    {
      // Full health is blue-dominant, critical health is red-dominant
      Assert.That(fullColor.b, Is.GreaterThan(fullColor.r));
      Assert.That(critColor.r, Is.GreaterThan(critColor.b));
      Assert.That(midColor, Is.EqualTo(PowerShieldVisualCore.MidHealthColor));

      // Cracks: 0 above 75%, increasing toward 1.0 as health drops
      Assert.That(PowerShieldVisualCore.ComputeCrackIntensity(1f), Is.EqualTo(0f));
      Assert.That(PowerShieldVisualCore.ComputeCrackIntensity(0.75f), Is.EqualTo(0f));
      Assert.That(PowerShieldVisualCore.ComputeCrackIntensity(0.375f), Is.EqualTo(0.5f).Within(0.01f));
      Assert.That(PowerShieldVisualCore.ComputeCrackIntensity(0f), Is.EqualTo(1f));

      // Distortion ripple decays from 1 at hit time to 0 after duration
      Assert.That(PowerShieldVisualCore.ComputeDistortionStrength(10f, 10f, 1f), Is.EqualTo(1f).Within(0.001f));
      Assert.That(PowerShieldVisualCore.ComputeDistortionStrength(10.5f, 10f, 1f), Is.EqualTo(0.25f).Within(0.001f));
      Assert.That(PowerShieldVisualCore.ComputeDistortionStrength(12f, 10f, 1f), Is.EqualTo(0f));
      Assert.That(PowerShieldVisualCore.ComputeDistortionStrength(float.NaN, 10f, 1f), Is.EqualTo(0f));
    });

    // Adaptive scale shrinks smoothly for larger shields so tiling stays visually balanced
    var smallScale = PowerShieldVisualCore.ComputeAdaptiveTileScale(PowerShieldType.Rectangle4x4, 4f, 4f, 4f, 2f);
    var largeDomeScale = PowerShieldVisualCore.ComputeAdaptiveTileScale(PowerShieldType.Dome, 40f, 4f, 4f, 40f);
    var customScale = PowerShieldVisualCore.ComputeAdaptiveTileScale(PowerShieldType.Custom, 10f, 4f, 4f, 20f);
    Assert.Multiple(() =>
    {
      Assert.That(smallScale, Is.GreaterThan(largeDomeScale));
      Assert.That(customScale, Is.InRange(0.25f, 1.5f));
    });

    var eval = PowerShieldVisualCore.Evaluate(
      PowerShieldType.Dome,
      0.2f,
      10.1f,
      10.0f,
      new Vector3(3f, 1f, 2f),
      12f,
      4f,
      4f,
      12f);
    Assert.Multiple(() =>
    {
      Assert.That(eval.CrackIntensity, Is.GreaterThan(0.5f));
      Assert.That(eval.DistortionStrength, Is.GreaterThan(0.5f));
      Assert.That(eval.HitPoint, Is.EqualTo(new Vector3(3f, 1f, 2f)));
      Assert.That(eval.Opacity, Is.InRange(0.2f, 0.95f));
    });
  }
}
