using UnityEngine;

namespace ValheimVehicles.SharedScripts
{
  public static class SwivelInterpolationCore
  {
    public const float MinSpeed = 1f;
    public const float MaxSpeed = 100f;
    public const float DefaultSpeed = 10f;

    public static float Normalize(float speed)
    {
      if (float.IsNaN(speed) || float.IsInfinity(speed) || speed <= 0f) return DefaultSpeed;

      return Mathf.Clamp(speed, MinSpeed, MaxSpeed);
    }
  }
}