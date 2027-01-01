// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using PowerSystem.Enums;
using UnityEngine;
using ValheimVehicles.SharedScripts.Modules;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Compute
{
  /// <summary>
  /// Result returned when an incoming attack strikes a deployed PowerSystem shield.
  /// </summary>
  public struct PowerShieldHitResult
  {
    public bool Absorbed;
    public float AbsorbedDamage;
    public float OverflowDamage;
    public bool TriggeredOverload;
    public float NormalizedHealth;
  }

  /// <summary>
  /// Pure simulation data and balance state machine for a PowerSystem Shield Emitter
  /// (Dome, 4x4 panel, 8x8 panel, or Custom convex hull).
  /// </summary>
  // ReSharper disable once PartialTypeWithSinglePart
  public partial class PowerShieldEmitterData : PowerSystemComputeData
  {
    public const float DefaultOverloadCooldownSeconds = 300f;
    public const float DefaultBaseHealth = 500f;
    public const float DefaultEnergyPerHealthPoint = 0.25f;
    public const float DefaultDomeMinRadius = 4f;
    public const float DefaultDomeBaseMaxRadius = 12f;
    public const float DefaultDomeRadiusBonusPerGenerator = 6f;
    public const float DefaultDomeRadiusBonusPerNearbyEmitter = 3f;
    public const float DefaultDomeHardMaxRadius = 60f;
    public const float DefaultDomeUpkeepPerMeter = 0.2f;
    public const float DefaultRectangleUpkeepPerSquareMeter = 0.05f;
    public const float DefaultCustomUpkeepPerSquareMeter = 0.03f;
    public const float DefaultNearbyEmitterSupportRange = 40f;
    public const float DefaultCustomScanRadius = 16f;
    public const float DefaultBootstrapHealthRatio = 0.25f;

    public static float OverloadCooldownSecondsDefault = DefaultOverloadCooldownSeconds;
    public static float BaseHealthDefault = DefaultBaseHealth;
    public static float EnergyPerHealthPointDefault = DefaultEnergyPerHealthPoint;
    public static float DomeMinRadiusDefault = DefaultDomeMinRadius;
    public static float DomeBaseMaxRadiusDefault = DefaultDomeBaseMaxRadius;
    public static float DomeRadiusBonusPerGeneratorDefault = DefaultDomeRadiusBonusPerGenerator;
    public static float DomeRadiusBonusPerNearbyEmitterDefault = DefaultDomeRadiusBonusPerNearbyEmitter;
    public static float DomeHardMaxRadiusDefault = DefaultDomeHardMaxRadius;
    public static float DomeUpkeepPerMeterDefault = DefaultDomeUpkeepPerMeter;
    public static float RectangleUpkeepPerSquareMeterDefault = DefaultRectangleUpkeepPerSquareMeter;
    public static float CustomUpkeepPerSquareMeterDefault = DefaultCustomUpkeepPerSquareMeter;
    public static PowerShieldAttackMode AttackModeDefault = PowerShieldAttackMode.BlockBothSides;
    public static float NearbyEmitterSupportRangeDefault = DefaultNearbyEmitterSupportRange;

    private static readonly int DomeEmitterHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome);
    private static readonly int Rect4x4EmitterHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4);
    private static readonly int Rect8x8EmitterHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8);
    private static readonly int CustomEmitterHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom);

    public PowerShieldType ShieldType = PowerShieldType.Dome;
    public PowerShieldAttackMode AttackMode = AttackModeDefault;
    public PowerShieldState CurrentState = PowerShieldState.Unpowered;

    public bool IsUserEnabled = true;
    public float Health = DefaultBaseHealth;
    public float MaxHealth = DefaultBaseHealth;
    public float CooldownRemainingSeconds;

    public float ConfiguredRadius = 8f;
    public float EffectiveMaxRadius = DefaultDomeBaseMaxRadius;
    public float EffectiveRadius = 8f;
    public float PanelWidth = 4f;
    public float PanelHeight = 4f;
    public float CustomHullSurfaceArea = 64f;

    public float LastHitTime = -999f;
    public Vector3 LastHitPoint = Vector3.zero;
    public float LastUpkeepRatePerSecond;
    public float LastRechargeRatePerSecond;
    public float AvailableGeneratorTransferRate;
    public int ConnectedGeneratorCount;
    public int NearbySupportingEmitterCount;

    public bool IsBarrierDeployed => CurrentState == PowerShieldState.Active && Health > 0.001f;
    public bool IsOverloaded => CurrentState == PowerShieldState.Overloaded || CooldownRemainingSeconds > 0.001f;

    public float NormalizedHealth
    {
      get
      {
        if (MaxHealth <= 0.0001f) return 0f;
        return MathX.Clamp(Health / MaxHealth, 0f, 1f);
      }
    }

    public PowerShieldEmitterData()
    {
      ConfigureForType(PowerShieldType.Dome);
    }

    public static PowerShieldType ResolveTypeFromPrefabHash(int prefabHash)
    {
      if (prefabHash == Rect4x4EmitterHash) return PowerShieldType.Rectangle4x4;
      if (prefabHash == Rect8x8EmitterHash) return PowerShieldType.Rectangle8x8;
      if (prefabHash == CustomEmitterHash) return PowerShieldType.Custom;
      if (prefabHash == DomeEmitterHash) return PowerShieldType.Dome;
      return PowerShieldType.Dome;
    }

    public void ConfigureForType(PowerShieldType type)
    {
      ShieldType = type;
      switch (type)
      {
        case PowerShieldType.Rectangle4x4:
          PanelWidth = 4f;
          PanelHeight = 4f;
          ConfiguredRadius = 4f;
          EffectiveRadius = 4f;
          break;
        case PowerShieldType.Rectangle8x8:
          PanelWidth = 8f;
          PanelHeight = 8f;
          ConfiguredRadius = 8f;
          EffectiveRadius = 8f;
          break;
        case PowerShieldType.Custom:
          ConfiguredRadius = DefaultCustomScanRadius;
          EffectiveRadius = DefaultCustomScanRadius;
          CustomHullSurfaceArea = 64f;
          break;
        case PowerShieldType.Dome:
        default:
          ConfiguredRadius = 8f;
          EffectiveMaxRadius = ComputeEffectiveMaxRadius(0, 0);
          EffectiveRadius = MathX.Clamp(ConfiguredRadius, SanitizeDomeMinRadius(), EffectiveMaxRadius);
          break;
      }

      MaxHealth = ComputeTargetMaxHealth(0, 0f);
      Health = MaxHealth;
    }

    public void SetUserEnabled(bool enabled)
    {
      if (IsUserEnabled == enabled) return;
      IsUserEnabled = enabled;
      if (!enabled && !IsOverloaded)
      {
        CurrentState = PowerShieldState.Disabled;
        SetActive(false);
        MarkDirty(PowerZdoVars.PowerSystem_ShieldState);
      }
      MarkDirty(PowerZdoVars.PowerSystem_ShieldEnabled);
    }

    public void SetConfiguredRadius(float radius)
    {
      if (float.IsNaN(radius) || float.IsInfinity(radius)) return;
      var minR = ShieldType == PowerShieldType.Custom ? 2f : SanitizeDomeMinRadius();
      var hardMax = ShieldType == PowerShieldType.Custom ? 100f : SanitizeDomeHardMaxRadius();
      var clamped = MathX.Clamp(radius, minR, hardMax);
      if (Mathf.Approximately(ConfiguredRadius, clamped)) return;
      ConfiguredRadius = clamped;
      EffectiveRadius = ShieldType == PowerShieldType.Dome
        ? MathX.Clamp(ConfiguredRadius, minR, MathX.Max(minR, EffectiveMaxRadius))
        : ConfiguredRadius;
      MarkDirty(PowerZdoVars.PowerSystem_ShieldRadius);
    }

    public void SetPanelDimensions(float width, float height)
    {
      if (float.IsNaN(width) || float.IsInfinity(width) || float.IsNaN(height) || float.IsInfinity(height)) return;
      var clampedW = MathX.Clamp(width, 1f, 32f);
      var clampedH = MathX.Clamp(height, 1f, 32f);
      if (!Mathf.Approximately(PanelWidth, clampedW))
      {
        PanelWidth = clampedW;
        MarkDirty(PowerZdoVars.PowerSystem_ShieldWidth);
      }
      if (!Mathf.Approximately(PanelHeight, clampedH))
      {
        PanelHeight = clampedH;
        MarkDirty(PowerZdoVars.PowerSystem_ShieldHeight);
      }
    }

    public void SetCustomHullSurfaceArea(float area)
    {
      if (float.IsNaN(area) || float.IsInfinity(area)) return;
      var clamped = MathX.Clamp(area, 4f, 20000f);
      if (Mathf.Approximately(CustomHullSurfaceArea, clamped)) return;
      CustomHullSurfaceArea = clamped;
      MarkDirty(PowerZdoVars.PowerSystem_ShieldCustomArea);
    }

    public void SetAttackMode(PowerShieldAttackMode mode)
    {
      if (AttackMode == mode) return;
      AttackMode = mode;
      MarkDirty(PowerZdoVars.PowerSystem_ShieldAttackMode);
    }

    public float ComputeEffectiveMaxRadius(int connectedGenerators, int nearbyDomeEmitters)
    {
      var minRadius = SanitizeDomeMinRadius();
      var hardMax = SanitizeDomeHardMaxRadius();
      var baseMax = MathX.Clamp(
        SanitizeNonNegative(DomeBaseMaxRadiusDefault, DefaultDomeBaseMaxRadius),
        minRadius,
        hardMax);
      var genBonus = MathX.Max(0, connectedGenerators) *
                     SanitizeNonNegative(DomeRadiusBonusPerGeneratorDefault, DefaultDomeRadiusBonusPerGenerator);
      var emitterBonus = MathX.Max(0, nearbyDomeEmitters) *
                         SanitizeNonNegative(DomeRadiusBonusPerNearbyEmitterDefault, DefaultDomeRadiusBonusPerNearbyEmitter);
      return MathX.Clamp(baseMax + genBonus + emitterBonus, minRadius, hardMax);
    }

    public float ComputeTargetMaxHealth(int connectedGenerators, float totalGeneratorHealthBonus)
    {
      var baseHp = SanitizePositive(BaseHealthDefault, DefaultBaseHealth);
      var genBonus = totalGeneratorHealthBonus > 0f
        ? totalGeneratorHealthBonus
        : MathX.Max(0, connectedGenerators) * PowerShieldGeneratorData.DefaultHealthCapacityBonus;

      var sizeMultiplier = ShieldType switch
      {
        PowerShieldType.Rectangle4x4 => MathX.Clamp((PanelWidth * PanelHeight) / 16f, 0.5f, 4f),
        PowerShieldType.Rectangle8x8 => MathX.Clamp((PanelWidth * PanelHeight) / 32f, 1f, 6f),
        PowerShieldType.Custom => MathX.Clamp(Mathf.Sqrt(MathX.Max(4f, CustomHullSurfaceArea)) / 8f, 0.75f, 6f),
        _ => MathX.Clamp(EffectiveRadius / 8f, 0.5f, 5f)
      };

      return MathX.Max(50f, (baseHp + genBonus) * sizeMultiplier);
    }

    public float ComputeUpkeepPerSecond()
    {
      switch (ShieldType)
      {
        case PowerShieldType.Rectangle4x4:
        case PowerShieldType.Rectangle8x8:
        {
          var area = MathX.Max(1f, PanelWidth * PanelHeight);
          return area * SanitizeNonNegative(RectangleUpkeepPerSquareMeterDefault, DefaultRectangleUpkeepPerSquareMeter);
        }
        case PowerShieldType.Custom:
        {
          var area = MathX.Max(4f, CustomHullSurfaceArea);
          return area * SanitizeNonNegative(CustomUpkeepPerSquareMeterDefault, DefaultCustomUpkeepPerSquareMeter);
        }
        case PowerShieldType.Dome:
        default:
        {
          var radius = MathX.Max(SanitizeDomeMinRadius(), EffectiveRadius);
          return radius * SanitizeNonNegative(DomeUpkeepPerMeterDefault, DefaultDomeUpkeepPerMeter);
        }
      }
    }

    /// <summary>
    /// Applies incoming combat damage against the shield.
    /// If health reaches 0, the shield breaks/overloads for <see cref="OverloadCooldownSecondsDefault"/> seconds
    /// and will neither deploy nor drain power until cooled down.
    /// </summary>
    public PowerShieldHitResult ApplyIncomingDamage(float damage, Vector3 hitPoint, float nowTime)
    {
      var result = new PowerShieldHitResult
      {
        Absorbed = false,
        AbsorbedDamage = 0f,
        OverflowDamage = damage > 0f && !float.IsNaN(damage) && !float.IsInfinity(damage) ? damage : 0f,
        TriggeredOverload = false,
        NormalizedHealth = NormalizedHealth
      };

      if (float.IsNaN(damage) || float.IsInfinity(damage) || damage <= 0f)
      {
        result.OverflowDamage = 0f;
        return result;
      }

      if (!IsBarrierDeployed)
      {
        return result;
      }

      LastHitPoint = hitPoint;
      LastHitTime = nowTime;

      var absorbed = MathX.Min(Health, damage);
      var overflow = MathX.Max(0f, damage - absorbed);
      Health = MathX.Max(0f, Health - absorbed);
      MarkDirty(PowerZdoVars.PowerSystem_ShieldHealth);

      result.Absorbed = true;
      result.AbsorbedDamage = absorbed;
      result.OverflowDamage = overflow;

      if (Health <= 0.001f)
      {
        Health = 0f;
        CooldownRemainingSeconds = SanitizePositive(OverloadCooldownSecondsDefault, DefaultOverloadCooldownSeconds);
        CurrentState = PowerShieldState.Overloaded;
        SetActive(false);
        MarkDirty(PowerZdoVars.PowerSystem_ShieldCooldownRemaining);
        MarkDirty(PowerZdoVars.PowerSystem_ShieldState);
        result.TriggeredOverload = true;
      }

      result.NormalizedHealth = NormalizedHealth;
      return result;
    }

    /// <summary>
    /// Advances one simulation tick on the authoritative PowerSystem network.
    /// </summary>
    public void StepSimulation(
      float deltaTime,
      float availableNetworkEnergy,
      float allocatedGeneratorTransferRatePerSecond,
      int connectedGeneratorCount,
      int nearbySupportingEmitterCount,
      float totalGeneratorHealthBonus,
      out float energyConsumed)
    {
      energyConsumed = 0f;
      LastUpkeepRatePerSecond = 0f;
      LastRechargeRatePerSecond = 0f;
      ConnectedGeneratorCount = Mathf.Max(0, connectedGeneratorCount);
      NearbySupportingEmitterCount = Mathf.Max(0, nearbySupportingEmitterCount);
      AvailableGeneratorTransferRate = SanitizeNonNegative(allocatedGeneratorTransferRatePerSecond, 0f);

      if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
      {
        return;
      }

      var safeAvailableEnergy = SanitizeNonNegative(availableNetworkEnergy, 0f);

      if (ShieldType == PowerShieldType.Dome)
      {
        EffectiveMaxRadius = ComputeEffectiveMaxRadius(ConnectedGeneratorCount, NearbySupportingEmitterCount);
        EffectiveRadius = MathX.Clamp(ConfiguredRadius, SanitizeDomeMinRadius(), EffectiveMaxRadius);
      }
      else
      {
        EffectiveMaxRadius = ConfiguredRadius;
        EffectiveRadius = ConfiguredRadius;
      }

      var newMaxHealth = ComputeTargetMaxHealth(ConnectedGeneratorCount, totalGeneratorHealthBonus);
      if (!Mathf.Approximately(MaxHealth, newMaxHealth))
      {
        MaxHealth = newMaxHealth;
        if (Health > MaxHealth)
        {
          Health = MaxHealth;
          MarkDirty(PowerZdoVars.PowerSystem_ShieldHealth);
        }
        MarkDirty(PowerZdoVars.PowerSystem_ShieldMaxHealth);
      }

      // 1. Overloaded / Broken cooldown: cannot deploy or drain power until cooled down.
      if (CooldownRemainingSeconds > 0f)
      {
        CooldownRemainingSeconds = MathX.Max(0f, CooldownRemainingSeconds - deltaTime);
        MarkDirty(PowerZdoVars.PowerSystem_ShieldCooldownRemaining);
        if (CooldownRemainingSeconds > 0.001f)
        {
          SetState(PowerShieldState.Overloaded);
          SetActive(false);
          return;
        }

        // Cooldown complete; allow bootstrap recharge if enabled & powered on this tick.
        CooldownRemainingSeconds = 0f;
      }

      // 2. Manually disabled (via emitter interaction or Shield Remote).
      if (!IsUserEnabled)
      {
        SetState(PowerShieldState.Disabled);
        SetActive(false);
        return;
      }

      // 3. Requires at least one operational Shield Generator supplying transfer capacity.
      if (AvailableGeneratorTransferRate <= 0.0001f)
      {
        SetState(PowerShieldState.Unpowered);
        SetActive(false);
        return;
      }

      var upkeepPerSecond = ComputeUpkeepPerSecond();
      LastUpkeepRatePerSecond = upkeepPerSecond;
      var maxTransferThisTick = AvailableGeneratorTransferRate * deltaTime;
      var upkeepNeeded = upkeepPerSecond * deltaTime;

      // Cannot sustain upkeep if upkeep exceeds generator transfer rate or available network energy.
      if (upkeepNeeded > maxTransferThisTick + 0.0001f || safeAvailableEnergy < upkeepNeeded - 0.0001f)
      {
        SetState(PowerShieldState.Unpowered);
        SetActive(false);
        return;
      }

      energyConsumed = upkeepNeeded;
      var remainingTransfer = MathX.Max(0f, maxTransferThisTick - upkeepNeeded);
      var remainingEnergy = MathX.Max(0f, safeAvailableEnergy - upkeepNeeded);

      // Re-bootstrapping from 0 health after cooldown completes requires initial charge.
      var energyPerHp = SanitizePositive(EnergyPerHealthPointDefault, DefaultEnergyPerHealthPoint);
      if (Health <= 0.001f)
      {
        var minBootstrapHp = MaxHealth * DefaultBootstrapHealthRatio;
        var bootstrapEnergyNeeded = minBootstrapHp * energyPerHp;
        var usableBootstrapEnergy = MathX.Min(remainingTransfer, remainingEnergy);
        if (usableBootstrapEnergy <= 0.0001f)
        {
          SetState(PowerShieldState.Unpowered);
          SetActive(false);
          return;
        }

        var grantedEnergy = MathX.Min(bootstrapEnergyNeeded, usableBootstrapEnergy);
        Health = MathX.Min(MaxHealth, grantedEnergy / energyPerHp);
        energyConsumed += grantedEnergy;
        LastRechargeRatePerSecond = grantedEnergy / deltaTime;
        MarkDirty(PowerZdoVars.PowerSystem_ShieldHealth);
        SetState(PowerShieldState.Active);
        SetActive(true);
        return;
      }

      // Recharge missing shield health capped by remaining generator Eitr transfer rate.
      if (Health < MaxHealth && remainingTransfer > 0.0001f && remainingEnergy > 0.0001f)
      {
        var missingHp = MaxHealth - Health;
        var rechargeEnergyNeeded = missingHp * energyPerHp;
        var rechargeEnergy = MathX.Min(rechargeEnergyNeeded, MathX.Min(remainingTransfer, remainingEnergy));
        if (rechargeEnergy > 0.0001f)
        {
          Health = MathX.Min(MaxHealth, Health + (rechargeEnergy / energyPerHp));
          energyConsumed += rechargeEnergy;
          LastRechargeRatePerSecond = rechargeEnergy / deltaTime;
          MarkDirty(PowerZdoVars.PowerSystem_ShieldHealth);
        }
      }

      SetState(PowerShieldState.Active);
      SetActive(true);
    }

    private void SetState(PowerShieldState state)
    {
      if (CurrentState == state) return;
      CurrentState = state;
      MarkDirty(PowerZdoVars.PowerSystem_ShieldState);
    }

    private static float SanitizeDomeMinRadius()
    {
      return SanitizePositive(DomeMinRadiusDefault, DefaultDomeMinRadius);
    }

    private static float SanitizeDomeHardMaxRadius()
    {
      var minR = SanitizeDomeMinRadius();
      var hardMax = SanitizePositive(DomeHardMaxRadiusDefault, DefaultDomeHardMaxRadius);
      return MathX.Max(minR, hardMax);
    }

    private static float SanitizePositive(float value, float fallback)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) return fallback;
      return value;
    }

    private static float SanitizeNonNegative(float value, float fallback)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f) return fallback;
      return value;
    }
  }
}
