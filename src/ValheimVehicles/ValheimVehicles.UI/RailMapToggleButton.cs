using System;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.UI;

/// <summary>
/// Compact uGUI toggle button attached to Valheim's large World Map root
/// (Minimap.m_largeRoot) allowing players to toggle rail pylon/route pins
/// directly from the world map without leaving the map view.
/// </summary>
[ExcludeFromCodeCoverage]
public class RailMapToggleButton : MonoBehaviour
{
  private Button? _button;
  private Text? _label;

  public static void AttachToMinimap(Minimap minimap)
  {
    if (minimap == null || minimap.m_largeRoot == null || GUIManager.Instance == null) return;
    if (minimap.m_largeRoot.GetComponentInChildren<RailMapToggleButton>(true) != null) return;

    var btnGo = GUIManager.Instance.CreateButton(
      GetButtonLabel(RailConfig.ShowRoutesOnMap?.Value ?? false),
      minimap.m_largeRoot.transform,
      new Vector2(1f, 0f),
      new Vector2(1f, 0f),
      new Vector2(-18f, 86f),
      165f,
      30f);

    if (btnGo == null) return;
    btnGo.name = "ValheimVehicles_RailPylonMapToggle";

    var rt = btnGo.GetComponent<RectTransform>();
    if (rt != null)
    {
      rt.pivot = new Vector2(1f, 0f);
      rt.anchoredPosition = new Vector2(-18f, 86f);
    }

    var toggle = btnGo.AddComponent<RailMapToggleButton>();
    toggle.Initialize(btnGo.GetComponent<Button>(), btnGo.GetComponentInChildren<Text>());
  }

  public static string GetButtonLabel(bool showPylons)
  {
    return showPylons
      ? ResolveText(ModTranslations.RailMap_TogglePylonsOn, "Rail Pylons: On")
      : ResolveText(ModTranslations.RailMap_TogglePylonsOff, "Rail Pylons: Off");
  }

  private static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  private void Initialize(Button? button, Text? label)
  {
    _button = button;
    _label = label;
    if (_button != null) _button.onClick.AddListener(OnToggleClicked);
    if (RailConfig.ShowRoutesOnMap != null) RailConfig.ShowRoutesOnMap.SettingChanged += HandleConfigChanged;
    RefreshVisual();
  }

  private void OnDestroy()
  {
    if (_button != null) _button.onClick.RemoveListener(OnToggleClicked);
    if (RailConfig.ShowRoutesOnMap != null) RailConfig.ShowRoutesOnMap.SettingChanged -= HandleConfigChanged;
  }

  private void OnToggleClicked()
  {
    if (RailConfig.ShowRoutesOnMap == null) return;
    RailConfig.ShowRoutesOnMap.Value = !RailConfig.ShowRoutesOnMap.Value;
    RefreshVisual();
  }

  private void HandleConfigChanged(object sender, EventArgs e)
  {
    RefreshVisual();
  }

  private void RefreshVisual()
  {
    var isOn = RailConfig.ShowRoutesOnMap?.Value ?? false;
    if (_label != null) _label.text = GetButtonLabel(isOn);
    if (_button != null)
    {
      var colors = _button.colors;
      colors.normalColor = isOn ? new Color(0.24f, 0.48f, 0.30f, 1f) : new Color(0.22f, 0.22f, 0.24f, 0.92f);
      colors.highlightedColor = isOn ? new Color(0.30f, 0.58f, 0.38f, 1f) : new Color(0.32f, 0.32f, 0.36f, 1f);
      _button.colors = colors;
    }
  }
}
