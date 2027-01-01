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

    public const string PowerSystem_ShieldEnabled = "ValheimVehicles_ShieldEnabled";
    public const string PowerSystem_ShieldHealth = "ValheimVehicles_ShieldHealth";
    public const string PowerSystem_ShieldMaxHealth = "ValheimVehicles_ShieldMaxHealth";
    public const string PowerSystem_ShieldRadius = "ValheimVehicles_ShieldRadius";
    public const string PowerSystem_ShieldWidth = "ValheimVehicles_ShieldWidth";
    public const string PowerSystem_ShieldHeight = "ValheimVehicles_ShieldHeight";
    public const string PowerSystem_ShieldCooldownRemaining = "ValheimVehicles_ShieldCooldownRemaining";
    public const string PowerSystem_ShieldAttackMode = "ValheimVehicles_ShieldAttackMode";
    public const string PowerSystem_ShieldType = "ValheimVehicles_ShieldType";
    public const string PowerSystem_ShieldTransferRate = "ValheimVehicles_ShieldTransferRate";
    public const string PowerSystem_ShieldState = "ValheimVehicles_ShieldState";
    public const string PowerSystem_ShieldCustomArea = "ValheimVehicles_ShieldCustomArea";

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
      PowerSystem_Channel
    };

    public static readonly string[] AllShieldZdoKeys =
    {
      PowerSystem_ShieldEnabled,
      PowerSystem_ShieldHealth,
      PowerSystem_ShieldMaxHealth,
      PowerSystem_ShieldRadius,
      PowerSystem_ShieldWidth,
      PowerSystem_ShieldHeight,
      PowerSystem_ShieldCooldownRemaining,
      PowerSystem_ShieldAttackMode,
      PowerSystem_ShieldType,
      PowerSystem_ShieldTransferRate,
      PowerSystem_ShieldState,
      PowerSystem_ShieldCustomArea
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

    public static bool IsShieldZdoKey(string? key)
    {
      if (string.IsNullOrEmpty(key)) return false;
      for (var i = 0; i < AllShieldZdoKeys.Length; i++)
      {
        if (string.Equals(AllShieldZdoKeys[i], key, System.StringComparison.Ordinal))
        {
          return true;
        }
      }
      return false;
    }
  }
}
