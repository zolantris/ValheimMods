using System;
using PowerSystem.Enums;
using PowerSystem.Interfaces;
using PowerSystem.Services;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Compute;

public partial class PowerShieldEmitterData : IPowerComputeZdoSync
{
  public PowerShieldEmitterData(ZDO zdo) : base(zdo)
  {
    this.zdo = zdo;
    PrefabHash = zdo.GetPrefab();
    ConfigureForType(ResolveTypeFromPrefabHash(PrefabHash));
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
        switch (key)
        {
          case PowerZdoVars.PowerSystem_ShieldEnabled:
            if (validZdo.GetBool(key, true) != IsUserEnabled)
            {
              validZdo.Set(key, IsUserEnabled);
            }
            break;
          case PowerZdoVars.PowerSystem_ShieldHealth:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, Health);
            break;
          case PowerZdoVars.PowerSystem_ShieldMaxHealth:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, MaxHealth);
            break;
          case PowerZdoVars.PowerSystem_ShieldRadius:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, ConfiguredRadius);
            break;
          case PowerZdoVars.PowerSystem_ShieldWidth:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, PanelWidth);
            break;
          case PowerZdoVars.PowerSystem_ShieldHeight:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, PanelHeight);
            break;
          case PowerZdoVars.PowerSystem_ShieldCooldownRemaining:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, CooldownRemainingSeconds);
            break;
          case PowerZdoVars.PowerSystem_ShieldAttackMode:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, (int)AttackMode);
            break;
          case PowerZdoVars.PowerSystem_ShieldType:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, (int)ShieldType);
            break;
          case PowerZdoVars.PowerSystem_ShieldState:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, (int)CurrentState);
            break;
          case PowerZdoVars.PowerSystem_ShieldCustomArea:
            PowerZdoDeltaWriter.SetDelta(validZdo, key, CustomHullSurfaceArea);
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
      OnSharedConfigSync();

      var defaultType = ResolveTypeFromPrefabHash(validZdo.GetPrefab());
      var rawType = validZdo.GetInt(PowerZdoVars.PowerSystem_ShieldType, (int)defaultType);
      ShieldType = Enum.IsDefined(typeof(PowerShieldType), rawType)
        ? (PowerShieldType)rawType
        : defaultType;

      IsUserEnabled = validZdo.GetBool(PowerZdoVars.PowerSystem_ShieldEnabled, true);
      MaxHealth = validZdo.GetFloat(PowerZdoVars.PowerSystem_ShieldMaxHealth, MaxHealth);
      Health = validZdo.GetFloat(PowerZdoVars.PowerSystem_ShieldHealth, MaxHealth);
      ConfiguredRadius = validZdo.GetFloat(PowerZdoVars.PowerSystem_ShieldRadius, ConfiguredRadius);
      PanelWidth = validZdo.GetFloat(PowerZdoVars.PowerSystem_ShieldWidth, PanelWidth);
      PanelHeight = validZdo.GetFloat(PowerZdoVars.PowerSystem_ShieldHeight, PanelHeight);
      CooldownRemainingSeconds = validZdo.GetFloat(PowerZdoVars.PowerSystem_ShieldCooldownRemaining, 0f);
      CustomHullSurfaceArea = validZdo.GetFloat(PowerZdoVars.PowerSystem_ShieldCustomArea, CustomHullSurfaceArea);

      var rawAttackMode = validZdo.GetInt(PowerZdoVars.PowerSystem_ShieldAttackMode, (int)AttackModeDefault);
      AttackMode = Enum.IsDefined(typeof(PowerShieldAttackMode), rawAttackMode)
        ? (PowerShieldAttackMode)rawAttackMode
        : AttackModeDefault;

      var rawState = validZdo.GetInt(PowerZdoVars.PowerSystem_ShieldState, (int)CurrentState);
      CurrentState = Enum.IsDefined(typeof(PowerShieldState), rawState)
        ? (PowerShieldState)rawState
        : PowerShieldState.Unpowered;

      if (ShieldType == PowerShieldType.Dome)
      {
        EffectiveRadius = ConfiguredRadius;
      }
    });
  }
}
