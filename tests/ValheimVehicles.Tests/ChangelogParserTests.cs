using NUnit.Framework;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests;

[TestFixture]
public class ChangelogParserTests
{
  private const string Sample = @"# Changelog

Intro text.

---

## v6.x.x Highlights

- Big feature

### Bug Fixes

- Fixed a thing

<!-- CHANGELOG:START -->
### v6.0.1-beta ([Docs](https://example.com/docs))
- fix one

### v6.0.0-beta
- first six

### v5.1.4
- five
<!-- CHANGELOG:END -->

## [4.2.2] - 2026-03-14

### Fixed
- legacy fix

### v6.0.1-beta
- duplicated block that must be ignored

## [4.2.0] — 2026-03-13
- legacy add
";

  [Test]
  public void Parse_GroupsByMajorNewestFirst()
  {
    var sections = ChangelogParser.Parse(Sample);

    Assert.That(sections.ConvertAll(s => s.Major), Is.EqualTo(new[] { 6, 5, 4 }));
    Assert.That(sections[0].Title, Is.EqualTo("v6.x.x"));
  }

  [Test]
  public void Parse_HighlightsFirstThenNewestReleaseFirst()
  {
    var v6 = ChangelogParser.Parse(Sample)[0];

    Assert.That(v6.Releases.ConvertAll(r => r.Heading),
      Is.EqualTo(new[] { "v6.x.x Highlights", "v6.0.1-beta", "v6.0.0-beta" }));
    Assert.That(v6.Releases[0].IsHighlights, Is.True);
    Assert.That(v6.Releases[0].Markdown, Does.Contain("### Bug Fixes").And.Contain("Big feature"));
  }

  [Test]
  public void Parse_DocsLinkBecomesFirstBodyLine_AndCommentsAndRulesAreStripped()
  {
    var release = ChangelogParser.Parse(Sample)[0].Releases[1];

    Assert.That(release.Markdown, Does.StartWith("[Docs](https://example.com/docs)"));
    Assert.That(release.Markdown, Does.Contain("fix one"));
    Assert.That(release.Markdown, Does.Not.Contain("CHANGELOG:"));
    Assert.That(ChangelogParser.Parse(Sample)[0].Releases[0].Markdown, Does.Not.Contain("---"));
  }

  [Test]
  public void Parse_RepeatedReleaseHeadingsAreIgnoredAndDoNotLeakIntoLegacyEntries()
  {
    var sections = ChangelogParser.Parse(Sample);
    var v4 = sections[2];

    Assert.That(v4.Releases.ConvertAll(r => r.Heading), Is.EqualTo(new[] { "v4.2.2 (2026-03-14)", "v4.2.0 (2026-03-13)" }));
    Assert.That(v4.Releases[0].Markdown, Does.Contain("legacy fix").And.Not.Contain("duplicated block"));
    Assert.That(sections[0].Releases, Has.Count.EqualTo(3));
  }

  [Test]
  public void Parse_StableOutranksPrereleaseOfSameVersion()
  {
    var sections = ChangelogParser.Parse("### v2.1.0-beta\n- b\n### v2.1.0\n- s\n### v2.0.9\n- old\n### v2.10.0\n- newer");

    Assert.That(sections[0].Releases.ConvertAll(r => r.Heading),
      Is.EqualTo(new[] { "v2.10.0", "v2.1.0", "v2.1.0-beta", "v2.0.9" }));
  }

  [TestCase(null)]
  [TestCase("")]
  [TestCase("   ")]
  [TestCase("# Changelog\n\nNo versions here.\n\n### Fixed\n- text")]
  public void Parse_NoReleases_ReturnsEmpty(string? markdown)
  {
    Assert.That(ChangelogParser.Parse(markdown), Is.Empty);
  }

  [Test]
  public void Parse_ReleaseWithoutBody_YieldsEmptyMarkdown()
  {
    var sections = ChangelogParser.Parse("### v1.0.0\n\n---\n");

    Assert.That(sections[0].Releases[0].Markdown, Is.Empty);
  }

  [Test]
  public void EmbeddedMarkdownReader_UnreadableAssembly_ReturnsNull()
  {
    // Dynamic assemblies throw NotSupportedException from GetManifestResourceNames.
    var dynamicAssembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
      new System.Reflection.AssemblyName("DynamicNoResources"), System.Reflection.Emit.AssemblyBuilderAccess.Run);

    Assert.That(EmbeddedMarkdownReader.TryRead(dynamicAssembly, "CHANGELOG.md"), Is.Null);
  }

  [Test]
  public void EmbeddedMarkdownReader_MissingResource_ReturnsNull()
  {
    Assert.That(EmbeddedMarkdownReader.TryRead(typeof(ValheimVehiclesPlugin).Assembly, "DoesNotExist.md"), Is.Null);
  }

  [Test]
  public void Parse_EmbeddedChangelog_LatestMajorFirstAndNoDuplicateHeadings()
  {
    var changelog = EmbeddedMarkdownReader.TryRead(typeof(ValheimVehiclesPlugin).Assembly, "CHANGELOG.md");
    Assert.That(changelog, Is.Not.Null, "CHANGELOG.md must be embedded in ValheimVehicles.dll");

    var sections = ChangelogParser.Parse(changelog);
    var headings = new System.Collections.Generic.HashSet<string>();

    Assert.That(sections, Is.Not.Empty);
    Assert.That(sections[0].Major, Is.GreaterThanOrEqualTo(6));
    foreach (var section in sections)
    foreach (var release in section.Releases)
    {
      Assert.That(headings.Add(release.Heading), Is.True, $"duplicate {release.Heading}");
    }
  }
}
