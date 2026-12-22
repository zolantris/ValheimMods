using System.Collections.Generic;
using ValheimVehicles.UI.State;

// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle
#nullable enable
namespace ValheimVehicles.Services
{
  /// <summary>
  /// Tab and sub-tab labels (including unread badges) shared by the in-game VehicleUIPanel and the Unity GUI tester.
  /// </summary>
  public static class VehicleGuiLabels
  {
    public static string GetTabLabel(VehicleGuiTab tab, int unseenModMessages)
    {
      switch (tab)
      {
        case VehicleGuiTab.LocalSettings:
          return "Local Settings";
        case VehicleGuiTab.Snapshots:
          return "Snapshots";
        case VehicleGuiTab.ModInfo:
          return unseenModMessages > 0 ? $"Mod Info ({unseenModMessages})" : "Mod Info";
        case VehicleGuiTab.Debugger:
          return "Debugger";
        case VehicleGuiTab.Commands:
          return "Commands";
        default:
          return tab.ToString();
      }
    }

    public static string GetModInfoSubTabLabel(ModInfoSubTab subTab, int unseenModMessages)
    {
      switch (subTab)
      {
        case ModInfoSubTab.Docs:
          return "Docs";
        case ModInfoSubTab.Changelog:
          return "Changelog";
        case ModInfoSubTab.ModMessages:
          return unseenModMessages > 0 ? $"Mod Messages ({unseenModMessages})" : "Mod Messages";
        case ModInfoSubTab.UpcomingChanges:
          return "Upcoming Changes";
        case ModInfoSubTab.AdditionalInfo:
          return "Additional Info";
        default:
          return subTab.ToString();
      }
    }

    public static string GetSnapshotsSubTabLabel(SnapshotsSubTab subTab)
    {
      return subTab.ToString();
    }

    /// <summary>Sub-tab display order differs from the enum order: Messages and Upcoming sit before Additional Info.</summary>
    public static readonly IReadOnlyList<ModInfoSubTab> ModInfoSubTabOrder = new[]
    {
      ModInfoSubTab.Docs,
      ModInfoSubTab.Changelog,
      ModInfoSubTab.ModMessages,
      ModInfoSubTab.UpcomingChanges,
      ModInfoSubTab.AdditionalInfo
    };

    public static readonly IReadOnlyList<VehicleGuiTab> TabOrder = new[]
    {
      VehicleGuiTab.LocalSettings,
      VehicleGuiTab.Snapshots,
      VehicleGuiTab.ModInfo,
      VehicleGuiTab.Debugger,
      VehicleGuiTab.Commands
    };
  }
}
