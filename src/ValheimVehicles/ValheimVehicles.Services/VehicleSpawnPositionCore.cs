using System;

namespace ValheimVehicles.Services;

public static class VehicleSpawnPositionCore
{
  public static bool TryResolveSafeY(float desiredY, float groundY, float clearance, out float safeY)
  {
    safeY = desiredY;
    if (!IsFinite(desiredY) || !IsFinite(groundY) || !IsFinite(clearance) || clearance < 0f)
    {
      return false;
    }

    var minimumY = groundY + clearance;
    safeY = desiredY < minimumY ? minimumY : desiredY;
    return true;
  }

  private static bool IsFinite(float value)
  {
    return !float.IsNaN(value) && !float.IsInfinity(value);
  }
}
