// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using UnityEngine;
using ValheimVehicles.SharedScripts.Modules;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Compute
{
  /// <summary>
  /// Pure simulation data for a PowerSystem Shield Generator piece.
  /// Shield Generators convert network Eitr energy into shield transfer capacity;
  /// more generators on a network increase maximum Eitr transfer rate into shields
  /// and increase maximum dome radius and shield integrity.
  /// </summary>
  // ReSharper disable once PartialTypeWithSinglePart
  public partial class PowerShieldGeneratorData : PowerSystemComputeData
  {
    public const float DefaultTransferRatePerSecond = 15f;
    public const float DefaultDomeRadiusBonus = 6f;
    public const float DefaultHealthCapacityBonus = 250f;

    public static float TransferRatePerSecondDefault = DefaultTransferRatePerSecond;
    public static float DomeRadiusBonusDefault = DefaultDomeRadiusBonus;
    public static float HealthCapacityBonusDefault = DefaultHealthCapacityBonus;

    public float TransferRatePerSecond = TransferRatePerSecondDefault;
    public float DomeRadiusBonus = DomeRadiusBonusDefault;
    public float HealthCapacityBonus = HealthCapacityBonusDefault;
    public float LastDeliveredEnergyPerSecond;
    public int ConnectedShieldCount;

    public PowerShieldGeneratorData()
    {
      OnPropertiesUpdate();
    }

    public void OnPropertiesUpdate()
    {
      TransferRatePerSecond = SanitizePositive(TransferRatePerSecondDefault, DefaultTransferRatePerSecond);
      DomeRadiusBonus = SanitizeNonNegative(DomeRadiusBonusDefault, DefaultDomeRadiusBonus);
      HealthCapacityBonus = SanitizeNonNegative(HealthCapacityBonusDefault, DefaultHealthCapacityBonus);
    }

    public void SetTransferRate(float transferRate)
    {
      var sanitized = SanitizeNonNegative(transferRate, 0f);
      if (Mathf.Approximately(TransferRatePerSecond, sanitized)) return;
      TransferRatePerSecond = sanitized;
      MarkDirty(PowerZdoVars.PowerSystem_ShieldTransferRate);
    }

    public float GetEffectiveTransferRatePerSecond()
    {
      if (!IsActive || !IsValid) return 0f;
      return SanitizeNonNegative(TransferRatePerSecond, 0f);
    }

    private static float SanitizePositive(float value, float fallback)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) return fallback;
      return value;
    }

    private static float SanitizeNonNegative(float value, float fallback)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f) return fallback;
      return MathX.Max(0f, value);
    }
  }
}
