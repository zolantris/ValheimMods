// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace ValheimVehicles.SharedScripts.Recall
{
  /// <summary>
  /// Pure C# 9.0 math for the Vehicle Recall Beacon internal Eitr buffer:
  /// manual Refined Eitr fueling, automatic PowerSystem top-up, and tool charging transfers.
  /// </summary>
  public static class RecallBeaconStorageCore
  {
    public static float SanitizeNonNegative(float value)
    {
      if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
      {
        return 0f;
      }

      return value;
    }

    public static float ClampEnergy(float energy, float capacity)
    {
      var safeCap = SanitizeNonNegative(capacity);
      var safeEnergy = SanitizeNonNegative(energy);
      return safeEnergy > safeCap ? safeCap : safeEnergy;
    }

    public static float ComputeMissingEnergy(float currentEnergy, float capacity)
    {
      var safeCap = SanitizeNonNegative(capacity);
      var safeEnergy = ClampEnergy(currentEnergy, safeCap);
      var missing = safeCap - safeEnergy;
      return missing < 0f ? 0f : missing;
    }

    /// <summary>
    /// Converts manually fed Refined Eitr items into beacon internal energy.
    /// Returns the actual energy added (0 if full or invalid input).
    /// </summary>
    public static float ApplyManualEitrFuel(
      float currentEnergy,
      float capacity,
      int itemCount,
      float energyPerEitrItem,
      out float newEnergy,
      out int itemsConsumed)
    {
      var safeCap = SanitizeNonNegative(capacity);
      var safeCurrent = ClampEnergy(currentEnergy, safeCap);
      var safePerItem = SanitizeNonNegative(energyPerEitrItem);

      if (itemCount <= 0 || safePerItem <= 0f || safeCurrent >= safeCap)
      {
        newEnergy = safeCurrent;
        itemsConsumed = 0;
        return 0f;
      }

      var missing = safeCap - safeCurrent;
      var maxItemsNeeded = (int)Math.Ceiling(missing / safePerItem);
      itemsConsumed = Math.Min(itemCount, Math.Max(1, maxItemsNeeded));
      var added = Math.Min(missing, itemsConsumed * safePerItem);
      newEnergy = ClampEnergy(safeCurrent + added, safeCap);
      return newEnergy - safeCurrent;
    }

    /// <summary>
    /// Computes how much energy the beacon should request from PowerSystem on this tick.
    /// </summary>
    public static float ComputeAutoPullRequest(
      float currentEnergy,
      float capacity,
      float ratePerSecond,
      float deltaTime)
    {
      var missing = ComputeMissingEnergy(currentEnergy, capacity);
      var safeRate = SanitizeNonNegative(ratePerSecond);
      var safeDt = SanitizeNonNegative(deltaTime);
      if (missing <= 0f || safeRate <= 0f || safeDt <= 0f)
      {
        return 0f;
      }

      var step = safeRate * safeDt;
      return step > missing ? missing : step;
    }

    /// <summary>
    /// Transfers energy atomically from the beacon's internal buffer to a player's Recall Tool.
    /// Returns the exact energy transferred.
    /// </summary>
    public static float TransferToTool(
      float beaconEnergy,
      float beaconCapacity,
      float toolCharge,
      float toolMaxCapacity,
      float ratePerSecond,
      float deltaTime,
      out float newBeaconEnergy,
      out float newToolCharge)
    {
      var safeBeaconCap = SanitizeNonNegative(beaconCapacity);
      var safeBeacon = ClampEnergy(beaconEnergy, safeBeaconCap);
      var safeToolCap = SanitizeNonNegative(toolMaxCapacity);
      var safeTool = ClampEnergy(toolCharge, safeToolCap);
      var safeRate = SanitizeNonNegative(ratePerSecond);
      var safeDt = SanitizeNonNegative(deltaTime);

      var toolMissing = safeToolCap - safeTool;
      if (safeBeacon <= 0f || toolMissing <= 0f || safeRate <= 0f || safeDt <= 0f)
      {
        newBeaconEnergy = safeBeacon;
        newToolCharge = safeTool;
        return 0f;
      }

      var maxTransfer = safeRate * safeDt;
      var transferred = Math.Min(maxTransfer, Math.Min(safeBeacon, toolMissing));
      newBeaconEnergy = ClampEnergy(safeBeacon - transferred, safeBeaconCap);
      newToolCharge = ClampEnergy(safeTool + transferred, safeToolCap);
      return transferred;
    }
  }
}
