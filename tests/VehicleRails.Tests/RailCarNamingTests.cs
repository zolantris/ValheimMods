using NUnit.Framework;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailCarNamingTests
{
  [Test]
  public void FormatDefaultCarName_UsesLastFourCharactersOfCarId()
  {
    Assert.That(RailCarNaming.FormatDefaultCarName("railcar_1234abcd"), Is.EqualTo("Rail Car abcd"));
    Assert.That(RailCarNaming.FormatDefaultCarName("7464"), Is.EqualTo("Rail Car 7464"));
    Assert.That(RailCarNaming.FormatDefaultCarName("ab"), Is.EqualTo("Rail Car ab"));
  }

  [Test]
  public void FormatDefaultCarName_EmptyOrWhitespace_ReturnsGenericFallback()
  {
    Assert.That(RailCarNaming.FormatDefaultCarName(null), Is.EqualTo("Rail Car"));
    Assert.That(RailCarNaming.FormatDefaultCarName(""), Is.EqualTo("Rail Car"));
    Assert.That(RailCarNaming.FormatDefaultCarName("   "), Is.EqualTo("Rail Car"));
  }

  [Test]
  public void ResolveCarName_PrefersConfiguredVehicleName()
  {
    var name = RailCarNaming.ResolveCarName("  Iron Express  ", "railcar_7464", "Rail Car (MAIN-BASE)");
    Assert.That(name, Is.EqualTo("Iron Express"));
  }

  [Test]
  public void ResolveCarName_FallsBackToFallbackNameThenCarId()
  {
    Assert.That(
      RailCarNaming.ResolveCarName("   ", "railcar_7464", "  Rail Car (MAIN-BASE) "),
      Is.EqualTo("Rail Car (MAIN-BASE)"));

    Assert.That(
      RailCarNaming.ResolveCarName(null, "railcar_7464", "   "),
      Is.EqualTo("Rail Car 7464"));
  }

  [Test]
  public void ResolveCarName_ClampsLongNames()
  {
    var longName = new string('A', RailCarNaming.MaxCarNameLength + 20);
    var resolved = RailCarNaming.ResolveCarName(longName, "railcar_7464");
    Assert.That(resolved.Length, Is.EqualTo(RailCarNaming.MaxCarNameLength));
  }

  [Test]
  public void TryNormalizeRequestedName_RejectsEmptyAndTrimsValid()
  {
    Assert.That(RailCarNaming.TryNormalizeRequestedName(null, out var empty), Is.False);
    Assert.That(empty, Is.EqualTo(string.Empty));

    Assert.That(RailCarNaming.TryNormalizeRequestedName("   ", out _), Is.False);

    Assert.That(RailCarNaming.TryNormalizeRequestedName("  Ore Hauler  ", out var valid), Is.True);
    Assert.That(valid, Is.EqualTo("Ore Hauler"));
  }

  [Test]
  public void FormatDefaultStationName_UsesLastFourCharactersOrFallback()
  {
    Assert.That(RailCarNaming.FormatDefaultStationName("station_9876efgh"), Is.EqualTo("Station efgh"));
    Assert.That(RailCarNaming.FormatDefaultStationName("st"), Is.EqualTo("Station st"));
    Assert.That(RailCarNaming.FormatDefaultStationName(null), Is.EqualTo("Rail Station"));
    Assert.That(RailCarNaming.FormatDefaultStationName("   "), Is.EqualTo("Rail Station"));
  }

  [Test]
  public void ParseNameList_TrimsSkipsCommentsAndDeduplicatesCaseInsensitively()
  {
    Assert.That(RailCarNaming.ParseNameList(null), Is.Empty);
    Assert.That(RailCarNaming.ParseNameList("   \r\n  "), Is.Empty);

    var raw = "# comment\n  Soggy Cruiser \r\n\nsoggy cruiser\nSilver Oar\n# another\n";
    var parsed = RailCarNaming.ParseNameList(raw);
    Assert.That(parsed, Is.EqualTo(new[] { "Soggy Cruiser", "Silver Oar" }));
  }

  [Test]
  public void PickUniqueRandomName_SkipsUsedNamesCaseInsensitively()
  {
    var candidates = new[] { "Soggy Cruiser", "Silver Oar", "  ", "Bronze Neck" };
    var existing = new[] { "soggy cruiser", "BRONZE NECK", "" };
    var picked = RailCarNaming.PickUniqueRandomName(candidates, existing, "Rail Car 7464", new System.Random(42));
    Assert.That(picked, Is.EqualTo("Silver Oar"));
  }

  [Test]
  public void PickUniqueRandomName_FallsBackWhenExhaustedOrEmpty()
  {
    var candidates = new[] { "Valhalla Wharf", "Asgard Fjord" };
    var existing = new[] { "Valhalla Wharf", "Asgard Fjord" };

    Assert.That(
      RailCarNaming.PickUniqueRandomName(candidates, existing, "Station 1234", new System.Random(1)),
      Is.EqualTo("Station 1234"));

    Assert.That(
      RailCarNaming.PickUniqueRandomName(null, null, "Rail Car 9999"),
      Is.EqualTo("Rail Car 9999"));

    Assert.That(
      RailCarNaming.PickUniqueRandomName(System.Array.Empty<string>(), null, "   "),
      Is.EqualTo("Rail Car"));
  }
}
