using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.PowerSystem.Interfaces;
using ValheimVehicles.Shared.Constants;
namespace ValheimVehicles.SharedScripts.PowerSystem.Compute;

/// <summary>
/// Integration level class.
/// </summary>
public partial class PowerStorageData : IPowerComputeZdoSync
{
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDO construction wrapper; storage calculations are covered in the shared data model.")]
  public PowerStorageData(ZDO zdo) : base(zdo)
  {
    this.zdo = zdo;
    PrefabHash = zdo.GetPrefab();
    OnLoad += OnLoadZDOSync;
    OnSave += OnSaveZDOSync;
    Load();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDO persistence wrapper; authority and storage field writes cannot run headlessly.")]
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
          case VehicleZdoVars.PowerSystem_Energy:
            ValheimExtensions.SetDelta(validZdo, key, Energy);
            break;
          case VehicleZdoVars.PowerSystem_EnergyCapacity:
            ValheimExtensions.SetDelta(validZdo, key, EnergyCapacity);
            break;
        }
      }
      // shared config
      OnSharedConfigSave();
    });
  }

  // This is meant for integration
  [ExcludeFromCodeCoverage(Justification = "Unity/Valheim ZDO load wrapper; storage calculations are covered in the shared data model.")]
  public void OnLoadZDOSync()
  {
    WithIsValidCheck(validZdo =>
    {
      // shared config
      OnSharedConfigSync();
      Energy = validZdo.GetFloat(VehicleZdoVars.PowerSystem_Energy, 0);
      EnergyCapacity = validZdo.GetFloat(VehicleZdoVars.PowerSystem_EnergyCapacity, EnergyCapacityDefault);
    });
  }
}