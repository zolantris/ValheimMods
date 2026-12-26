using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.UI.State;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.SharedScripts.VehicleGui
{
  /// <summary>
  /// The Mod Info tab (Docs / Changelog / Announcements / Upcoming / Validation) shared by the game panel and
  /// the Unity tester scene. Navigation state lives in <see cref="VehicleGuiState"/>.
  /// </summary>
  public sealed class VehicleGuiModInfoView
  {
    public const string ChangelogPath = "CHANGELOG.md";

    private const string ReadmeFallback =
      "# ValheimRAFT / ValheimVehicles\n\nNo local README.md was found in the plugin folder.\n\n[View README on GitHub](https://github.com/zolantris/ValheimMods)";

    private const string ChangelogFallback =
      "# Changelog\n\nNo local CHANGELOG.md was found in the plugin folder.\n\n[View Releases on GitHub](https://github.com/zolantris/ValheimMods/releases)";

    private static readonly Color TableHeaderColor = new Color(0.20f, 0.17f, 0.14f, 0.95f);

    private readonly VehicleGuiState _state;
    private readonly IVehicleGuiHost _host;
    private readonly VehicleGuiWidgets _widgets;
    private readonly VehicleGuiMarkdownRenderer _renderer;
    private readonly Action _requestRebuild;
    private readonly VehicleGuiDocNavigation _docs = new VehicleGuiDocNavigation();
    private readonly Action? _resetModMessages;
    private bool _skipMarkSeenOnce;

    public VehicleGuiModInfoView(VehicleGuiState state, IVehicleGuiHost host, VehicleGuiWidgets widgets, MarkdownImageLoader images, Action requestRebuild, Action? resetModMessages = null)
    {
      _resetModMessages = resetModMessages;
      _state = state;
      _host = host;
      _widgets = widgets;
      _requestRebuild = requestRebuild;
      _renderer = new VehicleGuiMarkdownRenderer(widgets, images, host.OpenUrl, OpenSubReadme);
    }

    public string? ActiveModId => _docs.ActiveModId;
    public string ActiveDocPath => _docs.ActivePath;

    public void ResetDocPath()
    {
      _docs.Reset();
    }

    public void SelectMod(string modId)
    {
      _docs.SelectMod(modId);
      _requestRebuild();
    }

    private void OpenSubReadme(string relativePath)
    {
      _docs.Open(relativePath);
      _requestRebuild();
    }

    private void SelectSubTab(ModInfoSubTab subTab)
    {
      if (subTab == ModInfoSubTab.Docs) _docs.Reset();
      _state.SelectModInfoSubTab(subTab);
      _requestRebuild();
    }

    public void Render(Transform root)
    {
      _widgets.CreateText(root, $"ValheimRAFT / ValheimVehicles v{_host.PluginVersion}", 20, Color.white);

      var unseen = _host.CountUnseenModMessages();
      var subRow = VehicleGuiWidgets.CreateRow(root);
      foreach (var subTab in VehicleGuiLabels.ModInfoSubTabOrder)
      {
        var captured = subTab;
        _widgets.CreateSubTabButton(subRow, VehicleGuiLabels.GetModInfoSubTabLabel(subTab, unseen),
          _state.ActiveModInfoSubTab == subTab, () => SelectSubTab(captured));
      }

      switch (_state.ActiveModInfoSubTab)
      {
        case ModInfoSubTab.Docs:
          RenderDocs(root);
          break;
        case ModInfoSubTab.Changelog:
          RenderChangelog(root);
          break;
        case ModInfoSubTab.Announcements:
          RenderMessageCards(root, ModMessageCatalog.Messages);
          // Viewing the tab counts as reading, so the unread badge clears on the next rebuild.
          // A reset skips this once so the restored unread state is visible.
          if (_skipMarkSeenOnce) _skipMarkSeenOnce = false;
          else _host.MarkModMessagesSeen();
          RenderResetMessagesButton(root);
          break;
        case ModInfoSubTab.UpcomingChanges:
          RenderMessageCards(root, ModMessageCatalog.UpcomingChanges);
          break;
        case ModInfoSubTab.Validation:
          _host.RenderAdditionalInfo(root);
          break;
      }
    }

    private void RenderDocs(Transform root)
    {
      var modDocs = _host.GetModDocs();
      if (modDocs == null || modDocs.Count == 0)
      {
        RenderSingleDocFallback(root);
        return;
      }

      var selected = _docs.ResolveSelectedMod(modDocs);
      if (selected == null)
      {
        RenderSingleDocFallback(root);
        return;
      }

      var splitContainer = new GameObject("DocsSplitLayout", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      splitContainer.transform.SetParent(root, false);
      var splitLayout = splitContainer.GetComponent<HorizontalLayoutGroup>();
      splitLayout.spacing = 16f;
      splitLayout.childAlignment = TextAnchor.UpperLeft;
      splitLayout.childControlWidth = true;
      splitLayout.childControlHeight = true;
      splitLayout.childForceExpandWidth = false;
      splitLayout.childForceExpandHeight = false;

      var leftCard = VehicleGuiWidgets.CreateColumnCard(splitContainer.transform, "ModDocsTable");
      var leftLe = leftCard.GetComponent<LayoutElement>();
      leftLe.minWidth = 340f;
      leftLe.preferredWidth = 360f;
      leftLe.flexibleWidth = 0f;

      RenderModDocsTable(leftCard, modDocs, selected);

      var rightCard = VehicleGuiWidgets.CreateColumnCard(splitContainer.transform, "ModDocsContent");
      var rightLe = rightCard.GetComponent<LayoutElement>();
      rightLe.flexibleWidth = 1f;

      RenderSelectedModDoc(rightCard, selected);
    }

    private void RenderModDocsTable(Transform parent, IReadOnlyList<ModDocEntry> modDocs, ModDocEntry selected)
    {
      _widgets.CreateText(parent, ModTranslations.ModDocs_TableTitle, 18, VehicleGuiWidgets.HeadingColor);

      var header = new GameObject("ModDocsTableHeader", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      header.transform.SetParent(parent, false);
      header.GetComponent<Image>().color = TableHeaderColor;
      var headerLe = header.GetComponent<LayoutElement>();
      headerLe.minHeight = 32f;
      headerLe.preferredHeight = 32f;
      headerLe.flexibleHeight = 0f;

      var headerLayout = header.GetComponent<HorizontalLayoutGroup>();
      headerLayout.padding = new RectOffset(10, 10, 4, 4);
      headerLayout.spacing = 8f;
      headerLayout.childAlignment = TextAnchor.MiddleLeft;
      headerLayout.childControlWidth = true;
      headerLayout.childControlHeight = true;
      headerLayout.childForceExpandWidth = false;
      headerLayout.childForceExpandHeight = false;

      var headerSpacer = new GameObject("HeaderIndicatorSpacer", typeof(RectTransform), typeof(LayoutElement));
      headerSpacer.transform.SetParent(header.transform, false);
      var headerSpacerLe = headerSpacer.GetComponent<LayoutElement>();
      headerSpacerLe.minWidth = 18f;
      headerSpacerLe.preferredWidth = 18f;
      headerSpacerLe.flexibleWidth = 0f;

      var modColHeader = _widgets.CreateText(header.transform, ModTranslations.ModDocs_ColMod, 15, VehicleGuiWidgets.HeadingColor);
      var modColLe = modColHeader.gameObject.AddComponent<LayoutElement>();
      modColLe.flexibleWidth = 1f;

      var docsColHeader = _widgets.CreateText(header.transform, ModTranslations.ModDocs_ColReadme, 15, VehicleGuiWidgets.HeadingColor);
      docsColHeader.alignment = TextAnchor.MiddleRight;
      var docsColLe = docsColHeader.gameObject.AddComponent<LayoutElement>();
      docsColLe.minWidth = 96f;
      docsColLe.preferredWidth = 96f;
      docsColLe.flexibleWidth = 0f;

      for (var i = 0; i < modDocs.Count; i++)
      {
        var entry = modDocs[i];
        var isSelected = string.Equals(entry.ModId, selected.ModId, StringComparison.OrdinalIgnoreCase);
        CreateModDocRowButton(parent, entry, isSelected);
      }
    }

    private void CreateModDocRowButton(Transform parent, ModDocEntry entry, bool isSelected)
    {
      var rowGo = new GameObject($"ModDocRow_{entry.ModId}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
      rowGo.transform.SetParent(parent, false);
      rowGo.GetComponent<Image>().color = isSelected ? VehicleGuiWidgets.TabActiveColor : VehicleGuiWidgets.TabInactiveColor;

      var le = rowGo.GetComponent<LayoutElement>();
      le.minHeight = 42f;
      le.preferredHeight = 42f;
      le.flexibleHeight = 0f;

      var hl = rowGo.GetComponent<HorizontalLayoutGroup>();
      hl.padding = new RectOffset(10, 10, 4, 4);
      hl.spacing = 8f;
      hl.childAlignment = TextAnchor.MiddleLeft;
      hl.childControlWidth = true;
      hl.childControlHeight = true;
      hl.childForceExpandWidth = false;
      hl.childForceExpandHeight = false;

      var capturedModId = entry.ModId;
      var btn = rowGo.GetComponent<Button>();
      btn.onClick.AddListener(() => SelectMod(capturedModId));

      var indicatorTxt = _widgets.CreateText(rowGo.transform, isSelected ? "▶" : string.Empty, 14, Color.white);
      indicatorTxt.gameObject.name = "SelectionIndicator";
      indicatorTxt.alignment = TextAnchor.MiddleCenter;
      var indicatorLe = indicatorTxt.gameObject.AddComponent<LayoutElement>();
      indicatorLe.minWidth = 18f;
      indicatorLe.preferredWidth = 18f;
      indicatorLe.flexibleWidth = 0f;

      var nameTxt = _widgets.CreateText(rowGo.transform, entry.DisplayName, 16, Color.white);
      nameTxt.gameObject.name = "ModDisplayName";
      nameTxt.resizeTextForBestFit = true;
      nameTxt.resizeTextMinSize = 12;
      nameTxt.resizeTextMaxSize = 18;
      nameTxt.verticalOverflow = VerticalWrapMode.Overflow;
      var nameLe = nameTxt.gameObject.AddComponent<LayoutElement>();
      nameLe.flexibleWidth = 1f;

      var statusLabel = entry.HasReadme ? ModTranslations.ModDocs_ReadmeAvailable : ModTranslations.ModDocs_ReadmeMissing;
      var statusColor = entry.HasReadme ? VehicleGuiWidgets.SuccessColor : Color.gray;
      var statusTxt = _widgets.CreateText(rowGo.transform, statusLabel, 14, statusColor);
      statusTxt.alignment = TextAnchor.MiddleRight;
      statusTxt.resizeTextForBestFit = true;
      statusTxt.resizeTextMinSize = 12;
      statusTxt.resizeTextMaxSize = 16;
      var statusLe = statusTxt.gameObject.AddComponent<LayoutElement>();
      statusLe.minWidth = 96f;
      statusLe.preferredWidth = 96f;
      statusLe.flexibleWidth = 0f;
    }

    private void RenderSelectedModDoc(Transform parent, ModDocEntry selected)
    {
      var titleText = string.IsNullOrWhiteSpace(selected.Version)
        ? selected.DisplayName
        : $"{selected.DisplayName} v{selected.Version}";

      var headerRow = VehicleGuiWidgets.CreateRow(parent);
      var titleLabel = _widgets.CreateText(headerRow, titleText, 19, VehicleGuiWidgets.HeadingColor);
      var titleLe = titleLabel.gameObject.AddComponent<LayoutElement>();
      titleLe.flexibleWidth = 1f;

      if (!_docs.IsReadme)
      {
        _widgets.CreateButton(headerRow, ModTranslations.ModDocs_BackToReadme, 220f, () =>
        {
          _docs.Reset();
          _requestRebuild();
        }, true);
      }

      var content = _host.ReadModDocFile(selected.ModId, _docs.ActivePath);
      _renderer.Render(parent, content ?? BuildPerModFallback(selected));
    }

    private void RenderSingleDocFallback(Transform root)
    {
      if (!_docs.IsReadme)
      {
        var navRow = VehicleGuiWidgets.CreateRow(root);
        _widgets.CreateButton(navRow, ModTranslations.ModDocs_BackToReadme, 220f, () =>
        {
          _docs.Reset();
          _requestRebuild();
        }, true);
      }

      _renderer.Render(root, _host.ReadDocFile(_docs.ActivePath) ?? ReadmeFallback);
    }

    private static string BuildPerModFallback(ModDocEntry entry)
    {
      var url = string.IsNullOrWhiteSpace(entry.GitHubUrl)
        ? "https://github.com/zolantris/ValheimMods"
        : entry.GitHubUrl;
      return $"# {entry.DisplayName}\n\nNo local README.md was found for {entry.DisplayName}.\n\n[View README on GitHub]({url})";
    }

    private void RenderChangelog(Transform parent)
    {
      var content = _host.ReadDocFile(ChangelogPath);
      var sections = ChangelogParser.Parse(content);
      if (sections.Count == 0)
      {
        _renderer.Render(parent, content ?? ChangelogFallback);
        return;
      }

      var latestMajor = sections[0].Major;
      var majors = new List<int>(sections.Count);
      foreach (var section in sections) majors.Add(section.Major);

      var controlsRow = VehicleGuiWidgets.CreateRow(parent);
      _widgets.CreateButton(controlsRow, "Expand All", 160f, () =>
      {
        _state.SetAllChangelogMajors(majors, true);
        _requestRebuild();
      }, true);
      _widgets.CreateButton(controlsRow, "Collapse All", 160f, () =>
      {
        _state.SetAllChangelogMajors(majors, false);
        _requestRebuild();
      }, true);

      foreach (var section in sections)
      {
        var major = section.Major;
        var expanded = _state.IsChangelogMajorExpanded(major, latestMajor);
        var headerRow = VehicleGuiWidgets.CreateRow(parent);
        _widgets.CreateButton(headerRow, $"{(expanded ? "▼" : "▶")} {section.Title}{(major == latestMajor ? " (latest)" : string.Empty)}", 0f, () =>
        {
          _state.ToggleChangelogMajor(major, latestMajor);
          _requestRebuild();
        }, true);

        if (!expanded) continue;

        foreach (var release in section.Releases)
        {
          var card = VehicleGuiWidgets.CreateColumnCard(parent, "ChangelogRelease");
          _widgets.CreateWrappedText(card, release.Heading, 19, VehicleGuiWidgets.HeadingColor);
          _renderer.Render(card, release.Markdown);
        }
      }
    }

    private void RenderResetMessagesButton(Transform parent)
    {
      if (_resetModMessages == null) return;

      var row = VehicleGuiWidgets.CreateRow(parent);
      _widgets.CreateButton(row, "Mark all as unread", 220f, () =>
      {
        _resetModMessages();
        _skipMarkSeenOnce = true;
        _requestRebuild();
      }, true);
    }

    private void RenderMessageCards(Transform parent, IReadOnlyList<ModMessage> messages)
    {
      if (messages.Count == 0)
      {
        _widgets.CreateWrappedText(parent, "Nothing to show right now.", 16, Color.white);
        return;
      }

      foreach (var message in messages)
      {
        var card = VehicleGuiWidgets.CreateColumnCard(parent, "ModMessage");
        _widgets.CreateWrappedText(card, message.Title, 19, new Color(1f, 0.85f, 0.45f, 1f));
        _renderer.Render(card, message.Markdown);
      }
    }
  }
}
