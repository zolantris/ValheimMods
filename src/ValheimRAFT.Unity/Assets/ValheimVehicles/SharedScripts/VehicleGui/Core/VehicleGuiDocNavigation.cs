using System;
using System.Collections.Generic;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  /// <summary>
  /// Tracks which modular package and markdown document the Mod Info "Docs" sub-tab is showing
  /// (per-mod README selection plus sub-readme navigation).
  /// </summary>
  public sealed class VehicleGuiDocNavigation
  {
    public const string ReadmePath = "README.md";

    public string? ActiveModId { get; private set; }
    public string ActivePath { get; private set; } = ReadmePath;

    public bool IsReadme => string.Equals(ActivePath, ReadmePath, StringComparison.OrdinalIgnoreCase);

    public void SelectMod(string? modId)
    {
      ActiveModId = string.IsNullOrWhiteSpace(modId) ? null : modId!.Trim();
      ActivePath = ReadmePath;
    }

    public ModDocEntry? ResolveSelectedMod(IReadOnlyList<ModDocEntry>? entries)
    {
      if (entries == null || entries.Count == 0)
      {
        return null;
      }

      if (!string.IsNullOrWhiteSpace(ActiveModId))
      {
        for (var i = 0; i < entries.Count; i++)
        {
          if (string.Equals(entries[i].ModId, ActiveModId, StringComparison.OrdinalIgnoreCase))
          {
            return entries[i];
          }
        }
      }

      for (var i = 0; i < entries.Count; i++)
      {
        if (entries[i].HasReadme)
        {
          ActiveModId = entries[i].ModId;
          return entries[i];
        }
      }

      ActiveModId = entries[0].ModId;
      return entries[0];
    }

    public void Open(string? relativePath)
    {
      ActivePath = string.IsNullOrWhiteSpace(relativePath) ? ReadmePath : relativePath!.Trim();
    }

    public void Reset()
    {
      ActivePath = ReadmePath;
    }

    public void ResetAll()
    {
      ActiveModId = null;
      ActivePath = ReadmePath;
    }
  }
}
