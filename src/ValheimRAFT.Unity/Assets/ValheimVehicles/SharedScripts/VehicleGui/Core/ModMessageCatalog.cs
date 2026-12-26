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
  public const string V7ModularSplitReleasedMessageId = "v7-modular-split-released";

  private static readonly IReadOnlyList<ModMessage> _messages = new[]
  {
    new ModMessage(
      V7ModularSplitReleasedMessageId,
      "v7 Modular Split Is Here!",
      "The **v7 modular split** is now live — ValheimRAFT has been split into smaller, independent packages.\n\n" +
      "- **Want the full ValheimVehicles experience?** We recommend installing **ValheimVehiclesFull** (`zolantris-ValheimVehiclesFull`) for the complete suite, or mixing and matching individual add-on mods (`VehicleLand`, `Cannons`, `PowerSystem`, `Logistics`, `VehicleRails`, `VehicleTools`, and `VehicleUnderwater`).\n" +
      "- **Just want rafts and water vehicles?** You can stay with your current **ValheimRAFT** package — it is now the lite raft / water-vehicle install.\n" +
      "- **Multiplayer:** Servers and all clients must install the same packages and versions.\n\n" +
      "Your existing vehicles, pieces, and saved data are preserved. Pieces from uninstalled add-ons remain safely preserved as placeholders telling you which package to install, and restore automatically once that package is added. Keep a world backup before any major update.\n\n" +
      "[View ValheimVehiclesFull & package list](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimVehiclesFull/README.md)")
  };

  private static readonly IReadOnlyList<ModMessage> _upcomingChanges = System.Array.Empty<ModMessage>();

  private static readonly object RuntimeLock = new object();
  private static readonly List<ModMessage> _runtimeMessages = new List<ModMessage>();

  public static void RegisterRuntimeMessage(ModMessage message)
  {
    if (message == null || string.IsNullOrWhiteSpace(message.Id)) return;
    lock (RuntimeLock)
    {
      for (var i = 0; i < _runtimeMessages.Count; i++)
      {
        if (string.Equals(_runtimeMessages[i].Id, message.Id, System.StringComparison.Ordinal))
        {
          _runtimeMessages[i] = message;
          return;
        }
      }

      _runtimeMessages.Add(message);
    }
  }

  public static void ClearRuntimeMessages()
  {
    lock (RuntimeLock)
    {
      _runtimeMessages.Clear();
    }
  }

  public static IReadOnlyList<ModMessage> Messages
  {
    get
    {
      lock (RuntimeLock)
      {
        if (_runtimeMessages.Count == 0)
        {
          return _messages;
        }

        var combined = new List<ModMessage>(_messages.Count + _runtimeMessages.Count);
        combined.AddRange(_messages);
        combined.AddRange(_runtimeMessages);
        return combined;
      }
    }
  }

  public static IReadOnlyList<ModMessage> UpcomingChanges => _upcomingChanges;
}
}
