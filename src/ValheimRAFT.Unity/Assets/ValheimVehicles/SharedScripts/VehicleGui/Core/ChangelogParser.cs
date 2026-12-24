using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{

public sealed class ChangelogRelease
{
  public int Major { get; set; }
  public int Minor { get; set; }
  public int Patch { get; set; }
  public string Prerelease { get; set; } = string.Empty;
  public bool IsHighlights { get; set; }
  public string Heading { get; set; } = string.Empty;
  public string Markdown { get; set; } = string.Empty;
}

public sealed class ChangelogMajorSection
{
  public int Major { get; set; }
  public string Title => $"v{Major}.x.x";
  public List<ChangelogRelease> Releases { get; } = new();
}

/// <summary>
/// Splits CHANGELOG.md into major-version sections (newest first), each holding its minor.patch releases.
/// The generated changelog block can repeat under legacy headings, so repeated release headings are dropped.
/// </summary>
public static class ChangelogParser
{
  private static readonly Regex ReleaseHeadingRegex = new(
    @"^#{2,4}\s+\[?v?(?<maj>\d+)\.(?<min>\d+|x)(?:\.(?<pat>\d+|x))?(?<pre>-[0-9A-Za-z.]+)?\]?(?<rest>.*)$",
    RegexOptions.Compiled | RegexOptions.IgnoreCase);

  private static readonly Regex DateRegex = new(@"\d{4}-\d{2}-\d{2}", RegexOptions.Compiled);
  private static readonly Regex FirstLinkRegex = new(@"\[(?<label>[^\]]+)\]\((?<url>[^)]+)\)", RegexOptions.Compiled);
  private static readonly Regex CommentLineRegex = new(@"^\s*<!--.*-->\s*$", RegexOptions.Compiled);

  public static List<ChangelogMajorSection> Parse(string? markdown)
  {
    var sections = new List<ChangelogMajorSection>();
    if (string.IsNullOrWhiteSpace(markdown)) return sections;

    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var releases = new List<ChangelogRelease>();
    ChangelogRelease? current = null;
    StringBuilder? body = null;

    void Flush()
    {
      if (current != null && body != null)
      {
        current.Markdown = TrimBody(body.ToString());
        releases.Add(current);
      }

      current = null;
      body = null;
    }

    foreach (var rawLine in markdown!.Replace("\r\n", "\n").Split('\n'))
    {
      var match = ReleaseHeadingRegex.Match(rawLine.Trim());
      if (match.Success)
      {
        Flush();
        var release = BuildRelease(match);
        if (!seen.Add(GetKey(release))) continue;

        current = release;
        body = new StringBuilder();
        var link = FirstLinkRegex.Match(match.Groups["rest"].Value);
        if (link.Success) body.Append('[').Append(link.Groups["label"].Value).Append("](").Append(link.Groups["url"].Value).Append(")\n");
        continue;
      }

      if (body == null || CommentLineRegex.IsMatch(rawLine)) continue;
      body.Append(rawLine).Append('\n');
    }

    Flush();

    foreach (var release in releases)
    {
      var section = sections.Find(s => s.Major == release.Major);
      if (section == null)
      {
        section = new ChangelogMajorSection { Major = release.Major };
        sections.Add(section);
      }

      section.Releases.Add(release);
    }

    sections.Sort((a, b) => b.Major.CompareTo(a.Major));
    foreach (var section in sections) section.Releases.Sort(CompareReleasesNewestFirst);
    return sections;
  }

  private static ChangelogRelease BuildRelease(Match match)
  {
    var minorText = match.Groups["min"].Value;
    var patchText = match.Groups["pat"].Value;
    var isHighlights = minorText.Equals("x", StringComparison.OrdinalIgnoreCase) ||
                       patchText.Equals("x", StringComparison.OrdinalIgnoreCase);
    var release = new ChangelogRelease
    {
      Major = int.Parse(match.Groups["maj"].Value, CultureInfo.InvariantCulture),
      Minor = int.TryParse(minorText, NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ? minor : 0,
      Patch = int.TryParse(patchText, NumberStyles.None, CultureInfo.InvariantCulture, out var patch) ? patch : 0,
      Prerelease = match.Groups["pre"].Value.TrimStart('-'),
      IsHighlights = isHighlights
    };

    var date = DateRegex.Match(match.Groups["rest"].Value);
    var suffix = date.Success ? $" ({date.Value})" : string.Empty;
    release.Heading = isHighlights
      ? $"v{release.Major}.x.x Highlights"
      : $"v{release.Major}.{release.Minor}.{release.Patch}{(release.Prerelease.Length > 0 ? "-" + release.Prerelease : string.Empty)}{suffix}";
    return release;
  }

  private static string GetKey(ChangelogRelease release)
  {
    return release.IsHighlights
      ? $"{release.Major}.x"
      : $"{release.Major}.{release.Minor}.{release.Patch}-{release.Prerelease}";
  }

  private static int CompareReleasesNewestFirst(ChangelogRelease a, ChangelogRelease b)
  {
    if (a.IsHighlights != b.IsHighlights) return a.IsHighlights ? -1 : 1;
    var minor = b.Minor.CompareTo(a.Minor);
    if (minor != 0) return minor;
    var patch = b.Patch.CompareTo(a.Patch);
    if (patch != 0) return patch;
    // Stable outranks a prerelease of the same version.
    if (a.Prerelease.Length == 0 != (b.Prerelease.Length == 0)) return a.Prerelease.Length == 0 ? -1 : 1;
    return string.CompareOrdinal(b.Prerelease, a.Prerelease);
  }

  private static string TrimBody(string body)
  {
    var lines = new List<string>(body.Split('\n'));
    while (lines.Count > 0 && IsBlankOrRule(lines[lines.Count - 1])) lines.RemoveAt(lines.Count - 1);
    while (lines.Count > 0 && IsBlankOrRule(lines[0])) lines.RemoveAt(0);
    return string.Join("\n", lines);
  }

  private static bool IsBlankOrRule(string line)
  {
    var trimmed = line.Trim();
    return trimmed.Length == 0 || trimmed == "---";
  }
}
}
