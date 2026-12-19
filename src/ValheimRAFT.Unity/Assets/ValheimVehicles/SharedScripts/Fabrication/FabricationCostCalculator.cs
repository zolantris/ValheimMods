using System;
using System.Collections.Generic;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  /// <summary>
  /// Pure C# calculator that aggregates per-prefab Piece.m_resources and power requirements
  /// for a vehicle blueprint. Runs server-side as the authoritative cost source.
  /// </summary>
  public static class FabricationCostCalculator
  {
    public static FabricationPlanSummary ComputePlanSummary(
      string blueprintHash,
      string vehicleName,
      string vehicleVariant,
      IReadOnlyList<FabricationPieceDescriptor> pieces,
      Func<string, IReadOnlyList<FabricationRecipeRequirement>> lookupPrefabRequirements,
      FabricationPowerConfig powerConfig)
    {
      if (lookupPrefabRequirements == null)
      {
        throw new ArgumentNullException(nameof(lookupPrefabRequirements));
      }

      var summary = new FabricationPlanSummary
      {
        BlueprintHash = blueprintHash ?? string.Empty,
        VehicleName = string.IsNullOrWhiteSpace(vehicleName) ? "Unnamed Vehicle" : vehicleName.Trim(),
        VehicleVariant = vehicleVariant ?? string.Empty,
        TotalPieceCount = pieces?.Count ?? 0
      };

      if (pieces == null || pieces.Count == 0)
      {
        summary.RequiredPowerEitr = 0f;
        summary.RequiredCoalFallback = 0;
        return summary;
      }

      var complexPieceCount = 0;

      for (var i = 0; i < pieces.Count; i++)
      {
        var piece = pieces[i];
        var prefabName = piece.PrefabName;
        if (string.IsNullOrWhiteSpace(prefabName))
        {
          continue;
        }

        if (summary.PrefabCounts.TryGetValue(prefabName, out var existingPrefabCount))
        {
          summary.PrefabCounts[prefabName] = existingPrefabCount + 1;
        }
        else
        {
          summary.PrefabCounts[prefabName] = 1;
        }

        if (FabricationPieceSorter.ClassifyTier(piece) == FabricationPieceTier.Complex)
        {
          complexPieceCount++;
        }

        var requirements = lookupPrefabRequirements(prefabName);
        if (requirements == null)
        {
          continue;
        }

        for (var r = 0; r < requirements.Count; r++)
        {
          var req = requirements[r];
          if (string.IsNullOrWhiteSpace(req.ResourceId) || req.Amount <= 0)
          {
            continue;
          }

          if (summary.ResourceCosts.TryGetValue(req.ResourceId, out var existingAmount))
          {
            summary.ResourceCosts[req.ResourceId] = existingAmount + req.Amount;
          }
          else
          {
            summary.ResourceCosts[req.ResourceId] = req.Amount;
          }
        }
      }

      var baseEitr = powerConfig.BaseEitrCost > 0f ? powerConfig.BaseEitrCost : 0f;
      var perPieceEitr = powerConfig.EitrPerPiece > 0f ? powerConfig.EitrPerPiece : 0f;
      var perComplexEitr = powerConfig.EitrPerComplexPiece > 0f ? powerConfig.EitrPerComplexPiece : 0f;
      var totalEitr = baseEitr + pieces.Count * perPieceEitr + complexPieceCount * perComplexEitr;

      summary.RequiredPowerEitr = (float)Math.Ceiling(totalEitr);
      summary.RequiredCoalFallback = powerConfig.AllowCoalFallback && powerConfig.CoalPerEitrUnit > 0f
        ? (int)Math.Ceiling(summary.RequiredPowerEitr * powerConfig.CoalPerEitrUnit)
        : 0;

      return summary;
    }

    public static bool HasAllResources(
      IReadOnlyDictionary<string, int> requiredResources,
      IReadOnlyDictionary<string, int> availableResources)
    {
      if (requiredResources == null || requiredResources.Count == 0)
      {
        return true;
      }

      if (availableResources == null)
      {
        return false;
      }

      foreach (var kvp in requiredResources)
      {
        if (kvp.Value <= 0)
        {
          continue;
        }

        if (!availableResources.TryGetValue(kvp.Key, out var have) || have < kvp.Value)
        {
          return false;
        }
      }

      return true;
    }

    public static bool HasSufficientPower(
      FabricationPlanSummary summary,
      float availableNetworkEitr,
      int availableCoal,
      bool allowCoalFallback)
    {
      if (summary == null || summary.RequiredPowerEitr <= 0f)
      {
        return true;
      }

      if (availableNetworkEitr >= summary.RequiredPowerEitr)
      {
        return true;
      }

      return allowCoalFallback && summary.RequiredCoalFallback > 0 && availableCoal >= summary.RequiredCoalFallback;
    }
  }
}
