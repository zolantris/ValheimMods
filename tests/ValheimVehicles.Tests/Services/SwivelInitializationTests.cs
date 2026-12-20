using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class SwivelInitializationTests
{
  [TestCase(0f)]
  [TestCase(-10f)]
  [TestCase(float.NaN)]
  [TestCase(float.PositiveInfinity)]
  [TestCase(float.NegativeInfinity)]
  public void NormalizeInterpolationSpeed_MissingOrInvalidValueUsesDefault(float speed)
  {
    Assert.That(
      SwivelInterpolationCore.Normalize(speed),
      Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
  }

  [TestCase(0.25f, 1f)]
  [TestCase(25f, 25f)]
  [TestCase(150f, 100f)]
  public void NormalizeInterpolationSpeed_ValidValuesAreClamped(float speed, float expected)
  {
    Assert.That(SwivelInterpolationCore.Normalize(speed), Is.EqualTo(expected));
  }

  [Test]
  public void SwivelConfig_AppliesDefaultInterpolationToInitializedComponent()
  {
    var target = new TestSwivelConfig();
    var config = new SwivelCustomConfig
    {
      InterpolationSpeed = 0f,
      Mode = SwivelMode.Rotate,
      HingeAxes = HingeAxis.Y,
      MaxEuler = new Vector3(1f, 2f, 3f)
    };

    config.ApplyTo(target);

    Assert.Multiple(() =>
    {
      Assert.That(target.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
      Assert.That(target.Mode, Is.EqualTo(SwivelMode.Rotate));
      Assert.That(target.HingeAxes, Is.EqualTo(HingeAxis.Y));
      Assert.That(target.MaxEuler, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    });
  }

  [Test]
  public void SwivelConfig_LoadsInvalidComponentInterpolationAsDefault()
  {
    var config = new SwivelCustomConfig();

    config.ApplyFrom(new TestSwivelConfig { InterpolationSpeed = float.NaN });

    Assert.That(config.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
  }

  private sealed class TestSwivelConfig : ISwivelConfig
  {
    public SwivelMode Mode { get; set; }
    public float InterpolationSpeed { get; set; }
    public float MinTrackingRange { get; set; }
    public float MaxTrackingRange { get; set; }
    public HingeAxis HingeAxes { get; set; }
    public Vector3 MaxEuler { get; set; }
    public Vector3 MovementOffset { get; set; }
    public MotionState MotionState { get; set; }
  }
}
