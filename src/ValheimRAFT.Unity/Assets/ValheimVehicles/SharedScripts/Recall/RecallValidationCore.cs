// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace ValheimVehicles.SharedScripts.Recall
{
  /// <summary>
  /// Pure C# 9.0 scaling, eligibility, and pre-teleport validation rules for Vehicle Recall.
  /// Evaluated identically on client (UI preview) and server (authoritative enforcement).
  /// </summary>
  public static class RecallValidationCore
  {
    public static int ClampQuality(int quality, int maxQuality)
    {
      var safeMax = maxQuality < 1 ? 1 : maxQuality;
      if (quality < 1) return 1;
      if (quality > safeMax) return safeMax;
      return quality;
    }

    /// <summary>
    /// Computes the maximum allowed recall distance for a tool quality level.
    /// Returns <see cref="float.PositiveInfinity"/> when <paramref name="baseMaxDistanceMeters"/> &lt;= 0.
    /// </summary>
    public static float ComputeEffectiveMaxDistance(int quality, float baseMaxDistanceMeters, float bonusPerLevel)
    {
      return ComputeEffectiveMaxDistance(quality, baseMaxDistanceMeters, bonusPerLevel, bonusPerLevel);
    }

    /// <summary>
    /// Computes the maximum allowed recall distance for a tool quality level, applying
    /// <paramref name="highTierBonusPerLevel"/> starting at <paramref name="highTierStartQuality"/> (default Lv 4+).
    /// Returns <see cref="float.PositiveInfinity"/> when <paramref name="baseMaxDistanceMeters"/> &lt;= 0.
    /// </summary>
    public static float ComputeEffectiveMaxDistance(
      int quality,
      float baseMaxDistanceMeters,
      float bonusPerLevel,
      float highTierBonusPerLevel,
      int highTierStartQuality = 4)
    {
      if (float.IsNaN(baseMaxDistanceMeters) || float.IsInfinity(baseMaxDistanceMeters) || baseMaxDistanceMeters <= 0f)
      {
        return float.PositiveInfinity;
      }

      var safeQuality = quality < 1 ? 1 : quality;
      var safeBonus = float.IsNaN(bonusPerLevel) || float.IsInfinity(bonusPerLevel) || bonusPerLevel < 0f
        ? 0f
        : bonusPerLevel;
      var safeHighTierBonus = float.IsNaN(highTierBonusPerLevel) || float.IsInfinity(highTierBonusPerLevel) || highTierBonusPerLevel < 0f
        ? 0f
        : highTierBonusPerLevel;
      var safeTierStart = highTierStartQuality < 2 ? 2 : highTierStartQuality;

      var upgrades = safeQuality - 1;
      var lowTierUpgrades = Math.Min(upgrades, safeTierStart - 2);
      var highTierUpgrades = Math.Max(0, upgrades - lowTierUpgrades);

      return baseMaxDistanceMeters + lowTierUpgrades * safeBonus + highTierUpgrades * safeHighTierBonus;
    }

    /// <summary>
    /// Computes the stored Eitr charge capacity for a tool quality level.
    /// </summary>
    public static float ComputeEffectiveMaxChargeCapacity(int quality, float baseCapacity, float bonusPerLevel)
    {
      var safeBase = float.IsNaN(baseCapacity) || float.IsInfinity(baseCapacity) || baseCapacity <= 0f
        ? 0f
        : baseCapacity;
      var safeQuality = quality < 1 ? 1 : quality;
      var safeBonus = float.IsNaN(bonusPerLevel) || float.IsInfinity(bonusPerLevel) || bonusPerLevel < 0f
        ? 0f
        : bonusPerLevel;

      return safeBase + (safeQuality - 1) * safeBonus;
    }

    /// <summary>
    /// Computes the distance-scaled Eitr recall cost with optional upgrade discount.
    /// </summary>
    public static float ComputeRecallEnergyCost(
      float distanceMeters,
      int quality,
      float baseCost,
      float costPer1000m,
      float discountPerLevel,
      float maxDiscount = RecallConstants.DefaultMaxUpgradeEnergyDiscount)
    {
      var safeDistance = float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters) || distanceMeters < 0f
        ? 0f
        : distanceMeters;
      var safeBase = float.IsNaN(baseCost) || float.IsInfinity(baseCost) || baseCost < 0f
        ? 0f
        : baseCost;
      var safePer1000m = float.IsNaN(costPer1000m) || float.IsInfinity(costPer1000m) || costPer1000m < 0f
        ? 0f
        : costPer1000m;
      var safeQuality = quality < 1 ? 1 : quality;
      var safeDiscountPerLevel = float.IsNaN(discountPerLevel) || float.IsInfinity(discountPerLevel) || discountPerLevel < 0f
        ? 0f
        : discountPerLevel;
      var safeMaxDiscount = float.IsNaN(maxDiscount) || float.IsInfinity(maxDiscount)
        ? RecallConstants.DefaultMaxUpgradeEnergyDiscount
        : Math.Max(0f, Math.Min(0.95f, maxDiscount));

      var rawCost = safeBase + (safeDistance / 1000f) * safePer1000m;
      var discount = Math.Min(safeMaxDiscount, (safeQuality - 1) * safeDiscountPerLevel);
      var effective = rawCost * (1f - discount);

      if (effective < RecallConstants.MinimumEnergyCostFloor && rawCost > 0f)
      {
        return RecallConstants.MinimumEnergyCostFloor;
      }

      return effective < 0f ? 0f : effective;
    }

    public static bool CanBypassPortalRestrictions(
      bool respectVanillaPortalRestrictions,
      bool allowUpgradeToBypassPortalRestrictions,
      int oreBypassRequiredQuality,
      int itemQuality)
    {
      if (!respectVanillaPortalRestrictions)
      {
        return true;
      }

      if (!allowUpgradeToBypassPortalRestrictions)
      {
        return false;
      }

      var safeRequired = oreBypassRequiredQuality < 1 ? 1 : oreBypassRequiredQuality;
      return itemQuality >= safeRequired;
    }

    public static RecallEligibilityStatus ClassifyDiscoveryStatus(
      DiscoveredVehicleRecord record,
      RecallVehicleStatus? liveStatus,
      bool requireBeaconOnVehicleToBind)
    {
      if (record == null || liveStatus == null || !liveStatus.Exists)
      {
        return RecallEligibilityStatus.Destroyed;
      }

      var liveEpoch = liveStatus.CurrentEpoch > 0 ? liveStatus.CurrentEpoch : RecallConstants.DefaultRecallEpoch;
      if (record.DiscoveredEpoch != liveEpoch)
      {
        return RecallEligibilityStatus.Reset;
      }

      if (requireBeaconOnVehicleToBind && !liveStatus.HasActiveBeacon)
      {
        return RecallEligibilityStatus.NoBeacon;
      }

      return RecallEligibilityStatus.Eligible;
    }

    public static bool ExceedsDriftTolerance(float horizontalDriftMeters, bool isSwimming, float maxLandDrift, float maxWaterDrift)
    {
      if (float.IsNaN(horizontalDriftMeters) || float.IsInfinity(horizontalDriftMeters))
      {
        return true;
      }

      var tolerance = isSwimming ? maxWaterDrift : maxLandDrift;
      if (float.IsNaN(tolerance) || float.IsInfinity(tolerance) || tolerance < 0f)
      {
        tolerance = 0f;
      }

      return horizontalDriftMeters > tolerance;
    }

    public static RecallFailureReason ValidateTeleportRequest(
      RecallBindingState? binding,
      RecallVehicleStatus? liveStatus,
      int itemQuality,
      float distanceMeters,
      float remainingCooldownSeconds,
      bool playerIsTeleportable,
      bool requireBeaconOnVehicleToRecall,
      bool respectVanillaPortalRestrictions,
      bool allowUpgradeToBypassPortalRestrictions,
      int oreBypassRequiredQuality,
      float baseMaxRecallDistanceMeters,
      float upgradeDistanceBonusPerLevel,
      float baseEnergyCostPerRecall,
      float distanceEnergyCostPer1000m,
      float upgradeEnergyDiscountPerLevel,
      out float computedEnergyCost,
      out float effectiveMaxDistance,
      float upgradeDistanceBonusPerLevelHighTier = -1f,
      int highTierStartQuality = 4)
    {
      computedEnergyCost = 0f;
      var effectiveHighTierBonus = upgradeDistanceBonusPerLevelHighTier < 0f
        ? upgradeDistanceBonusPerLevel
        : upgradeDistanceBonusPerLevelHighTier;
      effectiveMaxDistance = ComputeEffectiveMaxDistance(
        itemQuality,
        baseMaxRecallDistanceMeters,
        upgradeDistanceBonusPerLevel,
        effectiveHighTierBonus,
        highTierStartQuality);

      if (binding == null || !binding.IsBound)
      {
        return RecallFailureReason.Unbound;
      }

      if (remainingCooldownSeconds > 0f && !float.IsNaN(remainingCooldownSeconds))
      {
        return RecallFailureReason.CooldownActive;
      }

      if (liveStatus == null || !liveStatus.Exists)
      {
        return RecallFailureReason.VehicleNotFound;
      }

      if (liveStatus.IsLockedByFabricationOrScrap)
      {
        return RecallFailureReason.VehicleFabricatingOrScrapping;
      }

      var liveEpoch = liveStatus.CurrentEpoch > 0 ? liveStatus.CurrentEpoch : RecallConstants.DefaultRecallEpoch;
      if (binding.RecallEpoch != liveEpoch)
      {
        return RecallFailureReason.BindingReset;
      }

      if (requireBeaconOnVehicleToRecall && !liveStatus.HasActiveBeacon)
      {
        return RecallFailureReason.NoBeaconOnVehicle;
      }

      if (!playerIsTeleportable &&
          !CanBypassPortalRestrictions(
            respectVanillaPortalRestrictions,
            allowUpgradeToBypassPortalRestrictions,
            oreBypassRequiredQuality,
            itemQuality))
      {
        return RecallFailureReason.PortalRestricted;
      }

      if (float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters) || distanceMeters < 0f)
      {
        return RecallFailureReason.InvalidRequest;
      }

      if (!float.IsPositiveInfinity(effectiveMaxDistance) && distanceMeters > effectiveMaxDistance)
      {
        return RecallFailureReason.OutOfRange;
      }

      computedEnergyCost = ComputeRecallEnergyCost(
        distanceMeters,
        itemQuality,
        baseEnergyCostPerRecall,
        distanceEnergyCostPer1000m,
        upgradeEnergyDiscountPerLevel);

      if (RecallItemDataCodec.SanitizeCharge(binding.StoredCharge) < computedEnergyCost)
      {
        return RecallFailureReason.InsufficientCharge;
      }

      return RecallFailureReason.None;
    }
  }
}
