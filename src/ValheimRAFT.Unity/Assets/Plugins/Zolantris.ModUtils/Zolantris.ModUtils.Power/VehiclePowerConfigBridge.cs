// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.BepInExConfig
{
  /// <summary>
  /// Decouples <c>VehicleManager</c> and <c>VehicleMovementController</c> from direct references
  /// to <c>PowerSystemConfig</c> so land vehicles operate with sensible defaults when
  /// <c>PowerSystem</c> is extracted to a standalone assembly.
  /// </summary>
  public static class VehiclePowerConfigBridge
  {
    public static Func<LandVehiclePowerConfig>? ConfigProvider { get; set; }

    public static Func<MechanismAction>? MechanismSwitchDefaultActionProvider { get; set; }

    public static Func<float?>? SwivelEnergyDrainProvider { get; set; }

    public static Func<bool?>? SwivelsRequirePowerProvider { get; set; }

    public static Func<float?>? StationMaxChargeProvider { get; set; }

    public static Func<float?>? StationChargePerSurtlingCoreProvider { get; set; }

    public static Func<bool?>? StationEnableSurtlingCorePowerProvider { get; set; }

    public static Func<bool?>? StationRefundCoresOnDestroyProvider { get; set; }

    public static event Action? OnPowerConsumerConfigUpdated;
    public static event Action? OnVehiclePowerConfigUpdated;
    public static event Action<bool>? OnSwivelPowerRequirementChanged;

    public static LandVehiclePowerConfig GetConfig()
    {
      return ConfigProvider != null ? ConfigProvider() : LandVehiclePowerConfig.Default;
    }

    public static MechanismAction MechanismSwitchDefaultAction =>
      MechanismSwitchDefaultActionProvider != null ? MechanismSwitchDefaultActionProvider() : MechanismAction.None;

    public static float? SwivelEnergyDrain =>
      SwivelEnergyDrainProvider != null ? SwivelEnergyDrainProvider() : null;

    public static bool? SwivelsRequirePower =>
      SwivelsRequirePowerProvider != null ? SwivelsRequirePowerProvider() : null;

    public static float? StationMaxCharge =>
      StationMaxChargeProvider != null ? StationMaxChargeProvider() : null;

    public static float? StationChargePerSurtlingCore =>
      StationChargePerSurtlingCoreProvider != null ? StationChargePerSurtlingCoreProvider() : null;

    public static bool? StationEnableSurtlingCorePower =>
      StationEnableSurtlingCorePowerProvider != null ? StationEnableSurtlingCorePowerProvider() : null;

    public static bool? StationRefundCoresOnDestroy =>
      StationRefundCoresOnDestroyProvider != null ? StationRefundCoresOnDestroyProvider() : null;

    public static bool RequirePower => GetConfig().RequirePower;

    public static float InternalEitrCapacity => Mathf.Max(0f, GetConfig().InternalEitrCapacity);

    public static void RaisePowerConsumerConfigUpdated()
    {
      OnPowerConsumerConfigUpdated?.Invoke();
    }

    public static void RaiseVehiclePowerConfigUpdated()
    {
      OnVehiclePowerConfigUpdated?.Invoke();
    }

    public static void RaiseSwivelPowerRequirementChanged(bool requiresPower)
    {
      OnSwivelPowerRequirementChanged?.Invoke(requiresPower);
    }

    public static void Reset()
    {
      ConfigProvider = null;
      MechanismSwitchDefaultActionProvider = null;
      SwivelEnergyDrainProvider = null;
      SwivelsRequirePowerProvider = null;
      StationMaxChargeProvider = null;
      StationChargePerSurtlingCoreProvider = null;
      StationEnableSurtlingCorePowerProvider = null;
      StationRefundCoresOnDestroyProvider = null;
      OnPowerConsumerConfigUpdated = null;
      OnVehiclePowerConfigUpdated = null;
      OnSwivelPowerRequirementChanged = null;
    }
  }
}
