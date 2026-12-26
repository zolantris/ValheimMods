// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  /// <summary>
  /// Metadata for a modular ValheimVehicles-suite package displayed in the Mod Info Docs table.
  /// </summary>
  public sealed class ModDocEntry
  {
    public string ModId { get; }
    public string DisplayName { get; }
    public string Version { get; }
    public bool HasReadme { get; }
    public string GitHubUrl { get; }

    public ModDocEntry(
      string modId,
      string displayName,
      string version,
      bool hasReadme,
      string gitHubUrl)
    {
      ModId = string.IsNullOrWhiteSpace(modId) ? string.Empty : modId.Trim();
      DisplayName = string.IsNullOrWhiteSpace(displayName) ? ModId : displayName.Trim();
      Version = string.IsNullOrWhiteSpace(version) ? string.Empty : version.Trim();
      HasReadme = hasReadme;
      GitHubUrl = string.IsNullOrWhiteSpace(gitHubUrl) ? string.Empty : gitHubUrl.Trim();
    }
  }
}
