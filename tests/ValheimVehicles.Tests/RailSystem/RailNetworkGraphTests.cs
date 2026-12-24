using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailNetworkGraphTests
{
  private RailNetworkGraph _graph = null!;

  [SetUp]
  public void SetUp()
  {
    _graph = new RailNetworkGraph
    {
      MinPylonTowersPerLine = 2,
      MaxPoleSpacing = 120f,
      SplineSubdivisions = 4
    };
  }

  private static List<Vector3> MakePoles(Vector3 a, Vector3 b, int count = 2)
  {
    var list = new List<Vector3>(count);
    for (var i = 1; i <= count; i++)
    {
      var t = i / (float)(count + 1);
      list.Add(Vector3.Lerp(a, b, t));
    }
    return list;
  }

  [Test]
  public void TryGetNearestLine_FindsNearbyRouteAndForwardProgress()
  {
    _graph.MinPylonTowersPerLine = 1;
    _graph.AddOrUpdateStation(
      new VehicleStationData("A", "Alpha", Vector3.zero, dockOffset: Vector3.zero),
      out _);
    _graph.AddOrUpdateStation(
      new VehicleStationData("B", "Beta", new Vector3(100f, 0f, 0f), dockOffset: Vector3.zero),
      out _);
    Assert.That(
      _graph.AddOrUpdateLine("L1", "A", "B", new[] { new Vector3(50f, 0f, 0f) }, out _, out _),
      Is.True);

    Assert.That(
      _graph.TryGetNearestLine(
        new Vector3(60f, 0f, 20f),
        25f,
        out var line,
        out var progress,
        out var distance),
      Is.True);
    Assert.That(line?.LineId, Is.EqualTo("L1"));
    Assert.That(progress, Is.InRange(55f, 65f));
    Assert.That(distance, Is.EqualTo(20f).Within(0.5f));

    Assert.That(
      _graph.TryGetNearestLine(
        new Vector3(500f, 0f, 0f),
        25f,
        out _,
        out _,
        out _),
      Is.False);
  }

  [Test]
  public void MultiHopRouting_RoutesThroughIntermediateStationWhenNoDirectLineExists()
  {
    var p1 = new Vector3(0f, 0f, 0f);
    var p2 = new Vector3(100f, 0f, 0f);
    var p3 = new Vector3(200f, 0f, 0f);

    Assert.That(_graph.AddOrUpdateStation(new VehicleStationData("base1", "Base 1", p1), out _), Is.True);
    Assert.That(_graph.AddOrUpdateStation(new VehicleStationData("base2", "Base 2", p2), out _), Is.True);
    Assert.That(_graph.AddOrUpdateStation(new VehicleStationData("base3", "Base 3", p3), out _), Is.True);

    Assert.That(_graph.AddOrUpdateLine("line_1_2", "base1", "base2", MakePoles(p1, p2), out _, out _), Is.True);
    Assert.That(_graph.AddOrUpdateLine("line_2_3", "base2", "base3", MakePoles(p2, p3), out _, out _), Is.True);

    var itinerary = _graph.FindShortestTimeItinerary("base1", "base3", trainSpeed: 10f, stationDwellSeconds: 5f);

    Assert.That(itinerary.IsValid, Is.True);
    Assert.That(itinerary.Legs.Count, Is.EqualTo(2));
    Assert.That(itinerary.Legs[0].FromStationId, Is.EqualTo("base1"));
    Assert.That(itinerary.Legs[0].ToStationId, Is.EqualTo("base2"));
    Assert.That(itinerary.Legs[1].FromStationId, Is.EqualTo("base2"));
    Assert.That(itinerary.Legs[1].ToStationId, Is.EqualTo("base3"));
    Assert.That(itinerary.TotalDistance, Is.EqualTo(200f).Within(0.5f));
    Assert.That(itinerary.TotalEstimatedSeconds, Is.EqualTo(25f).Within(0.1f)); // 10s + 5s dwell + 10s
  }

  [Test]
  public void ShortestTimeResolver_PrefersDirectLineOverLongerMultiHopPath()
  {
    var p1 = new Vector3(0f, 0f, 0f);
    var p2 = new Vector3(100f, 0f, 50f);
    var p3 = new Vector3(200f, 0f, 50f);
    var p4 = new Vector3(250f, 0f, 0f);

    _graph.AddOrUpdateStation(new VehicleStationData("base1", "Base 1", p1), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("base2", "Base 2", p2), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("base3", "Base 3", p3), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("base4", "Base 4", p4), out _);

    _graph.AddOrUpdateLine("l12", "base1", "base2", MakePoles(p1, p2), out _, out _);
    _graph.AddOrUpdateLine("l23", "base2", "base3", MakePoles(p2, p3), out _, out _);
    _graph.AddOrUpdateLine("l34", "base3", "base4", MakePoles(p3, p4), out _, out _);
    // Direct line from base1 to base4 (3 poles to stay within 120m spacing)
    _graph.AddOrUpdateLine("l14", "base1", "base4", MakePoles(p1, p4, 3), out var directLine, out _);

    var itinerary = _graph.FindShortestTimeItinerary("base1", "base4", trainSpeed: 10f, stationDwellSeconds: 5f);

    Assert.That(itinerary.IsValid, Is.True);
    Assert.That(itinerary.Legs.Count, Is.EqualTo(1));
    Assert.That(itinerary.Legs[0].LineId, Is.EqualTo(directLine!.LineId));
    Assert.That(itinerary.Legs[0].Direction, Is.EqualTo(RailTravelDirection.Forward));

    // Bi-directional reverse travel works seamlessly
    var reverse = _graph.FindShortestTimeItinerary("base4", "base1", trainSpeed: 10f, stationDwellSeconds: 5f);
    Assert.That(reverse.IsValid, Is.True);
    Assert.That(reverse.Legs.Count, Is.EqualTo(1));
    Assert.That(reverse.Legs[0].Direction, Is.EqualTo(RailTravelDirection.Reverse));
  }

  [Test]
  public void CanonicalizationAndPaletteColors_AreDeterministic()
  {
    var pA = new Vector3(0f, 0f, 0f);
    var pB = new Vector3(90f, 0f, 0f);
    _graph.AddOrUpdateStation(new VehicleStationData("alpha", "Alpha", pA), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("beta", "Beta", pB), out _);

    // Pass beta -> alpha; graph should canonicalize StationAId = alpha, StationBId = beta and reverse poles
    var polesBetaToAlpha = new List<Vector3> { new(60f, 0f, 0f), new(30f, 0f, 0f) };
    Assert.That(_graph.AddOrUpdateLine("l_ab", "beta", "alpha", polesBetaToAlpha, out var line, out _), Is.True);

    Assert.That(line!.StationAId, Is.EqualTo("alpha"));
    Assert.That(line.StationBId, Is.EqualTo("beta"));
    Assert.That(line.PylonTowers[0].x, Is.EqualTo(30f).Within(0.01f));
    Assert.That(line.PylonTowers[1].x, Is.EqualTo(60f).Within(0.01f));
    Assert.That(line.ColorHex, Is.Not.Empty);

    // Updating the same line preserves existing color unless overridden
    var origColor = line.ColorHex;
    Assert.That(_graph.AddOrUpdateLine("l_ab", "alpha", "beta", MakePoles(pA, pB), out var updated, out _), Is.True);
    Assert.That(updated!.ColorHex, Is.EqualTo(origColor));

    Assert.That(_graph.AddOrUpdateLine("l_ab", "alpha", "beta", MakePoles(pA, pB), out var customColored, out _, "#FFFFFF"), Is.True);
    Assert.That(customColored!.ColorHex, Is.EqualTo("#FFFFFF"));
    Assert.That(RailNetworkGraph.GetColorHexForIndex(-1), Is.Not.Empty);
  }

  [Test]
  public void StationAndLineCrud_HandlesRemovalsLookupsAndValidationErrors()
  {
    var p1 = Vector3.zero;
    var p2 = new Vector3(90f, 0f, 0f);
    var p3 = new Vector3(180f, 0f, 0f);

    Assert.That(_graph.AddOrUpdateStation(null!, out _), Is.False);
    Assert.That(_graph.AddOrUpdateStation(new VehicleStationData("", "Empty", p1), out _), Is.False);
    Assert.That(_graph.AddOrUpdateStation(new VehicleStationData("bad", "Bad", new Vector3(float.NaN, 0f, 0f)), out _), Is.False);

    _graph.AddOrUpdateStation(new VehicleStationData("s1", "S1", p1), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("s2", "S2", p2), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("s3", "S3", p3), out _);

    Assert.That(_graph.AddOrUpdateLine("", "s1", "s2", MakePoles(p1, p2), out _, out _), Is.False);
    Assert.That(_graph.AddOrUpdateLine("l1", "", "s2", MakePoles(p1, p2), out _, out _), Is.False);
    Assert.That(_graph.AddOrUpdateLine("l1", "s1", "s1", MakePoles(p1, p2), out _, out _), Is.False);
    Assert.That(_graph.AddOrUpdateLine("l1", "s1", "missing", MakePoles(p1, p2), out _, out _), Is.False);
    Assert.That(_graph.AddOrUpdateLine("l1", "s1", "s2", new List<Vector3>(), out _, out _), Is.False);

    Assert.That(_graph.AddOrUpdateLine("l1", "s1", "s2", MakePoles(p1, p2), out var l1, out _), Is.True);
    Assert.That(_graph.TryGetStation("s1", out var s1Out), Is.True);
    Assert.That(s1Out!.Name, Is.EqualTo("S1"));
    Assert.That(_graph.TryGetStation("", out _), Is.False);
    Assert.That(_graph.TryGetLine("l1", out _), Is.True);
    Assert.That(_graph.TryGetLine("", out _), Is.False);
    Assert.That(_graph.TryGetLineBetween("s2", "s1", out var between), Is.True);
    Assert.That(between!.LineId, Is.EqualTo("l1"));
    Assert.That(_graph.TryGetLineBetween("s1", "s3", out _), Is.False);
    Assert.That(_graph.GetLinesForStation("s1").Count, Is.EqualTo(1));
    Assert.That(_graph.GetLinesForStation("").Count, Is.EqualTo(0));
    Assert.That(_graph.GetReachableStations("s1"), Is.EquivalentTo(new[] { "s2" }));
    Assert.That(_graph.GetReachableStations("unknown"), Is.Empty);

    // Updating station position recalculates incident line length
    _graph.AddOrUpdateStation(new VehicleStationData("s2", "S2 Moved", new Vector3(110f, 0f, 0f)), out _);
    Assert.That(l1!.CachedArcLength, Is.GreaterThan(100f));

    // Line helper edge cases
    Assert.That(l1.Connects("", "s1"), Is.False);
    Assert.That(l1.ConnectsStation(""), Is.False);
    Assert.That(l1.GetOtherStationId("s3"), Is.Empty);
    Assert.Throws<ArgumentException>(() => l1.GetDirection("s1", "s3"));

    // Unreachable station routing & invalid queries
    Assert.That(_graph.FindShortestTimeItinerary("s1", "s3", 10f).IsValid, Is.False);
    Assert.That(_graph.FindShortestTimeItinerary("", "s2", 10f).IsValid, Is.False);
    Assert.That(_graph.FindShortestTimeItinerary("missing", "s2", 10f).IsValid, Is.False);
    Assert.That(_graph.FindShortestTimeItinerary("s1", "missing", 10f).IsValid, Is.False);
    Assert.That(_graph.FindShortestTimeItinerary("s1", "s2", 0f).IsValid, Is.False);
    var same = _graph.FindShortestTimeItinerary("s1", "s1", 10f);
    Assert.That(same.IsValid, Is.True);
    Assert.That(same.Legs, Is.Empty);

    // Removing a station removes its incident lines
    Assert.That(_graph.RemoveStation(""), Is.False);
    Assert.That(_graph.RemoveStation("s1"), Is.True);
    Assert.That(_graph.Lines, Is.Empty);
    Assert.That(_graph.RemoveLine(""), Is.False);
    Assert.That(_graph.RemoveLine("l1"), Is.False);

    _graph.Clear();
    Assert.That(_graph.Stations, Is.Empty);
  }

  [Test]
  public void DirectionModeRules_AllowsTwoOppositeOneWayLinesAndBlocksConflictingCombos()
  {
    var p1 = new Vector3(0f, 0f, 0f);
    var p2 = new Vector3(100f, 0f, 0f);
    _graph.AddOrUpdateStation(new VehicleStationData("b1", "B1", p1, 0f, "", "default", Vector3.zero), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("b2", "B2", p2, 0f, "", "default", Vector3.zero), out _);

    // Add One-Way B1 -> B2 (id: BCA)
    Assert.That(_graph.AddOrUpdateLine("BCA", "b1", "b2", MakePoles(p1, p2), out var bca, out _, null, false, RailLineDirectionMode.OneWay), Is.True);
    Assert.That(bca!.CanTraverse("b1", "b2"), Is.True);
    Assert.That(bca.CanTraverse("b2", "b1"), Is.False);
    Assert.That(bca.CanTraverse("", "b2"), Is.False);

    // Cannot route B2 -> B1 yet
    Assert.That(_graph.FindShortestTimeItinerary("b2", "b1", 10f).IsValid, Is.False);
    Assert.That(_graph.FindShortestTimeItinerary("b1", "b2", 10f).IsValid, Is.True);

    // Reject duplicate same-direction One-Way B1 -> B2
    Assert.That(_graph.AddOrUpdateLine("DUP", "b1", "b2", MakePoles(p1, p2), out _, out var dupErr, null, false, RailLineDirectionMode.OneWay), Is.False);
    Assert.That(dupErr, Does.Contain("same direction"));

    // Reject Bi-Directional while One-Way exists
    Assert.That(_graph.AddOrUpdateLine("BI", "b1", "b2", MakePoles(p1, p2), out _, out var biErr, null, false, RailLineDirectionMode.BiDirectional), Is.False);
    Assert.That(biErr, Does.Contain("Cannot add Bi-Directional"));

    // Allow opposite One-Way B2 -> B1 (id: ABC)
    Assert.That(_graph.AddOrUpdateLine("ABC", "b2", "b1", MakePoles(p2, p1), out _, out _, null, false, RailLineDirectionMode.OneWay), Is.True);

    // Routing uses BCA for B1 -> B2 and ABC for B2 -> B1
    var outTrip = _graph.FindShortestTimeItinerary("b1", "b2", 10f);
    var inTrip = _graph.FindShortestTimeItinerary("b2", "b1", 10f);
    Assert.That(outTrip.IsValid, Is.True);
    Assert.That(outTrip.Legs[0].LineId, Is.EqualTo("BCA"));
    Assert.That(inTrip.IsValid, Is.True);
    Assert.That(inTrip.Legs[0].LineId, Is.EqualTo("ABC"));

    // Remove both One-Way lines, add 1 Bi-Directional line -> rejects adding a One-Way line
    _graph.RemoveLine("BCA");
    _graph.RemoveLine("ABC");
    Assert.That(_graph.AddOrUpdateLine("BI", "b1", "b2", MakePoles(p1, p2), out _, out _, null, false, RailLineDirectionMode.BiDirectional), Is.True);
    Assert.That(_graph.AddOrUpdateLine("ONE", "b1", "b2", MakePoles(p1, p2), out _, out var oneErr, null, false, RailLineDirectionMode.OneWay), Is.False);
    Assert.That(oneErr, Does.Contain("Bi-Directional line"));
  }

  [Test]
  public void UndirectedNetworkAndPowerFlow_SharesEitrAcrossOneWayAndBiDirectionalConnections()
  {
    var p1 = new Vector3(0f, 0f, 0f);
    var p2 = new Vector3(100f, 0f, 0f);
    var p3 = new Vector3(200f, 0f, 0f);
    var p4 = new Vector3(400f, 0f, 0f);

    _graph.AddOrUpdateStation(new VehicleStationData("s1", "Powered Hub", p1, 0f, "net_alpha", "default", Vector3.zero), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("s2", "Outpost", p2, 0f, "", "default", Vector3.zero), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("s3", "Remote Dock", p3, 0f, "net_beta", "default", Vector3.zero), out _);
    _graph.AddOrUpdateStation(new VehicleStationData("s4", "Isolated", p4, 0f, "net_isolated", "default", Vector3.zero), out _);

    // s1 -> s2 is One-Way; s2 <-> s3 is Bi-Directional
    Assert.That(_graph.AddOrUpdateLine("l12", "s1", "s2", MakePoles(p1, p2), out _, out _, null, false, RailLineDirectionMode.OneWay), Is.True);
    Assert.That(_graph.AddOrUpdateLine("l23", "s2", "s3", MakePoles(p2, p3), out _, out _, null, false, RailLineDirectionMode.BiDirectional), Is.True);

    // Directed reachability from s2 does NOT include s1 (since l12 is s1 -> s2 One-Way)
    var directedFromS2 = _graph.GetReachableStations("s2");
    Assert.That(directedFromS2, Does.Not.Contain("s1"));
    Assert.That(directedFromS2, Does.Contain("s3"));

    // Undirected network from s2 includes s1, s2, s3 (and NOT isolated s4)
    var connectedFromS2 = _graph.GetConnectedNetworkStations("s2");
    Assert.That(connectedFromS2, Is.EquivalentTo(new[] { "s1", "s2", "s3" }));

    // Unpowered s2 sees both net_alpha (across One-Way) and net_beta (across Bi-Directional)
    var netsFromS2 = _graph.GetConnectedPowerNetworkIds("s2");
    Assert.That(netsFromS2, Is.EquivalentTo(new[] { "net_alpha", "net_beta" }));

    // Powered s3 prioritizes its own local net_beta first, then net_alpha
    var netsFromS3 = _graph.GetConnectedPowerNetworkIds("s3");
    Assert.That(netsFromS3[0], Is.EqualTo("net_beta"));
    Assert.That(netsFromS3, Does.Contain("net_alpha"));
    Assert.That(netsFromS3, Does.Not.Contain("net_isolated"));

    // Unknown or empty station IDs return empty collections
    Assert.That(_graph.GetConnectedNetworkStations(""), Is.Empty);
    Assert.That(_graph.GetConnectedNetworkStations("missing"), Is.Empty);
    Assert.That(_graph.GetConnectedPowerNetworkIds(""), Is.Empty);
    Assert.That(_graph.GetConnectedPowerNetworkIds("missing"), Is.Empty);
  }
}
