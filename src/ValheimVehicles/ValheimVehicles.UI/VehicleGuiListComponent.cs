using System;
using System.Diagnostics.CodeAnalysis;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;

namespace ValheimVehicles.UI;

public static class VehicleGuiListComponent
{
  [ExcludeFromCodeCoverage]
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
    var layoutElement = go.GetComponent<LayoutElement>();
    layoutElement.preferredHeight = height;
    layoutElement.flexibleWidth = 1f;
    return go.transform;
  }

  [ExcludeFromCodeCoverage]
  public static InputField CreateListControls(
    Transform parent,
    GuiListState state,
    string sortLabel,
    string searchPlaceholder,
    Action requestRebuild)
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

    CreateText(controls, sortLabel, 14, Color.white);
    var arrow = GUIManager.Instance.CreateButton(
      text: GuiListFilterCore.GetSortDirectionArrow(state.SortAscending),
      parent: controls,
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

    var buttonLayout = arrow.GetComponent<LayoutElement>() ?? arrow.AddComponent<LayoutElement>();
    buttonLayout.minWidth = 48f;
    buttonLayout.preferredWidth = 48f;
    buttonLayout.preferredHeight = 36f;
    buttonLayout.flexibleWidth = 0f;

    var button = arrow.GetComponent<Button>();
    button.onClick.AddListener(() =>
    {
      state.ToggleSortDirection();
      requestRebuild();
    });
    return search;
  }

  [ExcludeFromCodeCoverage]
  public static void AddActionSpacer(Transform row)
  {
    var spacer = new GameObject("ActionSpacer", typeof(RectTransform), typeof(LayoutElement));
    spacer.transform.SetParent(row, false);
    var layout = spacer.GetComponent<LayoutElement>();
    layout.minWidth = 8f;
    layout.flexibleWidth = 1f;
  }

  [ExcludeFromCodeCoverage]
  public static InputField CreateSearchInput(
    Transform parent,
    string initialValue,
    Action<string> onValueChanged,
    string placeholder = "Search...")
  {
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
    layout.minWidth = 260f;
    layout.preferredWidth = 420f;
    layout.flexibleWidth = 1f;
    go.GetComponent<Image>().color = new Color(0.16f, 0.20f, 0.26f, 1f);

    var text = CreateText(go.transform, initialValue, 16, Color.white);
    StretchRect((RectTransform)text.transform);
    var placeholderText = CreateText(go.transform, placeholder, 16, Color.gray);
    StretchRect((RectTransform)placeholderText.transform);

    var input = go.GetComponent<InputField>();
    input.textComponent = text;
    input.placeholder = placeholderText;
    input.text = initialValue;
    input.onValueChanged.AddListener(val => onValueChanged(val));
    return input;
  }

  [ExcludeFromCodeCoverage]
  private static Text CreateText(Transform parent, string text, int fontSize, Color color)
  {
    var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
    go.transform.SetParent(parent, false);
    var uiText = go.GetComponent<Text>();
    uiText.text = text;
    uiText.fontSize = fontSize;
    uiText.color = color;
    uiText.alignment = TextAnchor.MiddleLeft;
    uiText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
    return uiText;
  }

  [ExcludeFromCodeCoverage]
  private static void StretchRect(RectTransform rect)
  {
    rect.anchorMin = Vector2.zero;
    rect.anchorMax = Vector2.one;
    rect.offsetMin = new Vector2(8f, 4f);
    rect.offsetMax = new Vector2(-8f, -4f);
  }
}
