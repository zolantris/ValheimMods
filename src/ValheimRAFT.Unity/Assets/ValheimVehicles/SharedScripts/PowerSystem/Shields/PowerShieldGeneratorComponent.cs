// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using PowerSystem.Compute;
using UnityEngine;

namespace PowerSystem.SharedScripts
{
  /// <summary>
  /// Shared Unity component backing a PowerSystem Shield Generator piece.
  /// </summary>
  public class PowerShieldGeneratorComponent : PowerNodeComponentBase
  {
    [Header("Power Shield Generator Settings")]
    [SerializeField] private PowerShieldGeneratorData m_data = new PowerShieldGeneratorData();

    public PowerShieldGeneratorData Data => m_data;
    public override bool IsActive => Data != null && Data.IsActive;
    public float TransferRatePerSecond => Data != null ? Data.GetEffectiveTransferRatePerSecond() : 0f;

    public void SetData(PowerShieldGeneratorData data)
    {
      if (data != null)
      {
        m_data = data;
      }
    }
  }
}
