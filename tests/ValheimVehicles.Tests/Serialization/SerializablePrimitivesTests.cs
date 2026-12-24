using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Serialization;

[TestFixture]
public class SerializablePrimitivesTests
{
  [Test]
  public void SerializableVector2_RoundTripsFromComponentsAndVector()
  {
    var fromComponents = new SerializableVector2(1.5f, -2.25f);
    Assert.That(fromComponents.ToVector2(), Is.EqualTo(new Vector2(1.5f, -2.25f)));

    var fromVec = new SerializableVector2(new Vector2(3f, 4f));
    Assert.That(fromVec.ToVector2(), Is.EqualTo(new Vector2(3f, 4f)));
  }

  [Test]
  public void SerializableVector3_RoundTripsFromComponentsAndVector()
  {
    var fromComponents = new SerializableVector3(1f, 2f, 3f);
    Assert.That(fromComponents.ToVector3(), Is.EqualTo(new Vector3(1f, 2f, 3f)));

    var fromVec = new SerializableVector3(new Vector3(-1f, 0.5f, 9f));
    Assert.That(fromVec.ToVector3(), Is.EqualTo(new Vector3(-1f, 0.5f, 9f)));
  }

  [Test]
  public void SerializableQuaternion_RoundTripsFromComponentsAndQuaternion()
  {
    var fromComponents = new SerializableQuaternion(0.1f, 0.2f, 0.3f, 0.9f);
    Assert.That(fromComponents.ToQuaternion(), Is.EqualTo(new Quaternion(0.1f, 0.2f, 0.3f, 0.9f)));

    var q = new Quaternion(0.5f, 0.5f, 0.5f, 0.5f);
    var fromQuat = new SerializableQuaternion(q);
    Assert.That(fromQuat.ToQuaternion(), Is.EqualTo(q));
  }

  [Test]
  public void SerializableColor_RoundTripsFromComponentsAndColor()
  {
    var fromComponents = new SerializableColor(0.25f, 0.5f, 0.75f, 1f);
    Assert.That(fromComponents.ToColor(), Is.EqualTo(new Color(0.25f, 0.5f, 0.75f, 1f)));

    var fromColor = new SerializableColor(Color.cyan);
    Assert.That(fromColor.ToColor(), Is.EqualTo(Color.cyan));
  }

  [Test]
  public void StoredSailData_And_StoredSwivelCustomConfig_StoreDefaultsAndValues()
  {
    var sail = new StoredSailData
    {
      LockedSides = 2,
      LockedCorners = 4,
      MaterialVariant = 1,
      MainHash = 123,
      MainScale = new SerializableVector2(1f, 2f),
      MainOffset = new SerializableVector2(0.1f, 0.2f),
      MainColor = new SerializableColor(Color.white),
      PatternHash = 456,
      PatternScale = new SerializableVector2(2f, 2f),
      PatternOffset = new SerializableVector2(0f, 0f),
      PatternColor = new SerializableColor(Color.red),
      PatternRotation = 45f,
      LogoHash = 789,
      LogoScale = new SerializableVector2(1f, 1f),
      LogoOffset = new SerializableVector2(0.5f, 0.5f),
      LogoColor = new SerializableColor(Color.blue),
      LogoRotation = 90f,
      SailFlags = 7
    };
    sail.SailCorners.Add(new SerializableVector3(1f, 2f, 3f));

    Assert.That(sail.SailCorners, Has.Count.EqualTo(1));
    Assert.That(sail.LockedSides, Is.EqualTo(2));
    Assert.That(sail.SailFlags, Is.EqualTo(7));

    var swivel = new StoredSwivelCustomConfig();
    Assert.That(swivel.Mode, Is.EqualTo(SwivelCustomConfig.DefaultMode));
    Assert.That(swivel.HingeAxes, Is.EqualTo(SwivelCustomConfig.DefaultHingeAxes));
    Assert.That(swivel.MaxEuler.ToVector3(), Is.EqualTo(SwivelCustomConfig.DefaultMaxEuler));
    Assert.That(swivel.InterpolationSpeed, Is.EqualTo(10f));

    swivel.MaxEuler = new SerializableVector3(0f, 90f, 0f);
    swivel.MovementOffset = new SerializableVector3(1f, 0f, -1f);
    swivel.Mode = SwivelMode.Move;
    swivel.InterpolationSpeed = 5f;
    swivel.HingeAxes = default;

    Assert.That(swivel.MaxEuler.ToVector3(), Is.EqualTo(new Vector3(0f, 90f, 0f)));
    Assert.That(swivel.MovementOffset.ToVector3(), Is.EqualTo(new Vector3(1f, 0f, -1f)));
    Assert.That(swivel.Mode, Is.EqualTo(SwivelMode.Move));
    Assert.That(swivel.InterpolationSpeed, Is.EqualTo(5f));
  }
}
