using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using BepInEx;
using Jotunn.Configs;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.UI;

/// <summary>
/// Controller- and mouse-friendly uGUI Rail Network panel (built on Jötunn's
/// GUIManager.CustomGUIFront). Supports D-pad / stick navigation via Unity's
/// EventSystem, JoyButtonA to activate, and JoyButtonB / ESC to close.
/// </summary>
[ExcludeFromCodeCoverage]
public class RailUIPanel : MonoBehaviour
{
  private enum PanelMode
  {
    Station,
    Car,
    Pole
  }

  private enum StationTab
  {
    Overview = 0,
    Vehicles = 1,
    Schedules = 2,
    Routes = 3,
    RailIds = 4,
    Builder = 5
  }

  private enum CarTab
  {
    Travel = 0,
    Options = 1
  }

  private enum PoleTab
  {
    AssignRailId = 0,
    Info = 1
  }

  private bool _isOpen;
  private int _openedFrame = -1;
  private bool _needsRebuild;
  private int _lastRenderedVersion = -1;
  private PanelMode _mode = PanelMode.Station;
  private StationTab _activeStationTab = StationTab.Overview;
  private CarTab _activeCarTab = CarTab.Travel;
  private PoleTab _activePoleTab = PoleTab.AssignRailId;
  private string _selectedScheduleCarId = string.Empty;
  private string _editingTargetStationId = string.Empty;
  private string _editingLineId = string.Empty;
  private readonly List<string> _editingPoleIds = new();
  private string _editingConditionCarId = string.Empty;
  private int _editingConditionStopIndex = -1;
  private int _editingConditionIndex = -1;
  private RailScheduleCondition? _editingConditionDraft;
  private readonly LogisticsItemPickerWidget.PickerState _conditionItemPicker = new() { Quantity = 10 };
  private string _editingDwellCarId = string.Empty;
  private int _editingDwellStopIndex = -1;
  private string _editingMinDwellInput = string.Empty;
  private string _editingMaxDwellInput = string.Empty;
  private bool _editingRequireLogisticsIdle = true;
  private string _copiedScheduleJson = string.Empty;
  private string _schedulePresetNameInput = string.Empty;
  private bool _showSavedSchedulePresets;
  private string _activeStationId = string.Empty;
  private string _activeCarId = string.Empty;
  private string _activePoleId = string.Empty;
  private string _stationNameInput = string.Empty;
  private string _carNameInput = string.Empty;

  private enum StationDirectionChoice
  {
    BiDirectional = 0,
    Outbound = 1,
    Inbound = 2
  }

  private enum ConnectionBuildMode
  {
    Manual = 0,
    Automatic = 1
  }

  private string _customRailIdInput = string.Empty;
  private StationDirectionChoice _stationDirectionChoice = StationDirectionChoice.BiDirectional;
  private ConnectionBuildMode _connectionBuildMode = ConnectionBuildMode.Manual;
  private bool _showAllRailIds;
  private string _statusMessage = string.Empty;

  private GameObject? _canvasRoot;
  private GameObject? _panelRoot;
  private Transform? _tabBarRoot;
  private ScrollRect? _scrollRect;
  private RectTransform? _contentRect;
  private Transform? _contentRoot;
  private Text? _titleText;
  private Text? _statusText;
  private readonly List<Selectable> _focusables = new();
  private readonly List<LiveEtaBinding> _liveEtaBindings = new();
  private readonly Dictionary<string, string> _selectedSendTargetByCar = new(StringComparer.Ordinal);
  private string _pendingOverrideCarId = string.Empty;
  private string _pendingOverrideDestId = string.Empty;
  private string _pendingOverrideDestName = string.Empty;
  private bool _pendingOverrideIsAuto;
  private float _nextEtaRefreshTime;

  private readonly struct LiveEtaBinding
  {
    public readonly Text Label;
    public readonly string CarId;
    public readonly string? TargetStationId;
    public readonly string Prefix;
    public readonly string Suffix;

    public LiveEtaBinding(Text label, string carId, string? targetStationId, string prefix, string suffix)
    {
      Label = label;
      CarId = carId;
      TargetStationId = targetStationId;
      Prefix = prefix;
      Suffix = suffix;
    }
  }

  private void OnEnable()
  {
    RailUIEvents.OpenStationRequested += OpenForStation;
    RailUIEvents.OpenCarRequested += OpenForCar;
    RailUIEvents.OpenPoleRequested += OpenForPole;
    Controllers.VehicleFabricationController.OnStationStateChanged += HandleFabricationStateChanged;
    var controller = RailNetworkController.Instance;
    if (controller != null) controller.OnNetworkChanged += HandleNetworkChanged;
  }

  private void OnDisable()
  {
    RailUIEvents.OpenStationRequested -= OpenForStation;
    RailUIEvents.OpenCarRequested -= OpenForCar;
    RailUIEvents.OpenPoleRequested -= OpenForPole;
    Controllers.VehicleFabricationController.OnStationStateChanged -= HandleFabricationStateChanged;
    var controller = RailNetworkController.Instance;
    if (controller != null) controller.OnNetworkChanged -= HandleNetworkChanged;
    Close();
  }

  private void HandleFabricationStateChanged(string stationId,
    SharedScripts.Fabrication.StationFabricationSnapshot snapshot)
  {
    if (_isOpen && _mode == PanelMode.Station && _activeStationTab == StationTab.Builder &&
        stationId == _activeStationId) _needsRebuild = true;
  }

  private void HandleNetworkChanged()
  {
    if (_isOpen && !(_mode == PanelMode.Station && _activeStationTab == StationTab.Builder)) _needsRebuild = true;
  }

  public void OpenForStation(string stationId)
  {
    _activeStationId = stationId ?? string.Empty;
    _activeCarId = string.Empty;
    _activePoleId = string.Empty;
    _activeStationTab = StationTab.Overview;
    _editingTargetStationId = string.Empty;
    _editingLineId = string.Empty;
    _editingPoleIds.Clear();
    ClearPendingScheduleOverride();
    ResetScheduleSubEditors();
    _mode = PanelMode.Station;
    SetStatus(string.Empty);

    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.Graph.TryGetStation(_activeStationId, out var st) && st != null)
      _stationNameInput = st.Name;
    else
      _stationNameInput = _activeStationId;

    ShowPanel();
  }

  public void OpenForCar(string carId)
  {
    _activeCarId = carId ?? string.Empty;
    _activeStationId = string.Empty;
    _activePoleId = string.Empty;
    _activeCarTab = CarTab.Travel;
    ResetScheduleSubEditors();
    _mode = PanelMode.Car;
    SetStatus(string.Empty);

    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.TryGetCar(_activeCarId, out var car) && car != null)
      _carNameInput = car.Name;
    else
      _carNameInput = string.Empty;

    ShowPanel();
  }

  public void OpenForPole(string poleId)
  {
    _activePoleId = poleId ?? string.Empty;
    _activeStationId = string.Empty;
    _activeCarId = string.Empty;
    ResetScheduleSubEditors();
    _mode = PanelMode.Pole;
    _statusMessage = string.Empty;

    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.GuidePoles.TryGetValue(_activePoleId, out var pole))
      _customRailIdInput = pole.AssignedLineId ?? string.Empty;
    else
      _customRailIdInput = string.Empty;

    ShowPanel();
  }

  private void ShowPanel()
  {
    EnsurePanelCreated();
    if (_panelRoot == null) return;

    _isOpen = true;
    _openedFrame = Time.frameCount;
    _panelRoot.SetActive(true);
    GUIManager.BlockInput(true);
    RebuildContent(true);
  }

  public void Close()
  {
    if (!_isOpen) return;
    _isOpen = false;
    _editingTargetStationId = string.Empty;
    _editingLineId = string.Empty;
    _editingPoleIds.Clear();
    ClearPendingScheduleOverride();
    if (_panelRoot != null) _panelRoot.SetActive(false);
    if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    GUIManager.BlockInput(false);
  }

  private void Update()
  {
    if (!_isOpen) return;

    // Ignore Escape on the exact frame the panel was re-opened (e.g. returning from the map overlay)
    if (Time.frameCount == _openedFrame) return;

    // Close via Escape on keyboard or B / Menu on gamepad
    if (Input.GetKeyDown(KeyCode.Escape) ||
        ZInput.GetButtonDown("JoyButtonB") ||
        ZInput.GetButtonDown("JoyMenu"))
    {
      Close();
      return;
    }

    // Keep controller focus alive on a valid selectable inside the panel
    if (ZInput.IsGamepadActive() && EventSystem.current != null && _focusables.Count > 0)
    {
      var current = EventSystem.current.currentSelectedGameObject;
      if (current == null || !current.activeInHierarchy ||
          (_panelRoot != null && !current.transform.IsChildOf(_panelRoot.transform)))
        EventSystem.current.SetSelectedGameObject(_focusables[0].gameObject);
    }

    if (_liveEtaBindings.Count > 0 && Time.unscaledTime >= _nextEtaRefreshTime)
    {
      _nextEtaRefreshTime = Time.unscaledTime + 0.25f;
      RefreshLiveEtaLabels();
    }
  }

  private void RefreshLiveEtaLabels()
  {
    var controller = RailNetworkController.Instance;
    if (controller == null) return;
    var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : DateTime.UtcNow.Ticks;
    var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
    var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
    var graph = controller.Simulation.Graph;

    for (var i = 0; i < _liveEtaBindings.Count; i++)
    {
      var binding = _liveEtaBindings[i];
      if (binding.Label == null) continue;
      if (!controller.Simulation.TryGetCar(binding.CarId, out var car) || car == null) continue;

      if (car.Status != RailCarStatus.Moving)
      {
        _needsRebuild = true;
        continue;
      }

      var remaining = !string.IsNullOrEmpty(binding.TargetStationId)
        ? RailMotionTimeline.ComputeEtaToStationSeconds(car, binding.TargetStationId, graph, nowTicks, speed, dwell)
        : RailMotionTimeline.ComputeRemainingTripSeconds(car, graph, nowTicks, dwell);
      var etaText = RailMotionTimeline.FormatEta(remaining);
      binding.Label.text = $"{binding.Prefix}{etaText}{binding.Suffix}";
    }
  }

  private void LateUpdate()
  {
    if (!_isOpen) return;
    var controller = RailNetworkController.Instance;
    var isBuilderTab = _mode == PanelMode.Station && _activeStationTab == StationTab.Builder;
    var versionChanged = !isBuilderTab && controller != null && controller.NetworkVersion != _lastRenderedVersion;
    if (!_needsRebuild && versionChanged && HasOpenDropdown()) return;

    if (_needsRebuild || versionChanged)
    {
      _needsRebuild = false;
      RebuildContent();
    }
  }

  private bool HasOpenDropdown()
  {
    if (_contentRoot == null) return false;
    var dropdowns = _contentRoot.GetComponentsInChildren<Dropdown>(false);
    for (var i = 0; i < dropdowns.Length; i++)
      if (dropdowns[i] != null && dropdowns[i].transform.Find("Dropdown List") != null)
        return true;

    return false;
  }

  private void EnsurePanelCreated()
  {
    if (_panelRoot != null) return;
    if (GUIManager.Instance == null) return;

    // Dedicated Canvas scaled by screen height (matchWidthOrHeight = 1.0) so
    // ultrawide / 2x2160p (7680x2160) displays scale cleanly at 2x without stretching.
    _canvasRoot = new GameObject("ValheimVehicles_RailUICanvas", typeof(Canvas), typeof(CanvasScaler),
      typeof(GraphicRaycaster));
    DontDestroyOnLoad(_canvasRoot);
    var canvas = _canvasRoot.GetComponent<Canvas>();
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    canvas.sortingOrder = 500;

    var scaler = _canvasRoot.GetComponent<CanvasScaler>();
    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
    scaler.referenceResolution = new Vector2(1920f, 1080f);
    scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
    scaler.matchWidthOrHeight = 1f;

    _panelRoot = GUIManager.Instance.CreateWoodpanel(
      _canvasRoot.transform,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      820f,
      760f,
      true);

    // Dark opaque Valheim woodpanel tint so bright snow/sun never washes out text.
    var panelImage = _panelRoot.GetComponent<Image>();
    if (panelImage != null) panelImage.color = new Color(0.18f, 0.16f, 0.15f, 0.98f);

    var layout = _panelRoot.AddComponent<VerticalLayoutGroup>();
    PanelResizeHandle.Attach((RectTransform)_panelRoot.transform, new Vector2(680f, 520f), new Vector2(1800f, 1040f));
    layout.padding = new RectOffset(24, 24, 20, 20);
    layout.spacing = 10f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;

    _titleText = CreateLabel(_panelRoot.transform, "Eitr Rail Network", 24, TextAnchor.MiddleCenter,
      GUIManager.Instance.ValheimOrange, true);
    var titleLe = _titleText.gameObject.GetComponent<LayoutElement>() ??
                  _titleText.gameObject.AddComponent<LayoutElement>();
    titleLe.minHeight = 30f;
    titleLe.preferredHeight = 32f;
    titleLe.flexibleHeight = 0f;

    // Pinned top tab bar (outside the ScrollView so tabs are always accessible)
    var tabBarGo = new GameObject("TabBar", typeof(RectTransform), typeof(HorizontalLayoutGroup),
      typeof(LayoutElement));
    tabBarGo.transform.SetParent(_panelRoot.transform, false);
    var tabHl = tabBarGo.GetComponent<HorizontalLayoutGroup>();
    tabHl.spacing = 6f;
    tabHl.childAlignment = TextAnchor.MiddleCenter;
    tabHl.childControlWidth = true;
    tabHl.childControlHeight = true;
    tabHl.childForceExpandWidth = true;
    tabHl.childForceExpandHeight = false;
    var tabLe = tabBarGo.GetComponent<LayoutElement>();
    tabLe.minHeight = 38f;
    tabLe.preferredHeight = 40f;
    tabLe.flexibleHeight = 0f;
    _tabBarRoot = tabBarGo.transform;

    // ScrollView container with high-contrast dark charcoal backdrop
    var scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(Image));
    scrollGo.transform.SetParent(_panelRoot.transform, false);
    var scrollLe = scrollGo.AddComponent<LayoutElement>();
    scrollLe.flexibleHeight = 1f;
    scrollLe.minHeight = 160f;
    scrollLe.preferredHeight = 400f;
    scrollGo.GetComponent<Image>().color = new Color(0.06f, 0.06f, 0.08f, 0.94f);

    var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
    viewportGo.transform.SetParent(scrollGo.transform, false);
    var vpRect = viewportGo.GetComponent<RectTransform>();
    vpRect.anchorMin = Vector2.zero;
    vpRect.anchorMax = Vector2.one;
    vpRect.offsetMin = new Vector2(10f, 10f);
    vpRect.offsetMax = new Vector2(-10f, -10f);

    var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup),
      typeof(ContentSizeFitter));
    contentGo.transform.SetParent(viewportGo.transform, false);
    var contentRect = contentGo.GetComponent<RectTransform>();
    contentRect.anchorMin = new Vector2(0f, 1f);
    contentRect.anchorMax = new Vector2(1f, 1f);
    contentRect.pivot = new Vector2(0.5f, 1f);
    contentRect.offsetMin = Vector2.zero;
    contentRect.offsetMax = Vector2.zero;

    var contentLayout = contentGo.GetComponent<VerticalLayoutGroup>();
    contentLayout.spacing = 8f;
    contentLayout.padding = new RectOffset(6, 6, 6, 6);
    contentLayout.childControlWidth = true;
    contentLayout.childControlHeight = true;
    contentLayout.childForceExpandWidth = true;
    contentLayout.childForceExpandHeight = false;

    var fitter = contentGo.GetComponent<ContentSizeFitter>();
    fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

    var scrollRect = scrollGo.GetComponent<ScrollRect>();
    scrollRect.viewport = vpRect;
    scrollRect.content = contentRect;
    scrollRect.horizontal = false;
    scrollRect.vertical = true;
    scrollRect.movementType = ScrollRect.MovementType.Clamped;
    scrollRect.scrollSensitivity = 90f;

    // Draggable vertical scrollbar on the right edge for rapid scrolling through long lists
    var scrollbarGo = new GameObject("VerticalScrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
    scrollbarGo.transform.SetParent(scrollGo.transform, false);
    var sbRect = scrollbarGo.GetComponent<RectTransform>();
    sbRect.anchorMin = new Vector2(1f, 0f);
    sbRect.anchorMax = new Vector2(1f, 1f);
    sbRect.pivot = new Vector2(1f, 0.5f);
    sbRect.sizeDelta = new Vector2(14f, 0f);
    sbRect.anchoredPosition = Vector2.zero;
    scrollbarGo.GetComponent<Image>().color = new Color(0.14f, 0.14f, 0.18f, 0.9f);

    var slidingArea = new GameObject("SlidingArea", typeof(RectTransform));
    slidingArea.transform.SetParent(scrollbarGo.transform, false);
    var slidingRect = slidingArea.GetComponent<RectTransform>();
    slidingRect.anchorMin = Vector2.zero;
    slidingRect.anchorMax = Vector2.one;
    slidingRect.offsetMin = new Vector2(2f, 2f);
    slidingRect.offsetMax = new Vector2(-2f, -2f);

    var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
    handleGo.transform.SetParent(slidingArea.transform, false);
    var handleRect = handleGo.GetComponent<RectTransform>();
    handleRect.anchorMin = Vector2.zero;
    handleRect.anchorMax = Vector2.one;
    handleRect.offsetMin = Vector2.zero;
    handleRect.offsetMax = Vector2.zero;
    var handleImg = handleGo.GetComponent<Image>();
    handleImg.color = new Color(0.75f, 0.58f, 0.28f, 0.9f);

    var scrollbar = scrollbarGo.GetComponent<Scrollbar>();
    scrollbar.handleRect = handleRect;
    scrollbar.targetGraphic = handleImg;
    scrollbar.direction = Scrollbar.Direction.BottomToTop;
    scrollRect.verticalScrollbar = scrollbar;
    scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
    scrollRect.verticalScrollbarSpacing = 4f;

    _scrollRect = scrollRect;
    _contentRect = contentRect;
    _contentRoot = contentGo.transform;

    _statusText = CreateLabel(_panelRoot.transform, string.Empty, 16, TextAnchor.MiddleCenter,
      new Color(1f, 0.85f, 0.35f, 1f));
    var statusLe = _statusText.gameObject.GetComponent<LayoutElement>() ??
                   _statusText.gameObject.AddComponent<LayoutElement>();
    statusLe.minHeight = 22f;
    statusLe.preferredHeight = 24f;
    statusLe.flexibleHeight = 0f;

    var closeBtn = CreateButton(_panelRoot.transform, "Close (ESC / B)", Close);
    var closeLe = closeBtn.gameObject.GetComponent<LayoutElement>();
    if (closeLe != null)
    {
      closeLe.minHeight = 38f;
      closeLe.preferredHeight = 40f;
      closeLe.flexibleHeight = 0f;
    }

    _panelRoot.SetActive(false);
  }

  private void RebuildContent(bool resetScroll = false)
  {
    if (_contentRoot == null) return;

    var savedScrollPos = _scrollRect != null ? _scrollRect.verticalNormalizedPosition : 1f;

    if (_tabBarRoot != null)
      for (var i = _tabBarRoot.childCount - 1; i >= 0; i--)
      {
        var child = _tabBarRoot.GetChild(i);
        child.SetParent(null, false);
        Destroy(child.gameObject);
      }

    for (var i = _contentRoot.childCount - 1; i >= 0; i--)
    {
      var child = _contentRoot.GetChild(i);
      child.SetParent(null, false);
      Destroy(child.gameObject);
    }

    _focusables.Clear();
    _liveEtaBindings.Clear();
    _nextEtaRefreshTime = 0f;

    if (_titleText != null)
      _titleText.text = _mode switch
      {
        PanelMode.Station => "Eitr Rail Station",
        PanelMode.Pole => "Eitr Rail Guide Pole",
        _ => "Rail Vehicle Controller"
      };

    if (_statusText != null) _statusText.text = _statusMessage;

    var controller = RailNetworkController.Instance;
    if (controller == null)
    {
      CreateLabel(_contentRoot, "Rail Network Controller unavailable.", 15);
      return;
    }

    _lastRenderedVersion = controller.NetworkVersion;

    if (_mode == PanelMode.Station)
      BuildStationContent(controller);
    else if (_mode == PanelMode.Pole)
      BuildPoleContent(controller);
    else
      BuildCarControllerContent(controller);

    WireVerticalControllerNavigation();
    if (_contentRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRect);
    if (_panelRoot != null)
    {
      var panelRect = _panelRoot.GetComponent<RectTransform>();
      if (panelRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
    }

    Canvas.ForceUpdateCanvases();
    if (_scrollRect != null) _scrollRect.verticalNormalizedPosition = resetScroll ? 1f : Mathf.Clamp01(savedScrollPos);
    if (_focusables.Count > 0 && EventSystem.current != null)
      EventSystem.current.SetSelectedGameObject(_focusables[0].gameObject);
  }

  private void BuildStationContent(RailNetworkController controller)
  {
    if (_contentRoot == null) return;
    var graph = controller.Simulation.Graph;
    if (!graph.TryGetStation(_activeStationId, out var station) || station == null)
    {
      CreateLabel(_contentRoot, "Station not registered in network yet.", 15);
      return;
    }

    if (_tabBarRoot != null)
    {
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Overview", _activeStationTab == StationTab.Overview,
        () => SwitchStationTab(StationTab.Overview)));
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Vehicles", _activeStationTab == StationTab.Vehicles,
        () => SwitchStationTab(StationTab.Vehicles)));
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Schedules", _activeStationTab == StationTab.Schedules,
        () => SwitchStationTab(StationTab.Schedules)));
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Routes", _activeStationTab == StationTab.Routes,
        () => SwitchStationTab(StationTab.Routes)));
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Rail IDs", _activeStationTab == StationTab.RailIds,
        () => SwitchStationTab(StationTab.RailIds)));
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Builder", _activeStationTab == StationTab.Builder,
        () => SwitchStationTab(StationTab.Builder)));
    }

    if (_activeStationTab == StationTab.Builder)
    {
      RailStationBuilderTabView.Build(
        _contentRoot,
        station.StationId,
        () => _needsRebuild = true,
        msg => SetStatus(msg));
      return;
    }

    if (_activeStationTab == StationTab.Schedules)
    {
      BuildStationSchedulesTab(controller, station);
      return;
    }

    if (_activeStationTab == StationTab.RailIds)
    {
      BuildRailIdTableWidget(controller, station.Position, null, string.Empty);
      return;
    }

    if (_activeStationTab == StationTab.Overview)
    {
      CreateLabel(_contentRoot, $"Station: {station.Name} ({station.StationId})", 15, TextAnchor.MiddleLeft,
        Color.white);
      var connectedPowerNets = controller.GetStationConnectedPowerNetworkIds(station.StationId);
      var powerNetLabel = !string.IsNullOrEmpty(station.PowerNetworkId)
        ? $"Eitr Power Network: {station.PowerNetworkId}"
        : connectedPowerNets.Count > 0
          ? $"Eitr Power Network: {connectedPowerNets[0]} (via Rail Network)"
          : "Eitr Power Network: Not Connected";
      CreateLabel(_contentRoot, powerNetLabel, 14, TextAnchor.MiddleLeft, Color.cyan);

      var nameRow = CreateRow(_contentRoot);
      var nameInput = CreateInputField(nameRow, _stationNameInput, "Station Name", val => _stationNameInput = val);
      RegisterFocusable(nameInput);
      RegisterFocusable(CreateButton(nameRow, "Rename", () =>
      {
        RailSystemRPC.RequestRenameStation(station.StationId, _stationNameInput);
        SetStatus("Station rename requested.");
      }, 110f));

      // Per-station customizable Dock Offset (local X/Y/Z alignment alongside boarding edge)
      CreateLabel(_contentRoot,
        $"Boarding Dock Offset (Local X:{station.DockOffset.x:F1}m, Y:{station.DockOffset.y:F1}m, Z:{station.DockOffset.z:F1}m):",
        14, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
      var dockRow = CreateRow(_contentRoot);
      RegisterFocusable(CreateButton(dockRow, "X-1",
        () => ApplyStationDockOffset(controller, station.StationId, station.DockOffset + new Vector3(-1f, 0f, 0f)),
        58f));
      RegisterFocusable(CreateButton(dockRow, "X+1",
        () => ApplyStationDockOffset(controller, station.StationId, station.DockOffset + new Vector3(1f, 0f, 0f)),
        58f));
      RegisterFocusable(CreateButton(dockRow, "Y-1",
        () => ApplyStationDockOffset(controller, station.StationId, station.DockOffset + new Vector3(0f, -1f, 0f)),
        58f));
      RegisterFocusable(CreateButton(dockRow, "Y+1",
        () => ApplyStationDockOffset(controller, station.StationId, station.DockOffset + new Vector3(0f, 1f, 0f)),
        58f));
      RegisterFocusable(CreateButton(dockRow, "Z-1",
        () => ApplyStationDockOffset(controller, station.StationId, station.DockOffset + new Vector3(0f, 0f, -1f)),
        58f));
      RegisterFocusable(CreateButton(dockRow, "Z+1",
        () => ApplyStationDockOffset(controller, station.StationId, station.DockOffset + new Vector3(0f, 0f, 1f)),
        58f));
      RegisterFocusable(CreateButton(dockRow, "Reset",
        () => ApplyStationDockOffset(controller, station.StationId, RailConfig.GetDefaultStationDockOffset()), 75f));

      // Per-station customizable Dock Vehicle Y-Axis Rotation
      var normalizedYawOffset = RailStationData.NormalizeYawDegrees(station.DockYawOffsetDegrees);
      CreateLabel(_contentRoot, $"Dock Vehicle Rotation (Y-Axis: {normalizedYawOffset:F0}°):", 14,
        TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
      var yawRow = CreateRow(_contentRoot);
      RegisterFocusable(CreateButton(yawRow, "-90°",
        () => ApplyStationDockYawOffset(controller, station.StationId, normalizedYawOffset - 90f), 64f));
      RegisterFocusable(CreateButton(yawRow, "-15°",
        () => ApplyStationDockYawOffset(controller, station.StationId, normalizedYawOffset - 15f), 64f));
      RegisterFocusable(CreateButton(yawRow, "+15°",
        () => ApplyStationDockYawOffset(controller, station.StationId, normalizedYawOffset + 15f), 64f));
      RegisterFocusable(CreateButton(yawRow, "+90°",
        () => ApplyStationDockYawOffset(controller, station.StationId, normalizedYawOffset + 90f), 64f));
      RegisterFocusable(CreateButton(yawRow, "Reset",
        () => ApplyStationDockYawOffset(controller, station.StationId, 0f), 75f));

      var platformReqs = PrefabRecipeConfig.GetRequirements(PrefabNames.RailVehicle);
      var costSummary = FormatRequirementsSummary(platformReqs);
      RegisterFocusable(CreateButton(_contentRoot, $"Create Rail Vehicle ({costSummary})", () =>
      {
        if (!Prefabs.Registry.RailPrefabs.IsRailPieceEnabled(PrefabNames.RailVehicle))
        {
          SetError("Rail Platform recipe is disabled by server config.");
          return;
        }

        var player = Player.m_localPlayer;
        if (player == null)
        {
          SetError("No local player found.");
          return;
        }

        RailStationComponent? targetStationComp = null;
        var stations = FindObjectsByType<RailStationComponent>(FindObjectsSortMode.None);
        for (var i = 0; i < stations.Length; i++)
          if (string.Equals(stations[i].StationId, station.StationId, StringComparison.Ordinal))
          {
            targetStationComp = stations[i];
            break;
          }

        if (targetStationComp == null)
        {
          SetError("Station is not loaded nearby.");
          return;
        }

        if (!TryConsumeRequirements(player, platformReqs, out var missingSummary))
        {
          SetError($"Missing resources: {missingSummary}");
          return;
        }

        var spawned = targetStationComp.SpawnRailPlatformAtDock();
        if (spawned == null)
        {
          if (!player.NoCostCheat()) SpawnRefundDropsAtPlayer(player, platformReqs);
          SetError("Failed to spawn Rail Vehicle at dock.");
          return;
        }

        SetSaved($"spawned=RailPlatform, station={station.Name}");
      }));
      return;
    }

    if (_activeStationTab == StationTab.Vehicles)
    {
      // Connected Rail Vehicles: status, live ETA when moving, and Bring Here (Eitr) only when not already at this station
      CreateLabel(_contentRoot, "Rail Vehicles on Connected Network:", 16, TextAnchor.MiddleLeft,
        GUIManager.Instance.ValheimOrange);
      var connectedCars = controller.Simulation.GetConnectedCarsForStation(station.StationId);
      if (connectedCars.Count == 0)
      {
        CreateLabel(_contentRoot, "  (No rail vehicles docked on this connected network)", 14);
      }
      else
      {
        var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
        var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
        var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : DateTime.UtcNow.Ticks;

        for (var i = 0; i < connectedCars.Count; i++)
        {
          var car = connectedCars[i];
          var carStationName = graph.TryGetStation(car.CurrentStationId, out var carSt) && carSt != null
            ? carSt.Name
            : car.CurrentStationId;
          var isHere = car.Status == RailCarStatus.Docked &&
                       string.Equals(car.CurrentStationId, station.StationId, StringComparison.Ordinal);

          var sizeText = $"Size: {car.CarBoundsWidth:F1}W x {car.CarBoundsHeight:F1}H x {car.CarBoundsLength:F1}Lm";
          var eitrText = car.OnboardStorageCapacity > 0f
            ? $"Eitr: {car.TotalAvailableEitr:F0}/{car.TotalEitrCapacity:F0} (Storage: {car.OnboardStorageEitr:F0}/{car.OnboardStorageCapacity:F0})"
            : $"Eitr: {car.OnboardEitr:F0}/{car.OnboardEitrCapacity:F0}";

          var hasCarPos = TryGetVehicleWorldPosition(car, graph, out var carPos);
          var playerPos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : station.Position;
          var relPosText = hasCarPos
            ? $" | {Vector3.Distance(playerPos, carPos):F0}m player, {Vector3.Distance(station.Position, carPos):F0}m station"
            : string.Empty;

          if (car.Status == RailCarStatus.Moving)
          {
            var destId = RailMotionTimeline.GetDestinationStationId(car);
            var isHeadingHere = string.Equals(destId, station.StationId, StringComparison.Ordinal);
            var destName = !string.IsNullOrEmpty(destId) && graph.TryGetStation(destId, out var destSt) &&
                           destSt != null
              ? destSt.Name
              : string.IsNullOrEmpty(destId)
                ? "Destination"
                : destId;
            var remaining =
              RailMotionTimeline.ComputeEtaToStationSeconds(car, station.StationId, graph, nowTicks, speed, dwell);
            var etaText = RailMotionTimeline.FormatEta(remaining);
            var prefix = isHeadingHere
              ? $"• {car.Name} [Moving -> Here] — ETA: "
              : $"• {car.Name} [Moving -> {destName}] — ETA to Here: ";
            var suffix = $"{relPosText} | {sizeText} | {eitrText}";
            var movingLabel = CreateLabel(_contentRoot, $"{prefix}{etaText}{suffix}", 14, TextAnchor.MiddleLeft,
              Color.cyan);
            _liveEtaBindings.Add(new LiveEtaBinding(movingLabel, car.CarId, station.StationId, prefix, suffix));
            continue;
          }

          var carLabelColor = isHere ? new Color(0.55f, 1f, 0.65f, 1f) : Color.white;
          var locLabel = isHere
            ? $"Here ({carStationName})"
            : car.Status == RailCarStatus.Docked
              ? $"At: {carStationName}"
              : $"On track (from {carStationName})";
          // Compact 2-line info header + full-width action row so dropdowns and buttons never clip or overlap.
          CreateLabel(_contentRoot, $"• {car.Name} [{car.Status}] — {locLabel}{relPosText}", 13, TextAnchor.MiddleLeft,
            carLabelColor);
          CreateLabel(_contentRoot, $"    {sizeText} | {eitrText}", 12, TextAnchor.MiddleLeft,
            isHere ? new Color(0.7f, 0.95f, 0.75f, 0.95f) : new Color(0.85f, 0.85f, 0.9f, 0.95f));
          var carRow = CreateRow(_contentRoot);
          carRow.GetComponent<LayoutElement>().preferredHeight = 44f;

          var carOriginStationId = car.CurrentStationId;
          var sendCarIdCopy = car.CarId;
          var sendCarNameCopy = car.Name;
          var hasActiveSchedule = RailUIPanelLogic.HasActiveScheduleForOverride(car);

          // If the user clicked Bring Here / Send To on a scheduled vehicle, show inline confirmation first.
          if (string.Equals(_pendingOverrideCarId, sendCarIdCopy, StringComparison.Ordinal) &&
              !string.IsNullOrEmpty(_pendingOverrideDestId))
          {
            var confirmDestId = _pendingOverrideDestId;
            var confirmDestName = _pendingOverrideDestName;
            var confirmIsAuto = _pendingOverrideIsAuto;
            CreateLabel(_contentRoot,
              $"  ⚠ '{sendCarNameCopy}' is on an active schedule. Disable schedule and send to {confirmDestName}?", 13,
              TextAnchor.MiddleLeft, new Color(1f, 0.8f, 0.3f, 1f));
            var confirmRow = CreateRow(_contentRoot);
            RegisterFocusable(CreateButton(confirmRow, "Disable Schedule & Dispatch", () =>
            {
              if (RailUIPanelLogic.ApplyScheduleManualOverride(car) && car.Schedule != null)
              {
                if (ZNet.instance != null && ZNet.instance.IsServer())
                  controller.Server_UpdateCarSchedule(sendCarIdCopy, car.Schedule);
                else
                  RailSystemRPC.RequestUpdateCarSchedule(sendCarIdCopy, car.Schedule);
              }

              ClearPendingScheduleOverride();
              DispatchVehicleFromStationUI(controller, sendCarIdCopy, sendCarNameCopy, confirmDestId, confirmDestName,
                confirmIsAuto);
              _needsRebuild = true;
            }, 220f));
            RegisterFocusable(CreateButton(confirmRow, "Cancel", () =>
            {
              ClearPendingScheduleOverride();
              _needsRebuild = true;
            }, 90f));
            continue;
          }

          // Bring Here button (only when not already at this station, uses full Eitr/power checks)
          if (!isHere && RailMotionTimeline.CanSummonCarToStation(car, station.StationId))
          {
            var bringItinerary = graph.FindShortestTimeItinerary(carOriginStationId, station.StationId, speed, dwell);
            if (bringItinerary.IsValid && bringItinerary.Legs.Count > 0)
            {
              var etaLabel = RailMotionTimeline.FormatEta(bringItinerary.TotalEstimatedSeconds);
              RegisterFocusable(CreateButton(carRow, $"Bring Here (~{etaLabel})", () =>
              {
                if (hasActiveSchedule)
                {
                  _pendingOverrideCarId = sendCarIdCopy;
                  _pendingOverrideDestId = station.StationId;
                  _pendingOverrideDestName = station.Name;
                  _pendingOverrideIsAuto = true;
                  _needsRebuild = true;
                  return;
                }

                DispatchVehicleFromStationUI(controller, sendCarIdCopy, sendCarNameCopy, station.StationId,
                  station.Name, true);
              }, 165f));
            }
          }

          // Send To dropdown + Send button (shows distance from vehicle and from current station)
          if (!string.IsNullOrEmpty(carOriginStationId))
          {
            var reachableIds = graph.GetReachableStations(carOriginStationId);
            var destIds = new List<string>();
            var destNames = new List<string>();
            var destLabels = new List<string>();
            foreach (var destId in reachableIds)
            {
              if (string.Equals(destId, carOriginStationId, StringComparison.Ordinal)) continue;
              if (!graph.TryGetStation(destId, out var destSt) || destSt == null) continue;
              var sendItin = graph.FindShortestTimeItinerary(carOriginStationId, destId, speed, dwell);
              if (!sendItin.IsValid || sendItin.Legs.Count == 0) continue;
              destIds.Add(destId);
              destNames.Add(destSt.Name);
              var distFromVehicle = hasCarPos ? Vector3.Distance(carPos, destSt.Position) : sendItin.TotalDistance;
              var distFromCurrentStation = Vector3.Distance(station.Position, destSt.Position);
              destLabels.Add(RailUIPanelLogic.FormatSendToOptionLabel(destSt.Name, distFromVehicle,
                distFromCurrentStation, RailMotionTimeline.FormatEta(sendItin.TotalEstimatedSeconds)));
            }

            if (destIds.Count > 0)
            {
              if (!_selectedSendTargetByCar.TryGetValue(sendCarIdCopy, out var chosenDestId) ||
                  !destIds.Contains(chosenDestId))
              {
                chosenDestId = destIds[0];
                _selectedSendTargetByCar[sendCarIdCopy] = chosenDestId;
              }

              var sendRow = carRow;
              var selectedIdx = Mathf.Max(0, destIds.IndexOf(chosenDestId));
              var sendDropdown = CreateDropdown(sendRow, destLabels, selectedIdx, idx =>
              {
                if (idx >= 0 && idx < destIds.Count) _selectedSendTargetByCar[sendCarIdCopy] = destIds[idx];
              });
              var dropLe = sendDropdown.GetComponent<LayoutElement>();
              dropLe.minWidth = 220f;
              dropLe.flexibleWidth = 1f;
              RegisterFocusable(sendDropdown);
              RegisterFocusable(CreateButton(sendRow, "Send To", () =>
              {
                if (!_selectedSendTargetByCar.TryGetValue(sendCarIdCopy, out var targetDestId) ||
                    string.IsNullOrEmpty(targetDestId))
                {
                  SetError("Select a destination station.");
                  return;
                }

                var destIdx = destIds.IndexOf(targetDestId);
                var targetDestName = destIdx >= 0 && destIdx < destNames.Count ? destNames[destIdx] : targetDestId;
                if (hasActiveSchedule)
                {
                  _pendingOverrideCarId = sendCarIdCopy;
                  _pendingOverrideDestId = targetDestId;
                  _pendingOverrideDestName = targetDestName;
                  _pendingOverrideIsAuto = !isHere;
                  _needsRebuild = true;
                  return;
                }

                DispatchVehicleFromStationUI(controller, sendCarIdCopy, sendCarNameCopy, targetDestId, targetDestName,
                  !isHere);
              }, 110f));
            }
            else
            {
              CreateLabel(_contentRoot,
                "    (No connected destination stations — connect a route in the Routes tab to Send To / Bring Here)",
                12, TextAnchor.MiddleLeft, new Color(0.85f, 0.75f, 0.45f, 1f));
            }
          }
        }
      }

      // Separate section: Other / Nearby Rail Vehicles not on this connected network
      var connectedSet = new HashSet<string>(StringComparer.Ordinal);
      for (var i = 0; i < connectedCars.Count; i++) connectedSet.Add(connectedCars[i].CarId);

      var otherCars = new List<RailCarState>();
      foreach (var car in controller.Simulation.Cars.Values)
      {
        if (car == null || connectedSet.Contains(car.CarId)) continue;
        otherCars.Add(car);
      }

      CreateLabel(_contentRoot, $"Other / Nearby Rail Vehicles ({otherCars.Count}):", 15, TextAnchor.MiddleLeft,
        GUIManager.Instance.ValheimOrange);
      if (otherCars.Count == 0)
      {
        CreateLabel(_contentRoot, "  (No other rail vehicles found)", 14);
      }
      else
      {
        var playerPos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : station.Position;
        var maxConnectDist = Mathf.Max(20f, RailConfig.MaxPoleSpacing?.Value ?? 40f);
        maxConnectDist = Mathf.Min(maxConnectDist, 40f);
        for (var i = 0; i < otherCars.Count; i++)
        {
          var other = otherCars[i];
          var isUnconnected = string.IsNullOrEmpty(other.CurrentStationId);
          var loc = !isUnconnected && graph.TryGetStation(other.CurrentStationId, out var otherSt) && otherSt != null
            ? $"At: {otherSt.Name}"
            : "Not connected";
          var hasOtherPos = TryGetVehicleWorldPosition(other, graph, out var otherPos);
          var distToStation = hasOtherPos ? Vector3.Distance(station.Position, otherPos) : float.PositiveInfinity;
          var distSuffix = hasOtherPos
            ? $" | {Vector3.Distance(playerPos, otherPos):F0}m player, {distToStation:F0}m station"
            : string.Empty;

          var row = CreateRow(_contentRoot);
          CreateLabel(row, $"• {other.Name} [{other.Status}] — {loc}{distSuffix}", 13, TextAnchor.MiddleLeft,
            new Color(0.85f, 0.85f, 0.9f, 1f));
          if (isUnconnected && distToStation <= maxConnectDist)
          {
            var connectCarId = other.CarId;
            var connectCarName = other.Name;
            RegisterFocusable(CreateButton(row, "Connect to Station", () =>
            {
              RailSystemRPC.RequestDockCarToStation(connectCarId, station.StationId);
              SetSaved($"connected={connectCarName}, station={station.Name}");
            }, 150f));
          }

          CreateLabel(_contentRoot,
            $"    Size: {other.CarBoundsWidth:F1}W x {other.CarBoundsHeight:F1}H x {other.CarBoundsLength:F1}Lm | Net: {other.SubscribedNetworkId}",
            12, TextAnchor.MiddleLeft, new Color(0.75f, 0.75f, 0.82f, 1f));
        }
      }

      return;
    }

    // StationTab.Routes — Connection Editor overlay OR clean Table Row view
    if (!string.IsNullOrEmpty(_editingTargetStationId))
    {
      BuildStationConnectionEditor(controller, station);
      return;
    }

    var routesHeaderRow = CreateRow(_contentRoot);
    CreateLabel(routesHeaderRow, "Connected Routes:", 15, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
    var stationRoutes = controller.Simulation.BuildStationRoutesTable(station.StationId);
    RegisterFocusable(CreateButton(routesHeaderRow, "Pick Station on Map",
      () => { LaunchInteractiveStationMapPicker(controller, station, stationRoutes); }, 170f));
    RegisterFocusable(CreateButton(routesHeaderRow, "Pick Route on Map",
      () => { LaunchInteractiveRouteMapPicker(controller, station); }, 155f));
    var connectedTargetIds = new HashSet<string>(StringComparer.Ordinal);
    if (stationRoutes.Count == 0)
      CreateLabel(_contentRoot, "  (No routes connected to this station yet)", 14);
    else
      for (var i = 0; i < stationRoutes.Count; i++)
      {
        var route = stationRoutes[i];
        connectedTargetIds.Add(route.OtherStationId);
        var arrow = route.DirectionType == "Bi-Dir" ? "<->" : route.DirectionType == "Outbound" ? "->" : "<-";
        var row = CreateRow(_contentRoot);
        var typeColor = route.DirectionType == "Bi-Dir"
          ? Color.cyan
          : route.DirectionType == "Outbound"
            ? new Color(0.45f, 1f, 0.55f, 1f)
            : new Color(1f, 0.82f, 0.4f, 1f);
        CreateLabel(row,
          $"[{route.RailId}] {route.DirectionType} ({arrow} {route.OtherStationName}) | {route.ArcLength:F0}m, {route.PoleCount}p",
          13, TextAnchor.MiddleLeft, typeColor);

        var lineIdCopy = route.RailId;
        var otherStIdCopy = route.OtherStationId;
        var isRemoteCopy = route.IsRemoteBuilt;
        var poleCountCopy = route.PoleCount;
        RegisterFocusable(CreateButton(row, "Edit Connection",
          () => { OpenConnectionEditor(controller, station, otherStIdCopy, lineIdCopy); }, 130f));
        RegisterFocusable(CreateButton(row, "Remove", () =>
        {
          RailSystemRPC.RequestRemoveLine(lineIdCopy);
          if (isRemoteCopy && poleCountCopy > 0 && Player.m_localPlayer != null && !Player.m_localPlayer.NoCostCheat())
          {
            var refundReqs =
              BuildRemotePoleRequirements(PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailPylonTower),
                poleCountCopy);
            SpawnRefundDropsAtPlayer(Player.m_localPlayer, refundReqs);
            SetStatus($"Removed remote route '{lineIdCopy}' and refunded materials.");
          }
          else
          {
            SetStatus($"Removed route '{lineIdCopy}'.");
          }

          _needsRebuild = true;
        }, 80f));
      }

    CreateLabel(_contentRoot, "Available Stations to Connect:", 15, TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange);
    var anyAvailable = false;
    foreach (var candidate in graph.Stations.Values)
    {
      if (candidate == null ||
          string.Equals(candidate.StationId, station.StationId, StringComparison.Ordinal)) continue;
      if (connectedTargetIds.Contains(candidate.StationId)) continue;

      anyAvailable = true;
      var targetStation = candidate;
      var dist = Vector3.Distance(station.Position, targetStation.Position);
      var row = CreateRow(_contentRoot);
      CreateLabel(row, $"{targetStation.Name} ({dist:F0}m away)", 14, TextAnchor.MiddleLeft, Color.white);
      var targetIdCopy = targetStation.StationId;
      RegisterFocusable(CreateButton(row, "Connect",
        () => { OpenConnectionEditor(controller, station, targetIdCopy, string.Empty); }, 110f));
    }

    if (!anyAvailable) CreateLabel(_contentRoot, "  (No unconnected stations available)", 14);
  }

  private RailInteractiveMapOverlay GetOrCreateMapOverlay()
  {
    var overlay = GetComponent<RailInteractiveMapOverlay>();
    if (overlay == null) overlay = gameObject.AddComponent<RailInteractiveMapOverlay>();
    return overlay;
  }

  private void SuspendPanelForMap()
  {
    if (!_isOpen) return;
    _isOpen = false;
    if (_panelRoot != null) _panelRoot.SetActive(false);
    if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    GUIManager.BlockInput(false);
  }

  private void LaunchInteractiveStationMapPicker(
    RailNetworkController controller,
    RailStationData station,
    List<StationRouteTableEntry> stationRoutes)
  {
    var overlay = GetOrCreateMapOverlay();
    var stationIdCopy = station.StationId;
    var existingLineByTarget = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var i = 0; i < stationRoutes.Count; i++)
    {
      var r = stationRoutes[i];
      if (!existingLineByTarget.ContainsKey(r.OtherStationId)) existingLineByTarget[r.OtherStationId] = r.RailId;
    }

    SuspendPanelForMap();
    var started = overlay.Open(
      RailInteractiveMapMode.PickStation,
      stationIdCopy,
      station.Position,
      pickedStationId =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Routes;
        _mode = PanelMode.Station;
        ShowPanel();
        if (controller.Simulation.Graph.TryGetStation(stationIdCopy, out var currentStation) && currentStation != null)
        {
          existingLineByTarget.TryGetValue(pickedStationId, out var existingLineId);
          OpenConnectionEditor(controller, currentStation, pickedStationId, existingLineId ?? string.Empty);
          var pickedName = controller.Simulation.Graph.TryGetStation(pickedStationId, out var pickedSt) &&
                           pickedSt != null
            ? pickedSt.Name
            : pickedStationId;
          SetStatus($"Selected '{pickedName}' from map.");
        }
      },
      onClosed: () =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Routes;
        _mode = PanelMode.Station;
        ShowPanel();
        SetStatus("Map station selection cancelled.");
      });

    if (!started)
    {
      ShowPanel();
      SetStatus("Error: World map texture is not available yet.");
    }
  }

  private void LaunchInteractiveRouteMapPicker(
    RailNetworkController controller,
    RailStationData station)
  {
    var overlay = GetOrCreateMapOverlay();
    var stationIdCopy = station.StationId;

    SuspendPanelForMap();
    var started = overlay.Open(
      RailInteractiveMapMode.PickRoute,
      stationIdCopy,
      station.Position,
      onRoutePicked: pickedLineId =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Routes;
        _mode = PanelMode.Station;
        ShowPanel();
        if (controller.Simulation.Graph.TryGetLine(pickedLineId, out var line) && line != null)
        {
          // If the route connects to the current station, edit it from here; otherwise jump to StationA of that route
          var anchorStationId = string.Equals(line.StationAId, stationIdCopy, StringComparison.Ordinal) ||
                                string.Equals(line.StationBId, stationIdCopy, StringComparison.Ordinal)
            ? stationIdCopy
            : line.StationAId;
          var targetStationId = string.Equals(line.StationAId, anchorStationId, StringComparison.Ordinal)
            ? line.StationBId
            : line.StationAId;
          if (controller.Simulation.Graph.TryGetStation(anchorStationId, out var anchorStation) &&
              anchorStation != null)
          {
            _activeStationId = anchorStationId;
            OpenConnectionEditor(controller, anchorStation, targetStationId, line.LineId);
            SetStatus($"Selected route '{line.LineId}' from map.");
          }
        }
      },
      onClosed: () =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Routes;
        _mode = PanelMode.Station;
        ShowPanel();
        SetStatus("Map route selection cancelled.");
      });

    if (!started)
    {
      ShowPanel();
      SetStatus("Error: World map texture is not available yet.");
    }
  }

  private void LaunchMapViewFromEditor(RailStationData station, Vector3 centerPoint)
  {
    var overlay = GetOrCreateMapOverlay();
    SuspendPanelForMap();
    var started = overlay.Open(
      RailInteractiveMapMode.ViewOnly,
      station.StationId,
      centerPoint,
      onClosed: () => { ShowPanel(); });

    if (!started)
    {
      ShowPanel();
      SetStatus("Error: World map texture is not available yet.");
    }
  }

  private void OpenConnectionEditor(RailNetworkController controller, RailStationData station, string targetStationId,
    string existingLineId)
  {
    _editingTargetStationId = targetStationId ?? string.Empty;
    _editingLineId = existingLineId ?? string.Empty;
    _customRailIdInput = !string.IsNullOrEmpty(existingLineId)
      ? existingLineId
      : $"Rail-{controller.Simulation.Graph.Lines.Count + 1}";
    _editingPoleIds.Clear();

    if (!string.IsNullOrEmpty(existingLineId) &&
        controller.Simulation.Graph.TryGetLine(existingLineId, out var line) &&
        line != null)
    {
      _stationDirectionChoice = line.DirectionMode == RailLineDirectionMode.BiDirectional
        ? StationDirectionChoice.BiDirectional
        : string.Equals(line.StationAId, station.StationId, StringComparison.Ordinal)
          ? StationDirectionChoice.Outbound
          : StationDirectionChoice.Inbound;
      _connectionBuildMode = line.IsRemoteBuilt ? ConnectionBuildMode.Automatic : ConnectionBuildMode.Manual;
    }
    else
    {
      _connectionBuildMode = ConnectionBuildMode.Manual;
    }

    var startPos = _stationDirectionChoice == StationDirectionChoice.Inbound &&
                   controller.Simulation.Graph.TryGetStation(_editingTargetStationId, out var targetSt) &&
                   targetSt != null
      ? targetSt.Position
      : station.Position;
    PopulateEditorPolesForRailId(controller, _customRailIdInput, startPos);
    RebuildContent(true);
  }

  private void PopulateEditorPolesForRailId(RailNetworkController controller, string railId, Vector3 startPosition)
  {
    _editingPoleIds.Clear();
    var matching = new List<RailGuidePoleData>();
    foreach (var pole in controller.Simulation.GuidePoles.Values)
    {
      if (pole == null) continue;
      if (string.Equals(pole.AssignedLineId, railId, StringComparison.Ordinal)) matching.Add(pole);
    }

    var ordered = RailNetworkSimulationCore.OrderPolesByNearestChain(startPosition, matching);
    for (var i = 0; i < ordered.Count; i++) _editingPoleIds.Add(ordered[i].PoleId);
  }

  private void BuildStationConnectionEditor(RailNetworkController controller, RailStationData station)
  {
    if (_contentRoot == null) return;
    var graph = controller.Simulation.Graph;

    // Guard against target station or edited line being removed mid-edit
    if (!graph.TryGetStation(_editingTargetStationId, out var targetStation) || targetStation == null)
    {
      _editingTargetStationId = string.Empty;
      _editingLineId = string.Empty;
      _editingPoleIds.Clear();
      SetStatus("Connection point was removed — UI refreshed.");
      _needsRebuild = true;
      return;
    }

    if (!string.IsNullOrEmpty(_editingLineId) && !graph.TryGetLine(_editingLineId, out _))
    {
      _editingLineId = string.Empty;
      SetStatus("Existing connection was removed — switched to new connection.");
    }

    // Auto-prune any dead/removed guide poles from the editor list
    var removedAnyPole = false;
    for (var i = _editingPoleIds.Count - 1; i >= 0; i--)
      if (!controller.Simulation.GuidePoles.ContainsKey(_editingPoleIds[i]))
      {
        _editingPoleIds.RemoveAt(i);
        removedAnyPole = true;
      }

    if (removedAnyPole) SetStatus("A guide pole was removed — updated pole list.");

    var hdrRow = CreateRow(_contentRoot);
    var dist = Vector3.Distance(station.Position, targetStation.Position);
    CreateLabel(hdrRow, $"Connection Editor: {station.Name} <-> {targetStation.Name} ({dist:F0}m)", 15,
      TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, true);
    RegisterFocusable(CreateButton(hdrRow, "View on Map", () =>
    {
      var midPoint = (station.Position + targetStation.Position) * 0.5f;
      LaunchMapViewFromEditor(station, midPoint);
    }, 115f));
    RegisterFocusable(CreateButton(hdrRow, "Back to Routes", () =>
    {
      _editingTargetStationId = string.Empty;
      _editingLineId = string.Empty;
      _editingPoleIds.Clear();
      RebuildContent(true);
    }, 130f));

    // Rail ID dropdown — always include all game Rail IDs so distant stations can see
    // poles that already have route IDs assigned across unloaded zones.
    var autoNewRailId = $"Rail-{graph.Lines.Count + 1}";
    var allRailTable = controller.Simulation.BuildRailIdTable(station.Position, true);
    var railIdOptionValues = new List<string>(allRailTable.Count + 2);
    var railIdOptionLabels = new List<string>(allRailTable.Count + 2);

    if (!string.IsNullOrEmpty(_editingLineId))
    {
      railIdOptionValues.Add(_editingLineId);
      railIdOptionLabels.Add($"{_editingLineId} (Current)");
    }

    for (var i = 0; i < allRailTable.Count; i++)
    {
      var entry = allRailTable[i];
      if (railIdOptionValues.Contains(entry.RailId)) continue;
      railIdOptionValues.Add(entry.RailId);
      var rangeSuffix = entry.IsWithinRange ? string.Empty : $" | {entry.NearestAnchorDistance:F0}m";
      railIdOptionLabels.Add($"{entry.DisplayName} ({entry.PoleCount}p{rangeSuffix})");
    }

    if (!railIdOptionValues.Contains(autoNewRailId))
    {
      railIdOptionValues.Add(autoNewRailId);
      railIdOptionLabels.Add($"New Auto ID ({autoNewRailId})");
    }

    var selectedRailIdx = Math.Max(0,
      railIdOptionValues.FindIndex(id => string.Equals(id, _customRailIdInput, StringComparison.Ordinal)));
    var resolvedRailId = railIdOptionValues[selectedRailIdx];
    _customRailIdInput = resolvedRailId;

    var fromId = _stationDirectionChoice == StationDirectionChoice.Inbound
      ? targetStation.StationId
      : station.StationId;
    var toId = _stationDirectionChoice == StationDirectionChoice.Inbound ? station.StationId : targetStation.StationId;
    var fromName = _stationDirectionChoice == StationDirectionChoice.Inbound ? targetStation.Name : station.Name;
    var toName = _stationDirectionChoice == StationDirectionChoice.Inbound ? station.Name : targetStation.Name;
    var dirMode = _stationDirectionChoice == StationDirectionChoice.BiDirectional
      ? RailLineDirectionMode.BiDirectional
      : RailLineDirectionMode.OneWay;
    var fromPos = _stationDirectionChoice == StationDirectionChoice.Inbound ? targetStation.Position : station.Position;
    var toPos = _stationDirectionChoice == StationDirectionChoice.Inbound ? station.Position : targetStation.Position;

    var bindIdRow = CreateRow(_contentRoot);
    var bindIdLbl = CreateLabel(bindIdRow, "Rail ID:", 14);
    var bindIdLblLe = bindIdLbl.GetComponent<LayoutElement>();
    if (bindIdLblLe != null)
    {
      bindIdLblLe.preferredWidth = 105f;
      bindIdLblLe.flexibleWidth = 0f;
    }

    RegisterFocusable(CreateDropdown(bindIdRow, railIdOptionLabels, selectedRailIdx, idx =>
    {
      if (idx < 0 || idx >= railIdOptionValues.Count) return;
      _customRailIdInput = railIdOptionValues[idx];
      PopulateEditorPolesForRailId(controller, _customRailIdInput, fromPos);
      _needsRebuild = true;
    }));

    // Direction dropdown
    var dirOptions = new List<string> { "Bi-Directional (<->)", "Outbound Only (->)", "Inbound Only (<-)" };
    var dirRow = CreateRow(_contentRoot);
    var dirLbl = CreateLabel(dirRow, "Direction:", 14);
    var dirLblLe = dirLbl.GetComponent<LayoutElement>();
    if (dirLblLe != null)
    {
      dirLblLe.preferredWidth = 105f;
      dirLblLe.flexibleWidth = 0f;
    }

    RegisterFocusable(CreateDropdown(dirRow, dirOptions, (int)_stationDirectionChoice, idx =>
    {
      if (idx < 0 || idx > 2) return;
      _stationDirectionChoice = (StationDirectionChoice)idx;
      var newFromPos = _stationDirectionChoice == StationDirectionChoice.Inbound
        ? targetStation.Position
        : station.Position;
      PopulateEditorPolesForRailId(controller, _customRailIdInput, newFromPos);
      _needsRebuild = true;
    }));

    // Ordered Guide Poles section (with Prev / Next distances including start/end stations)
    CreateLabel(_contentRoot, $"Connection Pole Order ({_editingPoleIds.Count} assigned to '{resolvedRailId}'):", 14,
      TextAnchor.MiddleLeft, Color.cyan);
    for (var i = 0; i < _editingPoleIds.Count; i++)
    {
      var idx = i;
      var poleId = _editingPoleIds[idx];
      if (!controller.Simulation.GuidePoles.TryGetValue(poleId, out var poleData) || poleData == null) continue;

      var prevPos = fromPos;
      var prevLabel = fromName;
      if (idx > 0 && controller.Simulation.GuidePoles.TryGetValue(_editingPoleIds[idx - 1], out var prevPole) &&
          prevPole != null)
      {
        prevPos = prevPole.Position;
        prevLabel = $"P{idx}";
      }

      var nextPos = toPos;
      var nextLabel = toName;
      if (idx < _editingPoleIds.Count - 1 &&
          controller.Simulation.GuidePoles.TryGetValue(_editingPoleIds[idx + 1], out var nextPole) && nextPole != null)
      {
        nextPos = nextPole.Position;
        nextLabel = $"P{idx + 2}";
      }

      var prevDist = Vector3.Distance(prevPos, poleData.Position);
      var nextDist = Vector3.Distance(poleData.Position, nextPos);

      var pRow = CreateRow(_contentRoot);
      CreateLabel(pRow,
        RailUIPanelLogic.FormatPoleOrderRowLabel(idx + 1, poleId, prevLabel, prevDist, nextLabel, nextDist), 13);
      RegisterFocusable(CreateButton(pRow, "Up", () =>
      {
        if (idx <= 0) return;
        (_editingPoleIds[idx - 1], _editingPoleIds[idx]) = (_editingPoleIds[idx], _editingPoleIds[idx - 1]);
        _needsRebuild = true;
      }, 48f));
      RegisterFocusable(CreateButton(pRow, "Down", () =>
      {
        if (idx >= _editingPoleIds.Count - 1) return;
        (_editingPoleIds[idx + 1], _editingPoleIds[idx]) = (_editingPoleIds[idx], _editingPoleIds[idx + 1]);
        _needsRebuild = true;
      }, 56f));
      RegisterFocusable(CreateButton(pRow, "X", () =>
      {
        _editingPoleIds.RemoveAt(idx);
        _needsRebuild = true;
      }, 36f));
    }

    var poleUnitReqs = PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailPylonTower);
    var waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;
    var autoPoles = RailSplineEvaluator.GenerateAutoGuidePoles(
      fromPos,
      toPos,
      graph.MinGuidePolesPerLine,
      graph.MaxPoleSpacing,
      SampleRouteGroundHeight,
      waterLevel);
    var totalAutoReqs = BuildRemotePoleRequirements(poleUnitReqs, autoPoles.Count);
    var autoCostText = FormatRequirementsSummary(totalAutoReqs);

    var requireNetworkEitr = RailConfig.RequireEitrForRemoteGuidePoles?.Value ?? true;
    var eitrCostPerPole = RailConfig.RemoteGuidePoleEitrCost?.Value ?? 5;
    var requiredNetworkEitr = requireNetworkEitr
      ? RailUIPanelLogic.ComputeAutoBuildNetworkEitrCost(autoPoles.Count, eitrCostPerPole)
      : 0f;
    var connectedPowerNetIds = controller.GetStationConnectedPowerNetworkIds(station.StationId);
    var effectivePowerNetId = connectedPowerNetIds.Count > 0 ? connectedPowerNetIds[0] : string.Empty;
    var availableNetworkEitr = controller.GetAvailableStationNetworkEnergy(station.StationId);

    // Build Mode dropdown (Manual vs Automatic)
    var buildModeOptions = new List<string>
    {
      RailUIPanelLogic.FormatConnectionBuildModeOption(false, _editingPoleIds.Count, 0f, string.Empty),
      RailUIPanelLogic.FormatConnectionBuildModeOption(true, autoPoles.Count, requiredNetworkEitr, autoCostText)
    };
    var buildModeRow = CreateRow(_contentRoot);
    var buildModeLbl = CreateLabel(buildModeRow, "Build Mode:", 14);
    var buildModeLblLe = buildModeLbl.GetComponent<LayoutElement>();
    if (buildModeLblLe != null)
    {
      buildModeLblLe.preferredWidth = 105f;
      buildModeLblLe.flexibleWidth = 0f;
    }

    RegisterFocusable(CreateDropdown(buildModeRow, buildModeOptions, (int)_connectionBuildMode, idx =>
    {
      if (idx < 0 || idx > 1) return;
      _connectionBuildMode = (ConnectionBuildMode)idx;
      _needsRebuild = true;
    }));

    if (_connectionBuildMode == ConnectionBuildMode.Automatic)
    {
      var eitrStatus = string.IsNullOrEmpty(effectivePowerNetId)
        ? "Not connected to an Eitr Power Network"
        : $"Network Eitr: {availableNetworkEitr:F0} / {requiredNetworkEitr:F0} required";
      CreateLabel(
        _contentRoot,
        $"Auto-Build replaces manual pole placement for this connection. ({eitrStatus})",
        13,
        TextAnchor.MiddleLeft,
        new Color(0.96f, 0.82f, 0.32f, 1f));
    }

    var railIdCopy = resolvedRailId;
    var targetIdCopy = targetStation.StationId;

    // Single bottom-right Save button (green for Manual, yellow-tinted for Automatic)
    var actionRow = CreateRow(_contentRoot);
    var spacerGo = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
    spacerGo.transform.SetParent(actionRow, false);
    var spacerLe = spacerGo.GetComponent<LayoutElement>();
    spacerLe.flexibleWidth = 1f;

    var isAutoMode = _connectionBuildMode == ConnectionBuildMode.Automatic;
    var saveBtnLabel = isAutoMode ? "Auto-Build & Save" : "Save Connection";
    var saveBtn = CreateButton(actionRow, saveBtnLabel, () =>
    {
      // Re-validate stations at save time against mid-edit removal
      if (!controller.Simulation.Graph.TryGetStation(station.StationId, out _) ||
          !controller.Simulation.Graph.TryGetStation(targetIdCopy, out _))
      {
        _editingTargetStationId = string.Empty;
        _editingLineId = string.Empty;
        SetError("Connection point was removed.");
        RebuildContent(true);
        return;
      }

      if (isAutoMode)
      {
        var livePowerNetIds = controller.GetStationConnectedPowerNetworkIds(station.StationId);
        var liveEffectiveNetId = livePowerNetIds.Count > 0 ? livePowerNetIds[0] : string.Empty;
        var liveAvailableEitr = controller.GetAvailableStationNetworkEnergy(station.StationId);
        if (!RailUIPanelLogic.ValidateNetworkEitrForAutoBuild(
              requireNetworkEitr,
              liveEffectiveNetId,
              liveAvailableEitr,
              requiredNetworkEitr,
              out var eitrErr))
        {
          SetError(eitrErr);
          return;
        }

        var player = Player.m_localPlayer;
        if (player == null)
        {
          SetError("No local player found.");
          return;
        }

        if (!TryConsumeRequirements(player, totalAutoReqs, out var missingSummary))
        {
          SetError($"Missing resources for {autoPoles.Count} poles: {missingSummary}");
          return;
        }

        if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          if (requireNetworkEitr && requiredNetworkEitr > 0f &&
              !controller.TryConsumeStationNetworkEnergy(station.StationId, requiredNetworkEitr, out var consumeErr))
          {
            if (!player.NoCostCheat()) SpawnRefundDropsAtPlayer(player, totalAutoReqs);
            SetError(consumeErr);
            return;
          }

          if (!controller.Server_AddOrUpdateLine(railIdCopy, fromId, toId, autoPoles, out var err, null, true, dirMode))
          {
            if (!player.NoCostCheat()) SpawnRefundDropsAtPlayer(player, totalAutoReqs);
            SetError(err);
            return;
          }
        }
        else
        {
          controller.Simulation.Graph.AddOrUpdateLine(railIdCopy, fromId, toId, autoPoles, out _, out _, null, true,
            dirMode);
          RailSystemRPC.RequestAddOrUpdateLine(railIdCopy, fromId, toId, autoPoles, isRemoteBuilt: true,
            directionMode: dirMode);
        }

        SetSaved($"route={railIdCopy}, autoPoles={autoPoles.Count}, dir={dirMode}");
        _editingTargetStationId = string.Empty;
        _editingLineId = string.Empty;
        RebuildContent(true);
        return;
      }

      var orderedPositions = new List<Vector3>(_editingPoleIds.Count);
      for (var i = 0; i < _editingPoleIds.Count; i++)
      {
        if (!controller.Simulation.GuidePoles.TryGetValue(_editingPoleIds[i], out var p) || p == null)
        {
          SetStatus("Connection point was removed — UI refreshed.");
          RebuildContent(false);
          return;
        }

        orderedPositions.Add(p.Position);
      }

      if (orderedPositions.Count >= graph.MinGuidePolesPerLine)
      {
        if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          if (!controller.Server_AddOrUpdateLine(railIdCopy, fromId, toId, orderedPositions, out var err, null, false,
                dirMode))
          {
            SetError(err);
            return;
          }
        }
        else
        {
          // Optimistically update local graph so UI immediately reflects Connected while server syncs.
          controller.Simulation.Graph.AddOrUpdateLine(railIdCopy, fromId, toId, orderedPositions, out _, out _, null,
            false, dirMode);
          controller.Simulation.SyncPoleAssignmentsForLine(railIdCopy, orderedPositions);
          RailSystemRPC.RequestAddOrUpdateLine(railIdCopy, fromId, toId, orderedPositions, isRemoteBuilt: false,
            directionMode: dirMode);
        }

        SetSaved($"route={railIdCopy}, poles={orderedPositions.Count}, dir={dirMode}");
        _editingTargetStationId = string.Empty;
        _editingLineId = string.Empty;
        RebuildContent(true);
      }
      else
      {
        if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          if (!controller.Server_ConnectUsingRegisteredPoles(railIdCopy, fromId, toId, out var err, dirMode))
          {
            SetError(err);
            return;
          }
        }
        else
        {
          RailSystemRPC.RequestConnectUsingRegisteredPoles(railIdCopy, fromId, toId, dirMode);
        }

        SetSaved($"route={railIdCopy}, dir={dirMode}");
        _editingTargetStationId = string.Empty;
        _editingLineId = string.Empty;
        RebuildContent(true);
      }
    }, 220f);

    var saveBtnImg = saveBtn.GetComponent<Image>();
    if (saveBtnImg != null)
      saveBtnImg.color = isAutoMode
        ? new Color(0.92f, 0.78f, 0.25f, 1f)
        : new Color(0.28f, 0.78f, 0.38f, 1f);
    RegisterFocusable(saveBtn);
  }

  private void SwitchStationTab(StationTab tab)
  {
    _activeStationTab = tab;
    RebuildContent(true);
  }

  private void BuildStationSchedulesTab(RailNetworkController controller, RailStationData station)
  {
    if (_contentRoot == null) return;

    // If editing a specific vehicle's schedule, show the Schedule Editor sub-view with Back button
    if (!string.IsNullOrEmpty(_selectedScheduleCarId))
    {
      if (!controller.Simulation.TryGetCar(_selectedScheduleCarId, out var editCar) || editCar == null)
      {
        _selectedScheduleCarId = string.Empty;
        SetStatus("Scheduled vehicle was removed — UI refreshed.");
        _needsRebuild = true;
        return;
      }

      var hdrRow = CreateRow(_contentRoot);
      CreateLabel(hdrRow, $"Editing Schedule: {editCar.Name}", 16, TextAnchor.MiddleLeft,
        GUIManager.Instance.ValheimOrange, true);
      RegisterFocusable(CreateButton(hdrRow, "Back to Schedules", () =>
      {
        _selectedScheduleCarId = string.Empty;
        RebuildContent(true);
      }, 150f));

      BuildCarScheduleEditor(controller, editCar);
      return;
    }

    // Gather connected vehicles first, then any other registered vehicles on the network
    var connectedCars = controller.Simulation.GetConnectedCarsForStation(station.StationId);
    var connectedSet = new HashSet<string>(StringComparer.Ordinal);
    for (var i = 0; i < connectedCars.Count; i++) connectedSet.Add(connectedCars[i].CarId);

    var otherCars = new List<RailCarState>();
    foreach (var c in controller.Simulation.Cars.Values)
    {
      if (c == null || connectedSet.Contains(c.CarId)) continue;
      otherCars.Add(c);
    }

    CreateLabel(_contentRoot, $"Connected Vehicle Schedules ({connectedCars.Count}):", 15, TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange, true);
    if (connectedCars.Count == 0)
      CreateLabel(_contentRoot, "  (No vehicles currently on connected lines from this station)", 14);
    else
      BuildScheduleVehicleTableRows(controller, connectedCars);

    if (otherCars.Count > 0)
    {
      CreateLabel(_contentRoot, $"Other Registered Rail Vehicles ({otherCars.Count}):", 15, TextAnchor.MiddleLeft,
        GUIManager.Instance.ValheimOrange, true);
      BuildScheduleVehicleTableRows(controller, otherCars);
    }
  }

  private void BuildScheduleVehicleTableRows(RailNetworkController controller, IReadOnlyList<RailCarState> cars)
  {
    if (_contentRoot == null) return;
    var hdr = CreateRow(_contentRoot);
    CreateLabel(hdr, "Vehicle  |  Mode / Stops  |  Status", 13, TextAnchor.MiddleLeft, new Color(0.8f, 0.8f, 0.85f, 1f),
      true);

    for (var i = 0; i < cars.Count; i++)
    {
      var car = cars[i];
      var sched = car.Schedule ?? new RailPlatformSchedule();
      var hasSchedule = sched.Stops.Count > 0;
      var isRunning = sched.Enabled && !sched.ManualOverridePaused;
      var statusText = !hasSchedule
        ? "No Schedule"
        : isRunning
          ? $"Active ({sched.LastStatusReason})"
          : sched.ManualOverridePaused
            ? "Paused (Manual)"
            : "Disabled";
      var modeText = hasSchedule ? $"{sched.Mode} ({sched.Stops.Count} stops)" : "—";
      var rowColor = isRunning ? new Color(0.55f, 1f, 0.65f, 1f) :
        hasSchedule ? Color.white : new Color(0.75f, 0.75f, 0.8f, 1f);

      var row = CreateRow(_contentRoot);
      CreateLabel(row, $"{car.Name}  |  {modeText}  |  {statusText}", 13, TextAnchor.MiddleLeft, rowColor);

      var carIdCopy = car.CarId;
      var carNameCopy = car.Name;
      RegisterFocusable(CreateButton(row, hasSchedule ? "Edit" : "Add Schedule", () =>
      {
        _selectedScheduleCarId = carIdCopy;
        RebuildContent(true);
      }, hasSchedule ? 64f : 112f));

      if (hasSchedule)
      {
        RegisterFocusable(CreateButton(row, isRunning ? "Pause" : "Enable", () =>
        {
          ApplyCarScheduleEnabled(controller, carIdCopy, !isRunning);
          SetStatus(!isRunning ? $"Enabled schedule for {carNameCopy}." : $"Paused schedule for {carNameCopy}.");
        }, 72f));

        RegisterFocusable(CreateButton(row, "Delete", () =>
        {
          ApplyCarSchedule(controller, carIdCopy, new RailPlatformSchedule());
          SetStatus($"Deleted schedule for {carNameCopy}.");
        }, 72f));
      }
    }
  }

  private void BuildPoleContent(RailNetworkController controller)
  {
    if (_contentRoot == null) return;
    if (!controller.Simulation.GuidePoles.TryGetValue(_activePoleId, out var pole))
    {
      // Self-heal: if the pole wasn't registered yet, find the nearby placed pole and register it now.
      for (var i = 0; i < RailGuidePoleComponent.ActivePoles.Count; i++)
      {
        var active = RailGuidePoleComponent.ActivePoles[i];
        if (active == null) continue;
        active.EnsureRegistered();
      }

      if (!controller.Simulation.GuidePoles.TryGetValue(_activePoleId, out pole))
      {
        CreateLabel(_contentRoot, "Guide Pole not registered yet. Try closing and pressing E again.", 16);
        return;
      }
    }

    if (_tabBarRoot != null)
    {
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Assign Rail ID", _activePoleTab == PoleTab.AssignRailId, () =>
      {
        _activePoleTab = PoleTab.AssignRailId;
        RebuildContent(true);
      }));
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Pole Info", _activePoleTab == PoleTab.Info, () =>
      {
        _activePoleTab = PoleTab.Info;
        RebuildContent(true);
      }));
    }

    if (_activePoleTab == PoleTab.Info)
    {
      CreateLabel(_contentRoot, $"Guide Pole: {pole.PoleId}", 16, TextAnchor.MiddleLeft, Color.white);
      CreateLabel(_contentRoot, $"Position: ({pole.Position.x:F0}, {pole.Position.y:F0}, {pole.Position.z:F0})", 15,
        TextAnchor.MiddleLeft, Color.cyan);
      CreateLabel(_contentRoot, $"Current Rail ID: {controller.Simulation.GetLineDisplayName(pole.AssignedLineId)}", 15,
        TextAnchor.MiddleLeft, Color.white);
      CreateLabel(_contentRoot, $"Network: {pole.RailNetworkId}", 15, TextAnchor.MiddleLeft, Color.white);
      return;
    }

    CreateLabel(_contentRoot, $"Assigned Rail ID: {controller.Simulation.GetLineDisplayName(pole.AssignedLineId)}", 15,
      TextAnchor.MiddleLeft, Color.cyan);
    BuildRailIdTableWidget(controller, pole.Position, pole.PoleId, pole.AssignedLineId);
  }

  /// <summary>
  /// Shared Rail ID Table widget rendered on both Rail Stations and Rail Guide Poles (Extenders).
  /// Shows nearby Rail IDs with Connected / In-Use status, greyed-out out-of-range entries
  /// when "Show All Rail IDs" is toggled, and allows creating/binding Rail IDs.
  /// </summary>
  private void BuildRailIdTableWidget(
    RailNetworkController controller,
    Vector3 referencePosition,
    string? activePoleId,
    string currentRailId)
  {
    if (_contentRoot == null) return;
    var isPole = !string.IsNullOrEmpty(activePoleId);

    CreateLabel(_contentRoot, $"Rail ID Table (max {controller.Simulation.Graph.MaxPoleSpacing:F0}m range):", 16,
      TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);

    var showAllToggle = CreateToggle(_contentRoot, "Show All Rail IDs (Include Out of Range)", _showAllRailIds, val =>
    {
      _showAllRailIds = val;
      _needsRebuild = true;
    });
    RegisterFocusable(showAllToggle);

    if (isPole && !string.IsNullOrEmpty(currentRailId))
      RegisterFocusable(CreateButton(_contentRoot, "Unassign Pole (Clear Rail ID)", () =>
      {
        _customRailIdInput = string.Empty;
        ApplyPoleRailId(controller, activePoleId!, string.Empty);
      }));

    var table = controller.Simulation.BuildRailIdTable(referencePosition, _showAllRailIds, activePoleId);
    if (table.Count == 0)
      CreateLabel(_contentRoot, "  (No nearby Rail IDs — create one below or check Show All)", 14,
        TextAnchor.MiddleLeft, new Color(0.75f, 0.75f, 0.75f, 1f));
    else
      for (var i = 0; i < table.Count; i++)
      {
        var entry = table[i];
        var statusTag = entry.IsConnected
          ? entry.ActiveVehicleCount > 0 ? $"[Connected | In Use: {entry.ActiveVehicleCount}]" : "[Connected]"
          : "[Unconnected]";
        var distTag = entry.PoleCount > 0 || entry.IsConnected ? $"{entry.NearestAnchorDistance:F0}m" : "New";
        var isCurrent = isPole && string.Equals(entry.RailId, currentRailId, StringComparison.Ordinal);

        if (entry.IsWithinRange)
        {
          if (isPole)
          {
            var row = CreateRow(_contentRoot);
            var labelColor = isCurrent ? Color.green : Color.white;
            CreateLabel(row, $"{entry.DisplayName} {statusTag} ({entry.PoleCount}p, {distTag})", 13,
              TextAnchor.MiddleLeft, labelColor);
            var railIdCopy = entry.RailId;
            RegisterFocusable(CreateButton(row, isCurrent ? "Active" : "Bind", () =>
            {
              _customRailIdInput = railIdCopy;
              ApplyPoleRailId(controller, activePoleId!, railIdCopy);
            }, 84f));
          }
          else
          {
            CreateLabel(_contentRoot, $"• {entry.DisplayName} {statusTag} ({entry.PoleCount}p, {distTag})", 14,
              TextAnchor.MiddleLeft, Color.white);
          }
        }
        else
        {
          CreateLabel(
            _contentRoot,
            $"  {entry.DisplayName} {statusTag} — Out of range ({entry.NearestAnchorDistance:F0}m / max {controller.Simulation.Graph.MaxPoleSpacing:F0}m)",
            13,
            TextAnchor.MiddleLeft,
            new Color(0.55f, 0.55f, 0.55f, 0.9f));
        }
      }

    if (isPole)
    {
      CreateLabel(_contentRoot, "Create New Rail ID:", 16, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
      var customRow = CreateRow(_contentRoot);
      var customInput = CreateInputField(customRow, _customRailIdInput, "e.g. OceanExpress",
        val => _customRailIdInput = val);
      RegisterFocusable(customInput);
      RegisterFocusable(CreateButton(customRow, "Create / Bind",
        () => { ApplyPoleRailId(controller, activePoleId!, _customRailIdInput); }, 140f));
    }
  }

  private void ApplyPoleRailId(RailNetworkController controller, string poleId, string railId)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      if (!controller.Server_AssignGuidePoleToLine(poleId, railId, out var err))
      {
        SetStatus(err);
      }
      else
      {
        SetStatus(string.IsNullOrWhiteSpace(railId)
          ? "Cleared Guide Pole Rail ID."
          : $"Guide Pole bound to '{controller.Simulation.GetLineDisplayName(railId.Trim())}'.");
        _needsRebuild = true;
      }
    }
    else
    {
      // Optimistically apply locally so the panel updates immediately on the next frame,
      // then confirm via server snapshot RPC.
      if (!controller.Simulation.AssignGuidePoleToLine(poleId, railId, out var err))
      {
        SetStatus(err);
      }
      else
      {
        RailSystemRPC.RequestAssignGuidePoleToLine(poleId, railId);
        SetStatus(string.IsNullOrWhiteSpace(railId)
          ? "Cleared Guide Pole Rail ID."
          : $"Guide Pole bound to '{controller.Simulation.GetLineDisplayName(railId.Trim())}'.");
        _needsRebuild = true;
      }
    }
  }

  private void BuildCarControllerContent(RailNetworkController controller)
  {
    if (_contentRoot == null) return;
    if (!controller.Simulation.TryGetCar(_activeCarId, out var car) || car == null)
    {
      CreateLabel(_contentRoot, "Rail Car state unavailable.", 15);
      return;
    }

    var graph = controller.Simulation.Graph;
    RailStationData? cur = null;
    var hasStation = !string.IsNullOrEmpty(car.CurrentStationId) &&
                     graph.TryGetStation(car.CurrentStationId, out cur) && cur != null;
    var currentStationName = hasStation ? cur!.Name : "(Not docked to a station)";

    CreateLabel(_contentRoot, $"{car.Name}  |  Status: {car.Status}", 15, TextAnchor.MiddleLeft, Color.white);
    CreateLabel(_contentRoot, $"Station: {currentStationName}", 14, TextAnchor.MiddleLeft, Color.cyan);
    if (car.Status == RailCarStatus.Moving)
    {
      var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : DateTime.UtcNow.Ticks;
      var dwellSec = RailConfig.StationDwellSeconds?.Value ?? 5f;
      var destId = RailMotionTimeline.GetDestinationStationId(car);
      var destName = !string.IsNullOrEmpty(destId) && graph.TryGetStation(destId, out var destSt) && destSt != null
        ? destSt.Name
        : string.IsNullOrEmpty(destId)
          ? "Destination"
          : destId;
      var remaining = RailMotionTimeline.ComputeRemainingTripSeconds(car, graph, nowTicks, dwellSec);
      var etaText = RailMotionTimeline.FormatEta(remaining);
      var prefix = $"En Route -> {destName}  |  ETA: ";
      var etaLbl = CreateLabel(_contentRoot, $"{prefix}{etaText}", 15, TextAnchor.MiddleLeft,
        new Color(0.55f, 1f, 0.65f, 1f), true);
      _liveEtaBindings.Add(new LiveEtaBinding(etaLbl, car.CarId, null, prefix, string.Empty));
    }

    var eitrDisplay = car.OnboardStorageCapacity > 0f
      ? $"Eitr: {car.TotalAvailableEitr:F1}/{car.TotalEitrCapacity:F0} (Storage: {car.OnboardStorageEitr:F1}/{car.OnboardStorageCapacity:F0})"
      : $"Eitr: {car.OnboardEitr:F1}/{car.OnboardEitrCapacity:F0}";
    CreateLabel(_contentRoot, $"Wood Fuel: {car.LocalWoodFuel:F1}/{car.LocalWoodCapacity:F0}  |  {eitrDisplay}", 14,
      TextAnchor.MiddleLeft, Color.white);

    // Pinned tab bar for Rail Vehicle Controller
    if (_tabBarRoot != null)
    {
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Travel", _activeCarTab == CarTab.Travel, () =>
      {
        _activeCarTab = CarTab.Travel;
        RebuildContent(true);
      }));
      RegisterFocusable(CreateTabButton(_tabBarRoot, "Options", _activeCarTab == CarTab.Options, () =>
      {
        _activeCarTab = CarTab.Options;
        RebuildContent(true);
      }));
    }

    if (_activeCarTab == CarTab.Options)
    {
      // Persisted vehicle options
      CreateLabel(_contentRoot, "Vehicle Options (Persisted):", 15, TextAnchor.MiddleLeft,
        GUIManager.Instance.ValheimOrange);

      var carNameRow = CreateRow(_contentRoot);
      var carNameInput = CreateInputField(carNameRow, _carNameInput, "Vehicle Name", val => _carNameInput = val);
      RegisterFocusable(carNameInput);
      RegisterFocusable(CreateButton(carNameRow, "Save Name", () =>
      {
        if (!RailCarNaming.TryNormalizeRequestedName(_carNameInput, out var normalizedName))
        {
          SetError("Vehicle name cannot be empty.");
          return;
        }

        _carNameInput = normalizedName;
        ApplyCarRename(controller, car, normalizedName);
        SetSaved($"name={normalizedName}");
        RebuildContent(false);
      }, 110f));

      var damageToggle = CreateToggle(_contentRoot, "Disable Damage Colliders (Pass Through Safely)",
        car.DisableDamageColliders, val =>
        {
          ApplyCarSettings(controller, car.CarId, car.HeightOffset, car.UseMinHeight, car.MinHeight, val);
          SetStatus(val ? "Damage colliders disabled." : "Damage colliders enabled.");
        });
      RegisterFocusable(damageToggle);

      var alignRow = CreateRow(_contentRoot);
      CreateLabel(alignRow, $"Align To Line: {car.VerticalAlignMode}", 14);
      foreach (var mode in new[]
                 { RailVerticalAlignMode.Bottom, RailVerticalAlignMode.Center, RailVerticalAlignMode.Top })
      {
        var m = mode;
        RegisterFocusable(CreateButton(alignRow, m.ToString(),
          () => ApplyCarAlignment(controller, car.CarId, car.YawSmoothingSeconds, (int)m), 72f));
      }

      var smoothRow = CreateRow(_contentRoot);
      CreateLabel(smoothRow, $"Turn Smoothing: {car.YawSmoothingSeconds:F1}s", 14);
      RegisterFocusable(CreateButton(smoothRow, "-0.25",
        () => ApplyCarAlignment(controller, car.CarId, car.YawSmoothingSeconds - 0.25f, (int)car.VerticalAlignMode),
        60f));
      RegisterFocusable(CreateButton(smoothRow, "+0.25",
        () => ApplyCarAlignment(controller, car.CarId, car.YawSmoothingSeconds + 0.25f, (int)car.VerticalAlignMode),
        60f));

      var heightRow = CreateRow(_contentRoot);
      CreateLabel(heightRow, $"Height Offset: {car.HeightOffset:F1}m", 14);
      RegisterFocusable(CreateButton(heightRow, "-5m",
        () => ApplyCarSettings(controller, car.CarId, car.HeightOffset - 5f, car.UseMinHeight, car.MinHeight,
          car.DisableDamageColliders), 52f));
      RegisterFocusable(CreateButton(heightRow, "-1m",
        () => ApplyCarSettings(controller, car.CarId, car.HeightOffset - 1f, car.UseMinHeight, car.MinHeight,
          car.DisableDamageColliders), 52f));
      RegisterFocusable(CreateButton(heightRow, "+1m",
        () => ApplyCarSettings(controller, car.CarId, car.HeightOffset + 1f, car.UseMinHeight, car.MinHeight,
          car.DisableDamageColliders), 52f));
      RegisterFocusable(CreateButton(heightRow, "+5m",
        () => ApplyCarSettings(controller, car.CarId, car.HeightOffset + 5f, car.UseMinHeight, car.MinHeight,
          car.DisableDamageColliders), 52f));

      CreateLabel(_contentRoot,
        $"Vehicle Station Offset (Local X:{car.StationDockOffset.x:F1} Y:{car.StationDockOffset.y:F1} Z:{car.StationDockOffset.z:F1}):",
        14);
      var carDockRow = CreateRow(_contentRoot);
      RegisterFocusable(CreateButton(carDockRow, "X-1",
        () => ApplyCarDockOffset(controller, car.CarId, car.StationDockOffset + new Vector3(-1f, 0f, 0f)), 48f));
      RegisterFocusable(CreateButton(carDockRow, "X+1",
        () => ApplyCarDockOffset(controller, car.CarId, car.StationDockOffset + new Vector3(1f, 0f, 0f)), 48f));
      RegisterFocusable(CreateButton(carDockRow, "Y-1",
        () => ApplyCarDockOffset(controller, car.CarId, car.StationDockOffset + new Vector3(0f, -1f, 0f)), 48f));
      RegisterFocusable(CreateButton(carDockRow, "Y+1",
        () => ApplyCarDockOffset(controller, car.CarId, car.StationDockOffset + new Vector3(0f, 1f, 0f)), 48f));
      RegisterFocusable(CreateButton(carDockRow, "Z-1",
        () => ApplyCarDockOffset(controller, car.CarId, car.StationDockOffset + new Vector3(0f, 0f, -1f)), 48f));
      RegisterFocusable(CreateButton(carDockRow, "Z+1",
        () => ApplyCarDockOffset(controller, car.CarId, car.StationDockOffset + new Vector3(0f, 0f, 1f)), 48f));
      RegisterFocusable(CreateButton(carDockRow, "Reset", () => ApplyCarDockOffset(controller, car.CarId, Vector3.zero),
        58f));

      var minHeightToggle = CreateToggle(_contentRoot, $"Use Minimum Height ({car.MinHeight:F1}m)", car.UseMinHeight,
        val =>
        {
          var initialMin = val && Player.m_localPlayer != null && Mathf.Approximately(car.MinHeight, 0f)
            ? Mathf.Round(Player.m_localPlayer.transform.position.y)
            : car.MinHeight;
          ApplyCarSettings(controller, car.CarId, car.HeightOffset, val, initialMin, car.DisableDamageColliders);
        });
      RegisterFocusable(minHeightToggle);

      if (car.UseMinHeight)
      {
        var minRow = CreateRow(_contentRoot);
        CreateLabel(minRow, $"Min Height: {car.MinHeight:F1}m", 14);
        RegisterFocusable(CreateButton(minRow, "-5m",
          () => ApplyCarSettings(controller, car.CarId, car.HeightOffset, true, car.MinHeight - 5f,
            car.DisableDamageColliders), 52f));
        RegisterFocusable(CreateButton(minRow, "-1m",
          () => ApplyCarSettings(controller, car.CarId, car.HeightOffset, true, car.MinHeight - 1f,
            car.DisableDamageColliders), 52f));
        RegisterFocusable(CreateButton(minRow, "+1m",
          () => ApplyCarSettings(controller, car.CarId, car.HeightOffset, true, car.MinHeight + 1f,
            car.DisableDamageColliders), 52f));
        RegisterFocusable(CreateButton(minRow, "+5m",
          () => ApplyCarSettings(controller, car.CarId, car.HeightOffset, true, car.MinHeight + 5f,
            car.DisableDamageColliders), 52f));
      }

      return;
    }

    if (!hasStation)
    {
      var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
      var refPos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
      var hasRefPos = Player.m_localPlayer != null;

      CreateLabel(_contentRoot,
        $"Link / Dock to Nearby Station (Network '{car.SubscribedNetworkId}', max {maxDockDist:F0}m):", 15,
        TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
      var shownAny = false;
      foreach (var st in graph.Stations.Values)
      {
        if (!controller.Simulation.CanCarAccessStation(car, st.StationId)) continue;
        shownAny = true;
        var stCopy = st;
        var dist = hasRefPos ? Vector3.Distance(refPos, stCopy.Position) : 0f;
        var inRange = !hasRefPos ||
                      RailCarMovementDriverCore.IsWithinDockingRange(refPos, stCopy.Position, maxDockDist);

        if (inRange)
          RegisterFocusable(CreateButton(_contentRoot, $"Dock at {stCopy.Name} ({dist:F0}m)", () =>
          {
            RailSystemRPC.RequestDockCarToStation(car.CarId, stCopy.StationId);
            SetStatus($"Gliding smoothly to dock at {stCopy.Name}...");
          }));
        else
          CreateLabel(_contentRoot, $"  {stCopy.Name} — Too far to dock ({dist:F0}m / max {maxDockDist:F0}m)", 14,
            TextAnchor.MiddleLeft, new Color(0.75f, 0.75f, 0.75f, 1f));
      }

      if (!shownAny) CreateLabel(_contentRoot, "  (No stations on this subscribed network)", 14);
      return;
    }

    var ctrlRow = CreateRow(_contentRoot);
    RegisterFocusable(CreateButton(ctrlRow, "Stop", () =>
    {
      RailSystemRPC.RequestControl(car.CarId, RailControlAction.Stop);
      SetStatus("Stop requested.");
    }));
    RegisterFocusable(CreateButton(ctrlRow, "Continue / Next Station", () =>
    {
      RailSystemRPC.RequestControl(car.CarId, RailControlAction.ContinueNext);
      SetStatus("Continue requested.");
    }));

    // Schedule status note & direct interrupt on the vehicle controller
    var carSched = car.Schedule;
    if (carSched != null && carSched.Enabled && !carSched.ManualOverridePaused)
    {
      var schedRow = CreateRow(_contentRoot);
      CreateLabel(schedRow, $"Active Schedule: {carSched.Mode} ({carSched.LastStatusReason})", 13,
        TextAnchor.MiddleLeft, new Color(0.55f, 1f, 0.65f, 1f));
      RegisterFocusable(CreateButton(schedRow, "Interrupt Schedule", () =>
      {
        ApplyCarScheduleEnabled(controller, car.CarId, false);
        SetStatus("Schedule interrupted. Resume or edit at a Rail Station.");
      }, 150f));
    }

    CreateLabel(_contentRoot,
      "Tip: Configure automated schedules at any Rail Station (Schedules tab). Manual Stop/Dispatch pauses active schedules.",
      13, TextAnchor.MiddleLeft, new Color(0.8f, 0.8f, 0.85f, 1f));

    CreateLabel(_contentRoot, "Select Destination (Shortest-Time Route):", 15, TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange);
    var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
    var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
    var reachable = graph.GetReachableStations(car.CurrentStationId);

    var anyRoute = false;
    foreach (var targetId in reachable)
    {
      if (!controller.Simulation.CanCarAccessStation(car, targetId)) continue;
      if (!graph.TryGetStation(targetId, out var target) || target == null) continue;
      var itinerary = graph.FindShortestTimeItinerary(car.CurrentStationId, targetId, speed, dwell);
      if (!itinerary.IsValid) continue;

      anyRoute = true;
      var row = CreateRow(_contentRoot);
      CreateLabel(row,
        $"{target.Name} ({itinerary.Legs.Count} hop, {itinerary.TotalDistance:F0}m, ~{itinerary.TotalEstimatedSeconds:F0}s)",
        13);
      var destId = targetId;
      var destName = target.Name;
      RegisterFocusable(CreateButton(row, "Local", () =>
      {
        if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          if (!controller.Server_DispatchCar(car.CarId, destId, false, out var err))
            SetStatus(err);
          else
            SetStatus($"Local dispatch to {destName}.");
        }
        else
        {
          RailSystemRPC.RequestDispatch(car.CarId, destId, false);
          SetStatus($"Local dispatch to {destName}.");
        }
      }, 72f));
      RegisterFocusable(CreateButton(row, "Auto (Eitr)", () =>
      {
        if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          if (!controller.Server_DispatchCar(car.CarId, destId, true, out var err))
            SetStatus(err);
          else
            SetStatus($"Auto Eitr dispatch to {destName}.");
        }
        else
        {
          RailSystemRPC.RequestDispatch(car.CarId, destId, true);
          SetStatus($"Auto Eitr dispatch to {destName}.");
        }
      }, 95f));
    }

    if (!anyRoute) CreateLabel(_contentRoot, "  (No reachable stations on this network)", 14);
  }

  private void ResetScheduleSubEditors()
  {
    _editingConditionCarId = string.Empty;
    _editingConditionStopIndex = -1;
    _editingConditionIndex = -1;
    _editingConditionDraft = null;
    _conditionItemPicker.Reset(string.Empty, 10, 0);
    _editingDwellCarId = string.Empty;
    _editingDwellStopIndex = -1;
    _editingMinDwellInput = string.Empty;
    _editingMaxDwellInput = string.Empty;
    _editingRequireLogisticsIdle = true;
    _showSavedSchedulePresets = false;
  }

  private static string GetSchedulePresetsDirectory()
  {
    return Path.Combine(Paths.ConfigPath, "ValheimVehicles", "RailSchedules");
  }

  private void BeginEditCondition(string carId, int stopIndex, int conditionIndex, RailScheduleCondition? existing)
  {
    _editingConditionCarId = carId;
    _editingConditionStopIndex = stopIndex;
    _editingConditionIndex = conditionIndex;
    _editingConditionDraft = existing != null
      ? existing.Clone()
      : new RailScheduleCondition
      {
        Type = RailScheduleConditionType.TimeElapsed,
        DurationSeconds = 30f,
        ThresholdCount = 10,
        FillRatioThreshold = 0.95f,
        DayFractionStart = 0.20f,
        DayFractionEnd = 0.75f
      };

    _conditionItemPicker.Reset(
      _editingConditionDraft.ItemPrefabName,
      Math.Max(1, _editingConditionDraft.ThresholdCount),
      0);
    _editingDwellStopIndex = -1;
    _needsRebuild = true;
  }

  private void BuildCarScheduleEditor(RailNetworkController controller, RailCarState car)
  {
    if (_contentRoot == null) return;
    var schedule = car.Schedule ?? new RailPlatformSchedule();
    var graph = controller.Simulation.Graph;

    var statusColor = schedule.Enabled && !schedule.ManualOverridePaused
      ? new Color(0.55f, 1f, 0.65f, 1f)
      : Color.yellow;
    var statusLabel = string.IsNullOrEmpty(schedule.LastStatusReason)
      ? schedule.Enabled ? "Active" : "Inactive"
      : schedule.LastStatusReason;
    CreateLabel(_contentRoot, $"Schedule Status: {statusLabel}", 15, TextAnchor.MiddleLeft, statusColor);

    if (!controller.Simulation.LogisticsProvider.IsLogisticsAvailable)
      CreateLabel(_contentRoot, "Note: Logistics system inactive — item conditions will hold until enabled.", 13,
        TextAnchor.MiddleLeft, new Color(0.85f, 0.85f, 0.6f, 1f));

    // Enable/Pause + Copy/Paste/Presets toolbar
    var enableRow = CreateRow(_contentRoot);
    var toggleLabel = schedule.Enabled && !schedule.ManualOverridePaused
      ? "Pause Schedule"
      : "Enable / Resume Schedule";
    RegisterFocusable(CreateButton(enableRow, toggleLabel, () =>
    {
      var nextEnabled = !(schedule.Enabled && !schedule.ManualOverridePaused);
      ApplyCarScheduleEnabled(controller, car.CarId, nextEnabled);
      SetStatus(nextEnabled ? "Schedule enabled." : "Schedule paused.");
    }));
    RegisterFocusable(CreateButton(enableRow, "Copy Schedule", () =>
    {
      var json = RailScheduleSerializer.SerializeSchedule(schedule, car.Name, false);
      _copiedScheduleJson = json;
      GUIUtility.systemCopyBuffer = json;
      SetStatus($"Copied schedule ({schedule.Stops.Count} stops) to clipboard.", ToastSavedColor);
    }, 130f));
    RegisterFocusable(CreateButton(enableRow, "Paste Schedule", () =>
    {
      var raw = !string.IsNullOrWhiteSpace(GUIUtility.systemCopyBuffer)
        ? GUIUtility.systemCopyBuffer
        : _copiedScheduleJson;
      if (!RailScheduleSerializer.TryDeserializeSchedule(raw, out var pasted, out _, out var err))
      {
        SetError(err);
        return;
      }

      var unreachable = RailUIPanelLogic.CountUnreachableStops(
        pasted,
        stId => controller.Simulation.CanCarAccessStation(car, stId));
      ApplyCarSchedule(controller, car.CarId, pasted);
      ResetScheduleSubEditors();
      if (unreachable > 0)
        SetStatus(
          $"Pasted schedule ({pasted.Stops.Count} stops) — warning: {unreachable} stop(s) not reachable by this vehicle.",
          ToastDefaultColor);
      else
        SetSaved($"pasted={pasted.Stops.Count} stops");
    }, 130f));
    RegisterFocusable(CreateButton(enableRow, _showSavedSchedulePresets ? "Hide Presets" : "Presets", () =>
    {
      _showSavedSchedulePresets = !_showSavedSchedulePresets;
      _needsRebuild = true;
    }, 105f));

    if (_showSavedSchedulePresets) BuildSchedulePresetsSection(controller, car, schedule);

    var modeRow = CreateRow(_contentRoot);
    CreateLabel(modeRow, $"Mode: {schedule.Mode}", 14);
    RegisterFocusable(CreateButton(modeRow, "Timetable Loop", () =>
    {
      var updated = schedule.Clone();
      updated.Mode = RailScheduleMode.TimetableLoop;
      ApplyCarSchedule(controller, car.CarId, updated);
      SetSaved("mode=TimetableLoop");
    }, 130f));
    RegisterFocusable(CreateButton(modeRow, "Demand Shuttle", () =>
    {
      var updated = schedule.Clone();
      updated.Mode = RailScheduleMode.DemandShuttle;
      ApplyCarSchedule(controller, car.CarId, updated);
      SetSaved("mode=DemandShuttle");
    }, 130f));

    // Inline Condition Editor sub-view (replaces the old "New Condition Template" footer)
    if (_editingConditionDraft != null &&
        string.Equals(_editingConditionCarId, car.CarId, StringComparison.Ordinal) &&
        _editingConditionStopIndex >= 0 &&
        _editingConditionStopIndex < schedule.Stops.Count)
    {
      BuildInlineConditionEditor(controller, car, schedule, _editingConditionStopIndex);
      return;
    }

    CreateLabel(_contentRoot, $"Stops ({schedule.Stops.Count}):", 15, TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange);
    for (var i = 0; i < schedule.Stops.Count; i++)
    {
      var idx = i;
      var stop = schedule.Stops[idx];
      var stName = graph.TryGetStation(stop.StationId, out var st) && st != null ? st.Name : stop.StationId;
      var row = CreateRow(_contentRoot);
      CreateLabel(row,
        $"{idx + 1}. {stName} (Dwell {stop.MinDwellSeconds:F0}s-{stop.MaxDwellSeconds:F0}s, {stop.Combinator}, {stop.Conditions.Count} cond)",
        13);
      RegisterFocusable(CreateButton(row, "Dwell", () =>
      {
        if (_editingDwellStopIndex == idx && string.Equals(_editingDwellCarId, car.CarId, StringComparison.Ordinal))
        {
          _editingDwellStopIndex = -1;
        }
        else
        {
          _editingDwellCarId = car.CarId;
          _editingDwellStopIndex = idx;
          _editingMinDwellInput = stop.MinDwellSeconds.ToString("F0", CultureInfo.InvariantCulture);
          _editingMaxDwellInput = stop.MaxDwellSeconds.ToString("F0", CultureInfo.InvariantCulture);
          _editingRequireLogisticsIdle = stop.RequireLogisticsIdle;
        }

        _needsRebuild = true;
      }, 58f));
      RegisterFocusable(CreateButton(row, "+Cond", () => { BeginEditCondition(car.CarId, idx, -1, null); }, 64f));
      RegisterFocusable(CreateButton(row, "AND/OR", () =>
      {
        var updated = schedule.Clone();
        updated.Stops[idx].Combinator = updated.Stops[idx].Combinator == RailConditionCombinator.All
          ? RailConditionCombinator.Any
          : RailConditionCombinator.All;
        ApplyCarSchedule(controller, car.CarId, updated);
        SetSaved($"combinator={updated.Stops[idx].Combinator}");
      }, 72f));
      RegisterFocusable(CreateButton(row, "X", () =>
      {
        var updated = schedule.Clone();
        updated.Stops.RemoveAt(idx);
        ApplyCarSchedule(controller, car.CarId, updated);
        ResetScheduleSubEditors();
        SetSaved($"removedStop={stName}");
      }, 36f));

      if (_editingDwellStopIndex == idx && string.Equals(_editingDwellCarId, car.CarId, StringComparison.Ordinal))
        BuildInlineDwellEditor(controller, car, schedule, idx);

      for (var c = 0; c < stop.Conditions.Count; c++)
      {
        var cIdx = c;
        var cond = stop.Conditions[cIdx];
        var cRow = CreateRow(_contentRoot);
        var condDesc = RailUIPanelLogic.FormatConditionSummary(
          cond,
          stId => graph.TryGetStation(stId, out var refSt) && refSt != null ? refSt.Name : stId);
        CreateLabel(cRow, condDesc, 13, TextAnchor.MiddleLeft, new Color(0.85f, 0.92f, 1f, 1f));
        RegisterFocusable(CreateButton(cRow, "Edit", () => { BeginEditCondition(car.CarId, idx, cIdx, cond); }, 52f));
        RegisterFocusable(CreateButton(cRow, "Del", () =>
        {
          var updated = schedule.Clone();
          updated.Stops[idx].Conditions.RemoveAt(cIdx);
          ApplyCarSchedule(controller, car.CarId, updated);
          SetSaved($"deletedCond={cIdx}");
        }, 46f));
      }
    }

    CreateLabel(_contentRoot, "Add Station Stop:", 14, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
    foreach (var st in graph.Stations.Values)
    {
      if (!controller.Simulation.CanCarAccessStation(car, st.StationId)) continue;
      var stId = st.StationId;
      var stName = st.Name;
      RegisterFocusable(CreateButton(_contentRoot, $"+ Add Stop: {stName}", () =>
      {
        var updated = schedule.Clone();
        updated.Stops.Add(new RailScheduleStop
        {
          StationId = stId,
          MinDwellSeconds = RailConfig.DefaultScheduleMinDwellSeconds?.Value ?? 10f,
          MaxDwellSeconds = RailConfig.DefaultScheduleMaxDwellSeconds?.Value ?? 120f
        });
        ApplyCarSchedule(controller, car.CarId, updated);
        SetSaved($"addedStop={stName}");
      }));
    }
  }

  private void BuildInlineDwellEditor(
    RailNetworkController controller,
    RailCarState car,
    RailPlatformSchedule schedule,
    int stopIndex)
  {
    if (_contentRoot == null) return;
    var dwellRow = CreateRow(_contentRoot);
    CreateLabel(dwellRow, "  Min (s):", 13);
    CreateInputField(dwellRow, _editingMinDwellInput, "10", val => _editingMinDwellInput = val ?? "0");
    CreateLabel(dwellRow, "Max (s):", 13);
    CreateInputField(dwellRow, _editingMaxDwellInput, "120", val => _editingMaxDwellInput = val ?? "0");
    RegisterFocusable(CreateButton(dwellRow, _editingRequireLogisticsIdle ? "Idle: On" : "Idle: Off", () =>
    {
      _editingRequireLogisticsIdle = !_editingRequireLogisticsIdle;
      _needsRebuild = true;
    }, 84f));
    RegisterFocusable(CreateButton(dwellRow, "Save", () =>
    {
      if (!float.TryParse(_editingMinDwellInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var minDwell) ||
          !float.TryParse(_editingMaxDwellInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var maxDwell))
      {
        SetError("Dwell values must be valid numbers.");
        return;
      }

      var sanitized = RailUIPanelLogic.SanitizeDwellRange(minDwell, maxDwell);
      var updated = schedule.Clone();
      updated.Stops[stopIndex].MinDwellSeconds = sanitized.MinDwell;
      updated.Stops[stopIndex].MaxDwellSeconds = sanitized.MaxDwell;
      updated.Stops[stopIndex].RequireLogisticsIdle = _editingRequireLogisticsIdle;
      ApplyCarSchedule(controller, car.CarId, updated);
      _editingDwellStopIndex = -1;
      SetSaved($"dwell={sanitized.MinDwell:F0}s-{sanitized.MaxDwell:F0}s");
    }, 64f));
    RegisterFocusable(CreateButton(dwellRow, "Cancel", () =>
    {
      _editingDwellStopIndex = -1;
      _needsRebuild = true;
    }, 70f));
  }

  private void BuildInlineConditionEditor(
    RailNetworkController controller,
    RailCarState car,
    RailPlatformSchedule schedule,
    int stopIndex)
  {
    if (_contentRoot == null || _editingConditionDraft == null) return;
    var graph = controller.Simulation.Graph;
    var stop = schedule.Stops[stopIndex];
    var stName = graph.TryGetStation(stop.StationId, out var st) && st != null ? st.Name : stop.StationId;
    var actionHeader = _editingConditionIndex < 0 ? "Add Condition" : $"Edit Condition #{_editingConditionIndex + 1}";

    CreateLabel(_contentRoot, $"{actionHeader} — {stName}", 16, TextAnchor.MiddleLeft, Color.cyan);
    CreateLabel(_contentRoot, "1. Select Condition Type:", 14, TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange);

    var typeRow1 = CreateRow(_contentRoot);
    BuildConditionTypeButton(typeRow1, RailScheduleConditionType.TimeElapsed);
    BuildConditionTypeButton(typeRow1, RailScheduleConditionType.TimeOfDayWindow);
    BuildConditionTypeButton(typeRow1, RailScheduleConditionType.StationSupplyAvailable);
    BuildConditionTypeButton(typeRow1, RailScheduleConditionType.StationDemandActive);

    var typeRow2 = CreateRow(_contentRoot);
    BuildConditionTypeButton(typeRow2, RailScheduleConditionType.OnboardCargoAtLeast);
    BuildConditionTypeButton(typeRow2, RailScheduleConditionType.OnboardCargoEmpty);
    BuildConditionTypeButton(typeRow2, RailScheduleConditionType.OnboardCargoFull);

    CreateLabel(_contentRoot, $"2. Configure {RailUIPanelLogic.FormatConditionTypeLabel(_editingConditionDraft.Type)}:",
      14, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);

    switch (_editingConditionDraft.Type)
    {
      case RailScheduleConditionType.TimeElapsed:
      {
        var durRow = CreateRow(_contentRoot);
        CreateLabel(durRow, $"Duration: {_editingConditionDraft.DurationSeconds:F0}s", 14);
        RegisterFocusable(CreateButton(durRow, "-10s", () =>
        {
          _editingConditionDraft.DurationSeconds = Mathf.Max(0f, _editingConditionDraft.DurationSeconds - 10f);
          _needsRebuild = true;
        }, 56f));
        RegisterFocusable(CreateButton(durRow, "+10s", () =>
        {
          _editingConditionDraft.DurationSeconds += 10f;
          _needsRebuild = true;
        }, 56f));
        RegisterFocusable(CreateButton(durRow, "+30s", () =>
        {
          _editingConditionDraft.DurationSeconds += 30f;
          _needsRebuild = true;
        }, 56f));
        RegisterFocusable(CreateButton(durRow, "+60s", () =>
        {
          _editingConditionDraft.DurationSeconds += 60f;
          _needsRebuild = true;
        }, 56f));

        var inputRow = CreateRow(_contentRoot);
        CreateLabel(inputRow, "Exact Seconds:", 13);
        CreateInputField(
          inputRow,
          _editingConditionDraft.DurationSeconds.ToString("F0", CultureInfo.InvariantCulture),
          "Seconds (e.g. 30)",
          val =>
          {
            if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0f)
            {
              _editingConditionDraft.DurationSeconds = parsed;
              _needsRebuild = true;
            }
          });
        break;
      }

      case RailScheduleConditionType.TimeOfDayWindow:
      {
        var winRow = CreateRow(_contentRoot);
        CreateLabel(winRow, "Start (0.0-1.0):", 13);
        CreateInputField(
          winRow,
          _editingConditionDraft.DayFractionStart.ToString("F2", CultureInfo.InvariantCulture),
          "0.20",
          val =>
          {
            if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
              _editingConditionDraft.DayFractionStart = Mathf.Clamp01(parsed);
          });
        CreateLabel(winRow, "End (0.0-1.0):", 13);
        CreateInputField(
          winRow,
          _editingConditionDraft.DayFractionEnd.ToString("F2", CultureInfo.InvariantCulture),
          "0.75",
          val =>
          {
            if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
              _editingConditionDraft.DayFractionEnd = Mathf.Clamp01(parsed);
          });

        var presetRow = CreateRow(_contentRoot);
        RegisterFocusable(CreateButton(presetRow, "Dawn (0.00-0.25)", () =>
        {
          _editingConditionDraft.DayFractionStart = 0.00f;
          _editingConditionDraft.DayFractionEnd = 0.25f;
          _needsRebuild = true;
        }));
        RegisterFocusable(CreateButton(presetRow, "Day (0.20-0.75)", () =>
        {
          _editingConditionDraft.DayFractionStart = 0.20f;
          _editingConditionDraft.DayFractionEnd = 0.75f;
          _needsRebuild = true;
        }));
        RegisterFocusable(CreateButton(presetRow, "Dusk (0.75-0.90)", () =>
        {
          _editingConditionDraft.DayFractionStart = 0.75f;
          _editingConditionDraft.DayFractionEnd = 0.90f;
          _needsRebuild = true;
        }));
        RegisterFocusable(CreateButton(presetRow, "Night (0.85-0.15)", () =>
        {
          _editingConditionDraft.DayFractionStart = 0.85f;
          _editingConditionDraft.DayFractionEnd = 0.15f;
          _needsRebuild = true;
        }));
        break;
      }

      case RailScheduleConditionType.OnboardCargoFull:
      {
        var pct = Mathf.RoundToInt(Mathf.Clamp01(_editingConditionDraft.FillRatioThreshold) * 100f);
        var fillRow = CreateRow(_contentRoot);
        CreateLabel(fillRow, $"Fill Threshold: {pct}%", 14);
        RegisterFocusable(CreateButton(fillRow, "50%", () =>
        {
          _editingConditionDraft.FillRatioThreshold = 0.50f;
          _needsRebuild = true;
        }, 56f));
        RegisterFocusable(CreateButton(fillRow, "75%", () =>
        {
          _editingConditionDraft.FillRatioThreshold = 0.75f;
          _needsRebuild = true;
        }, 56f));
        RegisterFocusable(CreateButton(fillRow, "95%", () =>
        {
          _editingConditionDraft.FillRatioThreshold = 0.95f;
          _needsRebuild = true;
        }, 56f));
        RegisterFocusable(CreateButton(fillRow, "100%", () =>
        {
          _editingConditionDraft.FillRatioThreshold = 1.00f;
          _needsRebuild = true;
        }, 60f));
        break;
      }

      default:
      {
        // StationSupplyAvailable, StationDemandActive, OnboardCargoAtLeast, OnboardCargoEmpty
        if (RailUIPanelLogic.ConditionUsesReferenceStation(_editingConditionDraft.Type))
        {
          var refName = string.IsNullOrWhiteSpace(_editingConditionDraft.ReferenceStationId)
            ? $"Current Stop ({stName})"
            : graph.TryGetStation(_editingConditionDraft.ReferenceStationId, out var refSt) && refSt != null
              ? refSt.Name
              : _editingConditionDraft.ReferenceStationId;
          CreateLabel(_contentRoot, $"Target Station: {refName}", 13, TextAnchor.MiddleLeft, Color.white);
          var stRow = CreateRow(_contentRoot);
          RegisterFocusable(CreateButton(stRow, "Current Stop", () =>
          {
            _editingConditionDraft.ReferenceStationId = string.Empty;
            _needsRebuild = true;
          }, 120f));
          foreach (var candidate in graph.Stations.Values)
          {
            if (!controller.Simulation.CanCarAccessStation(car, candidate.StationId)) continue;
            var candId = candidate.StationId;
            var candName = candidate.Name;
            RegisterFocusable(CreateButton(stRow, candName, () =>
            {
              _editingConditionDraft.ReferenceStationId = candId;
              _needsRebuild = true;
            }, 115f));
          }
        }

        if (RailUIPanelLogic.ConditionUsesItemPicker(_editingConditionDraft.Type))
        {
          var usesThreshold = RailUIPanelLogic.ConditionUsesThreshold(_editingConditionDraft.Type);
          LogisticsItemPickerWidget.Build(
            _contentRoot,
            _conditionItemPicker,
            new LogisticsItemPickerWidget.PickerOptions
            {
              HeaderTitle = usesThreshold
                ? "Item & Threshold (Reused from Logistics Crate UI)"
                : "Optional Item Filter (Leave 'Any Item' for all cargo)",
              QuantityLabel = "Threshold",
              MinQuantity = 1,
              ShowQuantityControls = usesThreshold,
              ShowReserve = false,
              AllowAnyItem = true,
              OnChanged = () => _needsRebuild = true
            });
        }

        break;
      }
    }

    var saveRow = CreateRow(_contentRoot);
    RegisterFocusable(CreateButton(saveRow, "Save Condition", () =>
    {
      if (RailUIPanelLogic.ConditionUsesItemPicker(_editingConditionDraft.Type))
      {
        _editingConditionDraft.ItemPrefabName = _conditionItemPicker.SelectedItemPrefab;
        if (RailUIPanelLogic.ConditionUsesThreshold(_editingConditionDraft.Type))
          _editingConditionDraft.ThresholdCount = Math.Max(1, _conditionItemPicker.Quantity);
      }

      _editingConditionDraft.Normalize();
      var updated = schedule.Clone();
      if (_editingConditionIndex >= 0 && _editingConditionIndex < updated.Stops[stopIndex].Conditions.Count)
        updated.Stops[stopIndex].Conditions[_editingConditionIndex] = _editingConditionDraft.Clone();
      else
        updated.Stops[stopIndex].Conditions.Add(_editingConditionDraft.Clone());

      ApplyCarSchedule(controller, car.CarId, updated);
      ResetScheduleSubEditors();
      SetSaved($"cond={_editingConditionDraft.Type}");
    }));
    RegisterFocusable(CreateButton(saveRow, "Cancel", () =>
    {
      ResetScheduleSubEditors();
      _needsRebuild = true;
    }, 100f));
  }

  private void BuildConditionTypeButton(Transform parent, RailScheduleConditionType type)
  {
    if (_editingConditionDraft == null) return;
    var isSelected = _editingConditionDraft.Type == type;
    var label = RailUIPanelLogic.FormatConditionTypeLabel(type);
    var display = isSelected ? $"[ {label} ]" : label;
    var btn = CreateButton(parent, display, () =>
    {
      if (_editingConditionDraft == null) return;
      _editingConditionDraft.Type = type;
      _needsRebuild = true;
    });
    if (isSelected)
    {
      var img = btn.GetComponent<Image>();
      if (img != null) img.color = new Color(0.28f, 0.55f, 0.35f, 0.95f);
    }

    RegisterFocusable(btn);
  }

  private void BuildSchedulePresetsSection(
    RailNetworkController controller,
    RailCarState car,
    RailPlatformSchedule schedule)
  {
    if (_contentRoot == null) return;
    var dir = GetSchedulePresetsDirectory();
    CreateLabel(_contentRoot, "Saved Schedule Presets (JSON):", 14, TextAnchor.MiddleLeft, Color.cyan);

    var saveRow = CreateRow(_contentRoot);
    CreateInputField(saveRow, _schedulePresetNameInput, "Schedule preset name...",
      val => _schedulePresetNameInput = val ?? string.Empty);
    RegisterFocusable(CreateButton(saveRow, "Save Preset", () =>
    {
      if (!RailScheduleSerializer.SaveLocalPreset(dir, _schedulePresetNameInput, schedule, out _, out var err))
      {
        SetError(err);
        return;
      }

      _schedulePresetNameInput = string.Empty;
      SetSaved("presetSaved");
      _needsRebuild = true;
    }, 110f));

    var presets = RailScheduleSerializer.LoadLocalPresets(dir);
    if (presets.Count == 0)
    {
      CreateLabel(_contentRoot, "  (No saved schedule presets yet)", 13, TextAnchor.MiddleLeft, Color.gray);
      return;
    }

    for (var i = 0; i < presets.Count; i++)
    {
      var preset = presets[i];
      var pRow = CreateRow(_contentRoot);
      CreateLabel(pRow, $"  • {preset.Name} ({preset.Schedule.Mode}, {preset.Schedule.Stops.Count} stops)", 13);
      RegisterFocusable(CreateButton(pRow, "Load", () =>
      {
        var loaded = preset.Schedule.Clone();
        var unreachable = RailUIPanelLogic.CountUnreachableStops(
          loaded,
          stId => controller.Simulation.CanCarAccessStation(car, stId));
        ApplyCarSchedule(controller, car.CarId, loaded);
        ResetScheduleSubEditors();
        if (unreachable > 0)
          SetStatus($"Loaded '{preset.Name}' — warning: {unreachable} stop(s) not reachable by this vehicle.",
            ToastDefaultColor);
        else
          SetSaved($"loadedPreset={preset.Name}");
      }, 64f));
      RegisterFocusable(CreateButton(pRow, "Del", () =>
      {
        if (!RailScheduleSerializer.DeleteLocalPreset(preset.FilePath, out var err))
        {
          SetError(err);
          return;
        }

        SetSaved($"deletedPreset={preset.Name}");
        _needsRebuild = true;
      }, 48f));
    }
  }

  private static void ApplyCarSchedule(RailNetworkController controller, string carId, RailPlatformSchedule schedule)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateCarSchedule(carId, schedule);
    else
      RailSystemRPC.RequestUpdateCarSchedule(carId, schedule);
  }

  private static void ApplyCarScheduleEnabled(RailNetworkController controller, string carId, bool enabled)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_SetCarScheduleEnabled(carId, enabled);
    else
      RailSystemRPC.RequestSetCarScheduleEnabled(carId, enabled);
  }

  private static Button CreateTabButton(Transform parent, string label, bool isActive, Action onClick)
  {
    var display = isActive ? $"[ {label} ]" : label;
    var btn = CreateButton(parent, display, onClick);
    var img = btn.GetComponent<Image>();
    if (img != null && isActive) img.color = new Color(0.24f, 0.72f, 0.36f, 1f);
    var txt = btn.GetComponentInChildren<Text>();
    if (txt != null && isActive) txt.color = new Color(0.92f, 1f, 0.92f, 1f);
    return btn;
  }

  private static void ApplyStationDockOffset(RailNetworkController controller, string stationId, Vector3 dockOffset)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateStationDockOffset(stationId, dockOffset);
    else
      RailSystemRPC.RequestUpdateStationDockOffset(stationId, dockOffset);
  }

  private static void ApplyStationDockYawOffset(RailNetworkController controller, string stationId,
    float dockYawOffsetDegrees)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateStationDockYawOffset(stationId, dockYawOffsetDegrees);
    else
      RailSystemRPC.RequestUpdateStationDockYawOffset(stationId, dockYawOffsetDegrees);
  }

  private static void ApplyCarDockOffset(RailNetworkController controller, string carId, Vector3 dockOffset)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateCarDockOffset(carId, dockOffset);
    else
      RailSystemRPC.RequestUpdateCarDockOffset(carId, dockOffset);
  }

  private static void ApplyCarAlignment(RailNetworkController controller, string carId, float yawSmoothing,
    int alignMode)
  {
    yawSmoothing = Mathf.Clamp(yawSmoothing, 0f, 5f);
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateCarAlignment(carId, yawSmoothing, alignMode);
    else
      RailSystemRPC.RequestUpdateCarAlignment(carId, yawSmoothing, alignMode);
  }

  private static void ApplyCarRename(RailNetworkController controller, RailCarState car, string newName)
  {
    car.Name = newName;
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_RenameCar(car.CarId, newName);
    else
      RailSystemRPC.RequestRenameCar(car.CarId, newName);
  }

  private static void ApplyCarSettings(RailNetworkController controller, string carId, float heightOffset,
    bool useMinHeight, float minHeight, bool disableDamageColliders)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateCarSettings(carId, heightOffset, useMinHeight, minHeight, disableDamageColliders);
    else
      RailSystemRPC.RequestUpdateCarSettings(carId, heightOffset, useMinHeight, minHeight, disableDamageColliders);
  }

  private void ClearPendingScheduleOverride()
  {
    _pendingOverrideCarId = string.Empty;
    _pendingOverrideDestId = string.Empty;
    _pendingOverrideDestName = string.Empty;
    _pendingOverrideIsAuto = false;
  }

  private void DispatchVehicleFromStationUI(
    RailNetworkController controller,
    string carId,
    string carName,
    string destStationId,
    string destStationName,
    bool isAutoDispatch)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      if (!controller.Server_DispatchCar(carId, destStationId, isAutoDispatch, out var err))
        SetError(err);
      else
        SetSaved($"dispatched={carName}, to={destStationName}");
    }
    else
    {
      RailSystemRPC.RequestDispatch(carId, destStationId, isAutoDispatch);
      SetSaved($"dispatched={carName}, to={destStationName}");
    }
  }

  private static bool TryGetVehicleWorldPosition(RailCarState car, RailNetworkGraph graph, out Vector3 position)
  {
    position = Vector3.zero;
    if (car == null) return false;

    if ((car.ZdoUserId != 0 || car.ZdoId != 0) && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(new ZDOID(car.ZdoUserId, car.ZdoId));
      if (zdo != null && zdo.IsValid())
      {
        position = zdo.GetPosition();
        return true;
      }
    }

    if (!string.IsNullOrEmpty(car.CurrentStationId) &&
        graph.TryGetStation(car.CurrentStationId, out var st) &&
        st != null)
    {
      position = st.Position;
      return true;
    }

    return false;
  }

  private static readonly Color ToastDefaultColor = new(1f, 0.9f, 0.45f, 1f);
  private static readonly Color ToastErrorColor = new(1f, 0.35f, 0.35f, 1f);
  private static readonly Color ToastSavedColor = new(0.45f, 1f, 0.55f, 1f);

  private void SetStatus(string msg, Color? color = null)
  {
    _statusMessage = msg ?? string.Empty;
    if (_statusText != null)
    {
      _statusText.text = _statusMessage;
      _statusText.color = color ?? ToastDefaultColor;
    }
  }

  private void SetError(string message)
  {
    SetStatus(RailUIPanelLogic.FormatErrorToast(message), ToastErrorColor);
  }

  private void SetSaved(string? debugFields = null)
  {
#if DEBUG
    const bool isDebug = true;
#else
    const bool isDebug = false;
#endif
    SetStatus(RailUIPanelLogic.FormatSavedToast(debugFields, isDebug), ToastSavedColor);
  }

  private void RegisterFocusable(Selectable selectable)
  {
    if (selectable == null) return;
    var colors = selectable.colors;
    colors.selectedColor = new Color(1f, 0.78f, 0.28f, 1f);
    colors.highlightedColor = new Color(1f, 0.85f, 0.45f, 1f);
    selectable.colors = colors;
    _focusables.Add(selectable);
  }

  private void WireVerticalControllerNavigation()
  {
    for (var i = 0; i < _focusables.Count; i++)
    {
      var nav = new Navigation
      {
        mode = Navigation.Mode.Explicit,
        selectOnUp = i > 0 ? _focusables[i - 1] : _focusables[_focusables.Count - 1],
        selectOnDown = i < _focusables.Count - 1 ? _focusables[i + 1] : _focusables[0],
        selectOnLeft = i > 0 ? _focusables[i - 1] : _focusables[_focusables.Count - 1],
        selectOnRight = i < _focusables.Count - 1 ? _focusables[i + 1] : _focusables[0]
      };
      _focusables[i].navigation = nav;
    }
  }

  private static Transform CreateRow(Transform parent)
  {
    var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    row.transform.SetParent(parent, false);
    var hl = row.GetComponent<HorizontalLayoutGroup>();
    hl.spacing = 8f;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = false;
    hl.childForceExpandHeight = true;
    var le = row.GetComponent<LayoutElement>();
    le.preferredHeight = 40f;
    return row.transform;
  }

  private static Text CreateLabel(Transform parent, string text, int fontSize, TextAnchor align = TextAnchor.MiddleLeft,
    Color? color = null, bool bold = false)
  {
    var go = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement), typeof(Outline));
    go.transform.SetParent(parent, false);
    var lbl = go.GetComponent<Text>();
    lbl.text = text;
    lbl.font = bold ? GUIManager.Instance.AveriaSerifBold : GUIManager.Instance.AveriaSerif;
    lbl.fontSize = Mathf.Max(16, fontSize + 2);
    lbl.alignment = align;
    lbl.color = color ?? Color.white;
    lbl.horizontalOverflow = HorizontalWrapMode.Wrap;
    lbl.raycastTarget = false;

    var outline = go.GetComponent<Outline>();
    outline.effectColor = new Color(0f, 0f, 0f, 0.92f);
    outline.effectDistance = new Vector2(1.2f, -1.2f);

    var le = go.GetComponent<LayoutElement>();
    le.preferredHeight = lbl.fontSize + 12f;
    le.flexibleWidth = 1f;
    return lbl;
  }

  private static Button CreateButton(Transform parent, string label, Action onClick, float fixedWidth = 0f)
  {
    var btnGo = GUIManager.Instance.CreateButton(
      label,
      parent,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      fixedWidth > 0f ? fixedWidth : 220f,
      40f);

    var btnText = btnGo.GetComponentInChildren<Text>();
    if (btnText != null)
    {
      btnText.font = GUIManager.Instance.AveriaSerifBold;
      btnText.fontSize = 16;
      btnText.color = Color.white;
    }

    var le = btnGo.GetComponent<LayoutElement>() ?? btnGo.AddComponent<LayoutElement>();
    le.preferredHeight = 40f;
    if (fixedWidth > 0f)
    {
      le.minWidth = fixedWidth;
      le.preferredWidth = fixedWidth;
      le.flexibleWidth = 0f;
    }
    else
    {
      le.flexibleWidth = 1f;
    }

    var btn = btnGo.GetComponent<Button>();
    btn.onClick.AddListener(() => onClick());
    return btn;
  }

  private static Toggle CreateToggle(Transform parent, string label, bool initialValue, Action<bool> onChanged)
  {
    var row = CreateRow(parent);
    var toggleGo = GUIManager.Instance.CreateToggle(row, 32f, 32f);
    var le = toggleGo.GetComponent<LayoutElement>() ?? toggleGo.AddComponent<LayoutElement>();
    le.preferredWidth = 32f;
    le.preferredHeight = 32f;

    var toggle = toggleGo.GetComponent<Toggle>();
    toggle.isOn = initialValue;
    toggle.onValueChanged.AddListener(v => onChanged(v));

    CreateLabel(row, label, 16, TextAnchor.MiddleLeft, Color.white);
    return toggle;
  }

  private static InputField CreateInputField(Transform parent, string initialValue, string placeholder,
    Action<string> onChanged)
  {
    var inputGo = GUIManager.Instance.CreateInputField(
      parent,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      InputField.ContentType.Standard,
      placeholder,
      16,
      220f,
      40f);

    var bg = inputGo.GetComponent<Image>();
    if (bg != null) bg.color = new Color(0.12f, 0.12f, 0.15f, 1f);

    var le = inputGo.GetComponent<LayoutElement>() ?? inputGo.AddComponent<LayoutElement>();
    le.preferredHeight = 40f;
    le.flexibleWidth = 1f;

    var field = inputGo.GetComponent<InputField>();
    field.text = initialValue;
    if (field.textComponent != null)
    {
      field.textComponent.color = Color.white;
      field.textComponent.fontSize = 16;
    }

    field.onValueChanged.AddListener(v => onChanged(v));
    return field;
  }

  private static Dropdown CreateDropdown(Transform parent, List<string> options, int selectedIndex,
    Action<int> onChanged)
  {
    const float buttonHeight = RailUIPanelLogic.DropdownButtonHeight;
    const float itemHeight = RailUIPanelLogic.DropdownItemHeight;
    const int fontSize = RailUIPanelLogic.DropdownFontSize;

    var dropGo = GUIManager.Instance.CreateDropDown(
      parent,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      fontSize,
      420f,
      buttonHeight);

    var le = dropGo.GetComponent<LayoutElement>() ?? dropGo.AddComponent<LayoutElement>();
    le.preferredHeight = buttonHeight;
    le.flexibleWidth = 1f;

    var dropdown = dropGo.GetComponent<Dropdown>();
    dropdown.ClearOptions();
    dropdown.AddOptions(options);
    dropdown.SetValueWithoutNotify(Mathf.Clamp(selectedIndex, 0, Mathf.Max(0, options.Count - 1)));
    if (dropdown.captionText != null)
    {
      dropdown.captionText.fontSize = fontSize;
      dropdown.captionText.alignment = TextAnchor.MiddleLeft;
      dropdown.captionText.horizontalOverflow = HorizontalWrapMode.Wrap;
      dropdown.captionText.verticalOverflow = VerticalWrapMode.Truncate;
      dropdown.captionText.resizeTextForBestFit = true;
      dropdown.captionText.resizeTextMinSize = 14;
      dropdown.captionText.resizeTextMaxSize = fontSize;
    }

    if (dropdown.itemText != null)
    {
      dropdown.itemText.fontSize = fontSize;
      dropdown.itemText.alignment = TextAnchor.MiddleLeft;
      dropdown.itemText.horizontalOverflow = HorizontalWrapMode.Wrap;
      dropdown.itemText.verticalOverflow = VerticalWrapMode.Truncate;
      dropdown.itemText.resizeTextForBestFit = true;
      dropdown.itemText.resizeTextMinSize = 14;
      dropdown.itemText.resizeTextMaxSize = fontSize;
    }

    // Enlarge dropdown list template and each option's click hitbox so selecting items is easy.
    if (dropdown.template != null)
    {
      var templateHeight = RailUIPanelLogic.ComputeDropdownTemplateHeight(options.Count, itemHeight);
      dropdown.template.sizeDelta = new Vector2(dropdown.template.sizeDelta.x, templateHeight);

      var content = dropdown.template.Find("Viewport/Content") as RectTransform;
      if (content != null) content.sizeDelta = new Vector2(content.sizeDelta.x, itemHeight + 8f);

      var itemToggle = dropdown.template.GetComponentInChildren<Toggle>(true);
      if (itemToggle != null)
      {
        var itemRect = itemToggle.GetComponent<RectTransform>();
        if (itemRect != null) itemRect.sizeDelta = new Vector2(itemRect.sizeDelta.x, itemHeight);
      }
    }

    dropdown.onValueChanged.AddListener(idx => onChanged(idx));
    return dropdown;
  }

  private static RequirementConfig[] BuildRemotePoleRequirements(RequirementConfig[] unitReqs, int poleCount)
  {
    var list = new List<RequirementConfig>();
    if (poleCount <= 0) return Array.Empty<RequirementConfig>();

    if (unitReqs != null)
      for (var i = 0; i < unitReqs.Length; i++)
      {
        var req = unitReqs[i];
        if (req == null || req.Amount <= 0 || string.IsNullOrEmpty(req.Item)) continue;
        list.Add(new RequirementConfig
        {
          Item = req.Item,
          Amount = req.Amount * poleCount,
          Recover = req.Recover
        });
      }

    if (RailConfig.RequireEitrForRemoteGuidePoles?.Value ?? true)
    {
      var eitrPerPole = RailConfig.RemoteGuidePoleEitrCost?.Value ?? 1;
      if (eitrPerPole > 0)
        list.Add(new RequirementConfig
        {
          Item = "Eitr",
          Amount = eitrPerPole * poleCount,
          Recover = true
        });
    }

    return list.ToArray();
  }

  private static void SpawnRefundDropsAtPlayer(Player player, RequirementConfig[] requirements)
  {
    if (player == null || ObjectDB.instance == null || requirements == null) return;
    var dropOrigin = player.transform.position + Vector3.up * 1.2f;

    for (var i = 0; i < requirements.Length; i++)
    {
      var req = requirements[i];
      if (req == null || !req.Recover || req.Amount <= 0 || string.IsNullOrEmpty(req.Item)) continue;
      var itemPrefab = ObjectDB.instance.GetItemPrefab(req.Item);
      if (itemPrefab == null) continue;

      var remaining = req.Amount;
      var dropComponent = itemPrefab.GetComponent<ItemDrop>();
      var maxStack = dropComponent != null ? Mathf.Max(1, dropComponent.m_itemData.m_shared.m_maxStackSize) : 50;

      while (remaining > 0)
      {
        var stack = Mathf.Min(remaining, maxStack);
        var offset = new Vector3(UnityEngine.Random.Range(-0.5f, 0.5f), 0f, UnityEngine.Random.Range(-0.5f, 0.5f));
        var spawned = Instantiate(itemPrefab, dropOrigin + offset, Quaternion.identity);
        var spawnedDrop = spawned.GetComponent<ItemDrop>();
        if (spawnedDrop != null) spawnedDrop.m_itemData.m_stack = stack;
        remaining -= stack;
      }
    }
  }

  private static string FormatRequirementsSummary(RequirementConfig[] requirements)
  {
    if (requirements == null || requirements.Length == 0) return "Free";
    var parts = new List<string>(requirements.Length);
    for (var i = 0; i < requirements.Length; i++)
    {
      var req = requirements[i];
      if (req == null || req.Amount <= 0 || string.IsNullOrEmpty(req.Item)) continue;
      parts.Add($"{req.Amount} {req.Item}");
    }

    return parts.Count > 0 ? string.Join(", ", parts) : "Free";
  }

  private static bool TryConsumeRequirements(Player player, RequirementConfig[] requirements, out string missingSummary)
  {
    missingSummary = string.Empty;
    if (player.NoCostCheat() || requirements == null || requirements.Length == 0) return true;

    var inventory = player.GetInventory();
    if (inventory == null || ObjectDB.instance == null)
    {
      missingSummary = "Inventory unavailable";
      return false;
    }

    var resolved = new List<(string sharedName, int amount, string prefabName)>(requirements.Length);
    var missing = new List<string>();

    for (var i = 0; i < requirements.Length; i++)
    {
      var req = requirements[i];
      if (req == null || req.Amount <= 0 || string.IsNullOrEmpty(req.Item)) continue;

      var itemPrefab = ObjectDB.instance.GetItemPrefab(req.Item);
      var itemDrop = itemPrefab != null ? itemPrefab.GetComponent<ItemDrop>() : null;
      if (itemDrop == null)
      {
        missing.Add($"{req.Amount} {req.Item}");
        continue;
      }

      var sharedName = itemDrop.m_itemData.m_shared.m_name;
      var have = inventory.CountItems(sharedName);
      if (have < req.Amount)
        missing.Add($"{req.Amount - have} {req.Item}");
      else
        resolved.Add((sharedName, req.Amount, req.Item));
    }

    if (missing.Count > 0)
    {
      missingSummary = string.Join(", ", missing);
      return false;
    }

    for (var i = 0; i < resolved.Count; i++) inventory.RemoveItem(resolved[i].sharedName, resolved[i].amount);

    return true;
  }

  private static float SampleRouteGroundHeight(float x, float z)
  {
    if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(new Vector3(x, 0f, z), out var loadedHeight))
      return loadedHeight;

    if (WorldGenerator.instance != null) return WorldGenerator.instance.GetHeight(x, z);

    if (ZoneSystem.instance != null) return ZoneSystem.instance.GetGroundHeight(new Vector3(x, 0f, z));

    return float.NaN;
  }

  private static List<Vector3> CollectOrderedWorldGuidePoles(Vector3 fromPos, Vector3 toPos)
  {
    var dir = toPos - fromPos;
    var lengthSq = Mathf.Max(0.01f, dir.sqrMagnitude);
    var scored = new List<(float proj, Vector3 pos)>();

    for (var i = 0; i < RailGuidePoleComponent.ActivePoles.Count; i++)
    {
      var pole = RailGuidePoleComponent.ActivePoles[i];
      if (pole == null) continue;
      var pos = pole.transform.position;
      var t = Vector3.Dot(pos - fromPos, dir) / lengthSq;
      if (t > 0.02f && t < 0.98f) scored.Add((t, pos));
    }

    scored.Sort((a, b) => a.proj.CompareTo(b.proj));
    var result = new List<Vector3>(scored.Count);
    for (var i = 0; i < scored.Count; i++) result.Add(scored[i].pos);
    return result;
  }
}