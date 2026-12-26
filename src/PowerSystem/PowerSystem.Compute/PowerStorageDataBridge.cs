using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using Zolantris.ModUtils.Power;
namespace PowerSystem.Compute;

/// <summary>
/// Integration level class.
/// </summary>
public partial class PowerStorageData : IPowerComputeZdoSync
{
  public PowerStorageData(ZDO zdo) : base(zdo)
  {
    this.zdo = zdo;
    PrefabHash = zdo.GetPrefab();
    OnLoad += OnLoadZDOSync;
    OnSave += OnSaveZDOSync;
    Load();
  }

  public void OnSaveZDOSync()
  {
    WithIsValidCheck(validZdo =>
    {
      if (ZNet.instance != null && ZNet.instance.IsServer() && !validZdo.IsOwner())
      {
        validZdo.SetOwner(ZDOMan.GetSessionID());
      }

      foreach (var key in _dirtyFields)
      {
        switch (key)
        {
          case PowerZdoVars.PowerSystem_Energy:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, Energy);
            break;
          case PowerZdoVars.PowerSystem_EnergyCapacity:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, EnergyCapacity);
            break;
        }
      }
      // shared config
      OnSharedConfigSave();
    });
  }

  // This is meant for integration
  public void OnLoadZDOSync()
  {
    WithIsValidCheck(validZdo =>
    {
      // shared config
      OnSharedConfigSync();
      Energy = validZdo.GetFloat(PowerZdoVars.PowerSystem_Energy, 0);
      EnergyCapacity = validZdo.GetFloat(PowerZdoVars.PowerSystem_EnergyCapacity, EnergyCapacityDefault);
    });
  }
}