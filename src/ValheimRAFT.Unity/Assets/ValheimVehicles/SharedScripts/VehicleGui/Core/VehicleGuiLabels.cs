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
        case VehicleGuiTab.Docking:
          return "Docking";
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
        case ModInfoSubTab.Announcements:
          return unseenModMessages > 0 ? $"Announcements ({unseenModMessages})" : "Announcements";
        case ModInfoSubTab.UpcomingChanges:
          return "Upcoming Changes";
        case ModInfoSubTab.Validation:
          return "Validation";
        default:
          return subTab.ToString();
      }
    }

    public static string GetSnapshotsSubTabLabel(SnapshotsSubTab subTab)
    {
      return subTab.ToString();
    }

    /// <summary>Sub-tab display order differs from the enum order: Announcements and Upcoming sit before Validation.</summary>
    public static IReadOnlyList<ModInfoSubTab> ModInfoSubTabOrder
      => new[]
      {
        ModInfoSubTab.Docs,
        ModInfoSubTab.Changelog,
        ModInfoSubTab.Announcements,
        ModInfoSubTab.UpcomingChanges,
        ModInfoSubTab.Validation
      };

    public static IReadOnlyList<VehicleGuiTab> TabOrder
      => new[]
      {
        VehicleGuiTab.LocalSettings,
        VehicleGuiTab.Docking,
        VehicleGuiTab.Snapshots,
        VehicleGuiTab.ModInfo,
        VehicleGuiTab.Debugger,
        VehicleGuiTab.Commands
      };
  }
}
