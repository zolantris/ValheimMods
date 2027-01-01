// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Canonical persisted ZDO key names for the PowerSystem module.
  /// Must remain 100% identical to <c>VehicleZdoVars.PowerSystem_*</c> to preserve v6 save compatibility.
  /// </summary>
  public static class PowerZdoVars
  {
    public const string MBParentIdKey = "MBParentId";
    public static readonly int MBParentIdHash = PowerPrefabNames.GetStableHashCode(MBParentIdKey);
    public const string MBPositionKey = "MBPosition";
    public static readonly int MBPositionHash = PowerPrefabNames.GetStableHashCode(MBPositionKey);

    public const string PowerSystem_IsActive = "PowerSystem_IsActive";
    public const string PowerSystem_NetworkId = "PowerSystem_NetworkId";
    public const string PowerSystem_Energy = "PowerSystem_StoredEnergy";
    public const string PowerSystem_Fuel = "PowerSystem_StoredFuel";
    public const string PowerSystem_FuelOutputRate = "PowerSystem_FuelOutputRate";
    public const string PowerSystem_FuelType = "PowerSystem_FuelType";
    public const string PowerSystem_EnergyCapacity = "PowerSystem_StoredEnergyCapacity";
    public const string PowerSystem_StoredFuelCapacity = "PowerSystem_StoredFuelCapacity";
    public const string PowerSystem_IsForceDeactivated = "PowerSystem_ForceDeactivated";
    public const string PowerSystem_IsRunning = "PowerSystem_IsRunning";
    public const string PowerSystem_IsDemanding = "PowerSystem_IsDemanding";
    public const string PowerSystem_BasePowerConsumption = "PowerSystem_BasePowerConsumption";
    public const string PowerSystem_Intensity_Level = "PowerSystem_ConsumerLevel";
    public const string PowerSystem_SharingMode = "ValheimVehicles_PowerSharingMode";
    public const string PowerSystem_Channel = "ValheimVehicles_PowerChannel";
    public const string PowerSystem_IgnoreVehicles = "ValheimVehicles_PowerIgnoreVehicles";

    public static readonly string[] AllPowerZdoKeys =
    {
      PowerSystem_IsActive,
      PowerSystem_NetworkId,
      PowerSystem_Energy,
      PowerSystem_Fuel,
      PowerSystem_FuelOutputRate,
      PowerSystem_FuelType,
      PowerSystem_EnergyCapacity,
      PowerSystem_StoredFuelCapacity,
      PowerSystem_IsForceDeactivated,
      PowerSystem_IsRunning,
      PowerSystem_IsDemanding,
      PowerSystem_BasePowerConsumption,
      PowerSystem_Intensity_Level,
      PowerSystem_SharingMode,
      PowerSystem_Channel,
      PowerSystem_IgnoreVehicles
    };

    public static bool IsPowerZdoKey(string? key)
    {
      if (string.IsNullOrEmpty(key)) return false;
      for (var i = 0; i < AllPowerZdoKeys.Length; i++)
      {
        if (string.Equals(AllPowerZdoKeys[i], key, System.StringComparison.Ordinal))
        {
          return true;
        }
      }
      return false;
    }
  }
}
