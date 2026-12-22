using System.Diagnostics.CodeAnalysis;
using System.IO;
using BepInEx;
using ValheimVehicles.Compat;
using ValheimVehicles.Services;
using ValheimVehicles.UI.State;
using Zolantris.Shared;

namespace ValheimVehicles.UI;

/// <summary>
/// Client-local Mod Messages wiring: holds the seen-store and opens the VehicleGUI
/// on the first hammer equip when unseen messages exist.
/// </summary>
public static class ModMessagePrompt
{
  private static ModMessageSeenStore? _store;
  private static bool _promptedThisSession;

  [ExcludeFromCodeCoverage(Justification = "Resolves the BepInEx config path; seen-state logic is covered by ModMessageSeenStore and ModMessageTriggerCore.")]
  public static ModMessageSeenStore Store
  {
    get
    {
      return _store ??= new ModMessageSeenStore(new FileClientStateStore(
        Path.Combine(Paths.ConfigPath, $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}", "ClientState.json")));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Opens the Unity uGUI panel; decision logic is covered by ModMessageTriggerCore.")]
  public static void TryPromptOnHammerEquip()
  {
    try
    {
      ModMessageTriggerCore.TryPromptUnseen(
        ModMessageCatalog.Messages,
        Store,
        ref _promptedThisSession,
        ValheimRAFT_API.GetPluginVersion(),
        () => VehicleUIPanel.Instance.OpenPanel(VehicleGuiTab.ModInfo, modInfoSubTab: ModInfoSubTab.ModMessages));
    }
    catch (System.Exception e)
    {
      LoggerProvider.LogDebug($"Mod message prompt failed: {e.Message}");
    }
  }
}
