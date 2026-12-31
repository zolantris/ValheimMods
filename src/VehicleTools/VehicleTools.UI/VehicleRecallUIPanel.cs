using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Recall;
using ValheimVehicles.UI;
using VehicleTools.Components;
using VehicleTools.Config;
using VehicleTools.Controllers;
using VehicleTools.Integrations;
using VehicleTools.RPC;
using VehicleTools.Services;
using ZdoWatcher;
using Zolantris.ModUtils;

namespace VehicleTools.UI;

/// <summary>
/// Dedicated interactive map + searchable/sortable sidebar panel for the Vehicle Recall Tool.
/// Renders Valheim's terrain texture independently via <see cref="InteractiveWorldMapViewport"/>
/// (never opens the shared vanilla world map), showing only vehicles bound/discovered on the
/// player's Recall Tool across the entire world map.
/// Reuses <see cref="VehicleGuiListComponent"/>, <see cref="GuiListState"/>, and <see cref="RecallVehicleListCore"/>.
/// Default sort: Distance ASC (closest first).
/// </summary>
public class VehicleRecallUIPanel : MonoBehaviour
{
  private static VehicleRecallUIPanel? _instance;

  internal static readonly Vector2 DefaultPanelSize = new(1320f, 800f);
  internal static readonly Vector2 MinPanelSize = new(760f, 520f);
  internal static readonly Vector2 MaxPanelSize = new(1800f, 1040f);
  private const float SidebarWidth = 430f;

  private readonly GuiListState _listState = new();
  private readonly List<RecallVehicleListEntry> _entries = new();
  private readonly Dictionary<int, RecallVehicleStatus> _liveStatuses = new();
  private readonly List<VehicleRecallBeaconComponent> _standaloneBeaconsBuffer = new();
  private readonly Dictionary<int, Vector3> _liveStandaloneBeaconPositions = new();
  private ItemDrop.ItemData? _activeToolItem;
  private RecallListSortField _sortField = RecallListSortField.Distance;
  private int _selectedVehicleId;
  private bool _hasUserNavigatedMap;
  private bool _isOpen;
  private string _statusMessage = string.Empty;
  private bool _statusIsError;

  private GameObject? _canvasRoot;
  private GameObject? _panelRoot;
  private Text? _toolSummaryText;
  private Transform? _controlsHost;
  private Transform? _rowsRoot;
  private Transform? _selectedBarRoot;
  private InputField? _renameInput;
  private GameObject? _splitContent;
  private GameObject? _settingsPopup;
  private bool _isSettingsOpen;
  private Image? _vfxColorSwatch;
  private InputField? _vfxColorHexInput;
  private Dropdown? _vfxAnimationDropdown;
  private Text? _statusText;

  private static readonly RecallTeleportAnimationSet[] TeleportAnimationOptions =
  {
    RecallTeleportAnimationSet.RisingRings,
    RecallTeleportAnimationSet.HelixSpiral,
    RecallTeleportAnimationSet.LightningPillar,
    RecallTeleportAnimationSet.OrbitalSwirl,
    RecallTeleportAnimationSet.None
  };
  private InteractiveWorldMapViewport? _mapViewport;
  private bool _inputBlocked;

  public static bool IsAnyOpen => _instance != null && _instance._isOpen;

  public bool IsOpen => _isOpen;
  public bool IsSettingsOpen => _isSettingsOpen;
  public GuiListState ListState => _listState;
  public RecallListSortField SortField => _sortField;
  public int SelectedVehicleId => _selectedVehicleId;
  public InteractiveWorldMapViewport? MapViewport => _mapViewport;
  public string StatusMessage => _statusMessage;
  public bool StatusIsError => _statusIsError;

  public static VehicleRecallUIPanel EnsureInstance()
  {
    if (_instance != null) return _instance;
    var go = new GameObject("ValheimVehicles_VehicleRecallUIPanel");
    DontDestroyOnLoad(go);
    _instance = go.AddComponent<VehicleRecallUIPanel>();
    return _instance;
  }

  public void Open(ItemDrop.ItemData? toolItem)
  {
    _activeToolItem = toolItem;
    _isOpen = true;
    _sortField = RecallListSortField.Distance;
    _listState.Reset(sortAscending: true);
    _hasUserNavigatedMap = false;
    _statusMessage = string.Empty;
    _statusIsError = false;
    SetSettingsOpen(false);

    VehicleDiscoveryService.MigrateLegacyPlayerData(Player.m_localPlayer, toolItem);
    var initialBinding = toolItem != null && toolItem.m_customData != null
      ? RecallItemDataCodec.ReadForWorld(toolItem.m_customData, VehicleDiscoveryService.ResolveWorldKey())
      : new RecallBindingState();
    _selectedVehicleId = initialBinding.IsBound ? initialBinding.VehiclePersistentId : 0;

    EnsureBuilt();
    if (_canvasRoot != null)
    {
      _canvasRoot.SetActive(true);
    }

    if (_panelRoot != null)
    {
      _panelRoot.SetActive(true);
    }

    SetInputBlocked(true);

    if (_mapViewport != null)
    {
      var localPlayer = Player.m_localPlayer;
      var centerPos = localPlayer != null ? localPlayer.transform.position : Vector3.zero;
      _mapViewport.PrepareForOpen(centerPos);
    }

    VehicleRecallRPC.OnDiscoveredStatusReceived -= HandleDiscoveredStatusReply;
    VehicleRecallRPC.OnDiscoveredStatusReceived += HandleDiscoveredStatusReply;
    RefreshList();
    RebuildVisualControls();
    if (!_hasUserNavigatedMap)
    {
      FitAllVehiclesOnMap();
    }

    RenderVisualState();
  }

  public void Close()
  {
    _isOpen = false;
    _activeToolItem = null;
    _selectedVehicleId = 0;
    _renameInput = null;
    _hasUserNavigatedMap = false;
    _listState.Reset(sortAscending: true);
    SetSettingsOpen(false);
    VehicleRecallRPC.OnDiscoveredStatusReceived -= HandleDiscoveredStatusReply;

    if (_panelRoot != null)
    {
      _panelRoot.SetActive(false);
    }

    if (_canvasRoot != null)
    {
      _canvasRoot.SetActive(false);
    }

    SetInputBlocked(false);
  }

  private void Update()
  {
    if (!_isOpen) return;
    if (_renameInput != null && _renameInput.isFocused) return;
    if (Input.GetKeyDown(KeyCode.Escape) || ZInput.GetButtonDown("JoyButtonB"))
    {
      Close();
    }
  }

  public void SetSearchQuery(string query)
  {
    _listState.SetSearchQuery(query ?? string.Empty);
    RenderVisualRows();
    RenderMapPins();
  }

  public void ToggleSortField()
  {
    _sortField = _sortField == RecallListSortField.Distance
      ? RecallListSortField.Name
      : RecallListSortField.Distance;
    RebuildVisualControls();
    RenderVisualRows();
    RenderMapPins();
  }

  public void ToggleSortDirection()
  {
    _listState.ToggleSortDirection();
    RenderVisualRows();
    RenderMapPins();
  }

  public void SelectVehicle(int vehiclePersistentId, bool centerOnMap = true)
  {
    _selectedVehicleId = vehiclePersistentId;
    if (centerOnMap && _mapViewport != null)
    {
      var entry = FindEntryById(vehiclePersistentId);
      if (entry != null && entry.HasWorldPosition)
      {
        _hasUserNavigatedMap = true;
        _mapViewport.CenterOnWorldPosition(entry.WorldPosition);
      }
    }

    RenderVisualRows();
    RenderMapPins();
    RenderSelectedActionBar();
  }

  public void HandleMapPinClicked(int vehiclePersistentId)
  {
    if (_selectedVehicleId == vehiclePersistentId)
    {
      RecallToVehicle(vehiclePersistentId);
      return;
    }

    SelectVehicle(vehiclePersistentId, centerOnMap: false);
  }

  public void FitAllVehiclesOnMap()
  {
    if (_mapViewport == null) return;
    var visible = GetVisibleEntries();
    var positions = new List<Vector3>(visible.Count + 1);
    for (var i = 0; i < visible.Count; i++)
    {
      if (visible[i].HasWorldPosition)
      {
        positions.Add(visible[i].WorldPosition);
      }
    }

    var localPlayer = Player.m_localPlayer;
    var playerPos = localPlayer != null ? localPlayer.transform.position : Vector3.zero;
    if (localPlayer != null)
    {
      positions.Add(playerPos);
    }

    _mapViewport.FitWorldPositions(positions, playerPos, defaultZoom: 0.25f, minFitZoom: 0.08f, paddingFactor: 1.35f);
  }

  public void CenterMapOnPlayer()
  {
    if (_mapViewport == null) return;
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null) return;
    _hasUserNavigatedMap = true;
    _mapViewport.CenterOnWorldPosition(localPlayer.transform.position);
  }

  public void ZoomMapIn()
  {
    if (_mapViewport == null) return;
    _mapViewport.ZoomIn();
  }

  public void ZoomMapOut()
  {
    if (_mapViewport == null) return;
    _mapViewport.ZoomOut();
  }

  public List<RecallVehicleListEntry> GetVisibleEntries()
  {
    return RecallVehicleListCore.FilterAndSort(
      _entries,
      _listState.SearchQuery,
      _sortField,
      _listState.SortAscending);
  }

  public void RefreshList()
  {
    var player = Player.m_localPlayer;
    if (player == null)
    {
      RenderVisualState();
      return;
    }

    var records = VehicleDiscoveryService.Load(_activeToolItem);
    EnsureBoundVehicleInRecords(records);
    RefreshLiveStandaloneBeaconPositions();
    var ids = new List<int>(records.Count);
    for (var i = 0; i < records.Count; i++)
    {
      ids.Add(records[i].VehiclePersistentId);
    }

    RebuildEntries(player, records);
    RenderVisualState();
    if (ids.Count > 0)
    {
      VehicleRecallRPC.RequestDiscoveredStatus(ids);
    }
  }

  public void HandleDiscoveredStatusReply(List<RecallVehicleStatus> statuses)
  {
    _liveStatuses.Clear();
    if (statuses != null)
    {
      for (var i = 0; i < statuses.Count; i++)
      {
        var s = statuses[i];
        _liveStatuses[s.VehiclePersistentId] = s;
      }
    }

    var player = Player.m_localPlayer;
    if (player != null)
    {
      var records = VehicleDiscoveryService.Load(_activeToolItem);
      EnsureBoundVehicleInRecords(records);
      RefreshLiveStandaloneBeaconPositions();
      RebuildEntries(player, records);
    }

    if (!_hasUserNavigatedMap)
    {
      FitAllVehiclesOnMap();
    }

    RenderVisualState();
  }

  public void RecallToVehicle(int vehiclePersistentId)
  {
    var player = Player.m_localPlayer;
    if (player == null || _activeToolItem == null)
    {
      SetStatus(ToolsTranslations.Recall_ErrorInvalidItem, true);
      return;
    }

    var tool = _activeToolItem;
    if (_liveStatuses.TryGetValue(vehiclePersistentId, out var status))
    {
      if (!status.Exists)
      {
        SetStatus(ToolsTranslations.Recall_ErrorVehicleNotFound, true);
        return;
      }

      var requireBeacon = RecallConfig.RequireBeaconOnVehicleToRecall == null ||
                          RecallConfig.RequireBeaconOnVehicleToRecall.Value;
      if (requireBeacon && !status.HasActiveBeacon)
      {
        SetStatus(ToolsTranslations.Recall_ErrorNoBeacon, true);
        return;
      }

      VehicleRecallController.BindToolToVehicle(
        tool,
        vehiclePersistentId,
        status.CurrentEpoch,
        status.LiveName,
        status.LiveVariant,
        player);
    }
    else
    {
      var records = VehicleDiscoveryService.Load(tool);
      DiscoveredVehicleRecord? found = null;
      for (var i = 0; i < records.Count; i++)
      {
        if (records[i].VehiclePersistentId == vehiclePersistentId)
        {
          found = records[i];
          break;
        }
      }

      if (found == null)
      {
        SetStatus(ToolsTranslations.Recall_ErrorVehicleNotFound, true);
        return;
      }

      VehicleRecallController.BindToolToVehicle(
        tool,
        vehiclePersistentId,
        found.DiscoveredEpoch,
        found.LastKnownName,
        found.VehicleVariant,
        player);
    }

    if (!VehicleRecallController.TryValidateBeforeChannel(
          player,
          tool,
          out var reason,
          out var dist,
          out var maxDist,
          out var currentCharge,
          out var requiredCharge,
          out var cooldownRemaining,
          out _))
    {
      SetStatus(
        VehicleRecallController.FormatFailureReason(reason, dist, maxDist, currentCharge, requiredCharge, cooldownRemaining),
        true);
      return;
    }

    Close();
    VehicleRecallController.HandleToolUse(player, tool, openUiInstead: false);
  }

  public void BindSelectedVehicle(int vehiclePersistentId)
  {
    if (_activeToolItem == null)
    {
      SetStatus(ToolsTranslations.Recall_ErrorInvalidItem, true);
      return;
    }

    if (!_liveStatuses.TryGetValue(vehiclePersistentId, out var status) || !status.Exists)
    {
      SetStatus(ToolsTranslations.Recall_ErrorVehicleNotFound, true);
      return;
    }

    var requireBeacon = RecallConfig.RequireBeaconOnVehicleToBind == null ||
                        RecallConfig.RequireBeaconOnVehicleToBind.Value;
    if (requireBeacon && !status.HasActiveBeacon)
    {
      SetStatus(ToolsTranslations.Recall_ErrorNoBeacon, true);
      return;
    }

    VehicleRecallController.BindToolToVehicle(
      _activeToolItem,
      vehiclePersistentId,
      status.CurrentEpoch,
      status.LiveName,
      status.LiveVariant,
      Player.m_localPlayer);

    _selectedVehicleId = vehiclePersistentId;
    SetStatus(ToolsTranslations.Recall_StatusSaved, false);
    var player = Player.m_localPlayer;
    if (player != null)
    {
      var records = VehicleDiscoveryService.Load(_activeToolItem);
      EnsureBoundVehicleInRecords(records);
      RefreshLiveStandaloneBeaconPositions();
      RebuildEntries(player, records);
    }

    RenderVisualState();
  }

  public void ChargeFromNearbyNetwork()
  {
    var player = Player.m_localPlayer;
    if (player == null || _activeToolItem == null)
    {
      SetStatus(ToolsTranslations.Recall_ErrorInvalidItem, true);
      return;
    }

    var result = VehicleRecallController.ChargeToolFromNearestNetwork(_activeToolItem, player.transform.position);
    SetStatus(result.Message, !result.Success);
    RenderVisualState();
  }

  public void PruneVehicleEntry(int vehiclePersistentId)
  {
    var player = Player.m_localPlayer;
    if (player == null) return;
    VehicleDiscoveryService.PruneDiscovery(_activeToolItem, vehiclePersistentId);
    _liveStatuses.Remove(vehiclePersistentId);
    if (_selectedVehicleId == vehiclePersistentId)
    {
      _selectedVehicleId = 0;
    }

    var records = VehicleDiscoveryService.Load(_activeToolItem);
    EnsureBoundVehicleInRecords(records);
    RebuildEntries(player, records);
    SetStatus(ToolsTranslations.Recall_StatusSaved, false);
    RenderVisualState();
  }

  public void RenameAnchor(int vehiclePersistentId, string? newName)
  {
    if (vehiclePersistentId == 0)
    {
      SetStatus(ToolsTranslations.Recall_ErrorVehicleNotFound, true);
      return;
    }

    var sanitized = RecallVehicleListCore.SanitizeAnchorName(newName);
    VehicleRecallRPC.RequestRenameAnchor(vehiclePersistentId, sanitized);

    var entry = FindEntryById(vehiclePersistentId);
    var variant = entry != null && !string.IsNullOrEmpty(entry.Variant) ? entry.Variant : "Beacon";
    var fallbackName = variant == "Beacon"
      ? $"{ToolsTranslations.RecallBeacon_Name} #{vehiclePersistentId}"
      : $"{variant} #{vehiclePersistentId}";
    var effectiveName = !string.IsNullOrEmpty(sanitized) ? sanitized : fallbackName;

    var localZdo = ZdoWatchController.Instance != null
      ? ZdoWatchController.Instance.GetZdo(vehiclePersistentId)
      : null;
    if (localZdo != null && localZdo.IsValid() && (ZNet.instance == null || ZNet.instance.IsServer() || localZdo.IsOwner()))
    {
      localZdo.Set(RecallConstants.ZdoVehicleNameKey, sanitized);
    }

    if (_liveStatuses.TryGetValue(vehiclePersistentId, out var status))
    {
      status.LiveName = effectiveName;
    }

    var player = Player.m_localPlayer;
    if (player != null)
    {
      var records = VehicleDiscoveryService.Load(_activeToolItem);
      EnsureBoundVehicleInRecords(records);
      RefreshLiveStandaloneBeaconPositions();
      var epoch = status != null && status.CurrentEpoch > 0 ? status.CurrentEpoch : RecallConstants.DefaultRecallEpoch;
      var updated = false;
      for (var i = 0; i < records.Count; i++)
      {
        if (records[i].VehiclePersistentId == vehiclePersistentId)
        {
          records[i].LastKnownName = effectiveName;
          updated = true;
          break;
        }
      }

      if (updated)
      {
        VehicleDiscoveryService.Save(_activeToolItem, records);
      }
      else
      {
        VehicleDiscoveryService.RecordDiscovery(_activeToolItem, vehiclePersistentId, epoch, effectiveName, variant);
        records.Add(new DiscoveredVehicleRecord
        {
          VehiclePersistentId = vehiclePersistentId,
          DiscoveredEpoch = epoch,
          LastKnownName = effectiveName,
          VehicleVariant = variant
        });
      }

      RebuildEntries(player, records);
    }

    SetStatus(ToolsTranslations.Recall_StatusRenamed, false);
    RenderVisualState();
  }

  private RecallVehicleListEntry? FindEntryById(int vehiclePersistentId)
  {
    for (var i = 0; i < _entries.Count; i++)
    {
      if (_entries[i].VehiclePersistentId == vehiclePersistentId)
      {
        return _entries[i];
      }
    }

    return null;
  }

  private void EnsureBoundVehicleInRecords(List<DiscoveredVehicleRecord> records)
  {
    if (_activeToolItem == null || _activeToolItem.m_customData == null) return;
    var binding = RecallItemDataCodec.ReadForWorld(_activeToolItem.m_customData, VehicleDiscoveryService.ResolveWorldKey());
    if (!binding.IsBound) return;

    for (var i = 0; i < records.Count; i++)
    {
      if (records[i].VehiclePersistentId == binding.VehiclePersistentId) return;
    }

    records.Add(new DiscoveredVehicleRecord
    {
      VehiclePersistentId = binding.VehiclePersistentId,
      DiscoveredEpoch = binding.RecallEpoch,
      LastKnownName = string.IsNullOrEmpty(binding.VehicleName) ? $"Vehicle #{binding.VehiclePersistentId}" : binding.VehicleName,
      VehicleVariant = string.IsNullOrEmpty(binding.VehicleVariant) ? "Water" : binding.VehicleVariant
    });
  }

  /// <summary>
  /// Refreshes live world positions for active standalone beacons so already-paired entries show
  /// up-to-date distances. Critical invariant: never auto-discover or bind beacons from proximity.
  /// </summary>
  private void RefreshLiveStandaloneBeaconPositions()
  {
    _liveStandaloneBeaconPositions.Clear();
    VehicleRecallBeaconComponent.CollectActiveStandaloneBeacons(_standaloneBeaconsBuffer);
    for (var i = 0; i < _standaloneBeaconsBuffer.Count; i++)
    {
      var beacon = _standaloneBeaconsBuffer[i];
      if (beacon == null) continue;

      var anchorId = beacon.EnsureAnchorPersistentId();
      if (anchorId == 0) continue;

      var beaconTransform = beacon.transform;
      if (beaconTransform != null)
      {
        _liveStandaloneBeaconPositions[anchorId] = beaconTransform.position;
      }
    }
  }

  private void RebuildEntries(Player player, List<DiscoveredVehicleRecord> records)
  {
    _entries.Clear();
    var binding = _activeToolItem != null
      ? RecallItemDataCodec.ReadForWorld(_activeToolItem.m_customData, VehicleDiscoveryService.ResolveWorldKey())
      : new RecallBindingState();
    var quality = _activeToolItem != null ? _activeToolItem.m_quality : 1;
    var maxDistance = VehicleRecallController.GetEffectiveMaxDistance(quality);
    var requireBeacon = RecallConfig.RequireBeaconOnVehicleToBind == null ||
                        RecallConfig.RequireBeaconOnVehicleToBind.Value;

    for (var i = 0; i < records.Count; i++)
    {
      var rec = records[i];
      _liveStatuses.TryGetValue(rec.VehiclePersistentId, out var status);
      var eligibility = status != null
        ? RecallValidationCore.ClassifyDiscoveryStatus(rec, status, requireBeacon)
        : RecallEligibilityStatus.Eligible;

      var hasPos = false;
      var worldPos = Vector3.zero;
      float distance;
      if (status != null && status.Exists)
      {
        hasPos = true;
        worldPos = status.WorldPosition;
        distance = Vector3.Distance(player.transform.position, worldPos);
      }
      else
      {
        var localZdo = ZdoWatchController.Instance != null
          ? ZdoWatchController.Instance.GetZdo(rec.VehiclePersistentId)
          : null;
        if (localZdo != null && localZdo.IsValid())
        {
          hasPos = true;
          worldPos = localZdo.GetPosition();
          distance = Vector3.Distance(player.transform.position, worldPos);
        }
        else if (_liveStandaloneBeaconPositions.TryGetValue(rec.VehiclePersistentId, out var beaconPos))
        {
          hasPos = true;
          worldPos = beaconPos;
          distance = Vector3.Distance(player.transform.position, worldPos);
        }
        else
        {
          distance = 0f;
        }
      }

      _entries.Add(new RecallVehicleListEntry
      {
        VehiclePersistentId = rec.VehiclePersistentId,
        DisplayName = status != null && !string.IsNullOrEmpty(status.LiveName)
          ? status.LiveName
          : rec.LastKnownName,
        Variant = status != null && !string.IsNullOrEmpty(status.LiveVariant)
          ? status.LiveVariant
          : rec.VehicleVariant,
        DistanceMeters = distance,
        EstimatedEnergyCost = VehicleRecallController.ComputeRecallEnergyCost(distance, quality),
        IsSelected = binding.VehiclePersistentId == rec.VehiclePersistentId,
        IsOutOfRange = !float.IsPositiveInfinity(maxDistance) && distance > maxDistance,
        IsLockedByFabricationOrScrap = status != null && status.IsLockedByFabricationOrScrap,
        Eligibility = eligibility,
        WorldPosition = worldPos,
        HasWorldPosition = hasPos
      });
    }
  }

  private void SetStatus(string message, bool isError)
  {
    _statusMessage = message ?? string.Empty;
    _statusIsError = isError;
    UpdateStatusVisual();
  }

  private void EnsureBuilt()
  {
    if (_panelRoot != null || GUIManager.Instance == null) return;

    _canvasRoot = new GameObject("ValheimVehicles_RecallMapCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
    DontDestroyOnLoad(_canvasRoot);
    var canvas = _canvasRoot.GetComponent<Canvas>();
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    canvas.sortingOrder = 510;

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
      DefaultPanelSize.x,
      DefaultPanelSize.y,
      false);
    _panelRoot.name = "ValheimVehicles_RecallConfiguratorRoot";
    var rootRt = (RectTransform)_panelRoot.transform;
    var rootImage = _panelRoot.GetComponent<Image>();
    if (rootImage != null)
    {
      rootImage.color = new Color(0.16f, 0.15f, 0.14f, 0.98f);
    }

    var container = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup));
    container.transform.SetParent(_panelRoot.transform, false);
    var containerRect = (RectTransform)container.transform;
    containerRect.anchorMin = Vector2.zero;
    containerRect.anchorMax = Vector2.one;
    containerRect.offsetMin = new Vector2(16f, 12f);
    containerRect.offsetMax = new Vector2(-16f, -12f);

    var vlg = container.GetComponent<VerticalLayoutGroup>();
    vlg.spacing = 8f;
    vlg.childAlignment = TextAnchor.UpperCenter;
    vlg.childControlWidth = true;
    vlg.childControlHeight = true;
    vlg.childForceExpandWidth = true;
    vlg.childForceExpandHeight = false;

    // Header bar (draggable)
    var headerRow = VehicleGuiListComponent.CreateHorizontalRow(container.transform, 42f);
    PanelDragHandle.Attach(headerRow.gameObject, rootRt);

    var title = CreateLabel(headerRow, ToolsTranslations.RecallUI_Title, 20, GUIManager.Instance.ValheimOrange, TextAnchor.MiddleLeft, 38f, bold: true);
    title.name = "Title";
    title.raycastTarget = false;
    var titleLe = title.GetComponent<LayoutElement>();
    if (titleLe != null)
    {
      titleLe.minWidth = 180f;
      titleLe.flexibleWidth = 0f;
    }

    _toolSummaryText = CreateLabel(headerRow, string.Empty, 14, Color.white, TextAnchor.MiddleLeft, 38f, bold: false);
    _toolSummaryText.raycastTarget = false;
    var summaryLe = _toolSummaryText.GetComponent<LayoutElement>();
    if (summaryLe != null) summaryLe.flexibleWidth = 1f;

    CreateActionButton(headerRow, "+", 38f, ZoomMapIn);
    CreateActionButton(headerRow, "-", 38f, ZoomMapOut);
    CreateActionButton(headerRow, "⚙", 42f, ToggleSettings);
    CreateActionButton(headerRow, ToolsTranslations.RecallUI_FitAll, 80f, FitAllVehiclesOnMap);
    CreateActionButton(headerRow, ToolsTranslations.RecallUI_CenterMe, 56f, CenterMapOnPlayer);
    CreateActionButton(headerRow, ToolsTranslations.RecallUI_Close, 76f, Close);

    // Split Main Area: Left sidebar list + Right interactive map
    var splitGo = new GameObject("SplitContent", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    splitGo.transform.SetParent(container.transform, false);
    _splitContent = splitGo;
    var splitHlg = splitGo.GetComponent<HorizontalLayoutGroup>();
    splitHlg.spacing = 10f;
    splitHlg.childAlignment = TextAnchor.UpperLeft;
    splitHlg.childControlWidth = true;
    splitHlg.childControlHeight = true;
    splitHlg.childForceExpandWidth = false;
    splitHlg.childForceExpandHeight = true;
    var splitLe = splitGo.GetComponent<LayoutElement>();
    splitLe.flexibleWidth = 1f;
    splitLe.flexibleHeight = 1f;
    splitLe.minHeight = 320f;

    // Left Sidebar
    var sidebarGo = new GameObject("Sidebar", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    sidebarGo.transform.SetParent(splitGo.transform, false);
    var sidebarVlg = sidebarGo.GetComponent<VerticalLayoutGroup>();
    sidebarVlg.spacing = 6f;
    sidebarVlg.childAlignment = TextAnchor.UpperCenter;
    sidebarVlg.childControlWidth = true;
    sidebarVlg.childControlHeight = true;
    sidebarVlg.childForceExpandWidth = true;
    sidebarVlg.childForceExpandHeight = false;
    var sidebarLe = sidebarGo.GetComponent<LayoutElement>();
    sidebarLe.minWidth = SidebarWidth;
    sidebarLe.preferredWidth = SidebarWidth;
    sidebarLe.flexibleWidth = 0f;
    sidebarLe.flexibleHeight = 1f;

    var controlsHostGo = new GameObject("ControlsHost", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    controlsHostGo.transform.SetParent(sidebarGo.transform, false);
    var controlsLayout = controlsHostGo.GetComponent<LayoutElement>();
    controlsLayout.minHeight = 40f;
    controlsLayout.preferredHeight = 40f;
    controlsLayout.flexibleHeight = 0f;
    _controlsHost = controlsHostGo.transform;

    // Scrollable list area
    var scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
    scrollGo.transform.SetParent(sidebarGo.transform, false);
    scrollGo.GetComponent<Image>().color = new Color(0.08f, 0.10f, 0.14f, 0.78f);
    var scrollLe = scrollGo.GetComponent<LayoutElement>();
    scrollLe.minHeight = 200f;
    scrollLe.flexibleHeight = 1f;
    scrollLe.flexibleWidth = 1f;

    var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
    viewportGo.transform.SetParent(scrollGo.transform, false);
    var viewportRect = (RectTransform)viewportGo.transform;
    viewportRect.anchorMin = Vector2.zero;
    viewportRect.anchorMax = Vector2.one;
    viewportRect.offsetMin = new Vector2(6f, 6f);
    viewportRect.offsetMax = new Vector2(-6f, -6f);

    var contentGo = new GameObject("Rows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
    contentGo.transform.SetParent(viewportGo.transform, false);
    var contentRect = (RectTransform)contentGo.transform;
    contentRect.anchorMin = new Vector2(0f, 1f);
    contentRect.anchorMax = new Vector2(1f, 1f);
    contentRect.pivot = new Vector2(0.5f, 1f);
    contentRect.offsetMin = Vector2.zero;
    contentRect.offsetMax = Vector2.zero;

    var rowsVlg = contentGo.GetComponent<VerticalLayoutGroup>();
    rowsVlg.spacing = 6f;
    rowsVlg.childAlignment = TextAnchor.UpperCenter;
    rowsVlg.childControlWidth = true;
    rowsVlg.childControlHeight = true;
    rowsVlg.childForceExpandWidth = true;
    rowsVlg.childForceExpandHeight = false;

    var fitter = contentGo.GetComponent<ContentSizeFitter>();
    fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

    var scrollRect = scrollGo.GetComponent<ScrollRect>();
    scrollRect.viewport = viewportRect;
    scrollRect.content = contentRect;
    scrollRect.horizontal = false;
    scrollRect.vertical = true;
    scrollRect.scrollSensitivity = 24f;
    _rowsRoot = contentGo.transform;

    // Sidebar bottom action row
    var sidebarActions = VehicleGuiListComponent.CreateHorizontalRow(sidebarGo.transform, 40f);
    CreateActionButton(sidebarActions, ToolsTranslations.RecallUI_Charge, 120f, ChargeFromNearbyNetwork);
    CreateActionButton(sidebarActions, ToolsTranslations.RecallUI_Refresh, 110f, RefreshList);
    VehicleGuiListComponent.AddActionSpacer(sidebarActions);

    // Right Interactive Map Area
    var mapColGo = new GameObject("MapColumn", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    mapColGo.transform.SetParent(splitGo.transform, false);
    var mapColVlg = mapColGo.GetComponent<VerticalLayoutGroup>();
    mapColVlg.spacing = 6f;
    mapColVlg.childAlignment = TextAnchor.UpperCenter;
    mapColVlg.childControlWidth = true;
    mapColVlg.childControlHeight = true;
    mapColVlg.childForceExpandWidth = true;
    mapColVlg.childForceExpandHeight = false;
    var mapColLe = mapColGo.GetComponent<LayoutElement>();
    mapColLe.flexibleWidth = 1f;
    mapColLe.flexibleHeight = 1f;
    mapColLe.minWidth = 300f;

    _mapViewport = InteractiveWorldMapViewport.Attach(mapColGo.transform, showSharedMapData: false);
    _mapViewport.OnUserNavigated += HandleMapUserNavigated;
    _mapViewport.OnViewportChanged += RenderMapPins;

    // Selected vehicle quick-action bar below the map
    var selectedBarGo = new GameObject("SelectedVehicleBar", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    selectedBarGo.transform.SetParent(mapColGo.transform, false);
    selectedBarGo.GetComponent<Image>().color = new Color(0.11f, 0.13f, 0.17f, 0.90f);
    var selectedBarHlg = selectedBarGo.GetComponent<HorizontalLayoutGroup>();
    selectedBarHlg.spacing = 8f;
    selectedBarHlg.padding = new RectOffset(10, 10, 4, 4);
    selectedBarHlg.childAlignment = TextAnchor.MiddleLeft;
    selectedBarHlg.childControlWidth = true;
    selectedBarHlg.childControlHeight = true;
    selectedBarHlg.childForceExpandWidth = false;
    selectedBarHlg.childForceExpandHeight = false;
    var selectedBarLe = selectedBarGo.GetComponent<LayoutElement>();
    selectedBarLe.minHeight = 42f;
    selectedBarLe.preferredHeight = 42f;
    selectedBarLe.flexibleHeight = 0f;
    _selectedBarRoot = selectedBarGo.transform;

    var mapHint = CreateLabel(mapColGo.transform, ToolsTranslations.RecallUI_MapHint, 13, new Color(0.80f, 0.84f, 0.90f, 1f), TextAnchor.MiddleCenter, 22f, bold: false);
    mapHint.raycastTarget = false;

    // Settings view replaces the map/split view when toggled via the header gear button (next to +/-)
    BuildSettingsPopup(container.transform);

    // Bottom status/toast bar
    _statusText = CreateLabel(container.transform, string.Empty, 15, Color.white, TextAnchor.MiddleLeft, 26f, bold: false);

    PanelResizeHandle.Attach(rootRt, MinPanelSize, MaxPanelSize, _ =>
    {
      if (_mapViewport != null)
      {
        _mapViewport.RefreshTextureAndUniforms();
        RenderMapPins();
      }
    });

    _panelRoot.SetActive(false);
    _canvasRoot.SetActive(false);
  }

  private void HandleMapUserNavigated()
  {
    _hasUserNavigatedMap = true;
  }

  private void RebuildVisualControls()
  {
    if (_controlsHost == null) return;
    ClearChildren(_controlsHost);

    var sortLabel = _sortField == RecallListSortField.Distance
      ? ToolsTranslations.RecallUI_SortDistance
      : ToolsTranslations.RecallUI_SortName;

    VehicleGuiListComponent.CreateListControls(
      _controlsHost,
      _listState,
      sortLabel,
      ToolsTranslations.RecallUI_SearchPlaceholder,
      () =>
      {
        RenderVisualRows();
        RenderMapPins();
      },
      ToggleSortField);
  }

  private void RenderVisualState()
  {
    UpdateToolSummaryVisual();
    RenderVisualRows();
    RenderMapPins();
    RenderSelectedActionBar();
    SyncVfxColorVisual();
    SyncVfxAnimationVisual();
    UpdateStatusVisual();
  }

  public void ToggleSettings()
  {
    SetSettingsOpen(!_isSettingsOpen);
  }

  public void SetSettingsOpen(bool open)
  {
    _isSettingsOpen = open;
    if (_splitContent != null)
    {
      _splitContent.SetActive(!open);
    }

    if (_settingsPopup != null)
    {
      _settingsPopup.SetActive(open);
      if (open)
      {
        SyncVfxColorVisual();
        SyncVfxAnimationVisual();
      }
    }
  }

  private void BuildSettingsPopup(Transform parentTransform)
  {
    var popupGo = new GameObject("RecallVfxSettingsView", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
    popupGo.transform.SetParent(parentTransform, false);
    var viewLe = popupGo.GetComponent<LayoutElement>();
    viewLe.flexibleWidth = 1f;
    viewLe.flexibleHeight = 1f;
    viewLe.minHeight = 320f;

    var popupBg = popupGo.GetComponent<Image>();
    popupBg.color = new Color(0.08f, 0.10f, 0.14f, 0.90f);

    var vlg = popupGo.GetComponent<VerticalLayoutGroup>();
    vlg.padding = new RectOffset(20, 20, 16, 16);
    vlg.spacing = 12f;
    vlg.childAlignment = TextAnchor.UpperLeft;
    vlg.childControlWidth = true;
    vlg.childControlHeight = true;
    vlg.childForceExpandWidth = false;
    vlg.childForceExpandHeight = false;

    var headerRow = VehicleGuiListComponent.CreateHorizontalRow(popupGo.transform, 38f);
    var headerLabel = CreateLabel(headerRow, ToolsTranslations.RecallUI_VfxSettingsTitle, 18, GUIManager.Instance != null ? GUIManager.Instance.ValheimOrange : Color.yellow, TextAnchor.MiddleLeft, 34f, bold: true);
    headerLabel.raycastTarget = false;
    var headerLabelLe = headerLabel.GetComponent<LayoutElement>();
    if (headerLabelLe != null) headerLabelLe.flexibleWidth = 1f;
    CreateActionButton(headerRow, ToolsTranslations.RecallUI_Close, 76f, () => SetSettingsOpen(false));

    // Global Recall VFX color row (client-side RecallConfig.TeleportVfxColor)
    var vfxColorRow = VehicleGuiListComponent.CreateHorizontalRow(popupGo.transform, 42f);
    var colorLabel = CreateLabel(vfxColorRow, ToolsTranslations.RecallUI_VfxColorLabel, 15, Color.white, TextAnchor.MiddleLeft, 36f, bold: false);
    colorLabel.raycastTarget = false;
    var colorLabelLe = colorLabel.GetComponent<LayoutElement>();
    if (colorLabelLe != null)
    {
      colorLabelLe.minWidth = 100f;
      colorLabelLe.preferredWidth = 110f;
      colorLabelLe.flexibleWidth = 0f;
    }

    var swatchGo = new GameObject("VfxColorSwatch", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
    swatchGo.transform.SetParent(vfxColorRow, false);
    var swatchLe = swatchGo.GetComponent<LayoutElement>();
    swatchLe.minWidth = 38f;
    swatchLe.preferredWidth = 38f;
    swatchLe.minHeight = 36f;
    swatchLe.preferredHeight = 36f;
    swatchLe.flexibleWidth = 0f;
    swatchLe.flexibleHeight = 0f;
    _vfxColorSwatch = swatchGo.GetComponent<Image>();
    _vfxColorSwatch.color = GetGlobalVfxColor();
    var swatchBtn = swatchGo.GetComponent<Button>();
    swatchBtn.targetGraphic = _vfxColorSwatch;
    swatchBtn.onClick.AddListener(OpenVfxColorPicker);

    _vfxColorHexInput = VehicleGuiListComponent.CreateSearchInput(
      vfxColorRow,
      FormatColorHex(GetGlobalVfxColor()),
      _ => { },
      ToolsTranslations.RecallUI_VfxColorHexPlaceholder);
    _vfxColorHexInput.gameObject.name = "VfxColorHexInput";
    _vfxColorHexInput.characterLimit = 9;
    var hexLe = _vfxColorHexInput.GetComponent<LayoutElement>();
    if (hexLe != null)
    {
      hexLe.minWidth = 140f;
      hexLe.preferredWidth = 160f;
      hexLe.minHeight = 36f;
      hexLe.preferredHeight = 36f;
      hexLe.flexibleWidth = 0f;
    }
    _vfxColorHexInput.onEndEdit.AddListener(val => ApplyGlobalVfxColorHex(val));

    CreateActionButton(vfxColorRow, ToolsTranslations.RecallUI_VfxColorReset, 80f, () => ResetGlobalVfxColor());
    VehicleGuiListComponent.AddActionSpacer(vfxColorRow);

    // Global Recall teleport animation row (client-side RecallConfig.TeleportAnimationSet)
    var vfxAnimRow = VehicleGuiListComponent.CreateHorizontalRow(popupGo.transform, 42f);
    var animLabel = CreateLabel(vfxAnimRow, ToolsTranslations.RecallUI_VfxAnimLabel, 15, Color.white, TextAnchor.MiddleLeft, 36f, bold: false);
    animLabel.raycastTarget = false;
    var animLabelLe = animLabel.GetComponent<LayoutElement>();
    if (animLabelLe != null)
    {
      animLabelLe.minWidth = 100f;
      animLabelLe.preferredWidth = 110f;
      animLabelLe.flexibleWidth = 0f;
    }

    _vfxAnimationDropdown = CreateAnimationDropdown(vfxAnimRow);
    var ddLe = _vfxAnimationDropdown.GetComponent<LayoutElement>();
    if (ddLe != null)
    {
      ddLe.minWidth = 220f;
      ddLe.preferredWidth = 240f;
      ddLe.flexibleWidth = 0f;
    }
    _vfxAnimationDropdown.SetValueWithoutNotify(FindAnimationOptionIndex(GetGlobalTeleportAnimationSet()));
    _vfxAnimationDropdown.onValueChanged.AddListener(idx =>
    {
      if (idx >= 0 && idx < TeleportAnimationOptions.Length)
      {
        SetGlobalTeleportAnimationSet(TeleportAnimationOptions[idx]);
      }
    });
    VehicleGuiListComponent.AddActionSpacer(vfxAnimRow);

    popupGo.SetActive(false);
    _settingsPopup = popupGo;
  }

  public static RecallTeleportAnimationSet GetGlobalTeleportAnimationSet()
  {
    return RecallConfig.GetTeleportAnimationSet();
  }

  public bool SetGlobalTeleportAnimationSet(RecallTeleportAnimationSet animationSet)
  {
    if (RecallConfig.TeleportAnimationSet != null)
    {
      RecallConfig.TeleportAnimationSet.Value = animationSet;
    }

    SyncVfxAnimationVisual(animationSet);
#if DEBUG
    SetStatus($"{ToolsTranslations.Recall_StatusSaved} (anim={animationSet})", isError: false);
#else
    SetStatus(ToolsTranslations.Recall_StatusSaved, isError: false);
#endif
    return true;
  }

  private void SyncVfxAnimationVisual(RecallTeleportAnimationSet? overrideSet = null)
  {
    if (_vfxAnimationDropdown == null) return;
    var animSet = overrideSet ?? GetGlobalTeleportAnimationSet();
    _vfxAnimationDropdown.SetValueWithoutNotify(FindAnimationOptionIndex(animSet));
  }

  private static int FindAnimationOptionIndex(RecallTeleportAnimationSet value)
  {
    for (var i = 0; i < TeleportAnimationOptions.Length; i++)
    {
      if (TeleportAnimationOptions[i] == value) return i;
    }

    return 0;
  }

  private static Dropdown CreateAnimationDropdown(Transform parent)
  {
    var ddGo = new GameObject("VfxAnimationDropdown", typeof(RectTransform), typeof(Image), typeof(Dropdown), typeof(LayoutElement));
    ddGo.transform.SetParent(parent, false);
    var bg = ddGo.GetComponent<Image>();
    bg.color = new Color(0.14f, 0.16f, 0.22f, 0.95f);

    var le = ddGo.GetComponent<LayoutElement>();
    le.minWidth = 140f;
    le.preferredWidth = 160f;
    le.minHeight = 36f;
    le.preferredHeight = 36f;
    le.flexibleWidth = 1f;
    le.flexibleHeight = 0f;

    var dropdown = ddGo.GetComponent<Dropdown>();
    dropdown.targetGraphic = bg;

    var captionText = CreateLabel(ddGo.transform, string.Empty, 14, Color.white, TextAnchor.MiddleLeft, 34f, bold: false);
    captionText.raycastTarget = false;
    var captionRt = (RectTransform)captionText.transform;
    captionRt.anchorMin = Vector2.zero;
    captionRt.anchorMax = Vector2.one;
    captionRt.offsetMin = new Vector2(10f, 2f);
    captionRt.offsetMax = new Vector2(-24f, -2f);
    dropdown.captionText = captionText;

    var templateGo = new GameObject("Template", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
    templateGo.transform.SetParent(ddGo.transform, false);
    var templateRt = (RectTransform)templateGo.transform;
    templateRt.anchorMin = new Vector2(0f, 0f);
    templateRt.anchorMax = new Vector2(1f, 0f);
    templateRt.pivot = new Vector2(0.5f, 1f);
    templateRt.anchoredPosition = new Vector2(0f, -2f);
    templateRt.sizeDelta = new Vector2(0f, 200f);
    templateGo.GetComponent<Image>().color = new Color(0.10f, 0.12f, 0.16f, 0.98f);

    var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
    viewportGo.transform.SetParent(templateGo.transform, false);
    var viewportRt = (RectTransform)viewportGo.transform;
    viewportRt.anchorMin = Vector2.zero;
    viewportRt.anchorMax = Vector2.one;
    viewportRt.offsetMin = Vector2.zero;
    viewportRt.offsetMax = Vector2.zero;

    var contentGo = new GameObject("Content", typeof(RectTransform));
    contentGo.transform.SetParent(viewportGo.transform, false);
    var contentRt = (RectTransform)contentGo.transform;
    contentRt.anchorMin = new Vector2(0f, 1f);
    contentRt.anchorMax = new Vector2(1f, 1f);
    contentRt.pivot = new Vector2(0.5f, 1f);
    contentRt.sizeDelta = new Vector2(0f, 38f);

    var itemGo = new GameObject("Item", typeof(RectTransform), typeof(Toggle));
    itemGo.transform.SetParent(contentGo.transform, false);
    var itemRt = (RectTransform)itemGo.transform;
    itemRt.anchorMin = new Vector2(0f, 0.5f);
    itemRt.anchorMax = new Vector2(1f, 0.5f);
    itemRt.sizeDelta = new Vector2(0f, 38f);

    var itemLabel = CreateLabel(itemGo.transform, string.Empty, 18, Color.white, TextAnchor.MiddleLeft, 38f, bold: false);
    itemLabel.resizeTextForBestFit = true;
    itemLabel.resizeTextMinSize = 14;
    itemLabel.resizeTextMaxSize = 18;
    var itemLabelRt = (RectTransform)itemLabel.transform;
    itemLabelRt.anchorMin = Vector2.zero;
    itemLabelRt.anchorMax = Vector2.one;
    itemLabelRt.offsetMin = new Vector2(10f, 0f);
    itemLabelRt.offsetMax = new Vector2(-10f, 0f);

    var scrollRect = templateGo.GetComponent<ScrollRect>();
    scrollRect.viewport = viewportRt;
    scrollRect.content = contentRt;
    scrollRect.horizontal = false;
    scrollRect.vertical = true;

    dropdown.template = templateRt;
    dropdown.itemText = itemLabel;
    templateGo.SetActive(false);

    var options = new List<Dropdown.OptionData>(TeleportAnimationOptions.Length);
    for (var i = 0; i < TeleportAnimationOptions.Length; i++)
    {
      options.Add(new Dropdown.OptionData(TeleportAnimationOptions[i].ToString()));
    }

    dropdown.ClearOptions();
    dropdown.AddOptions(options);
    return dropdown;
  }

  public static Color GetGlobalVfxColor()
  {
    return RecallConfig.TeleportVfxColor != null
      ? RecallConfig.TeleportVfxColor.Value
      : EitrTransferBeamConfig.DefaultRecallTeleportColor;
  }

  public static string FormatColorHex(Color color)
  {
    var r = Mathf.RoundToInt(Mathf.Clamp01(color.r) * 255f);
    var g = Mathf.RoundToInt(Mathf.Clamp01(color.g) * 255f);
    var b = Mathf.RoundToInt(Mathf.Clamp01(color.b) * 255f);
    if (color.a < 0.999f)
    {
      var a = Mathf.RoundToInt(Mathf.Clamp01(color.a) * 255f);
      return $"#{r:X2}{g:X2}{b:X2}{a:X2}";
    }

    return $"#{r:X2}{g:X2}{b:X2}";
  }

  public static bool TryParseColorHex(string? input, out Color color)
  {
    color = Color.white;
    var trimmed = (input ?? string.Empty).Trim();
    if (trimmed.StartsWith("#"))
    {
      trimmed = trimmed.Substring(1);
    }

    if (trimmed.Length == 3 || trimmed.Length == 4)
    {
      if (!TryParseHexNibble(trimmed[0], out var r) ||
          !TryParseHexNibble(trimmed[1], out var g) ||
          !TryParseHexNibble(trimmed[2], out var b))
      {
        return false;
      }

      var a = 255;
      if (trimmed.Length == 4 && !TryParseHexNibble(trimmed[3], out a))
      {
        return false;
      }

      color = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
      return true;
    }

    if (trimmed.Length == 6 || trimmed.Length == 8)
    {
      if (!TryParseHexByte(trimmed, 0, out var r) ||
          !TryParseHexByte(trimmed, 2, out var g) ||
          !TryParseHexByte(trimmed, 4, out var b))
      {
        return false;
      }

      var a = 255;
      if (trimmed.Length == 8 && !TryParseHexByte(trimmed, 6, out a))
      {
        return false;
      }

      color = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
      return true;
    }

    return false;
  }

  private static bool TryParseHexNibble(char c, out int value)
  {
    if (!TryHexDigit(c, out var d))
    {
      value = 0;
      return false;
    }

    value = (d << 4) | d;
    return true;
  }

  private static bool TryParseHexByte(string s, int index, out int value)
  {
    if (!TryHexDigit(s[index], out var hi) || !TryHexDigit(s[index + 1], out var lo))
    {
      value = 0;
      return false;
    }

    value = (hi << 4) | lo;
    return true;
  }

  private static bool TryHexDigit(char c, out int value)
  {
    if (c >= '0' && c <= '9') { value = c - '0'; return true; }
    if (c >= 'a' && c <= 'f') { value = c - 'a' + 10; return true; }
    if (c >= 'A' && c <= 'F') { value = c - 'A' + 10; return true; }
    value = 0;
    return false;
  }

  public bool SetGlobalVfxColor(Color color)
  {
    if (RecallConfig.TeleportVfxColor != null)
    {
      RecallConfig.TeleportVfxColor.Value = color;
    }

    SyncVfxColorVisual(color);
#if DEBUG
    SetStatus($"{ToolsTranslations.Recall_StatusSaved} (color={FormatColorHex(color)})", isError: false);
#else
    SetStatus(ToolsTranslations.Recall_StatusSaved, isError: false);
#endif
    return true;
  }

  public bool ApplyGlobalVfxColorHex(string? hexInput)
  {
    if (!TryParseColorHex(hexInput, out var parsed))
    {
      SetStatus(ToolsTranslations.Recall_ErrorInvalidColor, isError: true);
      SyncVfxColorVisual();
      return false;
    }

    return SetGlobalVfxColor(parsed);
  }

  public bool ResetGlobalVfxColor()
  {
    return SetGlobalVfxColor(EitrTransferBeamConfig.DefaultRecallTeleportColor);
  }

  public void OpenVfxColorPicker()
  {
    if (GUIManager.Instance == null) return;
    GUIManager.Instance.CreateColorPicker(
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      new Vector2(0.5f, 0.5f),
      GetGlobalVfxColor(),
      ToolsTranslations.RecallUI_VfxColorLabel,
      onColorChanged: c => SyncVfxColorVisual(c),
      onColorSelected: c => SetGlobalVfxColor(c),
      useAlpha: true);
  }

  private void SyncVfxColorVisual(Color? overrideColor = null)
  {
    var color = overrideColor ?? GetGlobalVfxColor();
    if (_vfxColorSwatch != null)
    {
      _vfxColorSwatch.color = color;
    }

    if (_vfxColorHexInput != null)
    {
      _vfxColorHexInput.SetTextWithoutNotify(FormatColorHex(color));
    }
  }

  private void UpdateToolSummaryVisual()
  {
    if (_toolSummaryText == null) return;
    if (_activeToolItem == null)
    {
      _toolSummaryText.text = ToolsTranslations.Recall_ErrorInvalidItem;
      return;
    }

    var state = RecallItemDataCodec.Read(_activeToolItem.m_customData);
    var maxCap = VehicleRecallController.GetEffectiveMaxChargeCapacity(_activeToolItem.m_quality);
    var maxRange = VehicleRecallController.GetEffectiveMaxDistance(_activeToolItem.m_quality);
    var rangeLabel = float.IsPositiveInfinity(maxRange)
      ? ToolsTranslations.RecallUI_UnlimitedRange
      : $"{maxRange:0}m";
    _toolSummaryText.text = string.Format(
      ToolsTranslations.RecallUI_ToolSummaryWithRangeFormat,
      _activeToolItem.m_quality,
      state.StoredCharge,
      maxCap,
      rangeLabel);
  }

  private void RenderVisualRows()
  {
    if (_rowsRoot == null) return;
    ClearChildren(_rowsRoot);

    var visible = GetVisibleEntries();
    if (visible.Count == 0)
    {
      CreateLabel(_rowsRoot, ToolsTranslations.RecallUI_EmptyList, 14, Color.gray, TextAnchor.MiddleCenter, 40f, bold: false);
      return;
    }

    for (var i = 0; i < visible.Count; i++)
    {
      var entry = visible[i];
      var isFocused = entry.VehiclePersistentId == _selectedVehicleId;
      var row = VehicleGuiListComponent.CreateHorizontalRow(_rowsRoot, 48f);
      var rowBg = row.gameObject.AddComponent<Image>();
      rowBg.color = isFocused
        ? new Color(0.28f, 0.25f, 0.14f, 0.92f)
        : (entry.IsSelected
          ? new Color(0.16f, 0.30f, 0.22f, 0.88f)
          : new Color(0.14f, 0.16f, 0.20f, 0.78f));

      var vehicleId = entry.VehiclePersistentId;
      var rowBtn = row.gameObject.AddComponent<Button>();
      rowBtn.targetGraphic = rowBg;
      rowBtn.onClick.AddListener(() => SelectVehicle(vehicleId, centerOnMap: true));

      var badge = string.Empty;
      if (isFocused) badge += $"{ToolsTranslations.RecallUI_FocusedBadge} ";
      if (entry.IsSelected) badge += $"{ToolsTranslations.RecallUI_SelectedBadge} ";

      var statusTag = FormatEntryStatusTag(entry);
      var textColor = isFocused
        ? new Color(1f, 0.90f, 0.45f, 1f)
        : (entry.IsSelected
          ? new Color(0.65f, 1f, 0.72f, 1f)
          : (entry.IsOutOfRange ? new Color(1f, 0.72f, 0.45f, 1f) : Color.white));
      var info = $"{badge}{entry.DisplayName} ({entry.Variant}){statusTag}\n{entry.DistanceMeters:0}m  |  {entry.EstimatedEnergyCost:0} Eitr";
      var label = CreateLabel(row, info, 13, textColor, TextAnchor.MiddleLeft, 44f, bold: isFocused || entry.IsSelected);
      label.raycastTarget = false;
      var labelLe = label.GetComponent<LayoutElement>();
      if (labelLe != null) labelLe.flexibleWidth = 1f;

      CreateActionButton(row, ToolsTranslations.RecallUI_Teleport, 68f, () => RecallToVehicle(vehicleId));
      CreateActionButton(row, ToolsTranslations.RecallUI_Bind, 68f, () => BindSelectedVehicle(vehicleId));
      CreateActionButton(row, ToolsTranslations.RecallUI_Prune, 32f, () => PruneVehicleEntry(vehicleId));
    }
  }

  private void RenderMapPins()
  {
    if (_mapViewport == null) return;
    _mapViewport.ClearMarkers();

    var bgLayer = _mapViewport.BackgroundMarkerLayer;
    var pinLayer = _mapViewport.InteractiveMarkerLayer;
    if (pinLayer == null) return;

    var circleSprite = _mapViewport.GetOrCreateCircleSprite();

    // Draw local player position marker on background layer (non-interactive)
    var player = Player.m_localPlayer;
    if (player != null && bgLayer != null)
    {
      if (_mapViewport.ProjectWorldToLocal(player.transform.position, out var playerLocal))
      {
        CreateMapMarker(
          bgLayer,
          playerLocal,
          16f,
          new Color(0.35f, 0.78f, 1f, 0.95f),
          ToolsTranslations.RecallUI_YouMarker,
          circleSprite,
          interactive: false,
          onClick: null,
          markerName: "PlayerMarker");
      }
    }

    // Draw ONLY filtered bound/discovered vehicles
    var visible = GetVisibleEntries();
    for (var i = 0; i < visible.Count; i++)
    {
      var entry = visible[i];
      if (!entry.HasWorldPosition) continue;
      if (!_mapViewport.ProjectWorldToLocal(entry.WorldPosition, out var localPos)) continue;

      var isFocused = entry.VehiclePersistentId == _selectedVehicleId;
      RecallVehicleListCore.ResolvePinVisualStyle(entry, isFocused, out var tint, out var iconSize, out _);
      var sprite = ResolveVehicleSprite(entry.Variant);
      if (sprite == null) sprite = circleSprite;
      var vehicleId = entry.VehiclePersistentId;
      var pinLabel = RecallVehicleListCore.FormatMapPinLabel(entry);

      CreateMapMarker(
        pinLayer,
        localPos,
        iconSize,
        tint,
        pinLabel,
        sprite,
        interactive: true,
        onClick: () => HandleMapPinClicked(vehicleId),
        markerName: $"VehiclePin_{vehicleId}");
    }
  }

  private void RenderSelectedActionBar()
  {
    if (_selectedBarRoot == null) return;
    _renameInput = null;
    ClearChildren(_selectedBarRoot);

    var entry = _selectedVehicleId != 0 ? FindEntryById(_selectedVehicleId) : null;
    if (entry == null)
    {
      var prompt = CreateLabel(_selectedBarRoot, ToolsTranslations.RecallUI_SelectVehiclePrompt, 14, new Color(0.75f, 0.80f, 0.86f, 1f), TextAnchor.MiddleLeft, 34f, bold: false);
      var promptLe = prompt.GetComponent<LayoutElement>();
      if (promptLe != null) promptLe.flexibleWidth = 1f;
      return;
    }

    var statusTag = FormatEntryStatusTag(entry);
    var summary = $"{entry.DisplayName} ({entry.Variant}){statusTag}  |  {entry.DistanceMeters:0}m  |  {entry.EstimatedEnergyCost:0} Eitr";
    var label = CreateLabel(_selectedBarRoot, summary, 14, new Color(1f, 0.90f, 0.45f, 1f), TextAnchor.MiddleLeft, 34f, bold: true);
    var labelLe = label.GetComponent<LayoutElement>();
    if (labelLe != null) labelLe.flexibleWidth = 1f;

    var vehicleId = entry.VehiclePersistentId;
    _renameInput = CreateNameInput(_selectedBarRoot, entry.DisplayName, ToolsTranslations.RecallUI_NamePlaceholder);
    _renameInput.characterLimit = RecallConstants.MaxAnchorNameLength;
    _renameInput.onEndEdit.AddListener(val =>
    {
      if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
      {
        RenameAnchor(vehicleId, val);
      }
    });
    CreateActionButton(_selectedBarRoot, ToolsTranslations.RecallUI_Rename, 84f, () =>
    {
      RenameAnchor(vehicleId, _renameInput != null ? _renameInput.text : string.Empty);
    });
    CreateActionButton(_selectedBarRoot, ToolsTranslations.RecallUI_Teleport, 84f, () => RecallToVehicle(vehicleId));
    CreateActionButton(_selectedBarRoot, ToolsTranslations.RecallUI_Bind, 84f, () => BindSelectedVehicle(vehicleId));
  }

  private static InputField CreateNameInput(Transform parent, string initialValue, string placeholder)
  {
    var input = VehicleGuiListComponent.CreateSearchInput(parent, initialValue, _ => { }, placeholder);
    input.gameObject.name = "RenameAnchorInput";
    var le = input.GetComponent<LayoutElement>();
    if (le != null)
    {
      le.minWidth = 160f;
      le.preferredWidth = 210f;
      le.minHeight = 34f;
      le.preferredHeight = 34f;
      le.flexibleWidth = 0f;
    }

    return input;
  }

  private static string FormatEntryStatusTag(RecallVehicleListEntry entry)
  {
    if (entry.IsLockedByFabricationOrScrap) return $" {ToolsTranslations.RecallUI_LockedTag}";
    if (entry.Eligibility == RecallEligibilityStatus.NoBeacon) return $" {ToolsTranslations.RecallUI_NoBeaconTag}";
    if (entry.Eligibility == RecallEligibilityStatus.Reset) return $" {ToolsTranslations.RecallUI_ResetTag}";
    if (entry.Eligibility == RecallEligibilityStatus.Destroyed) return $" {ToolsTranslations.RecallUI_MissingTag}";
    if (entry.IsOutOfRange) return $" {ToolsTranslations.RecallUI_OutOfRangeTag}";
    return string.Empty;
  }

  internal static string ResolveVehicleSpriteName(string? variant)
  {
    return variant switch
    {
      "Beacon" => SpriteNames.RecallBeaconMapIcon,
      "Land" => SpriteNames.LandVehicle,
      "Air" => SpriteNames.AirVehicle,
      "Rail" => SpriteNames.RailVehicle,
      _ => SpriteNames.WaterVehicle
    };
  }

  internal static Sprite? ResolveVehicleSprite(string? variant)
  {
    if (LoadValheimVehicleAssets.VehicleSprites == null) return null;
    return LoadValheimVehicleAssets.VehicleSprites.GetSprite(ResolveVehicleSpriteName(variant));
  }

  private static void CreateMapMarker(
    Transform parent,
    Vector2 localPos,
    float size,
    Color color,
    string label,
    Sprite? sprite,
    bool interactive,
    UnityEngine.Events.UnityAction? onClick,
    string markerName)
  {
    var go = new GameObject(markerName, typeof(RectTransform));
    go.transform.SetParent(parent, false);
    var rt = (RectTransform)go.transform;
    rt.anchorMin = new Vector2(0.5f, 0.5f);
    rt.anchorMax = new Vector2(0.5f, 0.5f);
    rt.pivot = new Vector2(0.5f, 0.5f);
    rt.anchoredPosition = localPos;
    rt.sizeDelta = new Vector2(size, size);

    var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
    iconGo.transform.SetParent(go.transform, false);
    var iconRt = (RectTransform)iconGo.transform;
    iconRt.anchorMin = Vector2.zero;
    iconRt.anchorMax = Vector2.one;
    iconRt.offsetMin = Vector2.zero;
    iconRt.offsetMax = Vector2.zero;

    var img = iconGo.GetComponent<Image>();
    img.sprite = sprite;
    img.color = color;
    img.raycastTarget = interactive;

    if (interactive && onClick != null)
    {
      var btn = iconGo.AddComponent<Button>();
      btn.targetGraphic = img;
      var colors = btn.colors;
      colors.normalColor = Color.white;
      colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
      colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
      btn.colors = colors;
      btn.onClick.AddListener(onClick);
    }

    if (!string.IsNullOrEmpty(label))
    {
      var lbl = CreateLabel(go.transform, label, 12, Color.white, TextAnchor.UpperCenter, 20f, bold: true);
      lbl.raycastTarget = false;
      var lblRt = (RectTransform)lbl.transform;
      lblRt.anchorMin = new Vector2(0.5f, 0f);
      lblRt.anchorMax = new Vector2(0.5f, 0f);
      lblRt.pivot = new Vector2(0.5f, 1f);
      lblRt.anchoredPosition = new Vector2(0f, -2f);
      lblRt.sizeDelta = new Vector2(180f, 20f);
    }
  }

  private void UpdateStatusVisual()
  {
    if (_statusText == null) return;
    _statusText.text = _statusMessage;
    _statusText.color = _statusIsError
      ? new Color(1f, 0.45f, 0.45f, 1f)
      : new Color(0.45f, 0.95f, 0.55f, 1f);
  }

  private void SetInputBlocked(bool block)
  {
    if (_inputBlocked == block) return;
    _inputBlocked = block;
    if (GUIManager.Instance != null)
    {
      GUIManager.BlockInput(block);
    }
  }

  private static Text CreateLabel(
    Transform parent,
    string text,
    int fontSize,
    Color color,
    TextAnchor alignment,
    float height,
    bool bold)
  {
    var go = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var le = go.GetComponent<LayoutElement>();
    le.minHeight = height;
    le.preferredHeight = height;
    le.flexibleHeight = 0f;
    le.flexibleWidth = 1f;

    var uiText = go.GetComponent<Text>();
    uiText.text = text;
    uiText.fontSize = fontSize;
    uiText.color = color;
    uiText.alignment = alignment;
    if (GUIManager.Instance != null)
    {
      uiText.font = bold ? GUIManager.Instance.AveriaSerifBold : GUIManager.Instance.AveriaSerif;
    }

    return uiText;
  }

  private static void CreateActionButton(Transform parent, string label, float width, UnityEngine.Events.UnityAction onClick)
  {
    GameObject btnGo;
    if (GUIManager.Instance != null)
    {
      btnGo = GUIManager.Instance.CreateButton(
        text: label,
        parent: parent,
        anchorMin: new Vector2(0.5f, 0.5f),
        anchorMax: new Vector2(0.5f, 0.5f),
        position: Vector2.zero,
        width: width,
        height: 36f);
    }
    else
    {
      btnGo = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
      btnGo.transform.SetParent(parent, false);
    }

    var le = btnGo.GetComponent<LayoutElement>();
    if (le == null) le = btnGo.AddComponent<LayoutElement>();
    le.minWidth = width;
    le.preferredWidth = width;
    le.minHeight = 36f;
    le.preferredHeight = 36f;
    le.flexibleWidth = 0f;
    le.flexibleHeight = 0f;

    var button = btnGo.GetComponent<Button>();
    if (button != null)
    {
      button.onClick.AddListener(onClick);
    }
  }

  private static void ClearChildren(Transform parent)
  {
    for (var i = parent.childCount - 1; i >= 0; i--)
    {
      var child = parent.GetChild(i);
      if (child != null && child.gameObject != null)
      {
        Destroy(child.gameObject);
      }
    }
  }

  private void OnDestroy()
  {
    if (_instance == this) _instance = null;
    VehicleRecallRPC.OnDiscoveredStatusReceived -= HandleDiscoveredStatusReply;
    if (_mapViewport != null)
    {
      _mapViewport.OnUserNavigated -= HandleMapUserNavigated;
      _mapViewport.OnViewportChanged -= RenderMapPins;
    }

    if (_canvasRoot != null)
    {
      Destroy(_canvasRoot);
      _canvasRoot = null;
    }

    SetInputBlocked(false);
  }
}
