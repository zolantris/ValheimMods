using NUnit.Framework;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;
using VehicleRails.Integrations;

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
    _origShown = RailTranslations.StationMap_Shown;
    _origHidden = RailTranslations.StationMap_Hidden;
    _origStatusPylons = RailTranslations.StationMap_StatusPylons;
    _origStatusStations = RailTranslations.StationMap_StatusStations;
    _origStatusRailVehicles = RailTranslations.StationMap_StatusRailVehicles;
    _origOpenInteractiveMap = RailTranslations.StationMap_OpenInteractiveMap;
  }

  [TearDown]
  public void TearDown()
  {
    RailTranslations.StationMap_Shown = _origShown;
    RailTranslations.StationMap_Hidden = _origHidden;
    RailTranslations.StationMap_StatusPylons = _origStatusPylons;
    RailTranslations.StationMap_StatusStations = _origStatusStations;
    RailTranslations.StationMap_StatusRailVehicles = _origStatusRailVehicles;
    RailTranslations.StationMap_OpenInteractiveMap = _origOpenInteractiveMap;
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
    RailTranslations.StationMap_Shown = "Visible";
    RailTranslations.StationMap_Hidden = "Masque";

    Assert.That(VehicleStationMapTabView.FormatToggleState(true), Is.EqualTo("Visible"));
    Assert.That(VehicleStationMapTabView.FormatToggleState(false), Is.EqualTo("Masque"));

    RailTranslations.StationMap_Shown = null!;
    RailTranslations.StationMap_Hidden = null!;

    Assert.That(VehicleStationMapTabView.FormatToggleState(true), Is.EqualTo("Shown"));
    Assert.That(VehicleStationMapTabView.FormatToggleState(false), Is.EqualTo("Hidden"));
  }

  [Test]
  public void FormatStatusMessages_UseModTranslations()
  {
    RailTranslations.StationMap_Shown = "An";
    RailTranslations.StationMap_Hidden = "Aus";
    RailTranslations.StationMap_StatusPylons = "Pylone: {0}";
    RailTranslations.StationMap_StatusStations = "Stationen: {0}";
    RailTranslations.StationMap_StatusRailVehicles = "Fahrzeuge: {0}";

    Assert.That(VehicleStationMapTabView.FormatPylonsStatus(true), Is.EqualTo("Pylone: An"));
    Assert.That(VehicleStationMapTabView.FormatStationsStatus(false), Is.EqualTo("Stationen: Aus"));
    Assert.That(VehicleStationMapTabView.FormatRailVehiclesStatus(true), Is.EqualTo("Fahrzeuge: An"));
  }

  [Test]
  public void FormatOpenInteractiveMapLabel_UsesModTranslations()
  {
    RailTranslations.StationMap_OpenInteractiveMap = "Karte oeffnen ({0})";

    Assert.That(
      VehicleStationMapTabView.FormatOpenInteractiveMapLabel("North Hub"),
      Is.EqualTo("Karte oeffnen (North Hub)"));
  }
}
