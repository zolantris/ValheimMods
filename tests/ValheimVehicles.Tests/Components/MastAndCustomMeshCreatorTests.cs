using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class MastAndCustomMeshCreatorTests
{
  [Test]
  public void MastSailMath_ResolveEffectiveSailPosition_RespectsShrinkingAndClamps()
  {
    Assert.That(MastSailMath.ResolveEffectiveSailPosition(false, 0f), Is.EqualTo(1f));
    Assert.That(MastSailMath.ResolveEffectiveSailPosition(true, -0.5f), Is.EqualTo(0f));
    Assert.That(MastSailMath.ResolveEffectiveSailPosition(true, 0.4f), Is.EqualTo(0.4f).Within(1e-5f));
    Assert.That(MastSailMath.ResolveEffectiveSailPosition(true, 2.5f), Is.EqualTo(1f));
  }

  [Test]
  public void MastSailMath_ComputeVanillaSailBottomPosition_InterpolatesAcrossBothSegments()
  {
    var furled = new Vector3(0f, 10f, 0f);
    var mid = new Vector3(0f, 6f, 0f);
    var unfurled = new Vector3(0f, 0f, 0f);

    Assert.That(MastSailMath.ComputeVanillaSailBottomPosition(furled, mid, unfurled, 0f), Is.EqualTo(furled));
    Assert.That(MastSailMath.ComputeVanillaSailBottomPosition(furled, mid, unfurled, 0.25f), Is.EqualTo(new Vector3(0f, 8f, 0f)));
    Assert.That(MastSailMath.ComputeVanillaSailBottomPosition(furled, mid, unfurled, 0.5f), Is.EqualTo(mid));
    Assert.That(MastSailMath.ComputeVanillaSailBottomPosition(furled, mid, unfurled, 0.75f), Is.EqualTo(new Vector3(0f, 3f, 0f)));
    Assert.That(MastSailMath.ComputeVanillaSailBottomPosition(furled, mid, unfurled, 1f), Is.EqualTo(unfurled));
  }

  [Test]
  public void MastSailMath_BlendWeightAndLegacyScale_BehaveAsExpected()
  {
    Assert.That(MastSailMath.ShouldUpdateBlendWeight(0.5f, 0.5f), Is.False);
    Assert.That(MastSailMath.ShouldUpdateBlendWeight(0.5f, 0.8f), Is.True);

    var custom = new Vector3(1f, 0.3f, 1f);
    Assert.That(MastSailMath.ResolveLegacyCustomScale(true, custom), Is.EqualTo(custom));
    Assert.That(MastSailMath.ResolveLegacyCustomScale(false, custom), Is.EqualTo(Vector3.one));
  }

  [Test]
  public void CustomMeshCreatorCore_GetRequiredPointCount_HandlesValidAndInvalidTypes()
  {
    Assert.That(CustomMeshCreatorCore.GetRequiredPointCount(global::ValheimVehicles.Services.MeshCreatorTypeEnum.WaterMask), Is.EqualTo(8));
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      CustomMeshCreatorCore.GetRequiredPointCount((global::ValheimVehicles.Services.MeshCreatorTypeEnum)99));
  }

  [Test]
  public void CustomMeshCreatorCore_EvaluateReadiness_CoversAllBranches()
  {
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(8, 8, true), Is.EqualTo(MeshCreationReadiness.ResetRequired));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(8, 8, false), Is.EqualTo(MeshCreationReadiness.Ready));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(3, 8, false), Is.EqualTo(MeshCreationReadiness.Waiting));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(9, 8, false), Is.EqualTo(MeshCreationReadiness.Ready));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(12, 8, false), Is.EqualTo(MeshCreationReadiness.Ready));
  }

  [Test]
  public void CustomMeshCreatorCore_TryBuildConvexHull_GeneratesValidHullFromEightOrMorePoints()
  {
    var cubePoints = new List<Vector3>
    {
      new(0f, 0f, 0f),
      new(4f, 0f, 0f),
      new(0f, 4f, 0f),
      new(4f, 4f, 0f),
      new(0f, 0f, 4f),
      new(4f, 0f, 4f),
      new(0f, 4f, 4f),
      new(4f, 4f, 4f),
      new(2f, 2f, 6f) // 9th point extending the hull
    };

    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(cubePoints, 8, out var hullData), Is.True);
    Assert.That(hullData, Is.Not.Null);
    Assert.That(hullData!.Vertices.Length, Is.GreaterThanOrEqualTo(4));
    Assert.That(hullData.Triangles.Length, Is.GreaterThanOrEqualTo(12));
    Assert.That(hullData.Triangles.Length % 3, Is.EqualTo(0));
    Assert.That(hullData.LocalCenter, Is.EqualTo(new Vector3(2f, 2f, 3f)));
    Assert.That(hullData.LocalSize, Is.EqualTo(new Vector3(4f, 4f, 6f)));
  }

  [Test]
  public void CustomMeshCreatorCore_TryBuildConvexHull_RejectsInvalidOrInsufficientPoints()
  {
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(null, 8, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(new List<Vector3> { Vector3.zero }, 8, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(new List<Vector3>
    {
      Vector3.zero, Vector3.right, Vector3.up, Vector3.forward,
      Vector3.one, Vector3.left, Vector3.down, Vector3.back
    }, 3, out _), Is.False);

    var nanPoints = new List<Vector3>
    {
      new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 1f, 0f), new(1f, 1f, 0f),
      new(0f, 0f, 1f), new(1f, 0f, 1f), new(0f, 1f, 1f), new(float.NaN, 1f, 1f)
    };
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(nanPoints, 8, out _), Is.False);

    // Coplanar points cannot form a 3D convex hull
    var coplanar = new List<Vector3>
    {
      new(0f, 0f, 0f), new(1f, 0f, 0f), new(2f, 0f, 0f), new(3f, 0f, 0f),
      new(0f, 0f, 1f), new(1f, 0f, 1f), new(2f, 0f, 1f), new(3f, 0f, 1f)
    };
    Assert.That(CustomMeshCreatorCore.TryBuildConvexHull(coplanar, 8, out _), Is.False);
  }

  [Test]
  public void CustomMeshCreatorCore_HullSerialization_RoundTripsAndRejectsCorruptPayloads()
  {
    var vertices = new[]
    {
      new Vector3(0f, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(0f, 1f, 0f),
      new Vector3(0f, 0f, 1f)
    };
    var triangles = new[]
    {
      0, 2, 1,
      0, 1, 3,
      1, 2, 3,
      0, 3, 2
    };

    var bytes = CustomMeshCreatorCore.SerializeHullData(vertices, triangles);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(bytes, out var outVerts, out var outTris), Is.True);
    Assert.That(outVerts, Is.EqualTo(vertices));
    Assert.That(outTris, Is.EqualTo(triangles));

    // Invalid serialize inputs
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(Array.Empty<Vector3>(), triangles));
    Assert.Throws<ArgumentException>(() => CustomMeshCreatorCore.SerializeHullData(vertices, new[] { 0, 1, 2 }));

    // Corrupt / invalid deserialize payloads
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(null, out _, out _), Is.False);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(new byte[] { 1, 2 }, out _, out _), Is.False);

    var badVersion = (byte[])bytes.Clone();
    badVersion[0] = 99;
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(badVersion, out _, out _), Is.False);

    var truncated = new byte[bytes.Length - 2];
    Array.Copy(bytes, truncated, truncated.Length);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(truncated, out _, out _), Is.False);

    var trailing = new byte[bytes.Length + 1];
    Array.Copy(bytes, trailing, bytes.Length);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(trailing, out _, out _), Is.False);

    // Out-of-range triangle index
    var badIndexBytes = CustomMeshCreatorCore.SerializeHullData(vertices, new[]
    {
      0, 2, 99, 0, 1, 3, 1, 2, 3, 0, 3, 2
    });
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(badIndexBytes, out _, out _), Is.False);

    // Non-finite vertex
    var nanVerts = new[]
    {
      new Vector3(float.PositiveInfinity, 0f, 0f),
      new Vector3(1f, 0f, 0f),
      new Vector3(0f, 1f, 0f),
      new Vector3(0f, 0f, 1f)
    };
    var nanBytes = CustomMeshCreatorCore.SerializeHullData(nanVerts, triangles);
    Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(nanBytes, out _, out _), Is.False);

    // Invalid vertex count / triangle count in stream
    using (var ms = new MemoryStream())
    using (var bw = new BinaryWriter(ms))
    {
      bw.Write((byte)1);
      bw.Write(2); // < 4
      bw.Write(12);
      Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(ms.ToArray(), out _, out _), Is.False);
    }

    using (var ms = new MemoryStream())
    using (var bw = new BinaryWriter(ms))
    {
      bw.Write((byte)1);
      bw.Write(4);
      for (var i = 0; i < 4; i++) { bw.Write(0f); bw.Write(0f); bw.Write(0f); }
      bw.Write(13); // not divisible by 3
      Assert.That(CustomMeshCreatorCore.TryDeserializeHullData(ms.ToArray(), out _, out _), Is.False);
    }
  }

  [Test]
  public void CustomMeshCreatorCore_WaterMeshEditModePolicy_ShowsAndHidesCorrectly()
  {
    Assert.That(VehicleZdoVars.CustomMeshHullData, Is.EqualTo("ValheimVehicles_CustomMeshHullData"));
    Assert.That(CustomMeshCreatorCore.WaterMaskCreatorRenderQueue, Is.EqualTo(2898));
    Assert.That(CustomMeshCreatorCore.WaterMaskCubeSizes, Is.EqualTo(new[] { 2, 4 }));

    Assert.That(PrefabNames.GetCustomWaterMaskCubeName(2), Is.EqualTo(PrefabNames.CustomWaterMaskCube2x2));
    Assert.That(PrefabNames.GetCustomWaterMaskCubeName(4), Is.EqualTo(PrefabNames.CustomWaterMaskCube4x4));
    Assert.That(PrefabNames.GetCustomWaterMaskCubeName(8), Is.EqualTo("ValheimVehicles_CustomWaterMaskCube_8x8"));

    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece(null), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece(""), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece(PrefabNames.CustomWaterMaskCreator), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece($"{PrefabNames.CustomWaterMaskCreator}(Clone)"), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskPointCreatorPiece(PrefabNames.CustomWaterMaskCube2x2), Is.False);

    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(null), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(""), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(PrefabNames.CustomWaterMaskCube2x2), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece($"{PrefabNames.CustomWaterMaskCube2x2}(Clone)"), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(PrefabNames.CustomWaterMaskCube4x4), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece($"{PrefabNames.CustomWaterMaskCube4x4}(Clone)"), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMaskCubePiece(PrefabNames.CustomWaterMaskCreator), Is.False);

    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(null), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(""), Is.False);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(PrefabNames.CustomWaterMaskCreator), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece($"{PrefabNames.CustomWaterMaskCreator}(Clone)"), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(PrefabNames.CustomWaterMaskCube2x2), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece($"{PrefabNames.CustomWaterMaskCube4x4}(Clone)"), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece(PrefabNames.ShipWaterMaskEraser), Is.True);
    Assert.That(CustomMeshCreatorCore.IsWaterMeshRelatedPiece("wood_floor"), Is.False);

    // Show when holding vehicle hammer in place mode with building tool, cube, eraser, or remove tool
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, PrefabNames.CustomWaterMaskCreator, false), Is.True);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, PrefabNames.CustomWaterMaskCube2x2, false), Is.True);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, PrefabNames.CustomWaterMaskCube4x4, false), Is.True);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, PrefabNames.ShipWaterMaskEraser, false), Is.True);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, "hammer_remove", true), Is.True);

    // Hide when recipe changes to unrelated piece, hammer unequipped, or not in place mode
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, true, "wood_floor", false), Is.False);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(false, true, PrefabNames.CustomWaterMaskCreator, false), Is.False);
    Assert.That(CustomMeshCreatorCore.ShouldShowWaterMeshes(true, false, PrefabNames.CustomWaterMaskCreator, false), Is.False);
  }

  [Test]
  public void CustomMeshCreatorCore_ComputeLocalBoundsAndWorldPosition_ReturnsExactGeometry()
  {
    var empty = CustomMeshCreatorCore.ComputeLocalBounds(Array.Empty<Vector3>());
    Assert.That(empty.center, Is.EqualTo(Vector3.zero));
    Assert.That(empty.size, Is.EqualTo(Vector3.zero));

    var nullBounds = CustomMeshCreatorCore.ComputeLocalBounds(null!);
    Assert.That(nullBounds.size, Is.EqualTo(Vector3.zero));

    var points = new List<Vector3>
    {
      new(2f, 4f, 6f),
      new(6f, 8f, 10f)
    };
    var bounds = CustomMeshCreatorCore.ComputeLocalBounds(points);
    Assert.That(bounds.center, Is.EqualTo(new Vector3(4f, 6f, 8f)));
    Assert.That(bounds.size, Is.EqualTo(new Vector3(4f, 4f, 4f)));

    var worldPos = CustomMeshCreatorCore.ComputeMeshWorldPosition(
      new Vector3(100f, 10f, 200f),
      new Vector3(2f, 4f, 6f),
      bounds.center);
    Assert.That(worldPos, Is.EqualTo(new Vector3(102f, 12f, 202f)));
  }
}
