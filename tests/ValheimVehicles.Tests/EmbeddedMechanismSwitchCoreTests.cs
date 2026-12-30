using NUnit.Framework;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests;

[TestFixture]
public class EmbeddedMechanismSwitchCoreTests
{
  [TestCase(true, false, true)]
  [TestCase(true, true, false)]
  [TestCase(false, false, false)]
  [TestCase(false, true, false)]
  public void ShouldAnimatePull_OnlyAnimatesWhenHandledAndNotHold(
    bool interactionHandled,
    bool hold,
    bool expected)
  {
    Assert.That(
      EmbeddedMechanismSwitchCore.ShouldAnimatePull(interactionHandled, hold),
      Is.EqualTo(expected));
  }

  [Test]
  public void ResolveHoverText_PrefersHandlerText_AndFallsBackSafely()
  {
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveHoverText("Station\n[E] Open", "Fallback"),
      Is.EqualTo("Station\n[E] Open"));
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveHoverText(string.Empty, "Fallback"),
      Is.EqualTo("Fallback"));
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveHoverText(null, "Fallback"),
      Is.EqualTo("Fallback"));
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveHoverText(null, null),
      Is.EqualTo(string.Empty));
  }

  [Test]
  public void ResolveHoverName_PrefersHandlerName_AndFallsBackSafely()
  {
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveHoverName("North Station", "Fallback"),
      Is.EqualTo("North Station"));
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveHoverName(string.Empty, "Fallback"),
      Is.EqualTo("Fallback"));
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveHoverName(null, "Fallback"),
      Is.EqualTo("Fallback"));
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveHoverName(null, null),
      Is.EqualTo(string.Empty));
  }

  [Test]
  public void ResolveSwitchChildName_DefaultsToMechanismSwitch_AndTrimsCustomName()
  {
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveSwitchChildName(null),
      Is.EqualTo(EmbeddedMechanismSwitchCore.DefaultSwitchChildName));
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveSwitchChildName("   "),
      Is.EqualTo("mechanism_switch"));
    Assert.That(
      EmbeddedMechanismSwitchCore.ResolveSwitchChildName("  custom_switch  "),
      Is.EqualTo("custom_switch"));
  }

  [Test]
  public void SpriteNames_VehicleStationUsesRailStationIcon_AndKeepsMapIconSeparate()
  {
    Assert.That(SpriteNames.VehicleStation, Is.EqualTo("vehicle_station"));
    Assert.That(SpriteNames.VehicleStationMapIcon, Is.EqualTo("commute"));
    Assert.That(SpriteNames.RecallBeaconMapIcon, Is.EqualTo("recall-beacon-map-icon"));
  }

  [Test]
  public void SpriteNames_HelpersReturnExpectedAssetNames()
  {
    Assert.That(SpriteNames.GetRamBladeName("top"), Is.EqualTo("ram_blade_top"));
    Assert.That(SpriteNames.GetRamStakeName("wood", 1), Is.EqualTo("ram_stake_wood_1x2"));
    Assert.That(SpriteNames.GetRamStakeName("iron", 2), Is.EqualTo("ram_stake_iron_2x4"));
    Assert.That(
      SpriteNames.GetCustomMastName(PrefabNames.MastLevels.TWO),
      Is.EqualTo(PrefabNames.GetMastByLevelFromAssetBundle(PrefabNames.MastLevels.TWO)));
  }
}