using ValheimVehicles.SharedScripts;
using PowerSystem.SharedScripts;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle


using System;
using System.Collections.Generic;
using UnityEngine;
using Zolantris.ModUtils.Power;

#if !TEST
using Zolantris.ModUtils;
#endif

namespace PowerSystem.Compute
{
  // ReSharper disable once PartialTypeWithSinglePart
  public partial class PowerConsumerData : PowerSystemComputeData
  {
    public static class PowerConsumerBaseValues
    {
      public static float LandVehicleEngine = 1f;
      public static float WaterVehicleEngine = 1f;
      public static float AirVehicleEngine = 1f;
      public static float Swivel = 0.1f;
    }

    public const float DefaultMaxTransferRatePerSecond = 5f;
    public static float MaxTransferRatePerSecondDefault = DefaultMaxTransferRatePerSecond;

    private float _basePowerConsumption;
    private float powerNone = 0f;
    private float powerLow = 1f;
    private float powerMedium = 10f;
    private float powerHigh = 20f;
    private PowerIntensityLevel powerIntensityLevel = PowerIntensityLevel.Low;
    public float MaxTransferRatePerSecond = MaxTransferRatePerSecondDefault;

    public PowerIntensityLevel PowerIntensityLevel => powerIntensityLevel;

    public bool IsDemanding = false; // a value set when the consumer is requesting for power
    // method meant for client when pressing activators to prevent activation
    public Func<float, bool> CanRunConsumerForDeltaTime = (_) => true;

    public PowerConsumerData() {}

    private static readonly Dictionary<int, Func<float>> _registeredVariantProviders = new();
    private static readonly int SwivelHash = PowerPrefabNames.GetStableHashCode("ValheimVehicles_Swivel");
    private static readonly int LandVehicleHash = PowerPrefabNames.GetStableHashCode("ValheimVehicles_VehicleLand");
    private static readonly int WaterVehicleHash = PowerPrefabNames.GetStableHashCode("ValheimVehicles_WaterVehicleShip");

    public static void RegisterConsumerBasePower(int prefabHash, Func<float> provider)
    {
      if (prefabHash == 0 || provider == null) return;
      _registeredVariantProviders[prefabHash] = provider;
    }

    public static void ClearRegisteredConsumerBasePower()
    {
      _registeredVariantProviders.Clear();
    }

    public static float GetVariant(int prefabHash)
    {
      if (prefabHash == 0)
      {
        return 0f;
      }

      if (_registeredVariantProviders.TryGetValue(prefabHash, out var provider))
      {
        return provider();
      }

      if (prefabHash == SwivelHash)
      {
        return PowerConsumerBaseValues.Swivel;
      }

      if (prefabHash == LandVehicleHash)
      {
        return PowerConsumerBaseValues.LandVehicleEngine;
      }

      if (prefabHash == WaterVehicleHash)
      {
        return PowerConsumerBaseValues.WaterVehicleEngine;
      }

      // unexpected
      LoggerProvider.LogError($"Unknown PowerConsumerBaseValue: for prefab hash <{prefabHash}>");
      return 1f;
    }

    public void UpdatePowerConsumptionValues(float val)
    {
      powerHigh = val * 4;
      powerMedium = val * 2;
      powerLow = val;
      powerNone = 0f;
    }

    public float GetRequestedEnergy(float deltaTime)
    {
      if (!IsDemanding || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f) return 0f;
      return GetWattsForLevel(powerIntensityLevel) * deltaTime;
    }

    public static PowerIntensityLevel GetPowerIntensityFromPrefab(int powerIntensity)
    {
      return GetPowerIntensityFromPrefab((PowerIntensityLevel)powerIntensity);
    }
    public static PowerIntensityLevel GetPowerIntensityFromPrefab(PowerIntensityLevel powerIntensity)
    {
      if (powerIntensity == PowerIntensityLevel.None) return PowerIntensityLevel.Low;
      return powerIntensity;
    }

    public float BasePowerConsumption => _basePowerConsumption;

    public void SetPowerIntensity(PowerIntensityLevel level)
    {
      if (powerIntensityLevel == level) return;
      MarkDirty(PowerZdoVars.PowerSystem_Intensity_Level);
      powerIntensityLevel = level;
    }

    public void UpdateBasePowerConsumption()
    {
      var previous = _basePowerConsumption;
      _basePowerConsumption = GetVariant(PrefabHash);
      if (!Mathf.Approximately(_basePowerConsumption, previous))
      {
        UpdatePowerConsumptionValues(_basePowerConsumption);
        MarkDirty(PowerZdoVars.PowerSystem_BasePowerConsumption);
      }
    }

    public void SetDemandState(bool val)
    {
      IsDemanding = val;
      MarkDirty(PowerZdoVars.PowerSystem_IsDemanding);
    }

    private float GetWattsForLevel(PowerIntensityLevel level)
    {
      var watts = level switch
      {
        PowerIntensityLevel.Low => powerLow,
        PowerIntensityLevel.Medium => powerMedium,
        PowerIntensityLevel.High => powerHigh,
        _ => powerNone
      };

      if (float.IsNaN(watts) || float.IsInfinity(watts) || watts <= 0f)
      {
        return 0f;
      }

      var maxRate = MaxTransferRatePerSecond;
      if (!float.IsNaN(maxRate) && !float.IsInfinity(maxRate) && maxRate > 0f && watts > maxRate)
      {
        return maxRate;
      }

      return watts;
    }
  }
}