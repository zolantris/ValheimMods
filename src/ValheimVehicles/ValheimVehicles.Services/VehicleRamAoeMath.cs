using System;
using UnityEngine;

namespace ValheimVehicles.Services;

public enum RamVariantKind
{
  LandVehicle,
  WaterVehicle,
  Stake,
  Blade
}

public struct RamDamageBreakdown
{
  public float Blunt;
  public float Pierce;
  public float Slash;
  public float Chop;
  public float Pickaxe;

  public float Total => Blunt + Pierce + Slash + Chop + Pickaxe;
}

public struct RamDamageRatios
{
  public float Blunt;
  public float Pierce;
  public float Slash;
  public float Chop;
  public float Pickaxe;
}

public struct RamDamageConfig
{
  public RamVariantKind Variant;
  public float MinimumVelocityToTriggerHit;
  public float MaxVelocityMultiplier;
  public float OverallMultiplier;
  public float DamageIncreasePercentagePerTier;
  public bool IsTier3;
  public bool HasMaxDamageCap;
  public float MaxDamageCap;
  public float PercentageDamageToSelf;
  public bool CanDamageSelf;
  public RamDamageBreakdown BaseDamage;
}

public struct RamDamageResult
{
  public bool ShouldApplyDamage;
  public float AttackForce;
  public RamDamageBreakdown Damage;
  public RamDamageBreakdown SelfDamage;
  public float DamageSelfScalar;
  public RamDamageRatios UpdatedRatios;
}

public struct RamReadinessState
{
  public bool CanDamage;
  public bool IsReadyForCollisions;
  public bool IsRebuildingCollisions;
  public float DisableUntilTime;
  public float CurrentFixedTime;
  public bool IsVehicleRam;
  public bool HasVehicle;
  public bool IsVehicleCreative;
  public bool CanHitWhileHauling;
  public bool IsPlayerHaulingVehicle;
  public bool HasOnboardController;
  public bool IsOnboardReadyForCollisions;
  public bool IsOnboardRebuildingCollisions;
}

/// <summary>
/// Pure, headless math and state evaluation for <see cref="ValheimVehicles.Helpers.VehicleRamAoe"/>.
/// </summary>
public static class VehicleRamAoeMath
{
  public const float MinHitInterval = 0.5f;
  public const float MaxHitInterval = 20f;
  public const float MinHitRadius = 0.1f;
  public const float MaxHitRadius = 50f;
  public const float StakeVariantScale = 0.5f;
  public const float DefaultSelfAreaDamageThreshold = 5f;

  public static bool IsVehicleRam(RamVariantKind variant)
  {
    return variant == RamVariantKind.LandVehicle ||
           variant == RamVariantKind.WaterVehicle;
  }

  public static float ComputeMinimumVelocity(float baseMinVelocity, RamVariantKind variant)
  {
    var variantMultiplier = variant == RamVariantKind.Stake ? StakeVariantScale : 1f;
    return baseMinVelocity * variantMultiplier;
  }

  public static float ComputeHitRadius(float baseRadius, RamVariantKind variant)
  {
    var clamped = Mathf.Clamp(baseRadius, MinHitRadius, MaxHitRadius);
    return variant == RamVariantKind.Stake ? clamped * StakeVariantScale : clamped;
  }

  public static float ClampHitInterval(float interval)
  {
    return Mathf.Clamp(interval, MinHitInterval, MaxHitInterval);
  }

  public static float ComputeRelativeVelocityMagnitude(
    Vector3 colliderVelocity,
    Vector3 vehicleVelocity,
    bool hasVehicle)
  {
    if (!hasVehicle)
    {
      return colliderVelocity.magnitude;
    }

    return Vector3.Magnitude(colliderVelocity - vehicleVelocity);
  }

  public static float ComputeTotalDamage(
    float slashDamage,
    float bluntDamage,
    float chopDamage,
    float pickaxeDamage,
    float pierceDamage)
  {
    return slashDamage + bluntDamage + chopDamage + pickaxeDamage + pierceDamage;
  }

  public static float ComputeTotalDamage(in RamDamageBreakdown breakdown)
  {
    return breakdown.Total;
  }

  public static bool ShouldApplySelfVehicleAreaDamage(
    in RamDamageBreakdown selfDamage,
    float threshold = DefaultSelfAreaDamageThreshold)
  {
    return selfDamage.Total >= threshold;
  }

  public static bool IsCollisionRebuildActive(float currentFixedTime, float disableUntilTime)
  {
    return currentFixedTime < disableUntilTime;
  }

  public static bool EvaluateReadiness(
    in RamReadinessState state,
    out bool updatedIsRebuilding,
    out float updatedDisableTime)
  {
    updatedIsRebuilding = state.IsRebuildingCollisions;
    updatedDisableTime = state.DisableUntilTime;

    if (!state.CanDamage) return false;
    if (!state.IsReadyForCollisions) return false;

    if (updatedIsRebuilding)
    {
      updatedIsRebuilding = IsCollisionRebuildActive(state.CurrentFixedTime, state.DisableUntilTime);
      if (!updatedIsRebuilding)
      {
        updatedDisableTime = 0f;
      }
    }

    if (state.IsVehicleRam)
    {
      if (!state.HasVehicle || state.IsVehicleCreative) return false;
      if (!state.CanHitWhileHauling && state.IsPlayerHaulingVehicle) return false;
      if (state.HasOnboardController &&
          (!state.IsOnboardReadyForCollisions || state.IsOnboardRebuildingCollisions))
      {
        return false;
      }
    }

    return !updatedIsRebuilding;
  }

  public static RamDamageResult ComputeDamageFromVelocity(
    float relativeVelocityMagnitude,
    in RamDamageConfig config,
    RamDamageRatios currentRatios)
  {
    var result = new RamDamageResult
    {
      ShouldApplyDamage = false,
      UpdatedRatios = currentRatios
    };

    if (float.IsNaN(relativeVelocityMagnitude) || float.IsInfinity(relativeVelocityMagnitude))
    {
      return result;
    }

    if (relativeVelocityMagnitude < config.MinimumVelocityToTriggerHit)
    {
      return result;
    }

    if (relativeVelocityMagnitude == 0f)
    {
      relativeVelocityMagnitude = 0.1f;
    }

    var multiplier = Mathf.Min(relativeVelocityMagnitude * 0.5f, config.MaxVelocityMultiplier) *
                     config.OverallMultiplier;

    result.AttackForce = relativeVelocityMagnitude;

    if (config.IsTier3)
    {
      multiplier *= Mathf.Clamp(1f + config.DamageIncreasePercentagePerTier * 2f, 1f, 4f);
    }

    if (Mathf.Approximately(multiplier, 0f))
    {
      multiplier = 0f;
    }

    var bluntDamage = config.BaseDamage.Blunt * multiplier;
    var pickaxeDamage = config.BaseDamage.Pickaxe * multiplier;
    var slashDamage = 0f;
    var chopDamage = 0f;
    var pierceDamage = 0f;

    var isVehicleRam = IsVehicleRam(config.Variant);

    if (config.Variant == RamVariantKind.Stake)
    {
      pierceDamage = config.BaseDamage.Pierce * multiplier;
    }
    else if (config.Variant == RamVariantKind.Blade)
    {
      slashDamage = config.BaseDamage.Slash * multiplier;
      chopDamage = config.BaseDamage.Chop * multiplier;
    }
    else if (isVehicleRam)
    {
      slashDamage = config.BaseDamage.Slash * multiplier;
      chopDamage = config.BaseDamage.Chop * multiplier;
      pierceDamage = config.BaseDamage.Pierce * multiplier;
    }

    var ratios = currentRatios;

    if (config.HasMaxDamageCap)
    {
      var nextTotalDamage = ComputeTotalDamage(
        slashDamage,
        bluntDamage,
        chopDamage,
        pickaxeDamage,
        pierceDamage);

      if (nextTotalDamage > config.MaxDamageCap)
      {
        if (nextTotalDamage <= 0f)
        {
          return result;
        }

        if (ratios.Chop == 0f) ratios.Chop = chopDamage / nextTotalDamage;
        if (ratios.Pickaxe == 0f) ratios.Pickaxe = pickaxeDamage / nextTotalDamage;
        if (ratios.Slash == 0f) ratios.Slash = slashDamage / nextTotalDamage;
        if (ratios.Blunt == 0f) ratios.Blunt = bluntDamage / nextTotalDamage;
        if (ratios.Pierce == 0f) ratios.Pierce = pierceDamage / nextTotalDamage;

        slashDamage = config.MaxDamageCap * ratios.Slash;
        bluntDamage = config.MaxDamageCap * ratios.Blunt;
        chopDamage = config.MaxDamageCap * ratios.Chop;
        pickaxeDamage = config.MaxDamageCap * ratios.Pickaxe;
        pierceDamage = config.MaxDamageCap * ratios.Pierce;
      }
    }

    result.UpdatedRatios = ratios;

    var damageSum = ComputeTotalDamage(
      slashDamage,
      bluntDamage,
      chopDamage,
      pickaxeDamage,
      pierceDamage);

    if (damageSum < 1f)
    {
      result.Damage = default;
      return result;
    }

    result.ShouldApplyDamage = true;
    result.Damage = new RamDamageBreakdown
    {
      Blunt = bluntDamage,
      Pierce = pierceDamage,
      Slash = slashDamage,
      Chop = chopDamage,
      Pickaxe = pickaxeDamage
    };

    result.SelfDamage = new RamDamageBreakdown
    {
      Blunt = bluntDamage * config.PercentageDamageToSelf,
      Pierce = pierceDamage * config.PercentageDamageToSelf,
      Slash = slashDamage * config.PercentageDamageToSelf,
      Chop = chopDamage * config.PercentageDamageToSelf,
      Pickaxe = pickaxeDamage * config.PercentageDamageToSelf
    };

    if (!config.CanDamageSelf || isVehicleRam)
    {
      result.DamageSelfScalar = 0f;
    }
    else
    {
      result.DamageSelfScalar = damageSum * config.PercentageDamageToSelf;
    }

    return result;
  }
}
