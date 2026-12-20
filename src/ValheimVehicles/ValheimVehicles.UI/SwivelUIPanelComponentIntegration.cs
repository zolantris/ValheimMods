using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.Components;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Constants;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.SharedScripts.UI;
using Zolantris.Shared;
namespace ValheimVehicles.UI;

public class SwivelUIPanelComponentIntegration : SwivelUIPanelComponent
{
  [ExcludeFromCodeCoverage( /* Justification = "Typed singleton access forwards to Unity singleton storage." */)]
  public static new SwivelUIPanelComponentIntegration? Instance =>
    SwivelUIPanelComponent.Instance as SwivelUIPanelComponentIntegration;
  [ExcludeFromCodeCoverage( /* Justification = "Valheim panel theme value." */)]
  private static Color PanelBackgroundColor => new(0.16f, 0.13f, 0.10f, 0.98f);
  [ExcludeFromCodeCoverage( /* Justification = "Valheim panel theme value." */)]
  private static Color ActiveTabColor => new(0.55f, 0.39f, 0.18f, 0.98f);
  [ExcludeFromCodeCoverage( /* Justification = "Valheim panel theme value." */)]
  private static Color InactiveTabColor => new(0.27f, 0.22f, 0.17f, 0.98f);
  [ExcludeFromCodeCoverage( /* Justification = "Valheim panel theme value." */)]
  private static Color ErrorColor => new(0.95f, 0.32f, 0.28f, 1f);
  [ExcludeFromCodeCoverage( /* Justification = "Valheim panel theme value." */)]
  private static Color SuccessColor => new(0.35f, 0.85f, 0.45f, 1f);

  private SwivelPanelState? _stateBacking;
  [ExcludeFromCodeCoverage( /* Justification = "Unity panel transient state initialization." */)]
  private SwivelPanelState _state => _stateBacking ??= new SwivelPanelState();

  private List<SwivelComponent>? _availableSwivelsBacking;
  [ExcludeFromCodeCoverage( /* Justification = "Unity UI transient list initialization." */)]
  private List<SwivelComponent> _availableSwivels =>
    _availableSwivelsBacking ??= new List<SwivelComponent>();

  private List<GameObject>? _focusablesBacking;
  [ExcludeFromCodeCoverage( /* Justification = "Unity UI transient list initialization." */)]
  private List<GameObject> _focusables =>
    _focusablesBacking ??= new List<GameObject>();

  private MechanismSwitch? _mechanismSwitch;
  private MechanismSwitchCustomConfig? _mechanismConfigBacking;
  [ExcludeFromCodeCoverage( /* Justification = "Unity panel transient configuration initialization." */)]
  private MechanismSwitchCustomConfig _mechanismConfig =>
    _mechanismConfigBacking ??= new MechanismSwitchCustomConfig();
  private Transform? _contentRoot;
  private Transform? _tabBarRoot;
  private Text? _statusText;
  private bool _isUnifiedPanel;
  private bool _isOpen;

  public Action<Text>? OnPanelToggleAction;

  [ExcludeFromCodeCoverage( /* Justification = "Legacy Unity panel style configuration." */)]
  public Unity2dViewStyles buttonStyles => new()
  {
    anchorMin = Vector2.zero,
    anchorMax = Vector2.one,
    position = Vector2.zero,
    width = 150
  };
  [ExcludeFromCodeCoverage( /* Justification = "Legacy Unity panel style configuration." */)]
  public Unity2dViewStyles panelStyles => new()
  {
    width = 500
  };

  [ExcludeFromCodeCoverage( /* Justification = "Unity singleton lifecycle adapter." */)]
  public override void OnAwake()
  {
    if (ZNetView.m_forceDisableInit) return;
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity lifecycle hook." */)]
  public void OnEnable()
  {
    // OnPanelToggleAction += OnPanelToggle;
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity lifecycle cleanup adapter." */)]
  public void OnDisable()
  {
    // OnPanelToggleAction -= OnPanelToggle;
    if (_isOpen)
    {
      GUIManager.BlockInput(false);
    }
  }

  [ExcludeFromCodeCoverage( /* Justification = "Thin Unity lifecycle adapter for Escape and controller focus." */)]
  private void Update()
  {
    if (!_isOpen || !_isUnifiedPanel) return;
    if (Input.GetKeyDown(KeyCode.Escape) || ZInput.GetButtonDown("JoyButtonB"))
    {
      HideUnified();
      return;
    }

    if (!ZInput.IsGamepadActive() || EventSystem.current == null || _focusables.Count == 0) return;
    var selected = EventSystem.current.currentSelectedGameObject;
    if (selected == null || !selected.activeInHierarchy)
    {
      EventSystem.current.SetSelectedGameObject(_focusables[0]);
    }
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI binding adapter; availability behavior is covered by SwivelPanelState." */)]
  public void BindUnified(MechanismSwitch? mechanismSwitch, SwivelPanelTab tab, bool isToggle = false)
  {
    if (isToggle && _isOpen && _mechanismSwitch == mechanismSwitch && _state.ActiveTab == tab)
    {
      HideUnified();
      return;
    }

    _isUnifiedPanel = true;
    _mechanismSwitch = mechanismSwitch;
    _mechanismConfigBacking = null;
    if (_mechanismSwitch != null)
    {
      _mechanismConfig.ApplyFrom(_mechanismSwitch);
      _mechanismConfig.TargetSwivelId = _mechanismSwitch.TargetSwivelId;
      _mechanismConfig.TargetSwivel =
        MechanismSwitchCustomConfig.ResolveSwivel(_mechanismConfig.TargetSwivelId);
      RefreshAvailableSwivels();
    }
    else
    {
      _availableSwivels.Clear();
    }

    if (CurrentSwivel == null && _mechanismConfig.TargetSwivelId != 0)
    {
      CurrentSwivel = MechanismSwitchCustomConfig.ResolveSwivel(_mechanismConfig.TargetSwivelId);
    }
    LoadCurrentSwivelConfig();
    _state.Open(tab);
    EnsureUnifiedPanel();
    if (panelRoot == null) return;
    _isOpen = true;
    panelRoot.SetActive(true);
    GUIManager.BlockInput(ZInput.IsGamepadActive() &&
      (InputsConfig.PanelsBlockGameInputForController?.Value ??
       InputsConfig.DefaultPanelsBlockGameInputForController));
    RebuildUnifiedContent();
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI binding adapter for direct swivel interactions." */)]
  public void BindUnified(SwivelComponent target, bool isToggle = false)
  {
    if (target == null)
    {
      HideUnified();
      return;
    }

    CurrentSwivel = target;
    BindUnified(null, SwivelPanelTab.Config, isToggle);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI visibility adapter." */)]
  private void HideUnified()
  {
    _isOpen = false;
    if (panelRoot != null)
    {
      panelRoot.SetActive(false);
    }
    GUIManager.BlockInput(false);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity integration boundary resolving nearby swivel components." */)]
  private void RefreshAvailableSwivels()
  {
    _availableSwivels.Clear();
    CurrentSwivel = null;
    if (_mechanismSwitch == null) return;

    var nearby = _mechanismSwitch.GetNearestSwivels();
    for (var i = 0; i < nearby.Count; i++)
    {
      var swivel = nearby[i];
      if (swivel != null && !_availableSwivels.Contains(swivel))
      {
        _availableSwivels.Add(swivel);
      }
    }

    var connected = MechanismSwitchCustomConfig.ResolveSwivel(_mechanismConfig.TargetSwivelId);
    if (connected != null)
    {
      if (!_availableSwivels.Contains(connected))
      {
        _availableSwivels.Add(connected);
      }
      CurrentSwivel = connected;
    }
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity integration boundary reading the selected swivel config." */)]
  private void LoadCurrentSwivelConfig()
  {
    _currentPanelConfig = new SwivelCustomConfig();
    if (CurrentSwivel != null)
    {
      _currentPanelConfig.ApplyFrom(CurrentSwivel);
    }
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity panel construction uses native RectTransform, Image, and layout APIs." */)]
  private void EnsureUnifiedPanel()
  {
    if (panelRoot != null || GUIManager.CustomGUIFront == null) return;

    panelRoot = new GameObject(PanelName, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    panelRoot.transform.SetParent(GUIManager.CustomGUIFront.transform, false);
    var rect = (RectTransform)panelRoot.transform;
    rect.anchorMin = new Vector2(0.5f, 0.5f);
    rect.anchorMax = new Vector2(0.5f, 0.5f);
    rect.pivot = new Vector2(0.5f, 0.5f);
    rect.sizeDelta = new Vector2(
      Mathf.Clamp(Screen.width * 0.55f, 680f, 900f),
      Mathf.Clamp(Screen.height * 0.72f, 620f, 860f));
    rect.anchoredPosition = GuiConfig.SwivelPanelLocation.Value;

    var background = panelRoot.GetComponent<Image>();
    background.color = PanelBackgroundColor;
    var panelSprite = GUIManager.Instance.GetSprite("woodpanel_trophys");
    if (panelSprite != null)
    {
      background.sprite = panelSprite;
      background.type = Image.Type.Sliced;
      background.color = Color.white;
    }
    var material = PrefabManager.Cache.GetPrefab<Material>("litpanel");
    if (material != null)
    {
      background.material = material;
    }

    var layout = panelRoot.GetComponent<VerticalLayoutGroup>();
    layout.padding = new RectOffset(16, 16, 16, 16);
    layout.spacing = 10f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;

    var drag = panelRoot.AddComponent<DragWindowControllerExtension>();
    drag.OnDragCalled += position => GuiConfig.SwivelPanelLocation.Value = position.anchoredPosition;
    PanelResizeHandle.Attach(rect, new Vector2(640f, 540f), new Vector2(1100f, 950f));

    BuildUnifiedHeader(panelRoot.transform);
    BuildUnifiedTabBar(panelRoot.transform);
    BuildUnifiedBody(panelRoot.transform);
    BuildUnifiedStatusBar(panelRoot.transform);
    panelRoot.SetActive(false);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI construction and styling." */)]
  private void BuildUnifiedHeader(Transform parent)
  {
    var header = CreateModernRow(parent, 46f);
    var title = CreateModernText(header, ModTranslations.Swivel_PanelTitle, 26, Color.white);
    title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
    var close = CreateModernButton(header, "X", 52f, HideUnified, true);
    _focusables.Add(close.gameObject);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI construction and styling." */)]
  private void BuildUnifiedTabBar(Transform parent)
  {
    _tabBarRoot = CreateModernRow(parent, 48f);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI construction and styling." */)]
  private void BuildUnifiedBody(Transform parent)
  {
    var body = new GameObject("Body", typeof(RectTransform), typeof(Image), typeof(Mask), typeof(ScrollRect), typeof(LayoutElement));
    body.transform.SetParent(parent, false);
    body.GetComponent<Image>().color = new Color(0.08f, 0.07f, 0.06f, 0.92f);
    body.GetComponent<LayoutElement>().flexibleHeight = 1f;
    body.GetComponent<LayoutElement>().minHeight = 380f;

    var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
    content.transform.SetParent(body.transform, false);
    var contentRect = (RectTransform)content.transform;
    contentRect.anchorMin = new Vector2(0f, 1f);
    contentRect.anchorMax = new Vector2(1f, 1f);
    contentRect.pivot = new Vector2(0.5f, 1f);
    contentRect.anchoredPosition = Vector2.zero;
    contentRect.sizeDelta = Vector2.zero;
    var layout = content.GetComponent<VerticalLayoutGroup>();
    layout.padding = new RectOffset(14, 14, 14, 14);
    layout.spacing = 12f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;
    content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

    var scroll = body.GetComponent<ScrollRect>();
    scroll.viewport = (RectTransform)body.transform;
    scroll.content = contentRect;
    scroll.vertical = true;
    scroll.horizontal = false;
    _contentRoot = content.transform;
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI construction and styling." */)]
  private void BuildUnifiedStatusBar(Transform parent)
  {
    var footer = new GameObject("StatusBar", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
    footer.transform.SetParent(parent, false);
    footer.GetComponent<Image>().color = new Color(0.07f, 0.06f, 0.05f, 0.96f);
    footer.GetComponent<LayoutElement>().minHeight = 34f;
    footer.GetComponent<LayoutElement>().preferredHeight = 34f;
    _statusText = CreateModernText(footer.transform, string.Empty, 17, SuccessColor);
    StretchRect((RectTransform)_statusText.transform);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI rebuild driven by native controls." */)]
  private void RebuildUnifiedContent()
  {
    if (_tabBarRoot == null || _contentRoot == null) return;
    _focusables.Clear();
    ClearChildren(_tabBarRoot);
    ClearChildren(_contentRoot);
    AddUnifiedTabButton(ModTranslations.Swivel_TabConnection, SwivelPanelTab.Connection);
    AddUnifiedTabButton(ModTranslations.Swivel_TabConfig, SwivelPanelTab.Config);
    if (_state.ActiveTab == SwivelPanelTab.Connection)
    {
      BuildConnectionTab();
    }
    else
    {
      BuildConfigTab();
    }
    SetStatus(_state.HasUnsavedConnectionChanges || _state.HasUnsavedConfigChanges
      ? ModTranslations.Swivel_Unsaved
      : string.Empty, false);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI construction and tab event wiring." */)]
  private void AddUnifiedTabButton(string text, SwivelPanelTab tab)
  {
    if (_tabBarRoot == null) return;
    var button = CreateModernButton(_tabBarRoot, text, 0f, () =>
    {
      _state.SelectTab(tab);
      RebuildUnifiedContent();
    }, true);
    button.GetComponent<Image>().color = _state.ActiveTab == tab ? ActiveTabColor : InactiveTabColor;
    _focusables.Add(button.gameObject);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI construction and event wiring." */)]
  private void BuildConnectionTab()
  {
    if (_contentRoot == null) return;
    var card = CreateModernCard(_contentRoot);
    if (_mechanismSwitch == null)
    {
      CreateInfo(card, ModTranslations.Swivel_ConnectionNoMechanism, true);
      return;
    }

    var styles = CreateModernStyles();
    var actions = GetMechanismActionNames();
    var actionDropdown = SwivelUIHelpers.AddDropdownRow(
      card,
      styles,
      ModTranslations.Swivel_MechanismMode,
      actions,
      actions[(int)_mechanismConfig.SelectedAction],
      index =>
      {
        _mechanismConfig.SelectedAction = (MechanismAction)index;
        _state.MarkConnectionEdited();
      });
    actionDropdown.SetValueWithoutNotify((int)_mechanismConfig.SelectedAction);
    _focusables.Add(actionDropdown.gameObject);

    RefreshAvailableSwivels();
    var options = new List<string> { ModTranslations.Swivel_NoConnectionOption };
    var selected = 0;
    for (var i = 0; i < _availableSwivels.Count; i++)
    {
      var swivel = _availableSwivels[i];
      var distance = Vector3.Distance(_mechanismSwitch.transform.position, swivel.transform.position);
      options.Add($"{distance:0.0}m · {swivel.SwivelPersistentId}");
      if (swivel.SwivelPersistentId == _mechanismConfig.TargetSwivelId)
      {
        selected = i + 1;
      }
    }

    var selectedSwivel = SwivelUIHelpers.AddDropdownRow(
      card,
      styles,
      ModTranslations.Swivel_SelectedConnection,
      options.ToArray(),
      options[selected],
      index =>
      {
        if (index == 0)
        {
          _mechanismConfig.TargetSwivelId = 0;
          _mechanismConfig.TargetSwivel = null;
          CurrentSwivel = null;
        }
        else
        {
          var swivel = _availableSwivels[index - 1];
          _mechanismConfig.TargetSwivelId = swivel.SwivelPersistentId;
          _mechanismConfig.TargetSwivel = swivel;
          CurrentSwivel = swivel;
          LoadCurrentSwivelConfig();
        }
        _state.MarkConnectionEdited();
      });
    selectedSwivel.SetValueWithoutNotify(selected);
    _focusables.Add(selectedSwivel.gameObject);
    _focusables.Add(CreateModernButton(card, ModTranslations.Swivel_SaveConnection, 190f, SaveConnection, true).gameObject);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI construction and event wiring." */)]
  private void BuildConfigTab()
  {
    if (_contentRoot == null) return;
    var unavailable = SwivelPanelState.GetConfigUnavailableReason(
      _mechanismSwitch != null,
      _mechanismConfig.TargetSwivelId,
      CurrentSwivel != null);
    if (unavailable != SwivelConfigUnavailableReason.None)
    {
      CreateInfo(_contentRoot, GetUnavailableMessage(unavailable), true);
      return;
    }

    var styles = CreateModernStyles();
    var modes = EnumDisplay.GetSwivelModeNames();
    modeDropdown = SwivelUIHelpers.AddDropdownRow(
      _contentRoot,
      styles,
      ModTranslations.Swivel_Mode,
      modes,
      modes[(int)_currentPanelConfig.Mode],
      index =>
      {
        _currentPanelConfig.Mode = (SwivelMode)index;
        _state.MarkConfigEdited();
        RebuildUnifiedContent();
      });
    modeDropdown.SetValueWithoutNotify((int)_currentPanelConfig.Mode);
    _focusables.Add(modeDropdown.gameObject);

    var motionStates = EnumDisplay.GetMotionStateNames();
    motionStateDropdown = SwivelUIHelpers.AddDropdownRow(
      _contentRoot,
      styles,
      ModTranslations.Swivel_MotionState,
      motionStates,
      motionStates[(int)_currentPanelConfig.MotionState],
      _ => { });
    motionStateDropdown.SetValueWithoutNotify((int)_currentPanelConfig.MotionState);
    motionStateDropdown.interactable = false;

    AddConfigSlider(
      ModTranslations.Swivel_InterpolationSpeed,
      1f,
      100f,
      _currentPanelConfig.InterpolationSpeed,
      value =>
      {
        _currentPanelConfig.InterpolationSpeed = SwivelInterpolationCore.Normalize(value);
        _state.MarkConfigEdited();
      });

    if (_currentPanelConfig.Mode == SwivelMode.Rotate || _currentPanelConfig.Mode == SwivelMode.TargetWind)
    {
      SwivelUIHelpers.AddSectionLabel(_contentRoot, styles, ModTranslations.Swivel_RotationSettings);
      if (_currentPanelConfig.Mode == SwivelMode.Rotate)
      {
        SwivelUIHelpers.AddMultiToggleRow(
          _contentRoot,
          styles,
          ModTranslations.Swivel_HingeAxes,
          new[] { "X", "Y", "Z" },
          new[]
          {
            _currentPanelConfig.HingeAxes.HasFlag(HingeAxis.X),
            _currentPanelConfig.HingeAxes.HasFlag(HingeAxis.Y),
            _currentPanelConfig.HingeAxes.HasFlag(HingeAxis.Z)
          },
          selected =>
          {
            var axes = HingeAxis.None;
            if (selected[0]) axes |= HingeAxis.X;
            if (selected[1]) axes |= HingeAxis.Y;
            if (selected[2]) axes |= HingeAxis.Z;
            _currentPanelConfig.HingeAxes = axes;
            _state.MarkConfigEdited();
          });
        AddEulerSlider(ModTranslations.Swivel_MaxXAngle, 0);
      }
      AddEulerSlider(ModTranslations.Swivel_MaxYAngle, 1);
      if (_currentPanelConfig.Mode == SwivelMode.Rotate)
      {
        AddEulerSlider(ModTranslations.Swivel_MaxZAngle, 2);
      }
    }

    if (_currentPanelConfig.Mode == SwivelMode.Move)
    {
      SwivelUIHelpers.AddSectionLabel(_contentRoot, styles, ModTranslations.Swivel_MovementSettings);
      AddOffsetSlider(ModTranslations.Swivel_TargetXOffset, 0);
      AddOffsetSlider(ModTranslations.Swivel_TargetYOffset, 1);
      AddOffsetSlider(ModTranslations.Swivel_TargetZOffset, 2);
    }

    _focusables.Add(CreateModernButton(_contentRoot, ModTranslations.Swivel_SaveConfig, 180f, SaveUnifiedConfig, true).gameObject);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity slider construction and event wiring." */)]
  private void AddEulerSlider(string label, int axis)
  {
    AddConfigSlider(label, 0f, 360f, SwivelPanelState.GetAxisValue(_currentPanelConfig.MaxEuler, axis), value =>
    {
      _currentPanelConfig.MaxEuler = SwivelPanelState.SetAxisValue(_currentPanelConfig.MaxEuler, axis, value);
      _state.MarkConfigEdited();
    });
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity slider construction and event wiring." */)]
  private void AddOffsetSlider(string label, int axis)
  {
    AddConfigSlider(label, MinTargetOffset, MaxTargetOffset, SwivelPanelState.GetAxisValue(_currentPanelConfig.MovementOffset, axis), value =>
    {
      _currentPanelConfig.MovementOffset = SwivelPanelState.SetAxisValue(_currentPanelConfig.MovementOffset, axis, value);
      _state.MarkConfigEdited();
    });
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity slider construction and event wiring." */)]
  private void AddConfigSlider(string label, float min, float max, float value, Action<float> onChanged)
  {
    if (_contentRoot == null) return;
    var row = SwivelUIHelpers.AddSliderRow(
      _contentRoot,
      CreateModernStyles(),
      label,
      min,
      max,
      value,
      newValue => onChanged(newValue));
    var slider = row.GetComponentInChildren<Slider>();
    if (slider != null)
    {
      _focusables.Add(slider.gameObject);
    }
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity/Valheim integration boundary commits a networked mechanism config." */)]
  private void SaveConnection()
  {
    if (_mechanismSwitch == null || !_mechanismSwitch.IsNetViewValid())
    {
      SetStatus(ModTranslations.Swivel_ErrorNoValidMechanism, true);
      return;
    }

    var config = new MechanismSwitchCustomConfig
    {
      SelectedAction = _mechanismConfig.SelectedAction,
      TargetSwivelId = _mechanismConfig.TargetSwivelId,
      TargetSwivel = CurrentSwivel
    };
    _mechanismSwitch.prefabConfigSync.Request_CommitConfigChange(config);
    _mechanismSwitch.SelectedAction = config.SelectedAction;
    _mechanismSwitch.TargetSwivelId = config.TargetSwivelId;
    _state.MarkConnectionSaved();
    SetStatus(ModTranslations.Swivel_ConnectionSaved, false);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity/Valheim integration boundary commits a networked swivel config." */)]
  private void SaveUnifiedConfig()
  {
    var swivel = CurrentSwivel as SwivelComponentBridge;
    if (swivel == null || !swivel.IsNetViewValid())
    {
      SetStatus(ModTranslations.Swivel_ErrorNoValidSwivel, true);
      return;
    }

    var config = new SwivelCustomConfig();
    config.ApplyFrom(_currentPanelConfig);
    config.MotionState = swivel.MotionState;
    config.InterpolationSpeed = SwivelInterpolationCore.Normalize(config.InterpolationSpeed);
    swivel.prefabConfigSync.Request_CommitConfigChange(config);
    _state.MarkConfigSaved();
    SetStatus(ModTranslations.Swivel_ConfigSaved, false);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI helper construction." */)]
  private static Transform CreateModernRow(Transform parent, float height)
  {
    var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    row.transform.SetParent(parent, false);
    var layout = row.GetComponent<HorizontalLayoutGroup>();
    layout.spacing = 10f;
    layout.childAlignment = TextAnchor.MiddleLeft;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = false;
    layout.childForceExpandHeight = false;
    row.GetComponent<LayoutElement>().minHeight = height;
    row.GetComponent<LayoutElement>().preferredHeight = height;
    return row.transform;
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI helper construction." */)]
  private static Transform CreateModernCard(Transform parent)
  {
    var card = new GameObject("Card", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    card.transform.SetParent(parent, false);
    card.GetComponent<Image>().color = new Color(0.18f, 0.14f, 0.11f, 0.92f);
    var layout = card.GetComponent<VerticalLayoutGroup>();
    layout.padding = new RectOffset(14, 14, 14, 14);
    layout.spacing = 12f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;
    card.GetComponent<LayoutElement>().flexibleWidth = 1f;
    return card.transform;
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI helper construction." */)]
  private static Button CreateModernButton(Transform parent, string label, float width, Action action, bool interactable)
  {
    var buttonObject = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
    buttonObject.transform.SetParent(parent, false);
    buttonObject.GetComponent<Image>().color = interactable ? InactiveTabColor : new Color(0.15f, 0.15f, 0.15f, 0.7f);
    var button = buttonObject.GetComponent<Button>();
    button.interactable = interactable;
    button.onClick.AddListener(() => action());
    var layout = buttonObject.GetComponent<LayoutElement>();
    layout.minHeight = 44f;
    layout.preferredHeight = 44f;
    if (width > 0f)
    {
      layout.minWidth = width;
      layout.preferredWidth = width;
      layout.flexibleWidth = 0f;
    }
    else
    {
      layout.flexibleWidth = 1f;
    }
    var text = CreateModernText(buttonObject.transform, label, 18, interactable ? Color.white : Color.gray);
    text.alignment = TextAnchor.MiddleCenter;
    StretchRect((RectTransform)text.transform);
    return button;
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI helper construction." */)]
  private static Text CreateModernText(Transform parent, string value, int fontSize, Color color)
  {
    var textObject = new GameObject("Text", typeof(RectTransform), typeof(Text));
    textObject.transform.SetParent(parent, false);
    var text = textObject.GetComponent<Text>();
    text.text = value;
    text.font = GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : Resources.GetBuiltinResource<Font>("Arial.ttf");
    text.fontSize = fontSize;
    text.resizeTextMinSize = 16;
    text.resizeTextForBestFit = true;
    text.resizeTextMaxSize = fontSize;
    text.color = color;
    return text;
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI helper construction." */)]
  private static void CreateInfo(Transform parent, string message, bool error)
  {
    var info = new GameObject("Info", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    info.transform.SetParent(parent, false);
    info.GetComponent<Image>().color = error
      ? new Color(0.32f, 0.13f, 0.11f, 0.92f)
      : new Color(0.16f, 0.20f, 0.14f, 0.92f);
    var layout = info.GetComponent<VerticalLayoutGroup>();
    layout.padding = new RectOffset(18, 18, 16, 16);
    info.GetComponent<LayoutElement>().minHeight = 92f;
    CreateModernText(info.transform, message, 19, error ? ErrorColor : Color.white);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI style construction." */)]
  private static SwivelUISharedStyles CreateModernStyles()
  {
    return new SwivelUISharedStyles
    {
      FontSizeRowLabel = 20,
      FontSizeDropdownLabel = 19,
      FontSizeSectionLabel = 22,
      DropdownItemHeight = 38,
      LabelMinWidth = 190,
      LabelPreferredWidth = 240,
      ScrollViewBackgroundColor = PanelBackgroundColor,
      DropdownOptionsContainerColor = new Color(0.27f, 0.22f, 0.17f, 1f),
      InputTextColor = Color.black
    };
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI status update." */)]
  private void SetStatus(string message, bool isError)
  {
    if (_statusText == null) return;
    _statusText.text = isError && message != string.Empty
      ? $"{ModTranslations.Swivel_ErrorPrefix}: {message}"
      : message;
    _statusText.color = isError ? ErrorColor : SuccessColor;
  }

  [ExcludeFromCodeCoverage( /* Justification = "Presentation-only mapping from mechanism actions to localized labels." */)]
  private static string[] GetMechanismActionNames()
  {
    return
    [
      ModTranslations.Swivel_ActionCommandsHud,
      ModTranslations.Swivel_ActionCreativeMode,
      ModTranslations.Swivel_ActionColliderEdit,
      ModTranslations.Swivel_ActionSwivelEdit,
      ModTranslations.Swivel_ActionSwivelActivate,
      ModTranslations.Swivel_ActionNone,
      ModTranslations.Swivel_ActionVehicleDock,
      ModTranslations.Swivel_ActionFireCannons
    ];
  }

  [ExcludeFromCodeCoverage( /* Justification = "Presentation-only mapping from state reasons to localized labels." */)]
  private static string GetUnavailableMessage(SwivelConfigUnavailableReason reason)
  {
    return reason switch
    {
      SwivelConfigUnavailableReason.NoSwivelSelected => ModTranslations.Swivel_ConfigNoConnection,
      SwivelConfigUnavailableReason.SwivelUnavailable => ModTranslations.Swivel_ConfigConnectionUnavailable,
      _ => ModTranslations.Swivel_ConfigNoMechanism
    };
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity transform layout helper." */)]
  private static void StretchRect(RectTransform rect)
  {
    rect.anchorMin = Vector2.zero;
    rect.anchorMax = Vector2.one;
    rect.offsetMin = new Vector2(8f, 3f);
    rect.offsetMax = new Vector2(-8f, -3f);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity object lifecycle helper." */)]
  private static void ClearChildren(Transform parent)
  {
    for (var i = parent.childCount - 1; i >= 0; i--)
    {
      Destroy(parent.GetChild(i).gameObject);
    }
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity AddComponent integration boundary." */)]
  public static void Init()
  {
    if (!Instance && Game.instance)
    {
      Game.instance.gameObject.AddComponent<SwivelUIPanelComponentIntegration>();
    }
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity/Valheim nearby-component lookup integration boundary." */)]
  public void TryGetCurrentSwivelIntegration()
  {
    if (!_currentSwivel && Player.m_localPlayer)
    {
      SwivelHelpers.FindAllSwivelsWithinRange(Player.m_localPlayer.transform.position, out _, out _currentSwivel);
    }
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI binding adapter; unified state is tested through SwivelPanelState." */)]
  public override void BindTo(SwivelComponent target, bool isToggle = false)
  {
    if (!target)
    {
      LoggerProvider.LogDebug("No swivel to open this panel");
      HideUnified();
      return;
    }

    if (_currentSwivel)
    {
      var swivelComponentIntegration = _currentSwivel as SwivelComponentBridge;
      if (swivelComponentIntegration != null)
      {
        swivelComponentIntegration.prefabConfigSync.Load();
      }
    }

    BindUnified(target, isToggle);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Unity UI synchronization adapter." */)]
  public void SyncUIFromPartialConfig(SwivelCustomConfig updated)
  {
    if (_currentSwivel == null) return;
    if (_isUnifiedPanel)
    {
      if (_state.HasUnsavedConfigChanges) return;
      _currentPanelConfig = new SwivelCustomConfig();
      _currentPanelConfig.ApplyFrom(updated);
      if (_isOpen && _state.ActiveTab == SwivelPanelTab.Config)
      {
        RebuildUnifiedContent();
      }
      return;
    }
    if (IsEditing) return;

    // Ignore MotionState (readonly)
    var old = _currentPanelConfig;

    if (updated.Mode != old.Mode)
    {
      modeDropdown.value = (int)updated.Mode;
      _currentPanelConfig.Mode = updated.Mode;
      RefreshUI();
    }

    if (!Mathf.Approximately(updated.InterpolationSpeed, old.InterpolationSpeed))
    {
      movementLerpRow.GetComponentInChildren<Slider>().SetValueWithoutNotify(updated.InterpolationSpeed);
      _currentPanelConfig.InterpolationSpeed = updated.InterpolationSpeed;
    }

    if (updated.HingeAxes != old.HingeAxes)
    {
      var toggles = hingeAxisRow.GetComponentsInChildren<Toggle>();
      if (toggles.Length == 3)
      {
        toggles[0].isOn = updated.HingeAxes.HasFlag(HingeAxis.X);
        toggles[1].isOn = updated.HingeAxes.HasFlag(HingeAxis.Y);
        toggles[2].isOn = updated.HingeAxes.HasFlag(HingeAxis.Z);
      }
      _currentPanelConfig.HingeAxes = updated.HingeAxes;
    }

    if (updated.MaxEuler != old.MaxEuler)
    {
      maxXRow.GetComponentInChildren<Slider>().value = updated.MaxEuler.x;
      maxYRow.GetComponentInChildren<Slider>().value = updated.MaxEuler.y;
      maxZRow.GetComponentInChildren<Slider>().value = updated.MaxEuler.z;
      _currentPanelConfig.MaxEuler = updated.MaxEuler;
    }

    if (updated.MovementOffset != old.MovementOffset)
    {
      targetDistanceXRow.GetComponentInChildren<Slider>().value = updated.MovementOffset.x;
      targetDistanceYRow.GetComponentInChildren<Slider>().value = updated.MovementOffset.y;
      targetDistanceZRow.GetComponentInChildren<Slider>().value = updated.MovementOffset.z;
      _currentPanelConfig.MovementOffset = updated.MovementOffset;
    }

    // Optional: update MotionState label visually if needed
    motionStateDropdown.value = (int)updated.MotionState;
    IsEditing = false;
  }


  [ExcludeFromCodeCoverage( /* Justification = "Unity/Valheim legacy network save adapter." */)]
  protected override void OnPanelSave()
  {
    TryGetCurrentSwivelIntegration();
    var swivelComponentIntegration = _currentSwivel as SwivelComponentBridge;
    if (!swivelComponentIntegration || !swivelComponentIntegration.IsNetViewValid()) return;

    // We do not let local overrides of this readonly value.
    var saveConfig = new SwivelCustomConfig();
    saveConfig.ApplyFrom(_currentPanelConfig);

    // overrides/guards for config
    saveConfig.MotionState = swivelComponentIntegration.MotionState;

    if (saveConfig.Mode == SwivelMode.None && modeDropdown.value != (int)SwivelMode.None)
    {
      LoggerProvider.LogWarning("Swivel is in None mode, but the UI does not match. Not saving. This is a bug.");
      return;
    }

    swivelComponentIntegration.prefabConfigSync.Request_CommitConfigChange(saveConfig);
  }

  private const string PanelName = "ValheimVehicles_SwivelPanel";

  [ExcludeFromCodeCoverage( /* Justification = "Unity legacy panel construction adapter." */)]
  public override GameObject CreateUIRoot()
  {
    return PanelUtil.CreateDraggableHideShowPanel(PanelName, VehicleGui.GetVehicleGui().transform, panelStyles, buttonStyles, ModTranslations.GuiShow, ModTranslations.GuiHide, GuiConfig.SwivelPanelLocation);
  }
}