using UnityEngine;

namespace ValheimVehicles.Services;

/// <summary>
/// Pure sail furling and scaling math for <see cref="ValheimVehicles.Components.MastComponent"/>.
/// </summary>
public static class MastSailMath
{
  public static float ResolveEffectiveSailPosition(bool allowSailShrinking, float sailPosition)
  {
    return allowSailShrinking ? Mathf.Clamp01(sailPosition) : 1f;
  }

  public static Vector3 ComputeVanillaSailBottomPosition(
    Vector3 furledPosition,
    Vector3 midfurledPosition,
    Vector3 unfurledPosition,
    float effectivePosition)
  {
    var clamped = Mathf.Clamp01(effectivePosition);
    if (clamped < 0.5f)
    {
      return Vector3.Lerp(furledPosition, midfurledPosition, clamped * 2f);
    }

    return Vector3.Lerp(midfurledPosition, unfurledPosition, (clamped - 0.5f) * 2f);
  }

  public static bool ShouldUpdateBlendWeight(float currentWeight, float targetWeight)
  {
    return !Mathf.Approximately(currentWeight, targetWeight);
  }

  public static Vector3 ResolveLegacyCustomScale(bool allowSailShrinking, Vector3 customScale)
  {
    return allowSailShrinking ? customScale : Vector3.one;
  }
}
