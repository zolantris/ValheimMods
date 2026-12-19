using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public static class RailRouteSafetyMath
  {
    public static bool RouteBoxIntersectsBounds(
      IReadOnlyList<Vector3> controlPoints,
      Vector3 vehicleSize,
      IReadOnlyList<Bounds> blockingBounds)
    {
      if (controlPoints == null || controlPoints.Count < 2 ||
          blockingBounds == null || blockingBounds.Count == 0)
      {
        return false;
      }

      for (var i = 0; i < controlPoints.Count - 1; i++)
      {
        var a = controlPoints[i];
        var b = controlPoints[i + 1];
        for (var j = 0; j < blockingBounds.Count; j++)
        {
          var expanded = blockingBounds[j];
          expanded.Expand(new Vector3(
            Mathf.Max(0f, vehicleSize.x), Mathf.Max(0f, vehicleSize.y), Mathf.Max(0f, vehicleSize.z)));
          if (SegmentIntersectsBounds(a, b, expanded))
          {
            return true;
          }
        }
      }

      return false;
    }

    private static bool SegmentIntersectsBounds(Vector3 a, Vector3 b, Bounds bounds)
    {
      var entry = 0f;
      var exit = 1f;
      for (var axis = 0; axis < 3; axis++)
      {
        var delta = b[axis] - a[axis];
        if (Mathf.Abs(delta) <= 0.000001f)
        {
          if (a[axis] < bounds.min[axis] || a[axis] > bounds.max[axis]) return false;
          continue;
        }
        var first = (bounds.min[axis] - a[axis]) / delta;
        var last = (bounds.max[axis] - a[axis]) / delta;
        if (first > last) (first, last) = (last, first);
        entry = Mathf.Max(entry, first);
        exit = Mathf.Min(exit, last);
        if (entry > exit) return false;
      }
      return true;
    }
  }
}
