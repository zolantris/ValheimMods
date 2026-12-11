using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class BuildAndCultivatableTests
{
  [Test]
  public void ComputeUvParams_WhenUnparented_UsesWorldPositionAndWorldYaw()
  {
    var uv = CultivatableCore.ComputeUvParams(
      hasParent: false,
      worldPosition: new Vector3(16f, 5f, -24f),
      localPosition: new Vector3(99f, 99f, 99f),
      worldYawDegrees: 90f,
      localYawDegrees: 180f,
      localScale: new Vector3(4f, 1f, 8f),
      textureScale: 8f);

    Assert.That(uv.Offset.x, Is.EqualTo(-2f).Within(1e-5f));
    Assert.That(uv.Offset.y, Is.EqualTo(3f).Within(1e-5f));
    Assert.That(uv.Scale.x, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(uv.Scale.y, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(uv.Rotation, Is.EqualTo(-0.25f).Within(1e-5f));
  }

  [Test]
  public void ComputeUvParams_WhenParented_UsesLocalPositionAndLocalYaw()
  {
    var uv = CultivatableCore.ComputeUvParams(
      hasParent: true,
      worldPosition: new Vector3(100f, 0f, 200f),
      localPosition: new Vector3(-4f, 2f, 12f),
      worldYawDegrees: 45f,
      localYawDegrees: -180f,
      localScale: new Vector3(2f, 3f, 6f),
      textureScale: 4f);

    Assert.That(uv.Offset.x, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(uv.Offset.y, Is.EqualTo(-3f).Within(1e-5f));
    Assert.That(uv.Scale.x, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(uv.Scale.y, Is.EqualTo(1.5f).Within(1e-5f));
    Assert.That(uv.Rotation, Is.EqualTo(0.5f).Within(1e-5f));
  }

  [TestCase(0f)]
  [TestCase(-4f)]
  [TestCase(float.NaN)]
  [TestCase(float.PositiveInfinity)]
  [TestCase(float.NegativeInfinity)]
  public void ComputeUvParams_WithInvalidTextureScale_FallsBackToDefaultTextureScale(float invalidScale)
  {
    var uv = CultivatableCore.ComputeUvParams(
      hasParent: false,
      worldPosition: new Vector3(8f, 0f, 16f),
      localPosition: Vector3.zero,
      worldYawDegrees: 360f,
      localYawDegrees: 0f,
      localScale: new Vector3(8f, 1f, 16f),
      textureScale: invalidScale);

    Assert.That(uv.Offset.x, Is.EqualTo(-1f).Within(1e-5f));
    Assert.That(uv.Offset.y, Is.EqualTo(-2f).Within(1e-5f));
    Assert.That(uv.Scale.x, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(uv.Scale.y, Is.EqualTo(2f).Within(1e-5f));
    Assert.That(uv.Rotation, Is.EqualTo(-1f).Within(1e-5f));
  }

  [Test]
  public void AddChild_ValidParentAndChildren_TracksChildrenAndRejectsDuplicates()
  {
    var core = new CultivatableCore();

    Assert.That(core.ParentCount, Is.EqualTo(0));
    Assert.That(core.AddChild(10, 101), Is.True);
    Assert.That(core.AddChild(10, 102), Is.True);
    Assert.That(core.AddChild(10, 101), Is.False, "Duplicate child should be rejected");
    Assert.That(core.ParentCount, Is.EqualTo(1));

    Assert.That(core.TryGetChildren(10, out var children), Is.True);
    Assert.That(children, Is.EqualTo(new[] { 101, 102 }));
  }

  [Test]
  public void AddChild_InvalidIds_ReturnsFalseAndDoesNotRegisterParent()
  {
    var core = new CultivatableCore();

    Assert.That(core.AddChild(0, 101), Is.False);
    Assert.That(core.AddChild(10, 0), Is.False);
    Assert.That(core.AddChild(10, 10), Is.False, "Self-parenting should be rejected");
    Assert.That(core.ParentCount, Is.EqualTo(0));
  }

  [Test]
  public void TryGetChildren_WhenParentMissing_ReturnsFalseAndEmptyList()
  {
    var core = new CultivatableCore();

    Assert.That(core.TryGetChildren(999, out var children), Is.False);
    Assert.That(children, Is.Empty);
  }

  [Test]
  public void TakeChildren_RemovesParentAndReturnsChildren()
  {
    var core = new CultivatableCore();
    core.AddChild(20, 201);
    core.AddChild(20, 202);

    var taken = core.TakeChildren(20);
    Assert.That(taken, Is.Not.Null);
    Assert.That(taken, Is.EqualTo(new[] { 201, 202 }));
    Assert.That(core.ParentCount, Is.EqualTo(0));
    Assert.That(core.TakeChildren(20), Is.Null);
  }

  [Test]
  public void RemoveParent_AndClear_UpdateRegistryState()
  {
    var core = new CultivatableCore();
    core.AddChild(1, 11);
    core.AddChild(2, 22);

    Assert.That(core.RemoveParent(1), Is.True);
    Assert.That(core.RemoveParent(1), Is.False);
    Assert.That(core.ParentCount, Is.EqualTo(1));

    core.Clear();
    Assert.That(core.ParentCount, Is.EqualTo(0));
  }
}
