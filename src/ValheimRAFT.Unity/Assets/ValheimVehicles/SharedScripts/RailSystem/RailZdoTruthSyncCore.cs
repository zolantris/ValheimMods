using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# helpers that enforce ZDOs as the single source of truth for the
  /// Eitr Rail Network: prunes stations and pylon towers whose backing ZDOs no
  /// longer exist, and serializes/restores station-owned routes directly in ZDOs.
  /// </summary>
  public static class RailZdoTruthSyncCore
  {
    /// <summary>
    /// Removes any station from <paramref name="simulation"/> whose backing ZDO
    /// is no longer alive according to <paramref name="isStationZdoAlive"/>.
    /// Connected lines and affected cars are cleaned up via
    /// <see cref="RailNetworkSimulationCore.RemoveStationAndResetAffectedCars"/>.
    /// </summary>
    public static List<string> PruneMissingStations(
      RailNetworkSimulationCore simulation,
      Func<string, bool> isStationZdoAlive,
      long nowTicks)
    {
      var removed = new List<string>();
      if (simulation == null || isStationZdoAlive == null) return removed;

      var candidates = new List<string>(simulation.Graph.Stations.Count);
      foreach (var stationId in simulation.Graph.Stations.Keys)
        if (!isStationZdoAlive(stationId))
          candidates.Add(stationId);

      for (var i = 0; i < candidates.Count; i++)
      {
        var stationId = candidates[i];
        if (simulation.RemoveStationAndResetAffectedCars(stationId, nowTicks))
          removed.Add(stationId);
      }

      return removed;
    }

    /// <summary>
    /// Removes any pylon tower from <paramref name="simulation"/> whose backing ZDO
    /// is no longer alive according to <paramref name="isPoleZdoAlive"/>.
    /// </summary>
    public static List<string> PruneMissingPylonTowers(
      RailNetworkSimulationCore simulation,
      Func<string, bool> isPoleZdoAlive,
      long nowTicks)
    {
      var removed = new List<string>();
      if (simulation == null || isPoleZdoAlive == null) return removed;

      var candidates = new List<RailPylonTowerData>();
      foreach (var pole in simulation.PylonTowers.Values)
        if (pole != null && !isPoleZdoAlive(pole.PoleId))
          candidates.Add(pole);

      for (var i = 0; i < candidates.Count; i++)
      {
        var pole = candidates[i];
        if (simulation.RemovePylonTowerAtPosition(pole.Position, 0.5f, nowTicks))
          removed.Add(pole.PoleId);
      }

      return removed;
    }

    /// <summary>
    /// Collects all lines owned by <paramref name="stationId"/> (where
    /// <see cref="RailLineData.StationAId"/> equals <paramref name="stationId"/>)
    /// and serializes them for storage on that station's ZDO.
    /// Returns an empty string when the station owns no lines.
    /// </summary>
    public static string SerializeStationOwnedLines(
      RailNetworkSimulationCore simulation,
      string stationId,
      Func<List<RailLineData>, string> serializer)
    {
      if (simulation == null || string.IsNullOrEmpty(stationId) || serializer == null)
        return string.Empty;

      var owned = new List<RailLineData>();
      foreach (var line in simulation.Graph.Lines.Values)
      {
        if (line == null) continue;
        if (string.Equals(line.StationAId, stationId, StringComparison.Ordinal))
          owned.Add(line);
      }

      if (owned.Count == 0) return string.Empty;
      return serializer(owned) ?? string.Empty;
    }

    /// <summary>
    /// Restores lines stored on <paramref name="stationId"/>'s ZDO into
    /// <paramref name="simulation"/>. Only lines whose endpoints both exist as
    /// live stations in <paramref name="simulation"/> are restored.
    /// </summary>
    public static int RestoreStationOwnedLines(
      RailNetworkSimulationCore simulation,
      string stationId,
      string rawPayload,
      Func<string, List<RailLineData>?> deserializer)
    {
      if (simulation == null || string.IsNullOrEmpty(stationId) ||
          string.IsNullOrWhiteSpace(rawPayload) || deserializer == null)
        return 0;

      List<RailLineData>? lines;
      try
      {
        lines = deserializer(rawPayload);
      }
      catch
      {
        return 0;
      }

      if (lines == null || lines.Count == 0) return 0;

      var restored = 0;
      for (var i = 0; i < lines.Count; i++)
      {
        var line = lines[i];
        if (line == null || string.IsNullOrEmpty(line.LineId)) continue;
        if (!string.Equals(line.StationAId, stationId, StringComparison.Ordinal)) continue;
        if (string.IsNullOrEmpty(line.StationBId)) continue;
        if (!simulation.Graph.TryGetStation(line.StationAId, out _)) continue;
        if (!simulation.Graph.TryGetStation(line.StationBId, out _)) continue;
        if (simulation.Graph.Lines.ContainsKey(line.LineId)) continue;

        if (simulation.Graph.AddOrUpdateLine(
              line.LineId,
              line.StationAId,
              line.StationBId,
              line.PylonTowers,
              out _,
              out _,
              line.ColorHex,
              line.IsRemoteBuilt,
              line.DirectionMode))
          restored++;
      }

      return restored;
    }
  }
}
