// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System;
using UnityEngine;
using PowerSystem.Compute;

#endregion

namespace PowerSystem.SharedScripts
{
  public class PowerConsumerComponent : PowerNodeComponentBase
  {

    [Header("Power Consumption Settings")]
    [SerializeField] private PowerConsumerData m_data = new();
    public PowerConsumerData Data => m_data;
    public bool IsDemanding => Data.IsDemanding;
    public override bool IsActive => Data.IsActive;
    public bool IsPowerDenied => !Data.CanRunConsumerForDeltaTime.Invoke(1f);
    public event Action<float>? OnPowerSupplied;
    public event Action? OnPowerDenied;
    public void SetData(PowerConsumerData data)
    {
      m_data = data;
    }
    public void SetDemandState(bool val)
    {
      Data.IsDemanding = val;
    }
  }
}