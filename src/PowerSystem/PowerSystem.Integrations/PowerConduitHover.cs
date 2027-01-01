using PowerSystem.Components;
using UnityEngine;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using PowerSystem.UI;
using Zolantris.ModUtils.Power;
namespace PowerSystem.Integrations;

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
    var raw = PowerHoverComponent.GetPowerConduitHoverText(_plateComponent.Data) +
              "\n" + PowerHoverComponent.GetOpenSettingsHoverHint();
    return PowerHoverComponent.LocalizeHoverText(raw);
  }

  public string GetHoverName()
  {
    return _plateComponent.Data.Mode == PowerConduitMode.Charge
      ? PowerLocalization.Localize(PowerLocalization.Key_ChargePlateName, "Power Charge Plate")
      : PowerLocalization.Localize(PowerLocalization.Key_DrainPlateName, "Power Drain Plate");
  }

  public float GetHoverOffset()
  {
    return 0f;
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    if (hold || !PowerHoverComponent.IsRunModifierHeld()) return false;
    var zdo = _nview != null && _nview.IsValid() ? _nview.GetZDO() : null;
    PowerUIEvents.RequestOpenPowerPiece(zdo, GetHoverName());
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }
}