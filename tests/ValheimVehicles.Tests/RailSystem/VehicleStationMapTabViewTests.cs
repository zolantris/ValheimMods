using NUnit.Framework;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class VehicleStationMapTabViewTests
{
  private string _origShown = null!;
  private string _origHidden = null!;
  private string _origStatusPylons = null!;
  private string _origStatusStations = null!;
  private string _origStatusRailVehicles = null!;
  private string _origOpenInteractiveMap = null!;

  [SetUp]
  public void SetUp()
  {
    _origShown = ModTranslations.StationMap_Shown;
    _origHidden = ModTranslations.StationMap_Hidden;
    _origStatusPylons = ModTranslations.StationMap_StatusPylons;
    _origStatusStations = ModTranslations.StationMap_StatusStations;
    _origStatusRailVehicles = ModTranslations.StationMap_StatusRailVehicles;
    _origOpenInteractiveMap = ModTranslations.StationMap_OpenInteractiveMap;
  }

  [TearDown]
  public void TearDown()
  {
    ModTranslations.StationMap_Shown = _origShown;
    ModTranslations.StationMap_Hidden = _origHidden;
    ModTranslations.StationMap_StatusPylons = _origStatusPylons;
    ModTranslations.StationMap_StatusStations = _origStatusStations;
    ModTranslations.StationMap_StatusRailVehicles = _origStatusRailVehicles;
    ModTranslations.StationMap_OpenInteractiveMap = _origOpenInteractiveMap;
  }

  [Test]
  public void ResolveText_ReturnsFallback_WhenLocalizedIsNullOrWhitespace()
  {
    Assert.That(VehicleStationMapTabView.ResolveText(null, "Fallback"), Is.EqualTo("Fallback"));
    Assert.That(VehicleStationMapTabView.ResolveText("", "Fallback"), Is.EqualTo("Fallback"));
    Assert.That(VehicleStationMapTabView.ResolveText("   ", "Fallback"), Is.EqualTo("Fallback"));
    Assert.That(VehicleStationMapTabView.ResolveText("Localized", "Fallback"), Is.EqualTo("Localized"));
  }

  [Test]
  public void FormatToggleState_UsesModTranslations_AndFallsBackWhenNull()
  {
    ModTranslations.StationMap_Shown = "Visible";
    ModTranslations.StationMap_Hidden = "Masque";

    Assert.That(VehicleStationMapTabView.FormatToggleState(true), Is.EqualTo("Visible"));
    Assert.That(VehicleStationMapTabView.FormatToggleState(false), Is.EqualTo("Masque"));

    ModTranslations.StationMap_Shown = null!;
    ModTranslations.StationMap_Hidden = null!;

    Assert.That(VehicleStationMapTabView.FormatToggleState(true), Is.EqualTo("Shown"));
    Assert.That(VehicleStationMapTabView.FormatToggleState(false), Is.EqualTo("Hidden"));
  }

  [Test]
  public void FormatStatusMessages_UseModTranslations()
  {
    ModTranslations.StationMap_Shown = "An";
    ModTranslations.StationMap_Hidden = "Aus";
    ModTranslations.StationMap_StatusPylons = "Pylone: {0}";
    ModTranslations.StationMap_StatusStations = "Stationen: {0}";
    ModTranslations.StationMap_StatusRailVehicles = "Fahrzeuge: {0}";

    Assert.That(VehicleStationMapTabView.FormatPylonsStatus(true), Is.EqualTo("Pylone: An"));
    Assert.That(VehicleStationMapTabView.FormatStationsStatus(false), Is.EqualTo("Stationen: Aus"));
    Assert.That(VehicleStationMapTabView.FormatRailVehiclesStatus(true), Is.EqualTo("Fahrzeuge: An"));
  }

  [Test]
  public void FormatOpenInteractiveMapLabel_UsesModTranslations()
  {
    ModTranslations.StationMap_OpenInteractiveMap = "Karte oeffnen ({0})";

    Assert.That(
      VehicleStationMapTabView.FormatOpenInteractiveMapLabel("North Hub"),
      Is.EqualTo("Karte oeffnen (North Hub)"));
  }
}
