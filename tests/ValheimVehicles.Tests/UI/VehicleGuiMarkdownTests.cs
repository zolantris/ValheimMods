using System.Collections.Generic;
using NUnit.Framework;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.VehicleGui;

namespace ValheimVehicles.Tests.UI;

[TestFixture]
public class VehicleGuiMarkdownTests
{
  [Test]
  public void VehicleGuiDocNavigation_TracksActivePathAndReset()
  {
    var nav = new VehicleGuiDocNavigation();
    Assert.That(nav.ActivePath, Is.EqualTo(VehicleGuiDocNavigation.ReadmePath));
    Assert.That(nav.IsReadme, Is.True);

    nav.Open("docs/cannons.md");
    Assert.That(nav.ActivePath, Is.EqualTo("docs/cannons.md"));
    Assert.That(nav.IsReadme, Is.False);

    nav.Open("readme.md");
    Assert.That(nav.IsReadme, Is.True);

    nav.Open("docs/rails.md");
    nav.Open("   ");
    Assert.That(nav.ActivePath, Is.EqualTo(VehicleGuiDocNavigation.ReadmePath));
    Assert.That(nav.IsReadme, Is.True);

    nav.Open("docs/swivels.md");
    nav.Reset();
    Assert.That(nav.ActivePath, Is.EqualTo(VehicleGuiDocNavigation.ReadmePath));
    Assert.That(nav.IsReadme, Is.True);
  }

  [Test]
  public void MarkdownInspectorCore_CountsSummarizesAndDescribesAst()
  {
    Assert.That(MarkdownInspectorCore.DescribeSummary(new List<MarkdownBlock>()), Is.EqualTo("0 blocks"));
    Assert.That(MarkdownInspectorCore.DescribeAst(new List<MarkdownBlock>()), Is.EqualTo(string.Empty));

    var single = new List<MarkdownBlock>
    {
      new MarkdownBlock { Kind = MarkdownBlockKind.Heading, HeadingLevel = 1, Text = "Title" }
    };
    Assert.That(MarkdownInspectorCore.DescribeSummary(single), Is.EqualTo("1 block: Heading=1"));

    var longText = new string('a', MarkdownInspectorCore.MaxDescribedTextLength + 10);
    var blocks = new List<MarkdownBlock>
    {
      new MarkdownBlock { Kind = MarkdownBlockKind.Heading, HeadingLevel = 2, Text = "Intro\nLine" },
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.TableRow,
        Cells = new List<MarkdownTableCell>
        {
          new MarkdownTableCell { Text = "A" },
          new MarkdownTableCell { Text = "B" }
        }
      },
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.ExternalLink,
        Text = "Demo",
        Url = "https://example.com/video",
        IsVideoLink = true
      },
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.Image,
        Text = "Icon",
        Url = "https://example.com/icon.png",
        ImageWidth = 64
      },
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.Paragraph,
        Text = longText,
        Links = new List<MarkdownInlineLink>
        {
          new MarkdownInlineLink { Label = "Docs", Url = "https://example.com" }
        }
      }
    };

    var counts = MarkdownInspectorCore.CountByKind(blocks);
    Assert.That(counts[MarkdownBlockKind.Heading], Is.EqualTo(1));
    Assert.That(counts[MarkdownBlockKind.TableRow], Is.EqualTo(1));
    Assert.That(counts[MarkdownBlockKind.ExternalLink], Is.EqualTo(1));
    Assert.That(counts[MarkdownBlockKind.Image], Is.EqualTo(1));
    Assert.That(counts[MarkdownBlockKind.Paragraph], Is.EqualTo(1));

    var summary = MarkdownInspectorCore.DescribeSummary(blocks);
    Assert.That(summary, Does.StartWith("5 blocks: "));
    Assert.That(summary, Does.Contain("Heading=1"));
    Assert.That(summary, Does.Contain("Paragraph=1"));

    var ast = MarkdownInspectorCore.DescribeAst(blocks);
    Assert.That(ast, Does.Contain("[0] Heading h2 \"Intro Line\""));
    Assert.That(ast, Does.Contain("[1] TableRow cells=2"));
    Assert.That(ast, Does.Contain("[2] ExternalLink video url=https://example.com/video \"Demo\""));
    Assert.That(ast, Does.Contain("[3] Image width=64 url=https://example.com/icon.png \"Icon\""));
    Assert.That(ast, Does.Contain("[4] Paragraph links=1"));
    Assert.That(ast, Does.Contain("…\""));

    var mermaidBlocks = new List<MarkdownBlock>
    {
      new MarkdownBlock { Kind = MarkdownBlockKind.MermaidDiagram, CodeLanguage = "mermaid", Text = "flowchart TD\nA --> B" }
    };
    Assert.That(MarkdownInspectorCore.DescribeSummary(mermaidBlocks), Is.EqualTo("1 block: MermaidDiagram=1"));
    Assert.That(MarkdownInspectorCore.DescribeAst(mermaidBlocks), Does.Contain("[0] MermaidDiagram"));
  }

  [Test]
  public void MarkdownRenderPlanner_PlansAllBlockKindsAndHeadingSizes()
  {
    Assert.That(MarkdownRenderPlanner.GetHeadingFontSize(1), Is.EqualTo(22));
    Assert.That(MarkdownRenderPlanner.GetHeadingFontSize(2), Is.EqualTo(19));
    Assert.That(MarkdownRenderPlanner.GetHeadingFontSize(3), Is.EqualTo(17));
    Assert.That(MarkdownRenderPlanner.Plan(null), Is.Empty);

    var linkOnlyLabel = "Guide";
    var blocks = new List<MarkdownBlock>
    {
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.Heading,
        HeadingLevel = 1,
        Text = $"Main {string.Format(MarkdownRenderPlanner.InlineLinkColorTag, "HLink")}",
        Links = new List<MarkdownInlineLink>
        {
          new MarkdownInlineLink { Label = "HLink", Url = "https://example.com/h" }
        }
      },
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.BulletItem,
        Text = string.Format(MarkdownRenderPlanner.InlineLinkColorTag, linkOnlyLabel),
        Links = new List<MarkdownInlineLink>
        {
          new MarkdownInlineLink { Label = linkOnlyLabel, Url = "https://example.com/guide" }
        }
      },
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.BulletItem,
        Text = $"Normal bullet {string.Format(MarkdownRenderPlanner.InlineLinkColorTag, "Ref")}",
        Links = new List<MarkdownInlineLink>
        {
          new MarkdownInlineLink { Label = "Ref", Url = "docs/ref.md" }
        }
      },
      new MarkdownBlock { Kind = MarkdownBlockKind.CodeBlock, Text = "var x = 1;" },
      new MarkdownBlock { Kind = MarkdownBlockKind.MermaidDiagram, CodeLanguage = "mermaid", Text = "flowchart TD\nA --> B" },
      new MarkdownBlock { Kind = MarkdownBlockKind.SubReadmeLink, Text = "Sub", Url = "docs/sub.md" },
      new MarkdownBlock { Kind = MarkdownBlockKind.ExternalLink, Text = "Site", Url = "https://example.com", IsVideoLink = false },
      new MarkdownBlock { Kind = MarkdownBlockKind.ExternalLink, Text = "Vid", Url = "https://youtu.be/abc", IsVideoLink = true },
      new MarkdownBlock { Kind = MarkdownBlockKind.Image, Text = "Img", Url = "https://example.com/a.png", ImageWidth = 128 },
      new MarkdownBlock { Kind = MarkdownBlockKind.TableRow, Cells = new List<MarkdownTableCell>() },
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.TableRow,
        Cells = new List<MarkdownTableCell> { new MarkdownTableCell { Text = "Cell" } }
      },
      new MarkdownBlock
      {
        Kind = MarkdownBlockKind.Paragraph,
        Text = "Body with plain P link",
        Links = new List<MarkdownInlineLink>
        {
          new MarkdownInlineLink { Label = "P", Url = "https://example.com/p" },
          new MarkdownInlineLink { Label = "MissingLabel", Url = "https://example.com/missing" },
          new MarkdownInlineLink { Label = "", Url = "https://example.com/empty" }
        }
      }
    };

    var items = MarkdownRenderPlanner.Plan(blocks);
    Assert.That(items.Count, Is.EqualTo(11));
    Assert.That(items[0].Kind, Is.EqualTo(MarkdownRenderItemKind.Text));
    Assert.That(items[0].Style, Is.EqualTo(MarkdownTextStyle.Heading));
    Assert.That(items[0].FontSize, Is.EqualTo(22));
    Assert.That(items[0].InlineLinks.Count, Is.EqualTo(1));
    Assert.That(items[0].InlineLinks[0].Label, Is.EqualTo("HLink"));
    Assert.That(items[0].InlineLinks[0].LinkAction, Is.EqualTo(MarkdownLinkAction.OpenUrl));

    Assert.That(items[1].Kind, Is.EqualTo(MarkdownRenderItemKind.Hyperlink));
    Assert.That(items[1].Text, Is.EqualTo($"{MarkdownRenderPlanner.BulletLinkPrefix}Guide"));

    Assert.That(items[2].Kind, Is.EqualTo(MarkdownRenderItemKind.Text));
    Assert.That(items[2].Text, Does.StartWith($"{MarkdownRenderPlanner.BulletPrefix}Normal bullet "));
    Assert.That(items[2].InlineLinks.Count, Is.EqualTo(1));
    Assert.That(items[2].InlineLinks[0].Label, Is.EqualTo("Ref"));
    Assert.That(items[2].InlineLinks[0].LinkAction, Is.EqualTo(MarkdownLinkAction.OpenSubReadme));

    Assert.That(items[3].Kind, Is.EqualTo(MarkdownRenderItemKind.CodeBlock));
    Assert.That(items[3].Style, Is.EqualTo(MarkdownTextStyle.Code));
    Assert.That(items[3].FontSize, Is.EqualTo(MarkdownRenderPlanner.CodeFontSize));

    Assert.That(items[4].Kind, Is.EqualTo(MarkdownRenderItemKind.MermaidDiagram));
    Assert.That(items[4].Text, Is.EqualTo("flowchart TD\nA --> B"));

    Assert.That(items[5].Kind, Is.EqualTo(MarkdownRenderItemKind.Hyperlink));
    Assert.That(items[5].LinkAction, Is.EqualTo(MarkdownLinkAction.OpenSubReadme));

    Assert.That(items[6].Text, Is.EqualTo($"{MarkdownRenderPlanner.DefaultLinkPrefix}Site"));
    Assert.That(items[7].Text, Is.EqualTo($"{MarkdownRenderPlanner.VideoLinkPrefix}Vid"));

    Assert.That(items[8].Kind, Is.EqualTo(MarkdownRenderItemKind.Image));
    Assert.That(items[8].ImageWidth, Is.EqualTo(128));

    Assert.That(items[9].Kind, Is.EqualTo(MarkdownRenderItemKind.TableRow));
    Assert.That(items[9].Cells.Count, Is.EqualTo(1));

    Assert.That(items[10].Kind, Is.EqualTo(MarkdownRenderItemKind.Text));
    Assert.That(items[10].Text, Is.EqualTo("Body with plain P link"));
    Assert.That(items[10].InlineLinks.Count, Is.EqualTo(1));
    Assert.That(items[10].InlineLinks[0].Label, Is.EqualTo("P"));
    Assert.That(items[10].InlineLinks[0].StartIndex, Is.EqualTo(16));
    Assert.That(items[10].InlineLinks[0].EndIndex, Is.EqualTo(17));
  }

  [Test]
  public void MarkdownInlineLinkHitTester_FindsClickedSpanAndRejectsMisses()
  {
    var lines = new List<UnityEngine.UILineInfo>
    {
      new UnityEngine.UILineInfo { startCharIdx = 0, topY = 20f, height = 20 },
      new UnityEngine.UILineInfo { startCharIdx = 4, topY = 0f, height = 20 }
    };
    var chars = new List<UnityEngine.UICharInfo>
    {
      new UnityEngine.UICharInfo { cursorPos = new UnityEngine.Vector2(0f, 20f), charWidth = 0f }, // rich-text tag char
      new UnityEngine.UICharInfo { cursorPos = new UnityEngine.Vector2(0f, 20f), charWidth = 10f },
      new UnityEngine.UICharInfo { cursorPos = new UnityEngine.Vector2(10f, 20f), charWidth = 10f },
      new UnityEngine.UICharInfo { cursorPos = new UnityEngine.Vector2(20f, 20f), charWidth = 10f },
      new UnityEngine.UICharInfo { cursorPos = new UnityEngine.Vector2(0f, 0f), charWidth = 12f }
    };
    var spans = new List<MarkdownInlineLinkSpan>
    {
      new MarkdownInlineLinkSpan
      {
        StartIndex = 2,
        EndIndex = 4,
        Label = "Go",
        Url = "https://example.com/go",
        LinkAction = MarkdownLinkAction.OpenUrl
      }
    };

    Assert.That(MarkdownInlineLinkHitTester.FindClickedLink(UnityEngine.Vector2.zero, null, chars, 1f, spans), Is.Null);
    Assert.That(MarkdownInlineLinkHitTester.FindClickedLink(UnityEngine.Vector2.zero, lines, null, 1f, spans), Is.Null);
    Assert.That(MarkdownInlineLinkHitTester.FindClickedLink(UnityEngine.Vector2.zero, lines, chars, 1f, null), Is.Null);

    // Hit inside span (char index 2: x in [10, 20], y in [0, 20])
    var hit = MarkdownInlineLinkHitTester.FindClickedLink(new UnityEngine.Vector2(15f, 10f), lines, chars, 1f, spans);
    Assert.That(hit, Is.Not.Null);
    Assert.That(hit!.Url, Is.EqualTo("https://example.com/go"));

    // Click on non-link char on line 0 (char index 1: x in [0, 10])
    Assert.That(MarkdownInlineLinkHitTester.FindClickedLink(new UnityEngine.Vector2(5f, 10f), lines, chars, 1f, spans), Is.Null);

    // Click outside all chars horizontally
    Assert.That(MarkdownInlineLinkHitTester.FindClickedLink(new UnityEngine.Vector2(99f, 10f), lines, chars, 1f, spans), Is.Null);

    // Click outside all lines vertically
    Assert.That(MarkdownInlineLinkHitTester.FindClickedLink(new UnityEngine.Vector2(15f, -50f), lines, chars, 1f, spans), Is.Null);

    // Click on second line (char index 4, not in span) with ppu fallback <= 0
    Assert.That(MarkdownInlineLinkHitTester.FindClickedLink(new UnityEngine.Vector2(5f, -10f), lines, chars, 0f, spans), Is.Null);
  }

  [Test]
  public void MarkdownImageLoader_InitializesEmpty()
  {
    var loader = new MarkdownImageLoader();
    Assert.That(loader.TryGet("https://example.com/missing.png", out var tex), Is.False);
    Assert.That(tex, Is.Null);
    Assert.That(loader.TakeChanged(), Is.False);
  }
}
