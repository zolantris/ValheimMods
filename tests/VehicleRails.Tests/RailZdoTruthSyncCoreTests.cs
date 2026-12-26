using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests;

[TestFixture]
public class RailZdoTruthSyncCoreTests
{
  private RailNetworkSimulationCore _sim = null!;

  [SetUp]
  public void SetUp()
  {
    _sim = new RailNetworkSimulationCore();
    _sim.Graph.MinPylonTowersPerLine = 2;
    _sim.Graph.MaxPoleSpacing = 120f;
  }

  [Test]
  public void PruneMissingStations_RemovesOnlyStationsWithoutLiveZdo_AndCleansLines()
  {
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("st_live", "Live Port", new Vector3(0f, 0f, 0f)), out _);
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("st_dead_1", "Blah", new Vector3(20f, 0f, 0f)), out _);
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("st_dead_2", "Elder Bluff", new Vector3(40f, 0f, 0f)), out _);

    var poles = new List<Vector3> { new(5f, 0f, 0f), new(15f, 0f, 0f) };
    Assert.That(_sim.Graph.AddOrUpdateLine("line_1", "st_live", "st_dead_1", poles, out _, out _), Is.True);

    var liveZdos = new HashSet<string>(StringComparer.Ordinal) { "st_live" };
    var removed = RailZdoTruthSyncCore.PruneMissingStations(_sim, id => liveZdos.Contains(id), 1000L);

    Assert.That(removed, Is.EquivalentTo(new[] { "st_dead_1", "st_dead_2" }));
    Assert.That(_sim.Graph.Stations.Count, Is.EqualTo(1));
    Assert.That(_sim.Graph.Stations.ContainsKey("st_live"), Is.True);
    Assert.That(_sim.Graph.Lines.Count, Is.EqualTo(0));
  }

  [Test]
  public void PruneMissingStations_HandlesNullInputs()
  {
    Assert.That(RailZdoTruthSyncCore.PruneMissingStations(null!, _ => false, 0L), Is.Empty);
    Assert.That(RailZdoTruthSyncCore.PruneMissingStations(_sim, null!, 0L), Is.Empty);
  }

  [Test]
  public void PruneMissingPylonTowers_RemovesOnlyPolesWithoutLiveZdo()
  {
    _sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("pole_live", new Vector3(10f, 0f, 0f), "line_1"));
    _sim.RegisterOrUpdatePylonTower(new RailPylonTowerData("pole_dead", new Vector3(30f, 0f, 0f), "line_1"));

    var liveZdos = new HashSet<string>(StringComparer.Ordinal) { "pole_live" };
    var removed = RailZdoTruthSyncCore.PruneMissingPylonTowers(_sim, id => liveZdos.Contains(id), 2000L);

    Assert.That(removed, Is.EquivalentTo(new[] { "pole_dead" }));
    Assert.That(_sim.PylonTowers.Count, Is.EqualTo(1));
    Assert.That(_sim.PylonTowers.ContainsKey("pole_live"), Is.True);
  }

  [Test]
  public void PruneMissingPylonTowers_HandlesNullInputs()
  {
    Assert.That(RailZdoTruthSyncCore.PruneMissingPylonTowers(null!, _ => false, 0L), Is.Empty);
    Assert.That(RailZdoTruthSyncCore.PruneMissingPylonTowers(_sim, null!, 0L), Is.Empty);
  }

  [Test]
  public void SerializeAndRestoreStationOwnedLines_RoundTripsValidLines_AndSkipsDeadEndpoints()
  {
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("st_a", "Alpha", new Vector3(0f, 0f, 0f)), out _);
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("st_b", "Beta", new Vector3(30f, 0f, 0f)), out _);
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("st_c", "Gamma", new Vector3(60f, 0f, 0f)), out _);

    var polesAb = new List<Vector3> { new(10f, 0f, 0f), new(20f, 0f, 0f) };
    var polesAc = new List<Vector3> { new(20f, 0f, 0f), new(40f, 0f, 0f) };
    Assert.That(_sim.Graph.AddOrUpdateLine("line_ab", "st_a", "st_b", polesAb, out _, out _, "#112233", true,
      RailLineDirectionMode.OneWay), Is.True);
    Assert.That(_sim.Graph.AddOrUpdateLine("line_ac", "st_a", "st_c", polesAc, out _, out _), Is.True);

    // Station B owns no lines (it is StationBId, not StationAId).
    var emptyPayload = RailZdoTruthSyncCore.SerializeStationOwnedLines(
      _sim, "st_b", lines => RailJsonSerializer.Serialize(lines, false));
    Assert.That(emptyPayload, Is.EqualTo(string.Empty));

    // Station A owns both line_ab and line_ac.
    var payload = RailZdoTruthSyncCore.SerializeStationOwnedLines(
      _sim, "st_a", lines => RailJsonSerializer.Serialize(lines, false));
    Assert.That(payload, Is.Not.Empty);

    // Simulate server restart where st_c was destroyed (only st_a and st_b ZDOs exist).
    var restarted = new RailNetworkSimulationCore();
    restarted.Graph.MinPylonTowersPerLine = 2;
    restarted.Graph.MaxPoleSpacing = 120f;
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("st_a", "Alpha", new Vector3(0f, 0f, 0f)), out _);
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("st_b", "Beta", new Vector3(30f, 0f, 0f)), out _);

    var restoredCount = RailZdoTruthSyncCore.RestoreStationOwnedLines(
      restarted, "st_a", payload, RailJsonSerializer.Deserialize<List<RailLineData>>);

    Assert.That(restoredCount, Is.EqualTo(1));
    Assert.That(restarted.Graph.Lines.ContainsKey("line_ab"), Is.True);
    Assert.That(restarted.Graph.Lines.ContainsKey("line_ac"), Is.False);
    Assert.That(restarted.Graph.Lines["line_ab"].DirectionMode, Is.EqualTo(RailLineDirectionMode.OneWay));
    Assert.That(restarted.Graph.Lines["line_ab"].IsRemoteBuilt, Is.True);

    // Restoring again is idempotent (already exists).
    var secondRestore = RailZdoTruthSyncCore.RestoreStationOwnedLines(
      restarted, "st_a", payload, RailJsonSerializer.Deserialize<List<RailLineData>>);
    Assert.That(secondRestore, Is.EqualTo(0));
  }

  [Test]
  public void SerializeAndRestoreStationOwnedLines_HandlesInvalidAndNullInputs()
  {
    Assert.That(RailZdoTruthSyncCore.SerializeStationOwnedLines(null!, "st_a", _ => "x"), Is.EqualTo(string.Empty));
    Assert.That(RailZdoTruthSyncCore.SerializeStationOwnedLines(_sim, "", _ => "x"), Is.EqualTo(string.Empty));
    Assert.That(RailZdoTruthSyncCore.SerializeStationOwnedLines(_sim, "st_a", null!), Is.EqualTo(string.Empty));

    Assert.That(RailZdoTruthSyncCore.RestoreStationOwnedLines(null!, "st_a", "[]", _ => new List<RailLineData>()), Is.EqualTo(0));
    Assert.That(RailZdoTruthSyncCore.RestoreStationOwnedLines(_sim, "", "[]", _ => new List<RailLineData>()), Is.EqualTo(0));
    Assert.That(RailZdoTruthSyncCore.RestoreStationOwnedLines(_sim, "st_a", "   ", _ => new List<RailLineData>()), Is.EqualTo(0));
    Assert.That(RailZdoTruthSyncCore.RestoreStationOwnedLines(_sim, "st_a", "[]", null!), Is.EqualTo(0));
    Assert.That(RailZdoTruthSyncCore.RestoreStationOwnedLines(_sim, "st_a", "bad", _ => throw new InvalidOperationException("bad json")), Is.EqualTo(0));
    Assert.That(RailZdoTruthSyncCore.RestoreStationOwnedLines(_sim, "st_a", "[]", _ => null), Is.EqualTo(0));
    Assert.That(RailZdoTruthSyncCore.RestoreStationOwnedLines(_sim, "st_a", "[]", _ => new List<RailLineData>()), Is.EqualTo(0));

    // Entries with mismatched owner, missing LineId, or missing StationBId are skipped.
    var badLines = new List<RailLineData>
    {
      null!,
      new() { LineId = "", StationAId = "st_a", StationBId = "st_b" },
      new() { LineId = "l1", StationAId = "other", StationBId = "st_b" },
      new() { LineId = "l2", StationAId = "st_a", StationBId = "" },
      new() { LineId = "l3", StationAId = "st_a", StationBId = "st_b" }
    };
    Assert.That(RailZdoTruthSyncCore.RestoreStationOwnedLines(_sim, "st_a", "payload", _ => badLines), Is.EqualTo(0));
  }

  [Test]
  public void RailZdoVars_NewPersistenceKeys_UseCanonicalPrefix()
  {
    Assert.That(RailZdoVars.HasCanonicalPrefix(RailZdoVars.RailStationLines), Is.True);
    Assert.That(RailZdoVars.HasCanonicalPrefix(RailZdoVars.RailStationNetworkId), Is.True);
    Assert.That(RailZdoVars.HasCanonicalPrefix(RailZdoVars.RailCarSchedule), Is.True);
    Assert.That(RailZdoVars.HasCanonicalPrefix(RailZdoVars.RailCarScheduleEnabled), Is.True);
    Assert.That(RailZdoVars.HasCanonicalPrefix(RailZdoVars.RailCarSubscribedNetworkId), Is.True);
    Assert.That(RailZdoVars.HasCanonicalPrefix(RailZdoVars.RailCarTripState), Is.True);
    Assert.That(RailZdoVars.HasCanonicalPrefix("VV_Legacy"), Is.False);
    Assert.That(RailZdoVars.HasCanonicalPrefix(""), Is.False);
  }

  [Test]
  public void SerializeAndRestoreStationOwnedLines_BiDirectionalReversedOrder_PersistsOnCanonicalOwner()
  {
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("st_a", "Alpha", new Vector3(0f, 0f, 0f)), out _);
    _sim.Graph.AddOrUpdateStation(new VehicleStationData("st_b", "Beta", new Vector3(60f, 0f, 0f)), out _);

    var poles = new List<Vector3> { new(40f, 0f, 0f), new(20f, 0f, 0f) };
    // Connecting from st_b -> st_a as Bi-Directional canonicalizes StationAId to st_a.
    Assert.That(_sim.Graph.AddOrUpdateLine("line_ba", "st_b", "st_a", poles, out var createdLine, out _), Is.True);
    Assert.That(createdLine, Is.Not.Null);
    Assert.That(createdLine!.StationAId, Is.EqualTo("st_a"));

    // Persisting the canonical owner (st_a) saves the line; st_b owns nothing.
    var payloadA = RailZdoTruthSyncCore.SerializeStationOwnedLines(
      _sim, createdLine.StationAId, lines => RailJsonSerializer.Serialize(lines, false));
    var payloadB = RailZdoTruthSyncCore.SerializeStationOwnedLines(
      _sim, "st_b", lines => RailJsonSerializer.Serialize(lines, false));
    Assert.That(payloadA, Is.Not.Empty);
    Assert.That(payloadB, Is.EqualTo(string.Empty));

    // Reload on a fresh server instance and confirm the route survives.
    var restarted = new RailNetworkSimulationCore();
    restarted.Graph.MinPylonTowersPerLine = 2;
    restarted.Graph.MaxPoleSpacing = 120f;
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("st_a", "Alpha", new Vector3(0f, 0f, 0f)), out _);
    restarted.Graph.AddOrUpdateStation(new VehicleStationData("st_b", "Beta", new Vector3(60f, 0f, 0f)), out _);

    var restored = RailZdoTruthSyncCore.RestoreStationOwnedLines(
      restarted, "st_a", payloadA, RailJsonSerializer.Deserialize<List<RailLineData>>);
    Assert.That(restored, Is.EqualTo(1));
    Assert.That(restarted.Graph.Lines.ContainsKey("line_ba"), Is.True);
  }
}
