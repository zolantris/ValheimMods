using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.PowerSystem.Interfaces;
using ValheimVehicles.Shared.Constants;

namespace ValheimVehicles.SharedScripts.PowerSystem.Compute;

public partial class PowerSourceData : IPowerComputeZdoSync
{
  public PowerSourceData(ZDO zdo)
  {
    this.zdo = zdo;
    PrefabHash = zdo.m_prefab;

    OnNetworkIdChange += HandleNetworkIdUpdate;
    OnLoad += OnLoadZDOSync;
    OnSave += OnSaveZDOSync;
    Load();

    OnPropertiesUpdate();
  }

  public void OnSaveZDOSync()
  {
    WithIsValidCheck(validZdo =>
    {
      // Server owns the simulation. If a client still owns the ZDO its stale fuel value overwrites ours
      // (causing 13 -> 1.03 -> 0 -> 13 flicker), so claim ownership before writing.
      if (ZNet.instance != null && ZNet.instance.IsServer() && !validZdo.IsOwner())
      {
        validZdo.SetOwner(ZDOMan.GetSessionID());
      }

      foreach (var key in _dirtyFields)
      {
        switch (key)
        {
          case VehicleZdoVars.PowerSystem_IsRunning:
            ValheimExtensions.SetDelta(validZdo, key, IsRunning);
            break;
          case VehicleZdoVars.PowerSystem_Fuel:
            ConsolidateFuel();
            ValheimExtensions.SetDelta(validZdo, key, Fuel);
            break;
          case VehicleZdoVars.PowerSystem_FuelOutputRate:
            ValheimExtensions.SetDelta(validZdo, key, OutputRate);
            break;
        }
      }
      OnSharedConfigSave();
    });
  }

  public void OnLoadZDOSync()
  {
    WithIsValidCheck(validZdo =>
    {
      // shared config
      OnSharedConfigSync();

      Fuel = validZdo.GetFloat(VehicleZdoVars.PowerSystem_Fuel);
      FuelCapacity = validZdo.GetFloat(VehicleZdoVars.PowerSystem_StoredFuelCapacity, FuelCapacityDefault);
      OutputRate = validZdo.GetFloat(VehicleZdoVars.PowerSystem_FuelOutputRate, OutputRateDefault);
    });
  }
}