using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure math helpers for <see cref="ValheimVehicles.Components.PierComponent"/>.
/// </summary>
public static class PierSegmentMath
{
  public static float ComputePierWorldY(float waterLevel, float baseOffset)
  {
    return waterLevel + baseOffset;
  }

  public static int ComputeSegmentCount(float furthestDistance, float segmentHeight)
  {
    if (furthestDistance <= 0f || segmentHeight <= 0f) return 0;
    return Mathf.CeilToInt(furthestDistance / segmentHeight);
  }

  public static Vector3 ComputeSegmentLocalPosition(int index, float segmentHeight)
  {
    return new Vector3(0f, -segmentHeight * (index + 1), 0f);
  }
}
