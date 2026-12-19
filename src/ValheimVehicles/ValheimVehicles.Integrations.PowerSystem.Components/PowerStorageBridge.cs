// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.Structs;

namespace ValheimVehicles.Integrations
{
  public class PowerStorageBridge :
    PowerNetworkDataEntity<PowerStorageBridge, PowerStorageComponent, PowerStorageData>,
    Interactable,
    Hoverable
  {
    public static List<PowerStorageBridge> Instances = new();
    private bool _showPowerFlowDebug;

    public void OnEnable()
    {
      if (!Instances.Contains(this))
      {
        Instances.Add(this);
      }

      this.WaitForPowerSystemNodeData<PowerStorageData>(SetData);
    }

    public void SetData(PowerStorageData data)
    {
      Logic.SetData(data);
    }

    public void OnDisable()
    {
      Instances.Remove(this);
      Instances.RemoveAll(x => !x);
    }

    protected override void RegisterDefaultRPCs()
    {
    }

    public string NetworkId => Data.NetworkId;
    public Vector3 Position => Logic.Position;
    public bool IsActive => Logic.IsActive;
    public Vector3 ConnectorPoint => Logic.ConnectorPoint;
    public bool IsCharging => Logic.IsCharging;

    public void SetNetworkId(string id)
    {
      if (!this.IsNetViewValid(out var netView)) return;
      var idFromZdo = netView.GetZDO().GetString(VehicleZdoVars.PowerSystem_NetworkId);
      Logic.SetNetworkId(idFromZdo);
    }

    public bool Interact(Humanoid user, bool hold, bool alt)
    {
      if (hold) return false;
      _showPowerFlowDebug = !_showPowerFlowDebug;
      return true;
    }

    public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

    public string GetHoverName() => "Eitr Power Storage";
    public float GetHoverOffset() => 0f;

    public string GetHoverText()
    {
      var sb = new StringBuilder();
      var energy = Data != null ? Data.Energy : 0f;
      var capacity = Data != null ? Data.EnergyCapacity : 0f;
      var netId = Data != null ? Data.NetworkId : string.Empty;

      sb.AppendLine($"Eitr Power Storage ({energy:F1} / {capacity:F0})");
      sb.AppendLine($"[<color=yellow><b>E</b></color>] {(_showPowerFlowDebug ? "Hide" : "Show")} Power Flow Debugger");

      if (!_showPowerFlowDebug)
      {
        return sb.ToString().TrimEnd();
      }

      PowerSimulationData simData = null;
      if (!string.IsNullOrEmpty(netId))
      {
        PowerSystemClusterManager.TryBuildPowerNetworkSimData(netId, out simData);
      }
      if (simData != null) sb.AppendLine(PowerFlowDebugFormatter.FormatRateStatus(simData));
      sb.AppendLine(PowerFlowDebugFormatter.Format(netId, simData));

      // Show any Rail Stations & docked Rail Cars drawing Eitr from this network
      var railCtrl = RailNetworkController.Instance;
      if (railCtrl != null && !string.IsNullOrEmpty(netId))
      {
        var linkedStations = 0;
        var chargingCars = 0;
        foreach (var st in railCtrl.Simulation.Graph.Stations.Values)
        {
          if (st == null || !string.Equals(st.PowerNetworkId, netId, StringComparison.Ordinal)) continue;
          linkedStations++;
          foreach (var car in railCtrl.Simulation.Cars.Values)
          {
            if (car == null || car.Status != RailCarStatus.Docked) continue;
            if (!string.Equals(car.CurrentStationId, st.StationId, StringComparison.Ordinal)) continue;
            if (car.OnboardEitr + 0.01f < car.OnboardEitrCapacity)
            {
              chargingCars++;
              sb.AppendLine($"<color=#FFA500>  -> Charging Rail Car '{car.Name}' at {st.Name}: {car.OnboardEitr:F1}/{car.OnboardEitrCapacity:F0}</color>");
            }
          }
        }
        if (linkedStations > 0 && chargingCars == 0)
        {
          sb.AppendLine($"Rail Stations Linked: {linkedStations} (0 cars charging)");
        }
      }

      return sb.ToString().TrimEnd();
    }
  }
}