using NUnit.Framework;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleSpawnPositionCoreTests
{
  [Test]
  public void TryResolveSafeY_RaisesPositionBelowGround()
  {
    var resolved = VehicleSpawnPositionCore.TryResolveSafeY(12f, 20f, 0.25f, out var safeY);

    Assert.That(resolved, Is.True);
    Assert.That(safeY, Is.EqualTo(20.25f).Within(0.0001f));
  }

  [Test]
  public void TryResolveSafeY_PreservesPositionAboveGround()
  {
    var resolved = VehicleSpawnPositionCore.TryResolveSafeY(30f, 20f, 0.25f, out var safeY);

    Assert.That(resolved, Is.True);
    Assert.That(safeY, Is.EqualTo(30f));
  }

  [TestCase(float.NaN, 20f)]
  [TestCase(20f, float.NaN)]
  [TestCase(float.PositiveInfinity, 20f)]
  [TestCase(20f, float.NegativeInfinity)]
  public void TryResolveSafeY_RejectsInvalidHeightInputs(float desiredY, float groundY)
  {
    var resolved = VehicleSpawnPositionCore.TryResolveSafeY(desiredY, groundY, 0.25f, out _);

    Assert.That(resolved, Is.False);
  }

  [TestCase(-0.25f)]
  [TestCase(float.NaN)]
  public void TryResolveSafeY_RejectsInvalidClearance(float clearance)
  {
    var resolved = VehicleSpawnPositionCore.TryResolveSafeY(20f, 10f, clearance, out _);

    Assert.That(resolved, Is.False);
  }
}
