using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests;

[TestFixture]
public class WaterMaskConfiguratorCoreTests
{
  [Test]
  public void GetMaskColor_ProducesDistinctColorsAndClampsAlpha()
  {
    var c0 = WaterMaskConfiguratorCore.GetMaskColor(0, 0.35f);
    var c1 = WaterMaskConfiguratorCore.GetMaskColor(1, 0.35f);
    var c2 = WaterMaskConfiguratorCore.GetMaskColor(2, 0.35f);

    Assert.That(c0.a, Is.EqualTo(0.35f).Within(1e-5f));
    Assert.That(c0, Is.Not.EqualTo(c1));
    Assert.That(c1, Is.Not.EqualTo(c2));

    // Negative index clamps to 0; non-finite alpha falls back to 0.35f.
    Assert.That(WaterMaskConfiguratorCore.GetMaskColor(-5, float.NaN), Is.EqualTo(c0));
    Assert.That(WaterMaskConfiguratorCore.GetMaskColor(0, float.PositiveInfinity).a, Is.EqualTo(0.35f).Within(1e-5f));

    var swatch = WaterMaskConfiguratorCore.GetMaskSwatchColor(1);
    Assert.That(swatch.a, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(swatch.r, Is.EqualTo(c1.r).Within(1e-5f));
  }

  [Test]
  public void SelectInitialMaskIndex_PrefersCurrentMaskThenFirstThenNone()
  {
    Assert.That(WaterMaskConfiguratorCore.SelectInitialMaskIndex(0, -1), Is.EqualTo(-1));
    Assert.That(WaterMaskConfiguratorCore.SelectInitialMaskIndex(3, 2), Is.EqualTo(2));
    Assert.That(WaterMaskConfiguratorCore.SelectInitialMaskIndex(3, -1), Is.EqualTo(0));
    Assert.That(WaterMaskConfiguratorCore.SelectInitialMaskIndex(3, 10), Is.EqualTo(0));
  }

  [Test]
  public void FormatLabels_HandlesCurrentMaskDistanceAndModes()
  {
    Assert.That(
      WaterMaskConfiguratorCore.FormatMaskDisplayName(1, isCurrentMask: true),
      Is.EqualTo("Mask #1 (Current)"));
    Assert.That(
      WaterMaskConfiguratorCore.FormatMaskDisplayName(0, isCurrentMask: false),
      Is.EqualTo("Mask #1"));

    Assert.That(
      WaterMaskConfiguratorCore.FormatMaskRowLabel(2, WaterZoneMode.HideWater, 12.34f, isCurrentMask: false),
      Is.EqualTo("Mask #2 (12.3m) - Hide Water"));
    Assert.That(
      WaterMaskConfiguratorCore.FormatMaskRowLabel(1, WaterZoneMode.WaterZoneOnly, 0f, isCurrentMask: true),
      Is.EqualTo("Mask #1 [You are here] - Water Zone Only"));
    Assert.That(
      WaterMaskConfiguratorCore.FormatMaskRowLabel(3, WaterZoneMode.HideWater, float.NaN, isCurrentMask: false),
      Is.EqualTo("Mask #3 (0.0m) - Hide Water"));

    Assert.That(
      WaterMaskConfiguratorCore.FormatFloatingLabel(2, WaterZoneMode.WaterZoneOnly, isCurrentMask: true),
      Is.EqualTo("Mask #2 (Current)\nWater Zone Only"));
  }

  [Test]
  public void ComputeOverlayScaleOffset_ProducesMonotonicNonZeroOffsets()
  {
    var s1 = WaterMaskConfiguratorCore.ComputeOverlayScaleOffset(1);
    var s2 = WaterMaskConfiguratorCore.ComputeOverlayScaleOffset(2);
    var s3 = WaterMaskConfiguratorCore.ComputeOverlayScaleOffset(3);

    Assert.That(s1, Is.EqualTo(1f).Within(1e-6f));
    Assert.That(s2, Is.GreaterThan(s1));
    Assert.That(s3, Is.GreaterThan(s2));
    Assert.That(WaterMaskConfiguratorCore.ComputeOverlayScaleOffset(0), Is.EqualTo(1f).Within(1e-6f));
  }

  [Test]
  public void ComputeColliderCornerLocalPositions_ReturnsExactEightCornersInLocalSpace()
  {
    var corners = WaterMaskConfiguratorCore.ComputeColliderCornerLocalPositions(
      new Vector3(1f, -2f, 0.5f),
      new Vector3(2f, 4f, 6f));

    Assert.That(corners.Length, Is.EqualTo(8));
    Assert.That(WaterMaskConfiguratorCore.CornerSnapPointLabels.Length, Is.EqualTo(8));
    Assert.That(WaterMaskConfiguratorCore.CornerSnapPointLabels[0], Is.EqualTo("Bottom Back Left"));
    Assert.That(WaterMaskConfiguratorCore.CornerSnapPointLabels[7], Is.EqualTo("Top Front Right"));
    Assert.That(corners[0], Is.EqualTo(new Vector3(0f, -4f, -2.5f)));
    Assert.That(corners[7], Is.EqualTo(new Vector3(2f, 0f, 3.5f)));

    // Negative collider sizes use absolute magnitudes.
    var negCorners = WaterMaskConfiguratorCore.ComputeColliderCornerLocalPositions(
      Vector3.zero,
      new Vector3(-1f, -1f, -1f));
    Assert.That(negCorners[0], Is.EqualTo(new Vector3(-0.5f, -0.5f, -0.5f)));
    Assert.That(negCorners[7], Is.EqualTo(new Vector3(0.5f, 0.5f, 0.5f)));
  }
}
