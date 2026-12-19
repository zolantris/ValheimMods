using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public struct RailVisualPoleInstanceData
  {
    public string LineId;
    public int PoleIndex;
    public Vector3 Position;
    public Vector3 PrevPoint;
    public bool HasPrevPoint;
    public Vector3 NextPoint;
    public bool HasNextPoint;
    public string ColorHex;
  }

  /// <summary>
  /// Pure C# proximity selector for temporary visual pylon towers and Eitr guide beams.
  /// Avoids ZDO bloat by spawning visual poles only near players or active rail cars.
  /// </summary>
  public static class RailVisualPoleSelector
  {
    public static void CollectVisiblePoles(
      RailNetworkGraph? graph,
      IReadOnlyList<Vector3>? focusPositions,
      float renderRadius,
      List<RailVisualPoleInstanceData> results)
    {
      if (results == null) return;
      results.Clear();

      if (graph == null || focusPositions == null || focusPositions.Count == 0 || renderRadius <= 0f)
      {
        return;
      }

      var radiusSq = renderRadius * renderRadius;

      foreach (var line in graph.Lines.Values)
      {
        if (line.PylonTowers == null || line.PylonTowers.Count == 0) continue;
        if (!graph.TryGetStation(line.StationAId, out var stationA) || stationA == null) continue;
        if (!graph.TryGetStation(line.StationBId, out var stationB) || stationB == null) continue;

        var stationADockPos = stationA.GetDockWorldPosition();
        var stationBDockPos = stationB.GetDockWorldPosition();
        var poleCount = line.PylonTowers.Count;
        for (var i = 0; i < poleCount; i++)
        {
          var polePos = line.PylonTowers[i];
          if (!IsWithinAnyFocus(polePos, focusPositions, radiusSq)) continue;

          var nextPoint = i + 1 < poleCount ? line.PylonTowers[i + 1] : stationBDockPos;
          results.Add(new RailVisualPoleInstanceData
          {
            LineId = line.LineId,
            PoleIndex = i,
            Position = polePos,
            PrevPoint = i == 0 ? stationADockPos : line.PylonTowers[i - 1],
            HasPrevPoint = i == 0,
            NextPoint = nextPoint,
            HasNextPoint = true,
            ColorHex = line.ColorHex
          });
        }
      }
    }

    private static bool IsWithinAnyFocus(Vector3 point, IReadOnlyList<Vector3> focusPositions, float radiusSq)
    {
      for (var i = 0; i < focusPositions.Count; i++)
      {
        if ((point - focusPositions[i]).sqrMagnitude <= radiusSq)
        {
          return true;
        }
      }
      return false;
    }
  }
}
