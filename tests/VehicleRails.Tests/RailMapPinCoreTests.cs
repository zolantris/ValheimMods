using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.UI;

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
    graph.AddOrUpdateStation(new VehicleStationData
    {
      StationId = "st-1",
      Name = "Meadows Hub",
      Position = new Vector3(10f, 5f, 20f)
    }, out _);
    graph.AddOrUpdateStation(new VehicleStationData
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
    graph.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "Alpha", Position = Vector3.zero }, out _);
    graph.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "Beta", Position = new Vector3(0f, 0f, 100f) }, out _);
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
  public void BuildRouteAndPolePins_OmitsLabels_WhenIncludeRouteLabelsIsFalse()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "Alpha", Position = Vector3.zero }, out _);
    graph.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "Beta", Position = new Vector3(0f, 0f, 100f) }, out _);
    graph.AddOrUpdateLine(
      "IronLine",
      "A",
      "B",
      new List<Vector3> { new Vector3(0f, 0f, 30f), new Vector3(0f, 0f, 70f) },
      out _,
      out _);

    var allPoles = new Dictionary<string, RailPylonTowerData>
    {
      ["p-draft"] = new RailPylonTowerData { PoleId = "p-draft", AssignedLineId = "Draft", Position = new Vector3(50f, 0f, 10f) },
      ["p-stray"] = new RailPylonTowerData { PoleId = "p-stray", AssignedLineId = "", Position = new Vector3(-40f, 0f, -40f) }
    };

    var pins = RailMapPinCore.BuildRouteAndPolePins(graph, allPoles, includeRouteLabels: false);

    Assert.That(pins, Has.Count.EqualTo(4));
    foreach (var pin in pins)
    {
      Assert.That(pin.Label, Is.EqualTo(string.Empty));
    }
  }

  [Test]
  public void BuildRouteAndPolePins_UsesDefaultColorAndIncludesUnlinkedAndUnassignedPoles()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "Alpha", Position = Vector3.zero }, out _);
    graph.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "Beta", Position = new Vector3(0f, 0f, 100f) }, out _);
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

    var allPoles = new Dictionary<string, RailPylonTowerData>
    {
      // Already covered by Rail-1 (within 1m XZ) — should NOT be duplicated
      ["p-covered"] = new RailPylonTowerData { PoleId = "p-covered", AssignedLineId = "Rail-1", Position = new Vector3(0.2f, 5f, 30.2f) },
      // Unlinked poles assigned to DraftLine
      ["p-draft-1"] = new RailPylonTowerData { PoleId = "p-draft-1", AssignedLineId = "DraftLine", Position = new Vector3(50f, 0f, 10f) },
      ["p-draft-2"] = new RailPylonTowerData { PoleId = "p-draft-2", AssignedLineId = "DraftLine", Position = new Vector3(50f, 0f, 40f) },
      // Completely unassigned stray pole
      ["p-stray"] = new RailPylonTowerData { PoleId = "p-stray", AssignedLineId = "", Position = new Vector3(-40f, 0f, -40f) }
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

  [Test]
  public void WorldToMapUv_MapsOriginToCenterAndHandlesInvalidSpan()
  {
    var center = RailMapPinCore.WorldToMapUv(Vector3.zero, 2048, 12f);
    Assert.That(center.x, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(center.y, Is.EqualTo(0.5f).Within(1e-5f));

    var east = RailMapPinCore.WorldToMapUv(new Vector3(12288f, 0f, -12288f), 2048, 12f);
    Assert.That(east.x, Is.EqualTo(1.0f).Within(1e-5f));
    Assert.That(east.y, Is.EqualTo(0.0f).Within(1e-5f));

    var invalid = RailMapPinCore.WorldToMapUv(new Vector3(100f, 0f, 100f), 0, 12f);
    Assert.That(invalid, Is.EqualTo(new Vector2(0.5f, 0.5f)));
  }

  [Test]
  public void ViewportProjectionAndPanZoom_WorkAccurately()
  {
    var uvRect = RailMapPinCore.ComputeUvRect(new Vector2(0.5f, 0.5f), 0.2f, 800f, 400f);
    Assert.That(uvRect.height, Is.EqualTo(0.2f).Within(1e-5f));
    Assert.That(uvRect.width, Is.EqualTo(0.4f).Within(1e-5f));

    // Center UV maps to (0, 0) local pixels
    var centerPx = RailMapPinCore.MapUvToLocalPos(new Vector2(0.5f, 0.5f), uvRect, 800f, 400f);
    Assert.That(centerPx.x, Is.EqualTo(0f).Within(1e-3f));
    Assert.That(centerPx.y, Is.EqualTo(0f).Within(1e-3f));

    // Zero-size uvRect returns zero
    Assert.That(RailMapPinCore.MapUvToLocalPos(new Vector2(0.5f, 0.5f), new Rect(0, 0, 0, 0), 800f, 400f), Is.EqualTo(Vector2.zero));

    // Panning right moves center UV left
    var panned = RailMapPinCore.PanCenterUv(new Vector2(0.5f, 0.5f), new Vector2(100f, 0f), uvRect, 800f, 400f);
    Assert.That(panned.x, Is.LessThan(0.5f));
    Assert.That(panned.y, Is.EqualTo(0.5f).Within(1e-5f));

    // Invalid viewport returns unchanged center
    Assert.That(RailMapPinCore.PanCenterUv(new Vector2(0.5f, 0.5f), new Vector2(100f, 0f), uvRect, 0f, 400f), Is.EqualTo(new Vector2(0.5f, 0.5f)));

    // Zoom clamping
    Assert.That(RailMapPinCore.ClampZoom(0.00001f), Is.EqualTo(RailMapPinCore.MinMapZoom));
    Assert.That(RailMapPinCore.ClampZoom(5f), Is.EqualTo(RailMapPinCore.MaxMapZoom));
    Assert.That(RailMapPinCore.ClampZoom(float.NaN), Is.EqualTo(0.15f));

    var deepUvRect = RailMapPinCore.ComputeUvRect(new Vector2(0.5f, 0.5f), RailMapPinCore.MinMapZoom, 800f, 400f);
    Assert.That(deepUvRect.height, Is.EqualTo(RailMapPinCore.MinMapZoom).Within(1e-7f));
    Assert.That(deepUvRect.width, Is.LessThan(0.002f));

    var leftEdge = RailMapPinCore.PanCenterUv(
      new Vector2(deepUvRect.width * 0.5f + 0.00001f, 0.5f),
      new Vector2(800f, 0f),
      deepUvRect,
      800f,
      400f);
    Assert.That(leftEdge.x, Is.EqualTo(deepUvRect.width * 0.5f).Within(1e-7f));
    Assert.That(RailMapPinCore.ComputeUvRect(leftEdge, RailMapPinCore.MinMapZoom, 800f, 400f).x,
      Is.EqualTo(0f).Within(1e-7f));

    // Viewport bounds check
    Assert.That(RailMapPinCore.IsInsideViewport(Vector2.zero, 800f, 400f), Is.True);
    Assert.That(RailMapPinCore.IsInsideViewport(new Vector2(600f, 0f), 800f, 400f), Is.False);
  }

  [Test]
  public void ComputeRailAngleDegrees_OrientsAlongCardinalAndFallbackTangents()
  {
    // North (+Z) => 0 deg
    Assert.That(
      RailMapPinCore.ComputeRailAngleDegrees(Vector3.zero, new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, 20f)),
      Is.EqualTo(0f).Within(1e-3f));

    // East (+X) => -90 deg
    Assert.That(
      RailMapPinCore.ComputeRailAngleDegrees(Vector3.zero, new Vector3(10f, 0f, 0f), new Vector3(20f, 0f, 0f)),
      Is.EqualTo(-90f).Within(1e-3f));

    // West (-X) => +90 deg
    Assert.That(
      RailMapPinCore.ComputeRailAngleDegrees(Vector3.zero, new Vector3(-10f, 0f, 0f), new Vector3(-20f, 0f, 0f)),
      Is.EqualTo(90f).Within(1e-3f));

    // Hairpin where prev == next falls back to (next - current)
    Assert.That(
      RailMapPinCore.ComputeRailAngleDegrees(Vector3.zero, new Vector3(-10f, 0f, 0f), Vector3.zero),
      Is.EqualTo(-90f).Within(1e-3f));

    // Coincident prev/current/next returns 0 deg
    Assert.That(
      RailMapPinCore.ComputeRailAngleDegrees(Vector3.one, Vector3.one, Vector3.one),
      Is.EqualTo(0f).Within(1e-3f));
  }

  [Test]
  public void BuildRouteAndPolePins_AssignsRotationDegreesFromConnectedRail()
  {
    var graph = new RailNetworkGraph();
    graph.AddOrUpdateStation(new VehicleStationData { StationId = "A", Name = "West", Position = new Vector3(0f, 0f, 0f) }, out _);
    graph.AddOrUpdateStation(new VehicleStationData { StationId = "B", Name = "East", Position = new Vector3(100f, 0f, 0f) }, out _);
    var ok = graph.AddOrUpdateLine(
      "EastLine",
      "A",
      "B",
      new List<Vector3>
      {
        new Vector3(25f, 0f, 0f),
        new Vector3(50f, 0f, 0f),
        new Vector3(75f, 0f, 0f)
      },
      out _,
      out var err);
    Assert.That(ok, Is.True, err);

    var pins = RailMapPinCore.BuildRouteAndPolePins(graph);
    Assert.That(pins, Has.Count.EqualTo(3));
    Assert.That(pins[0].RotationDegrees, Is.EqualTo(-90f).Within(1e-3f));
    Assert.That(pins[1].RotationDegrees, Is.EqualTo(-90f).Within(1e-3f));
    Assert.That(pins[2].RotationDegrees, Is.EqualTo(-90f).Within(1e-3f));
  }

  [Test]
  public void MapUvToWorld_RoundTripsWithWorldToMapUvAndGuardsInvalidSpan()
  {
    var world = new Vector3(1234.5f, 0f, -2468.25f);
    var uv = RailMapPinCore.WorldToMapUv(world, 2048, 12f);
    var roundTripped = RailMapPinCore.MapUvToWorld(uv, 2048, 12f);

    Assert.That(roundTripped.x, Is.EqualTo(world.x).Within(1e-2f));
    Assert.That(roundTripped.y, Is.EqualTo(0f));
    Assert.That(roundTripped.z, Is.EqualTo(world.z).Within(1e-2f));

    Assert.That(RailMapPinCore.MapUvToWorld(new Vector2(0.5f, 0.5f), 2048, 12f), Is.EqualTo(Vector3.zero));
    Assert.That(RailMapPinCore.MapUvToWorld(new Vector2(0.75f, 0.25f), 0, 12f), Is.EqualTo(Vector3.zero));
    Assert.That(RailMapPinCore.MapUvToWorld(new Vector2(0.75f, 0.25f), 2048, float.NaN), Is.EqualTo(Vector3.zero));
    Assert.That(RailMapPinCore.MapUvToWorld(new Vector2(0.75f, 0.25f), 2048, float.PositiveInfinity), Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void ComputeShaderPixelSize_MatchesMinimapFormulaAndClampsZoom()
  {
    Assert.That(RailMapPinCore.ComputeShaderPixelSize(0.25f), Is.EqualTo(800f).Within(1e-3f));
    Assert.That(RailMapPinCore.ComputeShaderPixelSize(1f), Is.EqualTo(200f).Within(1e-3f));
    Assert.That(RailMapPinCore.ComputeShaderPixelSize(0f), Is.EqualTo(200f / RailMapPinCore.MinMapZoom).Within(1e-2f));
    Assert.That(RailMapPinCore.ComputeShaderPixelSize(float.NaN), Is.EqualTo(200f / 0.15f).Within(1e-2f));
  }

  [Test]
  public void StationRename_RoundTripsThroughSnapshotAndUpdatesMapPinLabel()
  {
    var serverSim = new RailNetworkSimulationCore();
    serverSim.Graph.AddOrUpdateStation(new VehicleStationData("st-1", "station-1", new Vector3(0f, 0f, 0f)), out _);
    serverSim.Graph.AddOrUpdateStation(new VehicleStationData("st-2", "Aegir's Port", new Vector3(120f, 0f, 40f)), out _);

    Assert.That(serverSim.Graph.TryGetStation("st-2", out var st2), Is.True);
    st2.Name = "Station 2a";

    var snapshot = serverSim.ExportSnapshot();
    var clientSim = new RailNetworkSimulationCore();
    clientSim.ImportSnapshot(snapshot);

    var pins = RailMapPinCore.BuildStationPins(clientSim.Graph, "st-1");
    Assert.That(pins, Has.Count.EqualTo(2));
    Assert.That(pins.Find(p => p.EntityId == "st-1").Label, Is.EqualTo("[Here] station-1"));
    Assert.That(pins.Find(p => p.EntityId == "st-2").Label, Is.EqualTo("Station 2a"));
  }

  [Test]
  public void ResolveSourceMapMaterial_PrefersLargeImageMaterialThenFallbacks()
  {
    static Material CreateStubMaterial(int id)
    {
      var mat = (Material)FormatterServices.GetUninitializedObject(typeof(Material));
      typeof(UnityEngine.Object)
        .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
        ?.SetValue(mat, new IntPtr(id));
      return mat;
    }

    var largeImgMat = CreateStubMaterial(101);
    var largeShaderMat = CreateStubMaterial(102);
    var smallImgMat = CreateStubMaterial(103);
    var smallShaderMat = CreateStubMaterial(104);

    Assert.That(
      RailInteractiveMapOverlay.ResolveSourceMapMaterial(largeImgMat, largeShaderMat, smallImgMat, smallShaderMat),
      Is.SameAs(largeImgMat));
    Assert.That(
      RailInteractiveMapOverlay.ResolveSourceMapMaterial(null, largeShaderMat, smallImgMat, smallShaderMat),
      Is.SameAs(largeShaderMat));
    Assert.That(
      RailInteractiveMapOverlay.ResolveSourceMapMaterial(null, null, smallImgMat, smallShaderMat),
      Is.SameAs(smallImgMat));
    Assert.That(
      RailInteractiveMapOverlay.ResolveSourceMapMaterial(null, null, null, smallShaderMat),
      Is.SameAs(smallShaderMat));
    Assert.That(
      RailInteractiveMapOverlay.ResolveSourceMapMaterial(null, null, null, null),
      Is.Null);
  }

  [Test]
  public void RailInteractiveMapOverlay_DefaultsToClosed()
  {
    var overlay = new RailInteractiveMapOverlay();
    Assert.That(overlay.IsOpen, Is.False);
  }

  [Test]
  public void ComputeUvRect_PreservesAspectRatioWithPaddingWhenFullyZoomedOut_AcrossWideSquareAndTallViewports()
  {
    // Wide rectangle (16:10) at max zoom: must NOT clamp width to 1.0 (which would pinch the map)
    var wide = RailMapPinCore.ComputeUvRect(new Vector2(0.2f, 0.8f), RailMapPinCore.MaxMapZoom, 1600f, 1000f);
    Assert.That(wide.width / wide.height, Is.EqualTo(1.6f).Within(1e-4f));
    Assert.That(wide.height, Is.EqualTo(RailMapPinCore.MaxMapZoom).Within(1e-5f));
    Assert.That(wide.center.x, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(wide.center.y, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(wide.xMin, Is.LessThan(0f));
    Assert.That(wide.xMax, Is.GreaterThan(1f));
    Assert.That(wide.yMin, Is.EqualTo(-RailMapPinCore.MapEdgePaddingUv).Within(1e-5f));
    Assert.That(wide.yMax, Is.EqualTo(1f + RailMapPinCore.MapEdgePaddingUv).Within(1e-5f));

    // Square viewport (760x760) at max zoom: equal padding on all 4 sides
    var square = RailMapPinCore.ComputeUvRect(new Vector2(0.1f, 0.9f), RailMapPinCore.MaxMapZoom, 760f, 760f);
    Assert.That(square.width, Is.EqualTo(square.height).Within(1e-5f));
    Assert.That(square.xMin, Is.EqualTo(-RailMapPinCore.MapEdgePaddingUv).Within(1e-5f));
    Assert.That(square.yMin, Is.EqualTo(-RailMapPinCore.MapEdgePaddingUv).Within(1e-5f));
    Assert.That(square.center, Is.EqualTo(new Vector2(0.5f, 0.5f)));

    // Tall portrait viewport (500x1000) at max zoom: width is minor axis, height scales by 1/aspect
    var tall = RailMapPinCore.ComputeUvRect(new Vector2(0.9f, 0.1f), RailMapPinCore.MaxMapZoom, 500f, 1000f);
    Assert.That(tall.width / tall.height, Is.EqualTo(0.5f).Within(1e-4f));
    Assert.That(tall.width, Is.EqualTo(RailMapPinCore.MaxMapZoom).Within(1e-5f));
    Assert.That(tall.center.x, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(tall.center.y, Is.EqualTo(0.5f).Within(1e-5f));
  }

  [Test]
  public void PanCenterUv_CentersWideAxisAndAllowsPanningNonPaddedAxis()
  {
    // Wide 2:1 viewport at zoom 0.7 -> uvH = 0.7 (pan allowed in [0.35, 0.65]), uvW = 1.4 (centered at 0.5)
    var uvRect = RailMapPinCore.ComputeUvRect(new Vector2(0.5f, 0.5f), 0.7f, 1000f, 500f);
    Assert.That(uvRect.width, Is.EqualTo(1.4f).Within(1e-5f));
    Assert.That(uvRect.height, Is.EqualTo(0.7f).Within(1e-5f));

    var panned = RailMapPinCore.PanCenterUv(new Vector2(0.5f, 0.5f), new Vector2(200f, 100f), uvRect, 1000f, 500f);
    Assert.That(panned.x, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(panned.y, Is.LessThan(0.5f));
    Assert.That(panned.y, Is.GreaterThanOrEqualTo(0.35f));
  }

  [Test]
  public void ResolveInitialPanelSize_MatchesStationPanelAndSupportsSquareResizing()
  {
    Assert.That(RailInteractiveMapOverlay.ResolveInitialPanelSize(null),
      Is.EqualTo(RailInteractiveMapOverlay.DefaultPanelSize));
    Assert.That(RailInteractiveMapOverlay.ResolveInitialPanelSize(new Vector2(0f, 700f)),
      Is.EqualTo(RailInteractiveMapOverlay.DefaultPanelSize));
    Assert.That(RailInteractiveMapOverlay.ResolveInitialPanelSize(new Vector2(float.NaN, 700f)),
      Is.EqualTo(RailInteractiveMapOverlay.DefaultPanelSize));
    Assert.That(RailInteractiveMapOverlay.ResolveInitialPanelSize(new Vector2(700f, float.PositiveInfinity)),
      Is.EqualTo(RailInteractiveMapOverlay.DefaultPanelSize));

    // Square size within bounds is preserved verbatim
    Assert.That(RailInteractiveMapOverlay.ResolveInitialPanelSize(new Vector2(720f, 720f)),
      Is.EqualTo(new Vector2(720f, 720f)));

    // Below min clamps to square MinPanelSize; above max clamps to MaxPanelSize
    Assert.That(RailInteractiveMapOverlay.ResolveInitialPanelSize(new Vector2(200f, 200f)),
      Is.EqualTo(RailInteractiveMapOverlay.MinPanelSize));
    Assert.That(RailInteractiveMapOverlay.ResolveInitialPanelSize(new Vector2(4000f, 4000f)),
      Is.EqualTo(RailInteractiveMapOverlay.MaxPanelSize));

    // SyncInitialPanelSize updates without throwing when UI has not been built yet
    var overlay = new RailInteractiveMapOverlay();
    overlay.SyncInitialPanelSize(new Vector2(820f, 760f));
    Assert.That(overlay.IsOpen, Is.False);
  }

  [Test]
  public void NeedsLargeMapWarmup_TriggersOnceWhenLargeMapHasNotBeenOpenedYet()
  {
    Assert.That(RailInteractiveMapOverlay.NeedsLargeMapWarmup(false, false), Is.True);
    Assert.That(RailInteractiveMapOverlay.NeedsLargeMapWarmup(false, true), Is.False);
    Assert.That(RailInteractiveMapOverlay.NeedsLargeMapWarmup(true, false), Is.False);
    Assert.That(RailInteractiveMapOverlay.NeedsLargeMapWarmup(true, true), Is.False);
  }
}
