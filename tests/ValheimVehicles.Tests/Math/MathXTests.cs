using System;
using NUnit.Framework;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Modules;

namespace ValheimVehicles.Tests.MathHelpers;

[TestFixture]
public class MathXTests
{
  [Test]
  public void MinParams_ReturnsSmallestValue()
  {
    Assert.That(MathX.Min(5f, 2f, 9f, -3f, 4f), Is.EqualTo(-3f));
    Assert.That(MathX.Min(42f), Is.EqualTo(42f));
  }

  [Test]
  public void MinParams_ThrowsOnNullOrEmpty()
  {
    Assert.Throws<ArgumentException>(() => MathX.Min(null!));
    Assert.Throws<ArgumentException>(() => MathX.Min(Array.Empty<float>()));
  }

  [Test]
  public void Clamp_IntAndFloat_RespectsBounds()
  {
    Assert.That(MathX.Clamp(-5, 0, 10), Is.EqualTo(0));
    Assert.That(MathX.Clamp(5, 0, 10), Is.EqualTo(5));
    Assert.That(MathX.Clamp(25, 0, 10), Is.EqualTo(10));

    Assert.That(MathX.Clamp(-1.5f, 0f, 1f), Is.EqualTo(0f));
    Assert.That(MathX.Clamp(0.5f, 0f, 1f), Is.EqualTo(0.5f));
    Assert.That(MathX.Clamp(2.5f, 0f, 1f), Is.EqualTo(1f));
  }

  [Test]
  public void Abs_And_Round_ReturnExpectedValues()
  {
    Assert.That(MathX.Abs(-7.5f), Is.EqualTo(7.5f));
    Assert.That(MathX.Abs(0f), Is.EqualTo(0f));
    Assert.That(MathX.Abs(3.25f), Is.EqualTo(3.25f));

    Assert.That(MathX.Round(2.4f), Is.EqualTo(2f));
    Assert.That(MathX.Round(2.6f), Is.EqualTo(3f));
    Assert.That(MathX.Round(-2.6f), Is.EqualTo(-3f));
  }

  [Test]
  public void MathUtils_RoundAndFormatTwoDecimals_ReturnsExpectedStrings()
  {
    Assert.That(MathUtils.RoundToHundredth(1.234f), Is.EqualTo(1.23f).Within(0.0001f));
    Assert.That(MathUtils.RoundToHundredth(1.236f), Is.EqualTo(1.24f).Within(0.0001f));

    Assert.That(MathUtils.FormatFloatTwoDecimals(3.1f), Is.EqualTo(3.10f.ToString("F2")));
    Assert.That(MathUtils.FormatFloatTwoDecimals(3.146f), Is.EqualTo(3.15f.ToString("F2")));
    Assert.That(MathUtils.FormatDoubleTwoDecimals(2.71828), Is.EqualTo(2.72.ToString("F2")));
  }
}
