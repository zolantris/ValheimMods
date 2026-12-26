using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.VehicleGui;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleGuiModInfoTests
{
  private UnityTestHarness _unity = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityUiHarnessModule());
  }

  [TearDown]
  public void TearDown()
  {
    _unity.Dispose();
  }

  [Test]
  public void ModDocEntry_NormalizesFieldsAndFallbacks()
  {
    var trimmed = new ModDocEntry(" VehicleCore ", " Core ", " 7.0.0 ", true, " https://example.com ");
    Assert.That(trimmed.ModId, Is.EqualTo("VehicleCore"));
    Assert.That(trimmed.DisplayName, Is.EqualTo("Core"));
    Assert.That(trimmed.Version, Is.EqualTo("7.0.0"));
    Assert.That(trimmed.HasReadme, Is.True);
    Assert.That(trimmed.GitHubUrl, Is.EqualTo("https://example.com"));

    var fallbackDisplay = new ModDocEntry("Cannons", "  ", "", false, "  ");
    Assert.That(fallbackDisplay.DisplayName, Is.EqualTo("Cannons"));
    Assert.That(fallbackDisplay.Version, Is.EqualTo(string.Empty));
    Assert.That(fallbackDisplay.GitHubUrl, Is.EqualTo(string.Empty));

    var blankAll = new ModDocEntry("  ", " ", " ", false, " ");
    Assert.That(blankAll.ModId, Is.EqualTo(string.Empty));
    Assert.That(blankAll.DisplayName, Is.EqualTo(string.Empty));
  }

  [Test]
  public void VehicleGuiDocNavigation_ResolvesSelectedModAndResets()
  {
    var nav = new VehicleGuiDocNavigation();
    Assert.That(nav.ResolveSelectedMod(null), Is.Null);
    Assert.That(nav.ResolveSelectedMod(Array.Empty<ModDocEntry>()), Is.Null);

    var entries = new List<ModDocEntry>
    {
      new("ModNoReadme", "NoReadme", "1.0.0", false, "https://example.com/1"),
      new("VehicleCore", "VehicleCore", "7.0.0", true, "https://example.com/2"),
      new("Cannons", "Cannons", "7.0.0", true, "https://example.com/3")
    };

    // Defaults to first entry with a README.
    var firstResolved = nav.ResolveSelectedMod(entries);
    Assert.That(firstResolved?.ModId, Is.EqualTo("VehicleCore"));
    Assert.That(nav.ActiveModId, Is.EqualTo("VehicleCore"));

    // Explicit selection switches mod and resets sub-doc path.
    nav.Open("docs/sub.md");
    Assert.That(nav.IsReadme, Is.False);
    nav.SelectMod("  cannons ");
    Assert.That(nav.ActiveModId, Is.EqualTo("cannons"));
    Assert.That(nav.IsReadme, Is.True);

    var resolvedCannons = nav.ResolveSelectedMod(entries);
    Assert.That(resolvedCannons?.ModId, Is.EqualTo("Cannons"));

    // Selecting blank clears ActiveModId.
    nav.SelectMod("   ");
    Assert.That(nav.ActiveModId, Is.Null);

    // When no entry has a README, falls back to first entry.
    var noReadmes = new List<ModDocEntry>
    {
      new("Alpha", "Alpha", "1.0.0", false, "https://example.com/a"),
      new("Beta", "Beta", "1.0.0", false, "https://example.com/b")
    };
    nav.SelectMod("NonExistent");
    var fallback = nav.ResolveSelectedMod(noReadmes);
    Assert.That(fallback?.ModId, Is.EqualTo("Alpha"));

    nav.Open("docs/guide.md");
    nav.ResetAll();
    Assert.That(nav.ActiveModId, Is.Null);
    Assert.That(nav.ActivePath, Is.EqualTo(VehicleGuiDocNavigation.ReadmePath));
  }

  [Test]
  public void ModDocDiscoveryService_DiscoversEmbeddedReadmesForLoadedSuiteAssemblies()
  {
    var coreAsm = typeof(ValheimVehiclesPlugin).Assembly;
    var entries = ModDocDiscoveryService.DiscoverLoadedModDocs(new[] { coreAsm });

    Assert.That(entries.Count, Is.EqualTo(1));
    Assert.That(entries[0].ModId, Is.EqualTo("VehicleCore"));
    Assert.That(entries[0].DisplayName, Is.EqualTo("VehicleCore"));
    Assert.That(entries[0].HasReadme, Is.True);
    Assert.That(entries[0].Version, Is.Not.Empty);
    Assert.That(entries[0].GitHubUrl, Does.Contain("src/VehicleCore/README.md"));

    var readme = ModDocDiscoveryService.TryReadModDoc("VehicleCore", "README.md", new[] { coreAsm });
    Assert.That(readme, Is.Not.Null);
    Assert.That(readme, Does.Contain("VehicleCore"));

    var defaultReadme = ModDocDiscoveryService.TryReadModDoc(null, "README.md", new[] { coreAsm });
    Assert.That(defaultReadme, Does.Contain("VehicleCore"));

    var changelog = ModDocDiscoveryService.TryReadModDoc(null, "CHANGELOG.md", new[] { coreAsm });
    Assert.That(changelog, Is.Not.Null.And.Not.Empty);

    Assert.That(ModDocDiscoveryService.TryReadModDoc("UnknownMod", "README.md", new[] { coreAsm }), Is.Null);
    Assert.That(ModDocDiscoveryService.TryReadModDoc("VehicleCore", "../secret.md", new[] { coreAsm }), Is.Null);
    Assert.That(ModDocDiscoveryService.TryReadModDoc("VehicleCore", "", new[] { coreAsm }), Is.Null);
  }

  [Test]
  public void ModDocDiscoveryService_HandlesDiskFallbackDynamicAssembliesAndHelpers()
  {
    var tempRoot = Path.Combine(Path.GetTempPath(), $"vv_moddoc_test_{Guid.NewGuid():N}");
    var nestedDir = Path.Combine(tempRoot, "sub");
    Directory.CreateDirectory(nestedDir);

    try
    {
      File.WriteAllText(Path.Combine(tempRoot, "README.md"), "# Parent Readme");
      File.WriteAllText(Path.Combine(nestedDir, "LOCAL.md"), "# Local Doc");

      Assert.That(ModDocDiscoveryService.TryReadFromDirectory(nestedDir, "LOCAL.md"), Is.EqualTo("# Local Doc"));
      Assert.That(ModDocDiscoveryService.TryReadFromDirectory(nestedDir, "README.md"), Is.EqualTo("# Parent Readme"));
      Assert.That(ModDocDiscoveryService.TryReadFromDirectory(nestedDir, "MISSING.md"), Is.Null);
      Assert.That(ModDocDiscoveryService.TryReadFromDirectory("", "README.md"), Is.Null);
      Assert.That(ModDocDiscoveryService.TryReadFromDirectory(nestedDir, "../escape.md"), Is.Null);
    }
    finally
    {
      if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
    }

    Assert.That(ModDocDiscoveryService.NormalizeRelativePath("./docs\\guide.md"), Is.EqualTo("docs/guide.md"));
    Assert.That(ModDocDiscoveryService.NormalizeRelativePath("/abs/path.md"), Is.Null);
    Assert.That(ModDocDiscoveryService.NormalizeRelativePath("a/../b.md"), Is.Null);
    Assert.That(ModDocDiscoveryService.NormalizeRelativePath("  "), Is.Null);

    Assert.That(ModDocDiscoveryService.TryReadMarkdownFromAssemblyOrDisk(null, "README.md"), Is.Null);
    Assert.That(ModDocDiscoveryService.TryReadMarkdownFromAssemblyOrDisk(typeof(ValheimVehiclesPlugin).Assembly, ""), Is.Null);

    // Dynamic assembly has no Location and no embedded resource.
    var dynAsm = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("DynamicTestMod") { Version = new System.Version(2, 3, 4, 0) }, AssemblyBuilderAccess.Run);
    Assert.That(ModDocDiscoveryService.TryReadMarkdownFromAssemblyOrDisk(dynAsm, "README.md"), Is.Null);
    Assert.That(ModDocDiscoveryService.ExtractVersion(dynAsm), Is.EqualTo("2.3.4"));
    Assert.That(ModDocDiscoveryService.ExtractVersion(null), Is.EqualTo(string.Empty));

    // Also test ValheimRAFT fallback when VehicleCore doesn't contain a requested doc, plus null/duplicate assembly entries.
    var raftAsm = typeof(ValheimRAFT.ValheimRaftPlugin).Assembly;
    var combined = ModDocDiscoveryService.DiscoverLoadedModDocs(new Assembly?[] { null, raftAsm, raftAsm }!);
    Assert.That(combined.Count, Is.EqualTo(1));
    Assert.That(combined[0].ModId, Is.EqualTo("ValheimRAFT"));
    Assert.That(combined[0].HasReadme, Is.True);
    Assert.That(ModDocDiscoveryService.TryReadModDoc(null, "nonexistent-file.md", new[] { raftAsm }), Is.Null);

    var fallbackNull = ModDocDiscoveryService.BuildMissingReadmeFallback(null);
    Assert.That(fallbackNull, Does.Contain("ValheimRAFT / ValheimVehicles"));

    var fallbackWithUrl = ModDocDiscoveryService.BuildMissingReadmeFallback(
      new ModDocEntry("Cannons", "Cannons", "7.0.0", false, "https://github.com/zolantris/ValheimMods/blob/main/src/Cannons/README.md"));
    Assert.That(fallbackWithUrl, Does.Contain("# Cannons"));
    Assert.That(fallbackWithUrl, Does.Contain("src/Cannons/README.md"));

    var fallbackNoUrl = ModDocDiscoveryService.BuildMissingReadmeFallback(
      new ModDocEntry("Cannons", "Cannons", "7.0.0", false, ""));
    Assert.That(fallbackNoUrl, Does.Contain("https://github.com/zolantris/ValheimMods"));
  }

  [Test]
  public void PanelGuiHost_DelegatesToModDocDiscoveryService()
  {
    var host = new VehicleUIPanel.PanelGuiHost(null!);
    var docs = host.GetModDocs();
    Assert.That(docs.Any(d => d.ModId == "VehicleCore"), Is.True);
    Assert.That(host.ReadDocFile("README.md"), Does.Contain("VehicleCore"));
    Assert.That(host.ReadModDocFile("VehicleCore", "README.md"), Does.Contain("VehicleCore"));
  }

  [Test]
  public void VehicleGuiModInfoView_RendersLeftModTableAndSwitchesModReadme()
  {
    var state = new VehicleGuiState();
    state.SelectModInfoSubTab(ModInfoSubTab.Docs);

    var modDocs = new List<ModDocEntry>
    {
      new("ValheimRAFT", "ValheimRAFT", "7.0.0", true, "https://example.com/raft"),
      new("VehicleCore", "VehicleCore", "7.0.0", true, "https://example.com/core"),
      new("Cannons", "Cannons", "7.0.0", false, "https://example.com/cannons")
    };

    var host = Substitute.For<IVehicleGuiHost>();
    host.PluginVersion.Returns("7.0.0");
    host.CountUnseenModMessages().Returns(1);
    host.GetModDocs().Returns(modDocs);
    host.ReadModDocFile("ValheimRAFT", "README.md").Returns("# ValheimRAFT\n\nRaft docs content.\n\n[Tutorial](docs/tutorial.md)");
    host.ReadModDocFile("ValheimRAFT", "docs/tutorial.md").Returns("# Raft Tutorial\n\nStep 1.");
    host.ReadModDocFile("VehicleCore", "README.md").Returns("# VehicleCore\n\nCore framework docs.");
    host.ReadModDocFile("Cannons", "README.md").Returns((string?)null);

    var rebuilds = 0;
    var widgets = new VehicleGuiWidgets(fontProvider: () => null);
    var images = new MarkdownImageLoader();
    var view = new VehicleGuiModInfoView(state, host, widgets, images, () => rebuilds++);

    var rootGo = new GameObject("Root", typeof(RectTransform));
    view.Render(rootGo.transform);

    Assert.That(view.ActiveModId, Is.EqualTo("ValheimRAFT"));
    Assert.That(rootGo.transform.Find("DocsSplitLayout"), Is.Not.Null);
    var table = rootGo.transform.Find("DocsSplitLayout/ModDocsTable");
    var content = rootGo.transform.Find("DocsSplitLayout/ModDocsContent");
    Assert.That(table, Is.Not.Null);
    Assert.That(content, Is.Not.Null);

    // Verify all 3 mod rows exist in left table.
    var raftRow = table!.Find("ModDocRow_ValheimRAFT");
    var coreRow = table.Find("ModDocRow_VehicleCore");
    var cannonsRow = table.Find("ModDocRow_Cannons");
    Assert.That(raftRow, Is.Not.Null);
    Assert.That(coreRow, Is.Not.Null);
    Assert.That(cannonsRow, Is.Not.Null);

    // Verify active row highlight vs inactive row.
    Assert.That(raftRow!.GetComponent<Image>().color, Is.EqualTo(VehicleGuiWidgets.TabActiveColor));
    Assert.That(coreRow!.GetComponent<Image>().color, Is.EqualTo(VehicleGuiWidgets.TabInactiveColor));

    // Verify right pane rendered ValheimRAFT README.
    var contentTexts = content!.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(contentTexts.Any(t => t.Contains("ValheimRAFT v7.0.0")), Is.True);
    Assert.That(contentTexts.Any(t => t.Contains("Raft docs content.")), Is.True);

    // Click VehicleCore row in left table -> switches active mod and requests rebuild.
    coreRow.GetComponent<Button>().onClick.Invoke();
    Assert.That(view.ActiveModId, Is.EqualTo("VehicleCore"));
    Assert.That(rebuilds, Is.EqualTo(1));

    // Re-render and verify VehicleCore README is now displayed.
    var rootGo2 = new GameObject("Root2", typeof(RectTransform));
    view.Render(rootGo2.transform);
    var content2 = rootGo2.transform.Find("DocsSplitLayout/ModDocsContent")!;
    var contentTexts2 = content2.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(contentTexts2.Any(t => t.Contains("Core framework docs.")), Is.True);

    // Select Cannons (missing README) -> renders per-mod fallback with GitHub link.
    view.SelectMod("Cannons");
    var rootGo3 = new GameObject("Root3", typeof(RectTransform));
    view.Render(rootGo3.transform);
    var content3 = rootGo3.transform.Find("DocsSplitLayout/ModDocsContent")!;
    var contentTexts3 = content3.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(contentTexts3.Any(t => t.Contains("No local README.md was found for Cannons.")), Is.True);
  }

  [Test]
  public void VehicleGuiModInfoView_SupportsSubReadmeNavigationAndSingleDocFallback()
  {
    var state = new VehicleGuiState();
    state.SelectModInfoSubTab(ModInfoSubTab.Docs);

    var host = Substitute.For<IVehicleGuiHost>();
    host.PluginVersion.Returns("7.0.0");
    host.GetModDocs().Returns(new List<ModDocEntry>
    {
      new("ValheimRAFT", "ValheimRAFT", "", true, "")
    });
    host.ReadModDocFile("ValheimRAFT", "README.md").Returns("# Raft\n\n[Guide](docs/guide.md)");
    host.ReadModDocFile("ValheimRAFT", "docs/guide.md").Returns("# Guide\n\nDetails here.");

    var rebuilds = 0;
    var view = new VehicleGuiModInfoView(state, host, new VehicleGuiWidgets(() => null), new MarkdownImageLoader(), () => rebuilds++);

    var root = new GameObject("Root", typeof(RectTransform));
    view.Render(root.transform);

    // Click the sub-readme hyperlink in the right pane.
    var hyperlink = root.GetComponentsInChildren<Button>(true)
      .First(b => b.gameObject.name == "Hyperlink");
    hyperlink.onClick.Invoke();
    Assert.That(view.ActiveDocPath, Is.EqualTo("docs/guide.md"));
    Assert.That(rebuilds, Is.EqualTo(1));

    // Re-render on sub-readme -> Back button appears and resets path on click.
    var subRoot = new GameObject("SubRoot", typeof(RectTransform));
    view.Render(subRoot.transform);
    var backBtn = subRoot.GetComponentsInChildren<Button>(true)
      .First(b => b.GetComponentsInChildren<Text>(true).Any(t => t.text == ModTranslations.ModDocs_BackToReadme));
    backBtn.onClick.Invoke();
    Assert.That(view.ActiveDocPath, Is.EqualTo(VehicleGuiDocNavigation.ReadmePath));

    // Empty mod docs falls back to single-doc view (both on README and on sub-readme with Back button).
    host.GetModDocs().Returns(Array.Empty<ModDocEntry>());
    host.ReadDocFile("README.md").Returns("# Root\n\n[Sub](docs/sub.md)");
    host.ReadDocFile("docs/sub.md").Returns((string?)null);
    var fallbackRoot = new GameObject("FallbackRoot", typeof(RectTransform));
    view.Render(fallbackRoot.transform);
    Assert.That(fallbackRoot.transform.Find("DocsSplitLayout"), Is.Null);
    var subLink = fallbackRoot.GetComponentsInChildren<Button>(true).First(b => b.gameObject.name == "Hyperlink");
    subLink.onClick.Invoke();
    Assert.That(view.ActiveDocPath, Is.EqualTo("docs/sub.md"));

    var fallbackSubRoot = new GameObject("FallbackSubRoot", typeof(RectTransform));
    view.Render(fallbackSubRoot.transform);
    var fallbackBack = fallbackSubRoot.GetComponentsInChildren<Button>(true)
      .First(b => b.GetComponentsInChildren<Text>(true).Any(t => t.text == ModTranslations.ModDocs_BackToReadme));
    var texts = fallbackSubRoot.GetComponentsInChildren<Text>(true).Select(t => t.text).ToList();
    Assert.That(texts.Any(t => t.Contains("No local README.md was found")), Is.True);
    fallbackBack.onClick.Invoke();
    Assert.That(view.ActiveDocPath, Is.EqualTo(VehicleGuiDocNavigation.ReadmePath));

    // Also verify per-mod fallback when GitHubUrl is empty and RenderResetMessagesButton when callback is null.
    host.GetModDocs().Returns(new List<ModDocEntry> { new("EmptyUrlMod", "EmptyUrlMod", "", false, "") });
    host.ReadModDocFile("EmptyUrlMod", "README.md").Returns((string?)null);
    var emptyUrlRoot = new GameObject("EmptyUrlRoot", typeof(RectTransform));
    view.Render(emptyUrlRoot.transform);
    Assert.That(
      emptyUrlRoot.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("No local README.md was found for EmptyUrlMod.")),
      Is.True);

    state.SelectModInfoSubTab(ModInfoSubTab.Announcements);
    var noResetRoot = new GameObject("NoResetRoot", typeof(RectTransform));
    view.Render(noResetRoot.transform);
    Assert.That(noResetRoot.GetComponentsInChildren<Text>(true).Any(t => t.text == "Mark all as unread"), Is.False);

    // Exercise CanvasRenderer alpha/color helpers on UnityUiHarnessModule.
    var crGo = new GameObject("CRTest", typeof(RectTransform), typeof(CanvasRenderer));
    var cr = crGo.GetComponent<CanvasRenderer>();
    Assert.That(cr.GetColor(), Is.EqualTo(Color.white));
    Assert.That(cr.GetAlpha(), Is.EqualTo(1f));
    cr.SetColor(Color.red);
    Assert.That(cr.GetColor(), Is.EqualTo(Color.red));
    cr.SetAlpha(0.5f);
    Assert.That(cr.GetAlpha(), Is.EqualTo(0.5f).Within(1e-4f));

    // Exercise ResetDocPath explicitly.
    view.ResetDocPath();
    Assert.That(view.ActiveDocPath, Is.EqualTo(VehicleGuiDocNavigation.ReadmePath));
  }

  [Test]
  public void VehicleGuiModInfoView_RendersChangelogAnnouncementsUpcomingAndValidationSubTabs()
  {
    var state = new VehicleGuiState();
    var host = Substitute.For<IVehicleGuiHost>();
    host.PluginVersion.Returns("7.0.0");
    host.GetModDocs().Returns(Array.Empty<ModDocEntry>());
    host.ReadDocFile(VehicleGuiModInfoView.ChangelogPath).Returns(
      "# Changelog\n\n### v7.0.0\n- Modular split\n\n### v6.0.0\n- Previous major");

    var resetCalls = 0;
    var rebuilds = 0;
    var view = new VehicleGuiModInfoView(
      state,
      host,
      new VehicleGuiWidgets(() => null),
      new MarkdownImageLoader(),
      () => rebuilds++,
      () => resetCalls++);

    // 1. Changelog with parsed sections
    state.SelectModInfoSubTab(ModInfoSubTab.Changelog);
    var changelogRoot = new GameObject("ChangelogRoot", typeof(RectTransform));
    view.Render(changelogRoot.transform);

    var buttons = changelogRoot.GetComponentsInChildren<Button>(true);
    var expandAll = buttons.First(b => b.GetComponentsInChildren<Text>(true).Any(t => t.text == "Expand All"));
    var collapseAll = buttons.First(b => b.GetComponentsInChildren<Text>(true).Any(t => t.text == "Collapse All"));
    var majorToggle = buttons.First(b => b.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("v7")));
    expandAll.onClick.Invoke();
    collapseAll.onClick.Invoke();
    majorToggle.onClick.Invoke();
    Assert.That(rebuilds, Is.EqualTo(3));

    // Changelog fallback when content is null
    host.ReadDocFile(VehicleGuiModInfoView.ChangelogPath).Returns((string?)null);
    var changelogFallbackRoot = new GameObject("ChangelogFallback", typeof(RectTransform));
    view.Render(changelogFallbackRoot.transform);
    Assert.That(
      changelogFallbackRoot.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("No local CHANGELOG.md")),
      Is.True);

    // 2. Announcements + Mark all as unread
    state.SelectModInfoSubTab(ModInfoSubTab.Announcements);
    var announcementsRoot = new GameObject("AnnouncementsRoot", typeof(RectTransform));
    view.Render(announcementsRoot.transform);
    host.Received(1).MarkModMessagesSeen();

    var resetBtn = announcementsRoot.GetComponentsInChildren<Button>(true)
      .First(b => b.GetComponentsInChildren<Text>(true).Any(t => t.text == "Mark all as unread"));
    resetBtn.onClick.Invoke();
    Assert.That(resetCalls, Is.EqualTo(1));

    // Next render skips MarkModMessagesSeen once.
    var announcementsRoot2 = new GameObject("AnnouncementsRoot2", typeof(RectTransform));
    view.Render(announcementsRoot2.transform);
    host.Received(1).MarkModMessagesSeen();

    // 3. Upcoming Changes
    state.SelectModInfoSubTab(ModInfoSubTab.UpcomingChanges);
    var upcomingRoot = new GameObject("UpcomingRoot", typeof(RectTransform));
    view.Render(upcomingRoot.transform);
    Assert.That(upcomingRoot.transform.childCount, Is.GreaterThan(0));

    // 4. Validation
    state.SelectModInfoSubTab(ModInfoSubTab.Validation);
    var validationRoot = new GameObject("ValidationRoot", typeof(RectTransform));
    view.Render(validationRoot.transform);
    host.Received(1).RenderAdditionalInfo(validationRoot.transform);

    // 5. Sub-tab button click switches back to Docs
    var docsSubTabBtn = validationRoot.GetComponentsInChildren<Button>(true)
      .First(b => b.GetComponentsInChildren<Text>(true).Any(t => t.text == "Docs"));
    docsSubTabBtn.onClick.Invoke();
    Assert.That(state.ActiveModInfoSubTab, Is.EqualTo(ModInfoSubTab.Docs));
  }
}
