// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Interfaces;
using ValheimVehicles.Structs;
using ZdoWatcher;

namespace ValheimVehicles.SharedScripts
{
  public class MechanismSwitchCustomConfig : ISerializableConfig<MechanismSwitchCustomConfig, IMechanismSwitchConfig>, IPrefabConfig<MechanismSwitchCustomConfig>, IMechanismSwitchConfig
  {
    public MechanismAction SelectedAction = MechanismAction.None;
    public int TargetSwivelId = 0;
    public SwivelComponent? TargetSwivel;
    public VehicleDockRole DockRole = VehicleDockRole.Child;
    public string TargetStationId = string.Empty;
    public MechanismSwitchCustomConfig Config => this;

    public void ApplyFrom(IMechanismSwitchConfig component)
    {
      SelectedAction = component.SelectedAction;
      TargetSwivelId = component.TargetSwivel != null && component.TargetSwivel.TryGetComponent(out ZNetView view) && view.GetZDO() != null
        ? ZdoWatchController.Instance.GetOrCreatePersistentID(view.GetZDO())
        : component.TargetSwivelId;
      TargetSwivel = ResolveSwivel(TargetSwivelId);
      DockRole = component.DockRole;
      TargetStationId = component.TargetStationId ?? string.Empty;
    }

    public int GetStableHashCode()
    {
      unchecked
      {
        var hash = 17;
        hash = hash * 31 + SelectedAction.GetHashCode();
        hash = hash * 31 + TargetSwivelId;
        hash = hash * 31 + DockRole.GetHashCode();
        hash = hash * 31 + (TargetStationId ?? string.Empty).GetHashCode();
        return hash;
      }
    }

    public void ApplyTo(IMechanismSwitchConfig component)
    {
      component.SelectedAction = SelectedAction;
      component.TargetSwivelId = TargetSwivelId;
      component.TargetSwivel = ResolveSwivel(TargetSwivelId);
      component.DockRole = DockRole;
      component.TargetStationId = TargetStationId ?? string.Empty;
    }

    public MechanismSwitchCustomConfig Load(ZDO zdo, IMechanismSwitchConfig component, string[]? filterKeys)
    {
      var rawRole = zdo.GetInt(VehicleZdoVars.Mechanism_Dock_Role, (int)VehicleDockRole.Child);
      var dockRole = Enum.IsDefined(typeof(VehicleDockRole), rawRole)
        ? (VehicleDockRole)rawRole
        : VehicleDockRole.Child;

      return new MechanismSwitchCustomConfig
      {
        SelectedAction = ParseAction(zdo.GetString(VehicleZdoVars.ToggleSwitchAction, nameof(MechanismAction.None))),
        TargetSwivelId = zdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TargetId, 0),
        DockRole = dockRole,
        TargetStationId = zdo.GetString(VehicleZdoVars.Mechanism_Dock_TargetStationId, string.Empty)
      };
    }

    public void Save(ZDO zdo, MechanismSwitchCustomConfig config, string[]? filterKeys)
    {
      zdo.Set(VehicleZdoVars.ToggleSwitchAction, config.SelectedAction.ToString());
      zdo.Set(VehicleZdoVars.Mechanism_Swivel_TargetId, config.TargetSwivelId);
      zdo.Set(VehicleZdoVars.Mechanism_Dock_Role, (int)config.DockRole);
      zdo.Set(VehicleZdoVars.Mechanism_Dock_TargetStationId, config.TargetStationId ?? string.Empty);
    }

    public void Serialize(ZPackage pkg)
    {
      pkg.Write((int)SelectedAction);
      pkg.Write(TargetSwivelId);
      pkg.Write((int)DockRole);
      pkg.Write(TargetStationId ?? string.Empty);
    }

    public MechanismSwitchCustomConfig Deserialize(ZPackage pkg)
    {
      pkg.SetPos(0); // Always reset read pointer otherwise we start at end and fail.

      var action = (MechanismAction)pkg.ReadInt();
      var swivelId = pkg.ReadInt();
      var role = VehicleDockRole.Child;
      var stationId = string.Empty;

      if (pkg.GetPos() < pkg.Size())
      {
        var rawRole = pkg.ReadInt();
        role = Enum.IsDefined(typeof(VehicleDockRole), rawRole)
          ? (VehicleDockRole)rawRole
          : VehicleDockRole.Child;
      }

      if (pkg.GetPos() < pkg.Size())
      {
        stationId = pkg.ReadString() ?? string.Empty;
      }

      return new MechanismSwitchCustomConfig
      {
        SelectedAction = action,
        TargetSwivelId = swivelId,
        DockRole = role,
        TargetStationId = stationId
      };
    }

    public static SwivelComponent? ResolveSwivel(int id)
    {
      if (id == 0 || ZdoWatchController.Instance == null) return null;
      var netView = ZdoWatchController.Instance.GetInstance(id);
      if (netView == null) return null;
      return netView.GetComponent<SwivelComponent>();
    }

    private static MechanismAction ParseAction(string actionString)
    {
      return Enum.TryParse(actionString, out MechanismAction result) ? result : MechanismAction.None;
    }

    MechanismAction IMechanismSwitchConfig.SelectedAction
    {
      get => SelectedAction;
      set => SelectedAction = value;
    }

    int IMechanismSwitchConfig.TargetSwivelId
    {
      get => TargetSwivelId;
      set => TargetSwivelId = value;
    }

    SwivelComponent? IMechanismSwitchConfig.TargetSwivel
    {
      get => ResolveSwivel(TargetSwivelId);
      set => TargetSwivelId = value != null && value.TryGetComponent(out ZNetView view) && view.GetZDO() != null
        ? ZdoWatchController.Instance.GetOrCreatePersistentID(view.GetZDO())
        : 0;
    }

    VehicleDockRole IMechanismSwitchConfig.DockRole
    {
      get => DockRole;
      set => DockRole = value;
    }

    string IMechanismSwitchConfig.TargetStationId
    {
      get => TargetStationId;
      set => TargetStationId = value ?? string.Empty;
    }
  }
}