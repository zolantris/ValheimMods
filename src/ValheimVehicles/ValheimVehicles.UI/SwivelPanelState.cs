using UnityEngine;

namespace ValheimVehicles.UI;

public enum SwivelPanelTab
{
  Connection,
  Config
}

public enum SwivelConfigUnavailableReason
{
  None,
  NoMechanismContext,
  NoSwivelSelected,
  SwivelUnavailable
}

public sealed class SwivelPanelState
{
  public SwivelPanelTab ActiveTab { get; private set; } = SwivelPanelTab.Connection;
  public bool HasUnsavedConnectionChanges { get; private set; }
  public bool HasUnsavedConfigChanges { get; private set; }

  public void Open(SwivelPanelTab tab)
  {
    ActiveTab = tab;
    HasUnsavedConnectionChanges = false;
    HasUnsavedConfigChanges = false;
  }

  public void SelectTab(SwivelPanelTab tab)
  {
    ActiveTab = tab;
  }

  public void MarkConnectionEdited()
  {
    HasUnsavedConnectionChanges = true;
  }

  public void MarkConnectionSaved()
  {
    HasUnsavedConnectionChanges = false;
  }

  public void MarkConfigEdited()
  {
    HasUnsavedConfigChanges = true;
  }

  public void MarkConfigSaved()
  {
    HasUnsavedConfigChanges = false;
  }

  public static SwivelConfigUnavailableReason GetConfigUnavailableReason(
    bool hasMechanismContext,
    int selectedSwivelId,
    bool hasResolvedSwivel)
  {
    if (!hasResolvedSwivel && selectedSwivelId != 0)
    {
      return SwivelConfigUnavailableReason.SwivelUnavailable;
    }

    if (!hasResolvedSwivel)
    {
      return hasMechanismContext
        ? SwivelConfigUnavailableReason.NoSwivelSelected
        : SwivelConfigUnavailableReason.NoMechanismContext;
    }

    return SwivelConfigUnavailableReason.None;
  }

  public static float GetAxisValue(Vector3 value, int axis)
  {
    return axis switch
    {
      0 => value.x,
      1 => value.y,
      _ => value.z
    };
  }

  public static Vector3 SetAxisValue(Vector3 value, int axis, float component)
  {
    if (axis == 0) value.x = component;
    else if (axis == 1) value.y = component;
    else value.z = component;
    return value;
  }
}
