using System.Collections.Generic;
using PowerSystem.Compute;
using PowerSystem.Integrations;
using PowerSystem.Services;
using PowerSystem.SharedScripts;
using PowerSystem.UI;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Components;

/// <summary>
/// Valheim bridge for the PowerSystem Shield Generator piece.
/// Connects to a PowerSystem network and provides Eitr-to-shield transfer bandwidth
/// and dome radius / integrity bonuses to connected shield emitters.
/// </summary>
public class PowerShieldGeneratorBridge :
  PowerNetworkDataEntity<PowerShieldGeneratorBridge, PowerShieldGeneratorComponent, PowerShieldGeneratorData>,
  Hoverable,
  Interactable
{
  public static readonly List<PowerShieldGeneratorBridge> Instances = new();

  private float _lastHoldInteractTime = -10f;

  public string NetworkId => Data != null ? Data.NetworkId : string.Empty;
  public float TransferRatePerSecond => Data != null ? Data.GetEffectiveTransferRatePerSecond() : 0f;

  public void SetData(PowerShieldGeneratorData data)
  {
    if (data == null) return;
    Data = data;
    Logic.SetData(data);
  }

  public void OnEnable()
  {
    if (!Instances.Contains(this))
    {
      Instances.Add(this);
    }
    this.WaitForPowerSystemNodeData<PowerShieldGeneratorData>(SetData);
  }

  public void OnDisable()
  {
    Instances.Remove(this);
    Instances.RemoveAll(x => x == null);
  }

  protected override void RegisterDefaultRPCs()
  {
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (!hold) return false;
    if (Time.unscaledTime - _lastHoldInteractTime < 0.75f) return true;
    _lastHoldInteractTime = Time.unscaledTime;

    var zdo = m_nview != null && m_nview.IsValid() ? m_nview.GetZDO() : Data?.zdo;
    if (zdo == null || !zdo.IsValid()) return false;

    PowerUIEvents.RequestOpenPowerPiece(
      zdo,
      PowerLocalization.Localize(PowerLocalization.Key_ShieldGeneratorName, "Shield Generator"));
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  public string GetHoverText()
  {
    var title = PowerLocalization.Localize(PowerLocalization.Key_ShieldGeneratorName, "Shield Generator");
    var transferLabel = PowerLocalization.Localize(PowerLocalization.Key_ShieldTransferRateLabel, "Transfer Rate");
    var settingsHint = PowerLocalization.Localize(
      PowerLocalization.Key_ShieldInteractSettings,
      "[<color=yellow><b>Hold $KEY_Use</b></color>] Power & Shield Settings");

    var rate = TransferRatePerSecond;
    var delivered = Data != null ? Data.LastDeliveredEnergyPerSecond : 0f;
    var connectedCount = Data != null ? Data.ConnectedShieldCount : 0;

    return $"{title}\n{transferLabel}: {MathUtils.RoundToHundredth(delivered)}/{MathUtils.RoundToHundredth(rate)} Eitr/s (Shields: {connectedCount})\n{PowerNetworkController.GetNetworkPowerStatusString(NetworkId)}\n{settingsHint}";
  }

  public string GetHoverName()
  {
    return PowerLocalization.Localize(PowerLocalization.Key_ShieldGeneratorName, "Shield Generator");
  }

  public float GetHoverOffset()
  {
    return 0f;
  }
}
