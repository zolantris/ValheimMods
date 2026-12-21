using System;
using UnityEngine;

namespace ValheimVehicles.SharedScripts.RailSystem
{
  public struct RailFuelConfig
  {
    public bool RequireFuel;
    public bool RequireEitrForAutoTravel;
    public float WoodFuelPerMeter;
    public float EitrCostPerMeter;
    public float StationChargeRatePerSecond;
    public float BaseWoodItemFuelValue;

    public const float DefaultStationChargeRatePerSecond = 5f;

    public static RailFuelConfig Default => new()
    {
      RequireFuel = true,
      RequireEitrForAutoTravel = true,
      WoodFuelPerMeter = 0.05f,
      EitrCostPerMeter = 0.1f,
      StationChargeRatePerSecond = DefaultStationChargeRatePerSecond,
      BaseWoodItemFuelValue = 10f
    };
  }

  /// <summary>
  /// Two-tier fuel and Eitr power model for rail cars:
  /// - Local/manual travel can burn wood/coal in the onboard firebox or onboard Eitr.
  /// - Automated/remote dispatch requires onboard Eitr (charged at powered stations), unless overridden in config.
  /// </summary>
  public static class RailPowerAndFuelModel
  {
    public const float StartTripTolerance = 0.0001f;
    public const float ConsumeFuelTolerance = 0.001f;

    public static float GetWoodItemFuelMultiplier(string itemPrefabName)
    {
      if (string.IsNullOrWhiteSpace(itemPrefabName)) return 0f;

      if (string.Equals(itemPrefabName, "Wood", StringComparison.OrdinalIgnoreCase)) return 1.0f;
      if (string.Equals(itemPrefabName, "RoundLog", StringComparison.OrdinalIgnoreCase)) return 1.25f;
      if (string.Equals(itemPrefabName, "FineWood", StringComparison.OrdinalIgnoreCase)) return 1.5f;
      if (string.Equals(itemPrefabName, "Coal", StringComparison.OrdinalIgnoreCase)) return 2.0f;
      if (string.Equals(itemPrefabName, "YggdrasilWood", StringComparison.OrdinalIgnoreCase)) return 2.5f;
      if (string.Equals(itemPrefabName, "Blackwood", StringComparison.OrdinalIgnoreCase)) return 3.0f;

      // Any modded wood prefab containing "wood" still counts as basic fuel.
      if (itemPrefabName.IndexOf("wood", StringComparison.OrdinalIgnoreCase) >= 0) return 1.0f;

      return 0f;
    }

    public static float AddWoodFuel(RailCarState car, string itemPrefabName, int count, float baseWoodItemFuelValue)
    {
      if (car == null || count <= 0 || baseWoodItemFuelValue <= 0f) return 0f;

      var multiplier = GetWoodItemFuelMultiplier(itemPrefabName);
      if (multiplier <= 0f) return 0f;

      var remainingSpace = Mathf.Max(0f, car.LocalWoodCapacity - car.LocalWoodFuel);
      if (remainingSpace <= 0f) return 0f;

      var added = Mathf.Min(remainingSpace, count * baseWoodItemFuelValue * multiplier);
      car.LocalWoodFuel += added;
      return added;
    }

    public static float CalculateRequiredEitr(float distanceMeters, in RailFuelConfig config)
    {
      return Mathf.Max(0f, distanceMeters) * Mathf.Max(0f, config.EitrCostPerMeter);
    }

    public static float CalculateRequiredWood(float distanceMeters, in RailFuelConfig config)
    {
      return Mathf.Max(0f, distanceMeters) * Mathf.Max(0f, config.WoodFuelPerMeter);
    }

    public static bool CanStartTrip(
      RailCarState car,
      float tripDistanceMeters,
      bool isAutoDispatch,
      in RailFuelConfig config,
      out string failureReason)
    {
      if (car == null)
      {
        failureReason = "Rail car state is missing.";
        return false;
      }

      if (!config.RequireFuel || tripDistanceMeters <= 0f)
      {
        failureReason = string.Empty;
        return true;
      }

      var neededEitr = CalculateRequiredEitr(tripDistanceMeters, in config);
      var neededWood = CalculateRequiredWood(tripDistanceMeters, in config);

      if (isAutoDispatch && config.RequireEitrForAutoTravel)
      {
        if (car.OnboardEitr + StartTripTolerance >= neededEitr)
        {
          failureReason = string.Empty;
          return true;
        }

        failureReason = $"Automated travel requires {neededEitr:F1} Eitr (onboard: {car.OnboardEitr:F1}). Dock at an Eitr-powered station to recharge.";
        return false;
      }

      if (car.LocalWoodFuel + StartTripTolerance >= neededWood || car.OnboardEitr + StartTripTolerance >= neededEitr)
      {
        failureReason = string.Empty;
        return true;
      }

      failureReason = $"Insufficient fuel for {tripDistanceMeters:F0}m trip (need {neededWood:F1} wood fuel or {neededEitr:F1} Eitr).";
      return false;
    }

    /// <summary>
    /// Consumes onboard Eitr or local wood fuel for incremental travel distance.
    /// Returns false if the rail car ran out of fuel during this step.
    /// </summary>
    public static bool ConsumeForDistance(
      RailCarState car,
      float deltaMeters,
      bool isAutoDispatch,
      in RailFuelConfig config)
    {
      if (car == null) return false;
      if (!config.RequireFuel || deltaMeters <= 0f) return true;

      var eitrCost = CalculateRequiredEitr(deltaMeters, in config);
      var woodCost = CalculateRequiredWood(deltaMeters, in config);

      if (isAutoDispatch && config.RequireEitrForAutoTravel)
      {
        if (car.OnboardEitr > 0f && car.OnboardEitr + ConsumeFuelTolerance >= eitrCost)
        {
          car.OnboardEitr = Mathf.Max(0f, car.OnboardEitr - eitrCost);
          return true;
        }

        car.OnboardEitr = 0f;
        return false;
      }

      // Local / manual mode: burn local wood first, then fall back to onboard Eitr.
      if (car.LocalWoodFuel > 0f && car.LocalWoodFuel + ConsumeFuelTolerance >= woodCost)
      {
        car.LocalWoodFuel = Mathf.Max(0f, car.LocalWoodFuel - woodCost);
        return true;
      }

      if (car.OnboardEitr > 0f && car.OnboardEitr + ConsumeFuelTolerance >= eitrCost)
      {
        car.OnboardEitr = Mathf.Max(0f, car.OnboardEitr - eitrCost);
        return true;
      }

      car.LocalWoodFuel = 0f;
      return false;
    }

    /// <summary>
    /// Computes the maximum Eitr that can be transferred into a rail car during a single simulation tick.
    /// </summary>
    public static float ComputeMaxStationChargeTransfer(float deltaSeconds, in RailFuelConfig config)
    {
      if (float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds) || deltaSeconds <= 0f)
      {
        return 0f;
      }

      var rate = config.StationChargeRatePerSecond;
      if (float.IsNaN(rate) || float.IsInfinity(rate) || rate <= 0f)
      {
        return 0f;
      }

      return rate * deltaSeconds;
    }

    /// <summary>
    /// Tops up the rail car's onboard Eitr capacitor from a powered station using a shared per-tick transfer budget.
    /// Decrements <paramref name="remainingTransferBudget"/> by the transferred amount and returns it.
    /// </summary>
    public static float ChargeFromStationWithBudget(
      RailCarState car,
      float availableStationEnergy,
      ref float remainingTransferBudget)
    {
      if (car == null ||
          float.IsNaN(availableStationEnergy) || float.IsInfinity(availableStationEnergy) || availableStationEnergy <= 0f ||
          float.IsNaN(remainingTransferBudget) || float.IsInfinity(remainingTransferBudget) || remainingTransferBudget <= 0f)
      {
        return 0f;
      }

      var missingEitr = Mathf.Max(0f, car.OnboardEitrCapacity - car.OnboardEitr);
      if (missingEitr <= 0f) return 0f;

      var transferred = Mathf.Min(missingEitr, Mathf.Min(remainingTransferBudget, availableStationEnergy));
      car.OnboardEitr += transferred;
      remainingTransferBudget = Mathf.Max(0f, remainingTransferBudget - transferred);
      return transferred;
    }

    /// <summary>
    /// Tops up the rail car's onboard Eitr capacitor from a powered station.
    /// Returns the exact amount of energy drawn from the station's power network.
    /// </summary>
    public static float ChargeFromStation(
      RailCarState car,
      float availableStationEnergy,
      float deltaSeconds,
      in RailFuelConfig config)
    {
      var budget = ComputeMaxStationChargeTransfer(deltaSeconds, in config);
      if (budget <= 0f)
      {
        return 0f;
      }

      return ChargeFromStationWithBudget(car, availableStationEnergy, ref budget);
    }
  }
}
