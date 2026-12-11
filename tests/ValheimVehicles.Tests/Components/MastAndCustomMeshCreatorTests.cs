using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Services;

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
    Assert.That(CustomMeshCreatorCore.GetRequiredPointCount(CustomMeshCreatorComponent.MeshCreatorTypeEnum.WaterMask), Is.EqualTo(8));
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      CustomMeshCreatorCore.GetRequiredPointCount((CustomMeshCreatorComponent.MeshCreatorTypeEnum)99));
  }

  [Test]
  public void CustomMeshCreatorCore_EvaluateReadiness_CoversAllBranches()
  {
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(8, 8, true), Is.EqualTo(MeshCreationReadiness.ResetRequired));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(8, 8, false), Is.EqualTo(MeshCreationReadiness.Ready));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(3, 8, false), Is.EqualTo(MeshCreationReadiness.Waiting));
    Assert.That(CustomMeshCreatorCore.EvaluateReadiness(9, 8, false), Is.EqualTo(MeshCreationReadiness.ResetRequired));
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
