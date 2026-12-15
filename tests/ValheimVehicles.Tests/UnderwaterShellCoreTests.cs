using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests;

[TestFixture]
public class UnderwaterShellCoreTests
{
  [Test]
  public void SanitizeNonNegative_HandlesValidNegativeAndNonFiniteValues()
  {
    Assert.That(UnderwaterShellCore.SanitizeNonNegative(0.5f), Is.EqualTo(0.5f));
    Assert.That(UnderwaterShellCore.SanitizeNonNegative(0f), Is.EqualTo(0f));
    Assert.That(UnderwaterShellCore.SanitizeNonNegative(-1f, 0.25f), Is.EqualTo(0.25f));
    Assert.That(UnderwaterShellCore.SanitizeNonNegative(float.NaN, 0.25f), Is.EqualTo(0.25f));
    Assert.That(UnderwaterShellCore.SanitizeNonNegative(float.PositiveInfinity, 0.25f), Is.EqualTo(0.25f));
    Assert.That(UnderwaterShellCore.SanitizeNonNegative(float.NegativeInfinity, 0.25f), Is.EqualTo(0.25f));
  }

  [Test]
  public void ClassifySubmersion_ReturnsExpectedStates()
  {
    Assert.That(
      UnderwaterShellCore.ClassifySubmersion(32f, 38f, waterLevel: 30f),
      Is.EqualTo(WaterZoneSubmersionState.AboveWater));

    Assert.That(
      UnderwaterShellCore.ClassifySubmersion(26f, 32f, waterLevel: 30f),
      Is.EqualTo(WaterZoneSubmersionState.IntersectingSurface));

    Assert.That(
      UnderwaterShellCore.ClassifySubmersion(20f, 29.5f, waterLevel: 30f, surfaceMargin: 0.15f),
      Is.EqualTo(WaterZoneSubmersionState.FullySubmerged));

    // Reversed min/max arguments still classify correctly.
    Assert.That(
      UnderwaterShellCore.ClassifySubmersion(28f, 20f, waterLevel: 30f),
      Is.EqualTo(WaterZoneSubmersionState.FullySubmerged));

    // Within surface margin counts as intersecting rather than fully submerged.
    Assert.That(
      UnderwaterShellCore.ClassifySubmersion(20f, 29.95f, waterLevel: 30f, surfaceMargin: 0.15f),
      Is.EqualTo(WaterZoneSubmersionState.IntersectingSurface));
  }

  [Test]
  public void ClassifySubmersion_NonFiniteInputsReturnAboveWater()
  {
    Assert.That(
      UnderwaterShellCore.ClassifySubmersion(float.NaN, 25f, 30f),
      Is.EqualTo(WaterZoneSubmersionState.AboveWater));
    Assert.That(
      UnderwaterShellCore.ClassifySubmersion(10f, float.PositiveInfinity, 30f),
      Is.EqualTo(WaterZoneSubmersionState.AboveWater));
    Assert.That(
      UnderwaterShellCore.ClassifySubmersion(10f, 25f, float.NegativeInfinity),
      Is.EqualTo(WaterZoneSubmersionState.AboveWater));
  }

  [Test]
  public void EvaluateVisuals_FullySubmergedHideWaterWithShellEnabled_SwapsMaskForShell()
  {
    var decision = UnderwaterShellCore.EvaluateVisuals(
      WaterZoneMode.HideWater,
      isUnderwaterShellEnabled: true,
      worldMinY: 10f,
      worldMaxY: 20f,
      waterLevel: 30f);

    Assert.That(decision.SubmersionState, Is.EqualTo(WaterZoneSubmersionState.FullySubmerged));
    Assert.That(decision.ShouldRenderWaterMask, Is.False);
    Assert.That(decision.ShouldRenderUnderwaterShell, Is.True);
  }

  [Test]
  public void EvaluateVisuals_IntersectingSurface_KeepsWaterMaskAndDisablesShell()
  {
    var decision = UnderwaterShellCore.EvaluateVisuals(
      WaterZoneMode.HideWater,
      isUnderwaterShellEnabled: true,
      worldMinY: 25f,
      worldMaxY: 32f,
      waterLevel: 30f);

    Assert.That(decision.SubmersionState, Is.EqualTo(WaterZoneSubmersionState.IntersectingSurface));
    Assert.That(decision.ShouldRenderWaterMask, Is.True);
    Assert.That(decision.ShouldRenderUnderwaterShell, Is.False);
  }

  [Test]
  public void EvaluateVisuals_ShellDisabled_DisablesShell()
  {
    var disabledDecision = UnderwaterShellCore.EvaluateVisuals(
      WaterZoneMode.HideWater,
      isUnderwaterShellEnabled: false,
      worldMinY: 10f,
      worldMaxY: 20f,
      waterLevel: 30f);

    Assert.That(disabledDecision.ShouldRenderWaterMask, Is.True);
    Assert.That(disabledDecision.ShouldRenderUnderwaterShell, Is.False);
  }

  [Test]
  public void EvaluateVisuals_WaterZoneOnly_EnablesShellWhenFullySubmergedOnly()
  {
    var submergedDecision = UnderwaterShellCore.EvaluateVisuals(
      WaterZoneMode.WaterZoneOnly,
      isUnderwaterShellEnabled: true,
      worldMinY: 10f,
      worldMaxY: 20f,
      waterLevel: 30f);

    Assert.That(submergedDecision.ShouldRenderWaterMask, Is.False);
    Assert.That(submergedDecision.ShouldRenderUnderwaterShell, Is.True);

    var surfaceDecision = UnderwaterShellCore.EvaluateVisuals(
      WaterZoneMode.WaterZoneOnly,
      isUnderwaterShellEnabled: true,
      worldMinY: 25f,
      worldMaxY: 32f,
      waterLevel: 30f);

    Assert.That(surfaceDecision.ShouldRenderWaterMask, Is.False);
    Assert.That(surfaceDecision.ShouldRenderUnderwaterShell, Is.False);
  }

  [Test]
  public void ComputeChildBoxScaleMultiplier_ExpandsByExactPaddingPerFace()
  {
    var mult = UnderwaterShellCore.ComputeChildBoxScaleMultiplier(new Vector3(4f, 2f, 10f), 0.5f);

    Assert.That(mult.x, Is.EqualTo(1.25f).Within(1e-5f));
    Assert.That(mult.y, Is.EqualTo(1.5f).Within(1e-5f));
    Assert.That(mult.z, Is.EqualTo(1.1f).Within(1e-5f));

    // Zero or negative padding returns Vector3.one.
    Assert.That(UnderwaterShellCore.ComputeChildBoxScaleMultiplier(new Vector3(4f, 2f, 10f), 0f), Is.EqualTo(Vector3.one));
    Assert.That(UnderwaterShellCore.ComputeChildBoxScaleMultiplier(new Vector3(4f, 2f, 10f), -0.5f), Is.EqualTo(Vector3.one));
  }

  [Test]
  public void InflateConvexHullVertices_ExpandsTetrahedronOutward()
  {
    var verts = new[]
    {
      new Vector3(0f, 1f, 0f),
      new Vector3(-1f, -1f, 1f),
      new Vector3(1f, -1f, 1f),
      new Vector3(0f, -1f, -1f)
    };
    // Intentionally mix inward and outward triangle winding to verify centroid orientation guard.
    var tris = new[]
    {
      0, 1, 2,
      0, 3, 2, // inverted winding
      0, 3, 1,
      1, 3, 2
    };

    var inflated = UnderwaterShellCore.InflateConvexHullVertices(verts, tris, 0.5f);
    Assert.That(inflated.Length, Is.EqualTo(verts.Length));

    var centroid = (verts[0] + verts[1] + verts[2] + verts[3]) / 4f;
    for (var i = 0; i < verts.Length; i++)
    {
      var originalDist = Vector3.Distance(verts[i], centroid);
      var inflatedDist = Vector3.Distance(inflated[i], centroid);
      Assert.That(inflatedDist, Is.GreaterThan(originalDist + 0.1f));
      Assert.That(Vector3.Distance(verts[i], inflated[i]), Is.EqualTo(0.5f).Within(1e-4f));
    }
  }

  [Test]
  public void InflateConvexHullVertices_HandlesEdgeCasesGracefully()
  {
    Assert.That(UnderwaterShellCore.InflateConvexHullVertices(null, null, 0.5f), Is.Empty);
    Assert.That(UnderwaterShellCore.InflateConvexHullVertices(new Vector3[0], new int[0], 0.5f), Is.Empty);

    var verts = new[] { new Vector3(1f, 0f, 0f), new Vector3(-1f, 0f, 0f) };
    // Zero padding returns exact copy.
    var noPad = UnderwaterShellCore.InflateConvexHullVertices(verts, null, 0f);
    Assert.That(noPad, Is.EqualTo(verts));

    // No triangles falls back to radial expansion from centroid.
    var radial = UnderwaterShellCore.InflateConvexHullVertices(verts, null, 0.5f);
    Assert.That(radial[0].x, Is.EqualTo(1.5f).Within(1e-5f));
    Assert.That(radial[1].x, Is.EqualTo(-1.5f).Within(1e-5f));

    // Out-of-range indices and degenerate triangles are skipped safely.
    var badTris = new[] { -1, 0, 1, 0, 0, 0 };
    var safe = UnderwaterShellCore.InflateConvexHullVertices(verts, badTris, 0.5f);
    Assert.That(safe[0].x, Is.EqualTo(1.5f).Within(1e-5f));

    // Single vertex at centroid stays put without NaN.
    var single = UnderwaterShellCore.InflateConvexHullVertices(new[] { new Vector3(2f, 3f, 4f) }, null, 0.5f);
    Assert.That(single[0], Is.EqualTo(new Vector3(2f, 3f, 4f)));
  }

  [Test]
  public void IsWithinRenderDistance_RespectsSquaredDistanceThreshold()
  {
    var origin = Vector3.zero;
    Assert.That(UnderwaterShellCore.IsWithinRenderDistance(origin, new Vector3(30f, 0f, 0f), 60f), Is.True);
    Assert.That(UnderwaterShellCore.IsWithinRenderDistance(origin, new Vector3(60f, 0f, 0f), 60f), Is.True);
    Assert.That(UnderwaterShellCore.IsWithinRenderDistance(origin, new Vector3(60.1f, 0f, 0f), 60f), Is.False);
    Assert.That(UnderwaterShellCore.IsWithinRenderDistance(origin, origin, 0f), Is.False);
    Assert.That(UnderwaterShellCore.IsWithinRenderDistance(origin, new Vector3(10f, 0f, 0f), float.NaN), Is.True);
  }

  [Test]
  public void ComputeNormalizedDryZoneMatrix_MapsDryInteriorToUnitCube()
  {
    // World-to-local matrix for a 4x2x6 box centered at world (10, 5, 0).
    var worldToLocal = Matrix4x4.Scale(new Vector3(0.25f, 0.5f, 1f / 6f)) *
                       Matrix4x4.Translate(new Vector3(-10f, -5f, 0f));
    var m = UnderwaterShellCore.ComputeNormalizedDryZoneMatrix(worldToLocal, Vector3.zero, Vector3.one);

    // Center maps to (0,0,0) -> inside [-0.5, 0.5]^3.
    var centerLocal = m.MultiplyPoint3x4(new Vector3(10f, 5f, 0f));
    Assert.That(centerLocal, Is.EqualTo(Vector3.zero));

    // Point 1.5m inside +X (half-extent is 2m) maps to +0.375 -> inside.
    var insideLocal = m.MultiplyPoint3x4(new Vector3(11.5f, 5f, 0f));
    Assert.That(insideLocal.x, Is.EqualTo(0.375f).Within(1e-5f));

    // Point 2.5m along +X (0.5m outside the 2m half-extent) maps to +0.625 -> outside.
    var outsideLocal = m.MultiplyPoint3x4(new Vector3(12.5f, 5f, 0f));
    Assert.That(outsideLocal.x, Is.EqualTo(0.625f).Within(1e-5f));
  }
}
