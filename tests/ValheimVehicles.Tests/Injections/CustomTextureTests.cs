using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Injections;

namespace ValheimVehicles.Tests.Injections;

[TestFixture]
public class CustomTextureTests
{
  [SetUp]
  public void SetUp()
  {
    CustomTextureGroup.ClearGroups();
  }

  [TearDown]
  public void TearDown()
  {
    CustomTextureGroup.ClearGroups();
  }

  [Test]
  public void Defaults_AreNullTexturesAndZeroIndex()
  {
    var customTexture = new CustomTexture();

    Assert.That(customTexture.Texture, Is.Null);
    Assert.That(customTexture.Normal, Is.Null);
    Assert.That(customTexture.Index, Is.EqualTo(0));
  }

  [Test]
  public void Properties_RoundTripAssignedValues()
  {
    var mainTexture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
    var normalTexture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));

    var customTexture = new CustomTexture
    {
      Texture = mainTexture,
      Normal = normalTexture,
      Index = 42
    };

    Assert.That(ReferenceEquals(customTexture.Texture, mainTexture), Is.True);
    Assert.That(ReferenceEquals(customTexture.Normal, normalTexture), Is.True);
    Assert.That(customTexture.Index, Is.EqualTo(42));

    customTexture.Texture = null!;
    customTexture.Normal = null!;
    customTexture.Index = -1;

    Assert.That(customTexture.Texture, Is.Null);
    Assert.That(customTexture.Normal, Is.Null);
    Assert.That(customTexture.Index, Is.EqualTo(-1));
  }

  [Test]
  public void Index_IsAssignedSequentiallyByCustomTextureGroup()
  {
    var group = CustomTextureGroup.GetOrCreate("CustomTextureTests");
    var first = new CustomTexture();
    var second = new CustomTexture();

    Assert.That(group.AddTexture("first", first), Is.True);
    Assert.That(group.AddTexture("second", second), Is.True);

    Assert.That(first.Index, Is.EqualTo(0));
    Assert.That(second.Index, Is.EqualTo(1));
  }
}
