using PowerSystem.Integrations;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.SharedScripts;

namespace PowerSystem.Components
{
  public class PowerConsumerBridge :
    PowerNetworkDataEntity<PowerConsumerBridge, PowerConsumerComponent, PowerConsumerData>
  {
    public string NetworkId => Data.NetworkId;
    public Vector3 Position => transform.position;
    public Vector3 ConnectorPoint => transform.position;
    public bool IsActive => Data.IsActive;
    public bool IsDemanding => Data.IsDemanding;
    public bool IsPowerDenied =>
      Zolantris.ModUtils.Power.PowerServiceRegistry.IsPowerSystemActive &&
      Data != null &&
      !Data.CanRunConsumerForDeltaTime(1f);

    public void SetData(PowerConsumerData data)
    {
      Logic.SetData(data);
    }
    public static List<PowerConsumerBridge> Instances = new();

    public void OnEnable()
    {
      if (!Instances.Contains(this))
      {
        Instances.Add(this);
      }
      this.WaitForPowerSystemNodeData<PowerConsumerData>(SetData);
    }

    public void OnDisable()
    {
      Instances.Remove(this);
      Instances.RemoveAll(x => !x);
    }

    protected override void RegisterDefaultRPCs()
    {
    }
  }
}