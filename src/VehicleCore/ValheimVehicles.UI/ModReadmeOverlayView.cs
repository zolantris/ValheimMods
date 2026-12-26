using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

#nullable enable
namespace ValheimVehicles.UI;

/// <summary>
/// Full-panel overlay rendered on the same root as <see cref="VehicleUIPanel"/> to display
/// a mod's Markdown README (and linked sub-documents) without leaving the current tab.
/// </summary>
public static class ModReadmeOverlayView
{
  private const string JotunnDocsUrl = "https://valheim-modding.github.io/Jotunn/";
  private const string RepoBaseUrl = "https://github.com/zolantris/ValheimMods";
  private const string RepoBlobBaseUrl = "https://github.com/zolantris/ValheimMods/blob/main/";

  private static readonly Color ScrimColor = new(0.02f, 0.03f, 0.05f, 0.82f);
  private static readonly Color CardBackgroundColor = new(0.11f, 0.12f, 0.15f, 0.99f);
  private static readonly Color HeaderBackgroundColor = new(0.16f, 0.18f, 0.22f, 1f);
  private static readonly Color BodyBackgroundColor = new(0.08f, 0.09f, 0.11f, 0.96f);

  public static string ResolveModMarkdown(
    BinaryVersionReport report,
    string relativePath,
    Func<string, string, string?>? readModDoc = null)
  {
    var reader = readModDoc ?? ((modId, path) => ModDocDiscoveryService.TryReadModDoc(modId, path));
    var normalizedPath = string.IsNullOrWhiteSpace(relativePath)
      ? VehicleGuiDocNavigation.ReadmePath
      : relativePath.Trim();

    var content = reader(report.AssemblyName, normalizedPath);
    if (!string.IsNullOrWhiteSpace(content))
    {
      return content!;
    }

    return BuildFallbackMarkdown(report, normalizedPath);
  }

  public static string BuildFallbackMarkdown(BinaryVersionReport report, string relativePath)
  {
    var sb = new StringBuilder();
    sb.Append("# ").AppendLine(report.AssemblyName);
    sb.AppendLine();

    var role = report.IsOptional ? "Optional" : "Required";
    var statusLabel = report.Status == BinaryVersionStatus.NotInstalled ? "Optional" : report.Status.ToString();
    sb.Append("- **Type:** ").AppendLine(role);
    sb.Append("- **Detected Version:** ").AppendLine(report.DetectedVersion);
    sb.Append("- **Required Minimum:** ").AppendLine(report.RequiredVersion);
    sb.Append("- **Status:** ").AppendLine(statusLabel);

    if (report.Dependencies != null && report.Dependencies.Count > 0)
    {
      sb.Append("- **Dependencies:** ").AppendLine(string.Join(", ", report.Dependencies));
    }

    sb.AppendLine();
    sb.Append("No local `").Append(relativePath).Append("` was found for **").Append(report.AssemblyName).AppendLine("**.");
    sb.AppendLine();

    var docsUrl = ResolveExternalDocsUrl(report.AssemblyName);
    sb.Append("[View documentation online](").Append(docsUrl).Append(')');
    return sb.ToString();
  }

  public static string ResolveExternalDocsUrl(string? assemblyName)
  {
    if (string.IsNullOrWhiteSpace(assemblyName))
    {
      return RepoBaseUrl;
    }

    if (string.Equals(assemblyName, "Jotunn", StringComparison.OrdinalIgnoreCase))
    {
      return JotunnDocsUrl;
    }

    for (var i = 0; i < ModDocDiscoveryService.KnownSuiteModules.Count; i++)
    {
      var spec = ModDocDiscoveryService.KnownSuiteModules[i];
      if (string.Equals(spec.AssemblyName, assemblyName, StringComparison.OrdinalIgnoreCase))
      {
        return $"{RepoBlobBaseUrl}{spec.RepoFolder}/{VehicleGuiDocNavigation.ReadmePath}";
      }
    }

    if (string.Equals(assemblyName, "ConvexHullLib", StringComparison.OrdinalIgnoreCase))
    {
      return $"{RepoBlobBaseUrl}src/ConvexHullLib";
    }

    if (string.Equals(assemblyName, "ZdoWatcher", StringComparison.OrdinalIgnoreCase))
    {
      return $"{RepoBlobBaseUrl}src/ZdoWatcher";
    }

    return RepoBaseUrl;
  }

  public static GameObject? Render(
    Transform? panelRoot,
    BinaryVersionReport? report,
    string relativePath,
    string markdown,
    Action onClose,
    Action? onBackToReadme,
    Action<Transform, string> renderMarkdown,
    Func<Transform, string, int, Color, Text>? createText = null,
    Func<Transform, string, float, Action, bool, Button>? createButton = null)
  {
    if (panelRoot == null || report == null)
    {
      return null;
    }

    var textFactory = createText ?? CreateFallbackText;
    var buttonFactory = createButton ?? CreateFallbackButton;

    // Full-panel overlay scrim on the same panelRoot (ignored by panelRoot's VerticalLayoutGroup).
    var overlay = new GameObject(
      "ModReadmeOverlay",
      typeof(RectTransform),
      typeof(Image),
      typeof(LayoutElement));
    overlay.transform.SetParent(panelRoot, false);
    overlay.transform.SetAsLastSibling();
    overlay.GetComponent<Image>().color = ScrimColor;

    var overlayLe = overlay.GetComponent<LayoutElement>();
    overlayLe.ignoreLayout = true;

    var overlayRt = (RectTransform)overlay.transform;
    overlayRt.anchorMin = Vector2.zero;
    overlayRt.anchorMax = Vector2.one;
    overlayRt.offsetMin = Vector2.zero;
    overlayRt.offsetMax = Vector2.zero;

    // Framed inner card with header + scrollable markdown body.
    var card = new GameObject(
      "ModReadmeCard",
      typeof(RectTransform),
      typeof(Image),
      typeof(VerticalLayoutGroup));
    card.transform.SetParent(overlay.transform, false);
    card.GetComponent<Image>().color = CardBackgroundColor;

    var cardRt = (RectTransform)card.transform;
    cardRt.anchorMin = Vector2.zero;
    cardRt.anchorMax = Vector2.one;
    cardRt.offsetMin = new Vector2(20f, 20f);
    cardRt.offsetMax = new Vector2(-20f, -20f);

    var cardLayout = card.GetComponent<VerticalLayoutGroup>();
    cardLayout.spacing = 10f;
    cardLayout.padding = new RectOffset(14, 14, 12, 12);
    cardLayout.childControlWidth = true;
    cardLayout.childControlHeight = true;
    cardLayout.childForceExpandWidth = true;
    cardLayout.childForceExpandHeight = false;

    // Header row
    var header = new GameObject(
      "ModReadmeHeader",
      typeof(RectTransform),
      typeof(Image),
      typeof(HorizontalLayoutGroup),
      typeof(LayoutElement));
    header.transform.SetParent(card.transform, false);
    header.GetComponent<Image>().color = HeaderBackgroundColor;

    var headerLe = header.GetComponent<LayoutElement>();
    headerLe.minHeight = 48f;
    headerLe.preferredHeight = 48f;
    headerLe.flexibleHeight = 0f;

    var headerHlg = header.GetComponent<HorizontalLayoutGroup>();
    headerHlg.spacing = 10f;
    headerHlg.padding = new RectOffset(12, 12, 4, 4);
    headerHlg.childAlignment = TextAnchor.MiddleLeft;
    headerHlg.childControlWidth = true;
    headerHlg.childControlHeight = true;
    headerHlg.childForceExpandWidth = false;
    headerHlg.childForceExpandHeight = false;

    var isSubDoc = !string.IsNullOrWhiteSpace(relativePath) &&
                   !string.Equals(relativePath, VehicleGuiDocNavigation.ReadmePath, StringComparison.OrdinalIgnoreCase);

    if (isSubDoc && onBackToReadme != null)
    {
      var backBtn = buttonFactory(header.transform, ModTranslations.BinaryUI_BackToReadme, 200f, onBackToReadme, true);
      backBtn.gameObject.name = "BackToReadmeButton";
    }

    var titleDisplay = isSubDoc
      ? $"{report.AssemblyName} — {relativePath}"
      : $"{report.AssemblyName} ({report.DetectedVersion}) — README";
    var titleText = textFactory(header.transform, titleDisplay, 18, Color.white);
    titleText.gameObject.name = "ModReadmeTitle";
    var titleLe = titleText.gameObject.AddComponent<LayoutElement>();
    titleLe.flexibleWidth = 1f;

    var closeBtn = buttonFactory(header.transform, ModTranslations.BinaryUI_CloseReadme, 110f, onClose, true);
    closeBtn.gameObject.name = "CloseReadmeButton";

    // Scrollable markdown body
    var scrollGo = new GameObject(
      "ModReadmeScroll",
      typeof(RectTransform),
      typeof(Image),
      typeof(ScrollRect),
      typeof(LayoutElement));
    scrollGo.transform.SetParent(card.transform, false);
    scrollGo.GetComponent<Image>().color = BodyBackgroundColor;

    var scrollLe = scrollGo.GetComponent<LayoutElement>();
    scrollLe.flexibleWidth = 1f;
    scrollLe.flexibleHeight = 1f;

    var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
    viewport.transform.SetParent(scrollGo.transform, false);
    var vpRt = (RectTransform)viewport.transform;
    vpRt.anchorMin = Vector2.zero;
    vpRt.anchorMax = Vector2.one;
    vpRt.offsetMin = new Vector2(10f, 10f);
    vpRt.offsetMax = new Vector2(-10f, -10f);

    var content = new GameObject(
      "ModReadmeContent",
      typeof(RectTransform),
      typeof(VerticalLayoutGroup),
      typeof(ContentSizeFitter));
    content.transform.SetParent(viewport.transform, false);
    var contentRt = (RectTransform)content.transform;
    contentRt.anchorMin = new Vector2(0f, 1f);
    contentRt.anchorMax = new Vector2(1f, 1f);
    contentRt.pivot = new Vector2(0.5f, 1f);
    contentRt.offsetMin = Vector2.zero;
    contentRt.offsetMax = Vector2.zero;

    var contentVlg = content.GetComponent<VerticalLayoutGroup>();
    contentVlg.spacing = 8f;
    contentVlg.padding = new RectOffset(8, 8, 8, 12);
    contentVlg.childControlWidth = true;
    contentVlg.childControlHeight = true;
    contentVlg.childForceExpandWidth = true;
    contentVlg.childForceExpandHeight = false;

    var fitter = content.GetComponent<ContentSizeFitter>();
    fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
    fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

    var scrollRect = scrollGo.GetComponent<ScrollRect>();
    scrollRect.viewport = vpRt;
    scrollRect.content = contentRt;
    scrollRect.horizontal = false;
    scrollRect.vertical = true;
    scrollRect.scrollSensitivity = 32f;

    renderMarkdown(content.transform, markdown);
    return overlay;
  }

  private static Text CreateFallbackText(Transform parent, string value, int fontSize, Color color)
  {
    var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
    go.transform.SetParent(parent, false);
    var txt = go.GetComponent<Text>();
    txt.text = value;
    txt.fontSize = fontSize;
    txt.color = color;
    txt.alignment = TextAnchor.MiddleLeft;
    return txt;
  }

  private static Button CreateFallbackButton(Transform parent, string label, float width, Action onClick, bool interactable)
  {
    var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
    go.transform.SetParent(parent, false);
    var le = go.GetComponent<LayoutElement>();
    le.minWidth = width;
    le.preferredWidth = width;
    le.minHeight = 38f;
    le.preferredHeight = 38f;
    var btn = go.GetComponent<Button>();
    btn.interactable = interactable;
    btn.onClick.AddListener(() => onClick());
    CreateFallbackText(go.transform, label, 15, Color.white);
    return btn;
  }
}
