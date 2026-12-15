using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  /// <summary>
  /// Pure C# math for repeating pylon_shaft segments downward from an ocean-placed
  /// pylon_tower until the seabed/terrain is reached.
  /// </summary>
  public static class RailPylonShaftMath
  {
    public const float DefaultShaftHeight = 4f;
    public const float DefaultMinDepthThreshold = 0.25f;
    public const int DefaultMaxSegments = 64;

    /// <summary>
    /// Computes how many extension shaft segments are needed below a pylon tower
    /// at <paramref name="towerY"/> to reach <paramref name="groundY"/>.
    /// Returns 0 when the tower is already on or below ground.
    /// </summary>
    public static int ComputeExtensionShaftCount(
      float towerY,
      float groundY,
      float shaftHeight = DefaultShaftHeight,
      float minDepthThreshold = DefaultMinDepthThreshold,
      int maxSegments = DefaultMaxSegments)
    {
      if (float.IsNaN(towerY) || float.IsInfinity(towerY) ||
          float.IsNaN(groundY) || float.IsInfinity(groundY) ||
          float.IsNaN(shaftHeight) || float.IsInfinity(shaftHeight) ||
          shaftHeight <= 0f || maxSegments <= 0)
      {
        return 0;
      }

      var safeThreshold = float.IsNaN(minDepthThreshold) || float.IsInfinity(minDepthThreshold)
        ? 0f
        : Mathf.Max(0f, minDepthThreshold);

      var depth = towerY - groundY;
      if (depth <= safeThreshold)
      {
        return 0;
      }

      var count = Mathf.CeilToInt(depth / shaftHeight);
      return Mathf.Clamp(count, 0, maxSegments);
    }

    /// <summary>
    /// Computes the local Y position for extension shaft segment <paramref name="index"/>
    /// stacked downward below <paramref name="topAnchorLocalY"/>.
    /// </summary>
    public static float ComputeExtensionShaftLocalY(
      int index,
      float topAnchorLocalY,
      float shaftHeight = DefaultShaftHeight)
    {
      if (index < 0 ||
          float.IsNaN(topAnchorLocalY) || float.IsInfinity(topAnchorLocalY) ||
          float.IsNaN(shaftHeight) || float.IsInfinity(shaftHeight) ||
          shaftHeight <= 0f)
      {
        return 0f;
      }

      return topAnchorLocalY - (index + 0.5f) * shaftHeight;
    }
  }
}
