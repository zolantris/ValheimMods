using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Services;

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

    /// <summary>Reads a markdown file relative to the primary plugin folder. Returns null when it cannot be found.</summary>
    string? ReadDocFile(string relativePath);

    /// <summary>Returns the discovered ValheimVehicles-suite modules that can display documentation.</summary>
    IReadOnlyList<ModDocEntry> GetModDocs();

    /// <summary>Reads a markdown file for a specific mod ID (embedded in its assembly or on disk).</summary>
    string? ReadModDocFile(string modId, string relativePath);

    int CountUnseenModMessages();

    /// <summary>Called when the user views the Mod Messages sub-tab so the unread badge clears.</summary>
    void MarkModMessagesSeen();

    void OpenUrl(string url);

    /// <summary>Draws the Additional Info sub-tab (host specific: loaded assemblies / plugin list).</summary>
    void RenderAdditionalInfo(Transform parent);
  }
}
