using ValheimVehicles.Components;
using ValheimVehicles.Helpers;
using ValheimVehicles.RPC;
using ValheimVehicles.Integrations;
using ValheimVehicles.Services;
using Zolantris.ModUtils.Interfaces;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.UI;

namespace ValheimVehicles.Integrations;

/// <summary>
/// This gets around the non-generic usage of MonoBehavior. We have to directly make this class extension and then are able to AddComponent etc.
/// </summary>
public class SwivelConfigSync : PrefabConfigSync<SwivelCustomConfig, ISwivelConfig>
{
  public override void OnLoad()
  {
    if (controller == null) return;

    var swivel = (SwivelComponent)controller;

    if (SwivelUIPanelComponentIntegration.Instance != null)
    {
      // Only update if currently bound to this swivel
      var panel = SwivelUIPanelComponent.Instance as SwivelUIPanelComponentIntegration;
      if (panel != null && panel.CurrentSwivel == swivel)
      {
        panel.SyncUIFromPartialConfig(Config);
      }
    }

    swivel.SetSwivelName(Config.SwivelName);
    swivel.mode = Config.Mode;
    swivel.currentMotionState = Config.MotionState;
    swivel.InterpolationSpeed = Config.InterpolationSpeed;
    swivel.hingeAxes = Config.HingeAxes;
    swivel.SetMaxEuler(Config.MaxEuler);
    swivel.SetMovementOffset(Config.MovementOffset);
    swivel.SetStartPosition(Config.StartPosition);
    swivel.SetStartEuler(Config.StartEuler);
    swivel.SetActivationTrigger(Config.ActivationTrigger);
    swivel.SetStationDockedState(Config.StationDockedState);
    swivel.SetLoopMode(Config.LoopMode);
    swivel.SetMaxLoops(Config.MaxLoops);
    swivel.SetLoopDelayMode(Config.LoopDelayMode);
    swivel.SetLoopDelaySeconds(Config.LoopDelaySeconds);

    if (swivel is SwivelComponentBridge bridge &&
        ZNet.instance != null &&
        ZNet.instance.IsServer() &&
        bridge.IsNetViewValid(out var netView))
    {
      var zdo = netView.GetZDO();
      if (zdo != null && zdo.IsValid())
      {
        SwivelPrefabConfigRPC.Server_OnSwivelConfigLoaded(zdo, Config);
        VehicleDockSwivelTriggerService.ReconcileSwivel(zdo, bridge.transform.position);
        RailServiceRegistry.Current.TryReconcileSwivelDockState(bridge);
      }
    }
  }
}
