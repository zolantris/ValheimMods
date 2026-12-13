using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure layout result describing local positions for the rail vehicle's
  /// procedurally tiled iron floor plates and flanking left/right rail thrusters.
  /// </summary>
  public sealed class RailChassisLayout
  {
    public int PlateColumns { get; set; }
    public int PlateRows { get; set; }
    public int ThrusterRows { get; set; }
    public float CenterX { get; set; }
    public float CenterZ { get; set; }
    public float BottomY { get; set; }
    public List<Vector3> PlateLocalPositions { get; } = new();
    public List<Vector3> LeftThrusterLocalPositions { get; } = new();
    public List<Vector3> RightThrusterLocalPositions { get; } = new();

    public float TotalWidth => PlateColumns * RailChassisLayoutCalculator.PlateSizeX +
                               2f * RailChassisLayoutCalculator.ThrusterSizeX;

    public float TotalLength => ThrusterRows * RailChassisLayoutCalculator.ThrusterSizeZ;
  }

  /// <summary>
  /// Pure C# calculator for sizing and centering the rail vehicle bottom chassis
  /// (4x4 iron plates flanked by 1x1x8 left/right rail thrusters) to fit vehicle bounds.
  /// </summary>
  public static class RailChassisLayoutCalculator
  {
    public const float PlateSizeX = 4f;
    public const float PlateSizeZ = 4f;
    public const float ThrusterSizeX = 1f;
    public const float ThrusterSizeY = 1f;
    public const float ThrusterSizeZ = 8f;
    public const int PlatesPerThrusterLength = 2;

    public static RailChassisLayout Calculate(Bounds? localPieceBounds, float verticalOffset = 0f)
    {
      if (float.IsNaN(verticalOffset) || float.IsInfinity(verticalOffset))
      {
        verticalOffset = 0f;
      }

      var plateCols = 1;
      var thrusterRows = 1;
      var centerX = 0f;
      var centerZ = 0f;
      var bottomY = verticalOffset;

      if (localPieceBounds.HasValue && IsValidBounds(localPieceBounds.Value))
      {
        var bounds = localPieceBounds.Value;
        var width = Mathf.Max(0f, bounds.size.x);
        var length = Mathf.Max(0f, bounds.size.z);

        if (width > 0f || length > 0f)
        {
          plateCols = Mathf.Max(1, Mathf.RoundToInt(width / PlateSizeX));
          thrusterRows = Mathf.Max(1, Mathf.RoundToInt(length / ThrusterSizeZ));
          centerX = bounds.center.x;
          centerZ = bounds.center.z;
        }
      }

      var plateRows = thrusterRows * PlatesPerThrusterLength;

      var layout = new RailChassisLayout
      {
        PlateColumns = plateCols,
        PlateRows = plateRows,
        ThrusterRows = thrusterRows,
        CenterX = centerX,
        CenterZ = centerZ,
        BottomY = bottomY
      };

      var totalPlateWidth = plateCols * PlateSizeX;
      var totalPlateLength = plateRows * PlateSizeZ;
      // hull_floor_4x4_iron pivot is at its bottom-right corner (bird's-eye: +X, -Z),
      // so a plate at (px, y, pz) spans X: [px - 4, px] and Z: [pz, pz + 4].
      var plateStartX = centerX - totalPlateWidth * 0.5f + PlateSizeX;
      var plateStartZ = centerZ - totalPlateLength * 0.5f;

      for (var r = 0; r < plateRows; r++)
      {
        var z = plateStartZ + r * PlateSizeZ;
        for (var c = 0; c < plateCols; c++)
        {
          var x = plateStartX + c * PlateSizeX;
          layout.PlateLocalPositions.Add(new Vector3(x, bottomY, z));
        }
      }

      // RailThrusterLeft pivot is at its inner-right-top-back corner (X: [-1,0], Y: [-1,0], Z: [0,+8]).
      // RailThrusterRight pivot is at its inner-left-top-back corner (X: [0,+1], Y: [-1,0], Z: [0,+8]).
      var leftThrusterX = centerX - totalPlateWidth * 0.5f;
      var rightThrusterX = centerX + totalPlateWidth * 0.5f;
      var thrusterStartZ = centerZ - thrusterRows * ThrusterSizeZ * 0.5f;

      for (var t = 0; t < thrusterRows; t++)
      {
        var z = thrusterStartZ + t * ThrusterSizeZ;
        layout.LeftThrusterLocalPositions.Add(new Vector3(leftThrusterX, bottomY, z));
        layout.RightThrusterLocalPositions.Add(new Vector3(rightThrusterX, bottomY, z));
      }

      return layout;
    }

    private static bool IsValidBounds(Bounds bounds)
    {
      return IsFinite(bounds.center) && IsFinite(bounds.size);
    }

    private static bool IsFinite(Vector3 v)
    {
      return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
             !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
             !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
  }
}
