using ValheimVehicles.BepInExConfig;

namespace ValheimVehicles.Services;

public enum WaterDepthResolution
{
  Disabled,
  WaterFreeEverywhere,
  UseVehicleBounds,
  UseVanillaWater
}

/// <summary>
/// Pure decision helper for resolving how a character's water/liquid depth should be updated
/// based on UnderwaterAccessMode, vehicle onboarding, and WaterZoneController membership.
/// </summary>
public static class WaterZoneAccessCore
{
  public static float ResolveVehicleBoundsLiquidDepth(
    float vehicleBoundsDepth,
    float fallbackDepth)
  {
    if (float.IsNaN(vehicleBoundsDepth) || float.IsInfinity(vehicleBoundsDepth))
      return fallbackDepth;
    if (vehicleBoundsDepth > 0f)
      return vehicleBoundsDepth;
    return 0f;
  }

  public static WaterDepthResolution ResolveDepthMode(
    WaterConfig.UnderwaterAccessModeType mode,
    bool isOnVehicle,
    bool isInWaterZone)
  {
    switch (mode)
    {
      case WaterConfig.UnderwaterAccessModeType.Disabled:
        return WaterDepthResolution.Disabled;

      case WaterConfig.UnderwaterAccessModeType.Everywhere:
        return WaterDepthResolution.WaterFreeEverywhere;

      case WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly:
        return isInWaterZone
          ? WaterDepthResolution.WaterFreeEverywhere
          : WaterDepthResolution.Disabled;

      case WaterConfig.UnderwaterAccessModeType.OnboardOnly:
      case WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask:
        if (isInWaterZone)
          return WaterDepthResolution.WaterFreeEverywhere;
        if (isOnVehicle)
          return WaterDepthResolution.UseVehicleBounds;
        return WaterDepthResolution.UseVanillaWater;

      default:
        return WaterDepthResolution.Disabled;
    }
  }

  /// <summary>
  /// Determines whether a world-space point is considered dry (water-displaced)
  /// for piece placement (<c>Piece.m_noInWater</c>) and <c>WearNTear.IsUnderWater</c>.
  /// </summary>
  public static bool IsPointWaterDisplaced(
    WaterConfig.UnderwaterAccessModeType mode,
    bool isPointInsideWaterZone)
  {
    return mode switch
    {
      WaterConfig.UnderwaterAccessModeType.Disabled => false,
      WaterConfig.UnderwaterAccessModeType.Everywhere => true,
      WaterConfig.UnderwaterAccessModeType.OnboardOnly => isPointInsideWaterZone,
      WaterConfig.UnderwaterAccessModeType.OnboardOrWaterMask => isPointInsideWaterZone,
      WaterConfig.UnderwaterAccessModeType.DEBUG_WaterZoneOnly => isPointInsideWaterZone,
      _ => false
    };
  }

  /// <summary>
  /// Returns whether <c>Piece.m_noInWater</c> should still block placement at a given point.
  /// Returns <c>false</c> when the piece is not restricted or the point is inside a water-displaced zone.
  /// </summary>
  public static bool ShouldEnforceNoInWater(
    bool pieceNoInWater,
    WaterConfig.UnderwaterAccessModeType mode,
    bool isPointInsideWaterZone)
  {
    if (!pieceNoInWater) return false;
    return !IsPointWaterDisplaced(mode, isPointInsideWaterZone);
  }
}
