using System;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.SharedScripts.VehicleGui
{
  /// <summary>
  /// uGUI widget factory shared by the in-game VehicleUIPanel and the Unity VehicleGui tester scene,
  /// so both build identical controls. Host specifics (Jotunn font, "user interacted" tracking) are injected.
  /// </summary>
  public sealed class VehicleGuiWidgets
  {
    public static readonly Color PanelColor = new Color(0.18f, 0.16f, 0.15f, 0.98f);
    public static readonly Color BodyColor = new Color(0.08f, 0.07f, 0.06f, 0.94f);
    public static readonly Color TabActiveColor = new Color(0.55f, 0.39f, 0.18f, 0.98f);
    public static readonly Color TabInactiveColor = new Color(0.28f, 0.23f, 0.18f, 0.98f);
    public static readonly Color DisabledColor = new Color(0.18f, 0.18f, 0.18f, 0.6f);
    public static readonly Color CardColor = new Color(0.16f, 0.13f, 0.10f, 0.88f);
    public static readonly Color SuccessColor = new Color(0.32f, 0.85f, 0.45f, 1f);
    public static readonly Color ErrorColor = new Color(0.92f, 0.32f, 0.32f, 1f);
    public static readonly Color HeadingColor = new Color(0.86f, 0.93f, 1f, 1f);
    public static readonly Color ParagraphColor = new Color(0.90f, 0.92f, 0.95f, 1f);
    public static readonly Color CodeColor = new Color(0.75f, 0.95f, 0.80f, 1f);
    public static readonly Color LinkColor = new Color(0.42f, 0.72f, 1f, 1f);

    private static Font? _builtinFont;

    private readonly Func<Font?>? _fontProvider;
    private readonly Action? _onInteracted;

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public VehicleGuiWidgets(Func<Font?>? fontProvider = null, Action? onInteracted = null)
    {
      _fontProvider = fontProvider;
      _onInteracted = onInteracted;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public static Font? GetBuiltinFont()
    {
      if (_builtinFont != null) return _builtinFont;
#if UNITY_6000_0_OR_NEWER
      _builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
      _builtinFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
      return _builtinFont;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public Font? GetFont()
    {
      var font = _fontProvider?.Invoke();
      return font != null ? font : GetBuiltinFont();
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public Text CreateText(Transform parent, string value, int fontSize, Color color)
    {
      var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
      go.transform.SetParent(parent, false);
      var txt = go.GetComponent<Text>();
      txt.text = value;
      txt.fontSize = Mathf.Max(18, fontSize + 2);
      txt.resizeTextMinSize = 16;
      txt.color = color;
      txt.font = GetFont();
      txt.alignment = TextAnchor.MiddleLeft;
      return txt;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public Text CreateWrappedText(Transform parent, string value, int fontSize, Color color)
    {
      var txt = CreateText(parent, value, fontSize, color);
      txt.horizontalOverflow = HorizontalWrapMode.Wrap;
      txt.verticalOverflow = VerticalWrapMode.Overflow;
      return txt;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public Button CreateButton(Transform parent, string label, float width, Action onClick, bool interactable, bool centerText = false)
    {
      var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
      go.transform.SetParent(parent, false);
      var le = go.GetComponent<LayoutElement>();
      le.minHeight = 44f;
      le.preferredHeight = 44f;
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

      go.GetComponent<Image>().color = interactable ? TabInactiveColor : DisabledColor;

      var btn = go.GetComponent<Button>();
      btn.interactable = interactable;
      btn.onClick.AddListener(() =>
      {
        _onInteracted?.Invoke();
        onClick();
      });

      var txt = CreateText(go.transform, label, 18, interactable ? Color.white : Color.gray);
      txt.alignment = centerText ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
      StretchRect((RectTransform)txt.transform, centerText ? 10f : 14f, 4f);
      return btn;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public Button CreateSubTabButton(Transform parent, string label, bool active, Action onClick)
    {
      var btn = CreateButton(parent, label, 0f, onClick, true, true);
      var img = btn.GetComponent<Image>();
      if (img != null) img.color = active ? TabActiveColor : TabInactiveColor;
      return btn;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public Button CreateHyperlink(Transform parent, string label, Action onClick)
    {
      var go = new GameObject("Hyperlink", typeof(RectTransform), typeof(Text), typeof(Button), typeof(LayoutElement));
      go.transform.SetParent(parent, false);

      var le = go.GetComponent<LayoutElement>();
      le.minHeight = 28f;
      le.preferredHeight = 28f;
      le.flexibleHeight = 0f;

      var txt = go.GetComponent<Text>();
      txt.text = label;
      txt.fontSize = 18;
      txt.resizeTextMinSize = 16;
      txt.color = LinkColor;
      txt.font = GetFont();
      txt.alignment = TextAnchor.MiddleLeft;
      txt.horizontalOverflow = HorizontalWrapMode.Wrap;
      txt.verticalOverflow = VerticalWrapMode.Overflow;

      var btn = go.GetComponent<Button>();
      btn.targetGraphic = txt;
      var colors = btn.colors;
      colors.normalColor = LinkColor;
      colors.highlightedColor = new Color(0.70f, 0.88f, 1f, 1f);
      colors.pressedColor = new Color(0.30f, 0.56f, 0.85f, 1f);
      btn.colors = colors;
      btn.onClick.AddListener(() =>
      {
        _onInteracted?.Invoke();
        onClick();
      });

      return btn;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public static Transform CreateRow(Transform parent)
    {
      var row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      row.transform.SetParent(parent, false);
      var le = row.GetComponent<LayoutElement>();
      le.minHeight = 40f;
      le.preferredHeight = 40f;
      le.flexibleHeight = 0f;
      var hl = row.GetComponent<HorizontalLayoutGroup>();
      hl.spacing = 10f;
      hl.childAlignment = TextAnchor.MiddleLeft;
      hl.childControlWidth = true;
      hl.childControlHeight = true;
      hl.childForceExpandWidth = false;
      hl.childForceExpandHeight = false;
      return row.transform;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public static Transform CreateColumnCard(Transform parent, string name)
    {
      var card = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
      card.transform.SetParent(parent, false);
      card.GetComponent<Image>().color = CardColor;
      card.GetComponent<LayoutElement>().flexibleWidth = 1f;

      var vl = card.GetComponent<VerticalLayoutGroup>();
      vl.padding = new RectOffset(14, 14, 14, 14);
      vl.spacing = 10f;
      vl.childControlWidth = true;
      vl.childControlHeight = true;
      vl.childForceExpandWidth = true;
      vl.childForceExpandHeight = false;
      return card.transform;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public static (Transform left, Transform right) CreateTwoColumns(Transform parent)
    {
      var container = new GameObject("Columns", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      container.transform.SetParent(parent, false);
      var hl = container.GetComponent<HorizontalLayoutGroup>();
      hl.spacing = 20f;
      hl.childControlWidth = true;
      hl.childControlHeight = true;
      hl.childForceExpandWidth = true;
      hl.childForceExpandHeight = false;

      return (CreateColumnCard(container.transform, "LeftColumn"), CreateColumnCard(container.transform, "RightColumn"));
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public static void StretchRect(RectTransform rt, float padX, float padY)
    {
      rt.anchorMin = Vector2.zero;
      rt.anchorMax = Vector2.one;
      rt.offsetMin = new Vector2(padX, padY);
      rt.offsetMax = new Vector2(-padX, -padY);
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; layout rules are covered by MarkdownRenderPlanner and VehicleGuiLabels tests." */)]
    public static void ClearChildren(Transform parent)
    {
      for (var i = parent.childCount - 1; i >= 0; i--)
      {
        Object.Destroy(parent.GetChild(i).gameObject);
      }
    }
  }
}
