// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Globalization;

namespace ValheimVehicles.SharedScripts.Recall
{
  /// <summary>
  /// Pure C# 9.0 codec for reading, writing, and validating Vehicle Recall Tool metadata
  /// stored in <c>ItemDrop.ItemData.m_customData</c>.
  /// </summary>
  public static class RecallItemDataCodec
  {
    public static RecallBindingState Read(IDictionary<string, string>? customData)
    {
      var state = new RecallBindingState();
      if (customData == null)
      {
        return state;
      }

      if (customData.TryGetValue(RecallConstants.CustomDataVehicleId, out var rawId) &&
          int.TryParse(rawId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var vehicleId) &&
          vehicleId != 0)
      {
        state.VehiclePersistentId = vehicleId;
      }

      if (customData.TryGetValue(RecallConstants.CustomDataEpoch, out var rawEpoch) &&
          int.TryParse(rawEpoch, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch) &&
          epoch > 0)
      {
        state.RecallEpoch = epoch;
      }

      if (customData.TryGetValue(RecallConstants.CustomDataVehicleName, out var rawName) &&
          !string.IsNullOrEmpty(rawName))
      {
        state.VehicleName = rawName;
      }

      if (customData.TryGetValue(RecallConstants.CustomDataVehicleVariant, out var rawVariant) &&
          !string.IsNullOrEmpty(rawVariant))
      {
        state.VehicleVariant = rawVariant;
      }

      if (customData.TryGetValue(RecallConstants.CustomDataBindingWorldKey, out var rawWorldKey) &&
          !string.IsNullOrEmpty(rawWorldKey))
      {
        state.WorldKey = rawWorldKey;
      }

      if (customData.TryGetValue(RecallConstants.CustomDataCharge, out var rawCharge) &&
          float.TryParse(rawCharge, NumberStyles.Float, CultureInfo.InvariantCulture, out var charge) &&
          !float.IsNaN(charge) &&
          !float.IsInfinity(charge) &&
          charge > 0f)
      {
        state.StoredCharge = charge;
      }

      return state;
    }

    /// <summary>
    /// Reads recall binding state scoped to <paramref name="worldKey"/>. If the item is currently
    /// bound to a different world, binding fields are cleared in the returned snapshot while
    /// <see cref="RecallBindingState.StoredCharge"/> is preserved.
    /// </summary>
    public static RecallBindingState ReadForWorld(IDictionary<string, string>? customData, string? worldKey)
    {
      var state = Read(customData);
      if (!string.IsNullOrEmpty(state.WorldKey) &&
          !string.IsNullOrEmpty(worldKey) &&
          !string.Equals(state.WorldKey, worldKey, StringComparison.Ordinal))
      {
        return new RecallBindingState
        {
          StoredCharge = state.StoredCharge
        };
      }

      return state;
    }

    public static void Write(IDictionary<string, string> customData, RecallBindingState state)
    {
      if (customData == null) throw new ArgumentNullException(nameof(customData));
      if (state == null) throw new ArgumentNullException(nameof(state));

      var safeVehicleId = state.VehiclePersistentId;
      var safeEpoch = state.RecallEpoch > 0 ? state.RecallEpoch : 0;
      var safeCharge = SanitizeCharge(state.StoredCharge);

      customData[RecallConstants.CustomDataVehicleId] = safeVehicleId.ToString(CultureInfo.InvariantCulture);
      customData[RecallConstants.CustomDataEpoch] = safeEpoch.ToString(CultureInfo.InvariantCulture);
      customData[RecallConstants.CustomDataVehicleName] = state.VehicleName ?? string.Empty;
      customData[RecallConstants.CustomDataVehicleVariant] = state.VehicleVariant ?? string.Empty;
      customData[RecallConstants.CustomDataBindingWorldKey] = state.WorldKey ?? string.Empty;
      customData[RecallConstants.CustomDataCharge] = safeCharge.ToString("R", CultureInfo.InvariantCulture);
    }

    public static void WriteChargeOnly(IDictionary<string, string> customData, float charge, float maxCapacity)
    {
      if (customData == null) throw new ArgumentNullException(nameof(customData));
      var clamped = ClampCharge(charge, maxCapacity);
      customData[RecallConstants.CustomDataCharge] = clamped.ToString("R", CultureInfo.InvariantCulture);
    }

    public static void ClearBinding(IDictionary<string, string> customData)
    {
      if (customData == null) throw new ArgumentNullException(nameof(customData));
      customData[RecallConstants.CustomDataVehicleId] = "0";
      customData[RecallConstants.CustomDataEpoch] = "0";
      customData[RecallConstants.CustomDataVehicleName] = string.Empty;
      customData[RecallConstants.CustomDataVehicleVariant] = string.Empty;
      customData[RecallConstants.CustomDataBindingWorldKey] = string.Empty;
    }

    public static float SanitizeCharge(float charge)
    {
      if (float.IsNaN(charge) || float.IsInfinity(charge) || charge < 0f)
      {
        return 0f;
      }

      return charge;
    }

    public static float ClampCharge(float charge, float maxCapacity)
    {
      var safeCharge = SanitizeCharge(charge);
      if (float.IsNaN(maxCapacity) || float.IsInfinity(maxCapacity) || maxCapacity <= 0f)
      {
        return 0f;
      }

      return safeCharge > maxCapacity ? maxCapacity : safeCharge;
    }

    /// <summary>
    /// Maps stored Eitr charge to a durability bar value, enforcing a small positive floor
    /// when equipped so an empty tool remains selectable for recharging or reconfiguring.
    /// </summary>
    public static float ComputeDisplayedDurability(
      float storedCharge,
      float maxChargeCapacity,
      float maxDurability,
      bool isEquipped)
    {
      if (float.IsNaN(maxDurability) || float.IsInfinity(maxDurability) || maxDurability <= 0f)
      {
        return 0f;
      }

      var clampedCharge = ClampCharge(storedCharge, maxChargeCapacity);
      var ratio = maxChargeCapacity > 0f && !float.IsNaN(maxChargeCapacity) && !float.IsInfinity(maxChargeCapacity)
        ? clampedCharge / maxChargeCapacity
        : 0f;

      if (ratio < 0f) ratio = 0f;
      if (ratio > 1f) ratio = 1f;

      var durability = ratio * maxDurability;
      if (isEquipped && durability < RecallConstants.EquippedEmptyDurabilityFloor)
      {
        return maxDurability < RecallConstants.EquippedEmptyDurabilityFloor
          ? maxDurability
          : RecallConstants.EquippedEmptyDurabilityFloor;
      }

      return durability;
    }

    /// <summary>
    /// Preserves stored Eitr charge when upgrading tool quality (preventing free durability refills)
    /// and computes the re-mapped durability value for the new capacity.
    /// </summary>
    public static float PreserveChargeAcrossUpgrade(
      IDictionary<string, string> customData,
      float previousStoredCharge,
      float newMaxChargeCapacity,
      float newMaxDurability,
      bool isEquipped)
    {
      if (customData == null) throw new ArgumentNullException(nameof(customData));
      var clamped = ClampCharge(previousStoredCharge, newMaxChargeCapacity);
      customData[RecallConstants.CustomDataCharge] = clamped.ToString("R", CultureInfo.InvariantCulture);
      return ComputeDisplayedDurability(clamped, newMaxChargeCapacity, newMaxDurability, isEquipped);
    }
  }
}
