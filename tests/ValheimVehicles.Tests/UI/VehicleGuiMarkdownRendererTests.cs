using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
[NonParallelizable]
public class VehicleGuiMarkdownRendererTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness().UseModule(new UnityUiHarnessModule());
    _harmony = new Harmony($"com.valheimvehicles.tests.mdrenderer.{Guid.NewGuid():N}");
    var sendChildProp = AccessTools.PropertySetter(typeof(RectTransform), "sendChildDimensionsChange");
    if (sendChildProp != null)
    {
      _harmony.Patch(sendChildProp, prefix: new HarmonyMethod(typeof(VehicleGuiMarkdownRendererTests), nameof(SkipMethod)));
    }

    var crossFade = AccessTools.Method(
      typeof(Graphic),
      nameof(Graphic.CrossFadeColor),
      new[] { typeof(Color), typeof(float), typeof(bool), typeof(bool), typeof(bool) });
    if (crossFade != null)
    {
      _harmony.Patch(crossFade, prefix: new HarmonyMethod(typeof(VehicleGuiMarkdownRendererTests), nameof(SkipMethod)));
    }
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private static bool SkipMethod() => false;

  private static bool FakeScreenToLocal(out Vector2 localPoint, ref bool __result)
  {
    localPoint = new Vector2(15f, 10f);
    __result = true;
    return false;
  }

  private static bool FakeLinesGetter(ref IList<UILineInfo> __result)
  {
    __result = new List<UILineInfo>();
    return false;
  }

  private static bool FakeCharsGetter(ref IList<UICharInfo> __result)
  {
    __result = new List<UICharInfo>();
    return false;
  }

  [Test]
  public void Render_CoversTextInlineLinksCodeMermaidHyperlinksImagesAndTables()
  {
    var widgets = new VehicleGuiWidgets();
    var images = new MarkdownImageLoader();
    var cacheField = typeof(MarkdownImageLoader).GetField("_cache", BindingFlags.NonPublic | BindingFlags.Instance);
    var cache = (Dictionary<string, Texture2D?>)cacheField!.GetValue(images)!;
    cache["https://example.com/failed.png"] = null;
    cache["https://example.com/ok.png"] = new Texture2D(2, 2);

    var openedUrls = new List<string>();
    var openedSubReadmes = new List<string>();
    var renderer = new VehicleGuiMarkdownRenderer(
      widgets,
      images,
      url => openedUrls.Add(url),
      sub => openedSubReadmes.Add(sub));

    var root = new GameObject("MdRoot", typeof(RectTransform));
    var markdown = string.Join("\n", new[]
    {
      "# Heading",
      "",
      "Paragraph with [InlineMod](https://example.com/mod) and [LocalGuide](docs/guide.md).",
      "",
      "```csharp",
      "var x = 1;",
      "```",
      "",
      "```mermaid",
      "flowchart TD",
      "  A --> B",
      "```",
      "",
      "```mermaid",
      "not a valid diagram",
      "```",
      "",
      "[Sub Doc](docs/sub.md)",
      "",
      "[External Site](https://example.com/site)",
      "",
      "![Pending](https://example.com/pending.png)",
      "",
      "![Failed](https://example.com/failed.png)",
      "",
      "![](https://example.com/failed.png)",
      "",
      "![Loaded](https://example.com/ok.png)",
      "",
      "<table><tr><th>Name</th><th>Icon</th><th>Description</th></tr><tr><td>Hammer</td><td><img src=\"https://example.com/ok.png\" width=\"64\" alt=\"Hammer\"/></td><td>Builds things</td></tr><tr><td>Single</td></tr></table>"
    });

    renderer.Render(root.transform, markdown);

    // Inline link handler attached to the paragraph with inline links.
    var handler = root.GetComponentInChildren<MarkdownInlineLinkHandler>();
    Assert.That(handler, Is.Not.Null);

    // Click all standalone hyperlink buttons to verify both OpenUrl and OpenSubReadme paths.
    var buttons = root.GetComponentsInChildren<Button>();
    Assert.That(buttons.Length, Is.GreaterThanOrEqualTo(2));
    foreach (var btn in buttons)
    {
      btn.onClick.Invoke();
    }

    Assert.That(openedSubReadmes, Does.Contain("docs/sub.md"));
    Assert.That(openedUrls, Does.Contain("https://example.com/site"));

    // Verify table rows rendered.
    var tableRow = root.transform.Find("TableRow");
    Assert.That(tableRow, Is.Not.Null);
  }

  [Test]
  public void MarkdownInlineLinkHandler_HandlesClicksNullGuardsAndBothLinkActions()
  {
    var go = new GameObject("InlineText", typeof(RectTransform), typeof(Text));
    var txt = go.GetComponent<Text>();
    var handler = go.AddComponent<MarkdownInlineLinkHandler>();

    // Unconfigured / null eventData returns safely.
    Assert.DoesNotThrow(() => handler.OnPointerClick(null));
    var evt = new PointerEventData(null) { position = new Vector2(15f, 10f) };
    Assert.DoesNotThrow(() => handler.OnPointerClick(evt));

    string? lastUrl = null;
    string? lastSub = null;
    var spans = new List<MarkdownInlineLinkSpan>
    {
      new MarkdownInlineLinkSpan
      {
        StartIndex = 0,
        EndIndex = 2,
        Label = "Go",
        Url = "https://example.com/go",
        LinkAction = MarkdownLinkAction.OpenUrl
      },
      new MarkdownInlineLinkSpan
      {
        StartIndex = 3,
        EndIndex = 5,
        Label = "Sub",
        Url = "docs/sub.md",
        LinkAction = MarkdownLinkAction.OpenSubReadme
      }
    };

    handler.Configure(txt, spans, url => lastUrl = url, sub => lastSub = sub);

    // InvokeLink null/empty guards.
    handler.InvokeLink(null);
    handler.InvokeLink(new MarkdownInlineLinkSpan { Url = " " });
    Assert.That(lastUrl, Is.Null);
    Assert.That(lastSub, Is.Null);

    var lines = new List<UILineInfo>
    {
      new UILineInfo { startCharIdx = 0, topY = 20f, height = 20 }
    };
    var chars = new List<UICharInfo>
    {
      new UICharInfo { cursorPos = new Vector2(0f, 20f), charWidth = 10f },
      new UICharInfo { cursorPos = new Vector2(10f, 20f), charWidth = 10f },
      new UICharInfo { cursorPos = new Vector2(20f, 20f), charWidth = 10f },
      new UICharInfo { cursorPos = new Vector2(30f, 20f), charWidth = 10f },
      new UICharInfo { cursorPos = new Vector2(40f, 20f), charWidth = 10f }
    };

    // Hit default ScreenToLocal + LayoutDataProvider paths (with RectTransformUtility patched for headless).
    var screenToLocalMethod = AccessTools.Method(
      typeof(RectTransformUtility),
      nameof(RectTransformUtility.ScreenPointToLocalPointInRectangle),
      new[] { typeof(RectTransform), typeof(Vector2), typeof(Camera), typeof(Vector2).MakeByRefType() });
    if (screenToLocalMethod != null)
    {
      _harmony.Patch(screenToLocalMethod, prefix: new HarmonyMethod(typeof(VehicleGuiMarkdownRendererTests), nameof(FakeScreenToLocal)));
    }

    var linesGetter = AccessTools.PropertyGetter(typeof(TextGenerator), nameof(TextGenerator.lines));
    if (linesGetter != null)
    {
      _harmony.Patch(linesGetter, prefix: new HarmonyMethod(typeof(VehicleGuiMarkdownRendererTests), nameof(FakeLinesGetter)));
    }

    var charsGetter = AccessTools.PropertyGetter(typeof(TextGenerator), nameof(TextGenerator.characters));
    if (charsGetter != null)
    {
      _harmony.Patch(charsGetter, prefix: new HarmonyMethod(typeof(VehicleGuiMarkdownRendererTests), nameof(FakeCharsGetter)));
    }

    Assert.DoesNotThrow(() => handler.OnPointerClick(evt));

    // Screen-to-local miss returns early.
    handler.ScreenToLocal = (_, _, _) => (false, Vector2.zero);
    handler.LayoutDataProvider = _ => (lines, chars, 1f);
    handler.OnPointerClick(evt);
    Assert.That(lastUrl, Is.Null);

    // Hit first span (OpenUrl).
    handler.ScreenToLocal = (_, _, _) => (true, new Vector2(15f, 10f));
    handler.OnPointerClick(evt);
    Assert.That(lastUrl, Is.EqualTo("https://example.com/go"));

    // Hit second span (OpenSubReadme).
    handler.ScreenToLocal = (_, _, _) => (true, new Vector2(35f, 10f));
    handler.OnPointerClick(evt);
    Assert.That(lastSub, Is.EqualTo("docs/sub.md"));

    // Miss span (non-link char index 2).
    lastUrl = null;
    handler.ScreenToLocal = (_, _, _) => (true, new Vector2(25f, 10f));
    handler.OnPointerClick(evt);
    Assert.That(lastUrl, Is.Null);

    // Also cover lineEnd > characters.Count clamp in MarkdownInlineLinkHitTester.
    var clampedLines = new List<UILineInfo>
    {
      new UILineInfo { startCharIdx = 0, topY = 20f, height = 20 },
      new UILineInfo { startCharIdx = 99, topY = 0f, height = 20 }
    };
    Assert.That(
      MarkdownInlineLinkHitTester.FindClickedLink(new Vector2(15f, 10f), clampedLines, chars, 1f, spans),
      Is.Not.Null);
  }
}
