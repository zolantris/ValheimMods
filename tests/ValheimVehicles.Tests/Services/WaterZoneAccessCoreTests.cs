using NUnit.Framework;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class WaterZoneAccessCoreTests
{
  [TestCase(false, false)]
  [TestCase(true, false)]
  [TestCase(false, true)]
  [TestCase(true, true)]
  public void ResolveDepthMode_Disabled_AlwaysReturnsDisabled(
    bool isOnVehicle, bool isInWaterZone)
  {
    var result = WaterZoneAccessCore.ResolveDepthMode(
      WaterConfig.UnderwaterAccessModeType.Disabled,
      isOnVehicle,
      isInWaterZone);

    Assert.That(result, Is.EqualTo(WaterDepthResolution.Disabled));
  }

  [TestCase(false, false)]
  [TestCase(true, false)]
  [TestCase(false, true)]
  [TestCase(true, true)]
  public void ResolveDepthMode_Everywhere_AlwaysReturnsWaterFreeEverywhere(
    bool isOnVehicle, bool isInWaterZone)
  {
    var result = WaterZoneAccessCore.ResolveDepthMode(
      WaterConfig.UnderwaterAccessModeType.Everywhere,
      isOnVehicle,
      isInWaterZone);

    Assert.That(result, Is.EqualTo(WaterDepthResolution.WaterFreeEverywhere));
  }

  [Test]
  public void ResolveDepthMode_DebugWaterZoneOnly_InZoneReturnsWaterFreeEverywhere()
  {
    var result = WaterZoneAccessCore.ResolveDepthMode(
      WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly,
      isOnVehicle: false,
      isInWaterZone: true);

    Assert.That(result, Is.EqualTo(WaterDepthResolution.WaterFreeEverywhere));
  }

  [Test]
  public void ResolveDepthMode_DebugWaterZoneOnly_OutsideZoneReturnsDisabled()
  {
    var result = WaterZoneAccessCore.ResolveDepthMode(
      WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly,
      isOnVehicle: true,
      isInWaterZone: false);

    Assert.That(result, Is.EqualTo(WaterDepthResolution.Disabled));
  }

  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOnly)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask)]
  public void ResolveDepthMode_OnboardModes_InWaterZoneBehavesLikeEverywhere(
    WaterConfig.UnderwaterAccessModeType mode)
  {
    var offVehicleResult = WaterZoneAccessCore.ResolveDepthMode(
      mode, isOnVehicle: false, isInWaterZone: true);
    var onVehicleResult = WaterZoneAccessCore.ResolveDepthMode(
      mode, isOnVehicle: true, isInWaterZone: true);

    Assert.That(offVehicleResult, Is.EqualTo(WaterDepthResolution.WaterFreeEverywhere));
    Assert.That(onVehicleResult, Is.EqualTo(WaterDepthResolution.WaterFreeEverywhere));
  }

  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOnly)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask)]
  public void ResolveDepthMode_OnboardModes_OnVehicleOutsideWaterZoneUsesVehicleBounds(
    WaterConfig.UnderwaterAccessModeType mode)
  {
    var result = WaterZoneAccessCore.ResolveDepthMode(
      mode, isOnVehicle: true, isInWaterZone: false);

    Assert.That(result, Is.EqualTo(WaterDepthResolution.UseVehicleBounds));
  }

  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOnly)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask)]
  public void ResolveDepthMode_OnboardModes_OutsideBothUsesVanillaWater(
    WaterConfig.UnderwaterAccessModeType mode)
  {
    var result = WaterZoneAccessCore.ResolveDepthMode(
      mode, isOnVehicle: false, isInWaterZone: false);

    Assert.That(result, Is.EqualTo(WaterDepthResolution.UseVanillaWater));
  }

  [Test]
  public void ResolveDepthMode_UnknownMode_ReturnsDisabled()
  {
    var result = WaterZoneAccessCore.ResolveDepthMode(
      (WaterConfig.UnderwaterAccessModeType)999,
      isOnVehicle: true,
      isInWaterZone: true);

    Assert.That(result, Is.EqualTo(WaterDepthResolution.Disabled));
  }

  [TestCase(WaterConfig.UnderwaterAccessModeType.Disabled, false, false)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.Disabled, true, false)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.Everywhere, false, true)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.Everywhere, true, true)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOnly, false, false)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOnly, true, true)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask, false, false)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask, true, true)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly, false, false)]
  [TestCase(WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly, true, true)]
  public void IsPointWaterDisplaced_RespectsModeAndZoneMembership(
    WaterConfig.UnderwaterAccessModeType mode,
    bool isPointInsideWaterZone,
    bool expected)
  {
    var result = WaterZoneAccessCore.IsPointWaterDisplaced(mode, isPointInsideWaterZone);
    Assert.That(result, Is.EqualTo(expected));
  }

  [Test]
  public void IsPointWaterDisplaced_UnknownMode_ReturnsFalse()
  {
    var result = WaterZoneAccessCore.IsPointWaterDisplaced(
      (WaterConfig.UnderwaterAccessModeType)999,
      isPointInsideWaterZone: true);

    Assert.That(result, Is.False);
  }

  [Test]
  public void ResolveVehicleBoundsLiquidDepth_NormalizesInvalidAndZeroDepth()
  {
    Assert.That(
      WaterZoneAccessCore.ResolveVehicleBoundsLiquidDepth(-1f, 31f),
      Is.EqualTo(0f));
    Assert.That(
      WaterZoneAccessCore.ResolveVehicleBoundsLiquidDepth(0f, 31f),
      Is.EqualTo(0f));
    Assert.That(
      WaterZoneAccessCore.ResolveVehicleBoundsLiquidDepth(float.NaN, 31f),
      Is.EqualTo(31f));
    Assert.That(
      WaterZoneAccessCore.ResolveVehicleBoundsLiquidDepth(12.5f, 31f),
      Is.EqualTo(12.5f));
  }

  [Test]
  public void ShouldEnforceNoInWater_WhenPieceAllowsWater_AlwaysReturnsFalse()
  {
    Assert.That(
      WaterZoneAccessCore.ShouldEnforceNoInWater(
        pieceNoInWater: false,
        WaterConfig.UnderwaterAccessModeType.Disabled,
        isPointInsideWaterZone: false),
      Is.False);
  }

  [Test]
  public void ShouldEnforceNoInWater_WhenPieceForbidsWater_BypassesInsideWaterDisplacedZone()
  {
    Assert.That(
      WaterZoneAccessCore.ShouldEnforceNoInWater(
        pieceNoInWater: true,
        WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask,
        isPointInsideWaterZone: true),
      Is.False);

    Assert.That(
      WaterZoneAccessCore.ShouldEnforceNoInWater(
        pieceNoInWater: true,
        WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask,
        isPointInsideWaterZone: false),
      Is.True);

    Assert.That(
      WaterZoneAccessCore.ShouldEnforceNoInWater(
        pieceNoInWater: true,
        WaterConfig.UnderwaterAccessModeType.Disabled,
        isPointInsideWaterZone: true),
      Is.True);
  }
}
