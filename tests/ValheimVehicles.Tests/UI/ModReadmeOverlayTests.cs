using System;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class ModReadmeOverlayTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness().UseModule(new UnityUiHarnessModule());
    _harmony = new Harmony($"com.valheimvehicles.tests.readmeoverlay.{Guid.NewGuid():N}");
    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null)
    {
      _harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(ModReadmeOverlayTests), nameof(SkipMethod)));
    }

    var crossFade = AccessTools.Method(
      typeof(Graphic),
      nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null)
    {
      _harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(ModReadmeOverlayTests), nameof(SkipMethod)));
    }
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private static bool SkipMethod() => false;

  [Test]
  public void ResolveModMarkdown_ReturnsLoadedContentOrStructuredFallback()
  {
    var report = new BinaryVersionReport
    {
      AssemblyName = "VehicleCore",
      DetectedVersion = "7.0.0",
      RequiredVersion = "7.0.0",
      Status = BinaryVersionStatus.Ok,
      IsOptional = false,
      Dependencies = new[] { "Jotunn", "Zolantris.ModUtils" }
    };

    var loaded = ModReadmeOverlayView.ResolveModMarkdown(
      report,
      "",
      (modId, path) => modId == "VehicleCore" && path == "README.md" ? "# Loaded VehicleCore" : null);
    Assert.That(loaded, Is.EqualTo("# Loaded VehicleCore"));

    var fallback = ModReadmeOverlayView.ResolveModMarkdown(report, "docs/guide.md", (_, _) => null);
    Assert.That(fallback, Does.Contain("# VehicleCore"));
    Assert.That(fallback, Does.Contain("Required"));
    Assert.That(fallback, Does.Contain("Jotunn, Zolantris.ModUtils"));
    Assert.That(fallback, Does.Contain("docs/guide.md"));
    Assert.That(fallback, Does.Contain("src/VehicleCore/README.md"));

    // Default reader path (no custom reader delegate) executes cleanly.
    var defaultRead = ModReadmeOverlayView.ResolveModMarkdown(
      new BinaryVersionReport { AssemblyName = "UnknownNonLoadedMod", Status = BinaryVersionStatus.NotInstalled, IsOptional = true },
      "README.md");
    Assert.That(defaultRead, Does.Contain("# UnknownNonLoadedMod"));
    Assert.That(defaultRead, Does.Contain("Optional"));
  }

  [Test]
  public void ResolveExternalDocsUrl_CoversJotunnSuiteModulesLibrariesAndFallback()
  {
    Assert.That(ModReadmeOverlayView.ResolveExternalDocsUrl(null), Does.Contain("github.com/zolantris/ValheimMods"));
    Assert.That(ModReadmeOverlayView.ResolveExternalDocsUrl("Jotunn"), Does.Contain("valheim-modding.github.io/Jotunn"));
    Assert.That(ModReadmeOverlayView.ResolveExternalDocsUrl("ValheimRAFT"), Does.Contain("src/ValheimRAFT/README.md"));
    Assert.That(ModReadmeOverlayView.ResolveExternalDocsUrl("ConvexHullLib"), Does.Contain("src/ConvexHullLib"));
    Assert.That(ModReadmeOverlayView.ResolveExternalDocsUrl("ZdoWatcher"), Does.Contain("src/ZdoWatcher"));
    Assert.That(ModReadmeOverlayView.ResolveExternalDocsUrl("SomeOtherMod"), Is.EqualTo("https://github.com/zolantris/ValheimMods"));
  }

  [Test]
  public void Render_CreatesOverlayOnSamePanelRootWithIgnoreLayoutBackAndCloseButtons()
  {
    var report = new BinaryVersionReport
    {
      AssemblyName = "ValheimRAFT",
      DetectedVersion = "7.0.0",
      RequiredVersion = "7.0.0",
      Status = BinaryVersionStatus.Ok,
      IsOptional = true
    };

    Assert.That(ModReadmeOverlayView.Render(null, report, "README.md", "# Hi", () => { }, null, (_, _) => { }), Is.Null);

    var panelRoot = new GameObject("VehicleUIPanelRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
    Assert.That(ModReadmeOverlayView.Render(panelRoot.transform, null, "README.md", "# Hi", () => { }, null, (_, _) => { }), Is.Null);

    var closed = false;
    string? renderedMarkdown = null;
    Transform? renderedParent = null;

    var overlay = ModReadmeOverlayView.Render(
      panelRoot.transform,
      report,
      "README.md",
      "# ValheimRAFT\n\nBody text.",
      onClose: () => closed = true,
      onBackToReadme: () => { },
      renderMarkdown: (p, md) =>
      {
        renderedParent = p;
        renderedMarkdown = md;
      });

    Assert.That(overlay, Is.Not.Null);
    Assert.That(overlay!.transform.parent, Is.EqualTo(panelRoot.transform));
    Assert.That(overlay.GetComponent<LayoutElement>().ignoreLayout, Is.True);
    Assert.That(renderedParent, Is.Not.Null);
    Assert.That(renderedMarkdown, Is.EqualTo("# ValheimRAFT\n\nBody text."));

    // Top-level README should NOT show Back button.
    var header = overlay.transform.Find("ModReadmeCard/ModReadmeHeader");
    Assert.That(header, Is.Not.Null);
    Assert.That(header!.Find("BackToReadmeButton"), Is.Null);
    Assert.That(header.Find("ModReadmeTitle")!.GetComponent<Text>().text, Does.Contain("ValheimRAFT (7.0.0) — README"));

    var closeBtn = header.Find("CloseReadmeButton")!.GetComponent<Button>();
    closeBtn.onClick.Invoke();
    Assert.That(closed, Is.True);

    // Sub-document path shows Back button and invokes callback.
    var wentBack = false;
    var subOverlay = ModReadmeOverlayView.Render(
      panelRoot.transform,
      report,
      "docs/tutorials/Tutorial_Basics.md",
      "# Tutorial",
      onClose: () => { },
      onBackToReadme: () => wentBack = true,
      renderMarkdown: (_, _) => { });

    var subHeader = subOverlay!.transform.Find("ModReadmeCard/ModReadmeHeader");
    Assert.That(subHeader!.Find("ModReadmeTitle")!.GetComponent<Text>().text, Does.Contain("docs/tutorials/Tutorial_Basics.md"));
    var backBtn = subHeader.Find("BackToReadmeButton")!.GetComponent<Button>();
    backBtn.onClick.Invoke();
    Assert.That(wentBack, Is.True);
  }
}
