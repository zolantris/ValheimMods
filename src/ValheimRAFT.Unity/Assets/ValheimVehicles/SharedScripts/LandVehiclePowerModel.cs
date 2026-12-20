using UnityEngine;

namespace ValheimVehicles.SharedScripts
{
  public struct LandVehiclePowerConfig
  {
    public bool RequirePower;
    public float InternalEitrCapacity;
    public float EitrCostPerMeter;
    public float TurnInPlaceEitrPerDegree;
    public float InternalChargeRatePerSecond;
    public float InputDeadzone;

    public const float DefaultInternalEitrCapacity = 50f;
    public const float DefaultInternalChargeRatePerSecond = 5f;

    public static LandVehiclePowerConfig Default => new()
    {
      RequirePower = true,
      InternalEitrCapacity = DefaultInternalEitrCapacity,
      EitrCostPerMeter = 0.05f,
      TurnInPlaceEitrPerDegree = 0.002f,
      InternalChargeRatePerSecond = DefaultInternalChargeRatePerSecond,
      InputDeadzone = 0.01f
    };
  }

  public struct LandVehiclePowerConsumptionResult
  {
    public float TotalCost;
    public float ConsumedFromStorage;
    public float ConsumedFromInternal;
    public float RemainingStorageEitr;
    public float RemainingInternalEitr;
    public bool HasPowerRemaining;
  }

  /// <summary>
  /// Pure C# Eitr power and cost model for LandVehicles:
  /// - Distance-based travel cost while actively driving (coasting/idle costs 0).
  /// - Low-cost yaw-based turning in place.
  /// - Combined Eitr pool: onboard PowerStorage pieces are drawn first, falling back to the vehicle's internal Eitr buffer.
  /// - Onboard PowerSource generators charge the internal Eitr buffer up to capacity without requiring separate PowerStorage.
  /// </summary>
  public static class LandVehiclePowerModel
  {
    private static float SanitizeFinite(float value)
    {
      return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
    }

    private static float SanitizeNonNegative(float value)
    {
      var finite = SanitizeFinite(value);
      return finite > 0f ? finite : 0f;
    }

    public static bool IsTurningInPlace(float inputMovement, float inputTurnForce, in LandVehiclePowerConfig config)
    {
      var deadzone = SanitizeNonNegative(config.InputDeadzone);
      return Mathf.Abs(SanitizeFinite(inputMovement)) < deadzone &&
             Mathf.Abs(SanitizeFinite(inputTurnForce)) >= deadzone;
    }

    public static bool HasActiveMovementInput(float inputMovement, float inputTurnForce, in LandVehiclePowerConfig config)
    {
      var deadzone = SanitizeNonNegative(config.InputDeadzone);
      return Mathf.Abs(SanitizeFinite(inputMovement)) >= deadzone ||
             Mathf.Abs(SanitizeFinite(inputTurnForce)) >= deadzone;
    }

    public static float CalculateStepEitrCost(
      float deltaMeters,
      float deltaYawDegrees,
      float inputMovement,
      float inputTurnForce,
      in LandVehiclePowerConfig config)
    {
      if (!config.RequirePower) return 0f;
      if (!HasActiveMovementInput(inputMovement, inputTurnForce, in config)) return 0f;

      if (IsTurningInPlace(inputMovement, inputTurnForce, in config))
      {
        return Mathf.Abs(SanitizeFinite(deltaYawDegrees)) * SanitizeNonNegative(config.TurnInPlaceEitrPerDegree);
      }

      return SanitizeNonNegative(deltaMeters) * SanitizeNonNegative(config.EitrCostPerMeter);
    }

    public static float GetTotalAvailableEitr(float internalEitr, float onboardStorageEitr)
    {
      return SanitizeNonNegative(internalEitr) + SanitizeNonNegative(onboardStorageEitr);
    }

    public static bool CanMove(float internalEitr, float onboardStorageEitr, in LandVehiclePowerConfig config)
    {
      if (!config.RequirePower) return true;
      return GetTotalAvailableEitr(internalEitr, onboardStorageEitr) > 0f;
    }

    /// <summary>
    /// Consumes Eitr from onboard PowerStorage pieces first, then falls back to the vehicle's internal Eitr buffer.
    /// </summary>
    public static LandVehiclePowerConsumptionResult ConsumeEitr(
      float cost,
      float internalEitr,
      float onboardStorageEitr,
      in LandVehiclePowerConfig config)
    {
      var sanitizedInternal = SanitizeNonNegative(internalEitr);
      var sanitizedStorage = SanitizeNonNegative(onboardStorageEitr);
      var sanitizedCost = SanitizeNonNegative(cost);

      if (!config.RequirePower || sanitizedCost <= 0f)
      {
        return new LandVehiclePowerConsumptionResult
        {
          TotalCost = 0f,
          ConsumedFromStorage = 0f,
          ConsumedFromInternal = 0f,
          RemainingStorageEitr = sanitizedStorage,
          RemainingInternalEitr = sanitizedInternal,
          HasPowerRemaining = !config.RequirePower || (sanitizedStorage + sanitizedInternal) > 0f
        };
      }

      var consumedFromStorage = Mathf.Min(sanitizedStorage, sanitizedCost);
      var remainingCost = sanitizedCost - consumedFromStorage;
      var consumedFromInternal = Mathf.Min(sanitizedInternal, remainingCost);

      var remainingStorage = Mathf.Max(0f, sanitizedStorage - consumedFromStorage);
      var remainingInternal = Mathf.Max(0f, sanitizedInternal - consumedFromInternal);

      return new LandVehiclePowerConsumptionResult
      {
        TotalCost = sanitizedCost,
        ConsumedFromStorage = consumedFromStorage,
        ConsumedFromInternal = consumedFromInternal,
        RemainingStorageEitr = remainingStorage,
        RemainingInternalEitr = remainingInternal,
        HasPowerRemaining = (remainingStorage + remainingInternal) > 0f
      };
    }

    /// <summary>
    /// Computes the maximum Eitr that can be transferred into a LandVehicle's internal buffer during a tick.
    /// </summary>
    public static float ComputeMaxInternalChargeTransfer(float deltaSeconds, in LandVehiclePowerConfig config)
    {
      var dt = SanitizeNonNegative(deltaSeconds);
      var chargeRate = SanitizeNonNegative(config.InternalChargeRatePerSecond);
      return chargeRate * dt;
    }

    /// <summary>
    /// Charges the vehicle's internal Eitr buffer using a shared per-tick transfer budget.
    /// Decrements <paramref name="remainingTransferBudget"/> by the transferred amount and returns it.
    /// </summary>
    public static float ChargeInternalEitrWithBudget(
      float currentInternalEitr,
      float internalCapacity,
      float availableEnergy,
      ref float remainingTransferBudget,
      out float updatedInternalEitr)
    {
      var capacity = SanitizeNonNegative(internalCapacity);
      var current = Mathf.Clamp(SanitizeNonNegative(currentInternalEitr), 0f, capacity);
      var available = SanitizeNonNegative(availableEnergy);
      var budget = SanitizeNonNegative(remainingTransferBudget);

      var missing = Mathf.Max(0f, capacity - current);
      if (missing <= 0f || available <= 0f || budget <= 0f)
      {
        updatedInternalEitr = current;
        return 0f;
      }

      var transferred = Mathf.Min(missing, Mathf.Min(budget, available));
      updatedInternalEitr = current + transferred;
      remainingTransferBudget = Mathf.Max(0f, budget - transferred);
      return transferred;
    }

    /// <summary>
    /// Charges the vehicle's internal Eitr buffer from available generator energy, rate-clamped by InternalChargeRatePerSecond.
    /// Returns the exact amount of energy drawn from the generator(s).
    /// </summary>
    public static float ChargeInternalEitr(
      float currentInternalEitr,
      float internalCapacity,
      float availableGeneratorEnergy,
      float deltaSeconds,
      in LandVehiclePowerConfig config,
      out float updatedInternalEitr)
    {
      var budget = ComputeMaxInternalChargeTransfer(deltaSeconds, in config);
      return ChargeInternalEitrWithBudget(
        currentInternalEitr,
        internalCapacity,
        availableGeneratorEnergy,
        ref budget,
        out updatedInternalEitr);
    }

    /// <summary>
    /// Formats a concise Eitr status line for the LandVehicle steering wheel hover text.
    /// </summary>
    public static string FormatHoverStatus(
      float internalEitr,
      float internalCapacity,
      float storageEitr,
      float storageCapacity,
      string? lowPowerMessage = null)
    {
      var safeInternal = SanitizeNonNegative(internalEitr);
      var safeInternalCap = SanitizeNonNegative(internalCapacity);
      var safeStorage = SanitizeNonNegative(storageEitr);
      var safeStorageCap = SanitizeNonNegative(storageCapacity);

      var totalEitr = safeInternal + safeStorage;
      var totalCap = safeInternalCap + safeStorageCap;
      var color = totalEitr <= 0f ? "red" : totalCap > 0f && totalEitr / totalCap < 0.2f ? "orange" : "#66E0FF";

      var status = safeStorageCap > 0f
        ? $"Eitr: <color={color}><b>{totalEitr:F0}/{totalCap:F0}</b></color> (Internal {safeInternal:F0}/{safeInternalCap:F0} + Storage {safeStorage:F0}/{safeStorageCap:F0})"
        : $"Eitr: <color={color}><b>{safeInternal:F0}/{safeInternalCap:F0}</b></color>";

      if (totalEitr <= 0f && !string.IsNullOrEmpty(lowPowerMessage))
      {
        status += $"\n<color=red><b>{lowPowerMessage}</b></color>";
      }

      return status;
    }

    /// <summary>
    /// Formats compact world-space driving HUD text shown above the steering wheel while driving a LandVehicle.
    /// </summary>
    public static string FormatDrivingHudText(
      float internalEitr,
      float internalCapacity,
      float storageEitr,
      float storageCapacity,
      string? stateLabel = null)
    {
      var totalEitr = SanitizeNonNegative(internalEitr) + SanitizeNonNegative(storageEitr);
      var totalCap = SanitizeNonNegative(internalCapacity) + SanitizeNonNegative(storageCapacity);

      string eitrLine;
      if (totalEitr <= 0f)
      {
        eitrLine = $"<color=red>NO EITR ({totalEitr:F0}/{totalCap:F0})</color>";
      }
      else
      {
        var color = totalCap > 0f && totalEitr / totalCap < 0.2f ? "orange" : "#66E0FF";
        eitrLine = $"<color={color}>EITR {totalEitr:F0}/{totalCap:F0}</color>";
      }

      return string.IsNullOrEmpty(stateLabel) ? eitrLine : $"{stateLabel}\n{eitrLine}";
    }
  }
}
