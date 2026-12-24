using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Controllers;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
public class VehicleScrapControllerTests
{
  private UnityTestHarness _harness = null!;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
  }

  [TearDown]
  public void TearDown()
  {
    _harness.Dispose();
  }

  [Test]
  public void GetTransformDepth_ReturnsZeroForNullOrRoot_AndCountsAncestors()
  {
    Assert.That(VehicleScrapController.GetTransformDepth(null), Is.EqualTo(0));

    var root = new GameObject("Root");
    var child = new GameObject("Child");
    var grandChild = new GameObject("GrandChild");
    child.transform.SetParent(root.transform);
    grandChild.transform.SetParent(child.transform);

    Assert.That(VehicleScrapController.GetTransformDepth(root.transform), Is.EqualTo(1));
    Assert.That(VehicleScrapController.GetTransformDepth(child.transform), Is.EqualTo(2));
    Assert.That(VehicleScrapController.GetTransformDepth(grandChild.transform), Is.EqualTo(3));
  }
}
