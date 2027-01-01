using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.SharedScripts;
using PowerSystem.UI;
using Zolantris.ModUtils.Power;
namespace PowerSystem.Integrations;

public class PowerPylonComponentIntegration : PowerPylon, Hoverable, Interactable, IPowerNetView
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
    StartCoroutine(PowerNetViewHelpers.WaitForPowerZNetView(this, (nv) =>
    {
      if (ZNet.instance != null && ZNet.instance.IsDedicated())
      {
        nv.m_zdo.SetOwner(ZDOMan.GetSessionID());
      }
      SyncNetworkIdFromZdo();
      base.Start();
    }));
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

    var netId = zdo.GetString(PowerZdoVars.PowerSystem_NetworkId, string.Empty);
    if (!string.IsNullOrEmpty(netId))
    {
      SetNetworkId(netId);
    }
  }

  public string GetHoverText()
  {
    SyncNetworkIdFromZdo();
    var baseString = "";

    baseString += PowerLocalization.Localize(PowerLocalization.Key_PowerPylonName, "Power Pylon");

    baseString += PowerNetworkController.CanShowNetworkData
      ? $"\n{PowerLocalization.Localize(PowerLocalization.Key_PylonShowNetworkInfo, "[E] Show Network Info")}"
      : $"\n{PowerLocalization.Localize(PowerLocalization.Key_PylonHideNetworkInfo, "[E] Hide Network Info")}";

    if (PowerNetworkController.CanShowNetworkData)
    {
      baseString += PowerNetworkController.GetNetworkPowerStatusString(NetworkId);
    }

    baseString += "\n" + PowerHoverComponent.GetOpenSettingsHoverHint();

    return PowerHoverComponent.LocalizeHoverText(baseString);
  }

  public string GetHoverName()
  {
    SyncNetworkIdFromZdo();
    var pylonName = PowerLocalization.Localize(PowerLocalization.Key_PowerPylonName, "Power Pylon");
    return string.IsNullOrEmpty(NetworkId)
      ? pylonName
      : $"{pylonName} (Network: {NetworkId})";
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
    if (hold) return false;
    if (PowerHoverComponent.IsRunModifierHeld())
    {
      var zdo = m_nview != null && m_nview.IsValid() ? m_nview.GetZDO() : null;
      PowerUIEvents.RequestOpenPowerPiece(zdo, PowerLocalization.Localize(PowerLocalization.Key_PowerPylonName, "Power Pylon"));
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