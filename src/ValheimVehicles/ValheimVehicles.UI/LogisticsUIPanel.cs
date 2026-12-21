using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.UI;

/// <summary>
/// Clean, Valheim-styled uGUI panel for configuring Logistics Storage Crates
/// (Supply / Demand / Buffer), searching/detecting items, managing Local & Server-Synced
/// JSON presets, and overriding per-crate settings (Radius, Docked-Only, Dwell, Stack Rate).
/// Mirrors RailUIPanel.cs layout and Jötunn GUIManager conventions.
/// </summary>
public class LogisticsUIPanel : MonoBehaviour
{
  [ExcludeFromCodeCoverage(Justification = "Unity MonoBehaviour constructor; field initializers only create transient uGUI panel state.")]
  public LogisticsUIPanel()
  {
  }

  private enum ActiveTab
  {
    Rules = 0,
    Presets = 1,
    Settings = 2
  }

  private enum CollectorSubTab
  {
    PullFilters = 0,
    SupplyFilters = 1
  }

  private bool _isOpen;
  private bool _needsRebuild;
  private ActiveTab _tab = ActiveTab.Rules;
  private CollectorSubTab _collectorSubTab = CollectorSubTab.PullFilters;
  private LogisticsCrateComponent? _activeCrate;
  private LogisticsCrateSettings _workingSettings = new();

  private readonly LogisticsItemPickerWidget.PickerState _pickerState = new() { Quantity = 50 };
  private string _presetNameInput = string.Empty;
  private LogisticsPresetScope _presetSaveScope = LogisticsPresetScope.Local;
  private LogisticsPresetScope? _presetFilterScope;
  private string _channelInput = LogisticsCrateSettings.DefaultChannelId;
  private string _statusMessage = string.Empty;

  private GameObject? _canvasRoot;
  private GameObject? _panelRoot;
  private Transform? _contentRoot;
  private Text? _titleText;
  private Text? _statusText;

  [ExcludeFromCodeCoverage(Justification = "Unity lifecycle adapter; logistics rules live in shared Logistics cores.")]
  private void OnEnable()
  {
    LogisticsUIEvents.OpenCrateRequested += OpenForCrate;
    if (LogisticsManager.Instance != null)
    {
      LogisticsManager.Instance.OnPresetsChanged += HandlePresetsChanged;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity lifecycle adapter; logistics rules live in shared Logistics cores.")]
  private void OnDisable()
  {
    LogisticsUIEvents.OpenCrateRequested -= OpenForCrate;
    if (LogisticsManager.Instance != null)
    {
      LogisticsManager.Instance.OnPresetsChanged -= HandlePresetsChanged;
    }
    Close();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI panel adapter; preset state lives in LogisticsManager.")]
  private void HandlePresetsChanged()
  {
    if (_isOpen && (_tab == ActiveTab.Presets ||
                    (_tab == ActiveTab.Rules && _workingSettings.Role == LogisticsCrateRole.Collector && _collectorSubTab == CollectorSubTab.PullFilters)))
    {
      _needsRebuild = true;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter; crate settings are covered by shared Logistics cores.")]
  public void OpenForCrate(LogisticsCrateComponent crate)
  {
    if (crate == null) return;
    _activeCrate = crate;
    _workingSettings = crate.GetCurrentSettings().Clone();
    _channelInput = _workingSettings.NormalizedChannelId;
    _statusMessage = string.Empty;
    _tab = ActiveTab.Rules;
    _collectorSubTab = CollectorSubTab.PullFilters;

    LogisticsItemPickerWidget.EnsureCatalogBuilt();
    EnsurePanelCreated();
    if (_panelRoot == null) return;

    _isOpen = true;
    _panelRoot.SetActive(true);
    GUIManager.BlockInput(InputsConfig.LogisticsPanelBlocksGameInput.Value);
    RebuildContent();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager adapter.")]
  public void Close()
  {
    if (!_isOpen) return;
    _isOpen = false;
    if (_panelRoot != null)
    {
      _panelRoot.SetActive(false);
    }
    GUIManager.BlockInput(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity lifecycle adapter reading Unity/Valheim input.")]
  private void Update()
  {
    if (!_isOpen) return;
    if (_activeCrate == null)
    {
      Close();
      return;
    }

    if (Input.GetKeyDown(KeyCode.Escape) || ZInput.GetButtonDown("JoyButtonB"))
    {
      Close();
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity lifecycle adapter; triggers uGUI rebuild.")]
  private void LateUpdate()
  {
    if (!_isOpen || !_needsRebuild) return;
    _needsRebuild = false;
    RebuildContent();
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI and Jotunn GUIManager panel construction.")]
  private void EnsurePanelCreated()
  {
    if (_panelRoot != null || GUIManager.Instance == null) return;

    _canvasRoot = new GameObject("ValheimVehicles_LogisticsUICanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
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
      parent: _canvasRoot.transform,
      anchorMin: new Vector2(0.5f, 0.5f),
      anchorMax: new Vector2(0.5f, 0.5f),
      position: Vector2.zero,
      width: 860f,
      height: 780f,
      draggable: true);

    var panelImg = _panelRoot.GetComponent<Image>();
    if (panelImg != null) panelImg.color = new Color(0.18f, 0.16f, 0.15f, 0.98f);

    var layout = _panelRoot.AddComponent<VerticalLayoutGroup>();
    PanelResizeHandle.Attach((RectTransform)_panelRoot.transform, new Vector2(680f, 520f), new Vector2(1800f, 1040f));
    layout.padding = new RectOffset(22, 22, 18, 18);
    layout.spacing = 10f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = true;
    layout.childForceExpandHeight = false;

    _titleText = CreateLabel(_panelRoot.transform, "Logistics Crate", 22, TextAnchor.MiddleCenter, GUIManager.Instance.ValheimOrange, bold: true);

    // Tab bar
    var tabRow = CreateHorizontalRow(_panelRoot.transform, 38f);
    CreateButton(tabRow, "Rules & Items", () => { _tab = ActiveTab.Rules; _needsRebuild = true; });
    CreateButton(tabRow, "Presets (JSON)", () => { _tab = ActiveTab.Presets; _needsRebuild = true; });
    CreateButton(tabRow, "Crate Settings", () => { _tab = ActiveTab.Settings; _needsRebuild = true; });
    CreateButton(tabRow, "Close", Close);

    // ScrollView
    var scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(Image));
    scrollGo.transform.SetParent(_panelRoot.transform, false);
    var scrollLe = scrollGo.AddComponent<LayoutElement>();
    scrollLe.flexibleHeight = 1f;
    scrollLe.minHeight = 520f;
    scrollGo.GetComponent<Image>().color = new Color(0.10f, 0.10f, 0.12f, 0.92f);

    var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Mask), typeof(Image));
    viewport.transform.SetParent(scrollGo.transform, false);
    var vpRect = viewport.GetComponent<RectTransform>();
    vpRect.anchorMin = Vector2.zero;
    vpRect.anchorMax = Vector2.one;
    vpRect.offsetMin = new Vector2(8f, 8f);
    vpRect.offsetMax = new Vector2(-8f, -8f);
    viewport.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f);
    viewport.GetComponent<Mask>().showMaskGraphic = false;

    var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
    content.transform.SetParent(viewport.transform, false);
    var contentRect = content.GetComponent<RectTransform>();
    contentRect.anchorMin = new Vector2(0f, 1f);
    contentRect.anchorMax = new Vector2(1f, 1f);
    contentRect.pivot = new Vector2(0.5f, 1f);
    contentRect.offsetMin = Vector2.zero;
    contentRect.offsetMax = Vector2.zero;

    var contentLayout = content.GetComponent<VerticalLayoutGroup>();
    contentLayout.spacing = 8f;
    contentLayout.padding = new RectOffset(8, 8, 8, 8);
    contentLayout.childControlWidth = true;
    contentLayout.childControlHeight = true;
    contentLayout.childForceExpandWidth = true;
    contentLayout.childForceExpandHeight = false;

    var fitter = content.GetComponent<ContentSizeFitter>();
    fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

    var scrollRect = scrollGo.GetComponent<ScrollRect>();
    scrollRect.viewport = vpRect;
    scrollRect.content = contentRect;
    scrollRect.horizontal = false;
    scrollRect.vertical = true;
    scrollRect.scrollSensitivity = 32f;

    _contentRoot = content.transform;
    _statusText = CreateLabel(_panelRoot.transform, string.Empty, 14, TextAnchor.MiddleLeft, Color.yellow, bold: false);
    _panelRoot.SetActive(false);
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI content construction.")]
  private void RebuildContent()
  {
    if (_contentRoot == null || _activeCrate == null) return;

    for (var i = _contentRoot.childCount - 1; i >= 0; i--)
    {
      Destroy(_contentRoot.GetChild(i).gameObject);
    }

    var presetBadge = string.IsNullOrEmpty(_workingSettings.PresetId)
      ? "Preset: Unset"
      : _workingSettings.IsPresetForked
        ? $"Preset: {_workingSettings.PresetId} (Modified)"
        : $"Preset: {_workingSettings.PresetId}";

    if (_titleText != null)
    {
      _titleText.text = $"Logistics {_workingSettings.Role} Crate [{_workingSettings.NormalizedChannelId}] — {presetBadge}";
    }

    if (_statusText != null)
    {
      _statusText.text = _statusMessage;
    }

    // Loop warning banner if flagged
    var loopStatus = _activeCrate.GetCurrentLoopStatus();
    if (loopStatus.IsLoopFlagged)
    {
      var warnRow = CreateHorizontalRow(_contentRoot, 36f);
      CreateLabel(warnRow, $"LOOP FLAGGED: {loopStatus.Reason}", 14, TextAnchor.MiddleLeft, new Color(1f, 0.35f, 0.35f), bold: true);
      CreateButton(warnRow, "Clear & Resume", () =>
      {
        _activeCrate.RequestClearLoopFlag();
        _statusMessage = "Loop flag cleared.";
        _needsRebuild = true;
      });
    }

    switch (_tab)
    {
      case ActiveTab.Rules:
        BuildRulesTab();
        break;
      case ActiveTab.Presets:
        BuildPresetsTab();
        break;
      case ActiveTab.Settings:
        BuildSettingsTab();
        break;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI content construction.")]
  private void BuildRulesTab()
  {
    if (_contentRoot == null) return;

    if (_workingSettings.Role == LogisticsCrateRole.Collector)
    {
      var subTabRow = CreateHorizontalRow(_contentRoot, 34f);
      var pullLabel = _collectorSubTab == CollectorSubTab.PullFilters
        ? $"[ Pull Filters ({_workingSettings.PullFilterItems.Count}) ]"
        : $"Pull Filters ({_workingSettings.PullFilterItems.Count})";
      var supplyLabel = _collectorSubTab == CollectorSubTab.SupplyFilters
        ? $"[ Supply Filters ({_workingSettings.ItemRules.Count}) ]"
        : $"Supply Filters ({_workingSettings.ItemRules.Count})";

      CreateButton(subTabRow, pullLabel, () =>
      {
        _collectorSubTab = CollectorSubTab.PullFilters;
        _needsRebuild = true;
      });
      CreateButton(subTabRow, supplyLabel, () =>
      {
        _collectorSubTab = CollectorSubTab.SupplyFilters;
        _needsRebuild = true;
      });

      if (_collectorSubTab == CollectorSubTab.PullFilters)
      {
        BuildCollectorPullFilterSection();
        return;
      }

      BuildCollectorSupplyHeader();
      if (!_workingSettings.ActAsSupplyCrate)
      {
        CreateLabel(_contentRoot, "Supply mode is OFF. Enable Supply above to let Demand and Buffer crates pull items from this collector.", 14, TextAnchor.MiddleLeft, Color.gray, bold: false);
        return;
      }
    }

    var isSupplyLike = _workingSettings.Role == LogisticsCrateRole.Supply || _workingSettings.Role == LogisticsCrateRole.Collector;
    if (isSupplyLike)
    {
      var supplyAllRow = CreateHorizontalRow(_contentRoot, 32f);
      CreateCheckbox(supplyAllRow, _workingSettings.SupplyAllItems, isChecked =>
      {
        _workingSettings.SupplyAllItems = isChecked;
        CommitWorkingSettings(isChecked
          ? "Supply All Items: ON (supplying all items in storage grid)."
          : "Supply All Items: OFF (applying item filters below).");
      });
      CreateLabel(
        supplyAllRow,
        "Supply All Items in Storage Grid (uncheck to apply filters)",
        14,
        TextAnchor.MiddleLeft,
        Color.white,
        bold: true);

      if (_workingSettings.SupplyAllItems)
      {
        CreateLabel(
          _contentRoot,
          "All items inside this crate's storage grid are supplied by default to nearby Demand/Buffer crates.",
          14,
          TextAnchor.MiddleLeft,
          Color.gray,
          bold: false);
        if (_workingSettings.ItemRules.Count > 0)
        {
          CreateLabel(
            _contentRoot,
            $"({_workingSettings.ItemRules.Count} saved filter rule(s) paused while Supply All Items is checked.)",
            13,
            TextAnchor.MiddleLeft,
            new Color(0.95f, 0.78f, 0.35f),
            bold: false);
        }
        return;
      }
    }

    LogisticsItemPickerWidget.Build(
      _contentRoot,
      _pickerState,
      new LogisticsItemPickerWidget.PickerOptions
      {
        HeaderTitle = isSupplyLike
          ? "Supply / Export Item Rule (Select from Inventory or Search Below)"
          : "Item Rule Picker (Select from Inventory or Search Below)",
        QuantityLabel = isSupplyLike ? "ExportCap" : "Qty",
        MinQuantity = 0,
        ShowQuantityControls = true,
        ShowReserve = isSupplyLike,
        AllowAnyItem = false,
        PrimaryActionLabel = isSupplyLike ? "Add / Update Supply Rule" : "Add / Update Rule",
        OnPrimaryAction = () =>
        {
          if (string.IsNullOrWhiteSpace(_pickerState.SelectedItemPrefab))
          {
            _statusMessage = "Error: Select an item from inventory or search results first.";
            _needsRebuild = true;
            return;
          }

          _workingSettings.UpsertRule(new LogisticsItemRule(
            _pickerState.SelectedItemPrefab,
            _pickerState.Quantity,
            _pickerState.Reserve));
          CommitWorkingSettings($"Rule saved for {_pickerState.SelectedItemPrefab}.");
        },
        OnChanged = () => _needsRebuild = true
      });

    // Active Rules List
    var rulesHeader = isSupplyLike
      ? $"Active Supply Rules ({_workingSettings.ItemRules.Count})"
      : $"Active Rules ({_workingSettings.ItemRules.Count})";
    CreateLabel(_contentRoot, rulesHeader, 16, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, bold: true);
    if (_workingSettings.ItemRules.Count == 0)
    {
      var emptyMsg = isSupplyLike
        ? "No filter rules configured. Add rules above or check 'Supply All Items' to export everything."
        : "No item rules configured yet.";
      CreateLabel(_contentRoot, emptyMsg, 14, TextAnchor.MiddleLeft, Color.gray, bold: false);
      return;
    }

    for (var i = 0; i < _workingSettings.ItemRules.Count; i++)
    {
      var rule = _workingSettings.ItemRules[i];
      var row = CreateHorizontalRow(_contentRoot, 32f);
      var ruleText = isSupplyLike
        ? $"{rule.ItemPrefabName} | ExportCap: {(rule.TargetQuantity == 0 ? "All" : rule.TargetQuantity.ToString())} | Reserve: {rule.MinReserve}"
        : $"{rule.ItemPrefabName} | Target Qty: {rule.TargetQuantity}";
      CreateLabel(row, ruleText, 14, TextAnchor.MiddleLeft, Color.white, bold: false);

      var capturedRule = rule;
      CreateButton(row, "-10", () =>
      {
        var copy = capturedRule.Clone();
        copy.TargetQuantity = Math.Max(0, copy.TargetQuantity - 10);
        _workingSettings.UpsertRule(copy);
        CommitWorkingSettings($"Updated {copy.ItemPrefabName} qty to {copy.TargetQuantity}.");
      });
      CreateButton(row, "+10", () =>
      {
        var copy = capturedRule.Clone();
        copy.TargetQuantity += 10;
        _workingSettings.UpsertRule(copy);
        CommitWorkingSettings($"Updated {copy.ItemPrefabName} qty to {copy.TargetQuantity}.");
      });
      CreateButton(row, "Remove", () =>
      {
        _workingSettings.RemoveRule(capturedRule.ItemPrefabName, capturedRule.MatchExactQuality, capturedRule.Quality);
        CommitWorkingSettings($"Removed {capturedRule.ItemPrefabName}.");
      });
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI content construction.")]
  private void BuildCollectorSupplyHeader()
  {
    if (_contentRoot == null) return;

    CreateLabel(_contentRoot, "Supply / Export Mode (What Demand & Buffer Crates Can Pull)", 16, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, bold: true);

    var supplyRow = CreateHorizontalRow(_contentRoot, 32f);
    CreateLabel(supplyRow, $"Act as Supply Crate: {(_workingSettings.ActAsSupplyCrate ? "ON (Exports Pulled Items)" : "OFF")}", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateButton(supplyRow, _workingSettings.ActAsSupplyCrate ? "Disable Supply" : "Enable Supply", () =>
    {
      _workingSettings.ActAsSupplyCrate = !_workingSettings.ActAsSupplyCrate;
      CommitWorkingSettings($"Act as Supply Crate: {(_workingSettings.ActAsSupplyCrate ? "ON" : "OFF")}.");
    });
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI content construction.")]
  private void BuildCollectorPullFilterSection()
  {
    if (_contentRoot == null) return;

    CreateLabel(_contentRoot, "Ground-Pull Filter (Items Vacuumed From Ground)", 16, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, bold: true);

    var modeRow = CreateHorizontalRow(_contentRoot, 32f);
    CreateLabel(modeRow, $"Pull Mode: {_workingSettings.PullFilterMode}", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateButton(modeRow, "Allow All", () =>
    {
      _workingSettings.PullFilterMode = LogisticsPullFilterMode.AllowAll;
      CommitWorkingSettings("Pull filter set to Allow All.");
    });
    CreateButton(modeRow, "Allow List", () =>
    {
      _workingSettings.PullFilterMode = LogisticsPullFilterMode.AllowList;
      CommitWorkingSettings("Pull filter set to Allow List.");
    });
    CreateButton(modeRow, "Exclude List", () =>
    {
      _workingSettings.PullFilterMode = LogisticsPullFilterMode.ExcludeList;
      CommitWorkingSettings("Pull filter set to Exclude List.");
    });

    var populateRow = CreateHorizontalRow(_contentRoot, 32f);
    CreateButton(populateRow, "+ From Crate", () =>
    {
      var inv = _activeCrate?.NativeContainer?.GetInventory();
      var added = AddInventoryItemsToPullFilter(inv);
      CommitWorkingSettings($"Added {added} item(s) from crate to pull filter.");
    });
    CreateButton(populateRow, "+ From Player Inv", () =>
    {
      var inv = Player.m_localPlayer != null ? Player.m_localPlayer.GetInventory() : null;
      var added = AddInventoryItemsToPullFilter(inv);
      CommitWorkingSettings($"Added {added} item(s) from player inventory to pull filter.");
    });
    CreateButton(populateRow, "Clear Filter", () =>
    {
      _workingSettings.ClearPullFilterItems();
      CommitWorkingSettings("Cleared pull filter items.");
    });

    LogisticsItemPickerWidget.Build(
      _contentRoot,
      _pickerState,
      new LogisticsItemPickerWidget.PickerOptions
      {
        HeaderTitle = "Add Item to Pull Filter (Select from Inventory or Search Below)",
        ShowQuantityControls = false,
        ShowReserve = false,
        AllowAnyItem = false,
        PrimaryActionLabel = "Add to Pull Filter",
        OnPrimaryAction = () =>
        {
          if (string.IsNullOrWhiteSpace(_pickerState.SelectedItemPrefab))
          {
            _statusMessage = "Error: Select an item from inventory or search results first.";
            _needsRebuild = true;
            return;
          }

          if (_workingSettings.AddPullFilterItem(_pickerState.SelectedItemPrefab))
          {
            CommitWorkingSettings($"Added {_pickerState.SelectedItemPrefab} to pull filter.");
          }
          else
          {
            _statusMessage = $"{_pickerState.SelectedItemPrefab} is already in pull filter.";
            _needsRebuild = true;
          }
        },
        OnChanged = () => _needsRebuild = true
      });

    var manager = LogisticsManager.EnsureInstance();
    var presets = manager != null ? manager.Presets.GetAll(null) : null;
    if (presets != null && presets.Count > 0)
    {
      CreateLabel(_contentRoot, "Add Item IDs from Preset (Ignores Quantities)", 14, TextAnchor.MiddleLeft, Color.cyan, bold: true);
      for (var i = 0; i < presets.Count; i++)
      {
        var preset = presets[i];
        var presetRow = CreateHorizontalRow(_contentRoot, 28f);
        CreateLabel(presetRow, $"{preset.Name} ({preset.Rules.Count} items)", 13, TextAnchor.MiddleLeft, Color.white, bold: false);
        var capturedPreset = preset;
        CreateButton(presetRow, "+ Add to Pull Filter", () =>
        {
          var added = _workingSettings.AddPullFilterItemsFromPreset(capturedPreset);
          CommitWorkingSettings($"Added {added} item(s) from preset '{capturedPreset.Name}' to pull filter.");
        });
      }
    }

    CreateLabel(_contentRoot, $"Pull Filter Items ({_workingSettings.PullFilterItems.Count})", 14, TextAnchor.MiddleLeft, Color.white, bold: true);
    if (_workingSettings.PullFilterItems.Count == 0)
    {
      var emptyHint = _workingSettings.PullFilterMode == LogisticsPullFilterMode.AllowList
        ? "Allow List is empty — collector will not pick up any items until you add at least one."
        : "No pull filter items configured.";
      CreateLabel(_contentRoot, emptyHint, 13, TextAnchor.MiddleLeft, Color.gray, bold: false);
      return;
    }

    for (var i = 0; i < _workingSettings.PullFilterItems.Count; i++)
    {
      var itemName = _workingSettings.PullFilterItems[i];
      var itemRow = CreateHorizontalRow(_contentRoot, 28f);
      CreateLabel(itemRow, itemName, 13, TextAnchor.MiddleLeft, Color.white, bold: false);
      var captured = itemName;
      CreateButton(itemRow, "Remove", () =>
      {
        _workingSettings.RemovePullFilterItem(captured);
        CommitWorkingSettings($"Removed {captured} from pull filter.");
      });
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Inventory integration boundary.")]
  private int AddInventoryItemsToPullFilter(Inventory? inventory)
  {
    if (inventory == null) return 0;
    var items = inventory.GetAllItems();
    var added = 0;
    for (var i = 0; i < items.Count; i++)
    {
      var item = items[i];
      if (item == null || item.m_stack <= 0) continue;
      var prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared?.m_name ?? string.Empty;
      if (_workingSettings.AddPullFilterItem(prefabName))
      {
        added++;
      }
    }

    return added;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI content construction.")]
  private void BuildPresetsTab()
  {
    if (_contentRoot == null) return;
    var manager = LogisticsManager.EnsureInstance();
    if (manager == null) return;

    CreateLabel(_contentRoot, "Save Current Crate Rules as Preset (JSON)", 16, TextAnchor.MiddleLeft, Color.cyan, bold: true);
    var saveRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateInputField(saveRow, _presetNameInput, "Preset name...", val => _presetNameInput = val ?? string.Empty);
    CreateButton(saveRow, _presetSaveScope == LogisticsPresetScope.Local ? "Scope: Local" : "Scope: World Synced", () =>
    {
      _presetSaveScope = _presetSaveScope == LogisticsPresetScope.Local
        ? LogisticsPresetScope.ServerSynced
        : LogisticsPresetScope.Local;
      _needsRebuild = true;
    });
    CreateButton(saveRow, "Save New", () => SaveCurrentAsPreset(existingId: null));

    if (!string.IsNullOrEmpty(_workingSettings.PresetId) && _workingSettings.IsPresetForked)
    {
      var forkRow = CreateHorizontalRow(_contentRoot, 32f);
      CreateLabel(forkRow, $"Forked from '{_workingSettings.PresetId}' — save changes back?", 14, TextAnchor.MiddleLeft, Color.yellow, bold: false);
      CreateButton(forkRow, "Update Linked Preset", () => SaveCurrentAsPreset(existingId: _workingSettings.PresetId));
      CreateButton(forkRow, "Detach", () =>
      {
        _workingSettings.DetachPreset();
        CommitWorkingSettings("Detached from preset.");
      });
    }

    // Filter row
    var filterRow = CreateHorizontalRow(_contentRoot, 32f);
    CreateButton(filterRow, "All", () => { _presetFilterScope = null; _needsRebuild = true; });
    CreateButton(filterRow, "Local", () => { _presetFilterScope = LogisticsPresetScope.Local; _needsRebuild = true; });
    CreateButton(filterRow, "World Synced", () => { _presetFilterScope = LogisticsPresetScope.ServerSynced; _needsRebuild = true; });

    var presets = manager.Presets.GetAll(_presetFilterScope);
    CreateLabel(_contentRoot, $"Available Presets ({presets.Count})", 16, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, bold: true);

    for (var i = 0; i < presets.Count; i++)
    {
      var p = presets[i];
      var row = CreateHorizontalRow(_contentRoot, 32f);
      var scopeTag = p.Scope == LogisticsPresetScope.ServerSynced ? "[World]" : "[Local]";
      CreateLabel(row, $"{scopeTag} {p.Name} (v{p.Version}, {p.Rules.Count} rules)", 14, TextAnchor.MiddleLeft, Color.white, bold: false);

      var captured = p;
      var applyLabel = _workingSettings.Role == LogisticsCrateRole.Collector ? "Apply Supply" : "Apply";
      CreateButton(row, applyLabel, () =>
      {
        _workingSettings.ApplyPreset(captured);
        CommitWorkingSettings($"Applied preset '{captured.Name}'.");
      });
      if (_workingSettings.Role == LogisticsCrateRole.Collector)
      {
        CreateButton(row, "+ Pull Filter", () =>
        {
          var added = _workingSettings.AddPullFilterItemsFromPreset(captured);
          CommitWorkingSettings($"Added {added} item(s) from preset '{captured.Name}' to pull filter.");
        });
      }
      CreateButton(row, "Delete", () =>
      {
        if (captured.Scope == LogisticsPresetScope.Local)
        {
          manager.DeleteLocalPreset(captured.Id);
        }
        else if (ZNet.instance != null && ZNet.instance.IsServer())
        {
          manager.Server_DeletePreset(captured.Id);
        }
        else
        {
          LogisticsRPC.RequestDeletePreset(captured.Id);
        }
        _statusMessage = $"Deleted preset '{captured.Name}'.";
        _needsRebuild = true;
      });
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI content construction.")]
  private void BuildSettingsTab()
  {
    if (_contentRoot == null || _activeCrate == null) return;
    var defaults = LogisticsConfig.BuildGlobalDefaults();

    CreateLabel(_contentRoot, "Per-Chest Overrides (Unset values inherit Global / Chest-Type Defaults)", 16, TextAnchor.MiddleLeft, Color.cyan, bold: true);

    // Enabled toggle
    var enableRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateLabel(enableRow, $"Logistics Active: {(_workingSettings.Enabled ? "ON" : "OFF")}", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateButton(enableRow, _workingSettings.Enabled ? "Disable" : "Enable", () =>
    {
      _workingSettings.Enabled = !_workingSettings.Enabled;
      CommitWorkingSettings($"Crate {(_workingSettings.Enabled ? "enabled" : "disabled")}.");
    });

    // Channel ID
    var chanRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateLabel(chanRow, "Channel ID:", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateInputField(chanRow, _channelInput, "default", val => _channelInput = val ?? string.Empty);
    CreateButton(chanRow, "Apply Channel", () =>
    {
      _workingSettings.ChannelId = string.IsNullOrWhiteSpace(_channelInput) ? LogisticsCrateSettings.DefaultChannelId : _channelInput.Trim();
      CommitWorkingSettings($"Channel set to '{_workingSettings.NormalizedChannelId}'.");
    });

    // Transfer Radius + Preview Ring
    var effRadius = _workingSettings.ResolveTransferRadius(defaults);
    var radiusTag = _workingSettings.TransferRadiusOverride.HasValue ? $"{effRadius:0.#}m (Custom)" : $"{effRadius:0.#}m (Default)";
    var radiusRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateLabel(radiusRow, $"Transfer Radius: {radiusTag}", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateButton(radiusRow, "-2m", () =>
    {
      _workingSettings.TransferRadiusOverride = Mathf.Max(2f, effRadius - 2f);
      CommitWorkingSettings($"Radius set to {_workingSettings.ResolveTransferRadius(defaults):0.#}m.");
    });
    CreateButton(radiusRow, "+2m", () =>
    {
      _workingSettings.TransferRadiusOverride = Mathf.Min(defaults.MaxAllowedTransferRadius, effRadius + 2f);
      CommitWorkingSettings($"Radius set to {_workingSettings.ResolveTransferRadius(defaults):0.#}m.");
    });
    CreateButton(radiusRow, "Default", () =>
    {
      _workingSettings.TransferRadiusOverride = null;
      CommitWorkingSettings("Radius reset to global default.");
    });
    CreateButton(radiusRow, _activeCrate.IsRadiusRingVisible ? "Hide Ring" : "Show Ring", () =>
    {
      _activeCrate.SetRadiusRingVisible(!_activeCrate.IsRadiusRingVisible);
      _needsRebuild = true;
    });

    // Require Docked at Station (3-state: Inherit / Proximity / Docked-Only)
    var effDocked = _workingSettings.ResolveRequireDockedAtStation(defaults);
    var dockedModeText = !_workingSettings.RequireDockedAtStation.HasValue
      ? $"Inherit Default ({(effDocked ? "Docked-Only" : "Proximity Sync")})"
      : _workingSettings.RequireDockedAtStation.Value
        ? "Only When Docked at Station"
        : "Proximity Sync (Always)";
    var dockedRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateLabel(dockedRow, $"Vehicle Sync Mode: {dockedModeText}", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateButton(dockedRow, "Cycle Mode", () =>
    {
      _workingSettings.RequireDockedAtStation = !_workingSettings.RequireDockedAtStation.HasValue
        ? true
        : _workingSettings.RequireDockedAtStation.Value
          ? false
          : (bool?)null;
      CommitWorkingSettings("Updated vehicle docked/proximity sync mode.");
    });

    // Proximity Dwell Seconds
    var effDwell = _workingSettings.ResolveProximityDwellSeconds(defaults);
    var dwellRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateLabel(dwellRow, $"Proximity Dwell: {effDwell:0.#}s {(_workingSettings.ProximityDwellOverride.HasValue ? "(Custom)" : "(Default)")}", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateButton(dwellRow, "-1s", () =>
    {
      _workingSettings.ProximityDwellOverride = Mathf.Max(0f, effDwell - 1f);
      CommitWorkingSettings($"Proximity dwell set to {_workingSettings.ResolveProximityDwellSeconds(defaults):0.#}s.");
    });
    CreateButton(dwellRow, "+1s", () =>
    {
      _workingSettings.ProximityDwellOverride = Mathf.Min(60f, effDwell + 1f);
      CommitWorkingSettings($"Proximity dwell set to {_workingSettings.ResolveProximityDwellSeconds(defaults):0.#}s.");
    });
    CreateButton(dwellRow, "Default", () =>
    {
      _workingSettings.ProximityDwellOverride = null;
      CommitWorkingSettings("Dwell reset to default.");
    });

    // Stack Rate (Stacks per Interval + Interval Seconds)
    var effStacks = _workingSettings.ResolveStacksPerTransfer(defaults);
    var effInterval = _workingSettings.ResolveTransferIntervalSeconds(defaults);
    var rateRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateLabel(rateRow, $"Transfer Rate: {effStacks} stack(s) / {effInterval:0.#}s", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateButton(rateRow, "-Stack", () =>
    {
      _workingSettings.StacksPerTransferOverride = Math.Max(1, effStacks - 1);
      CommitWorkingSettings($"Stacks/transfer set to {_workingSettings.ResolveStacksPerTransfer(defaults)}.");
    });
    CreateButton(rateRow, "+Stack", () =>
    {
      _workingSettings.StacksPerTransferOverride = Math.Min(24, effStacks + 1);
      CommitWorkingSettings($"Stacks/transfer set to {_workingSettings.ResolveStacksPerTransfer(defaults)}.");
    });
    CreateButton(rateRow, "-1s", () =>
    {
      var minInterval = Mathf.Clamp(defaults.MinTransferIntervalSeconds, 0.25f, 10f);
      _workingSettings.TransferIntervalOverride = Mathf.Max(minInterval, effInterval - 1f);
      CommitWorkingSettings($"Transfer interval set to {_workingSettings.ResolveTransferIntervalSeconds(defaults):0.#}s.");
    });
    CreateButton(rateRow, "+1s", () =>
    {
      _workingSettings.TransferIntervalOverride = Mathf.Min(120f, effInterval + 1f);
      CommitWorkingSettings($"Transfer interval set to {_workingSettings.ResolveTransferIntervalSeconds(defaults):0.#}s.");
    });

    // Same-Vehicle Toggle & Reset All
    var miscRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateButton(miscRow, $"Same-Vehicle Sync: {(_workingSettings.AllowSameVehicleTransfer ? "ON" : "OFF")}", () =>
    {
      _workingSettings.AllowSameVehicleTransfer = !_workingSettings.AllowSameVehicleTransfer;
      CommitWorkingSettings("Updated same-vehicle transfer setting.");
    });
    CreateButton(miscRow, "Reset All Overrides to Global Defaults", () =>
    {
      _workingSettings.ClearOverridesToDefaults();
      CommitWorkingSettings("All per-chest overrides reset to global defaults.");
    });
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI adapter forwarding to LogisticsManager.")]
  private void SaveCurrentAsPreset(string? existingId)
  {
    var manager = LogisticsManager.EnsureInstance();
    if (manager == null) return;

    var name = string.IsNullOrWhiteSpace(_presetNameInput)
      ? (string.IsNullOrEmpty(existingId) ? $"{_workingSettings.Role} Preset" : existingId)
      : _presetNameInput.Trim();
    var author = Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerName() : string.Empty;

    var saved = manager.Presets.SaveFromCrate(
      _workingSettings,
      name,
      _presetSaveScope,
      existingPresetId: existingId,
      author: author);

    if (_presetSaveScope == LogisticsPresetScope.Local)
    {
      manager.SaveLocalPresetToDisk(saved);
    }
    else if (ZNet.instance != null && ZNet.instance.IsServer())
    {
      manager.Server_UpsertPreset(saved);
    }
    else
    {
      LogisticsRPC.RequestUpsertPreset(saved);
    }

    CommitWorkingSettings($"Saved preset '{saved.Name}' ({saved.Scope}).");
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI adapter forwarding to the crate component.")]
  private void CommitWorkingSettings(string status)
  {
    _statusMessage = status;
    _activeCrate?.CommitSettingsChange(_workingSettings.Clone());
    _needsRebuild = true;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI widget factory.")]
  private static Transform CreateHorizontalRow(Transform parent, float height)
  {
    var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    row.transform.SetParent(parent, false);
    var hlg = row.GetComponent<HorizontalLayoutGroup>();
    hlg.spacing = 6f;
    hlg.childControlWidth = true;
    hlg.childControlHeight = true;
    hlg.childForceExpandWidth = false;
    hlg.childForceExpandHeight = true;
    var le = row.GetComponent<LayoutElement>();
    le.minHeight = height;
    le.preferredHeight = height;
    return row.transform;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI widget factory.")]
  private static Text CreateLabel(Transform parent, string text, int fontSize, TextAnchor align, Color color, bool bold)
  {
    var go = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var t = go.GetComponent<Text>();
    t.text = text;
    t.font = GUIManager.Instance != null ? GUIManager.Instance.AveriaSerif : Resources.GetBuiltinResource<Font>("Arial.ttf");
    t.fontSize = fontSize;
    t.alignment = align;
    t.color = color;
    t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
    t.horizontalOverflow = HorizontalWrapMode.Wrap;
    var le = go.GetComponent<LayoutElement>();
    le.flexibleWidth = 1f;
    le.minHeight = fontSize + 8f;
    return t;
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI widget factory.")]
  private static void CreateCheckbox(Transform parent, bool initialValue, Action<bool> onChanged)
  {
    if (GUIManager.Instance == null) return;
    var toggleGo = GUIManager.Instance.CreateToggle(parent, 28f, 28f);
    var le = toggleGo.GetComponent<LayoutElement>() ?? toggleGo.AddComponent<LayoutElement>();
    le.minWidth = 28f;
    le.preferredWidth = 28f;
    le.minHeight = 28f;
    le.preferredHeight = 28f;

    var toggle = toggleGo.GetComponent<Toggle>();
    if (toggle != null)
    {
      toggle.SetIsOnWithoutNotify(initialValue);
      toggle.onValueChanged.AddListener(val => onChanged(val));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI widget factory.")]
  private static void CreateButton(Transform parent, string label, Action onClick)
  {
    if (GUIManager.Instance == null) return;
    var btnGo = GUIManager.Instance.CreateButton(
      text: label,
      parent: parent,
      anchorMin: new Vector2(0.5f, 0.5f),
      anchorMax: new Vector2(0.5f, 0.5f),
      position: Vector2.zero,
      width: 120f,
      height: 30f);
    var le = btnGo.GetComponent<LayoutElement>() ?? btnGo.AddComponent<LayoutElement>();
    le.minWidth = 85f;
    le.preferredWidth = Math.Max(90f, label.Length * 8.5f + 24f);
    le.minHeight = 28f;

    var btn = btnGo.GetComponent<Button>();
    if (btn != null)
    {
      btn.onClick.AddListener(() => onClick());
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Unity uGUI widget factory.")]
  private static void CreateInputField(Transform parent, string initialValue, string placeholder, Action<string> onEndEdit)
  {
    if (GUIManager.Instance == null) return;
    var inputGo = GUIManager.Instance.CreateInputField(
      parent: parent,
      anchorMin: new Vector2(0.5f, 0.5f),
      anchorMax: new Vector2(0.5f, 0.5f),
      position: Vector2.zero,
      contentType: InputField.ContentType.Standard,
      placeholderText: placeholder,
      fontSize: 14,
      width: 220f,
      height: 30f);
    var le = inputGo.GetComponent<LayoutElement>() ?? inputGo.AddComponent<LayoutElement>();
    le.flexibleWidth = 1f;
    le.minWidth = 160f;
    le.minHeight = 28f;

    var field = inputGo.GetComponent<InputField>();
    if (field != null)
    {
      field.text = initialValue ?? string.Empty;
      field.onEndEdit.AddListener(val => onEndEdit(val));
    }
  }
}
