using System.Diagnostics.CodeAnalysis;
using System.IO;
using BepInEx;
using ValheimVehicles.Compat;
using ValheimVehicles.Services;
using ValheimVehicles.UI.State;
using Zolantris.ModUtils;
using UnityEngine;

namespace ValheimVehicles.UI;

/// <summary>
/// Client-local announcements wiring: holds the seen-store and opens the VehicleGUI
/// once the player is in-game and holding the hammer with unseen messages.
/// </summary>
public static class ModMessagePrompt
{
  private static ModMessageSeenStore? _store;
  private static ModMessageReadinessGate? _readinessGate;
  private static bool _promptedThisSession;
  private static bool _nothingPending;

  [ExcludeFromCodeCoverage(Justification = "Resolves the BepInEx config path; seen-state logic is covered by ModMessageSeenStore and ModMessageTriggerCore.")]
  public static ModMessageSeenStore Store
  {
    get
    {
      return _store ??= new ModMessageSeenStore(new FileClientStateStore(
        Path.Combine(Paths.ConfigPath, $"{ValheimVehiclesPlugin.Author}-{ValheimVehiclesPlugin.ModName}", "ClientState.json")));
    }
  }

  [ExcludeFromCodeCoverage(Justification = "Static session-flag glue; reset persistence is covered by ModMessageSeenStore.Reset tests.")]
  public static void ResetSeenMessages()
  {
    Store.Reset();
    _promptedThisSession = false;
    _nothingPending = false;
    _readinessGate = null;
  }

  /// <summary>
  /// Called every frame the local player exists. <paramref name="isReady"/> must be true only when the
  /// player is actually in-game (holding the hammer, not loading, teleporting or in a menu).
  /// </summary>
  [ExcludeFromCodeCoverage(Justification = "Opens the Unity uGUI panel; readiness and decision logic are covered by ModMessageReadinessGate and ModMessageTriggerCore.")]
  public static void TryPromptWhenReady(bool isReady)
  {
    if (_promptedThisSession || _nothingPending) return;

    try
    {
      _readinessGate ??= new ModMessageReadinessGate();
      if (!_readinessGate.Update(isReady, Time.unscaledTime)) return;

      if (Store.CountUnseen(ModMessageCatalog.Messages) == 0)
      {
        _nothingPending = true;
        return;
      }

      ModMessageTriggerCore.TryPromptUnseen(
        ModMessageCatalog.Messages,
        Store,
        ref _promptedThisSession,
        ValheimRAFT_API.GetPluginVersion(),
        () => VehicleUIPanel.Instance.OpenPanel(VehicleGuiTab.ModInfo, modInfoSubTab: ModInfoSubTab.Announcements));
    }
    catch (System.Exception e)
    {
      _promptedThisSession = true;
      LoggerProvider.LogDebug($"Mod message prompt failed: {e.Message}");
    }
  }
}
