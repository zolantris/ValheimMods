using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using VehicleUnderwater.Integrations;

namespace ValheimVehicles.UI;

/// <summary>
/// Modal Water Mask Configurator GUI.
/// Lists all active <see cref="WaterZoneController"/> masks with matching per-mask color swatches,
/// highlights and auto-selects the mask the player is currently inside, and allows editing or deleting any mask.
/// </summary>
public sealed class WaterZoneEditorPanel
{
  private static WaterZoneEditorPanel? _instance;
  public static WaterZoneEditorPanel Instance => _instance ??= new WaterZoneEditorPanel();

  private static readonly Color PanelBackgroundColor = new(0.08f, 0.1f, 0.14f, 0.94f);
  private static readonly Color ActiveModeColor = new(0.16f, 0.48f, 0.72f, 1f);
  private static readonly Color InactiveModeColor = new(0.22f, 0.25f, 0.3f, 1f);
  private static readonly Color SelectedRowColor = new(0.2f, 0.36f, 0.52f, 1f);
  private static readonly Color UnselectedRowColor = new(0.16f, 0.19f, 0.24f, 1f);
  private static readonly Color DeleteButtonColor = new(0.62f, 0.18f, 0.18f, 1f);
  private static readonly Color NeutralButtonColor = new(0.24f, 0.27f, 0.32f, 1f);
  private static readonly Color SuccessToastColor = new(0.4f, 0.92f, 0.5f, 1f);
  private static readonly Color ErrorToastColor = new(1f, 0.42f, 0.38f, 1f);

  private readonly List<WaterZoneController> _masks = new();
  private WaterZoneController? _target;
  private WaterZoneController? _currentMask;
  private GameObject? _rootPanel;
  private Transform? _maskListContainer;
  private Text? _selectedMaskHeaderText;
  private Image? _selectedMaskSwatch;
  private GameObject? _settingsContainer;
  private Button? _hideWaterButton;
  private Text? _hideWaterButtonText;
  private Button? _waterZoneOnlyButton;
  private Text? _waterZoneOnlyButtonText;
  private Text? _statusToastText;

  public static bool IsOpen => _instance?._rootPanel != null && _instance._rootPanel.activeSelf;

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI modal panel show adapter.")]
  public static void Show(WaterZoneController target)
  {
    Instance.ShowInternal(target);
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI modal configurator show adapter.")]
  public static void ShowConfigurator(WaterZoneController? preferredTarget = null)
  {
    Instance.ShowInternal(preferredTarget);
  }

  public static void Hide()
  {
    _instance?.ClosePanel(hideMasks: false);
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI modal panel open glue.")]
  private void ShowInternal(WaterZoneController? preferredTarget)
  {
    if (_rootPanel == null)
    {
      BuildPanel();
    }

    if (_rootPanel == null) return;

    ClearToast();
    RebuildMaskList(preferredTarget);

    _rootPanel.SetActive(true);
    GUIManager.BlockInput(true);
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager and PanelUtil uGUI builder glue.")]
  private void BuildPanel()
  {
    if (GUIManager.CustomGUIFront == null) return;

    var panel = PanelUtil.CreateBasicPanel("ValheimVehicles_WaterZoneEditorPanel", true);
    panel.transform.SetParent(GUIManager.CustomGUIFront.transform, false);

    var bgImage = panel.GetComponent<Image>();
    if (bgImage != null)
    {
      bgImage.color = PanelBackgroundColor;
    }

    var rect = panel.GetComponent<RectTransform>();
    rect.sizeDelta = new Vector2(600f, 0f);

    var layoutElement = panel.GetComponent<LayoutElement>();
    if (layoutElement != null)
    {
      layoutElement.minWidth = 540f;
      layoutElement.preferredWidth = 600f;
      layoutElement.preferredHeight = -1f;
    }

    // Header
    CreateLabel(panel.transform, ResolveText(UnderwaterTranslations.WaterZoneUI_Title, "Water Mask Configurator"), 22, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, 34f);

    // Mask list section
    CreateLabel(
      panel.transform,
      ResolveText(UnderwaterTranslations.WaterZoneUI_ActiveMasksHeader, "Active Water Masks (click to edit):"),
      15,
      FontStyle.Bold,
      new Color(0.78f, 0.86f, 0.94f, 1f),
      TextAnchor.MiddleLeft,
      24f);

    var listContainer = new GameObject(
      "MaskListContainer",
      typeof(RectTransform),
      typeof(VerticalLayoutGroup),
      typeof(LayoutElement));
    listContainer.transform.SetParent(panel.transform, false);
    var listLayout = listContainer.GetComponent<VerticalLayoutGroup>();
    listLayout.spacing = 6f;
    listLayout.childControlWidth = true;
    listLayout.childControlHeight = true;
    listLayout.childForceExpandWidth = true;
    listLayout.childForceExpandHeight = false;
    var listLe = listContainer.GetComponent<LayoutElement>();
    listLe.minHeight = 44f;
    listLe.flexibleWidth = 1f;
    _maskListContainer = listContainer.transform;

    // Selected mask settings container
    var settingsObj = new GameObject(
      "SelectedMaskSettings",
      typeof(RectTransform),
      typeof(VerticalLayoutGroup),
      typeof(LayoutElement));
    settingsObj.transform.SetParent(panel.transform, false);
    var settingsLayout = settingsObj.GetComponent<VerticalLayoutGroup>();
    settingsLayout.spacing = 8f;
    settingsLayout.childControlWidth = true;
    settingsLayout.childControlHeight = true;
    settingsLayout.childForceExpandWidth = true;
    settingsLayout.childForceExpandHeight = false;
    var settingsLe = settingsObj.GetComponent<LayoutElement>();
    settingsLe.flexibleWidth = 1f;
    _settingsContainer = settingsObj;

    // Selected mask header with color swatch
    var selectedHeaderRow = new GameObject(
      "SelectedHeaderRow",
      typeof(RectTransform),
      typeof(HorizontalLayoutGroup),
      typeof(LayoutElement));
    selectedHeaderRow.transform.SetParent(settingsObj.transform, false);
    var headerRowLayout = selectedHeaderRow.GetComponent<HorizontalLayoutGroup>();
    headerRowLayout.spacing = 10f;
    headerRowLayout.childAlignment = TextAnchor.MiddleLeft;
    headerRowLayout.childControlWidth = true;
    headerRowLayout.childControlHeight = true;
    headerRowLayout.childForceExpandWidth = false;
    headerRowLayout.childForceExpandHeight = false;
    var headerRowLe = selectedHeaderRow.GetComponent<LayoutElement>();
    headerRowLe.minHeight = 30f;

    var swatchObj = new GameObject("SelectedSwatch", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
    swatchObj.transform.SetParent(selectedHeaderRow.transform, false);
    var swatchLe = swatchObj.GetComponent<LayoutElement>();
    swatchLe.minWidth = 22f;
    swatchLe.preferredWidth = 22f;
    swatchLe.minHeight = 22f;
    swatchLe.preferredHeight = 22f;
    _selectedMaskSwatch = swatchObj.GetComponent<Image>();

    _selectedMaskHeaderText = CreateLabel(
      selectedHeaderRow.transform,
      ResolveText(UnderwaterTranslations.WaterZoneUI_EditingPlaceholder, "Editing: Mask #1"),
      18,
      FontStyle.Bold,
      Color.white,
      TextAnchor.MiddleLeft,
      28f);

    // Mode 1: Hide Water + Water Zone
    (_hideWaterButton, _hideWaterButtonText) = CreateActionButton(
      settingsObj.transform,
      WaterZoneEditModeCore.HideWaterLabel,
      44f,
      InactiveModeColor,
      () => OnSelectMode(WaterZoneMode.HideWater));
    CreateLabel(
      settingsObj.transform,
      WaterZoneEditModeCore.HideWaterDescription,
      14,
      FontStyle.Normal,
      new Color(0.84f, 0.88f, 0.92f, 1f),
      TextAnchor.UpperLeft,
      36f);

    // Mode 2: Water Zone Only
    (_waterZoneOnlyButton, _waterZoneOnlyButtonText) = CreateActionButton(
      settingsObj.transform,
      WaterZoneEditModeCore.WaterZoneOnlyLabel,
      44f,
      InactiveModeColor,
      () => OnSelectMode(WaterZoneMode.WaterZoneOnly));
    CreateLabel(
      settingsObj.transform,
      WaterZoneEditModeCore.WaterZoneOnlyDescription,
      14,
      FontStyle.Normal,
      new Color(0.84f, 0.88f, 0.92f, 1f),
      TextAnchor.UpperLeft,
      36f);

    // Delete button
    CreateActionButton(
      settingsObj.transform,
      ResolveText(UnderwaterTranslations.WaterZoneUI_DeleteMask, "Delete Selected Water Mask"),
      42f,
      DeleteButtonColor,
      OnDeleteClicked);

    // Footer row: Close | Close & Hide Masks
    var footerRow = new GameObject("FooterRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    footerRow.transform.SetParent(panel.transform, false);
    var footerLayout = footerRow.GetComponent<HorizontalLayoutGroup>();
    footerLayout.spacing = 10f;
    footerLayout.childControlWidth = true;
    footerLayout.childControlHeight = true;
    footerLayout.childForceExpandWidth = true;
    footerLayout.childForceExpandHeight = false;
    var footerLe = footerRow.GetComponent<LayoutElement>();
    footerLe.minHeight = 42f;
    footerLe.preferredHeight = 42f;

    CreateActionButton(footerRow.transform, ResolveText(UnderwaterTranslations.WaterZoneUI_Close, "Close"), 42f, NeutralButtonColor, () => ClosePanel(hideMasks: false));
    CreateActionButton(footerRow.transform, ResolveText(UnderwaterTranslations.WaterZoneUI_CloseAndHideMasks, "Close & Hide Masks"), 42f, NeutralButtonColor, () => ClosePanel(hideMasks: true));

    // Bottom status / toast bar
    _statusToastText = CreateLabel(
      panel.transform,
      string.Empty,
      15,
      FontStyle.Bold,
      SuccessToastColor,
      TextAnchor.MiddleCenter,
      26f);

    var escapeHandler = panel.AddComponent<WaterZoneEditorEscapeHandler>();
    escapeHandler.OnEscape = () => ClosePanel(hideMasks: false);

    panel.SetActive(false);
    _rootPanel = panel;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI mask list rebuild glue; mask selection rules live in WaterMaskConfiguratorCore.")]
  private void RebuildMaskList(WaterZoneController? preferredTarget)
  {
    _masks.Clear();
    var player = Player.m_localPlayer;
    var refPos = player != null ? player.transform.position : Vector3.zero;
    _currentMask = WaterZoneController.GetLocalPlayerCurrentMask();

    var ordered = WaterZoneController.GetOrderedActiveMasks(refPos);
    _masks.AddRange(ordered);

    // Sync 3D overlay colors & floating labels to match the list indices.
    WaterZoneController.RefreshAllConfiguratorVisuals();

    // Determine selected mask: preferred -> current -> first.
    if (preferredTarget != null && _masks.Contains(preferredTarget))
    {
      _target = preferredTarget;
    }
    else
    {
      var currentIdx = _currentMask != null ? _masks.IndexOf(_currentMask) : -1;
      var selectedIdx = WaterMaskConfiguratorCore.SelectInitialMaskIndex(_masks.Count, currentIdx);
      _target = selectedIdx >= 0 ? _masks[selectedIdx] : null;
    }

    if (_maskListContainer != null)
    {
      for (var i = _maskListContainer.childCount - 1; i >= 0; i--)
      {
        UnityEngine.Object.Destroy(_maskListContainer.GetChild(i).gameObject);
      }

      if (_masks.Count == 0)
      {
        CreateLabel(
          _maskListContainer,
          ResolveText(UnderwaterTranslations.WaterZoneUI_NoActiveMasks, "No active water masks found nearby."),
          16,
          FontStyle.Italic,
          new Color(0.75f, 0.78f, 0.82f, 1f),
          TextAnchor.MiddleCenter,
          40f);
      }
      else
      {
        for (var i = 0; i < _masks.Count; i++)
        {
          var mask = _masks[i];
          var isCurrent = mask == _currentMask;
          var isSelected = mask == _target;
          var distance = Vector3.Distance(refPos, mask.GetWorldCenter());
          var label = WaterMaskConfiguratorCore.FormatMaskRowLabel(i + 1, mask.Mode, distance, isCurrent);
          var swatchColor = WaterMaskConfiguratorCore.GetMaskSwatchColor(i);
          CreateMaskRowButton(_maskListContainer, label, swatchColor, isSelected, () => OnSelectMask(mask));
        }
      }
    }

    RefreshSelectedMaskControls();
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI mask row click adapter.")]
  private void OnSelectMask(WaterZoneController mask)
  {
    _target = mask;
    ClearToast();
    RebuildMaskList(mask);
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI mode button click adapter.")]
  private void OnSelectMode(WaterZoneMode mode)
  {
    if (_target == null)
    {
      ShowErrorToast(ResolveText(UnderwaterTranslations.WaterZoneUI_ErrorMaskMissing, "Water mask no longer exists"));
      return;
    }

    if (!_target.SetWaterZoneMode(mode, out var error))
    {
      ShowErrorToast(error ?? ResolveText(UnderwaterTranslations.WaterZoneUI_ErrorUpdateFailed, "Failed to update water zone mode"));
      return;
    }

    RebuildMaskList(_target);
#if DEBUG
    ShowSavedToast(WaterZoneEditModeCore.FormatSavedToast(mode, isDebugBuild: true));
#else
    ShowSavedToast(WaterZoneEditModeCore.FormatSavedToast(mode, isDebugBuild: false));
#endif
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI delete button click adapter.")]
  private void OnDeleteClicked()
  {
    if (_target == null)
    {
      ShowErrorToast(ResolveText(UnderwaterTranslations.WaterZoneUI_ErrorMaskMissing, "Water mask no longer exists"));
      return;
    }

    if (!_target.DeleteWaterMask(out var error))
    {
      ShowErrorToast(error ?? ResolveText(UnderwaterTranslations.WaterZoneUI_ErrorDeleteFailed, "Failed to delete water mask"));
      return;
    }

    _target = null;
    RebuildMaskList(preferredTarget: null);
    ShowSavedToast(ResolveText(UnderwaterTranslations.WaterZoneUI_StatusSaved, "Saved"));
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager modal close glue.")]
  private void ClosePanel(bool hideMasks)
  {
    if (_rootPanel != null)
    {
      _rootPanel.SetActive(false);
    }

    _target = null;
    _currentMask = null;
    _masks.Clear();
    ClearToast();
    GUIManager.BlockInput(false);

    if (hideMasks)
    {
      VehicleCommands.SetColliderEditMode(false, isManual: true);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI selected mask control refresh glue.")]
  private void RefreshSelectedMaskControls()
  {
    var hasTarget = _target != null;
    if (_settingsContainer != null)
    {
      _settingsContainer.SetActive(hasTarget);
    }

    if (!hasTarget || _target == null) return;

    var idx = _masks.IndexOf(_target);
    var safeIdx = idx >= 0 ? idx : 0;
    var isCurrent = _target == _currentMask;

    if (_selectedMaskSwatch != null)
    {
      _selectedMaskSwatch.color = WaterMaskConfiguratorCore.GetMaskSwatchColor(safeIdx);
    }

    if (_selectedMaskHeaderText != null)
    {
      var displayName = WaterMaskConfiguratorCore.FormatMaskDisplayName(safeIdx + 1, isCurrent);
      _selectedMaskHeaderText.text = string.Format(
        ResolveText(UnderwaterTranslations.WaterZoneUI_EditingFormat, "Editing: {0}"),
        displayName);
    }

    var isHideWater = _target.Mode == WaterZoneMode.HideWater;
    UpdateModeButtonVisual(_hideWaterButton, _hideWaterButtonText, WaterZoneEditModeCore.HideWaterLabel, isHideWater);
    UpdateModeButtonVisual(_waterZoneOnlyButton, _waterZoneOnlyButtonText, WaterZoneEditModeCore.WaterZoneOnlyLabel, !isHideWater);
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI Button/Text mode highlight visual glue.")]
  private static void UpdateModeButtonVisual(Button? button, Text? label, string baseLabel, bool isActive)
  {
    if (label != null)
    {
      label.text = isActive
        ? string.Format(ResolveText(UnderwaterTranslations.WaterZoneUI_ActiveBadgeFormat, "{0}  [Active]"), baseLabel)
        : baseLabel;
    }

    if (button != null && button.targetGraphic is Image image)
    {
      image.color = isActive ? ActiveModeColor : InactiveModeColor;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI toast status text setter glue.")]
  private void ShowSavedToast(string message)
  {
    if (_statusToastText == null) return;
    _statusToastText.color = SuccessToastColor;
    _statusToastText.text = message;
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI toast error text setter glue.")]
  private void ShowErrorToast(string reason)
  {
    if (_statusToastText == null) return;
    _statusToastText.color = ErrorToastColor;
    _statusToastText.text = WaterZoneEditModeCore.FormatErrorToast(reason);
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI toast clear glue.")]
  private void ClearToast()
  {
    if (_statusToastText == null) return;
    _statusToastText.text = string.Empty;
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI mask row button builder glue.")]
  private static void CreateMaskRowButton(
    Transform parent,
    string label,
    Color swatchColor,
    bool isSelected,
    Action onClick)
  {
    var rowObj = new GameObject(
      "MaskRow",
      typeof(RectTransform),
      typeof(Image),
      typeof(Button),
      typeof(HorizontalLayoutGroup),
      typeof(LayoutElement));
    rowObj.transform.SetParent(parent, false);

    var bg = rowObj.GetComponent<Image>();
    bg.color = isSelected ? SelectedRowColor : UnselectedRowColor;

    var le = rowObj.GetComponent<LayoutElement>();
    le.minHeight = 42f;
    le.preferredHeight = 42f;
    le.flexibleWidth = 1f;

    var hlg = rowObj.GetComponent<HorizontalLayoutGroup>();
    hlg.padding = new RectOffset(10, 10, 6, 6);
    hlg.spacing = 10f;
    hlg.childAlignment = TextAnchor.MiddleLeft;
    hlg.childControlWidth = true;
    hlg.childControlHeight = true;
    hlg.childForceExpandWidth = false;
    hlg.childForceExpandHeight = false;

    var swatchObj = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
    swatchObj.transform.SetParent(rowObj.transform, false);
    var swatchImg = swatchObj.GetComponent<Image>();
    swatchImg.color = swatchColor;
    var swatchLe = swatchObj.GetComponent<LayoutElement>();
    swatchLe.minWidth = 20f;
    swatchLe.preferredWidth = 20f;
    swatchLe.minHeight = 20f;
    swatchLe.preferredHeight = 20f;

    var txt = CreateLabel(rowObj.transform, label, 18, isSelected ? FontStyle.Bold : FontStyle.Normal, Color.white, TextAnchor.MiddleLeft, 28f);
    txt.resizeTextForBestFit = true;
    txt.resizeTextMinSize = 14;
    txt.resizeTextMaxSize = 18;

    var btn = rowObj.GetComponent<Button>();
    btn.targetGraphic = bg;
    btn.onClick.AddListener(() => onClick());
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI Text label builder glue.")]
  private static Text CreateLabel(
    Transform parent,
    string text,
    int fontSize,
    FontStyle fontStyle,
    Color color,
    TextAnchor alignment,
    float minHeight)
  {
    var go = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
    go.transform.SetParent(parent, false);

    var txt = go.GetComponent<Text>();
    txt.font = GUIManager.Instance.AveriaSerifBold ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
    txt.text = text;
    txt.fontSize = fontSize;
    txt.fontStyle = fontStyle;
    txt.color = color;
    txt.alignment = alignment;
    txt.horizontalOverflow = HorizontalWrapMode.Wrap;
    txt.verticalOverflow = VerticalWrapMode.Overflow;

    var le = go.GetComponent<LayoutElement>();
    le.minHeight = minHeight;
    le.flexibleWidth = 1f;

    return txt;
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI action button builder glue.")]
  private static (Button, Text) CreateActionButton(
    Transform parent,
    string label,
    float height,
    Color backgroundColor,
    Action onClick)
  {
    var buttonObj = GUIManager.Instance.CreateButton(
      label,
      parent,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      200f,
      height);

    var le = buttonObj.GetComponent<LayoutElement>() ?? buttonObj.AddComponent<LayoutElement>();
    le.minHeight = height;
    le.preferredHeight = height;
    le.flexibleWidth = 1f;

    var button = buttonObj.GetComponent<Button>();
    if (button.targetGraphic is Image image)
    {
      image.color = backgroundColor;
    }

    var text = buttonObj.GetComponentInChildren<Text>();
    if (text != null)
    {
      text.fontSize = 18;
      text.resizeTextForBestFit = true;
      text.resizeTextMinSize = 14;
      text.resizeTextMaxSize = 18;
      text.color = Color.white;
    }

    button.onClick.AddListener(() => onClick());
    return (button, text!);
  }

  internal static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  private sealed class WaterZoneEditorEscapeHandler : MonoBehaviour
  {
    public Action? OnEscape;

    [ExcludeFromCodeCoverage(Justification = "Unity per-frame Input.GetKeyDown Escape handler glue.")]
    private void Update()
    {
      if (Input.GetKeyDown(KeyCode.Escape))
      {
        OnEscape?.Invoke();
      }
    }
  }
}
