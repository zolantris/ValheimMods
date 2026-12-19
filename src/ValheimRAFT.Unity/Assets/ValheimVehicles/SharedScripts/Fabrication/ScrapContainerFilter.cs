using System;
using System.Text.RegularExpressions;

namespace ValheimVehicles.SharedScripts.Fabrication
{
  /// <summary>
  /// Pure C# prefab name and regex filter for excluding special or 3rd-party mod containers
  /// from being used as Vehicle Scrapping storage targets.
  /// </summary>
  public static class ScrapContainerFilter
  {
    private static readonly string[] BuiltInIgnoredSubstrings =
    {
      "logistics_crate",
      "logistics_supply",
      "logistics_demand",
      "logistics_buffer",
      "supply_crate",
      "demand_crate",
      "buffer_crate",
      "vehicle_deletion_chest",
      "vehicledeletionchest"
    };

    private static string _cachedPattern = string.Empty;
    private static Regex _cachedRegex;
    private static bool _cachedPatternInvalid;

    public static string NormalizePrefabName(string rawName)
    {
      if (string.IsNullOrWhiteSpace(rawName))
      {
        return string.Empty;
      }

      var trimmed = rawName.Trim();
      const string cloneSuffix = "(Clone)";
      if (trimmed.EndsWith(cloneSuffix, StringComparison.OrdinalIgnoreCase))
      {
        trimmed = trimmed.Substring(0, trimmed.Length - cloneSuffix.Length).Trim();
      }

      return trimmed;
    }

    public static bool IsPrefabIgnored(string rawPrefabName, string customIgnoreRegexPattern = null)
    {
      var normalized = NormalizePrefabName(rawPrefabName);
      if (string.IsNullOrEmpty(normalized))
      {
        return true;
      }

      for (var i = 0; i < BuiltInIgnoredSubstrings.Length; i++)
      {
        if (normalized.IndexOf(BuiltInIgnoredSubstrings[i], StringComparison.OrdinalIgnoreCase) >= 0)
        {
          return true;
        }
      }

      if (string.IsNullOrWhiteSpace(customIgnoreRegexPattern))
      {
        return false;
      }

      var regex = GetOrCompileRegex(customIgnoreRegexPattern);
      return regex != null && regex.IsMatch(normalized);
    }

    private static Regex GetOrCompileRegex(string pattern)
    {
      if (string.Equals(_cachedPattern, pattern, StringComparison.Ordinal))
      {
        return _cachedPatternInvalid ? null : _cachedRegex;
      }

      _cachedPattern = pattern;
      try
      {
        _cachedRegex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));
        _cachedPatternInvalid = false;
        return _cachedRegex;
      }
      catch (ArgumentException)
      {
        _cachedRegex = null;
        _cachedPatternInvalid = true;
        return null;
      }
    }
  }
}
