using NUnit.Framework;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class WaterZoneEditModeCoreTests
{
  [TestCase(0, WaterZoneMode.HideWater)]
  [TestCase(1, WaterZoneMode.WaterZoneOnly)]
  [TestCase(-1, WaterZoneMode.HideWater)]
  [TestCase(99, WaterZoneMode.HideWater)]
  public void NormalizeMode_ClampsUnknownValuesToHideWater(int rawValue, WaterZoneMode expected)
  {
    Assert.That(WaterZoneEditModeCore.NormalizeMode(rawValue), Is.EqualTo(expected));
  }

  [TestCase(WaterZoneMode.HideWater, WaterZoneMode.WaterZoneOnly)]
  [TestCase(WaterZoneMode.WaterZoneOnly, WaterZoneMode.HideWater)]
  public void ToggleMode_SwapsBetweenBothModes(WaterZoneMode current, WaterZoneMode expected)
  {
    Assert.That(WaterZoneEditModeCore.ToggleMode(current), Is.EqualTo(expected));
  }

  [Test]
  public void GetModeLabelAndDescription_ReturnDistinctNonEmptyTextForBothModes()
  {
    var hideLabel = WaterZoneEditModeCore.GetModeLabel(WaterZoneMode.HideWater);
    var zoneLabel = WaterZoneEditModeCore.GetModeLabel(WaterZoneMode.WaterZoneOnly);
    var hideDesc = WaterZoneEditModeCore.GetModeDescription(WaterZoneMode.HideWater);
    var zoneDesc = WaterZoneEditModeCore.GetModeDescription(WaterZoneMode.WaterZoneOnly);

    Assert.That(hideLabel, Is.EqualTo(WaterZoneEditModeCore.HideWaterLabel));
    Assert.That(zoneLabel, Is.EqualTo(WaterZoneEditModeCore.WaterZoneOnlyLabel));
    Assert.That(hideDesc, Is.EqualTo(WaterZoneEditModeCore.HideWaterDescription));
    Assert.That(zoneDesc, Is.EqualTo(WaterZoneEditModeCore.WaterZoneOnlyDescription));
    Assert.That(hideLabel, Is.Not.EqualTo(zoneLabel));
    Assert.That(hideDesc, Is.Not.EqualTo(zoneDesc));
  }

  [TestCase(WaterZoneMode.HideWater, false, true)]
  [TestCase(WaterZoneMode.HideWater, true, true)]
  [TestCase(WaterZoneMode.WaterZoneOnly, false, false)]
  [TestCase(WaterZoneMode.WaterZoneOnly, true, true)]
  public void ShouldRenderWaterMaskMesh_MatchesModeAndEditMode(
    WaterZoneMode mode,
    bool isEditMode,
    bool expectedRender)
  {
    Assert.That(
      WaterZoneEditModeCore.ShouldRenderWaterMaskMesh(mode, isEditMode),
      Is.EqualTo(expectedRender));
  }

  [TestCase(false, false, false)]
  [TestCase(true, false, true)]
  [TestCase(false, true, true)]
  [TestCase(true, true, true)]
  public void ResolveEffectiveEditMode_PreservesManualEditMode(
    bool isManual,
    bool isHammerAuto,
    bool expected)
  {
    Assert.That(
      WaterZoneEditModeCore.ResolveEffectiveEditMode(isManual, isHammerAuto),
      Is.EqualTo(expected));
  }

  [Test]
  public void ShouldBypassBuildModeRestriction_AllowsUtilityTogglesAndBlocksRegularPieces()
  {
    Assert.That(WaterZoneEditModeCore.ShouldBypassBuildModeRestriction(null), Is.False);
    Assert.That(WaterZoneEditModeCore.ShouldBypassBuildModeRestriction(string.Empty), Is.False);
    Assert.That(WaterZoneEditModeCore.ShouldBypassBuildModeRestriction("wood_floor"), Is.False);
    Assert.That(WaterZoneEditModeCore.ShouldBypassBuildModeRestriction($"{PrefabNames.BuildModeToggle}(Clone)"), Is.True);
    Assert.That(WaterZoneEditModeCore.ShouldBypassBuildModeRestriction($"{PrefabNames.CustomWaterFloatation}(Clone)"), Is.True);
    Assert.That(WaterZoneEditModeCore.ShouldBypassBuildModeRestriction($"{PrefabNames.WaterMaskEditModeToggle}(Clone)"), Is.True);
  }

  [Test]
  public void FormatToasts_FollowUiPanelStandards()
  {
    Assert.That(
      WaterZoneEditModeCore.FormatSavedToast(WaterZoneMode.HideWater, isDebugBuild: false),
      Is.EqualTo("Saved"));
    Assert.That(
      WaterZoneEditModeCore.FormatSavedToast(WaterZoneMode.WaterZoneOnly, isDebugBuild: true),
      Is.EqualTo("Saved (mode=WaterZoneOnly)"));
    Assert.That(
      WaterZoneEditModeCore.FormatErrorToast("  Water mask missing  "),
      Is.EqualTo("Error: Water mask missing"));
    Assert.That(
      WaterZoneEditModeCore.FormatErrorToast("   "),
      Is.EqualTo("Error: Unknown error"));
  }

  [Test]
  public void IsVehicleHammerItem_MatchesLocalizedSharedNameAndPrefabName()
  {
    Assert.That(WaterZoneEditModeCore.IsVehicleHammerItem(null, null), Is.False);
    Assert.That(WaterZoneEditModeCore.IsVehicleHammerItem("$item_hammer", "Hammer"), Is.False);
    Assert.That(WaterZoneEditModeCore.IsVehicleHammerItem("$valheim_vehicles_hammer_name", null), Is.True);
    Assert.That(WaterZoneEditModeCore.IsVehicleHammerItem(PrefabNames.VehicleHammer, null), Is.True);
    Assert.That(WaterZoneEditModeCore.IsVehicleHammerItem("$other", PrefabNames.VehicleHammer), Is.True);
  }

  [Test]
  public void FormatWaterMeshHoverPrompt_CoversEmptyPartialReadyAndReplaceStates()
  {
    var zeroPrompt = WaterZoneEditModeCore.FormatWaterMeshHoverPrompt(0, 8, "[E]", isTargetingExistingMask: false);
    Assert.That(zeroPrompt, Does.Contain("Water Mask Creator (0/8)"));
    Assert.That(zeroPrompt, Does.Contain("Place 8 points"));

    var partialPrompt = WaterZoneEditModeCore.FormatWaterMeshHoverPrompt(7, 8, "[E]", isTargetingExistingMask: false);
    Assert.That(partialPrompt, Does.Contain("Water Mask Creator (7/8)"));
    Assert.That(partialPrompt, Does.Contain("Place 1 more point"));
    Assert.That(partialPrompt, Does.Contain("Delete all points"));

    var readyPrompt = WaterZoneEditModeCore.FormatWaterMeshHoverPrompt(8, 8, "", isTargetingExistingMask: false);
    Assert.That(readyPrompt, Does.Contain("Water Mask Creator (8/8) - Ready"));
    Assert.That(readyPrompt, Does.Contain("[E] Create water mask"));
    Assert.That(readyPrompt, Does.Contain("Delete all points"));

    var replacePrompt = WaterZoneEditModeCore.FormatWaterMeshHoverPrompt(12, 8, "[E]", isTargetingExistingMask: true);
    Assert.That(replacePrompt, Does.Contain("Water Mask Creator (12/8) - Ready"));
    Assert.That(replacePrompt, Does.Contain("[E] Replace looked-at water mask"));
  }

  [Test]
  public void IsPointWithinZoneTolerance_DetectsInsideBoundaryAndOutside()
  {
    var point = new UnityEngine.Vector3(10f, 2f, -5f);
    Assert.That(WaterZoneEditModeCore.IsPointWithinZoneTolerance(point, point, 0.6f), Is.True);
    Assert.That(
      WaterZoneEditModeCore.IsPointWithinZoneTolerance(point, point + new UnityEngine.Vector3(0.5f, 0f, 0f), 0.6f),
      Is.True);
    Assert.That(
      WaterZoneEditModeCore.IsPointWithinZoneTolerance(point, point + new UnityEngine.Vector3(1.0f, 0f, 0f), 0.6f),
      Is.False);
    Assert.That(
      WaterZoneEditModeCore.IsPointWithinZoneTolerance(point, point + new UnityEngine.Vector3(0.1f, 0f, 0f), -1f),
      Is.False);
  }
}
