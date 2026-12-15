using UnityEngine;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Helpers;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.UI;

namespace ValheimVehicles.Components;

/// <summary>
/// Utility placement component for <see cref="PrefabNames.WaterMaskEditModeToggle"/>.
/// Shows a live hover preview on the placement ghost, and toggles water mask collider edit mode on placement before self-deleting.
/// </summary>
public class WaterMaskEditModeToggleComponent : DelayedSelfDeletingComponent
{
  private HoverFadeText? _hoverFadeText;
  private static readonly Vector3 HoverOffset = Vector3.up * 1f;

  private void Awake()
  {
    delayTimeInSeconds = 0f;
  }

  protected override void OnGhostStart()
  {
    _hoverFadeText = HoverFadeText.CreateHoverFadeText(transform);
    if (_hoverFadeText != null)
    {
      _hoverFadeText.transform.SetGlobalScale(Vector3.one);
      _hoverFadeText.SetFadeTime(9999f);
    }
  }

  protected override void OnPlaced()
  {
    VehicleCommands.SetColliderEditMode(true, isManual: true);
    WaterZoneEditorPanel.ShowConfigurator();
  }

  private void FixedUpdate()
  {
    if (!IsGhost || _hoverFadeText == null) return;

    _hoverFadeText.transform.position = transform.position + HoverOffset;
    _hoverFadeText.SetText("Water Mask Configurator\nPlace to open configurator & show masks");

    if (!_hoverFadeText.isActiveAndEnabled || !_hoverFadeText.IsVisible())
    {
      _hoverFadeText.Show();
    }
  }
}
