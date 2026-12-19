using System.Diagnostics.CodeAnalysis;
using ValheimVehicles.Constants;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.SharedScripts.PowerSystem.Compute;
using ValheimVehicles.UI;
namespace ValheimVehicles.Integrations;

[ExcludeFromCodeCoverage]
public class PowerPylonComponentIntegration : PowerPylon, Hoverable, Interactable, INetView
{
  protected override void Awake()
  {
    m_nview = GetComponent<ZNetView>();
    // don't do anything when we aren't initialized.
    base.Awake();
  }

  /// <summary>
  /// Do not call base method until we are initialized.
  /// </summary>
  protected override void Start()
  {
    this.WaitForZNetView((nv) =>
    {
      if (ZNet.instance.IsDedicated())
      {
        nv.m_zdo.SetOwner(ZDOMan.GetSessionID());
      }
      SyncNetworkIdFromZdo();
      base.Start();
    });
  }

  private void SyncNetworkIdFromZdo()
  {
    var zdo = m_nview != null && m_nview.IsValid() ? m_nview.GetZDO() : null;
    if (zdo == null) return;

    if (PowerSystemRegistry.TryGetData<PowerPylonData>(zdo, out var data) && data != null && !string.IsNullOrEmpty(data.NetworkId))
    {
      SetNetworkId(data.NetworkId);
      return;
    }

    var netId = zdo.GetString(VehicleZdoVars.PowerSystem_NetworkId, string.Empty);
    if (!string.IsNullOrEmpty(netId))
    {
      SetNetworkId(netId);
    }
  }

  public string GetHoverText()
  {
    SyncNetworkIdFromZdo();
    var baseString = "";

    baseString += ModTranslations.PowerPylon_Name;

    baseString += PowerNetworkController.CanShowNetworkData ? $"\n{ModTranslations.PowerPylon_NetworkInformation_Show}" : $"\n{ModTranslations.PowerPylon_NetworkInformation_Hide}";

    if (PowerNetworkController.CanShowNetworkData)
    {
      baseString += PowerNetworkController.GetNetworkPowerStatusString(NetworkId);
    }

    baseString += "\n[<color=yellow><b>Hold E</b></color>] Power Settings & Debugger";

    return baseString;
  }

  public string GetHoverName()
  {
    SyncNetworkIdFromZdo();
    return string.IsNullOrEmpty(NetworkId)
      ? ModTranslations.PowerPylon_Name
      : $"{ModTranslations.PowerPylon_Name} (Network: {NetworkId})";
  }

  public float GetHoverOffset()
  {
    return 0f;
  }
  public ZNetView? m_nview
  {
    get;
    set;
  }
  public ZDO? m_zdo
  {
    get;
    set;
  }
  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold)
    {
      var zdo = m_nview != null && m_nview.IsValid() ? m_nview.GetZDO() : null;
      PowerUIEvents.RequestOpenPowerPiece(zdo, ModTranslations.PowerPylon_Name);
      return true;
    }

    PowerNetworkController.CanShowNetworkData = !PowerNetworkController.CanShowNetworkData;
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }
}