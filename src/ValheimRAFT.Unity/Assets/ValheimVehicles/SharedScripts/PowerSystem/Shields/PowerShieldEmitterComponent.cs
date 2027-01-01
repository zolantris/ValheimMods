// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using PowerSystem.Compute;
using PowerSystem.Enums;
using UnityEngine;

namespace PowerSystem.SharedScripts
{
  /// <summary>
  /// Shared Unity component backing a PowerSystem Shield Emitter piece (Dome, 4x4, 8x8, or Custom convex hull).
  /// </summary>
  public class PowerShieldEmitterComponent : PowerNodeComponentBase
  {
    [Header("Power Shield Emitter Settings")]
    [SerializeField] private PowerShieldEmitterData m_data = new PowerShieldEmitterData();

    public PowerShieldEmitterData Data => m_data;
    public override bool IsActive => Data != null && Data.IsBarrierDeployed;
    public PowerShieldType ShieldType => Data != null ? Data.ShieldType : PowerShieldType.Dome;
    public PowerShieldState CurrentState => Data != null ? Data.CurrentState : PowerShieldState.Unpowered;

    public event Action<PowerShieldHitResult>? OnShieldDamaged;
    public event Action? OnShieldOverloaded;

    public void SetData(PowerShieldEmitterData data)
    {
      if (data != null)
      {
        m_data = data;
      }
    }

    public PowerShieldHitResult ApplyDamage(float damage, Vector3 hitPoint, float nowTime)
    {
      if (Data == null)
      {
        return new PowerShieldHitResult
        {
          Absorbed = false,
          OverflowDamage = damage > 0f ? damage : 0f
        };
      }

      var result = Data.ApplyIncomingDamage(damage, hitPoint, nowTime);
      if (result.Absorbed)
      {
        OnShieldDamaged?.Invoke(result);
      }
      if (result.TriggeredOverload)
      {
        OnShieldOverloaded?.Invoke();
      }
      return result;
    }
  }
}
