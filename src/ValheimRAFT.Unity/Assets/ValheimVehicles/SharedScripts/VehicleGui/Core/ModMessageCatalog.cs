using System.Collections.Generic;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{

/// <summary>
/// A markdown message shown in the VehicleGUI Mod Info tab.
/// </summary>
public sealed class ModMessage
{
  public ModMessage(string id, string title, string markdown)
  {
    Id = id;
    Title = title;
    Markdown = markdown;
  }

  /// <summary>Stable ID used to remember that this client has already seen the message. Never reuse or rename.</summary>
  public string Id { get; }
  public string Title { get; }
  public string Markdown { get; }
}

/// <summary>
/// Catalog of one-time warnings (Announcements) and informational Upcoming Changes.
/// Content must stay parsable by <see cref="MarkdownDocumentParser"/>.
/// </summary>
public static class ModMessageCatalog
{
  public const string V7ModularSplitMessageId = "v7-modular-split";

  private static readonly IReadOnlyList<ModMessage> _messages = new[]
  {
    new ModMessage(
      V7ModularSplitMessageId,
      "Heads up: v7 Modular Split",
      "The next major release (v7) splits ValheimRAFT into smaller packages.\n\n" +
      "- **ValheimRAFT** becomes the lite raft / water-vehicle only package.\n" +
      "- **ValheimVehicles** becomes the everything install. Install it if you want the full feature set you have today.\n" +
      "- Servers and all clients must install the same packages and versions.\n\n" +
      "Your vehicles, pieces and saved data are designed to be kept. Pieces from a missing package show as placeholders that tell you what to install. Keep a world backup before any major update.\n\n" +
      "[Read the migration plan](https://github.com/zolantris/ValheimMods/blob/main/docs/epics/modular-lib-migration.md)")
  };

  private static readonly IReadOnlyList<ModMessage> _upcomingChanges = new[]
  {
    new ModMessage(
      "upcoming-v7-packages",
      "v7: Modular packages",
      "- ValheimRAFT: lite raft / water-vehicle package.\n" +
      "- ValheimVehicles: complete install (no code, pulls in every add-on).\n" +
      "- Optional add-ons: Cannons, Power System, Logistics, Rails, Land Vehicles, Vehicle Tools and Underwater.\n" +
      "- ValheimRAFTBETA is deprecated once ValheimVehicles-Beta and v7 are published."),
    new ModMessage(
      "upcoming-v7-compat",
      "v7: Existing worlds keep loading",
      "- Existing `ValheimVehicles_*` prefab names and saved data keys are not renamed.\n" +
      "- Pieces from packages you have not installed are preserved and restored once you install them.")
  };

  public static IReadOnlyList<ModMessage> Messages => _messages;
  public static IReadOnlyList<ModMessage> UpcomingChanges => _upcomingChanges;
}
}
