using System;
using System.Collections.Generic;
using System.Globalization;
using ValheimVehicles.UI.State;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.SharedScripts.VehicleGui;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.UI;

/// <summary>
/// Standalone Vehicle Station uGUI panel hosted by <c>VehicleCore</c> when
/// <c>zolantris.VehicleRails</c> (and its <c>RailUIPanel</c>) is not installed.
/// Provides station Overview (rename, power status, dock offset/rotation, Vehicle Panel shortcut)
/// and automatically exposes the <c>Builder</c> tab when <c>zolantris.VehicleTools</c> is installed.
/// </summary>
public sealed class VehicleStationUIPanel : MonoBehaviour
{
  public enum StationTab
  {
    Overview = 0,
    Vehicles = 1,
    Builder = 2
  }

  private const int PanelSortingOrder = 520;
  private const float ReferenceCanvasWidth = 1920f;
  private const float ReferenceCanvasHeight = 1080f;
  private const float DefaultPanelWidth = 860f;
  private const float DefaultPanelHeight = 640f;
  private const string CanvasName = "ValheimVehicles_VehicleStationUIPanel_Canvas";
  private const string PanelName = "ValheimVehicles_VehicleStationPanel";

  private static readonly Color StatusBarColor = new(0.07f, 0.06f, 0.05f, 0.96f);
  private static readonly Color InputBgColor = new(0.10f, 0.09f, 0.08f, 0.95f);

  private static VehicleStationUIPanel? _instance;
  public static VehicleStationUIPanel? Instance => _instance;

  public static VehicleStationUIPanel EnsureInstance()
  {
    if (_instance != null) return _instance;
    var go = new GameObject("ValheimVehicles_VehicleStationUIPanel");
    DontDestroyOnLoad(go);
    _instance = go.AddComponent<VehicleStationUIPanel>();
    return _instance;
  }

  internal static void ResetInstanceForTests()
  {
    if (_instance != null)
    {
      var existing = _instance;
      _instance = null;
      Destroy(existing.gameObject);
    }
  }

  // Thin Valheim platform integration boundaries (overridable in headless NUnity tests).
  internal Func<bool>? IsGamepadActiveProvider;
  internal Func<string, bool>? GetJoyButtonDownProvider;
  internal Func<bool>? IsConsoleVisibleProvider;
  internal Func<KeyCode, bool>? GetKeyDownProvider;
  internal Action<bool>? BlockInputProvider;
  internal Func<Transform, GameObject?>? WoodpanelFactoryProvider;
  internal Action? OpenVehiclePanelProvider;
  internal Action<int>? OpenDockedVehiclePanelProvider;
  internal Func<float>? UnscaledTimeProvider;

  private VehicleGuiWidgets? _widgetsBacking;
  private VehicleGuiWidgets Widgets => _widgetsBacking ??= new VehicleGuiWidgets(
    () => GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : null);

  private GameObject? _canvasRoot;
  private GameObject? _panelRoot;
  private Transform? _tabBarRoot;
  private Transform? _contentRoot;
  private Text? _titleText;
  private Text? _statusText;

  private bool _isOpen;
  private bool _isBlockingInput;
  private bool _needsRebuild;
  private int _openedFrame = -1;
  private IFabricationService? _subscribedFabricationService;
  private StationTab _activeTab = StationTab.Overview;
  private string _activeStationId = string.Empty;
  private string _stationNameInput = string.Empty;
  private string _dockOffsetXInput = "0";
  private string _dockOffsetYInput = "0";
  private string _dockOffsetZInput = "0";
  private string _dockChannelsInput = StationDockConstants.DefaultDockChannel;
  private string _statusMessage = string.Empty;
  private Color _statusColor = Color.white;
  private readonly GuiListState _vehiclesListState = new();
  private StationDockSortField _vehiclesSortField = StationDockSortField.Distance;
  private Transform? _vehiclesRowsRoot;

  public bool IsOpen => _isOpen;
  public StationTab ActiveTab => _activeTab;
  public string ActiveStationId => _activeStationId;
  public GameObject? CanvasRoot => _canvasRoot;
  public GameObject? PanelRoot => _panelRoot;
  public string StatusMessage => _statusMessage;

  private static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  private void OnEnable()
  {
    SubscribeFabricationService(FabricationServiceRegistry.Current);
    FabricationServiceRegistry.OnServiceChanged += SubscribeFabricationService;
  }

  private void OnDisable()
  {
    FabricationServiceRegistry.OnServiceChanged -= SubscribeFabricationService;
    UnsubscribeFabricationService();
    SetInputBlockState(false);
  }

  private void OnDestroy()
  {
    FabricationServiceRegistry.OnServiceChanged -= SubscribeFabricationService;
    UnsubscribeFabricationService();
    SetInputBlockState(false);
    if (_canvasRoot != null)
    {
      Destroy(_canvasRoot);
      _canvasRoot = null;
      _panelRoot = null;
    }

    if (_instance == this)
    {
      _instance = null;
    }
  }

  private void SubscribeFabricationService(IFabricationService service)
  {
    UnsubscribeFabricationService();
    _subscribedFabricationService = service;
    _subscribedFabricationService.OnStationStateChanged += HandleFabricationStateChanged;
  }

  private void UnsubscribeFabricationService()
  {
    if (_subscribedFabricationService == null) return;
    _subscribedFabricationService.OnStationStateChanged -= HandleFabricationStateChanged;
    _subscribedFabricationService = null;
  }

  private void HandleFabricationStateChanged(string stationId)
  {
    if (_isOpen &&
        _activeTab == StationTab.Builder &&
        string.Equals(stationId, _activeStationId, StringComparison.Ordinal) &&
        FabricationServiceRegistry.Current.ShouldRefreshBuilderTab(stationId, true, GetUnscaledTime()))
    {
      _needsRebuild = true;
    }
  }

  private void Update()
  {
    if (!_isOpen) return;

    if (Time.frameCount > _openedFrame && !IsConsoleVisible())
    {
      if (IsKeyDown(KeyCode.Escape) || (IsGamepadActive() && IsJoyButtonDown("JoyButtonB")))
      {
        ClosePanel();
        return;
      }
    }

    if (_needsRebuild)
    {
      _needsRebuild = false;
      RebuildContent();
    }
  }

  public void OpenForStation(string stationId)
  {
    if (string.IsNullOrWhiteSpace(stationId)) return;

    EnsurePanelBuilt();
    if (_panelRoot == null) return;

    _activeStationId = stationId;
    _activeTab = StationTab.Overview;
    _needsRebuild = false;
    _statusMessage = string.Empty;
    _statusColor = Color.white;
    _vehiclesListState.Reset(sortAscending: true);
    _vehiclesSortField = StationDockSortField.Distance;
    SyncInputsFromStation(stationId);

    _isOpen = true;
    _openedFrame = Time.frameCount;

    if (_canvasRoot != null && !_canvasRoot.activeSelf)
    {
      _canvasRoot.SetActive(true);
    }

    _panelRoot.SetActive(true);
    _panelRoot.transform.SetAsLastSibling();
    ClampPanelToParentBounds((RectTransform)_panelRoot.transform);
    SetInputBlockState(true);
    RebuildContent();
  }

  public void ClosePanel()
  {
    _isOpen = false;
    _needsRebuild = false;
    _activeTab = StationTab.Overview;
    _vehiclesListState.Reset(sortAscending: true);
    _vehiclesSortField = StationDockSortField.Distance;
    FabricationServiceRegistry.Current.ClearScrapHighlight();
    FabricationServiceRegistry.Current.ResetBuilderSnapshotTracker();

    if (_panelRoot != null)
    {
      _panelRoot.SetActive(false);
    }

    SetInputBlockState(false);
  }

  public void SwitchTab(StationTab tab)
  {
    if (tab == StationTab.Builder && !FabricationServiceRegistry.IsFabricationActive)
    {
      tab = StationTab.Overview;
    }

    if (_activeTab == tab) return;
    if (_activeTab == StationTab.Builder)
    {
      FabricationServiceRegistry.Current.ClearScrapHighlight();
    }

    _activeTab = tab;
    RebuildContent();
  }

  private void SyncInputsFromStation(string stationId)
  {
    if (VehicleStationComponent.ActiveById.TryGetValue(stationId, out var station) && station != null)
    {
      _stationNameInput = station.StationName;
      _dockChannelsInput = station.DockChannels;
      SyncDockOffsetInputs(station.DockOffset);
      return;
    }

    _stationNameInput = string.Empty;
    _dockChannelsInput = StationDockConstants.DefaultDockChannel;
    SyncDockOffsetInputs(RailServiceRegistry.Current.DefaultStationDockOffset);
  }

  private void SyncDockOffsetInputs(Vector3 offset)
  {
    _dockOffsetXInput = FormatOffsetComponent(offset.x);
    _dockOffsetYInput = FormatOffsetComponent(offset.y);
    _dockOffsetZInput = FormatOffsetComponent(offset.z);
  }

  internal static string FormatOffsetComponent(float value)
  {
    return value.ToString("0.##", CultureInfo.InvariantCulture);
  }

  internal static bool TryParseDockOffset(string rawX, string rawY, string rawZ, out Vector3 parsed)
  {
    parsed = Vector3.zero;
    if (!TryParseFiniteFloat(rawX, out var x) ||
        !TryParseFiniteFloat(rawY, out var y) ||
        !TryParseFiniteFloat(rawZ, out var z))
    {
      return false;
    }

    parsed = new Vector3(x, y, z);
    return true;
  }

  private static bool TryParseFiniteFloat(string? raw, out float value)
  {
    value = 0f;
    if (string.IsNullOrWhiteSpace(raw)) return false;
    if (!float.TryParse(raw!.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
    {
      return false;
    }

    return !float.IsNaN(value) && !float.IsInfinity(value);
  }

  private void EnsurePanelBuilt()
  {
    if (_panelRoot != null && _canvasRoot != null) return;

    if (_canvasRoot == null)
    {
      _canvasRoot = new GameObject(CanvasName, typeof(RectTransform));
      DontDestroyOnLoad(_canvasRoot);

      var canvasRt = (RectTransform)_canvasRoot.transform;
      canvasRt.anchorMin = Vector2.zero;
      canvasRt.anchorMax = Vector2.zero;
      canvasRt.pivot = new Vector2(0.5f, 0.5f);
      canvasRt.sizeDelta = new Vector2(ReferenceCanvasWidth, ReferenceCanvasHeight);

      var canvas = _canvasRoot.AddComponent<Canvas>();
      canvas.renderMode = RenderMode.ScreenSpaceOverlay;
      canvas.sortingOrder = PanelSortingOrder;

      var scaler = _canvasRoot.AddComponent<CanvasScaler>();
      scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
      scaler.referenceResolution = new Vector2(ReferenceCanvasWidth, ReferenceCanvasHeight);
      scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
      scaler.matchWidthOrHeight = 1f;

      _canvasRoot.AddComponent<GraphicRaycaster>();
    }

    if (WoodpanelFactoryProvider != null)
    {
      _panelRoot = WoodpanelFactoryProvider(_canvasRoot.transform);
    }
    else if (GUIManager.Instance != null)
    {
      _panelRoot = GUIManager.Instance.CreateWoodpanel(
        _canvasRoot.transform,
        new Vector2(0.5f, 0.5f),
        new Vector2(0.5f, 0.5f),
        Vector2.zero,
        DefaultPanelWidth,
        DefaultPanelHeight,
        false);
    }

    if (_panelRoot == null)
    {
      _panelRoot = new GameObject(PanelName, typeof(RectTransform), typeof(Image));
      _panelRoot.transform.SetParent(_canvasRoot.transform, false);
      var fallbackRt = (RectTransform)_panelRoot.transform;
      fallbackRt.sizeDelta = new Vector2(DefaultPanelWidth, DefaultPanelHeight);
    }

    _panelRoot.name = PanelName;
    var rect = (RectTransform)_panelRoot.transform;
    rect.anchorMin = new Vector2(0.5f, 0.5f);
    rect.anchorMax = new Vector2(0.5f, 0.5f);
    rect.pivot = new Vector2(0.5f, 0.5f);
    rect.anchoredPosition = Vector2.zero;

    var background = _panelRoot.GetComponent<Image>();
    if (background != null)
    {
      background.color = VehicleGuiWidgets.PanelColor;
      background.raycastTarget = true;
    }

    var layout = _panelRoot.GetComponent<VerticalLayoutGroup>() ?? _panelRoot.AddComponent<VerticalLayoutGroup>();
    layout.padding = new RectOffset(16, 16, 16, 16);
    layout.spacing = 10f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;

    BuildHeader(_panelRoot.transform);
    BuildTabBar(_panelRoot.transform);
    BuildBody(_panelRoot.transform);
    BuildStatusBar(_panelRoot.transform);

    PanelDragHandle.Attach(_panelRoot, rect);
    PanelResizeHandle.Attach(rect, new Vector2(640f, 460f), new Vector2(1500f, 920f));
    _panelRoot.SetActive(false);
  }

  private void BuildHeader(Transform parent)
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

    _titleText = Widgets.CreateText(
      header.transform,
      ResolveText(ModTranslations.RailUI_TitleStation, "Vehicle Station"),
      20,
      VehicleGuiWidgets.HeadingColor);
    var titleLe = _titleText.gameObject.AddComponent<LayoutElement>();
    titleLe.flexibleWidth = 1f;
    titleLe.minHeight = 40f;

    Widgets.CreateButton(
      header.transform,
      ResolveText(ModTranslations.RailUI_CloseButton, "Close (ESC / B)"),
      180f,
      ClosePanel,
      true,
      true);
  }

  private void BuildTabBar(Transform parent)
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
    hl.childForceExpandWidth = false;
    hl.childForceExpandHeight = false;

    _tabBarRoot = bar.transform;
  }

  private void BuildBody(Transform parent)
  {
    var body = new GameObject("Body", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
    body.transform.SetParent(parent, false);
    body.GetComponent<Image>().color = VehicleGuiWidgets.BodyColor;
    var bodyLe = body.GetComponent<LayoutElement>();
    bodyLe.flexibleWidth = 1f;
    bodyLe.flexibleHeight = 1f;
    bodyLe.minHeight = 260f;

    var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
    viewport.transform.SetParent(body.transform, false);
    viewport.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
    var viewportRt = (RectTransform)viewport.transform;
    VehicleGuiWidgets.StretchRect(viewportRt, 0f, 0f);

    var content = new GameObject(
      "Content",
      typeof(RectTransform),
      typeof(VerticalLayoutGroup),
      typeof(ContentSizeFitter));
    content.transform.SetParent(viewport.transform, false);
    var contentRt = (RectTransform)content.transform;
    contentRt.anchorMin = new Vector2(0f, 1f);
    contentRt.anchorMax = new Vector2(1f, 1f);
    contentRt.pivot = new Vector2(0.5f, 1f);
    contentRt.anchoredPosition = Vector2.zero;
    contentRt.sizeDelta = Vector2.zero;

    var vl = content.GetComponent<VerticalLayoutGroup>();
    vl.padding = new RectOffset(14, 14, 14, 14);
    vl.spacing = 10f;
    vl.childControlWidth = true;
    vl.childControlHeight = true;
    vl.childForceExpandWidth = true;
    vl.childForceExpandHeight = false;

    var fitter = content.GetComponent<ContentSizeFitter>();
    fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

    var scroll = body.GetComponent<ScrollRect>();
    scroll.viewport = viewportRt;
    scroll.content = contentRt;
    scroll.horizontal = false;
    scroll.vertical = true;
    scroll.scrollSensitivity = 32f;

    _contentRoot = content.transform;
  }

  private void BuildStatusBar(Transform parent)
  {
    var bar = new GameObject("StatusBar", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    bar.transform.SetParent(parent, false);
    bar.GetComponent<Image>().color = StatusBarColor;
    var le = bar.GetComponent<LayoutElement>();
    le.minHeight = 36f;
    le.preferredHeight = 36f;
    le.flexibleHeight = 0f;

    var hl = bar.GetComponent<HorizontalLayoutGroup>();
    hl.padding = new RectOffset(12, 12, 4, 4);
    hl.childAlignment = TextAnchor.MiddleLeft;
    hl.childControlWidth = true;
    hl.childControlHeight = true;
    hl.childForceExpandWidth = true;
    hl.childForceExpandHeight = false;

    _statusText = Widgets.CreateText(bar.transform, string.Empty, 16, Color.white);
  }

  public void RebuildContent()
  {
    if (_contentRoot == null || _tabBarRoot == null) return;

    ClearChildren(_tabBarRoot);
    ClearChildren(_contentRoot);

    var hasFabrication = FabricationServiceRegistry.IsFabricationActive;
    if (_activeTab == StationTab.Builder && !hasFabrication)
    {
      _activeTab = StationTab.Overview;
    }

    Widgets.CreateSubTabButton(
      _tabBarRoot,
      ResolveText(ModTranslations.RailUI_TabOverview, "Overview"),
      _activeTab == StationTab.Overview,
      () => SwitchTab(StationTab.Overview));

    Widgets.CreateSubTabButton(
      _tabBarRoot,
      ResolveText(ModTranslations.StationUI_TabVehicles, "Vehicles"),
      _activeTab == StationTab.Vehicles,
      () => SwitchTab(StationTab.Vehicles));

    if (hasFabrication)
    {
      Widgets.CreateSubTabButton(
        _tabBarRoot,
        ResolveText(ModTranslations.RailUI_TabBuilder, "Builder"),
        _activeTab == StationTab.Builder,
        () => SwitchTab(StationTab.Builder));
    }

    var hasStation = VehicleStationComponent.ActiveById.TryGetValue(_activeStationId, out var station) && station != null;
    if (_titleText != null)
    {
      var baseTitle = ResolveText(ModTranslations.RailUI_TitleStation, "Vehicle Station");
      _titleText.text = hasStation ? $"{baseTitle} — {station!.StationName}" : baseTitle;
    }

    if (!hasStation)
    {
      Widgets.CreateWrappedText(
        _contentRoot,
        ResolveText(ModTranslations.StationUI_ErrorStationUnavailable, "Station is no longer available."),
        16,
        VehicleGuiWidgets.ErrorColor);
      ApplyStatusText();
      return;
    }

    if (_activeTab == StationTab.Builder)
    {
      FabricationServiceRegistry.Current.BuildStationBuilderTab(
        _contentRoot,
        _activeStationId,
        () => _needsRebuild = true,
        SetStatus);
      ApplyStatusText();
      return;
    }

    if (_activeTab == StationTab.Vehicles)
    {
      BuildVehiclesTab(station!);
      ApplyStatusText();
      return;
    }

    BuildOverviewTab(station!);
    ApplyStatusText();
  }

  private void BuildVehiclesTab(VehicleStationComponent station)
  {
    if (_contentRoot == null) return;
    _vehiclesRowsRoot = null;

    var sortFieldLabel = _vehiclesSortField == StationDockSortField.Distance
      ? ResolveText(ModTranslations.DockUI_SortDistance, "Sort: Distance")
      : ResolveText(ModTranslations.DockUI_SortName, "Sort: Name");

    var sortRow = VehicleGuiWidgets.CreateRow(_contentRoot);
    Widgets.CreateButton(
      sortRow,
      sortFieldLabel,
      160f,
      () =>
      {
        _vehiclesSortField = _vehiclesSortField == StationDockSortField.Distance
          ? StationDockSortField.Name
          : StationDockSortField.Distance;
        RebuildContent();
      },
      true,
      true);

    VehicleGuiListComponent.CreateListControls(
      _contentRoot,
      _vehiclesListState,
      sortFieldLabel,
      ResolveText(ModTranslations.StationUI_SearchVehiclesPlaceholder, "Search vehicles..."),
      () => RebuildVehicleRows(station));

    var rowsObj = new GameObject("StationVehicleRows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    rowsObj.transform.SetParent(_contentRoot, false);
    var vl = rowsObj.GetComponent<VerticalLayoutGroup>();
    vl.spacing = 6f;
    vl.childControlWidth = true;
    vl.childControlHeight = true;
    vl.childForceExpandWidth = true;
    vl.childForceExpandHeight = false;
    rowsObj.GetComponent<LayoutElement>().flexibleWidth = 1f;
    _vehiclesRowsRoot = rowsObj.transform;

    RebuildVehicleRows(station);
  }

  private void RebuildVehicleRows(VehicleStationComponent station)
  {
    if (_vehiclesRowsRoot == null) return;
    ClearChildren(_vehiclesRowsRoot);

    var isAdmin = LocalAdminPermission.IsLocalPlayerAdmin(SynchronizationManagerAdminProvider.Instance);
    var allCandidates = VehicleDockController.BuildStationVehicleCandidates(station, DockingConfig.DockRangeMeters);
    var visibleCandidates = new List<StationDockCandidate>(allCandidates.Count);
    for (var i = 0; i < allCandidates.Count; i++)
    {
      var c = allCandidates[i];
      if (!StationDockQueryCore.IsStationVehicleVisibleInCurrentScope(c, currentScopeOnly: false, isAdmin: isAdmin))
      {
        continue;
      }

      if (!c.IsChannelCompatible && !c.IsDockedHere && isAdmin)
      {
        c.StatusBadge = StationDockQueryCore.FormatAdminChannelMismatchBadge(c.DockChannels);
      }

      visibleCandidates.Add(c);
    }

    var filtered = StationDockListCore.FilterAndSort(visibleCandidates, _vehiclesListState, _vehiclesSortField);

    if (filtered.Count == 0)
    {
      Widgets.CreateWrappedText(
        _vehiclesRowsRoot,
        ResolveText(ModTranslations.StationUI_NoVehiclesFound, "No vehicles found."),
        16,
        VehicleGuiWidgets.ParagraphColor);
      return;
    }

    var requireClamp = DockingConfig.IsDockClampRequiredOnVehicle;
    for (var i = 0; i < filtered.Count; i++)
    {
      var candidate = filtered[i];
      var row = VehicleGuiListComponent.CreateHorizontalRow(_vehiclesRowsRoot, 44f);
      var distText = string.Format(CultureInfo.InvariantCulture, "{0:0}m", Mathf.Max(0f, candidate.DistanceMeters));
      var variant = string.IsNullOrWhiteSpace(candidate.VariantLabel) ? "Vehicle" : candidate.VariantLabel;
      var info = $"{candidate.DisplayName} [{variant}] — {distText} — {candidate.StatusBadge}";
      var infoColor = candidate.IsDockedHere
        ? VehicleGuiWidgets.SuccessColor
        : candidate.IsInRange
          ? Color.white
          : VehicleGuiWidgets.ParagraphColor;
      var label = Widgets.CreateText(row, info, 16, infoColor);
      label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

      VehicleGuiListComponent.AddActionSpacer(row);

      var vehicleId = candidate.VehiclePersistentId;
      var vehicleName = candidate.DisplayName;
      if (candidate.IsDockedHere)
      {
        Widgets.CreateButton(
          row,
          ResolveText(ModTranslations.DockUI_UndockButton, "Undock"),
          110f,
          () =>
          {
            if (VehicleDockController.TryUndockVehicleFromStation(vehicleId, out var errorReason))
            {
              SetSaved($"undocked={vehicleName}");
              RebuildContent();
            }
            else
            {
              SetError(errorReason);
            }
          },
          true,
          true);

        Widgets.CreateButton(
          row,
          ResolveText(ModTranslations.DockUI_UndockAndExitButton, "Undock & Exit"),
          145f,
          () =>
          {
            if (VehicleDockController.TryUndockAndExitVehicleFromStation(vehicleId, out var errorReason))
            {
              SetSaved($"undockExit={vehicleName}");
              RebuildContent();
            }
            else
            {
              SetError(errorReason);
            }
          },
          true,
          true);
      }
      else if (StationDockQueryCore.CanStationDockCandidate(candidate, requireClamp))
      {
        Widgets.CreateButton(
          row,
          ResolveText(ModTranslations.StationUI_DockHereButton, "Dock Here"),
          120f,
          () =>
          {
            if (VehicleDockController.TryDockVehicleAtStation(vehicleId, station.StationId, out var errorReason))
            {
              SetSaved($"docked={vehicleName}");
              RebuildContent();
            }
            else
            {
              SetError(errorReason);
            }
          },
          true,
          true);
      }
    }
  }

  private void BuildOverviewTab(VehicleStationComponent station)
  {
    if (_contentRoot == null) return;

    Widgets.CreateWrappedText(
      _contentRoot,
      string.Format(
        ResolveText(ModTranslations.RailUI_StationLabelFormat, "Station: {0} ({1})"),
        station.StationName,
        station.StationId),
      18,
      Color.white);

    string powerSummary;
    var fabService = FabricationServiceRegistry.Current;
    if (!PowerServiceRegistry.IsPowerSystemActive)
    {
      if (fabService.IsFabricationActive && fabService.IsSurtlingCorePowerEnabled)
      {
        fabService.GetStationChargeStatus(station.StationId, out var coreCharge, out var maxCharge);
        powerSummary = string.Format(
          "Power: Surtling Core Charge ({0:0} / {1:0})",
          coreCharge,
          maxCharge);
      }
      else
      {
        powerSummary = ResolveText(
          ModTranslations.StationUI_PowerFreePower,
          "Power: Free Power (PowerSystem not installed)");
      }
    }
    else
    {
      var networkId = station.FindNearbyPowerNetworkId();
      if (fabService.IsFabricationActive && fabService.IsSurtlingCorePowerEnabled)
      {
        fabService.GetStationChargeStatus(station.StationId, out var coreCharge, out var maxCharge);
        powerSummary = string.IsNullOrWhiteSpace(networkId)
          ? string.Format("Power Network: None nearby | Core Charge: {0:0} / {1:0}", coreCharge, maxCharge)
          : string.Format(
              "{0} | Core Charge: {1:0} / {2:0}",
              string.Format(ResolveText(ModTranslations.StationUI_PowerNetworkFormat, "Power Network: {0}"), networkId),
              coreCharge,
              maxCharge);
      }
      else
      {
        powerSummary = string.IsNullOrWhiteSpace(networkId)
          ? ResolveText(ModTranslations.StationUI_PowerNoNetwork, "Power Network: None nearby")
          : string.Format(
              ResolveText(ModTranslations.StationUI_PowerNetworkFormat, "Power Network: {0}"),
              networkId);
      }
    }

    Widgets.CreateWrappedText(_contentRoot, powerSummary, 16, Color.cyan);

    // Rename row
    var nameRow = VehicleGuiWidgets.CreateRow(_contentRoot);
    CreateInputField(
      nameRow,
      "StationNameInput",
      _stationNameInput,
      ResolveText(ModTranslations.RailUI_StationNamePlaceholder, "Station Name"),
      0f,
      val => _stationNameInput = val);
    Widgets.CreateButton(
      nameRow,
      ResolveText(ModTranslations.RailUI_RenameButton, "Rename"),
      140f,
      () => ApplyRename(station),
      true,
      true);

    // Docking channels section (multi-channel, defaults to "default")
    Widgets.CreateText(
      _contentRoot,
      ResolveText(ModTranslations.DockUI_ChannelsLabel, "Docking Channels:"),
      16,
      VehicleGuiWidgets.HeadingColor);
    var channelsRow = VehicleGuiWidgets.CreateRow(_contentRoot);
    CreateInputField(
      channelsRow,
      "StationDockChannelsInput",
      _dockChannelsInput,
      ResolveText(ModTranslations.DockUI_ChannelsPlaceholder, "default (comma-separated)"),
      0f,
      val => _dockChannelsInput = val);
    Widgets.CreateButton(
      channelsRow,
      ResolveText(ModTranslations.StationUI_ApplyButton, "Apply"),
      110f,
      () => ApplyDockChannels(station),
      true,
      true);
    Widgets.CreateButton(
      channelsRow,
      ResolveText(ModTranslations.RailUI_ResetButton, "Reset"),
      110f,
      () => ResetDockChannels(station),
      true,
      true);

    // Shared Docking Configurator (Dock Point Offset, Dock Yaw, Min Clearance, Entry/Exit, Visualizer)
    VehicleDockConfiguratorWidgets.Render(
      _contentRoot,
      Widgets,
      new VehicleDockConfiguratorWidgets.ConfiguratorCallbacks
      {
        HeaderTitle = ResolveText(ModTranslations.RailUI_BoardingDockOffset, "Station Docking Defaults & Safety"),
        ShowDockPointOffset = true,
        ShowDockYaw = true,
        ShowMinClearance = false,
        ShowKeepOutBox = true,
        ShowAutoDockZone = true,
        ShowMaxDockDistance = true,
        Profile = station.GetDockingProfile(),
        DefaultDockOffset = RailServiceRegistry.Current.DefaultStationDockOffset,
        OnApplyDockOffset = next =>
        {
          station.ApplyDockOffset(next, persistToZdo: true);
          SyncDockOffsetInputs(station.DockOffset);
        },
        OnApplyDockYaw = next => station.ApplyDockYawOffset(next, persistToZdo: true),
        OnToggleKeepOutBox = next => station.ApplyKeepOutBoxEnabled(next, persistToZdo: true),
        OnApplyKeepOutBoxOffset = next => station.ApplyKeepOutBoxOffset(next, persistToZdo: true),
        OnApplyKeepOutBoxSize = next => station.ApplyKeepOutBoxSize(next, persistToZdo: true),
        OnApplyKeepOutBoxYaw = next => station.ApplyKeepOutBoxYawOffset(next, persistToZdo: true),
        OnApplyEntryExitOffset = next => station.ApplyEntryExitOffset(next, persistToZdo: true),
        OnApplyExitYaw = next => station.ApplyExitYawOffset(next, persistToZdo: true),
        OnToggleAutoDock = next => station.ApplyAutoDockEnabled(next, persistToZdo: true),
        OnApplyAutoDockRadius = next => station.ApplyAutoDockRadius(next, persistToZdo: true),
        OnApplySafeDockRadius = next => station.ApplySafeDockRadius(next, persistToZdo: true),
        OnApplyMaxDockDistance = next => station.ApplyMaxDockDistance(next, persistToZdo: true),
        OnToggleVisualize = next => station.SetVisualizeDockPoints(next),
        OnSaved = SetSaved,
        OnError = SetError,
        OnRequestRebuild = RebuildContent
      });

    // Shortcut to VehicleCore's main Vehicle Panel
    var actionsRow = VehicleGuiWidgets.CreateRow(_contentRoot);
    Widgets.CreateButton(
      actionsRow,
      ResolveText(ModTranslations.StationUI_OpenVehiclePanelButton, "Open Vehicle Panel"),
      260f,
      OpenVehiclePanelFromStation,
      true,
      true);

    if (global::ValheimVehicles.Services.VehicleStationDockRegistry.TryGetDockedVehicleAtStation(station.StationId, out var dockedVehicleId))
    {
      Widgets.CreateButton(
        actionsRow,
        ResolveText(ModTranslations.DockUI_ManageDockedVehicleButton, "Manage Docked Vehicle"),
        260f,
        () => OpenDockedVehiclePanel(dockedVehicleId),
        true,
        true);
    }

    // Optional module notes
    if (!FabricationServiceRegistry.IsFabricationActive)
    {
      Widgets.CreateWrappedText(
        _contentRoot,
        ResolveText(
          ModTranslations.StationUI_HintInstallTools,
          "Install VehicleTools to enable the station Builder (blueprint fabrication & scrapping)."),
        14,
        VehicleGuiWidgets.ParagraphColor);
    }

    if (!RailServiceRegistry.IsRailSystemActive)
    {
      Widgets.CreateWrappedText(
        _contentRoot,
        ResolveText(
          ModTranslations.StationUI_HintInstallRails,
          "Install VehicleRails to enable Eitr Rail routes, schedules, and network map."),
        14,
        VehicleGuiWidgets.ParagraphColor);
    }
  }

  internal void ApplyRename(VehicleStationComponent station)
  {
    if (station == null)
    {
      SetError(ResolveText(ModTranslations.StationUI_ErrorStationUnavailable, "Station is no longer available."));
      return;
    }

    if (string.IsNullOrWhiteSpace(_stationNameInput))
    {
      SetError(ResolveText(ModTranslations.StationUI_ErrorEmptyName, "Station name cannot be empty."));
      return;
    }

    station.ApplyStationName(_stationNameInput, persistToZdo: true);
    _stationNameInput = station.StationName;
    SetSaved($"name={station.StationName}");
    RebuildContent();
  }

  internal void ApplyDockOffset(VehicleStationComponent station)
  {
    if (station == null)
    {
      SetError(ResolveText(ModTranslations.StationUI_ErrorStationUnavailable, "Station is no longer available."));
      return;
    }

    if (!TryParseDockOffset(_dockOffsetXInput, _dockOffsetYInput, _dockOffsetZInput, out var parsed))
    {
      SetError(ResolveText(
        ModTranslations.StationUI_ErrorInvalidDockOffset,
        "Enter valid finite numbers for Dock Offset (X, Y, Z)."));
      return;
    }

    station.ApplyDockOffset(parsed, persistToZdo: true);
    SyncDockOffsetInputs(station.DockOffset);
    SetSaved(
      $"dockOffset={FormatOffsetComponent(parsed.x)},{FormatOffsetComponent(parsed.y)},{FormatOffsetComponent(parsed.z)}");
    RebuildContent();
  }

  internal void ResetDockOffset(VehicleStationComponent station)
  {
    if (station == null)
    {
      SetError(ResolveText(ModTranslations.StationUI_ErrorStationUnavailable, "Station is no longer available."));
      return;
    }

    var defaultOffset = RailServiceRegistry.Current.DefaultStationDockOffset;
    station.ApplyDockOffset(defaultOffset, persistToZdo: true);
    SyncDockOffsetInputs(station.DockOffset);
    SetSaved(
      $"dockOffset={FormatOffsetComponent(defaultOffset.x)},{FormatOffsetComponent(defaultOffset.y)},{FormatOffsetComponent(defaultOffset.z)}");
    RebuildContent();
  }

  internal void ApplyDockYaw(VehicleStationComponent station, float yawDegrees)
  {
    if (station == null)
    {
      SetError(ResolveText(ModTranslations.StationUI_ErrorStationUnavailable, "Station is no longer available."));
      return;
    }

    station.ApplyDockYawOffset(yawDegrees, persistToZdo: true);
    SetSaved($"dockYaw={station.DockYawOffset.ToString("F0", CultureInfo.InvariantCulture)}");
    RebuildContent();
  }

  internal void ApplyDockChannels(VehicleStationComponent station)
  {
    if (station == null)
    {
      SetError(ResolveText(ModTranslations.StationUI_ErrorStationUnavailable, "Station is no longer available."));
      return;
    }

    station.ApplyDockChannels(_dockChannelsInput, persistToZdo: true);
    _dockChannelsInput = station.DockChannels;
    SetSaved($"dockChannels={station.DockChannels}");
    RebuildContent();
  }

  internal void ResetDockChannels(VehicleStationComponent station)
  {
    if (station == null)
    {
      SetError(ResolveText(ModTranslations.StationUI_ErrorStationUnavailable, "Station is no longer available."));
      return;
    }

    station.ApplyDockChannels(StationDockConstants.DefaultDockChannel, persistToZdo: true);
    _dockChannelsInput = station.DockChannels;
    SetSaved($"dockChannels={station.DockChannels}");
    RebuildContent();
  }

  internal void OpenVehiclePanelFromStation()
  {
    ClosePanel();
    if (OpenVehiclePanelProvider != null)
    {
      OpenVehiclePanelProvider();
      return;
    }

    VehicleUIPanel.Instance.OpenPanel();
  }

  internal void OpenDockedVehiclePanel(int dockedVehicleId)
  {
    ClosePanel();
    if (OpenDockedVehiclePanelProvider != null)
    {
      OpenDockedVehiclePanelProvider(dockedVehicleId);
      return;
    }

    VehicleUIPanel.Instance.OpenPanel(
      global::ValheimVehicles.UI.State.VehicleGuiTab.Docking,
      vehicleNetId: dockedVehicleId);
  }

  public void SetStatus(string message)
  {
    if (string.IsNullOrWhiteSpace(message))
    {
      _statusMessage = string.Empty;
      _statusColor = Color.white;
    }
    else if (message.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
    {
      _statusMessage = message;
      _statusColor = VehicleGuiWidgets.ErrorColor;
    }
    else
    {
      _statusMessage = message;
      _statusColor = VehicleGuiWidgets.SuccessColor;
    }

    ApplyStatusText();
  }

  internal void SetSaved(string debugDetails)
  {
    var savedLabel = ResolveText(ModTranslations.StationUI_StatusSaved, "Saved");
#if DEBUG
    _statusMessage = string.IsNullOrWhiteSpace(debugDetails)
      ? savedLabel
      : $"{savedLabel} ({debugDetails})";
#else
    _statusMessage = savedLabel;
#endif
    _statusColor = VehicleGuiWidgets.SuccessColor;
    ApplyStatusText();
  }

  internal void SetError(string reason)
  {
    var cleanReason = string.IsNullOrWhiteSpace(reason) ? "Unknown error." : reason.Trim();
    _statusMessage = cleanReason.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
      ? cleanReason
      : $"Error: {cleanReason}";
    _statusColor = VehicleGuiWidgets.ErrorColor;
    ApplyStatusText();
  }

  private void ApplyStatusText()
  {
    if (_statusText == null) return;
    _statusText.text = _statusMessage;
    _statusText.color = _statusColor;
  }

  private InputField CreateInputField(
    Transform parent,
    string name,
    string initialValue,
    string placeholderText,
    float width,
    Action<string> onChanged)
  {
    var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    go.GetComponent<Image>().color = InputBgColor;

    var le = go.GetComponent<LayoutElement>();
    le.minHeight = 40f;
    le.preferredHeight = 40f;
    le.flexibleHeight = 0f;
    if (width > 0f)
    {
      le.minWidth = width;
      le.preferredWidth = width;
      le.flexibleWidth = 0f;
    }
    else
    {
      le.flexibleWidth = 1f;
    }

    var textComp = Widgets.CreateText(go.transform, initialValue, 16, Color.white);
    VehicleGuiWidgets.StretchRect((RectTransform)textComp.transform, 10f, 4f);
    textComp.supportRichText = false;

    var placeholderComp = Widgets.CreateText(go.transform, placeholderText, 16, new Color(0.65f, 0.65f, 0.65f, 0.7f));
    VehicleGuiWidgets.StretchRect((RectTransform)placeholderComp.transform, 10f, 4f);

    var input = go.GetComponent<InputField>();
    input.textComponent = textComp;
    input.placeholder = placeholderComp;
    input.text = initialValue;
    input.onValueChanged.AddListener(val => onChanged(val ?? string.Empty));
    return input;
  }

  private static void ClearChildren(Transform parent)
  {
    for (var i = parent.childCount - 1; i >= 0; i--)
    {
      var child = parent.GetChild(i);
      if (child != null)
      {
        child.SetParent(null, false);
        Destroy(child.gameObject);
      }
    }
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

  private void SetInputBlockState(bool shouldBlock)
  {
    var effectiveBlock = shouldBlock && PanelInputBlockPolicy.ShouldAllowBlockInputRequest(
      requestedState: true,
      blockGameInputWhenPanelsOpen: InputsConfig.PanelsBlockGameInput?.Value ?? InputsConfig.DefaultPanelsBlockGameInput,
      isControllerActive: IsGamepadActive(),
      blockGameInputForController: InputsConfig.PanelsBlockGameInputForController?.Value ?? InputsConfig.DefaultPanelsBlockGameInputForController);

    if (effectiveBlock == _isBlockingInput) return;
    _isBlockingInput = effectiveBlock;

    if (BlockInputProvider != null)
    {
      BlockInputProvider(effectiveBlock);
      return;
    }

    GUIManager.BlockInput(effectiveBlock);
  }

  private bool IsGamepadActive() =>
    IsGamepadActiveProvider != null ? IsGamepadActiveProvider() : ZInput.IsGamepadActive();

  private bool IsJoyButtonDown(string buttonName) =>
    GetJoyButtonDownProvider != null ? GetJoyButtonDownProvider(buttonName) : ZInput.GetButtonDown(buttonName);

  private bool IsConsoleVisible() =>
    IsConsoleVisibleProvider != null ? IsConsoleVisibleProvider() : Console.IsVisible();

  private bool IsKeyDown(KeyCode keyCode) =>
    GetKeyDownProvider != null ? GetKeyDownProvider(keyCode) : Input.GetKeyDown(keyCode);

  private float GetUnscaledTime() =>
    UnscaledTimeProvider != null ? UnscaledTimeProvider() : Time.unscaledTime;
}
