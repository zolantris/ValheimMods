using NUnit.Framework;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailPylonShaftMathTests
{
  [Test]
  public void ComputeExtensionShaftCount_ReturnsZero_WhenOnOrBelowGround()
  {
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30f, 30f, 4f), Is.EqualTo(0));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30f, 32f, 4f), Is.EqualTo(0));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30.2f, 30f, 4f, minDepthThreshold: 0.25f), Is.EqualTo(0));
  }

  [Test]
  public void ComputeExtensionShaftCount_ComputesCeilingSegmentsForOceanDepth()
  {
    // Shallow water: 2m depth with 4m shaft -> 1 segment
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30.5f, 28.5f, 4f), Is.EqualTo(1));
    // Exact multiple: 12m depth with 4m shaft -> 3 segments
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30f, 18f, 4f), Is.EqualTo(3));
    // Deep ocean: 25m depth with 4m shaft -> 7 segments
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30.5f, 5.5f, 4f), Is.EqualTo(7));
  }

  [Test]
  public void ComputeExtensionShaftCount_ClampsToMaxSegmentsAndHandlesInvalidInputs()
  {
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(1000f, 0f, 4f, maxSegments: 64), Is.EqualTo(64));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(float.NaN, 0f, 4f), Is.EqualTo(0));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30f, float.NegativeInfinity, 4f), Is.EqualTo(0));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30f, 10f, 0f), Is.EqualTo(0));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30f, 10f, -4f), Is.EqualTo(0));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30f, 10f, 4f, maxSegments: 0), Is.EqualTo(0));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftCount(30.5f, 30f, 4f, minDepthThreshold: float.NaN), Is.EqualTo(1));
  }

  [Test]
  public void ComputeExtensionShaftLocalY_StacksDownwardContinuously()
  {
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftLocalY(0, 0f, 4f), Is.EqualTo(-2f).Within(0.001f));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftLocalY(1, 0f, 4f), Is.EqualTo(-6f).Within(0.001f));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftLocalY(2, 0f, 4f), Is.EqualTo(-10f).Within(0.001f));
  }

  [Test]
  public void ComputeExtensionShaftLocalY_ReturnsZeroForInvalidInputs()
  {
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftLocalY(-1, 0f, 4f), Is.EqualTo(0f));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftLocalY(0, float.NaN, 4f), Is.EqualTo(0f));
    Assert.That(RailPylonShaftMath.ComputeExtensionShaftLocalY(0, 0f, 0f), Is.EqualTo(0f));
  }
}
