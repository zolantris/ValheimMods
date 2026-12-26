// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Zolantris.ModUtils
{
  /// <summary>
  /// Migrates BepInEx INI configuration sections and keys from a legacy monolithic config file
  /// (such as <c>zolantris.ValheimRAFT.cfg</c>) into a new modular plugin config file on first boot,
  /// preserving any values already present in the target file.
  /// </summary>
  public static class LegacyConfigMigrator
  {
    /// <summary>
    /// Parses BepInEx INI content into ordered section -> (key -> value) dictionaries.
    /// Comments (lines starting with '#' or ';') and blank lines are ignored.
    /// </summary>
    public static Dictionary<string, Dictionary<string, string>> ParseIniSections(string? content)
    {
      var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
      if (string.IsNullOrEmpty(content))
      {
        return result;
      }

      string? currentSection = null;
      using (var reader = new StringReader(content))
      {
        string? rawLine;
        while ((rawLine = reader.ReadLine()) != null)
        {
          var trimmed = rawLine.Trim();
          if (trimmed.Length == 0 || trimmed[0] == '#' || trimmed[0] == ';')
          {
            continue;
          }

          if (trimmed[0] == '[' && trimmed[trimmed.Length - 1] == ']' && trimmed.Length > 2)
          {
            currentSection = trimmed.Substring(1, trimmed.Length - 2).Trim();
            if (currentSection.Length > 0 && !result.ContainsKey(currentSection))
            {
              result[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            continue;
          }

          if (string.IsNullOrEmpty(currentSection))
          {
            continue;
          }

          var equalsIndex = trimmed.IndexOf('=');
          if (equalsIndex <= 0)
          {
            continue;
          }

          var key = trimmed.Substring(0, equalsIndex).Trim();
          if (key.Length == 0)
          {
            continue;
          }

          var value = trimmed.Substring(equalsIndex + 1).Trim();
          result[currentSection][key] = value;
        }
      }

      return result;
    }

    /// <summary>
    /// Computes migrated INI content by copying matching sections/keys from <paramref name="legacyContent"/>
    /// into <paramref name="targetContent"/> without overwriting keys already present in the target.
    /// </summary>
    public static string MigrateConfigContent(
      string? legacyContent,
      string? targetContent,
      IEnumerable<string>? sectionFilter,
      out int migratedKeyCount)
    {
      migratedKeyCount = 0;
      var legacySections = ParseIniSections(legacyContent);
      if (legacySections.Count == 0)
      {
        return targetContent ?? string.Empty;
      }

      HashSet<string>? allowedSections = null;
      if (sectionFilter != null)
      {
        allowedSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in sectionFilter)
        {
          if (!string.IsNullOrWhiteSpace(section))
          {
            allowedSections.Add(section.Trim());
          }
        }
      }

      var targetSections = ParseIniSections(targetContent);
      var additions = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);

      foreach (var sectionEntry in legacySections)
      {
        if (allowedSections != null && !allowedSections.Contains(sectionEntry.Key))
        {
          continue;
        }

        targetSections.TryGetValue(sectionEntry.Key, out var existingKeys);

        foreach (var kvp in sectionEntry.Value)
        {
          if (existingKeys != null && existingKeys.ContainsKey(kvp.Key))
          {
            continue;
          }

          if (!additions.TryGetValue(sectionEntry.Key, out var list))
          {
            list = new List<KeyValuePair<string, string>>();
            additions[sectionEntry.Key] = list;
          }

          list.Add(kvp);
          migratedKeyCount++;
        }
      }

      if (migratedKeyCount == 0)
      {
        return targetContent ?? string.Empty;
      }

      var sb = new StringBuilder();
      if (!string.IsNullOrWhiteSpace(targetContent))
      {
        sb.Append(targetContent.TrimEnd());
        sb.AppendLine();
        sb.AppendLine();
      }

      sb.AppendLine("# Migrated from legacy configuration");
      var firstSection = true;
      foreach (var sectionEntry in additions)
      {
        if (!firstSection)
        {
          sb.AppendLine();
        }

        firstSection = false;
        sb.Append('[').Append(sectionEntry.Key).AppendLine("]");
        foreach (var kvp in sectionEntry.Value)
        {
          sb.Append(kvp.Key).Append(" = ").AppendLine(kvp.Value);
        }
      }

      return sb.ToString();
    }

    /// <summary>
    /// Migrates matching sections from <paramref name="legacyConfigPath"/> into <paramref name="targetConfigPath"/>
    /// on disk. Returns the number of keys migrated.
    /// </summary>
    public static int MigrateFileIfNeeded(
      string legacyConfigPath,
      string targetConfigPath,
      IEnumerable<string>? sectionFilter = null)
    {
      if (string.IsNullOrWhiteSpace(legacyConfigPath) ||
          string.IsNullOrWhiteSpace(targetConfigPath) ||
          string.Equals(legacyConfigPath, targetConfigPath, StringComparison.OrdinalIgnoreCase) ||
          !File.Exists(legacyConfigPath))
      {
        return 0;
      }

      var legacyContent = File.ReadAllText(legacyConfigPath);
      var targetContent = File.Exists(targetConfigPath) ? File.ReadAllText(targetConfigPath) : string.Empty;
      var merged = MigrateConfigContent(legacyContent, targetContent, sectionFilter, out var migratedCount);

      if (migratedCount <= 0)
      {
        return 0;
      }

      var targetDir = Path.GetDirectoryName(targetConfigPath);
      if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
      {
        Directory.CreateDirectory(targetDir);
      }

      File.WriteAllText(targetConfigPath, merged, Encoding.UTF8);
      return migratedCount;
    }

    public const string DefaultLegacyValheimRaftConfigName = "zolantris.ValheimRAFT.cfg";

    /// <summary>
    /// Convenience wrapper migrating a section from <c>zolantris.ValheimRAFT.cfg</c>
    /// into a modular plugin's target config file path.
    /// </summary>
    public static int MigrateFromValheimRaft(
      string targetConfigPath,
      string sectionName,
      string? configDirectoryOverride = null)
    {
      if (string.IsNullOrWhiteSpace(targetConfigPath) || string.IsNullOrWhiteSpace(sectionName))
      {
        return 0;
      }

      return MigrateSectionsFromValheimRaft(targetConfigPath, new[] { sectionName.Trim() }, configDirectoryOverride);
    }

    /// <summary>
    /// Convenience wrapper migrating multiple sections (or all sections when <paramref name="sectionNames"/> is <c>null</c>)
    /// from <c>zolantris.ValheimRAFT.cfg</c> into a modular plugin's target config file path.
    /// </summary>
    public static int MigrateSectionsFromValheimRaft(
      string targetConfigPath,
      IEnumerable<string>? sectionNames,
      string? configDirectoryOverride = null)
    {
      if (string.IsNullOrWhiteSpace(targetConfigPath))
      {
        return 0;
      }

      var baseDir = !string.IsNullOrWhiteSpace(configDirectoryOverride)
        ? configDirectoryOverride!
        : Path.GetDirectoryName(targetConfigPath);
      if (string.IsNullOrWhiteSpace(baseDir))
      {
        return 0;
      }

      var legacyPath = Path.Combine(baseDir, DefaultLegacyValheimRaftConfigName);
      if (sectionNames == null)
      {
        return MigrateFileIfNeeded(legacyPath, targetConfigPath, null);
      }

      var cleaned = new List<string>();
      foreach (var section in sectionNames)
      {
        if (!string.IsNullOrWhiteSpace(section))
        {
          cleaned.Add(section.Trim());
        }
      }

      if (cleaned.Count == 0)
      {
        return 0;
      }

      return MigrateFileIfNeeded(legacyPath, targetConfigPath, cleaned);
    }
  }
}
