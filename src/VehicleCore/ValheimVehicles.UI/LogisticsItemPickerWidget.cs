#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;

namespace ValheimVehicles.UI;

/// <summary>
/// Shared, reusable Valheim-styled item picker widget used by both LogisticsUIPanel
/// (Crate Supply/Demand rules) and RailUIPanel (Schedule Condition Editor).
/// Provides inventory dropdown detection, collapsible inventory grid, ObjectDB catalog
/// search, and quantity/threshold controls.
/// </summary>
public static class LogisticsItemPickerWidget
{
  public struct CatalogItemEntry
  {
    public string PrefabName;
    public string DisplayName;
    public int MaxStackSize;
  }

  public sealed class PickerState
  {
    public string SelectedItemPrefab = string.Empty;
    public int Quantity = 10;
    public int Reserve;
    public string SearchQuery = string.Empty;
    public bool ShowAllInventoryItems;

    public void Reset(string? itemPrefab = null, int quantity = 10, int reserve = 0)
    {
      SelectedItemPrefab = (itemPrefab ?? string.Empty).Trim();
      Quantity = quantity;
      Reserve = reserve;
      SearchQuery = string.Empty;
      ShowAllInventoryItems = false;
    }
  }

  public struct PickerOptions
  {
    public string HeaderTitle;
    public string QuantityLabel;
    public int MinQuantity;
    public bool ShowQuantityControls;
    public bool ShowReserve;
    public bool AllowAnyItem;
    public string? PrimaryActionLabel;
    public Action? OnPrimaryAction;
    public Action? OnChanged;
  }

  private static readonly List<CatalogItemEntry> CachedCatalog = new();
  private static bool _catalogBuilt;

  internal static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;

  [ExcludeFromCodeCoverage(Justification = "Valheim ObjectDB runtime catalog population glue.")]
  public static void EnsureCatalogBuilt()
  {
    if (_catalogBuilt || ObjectDB.instance == null) return;
    CachedCatalog.Clear();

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

      CachedCatalog.Add(new CatalogItemEntry
      {
        PrefabName = go.name,
        DisplayName = string.IsNullOrWhiteSpace(localized) ? go.name : localized,
        MaxStackSize = Math.Max(1, shared.m_maxStackSize)
      });
    }

    CachedCatalog.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
    _catalogBuilt = true;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn GUIManager uGUI item picker widget builder glue.")]
  public static void Build(Transform parent, PickerState state, PickerOptions options)
  {
    if (parent == null || GUIManager.Instance == null) return;
    EnsureCatalogBuilt();

    var header = string.IsNullOrWhiteSpace(options.HeaderTitle)
      ? ResolveText(ModTranslations.LogisticsUI_PickerDefaultHeader, "Item Selector (Inventory or Search)")
      : options.HeaderTitle;
    CreateLabel(parent, header, 15, TextAnchor.MiddleLeft, Color.cyan, bold: true);

    var qtyLabel = string.IsNullOrWhiteSpace(options.QuantityLabel)
      ? ResolveText(ModTranslations.LogisticsUI_Qty, "Qty")
      : options.QuantityLabel;
    var minQty = Math.Max(0, options.MinQuantity);

    // Summary + quantity controls row
    var detectorRow = CreateHorizontalRow(parent, 36f);
    var itemDisplay = string.IsNullOrWhiteSpace(state.SelectedItemPrefab)
      ? (options.AllowAnyItem
        ? ResolveText(ModTranslations.LogisticsUI_PickerAnyItem, "Any Item")
        : ResolveText(ModTranslations.LogisticsUI_PickerNone, "(none)"))
      : state.SelectedItemPrefab;

    string summaryText;
    if (!options.ShowQuantityControls)
    {
      summaryText = string.Format(ResolveText(ModTranslations.LogisticsUI_PickerSelectedItemFormat, "Selected Item: {0}"), itemDisplay);
    }
    else if (options.ShowReserve)
    {
      summaryText = string.Format(ResolveText(ModTranslations.LogisticsUI_PickerSelectedWithReserveFormat, "Selected: {0} | {1}: {2} | Reserve: {3}"), itemDisplay, qtyLabel, state.Quantity, state.Reserve);
    }
    else
    {
      summaryText = string.Format(ResolveText(ModTranslations.LogisticsUI_PickerSelectedWithQtyFormat, "Selected: {0} | {1}: {2}"), itemDisplay, qtyLabel, state.Quantity);
    }

    CreateLabel(detectorRow, summaryText, 14, TextAnchor.MiddleLeft, Color.white, bold: false);

    if (options.AllowAnyItem && !string.IsNullOrWhiteSpace(state.SelectedItemPrefab))
    {
      CreateButton(detectorRow, ResolveText(ModTranslations.LogisticsUI_PickerAnyItem, "Any Item"), () =>
      {
        state.SelectedItemPrefab = string.Empty;
        options.OnChanged?.Invoke();
      }, 84f);
    }

    if (options.ShowQuantityControls)
    {
      CreateButton(detectorRow, "-10", () =>
      {
        state.Quantity = Math.Max(minQty, state.Quantity - 10);
        options.OnChanged?.Invoke();
      }, 48f);
      CreateButton(detectorRow, "+10", () =>
      {
        state.Quantity = Math.Max(minQty, state.Quantity + 10);
        options.OnChanged?.Invoke();
      }, 48f);
      CreateButton(detectorRow, "+50", () =>
      {
        state.Quantity = Math.Max(minQty, state.Quantity + 50);
        options.OnChanged?.Invoke();
      }, 48f);

      CreateInputField(detectorRow, state.Quantity.ToString(), qtyLabel, val =>
      {
        if (int.TryParse(val, out var parsed))
        {
          state.Quantity = Math.Max(minQty, parsed);
          options.OnChanged?.Invoke();
        }
      }, 72f);
    }

    if (!string.IsNullOrWhiteSpace(options.PrimaryActionLabel) && options.OnPrimaryAction != null)
    {
      CreateButton(detectorRow, options.PrimaryActionLabel!, options.OnPrimaryAction);
    }

    // Collect unique items from player's current inventory (sorted alphabetically)
    var uniqueInvItems = CollectPlayerInventoryItems();

    var invControlRow = CreateHorizontalRow(parent, VehicleGuiLayoutDefaults.DropdownButtonHeight);
    if (uniqueInvItems.Count > 0)
    {
      var dropGo = GUIManager.Instance.CreateDropDown(
        parent: invControlRow,
        anchorMin: new Vector2(0.5f, 0.5f),
        anchorMax: new Vector2(0.5f, 0.5f),
        position: Vector2.zero,
        fontSize: VehicleGuiLayoutDefaults.DropdownFontSize,
        width: 420f,
        height: VehicleGuiLayoutDefaults.DropdownButtonHeight);
      var dropLe = dropGo.GetComponent<LayoutElement>() ?? dropGo.AddComponent<LayoutElement>();
      dropLe.flexibleWidth = 1f;
      dropLe.preferredHeight = VehicleGuiLayoutDefaults.DropdownButtonHeight;
      dropLe.minHeight = VehicleGuiLayoutDefaults.DropdownButtonHeight;

      var dropdown = dropGo.GetComponent<Dropdown>();
      if (dropdown != null)
      {
        StyleDropdown(dropdown, uniqueInvItems.Count + 1);
        var dropOptions = new List<string>(uniqueInvItems.Count + 1)
        {
          string.Format(ResolveText(ModTranslations.LogisticsUI_PickerSelectFromInventoryFormat, "Select from Inventory ({0} items)..."), uniqueInvItems.Count)
        };
        var selectedIdx = 0;
        for (var i = 0; i < uniqueInvItems.Count; i++)
        {
          var entry = uniqueInvItems[i];
          dropOptions.Add($"{entry.DisplayName} ({entry.PrefabName})");
          if (string.Equals(entry.PrefabName, state.SelectedItemPrefab, StringComparison.Ordinal))
          {
            selectedIdx = i + 1;
          }
        }

        dropdown.ClearOptions();
        dropdown.AddOptions(dropOptions);
        dropdown.SetValueWithoutNotify(selectedIdx);
        dropdown.onValueChanged.AddListener(idx =>
        {
          if (idx <= 0 || idx > uniqueInvItems.Count) return;
          var chosen = uniqueInvItems[idx - 1];
          state.SelectedItemPrefab = chosen.PrefabName;
          if (options.ShowQuantityControls && state.Quantity < minQty)
          {
            state.Quantity = Math.Max(minQty, chosen.MaxStackSize);
          }

          options.OnChanged?.Invoke();
        });
      }

      var toggleLabel = state.ShowAllInventoryItems
        ? ResolveText(ModTranslations.LogisticsUI_PickerHideInventory, "Hide Inventory")
        : string.Format(ResolveText(ModTranslations.LogisticsUI_PickerShowAllFormat, "Show All ({0})"), uniqueInvItems.Count);
      CreateButton(invControlRow, toggleLabel, () =>
      {
        state.ShowAllInventoryItems = !state.ShowAllInventoryItems;
        options.OnChanged?.Invoke();
      }, 150f);
    }
    else
    {
      CreateLabel(invControlRow, ResolveText(ModTranslations.LogisticsUI_PickerInventoryEmpty, "Inventory is empty — use Search Items below."), 13, TextAnchor.MiddleLeft, Color.gray, bold: false);
    }

    // Collapsible bounded scrollable inventory grid
    if (state.ShowAllInventoryItems && uniqueInvItems.Count > 0)
    {
      BuildInventoryGrid(parent, uniqueInvItems, state, minQty, options);
    }

    // Search catalog
    var searchRow = CreateHorizontalRow(parent, 34f);
    CreateLabel(searchRow, ResolveText(ModTranslations.LogisticsUI_PickerSearchItemsLabel, "Search Items:"), 14, TextAnchor.MiddleLeft, Color.white, bold: false);
    CreateInputField(searchRow, state.SearchQuery, ResolveText(ModTranslations.LogisticsUI_PickerSearchPlaceholder, "Type item name (e.g. Wood, Iron)..."), val =>
    {
      state.SearchQuery = val ?? string.Empty;
      options.OnChanged?.Invoke();
    });

    if (!string.IsNullOrWhiteSpace(state.SearchQuery))
    {
      var q = state.SearchQuery.Trim();
      var shown = 0;
      for (var i = 0; i < CachedCatalog.Count && shown < 8; i++)
      {
        var entry = CachedCatalog[i];
        if (entry.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
            entry.PrefabName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
        {
          continue;
        }

        var matchRow = CreateHorizontalRow(parent, 30f);
        CreateLabel(matchRow, string.Format(ResolveText(ModTranslations.LogisticsUI_PickerSearchResultFormat, "{0} ({1}) [MaxStack: {2}]"), entry.DisplayName, entry.PrefabName, entry.MaxStackSize), 13, TextAnchor.MiddleLeft, Color.white, bold: false);
        var cap = entry;
        CreateButton(matchRow, ResolveText(ModTranslations.LogisticsUI_PickerSelect, "Select"), () =>
        {
          state.SelectedItemPrefab = cap.PrefabName;
          if (options.ShowQuantityControls && state.Quantity < minQty)
          {
            state.Quantity = Math.Max(minQty, cap.MaxStackSize);
          }

          options.OnChanged?.Invoke();
        }, 80f);
        shown++;
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Valheim Player.m_localPlayer inventory inspection glue.")]
  private static List<CatalogItemEntry> CollectPlayerInventoryItems()
  {
    var uniqueInvItems = new List<CatalogItemEntry>();
    var player = Player.m_localPlayer;
    if (player == null || player.GetInventory() == null) return uniqueInvItems;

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
    return uniqueInvItems;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI inventory grid builder glue.")]
  private static void BuildInventoryGrid(
    Transform parent,
    List<CatalogItemEntry> uniqueInvItems,
    PickerState state,
    int minQty,
    PickerOptions options)
  {
    var invScrollGo = new GameObject("InventoryScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(Image), typeof(LayoutElement));
    invScrollGo.transform.SetParent(parent, false);
    var invScrollLe = invScrollGo.GetComponent<LayoutElement>();
    invScrollLe.preferredHeight = 150f;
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
        state.SelectedItemPrefab = entry.PrefabName;
        if (options.ShowQuantityControls && state.Quantity < minQty)
        {
          state.Quantity = Math.Max(minQty, entry.MaxStackSize);
        }

        options.OnChanged?.Invoke();
      });
      colCount++;
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI dropdown styling glue.")]
  private static void StyleDropdown(Dropdown dropdown, int optionCount)
  {
    if (dropdown.captionText != null)
    {
      dropdown.captionText.fontSize = VehicleGuiLayoutDefaults.DropdownFontSize;
      dropdown.captionText.resizeTextForBestFit = true;
      dropdown.captionText.resizeTextMinSize = VehicleGuiLayoutDefaults.DropdownMinFontSize;
      dropdown.captionText.resizeTextMaxSize = VehicleGuiLayoutDefaults.DropdownFontSize;
      dropdown.captionText.alignment = TextAnchor.MiddleLeft;
    }

    if (dropdown.itemText != null)
    {
      dropdown.itemText.fontSize = VehicleGuiLayoutDefaults.DropdownFontSize;
      dropdown.itemText.resizeTextForBestFit = true;
      dropdown.itemText.resizeTextMinSize = VehicleGuiLayoutDefaults.DropdownMinFontSize;
      dropdown.itemText.resizeTextMaxSize = VehicleGuiLayoutDefaults.DropdownFontSize;
      dropdown.itemText.alignment = TextAnchor.MiddleLeft;
    }

    if (dropdown.template != null)
    {
      var templateHeight = VehicleGuiLayoutDefaults.ComputeDropdownTemplateHeight(optionCount);
      dropdown.template.sizeDelta = new Vector2(dropdown.template.sizeDelta.x, templateHeight);

      var itemToggle = dropdown.template.GetComponentInChildren<Toggle>(true);
      if (itemToggle != null)
      {
        var itemRect = itemToggle.GetComponent<RectTransform>();
        if (itemRect != null)
        {
          itemRect.sizeDelta = new Vector2(itemRect.sizeDelta.x, VehicleGuiLayoutDefaults.DropdownItemHeight);
        }
      }
    }
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI HorizontalLayoutGroup row builder glue.")]
  private static Transform CreateHorizontalRow(Transform parent, float height)
  {
    var go = new GameObject("PickerRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var layout = go.GetComponent<HorizontalLayoutGroup>();
    layout.spacing = 6f;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = false;
    layout.childForceExpandHeight = true;
    layout.childAlignment = TextAnchor.MiddleLeft;

    var le = go.GetComponent<LayoutElement>();
    le.preferredHeight = height;
    le.minHeight = height;
    return go.transform;
  }

  [ExcludeFromCodeCoverage(Justification = "uGUI Text label builder glue.")]
  private static Text CreateLabel(Transform parent, string text, int fontSize, TextAnchor alignment, Color color, bool bold)
  {
    var go = new GameObject("PickerLabel", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var label = go.GetComponent<Text>();
    label.font = GUIManager.Instance.AveriaSerifBold;
    label.text = text;
    label.fontSize = fontSize;
    label.alignment = alignment;
    label.color = color;
    label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
    label.horizontalOverflow = HorizontalWrapMode.Wrap;
    label.verticalOverflow = VerticalWrapMode.Overflow;

    var le = go.GetComponent<LayoutElement>();
    le.flexibleWidth = 1f;
    le.minHeight = fontSize + 8f;
    return label;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI Button builder glue.")]
  private static Button CreateButton(Transform parent, string label, Action onClick, float preferredWidth = 0f)
  {
    var btnGo = GUIManager.Instance.CreateButton(
      text: label,
      parent: parent,
      anchorMin: new Vector2(0.5f, 0.5f),
      anchorMax: new Vector2(0.5f, 0.5f),
      position: Vector2.zero,
      width: preferredWidth > 0f ? preferredWidth : 120f,
      height: 30f);

    var le = btnGo.GetComponent<LayoutElement>() ?? btnGo.AddComponent<LayoutElement>();
    if (preferredWidth > 0f)
    {
      le.preferredWidth = preferredWidth;
      le.minWidth = preferredWidth;
    }
    else
    {
      le.flexibleWidth = 0.5f;
      le.minWidth = 70f;
    }

    le.preferredHeight = 30f;

    var btn = btnGo.GetComponent<Button>();
    btn.onClick.AddListener(() => onClick());
    return btn;
  }

  [ExcludeFromCodeCoverage(Justification = "Jotunn uGUI InputField builder glue.")]
  private static InputField CreateInputField(Transform parent, string initialValue, string placeholder, Action<string> onEndEdit, float preferredWidth = 0f)
  {
    var go = GUIManager.Instance.CreateInputField(
      parent: parent,
      anchorMin: new Vector2(0.5f, 0.5f),
      anchorMax: new Vector2(0.5f, 0.5f),
      position: Vector2.zero,
      contentType: InputField.ContentType.Standard,
      placeholderText: placeholder,
      fontSize: 14,
      width: preferredWidth > 0f ? preferredWidth : 240f,
      height: 30f);

    var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
    if (preferredWidth > 0f)
    {
      le.preferredWidth = preferredWidth;
      le.minWidth = preferredWidth;
    }
    else
    {
      le.flexibleWidth = 1f;
    }

    le.preferredHeight = 30f;

    var input = go.GetComponent<InputField>();
    input.text = initialValue ?? string.Empty;
    input.onEndEdit.AddListener(val => onEndEdit(val ?? string.Empty));
    return input;
  }
}
