using NUnit.Framework;
using ValheimVehicles.Patches;

namespace ValheimVehicles.Tests;

[TestFixture]
public class GamePausePatchTests
{
  [Test]
  public void TryResolvePauseTimeScale_ReturnsFalseWhenNeitherOnVehicleNorHarnessed()
  {
    var overridden = GamePause_Patch.TryResolvePauseTimeScale(
      patchEnabled: true,
      isOnVehicle: false,
      isHarnessed: false,
      isGamePaused: true,
      hasPeerConnections: true,
      preventSinglePlayerPause: true,
      defaultTimeScale: 0.75f,
      out var resolved);

    Assert.That(overridden, Is.False);
    Assert.That(resolved, Is.EqualTo(0.75f));
  }

  [Test]
  public void TryResolvePauseTimeScale_ReturnsFalseWhenPatchDisabled()
  {
    var overridden = GamePause_Patch.TryResolvePauseTimeScale(
      patchEnabled: false,
      isOnVehicle: true,
      isHarnessed: false,
      isGamePaused: true,
      hasPeerConnections: true,
      preventSinglePlayerPause: true,
      defaultTimeScale: 0.75f,
      out var resolved);

    Assert.That(overridden, Is.False);
    Assert.That(resolved, Is.EqualTo(0.75f));
  }

  [TestCase(true, false, true, false, true, 1f, 1f)]
  [TestCase(false, true, true, false, true, 1f, 1f)]
  [TestCase(false, true, true, true, false, 1f, 1f)]
  [TestCase(true, false, true, false, false, 1f, 0f)]
  [TestCase(true, false, false, false, true, 0.5f, 1f)]
  [TestCase(false, true, false, false, false, 0.5f, 0.5f)]
  public void TryResolvePauseTimeScale_AppliesExpectedTimeScaleForOnboardAndHarnessedPlayers(
    bool isOnVehicle,
    bool isHarnessed,
    bool isGamePaused,
    bool hasPeerConnections,
    bool preventSinglePlayerPause,
    float defaultTimeScale,
    float expectedTimeScale)
  {
    var overridden = GamePause_Patch.TryResolvePauseTimeScale(
      true,
      isOnVehicle,
      isHarnessed,
      isGamePaused,
      hasPeerConnections,
      preventSinglePlayerPause,
      defaultTimeScale,
      out var resolved);

    Assert.That(overridden, Is.True);
    Assert.That(resolved, Is.EqualTo(expectedTimeScale).Within(0.001f));
  }
}
