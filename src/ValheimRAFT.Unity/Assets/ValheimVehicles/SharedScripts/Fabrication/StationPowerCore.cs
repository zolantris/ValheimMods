using System;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  /// <summary>
  /// Pure C# 9.0 solver for Vehicle Station power costs, priority resolution,
  /// Surtling Core charging, deduction, and dismantle refund math.
  /// Coal fallback is intentionally not supported.
  /// </summary>
  public static class StationPowerCore
  {
    private const float Epsilon = 0.001f;

    public static float SanitizeNonNegative(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
      {
        return 0f;
      }

      return value;
    }

    public static float ComputeBuildPowerCost(int pieceCount, int complexPieceCount, FabricationPowerConfig config)
    {
      if (pieceCount <= 0)
      {
        return 0f;
      }

      var safeComplex = complexPieceCount > 0 ? complexPieceCount : 0;
      var baseCost = SanitizeNonNegative(config.BaseEitrCost);
      var perPiece = SanitizeNonNegative(config.EitrPerPiece);
      var perComplex = SanitizeNonNegative(config.EitrPerComplexPiece);
      var total = baseCost + pieceCount * perPiece + safeComplex * perComplex;
      return (float)Math.Ceiling(total);
    }

    public static float ComputeScrapPowerCost(int pieceCount, int complexPieceCount, FabricationPowerConfig config)
    {
      if (!config.RequirePowerForScrap || pieceCount <= 0)
      {
        return 0f;
      }

      var rawBuildCost = ComputeBuildPowerCost(pieceCount, complexPieceCount, config);
      var multiplier = SanitizeNonNegative(config.ScrapPowerMultiplier);
      var minCost = SanitizeNonNegative(config.MinScrapPowerCost);
      var scaled = Math.Max(minCost, rawBuildCost * multiplier);
      return (float)Math.Ceiling(scaled);
    }

    public static StationPowerEvaluation EvaluatePower(
      float requiredEnergy,
      bool isPowerSystemActive,
      float availableNetworkEitr,
      float currentStationCharge,
      FabricationPowerConfig config)
    {
      var safeRequired = SanitizeNonNegative(requiredEnergy);
      var safeNetworkEitr = SanitizeNonNegative(availableNetworkEitr);
      var safeCharge = SanitizeNonNegative(currentStationCharge);
      var safeMaxCharge = SanitizeNonNegative(config.MaxStationCharge);
      var safeChargePerCore = SanitizeNonNegative(config.ChargePerSurtlingCore);

      var eval = new StationPowerEvaluation
      {
        RequiredEnergy = safeRequired,
        AvailableNetworkEitr = safeNetworkEitr,
        AvailableStationCharge = safeCharge,
        MaxStationCharge = safeMaxCharge,
        HasSufficientPower = false,
        SelectedSource = StationPowerSource.None,
        CoresNeededToMeetRequirement = 0
      };

      if (safeRequired <= 0f)
      {
        eval.HasSufficientPower = true;
        eval.SelectedSource = StationPowerSource.FreePower;
        return eval;
      }

      if (!isPowerSystemActive && !config.RequirePowerWithoutPowerSystem)
      {
        eval.HasSufficientPower = true;
        eval.SelectedSource = StationPowerSource.FreePower;
        return eval;
      }

      if (isPowerSystemActive && safeNetworkEitr + Epsilon >= safeRequired)
      {
        eval.HasSufficientPower = true;
        eval.SelectedSource = StationPowerSource.PowerNetworkEitr;
        return eval;
      }

      if (config.EnableSurtlingCorePower && safeCharge + Epsilon >= safeRequired)
      {
        eval.HasSufficientPower = true;
        eval.SelectedSource = StationPowerSource.StationCoreCharge;
        return eval;
      }

      if (config.EnableSurtlingCorePower && safeChargePerCore > 0f && safeRequired > safeCharge)
      {
        eval.CoresNeededToMeetRequirement = (int)Math.Ceiling((safeRequired - safeCharge) / safeChargePerCore);
      }

      return eval;
    }

    public static int ComputeCoresToFill(float currentCharge, float maxCharge, float chargePerCore)
    {
      var safeCurrent = SanitizeNonNegative(currentCharge);
      var safeMax = SanitizeNonNegative(maxCharge);
      var safePerCore = SanitizeNonNegative(chargePerCore);

      if (safePerCore <= 0f || safeMax <= 0f || safeCurrent >= safeMax - Epsilon)
      {
        return 0;
      }

      var headroom = safeMax - safeCurrent;
      var wholeFit = (int)Math.Floor((headroom + Epsilon) / safePerCore);
      return wholeFit > 0 ? wholeFit : 1;
    }

    public static StationChargeResult TryAddCores(
      float currentCharge,
      int requestedCores,
      FabricationPowerConfig config)
    {
      var safeCurrent = SanitizeNonNegative(currentCharge);
      var safeMax = SanitizeNonNegative(config.MaxStationCharge);
      var safePerCore = SanitizeNonNegative(config.ChargePerSurtlingCore);

      if (!config.EnableSurtlingCorePower || safePerCore <= 0f || safeMax <= 0f)
      {
        return new StationChargeResult
        {
          Accepted = false,
          RejectionReason = StationChargeRejectionReason.Disabled,
          NewStationCharge = safeCurrent,
          MaxStationCharge = safeMax
        };
      }

      if (requestedCores <= 0)
      {
        return new StationChargeResult
        {
          Accepted = false,
          RejectionReason = StationChargeRejectionReason.InvalidAmount,
          NewStationCharge = safeCurrent,
          MaxStationCharge = safeMax
        };
      }

      if (safeCurrent >= safeMax - Epsilon)
      {
        return new StationChargeResult
        {
          Accepted = false,
          RejectionReason = StationChargeRejectionReason.StationFull,
          NewStationCharge = Math.Min(safeCurrent, safeMax),
          MaxStationCharge = safeMax
        };
      }

      int coresToConsume;
      if (requestedCores == 1)
      {
        coresToConsume = 1;
      }
      else
      {
        var maxUseful = ComputeCoresToFill(safeCurrent, safeMax, safePerCore);
        coresToConsume = Math.Min(requestedCores, maxUseful);
      }

      var addedRaw = coresToConsume * safePerCore;
      var newCharge = Math.Min(safeMax, safeCurrent + addedRaw);
      var actualAdded = Math.Max(0f, newCharge - safeCurrent);

      return new StationChargeResult
      {
        Accepted = coresToConsume > 0 && actualAdded > 0f,
        RejectionReason = StationChargeRejectionReason.None,
        CoresConsumed = coresToConsume,
        ChargeAdded = actualAdded,
        NewStationCharge = newCharge,
        MaxStationCharge = safeMax
      };
    }

    public static bool TryDeductStationCharge(float currentCharge, float requiredEnergy, out float newCharge)
    {
      var safeCurrent = SanitizeNonNegative(currentCharge);
      var safeRequired = SanitizeNonNegative(requiredEnergy);

      if (safeRequired <= 0f)
      {
        newCharge = safeCurrent;
        return true;
      }

      if (safeCurrent + Epsilon < safeRequired)
      {
        newCharge = safeCurrent;
        return false;
      }

      newCharge = Math.Max(0f, safeCurrent - safeRequired);
      return true;
    }

    public static int ComputeRefundableWholeCores(float currentCharge, float chargePerCore)
    {
      var safeCurrent = SanitizeNonNegative(currentCharge);
      var safePerCore = SanitizeNonNegative(chargePerCore);
      if (safePerCore <= 0f || safeCurrent <= 0f)
      {
        return 0;
      }

      return (int)Math.Floor((safeCurrent + Epsilon) / safePerCore);
    }

    public static bool IsMatchingChargeItem(string itemPrefabName, FabricationPowerConfig config)
    {
      if (string.IsNullOrWhiteSpace(itemPrefabName))
      {
        return false;
      }

      var expected = string.IsNullOrWhiteSpace(config.ChargeItemPrefabName)
        ? FabricationPowerConfig.DefaultChargeItemPrefabName
        : config.ChargeItemPrefabName.Trim();

      var candidate = itemPrefabName.Trim();
      if (candidate.EndsWith("(Clone)", StringComparison.OrdinalIgnoreCase))
      {
        candidate = candidate.Substring(0, candidate.Length - "(Clone)".Length).Trim();
      }

      return string.Equals(candidate, expected, StringComparison.OrdinalIgnoreCase);
    }
  }
}
