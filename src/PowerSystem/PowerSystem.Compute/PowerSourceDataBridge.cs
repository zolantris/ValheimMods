using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Compute;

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
          case PowerZdoVars.PowerSystem_IsRunning:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, IsRunning);
            break;
          case PowerZdoVars.PowerSystem_Fuel:
            ConsolidateFuel();
            PowerZdoDeltaWriter.SetDelta(validZdo, key, Fuel);
            break;
          case PowerZdoVars.PowerSystem_FuelOutputRate:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, OutputRate);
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

      Fuel = validZdo.GetFloat(PowerZdoVars.PowerSystem_Fuel);
      FuelCapacity = validZdo.GetFloat(PowerZdoVars.PowerSystem_StoredFuelCapacity, FuelCapacityDefault);
      OutputRate = validZdo.GetFloat(PowerZdoVars.PowerSystem_FuelOutputRate, OutputRateDefault);
    });
  }
}