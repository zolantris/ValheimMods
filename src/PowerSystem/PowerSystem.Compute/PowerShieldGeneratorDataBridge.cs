using PowerSystem.Interfaces;
using PowerSystem.Services;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Compute;

public partial class PowerShieldGeneratorData : IPowerComputeZdoSync
{
  public PowerShieldGeneratorData(ZDO zdo) : base(zdo)
  {
    this.zdo = zdo;
    PrefabHash = zdo.GetPrefab();
    OnPropertiesUpdate();
    OnLoad += OnLoadZDOSync;
    OnSave += OnSaveZDOSync;
    Load();
  }

  public void OnSaveZDOSync()
  {
    WithIsValidCheck(validZdo =>
    {
      foreach (var key in _dirtyFields)
      {
        if (key == PowerZdoVars.PowerSystem_ShieldTransferRate)
        {
          PowerZdoDeltaWriter.SetDelta(validZdo, key, TransferRatePerSecond);
        }
      }

      OnSharedConfigSave();
    });
  }

  public void OnLoadZDOSync()
  {
    WithIsValidCheck(validZdo =>
    {
      OnSharedConfigSync();
      TransferRatePerSecond = validZdo.GetFloat(PowerZdoVars.PowerSystem_ShieldTransferRate, TransferRatePerSecondDefault);
    });
  }
}
