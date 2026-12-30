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
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.RPC;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.SharedScripts.VehicleGui;
using ValheimVehicles.UI.State;
using VehicleRails.Services;
using ZdoWatcher;
using VehicleRails.Integrations;

namespace ValheimVehicles.UI;

/// <summary>
/// Controller- and mouse-friendly uGUI Rail Network panel (built on Jötunn's
/// GUIManager.CustomGUIFront). Supports D-pad / stick navigation via Unity's
/// EventSystem, JoyButtonA to activate, and JoyButtonB / ESC to close.
/// </summary>
public class RailUIPanel : MonoBehaviour
{
  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  public RailUIPanel()
  {
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  static RailUIPanel()
  {
  }

  private static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  private enum PanelMode
  {
    Station,
    Car,
    Pole
  }

  internal enum StationTab
  {
    Overview = 0,
    Vehicles = 1,
    Schedules = 2,
    Routes = 3,
    RailIds = 4,
    Builder = 5,
    Map = 6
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
  private bool _hasPendingNetworkUpdate;
  private int _lastRenderedVersion = -1;
  private string _lastRenderedFingerprint = string.Empty;
  private string _lastTabBarKey = string.Empty;
  private PanelMode _mode = PanelMode.Station;
  private static StationTab _lastSelectedStationTab = StationTab.Overview;
  private StationTab _activeStationTab = StationTab.Overview;
  internal StationTab ActiveStationTab => _activeStationTab;
  internal static StationTab LastSelectedStationTab
  {
    get => _lastSelectedStationTab;
    set => _lastSelectedStationTab = value;
  }
  private CarTab _activeCarTab = CarTab.Travel;
  private PoleTab _activePoleTab = PoleTab.AssignRailId;
  private string _selectedScheduleCarId = string.Empty;
  private string _editingTargetStationId = string.Empty;
  private string _editingLineId = string.Empty;
  private readonly GuiListState _connectedRoutesListState = new(sortAscending: true);
  private readonly GuiListState _availableStationsListState = new(sortAscending: true);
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
  private string _stationDockOffsetXInput = "0";
  private string _stationDockOffsetYInput = "0";
  private string _stationDockOffsetZInput = "0";
  private string _carDockOffsetXInput = "0";
  private string _carDockOffsetYInput = "0";
  private string _carDockOffsetZInput = "0";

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
  private readonly List<LiveEitrBinding> _liveEitrBindings = new();
  private readonly List<LivePositionBinding> _livePositionBindings = new();
  private readonly Dictionary<string, RailCarMovementDriverCore> _livePositionEvaluators = new(StringComparer.Ordinal);
  private readonly Dictionary<string, string> _selectedSendTargetByCar = new(StringComparer.Ordinal);
  private string _pendingOverrideCarId = string.Empty;
  private string _pendingOverrideDestId = string.Empty;
  private string _pendingOverrideDestName = string.Empty;
  private bool _pendingOverrideIsAuto;
  private float _nextEtaRefreshTime;
  private float _nextEitrRefreshTime;
  private float _nextPositionRefreshTime;
  private float _nextMissingStationSyncTime;
  private string _vehicleTableSearch = string.Empty;
  private string _scheduleTableSearch = string.Empty;
  private RailStationTableSort _scheduleTableSort = RailStationTableSort.Name;
  private bool _scheduleTableAscending = true;
  private bool _scheduleTableNetworkOnly = true;
  private bool _vehicleTableNetworkOnly = true;
  private RailStationTableSort _vehicleTableSort = RailStationTableSort.Name;
  private bool _vehicleTableAscending = true;
  private string _stationSendPanelCarId = string.Empty;
  private string _stationSendSearch = string.Empty;
  private RailStationTableSort _stationSendSort = RailStationTableSort.Distance;
  private bool _stationSendAscending = true;
  private string _stationSendDestinationId = string.Empty;
  private string _stopPickerCarId = string.Empty;
  private int _stopPickerEditIndex = -1;
  private string _stopPickerSearch = string.Empty;
  private RailStationTableSort _stopPickerSort = RailStationTableSort.Distance;
  private bool _stopPickerAscending = true;

  private readonly struct LiveEtaBinding
  {
    public readonly Text Label;
    public readonly string CarId;
    public readonly string? TargetStationId;
    public readonly string Prefix;
    public readonly string Suffix;

    [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
    public LiveEtaBinding(Text label, string carId, string? targetStationId, string prefix, string suffix)
    {
      Label = label;
      CarId = carId;
      TargetStationId = targetStationId;
      Prefix = prefix;
      Suffix = suffix;
    }
  }

  private enum LiveEitrFormatMode
  {
    StationTableStatus = 0,
    CarControllerFuelAndEitr = 1
  }

  private readonly struct LiveEitrBinding
  {
    public readonly Text Label;
    public readonly string CarId;
    public readonly string Prefix;
    public readonly LiveEitrFormatMode FormatMode;

    [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
    public LiveEitrBinding(Text label, string carId, string prefix, LiveEitrFormatMode formatMode)
    {
      Label = label;
      CarId = carId;
      Prefix = prefix;
      FormatMode = formatMode;
    }
  }

  private readonly struct LivePositionBinding
  {
    public readonly Text Label;
    public readonly string CarId;
    public readonly Vector3 ReferencePosition;
    public readonly string UnitSuffix;
    public readonly Text? StatusLabel;
    public readonly string StationId;

    [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
    public LivePositionBinding(
      Text label,
      string carId,
      Vector3 referencePosition,
      string unitSuffix,
      Text? statusLabel = null,
      string stationId = "")
    {
      Label = label;
      CarId = carId;
      ReferencePosition = referencePosition;
      UnitSuffix = unitSuffix;
      StatusLabel = statusLabel;
      StationId = stationId;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void OnEnable()
  {
    RailUIEvents.OpenStationRequested += OpenForStation;
    RailUIEvents.OpenCarRequested += OpenForCar;
    RailUIEvents.OpenPoleRequested += OpenForPole;
    RailSystemRPC.OnActionError += HandleServerActionError;
    Zolantris.ModUtils.Interfaces.FabricationServiceRegistry.Current.OnStationStateChanged += HandleFabricationStateChanged;
    var controller = RailNetworkController.Instance;
    if (controller != null) controller.OnNetworkChanged += HandleNetworkChanged;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void OnDisable()
  {
    RailUIEvents.OpenStationRequested -= OpenForStation;
    RailUIEvents.OpenCarRequested -= OpenForCar;
    RailUIEvents.OpenPoleRequested -= OpenForPole;
    RailSystemRPC.OnActionError -= HandleServerActionError;
    Zolantris.ModUtils.Interfaces.FabricationServiceRegistry.Current.OnStationStateChanged -= HandleFabricationStateChanged;
    var controller = RailNetworkController.Instance;
    if (controller != null) controller.OnNetworkChanged -= HandleNetworkChanged;
    Close();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void HandleServerActionError(string carId, string error)
  {
    if (!_isOpen || string.IsNullOrEmpty(error)) return;
    if (!string.IsNullOrEmpty(_activeCarId) && !string.IsNullOrEmpty(carId) &&
        !string.Equals(_activeCarId, carId, StringComparison.Ordinal))
    {
      return;
    }

    SetError(error);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void HandleFabricationStateChanged(string stationId)
  {
    if (stationId != _activeStationId ||
        !Zolantris.ModUtils.Interfaces.FabricationServiceRegistry.Current.ShouldRefreshBuilderTab(stationId, _activeStationTab == StationTab.Builder, Time.unscaledTime))
    {
      return;
    }

    if (_isOpen && _mode == PanelMode.Station && _activeStationTab == StationTab.Builder)
    {
      _needsRebuild = true;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void HandleNetworkChanged()
  {
    if (_isOpen && !(_mode == PanelMode.Station && _activeStationTab == StationTab.Builder))
      _hasPendingNetworkUpdate = true;
  }

  public void OpenForStation(string stationId)
  {
    _activeStationId = stationId ?? string.Empty;
    _activeCarId = string.Empty;
    _activePoleId = string.Empty;
    _activeStationTab = _lastSelectedStationTab;
    _editingTargetStationId = string.Empty;
    _editingLineId = string.Empty;
    _editingPoleIds.Clear();
    _connectedRoutesListState.Reset(sortAscending: true);
    _availableStationsListState.Reset(sortAscending: true);
    ClearPendingScheduleOverride();
    ResetScheduleSubEditors();
    _mode = PanelMode.Station;
    SetStatus(string.Empty);

    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.Graph.TryGetStation(_activeStationId, out var st) && st != null)
    {
      _stationNameInput = st.Name;
      SyncDockOffsetInputs(st.DockOffset, ref _stationDockOffsetXInput, ref _stationDockOffsetYInput,
        ref _stationDockOffsetZInput);
    }
    else
    {
      _stationNameInput = _activeStationId;
      SyncDockOffsetInputs(RailConfig.GetDefaultStationDockOffset(), ref _stationDockOffsetXInput,
        ref _stationDockOffsetYInput, ref _stationDockOffsetZInput);
    }

    ShowPanel();
    RequestMissingStationSync();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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
    {
      _carNameInput = car.Name;
      SyncDockOffsetInputs(car.StationDockOffset, ref _carDockOffsetXInput, ref _carDockOffsetYInput,
        ref _carDockOffsetZInput);
    }
    else
    {
      _carNameInput = string.Empty;
      SyncDockOffsetInputs(Vector3.zero, ref _carDockOffsetXInput, ref _carDockOffsetYInput,
        ref _carDockOffsetZInput);
    }

    ShowPanel();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  public void OpenForPole(string poleId)
  {
    _activePoleId = poleId ?? string.Empty;
    _activeStationId = string.Empty;
    _activeCarId = string.Empty;
    ResetScheduleSubEditors();
    _mode = PanelMode.Pole;
    _statusMessage = string.Empty;

    var controller = RailNetworkController.Instance;
    if (controller != null && controller.Simulation.PylonTowers.TryGetValue(_activePoleId, out var pole))
      _customRailIdInput = pole.AssignedLineId ?? string.Empty;
    else
      _customRailIdInput = string.Empty;

    ShowPanel();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void ShowPanel()
  {
    EnsurePanelCreated();
    if (_panelRoot == null) return;

    _isOpen = true;
    _openedFrame = Time.frameCount;
    _panelRoot.SetActive(true);
    GUIManager.BlockInput(InputsConfig.RailPanelBlocksGameInput.Value);
    RebuildContent(true);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  public void Close()
  {
    if (!_isOpen) return;
    _isOpen = false;
    _editingTargetStationId = string.Empty;
    _editingLineId = string.Empty;
    _editingPoleIds.Clear();
    _connectedRoutesListState.Reset(sortAscending: true);
    _availableStationsListState.Reset(sortAscending: true);
    ClearPendingScheduleOverride();
    ResetScheduleSubEditors();
    _liveEtaBindings.Clear();
    _liveEitrBindings.Clear();
    _livePositionBindings.Clear();
    _livePositionEvaluators.Clear();
    Zolantris.ModUtils.Interfaces.FabricationServiceRegistry.Current.ClearScrapHighlight();
    if (_panelRoot != null) _panelRoot.SetActive(false);
    if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    GUIManager.BlockInput(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void Update()
  {
    if (!_isOpen) return;
    RequestMissingStationSync();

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

    if (_liveEitrBindings.Count > 0 &&
        RailUIPanelLogic.ShouldRefreshLiveElement(Time.unscaledTime, _nextEitrRefreshTime))
    {
      _nextEitrRefreshTime = Time.unscaledTime + RailUIPanelLogic.LiveEitrRefreshIntervalSeconds;
      RefreshLiveEitrLabels();
    }

    if (_livePositionBindings.Count > 0 &&
        RailUIPanelLogic.ShouldRefreshLiveElement(Time.unscaledTime, _nextPositionRefreshTime))
    {
      _nextPositionRefreshTime = Time.unscaledTime + RailUIPanelLogic.LivePositionRefreshIntervalSeconds;
      RefreshLivePositionLabels();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void RequestMissingStationSync()
  {
    if (_mode != PanelMode.Station ||
        string.IsNullOrEmpty(_activeStationId) ||
        ZNet.instance == null)
      return;

    var controller = RailNetworkController.Instance;
    var stationRegistered = controller != null &&
                            controller.Simulation.Graph.TryGetStation(_activeStationId, out _);
    if (!RailUIPanelLogic.ShouldRequestMissingStationSync(
          !ZNet.instance.IsServer(),
          stationRegistered,
          Time.unscaledTime,
          _nextMissingStationSyncTime))
      return;

    _nextMissingStationSyncTime = Time.unscaledTime + 2f;
    ZdoWatchController.Instance?.RequestAllPersistentZdosFromServer();
    if (VehicleStationComponent.ActiveById.TryGetValue(_activeStationId, out var stationComp) && stationComp != null)
    {
      RailSystemRPC.RequestRegisterStation(stationComp.BuildStationDataFromScene());
    }
    RailSystemRPC.RequestFullSync();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

      if (car.Status != RailCarStatus.Moving && car.Status != RailCarStatus.ExitingDock)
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void RefreshLiveEitrLabels()
  {
    var controller = RailNetworkController.Instance;
    if (controller == null) return;

    for (var i = 0; i < _liveEitrBindings.Count; i++)
    {
      var binding = _liveEitrBindings[i];
      if (binding.Label == null) continue;
      if (!controller.Simulation.TryGetCar(binding.CarId, out var car) || car == null) continue;

      var formatted = binding.FormatMode == LiveEitrFormatMode.CarControllerFuelAndEitr
        ? RailUIPanelLogic.FormatCarControllerFuelAndEitr(car)
        : $"{binding.Prefix}{RailUIPanelLogic.FormatVehicleEitrStatus(car)}";

      if (RailUIPanelLogic.TryComputeUpdatedText(binding.Label.text, formatted, out var updated))
      {
        binding.Label.text = updated;
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void RefreshLivePositionLabels()
  {
    var controller = RailNetworkController.Instance;
    if (controller == null) return;

    var graph = controller.Simulation.Graph;
    var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : DateTime.UtcNow.Ticks;

    for (var i = 0; i < _livePositionBindings.Count; i++)
    {
      var binding = _livePositionBindings[i];
      if (binding.Label == null) continue;
      if (!controller.Simulation.TryGetCar(binding.CarId, out var car) || car == null) continue;

      var hasPos = TryGetVehicleWorldPosition(car, graph, nowTicks, out var carPos);
      var formatted = RailUIPanelLogic.FormatRelativePosition(
        hasPos, binding.ReferencePosition, carPos, binding.UnitSuffix);

      if (RailUIPanelLogic.TryComputeUpdatedText(binding.Label.text, formatted, out var updated))
      {
        binding.Label.text = updated;
      }

      if (binding.StatusLabel != null)
      {
        var formattedStatus = RailUIPanelLogic.FormatVehicleTableStatus(
          car, binding.StationId, graph, richText: true);
        if (RailUIPanelLogic.TryComputeUpdatedText(binding.StatusLabel.text, formattedStatus, out var updatedStatus))
        {
          binding.StatusLabel.text = updatedStatus;
        }
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private RailCarMovementDriverCore GetOrCreateLivePositionEvaluator(string carId)
  {
    if (!_livePositionEvaluators.TryGetValue(carId, out var evaluator))
    {
      evaluator = new RailCarMovementDriverCore();
      _livePositionEvaluators[carId] = evaluator;
    }

    return evaluator;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void LateUpdate()
  {
    if (!_isOpen) return;
    var controller = RailNetworkController.Instance;
    var isBuilderTab = _mode == PanelMode.Station && _activeStationTab == StationTab.Builder;
    var versionChanged = !isBuilderTab && controller != null && controller.NetworkVersion != _lastRenderedVersion;
    var networkDataChanged = !isBuilderTab && (_hasPendingNetworkUpdate || versionChanged);
    var currentFingerprint = networkDataChanged && !_needsRebuild
      ? ComputeActiveViewFingerprint(controller)
      : string.Empty;

    var action = RailUIPanelLogic.EvaluateLateUpdateRefresh(
      _isOpen,
      _needsRebuild,
      networkDataChanged,
      IsUserInteractingWithPanel(),
      _lastRenderedFingerprint,
      currentFingerprint);

    if (action == RailUIRefreshAction.SyncVersionOnly)
    {
      if (controller != null) _lastRenderedVersion = controller.NetworkVersion;
      _hasPendingNetworkUpdate = false;
      if (_liveEitrBindings.Count > 0) RefreshLiveEitrLabels();
      return;
    }

    if (action == RailUIRefreshAction.Rebuild)
    {
      _needsRebuild = false;
      _hasPendingNetworkUpdate = false;
      RebuildContent();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private bool IsUserInteractingWithPanel()
  {
    if (HasOpenDropdown()) return true;
    if (HasFocusedInputField()) return true;
    if (Input.GetMouseButton(0)) return true;
    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private bool HasFocusedInputField()
  {
    if (_contentRoot != null)
    {
      var inputs = _contentRoot.GetComponentsInChildren<InputField>(false);
      for (var i = 0; i < inputs.Length; i++)
        if (inputs[i] != null && inputs[i].isFocused)
          return true;
    }

    var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
    if (selected != null)
    {
      var selectedInput = selected.GetComponent<InputField>();
      if (selectedInput != null && selectedInput.isFocused) return true;
    }

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private string ComputeActiveViewFingerprint(RailNetworkController? controller)
  {
    if (controller == null) return "no-controller";
    if (_mode == PanelMode.Station && _activeStationTab == StationTab.Schedules)
    {
      var connectedCars = controller.Simulation.GetConnectedCarsForStation(_activeStationId);
      var connectedSet = new HashSet<string>(StringComparer.Ordinal);
      for (var i = 0; i < connectedCars.Count; i++) connectedSet.Add(connectedCars[i].CarId);

      var otherCars = new List<RailCarState>();
      foreach (var c in controller.Simulation.Cars.Values)
      {
        if (c == null || connectedSet.Contains(c.CarId)) continue;
        otherCars.Add(c);
      }

      return RailUIPanelLogic.ComputeStationSchedulesFingerprint(
        _activeStationId,
        connectedCars,
        otherCars,
        _scheduleTableNetworkOnly,
        _selectedScheduleCarId);
    }

    if (_mode == PanelMode.Station && _activeStationTab == StationTab.Vehicles)
    {
      var graph = controller.Simulation.Graph;
      if (graph.TryGetStation(_activeStationId, out var station) && station != null)
      {
        if (!string.IsNullOrEmpty(_stationSendPanelCarId))
        {
          controller.Simulation.TryGetCar(_stationSendPanelCarId, out var sendCar);
          var sendNowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
          var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
          var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
          var hasSendVehiclePos = TryGetVehicleWorldPosition(sendCar, graph, sendNowTicks, out var sendVehiclePos);
          var sendOptions = RailUIPanelLogic.BuildStationSendDestinationOptions(
            controller.Simulation,
            sendCar,
            sendNowTicks,
            speed,
            dwell,
            hasSendVehiclePos ? sendVehiclePos : Vector3.zero,
            RailConfig.MaxDockingDistance?.Value ?? 50f);
          var reachableIds = new List<string>(sendOptions.Count);
          for (var i = 0; i < sendOptions.Count; i++) reachableIds.Add(sendOptions[i].StationId);
          return RailUIPanelLogic.ComputeStationSendPanelFingerprint(
            station.StationId,
            sendCar,
            _stationSendDestinationId,
            reachableIds);
        }

        var connected = controller.Simulation.GetConnectedCarsForStation(station.StationId);
        var connectedIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < connected.Count; i++) connectedIds.Add(connected[i].CarId);

        var allCars = new List<RailCarState>(controller.Simulation.Cars.Count);
        foreach (var car in controller.Simulation.Cars.Values)
        {
          if (car != null) allCars.Add(car);
        }

        var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
        var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : DateTime.UtcNow.Ticks;
        var dockVehicles = BuildNonRailStationVehicleCandidates(station);
        return RailUIPanelLogic.ComputeStationVehiclesTableFingerprint(
          station.StationId,
          allCars,
          connectedIds,
          _vehicleTableNetworkOnly,
          (int)_vehicleTableSort,
          _vehicleTableAscending,
          car =>
          {
            var hasPos = TryGetVehicleWorldPosition(car, graph, nowTicks, out var carPos);
            return RailUIPanelLogic.CanConnectVehicleToStation(car, station, hasPos, carPos, maxDockDist, out _);
          },
          dockVehicles,
          DockingConfig.IsDockClampRequiredOnVehicle,
          LocalAdminPermission.IsLocalPlayerAdmin(SynchronizationManagerAdminProvider.Instance));
      }
    }

    if (_mode == PanelMode.Car)
    {
      controller.Simulation.TryGetCar(_activeCarId, out var activeCar);
      var graph = controller.Simulation.Graph;
      var curStationName = activeCar != null &&
                           !string.IsNullOrEmpty(activeCar.CurrentStationId) &&
                           graph.TryGetStation(activeCar.CurrentStationId, out var curSt) &&
                           curSt != null
        ? curSt.Name
        : "(Not docked to a station)";
      var destId = RailMotionTimeline.GetDestinationStationId(activeCar);
      return RailUIPanelLogic.ComputeCarControllerFingerprint(
        activeCar,
        (int)_activeCarTab,
        curStationName,
        destId);
    }

    // Other tabs fall back to network version so their live data still refreshes when not interacting.
    return $"{_mode}|{_activeStationTab}|{_activeCarTab}|{_activePoleTab}|v{controller.NetworkVersion}";
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private bool HasOpenDropdown()
  {
    if (_contentRoot == null) return false;
    var dropdowns = _contentRoot.GetComponentsInChildren<Dropdown>(false);
    for (var i = 0; i < dropdowns.Length; i++)
      if (dropdowns[i] != null && dropdowns[i].transform.Find("Dropdown List") != null)
        return true;

    return false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

    // Modern dark charcoal panel styling matching Vehicle Panel (VehicleGuiWidgets).
    var panelImage = _panelRoot.GetComponent<Image>();
    if (panelImage != null)
    {
      panelImage.sprite = null;
      panelImage.color = new Color(0.09f, 0.085f, 0.08f, 0.97f);
    }

    var layout = _panelRoot.AddComponent<VerticalLayoutGroup>();
    PanelResizeHandle.Attach((RectTransform)_panelRoot.transform, new Vector2(680f, 520f), new Vector2(1800f, 1040f));
    layout.padding = new RectOffset(24, 24, 20, 20);
    layout.spacing = 10f;
    layout.childAlignment = TextAnchor.UpperCenter;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = false;
    layout.childForceExpandHeight = false;

    _titleText = CreateLabel(_panelRoot.transform,
      ResolveText(RailTranslations.RailUI_TitleDefault, "Eitr Rail Network"), 24, TextAnchor.MiddleCenter,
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
    tabHl.childForceExpandWidth = false;
    tabHl.childForceExpandHeight = false;
    var tabLe = tabBarGo.GetComponent<LayoutElement>();
    tabLe.minHeight = RailUIPanelLogic.ButtonHeight + 4f;
    tabLe.preferredHeight = RailUIPanelLogic.ButtonHeight + 4f;
    tabLe.flexibleHeight = 0f;
    _tabBarRoot = tabBarGo.transform;

    // ScrollView container with high-contrast dark charcoal backdrop
    var scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(Image));
    scrollGo.transform.SetParent(_panelRoot.transform, false);
    var scrollLe = scrollGo.AddComponent<LayoutElement>();
    scrollLe.flexibleWidth = 1f;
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

    var closeBtn = CreateButton(_panelRoot.transform,
      ResolveText(ModTranslations.RailUI_CloseButton, "Close (ESC / B)"), Close);
    var closeLe = closeBtn.gameObject.GetComponent<LayoutElement>();
    if (closeLe != null)
    {
      closeLe.minHeight = RailUIPanelLogic.ButtonHeight;
      closeLe.preferredHeight = RailUIPanelLogic.ButtonHeight;
      closeLe.flexibleHeight = 0f;
    }

    _panelRoot.SetActive(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void RebuildContent(bool resetScroll = false)
  {
    if (_contentRoot == null) return;

    var savedScrollPos = _scrollRect != null ? _scrollRect.verticalNormalizedPosition : 1f;
    var tabBarKey = $"{_mode}|{_activeStationTab}|{_activeCarTab}|{_activePoleTab}";
    var shouldRebuildTabBar = _tabBarRoot != null &&
                              (_tabBarRoot.childCount == 0 ||
                               !string.Equals(_lastTabBarKey, tabBarKey, StringComparison.Ordinal));

    if (shouldRebuildTabBar && _tabBarRoot != null)
    {
      ClearChildren(_tabBarRoot);
      _lastTabBarKey = tabBarKey;
    }

    ClearChildren(_contentRoot);

    _focusables.Clear();
    _liveEtaBindings.Clear();
    _liveEitrBindings.Clear();
    _livePositionBindings.Clear();
    _nextEtaRefreshTime = 0f;
    _nextEitrRefreshTime = Time.unscaledTime + RailUIPanelLogic.LiveEitrRefreshIntervalSeconds;
    _nextPositionRefreshTime = Time.unscaledTime + RailUIPanelLogic.LivePositionRefreshIntervalSeconds;

    if (_tabBarRoot != null && !shouldRebuildTabBar)
    {
      var existingTabSelectables = _tabBarRoot.GetComponentsInChildren<Selectable>(false);
      for (var i = 0; i < existingTabSelectables.Length; i++)
        RegisterFocusable(existingTabSelectables[i]);
    }

    if (_titleText != null)
      _titleText.text = _mode switch
      {
        PanelMode.Station => ResolveText(ModTranslations.RailUI_TitleStation, "Vehicle Station"),
        PanelMode.Pole => ResolveText(RailTranslations.RailUI_TitlePole, "Eitr Rail Pylon Tower"),
        _ => ResolveText(RailTranslations.RailUI_TitleCar, "Rail Vehicle Controller")
      };

    if (_statusText != null) _statusText.text = _statusMessage;

    var controller = RailNetworkController.Instance;
    if (controller == null)
    {
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_ControllerUnavailable, "Rail Network Controller unavailable."), 15);
      return;
    }

    _lastRenderedVersion = controller.NetworkVersion;
    _lastRenderedFingerprint = ComputeActiveViewFingerprint(controller);

    if (_mode == PanelMode.Station)
      BuildStationContent(controller);
    else if (_mode == PanelMode.Pole)
      BuildPoleContent(controller);
    else
      BuildCarControllerContent(controller);

    WireVerticalControllerNavigation();
    RefreshLayoutImmediate();
    if (_scrollRect != null) _scrollRect.verticalNormalizedPosition = resetScroll ? 1f : Mathf.Clamp01(savedScrollPos);
    if (ZInput.IsGamepadActive() && _focusables.Count > 0 && EventSystem.current != null)
      EventSystem.current.SetSelectedGameObject(_focusables[0].gameObject);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void RefreshLayoutImmediate()
  {
    if (_contentRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRect);
    if (_panelRoot != null)
    {
      var panelRect = _panelRoot.GetComponent<RectTransform>();
      if (panelRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
    }

    Canvas.ForceUpdateCanvases();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ClearChildren(Transform container)
  {
    if (container == null) return;
    for (var i = container.childCount - 1; i >= 0; i--)
    {
      var child = container.GetChild(i);
      child.SetParent(null, false);
      Destroy(child.gameObject);
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static Transform CreateVerticalContainer(Transform parent, string name)
  {
    var go = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var vlg = go.GetComponent<VerticalLayoutGroup>();
    vlg.spacing = 6f;
    vlg.childAlignment = TextAnchor.UpperLeft;
    vlg.childControlWidth = true;
    vlg.childControlHeight = true;
    vlg.childForceExpandWidth = true;
    vlg.childForceExpandHeight = false;
    var le = go.GetComponent<LayoutElement>();
    le.flexibleWidth = 1f;
    return go.transform;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildStationContent(RailNetworkController controller)
  {
    if (_contentRoot == null) return;

    // Always render all station tabs even when server registration/sync is still pending
    // so the HUD never degrades into a broken tabless window.
    if (_tabBarRoot != null && _tabBarRoot.childCount == 0)
    {
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(ModTranslations.RailUI_TabOverview, "Overview"), _activeStationTab == StationTab.Overview,
        () => SwitchStationTab(StationTab.Overview)));
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(RailTranslations.RailUI_TabVehicles, "Vehicles"), _activeStationTab == StationTab.Vehicles,
        () => SwitchStationTab(StationTab.Vehicles)));
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(RailTranslations.RailUI_TabSchedules, "Schedules"), _activeStationTab == StationTab.Schedules,
        () => SwitchStationTab(StationTab.Schedules)));
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(RailTranslations.RailUI_TabRoutes, "Routes"), _activeStationTab == StationTab.Routes,
        () => SwitchStationTab(StationTab.Routes)));
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(RailTranslations.RailUI_TabRailIds, "Rail IDs"), _activeStationTab == StationTab.RailIds,
        () => SwitchStationTab(StationTab.RailIds)));
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(ModTranslations.RailUI_TabBuilder, "Builder"), _activeStationTab == StationTab.Builder,
        () => SwitchStationTab(StationTab.Builder)));
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(RailTranslations.RailUI_TabMap, "Map"), _activeStationTab == StationTab.Map,
        () => SwitchStationTab(StationTab.Map)));
    }

    var graph = controller.Simulation.Graph;
    if (!graph.TryGetStation(_activeStationId, out var station) || station == null)
    {
      BuildUnregisteredStationTabContent(controller);
      return;
    }

    if (_activeStationTab == StationTab.Map)
    {
      VehicleStationMapTabView.Build(
        _contentRoot,
        station,
        () => _needsRebuild = true,
        msg => SetStatus(msg),
        () => OpenInteractiveMapViewForStation(station));
      return;
    }

    if (_activeStationTab == StationTab.Builder)
    {
      Zolantris.ModUtils.Interfaces.FabricationServiceRegistry.Current.BuildStationBuilderTab(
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
      CreateLabel(_contentRoot,
        string.Format(ResolveText(ModTranslations.RailUI_StationLabelFormat, "Station: {0} ({1})"), station.Name,
          station.StationId), 15, TextAnchor.MiddleLeft,
        Color.white);
      float dedicatedAvail = 0f;
      float dedicatedCap = 0f;
      if (!string.IsNullOrEmpty(station.PowerNetworkId))
      {
        controller.GetPowerNetworkEnergySummary(station.PowerNetworkId, out dedicatedAvail, out dedicatedCap);
      }

      controller.GetStationNetworkEnergySummary(station.StationId, out var netAvail, out var netCap, out var netCount);
      var powerSummaryText = RailUIPanelLogic.FormatStationPowerOverview(
        station.PowerNetworkId,
        dedicatedAvail,
        dedicatedCap,
        netCount,
        netAvail,
        netCap);
      CreateLabel(_contentRoot, powerSummaryText, 14, TextAnchor.MiddleLeft, Color.cyan);

      var nameRow = CreateRow(_contentRoot);
      var nameInput = CreateInputField(nameRow, _stationNameInput,
        ResolveText(ModTranslations.RailUI_StationNamePlaceholder, "Station Name"), val => _stationNameInput = val);
      RegisterFocusable(nameInput);
      RegisterFocusable(CreateButton(nameRow, ResolveText(ModTranslations.RailUI_RenameButton, "Rename"), () =>
      {
        ApplyStationRename(controller, station, _stationNameInput);
        SetStatus(ResolveText(RailTranslations.RailUI_StatusStationRenameRequested, "Station rename requested."));
      }, 110f));

      // Shared Docking Configurator (Dock Offset, Dock Rotation, Min Clearance, Entry/Exit, 3D Visualizer)
      VehicleStationComponent.ActiveById.TryGetValue(station.StationId, out var stationComp);
      var stationProfile = stationComp != null
        ? stationComp.GetDockingProfile()
        : DockingProfileConfig.CreateStationDefault(station.DockOffset);
      stationProfile.DockOffset = station.DockOffset;
      stationProfile.DockYawOffset = VehicleStationData.NormalizeYawDegrees(station.DockYawOffsetDegrees);

      var sharedWidgets = new VehicleGuiWidgets(
        () => GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : null);
      VehicleDockConfiguratorWidgets.Render(
        _contentRoot,
        sharedWidgets,
        new VehicleDockConfiguratorWidgets.ConfiguratorCallbacks
        {
          HeaderTitle = ResolveText(ModTranslations.RailUI_BoardingDockOffset, "Station Docking Defaults & Safety"),
          ShowDockPointOffset = true,
          ShowDockYaw = true,
          ShowMinClearance = false,
          ShowKeepOutBox = true,
          ShowAutoDockZone = true,
          ShowMaxDockDistance = true,
          Profile = stationProfile,
          DefaultDockOffset = RailConfig.GetDefaultStationDockOffset(),
          OnApplyDockOffset = nextOffset =>
          {
            SyncDockOffsetInputs(nextOffset, ref _stationDockOffsetXInput, ref _stationDockOffsetYInput,
              ref _stationDockOffsetZInput);
            ApplyStationDockOffset(controller, station.StationId, nextOffset);
            if (stationComp != null) stationComp.ApplyDockOffset(nextOffset, persistToZdo: true);
          },
          OnApplyDockYaw = nextYaw =>
          {
            ApplyStationDockYawOffset(controller, station.StationId, nextYaw);
            if (stationComp != null) stationComp.ApplyDockYawOffset(nextYaw, persistToZdo: true);
          },
          OnToggleKeepOutBox = nextEnabled =>
          {
            if (stationComp != null) stationComp.ApplyKeepOutBoxEnabled(nextEnabled, persistToZdo: true);
          },
          OnApplyKeepOutBoxOffset = nextOffset =>
          {
            if (stationComp != null) stationComp.ApplyKeepOutBoxOffset(nextOffset, persistToZdo: true);
          },
          OnApplyKeepOutBoxSize = nextSize =>
          {
            if (stationComp != null) stationComp.ApplyKeepOutBoxSize(nextSize, persistToZdo: true);
          },
          OnApplyKeepOutBoxYaw = nextYaw =>
          {
            if (stationComp != null) stationComp.ApplyKeepOutBoxYawOffset(nextYaw, persistToZdo: true);
          },
          OnApplyEntryExitOffset = nextEntryExit =>
          {
            if (stationComp != null) stationComp.ApplyEntryExitOffset(nextEntryExit, persistToZdo: true);
          },
          OnApplyExitYaw = nextExitYaw =>
          {
            if (stationComp != null) stationComp.ApplyExitYawOffset(nextExitYaw, persistToZdo: true);
          },
          OnToggleAutoDock = nextAutoDock =>
          {
            if (stationComp != null) stationComp.ApplyAutoDockEnabled(nextAutoDock, persistToZdo: true);
          },
          OnApplyAutoDockRadius = nextRadius =>
          {
            if (stationComp != null) stationComp.ApplyAutoDockRadius(nextRadius, persistToZdo: true);
          },
          OnApplySafeDockRadius = nextSafeRadius =>
          {
            if (stationComp != null) stationComp.ApplySafeDockRadius(nextSafeRadius, persistToZdo: true);
          },
          OnApplyMaxDockDistance = nextMaxDist =>
          {
            if (stationComp != null) stationComp.ApplyMaxDockDistance(nextMaxDist, persistToZdo: true);
          },
          OnToggleVisualize = nextVis =>
          {
            if (stationComp != null) stationComp.SetVisualizeDockPoints(nextVis);
          },
          OnSaved = SetSaved,
          OnError = SetError,
          OnRequestRebuild = () => _needsRebuild = true
        });

      if (stationComp != null)
      {
        CreateLabel(
          _contentRoot,
          ResolveText(ModTranslations.DockUI_ChannelsLabel, "Docking Channels:"),
          14,
          TextAnchor.MiddleLeft,
          GUIManager.Instance.ValheimOrange);
        var dockChannelsInputValue = stationComp.DockChannels;
        var dockChannelsRow = CreateRow(_contentRoot);
        var dockChannelsField = CreateInputField(
          dockChannelsRow,
          dockChannelsInputValue,
          ResolveText(ModTranslations.DockUI_ChannelsPlaceholder, "default (comma-separated)"),
          val => dockChannelsInputValue = val ?? string.Empty);
        RegisterFocusable(dockChannelsField);
        RegisterFocusable(CreateButton(
          dockChannelsRow,
          ResolveText(ModTranslations.StationUI_ApplyButton, "Apply"),
          () =>
          {
            stationComp.ApplyDockChannels(dockChannelsInputValue, persistToZdo: true);
            SetSaved($"dockChannels={stationComp.DockChannels}");
            _needsRebuild = true;
          },
          90f));
        RegisterFocusable(CreateButton(
          dockChannelsRow,
          ResolveText(ModTranslations.RailUI_ResetButton, "Reset"),
          () =>
          {
            stationComp.ApplyDockChannels(StationDockConstants.DefaultDockChannel, persistToZdo: true);
            SetSaved($"dockChannels={stationComp.DockChannels}");
            _needsRebuild = true;
          },
          90f));
      }

      var platformReqs = Prefabs.Registry.VehiclePrefabs.GetRailVehicleRequirements();
      var costSummary = FormatRequirementsSummary(platformReqs);
      RegisterFocusable(CreateButton(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_CreateRailVehicleFormat, "Create Rail Vehicle ({0})"),
          costSummary), () =>
      {
        if (!Prefabs.Registry.VehiclePrefabs.IsRailPieceEnabled())
        {
          SetError(ResolveText(RailTranslations.RailUI_ErrorRecipeDisabled,
            "Rail Platform recipe is disabled by server config."));
          return;
        }

        var player = Player.m_localPlayer;
        if (player == null)
        {
          SetError(ResolveText(RailTranslations.RailUI_ErrorNoLocalPlayer, "No local player found."));
          return;
        }

        VehicleStationComponent? targetStationComp = null;
        var stations = FindObjectsByType<VehicleStationComponent>(FindObjectsSortMode.None);
        for (var i = 0; i < stations.Length; i++)
          if (string.Equals(stations[i].StationId, station.StationId, StringComparison.Ordinal))
          {
            targetStationComp = stations[i];
            break;
          }

        if (targetStationComp == null)
        {
          SetError(ResolveText(RailTranslations.RailUI_ErrorStationNotLoadedNearby, "Station is not loaded nearby."));
          return;
        }

        if (!TryConsumeRequirements(player, platformReqs, out var missingSummary))
        {
          SetError(string.Format(
            ResolveText(RailTranslations.RailUI_ErrorMissingResourcesFormat, "Missing resources: {0}"),
            missingSummary));
          return;
        }

        var spawned = targetStationComp.SpawnRailPlatformAtDock();
        if (spawned == null)
        {
          if (!player.NoCostCheat()) SpawnRefundDropsAtPlayer(player, platformReqs);
          SetError(ResolveText(RailTranslations.RailUI_ErrorFailedToSpawnVehicle,
            "Failed to spawn Rail Vehicle at dock."));
          return;
        }

        SetSaved($"spawned=RailPlatform, station={station.Name}");
      }));
      return;
    }

    if (_activeStationTab == StationTab.Vehicles)
    {
      if (!string.IsNullOrEmpty(_stationSendPanelCarId))
      {
        BuildStationSendDestinationPanel(controller, station);
        return;
      }
      BuildStationVehiclesTable(controller, station);
      return;
    }

    // StationTab.Routes — Connection Editor overlay OR clean Table Row view
    if (!string.IsNullOrEmpty(_editingTargetStationId))
    {
      BuildStationConnectionEditor(controller, station);
      return;
    }

    var routesHeaderRow = CreateRow(_contentRoot);
    CreateLabel(routesHeaderRow, ResolveText(RailTranslations.RailUI_ConnectedRoutesHeader, "Connected Routes:"), 15,
      TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
    var stationRoutes = controller.Simulation.BuildStationRoutesTable(station.StationId);
    RegisterFocusable(CreateButton(routesHeaderRow,
      ResolveText(RailTranslations.RailUI_PickStationOnMapButton, "Pick Station on Map"),
      () => { LaunchInteractiveStationMapPicker(controller, station, stationRoutes); }, 170f));
    var connectedTargetIds = new HashSet<string>(StringComparer.Ordinal);
    for (var i = 0; i < stationRoutes.Count; i++)
      connectedTargetIds.Add(stationRoutes[i].OtherStationId);

    if (stationRoutes.Count == 0)
    {
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_NoConnectedRoutes, "  (No routes connected to this station yet)"), 14);
    }
    else
    {
      VehicleGuiListComponent.CreateListControls(
        _contentRoot,
        _connectedRoutesListState,
        ResolveText(RailTranslations.RailUI_SortDistance, "Sort: Distance"),
        ResolveText(RailTranslations.RailUI_SearchRoutesPlaceholder, "Search route ID, station, or direction..."),
        () => _needsRebuild = true);

      var filteredRoutes = StationRoutesListCore.FilterAndSortConnectedRoutes(
        stationRoutes,
        _connectedRoutesListState.SearchQuery,
        _connectedRoutesListState.SortAscending);

      if (filteredRoutes.Count == 0)
      {
        CreateLabel(_contentRoot,
          ResolveText(RailTranslations.RailUI_NoMatchingConnectedRoutes,
            "  (No connected routes match the current search)"), 14);
      }
      else
      {
        for (var i = 0; i < filteredRoutes.Count; i++)
        {
          var route = filteredRoutes[i];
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
          RegisterFocusable(CreateButton(row,
            ResolveText(RailTranslations.RailUI_EditConnectionButton, "Edit Connection"),
            () => { OpenConnectionEditor(controller, station, otherStIdCopy, lineIdCopy); }, 130f));
          RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_RemoveButton, "Remove"), () =>
          {
            RailSystemRPC.RequestRemoveLine(lineIdCopy);
            if (isRemoteCopy && poleCountCopy > 0 && Player.m_localPlayer != null && !Player.m_localPlayer.NoCostCheat())
            {
              var refundReqs =
                BuildRemotePoleRequirements(PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailRelaySpire),
                  poleCountCopy);
              SpawnRefundDropsAtPlayer(Player.m_localPlayer, refundReqs);
              SetStatus(string.Format(
                ResolveText(RailTranslations.RailUI_StatusRemovedRemoteRouteFormat,
                  "Removed remote route '{0}' and refunded materials."), lineIdCopy));
            }
            else
            {
              SetStatus(string.Format(
                ResolveText(RailTranslations.RailUI_StatusRemovedRouteFormat, "Removed route '{0}'."), lineIdCopy));
            }

            _needsRebuild = true;
          }, 80f));
        }
      }
    }

    CreateLabel(_contentRoot,
      ResolveText(RailTranslations.RailUI_AvailableStationsHeader, "Available Stations to Connect:"), 15,
      TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange);
    var availableStations = new List<AvailableStationRouteListItem>();
    foreach (var candidate in graph.Stations.Values)
    {
      if (candidate == null ||
          string.Equals(candidate.StationId, station.StationId, StringComparison.Ordinal)) continue;
      if (connectedTargetIds.Contains(candidate.StationId)) continue;

      var dist = Vector3.Distance(station.Position, candidate.Position);
      availableStations.Add(new AvailableStationRouteListItem(candidate.StationId, candidate.Name, dist));
    }

    if (availableStations.Count == 0)
    {
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_NoUnconnectedStations, "  (No unconnected stations available)"), 14);
    }
    else
    {
      VehicleGuiListComponent.CreateListControls(
        _contentRoot,
        _availableStationsListState,
        ResolveText(RailTranslations.RailUI_SortDistance, "Sort: Distance"),
        ResolveText(RailTranslations.RailUI_SearchStationsPlaceholder, "Search station name or ID..."),
        () => _needsRebuild = true);

      var filteredStations = StationRoutesListCore.FilterAndSortAvailableStations(
        availableStations,
        _availableStationsListState.SearchQuery,
        _availableStationsListState.SortAscending);

      if (filteredStations.Count == 0)
      {
        CreateLabel(_contentRoot,
          ResolveText(RailTranslations.RailUI_NoMatchingAvailableStations,
            "  (No available stations match the current search)"), 14);
      }
      else
      {
        for (var i = 0; i < filteredStations.Count; i++)
        {
          var targetStation = filteredStations[i];
          var row = CreateRow(_contentRoot);
          CreateLabel(row,
            string.Format(ResolveText(RailTranslations.RailUI_StationDistanceAwayFormat, "{0} ({1}m away)"),
              targetStation.StationName, targetStation.Distance.ToString("F0")), 14,
            TextAnchor.MiddleLeft, Color.white);
          var targetIdCopy = targetStation.StationId;
          RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_ConnectButton, "Connect"),
            () => { OpenConnectionEditor(controller, station, targetIdCopy, string.Empty); }, 110f));
        }
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private RailInteractiveMapOverlay GetOrCreateMapOverlay()
  {
    var overlay = GetComponent<RailInteractiveMapOverlay>();
    if (overlay == null) overlay = gameObject.AddComponent<RailInteractiveMapOverlay>();
    var stationPanelSize = _panelRoot != null
      ? ((RectTransform)_panelRoot.transform).sizeDelta
      : RailInteractiveMapOverlay.DefaultPanelSize;
    overlay.SyncInitialPanelSize(stationPanelSize);
    return overlay;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void SuspendPanelForMap()
  {
    if (!_isOpen) return;
    _isOpen = false;
    if (_panelRoot != null) _panelRoot.SetActive(false);
    if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    GUIManager.BlockInput(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void OpenInteractiveMapViewForStation(VehicleStationData station)
  {
    var overlay = GetOrCreateMapOverlay();
    var stationIdCopy = station.StationId;
    SuspendPanelForMap();
    var started = overlay.Open(
      RailInteractiveMapMode.ViewOnly,
      stationIdCopy,
      station.Position,
      onClosed: () =>
      {
        _activeStationId = stationIdCopy;
        _mode = PanelMode.Station;
        _activeStationTab = StationTab.Map;
        ShowPanel();
      });

    if (!started)
    {
      _activeStationId = stationIdCopy;
      _mode = PanelMode.Station;
      _activeStationTab = StationTab.Map;
      SetStatus(ResolveText(RailTranslations.RailUI_StatusMapTextureUnavailable,
        "Map texture unavailable. Open the world map once first."));
      ShowPanel();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void LaunchInteractiveStationMapPicker(
    RailNetworkController controller,
    VehicleStationData station,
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
          SetStatus(string.Format(
            ResolveText(RailTranslations.RailUI_StatusSelectedFromMapFormat, "Selected '{0}' from map."), pickedName));
        }
      },
      onClosed: () =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Routes;
        _mode = PanelMode.Station;
        ShowPanel();
        SetStatus(ResolveText(RailTranslations.RailUI_StatusMapSelectionCancelled,
          "Map station selection cancelled."));
      });

    if (!started)
    {
      ShowPanel();
      SetStatus(ResolveText(RailTranslations.RailUI_StatusWorldMapTextureUnavailable,
        "Error: World map texture is not available yet."));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void LaunchMapViewFromEditor(VehicleStationData station, Vector3 centerPoint)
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
      SetStatus(ResolveText(RailTranslations.RailUI_StatusWorldMapTextureUnavailable,
        "Error: World map texture is not available yet."));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void OpenConnectionEditor(RailNetworkController controller, VehicleStationData station, string targetStationId,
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void PopulateEditorPolesForRailId(RailNetworkController controller, string railId, Vector3 startPosition)
  {
    _editingPoleIds.Clear();
    var matching = new List<RailPylonTowerData>();
    foreach (var pole in controller.Simulation.PylonTowers.Values)
    {
      if (pole == null) continue;
      if (string.Equals(pole.AssignedLineId, railId, StringComparison.Ordinal)) matching.Add(pole);
    }

    var ordered = RailNetworkSimulationCore.OrderPolesByNearestChain(startPosition, matching);
    for (var i = 0; i < ordered.Count; i++) _editingPoleIds.Add(ordered[i].PoleId);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildStationConnectionEditor(RailNetworkController controller, VehicleStationData station)
  {
    if (_contentRoot == null) return;
    var graph = controller.Simulation.Graph;

    // Guard against target station or edited line being removed mid-edit
    if (!graph.TryGetStation(_editingTargetStationId, out var targetStation) || targetStation == null)
    {
      _editingTargetStationId = string.Empty;
      _editingLineId = string.Empty;
      _editingPoleIds.Clear();
      SetStatus(ResolveText(RailTranslations.RailUI_StatusConnectionPointRemovedRefreshed,
        "Connection point was removed — UI refreshed."));
      _needsRebuild = true;
      return;
    }

    if (!string.IsNullOrEmpty(_editingLineId) && !graph.TryGetLine(_editingLineId, out _))
    {
      _editingLineId = string.Empty;
      SetStatus(ResolveText(RailTranslations.RailUI_StatusExistingConnectionRemoved,
        "Existing connection was removed — switched to new connection."));
    }

    // Auto-prune any dead/removed pylon towers from the editor list
    var removedAnyPole = false;
    for (var i = _editingPoleIds.Count - 1; i >= 0; i--)
      if (!controller.Simulation.PylonTowers.ContainsKey(_editingPoleIds[i]))
      {
        _editingPoleIds.RemoveAt(i);
        removedAnyPole = true;
      }

    if (removedAnyPole)
      SetStatus(ResolveText(RailTranslations.RailUI_StatusPylonRemovedUpdatedList,
        "A pylon tower was removed — updated pole list."));

    var hdrRow = CreateRow(_contentRoot);
    var dist = Vector3.Distance(station.Position, targetStation.Position);
    CreateLabel(hdrRow,
      string.Format(
        ResolveText(RailTranslations.RailUI_ConnectionEditorHeaderFormat, "Connection Editor: {0} <-> {1} ({2}m)"),
        station.Name, targetStation.Name, dist.ToString("F0")), 15,
      TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, true);
    RegisterFocusable(CreateButton(hdrRow, ResolveText(RailTranslations.RailUI_ViewOnMapButton, "View on Map"), () =>
    {
      var midPoint = (station.Position + targetStation.Position) * 0.5f;
      LaunchMapViewFromEditor(station, midPoint);
    }, 115f));
    RegisterFocusable(CreateButton(hdrRow, ResolveText(RailTranslations.RailUI_BackToRoutesButton, "Back to Routes"), () =>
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
      railIdOptionLabels.Add(string.Format(
        ResolveText(RailTranslations.RailUI_CurrentSuffixFormat, "{0} (Current)"), _editingLineId));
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
      railIdOptionLabels.Add(string.Format(
        ResolveText(RailTranslations.RailUI_NewAutoIdFormat, "New Auto ID ({0})"), autoNewRailId));
    }

    var matchedRailIdx = railIdOptionValues.FindIndex(id => string.Equals(id, _customRailIdInput, StringComparison.Ordinal));
    var selectedRailIdx = matchedRailIdx >= 0
      ? matchedRailIdx
      : railIdOptionValues.IndexOf(autoNewRailId);
    if (selectedRailIdx < 0) selectedRailIdx = 0;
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
    var fromPos = _stationDirectionChoice == StationDirectionChoice.Inbound
      ? targetStation.GetDockWorldPosition()
      : station.GetDockWorldPosition();
    var toPos = _stationDirectionChoice == StationDirectionChoice.Inbound
      ? station.GetDockWorldPosition()
      : targetStation.GetDockWorldPosition();

    var bindIdRow = CreateRow(_contentRoot);
    var bindIdLbl = CreateLabel(bindIdRow, ResolveText(RailTranslations.RailUI_RailIdLabel, "Rail ID:"), 14);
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
    var dirOptions = new List<string>
    {
      ResolveText(RailTranslations.RailUI_DirectionBiDirectional, "Bi-Directional (<->)"),
      ResolveText(RailTranslations.RailUI_DirectionOutbound, "Outbound Only (->)"),
      ResolveText(RailTranslations.RailUI_DirectionInbound, "Inbound Only (<-)")
    };
    var dirRow = CreateRow(_contentRoot);
    var dirLbl = CreateLabel(dirRow, ResolveText(RailTranslations.RailUI_DirectionLabel, "Direction:"), 14);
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
        ? targetStation.GetDockWorldPosition()
        : station.GetDockWorldPosition();
      PopulateEditorPolesForRailId(controller, _customRailIdInput, newFromPos);
      _needsRebuild = true;
    }));

    // Ordered Pylon Towers section (with Prev / Next distances including start/end stations)
    CreateLabel(_contentRoot,
      string.Format(
        ResolveText(RailTranslations.RailUI_ConnectionPoleOrderFormat, "Connection Pole Order ({0} assigned to '{1}'):"),
        _editingPoleIds.Count, resolvedRailId), 14,
      TextAnchor.MiddleLeft, Color.cyan);
    for (var i = 0; i < _editingPoleIds.Count; i++)
    {
      var idx = i;
      var poleId = _editingPoleIds[idx];
      if (!controller.Simulation.PylonTowers.TryGetValue(poleId, out var poleData) || poleData == null) continue;

      var prevPos = fromPos;
      var prevLabel = fromName;
      if (idx > 0 && controller.Simulation.PylonTowers.TryGetValue(_editingPoleIds[idx - 1], out var prevPole) &&
          prevPole != null)
      {
        prevPos = prevPole.Position;
        prevLabel = $"P{idx}";
      }

      var nextPos = toPos;
      var nextLabel = toName;
      if (idx < _editingPoleIds.Count - 1 &&
          controller.Simulation.PylonTowers.TryGetValue(_editingPoleIds[idx + 1], out var nextPole) && nextPole != null)
      {
        nextPos = nextPole.Position;
        nextLabel = $"P{idx + 2}";
      }

      var prevDist = Vector3.Distance(prevPos, poleData.Position);
      var nextDist = Vector3.Distance(poleData.Position, nextPos);

      var pRow = CreateRow(_contentRoot);
      CreateLabel(pRow,
        RailUIPanelLogic.FormatPoleOrderRowLabel(idx + 1, poleId, prevLabel, prevDist, nextLabel, nextDist), 13);
      RegisterFocusable(CreateButton(pRow, ResolveText(RailTranslations.RailUI_UpButton, "Up"), () =>
      {
        if (idx <= 0) return;
        (_editingPoleIds[idx - 1], _editingPoleIds[idx]) = (_editingPoleIds[idx], _editingPoleIds[idx - 1]);
        _needsRebuild = true;
      }, 48f));
      RegisterFocusable(CreateButton(pRow, ResolveText(RailTranslations.RailUI_DownButton, "Down"), () =>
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

    var poleUnitReqs = PrefabRecipeConfig.GetRequirements(RailPrefabNames.RailRelaySpire);
    var waterLevel = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;
    var autoPoles = RailSplineEvaluator.GenerateAutoPylonTowers(
      fromPos,
      toPos,
      graph.MinPylonTowersPerLine,
      graph.MaxPoleSpacing,
      SampleRouteGroundHeight,
      waterLevel);
    var totalAutoReqs = BuildRemotePoleRequirements(poleUnitReqs, autoPoles.Count);
    var autoCostText = FormatRequirementsSummary(totalAutoReqs);

    var requireNetworkEitr = RailConfig.RequireEitrForRemotePylonTowers?.Value ?? true;
    var eitrCostPerPole = RailConfig.RemotePylonTowerEitrCost?.Value ?? 5;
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
    var buildModeLbl = CreateLabel(buildModeRow, ResolveText(RailTranslations.RailUI_BuildModeLabel, "Build Mode:"), 14);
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
        ? ResolveText(RailTranslations.RailUI_NotConnectedToPowerNetwork, "Not connected to an Eitr Power Network")
        : string.Format(
          ResolveText(RailTranslations.RailUI_NetworkEitrRequiredFormat, "Network Eitr: {0} / {1} required"),
          availableNetworkEitr.ToString("F0"), requiredNetworkEitr.ToString("F0"));
      CreateLabel(
        _contentRoot,
        string.Format(
          ResolveText(RailTranslations.RailUI_AutoBuildNoticeFormat,
            "Auto-Build replaces manual pole placement for this connection. ({0})"), eitrStatus),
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
    var saveBtnLabel = isAutoMode
      ? ResolveText(RailTranslations.RailUI_AutoBuildSaveButton, "Auto-Build & Save")
      : ResolveText(RailTranslations.RailUI_SaveConnectionButton, "Save Connection");
    var saveBtn = CreateButton(actionRow, saveBtnLabel, () =>
    {
      // Re-validate stations at save time against mid-edit removal
      if (!controller.Simulation.Graph.TryGetStation(station.StationId, out _) ||
          !controller.Simulation.Graph.TryGetStation(targetIdCopy, out _))
      {
        _editingTargetStationId = string.Empty;
        _editingLineId = string.Empty;
        SetError(ResolveText(RailTranslations.RailUI_ErrorConnectionPointRemoved, "Connection point was removed."));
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
          SetError(ResolveText(RailTranslations.RailUI_ErrorNoLocalPlayer, "No local player found."));
          return;
        }

        if (!TryConsumeRequirements(player, totalAutoReqs, out var missingSummary))
        {
          SetError(string.Format(
            ResolveText(RailTranslations.RailUI_ErrorMissingResourcesForPolesFormat,
              "Missing resources for {0} poles: {1}"), autoPoles.Count, missingSummary));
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
        if (!controller.Simulation.PylonTowers.TryGetValue(_editingPoleIds[i], out var p) || p == null)
        {
          SetStatus(ResolveText(RailTranslations.RailUI_StatusConnectionPointRemovedRefreshed,
            "Connection point was removed — UI refreshed."));
          RebuildContent(false);
          return;
        }

        orderedPositions.Add(p.Position);
      }

      if (orderedPositions.Count >= graph.MinPylonTowersPerLine)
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

  internal void SetActiveStationTab(StationTab tab)
  {
    _activeStationTab = tab;
    _lastSelectedStationTab = tab;
  }

  internal void SwitchStationTab(StationTab tab)
  {
    SetActiveStationTab(tab);
    _stationSendPanelCarId = string.Empty;
    _stationSendDestinationId = string.Empty;
    ResetScheduleSubEditors();
    RebuildContent(true);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildStationSchedulesTab(RailNetworkController controller, VehicleStationData station)
  {
    if (_contentRoot == null) return;

    // If editing a specific vehicle's schedule, show the Schedule Editor sub-view with Back button
    if (!string.IsNullOrEmpty(_selectedScheduleCarId))
    {
      if (!controller.Simulation.TryGetCar(_selectedScheduleCarId, out var editCar) || editCar == null)
      {
        _selectedScheduleCarId = string.Empty;
        ResetScheduleSubEditors();
        SetStatus(ResolveText(RailTranslations.RailUI_StatusScheduledVehicleRemoved,
          "Scheduled vehicle was removed — UI refreshed."));
        _needsRebuild = true;
        return;
      }

      var hdrRow = CreateRow(_contentRoot);
      CreateLabel(hdrRow,
        string.Format(ResolveText(RailTranslations.RailUI_EditingScheduleHeaderFormat, "Editing Schedule: {0}"),
          editCar.Name), 16, TextAnchor.MiddleLeft,
        GUIManager.Instance.ValheimOrange, true);
      RegisterFocusable(CreateButton(hdrRow,
        ResolveText(RailTranslations.RailUI_BackToSchedulesButton, "Back to Schedules"), () =>
      {
        _selectedScheduleCarId = string.Empty;
        ResetScheduleSubEditors();
        RebuildContent(true);
      }, 150f));

      BuildCarScheduleEditor(controller, editCar, station);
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

    var controls = CreateRow(_contentRoot);
    Transform? listRoot = null;
    void RenderScheduleLists()
    {
      if (listRoot == null) return;
      ClearChildren(listRoot);
      CreateLabel(listRoot,
        string.Format(
          ResolveText(RailTranslations.RailUI_ConnectedVehicleSchedulesFormat, "Connected Vehicle Schedules ({0}):"),
          connectedCars.Count), 15, TextAnchor.MiddleLeft,
        GUIManager.Instance.ValheimOrange, true);
      if (connectedCars.Count == 0)
        CreateLabel(listRoot,
          ResolveText(RailTranslations.RailUI_NoConnectedScheduleVehicles,
            "  (No vehicles currently on connected lines from this station)"), 14);
      else
        BuildScheduleVehicleTableRows(controller, connectedCars, listRoot);

      if (!_scheduleTableNetworkOnly && otherCars.Count > 0)
      {
        CreateLabel(listRoot,
          string.Format(
            ResolveText(RailTranslations.RailUI_OtherRegisteredVehiclesFormat, "Other Registered Rail Vehicles ({0}):"),
            otherCars.Count), 15, TextAnchor.MiddleLeft,
          GUIManager.Instance.ValheimOrange, true);
        BuildScheduleVehicleTableRows(controller, otherCars, listRoot);
      }
    }

    var search = CreateInputField(controls, _scheduleTableSearch,
      ResolveText(RailTranslations.RailUI_SearchSchedulesPlaceholder, "Search schedules..."), val =>
    {
      _scheduleTableSearch = val ?? string.Empty;
      RenderScheduleLists();
      RefreshLayoutImmediate();
    });
    RegisterFocusable(search);
    RegisterFocusable(CreateButton(controls,
      string.Format(ResolveText(RailTranslations.RailUI_SortOrderFormat, "Sort: {0} {1}"), _scheduleTableSort,
        _scheduleTableAscending ? "▲" : "▼"), () =>
    {
      _scheduleTableSort = _scheduleTableSort == RailStationTableSort.Name
        ? RailStationTableSort.Status
        : RailStationTableSort.Name;
      _scheduleTableAscending = !_scheduleTableAscending;
      _needsRebuild = true;
    }, 180f));
    RegisterFocusable(CreateButton(controls,
      _scheduleTableNetworkOnly
        ? ResolveText(RailTranslations.RailUI_NetworkCurrent, "Network: Current")
        : ResolveText(RailTranslations.RailUI_NetworkAll, "Network: All"), () =>
    {
      _scheduleTableNetworkOnly = !_scheduleTableNetworkOnly;
      _needsRebuild = true;
    }, 150f));

    listRoot = CreateVerticalContainer(_contentRoot, "ScheduleTableResults");
    RenderScheduleLists();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildScheduleVehicleTableRows(RailNetworkController controller, IReadOnlyList<RailCarState> cars,
    Transform parent)
  {
    if (parent == null) return;
    var scheduleRows = RailStationTableCore.FilterAndSort(
      cars,
      _scheduleTableSearch,
      car => car.Name,
      _ => null,
      car =>
      {
        var schedule = car.Schedule ?? new RailPlatformSchedule();
        if (schedule.Stops.Count == 0) return "No Schedule";
        return schedule.Enabled && !schedule.ManualOverridePaused ? "Active" : "Paused";
      },
      _scheduleTableSort,
      _scheduleTableAscending);
    var hdr = CreateRow(parent);
    CreateLabel(hdr,
      ResolveText(RailTranslations.RailUI_ScheduleTableHeader, "Vehicle  |  Mode / Stops  |  Status"), 13,
      TextAnchor.MiddleLeft, new Color(0.8f, 0.8f, 0.85f, 1f),
      true);

    for (var i = 0; i < scheduleRows.Count; i++)
    {
      var car = scheduleRows[i];
      var sched = car.Schedule ?? new RailPlatformSchedule();
      var hasSchedule = sched.Stops.Count > 0;
      var isRunning = sched.Enabled && !sched.ManualOverridePaused;
      var statusText = !hasSchedule
        ? ResolveText(RailTranslations.RailUI_StatusNoSchedule, "No Schedule")
        : isRunning
          ? string.Format(ResolveText(RailTranslations.RailUI_StatusActiveFormat, "Active ({0})"),
            sched.LastStatusReason)
          : sched.ManualOverridePaused
            ? ResolveText(RailTranslations.RailUI_StatusPausedManual, "Paused (Manual)")
            : ResolveText(RailTranslations.RailUI_StatusDisabled, "Disabled");
      var modeText = hasSchedule
        ? string.Format(ResolveText(RailTranslations.RailUI_ScheduleModeStopsFormat, "{0} ({1} stops)"), sched.Mode,
          sched.Stops.Count)
        : "—";
      var rowColor = isRunning ? new Color(0.55f, 1f, 0.65f, 1f) :
        hasSchedule ? Color.white : new Color(0.75f, 0.75f, 0.8f, 1f);

      var row = CreateRow(parent);
      CreateLabel(row, $"{car.Name}  |  {modeText}  |  {statusText}", 13, TextAnchor.MiddleLeft, rowColor);

      var carIdCopy = car.CarId;
      var carNameCopy = car.Name;
      RegisterFocusable(CreateButton(row,
        hasSchedule
          ? ResolveText(RailTranslations.RailUI_EditButton, "Edit")
          : ResolveText(RailTranslations.RailUI_AddScheduleButton, "Add Schedule"), () =>
      {
        _selectedScheduleCarId = carIdCopy;
        ResetScheduleSubEditors();
        RebuildContent(true);
      }, hasSchedule ? 64f : 112f));

      if (hasSchedule)
      {
        RegisterFocusable(CreateButton(row,
          isRunning
            ? ResolveText(RailTranslations.RailUI_PauseButton, "Pause")
            : ResolveText(RailTranslations.RailUI_EnableButton, "Enable"), () =>
        {
          ApplyCarScheduleEnabled(controller, carIdCopy, !isRunning);
          SetStatus(!isRunning
            ? string.Format(ResolveText(RailTranslations.RailUI_StatusEnabledScheduleFormat, "Enabled schedule for {0}."),
              carNameCopy)
            : string.Format(ResolveText(RailTranslations.RailUI_StatusPausedScheduleFormat, "Paused schedule for {0}."),
              carNameCopy));
        }, 72f));

        RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_DeleteButton, "Delete"), () =>
        {
          ApplyCarSchedule(controller, carIdCopy, new RailPlatformSchedule());
          SetStatus(string.Format(
            ResolveText(RailTranslations.RailUI_StatusDeletedScheduleFormat, "Deleted schedule for {0}."), carNameCopy));
        }, 72f));
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildPoleContent(RailNetworkController controller)
  {
    if (_contentRoot == null) return;
    if (!controller.Simulation.PylonTowers.TryGetValue(_activePoleId, out var pole))
    {
      // Self-heal: if the pole wasn't registered yet, find the nearby placed pole and register it now.
      for (var i = 0; i < RailPylonTowerComponent.ActivePoles.Count; i++)
      {
        var active = RailPylonTowerComponent.ActivePoles[i];
        if (active == null) continue;
        active.EnsureRegistered();
      }

      if (!controller.Simulation.PylonTowers.TryGetValue(_activePoleId, out pole))
      {
        CreateLabel(_contentRoot,
          ResolveText(RailTranslations.RailUI_PoleNotRegistered,
            "Pylon Tower not registered yet. Try closing and pressing E again."), 16);
        return;
      }
    }

    if (_tabBarRoot != null && _tabBarRoot.childCount == 0)
    {
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(RailTranslations.RailUI_TabAssignRailId, "Assign Rail ID"), _activePoleTab == PoleTab.AssignRailId, () =>
      {
        _activePoleTab = PoleTab.AssignRailId;
        RebuildContent(true);
      }));
      RegisterFocusable(CreateTabButton(_tabBarRoot,
        ResolveText(RailTranslations.RailUI_TabPoleInfo, "Pole Info"), _activePoleTab == PoleTab.Info, () =>
      {
        _activePoleTab = PoleTab.Info;
        RebuildContent(true);
      }));
    }

    if (_activePoleTab == PoleTab.Info)
    {
      CreateLabel(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_PoleIdFormat, "Pylon Tower: {0}"), pole.PoleId), 16,
        TextAnchor.MiddleLeft, Color.white);
      CreateLabel(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_PolePositionFormat, "Position: ({0}, {1}, {2})"),
          pole.Position.x.ToString("F0"), pole.Position.y.ToString("F0"), pole.Position.z.ToString("F0")), 15,
        TextAnchor.MiddleLeft, Color.cyan);
      CreateLabel(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_CurrentRailIdFormat, "Current Rail ID: {0}"),
          controller.Simulation.GetLineDisplayName(pole.AssignedLineId)), 15,
        TextAnchor.MiddleLeft, Color.white);
      CreateLabel(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_PoleNetworkFormat, "Network: {0}"), pole.RailNetworkId), 15,
        TextAnchor.MiddleLeft, Color.white);
      return;
    }

    CreateLabel(_contentRoot,
      string.Format(ResolveText(RailTranslations.RailUI_AssignedRailIdFormat, "Assigned Rail ID: {0}"),
        controller.Simulation.GetLineDisplayName(pole.AssignedLineId)), 15,
      TextAnchor.MiddleLeft, Color.cyan);
    BuildRailIdTableWidget(controller, pole.Position, pole.PoleId, pole.AssignedLineId);
  }

  /// <summary>
  /// Shared Rail ID Table widget rendered on both Rail Stations and Rail Pylon Towers (Extenders).
  /// Shows nearby Rail IDs with Connected / In-Use status, greyed-out out-of-range entries
  /// when "Show All Rail IDs" is toggled, and allows creating/binding Rail IDs.
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildRailIdTableWidget(
    RailNetworkController controller,
    Vector3 referencePosition,
    string? activePoleId,
    string currentRailId)
  {
    if (_contentRoot == null) return;
    var isPole = !string.IsNullOrEmpty(activePoleId);

    CreateLabel(_contentRoot,
      string.Format(ResolveText(RailTranslations.RailUI_RailIdTableHeaderFormat, "Rail ID Table (max {0}m range):"),
        controller.Simulation.Graph.MaxPoleSpacing.ToString("F0")), 16,
      TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);

    var showAllToggle = CreateToggle(_contentRoot,
      ResolveText(RailTranslations.RailUI_ShowAllRailIdsToggle, "Show All Rail IDs (Include Out of Range)"),
      _showAllRailIds, val =>
    {
      _showAllRailIds = val;
      _needsRebuild = true;
    });
    RegisterFocusable(showAllToggle);

    if (isPole && !string.IsNullOrEmpty(currentRailId))
      RegisterFocusable(CreateButton(_contentRoot,
        ResolveText(RailTranslations.RailUI_UnassignPoleButton, "Unassign Pole (Clear Rail ID)"), () =>
      {
        _customRailIdInput = string.Empty;
        ApplyPoleRailId(controller, activePoleId!, string.Empty);
      }));

    var table = controller.Simulation.BuildRailIdTable(referencePosition, _showAllRailIds, activePoleId);
    if (table.Count == 0)
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_NoNearbyRailIds,
          "  (No nearby Rail IDs — create one below or check Show All)"), 14,
        TextAnchor.MiddleLeft, new Color(0.75f, 0.75f, 0.75f, 1f));
    else
      for (var i = 0; i < table.Count; i++)
      {
        var entry = table[i];
        var statusTag = entry.IsConnected
          ? entry.ActiveVehicleCount > 0
            ? string.Format(ResolveText(RailTranslations.RailUI_TagConnectedInUseFormat, "[Connected | In Use: {0}]"),
              entry.ActiveVehicleCount)
            : ResolveText(RailTranslations.RailUI_TagConnected, "[Connected]")
          : ResolveText(RailTranslations.RailUI_TagUnconnected, "[Unconnected]");
        var distTag = entry.PoleCount > 0 || entry.IsConnected
          ? $"{entry.NearestAnchorDistance:F0}m"
          : ResolveText(RailTranslations.RailUI_TagNew, "New");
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
            RegisterFocusable(CreateButton(row,
              isCurrent
                ? ResolveText(RailTranslations.RailUI_ActiveButton, "Active")
                : ResolveText(RailTranslations.RailUI_BindButton, "Bind"), () =>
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
            string.Format(
              ResolveText(RailTranslations.RailUI_RailIdOutOfRangeFormat, "  {0} {1} — Out of range ({2}m / max {3}m)"),
              entry.DisplayName, statusTag, entry.NearestAnchorDistance.ToString("F0"),
              controller.Simulation.Graph.MaxPoleSpacing.ToString("F0")),
            13,
            TextAnchor.MiddleLeft,
            new Color(0.55f, 0.55f, 0.55f, 0.9f));
        }
      }

    if (isPole)
    {
      CreateLabel(_contentRoot, ResolveText(RailTranslations.RailUI_CreateNewRailIdHeader, "Create New Rail ID:"), 16,
        TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
      var customRow = CreateRow(_contentRoot);
      var customInput = CreateInputField(customRow, _customRailIdInput,
        ResolveText(RailTranslations.RailUI_RailIdPlaceholder, "e.g. OceanExpress"),
        val => _customRailIdInput = val);
      RegisterFocusable(customInput);
      RegisterFocusable(CreateButton(customRow, ResolveText(RailTranslations.RailUI_CreateBindButton, "Create / Bind"),
        () => { ApplyPoleRailId(controller, activePoleId!, _customRailIdInput); }, 140f));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void ApplyPoleRailId(RailNetworkController controller, string poleId, string railId)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      if (!controller.Server_AssignPylonTowerToLine(poleId, railId, out var err))
      {
        SetStatus(err);
      }
      else
      {
        SetStatus(string.IsNullOrWhiteSpace(railId)
          ? ResolveText(RailTranslations.RailUI_StatusClearedPoleRailId, "Cleared Pylon Tower Rail ID.")
          : string.Format(ResolveText(RailTranslations.RailUI_StatusPoleBoundFormat, "Pylon Tower bound to '{0}'."),
            controller.Simulation.GetLineDisplayName(railId.Trim())));
        _needsRebuild = true;
      }
    }
    else
    {
      // Optimistically apply locally so the panel updates immediately on the next frame,
      // then confirm via server snapshot RPC.
      if (!controller.Simulation.AssignPylonTowerToLine(poleId, railId, out var err))
      {
        SetStatus(err);
      }
      else
      {
        RailSystemRPC.RequestAssignPylonTowerToLine(poleId, railId);
        SetStatus(string.IsNullOrWhiteSpace(railId)
          ? ResolveText(RailTranslations.RailUI_StatusClearedPoleRailId, "Cleared Pylon Tower Rail ID.")
          : string.Format(ResolveText(RailTranslations.RailUI_StatusPoleBoundFormat, "Pylon Tower bound to '{0}'."),
            controller.Simulation.GetLineDisplayName(railId.Trim())));
        _needsRebuild = true;
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildCarControllerContent(RailNetworkController controller)
  {
    if (_contentRoot == null) return;
    if (!controller.Simulation.TryGetCar(_activeCarId, out var car) || car == null)
    {
      CreateLabel(_contentRoot, ResolveText(RailTranslations.RailUI_CarStateUnavailable, "Rail Car state unavailable."),
        15);
      return;
    }

    var graph = controller.Simulation.Graph;
    VehicleStationData? cur = null;
    var hasStation = !string.IsNullOrEmpty(car.CurrentStationId) &&
                     graph.TryGetStation(car.CurrentStationId, out cur) && cur != null;
    var currentStationName = hasStation
      ? cur!.Name
      : ResolveText(RailTranslations.RailUI_NotDockedToStation, "(Not docked to a station)");

    CreateLabel(_contentRoot,
      string.Format(ResolveText(RailTranslations.RailUI_CarStatusLineFormat, "{0}  |  Status: {1}"), car.Name,
        car.Status), 15, TextAnchor.MiddleLeft, Color.white);
    CreateLabel(_contentRoot,
      string.Format(ResolveText(RailTranslations.RailUI_CarStationLineFormat, "Station: {0}"), currentStationName), 14,
      TextAnchor.MiddleLeft, Color.cyan);
    if (car.Status == RailCarStatus.Moving || car.Status == RailCarStatus.ExitingDock)
    {
      var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : DateTime.UtcNow.Ticks;
      var dwellSec = RailConfig.StationDwellSeconds?.Value ?? 5f;
      var destId = RailMotionTimeline.GetDestinationStationId(car);
      var destName = !string.IsNullOrEmpty(destId) && graph.TryGetStation(destId, out var destSt) && destSt != null
        ? destSt.Name
        : string.IsNullOrEmpty(destId)
          ? ResolveText(RailTranslations.RailUI_DestinationFallback, "Destination")
          : destId;
      var remaining = RailMotionTimeline.ComputeRemainingTripSeconds(car, graph, nowTicks, dwellSec);
      var etaText = RailMotionTimeline.FormatEta(remaining);
      var phaseLabel = car.Status == RailCarStatus.ExitingDock
        ? ResolveText(RailTranslations.RailUI_PhaseExitingDock, "Exiting Dock")
        : ResolveText(RailTranslations.RailUI_PhaseEnRoute, "En Route");
      var prefix = string.Format(ResolveText(RailTranslations.RailUI_EtaPrefixFormat, "{0} -> {1}  |  ETA: "),
        phaseLabel, destName);
      var etaLbl = CreateLabel(_contentRoot, $"{prefix}{etaText}", 15, TextAnchor.MiddleLeft,
        new Color(0.55f, 1f, 0.65f, 1f), true);
      _liveEtaBindings.Add(new LiveEtaBinding(etaLbl, car.CarId, null, prefix, string.Empty));
    }
    else if (car.Status == RailCarStatus.EnteringDock)
    {
      CreateLabel(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_EnteringDockFormat, "Entering Dock at {0}..."),
          currentStationName), 15, TextAnchor.MiddleLeft,
        new Color(0.95f, 0.85f, 0.45f, 1f), true);
    }

    var fuelEitrLabel = CreateLabel(_contentRoot, RailUIPanelLogic.FormatCarControllerFuelAndEitr(car), 14,
      TextAnchor.MiddleLeft, Color.white);
    _liveEitrBindings.Add(new LiveEitrBinding(
      fuelEitrLabel,
      car.CarId,
      string.Empty,
      LiveEitrFormatMode.CarControllerFuelAndEitr));

    // Pinned tab bar for Rail Vehicle Controller
    if (_tabBarRoot != null && _tabBarRoot.childCount == 0)
    {
      RegisterFocusable(CreateTabButton(_tabBarRoot, ResolveText(RailTranslations.RailUI_TabTravel, "Travel"),
        _activeCarTab == CarTab.Travel, () =>
      {
        _activeCarTab = CarTab.Travel;
        RebuildContent(true);
      }));
      RegisterFocusable(CreateTabButton(_tabBarRoot, ResolveText(RailTranslations.RailUI_TabOptions, "Options"),
        _activeCarTab == CarTab.Options, () =>
      {
        _activeCarTab = CarTab.Options;
        RebuildContent(true);
      }));
    }

    if (_activeCarTab == CarTab.Options)
    {
      // Persisted vehicle options
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_VehicleOptionsHeader, "Vehicle Options (Persisted):"), 15,
        TextAnchor.MiddleLeft,
        GUIManager.Instance.ValheimOrange);

      var carNameRow = CreateRow(_contentRoot);
      var carNameInput = CreateInputField(carNameRow, _carNameInput,
        ResolveText(RailTranslations.RailUI_VehicleNamePlaceholder, "Vehicle Name"), val => _carNameInput = val);
      RegisterFocusable(carNameInput);
      RegisterFocusable(CreateButton(carNameRow, ResolveText(RailTranslations.RailUI_SaveNameButton, "Save Name"), () =>
      {
        if (!RailCarNaming.TryNormalizeRequestedName(_carNameInput, out var normalizedName))
        {
          SetError(ResolveText(RailTranslations.RailUI_ErrorVehicleNameEmpty, "Vehicle name cannot be empty."));
          return;
        }

        _carNameInput = normalizedName;
        ApplyCarRename(controller, car, normalizedName);
        SetSaved($"name={normalizedName}");
        RebuildContent(false);
      }, 110f));

      var damageToggle = CreateToggle(_contentRoot,
        ResolveText(RailTranslations.RailUI_DisableDamageCollidersToggle,
          "Disable Damage Colliders (Pass Through Safely)"),
        car.DisableDamageColliders, val =>
        {
          ApplyCarSettings(controller, car.CarId, car.HeightOffset, car.UseMinHeight, car.MinHeight, val);
          SetStatus(val
            ? ResolveText(RailTranslations.RailUI_StatusDamageCollidersDisabled, "Damage colliders disabled.")
            : ResolveText(RailTranslations.RailUI_StatusDamageCollidersEnabled, "Damage colliders enabled."));
        });
      RegisterFocusable(damageToggle);

      var alignRow = CreateRow(_contentRoot);
      CreateLabel(alignRow,
        string.Format(ResolveText(RailTranslations.RailUI_AlignToLineFormat, "Align To Line: {0}"),
          car.VerticalAlignMode), 14);
      foreach (var mode in new[]
                 { RailVerticalAlignMode.Bottom, RailVerticalAlignMode.Center, RailVerticalAlignMode.Top })
      {
        var m = mode;
        RegisterFocusable(CreateButton(alignRow, m.ToString(),
          () => ApplyCarAlignment(controller, car.CarId, car.YawSmoothingSeconds, (int)m), 72f));
      }

      var smoothRow = CreateRow(_contentRoot);
      CreateLabel(smoothRow,
        string.Format(ResolveText(RailTranslations.RailUI_TurnSmoothingFormat, "Turn Smoothing: {0}s"),
          car.YawSmoothingSeconds.ToString("F1")), 14);
      RegisterFocusable(CreateButton(smoothRow, "-0.25",
        () => ApplyCarAlignment(controller, car.CarId, car.YawSmoothingSeconds - 0.25f, (int)car.VerticalAlignMode),
        60f));
      RegisterFocusable(CreateButton(smoothRow, "+0.25",
        () => ApplyCarAlignment(controller, car.CarId, car.YawSmoothingSeconds + 0.25f, (int)car.VerticalAlignMode),
        60f));

      var heightRow = CreateRow(_contentRoot);
      CreateLabel(heightRow,
        string.Format(ResolveText(RailTranslations.RailUI_HeightOffsetFormat, "Height Offset: {0}m"),
          car.HeightOffset.ToString("F1")), 14);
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

      BuildDockOffsetControls(
        _contentRoot,
        ResolveText(RailTranslations.RailUI_VehicleStationOffset, "Vehicle Station Offset"),
        Color.white,
        car.StationDockOffset,
        Vector3.zero,
        () => _carDockOffsetXInput,
        v => _carDockOffsetXInput = v,
        () => _carDockOffsetYInput,
        v => _carDockOffsetYInput = v,
        () => _carDockOffsetZInput,
        v => _carDockOffsetZInput = v,
        nextOffset =>
        {
          SyncDockOffsetInputs(nextOffset, ref _carDockOffsetXInput, ref _carDockOffsetYInput,
            ref _carDockOffsetZInput);
          ApplyCarDockOffset(controller, car.CarId, nextOffset);
          SetSaved($"carDockOffset={RailUIPanelLogic.FormatDockOffsetComponent(nextOffset.x)},{RailUIPanelLogic.FormatDockOffsetComponent(nextOffset.y)},{RailUIPanelLogic.FormatDockOffsetComponent(nextOffset.z)}");
        });

      var minHeightToggle = CreateToggle(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_UseMinHeightToggleFormat, "Use Minimum Height ({0}m)"),
          car.MinHeight.ToString("F1")), car.UseMinHeight,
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
        CreateLabel(minRow,
          string.Format(ResolveText(RailTranslations.RailUI_MinHeightFormat, "Min Height: {0}m"),
            car.MinHeight.ToString("F1")), 14);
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
      var hasNearbyVehiclePos = TryGetVehicleWorldPosition(car, graph, out var nearbyVehiclePos);
      var refPos = hasNearbyVehiclePos
        ? nearbyVehiclePos
        : Player.m_localPlayer != null
          ? Player.m_localPlayer.transform.position
          : Vector3.zero;
      var hasRefPos = hasNearbyVehiclePos || Player.m_localPlayer != null;

      CreateLabel(_contentRoot,
        string.Format(
          ResolveText(RailTranslations.RailUI_LinkDockNearbyHeaderFormat,
            "Link / Dock to Nearby Station (Network '{0}', max {1}m):"), car.SubscribedNetworkId,
          maxDockDist.ToString("F0")), 15,
        TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);

      if (hasNearbyVehiclePos &&
          graph.TryGetNearestLine(
            nearbyVehiclePos,
            maxDockDist,
            out var nearbyLine,
            out _,
            out var nearbyLineDistance))
      {
        var lineName = nearbyLine != null ? nearbyLine.LineId : "unknown";
        CreateLabel(_contentRoot,
          string.Format(
            ResolveText(RailTranslations.RailUI_NearbyRailRouteDetectedFormat,
              "Nearby rail route detected: {0} ({1}m) - this vehicle can reconnect and send."), lineName,
            nearbyLineDistance.ToString("F0")),
          14,
          TextAnchor.MiddleLeft,
          new Color(0.55f, 1f, 0.65f, 1f));
      }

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
          RegisterFocusable(CreateButton(_contentRoot,
            string.Format(ResolveText(RailTranslations.RailUI_DockAtStationButtonFormat, "Dock at {0} ({1}m)"),
              stCopy.Name, dist.ToString("F0")), () =>
          {
            RailSystemRPC.RequestDockCarToStation(car.CarId, stCopy.StationId);
            SetStatus(string.Format(
              ResolveText(RailTranslations.RailUI_StatusGlidingToDockFormat, "Gliding smoothly to dock at {0}..."),
              stCopy.Name));
          }));
        else
          CreateLabel(_contentRoot,
            string.Format(
              ResolveText(RailTranslations.RailUI_StationTooFarToDockFormat,
                "  {0} — Too far to dock ({1}m / max {2}m)"), stCopy.Name, dist.ToString("F0"),
              maxDockDist.ToString("F0")), 14,
            TextAnchor.MiddleLeft, new Color(0.75f, 0.75f, 0.75f, 1f));
      }

      if (!shownAny)
        CreateLabel(_contentRoot,
          ResolveText(RailTranslations.RailUI_NoStationsInDockingRange,
            "  (No stations within direct docking range)"), 14);

      var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
      var recoverySpeed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
      var recoveryDwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
      var recoveryOptions = RailUIPanelLogic.BuildVehicleDestinationOptions(
        controller.Simulation,
        car,
        nowTicks,
        recoverySpeed,
        recoveryDwell,
        hasNearbyVehiclePos ? nearbyVehiclePos : Vector3.zero,
        maxDockDist);

      if (recoveryOptions.Count > 0)
      {
        CreateLabel(_contentRoot,
          ResolveText(RailTranslations.RailUI_ReconnectSendHeader, "Reconnect + Send to Nearby Route Station:"), 15,
          TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
        foreach (var option in recoveryOptions)
        {
          if (!option.CanDispatch) continue;
          var row = CreateRow(_contentRoot);
          CreateLabel(row, option.SummaryLabel, 13);
          var destId = option.StationId;
          var destName = option.StationName;
          RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_SendButton, "Send"), () =>
          {
            if (ZNet.instance != null && ZNet.instance.IsServer())
            {
              if (!controller.Server_DispatchCar(car.CarId, destId, false, out var err))
                SetStatus(err);
              else
                SetStatus(string.Format(
                  ResolveText(RailTranslations.RailUI_StatusReconnectedDispatchedFormat,
                    "Reconnected and dispatched to {0}."), destName));
            }
            else
            {
              RailSystemRPC.RequestDispatch(car.CarId, destId, false);
              SetStatus(string.Format(
                ResolveText(RailTranslations.RailUI_StatusReconnectingDispatchingFormat,
                  "Reconnecting and dispatching to {0}."), destName));
            }
          }, 90f));
        }
      }
      else
      {
        CreateLabel(_contentRoot,
          ResolveText(RailTranslations.RailUI_NoNearbyRouteOrStation,
            "  (No rail route line or route-connected station is nearby)"),
          14,
          TextAnchor.MiddleLeft,
          new Color(1f, 0.45f, 0.45f, 1f));
      }
      return;
    }

    var ctrlRow = CreateRow(_contentRoot);
    RegisterFocusable(CreateButton(ctrlRow, ResolveText(RailTranslations.RailUI_StopButton, "Stop"), () =>
    {
      RailSystemRPC.RequestControl(car.CarId, RailControlAction.Stop);
      SetStatus(ResolveText(RailTranslations.RailUI_StatusStopRequested, "Stop requested."));
    }));
    if (RailUIPanelLogic.CanResumeStoppedRoute(car))
    {
      var resumeLabel = RailUIPanelLogic.FormatResumeRouteLabel(car, graph);
      RegisterFocusable(CreateButton(ctrlRow, resumeLabel, () =>
      {
        RailSystemRPC.RequestControl(car.CarId, RailControlAction.Resume);
        SetStatus(ResolveText(RailTranslations.RailUI_StatusResumeRequested, "Resume route requested."));
      }));
    }
    RegisterFocusable(CreateButton(ctrlRow,
      ResolveText(RailTranslations.RailUI_ContinueNextButton, "Continue / Next Station"), () =>
    {
      RailSystemRPC.RequestControl(car.CarId, RailControlAction.ContinueNext);
      SetStatus(ResolveText(RailTranslations.RailUI_StatusContinueRequested, "Continue requested."));
    }));

    // Schedule status note & direct interrupt on the vehicle controller
    var carSched = car.Schedule;
    if (carSched != null && carSched.Enabled && !carSched.ManualOverridePaused)
    {
      var schedRow = CreateRow(_contentRoot);
      CreateLabel(schedRow,
        string.Format(ResolveText(RailTranslations.RailUI_ActiveScheduleLabelFormat, "Active Schedule: {0} ({1})"),
          carSched.Mode, carSched.LastStatusReason), 13,
        TextAnchor.MiddleLeft, new Color(0.55f, 1f, 0.65f, 1f));
      RegisterFocusable(CreateButton(schedRow,
        ResolveText(RailTranslations.RailUI_InterruptScheduleButton, "Interrupt Schedule"), () =>
      {
        ApplyCarScheduleEnabled(controller, car.CarId, false);
        SetStatus(ResolveText(RailTranslations.RailUI_StatusScheduleInterrupted,
          "Schedule interrupted. Resume or edit at a Rail Station."));
      }, 150f));
    }

    CreateLabel(_contentRoot,
      ResolveText(RailTranslations.RailUI_ScheduleTip,
        "Tip: Configure automated schedules at any Rail Station (Schedules tab). Manual Stop/Dispatch pauses active schedules."),
      13, TextAnchor.MiddleLeft, new Color(0.8f, 0.8f, 0.85f, 1f));

    CreateLabel(_contentRoot,
      ResolveText(RailTranslations.RailUI_SelectDestinationHeader, "Select Destination (Shortest-Time Route):"), 15,
      TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange);
    var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
    var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
    var currentTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var hasVehiclePos = TryGetVehicleWorldPosition(car, graph, currentTicks, out var vehiclePos);
    var destinationOptions = RailUIPanelLogic.BuildVehicleDestinationOptions(
      controller.Simulation,
      car,
      currentTicks,
      speed,
      dwell,
      hasVehiclePos ? vehiclePos : Vector3.zero,
      RailConfig.MaxDockingDistance?.Value ?? 50f);

    var anyRoute = false;
    for (var i = 0; i < destinationOptions.Count; i++)
    {
      var opt = destinationOptions[i];
      anyRoute = true;
      var row = CreateRow(_contentRoot);
      CreateLabel(row, opt.SummaryLabel, 13);
      if (!opt.CanDispatch)
      {
        CreateLabel(row, ResolveText(RailTranslations.RailUI_DockedLabel, "Docked"), 13, TextAnchor.MiddleRight,
          new Color(0.65f, 0.9f, 0.7f, 1f));
        continue;
      }

      var destId = opt.StationId;
      var destName = opt.StationName;
      RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_LocalDispatchButton, "Local"), () =>
      {
        if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          if (!controller.Server_DispatchCar(car.CarId, destId, false, out var err))
            SetStatus(err);
          else
            SetStatus(string.Format(
              ResolveText(RailTranslations.RailUI_StatusLocalDispatchFormat, "Local dispatch to {0}."), destName));
        }
        else
        {
          RailSystemRPC.RequestDispatch(car.CarId, destId, false);
          SetStatus(string.Format(
            ResolveText(RailTranslations.RailUI_StatusLocalDispatchFormat, "Local dispatch to {0}."), destName));
        }
      }, 72f));
      RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_AutoEitrDispatchButton, "Auto (Eitr)"), () =>
      {
        if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          if (!controller.Server_DispatchCar(car.CarId, destId, true, out var err))
            SetStatus(err);
          else
            SetStatus(string.Format(
              ResolveText(RailTranslations.RailUI_StatusAutoEitrDispatchFormat, "Auto Eitr dispatch to {0}."),
              destName));
        }
        else
        {
          RailSystemRPC.RequestDispatch(car.CarId, destId, true);
          SetStatus(string.Format(
            ResolveText(RailTranslations.RailUI_StatusAutoEitrDispatchFormat, "Auto Eitr dispatch to {0}."), destName));
        }
      }, 95f));
    }

    if (!anyRoute)
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_NoReachableStations, "  (No reachable stations on this network)"), 14);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void ResetStopPicker()
  {
    _stopPickerCarId = string.Empty;
    _stopPickerEditIndex = -1;
    _stopPickerSearch = string.Empty;
    _stopPickerSort = RailStationTableSort.Distance;
    _stopPickerAscending = true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void OpenStopPicker(string carId, int editStopIndex)
  {
    _editingConditionCarId = string.Empty;
    _editingConditionStopIndex = -1;
    _editingConditionIndex = -1;
    _editingConditionDraft = null;
    _editingDwellCarId = string.Empty;
    _editingDwellStopIndex = -1;
    _stopPickerCarId = carId;
    _stopPickerEditIndex = editStopIndex;
    _stopPickerSearch = string.Empty;
    _stopPickerSort = RailStationTableSort.Distance;
    _stopPickerAscending = true;
    RebuildContent(true);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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
    ResetStopPicker();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static string GetSchedulePresetsDirectory()
  {
    return Path.Combine(Paths.ConfigPath, "ValheimVehicles", "RailSchedules");
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildCarScheduleEditor(RailNetworkController controller, RailCarState car, VehicleStationData station)
  {
    if (_contentRoot == null) return;
    var schedule = car.Schedule ?? new RailPlatformSchedule();
    var graph = controller.Simulation.Graph;

    if (string.Equals(_stopPickerCarId, car.CarId, StringComparison.Ordinal))
    {
      BuildScheduleStopPickerPanel(controller, car, station, schedule);
      return;
    }

    var statusColor = schedule.Enabled && !schedule.ManualOverridePaused
      ? new Color(0.55f, 1f, 0.65f, 1f)
      : Color.yellow;
    var statusLabel = string.IsNullOrEmpty(schedule.LastStatusReason)
      ? schedule.Enabled
        ? ResolveText(RailTranslations.RailUI_StatusActive, "Active")
        : ResolveText(RailTranslations.RailUI_StatusInactive, "Inactive")
      : schedule.LastStatusReason;
    CreateLabel(_contentRoot,
      string.Format(ResolveText(RailTranslations.RailUI_ScheduleStatusFormat, "Schedule Status: {0}"), statusLabel), 15,
      TextAnchor.MiddleLeft, statusColor);

    if (!controller.Simulation.LogisticsProvider.IsLogisticsAvailable)
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_LogisticsInactiveNote,
          "Note: Logistics system inactive — item conditions will hold until enabled."), 13,
        TextAnchor.MiddleLeft, new Color(0.85f, 0.85f, 0.6f, 1f));

    // Enable/Pause + Copy/Paste/Presets toolbar
    var enableRow = CreateRow(_contentRoot);
    var toggleLabel = schedule.Enabled && !schedule.ManualOverridePaused
      ? ResolveText(RailTranslations.RailUI_PauseScheduleButton, "Pause Schedule")
      : ResolveText(RailTranslations.RailUI_EnableResumeScheduleButton, "Enable / Resume Schedule");
    RegisterFocusable(CreateButton(enableRow, toggleLabel, () =>
    {
      var nextEnabled = !(schedule.Enabled && !schedule.ManualOverridePaused);
      ApplyCarScheduleEnabled(controller, car.CarId, nextEnabled);
      SetStatus(nextEnabled
        ? ResolveText(RailTranslations.RailUI_StatusScheduleEnabled, "Schedule enabled.")
        : ResolveText(RailTranslations.RailUI_StatusSchedulePaused, "Schedule paused."));
    }));
    RegisterFocusable(CreateButton(enableRow, ResolveText(RailTranslations.RailUI_CopyScheduleButton, "Copy Schedule"), () =>
    {
      var json = RailScheduleSerializer.SerializeSchedule(schedule, car.Name, false);
      _copiedScheduleJson = json;
      GUIUtility.systemCopyBuffer = json;
      SetStatus(string.Format(
        ResolveText(RailTranslations.RailUI_StatusCopiedScheduleFormat, "Copied schedule ({0} stops) to clipboard."),
        schedule.Stops.Count), ToastSavedColor);
    }, 130f));
    RegisterFocusable(CreateButton(enableRow, ResolveText(RailTranslations.RailUI_PasteScheduleButton, "Paste Schedule"), () =>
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
          string.Format(
            ResolveText(RailTranslations.RailUI_StatusPastedScheduleUnreachableFormat,
              "Pasted schedule ({0} stops) — warning: {1} stop(s) not reachable by this vehicle."),
            pasted.Stops.Count, unreachable),
          ToastDefaultColor);
      else
        SetSaved($"pasted={pasted.Stops.Count} stops");
    }, 130f));
    RegisterFocusable(CreateButton(enableRow,
      _showSavedSchedulePresets
        ? ResolveText(RailTranslations.RailUI_HidePresetsButton, "Hide Presets")
        : ResolveText(RailTranslations.RailUI_PresetsButton, "Presets"), () =>
    {
      _showSavedSchedulePresets = !_showSavedSchedulePresets;
      _needsRebuild = true;
    }, 105f));

    if (_showSavedSchedulePresets) BuildSchedulePresetsSection(controller, car, schedule);

    var modeRow = CreateRow(_contentRoot);
    CreateLabel(modeRow,
      string.Format(ResolveText(RailTranslations.RailUI_ScheduleModeFormat, "Mode: {0}"), schedule.Mode), 14);
    RegisterFocusable(CreateButton(modeRow,
      ResolveText(RailTranslations.RailUI_ModeTimetableLoopButton, "Timetable Loop"), () =>
    {
      var updated = schedule.Clone();
      updated.Mode = RailScheduleMode.TimetableLoop;
      ApplyCarSchedule(controller, car.CarId, updated);
      SetSaved("mode=TimetableLoop");
    }, 130f));
    RegisterFocusable(CreateButton(modeRow,
      ResolveText(RailTranslations.RailUI_ModeDemandShuttleButton, "Demand Shuttle"), () =>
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

    var connectedIds = RailUIPanelLogic.GetConnectedStopCandidateStationIds(
      graph,
      car,
      station.StationId,
      stId => controller.Simulation.CanCarAccessStation(car, stId));

    CreateLabel(_contentRoot,
      string.Format(ResolveText(RailTranslations.RailUI_StopsHeaderFormat, "Stops ({0}):"), schedule.Stops.Count), 15,
      TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange);
    for (var i = 0; i < schedule.Stops.Count; i++)
    {
      var idx = i;
      var stop = schedule.Stops[idx];
      var stName = graph.TryGetStation(stop.StationId, out var st) && st != null ? st.Name : stop.StationId;
      var isConnected = connectedIds.Contains(stop.StationId);
      var stopSuffix = isConnected
        ? string.Empty
        : ResolveText(RailTranslations.RailUI_NotConnectedSuffix, " [Not Connected]");
      var stopColor = isConnected ? Color.white : new Color(1f, 0.78f, 0.35f, 1f);
      var row = CreateRow(_contentRoot);
      CreateLabel(row,
        string.Format(
          ResolveText(RailTranslations.RailUI_StopRowFormat, "{0}. {1}{2} (Dwell {3}s-{4}s, {5}, {6} cond)"),
          idx + 1, stName, stopSuffix, stop.MinDwellSeconds.ToString("F0"), stop.MaxDwellSeconds.ToString("F0"),
          stop.Combinator, stop.Conditions.Count),
        13, TextAnchor.MiddleLeft, stopColor);
      RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_SwitchButton, "Switch"),
        () => { OpenStopPicker(car.CarId, idx); }, 68f));
      RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_DwellButton, "Dwell"), () =>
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
      RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_AddCondButton, "+Cond"),
        () => { BeginEditCondition(car.CarId, idx, -1, null); }, 64f));
      RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_AndOrButton, "AND/OR"), () =>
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
        RegisterFocusable(CreateButton(cRow, ResolveText(RailTranslations.RailUI_EditButton, "Edit"),
          () => { BeginEditCondition(car.CarId, idx, cIdx, cond); }, 52f));
        RegisterFocusable(CreateButton(cRow, ResolveText(RailTranslations.RailUI_DelButton, "Del"), () =>
        {
          var updated = schedule.Clone();
          updated.Stops[idx].Conditions.RemoveAt(cIdx);
          ApplyCarSchedule(controller, car.CarId, updated);
          SetSaved($"deletedCond={cIdx}");
        }, 46f));
      }
    }

    var addStopRow = CreateRow(_contentRoot);
    RegisterFocusable(CreateButton(addStopRow, ResolveText(RailTranslations.RailUI_AddStopButton, "+ Add Stop"),
      () => { OpenStopPicker(car.CarId, -1); }, 150f));
    RegisterFocusable(CreateButton(addStopRow,
      ResolveText(RailTranslations.RailUI_PickStopOnMapButton, "Pick Stop on Map"), () =>
    {
      OpenScheduleStopMapPicker(controller, car, station, -1, connectedIds);
    }, 170f));
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildScheduleStopPickerPanel(
    RailNetworkController controller,
    RailCarState car,
    VehicleStationData station,
    RailPlatformSchedule schedule)
  {
    if (_contentRoot == null) return;
    var graph = controller.Simulation.Graph;
    var isSwitching = _stopPickerEditIndex >= 0;

    if (isSwitching && _stopPickerEditIndex >= schedule.Stops.Count)
    {
      ResetStopPicker();
      SetError(ResolveText(RailTranslations.RailUI_ErrorStopNoLongerExists, "Selected schedule stop no longer exists."));
      _needsRebuild = true;
      return;
    }

    var currentStopStationId = isSwitching ? schedule.Stops[_stopPickerEditIndex].StationId : string.Empty;
    var currentStopName = isSwitching
      ? graph.TryGetStation(currentStopStationId, out var curSt) && curSt != null
        ? curSt.Name
        : currentStopStationId
      : string.Empty;

    var header = CreateRow(_contentRoot);
    var headerText = isSwitching
      ? string.Format(ResolveText(RailTranslations.RailUI_SwitchStopHeaderFormat, "Switch Stop #{0} ({1})"),
        _stopPickerEditIndex + 1, currentStopName)
      : string.Format(ResolveText(RailTranslations.RailUI_AddStopForHeaderFormat, "Add Stop for {0}"), car.Name);
    CreateLabel(header, headerText, 16, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, true);
    RegisterFocusable(CreateButton(header, ResolveText(RailTranslations.RailUI_BackButton, "Back"), () =>
    {
      ResetStopPicker();
      RebuildContent(true);
    }, 90f));

    var connectedIds = RailUIPanelLogic.GetConnectedStopCandidateStationIds(
      graph,
      car,
      station.StationId,
      stId => controller.Simulation.CanCarAccessStation(car, stId));

    var controls = CreateRow(_contentRoot);
    var search = CreateInputField(controls, _stopPickerSearch,
      ResolveText(RailTranslations.RailUI_SearchConnectedStopsPlaceholder, "Search connected stops..."), val =>
    {
      _stopPickerSearch = val ?? string.Empty;
      _needsRebuild = true;
    });
    RegisterFocusable(search);
    RegisterFocusable(CreateButton(controls,
      string.Format(ResolveText(RailTranslations.RailUI_SortOrderFormat, "Sort: {0} {1}"), _stopPickerSort,
        _stopPickerAscending ? "▲" : "▼"), () =>
    {
      var (nextSort, nextAsc) = RailStationTableCore.CycleDistanceOrNameSort(_stopPickerSort, _stopPickerAscending);
      _stopPickerSort = nextSort;
      _stopPickerAscending = nextAsc;
      _needsRebuild = true;
    }, 180f));
    RegisterFocusable(CreateButton(controls, ResolveText(RailTranslations.RailUI_PickOnMapButton, "Pick on Map"), () =>
    {
      OpenScheduleStopMapPicker(controller, car, station, _stopPickerEditIndex, connectedIds);
    }, 140f));

    var destinations = RailStationTableCore.BuildConnectedStopDestinations(
      graph,
      car,
      station.StationId,
      station.Position,
      stId => controller.Simulation.CanCarAccessStation(car, stId));

    var sorted = RailStationTableCore.FilterAndSortDestinations(
      destinations,
      _stopPickerSearch,
      _stopPickerSort,
      _stopPickerAscending);

    var tableHeader = CreateRow(_contentRoot);
    CreateLabel(tableHeader, ResolveText(RailTranslations.RailUI_ColStation, "Station"), 13, TextAnchor.MiddleLeft,
      new Color(0.8f, 0.8f, 0.85f), true);
    CreateLabel(tableHeader, ResolveText(RailTranslations.RailUI_ColDistance, "Distance"), 13, TextAnchor.MiddleLeft,
      new Color(0.8f, 0.8f, 0.85f), true);
    CreateLabel(tableHeader, ResolveText(RailTranslations.RailUI_ColAction, "Action"), 13, TextAnchor.MiddleLeft,
      new Color(0.8f, 0.8f, 0.85f), true);

    if (destinations.Count == 0)
    {
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_NoConnectedStops, "No stops are connected to this rail station network."),
        14);
      return;
    }

    if (sorted.Count == 0)
    {
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_NoMatchingConnectedStops, "No connected stops match the current search."),
        14);
      return;
    }

    var editIndexCopy = _stopPickerEditIndex;
    foreach (var destination in sorted)
    {
      var isCurrent = isSwitching && string.Equals(destination.Id, currentStopStationId, StringComparison.Ordinal);
      var row = CreateRow(_contentRoot);
      var displayName = isCurrent
        ? string.Format(ResolveText(RailTranslations.RailUI_CurrentSuffixFormat, "{0} (Current)"), destination.Name)
        : destination.Name;
      var rowColor = isCurrent ? new Color(0.55f, 0.9f, 1f, 1f) : Color.white;
      CreateLabel(row, displayName, 13, TextAnchor.MiddleLeft, rowColor);
      CreateLabel(row, $"{destination.DistanceToVehicle:F0}m", 13, TextAnchor.MiddleLeft, rowColor);
      var destId = destination.Id;
      var actionLabel = isSwitching
        ? isCurrent
          ? ResolveText(RailTranslations.RailUI_CurrentButton, "Current")
          : ResolveText(RailTranslations.RailUI_SwitchButton, "Switch")
        : ResolveText(RailTranslations.RailUI_AddButton, "Add");
      RegisterFocusable(CreateButton(row, actionLabel, () =>
      {
        ApplyScheduleStopSelection(controller, car.CarId, editIndexCopy, destId);
      }, 90f));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void ApplyScheduleStopSelection(
    RailNetworkController controller,
    string carId,
    int editStopIndex,
    string selectedStationId)
  {
    if (!controller.Simulation.TryGetCar(carId, out var car) || car == null)
    {
      ResetStopPicker();
      SetError(ResolveText(RailTranslations.RailUI_ErrorVehicleNoLongerExists, "Vehicle no longer exists."));
      RebuildContent(true);
      return;
    }

    var schedule = car.Schedule ?? new RailPlatformSchedule();
    var stName = controller.Simulation.Graph.TryGetStation(selectedStationId, out var st) && st != null
      ? st.Name
      : selectedStationId;

    if (editStopIndex >= 0)
    {
      if (!RailUIPanelLogic.TrySwitchScheduleStop(schedule, editStopIndex, selectedStationId, out var updated, out var err) ||
          updated == null)
      {
        SetError(err);
        return;
      }

      ApplyCarSchedule(controller, car.CarId, updated);
      ResetStopPicker();
      SetSaved($"switchedStop={stName}");
      RebuildContent(true);
      return;
    }

    var minDwell = RailConfig.DefaultScheduleMinDwellSeconds?.Value ?? 10f;
    var maxDwell = RailConfig.DefaultScheduleMaxDwellSeconds?.Value ?? 120f;
    if (!RailUIPanelLogic.TryAddScheduleStop(schedule, selectedStationId, minDwell, maxDwell, out var addedSchedule, out var addErr) ||
        addedSchedule == null)
    {
      SetError(addErr);
      return;
    }

    ApplyCarSchedule(controller, car.CarId, addedSchedule);
    ResetStopPicker();
    SetSaved($"addedStop={stName}");
    RebuildContent(true);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void OpenScheduleStopMapPicker(
    RailNetworkController controller,
    RailCarState car,
    VehicleStationData station,
    int editStopIndex,
    HashSet<string> connectedStationIds)
  {
    if (connectedStationIds.Count == 0)
    {
      SetError(ResolveText(RailTranslations.RailUI_ErrorNoConnectedStopsAvailable,
        "No connected stops available on this rail network."));
      return;
    }

    var overlay = GetOrCreateMapOverlay();
    var stationIdCopy = station.StationId;
    var carIdCopy = car.CarId;
    var headerTitle = editStopIndex >= 0
      ? string.Format(
        ResolveText(RailTranslations.RailUI_MapSelectReplacementStopFormat,
          "Rail Map — Select Replacement for Stop #{0}"), editStopIndex + 1)
      : string.Format(
        ResolveText(RailTranslations.RailUI_MapSelectAddStopFormat, "Rail Map — Select Stop to Add for {0}"),
        car.Name);
    var hintText = ResolveText(RailTranslations.RailUI_MapSelectStopHint,
      "Click any connected Station icon to select it. Drag to pan, scroll to zoom. (ESC to cancel)");

    SuspendPanelForMap();
    var started = overlay.Open(
      RailInteractiveMapMode.PickStation,
      stationIdCopy,
      station.Position,
      pickedStationId =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Schedules;
        _mode = PanelMode.Station;
        _selectedScheduleCarId = carIdCopy;
        ShowPanel();
        ApplyScheduleStopSelection(controller, carIdCopy, editStopIndex, pickedStationId);
      },
      null,
      () =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Schedules;
        _mode = PanelMode.Station;
        _selectedScheduleCarId = carIdCopy;
        ShowPanel();
        SetStatus(ResolveText(RailTranslations.RailUI_StatusMapSelectionCancelled,
          "Map station selection cancelled."));
      },
      connectedStationIds,
      true,
      headerTitle,
      hintText);

    if (!started)
    {
      _activeStationId = stationIdCopy;
      _activeStationTab = StationTab.Schedules;
      _mode = PanelMode.Station;
      _selectedScheduleCarId = carIdCopy;
      ShowPanel();
      SetError(ResolveText(RailTranslations.RailUI_ErrorWorldMapTextureUnavailable,
        "World map texture is not available yet."));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildInlineDwellEditor(
    RailNetworkController controller,
    RailCarState car,
    RailPlatformSchedule schedule,
    int stopIndex)
  {
    if (_contentRoot == null) return;
    var dwellRow = CreateRow(_contentRoot);
    CreateLabel(dwellRow, ResolveText(RailTranslations.RailUI_DwellMinLabel, "  Min (s):"), 13);
    CreateInputField(dwellRow, _editingMinDwellInput, "10", val => _editingMinDwellInput = val ?? "0");
    CreateLabel(dwellRow, ResolveText(RailTranslations.RailUI_DwellMaxLabel, "Max (s):"), 13);
    CreateInputField(dwellRow, _editingMaxDwellInput, "120", val => _editingMaxDwellInput = val ?? "0");
    RegisterFocusable(CreateButton(dwellRow,
      _editingRequireLogisticsIdle
        ? ResolveText(RailTranslations.RailUI_IdleOnButton, "Idle: On")
        : ResolveText(RailTranslations.RailUI_IdleOffButton, "Idle: Off"), () =>
    {
      _editingRequireLogisticsIdle = !_editingRequireLogisticsIdle;
      _needsRebuild = true;
    }, 84f));
    RegisterFocusable(CreateButton(dwellRow, ResolveText(RailTranslations.RailUI_SaveButton, "Save"), () =>
    {
      if (!float.TryParse(_editingMinDwellInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var minDwell) ||
          !float.TryParse(_editingMaxDwellInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var maxDwell))
      {
        SetError(ResolveText(RailTranslations.RailUI_ErrorDwellInvalidNumbers, "Dwell values must be valid numbers."));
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
    RegisterFocusable(CreateButton(dwellRow, ResolveText(RailTranslations.RailUI_CancelButton, "Cancel"), () =>
    {
      _editingDwellStopIndex = -1;
      _needsRebuild = true;
    }, 70f));
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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
    var actionHeader = _editingConditionIndex < 0
      ? ResolveText(RailTranslations.RailUI_AddConditionHeader, "Add Condition")
      : string.Format(ResolveText(RailTranslations.RailUI_EditConditionHeaderFormat, "Edit Condition #{0}"),
        _editingConditionIndex + 1);

    CreateLabel(_contentRoot, $"{actionHeader} — {stName}", 16, TextAnchor.MiddleLeft, Color.cyan);
    CreateLabel(_contentRoot,
      ResolveText(RailTranslations.RailUI_SelectConditionTypeHeader, "1. Select Condition Type:"), 14,
      TextAnchor.MiddleLeft,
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

    CreateLabel(_contentRoot,
      string.Format(ResolveText(RailTranslations.RailUI_ConfigureConditionHeaderFormat, "2. Configure {0}:"),
        RailUIPanelLogic.FormatConditionTypeLabel(_editingConditionDraft.Type)),
      14, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);

    switch (_editingConditionDraft.Type)
    {
      case RailScheduleConditionType.TimeElapsed:
      {
        var durRow = CreateRow(_contentRoot);
        CreateLabel(durRow,
          string.Format(ResolveText(RailTranslations.RailUI_DurationLabelFormat, "Duration: {0}s"),
            _editingConditionDraft.DurationSeconds.ToString("F0")), 14);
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
        CreateLabel(inputRow, ResolveText(RailTranslations.RailUI_ExactSecondsLabel, "Exact Seconds:"), 13);
        CreateInputField(
          inputRow,
          _editingConditionDraft.DurationSeconds.ToString("F0", CultureInfo.InvariantCulture),
          ResolveText(RailTranslations.RailUI_ExactSecondsPlaceholder, "Seconds (e.g. 30)"),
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
        CreateLabel(winRow, ResolveText(RailTranslations.RailUI_TimeWindowStartLabel, "Start (0.0-1.0):"), 13);
        CreateInputField(
          winRow,
          _editingConditionDraft.DayFractionStart.ToString("F2", CultureInfo.InvariantCulture),
          "0.20",
          val =>
          {
            if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
              _editingConditionDraft.DayFractionStart = Mathf.Clamp01(parsed);
          });
        CreateLabel(winRow, ResolveText(RailTranslations.RailUI_TimeWindowEndLabel, "End (0.0-1.0):"), 13);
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
        RegisterFocusable(CreateButton(presetRow,
          ResolveText(RailTranslations.RailUI_PresetDawnButton, "Dawn (0.00-0.25)"), () =>
        {
          _editingConditionDraft.DayFractionStart = 0.00f;
          _editingConditionDraft.DayFractionEnd = 0.25f;
          _needsRebuild = true;
        }));
        RegisterFocusable(CreateButton(presetRow,
          ResolveText(RailTranslations.RailUI_PresetDayButton, "Day (0.20-0.75)"), () =>
        {
          _editingConditionDraft.DayFractionStart = 0.20f;
          _editingConditionDraft.DayFractionEnd = 0.75f;
          _needsRebuild = true;
        }));
        RegisterFocusable(CreateButton(presetRow,
          ResolveText(RailTranslations.RailUI_PresetDuskButton, "Dusk (0.75-0.90)"), () =>
        {
          _editingConditionDraft.DayFractionStart = 0.75f;
          _editingConditionDraft.DayFractionEnd = 0.90f;
          _needsRebuild = true;
        }));
        RegisterFocusable(CreateButton(presetRow,
          ResolveText(RailTranslations.RailUI_PresetNightButton, "Night (0.85-0.15)"), () =>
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
        CreateLabel(fillRow,
          string.Format(ResolveText(RailTranslations.RailUI_FillThresholdFormat, "Fill Threshold: {0}%"), pct), 14);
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
            ? string.Format(ResolveText(RailTranslations.RailUI_CurrentStopFormat, "Current Stop ({0})"), stName)
            : graph.TryGetStation(_editingConditionDraft.ReferenceStationId, out var refSt) && refSt != null
              ? refSt.Name
              : _editingConditionDraft.ReferenceStationId;
          CreateLabel(_contentRoot,
            string.Format(ResolveText(RailTranslations.RailUI_TargetStationFormat, "Target Station: {0}"), refName), 13,
            TextAnchor.MiddleLeft, Color.white);
          var stRow = CreateRow(_contentRoot);
          RegisterFocusable(CreateButton(stRow,
            ResolveText(RailTranslations.RailUI_CurrentStopButton, "Current Stop"), () =>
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
                ? ResolveText(RailTranslations.RailUI_ItemThresholdPickerTitle,
                  "Item & Threshold (Reused from Logistics Crate UI)")
                : ResolveText(RailTranslations.RailUI_OptionalItemFilterTitle,
                  "Optional Item Filter (Leave 'Any Item' for all cargo)"),
              QuantityLabel = ResolveText(RailTranslations.RailUI_ThresholdQuantityLabel, "Threshold"),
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
    RegisterFocusable(CreateButton(saveRow, ResolveText(RailTranslations.RailUI_SaveConditionButton, "Save Condition"), () =>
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
    RegisterFocusable(CreateButton(saveRow, ResolveText(RailTranslations.RailUI_CancelButton, "Cancel"), () =>
    {
      ResetScheduleSubEditors();
      _needsRebuild = true;
    }, 100f));
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildSchedulePresetsSection(
    RailNetworkController controller,
    RailCarState car,
    RailPlatformSchedule schedule)
  {
    if (_contentRoot == null) return;
    var dir = GetSchedulePresetsDirectory();
    CreateLabel(_contentRoot,
      ResolveText(RailTranslations.RailUI_SavedPresetsHeader, "Saved Schedule Presets (JSON):"), 14,
      TextAnchor.MiddleLeft, Color.cyan);

    var saveRow = CreateRow(_contentRoot);
    CreateInputField(saveRow, _schedulePresetNameInput,
      ResolveText(RailTranslations.RailUI_PresetNamePlaceholder, "Schedule preset name..."),
      val => _schedulePresetNameInput = val ?? string.Empty);
    RegisterFocusable(CreateButton(saveRow, ResolveText(RailTranslations.RailUI_SavePresetButton, "Save Preset"), () =>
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
      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_NoSavedPresets, "  (No saved schedule presets yet)"), 13,
        TextAnchor.MiddleLeft, Color.gray);
      return;
    }

    for (var i = 0; i < presets.Count; i++)
    {
      var preset = presets[i];
      var pRow = CreateRow(_contentRoot);
      CreateLabel(pRow,
        string.Format(ResolveText(RailTranslations.RailUI_PresetRowFormat, "  • {0} ({1}, {2} stops)"), preset.Name,
          preset.Schedule.Mode, preset.Schedule.Stops.Count), 13);
      RegisterFocusable(CreateButton(pRow, ResolveText(RailTranslations.RailUI_LoadButton, "Load"), () =>
      {
        var loaded = preset.Schedule.Clone();
        var unreachable = RailUIPanelLogic.CountUnreachableStops(
          loaded,
          stId => controller.Simulation.CanCarAccessStation(car, stId));
        ApplyCarSchedule(controller, car.CarId, loaded);
        ResetScheduleSubEditors();
        if (unreachable > 0)
          SetStatus(
            string.Format(
              ResolveText(RailTranslations.RailUI_StatusLoadedPresetUnreachableFormat,
                "Loaded '{0}' — warning: {1} stop(s) not reachable by this vehicle."), preset.Name, unreachable),
            ToastDefaultColor);
        else
          SetSaved($"loadedPreset={preset.Name}");
      }, 64f));
      RegisterFocusable(CreateButton(pRow, ResolveText(RailTranslations.RailUI_DelButton, "Del"), () =>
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyCarSchedule(RailNetworkController controller, string carId, RailPlatformSchedule schedule)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateCarSchedule(carId, schedule);
    else
      RailSystemRPC.RequestUpdateCarSchedule(carId, schedule);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyCarScheduleEnabled(RailNetworkController controller, string carId, bool enabled)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_SetCarScheduleEnabled(carId, enabled);
    else
      RailSystemRPC.RequestSetCarScheduleEnabled(carId, enabled);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static Button CreateTabButton(Transform parent, string label, bool isActive, Action onClick)
  {
    var btn = CreateButton(parent, label, onClick);
    var img = btn.GetComponent<Image>();
    if (img != null)
    {
      img.color = isActive
        ? new Color(0.55f, 0.36f, 0.14f, 1f)
        : new Color(0.20f, 0.18f, 0.16f, 0.96f);
    }

    var txt = btn.GetComponentInChildren<Text>();
    if (txt != null)
    {
      txt.color = isActive ? Color.white : new Color(0.86f, 0.84f, 0.80f, 1f);
    }

    return btn;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void SyncDockOffsetInputs(Vector3 offset, ref string xInput, ref string yInput, ref string zInput)
  {
    xInput = RailUIPanelLogic.FormatDockOffsetComponent(offset.x);
    yInput = RailUIPanelLogic.FormatDockOffsetComponent(offset.y);
    zInput = RailUIPanelLogic.FormatDockOffsetComponent(offset.z);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildDockOffsetControls(
    Transform parent,
    string labelPrefix,
    Color labelColor,
    Vector3 currentOffset,
    Vector3 defaultOffset,
    Func<string> getX,
    Action<string> setX,
    Func<string> getY,
    Action<string> setY,
    Func<string> getZ,
    Action<string> setZ,
    Action<Vector3> onApply)
  {
    CreateLabel(parent, RailUIPanelLogic.FormatDockOffsetLabel(labelPrefix, currentOffset), 14, TextAnchor.MiddleLeft,
      labelColor);

    const float step = RailUIPanelLogic.DefaultDockOffsetStep;
    var stepLabel = RailUIPanelLogic.FormatDockOffsetComponent(step);
    var dockRow = CreateRow(parent);
    RegisterFocusable(CreateButton(dockRow, $"X-{stepLabel}",
      () => onApply(RailUIPanelLogic.StepDockOffset(currentOffset, Vector3.left, step)), 66f));
    RegisterFocusable(CreateButton(dockRow, $"X+{stepLabel}",
      () => onApply(RailUIPanelLogic.StepDockOffset(currentOffset, Vector3.right, step)), 66f));
    RegisterFocusable(CreateButton(dockRow, $"Y-{stepLabel}",
      () => onApply(RailUIPanelLogic.StepDockOffset(currentOffset, Vector3.down, step)), 66f));
    RegisterFocusable(CreateButton(dockRow, $"Y+{stepLabel}",
      () => onApply(RailUIPanelLogic.StepDockOffset(currentOffset, Vector3.up, step)), 66f));
    RegisterFocusable(CreateButton(dockRow, $"Z-{stepLabel}",
      () => onApply(RailUIPanelLogic.StepDockOffset(currentOffset, Vector3.back, step)), 66f));
    RegisterFocusable(CreateButton(dockRow, $"Z+{stepLabel}",
      () => onApply(RailUIPanelLogic.StepDockOffset(currentOffset, Vector3.forward, step)), 66f));
    RegisterFocusable(CreateButton(dockRow, ResolveText(ModTranslations.RailUI_ResetButton, "Reset"),
      () => onApply(defaultOffset), 75f));

    var customRow = CreateRow(parent);
    CreateCompactAxisLabel(customRow, "X:");
    RegisterFocusable(CreateInputField(customRow, getX(), "X", val => setX(val ?? string.Empty)));
    CreateCompactAxisLabel(customRow, "Y:");
    RegisterFocusable(CreateInputField(customRow, getY(), "Y", val => setY(val ?? string.Empty)));
    CreateCompactAxisLabel(customRow, "Z:");
    RegisterFocusable(CreateInputField(customRow, getZ(), "Z", val => setZ(val ?? string.Empty)));
    RegisterFocusable(CreateButton(customRow, ResolveText(RailTranslations.RailUI_ApplyButton, "Apply"), () =>
    {
      if (!RailUIPanelLogic.TryParseDockOffset(getX(), getY(), getZ(), out var parsed, out var error))
      {
        SetError(error);
        return;
      }

      onApply(parsed);
    }, 84f));
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static Text CreateCompactAxisLabel(Transform parent, string text)
  {
    var lbl = CreateLabel(parent, text, 14, TextAnchor.MiddleRight, Color.white);
    var le = lbl.GetComponent<LayoutElement>();
    if (le != null)
    {
      le.minWidth = 22f;
      le.preferredWidth = 24f;
      le.flexibleWidth = 0f;
    }

    return lbl;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyStationDockOffset(RailNetworkController controller, string stationId, Vector3 dockOffset)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateStationDockOffset(stationId, dockOffset);
    else
      RailSystemRPC.RequestUpdateStationDockOffset(stationId, dockOffset);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyStationDockYawOffset(RailNetworkController controller, string stationId,
    float dockYawOffsetDegrees)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateStationDockYawOffset(stationId, dockYawOffsetDegrees);
    else
      RailSystemRPC.RequestUpdateStationDockYawOffset(stationId, dockYawOffsetDegrees);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyCarDockOffset(RailNetworkController controller, string carId, Vector3 dockOffset)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateCarDockOffset(carId, dockOffset);
    else
      RailSystemRPC.RequestUpdateCarDockOffset(carId, dockOffset);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyCarAlignment(RailNetworkController controller, string carId, float yawSmoothing,
    int alignMode)
  {
    yawSmoothing = Mathf.Clamp(yawSmoothing, 0f, 5f);
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateCarAlignment(carId, yawSmoothing, alignMode);
    else
      RailSystemRPC.RequestUpdateCarAlignment(carId, yawSmoothing, alignMode);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyStationRename(RailNetworkController controller, VehicleStationData station, string newName)
  {
    var resolvedName = string.IsNullOrWhiteSpace(newName) ? station.StationId : newName.Trim();
    station.Name = resolvedName;
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_RenameStation(station.StationId, resolvedName);
    else
      RailSystemRPC.RequestRenameStation(station.StationId, resolvedName);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyCarRename(RailNetworkController controller, RailCarState car, string newName)
  {
    car.Name = newName;
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_RenameCar(car.CarId, newName);
    else
      RailSystemRPC.RequestRenameCar(car.CarId, newName);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static void ApplyCarSettings(RailNetworkController controller, string carId, float heightOffset,
    bool useMinHeight, float minHeight, bool disableDamageColliders)
  {
    if (ZNet.instance != null && ZNet.instance.IsServer())
      controller.Server_UpdateCarSettings(carId, heightOffset, useMinHeight, minHeight, disableDamageColliders);
    else
      RailSystemRPC.RequestUpdateCarSettings(carId, heightOffset, useMinHeight, minHeight, disableDamageColliders);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void ClearPendingScheduleOverride()
  {
    _pendingOverrideCarId = string.Empty;
    _pendingOverrideDestId = string.Empty;
    _pendingOverrideDestName = string.Empty;
    _pendingOverrideIsAuto = false;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private bool DispatchVehicleFromStationUI(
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
      {
        SetError(err);
        return false;
      }

      SetSaved($"dispatched={carName}, to={destStationName}");
      return true;
    }

    RailSystemRPC.RequestDispatch(carId, destStationId, isAutoDispatch);
    SetSaved($"dispatched={carName}, to={destStationName}");
    return true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private bool TryGetVehicleWorldPosition(RailCarState? car, RailNetworkGraph graph, out Vector3 position)
  {
    var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : DateTime.UtcNow.Ticks;
    return TryGetVehicleWorldPosition(car, graph, nowTicks, out position);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private bool TryGetVehicleWorldPosition(RailCarState? car, RailNetworkGraph graph, long currentTicks,
    out Vector3 position)
  {
    position = Vector3.zero;
    if (car == null) return false;

    var hasZdoPos = false;
    var zdoPos = Vector3.zero;
    if ((car.ZdoUserId != 0 || car.ZdoId != 0) && ZDOMan.instance != null)
    {
      var zdo = ZDOMan.instance.GetZDO(new ZDOID(car.ZdoUserId, car.ZdoId));
      if (zdo != null && zdo.IsValid())
      {
        hasZdoPos = true;
        zdoPos = zdo.GetPosition();
      }
    }

    var evaluator = !string.IsNullOrEmpty(car.CarId) ? GetOrCreateLivePositionEvaluator(car.CarId) : null;
    return RailUIPanelLogic.TryResolveVehicleWorldPosition(
      car,
      graph,
      currentTicks,
      hasZdoPos,
      zdoPos,
      evaluator,
      out position);
  }

  private static readonly Color ToastDefaultColor = new(1f, 0.9f, 0.45f, 1f);
  private static readonly Color ToastErrorColor = new(1f, 0.35f, 0.35f, 1f);
  private static readonly Color ToastSavedColor = new(0.45f, 1f, 0.55f, 1f);

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void SetStatus(string msg, Color? color = null)
  {
    _statusMessage = msg ?? string.Empty;
    if (_statusText != null)
    {
      _statusText.text = _statusMessage;
      _statusText.color = color ?? ToastDefaultColor;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void SetError(string message)
  {
    SetStatus(RailUIPanelLogic.FormatErrorToast(message), ToastErrorColor);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void SetSaved(string? debugFields = null)
  {
#if DEBUG
    const bool isDebug = true;
#else
    const bool isDebug = false;
#endif
    SetStatus(RailUIPanelLogic.FormatSavedToast(debugFields, isDebug), ToastSavedColor);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildUnregisteredStationTabContent(RailNetworkController controller)
  {
    if (_contentRoot == null) return;
    var isClient = ZNet.instance != null && !ZNet.instance.IsServer();
    var hasLocalStation = VehicleStationComponent.ActiveById.TryGetValue(_activeStationId, out var localComp) &&
                          localComp != null;

    var tabLabel = _activeStationTab switch
    {
      StationTab.Overview => ResolveText(ModTranslations.RailUI_TabOverview, "Overview"),
      StationTab.Vehicles => ResolveText(RailTranslations.RailUI_TabVehicles, "Vehicles"),
      StationTab.Schedules => ResolveText(RailTranslations.RailUI_TabSchedules, "Schedules"),
      StationTab.Routes => ResolveText(RailTranslations.RailUI_TabRoutes, "Routes"),
      StationTab.RailIds => ResolveText(RailTranslations.RailUI_TabRailIds, "Rail IDs"),
      StationTab.Builder => ResolveText(ModTranslations.RailUI_TabBuilder, "Builder"),
      StationTab.Map => ResolveText(RailTranslations.RailUI_TabMap, "Map"),
      _ => ResolveText(ModTranslations.RailUI_TabOverview, "Overview")
    };

    var bannerRow = CreateRow(_contentRoot);
    CreateLabel(bannerRow,
      string.Format(ResolveText(RailTranslations.RailUI_StationSyncPendingFormat, "Station Sync Pending ({0})"),
        _activeStationId), 15, TextAnchor.MiddleLeft,
      new Color(1f, 0.78f, 0.35f, 1f), true);
    RegisterFocusable(CreateButton(bannerRow,
      isClient
        ? ResolveText(RailTranslations.RailUI_RetrySyncRegisterButton, "Retry Sync / Register")
        : ResolveText(RailTranslations.RailUI_RegisterStationButton, "Register Station"), () =>
    {
      _nextMissingStationSyncTime = 0f;
      if (hasLocalStation && localComp != null)
      {
        var data = localComp.BuildStationDataFromScene();
        if (ZNet.instance != null && ZNet.instance.IsServer())
          controller.Server_RegisterStation(data, out _);
        else
          RailSystemRPC.RequestRegisterStation(data);
      }
      if (isClient)
      {
        ZdoWatchController.Instance?.RequestAllPersistentZdosFromServer();
        RailSystemRPC.RequestFullSync();
      }
      SetStatus(ResolveText(RailTranslations.RailUI_StatusRequestedStationSync,
        "Requested station registration and full rail network sync from server."));
      _needsRebuild = true;
    }, 185f));

    CreateLabel(_contentRoot,
      RailUIPanelLogic.FormatUnregisteredStationTabNotice(tabLabel, _activeStationId, isClient),
      13, TextAnchor.MiddleLeft, new Color(0.95f, 0.9f, 0.75f, 1f));

    if (_activeStationTab == StationTab.Overview)
    {
      var nameText = hasLocalStation && localComp != null
        ? localComp.StationName
        : ResolveText(RailTranslations.RailUI_UnknownValue, "(unknown)");
      var posText = hasLocalStation && localComp != null
        ? $"{localComp.transform.position.x:F0}, {localComp.transform.position.y:F0}, {localComp.transform.position.z:F0}"
        : ResolveText(RailTranslations.RailUI_UnavailableValue, "Unavailable");
      CreateLabel(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_LocalStationNameFormat, "Local Station Name: {0}"), nameText),
        14);
      CreateLabel(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_StationIdFormat, "Station ID: {0}"), _activeStationId), 13,
        TextAnchor.MiddleLeft,
        new Color(0.8f, 0.85f, 0.9f, 1f));
      CreateLabel(_contentRoot,
        string.Format(ResolveText(RailTranslations.RailUI_WorldPositionFormat, "World Position: {0}"), posText), 13,
        TextAnchor.MiddleLeft,
        new Color(0.8f, 0.85f, 0.9f, 1f));
      CreateLabel(_contentRoot,
        string.Format(
          ResolveText(RailTranslations.RailUI_SyncedSnapshotStateFormat,
            "Synced Snapshot State: {0} station(s), {1} vehicle(s) known locally."),
          controller.Simulation.Graph.Stations.Count, controller.Simulation.Cars.Count),
        13, TextAnchor.MiddleLeft, new Color(0.75f, 0.9f, 1f, 1f));
      return;
    }

    if (_activeStationTab == StationTab.Builder)
    {
      Zolantris.ModUtils.Interfaces.FabricationServiceRegistry.Current.BuildStationBuilderTab(
        _contentRoot,
        _activeStationId,
        () => _needsRebuild = true,
        msg => SetStatus(msg));
      return;
    }

    if (_activeStationTab == StationTab.RailIds)
    {
      var refPos = hasLocalStation && localComp != null
        ? localComp.transform.position
        : (Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero);
      BuildRailIdTableWidget(controller, refPos, null, string.Empty);
      return;
    }

    if (_activeStationTab == StationTab.Vehicles)
    {
      var refPos = hasLocalStation && localComp != null
        ? localComp.transform.position
        : (Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero);
      var graph = controller.Simulation.Graph;
      var allCars = new List<RailCarState>();
      foreach (var car in controller.Simulation.Cars.Values)
        if (car != null)
          allCars.Add(car);

      if (allCars.Count == 0)
      {
        CreateLabel(_contentRoot,
          ResolveText(RailTranslations.RailUI_NoVehiclesSyncedYet, "No vehicles have been synced from the server yet."),
          14);
        return;
      }

      CreateLabel(_contentRoot,
        ResolveText(RailTranslations.RailUI_KnownSnapshotVehiclesHeader,
          "Vehicles Known in Current Server Snapshot (Read-Only until station syncs):"), 14,
        TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange);
      for (var i = 0; i < allCars.Count; i++)
      {
        var car = allCars[i];
        var hasPos = TryGetVehicleWorldPosition(car, graph, out var carPos);
        var rel = RailUIPanelLogic.FormatRelativePosition(hasPos, refPos, carPos, "away");
        var status = RailUIPanelLogic.FormatVehicleStationLinkStatus(car, _activeStationId, graph);
        CreateLabel(_contentRoot, $"• {car.Name} | {rel} | {status}", 13);
      }
    }
  }

  internal static List<StationDockCandidate> BuildNonRailStationVehicleCandidates(VehicleStationData? station)
  {
    if (station == null) return new List<StationDockCandidate>();
    if (VehicleStationComponent.ActiveById.TryGetValue(station.StationId, out var stationComp) && stationComp != null)
    {
      return VehicleDockController.BuildStationVehicleCandidates(stationComp, DockingConfig.DockRangeMeters);
    }

    return VehicleDockController.BuildStationVehicleCandidates(
      station.StationId,
      station.Position + station.DockOffset,
      DockingConfig.DockRangeMeters);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildStationVehiclesTable(RailNetworkController controller, VehicleStationData station)
  {
    if (_contentRoot == null) return;

    var connected = controller.Simulation.GetConnectedCarsForStation(station.StationId);
    var connectedIds = new HashSet<string>(StringComparer.Ordinal);
    foreach (var car in connected) connectedIds.Add(car.CarId);
    var graph = controller.Simulation.Graph;
    var maxDockDist = RailConfig.MaxDockingDistance?.Value ?? 50f;
    var allCars = new List<RailCarState>();
    foreach (var car in controller.Simulation.Cars.Values)
    {
      if (car != null) allCars.Add(car);
    }

    var nonRailCandidates = BuildNonRailStationVehicleCandidates(station);
    var requireDockClamp = DockingConfig.IsDockClampRequiredOnVehicle;

    Transform? listRoot = null;
    void RenderVehicleRows()
    {
      if (listRoot == null) return;
      ClearChildren(listRoot);
      _liveEitrBindings.Clear();
      _livePositionBindings.Clear();

      var isAdmin = LocalAdminPermission.IsLocalPlayerAdmin(SynchronizationManagerAdminProvider.Instance);
      var rows = RailStationTableCore.BuildUnifiedVehicleRows(
        allCars,
        connectedIds,
        car => TryGetVehicleWorldPosition(car, graph, out var pos)
          ? Vector3.Distance(station.Position, pos)
          : (float?)null,
        car => RailUIPanelLogic.FormatVehicleTableStatus(car, station.StationId, graph),
        nonRailCandidates,
        _vehicleTableSearch,
        _vehicleTableSort,
        _vehicleTableAscending,
        _vehicleTableNetworkOnly,
        isAdmin);

      var header = CreateRow(listRoot);
      CreateLabel(header, ResolveText(RailTranslations.RailUI_ColVehicle, "Vehicle"), 13, TextAnchor.MiddleLeft,
        new Color(0.8f, 0.8f, 0.85f), true);
      CreateLabel(header, ResolveText(RailTranslations.RailUI_ColRelativePosition, "Relative Position"), 13,
        TextAnchor.MiddleLeft, new Color(0.8f, 0.8f, 0.85f), true);
      CreateLabel(header, ResolveText(RailTranslations.RailUI_ColStatus, "Status"), 13, TextAnchor.MiddleLeft,
        new Color(0.8f, 0.8f, 0.85f), true);
      CreateLabel(header, ResolveText(RailTranslations.RailUI_ColActions, "Actions"), 13, TextAnchor.MiddleLeft,
        new Color(0.8f, 0.8f, 0.85f), true);

      if (rows.Count == 0)
      {
        var emptyHint = _vehicleTableNetworkOnly && (allCars.Count > 0 || nonRailCandidates.Count > 0)
          ? ResolveText(RailTranslations.RailUI_NoVehiclesInCurrentNetwork,
            "No vehicles are linked to this station's current network. Switch to 'Network: All' to view or connect nearby unlinked vehicles.")
          : ResolveText(RailTranslations.RailUI_NoMatchingVehicles, "No vehicles match the current search/filter.");
        CreateLabel(listRoot, emptyHint, 14);
        return;
      }

      foreach (var entry in rows)
      {
        var row = CreateRow(listRoot);
        var rowLe = row.GetComponent<LayoutElement>();
        if (rowLe != null) rowLe.preferredHeight = RailUIPanelLogic.ButtonHeight + 12f;

        if (entry.IsRailVehicle && entry.RailCar != null)
        {
          var car = entry.RailCar;
          var hasPosition = TryGetVehicleWorldPosition(car, graph, out var carPos);
          var relative = RailUIPanelLogic.FormatRelativePosition(hasPosition, station.Position, carPos, "from station");
          var tableStatus = RailUIPanelLogic.FormatVehicleTableStatus(car, station.StationId, graph, richText: true);

          CreateLabel(row, $"{car.Name} [Rail]", 13);
          var positionLabel = CreateLabel(row, relative, 13);
          var statusLabel = CreateLabel(row, tableStatus, 13);
          statusLabel.supportRichText = true;
          statusLabel.fontSize = 13;
          statusLabel.lineSpacing = 0.9f;
          var statusLabelLe = statusLabel.GetComponent<LayoutElement>();
          if (statusLabelLe != null) statusLabelLe.preferredHeight = 36f;
          var carId = car.CarId;
          var carName = car.Name;
          _livePositionBindings.Add(new LivePositionBinding(
            positionLabel, carId, station.Position, "from station", statusLabel, station.StationId));

          if (RailUIPanelLogic.CanConnectVehicleToStation(car, station, hasPosition, carPos, maxDockDist, out _))
          {
            RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_DockHereButton, "Dock Here"), () =>
            {
              if (ZNet.instance != null && ZNet.instance.IsServer())
                controller.Server_DockCarToStation(carId, station.StationId);
              else
                RailSystemRPC.RequestDockCarToStation(carId, station.StationId);
              SetSaved($"docked={carName}, station={station.Name}");
            }, 95f));
          }

          RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_ScheduleButton, "Schedule"), () =>
          {
            SetActiveStationTab(StationTab.Schedules);
            _selectedScheduleCarId = carId;
            RebuildContent(true);
          }, 90f));
          RegisterFocusable(CreateButton(row, ResolveText(RailTranslations.RailUI_SendButton, "Send"), () =>
          {
            _stationSendPanelCarId = carId;
            _stationSendDestinationId = string.Empty;
            _stationSendSearch = string.Empty;
            RebuildContent(true);
          }, 70f));
        }
        else if (entry.DockVehicle != null)
        {
          var candidate = entry.DockVehicle;
          var relative = StationDockAlignmentCore.IsFinite(candidate.DistanceMeters)
            ? $"{candidate.DistanceMeters:F0}m from dock"
            : RailUIPanelLogic.FormatRelativePosition(
                true,
                station.Position,
                candidate.WorldPosition,
                "from dock");
          var tableStatus = RailUIPanelLogic.FormatStationDockVehicleStatus(candidate, richText: true, isAdmin: isAdmin);
          var variant = string.IsNullOrWhiteSpace(candidate.VariantLabel) ? "Vehicle" : candidate.VariantLabel;
          var vehicleId = candidate.VehiclePersistentId;
          var vehicleName = candidate.DisplayName;

          CreateLabel(row, $"{vehicleName} [{variant}]", 13);
          CreateLabel(row, relative, 13);
          var statusLabel = CreateLabel(row, tableStatus, 13);
          statusLabel.supportRichText = true;
          statusLabel.fontSize = 13;
          statusLabel.lineSpacing = 0.9f;
          var statusLabelLe = statusLabel.GetComponent<LayoutElement>();
          if (statusLabelLe != null) statusLabelLe.preferredHeight = 36f;

          if (candidate.IsDockedHere)
          {
            RegisterFocusable(CreateButton(
              row,
              ResolveText(ModTranslations.DockUI_UndockButton, "Undock"),
              () =>
              {
                if (VehicleDockController.TryUndockVehicleFromStation(vehicleId, out var errorReason))
                {
                  SetSaved($"undocked={vehicleName}, station={station.Name}");
                  _needsRebuild = true;
                }
                else
                {
                  SetError(errorReason);
                }
              },
              95f));
          }
          else if (StationDockQueryCore.CanStationDockCandidate(candidate, requireDockClamp))
          {
            RegisterFocusable(CreateButton(
              row,
              ResolveText(RailTranslations.RailUI_DockHereButton, "Dock Here"),
              () =>
              {
                if (VehicleDockController.TryDockVehicleAtStation(vehicleId, station.StationId, out var errorReason))
                {
                  SetSaved($"docked={vehicleName}, station={station.Name}");
                  _needsRebuild = true;
                }
                else
                {
                  SetError(errorReason);
                }
              },
              95f));
          }
        }
      }
    }

    var controls = CreateRow(_contentRoot);
    var search = CreateInputField(controls, _vehicleTableSearch,
      ResolveText(RailTranslations.RailUI_SearchVehiclesPlaceholder, "Search vehicles..."), val =>
    {
      _vehicleTableSearch = val ?? string.Empty;
      RenderVehicleRows();
      RefreshLayoutImmediate();
    });
    RegisterFocusable(search);
    RegisterFocusable(CreateButton(controls,
      string.Format(ResolveText(RailTranslations.RailUI_SortByFormat, "Sort: {0}"), _vehicleTableSort), () =>
    {
      _vehicleTableSort = _vehicleTableSort == RailStationTableSort.Distance
        ? RailStationTableSort.Name
        : RailStationTableSort.Distance;
      _needsRebuild = true;
    }, 130f));
    RegisterFocusable(CreateButton(controls,
      _vehicleTableAscending
        ? ResolveText(RailTranslations.RailUI_SortAsc, "ASC")
        : ResolveText(RailTranslations.RailUI_SortDesc, "DESC"), () =>
    {
      _vehicleTableAscending = !_vehicleTableAscending;
      _needsRebuild = true;
    }, 70f));
    RegisterFocusable(CreateButton(controls,
      _vehicleTableNetworkOnly
        ? ResolveText(RailTranslations.RailUI_NetworkCurrent, "Network: Current")
        : ResolveText(RailTranslations.RailUI_NetworkAll, "Network: All"), () =>
    {
      _vehicleTableNetworkOnly = !_vehicleTableNetworkOnly;
      _needsRebuild = true;
    }, 150f));

    listRoot = CreateVerticalContainer(_contentRoot, "VehicleTableResults");
    RenderVehicleRows();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void BuildStationSendDestinationPanel(RailNetworkController controller, VehicleStationData station)
  {
    if (_contentRoot == null) return;
    if (!controller.Simulation.TryGetCar(_stationSendPanelCarId, out var car) || car == null)
    {
      _stationSendPanelCarId = string.Empty;
      SetError(ResolveText(RailTranslations.RailUI_ErrorVehicleNoLongerExists, "Vehicle no longer exists."));
      _needsRebuild = true;
      return;
    }

    var header = CreateRow(_contentRoot);
    CreateLabel(header,
      string.Format(ResolveText(RailTranslations.RailUI_SendVehicleHeaderFormat, "Send {0} to station"), car.Name), 16,
      TextAnchor.MiddleLeft,
      GUIManager.Instance.ValheimOrange, true);
    RegisterFocusable(CreateButton(header, ResolveText(RailTranslations.RailUI_BackButton, "Back"), () =>
    {
      _stationSendPanelCarId = string.Empty;
      _stationSendDestinationId = string.Empty;
      RebuildContent(true);
    }, 90f));

    var eitrPrefix = ResolveText(RailTranslations.RailUI_EitrPrefix, "Eitr: ");
    var sendEitrLabel = CreateLabel(_contentRoot, $"{eitrPrefix}{RailUIPanelLogic.FormatVehicleEitrStatus(car)}", 13,
      TextAnchor.MiddleLeft, new Color(0.8f, 0.9f, 1f));
    _liveEitrBindings.Add(new LiveEitrBinding(
      sendEitrLabel,
      car.CarId,
      eitrPrefix,
      LiveEitrFormatMode.StationTableStatus));

    if (!string.IsNullOrEmpty(_stationSendDestinationId) &&
        controller.Simulation.Graph.TryGetStation(_stationSendDestinationId, out var pendingDest) &&
        pendingDest != null &&
        RailUIPanelLogic.HasActiveScheduleForOverride(car))
    {
      var confirmRow = CreateRow(_contentRoot);
      CreateLabel(confirmRow,
        string.Format(
          ResolveText(RailTranslations.RailUI_ConfirmDisableScheduleSendFormat,
            "Disable active schedule and send to {0}?"), pendingDest.Name), 13,
        TextAnchor.MiddleLeft, new Color(1f, 0.8f, 0.3f));
      RegisterFocusable(CreateButton(confirmRow,
        ResolveText(RailTranslations.RailUI_DisableAndSendButton, "Disable & Send"), () =>
      {
        if (RailUIPanelLogic.ApplyScheduleManualOverride(car) && car.Schedule != null)
        {
          if (ZNet.instance != null && ZNet.instance.IsServer())
            controller.Server_UpdateCarSchedule(car.CarId, car.Schedule);
          else
            RailSystemRPC.RequestUpdateCarSchedule(car.CarId, car.Schedule);
        }

        if (DispatchVehicleFromStationUI(controller, car.CarId, car.Name,
              pendingDest.StationId, pendingDest.Name, false))
        {
          _stationSendPanelCarId = string.Empty;
          _stationSendDestinationId = string.Empty;
          RebuildContent(true);
        }
      }, 150f));
    }

    var nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : 0L;
    var speed = RailConfig.DefaultRailSpeed?.Value ?? 12f;
    var dwell = RailConfig.StationDwellSeconds?.Value ?? 5f;
    var hasVehiclePos = TryGetVehicleWorldPosition(car, controller.Simulation.Graph, nowTicks, out var vehiclePos);
    var sendOptions = RailUIPanelLogic.BuildStationSendDestinationOptions(
      controller.Simulation,
      car,
      nowTicks,
      speed,
      dwell,
      hasVehiclePos ? vehiclePos : Vector3.zero,
      RailConfig.MaxDockingDistance?.Value ?? 50f);

    Transform? listRoot = null;
    void RenderDestinationRows()
    {
      if (listRoot == null) return;
      ClearChildren(listRoot);

      if (sendOptions.Count == 0)
      {
        CreateLabel(listRoot,
          ResolveText(RailTranslations.RailUI_NoReachableStationsInChain,
            "No reachable stations connected to this vehicle's current route chain."), 14);
        return;
      }

      var sorted = RailStationTableCore.FilterAndSort(
        sendOptions,
        _stationSendSearch,
        opt => opt.StationName,
        opt => opt.DistanceMeters,
        null,
        _stationSendSort,
        _stationSendAscending);
      if (sorted.Count == 0)
      {
        CreateLabel(listRoot,
          ResolveText(RailTranslations.RailUI_NoMatchingReachableStations,
            "No reachable stations match the current search."), 14);
        return;
      }

      foreach (var destination in sorted)
      {
        var row = CreateRow(listRoot);
        var isReturn = destination.IsReturnMidLine;
        var rowColor = isReturn ? new Color(0.55f, 0.9f, 1f, 1f) : Color.white;
        var nameLabel = isReturn
          ? string.Format(ResolveText(RailTranslations.RailUI_ReturnSuffixFormat, "{0} (Return)"),
            destination.StationName)
          : destination.StationName;
        var routeDetail = isReturn
          ? string.Format(ResolveText(RailTranslations.RailUI_ReturnRouteDetailFormat, "Return route, {0}m (~{1}s)"),
            destination.DistanceMeters.ToString("F0"), destination.EstimatedSeconds.ToString("F0"))
          : string.Format(ResolveText(RailTranslations.RailUI_HopRouteDetailFormat, "{0} hop, {1}m (~{2}s)"),
            destination.HopCount, destination.DistanceMeters.ToString("F0"),
            destination.EstimatedSeconds.ToString("F0"));
        CreateLabel(row, nameLabel, 13, TextAnchor.MiddleLeft, rowColor);
        CreateLabel(row, routeDetail, 13, TextAnchor.MiddleLeft, rowColor);
        var destinationId = destination.StationId;
        var destinationName = destination.StationName;
        var actionLabel = isReturn
          ? ResolveText(RailTranslations.RailUI_ReturnButton, "Return")
          : ResolveText(RailTranslations.RailUI_SendButton, "Send");
        RegisterFocusable(CreateButton(row, actionLabel, () =>
        {
          if (RailUIPanelLogic.HasActiveScheduleForOverride(car))
          {
            _stationSendDestinationId = destinationId;
            _needsRebuild = true;
            return;
          }

          if (DispatchVehicleFromStationUI(controller, car.CarId, car.Name,
                destinationId, destinationName, false))
          {
            _stationSendPanelCarId = string.Empty;
            _stationSendDestinationId = string.Empty;
            RebuildContent(true);
          }
        }, 90f));
      }
    }

    var controls = CreateRow(_contentRoot);
    var search = CreateInputField(controls, _stationSendSearch,
      ResolveText(RailTranslations.RailUI_SearchStationsShortPlaceholder, "Search stations..."), val =>
    {
      _stationSendSearch = val ?? string.Empty;
      RenderDestinationRows();
      RefreshLayoutImmediate();
    });
    RegisterFocusable(search);
    RegisterFocusable(CreateButton(controls,
      string.Format(ResolveText(RailTranslations.RailUI_SortOrderFormat, "Sort: {0} {1}"), _stationSendSort,
        _stationSendAscending ? "▲" : "▼"), () =>
    {
      var (nextSort, nextAsc) = RailStationTableCore.CycleDistanceOrNameSort(_stationSendSort, _stationSendAscending);
      _stationSendSort = nextSort;
      _stationSendAscending = nextAsc;
      _needsRebuild = true;
    }, 180f));
    RegisterFocusable(CreateButton(controls, ResolveText(RailTranslations.RailUI_PickOnMapButton, "Pick on Map"), () =>
    {
      OpenSendStationMapPicker(controller, car, station, sendOptions);
    }, 140f));

    listRoot = CreateVerticalContainer(_contentRoot, "SendStationResults");
    RenderDestinationRows();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void OpenSendStationMapPicker(
    RailNetworkController controller,
    RailCarState car,
    VehicleStationData station,
    IReadOnlyList<RailVehicleDestinationOption> sendOptions)
  {
    var allowedStationIds = RailUIPanelLogic.BuildSendMapPickerAllowedStationIds(
      sendOptions,
      station.StationId,
      out var allowPickingSourceStation);
    if (allowedStationIds.Count == 0)
    {
      SetError(ResolveText(RailTranslations.RailUI_ErrorNoReachableDestinations,
        "No reachable destination stations available for this vehicle."));
      return;
    }

    var overlay = GetOrCreateMapOverlay();
    var stationIdCopy = station.StationId;
    var carIdCopy = car.CarId;
    var headerTitle = string.Format(
      ResolveText(RailTranslations.RailUI_MapSelectDestinationHeaderFormat, "Rail Map — Select Destination for {0}"),
      car.Name);
    var hintText = ResolveText(RailTranslations.RailUI_MapSelectDestinationHint,
      "Click any reachable Station icon to send vehicle. Drag to pan, scroll to zoom. (ESC to cancel)");
    SuspendPanelForMap();
    var started = overlay.Open(
      RailInteractiveMapMode.PickStation,
      stationIdCopy,
      station.Position,
      pickedStationId =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Vehicles;
        _mode = PanelMode.Station;
        _stationSendPanelCarId = carIdCopy;
        ShowPanel();
        if (!controller.Simulation.TryGetCar(carIdCopy, out var pickedCar) || pickedCar == null)
        {
          _stationSendPanelCarId = string.Empty;
          _stationSendDestinationId = string.Empty;
          SetError(ResolveText(RailTranslations.RailUI_ErrorVehicleNoLongerExists, "Vehicle no longer exists."));
          RebuildContent(true);
          return;
        }

        if (!controller.Simulation.Graph.TryGetStation(pickedStationId, out var pickedDest) || pickedDest == null)
        {
          SetError(ResolveText(RailTranslations.RailUI_ErrorSelectedStationNoLongerExists,
            "Selected station no longer exists."));
          RebuildContent(true);
          return;
        }

        if (RailUIPanelLogic.HasActiveScheduleForOverride(pickedCar))
        {
          _stationSendDestinationId = pickedStationId;
          SetStatus(string.Format(
            ResolveText(RailTranslations.RailUI_StatusConfirmScheduleOverrideFormat,
              "Confirm schedule override to send {0} to {1}."), pickedCar.Name, pickedDest.Name));
          RebuildContent(true);
          return;
        }

        if (DispatchVehicleFromStationUI(controller, pickedCar.CarId, pickedCar.Name,
              pickedDest.StationId, pickedDest.Name, false))
        {
          _stationSendPanelCarId = string.Empty;
          _stationSendDestinationId = string.Empty;
        }

        RebuildContent(true);
      },
      null,
      () =>
      {
        _activeStationId = stationIdCopy;
        _activeStationTab = StationTab.Vehicles;
        _mode = PanelMode.Station;
        _stationSendPanelCarId = carIdCopy;
        ShowPanel();
        SetStatus(ResolveText(RailTranslations.RailUI_StatusMapSelectionCancelled,
          "Map station selection cancelled."));
      },
      allowedStationIds,
      allowPickingSourceStation,
      headerTitle,
      hintText);

    if (!started)
    {
      _activeStationId = stationIdCopy;
      _activeStationTab = StationTab.Vehicles;
      _mode = PanelMode.Station;
      _stationSendPanelCarId = carIdCopy;
      ShowPanel();
      SetError(ResolveText(RailTranslations.RailUI_ErrorMinimapNotReady, "Minimap is not ready yet."));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private void RegisterFocusable(Selectable selectable)
  {
    if (selectable == null) return;
    var colors = selectable.colors;
    colors.selectedColor = new Color(1f, 0.78f, 0.28f, 1f);
    colors.highlightedColor = new Color(1f, 0.85f, 0.45f, 1f);
    selectable.colors = colors;
    _focusables.Add(selectable);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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
    le.preferredHeight = RailUIPanelLogic.ButtonHeight + 4f;
    return row.transform;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static Button CreateButton(Transform parent, string label, Action onClick, float fixedWidth = 0f)
  {
    var btnGo = GUIManager.Instance.CreateButton(
      label,
      parent,
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      Vector2.zero,
      RailUIPanelLogic.ComputeButtonWidth(label, fixedWidth),
      RailUIPanelLogic.ButtonHeight);

    // Modern flat charcoal button styling matching Vehicle Panel (VehicleGuiWidgets).
    var btnImg = btnGo.GetComponent<Image>();
    if (btnImg != null)
    {
      btnImg.sprite = null;
      btnImg.color = new Color(0.22f, 0.19f, 0.17f, 0.96f);
    }

    var btnText = btnGo.GetComponentInChildren<Text>();
    if (btnText != null)
    {
      btnText.font = GUIManager.Instance.AveriaSerifBold;
      btnText.fontSize = RailUIPanelLogic.ButtonFontSize;
      btnText.color = Color.white;
    }

    var le = btnGo.GetComponent<LayoutElement>() ?? btnGo.AddComponent<LayoutElement>();
    var width = RailUIPanelLogic.ComputeButtonWidth(label, fixedWidth);
    le.minWidth = width;
    le.preferredWidth = width;
    le.minHeight = RailUIPanelLogic.ButtonHeight;
    le.preferredHeight = RailUIPanelLogic.ButtonHeight;
    le.flexibleWidth = 0f;

    var btn = btnGo.GetComponent<Button>();
    btn.onClick.AddListener(() => onClick());
    return btn;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

    if (RailConfig.RequireEitrForRemotePylonTowers?.Value ?? true)
    {
      var eitrPerPole = RailConfig.RemotePylonTowerEitrCost?.Value ?? 1;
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static string FormatRequirementsSummary(RequirementConfig[] requirements)
  {
    var freeText = ResolveText(RailTranslations.RailUI_CostFree, "Free");
    if (requirements == null || requirements.Length == 0) return freeText;
    var parts = new List<string>(requirements.Length);
    for (var i = 0; i < requirements.Length; i++)
    {
      var req = requirements[i];
      if (req == null || req.Amount <= 0 || string.IsNullOrEmpty(req.Item)) continue;
      parts.Add($"{req.Amount} {req.Item}");
    }

    return parts.Count > 0 ? string.Join(", ", parts) : freeText;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static bool TryConsumeRequirements(Player player, RequirementConfig[] requirements, out string missingSummary)
  {
    missingSummary = string.Empty;
    if (player.NoCostCheat() || requirements == null || requirements.Length == 0) return true;

    var inventory = player.GetInventory();
    if (inventory == null || ObjectDB.instance == null)
    {
      missingSummary = ResolveText(RailTranslations.RailUI_ErrorInventoryUnavailable, "Inventory unavailable");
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

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static float SampleRouteGroundHeight(float x, float z)
  {
    if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(new Vector3(x, 0f, z), out var loadedHeight))
      return loadedHeight;

    if (WorldGenerator.instance != null) return WorldGenerator.instance.GetHeight(x, z);

    if (ZoneSystem.instance != null) return ZoneSystem.instance.GetGroundHeight(new Vector3(x, 0f, z));

    return float.NaN;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; formatting, refresh rules, fingerprints, and live position resolution are covered by RailUIPanelLogicTests.")]
  private static List<Vector3> CollectOrderedWorldPylonTowers(Vector3 fromPos, Vector3 toPos)
  {
    var dir = toPos - fromPos;
    var lengthSq = Mathf.Max(0.01f, dir.sqrMagnitude);
    var scored = new List<(float proj, Vector3 pos)>();

    for (var i = 0; i < RailPylonTowerComponent.ActivePoles.Count; i++)
    {
      var pole = RailPylonTowerComponent.ActivePoles[i];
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
