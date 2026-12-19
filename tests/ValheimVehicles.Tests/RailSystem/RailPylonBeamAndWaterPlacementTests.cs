using NUnit.Framework;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem.Demo;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailPylonBeamAndWaterPlacementTests
{
  [Test]
  public void CreateRailPylonPreset_HasVisibleWidthAndGentleRadialSoftness()
  {
    var preset = EitrTransferBeamConfig.CreateRailPylonPreset();

    Assert.That(preset.StartWidth, Is.GreaterThanOrEqualTo(0.8f));
    Assert.That(preset.EndWidth, Is.GreaterThanOrEqualTo(0.8f));
    Assert.That(preset.MidWidthMultiplier, Is.GreaterThanOrEqualTo(1.0f));
    Assert.That(preset.RadialSoftness, Is.LessThanOrEqualTo(0.75f));

    preset.GetWidthProfile(out var startW, out var midW, out var endW);
    Assert.That(startW, Is.EqualTo(preset.StartWidth).Within(0.001f));
    Assert.That(endW, Is.EqualTo(preset.EndWidth).Within(0.001f));
    Assert.That(midW, Is.GreaterThanOrEqualTo(startW));
  }

  [Test]
  public void IsOverWater_ReturnsTrueOnlyWhenGroundBelowWaterLevel()
  {
    Assert.That(RailTestWaterPlacementMath.IsOverWater(-5f, 0f), Is.True);
    Assert.That(RailTestWaterPlacementMath.IsOverWater(0f, 0f), Is.False);
    Assert.That(RailTestWaterPlacementMath.IsOverWater(2f, 0f), Is.False);
    Assert.That(RailTestWaterPlacementMath.IsOverWater(float.NaN, 0f), Is.False);
    Assert.That(RailTestWaterPlacementMath.IsOverWater(-5f, float.PositiveInfinity), Is.False);
  }

  [Test]
  public void ComputePylonBaseY_ElevatesAboveWaterWhenEnabled()
  {
    var overWaterY = RailTestWaterPlacementMath.ComputePylonBaseY(-12f, 0f, 1.5f, true);
    Assert.That(overWaterY, Is.EqualTo(1.5f).Within(0.001f));

    var onMountainY = RailTestWaterPlacementMath.ComputePylonBaseY(14f, 0f, 1.5f, true);
    Assert.That(onMountainY, Is.EqualTo(14f).Within(0.001f));

    var waterDisabledY = RailTestWaterPlacementMath.ComputePylonBaseY(-12f, 0f, 1.5f, false);
    Assert.That(waterDisabledY, Is.EqualTo(-12f).Within(0.001f));
  }

  [Test]
  public void ComputePylonBaseY_HandlesInvalidInputsAndNegativeClearance()
  {
    Assert.That(RailTestWaterPlacementMath.ComputePylonBaseY(float.NaN, 0f, 1.5f, true), Is.EqualTo(1.5f).Within(0.001f));
    Assert.That(RailTestWaterPlacementMath.ComputePylonBaseY(-4f, 0f, -3f, true), Is.EqualTo(0f).Within(0.001f));
    Assert.That(RailTestWaterPlacementMath.ComputePylonBaseY(-4f, 0f, float.NaN, true), Is.EqualTo(0f).Within(0.001f));
    Assert.That(RailTestWaterPlacementMath.ComputePylonBaseY(-4f, float.NaN, 1.5f, true), Is.EqualTo(-4f).Within(0.001f));
  }

  [Test]
  public void ComputeRequiredOceanShaftSegments_MatchesRailPylonShaftMath()
  {
    var segments = RailTestWaterPlacementMath.ComputeRequiredOceanShaftSegments(1.5f, -12f);
    var expected = RailPylonShaftMath.ComputeExtensionShaftCount(1.5f, -12f, RailPylonShaftMath.DefaultShaftHeight);
    Assert.That(segments, Is.EqualTo(expected));
    Assert.That(segments, Is.GreaterThan(0));
  }
}
