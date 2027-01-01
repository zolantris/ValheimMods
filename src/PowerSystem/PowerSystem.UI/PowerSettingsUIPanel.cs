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

    private Canvas? _canvas;
    private GameObject? _panelRoot;
    private RectTransform? _contentRoot;
    private Text? _titleText;
    private Text? _statusText;
    private InputField? _channelInput;

    private ZDO? _activeZdo;
    private string _activePieceLabel = "Power Piece";
    private ActiveTab _activeTab = ActiveTab.Settings;
    private PowerSharingMode _draftSharingMode = PowerSharingMode.VehicleInternalOnly;
    private string _draftChannel = string.Empty;

    // Shield emitter draft state (populated when inspecting a Shield Emitter ZDO)
    private bool _hasShieldEmitterDraft;
    private PowerShieldType _draftShieldType = PowerShieldType.Dome;
    private bool _draftShieldEnabled = true;
    private float _draftShieldRadius = 8f;
    private float _draftShieldWidth = 4f;
    private float _draftShieldHeight = 4f;
    private PowerShieldAttackMode _draftShieldAttackMode = PowerShieldAttackMode.BlockBothSides;

    internal bool HasShieldEmitterDraft => _hasShieldEmitterDraft;
    internal bool DraftShieldEnabled => _draftShieldEnabled;
    internal float DraftShieldRadius => _draftShieldRadius;
    internal float DraftShieldWidth => _draftShieldWidth;
    internal float DraftShieldHeight => _draftShieldHeight;
    internal PowerShieldAttackMode DraftShieldAttackMode => _draftShieldAttackMode;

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
      LoadShieldDraftFromZdo(zdo);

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
      _hasShieldEmitterDraft = false;
      GUIManager.BlockInput(false);
    }

    internal void LoadShieldDraftFromZdo(ZDO? zdo)
    {
      _hasShieldEmitterDraft = false;
      if (zdo == null || !zdo.IsValid()) return;
      if (!PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(zdo, out var emitterData) || emitterData == null)
      {
        return;
      }

      _hasShieldEmitterDraft = true;
      _draftShieldType = emitterData.ShieldType;
      _draftShieldEnabled = emitterData.IsUserEnabled;
      _draftShieldRadius = emitterData.ConfiguredRadius;
      _draftShieldWidth = emitterData.PanelWidth;
      _draftShieldHeight = emitterData.PanelHeight;
      _draftShieldAttackMode = emitterData.AttackMode;
    }

    internal void AdjustDraftShieldRadius(float delta)
    {
      if (!_hasShieldEmitterDraft || float.IsNaN(delta) || float.IsInfinity(delta)) return;
      var minR = _draftShieldType == PowerShieldType.Custom ? 2f : PowerShieldEmitterData.DomeMinRadiusDefault;
      var maxR = _draftShieldType == PowerShieldType.Custom ? 100f : PowerShieldEmitterData.DomeHardMaxRadiusDefault;
      _draftShieldRadius = Mathf.Clamp(_draftShieldRadius + delta, minR, maxR);
      _needsRebuild = true;
    }

    internal void AdjustDraftShieldPanelSize(float deltaWidth, float deltaHeight)
    {
      if (!_hasShieldEmitterDraft) return;
      if (!float.IsNaN(deltaWidth) && !float.IsInfinity(deltaWidth))
      {
        _draftShieldWidth = Mathf.Clamp(_draftShieldWidth + deltaWidth, 1f, 32f);
      }
      if (!float.IsNaN(deltaHeight) && !float.IsInfinity(deltaHeight))
      {
        _draftShieldHeight = Mathf.Clamp(_draftShieldHeight + deltaHeight, 1f, 32f);
      }
      _needsRebuild = true;
    }

    internal void ToggleDraftShieldEnabled()
    {
      if (!_hasShieldEmitterDraft) return;
      _draftShieldEnabled = !_draftShieldEnabled;
      _needsRebuild = true;
    }

    internal void SetDraftShieldAttackMode(PowerShieldAttackMode mode)
    {
      if (!_hasShieldEmitterDraft) return;
      _draftShieldAttackMode = mode;
      _needsRebuild = true;
    }

    internal void RequestRebuildCustomHullForActiveZdo()
    {
      if (_activeZdo == null || !_activeZdo.IsValid()) return;
      for (var i = 0; i < PowerShieldEmitterBridge.Instances.Count; i++)
      {
        var bridge = PowerShieldEmitterBridge.Instances[i];
        if (bridge == null) continue;
        var bridgeZdo = bridge.m_nview != null && bridge.m_nview.IsValid() ? bridge.m_nview.GetZDO() : bridge.Data?.zdo;
        if (bridgeZdo != null && bridgeZdo.m_uid == _activeZdo.m_uid)
        {
          bridge.RequestRebuildCustomHull();
        }
      }
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager uGUI panel creation glue.")]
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

      _panelRoot = GUIManager.Instance.CreateWoodpanel(
        parent: canvasGo.transform,
        anchorMin: new Vector2(0.5f, 0.5f),
        anchorMax: new Vector2(0.5f, 0.5f),
        position: Vector2.zero,
        width: 760f,
        height: 620f,
        draggable: true);

      var rootImage = _panelRoot.GetComponent<Image>();
      if (rootImage != null)
      {
        rootImage.color = new Color(0.18f, 0.16f, 0.15f, 0.98f);
      }

      var vlg = _panelRoot.AddComponent<VerticalLayoutGroup>();
      vlg.padding = new RectOffset(22, 22, 18, 18);
      vlg.spacing = 10f;
      vlg.childControlWidth = true;
      vlg.childControlHeight = true;
      vlg.childForceExpandWidth = true;
      vlg.childForceExpandHeight = false;

      PowerRuntimeHost.AttachResizeHandleHandler?.Invoke(
        _panelRoot.GetComponent<RectTransform>(),
        new Vector2(600f, 460f),
        new Vector2(1400f, 960f));

      // Header row
      var headerRow = CreateHorizontalRow(_panelRoot.transform, 42f);
      _titleText = CreateLabel(headerRow.transform, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_Title, "Power Settings"), 22, FontStyle.Bold, Color.white);
      var closeBtn = GUIManager.Instance.CreateButton(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_Close, "Close"), headerRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 100f, 38f);
      closeBtn.GetComponent<Button>().onClick.AddListener(Close);

      // Tab bar
      var tabRow = CreateHorizontalRow(_panelRoot.transform, 42f);
      var settingsTabBtn = GUIManager.Instance.CreateButton(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_TabSettings, "Settings"), tabRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 180f, 38f);
      settingsTabBtn.GetComponent<Button>().onClick.AddListener(() =>
      {
        _activeTab = ActiveTab.Settings;
        _needsRebuild = true;
      });
      var debuggerTabBtn = GUIManager.Instance.CreateButton(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_TabDebugger, "Debugger"), tabRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 180f, 38f);
      debuggerTabBtn.GetComponent<Button>().onClick.AddListener(() =>
      {
        _activeTab = ActiveTab.Debugger;
        _debugRefreshTimer = 0f;
        _needsRebuild = true;
      });

      // Scrollable body
      var scrollGo = new GameObject("ScrollBody", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
      scrollGo.transform.SetParent(_panelRoot.transform, false);
      scrollGo.GetComponent<Image>().color = new Color(0.10f, 0.10f, 0.12f, 0.92f);
      var scrollLe = scrollGo.GetComponent<LayoutElement>();
      scrollLe.flexibleHeight = 1f;
      scrollLe.minHeight = 260f;

      var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
      viewportGo.transform.SetParent(scrollGo.transform, false);
      var vpRect = viewportGo.GetComponent<RectTransform>();
      vpRect.anchorMin = Vector2.zero;
      vpRect.anchorMax = Vector2.one;
      vpRect.offsetMin = new Vector2(8f, 8f);
      vpRect.offsetMax = new Vector2(-8f, -8f);
      viewportGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.01f);
      viewportGo.GetComponent<Mask>().showMaskGraphic = false;

      var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
      contentGo.transform.SetParent(viewportGo.transform, false);
      _contentRoot = contentGo.GetComponent<RectTransform>();
      _contentRoot.anchorMin = new Vector2(0f, 1f);
      _contentRoot.anchorMax = new Vector2(1f, 1f);
      _contentRoot.pivot = new Vector2(0.5f, 1f);
      _contentRoot.offsetMin = Vector2.zero;
      _contentRoot.offsetMax = Vector2.zero;

      var contentVlg = contentGo.GetComponent<VerticalLayoutGroup>();
      contentVlg.padding = new RectOffset(12, 12, 12, 12);
      contentVlg.spacing = 12f;
      contentVlg.childControlWidth = true;
      contentVlg.childControlHeight = true;
      contentVlg.childForceExpandWidth = true;
      contentVlg.childForceExpandHeight = false;

      var csf = contentGo.GetComponent<ContentSizeFitter>();
      csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

      var scrollRect = scrollGo.GetComponent<ScrollRect>();
      scrollRect.viewport = vpRect;
      scrollRect.content = _contentRoot;
      scrollRect.horizontal = false;
      scrollRect.vertical = true;
      scrollRect.scrollSensitivity = 25f;

      // Bottom status / toast bar
      var statusRow = CreateHorizontalRow(_panelRoot.transform, 34f);
      _statusText = CreateLabel(statusRow.transform, string.Empty, 18, FontStyle.Bold, Color.green);

      _panelRoot.SetActive(false);
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI content rebuild glue.")]
    private void RebuildContent()
    {
      if (_contentRoot == null) return;
      for (var i = _contentRoot.childCount - 1; i >= 0; i--)
      {
        Destroy(_contentRoot.GetChild(i).gameObject);
      }
      _channelInput = null;

      if (_activeZdo == null || !_activeZdo.IsValid())
      {
        CreateLabel(_contentRoot, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_PieceNoLongerValid, "Power piece is no longer valid."), 18, FontStyle.Normal, new Color(1f, 0.45f, 0.45f));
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

    [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI settings tab builder glue.")]
    private void BuildSettingsTab()
    {
      if (_contentRoot == null || _activeZdo == null) return;

      var vehicleId = PowerSystemClusterManager.GetVehicleId(_activeZdo);
      var scopeText = vehicleId != 0
        ? string.Format(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ScopeVehicle, "Mounted on Vehicle #{0}"), vehicleId)
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ScopeBase, "Base / World Piece");
      CreateLabel(_contentRoot, string.Format(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ScopeFormat, "Scope: {0}"), scopeText), 18, FontStyle.Bold, new Color(0.85f, 0.92f, 1f));

      // Sharing Mode section
      CreateLabel(_contentRoot, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_SharingModeLabel, "Power Sharing Mode:"), 18, FontStyle.Bold, Color.white);
      var modeRow = CreateHorizontalRow(_contentRoot, 44f);

      var internalLabel = _draftSharingMode == PowerSharingMode.VehicleInternalOnly
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeInternalSelected, "[X] Vehicle Internal Only (Default)")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeInternalUnselected, "[ ] Vehicle Internal Only (Default)");
      var internalBtn = GUIManager.Instance.CreateButton(internalLabel, modeRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 310f, 40f);
      internalBtn.GetComponent<Button>().onClick.AddListener(() =>
      {
        _draftSharingMode = PowerSharingMode.VehicleInternalOnly;
        _needsRebuild = true;
      });

      var sharedLabel = _draftSharingMode == PowerSharingMode.Shared
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeSharedSelected, "[X] Shared (Same Channel)")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeSharedUnselected, "[ ] Shared (Same Channel)");
      var sharedBtn = GUIManager.Instance.CreateButton(sharedLabel, modeRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 260f, 40f);
      sharedBtn.GetComponent<Button>().onClick.AddListener(() =>
      {
        _draftSharingMode = PowerSharingMode.Shared;
        _needsRebuild = true;
      });

      var hint = _draftSharingMode == PowerSharingMode.VehicleInternalOnly
        ? PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeInternalHint, "Does not export stored/generated power outside this vehicle. Same-channel bases can still recharge this vehicle.")
        : PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ModeSharedHint, "Shares power bidirectionally with bases and other opted-in vehicles on the same channel.");
      CreateLabel(_contentRoot, hint, 16, FontStyle.Italic, new Color(0.78f, 0.78f, 0.82f));

      // Channel section
      CreateLabel(_contentRoot, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ChannelLabel, "Power Channel (leave empty for default):"), 18, FontStyle.Bold, Color.white);
      var channelRow = CreateHorizontalRow(_contentRoot, 44f);
      var inputGo = GUIManager.Instance.CreateInputField(channelRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, InputField.ContentType.Standard, PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ChannelPlaceholder, "default"), 18, 360f, 40f);
      _channelInput = inputGo.GetComponent<InputField>();
      if (_channelInput != null)
      {
        _channelInput.text = _draftChannel;
        _channelInput.onValueChanged.AddListener(val => _draftChannel = val ?? string.Empty);
      }

      var clearBtn = GUIManager.Instance.CreateButton(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ResetDefault, "Reset Default"), channelRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 150f, 40f);
      clearBtn.GetComponent<Button>().onClick.AddListener(() =>
      {
        _draftChannel = string.Empty;
        _needsRebuild = true;
      });

      if (_hasShieldEmitterDraft)
      {
        BuildShieldEmitterSettingsSection();
      }

      // Save row
      var actionRow = CreateHorizontalRow(_contentRoot, 46f);
      var saveBtn = GUIManager.Instance.CreateButton(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_SaveSettings, "Save Settings"), actionRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 200f, 42f);
      saveBtn.GetComponent<Button>().onClick.AddListener(OnSaveClicked);
    }

    [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI shield emitter settings section builder glue.")]
    private void BuildShieldEmitterSettingsSection()
    {
      if (_contentRoot == null) return;

      CreateLabel(
        _contentRoot,
        PowerLocalization.Localize(PowerLocalization.Key_ShieldUI_SectionHeader, "Shield Emitter Configuration:"),
        18,
        FontStyle.Bold,
        new Color(0.72f, 0.92f, 1f));

      var toggleRow = CreateHorizontalRow(_contentRoot, 42f);
      var enabledLabel = _draftShieldEnabled
        ? $"[X] {PowerLocalization.Localize(PowerLocalization.Key_ShieldUI_ToggleEnabled, "Shield Enabled")}"
        : $"[ ] {PowerLocalization.Localize(PowerLocalization.Key_ShieldUI_ToggleEnabled, "Shield Enabled")}";
      var toggleBtn = GUIManager.Instance.CreateButton(enabledLabel, toggleRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 240f, 38f);
      toggleBtn.GetComponent<Button>().onClick.AddListener(ToggleDraftShieldEnabled);

      // Attack Mode row
      CreateLabel(
        _contentRoot,
        PowerLocalization.Localize(PowerLocalization.Key_ShieldAttackModeLabel, "Attack Rule"),
        16,
        FontStyle.Bold,
        Color.white);
      var attackRow = CreateHorizontalRow(_contentRoot, 42f);
      var blockLabel = (_draftShieldAttackMode == PowerShieldAttackMode.BlockBothSides ? "[X] " : "[ ] ") +
        PowerLocalization.Localize(PowerLocalization.Key_ShieldAttackModeBlockBoth, "Block Both Sides");
      var blockBtn = GUIManager.Instance.CreateButton(blockLabel, attackRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 250f, 38f);
      blockBtn.GetComponent<Button>().onClick.AddListener(() => SetDraftShieldAttackMode(PowerShieldAttackMode.BlockBothSides));

      var interiorLabel = (_draftShieldAttackMode == PowerShieldAttackMode.AllowInteriorAttacks ? "[X] " : "[ ] ") +
        PowerLocalization.Localize(PowerLocalization.Key_ShieldAttackModeAllowInterior, "Allow Interior Attacks");
      var interiorBtn = GUIManager.Instance.CreateButton(interiorLabel, attackRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 270f, 38f);
      interiorBtn.GetComponent<Button>().onClick.AddListener(() => SetDraftShieldAttackMode(PowerShieldAttackMode.AllowInteriorAttacks));

      if (_draftShieldType == PowerShieldType.Dome || _draftShieldType == PowerShieldType.Custom)
      {
        var radiusRow = CreateHorizontalRow(_contentRoot, 42f);
        CreateLabel(
          radiusRow.transform,
          $"{PowerLocalization.Localize(PowerLocalization.Key_ShieldRadiusLabel, "Radius")}: {_draftShieldRadius:F1}m",
          16,
          FontStyle.Normal,
          Color.white);
        var decBtn = GUIManager.Instance.CreateButton("-2m", radiusRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 72f, 38f);
        decBtn.GetComponent<Button>().onClick.AddListener(() => AdjustDraftShieldRadius(-2f));
        var incBtn = GUIManager.Instance.CreateButton("+2m", radiusRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 72f, 38f);
        incBtn.GetComponent<Button>().onClick.AddListener(() => AdjustDraftShieldRadius(2f));
      }
      else
      {
        var widthRow = CreateHorizontalRow(_contentRoot, 42f);
        CreateLabel(
          widthRow.transform,
          $"{PowerLocalization.Localize(PowerLocalization.Key_ShieldUI_WidthLabel, "Width")}: {_draftShieldWidth:F1}m",
          16,
          FontStyle.Normal,
          Color.white);
        var wDec = GUIManager.Instance.CreateButton("-1m", widthRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 72f, 38f);
        wDec.GetComponent<Button>().onClick.AddListener(() => AdjustDraftShieldPanelSize(-1f, 0f));
        var wInc = GUIManager.Instance.CreateButton("+1m", widthRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 72f, 38f);
        wInc.GetComponent<Button>().onClick.AddListener(() => AdjustDraftShieldPanelSize(1f, 0f));

        var heightRow = CreateHorizontalRow(_contentRoot, 42f);
        CreateLabel(
          heightRow.transform,
          $"{PowerLocalization.Localize(PowerLocalization.Key_ShieldUI_HeightLabel, "Height")}: {_draftShieldHeight:F1}m",
          16,
          FontStyle.Normal,
          Color.white);
        var hDec = GUIManager.Instance.CreateButton("-1m", heightRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 72f, 38f);
        hDec.GetComponent<Button>().onClick.AddListener(() => AdjustDraftShieldPanelSize(0f, -1f));
        var hInc = GUIManager.Instance.CreateButton("+1m", heightRow.transform, Vector2.zero, Vector2.zero, Vector2.zero, 72f, 38f);
        hInc.GetComponent<Button>().onClick.AddListener(() => AdjustDraftShieldPanelSize(0f, 1f));
      }

      if (_draftShieldType == PowerShieldType.Custom)
      {
        var hullRow = CreateHorizontalRow(_contentRoot, 42f);
        var rebuildBtn = GUIManager.Instance.CreateButton(
          PowerLocalization.Localize(PowerLocalization.Key_ShieldUI_RebuildHull, "Rebuild Convex Hull"),
          hullRow.transform,
          Vector2.zero,
          Vector2.zero,
          Vector2.zero,
          240f,
          38f);
        rebuildBtn.GetComponent<Button>().onClick.AddListener(RequestRebuildCustomHullForActiveZdo);
      }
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
        SetStatus(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ErrorPieceInvalid, "Error: Power piece is no longer valid."), new Color(1f, 0.4f, 0.4f));
        return;
      }

      var normalizedChannel = PowerSystemComputeData.NormalizeChannel(_draftChannel);
      if (normalizedChannel.Length > 48)
      {
        SetStatus(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ErrorChannelTooLong, "Error: Channel name must be 48 characters or fewer."), new Color(1f, 0.4f, 0.4f));
        return;
      }

      try
      {
        PowerSystemRPC.Request_UpdatePowerNodeSettings(_activeZdo.m_uid, _draftSharingMode, normalizedChannel);
        if (_hasShieldEmitterDraft)
        {
          PowerShieldRPC.Request_ToggleShield(_activeZdo.m_uid, _draftShieldEnabled);
          PowerShieldRPC.Request_UpdateShieldSettings(
            _activeZdo.m_uid,
            _draftShieldRadius,
            _draftShieldWidth,
            _draftShieldHeight,
            _draftShieldAttackMode);
        }
        _draftChannel = normalizedChannel;
#if DEBUG
        SetStatus($"Saved (mode={_draftSharingMode}, channel={(string.IsNullOrEmpty(normalizedChannel) ? "default" : normalizedChannel)})", new Color(0.45f, 0.95f, 0.55f));
#else
        SetStatus(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_StatusSaved, "Saved"), new Color(0.45f, 0.95f, 0.55f));
#endif
        _needsRebuild = true;
      }
      catch (Exception ex)
      {
        SetStatus(string.Format(PowerLocalization.Localize(PowerLocalization.Key_PowerUI_ErrorFormat, "Error: {0}"), ex.Message), new Color(1f, 0.4f, 0.4f));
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

    [ExcludeFromCodeCoverage(Justification = "uGUI HorizontalLayoutGroup row builder glue.")]
    private static GameObject CreateHorizontalRow(Transform parent, float height)
    {
      var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      row.transform.SetParent(parent, false);
      var hlg = row.GetComponent<HorizontalLayoutGroup>();
      hlg.spacing = 10f;
      hlg.childAlignment = TextAnchor.MiddleLeft;
      hlg.childControlWidth = false;
      hlg.childControlHeight = false;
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
      label.font = GUIManager.Instance.AveriaSerif ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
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
