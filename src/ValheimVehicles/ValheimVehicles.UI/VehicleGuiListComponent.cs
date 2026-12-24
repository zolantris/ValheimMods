using System;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.UI;

public static class VehicleGuiListComponent
{
  public static Transform CreateHorizontalRow(Transform parent, float height)
  {
    var go = new GameObject("ListRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var layout = go.GetComponent<HorizontalLayoutGroup>();
    layout.spacing = 6f;
    layout.childAlignment = TextAnchor.MiddleLeft;
    layout.childControlWidth = true;
    layout.childControlHeight = true;
    layout.childForceExpandWidth = false;
    layout.childForceExpandHeight = false;
    var layoutElement = go.GetComponent<LayoutElement>();
    layoutElement.minHeight = height;
    layoutElement.preferredHeight = height;
    layoutElement.flexibleHeight = 0f;
    layoutElement.flexibleWidth = 1f;
    return go.transform;
  }

  public static InputField CreateListControls(
    Transform parent,
    GuiListState state,
    string sortLabel,
    string searchPlaceholder,
    Action requestRebuild,
    Action? onSortFieldClick = null)
  {
    var controls = CreateHorizontalRow(parent, 38f);
    var search = CreateSearchInput(
      controls,
      state.SearchQuery,
      val =>
      {
        if (state.SetSearchQuery(val))
        {
          requestRebuild();
        }
      },
      searchPlaceholder);

    if (onSortFieldClick != null)
    {
      var sortFieldButtonObj = CreateSortFieldButton(controls, sortLabel);
      var sortFieldLayout = sortFieldButtonObj.GetComponent<LayoutElement>() ?? sortFieldButtonObj.AddComponent<LayoutElement>();
      sortFieldLayout.minWidth = 110f;
      sortFieldLayout.preferredWidth = 120f;
      sortFieldLayout.minHeight = 36f;
      sortFieldLayout.preferredHeight = 36f;
      sortFieldLayout.flexibleHeight = 0f;
      sortFieldLayout.flexibleWidth = 0f;

      var sortFieldButton = sortFieldButtonObj.GetComponent<Button>();
      sortFieldButton.onClick.AddListener(() =>
      {
        onSortFieldClick();
        requestRebuild();
      });
    }
    else
    {
      var sortText = CreateText(controls, sortLabel, 14, Color.white);
      var sortTextLayout = sortText.gameObject.AddComponent<LayoutElement>();
      sortTextLayout.minHeight = 36f;
      sortTextLayout.preferredHeight = 36f;
      sortTextLayout.flexibleHeight = 0f;
      sortTextLayout.flexibleWidth = 0f;
    }

    var arrowLabel = GuiListFilterCore.GetSortDirectionArrow(state.SortAscending);
    var arrow = CreateSortDirectionButton(controls, arrowLabel);

    var buttonLayout = arrow.GetComponent<LayoutElement>() ?? arrow.AddComponent<LayoutElement>();
    buttonLayout.minWidth = 48f;
    buttonLayout.preferredWidth = 48f;
    buttonLayout.minHeight = 36f;
    buttonLayout.preferredHeight = 36f;
    buttonLayout.flexibleHeight = 0f;
    buttonLayout.flexibleWidth = 0f;

    var button = arrow.GetComponent<Button>();
    var arrowText = arrow.GetComponentInChildren<Text>();
    button.onClick.AddListener(() =>
    {
      state.ToggleSortDirection();
      if (arrowText != null)
      {
        arrowText.text = GuiListFilterCore.GetSortDirectionArrow(state.SortAscending);
      }
      requestRebuild();
    });
    return search;
  }

  private static GameObject CreateSortFieldButton(Transform parent, string label)
  {
    if (GUIManager.Instance != null)
    {
      var fieldButton = GUIManager.Instance.CreateButton(
        text: label,
        parent: parent,
        anchorMin: new Vector2(0.5f, 0.5f),
        anchorMax: new Vector2(0.5f, 0.5f),
        position: Vector2.zero,
        width: 120f,
        height: 36f);
      var buttonText = fieldButton.GetComponentInChildren<Text>();
      if (buttonText != null)
      {
        buttonText.font = GUIManager.Instance.AveriaSerifBold;
        buttonText.fontSize = 14;
        buttonText.color = Color.white;
      }
      return fieldButton;
    }

    var fallback = new GameObject(
      "SortFieldButton",
      typeof(RectTransform),
      typeof(Image),
      typeof(Button),
      typeof(LayoutElement));
    fallback.transform.SetParent(parent, false);
    fallback.GetComponent<Image>().color = VehicleGuiWidgets.TabInactiveColor;

    var text = CreateText(fallback.transform, label, 14, Color.white);
    text.alignment = TextAnchor.MiddleCenter;
    StretchRect((RectTransform)text.transform);
    return fallback;
  }

  private static GameObject CreateSortDirectionButton(Transform parent, string label)
  {
    if (GUIManager.Instance != null)
    {
      var arrow = GUIManager.Instance.CreateButton(
        text: label,
        parent: parent,
        anchorMin: new Vector2(0.5f, 0.5f),
        anchorMax: new Vector2(0.5f, 0.5f),
        position: Vector2.zero,
        width: 48f,
        height: 36f);
      var buttonText = arrow.GetComponentInChildren<Text>();
      if (buttonText != null)
      {
        buttonText.font = GUIManager.Instance.AveriaSerifBold;
        buttonText.fontSize = 20;
        buttonText.color = Color.white;
      }
      return arrow;
    }

    var fallback = new GameObject(
      "SortDirectionButton",
      typeof(RectTransform),
      typeof(Image),
      typeof(Button),
      typeof(LayoutElement));
    fallback.transform.SetParent(parent, false);
    fallback.GetComponent<Image>().color = VehicleGuiWidgets.TabInactiveColor;

    var text = CreateText(fallback.transform, label, 20, Color.white);
    text.alignment = TextAnchor.MiddleCenter;
    StretchRect((RectTransform)text.transform);
    return fallback;
  }

  public static void AddActionSpacer(Transform row)
  {
    var spacer = new GameObject("ActionSpacer", typeof(RectTransform), typeof(LayoutElement));
    spacer.transform.SetParent(row, false);
    var layout = spacer.GetComponent<LayoutElement>();
    layout.minWidth = 8f;
    layout.flexibleWidth = 1f;
  }

  public static InputField CreateSearchInput(
    Transform parent,
    string initialValue,
    Action<string> onValueChanged,
    string? placeholder = null)
  {
    var resolvedPlaceholder = string.IsNullOrWhiteSpace(placeholder)
      ? ResolveText(ModTranslations.GuiList_SearchPlaceholder, "Search...")
      : placeholder!;
    var go = new GameObject(
      "ListSearchInput",
      typeof(RectTransform),
      typeof(Image),
      typeof(InputField),
      typeof(LayoutElement));
    go.transform.SetParent(parent, false);

    var layout = go.GetComponent<LayoutElement>();
    layout.minHeight = 38f;
    layout.preferredHeight = 38f;
    layout.flexibleHeight = 0f;
    layout.minWidth = 200f;
    layout.preferredWidth = 320f;
    layout.flexibleWidth = 1f;
    go.GetComponent<Image>().color = new Color(0.16f, 0.20f, 0.26f, 1f);

    var text = CreateText(go.transform, initialValue, 16, Color.white);
    StretchRect((RectTransform)text.transform);
    var placeholderText = CreateText(go.transform, resolvedPlaceholder, 16, Color.gray);
    StretchRect((RectTransform)placeholderText.transform);

    var input = go.GetComponent<InputField>();
    input.textComponent = text;
    input.placeholder = placeholderText;
    input.text = initialValue;
    input.onValueChanged.AddListener(val => onValueChanged(val));
    return input;
  }

  private static Text CreateText(Transform parent, string text, int fontSize, Color color)
  {
    var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
    go.transform.SetParent(parent, false);
    var uiText = go.GetComponent<Text>();
    uiText.text = text;
    uiText.fontSize = fontSize;
    uiText.color = color;
    uiText.alignment = TextAnchor.MiddleLeft;
    uiText.font = GUIManager.Instance != null && GUIManager.Instance.AveriaSerif != null
      ? GUIManager.Instance.AveriaSerif
      : Resources.GetBuiltinResource<Font>("Arial.ttf");
    return uiText;
  }

  private static void StretchRect(RectTransform rect)
  {
    rect.anchorMin = Vector2.zero;
    rect.anchorMax = Vector2.one;
    rect.offsetMin = new Vector2(8f, 4f);
    rect.offsetMax = new Vector2(-8f, -4f);
  }

  private static string ResolveText(string? localized, string fallback) =>
    string.IsNullOrWhiteSpace(localized) ? fallback : localized!;
}
