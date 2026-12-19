using System;
using NUnit.Framework;
using ValheimVehicles.SharedScripts.Modules;

namespace ValheimVehicles.Tests.Shared
{
  [TestFixture]
  public class MathXTests
  {
    [Test]
    public void Abs_ReturnsNonNegativeMagnitude()
    {
      Assert.That(MathX.Abs(-5.25f), Is.EqualTo(5.25f));
      Assert.That(MathX.Abs(0f), Is.EqualTo(0f));
      Assert.That(MathX.Abs(3.5f), Is.EqualTo(3.5f));
    }

    [Test]
    public void ClampFloat_ClampsWithinBounds()
    {
      Assert.That(MathX.Clamp(-2f, 0f, 10f), Is.EqualTo(0f));
      Assert.That(MathX.Clamp(5f, 0f, 10f), Is.EqualTo(5f));
      Assert.That(MathX.Clamp(15f, 0f, 10f), Is.EqualTo(10f));
    }

    [Test]
    public void ClampInt_ClampsWithinBounds()
    {
      Assert.That(MathX.Clamp(-2, 0, 10), Is.EqualTo(0));
      Assert.That(MathX.Clamp(5, 0, 10), Is.EqualTo(5));
      Assert.That(MathX.Clamp(15, 0, 10), Is.EqualTo(10));
    }

    [Test]
    public void MinAndMax_TwoFloats_ReturnsExpected()
    {
      Assert.That(MathX.Min(3f, -1f), Is.EqualTo(-1f));
      Assert.That(MathX.Min(-1f, 3f), Is.EqualTo(-1f));
      Assert.That(MathX.Max(3f, -1f), Is.EqualTo(3f));
      Assert.That(MathX.Max(-1f, 3f), Is.EqualTo(3f));
    }

    [Test]
    public void MinParams_ReturnsSmallestOrThrowsOnEmpty()
    {
      Assert.That(MathX.Min(5f, 2f, 8f, -3f, 1f), Is.EqualTo(-3f));
      Assert.That(MathX.Min(4f), Is.EqualTo(4f));
      Assert.Throws<ArgumentException>(() => MathX.Min());
      Assert.Throws<ArgumentException>(() => MathX.Min(null));
    }

    [Test]
    public void Round_RoundsFloatValues()
    {
      Assert.That(MathX.Round(2.4f), Is.EqualTo(2f));
      Assert.That(MathX.Round(2.6f), Is.EqualTo(3f));
      Assert.That(MathX.Round(-2.6f), Is.EqualTo(-3f));
    }
  }
}
