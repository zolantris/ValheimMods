using System;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  /// <summary>
  /// Tracks which markdown document the Mod Info "Docs" sub-tab is showing (README plus sub-readme navigation).
  /// </summary>
  public sealed class VehicleGuiDocNavigation
  {
    public const string ReadmePath = "README.md";

    public string ActivePath { get; private set; } = ReadmePath;

    public bool IsReadme => string.Equals(ActivePath, ReadmePath, StringComparison.OrdinalIgnoreCase);

    public void Open(string? relativePath)
    {
      ActivePath = string.IsNullOrWhiteSpace(relativePath) ? ReadmePath : relativePath!;
    }

    public void Reset()
    {
      ActivePath = ReadmePath;
    }
  }
}
