using UnityEngine;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.SharedScripts.VehicleGui
{
  /// <summary>
  /// Integration boundary between the shared Vehicle GUI views and their host (the Valheim plugin in-game,
  /// or the in-memory tester host in the Unity scene).
  /// </summary>
  public interface IVehicleGuiHost
  {
    string PluginVersion { get; }

    /// <summary>Reads a markdown file relative to the plugin folder. Returns null when it cannot be found.</summary>
    string? ReadDocFile(string relativePath);

    int CountUnseenModMessages();

    /// <summary>Called when the user views the Mod Messages sub-tab so the unread badge clears.</summary>
    void MarkModMessagesSeen();

    void OpenUrl(string url);

    /// <summary>Draws the Additional Info sub-tab (host specific: loaded assemblies / plugin list).</summary>
    void RenderAdditionalInfo(Transform parent);
  }
}
