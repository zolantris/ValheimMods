// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using PowerSystem.Integrations;
using PowerSystem.Components;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Interfaces;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.Enums;
using Zolantris.ModUtils.Power;

namespace PowerSystem.UI
{
  /// <summary>
  /// Unified Power Settings &amp; Debugger GUI panel modeled after <see cref="LogisticsUIPanel"/>.
  /// Supports all power pieces (Eitr Storage, Eitr Source/Generator, Charge/Drain Plates, Pylons, Consumers).
  /// </summary>
  public class PowerSettingsUIPanel : MonoBehaviour
  {
    private enum ActiveTab
    {
      Settings,
      Debugger
    }

    private static PowerSettingsUIPanel? _instance;
    public static PowerSettingsUIPanel? Instance => _instance;

    // Modern flat dark palette matching VehicleGuiWidgets / VehicleUIPanel.
    internal static readonly Color PanelColor = new Color(0.18f, 0.16f, 0.15f, 0.98f);
    internal static readonly Color BodyColor = new Color(0.08f, 0.07f, 0.06f, 0.94f);
    internal static readonly Color CardColor = new Color(0.16f, 0.13f, 0.10f, 0.88f);
    internal static readonly Color TabActiveColor = new Color(0.55f, 0.39f, 0.18f, 0.98f);
    internal static readonly Color TabInactiveColor = new Color(0.28f, 0.23f, 0.18f, 0.98f);
    internal static readonly Color InputBgColor = new Color(0.10f, 0.09f, 0.08f, 0.96f);
    internal static readonly Color PrimaryButtonColor = new Color(0.32f, 0.48f, 0.26f, 0.98f);
    internal static readonly Color SuccessColor = new Color(0.32f, 0.85f, 0.45f, 1f);
    internal static readonly Color ErrorColor = new Color(0.92f, 0.32f, 0.32f, 1f);
    internal static readonly Color HeadingColor = new Color(0.86f, 0.93f, 1f, 1f);
    internal static readonly Color MutedColor = new Color(0.76f, 0.78f, 0.82f, 1f);

    private Canvas? _canvas;
    private GameObject? _panelRoot;
    private RectTransform? _contentRoot;
    private Text? _titleText;
    private Text? _statusText;
    private ScrollRect? _scrollRect;
    private GameObject? _saveButtonGo;
    private Image? _settingsTabImage;
    private Image? _debuggerTabImage;
    private InputField? _channelInput;

    private ZDO? _activeZdo;
    private string _activePieceLabel = "Power Piece";
    private ActiveTab _activeTab = ActiveTab.Settings;
    private PowerSharingMode _draftSharingMode = PowerSharingMode.VehicleInternalOnly;
    private string _draftChannel = string.Empty;
    private bool _draftIgnoreVehicles;

    private bool _needsRebuild;
    private float _debugRefreshTimer;
    private const float DebugRefreshInterval = 1f;
    private readonly List<PowerDemandHistoryEntry> _historyScratch = new();

    public static PowerSettingsUIPanel EnsureInstance()
    {
      if (_instance != null) return _instance;
      var go = new GameObject("ValheimVehicles_PowerSettingsUIPanel");
      DontDestroyOnLoad(go);
      _instance = go.AddComponent<PowerSettingsUIPanel>();
      return _instance;
    }

    private void OnEnable()
    {
      PowerUIEvents.OpenPowerPieceRequested += OpenForZdo;
    }

    private void OnDisable()
    {
      PowerUIEvents.OpenPowerPieceRequested -= OpenForZdo;
    }

    private void OnDestroy()
    {
      if (_instance == this)
      {
        _instance = null;
      }
      if (_panelRoot != null && _panelRoot.activeSelf)
      {
        GUIManager.BlockInput(false);
      }
    }

    private void Update()
    {
      if (_panelRoot == null || !_panelRoot.activeSelf) return;

      if (Input.GetKeyDown(KeyCode.Escape) || ZInput.GetButtonDown("JoyButtonB"))
      {
        Close();
        return;
      }

      if (_activeTab == ActiveTab.Debugger)
      {
        _debugRefreshTimer += Time.unscaledDeltaTime;
        if (_debugRefreshTimer >= DebugRefreshInterval)
        {
          _debugRefreshTimer = 0f;
          _needsRebuild = true;
        }
      }
    }

    private void LateUpdate()
    {
      if (!_needsRebuild) return;
      _needsRebuild = false;
      RebuildContent();
    }

    public void OpenForZdo(ZDO zdo, string pieceLabel)
    {
      if (zdo == null || !zdo.IsValid()) return;

      _activeZdo = zdo;
      _activePieceLabel = string.IsNullOrWhiteSpace(pieceLabel)
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_DefaultPieceLabel, "Power Piece")
        : pieceLabel;
      // Always reset to default tab on open per UI panel standards.
      _activeTab = ActiveTab.Settings;
      _debugRefreshTimer = 0f;

      _draftSharingMode = PowerSystemClusterManager.GetNodeSharingMode(zdo);
      _draftChannel = PowerSystemClusterManager.GetNodeChannel(zdo);
      _draftIgnoreVehicles = PowerSystemClusterManager.GetNodeIgnoreVehicles(zdo);

      EnsurePanelCreated();
      if (_titleText != null)
      {
        _titleText.text = string.Format(
          PowerLocalization.Localize(PowerLocalization.Key_PowerUI_TitleFormat, "Power Settings — {0}"),
          _activePieceLabel);
      }

      SetStatus(string.Empty, Color.white);
      _panelRoot!.SetActive(true);
      GUIManager.BlockInput(ResolveShouldBlockGameInput());
      if (_scrollRect != null)
      {
        _scrollRect.verticalNormalizedPosition = 1f;
      }
      _needsRebuild = true;
    }

    /// <summary>
    /// Injectable input-blocking predicate so PowerSystem UI does not hard-reference
    /// <c>InputsConfig</c> once extracted to a standalone assembly.
    /// </summary>
    public static Func<bool>? ShouldBlockGameInputProvider { get; set; }

    internal static bool ResolveShouldBlockGameInput()
    {
      if (ShouldBlockGameInputProvider != null) return ShouldBlockGameInputProvider();
      return Zolantris.ModUtils.Power.PowerRuntimeHost.ShouldBlockGameInputProvider != null &&
             Zolantris.ModUtils.Power.PowerRuntimeHost.ShouldBlockGameInputProvider();
    }

    public void Close()
    {
      if (_panelRoot != null)
      {
        _panelRoot.SetActive(false);
      }
      _activeTab = ActiveTab.Settings;
      _activeZdo = null;
      GUIManager.BlockInput(false);
    }

    [ExcludeFromCodeCoverage(Justification = "Modern uGUI panel creation glue modeled on VehicleUIPanel.")]
    private void EnsurePanelCreated()
    {
      if (_panelRoot != null) return;

      var canvasGo = new GameObject("ValheimVehicles_PowerSettingsUICanvas");
      DontDestroyOnLoad(canvasGo);
      _canvas = canvasGo.AddComponent<Canvas>();
      _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
      _canvas.sortingOrder = 515;

      var scaler = canvasGo.AddComponent<CanvasScaler>();
      scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
      scaler.referenceResolution = new Vector2(1920f, 1080f);
      scaler.matchWidthOrHeight = 1f;
      canvasGo.AddComponent<GraphicRaycaster>();

      // Flat modern panel shell matching VehicleUIPanel (no heavy wood borders).
      _panelRoot = new GameObject("PowerSettingsPanel", typeof(RectTransform), typeof(Image));
      _panelRoot.transform.SetParent(canvasGo.transform, false);
      var rt = _panelRoot.GetComponent<RectTransform>();
      rt.anchorMin = new Vector2(0.5f, 0.5f);
      rt.anchorMax = new Vector2(0.5f, 0.5f);
      rt.pivot = new Vector2(0.5f, 0.5f);
      rt.anchoredPosition = Vector2.zero;
      rt.sizeDelta = new Vector2(780f, 640f);

      var rootImage = _panelRoot.GetComponent<Image>();
      rootImage.color = PanelColor;

      var vlg = _panelRoot.AddComponent<VerticalLayoutGroup>();
      vlg.padding = new RectOffset(20, 20, 14, 14);
      vlg.spacing = 10f;
      vlg.childControlWidth = true;
      vlg.childControlHeight = true;
      vlg.childForceExpandWidth = true;
      vlg.childForceExpandHeight = false;

      PowerRuntimeHost.AttachResizeHandleHandler?.Invoke(
        rt,
        new Vector2(620f, 500f),
        new Vector2(1400f, 960f));

      // Header row (single-line title with flexibleWidth = 1, Close button right-aligned)
      var headerRow = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      headerRow.transform.SetParent(_panelRoot.transform, false);
      var headerLe = headerRow.GetComponent<LayoutElement>();
      headerLe.minHeight = 44f;
      headerLe.preferredHeight = 44f;
      headerLe.flexibleHeight = 0f;
      var headerHlg = headerRow.GetComponent<HorizontalLayoutGroup>();
      headerHlg.spacing = 12f;
      headerHlg.childAlignment = TextAnchor.MiddleLeft;
      headerHlg.childControlWidth = true;
      headerHlg.childControlHeight = true;
      headerHlg.childForceExpandWidth = false;
      headerHlg.childForceExpandHeight = false;

      _titleText = CreateLabel(headerRow.transform, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_Title, "Power Settings"), 24, FontStyle.Bold, Color.white);
      _titleText.horizontalOverflow = HorizontalWrapMode.Overflow;
      var titleLe = _titleText.GetComponent<LayoutElement>();
      titleLe.flexibleWidth = 1f;
      titleLe.minHeight = 38f;
      titleLe.preferredHeight = 38f;

      CreateModernButton(
        headerRow.transform,
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_Close, "Close"),
        110f,
        38f,
        TabInactiveColor,
        Close,
        centerText: true);

      // Modern tab bar with active tab accent
      var tabRow = new GameObject("TabBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      tabRow.transform.SetParent(_panelRoot.transform, false);
      var tabLe = tabRow.GetComponent<LayoutElement>();
      tabLe.minHeight = 38f;
      tabLe.preferredHeight = 38f;
      tabLe.flexibleHeight = 0f;
      var tabHlg = tabRow.GetComponent<HorizontalLayoutGroup>();
      tabHlg.spacing = 8f;
      tabHlg.childAlignment = TextAnchor.MiddleLeft;
      tabHlg.childControlWidth = true;
      tabHlg.childControlHeight = true;
      tabHlg.childForceExpandWidth = true;
      tabHlg.childForceExpandHeight = false;

      var settingsTabBtn = CreateModernButton(
        tabRow.transform,
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_TabSettings, "Settings"),
        0f,
        38f,
        TabActiveColor,
        () =>
        {
          _activeTab = ActiveTab.Settings;
          UpdateTabVisuals();
          if (_scrollRect != null) _scrollRect.verticalNormalizedPosition = 1f;
          _needsRebuild = true;
        },
        centerText: true);
      _settingsTabImage = settingsTabBtn.GetComponent<Image>();

      var debuggerTabBtn = CreateModernButton(
        tabRow.transform,
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_TabDebugger, "Debugger"),
        0f,
        38f,
        TabInactiveColor,
        () =>
        {
          _activeTab = ActiveTab.Debugger;
          _debugRefreshTimer = 0f;
          UpdateTabVisuals();
          if (_scrollRect != null) _scrollRect.verticalNormalizedPosition = 1f;
          _needsRebuild = true;
        },
        centerText: true);
      _debuggerTabImage = debuggerTabBtn.GetComponent<Image>();

      // Scrollable dark body
      var scrollGo = new GameObject("ScrollBody", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
      scrollGo.transform.SetParent(_panelRoot.transform, false);
      scrollGo.GetComponent<Image>().color = BodyColor;
      var scrollLe = scrollGo.GetComponent<LayoutElement>();
      scrollLe.flexibleHeight = 1f;
      scrollLe.minHeight = 260f;

      var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
      viewportGo.transform.SetParent(scrollGo.transform, false);
      var vpRect = viewportGo.GetComponent<RectTransform>();
      vpRect.anchorMin = Vector2.zero;
      vpRect.anchorMax = Vector2.one;
      vpRect.offsetMin = Vector2.zero;
      vpRect.offsetMax = Vector2.zero;

      var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
      contentGo.transform.SetParent(viewportGo.transform, false);
      _contentRoot = contentGo.GetComponent<RectTransform>();
      _contentRoot.anchorMin = new Vector2(0f, 1f);
      _contentRoot.anchorMax = new Vector2(1f, 1f);
      _contentRoot.pivot = new Vector2(0.5f, 1f);
      _contentRoot.offsetMin = Vector2.zero;
      _contentRoot.offsetMax = Vector2.zero;

      var contentVlg = contentGo.GetComponent<VerticalLayoutGroup>();
      contentVlg.padding = new RectOffset(14, 14, 12, 12);
      contentVlg.spacing = 10f;
      contentVlg.childControlWidth = true;
      contentVlg.childControlHeight = true;
      contentVlg.childForceExpandWidth = true;
      contentVlg.childForceExpandHeight = false;

      var csf = contentGo.GetComponent<ContentSizeFitter>();
      csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

      _scrollRect = scrollGo.GetComponent<ScrollRect>();
      _scrollRect.viewport = vpRect;
      _scrollRect.content = _contentRoot;
      _scrollRect.horizontal = false;
      _scrollRect.vertical = true;
      _scrollRect.scrollSensitivity = 90f;

      // Fixed footer bar (outside ScrollRect): status/toast on the left, Save Settings on the right
      var footerRow = new GameObject("FooterBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      footerRow.transform.SetParent(_panelRoot.transform, false);
      var footerLe = footerRow.GetComponent<LayoutElement>();
      footerLe.minHeight = 42f;
      footerLe.preferredHeight = 42f;
      footerLe.flexibleHeight = 0f;
      var footerHlg = footerRow.GetComponent<HorizontalLayoutGroup>();
      footerHlg.spacing = 12f;
      footerHlg.childAlignment = TextAnchor.MiddleLeft;
      footerHlg.childControlWidth = true;
      footerHlg.childControlHeight = true;
      footerHlg.childForceExpandWidth = false;
      footerHlg.childForceExpandHeight = false;

      _statusText = CreateLabel(footerRow.transform, string.Empty, 16, FontStyle.Bold, SuccessColor);
      var statusLe = _statusText.GetComponent<LayoutElement>();
      statusLe.flexibleWidth = 1f;
      statusLe.minHeight = 32f;

      var saveBtn = CreateModernButton(
        footerRow.transform,
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_SaveSettings, "Save Settings"),
        180f,
        38f,
        PrimaryButtonColor,
        OnSaveClicked,
        centerText: true);
      _saveButtonGo = saveBtn.gameObject;

      _panelRoot.SetActive(false);
    }

    private void UpdateTabVisuals()
    {
      if (_settingsTabImage != null)
      {
        _settingsTabImage.color = _activeTab == ActiveTab.Settings ? TabActiveColor : TabInactiveColor;
      }
      if (_debuggerTabImage != null)
      {
        _debuggerTabImage.color = _activeTab == ActiveTab.Debugger ? TabActiveColor : TabInactiveColor;
      }
      if (_saveButtonGo != null)
      {
        _saveButtonGo.SetActive(_activeTab == ActiveTab.Settings);
      }
    }

    [ExcludeFromCodeCoverage(Justification = "uGUI content rebuild glue.")]
    private void RebuildContent()
    {
      if (_contentRoot == null) return;
      UpdateTabVisuals();
      for (var i = _contentRoot.childCount - 1; i >= 0; i--)
      {
        Destroy(_contentRoot.GetChild(i).gameObject);
      }
      _channelInput = null;

      if (_activeZdo == null || !_activeZdo.IsValid())
      {
        CreateLabel(_contentRoot, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_PieceNoLongerValid, "Power piece is no longer valid."), 18, FontStyle.Normal, ErrorColor);
        return;
      }

      if (_activeTab == ActiveTab.Settings)
      {
        BuildSettingsTab();
      }
      else
      {
        BuildDebuggerTab();
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Modern uGUI settings tab builder glue.")]
    private void BuildSettingsTab()
    {
      if (_contentRoot == null || _activeZdo == null) return;

      // Scope card
      var scopeCard = CreateCard(_contentRoot, "ScopeCard");
      var vehicleId = PowerSystemClusterManager.GetVehicleId(_activeZdo);
      var scopeText = vehicleId != 0
        ? string.Format(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ScopeVehicle, "Mounted on Vehicle #{0}"), vehicleId)
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ScopeBase, "Base / World Piece");
      CreateLabel(scopeCard, string.Format(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ScopeFormat, "Scope: {0}"), scopeText), 18, FontStyle.Bold, HeadingColor);

      // Sharing Mode + Ignore Vehicles card (unified config for both Power Storage and Power Source)
      var sharingCard = CreateCard(_contentRoot, "SharingCard");
      CreateLabel(sharingCard, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_SharingModeLabel, "Power Sharing Mode:"), 17, FontStyle.Bold, Color.white);
      var modeRow = CreateHorizontalRow(sharingCard, 38f, controlWidth: true);

      var isInternal = _draftSharingMode == PowerSharingMode.VehicleInternalOnly;
      var internalLabel = isInternal
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeInternalSelected, "[X] Vehicle Internal Only (Default)")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeInternalUnselected, "[ ] Vehicle Internal Only (Default)");
      CreateModernButton(modeRow.transform, internalLabel, 0f, 36f, isInternal ? TabActiveColor : TabInactiveColor, () =>
      {
        _draftSharingMode = PowerSharingMode.VehicleInternalOnly;
        _needsRebuild = true;
      }, centerText: true);

      var isShared = _draftSharingMode == PowerSharingMode.Shared;
      var sharedLabel = isShared
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeSharedSelected, "[X] Shared (Same Channel)")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeSharedUnselected, "[ ] Shared (Same Channel)");
      CreateModernButton(modeRow.transform, sharedLabel, 0f, 36f, isShared ? TabActiveColor : TabInactiveColor, () =>
      {
        _draftSharingMode = PowerSharingMode.Shared;
        _needsRebuild = true;
      }, centerText: true);

      var hint = isInternal
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeInternalHint, "Does not export stored/generated power outside this vehicle. Same-channel bases can still recharge this vehicle.")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeSharedHint, "Shares power bidirectionally with bases and other opted-in vehicles on the same channel.");
      CreateLabel(sharingCard, hint, 14, FontStyle.Italic, MutedColor);

      // Ignore Vehicles toggle
      CreateLabel(sharingCard, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_IgnoreVehiclesLabel, "Vehicle Sharing Filter:"), 17, FontStyle.Bold, Color.white);
      var ignoreLabel = _draftIgnoreVehicles
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_IgnoreVehiclesSelected, "[X] Ignore Vehicles (Do Not Share with Vehicles)")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_IgnoreVehiclesUnselected, "[ ] Ignore Vehicles (Do Not Share with Vehicles)");
      CreateModernButton(
        sharingCard,
        ignoreLabel,
        0f,
        36f,
        _draftIgnoreVehicles ? TabActiveColor : TabInactiveColor,
        () =>
        {
          _draftIgnoreVehicles = !_draftIgnoreVehicles;
          _needsRebuild = true;
        },
        centerText: false);

      CreateLabel(
        sharingCard,
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_IgnoreVehiclesHint, "When enabled, this piece will not transfer power to or from vehicles, even on the same channel."),
        14,
        FontStyle.Italic,
        MutedColor);

      // Channel card
      var channelCard = CreateCard(_contentRoot, "ChannelCard");
      CreateLabel(channelCard, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ChannelLabel, "Power Channel (leave empty for default):"), 17, FontStyle.Bold, Color.white);
      var channelRow = CreateHorizontalRow(channelCard, 38f, controlWidth: true);
      _channelInput = CreateModernInputField(
        channelRow.transform,
        _draftChannel,
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ChannelPlaceholder, "default"),
        val => _draftChannel = val ?? string.Empty);

      CreateModernButton(
        channelRow.transform,
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ResetDefault, "Reset Default"),
        150f,
        36f,
        TabInactiveColor,
        () =>
        {
          _draftChannel = string.Empty;
          _needsRebuild = true;
        },
        centerText: true);
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI debugger tab builder glue.")]
    private void BuildDebuggerTab()
    {
      if (_contentRoot == null || _activeZdo == null) return;

      PowerSystemRegistry.TryGetData<PowerSystemComputeData>(_activeZdo, out var nodeData);
      var networkId = nodeData != null
        ? nodeData.NetworkId
        : _activeZdo.GetString(PowerZdoVars.PowerSystem_NetworkId, string.Empty);

      PowerSimulationData? simData = null;
      if (!string.IsNullOrEmpty(networkId))
      {
        PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out simData);
      }

      var debugText = PowerFlowDebugFormatter.FormatDebuggerPanel(_activePieceLabel, nodeData, simData);
      CreateLabel(_contentRoot, debugText, 16, FontStyle.Normal, new Color(0.92f, 0.96f, 1f));

      BuildDemandHistoryTable(networkId);
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI demand history table builder glue.")]
    private void BuildDemandHistoryTable(string networkId)
    {
      if (_contentRoot == null) return;

      CreateLabel(_contentRoot, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_DemandHistoryHeader, "Demand History (Last 5 min):"), 18, FontStyle.Bold, new Color(0.75f, 0.95f, 1f));

      var now = Time.time;
      PowerNetworkDemandHistoryStore.GetRecentEntries(networkId, now, _historyScratch);

      // Table header row
      CreateHistoryTableRow(
        _contentRoot,
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ColTime, "Time"),
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ColEvent, "Event"),
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ColDemand, "Demand"),
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ColSupply, "Supply"),
        PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ColStatus, "Status"),
        isHeader: true,
        rowIndex: 0,
        statusColor: new Color(0.85f, 0.92f, 1f));

      if (_historyScratch.Count == 0)
      {
        CreateLabel(_contentRoot, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_NoDemandEvents, "No demand events recorded in the last 5 minutes."), 15, FontStyle.Italic, new Color(0.72f, 0.72f, 0.78f));
        return;
      }

      for (var i = 0; i < _historyScratch.Count; i++)
      {
        var entry = _historyScratch[i];
        var cols = PowerFlowDebugFormatter.FormatDemandHistoryRow(entry, now);
        var statusColor = entry.Fulfilled
          ? new Color(0.45f, 0.95f, 0.55f)
          : new Color(1f, 0.48f, 0.42f);

        CreateHistoryTableRow(
          _contentRoot,
          cols.TimeCol,
          cols.EventCol,
          cols.DemandCol,
          cols.SupplyCol,
          cols.StatusCol,
          isHeader: false,
          rowIndex: i,
          statusColor: statusColor);
      }
    }

    [ExcludeFromCodeCoverage(Justification = "uGUI table row builder glue.")]
    private static void CreateHistoryTableRow(
      Transform parent,
      string timeCol,
      string eventCol,
      string demandCol,
      string supplyCol,
      string statusCol,
      bool isHeader,
      int rowIndex,
      Color statusColor)
    {
      var row = new GameObject("HistoryRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      row.transform.SetParent(parent, false);

      var bg = row.GetComponent<Image>();
      bg.color = isHeader
        ? new Color(0.18f, 0.24f, 0.30f, 0.95f)
        : rowIndex % 2 == 0
          ? new Color(0.14f, 0.14f, 0.17f, 0.85f)
          : new Color(0.11f, 0.11f, 0.14f, 0.85f);

      var hlg = row.GetComponent<HorizontalLayoutGroup>();
      hlg.padding = new RectOffset(8, 8, 4, 4);
      hlg.spacing = 8f;
      hlg.childAlignment = TextAnchor.MiddleLeft;
      hlg.childControlWidth = true;
      hlg.childControlHeight = true;
      hlg.childForceExpandWidth = false;
      hlg.childForceExpandHeight = true;

      var le = row.GetComponent<LayoutElement>();
      le.minHeight = isHeader ? 30f : 26f;
      le.preferredHeight = isHeader ? 30f : 26f;

      var style = isHeader ? FontStyle.Bold : FontStyle.Normal;
      var fontSize = isHeader ? 15 : 14;
      var baseColor = isHeader ? new Color(0.88f, 0.95f, 1f) : new Color(0.90f, 0.92f, 0.96f);

      CreateTableCell(row.transform, timeCol, 85f, fontSize, style, baseColor);
      CreateTableCell(row.transform, eventCol, 155f, fontSize, style, baseColor);
      CreateTableCell(row.transform, demandCol, 95f, fontSize, style, baseColor);
      CreateTableCell(row.transform, supplyCol, 95f, fontSize, style, baseColor);
      CreateTableCell(row.transform, statusCol, 80f, fontSize, isHeader ? FontStyle.Bold : FontStyle.Bold, statusColor);
    }

    [ExcludeFromCodeCoverage(Justification = "uGUI table cell builder glue.")]
    private static void CreateTableCell(Transform parent, string text, float width, int fontSize, FontStyle style, Color color)
    {
      var go = new GameObject("Cell", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
      go.transform.SetParent(parent, false);
      var label = go.GetComponent<Text>();
      label.font = GUIManager.Instance.AveriaSerif ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
      label.text = text;
      label.fontSize = fontSize;
      label.fontStyle = style;
      label.color = color;
      label.alignment = TextAnchor.MiddleLeft;
      label.horizontalOverflow = HorizontalWrapMode.Overflow;
      label.verticalOverflow = VerticalWrapMode.Truncate;
      var le = go.GetComponent<LayoutElement>();
      le.minWidth = width;
      le.preferredWidth = width;
    }

    private void OnSaveClicked()
    {
      if (_activeZdo == null || !_activeZdo.IsValid())
      {
        SetStatus(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ErrorPieceInvalid, "Error: Power piece is no longer valid."), ErrorColor);
        return;
      }

      var normalizedChannel = PowerSystemComputeData.NormalizeChannel(_draftChannel);
      if (normalizedChannel.Length > 48)
      {
        SetStatus(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ErrorChannelTooLong, "Error: Channel name must be 48 characters or fewer."), ErrorColor);
        return;
      }

      try
      {
        PowerSystemRPC.Request_UpdatePowerNodeSettings(_activeZdo.m_uid, _draftSharingMode, normalizedChannel, _draftIgnoreVehicles);
        _draftChannel = normalizedChannel;
#if DEBUG
        SetStatus($"Saved (mode={_draftSharingMode}, channel={(string.IsNullOrEmpty(normalizedChannel) ? "default" : normalizedChannel)}, ignoreVehicles={_draftIgnoreVehicles})", SuccessColor);
#else
        SetStatus(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_StatusSaved, "Saved"), SuccessColor);
#endif
        _needsRebuild = true;
      }
      catch (Exception ex)
      {
        SetStatus(string.Format(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ErrorFormat, "Error: {0}"), ex.Message), ErrorColor);
      }
    }

    internal static string ResolveText(string? localized, string fallback) =>
      string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

    private void SetStatus(string message, Color color)
    {
      if (_statusText == null) return;
      _statusText.text = message;
      _statusText.color = color;
    }

    private static Font GetFont()
    {
      return GUIManager.Instance != null && GUIManager.Instance.AveriaSerif != null
        ? GUIManager.Instance.AveriaSerif
        : Resources.GetBuiltinResource<Font>("Arial.ttf");
    }

    [ExcludeFromCodeCoverage(Justification = "Modern uGUI section card builder glue.")]
    private static Transform CreateCard(Transform parent, string name)
    {
      var card = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
      card.transform.SetParent(parent, false);
      card.GetComponent<Image>().color = CardColor;
      var vlg = card.GetComponent<VerticalLayoutGroup>();
      vlg.padding = new RectOffset(12, 12, 10, 10);
      vlg.spacing = 8f;
      vlg.childControlWidth = true;
      vlg.childControlHeight = true;
      vlg.childForceExpandWidth = true;
      vlg.childForceExpandHeight = false;
      var le = card.GetComponent<LayoutElement>();
      le.flexibleWidth = 1f;
      return card.transform;
    }

    [ExcludeFromCodeCoverage(Justification = "Modern uGUI button builder glue.")]
    private static Button CreateModernButton(
      Transform parent,
      string label,
      float width,
      float height,
      Color backgroundColor,
      Action onClick,
      bool centerText = true)
    {
      var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
      go.transform.SetParent(parent, false);
      var le = go.GetComponent<LayoutElement>();
      le.minHeight = height;
      le.preferredHeight = height;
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

      var img = go.GetComponent<Image>();
      img.color = backgroundColor;

      var btn = go.GetComponent<Button>();
      btn.targetGraphic = img;
      btn.onClick.AddListener(() => onClick());

      var textGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
      textGo.transform.SetParent(go.transform, false);
      var txt = textGo.GetComponent<Text>();
      txt.font = GetFont();
      txt.text = label;
      txt.fontSize = 16;
      txt.fontStyle = FontStyle.Bold;
      txt.color = Color.white;
      txt.alignment = centerText ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
      txt.horizontalOverflow = HorizontalWrapMode.Wrap;
      txt.verticalOverflow = VerticalWrapMode.Truncate;
      var txtRt = textGo.GetComponent<RectTransform>();
      txtRt.anchorMin = Vector2.zero;
      txtRt.anchorMax = Vector2.one;
      txtRt.offsetMin = new Vector2(centerText ? 10f : 14f, 2f);
      txtRt.offsetMax = new Vector2(centerText ? -10f : -14f, -2f);
      return btn;
    }

    [ExcludeFromCodeCoverage(Justification = "Modern uGUI input field builder glue.")]
    private static InputField CreateModernInputField(
      Transform parent,
      string initialValue,
      string placeholder,
      Action<string> onValueChanged)
    {
      var go = new GameObject("InputField", typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
      go.transform.SetParent(parent, false);
      go.GetComponent<Image>().color = InputBgColor;
      var le = go.GetComponent<LayoutElement>();
      le.minHeight = 36f;
      le.preferredHeight = 36f;
      le.flexibleWidth = 1f;

      var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
      textGo.transform.SetParent(go.transform, false);
      var text = textGo.GetComponent<Text>();
      text.font = GetFont();
      text.fontSize = 18;
      text.color = Color.white;
      text.alignment = TextAnchor.MiddleLeft;
      text.supportRichText = false;
      var textRt = textGo.GetComponent<RectTransform>();
      textRt.anchorMin = Vector2.zero;
      textRt.anchorMax = Vector2.one;
      textRt.offsetMin = new Vector2(12f, 4f);
      textRt.offsetMax = new Vector2(-12f, -4f);

      var placeholderGo = new GameObject("Placeholder", typeof(RectTransform), typeof(Text));
      placeholderGo.transform.SetParent(go.transform, false);
      var placeholderText = placeholderGo.GetComponent<Text>();
      placeholderText.font = GetFont();
      placeholderText.fontSize = 18;
      placeholderText.fontStyle = FontStyle.Italic;
      placeholderText.color = new Color(0.58f, 0.60f, 0.64f, 0.85f);
      placeholderText.alignment = TextAnchor.MiddleLeft;
      placeholderText.text = placeholder;
      var phRt = placeholderGo.GetComponent<RectTransform>();
      phRt.anchorMin = Vector2.zero;
      phRt.anchorMax = Vector2.one;
      phRt.offsetMin = new Vector2(12f, 4f);
      phRt.offsetMax = new Vector2(-12f, -4f);

      var input = go.GetComponent<InputField>();
      input.textComponent = text;
      input.placeholder = placeholderText;
      input.contentType = InputField.ContentType.Standard;
      input.text = initialValue;
      input.onValueChanged.AddListener(val => onValueChanged(val ?? string.Empty));
      return input;
    }

    [ExcludeFromCodeCoverage(Justification = "uGUI HorizontalLayoutGroup row builder glue.")]
    private static GameObject CreateHorizontalRow(Transform parent, float height, bool controlWidth = false)
    {
      var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      row.transform.SetParent(parent, false);
      var hlg = row.GetComponent<HorizontalLayoutGroup>();
      hlg.spacing = 10f;
      hlg.childAlignment = TextAnchor.MiddleLeft;
      hlg.childControlWidth = controlWidth;
      hlg.childControlHeight = controlWidth;
      hlg.childForceExpandWidth = false;
      hlg.childForceExpandHeight = false;
      var le = row.GetComponent<LayoutElement>();
      le.minHeight = height;
      le.preferredHeight = height;
      return row;
    }

    [ExcludeFromCodeCoverage(Justification = "uGUI Text label builder glue.")]
    private static Text CreateLabel(Transform parent, string text, int fontSize, FontStyle style, Color color)
    {
      var go = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
      go.transform.SetParent(parent, false);
      var label = go.GetComponent<Text>();
      label.font = GetFont();
      label.text = text;
      label.fontSize = fontSize;
      label.fontStyle = style;
      label.color = color;
      label.horizontalOverflow = HorizontalWrapMode.Wrap;
      label.verticalOverflow = VerticalWrapMode.Overflow;
      label.resizeTextForBestFit = false;
      var le = go.GetComponent<LayoutElement>();
      le.flexibleWidth = 1f;
      return label;
    }
  }
}
