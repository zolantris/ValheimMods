using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class RopeLadderMathTests
{
  [Test]
  public void WithYellowBold_WrapsTextInUnityRichTextTags()
  {
    Assert.That(RopeLadderMath.WithYellowBold("E"), Is.EqualTo("[<color=yellow><b>E</b></color>]"));
    Assert.That(RopeLadderComponent.WithYellowBold("E"), Is.EqualTo("[<color=yellow><b>E</b></color>]"));
  }

  [Test]
  public void BuildHoverLocalizationTemplate_IncludesModifiersAndOptionalHints()
  {
    var slowNoHints = RopeLadderMath.BuildHoverLocalizationTemplate(false, false, false);
    Assert.That(slowNoHints, Does.Contain("$valheim_vehicles_slow"));
    Assert.That(slowNoHints, Does.Not.Contain("$valheim_vehicles_auto"));
    Assert.That(slowNoHints, Does.Not.Contain("$KEY_AutoRun"));

    var fastAutoWithHints = RopeLadderMath.BuildHoverLocalizationTemplate(true, true, true);
    Assert.That(fastAutoWithHints, Does.Contain("$valheim_vehicles_fast, $valheim_vehicles_auto"));
    Assert.That(fastAutoWithHints, Does.Contain("$KEY_AutoRun"));
    Assert.That(fastAutoWithHints, Does.Contain("$KEY_Run"));
  }

  [Test]
  public void IsTiltWithinLimit_ChecksPitchAndRoll()
  {
    Assert.That(RopeLadderMath.IsTiltWithinLimit(new Vector3(0f, 180f, 0f)), Is.True);
    Assert.That(RopeLadderMath.IsTiltWithinLimit(new Vector3(40f, 0f, -40f)), Is.True);
    Assert.That(RopeLadderMath.IsTiltWithinLimit(new Vector3(41f, 0f, 0f)), Is.False);
    Assert.That(RopeLadderMath.IsTiltWithinLimit(new Vector3(0f, 0f, -41f)), Is.False);
  }

  [Test]
  public void NormalizeStepDistance_AndComputeStepCount_ClampAndRoundCorrectly()
  {
    Assert.That(RopeLadderMath.NormalizeStepDistance(0.05f), Is.EqualTo(0.5f));
    Assert.That(RopeLadderMath.NormalizeStepDistance(-1f), Is.EqualTo(0.5f));
    Assert.That(RopeLadderMath.NormalizeStepDistance(0.25f), Is.EqualTo(0.25f));

    var steps = RopeLadderMath.ComputeStepCount(10.2f, 40f, 0.5f, out var clamped);
    Assert.That(clamped, Is.EqualTo(10.2f).Within(1e-5f));
    Assert.That(steps, Is.EqualTo(20));

    var clampedMaxSteps = RopeLadderMath.ComputeStepCount(100f, 20f, 0.5f, out var clampedMax);
    Assert.That(clampedMax, Is.EqualTo(20f));
    Assert.That(clampedMaxSteps, Is.EqualTo(40));

    var clampedMinSteps = RopeLadderMath.ComputeStepCount(-5f, 20f, 0.5f, out var clampedMin);
    Assert.That(clampedMin, Is.EqualTo(0f));
    Assert.That(clampedMinSteps, Is.EqualTo(0));
  }

  [Test]
  public void ComputeStepAndColliderGeometry_ReturnsExpectedVectors()
  {
    Assert.That(RopeLadderMath.ComputeStepLocalPosition(3, 0.5f), Is.EqualTo(new Vector3(0f, -1.5f, 0f)));
    Assert.That(RopeLadderMath.ComputeColliderSize(12f), Is.EqualTo(new Vector3(1f, 12f, 0.1f)));
    Assert.That(RopeLadderMath.ComputeColliderLocalPosition(12f), Is.EqualTo(new Vector3(0f, -6f, 0f)));
  }
}
