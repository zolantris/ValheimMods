// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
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
    public Component? TargetSwivel;
    public MechanismSwivelTriggerMode SwivelTriggerMode = MechanismSwivelTriggerMode.SyncAll;
    public List<MechanismSwivelTargetEntry> SwivelTargets = new();
    public bool SwivelSyncPhaseAtTarget;
    public VehicleDockRole DockRole = VehicleDockRole.Child;
    public string TargetStationId = string.Empty;
    public MechanismSwitchCustomConfig Config => this;

    public List<MechanismSwivelTargetEntry> GetNormalizedSwivelTargets()
    {
      var normalized = MechanismSwivelTargetsCodec.NormalizeList(SwivelTargets);
      if (normalized.Count == 0 && TargetSwivelId != 0)
      {
        normalized.Add(new MechanismSwivelTargetEntry(TargetSwivelId, MechanismSwivelTargetMode.StartToEnd));
      }

      return normalized;
    }

    public void SetSwivelTargets(IReadOnlyList<MechanismSwivelTargetEntry>? targets)
    {
      SwivelTargets = MechanismSwivelTargetsCodec.NormalizeList(targets);
      TargetSwivelId = SwivelTargets.Count > 0 ? SwivelTargets[0].SwivelId : 0;
      TargetSwivel = ResolveSwivel(TargetSwivelId);
    }

    public void SetSingleSwivelTarget(int persistentSwivelId)
    {
      if (persistentSwivelId == 0)
      {
        SwivelTargets = new List<MechanismSwivelTargetEntry>();
        TargetSwivelId = 0;
        TargetSwivel = null;
        return;
      }

      SwivelTargets = new List<MechanismSwivelTargetEntry>
      {
        new MechanismSwivelTargetEntry(persistentSwivelId, MechanismSwivelTargetMode.StartToEnd)
      };
      TargetSwivelId = persistentSwivelId;
      TargetSwivel = ResolveSwivel(persistentSwivelId);
    }

    public void ApplyFrom(IMechanismSwitchConfig component)
    {
      SelectedAction = component.SelectedAction;
      SwivelTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(component.SwivelTriggerMode);
      SwivelSyncPhaseAtTarget = component.SwivelSyncPhaseAtTarget;

      var normalized = MechanismSwivelTargetsCodec.NormalizeList(component.SwivelTargets);
      if (normalized.Count == 0)
      {
        var singleId = component.TargetSwivel != null && component.TargetSwivel.TryGetComponent(out ZNetView view) && view.GetZDO() != null
          ? ZdoWatchController.Instance.GetOrCreatePersistentID(view.GetZDO())
          : component.TargetSwivelId;
        if (singleId != 0)
        {
          normalized.Add(new MechanismSwivelTargetEntry(singleId, MechanismSwivelTargetMode.StartToEnd));
        }
      }

      SwivelTargets = normalized;
      TargetSwivelId = normalized.Count > 0 ? normalized[0].SwivelId : 0;
      TargetSwivel = ResolveSwivel(TargetSwivelId);
      DockRole = component.DockRole;
      TargetStationId = component.TargetStationId ?? string.Empty;
    }

    public int GetStableHashCode()
    {
      unchecked
      {
        var normalizedTargets = GetNormalizedSwivelTargets();
        var serializedTargets = MechanismSwivelTargetsCodec.Serialize(normalizedTargets);
        var normalizedTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(SwivelTriggerMode);
        var primaryId = normalizedTargets.Count > 0 ? normalizedTargets[0].SwivelId : TargetSwivelId;

        var hash = 17;
        hash = hash * 31 + SelectedAction.GetHashCode();
        hash = hash * 31 + primaryId;
        hash = hash * 31 + normalizedTriggerMode.GetHashCode();
        hash = hash * 31 + serializedTargets.GetHashCode();
        hash = hash * 31 + SwivelSyncPhaseAtTarget.GetHashCode();
        hash = hash * 31 + DockRole.GetHashCode();
        hash = hash * 31 + (TargetStationId ?? string.Empty).GetHashCode();
        return hash;
      }
    }

    public void ApplyTo(IMechanismSwitchConfig component)
    {
      var normalizedTargets = GetNormalizedSwivelTargets();
      var primaryId = normalizedTargets.Count > 0 ? normalizedTargets[0].SwivelId : 0;

      component.SelectedAction = SelectedAction;
      component.SwivelTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(SwivelTriggerMode);
      component.SwivelTargets = normalizedTargets;
      component.SwivelSyncPhaseAtTarget = SwivelSyncPhaseAtTarget;
      var resolvedSwivel = ResolveSwivel(primaryId);
      component.TargetSwivelId = primaryId;
      if (resolvedSwivel != null || primaryId == 0)
      {
        component.TargetSwivel = resolvedSwivel;
      }
      component.DockRole = DockRole;
      component.TargetStationId = TargetStationId ?? string.Empty;
    }

    public MechanismSwitchCustomConfig Load(ZDO zdo, IMechanismSwitchConfig component, string[]? filterKeys)
    {
      var rawRole = zdo.GetInt(VehicleZdoVars.Mechanism_Dock_Role, (int)VehicleDockRole.Child);
      var dockRole = Enum.IsDefined(typeof(VehicleDockRole), rawRole)
        ? (VehicleDockRole)rawRole
        : VehicleDockRole.Child;

      var legacyTargetId = zdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TargetId, 0);
      var rawTargets = zdo.GetString(VehicleZdoVars.Mechanism_Swivel_Targets, string.Empty);
      var targets = MechanismSwivelTargetsCodec.Deserialize(rawTargets, legacyTargetId);
      var primaryId = targets.Count > 0 ? targets[0].SwivelId : 0;

      var rawTriggerMode = zdo.GetInt(
        VehicleZdoVars.Mechanism_Swivel_TriggerMode,
        (int)MechanismSwivelTriggerMode.SyncAll);
      var triggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode((MechanismSwivelTriggerMode)rawTriggerMode);
      var syncPhaseAtTarget = zdo.GetBool(VehicleZdoVars.Mechanism_Swivel_SyncPhaseAtTarget, false);

      return new MechanismSwitchCustomConfig
      {
        SelectedAction = ParseAction(zdo.GetString(VehicleZdoVars.ToggleSwitchAction, nameof(MechanismAction.None))),
        TargetSwivelId = primaryId,
        SwivelTriggerMode = triggerMode,
        SwivelTargets = targets,
        SwivelSyncPhaseAtTarget = syncPhaseAtTarget,
        DockRole = dockRole,
        TargetStationId = zdo.GetString(VehicleZdoVars.Mechanism_Dock_TargetStationId, string.Empty)
      };
    }

    public void Save(ZDO zdo, MechanismSwitchCustomConfig config, string[]? filterKeys)
    {
      var normalizedTargets = config.GetNormalizedSwivelTargets();
      var primaryId = normalizedTargets.Count > 0 ? normalizedTargets[0].SwivelId : 0;
      var normalizedTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(config.SwivelTriggerMode);

      zdo.Set(VehicleZdoVars.ToggleSwitchAction, config.SelectedAction.ToString());
      zdo.Set(VehicleZdoVars.Mechanism_Swivel_TargetId, primaryId);
      zdo.Set(VehicleZdoVars.Mechanism_Swivel_TriggerMode, (int)normalizedTriggerMode);
      zdo.Set(VehicleZdoVars.Mechanism_Swivel_Targets, MechanismSwivelTargetsCodec.Serialize(normalizedTargets));
      zdo.Set(VehicleZdoVars.Mechanism_Swivel_SyncPhaseAtTarget, config.SwivelSyncPhaseAtTarget);
      zdo.Set(VehicleZdoVars.Mechanism_Dock_Role, (int)config.DockRole);
      zdo.Set(VehicleZdoVars.Mechanism_Dock_TargetStationId, config.TargetStationId ?? string.Empty);
    }

    public void Serialize(ZPackage pkg)
    {
      var normalizedTargets = GetNormalizedSwivelTargets();
      var primaryId = normalizedTargets.Count > 0 ? normalizedTargets[0].SwivelId : 0;
      var normalizedTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(SwivelTriggerMode);

      pkg.Write((int)SelectedAction);
      pkg.Write(primaryId);
      pkg.Write((int)DockRole);
      pkg.Write(TargetStationId ?? string.Empty);
      pkg.Write((int)normalizedTriggerMode);
      pkg.Write(MechanismSwivelTargetsCodec.Serialize(normalizedTargets));
      pkg.Write(SwivelSyncPhaseAtTarget);
    }

    public MechanismSwitchCustomConfig Deserialize(ZPackage pkg)
    {
      pkg.SetPos(0); // Always reset read pointer otherwise we start at end and fail.

      var action = (MechanismAction)pkg.ReadInt();
      var swivelId = pkg.ReadInt();
      var role = VehicleDockRole.Child;
      var stationId = string.Empty;
      var triggerMode = MechanismSwivelTriggerMode.SyncAll;
      var rawTargets = string.Empty;
      var syncPhaseAtTarget = false;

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

      if (pkg.GetPos() < pkg.Size())
      {
        triggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode((MechanismSwivelTriggerMode)pkg.ReadInt());
      }

      if (pkg.GetPos() < pkg.Size())
      {
        rawTargets = pkg.ReadString() ?? string.Empty;
      }

      if (pkg.GetPos() < pkg.Size())
      {
        syncPhaseAtTarget = pkg.ReadBool();
      }

      var targets = MechanismSwivelTargetsCodec.Deserialize(rawTargets, swivelId);
      var primaryId = targets.Count > 0 ? targets[0].SwivelId : 0;

      return new MechanismSwitchCustomConfig
      {
        SelectedAction = action,
        TargetSwivelId = primaryId,
        SwivelTriggerMode = triggerMode,
        SwivelTargets = targets,
        SwivelSyncPhaseAtTarget = syncPhaseAtTarget,
        DockRole = role,
        TargetStationId = stationId
      };
    }

    public static Component? ResolveSwivel(int id)
    {
      if (id == 0) return null;
      return SwivelRuntimeBridgeRegistry.Current.ResolveSwivelComponent(id);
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

    Component? IMechanismSwitchConfig.TargetSwivel
    {
      get => ResolveSwivel(TargetSwivelId);
      set => TargetSwivelId = value != null && value.TryGetComponent(out ZNetView view) && view.GetZDO() != null
        ? ZdoWatchController.Instance.GetOrCreatePersistentID(view.GetZDO())
        : 0;
    }

    MechanismSwivelTriggerMode IMechanismSwitchConfig.SwivelTriggerMode
    {
      get => SwivelTriggerMode;
      set => SwivelTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(value);
    }

    List<MechanismSwivelTargetEntry> IMechanismSwitchConfig.SwivelTargets
    {
      get => SwivelTargets;
      set => SwivelTargets = MechanismSwivelTargetsCodec.NormalizeList(value);
    }

    bool IMechanismSwitchConfig.SwivelSyncPhaseAtTarget
    {
      get => SwivelSyncPhaseAtTarget;
      set => SwivelSyncPhaseAtTarget = value;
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