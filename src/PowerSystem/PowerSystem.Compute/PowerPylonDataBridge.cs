using PowerSystem.Config;
using PowerSystem.Interfaces;
namespace PowerSystem.Compute;

/// ZDO integration
public partial class PowerPylonData : IPowerComputeZdoSync
{
  public PowerPylonData(ZDO zdo)
  {
    this.zdo = zdo;
    ConnectionRange = PowerSystemConfig.PowerPylonRange?.Value ?? PowerRangePylonDefault;
    PrefabHash = zdo.m_prefab;

    OnNetworkIdChange += HandleNetworkIdUpdate;
    OnLoad += OnLoadZDOSync;
    Load();
  }

  public void OnLoadZDOSync()
  {
    // shared config
    OnSharedConfigSync(true);
  }
}