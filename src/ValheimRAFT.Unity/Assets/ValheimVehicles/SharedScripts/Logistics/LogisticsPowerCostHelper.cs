using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Logistics
{
  public readonly struct LogisticsStorageDeduction
  {
    public readonly int StorageIndex;
    public readonly float Amount;

    public LogisticsStorageDeduction(int storageIndex, float amount)
    {
      StorageIndex = storageIndex;
      Amount = amount;
    }
  }

  /// <summary>
  /// Pure C# helper for evaluating Logistics Eitr transfer power requirements,
  /// planning deterministic deductions from connected power storages, and computing refunds.
  /// </summary>
  public static class LogisticsPowerCostHelper
  {
    private const float Epsilon = 1e-4f;

    public static float GetEffectiveTransferCost(LogisticsGlobalDefaults? defaults)
    {
      if (defaults == null || !defaults.RequireEitrPower)
      {
        return 0f;
      }

      var cost = defaults.EitrCostPerTransfer;
      if (float.IsNaN(cost) || float.IsInfinity(cost) || cost <= 0f)
      {
        return 0f;
      }

      return cost;
    }

    public static float GetEffectiveCollectorStackCost(LogisticsGlobalDefaults? defaults)
    {
      if (defaults == null || !defaults.RequireEitrPower)
      {
        return 0f;
      }

      var cost = defaults.CollectorEitrCostPerStack;
      if (float.IsNaN(cost) || float.IsInfinity(cost) || cost <= 0f)
      {
        return 0f;
      }

      return cost;
    }

    /// <summary>
    /// Computes the total Eitr cost to pull one item stack from <paramref name="distanceMeters"/>
    /// away: base <c>CollectorEitrCostPerStack</c> plus <c>CollectorEitrCostPerMeter * distanceMeters</c>.
    /// </summary>
    public static float GetEffectiveCollectorPullCost(LogisticsGlobalDefaults? defaults, float distanceMeters)
    {
      if (defaults == null || !defaults.RequireEitrPower)
      {
        return 0f;
      }

      var baseCost = GetEffectiveCollectorStackCost(defaults);
      var perMeter = defaults.CollectorEitrCostPerMeter;
      if (float.IsNaN(perMeter) || float.IsInfinity(perMeter) || perMeter <= 0f)
      {
        return baseCost;
      }

      if (float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters) || distanceMeters <= 0f)
      {
        return baseCost;
      }

      return baseCost + perMeter * distanceMeters;
    }

    public static float SumAvailableEnergy(IReadOnlyList<float>? storageEnergies)
    {
      if (storageEnergies == null || storageEnergies.Count == 0)
      {
        return 0f;
      }

      var total = 0f;
      for (var i = 0; i < storageEnergies.Count; i++)
      {
        var energy = storageEnergies[i];
        if (!float.IsNaN(energy) && !float.IsInfinity(energy) && energy > 0f)
        {
          total += energy;
        }
      }

      return total;
    }

    /// <summary>
    /// Plans deductions from the provided storage energy list (highest-energy storage first).
    /// Returns true if total available energy satisfies <paramref name="requiredCost"/>.
    /// </summary>
    public static bool TryPlanNetworkDrain(
      IReadOnlyList<float>? storageEnergies,
      float requiredCost,
      List<LogisticsStorageDeduction> deductions)
    {
      if (deductions == null) throw new ArgumentNullException(nameof(deductions));
      deductions.Clear();

      if (float.IsNaN(requiredCost) || float.IsInfinity(requiredCost) || requiredCost <= 0f)
      {
        return true;
      }

      if (storageEnergies == null || storageEnergies.Count == 0)
      {
        return false;
      }

      var totalAvailable = SumAvailableEnergy(storageEnergies);
      if (totalAvailable + Epsilon < requiredCost)
      {
        return false;
      }

      var indices = new int[storageEnergies.Count];
      for (var i = 0; i < indices.Length; i++)
      {
        indices[i] = i;
      }

      // Sort descending by available energy (matching PowerSystemSimulator.SortStoragesByEnergy)
      Array.Sort(indices, (a, b) =>
      {
        var ea = SanitizeEnergy(storageEnergies[a]);
        var eb = SanitizeEnergy(storageEnergies[b]);
        var cmp = eb.CompareTo(ea);
        return cmp != 0 ? cmp : a.CompareTo(b);
      });

      var remaining = requiredCost;
      for (var i = 0; i < indices.Length && remaining > Epsilon; i++)
      {
        var idx = indices[i];
        var available = SanitizeEnergy(storageEnergies[idx]);
        if (available <= 0f) continue;

        var take = available >= remaining ? remaining : available;
        deductions.Add(new LogisticsStorageDeduction(idx, take));
        remaining -= take;
      }

      return remaining <= Epsilon;
    }

    /// <summary>
    /// Evaluates whether a transfer between source and destination crates is permitted
    /// under the current Eitr power configuration and plans the storage deductions.
    /// </summary>
    public static bool TrySelectAndPlanTransferDrain(
      IReadOnlyList<float>? sourceStorageEnergies,
      IReadOnlyList<float>? destStorageEnergies,
      bool sourceConnected,
      bool destConnected,
      LogisticsGlobalDefaults? defaults,
      out bool paidByDest,
      List<LogisticsStorageDeduction> deductions)
    {
      if (deductions == null) throw new ArgumentNullException(nameof(deductions));
      deductions.Clear();
      paidByDest = false;

      var requiredCost = GetEffectiveTransferCost(defaults);
      if (requiredCost <= 0f)
      {
        return true;
      }

      if (defaults != null && defaults.RequireBothCratesPowered && (!sourceConnected || !destConnected))
      {
        return false;
      }

      if (sourceConnected && TryPlanNetworkDrain(sourceStorageEnergies, requiredCost, deductions))
      {
        paidByDest = false;
        return true;
      }

      if (destConnected && TryPlanNetworkDrain(destStorageEnergies, requiredCost, deductions))
      {
        paidByDest = true;
        return true;
      }

      deductions.Clear();
      return false;
    }

    public static float ComputeRefundedEnergy(float currentEnergy, float capacity, float refundAmount)
    {
      var safeCurrent = SanitizeEnergy(currentEnergy);
      var safeRefund = SanitizeEnergy(refundAmount);
      var updated = safeCurrent + safeRefund;

      if (!float.IsNaN(capacity) && !float.IsInfinity(capacity) && capacity > 0f && updated > capacity)
      {
        return capacity;
      }

      return updated;
    }

    private static float SanitizeEnergy(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
      {
        return 0f;
      }

      return value;
    }
  }
}
