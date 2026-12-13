using System;
using System.Collections.Generic;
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
  private enum ActiveTab
  {
    Rules = 0,
    Presets = 1,
    Settings = 2
  }

  private struct CatalogItemEntry
  {
    public string PrefabName;
    public string DisplayName;
    public int MaxStackSize;
  }

  private bool _isOpen;
  private bool _needsRebuild;
  private ActiveTab _tab = ActiveTab.Rules;
  private LogisticsCrateComponent? _activeCrate;
  private LogisticsCrateSettings _workingSettings = new();

  private string _searchQuery = string.Empty;
  private bool _showAllInventoryItems;
  private string _selectedItemPrefab = string.Empty;
  private int _selectedItemQuantity = 50;
  private int _selectedItemReserve;
  private string _presetNameInput = string.Empty;
  private LogisticsPresetScope _presetSaveScope = LogisticsPresetScope.Local;
  private LogisticsPresetScope? _presetFilterScope;
  private string _channelInput = LogisticsCrateSettings.DefaultChannelId;
  private string _statusMessage = string.Empty;

  private readonly List<CatalogItemEntry> _itemCatalog = new();
  private bool _catalogBuilt;

  private GameObject? _canvasRoot;
  private GameObject? _panelRoot;
  private Transform? _contentRoot;
  private Text? _titleText;
  private Text? _statusText;

  private void OnEnable()
  {
    LogisticsUIEvents.OpenCrateRequested += OpenForCrate;
    if (LogisticsManager.Instance != null)
    {
      LogisticsManager.Instance.OnPresetsChanged += HandlePresetsChanged;
    }
  }

  private void OnDisable()
  {
    LogisticsUIEvents.OpenCrateRequested -= OpenForCrate;
    if (LogisticsManager.Instance != null)
    {
      LogisticsManager.Instance.OnPresetsChanged -= HandlePresetsChanged;
    }
    Close();
  }

  private void HandlePresetsChanged()
  {
    if (_isOpen && _tab == ActiveTab.Presets)
    {
      _needsRebuild = true;
    }
  }

  public void OpenForCrate(LogisticsCrateComponent crate)
  {
    if (crate == null) return;
    _activeCrate = crate;
    _workingSettings = crate.GetCurrentSettings().Clone();
    _channelInput = _workingSettings.NormalizedChannelId;
    _statusMessage = string.Empty;
    _tab = ActiveTab.Rules;

    EnsureCatalogBuilt();
    EnsurePanelCreated();
    if (_panelRoot == null) return;

    _isOpen = true;
    _panelRoot.SetActive(true);
    GUIManager.BlockInput(true);
    RebuildContent();
  }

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

  private void LateUpdate()
  {
    if (!_isOpen || !_needsRebuild) return;
    _needsRebuild = false;
    RebuildContent();
  }

  private void EnsureCatalogBuilt()
  {
    if (_catalogBuilt || ObjectDB.instance == null) return;
    _itemCatalog.Clear();

    var items = ObjectDB.instance.m_items;
    if (items == null) return;

    for (var i = 0; i < items.Count; i++)
    {
      var go = items[i];
      if (go == null) continue;
      var drop = go.GetComponent<ItemDrop>();
      if (drop == null || drop.m_itemData?.m_shared == null) continue;

      var shared = drop.m_itemData.m_shared;
      var localized = Localization.instance != null
        ? Localization.instance.Localize(shared.m_name)
        : shared.m_name;

      _itemCatalog.Add(new CatalogItemEntry
      {
        PrefabName = go.name,
        DisplayName = string.IsNullOrWhiteSpace(localized) ? go.name : localized,
        MaxStackSize = Math.Max(1, shared.m_maxStackSize)
      });
    }

    _itemCatalog.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
    _catalogBuilt = true;
  }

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

  private void BuildRulesTab()
  {
    if (_contentRoot == null) return;

    // 1-Slot Item Detector (quick-detect from player's held/inventory items without consuming)
    CreateLabel(_contentRoot, "1-Slot Item Detector (Select from Inventory or Search Below)", 16, TextAnchor.MiddleLeft, Color.cyan, bold: true);
    var detectorRow = CreateHorizontalRow(_contentRoot, 34f);
    var detectedLabel = string.IsNullOrEmpty(_selectedItemPrefab)
      ? "Selected Item: (none)"
      : $"Selected: {_selectedItemPrefab} | Qty: {_selectedItemQuantity} | Reserve: {_selectedItemReserve}";
    CreateLabel(detectorRow, detectedLabel, 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateButton(detectorRow, "-10", () => { _selectedItemQuantity = Math.Max(0, _selectedItemQuantity - 10); _needsRebuild = true; });
    CreateButton(detectorRow, "+10", () => { _selectedItemQuantity += 10; _needsRebuild = true; });
    CreateButton(detectorRow, "+50", () => { _selectedItemQuantity += 50; _needsRebuild = true; });
    CreateButton(detectorRow, "Add / Update Rule", () =>
    {
      if (string.IsNullOrWhiteSpace(_selectedItemPrefab))
      {
        _statusMessage = "Select an item from inventory or search results first.";
        _needsRebuild = true;
        return;
      }

      _workingSettings.UpsertRule(new LogisticsItemRule(_selectedItemPrefab, _selectedItemQuantity, _selectedItemReserve));
      CommitWorkingSettings($"Rule saved for {_selectedItemPrefab}.");
    });

    // Collect ALL unique items from player's current inventory (sorted alphabetically)
    var player = Player.m_localPlayer;
    var uniqueInvItems = new List<CatalogItemEntry>();
    if (player != null && player.GetInventory() != null)
    {
      var invItems = player.GetInventory().GetAllItems();
      var seen = new HashSet<string>(StringComparer.Ordinal);
      for (var i = 0; i < invItems.Count; i++)
      {
        var item = invItems[i];
        var prefab = LogisticsZdoInventoryHelper.GetItemPrefabName(item);
        if (string.IsNullOrEmpty(prefab) || !seen.Add(prefab)) continue;
        var displayName = item.m_shared != null && !string.IsNullOrEmpty(item.m_shared.m_name)
          ? (Localization.instance != null ? Localization.instance.Localize(item.m_shared.m_name) : item.m_shared.m_name)
          : prefab;
        var maxStack = item.m_shared != null ? Math.Max(1, item.m_shared.m_maxStackSize) : 50;
        uniqueInvItems.Add(new CatalogItemEntry
        {
          PrefabName = prefab,
          DisplayName = displayName,
          MaxStackSize = maxStack
        });
      }
      uniqueInvItems.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
    }

    // Inventory Dropdown + Collapsible "Show all inventory items" toggle
    var invControlRow = CreateHorizontalRow(_contentRoot, 34f);
    if (uniqueInvItems.Count > 0)
    {
      var dropGo = GUIManager.Instance.CreateDropDown(
        parent: invControlRow,
        anchorMin: new Vector2(0.5f, 0.5f),
        anchorMax: new Vector2(0.5f, 0.5f),
        position: Vector2.zero,
        fontSize: 14,
        width: 420f,
        height: 32f);
      var dropLe = dropGo.GetComponent<LayoutElement>() ?? dropGo.AddComponent<LayoutElement>();
      dropLe.flexibleWidth = 1f;
      dropLe.preferredHeight = 32f;

      var dropdown = dropGo.GetComponent<Dropdown>();
      if (dropdown != null)
      {
        var options = new List<string>(uniqueInvItems.Count + 1)
        {
          $"Select from Inventory ({uniqueInvItems.Count} items)..."
        };
        var selectedIdx = 0;
        for (var i = 0; i < uniqueInvItems.Count; i++)
        {
          var entry = uniqueInvItems[i];
          options.Add($"{entry.DisplayName} ({entry.PrefabName})");
          if (string.Equals(entry.PrefabName, _selectedItemPrefab, StringComparison.Ordinal))
          {
            selectedIdx = i + 1;
          }
        }
        dropdown.ClearOptions();
        dropdown.AddOptions(options);
        dropdown.SetValueWithoutNotify(selectedIdx);
        dropdown.onValueChanged.AddListener(idx =>
        {
          if (idx <= 0 || idx > uniqueInvItems.Count) return;
          var chosen = uniqueInvItems[idx - 1];
          _selectedItemPrefab = chosen.PrefabName;
          _selectedItemQuantity = chosen.MaxStackSize;
          _needsRebuild = true;
        });
      }

      var toggleLabel = _showAllInventoryItems
        ? "Hide Inventory Items"
        : $"Show All Inventory Items ({uniqueInvItems.Count})";
      CreateButton(invControlRow, toggleLabel, () =>
      {
        _showAllInventoryItems = !_showAllInventoryItems;
        _needsRebuild = true;
      });
    }
    else
    {
      CreateLabel(invControlRow, "Inventory is empty — use Search Items below.", 13, TextAnchor.MiddleLeft, Color.gray, bold: false);
    }

    // Collapsible bounded scrollable inventory grid (hidden by default, capped height so it never exceeds panel)
    if (_showAllInventoryItems && uniqueInvItems.Count > 0)
    {
      var invScrollGo = new GameObject("InventoryScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(Image), typeof(LayoutElement));
      invScrollGo.transform.SetParent(_contentRoot, false);
      var invScrollLe = invScrollGo.GetComponent<LayoutElement>();
      invScrollLe.preferredHeight = 160f;
      invScrollLe.minHeight = 90f;
      invScrollGo.GetComponent<Image>().color = new Color(0.06f, 0.06f, 0.08f, 0.92f);

      var invViewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
      invViewport.transform.SetParent(invScrollGo.transform, false);
      var invVpRect = invViewport.GetComponent<RectTransform>();
      invVpRect.anchorMin = Vector2.zero;
      invVpRect.anchorMax = Vector2.one;
      invVpRect.offsetMin = new Vector2(6f, 6f);
      invVpRect.offsetMax = new Vector2(-6f, -6f);

      var invContent = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
      invContent.transform.SetParent(invViewport.transform, false);
      var invContentRect = invContent.GetComponent<RectTransform>();
      invContentRect.anchorMin = new Vector2(0f, 1f);
      invContentRect.anchorMax = new Vector2(1f, 1f);
      invContentRect.pivot = new Vector2(0.5f, 1f);
      invContentRect.offsetMin = Vector2.zero;
      invContentRect.offsetMax = Vector2.zero;

      var invContentLayout = invContent.GetComponent<VerticalLayoutGroup>();
      invContentLayout.spacing = 6f;
      invContentLayout.childControlWidth = true;
      invContentLayout.childControlHeight = true;
      invContentLayout.childForceExpandWidth = true;
      invContentLayout.childForceExpandHeight = false;

      var invFitter = invContent.GetComponent<ContentSizeFitter>();
      invFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

      var invScrollRect = invScrollGo.GetComponent<ScrollRect>();
      invScrollRect.viewport = invVpRect;
      invScrollRect.content = invContentRect;
      invScrollRect.horizontal = false;
      invScrollRect.vertical = true;
      invScrollRect.movementType = ScrollRect.MovementType.Clamped;
      invScrollRect.scrollSensitivity = 28f;

      Transform? currentRow = null;
      var colCount = 0;
      for (var i = 0; i < uniqueInvItems.Count; i++)
      {
        if (currentRow == null || colCount >= 4)
        {
          currentRow = CreateHorizontalRow(invContent.transform, 30f);
          colCount = 0;
        }

        var entry = uniqueInvItems[i];
        CreateButton(currentRow, entry.PrefabName, () =>
        {
          _selectedItemPrefab = entry.PrefabName;
          _selectedItemQuantity = entry.MaxStackSize;
          _needsRebuild = true;
        });
        colCount++;
      }
    }

    // Search catalog
    var searchRow = CreateHorizontalRow(_contentRoot, 34f);
    CreateLabel(searchRow, "Search Items:", 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateInputField(searchRow, _searchQuery, "Type item name (e.g. Wood, Iron)...", val =>
    {
      _searchQuery = val ?? string.Empty;
      _needsRebuild = true;
    });

    if (!string.IsNullOrWhiteSpace(_searchQuery))
    {
      var q = _searchQuery.Trim();
      var shown = 0;
      for (var i = 0; i < _itemCatalog.Count && shown < 8; i++)
      {
        var entry = _itemCatalog[i];
        if (entry.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
            entry.PrefabName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
        {
          continue;
        }

        var matchRow = CreateHorizontalRow(_contentRoot, 28f);
        CreateLabel(matchRow, $"{entry.DisplayName} ({entry.PrefabName}) [MaxStack: {entry.MaxStackSize}]", 13, TextAnchor.MiddleLeft, Color.white, bold: false);
        var cap = entry;
        CreateButton(matchRow, "Select", () =>
        {
          _selectedItemPrefab = cap.PrefabName;
          _selectedItemQuantity = cap.MaxStackSize;
          _needsRebuild = true;
        });
        shown++;
      }
    }

    // Active Rules List
    CreateLabel(_contentRoot, $"Active Rules ({_workingSettings.ItemRules.Count})", 16, TextAnchor.MiddleLeft, GUIManager.Instance.ValheimOrange, bold: true);
    if (_workingSettings.ItemRules.Count == 0)
    {
      CreateLabel(_contentRoot, "No item rules configured yet.", 14, TextAnchor.MiddleLeft, Color.gray, bold: false);
      return;
    }

    for (var i = 0; i < _workingSettings.ItemRules.Count; i++)
    {
      var rule = _workingSettings.ItemRules[i];
      var row = CreateHorizontalRow(_contentRoot, 32f);
      var ruleText = _workingSettings.Role == LogisticsCrateRole.Supply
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
      CreateButton(row, "Apply", () =>
      {
        _workingSettings.ApplyPreset(captured);
        CommitWorkingSettings($"Applied preset '{captured.Name}'.");
      });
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
      _workingSettings.TransferIntervalOverride = Mathf.Max(0.5f, effInterval - 1f);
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

  private void CommitWorkingSettings(string status)
  {
    _statusMessage = status;
    _activeCrate?.CommitSettingsChange(_workingSettings.Clone());
    _needsRebuild = true;
  }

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
