using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.PowerSystem;
using ValheimVehicles.UI;
namespace ValheimVehicles.Integrations;

public class PowerConduitHover : MonoBehaviour, Hoverable, Interactable
{
  private PowerConduitPlateBridge _plateComponent;
  private ZNetView _nview;

  public void Awake()
  {
    _plateComponent = GetComponent<PowerConduitPlateBridge>();
    _nview = GetComponent<ZNetView>();
  }

  public string GetHoverText()
  {
    if (!_plateComponent || _plateComponent.Data == null) return string.Empty;
    return PowerHoverComponent.GetPowerConduitHoverText(_plateComponent.Data) +
           "\n[<color=yellow><b>Hold E</b></color>] Power Settings & Debugger";
  }

  public string GetHoverName()
  {
    return _plateComponent.Data.Mode == PowerConduitMode.Charge ? ModTranslations.PowerConduit_ChargePlate_Name : ModTranslations.PowerConduit_DrainPlate_Name;
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (!hold) return false;
    var zdo = _nview != null && _nview.IsValid() ? _nview.GetZDO() : null;
    PowerUIEvents.RequestOpenPowerPiece(zdo, GetHoverName());
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }
}