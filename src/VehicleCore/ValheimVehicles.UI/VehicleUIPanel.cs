using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Bootstrap;
using Jotunn.Managers;
using RemoteJsonLib;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Compat;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Constants;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Prefabs;
using ValheimVehicles.RPC;
using ValheimVehicles.Serialization;
using ValheimVehicles.Serialization.Snapshots;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.SharedScripts.VehicleGui;
using ValheimVehicles.UI.State;
using Zolantris.ModUtils;

namespace ValheimVehicles.UI;

/// <summary>
/// Modern tabbed uGUI Vehicle Panel modeled on RailUIPanel.
/// Consolidates Local Vehicle Settings, Vehicle Snapshots (Local / Public / Migrations),
/// Mod Info (Docs / Changelog / Announcements / Validation), Debugger, and Commands.
/// </summary>
public sealed partial class VehicleUIPanel : MonoBehaviour
{
  private static VehicleUIPanel? _instance;
  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  public static VehicleUIPanel Instance
  {
    get
    {
      if (_instance == null)
      {
        var go = new GameObject("ValheimVehicles_VehicleUIPanel");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<VehicleUIPanel>();
      }

      return _instance;
    }
  }

  public VehicleGuiState State { get; }
  private IAdminPermissionProvider _adminProvider;

  private const int PanelSortingOrder = 520;
  private const float DefaultPanelWidth = 1280f;
  private const float DefaultPanelHeight = 840f;

  private GameObject? _canvasRoot;
  private GameObject? _panelRoot;
  private Transform? _tabBarRoot;
  private Transform? _contentRoot;
  private Text? _titleText;
  private Text? _statusText;
  private float _openedRealtime;
  private bool _isBlockingInput;
  private readonly RaycastHit[] _lookHitBuffer;
  private readonly List<VehicleManager> _lookCandidates;
  private string _snapshotSearch;
  private SnapshotSortField _snapshotSortField;
  private bool _snapshotSortAscending;
  private List<RemoteVehicleDescriptor> _publicVehicles;
  private bool _isLoadingPublicVehicles;
  private string _publicLoadError;
  private bool _needsRebuildFromAsync;
  private readonly RemotePackSourceRegistry _remoteSources;
  private int _selectedRemoteSourceIndex;
  private bool _remoteSourcesLoaded;
  private string? _renamingSnapshotPath;
  private string? _colliderAuditSummary;
  private readonly IVehicleGuiHost _guiHost;
  private VehicleGuiModInfoView? _modInfoView;
  private List<WorldVehicleEntry> _worldVehicles;
  private bool _worldVehiclesLoaded;
  private bool _isLoadingWorldVehicles;
  private Transform? _worldVehiclesListContainer;
  private Text? _worldVehiclesHeaderText;
  private Text? _worldVehiclesSortArrowText;
  private readonly GuiListState _commandListState = new(sortAscending: true);
  private readonly Dictionary<string, string> _commandArguments = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _expandedCommandDescriptions = new(StringComparer.OrdinalIgnoreCase);
  private Transform? _commandRowsRoot;
  private readonly GuiListState _binaryListState = new(sortAscending: true);
  private BinarySortField _binarySortField = BinarySortField.Tree;
  private bool _showBinaryDiagram;
  private string? _selectedBinaryDiagramNode;
  private GameObject? _modReadmeOverlay;
  private readonly HashSet<string> _expandedBinaryDetails = new(StringComparer.OrdinalIgnoreCase);
  private Transform? _binaryTableRowsRoot;
  private List<BinaryVersionReport> _cachedBinaryReports = new();
  private Transform? _dockingRowsRoot;
  private global::ValheimVehicles.SharedScripts.Docking.StationDockSortField _dockingSortField =
    global::ValheimVehicles.SharedScripts.Docking.StationDockSortField.Distance;
  private int _selectedDockClampIndex = -1;
  internal Func<VehicleTargetResolution<VehicleManager>>? TargetVehicleResolverProvider;

  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour constructor; panel state and math are covered by VehicleGuiState and PanelResizeMath.")]
  public VehicleUIPanel()
  {
    State = new VehicleGuiState();
    _adminProvider = SynchronizationManagerAdminProvider.Instance;
    _guiHost = new PanelGuiHost(this);
    _lookHitBuffer = new RaycastHit[16];
    _lookCandidates = new List<VehicleManager>();
    _snapshotSearch = string.Empty;
    _snapshotSortField = SnapshotSortField.Date;
    _publicVehicles = new List<RemoteVehicleDescriptor>();
    _publicLoadError = string.Empty;
    _remoteSources = new RemotePackSourceRegistry();
    _worldVehicles = new List<WorldVehicleEntry>();
    VehicleDeletionRPC.OnWorldVehiclesReceived += HandleWorldVehiclesReceived;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel theme color.")]
  private static Color PanelFallbackColor => VehicleGuiWidgets.PanelColor;
  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel theme color.")]
  private static Color TabActiveColor => VehicleGuiWidgets.TabActiveColor;
  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel theme color.")]
  private static Color TabInactiveColor => VehicleGuiWidgets.TabInactiveColor;
  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel theme color.")]
  private static Color AdminGreenColor => VehicleGuiWidgets.SuccessColor;
  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel theme color.")]
  private static Color AdminRedColor => VehicleGuiWidgets.ErrorColor;

  private static MarkdownImageLoader? _imageLoader;
  private static VehicleGuiWidgets? _widgets;

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; lazily creates the shared image loader.")]
  private static MarkdownImageLoader ImageLoader => _imageLoader ??= new MarkdownImageLoader();

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; lazily creates shared widgets bound to GUIManager.")]
  private static VehicleGuiWidgets Widgets => _widgets ??= new VehicleGuiWidgets(
    () => GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : null,
    () =>
    {
      if (_instance != null) _instance.State.MarkInteracted();
    });

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  public void OpenPanel(VehicleGuiTab? targetTab = null, int? vehicleNetId = null, ModInfoSubTab? modInfoSubTab = null)
  {
    EnsureBuilt();
    if (_panelRoot == null) return;

    _colliderAuditSummary = null;
    _worldVehiclesLoaded = false;
    _isLoadingWorldVehicles = false;
    _worldVehicles.Clear();
    _worldVehiclesListContainer = null;
    _worldVehiclesHeaderText = null;
    _worldVehiclesSortArrowText = null;
    _commandRowsRoot = null;
    _commandListState.Reset(sortAscending: true);
    _commandArguments.Clear();
    _expandedCommandDescriptions.Clear();
    _binaryTableRowsRoot = null;
    _binaryListState.Reset(sortAscending: true);
    _binarySortField = BinarySortField.Tree;
    _showBinaryDiagram = false;
    _selectedBinaryDiagramNode = null;
    CloseModReadmeOverlay();
    _expandedBinaryDetails.Clear();
    _cachedBinaryReports.Clear();
    _dockingRowsRoot = null;
    _dockingSortField = global::ValheimVehicles.SharedScripts.Docking.StationDockSortField.Distance;
    _selectedDockClampIndex = -1;
    var hasTargetVehicle = ResolveHasTargetVehicleForOpen(targetTab);
    State.Open(targetTab, vehicleNetId, modInfoSubTab, hasTargetVehicle);
    _openedRealtime = Time.unscaledTime;

    if (_canvasRoot != null && !_canvasRoot.activeSelf)
    {
      _canvasRoot.SetActive(true);
    }

    _panelRoot.SetActive(true);
    _panelRoot.transform.SetAsLastSibling();
    ClampPanelToParentBounds((RectTransform)_panelRoot.transform);

    SetInputBlockState(InputsConfig.VehiclePanelBlocksGameInput?.Value ?? true);
    RebuildContent();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  public void ClosePanel()
  {
    _colliderAuditSummary = null;
    _worldVehiclesLoaded = false;
    _isLoadingWorldVehicles = false;
    _worldVehicles.Clear();
    _worldVehiclesListContainer = null;
    _worldVehiclesHeaderText = null;
    _worldVehiclesSortArrowText = null;
    _commandRowsRoot = null;
    _commandListState.Reset(sortAscending: true);
    _commandArguments.Clear();
    _expandedCommandDescriptions.Clear();
    _binaryTableRowsRoot = null;
    _binaryListState.Reset(sortAscending: true);
    _binarySortField = BinarySortField.Tree;
    _showBinaryDiagram = false;
    _selectedBinaryDiagramNode = null;
    CloseModReadmeOverlay();
    _expandedBinaryDetails.Clear();
    _cachedBinaryReports.Clear();
    _dockingRowsRoot = null;
    _dockingSortField = global::ValheimVehicles.SharedScripts.Docking.StationDockSortField.Distance;
    _selectedDockClampIndex = -1;
    State.Close();
    if (_panelRoot != null)
    {
      _panelRoot.SetActive(false);
    }

    SetInputBlockState(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void SetInputBlockState(bool shouldBlock)
  {
    var effectiveBlock = shouldBlock && PanelInputBlockPolicy.ShouldAllowBlockInputRequest(
      requestedState: true,
      blockGameInputWhenPanelsOpen: InputsConfig.PanelsBlockGameInput?.Value ?? InputsConfig.DefaultPanelsBlockGameInput,
      isControllerActive: ZInput.IsGamepadActive(),
      blockGameInputForController: InputsConfig.PanelsBlockGameInputForController?.Value ?? InputsConfig.DefaultPanelsBlockGameInputForController);

    if (effectiveBlock == _isBlockingInput) return;
    _isBlockingInput = effectiveBlock;
    GUIManager.BlockInput(effectiveBlock);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static void ClampPanelToParentBounds(RectTransform panelRect)
  {
    var parentRect = panelRect.parent as RectTransform;
    if (parentRect == null) return;

    var parentSize = parentRect.rect.size;
    if (parentSize.x <= 0f || parentSize.y <= 0f) return;

    panelRect.anchoredPosition = PanelResizeMath.ClampAnchoredPositionToParent(
      panelRect.anchoredPosition,
      panelRect.rect.size,
      parentSize);
  }

  internal Func<bool>? IsConsoleVisibleProvider;
  internal Func<KeyCode, bool>? GetKeyDownProvider;

  private bool IsConsoleVisible() =>
    IsConsoleVisibleProvider != null ? IsConsoleVisibleProvider() : Console.IsVisible();

  private bool GetKeyDown(KeyCode keyCode) =>
    GetKeyDownProvider != null ? GetKeyDownProvider(keyCode) : Input.GetKeyDown(keyCode);

  private void Update()
  {
    if (!State.IsOpen) return;
    if (ImageLoader.TakeChanged() || _needsRebuildFromAsync)
    {
      _needsRebuildFromAsync = false;
      RebuildContent();
    }

    if (State.AdvanceStatusFade(Time.unscaledDeltaTime))
    {
      RefreshStatusBar();
    }

    var elapsed = Time.unscaledTime - _openedRealtime;
    var consoleVisible = IsConsoleVisible();
    if (GetKeyDown(KeyCode.Escape) && State.CanCloseOnEscape(elapsed, consoleVisible))
    {
      ClosePanel();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void OnDestroy()
  {
    VehicleDeletionRPC.OnWorldVehiclesReceived -= HandleWorldVehiclesReceived;
    SetInputBlockState(false);

    if (_canvasRoot != null)
    {
      Destroy(_canvasRoot);
      _canvasRoot = null;
    }

    if (_instance == this)
    {
      _instance = null;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void EnsureBuilt()
  {
    if (_panelRoot != null && _canvasRoot != null) return;

    if (_canvasRoot == null)
    {
      _canvasRoot = new GameObject("ValheimVehicles_VehicleUIPanel_Canvas");
      DontDestroyOnLoad(_canvasRoot);

      var canvas = _canvasRoot.AddComponent<Canvas>();
      canvas.renderMode = RenderMode.ScreenSpaceOverlay;
      canvas.sortingOrder = PanelSortingOrder;

      var scaler = _canvasRoot.AddComponent<CanvasScaler>();
      scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
      scaler.referenceResolution = new Vector2(1920f, 1080f);
      scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
      scaler.matchWidthOrHeight = 1f;

      _canvasRoot.AddComponent<GraphicRaycaster>();
    }

    if (GUIManager.Instance != null)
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
      _panelRoot = new GameObject("VehicleUIPanelRoot", typeof(RectTransform), typeof(Image));
      _panelRoot.transform.SetParent(_canvasRoot.transform, false);
      var fallbackRt = (RectTransform)_panelRoot.transform;
      fallbackRt.anchorMin = new Vector2(0.5f, 0.5f);
      fallbackRt.anchorMax = new Vector2(0.5f, 0.5f);
      fallbackRt.pivot = new Vector2(0.5f, 0.5f);
      fallbackRt.anchoredPosition = Vector2.zero;
      fallbackRt.sizeDelta = new Vector2(DefaultPanelWidth, DefaultPanelHeight);
    }

    _panelRoot.name = "VehicleUIPanelRoot";
    var rt = (RectTransform)_panelRoot.transform;
    rt.anchoredPosition = Vector2.zero;

    var bg = _panelRoot.GetComponent<Image>();
    if (bg != null)
    {
      bg.color = PanelFallbackColor;
      bg.raycastTarget = true;
    }

    var layout = _panelRoot.GetComponent<VerticalLayoutGroup>();
    if (layout == null)
    {
      layout = _panelRoot.AddComponent<VerticalLayoutGroup>();
    }
    layout.padding = new RectOffset(16, 16, 16, 16);
    layout.spacing = 10f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;

    BuildHeader(_panelRoot.transform);
    BuildTabBar(_panelRoot.transform);
    BuildScrollBody(_panelRoot.transform);
    BuildStatusBar(_panelRoot.transform);
    PanelDragHandle.Attach(_panelRoot, rt);
    PanelResizeHandle.Attach(rt, new Vector2(760f, 520f), new Vector2(1800f, 1000f));
    _panelRoot.SetActive(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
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

    _titleText = CreateText(header.transform, $"Vehicle Panel: v{ValheimRAFT_API.GetPluginVersion()}", 24, Color.white);
    var titleLe = _titleText.gameObject.AddComponent<LayoutElement>();
    titleLe.flexibleWidth = 1f;
    titleLe.minHeight = 38f;
    titleLe.preferredHeight = 38f;

    if (_panelRoot != null)
    {
      PanelDragHandle.Attach(header, (RectTransform)_panelRoot.transform);
    }

    CreateButton(header.transform, "⚙", 52f, () =>
    {
      State.ToggleClientSettings();
      RebuildContent();
    }, true, centerText: true);

    CreateButton(header.transform, "Close", 120f, ClosePanel, true, centerText: true);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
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
    hl.childForceExpandWidth = true;
    hl.childForceExpandHeight = false;
    _tabBarRoot = bar.transform;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void BuildScrollBody(Transform parent)
  {
    var body = new GameObject("Body", typeof(RectTransform), typeof(ScrollRect), typeof(Image), typeof(LayoutElement));
    body.transform.SetParent(parent, false);
    body.GetComponent<Image>().color = new Color(0.08f, 0.07f, 0.06f, 0.94f);
    var bodyLe = body.GetComponent<LayoutElement>();
    bodyLe.flexibleHeight = 1f;
    bodyLe.minHeight = 200f;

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
    var vl = content.GetComponent<VerticalLayoutGroup>();
    vl.padding = new RectOffset(16, 16, 16, 16);
    vl.spacing = 12f;
    vl.childControlWidth = true;
    vl.childControlHeight = true;
    vl.childForceExpandWidth = true;
    vl.childForceExpandHeight = false;

    content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    var sr = body.GetComponent<ScrollRect>();
    sr.viewport = viewportRt;
    sr.content = contentRt;
    sr.vertical = true;
    sr.horizontal = false;
    sr.scrollSensitivity = 90f;
    _contentRoot = content.transform;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void BuildStatusBar(Transform parent)
  {
    var footer = new GameObject("StatusBar", typeof(RectTransform), typeof(LayoutElement));
    footer.transform.SetParent(parent, false);
    var le = footer.GetComponent<LayoutElement>();
    le.minHeight = 32f;
    le.preferredHeight = 32f;
    le.flexibleHeight = 0f;
    _statusText = CreateText(footer.transform, string.Empty, 16, AdminGreenColor);
    StretchRect((RectTransform)_statusText.transform, 4f, 0f);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RebuildContent()
  {
    if (_tabBarRoot == null || _contentRoot == null) return;

    ClearChildren(_tabBarRoot);
    ClearChildren(_contentRoot);

    var unseenModInfo = ModMessagePrompt.Store.CountUnseen(ModMessageCatalog.Messages);
    foreach (var tab in VehicleGuiLabels.TabOrder)
    {
      AddTabButton(VehicleGuiLabels.GetTabLabel(tab, unseenModInfo), tab);
    }

    if (State.IsClientSettingsOpen)
    {
      var settingsCard = CreateColumnCard(_contentRoot, "ClientSettingsCard");
      CreateText(settingsCard, "Client UI Settings", 19, Color.white);
      var row = CreateRow(settingsCard);
      CreateButton(row,
        State.AllowEscapeToClose ? "ESC to Close Panel: ON" : "ESC to Close Panel: OFF",
        300f,
        () =>
        {
          State.AllowEscapeToClose = !State.AllowEscapeToClose;
          State.SetSavedStatus($"allowEsc={State.AllowEscapeToClose}");
          RebuildContent();
        },
        true);
      CreateButton(row,
        (InputsConfig.VehiclePanelBlocksGameInput?.Value ?? true)
          ? "Block Game Input: ON"
          : "Block Game Input: OFF",
        300f,
        () =>
        {
          var setting = InputsConfig.VehiclePanelBlocksGameInput;
          if (setting == null) return;
          setting.Value = !setting.Value;
          SetInputBlockState(setting.Value);
          State.SetSavedStatus($"blockGameInput={setting.Value}");
          RebuildContent();
        },
        true);
    }

    switch (State.ActiveTab)
    {
      case VehicleGuiTab.LocalSettings:
        RenderLocalSettings();
        break;
      case VehicleGuiTab.Docking:
        RenderDockingTab();
        break;
      case VehicleGuiTab.Snapshots:
        RenderSnapshots();
        break;
      case VehicleGuiTab.ModInfo:
        RenderModInfo();
        break;
      case VehicleGuiTab.Debugger:
        RenderDebugger();
        break;
      case VehicleGuiTab.Commands:
        RenderCommands();
        break;
    }

    RefreshStatusBar();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void AddTabButton(string label, VehicleGuiTab tab)
  {
    if (_tabBarRoot == null) return;
    var btn = CreateButton(_tabBarRoot, label, 0f, () =>
    {
      State.SelectTab(tab);
      RebuildContent();
    }, true, centerText: true);
    var img = btn.GetComponent<Image>();
    if (img != null)
    {
      img.color = State.ActiveTab == tab ? TabActiveColor : TabInactiveColor;
    }
  }

  internal bool ResolveHasTargetVehicleForOpen(VehicleGuiTab? targetTab)
  {
    if (targetTab.HasValue || State.LastActiveTab != VehicleGuiTab.LocalSettings)
    {
      return true;
    }

    return ResolveTargetVehicle().Success;
  }

  internal static VehicleManager? ResolveLocalOnboardVehicle(Player? localPlayer)
  {
    if (localPlayer == null) return null;

    var onboardData = VehicleOnboardController.GetOnboardCharacterData(localPlayer);
    var onboardVehicle = onboardData != null ? onboardData.VehicleShip : null;
    if (onboardVehicle != null)
    {
      return onboardVehicle;
    }

    var parentPieces = localPlayer.GetComponentInParent<VehiclePiecesController>();
    if (parentPieces != null && parentPieces.Manager != null)
    {
      return parentPieces.Manager;
    }

    var parentManager = localPlayer.GetComponentInParent<VehicleManager>();
    return parentManager != null ? parentManager : null;
  }

  internal static VehicleDebugHelpers? ResolveOnboardDebugHelper(Player? localPlayer)
  {
    var onboardVehicle = ResolveLocalOnboardVehicle(localPlayer);
    if (onboardVehicle == null) return null;

    if (onboardVehicle.VehicleDebugHelpersInstance == null)
    {
      onboardVehicle.HasVehicleDebugger = true;
      onboardVehicle.AddOrRemoveVehicleDebugger();
    }

    return onboardVehicle.VehicleDebugHelpersInstance;
  }

  internal VehicleTargetResolution<VehicleManager> ResolveTargetVehicle()
  {
    if (TargetVehicleResolverProvider != null)
    {
      return TargetVehicleResolverProvider();
    }

    if (State.BoundVehicleNetId.HasValue && State.BoundVehicleNetId.Value != 0)
    {
      var boundVehicle = VehicleManager.GetVehicle(State.BoundVehicleNetId.Value);
      if (boundVehicle != null)
      {
        return new VehicleTargetResolution<VehicleManager>(true, false, boundVehicle, string.Empty);
      }
    }

    _lookCandidates.Clear();

    if (GameCamera.instance != null)
    {
      var camTransform = GameCamera.instance.m_camera != null
        ? GameCamera.instance.m_camera.transform
        : GameCamera.instance.transform;
      var playerDistanceToCamera = Player.m_localPlayer != null
        ? Vector3.Distance(Player.m_localPlayer.transform.position, camTransform.position)
        : 0f;
      var maxDistance = Mathf.Min(50f + playerDistanceToCamera, 200f);
      var hitCount = Physics.RaycastNonAlloc(
        camTransform.position,
        camTransform.forward,
        _lookHitBuffer,
        maxDistance,
        LayerHelpers.PieceAndCustomVehicleMask);

      for (var i = 0; i < hitCount; i++)
      {
        var col = _lookHitBuffer[i].collider;
        if (col == null) continue;
        var mgr = col.GetComponentInParent<VehicleManager>();
        if (mgr == null)
        {
          var pieces = col.GetComponentInParent<VehiclePiecesController>();
          if (pieces != null) mgr = pieces.Manager;
        }

        if (mgr != null)
        {
          _lookCandidates.Add(mgr);
        }
      }
    }

    var onboard = ResolveLocalOnboardVehicle(Player.m_localPlayer);
    return VehicleTargetResolver.Resolve(_lookCandidates, onboard);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderLocalSettings()
  {
    if (_contentRoot == null) return;
    var resolution = ResolveTargetVehicle();
    if (!resolution.Success || resolution.Target == null)
    {
      CreateWrappedText(_contentRoot, resolution.ErrorMessage, 18, AdminRedColor);
      return;
    }

    var vehicle = resolution.Target;
    var (leftCol, rightCol) = CreateTwoColumns(_contentRoot);

    CreateText(leftCol, "General & Floatation", 20, Color.white);

    // Vehicle Name editor (persisted via VehicleCustomConfig.VehicleName)
    var nameInput = CreateLabeledInput(leftCol, "Vehicle Name", vehicle.VehicleName ?? string.Empty);
    CreateButton(leftCol, "Save Vehicle Name", 240f, () =>
    {
      var newName = nameInput.text.Trim();
      if (vehicle.VehicleConfigSync == null)
      {
        State.SetErrorStatus("VehicleConfigSync is unavailable.");
      }
      else if (string.IsNullOrWhiteSpace(newName))
      {
        State.SetErrorStatus("Vehicle name cannot be empty.");
      }
      else
      {
        var updated = new VehicleCustomConfig();
        updated.ApplyFrom(vehicle.VehicleConfigSync.Config);
        updated.VehicleName = newName;
        vehicle.VehicleConfigSync.Request_CommitConfigChange(updated);
        if (vehicle.m_nview != null && vehicle.m_nview.IsValid() && vehicle.m_nview.IsOwner())
        {
          vehicle.m_nview.GetZDO()?.Set(VehicleCustomConfig.Key_VehicleName, newName);
        }
        State.SetSavedStatus($"name={newName}");
      }
      RefreshStatusBar();
    }, true);

    // Water Floatation Height editor
    var hasCustomFloat = vehicle.HasCustomFloatationHeight;
    var floatHeightInput = CreateLabeledInput(leftCol, "Water Floatation Height",
      vehicle.CustomFloatationHeight.ToString("F2", CultureInfo.InvariantCulture));
    var floatRow = CreateRow(leftCol);
    CreateButton(floatRow, hasCustomFloat ? "Custom Floatation: ON" : "Custom Floatation: OFF", 240f, () =>
    {
      if (vehicle.VehicleConfigSync == null)
      {
        State.SetErrorStatus("VehicleConfigSync is unavailable.");
        RefreshStatusBar();
        return;
      }

      var next = !vehicle.HasCustomFloatationHeight;
      var h = float.TryParse(floatHeightInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
        ? parsed
        : vehicle.CustomFloatationHeight;
      vehicle.VehicleConfigSync.Request_SyncFloatationMode(next, h);
      State.SetSavedStatus($"customFloat={next}, height={h:F2}");
      RebuildContent();
    }, true);

    CreateButton(floatRow, "Apply Floatation Height", 220f, () =>
    {
      if (vehicle.VehicleConfigSync == null)
      {
        State.SetErrorStatus("VehicleConfigSync is unavailable.");
      }
      else if (!float.TryParse(floatHeightInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
      {
        State.SetErrorStatus("Invalid floatation height number.");
      }
      else
      {
        vehicle.VehicleConfigSync.Request_SyncFloatationMode(true, parsed);
        State.SetSavedStatus($"floatHeight={parsed:F2}");
      }
      RefreshStatusBar();
    }, true);

    // Right column: Land Vehicle / Variant settings
    CreateText(rightCol, $"Vehicle Variant: {vehicle.vehicleVariant}", 20, Color.white);
    if (vehicle.LandMovementController != null && vehicle.VehicleConfigSync != null)
    {
      var cfg = vehicle.VehicleConfigSync.Config;
      var treadDistInput = CreateLabeledInput(rightCol, "Tread Distance", cfg.TreadDistance.ToString("F2", CultureInfo.InvariantCulture));
      var treadLenInput = CreateLabeledInput(rightCol, "Tread Length", cfg.TreadLength.ToString("F2", CultureInfo.InvariantCulture));
      var treadScaleInput = CreateLabeledInput(rightCol, "Tread Scale X", cfg.TreadScaleX.ToString("F2", CultureInfo.InvariantCulture));

      CreateButton(rightCol, "Save Land Vehicle Settings", 280f, () =>
      {
        if (!float.TryParse(treadDistInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var dist) ||
            !float.TryParse(treadLenInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var len) ||
            !float.TryParse(treadScaleInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out var scaleX))
        {
          State.SetErrorStatus("Invalid numeric value in land vehicle settings.");
          RefreshStatusBar();
          return;
        }

        var updated = new VehicleCustomConfig();
        updated.ApplyFrom(vehicle.VehicleConfigSync.Config);
        updated.TreadDistance = dist;
        updated.TreadLength = len;
        updated.TreadScaleX = scaleX;
        vehicle.VehicleConfigSync.Request_CommitConfigChange(updated);
        State.SetSavedStatus($"treadDist={dist:F2}, treadLen={len:F2}, scaleX={scaleX:F2}");
        RefreshStatusBar();
      }, true);
    }
    else
    {
      CreateWrappedText(rightCol, "Land vehicle tread settings appear when targeting a land vehicle.", 15, Color.gray);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderSnapshots()
  {
    if (_contentRoot == null) return;
    var subRow = CreateRow(_contentRoot);
    CreateSubTabButton(subRow, "Local", State.ActiveSnapshotsSubTab == SnapshotsSubTab.Local, () =>
    {
      State.SelectSnapshotsSubTab(SnapshotsSubTab.Local);
      RebuildContent();
    });
    CreateSubTabButton(subRow, "Public", State.ActiveSnapshotsSubTab == SnapshotsSubTab.Public, () =>
    {
      State.SelectSnapshotsSubTab(SnapshotsSubTab.Public);
      RebuildContent();
    });
    CreateSubTabButton(subRow, "Migrations", State.ActiveSnapshotsSubTab == SnapshotsSubTab.Migrations, () =>
    {
      State.SelectSnapshotsSubTab(SnapshotsSubTab.Migrations);
      RebuildContent();
    });

    if (State.ActiveSnapshotsSubTab == SnapshotsSubTab.Local)
    {
      RenderLocalSnapshots(_contentRoot);
    }
    else if (State.ActiveSnapshotsSubTab == SnapshotsSubTab.Public)
    {
      RenderPublicSnapshots(_contentRoot);
    }
    else
    {
      RenderMigrationSnapshots(_contentRoot);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static string GetSavedVehiclesFolder()
  {
    var dir = Path.Combine(Paths.ConfigPath, $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}", "SavedVehicles");
    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
    return dir;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private List<VehicleSnapshotCatalogEntry> LoadLocalSnapshotEntries()
  {
    return VehicleSnapshotCatalogFilter.LoadEntries(
      new[] { GetSavedVehiclesFolder() },
      false,
      BepInExInstalledModProvider.Instance);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderLocalSnapshots(Transform parent)
  {
    var adminBadge = VehicleAdminGate.Evaluate(_adminProvider);
    CreateWrappedText(parent,
      "Admin-only snapshot commands: Spawn and Delete.",
      16,
      adminBadge.IsAdmin ? AdminGreenColor : AdminRedColor);
    var actionRow = CreateRow(parent);
    CreateButton(actionRow, "Save Current Vehicle", 220f, () =>
    {
      VehicleStorageController.SaveClosestVehicle();
      State.SetSavedStatus("saved vehicle snapshot");
      RebuildContent();
    }, true);

    CreateButton(actionRow, "Open Folder", 150f, () =>
    {
      var folder = GetSavedVehiclesFolder();
      try
      {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
          FileName = folder,
          UseShellExecute = true
        });
        State.SetSavedStatus("opened SavedVehicles folder");
      }
      catch (Exception ex)
      {
        State.SetErrorStatus($"Could not open folder: {ex.Message}");
      }
      RefreshStatusBar();
    }, true);

    var searchInput = CreateInlineInput(actionRow, "Search...", _snapshotSearch, val =>
    {
      _snapshotSearch = val;
      RebuildContent();
    });

    CreateButton(actionRow, $"Sort: {_snapshotSortField} {(_snapshotSortAscending ? "▲" : "▼")}", 210f, () =>
    {
      _snapshotSortField = (SnapshotSortField)(((int)_snapshotSortField + 1) % 4);
      RebuildContent();
    }, true);

    CreateButton(actionRow, "Flip Order", 120f, () =>
    {
      _snapshotSortAscending = !_snapshotSortAscending;
      RebuildContent();
    }, true);

    var entries = VehicleSnapshotCatalogFilter.FilterAndSort(
      LoadLocalSnapshotEntries(), _snapshotSearch, _snapshotSortField, _snapshotSortAscending);

    if (entries.Count == 0)
    {
      CreateWrappedText(parent, $"No saved vehicles found in {GetSavedVehiclesFolder()}", 16, Color.gray);
      return;
    }

    foreach (var entry in entries)
    {
      var row = CreateRow(parent);
      var badges = string.Empty;
      if (entry.HasParseError) badges += $" [ERROR: {entry.ParseErrorMessage}]";
      if (entry.HasMissingMods) badges += $" [WARN: {entry.MissingMods.Count} missing mod(s)]";
      if (entry.NeedsMigration) badges += $" [Migrate v{entry.SchemaVersion}->v{VehicleSnapshotSchema.CurrentVersion}]";

      var originLabel = string.IsNullOrWhiteSpace(entry.PackName) ? entry.OriginType.ToString() : $"{entry.OriginType}:{entry.PackName}";
      var info = CreateText(row, $"{entry.VehicleName}  |  {entry.PieceCount} pcs  |  {originLabel}{badges}", 15,
        entry.HasParseError ? AdminRedColor : entry.HasMissingMods ? new Color(0.95f, 0.78f, 0.25f, 1f) : Color.white);
      info.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

      var fileNameNoExt = Path.GetFileNameWithoutExtension(entry.FilePath);
      if (string.Equals(_renamingSnapshotPath, entry.FilePath, StringComparison.OrdinalIgnoreCase))
      {
        var renameRow = CreateRow(parent);
        var renameInput = CreateInlineInput(renameRow, "New name...", fileNameNoExt, null);
        CreateButton(renameRow, "Save Name", 130f, () =>
        {
          if (VehicleSnapshotCatalogFilter.RenameSnapshotFile(entry.FilePath, renameInput.text, out _, out var err))
          {
            _renamingSnapshotPath = null;
            State.SetSavedStatus($"renamed to {renameInput.text.Trim()}");
            RebuildContent();
          }
          else
          {
            State.SetErrorStatus(err);
            RefreshStatusBar();
          }
        }, true);
        CreateButton(renameRow, "Cancel", 100f, () =>
        {
          _renamingSnapshotPath = null;
          RebuildContent();
        }, true);
      }
      else
      {
        var editSprite = LoadValheimVehicleAssets.VehicleSprites != null
          ? LoadValheimVehicleAssets.VehicleSprites.GetSprite(SpriteNames.EditIcon)
          : null;
        CreateIconButton(row, editSprite, "Edit", 48f, () =>
        {
          _renamingSnapshotPath = entry.FilePath;
          RebuildContent();
        }, true);
      }

      if (entry.NeedsMigration)
      {
        CreateButton(row, $"Migrate (v{entry.SchemaVersion}→v{VehicleSnapshotSchema.CurrentVersion})", 170f, () =>
        {
          var runner = new VehicleSnapshotMigrationRunner();
          var res = runner.MigrateFileWithBackup(entry.FilePath);
          if (res.Success) State.SetSavedStatus($"migrated {entry.VehicleName} to v{res.ToVersion} (backup created)");
          else State.SetErrorStatus(res.ErrorMessage ?? "Migration failed.");
          RebuildContent();
        }, true, centerText: true);
      }

      CreateButton(row, "Spawn", 100f, () =>
      {
        VehicleStorageController.SetSelectedVehicle(fileNameNoExt);
        VehicleStorageController.SpawnSelectedVehicle();
        State.SetSavedStatus($"spawned {entry.VehicleName}");
        RefreshStatusBar();
      }, adminBadge.IsInteractable && !entry.HasParseError);

      CreateButton(row, "Delete", 100f, () =>
      {
        if (File.Exists(entry.FilePath)) File.Delete(entry.FilePath);
        State.SetSavedStatus($"deleted {entry.VehicleName}");
        RebuildContent();
      }, adminBadge.IsInteractable);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void EnsureRemoteSourcesLoaded()
  {
    if (_remoteSourcesLoaded) return;
    _remoteSourcesLoaded = true;
    var path = Path.Combine(Paths.ConfigPath, $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}", "RemoteVehicleSources.json");
    if (File.Exists(path))
    {
      try { _remoteSources.LoadFromJson(File.ReadAllText(path)); }
      catch { /* keep default source */ }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void SaveRemoteSources()
  {
    var dir = Path.Combine(Paths.ConfigPath, $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}");
    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "RemoteVehicleSources.json"), _remoteSources.SerializeJson());
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderPublicSnapshots(Transform parent)
  {
    EnsureRemoteSourcesLoaded();
    if (_selectedRemoteSourceIndex >= _remoteSources.Sources.Count) _selectedRemoteSourceIndex = 0;
    var activeSource = _remoteSources.Sources[_selectedRemoteSourceIndex];

    // Source selector row
    var sourceRow = CreateRow(parent);
    for (var i = 0; i < _remoteSources.Sources.Count; i++)
    {
      var idx = i;
      var src = _remoteSources.Sources[i];
      CreateSubTabButton(sourceRow, $"{src.PackName} ({src.Branch})", idx == _selectedRemoteSourceIndex, () =>
      {
        _selectedRemoteSourceIndex = idx;
        _publicVehicles.Clear();
        RebuildContent();
      });
    }

    var topRow = CreateRow(parent);
    CreateButton(topRow, _isLoadingPublicVehicles ? "Loading..." : $"Refresh: {activeSource.PackName}", 320f, () =>
    {
      if (_isLoadingPublicVehicles) return;
      _isLoadingPublicVehicles = true;
      _publicLoadError = string.Empty;
      RebuildContent();
      _ = LoadPublicVehiclesAsync(activeSource);
    }, !_isLoadingPublicVehicles);

    if (_selectedRemoteSourceIndex > 0)
    {
      CreateButton(topRow, "Remove Source", 160f, () =>
      {
        _remoteSources.RemoveAt(_selectedRemoteSourceIndex);
        _selectedRemoteSourceIndex = 0;
        SaveRemoteSources();
        State.SetSavedStatus("removed remote source");
        RebuildContent();
      }, true);
    }

    // Add GitHub Remote Source (supports any branch!)
    var addCard = CreateColumnCard(parent, "AddRemoteSourceCard");
    CreateText(addCard, "Add Remote Pack Source (GitHub Branch or Thunderstore)", 17, Color.white);
    var ghRow = CreateRow(addCard);
    var packNameIn = CreateInlineInput(ghRow, "Pack Name", "My Branch Pack", null);
    var ownerRepoIn = CreateInlineInput(ghRow, "owner/repo", "zolantris/ValheimMods", null);
    var branchIn = CreateInlineInput(ghRow, "branch", "main", null);
    var pathIn = CreateInlineInput(ghRow, "folder", "vehicle-snapshots", null);
    CreateButton(ghRow, "Add GitHub", 140f, () =>
    {
      if (!_remoteSources.AddGitHubSource(packNameIn.text, ownerRepoIn.text, branchIn.text, pathIn.text, out var err))
      {
        State.SetErrorStatus(err);
        RefreshStatusBar();
        return;
      }

      _selectedRemoteSourceIndex = _remoteSources.Sources.Count - 1;
      SaveRemoteSources();
      State.SetSavedStatus($"added {ownerRepoIn.text}@{branchIn.text}");
      RebuildContent();
    }, true);

    var tsRow = CreateRow(addCard);
    var tsNameIn = CreateInlineInput(tsRow, "Thunderstore Pack Name", string.Empty, null);
    var tsUrlIn = CreateInlineInput(tsRow, "https://.../manifest.json", string.Empty, null);
    CreateButton(tsRow, "Add Thunderstore", 180f, () =>
    {
      if (!_remoteSources.AddThunderstoreSource(tsNameIn.text, tsUrlIn.text, out var err))
      {
        State.SetErrorStatus(err);
        RefreshStatusBar();
        return;
      }

      _selectedRemoteSourceIndex = _remoteSources.Sources.Count - 1;
      SaveRemoteSources();
      State.SetSavedStatus("added Thunderstore source");
      RebuildContent();
    }, true);

    if (!string.IsNullOrWhiteSpace(_publicLoadError))
    {
      CreateWrappedText(parent, $"Error: {_publicLoadError}", 15, AdminRedColor);
    }

    if (_publicVehicles.Count == 0 && !_isLoadingPublicVehicles)
    {
      CreateWrappedText(parent, $"Click Refresh to list vehicles from {activeSource.PackName}.", 15, Color.gray);
      return;
    }

    foreach (var desc in _publicVehicles)
    {
      var row = CreateRow(parent);
      var lbl = CreateText(row, $"{desc.Name}  |  {desc.PackName} ({desc.OriginSource})", 15, Color.white);
      lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
      CreateButton(row, "Download", 130f, () =>
      {
        _ = DownloadPublicVehicleAsync(desc);
      }, true);
    }
  }

  private static readonly RemoteJsonClient SharedRemoteJsonClient = new();

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private async Task LoadPublicVehiclesAsync(RemoteVehiclePackSource source)
  {
    try
    {
      var service = new RemoteVehiclePackService(SharedRemoteJsonClient);
      var list = await service.ListVehiclesAsync(source).ConfigureAwait(false);
      _publicVehicles = list;
    }
    catch (Exception ex)
    {
      _publicLoadError = ex.Message;
    }
    finally
    {
      _isLoadingPublicVehicles = false;
      _needsRebuildFromAsync = true;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private async Task DownloadPublicVehicleAsync(RemoteVehicleDescriptor desc)
  {
    try
    {
      var service = new RemoteVehiclePackService(SharedRemoteJsonClient);
      var res = await service.DownloadAndSanitizeAsync(desc).ConfigureAwait(false);
      if (!res.Success || string.IsNullOrWhiteSpace(res.SerializedJson))
      {
        State.SetErrorStatus(res.ErrorMessage ?? "Download failed.");
      }
      else
      {
        var outPath = Path.Combine(GetSavedVehiclesFolder(), $"{desc.Name}.json");
        File.WriteAllText(outPath, res.SerializedJson);
        State.SetSavedStatus($"downloaded {desc.Name}");
      }
    }
    catch (Exception ex)
    {
      State.SetErrorStatus(ex.Message);
    }
    finally
    {
      _needsRebuildFromAsync = true;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderMigrationSnapshots(Transform parent)
  {
    var runner = new VehicleSnapshotMigrationRunner();
    var pending = LoadLocalSnapshotEntries().Where(e => e.NeedsMigration).ToList();

    if (pending.Count == 0)
    {
      CreateWrappedText(parent, $"All local snapshots are up to date (Schema v{VehicleSnapshotSchema.CurrentVersion}).", 16, AdminGreenColor);
      return;
    }

    CreateWrappedText(parent,
      "Migrations upgrade older snapshot JSON files to the current schema (creating a .bak backup automatically).",
      16, new Color(0.85f, 0.90f, 0.96f, 1f));

    foreach (var step in runner.GetPendingMigrations(VehicleSnapshotSchema.LegacyDefaultSemVer))
    {
      CreateWrappedText(parent, $"  • v{step.FromVersion} → v{step.ToVersion}: {step.Description}", 15, Color.gray);
    }

    CreateButton(parent, $"Migrate All ({pending.Count})", 240f, () =>
    {
      var migrated = 0;
      foreach (var item in pending)
      {
        if (runner.MigrateFileWithBackup(item.FilePath).Success) migrated++;
      }
      State.SetSavedStatus($"migrated {migrated}/{pending.Count} snapshots");
      RebuildContent();
    }, true);

    foreach (var item in pending)
    {
      var row = CreateRow(parent);
      var lbl = CreateText(row, $"{item.VehicleName}  (v{item.SchemaVersion} -> v{VehicleSnapshotSchema.CurrentVersion})", 15, Color.white);
      lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
      CreateButton(row, "Migrate", 120f, () =>
      {
        var res = runner.MigrateFileWithBackup(item.FilePath);
        if (res.Success) State.SetSavedStatus($"migrated {item.VehicleName}");
        else State.SetErrorStatus(res.ErrorMessage ?? "Migration failed.");
        RebuildContent();
      }, true);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static InputField CreateLabeledInput(Transform parent, string label, string initialValue)
  {
    var row = CreateRow(parent);
    var lbl = CreateText(row, label, 16, Color.white);
    var lblLe = lbl.gameObject.AddComponent<LayoutElement>();
    lblLe.minWidth = 200f;
    lblLe.preferredWidth = 220f;
    lblLe.flexibleWidth = 0f;
    return CreateInlineInput(row, string.Empty, initialValue, null);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static InputField CreateInlineInput(Transform parent, string placeholder, string initialValue, Action<string>? onEndEdit)
  {
    var go = new GameObject("InputField", typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = 38f;
    le.preferredHeight = 38f;
    le.flexibleWidth = 1f;
    go.GetComponent<Image>().color = new Color(0.22f, 0.18f, 0.14f, 1f);

    var textComp = CreateText(go.transform, initialValue, 16, Color.white);
    StretchRect((RectTransform)textComp.transform, 8f, 4f);

    var phComp = CreateText(go.transform, placeholder, 16, Color.gray);
    StretchRect((RectTransform)phComp.transform, 8f, 4f);

    var input = go.GetComponent<InputField>();
    input.textComponent = textComp;
    input.placeholder = phComp;
    input.text = initialValue;
    if (onEndEdit != null)
    {
      input.onEndEdit.AddListener(val => onEndEdit(val));
    }

    return input;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderModInfo()
  {
    if (_contentRoot == null) return;
    EnsureModInfoView().Render(_contentRoot);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void CreateSubTabButton(Transform parent, string label, bool active, Action onClick)
  {
    Widgets.CreateSubTabButton(parent, label, active, onClick);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private VehicleGuiModInfoView EnsureModInfoView()
  {
    return _modInfoView ??= new VehicleGuiModInfoView(State, _guiHost, Widgets, ImageLoader, RebuildContent, ModMessagePrompt.ResetSeenMessages);
  }

  internal sealed class PanelGuiHost : IVehicleGuiHost
  {
    private readonly VehicleUIPanel _panel;

    public PanelGuiHost(VehicleUIPanel panel)
    {
      _panel = panel;
    }

    public string PluginVersion
    {
      [ExcludeFromCodeCoverage(Justification = "Bridges to Valheim plugin metadata.")]
      get => ValheimRAFT_API.GetPluginVersion();
    }

    public string? ReadDocFile(string relativePath)
    {
      return ModDocDiscoveryService.TryReadModDoc(null, relativePath);
    }

    public IReadOnlyList<ModDocEntry> GetModDocs()
    {
      return ModDocDiscoveryService.DiscoverLoadedModDocs();
    }

    public string? ReadModDocFile(string modId, string relativePath)
    {
      return ModDocDiscoveryService.TryReadModDoc(modId, relativePath);
    }

    [ExcludeFromCodeCoverage(Justification = "Bridges to the BepInEx-backed seen store; logic is covered by ModMessageSeenStore.")]
    public int CountUnseenModMessages()
    {
      return ModMessagePrompt.Store.CountUnseen(ModMessageCatalog.Messages);
    }

    [ExcludeFromCodeCoverage(Justification = "Bridges to the BepInEx-backed seen store; logic is covered by ModMessageSeenStore.")]
    public void MarkModMessagesSeen()
    {
      ModMessagePrompt.Store.MarkSeen(ModMessageCatalog.Messages, PluginVersion);
    }


    [ExcludeFromCodeCoverage(Justification = "Calls Application.OpenURL.")]
    public void OpenUrl(string url)
    {
      Application.OpenURL(url);
      _panel.State.SetSavedStatus($"opened {url}");
      _panel.RefreshStatusBar();
    }

    [ExcludeFromCodeCoverage(Justification = "Unity uGUI host bridge to the panel's Chainloader-backed Validation view.")]
    public void RenderAdditionalInfo(Transform parent)
    {
      _panel.RenderValidationInfo(parent);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderValidationInfo(Transform parent)
  {
    _cachedBinaryReports = BuildCurrentBinaryReports();

    var titleRow = VehicleGuiListComponent.CreateHorizontalRow(parent, 34f);
    var titleText = CreateText(titleRow, ModTranslations.BinaryUI_Title, 19, Color.white);
    var titleLe = titleText.gameObject.AddComponent<LayoutElement>();
    titleLe.flexibleWidth = 1f;

    var viewToggleLabel = _showBinaryDiagram ? ModTranslations.BinaryUI_ViewTable : ModTranslations.BinaryUI_ViewDiagram;
    var viewToggleBtn = CreateButton(titleRow, viewToggleLabel, 145f, () =>
    {
      _showBinaryDiagram = !_showBinaryDiagram;
      if (!_showBinaryDiagram)
      {
        _selectedBinaryDiagramNode = null;
      }

      RebuildContent();
    }, interactable: true, centerText: true);
    var viewToggleLe = viewToggleBtn.GetComponent<LayoutElement>();
    if (viewToggleLe != null)
    {
      viewToggleLe.flexibleWidth = 0f;
    }

    var mermaidBtn = CreateButton(titleRow, ModTranslations.BinaryUI_CopyMermaid, 150f, () =>
    {
      var mermaid = ModBinaryInfoService.BuildMermaidDependencyGraph(_cachedBinaryReports);
      GUIUtility.systemCopyBuffer = mermaid;
      State.SetSavedStatus(ModTranslations.BinaryUI_MermaidCopied);
      RefreshStatusBar();
    }, interactable: true, centerText: true);
    var mermaidLe = mermaidBtn.GetComponent<LayoutElement>();
    if (mermaidLe != null)
    {
      mermaidLe.flexibleWidth = 0f;
    }

    if (_showBinaryDiagram)
    {
      DependencyGraphDiagramView.Render(
        parent,
        _cachedBinaryReports,
        _selectedBinaryDiagramNode,
        assemblyName =>
        {
          _selectedBinaryDiagramNode = string.Equals(_selectedBinaryDiagramNode, assemblyName, StringComparison.OrdinalIgnoreCase)
            ? null
            : assemblyName;
          RebuildContent();
        },
        CreateText);
      return;
    }

    VehicleGuiListComponent.CreateListControls(
      parent,
      _binaryListState,
      GetBinarySortLabel(_binarySortField),
      ModTranslations.BinaryUI_SearchPlaceholder,
      RefreshBinaryValidationRows,
      () =>
      {
        _binarySortField = GetNextBinarySortField(_binarySortField);
        RebuildContent();
      });

    RenderBinaryTableHeader(parent);

    var rowsObj = new GameObject("BinaryValidationRows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    rowsObj.transform.SetParent(parent, false);
    var rowsLayout = rowsObj.GetComponent<VerticalLayoutGroup>();
    rowsLayout.spacing = 4f;
    rowsLayout.childControlWidth = true;
    rowsLayout.childControlHeight = true;
    rowsLayout.childForceExpandWidth = true;
    rowsLayout.childForceExpandHeight = false;
    var rowsLe = rowsObj.GetComponent<LayoutElement>();
    rowsLe.flexibleWidth = 1f;
    _binaryTableRowsRoot = rowsObj.transform;

    RefreshBinaryValidationRows();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; binary report evaluation is covered by ModBinaryInfoService tests.")]
  private static List<BinaryVersionReport> BuildCurrentBinaryReports()
  {
    var detected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
    {
      var name = asm.GetName();
      if (!string.IsNullOrWhiteSpace(name.Name) && name.Version != null)
      {
        detected[name.Name] = name.Version.ToString();
      }
    }

    if (Chainloader.PluginInfos != null)
    {
      foreach (var kvp in Chainloader.PluginInfos)
      {
        var meta = kvp.Value?.Metadata;
        if (meta != null && !string.IsNullOrWhiteSpace(meta.Name) && meta.Version != null)
        {
          detected[meta.Name] = meta.Version.ToString();
        }
      }
    }

    var required = ModBinaryInfoService.GetDefaultRequiredBinaries(ValheimRAFT_API.GetPluginVersion());
    return ModBinaryInfoService.EvaluateBinaries(required, detected);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI table header adapter.")]
  private void RenderBinaryTableHeader(Transform parent)
  {
    var header = new GameObject("BinaryTableHeader", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    header.transform.SetParent(parent, false);
    header.GetComponent<Image>().color = new Color(0.18f, 0.21f, 0.26f, 0.95f);

    var hlg = header.GetComponent<HorizontalLayoutGroup>();
    hlg.spacing = 8f;
    hlg.padding = new RectOffset(8, 8, 4, 4);
    hlg.childAlignment = TextAnchor.MiddleLeft;
    hlg.childControlWidth = true;
    hlg.childControlHeight = true;
    hlg.childForceExpandWidth = false;
    hlg.childForceExpandHeight = false;

    var le = header.GetComponent<LayoutElement>();
    le.minHeight = 32f;
    le.preferredHeight = 32f;
    le.flexibleHeight = 0f;
    le.flexibleWidth = 1f;

    AddBinaryHeaderColumn(header.transform, ModTranslations.BinaryUI_ColName, BinarySortField.Name, 220f, 0.8f);
    AddBinaryHeaderColumn(header.transform, ModTranslations.BinaryUI_ColRequirement, BinarySortField.Requirement, 280f, 1.3f);
    AddBinaryHeaderColumn(header.transform, ModTranslations.BinaryUI_ColVersion, BinarySortField.Version, 175f, 0.5f);
    AddBinaryHeaderColumn(header.transform, ModTranslations.BinaryUI_ColStatus, BinarySortField.Status, 110f, 0f);

    var detailsHeader = CreateText(header.transform, ModTranslations.BinaryUI_ColDetails, 14, new Color(0.86f, 0.86f, 0.86f, 1f));
    detailsHeader.alignment = TextAnchor.MiddleCenter;
    var detailsLe = detailsHeader.gameObject.AddComponent<LayoutElement>();
    detailsLe.minWidth = 115f;
    detailsLe.preferredWidth = 120f;
    detailsLe.flexibleWidth = 0f;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI column header adapter.")]
  private void AddBinaryHeaderColumn(Transform parent, string label, BinarySortField field, float minWidth, float flexibleWidth)
  {
    var isActive = _binarySortField == field;
    var arrow = isActive ? $" {GuiListFilterCore.GetSortDirectionArrow(_binaryListState.SortAscending)}" : string.Empty;
    var display = isActive ? $"<b>{label}{arrow}</b>" : label;

    var colObj = new GameObject($"Header_{field}", typeof(RectTransform), typeof(Button), typeof(Image), typeof(LayoutElement));
    colObj.transform.SetParent(parent, false);
    colObj.GetComponent<Image>().color = isActive
      ? new Color(0.32f, 0.25f, 0.14f, 0.85f)
      : new Color(0f, 0f, 0f, 0f);

    var colLe = colObj.GetComponent<LayoutElement>();
    colLe.minWidth = minWidth;
    colLe.preferredWidth = minWidth;
    colLe.flexibleWidth = flexibleWidth;
    colLe.minHeight = 26f;
    colLe.preferredHeight = 26f;

    var text = CreateText(colObj.transform, display, 14, isActive ? new Color(1f, 0.88f, 0.62f, 1f) : new Color(0.90f, 0.90f, 0.90f, 1f));
    text.supportRichText = true;
    var rt = (RectTransform)text.transform;
    rt.anchorMin = Vector2.zero;
    rt.anchorMax = Vector2.one;
    rt.offsetMin = new Vector2(4f, 0f);
    rt.offsetMax = new Vector2(-4f, 0f);

    var btn = colObj.GetComponent<Button>();
    btn.onClick.AddListener(() =>
    {
      if (_binarySortField == field)
      {
        _binaryListState.ToggleSortDirection();
      }
      else
      {
        _binarySortField = field;
        _binaryListState.SetSortAscending(true);
      }

      RebuildContent();
    });
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI rows adapter; sorting and filtering are covered by ModBinaryInfoService tests.")]
  private void RefreshBinaryValidationRows()
  {
    if (_binaryTableRowsRoot == null) return;

    for (var i = _binaryTableRowsRoot.childCount - 1; i >= 0; i--)
    {
      var child = _binaryTableRowsRoot.GetChild(i).gameObject;
      child.SetActive(false);
      Destroy(child);
    }

    var filtered = ModBinaryInfoService.FilterAndSort(
      _cachedBinaryReports,
      _binaryListState.SearchQuery,
      _binarySortField,
      _binaryListState.SortAscending);

    if (filtered.Count == 0)
    {
      CreateWrappedText(_binaryTableRowsRoot, ModTranslations.BinaryUI_EmptyState, 15, new Color(0.75f, 0.75f, 0.75f, 1f));
      return;
    }

    var showTreeIndent = _binarySortField == BinarySortField.Tree;
    for (var i = 0; i < filtered.Count; i++)
    {
      var report = filtered[i];
      var isExpanded = _expandedBinaryDetails.Contains(report.AssemblyName);
      var statusColor = GetBinaryStatusColor(report.Status);
      var statusLabel = report.Status == BinaryVersionStatus.NotInstalled ? "Optional" : report.Status.ToString();

      var rowObj = new GameObject($"BinaryRow_{report.AssemblyName}", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      rowObj.transform.SetParent(_binaryTableRowsRoot, false);
      rowObj.GetComponent<Image>().color = i % 2 == 0
        ? new Color(0.11f, 0.12f, 0.14f, 0.78f)
        : new Color(0.14f, 0.15f, 0.18f, 0.78f);

      var hlg = rowObj.GetComponent<HorizontalLayoutGroup>();
      hlg.spacing = 8f;
      hlg.padding = new RectOffset(8, 8, 8, 8);
      hlg.childAlignment = TextAnchor.MiddleLeft;
      hlg.childControlWidth = true;
      hlg.childControlHeight = true;
      hlg.childForceExpandWidth = false;
      hlg.childForceExpandHeight = false;

      var rowLe = rowObj.GetComponent<LayoutElement>();
      rowLe.minHeight = 46f;
      rowLe.preferredHeight = -1f;
      rowLe.flexibleWidth = 1f;

      var indentPrefix = showTreeIndent && report.TreeDepth > 0
        ? $"{new string(' ', report.TreeDepth * 2)}└ "
        : string.Empty;
      var nameTxt = CreateText(rowObj.transform, $"{indentPrefix}{report.AssemblyName}", 15, Color.white);
      var nameLe = nameTxt.gameObject.AddComponent<LayoutElement>();
      nameLe.minWidth = 220f;
      nameLe.preferredWidth = 220f;
      nameLe.flexibleWidth = 0.8f;

      var reqSummary = ModBinaryInfoService.FormatRequirementSummary(report);
      var reqColor = report.IsOptional ? new Color(0.84f, 0.84f, 0.72f, 1f) : new Color(0.75f, 0.90f, 1f, 1f);
      var reqTxt = CreateWrappedText(rowObj.transform, reqSummary, 13, reqColor);
      var reqLe = reqTxt.gameObject.AddComponent<LayoutElement>();
      reqLe.minWidth = 280f;
      reqLe.preferredWidth = 320f;
      reqLe.flexibleWidth = 1.4f;

      var versionTxt = CreateText(rowObj.transform, $"{report.DetectedVersion} (req {report.RequiredVersion})", 14, Color.white);
      var versionLe = versionTxt.gameObject.AddComponent<LayoutElement>();
      versionLe.minWidth = 175f;
      versionLe.preferredWidth = 175f;
      versionLe.flexibleWidth = 0.5f;

      var statusTxt = CreateText(rowObj.transform, $"[{statusLabel}]", 14, statusColor);
      var statusLe = statusTxt.gameObject.AddComponent<LayoutElement>();
      statusLe.minWidth = 110f;
      statusLe.preferredWidth = 110f;
      statusLe.flexibleWidth = 0f;

      var capturedReport = report;
      var detailsBtn = CreateButton(rowObj.transform, ModTranslations.BinaryUI_ViewReadme, 115f, () =>
      {
        OpenModReadmeOverlay(capturedReport);
      }, interactable: true, centerText: true);
      var btnLe = detailsBtn.GetComponent<LayoutElement>();
      if (btnLe != null)
      {
        btnLe.minWidth = 115f;
        btnLe.preferredWidth = 120f;
        btnLe.flexibleWidth = 0f;
        btnLe.minHeight = 38f;
        btnLe.preferredHeight = 38f;
      }

      if (isExpanded)
      {
        RenderBinaryDetailsDrawer(_binaryTableRowsRoot, report);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI overlay host adapter; layout and fallback resolution are covered by ModReadmeOverlayView tests.")]
  private void OpenModReadmeOverlay(BinaryVersionReport report, string? relativePath = null)
  {
    if (_panelRoot == null || report == null) return;
    CloseModReadmeOverlay();

    var path = string.IsNullOrWhiteSpace(relativePath)
      ? VehicleGuiDocNavigation.ReadmePath
      : relativePath!.Trim();
    var markdown = ModReadmeOverlayView.ResolveModMarkdown(report, path);

    _modReadmeOverlay = ModReadmeOverlayView.Render(
      _panelRoot.transform,
      report,
      path,
      markdown,
      CloseModReadmeOverlay,
      () => OpenModReadmeOverlay(report, VehicleGuiDocNavigation.ReadmePath),
      (contentParent, md) =>
      {
        var renderer = new VehicleGuiMarkdownRenderer(
          Widgets,
          ImageLoader,
          _guiHost.OpenUrl,
          subPath => OpenModReadmeOverlay(report, subPath));
        renderer.Render(contentParent, md);
      },
      CreateText,
      (p, label, width, onClick, interactable) => CreateButton(p, label, width, onClick, interactable, centerText: true));
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI overlay lifecycle helper.")]
  private void CloseModReadmeOverlay()
  {
    if (_modReadmeOverlay == null) return;
    _modReadmeOverlay.SetActive(false);
    Destroy(_modReadmeOverlay);
    _modReadmeOverlay = null;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI details drawer adapter.")]
  private void RenderBinaryDetailsDrawer(Transform parent, BinaryVersionReport report)
  {
    var drawer = new GameObject($"BinaryDetails_{report.AssemblyName}", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    drawer.transform.SetParent(parent, false);
    drawer.GetComponent<Image>().color = new Color(0.08f, 0.10f, 0.13f, 0.92f);

    var vlg = drawer.GetComponent<VerticalLayoutGroup>();
    vlg.spacing = 2f;
    vlg.padding = new RectOffset(28, 12, 6, 8);
    vlg.childControlWidth = true;
    vlg.childControlHeight = true;
    vlg.childForceExpandWidth = true;
    vlg.childForceExpandHeight = false;

    var le = drawer.GetComponent<LayoutElement>();
    le.flexibleWidth = 1f;

    CreateText(drawer.transform, ModTranslations.BinaryUI_RequiredDepsLabel, 13, new Color(0.88f, 0.88f, 0.92f, 1f));
    if (report.DependencyDetails == null || report.DependencyDetails.Count == 0)
    {
      CreateText(drawer.transform, $"• {ModTranslations.BinaryUI_NoDeps}", 13, new Color(0.70f, 0.72f, 0.75f, 1f));
      return;
    }

    for (var i = 0; i < report.DependencyDetails.Count; i++)
    {
      var dep = report.DependencyDetails[i];
      var depColor = GetBinaryStatusColor(dep.Status);
      var depRow = VehicleGuiListComponent.CreateHorizontalRow(drawer.transform, 22f);
      var depName = CreateText(depRow, $"• {dep.AssemblyName} (req {dep.RequiredVersion} | detected {dep.DetectedVersion})", 13, new Color(0.88f, 0.90f, 0.92f, 1f));
      var depNameLe = depName.gameObject.AddComponent<LayoutElement>();
      depNameLe.flexibleWidth = 1f;

      var depStatus = CreateText(depRow, $"[{dep.Status}]", 13, depColor);
      var depStatusLe = depStatus.gameObject.AddComponent<LayoutElement>();
      depStatusLe.minWidth = 100f;
      depStatusLe.preferredWidth = 110f;
      depStatusLe.flexibleWidth = 0f;
    }
  }

  internal static Color GetBinaryStatusColor(BinaryVersionStatus status)
  {
    return status == BinaryVersionStatus.Ok
      ? AdminGreenColor
      : status == BinaryVersionStatus.Outdated
        ? new Color(0.95f, 0.78f, 0.25f, 1f)
        : status == BinaryVersionStatus.NotInstalled
          ? new Color(0.72f, 0.72f, 0.72f, 1f)
          : AdminRedColor;
  }

  internal static string GetBinarySortLabel(BinarySortField field)
  {
    return field switch
    {
      BinarySortField.Tree => ModTranslations.BinaryUI_SortTree,
      BinarySortField.Name => ModTranslations.BinaryUI_SortName,
      BinarySortField.Requirement => ModTranslations.BinaryUI_SortRequirement,
      BinarySortField.Version => ModTranslations.BinaryUI_SortVersion,
      BinarySortField.Status => ModTranslations.BinaryUI_SortStatus,
      _ => ModTranslations.BinaryUI_SortTree
    };
  }

  internal static BinarySortField GetNextBinarySortField(BinarySortField field)
  {
    return field switch
    {
      BinarySortField.Tree => BinarySortField.Name,
      BinarySortField.Name => BinarySortField.Requirement,
      BinarySortField.Requirement => BinarySortField.Version,
      BinarySortField.Version => BinarySortField.Status,
      _ => BinarySortField.Tree
    };
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderDebugger()
  {
    if (_contentRoot == null) return;
    var adminBadge = VehicleAdminGate.Evaluate(_adminProvider);

    var (leftCol, rightCol) = CreateTwoColumns(_contentRoot);

    CreateText(leftCol, "Maintenance & Physics", 20, Color.white);
    CreateAdminActionRow(leftCol, "Toggle Creative Mode", adminBadge, () =>
    {
      VehicleCommands.ToggleCreativeMode();
      State.SetSavedStatus("toggled creative mode");
      RefreshStatusBar();
    });

    if (ModEnvironment.IsDebug)
    {
      CreateAdminActionRow(leftCol, "Rebuild Vehicle Bounds (Dev)", adminBadge, () =>
      {
        var resolution = ResolveTargetVehicle();
        if (!resolution.Success || resolution.Target == null || resolution.Target.PiecesController == null)
        {
          State.SetErrorStatus(resolution.Success ? "Target vehicle has no PiecesController." : resolution.ErrorMessage);
        }
        else
        {
          resolution.Target.PiecesController.ForceRebuildBounds();
          State.SetSavedStatus("rebuilt vehicle bounds");
        }
        RefreshStatusBar();
      });
    }

    CreateButton(leftCol, "Hull Debugger (Convex Hull)", 280f, () =>
    {
      VehicleGui.ToggleConvexHullDebugger();
      State.SetSavedStatus("toggled convex hull debugger");
      RefreshStatusBar();
    }, true);

    CreateButton(leftCol, "Physics / Collider Debugger", 280f, () =>
    {
      VehicleGui.ToggleColliderDebugger();
      State.SetSavedStatus("toggled collider/physics debugger");
      RefreshStatusBar();
    }, true);

    CreateButton(leftCol, "Scan Collider Conflicts", 280f, () =>
    {
      RunVehicleColliderAudit(false);
    }, true);

    CreateButton(leftCol, ModTranslations.GuiAutoIgnoreColliderConflicts, 280f, () =>
    {
      RunVehicleColliderAudit(true);
    }, true);

    if (!string.IsNullOrEmpty(_colliderAuditSummary))
    {
      CreateWrappedText(leftCol, _colliderAuditSummary!, 14, new Color(0.95f, 0.88f, 0.65f, 1f));
    }

    CreateAdminActionRow(leftCol, ModTranslations.GuiFlipShip, adminBadge, () =>
    {
      var helper = ResolveOnboardDebugHelper(Player.m_localPlayer);
      if (helper == null)
      {
        State.SetErrorStatus(ModTranslations.GuiFlipShipNotOnboardError);
      }
      else
      {
        helper.FlipShip();
        State.SetSavedStatus(ModTranslations.GuiFlipShipSuccess);
      }
      RefreshStatusBar();
    });

    CreateText(rightCol, ModTranslations.GuiDestructiveActions, 20, AdminRedColor);
    CreateWrappedText(rightCol, VehicleSailRemovalService.SailDeletionCubeWarning, 15, AdminRedColor);

    var confirmSails = State.PendingConfirmationAction == "delete_sails";
    CreateDestructiveConfirmRow(rightCol,
      confirmSails ? ModTranslations.GuiConfirmDeleteAllSails : ModTranslations.GuiDeleteAllSails,
      confirmSails,
      adminBadge,
      () =>
      {
        if (!confirmSails)
        {
          State.RequestConfirmation("delete_sails");
          RebuildContent();
          return;
        }

        State.ClearConfirmation();
        var resolution = ResolveTargetVehicle();
        if (!resolution.Success || resolution.Target == null || resolution.Target.PiecesController == null)
        {
          State.SetErrorStatus(resolution.Success ? ModTranslations.GuiTargetNoPiecesControllerError : resolution.ErrorMessage);
          RebuildContent();
          return;
        }

        var result = VehicleSailRemovalService.DeleteAllSails(new UnityVehicleSailTarget(resolution.Target), adminBadge.IsAdmin);
        if (result.Success) State.SetSavedStatus(result.Message);
        else State.SetErrorStatus(result.Message);
        RebuildContent();
      });

    var confirmVehicle = State.PendingConfirmationAction == "delete_vehicle";
    CreateDestructiveConfirmRow(rightCol,
      confirmVehicle ? ModTranslations.GuiConfirmDeleteVehicle : ModTranslations.GuiDeleteVehicle,
      confirmVehicle,
      adminBadge,
      () =>
      {
        if (!confirmVehicle)
        {
          State.RequestConfirmation("delete_vehicle");
          RebuildContent();
          return;
        }

        State.ClearConfirmation();
        var resolution = ResolveTargetVehicle();
        var target = resolution.Success ? resolution.Target : null;
        if (VehicleCommands.DestroyVehicle(target))
        {
          State.SetSavedStatus(ModTranslations.GuiDeleteVehicleSuccess);
        }
        else
        {
          State.SetErrorStatus(resolution.Success ? ModTranslations.GuiDeleteVehicleError : resolution.ErrorMessage);
        }
        RebuildContent();
      });

    RenderWorldVehiclesDebugSection(_contentRoot, adminBadge);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; world vehicle filtering, sorting, and prefab aggregation are tested in WorldVehicleDebugCore.")]
  private void HandleWorldVehiclesReceived(List<WorldVehicleEntry> entries)
  {
    _worldVehicles = entries ?? new List<WorldVehicleEntry>();
    _isLoadingWorldVehicles = false;
    _worldVehiclesLoaded = true;
    if (State.IsOpen && State.ActiveTab == VehicleGuiTab.Debugger)
    {
      _needsRebuildFromAsync = true;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; world vehicle filtering, sorting, and prefab aggregation are tested in WorldVehicleDebugCore.")]
  private void RequestWorldVehiclesRefresh()
  {
    _isLoadingWorldVehicles = true;
    var refPos = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
    if (!VehicleDeletionRPC.RequestWorldVehicles(refPos))
    {
      _isLoadingWorldVehicles = false;
      State.SetErrorStatus(ModTranslations.GuiWorldVehiclesQueryError);
      RefreshStatusBar();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; world vehicle filtering, sorting, and prefab aggregation are tested in WorldVehicleDebugCore.")]
  private void RenderWorldVehiclesDebugSection(Transform parent, AdminGateBadge adminBadge)
  {
    var worldCard = CreateColumnCard(parent, "WorldVehiclesCard");
    var headerRow = VehicleGuiListComponent.CreateHorizontalRow(worldCard, 44f);
    _worldVehiclesHeaderText = CreateText(headerRow, string.Format(ModTranslations.GuiWorldVehiclesHeader, _worldVehicles.Count), 20, Color.white);
    VehicleGuiListComponent.AddActionSpacer(headerRow);

    if (!adminBadge.IsAdmin)
    {
      var badgeTxt = CreateText(headerRow, adminBadge.BadgeText, 16, AdminRedColor);
      var badgeLe = badgeTxt.gameObject.AddComponent<LayoutElement>();
      badgeLe.minWidth = 110f;
      badgeLe.preferredWidth = 120f;
      badgeLe.flexibleWidth = 0f;
    }

    CreateButton(headerRow, ModTranslations.GuiRefresh, 130f, () =>
    {
      RequestWorldVehiclesRefresh();
      RebuildWorldVehiclesListOnly();
    }, true, centerText: true);

    var searchInput = VehicleGuiListComponent.CreateListControls(
      worldCard,
      State.WorldVehiclesListState,
      ModTranslations.GuiSortDistance,
      ModTranslations.GuiSearchWorldVehicles,
      RebuildWorldVehiclesListOnly);

    var controlsRow = searchInput != null ? searchInput.transform.parent : null;
    if (controlsRow != null)
    {
      var sortButton = controlsRow.GetComponentInChildren<Button>(true);
      _worldVehiclesSortArrowText = sortButton != null ? sortButton.GetComponentInChildren<Text>(true) : null;
    }

    var listGo = new GameObject("WorldVehiclesListContainer", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    listGo.transform.SetParent(worldCard, false);
    var vl = listGo.GetComponent<VerticalLayoutGroup>();
    vl.spacing = 8f;
    vl.childControlWidth = true;
    vl.childControlHeight = true;
    vl.childForceExpandWidth = true;
    vl.childForceExpandHeight = false;
    _worldVehiclesListContainer = listGo.transform;

    if (!_worldVehiclesLoaded && !_isLoadingWorldVehicles)
    {
      RequestWorldVehiclesRefresh();
    }

    RebuildWorldVehiclesListOnly();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; world vehicle filtering, sorting, and prefab aggregation are tested in WorldVehicleDebugCore.")]
  private void RebuildWorldVehiclesListOnly()
  {
    if (_worldVehiclesSortArrowText != null)
    {
      _worldVehiclesSortArrowText.text = GuiListFilterCore.GetSortDirectionArrow(State.WorldVehiclesListState.SortAscending);
    }

    if (_worldVehiclesListContainer == null) return;
    ClearChildren(_worldVehiclesListContainer);

    if (_isLoadingWorldVehicles && !_worldVehiclesLoaded)
    {
      CreateWrappedText(_worldVehiclesListContainer, ModTranslations.GuiLoadingWorldVehicles, 16, Color.gray);
      return;
    }

    var filtered = WorldVehicleDebugCore.FilterAndSort(
      _worldVehicles,
      State.WorldVehiclesListState.SearchQuery,
      State.WorldVehiclesListState.SortAscending);

    if (_worldVehiclesHeaderText != null)
    {
      _worldVehiclesHeaderText.text = string.Format(ModTranslations.GuiWorldVehiclesHeaderFiltered, filtered.Count, _worldVehicles.Count);
    }

    if (filtered.Count == 0)
    {
      CreateWrappedText(_worldVehiclesListContainer, ModTranslations.GuiNoWorldVehiclesFound, 16, Color.gray);
      return;
    }

    var adminBadge = VehicleAdminGate.Evaluate(_adminProvider);

    for (var i = 0; i < filtered.Count; i++)
    {
      var entry = filtered[i];
      var itemCard = CreateColumnCard(_worldVehiclesListContainer, $"WorldVehicle_{entry.VehicleKey}");
      var row = VehicleGuiListComponent.CreateHorizontalRow(itemCard, 44f);
      var isExpanded = State.IsWorldVehicleExpanded(entry.VehicleKey);

      CreateButton(row, isExpanded ? "[-]" : "[+]", 48f, () =>
      {
        State.ToggleWorldVehicleExpanded(entry.VehicleKey);
        RebuildWorldVehiclesListOnly();
      }, true, centerText: true);

      var summary = string.Format(
        ModTranslations.GuiWorldVehicleSummaryFormat,
        entry.VehicleName,
        entry.VehicleType,
        entry.Distance,
        entry.RegisteredPrefabCount,
        entry.PersistentId,
        entry.Position.x,
        entry.Position.y,
        entry.Position.z);
      var summaryTxt = CreateText(row, summary, 15, Color.white);
      var summaryLe = summaryTxt.gameObject.AddComponent<LayoutElement>();
      summaryLe.flexibleWidth = 1f;
      summaryLe.minWidth = 240f;

      VehicleGuiListComponent.AddActionSpacer(row);

      var itemsActionId = $"delete_world_items_{entry.VehicleKey}";
      var confirmItems = State.PendingConfirmationAction == itemsActionId;
      var itemsBtn = CreateButton(
        row,
        confirmItems ? ModTranslations.GuiConfirmDeleteItems : ModTranslations.GuiDeleteItems,
        confirmItems ? 210f : 140f,
        () =>
        {
          if (!confirmItems)
          {
            State.RequestConfirmation(itemsActionId);
            RebuildWorldVehiclesListOnly();
            return;
          }

          State.ClearConfirmation();
          if (VehicleDeletionRPC.RequestDeleteVehicleByZdoId(entry.VehicleKey, deleteWholeVehicle: false))
          {
            State.SetSavedStatus(string.Format(ModTranslations.GuiDeleteItemsSuccess, entry.RegisteredPrefabCount, entry.VehicleName));
            RequestWorldVehiclesRefresh();
          }
          else
          {
            State.SetErrorStatus(string.Format(ModTranslations.GuiDeleteItemsError, entry.VehicleName));
          }

          RefreshStatusBar();
          RebuildWorldVehiclesListOnly();
        },
        adminBadge.IsInteractable,
        centerText: true);

      if (confirmItems && adminBadge.IsInteractable)
      {
        var img = itemsBtn.GetComponent<Image>();
        if (img != null) img.color = new Color(0.55f, 0.16f, 0.16f, 1f);
      }

      var vehicleActionId = $"delete_world_vehicle_{entry.VehicleKey}";
      var confirmVehicle = State.PendingConfirmationAction == vehicleActionId;
      var vehicleBtn = CreateButton(
        row,
        confirmVehicle ? ModTranslations.GuiConfirmDeleteVehicle : ModTranslations.GuiDeleteVehicle,
        confirmVehicle ? 225f : 155f,
        () =>
        {
          if (!confirmVehicle)
          {
            State.RequestConfirmation(vehicleActionId);
            RebuildWorldVehiclesListOnly();
            return;
          }

          State.ClearConfirmation();
          if (VehicleDeletionRPC.RequestDeleteVehicleByZdoId(entry.VehicleKey, deleteWholeVehicle: true))
          {
            State.SetSavedStatus(string.Format(ModTranslations.GuiDeleteVehicleNamedSuccess, entry.VehicleName));
            _worldVehicles.RemoveAll(v => v.VehicleKey == entry.VehicleKey);
            RequestWorldVehiclesRefresh();
          }
          else
          {
            State.SetErrorStatus(string.Format(ModTranslations.GuiDeleteVehicleNamedError, entry.VehicleName));
          }

          RefreshStatusBar();
          RebuildWorldVehiclesListOnly();
        },
        adminBadge.IsInteractable,
        centerText: true);

      if (confirmVehicle && adminBadge.IsInteractable)
      {
        var img = vehicleBtn.GetComponent<Image>();
        if (img != null) img.color = new Color(0.55f, 0.16f, 0.16f, 1f);
      }

      if (isExpanded)
      {
        if (entry.PrefabBreakdown.Count == 0)
        {
          CreateWrappedText(itemCard, ModTranslations.GuiWorldVehicleNoPrefabs, 14, Color.gray);
        }
        else
        {
          for (var p = 0; p < entry.PrefabBreakdown.Count; p++)
          {
            var prefab = entry.PrefabBreakdown[p];
            CreateText(itemCard, $"    • {prefab.PrefabName} x{prefab.Count}", 14, new Color(0.88f, 0.90f, 0.94f, 1f));
          }
        }
      }
    }
  }

  internal void RunVehicleColliderAudit(bool autoIgnore)
  {
    var resolution = ResolveTargetVehicle();
    if (!resolution.Success || resolution.Target == null)
    {
      State.SetErrorStatus(resolution.Success ? "No target vehicle found." : resolution.ErrorMessage);
      RefreshStatusBar();
      return;
    }

    var target = resolution.Target;
    var piecesController = target.PiecesController;
    var piecesTransform = piecesController != null ? piecesController.transform : null;

    var entries = new List<ColliderAuditEntry>();
    var colliderById = new Dictionary<int, Collider>();
    var seenColliders = new HashSet<Collider>();
    var rigidbodyIds = new Dictionary<Rigidbody, int>();
    var nextId = 0;
    var nextRigidbodyId = 1;

    var hasScanBounds = false;
    var scanBounds = default(Bounds);

    void AddCollider(Collider? col, string category)
    {
      if (col == null || !seenColliders.Add(col)) return;
      var go = col.gameObject;
      if (go == null) return;

      var isActive = col.enabled && go.activeInHierarchy;
      var rb = col.attachedRigidbody;
      var rbId = 0;
      if (rb != null)
      {
        if (!rigidbodyIds.TryGetValue(rb, out rbId))
        {
          rbId = nextRigidbodyId++;
          rigidbodyIds[rb] = rbId;
        }
      }

      var includeMask = col.includeLayers.value | (rb != null ? rb.includeLayers.value : 0);
      var excludeMask = col.excludeLayers.value | (rb != null ? rb.excludeLayers.value : 0);
      var colBounds = col.bounds;

      if (isActive && !col.isTrigger &&
          string.Equals(category, VehicleColliderAuditService.CategoryVehicle, StringComparison.Ordinal))
      {
        if (!hasScanBounds)
        {
          scanBounds = colBounds;
          hasScanBounds = true;
        }
        else
        {
          scanBounds.Encapsulate(colBounds);
        }
      }

      var id = nextId++;
      colliderById[id] = col;
      entries.Add(new ColliderAuditEntry(
        id,
        go.name,
        category,
        go.layer,
        isActive,
        col.isTrigger,
        colBounds,
        includeMask,
        excludeMask,
        rbId));
    }

    var vehicleColliders = target.GetComponentsInChildren<Collider>(false);
    for (var i = 0; i < vehicleColliders.Length; i++)
    {
      var col = vehicleColliders[i];
      if (col == null) continue;
      var category = piecesTransform != null && col.transform.IsChildOf(piecesTransform)
        ? VehicleColliderAuditService.CategoryPiece
        : VehicleColliderAuditService.CategoryVehicle;
      AddCollider(col, category);
    }

    // PiecesController lives on a sibling root GameObject (VehiclePiecesContainer),
    // not as a child of VehicleManager, so it must be scanned explicitly.
    if (piecesController != null)
    {
      var pieceColliders = piecesController.GetComponentsInChildren<Collider>(false);
      for (var i = 0; i < pieceColliders.Length; i++)
      {
        AddCollider(pieceColliders[i], VehicleColliderAuditService.CategoryPiece);
      }
    }

    // Also scan non-terrain physical colliders overlapping the vehicle's physical bounds
    // (such as dropped items, unparented cannonballs, or stray rigidbodies pushing the hull).
    if (hasScanBounds && scanBounds.extents.sqrMagnitude > 0f)
    {
      var overlapping = Physics.OverlapBox(
        scanBounds.center,
        scanBounds.extents,
        Quaternion.identity,
        ~0,
        QueryTriggerInteraction.Ignore);
      if (overlapping != null)
      {
        for (var i = 0; i < overlapping.Length; i++)
        {
          var col = overlapping[i];
          if (col == null || col.gameObject == null) continue;
          if (col.gameObject.layer == LayerHelpers.TerrainLayer) continue;
          AddCollider(col, VehicleColliderAuditService.CategoryExternal);
        }
      }
    }

    var report = VehicleColliderAuditService.Audit(
      entries,
      (idA, idB) =>
        colliderById.TryGetValue(idA, out var colA) &&
        colliderById.TryGetValue(idB, out var colB) &&
        colA != null &&
        colB != null &&
        Physics.GetIgnoreCollision(colA, colB),
      Physics.GetIgnoreLayerCollision);

    if (autoIgnore && report.Conflicts.Count > 0)
    {
      var ignoredCount = 0;
      for (var i = 0; i < report.Conflicts.Count; i++)
      {
        var conflict = report.Conflicts[i];
        if (colliderById.TryGetValue(conflict.First.Id, out var colA) &&
            colliderById.TryGetValue(conflict.Second.Id, out var colB) &&
            colA != null &&
            colB != null)
        {
          Physics.IgnoreCollision(colA, colB, true);
          ignoredCount++;
        }
      }

      report = VehicleColliderAuditService.Audit(
        entries,
        (idA, idB) =>
          colliderById.TryGetValue(idA, out var colA) &&
          colliderById.TryGetValue(idB, out var colB) &&
          colA != null &&
          colB != null &&
          Physics.GetIgnoreCollision(colA, colB),
        Physics.GetIgnoreLayerCollision);

      State.SetSavedStatus($"auto-ignored {ignoredCount} collider pair(s); {report.Conflicts.Count} remaining");
    }
    else
    {
      State.SetSavedStatus($"collider scan: {report.Conflicts.Count} conflict(s), {report.OverlappingConflictCount} overlapping");
    }

    _colliderAuditSummary = VehicleColliderAuditService.FormatSummary(report, 10);
    if (report.Conflicts.Count > 0)
    {
      Zolantris.ModUtils.LoggerProvider.LogWarning($"[VehicleColliderAudit] {VehicleColliderAuditService.FormatSummary(report, 50)}");
    }
    else
    {
      Zolantris.ModUtils.LoggerProvider.LogInfo($"[VehicleColliderAudit] {_colliderAuditSummary}");
    }

    RebuildContent();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void CreateDestructiveConfirmRow(
    Transform parent,
    string label,
    bool isConfirming,
    AdminGateBadge badge,
    Action onClick)
  {
    var row = CreateRow(parent);
    var btn = CreateButton(row, label, 300f, onClick, badge.IsInteractable);
    if (isConfirming && badge.IsInteractable)
    {
      var img = btn.GetComponent<Image>();
      if (img != null) img.color = new Color(0.55f, 0.16f, 0.16f, 1f);
    }

    var badgeTxt = CreateText(row, badge.BadgeText, 16, badge.IsAdmin ? AdminGreenColor : AdminRedColor);
    var badgeLe = badgeTxt.gameObject.AddComponent<LayoutElement>();
    badgeLe.minWidth = 110f;
    badgeLe.preferredWidth = 120f;
    badgeLe.flexibleWidth = 0f;
  }

  private sealed class UnityVehicleSailTarget : IVehicleSailTarget
  {
    private readonly VehicleManager _vehicle;
    [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
    public UnityVehicleSailTarget(VehicleManager vehicle) => _vehicle = vehicle;

    [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
    public int DeleteAllSails()
    {
      if (_vehicle == null || _vehicle.PiecesController == null) return 0;
      return global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current.DeleteAllSails(
        _vehicle.PiecesController.gameObject,
        c => { if (c is ZNetView nv) VehicleDeletionRPC.ClaimAndDestroyNetView(nv); });
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static Text CreateWrappedText(Transform parent, string value, int fontSize, Color color)
  {
    return Widgets.CreateWrappedText(parent, value, fontSize, color);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void RenderCommands()
  {
    if (_contentRoot == null) return;
    CreateText(_contentRoot, "Vehicle Commands", 18, Color.white);
    VehicleGuiListComponent.CreateListControls(
      _contentRoot,
      _commandListState,
      "Sort: Name",
      "Search command or argument...",
      RebuildCommandRows);

    var rowsGo = new GameObject(
      "VehicleCommandRows",
      typeof(RectTransform),
      typeof(VerticalLayoutGroup),
      typeof(ContentSizeFitter));
    rowsGo.transform.SetParent(_contentRoot, false);
    var rowsLayout = rowsGo.GetComponent<VerticalLayoutGroup>();
    rowsLayout.spacing = 0f;
    rowsLayout.childControlWidth = true;
    rowsLayout.childControlHeight = true;
    rowsLayout.childForceExpandWidth = true;
    rowsLayout.childForceExpandHeight = false;
    rowsGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    _commandRowsRoot = rowsGo.transform;
    RebuildCommandRows();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; command filtering and formatting are covered by VehicleGuiState tests.")]
  private void RebuildCommandRows()
  {
    if (_commandRowsRoot == null) return;
    ClearChildren(_commandRowsRoot);

    var commands = VehicleCommands.FilterAndSortCommandDefinitions(
      _commandListState.SearchQuery,
      _commandListState.SortAscending);
    if (commands.Count == 0)
    {
      CreateWrappedText(_commandRowsRoot, "No vehicle commands match the search.", 16, Color.gray);
      return;
    }

    foreach (var command in commands)
    {
      var card = new GameObject(
        $"VehicleCommand_{command.CommandName}",
        typeof(RectTransform),
        typeof(Image),
        typeof(VerticalLayoutGroup),
        typeof(LayoutElement));
      card.transform.SetParent(_commandRowsRoot, false);
      card.GetComponent<Image>().color = new Color(0.12f, 0.11f, 0.10f, 0.86f);
      var cardLayout = card.GetComponent<VerticalLayoutGroup>();
      cardLayout.padding = new RectOffset(10, 10, 8, 8);
      cardLayout.spacing = 6f;
      cardLayout.childAlignment = TextAnchor.UpperLeft;
      cardLayout.childControlWidth = true;
      cardLayout.childControlHeight = true;
      cardLayout.childForceExpandWidth = true;
      cardLayout.childForceExpandHeight = false;
      var cardSize = card.GetComponent<LayoutElement>();
      cardSize.flexibleWidth = 1f;

      var header = CreateRow(card.transform);
      var text = CreateText(
        header,
        $"vehicle {command.CommandName}{(string.IsNullOrEmpty(command.ArgumentHint) ? "" : $" {command.ArgumentHint}")}",
        16,
        command.IsAdmin ? AdminRedColor : Color.white);
      text.alignment = TextAnchor.MiddleLeft;
      text.horizontalOverflow = HorizontalWrapMode.Wrap;
      text.verticalOverflow = VerticalWrapMode.Overflow;
      var textLayout = text.gameObject.AddComponent<LayoutElement>();
      textLayout.minWidth = 220f;
      textLayout.preferredWidth = 520f;
      textLayout.minHeight = 44f;
      textLayout.preferredHeight = 44f;
      textLayout.flexibleWidth = 1f;

      var expanded = _expandedCommandDescriptions.Contains(command.CommandName);
      const int collapsedDescriptionLength = 150;
      var needsExpansion = VehicleCommands.GuiCommandDescriptionNeedsExpansion(
        command.CommandDescription,
        collapsedDescriptionLength);
      var descriptionText = VehicleCommands.FormatGuiCommandDescription(
        command.CommandDescription,
        expanded,
        collapsedDescriptionLength);
      var description = CreateWrappedText(card.transform, descriptionText, 14, Color.gray);
      description.alignment = TextAnchor.MiddleLeft;
      var descriptionLayout = description.gameObject.AddComponent<LayoutElement>();
      descriptionLayout.minWidth = 0f;
      descriptionLayout.preferredWidth = 0f;
      descriptionLayout.flexibleWidth = 1f;

      if (expanded)
      {
        var newlineCount = command.CommandDescription.Count(character => character == '\n');
        var estimatedLines = Mathf.CeilToInt(command.CommandDescription.Length / 45f) + newlineCount;
        var expandedHeight = Mathf.Clamp(estimatedLines * 24f + 20f, 44f, 600f);
        descriptionLayout.minHeight = expandedHeight - 10f;
        descriptionLayout.preferredHeight = expandedHeight - 10f;
        cardSize.minHeight = 44f + expandedHeight + 16f;
        cardSize.preferredHeight = 44f + expandedHeight + 16f;
      }
      else
      {
        descriptionLayout.minHeight = 44f;
        descriptionLayout.preferredHeight = 44f;
        cardSize.minHeight = 104f;
        cardSize.preferredHeight = 104f;
      }

      if (needsExpansion)
      {
        CreateButton(
          header,
          expanded ? "Show less" : "Show more",
          90f,
          () =>
          {
            if (expanded)
            {
              _expandedCommandDescriptions.Remove(command.CommandName);
            }
            else
            {
              _expandedCommandDescriptions.Add(command.CommandName);
            }
            RebuildCommandRows();
          },
          true);
      }

      InputField? argsInput = null;
      if (!string.IsNullOrEmpty(command.ArgumentHint))
      {
        _commandArguments.TryGetValue(command.CommandName, out var initialArgs);
        argsInput = CreateInlineInput(
          header,
          command.ArgumentHint,
          initialArgs ?? string.Empty,
          value =>
          {
            _commandArguments[command.CommandName] = value;
          });
        var argsLayout = argsInput.GetComponent<LayoutElement>();
        if (argsLayout != null)
        {
          argsLayout.minWidth = 180f;
          argsLayout.preferredWidth = 180f;
          argsLayout.flexibleWidth = 0f;
        }
      }

      var isPermitted = !command.IsAdmin || VehicleCommands.CanRunCheatCommand();
      var runButton = CreateButton(
        header,
        "Run",
        100f,
        () =>
        {
          var argumentText = argsInput != null
            ? argsInput.text
            : _commandArguments.TryGetValue(command.CommandName, out var savedArgs)
              ? savedArgs
              : string.Empty;
          var args = string.IsNullOrWhiteSpace(argumentText)
            ? new[] { command.CommandName }
            : new[] { command.CommandName }.Concat(
                argumentText.Split(
                  new[] { ' ', '\t', '\r', '\n' },
                  StringSplitOptions.RemoveEmptyEntries)).ToArray();

          var result = VehicleCommands.TryRunFromGui(args);
          if (result.Success)
          {
            State.SetSavedStatus(result.Message);
          }
          else
          {
            State.SetErrorStatus(result.Message);
          }
          RefreshStatusBar();
        },
        isPermitted);

      if (!isPermitted)
      {
        var runImage = runButton.GetComponent<Image>();
        if (runImage != null) runImage.color = new Color(0.35f, 0.14f, 0.14f, 1f);
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private void CreateAdminActionRow(Transform parent, string label, AdminGateBadge badge, Action onClick)
  {
    var row = CreateRow(parent);
    CreateButton(row, label, 280f, onClick, badge.IsInteractable);
    var badgeTxt = CreateText(row, badge.BadgeText, 16, badge.IsAdmin ? AdminGreenColor : AdminRedColor);
    var badgeLe = badgeTxt.gameObject.AddComponent<LayoutElement>();
    badgeLe.minWidth = 110f;
    badgeLe.preferredWidth = 120f;
    badgeLe.flexibleWidth = 0f;
  }

  private void RefreshStatusBar()
  {
    if (_statusText == null) return;
    _statusText.text = State.StatusMessage;
    var color = State.StatusIsError ? AdminRedColor : AdminGreenColor;
    color.a *= State.StatusAlpha;
    _statusText.color = color;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static (Transform left, Transform right) CreateTwoColumns(Transform parent)
  {
    return VehicleGuiWidgets.CreateTwoColumns(parent);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static Transform CreateColumnCard(Transform parent, string name)
  {
    return VehicleGuiWidgets.CreateColumnCard(parent, name);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static Transform CreateRow(Transform parent)
  {
    return VehicleGuiWidgets.CreateRow(parent);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static Text CreateText(Transform parent, string value, int fontSize, Color color)
  {
    return Widgets.CreateText(parent, value, fontSize, color);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static Button CreateButton(Transform parent, string label, float width, Action onClick, bool interactable, bool centerText = false)
  {
    return Widgets.CreateButton(parent, label, width, onClick, interactable, centerText);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static Button CreateIconButton(Transform parent, Sprite? icon, string fallbackLabel, float width, Action onClick, bool interactable)
  {
    if (icon == null)
    {
      return CreateButton(parent, fallbackLabel, Mathf.Max(width, 84f), onClick, interactable);
    }

    var go = new GameObject("IconButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = 44f;
    le.preferredHeight = 44f;
    le.flexibleHeight = 0f;
    le.minWidth = width;
    le.preferredWidth = width;
    le.flexibleWidth = 0f;

    var img = go.GetComponent<Image>();
    img.color = interactable ? TabInactiveColor : new Color(0.18f, 0.18f, 0.18f, 0.6f);

    var btn = go.GetComponent<Button>();
    btn.interactable = interactable;
    btn.onClick.AddListener(() =>
    {
      if (_instance != null) _instance.State.MarkInteracted();
      onClick();
    });

    var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
    iconGo.transform.SetParent(go.transform, false);
    var iconRt = (RectTransform)iconGo.transform;
    iconRt.anchorMin = new Vector2(0.5f, 0.5f);
    iconRt.anchorMax = new Vector2(0.5f, 0.5f);
    iconRt.sizeDelta = new Vector2(26f, 26f);
    var iconImg = iconGo.GetComponent<Image>();
    iconImg.sprite = icon;
    iconImg.preserveAspect = true;
    iconImg.color = interactable ? Color.white : Color.gray;
    iconImg.raycastTarget = false;
    return btn;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static void StretchRect(RectTransform rt, float padX, float padY)
  {
    VehicleGuiWidgets.StretchRect(rt, padX, padY);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; domain state is covered by VehicleGuiState, VehicleAdminGate, PanelResizeMath, and VehicleTargetResolver.")]
  private static void ClearChildren(Transform parent)
  {
    VehicleGuiWidgets.ClearChildren(parent);
  }
}
