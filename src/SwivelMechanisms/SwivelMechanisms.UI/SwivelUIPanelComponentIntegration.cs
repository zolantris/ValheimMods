using System;
using System.Collections.Generic;
using System.Globalization;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.SharedScripts.VehicleGui;
using Zolantris.ModUtils;

namespace ValheimVehicles.UI;

/// <summary>
/// Modern tabbed uGUI panel for Mechanism Switch &amp; Swivel configuration,
/// matching <see cref="VehicleUIPanel"/>'s dedicated scaled Canvas,
/// <see cref="VehicleGuiWidgets"/> styling, <see cref="PanelDragHandle"/>,
/// <see cref="PanelResizeHandle"/>, and <see cref="VehicleGuiListComponent"/> list controls.
/// </summary>
public class SwivelUIPanelComponentIntegration : SwivelUIPanelComponent
{
  private const int PanelSortingOrder = 520;
  private const string CanvasName = "ValheimVehicles_SwivelUIPanel_Canvas";
  private const string PanelName = "ValheimVehicles_SwivelPanel";

  private static readonly Color UnsavedAccentColor = new(0.95f, 0.78f, 0.25f, 1f);
  private static readonly Color SliderTrackColor = new(0.22f, 0.19f, 0.16f, 1f);
  private static readonly Color SliderFillColor = VehicleGuiWidgets.TabActiveColor;
  private static readonly Color SliderHandleColor = new(0.92f, 0.88f, 0.80f, 1f);
  private static readonly Color StatusBarColor = new(0.07f, 0.06f, 0.05f, 0.96f);
  private static readonly Color RowOddColor = new(0.12f, 0.10f, 0.08f, 0.92f);
  private static readonly Color RowSelectedColor = new(0.32f, 0.24f, 0.12f, 0.96f);

  public static new SwivelUIPanelComponentIntegration? Instance =>
    SwivelUIPanelComponent.Instance as SwivelUIPanelComponentIntegration;

  public SwivelPanelState State => _state;
  public bool IsOpen => _isOpen;
  public GameObject? CanvasRoot => _canvasRoot;

  private SwivelPanelState? _stateBacking;
  private SwivelPanelState _state => _stateBacking ??= new SwivelPanelState();

  private GuiListState? _swivelListStateBacking;
  private GuiListState _swivelListState => _swivelListStateBacking ??= new GuiListState(sortAscending: true);

  private GuiListState? _dockStationListStateBacking;
  private GuiListState _dockStationListState => _dockStationListStateBacking ??= new GuiListState(sortAscending: true);

  private Transform? _dockStationRowsRoot;
  private Text? _dockStationSelectionSummaryText;

  private List<SwivelComponent>? _availableSwivelsBacking;
  private List<SwivelComponent> _availableSwivels =>
    _availableSwivelsBacking ??= new List<SwivelComponent>();

  private List<GameObject>? _focusablesBacking;
  private List<GameObject> _focusables =>
    _focusablesBacking ??= new List<GameObject>();

  private MechanismSwitchCustomConfig? _mechanismConfigBacking;
  private MechanismSwitchCustomConfig _mechanismConfig =>
    _mechanismConfigBacking ??= new MechanismSwitchCustomConfig();

  private VehicleGuiWidgets? _widgetsBacking;
  private VehicleGuiWidgets Widgets => _widgetsBacking ??= new VehicleGuiWidgets(
    () => GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : null);

  private MechanismSwitch? _mechanismSwitch;
  private GameObject? _canvasRoot;
  private Transform? _tabBarRoot;
  private Transform? _contentRoot;
  private Transform? _swivelRowsRoot;
  private Text? _swivelSelectionSummaryText;
  private Button? _clearConnectionButton;
  private Text? _statusText;
  private Button? _footerSaveButton;
  private Text? _footerSaveButtonText;
  private bool _isOpen;
  private bool _isBlockingInput;
  private int _openedFrame = -1;

  // Thin Valheim platform integration boundaries (overridable in headless NUnity tests).
  internal Func<bool>? IsGamepadActiveProvider;
  internal Func<string, bool>? GetJoyButtonDownProvider;
  internal Func<bool>? IsConsoleVisibleProvider;
  internal Func<KeyCode, bool>? GetKeyDownProvider;
  internal Action<bool>? BlockInputProvider;
  internal Func<int, SwivelComponent?>? SwivelResolverProvider;
  internal Func<MechanismSwitch, List<SwivelComponent>>? NearbySwivelsProvider;
  internal Func<MechanismSwitch, bool>? IsMechanismValidProvider;
  internal Func<SwivelComponent, bool>? IsSwivelValidProvider;
  internal Action<MechanismSwitch, MechanismSwitchCustomConfig>? CommitConnectionProvider;
  internal Action<SwivelComponent, SwivelCustomConfig>? CommitSwivelConfigProvider;
  internal Func<Transform, GameObject?>? WoodpanelFactoryProvider;

  public override void OnAwake()
  {
    if (ZNetView.m_forceDisableInit) return;
  }

  public void OnDisable()
  {
    SetInputBlockState(false);
  }

  protected override void OnDestroy()
  {
    base.OnDestroy();
    SetInputBlockState(false);
    if (_canvasRoot != null)
    {
      Destroy(_canvasRoot);
      _canvasRoot = null;
      panelRoot = null;
    }
  }

  private void Update()
  {
    if (!_isOpen) return;

    var escapePressed = CheckKeyDown(KeyCode.Escape) || CheckJoyButtonDown("JoyButtonB");
    if (escapePressed && SwivelPanelState.CanCloseOnEscape(Time.frameCount, _openedFrame, CheckConsoleVisible()))
    {
      HideUnified();
      return;
    }

    if (!CheckGamepadActive() || EventSystem.current == null || _focusables.Count == 0) return;
    var selected = EventSystem.current.currentSelectedGameObject;
    if (selected == null || !selected.activeInHierarchy)
    {
      EventSystem.current.SetSelectedGameObject(_focusables[0]);
    }
  }

  public static void Init()
  {
    if (!Instance && Game.instance)
    {
      Game.instance.gameObject.AddComponent<SwivelUIPanelComponentIntegration>();
    }
  }

  public void BindUnified(MechanismSwitch? mechanismSwitch, SwivelPanelTab tab, bool isToggle = false)
  {
    if (isToggle && _isOpen && _mechanismSwitch == mechanismSwitch && _state.ActiveTab == tab)
    {
      HideUnified();
      return;
    }

    _mechanismSwitch = mechanismSwitch;
    _mechanismConfigBacking = null;
    _swivelListState.Reset(sortAscending: true);
    _dockStationListState.Reset(sortAscending: true);
    _swivelRowsRoot = null;
    _swivelSelectionSummaryText = null;
    _clearConnectionButton = null;
    _dockStationRowsRoot = null;
    _dockStationSelectionSummaryText = null;

    if (_mechanismSwitch != null)
    {
      _mechanismConfig.SelectedAction = _mechanismSwitch.SelectedAction == MechanismAction.SwivelEditMode
        ? MechanismAction.SwivelActivateMode
        : _mechanismSwitch.SelectedAction;
      _mechanismConfig.SwivelTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(_mechanismSwitch.SwivelTriggerMode);
      _mechanismConfig.SwivelSyncPhaseAtTarget = _mechanismSwitch.SwivelSyncPhaseAtTarget;
      var loadedTargets = _mechanismSwitch.Config.GetNormalizedSwivelTargets();
      if (loadedTargets.Count == 0 && _mechanismSwitch.TargetSwivelId != 0)
      {
        loadedTargets.Add(new MechanismSwivelTargetEntry(
          _mechanismSwitch.TargetSwivelId,
          MechanismSwivelTargetMode.StartToEnd));
      }

      _mechanismConfig.SwivelTargets = loadedTargets;
      _mechanismConfig.TargetSwivelId = loadedTargets.Count > 0 ? loadedTargets[0].SwivelId : 0;
      _mechanismConfig.TargetSwivel = ResolveSwivel(_mechanismConfig.TargetSwivelId) ?? (_mechanismSwitch.TargetSwivel as SwivelComponent);
      _mechanismConfig.DockRole = _mechanismSwitch.DockRole;
      _mechanismConfig.TargetStationId = _mechanismSwitch.TargetStationId ?? string.Empty;
      RefreshAvailableSwivels();
    }
    else
    {
      _availableSwivels.Clear();
    }

    if (CurrentSwivel == null && _mechanismConfig.TargetSwivelId != 0)
    {
      CurrentSwivel = ResolveSwivel(_mechanismConfig.TargetSwivelId);
    }

    var effectiveTab = tab == SwivelPanelTab.Config &&
      !SwivelPanelState.ShowsSwivelConfigTab(_mechanismSwitch != null, _mechanismConfig.SelectedAction)
      ? SwivelPanelTab.Connection
      : tab;

    LoadCurrentSwivelConfig();
    _state.Open(effectiveTab);
    EnsureUnifiedPanel();
    if (panelRoot == null) return;

    _isOpen = true;
    _openedFrame = Time.frameCount;

    if (_canvasRoot != null && !_canvasRoot.activeSelf)
    {
      _canvasRoot.SetActive(true);
    }

    panelRoot.SetActive(true);
    panelRoot.transform.SetAsLastSibling();
    ClampPanelToParentBounds((RectTransform)panelRoot.transform);
    SetInputBlockState(true);
    RebuildUnifiedContent();
  }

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

  public override void BindTo(SwivelComponent target, bool isToggle = false)
  {
    if (!target)
    {
      LoggerProvider.LogDebug("No swivel to open this panel");
      HideUnified();
      return;
    }

    if (target is SwivelComponentBridge swivelComponentIntegration &&
        swivelComponentIntegration.prefabConfigSync != null)
    {
      swivelComponentIntegration.prefabConfigSync.Load();
    }

    BindUnified(target, isToggle);
  }

  public void HideUnified()
  {
    _isOpen = false;
    _swivelListState.Reset(sortAscending: true);
    _dockStationListState.Reset(sortAscending: true);
    _swivelRowsRoot = null;
    _swivelSelectionSummaryText = null;
    _clearConnectionButton = null;
    _dockStationRowsRoot = null;
    _dockStationSelectionSummaryText = null;
    if (panelRoot != null)
    {
      panelRoot.SetActive(false);
    }
    SetInputBlockState(false);
  }

  public void SyncUIFromPartialConfig(SwivelCustomConfig updated)
  {
    if (_currentSwivel == null || _state.HasUnsavedConfigChanges) return;
    _currentPanelConfig = new SwivelCustomConfig();
    _currentPanelConfig.ApplyFrom(updated);
    if (_isOpen && _state.ActiveTab == SwivelPanelTab.Config)
    {
      RebuildUnifiedContent();
    }
  }

  private void SetInputBlockState(bool requestedBlock)
  {
    var effectiveBlock = requestedBlock && PanelInputBlockPolicy.ShouldAllowBlockInputRequest(
      requestedState: true,
      blockGameInputWhenPanelsOpen: InputsConfig.PanelsBlockGameInput?.Value ?? InputsConfig.DefaultPanelsBlockGameInput,
      isControllerActive: CheckGamepadActive(),
      blockGameInputForController: InputsConfig.PanelsBlockGameInputForController?.Value ?? InputsConfig.DefaultPanelsBlockGameInputForController);

    if (effectiveBlock == _isBlockingInput) return;
    _isBlockingInput = effectiveBlock;
    ApplyBlockInput(effectiveBlock);
  }

  internal static void ClampPanelToParentBounds(RectTransform panelRect)
  {
    var parentRect = panelRect.parent as RectTransform;
    var parentSize = parentRect != null ? parentRect.rect.size : Vector2.zero;
    panelRect.anchoredPosition = SwivelPanelState.ClampPanelAnchoredPosition(
      panelRect.anchoredPosition,
      panelRect.rect.size,
      panelRect.sizeDelta,
      parentSize);
  }

  private void RefreshAvailableSwivels()
  {
    _availableSwivels.Clear();
    if (_mechanismSwitch == null)
    {
      CurrentSwivel = null;
      return;
    }

    var previousEditingId = CurrentSwivel != null ? CurrentSwivel.SwivelPersistentId : 0;
    CurrentSwivel = null;

    var nearby = GetNearbySwivels(_mechanismSwitch);
    for (var i = 0; i < nearby.Count; i++)
    {
      var swivel = nearby[i];
      if (swivel != null && !_availableSwivels.Contains(swivel))
      {
        _availableSwivels.Add(swivel);
      }
    }

    var normalizedTargets = _mechanismConfig.GetNormalizedSwivelTargets();
    SwivelComponent? firstResolved = null;
    SwivelComponent? preservedEditing = null;

    for (var i = 0; i < normalizedTargets.Count; i++)
    {
      var targetId = normalizedTargets[i].SwivelId;
      var resolved = ResolveSwivel(targetId);
      if (resolved == null && targetId == _mechanismConfig.TargetSwivelId)
      {
        resolved = _mechanismConfig.TargetSwivel as SwivelComponent;
      }

      if (resolved == null) continue;
      if (!_availableSwivels.Contains(resolved))
      {
        _availableSwivels.Add(resolved);
      }

      if (firstResolved == null)
      {
        firstResolved = resolved;
      }

      if (previousEditingId != 0 && resolved.SwivelPersistentId == previousEditingId)
      {
        preservedEditing = resolved;
      }
    }

    if (preservedEditing != null)
    {
      CurrentSwivel = preservedEditing;
    }
    else if (firstResolved != null)
    {
      CurrentSwivel = firstResolved;
    }
  }

  private void LoadCurrentSwivelConfig()
  {
    _currentPanelConfig = new SwivelCustomConfig();
    if (CurrentSwivel != null)
    {
      _currentPanelConfig.ApplyFrom(CurrentSwivel);
    }
  }

  private void EnsureUnifiedPanel()
  {
    if (panelRoot != null && _canvasRoot != null) return;

    if (_canvasRoot == null)
    {
      _canvasRoot = new GameObject(CanvasName, typeof(RectTransform));
      DontDestroyOnLoad(_canvasRoot);

      var canvasRt = (RectTransform)_canvasRoot.transform;
      canvasRt.anchorMin = Vector2.zero;
      canvasRt.anchorMax = Vector2.zero;
      canvasRt.pivot = new Vector2(0.5f, 0.5f);
      canvasRt.sizeDelta = new Vector2(
        SwivelPanelState.ReferenceCanvasWidth,
        SwivelPanelState.ReferenceCanvasHeight);

      var canvas = _canvasRoot.AddComponent<Canvas>();
      canvas.renderMode = RenderMode.ScreenSpaceOverlay;
      canvas.sortingOrder = PanelSortingOrder;

      var scaler = _canvasRoot.AddComponent<CanvasScaler>();
      scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
      scaler.referenceResolution = new Vector2(
        SwivelPanelState.ReferenceCanvasWidth,
        SwivelPanelState.ReferenceCanvasHeight);
      scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
      scaler.matchWidthOrHeight = 1f;

      _canvasRoot.AddComponent<GraphicRaycaster>();
    }

    if (WoodpanelFactoryProvider != null)
    {
      panelRoot = WoodpanelFactoryProvider(_canvasRoot.transform);
    }
    else if (GUIManager.Instance != null)
    {
      panelRoot = GUIManager.Instance.CreateWoodpanel(
        _canvasRoot.transform,
        new Vector2(0.5f, 0.5f),
        new Vector2(0.5f, 0.5f),
        Vector2.zero,
        SwivelPanelState.DefaultPanelWidth,
        SwivelPanelState.DefaultPanelHeight,
        false);
    }

    if (panelRoot == null)
    {
      panelRoot = new GameObject(PanelName, typeof(RectTransform), typeof(Image));
      panelRoot.transform.SetParent(_canvasRoot.transform, false);
      var fallbackRt = (RectTransform)panelRoot.transform;
      fallbackRt.sizeDelta = new Vector2(
        SwivelPanelState.DefaultPanelWidth,
        SwivelPanelState.DefaultPanelHeight);
    }

    panelRoot.name = PanelName;
    var rect = (RectTransform)panelRoot.transform;
    rect.anchorMin = new Vector2(0.5f, 0.5f);
    rect.anchorMax = new Vector2(0.5f, 0.5f);
    rect.pivot = new Vector2(0.5f, 0.5f);
    rect.anchoredPosition = Vector2.zero;

    var background = panelRoot.GetComponent<Image>();
    if (background != null)
    {
      background.color = VehicleGuiWidgets.PanelColor;
      background.raycastTarget = true;
    }

    var layout = panelRoot.GetComponent<VerticalLayoutGroup>() ?? panelRoot.AddComponent<VerticalLayoutGroup>();
    layout.padding = new RectOffset(16, 16, 16, 16);
    layout.spacing = 10f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;

    BuildUnifiedHeader(panelRoot.transform, rect);
    BuildUnifiedTabBar(panelRoot.transform);
    BuildUnifiedBody(panelRoot.transform);
    BuildUnifiedStatusBar(panelRoot.transform);

    PanelDragHandle.Attach(panelRoot, rect);
    PanelResizeHandle.Attach(rect, new Vector2(680f, 520f), new Vector2(1600f, 960f));
    panelRoot.SetActive(false);
  }

  private void BuildUnifiedHeader(Transform parent, RectTransform panelRect)
  {
    var header = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    header.transform.SetParent(parent, false);
    var le = header.GetComponent<LayoutElement>();
    le.minHeight = 44f;
    le.preferredHeight = 44f;
    le.flexibleHeight = 0f;

    var hl = header.GetComponent<HorizontalLayoutGroup>();
    hl.spacing = 12f;
    hl.childAlignment = TextAnchor.MiddleLeft;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = false;
    hl.childForceExpandHeight = false;

    var title = Widgets.CreateText(header.transform, ResolveText(ModTranslations.Swivel_PanelTitle, "Mechanism Toggle Controls"), 24, Color.white);
    var titleLe = title.gameObject.AddComponent<LayoutElement>();
    titleLe.flexibleWidth = 1f;
    titleLe.minHeight = 38f;
    titleLe.preferredHeight = 38f;

    PanelDragHandle.Attach(header, panelRect);

    var closeBtn = Widgets.CreateButton(header.transform, "Close", 120f, HideUnified, true, centerText: true);
    _focusables.Add(closeBtn.gameObject);
  }

  private void BuildUnifiedTabBar(Transform parent)
  {
    var bar = new GameObject("TabBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    bar.transform.SetParent(parent, false);
    var le = bar.GetComponent<LayoutElement>();
    le.minHeight = 44f;
    le.preferredHeight = 44f;
    le.flexibleHeight = 0f;

    var hl = bar.GetComponent<HorizontalLayoutGroup>();
    hl.spacing = 8f;
    hl.childAlignment = TextAnchor.MiddleLeft;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = true;
    hl.childForceExpandHeight = false;
    _tabBarRoot = bar.transform;
  }

  private void BuildUnifiedBody(Transform parent)
  {
    var body = new GameObject("Body", typeof(RectTransform), typeof(ScrollRect), typeof(Image), typeof(LayoutElement));
    body.transform.SetParent(parent, false);
    body.GetComponent<Image>().color = VehicleGuiWidgets.BodyColor;
    var bodyLe = body.GetComponent<LayoutElement>();
    bodyLe.flexibleHeight = 1f;
    bodyLe.minHeight = 260f;

    var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
    viewport.transform.SetParent(body.transform, false);
    var viewportRt = (RectTransform)viewport.transform;
    viewportRt.anchorMin = Vector2.zero;
    viewportRt.anchorMax = Vector2.one;
    viewportRt.offsetMin = Vector2.zero;
    viewportRt.offsetMax = Vector2.zero;

    var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
    content.transform.SetParent(viewport.transform, false);
    var contentRt = (RectTransform)content.transform;
    contentRt.anchorMin = new Vector2(0f, 1f);
    contentRt.anchorMax = new Vector2(1f, 1f);
    contentRt.pivot = new Vector2(0.5f, 1f);
    contentRt.anchoredPosition = Vector2.zero;
    contentRt.sizeDelta = Vector2.zero;

    var layout = content.GetComponent<VerticalLayoutGroup>();
    layout.padding = new RectOffset(16, 16, 16, 16);
    layout.spacing = 12f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;
    content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

    var scroll = body.GetComponent<ScrollRect>();
    scroll.viewport = viewportRt;
    scroll.content = contentRt;
    scroll.vertical = true;
    scroll.horizontal = false;
    scroll.scrollSensitivity = 90f;
    _contentRoot = content.transform;
  }

  private void BuildUnifiedStatusBar(Transform parent)
  {
    var footer = new GameObject("StatusBar", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    footer.transform.SetParent(parent, false);
    footer.GetComponent<Image>().color = StatusBarColor;
    var le = footer.GetComponent<LayoutElement>();
    le.minHeight = 46f;
    le.preferredHeight = 46f;
    le.flexibleHeight = 0f;

    var layout = footer.GetComponent<HorizontalLayoutGroup>();
    layout.padding = new RectOffset(10, 10, 4, 4);
    layout.spacing = 10f;
    layout.childAlignment = TextAnchor.MiddleLeft;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = false;
    layout.childForceExpandHeight = false;

    _statusText = Widgets.CreateText(footer.transform, string.Empty, 16, VehicleGuiWidgets.SuccessColor);
    var statusLe = _statusText.gameObject.AddComponent<LayoutElement>();
    statusLe.flexibleWidth = 1f;
    statusLe.minHeight = 32f;
    statusLe.preferredHeight = 34f;

    _footerSaveButton = Widgets.CreateButton(
      footer.transform,
      ResolveText(ModTranslations.Swivel_SaveConfig, "Save Config"),
      200f,
      HandleFooterSaveClick,
      true,
      centerText: true);
    _footerSaveButton.gameObject.name = "FooterSaveButton";
    _footerSaveButton.GetComponent<Image>().color = VehicleGuiWidgets.TabActiveColor;
    _footerSaveButtonText = _footerSaveButton.GetComponentInChildren<Text>();
    _footerSaveButton.gameObject.SetActive(false);
  }

  private void HandleFooterSaveClick()
  {
    if (_state.ActiveTab == SwivelPanelTab.Connection)
    {
      SaveConnection();
    }
    else
    {
      SaveUnifiedConfig();
    }
  }

  private void RefreshFooterSaveButton()
  {
    if (_footerSaveButton == null) return;

    if (_state.ActiveTab == SwivelPanelTab.Connection)
    {
      var showConnectionSave = _mechanismSwitch != null;
      _footerSaveButton.gameObject.SetActive(showConnectionSave);
      if (showConnectionSave && _footerSaveButtonText != null)
      {
        _footerSaveButtonText.text = ResolveText(ModTranslations.Swivel_SaveConnection, "Save Connection");
      }
      if (showConnectionSave) _focusables.Add(_footerSaveButton.gameObject);
      return;
    }

    var unavailable = SwivelPanelState.GetConfigUnavailableReason(
      _mechanismSwitch != null,
      _mechanismConfig.TargetSwivelId,
      CurrentSwivel != null);
    var showConfigSave = unavailable == SwivelConfigUnavailableReason.None;
    _footerSaveButton.gameObject.SetActive(showConfigSave);
    if (showConfigSave && _footerSaveButtonText != null)
    {
      _footerSaveButtonText.text = ResolveText(ModTranslations.Swivel_SaveConfig, "Save Config");
    }
    if (showConfigSave) _focusables.Add(_footerSaveButton.gameObject);
  }

  private void RebuildUnifiedContent()
  {
    if (_tabBarRoot == null || _contentRoot == null) return;
    _focusables.Clear();
    _swivelRowsRoot = null;
    _swivelSelectionSummaryText = null;
    _clearConnectionButton = null;
    _dockStationRowsRoot = null;
    _dockStationSelectionSummaryText = null;

    VehicleGuiWidgets.ClearChildren(_tabBarRoot);
    VehicleGuiWidgets.ClearChildren(_contentRoot);

    var showSwivelConfigTab = SwivelPanelState.ShowsSwivelConfigTab(
      _mechanismSwitch != null,
      _mechanismConfig.SelectedAction);
    if (!showSwivelConfigTab && _state.ActiveTab == SwivelPanelTab.Config)
    {
      _state.SelectTab(SwivelPanelTab.Connection);
    }

    AddUnifiedTabButton(ResolveText(ModTranslations.Swivel_TabConnection, "Connection"), SwivelPanelTab.Connection);
    if (showSwivelConfigTab)
    {
      AddUnifiedTabButton(ResolveText(ModTranslations.Swivel_TabConfig, "Swivel Config"), SwivelPanelTab.Config);
    }

    if (_state.ActiveTab == SwivelPanelTab.Connection)
    {
      BuildConnectionTab();
    }
    else
    {
      BuildConfigTab();
    }

    RefreshFooterSaveButton();
    RefreshStatusBar();
  }

  private void AddUnifiedTabButton(string text, SwivelPanelTab tab)
  {
    if (_tabBarRoot == null) return;
    var button = Widgets.CreateSubTabButton(_tabBarRoot, text, _state.ActiveTab == tab, () =>
    {
      _state.SelectTab(tab);
      RebuildUnifiedContent();
    });
    _focusables.Add(button.gameObject);
  }

  private void BuildConnectionTab()
  {
    if (_contentRoot == null) return;
    if (_mechanismSwitch == null)
    {
      CreateInfoCard(_contentRoot, ResolveText(ModTranslations.Swivel_ConnectionNoMechanism, "Connection controls are available when this panel is opened from a mechanism switch."));
      return;
    }

    RefreshAvailableSwivels();

    var (leftCol, rightCol) = VehicleGuiWidgets.CreateTwoColumns(_contentRoot);

    // Left column: Mechanism Mode selector + Save Connection button
    Widgets.CreateText(leftCol, ResolveText(ModTranslations.Swivel_MechanismMode, "Mechanism Mode"), 20, VehicleGuiWidgets.HeadingColor);

    var actionOrder = GetOrderedMechanismActions();
    var actionNames = GetMechanismActionNames();
    for (var i = 0; i < actionOrder.Length; i++)
    {
      var action = actionOrder[i];
      var actionDisplayName = actionNames[(int)action];
      if (action == MechanismAction.None)
      {
        actionDisplayName = $"{actionDisplayName} (Disabled)";
      }

      var isSelected = _mechanismConfig.SelectedAction == action;
      var label = isSelected ? $"[SELECTED] {actionDisplayName}" : actionDisplayName;
      var actionButton = Widgets.CreateButton(leftCol, label, 0f, () =>
      {
        _mechanismConfig.SelectedAction = action;
        _state.MarkConnectionEdited();
        ShowUnsavedStatus();
        RebuildUnifiedContent();
      }, true);
      actionButton.GetComponent<Image>().color = isSelected
        ? VehicleGuiWidgets.TabActiveColor
        : VehicleGuiWidgets.TabInactiveColor;
      _focusables.Add(actionButton.gameObject);
    }

    if (_mechanismConfig.SelectedAction == MechanismAction.VehicleDock)
    {
      BuildMechanismDockSettings(rightCol);
      return;
    }

    if (!SwivelPanelState.UsesSwivelConnection(_mechanismConfig.SelectedAction))
    {
      Widgets.CreateText(
        rightCol,
        ResolveText(ModTranslations.Swivel_SelectedConnection, "Connected Swivel"),
        20,
        VehicleGuiWidgets.HeadingColor);
      Widgets.CreateWrappedText(
        rightCol,
        "Swivel connections are only used by Activate Swivel mode.",
        15,
        Color.gray);
      return;
    }

    // Right column: Searchable, sortable nearby swivels list
    var headerRow = VehicleGuiWidgets.CreateRow(rightCol);
    var sectionLabel = Widgets.CreateText(
      headerRow,
      ResolveText(ModTranslations.Swivel_SelectedConnection, "Connected Swivel"),
      20,
      VehicleGuiWidgets.HeadingColor);
    sectionLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

    _clearConnectionButton = Widgets.CreateButton(
      headerRow,
      ResolveText(ModTranslations.Swivel_ClearAllConnections, "Clear All"),
      180f,
      ClearSwivelSelection,
      _mechanismConfig.GetNormalizedSwivelTargets().Count > 0,
      centerText: true);
    _focusables.Add(_clearConnectionButton.gameObject);

    if (_mechanismConfig.SelectedAction == MechanismAction.SwivelActivateMode)
    {
      BuildTriggerModeSelector(rightCol);
    }

    _swivelSelectionSummaryText = Widgets.CreateWrappedText(rightCol, BuildSwivelSelectionSummary(), 15, VehicleGuiWidgets.ParagraphColor);

    var searchInput = VehicleGuiListComponent.CreateListControls(
      rightCol,
      _swivelListState,
      "Sort: Distance",
      "Search swivels...",
      RebuildSwivelConnectionRows);
    _focusables.Add(searchInput.gameObject);

    var rowsContainer = new GameObject("SwivelRows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    rowsContainer.transform.SetParent(rightCol, false);
    var rowsLayout = rowsContainer.GetComponent<VerticalLayoutGroup>();
    rowsLayout.spacing = 6f;
    rowsLayout.childControlWidth = true;
    rowsLayout.childControlHeight = true;
    rowsLayout.childForceExpandWidth = true;
    rowsLayout.childForceExpandHeight = false;
    rowsContainer.GetComponent<LayoutElement>().flexibleWidth = 1f;
    _swivelRowsRoot = rowsContainer.transform;

    RebuildSwivelConnectionRows();
  }

  private void BuildTriggerModeSelector(Transform parent)
  {
    Widgets.CreateText(
      parent,
      ResolveText(ModTranslations.Swivel_TriggerModeLabel, "Trigger Mode"),
      16,
      VehicleGuiWidgets.HeadingColor);

    var modeRow = VehicleGuiWidgets.CreateRow(parent);
    AddMechanismTriggerModeButton(modeRow, MechanismSwivelTriggerMode.SyncAll);
    AddMechanismTriggerModeButton(modeRow, MechanismSwivelTriggerMode.ToggleCurrent);
    AddMechanismTriggerModeButton(modeRow, MechanismSwivelTriggerMode.CustomPerSwivel);

    Widgets.CreateWrappedText(
      parent,
      SwivelPanelState.FormatTriggerModeDescription(_mechanismConfig.SwivelTriggerMode),
      14,
      VehicleGuiWidgets.ParagraphColor);
  }

  private void AddMechanismTriggerModeButton(Transform parent, MechanismSwivelTriggerMode mode)
  {
    var active = _mechanismConfig.SwivelTriggerMode == mode;
    var btn = Widgets.CreateSubTabButton(parent, SwivelPanelState.FormatTriggerModeLabel(mode), active, () =>
    {
      _mechanismConfig.SwivelTriggerMode = mode;
      _state.MarkConnectionEdited();
      ShowUnsavedStatus();
      RebuildUnifiedContent();
    });
    _focusables.Add(btn.gameObject);
  }

  private void ClearSwivelSelection()
  {
    _mechanismConfig.SetSwivelTargets(null);
    CurrentSwivel = null;
    _state.MarkConnectionEdited();
    ShowUnsavedStatus();
    RebuildSwivelConnectionRows();
  }

  private string BuildSwivelSelectionSummary()
  {
    return SwivelPanelState.FormatMultiSwivelSelectionSummary(
      _mechanismConfig.GetNormalizedSwivelTargets(),
      _mechanismConfig.SwivelTriggerMode,
      id =>
      {
        for (var i = 0; i < _availableSwivels.Count; i++)
        {
          if (_availableSwivels[i] != null && _availableSwivels[i].SwivelPersistentId == id)
          {
            return _availableSwivels[i].SwivelName;
          }
        }

        return ResolveSwivel(id)?.SwivelName;
      },
      ResolveText(ModTranslations.Swivel_NoConnectionOption, "No Connection"));
  }

  private void RebuildSwivelConnectionRows()
  {
    if (_swivelRowsRoot == null || _mechanismSwitch == null) return;

    var targets = _mechanismConfig.GetNormalizedSwivelTargets();
    var targetModeById = new Dictionary<int, MechanismSwivelTargetMode>(targets.Count);
    for (var i = 0; i < targets.Count; i++)
    {
      targetModeById[targets[i].SwivelId] = targets[i].TargetMode;
    }

    if (_swivelSelectionSummaryText != null)
    {
      _swivelSelectionSummaryText.text = BuildSwivelSelectionSummary();
    }

    if (_clearConnectionButton != null)
    {
      var canClear = targets.Count > 0;
      _clearConnectionButton.interactable = canClear;
      var clearImg = _clearConnectionButton.GetComponent<Image>();
      if (clearImg != null)
      {
        clearImg.color = canClear ? VehicleGuiWidgets.TabInactiveColor : VehicleGuiWidgets.DisabledColor;
      }
    }

    VehicleGuiWidgets.ClearChildren(_swivelRowsRoot);

    var switchPos = _mechanismSwitch.transform.position;
    var options = new List<SwivelConnectionOption>(_availableSwivels.Count);
    var swivelById = new Dictionary<int, SwivelComponent>();

    for (var i = 0; i < _availableSwivels.Count; i++)
    {
      var swivel = _availableSwivels[i];
      if (swivel == null) continue;
      var id = swivel.SwivelPersistentId;
      var distance = Vector3.Distance(switchPos, swivel.transform.position);
      var isConnected = targetModeById.TryGetValue(id, out var targetMode);
      var swivelName = swivel.SwivelName;
      options.Add(new SwivelConnectionOption(
        id,
        distance,
        SwivelPanelState.FormatSwivelRowLabel(id, distance, isConnected, swivelName),
        isConnected,
        swivelName,
        isConnected ? targetMode : MechanismSwivelTargetMode.StartToEnd));
      swivelById[id] = swivel;
    }

    var filtered = SwivelPanelState.FilterAndSortSwivelOptions(options, _swivelListState);
    if (filtered.Count == 0)
    {
      Widgets.CreateWrappedText(
        _swivelRowsRoot,
        options.Count == 0
          ? ResolveText(ModTranslations.NoMechanismNearby, "No swivels found nearby.")
          : "No swivels match your search.",
        15,
        Color.gray);
      return;
    }

    var showPerSwivelMode = _mechanismConfig.SelectedAction == MechanismAction.SwivelActivateMode &&
      _mechanismConfig.SwivelTriggerMode == MechanismSwivelTriggerMode.CustomPerSwivel;

    for (var i = 0; i < filtered.Count; i++)
    {
      var option = filtered[i];
      var rowContainer = new GameObject($"SwivelRow_{option.PersistentId}", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      rowContainer.transform.SetParent(_swivelRowsRoot, false);
      rowContainer.GetComponent<Image>().color = option.IsSelected ? RowSelectedColor : RowOddColor;
      var rowLayout = rowContainer.GetComponent<HorizontalLayoutGroup>();
      rowLayout.padding = new RectOffset(10, 10, 4, 4);
      rowLayout.spacing = 8f;
      rowLayout.childAlignment = TextAnchor.MiddleLeft;
      rowLayout.childControlWidth = true;
      rowLayout.childControlHeight = true;
      rowLayout.childForceExpandWidth = false;
      rowLayout.childForceExpandHeight = false;
      var rowLe = rowContainer.GetComponent<LayoutElement>();
      rowLe.minHeight = 46f;
      rowLe.preferredHeight = 46f;
      rowLe.flexibleWidth = 1f;

      var label = Widgets.CreateText(
        rowContainer.transform,
        option.DisplayLabel,
        16,
        option.IsSelected ? UnsavedAccentColor : Color.white);
      label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

      var capturedId = option.PersistentId;
      if (showPerSwivelMode && option.IsSelected)
      {
        var modeButton = Widgets.CreateButton(
          rowContainer.transform,
          SwivelPanelState.FormatTargetModeLabel(option.TargetMode),
          135f,
          () =>
          {
            CycleSwivelTargetMode(capturedId);
          },
          true,
          centerText: true);
        modeButton.gameObject.name = $"TargetModeButton_{capturedId}";
        modeButton.GetComponent<Image>().color = VehicleGuiWidgets.TabInactiveColor;
        _focusables.Add(modeButton.gameObject);
      }

      var connectLabel = option.IsSelected
        ? ResolveText(ModTranslations.Swivel_ConnectedButton, "Connected")
        : ResolveText(ModTranslations.Swivel_ConnectButton, "Connect");
      var selectButton = Widgets.CreateButton(
        rowContainer.transform,
        connectLabel,
        125f,
        () =>
        {
          if (!swivelById.TryGetValue(capturedId, out var chosen)) return;
          ToggleSwivelConnection(chosen);
        },
        true,
        centerText: true);
      selectButton.GetComponent<Image>().color = option.IsSelected
        ? VehicleGuiWidgets.TabActiveColor
        : VehicleGuiWidgets.TabInactiveColor;
      _focusables.Add(selectButton.gameObject);
    }
  }

  private void ToggleSwivelConnection(SwivelComponent swivel)
  {
    var id = swivel.SwivelPersistentId;
    var updated = _mechanismConfig.GetNormalizedSwivelTargets();
    var existingIndex = -1;
    for (var i = 0; i < updated.Count; i++)
    {
      if (updated[i].SwivelId == id)
      {
        existingIndex = i;
        break;
      }
    }

    if (existingIndex >= 0)
    {
      updated.RemoveAt(existingIndex);
      if (CurrentSwivel != null && CurrentSwivel.SwivelPersistentId == id)
      {
        CurrentSwivel = updated.Count > 0 ? ResolveSwivel(updated[0].SwivelId) : null;
      }
    }
    else
    {
      updated.Add(new MechanismSwivelTargetEntry(id, MechanismSwivelTargetMode.StartToEnd));
      CurrentSwivel = swivel;
    }

    _mechanismConfig.SwivelTargets = updated;
    _mechanismConfig.TargetSwivelId = updated.Count > 0 ? updated[0].SwivelId : 0;
    _mechanismConfig.TargetSwivel = _mechanismConfig.TargetSwivelId != 0
      ? ResolveSwivel(_mechanismConfig.TargetSwivelId) ?? CurrentSwivel
      : null;

    LoadCurrentSwivelConfig();
    _state.MarkConnectionEdited();
    ShowUnsavedStatus();
    RebuildSwivelConnectionRows();
  }

  private void CycleSwivelTargetMode(int swivelId)
  {
    var updated = _mechanismConfig.GetNormalizedSwivelTargets();
    var changed = false;
    for (var i = 0; i < updated.Count; i++)
    {
      if (updated[i].SwivelId == swivelId)
      {
        updated[i] = new MechanismSwivelTargetEntry(
          swivelId,
          SwivelPanelState.CycleTargetMode(updated[i].TargetMode));
        changed = true;
        break;
      }
    }

    if (!changed) return;
    _mechanismConfig.SwivelTargets = updated;
    _state.MarkConnectionEdited();
    ShowUnsavedStatus();
    RebuildSwivelConnectionRows();
  }

  private void BuildConfigTab()
  {
    if (_contentRoot == null) return;
    var unavailable = SwivelPanelState.GetConfigUnavailableReason(
      _mechanismSwitch != null,
      _mechanismConfig.TargetSwivelId,
      CurrentSwivel != null);
    if (unavailable != SwivelConfigUnavailableReason.None)
    {
      CreateInfoCard(_contentRoot, GetUnavailableMessage(unavailable));
      return;
    }

    if (_mechanismSwitch != null && _mechanismConfig.GetNormalizedSwivelTargets().Count > 1)
    {
      BuildEditingSwivelSelectorCard(_contentRoot);
    }

    var modeCard = VehicleGuiWidgets.CreateColumnCard(_contentRoot, "SwivelModeCard");

    var nameRow = VehicleGuiWidgets.CreateRow(modeCard);
    var nameLabel = Widgets.CreateText(
      nameRow,
      ResolveText(ModTranslations.Swivel_CustomName, "Swivel Name"),
      16,
      Color.white);
    var nameLabelLe = nameLabel.gameObject.AddComponent<LayoutElement>();
    nameLabelLe.minWidth = 180f;
    nameLabelLe.preferredWidth = 220f;
    nameLabelLe.flexibleWidth = 0f;

    var nameInput = VehicleGuiListComponent.CreateSearchInput(
      nameRow,
      _currentPanelConfig.SwivelName,
      value =>
      {
        _currentPanelConfig.SwivelName = SwivelPoseCore.NormalizeSwivelName(value);
        _state.MarkConfigEdited();
        ShowUnsavedStatus();
      },
      ResolveText(ModTranslations.Swivel_CustomNamePlaceholder, "Enter swivel name..."));
    nameInput.gameObject.name = "SwivelNameInput";
    nameInput.characterLimit = SwivelPoseCore.MaxSwivelNameLength;
    _focusables.Add(nameInput.gameObject);

    Widgets.CreateText(modeCard, ResolveText(ModTranslations.Swivel_Mode, "Swivel Mode"), 20, VehicleGuiWidgets.HeadingColor);

    var modeRow = VehicleGuiWidgets.CreateRow(modeCard);
    var modeRowLe = modeRow.GetComponent<LayoutElement>();
    if (modeRowLe != null)
    {
      modeRowLe.minHeight = 54f;
      modeRowLe.preferredHeight = 54f;
    }

    var modes = EnumDisplay.GetSwivelModeNames();
    for (var i = 0; i < modes.Length; i++)
    {
      var mode = (SwivelMode)i;
      var active = _currentPanelConfig.Mode == mode;
      var modeBtn = Widgets.CreateSubTabButton(modeRow, modes[i], active, () =>
      {
        _currentPanelConfig.Mode = mode;
        _state.MarkConfigEdited();
        ShowUnsavedStatus();
        RebuildUnifiedContent();
      });
      var modeBtnLe = modeBtn.GetComponent<LayoutElement>();
      if (modeBtnLe != null)
      {
        modeBtnLe.minHeight = 50f;
        modeBtnLe.preferredHeight = 50f;
      }

      var modeTxt = modeBtn.GetComponentInChildren<Text>();
      if (modeTxt != null)
      {
        modeTxt.fontSize = 15;
        modeTxt.resizeTextForBestFit = true;
        modeTxt.resizeTextMinSize = 11;
        modeTxt.resizeTextMaxSize = 15;
        modeTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
        modeTxt.verticalOverflow = VerticalWrapMode.Truncate;
        var txtRect = (RectTransform)modeTxt.transform;
        txtRect.offsetMin = new Vector2(6f, 4f);
        txtRect.offsetMax = new Vector2(-6f, -4f);
      }

      _focusables.Add(modeBtn.gameObject);
    }

    var motionStates = EnumDisplay.GetMotionStateNames();
    var motionIndex = Mathf.Clamp((int)_currentPanelConfig.MotionState, 0, motionStates.Length - 1);
    var motionRow = VehicleGuiWidgets.CreateRow(modeCard);
    var motionLabel = Widgets.CreateText(
      motionRow,
      $"{ResolveText(ModTranslations.Swivel_MotionState, "Motion State")}: {motionStates[motionIndex]}",
      16,
      VehicleGuiWidgets.ParagraphColor);
    motionLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

    AddConfigSlider(
      modeCard,
      ResolveText(ModTranslations.Swivel_InterpolationSpeed, "Interpolation Speed"),
      1f,
      100f,
      0.5f,
      string.Empty,
      SwivelInterpolationCore.Normalize(_currentPanelConfig.InterpolationSpeed),
      value =>
      {
        _currentPanelConfig.InterpolationSpeed = SwivelInterpolationCore.Normalize(value);
        _state.MarkConfigEdited();
        ShowUnsavedStatus();
      });

    if (SwivelPanelState.ShowsActivationAndLoopSettings(_currentPanelConfig.Mode))
    {
      BuildActivationTriggerCard();
      BuildLoopSettingsCard();
    }

    if (SwivelPanelState.ShowsStartPoseSettings(_currentPanelConfig.Mode))
    {
      BuildPositionSettingsCard();
      BuildRotationSettingsCard();
    }
  }

  private void BuildActivationTriggerCard()
  {
    if (_contentRoot == null) return;
    var triggerCard = VehicleGuiWidgets.CreateColumnCard(_contentRoot, "ActivationTriggerCard");
    Widgets.CreateText(
      triggerCard,
      ResolveText(ModTranslations.Swivel_ActivationTrigger, "Activation Trigger"),
      20,
      VehicleGuiWidgets.HeadingColor);

    var triggerRow = VehicleGuiWidgets.CreateRow(triggerCard);
    AddTriggerModeButton(
      triggerRow,
      ResolveText(ModTranslations.Swivel_TriggerManual, "Manual"),
      SwivelActivationTrigger.Manual);
    AddTriggerModeButton(
      triggerRow,
      ResolveText(ModTranslations.Swivel_TriggerVehicleStation, "Vehicle Station"),
      SwivelActivationTrigger.VehicleStationDock);

    if (_currentPanelConfig.ActivationTrigger == SwivelActivationTrigger.VehicleStationDock)
    {
      Widgets.CreateText(
        triggerCard,
        ResolveText(ModTranslations.Swivel_StationDockCondition, "Dock Condition"),
        16,
        Color.white);

      var dockRow = VehicleGuiWidgets.CreateRow(triggerCard);
      AddStationDockStateButton(
        dockRow,
        ResolveText(ModTranslations.Swivel_StationDockedAtTarget, "Docked = Target (Exit = Start)"),
        SwivelStationDockedState.AtTarget);
      AddStationDockStateButton(
        dockRow,
        ResolveText(ModTranslations.Swivel_StationDockedAtStart, "Docked = Start (Exit = Target)"),
        SwivelStationDockedState.AtStart);

      Widgets.CreateWrappedText(
        triggerCard,
        SwivelPanelState.FormatStationTriggerDescription(
          _currentPanelConfig.StationDockedState,
          _currentPanelConfig.LoopMode),
        14,
        VehicleGuiWidgets.ParagraphColor);
    }
  }

  private void AddTriggerModeButton(Transform parent, string label, SwivelActivationTrigger trigger)
  {
    var active = _currentPanelConfig.ActivationTrigger == trigger;
    var btn = Widgets.CreateSubTabButton(parent, label, active, () =>
    {
      _currentPanelConfig.ActivationTrigger = trigger;
      _state.MarkConfigEdited();
      ShowUnsavedStatus();
      RebuildUnifiedContent();
    });
    _focusables.Add(btn.gameObject);
  }

  private void AddStationDockStateButton(Transform parent, string label, SwivelStationDockedState dockedState)
  {
    var active = _currentPanelConfig.StationDockedState == dockedState;
    var btn = Widgets.CreateSubTabButton(parent, label, active, () =>
    {
      _currentPanelConfig.StationDockedState = dockedState;
      _state.MarkConfigEdited();
      ShowUnsavedStatus();
      RebuildUnifiedContent();
    });
    _focusables.Add(btn.gameObject);
  }

  private void BuildLoopSettingsCard()
  {
    if (_contentRoot == null) return;
    var loopCard = VehicleGuiWidgets.CreateColumnCard(_contentRoot, "LoopSettingsCard");
    Widgets.CreateText(
      loopCard,
      ResolveText(ModTranslations.Swivel_LoopSettings, "Loop Settings"),
      20,
      VehicleGuiWidgets.HeadingColor);

    var loopModeRow = VehicleGuiWidgets.CreateRow(loopCard);
    AddLoopModeButton(
      loopModeRow,
      ResolveText(ModTranslations.Swivel_LoopModeOff, "Off"),
      SwivelLoopMode.None);
    AddLoopModeButton(
      loopModeRow,
      ResolveText(ModTranslations.Swivel_LoopModeInfinite, "Infinite"),
      SwivelLoopMode.Infinite);
    AddLoopModeButton(
      loopModeRow,
      ResolveText(ModTranslations.Swivel_LoopModeMaxLoops, "Max Loops"),
      SwivelLoopMode.MaxLoops);

    if (_currentPanelConfig.LoopMode == SwivelLoopMode.MaxLoops)
    {
      AddConfigSlider(
        loopCard,
        ResolveText(ModTranslations.Swivel_MaxLoops, "Max Loops"),
        SwivelLoopCore.MinMaxLoops,
        SwivelLoopCore.MaxMaxLoops,
        1f,
        string.Empty,
        SwivelLoopCore.NormalizeMaxLoops(_currentPanelConfig.MaxLoops),
        value =>
        {
          _currentPanelConfig.MaxLoops = SwivelLoopCore.NormalizeMaxLoops(Mathf.RoundToInt(value));
          _state.MarkConfigEdited();
          ShowUnsavedStatus();
        });
    }

    if (_currentPanelConfig.LoopMode != SwivelLoopMode.None)
    {
      var delayModeRow = VehicleGuiWidgets.CreateRow(loopCard);
      var delayLabel = Widgets.CreateText(
        delayModeRow,
        ResolveText(ModTranslations.Swivel_LoopDelayMode, "Loop Turnaround"),
        16,
        Color.white);
      var delayLabelLe = delayLabel.gameObject.AddComponent<LayoutElement>();
      delayLabelLe.minWidth = 180f;
      delayLabelLe.preferredWidth = 220f;
      delayLabelLe.flexibleWidth = 0f;

      AddLoopDelayModeButton(
        delayModeRow,
        ResolveText(ModTranslations.Swivel_LoopDelayInstant, "Instant"),
        SwivelLoopDelayMode.Instant);
      AddLoopDelayModeButton(
        delayModeRow,
        ResolveText(ModTranslations.Swivel_LoopDelayDelayed, "Delayed"),
        SwivelLoopDelayMode.Delayed);

      if (_currentPanelConfig.LoopDelayMode == SwivelLoopDelayMode.Delayed)
      {
        AddConfigSlider(
          loopCard,
          ResolveText(ModTranslations.Swivel_LoopDelaySeconds, "Loop Delay"),
          0.5f,
          SwivelLoopCore.MaxDelaySeconds,
          0.5f,
          "s",
          SwivelLoopCore.NormalizeDelaySeconds(_currentPanelConfig.LoopDelaySeconds),
          value =>
          {
            _currentPanelConfig.LoopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(value);
            _state.MarkConfigEdited();
            ShowUnsavedStatus();
          });
      }
    }
  }

  private void AddLoopModeButton(Transform parent, string label, SwivelLoopMode mode)
  {
    var active = _currentPanelConfig.LoopMode == mode;
    var btn = Widgets.CreateSubTabButton(parent, label, active, () =>
    {
      _currentPanelConfig.LoopMode = mode;
      _state.MarkConfigEdited();
      ShowUnsavedStatus();
      RebuildUnifiedContent();
    });
    _focusables.Add(btn.gameObject);
  }

  private void AddLoopDelayModeButton(Transform parent, string label, SwivelLoopDelayMode delayMode)
  {
    var active = _currentPanelConfig.LoopDelayMode == delayMode;
    var btn = Widgets.CreateSubTabButton(parent, label, active, () =>
    {
      _currentPanelConfig.LoopDelayMode = delayMode;
      _state.MarkConfigEdited();
      ShowUnsavedStatus();
      RebuildUnifiedContent();
    });
    _focusables.Add(btn.gameObject);
  }

  private void BuildPositionSettingsCard()
  {
    if (_contentRoot == null) return;
    var positionCard = VehicleGuiWidgets.CreateColumnCard(_contentRoot, "PositionSettingsCard");

    var isExpanded = _state.IsPositionSettingsExpanded;
    var headerRow = VehicleGuiWidgets.CreateRow(positionCard);
    var heading = Widgets.CreateText(
      headerRow,
      ResolveText(ModTranslations.Swivel_PositionSettings, "Position Settings"),
      20,
      VehicleGuiWidgets.HeadingColor);
    heading.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

    if (isExpanded)
    {
      var resetStartPosBtn = Widgets.CreateButton(
        headerRow,
        ResolveText(ModTranslations.Swivel_ResetStartPosition, "Reset Start Pos"),
        180f,
        () =>
        {
          _currentPanelConfig.StartPosition = Vector3.zero;
          _state.MarkConfigEdited();
          ShowUnsavedStatus();
          RebuildUnifiedContent();
        },
        true,
        centerText: true);
      _focusables.Add(resetStartPosBtn.gameObject);
    }

    var toggleBtn = Widgets.CreateButton(
      headerRow,
      isExpanded ? "Hide" : "Show",
      100f,
      () =>
      {
        _state.TogglePositionSettingsExpanded();
        RebuildUnifiedContent();
      },
      true,
      centerText: true);
    toggleBtn.gameObject.name = "TogglePositionSettingsButton";
    _focusables.Add(toggleBtn.gameObject);

    if (!isExpanded) return;

    AddStartPositionSlider(positionCard, ResolveText(ModTranslations.Swivel_StartXPosition, "Start X Position"), 0);
    AddStartPositionSlider(positionCard, ResolveText(ModTranslations.Swivel_StartYPosition, "Start Y Position"), 1);
    AddStartPositionSlider(positionCard, ResolveText(ModTranslations.Swivel_StartZPosition, "Start Z Position"), 2);

    if (SwivelPoseCore.UsesMove(_currentPanelConfig.Mode))
    {
      Widgets.CreateText(
        positionCard,
        ResolveText(ModTranslations.Swivel_MovementSettings, "Movement Settings"),
        18,
        VehicleGuiWidgets.HeadingColor);
      AddOffsetSlider(positionCard, ResolveText(ModTranslations.Swivel_TargetXOffset, "Target X Offset"), 0);
      AddOffsetSlider(positionCard, ResolveText(ModTranslations.Swivel_TargetYOffset, "Target Y Offset"), 1);
      AddOffsetSlider(positionCard, ResolveText(ModTranslations.Swivel_TargetZOffset, "Target Z Offset"), 2);
    }
  }

  private void BuildRotationSettingsCard()
  {
    if (_contentRoot == null) return;
    var rotationCard = VehicleGuiWidgets.CreateColumnCard(_contentRoot, "RotationSettingsCard");

    var isExpanded = _state.IsRotationSettingsExpanded;
    var headerRow = VehicleGuiWidgets.CreateRow(rotationCard);
    var heading = Widgets.CreateText(
      headerRow,
      ResolveText(ModTranslations.Swivel_RotationSettings, "Rotation Settings"),
      20,
      VehicleGuiWidgets.HeadingColor);
    heading.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

    if (isExpanded)
    {
      var resetStartRotBtn = Widgets.CreateButton(
        headerRow,
        ResolveText(ModTranslations.Swivel_ResetStartRotation, "Reset Start Rot"),
        180f,
        () =>
        {
          _currentPanelConfig.StartEuler = Vector3.zero;
          _state.MarkConfigEdited();
          ShowUnsavedStatus();
          RebuildUnifiedContent();
        },
        true,
        centerText: true);
      _focusables.Add(resetStartRotBtn.gameObject);
    }

    var toggleBtn = Widgets.CreateButton(
      headerRow,
      isExpanded ? "Hide" : "Show",
      100f,
      () =>
      {
        _state.ToggleRotationSettingsExpanded();
        RebuildUnifiedContent();
      },
      true,
      centerText: true);
    toggleBtn.gameObject.name = "ToggleRotationSettingsButton";
    _focusables.Add(toggleBtn.gameObject);

    if (!isExpanded) return;

    AddStartRotationSlider(rotationCard, ResolveText(ModTranslations.Swivel_StartXRotation, "Start X Rotation"), 0);
    AddStartRotationSlider(rotationCard, ResolveText(ModTranslations.Swivel_StartYRotation, "Start Y Rotation"), 1);
    AddStartRotationSlider(rotationCard, ResolveText(ModTranslations.Swivel_StartZRotation, "Start Z Rotation"), 2);

    if (SwivelPoseCore.UsesRotate(_currentPanelConfig.Mode))
    {
      BuildHingeAxesRow(rotationCard);
      AddEulerSlider(rotationCard, ResolveText(ModTranslations.Swivel_MaxXAngle, "Max X Angle"), 0);
      AddEulerSlider(rotationCard, ResolveText(ModTranslations.Swivel_MaxYAngle, "Max Y Angle"), 1);
      AddEulerSlider(rotationCard, ResolveText(ModTranslations.Swivel_MaxZAngle, "Max Z Angle"), 2);
    }
    else if (_currentPanelConfig.Mode == SwivelMode.TargetWind)
    {
      AddEulerSlider(rotationCard, ResolveText(ModTranslations.Swivel_MaxYAngle, "Max Y Angle"), 1);
    }
  }

  private void BuildHingeAxesRow(Transform parent)
  {
    var row = VehicleGuiWidgets.CreateRow(parent);
    var label = Widgets.CreateText(row, ResolveText(ModTranslations.Swivel_HingeAxes, "Hinge Axes"), 16, Color.white);
    var labelLe = label.gameObject.AddComponent<LayoutElement>();
    labelLe.minWidth = 180f;
    labelLe.preferredWidth = 220f;
    labelLe.flexibleWidth = 0f;

    AddHingeAxisToggleButton(row, "X", HingeAxis.X);
    AddHingeAxisToggleButton(row, "Y", HingeAxis.Y);
    AddHingeAxisToggleButton(row, "Z", HingeAxis.Z);
  }

  private void AddHingeAxisToggleButton(Transform parent, string axisName, HingeAxis axis)
  {
    var isOn = _currentPanelConfig.HingeAxes.HasFlag(axis);
    var btn = Widgets.CreateButton(
      parent,
      isOn ? $"{axisName}: ON" : $"{axisName}: OFF",
      110f,
      () =>
      {
        _currentPanelConfig.HingeAxes = SwivelPanelState.ToggleHingeAxis(_currentPanelConfig.HingeAxes, axis);
        _state.MarkConfigEdited();
        ShowUnsavedStatus();
        RebuildUnifiedContent();
      },
      true,
      centerText: true);
    btn.GetComponent<Image>().color = isOn ? VehicleGuiWidgets.TabActiveColor : VehicleGuiWidgets.TabInactiveColor;
    _focusables.Add(btn.gameObject);
  }

  private void AddStartPositionSlider(Transform parent, string label, int axis)
  {
    AddConfigSlider(parent, label, MinTargetOffset, MaxTargetOffset, 0.5f, "m", SwivelPanelState.GetAxisValue(_currentPanelConfig.StartPosition, axis), value =>
    {
      _currentPanelConfig.StartPosition = SwivelPanelState.SetAxisValue(_currentPanelConfig.StartPosition, axis, value);
      _state.MarkConfigEdited();
      ShowUnsavedStatus();
    });
  }

  private void AddStartRotationSlider(Transform parent, string label, int axis)
  {
    AddConfigSlider(parent, label, -180f, 180f, 1f, "°", SwivelPanelState.GetAxisValue(_currentPanelConfig.StartEuler, axis), value =>
    {
      _currentPanelConfig.StartEuler = SwivelPanelState.SetAxisValue(_currentPanelConfig.StartEuler, axis, value);
      _state.MarkConfigEdited();
      ShowUnsavedStatus();
    });
  }

  private void AddEulerSlider(Transform parent, string label, int axis)
  {
    AddConfigSlider(parent, label, 0f, 360f, 1f, "°", SwivelPanelState.GetAxisValue(_currentPanelConfig.MaxEuler, axis), value =>
    {
      _currentPanelConfig.MaxEuler = SwivelPanelState.SetAxisValue(_currentPanelConfig.MaxEuler, axis, value);
      _state.MarkConfigEdited();
      ShowUnsavedStatus();
    });
  }

  private void AddOffsetSlider(Transform parent, string label, int axis)
  {
    AddConfigSlider(parent, label, MinTargetOffset, MaxTargetOffset, 0.5f, "m", SwivelPanelState.GetAxisValue(_currentPanelConfig.MovementOffset, axis), value =>
    {
      _currentPanelConfig.MovementOffset = SwivelPanelState.SetAxisValue(_currentPanelConfig.MovementOffset, axis, value);
      _state.MarkConfigEdited();
      ShowUnsavedStatus();
    });
  }

  private void AddConfigSlider(
    Transform parent,
    string label,
    float min,
    float max,
    float step,
    string unitSuffix,
    float initialValue,
    Action<float> onChanged)
  {
    var normalizedInitial = SwivelPanelState.NormalizeSliderValue(initialValue, min, max, step);
    var row = VehicleGuiWidgets.CreateRow(parent);

    var labelText = Widgets.CreateText(row, label, 16, Color.white);
    var labelLe = labelText.gameObject.AddComponent<LayoutElement>();
    labelLe.minWidth = 180f;
    labelLe.preferredWidth = 220f;
    labelLe.flexibleWidth = 0f;

    var sliderGo = new GameObject($"Slider_{label}", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
    sliderGo.transform.SetParent(row, false);
    var sliderLe = sliderGo.GetComponent<LayoutElement>();
    sliderLe.minHeight = 28f;
    sliderLe.preferredHeight = 28f;
    sliderLe.minWidth = 200f;
    sliderLe.flexibleWidth = 1f;

    var bgGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
    bgGo.transform.SetParent(sliderGo.transform, false);
    var bgImg = bgGo.GetComponent<Image>();
    bgImg.color = SliderTrackColor;
    var bgRt = (RectTransform)bgGo.transform;
    bgRt.anchorMin = new Vector2(0f, 0.25f);
    bgRt.anchorMax = new Vector2(1f, 0.75f);
    bgRt.offsetMin = Vector2.zero;
    bgRt.offsetMax = Vector2.zero;

    var fillAreaGo = new GameObject("FillArea", typeof(RectTransform));
    fillAreaGo.transform.SetParent(sliderGo.transform, false);
    var fillAreaRt = (RectTransform)fillAreaGo.transform;
    fillAreaRt.anchorMin = new Vector2(0f, 0.25f);
    fillAreaRt.anchorMax = new Vector2(1f, 0.75f);
    fillAreaRt.offsetMin = Vector2.zero;
    fillAreaRt.offsetMax = Vector2.zero;

    var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
    fillGo.transform.SetParent(fillAreaGo.transform, false);
    fillGo.GetComponent<Image>().color = SliderFillColor;
    var fillRt = (RectTransform)fillGo.transform;
    fillRt.anchorMin = Vector2.zero;
    fillRt.anchorMax = Vector2.one;
    fillRt.offsetMin = Vector2.zero;
    fillRt.offsetMax = Vector2.zero;

    var handleAreaGo = new GameObject("HandleArea", typeof(RectTransform));
    handleAreaGo.transform.SetParent(sliderGo.transform, false);
    var handleAreaRt = (RectTransform)handleAreaGo.transform;
    handleAreaRt.anchorMin = Vector2.zero;
    handleAreaRt.anchorMax = Vector2.one;
    handleAreaRt.offsetMin = new Vector2(8f, 0f);
    handleAreaRt.offsetMax = new Vector2(-8f, 0f);

    var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
    handleGo.transform.SetParent(handleAreaGo.transform, false);
    var handleImg = handleGo.GetComponent<Image>();
    handleImg.color = SliderHandleColor;
    var handleRt = (RectTransform)handleGo.transform;
    handleRt.sizeDelta = new Vector2(18f, 24f);

    var slider = sliderGo.GetComponent<Slider>();
    slider.minValue = min;
    slider.maxValue = max;
    slider.targetGraphic = handleImg;
    slider.fillRect = fillRt;
    slider.handleRect = handleRt;
    slider.SetValueWithoutNotify(normalizedInitial);

    var valueText = Widgets.CreateText(row, FormatSliderValue(normalizedInitial, unitSuffix), 16, VehicleGuiWidgets.HeadingColor);
    valueText.alignment = TextAnchor.MiddleRight;
    var valueLe = valueText.gameObject.AddComponent<LayoutElement>();
    valueLe.minWidth = 72f;
    valueLe.preferredWidth = 72f;
    valueLe.flexibleWidth = 0f;

    void ApplySliderValue(float rawValue)
    {
      var next = SwivelPanelState.NormalizeSliderValue(rawValue, min, max, step);
      slider.SetValueWithoutNotify(next);
      valueText.text = FormatSliderValue(next, unitSuffix);
      onChanged(next);
    }

    slider.onValueChanged.AddListener(ApplySliderValue);

    var decBtn = Widgets.CreateButton(row, "-", 44f, () => ApplySliderValue(slider.value - step), true, centerText: true);
    var incBtn = Widgets.CreateButton(row, "+", 44f, () => ApplySliderValue(slider.value + step), true, centerText: true);

    _focusables.Add(sliderGo);
    _focusables.Add(decBtn.gameObject);
    _focusables.Add(incBtn.gameObject);
  }

  private static string FormatSliderValue(float value, string unitSuffix)
  {
    return $"{value.ToString("0.#", CultureInfo.InvariantCulture)}{unitSuffix}";
  }

  private void SaveConnection()
  {
    if (_mechanismSwitch == null || !CheckMechanismValid(_mechanismSwitch))
    {
      SetStatus(SwivelPanelState.FormatErrorStatus(
        ModTranslations.Swivel_ErrorPrefix,
        ResolveText(ModTranslations.Swivel_ErrorNoValidMechanism, "No valid mechanism switch is available.")), true);
      return;
    }

    var config = new MechanismSwitchCustomConfig
    {
      SelectedAction = _mechanismConfig.SelectedAction,
      SwivelTriggerMode = MechanismSwivelTriggerCore.NormalizeTriggerMode(_mechanismConfig.SwivelTriggerMode),
      SwivelTargets = _mechanismConfig.GetNormalizedSwivelTargets(),
      SwivelSyncPhaseAtTarget = _mechanismConfig.SwivelSyncPhaseAtTarget,
      DockRole = _mechanismConfig.DockRole,
      TargetStationId = _mechanismConfig.TargetStationId ?? string.Empty
    };
    config.TargetSwivelId = config.SwivelTargets.Count > 0 ? config.SwivelTargets[0].SwivelId : 0;
    config.TargetSwivel = config.TargetSwivelId != 0
      ? ResolveSwivel(config.TargetSwivelId) ?? CurrentSwivel
      : null;

    CommitConnection(_mechanismSwitch, config);
    _mechanismSwitch.SelectedAction = config.SelectedAction;
    _mechanismSwitch.SwivelTriggerMode = config.SwivelTriggerMode;
    _mechanismSwitch.SwivelTargets = config.SwivelTargets;
    _mechanismSwitch.SwivelSyncPhaseAtTarget = config.SwivelSyncPhaseAtTarget;
    _mechanismSwitch.TargetSwivelId = config.TargetSwivelId;
    _mechanismSwitch.TargetSwivel = config.TargetSwivel;
    _mechanismSwitch.DockRole = config.DockRole;
    _mechanismSwitch.TargetStationId = config.TargetStationId;
    _state.MarkConnectionSaved();

#if DEBUG
    var savedMsg = SwivelPanelState.FormatConnectionSavedStatus(
      config.SelectedAction,
      config.SwivelTargets.Count,
      config.SwivelTriggerMode,
      config.TargetSwivelId,
      isDebugBuild: true,
      savedLabel: ModTranslations.Swivel_Saved);
#else
    var savedMsg = SwivelPanelState.FormatConnectionSavedStatus(
      config.SelectedAction,
      config.SwivelTargets.Count,
      config.SwivelTriggerMode,
      config.TargetSwivelId,
      isDebugBuild: false,
      savedLabel: ModTranslations.Swivel_Saved);
#endif
    SetStatus(savedMsg, false);
  }

  private void SaveUnifiedConfig()
  {
    if (CurrentSwivel == null || !CheckSwivelValid(CurrentSwivel))
    {
      SetStatus(SwivelPanelState.FormatErrorStatus(
        ModTranslations.Swivel_ErrorPrefix,
        ResolveText(ModTranslations.Swivel_ErrorNoValidSwivel, "No valid connected swivel is available.")), true);
      return;
    }

    var config = new SwivelCustomConfig();
    config.ApplyFrom(_currentPanelConfig);
    config.MotionState = CurrentSwivel.MotionState;
    config.InterpolationSpeed = SwivelInterpolationCore.Normalize(config.InterpolationSpeed);

    CommitSwivelConfig(CurrentSwivel, config);
    CurrentSwivel.SwivelName = config.SwivelName;
    _state.MarkConfigSaved();

#if DEBUG
    var savedMsg = SwivelPanelState.FormatConfigSavedStatus(
      config,
      isDebugBuild: true,
      savedLabel: ModTranslations.Swivel_Saved);
#else
    var savedMsg = SwivelPanelState.FormatConfigSavedStatus(
      config,
      isDebugBuild: false,
      savedLabel: ModTranslations.Swivel_Saved);
#endif
    SetStatus(savedMsg, false);
  }

  private void BuildEditingSwivelSelectorCard(Transform parent)
  {
    var selectorCard = VehicleGuiWidgets.CreateColumnCard(parent, "EditingSwivelCard");
    Widgets.CreateText(
      selectorCard,
      ResolveText(ModTranslations.Swivel_EditingSwivelLabel, "Editing Swivel"),
      18,
      VehicleGuiWidgets.HeadingColor);

    var row = VehicleGuiWidgets.CreateRow(selectorCard);
    var targets = _mechanismConfig.GetNormalizedSwivelTargets();
    for (var i = 0; i < targets.Count; i++)
    {
      var targetId = targets[i].SwivelId;
      var targetSwivel = ResolveSwivel(targetId);
      if (targetSwivel == null) continue;

      var isEditing = CurrentSwivel != null && CurrentSwivel.SwivelPersistentId == targetId;
      var name = SwivelPoseCore.NormalizeSwivelName(targetSwivel.SwivelName);
      var label = string.IsNullOrEmpty(name) ? $"#{targetId}" : $"{name} (#{targetId})";
      var btn = Widgets.CreateSubTabButton(row, label, isEditing, () =>
      {
        CurrentSwivel = targetSwivel;
        LoadCurrentSwivelConfig();
        _state.MarkConfigSaved();
        RebuildUnifiedContent();
      });
      btn.gameObject.name = $"EditSwivelButton_{targetId}";
      _focusables.Add(btn.gameObject);
    }
  }

  private void CreateInfoCard(Transform parent, string message)
  {
    var card = VehicleGuiWidgets.CreateColumnCard(parent, "InfoCard");
    Widgets.CreateWrappedText(
      card,
      message,
      18,
      VehicleGuiWidgets.ErrorColor);
  }

  private void ShowUnsavedStatus()
  {
    var unsavedText = ResolveText(ModTranslations.Swivel_Unsaved, "Unsaved changes");
    _state.SetStatus(unsavedText, isError: false);
    if (_statusText != null)
    {
      _statusText.text = unsavedText;
      _statusText.color = UnsavedAccentColor;
    }
  }

  private void SetStatus(string message, bool isError)
  {
    _state.SetStatus(message, isError);
    RefreshStatusBar();
  }

  private void RefreshStatusBar()
  {
    if (_statusText == null) return;
    if (!string.IsNullOrEmpty(_state.StatusMessage))
    {
      _statusText.text = _state.StatusMessage;
      _statusText.color = _state.StatusIsError
        ? VehicleGuiWidgets.ErrorColor
        : (_state.HasUnsavedConnectionChanges || _state.HasUnsavedConfigChanges)
          ? UnsavedAccentColor
          : VehicleGuiWidgets.SuccessColor;
      return;
    }

    if (_state.HasUnsavedConnectionChanges || _state.HasUnsavedConfigChanges)
    {
      _statusText.text = ResolveText(ModTranslations.Swivel_Unsaved, "Unsaved changes");
      _statusText.color = UnsavedAccentColor;
      return;
    }

    _statusText.text = string.Empty;
    _statusText.color = VehicleGuiWidgets.SuccessColor;
  }

  private void BuildMechanismDockSettings(Transform rightCol)
  {
    Widgets.CreateText(
      rightCol,
      ResolveText(ModTranslations.Switch_DockSettingsHeader, "Vehicle Docking Settings"),
      20,
      VehicleGuiWidgets.HeadingColor);

    Widgets.CreateText(
      rightCol,
      ResolveText(ModTranslations.Switch_DockRoleLabel, "Dock Relationship:"),
      16,
      VehicleGuiWidgets.ParagraphColor);

    var rawTargetId = _mechanismConfig.TargetStationId ?? string.Empty;
    var hasBoundVehicle = rawTargetId.StartsWith("vehicle_", StringComparison.Ordinal);
    var hasBoundStation = !string.IsNullOrWhiteSpace(rawTargetId) && !hasBoundVehicle;
    var roleRow = VehicleGuiWidgets.CreateRow(rightCol);

    var isChildRole = _mechanismConfig.DockRole == VehicleDockRole.Child;
    var childLabel = ResolveText(ModTranslations.Switch_DockRoleChild, "Child (Dock to Parent)");
    var childBtn = Widgets.CreateButton(
      roleRow,
      isChildRole ? $"[SELECTED] {childLabel}" : childLabel,
      0f,
      () =>
      {
        _mechanismConfig.DockRole = VehicleDockRole.Child;
        _state.MarkConnectionEdited();
        ShowUnsavedStatus();
        RebuildUnifiedContent();
      },
      true,
      centerText: true);
    childBtn.GetComponent<Image>().color = isChildRole ? VehicleGuiWidgets.TabActiveColor : VehicleGuiWidgets.TabInactiveColor;
    var childBtnText = childBtn.GetComponentInChildren<Text>(true);
    if (childBtnText != null)
    {
      childBtnText.resizeTextForBestFit = true;
      childBtnText.resizeTextMinSize = 10;
      childBtnText.resizeTextMaxSize = 15;
    }
    _focusables.Add(childBtn.gameObject);

    var isParentRole = _mechanismConfig.DockRole == VehicleDockRole.Parent;
    var parentLabel = "Parent (Pull Vehicle)";
    var parentBtn = Widgets.CreateButton(
      roleRow,
      isParentRole ? $"[SELECTED] {parentLabel}" : parentLabel,
      0f,
      () =>
      {
        _mechanismConfig.DockRole = VehicleDockRole.Parent;
        if (hasBoundStation)
        {
          _mechanismConfig.TargetStationId = string.Empty;
        }
        _state.MarkConnectionEdited();
        ShowUnsavedStatus();
        RebuildUnifiedContent();
      },
      !hasBoundStation,
      centerText: true);
    parentBtn.GetComponent<Image>().color = isParentRole && !hasBoundStation
      ? VehicleGuiWidgets.TabActiveColor
      : VehicleGuiWidgets.TabInactiveColor;
    var parentBtnText = parentBtn.GetComponentInChildren<Text>(true);
    if (parentBtnText != null)
    {
      parentBtnText.resizeTextForBestFit = true;
      parentBtnText.resizeTextMinSize = 10;
      parentBtnText.resizeTextMaxSize = 15;
    }
    _focusables.Add(parentBtn.gameObject);

    if (hasBoundStation)
    {
      Widgets.CreateWrappedText(
        rightCol,
        ResolveText(ModTranslations.Switch_DockRoleStationHint, "Binding a Vehicle Station always treats the station as Parent."),
        14,
        Color.gray);
    }

    var stationHeaderRow = VehicleGuiWidgets.CreateRow(rightCol);
    var stationLabel = Widgets.CreateText(
      stationHeaderRow,
      "Target Station / Vehicle:",
      18,
      VehicleGuiWidgets.HeadingColor);
    stationLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

    var autoBtn = Widgets.CreateButton(
      stationHeaderRow,
      string.IsNullOrWhiteSpace(rawTargetId)
        ? $"[SELECTED] {ResolveText(ModTranslations.Switch_TargetStationAuto, "Auto (Nearest Vehicle / Station)")}"
        : ResolveText(ModTranslations.Switch_TargetStationAuto, "Auto (Nearest Vehicle / Station)"),
      260f,
      () =>
      {
        _mechanismConfig.TargetStationId = string.Empty;
        _state.MarkConnectionEdited();
        ShowUnsavedStatus();
        RebuildUnifiedContent();
      },
      true,
      centerText: true);
    autoBtn.GetComponent<Image>().color = string.IsNullOrWhiteSpace(rawTargetId)
      ? VehicleGuiWidgets.TabActiveColor
      : VehicleGuiWidgets.TabInactiveColor;
    _focusables.Add(autoBtn.gameObject);

    string currentTargetSummary;
    if (string.IsNullOrWhiteSpace(rawTargetId))
    {
      currentTargetSummary = ResolveText(ModTranslations.Switch_TargetStationAuto, "Auto (Nearest Vehicle / Station)");
    }
    else if (hasBoundVehicle)
    {
      var boundName = rawTargetId;
      if (int.TryParse(rawTargetId.Substring("vehicle_".Length), out var boundVehicleId))
      {
        var boundVehicle = VehicleManager.GetVehicle(boundVehicleId);
        boundName = boundVehicle != null ? VehicleDockController.GetVehicleDisplayName(boundVehicle) : $"Vehicle #{boundVehicleId}";
      }
      currentTargetSummary = $"Bound Vehicle: {boundName}";
    }
    else
    {
      currentTargetSummary = $"Bound Station: {rawTargetId}";
    }
    _dockStationSelectionSummaryText = Widgets.CreateWrappedText(rightCol, currentTargetSummary, 15, VehicleGuiWidgets.ParagraphColor);

    var searchInput = VehicleGuiListComponent.CreateListControls(
      rightCol,
      _dockStationListState,
      ResolveText(ModTranslations.DockUI_SortDistance, "Sort: Distance"),
      "Search stations or vehicles...",
      RebuildMechanismDockStationRows);
    _focusables.Add(searchInput.gameObject);

    var rowsContainer = new GameObject("DockStationRows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    rowsContainer.transform.SetParent(rightCol, false);
    var rowsLayout = rowsContainer.GetComponent<VerticalLayoutGroup>();
    rowsLayout.spacing = 6f;
    rowsLayout.childControlWidth = true;
    rowsLayout.childControlHeight = true;
    rowsLayout.childForceExpandWidth = true;
    rowsLayout.childForceExpandHeight = false;
    rowsContainer.GetComponent<LayoutElement>().flexibleWidth = 1f;
    _dockStationRowsRoot = rowsContainer.transform;

    RebuildMechanismDockStationRows();
  }

  private void RebuildMechanismDockStationRows()
  {
    if (_dockStationRowsRoot == null || _mechanismSwitch == null) return;
    VehicleGuiWidgets.ClearChildren(_dockStationRowsRoot);

    var switchPos = _mechanismSwitch.transform.position;
    var ownPieces = _mechanismSwitch.GetComponentInParent<VehiclePiecesController>();
    var ownVehicle = ownPieces != null ? ownPieces.Manager : null;
    var requireClamp = DockingConfig.IsDockClampRequiredOnVehicle;
    var selectedTargetId = _mechanismConfig.TargetStationId ?? string.Empty;
    var candidates = new List<StationDockCandidate>();

    foreach (var kvp in VehicleStationComponent.ActiveById)
    {
      var station = kvp.Value;
      if (station == null) continue;
      var dist = Vector3.Distance(switchPos, station.transform.position);
      var isBound = string.Equals(station.StationId, selectedTargetId, StringComparison.Ordinal);
      candidates.Add(new StationDockCandidate
      {
        TargetKind = StationDockTargetKind.Station,
        TargetId = station.StationId,
        DisplayName = string.IsNullOrWhiteSpace(station.StationName) ? station.StationId : station.StationName,
        VariantLabel = "Station",
        WorldPosition = station.transform.position,
        DistanceMeters = dist,
        IsInRange = dist <= DockingConfig.DockRangeMeters,
        IsDockedHere = isBound,
        HasDockClamp = true,
        StatusBadge = isBound ? "Bound" : "Station"
      });
    }

    foreach (var kvp in VehicleManager.VehicleInstances)
    {
      var other = kvp.Value;
      if (other == null) continue;
      if (ownVehicle != null && ReferenceEquals(other, ownVehicle)) continue;

      var otherPos = other.MovementController != null && other.MovementController.m_body != null
        ? other.MovementController.m_body.position
        : other.transform.position;
      var dist = Vector3.Distance(switchPos, otherPos);
      var targetId = other.PersistentZdoId != 0 ? $"vehicle_{other.PersistentZdoId}" : string.Empty;
      if (string.IsNullOrEmpty(targetId)) continue;

      var clampCount = other.PiecesController != null
        ? other.PiecesController.GetDockClampPoses().Count
        : 0;
      var hasClamp = clampCount > 0;
      var isBound = string.Equals(targetId, selectedTargetId, StringComparison.Ordinal);
      candidates.Add(new StationDockCandidate
      {
        TargetKind = StationDockTargetKind.Vehicle,
        TargetId = targetId,
        VehiclePersistentId = other.PersistentZdoId,
        DisplayName = VehicleDockController.GetVehicleDisplayName(other),
        VariantLabel = VehicleDockController.GetVariantLabel(other),
        WorldPosition = otherPos,
        DistanceMeters = dist,
        IsInRange = dist <= DockingConfig.DockRangeMeters,
        IsDockedHere = isBound,
        IsRailVehicle = other.IsRailVehicle,
        HasDockClamp = hasClamp,
        ClampCount = clampCount,
        StatusBadge = isBound ? "Bound" : (requireClamp && !hasClamp ? "Needs Clamp" : VehicleDockController.GetVariantLabel(other))
      });
    }

    var filtered = StationDockListCore.FilterAndSort(candidates, _dockStationListState, StationDockSortField.Distance);
    if (filtered.Count == 0)
    {
      Widgets.CreateWrappedText(_dockStationRowsRoot, "No Vehicle Stations or Vehicles found.", 15, Color.gray);
      return;
    }

    for (var i = 0; i < filtered.Count; i++)
    {
      var candidate = filtered[i];
      var isVehicle = candidate.TargetKind == StationDockTargetKind.Vehicle;
      var isSelected = string.Equals(candidate.TargetId, selectedTargetId, StringComparison.Ordinal);
      var needsClamp = isVehicle && requireClamp && !candidate.HasDockClamp;
      var row = VehicleGuiListComponent.CreateHorizontalRow(_dockStationRowsRoot, 46f);
      row.gameObject.name = isVehicle
        ? $"SwitchDockVehicleRow_{candidate.TargetId}"
        : $"SwitchDockStationRow_{candidate.TargetId}";

      var distText = $"{Mathf.RoundToInt(Mathf.Max(0f, candidate.DistanceMeters))}m";
      var typeTag = isVehicle ? $" [{candidate.VariantLabel}]" : string.Empty;
      var clampTag = needsClamp ? " - Needs Clamp" : string.Empty;
      var labelText = isSelected
        ? $"[SELECTED] {candidate.DisplayName}{typeTag} ({distText})"
        : $"{candidate.DisplayName}{typeTag} ({distText}){clampTag}";
      var labelColor = isSelected
        ? VehicleGuiWidgets.SuccessColor
        : (needsClamp ? Color.gray : Color.white);
      var label = Widgets.CreateText(row, labelText, 16, labelColor);
      label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

      VehicleGuiListComponent.AddActionSpacer(row);

      var targetId = candidate.TargetId;
      var buttonLabel = isSelected
        ? "Selected"
        : (needsClamp ? "Needs Clamp" : (isVehicle ? "Bind Vehicle" : "Bind Station"));
      var selectBtn = Widgets.CreateButton(
        row,
        buttonLabel,
        140f,
        () =>
        {
          _mechanismConfig.TargetStationId = targetId;
          if (!isVehicle)
          {
            _mechanismConfig.DockRole = VehicleDockRole.Child;
          }
          _state.MarkConnectionEdited();
          ShowUnsavedStatus();
          RebuildUnifiedContent();
        },
        !isSelected && !needsClamp,
        centerText: true);
      _focusables.Add(selectBtn.gameObject);
    }
  }

  private static MechanismAction[] GetOrderedMechanismActions()
  {
    return
    [
      MechanismAction.None,
      MechanismAction.VehicleDock,
      MechanismAction.SwivelActivateMode,
      MechanismAction.FireCannonGroup,
      MechanismAction.CommandsHud,
      MechanismAction.CreativeMode,
      MechanismAction.ColliderEditMode
    ];
  }

  private static string[] GetMechanismActionNames()
  {
    return
    [
      ResolveText(ModTranslations.Swivel_ActionCommandsHud, "Open Vehicle GUI"),
      ResolveText(ModTranslations.Swivel_ActionCreativeMode, "Creative Mode"),
      ResolveText(ModTranslations.Swivel_ActionColliderEdit, "Collider Edit"),
      ResolveText(ModTranslations.Swivel_ActionSwivelEdit, "Edit Swivel"),
      ResolveText(ModTranslations.Swivel_ActionSwivelActivate, "Activate Swivel"),
      ResolveText(ModTranslations.Swivel_ActionNone, "None"),
      ResolveText(ModTranslations.Swivel_ActionVehicleDock, "Vehicle Dock"),
      ResolveText(ModTranslations.Swivel_ActionFireCannons, "Fire Cannons")
    ];
  }

  private static string GetUnavailableMessage(SwivelConfigUnavailableReason reason)
  {
    return reason switch
    {
      SwivelConfigUnavailableReason.NoSwivelSelected =>
        ResolveText(ModTranslations.Swivel_ConfigNoConnection, "No swivel is connected to this mechanism."),
      SwivelConfigUnavailableReason.SwivelUnavailable =>
        ResolveText(ModTranslations.Swivel_ConfigConnectionUnavailable, "The connected swivel is unavailable. Reconnect it from the Connection tab."),
      _ =>
        ResolveText(ModTranslations.Swivel_ConfigNoMechanism, "No valid swivel is available to configure.")
    };
  }

  private static string ResolveText(string? localized, string fallback)
  {
    return string.IsNullOrWhiteSpace(localized) ? fallback : localized!;
  }

  private bool CheckGamepadActive()
  {
    return IsGamepadActiveProvider != null
      ? IsGamepadActiveProvider()
      : ZInput.instance != null && ZInput.IsGamepadActive();
  }

  private bool CheckJoyButtonDown(string buttonName)
  {
    return GetJoyButtonDownProvider != null
      ? GetJoyButtonDownProvider(buttonName)
      : ZInput.instance != null && ZInput.GetButtonDown(buttonName);
  }

  private bool CheckConsoleVisible()
  {
    return IsConsoleVisibleProvider != null
      ? IsConsoleVisibleProvider()
      : Console.instance != null && Console.IsVisible();
  }

  private bool CheckKeyDown(KeyCode keyCode)
  {
    return GetKeyDownProvider != null
      ? GetKeyDownProvider(keyCode)
      : Input.GetKeyDown(keyCode);
  }

  private void ApplyBlockInput(bool blocked)
  {
    if (BlockInputProvider != null)
    {
      BlockInputProvider(blocked);
      return;
    }

    if (GUIManager.Instance != null)
    {
      GUIManager.BlockInput(blocked);
    }
  }

  private SwivelComponent? ResolveSwivel(int swivelId)
  {
    if (SwivelResolverProvider != null)
    {
      return SwivelResolverProvider(swivelId);
    }

    return swivelId != 0 ? MechanismSwitchCustomConfig.ResolveSwivel(swivelId) as SwivelComponent : null;
  }

  private List<SwivelComponent> GetNearbySwivels(MechanismSwitch mechanismSwitch)
  {
    if (NearbySwivelsProvider != null)
    {
      return NearbySwivelsProvider(mechanismSwitch);
    }

    var raw = mechanismSwitch.GetNearestSwivels();
    var result = new List<SwivelComponent>(raw.Count);
    for (var i = 0; i < raw.Count; i++)
    {
      if (raw[i] is SwivelComponent swivel)
      {
        result.Add(swivel);
      }
    }

    return result;
  }

  private bool CheckMechanismValid(MechanismSwitch mechanismSwitch)
  {
    return IsMechanismValidProvider != null
      ? IsMechanismValidProvider(mechanismSwitch)
      : mechanismSwitch.IsNetViewValid();
  }

  private bool CheckSwivelValid(SwivelComponent swivel)
  {
    return IsSwivelValidProvider != null
      ? IsSwivelValidProvider(swivel)
      : swivel is SwivelComponentBridge bridge && bridge.IsNetViewValid();
  }

  private void CommitConnection(MechanismSwitch mechanismSwitch, MechanismSwitchCustomConfig config)
  {
    if (CommitConnectionProvider != null)
    {
      CommitConnectionProvider(mechanismSwitch, config);
      return;
    }

    mechanismSwitch.prefabConfigSync.Request_CommitConfigChange(config);
  }

  private void CommitSwivelConfig(SwivelComponent swivel, SwivelCustomConfig config)
  {
    if (CommitSwivelConfigProvider != null)
    {
      CommitSwivelConfigProvider(swivel, config);
      return;
    }

    if (swivel is SwivelComponentBridge bridge)
    {
      bridge.prefabConfigSync.Request_CommitConfigChange(config);
    }
  }
}
