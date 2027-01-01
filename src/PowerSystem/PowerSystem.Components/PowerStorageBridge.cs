using PowerSystem.Enums;
using PowerSystem.Integrations;
using PowerSystem.UI;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.SharedScripts;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Components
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
      var idFromZdo = netView.GetZDO().GetString(PowerZdoVars.PowerSystem_NetworkId);
      Logic.SetNetworkId(idFromZdo);
    }

    public bool Interact(Humanoid user, bool hold, bool alt)
    {
      if (hold) return false;
      if (PowerHoverComponent.IsRunModifierHeld())
      {
        var nview = GetComponent<ZNetView>();
        var zdo = nview != null && nview.IsValid() ? nview.GetZDO() : null;
        PowerUIEvents.RequestOpenPowerPiece(zdo, GetHoverName());
        return true;
      }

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
      var channel = Data != null && !string.IsNullOrEmpty(Data.Channel) ? Data.Channel : "default";
      var sharingLabel = Data != null && Data.SharingMode == PowerSharingMode.Shared ? "Shared" : "Internal";
      var ignoreVehicles = Data != null && Data.IgnoreVehicles;

      sb.AppendLine($"Eitr Power Storage ({energy:F1} / {capacity:F0})");
      sb.AppendLine($"Channel: {channel} | Sharing: {sharingLabel}{(ignoreVehicles ? " | Ignore Vehicles" : string.Empty)}");
      sb.AppendLine(PowerHoverComponent.GetOpenSettingsHoverHint());
      var debugToggleLine = $"[<color=yellow><b>$KEY_Use</b></color>] {(_showPowerFlowDebug ? "Hide" : "Show")} Power Flow Debugger";
      sb.AppendLine(PowerHoverComponent.LocalizeHoverText(debugToggleLine));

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

      // Allow optional add-ons (e.g., RailSystem) to append network diagnostics via shared registry
      PowerNetworkDebugRegistry.AppendDebugLines(netId, sb);

      return sb.ToString().TrimEnd();
    }
  }
}