// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Integrations
{
  /// <summary>
  /// Bridges <see cref="VehiclePowerConfigBridge"/> events to <see cref="SwivelComponent"/>
  /// so Swivel integration carries zero direct reference to PowerSystemConfig.
  /// </summary>
  public static class SwivelPowerConfigSync
  {
    private static bool _subscribed;

    public static bool IsSubscribed => _subscribed;

    public static void EnsureSubscribed()
    {
      if (_subscribed) return;
      _subscribed = true;
      VehiclePowerConfigBridge.OnPowerConsumerConfigUpdated += HandleConsumerConfigUpdated;
      VehiclePowerConfigBridge.OnVehiclePowerConfigUpdated += HandleVehiclePowerConfigUpdated;
      VehiclePowerConfigBridge.OnSwivelPowerRequirementChanged += HandleSwivelPowerRequirementChanged;
      PowerServiceRegistry.OnServiceChanged += HandlePowerServiceChanged;
    }

    public static void Unsubscribe()
    {
      if (!_subscribed) return;
      _subscribed = false;
      VehiclePowerConfigBridge.OnPowerConsumerConfigUpdated -= HandleConsumerConfigUpdated;
      VehiclePowerConfigBridge.OnVehiclePowerConfigUpdated -= HandleVehiclePowerConfigUpdated;
      VehiclePowerConfigBridge.OnSwivelPowerRequirementChanged -= HandleSwivelPowerRequirementChanged;
      PowerServiceRegistry.OnServiceChanged -= HandlePowerServiceChanged;
    }

    public static void SyncFromCurrentConfig()
    {
      var requiresPower = VehiclePowerConfigBridge.SwivelsRequirePower ??
                          PowerServiceRegistry.Current.DoSwivelsRequirePower;
      HandleSwivelPowerRequirementChanged(requiresPower);

      if (VehiclePowerConfigBridge.SwivelEnergyDrain.HasValue)
      {
        HandleVehiclePowerConfigUpdated();
      }
      else if (!PowerServiceRegistry.Current.IsPowerSystemActive)
      {
        foreach (var swivel in SwivelComponent.Instances)
        {
          if (swivel != null)
          {
            swivel.swivelPowerConsumer = null;
          }
        }
      }
    }

    private static void HandlePowerServiceChanged(IPowerService _)
    {
      SyncFromCurrentConfig();
    }

    private static void HandleConsumerConfigUpdated()
    {
      foreach (var swivel in SwivelComponent.Instances)
      {
        if (swivel != null)
        {
          swivel.UpdateBasePowerConsumption();
        }
      }
    }

    private static void HandleVehiclePowerConfigUpdated()
    {
      var drain = VehiclePowerConfigBridge.SwivelEnergyDrain;
      if (drain.HasValue)
      {
        SwivelComponent.SwivelEnergyDrain = drain.Value;
      }

      foreach (var swivel in SwivelComponent.Instances)
      {
        if (swivel == null) continue;
        swivel.UpdatePowerConsumer();
        swivel.UpdateBasePowerConsumption();
      }
    }

    private static void HandleSwivelPowerRequirementChanged(bool requiresPower)
    {
      SwivelComponent.IsPoweredSwivel = requiresPower;
    }
  }
}
