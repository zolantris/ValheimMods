using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests;

[TestFixture]
public class RailMapPinCoreTests
{
  [Test]
  public void BuildStationPins_ReturnsEmpty_WhenGraphIsNull()
  {
    var pins = RailMapPinCore.BuildStationPins(null);
    Assert.That(pins, Is.Empty);
  }

  [Test]
  public void BuildStationPins_UsesStationNameAndHighlightsActiveStation()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new RailStationData
    {
      StationId = "st-1",
      Name = "Meadows Hub",
      Position = new Vector3(10f, 5f, 20f)
    }, out _);
    graph.AddOrUpdateStation(new RailStationData
    {
      StationId = "st-2",
      Name = "  ",
      Position = new Vector3(100f, 5f, 200f)
    }, out _);

    var pins = RailMapPinCore.BuildStationPins(graph, activeStationId: "st-1");

    Assert.That(pins, Has.Count.EqualTo(2));
    var st1Pin = pins.Find(p => p.EntityId == "st-1");
    var st2Pin = pins.Find(p => p.EntityId == "st-2");

    Assert.That(st1Pin.Kind, Is.EqualTo(RailMapPinKind.Station));
    Assert.That(st1Pin.Label, Is.EqualTo("[Here] Meadows Hub"));
    Assert.That(st1Pin.Position, Is.EqualTo(new Vector3(10f, 5f, 20f)));

    Assert.That(st2Pin.Kind, Is.EqualTo(RailMapPinKind.Station));
    Assert.That(st2Pin.Label, Is.EqualTo("st-2"));
  }

  [Test]
  public void BuildRouteAndPolePins_ReturnsEmpty_WhenGraphIsNull()
  {
    var pins = RailMapPinCore.BuildRouteAndPolePins(null);
    Assert.That(pins, Is.Empty);
  }

  [Test]
  public void BuildRouteAndPolePins_LabelsConnectedRoutePolesWithRouteTitleAndOrder()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new RailStationData { StationId = "A", Name = "Alpha", Position = Vector3.zero }, out _);
    graph.AddOrUpdateStation(new RailStationData { StationId = "B", Name = "Beta", Position = new Vector3(0f, 0f, 100f) }, out _);
    var ok = graph.AddOrUpdateLine(
      "IronLine",
      "A",
      "B",
      new List<Vector3>
      {
        new Vector3(0f, 0f, 25f),
        new Vector3(0f, 0f, 50f),
        new Vector3(0f, 0f, 75f)
      },
      out _,
      out var err,
      colorHexOverride: "#E74C3C");
    Assert.That(ok, Is.True, err);

    var pins = RailMapPinCore.BuildRouteAndPolePins(graph);

    Assert.That(pins, Has.Count.EqualTo(3));
    Assert.That(pins[0].Kind, Is.EqualTo(RailMapPinKind.RoutePole));
    Assert.That(pins[0].Label, Is.EqualTo("IronLine #1"));
    Assert.That(pins[0].OrderIndex, Is.EqualTo(1));
    Assert.That(pins[0].ColorHex, Is.EqualTo("#E74C3C"));

    Assert.That(pins[1].Label, Is.EqualTo("IronLine #2"));
    Assert.That(pins[1].OrderIndex, Is.EqualTo(2));

    Assert.That(pins[2].Label, Is.EqualTo("IronLine #3"));
    Assert.That(pins[2].OrderIndex, Is.EqualTo(3));
  }

  [Test]
  public void BuildRouteAndPolePins_UsesDefaultColorAndIncludesUnlinkedAndUnassignedPoles()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new RailStationData { StationId = "A", Name = "Alpha", Position = Vector3.zero }, out _);
    graph.AddOrUpdateStation(new RailStationData { StationId = "B", Name = "Beta", Position = new Vector3(0f, 0f, 100f) }, out _);
    var ok = graph.AddOrUpdateLine(
      "Rail-1",
      "A",
      "B",
      new List<Vector3>
      {
        new Vector3(0f, 0f, 30f),
        new Vector3(0f, 0f, 60f)
      },
      out var line,
      out var err);
    Assert.That(ok, Is.True, err);
    line!.ColorHex = "";

    var allPoles = new Dictionary<string, RailGuidePoleData>
    {
      // Already covered by Rail-1 (within 1m XZ) — should NOT be duplicated
      ["p-covered"] = new RailGuidePoleData { PoleId = "p-covered", AssignedLineId = "Rail-1", Position = new Vector3(0.2f, 5f, 30.2f) },
      // Unlinked poles assigned to DraftLine
      ["p-draft-1"] = new RailGuidePoleData { PoleId = "p-draft-1", AssignedLineId = "DraftLine", Position = new Vector3(50f, 0f, 10f) },
      ["p-draft-2"] = new RailGuidePoleData { PoleId = "p-draft-2", AssignedLineId = "DraftLine", Position = new Vector3(50f, 0f, 40f) },
      // Completely unassigned stray pole
      ["p-stray"] = new RailGuidePoleData { PoleId = "p-stray", AssignedLineId = "", Position = new Vector3(-40f, 0f, -40f) }
    };

    var pins = RailMapPinCore.BuildRouteAndPolePins(graph, allPoles);

    Assert.That(pins, Has.Count.EqualTo(5));
    Assert.That(pins[0].ColorHex, Is.EqualTo(RailMapPinCore.DefaultRouteColorHex));
    Assert.That(pins[0].Label, Is.EqualTo("Rail-1 #1"));
    Assert.That(pins[1].Label, Is.EqualTo("Rail-1 #2"));

    var draftPins = pins.FindAll(p => p.Label.StartsWith("DraftLine (unlinked)"));
    Assert.That(draftPins, Has.Count.EqualTo(2));
    Assert.That(draftPins[0].Label, Is.EqualTo("DraftLine (unlinked) #1"));
    Assert.That(draftPins[1].Label, Is.EqualTo("DraftLine (unlinked) #2"));
    Assert.That(draftPins[0].ColorHex, Is.EqualTo(RailMapPinCore.UnlinkedRouteColorHex));

    var strayPin = pins.Find(p => p.EntityId == "p-stray");
    Assert.That(strayPin.Label, Is.EqualTo("Pole (unassigned)"));
    Assert.That(strayPin.ColorHex, Is.EqualTo(RailMapPinCore.UnassignedPoleColorHex));
  }

  [TestCase(0.05f, 25f)]
  [TestCase(0.5f, 187.5f)]
  [TestCase(5.0f, 600f)]
  [TestCase(0f, 25f)]
  [TestCase(-1f, 25f)]
  [TestCase(float.NaN, 25f)]
  [TestCase(float.PositiveInfinity, 25f)]
  public void ComputeMapClickRadius_ClampsAndHandlesInvalidZoom(float largeZoom, float expected)
  {
    var radius = RailMapPinCore.ComputeMapClickRadius(largeZoom);
    Assert.That(radius, Is.EqualTo(expected).Within(0.01f));
  }

  [Test]
  public void FindClickedStation_PicksClosestStationInXZAndExcludesSourceStation()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new RailStationData { StationId = "src", Name = "Source", Position = new Vector3(0f, 0f, 0f) }, out _);
    graph.AddOrUpdateStation(new RailStationData { StationId = "near", Name = "Near", Position = new Vector3(15f, 999f, 0f) }, out _);
    graph.AddOrUpdateStation(new RailStationData { StationId = "far", Name = "Far", Position = new Vector3(80f, 0f, 0f) }, out _);

    // Click right on source, but exclude source -> should pick "near" within 50m (ignoring Y)
    var picked = RailMapPinCore.FindClickedStation(graph, new Vector3(2f, 0f, 0f), maxWorldRadius: 50f, excludeStationId: "src");
    Assert.That(picked, Is.Not.Null);
    Assert.That(picked!.StationId, Is.EqualTo("near"));

    // Click far away from all stations -> returns null
    var none = RailMapPinCore.FindClickedStation(graph, new Vector3(500f, 0f, 500f), maxWorldRadius: 50f, excludeStationId: "src");
    Assert.That(none, Is.Null);

    // Invalid inputs return null
    Assert.That(RailMapPinCore.FindClickedStation(null, Vector3.zero, 50f), Is.Null);
    Assert.That(RailMapPinCore.FindClickedStation(graph, Vector3.zero, 0f), Is.Null);
    Assert.That(RailMapPinCore.FindClickedStation(graph, Vector3.zero, float.NaN), Is.Null);
  }
}
