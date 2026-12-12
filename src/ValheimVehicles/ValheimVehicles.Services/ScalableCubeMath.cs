using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure math helpers for <see cref="ValheimVehicles.Components.ScalableDoubleSidedCube"/>.
/// </summary>
public static class ScalableCubeMath
{
  public static Vector3 ResolveScaleFromZdo(Vector3 zdoScale, Vector3 currentRectangleSize)
  {
    return zdoScale != Vector3.one ? zdoScale : currentRectangleSize;
  }

  public static bool TryComputeWaterAlignedY(
    float cubeCenterY,
    float cubeScaleY,
    float waterHeight,
    out float alignedY)
  {
    var halfHeight = cubeScaleY * 0.5f;
    var bottom = cubeCenterY - halfHeight;
    var top = cubeCenterY + halfHeight;
    if (waterHeight < bottom || waterHeight > top)
    {
      alignedY = cubeCenterY;
      return false;
    }

    alignedY = waterHeight;
    return true;
  }

  public static float ResolveTargetWaterHeight(
    bool hasForcedHeight,
    float forcedMaxHeight,
    float dynamicWaterLevel)
  {
    return hasForcedHeight ? forcedMaxHeight : dynamicWaterLevel;
  }
}
