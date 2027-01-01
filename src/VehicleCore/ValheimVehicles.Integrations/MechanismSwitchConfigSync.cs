// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using ValheimVehicles.Components;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Interfaces;
using ValheimVehicles.Structs;
using ZdoWatcher;

namespace ValheimVehicles.Integrations;

public class MechanismSwitchConfigSync : PrefabConfigSync<MechanismSwitchCustomConfig, IMechanismSwitchConfig>
{
  private void HandleSetSelectedAction(MechanismAction action)
  {
    var config = new MechanismSwitchCustomConfig();
    config.ApplyFrom(Config);
    config.SelectedAction = action;
    CommitConfigChange(config);
  }

  public void HandleSetSelectedSwivelId(int persistentSwivelId)
  {
    var config = new MechanismSwitchCustomConfig();
    config.ApplyFrom(Config);
    config.SetSingleSwivelTarget(persistentSwivelId);

    CommitConfigChange(config);
  }

  public void HandleSetSwivelTargets(
    IReadOnlyList<MechanismSwivelTargetEntry>? targets,
    MechanismSwivelTriggerMode triggerMode)
  {
    var config = new MechanismSwitchCustomConfig();
    config.ApplyFrom(Config);
    config.SwivelTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(triggerMode);
    config.SetSwivelTargets(targets);

    CommitConfigChange(config);
  }

  public void HandleSetSwivelSyncPhase(bool phaseAtTarget)
  {
    var config = new MechanismSwitchCustomConfig();
    config.ApplyFrom(Config);
    config.SwivelSyncPhaseAtTarget = phaseAtTarget;

    CommitConfigChange(config);
  }

  public virtual void Request_SetSelectedAction(MechanismAction action)
  {
    if (!this.IsNetViewValid(out var netView)) return;

    if (netView.IsOwner())
    {
      HandleSetSelectedAction(action);
    }
    else
    {
      var pkg = new ZPackage();
      pkg.Write((int)action);
      netView.InvokeRPC(netView.GetZDO().GetOwner(), nameof(RPC_SetSelectedAction), pkg);
    }
  }

  public virtual void Request_SetSwivelTargetId(int persistentSwivelId)
  {
    if (!this.IsNetViewValid(out var netView)) return;

    if (netView.IsOwner())
    {
      HandleSetSelectedSwivelId(persistentSwivelId);
    }
    else
    {
      var pkg = new ZPackage();
      pkg.Write(persistentSwivelId);
      netView.InvokeRPC(netView.GetZDO().GetOwner(), nameof(RPC_SetSwivelTargetId), pkg);
    }
  }

  public virtual void Request_SetSwivelTargets(
    IReadOnlyList<MechanismSwivelTargetEntry>? targets,
    MechanismSwivelTriggerMode triggerMode)
  {
    if (!this.IsNetViewValid(out var netView)) return;

    if (netView.IsOwner())
    {
      HandleSetSwivelTargets(targets, triggerMode);
    }
    else
    {
      var pkg = new ZPackage();
      pkg.Write((int)MechanismSwivelTriggerCore.NormalizeTriggerMode(triggerMode));
      pkg.Write(MechanismSwivelTargetsCodec.Serialize(targets));
      netView.InvokeRPC(netView.GetZDO().GetOwner(), nameof(RPC_SetSwivelTargets), pkg);
    }
  }

  public virtual void Request_SetSwivelSyncPhase(bool phaseAtTarget)
  {
    if (!this.IsNetViewValid(out var netView)) return;

    if (netView.IsOwner())
    {
      HandleSetSwivelSyncPhase(phaseAtTarget);
    }
    else
    {
      var pkg = new ZPackage();
      pkg.Write(phaseAtTarget);
      netView.InvokeRPC(netView.GetZDO().GetOwner(), nameof(RPC_SetSwivelSyncPhase), pkg);
    }
  }

  public virtual void Request_ClearSwivelId()
  {
    Request_SetSwivelTargetId(0);
  }

  private void RPC_SetSelectedAction(long sender, ZPackage pkg)
  {
    if (!this.IsNetViewValid(out var netView)) return;
    if (!netView.IsOwner() || !ZNet.instance.IsServer()) return;

    pkg.SetPos(0);

    var action = (MechanismAction)pkg.ReadInt();
    HandleSetSelectedAction(action);
  }

  private void RPC_SetSwivelTargetId(long sender, ZPackage pkg)
  {
    if (!this.IsNetViewValid(out var netView) || !netView.IsOwner()) return;
    pkg.SetPos(0);

    var persistentSwivelId = pkg.ReadInt();
    HandleSetSelectedSwivelId(persistentSwivelId);
  }

  private void RPC_SetSwivelTargets(long sender, ZPackage pkg)
  {
    if (!this.IsNetViewValid(out var netView) || !netView.IsOwner()) return;
    pkg.SetPos(0);

    var triggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode((MechanismSwivelTriggerMode)pkg.ReadInt());
    var rawTargets = pkg.ReadString() ?? string.Empty;
    var targets = MechanismSwivelTargetsCodec.Deserialize(rawTargets);
    HandleSetSwivelTargets(targets, triggerMode);
  }

  private void RPC_SetSwivelSyncPhase(long sender, ZPackage pkg)
  {
    if (!this.IsNetViewValid(out var netView) || !netView.IsOwner()) return;
    pkg.SetPos(0);

    var phaseAtTarget = pkg.ReadBool();
    HandleSetSwivelSyncPhase(phaseAtTarget);
  }

  public override void RegisterRPCListeners()
  {
    base.RegisterRPCListeners();

    rpcHandler?.Register<ZPackage>(nameof(RPC_SetSelectedAction), RPC_SetSelectedAction);
    rpcHandler?.Register<ZPackage>(nameof(RPC_SetSwivelTargetId), RPC_SetSwivelTargetId);
    rpcHandler?.Register<ZPackage>(nameof(RPC_SetSwivelTargets), RPC_SetSwivelTargets);
    rpcHandler?.Register<ZPackage>(nameof(RPC_SetSwivelSyncPhase), RPC_SetSwivelSyncPhase);
  }
}