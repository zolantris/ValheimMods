using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;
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

    private readonly VehicleGuiState _state;
    private readonly IVehicleGuiHost _host;
    private readonly VehicleGuiWidgets _widgets;
    private readonly VehicleGuiMarkdownRenderer _renderer;
    private readonly Action _requestRebuild;
    private readonly VehicleGuiDocNavigation _docs = new VehicleGuiDocNavigation();
    private readonly Action? _resetModMessages;
    private bool _skipMarkSeenOnce;

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; navigation is covered by VehicleGuiDocNavigation and sub-tab state by VehicleGuiState." */)]
    public VehicleGuiModInfoView(VehicleGuiState state, IVehicleGuiHost host, VehicleGuiWidgets widgets, MarkdownImageLoader images, Action requestRebuild, Action? resetModMessages = null)
    {
      _resetModMessages = resetModMessages;
      _state = state;
      _host = host;
      _widgets = widgets;
      _requestRebuild = requestRebuild;
      _renderer = new VehicleGuiMarkdownRenderer(widgets, images, host.OpenUrl, OpenSubReadme);
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; navigation is covered by VehicleGuiDocNavigation and sub-tab state by VehicleGuiState." */)]
    public void ResetDocPath()
    {
      _docs.Reset();
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; navigation is covered by VehicleGuiDocNavigation and sub-tab state by VehicleGuiState." */)]
    private void OpenSubReadme(string relativePath)
    {
      _docs.Open(relativePath);
      _requestRebuild();
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; navigation is covered by VehicleGuiDocNavigation and sub-tab state by VehicleGuiState." */)]
    private void SelectSubTab(ModInfoSubTab subTab)
    {
      if (subTab == ModInfoSubTab.Docs) _docs.Reset();
      _state.SelectModInfoSubTab(subTab);
      _requestRebuild();
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; navigation is covered by VehicleGuiDocNavigation and sub-tab state by VehicleGuiState." */)]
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

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; navigation is covered by VehicleGuiDocNavigation and sub-tab state by VehicleGuiState." */)]
    private void RenderDocs(Transform root)
    {
      if (!_docs.IsReadme)
      {
        var navRow = VehicleGuiWidgets.CreateRow(root);
        _widgets.CreateButton(navRow, "< Back to README.md", 220f, () =>
        {
          _docs.Reset();
          _requestRebuild();
        }, true);
      }

      _renderer.Render(root, _host.ReadDocFile(_docs.ActivePath) ?? ReadmeFallback);
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; changelog parsing is covered by ChangelogParser and expansion state by VehicleGuiState." */)]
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

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; seen-state reset is covered by ModMessageSeenStore tests." */)]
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

    [ExcludeFromCodeCoverage( /* Justification = "Unity uGUI glue; message catalog and seen-state are covered by ModMessageCatalog and ModMessageSeenStore tests." */)]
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
